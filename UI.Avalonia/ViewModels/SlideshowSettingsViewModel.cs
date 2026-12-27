// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reactive;
using FracturingFog.Audio;
using FracturingFog.Models;
using FracturingFog.Slideshow;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>The Slideshow form's set-up steps (#2082).</summary>
public enum SlideshowStep
{
    What = 0,
    Pacing = 1,
    Motion = 2,
    Look = 3,
    Output = 4,
}

/// <summary>Where a reopened Slideshow form picks up after the Fractured Waves
/// hand-off (#2082): the unsaved working copy, whether it was dirty, and the step.</summary>
public sealed record SlideshowFormResume(SlideshowConfig Working, bool Dirty, SlideshowStep Step);

/// <summary>
/// One choice in a single-choice group on the Slideshow form (type cards, set-up
/// steps, motion / speed / direction / region / theme chips). Bound to a
/// RadioButton: clicking it picks it; the view model clears the others, so a
/// chip is never unchecked by clicking it again.
/// </summary>
public sealed class SlideshowChoice : ReactiveObject
{
    private readonly Action<int> _pick;
    private bool _isChecked;
    private string _summary = string.Empty;
    private bool _isVisible = true;

    public SlideshowChoice(int index, string label, string detail, string glyph, Action<int> pick, string? tip = null)
    {
        Index = index;
        Label = label;
        Detail = detail;
        Glyph = glyph;
        Tip = tip ?? detail;
        _pick = pick;
    }

    public int Index { get; }
    public string Label { get; }
    public string Detail { get; }
    public string Glyph { get; }
    public string Tip { get; }

    public bool IsChecked
    {
        get => _isChecked;
        set { if (value && !_isChecked) _pick(Index); }
    }

    /// <summary>Right-hand summary on a set-up step ("12 regions", "timer").</summary>
    public string Summary { get => _summary; set => this.RaiseAndSetIfChanged(ref _summary, value); }

    public bool IsVisible { get => _isVisible; set => this.RaiseAndSetIfChanged(ref _isVisible, value); }

    internal void Sync(bool on) => this.RaiseAndSetIfChanged(ref _isChecked, on, nameof(IsChecked));
}

/// <summary>A fractal-type category chip (#2057 categories): on = every type in
/// it is in the filter, partial = some are.</summary>
public sealed class SlideshowCategoryChip : ReactiveObject
{
    private readonly Action<SlideshowCategoryChip, bool> _set;
    private bool _isChecked;
    private bool _isPartial;

    public SlideshowCategoryChip(FractalTypeCategory category, IReadOnlyList<string> typeNames, Action<SlideshowCategoryChip, bool> set)
    {
        Category = category;
        TypeNames = typeNames;
        Label = FractalTypeCatalog.CategoryLabel(category);
        _set = set;
    }

    public FractalTypeCategory Category { get; }
    public IReadOnlyList<string> TypeNames { get; }
    public string Label { get; }
    public string Tip => $"{Label}: {TypeNames.Count} fractal types. Click to allow or clear them all; pick single types under Individual types.";

    public bool IsChecked
    {
        get => _isChecked;
        set { if (value != _isChecked) _set(this, value); }
    }

    public bool IsPartial { get => _isPartial; private set => this.RaiseAndSetIfChanged(ref _isPartial, value); }

    internal void Sync(bool on, bool partial)
    {
        this.RaiseAndSetIfChanged(ref _isChecked, on, nameof(IsChecked));
        IsPartial = partial;
    }
}

/// <summary>One region in the Up next strip.</summary>
public sealed class SlideshowUpNextItem : ReactiveObject
{
    private global::Avalonia.Media.IImage? _thumbnail;

    public SlideshowUpNextItem(int position, string name, string typeLabel, string color)
    {
        Position = position;
        Name = name;
        TypeLabel = typeLabel;
        Color = color;
        ColorBrush = global::Avalonia.Media.SolidColorBrush.Parse(color);
    }

    public int Position { get; }
    public string Name { get; }
    public string TypeLabel { get; }
    /// <summary>Category colour of the region's fractal type (placeholder behind the thumbnail).</summary>
    public string Color { get; }
    public global::Avalonia.Media.IBrush ColorBrush { get; }
    public string Tip => $"{Position}. {Name}" + (TypeLabel.Length > 0 ? $" ({TypeLabel})" : "");

    /// <summary>The cached region thumbnail once it has loaded.</summary>
    public global::Avalonia.Media.IImage? Thumbnail { get => _thumbnail; set => this.RaiseAndSetIfChanged(ref _thumbnail, value); }
}

/// <summary>
/// View model for <see cref="Views.SlideshowSettingsView"/> — the Slideshow form
/// (#2082, UI redesign board 26). The type (Image / Video / Animation) drives the
/// set-up steps (What plays · Pacing · Motion · Look · Output; Motion only for
/// Video); pacing is a timer OR the music; "Up next" previews the real playlist
/// (the shared <see cref="SlideshowPlaylist"/> filter + shuffle the engines use).
/// Wraps a working copy of the active <see cref="SlideshowConfig"/> from the
/// <see cref="SlideshowConfigFile"/> library; Save persists, Start plays the
/// working copy, closing discards. No nested dialogs: Fractured Waves is a
/// hand-off (the form closes, Fractured Waves opens, the form comes back).
/// </summary>
public sealed class SlideshowSettingsViewModel : ViewModelBase
{
    // ── Library + working copy ──────────────────────────────────────────

    private readonly SlideshowConfigFile _file;
    private SlideshowConfig _working;
    private string _activeName = "Default";
    private bool _isDirty;
    private bool _initializing;
    private bool _refreshing;
    private bool _startRequested;

    // ── Bound mirrors of the working copy ───────────────────────────────

    private SlideshowType _type;
    private bool _audioReactive;
    private int _totalDisplaySec;
    private int _themeFadeMs;
    private int _regionFadeMs;
    private int _fadeSteps;
    private int _randomSeed;
    private bool _useRegionWatermark;
    private bool _randomizeThemesExperimental;
    private SlideshowRegionPick _regionPick;
    private SlideshowThemePick _themePick;
    private bool _onlyTheseAnimations;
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
    private int _videoMotionIndex;
    private decimal _videoOrbitDegrees;

    private const string PostFxKeyBrightness = "brightness";
    private const string PostFxKeyContrast   = "contrast";
    private const string PostFxKeyAdaptive   = "adaptive";

    /// <summary>Regions shown in the Up next strip.</summary>
    public const int UpNextCount = 12;

