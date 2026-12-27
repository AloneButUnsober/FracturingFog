// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/ZoomPathEditorViewModel.cs
//
// #2193 — the camera path editor's Zoom path mode, for a 2D shot's camera track
// (#2188). The 3D modes (Orbit / Dive / Fly-through) stay in CameraPathEditorViewModel;
// this is the fourth mode, with its own views because its keys are 2D views (exact
// centre, log zoom, rotation), not orbit positions:
//   • the plane view (top) — the complex plane over a low-res render of an overview,
//     each key's frame drawn at its size and turn; drag a key to move it, double-click
//     to add one, the wheel zooms the overview;
//   • the depth view (side) — log zoom along the shot's time: drag a key up / down to
//     change its zoom, left / right to retime it; click or drag elsewhere to scrub;
//   • the camera view at the playhead (click to aim the selected key there);
//   • timing (constant zoom rate / ease in-out / per key) and the closed loop as for the
//     3D modes; shape presets; destination from the live view (after Discover) and the
//     session's Julia morph path import.
// No Avalonia types (unit-tested directly); the maths is in
// Abstractions/Animation/ZoomPathEditing.cs.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Abstractions.Animation;
using FracturingFog.FFMath;
using FracturingFog.Models;
using FracturingFog.Render;
using ReactiveUI;

