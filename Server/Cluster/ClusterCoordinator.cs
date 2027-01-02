// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Server/Cluster/ClusterCoordinator.cs
// Master-side implementation of IClusterCoordinator. Owns the
// WorkerRegistry, ClusterLogger, JobStore, TileDispatcher and the per-
// job ArtifactMerger map; routes individual methods to small per-method
// handlers.
//
// Phase D-1: worker.register, worker.heartbeat, tile.next (always
// returns wait-again).
// Phase D-2 adds: job.submit, job.status, job.fetch, job.cancel,
// tile.deliver, tile.error — plus real tile dispatch through tile.next.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Server.Cluster.Protocol;
using FracturingFog.Server.Logging;
using FracturingFog.Server.Protocol;
using FracturingFog.Server.Tls;
using FracturingFog.Server.Wire;

namespace FracturingFog.Server.Cluster;

public sealed partial class ClusterCoordinator : IClusterCoordinator
{
    /// <summary>Engine build SHA the master itself was compiled against.
    /// Workers must match exactly; mismatch is refused at register time
    /// per risk #7 in the dev plan. Caller sets this from its own engine
    /// assembly InformationalVersion.</summary>
    public string EngineBuildSha { get; init; } = "";

    /// <summary>Wire protocol versions the master accepts. Currently just
    /// "1"; bump when introducing a breaking envelope/method change.</summary>
    public IReadOnlyCollection<string> AcceptedProtocolVersions { get; init; } = new[] { "1" };

