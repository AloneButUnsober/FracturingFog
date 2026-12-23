// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Client/LiveCluster/LiveClusterFrameRunner.cs
//
// #2200 (U4 of #2195) — one live frame through the cluster, client side. The frame is
// planned with the master's own deterministic planner (ClusterCoordinator.PlanLive), so
// tile ids mean the same rectangles on both sides. This machine keeps a share of the
// tiles (taken from the end of the plan; workers claim from the front) and submits the
// rest. While it renders its share, a poll loop draws worker tiles as they land. When
// its share is done it takes back tiles no worker has claimed (live.take), renders
// tiles a worker failed, and finally renders tiles still in a worker's hands as well:
// whichever copy lands first is drawn, the other is dropped. So a slow, hung or lost
// worker never holds the frame up longer than this machine needs to render its tiles,
// and a lost connection turns every missing tile into a local one.
//
// Nothing is drawn after the frame's token is cancelled (a newer frame superseded it),
// and a poll reply for another frame id is discarded whole.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Server.Cluster;
using FracturingFog.Server.Cluster.Protocol;
using FracturingFog.Server.Protocol;

namespace FracturingFog.Client.LiveCluster;

/// <summary>The four live calls, so the runner can be driven over a TLS connection or,
/// in tests, straight against a coordinator.</summary>
public interface ILiveClusterTransport
{
    Task<LiveAckDto> SubmitAsync(LiveSubmitDto submit, CancellationToken ct);
    Task<(LivePollResultDto Result, byte[] Pixels)> PollAsync(string liveId, int waitMs, CancellationToken ct);
    Task<IReadOnlyList<int>> TakeAsync(string liveId, IReadOnlyList<int> tileIds, CancellationToken ct);
    Task CancelAsync(string liveId, CancellationToken ct);
}

/// <summary>Renders one tile on this machine as a worker would (BGRA bytes).</summary>
public delegate Task<byte[]> LiveLocalTileRenderer(TileJobDto tile, CancellationToken ct);

/// <summary>One tile ready to draw.</summary>
public readonly record struct LiveLandedTile(TileJobDto Tile, byte[] Bgra, string Source, string? WorkerId, long RenderMs);

public sealed class LiveFrameResult
{
    public int Tiles { get; init; }
    public int LocalTiles { get; set; }
    public int WorkerTiles { get; set; }
    public int Workers { get; set; }
    public long WallMs { get; set; }
    /// <summary>No worker was connected: nothing was rendered (render the frame locally).</summary>
    public bool NoWorkers { get; set; }
    public bool Cancelled { get; set; }
    /// <summary>The connection failed mid-frame; the missing tiles were rendered here.</summary>
    public bool TransportFailed { get; set; }
    /// <summary>Poll replies for another frame id, discarded.</summary>
    public int StaleRepliesDropped { get; set; }
    /// <summary>Per worker name: tiles drawn and their render times (ms).</summary>
    public Dictionary<string, List<long>> WorkerTileMs { get; } = new(StringComparer.Ordinal);
    public List<long> LocalTileMs { get; } = new();
    public string? Error { get; set; }
}

public static class LiveClusterFrameRunner
{
    /// <summary>How long one live.poll may wait for a tile.</summary>
    public const int PollWaitMs = 100;

