// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/ClusterRows.cs
// #2508 — a worker and a job as the Cluster part shows them: a row of the table, and the details beside
// it. A row stays the same object from one answer of the master to the next, so the chosen one stays chosen.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using FracturingFog.Server.Cluster.Protocol;
using FracturingFog.UI.Avalonia.Controls;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>A line of the details: what, and its value.</summary>
public sealed record DetailLine(string Name, string Value);

public abstract class ClusterRow : ReactiveObject, IListRow
{
    protected const string None = "–";

    /// <summary>The master no longer lists it.</summary>
    public bool IsGone { get; private set; }

    /// <summary>The master's answer does not have it any more.</summary>
    public void Gone() { if (IsGone) return; IsGone = true; RaiseAll(); }

    // Every property at once: an answer brings all of them.
    protected void RaiseAll() => this.RaisePropertyChanged(string.Empty);
    protected void Back() => IsGone = false;

    public abstract IComparable? SortValue(string column);

    protected static string N(long v) => v.ToString("#,0", CultureInfo.InvariantCulture);
    protected static string Local(DateTimeOffset t) => t.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    internal static string Bytes(long b) => b <= 0 ? None
        : b < 1024 ? $"{b} B"
        : b < 1L << 20 ? F(b / 1024.0) + " KB"
        : b < 1L << 30 ? F(b / 1048576.0) + " MB"
        : (b / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB";

    private static string F(double v) => v.ToString(v < 10 ? "0.0" : "0", CultureInfo.InvariantCulture);
}

public sealed class ClusterWorkerRow : ClusterRow
{
    private WorkerSummaryDto _d;
    private int? _silent;   // seconds since the last heartbeat
    private int _late;

    public ClusterWorkerRow(WorkerSummaryDto d, long serverNow, int heartbeatSeconds) { _d = d; Update(d, serverNow, heartbeatSeconds); }

    public void Update(WorkerSummaryDto d, long serverNow, int heartbeatSeconds)
    {
        _d = d;
        // The master itself stops counting a worker as live after three missed heartbeats.
        _late = 3 * (heartbeatSeconds <= 0 ? 5 : heartbeatSeconds);
        _silent = d.LastHeartbeatUnixSeconds <= 0 ? null : (int)Math.Max(0, serverNow - d.LastHeartbeatUnixSeconds);
        Back();
        RaiseAll();
    }

    public string Id => _d.WorkerId;
    public string Name => string.IsNullOrEmpty(_d.WorkerName) ? _d.WorkerId : _d.WorkerName;
    /// <summary>Silent for too long. While it renders a tile it sends nothing, so one with tiles is busy, not late.</summary>
    public bool IsLate => Tiles == 0 && (_silent is not { } s || s > _late);
    public bool IsQuiesced => _d.Quiesced;
    public int Tiles => _d.TilesInFlight;

    private string TileWords => Tiles == 1 ? "1 tile" : $"{N(Tiles)} tiles";

    public DotKind StateKind => IsGone || IsLate ? DotKind.Attention : IsQuiesced ? DotKind.Idle : Tiles > 0 ? DotKind.Busy : DotKind.Good;

    public string StateText => IsGone ? "not in the cluster any more"
        : IsLate ? _silent is { } s ? $"heartbeat late, {ConnectionItemViewModel.Span(s)}" : "no heartbeat yet"
        : IsQuiesced ? Tiles > 0 ? $"quiesced, finishing {TileWords}" : "quiesced"
        : Tiles > 0 ? $"busy, {TileWords}" : "ready";

    public string Os => _d.OsPlatform switch { "" => None, "win" => "Windows", "linux" => "Linux", "macos" => "macOS", var o => o };
    public string Cores => _d.LogicalCores > 0 ? N(_d.LogicalCores) : None;
    public string Ram => Bytes(_d.TotalRamBytes);

    /// <summary>0..100; 0 when the worker cannot tell.</summary>
    public double Cpu => Math.Clamp(_d.CpuPercent, 0, 100);
    public bool KnowsCpu => _d.CpuPercent >= 0;
    public string CpuText => KnowsCpu ? _d.CpuPercent.ToString("0", CultureInfo.InvariantCulture) + " %" : None;

    public string Speed => _d.EmaMsPerKilopixel > 0 ? _d.EmaMsPerKilopixel.ToString("0.0", CultureInfo.InvariantCulture) : None;