    public SlideshowSettingsViewModel(SlideshowConfigFile file, bool audioReactive, SlideshowFormResume? resume = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        _initializing = true;
        _file = file;

        SavedConfigNames = new ObservableCollection<string>(file.Configs.Select(c => c.Name));
        _activeName = string.IsNullOrWhiteSpace(file.ActiveName) ? "Default" : file.ActiveName;
        _working = SlideshowConfigLibrary.GetActive(file);
        if (resume != null)
        {
            _working = resume.Working.Clone();
            _activeName = string.IsNullOrWhiteSpace(_working.Name) ? _activeName : _working.Name;
        }

        TypeCards = new[]
        {
            new SlideshowChoice(0, "Image", "Still frames with fades between regions", "▢", i => Type = (SlideshowType)i),
            new SlideshowChoice(1, "Video", "Each region is a zoom, fly-in or Ken-Burns leg", "▶", i => Type = (SlideshowType)i),
            new SlideshowChoice(2, "Animation", "Each region plays an animation", "↻", i => Type = (SlideshowType)i),
        };
        Steps = new[]
        {
            new SlideshowChoice((int)SlideshowStep.What, "What plays", "Regions, fractal types, colour themes, quality and animations", "◧", i => SelectedStep = (SlideshowStep)i),
            new SlideshowChoice((int)SlideshowStep.Pacing, "Pacing", "On a timer or following the music", "⏱", i => SelectedStep = (SlideshowStep)i),
            new SlideshowChoice((int)SlideshowStep.Motion, "Motion", "How each video leg moves", "↗", i => SelectedStep = (SlideshowStep)i),
            new SlideshowChoice((int)SlideshowStep.Look, "Look", "Post-FX snapshot, adaptive sweep, watermark", "◐", i => SelectedStep = (SlideshowStep)i),
            new SlideshowChoice((int)SlideshowStep.Output, "Output", "The shared Output profile (recording)", "⤓", i => SelectedStep = (SlideshowStep)i),
        };
        RegionPickChips = new[]
        {
            new SlideshowChoice(0, "All matching", "Every region the fractal-type and quality filters allow.", "", i => RegionPick = (SlideshowRegionPick)i),
            new SlideshowChoice(1, "Hand-picked", "Only the regions you tick below. None ticked = nothing plays.", "", i => RegionPick = (SlideshowRegionPick)i),
            new SlideshowChoice(2, "Favourites", "The regions starred in the Library (taken when you Save or Start).", "", i => RegionPick = (SlideshowRegionPick)i),
        };
        ThemePickChips = new[]
        {
            new SlideshowChoice(0, "Any theme", "Any library theme that suits each region's zoom.", "", i => ThemePick = (SlideshowThemePick)i),
            new SlideshowChoice(1, "Region's own", "Each region's curated themes (Region editor); a region without any uses any theme.", "", i => ThemePick = (SlideshowThemePick)i),
            new SlideshowChoice(2, "Random each region", "A freshly generated random theme every time.", "", i => ThemePick = (SlideshowThemePick)i),
            new SlideshowChoice(3, "Picked list", "Only the themes you tick below.", "", i => ThemePick = (SlideshowThemePick)i),
        };
        MotionChips = VideoMotionChoices.Select((label, i) => new SlideshowChoice(i, label, MotionTips[i], "", k => VideoMotionIndex = k)).ToArray();
        SpeedChips = new[]
        {
            new SlideshowChoice(0, $"Slow {VideoLegSpeed.Slow:0} s", "Each leg takes 15 seconds.", "", i => VideoSpeedPreset = VideoLegSpeed.Names[i]),
            new SlideshowChoice(1, $"Medium {VideoLegSpeed.Medium:0} s", "Each leg takes 8 seconds.", "", i => VideoSpeedPreset = VideoLegSpeed.Names[i]),
            new SlideshowChoice(2, $"Fast {VideoLegSpeed.Fast:0} s", "Each leg takes 4 seconds.", "", i => VideoSpeedPreset = VideoLegSpeed.Names[i]),
            new SlideshowChoice(3, "Custom", "Type the seconds per leg.", "", i => VideoSpeedPreset = VideoLegSpeed.Names[i]),
        };
        SweepDirectionChips = new[]
        {
            new SlideshowChoice(0, "Forward", "Start → End over the leg.", "", i => AdaptiveSweepMode_ = (FracturingFog.Models.AdaptiveSweepMode)i),
            new SlideshowChoice(1, "Reverse", "End → Start over the leg.", "", i => AdaptiveSweepMode_ = (FracturingFog.Models.AdaptiveSweepMode)i),
            new SlideshowChoice(2, "Ping-Pong", "Start → End → Start over the leg.", "", i => AdaptiveSweepMode_ = (FracturingFog.Models.AdaptiveSweepMode)i),
        };

        _previewSeed = Random.Shared.Next(1, int.MaxValue);
        LoadWorkingIntoBindings();
        // The host seeds the toggle from the active preset (#1545); a resumed form keeps its own.
        if (resume == null) _audioReactive = audioReactive;
        _listening = UsesMusic;

        OkCommand = ReactiveCommand.Create(() => { Commit(); });
        CancelCommand = ReactiveCommand.Create(() => { });
        SaveCommand = ReactiveCommand.Create(SaveActive);
        DeleteCommand = ReactiveCommand.Create(DeleteActive);
        ImportCommand = ReactiveCommand.Create(() => ImportRequested?.Invoke(this, EventArgs.Empty));
        ExportCommand = ReactiveCommand.Create(() => ExportRequested?.Invoke(this, EventArgs.Empty));
        StartCommand = ReactiveCommand.Create(RequestStart, this.WhenAnyValue(x => x.CanStart));
        CapturePostFxCommand = ReactiveCommand.Create(() => CapturePostFxRequested?.Invoke(this, EventArgs.Empty));
        ShuffleAgainCommand = ReactiveCommand.Create(ShuffleAgain);
        OpenFracturedWavesCommand = ReactiveCommand.Create(OpenFracturedWaves);
        SelectAllShownRegionsCommand = ReactiveCommand.Create(() => SetShown(FilteredRegions, true));
        ClearRegionsCommand = ReactiveCommand.Create(() => SetAll(AvailableRegions, false));
        SelectAllShownThemesCommand = ReactiveCommand.Create(() => SetShown(FilteredThemes, true));
        ClearThemesCommand = ReactiveCommand.Create(() => SetAll(AvailableThemes, false));
        ClearTypesCommand = ReactiveCommand.Create(() => SetAll(AvailableFractalTypes, false));

        if (resume != null)
        {
            _selectedStep = resume.Step;
            RaiseStepDependents();   // the rail highlights the resumed step, not What plays
            IsDirty = resume.Dirty;
        }
        _initializing = false;
        RebuildUniverse();
    }

    // ── Presets ─────────────────────────────────────────────────────────

    public ObservableCollection<string> SavedConfigNames { get; }

    /// <summary>Active preset name. Picking an existing name loads that preset;
    /// a typed new name only renames the working copy (Save stores it under the
    /// new name). Silent while the name list is rebuilt.</summary>
    public string ActiveName
    {
        get => _activeName;
        set
        {
            if (_refreshing) return;
            value ??= string.Empty;
            if (string.Equals(_activeName, value, StringComparison.Ordinal)) return;
            this.RaiseAndSetIfChanged(ref _activeName, value);
            if (string.IsNullOrWhiteSpace(value)) return;

            bool isExisting = _file.Configs.Any(c => string.Equals(c.Name, value, StringComparison.OrdinalIgnoreCase));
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
            RebuildUniverse();
        }
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set => this.RaiseAndSetIfChanged(ref _isDirty, value);
    }

    /// <summary>Kept for the view's library controls (always a real library since #2082).</summary>
    public bool IsLibraryMode => true;

    // ── Type cards + set-up steps ───────────────────────────────────────

    public IReadOnlyList<SlideshowChoice> TypeCards { get; }
    public IReadOnlyList<SlideshowChoice> Steps { get; }

    /// <summary>Enum values (older bindings / tests).</summary>
    public IReadOnlyList<SlideshowType> AllSlideshowTypes { get; } =
        new[] { SlideshowType.Image, SlideshowType.Video, SlideshowType.Animation };

    public SlideshowType Type
    {
        get => _type;
        set
        {
            if (_type == value) return;
            this.RaiseAndSetIfChanged(ref _type, value);
            RaiseTypeDependents();
            if (!_initializing) RebuildUniverse();
            MarkDirty();
        }
    }

    public bool IsImage => _type == SlideshowType.Image;
    public bool IsVideo => _type == SlideshowType.Video;
    public bool IsAnimation => _type == SlideshowType.Animation;

    private SlideshowStep _selectedStep = SlideshowStep.What;

    /// <summary>The step whose page is shown. Motion exists only for Video; a
    /// hidden step falls back to What plays.</summary>
    public SlideshowStep SelectedStep
    {
        get => _selectedStep == SlideshowStep.Motion && !IsVideo ? SlideshowStep.What : _selectedStep;
        set
        {
            if (_selectedStep == value) return;
            _selectedStep = value;
            RaiseStepDependents();
        }
    }

    public bool IsStepWhat => SelectedStep == SlideshowStep.What;
    public bool IsStepPacing => SelectedStep == SlideshowStep.Pacing;
    public bool IsStepMotion => SelectedStep == SlideshowStep.Motion;
    public bool IsStepLook => SelectedStep == SlideshowStep.Look;
    public bool IsStepOutput => SelectedStep == SlideshowStep.Output;

    public string StepTitle => SelectedStep switch
    {
        SlideshowStep.Pacing => "Pacing",
        SlideshowStep.Motion => "Motion (Video)",
        SlideshowStep.Look => "Look",
        SlideshowStep.Output => "Output",
        _ => "What plays",
    };

    // ── What plays: regions ─────────────────────────────────────────────

    public IReadOnlyList<SlideshowChoice> RegionPickChips { get; }

    public SlideshowRegionPick RegionPick
    {
        get => _regionPick;
        set
        {
            if (_regionPick == value) return;
            this.RaiseAndSetIfChanged(ref _regionPick, value);
            this.RaisePropertyChanged(nameof(IsHandPicked));
            this.RaisePropertyChanged(nameof(IsFavourites));
            MarkDirty();
        }
    }

    public bool IsHandPicked => _regionPick == SlideshowRegionPick.HandPicked;
    public bool IsFavourites => _regionPick == SlideshowRegionPick.Favourites;

    /// <summary>Region names starred in the Library. Host / tests may replace it;
    /// default reads the #2071 Library favourites.</summary>
    public Func<IReadOnlyCollection<string>> FavouriteRegions { get; set; } = LibraryFavouriteRegions;

    private static IReadOnlyCollection<string> LibraryFavouriteRegions()
    {
        string prefix = LibraryFavourites.Key(FracturingFog.Abstractions.Assets.AssetKind.Region, string.Empty);
        return LibraryFavourites.Load()
            .Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(k => k[prefix.Length..])
            .ToList();
    }

