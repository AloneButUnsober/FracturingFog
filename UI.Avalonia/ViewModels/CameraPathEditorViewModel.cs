// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/CameraPathEditorViewModel.cs
//
// #2079 — the camera path editor (design board 23), replacing the #1056 draw
// dialog. State for: the move mode (Orbit / Dive / Fly-through; the fourth mode,
// Zoom path, is ZoomPathEditorViewModel for a 2D shot's track, #2193), the keys (editable in the top view, the side
// view and the timing strip; drawn strokes are fitted with CameraPathFit), shape
// presets, timing (constant speed / ease in-out / per key), the closed loop, the
// look-at target (origin or picked on the camera view), the object's silhouette
// and the path check from the live distance estimate, and the camera view at the
// playhead. No Avalonia types (unit-tested directly); the maths is in
// Abstractions/Render/CameraPathEditing.cs.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive;
using System.Threading;

using FracturingFog.Models;
using FracturingFog.Render;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>What the editor needs from the shot and the live view (#2079).</summary>
public sealed record CameraPathEditorContext
{
    /// <summary>The shot's fractal type (a 3D orbit type, or a 2D type under Relief 3D).</summary>
    public FractalType Type { get; init; } = FractalType.Mandelbulb;

    /// <summary>The shot drives a Relief 3D oblique camera (Orbit only; #2187 adds the rest).</summary>
    public bool Relief { get; init; }

    /// <summary>The shot's length, seconds.</summary>
    public double DurationSeconds { get; init; } = 5;

    /// <summary>The shot's keys (null or under two keys: start from a circle).</summary>
    public CameraTrack? Track { get; init; }

    /// <summary>The live view's parameters when it shows this shot's type (camera view, field of view).</summary>
    public FractalParameters? LiveParameters { get; init; }

    /// <summary>The live view's zoom (orbit keys are dollied by it, as the renderer does).</summary>
    public double LiveZoom { get; init; } = 1.0;

    /// <summary>The live view's distance estimate for this type (silhouette, path check, pick).</summary>
    public Func<double, double, double, double>? Estimator { get; init; }

    /// <summary>Renders parameters off-screen as ARGB pixels (the camera view).</summary>
    public Func<FractalParameters, int, int, uint[]?>? RenderPreview { get; init; }
}

/// <summary>One key as the views draw it (#2079).</summary>
public readonly record struct CameraPathViewKey(int Index, double Time, double PlanA, double PlanB, double PathFraction, double Side);

/// <summary>One sample of the played path as the views draw it (#2079).</summary>
public readonly record struct CameraPathViewSample(double Time, double PlanA, double PlanB, double PathFraction, double Side, bool Inside);

public sealed class CameraPathEditorViewModel : ReactiveObject
{
    private readonly CameraPathEditorContext _ctx;
    private readonly CameraUpAxis _up;
    private readonly double _nativeFov;
    private CameraTrack _working;              // open keys (the closing key is added on output)
    private CameraTrack _effective = new();    // as played: closed + retimed
    private List<CameraPathViewSample> _samples = new();
    private CameraPathProbeResult? _probe;

    public CameraPathEditorViewModel(CameraPathEditorContext context)
    {
        _ctx = context ?? throw new ArgumentNullException(nameof(context));
        IsRelief = context.Relief;
        _up = IsRelief ? CameraUpAxis.Y : CameraParamBinding.UpAxisOf(context.Type);
        _nativeFov = CameraParamBinding.NativeFovDegrees(context.Type, context.LiveParameters);
        _duration = context.DurationSeconds > 0 ? context.DurationSeconds : 5.0;
        ObjectRadius = EstimateObjectRadius();

        if (context.Track is { Keys.Count: >= 2 } given)
        {
            _working = Clone(given);
            _mode = given.Mode;   // #2187 — a Relief 3D track keeps its Dive / Fly-through too
            _look = given.Look;
            _interpolation = given.Interpolation;
            _timing = CameraPathTiming.PerKey;   // keep the author's own timing
            if (CameraPathEditing.IsClosed(_working))
            {
                _closedLoop = true;
                _closeGap = _working.Keys[^1].Time - _working.Keys[^2].Time;
                _working.Keys.RemoveAt(_working.Keys.Count - 1);
            }
        }
        else
        {
            _working = CameraPathEditing.Shape(CameraPathShape.Circle, _duration, DefaultDistance(), (0, 0, 0), _up, IsRelief);
            if (context.Track is { Keys.Count: 1 } one && !IsRelief)
                CameraPathEditing.SetTarget(_working, (one.Keys[0].State.TargetX, one.Keys[0].State.TargetY, one.Keys[0].State.TargetZ), _up);
            _closedLoop = true;
            _working.Keys.RemoveAt(_working.Keys.Count - 1);
        }
        _working.Mode = _mode;

        ApplyCommand = ReactiveCommand.Create(Apply);
        CancelCommand = ReactiveCommand.Create(() => CloseRequested?.Invoke(this, false));
        DeleteKeyCommand = ReactiveCommand.Create(DeleteSelectedKey);
        ResetTargetCommand = ReactiveCommand.Create(() => SetTarget((0, 0, 0)));
        ShapeCommand = ReactiveCommand.Create<CameraPathShape>(ApplyShape);
        Rebuild();
    }

    // ── Context ─────────────────────────────────────────────────────────────

    public bool IsRelief { get; }
    public FractalType Type => _ctx.Type;
    public CameraUpAxis UpAxis => _up;
    public string Title => $"Camera path — {(IsRelief ? "Relief 3D" : Type.ToString())}";

    /// <summary>The live view shows this shot's type: silhouette, path check and pick work.</summary>
    public bool HasEstimator => _ctx.Estimator != null && !IsRelief;

    public bool HasCameraView => _ctx.RenderPreview != null && _ctx.LiveParameters != null;

    public string CameraViewHint => HasCameraView
        ? "Click the picture to look at that point (Pick)."
        : "Preview the shot (or play the scene) so the live view shows this fractal; the camera view renders from it.";

    /// <summary>The object's rough radius in key units (the closest an Orbit may draw).</summary>
    public double ObjectRadius { get; }

    // ── Mode ────────────────────────────────────────────────────────────────

    private CameraMoveMode _mode = CameraMoveMode.Orbit;
    public CameraMoveMode Mode
    {
        get => _mode;
        set
        {
            // #2187 — Relief 3D dives; its fly-through is set in the Scene Editor (the
            // fly shapes build positions round a 3-D target the relief camera lacks).
            if (IsRelief && value == CameraMoveMode.FlyThrough) value = _mode;
            if (_mode == value) return;
            this.RaiseAndSetIfChanged(ref _mode, value);
            _working.Mode = value;
            this.RaisePropertyChanged(nameof(ModeOrbit));
            this.RaisePropertyChanged(nameof(ModeDive));
            this.RaisePropertyChanged(nameof(ModeFly));
            this.RaisePropertyChanged(nameof(Shapes));
            this.RaisePropertyChanged(nameof(ModeTitle));
            this.RaisePropertyChanged(nameof(ModeHelp));
            this.RaisePropertyChanged(nameof(SideTitle));
            this.RaisePropertyChanged(nameof(IsFlyThrough));
            Rebuild();
        }
    }

    public bool ModeOrbit { get => _mode == CameraMoveMode.Orbit; set { if (value) Mode = CameraMoveMode.Orbit; } }
    public bool ModeDive { get => _mode == CameraMoveMode.Dive; set { if (value) Mode = CameraMoveMode.Dive; } }
    public bool ModeFly { get => _mode == CameraMoveMode.FlyThrough; set { if (value) Mode = CameraMoveMode.FlyThrough; } }
    /// <summary>#2187 — every camera dives, Relief 3D included.</summary>
    public bool CanDive => true;
    /// <summary>Fly-through is picked here for the 3D types; a Relief 3D shot sets
    /// it in the Scene Editor (kept when the editor opens it).</summary>
    public bool CanFly => !IsRelief;
    public bool IsFlyThrough => _mode == CameraMoveMode.FlyThrough;

    public string ModeTitle => _mode switch
    {
        CameraMoveMode.Dive => "Dive",
        CameraMoveMode.FlyThrough => "Fly-through",
        _ => "Orbit",
    };

    public string ModeHelp => _mode switch
    {
        CameraMoveMode.Dive => IsRelief
            ? "The camera closes in on the terrain at a constant zoom rate: azimuth and zoom in the top view, the distance (1 / zoom, log scale) in the side view."
            : "The camera closes in on the target at a constant zoom rate. Pick a detail on the camera view, then shape the distance (log scale) in the side view.",
        CameraMoveMode.FlyThrough => "The keys are places in space; the camera flies through them and looks at the target, along the path, or each key's own way.",
        _ => IsRelief
            ? "The camera circles the terrain: azimuth and zoom in the top view (further out = zoomed out), elevation in the side view."
            : "The camera circles a target. The target is the origin by default, or a point you pick on the camera view, so you can orbit a detail instead of the whole shape.",
    };

    public string SideTitle => _mode switch
    {
        CameraMoveMode.Dive => "Side view — distance (log scale) along the path",
        CameraMoveMode.FlyThrough when !IsRelief => "Side view — height along the path",
        _ => "Side view — elevation above the horizon along the path",
    };

    private CameraLookMode _look = CameraLookMode.AtTarget;
    public CameraLookMode Look
    {
        get => _look;
        set { this.RaiseAndSetIfChanged(ref _look, value); Rebuild(); }
    }
    public IReadOnlyList<CameraLookMode> LookKinds { get; } = Enum.GetValues<CameraLookMode>();

    private CameraInterpolation _interpolation = CameraInterpolation.CatmullRom;
    public CameraInterpolation Interpolation
    {
        get => _interpolation;
        set { this.RaiseAndSetIfChanged(ref _interpolation, value); Rebuild(); }
    }
    public IReadOnlyList<CameraInterpolation> InterpolationKinds { get; } = Enum.GetValues<CameraInterpolation>();

    // ── Shapes ──────────────────────────────────────────────────────────────

    public IReadOnlyList<CameraPathShapeItem> Shapes
        => CameraPathEditing.ShapesFor(_mode).Select(s => new CameraPathShapeItem(s, CameraPathEditing.ShapeLabel(s))).ToList();

    public ReactiveCommand<CameraPathShape, Unit> ShapeCommand { get; }

    /// <summary>Replace the keys with <paramref name="shape"/> around the current target.</summary>
    public void ApplyShape(CameraPathShape shape)
    {
        var target = Target;
        double d = MeanDistance();
        // A dive ends just outside the object when it aims at the origin (the
        // object's centre), or close in on a picked surface detail (the shape's
        // default, 2% of the start distance). Relief 3D stops at its closest zoom.
        // #2187 — a relief dive takes the shape's own end (2% of the start, zoom ×50).
        double near = HasPickedTarget || IsRelief ? 0 : ObjectRadius * 1.1;
        if (d <= near) d = near * 3;
        var t = CameraPathEditing.Shape(shape, _duration, d, IsRelief ? (0, 0, 0) : target, _up, IsRelief,
            closeDistance: near, interpolation: _interpolation);
        bool loop = shape is CameraPathShape.Circle or CameraPathShape.SpiralUp or CameraPathShape.Figure8;
        if (loop && shape != CameraPathShape.SpiralUp) t.Keys.RemoveAt(t.Keys.Count - 1);
        _working = t;
        var mode = t.Mode;   // Relief 3D: its dive shapes dive, its fly shapes fall back to an orbit
        _mode = mode;
        _working.Mode = mode;
        if (mode == CameraMoveMode.FlyThrough) _look = t.Look;
        _closedLoop = loop && shape != CameraPathShape.SpiralUp;
        _timing = CameraPathTiming.ConstantSpeed;
        _closeGap = null;
        SelectedIndex = -1;
        RaiseAll();
        Rebuild();
    }

    // ── Timing ──────────────────────────────────────────────────────────────

    private double _duration;
    public double DurationSeconds
    {
        get => _duration;
        set
        {
            double v = Math.Clamp(double.IsFinite(value) ? value : 5, 0.1, 3600);
            if (Math.Abs(v - _duration) < 1e-12) return;
            // Per key: keep the spacing, stretched to the new length.
            if (_timing == CameraPathTiming.PerKey) ScaleTimes(v / _duration);
            this.RaiseAndSetIfChanged(ref _duration, v);
            Rebuild();
        }
    }

    private CameraPathTiming _timing = CameraPathTiming.ConstantSpeed;
    public CameraPathTiming Timing
    {
        get => _timing;
        set
        {
            if (_timing == value) return;
            if (value == CameraPathTiming.PerKey) AdoptEffectiveTiming();
            this.RaiseAndSetIfChanged(ref _timing, value);
            this.RaisePropertyChanged(nameof(TimingConstant));
            this.RaisePropertyChanged(nameof(TimingEase));
            this.RaisePropertyChanged(nameof(TimingPerKey));
            this.RaisePropertyChanged(nameof(TimingHint));
            Rebuild();
        }
    }

    public bool TimingConstant { get => _timing == CameraPathTiming.ConstantSpeed; set { if (value) Timing = CameraPathTiming.ConstantSpeed; } }
    public bool TimingEase { get => _timing == CameraPathTiming.EaseInOut; set { if (value) Timing = CameraPathTiming.EaseInOut; } }
    public bool TimingPerKey { get => _timing == CameraPathTiming.PerKey; set { if (value) Timing = CameraPathTiming.PerKey; } }

    public string TimingHint => _timing switch
    {
        CameraPathTiming.EaseInOut => "Constant speed, easing out of the first key and into the last.",
        CameraPathTiming.PerKey => "Each key keeps its own time and ease: drag the diamonds.",
        _ => _mode == CameraMoveMode.Dive
            ? "Constant zoom rate along the path (keys timed by how far they zoom)."
            : "Constant speed along the path (keys timed by arc length).",
    };

    private bool _closedLoop;
    /// <summary>The path ends back on its first key.</summary>
    public bool ClosedLoop
    {
        get => _closedLoop;
        set { this.RaiseAndSetIfChanged(ref _closedLoop, value); Rebuild(); }
    }

    private void ScaleTimes(double factor)
    {
        if (!(factor > 0)) return;
        foreach (var k in _working.Keys) k.Time *= factor;
    }

    // Constant speed / ease → per key: start from the times and eases as played.
    // Constant speed / ease → per key: start from the times and eases as played
    // (the closing key keeps its own gap after the last open key).
    private void AdoptEffectiveTiming()
    {
        for (int i = 0; i < _working.Keys.Count && i < _effective.Keys.Count; i++)
        {
            _working.Keys[i].Time = _effective.Keys[i].Time;
            _working.Keys[i].Ease = _effective.Keys[i].Ease;
        }
        if (_closedLoop && _effective.Keys.Count > _working.Keys.Count && _working.Keys.Count > 0)
            _closeGap = _effective.Keys[^1].Time - _working.Keys[^1].Time;
    }

    // Per key: the closing key's time after the last open key (null = one average gap).
    private double? _closeGap;

    // ── Target ──────────────────────────────────────────────────────────────

    /// <summary>The look-at target (the first key's; Relief 3D: the origin).</summary>
    public (double X, double Y, double Z) Target
        => _working.Keys.Count == 0 || IsRelief ? (0, 0, 0)
            : (_working.Keys[0].State.TargetX, _working.Keys[0].State.TargetY, _working.Keys[0].State.TargetZ);

    public string TargetText
    {
        get
        {
            var t = Target;
            return t == (0, 0, 0)
                ? "Origin"
                : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{t.X:0.####}, {t.Y:0.####}, {t.Z:0.####}");
        }
    }

    public bool HasPickedTarget => Target != (0, 0, 0);

    public ReactiveCommand<Unit, Unit> ResetTargetCommand { get; }

    public void SetTarget((double X, double Y, double Z) target)
    {
        if (IsRelief) return;
        CameraPathEditing.SetTarget(_working, target, _up);
        this.RaisePropertyChanged(nameof(TargetText));
        this.RaisePropertyChanged(nameof(HasPickedTarget));
        Rebuild();
    }

    /// <summary>Pick the look-at target where the camera view at the playhead sees
    /// the surface under <paramref name="at"/> (0..1, y down). False on a miss.</summary>
    public bool PickTarget(OverlayPoint at, double aspect)
    {
        if (!HasEstimator || _effective.Keys.Count == 0) return false;
        var pose = PoseAt(_playhead);
        var hit = CameraPathEditing.Pick(pose, _up, _nativeFov, aspect, at, _ctx.Estimator!, MaxWorldDistance());
        if (hit is not { } p)
        {
            Status = "Nothing under that point: click on the object.";
            StatusWarn = true;
            return false;
        }
        SetTarget(p);
        return true;
    }

    /// <summary>The camera the renderer uses at <paramref name="time"/> (world units).</summary>
    public CameraPose PoseAt(double time)
    {
        var s = _effective.Evaluate(Math.Clamp(time, 0, Math.Max(0, _effective.Duration)), _up, _nativeFov);
        s = s with { Distance = CameraParamBinding.RendererDistance(_ctx.Type, _effective, s.Distance, _ctx.LiveZoom) };
        return CameraGeometry.ToPose(s, _up);
    }

    private double MaxWorldDistance()
    {
        double m = 0;
        foreach (var k in _working.Keys) m = Math.Max(m, k.State.Distance);
        return Math.Max(10, 4 * m);
    }

    // ── Keys ────────────────────────────────────────────────────────────────

    /// <summary>The open keys being edited.</summary>
    public IReadOnlyList<CameraKey> Keys => _working.Keys;

    /// <summary>The track as it will play (closed and retimed).</summary>
    public CameraTrack Effective => _effective;

    public string KeysText => $"{_working.Keys.Count + (_closedLoop ? 1 : 0)} (max {MaxKeys})";

    private int _maxKeys = 12;
    /// <summary>Most keys a drawn stroke becomes.</summary>
    public int MaxKeys
    {
        get => _maxKeys;
        set { this.RaiseAndSetIfChanged(ref _maxKeys, Math.Clamp(value, 2, 64)); this.RaisePropertyChanged(nameof(KeysText)); }
    }

    private int _selectedIndex = -1;
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int v = value >= 0 && value < _working.Keys.Count ? value : -1;
            this.RaiseAndSetIfChanged(ref _selectedIndex, v);
            RaiseKeyFields();
        }
    }

    public bool HasSelectedKey => _selectedIndex >= 0;
    private CameraKey? Sel => _selectedIndex >= 0 && _selectedIndex < _working.Keys.Count ? _working.Keys[_selectedIndex] : null;

    public string SelectedKeyTitle => Sel == null ? "" : $"Key {_selectedIndex + 1}";

    public double KeyTime
    {
        get => _selectedIndex >= 0 && _selectedIndex < _effective.Keys.Count ? _effective.Keys[_selectedIndex].Time : 0;
        set { if (Sel != null && Math.Abs(value - KeyTime) > 1e-9) SetKeyTime(_selectedIndex, value); }   // ignore binding echoes
    }

    public CameraEase KeyEase
    {
        get => _selectedIndex >= 0 && _selectedIndex < _effective.Keys.Count ? _effective.Keys[_selectedIndex].Ease : CameraEase.None;
        set
        {
            if (Sel is not { } k || value == KeyEase) return;
            Timing = CameraPathTiming.PerKey;
            k.Ease = value;
            Rebuild();
        }
    }
    public IReadOnlyList<CameraEase> EaseKinds { get; } = Enum.GetValues<CameraEase>();

    public double KeyDistance
    {
        get => Sel?.State.Distance ?? 0;
        set { if (Sel is { } k && value > 0 && double.IsFinite(value) && Math.Abs(value - k.State.Distance) > 1e-12 * value) { k.State = k.State with { Distance = value }; Rebuild(); } }
    }

    public double KeyAzimuthDeg
    {
        get => (Sel?.State.Theta ?? 0) * 180 / Math.PI;
        set { if (Sel is { } k && double.IsFinite(value) && Math.Abs(value - KeyAzimuthDeg) > 1e-9) { k.State = k.State with { Theta = value * Math.PI / 180 }; Rebuild(); } }
    }

    public double KeyElevationDeg
    {
        get => Sel is { } k ? CameraPathEditing.ElevationOf(k.State, IsRelief) * 180 / Math.PI : 0;
        set
        {
            if (Sel is not { } k || !double.IsFinite(value) || Math.Abs(value - KeyElevationDeg) < 1e-9) return;
            k.State = CameraPathEditing.MoveInSide(k.State, value, CameraMoveMode.Orbit, _up, IsRelief);
            Rebuild();
        }
    }

    private void RaiseKeyFields()
    {
        this.RaisePropertyChanged(nameof(HasSelectedKey));
        this.RaisePropertyChanged(nameof(SelectedKeyTitle));
        this.RaisePropertyChanged(nameof(KeyTime));
        this.RaisePropertyChanged(nameof(KeyEase));
        this.RaisePropertyChanged(nameof(KeyDistance));
        this.RaisePropertyChanged(nameof(KeyAzimuthDeg));
        this.RaisePropertyChanged(nameof(KeyElevationDeg));
    }

    public ReactiveCommand<Unit, Unit> DeleteKeyCommand { get; }

    public void DeleteSelectedKey()
    {
        if (Sel == null || _working.Keys.Count <= 2) return;
        _working.Keys.RemoveAt(_selectedIndex);
        SelectedIndex = -1;
        Rebuild();
    }

    /// <summary>Top view drag: key <paramref name="index"/> to plan point (a, b).</summary>
    public void MoveKeyInPlan(int index, double a, double b)
    {
        if (index < 0 || index >= _working.Keys.Count) return;
        var k = _working.Keys[index];
        k.State = CameraPathEditing.MoveInPlan(k.State, a, b, _mode, _up, IsRelief);
        Rebuild();
    }

    /// <summary>Side view drag: key <paramref name="index"/> to <paramref name="value"/>
    /// (elevation degrees / log10 distance / height, per mode).</summary>
    public void MoveKeyInSide(int index, double value)
    {
        if (index < 0 || index >= _working.Keys.Count) return;
        var k = _working.Keys[index];
        k.State = CameraPathEditing.MoveInSide(k.State, value, _mode, _up, IsRelief);
        Rebuild();
    }

    /// <summary>Timing strip drag (or the Time box): switches to per-key timing.</summary>
    public void SetKeyTime(int index, double time)
    {
        if (index < 0 || index >= _working.Keys.Count) return;
        Timing = CameraPathTiming.PerKey;
        var key = _working.Keys[index];
        double lo = index > 0 ? _working.Keys[index - 1].Time + 0.01 : 0;
        double hi = index < _working.Keys.Count - 1 ? _working.Keys[index + 1].Time - 0.01 : _duration;
        if (_closedLoop && index == _working.Keys.Count - 1) hi = _duration - 0.01;
        key.Time = Math.Clamp(time, Math.Min(lo, hi), Math.Max(lo, hi));
        if (index == 0) key.Time = Math.Max(0, key.Time);
        Rebuild();
    }

    /// <summary>Double-click on the path (any view): a key at <paramref name="time"/>
    /// on the played path. Returns its index.</summary>
    public int AddKeyAt(double time)
    {
        // Insert into the open keys at the matching played time.
        var copy = Clone(_effective);
        double t = Math.Clamp(time, 0, Math.Max(0, copy.Duration));
        var state = copy.Evaluate(t, _up, _nativeFov);
        var key = new CameraKey(t, state);
        if (_mode == CameraMoveMode.FlyThrough && _working.Keys.Count > 0)
        {
            var probe = Clone(_effective);
            key = CameraPathEditing.InsertOnPath(probe, t, _up, _nativeFov);
        }
        int at = 0;
        while (at < _working.Keys.Count && at < _effective.Keys.Count && _effective.Keys[at].Time <= t) at++;
        if (_timing != CameraPathTiming.PerKey) AdoptEffectiveTiming();
        _working.Keys.Insert(Math.Min(at, _working.Keys.Count), new CameraKey(t, key.State));
        _timing = CameraPathTiming.PerKey;
        this.RaisePropertyChanged(nameof(Timing));
        this.RaisePropertyChanged(nameof(TimingConstant));
        this.RaisePropertyChanged(nameof(TimingEase));
        this.RaisePropertyChanged(nameof(TimingPerKey));
        this.RaisePropertyChanged(nameof(TimingHint));
        Rebuild();
        SelectedIndex = Math.Min(at, _working.Keys.Count - 1);
        return SelectedIndex;
    }

    // ── Drawing ─────────────────────────────────────────────────────────────

    /// <summary>A stroke drawn in the top view (plan points): fitted into keys
    /// (CameraPathFit — simplification and arc-length timing), keeping the current
    /// target and mean elevation. False with <see cref="Status"/> set when the
    /// stroke can't be used.</summary>
    public bool ApplyTopStroke(IReadOnlyList<(double A, double B)> plan)
    {
        if (plan == null || plan.Count < 2) return false;
        var target = Target;
        var (ta, tb) = IsRelief ? (0.0, 0.0) : CameraPathEditing.Plan(target, _up);
        double elev = MeanElevation();
        double cosE = Math.Max(0.05, Math.Cos(elev));
        // The plan shows the horizontal position; the fit's radius is the distance.
        var pts = plan.Select(p => ((p.A - ta) / cosE, (p.B - tb) / cosE)).ToList();
        double phi = CameraPathEditing.PhiFromElevation(elev, IsRelief);
        var res = CameraPathFit.Fit(pts, new CameraPathFitOptions
        {
            DurationSeconds = _duration,
            StartElevation = phi,
            EndElevation = phi,
            MinDistance = ObjectRadius,
            MaxDistance = IsRelief ? 1.0 / CameraParamBinding.ReliefMinZoom : 1e6,
            MaxKeys = _maxKeys,
            Interpolation = _interpolation,
            Mode = _mode,
            Look = _look,
        });
        if (!res.Ok)
        {
            Status = res.Error!;
            StatusWarn = true;
            return false;
        }
        _working = res.Track!;
        if (!IsRelief && target != (0, 0, 0)) CameraPathEditing.SetTarget(_working, target, _up);
        _closedLoop = false;
        _timing = CameraPathTiming.ConstantSpeed;
        _closeGap = null;
        SelectedIndex = -1;
        RaiseAll();
        Rebuild();
        return true;
    }

    /// <summary>A stroke drawn in the side view: (path fraction 0..1, value) pairs.
    /// Every key takes the stroke's value at its place along the path.</summary>
    public bool ApplySideStroke(IReadOnlyList<(double Fraction, double Value)> stroke)
    {
        if (stroke == null || stroke.Count < 2) return false;
        var pts = stroke.Where(p => double.IsFinite(p.Fraction) && double.IsFinite(p.Value)).OrderBy(p => p.Fraction).ToList();
        if (pts.Count < 2) return false;
        var keys = ViewKeys();
        double f0 = pts[0].Fraction, f1 = pts[^1].Fraction;
        foreach (var vk in keys)
        {
            if (vk.Index < 0 || vk.Index >= _working.Keys.Count) continue;   // -1 = the closing key
            if (vk.PathFraction < f0 - 0.02 || vk.PathFraction > f1 + 0.02) continue;
            double v = Interp(pts, vk.PathFraction);
            var k = _working.Keys[vk.Index];
            k.State = CameraPathEditing.MoveInSide(k.State, v, _mode, _up, IsRelief);
        }
        Rebuild();
        return true;
    }

    private static double Interp(List<(double Fraction, double Value)> pts, double f)
    {
        if (f <= pts[0].Fraction) return pts[0].Value;
        for (int i = 1; i < pts.Count; i++)
            if (f <= pts[i].Fraction)
            {
                double span = pts[i].Fraction - pts[i - 1].Fraction;
                double u = span > 0 ? (f - pts[i - 1].Fraction) / span : 0;
                return pts[i - 1].Value + (pts[i].Value - pts[i - 1].Value) * u;
            }
        return pts[^1].Value;
    }

    // ── Views ───────────────────────────────────────────────────────────────

    /// <summary>Samples of the played path (plan, path fraction, side value, inside the object).</summary>
    public IReadOnlyList<CameraPathViewSample> Samples => _samples;

    /// <summary>The keys as played (the closing key last, index = its open key or -1).</summary>
    public IReadOnlyList<CameraPathViewKey> ViewKeys()
    {
        var list = new List<CameraPathViewKey>(_effective.Keys.Count);
        for (int i = 0; i < _effective.Keys.Count; i++)
        {
            var k = _effective.Keys[i];
            var p = CameraPathEditing.Position(k.State, _up, IsRelief);
            var (a, b) = CameraPathEditing.Plan(p, _up);
            list.Add(new CameraPathViewKey(i < _working.Keys.Count ? i : -1, k.Time, a, b, FractionAt(k.Time),
                CameraPathEditing.SideValue(k.State, _mode, _up, IsRelief)));
        }
        return list;
    }

    private double FractionAt(double time)
    {
        if (_samples.Count == 0) return 0;
        if (time <= _samples[0].Time) return _samples[0].PathFraction;
        for (int i = 1; i < _samples.Count; i++)
            if (_samples[i].Time >= time)
            {
                var a = _samples[i - 1];
                var b = _samples[i];
                double u = b.Time > a.Time ? (time - a.Time) / (b.Time - a.Time) : 0;
                return a.PathFraction + (b.PathFraction - a.PathFraction) * u;
            }
        return _samples[^1].PathFraction;
    }

    /// <summary>The time at path fraction <paramref name="fraction"/>.</summary>
    public double TimeAtFraction(double fraction)
    {
        if (_samples.Count == 0) return 0;
        if (fraction <= _samples[0].PathFraction) return _samples[0].Time;
        for (int i = 1; i < _samples.Count; i++)
            if (_samples[i].PathFraction >= fraction)
            {
                var a = _samples[i - 1];
                var b = _samples[i];
                double u = b.PathFraction > a.PathFraction ? (fraction - a.PathFraction) / (b.PathFraction - a.PathFraction) : 0;
                return a.Time + (b.Time - a.Time) * u;
            }
        return _samples[^1].Time;
    }

    /// <summary>Half-width of the top view (key units), around the target.</summary>
    public double ViewRadius
    {
        get
        {
            var (ta, tb) = IsRelief ? (0.0, 0.0) : CameraPathEditing.Plan(Target, _up);
            double r = ObjectRadius * 1.5;
            foreach (var s in _samples) r = Math.Max(r, Math.Max(Math.Abs(s.PlanA - ta), Math.Abs(s.PlanB - tb)));
            return r * 1.15;
        }
    }

    /// <summary>Range of the side view's values (with a margin).</summary>
    public (double Min, double Max) SideRange
    {
        get
        {
            if (_mode == CameraMoveMode.Orbit || (IsRelief && _mode != CameraMoveMode.Dive))
                return IsRelief ? (0, 90) : (-90, 90);
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            foreach (var s in _samples) { lo = Math.Min(lo, s.Side); hi = Math.Max(hi, s.Side); }
            if (!double.IsFinite(lo)) (lo, hi) = (-1, 1);
            double pad = Math.Max(0.25, (hi - lo) * 0.2);
            return (lo - pad, hi + pad);
        }
    }

    /// <summary>Speed along the path for the timing strip.</summary>
    public IReadOnlyList<(double Time, double Speed)> SpeedProfile { get; private set; } = Array.Empty<(double, double)>();

    /// <summary>The path check (null when there is no estimator).</summary>
    public CameraPathProbeResult? Probe => _probe;

    /// <summary>Map a key-unit position to the world the estimator lives in (an
    /// Orbit is dollied by the live zoom about its target, as the renderer does).</summary>
    private double KeyToWorld => _mode == CameraMoveMode.Orbit && !IsRelief
        ? 1.0 / CameraParamBinding.ViewZoomDivisor(_ctx.Type, _ctx.LiveZoom) : 1.0;

    /// <summary>The object's top-view silhouette over the current view square, or
    /// null without an estimator (or when cancelled). Row 0 is +B.</summary>
    public (bool[] Mask, int Size, double CentreA, double CentreB, double HalfWidth)? Silhouette(int size, CancellationToken ct)
    {
        if (!HasEstimator) return null;
        var est = _ctx.Estimator!;
        var target = Target;
        double k = KeyToWorld;
        // Key space → world: target + (p − target)·k; the estimate scales back by 1/k.
        double De(double x, double y, double z)
            => est(target.X + (x - target.X) * k, target.Y + (y - target.Y) * k, target.Z + (z - target.Z) * k) / k;
        var (ca, cb) = CameraPathEditing.Plan(target, _up);
        double half = ViewRadius;
        var mask = CameraPathEditing.TopSilhouette(De, _up, ca, cb, half, half, size, ct);
        return mask == null ? null : (mask, size, ca, cb, half);
    }

    // ── Playhead + camera view ──────────────────────────────────────────────

    private double _playhead;
    public double Playhead
    {
        get => _playhead;
        set
        {
            double v = Math.Clamp(double.IsFinite(value) ? value : 0, 0, Math.Max(0, _effective.Duration));
            this.RaiseAndSetIfChanged(ref _playhead, v);
            PlayheadChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The playhead moved (the camera view re-renders).</summary>
    public event EventHandler? PlayheadChanged;

    /// <summary>The live parameters with the path played at <paramref name="time"/>.</summary>
    public FractalParameters? ParametersAt(double time)
    {
        if (_ctx.LiveParameters is not { } live || _effective.Keys.Count == 0) return null;
        var p = live.Clone();
        CameraParamBinding.ApplyTrack(p, _ctx.Type, _effective, Math.Clamp(time, 0, _effective.Duration), _ctx.LiveZoom);
        return p;
    }

    /// <summary>Render the camera view at the playhead (call off the UI thread).</summary>
    public uint[]? RenderCameraView(FractalParameters p, int width, int height)
        => _ctx.RenderPreview?.Invoke(p, width, height);

    // ── Status, apply ───────────────────────────────────────────────────────

    private string _status = "";
    public string Status
    {
        get => _status;
        private set => this.RaiseAndSetIfChanged(ref _status, value);
    }

    private bool _statusWarn;
    /// <summary>The status is a warning (shown in #FFCC00).</summary>
    public bool StatusWarn
    {
        get => _statusWarn;
        private set => this.RaiseAndSetIfChanged(ref _statusWarn, value);
    }

    public bool CanApply => _effective.Keys.Count >= 2 && _effective.Duration > 0;

    public ReactiveCommand<Unit, Unit> ApplyCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }

    /// <summary>Raised to close: true = applied (see <see cref="Result"/>).</summary>
    public event EventHandler<bool>? CloseRequested;

    /// <summary>Keys, views or status changed: redraw.</summary>
    public event EventHandler? PathChanged;

    /// <summary>The accepted track after Apply.</summary>
    public CameraTrack? Result { get; private set; }

    private void Apply()
    {
        if (!CanApply) return;
        Result = Clone(_effective);
        CloseRequested?.Invoke(this, true);
    }

    // ── Rebuild ─────────────────────────────────────────────────────────────

    private void Rebuild()
    {
        _working.Mode = _mode;
        _working.Look = _mode == CameraMoveMode.FlyThrough ? _look : CameraLookMode.AtTarget;
        _working.Interpolation = _interpolation;
        CameraPathEditing.SortKeys(_working);

        var e = Clone(_working);
        if (_closedLoop) CameraPathEditing.Close(e, _timing == CameraPathTiming.PerKey ? _closeGap : null);
        CameraPathEditing.Retime(e, _timing, _duration, _up, _nativeFov, IsRelief);
        if (_timing == CameraPathTiming.PerKey && e.Keys.Count > 0 && e.Keys[0].Time > 0)
            foreach (var k in e.Keys) k.Time -= e.Keys[0].Time;   // PerKey retime already starts at 0
        _effective = e;

        _probe = HasEstimator && e.Keys.Count >= 2 ? CameraPathProbe.Check(e, _ctx.Type, _ctx.Estimator, _ctx.LiveParameters, _ctx.LiveZoom) : null;
        BuildSamples();
        SpeedProfile = e.Keys.Count >= 2 ? CameraPathEditing.SpeedProfile(e, _up, _nativeFov, IsRelief) : Array.Empty<(double, double)>();

        if (!CanApply) { Status = "The path needs at least two keys."; StatusWarn = true; }
        else if (_probe is { Checked: true, Inside.Count: > 0 } pr) { Status = pr.Describe(); StatusWarn = _mode == CameraMoveMode.Orbit; }
        else
        {
            string check = _probe is { Checked: true } ? " Clear of the object." : HasEstimator || IsRelief ? "" : " (Not checked: the live view isn't showing this fractal.)";
            Status = $"{e.Keys.Count} keys over {_duration:0.##} s.{check}";
            StatusWarn = false;
        }
        if (_playhead > e.Duration) _playhead = e.Duration;

        this.RaisePropertyChanged(nameof(KeysText));
        this.RaisePropertyChanged(nameof(CanApply));
        this.RaisePropertyChanged(nameof(TargetText));
        this.RaisePropertyChanged(nameof(HasPickedTarget));
        RaiseKeyFields();
        PathChanged?.Invoke(this, EventArgs.Empty);
        PlayheadChanged?.Invoke(this, EventArgs.Empty);
    }

    private void BuildSamples()
    {
        var e = _effective;
        var list = new List<CameraPathViewSample>();
        if (e.Keys.Count == 0) { _samples = list; return; }
        int n = 240;
        double t0 = e.Keys[0].Time, t1 = e.Keys[^1].Time;
        var inside = _probe?.Inside ?? Array.Empty<(double, double)>();
        var states = new CameraState[n + 1];
        var lens = new double[n + 1];
        for (int i = 0; i <= n; i++)
        {
            double t = t1 > t0 ? t0 + (t1 - t0) * i / n : t0;
            // #2187 — a relief track plays through the relief camera's own blend.
            states[i] = IsRelief ? CameraParamBinding.EvaluateRelief(e, t, ReliefFov) : e.Evaluate(t, _up, _nativeFov);
            if (i > 0)
            {
                var p = CameraPathEditing.Position(states[i - 1], _up, IsRelief);
                var q = CameraPathEditing.Position(states[i], _up, IsRelief);
                double step = Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y) + (q.Z - p.Z) * (q.Z - p.Z));
                if (_mode == CameraMoveMode.Dive) step /= Math.Max(1e-300, 0.5 * (states[i - 1].Distance + states[i].Distance));
                lens[i] = lens[i - 1] + step;
            }
        }
        double total = lens[n];
        for (int i = 0; i <= n; i++)
        {
            double t = t1 > t0 ? t0 + (t1 - t0) * i / n : t0;
            var pos = CameraPathEditing.Position(states[i], _up, IsRelief);
            var (a, b) = CameraPathEditing.Plan(pos, _up);
            bool hit = false;
            foreach (var (s, en) in inside) if (t >= s - 1e-9 && t <= en + 1e-9) { hit = true; break; }
            list.Add(new CameraPathViewSample(t, a, b, total > 0 ? lens[i] / total : (double)i / n,
                CameraPathEditing.SideValue(states[i], _mode, _up, IsRelief), hit));
        }
        _samples = list;
    }

    private void RaiseAll()
    {
        foreach (var name in new[]
                 {
                     nameof(Mode), nameof(ModeOrbit), nameof(ModeDive), nameof(ModeFly), nameof(IsFlyThrough), nameof(Shapes),
                     nameof(ModeTitle), nameof(ModeHelp), nameof(SideTitle), nameof(Look), nameof(Timing), nameof(TimingConstant),
                     nameof(TimingEase), nameof(TimingPerKey), nameof(TimingHint), nameof(ClosedLoop), nameof(TargetText),
                     nameof(HasPickedTarget),
                 })
            this.RaisePropertyChanged(name);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private double MeanDistance()
    {
        if (_working.Keys.Count == 0) return DefaultDistance();
        double sum = 0;
        foreach (var k in _working.Keys) sum += k.State.Distance;
        return sum / _working.Keys.Count;
    }

    private double MeanElevation()
    {
        if (_working.Keys.Count == 0) return IsRelief ? 35 * Math.PI / 180 : 20 * Math.PI / 180;
        double sum = 0;
        foreach (var k in _working.Keys) sum += CameraPathEditing.ElevationOf(k.State, IsRelief);
        return sum / _working.Keys.Count;
    }

    private double DefaultDistance()
    {
        if (IsRelief) return 1.0;
        if (_ctx.LiveParameters is { } p && CameraParamBinding.Supports(_ctx.Type))
        {
            double d = CameraParamBinding.ReadPose(p, _ctx.Type).Distance;
            if (d > 0 && double.IsFinite(d)) return d;
        }
        return 3.0;
    }

    // Distance from the origin to the surface along +x (key units), or 1.2.
    private double ReliefFov => _ctx.LiveParameters is { Relief2DCameraFovDeg: > 0 } lp ? lp.Relief2DCameraFovDeg : CameraParamBinding.ReliefDefaultFovDeg;

    private double EstimateObjectRadius()
    {
        if (_ctx.Estimator is not { } est || _ctx.Relief) return _ctx.Relief ? 1.0 / CameraParamBinding.ReliefMaxZoom : 1.2;
        double far = 20;
        double t = 0;
        for (int i = 0; i < 512 && t < far; i++)
        {
            double de = est(far - t, 0, 0);
            if (double.IsNaN(de)) break;
            if (de < 1e-4) return Math.Max(0.05, far - t);
            t += de;
        }
        return 1.2;
    }

    /// <summary>A deep copy of <paramref name="track"/>.</summary>
    public static CameraTrack Clone(CameraTrack track)
    {
        var c = new CameraTrack { Interpolation = track.Interpolation, Mode = track.Mode, Look = track.Look };
        foreach (var k in track.Keys) c.Keys.Add(new CameraKey(k.Time, k.State) { Ease = k.Ease });
        return c;
    }
}

/// <summary>A shape preset button (#2079).</summary>
public sealed record CameraPathShapeItem(CameraPathShape Shape, string Label);