    /// <summary>Everything the master knows about it.</summary>
    public IReadOnlyList<DetailLine> Details =>
    [
        new("Worker ID", Id),
        new("Tiles in flight", N(Tiles)),
        new("CPU load", CpuText),
        new("Free memory", Bytes(_d.FreeRamBytes)),
        new("Last heartbeat", _silent is { } s ? ConnectionItemViewModel.Span(s) + " ago" : None),
        new("Speed", _d.EmaMsPerKilopixel > 0 ? $"{Speed} ms for 1,000 pixels, from {N(_d.TileSamples)} tiles" : "not known yet"),
        new("Last note", string.IsNullOrEmpty(_d.LastNote) ? None : _d.LastNote),
        new("System", Os),
        new("CPU", string.IsNullOrEmpty(_d.CpuModel) ? None : _d.CpuModel),
        new("CPU threads", Cores),
        new("Memory", Ram),
        new("GPUs", _d.Gpus.Count == 0 ? "not reported" : string.Join(", ", _d.Gpus)),
        new("Tiles at once", N(_d.MaxConcurrentTiles)),
        new("Tile size it prefers", _d.PreferredTilePixels > 0 ? N(_d.PreferredTilePixels) + " pixels" : None),
        new("Fractal types", _d.SupportedFractalTypes.Count == 0 ? None : string.Join(", ", _d.SupportedFractalTypes)),
        new("Registered", _d.RegisteredAtUnixSeconds <= 0 ? None : Local(DateTimeOffset.FromUnixTimeSeconds(_d.RegisteredAtUnixSeconds))),
        new("Program build", string.IsNullOrEmpty(_d.EngineBuildSha) ? None : _d.EngineBuildSha),
        new("Protocol", string.IsNullOrEmpty(_d.ProtocolVersion) ? None : _d.ProtocolVersion),
    ];

    public override IComparable? SortValue(string column) => column switch
    {
        "name" => Name,
        "state" => (int)StateKind,
        "os" => _d.OsPlatform is { Length: > 0 } o ? o : null,
        "cores" => _d.LogicalCores,
        "ram" => _d.TotalRamBytes,
        "tiles" => Tiles,
        "cpu" => KnowsCpu ? _d.CpuPercent : null,
        "speed" => _d.EmaMsPerKilopixel > 0 ? _d.EmaMsPerKilopixel : null,
        "heartbeat" => _silent,
        _ => null,
    };

    public string Heartbeat => _silent is { } s ? ConnectionItemViewModel.Span(s) : None;
}

public sealed class ClusterJobRow : ClusterRow
{
    private JobSummaryDto _d;

    public ClusterJobRow(JobSummaryDto d) => _d = d;

    public void Update(JobSummaryDto d) { _d = d; Back(); RaiseAll(); }

    public string Id => _d.JobId;
    public string Mode => string.IsNullOrEmpty(_d.Mode) ? None : _d.Mode;
    public string State => _d.JobState;

    /// <summary>Nothing happens to it any more.</summary>
    public bool IsOver => Over(State);
    internal static bool Over(string state) => state is "ready" or "failed" or "cancelled";

    public DotKind StateKind => IsGone ? DotKind.Attention : State switch
    {
        "ready" => DotKind.Good,
        "failed" => DotKind.Attention,
        "queued" or "cancelled" or "" => DotKind.Idle,
        _ => DotKind.Busy,
    };

    /// <summary>The master's word for a state, in the words of the table.</summary>
    public static string Words(string state) => state switch { "" => "Not known", "ready" => "Done", _ => char.ToUpperInvariant(state[0]) + state[1..] };

    public string FailReason => _d.FailReason ?? "";
    public string StateText => IsGone ? "Not kept by the master any more" : FailReason.Length > 0 ? $"{Words(State)}: {FailReason}" : Words(State);

    public double Progress => Math.Clamp(_d.ProgressPercent, 0, 100);
    public string ProgressText => Progress.ToString("0", CultureInfo.InvariantCulture) + " %";

    public string Tiles => _d.TilesTotal > 0 ? $"{N(_d.TilesDone)} of {N(_d.TilesTotal)}" : None;
    private DateTimeOffset? Made => _d.CreatedUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(_d.CreatedUnixMs) : null;

    /// <summary>The time alone for a job of today.</summary>
    public string Created => Made is not { } t ? None
        : t.ToLocalTime().Date == DateTime.Today ? t.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) : t.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    public string Size => Bytes(_d.ArtifactBytes);

    public IReadOnlyList<DetailLine> Details => new DetailLine?[]
    {
        new("Job ID", Id),
        new("Kind", Mode),
        new("Tiles", _d.TilesTotal > 0 ? $"{Tiles}, {N(_d.TilesInFlight)} in flight" : None),
        _d.TotalFrames > 0 ? new("Frames", $"{N(_d.FramesDone)} of {N(_d.TotalFrames)} rendered, {N(_d.EncodedFrames)} encoded") : null,
        new("Created", Made is { } t ? Local(t) : None),
        _d.LastUpdateUnixMs > 0 ? new("Last change", Local(DateTimeOffset.FromUnixTimeMilliseconds(_d.LastUpdateUnixMs))) : null,
        new("Result", _d.ArtifactBytes > 0 ? $"{Size}{(_d.ArtifactExt is { Length: > 0 } x ? ", " + x : "")}" : None),
    }.OfType<DetailLine>().ToList();

    public override IComparable? SortValue(string column) => column switch
    {
        "id" => Id,
        "mode" => _d.Mode is { Length: > 0 } m ? m : null,
        "state" => Array.IndexOf(ClusterViewModel.States, State),
        "progress" => _d.ProgressPercent,
        "tiles" => _d.TilesTotal > 0 ? _d.TilesTotal : null,
        "created" => _d.CreatedUnixMs > 0 ? _d.CreatedUnixMs : null,
        "size" => _d.ArtifactBytes > 0 ? _d.ArtifactBytes : null,
        _ => null,
    };
}
