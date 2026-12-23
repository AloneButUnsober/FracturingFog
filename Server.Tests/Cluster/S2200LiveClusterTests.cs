// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2200 (U4 of #2195) — live cluster frames: the master's live.* calls and the client's
// frame runner, in process (a real coordinator and dispatcher; workers are tasks speaking
// tile.next / tile.deliver / tile.error to it). Every test runs under a timeout.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Client.LiveCluster;
using FracturingFog.Models;
using FracturingFog.Server.Cluster;
using FracturingFog.Server.Cluster.Protocol;
using FracturingFog.Server.Logging;
using FracturingFog.Server.Protocol;
using FracturingFog.Server.Tls;
using FracturingFog.Server.Wire;
using FracturingFog.ServerHost;
using Xunit;

namespace FracturingFog.Server.Tests.Cluster;

// Timed async waits on the thread pool: run after the parallel phase, alone (#1793; the
// park test overran its 60 s timeout in a full suite while other tests held pool threads).
[Collection(SerialLoadSensitiveCollection.Name)]
public sealed class S2200LiveClusterTests : IDisposable
{
    private const int Timeout = 60_000;
    private readonly string _root;
    private readonly ClusterLogger _log;
    private readonly TileDispatcher _disp = new() { MaxAttempts = 2 };
    private readonly ClusterCoordinator _coord;

    public S2200LiveClusterTests() : this(_ => null) { }

