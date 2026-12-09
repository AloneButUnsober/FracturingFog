// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1765 — a job's status never goes back to "planning" after its tile is delivered.
//
// job.submit handed the plan's tiles to the dispatcher and only then wrote JobState =
// "planning". A worker that claimed and delivered the tile in between moved the job on
// (rendering, merging, ready, and the dispatcher retired it) and the late write put it back to
// "planning", where it stayed: the stress run's "state=planning done=1 pending=0 inflight=0
// completed=0" with every tile delivered. Under full-suite load the submitting thread was
// preempted in that window; here the coordinator's test hook holds it there until a worker has
// finished the job, which makes the old order fail every time.

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FracturingFog.Server.Cluster;
using FracturingFog.Server.Cluster.Protocol;
using FracturingFog.Server.Logging;
using FracturingFog.Server.Protocol;
using FracturingFog.Server.Tls;
using FracturingFog.Server.Wire;
using Xunit;

namespace FracturingFog.Server.Tests.Cluster;

public sealed class S1765SubmitStatusRaceTests : IDisposable
{
    private readonly string _root;
    private readonly ClusterLogger _log;
    private readonly JobStore _jobs;
    private readonly ClusterCoordinator _coord;

    public S1765SubmitStatusRaceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"ff-s1765-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_root, "logs"));
        _log = new ClusterLogger(Path.Combine(_root, "logs"));
        _jobs = new JobStore(Path.Combine(_root, "jobs"));
        _coord = new ClusterCoordinator(new WorkerRegistry { HeartbeatIntervalSeconds = 5 }, _log)
        {
            Jobs = _jobs,
            Dispatcher = new TileDispatcher { MaxAttempts = 2 },
            Codec = new RawHeaderCodec(),
            EngineBuildSha = "",
            TileNextHold = TimeSpan.FromMilliseconds(100),
        };
    }

    public void Dispose()
    {
        _log.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private static JsonElement P(object payload) => JsonSerializer.SerializeToElement(payload, JsonRpcFraming.JsonOpts);

    private async Task<string> RegisterAsync(string thumb)
    {
        var o = await _coord.HandleAsync("worker.register", P(new WorkerRegisterDto
        {
            WorkerName = thumb, OsPlatform = "s1765", LogicalCores = 4, ProtocolVersion = "1",
            EngineBuildSha = "", PreferredTilePixels = 64, MaxConcurrentTiles = 1,
        }), CertRole.Worker, thumb, CancellationToken.None);
        Assert.Null(o.ErrorCode);
        return Assert.IsType<WorkerRegisterAckDto>(o.Result).WorkerId;
    }

    // Claims one tile and delivers it.
    private async Task WorkOneTileAsync(string thumb, string workerId, CancellationToken ct)
    {
        while (true)
        {
            var next = await _coord.HandleAsync("tile.next", P(new HeartbeatDto { WorkerId = workerId }),
                CertRole.Worker, thumb, ct);
            if (next.ErrorCode != null || next.Result is not TileNextResultDto { Tile: { } tile }) continue;
            byte[] payload = RawHeaderCodec.BuildTile(tile.Render.Width, tile.Render.Height, fillR: 10, fillG: 64, fillB: 128);
            var d = await _coord.HandleAsync("tile.deliver", P(new TileDeliverDto
            {
                WorkerId = workerId, JobId = tile.JobId, TileId = tile.TileId, PayloadKind = "png",
                Width = tile.Render.Width, Height = tile.Render.Height,
                BytesBase64 = Convert.ToBase64String(payload),
                Sha256 = Convert.ToBase64String(SHA256.HashData(payload)), RenderMs = 1,
            }), CertRole.Worker, thumb, ct);
            Assert.Null(d.ErrorCode);
            return;
        }
    }

    [Fact]
    public async Task A_Tile_Delivered_Before_Submit_Returns_Leaves_The_Job_Ready()
    {
        const string thumb = "S1765-W0";
        string workerId = await RegisterAsync(thumb);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var worker = Task.Run(() => WorkOneTileAsync(thumb, workerId, cts.Token));

        // Hold the submitting thread right after the tiles reach the dispatcher until the
        // worker has delivered the job's only tile and the job is ready.
        string? heldState = null;
        _coord.TilesEnqueuedForTests = jobId =>
        {
            Assert.True(worker.Wait(TimeSpan.FromSeconds(30)), "the worker never delivered the tile");
            heldState = _jobs.ReadStatus(jobId)?.JobState;
        };

        var o = await _coord.HandleAsync("job.submit", P(new JobSubmitDto
        {
            Request = new RenderRequestDto { Mode = "image", FractalType = "Mandelbrot", Width = 64, Height = 64, CenterX = -0.5, CenterY = 0.0, Zoom = 1.0 },
            TilePixelsHint = 64,
        }), CertRole.Client, "s1765-client", CancellationToken.None);
        Assert.True(o.ErrorCode is null, $"job.submit: {o.ErrorCode} {o.ErrorMessage}");
        var ack = Assert.IsType<JobAckDto>(o.Result);
        Assert.Equal(1, ack.TileCount);
        Assert.Equal("ready", heldState);   // the race happened: the job finished inside submit

        var st = Assert.IsType<JobStatusDto>((await _coord.HandleAsync("job.status",
            P(new JobStatusRequestDto { JobId = ack.JobId }), CertRole.Client, "s1765-client", CancellationToken.None)).Result);
        Assert.True(st.JobState == "ready", $"submit moved a finished job back: state={st.JobState} done={st.TilesDone}");
        Assert.True(st.ArtifactReady);
    }
}