    private string _regionCountText = string.Empty;
    public string RegionCountText { get => _regionCountText; private set => this.RaiseAndSetIfChanged(ref _regionCountText, value); }

    private string _favouritesText = string.Empty;
    public string FavouritesText { get => _favouritesText; private set => this.RaiseAndSetIfChanged(ref _favouritesText, value); }

    /// <summary>Available regions for the hand-pick list (checkable).</summary>
    public ObservableCollection<CheckableItem> AvailableRegions { get; } = new();
    public ObservableCollection<CheckableItem> FilteredRegions { get; } = new();

    private string _regionFilterText = string.Empty;
    public string RegionFilterText
    {
        get => _regionFilterText;
        set { this.RaiseAndSetIfChanged(ref _regionFilterText, value ?? string.Empty); RebuildFilteredView(AvailableRegions, FilteredRegions, _regionFilterText); }
    }

    public ReactiveCommand<Unit, Unit> SelectAllShownRegionsCommand { get; }
    public ReactiveCommand<Unit, Unit> ClearRegionsCommand { get; }

    // ── What plays: fractal types (#2057 categories) ────────────────────

    public ObservableCollection<SlideshowCategoryChip> TypeCategories { get; } = new();
    public ObservableCollection<CheckableItem> AvailableFractalTypes { get; } = new();
    public ObservableCollection<CheckableItem> FilteredFractalTypes { get; } = new();

    private string _fractalTypeFilterText = string.Empty;
    public string FractalTypeFilterText
    {
        get => _fractalTypeFilterText;
        set { this.RaiseAndSetIfChanged(ref _fractalTypeFilterText, value ?? string.Empty); RebuildFilteredView(AvailableFractalTypes, FilteredFractalTypes, _fractalTypeFilterText); }
    }

    public ReactiveCommand<Unit, Unit> ClearTypesCommand { get; }

    public string TypeFilterText
    {
        get
        {
            int n = AvailableFractalTypes.Count(i => i.IsChecked);
            return n == 0 ? "No type filter: every fractal type can play." : $"{n} fractal type{(n == 1 ? "" : "s")} allowed.";
        }
    }

    // ── What plays: colour themes ───────────────────────────────────────

    public IReadOnlyList<SlideshowChoice> ThemePickChips { get; }

    public SlideshowThemePick ThemePick
    {
        get => _themePick;
        set
        {
            if (_themePick == value) return;
            this.RaiseAndSetIfChanged(ref _themePick, value);
            this.RaisePropertyChanged(nameof(IsThemeRandom));
            this.RaisePropertyChanged(nameof(IsThemePicked));
            this.RaisePropertyChanged(nameof(IsThemeRegionOwn));
            this.RaisePropertyChanged(nameof(RandomizeThemes));
            MarkDirty();
        }
    }

    public bool IsThemeRandom => _themePick == SlideshowThemePick.Random;
    public bool IsThemePicked => _themePick == SlideshowThemePick.Picked;
    public bool IsThemeRegionOwn => _themePick == SlideshowThemePick.RegionOwn;

    /// <summary>#434 random theme generation (= the "Random each region" choice).</summary>
    public bool RandomizeThemes
    {
        get => IsThemeRandom;
        set { if (value) ThemePick = SlideshowThemePick.Random; else if (IsThemeRandom) ThemePick = SlideshowThemePick.Any; }
    }

    /// <summary>#434 — artful (off) vs experimental (on, wilder) random themes.</summary>
    public bool RandomizeThemesExperimental
    {
        get => _randomizeThemesExperimental;
        set { this.RaiseAndSetIfChanged(ref _randomizeThemesExperimental, value); MarkDirty(); }
    }

    public ObservableCollection<CheckableItem> AvailableThemes { get; } = new();
    public ObservableCollection<CheckableItem> FilteredThemes { get; } = new();

    private string _themeFilterText = string.Empty;
    public string ThemeFilterText
    {
        get => _themeFilterText;
        set { this.RaiseAndSetIfChanged(ref _themeFilterText, value ?? string.Empty); RebuildFilteredView(AvailableThemes, FilteredThemes, _themeFilterText); }
    }

    public ReactiveCommand<Unit, Unit> SelectAllShownThemesCommand { get; }
    public ReactiveCommand<Unit, Unit> ClearThemesCommand { get; }

    // ── What plays: quality ─────────────────────────────────────────────

    public ObservableCollection<CheckableItem> AvailableQualityPresets { get; } = new();

    // ── What plays: animations ──────────────────────────────────────────

    public ObservableCollection<CheckableItem> AvailableAnimations { get; } = new();

    /// <summary>Opt-in animations for Image / Video (Phase 5); Animation always animates.</summary>
    public bool EnableAnimations
    {
        get => _enableAnimations;
        set
        {
            this.RaiseAndSetIfChanged(ref _enableAnimations, value);
            this.RaisePropertyChanged(nameof(AnimationsActive));
            this.RaisePropertyChanged(nameof(ShowAutoConstantDriftToggle));
            this.RaisePropertyChanged(nameof(ShowConstantDriftVarianceToggles));
            MarkDirty();
        }
    }

    /// <summary>Animations are in play: always for Animation, or when Image / Video opted in.</summary>
    public bool AnimationsActive => IsAnimation || _enableAnimations;

    /// <summary>Show the "Enable animations" opt-in (Image / Video only).</summary>
    public bool ShowEnableAnimationsToggle => !IsAnimation;

    /// <summary>Ignore each region's attached animation and draw a random
    /// type-compatible one (Animation Roadmap Phase 4).</summary>
    public bool RandomizeAnimationsByFractalType
    {
        get => _randomizeAnimByType;
        set { this.RaiseAndSetIfChanged(ref _randomizeAnimByType, value); MarkDirty(); }
    }

    /// <summary>Restrict to the ticked animations. Off = every eligible one.</summary>
    public bool OnlyTheseAnimations
    {
        get => _onlyTheseAnimations;
        set { this.RaiseAndSetIfChanged(ref _onlyTheseAnimations, value); MarkDirty(); }
    }

    // ── Pacing ──────────────────────────────────────────────────────────

    /// <summary>Follow the music (Fractured Waves) instead of the timer.</summary>
    public bool AudioReactive
    {
        get => _audioReactive;
        set
        {
            if (_audioReactive == value) return;
            this.RaiseAndSetIfChanged(ref _audioReactive, value);
            this.RaisePropertyChanged(nameof(TimingEnabled));
            this.RaisePropertyChanged(nameof(IsTimer));
            this.RaisePropertyChanged(nameof(IsMusic));
            this.RaisePropertyChanged(nameof(UsesMusic));
            this.RaisePropertyChanged(nameof(UsesTimer));
            SyncListening();
            MarkDirty();
        }
    }

    public bool IsTimer { get => !_audioReactive; set { if (value) AudioReactive = false; } }
    public bool IsMusic { get => _audioReactive; set { if (value) AudioReactive = true; } }
    public bool TimingEnabled => !_audioReactive;

    /// <summary>#2403 — beats pace the Image and Animation slideshows only. A Video slideshow
    /// keeps its leg length, so the form does not offer the music there; the preset's choice
    /// is kept for when the type changes back.</summary>
    public bool UsesMusic => _audioReactive && !IsVideo;
    public bool UsesTimer => !UsesMusic;
    public bool CanFollowMusic => !IsVideo;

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

    /// <summary>Fixed RNG seed for a reproducible order (0 = random each run).</summary>
    public int RandomSeed
    {
        get => _randomSeed;
        set { this.RaiseAndSetIfChanged(ref _randomSeed, Math.Max(0, value)); MarkDirty(); }
    }

    // Music pacing lives in the shared Fractured Waves settings (AudioSettings),
    // not in the preset; the host writes it back on Save / Start / hand-off.
    private int _beatsPerRegion = 32;
    private int _beatsPerTheme = 8;
    private double _fadeBeatFraction = 0.75;
    private bool _audioPacingDirty;
    private AudioSourceKind _audioSource = AudioSourceKind.SystemLoopback;

    public int BeatsPerRegion
    {
        get => _beatsPerRegion;
        set { this.RaiseAndSetIfChanged(ref _beatsPerRegion, Math.Clamp(value, 1, 512)); AudioPacingChanged(); }
    }

    public int BeatsPerTheme
    {
        get => _beatsPerTheme;
        set { this.RaiseAndSetIfChanged(ref _beatsPerTheme, Math.Clamp(value, 1, 256)); AudioPacingChanged(); }
    }

