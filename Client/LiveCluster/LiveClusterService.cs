// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Client/LiveCluster/LiveClusterService.cs
//
// #2200 (U4 of #2195) — the live view's side of live cluster mode (the render host's
// ILiveClusterRenderer). It decides which frames go to the cluster and runs them:
//
//   - only while live cluster mode is on and a connection is configured;
//   - only a frame this machine took longer than the threshold (300 ms by default) to
//     render last time with the same family, size and cap, so a cheap frame never
//     touches the network, and only one it rendered on the CPU (the cluster renders on
//     CPUs: a GPU frame here is not beaten by it);
//   - only a family that splits into exact sub-rect tiles (U3, #2199), so the merged
//     frame equals the same frame rendered here in one piece;
//   - never while the cluster is measured slower than this machine: a cluster frame
//     that took longer than the local estimate twice in a row parks the cluster for
//     that view's settings for 30 s; no worker connected, or a lost connection, parks
//     it for 10 s.
//
// This machine's share of the tiles follows the measured speeds: its tiles per second
// against the workers', from the last frame.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Render;
using FracturingFog.Server.Protocol;

namespace FracturingFog.Client.LiveCluster;

/// <summary>Live cluster settings (the remote render form's Live cluster block).</summary>
public sealed record LiveClusterSettings(bool Enabled, int ThresholdMs = LiveClusterSettings.DefaultThresholdMs,
    int TilePixels = LiveClusterSettings.DefaultTilePixels)
{
    public const int DefaultThresholdMs = 300;
    public const int MinThresholdMs = 50;
    public const int MaxThresholdMs = 60_000;
    public const int DefaultTilePixels = 192;
}

public sealed class LiveClusterService : ILiveClusterRenderer, IAsyncDisposable
{
    /// <summary>Builds the whole-frame request for a view (null + why: the view cannot be sent).</summary>
    public delegate RenderRequestDto? RequestBuilder(in LiveClusterQuery query, out string? why);

    private readonly RequestBuilder _build;
    private readonly Func<RenderRequestDto, string?> _subRectRefusal;
    private readonly LiveLocalTileRenderer _renderLocal;
    private readonly object _gate = new();
    private Func<CancellationToken, Task<ILiveClusterTransport>>? _connect;
    private ILiveClusterTransport? _transport;
    private LiveClusterSettings _settings = new(false);

    // Measured: parked until (UTC ticks) for a view key, or for everything.
    private readonly Dictionary<string, long> _parkedUntil = new(StringComparer.Ordinal);
    private long _allParkedUntil;
    private readonly Dictionary<string, int> _slowStreak = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _refused = new(StringComparer.Ordinal);
    private double _localShare = 0.34;
    private string _lastStatus = "";

