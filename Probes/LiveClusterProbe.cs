// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2200 (U4 of #2195): --liveclusterprobe [W H] [workers]. Live cluster mode in process: a
// real ClusterCoordinator (the live.* calls), N worker tasks that claim, render and deliver
// tiles as FFWorkerAgent does (engine PNG, decoded by the cluster codec, raw BGRA back), and
// the client's LiveClusterFrameRunner rendering its share the same way. Per rep:
//   - Local: the whole frame rendered here in one piece (the frame the live view would show);
//   - Cluster: the same frame through the live calls, with this machine's share learned from
//     the previous rep's tile rates (as LiveClusterService does);
// then the speed-up, tiles per side, ms a tile per worker, and the pixels of the merged frame
// that differ from the frame in one piece (U3 parity). Every worker runs on this machine, so
// the speed-up shows the protocol's overhead and how well tiles fill idle cores, not what
// separate machines give: for that, use the Remote Render form's status line against a real
// master. FF_LIVECLUSTER_TYPE picks the family (default HenonHeilesBasins; it must split into
// exact tiles), FF_LIVECLUSTER_TILE the tile size (default 192), FF_LIVECLUSTER_REPS the reps
// (default 3). Exit 0 = every merged frame equals the frame in one piece.
//
// Run from a Release build:  FracturingFog.com --liveclusterprobe 1280 720 2

using System;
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

namespace FracturingFog
{
    internal static class LiveClusterProbe
    {
        public static int Run(string[] args)
        {
            int w = args.Length > 2 && int.TryParse(args[1], out var pw) ? pw : 1280;
            int h = args.Length > 2 && int.TryParse(args[2], out var ph) ? ph : 720;
            int workers = args.Length > 3 && int.TryParse(args[3], out var pn) ? Math.Max(1, pn) : 2;
            string typeName = Environment.GetEnvironmentVariable("FF_LIVECLUSTER_TYPE") is { Length: > 0 } t ? t : "HenonHeilesBasins";
            int tilePx = int.TryParse(Environment.GetEnvironmentVariable("FF_LIVECLUSTER_TILE"), out var tp) ? tp : 192;
            int reps = int.TryParse(Environment.GetEnvironmentVariable("FF_LIVECLUSTER_REPS"), out var rp) ? Math.Max(1, rp) : 3;
            try { return RunAsync(w, h, workers, typeName, tilePx, reps).GetAwaiter().GetResult(); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"liveclusterprobe failed: {ex}");
                return 1;
            }
        }

        private static JsonElement P(object o) => JsonSerializer.SerializeToElement(o, JsonRpcFraming.JsonOpts);

