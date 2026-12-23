// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2200 (U4 of #2195) — which frames the live view hands to the cluster: never a cheap
// one, never one this machine renders on its GPU, never a family that does not split
// exactly, and not while the cluster is measured slower than this machine.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Client.LiveCluster;
using FracturingFog.Render;
using FracturingFog.Server.Cluster;
using FracturingFog.Server.Cluster.Protocol;
using FracturingFog.Server.Logging;
using FracturingFog.Server.Protocol;
using FracturingFog.Server.Tls;
using FracturingFog.Server.Wire;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests.Cluster;

// Timed async waits on the thread pool: run after the parallel phase, alone (#1793; the
// park test overran its 60 s timeout in a full suite while other tests held pool threads).
[Collection(SerialLoadSensitiveCollection.Name)]
public sealed class S2200LiveClusterServiceTests : IDisposable
{
    private const int Timeout = 60_000;
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"ff-2200s-{Guid.NewGuid():N}");
    private readonly ClusterLogger _log;
    private readonly ClusterCoordinator _coord;

    public S2200LiveClusterServiceTests()
    {
        Directory.CreateDirectory(_root);
        _log = new ClusterLogger(_root);
        _coord = new ClusterCoordinator(new WorkerRegistry { HeartbeatIntervalSeconds = 5 }, _log)
        {
            Dispatcher = new TileDispatcher(), SubRectPolicy = _ => null, TileNextHold = TimeSpan.FromMilliseconds(200),
        };
    }

    public void Dispose()
    {
        _log.Dispose();
        try { Directory.Delete(_root, true); } catch { }
    }

    private static JsonElement P(object o) => JsonSerializer.SerializeToElement(o, JsonRpcFraming.JsonOpts);

    private sealed class Transport : ILiveClusterTransport
    {
        private readonly ClusterCoordinator _c;
        public Transport(ClusterCoordinator c) => _c = c;
        private async Task<(object, byte[]?)> Call(string m, object dto)
        {
            var o = await _c.HandleAsync(m, P(dto), CertRole.Client, "", CancellationToken.None);
            if (o.ErrorCode != null) throw new InvalidOperationException(o.ErrorCode);
            return (o.Result!, o.ResultBinary);
        }
        public async Task<LiveAckDto> SubmitAsync(LiveSubmitDto s, CancellationToken ct) => (LiveAckDto)(await Call("live.submit", s)).Item1;
        public async Task<(LivePollResultDto Result, byte[] Pixels)> PollAsync(string id, int waitMs, CancellationToken ct)
        {
            var (r, b) = await Call("live.poll", new LivePollDto { LiveId = id, WaitMs = waitMs });
            return ((LivePollResultDto)r, b ?? Array.Empty<byte>());
        }
        public async Task<System.Collections.Generic.IReadOnlyList<int>> TakeAsync(string id, System.Collections.Generic.IReadOnlyList<int> ids, CancellationToken ct)
            => ((LiveTakeResultDto)(await Call("live.take", new LiveTakeDto { LiveId = id, TileIds = ids.ToList() })).Item1).Taken;
        public async Task CancelAsync(string id, CancellationToken ct) => await Call("live.cancel", new LiveCancelDto { LiveId = id });
    }

    private static byte[] Solid(TileJobDto t) => Enumerable.Repeat((byte)0x7F, t.Render.Width * t.Render.Height * 4).ToArray();

    private async Task<(CancellationTokenSource Stop, Task Loop)> StartWorker(TimeSpan delay)
    {
        string thumb = "AB" + Guid.NewGuid().ToString("N")[..8];
        var reg = await _coord.HandleAsync("worker.register", P(new WorkerRegisterDto
        { WorkerName = "w1", OsPlatform = "win", LogicalCores = 4, ProtocolVersion = "1", EngineBuildSha = "" }),
            CertRole.Worker, thumb, CancellationToken.None);
        string id = ((WorkerRegisterAckDto)reg.Result!).WorkerId;
        var stop = new CancellationTokenSource();
        var loop = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                var o = await _coord.HandleAsync("tile.next", P(new HeartbeatDto { WorkerId = id }), CertRole.Worker, thumb, stop.Token);
                if (o.Result is not TileNextResultDto { Tile: { } tile }) continue;
                try { await Task.Delay(delay, stop.Token); } catch (OperationCanceledException) { return; }
                var px = Solid(tile);
                await _coord.HandleAsync("tile.deliver", P(new TileDeliverDto
                {
                    WorkerId = id, JobId = tile.JobId, TileId = tile.TileId, PayloadKind = "rgba",
                    Width = tile.Render.Width, Height = tile.Render.Height, Sha256 = Convert.ToBase64String(SHA256.HashData(px)),
                    RenderMs = (long)delay.TotalMilliseconds,
                }), CertRole.Worker, thumb, CancellationToken.None, px);
            }
        });
        return (stop, loop);
    }

    private static LiveClusterService Service(Func<RenderRequestDto, string?>? refusal = null, TimeSpan localDelay = default)
        => new((in LiveClusterQuery q, out string? why) =>
            {
                why = null;
                return new RenderRequestDto { Mode = "image", FractalType = q.State.FractalType.ToString(), Width = q.Width, Height = q.Height };
            },
            refusal ?? (_ => null),
            async (t, ct) => { if (localDelay > TimeSpan.Zero) await Task.Delay(localDelay, ct); return Solid(t); });

    private static LiveClusterQuery Query(double estMs, bool gpu = false, FractalType type = FractalType.HenonHeilesBasins, long id = 1)
        => new(id, new FractalViewState { FractalType = type }, 120, 80, estMs, gpu);

    private Func<CancellationToken, Task<ILiveClusterTransport>> Connect()
        => _ => Task.FromResult<ILiveClusterTransport>(new Transport(_coord));

    [Fact]
    public void A_Cheap_Frame_A_Gpu_Frame_And_A_Disabled_Mode_Are_Never_Offered()
    {
        var s = Service();
        s.Configure(new LiveClusterSettings(true, ThresholdMs: 300), Connect());
        Assert.False(s.Wants(Query(120)));               // under the threshold: never touches the network
        Assert.True(s.Wants(Query(900)));
        Assert.False(s.Wants(Query(900, gpu: true)));    // this machine's GPU frame stays here
        Assert.False(s.Wants(Query(0)));                 // not measured yet
        s.Configure(new LiveClusterSettings(false, ThresholdMs: 300), Connect());
        Assert.False(s.Wants(Query(900)));
        s.Configure(new LiveClusterSettings(true, ThresholdMs: 300), null);
        Assert.False(s.Wants(Query(900)));               // no connection
    }

    [Fact(Timeout = Timeout)]
    public async Task A_Family_That_Does_Not_Split_Is_Declined_And_Remembered()
    {
        var s = Service(refusal: _ => "it reads its neighbours");
        s.Configure(new LiveClusterSettings(true, 100), Connect());
        string? status = null;
        s.StatusChanged += (_, t) => status = t;
        var q = Query(500);
        Assert.Equal(LiveClusterOutcome.Declined, await Task.Run(() => s.Render(q, (_, _, _, _, _, _) => { }, CancellationToken.None)));
        Assert.Contains("neighbours", status);
        Assert.False(s.Wants(q));
    }

    [Fact(Timeout = Timeout)]
    public async Task No_Worker_Declines_And_Parks_The_Cluster()
    {
        var s = Service();
        s.Configure(new LiveClusterSettings(true, 100), Connect());
        var q = Query(500);
        Assert.Equal(LiveClusterOutcome.Declined, await Task.Run(() => s.Render(q, (_, _, _, _, _, _) => { }, CancellationToken.None)));
        Assert.False(s.Wants(q));   // asks again only after the park
    }

    // Never slower than this machine: a cluster measured slower than the local estimate twice
    // in a row is parked for that view.
    [Fact(Timeout = Timeout)]
    public async Task A_Cluster_Slower_Than_This_Machine_Is_Parked()
    {
        var (stop, loop) = await StartWorker(TimeSpan.FromMilliseconds(120));
        try
        {
            var s = Service(localDelay: TimeSpan.FromMilliseconds(120));
            s.Configure(new LiveClusterSettings(true, ThresholdMs: 50, TilePixels: 64), Connect());
            string status = "";
            s.StatusChanged += (_, t) => status = t;
            var q = Query(60);   // this machine "takes 60 ms": the cluster frame takes far longer
            int tiles = 0;
            LiveClusterTileSink sink = (_, _, _, _, _, _) => Interlocked.Increment(ref tiles);
            Assert.True(s.Wants(q));
            Assert.Equal(LiveClusterOutcome.Completed, await Task.Run(() => s.Render(q, sink, CancellationToken.None)));
            Assert.Contains("ms/tile", status);       // per-worker tile times in the status
            Assert.True(s.Wants(q));                  // one slow frame is not yet a verdict
            Assert.Equal(LiveClusterOutcome.Completed, await Task.Run(() => s.Render(q, sink, CancellationToken.None)));
            Assert.False(s.Wants(q));                 // two in a row: parked
            Assert.True(s.Wants(Query(60) with { Width = 240 }));   // another view's settings are not
            Assert.Equal(2 * s.LastFrame!.Tiles, tiles);
        }
        finally
        {
            stop.Cancel();
            try { await loop.WaitAsync(TimeSpan.FromSeconds(10)); } catch { }
        }
    }
}
