// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using FracturingFog.Models;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>
/// View model for <see cref="Views.SlideshowSettingsView"/>. Wraps an active
/// <see cref="SlideshowConfig"/> (from <see cref="SlideshowConfigLibrary"/>)
/// plus the audio-reactive master toggle so the view can bind to observable
/// properties and produce a <see cref="Result"/> +
/// <see cref="AudioReactiveResult"/> on OK.
///
/// Two construction modes:
///   • Legacy ctor — <see cref="SlideshowSettings"/> only. Wraps a single
///     ephemeral preset; Name combo holds one entry, library buttons are
///     no-ops. Kept compiling for shells that don't carry a config file yet.
///   • Library ctor — <see cref="SlideshowConfigFile"/> + active name. Full
///     unified-dialog mode: Name combo, Type droplist, Save/Delete/Import/
///     Export buttons, Start button. Used by the Avalonia shell bootstrap.
/// </summary>
public sealed class SlideshowSettingsViewModel : ViewModelBase
{
    // ── Library mode state ────────────────────────────────────────────────

    private readonly SlideshowConfigFile? _file;
    private SlideshowConfig _working;

    // ── Timing mirror (always present so the view bindings work) ─────────

    private bool _audioReactive;
    private bool _useExtremeRegions;
    private int _totalDisplaySec;
    private int _themeFadeMs;
    private int _regionFadeMs;
    private int _fadeSteps;
    private int _randomSeed;
    private bool _useRegionWatermark;
    private bool _randomizeThemes;
    private bool _randomizeThemesExperimental;
    private SlideshowType _type;
    private string _activeName = "Default";
    private bool _isDirty;
    private bool _initializing;
    private bool _startRequested;
    private bool _sweepEnabled;
    private int _sweepStart;
    private int _sweepEnd;
    private FracturingFog.Models.AdaptiveSweepMode _sweepMode;
    private bool _sweepLoop;
    private double _sweepBeatFraction;
    private bool _postFxEnabled;
    private double _postFxBrightness;
    private double _postFxContrast;
    private double _postFxAdaptive;
    private bool _randomizeAnimByType;
    private bool _enableAnimations;
    private bool _autoConstantDrift = true;
    private bool _varyConstantStart;
    private bool _varyConstantSpeed;
    private bool _kenBurnsOnHold;
    private bool _sweepParamsOnHold;

    private const string PostFxKeyBrightness = "brightness";
    private const string PostFxKeyContrast   = "contrast";
    private const string PostFxKeyAdaptive   = "adaptive";

    public SlideshowSettingsViewModel(SlideshowSettings current, bool audioReactive)
        : this(BuildEphemeralFile(current), audioReactive, libraryMode: false)
    {
    }

    public SlideshowSettingsViewModel(SlideshowConfigFile file, bool audioReactive)
        : this(file, audioReactive, libraryMode: true)
    {
    }

    private SlideshowSettingsViewModel(SlideshowConfigFile file, bool audioReactive, bool libraryMode)
    {
        ArgumentNullException.ThrowIfNull(file);

        _initializing = true;
        _file = file;
        IsLibraryMode = libraryMode;

        SavedConfigNames = new ObservableCollection<string>(file.Configs.Select(c => c.Name));
        _activeName = string.IsNullOrWhiteSpace(file.ActiveName) ? "Default" : file.ActiveName;
        _working = SlideshowConfigLibrary.GetActive(file);

        LoadWorkingIntoBindings();
        _audioReactive = audioReactive;

        OkCommand = ReactiveCommand.Create(() => { Commit(); });
        CancelCommand = ReactiveCommand.Create(() => { });
        ShowAudioDialogCommand = ReactiveCommand.Create(() =>
            ShowAudioDialogRequested?.Invoke(this, EventArgs.Empty));

        SaveCommand = ReactiveCommand.Create(SaveActive);
        DeleteCommand = ReactiveCommand.Create(DeleteActive);
        ImportCommand = ReactiveCommand.Create(() =>
            ImportRequested?.Invoke(this, EventArgs.Empty));
        ExportCommand = ReactiveCommand.Create(() =>
            ExportRequested?.Invoke(this, EventArgs.Empty));
        StartCommand = ReactiveCommand.Create(RequestStart);

        _initializing = false;
    }

    private static SlideshowConfigFile BuildEphemeralFile(SlideshowSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new SlideshowConfigFile
        {
            ActiveName = "Default",
            Configs = { SlideshowConfig.FromLegacy("Default", settings, audioReactive: false) },
        };
    }

    /// <summary>True when the VM owns a real library (not the ephemeral
    /// single-config wrapper). Drives visibility of Name combo + library
    /// buttons in the view.</summary>
    public bool IsLibraryMode { get; }

    /// <summary>Static enum-value list bound to the Type droplist.</summary>
    public IReadOnlyList<SlideshowType> AllSlideshowTypes { get; } =
        new[] { SlideshowType.Image, SlideshowType.Video, SlideshowType.Animation };

    /// <summary>Static enum-value list bound to the Adaptive Sweep Mode droplist.</summary>
    public IReadOnlyList<FracturingFog.Models.AdaptiveSweepMode> AllAdaptiveSweepModes { get; } =
        new[] { FracturingFog.Models.AdaptiveSweepMode.Forward, FracturingFog.Models.AdaptiveSweepMode.Reverse, FracturingFog.Models.AdaptiveSweepMode.PingPong };