    public static TimeSpan SlowPark { get; set; } = TimeSpan.FromSeconds(30);
    public static TimeSpan AbsentPark { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>The service the shell made (the remote render form configures it).</summary>
    public static LiveClusterService? Current { get; set; }

    public event EventHandler<string>? StatusChanged;

    /// <summary>The last frame's result (status, tests).</summary>
    public LiveFrameResult? LastFrame { get; private set; }

    public LiveClusterService(RequestBuilder build, Func<RenderRequestDto, string?> subRectRefusal,
        LiveLocalTileRenderer renderLocal)
    {
        _build = build;
        _subRectRefusal = subRectRefusal;
        _renderLocal = renderLocal;
    }

    public LiveClusterSettings Settings { get { lock (_gate) return _settings; } }

    /// <summary>Turn live cluster mode on or off and say how to reach the master (null: no
    /// connection). A new connection replaces the old one at the next frame.</summary>
    public void Configure(LiveClusterSettings settings, Func<CancellationToken, Task<ILiveClusterTransport>>? connect)
    {
        ILiveClusterTransport? old;
        lock (_gate)
        {
            _settings = settings with
            {
                ThresholdMs = Math.Clamp(settings.ThresholdMs, LiveClusterSettings.MinThresholdMs, LiveClusterSettings.MaxThresholdMs),
                TilePixels = Math.Clamp(settings.TilePixels, FracturingFog.Server.Cluster.TilePlanner.MinTilePixels, 1024),
            };
            old = _transport;
            if (!ReferenceEquals(connect, _connect)) { _transport = null; _connect = connect; }
            else old = null;
            _allParkedUntil = 0;
            _parkedUntil.Clear();
            _slowStreak.Clear();
            _refused.Clear();
        }
        if (old is IAsyncDisposable d) _ = d.DisposeAsync().AsTask();
        Status(settings.Enabled ? "Live cluster on: heavy frames go to the render cluster" : "Live cluster off");
    }

    private static string Key(in LiveClusterQuery q)
        => $"{q.State.FractalType}|{q.Width}x{q.Height}";

    /// <inheritdoc/>
    public bool Wants(in LiveClusterQuery query)
    {
        lock (_gate)
        {
            if (!_settings.Enabled || _connect == null) return false;
            if (query.EstimatedLocalMs < _settings.ThresholdMs) return false;
            long now = DateTime.UtcNow.Ticks;
            if (now < _allParkedUntil) return false;
            string key = Key(query);
            if (_parkedUntil.TryGetValue(key, out long until) && now < until) return false;
            if (_refused.ContainsKey(key)) return false;
            if (query.LocalFrameOnGpu)
            {
                Status("Live cluster: this view renders on this machine's GPU; the cluster renders on CPUs, so it stays here");
                return false;
            }
            return true;
        }
    }

    /// <inheritdoc/>
    public LiveClusterOutcome Render(in LiveClusterQuery query, LiveClusterTileSink sink, CancellationToken ct)
    {
        var q = query;
        return RenderAsync(q, sink, ct).GetAwaiter().GetResult();
    }

    private async Task<LiveClusterOutcome> RenderAsync(LiveClusterQuery q, LiveClusterTileSink sink, CancellationToken ct)
    {
        string key = Key(q);
        var req = _build(in q, out string? why);
        string? refusal = req == null ? why ?? "the view cannot be sent"
            : !FracturingFog.Server.Guard.FractalTypeAllowlist.IsAllowed(q.State.FractalType)
                ? "user-authored code does not render on the cluster"
                : _subRectRefusal(req) is { } sub ? $"it does not split into exact tiles ({sub})" : null;
        if (refusal != null)
        {
            lock (_gate) _refused[key] = refusal;
            Status($"Live cluster: {q.State.FractalType} stays on this machine: {refusal}");
            return LiveClusterOutcome.Declined;
        }

        ILiveClusterTransport transport;
        LiveClusterSettings settings;
        double share;
        try
        {
            (transport, settings, share) = await GetTransportAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return LiveClusterOutcome.Cancelled; }
        catch (Exception ex)
        {
            Park(null, AbsentPark);
            Status($"Live cluster: cannot reach the master ({ex.Message}); rendering here, retrying in {AbsentPark.TotalSeconds:0} s");
            return LiveClusterOutcome.Declined;
        }

        LiveFrameResult r;
        try
        {
            r = await LiveClusterFrameRunner.RunAsync(q.FrameId, req!, subRect: true, settings.TilePixels, share,
                transport, _renderLocal,
                t => sink(t.Tile.OffsetX, t.Tile.OffsetY, t.Tile.Render.Width, t.Tile.Render.Height, t.Bgra, t.Source),
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            DropTransport(transport);
            Park(null, AbsentPark);
            Status($"Live cluster frame failed ({ex.GetType().Name}: {ex.Message}); rendering here");
            return LiveClusterOutcome.Failed;
        }
        LastFrame = r;
        if (r.TransportFailed) { DropTransport(transport); Park(null, AbsentPark); }
        if (r.NoWorkers)
        {
            Park(null, AbsentPark);
            Status($"Live cluster: no worker is connected to the master; rendering here, asking again in {AbsentPark.TotalSeconds:0} s");
            return LiveClusterOutcome.Declined;
        }
        if (r.Cancelled) return LiveClusterOutcome.Cancelled;

        Learn(r);
        Judge(key, r, q.EstimatedLocalMs);
        Status(Describe(r, q.EstimatedLocalMs));
        return LiveClusterOutcome.Completed;
    }

    private async Task<(ILiveClusterTransport, LiveClusterSettings, double)> GetTransportAsync(CancellationToken ct)
    {
        Func<CancellationToken, Task<ILiveClusterTransport>>? connect;
        lock (_gate)
        {
            if (_transport != null) return (_transport, _settings, _localShare);
            connect = _connect ?? throw new InvalidOperationException("no connection configured");
        }
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(LiveClusterFrameRunner.CallTimeout);
        var t = await connect(cts.Token).ConfigureAwait(false);
        lock (_gate)
        {
            if (ReferenceEquals(connect, _connect)) _transport ??= t;
            return (_transport ?? t, _settings, _localShare);
        }
    }

    private void DropTransport(ILiveClusterTransport t)
    {
        lock (_gate) if (ReferenceEquals(_transport, t)) _transport = null;
        if (t is IAsyncDisposable d) _ = d.DisposeAsync().AsTask();
    }

    private void Park(string? key, TimeSpan span)
    {
        long until = (DateTime.UtcNow + span).Ticks;
        lock (_gate)
        {
            if (key == null) _allParkedUntil = until;
            else _parkedUntil[key] = until;
        }
    }

    // This machine's share for the next frame: its tile rate against everyone's.
    private void Learn(LiveFrameResult r)
    {
        double localRate = r.LocalTileMs.Count > 0 ? 1000.0 / Math.Max(1, r.LocalTileMs.Average()) : 0;
        double workerRate = r.WorkerTileMs.Values.Sum(l => l.Count > 0 ? 1000.0 / Math.Max(1, l.Average()) : 0);
        if (localRate <= 0 || workerRate <= 0) return;
        lock (_gate) _localShare = Math.Clamp(localRate / (localRate + workerRate), 0.05, 0.95);
    }

    // Never slower than this machine: two slow frames in a row park the cluster for the view.
    private void Judge(string key, LiveFrameResult r, double localMs)
    {
        bool slow = localMs > 0 && r.WallMs > localMs * 1.1 + 50;
        int streak;
        lock (_gate)
        {
            streak = slow ? (_slowStreak.TryGetValue(key, out int s) ? s + 1 : 1) : 0;
            _slowStreak[key] = streak;
        }
        if (streak >= 2)
        {
            Park(key, SlowPark);
            lock (_gate) _slowStreak[key] = 0;
        }
    }

    private static string Describe(LiveFrameResult r, double localMs)
    {
        var parts = new List<string>
        {
            $"Live cluster: frame {r.WallMs} ms" + (localMs > 0 ? $" (this machine alone ~{localMs:0} ms)" : ""),
            $"{r.Workers} worker{(r.Workers == 1 ? "" : "s")}",
        };
        foreach (var (name, ms) in r.WorkerTileMs.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            parts.Add($"{name}: {ms.Count} tiles, {ms.Average():0} ms/tile");
        if (r.LocalTileMs.Count > 0) parts.Add($"this machine: {r.LocalTileMs.Count} tiles, {r.LocalTileMs.Average():0} ms/tile");
        if (r.TransportFailed) parts.Add("connection lost: the rest rendered here");
        return string.Join("; ", parts);
    }

    private void Status(string text)
    {
        lock (_gate)
        {
            if (text == _lastStatus) return;
            _lastStatus = text;
        }
        StatusChanged?.Invoke(this, text);
    }

    public async ValueTask DisposeAsync()
    {
        ILiveClusterTransport? t;
        lock (_gate) { t = _transport; _transport = null; _connect = null; }
        if (t is IAsyncDisposable d) await d.DisposeAsync().ConfigureAwait(false);
    }
}
