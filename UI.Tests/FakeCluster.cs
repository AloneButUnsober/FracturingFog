// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using FracturingFog.Client;
using FracturingFog.Server.Cluster.Protocol;

namespace FracturingFog.UI.Tests;

/// <summary>A cluster master that lives in the test (#2508). Also used by Tools/FormRegression, so every
/// number and time is fixed.</summary>
internal sealed class FakeCluster : IClusterAdmin
{
    public const long Clock = 1_800_000_000;

    public ClusterStatusDto Status { get; set; } = new()
    {
        ServerUnixSeconds = Clock, HeartbeatIntervalSeconds = 5, LiveWorkerCount = 3,
        Workers =
        {
            Worker("w1", "ws-01", tiles: 3, cpu: 72), Worker("w2", "ws-02", cpu: 18, os: "Linux", cores: 32),
            Worker("w3", "nas", cpu: -1, os: "Linux", cores: 4, silent: 41, speed: 0), Worker("w4", "laptop", cpu: 2, cores: 8, quiesced: true),
        },
    };

    public List<JobSummaryDto> Jobs { get; } =
    [
        Job("7F3K9QX2", "rendering", 64, done: 64, inFlight: 3), Job("5B1M7TZ8", "queued", 0, mode: "video"),
        Job("2C9P4RW6", "ready", 100, done: 100, bytes: 48_300_000), Job("8D2N6VY1", "failed", 41, done: 41, mode: "video", why: "merge-failed: no space left"),
    ];

    public ClusterConfigDto Config { get; set; } = new()
    {
        ClusterMaxJobs = 0, ClusterArtifactRetentionMinutes = 60, ClusterTileTargetPixels = 0,
        ClientCallPerMinute = 600, ClientCallBurst = 30, WorkerTileNextPerMinute = 600, WorkerTileNextBurst = 30,
    };

    /// <summary>What was asked, in order.</summary>
    public List<string> Asked { get; } = new();
    public Exception? Fails { get; set; }
    /// <summary>The answer to a change of the settings, where it differs from what was asked for.</summary>
    public Action<ClusterConfigDto>? Bend { get; set; }

    public Task<IClusterAdmin> Connect() { Asked.Add("connect"); return Fails != null ? Task.FromException<IClusterAdmin>(Fails) : Task.FromResult<IClusterAdmin>(this); }

    public static WorkerSummaryDto Worker(string id, string name, int tiles = 0, double cpu = 0, string os = "Windows", int cores = 16, int silent = 2, double speed = 3.4, bool quiesced = false) => new()
    {
        WorkerId = id, WorkerName = name, OsPlatform = os, CpuModel = "A processor", LogicalCores = cores, TotalRamBytes = 64L << 30, FreeRamBytes = 41L << 30,
        Gpus = { "A graphics card" }, MaxConcurrentTiles = 4, PreferredTilePixels = 512, TilesInFlight = tiles, CpuPercent = cpu, LastNote = "",
        LastHeartbeatUnixSeconds = Clock - silent, RegisteredAtUnixSeconds = Clock - 7200, Quiesced = quiesced, EmaMsPerKilopixel = speed, TileSamples = 120,
        SupportedFractalTypes = { "Mandelbrot", "Julia", "Mandelbulb" }, EngineBuildSha = "abc1234", ProtocolVersion = "2",
    };

    public static JobSummaryDto Job(string id, string state, double percent, int done = 0, int inFlight = 0, string mode = "image", long bytes = 0, string? why = null) => new()
    {
        JobId = id, JobState = state, ProgressPercent = percent, TilesTotal = 100, TilesDone = done, TilesInFlight = inFlight, Mode = mode,
        CreatedUnixMs = (Clock - 900) * 1000, LastUpdateUnixMs = (Clock - 5) * 1000, ArtifactBytes = bytes, ArtifactExt = bytes > 0 ? ".png" : null, FailReason = why,
    };

    public Task<ClusterStatusDto> GetClusterStatusAsync(int? recentJobLimit, CancellationToken ct) { Asked.Add("status"); Status.Jobs = Jobs; return Task.FromResult(Status); }