    public bool AdaptiveSweepEnabled
    {
        get => _sweepEnabled;
        set { this.RaiseAndSetIfChanged(ref _sweepEnabled, value); MarkDirty(); }
    }

    public int AdaptiveSweepStart
    {
        get => _sweepStart;
        set { this.RaiseAndSetIfChanged(ref _sweepStart, Math.Clamp(value, 0, 100)); MarkDirty(); }
    }

    public int AdaptiveSweepEnd
    {
        get => _sweepEnd;
        set { this.RaiseAndSetIfChanged(ref _sweepEnd, Math.Clamp(value, 0, 100)); MarkDirty(); }
    }

    public FracturingFog.Models.AdaptiveSweepMode AdaptiveSweepMode_
    {
        get => _sweepMode;
        set { this.RaiseAndSetIfChanged(ref _sweepMode, value); MarkDirty(); }
    }

    public bool AdaptiveSweepLoop
    {
        get => _sweepLoop;
        set { this.RaiseAndSetIfChanged(ref _sweepLoop, value); MarkDirty(); }
    }

    /// <summary>Beats per full sweep cycle when audio-reactive is on.
    /// 1.0 = one beat, 0.5 = half beat, 4.0 = four-beat cycle. Mirrors the
    /// FadeBeatFraction control in the Audio Settings dialog. Ignored
    /// when audio-reactive is off (wall-clock legMs envelope used instead).</summary>
    public double AdaptiveSweepBeatFraction
    {
        get => _sweepBeatFraction;
        set { this.RaiseAndSetIfChanged(ref _sweepBeatFraction, Math.Clamp(value, 0.0625, 32.0)); MarkDirty(); this.RaisePropertyChanged(nameof(AdaptiveSweepBeatFractionLabel)); }
    }

    public string AdaptiveSweepBeatFractionLabel => $"{_sweepBeatFraction:F2}× beat";

    public bool PostFxEnabled
    {
        get => _postFxEnabled;
        set { this.RaiseAndSetIfChanged(ref _postFxEnabled, value); MarkDirty(); }
    }

    public double PostFxBrightness
    {
        get => _postFxBrightness;
        set { this.RaiseAndSetIfChanged(ref _postFxBrightness, Math.Clamp(value, 0, 200)); MarkDirty(); }
    }

    public double PostFxContrast
    {
        get => _postFxContrast;
        set { this.RaiseAndSetIfChanged(ref _postFxContrast, Math.Clamp(value, 0, 200)); MarkDirty(); }
    }

    public double PostFxAdaptive
    {
        get => _postFxAdaptive;
        set { this.RaiseAndSetIfChanged(ref _postFxAdaptive, Math.Clamp(value, 0, 100)); MarkDirty(); }
    }

    /// <summary>Raised when the user clicks "Capture from current". Host
    /// reads live FloatingMenu values and calls
    /// <see cref="ApplyCapturedPostFx"/>.</summary>
    public event EventHandler? CapturePostFxRequested;

    public ReactiveCommand<Unit, Unit> CapturePostFxCommand =>
        ReactiveCommand.Create(() => CapturePostFxRequested?.Invoke(this, EventArgs.Empty));

    /// <summary>Host pushes live brightness / contrast / adaptive values into
    /// the working snapshot.</summary>
    public void ApplyCapturedPostFx(double brightness, double contrast, double adaptive)
    {
        PostFxBrightness = brightness;
        PostFxContrast = contrast;
        PostFxAdaptive = adaptive;
        PostFxEnabled = true;
    }

    /// <summary>Available regions for the include-list (checkable items).</summary>
    public ObservableCollection<CheckableItem> AvailableRegions { get; } = new();

    /// <summary>Available color themes for the include-list.</summary>
    public ObservableCollection<CheckableItem> AvailableThemes { get; } = new();

    /// <summary>Available fractal types for the filter.</summary>
    public ObservableCollection<CheckableItem> AvailableFractalTypes { get; } = new();

    /// <summary>Available quality presets for the filter.</summary>
    public ObservableCollection<CheckableItem> AvailableQualityPresets { get; } = new();

    /// <summary>Available animations for the include-list (Animation type).</summary>
    public ObservableCollection<CheckableItem> AvailableAnimations { get; } = new();

    // ── Filters expander text-search (issue #51) ─────────────────────────────
    // Each Filters list has its own name-search box. The Filtered* views are what
    // the ListBoxes bind to; the Available* masters keep the full set + checked
    // state, so typing in a box only hides rows — it never unchecks anything, and
    // OK still saves from the masters. Search is case-insensitive substring.

    /// <summary>Name-filtered view of <see cref="AvailableRegions"/>.</summary>
    public ObservableCollection<CheckableItem> FilteredRegions { get; } = new();
    /// <summary>Name-filtered view of <see cref="AvailableThemes"/>.</summary>
    public ObservableCollection<CheckableItem> FilteredThemes { get; } = new();
    /// <summary>Name-filtered view of <see cref="AvailableFractalTypes"/>.</summary>
    public ObservableCollection<CheckableItem> FilteredFractalTypes { get; } = new();
    /// <summary>Name-filtered view of <see cref="AvailableQualityPresets"/>.</summary>
    public ObservableCollection<CheckableItem> FilteredQualityPresets { get; } = new();

    private string _regionFilterText = string.Empty;
    public string RegionFilterText
    {
        get => _regionFilterText;
        set { this.RaiseAndSetIfChanged(ref _regionFilterText, value ?? string.Empty); RebuildFilteredView(AvailableRegions, FilteredRegions, _regionFilterText); }
    }