    public double FadeBeatFraction
    {
        get => _fadeBeatFraction;
        set { this.RaiseAndSetIfChanged(ref _fadeBeatFraction, Math.Clamp(value, 0.05, 8.0)); AudioPacingChanged(); }
    }

    private void AudioPacingChanged()
    {
        if (_initializing) return;
        _audioPacingDirty = true;
        RefreshDerived();
    }

    /// <summary>Seed the music pacing from the Fractured Waves settings.</summary>
    public void AttachAudio(AudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        bool was = _initializing;
        _initializing = true;
        BeatsPerRegion = settings.BeatsPerRegion;
        BeatsPerTheme = settings.BeatsPerTheme;
        FadeBeatFraction = settings.FadeBeatFraction;
        _audioSource = settings.Source;
        _initializing = was;
        _audioPacingDirty = false;
        RefreshDerived();
    }

    /// <summary>Write the music pacing into <paramref name="target"/>.</summary>
    public void ApplyAudioPacing(AudioSettings target)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.BeatsPerRegion = _beatsPerRegion;
        target.BeatsPerTheme = _beatsPerTheme;
        target.FadeBeatFraction = _fadeBeatFraction;
    }

    /// <summary>Raised on Save, Start and the Fractured Waves hand-off when the
    /// music pacing changed; the host persists it with <see cref="ApplyAudioPacing"/>.</summary>
    public event EventHandler? AudioPacingCommitted;

    private void CommitAudioPacing()
    {
        if (!_audioPacingDirty) return;
        _audioPacingDirty = false;
        AudioPacingCommitted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised when the form starts / stops wanting live audio (Follow
    /// the music picked or cleared). The host starts capture for the mini analyzer.</summary>
    public event EventHandler<bool>? ListeningChanged;

    // The type and the preset change it too, not only the Pacing switch (#2403).
    private bool _listening;
    private void SyncListening()
    {
        if (_listening == UsesMusic) return;
        _listening = UsesMusic;
        ListeningChanged?.Invoke(this, _listening);
    }

    /// <summary>Live beat source for the mini analyzer (host-supplied).</summary>
    public Func<IBeatSource?>? LiveSource { get; set; }

    /// <summary>Whether capture is really running (host-supplied).</summary>
    public Func<bool>? IsCapturing { get; set; }

    private string _bpmText = "—";
    private string _listenText = string.Empty;
    private IReadOnlyList<double> _bandLevels = new double[5];
    private double? _level;
    private bool _isLive;

    public string BpmText { get => _bpmText; private set => this.RaiseAndSetIfChanged(ref _bpmText, value); }
    public string ListenText { get => _listenText; private set => this.RaiseAndSetIfChanged(ref _listenText, value); }
    public IReadOnlyList<double> BandLevels { get => _bandLevels; private set => this.RaiseAndSetIfChanged(ref _bandLevels, value); }
    public double? Level { get => _level; private set => this.RaiseAndSetIfChanged(ref _level, value); }
    public bool IsLive { get => _isLive; private set => this.RaiseAndSetIfChanged(ref _isLive, value); }

    /// <summary>Refresh the mini analyzer (host timer, ~20 Hz, Follow the music only).</summary>
    public void TickMeters()
    {
        if (!UsesMusic) return;
        IBeatSource? live;
        try { live = LiveSource?.Invoke(); } catch { live = null; }
        bool capturing;
        try { capturing = IsCapturing?.Invoke() ?? live is { IsActive: true }; } catch { capturing = false; }
        string source = AudioSettingsViewModel.SourceTitle(_audioSource);
        if (live is null || !live.IsActive || !capturing)
        {
            ListenText = live == null && LiveSource == null
                ? $"Uses {source}. The analyzer moves while the slideshow plays."
                : $"Audio capture is off ({source}).";
            BpmText = "—";
            Level = null;
            BandLevels = new double[5];
            IsLive = false;
            return;
        }
        IsLive = true;
        ListenText = $"Listening to {source}.";
        double bpm = live.EstimatedBpm;
        BpmText = bpm > 0 ? bpm.ToString("F0", CultureInfo.InvariantCulture) : "…";
        var e = live.CurrentEnergy;
        Level = e.Rms;
        BandLevels = new double[] { e.Bass, e.LowMid, e.Mid, e.HighMid, e.High };
    }

    /// <summary>Close this form and open Fractured Waves; the host reopens the
    /// form (with these edits) afterwards. No nested dialogs (#2082).</summary>
    public ReactiveCommand<Unit, Unit> OpenFracturedWavesCommand { get; }

    /// <summary>Raised by <see cref="OpenFracturedWavesCommand"/> after the working
    /// copy is committed; the view closes and the host does the hand-off.</summary>
    public event EventHandler? FracturedWavesRequested;

    /// <summary>True when the form closed for the Fractured Waves hand-off.</summary>
    public bool FracturedWavesHandOff { get; private set; }

    /// <summary>How to reopen the form after the hand-off.</summary>
    public SlideshowFormResume? Resume { get; private set; }

    private void OpenFracturedWaves()
    {
        bool dirty = IsDirty;
        Commit();
        CommitAudioPacing();
        FracturedWavesHandOff = true;
        Resume = new SlideshowFormResume(Result!.Clone(), dirty, SelectedStep);
        FracturedWavesRequested?.Invoke(this, EventArgs.Empty);
    }

    // ── Motion (Video) ──────────────────────────────────────────────────

    /// <summary>Motion override choices, in <see cref="VideoMotionPlan.FormModes"/> order.</summary>
    public IReadOnlyList<string> VideoMotionChoices { get; } = new[]
    {
        "Auto (per fractal family)",
        "Zoom (3D: camera fly-in)",
        "Hold (static frame)",
        "Ken-Burns",
        "Sweep (Logistic / Acid Warp / Billiard Rays)",
        "Julia morph (saved paths)",   // #1438
    };

    private static readonly string[] MotionTips =
    {
        "Per fractal family: 2D plane zoom, 3D camera fly-in, non-spatial hold (with the hold toggles below).",
        "Every leg zooms; 3D families fly the camera in. Non-spatial regions become Ken-Burns.",
        "Every leg holds a static frame.",
        "Every leg pans and gently zooms the frame in image space.",
        "Logistic scrolls its r-window, Acid Warp morphs its flow, Billiard Rays draws its rays one after another; other regions become Ken-Burns.",
        "Each leg flies through the layers of a region's saved Julia morph path and slows down at every one. Plays only regions saved with a path (Discover ▸ Julia morph ▸ Save).",
    };

    private static readonly string[] MotionShort = { "Auto", "Zoom", "Hold", "Ken-Burns", "Sweep", "Julia morph" };

    public IReadOnlyList<SlideshowChoice> MotionChips { get; }
    public IReadOnlyList<SlideshowChoice> SpeedChips { get; }

    public int VideoMotionIndex
    {
        get => _videoMotionIndex;
        set
        {
            bool wasMorph = IsMorphMotion;
            this.RaiseAndSetIfChanged(ref _videoMotionIndex, Math.Clamp(value, 0, VideoMotionChoices.Count - 1));
            if (!_initializing && wasMorph != IsMorphMotion) RebuildUniverse();   // #1438 — its own region pool
            MarkDirty();
        }
    }

    private bool IsMorphMotion => VideoMotionPlan.FormModes[_videoMotionIndex] == VideoMotionMode.JuliaMorph;

    /// <summary>3D camera legs: swing the camera azimuth this many degrees (0 = off).</summary>
    public decimal VideoOrbitDegrees
    {
        get => _videoOrbitDegrees;
        set { this.RaiseAndSetIfChanged(ref _videoOrbitDegrees, value); MarkDirty(); }
    }

    private static readonly VideoSettingsConfig s_defaultVideo = new();
    private static readonly string[] s_videoMotionProps =
    {
        nameof(VideoSpeedPreset), nameof(IsCustomVideoSpeed), nameof(VideoCustomSeconds),
        nameof(VideoConstantRate), nameof(VideoReverse), nameof(VideoThemeFadeEnabled), nameof(VideoThemesPerLeg),
    };

    private VideoSettingsConfig VideoRead => _working.Video ?? s_defaultVideo;
    private VideoSettingsConfig VideoWrite => _working.Video ??= new VideoSettingsConfig();

    public IReadOnlyList<string> VideoSpeedPresets => VideoLegSpeed.Names;

    /// <summary>Seconds per leg for a speed preset: Slow 15 / Medium 8 / Fast 4
    /// (the Video Zoom form's speeds since #2082) or Custom.</summary>
    public static double ResolveVideoSeconds(string? preset, double customSeconds)
        => VideoLegSpeed.SecondsFor(preset, customSeconds);

    public string VideoSpeedPreset
    {
        get => string.IsNullOrWhiteSpace(VideoRead.SpeedPreset) ? "Medium" : VideoRead.SpeedPreset;
        set
        {
            if (value == null || value == VideoSpeedPreset) return;
            var v = VideoWrite;
            if (string.Equals(value, "Custom", StringComparison.OrdinalIgnoreCase) && v.CustomSeconds <= 0)
                v.CustomSeconds = v.SecondsPerLeg;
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
        get => VideoRead.CustomSeconds <= 0 ? VideoLegSpeed.Medium : VideoRead.CustomSeconds;
        set
        {
            double c = Math.Clamp(value, VideoLegSpeed.MinSeconds, VideoLegSpeed.MaxSeconds);
            if (Math.Abs(c - VideoCustomSeconds) < 1e-9) return;
            var v = VideoWrite;
            v.CustomSeconds = c;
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

    /// <summary>Default constant drift on Julia / Phoenix / Glynn legs (#92 / P2);
    /// rides the animation hooks, so it needs animations on.</summary>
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

    public bool ShowAutoConstantDriftToggle => IsVideo && _enableAnimations;
    public bool ShowConstantDriftVarianceToggles => ShowAutoConstantDriftToggle && _autoConstantDrift;

    /// <summary>Begin each drift leg at a small random offset (#801).</summary>
    public bool VaryConstantStart
    {
        get => _varyConstantStart;
        set { this.RaiseAndSetIfChanged(ref _varyConstantStart, value); MarkDirty(); }
    }

    /// <summary>Randomise each drift leg's speed within a band (#801).</summary>
    public bool VaryConstantSpeed
    {
        get => _varyConstantSpeed;
        set { this.RaiseAndSetIfChanged(ref _varyConstantSpeed, value); MarkDirty(); }
    }

    /// <summary>Ken-Burns on non-spatial static-hold legs (#806).</summary>
    public bool KenBurnsOnHold
    {
        get => _kenBurnsOnHold;
        set { this.RaiseAndSetIfChanged(ref _kenBurnsOnHold, value); MarkDirty(); }
    }

    public bool ShowKenBurnsOnHoldToggle => IsVideo;

    /// <summary>Animate sweepable hold legs: Logistic / Acid Warp / Buddhabrot (#806).</summary>
    public bool SweepParamsOnHold
    {
        get => _sweepParamsOnHold;
        set { this.RaiseAndSetIfChanged(ref _sweepParamsOnHold, value); MarkDirty(); }
    }

    // ── Look ────────────────────────────────────────────────────────────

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

    /// <summary>Raised by "Capture from current view"; the host reads the live
    /// values and calls <see cref="ApplyCapturedPostFx"/>.</summary>
    public event EventHandler? CapturePostFxRequested;
    public ReactiveCommand<Unit, Unit> CapturePostFxCommand { get; }

    public void ApplyCapturedPostFx(double brightness, double contrast, double adaptive)
    {
        PostFxBrightness = brightness;
        PostFxContrast = contrast;
        PostFxAdaptive = adaptive;
        PostFxEnabled = true;
    }

    public IReadOnlyList<SlideshowChoice> SweepDirectionChips { get; }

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

    /// <summary>Beats per full sweep cycle when following the music.</summary>
    public double AdaptiveSweepBeatFraction
    {
        get => _sweepBeatFraction;
        set { this.RaiseAndSetIfChanged(ref _sweepBeatFraction, Math.Clamp(value, 0.0625, 32.0)); MarkDirty(); }
    }

    public bool UseRegionWatermark
    {
        get => _useRegionWatermark;
        set { this.RaiseAndSetIfChanged(ref _useRegionWatermark, value); MarkDirty(); }
    }

    // ── Up next + estimate ──────────────────────────────────────────────

    /// <summary>The regions the slideshow could play for a type (name, fractal
    /// type, quality) — the engines' own pools. Host-supplied; without it the
    /// form previews the region names it was given, unfiltered by type.</summary>
    public Func<SlideshowType, IReadOnlyList<SlideshowRegionInfo>>? RegionUniverse { get; set; }

    /// <summary>#1438 — the regions a Julia morph video slideshow can play (host-supplied).</summary>
    public Func<IReadOnlyList<SlideshowRegionInfo>>? MorphUniverse { get; set; }

    /// <summary>A region's cached thumbnail PNG (host-supplied, may be slow).</summary>
    public Func<string, byte[]?>? RegionThumbnail { get; set; }

    /// <summary>Turns PNG bytes into a bindable image (the view sets it; tests leave it null).</summary>
    public Func<byte[], global::Avalonia.Media.IImage?>? DecodeThumbnail { get; set; }

    /// <summary>Runs thumbnail loads off the UI thread and posts the result back
    /// (the view sets it; tests leave it null and no thumbnails load).</summary>
    public Action<Func<byte[]?>, Action<byte[]?>>? LoadInBackground { get; set; }

    private IReadOnlyList<SlideshowRegionInfo> _universe = Array.Empty<SlideshowRegionInfo>();
    private bool _universeKnown;
    private int _previewSeed;
    private int _playingCount;
    private readonly Dictionary<string, global::Avalonia.Media.IImage?> _thumbCache = new(StringComparer.Ordinal);

    public ObservableCollection<SlideshowUpNextItem> UpNext { get; } = new();

    public int PlayingCount { get => _playingCount; private set => this.RaiseAndSetIfChanged(ref _playingCount, value); }

    private string _upNextCaption = string.Empty;
    public string UpNextCaption { get => _upNextCaption; private set => this.RaiseAndSetIfChanged(ref _upNextCaption, value); }

    private string _estimateText = string.Empty;
    public string EstimateText { get => _estimateText; private set => this.RaiseAndSetIfChanged(ref _estimateText, value); }

    private string _startBlockedText = string.Empty;
    public string StartBlockedText
    {
        get => _startBlockedText;
        private set
        {
            this.RaiseAndSetIfChanged(ref _startBlockedText, value);
            this.RaisePropertyChanged(nameof(HasStartBlock));
            this.RaisePropertyChanged(nameof(CanStart));
        }
    }

    public bool HasStartBlock => _startBlockedText.Length > 0;
    public bool CanStart => _startBlockedText.Length == 0;

    public ReactiveCommand<Unit, Unit> ShuffleAgainCommand { get; }

    public string ShuffleAgainTip => _randomSeed != 0
        ? "Pick a new random seed (the seed on Pacing changes) and show its order."
        : "Show another sample order. Seed 0 shuffles fresh each run.";

    private void ShuffleAgain()
    {
        if (_randomSeed != 0) RandomSeed = Random.Shared.Next(1, 1_000_000);
        else _previewSeed = Random.Shared.Next(1, int.MaxValue);
        RefreshDerived();
    }

    /// <summary>Host supplies the region / theme / animation name lists.</summary>
    public void PopulateAvailableLists(
        IReadOnlyList<string>? regionNames,
        IReadOnlyList<string>? themeNames,
        IReadOnlyList<string>? animationNames = null)
    {
        bool was = _initializing;
        _initializing = true;

        var regionSet = new HashSet<string>(_working.IncludedRegions ?? new(), StringComparer.OrdinalIgnoreCase);
        AvailableRegions.Clear();
        if (regionNames != null)
            foreach (var name in regionNames)
                AvailableRegions.Add(new CheckableItem(name, _regionPick == SlideshowRegionPick.HandPicked && regionSet.Contains(name)) { Owner = this });

        var themeSet = new HashSet<string>(_working.IncludedColorThemes ?? new(), StringComparer.OrdinalIgnoreCase);
        AvailableThemes.Clear();
        if (themeNames != null)
            foreach (var t in themeNames)
                AvailableThemes.Add(new CheckableItem(t, themeSet.Contains(t)) { Owner = this });

        AvailableAnimations.Clear();
        var animSet = new HashSet<string>(_working.IncludedAnimations ?? new(), StringComparer.OrdinalIgnoreCase);
        if (animationNames != null)
            foreach (var a in animationNames)
                AvailableAnimations.Add(new CheckableItem(a, animSet.Contains(a)) { Owner = this });

        _initializing = was;
        RefreshFilteredViews();
        RebuildUniverse();
    }

    internal void OnFilterItemChanged()
    {
        if (_initializing) return;
        MarkDirty();
        RefreshCategoryChips();
        this.RaisePropertyChanged(nameof(TypeFilterText));
    }

    // ── Commands, results, events ───────────────────────────────────────

    /// <summary>Commit the working copy into <see cref="Result"/> (kept for callers / tests).</summary>
    public ReactiveCommand<Unit, Unit> OkCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteCommand { get; }
    public ReactiveCommand<Unit, Unit> ImportCommand { get; }
    public ReactiveCommand<Unit, Unit> ExportCommand { get; }
    public ReactiveCommand<Unit, Unit> StartCommand { get; }

    public SlideshowConfig? Result { get; private set; }
    public SlideshowSettings? ResultSettings => Result?.Timing;
    public bool AudioReactiveResult { get; private set; }
    public bool StartRequested => _startRequested;

    public event EventHandler? ImportRequested;
    public event EventHandler? ExportRequested;
    public event EventHandler? UnsavedStartPrompt;
    public event EventHandler? NameFocusRequested;
    public event EventHandler? StartRequestedRaised;

    private void RequestStart()
    {
        Commit();
        CommitAudioPacing();
        if (IsDirty) UnsavedStartPrompt?.Invoke(this, EventArgs.Empty);
        else ProceedToStart();
    }

    /// <summary>Called by the host after a confirmed Start.</summary>
    public void ProceedToStart()
    {
        _startRequested = true;
        StartRequestedRaised?.Invoke(this, EventArgs.Empty);
    }

    public void RequestNameFocus() => NameFocusRequested?.Invoke(this, EventArgs.Empty);

    private void SaveActive()
    {
        Commit();
        CommitAudioPacing();
        if (Result == null) return;
        SlideshowConfigLibrary.Upsert(_file, Result);
        RefreshNameList();
        IsDirty = false;
    }

    private void DeleteActive()
    {
        if (!SlideshowConfigLibrary.Delete(_file, _activeName)) return;
        ReloadFromLibrary();
    }

    /// <summary>Host calls this after an Import; switches to the imported preset.</summary>
    public void ApplyImportedConfig(string? importedName)
    {
        if (string.IsNullOrWhiteSpace(importedName)) return;
        ReloadFromLibrary();
    }

    private void ReloadFromLibrary()
    {
        _working = SlideshowConfigLibrary.GetActive(_file);
        _initializing = true;
        _activeName = _file.ActiveName;
        LoadWorkingIntoBindings();
        _initializing = false;
        RefreshNameList();
        this.RaisePropertyChanged(nameof(ActiveName));
        IsDirty = false;
        RebuildUniverse();
    }

    private List<string> FavouriteNamesNow()
    {
        IReadOnlyCollection<string> favs;
        try { favs = FavouriteRegions(); } catch { favs = Array.Empty<string>(); }
        if (AvailableRegions.Count == 0) return favs.ToList();
        var known = new HashSet<string>(AvailableRegions.Select(i => i.Name), StringComparer.OrdinalIgnoreCase);
        return favs.Where(known.Contains).ToList();
    }

    private List<string> RegionListForPick() => _regionPick switch
    {
        SlideshowRegionPick.HandPicked => AvailableRegions.Where(i => i.IsChecked).Select(i => i.Name).ToList(),
        SlideshowRegionPick.Favourites => FavouriteNamesNow(),
        _ => new List<string>(),
    };

    private void Commit()
    {
        AudioReactiveResult = _audioReactive;
        _working.Name = string.IsNullOrWhiteSpace(_activeName) ? "Default" : _activeName;
        _working.Type = _type;
        _working.AudioReactive = _audioReactive;
        _working.Timing.TotalDisplayMsPerRegion = _totalDisplaySec * 1000;
        _working.Timing.ColorThemeFadeMs = _themeFadeMs;
        _working.Timing.RegionFadeMs = _regionFadeMs;
        _working.Timing.FadeSteps = _fadeSteps;
        _working.Timing.RandomSeed = _randomSeed;
        _working.Timing.UseRegionWatermark = _useRegionWatermark;
        _working.Timing.RandomizeThemes = _themePick == SlideshowThemePick.Random;
        _working.Timing.RandomizeThemesExperimental = _randomizeThemesExperimental;

        _working.RegionPick = _regionPick;
        _working.IncludedRegions = RegionListForPick();
        _working.ThemePick = _themePick;
        _working.IncludedColorThemes = _themePick == SlideshowThemePick.Picked
            ? AvailableThemes.Where(i => i.IsChecked).Select(i => i.Name).ToList()
            : new List<string>();
        _working.FilterFractalTypes = AvailableFractalTypes.Where(i => i.IsChecked).Select(i => i.Name).ToList();
        _working.FilterQualityPresets = AvailableQualityPresets.Where(i => i.IsChecked).Select(i => i.Name).ToList();
        _working.IncludedAnimations = _onlyTheseAnimations
            ? AvailableAnimations.Where(i => i.IsChecked).Select(i => i.Name).ToList()
            : new List<string>();
        _working.RandomizeAnimationsByFractalType = _randomizeAnimByType;
        _working.EnableAnimations = _enableAnimations;
        _working.AutoConstantDrift = _autoConstantDrift;
        _working.VaryConstantStart = _varyConstantStart;
        _working.VaryConstantSpeed = _varyConstantSpeed;
        _working.KenBurnsOnHold = _kenBurnsOnHold;
        _working.SweepParamsOnHold = _sweepParamsOnHold;
        _working.VideoMotion = VideoMotionPlan.FormModes[_videoMotionIndex];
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
        _audioReactive = _working.AudioReactive;   // #1545 — each preset carries its own flag
        _totalDisplaySec = Math.Clamp(_working.Timing.TotalDisplayMsPerRegion / 1000, 3, 600);
        _themeFadeMs = _working.Timing.ColorThemeFadeMs;
        _regionFadeMs = _working.Timing.RegionFadeMs;
        _fadeSteps = _working.Timing.FadeSteps;
        _randomSeed = _working.Timing.RandomSeed;
        _useRegionWatermark = _working.Timing.UseRegionWatermark;
        _randomizeThemesExperimental = _working.Timing.RandomizeThemesExperimental;

        // Presets saved before #2082 carry no pick modes: a non-empty region list
        // was a hand-pick, a theme list a picked list, the random switch Random.
        _regionPick = _working.RegionPick;
        if (_regionPick == SlideshowRegionPick.AllMatching && _working.IncludedRegions is { Count: > 0 })
            _regionPick = SlideshowRegionPick.HandPicked;
        _themePick = _working.ThemePick;
        if (_themePick == SlideshowThemePick.Any)
        {
            if (_working.Timing.RandomizeThemes) _themePick = SlideshowThemePick.Random;
            else if (_working.IncludedColorThemes is { Count: > 0 }) _themePick = SlideshowThemePick.Picked;
        }
        _onlyTheseAnimations = _working.IncludedAnimations is { Count: > 0 };

        _sweepEnabled = _working.AdaptiveSweep.Enabled;
        _sweepStart = Math.Clamp(_working.AdaptiveSweep.Start, 0, 100);
        _sweepEnd = Math.Clamp(_working.AdaptiveSweep.End, 0, 100);
        _sweepMode = _working.AdaptiveSweep.Mode;
        _sweepLoop = _working.AdaptiveSweep.Loop;
        _sweepBeatFraction = Math.Clamp(
            _working.AdaptiveSweep.BeatFraction > 0 ? _working.AdaptiveSweep.BeatFraction : 1.0, 0.0625, 32.0);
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
        _videoMotionIndex = VideoMotionPlan.FormIndex(_working.VideoMotion);
        _videoOrbitDegrees = (decimal)_working.VideoOrbitDegrees;

        // #2082: speeds are now 15 / 8 / 4 s. A stored leg length that is not one
        // of them (e.g. the old Medium 30 s) shows as Custom with that length, so
        // the preset plays exactly as before.
        if (_working.Video is { } v)
        {
            string p = VideoLegSpeed.PresetFor(v.SecondsPerLeg);
            if (p == "Custom" && v.SecondsPerLeg > 0) v.CustomSeconds = v.SecondsPerLeg;
            v.SpeedPreset = p;
        }

        // Checkmarks for this preset (guarded by _initializing via the caller).
        var regionSet = new HashSet<string>(_working.IncludedRegions ?? new(), StringComparer.OrdinalIgnoreCase);
        foreach (var item in AvailableRegions)
            item.IsChecked = _regionPick == SlideshowRegionPick.HandPicked && regionSet.Contains(item.Name);
        var themeSet = new HashSet<string>(_working.IncludedColorThemes ?? new(), StringComparer.OrdinalIgnoreCase);
        foreach (var item in AvailableThemes)
            item.IsChecked = themeSet.Contains(item.Name);
        BuildFractalTypeItems();
        BuildQualityItems();
        var animSet = new HashSet<string>(_working.IncludedAnimations ?? new(), StringComparer.OrdinalIgnoreCase);
        foreach (var item in AvailableAnimations)
            item.IsChecked = animSet.Contains(item.Name);

        RaiseEverything();
    }

    private void BuildFractalTypeItems()
    {
        // #1154/#1155 — a saved filter may name a renamed type; match on the current name.
        var filterNames = new HashSet<string>((_working.FilterFractalTypes ?? new()).Select(FractalTypeNames.Canonical), StringComparer.OrdinalIgnoreCase);
        if (AvailableFractalTypes.Count == 0)
        {
            foreach (var ft in Enum.GetValues<FractalType>())
                AvailableFractalTypes.Add(new CheckableItem(ft.ToString(), filterNames.Contains(ft.ToString())) { Owner = this });
            RebuildFilteredView(AvailableFractalTypes, FilteredFractalTypes, _fractalTypeFilterText);
        }
        else
        {
            foreach (var item in AvailableFractalTypes)
                item.IsChecked = filterNames.Contains(item.Name);
        }
    }

    private static readonly string[] QualityNames = { "Draft", "Standard", "High", "Ultra", "Extreme" };

    private void BuildQualityItems()
    {
        var set = new HashSet<string>(_working.FilterQualityPresets ?? new(), StringComparer.OrdinalIgnoreCase);
        if (AvailableQualityPresets.Count == 0)
            foreach (var name in QualityNames)
                AvailableQualityPresets.Add(new CheckableItem(name, set.Contains(name)) { Owner = this });
        else
            foreach (var item in AvailableQualityPresets)
                item.IsChecked = set.Contains(item.Name);
    }

    // ── Derived state ───────────────────────────────────────────────────

    private void RefreshAll()
    {
        RefreshCategoryChips();
        RefreshDerived();
    }

    /// <summary>Rebuild the region universe for the current type (host provider).</summary>
    private void RebuildUniverse()
    {
        if (RegionUniverse != null)
        {
            try { _universe = (IsVideo && IsMorphMotion && MorphUniverse != null ? MorphUniverse() : RegionUniverse(_type)) ?? Array.Empty<SlideshowRegionInfo>(); _universeKnown = true; }
            catch { _universe = Array.Empty<SlideshowRegionInfo>(); _universeKnown = false; }
        }
        else
        {
            _universe = AvailableRegions.Select(i => new SlideshowRegionInfo(i.Name, string.Empty, string.Empty)).ToList();
            _universeKnown = false;
        }
        BuildCategoryChips();
        RefreshAll();
    }

    private void BuildCategoryChips()
    {
        var present = new HashSet<string>(_universe.Select(r => r.FractalType), StringComparer.OrdinalIgnoreCase);
        var checkedTypes = new HashSet<string>(AvailableFractalTypes.Where(i => i.IsChecked).Select(i => i.Name), StringComparer.OrdinalIgnoreCase);
        TypeCategories.Clear();
        foreach (var group in FractalTypeCatalog.All.GroupBy(e => e.Category))
        {
            var names = group.Select(e => e.Type.ToString()).ToList();
            bool show = !_universeKnown || names.Any(present.Contains) || names.Any(checkedTypes.Contains);
            if (show) TypeCategories.Add(new SlideshowCategoryChip(group.Key, names, SetCategory));
        }
    }

    private void SetCategory(SlideshowCategoryChip chip, bool on)
    {
        var names = new HashSet<string>(chip.TypeNames, StringComparer.OrdinalIgnoreCase);
        bool was = _initializing;
        _initializing = true;
        foreach (var item in AvailableFractalTypes)
            if (names.Contains(item.Name)) item.IsChecked = on;
        _initializing = was;
        OnFilterItemChanged();
    }

    private void RefreshCategoryChips()
    {
        var checkedTypes = new HashSet<string>(AvailableFractalTypes.Where(i => i.IsChecked).Select(i => i.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var chip in TypeCategories)
        {
            int n = chip.TypeNames.Count(checkedTypes.Contains);
            chip.Sync(n > 0 && n == chip.TypeNames.Count, n > 0 && n < chip.TypeNames.Count);
        }
    }

    /// <summary>The preset as the filters see it right now (for counts + preview).</summary>
    private SlideshowConfig FilterSnapshot(bool withRegionPick) => new()
    {
        Type = _type,
        RegionPick = withRegionPick ? _regionPick : SlideshowRegionPick.AllMatching,
        IncludedRegions = withRegionPick ? RegionListForPick() : new List<string>(),
        FilterFractalTypes = AvailableFractalTypes.Where(i => i.IsChecked).Select(i => i.Name).ToList(),
        FilterQualityPresets = AvailableQualityPresets.Where(i => i.IsChecked).Select(i => i.Name).ToList(),
    };

    private void RefreshDerived()
    {
        if (_initializing) return;

        int total = _universe.Count;
        int matching = SlideshowPlaylist.FilterRegions(_universe, FilterSnapshot(false)).Count;
        var playing = SlideshowPlaylist.FilterRegions(_universe, FilterSnapshot(true));
        PlayingCount = playing.Count;

        int favCount = _regionPick == SlideshowRegionPick.Favourites ? FavouriteNamesNow().Count : 0;
        string typesNote = _universeKnown ? $"{matching} of {total} match the filters below" : $"{total} regions";
        RegionCountText = _regionPick switch
        {
            SlideshowRegionPick.HandPicked => $"{AvailableRegions.Count(i => i.IsChecked)} picked · {playing.Count} play · {typesNote}",
            SlideshowRegionPick.Favourites => $"{favCount} favourite{(favCount == 1 ? "" : "s")} · {playing.Count} play · {typesNote}",
            _ => typesNote,
        };
        FavouritesText = favCount == 0
            ? "No favourite regions yet. Star regions in the Library (★) and they play here."
            : $"{favCount} region{(favCount == 1 ? "" : "s")} starred in the Library. The list is taken when you Save or Start, so --batch plays the same set.";

        // Up next: the shared shuffle bag from the real seed (or a sample seed when 0).
        int seed = _randomSeed != 0 ? _randomSeed : _previewSeed;
        var order = SlideshowPlaylist.Order(playing, seed, UpNextCount);
        var byName = _universe.GroupBy(r => r.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        UpNext.Clear();
        for (int i = 0; i < order.Count; i++)
        {
            string name = order[i];
            string typeLabel = string.Empty, color = "#333333";
            if (byName.TryGetValue(name, out var info) && FractalTypeNames.TryParse(info.FractalType, out var ft) && FractalTypeCatalog.Find(ft) is { } e)
            {
                typeLabel = e.Label;
                color = FractalTypeCatalog.CategoryColor(e.Category);
            }
            var item = new SlideshowUpNextItem(i + 1, name, typeLabel, color);
            UpNext.Add(item);
            LoadThumbnail(item);
        }
        UpNextCaption = playing.Count == 0
            ? "nothing to play with these settings"
            : _randomSeed != 0
                ? $"the order seed {_randomSeed} plays ({playing.Count} region{(playing.Count == 1 ? "" : "s")}, each once before any repeats)"
                : $"a sample order ({playing.Count} region{(playing.Count == 1 ? "" : "s")}); seed 0 shuffles fresh each run";
        this.RaisePropertyChanged(nameof(ShuffleAgainTip));

        EstimateText = BuildEstimate(playing.Count);
        StartBlockedText = BuildStartBlock(playing.Count);
        RefreshStepSummaries(playing.Count);
    }

    /// <summary>Load thumbnails for Up next items shown before the view set its
    /// loaders (the host fills the lists before the view attaches).</summary>
    public void LoadMissingThumbnails()
    {
        foreach (var u in UpNext)
            if (u.Thumbnail == null) LoadThumbnail(u);
    }

    private void LoadThumbnail(SlideshowUpNextItem item)
    {
        if (_thumbCache.TryGetValue(item.Name, out var cached)) { item.Thumbnail = cached; return; }
        var provider = RegionThumbnail;
        var decode = DecodeThumbnail;
        var run = LoadInBackground;
        if (provider == null || decode == null || run == null) return;
        string name = item.Name;
        run(() =>
        {
            byte[]? png;
            try { png = provider(name); } catch { png = null; }
            return png;
        }, png =>
        {
            global::Avalonia.Media.IImage? img = null;
            if (png != null)
            {
                try { img = decode(png); } catch { img = null; }
            }
            _thumbCache[name] = img;
            foreach (var u in UpNext)
                if (string.Equals(u.Name, name, StringComparison.Ordinal)) u.Thumbnail = img;
        });
    }

    private string BuildEstimate(int regions)
    {
        if (!_universeKnown && regions == 0) return string.Empty;
        string count = $"{regions} region{(regions == 1 ? "" : "s")}";
        if (regions == 0) return "no regions";
        if (UsesMusic) return $"{count} · length follows the music";
        double perRegion = IsVideo ? VideoRead.SecondsPerLeg : _totalDisplaySec;
        return $"{count} · ≈ {FormatDuration(regions * perRegion)} per cycle";
    }

    /// <summary>"45 s", "12 min", "1 h 05 min".</summary>
    public static string FormatDuration(double seconds)
    {
        if (seconds < 90) return $"{Math.Max(0, Math.Round(seconds)):0} s";
        double minutes = seconds / 60.0;
        if (minutes < 60) return $"{Math.Round(minutes):0} min";
        int h = (int)(minutes / 60);
        int m = (int)Math.Round(minutes - h * 60);
        if (m == 60) { h++; m = 0; }
        return $"{h} h {m:00} min";
    }

    private string BuildStartBlock(int regions)
    {
        if (_universeKnown && regions == 0)
            return _regionPick switch
            {
                SlideshowRegionPick.HandPicked when AvailableRegions.All(i => !i.IsChecked)
                    => "No regions picked. Tick some regions, or choose All matching.",
                SlideshowRegionPick.Favourites when FavouriteNamesNow().Count == 0
                    => "No favourite regions. Star some in the Library, or choose All matching.",
                _ when IsVideo && IsMorphMotion && _universe.Count == 0 => "No region has a saved Julia morph path yet. Make one in Discover ▸ Julia morph and press Save there.",
                _ => "No regions match these settings. Loosen the fractal-type or quality filters.",
            };
        if (!_universeKnown && _regionPick != SlideshowRegionPick.AllMatching && RegionListForPick().Count == 0)
            return _regionPick == SlideshowRegionPick.HandPicked
                ? "No regions picked. Tick some regions, or choose All matching."
                : "No favourite regions. Star some in the Library, or choose All matching.";
        if (_themePick == SlideshowThemePick.Picked && AvailableThemes.Count > 0 && AvailableThemes.All(i => !i.IsChecked))
            return "No colour themes picked. Tick some themes, or choose another theme option.";
        if (AnimationsActive && _onlyTheseAnimations && AvailableAnimations.Count > 0 && AvailableAnimations.All(i => !i.IsChecked))
            return "No animations picked. Tick some, or clear Only these animations.";
        return string.Empty;
    }

    private void RefreshStepSummaries(int regions)
    {
        Steps[(int)SlideshowStep.What].Summary = !_universeKnown && regions == 0 ? "" : $"{regions} region{(regions == 1 ? "" : "s")}";
        Steps[(int)SlideshowStep.Pacing].Summary = UsesMusic ? $"music · {_beatsPerRegion} beats" : $"timer · {_totalDisplaySec} s";
        string speed = IsCustomVideoSpeed ? $"{VideoCustomSeconds:0.#} s" : VideoSpeedPreset;
        Steps[(int)SlideshowStep.Motion].Summary = $"{MotionShort[Math.Clamp(_videoMotionIndex, 0, MotionShort.Length - 1)]} · {speed}";
        Steps[(int)SlideshowStep.Look].Summary = (_postFxEnabled ? "snapshot on" : "snapshot off") + (_sweepEnabled ? " · sweep" : "");
        var prof = OutputProfileStore.Current;
        Steps[(int)SlideshowStep.Output].Summary = prof.Record ? OutputProfile.ShortFormat(prof.Format) : "no recording";
        Steps[(int)SlideshowStep.Motion].IsVisible = IsVideo;
    }

    /// <summary>Re-read the Output profile summary (host calls on profile change).</summary>
    public void RefreshOutputSummary() => RefreshDerived();

    // ── Helpers ─────────────────────────────────────────────────────────

    private void SetShown(ObservableCollection<CheckableItem> shown, bool on)
    {
        bool was = _initializing;
        _initializing = true;
        foreach (var i in shown) i.IsChecked = on;
        _initializing = was;
        OnFilterItemChanged();
    }

    private void SetAll(ObservableCollection<CheckableItem> all, bool on) => SetShown(all, on);

    private static void RebuildFilteredView(ObservableCollection<CheckableItem> master, ObservableCollection<CheckableItem> view, string filter)
    {
        view.Clear();
        string f = (filter ?? string.Empty).Trim();
        foreach (var item in master)
        {
            if (f.Length > 0 && item.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) < 0) continue;
            view.Add(item);
        }
    }

    private void RefreshFilteredViews()
    {
        RebuildFilteredView(AvailableRegions, FilteredRegions, _regionFilterText);
        RebuildFilteredView(AvailableThemes, FilteredThemes, _themeFilterText);
        RebuildFilteredView(AvailableFractalTypes, FilteredFractalTypes, _fractalTypeFilterText);
    }

    private void RaiseTypeDependents()
    {
        foreach (var c in TypeCards) c.Sync(c.Index == (int)_type);
        this.RaisePropertyChanged(nameof(IsImage));
        this.RaisePropertyChanged(nameof(IsVideo));
        this.RaisePropertyChanged(nameof(UsesMusic));
        this.RaisePropertyChanged(nameof(UsesTimer));
        this.RaisePropertyChanged(nameof(CanFollowMusic));
        SyncListening();
        this.RaisePropertyChanged(nameof(IsAnimation));
        this.RaisePropertyChanged(nameof(AnimationsActive));
        this.RaisePropertyChanged(nameof(ShowEnableAnimationsToggle));
        this.RaisePropertyChanged(nameof(ShowAutoConstantDriftToggle));
        this.RaisePropertyChanged(nameof(ShowConstantDriftVarianceToggles));
        this.RaisePropertyChanged(nameof(ShowKenBurnsOnHoldToggle));
        Steps[(int)SlideshowStep.Motion].IsVisible = IsVideo;
        RaiseStepDependents();
    }

    private void RaiseStepDependents()
    {
        foreach (var s in Steps) s.Sync(s.Index == (int)SelectedStep);
        this.RaisePropertyChanged(nameof(SelectedStep));
        this.RaisePropertyChanged(nameof(IsStepWhat));
        this.RaisePropertyChanged(nameof(IsStepPacing));
        this.RaisePropertyChanged(nameof(IsStepMotion));
        this.RaisePropertyChanged(nameof(IsStepLook));
        this.RaisePropertyChanged(nameof(IsStepOutput));
        this.RaisePropertyChanged(nameof(StepTitle));
    }

    private void SyncChips()
    {
        foreach (var c in RegionPickChips) c.Sync(c.Index == (int)_regionPick);
        foreach (var c in ThemePickChips) c.Sync(c.Index == (int)_themePick);
        foreach (var c in MotionChips) c.Sync(c.Index == _videoMotionIndex);
        int speed = Math.Max(0, VideoLegSpeed.Names.ToList().FindIndex(n => string.Equals(n, VideoSpeedPreset, StringComparison.OrdinalIgnoreCase)));
        foreach (var c in SpeedChips) c.Sync(c.Index == speed);
        foreach (var c in SweepDirectionChips) c.Sync(c.Index == (int)_sweepMode);
    }

    private void RaiseEverything()
    {
        RaiseTypeDependents();
        SyncChips();
        foreach (var n in new[]
        {
            nameof(Type), nameof(AudioReactive), nameof(IsTimer), nameof(IsMusic), nameof(TimingEnabled),
            nameof(TotalDisplaySec), nameof(ThemeFadeMs), nameof(RegionFadeMs), nameof(FadeSteps), nameof(RandomSeed),
            nameof(UseRegionWatermark), nameof(RegionPick), nameof(IsHandPicked), nameof(IsFavourites),
            nameof(ThemePick), nameof(IsThemeRandom), nameof(IsThemePicked), nameof(IsThemeRegionOwn),
            nameof(RandomizeThemes), nameof(RandomizeThemesExperimental), nameof(OnlyTheseAnimations),
            nameof(EnableAnimations), nameof(RandomizeAnimationsByFractalType), nameof(AutoConstantDrift),
            nameof(VaryConstantStart), nameof(VaryConstantSpeed), nameof(KenBurnsOnHold), nameof(SweepParamsOnHold),
            nameof(VideoMotionIndex), nameof(VideoOrbitDegrees),
            nameof(AdaptiveSweepEnabled), nameof(AdaptiveSweepStart), nameof(AdaptiveSweepEnd), nameof(AdaptiveSweepMode_),
            nameof(AdaptiveSweepLoop), nameof(AdaptiveSweepBeatFraction),
            nameof(PostFxEnabled), nameof(PostFxBrightness), nameof(PostFxContrast), nameof(PostFxAdaptive),
            nameof(TypeFilterText),
        })
            this.RaisePropertyChanged(n);
        foreach (var n in s_videoMotionProps) this.RaisePropertyChanged(n);
    }

    private void RefreshNameList()
    {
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
        // Re-raise so the bound ComboBox picks the active entry after the rebuild.
        this.RaisePropertyChanged(nameof(ActiveName));
    }

    private void MarkDirty()
    {
        if (_initializing) return;
        IsDirty = true;
        SyncChips();
        RefreshDerived();
    }
}