    public Task<JobListDto> ListJobsAsync(int? limit, bool? includeTerminal, string? stateFilter, CancellationToken ct)
    {
        Asked.Add($"jobs {limit} {includeTerminal} {stateFilter ?? "any"}");
        var some = Jobs.Where(j => (includeTerminal != false || j.JobState is not ("ready" or "failed" or "cancelled")) && (stateFilter == null || j.JobState == stateFilter));
        return Task.FromResult(new JobListDto { TotalCount = Jobs.Count, Jobs = some.Take(limit ?? 50).ToList() });
    }

    public Task<JobTileMapDto> GetJobTileMapAsync(string jobId, CancellationToken ct)
    {
        Asked.Add("tiles " + jobId);
        var j = Jobs.Single(x => x.JobId == jobId);
        var d = new JobTileMapDto { JobId = jobId, JobState = j.JobState, Mode = j.Mode, TilesTotal = 100, TilesDone = j.TilesDone, TilesInFlight = j.TilesInFlight };
        if (j.Mode == "image") (d.ImageWidth, d.ImageHeight) = (1600, 900);
        for (int i = 0; i < 100; i++)
        {
            string state = i < j.TilesDone ? "completed" : i < j.TilesDone + j.TilesInFlight ? "inflight" : "pending";
            d.Tiles.Add(new TileMapEntryDto { TileId = i, State = state, WorkerId = state == "pending" ? null : i % 3 == 0 ? "w2" : "w1", OffsetX = i % 10 * 160, OffsetY = i / 10 * 90, Width = 160, Height = 90 });
        }
        return Task.FromResult(d);
    }

    public Task<WorkerQuiesceAckDto> SetWorkerQuiescedAsync(string workerId, bool quiesced, CancellationToken ct)
    {
        Asked.Add($"quiesce {workerId} {quiesced}");
        var w = Status.Workers.Single(x => x.WorkerId == workerId);
        bool before = w.Quiesced; w.Quiesced = quiesced;
        return Task.FromResult(new WorkerQuiesceAckDto { WorkerId = workerId, PreviousState = before, CurrentState = quiesced });
    }

    public Task<WorkerKillAckDto> KillWorkerAsync(string workerId, CancellationToken ct)
    {
        Asked.Add("kill " + workerId);
        return Task.FromResult(new WorkerKillAckDto { WorkerId = workerId, Removed = Status.Workers.RemoveAll(x => x.WorkerId == workerId) > 0 });
    }

    public Task<ClusterConfigDto> GetClusterConfigAsync(CancellationToken ct) { Asked.Add("settings"); return Task.FromResult(Copy()); }

    public Task<ClusterConfigDto> SetClusterConfigAsync(int? maxJobs, int? artifactRetentionMinutes, int? tileTargetPixels, CancellationToken ct,
        int? clientCallPerMinute = null, int? clientCallBurst = null, int? workerTileNextPerMinute = null, int? workerTileNextBurst = null)
    {
        Asked.Add("set " + string.Join(",", new[] { maxJobs, artifactRetentionMinutes, tileTargetPixels, clientCallPerMinute, clientCallBurst, workerTileNextPerMinute, workerTileNextBurst }.Select(v => v?.ToString() ?? "-")));
        var c = Config;
        c.ClusterMaxJobs = maxJobs ?? c.ClusterMaxJobs; c.ClusterArtifactRetentionMinutes = artifactRetentionMinutes ?? c.ClusterArtifactRetentionMinutes;
        c.ClusterTileTargetPixels = tileTargetPixels ?? c.ClusterTileTargetPixels; c.ClientCallPerMinute = clientCallPerMinute ?? c.ClientCallPerMinute;
        c.ClientCallBurst = clientCallBurst ?? c.ClientCallBurst; c.WorkerTileNextPerMinute = workerTileNextPerMinute ?? c.WorkerTileNextPerMinute;
        c.WorkerTileNextBurst = workerTileNextBurst ?? c.WorkerTileNextBurst;
        Bend?.Invoke(c);
        return Task.FromResult(Copy());
    }

    private ClusterConfigDto Copy() => new()
    {
        ClusterMaxJobs = Config.ClusterMaxJobs, ClusterArtifactRetentionMinutes = Config.ClusterArtifactRetentionMinutes, ClusterTileTargetPixels = Config.ClusterTileTargetPixels,
        ClientCallPerMinute = Config.ClientCallPerMinute, ClientCallBurst = Config.ClientCallBurst, WorkerTileNextPerMinute = Config.WorkerTileNextPerMinute, WorkerTileNextBurst = Config.WorkerTileNextBurst,
    };

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