    private string _themeFilterText = string.Empty;
    public string ThemeFilterText
    {
        get => _themeFilterText;
        set { this.RaiseAndSetIfChanged(ref _themeFilterText, value ?? string.Empty); RebuildFilteredView(AvailableThemes, FilteredThemes, _themeFilterText); }
    }

    private string _fractalTypeFilterText = string.Empty;
    public string FractalTypeFilterText
    {
        get => _fractalTypeFilterText;
        set { this.RaiseAndSetIfChanged(ref _fractalTypeFilterText, value ?? string.Empty); RebuildFilteredView(AvailableFractalTypes, FilteredFractalTypes, _fractalTypeFilterText); }
    }

    private string _qualityFilterText = string.Empty;
    public string QualityFilterText
    {
        get => _qualityFilterText;
        set { this.RaiseAndSetIfChanged(ref _qualityFilterText, value ?? string.Empty); RebuildFilteredView(AvailableQualityPresets, FilteredQualityPresets, _qualityFilterText); }
    }

    // Rebuild a Filtered* view from its master by case-insensitive name substring.
    // Shares the master CheckableItem instances so IsChecked stays bound to the
    // authoritative item the OK handler reads.
    private static void RebuildFilteredView(
        ObservableCollection<CheckableItem> master,
        ObservableCollection<CheckableItem> view,
        string filter)
    {
        view.Clear();
        string f = (filter ?? string.Empty).Trim();
        foreach (var item in master)
        {
            if (f.Length > 0 &&
                item.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            view.Add(item);
        }
    }

    // Re-apply all four Filters searches — called after the masters are rebuilt.
    private void RefreshFilteredViews()
    {
        RebuildFilteredView(AvailableRegions, FilteredRegions, _regionFilterText);
        RebuildFilteredView(AvailableThemes, FilteredThemes, _themeFilterText);
        RebuildFilteredView(AvailableFractalTypes, FilteredFractalTypes, _fractalTypeFilterText);
        RebuildFilteredView(AvailableQualityPresets, FilteredQualityPresets, _qualityFilterText);
    }

    /// <summary>When true, an Animation slideshow ignores each region's
    /// attached animation and draws a random type-compatible library
    /// animation instead (Animation Roadmap Phase 4).</summary>
    public bool RandomizeAnimationsByFractalType
    {
        get => _randomizeAnimByType;
        set { this.RaiseAndSetIfChanged(ref _randomizeAnimByType, value); MarkDirty(); }
    }

    /// <summary>Opt-in animation support for Image / Video slideshow types.
    /// Ignored for Animation type (which always animates). Drives the
    /// animations panel expansion for Image / Video (Phase 5).</summary>
    public bool EnableAnimations
    {
        get => _enableAnimations;
        set
        {
            this.RaiseAndSetIfChanged(ref _enableAnimations, value);
            this.RaisePropertyChanged(nameof(AnimationsExpanded));
            this.RaisePropertyChanged(nameof(ShowAutoConstantDriftToggle));
            this.RaisePropertyChanged(nameof(ShowConstantDriftVarianceToggles));
            MarkDirty();
        }
    }

    /// <summary>When animations are enabled, a zoomable-2D Video leg whose
    /// family carries a natural complex constant (Julia c, Phoenix p, Glynn c)
    /// that no authored animation drives gets a gentle default constant-path
    /// drift instead of a plain point-zoom (#92 / P2). Default on.</summary>
    public bool AutoConstantDrift
    {
        get => _autoConstantDrift;
        set
        {
            this.RaiseAndSetIfChanged(ref _autoConstantDrift, value);
            this.RaisePropertyChanged(nameof(ShowConstantDriftVarianceToggles));
            MarkDirty();
        }
    }

    /// <summary>Show the default-constant-drift toggle — only for a Video
    /// slideshow with animations enabled (the drift rides the Phase-5 hooks).</summary>
    public bool ShowAutoConstantDriftToggle => IsVideo && _enableAnimations;

    /// <summary>Begin each constant-drift leg at a small random offset from the
    /// authored constant so repeated legs of a region differ (#801).</summary>
    public bool VaryConstantStart
    {
        get => _varyConstantStart;
        set { this.RaiseAndSetIfChanged(ref _varyConstantStart, value); MarkDirty(); }
    }

    /// <summary>Randomise each constant-drift leg's speed within a tasteful band
    /// (#801).</summary>
    public bool VaryConstantSpeed
    {
        get => _varyConstantSpeed;
        set { this.RaiseAndSetIfChanged(ref _varyConstantSpeed, value); MarkDirty(); }
    }

    /// <summary>Show the per-leg drift-variance toggles — only when the default
    /// constant drift itself is available and on (#801).</summary>
    public bool ShowConstantDriftVarianceToggles => ShowAutoConstantDriftToggle && _autoConstantDrift;

    /// <summary>Ken-Burns motion on non-spatial static-hold legs (#806): pan +
    /// gently zoom the held frame instead of sitting still.</summary>
    public bool KenBurnsOnHold
    {
        get => _kenBurnsOnHold;
        set { this.RaiseAndSetIfChanged(ref _kenBurnsOnHold, value); MarkDirty(); }
    }

    /// <summary>Show the Ken-Burns toggle — only for a Video slideshow (hold
    /// legs are a video-slideshow concept; #806). Independent of animations.</summary>
    public bool ShowKenBurnsOnHoldToggle => IsVideo;

    /// <summary>Mid-leg param sweep on sweepable non-spatial hold families
    /// (#806): Logistic r-window pan, AcidWarp flow morph.</summary>
    public bool SweepParamsOnHold
    {
        get => _sweepParamsOnHold;
        set { this.RaiseAndSetIfChanged(ref _sweepParamsOnHold, value); MarkDirty(); }
    }

    // ── #954 video motion override ──────────────────────────────────────
    private int _videoMotionIndex;
    private decimal _videoOrbitDegrees;

    /// <summary>Motion override choices, in <see cref="VideoMotionMode"/> order.</summary>
    public IReadOnlyList<string> VideoMotionChoices { get; } = new[]
    {
        "Auto (per fractal family)",
        "Zoom (3D: camera fly-in)",
        "Hold (static frame)",
        "Ken-Burns (pan + zoom the frame)",
        "Sweep (Logistic / Acid Warp)",
    };

    /// <summary>Per-leg motion override. Auto = the routing above (the Ken-Burns
    /// and animate-hold toggles still apply); others force every leg, adapted to
    /// each region's family.</summary>
    public int VideoMotionIndex
    {
        get => _videoMotionIndex;
        set { this.RaiseAndSetIfChanged(ref _videoMotionIndex, Math.Clamp(value, 0, VideoMotionChoices.Count - 1)); MarkDirty(); }
    }

    /// <summary>3D camera legs: swing the camera azimuth this many degrees (0 = off).</summary>
    public decimal VideoOrbitDegrees
    {
        get => _videoOrbitDegrees;
        set { this.RaiseAndSetIfChanged(ref _videoOrbitDegrees, value); MarkDirty(); }
    }

    /// <summary>Show the "Enable animations" opt-in toggle — only for Image /
    /// Video. Animation type animates unconditionally, so the toggle is
    /// hidden there.</summary>
    public bool ShowEnableAnimationsToggle => !IsAnimation;

    /// <summary>Auto-expand the animations panel when animations are actually
    /// in play: always for Animation type, or when Image / Video opted in.</summary>
    public bool AnimationsExpanded => IsAnimation || _enableAnimations;

    /// <summary>Host supplies the region + theme name lists. Either may be
    /// null/empty (legacy mode leaves the panel blank). Fractal-type and
    /// quality-preset choices are static and built from
    /// <see cref="Models.FractalType"/> + a known preset name set.</summary>
    public void PopulateAvailableLists(
        IReadOnlyList<string>? regionNames,
        IReadOnlyList<string>? themeNames,
        IReadOnlyList<string>? animationNames = null)
    {
        AvailableRegions.Clear();
        if (regionNames != null)
            foreach (var name in regionNames)
                AvailableRegions.Add(new CheckableItem(name, _working.IncludedRegions.Contains(name)) { Owner = this });

        AvailableThemes.Clear();
        if (themeNames != null)
            foreach (var t in themeNames)
                AvailableThemes.Add(new CheckableItem(t, _working.IncludedColorThemes.Contains(t)) { Owner = this });

        AvailableFractalTypes.Clear();
        // #1154/#1155 — a saved filter may name a renamed type; match on the current name.
        var filterNames = new HashSet<string>(_working.FilterFractalTypes.Select(FractalTypeNames.Canonical), StringComparer.OrdinalIgnoreCase);
        foreach (var ft in Enum.GetValues<FractalType>())
            AvailableFractalTypes.Add(new CheckableItem(ft.ToString(), filterNames.Contains(ft.ToString())) { Owner = this });

        AvailableQualityPresets.Clear();
        foreach (var name in new[] { "Draft", "Standard", "High", "Ultra", "Extreme" })
            AvailableQualityPresets.Add(new CheckableItem(name, _working.FilterQualityPresets.Contains(name)) { Owner = this });

        AvailableAnimations.Clear();
        if (animationNames != null)
            foreach (var a in animationNames)
                AvailableAnimations.Add(new CheckableItem(a, _working.IncludedAnimations.Contains(a)) { Owner = this });

        // Seed the Filters search views from the freshly built masters (#51).
        RefreshFilteredViews();
    }

    internal void OnFilterItemChanged() => MarkDirty();

    /// <summary>Resulting config DTO populated by <see cref="OkCommand"/>
    /// (and by <see cref="SaveCommand"/> / <see cref="StartCommand"/>).
    /// Null until OK fires.</summary>
    public SlideshowConfig? Result { get; private set; }

    /// <summary>Back-compat shim for callers that still want a flat
    /// <see cref="SlideshowSettings"/>. Returns the Result's Timing block.</summary>
    public SlideshowSettings? ResultSettings => Result?.Timing;

    /// <summary>Audio-reactive master toggle as it was at OK time.</summary>
    public bool AudioReactiveResult { get; private set; }

    /// <summary>True when the user clicked Start (rather than OK) so the
    /// shell knows to begin playback after the dialog closes.</summary>
    public bool StartRequested => _startRequested;

    public ObservableCollection<string> SavedConfigNames { get; }

    /// <summary>Active preset name. Setter swaps the working copy to the
    /// chosen preset when the new name matches an existing entry in the
    /// library; typed-but-not-yet-saved names just update the field so the
    /// pending Save uses that name. The setter is silent during
    /// <see cref="RefreshNameList"/> (combobox Clear() fires a transient
    /// SelectedItem=null that would otherwise blow away the working copy).</summary>
    public string ActiveName
    {
        get => _activeName;
        set
        {
            if (_refreshing) return;
            value ??= string.Empty;
            if (string.Equals(_activeName, value, StringComparison.Ordinal)) return;
            this.RaiseAndSetIfChanged(ref _activeName, value);

            if (_file == null || string.IsNullOrWhiteSpace(value)) return;

            // Only swap working state when the new name is an existing preset.
            // Free-text entry (typed new name) leaves the working copy alone so
            // the user's in-progress edits aren't clobbered when they rename.
            bool isExisting = false;
            foreach (var c in _file.Configs)
                if (string.Equals(c.Name, value, StringComparison.OrdinalIgnoreCase))
                { isExisting = true; break; }
            if (!isExisting)
            {
                MarkDirty();
                return;
            }

            _file.ActiveName = value;
            _working = SlideshowConfigLibrary.GetActive(_file);
            _initializing = true;
            LoadWorkingIntoBindings();
            _initializing = false;
            IsDirty = false;
        }
    }

    private bool _refreshing;

    public SlideshowType Type
    {
        get => _type;
        set
        {
            this.RaiseAndSetIfChanged(ref _type, value);
            this.RaisePropertyChanged(nameof(IsVideo));
            this.RaisePropertyChanged(nameof(IsAnimation));
            this.RaisePropertyChanged(nameof(ShowEnableAnimationsToggle));
            this.RaisePropertyChanged(nameof(ShowAutoConstantDriftToggle));
            this.RaisePropertyChanged(nameof(ShowConstantDriftVarianceToggles));
            this.RaisePropertyChanged(nameof(ShowKenBurnsOnHoldToggle));
            this.RaisePropertyChanged(nameof(AnimationsExpanded));
            MarkDirty();
        }
    }

    public bool IsVideo => _type == SlideshowType.Video;

    public bool IsAnimation => _type == SlideshowType.Animation;

    public bool AudioReactive
    {
        get => _audioReactive;
        set
        {
            this.RaiseAndSetIfChanged(ref _audioReactive, value);
            this.RaisePropertyChanged(nameof(TimingEnabled));
            this.RaisePropertyChanged(nameof(TimingNoteVisible));
            MarkDirty();
        }
    }

    public bool UseExtremeRegions
    {
        get => _useExtremeRegions;
        set { this.RaiseAndSetIfChanged(ref _useExtremeRegions, value); MarkDirty(); }
    }

    public int TotalDisplaySec
    {
        get => _totalDisplaySec;
        set { this.RaiseAndSetIfChanged(ref _totalDisplaySec, Math.Clamp(value, 3, 600)); MarkDirty(); }
    }

    public int ThemeFadeMs
    {
        get => _themeFadeMs;
        set { this.RaiseAndSetIfChanged(ref _themeFadeMs, Math.Clamp(value, 100, 20_000)); MarkDirty(); }
    }

    public int RegionFadeMs
    {
        get => _regionFadeMs;
        set { this.RaiseAndSetIfChanged(ref _regionFadeMs, Math.Clamp(value, 100, 20_000)); MarkDirty(); }
    }

    public int FadeSteps
    {
        get => _fadeSteps;
        set { this.RaiseAndSetIfChanged(ref _fadeSteps, Math.Clamp(value, 2, 200)); MarkDirty(); }
    }

    /// <summary>Fixed RNG seed for reproducible ordering (0 = random each
    /// run). Negatives clamp to 0.</summary>
    public int RandomSeed
    {
        get => _randomSeed;
        set { this.RaiseAndSetIfChanged(ref _randomSeed, Math.Max(0, value)); MarkDirty(); }
    }

    public bool UseRegionWatermark
    {
        get => _useRegionWatermark;
        set { this.RaiseAndSetIfChanged(ref _useRegionWatermark, value); MarkDirty(); }
    }

    // ── Video motion (#2081: moved here from the retired Video Settings dialog) ──
    // Record / format / encode / TAA / dither / iteration cap now live in the
    // shared Output profile (the profile line on this form). Speed, constant
    // rate, reverse and the in-leg theme fade stay per preset in
    // SlideshowConfig.Video, which the --batch slideshow path reads.

    private static readonly VideoSettingsConfig s_defaultVideo = new();
    private static readonly string[] s_videoMotionProps =
    {
        nameof(VideoSpeedPreset), nameof(IsCustomVideoSpeed), nameof(VideoCustomSeconds),
        nameof(VideoConstantRate), nameof(VideoReverse), nameof(VideoThemeFadeEnabled), nameof(VideoThemesPerLeg),
    };

    private VideoSettingsConfig VideoRead => _working.Video ?? s_defaultVideo;
    private VideoSettingsConfig VideoWrite => _working.Video ??= new VideoSettingsConfig();

    public IReadOnlyList<string> VideoSpeedPresets { get; } = new[] { "Slow", "Medium", "Fast", "Custom" };

    /// <summary>Seconds per zoom leg for a speed preset (Slow 60 / Medium 30 /
    /// Fast 12 / Custom), as the Video Settings dialog resolved it.</summary>
    public static double ResolveVideoSeconds(string? preset, double customSeconds) => preset?.ToLowerInvariant() switch
    {
        "slow" => 60.0,
        "fast" => 12.0,
        "custom" => Math.Clamp(customSeconds, 0.5, 600.0),
        _ => 30.0,
    };

    public string VideoSpeedPreset
    {
        get => string.IsNullOrWhiteSpace(VideoRead.SpeedPreset) ? "Medium" : VideoRead.SpeedPreset;
        set
        {
            if (value == null || value == VideoSpeedPreset) return;
            var v = VideoWrite;
            v.SpeedPreset = value;
            v.SecondsPerLeg = ResolveVideoSeconds(value, v.CustomSeconds);
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(IsCustomVideoSpeed));
            MarkDirty();
        }
    }

