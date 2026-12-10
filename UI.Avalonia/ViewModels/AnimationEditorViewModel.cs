// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/AnimationEditorViewModel.cs
//
// Animation Roadmap Phase 3c; redesigned in #2080 (UI redesign board 24).
// Editor VM for AnimationData assets: load-existing / new-blank / revert / save,
// plus a Live-Preview toggle that pumps the in-progress animation onto the
// app-scoped AnimationBusHost. Persistence routes through IColorThemeService so
// the VM has no dependency on the Engine project (where AnimationLibrary lives).
//
// #2080: only the animated parameters are listed (the rest are added from a
// searchable picker); the animation may target several fractal types (chips);
// the motion curves and the complex-c path are sampled with AnimationMotion, the
// same formulas the animators play; scrubbing holds the live view at a moment;
// a frame-cost meter compares the enabled tracks with the animated-param ceiling.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;
using System.Reactive;
using System.Threading.Tasks;

using FracturingFog;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels.Animation;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>One animated parameter in the editor (#2080: only animated ones are
/// listed). Toggling <see cref="Enabled"/> mutes the track without removing it;
/// the other fields populate the resulting <see cref="AnimationTrack"/>.</summary>
public sealed class AnimationTrackRowViewModel : ReactiveObject
{
    private readonly Action _onChanged;

    public AnimationTrackRowViewModel(AnimatableParamDescriptor descriptor, Action onChanged)
    {
        Descriptor = descriptor;
        _onChanged = onChanged;
        // Sensible procedural defaults from the descriptor.
        _min = descriptor.Min;
        _max = descriptor.Max;
        _mode = DefaultModeFor(descriptor);
    }

    /// <summary>The mode a new track of <paramref name="d"/> starts with.</summary>
    public static AnimationMode DefaultModeFor(AnimatableParamDescriptor d)
        => d.Kind == AnimatableParamKind.Complex ? AnimationMode.Lissajous : AnimationMode.Sine;

    /// <summary>Default speed of a new track (one cycle every 10 s).</summary>
    public const double DefaultFrequencyHz = 0.1;

    public AnimatableParamDescriptor Descriptor { get; }

    public string ParamName => Descriptor.ParamName;
    public string KindLabel => Descriptor.Kind switch
    {
        AnimatableParamKind.ScalarDouble => "Scalar",
        AnimatableParamKind.ScalarInt => "Integer",
        AnimatableParamKind.Enum => "Steps",
        _ => "Complex",
    };
    public string CostLabel => Descriptor.Cost.ToString().ToLowerInvariant();
    public string? Notes => Descriptor.Notes;
    public bool HasNotes => !string.IsNullOrWhiteSpace(Descriptor.Notes);
    public bool IsComplex => Descriptor.Kind == AnimatableParamKind.Complex;

    /// <summary>"Complex · Lissajous" — the list's second line.</summary>
    public string Summary => $"{KindLabel} · {Mode}";

    /// <summary>The parameter's allowed range (descriptor Min / Max; a complex
    /// parameter's bounds the radius |c|).</summary>
    public double RangeMin => Math.Min(Descriptor.Min, Descriptor.Max);
    public double RangeMax => Math.Max(Descriptor.Min, Descriptor.Max);

    public string RangeText => IsComplex
        ? $"(allowed radius {Fmt(RangeMin)} – {Fmt(RangeMax)})"
        : $"(allowed {Fmt(RangeMin)} – {Fmt(RangeMax)})";

    private static string Fmt(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The modes offered for this parameter (Lissajous and
    /// CardioidApproach only for complex ones; a scalar loaded with one keeps it).</summary>
    public IReadOnlyList<AnimationMode> AvailableModes => IsComplex
        ? Enum.GetValues<AnimationMode>()
        : Enum.GetValues<AnimationMode>().Where(m => !AnimationMotion.IsComplexOnly(m) || m == _mode).ToArray();

    private bool _enabled = true;
    public bool Enabled
    {
        get => _enabled;
        set { this.RaiseAndSetIfChanged(ref _enabled, value); _onChanged(); }
    }

    private AnimationMode _mode;
    public AnimationMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            this.RaiseAndSetIfChanged(ref _mode, value);
            this.RaisePropertyChanged(nameof(Summary));
            this.RaisePropertyChanged(nameof(MinLabel));
            this.RaisePropertyChanged(nameof(IsLissajous));
            this.RaisePropertyChanged(nameof(IsCardioid));
            _onChanged();
        }
    }

    public bool IsLissajous => IsComplex && _mode == AnimationMode.Lissajous;
    public bool IsCardioid => IsComplex && _mode == AnimationMode.CardioidApproach;

    /// <summary>What Min / Max mean for the mode.</summary>
    public string MinLabel => _mode switch
    {
        AnimationMode.Lissajous when IsComplex => "Radius min",
        AnimationMode.CardioidApproach => "θ from",
        AnimationMode.Hold => "Value",
        _ => "Min",
    };

    private double _min;
    public double Min
    {
        get => _min;
        set { if (_min == value) return; this.RaiseAndSetIfChanged(ref _min, value); _onChanged(); }
    }

    private double _max;
    public double Max
    {
        get => _max;
        set { if (_max == value) return; this.RaiseAndSetIfChanged(ref _max, value); _onChanged(); }
    }

    private double _frequencyHz = DefaultFrequencyHz;
    public double FrequencyHz
    {
        get => _frequencyHz;
        set
        {
            double v = double.IsFinite(value) ? Math.Max(0, value) : 0;
            if (_frequencyHz == v) return;
            this.RaiseAndSetIfChanged(ref _frequencyHz, v);
            this.RaisePropertyChanged(nameof(PeriodSeconds));
            _onChanged();
        }
    }

    /// <summary>"One cycle every … s": 1 / Hz (0 = not moving).</summary>
    public double PeriodSeconds
    {
        get => _frequencyHz > 0 ? 1.0 / _frequencyHz : 0;
        set
        {
            if (!double.IsFinite(value) || value < 0) return;
            if (Math.Abs(value - PeriodSeconds) < 1e-9) return;   // binding echo
            FrequencyHz = value > 0 ? 1.0 / value : 0;
        }
    }

    private double _phaseOffsetRadians;
    public double PhaseOffsetRadians
    {
        get => _phaseOffsetRadians;
        set
        {
            if (_phaseOffsetRadians == value) return;
            this.RaiseAndSetIfChanged(ref _phaseOffsetRadians, value);
            this.RaisePropertyChanged(nameof(PhaseDegrees));
            _onChanged();
        }
    }

    /// <summary>The phase offset in degrees.</summary>
    public double PhaseDegrees
    {
        get => _phaseOffsetRadians * 180 / Math.PI;
        set
        {
            if (!double.IsFinite(value) || Math.Abs(value - PhaseDegrees) < 1e-9) return;
            PhaseOffsetRadians = value * Math.PI / 180;
        }
    }

    private double _centerX, _centerY;
    /// <summary>Centre of a complex Lissajous circle (real part).</summary>
    public double CenterX
    {
        get => _centerX;
        set { if (_centerX == value) return; this.RaiseAndSetIfChanged(ref _centerX, value); _onChanged(); }
    }

    /// <summary>Centre of a complex Lissajous circle (imaginary part).</summary>
    public double CenterY
    {
        get => _centerY;
        set { if (_centerY == value) return; this.RaiseAndSetIfChanged(ref _centerY, value); _onChanged(); }
    }

    private string _color = "#4FA3FF";
    /// <summary>The track's curve colour (assigned by the editor).</summary>
    public string Color
    {
        get => _color;
        set => this.RaiseAndSetIfChanged(ref _color, value);
    }

    private string? _targetWarning;
    /// <summary>Set when a target type does not have this parameter (shown in #FFCC00).</summary>
    public string? TargetWarning
    {
        get => _targetWarning;
        set { this.RaiseAndSetIfChanged(ref _targetWarning, value); this.RaisePropertyChanged(nameof(HasTargetWarning)); }
    }
    public bool HasTargetWarning => !string.IsNullOrEmpty(_targetWarning);

    /// <summary>Build the persistable <see cref="AnimationTrack"/>. Muted tracks are
    /// still emitted (the AnimationTrack.Enabled flag travels with them).</summary>
    public AnimationTrack ToTrack() => new()
    {
        ParamName = ParamName,
        Mode = Mode,
        Min = Min,
        Max = Max,
        FrequencyHz = FrequencyHz,
        PhaseOffsetRadians = PhaseOffsetRadians,
        Enabled = Enabled,
        CenterX = CenterX,   // #2080 — the Lissajous centre was dropped on save before
        CenterY = CenterY,
    };

    /// <summary>Populate from an on-disk track that matches this row's
    /// <see cref="ParamName"/>. Silently no-ops when the names differ.</summary>
    public void Populate(AnimationTrack track)
    {
        if (!string.Equals(track.ParamName, ParamName, StringComparison.Ordinal)) return;
        _mode = track.Mode;
        _min = track.Min;
        _max = track.Max;
        _frequencyHz = track.FrequencyHz;
        _phaseOffsetRadians = track.PhaseOffsetRadians;
        _enabled = track.Enabled;
        _centerX = track.CenterX;
        _centerY = track.CenterY;
        foreach (var n in new[]
                 {
                     nameof(Mode), nameof(Min), nameof(Max), nameof(FrequencyHz), nameof(PeriodSeconds),
                     nameof(PhaseOffsetRadians), nameof(PhaseDegrees), nameof(Enabled), nameof(CenterX),
                     nameof(CenterY), nameof(Summary), nameof(MinLabel), nameof(IsLissajous), nameof(IsCardioid),
                     nameof(AvailableModes),
                 })
            this.RaisePropertyChanged(n);
    }

    /// <summary>True when <paramref name="track"/> is one of the placeholder rows the
    /// pre-#2080 editor saved for every parameter (off, and still at the row
    /// defaults): loading skips those instead of listing them as animated.</summary>
    public static bool IsUntouchedPlaceholder(AnimationTrack track, AnimatableParamDescriptor d)
        => !track.Enabled
           && track.Mode == DefaultModeFor(d)
           && track.Min == d.Min && track.Max == d.Max
           && track.FrequencyHz == DefaultFrequencyHz
           && track.PhaseOffsetRadians == 0
           && track.CenterX == 0 && track.CenterY == 0;
}

/// <summary>A parameter that can be added to the animation (#2080 picker).</summary>
public sealed record AnimatableParamChoice(AnimatableParamDescriptor Descriptor)
{
    public string ParamName => Descriptor.ParamName;
    public string Detail => $"{Descriptor.Kind switch { AnimatableParamKind.Complex => "Complex", AnimatableParamKind.ScalarInt => "Integer", AnimatableParamKind.Enum => "Steps", _ => "Scalar" }} · {Descriptor.Cost.ToString().ToLowerInvariant()}";
}

/// <summary>A shape button of the selected track (#2080).</summary>
public sealed class AnimationShapeItem : ReactiveObject
{
    public AnimationShapeItem(AnimationMode mode) => Mode = mode;

    public AnimationMode Mode { get; }
    public string Label => Mode.ToString();

    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => this.RaiseAndSetIfChanged(ref _isSelected, value); }

    private bool _isAvailable = true;
    /// <summary>False for the complex-only shapes on a scalar parameter.</summary>
    public bool IsAvailable { get => _isAvailable; set => this.RaiseAndSetIfChanged(ref _isAvailable, value); }
}