        private static async Task<int> RunAsync(int w, int h, int workerCount, string typeName, int tilePx, int reps)
        {
            if (!Enum.TryParse<FractalType>(typeName, ignoreCase: true, out var type))
            {
                Console.Error.WriteLine($"liveclusterprobe: unknown fractal type '{typeName}'");
                return 2;
            }
            try { ColorPalette.LoadUserThemes(); } catch { }

            var region = new FractalRegion { Name = "liveclusterprobe", FractalType = type, CenterX = 0, CenterY = 0, Iterations = 256 };
            if (type == FractalType.HenonHeilesBasins) region.Zoom = HenonHeilesCalculator.DefaultZoom;
            var frame = new RenderRequestDto
            {
                Mode = "image", FractalType = type.ToString(), Width = w, Height = h, SuppressDecorations = true,
                ThemeName = "HSV", RegionJson = JsonSerializer.Serialize(region), ReturnMode = "inline",
            };
            if (HostFractalRenderEngine.SubRectRefusal(frame) is { } why)
            {
                Console.Error.WriteLine($"liveclusterprobe: {type} does not split into exact tiles ({why})");
                return 2;
            }

            string root = Path.Combine(Path.GetTempPath(), $"ff-liveclusterprobe-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            using var log = new ClusterLogger(root);
            var codec = new SkiaClusterImageCodec();
            var coord = new ClusterCoordinator(new WorkerRegistry { HeartbeatIntervalSeconds = 5 }, log)
            {
                Dispatcher = new TileDispatcher(), Codec = codec, EngineBuildSha = "",
                TileNextHold = TimeSpan.FromMilliseconds(250), SubRectPolicy = HostFractalRenderEngine.SubRectRefusal,
                ThemeTilePolicy = HostFractalRenderEngine.ThemeTileRefusal,
            };
            var local = new EngineLiveTileRenderer(new HostFractalRenderEngine(), codec, Path.Combine(root, "local"));

            Console.WriteLine($"liveclusterprobe: {type} {w}x{h}, {workerCount} in-process worker(s), tile {tilePx} px, {reps} rep(s), {Environment.ProcessorCount} logical cores");

            using var stop = new CancellationTokenSource();
            var loops = new List<Task>();
            for (int i = 0; i < workerCount; i++)
            {
                string thumb = $"PROBE{i:D2}" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
                var reg = await coord.HandleAsync("worker.register", P(new WorkerRegisterDto
                {
                    WorkerName = $"probe-{i + 1}", OsPlatform = "win", LogicalCores = Environment.ProcessorCount,
                    ProtocolVersion = "1", EngineBuildSha = "",
                }), CertRole.Worker, thumb, CancellationToken.None);
                string id = ((WorkerRegisterAckDto)reg.Result!).WorkerId;
                var engine = new EngineLiveTileRenderer(new HostFractalRenderEngine(), codec, Path.Combine(root, $"w{i}"));
                loops.Add(Task.Run(() => WorkerLoop(coord, id, thumb, engine, stop.Token)));
            }

            int failures = 0;
            double share = 1.0 / (workerCount + 1);
            var localMs = new List<double>();
            var clusterMs = new List<double>();
            var transport = new InProcessTransport(coord);
            try
            {
                for (int rep = 1; rep <= reps; rep++)
                {
                    var sw = Stopwatch.StartNew();
                    var whole = await local.RenderAsync(new TileJobDto { Render = frame }, CancellationToken.None);
                    double lms = sw.Elapsed.TotalMilliseconds;
                    localMs.Add(lms);

                    var merged = new byte[whole.Length];
                    var r = await LiveClusterFrameRunner.RunAsync(rep, frame, subRect: true, tilePx, share, transport,
                        local.RenderAsync, tile =>
                        {
                            int tw = tile.Tile.Render.Width;
                            for (int y = 0; y < tile.Tile.Render.Height; y++)
                                Buffer.BlockCopy(tile.Bgra, y * tw * 4, merged, ((tile.Tile.OffsetY + y) * w + tile.Tile.OffsetX) * 4, tw * 4);
                        }, CancellationToken.None);
                    clusterMs.Add(r.WallMs);

                    int diff = 0;
                    for (int i = 0; i < whole.Length; i += 4)
                        if (BitConverter.ToUInt32(whole, i) != BitConverter.ToUInt32(merged, i)) diff++;
                    if (diff != 0 || r.NoWorkers || r.TransportFailed) failures++;

                    var perWorker = string.Join(", ", r.WorkerTileMs.OrderBy(k => k.Key)
                        .Select(k => $"{k.Key} {k.Value.Count} tiles {k.Value.Average():0} ms/tile"));
                    string mine = r.LocalTileMs.Count > 0 ? $"{r.LocalTileMs.Average():0} ms/tile" : "-";
                    Console.WriteLine($"  rep {rep}: Local {lms:0} ms, Cluster {r.WallMs} ms ({lms / Math.Max(1, r.WallMs):0.00}x), " +
                        $"share {share:0.00}, tiles {r.Tiles} = here {r.LocalTiles} ({mine}) + workers {r.WorkerTiles} [{perWorker}], " +
                        $"pixels differing {diff}");

                    // This machine's share for the next frame: its fraction of the tiles a second.
                    if (r.LocalTileMs.Count > 0 && r.WorkerTileMs.Count > 0)
                    {
                        double mineRate = 1000.0 / Math.Max(1, r.LocalTileMs.Average());
                        double theirs = r.WorkerTileMs.Values.Sum(v => 1000.0 / Math.Max(1, v.Average()));
                        share = Math.Clamp(mineRate / (mineRate + theirs), 0.05, 0.95);
                    }
                }
            }
            finally
            {
                stop.Cancel();
                try { await Task.WhenAll(loops).WaitAsync(TimeSpan.FromSeconds(30)); } catch { }
                try { Directory.Delete(root, recursive: true); } catch { }
            }

            double Median(List<double> v) { var s = v.OrderBy(x => x).ToList(); return s[s.Count / 2]; }
            double lm = Median(localMs), cm = Median(clusterMs);
            Console.WriteLine($"  median: Local {lm:0} ms, Cluster {cm:0} ms, speed-up {lm / Math.Max(1, cm):0.00}x " +
                "(workers share this machine's cores: separate machines are the real case)");
            Console.WriteLine(failures == 0 ? "PASS: every merged frame equals the frame in one piece" : $"FAIL: {failures} rep(s) differ or lost the cluster");
            return failures == 0 ? 0 : 1;
        }

        private static async Task WorkerLoop(ClusterCoordinator coord, string id, string thumb, EngineLiveTileRenderer engine, CancellationToken stop)
        {
            while (!stop.IsCancellationRequested)
            {
                ClusterDispatchOutcome o;
                try { o = await coord.HandleAsync("tile.next", P(new HeartbeatDto { WorkerId = id }), CertRole.Worker, thumb, stop); }
                catch (OperationCanceledException) { return; }
                if (o.Result is not TileNextResultDto { Tile: { } tile }) continue;
                var sw = Stopwatch.StartNew();
                byte[] px;
                try { px = await engine.RenderAsync(tile, CancellationToken.None); }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"  worker {id}: tile {tile.TileId} failed: {ex.GetType().Name}: {ex.Message}");
                    await coord.HandleAsync("tile.error", P(new TileErrorDto
                    { WorkerId = id, JobId = tile.JobId, TileId = tile.TileId, Code = "engine-failed", Message = ex.Message }),
                        CertRole.Worker, thumb, CancellationToken.None);
                    continue;
                }
                var d = await coord.HandleAsync("tile.deliver", P(new TileDeliverDto
                {
                    WorkerId = id, JobId = tile.JobId, TileId = tile.TileId, PayloadKind = "rgba",
                    Width = tile.Render.Width, Height = tile.Render.Height, BytesBase64 = "",
                    Sha256 = Convert.ToBase64String(SHA256.HashData(px)), RenderMs = sw.ElapsedMilliseconds,
                }), CertRole.Worker, thumb, CancellationToken.None, px);
                if (d.ErrorCode != null || d.Result is TileDeliverAckDto { Accepted: false })
                    Console.Error.WriteLine($"  worker {id}: tile {tile.TileId} refused: {d.ErrorCode ?? (d.Result as TileDeliverAckDto)?.RefuseReason}");
            }
        }

        /// <summary>The live calls straight against the coordinator, as a client cert makes them.</summary>
        private sealed class InProcessTransport : ILiveClusterTransport
        {
            private readonly ClusterCoordinator _c;
            public InProcessTransport(ClusterCoordinator c) => _c = c;

            private async Task<(object Result, byte[]? Bin)> Call(string method, object dto)
            {
                var o = await _c.HandleAsync(method, P(dto), CertRole.Client, "", CancellationToken.None);
                if (o.ErrorCode != null) throw new InvalidOperationException($"{method}: [{o.ErrorCode}] {o.ErrorMessage}");
                return (o.Result!, o.ResultBinary);
            }

            public async Task<LiveAckDto> SubmitAsync(LiveSubmitDto submit, CancellationToken ct)
                => (LiveAckDto)(await Call("live.submit", submit)).Result;

            public async Task<(LivePollResultDto Result, byte[] Pixels)> PollAsync(string liveId, int waitMs, CancellationToken ct)
            {
                var (r, bin) = await Call("live.poll", new LivePollDto { LiveId = liveId, WaitMs = waitMs });
                return ((LivePollResultDto)r, bin ?? Array.Empty<byte>());
            }

            public async Task<IReadOnlyList<int>> TakeAsync(string liveId, IReadOnlyList<int> tileIds, CancellationToken ct)
                => ((LiveTakeResultDto)(await Call("live.take", new LiveTakeDto { LiveId = liveId, TileIds = tileIds.ToList() })).Result).Taken;

            public async Task CancelAsync(string liveId, CancellationToken ct)
                => await Call("live.cancel", new LiveCancelDto { LiveId = liveId });
        }
    }
}