    public bool IsCustomVideoSpeed => string.Equals(VideoSpeedPreset, "Custom", StringComparison.OrdinalIgnoreCase);

    public double VideoCustomSeconds
    {
        get => VideoRead.CustomSeconds <= 0 ? 30.0 : VideoRead.CustomSeconds;
        set
        {
            if (Math.Abs(Math.Clamp(value, 0.5, 600.0) - VideoCustomSeconds) < 1e-9) return;
            var v = VideoWrite;
            v.CustomSeconds = Math.Clamp(value, 0.5, 600.0);
            v.SecondsPerLeg = ResolveVideoSeconds(v.SpeedPreset, v.CustomSeconds);
            this.RaisePropertyChanged();
            MarkDirty();
        }
    }

    public bool VideoConstantRate
    {
        get => VideoRead.ConstantRate;
        set { if (value == VideoConstantRate) return; VideoWrite.ConstantRate = value; this.RaisePropertyChanged(); MarkDirty(); }
    }

    public bool VideoReverse
    {
        get => VideoRead.Reverse;
        set { if (value == VideoReverse) return; VideoWrite.Reverse = value; this.RaisePropertyChanged(); MarkDirty(); }
    }

    public bool VideoThemeFadeEnabled
    {
        get => VideoRead.ThemeFadeEnabled;
        set { if (value == VideoThemeFadeEnabled) return; VideoWrite.ThemeFadeEnabled = value; this.RaisePropertyChanged(); MarkDirty(); }
    }