/// <summary>One point of a motion curve: seconds and the value's place between the
/// track's Min and Max (0..1; may leave it for a scalar loaded out of range).</summary>
public readonly record struct AnimationCurvePoint(double Time, double Y);

public sealed class AnimationEditorViewModel : ViewModelBase
{
    private readonly IColorThemeService _service;
    private readonly object _previewTarget;
    private bool _suppressChange;
    private string? _loadedSourceName;

    /// <summary>Curve colours, assigned in list order. Blue / orange / purple / cyan
    /// / pink / sand: told apart without red-green contrast; yellow is kept for the
    /// playhead and warnings.</summary>
    public static readonly string[] TrackColors = { "#4FA3FF", "#FF9F40", "#C792EA", "#7FDBFF", "#F78FB3", "#D7C49E" };

    public AnimationEditorViewModel(
        IColorThemeService service,
        object previewTarget,
        string? initialAnimationName = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _previewTarget = previewTarget ?? throw new ArgumentNullException(nameof(previewTarget));

        AnimationNames = new ObservableCollection<string>(_service.EnumerateAnimationNames());
        AvailableFractalTypes = new ObservableCollection<FractalType>(
            Enum.GetValues<FractalType>()
                .Where(ft => FractalAnimatableParamsMap.For(ft).Count > 0)
                .OrderBy(ft => ft.ToString(), StringComparer.OrdinalIgnoreCase));

        Tracks = new ObservableCollection<AnimationTrackRowViewModel>();
        TargetTypes = new ObservableCollection<FractalType>();
        AddableTypes = new ObservableCollection<FractalType>();
        AvailableParams = new ObservableCollection<AnimatableParamChoice>();
        ShapeItems = Enum.GetValues<AnimationMode>().Select(m => new AnimationShapeItem(m)).ToList();

        NewBlankCommand    = ReactiveCommand.Create(NewBlank);
        RevertCommand      = ReactiveCommand.Create(Revert);
        SaveCommand        = ReactiveCommand.CreateFromTask(SaveAsync);
        DeleteCommand      = ReactiveCommand.CreateFromTask(DeleteAsync);
        PreviewCommand     = ReactiveCommand.Create(PushPreview);
        StopPreviewCommand = ReactiveCommand.Create(StopPreview);
        ImportCommand      = ReactiveCommand.Create(() =>
            ImportRequested?.Invoke(this, EventArgs.Empty));
        CloseCommand       = ReactiveCommand.Create(() =>
        {
            StopPreview();
            CloseRequested?.Invoke(this, EventArgs.Empty);
        });
        AddParamCommand    = ReactiveCommand.Create<AnimatableParamChoice>(c => AddTrack(c.ParamName));
        RemoveTrackCommand = ReactiveCommand.Create<AnimationTrackRowViewModel>(RemoveTrack);
        RemoveTargetCommand = ReactiveCommand.Create<FractalType>(RemoveTargetType);
        SetModeCommand     = ReactiveCommand.Create<AnimationMode>(SetSelectedMode);

        if (!string.IsNullOrEmpty(initialAnimationName)
            && AnimationNames.Contains(initialAnimationName))
        {
            _suppressChange = true;
            SelectedAnimation = initialAnimationName;
            _suppressChange = false;
            LoadFromLibrary(initialAnimationName);
        }
        else
        {
            NewBlank();
        }
    }