    /// <summary>How long tile.next holds the long-poll before returning
    /// wait-again. Lower values = more polling churn; higher values = a
    /// laggier reaction to admin worker.kill / shutdown. 10 s matches
    /// the value advertised in WorkerRegisterAckDto.</summary>
    // Shorter than the three heartbeats after which a worker counts as lost: a worker that waits here sends
    // none, so at 30 seconds every idle worker was lost half of the time (#2509).
    public TimeSpan TileNextHold { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>A worker that answers, or that has tiles: it sends no heartbeat while it renders one. Its tiles
    /// are taken back when its connection closes (#1160).</summary>
    private bool IsLive(WorkerEntry w)
        => Registry.NowUtc() - w.LastHeartbeatUtc <= TimeSpan.FromSeconds(Registry.HeartbeatIntervalSeconds * 3) || Dispatcher?.InFlightOf(w.WorkerId) > 0;

    /// <summary>Chunk size used by job.fetch streaming. Mirrors the
    /// single-server render chunk size so client-side reassembly logic
    /// can be shared.</summary>
    public int FetchChunkBytes { get; init; } = 1 * 1024 * 1024;

    /// <summary>D-4b — backpressure gate. tile.next holds a video tile
    /// when the per-job streaming ffmpeg encoder has fallen this many
    /// frames behind the wire delivery. Default 64 matches the dev-plan
    /// §7.9 recommendation. Higher = more frames buffered on disk
    /// (faster workers, more memory pressure); lower = stricter pacing
    /// (tighter wall-clock between deliver and encode).</summary>
    public int MaxFrameQueueDepth { get; init; } = 64;

    /// <summary>D-5e — cap on concurrent non-terminal jobs. 0 = unlimited.
    /// job.submit beyond this returns "queue-full". Live-mutable through
    /// cluster.config.set so the admin UI can dial it without a master
    /// restart.</summary>
    public int ClusterMaxJobs { get; set; } = 0;

    /// <summary>D-5e — retention window for terminal jobs. Drives the
    /// <see cref="JobStore.EvictExpired"/> sweep that ClusterEntry runs on
    /// a minute timer. 0 = never evict. Live-mutable.</summary>
    public int ClusterArtifactRetentionMinutes { get; set; } = 60;

    /// <summary>D-5e — default per-tile pixel side handed to
    /// <see cref="TilePlanner.PlanImage"/> when the client supplies no
    /// hint and the registry has no learned EMA / worker hints. 0 = use
    /// <see cref="TilePlanner.DefaultTilePixels"/>. Live-mutable.</summary>
    public int ClusterTileTargetPixels { get; set; } = 0;

    /// <summary>D-5e — invoked after a successful cluster.config.set so the
    /// host (ClusterEntry) can persist the new values to server-config.json.
    /// Null = in-memory only; admin UI changes vanish on master restart.</summary>
    public Action<ClusterConfigDto>? PersistConfig { get; init; }

    /// <summary>D-6c1 — per-IP client-call per-minute cap. Mirrors
    /// <see cref="ServerConfig.ClientCallPerMinute"/>; live-mutable via
    /// cluster.config.set. 0 = limiter disabled for the client role.</summary>
    public int ClientCallPerMinute { get; set; } = 600;

    /// <summary>D-6c1 — client-call burst allowance. Live-mutable.</summary>
    public int ClientCallBurst { get; set; } = 30;

    /// <summary>D-6c1 — per-thumbprint worker tile.next per-minute cap.
    /// Live-mutable. 0 = limiter disabled for the worker role.</summary>
    public int WorkerTileNextPerMinute { get; set; } = 600;

    /// <summary>D-6c1 — worker tile.next burst allowance. Live-mutable.</summary>
    public int WorkerTileNextBurst { get; set; } = 30;

    /// <summary>D-6c1 — invoked after a cluster.config.set call mutates the
    /// rate-limit knobs so the host can apply the new values to the active
    /// <see cref="Guard.RoleAwareRateLimiter"/> on FFServer. Set after the
    /// FFServer is built (ClusterCoordinator is constructed first, then
    /// passed into FFServer, so this is wired post-construction rather
    /// than via init-only). Null = config changes persist + take effect
    /// only after a master restart.</summary>
    public Action<int, int, int, int>? ApplyRoleLimiterChange { get; set; }

    public WorkerRegistry  Registry   { get; }
    public JobStore?       Jobs       { get; init; }
    public TileDispatcher? Dispatcher { get; init; }
    public IClusterImageCodec? Codec { get; init; }

    /// <summary>D-6b — host-side hook that computes a Mandelbrot DD
    /// reference orbit. Wired by ClusterEntry from the Engine assembly so
    /// the Server library stays UI- and Engine-free. Null = orbit caching
    /// disabled (every tile recomputes its orbit, legacy D-2..D-5
    /// behaviour). When set, image jobs that
    /// <see cref="TilePlanner.QualifiesForSharedReferenceOrbit"/> get one
    /// orbit computed up-front and the blob attached to every tile.
    ///
    /// Args: full submit request (so the provider can pick DD / QD / OD
    /// from the zoom + read X2..X7 limbs out of CenterX2/3 etc.),
    /// resolved maxIter.
    /// Returns: encoded blob bytes + orbit's maxIter cap. Null return =
    /// provider declined (compute failed, out-of-range centre, etc.); the
    /// job falls back to per-tile compute.
    ///
    /// D-6b2 widened the signature from <c>(cx, cxLo, cy, cyLo, maxIter)</c>
    /// to <c>(RenderRequestDto, maxIter)</c> so the host can pull the
    /// upper QD/OD centre limbs straight off the submission rather than
    /// us re-deriving them from the Hi/Lo pair (which loses precision at
    /// zoom &gt; 1e25).</summary>
    public Func<RenderRequestDto, int, (byte[] Blob, int MaxIter)?>? ReferenceOrbitProvider { get; init; }

    /// <summary>#2199 — host-side check for an image whose fractal type the classic planner
    /// cannot tile (<see cref="TilePlanner.ValidateForTiling"/>): returns null when the family
    /// renders exact sub-rectangles under the request's settings (the job is then planned
    /// with <see cref="TilePlanner.PlanImageSubRect"/>), else why not. Wired by ClusterEntry
    /// from the Engine (SubRectTiling); null = such types are refused, as before.</summary>
    public Func<RenderRequestDto, string?>? SubRectPolicy { get; init; }

    /// <summary>#2266 — the host's check that an image may be split into tiles at all with the request's
    /// theme: null when it may, else why not (a theme that equalises over the whole frame would show
    /// seams). Wired by ClusterEntry; null = no check.</summary>
    public Func<RenderRequestDto, string?>? ThemeTilePolicy { get; init; }

    /// <summary>#1765 — test hook: runs on the submitting thread right after a job's tiles
    /// reach the dispatcher (a worker may claim them from then on). Null in the product.</summary>
    internal Action<string>? TilesEnqueuedForTests { get; set; }

    private readonly ClusterLogger _log;
    private readonly ConcurrentDictionary<string, ArtifactMerger> _mergers =
        new(StringComparer.Ordinal);

    /// <summary>D-4b — per-video-job streaming encoder pipelines. Created
    /// on job.submit when (a) RenderRequest.Lossless maps to a real
    /// codec preset AND (b) ffmpeg is on disk. Absent entries mean the
    /// video job falls back to the D-4a frames-manifest stub.</summary>
    private readonly ConcurrentDictionary<string, VideoFramePipeline> _videoPipelines =
        new(StringComparer.Ordinal);

    /// <summary>D-4b — token sources backing each pipeline. Cancelled on
    /// job cancel / coordinator shutdown so the encoder subprocess dies
    /// promptly instead of waiting on a dead frame source.</summary>
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _videoCts =
        new(StringComparer.Ordinal);

    /// <summary>D-4c — slideshow jobs use neither the ArtifactMerger
    /// (no sub-rect math; each tile is a complete PNG) nor a
    /// VideoFramePipeline (no encode pass; final artifact is a manifest).
    /// This set marks slideshow jobs so tile.deliver can route to the
    /// per-slide write path instead of falling through merger lookup.
    /// The value is the JobSubmitDto kept alive for the finaliser, which
    /// consults it for per-slide display-ms + region/theme labels.</summary>
    private readonly ConcurrentDictionary<string, JobSubmitDto> _slideshowJobs =
        new(StringComparer.Ordinal);

    public ClusterCoordinator(WorkerRegistry registry, ClusterLogger log)
    {
        Registry = registry;
        _log     = log;
    }

    public Task<ClusterDispatchOutcome> HandleAsync(
        string method, JsonElement? @params, CertRole role, string thumbprint, CancellationToken ct,
        byte[]? binaryPayload = null)
    {
        // D-6c — admin audit log. Dev plan §6.6: admin-role is unlimited
        // but every call must be logged. cluster.* methods are admin-only
        // by the FFServer role gate, so logging the entry here covers the
        // full admin surface (job.* by admin still passes through the
        // method's own per-job event logging).
        if (role == CertRole.Admin
            && method.StartsWith("cluster.", StringComparison.Ordinal))
        {
            _log.Event("admin-call", new Dictionary<string, object?>
            {
                ["method"]     = method,
                ["thumbprint"] = ServerCertLoader.NormalizeThumbprint(thumbprint),
            });
        }

        return method switch
        {
            "worker.register"  => HandleRegisterAsync(@params, thumbprint),
            "worker.heartbeat" => HandleHeartbeatAsync(@params, thumbprint),
            "tile.next"        => HandleTileNextAsync(@params, thumbprint, ct),
            "tile.deliver"     => HandleTileDeliverAsync(@params, thumbprint, binaryPayload),
            "tile.error"       => HandleTileErrorAsync(@params, thumbprint),
            "job.submit"       => HandleJobSubmitAsync(@params),
            "job.status"       => HandleJobStatusAsync(@params),
            "job.fetch"        => HandleJobFetchAsync(@params),
            "job.cancel"       => HandleJobCancelAsync(@params),
            // #2200 — live cluster frames (ClusterCoordinator.Live.cs).
            "live.submit"      => HandleLiveSubmitAsync(@params),
            "live.poll"        => HandleLivePollAsync(@params, ct),
            "live.take"        => HandleLiveTakeAsync(@params),
            "live.cancel"      => HandleLiveCancelAsync(@params),
            // D-5a — admin RPCs. Live under cluster.* so the role gate in
            // FFServer (cluster.* → admin only) covers them; per-worker
            // mutations that the dev plan names worker.quiesce/kill move
            // here for the same reason (worker.* is reserved for worker→
            // master traffic).
            "cluster.status"         => HandleClusterStatusAsync(@params),
            "cluster.quiesceWorker"  => HandleClusterQuiesceWorkerAsync(@params),
            "cluster.killWorker"     => HandleClusterKillWorkerAsync(@params),
            "cluster.listJobs"       => HandleClusterListJobsAsync(@params),
            // D-5c — per-job tile map for the admin page (rect + state +
            // workerId per tile). Distinct from job.status (counters-only,
            // client-facing, polled at 1 Hz) because the payload scales
            // with TileCount; admin UI polls this at 2 s on the open job.
            "cluster.jobTileMap"     => HandleClusterJobTileMapAsync(@params),
            // D-5e — live-tunable cluster knobs of the master settings.
            "cluster.config.get"     => HandleClusterConfigGetAsync(@params),
            "cluster.config.set"     => HandleClusterConfigSetAsync(@params),
            _                  => Task.FromResult(ClusterDispatchOutcome.NotHandled),
        };
    }

    // ── Worker registration / heartbeat ─────────────────────────────────

    private Task<ClusterDispatchOutcome> HandleRegisterAsync(JsonElement? rawParams, string thumbprint)
    {
        WorkerRegisterDto? dto;
        try { dto = rawParams?.Deserialize<WorkerRegisterDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null) return Err("bad-request", "missing params");

        if (!IsAcceptedProtocol(dto.ProtocolVersion))
            return Err("unsupported-protocol",
                $"protocol '{dto.ProtocolVersion}' not accepted (master speaks: {string.Join(",", AcceptedProtocolVersions)})");

        if (!string.IsNullOrEmpty(EngineBuildSha)
            && !string.Equals(EngineBuildSha, dto.EngineBuildSha, StringComparison.Ordinal))
            return Err("engine-sha-mismatch",
                $"worker engineBuildSha='{dto.EngineBuildSha}' does not match master='{EngineBuildSha}'");

        string normThumb = ServerCertLoader.NormalizeThumbprint(thumbprint);
        var entry = Registry.Register(dto, normThumb, out string? regErr);
        if (entry is null)
        {
            _log.Event("worker-register-refused", new Dictionary<string, object?>
            {
                ["thumbprint"] = normThumb,
                ["workerName"] = dto.WorkerName,
                ["error"]      = regErr,
            });
            return Err(regErr ?? "register-failed", "worker registration refused");
        }

        _log.Event("worker-register", new Dictionary<string, object?>
        {
            ["workerId"]    = entry.WorkerId,
            ["thumbprint"]  = normThumb,
            ["workerName"]  = entry.WorkerName,
            ["os"]          = entry.OsPlatform,
            ["cpu"]         = entry.CpuModel,
            ["cores"]       = entry.LogicalCores,
            ["ramBytes"]    = entry.TotalRamBytes,
            ["gpuCount"]    = entry.Gpus.Count,
            ["maxTiles"]    = entry.MaxConcurrentTiles,
            ["resume"]      = !string.IsNullOrEmpty(dto.ResumeWorkerId),
        });

        return Ok(new WorkerRegisterAckDto
        {
            WorkerId                 = entry.WorkerId,
            ServerUnixSeconds        = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            HeartbeatIntervalSeconds = Registry.HeartbeatIntervalSeconds,
            TileNextHoldSeconds      = (int)TileNextHold.TotalSeconds,
        });
    }

    private Task<ClusterDispatchOutcome> HandleHeartbeatAsync(JsonElement? rawParams, string thumbprint)
    {
        HeartbeatDto? dto;
        try { dto = rawParams?.Deserialize<HeartbeatDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null) return Err("bad-request", "missing params");

        string normThumb = ServerCertLoader.NormalizeThumbprint(thumbprint);
        var entry = Registry.Lookup(dto.WorkerId, normThumb, out string? err);
        if (entry is null)
        {
            _log.Event("heartbeat-refused", new Dictionary<string, object?>
            {
                ["workerId"]   = dto.WorkerId,
                ["thumbprint"] = normThumb,
                ["error"]      = err,
            });
            return Err(err ?? "unknown-worker", "heartbeat refused");
        }

        Registry.Heartbeat(entry, dto);

        return Ok(new HeartbeatAckDto
        {
            ServerUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Quiesce           = entry.Quiesced,
        });
    }

    // ── tile.next ───────────────────────────────────────────────────────

    private async Task<ClusterDispatchOutcome> HandleTileNextAsync(
        JsonElement? rawParams, string thumbprint, CancellationToken ct)
    {
        HeartbeatDto? dto;
        try { dto = rawParams?.Deserialize<HeartbeatDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return ClusterDispatchOutcome.Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null) return ClusterDispatchOutcome.Err("bad-request", "missing params");

        string normThumb = ServerCertLoader.NormalizeThumbprint(thumbprint);
        var entry = Registry.Lookup(dto.WorkerId, normThumb, out string? err);
        if (entry is null)
            return ClusterDispatchOutcome.Err(err ?? "unknown-worker", "tile.next refused");

        // No dispatcher wired (D-1 / unit tests): keep the old behaviour
        // — sleep for the hold then return WaitAgain.
        if (Dispatcher is null)
        {
            try { await Task.Delay(TileNextHold, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            return ClusterDispatchOutcome.Ok(new TileNextResultDto
            {
                WaitAgain = true,
                Shutdown  = ct.IsCancellationRequested,
            });
        }

        // Real dispatch path. Long-poll until a tile arrives, the hold
        // expires, or the session is cancelled.
        var tile = await Dispatcher.ClaimNextAsync(entry.WorkerId, TileNextHold, ct).ConfigureAwait(false);
        if (tile is null)
            return ClusterDispatchOutcome.Ok(new TileNextResultDto
            {
                WaitAgain = true,
                Shutdown  = ct.IsCancellationRequested,
            });

        // D-4b — backpressure: if this is a video tile and the streaming
        // encoder for its job is behind by more than MaxFrameQueueDepth
        // frames, hold the worker back. ReturnPending re-enqueues the
        // tile without burning a retry attempt; the worker gets
        // WaitAgain and re-polls when the encoder catches up.
        if (tile.FrameRange != null
            && _videoPipelines.TryGetValue(tile.JobId, out var gatePipe)
            && gatePipe.IsBehind(MaxFrameQueueDepth))
        {
            Dispatcher.ReturnPending(tile.JobId, tile);
            _log.Event("tile-backpressure", new Dictionary<string, object?>
            {
                ["jobId"]    = tile.JobId,
                ["tileId"]   = tile.TileId,
                ["workerId"] = entry.WorkerId,
                ["backlog"]  = gatePipe.Backlog,
                ["maxDepth"] = MaxFrameQueueDepth,
            });
            return ClusterDispatchOutcome.Ok(new TileNextResultDto
            {
                WaitAgain = true,
                Shutdown  = false,
            });
        }

        // Bookkeeping: the job goes to "rendering" the first time any
        // tile leaves the queue.
        if (Jobs != null && Jobs.Exists(tile.JobId))
        {
            try
            {
                Jobs.UpdateStatus(tile.JobId, s =>
                {
                    if (s.JobState is "queued" or "planning") s.JobState = "rendering";
                    s.TilesInFlight = Dispatcher.InFlightCount(tile.JobId);
                });
            }
            catch { /* job dir may have been evicted; ignore */ }
        }

        _log.Event("tile-assign", new Dictionary<string, object?>
        {
            ["jobId"]   = tile.JobId,
            ["tileId"]  = tile.TileId,
            ["workerId"]= entry.WorkerId,
            ["attempt"] = tile.Attempt,
        });

        return ClusterDispatchOutcome.Ok(new TileNextResultDto
        {
            WaitAgain = false,
            Shutdown  = false,
            Tile      = tile,
        });
    }

    // ── tile.deliver / tile.error ───────────────────────────────────────

    private Task<ClusterDispatchOutcome> HandleTileDeliverAsync(
        JsonElement? rawParams, string thumbprint, byte[]? binaryPayload)
    {
        if (Dispatcher is null)
            return Err("not-configured", "master has no dispatcher/jobs");

        TileDeliverDto? dto;
        try { dto = rawParams?.Deserialize<TileDeliverDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null) return Err("bad-request", "missing params");
        bool live = IsLive(dto.JobId, out var liveFrame);   // #2200

        string normThumb = ServerCertLoader.NormalizeThumbprint(thumbprint);
        var workerEntry = Registry.Lookup(dto.WorkerId, normThumb, out string? err);
        if (workerEntry is null)
            return Err(err ?? "unknown-worker", "tile.deliver refused");

        if (!Dispatcher.KnowsJob(dto.JobId))
            return Ok(new TileDeliverAckDto { Accepted = false, RefuseReason = "unknown-job" });
        // #2200 — live frames keep no job store; every other tile needs one.
        if (Jobs is null && !live)
            return Err("not-configured", "master has no dispatcher/jobs");

        // D-3: prefer the binary trailer when present. Worker advertises
        // PayloadKind="rgba" (raw BGRA) or "png" via binary trailer to
        // avoid base64+JSON-string overhead on the hot path. Legacy
        // bytesBase64 path is kept for back-compat.
        byte[] decoded;
        if (binaryPayload != null)
        {
            decoded = binaryPayload;
        }
        else
        {
            try { decoded = Convert.FromBase64String(dto.BytesBase64); }
            catch (Exception ex) { return Err("bad-request", $"bytesBase64: {ex.Message}"); }
        }

        // SHA-256 check first — TLS already authenticates the stream, so
        // a mismatch means the worker hashed pre-encode and we decoded
        // post-encode something else (e.g. base64 padding corruption).
        string actualSha = Convert.ToBase64String(SHA256.HashData(decoded));
        if (!string.Equals(actualSha, dto.Sha256, StringComparison.Ordinal))
        {
            _log.Event("tile-sha-mismatch", new Dictionary<string, object?>
            {
                ["jobId"]    = dto.JobId,
                ["tileId"]   = dto.TileId,
                ["workerId"] = dto.WorkerId,
                ["got"]      = actualSha,
                ["expected"] = dto.Sha256,
            });
            // #2200 — a live tile is never retried: the client renders it itself.
            if (live) LiveTileFailed(liveFrame, dto.TileId, dto.WorkerId);
            else TileFailed(dto.JobId, dto.TileId, dto.WorkerId, "delivery-rejected", allowRetry: true);
            return Ok(new TileDeliverAckDto { Accepted = false, RefuseReason = "sha-mismatch" });
        }

        // #2200 — a live frame's tile goes to the client's next poll, not to a merger.
        if (live)
            return HandleLiveDeliver(dto, workerEntry, decoded, liveFrame);

        // D-4 — frames trailer: video tile carries a packed batch of PNGs.
        // Routed to its own handler so the image-tile fast path stays
        // exactly as in D-3.
        if (string.Equals(dto.PayloadKind, "frames", StringComparison.Ordinal))
            return HandleFramesDeliverAsync(dto, workerEntry, decoded);

        // D-4c — slideshow jobs deliver one whole PNG per tile (no
        // sub-rect math, no merger). Route past the image-tile path
        // before it tries to look up a merger that doesn't exist.
        if (_slideshowJobs.TryGetValue(dto.JobId, out var slideSubmit))
            return HandleSlideDeliverAsync(dto, workerEntry, decoded, slideSubmit);

        if (Codec is null)
            return Err("not-configured", "master has no image codec wired");

        // Look up the merger and tile rect.
        if (!_mergers.TryGetValue(dto.JobId, out var merger))
            return Ok(new TileDeliverAckDto { Accepted = false, RefuseReason = "unknown-job" });

        // Find this tile's rect from the persisted plan to avoid trusting
        // worker-supplied offsets.
        var plan = ReadPlan(dto.JobId);
        if (plan is null || dto.TileId < 0 || dto.TileId >= plan.Count)
            return Ok(new TileDeliverAckDto { Accepted = false, RefuseReason = "tile-not-in-flight" });
        var meta = plan[dto.TileId];

        if (meta.Width != dto.Width || meta.Height != dto.Height)
            return Ok(new TileDeliverAckDto { Accepted = false, RefuseReason = "size-mismatch" });

        try
        {
            bool merged = dto.PayloadKind switch
            {
                "rgba" => merger.TryMergeRgbaTile(dto.TileId, meta.OffsetX, meta.OffsetY, meta.Width, meta.Height, decoded),
                _      => merger.TryMergePngTile (dto.TileId, meta.OffsetX, meta.OffsetY, meta.Width, meta.Height, decoded),
            };
            if (!merged)
                return Ok(new TileDeliverAckDto { Accepted = true, RefuseReason = null });  // dup is OK
        }
        catch (Exception ex)
        {
            _log.Event("tile-merge-failed", new Dictionary<string, object?>
            {
                ["jobId"]   = dto.JobId,
                ["tileId"]  = dto.TileId,
                ["error"]   = ex.Message,
            });
            TileFailed(dto.JobId, dto.TileId, dto.WorkerId, "delivery-rejected", allowRetry: true);
            return Err("merge-failed", ex.Message);
        }

        // Persist the raw payload too — useful for crash recovery + debug.
        try { Jobs!.WriteTileBytes(dto.JobId, dto.TileId, decoded); } catch { }

        Dispatcher.AcceptDelivery(dto.JobId, dto.TileId, dto.WorkerId);

        // D-3b — feed the EMA so future jobs adapt tile size to this
        // worker's measured throughput. Stolen-tile duplicates land here
        // too: both deliveries record a sample, which is fine — the
        // straggler being late is exactly the signal we want averaged
        // into ms-per-kilopixel.
        try { workerEntry.RecordTileTime((long)meta.Width * meta.Height, dto.RenderMs); }
        catch { }

        int done = Dispatcher.CompletedCount(dto.JobId);
        int total = plan.Count;
        // Progress bookkeeping is best-effort: the tile is already accepted
        // (AcceptDelivery removed it from in-flight), so if this write throws,
        // nothing would ever re-deliver it — an escaping exception here used to
        // skip FinaliseMerge and strand the job "running" forever. Log and
        // carry on; FinaliseMerge rewrites the status anyway.
        try
        {
            Jobs!.UpdateStatus(dto.JobId, s =>
            {
                s.TilesDone     = done;
                s.TilesInFlight = Dispatcher.InFlightCount(dto.JobId);
            });
            Jobs.AppendEvent(dto.JobId, "tile-delivered", new Dictionary<string, object?>
            {
                ["tileId"] = dto.TileId,
                ["worker"] = dto.WorkerId,
                ["ms"]     = dto.RenderMs,
            });
        }
        catch (Exception ex)
        {
            _log.Event("tile-progress-write-failed", new Dictionary<string, object?>
            {
                ["jobId"]  = dto.JobId,
                ["tileId"] = dto.TileId,
                ["error"]  = ex.Message,
            });
        }

        if (done == total) FinaliseMerge(dto.JobId, merger);

        return Ok(new TileDeliverAckDto { Accepted = true });
    }

    /// <summary>D-4 frames-payload tile delivery. Parses the FRMS trailer
    /// (worker-packed concatenated PNGs), validates frames against the
    /// persisted plan's frame range for this tile, and writes each frame
    /// to the job's frames/ folder. D-4b will attach an ffmpeg encode
    /// step when all tiles have delivered.</summary>
    private Task<ClusterDispatchOutcome> HandleFramesDeliverAsync(
        TileDeliverDto dto, WorkerEntry workerEntry, byte[] decoded)
    {
        var planFrames = ReadFramePlan(dto.JobId);
        if (planFrames is null || dto.TileId < 0 || dto.TileId >= planFrames.Count)
            return Ok(new TileDeliverAckDto { Accepted = false, RefuseReason = "tile-not-in-flight" });

        var range = planFrames[dto.TileId];
        if (range is null)
            return Ok(new TileDeliverAckDto { Accepted = false, RefuseReason = "not-a-video-tile" });

        List<FramesPayloadCodec.Frame> frames;
        try { frames = FramesPayloadCodec.Unpack(decoded); }
        catch (Exception ex) { return Err("bad-request", $"frames trailer: {ex.Message}"); }

        int expectedCount = range.EndFrame - range.StartFrame;
        if (frames.Count != expectedCount)
        {
            _log.Event("frames-count-mismatch", new Dictionary<string, object?>
            {
                ["jobId"]    = dto.JobId,
                ["tileId"]   = dto.TileId,
                ["got"]      = frames.Count,
                ["expected"] = expectedCount,
            });
            TileFailed(dto.JobId, dto.TileId, dto.WorkerId, "delivery-rejected", allowRetry: true);
            return Ok(new TileDeliverAckDto { Accepted = false, RefuseReason = "frame-count-mismatch" });
        }

        foreach (var f in frames)
        {
            if (f.FrameIndex < range.StartFrame || f.FrameIndex >= range.EndFrame)
            {
                _log.Event("frame-out-of-range", new Dictionary<string, object?>
                {
                    ["jobId"]   = dto.JobId,
                    ["tileId"]  = dto.TileId,
                    ["frame"]   = f.FrameIndex,
                    ["range"]   = $"[{range.StartFrame},{range.EndFrame})",
                });
                TileFailed(dto.JobId, dto.TileId, dto.WorkerId, "delivery-rejected", allowRetry: true);
                return Ok(new TileDeliverAckDto { Accepted = false, RefuseReason = "frame-out-of-range" });
            }
        }

        // Idempotent: if every frame already lives on disk, the worker
        // is delivering a duplicate (stealer race). Accept silently.
        bool alreadyAllOnDisk = true;
        for (int f = range.StartFrame; f < range.EndFrame; f++)
            if (!Jobs!.FrameExists(dto.JobId, f)) { alreadyAllOnDisk = false; break; }

        if (!alreadyAllOnDisk)
        {
            try
            {
                foreach (var f in frames)
                    Jobs!.WriteFrameBytes(dto.JobId, f.FrameIndex, f.Png);
            }
            catch (Exception ex)
            {
                _log.Event("frames-write-failed", new Dictionary<string, object?>
                {
                    ["jobId"]  = dto.JobId,
                    ["tileId"] = dto.TileId,
                    ["error"]  = ex.Message,
                });
                TileFailed(dto.JobId, dto.TileId, dto.WorkerId, "delivery-rejected", allowRetry: true);
                return Err("frames-write-failed", ex.Message);
            }
        }

        // Accept the tile — duplicate-delivery first-wins handled inside
        // the dispatcher (returns false for already-completed tile, which
        // is fine here too).
        Dispatcher!.AcceptDelivery(dto.JobId, dto.TileId, dto.WorkerId);

        // Per-frame-pixel rate feeds the same EMA as image tiles. Treat
        // pixels as (W * H * frame count) so a frame-range tile's measured
        // ms-per-kilopixel is comparable to an image tile's.
        try
        {
            long px = (long)dto.Width * dto.Height * frames.Count;
            workerEntry.RecordTileTime(px, dto.RenderMs);
        }
        catch { }

        // D-4b — let the streaming encoder know N more frames just landed
        // on disk. Pipeline is null when the job falls back to the D-4a
        // frames-manifest stub (no lossless preset or no ffmpeg on box).
        int encodedNow = 0;
        if (_videoPipelines.TryGetValue(dto.JobId, out var pipe))
        {
            pipe.NotifyFramesDelivered(frames.Count);
            encodedNow = pipe.EncodedFrames;
        }

        int done = Dispatcher.CompletedCount(dto.JobId);
        int total = planFrames.Count;
        int framesOnDisk = Jobs!.CountFrames(dto.JobId);
        Jobs.UpdateStatus(dto.JobId, s =>
        {
            s.TilesDone     = done;
            s.TilesInFlight = Dispatcher.InFlightCount(dto.JobId);
            s.FramesDone    = framesOnDisk;
            s.EncodedFrames = encodedNow;
            if (s.JobState is "queued" or "planning") s.JobState = "rendering";
        });
        Jobs.AppendEvent(dto.JobId, "frames-delivered", new Dictionary<string, object?>
        {
            ["tileId"]  = dto.TileId,
            ["worker"]  = dto.WorkerId,
            ["frames"]  = frames.Count,
            ["ms"]      = dto.RenderMs,
            ["encoded"] = encodedNow,
        });

        if (done == total) FinaliseVideoFrames(dto.JobId, framesOnDisk);

        return Ok(new TileDeliverAckDto { Accepted = true });
    }

    /// <summary>D-4c — slideshow tile delivery. The worker rendered a
    /// whole slide PNG; treat the tile id as the 0-based slide index,
    /// write the PNG into <see cref="JobStore.SlidesDir"/>, update
    /// counters. On the last slide trigger the manifest assembler.
    /// Mirrors <see cref="HandleFramesDeliverAsync"/> for video except
    /// (a) one file per tile (b) no encoder gate (c) no FrameRange.</summary>
    private Task<ClusterDispatchOutcome> HandleSlideDeliverAsync(
        TileDeliverDto dto, WorkerEntry workerEntry, byte[] decoded,
        JobSubmitDto submit)
    {
        if (submit.Slides is null || dto.TileId < 0 || dto.TileId >= submit.Slides.Count)
            return Ok(new TileDeliverAckDto { Accepted = false, RefuseReason = "tile-not-in-flight" });

        // Idempotent: if the slide PNG is already on disk a duplicate
        // delivery (stealer race) is a no-op accept.
        bool already = Jobs!.SlideExists(dto.JobId, dto.TileId);
        if (!already)
        {
            // Slideshow tiles arrive as PNG (default) or RGBA — the
            // worker chose its delivery format per its global config and
            // doesn't know the parent job is a slideshow. PNG: store as-
            // is. RGBA: encode through the registered codec straight to
            // disk so the artifact dir is uniformly PNGs.
            try
            {
                bool isRgba = string.Equals(dto.PayloadKind, "rgba", StringComparison.Ordinal);
                if (isRgba)
                {
                    if (Codec is null)
                        return Ok(new TileDeliverAckDto
                        {
                            Accepted     = false,
                            RefuseReason = "not-configured",
                        });
                    Jobs.EncodeSlideTo(dto.JobId, dto.TileId,
                        tmp => Codec.EncodeBgraToPng(decoded, dto.Width, dto.Height, tmp));
                }
                else if (string.IsNullOrEmpty(dto.PayloadKind)
                         || string.Equals(dto.PayloadKind, "png", StringComparison.Ordinal))
                {
                    Jobs.WriteSlideBytes(dto.JobId, dto.TileId, decoded);
                }
                else
                {
                    return Ok(new TileDeliverAckDto
                    {
                        Accepted     = false,
                        RefuseReason = "wrong-payload-kind",
                    });
                }
            }
            catch (Exception ex)
            {
                _log.Event("slide-write-failed", new Dictionary<string, object?>
                {
                    ["jobId"]  = dto.JobId,
                    ["tileId"] = dto.TileId,
                    ["error"]  = ex.Message,
                });
                TileFailed(dto.JobId, dto.TileId, dto.WorkerId, "delivery-rejected", allowRetry: true);
                return Err("slide-write-failed", ex.Message);
            }
        }

        Dispatcher!.AcceptDelivery(dto.JobId, dto.TileId, dto.WorkerId);

        // Per-tile EMA feed: each slide is its own full render so pixels
        // == W * H of the delivered tile.
        try { workerEntry.RecordTileTime((long)dto.Width * dto.Height, dto.RenderMs); }
        catch { }

        int done = Dispatcher.CompletedCount(dto.JobId);
        int total = submit.Slides.Count;
        int slidesOnDisk = Jobs.CountSlides(dto.JobId);
        Jobs.UpdateStatus(dto.JobId, s =>
        {
            s.TilesDone     = done;
            s.TilesInFlight = Dispatcher.InFlightCount(dto.JobId);
            if (s.JobState is "queued" or "planning") s.JobState = "rendering";
        });
        Jobs.AppendEvent(dto.JobId, "slide-delivered", new Dictionary<string, object?>
        {
            ["tileId"] = dto.TileId,
            ["worker"] = dto.WorkerId,
            ["bytes"]  = decoded.Length,
            ["ms"]     = dto.RenderMs,
        });

        if (done == total) FinaliseSlidesAsManifest(dto.JobId, submit, slidesOnDisk);

        return Ok(new TileDeliverAckDto { Accepted = true });
    }

    /// <summary>D-4c — finaliser for slideshow jobs. Hands off to
    /// <see cref="SlideshowAssembler"/> which writes a slides-manifest.json
    /// next to the per-slide PNGs. The manifest is the fetched artifact;
    /// the per-slide PNGs stay on disk so the client can fetch them
    /// individually if the renderer prefers streaming the slides.</summary>
    private void FinaliseSlidesAsManifest(string jobId, JobSubmitDto submit, int slidesOnDisk)
    {
        try
        {
            Jobs!.UpdateStatus(jobId, s => s.JobState = "merging");

            var result = SlideshowAssembler.Assemble(Jobs, jobId, submit);

            Jobs.UpdateStatus(jobId, s =>
            {
                s.JobState       = "ready";
                s.ArtifactExt    = SlideshowAssembler.ArtifactExt;
                s.ArtifactBytes  = result.ArtifactBytes;
                s.ArtifactSha256 = result.ArtifactSha256;
                s.TilesInFlight  = 0;
            });
            Jobs.AppendEvent(jobId, "slides-ready", new Dictionary<string, object?>
            {
                ["slides"]      = result.SlideCount,
                ["slideBytes"]  = result.SlideTotalBytes,
                ["manifestBytes"] = result.ArtifactBytes,
            });
            _log.Event("job-slides-ready", new Dictionary<string, object?>
            {
                ["jobId"]      = jobId,
                ["slides"]     = result.SlideCount,
                ["slideBytes"] = result.SlideTotalBytes,
            });
            Dispatcher!.RetireJob(jobId);
        }
        catch (Exception ex)
        {
            Jobs?.UpdateStatus(jobId, s => { s.JobState = "failed"; s.FailReason = "slides-finalise-failed: " + ex.Message; });
            _log.Event("job-failed", new Dictionary<string, object?>
            {
                ["jobId"] = jobId,
                ["where"] = "finalise-slides",
                ["error"] = ex.Message,
            });
        }
        finally
        {
            _slideshowJobs.TryRemove(jobId, out _);
        }
    }

    /// <summary>D-4 finaliser for video jobs. When a streaming encoder
    /// pipeline is wired (D-4b), wait for ffmpeg to consume the last
    /// frame, drain stdin, and exit; the artifact is the produced
    /// .mp4 / .mkv. Otherwise (no lossless preset, or no ffmpeg on the
    /// master) fall back to the D-4a frames-manifest stub so the state
    /// machine still reaches "ready" and clients can inspect frame
    /// counts.</summary>
    private void FinaliseVideoFrames(string jobId, int framesOnDisk)
    {
        if (_videoPipelines.TryGetValue(jobId, out var pipe))
        {
            _ = Task.Run(() => FinaliseVideoFramesWithEncoderAsync(jobId, framesOnDisk, pipe));
            return;
        }
        FinaliseVideoFramesAsManifest(jobId, framesOnDisk);
    }

    /// <summary>D-4b — fence the streaming encoder, mark the encoded
    /// artifact ready. Runs off-thread because <see cref="VideoFramePipeline.Completion"/>
    /// only resolves after ffmpeg drains stdin and exits, which can be
    /// seconds for ffv1 / qp0 H.264.</summary>
    private async Task FinaliseVideoFramesWithEncoderAsync(
        string jobId, int framesOnDisk, VideoFramePipeline pipe)
    {
        try
        {
            Jobs!.UpdateStatus(jobId, s => s.JobState = "merging");

            var (ok, log) = await pipe.Completion.ConfigureAwait(false);
            if (!ok)
            {
                string tail = log.Length > 2000 ? log[^2000..] : log;
                Jobs.UpdateStatus(jobId, s =>
                {
                    s.JobState   = "failed";
                    s.FailReason = "ffmpeg-encode-failed: " + tail;
                });
                _log.Event("job-failed", new Dictionary<string, object?>
                {
                    ["jobId"] = jobId,
                    ["where"] = "ffmpeg-encode",
                    ["error"] = tail,
                });
                Dispatcher!.RetireJob(jobId);
                return;
            }

            string outPath = pipe.ArtifactPath;
            if (!File.Exists(outPath))
            {
                Jobs.UpdateStatus(jobId, s =>
                {
                    s.JobState   = "failed";
                    s.FailReason = "ffmpeg-output-missing: " + outPath;
                });
                Dispatcher!.RetireJob(jobId);
                return;
            }

            long size = new FileInfo(outPath).Length;
            string sha = ComputeFileSha256Base64(outPath);
            int encoded = pipe.EncodedFrames;
            Jobs.UpdateStatus(jobId, s =>
            {
                s.JobState       = "ready";
                s.ArtifactExt    = pipe.ArtifactExt;
                s.ArtifactBytes  = size;
                s.ArtifactSha256 = sha;
                s.TilesInFlight  = 0;
                s.EncodedFrames  = encoded;
            });
            Jobs.AppendEvent(jobId, "video-ready", new Dictionary<string, object?>
            {
                ["frames"]  = framesOnDisk,
                ["encoded"] = encoded,
                ["bytes"]   = size,
                ["ext"]     = pipe.ArtifactExt,
            });
            _log.Event("job-video-ready", new Dictionary<string, object?>
            {
                ["jobId"]  = jobId,
                ["bytes"]  = size,
                ["frames"] = framesOnDisk,
                ["ext"]    = pipe.ArtifactExt,
            });
            Dispatcher!.RetireJob(jobId);
        }
        catch (Exception ex)
        {
            Jobs?.UpdateStatus(jobId, s => { s.JobState = "failed"; s.FailReason = "video-finalise-failed: " + ex.Message; });
            _log.Event("job-failed", new Dictionary<string, object?>
            {
                ["jobId"] = jobId,
                ["where"] = "finalise-video",
                ["error"] = ex.Message,
            });
        }
        finally
        {
            await DisposeVideoPipelineAsync(jobId).ConfigureAwait(false);
        }
    }

    /// <summary>D-4a fallback path — writes a frames-manifest.json
    /// artifact describing the per-frame PNGs on disk and transitions
    /// the job to ready. Used when no lossless preset was requested or
    /// when ffmpeg is unavailable on the master.</summary>
    private void FinaliseVideoFramesAsManifest(string jobId, int framesOnDisk)
    {
        try
        {
            Jobs!.UpdateStatus(jobId, s => s.JobState = "merging");

            string framesDir = Jobs.FramesDir(jobId);
            long totalBytes = 0;
            var entries = new List<object>();
            foreach (var path in Directory.EnumerateFiles(framesDir, "frame_*.png"))
            {
                var fi = new FileInfo(path);
                totalBytes += fi.Length;
                entries.Add(new { name = fi.Name, bytes = fi.Length });
            }

            string manifestPath = Jobs.ArtifactPath(jobId, "frames-manifest.json");
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(new
            {
                jobId,
                frames     = framesOnDisk,
                totalBytes,
                entries,
            }, new JsonSerializerOptions { WriteIndented = true }));

            long manifestSize = new FileInfo(manifestPath).Length;
            string sha = ComputeFileSha256Base64(manifestPath);
            Jobs.UpdateStatus(jobId, s =>
            {
                s.JobState       = "ready";
                s.ArtifactExt    = "frames-manifest.json";
                s.ArtifactBytes  = manifestSize;
                s.ArtifactSha256 = sha;
                s.TilesInFlight  = 0;
            });
            Jobs.AppendEvent(jobId, "frames-ready", new Dictionary<string, object?>
            {
                ["frames"]     = framesOnDisk,
                ["totalBytes"] = totalBytes,
            });
            _log.Event("job-frames-ready", new Dictionary<string, object?>
            {
                ["jobId"]      = jobId,
                ["frames"]     = framesOnDisk,
                ["totalBytes"] = totalBytes,
            });
            Dispatcher!.RetireJob(jobId);
        }
        catch (Exception ex)
        {
            Jobs?.UpdateStatus(jobId, s => { s.JobState = "failed"; s.FailReason = "frames-finalise-failed: " + ex.Message; });
            _log.Event("job-failed", new Dictionary<string, object?>
            {
                ["jobId"] = jobId,
                ["where"] = "finalise-frames",
                ["error"] = ex.Message,
            });
        }
    }

    private async Task DisposeVideoPipelineAsync(string jobId)
    {
        if (_videoPipelines.TryRemove(jobId, out var p))
            try { await p.DisposeAsync().ConfigureAwait(false); } catch { }
        if (_videoCts.TryRemove(jobId, out var cts))
            try { cts.Cancel(); cts.Dispose(); } catch { }
    }

    private void FinaliseMerge(string jobId, ArtifactMerger merger)
    {
        try
        {
            Jobs!.UpdateStatus(jobId, s => s.JobState = "merging");
            string outPath = Jobs.ArtifactPath(jobId, "png");
            merger.WritePng(outPath);
            long size = new FileInfo(outPath).Length;
            string sha = ComputeFileSha256Base64(outPath);
            Jobs.UpdateStatus(jobId, s =>
            {
                s.JobState       = "ready";
                s.ArtifactExt    = "png";
                s.ArtifactBytes  = size;
                s.ArtifactSha256 = sha;
                s.TilesInFlight  = 0;
            });
            Jobs.AppendEvent(jobId, "ready", new Dictionary<string, object?>
            {
                ["bytes"] = size,
                ["sha"]   = sha,
            });
            _log.Event("job-ready", new Dictionary<string, object?>
            {
                ["jobId"] = jobId,
                ["bytes"] = size,
            });
            Dispatcher!.RetireJob(jobId);
            _mergers.TryRemove(jobId, out _);
            merger.Dispose();
        }
        catch (Exception ex)
        {
            // Must not throw out of the failure path: a client polling status
            // needs a terminal state, not a job stuck in "merging".
            try { Jobs?.UpdateStatus(jobId, s => { s.JobState = "failed"; s.FailReason = "merge-failed: " + ex.Message; }); }
            catch { /* logged below; status stays as last written */ }
            _log.Event("job-failed", new Dictionary<string, object?>
            {
                ["jobId"] = jobId,
                ["where"] = "finalise-merge",
                ["error"] = ex.Message,
            });
        }
    }

    private Task<ClusterDispatchOutcome> HandleTileErrorAsync(JsonElement? rawParams, string thumbprint)
    {
        if (Dispatcher is null)
            return Err("not-configured", "master has no dispatcher/jobs");

        TileErrorDto? dto;
        try { dto = rawParams?.Deserialize<TileErrorDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null) return Err("bad-request", "missing params");
        if (Jobs is null && !IsLive(dto.JobId, out _))   // #2200 — live frames keep no job store
            return Err("not-configured", "master has no dispatcher/jobs");

        string normThumb = ServerCertLoader.NormalizeThumbprint(thumbprint);
        if (Registry.Lookup(dto.WorkerId, normThumb, out string? err) is null)
            return Err(err ?? "unknown-worker", "tile.error refused");

        // #2200 — a live frame's tile is never retried: the client renders it itself.
        if (IsLive(dto.JobId, out var liveFrame))
        {
            LiveTileFailed(liveFrame, dto.TileId, dto.WorkerId);
            return Ok(new TileErrorAckDto { Acknowledged = true });
        }

        bool fatal = dto.Code is "forbidden-fractal" or "limit-exceeded" or "cancelled";
        // #1160 — owner-checked: a report from a worker that no longer owns the
        // tile (reclaimed + re-assigned, completed, or a stealer's duplicate) is
        // stale and must neither requeue someone else's tile nor fail the job.
        var result = TileFailed(dto.JobId, dto.TileId, dto.WorkerId,
            $"[{dto.Code}] {dto.Message}", allowRetry: !fatal, where: "tile-error");
        try
        {
            Jobs!.AppendEvent(dto.JobId, "tile-error", new Dictionary<string, object?>
            {
                ["tileId"]   = dto.TileId,
                ["worker"]   = dto.WorkerId,
                ["code"]     = dto.Code,
                ["message"]  = dto.Message,
                ["requeued"] = result == TileDispatcher.FailureResult.Requeued,
                ["stale"]    = result == TileDispatcher.FailureResult.NotOwned,
            });
        }
        catch { /* best-effort audit trail */ }
        return Ok(new TileErrorAckDto { Acknowledged = true });
    }

    /// <summary>#1160 — one place for "this worker's tile failed": owner-checked
    /// requeue via the dispatcher, and a failed job when the tile is out of
    /// retries (or the error is fatal). Before, the delivery-rejection paths
    /// ignored an exhausted budget: the tile left in-flight but was never
    /// requeued or failed, and the job hung.</summary>
    private TileDispatcher.FailureResult TileFailed(string jobId, int tileId, string workerId,
        string reason, bool allowRetry, string where = "tile-delivery")
    {
        var result = Dispatcher!.RecordFailure(jobId, tileId, workerId, allowRetry);
        if (result == TileDispatcher.FailureResult.Exhausted)
            FailJob(jobId, $"tile {tileId}: {reason}", where);
        return result;
    }

    /// <summary>Terminal failure: status, dispatcher, merger, video encoder and
    /// slideshow teardown, log. Never throws (a client polling needs the
    /// terminal state; teardown is best-effort).</summary>
    private void FailJob(string jobId, string reason, string where)
    {
        try
        {
            Jobs?.UpdateStatus(jobId, s =>
            {
                s.JobState   = "failed";
                s.FailReason = reason;
            });
        }
        catch { /* logged below */ }
        Dispatcher?.RetireJob(jobId);
        if (_mergers.TryRemove(jobId, out var m)) { try { m.Dispose(); } catch { } }
        // D-4b: fail-the-job teardown for the streaming encoder.
        _ = DisposeVideoPipelineAsync(jobId);
        // D-4c: drop slideshow registration so a re-submitted job with a
        // colliding id (impossible in practice, defensive) doesn't inherit
        // stale state.
        _slideshowJobs.TryRemove(jobId, out _);
        _log.Event("job-failed", new Dictionary<string, object?>
        {
            ["jobId"]  = jobId,
            ["where"]  = where,
            ["error"]  = reason,
        });
    }

    // ── worker session lifecycle (#1160) ────────────────────────────────

    /// <summary>#1160 — a worker's TLS session closed (crash, network drop,
    /// shutdown). Every worker registered under that certificate hands its
    /// in-flight tiles back to the queue, so another worker finishes the job
    /// instead of it waiting forever. A reclaim counts as an attempt; a tile
    /// out of attempts fails its job. Keyed by thumbprint because the
    /// coordinator never sees sessions: if a worker reconnects (resuming its
    /// id) before its old session is noticed closed, a tile it claimed on the
    /// new session can be re-queued too. That only costs a duplicate render
    /// (first delivery wins; the rest are idempotent).</summary>
    public void OnWorkerSessionClosed(string thumbprint)
    {
        if (Dispatcher is null) return;
        string normThumb = ServerCertLoader.NormalizeThumbprint(thumbprint);
        foreach (var w in Registry.Snapshot())
        {
            if (!string.Equals(w.CertThumbprint, normThumb, StringComparison.Ordinal)) continue;
            foreach (var r in Dispatcher.ReclaimWorker(w.WorkerId))
            {
                // #2200 — a live frame keeps no job store: a re-queued tile needs nothing
                // more, and one out of attempts goes back to the client.
                if (IsLive(r.JobId, out var liveFrame))
                {
                    if (!r.Requeued) LiveTileFailed(liveFrame, r.TileId, workerId: null);
                    continue;
                }
                _log.Event("tile-reclaimed", new Dictionary<string, object?>
                {
                    ["jobId"]    = r.JobId,
                    ["tileId"]   = r.TileId,
                    ["workerId"] = w.WorkerId,
                    ["attempt"]  = r.Attempt,
                    ["requeued"] = r.Requeued,
                });
                try
                {
                    Jobs?.AppendEvent(r.JobId, "tile-reclaimed", new Dictionary<string, object?>
                    {
                        ["tileId"] = r.TileId, ["worker"] = w.WorkerId, ["requeued"] = r.Requeued,
                    });
                }
                catch { /* best-effort audit trail */ }
                if (!r.Requeued)
                    FailJob(r.JobId, $"tile {r.TileId}: worker lost on its final attempt ({r.Attempt})", "worker-session-closed");
            }
        }
    }

    // ── job.* ───────────────────────────────────────────────────────────

    private Task<ClusterDispatchOutcome> HandleJobSubmitAsync(JsonElement? rawParams)
    {
        if (Jobs is null || Dispatcher is null)
            return Err("not-configured", "master has no jobs/dispatcher");

        JobSubmitDto? dto;
        try { dto = rawParams?.Deserialize<JobSubmitDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null) return Err("bad-request", "missing params");

        // D-5e — admin-configurable cap on concurrent non-terminal jobs.
        // 0 = unlimited. Counts off the on-disk store so a restart doesn't
        // forget queued/rendering work that's still around. Cheap: the
        // store is bounded by the artifact-retention sweep.
        if (ClusterMaxJobs > 0)
        {
            int active = 0;
            foreach (var id in Jobs.ListJobIds())
            {
                var s = Jobs.ReadStatus(id);
                if (s is null) continue;
                if (s.JobState is "ready" or "failed" or "cancelled") continue;
                active++;
            }
            if (active >= ClusterMaxJobs)
                return Err("queue-full",
                    $"cluster has {active} active jobs, cap is {ClusterMaxJobs}");
        }

        bool isVideo     = string.Equals(dto.Request.Mode, "video",     StringComparison.OrdinalIgnoreCase);
        bool isImage     = string.Equals(dto.Request.Mode, "image",     StringComparison.OrdinalIgnoreCase);
        bool isSlideshow = string.Equals(dto.Request.Mode, "slideshow", StringComparison.OrdinalIgnoreCase);
        if (!isVideo && !isImage && !isSlideshow)
            return Err("unsupported-mode",
                $"cluster supports image|video|slideshow mode; got '{dto.Request.Mode}'");

        // Both image and video tiles render a single image of the same
        // fractal type — same allowlist applies. FramePlanner.ValidateForVideo
        // forwards to TilePlanner so this single check covers both modes.
        // Slideshow validates per-slide inside SlideshowPlanner.PlanSlideshow
        // because each slide may carry its own FractalType.
        if (isImage && SafePolicy(ThemeTilePolicy, dto.Request) is { } themeWhy)
            return Err("untileable-theme", themeWhy);

        // #2199 — a type the classic planner refuses may still tile as exact sub-rects
        // (image jobs, when the host's policy says the family and settings allow it).
        bool subRect = false;
        if (!isSlideshow
            && !TilePlanner.ValidateForTiling(dto.Request.FractalType, out string? whyNot))
        {
            string? subWhy = !isImage ? null
                : SubRectPolicy == null ? "no sub-rect policy on this master"
                : SafeSubRectPolicy(dto.Request);
            if (isImage && subWhy == null) subRect = true;
            else return Err("untileable-fractal",
                subWhy == null ? whyNot! : $"{whyNot}; sub-rect tiling: {subWhy}");
        }

        TilePlanner.Plan plan;
        try
        {
            if (isVideo)
            {
                plan = FramePlanner.PlanVideo(dto.Request, dto.TilePixelsHint);
            }
            else if (isSlideshow)
            {
                plan = SlideshowPlanner.PlanSlideshow(dto);
            }
            else
            {
                var workerHints = new List<int>();
                foreach (var w in Registry.Snapshot())
                    if (w.PreferredTilePixels > 0) workerHints.Add(w.PreferredTilePixels);
                // D-3b — feed the registry's learned per-worker EMA into the
                // planner. First job sees median=0 (no data); planner falls
                // back to PreferredTilePixels. Subsequent jobs auto-size.
                double medianMsPerKpx = Registry.MedianMsPerKilopixel();
                // D-5e — when the client gave no per-job hint AND the admin
                // configured a cluster-wide default, prefer that over the
                // built-in TilePlanner.DefaultTilePixels. Lets operators
                // dial the planner without touching code.
                int hint = dto.TilePixelsHint;
                if (hint <= 0 && ClusterTileTargetPixels > 0) hint = ClusterTileTargetPixels;
                plan = subRect
                    ? TilePlanner.PlanImageSubRect(dto.Request, hint, workerHints, medianMsPerKpx)
                    : TilePlanner.PlanImage(dto.Request, hint, workerHints, medianMsPerKpx);
            }
        }
        catch (Exception ex) { return Err("plan-failed", ex.Message); }

        string jobId = JobStore.NewJobId();
        foreach (var t in plan.Tiles) t.JobId = jobId;

        // D-6b — shared reference-orbit attach. Image jobs that meet the
        // Mandelbrot + zoom gate AND have a provider wired get one orbit
        // computed up-front; every tile carries the blob + image-frame
        // geometry so the worker seeds its calculator. Compute failure or
        // a null return leaves the plan untouched (per-tile recompute,
        // identical to pre-D-6b behaviour).
        if (isImage && ReferenceOrbitProvider != null
            && TilePlanner.QualifiesForSharedReferenceOrbit(dto.Request))
        {
            try
            {
                int orbitMaxIter = dto.Request.Iterations is int ri && ri > 0 ? ri : 1000;
                var result = ReferenceOrbitProvider(dto.Request, orbitMaxIter);
                if (result is { Blob: var blob, MaxIter: var capUsed })
                {
                    TilePlanner.AttachSharedReferenceOrbit(plan, dto.Request, blob, capUsed);
                    _log.Event("ref-orbit-attached", new Dictionary<string, object?>
                    {
                        ["jobId"] = jobId,
                        ["blobBytes"] = blob.Length,
                        ["orbitMaxIter"] = capUsed,
                    });
                }
            }
            catch (Exception ex)
            {
                _log.Event("ref-orbit-attach-failed", new Dictionary<string, object?>
                {
                    ["jobId"] = jobId,
                    ["err"] = $"{ex.GetType().Name}: {ex.Message}",
                });
            }
        }

        try { Jobs.Create(jobId, dto, plan); }
        catch (Exception ex) { return Err("internal", $"persist failed: {ex.Message}"); }

        if (isImage)
        {
            if (Codec is null)
                return Err("not-configured", "master has no image codec wired");
            var merger = new ArtifactMerger(plan.ImageWidth, plan.ImageHeight, plan.TileCount, Codec);
            _mergers[jobId] = merger;
        }
        else if (isSlideshow)
        {
            // D-4c — register the slideshow so tile.deliver routes to the
            // per-slide path. The JobSubmitDto is retained here (not just
            // on disk) so the finaliser can build the slides-manifest
            // without re-deserialising request.json.
            _slideshowJobs[jobId] = dto;
        }
        else
        {
            // D-4b — video jobs that asked for a lossless preset spin up
            // the streaming ffmpeg encoder. The reader task starts watching
            // FramesDir immediately; it'll block on Task.Delay until the
            // first frame_000001.png lands. Pipelines are torn down by
            // FinaliseVideoFramesWithEncoderAsync or HandleJobCancelAsync.
            var preset = VideoFramePipeline.PresetFromLossless(dto.Request.Lossless);
            if (preset != null && VideoFramePipeline.IsAvailable())
            {
                var cts = new CancellationTokenSource();
                string framesDir = Jobs.FramesDir(jobId);
                string artifactBase = Path.Combine(Jobs.JobDir(jobId), "artifact");
                var pipe = VideoFramePipeline.TryStart(
                    framesDir, plan.TotalFrames, dto.Request.VideoFps,
                    preset.Value, artifactBase, cts.Token);
                if (pipe != null)
                {
                    _videoPipelines[jobId] = pipe;
                    _videoCts[jobId]       = cts;
                }
                else
                {
                    cts.Dispose();
                }
            }
            // No-preset / no-ffmpeg / spawn-failed → fall back to the
            // D-4a frames-manifest stub at finalise time.
        }

        // #1765 — "planning" is written before the tiles reach the dispatcher. Written after
        // (as it was), a worker that claimed and delivered the tile in between had already moved
        // the job on (rendering, merging, ready) and this write put it back to "planning", where
        // it stayed: the client polled a finished job forever. It also only moves on from
        // "queued", never back.
        Jobs.UpdateStatus(jobId, s =>
        {
            if (s.JobState == "queued") s.JobState = "planning";
            // For video, track totalFrames so per-frame progress shows up
            // alongside per-tile progress.
            if (plan.Mode == "video") s.TotalFrames = plan.TotalFrames;
        });
        Dispatcher.EnqueueJob(jobId, plan.Tiles);
        TilesEnqueuedForTests?.Invoke(jobId);
        Jobs.AppendEvent(jobId, "submitted", new Dictionary<string, object?>
        {
            ["tiles"] = plan.TileCount,
            ["w"]     = plan.ImageWidth,
            ["h"]     = plan.ImageHeight,
            ["mode"]  = plan.Mode,
            ["frames"]= plan.TotalFrames,
        });

        _log.Event("job-submitted", new Dictionary<string, object?>
        {
            ["jobId"] = jobId,
            ["tiles"] = plan.TileCount,
            ["w"]     = plan.ImageWidth,
            ["h"]     = plan.ImageHeight,
            ["mode"]  = plan.Mode,
            ["frames"]= plan.TotalFrames,
        });

        // Best-effort artifact-size estimate. Image: ~0.25 bytes/pixel for
        // PNG of a typical Mandelbrot. Video: same per-frame * frame count
        // (rough — encoder gets it down further, but the estimate is only
        // used by the client to gate free disk).
        long estBytes = (long)plan.ImageWidth * plan.ImageHeight / 4
                      * Math.Max(1, plan.TotalFrames);

        return Ok(new JobAckDto
        {
            JobId          = jobId,
            TileCount      = plan.TileCount,
            EstimatedBytes = estBytes,
        });
    }

    private Task<ClusterDispatchOutcome> HandleJobStatusAsync(JsonElement? rawParams)
    {
        if (Jobs is null) return Err("not-configured", "master has no jobs");

        JobStatusRequestDto? dto;
        try { dto = rawParams?.Deserialize<JobStatusRequestDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null || string.IsNullOrEmpty(dto.JobId))
            return Err("bad-request", "jobId required");

        var st = Jobs.ReadStatus(dto.JobId);
        if (st is null) return Err("unknown-job", $"job '{dto.JobId}' not found");

        long elapsed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - st.CreatedUnixMs;
        double pct = st.TilesTotal == 0 ? 0
                   : 100.0 * st.TilesDone / st.TilesTotal;

        // ETA: extrapolate from current rate. Skip when too few tiles done.
        long? eta = null;
        if (st.TilesDone > 2 && st.TilesDone < st.TilesTotal && elapsed > 0)
        {
            double msPerTile = (double)elapsed / st.TilesDone;
            eta = (long)(msPerTile * (st.TilesTotal - st.TilesDone));
        }

        // D-4b — pipeline may have consumed more frames since the last
        // tile.deliver wrote status. Read live so the encoded counter
        // reflects current progress, not the last delivery.
        int encoded = st.EncodedFrames;
        if (_videoPipelines.TryGetValue(dto.JobId, out var livePipe))
            encoded = livePipe.EncodedFrames;

        return Ok(new JobStatusDto
        {
            JobState         = st.JobState,
            TilesTotal       = st.TilesTotal,
            TilesDone        = st.TilesDone,
            TilesInFlight    = st.TilesInFlight,
            ProgressPercent  = pct,
            ElapsedMs        = elapsed,
            EtaMs            = eta,
            ArtifactReady    = st.JobState == "ready",
            ArtifactBytes    = st.ArtifactBytes,
            FailReason       = st.FailReason,
            TotalFrames      = st.TotalFrames,
            FramesDone       = st.FramesDone,
            EncodedFrames    = encoded,
        });
    }

    private Task<ClusterDispatchOutcome> HandleJobFetchAsync(JsonElement? rawParams)
    {
        if (Jobs is null) return Err("not-configured", "master has no jobs");

        JobFetchRequestDto? dto;
        try { dto = rawParams?.Deserialize<JobFetchRequestDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null || string.IsNullOrEmpty(dto.JobId))
            return Err("bad-request", "jobId required");

        var st = Jobs.ReadStatus(dto.JobId);
        if (st is null) return Err("unknown-job", $"job '{dto.JobId}' not found");
        if (st.JobState != "ready")
            return Err("not-ready", $"job state is '{st.JobState}'");

        string ext = st.ArtifactExt ?? "png";
        string path = Jobs.ArtifactPath(dto.JobId, ext);
        if (!File.Exists(path))
            return Err("artifact-missing", $"artifact for '{dto.JobId}' is gone from disk");

        long size = new FileInfo(path).Length;
        int chunks = (int)((size + FetchChunkBytes - 1) / FetchChunkBytes);
        var ack = new JobFetchAckDto
        {
            JobId       = dto.JobId,
            ArtifactExt = ext,
            TotalBytes  = size,
            ChunkCount  = chunks,
            Sha256      = st.ArtifactSha256 ?? ComputeFileSha256Base64(path),
        };
        return Task.FromResult(ClusterDispatchOutcome.OkStreaming(ack, path, chunks));
    }

    private Task<ClusterDispatchOutcome> HandleJobCancelAsync(JsonElement? rawParams)
    {
        if (Jobs is null || Dispatcher is null)
            return Err("not-configured", "master has no jobs/dispatcher");

        JobCancelRequestDto? dto;
        try { dto = rawParams?.Deserialize<JobCancelRequestDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null || string.IsNullOrEmpty(dto.JobId))
            return Err("bad-request", "jobId required");

        var st = Jobs.ReadStatus(dto.JobId);
        if (st is null) return Err("unknown-job", $"job '{dto.JobId}' not found");

        bool terminal = st.JobState is "ready" or "failed" or "cancelled";
        var ack = new JobCancelAckDto
        {
            JobId         = dto.JobId,
            PreviousState = st.JobState,
            Cancelled     = !terminal,
        };
        if (!terminal)
        {
            Jobs.UpdateStatus(dto.JobId, s =>
            {
                s.JobState   = "cancelled";
                s.FailReason = "client-cancel";
            });
            Jobs.AppendEvent(dto.JobId, "cancelled", null);
            Dispatcher.RetireJob(dto.JobId);
            if (_mergers.TryRemove(dto.JobId, out var m)) m.Dispose();
            // D-4b — kill the encoder subprocess so a cancelled video
            // job doesn't leave an ffmpeg child running until the master
            // exits. Fire-and-forget; dispose is best-effort.
            _ = DisposeVideoPipelineAsync(dto.JobId);
            // D-4c — drop slideshow registration.
            _slideshowJobs.TryRemove(dto.JobId, out _);
            _log.Event("job-cancelled", new Dictionary<string, object?>
            {
                ["jobId"] = dto.JobId,
                ["prev"]  = st.JobState,
            });
        }
        return Ok(ack);
    }

    // ── cluster.* admin RPCs (D-5a) ─────────────────────────────────────

    private Task<ClusterDispatchOutcome> HandleClusterStatusAsync(JsonElement? rawParams)
    {
        ClusterStatusRequestDto? req = null;
        if (rawParams.HasValue && rawParams.Value.ValueKind != JsonValueKind.Null)
        {
            try { req = rawParams.Value.Deserialize<ClusterStatusRequestDto>(JsonRpcFraming.JsonOpts); }
            catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        }
        int recentLimit = Math.Clamp(req?.RecentJobLimit ?? 50, 1, 500);

        var resp = new ClusterStatusDto
        {
            ServerUnixSeconds        = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            HeartbeatIntervalSeconds = Registry.HeartbeatIntervalSeconds,
            LiveWorkerCount          = Registry.Snapshot().Count(IsLive),
        };

        foreach (var w in Registry.Snapshot())
            resp.Workers.Add(BuildWorkerSummary(w));

        if (Jobs != null)
        {
            foreach (var summary in BuildRecentJobSummaries(recentLimit, includeTerminal: true, stateFilter: null))
                resp.Jobs.Add(summary);
        }

        return Ok(resp);
    }

    private Task<ClusterDispatchOutcome> HandleClusterQuiesceWorkerAsync(JsonElement? rawParams)
    {
        WorkerQuiesceRequestDto? dto;
        try { dto = rawParams?.Deserialize<WorkerQuiesceRequestDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null || string.IsNullOrEmpty(dto.WorkerId))
            return Err("bad-request", "workerId required");

        WorkerEntry? entry = null;
        foreach (var w in Registry.Snapshot())
            if (string.Equals(w.WorkerId, dto.WorkerId, StringComparison.Ordinal)) { entry = w; break; }
        if (entry is null)
            return Err("unknown-worker", $"worker '{dto.WorkerId}' not in registry");

        bool prev = entry.Quiesced;
        entry.SetQuiesce(dto.Quiesced);

        _log.Event("worker-quiesce", new Dictionary<string, object?>
        {
            ["workerId"] = dto.WorkerId,
            ["prev"]     = prev,
            ["current"]  = dto.Quiesced,
        });

        return Ok(new WorkerQuiesceAckDto
        {
            WorkerId      = dto.WorkerId,
            PreviousState = prev,
            CurrentState  = dto.Quiesced,
        });
    }

    private Task<ClusterDispatchOutcome> HandleClusterKillWorkerAsync(JsonElement? rawParams)
    {
        WorkerKillRequestDto? dto;
        try { dto = rawParams?.Deserialize<WorkerKillRequestDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null || string.IsNullOrEmpty(dto.WorkerId))
            return Err("bad-request", "workerId required");

        bool removed = Registry.Remove(dto.WorkerId);
        if (removed)
        {
            _log.Event("worker-kill", new Dictionary<string, object?>
            {
                ["workerId"] = dto.WorkerId,
            });
        }

        return Ok(new WorkerKillAckDto
        {
            WorkerId = dto.WorkerId,
            Removed  = removed,
        });
    }

    private Task<ClusterDispatchOutcome> HandleClusterListJobsAsync(JsonElement? rawParams)
    {
        if (Jobs is null) return Err("not-configured", "master has no jobs");

        JobListRequestDto? req = null;
        if (rawParams.HasValue && rawParams.Value.ValueKind != JsonValueKind.Null)
        {
            try { req = rawParams.Value.Deserialize<JobListRequestDto>(JsonRpcFraming.JsonOpts); }
            catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        }
        int limit = Math.Clamp(req?.Limit ?? 50, 1, 500);
        bool includeTerminal = req?.IncludeTerminal ?? true;
        string? stateFilter = string.IsNullOrEmpty(req?.StateFilter) ? null : req!.StateFilter;

        int total = 0;
        foreach (var _ in Jobs.ListJobIds()) total++;

        var resp = new JobListDto { TotalCount = total };
        foreach (var summary in BuildRecentJobSummaries(limit, includeTerminal, stateFilter))
            resp.Jobs.Add(summary);
        return Ok(resp);
    }

    private Task<ClusterDispatchOutcome> HandleClusterJobTileMapAsync(JsonElement? rawParams)
    {
        if (Jobs is null || Dispatcher is null)
            return Err("not-configured", "master has no jobs/dispatcher");

        JobTileMapRequestDto? dto;
        try { dto = rawParams?.Deserialize<JobTileMapRequestDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null || string.IsNullOrEmpty(dto.JobId))
            return Err("bad-request", "jobId required");

        var st = Jobs.ReadStatus(dto.JobId);
        if (st is null) return Err("unknown-job", $"job '{dto.JobId}' not found");

        var resp = new JobTileMapDto
        {
            JobId         = dto.JobId,
            JobState      = st.JobState,
            Mode          = st.Mode,
            TilesTotal    = st.TilesTotal,
            TilesDone     = st.TilesDone,
            TilesInFlight = st.TilesInFlight,
        };

        // Plan.json carries tile rects (image), frame ranges (video) or
        // slide indices (slideshow). Read once and walk it; per-tile state
        // pulled from the dispatcher snapshot.
        var (rects, imgW, imgH) = ReadTileLayout(dto.JobId, st.Mode);
        resp.ImageWidth  = imgW;
        resp.ImageHeight = imgH;

        var liveStates = Dispatcher.SnapshotTileStates(dto.JobId);
        // Terminal jobs (ready / failed / cancelled): the dispatcher has
        // retired the job and SnapshotTileStates returns empty. Synthesise
        // completed entries from TilesTotal so the UI still has something
        // to render — workerId is gone, but the rect + state is enough to
        // show a "finished" view.
        bool retired = liveStates.Count == 0
                    && st.JobState is "ready" or "failed" or "cancelled";

        int total = rects.Count > 0 ? rects.Count : st.TilesTotal;
        for (int i = 0; i < total; i++)
        {
            var rect = i < rects.Count ? rects[i] : default;
            string state;
            string? workerId;
            if (liveStates.TryGetValue(i, out var live))
            {
                state    = live.State;
                workerId = live.WorkerId;
            }
            else if (retired)
            {
                state    = st.JobState == "ready" ? "completed" : st.JobState;
                workerId = null;
            }
            else
            {
                state    = "pending";
                workerId = null;
            }
            resp.Tiles.Add(new TileMapEntryDto
            {
                TileId   = i,
                OffsetX  = rect.OffsetX,
                OffsetY  = rect.OffsetY,
                Width    = rect.Width,
                Height   = rect.Height,
                State    = state,
                WorkerId = workerId,
            });
        }
        return Ok(resp);
    }

    // ── cluster.config.* (D-5e) ─────────────────────────────────────────

    private Task<ClusterDispatchOutcome> HandleClusterConfigGetAsync(JsonElement? rawParams)
    {
        _ = rawParams; // request is parameter-less; ignore the body
        return Ok(SnapshotConfig());
    }

    private Task<ClusterDispatchOutcome> HandleClusterConfigSetAsync(JsonElement? rawParams)
    {
        ClusterConfigSetRequestDto? dto;
        try { dto = rawParams?.Deserialize<ClusterConfigSetRequestDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null) return Err("bad-request", "missing params");

        // Validate then commit atomically. Negative values are nonsense for
        // every knob; clamp instead of refusing so a slider that drifts to
        // -1 doesn't surface an error to the operator.
        if (dto.ClusterMaxJobs is int j)
            ClusterMaxJobs = Math.Max(0, j);
        if (dto.ClusterArtifactRetentionMinutes is int r)
            ClusterArtifactRetentionMinutes = Math.Max(0, r);
        if (dto.ClusterTileTargetPixels is int t)
        {
            // 0 = "use TilePlanner.DefaultTilePixels"; any positive value
            // gets clamped into the planner's accepted range so an admin
            // can't break tiling by setting 5 or 99999.
            ClusterTileTargetPixels = t <= 0 ? 0
                : Math.Clamp(t, TilePlanner.MinTilePixels, TilePlanner.MaxTilePixels);
        }

        // D-6c1 rate-limit knobs. Negative perMinute clamps to 0
        // (disabled); negative burst clamps to 1 (bucket's lower bound,
        // mirrors RoleAwareRateLimiter.Bucket's own Math.Max(1, burst)).
        bool roleLimiterTouched = false;
        if (dto.ClientCallPerMinute is int ccpm)
        { ClientCallPerMinute = Math.Max(0, ccpm); roleLimiterTouched = true; }
        if (dto.ClientCallBurst is int ccb)
        { ClientCallBurst = Math.Max(1, ccb); roleLimiterTouched = true; }
        if (dto.WorkerTileNextPerMinute is int wpm)
        { WorkerTileNextPerMinute = Math.Max(0, wpm); roleLimiterTouched = true; }
        if (dto.WorkerTileNextBurst is int wb)
        { WorkerTileNextBurst = Math.Max(1, wb); roleLimiterTouched = true; }
        if (roleLimiterTouched)
        {
            try
            {
                ApplyRoleLimiterChange?.Invoke(
                    ClientCallPerMinute, ClientCallBurst,
                    WorkerTileNextPerMinute, WorkerTileNextBurst);
            }
            catch (Exception ex)
            {
                _log.Event("cluster-config-limiter-apply-failed", new Dictionary<string, object?>
                {
                    ["error"] = ex.Message,
                });
            }
        }

        var snap = SnapshotConfig();
        try { PersistConfig?.Invoke(snap); }
        catch (Exception ex)
        {
            // Persist failure does not undo the in-memory change — the
            // operator can hit Apply again once the underlying issue
            // (file permission, disk full) is fixed. Surface the reason
            // through the cluster log so it's visible without scraping
            // server-config.json by hand.
            _log.Event("cluster-config-persist-failed", new Dictionary<string, object?>
            {
                ["error"] = ex.Message,
            });
        }
        _log.Event("cluster-config-set", new Dictionary<string, object?>
        {
            ["maxJobs"]                 = snap.ClusterMaxJobs,
            ["retentionMinutes"]        = snap.ClusterArtifactRetentionMinutes,
            ["tileTargetPixels"]        = snap.ClusterTileTargetPixels,
            ["clientCallPerMinute"]     = snap.ClientCallPerMinute,
            ["clientCallBurst"]         = snap.ClientCallBurst,
            ["workerTileNextPerMinute"] = snap.WorkerTileNextPerMinute,
            ["workerTileNextBurst"]     = snap.WorkerTileNextBurst,
        });
        return Ok(snap);
    }

    /// <summary>D-5e + D-6c1 — returns the live config as the same shape
    /// that cluster.config.get and cluster.config.set respond with.</summary>
    public ClusterConfigDto SnapshotConfig() => new()
    {
        ClusterMaxJobs                  = ClusterMaxJobs,
        ClusterArtifactRetentionMinutes = ClusterArtifactRetentionMinutes,
        ClusterTileTargetPixels         = ClusterTileTargetPixels,
        ClientCallPerMinute             = ClientCallPerMinute,
        ClientCallBurst                 = ClientCallBurst,
        WorkerTileNextPerMinute         = WorkerTileNextPerMinute,
        WorkerTileNextBurst             = WorkerTileNextBurst,
    };

    /// <summary>D-5c — read tile geometry off plan.json for the given mode.
    /// Image mode returns one rect per tile + the full image dims; video
    /// and slideshow return empty rects + 0/0 dims because their tile
    /// layout has no spatial component (video = frame ranges, slideshow =
    /// per-slide PNGs). Failures (missing plan, malformed JSON) collapse
    /// to empty so the handler can still emit a counters-only response.</summary>
    private (IReadOnlyList<TileMeta> Rects, int ImageWidth, int ImageHeight) ReadTileLayout(
        string jobId, string mode)
    {
        var empty = (Rects: (IReadOnlyList<TileMeta>)Array.Empty<TileMeta>(), 0, 0);
        try
        {
            string planPath = Path.Combine(Jobs!.JobDir(jobId), "plan.json");
            if (!File.Exists(planPath)) return empty;
            using var fs = File.OpenRead(planPath);
            using var doc = JsonDocument.Parse(fs);
            int imgW = doc.RootElement.TryGetProperty("ImageWidth",  out var w) ? w.GetInt32() : 0;
            int imgH = doc.RootElement.TryGetProperty("ImageHeight", out var h) ? h.GetInt32() : 0;

            // Image mode: every tile carries an offset/render rect — read.
            // Video / slideshow: tile rects are not meaningful for a 2D
            // grid; return counters only.
            if (!string.Equals(mode, "image", StringComparison.OrdinalIgnoreCase))
                return (Array.Empty<TileMeta>(), imgW, imgH);

            if (!doc.RootElement.TryGetProperty("Tiles", out var tilesEl))
                return (Array.Empty<TileMeta>(), imgW, imgH);
            var list = new List<TileMeta>(tilesEl.GetArrayLength());
            foreach (var el in tilesEl.EnumerateArray())
            {
                list.Add(new TileMeta(
                    el.GetProperty("tileId").GetInt32(),
                    el.GetProperty("offsetX").GetInt32(),
                    el.GetProperty("offsetY").GetInt32(),
                    el.GetProperty("render").GetProperty("width").GetInt32(),
                    el.GetProperty("render").GetProperty("height").GetInt32()));
            }
            return (list, imgW, imgH);
        }
        catch { return empty; }
    }

    private WorkerSummaryDto BuildWorkerSummary(WorkerEntry w)
    {
        return new WorkerSummaryDto
        {
            WorkerId                 = w.WorkerId,
            WorkerName               = w.WorkerName,
            OsPlatform               = w.OsPlatform,
            CpuModel                 = w.CpuModel,
            LogicalCores             = w.LogicalCores,
            TotalRamBytes            = w.TotalRamBytes,
            Gpus                     = new List<string>(w.Gpus),
            MaxConcurrentTiles       = w.MaxConcurrentTiles,
            PreferredTilePixels      = w.PreferredTilePixels,
            TilesInFlight            = Dispatcher?.InFlightOf(w.WorkerId) ?? w.TilesInFlight,
            CpuPercent               = w.CpuPercent,
            FreeRamBytes             = w.FreeRamBytes,
            LastNote                 = w.LastNote,
            LastHeartbeatUnixSeconds = new DateTimeOffset(w.LastHeartbeatUtc, TimeSpan.Zero).ToUnixTimeSeconds(),
            RegisteredAtUnixSeconds  = new DateTimeOffset(w.RegisteredAtUtc, TimeSpan.Zero).ToUnixTimeSeconds(),
            Quiesced                 = w.Quiesced,
            EmaMsPerKilopixel        = w.EmaMsPerKilopixel,
            TileSamples              = w.TileSamples,
            // D-5d — capability metadata for the worker's details.
            SupportedFractalTypes    = new List<string>(w.SupportedFractalTypes),
            EngineBuildSha           = w.EngineBuildSha,
            ProtocolVersion          = w.ProtocolVersion,
        };
    }

    /// <summary>D-5a — pull job summaries from the on-disk store, newest
    /// first, capped at <paramref name="limit"/>. Honours
    /// <paramref name="includeTerminal"/> and <paramref name="stateFilter"/>.
    /// Reads status.json per job; cheap relative to plan.json and avoids
    /// a second I/O for the (per-status-cached) Mode field.</summary>
    private IEnumerable<JobSummaryDto> BuildRecentJobSummaries(
        int limit, bool includeTerminal, string? stateFilter)
    {
        if (Jobs is null) yield break;

        // Build (jobId, status) pairs, sort by createdUnixMs desc, then
        // filter + cap. JobStore.ListJobIds is dir-order; we re-sort.
        var pairs = new List<(string Id, PersistedStatus St)>();
        foreach (var id in Jobs.ListJobIds())
        {
            PersistedStatus? st = null;
            try { st = Jobs.ReadStatus(id); } catch { /* skip races */ }
            if (st is null) continue;
            if (!includeTerminal && st.JobState is "ready" or "failed" or "cancelled")
                continue;
            if (stateFilter != null && !string.Equals(st.JobState, stateFilter, StringComparison.Ordinal))
                continue;
            pairs.Add((id, st));
        }
        pairs.Sort((a, b) => b.St.CreatedUnixMs.CompareTo(a.St.CreatedUnixMs));

        int taken = 0;
        foreach (var (id, st) in pairs)
        {
            if (taken++ >= limit) yield break;
            double pct = st.TilesTotal == 0 ? 0
                       : 100.0 * st.TilesDone / st.TilesTotal;
            yield return new JobSummaryDto
            {
                JobId            = id,
                JobState         = st.JobState,
                Mode             = st.Mode,
                TilesTotal       = st.TilesTotal,
                TilesDone        = st.TilesDone,
                TilesInFlight    = st.TilesInFlight,
                TotalFrames      = st.TotalFrames,
                FramesDone       = st.FramesDone,
                EncodedFrames    = st.EncodedFrames,
                ProgressPercent  = pct,
                CreatedUnixMs    = st.CreatedUnixMs,
                LastUpdateUnixMs = st.LastUpdateUnixMs,
                ArtifactBytes    = st.ArtifactBytes,
                ArtifactExt      = st.ArtifactExt,
                FailReason       = st.FailReason,
            };
        }
    }

    // ── crash recovery (D-6a) ───────────────────────────────────────────

    /// <summary>D-6a / D-6f — rebuild dispatcher + per-mode state for any
    /// non-terminal job left on disk by a previous master process.
    /// <para>Image jobs (D-6a): every tile already on disk is replayed
    /// into a fresh merger, the remaining tiles re-enqueue into the
    /// dispatcher under their original ids, and status returns to
    /// <c>queued</c> (or <c>rendering</c> if some tiles were already
    /// done).</para>
    /// <para>Video jobs (D-6f): per-frame PNGs already on disk count
    /// their parent tile as done; tiles whose frame range is incomplete
    /// re-enqueue. If the original job asked for a lossless preset, the
    /// streaming ffmpeg pipeline restarts from frame_000001.png — the
    /// prior encoder died with the master, so any partial artifact is
    /// discarded and re-encoded from the on-disk frames.</para>
    /// <para>Slideshow jobs (D-6f): per-slide PNGs on disk mark their
    /// tile done; the submit DTO is re-registered so subsequent slide
    /// deliveries land on the per-slide writer.</para>
    /// Caller invokes once before the master starts accepting
    /// connections; returns counts for logging.</summary>
    public ResumeCounts RecoverFromDisk()
    {
        var counts = new ResumeCounts();
        if (Jobs is null || Dispatcher is null) return counts;

        foreach (var rec in Jobs.EnumerateResumableJobs())
        {
            counts.Considered++;
            try
            {
                string mode = rec.Status.Mode ?? "";
                if (string.Equals(mode, "image", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryResumeImageJob(rec)) counts.ResumedImage++;
                    else { FailResumeJob(rec.JobId, "resume-image-failed"); counts.Failed++; }
                }
                else if (string.Equals(mode, "video", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryResumeVideoJob(rec)) counts.ResumedVideo++;
                    else { FailResumeJob(rec.JobId, "resume-video-failed"); counts.Failed++; }
                }
                else if (string.Equals(mode, "slideshow", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryResumeSlideshowJob(rec)) counts.ResumedSlideshow++;
                    else { FailResumeJob(rec.JobId, "resume-slideshow-failed"); counts.Failed++; }
                }
                else
                {
                    // Unknown mode — preserve the original D-6a
                    // FailInflightAfterRestart fallback so a malformed
                    // status.json doesn't wedge the queue.
                    FailResumeJob(rec.JobId, "master-restart");
                    counts.FailedUnsupportedMode++;
                }
            }
            catch (Exception ex)
            {
                FailResumeJob(rec.JobId, "resume-error: " + ex.Message);
                counts.Failed++;
                _log.Event("job-resume-failed", new Dictionary<string, object?>
                {
                    ["jobId"] = rec.JobId,
                    ["error"] = ex.Message,
                });
            }
        }
        return counts;
    }

    /// <summary>D-6a / D-6f — counts returned by <see cref="RecoverFromDisk"/>.
    /// Host logs these so the operator can see at a glance whether the
    /// restart preserved any inflight work.</summary>
    public struct ResumeCounts
    {
        public int Considered;
        public int ResumedImage;
        public int ResumedVideo;
        public int ResumedSlideshow;
        public int FailedUnsupportedMode;
        public int Failed;
    }

    private bool TryResumeImageJob(ResumeRecord rec)
    {
        if (Codec is null) return false;
        var plan = ReadPlan(rec.JobId);
        if (plan is null || plan.Count == 0) return false;

        int width  = plan[0].OffsetX + plan[0].Width;
        int height = plan[0].OffsetY + plan[0].Height;
        foreach (var t in plan)
        {
            if (t.OffsetX + t.Width  > width)  width  = t.OffsetX + t.Width;
            if (t.OffsetY + t.Height > height) height = t.OffsetY + t.Height;
        }

        var merger = new ArtifactMerger(width, height, plan.Count, Codec);

        var onDisk = Jobs!.ListTilesOnDisk(rec.JobId);
        var doneSet = new HashSet<int>(onDisk);
        int replayed = 0;
        foreach (var tileId in onDisk)
        {
            if (tileId < 0 || tileId >= plan.Count) continue;
            var meta = plan[tileId];
            if (!Jobs.TryReadTileBytes(rec.JobId, tileId, out var bytes)) continue;
            try
            {
                bool merged = IsPng(bytes)
                    ? merger.TryMergePngTile (tileId, meta.OffsetX, meta.OffsetY, meta.Width, meta.Height, bytes)
                    : merger.TryMergeRgbaTile(tileId, meta.OffsetX, meta.OffsetY, meta.Width, meta.Height, bytes);
                if (merged) replayed++;
            }
            catch
            {
                // Corrupt on-disk tile: drop it from the done set so the
                // dispatcher re-renders it. Better than failing the whole
                // job because one .bin got truncated mid-write.
                doneSet.Remove(tileId);
            }
        }

        var remaining = new List<TileJobDto>(plan.Count - doneSet.Count);
        var planTiles = ReadPlanTileDtos(rec.JobId);
        if (planTiles is null) return false;
        foreach (var t in planTiles)
            if (!doneSet.Contains(t.TileId)) remaining.Add(t);

        _mergers[rec.JobId] = merger;

        if (remaining.Count > 0)
        {
            Dispatcher!.EnqueueJob(rec.JobId, remaining);
        }

        Jobs.UpdateStatus(rec.JobId, s =>
        {
            s.TilesDone     = replayed;
            s.TilesInFlight = 0;
            s.JobState      = replayed > 0 ? "rendering" : "queued";
            s.FailReason    = null;
        });
        Jobs.AppendEvent(rec.JobId, "resumed", new Dictionary<string, object?>
        {
            ["replayed"]  = replayed,
            ["remaining"] = remaining.Count,
            ["total"]     = plan.Count,
        });
        _log.Event("job-resumed", new Dictionary<string, object?>
        {
            ["jobId"]     = rec.JobId,
            ["replayed"]  = replayed,
            ["remaining"] = remaining.Count,
            ["total"]     = plan.Count,
        });

        if (replayed == plan.Count)
            FinaliseMerge(rec.JobId, merger);
        return true;
    }

    /// <summary>D-6f — rebuild dispatcher state for a video job left
    /// inflight by a previous master process. Tiles whose full frame
    /// range is on disk count as done; tiles with any missing frame in
    /// their range re-enqueue (the worker re-renders the whole range —
    /// frame writes are idempotent overwrites). If the original job
    /// asked for a lossless preset, restart the streaming ffmpeg
    /// pipeline so the on-disk frames re-encode from scratch (the prior
    /// encoder died with the master, leaving at most a partial / empty
    /// artifact). Slideshow's sibling helper is
    /// <see cref="TryResumeSlideshowJob"/>.</summary>
    private bool TryResumeVideoJob(ResumeRecord rec)
    {
        var planTiles = ReadPlanTileDtos(rec.JobId);
        if (planTiles is null || planTiles.Count == 0) return false;

        // Pull totalFrames + fps off the first frame-range tile (every
        // tile in the plan carries the same parent-job header). A plan
        // with no FrameRange tiles is malformed for video; bail rather
        // than mis-resume.
        var firstRange = planTiles[0].FrameRange;
        if (firstRange is null) return false;
        int totalFrames = firstRange.TotalFrames;
        int videoFps    = firstRange.Fps;
        if (totalFrames <= 0 || videoFps <= 0) return false;

        var done = new HashSet<int>();
        var remaining = new List<TileJobDto>(planTiles.Count);
        foreach (var t in planTiles)
        {
            if (t.FrameRange is null) { remaining.Add(t); continue; }
            bool allPresent = true;
            for (int f = t.FrameRange.StartFrame; f < t.FrameRange.EndFrame; f++)
            {
                if (!Jobs!.FrameExists(rec.JobId, f)) { allPresent = false; break; }
            }
            if (allPresent) done.Add(t.TileId);
            else            remaining.Add(t);
        }

        // Streaming encoder restart. The prior ffmpeg subprocess died
        // with the master; any partial mp4/mkv on disk is unusable.
        // Restart the pipeline; it scans frame_000001.png onward and
        // encodes any frame already on disk before the first new tile
        // delivery lands. Pipeline null = no lossless preset / no
        // ffmpeg on box → fall back to the frames-manifest stub at
        // finalise time (same as the D-4b cold-start path).
        var preset = VideoFramePipeline.PresetFromLossless(rec.Submit.Request.Lossless);
        if (preset != null && VideoFramePipeline.IsAvailable())
        {
            var cts = new CancellationTokenSource();
            string framesDir    = Jobs!.FramesDir(rec.JobId);
            string artifactBase = Path.Combine(Jobs.JobDir(rec.JobId), "artifact");
            var pipe = VideoFramePipeline.TryStart(
                framesDir, totalFrames, videoFps,
                preset.Value, artifactBase, cts.Token);
            if (pipe != null)
            {
                // Prime the pipeline's delivered counter so the
                // backpressure gate accounts for frames already on disk
                // pre-resume; without this it would think the encoder
                // is N frames ahead of wire delivery and never gate.
                int already = Jobs.CountFrames(rec.JobId);
                if (already > 0) pipe.NotifyFramesDelivered(already);
                _videoPipelines[rec.JobId] = pipe;
                _videoCts[rec.JobId]       = cts;
            }
            else
            {
                cts.Dispose();
            }
        }

        if (remaining.Count > 0)
            Dispatcher!.EnqueueJob(rec.JobId, remaining);

        int framesOnDisk = Jobs!.CountFrames(rec.JobId);
        Jobs.UpdateStatus(rec.JobId, s =>
        {
            s.TilesDone     = done.Count;
            s.TilesInFlight = 0;
            s.FramesDone    = framesOnDisk;
            s.TotalFrames   = totalFrames;
            s.JobState      = done.Count > 0 ? "rendering" : "queued";
            s.FailReason    = null;
        });
        Jobs.AppendEvent(rec.JobId, "resumed", new Dictionary<string, object?>
        {
            ["mode"]         = "video",
            ["framesOnDisk"] = framesOnDisk,
            ["tilesDone"]    = done.Count,
            ["remaining"]    = remaining.Count,
            ["total"]        = planTiles.Count,
        });
        _log.Event("job-resumed", new Dictionary<string, object?>
        {
            ["jobId"]        = rec.JobId,
            ["mode"]         = "video",
            ["framesOnDisk"] = framesOnDisk,
            ["tilesDone"]    = done.Count,
            ["remaining"]    = remaining.Count,
            ["total"]        = planTiles.Count,
        });

        // All tiles already complete on disk → drive the finaliser
        // directly so the resumed job re-encodes + transitions to ready.
        // Without this a job that crashed during the merging window
        // would stay "rendering" forever (no future tile.deliver to
        // trigger FinaliseVideoFrames).
        if (remaining.Count == 0 && done.Count == planTiles.Count)
            FinaliseVideoFrames(rec.JobId, framesOnDisk);

        return true;
    }

    /// <summary>D-6f — rebuild dispatcher state for a slideshow job
    /// left inflight by a previous master process. Slides already
    /// written to <see cref="JobStore.SlidesDir"/> count as done; the
    /// rest re-enqueue. Re-registers the submit DTO in
    /// <see cref="_slideshowJobs"/> so subsequent slide deliveries land
    /// on the per-slide writer path.</summary>
    private bool TryResumeSlideshowJob(ResumeRecord rec)
    {
        var planTiles = ReadPlanTileDtos(rec.JobId);
        if (planTiles is null || planTiles.Count == 0) return false;
        if (rec.Submit.Slides is null || rec.Submit.Slides.Count == 0) return false;

        var done = new HashSet<int>();
        var remaining = new List<TileJobDto>(planTiles.Count);
        foreach (var t in planTiles)
        {
            if (Jobs!.SlideExists(rec.JobId, t.TileId)) done.Add(t.TileId);
            else                                        remaining.Add(t);
        }

        // Submit DTO must be live in memory for HandleSlideDeliverAsync
        // to find — D-4c's dispatch path keys on _slideshowJobs presence.
        _slideshowJobs[rec.JobId] = rec.Submit;

        if (remaining.Count > 0)
            Dispatcher!.EnqueueJob(rec.JobId, remaining);

        Jobs!.UpdateStatus(rec.JobId, s =>
        {
            s.TilesDone     = done.Count;
            s.TilesInFlight = 0;
            s.JobState      = done.Count > 0 ? "rendering" : "queued";
            s.FailReason    = null;
        });
        Jobs.AppendEvent(rec.JobId, "resumed", new Dictionary<string, object?>
        {
            ["mode"]      = "slideshow",
            ["tilesDone"] = done.Count,
            ["remaining"] = remaining.Count,
            ["total"]     = planTiles.Count,
        });
        _log.Event("job-resumed", new Dictionary<string, object?>
        {
            ["jobId"]     = rec.JobId,
            ["mode"]      = "slideshow",
            ["tilesDone"] = done.Count,
            ["remaining"] = remaining.Count,
            ["total"]     = planTiles.Count,
        });

        if (remaining.Count == 0 && done.Count == planTiles.Count)
            FinaliseSlidesAsManifest(rec.JobId, rec.Submit, done.Count);

        return true;
    }

    private void FailResumeJob(string jobId, string reason)
    {
        try
        {
            Jobs!.UpdateStatus(jobId, s =>
            {
                s.JobState   = "failed";
                s.FailReason = reason;
            });
            Jobs.AppendEvent(jobId, "failed-on-restart", new Dictionary<string, object?>
            {
                ["reason"] = reason,
            });
        }
        catch { /* status file may be corrupt; best effort */ }
        _log.Event("job-resume-skipped", new Dictionary<string, object?>
        {
            ["jobId"]  = jobId,
            ["reason"] = reason,
        });
    }

    private static bool IsPng(byte[] bytes)
    {
        if (bytes.Length < 8) return false;
        return bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A;
    }

    /// <summary>D-6a — read plan.json and return the full TileJobDto list
    /// so resumed tiles can be re-enqueued with their original render
    /// parameters (centre, zoom, theme, region). Returns null on any
    /// parse failure — caller treats that as "cannot resume".</summary>
    private IReadOnlyList<TileJobDto>? ReadPlanTileDtos(string jobId)
    {
        try
        {
            string planPath = Path.Combine(Jobs!.JobDir(jobId), "plan.json");
            if (!File.Exists(planPath)) return null;
            using var fs = File.OpenRead(planPath);
            using var doc = JsonDocument.Parse(fs);
            if (!doc.RootElement.TryGetProperty("Tiles", out var tilesEl)) return null;
            var list = new List<TileJobDto>(tilesEl.GetArrayLength());
            foreach (var el in tilesEl.EnumerateArray())
            {
                var dto = el.Deserialize<TileJobDto>(JsonRpcFraming.JsonOpts);
                if (dto is null) return null;
                dto.JobId = jobId;
                list.Add(dto);
            }
            return list;
        }
        catch { return null; }
    }

    // ── helpers ─────────────────────────────────────────────────────────

    private IReadOnlyList<TileMeta>? ReadPlan(string jobId)
    {
        try
        {
            string planPath = Path.Combine(Jobs!.JobDir(jobId), "plan.json");
            if (!File.Exists(planPath)) return null;
            using var fs = File.OpenRead(planPath);
            using var doc = JsonDocument.Parse(fs);
            if (!doc.RootElement.TryGetProperty("Tiles", out var tilesEl)) return null;
            var list = new List<TileMeta>(tilesEl.GetArrayLength());
            foreach (var el in tilesEl.EnumerateArray())
            {
                list.Add(new TileMeta(
                    el.GetProperty("tileId").GetInt32(),
                    el.GetProperty("offsetX").GetInt32(),
                    el.GetProperty("offsetY").GetInt32(),
                    el.GetProperty("render").GetProperty("width").GetInt32(),
                    el.GetProperty("render").GetProperty("height").GetInt32()));
            }
            return list;
        }
        catch { return null; }
    }

    private readonly record struct TileMeta(int TileId, int OffsetX, int OffsetY, int Width, int Height);

    /// <summary>D-4 — for video jobs, parse plan.json and return per-tile
    /// frame ranges. Null entries indicate image-mode tiles in a mixed
    /// or malformed plan (shouldn't occur — plan.Mode gates this).</summary>
    private IReadOnlyList<FrameRangeDto?>? ReadFramePlan(string jobId)
    {
        try
        {
            string planPath = Path.Combine(Jobs!.JobDir(jobId), "plan.json");
            if (!File.Exists(planPath)) return null;
            using var fs = File.OpenRead(planPath);
            using var doc = JsonDocument.Parse(fs);
            if (!doc.RootElement.TryGetProperty("Tiles", out var tilesEl)) return null;
            var list = new List<FrameRangeDto?>(tilesEl.GetArrayLength());
            foreach (var el in tilesEl.EnumerateArray())
            {
                if (!el.TryGetProperty("frameRange", out var fr) || fr.ValueKind == JsonValueKind.Null)
                {
                    list.Add(null);
                    continue;
                }
                list.Add(new FrameRangeDto
                {
                    StartFrame   = fr.GetProperty("startFrame").GetInt32(),
                    EndFrame     = fr.GetProperty("endFrame").GetInt32(),
                    TotalFrames  = fr.GetProperty("totalFrames").GetInt32(),
                    Fps          = fr.GetProperty("fps").GetInt32(),
                    LogStartZoom = fr.GetProperty("logStartZoom").GetDouble(),
                    LogZoomDelta = fr.GetProperty("logZoomDelta").GetDouble(),
                });
            }
            return list;
        }
        catch { return null; }
    }

    private static string ComputeFileSha256Base64(string path)
    {
        using var fs = File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToBase64String(sha.ComputeHash(fs));
    }

    private bool IsAcceptedProtocol(string v)
    {
        foreach (var accepted in AcceptedProtocolVersions)
            if (string.Equals(accepted, v, StringComparison.Ordinal)) return true;
        return false;
    }

    private static Task<ClusterDispatchOutcome> Ok(object result)
        => Task.FromResult(ClusterDispatchOutcome.Ok(result));

    // #2199 — the host policy may throw on a bad region payload: that is a refusal too.
    private string? SafeSubRectPolicy(RenderRequestDto req) => SafePolicy(SubRectPolicy, req);

    private static string? SafePolicy(Func<RenderRequestDto, string?>? policy, RenderRequestDto req)
    {
        try { return policy?.Invoke(req); }
        catch (Exception ex) { return $"{ex.GetType().Name}: {ex.Message}"; }
    }

    private static Task<ClusterDispatchOutcome> Err(string code, string msg)
        => Task.FromResult(ClusterDispatchOutcome.Err(code, msg));
}