    public int VideoThemesPerLeg
    {
        get => Math.Clamp(VideoRead.ThemesPerLeg, 1, 12);
        set { if (Math.Clamp(value, 1, 12) == VideoThemesPerLeg) return; VideoWrite.ThemesPerLeg = Math.Clamp(value, 1, 12); this.RaisePropertyChanged(); MarkDirty(); }
    }

    /// <summary>#434 — generate a fresh random colour theme for every theme slot
    /// instead of rotating named library themes.</summary>
    public bool RandomizeThemes
    {
        get => _randomizeThemes;
        set { this.RaiseAndSetIfChanged(ref _randomizeThemes, value); MarkDirty(); }
    }

    /// <summary>#434 — when <see cref="RandomizeThemes"/> is on: artful (off,
    /// default) vs experimental (on, wilder) generator mode.</summary>
    public bool RandomizeThemesExperimental
    {
        get => _randomizeThemesExperimental;
        set { this.RaiseAndSetIfChanged(ref _randomizeThemesExperimental, value); MarkDirty(); }
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set => this.RaiseAndSetIfChanged(ref _isDirty, value);
    }

    public bool TimingEnabled => !_audioReactive;
    public bool TimingNoteVisible => _audioReactive;

    public ReactiveCommand<Unit, Unit> OkCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }
    public ReactiveCommand<Unit, Unit> ShowAudioDialogCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteCommand { get; }
    public ReactiveCommand<Unit, Unit> ImportCommand { get; }
    public ReactiveCommand<Unit, Unit> ExportCommand { get; }
    public ReactiveCommand<Unit, Unit> StartCommand { get; }

    /// <summary>Raised when the user clicks the Audio… button. The host
    /// decides which audio dialog to open.</summary>
    public event EventHandler? ShowAudioDialogRequested;

    /// <summary>Raised when the user clicks Import… The host shows a file
    /// picker and calls back into <see cref="ApplyImportedConfig"/>.</summary>
    public event EventHandler? ImportRequested;

    /// <summary>Raised when the user clicks Export… The host shows a file
    /// picker and calls <see cref="SlideshowConfigLibrary.Export"/>.</summary>
    public event EventHandler? ExportRequested;

    /// <summary>Raised when the unified Start path needs the unsaved-prompt
    /// (Start-or-Save). Host shows the prompt and either calls
    /// <see cref="ProceedToStart"/> or focuses the Name combo via
    /// <see cref="RequestNameFocus"/>.</summary>
    public event EventHandler? UnsavedStartPrompt;

    /// <summary>Raised when the host should focus the Name combo (Save path
    /// after the unsaved-prompt).</summary>
    public event EventHandler? NameFocusRequested;

    private void RequestStart()
    {
        Commit();
        if (IsDirty && IsLibraryMode)
            UnsavedStartPrompt?.Invoke(this, EventArgs.Empty);
        else
            ProceedToStart();
    }

    /// <summary>Called by the host after a confirmed Start dispatch.</summary>
    public void ProceedToStart()
    {
        _startRequested = true;
        StartRequestedRaised?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Fires after <see cref="ProceedToStart"/>. The host listens to
    /// close the dialog and route to the slideshow engine.</summary>
    public event EventHandler? StartRequestedRaised;

    public void RequestNameFocus() => NameFocusRequested?.Invoke(this, EventArgs.Empty);

    private void SaveActive()
    {
        if (_file == null) return;
        Commit();
        if (Result == null) return;
        SlideshowConfigLibrary.Upsert(_file, Result);
        RefreshNameList();
        IsDirty = false;
    }

    private void DeleteActive()
    {
        if (_file == null) return;
        if (SlideshowConfigLibrary.Delete(_file, _activeName))
        {
            _working = SlideshowConfigLibrary.GetActive(_file);
            _initializing = true;
            _activeName = _file.ActiveName;
            LoadWorkingIntoBindings();
            _initializing = false;
            RefreshNameList();
            this.RaisePropertyChanged(nameof(ActiveName));
            IsDirty = false;
        }
    }

    /// <summary>Host calls this after the user picks a file in the Import
    /// dialog. The VM refreshes the Name list and switches to the imported
    /// preset.</summary>
    public void ApplyImportedConfig(string? importedName)
    {
        if (_file == null || string.IsNullOrWhiteSpace(importedName)) return;
        _working = SlideshowConfigLibrary.GetActive(_file);
        _initializing = true;
        _activeName = _file.ActiveName;
        LoadWorkingIntoBindings();
        _initializing = false;
        RefreshNameList();
        this.RaisePropertyChanged(nameof(ActiveName));
        IsDirty = false;
    }

    private void Commit()
    {
        AudioReactiveResult = _audioReactive;
        _working.Name = string.IsNullOrWhiteSpace(_activeName) ? "Default" : _activeName;
        _working.Type = _type;
        _working.Timing.UseExtremeRegions = _useExtremeRegions;
        _working.Timing.TotalDisplayMsPerRegion = _totalDisplaySec * 1000;
        _working.Timing.ColorThemeFadeMs = _themeFadeMs;
        _working.Timing.RegionFadeMs = _regionFadeMs;
        _working.Timing.FadeSteps = _fadeSteps;
        _working.Timing.RandomSeed = _randomSeed;
        _working.Timing.UseRegionWatermark = _useRegionWatermark;
        _working.Timing.RandomizeThemes = _randomizeThemes;
        _working.Timing.RandomizeThemesExperimental = _randomizeThemesExperimental;
        _working.AudioReactive = _audioReactive;

        _working.IncludedRegions = AvailableRegions.Where(i => i.IsChecked).Select(i => i.Name).ToList();
        _working.IncludedColorThemes = AvailableThemes.Where(i => i.IsChecked).Select(i => i.Name).ToList();
        _working.FilterFractalTypes = AvailableFractalTypes.Where(i => i.IsChecked).Select(i => i.Name).ToList();
        _working.FilterQualityPresets = AvailableQualityPresets.Where(i => i.IsChecked).Select(i => i.Name).ToList();
        _working.IncludedAnimations = AvailableAnimations.Where(i => i.IsChecked).Select(i => i.Name).ToList();
        _working.RandomizeAnimationsByFractalType = _randomizeAnimByType;
        _working.EnableAnimations = _enableAnimations;
        _working.AutoConstantDrift = _autoConstantDrift;
        _working.VaryConstantStart = _varyConstantStart;
        _working.VaryConstantSpeed = _varyConstantSpeed;
        _working.KenBurnsOnHold = _kenBurnsOnHold;
        _working.SweepParamsOnHold = _sweepParamsOnHold;
        _working.VideoMotion = (VideoMotionMode)_videoMotionIndex;
        _working.VideoOrbitDegrees = (double)_videoOrbitDegrees;

        _working.AdaptiveSweep.Enabled = _sweepEnabled;
        _working.AdaptiveSweep.Start = _sweepStart;
        _working.AdaptiveSweep.End = _sweepEnd;
        _working.AdaptiveSweep.Mode = _sweepMode;
        _working.AdaptiveSweep.Loop = _sweepLoop;
        _working.AdaptiveSweep.BeatFraction = _sweepBeatFraction;

        _working.PostFx.Enabled = _postFxEnabled;
        _working.PostFx.Values ??= new Dictionary<string, double>();
        _working.PostFx.Values[PostFxKeyBrightness] = _postFxBrightness;
        _working.PostFx.Values[PostFxKeyContrast] = _postFxContrast;
        _working.PostFx.Values[PostFxKeyAdaptive] = _postFxAdaptive;

        Result = _working.Clone();
    }

    private void LoadWorkingIntoBindings()
    {
        _type = _working.Type;
        // #1545 — each saved slideshow carries its own Fractured Waves flag (Commit
        // writes it); switching presets left the toggle at its last state.
        _audioReactive = _working.AudioReactive;
        _useExtremeRegions = _working.Timing.UseExtremeRegions;
        _totalDisplaySec = Math.Clamp(_working.Timing.TotalDisplayMsPerRegion / 1000, 3, 600);
        _themeFadeMs = _working.Timing.ColorThemeFadeMs;
        _regionFadeMs = _working.Timing.RegionFadeMs;
        _fadeSteps = _working.Timing.FadeSteps;
        _randomSeed = _working.Timing.RandomSeed;
        _useRegionWatermark = _working.Timing.UseRegionWatermark;
        _randomizeThemes = _working.Timing.RandomizeThemes;
        _randomizeThemesExperimental = _working.Timing.RandomizeThemesExperimental;
        _sweepEnabled = _working.AdaptiveSweep.Enabled;
        _sweepStart = Math.Clamp(_working.AdaptiveSweep.Start, 0, 100);
        _sweepEnd = Math.Clamp(_working.AdaptiveSweep.End, 0, 100);
        _sweepMode = _working.AdaptiveSweep.Mode;
        _sweepLoop = _working.AdaptiveSweep.Loop;
        _sweepBeatFraction = Math.Clamp(
            _working.AdaptiveSweep.BeatFraction > 0 ? _working.AdaptiveSweep.BeatFraction : 1.0,
            0.0625, 32.0);
        _postFxEnabled = _working.PostFx.Enabled;
        var pv = _working.PostFx.Values;
        _postFxBrightness = pv != null && pv.TryGetValue(PostFxKeyBrightness, out var br) ? br : 100.0;
        _postFxContrast = pv != null && pv.TryGetValue(PostFxKeyContrast, out var co) ? co : 100.0;
        _postFxAdaptive = pv != null && pv.TryGetValue(PostFxKeyAdaptive, out var ad) ? ad : 0.0;
        _randomizeAnimByType = _working.RandomizeAnimationsByFractalType;
        _enableAnimations = _working.EnableAnimations;
        _autoConstantDrift = _working.AutoConstantDrift;
        _varyConstantStart = _working.VaryConstantStart;
        _varyConstantSpeed = _working.VaryConstantSpeed;
        _kenBurnsOnHold = _working.KenBurnsOnHold;
        _sweepParamsOnHold = _working.SweepParamsOnHold;
        _videoMotionIndex = (int)_working.VideoMotion;
        _videoOrbitDegrees = (decimal)_working.VideoOrbitDegrees;

        // Refresh per-config filter checkmarks. CheckableItem.IsChecked fires
        // Owner.OnFilterItemChanged → MarkDirty, which is guarded by
        // _initializing so the reload itself doesn't dirty the working copy.
        foreach (var item in AvailableRegions)
            item.IsChecked = _working.IncludedRegions.Contains(item.Name);
        foreach (var item in AvailableThemes)
            item.IsChecked = _working.IncludedColorThemes.Contains(item.Name);
        foreach (var item in AvailableFractalTypes)
            item.IsChecked = _working.FilterFractalTypes.Contains(item.Name);
        foreach (var item in AvailableQualityPresets)
            item.IsChecked = _working.FilterQualityPresets.Contains(item.Name);
        foreach (var item in AvailableAnimations)
            item.IsChecked = _working.IncludedAnimations.Contains(item.Name);

        this.RaisePropertyChanged(nameof(Type));
        this.RaisePropertyChanged(nameof(AudioReactive));
        this.RaisePropertyChanged(nameof(TimingEnabled));
        this.RaisePropertyChanged(nameof(TimingNoteVisible));
        this.RaisePropertyChanged(nameof(IsVideo));
        this.RaisePropertyChanged(nameof(IsAnimation));
        this.RaisePropertyChanged(nameof(ShowEnableAnimationsToggle));
        this.RaisePropertyChanged(nameof(EnableAnimations));
        this.RaisePropertyChanged(nameof(AnimationsExpanded));
        this.RaisePropertyChanged(nameof(AutoConstantDrift));
        this.RaisePropertyChanged(nameof(ShowAutoConstantDriftToggle));
        this.RaisePropertyChanged(nameof(VaryConstantStart));
        this.RaisePropertyChanged(nameof(VaryConstantSpeed));
        this.RaisePropertyChanged(nameof(ShowConstantDriftVarianceToggles));
        this.RaisePropertyChanged(nameof(KenBurnsOnHold));
        this.RaisePropertyChanged(nameof(ShowKenBurnsOnHoldToggle));
        this.RaisePropertyChanged(nameof(SweepParamsOnHold));
        this.RaisePropertyChanged(nameof(VideoMotionIndex));
        this.RaisePropertyChanged(nameof(VideoOrbitDegrees));
        this.RaisePropertyChanged(nameof(RandomizeAnimationsByFractalType));
        this.RaisePropertyChanged(nameof(UseExtremeRegions));
        this.RaisePropertyChanged(nameof(TotalDisplaySec));
        this.RaisePropertyChanged(nameof(ThemeFadeMs));
        this.RaisePropertyChanged(nameof(RegionFadeMs));
        this.RaisePropertyChanged(nameof(FadeSteps));
        this.RaisePropertyChanged(nameof(RandomSeed));
        this.RaisePropertyChanged(nameof(UseRegionWatermark));
        foreach (var n in s_videoMotionProps) this.RaisePropertyChanged(n);   // #2081
        this.RaisePropertyChanged(nameof(RandomizeThemes));
        this.RaisePropertyChanged(nameof(RandomizeThemesExperimental));
        this.RaisePropertyChanged(nameof(AdaptiveSweepEnabled));
        this.RaisePropertyChanged(nameof(AdaptiveSweepStart));
        this.RaisePropertyChanged(nameof(AdaptiveSweepEnd));
        this.RaisePropertyChanged(nameof(AdaptiveSweepMode_));
        this.RaisePropertyChanged(nameof(AdaptiveSweepLoop));
        this.RaisePropertyChanged(nameof(AdaptiveSweepBeatFraction));
        this.RaisePropertyChanged(nameof(AdaptiveSweepBeatFractionLabel));
        this.RaisePropertyChanged(nameof(PostFxEnabled));
        this.RaisePropertyChanged(nameof(PostFxBrightness));
        this.RaisePropertyChanged(nameof(PostFxContrast));
        this.RaisePropertyChanged(nameof(PostFxAdaptive));
    }

    private void RefreshNameList()
    {
        if (_file == null) return;
        _refreshing = true;
        try
        {
            SavedConfigNames.Clear();
            foreach (var c in _file.Configs) SavedConfigNames.Add(c.Name);
        }
        finally
        {
            _refreshing = false;
        }
        // Re-raise so the bound ComboBox.SelectedItem picks the active entry
        // after the list was rebuilt (the suppressed setter skipped any
        // transient SelectedItem=null during Clear()).
        this.RaisePropertyChanged(nameof(ActiveName));
    }

    private void MarkDirty()
    {
        if (_initializing) return;
        IsDirty = true;
    }
}