    private S2200LiveClusterTests(Func<RenderRequestDto, string?> subRectPolicy)
    {
        _root = Path.Combine(Path.GetTempPath(), $"ff-2200-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_root, "logs"));
        _log = new ClusterLogger(Path.Combine(_root, "logs"));
        _coord = new ClusterCoordinator(new WorkerRegistry { HeartbeatIntervalSeconds = 5 }, _log)
        {
            // No job store: live frames keep none (a master always has one; the live path
            // must not lean on it).
            Dispatcher = _disp,
            Codec = new SkiaClusterImageCodec(),
            EngineBuildSha = "",
            TileNextHold = TimeSpan.FromMilliseconds(200),
            SubRectPolicy = subRectPolicy,
        };
    }

    public void Dispose()
    {
        _log.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private static JsonElement P(object o) => JsonSerializer.SerializeToElement(o, JsonRpcFraming.JsonOpts);

    // ── in-process pieces ──────────────────────────────────────────────

    /// <summary>The live calls straight against the coordinator, as a client cert would make them.</summary>
    private sealed class CoordTransport : ILiveClusterTransport
    {
        private readonly ClusterCoordinator _c;
        public int Polls;
        public int MaxTilesPerPoll;
        public int FailFromPoll = int.MaxValue;
        public long? ForgeFrameId;
        public CoordTransport(ClusterCoordinator c) => _c = c;

        private async Task<(object Result, byte[]? Bin)> Call(string method, object dto)
        {
            var o = await _c.HandleAsync(method, P(dto), CertRole.Client, "", CancellationToken.None);
            Assert.True(o.Handled, method);
            if (o.ErrorCode != null) throw new InvalidOperationException($"{method}: [{o.ErrorCode}] {o.ErrorMessage}");
            return (o.Result!, o.ResultBinary);
        }

        public async Task<LiveAckDto> SubmitAsync(LiveSubmitDto submit, CancellationToken ct)
            => (LiveAckDto)(await Call("live.submit", submit)).Result;

        public async Task<(LivePollResultDto Result, byte[] Pixels)> PollAsync(string liveId, int waitMs, CancellationToken ct)
        {
            if (Interlocked.Increment(ref Polls) >= FailFromPoll) throw new IOException("connection reset (test)");
            var (r, bin) = await Call("live.poll", new LivePollDto { LiveId = liveId, WaitMs = waitMs });
            var res = (LivePollResultDto)r;
            int tiles = res.Tiles.Count, seen;
            while (tiles > (seen = MaxTilesPerPoll) && Interlocked.CompareExchange(ref MaxTilesPerPoll, tiles, seen) != seen) { }
            if (ForgeFrameId is long f) res.FrameId = f;
            return (res, bin ?? Array.Empty<byte>());
        }

        public async Task<IReadOnlyList<int>> TakeAsync(string liveId, IReadOnlyList<int> tileIds, CancellationToken ct)
            => ((LiveTakeResultDto)(await Call("live.take", new LiveTakeDto { LiveId = liveId, TileIds = tileIds.ToList() })).Result).Taken;

        public async Task CancelAsync(string liveId, CancellationToken ct)
            => await Call("live.cancel", new LiveCancelDto { LiveId = liveId });
    }

    /// <summary>A worker as a task: tile.next, render, tile.deliver (raw BGRA, as FFWorkerAgent sends).</summary>
    private sealed class Worker
    {
        private readonly ClusterCoordinator _c;
        private readonly string _thumb = Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        public string Id = "";
        public Func<TileJobDto, CancellationToken, Task<byte[]>> Render = (t, _) => Task.FromResult(Pattern(t));
        public TimeSpan Delay = TimeSpan.Zero;
        public bool Hang;          // claims a tile, never delivers it
        public bool Fail;          // reports every tile as failed
        public readonly ConcurrentQueue<(int Tile, DateTime At)> Claims = new();
        public readonly ConcurrentQueue<(int Tile, bool Accepted, string? Why)> Deliveries = new();
        public Worker(ClusterCoordinator c) => _c = c;

        public async Task RegisterAsync()
        {
            var o = await _c.HandleAsync("worker.register", P(new WorkerRegisterDto
            {
                WorkerName = "w-" + _thumb[..4], OsPlatform = "win", LogicalCores = 4, ProtocolVersion = "1", EngineBuildSha = "",
            }), CertRole.Worker, _thumb, CancellationToken.None);
            Assert.Null(o.ErrorCode);
            Id = ((WorkerRegisterAckDto)o.Result!).WorkerId;
        }

        public async Task RunAsync(CancellationToken stop)
        {
            while (!stop.IsCancellationRequested)
            {
                var o = await _c.HandleAsync("tile.next", P(new HeartbeatDto { WorkerId = Id }), CertRole.Worker, _thumb, stop);
                if (o.Result is not TileNextResultDto { Tile: { } tile }) continue;
                Claims.Enqueue((tile.TileId, DateTime.UtcNow));
                if (Hang) { try { await Task.Delay(Timeout, stop); } catch (OperationCanceledException) { } return; }
                if (Fail)
                {
                    await _c.HandleAsync("tile.error", P(new TileErrorDto
                    { WorkerId = Id, JobId = tile.JobId, TileId = tile.TileId, Code = "engine-failed", Message = "test" }),
                        CertRole.Worker, _thumb, CancellationToken.None);
                    continue;
                }
                try { if (Delay > TimeSpan.Zero) await Task.Delay(Delay, stop); } catch (OperationCanceledException) { return; }
                var sw = Stopwatch.StartNew();
                byte[] px = await Render(tile, CancellationToken.None);
                var d = await _c.HandleAsync("tile.deliver", P(new TileDeliverDto
                {
                    WorkerId = Id, JobId = tile.JobId, TileId = tile.TileId, PayloadKind = "rgba",
                    Width = tile.Render.Width, Height = tile.Render.Height, BytesBase64 = "",
                    Sha256 = Convert.ToBase64String(SHA256.HashData(px)), RenderMs = sw.ElapsedMilliseconds + (long)Delay.TotalMilliseconds,
                }), CertRole.Worker, _thumb, CancellationToken.None, px);
                var ack = d.Result as TileDeliverAckDto;
                Deliveries.Enqueue((tile.TileId, ack?.Accepted == true, ack?.RefuseReason));
            }
        }
    }

    /// <summary>A tile's pixels as a function of their place in the frame (BGRA bytes).</summary>
    private static byte[] Pattern(TileJobDto t)
    {
        int w = t.Render.Width, h = t.Render.Height;
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                uint c = Colour(t.OffsetX + x, t.OffsetY + y);
                BitConverter.TryWriteBytes(px.AsSpan((y * w + x) * 4, 4), c);
            }
        return px;
    }

    private static uint Colour(int x, int y) => 0xFF000000u | (uint)((x * 7919) ^ (y * 104729)) & 0xFFFFFFu;

    private static RenderRequestDto Frame(int w = 200, int h = 120) => new()
    {
        Mode = "image", FractalType = "HenonHeilesBasins", Width = w, Height = h, SuppressDecorations = true,
    };

    /// <summary>Composes landed tiles into a frame, as the render host does; counts copies per tile.</summary>
    private sealed class Canvas
    {
        public readonly byte[] Px;
        private readonly int _w;
        public readonly ConcurrentDictionary<int, int> Copies = new();
        public readonly ConcurrentQueue<string> Sources = new();
        public Canvas(int w, int h) { _w = w; Px = new byte[w * h * 4]; }
        public void Land(LiveLandedTile t)
        {
            Copies.AddOrUpdate(t.Tile.TileId, 1, (_, n) => n + 1);
            Sources.Enqueue(t.WorkerId == null ? "local" : "worker");
            int tw = t.Tile.Render.Width;
            lock (Px)
                for (int y = 0; y < t.Tile.Render.Height; y++)
                    Buffer.BlockCopy(t.Bgra, y * tw * 4, Px, ((t.Tile.OffsetY + y) * _w + t.Tile.OffsetX) * 4, tw * 4);
        }
    }

    private static byte[] PatternFrame(int w, int h)
        => Pattern(new TileJobDto { Render = new RenderRequestDto { Width = w, Height = h } });

    private async Task<(Worker[] Workers, CancellationTokenSource Stop, Task[] Loops)> StartWorkers(int n, Action<Worker>? setup = null)
    {
        var ws = new Worker[n];
        for (int i = 0; i < n; i++) { ws[i] = new Worker(_coord); setup?.Invoke(ws[i]); await ws[i].RegisterAsync(); }
        var stop = new CancellationTokenSource();
        var loops = ws.Select(w => Task.Run(() => w.RunAsync(stop.Token))).ToArray();
        return (ws, stop, loops);
    }

    private static async Task StopWorkers(CancellationTokenSource stop, Task[] loops)
    {
        stop.Cancel();
        try { await Task.WhenAll(loops).WaitAsync(TimeSpan.FromSeconds(10)); } catch (OperationCanceledException) { }
    }

    private static LiveLocalTileRenderer LocalPattern(TimeSpan delay = default) => async (t, ct) =>
    {
        if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
        return Pattern(t);
    };

    // ── the frame ──────────────────────────────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task A_Frame_Merges_Worker_And_Local_Tiles_Into_The_Whole_Frame_Once_Each()
    {
        var (_, stop, loops) = await StartWorkers(2, w => w.Delay = TimeSpan.FromMilliseconds(20));
        try
        {
            var frame = Frame();
            var canvas = new Canvas(frame.Width, frame.Height);
            var r = await LiveClusterFrameRunner.RunAsync(1, frame, subRect: true, 64, 0.25,
                new CoordTransport(_coord), LocalPattern(TimeSpan.FromMilliseconds(20)), canvas.Land, CancellationToken.None);

            Assert.False(r.Cancelled || r.NoWorkers || r.TransportFailed);
            Assert.Equal(r.Tiles, canvas.Copies.Count);
            Assert.All(canvas.Copies.Values, n => Assert.Equal(1, n));   // never a tile twice
            Assert.True(r.WorkerTiles > 0 && r.LocalTiles > 0, $"workers {r.WorkerTiles}, local {r.LocalTiles}");
            Assert.Equal(PatternFrame(frame.Width, frame.Height), canvas.Px);
            Assert.Equal(0, _coord.OpenLiveFrames);   // the frame was dropped when done
        }
        finally { await StopWorkers(stop, loops); }
    }

    [Fact(Timeout = Timeout)]
    public async Task No_Worker_Means_No_Frame_And_Nothing_Rendered()
    {
        int rendered = 0;
        var r = await LiveClusterFrameRunner.RunAsync(1, Frame(), true, 64, 0.5, new CoordTransport(_coord),
            (t, ct) => { Interlocked.Increment(ref rendered); return Task.FromResult(Pattern(t)); }, _ => { }, CancellationToken.None);
        Assert.True(r.NoWorkers);
        Assert.Equal(0, rendered);
        Assert.Equal(0, _coord.OpenLiveFrames);
    }

    // A dropped frame's queued tiles are gone at once: no worker ever starts one, and a tile a
    // worker was already rendering is refused when it lands (one tile's time at most).
    [Fact(Timeout = Timeout)]
    public async Task Cancel_Drops_Queued_Tiles_And_Refuses_Late_Ones()
    {
        var (ws, stop, loops) = await StartWorkers(1, w => w.Delay = TimeSpan.FromMilliseconds(400));
        try
        {
            var frame = Frame();
            var canvas = new Canvas(frame.Width, frame.Height);
            using var cts = new CancellationTokenSource();
            var run = LiveClusterFrameRunner.RunAsync(7, frame, true, 64, 0.05, new CoordTransport(_coord),
                LocalPattern(TimeSpan.FromMilliseconds(5000)), canvas.Land, cts.Token);
            Assert.True(SpinWait.SpinUntil(() => !ws[0].Claims.IsEmpty, 10_000), "the worker never claimed a tile");
            cts.Cancel();
            var r = await run;
            DateTime cancelledAt = DateTime.UtcNow;
            int landedAtCancel = canvas.Copies.Count;
            Assert.True(r.Cancelled);
            Assert.Equal(0, _coord.OpenLiveFrames);

            await Task.Delay(1200);   // three of the worker's tiles' time
            Assert.DoesNotContain(ws[0].Claims, c => c.At > cancelledAt);   // no tile started after the cancel
            Assert.Equal(landedAtCancel, canvas.Copies.Count);              // nothing drawn after it
            Assert.Contains(ws[0].Deliveries, d => !d.Accepted && d.Why == "unknown-job");   // the in-flight one was refused
            Assert.True(r.Tiles > canvas.Copies.Count, "precondition: the frame was cut short");
        }
        finally { await StopWorkers(stop, loops); }
    }

    // A poll reply for another frame id is never drawn; the frame still completes here.
    [Fact(Timeout = Timeout)]
    public async Task A_Reply_For_Another_Frame_Id_Is_Discarded()
    {
        var (_, stop, loops) = await StartWorkers(1);
        try
        {
            var frame = Frame(120, 80);
            var canvas = new Canvas(frame.Width, frame.Height);
            var transport = new CoordTransport(_coord) { ForgeFrameId = 99 };
            var r = await LiveClusterFrameRunner.RunAsync(5, frame, true, 64, 0.2, transport, LocalPattern(), canvas.Land, CancellationToken.None);
            Assert.True(r.StaleRepliesDropped > 0);
            Assert.Equal(0, r.WorkerTiles);
            Assert.Equal(r.Tiles, r.LocalTiles);
            Assert.Equal(PatternFrame(frame.Width, frame.Height), canvas.Px);
        }
        finally { await StopWorkers(stop, loops); }
    }

    // The connection drops mid-frame: every missing tile renders here, without a hang.
    [Fact(Timeout = Timeout)]
    public async Task A_Lost_Connection_Mid_Frame_Falls_Back_To_Local()
    {
        var (_, stop, loops) = await StartWorkers(1, w => w.Delay = TimeSpan.FromMilliseconds(150));
        try
        {
            var frame = Frame();
            var canvas = new Canvas(frame.Width, frame.Height);
            var transport = new CoordTransport(_coord) { FailFromPoll = 2 };
            var sw = Stopwatch.StartNew();
            var r = await LiveClusterFrameRunner.RunAsync(3, frame, true, 64, 0.2, transport,
                LocalPattern(TimeSpan.FromMilliseconds(60)), canvas.Land, CancellationToken.None);
            Assert.True(r.TransportFailed);
            Assert.False(r.Cancelled);
            Assert.Equal(r.Tiles, canvas.Copies.Count);
            Assert.Equal(PatternFrame(frame.Width, frame.Height), canvas.Px);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), $"took {sw.Elapsed}");
        }
        finally { await StopWorkers(stop, loops); }
    }

    // A worker that claims a tile and never delivers it cannot hold the frame up: the client
    // renders that tile too.
    [Fact(Timeout = Timeout)]
    public async Task A_Hung_Worker_Is_Covered_By_The_Client()
    {
        var (_, stop, loops) = await StartWorkers(1, w => w.Hang = true);
        try
        {
            var frame = Frame(120, 80);
            var canvas = new Canvas(frame.Width, frame.Height);
            var r = await LiveClusterFrameRunner.RunAsync(4, frame, true, 64, 0.2, new CoordTransport(_coord), LocalPattern(), canvas.Land, CancellationToken.None);
            Assert.Equal(r.Tiles, r.LocalTiles);
            Assert.Equal(PatternFrame(frame.Width, frame.Height), canvas.Px);
            Assert.Equal(0, _coord.OpenLiveFrames);
        }
        finally { await StopWorkers(stop, loops); }
    }

    // A tile a worker fails is not retried on the cluster: the client renders it.
    [Fact(Timeout = Timeout)]
    public async Task A_Failed_Tile_Is_Rendered_By_The_Client()
    {
        // Two workers that fail every tile, and a slow client, so a retried tile would have
        // time to reach the other worker.
        var (ws, stop, loops) = await StartWorkers(2, w => w.Fail = true);
        try
        {
            var frame = Frame(256, 128);
            var canvas = new Canvas(frame.Width, frame.Height);
            var r = await LiveClusterFrameRunner.RunAsync(6, frame, true, 64, 0.1, new CoordTransport(_coord),
                LocalPattern(TimeSpan.FromMilliseconds(150)), canvas.Land, CancellationToken.None);
            var claims = ws.SelectMany(w => w.Claims).Select(c => c.Tile).ToList();
            Assert.NotEmpty(claims);
            Assert.Equal(r.Tiles, r.LocalTiles);
            Assert.Equal(PatternFrame(frame.Width, frame.Height), canvas.Px);
            // Each failed tile was handed out once: no retry queue for a live frame.
            Assert.Equal(claims.Count, claims.Distinct().Count());
        }
        finally { await StopWorkers(stop, loops); }
    }

    /// <summary>Scripted replies: every tile is "delivered by a worker" on the third poll.</summary>
    private sealed class ScriptedTransport : ILiveClusterTransport
    {
        private readonly TilePlanner.Plan _plan;
        private readonly long _frameId;
        private int _polls;
        public ScriptedTransport(TilePlanner.Plan plan, long frameId) { _plan = plan; _frameId = frameId; }
        public Task<LiveAckDto> SubmitAsync(LiveSubmitDto s, CancellationToken ct)
            => Task.FromResult(new LiveAckDto { LiveId = "live-s", TileCount = _plan.TileCount, Workers = 1 });
        public async Task<(LivePollResultDto Result, byte[] Pixels)> PollAsync(string id, int waitMs, CancellationToken ct)
        {
            await Task.Delay(20, ct);
            var res = new LivePollResultDto { FrameId = _frameId };
            if (Interlocked.Increment(ref _polls) != 3) return (res, Array.Empty<byte>());
            using var ms = new MemoryStream();
            foreach (var t in _plan.Tiles)
            {
                var px = Pattern(t);
                res.Tiles.Add(new LiveTileDto
                {
                    TileId = t.TileId, OffsetX = t.OffsetX, OffsetY = t.OffsetY, Width = t.Render.Width, Height = t.Render.Height,
                    WorkerId = "w", WorkerName = "w", ByteOffset = (int)ms.Length, ByteLength = px.Length,
                });
                ms.Write(px);
            }
            return (res, ms.ToArray());
        }
        public Task<IReadOnlyList<int>> TakeAsync(string id, IReadOnlyList<int> ids, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<int>>(Array.Empty<int>());
        public Task CancelAsync(string id, CancellationToken ct) => Task.CompletedTask;
    }

    // This machine lands its own tiles first; the worker copies of the same tiles that arrive
    // afterwards (a tile both rendered) are not drawn a second time.
    [Fact(Timeout = Timeout)]
    public async Task A_Worker_Copy_Of_A_Tile_Already_Drawn_Is_Not_Drawn_Again()
    {
        var frame = Frame(256, 128);
        var plan = ClusterCoordinator.PlanLive(frame, 64, subRect: true);
        var canvas = new Canvas(frame.Width, frame.Height);
        var r = await LiveClusterFrameRunner.RunAsync(8, frame, true, 64, 0.5, new ScriptedTransport(plan, 8),
            LocalPattern(), canvas.Land, CancellationToken.None);
        Assert.True(r.LocalTiles > 0 && r.WorkerTiles > 0, $"local {r.LocalTiles}, worker {r.WorkerTiles}");
        Assert.Equal(r.Tiles, r.LocalTiles + r.WorkerTiles);
        Assert.All(canvas.Copies.Values, n => Assert.Equal(1, n));
        Assert.Equal(PatternFrame(frame.Width, frame.Height), canvas.Px);
    }

    // ── the master ─────────────────────────────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task Live_Tiles_Go_Before_Batch_Tiles()
    {
        var batch = TilePlanner.PlanImage(new RenderRequestDto { Mode = "image", FractalType = "Mandelbrot", Width = 256, Height = 256, CenterX = 0, CenterY = 0, Zoom = 1 }, 64);
        foreach (var t in batch.Tiles) t.JobId = "batch";
        _disp.EnqueueJob("batch", batch.Tiles);
        var live = ClusterCoordinator.PlanLive(Frame(128, 64), 64, subRect: true);
        _disp.EnqueueJob("live-x", live.Tiles, priority: true);
        for (int i = 0; i < live.TileCount; i++)
            Assert.Equal("live-x", (await _disp.ClaimNextAsync("w", TimeSpan.FromSeconds(1), CancellationToken.None))!.JobId);
        Assert.Equal("batch", (await _disp.ClaimNextAsync("w", TimeSpan.FromSeconds(1), CancellationToken.None))!.JobId);
    }

    [Fact(Timeout = Timeout)]
    public async Task Take_Back_Takes_Only_Unclaimed_Tiles()
    {
        var live = ClusterCoordinator.PlanLive(Frame(256, 128), 64, subRect: true);   // 4 x 2 tiles
        Assert.Equal(8, live.TileCount);
        _disp.EnqueueJob("live-y", live.Tiles, priority: true);
        var claimed = await _disp.ClaimNextAsync("w", TimeSpan.FromSeconds(1), CancellationToken.None);
        var taken = _disp.TakePending("live-y", new[] { claimed!.TileId, 3, 4 }, "client");
        Assert.Equal(new[] { 3, 4 }, taken.OrderBy(i => i));
        // A taken tile is never handed to a worker.
        var rest = new List<int>();
        while (await _disp.ClaimNextAsync("w2", TimeSpan.FromMilliseconds(50), CancellationToken.None) is { } t) rest.Add(t.TileId);
        Assert.DoesNotContain(3, rest);
        Assert.DoesNotContain(4, rest);
        Assert.DoesNotContain(claimed.TileId, rest);
    }

    [Fact(Timeout = Timeout)]
    public async Task A_Frame_Nobody_Polls_Is_Dropped()
    {
        var coord = new ClusterCoordinator(new WorkerRegistry { HeartbeatIntervalSeconds = 5 }, _log)
        {
            Dispatcher = new TileDispatcher(), SubRectPolicy = _ => null, LiveIdleTimeout = TimeSpan.FromMilliseconds(200),
        };
        var w = new Worker(coord);
        await w.RegisterAsync();
        var t = new CoordTransport(coord);
        var ack = await t.SubmitAsync(new LiveSubmitDto { FrameId = 1, Request = Frame(), TilePixels = 64, SubRect = true }, CancellationToken.None);
        Assert.NotEqual("", ack.LiveId);
        Assert.Equal(1, coord.OpenLiveFrames);
        await Task.Delay(400);
        await t.SubmitAsync(new LiveSubmitDto { FrameId = 2, Request = Frame(), TilePixels = 64, SubRect = true }, CancellationToken.None);
        Assert.Equal(1, coord.OpenLiveFrames);   // the first was swept
        var (gone, _) = await t.PollAsync(ack.LiveId, 0, CancellationToken.None);
        Assert.True(gone.Gone);
    }

    // However many tiles are waiting, one reply carries at most LivePollMaxBytes of them (at
    // least one): a huge frame never builds a reply past the wire's frame cap.
    [Fact(Timeout = Timeout)]
    public async Task A_Poll_Reply_Carries_At_Most_Its_Byte_Cap()
    {
        var coord = new ClusterCoordinator(new WorkerRegistry { HeartbeatIntervalSeconds = 5 }, _log)
        {
            Dispatcher = new TileDispatcher(), SubRectPolicy = _ => null, TileNextHold = TimeSpan.FromMilliseconds(200),
            LivePollMaxBytes = 2 * 64 * 64 * 4,   // two full tiles
        };
        var w = new Worker(coord);
        await w.RegisterAsync();
        var t = new CoordTransport(coord);
        var ack = await t.SubmitAsync(new LiveSubmitDto { FrameId = 3, Request = Frame(256, 128), TilePixels = 64, SubRect = true },
            CancellationToken.None);
        Assert.Equal(8, ack.WorkerTiles);
        // The worker delivers five tiles before the client polls once.
        using (var stop = new CancellationTokenSource())
        {
            var loop = Task.Run(() => w.RunAsync(stop.Token));
            Assert.True(SpinWait.SpinUntil(() => w.Deliveries.Count >= 5, 10_000));
            stop.Cancel();
            try { await loop.WaitAsync(TimeSpan.FromSeconds(10)); } catch { }
        }
        int delivered = w.Deliveries.Count(d => d.Accepted);
        var counts = new List<int>();
        int got = 0;
        while (got < delivered)
        {
            var (r, px) = await t.PollAsync(ack.LiveId, 0, CancellationToken.None);
            Assert.Equal(r.Tiles.Sum(x => x.ByteLength), px.Length);
            counts.Add(r.Tiles.Count);
            got += r.Tiles.Count;
            Assert.True(counts.Count < 20, "polls never drained the delivered tiles");
        }
        Assert.All(counts, c => Assert.InRange(c, 1, 2));
        Assert.Equal(delivered, got);
    }

    [Fact(Timeout = Timeout)]
    public async Task A_Family_That_Does_Not_Split_Exactly_Is_Refused()
    {
        var coord = new ClusterCoordinator(new WorkerRegistry(), _log)
        {
            Dispatcher = new TileDispatcher(), SubRectPolicy = r => "test refusal",
        };
        var o = await coord.HandleAsync("live.submit", P(new LiveSubmitDto { Request = Frame(), TilePixels = 64, SubRect = true }),
            CertRole.Client, "", CancellationToken.None);
        Assert.Equal("untileable-fractal", o.ErrorCode);
    }

    // ── U3 parity with the real engine ─────────────────────────────────

    // The merged live frame (workers' tiles rendered as FFWorkerAgent renders them, this
    // machine's through EngineLiveTileRenderer) equals the frame rendered in one piece.
    [Fact(Timeout = 4 * Timeout)]
    public async Task Merged_Live_Frame_Equals_The_Frame_Rendered_Here_In_One_Piece()
    {
        using var t = new S2200LiveClusterTests(HostFractalRenderEngine.SubRectRefusal);
        var codec = new SkiaClusterImageCodec();
        var engine = new EngineLiveTileRenderer(new HostFractalRenderEngine(), codec, Path.Combine(t._root, "work"));
        var region = new FractalRegion
        {
            Name = "S2200", FractalType = FractalType.HenonHeilesBasins, CenterX = 0, CenterY = 0,
            Zoom = HenonHeilesCalculator.DefaultZoom, Iterations = 256,
        };
        var frame = new RenderRequestDto
        {
            Mode = "image", FractalType = "HenonHeilesBasins", Width = 150, Height = 100, SuppressDecorations = true,
            ThemeName = "HSV", RegionJson = JsonSerializer.Serialize(region),
        };
        Assert.Null(HostFractalRenderEngine.SubRectRefusal(frame));   // precondition

        var whole = await engine.RenderAsync(new TileJobDto { Render = frame }, CancellationToken.None);
        var (_, stop, loops) = await t.StartWorkers(2, w => w.Render = engine.RenderAsync);
        try
        {
            var canvas = new Canvas(frame.Width, frame.Height);
            var r = await LiveClusterFrameRunner.RunAsync(1, frame, true, 64, 0.34, new CoordTransport(t._coord),
                engine.RenderAsync, canvas.Land, CancellationToken.None);
            Assert.True(r.Tiles > 1);
            Assert.True(r.WorkerTiles > 0, "precondition: workers rendered tiles");
            Assert.Equal(whole.Length, canvas.Px.Length);
            int bad = 0;
            for (int i = 0; i < whole.Length; i += 4)
                if (BitConverter.ToUInt32(whole, i) != BitConverter.ToUInt32(canvas.Px, i)) bad++;
            Assert.True(bad == 0, $"{bad} pixels of the merged live frame differ from the frame in one piece");
        }
        finally { await StopWorkers(stop, loops); }
    }
}