    /// <summary>Longest any single call may take before the connection is treated as lost.</summary>
    public static TimeSpan CallTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Render <paramref name="frame"/> (image mode, whole frame) through the cluster.
    /// <paramref name="localShare"/> is the fraction of tiles this machine keeps (0..1).
    /// Returns once every tile went to <paramref name="onTile"/>, the token was cancelled,
    /// or (NoWorkers) the master had no worker to give tiles to.</summary>
    public static async Task<LiveFrameResult> RunAsync(
        long frameId, RenderRequestDto frame, bool subRect, int tilePixels, double localShare,
        ILiveClusterTransport transport, LiveLocalTileRenderer renderLocal,
        Action<LiveLandedTile> onTile, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var plan = ClusterCoordinator.PlanLive(frame, tilePixels, subRect);
        int n = plan.TileCount;
        var result = new LiveFrameResult { Tiles = n };
        if (n == 0) return result;

        // This machine's share: the last tiles of the plan (workers claim from the front).
        int keep = Math.Clamp((int)Math.Round(n * Math.Clamp(localShare, 0, 1)), 1, n);
        var mine = new Queue<int>(Enumerable.Range(n - keep, keep).Reverse());

        LiveAckDto ack;
        try
        {
            ack = await WithTimeout(t => transport.SubmitAsync(new LiveSubmitDto
            {
                FrameId = frameId, Request = frame, TilePixels = tilePixels, SubRect = subRect,
                LocalTiles = mine.ToList(),
            }, t), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            result.Cancelled = true;
            return result;
        }
        if (string.IsNullOrEmpty(ack.LiveId) || ack.Workers == 0)
        {
            result.NoWorkers = true;
            return result;
        }
        result.Workers = ack.Workers;
        string liveId = ack.LiveId;

        var gate = new object();
        var landed = new bool[n];
        int landedCount = 0;
        var localRun = new Dictionary<int, CancellationTokenSource>();   // tiles rendering here now
        var failed = new HashSet<int>();
        List<int> pending = new(), inFlight = new();
        bool transportOk = true, gone = false;
        using var stateChanged = new SemaphoreSlim(0);

        // True when this copy is the first: draw it (under the gate, so the cancel check
        // and the draw cannot interleave with the frame's end).
        bool Land(int id, byte[] bgra, string source, string? workerId, long ms)
        {
            lock (gate)
            {
                if (ct.IsCancellationRequested || landed[id]) return false;
                landed[id] = true;
                landedCount++;
                if (workerId != null)
                {
                    result.WorkerTiles++;
                    if (!result.WorkerTileMs.TryGetValue(source, out var list)) result.WorkerTileMs[source] = list = new();
                    list.Add(ms);
                }
                else { result.LocalTiles++; result.LocalTileMs.Add(ms); }
                if (localRun.TryGetValue(id, out var running)) running.Cancel();   // a worker beat us to it
                onTile(new LiveLandedTile(plan.Tiles[id], bgra, source, workerId, ms));
                return true;
            }
        }

        bool AllLanded() { lock (gate) return landedCount == n; }

        // ── poll loop: worker tiles as they land ──
        var pollTask = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested && !AllLanded())
            {
                LivePollResultDto r; byte[] px;
                try { (r, px) = await WithTimeout(t => transport.PollAsync(liveId, PollWaitMs, t), CancellationToken.None).ConfigureAwait(false); }
                catch (Exception)
                {
                    lock (gate) transportOk = false;
                    stateChanged.Release();
                    return;
                }
                if (r.Gone)
                {
                    lock (gate) gone = true;
                    stateChanged.Release();
                    return;
                }
                if (r.FrameId != frameId)
                {
                    lock (gate) result.StaleRepliesDropped++;
                    continue;
                }
                foreach (var t in r.Tiles)
                {
                    if (t.TileId < 0 || t.TileId >= n) continue;
                    var meta = plan.Tiles[t.TileId];
                    if (t.Width != meta.Render.Width || t.Height != meta.Render.Height
                        || t.ByteLength != t.Width * t.Height * 4 || t.ByteOffset < 0 || t.ByteOffset + t.ByteLength > px.Length)
                        continue;
                    var bgra = new byte[t.ByteLength];
                    Buffer.BlockCopy(px, t.ByteOffset, bgra, 0, t.ByteLength);
                    Land(t.TileId, bgra, string.IsNullOrEmpty(t.WorkerName) ? t.WorkerId : t.WorkerName, t.WorkerId, t.RenderMs);
                }
                lock (gate)
                {
                    foreach (int f in r.Failed) failed.Add(f);
                    pending = r.Pending;
                    inFlight = r.InFlight;
                }
                stateChanged.Release();
            }
        });

        // ── local loop: own share, then failed, then unclaimed, then stragglers ──
        bool stalled = false;   // a wait brought no news: render any missing tile
        try
        {
            while (!ct.IsCancellationRequested && !AllLanded())
            {
                int next = -1;
                bool tryTake = false;
                lock (gate)
                {
                    while (mine.Count > 0 && next < 0)
                    {
                        int id = mine.Dequeue();
                        if (!landed[id]) next = id;
                    }
                    if (next < 0 && (!transportOk || gone || stalled))
                        next = FirstMissing(landed, localRun);
                    stalled = false;
                    if (next < 0)
                        foreach (int f in failed) if (!landed[f] && !localRun.ContainsKey(f)) { next = f; break; }
                    if (next < 0)
                    {
                        // Unclaimed tiles, from the back (workers take from the front).
                        for (int i = pending.Count - 1; i >= 0 && next < 0; i--)
                            if (!landed[pending[i]] && !localRun.ContainsKey(pending[i])) { next = pending[i]; tryTake = true; }
                    }
                    if (next < 0)
                    {
                        // A tile a worker holds: render it too; the first copy wins (MapReduce's
                        // "backup tasks", Dean & Ghemawat, OSDI 2004, section 3.6; see
                        // Docs/Resources-Bibliography.md#dean-ghemawat-2004). The newest claim
                        // first: it is the one furthest from done.
                        for (int i = inFlight.Count - 1; i >= 0 && next < 0; i--)
                            if (!landed[inFlight[i]] && !localRun.ContainsKey(inFlight[i])) next = inFlight[i];
                    }
                }

                if (next < 0)
                {
                    // Nothing to do here now: wait for a poll to change the picture. No news
                    // (replies that cannot be used, say) and every missing tile is fair game.
                    try { stalled = !await stateChanged.WaitAsync(PollWaitMs * 4, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                    continue;
                }

                if (tryTake)
                {
                    IReadOnlyList<int> got;
                    try { got = await WithTimeout(t => transport.TakeAsync(liveId, new[] { next }, t), CancellationToken.None).ConfigureAwait(false); }
                    catch (Exception) { lock (gate) transportOk = false; got = new[] { next }; }
                    if (!got.Contains(next))
                    {
                        // A worker claimed it meanwhile: it is in flight now.
                        lock (gate) { pending.Remove(next); if (!inFlight.Contains(next)) inFlight.Add(next); }
                        continue;
                    }
                    lock (gate) pending.Remove(next);
                }

                using var tileCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                lock (gate)
                {
                    if (landed[next]) continue;
                    localRun[next] = tileCts;
                }
                var tsw = Stopwatch.StartNew();
                byte[]? px = null;
                try { px = await renderLocal(plan.Tiles[next], tileCts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                finally { lock (gate) localRun.Remove(next); }
                if (px != null && !tileCts.IsCancellationRequested)
                    Land(next, px, "this machine", null, tsw.ElapsedMilliseconds);
            }
        }
        finally
        {
            result.Cancelled = ct.IsCancellationRequested && !AllLanded();
            lock (gate) result.TransportFailed = !transportOk;
            // Drop the frame on the master: queued tiles go, late ones are refused.
            if (transportOk)
            {
                try { await WithTimeout(t => transport.CancelAsync(liveId, t), CancellationToken.None).ConfigureAwait(false); }
                catch (Exception) { lock (gate) result.TransportFailed = true; }
            }
            try { await pollTask.ConfigureAwait(false); } catch { }
            result.WallMs = sw.ElapsedMilliseconds;
        }
        return result;
    }

    private static int FirstMissing(bool[] landed, Dictionary<int, CancellationTokenSource> running)
    {
        for (int i = landed.Length - 1; i >= 0; i--)
            if (!landed[i] && !running.ContainsKey(i)) return i;
        return -1;
    }

    /// <summary>A call bounded by <see cref="CallTimeout"/> (a hung connection must not
    /// hang the frame) and by <paramref name="ct"/>.</summary>
    private static async Task<T> WithTimeout<T>(Func<CancellationToken, Task<T>> call, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(CallTimeout);
        var task = call(cts.Token);
        var done = await Task.WhenAny(task, Task.Delay(Timeout.Infinite, cts.Token)).ConfigureAwait(false);
        if (done != task)
        {
            _ = task.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);   // observe a late fault
            ct.ThrowIfCancellationRequested();
            throw new TimeoutException("live cluster call timed out");
        }
        return await task.ConfigureAwait(false);
    }

    private static async Task<bool> WithTimeout(Func<CancellationToken, Task> call, CancellationToken ct)
        => await WithTimeout(async t => { await call(t).ConfigureAwait(false); return true; }, ct).ConfigureAwait(false);
}
