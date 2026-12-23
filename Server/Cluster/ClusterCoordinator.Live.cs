// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Server/Cluster/ClusterCoordinator.Live.cs
// #2200 (U4 of #2195) — live cluster frames. The job path (job.submit → job.status at
// 1 Hz → job.fetch of a merged artifact) is far too slow for a frame on screen, so a
// live frame is a lighter thing: no job store, no merger, no retries. Its worker tiles
// are queued ahead of every batch tile, each delivered tile is held as raw BGRA until
// the client polls it, and a cancel (or 3 s without a poll: the client went away)
// drops the queued tiles at once. A tile a worker is already rendering finishes and is
// refused, so no worker spends more than one tile's time on a dropped frame.
//
// The client renders its own share and takes back tiles no worker has claimed when it
// runs out of its own (live.take), so a slow or absent worker costs at most the tiles
// it holds: the client renders those too and keeps the first copy to land.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Server.Cluster.Protocol;
using FracturingFog.Server.Guard;
using FracturingFog.Server.Protocol;
using FracturingFog.Server.Wire;

namespace FracturingFog.Server.Cluster;

public sealed partial class ClusterCoordinator
{
    /// <summary>#2200 — a live frame not polled for this long is dropped (its client
    /// disconnected or crashed mid-frame). The client polls at least every 250 ms.</summary>
    public TimeSpan LiveIdleTimeout { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>#2200 — longest a live.poll may hold waiting for a tile.</summary>
    public TimeSpan LivePollMaxHold { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>#2200 — most tile bytes one live.poll reply carries (always at least one
    /// tile); the rest wait for the next poll. Keeps a reply far under the wire's frame cap
    /// (<see cref="JsonRpcFraming.DefaultMaxFrameBytes"/>) however large the frame.</summary>
    public int LivePollMaxBytes { get; init; } = 32 * 1024 * 1024;

    /// <summary>#2200 — open live frames at most; the oldest is dropped past this.</summary>
    public int LiveMaxFrames { get; init; } = 16;

    /// <summary>The id prefix of live frames (never a job store id).</summary>
    public const string LiveIdPrefix = "live-";

    private readonly ConcurrentDictionary<string, LiveFrameState> _live = new(StringComparer.Ordinal);

    /// <summary>Open live frames (diagnostics and tests).</summary>
    public int OpenLiveFrames => _live.Count;

    private sealed class LiveFrameState
    {
        public required string LiveId { get; init; }
        public required long FrameId { get; init; }
        public required TilePlanner.Plan Plan { get; init; }
        public required HashSet<int> WorkerTiles { get; init; }
        public readonly object Gate = new();
        public readonly List<(LiveTileDto Meta, byte[] Bgra)> Ready = new();
        public readonly HashSet<int> Delivered = new();
        public readonly HashSet<int> Failed = new();
        public readonly SemaphoreSlim Signal = new(0);
        public long LastTouchTicks;
        public DateTime CreatedUtc { get; init; }
        public void Touch() => Interlocked.Exchange(ref LastTouchTicks, DateTime.UtcNow.Ticks);
    }

    private bool IsLive(string jobId, out LiveFrameState frame)
    {
        frame = null!;
        return jobId.StartsWith(LiveIdPrefix, StringComparison.Ordinal) && _live.TryGetValue(jobId, out frame!);
    }

    private Task<ClusterDispatchOutcome> HandleLiveSubmitAsync(JsonElement? rawParams)
    {
        if (Dispatcher is null) return Err("not-configured", "master has no dispatcher");
        LiveSubmitDto? dto;
        try { dto = rawParams?.Deserialize<LiveSubmitDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null) return Err("bad-request", "missing params");

        var req = dto.Request;
        if (req.Width <= 0 || req.Height <= 0 || req.Width > 16384 || req.Height > 16384)
            return Err("bad-request", $"live frame size {req.Width}x{req.Height} out of range");
        try
        {
            if (!string.IsNullOrEmpty(req.ThemeJson)) ThemePayloadValidator.Validate(req.ThemeJson);
            if (!string.IsNullOrEmpty(req.RegionJson)) RegionPayloadValidator.Validate(req.RegionJson);
        }
        catch (Exception ex) { return Err("bad-request", ex.Message); }
        req.Mode = "image";
        req.SuppressDecorations = true;

        if (SafePolicy(ThemeTilePolicy, req) is { } themeWhy) return Err("untileable-theme", themeWhy);   // #2266
        if (dto.SubRect)
        {
            string? why = SubRectPolicy == null ? "no sub-rect policy on this master" : SafeSubRectPolicy(req);
            if (why != null) return Err("untileable-fractal", $"sub-rect tiling: {why}");
        }
        else if (!TilePlanner.ValidateForTiling(req.FractalType, out string? whyNot))
            return Err("untileable-fractal", whyNot!);

        SweepLiveFrames();

        var window = TimeSpan.FromSeconds(Registry.HeartbeatIntervalSeconds * 3);
        DateTime now = Registry.NowUtc();
        int workers = Registry.Snapshot().Count(w => !w.Quiesced && now - w.LastHeartbeatUtc <= window);
        if (workers == 0) return Ok(new LiveAckDto { Workers = 0 });

        TilePlanner.Plan plan;
        try { plan = PlanLive(req, dto.TilePixels, dto.SubRect); }
        catch (Exception ex) { return Err("plan-failed", ex.Message); }

        string liveId = LiveIdPrefix + Guid.NewGuid().ToString("N");
        var local = new HashSet<int>(dto.LocalTiles);
        var workerTiles = new List<TileJobDto>();
        foreach (var t in plan.Tiles)
        {
            t.JobId = liveId;
            if (!local.Contains(t.TileId)) workerTiles.Add(t);
        }
        var state = new LiveFrameState
        {
            LiveId = liveId, FrameId = dto.FrameId, Plan = plan, CreatedUtc = DateTime.UtcNow,
            WorkerTiles = new HashSet<int>(workerTiles.Select(t => t.TileId)),
        };
        state.Touch();
        _live[liveId] = state;
        if (workerTiles.Count > 0) Dispatcher.EnqueueJob(liveId, workerTiles, priority: true);
        return Ok(new LiveAckDto
        {
            LiveId = liveId, TileCount = plan.TileCount, WorkerTiles = workerTiles.Count, Workers = workers,
        });
    }

    /// <summary>The plan both the client and the master make of a live frame: the same
    /// deterministic planner with no worker hints, so a tile id names the same rectangle
    /// on both sides.</summary>
    public static TilePlanner.Plan PlanLive(RenderRequestDto request, int tilePixels, bool subRect)
        => subRect
            ? TilePlanner.PlanImageSubRect(request, tilePixels)
            : TilePlanner.PlanImage(request, tilePixels);

    private async Task<ClusterDispatchOutcome> HandleLivePollAsync(JsonElement? rawParams, CancellationToken ct)
    {
        LivePollDto? dto;
        try { dto = rawParams?.Deserialize<LivePollDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return ClusterDispatchOutcome.Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null) return ClusterDispatchOutcome.Err("bad-request", "missing params");
        if (!IsLive(dto.LiveId, out var lf))
            return ClusterDispatchOutcome.Ok(new LivePollResultDto { Gone = true });
        lf.Touch();

        bool ready;
        lock (lf.Gate) ready = lf.Ready.Count > 0;
        if (!ready)
        {
            var hold = TimeSpan.FromMilliseconds(Math.Clamp(dto.WaitMs, 0, (int)LivePollMaxHold.TotalMilliseconds));
            try { if (hold > TimeSpan.Zero) await lf.Signal.WaitAsync(hold, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            lf.Touch();
        }

        var result = new LivePollResultDto { FrameId = lf.FrameId };
        List<(LiveTileDto Meta, byte[] Bgra)> batch;
        lock (lf.Gate)
        {
            long bytes = 0;
            int take = 0;
            while (take < lf.Ready.Count && (take == 0 || bytes + lf.Ready[take].Bgra.Length <= LivePollMaxBytes))
                bytes += lf.Ready[take++].Bgra.Length;
            batch = lf.Ready.GetRange(0, take);
            lf.Ready.RemoveRange(0, take);
            result.Failed.AddRange(lf.Failed);
        }
        int total = 0;
        foreach (var (_, px) in batch) total += px.Length;
        byte[] trailer = new byte[total];
        int at = 0;
        foreach (var (meta, px) in batch)
        {
            Buffer.BlockCopy(px, 0, trailer, at, px.Length);
            meta.ByteOffset = at;
            meta.ByteLength = px.Length;
            at += px.Length;
            result.Tiles.Add(meta);
        }

        if (Dispatcher != null && Dispatcher.KnowsJob(lf.LiveId))
        {
            var states = Dispatcher.SnapshotTileStates(lf.LiveId);
            foreach (int id in lf.WorkerTiles)
            {
                if (states.TryGetValue(id, out var s))
                {
                    if (s.State == "inflight") result.InFlight.Add(id);
                }
                else if (!result.Failed.Contains(id)) result.Pending.Add(id);
            }
        }
        return ClusterDispatchOutcome.OkBinary(result, trailer);
    }

    private Task<ClusterDispatchOutcome> HandleLiveTakeAsync(JsonElement? rawParams)
    {
        if (Dispatcher is null) return Err("not-configured", "master has no dispatcher");
        LiveTakeDto? dto;
        try { dto = rawParams?.Deserialize<LiveTakeDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null) return Err("bad-request", "missing params");
        if (!IsLive(dto.LiveId, out var lf)) return Ok(new LiveTakeResultDto());
        lf.Touch();
        var taken = Dispatcher.TakePending(lf.LiveId, dto.TileIds, "live-client");
        return Ok(new LiveTakeResultDto { Taken = new List<int>(taken) });
    }

    private Task<ClusterDispatchOutcome> HandleLiveCancelAsync(JsonElement? rawParams)
    {
        LiveCancelDto? dto;
        try { dto = rawParams?.Deserialize<LiveCancelDto>(JsonRpcFraming.JsonOpts); }
        catch (Exception ex) { return Err("bad-request", $"invalid params: {ex.Message}"); }
        if (dto is null) return Err("bad-request", "missing params");
        return Ok(new LiveCancelAckDto { Cancelled = DropLiveFrame(dto.LiveId, "cancelled") });
    }

    private bool DropLiveFrame(string liveId, string why)
    {
        if (!liveId.StartsWith(LiveIdPrefix, StringComparison.Ordinal)) return false;
        Dispatcher?.RetireJob(liveId);
        if (!_live.TryRemove(liveId, out var lf)) return false;
        lock (lf.Gate) lf.Ready.Clear();
        try { lf.Signal.Release(); } catch (SemaphoreFullException) { }
        if (why != "cancelled")
            _log.Event("live-frame-dropped", new Dictionary<string, object?> { ["liveId"] = liveId, ["why"] = why });
        return true;
    }

    /// <summary>Drop live frames whose client stopped polling, and the oldest past the cap.</summary>
    private void SweepLiveFrames()
    {
        long cutoff = (DateTime.UtcNow - LiveIdleTimeout).Ticks;
        foreach (var kv in _live)
            if (Interlocked.Read(ref kv.Value.LastTouchTicks) < cutoff) DropLiveFrame(kv.Key, "idle");
        while (_live.Count >= Math.Max(1, LiveMaxFrames))
        {
            var oldest = _live.Values.OrderBy(f => f.CreatedUtc).FirstOrDefault();
            if (oldest == null || !DropLiveFrame(oldest.LiveId, "over-cap")) break;
        }
    }

    /// <summary>tile.deliver for a live frame: hold the BGRA tile for the client's poll.</summary>
    private Task<ClusterDispatchOutcome> HandleLiveDeliver(TileDeliverDto dto, WorkerEntry worker,
        byte[] decoded, LiveFrameState lf)
    {
        if (dto.TileId < 0 || dto.TileId >= lf.Plan.TileCount)
            return Ok(new TileDeliverAckDto { Accepted = false, RefuseReason = "tile-not-in-flight" });
        var meta = lf.Plan.Tiles[dto.TileId];
        int w = meta.Render.Width, h = meta.Render.Height;
        if (dto.Width != w || dto.Height != h)
            return Ok(new TileDeliverAckDto { Accepted = false, RefuseReason = "size-mismatch" });

        byte[] bgra;
        if (string.Equals(dto.PayloadKind, "rgba", StringComparison.Ordinal)) bgra = decoded;
        else if (Codec != null)
        {
            try
            {
                bgra = Codec.DecodePngToBgra(decoded, out int dw, out int dh);
                if (dw != w || dh != h)
                    return Ok(new TileDeliverAckDto { Accepted = false, RefuseReason = "size-mismatch" });
            }
            catch (Exception ex) { return Err("decode-failed", ex.Message); }
        }
        else return Err("not-configured", "master has no image codec for a PNG live tile");
        if (bgra.Length != (long)w * h * 4)
            return Ok(new TileDeliverAckDto { Accepted = false, RefuseReason = "size-mismatch" });

        // First copy wins (a stolen duplicate, or a tile the client took back, is a no-op).
        if (!Dispatcher!.AcceptDelivery(lf.LiveId, dto.TileId, dto.WorkerId))
            return Ok(new TileDeliverAckDto { Accepted = true });
        try { worker.RecordTileTime((long)w * h, dto.RenderMs); } catch { }

        var tile = new LiveTileDto
        {
            TileId = dto.TileId, OffsetX = meta.OffsetX, OffsetY = meta.OffsetY, Width = w, Height = h,
            WorkerId = dto.WorkerId, WorkerName = worker.WorkerName, RenderMs = dto.RenderMs,
        };
        lock (lf.Gate)
        {
            if (!_live.ContainsKey(lf.LiveId)) return Ok(new TileDeliverAckDto { Accepted = false, RefuseReason = "unknown-job" });
            lf.Ready.Add((tile, bgra));
            lf.Delivered.Add(dto.TileId);
        }
        try { lf.Signal.Release(); } catch (SemaphoreFullException) { }
        return Ok(new TileDeliverAckDto { Accepted = true });
    }

    /// <summary>tile.error (or a lost worker) for a live frame: no retry — the client
    /// renders the tile itself as soon as its poll reports it.</summary>
    private void LiveTileFailed(LiveFrameState lf, int tileId, string? workerId)
    {
        if (workerId != null
            && Dispatcher!.RecordFailure(lf.LiveId, tileId, workerId, allowRetry: false) == TileDispatcher.FailureResult.NotOwned)
            return;
        Dispatcher!.AcceptDelivery(lf.LiveId, tileId, "failed");
        lock (lf.Gate) lf.Failed.Add(tileId);
        try { lf.Signal.Release(); } catch (SemaphoreFullException) { }
    }
}