    // ── Collections ───────────────────────────────────────────────────────

    public ObservableCollection<string> AnimationNames { get; }
    public ObservableCollection<FractalType> AvailableFractalTypes { get; }

    /// <summary>The animated parameters (#2080: only these are listed).</summary>
    public ObservableCollection<AnimationTrackRowViewModel> Tracks { get; }

    /// <summary>The fractal types the animation targets, primary first (chips).</summary>
    public ObservableCollection<FractalType> TargetTypes { get; }

    /// <summary>Types that can still be added as a target.</summary>
    public ObservableCollection<FractalType> AddableTypes { get; }

    /// <summary>Parameters that can be added, filtered by <see cref="ParamSearch"/>.</summary>
    public ObservableCollection<AnimatableParamChoice> AvailableParams { get; }

    // ── Load / save name selection ────────────────────────────────────────

    private string? _selectedAnimation;
    public string? SelectedAnimation
    {
        get => _selectedAnimation;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedAnimation, value);
            if (_suppressChange || string.IsNullOrEmpty(value)) return;
            LoadFromLibrary(value);
        }
    }

    // ── Top-line fields ───────────────────────────────────────────────────

    private string _name = "My Animation";
    public string Name
    {
        get => _name;
        set { this.RaiseAndSetIfChanged(ref _name, value); FieldChanged(); }
    }

    private string _description = string.Empty;
    public string Description
    {
        get => _description;
        set { this.RaiseAndSetIfChanged(ref _description, value); FieldChanged(); }
    }

    private string _category = "User";
    public string Category
    {
        get => _category;
        set { this.RaiseAndSetIfChanged(ref _category, value); FieldChanged(); }
    }

    private string _tags = string.Empty;
    /// <summary>Comma-separated tags. Empty = no tags. Trimmed entries only.</summary>
    public string Tags
    {
        get => _tags;
        set { this.RaiseAndSetIfChanged(ref _tags, value); FieldChanged(); }
    }

    private double? _duration;
    /// <summary>Optional total length in seconds. <c>null</c> = loops forever.</summary>
    public double? Duration
    {
        get => _duration;
        set
        {
            double? v = value is { } d && d > 0 && double.IsFinite(d) ? d : null;
            this.RaiseAndSetIfChanged(ref _duration, v);
            this.RaisePropertyChanged(nameof(ChartLength));
            this.RaisePropertyChanged(nameof(LengthHint));
            FieldChanged();
        }
    }

    /// <summary>The primary target type (the first chip). Setting it replaces the
    /// primary target; tracks the new type lacks are dropped, and a type with no
    /// tracks left starts with its first animatable parameter.</summary>
    public FractalType SelectedFractalType
    {
        get => TargetTypes.Count > 0 ? TargetTypes[0] : FractalType.Julia;
        set
        {
            if (TargetTypes.Count > 0 && TargetTypes[0] == value) return;
            if (TargetTypes.Count == 0) TargetTypes.Add(value);
            else TargetTypes[0] = value;
            for (int i = TargetTypes.Count - 1; i > 0; i--)
                if (TargetTypes[i] == value) TargetTypes.RemoveAt(i);
            OnTargetsChanged(dropUnsupported: true);
            FieldChanged();
        }
    }

    /// <summary>Add <paramref name="type"/> as another target type.</summary>
    public void AddTargetType(FractalType type)
    {
        if (TargetTypes.Contains(type) || FractalAnimatableParamsMap.For(type).Count == 0) return;
        TargetTypes.Add(type);
        OnTargetsChanged(dropUnsupported: false);
        FieldChanged();
    }

    /// <summary>Remove a target type (the last one stays).</summary>
    public void RemoveTargetType(FractalType type)
    {
        if (TargetTypes.Count <= 1 || !TargetTypes.Remove(type)) return;
        OnTargetsChanged(dropUnsupported: false);
        FieldChanged();
    }

    private FractalType? _typeToAdd;
    /// <summary>The "+ type" combo: picking one adds it and clears the combo.</summary>
    public FractalType? TypeToAdd
    {
        get => _typeToAdd;
        set
        {
            this.RaiseAndSetIfChanged(ref _typeToAdd, value);
            if (value is { } t)
            {
                AddTargetType(t);
                _typeToAdd = null;
                this.RaisePropertyChanged(nameof(TypeToAdd));
            }
        }
    }

    private bool _livePreview;
    public bool LivePreview
    {
        get => _livePreview;
        set
        {
            this.RaiseAndSetIfChanged(ref _livePreview, value);
            if (value) PushPreview();
            else StopPreview();
        }
    }

    private string _titleText = "Animation Editor — new";
    public string TitleText
    {
        get => _titleText;
        set => this.RaiseAndSetIfChanged(ref _titleText, value);
    }

    // ── Parameter picker ──────────────────────────────────────────────────

    private string _paramSearch = string.Empty;
    /// <summary>Filters <see cref="AvailableParams"/> (case-insensitive substring).</summary>
    public string ParamSearch
    {
        get => _paramSearch;
        set { this.RaiseAndSetIfChanged(ref _paramSearch, value ?? string.Empty); RefreshAvailableParams(); }
    }

    public string AvailableHeader => TargetTypes.Count == 1
        ? $"Available for {TargetTypes[0]}"
        : "Available for every target";

    /// <summary>The parameters every target type can animate (descriptor from the
    /// primary type), in the primary type's order.</summary>
    public IReadOnlyList<AnimatableParamDescriptor> SharedDescriptors()
    {
        if (TargetTypes.Count == 0) return Array.Empty<AnimatableParamDescriptor>();
        var primary = FractalAnimatableParamsMap.For(TargetTypes[0]);
        return primary.Where(d => TargetTypes.Skip(1).All(t => Supports(t, d.ParamName))).ToList();
    }

    private static bool Supports(FractalType t, string param)
        => FractalAnimatableParamsMap.For(t).Any(d => string.Equals(d.ParamName, param, StringComparison.Ordinal));

    private AnimatableParamDescriptor? DescriptorFor(string param)
    {
        foreach (var t in TargetTypes)
            foreach (var d in FractalAnimatableParamsMap.For(t))
                if (string.Equals(d.ParamName, param, StringComparison.Ordinal)) return d;
        return null;
    }

    /// <summary>Animate <paramref name="paramName"/> (a new enabled track, selected).
    /// Returns the row, or null when no target type has the parameter.</summary>
    public AnimationTrackRowViewModel? AddTrack(string paramName)
    {
        var existing = Tracks.FirstOrDefault(r => r.ParamName == paramName);
        if (existing != null) { SelectedTrack = existing; return existing; }
        var d = DescriptorFor(paramName);
        if (d == null) return null;
        var row = new AnimationTrackRowViewModel(d, FieldChanged);
        Tracks.Add(row);
        AfterTracksChanged();
        SelectedTrack = row;
        FieldChanged();
        return row;
    }

    /// <summary>Stop animating <paramref name="row"/>'s parameter.</summary>
    public void RemoveTrack(AnimationTrackRowViewModel row)
    {
        if (row == null || !Tracks.Remove(row)) return;
        if (ReferenceEquals(_selectedTrack, row)) SelectedTrack = Tracks.FirstOrDefault();
        AfterTracksChanged();
        FieldChanged();
    }

    private void RefreshAvailableParams()
    {
        AvailableParams.Clear();
        string q = _paramSearch.Trim();
        foreach (var d in SharedDescriptors())
        {
            if (Tracks.Any(r => r.ParamName == d.ParamName)) continue;
            if (q.Length > 0 && d.ParamName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
            AvailableParams.Add(new AnimatableParamChoice(d));
        }
        this.RaisePropertyChanged(nameof(HasAvailableParams));
    }

    public bool HasAvailableParams => AvailableParams.Count > 0;

    private void OnTargetsChanged(bool dropUnsupported)
    {
        if (dropUnsupported)
        {
            var primary = TargetTypes.Count > 0 ? TargetTypes[0] : FractalType.Julia;
            for (int i = Tracks.Count - 1; i >= 0; i--)
                if (!Supports(primary, Tracks[i].ParamName)) Tracks.RemoveAt(i);
            if (Tracks.Count == 0)
            {
                var first = FractalAnimatableParamsMap.For(primary).FirstOrDefault();
                if (first != null) Tracks.Add(new AnimationTrackRowViewModel(first, FieldChanged));
            }
            if (_selectedTrack == null || !Tracks.Contains(_selectedTrack)) _selectedTrack = Tracks.FirstOrDefault();
            this.RaisePropertyChanged(nameof(SelectedTrack));
            RaiseSelected();
        }
        AddableTypes.Clear();
        foreach (var t in AvailableFractalTypes) if (!TargetTypes.Contains(t)) AddableTypes.Add(t);
        this.RaisePropertyChanged(nameof(SelectedFractalType));
        this.RaisePropertyChanged(nameof(AvailableHeader));
        this.RaisePropertyChanged(nameof(CanRemoveTargets));
        AfterTracksChanged();
    }

    public bool CanRemoveTargets => TargetTypes.Count > 1;

    // Colours, target warnings, the picker list and the frame cost follow the track list.
    private void AfterTracksChanged()
    {
        for (int i = 0; i < Tracks.Count; i++)
        {
            var row = Tracks[i];
            row.Color = TrackColors[i % TrackColors.Length];
            var missing = TargetTypes.Where(t => !Supports(t, row.ParamName)).ToList();
            row.TargetWarning = missing.Count == 0 ? null : $"Not on {string.Join(", ", missing)}: those types skip this track.";
        }
        RefreshAvailableParams();
        RaiseFrameCost();
        this.RaisePropertyChanged(nameof(ChartLength));
        this.RaisePropertyChanged(nameof(LengthHint));
        CurvesChanged?.Invoke(this, EventArgs.Empty);
    }

    // ── Selected track ────────────────────────────────────────────────────

    private AnimationTrackRowViewModel? _selectedTrack;
    public AnimationTrackRowViewModel? SelectedTrack
    {
        get => _selectedTrack;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedTrack, value);
            RaiseSelected();
            CurvesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The six shape buttons, in <see cref="AnimationMode"/> order.</summary>
    public IReadOnlyList<AnimationShapeItem> ShapeItems { get; }

    public string ShapeHint => _selectedTrack?.Mode switch
    {
        AnimationMode.Hold => "Hold keeps the parameter at Min.",
        AnimationMode.Triangle => "Triangle sweeps Min → Max → Min at an even rate.",
        AnimationMode.Sine => "Sine sweeps Min → Max → Min, easing at both ends.",
        AnimationMode.Linear => "Linear ramps Min → Max, then jumps back (sawtooth).",
        AnimationMode.Lissajous => "Lissajous circles c about its centre at radius Min (swinging to Max when they differ, at a quarter of the turn rate).",
        AnimationMode.CardioidApproach => "CardioidApproach walks c along the main cardioid between angles θ = Min and Max, toward the cusp at 1/4 as θ → 0 (the faithful parabolic implosion).",
        _ => "",
    };

    private void RefreshShapes()
    {
        var row = _selectedTrack;
        foreach (var s in ShapeItems)
        {
            s.IsSelected = row != null && row.Mode == s.Mode;
            s.IsAvailable = row != null && (row.IsComplex || !AnimationMotion.IsComplexOnly(s.Mode));
        }
        this.RaisePropertyChanged(nameof(ShapeHint));
    }

    private void RaiseSelected()
    {
        RefreshShapes();
        this.RaisePropertyChanged(nameof(HasSelectedTrack));
        this.RaisePropertyChanged(nameof(SelectedIsComplex));
        this.RaisePropertyChanged(nameof(SelectedTitle));
    }

    public bool HasSelectedTrack => _selectedTrack != null;
    public bool SelectedIsComplex => _selectedTrack?.IsComplex == true;
    public string SelectedTitle => _selectedTrack == null ? "" : $"{_selectedTrack.KindLabel} · {_selectedTrack.CostLabel}";

    public ReactiveCommand<AnimationMode, Unit> SetModeCommand { get; }

    /// <summary>A shape button: set the selected track's mode (complex-only shapes
    /// are refused on a scalar).</summary>
    public void SetSelectedMode(AnimationMode mode)
    {
        if (_selectedTrack is not { } row) return;
        if (AnimationMotion.IsComplexOnly(mode) && !row.IsComplex) return;
        row.Mode = mode;
    }

    private bool _speedAsHz;
    /// <summary>Speed shown as Hz instead of "one cycle every … s".</summary>
    public bool SpeedAsHz
    {
        get => _speedAsHz;
        set { this.RaiseAndSetIfChanged(ref _speedAsHz, value); this.RaisePropertyChanged(nameof(SpeedAsPeriod)); }
    }
    public bool SpeedAsPeriod { get => !_speedAsHz; set => SpeedAsHz = !value; }

    // ── Curves, playhead ──────────────────────────────────────────────────

    /// <summary>Tracks, selection or values changed: redraw the curves and path.</summary>
    public event EventHandler? CurvesChanged;

    /// <summary>Seconds the curves span: the animation's length, or (looping) the
    /// longest track's repeat, at least 10 s and at most 120 s.</summary>
    public double ChartLength
    {
        get
        {
            if (_duration is { } d) return d;
            double longest = 0;
            foreach (var r in Tracks)
            {
                if (!r.Enabled || r.Mode == AnimationMode.Hold) continue;
                double rep = AnimationMotion.RepeatSeconds(r.ToTrack());
                if (double.IsFinite(rep)) longest = Math.Max(longest, rep);
            }
            return Math.Clamp(longest > 0 ? longest : 20, 10, 120);
        }
    }

    public string LengthHint => _duration == null ? "loops" : "";

    private double _playhead;
    /// <summary>The scrub position (seconds).</summary>
    public double Playhead
    {
        get => _playhead;
        set
        {
            double v = Math.Clamp(double.IsFinite(value) ? value : 0, 0, ChartLength);
            this.RaiseAndSetIfChanged(ref _playhead, v);
            this.RaisePropertyChanged(nameof(PlayheadText));
            CurvesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public string PlayheadText => $"{_playhead:0.00} s";

    /// <summary>The motion of <paramref name="row"/> over the chart, as the bus plays
    /// it (shared sampler). Scalars: value between Min and Max (rounded for integer
    /// and step params). Complex: the real part (<paramref name="imaginary"/> false)
    /// or imaginary part, between the path's own extremes.</summary>
    public IReadOnlyList<AnimationCurvePoint> SampleCurve(AnimationTrackRowViewModel row, int samples = 240, bool imaginary = false)
    {
        ArgumentNullException.ThrowIfNull(row);
        var track = row.ToTrack();
        double len = ChartLength;
        int n = Math.Max(2, samples);
        var pts = new AnimationCurvePoint[n + 1];
        if (!row.IsComplex)
        {
            double lo = Math.Min(track.Min, track.Max), hi = Math.Max(track.Min, track.Max);
            double span = hi - lo;
            for (int i = 0; i <= n; i++)
            {
                double t = len * i / n;
                double v = AnimationMotion.Quantize(row.Descriptor.Kind, AnimationMotion.Scalar(track, AnimationMotion.PhaseAt(track, t)));
                pts[i] = new AnimationCurvePoint(t, span > 0 ? (v - lo) / span : 0.5);
            }
            return pts;
        }
        var vals = new double[n + 1];
        double mn = double.PositiveInfinity, mx = double.NegativeInfinity;
        for (int i = 0; i <= n; i++)
        {
            var c = AnimationMotion.ComplexAt(track, AnimationMotion.PhaseAt(track, len * i / n));
            vals[i] = imaginary ? c.Imaginary : c.Real;
            mn = Math.Min(mn, vals[i]);
            mx = Math.Max(mx, vals[i]);
        }
        for (int i = 0; i <= n; i++)
            pts[i] = new AnimationCurvePoint(len * i / n, mx > mn ? (vals[i] - mn) / (mx - mn) : 0.5);
        return pts;
    }

    /// <summary>The path a complex track's c takes over one repeat (capped at the
    /// chart length), for the Mandelbrot-map view.</summary>
    public IReadOnlyList<(double Re, double Im)> ComplexPath(AnimationTrackRowViewModel row, int samples = 360)
    {
        ArgumentNullException.ThrowIfNull(row);
        var track = row.ToTrack();
        double rep = AnimationMotion.RepeatSeconds(track);
        double len = double.IsFinite(rep) && rep > 0 ? Math.Min(rep, Math.Max(ChartLength, rep)) : ChartLength;
        var pts = new (double, double)[samples + 1];
        for (int i = 0; i <= samples; i++)
        {
            var c = AnimationMotion.ComplexAt(track, AnimationMotion.PhaseAt(track, len * i / samples));
            pts[i] = (c.Real, c.Imaginary);
        }
        return pts;
    }

    /// <summary>The value of <paramref name="row"/> at the playhead.</summary>
    public Complex ValueAt(AnimationTrackRowViewModel row, double seconds)
    {
        var track = row.ToTrack();
        double ph = AnimationMotion.PhaseAt(track, seconds);
        return row.IsComplex
            ? AnimationMotion.ComplexAt(track, ph)
            : new Complex(AnimationMotion.Quantize(row.Descriptor.Kind, AnimationMotion.Scalar(track, ph)), 0);
    }

    /// <summary>Scrub: hold the live view at <paramref name="seconds"/> of the animation.</summary>
    public void ScrubTo(double seconds)
    {
        Playhead = seconds;
        AnimationBusHost.HoldAnimationAt(BuildData(), _previewTarget, _playhead);
        _previewActive = true;
        _scrubbing = true;
    }

    /// <summary>Scrub released: Live Preview (when on) plays again.</summary>
    public void EndScrub()
    {
        if (!_scrubbing) return;
        _scrubbing = false;
        if (LivePreview) PushPreview();
    }

    private bool _scrubbing;

    // ── Frame cost ────────────────────────────────────────────────────────

    public int EnabledTrackCount => Tracks.Count(r => r.Enabled);

    /// <summary>The animated-param ceiling this animation plays under.</summary>
    public int Ceiling => AnimationBusHost.CeilingFor(Tracks.Any(r => r.Enabled && r.Descriptor.Cost == AnimatableParamCost.Moderate));

    public bool OverCeiling => EnabledTrackCount > Ceiling;

    /// <summary>0..1 fill of the frame-cost bar.</summary>
    public double CostFraction => Ceiling > 0 ? Math.Min(1, (double)EnabledTrackCount / Ceiling) : 0;

    public string CostText
    {
        get
        {
            var on = Tracks.Where(r => r.Enabled).ToList();
            var parts = Enum.GetValues<AnimatableParamCost>()
                .Select(c => (c, n: on.Count(r => r.Descriptor.Cost == c)))
                .Where(x => x.n > 0)
                .Select(x => $"{x.n} {x.c.ToString().ToLowerInvariant()}");
            string what = on.Count == 0 ? "No tracks playing" : string.Join(", ", parts) + (on.Count == 1 ? " track" : " tracks");
            return OverCeiling
                ? $"{what} · over the animated-param ceiling ({Ceiling}): the most expensive tracks are dropped while playing"
                : $"{what} · under the animated-param ceiling ({Ceiling})";
        }
    }

    private void RaiseFrameCost()
    {
        this.RaisePropertyChanged(nameof(EnabledTrackCount));
        this.RaisePropertyChanged(nameof(Ceiling));
        this.RaisePropertyChanged(nameof(OverCeiling));
        this.RaisePropertyChanged(nameof(CostFraction));
        this.RaisePropertyChanged(nameof(CostText));
    }

    // ── Commands ──────────────────────────────────────────────────────────

    public ReactiveCommand<Unit, Unit> NewBlankCommand { get; }
    public ReactiveCommand<Unit, Unit> RevertCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteCommand { get; }
    public ReactiveCommand<Unit, Unit> PreviewCommand { get; }
    public ReactiveCommand<Unit, Unit> StopPreviewCommand { get; }
    public ReactiveCommand<Unit, Unit> ImportCommand { get; }
    public ReactiveCommand<Unit, Unit> CloseCommand { get; }
    public ReactiveCommand<AnimatableParamChoice, Unit> AddParamCommand { get; }
    public ReactiveCommand<AnimationTrackRowViewModel, Unit> RemoveTrackCommand { get; }
    public ReactiveCommand<FractalType, Unit> RemoveTargetCommand { get; }

    // ── Events for the shell ──────────────────────────────────────────────

    /// <summary>Fires after a successful Save so the shell can refresh any
    /// Animation dropdowns (Save Region dialog).</summary>
    public event EventHandler<string>? AnimationSavedToLibrary;

    /// <summary>Fires after a successful Delete.</summary>
    public event EventHandler<string>? AnimationDeletedFromLibrary;

    public event EventHandler? CloseRequested;
    public event EventHandler<ThemeMessageEventArgs>? MessageRequested;

    /// <summary>Import animations from a JSON file (one animation object, or an
    /// array of them). The shell owns the import — AnimationLibrary lives in
    /// Engine — and calls <see cref="RefreshAnimationNames"/> back when it
    /// lands.</summary>
    public event EventHandler? ImportRequested;

    // ── Build / load ──────────────────────────────────────────────────────

    /// <summary>Build a persistable <see cref="AnimationData"/> from the current
    /// editor state: every listed track (muted ones keep Enabled = false) and every
    /// target type.</summary>
    public AnimationData BuildData()
    {
        var data = new AnimationData
        {
            Name = string.IsNullOrWhiteSpace(_name) ? "Unnamed Animation" : _name.Trim(),
            Description = _description ?? string.Empty,
            Category = string.IsNullOrWhiteSpace(_category) ? "User" : _category.Trim(),
            Duration = _duration,
            TargetFractalTypes = TargetTypes.ToList(),
        };
        foreach (var row in Tracks) data.Tracks.Add(row.ToTrack());
        if (!string.IsNullOrWhiteSpace(_tags))
        {
            foreach (var t in _tags.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var tag = t.Trim();
                if (tag.Length > 0) data.Tags.Add(tag);
            }
        }
        return data;
    }

    private void LoadFromLibrary(string name)
    {
        var data = _service.GetAnimation(name);
        if (data == null) return;
        _loadedSourceName = name;
        LoadData(data);
    }

    /// <summary>Show <paramref name="data"/> in the editor. Target types the editor
    /// doesn't know are skipped (an empty list targets the current primary type);
    /// placeholder tracks the old editor saved for every parameter are skipped.</summary>
    public void LoadData(AnimationData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _suppressChange = true;
        try
        {
            Name = data.Name ?? string.Empty;
            Description = data.Description ?? string.Empty;
            Category = string.IsNullOrWhiteSpace(data.Category) ? "User" : data.Category!;
            Duration = data.Duration;
            Tags = string.Join(", ", data.Tags ?? new List<string>());

            var targets = (data.TargetFractalTypes ?? new List<FractalType>())
                .Where(AvailableFractalTypes.Contains).Distinct().ToList();
            if (targets.Count == 0) targets.Add(SelectedFractalType);
            TargetTypes.Clear();
            foreach (var t in targets) TargetTypes.Add(t);

            Tracks.Clear();
            foreach (var t in data.Tracks ?? new List<AnimationTrack>())
            {
                if (Tracks.Any(r => r.ParamName == t.ParamName)) continue;
                var d = DescriptorFor(t.ParamName);
                if (d == null || AnimationTrackRowViewModel.IsUntouchedPlaceholder(t, d)) continue;
                var row = new AnimationTrackRowViewModel(d, FieldChanged);
                row.Populate(t);
                Tracks.Add(row);
            }
            _selectedTrack = Tracks.FirstOrDefault();
            this.RaisePropertyChanged(nameof(SelectedTrack));
            RaiseSelected();
            OnTargetsChanged(dropUnsupported: false);
            _playhead = 0;
            this.RaisePropertyChanged(nameof(Playhead));
            this.RaisePropertyChanged(nameof(PlayheadText));

            TitleText = $"Animation Editor — {Name}";
        }
        finally { _suppressChange = false; }
        if (LivePreview) PushPreview();
    }

    private void FieldChanged()
    {
        RefreshShapes();
        if (_suppressChange) return;
        RaiseFrameCost();
        this.RaisePropertyChanged(nameof(ChartLength));
        foreach (var r in Tracks) r.RaisePropertyChanged(nameof(AnimationTrackRowViewModel.Summary));
        CurvesChanged?.Invoke(this, EventArgs.Empty);
        if (!LivePreview || _scrubbing) return;
        PushPreview();
    }

    // #962 — true while this editor's preview owns the host bus. A preview is a
    // continuation of whatever session is live (a region's attached animation), so
    // the baseline taken before either started is what Stop restores.
    private bool _previewActive;

    private void PushPreview()
    {
        AnimationBusHost.LoadRegionAnimation(BuildData(), _previewTarget, AnimationSessionMode.Continue);
        _previewActive = true;
    }

    /// <summary>#962 — explicit stop (Live Preview off, Stop, Close): drop the preview and
    /// restore the params it moved. No-op when no preview is running, so closing the
    /// editor never kills a region's own attached animation.</summary>
    private void StopPreview()
    {
        if (!_previewActive) return;
        _previewActive = false;
        _scrubbing = false;
        AnimationBusHost.StopAndRestore(_previewTarget);
    }

    /// <summary>#962 — the editor window was hidden (title-bar X): same as Close.</summary>
    public void EndPreview()
    {
        if (_livePreview) { _livePreview = false; this.RaisePropertyChanged(nameof(LivePreview)); }
        StopPreview();
    }

    /// <summary>#962 — a region was just recalled. Region recall replaced the host bus's
    /// animator set (the preview is gone) and set the params authoritatively, so untick
    /// Live Preview WITHOUT restoring — the next edit must not re-push onto the new region.</summary>
    public void OnRegionApplied()
    {
        _previewActive = false;
        _scrubbing = false;
        if (_livePreview) { _livePreview = false; this.RaisePropertyChanged(nameof(LivePreview)); }
    }

    private void NewBlank()
    {
        _loadedSourceName = null;
        _suppressChange = true;
        try
        {
            Name = "My Animation";
            Description = string.Empty;
            Category = "User";
            Tags = string.Empty;
            Duration = null;
            TargetTypes.Clear();
            TargetTypes.Add(AvailableFractalTypes.Count > 0 ? AvailableFractalTypes[0] : FractalType.Julia);
            Tracks.Clear();
            // A brand-new asset animates the type's first parameter.
            OnTargetsChanged(dropUnsupported: true);
            TitleText = "Animation Editor — new";
        }
        finally { _suppressChange = false; }
        if (LivePreview) PushPreview();
    }

    private void Revert()
    {
        if (string.IsNullOrEmpty(_loadedSourceName)) { NewBlank(); return; }
        LoadFromLibrary(_loadedSourceName);
    }

    private async Task SaveAsync()
    {
        var data = BuildData();
        if (string.IsNullOrWhiteSpace(data.Name))
        {
            await RaiseMessageAsync(new ThemeMessageEventArgs(
                "Save Animation", "Name cannot be empty.", MessageSeverity.Warning));
            return;
        }
        if (_service.AnimationExistsInLibrary(data.Name)
            && !string.Equals(_loadedSourceName, data.Name, StringComparison.OrdinalIgnoreCase))
        {
            var confirm = new ThemeMessageEventArgs("Replace Animation",
                $"An animation named \"{data.Name}\" already exists.\n\nReplace it?",
                MessageSeverity.Question) { ExpectsConfirmation = true };
            await RaiseMessageAsync(confirm);
            if (!confirm.Confirmed) return;
        }

        if (!_service.SaveAnimation(data))
        {
            await RaiseMessageAsync(new ThemeMessageEventArgs(
                "Save Animation", "Save failed (see log).", MessageSeverity.Warning));
            return;
        }
        AnimationSavedToLibrary?.Invoke(this, data.Name);

        _suppressChange = true;
        AnimationNames.Clear();
        foreach (var n in _service.EnumerateAnimationNames()) AnimationNames.Add(n);
        SelectedAnimation = data.Name;
        _suppressChange = false;
        _loadedSourceName = data.Name;
        TitleText = $"Animation Editor — {data.Name}";

        await RaiseMessageAsync(new ThemeMessageEventArgs(
            "Save Animation", $"\"{data.Name}\" saved.", MessageSeverity.Info));
    }

    private async Task DeleteAsync()
    {
        if (string.IsNullOrEmpty(_loadedSourceName))
        {
            await RaiseMessageAsync(new ThemeMessageEventArgs(
                "Delete Animation", "No saved animation loaded.", MessageSeverity.Warning));
            return;
        }
        var confirm = new ThemeMessageEventArgs("Delete Animation",
            $"Delete \"{_loadedSourceName}\" from the library?",
            MessageSeverity.Question) { ExpectsConfirmation = true };
        await RaiseMessageAsync(confirm);
        if (!confirm.Confirmed) return;

        string deleted = _loadedSourceName;
        // The interface exposes save + exists but not delete — Phase 3c keeps
        // the API surface tight. Wire delete in a follow-up phase if users
        // ask; today, deletion is via direct file edit. Surface a friendly
        // message rather than silently failing.
        await RaiseMessageAsync(new ThemeMessageEventArgs(
            "Delete Animation",
            $"Delete from disk is not yet exposed in the UI. Remove \"{deleted}\" by editing animations.json directly.",
            MessageSeverity.Info));
        AnimationDeletedFromLibrary?.Invoke(this, deleted);
    }

    /// <summary>Re-pull the saved-animation list from the library. Called by the
    /// shell after an import adds entries behind the editor's back; the current
    /// edit buffer and selection are left alone.</summary>
    public void RefreshAnimationNames()
    {
        string? selected = SelectedAnimation;
        _suppressChange = true;
        AnimationNames.Clear();
        foreach (var n in _service.EnumerateAnimationNames()) AnimationNames.Add(n);
        if (!string.IsNullOrEmpty(selected) && AnimationNames.Contains(selected))
            SelectedAnimation = selected;
        _suppressChange = false;
    }

    private Task RaiseMessageAsync(ThemeMessageEventArgs args)
    {
        var handler = MessageRequested;
        handler?.Invoke(this, args);
        if (handler == null) args.Completion.TrySetResult(true);
        return args.Completion.Task;
    }
}