using SysMath = System.Math;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>What the Zoom path editor needs from the shot and the live view (#2193).</summary>
public sealed record ZoomPathEditorContext
{
    /// <summary>The shot's 2D fractal type.</summary>
    public FractalType Type { get; init; } = FractalType.Mandelbrot;

    /// <summary>The shot's length, seconds.</summary>
    public double DurationSeconds { get; init; } = 5;

    /// <summary>The shot's 2D track (null or empty: start from a straight zoom).</summary>
    public View2DTrack? Track { get; init; }

    /// <summary>The live view as a key, when it shows this shot's type (the destination
    /// after a Discover tool moved it).</summary>
    public View2DKey? LiveKey { get; init; }

    /// <summary>The session's Julia morph path: the view before the first step, then
    /// each layer (empty / null: nothing to import).</summary>
    public IReadOnlyList<View2DKey>? MorphPath { get; init; }

    /// <summary>Renders a pose off-screen as ARGB pixels (camera view, overview).</summary>
    public Func<View2DPose, int, int, uint[]?>? Render { get; init; }
}

/// <summary>One key as the Zoom path views draw it: plane offset from the overview
/// centre in overview screen widths, the frame's width relative to the overview's,
/// its log zoom and turn (#2193).</summary>
public readonly record struct ZoomPathViewKey(int Index, double Time, double X, double Y,
    double FrameScale, double ZoomLog10, double RotationDeg);

/// <summary>One sample of the played path as the Zoom path views draw it (#2193).</summary>
public readonly record struct ZoomPathViewSample(double Time, double X, double Y, double ZoomLog10, double RotationDeg);

public sealed class ZoomPathEditorViewModel : ReactiveObject
{
    /// <summary>Plane / camera render size (16:9 as the camera path editor).</summary>
    public const int ViewW = 384, ViewH = 216;
    public const double ViewAspect = (double)ViewW / ViewH;

    private const int SampleCount = 240;

    private readonly ZoomPathEditorContext _ctx;
    private View2DTrack _working;               // open keys (the closing key is added on output)
    private View2DTrack _effective = new();     // as played: closed + retimed
    private List<ZoomPathViewSample> _samples = new();
    private CancellationTokenSource? _shapeCts;

    public ZoomPathEditorViewModel(ZoomPathEditorContext context)
    {
        _ctx = context ?? throw new ArgumentNullException(nameof(context));
        _duration = context.DurationSeconds > 0 ? context.DurationSeconds : 5.0;

        if (context.Track is { Keys.Count: >= 2 } given)
        {
            _working = given.Clone();
            _working.Sort();
            _interpolation = given.Interpolation;
            _timing = CameraPathTiming.PerKey;   // keep the author's own timing
            if (ZoomPathEditing.IsClosed(_working))
            {
                _closedLoop = true;
                _closeGap = _working.Keys[^1].Time - _working.Keys[^2].Time;
                _working.Keys.RemoveAt(_working.Keys.Count - 1);
            }
        }
        else
        {
            var start = context.Track is { Keys.Count: 1 } one ? one.Keys[0].Clone() : ZoomPathEditing.HomeKey();
            _working = ZoomPathEditing.Straight(start, DefaultDestination(start), _duration);
        }

        ApplyCommand = ReactiveCommand.Create(Apply);
        CancelCommand = ReactiveCommand.Create(() => CloseRequested?.Invoke(this, false));
        DeleteKeyCommand = ReactiveCommand.Create(DeleteSelectedKey);
        AddKeyAtPlayheadCommand = ReactiveCommand.Create(AddKeyAtPlayhead);
        UseLiveViewCommand = ReactiveCommand.Create(UseLiveView);
        ImportMorphPathCommand = ReactiveCommand.Create(ImportMorphPath);
        FitOverviewCommand = ReactiveCommand.Create(FitOverview);
        ShapeCommand = ReactiveCommand.CreateFromTask<ZoomPathShape>(ApplyShapeAsync);
        FitOverview();
        Rebuild();
    }

    // ── Context ─────────────────────────────────────────────────────────────

    public FractalType Type => _ctx.Type;
    public string Title => $"Camera path — Zoom path ({Type})";
    public bool HasCameraView => _ctx.Render != null;
    public bool HasLiveKey => _ctx.LiveKey != null;
    public bool HasMorphPath => _ctx.MorphPath is { Count: >= 2 };

    /// <summary>Zoom to minibrot runs the Mandelbrot minibrot finder.</summary>
    public bool CanMinibrot => Type == FractalType.Mandelbrot;

    public string CameraViewHint => HasCameraView
        ? "Click the picture to aim the selected key (or the last) there."
        : "The camera view renders when the app's renderer is available.";

    public string ModeHelp =>
        "Keys are views: an exact centre, a zoom at any depth and a turn. Between keys the zoom "
        + "moves at a constant rate and the point both keys show at the same place stays put. "
        + "The live view previews centre and zoom; the turn shows in the export.";

    public IReadOnlyList<ZoomPathShapeItem> Shapes { get; } =
        ZoomPathEditing.Shapes.Select(s => new ZoomPathShapeItem(s, ZoomPathEditing.ShapeLabel(s))).ToList();

    public IReadOnlyList<CameraInterpolation> InterpolationKinds { get; } =
        new[] { CameraInterpolation.Linear, CameraInterpolation.CatmullRom };

    public IReadOnlyList<CameraEase> EaseKinds { get; } = Enum.GetValues<CameraEase>();

    // ── Track settings ──────────────────────────────────────────────────────

    private double _duration;
    public double DurationSeconds
    {
        get => _duration;
        set
        {
            double v = SysMath.Clamp(double.IsFinite(value) ? value : 5.0, 0.1, 3600);
            if (v == _duration) return;
            // Per key: scale the keys with the shot (Retime keeps the proportions).
            double s = v / _duration;
            foreach (var k in _working.Keys) k.Time *= s;
            _closeGap *= s;
            this.RaiseAndSetIfChanged(ref _duration, v);
            Rebuild();
        }
    }

    private CameraInterpolation _interpolation = CameraInterpolation.Linear;
    public CameraInterpolation Interpolation
    {
        get => _interpolation;
        set { this.RaiseAndSetIfChanged(ref _interpolation, value); Rebuild(); }
    }

    private CameraPathTiming _timing = CameraPathTiming.ConstantSpeed;
    public CameraPathTiming Timing
    {
        get => _timing;
        set
        {
            if (_timing == value) return;
            this.RaiseAndSetIfChanged(ref _timing, value);
            this.RaisePropertyChanged(nameof(TimingConstant));
            this.RaisePropertyChanged(nameof(TimingEase));
            this.RaisePropertyChanged(nameof(TimingPerKey));
            Rebuild();
        }
    }

    public bool TimingConstant { get => _timing == CameraPathTiming.ConstantSpeed; set { if (value) Timing = CameraPathTiming.ConstantSpeed; } }
    public bool TimingEase { get => _timing == CameraPathTiming.EaseInOut; set { if (value) Timing = CameraPathTiming.EaseInOut; } }
    public bool TimingPerKey { get => _timing == CameraPathTiming.PerKey; set { if (value) Timing = CameraPathTiming.PerKey; } }

    public string TimingHint => _timing switch
    {
        CameraPathTiming.ConstantSpeed => "Constant zoom rate: each segment's time follows the decades it zooms (plus its turn and pan).",
        CameraPathTiming.EaseInOut => "Constant zoom rate, easing out of the first key and into the last.",
        _ => "Per key: the keys keep their own times and eases (drag them in the depth view).",
    };

    private bool _closedLoop;
    private double _closeGap;
    /// <summary>Return to the first key at the end (a zoom in and back out).</summary>
    public bool ClosedLoop
    {
        get => _closedLoop;
        set
        {
            if (_closedLoop == value) return;
            this.RaiseAndSetIfChanged(ref _closedLoop, value);
            if (value && _closeGap <= 0 && _working.Keys.Count >= 2)
                _closeGap = (_working.Keys[^1].Time - _working.Keys[0].Time) / (_working.Keys.Count - 1);
            Rebuild();
        }
    }

    public int KeyCount => _working.Keys.Count;
    public string KeysText => $"{_effective.Keys.Count}{(_closedLoop ? " (closed)" : "")}";

    // ── Keys as drawn ───────────────────────────────────────────────────────

    /// <summary>The keys as played (closed + retimed); the closing key repeats the first.</summary>
    public View2DTrack Effective => _effective;

    public IReadOnlyList<ZoomPathViewSample> Samples => _samples;

    public IReadOnlyList<ZoomPathViewKey> ViewKeys
    {
        get
        {
            var list = new List<ZoomPathViewKey>(_effective.Keys.Count);
            for (int i = 0; i < _effective.Keys.Count; i++)
            {
                var k = _effective.Keys[i];
                var (x, y) = PlaneOf(k);
                list.Add(new ZoomPathViewKey(i, k.Time, x, y, SysMath.Pow(10, _overviewL - k.ZoomLog10), k.ZoomLog10, k.RotationDeg));
            }
            return list;
        }
    }

    /// <summary>True for the closing key (it moves with the first).</summary>
    public bool IsClosingKey(int index) => _closedLoop && index == _effective.Keys.Count - 1 && index > 0;

    private (double X, double Y) PlaneOf(View2DKey k)
        => View2DTrack.TryCentre(k, out var c, _overviewCentre.Precision) ? ZoomPathEditing.Offset(c, _overviewCentre, _overviewL) : (double.NaN, double.NaN);

    /// <summary>The log zoom range the depth view shows.</summary>
    public (double Min, double Max) DepthRange
    {
        get
        {
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            foreach (var k in _effective.Keys) { lo = SysMath.Min(lo, k.ZoomLog10); hi = SysMath.Max(hi, k.ZoomLog10); }
            foreach (var s in _samples) { lo = SysMath.Min(lo, s.ZoomLog10); hi = SysMath.Max(hi, s.ZoomLog10); }
            if (!double.IsFinite(lo)) (lo, hi) = (0, 1);
            double pad = SysMath.Max(0.25, (hi - lo) * 0.08);
            return (lo - pad, hi + pad);
        }
    }

    // ── Overview (the plane view's frame) ───────────────────────────────────

    private ExactCentre _overviewCentre;
    private double _overviewL;

    /// <summary>The plane view's frame: the overview pose (unturned).</summary>
    public View2DPose OverviewPose => new(_overviewCentre, _overviewL, 0);

    public string OverviewText => $"Overview zoom {ZoomPathEditing.ZoomLabel(_overviewL)}";

    /// <summary>Fit the overview to the shallowest key, a little wider.</summary>
    public void FitOverview()
    {
        var first = _working.Keys.OrderBy(k => k.ZoomLog10).FirstOrDefault() ?? ZoomPathEditing.HomeKey();
        if (!View2DTrack.TryCentre(first, out var c)) View2DTrack.TryCentre(ZoomPathEditing.HomeKey(), out c);
        SetOverview(c, first.ZoomLog10 - 0.25);
    }

    /// <summary>Zoom the overview by <paramref name="decades"/> about the plane point
    /// (<paramref name="x"/>, <paramref name="y"/>) (overview screen widths): the point
    /// stays under the pointer.</summary>
    public void ZoomOverview(double decades, double x, double y)
    {
        double nl = _overviewL + decades;
        double keep = 1 - SysMath.Pow(10, -decades);   // the centre moves toward the point by this share
        var c = _overviewCentre.TranslatePixels(x * keep * ZoomPathEditing.PlaneExtent, y * keep * ZoomPathEditing.PlaneExtent,
            SysMath.Pow(10, -_overviewL), -_overviewL, SysMath.Max(_overviewCentre.Precision, BigFloat.PrecisionForZoom(nl + 4)));
        SetOverview(c, nl);
    }

    private void SetOverview(ExactCentre c, double l)
    {
        _overviewCentre = c.WithPrecision(SysMath.Max(c.Precision, BigFloat.PrecisionForZoom(l + 4)));
        _overviewL = l;
        this.RaisePropertyChanged(nameof(OverviewText));
        if (_effective.Keys.Count > 0) RebuildSamples();
        OverviewChanged?.Invoke(this, EventArgs.Empty);
        PathChanged?.Invoke(this, EventArgs.Empty);
    }

    // ── Playhead / camera view ──────────────────────────────────────────────

    private double _playhead;
    public double Playhead
    {
        get => _playhead;
        set
        {
            double v = SysMath.Clamp(double.IsFinite(value) ? value : 0, 0, _effective.Duration);
            if (v == _playhead) return;
            this.RaiseAndSetIfChanged(ref _playhead, v);
            this.RaisePropertyChanged(nameof(PlayheadText));
            PlayheadChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public string PlayheadText
    {
        get
        {
            var p = PoseAt(_playhead);
            return p is { } v
                ? $"{_playhead:0.##} s · zoom {ZoomPathEditing.ZoomLabel(v.ZoomLog10)} · {v.RotationDeg:0.#}°"
                : $"{_playhead:0.##} s";
        }
    }

    /// <summary>The played pose at <paramref name="time"/> (null when a key is unreadable).</summary>
    public View2DPose? PoseAt(double time)
    {
        try { return _effective.Keys.Count > 0 ? _effective.Evaluate(time) : null; }
        catch (FormatException) { return null; }
    }

    /// <summary>Render <paramref name="pose"/> off-screen (camera view / overview).</summary>
    public uint[]? Render(View2DPose pose, int w, int h) => _ctx.Render?.Invoke(pose, w, h);

    /// <summary>A click on the camera view at (fx, fy) (0..1 across / down): aim the
    /// selected key (or the last) at that point, keeping its zoom and turn.</summary>
    public bool AimAt(double fx, double fy)
    {
        if (PoseAt(_playhead) is not { } pose) return false;
        var point = ZoomPathEditing.PointAt(pose, fx, fy, ViewAspect);
        var key = SelectedWorkingKey() ?? _working.Keys[^1];
        (key.CenterX, key.CenterY) = point.ToStrings();
        SetStatus($"Aimed key {_working.Keys.IndexOf(key) + 1} at the clicked point.", false);
        Rebuild();
        return true;
    }

    // ── Selection and key editing ───────────────────────────────────────────

    private int _selected = -1;
    /// <summary>The selected key (effective index; the closing key selects the first).</summary>
    public int SelectedKey
    {
        get => _selected;
        set
        {
            int v = value >= 0 && value < _effective.Keys.Count ? (IsClosingKey(value) ? 0 : value) : -1;
            if (v == _selected) return;
            this.RaiseAndSetIfChanged(ref _selected, v);
            RaiseKeyFields();
            PathChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool HasSelectedKey => _selected >= 0;
    public string SelectedKeyTitle => _selected >= 0 ? $"Key {_selected + 1}" : "";

    private View2DKey? SelectedWorkingKey() => _selected >= 0 && _selected < _working.Keys.Count ? _working.Keys[_selected] : null;

    public double KeyTime
    {
        get => SelectedWorkingKey()?.Time ?? 0;
        set => MoveKeyTime(_selected, value);
    }

    public CameraEase KeyEase
    {
        get => SelectedWorkingKey()?.Ease ?? CameraEase.None;
        set
        {
            if (SelectedWorkingKey() is not { } k || k.Ease == value) return;
            k.Ease = value;
            Timing = CameraPathTiming.PerKey;
            Rebuild();
        }
    }

    public string KeyZoomText
    {
        get => SelectedWorkingKey() is { } k ? FracturingFog.ViewState.ZoomLog.FormatLog10(k.ZoomLog10, 10) : "";
        set
        {
            if (SelectedWorkingKey() is not { } k) return;
            if (!FracturingFog.ViewState.ZoomLog.TryParse(value, out _, out double l)) { SetStatus("The zoom can't be read (try 2.5E+40 or 1e500).", true); return; }
            SetKeyZoom(_selected, l);
        }
    }

    public double KeyRotationDeg
    {
        get => SelectedWorkingKey()?.RotationDeg ?? 0;
        set
        {
            if (SelectedWorkingKey() is not { } k || !double.IsFinite(value) || k.RotationDeg == value) return;
            k.RotationDeg = value;
            Rebuild();
        }
    }

    public string KeyCenterX
    {
        get => SelectedWorkingKey()?.CenterX ?? "";
        set => SetKeyCentreText(value, null);
    }

    public string KeyCenterY
    {
        get => SelectedWorkingKey()?.CenterY ?? "";
        set => SetKeyCentreText(null, value);
    }

    private void SetKeyCentreText(string? x, string? y)
    {
        if (SelectedWorkingKey() is not { } k) return;
        var probe = k.Clone();
        if (x != null) probe.CenterX = x.Trim();
        if (y != null) probe.CenterY = y.Trim();
        if (!View2DTrack.TryCentre(probe, out _)) { SetStatus("The centre can't be read: decimal numbers, any number of digits.", true); return; }
        k.CenterX = probe.CenterX;
        k.CenterY = probe.CenterY;
        Rebuild();
    }

    /// <summary>Set key <paramref name="index"/>'s log zoom (the depth view's vertical drag).</summary>
    public void SetKeyZoom(int index, double zoomLog10)
    {
        int i = IsClosingKey(index) ? 0 : index;
        if (i < 0 || i >= _working.Keys.Count || !double.IsFinite(zoomLog10)) return;
        _working.Keys[i].ZoomLog10 = zoomLog10;
        Rebuild();
    }

    /// <summary>Move key <paramref name="index"/> to <paramref name="time"/> (the depth
    /// view's horizontal drag): per-key timing from then on.</summary>
    public void MoveKeyTime(int index, double time)
    {
        if (index < 0 || !double.IsFinite(time)) return;
        if (IsClosingKey(index))
        {
            _closeGap = SysMath.Max(0.05, time - _working.Keys[^1].Time);
        }
        else
        {
            if (index >= _working.Keys.Count) return;
            double lo = index > 0 ? _working.Keys[index - 1].Time + 0.01 : 0;
            double hi = index + 1 < _working.Keys.Count ? _working.Keys[index + 1].Time - 0.01 : _duration;
            if (index == 0) time = 0;
            _working.Keys[index].Time = SysMath.Clamp(time, lo, SysMath.Max(lo, hi));
        }
        Timing = CameraPathTiming.PerKey;
        Rebuild();
    }

    /// <summary>Drag key <paramref name="index"/> in the plane view by (dx, dy) overview
    /// screen widths: its centre moves exactly by that much.</summary>
    public void NudgeKey(int index, double dx, double dy)
    {
        int i = IsClosingKey(index) ? 0 : index;
        if (i < 0 || i >= _working.Keys.Count) return;
        ZoomPathEditing.Nudge(_working.Keys[i], dx, dy, _overviewL);
        Rebuild();
    }

    /// <summary>Double-click on the plane at (x, y) overview widths: a new last key there,
    /// ten times closer than the last.</summary>
    public void AddKeyAt(double x, double y)
    {
        var last = _working.Keys[^1];
        var k = last.Clone();
        var pt = ZoomPathEditing.PointAt(OverviewPose, x + 0.5, y * ViewAspect + 0.5, ViewAspect);
        (k.CenterX, k.CenterY) = pt.ToStrings();
        k.ZoomLog10 = last.ZoomLog10 + 1;
        k.Time = last.Time + SysMath.Max(0.5, _duration / SysMath.Max(1, _working.Keys.Count));
        _working.Keys.Add(k);
        SelectedKey = -1;
        if (_timing == CameraPathTiming.PerKey) ScaleToDuration();
        Rebuild();
        SelectedKey = _working.Keys.Count - 1;
    }

    private void AddKeyAtPlayhead()
    {
        if (_effective.Keys.Count == 0) return;
        double t = _playhead;
        if (_working.Keys.Any(k => SysMath.Abs(k.Time - t) < 0.01)) { SetStatus("There is a key at the playhead already.", false); return; }
        if (t >= _working.Keys[^1].Time)
        {
            if (PoseAt(t) is not { } p) return;
            _working.Keys.Add(ZoomPathEditing.KeyOf(p, t));
        }
        else ZoomPathEditing.InsertAt(_working, t);
        Timing = CameraPathTiming.PerKey;
        Rebuild();
        SelectedKey = _working.Keys.FindIndex(k => SysMath.Abs(k.Time - t) < 1e-9);
    }

    private void DeleteSelectedKey()
    {
        if (SelectedWorkingKey() is not { } k) return;
        if (_working.Keys.Count <= 2) { SetStatus("A zoom path keeps at least two keys.", true); return; }
        _working.Keys.Remove(k);
        SelectedKey = -1;
        Rebuild();
    }

    private void ScaleToDuration()
    {
        double t0 = _working.Keys[0].Time, span = _working.Keys[^1].Time - t0;
        double end = _closedLoop ? _duration - _closeGap : _duration;
        if (span <= 0 || end <= 0) return;
        foreach (var key in _working.Keys) key.Time = (key.Time - t0) / span * end;
    }

    // ── Shapes, destination and import ──────────────────────────────────────

    private bool _busy;
    public bool IsBusy
    {
        get => _busy;
        private set => this.RaiseAndSetIfChanged(ref _busy, value);
    }

    /// <summary>Replace the keys with <paramref name="shape"/> from the first key to the
    /// destination (the last key; the live view when there's no move yet).</summary>
    public async Task ApplyShapeAsync(ZoomPathShape shape)
    {
        var start = _working.Keys[0].Clone();
        var dest = Destination(start);
        if (shape == ZoomPathShape.ZoomToMinibrot)
        {
            if (!CanMinibrot) { SetStatus("Zoom to minibrot searches the Mandelbrot set; this shot is " + Type + ".", true); return; }
            _shapeCts?.Cancel();
            var cts = _shapeCts = new CancellationTokenSource();
            IsBusy = true;
            SetStatus("Searching the destination's view for a minibrot…", false);
            (bool ok, View2DKey key, int period, string why) r;
            try
            {
                r = await Task.Run(() =>
                {
                    bool ok = ZoomPathEditing.TryMinibrotKey(dest, out var key, out int period, out string why, cts.Token);
                    return (ok, key, period, why);
                }, cts.Token);
            }
            catch (OperationCanceledException) { return; }
            finally { if (ReferenceEquals(_shapeCts, cts)) IsBusy = false; }
            if (!ReferenceEquals(_shapeCts, cts)) return;
            if (!r.ok) { SetStatus(r.why, true); return; }
            SetTrack(ZoomPathEditing.Straight(start, r.key, _duration));
            SetStatus($"Zoom to the period-{r.period} minibrot at {ZoomPathEditing.ZoomLabel(r.key.ZoomLog10)}.", false);
            return;
        }
        SetTrack(shape == ZoomPathShape.ZoomAndRotate
            ? ZoomPathEditing.ZoomAndRotate(start, dest, _duration)
            : ZoomPathEditing.Straight(start, dest, _duration));
        SetStatus($"{ZoomPathEditing.ShapeLabel(shape)} to {ZoomPathEditing.ZoomLabel(dest.ZoomLog10)}.", false);
    }

    // The destination: the last key when the path moves; else the live view; else 1000× in.
    private View2DKey Destination(View2DKey start)
    {
        var last = _working.Keys[^1];
        bool moves = last.ZoomLog10 != start.ZoomLog10 || last.CenterX != start.CenterX || last.CenterY != start.CenterY;
        if (moves) return last.Clone();
        return _ctx.LiveKey?.Clone() ?? DefaultDestination(start);
    }

    private View2DKey DefaultDestination(View2DKey start)
    {
        if (_ctx.LiveKey is { } live && (live.ZoomLog10 != start.ZoomLog10 || live.CenterX != start.CenterX || live.CenterY != start.CenterY))
            return live.Clone();
        var d = start.Clone();
        d.ZoomLog10 += 3;
        return d;
    }

    /// <summary>Make the live view (where a Discover tool took it) the destination: the
    /// last key, or a new one when the path has a single move.</summary>
    private void UseLiveView()
    {
        if (_ctx.LiveKey is not { } live) { SetStatus("Preview the shot and frame the destination (Discover tools work), then use it here.", true); return; }
        var last = _working.Keys[^1];
        last.CenterX = live.CenterX;
        last.CenterY = live.CenterY;
        last.ZoomLog10 = live.ZoomLog10;
        SetStatus($"The live view ({ZoomPathEditing.ZoomLabel(live.ZoomLog10)}) is the destination.", false);
        Rebuild();
        FitOverview();
    }

    private void ImportMorphPath()
    {
        if (_ctx.MorphPath is not { Count: >= 2 } steps) { SetStatus("No Julia morph path: the shot's region has none saved, and none was made this session (Discover ▸ Julia morph).", true); return; }
        _closedLoop = false;
        this.RaisePropertyChanged(nameof(ClosedLoop));
        SetTrack(ZoomPathEditing.FromMorphPath(steps, _duration));
        SetStatus($"Imported the Julia morph path: {steps.Count - 1} layer{(steps.Count == 2 ? "" : "s")}.", false);
    }

    private void SetTrack(View2DTrack t)
    {
        _working = t;
        _working.Interpolation = _interpolation;
        Timing = CameraPathTiming.ConstantSpeed;
        SelectedKey = -1;
        Rebuild();
        FitOverview();
    }

    // ── Rebuild / output ────────────────────────────────────────────────────

    private void Rebuild()
    {
        _working.Interpolation = _interpolation;
        if (_timing != CameraPathTiming.PerKey)
        {
            if (_closedLoop && _working.Keys.Count >= 2)
            {
                // Time the return to the first key by its cost like the others.
                var loop = _working.Clone();
                var back = loop.Keys[0].Clone();
                loop.Keys.Add(back);
                ZoomPathEditing.Retime(loop, _timing, _duration);
                for (int i = 0; i < _working.Keys.Count; i++)
                {
                    _working.Keys[i].Time = loop.Keys[i].Time;
                    _working.Keys[i].Ease = loop.Keys[i].Ease;
                }
                _closeGap = _duration - _working.Keys[^1].Time;
            }
            else ZoomPathEditing.Retime(_working, _timing, _duration);
        }
        _effective = _working.Clone();
        if (_closedLoop) ZoomPathEditing.Close(_effective, _closeGap > 0 ? _closeGap : null);

        bool ok = RebuildSamples();
        // An action's own message (set just before) outlives this rebuild once.
        if (ok && !_heldStatus) ShowStatus(StatusLine(), false);
        if (ok) _heldStatus = false;

        double dur = _effective.Duration;
        if (_playhead > dur) _playhead = dur;
        this.RaisePropertyChanged(nameof(KeysText));
        this.RaisePropertyChanged(nameof(KeyCount));
        this.RaisePropertyChanged(nameof(TimingHint));
        this.RaisePropertyChanged(nameof(PlayheadText));
        RaiseKeyFields();
        PathChanged?.Invoke(this, EventArgs.Empty);
        PlayheadChanged?.Invoke(this, EventArgs.Empty);
    }

    // The played path as plane / depth samples (offsets from the overview centre).
    private bool RebuildSamples()
    {
        _samples = new List<ZoomPathViewSample>(SampleCount + 1);
        double dur = _effective.Duration;
        try
        {
            for (int i = 0; i <= SampleCount; i++)
            {
                double t = dur * i / SampleCount;
                var p = _effective.Evaluate(t);
                var (x, y) = ZoomPathEditing.Offset(p.Centre, _overviewCentre, _overviewL);
                _samples.Add(new ZoomPathViewSample(t, x, y, p.ZoomLog10, p.RotationDeg));
            }
            return true;
        }
        catch (FormatException ex) { SetStatus(ex.Message, true); return false; }
    }

    private string StatusLine()
    {
        double lo = _effective.Keys.Min(k => k.ZoomLog10), hi = _effective.Keys.Max(k => k.ZoomLog10);
        double rate = _effective.Duration > 0 ? (hi - lo) / _effective.Duration : 0;
        return $"{_effective.Keys.Count} keys · zoom {ZoomPathEditing.ZoomLabel(lo)} to {ZoomPathEditing.ZoomLabel(hi)} · "
               + $"{rate:0.##} decades/s on average.";
    }

    private void RaiseKeyFields()
    {
        this.RaisePropertyChanged(nameof(HasSelectedKey));
        this.RaisePropertyChanged(nameof(SelectedKeyTitle));
        this.RaisePropertyChanged(nameof(KeyTime));
        this.RaisePropertyChanged(nameof(KeyEase));
        this.RaisePropertyChanged(nameof(KeyZoomText));
        this.RaisePropertyChanged(nameof(KeyRotationDeg));
        this.RaisePropertyChanged(nameof(KeyCenterX));
        this.RaisePropertyChanged(nameof(KeyCenterY));
    }

    private string _status = "";
    private bool _statusWarn;
    private bool _heldStatus;
    public string Status
    {
        get => _status;
        private set => this.RaiseAndSetIfChanged(ref _status, value);
    }

    /// <summary>The status is a warning (drawn in #FFCC00).</summary>
    public bool StatusWarn
    {
        get => _statusWarn;
        private set => this.RaiseAndSetIfChanged(ref _statusWarn, value);
    }

    private void SetStatus(string text, bool warn)
    {
        _heldStatus = true;
        ShowStatus(text, warn);
    }

    private void ShowStatus(string text, bool warn)
    {
        Status = text;
        StatusWarn = warn;
    }

    public bool CanApply => _effective.Keys.Count >= 2;

    /// <summary>The track Apply returned (null after Cancel).</summary>
    public View2DTrack? Result { get; private set; }

    private void Apply()
    {
        try { _effective.Evaluate(0); }
        catch (FormatException ex) { SetStatus(ex.Message, true); return; }
        Result = _effective.Clone();
        Result.Interpolation = _interpolation;
        CloseRequested?.Invoke(this, true);
    }

    public ReactiveCommand<Unit, Unit> ApplyCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteKeyCommand { get; }
    public ReactiveCommand<Unit, Unit> AddKeyAtPlayheadCommand { get; }
    public ReactiveCommand<Unit, Unit> UseLiveViewCommand { get; }
    public ReactiveCommand<Unit, Unit> ImportMorphPathCommand { get; }
    public ReactiveCommand<Unit, Unit> FitOverviewCommand { get; }
    public ReactiveCommand<ZoomPathShape, Unit> ShapeCommand { get; }

    public event EventHandler? PathChanged;
    public event EventHandler? PlayheadChanged;
    public event EventHandler? OverviewChanged;
    public event EventHandler<bool>? CloseRequested;
}

/// <summary>A Zoom path shape button (#2193).</summary>
public sealed record ZoomPathShapeItem(ZoomPathShape Shape, string Label);
