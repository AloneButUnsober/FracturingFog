// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/FloatingMenuViewModel.cs
//
// Avalonia port of the legacy WinForms FloatingMenu — the main floating
// control panel: navigation (CX/CY/Zoom/Iter), region library, color theme
// library, post-FX sliders (brightness/contrast/adaptive), resolution +
// quality combos, slideshow/video buttons, grid + status toggles.
//
// VM is a thin command/state surface. The host (MainForm or future
// ShellViewModel) owns the actual fractal calculator, region library,
// theme library, and renderer pipeline. Every button + slider raises a
// strongly-typed event the host wires up at construction time.
//
// Combo lists are exposed as ObservableCollection<string>: host fills them
// at startup and after each import/delete/reload via SetRegions /
// SetThemes / SetResolutions / SetQualities. SetXxxSilent() variants
// suppress the change event so host-driven combo mirroring doesn't
// re-enter the change handler.

using System;
using FracturingFog.UI.Avalonia.ViewModels.Animation;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reactive;
using Avalonia.Threading;
using FracturingFog.Models;
using FracturingFog.ViewState;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed class FloatingMenuViewModel : ViewModelBase
{
    private bool _suppressRegionChange;
    private bool _suppressThemeChange;
    private bool _suppressResolutionChange;
    private bool _suppressQualityChange;

    public FloatingMenuViewModel()
    {
        ResetCommand            = MakeCmd(() => ResetClick?.Invoke(this, EventArgs.Empty));
        SpanCommand             = MakeCmd(() => SpanClick?.Invoke(this, EventArgs.Empty));
        ScreenshotCommand       = MakeCmd(() => ScreenshotClick?.Invoke(this, EventArgs.Empty));
        WallpaperCommand        = MakeCmd(() => WallpaperClick?.Invoke(this, EventArgs.Empty));
        PosterCommand           = MakeCmd(() => PosterClick?.Invoke(this, EventArgs.Empty));
        SlideshowCommand        = MakeCmd(() => SlideshowClick?.Invoke(this, EventArgs.Empty));
        VideoCommand            = MakeCmd(() => VideoClick?.Invoke(this, EventArgs.Empty));
        CloseProgramCommand     = MakeCmd(() => CloseProgramClick?.Invoke(this, EventArgs.Empty));
        HelpCommand             = MakeCmd(() => HelpClick?.Invoke(this, EventArgs.Empty));
        CloseCommand            = MakeCmd(() => CloseClick?.Invoke(this, EventArgs.Empty));
        CopyCoordsCommand       = MakeCmd(() => CopyCoordsClick?.Invoke(this, EventArgs.Empty));
        GoCommand               = MakeCmd(() => GoClick?.Invoke(this, EventArgs.Empty));
        LevelViewCommand        = MakeCmd(() => LevelViewClick?.Invoke(this, EventArgs.Empty));   // #2223
        FlipCommand             = MakeCmd(() => FlipClick?.Invoke(this, EventArgs.Empty));
        SaveViewCommand         = MakeCmd(() => SaveViewClick?.Invoke(this, EventArgs.Empty));
        DeleteRegionCommand     = MakeCmd(() => DeleteRegionClick?.Invoke(this, EventArgs.Empty));
        ExportRegionsCommand    = MakeCmd(() => ExportRegionsClick?.Invoke(this, EventArgs.Empty));
        ImportRegionsCommand    = MakeCmd(() => ImportRegionsClick?.Invoke(this, EventArgs.Empty));
        ExportThemeCommand      = MakeCmd(() => ExportThemeClick?.Invoke(this, EventArgs.Empty));
        ImportThemeCommand      = MakeCmd(() => ImportThemeClick?.Invoke(this, EventArgs.Empty));
        DeleteThemeCommand      = MakeCmd(() => DeleteThemeClick?.Invoke(this, EventArgs.Empty));
        ReloadThemesCommand     = MakeCmd(() => ReloadThemesClick?.Invoke(this, EventArgs.Empty));
        EditThemeCommand        = MakeCmd(() => EditThemeClick?.Invoke(this, EventArgs.Empty));
        // Phase 9b/24b — "Save Lighting → Theme". Ships the currently
        // selected theme name to the host, which snapshots
        // FractalParameters.Lighting into the user theme's LightingPreset.
        SaveLightingToThemeCommand = MakeCmd(
            () => SaveLightingToThemeClick?.Invoke(this, SelectedTheme ?? string.Empty));
        SlideshowSettingsCommand= MakeCmd(() => SlideshowSettingsClick?.Invoke(this, EventArgs.Empty));
        TravelCommand           = MakeCmd(() => TravelClick?.Invoke(this, EventArgs.Empty));
        AppSettingsCommand      = MakeCmd(() => AppSettingsClick?.Invoke(this, EventArgs.Empty));
        AudioSettingsCommand    = MakeCmd(() => AudioSettingsClick?.Invoke(this, EventArgs.Empty));
        ServerCommand           = MakeCmd(() => ServerClick?.Invoke(this, EventArgs.Empty));
        ClientCommand           = MakeCmd(() => ClientClick?.Invoke(this, EventArgs.Empty));
        ToggleAdaptiveSweepCommand = ReactiveCommand.Create(ToggleAdaptiveSweep);
        EditWatermarkCommand    = MakeCmd(() => EditWatermarkClick?.Invoke(this, EventArgs.Empty));
        EditAnimationCommand    = MakeCmd(() => EditAnimationClick?.Invoke(this, EventArgs.Empty));
        EditSceneCommand        = MakeCmd(() => EditSceneClick?.Invoke(this, EventArgs.Empty));
        FfmpegSetupCommand      = MakeCmd(() => FfmpegSetupClick?.Invoke(this, EventArgs.Empty));
        OidnSetupCommand        = MakeCmd(() => OidnSetupClick?.Invoke(this, EventArgs.Empty));   // #1338
        RerunDeepRouteCalibrationCommand = MakeCmd(() => RerunDeepRouteCalibrationClick?.Invoke(this, EventArgs.Empty));   // #1787
        ResetDeepRouteCalibrationCommand = MakeCmd(() => ResetDeepRouteCalibrationClick?.Invoke(this, EventArgs.Empty));   // #1787
        AppDataLocationCommand  = MakeCmd(() => AppDataLocationClick?.Invoke(this, EventArgs.Empty));
    }

    private static ReactiveCommand<Unit, Unit> MakeCmd(Action a) => ReactiveCommand.Create(a);

    // ── Combo data ────────────────────────────────────────────────────────

    public ObservableCollection<string> RegionNames { get; } = new();

    /// <summary>#2111 — raised once after <see cref="RegionNames"/> was filled again (a region was saved, edited,
    /// deleted or imported, or the type filter changed), when the collection itself raises one event per name.</summary>
    public event EventHandler? RegionsRefreshed;
    public ObservableCollection<string> ThemeNames { get; } = new();
    public ObservableCollection<string> ResolutionNames { get; } = new();
    public ObservableCollection<string> QualityNames { get; } = new();
    public ObservableCollection<string> WatermarkNames { get; } = new();

    // #610 — Wallpaper "Maintain" mode (Capture section combo). The Poster button
    // carries its own in-dialog radio; the Wallpaper button has no size dialog, so
    // this persists the choice for it. Defaults to "View" — the virtual-screen union
    // is almost always a different aspect than the on-screen window, and "Aspect"
    // would crop the top/bottom. String-only here (UI.Avalonia stays enum-agnostic);
    // the host maps it to PosterAspectMode.
    public ObservableCollection<string> WallpaperMaintainModes { get; } = new() { "Aspect", "View", "Letterbox" };
    private string _wallpaperMaintainMode = "View";
    public string WallpaperMaintainMode
    {
        get => _wallpaperMaintainMode;
        set => this.RaiseAndSetIfChanged(ref _wallpaperMaintainMode, value);
    }

    private bool _suppressWatermarkChange;

    /// <summary>Repopulate the watermark dropdown (host calls after startup load
    /// + after the editor saves/deletes an entry).</summary>
    public void SetWatermarks(IEnumerable<string> names)
    {
        _suppressWatermarkChange = true;
        try { WatermarkNames.Clear(); foreach (var n in names) WatermarkNames.Add(n); }
        finally { _suppressWatermarkChange = false; }
    }

    public void SetRegions(IEnumerable<string> names)
    {
        _suppressRegionChange = true;
        try { RegionNames.Clear(); foreach (var n in names) RegionNames.Add(n); }
        finally { _suppressRegionChange = false; }
        RegionsRefreshed?.Invoke(this, EventArgs.Empty);
    }
    public void SetThemes(IEnumerable<string> names)
    {
        _suppressThemeChange = true;
        try { ThemeNames.Clear(); foreach (var n in names) ThemeNames.Add(n); }
        finally { _suppressThemeChange = false; }
    }
    public void SetResolutions(IEnumerable<string> names)
    {
        _suppressResolutionChange = true;
        try { ResolutionNames.Clear(); foreach (var n in names) ResolutionNames.Add(n); }
        finally { _suppressResolutionChange = false; }
    }
    public void SetQualities(IEnumerable<string> names)
    {
        _suppressQualityChange = true;
        try { QualityNames.Clear(); foreach (var n in names) QualityNames.Add(n); }
        finally { _suppressQualityChange = false; }
    }

    // ── Sort-aware combo refresh (Region + Theme right-click parity) ────────
    //
    // The host service knows how to group / sort / filter; the VM holds the
    // current sort state and re-pulls the names whenever it changes. Headers
    // ("— Kind —" / "— select region —") arrive as plain items the SelectedXxx
    // setters ignore (see the "—" guard below).

    private IColorThemeService? _themeService;
    // #1057 — sort state lives in reusable objects (also used by the Scene
    // Editor's per-shot combos); this VM only owns its instances.
    private readonly ThemeComboSort _themeSort = new();
    private readonly RegionComboSort _regionSort = new();

    /// <summary>Hand the menu the host theme service so its Region / Theme
    /// combos can sort + filter themselves. Performs the initial fill.</summary>
    public void AttachThemeService(IColorThemeService service)
    {
        _themeService = service;
        RefreshRegions();
        RefreshThemes();
    }

    /// <summary>Re-pull theme names under the current sort state, preserving the
    /// current selection when it survives the rebuild.</summary>
    public void RefreshThemes()
    {
        if (_themeService == null) return;
        string? prev = _selectedTheme;
        SetThemes(_themeSort.Enumerate(_themeService));
        if (!string.IsNullOrEmpty(prev) && ThemeNames.Contains(prev)) SetThemeSilent(prev);
    }

    /// <summary>Push the active fractal type from the shell. When the theme
    /// combo is in <see cref="ThemeSortMode.ByFractalCompat"/> the list is
    /// rebuilt immediately so the visible options track the new fractal.</summary>
    public void SetCompatFractalType(FractalType ft)
    {
        _followedType = ft;
        if (_regionsFollowType && (_regionSort.Mode != RegionSortMode.ByFractalType || _regionSort.TypeFilter != ft))
        {
            _regionSort.Set(RegionSortMode.ByFractalType, ft);
            RefreshRegions();
        }
        if (_themeSort.CompatFractalType == ft) return;
        _themeSort.CompatFractalType = ft;
        if (_themeSort.Mode == ThemeSortMode.ByFractalCompat) RefreshThemes();
    }

    /// <summary>#2056 — ‹ › / wheel / [ ] on the toolbar Theme picker: steps
    /// through the theme list as it is currently sorted / filtered, skipping
    /// "— Kind —" headers, wrapping at the ends.</summary>
    public void StepTheme(int delta)
    {
        var names = new List<string>();
        foreach (var n in ThemeNames) if (!IsHeader(n)) names.Add(n);
        if (names.Count == 0) return;
        int idx = _selectedTheme == null ? -1 : names.IndexOf(_selectedTheme);
        int next = idx < 0 ? (delta >= 0 ? 0 : names.Count - 1)
                           : ((idx + delta) % names.Count + names.Count) % names.Count;
        SelectedTheme = names[next];
    }

    private FractalType _followedType = FractalType.Mandelbrot;
    private bool _regionsFollowType = true;

    /// <summary>#2056 — the Region list shows the current fractal type's
    /// regions (the default). Off = "All types". Picking a filter from the
    /// Region combo's right-click menu turns it off.</summary>
    public bool RegionsFollowType
    {
        get => _regionsFollowType;
        set
        {
            if (_regionsFollowType == value) return;
            _regionsFollowType = value;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(RegionsAllTypes));
            _regionSort.Set(value ? RegionSortMode.ByFractalType : RegionSortMode.Default, _followedType);
            RefreshRegions();
        }
    }

    /// <summary>Inverse of <see cref="RegionsFollowType"/> for the "All types" chip.</summary>
    public bool RegionsAllTypes
    {
        get => !_regionsFollowType;
        set => RegionsFollowType = !value;
    }

    /// <summary>Re-pull region names under the current sort state, preserving the
    /// current selection when it survives the rebuild.</summary>
    public void RefreshRegions()
    {
        if (_themeService == null) return;
        string? prev = _selectedRegion;
        SetRegions(_regionSort.Enumerate(_themeService));
        if (!string.IsNullOrEmpty(prev) && RegionNames.Contains(prev)) SetRegionSilent(prev);
    }

    /// <summary>Build the theme combo's right-click sort menu (Default / All /
    /// per-kind). Mirrors Controls.ShowColorComboSortMenu (no Editable-only
    /// toggle — that lives on the editor's combo).</summary>
    public IReadOnlyList<ComboMenuItem> BuildThemeSortMenu()
        => _themeSort.BuildMenu(_themeService, RefreshThemes);

    /// <summary>Build the region combo's right-click sort menu (Default /
    /// per-FractalType). Mirrors Controls.ShowRegionComboSortMenu.</summary>
    public IReadOnlyList<ComboMenuItem> BuildRegionSortMenu()
        => _regionSort.BuildMenu(() =>
        {
            // An explicit pick (Default / one type) overrides follow-the-type.
            if (_regionsFollowType)
            {
                _regionsFollowType = false;
                this.RaisePropertyChanged(nameof(RegionsFollowType));
                this.RaisePropertyChanged(nameof(RegionsAllTypes));
            }
            RefreshRegions();
        });

    private string? _selectedRegion;
    public string? SelectedRegion
    {
        get => _selectedRegion;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedRegion, value);
            if (!_suppressRegionChange && !string.IsNullOrEmpty(value) && !IsHeader(value))
                RegionComboChanged?.Invoke(this, value!);
        }
    }

    private string? _selectedTheme;
    public string? SelectedTheme
    {
        get => _selectedTheme;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedTheme, value);
            if (!_suppressThemeChange && !string.IsNullOrEmpty(value) && !IsHeader(value))
                ColorThemeChanged?.Invoke(this, value!);
        }
    }

    /// <summary>True for non-selectable group headers / placeholders the sort
    /// menus inject ("— Kind —", "— select region —"). Em-dash prefix matches
    /// the WinForms convention (Controls.cs).</summary>
    private static bool IsHeader(string? s) => ComboSort.IsHeader(s);

    private string? _selectedResolution;
    public string? SelectedResolution
    {
        get => _selectedResolution;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedResolution, value);
            if (!_suppressResolutionChange && !string.IsNullOrEmpty(value))
                ResolutionChanged?.Invoke(this, value!);
        }
    }

    private string? _selectedQuality;
    public string? SelectedQuality
    {
        get => _selectedQuality;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedQuality, value);
            if (!_suppressQualityChange && !string.IsNullOrEmpty(value))
                QualityChanged?.Invoke(this, value!);
        }
    }

    /// <summary>Label for the Span button. Flips between "Span" and "Back"
    /// as the host enters/exits borderless multi-monitor fullscreen. The
    /// ShellViewModel sets this when it forwards <see cref="SpanClick"/>.</summary>
    private string _spanButtonText = "Span";
    public string SpanButtonText
    {
        get => _spanButtonText;
        set => this.RaiseAndSetIfChanged(ref _spanButtonText, value);
    }

    /// <summary>Label for the Video button. Flips between "Video" and "Stop"
    /// while a single-shot video zoom or the video slideshow is running. The
    /// ShellViewModel sets this when it forwards <see cref="VideoClick"/>.</summary>
    private string _videoButtonText = "Video";
    public string VideoButtonText
    {
        get => _videoButtonText;
        set => this.RaiseAndSetIfChanged(ref _videoButtonText, value);
    }

    /// <summary>Label for the Poster button. Flips to "Cancel Poster" while a
    /// poster/high-res render is in flight so the same button cancels it (#189
    /// feature 4). The shell bootstrap drives this from the render task.</summary>
    private string _posterButtonText = "Poster";
    public string PosterButtonText
    {
        get => _posterButtonText;
        set => this.RaiseAndSetIfChanged(ref _posterButtonText, value);
    }

    /// <summary>Label for the Slideshow button. Flips between "Slideshow" and
    /// "Stop" while the image slideshow cycler is running. ShellViewModel sets
    /// this when it toggles the engine. Matches the legacy MainForm parity
    /// where _slideshowButton.Text tracked _slideshowRunning.</summary>
    private string _slideshowButtonText = "Slideshow";
    public string SlideshowButtonText
    {
        get => _slideshowButtonText;
        set => this.RaiseAndSetIfChanged(ref _slideshowButtonText, value);
    }

    /// <summary>Mirror an externally-driven region selection without firing
    /// <see cref="RegionComboChanged"/>. Used when the toolbar or theme editor
    /// jumps to a region and we want the menu combo to track it.</summary>
    public void SetRegionSilent(string? name)
    {
        _suppressRegionChange = true;
        try { SelectedRegion = name; }
        finally { _suppressRegionChange = false; }
    }

    public void SetThemeSilent(string? name)
    {
        _suppressThemeChange = true;
        try { SelectedTheme = name; }
        finally { _suppressThemeChange = false; }
    }

    public void SetResolutionSilent(string? name)
    {
        _suppressResolutionChange = true;
        try { SelectedResolution = name; }
        finally { _suppressResolutionChange = false; }
    }

    public void SetQualitySilent(string? name)
    {
        _suppressQualityChange = true;
        try { SelectedQuality = name; }
        finally { _suppressQualityChange = false; }
    }

    // #2027 — anti-aliasing samples over the quality tier's. Persisted (AaSamplesPrefsStore);
    // the shell hands it to the render host.
    private const string AaFromTier = "Tier default";
    private int? _aaSamples = AaSamplesPrefsStore.Load();
    public int? AaSamples => _aaSamples;
    public IReadOnlyList<string> AaSampleChoices { get; } =
        AaSamplesPrefsStore.Choices.Select(n => n.ToString(CultureInfo.InvariantCulture)).Prepend(AaFromTier).ToArray();
    public string SelectedAaSamples
    {
        get => _aaSamples?.ToString(CultureInfo.InvariantCulture) ?? AaFromTier;
        set
        {
            if (value == null) return;   // the combo clearing itself
            int? n = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? v : null;
            if (n == _aaSamples) return;
            _aaSamples = n;
            this.RaisePropertyChanged(nameof(SelectedAaSamples));
            AaSamplesPrefsStore.Save(n);
            AaSamplesChanged?.Invoke(this, n);
        }
    }

    // ── Custom watermark dropdown + override toggle ─────────────────────────

    private string? _selectedWatermark;
    /// <summary>Currently-selected watermark from the dropdown. Setter raises
    /// <see cref="WatermarkChanged"/> so the host can push the name into
    /// MainViewModel.SelectedCustomWatermarkName.</summary>
    public string? SelectedWatermark
    {
        get => _selectedWatermark;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedWatermark, value);
            if (!_suppressWatermarkChange)
                WatermarkChanged?.Invoke(this, value);
        }
    }

    public void SetWatermarkSilent(string? name)
    {
        _suppressWatermarkChange = true;
        try { SelectedWatermark = name; }
        finally { _suppressWatermarkChange = false; }
    }

    private bool _useCustomWatermark;
    /// <summary>Mirrors MainViewModel.UseCustomWatermark — exposes the master
    /// toggle on the menu surface alongside the watermark combo.</summary>
    public bool UseCustomWatermark
    {
        get => _useCustomWatermark;
        set
        {
            if (this.RaiseAndSetIfChangedReturnsChanged(ref _useCustomWatermark, value))
                UseCustomWatermarkChanged?.Invoke(this, value);
        }
    }
    public void SetUseCustomWatermarkSilent(bool value)
    {
        if (_useCustomWatermark == value) return;
        _useCustomWatermark = value;
        this.RaisePropertyChanged(nameof(UseCustomWatermark));
    }

    private bool _showWatermark;
    /// <summary>Mirrors MainViewModel.ShowWatermark — the master visibility
    /// gate for the on-screen overlay. Without this surfaced in the menu, the
    /// only way to flip it was the right-click context menu, which made
    /// "Use custom watermark" look broken (selection had no visible effect).</summary>
    public bool ShowWatermark
    {
        get => _showWatermark;
        set
        {
            if (this.RaiseAndSetIfChangedReturnsChanged(ref _showWatermark, value))
                ShowWatermarkChanged?.Invoke(this, value);
        }
    }
    public void SetShowWatermarkSilent(bool value)
    {
        if (_showWatermark == value) return;
        _showWatermark = value;
        this.RaisePropertyChanged(nameof(ShowWatermark));
    }

    private bool _overrideRegionWatermark;
    /// <summary>Override checkbox in the watermark band: forces the active
    /// custom watermark over any region-embedded watermark.</summary>
    public bool OverrideRegionWatermark
    {
        get => _overrideRegionWatermark;
        set
        {
            if (this.RaiseAndSetIfChangedReturnsChanged(ref _overrideRegionWatermark, value))
                OverrideRegionWatermarkChanged?.Invoke(this, value);
        }
    }
    public void SetOverrideRegionWatermarkSilent(bool value)
    {
        if (_overrideRegionWatermark == value) return;
        _overrideRegionWatermark = value;
        this.RaisePropertyChanged(nameof(OverrideRegionWatermark));
    }

    // ── Coordinates / Zoom / Iter ─────────────────────────────────────────

    private string _cx = "";
    public string CX { get => _cx; set => this.RaiseAndSetIfChanged(ref _cx, value); }

    private bool _usePipeNotation = FracturingFog.ViewState.CoordNotation.DefaultUsePipe;
    /// <summary>#791 — CX/CY coordinate notation toggle. Default is single-value
    /// (<see cref="FracturingFog.ViewState.CoordNotation.DefaultUsePipe"/> = false);
    /// checked shows / copies pipe-delimited limbs (FF-native lossless form).
    /// Paste always accepts either. Raises <see cref="NotationChanged"/> so the
    /// shell can re-format the on-screen CX/CY immediately.</summary>
    public bool UsePipeNotation
    {
        get => _usePipeNotation;
        set
        {
            this.RaiseAndSetIfChanged(ref _usePipeNotation, value);
            NotationChanged?.Invoke(this, EventArgs.Empty);
        }
    }
    /// <summary>#791 — raised when <see cref="UsePipeNotation"/> flips.</summary>
    public event EventHandler? NotationChanged;

    private string _cy = "";
    public string CY { get => _cy; set => this.RaiseAndSetIfChanged(ref _cy, value); }

    private string _zoom = "1";
    public string Zoom { get => _zoom; set => this.RaiseAndSetIfChanged(ref _zoom, value); }

    private string _iter = "256";
    public string Iter { get => _iter; set => this.RaiseAndSetIfChanged(ref _iter, value); }

    /// <summary>Name of the coord textbox the user is currently editing
    /// (<c>"CX"</c> / <c>"CY"</c> / <c>"Zoom"</c> / <c>"Iter"</c>) or
    /// <c>null</c> when focus is elsewhere. The view writes this on
    /// GotFocus/LostFocus; the host reads it in FrameCompleted so the live
    /// coord refresh doesn't clobber in-progress typing — without this guard,
    /// the value Go reads back is whatever the last render produced, not what
    /// the user just typed.</summary>
    public string? ActiveCoordField { get; set; }

    private bool _suppressIterLock;
    private bool _iterLocked;
    public bool IterLocked
    {
        get => _iterLocked;
        set
        {
            this.RaiseAndSetIfChanged(ref _iterLocked, value);
            if (!_suppressIterLock && int.TryParse(Iter, out var i))
                IterLockChanged?.Invoke(this, new IterLockEventArgs(value, i));
        }
    }

    /// <summary>Update the lock checkbox (and iteration textbox) to mirror a
    /// state set elsewhere (region jump / startup) without re-firing
    /// IterLockChanged back into the shell.</summary>
    public void SetIterLockSilent(bool locked, int iterations)
    {
        _suppressIterLock = true;
        try
        {
            if (iterations > 0)
                Iter = iterations.ToString(System.Globalization.CultureInfo.InvariantCulture);
            IterLocked = locked;
        }
        finally { _suppressIterLock = false; }
    }

    /// <summary>Bulk-update from host. Skips the property that the user is
    /// currently editing — caller passes which textbox has focus (or null)
    /// as <paramref name="activeField"/>. Matches legacy
    /// <c>UpdateCoordBoxes</c> guard.</summary>
    public void UpdateCoords(string cx, string cy, string zoom, string iter, string? activeField = null)
    {
        if (activeField != nameof(CX))   { CX   = cx;   LastPushedCX   = cx;   }
        if (activeField != nameof(CY))   { CY   = cy;   LastPushedCY   = cy;   }
        if (activeField != nameof(Zoom)) { Zoom = zoom; LastPushedZoom = zoom; }
        if (activeField != nameof(Iter)) { Iter = iter; LastPushedIter = iter; }
    }

    /// <summary>Snapshot of the last value the host pushed into each coord
    /// box via <see cref="UpdateCoords"/>. The Go handler skips re-parsing
    /// any field that still equals its last-pushed string — a region jump
    /// formats CX/CY through FormatLimbs (decimal-sum → G29 string), and a
    /// re-parse loses the Lo/Lo2/Lo3 split that the region's original limbs
    /// carried. At deep zoom that round-trip shifts the centre by a visible
    /// fraction of a pixel; skip the parse when the user didn't touch the box.</summary>
    public string? LastPushedCX   { get; private set; }
    public string? LastPushedCY   { get; private set; }
    public string? LastPushedZoom { get; private set; }
    public string? LastPushedIter { get; private set; }

    // #2223 — the live view's turn in degrees (positive = clockwise), shown and set in
    // Navigate → Location. Go applies an edited value; Level clears it.
    private string _turn = "0";
    public string Turn { get => _turn; set => this.RaiseAndSetIfChanged(ref _turn, value); }

    /// <summary>#2223 — the last turn text the host pushed (Go skips an untouched box).</summary>
    public string? LastPushedTurn { get; private set; }

    /// <summary>#2223 — push the live turn into the Turn box (skipped while it has focus).</summary>
    public void UpdateTurn(string turn, string? activeField = null)
    {
        if (activeField == nameof(Turn)) return;
        Turn = turn;
        LastPushedTurn = turn;
    }

    // ── Post-FX sliders ───────────────────────────────────────────────────

    private int _brightness;
    public int Brightness
    {
        get => _brightness;
        set
        {
            int v = Math.Clamp(value, -100, 100);
            this.RaiseAndSetIfChanged(ref _brightness, v);
            this.RaisePropertyChanged(nameof(BrightnessLabel));
            BrightnessSlide?.Invoke(this, v);
        }
    }
    public string BrightnessLabel => $"Brightness: {Brightness}";

    private int _contrast;
    public int Contrast
    {
        get => _contrast;
        set
        {
            int v = Math.Clamp(value, -100, 100);
            this.RaiseAndSetIfChanged(ref _contrast, v);
            this.RaisePropertyChanged(nameof(ContrastLabel));
            ContrastSlide?.Invoke(this, v);
        }
    }
    public string ContrastLabel => $"Contrast: {Contrast}";

    private int _adaptive;
    public int Adaptive
    {
        get => _adaptive;
        set
        {
            int v = Math.Clamp(value, 0, 100);
            this.RaiseAndSetIfChanged(ref _adaptive, v);
            this.RaisePropertyChanged(nameof(AdaptiveLabel));
            AdaptiveSlide?.Invoke(this, v);
        }
    }
    public string AdaptiveLabel => $"Adaptive: {Adaptive}";

    // ── View transform / tonemap (roadmap S2, #389) ──────────────────────────

    /// <summary>The selectable output-stage view transforms, in menu order.
    /// Bound as the ComboBox item source; the enum's ToString is shown.</summary>
    public FracturingFog.Imaging.ViewTransform[] ViewTransformOptions { get; } =
        (FracturingFog.Imaging.ViewTransform[])System.Enum.GetValues(typeof(FracturingFog.Imaging.ViewTransform));

    private FracturingFog.Imaging.ViewTransform _viewTransform;
    /// <summary>Output-stage view transform. Raises <see cref="ViewTransformChanged"/>
    /// so ShellViewModel mirrors it into the live render. None = identity.</summary>
    public FracturingFog.Imaging.ViewTransform ViewTransform
    {
        get => _viewTransform;
        set
        {
            this.RaiseAndSetIfChanged(ref _viewTransform, value);
            this.RaisePropertyChanged(nameof(ExposureEnabled));
            ViewTransformChanged?.Invoke(this, value);
        }
    }

    /// <summary>Exposure is only meaningful once a transform is active; the HUD
    /// greys the slider out at None.</summary>
    public bool ExposureEnabled => _viewTransform != FracturingFog.Imaging.ViewTransform.None;

    private double _exposure;
    /// <summary>Exposure in stops before the transform, -16..16; 0 = neutral.</summary>
    public double Exposure
    {
        get => _exposure;
        set
        {
            double v = Math.Clamp(value, -16.0, 16.0);
            this.RaiseAndSetIfChanged(ref _exposure, v);
            this.RaisePropertyChanged(nameof(ExposureLabel));
            ExposureSlide?.Invoke(this, v);
        }
    }
    public string ExposureLabel => $"Exposure: {Exposure:+0.#;-0.#;0} EV";

    private int _gamma;
    /// <summary>Live image gamma in [-100, 100]; 0 = neutral. No theme default
    /// (themes carry their own baked <c>PaletteGamma</c>), so there is no lock
    /// checkbox — this is a pure viewing adjustment. Raises
    /// <see cref="GammaSlide"/> for ShellViewModel to forward to MainViewModel.</summary>
    public int Gamma
    {
        get => _gamma;
        set
        {
            int v = Math.Clamp(value, -100, 100);
            this.RaiseAndSetIfChanged(ref _gamma, v);
            this.RaisePropertyChanged(nameof(GammaLabel));
            GammaSlide?.Invoke(this, v);
        }
    }
    public string GammaLabel => $"Gamma: {Gamma}";

    private bool _bandDither;
    /// <summary>F11 deband toggle. Raises <see cref="BandDitherToggle"/> for
    /// ShellViewModel to forward to MainViewModel (which flips the
    /// GradientColorMap statics + re-renders).</summary>
    public bool BandDither
    {
        get => _bandDither;
        set
        {
            this.RaiseAndSetIfChanged(ref _bandDither, value);
            BandDitherToggle?.Invoke(this, value);
        }
    }

    private int _bandDitherStrength = 100;
    /// <summary>Deband amplitude in [0,100]; 100 = full ±0.5-LSB. Raises
    /// <see cref="BandDitherStrengthSlide"/>.</summary>
    public int BandDitherStrength
    {
        get => _bandDitherStrength;
        set
        {
            int v = Math.Clamp(value, 0, 100);
            this.RaiseAndSetIfChanged(ref _bandDitherStrength, v);
            BandDitherStrengthSlide?.Invoke(this, v);
        }
    }

    private bool _alphaPreview;
    /// <summary>F10.5 live alpha preview toggle. Raises
    /// <see cref="AlphaPreviewToggle"/> for ShellViewModel to forward to
    /// MainViewModel (checkerboard composite + post-FX repaint).</summary>
    public bool AlphaPreview
    {
        get => _alphaPreview;
        set
        {
            this.RaiseAndSetIfChanged(ref _alphaPreview, value);
            AlphaPreviewToggle?.Invoke(this, value);
        }
    }

    private bool _brightnessLocked;
    /// <summary>Lock brightness against theme-bundle overrides. Mirrors into
    /// MainViewModel.BrightnessLocked via <see cref="BrightnessLockedChanged"/>.
    /// Phase 24b.</summary>
    public bool BrightnessLocked
    {
        get => _brightnessLocked;
        set
        {
            if (this.RaiseAndSetIfChangedReturnsChanged(ref _brightnessLocked, value))
                BrightnessLockedChanged?.Invoke(this, value);
        }
    }
    /// <summary>Raised when the user flips the BrightnessLocked checkbox. ShellViewModel
    /// mirrors the value into <see cref="MainViewModel.BrightnessLocked"/>. Phase 24b.</summary>
    public event System.EventHandler<bool>? BrightnessLockedChanged;

    private bool _contrastLocked;
    /// <summary>Lock contrast against theme-bundle overrides. Phase 24b.</summary>
    public bool ContrastLocked
    {
        get => _contrastLocked;
        set
        {
            if (this.RaiseAndSetIfChangedReturnsChanged(ref _contrastLocked, value))
                ContrastLockedChanged?.Invoke(this, value);
        }
    }
    public event System.EventHandler<bool>? ContrastLockedChanged;

    private bool _adaptiveLocked;
    /// <summary>Lock adaptive against theme-bundle overrides. Phase 24b.</summary>
    public bool AdaptiveLocked
    {
        get => _adaptiveLocked;
        set
        {
            if (this.RaiseAndSetIfChangedReturnsChanged(ref _adaptiveLocked, value))
                AdaptiveLockedChanged?.Invoke(this, value);
        }
    }
    public event System.EventHandler<bool>? AdaptiveLockedChanged;

    private bool _lightingLocked;
    /// <summary>Lock the active Lighting &amp; FX block against theme-bundle
    /// overrides. When true, theme selection won't overwrite the user's
    /// dialled-in lights/AO/fog/tonemap. Phase 24.</summary>
    public bool LightingLocked
    {
        get => _lightingLocked;
        set
        {
            if (this.RaiseAndSetIfChangedReturnsChanged(ref _lightingLocked, value))
                LightingLockedChanged?.Invoke(this, value);
        }
    }
    /// <summary>Raised when the user flips the LightingLocked checkbox so
    /// ShellViewModel can mirror the flag into MainViewModel.LightingLocked.
    /// Phase 24.</summary>
    public event System.EventHandler<bool>? LightingLockedChanged;

    private bool _reliefLocked;
    /// <summary>Lock Relief 3D against region changes. When false (default),
    /// selecting a region turns Relief 3D on/off per that region's saved setting.
    /// When true, relief stays as the user has it regardless of the region.</summary>
    public bool ReliefLocked
    {
        get => _reliefLocked;
        set
        {
            if (this.RaiseAndSetIfChangedReturnsChanged(ref _reliefLocked, value))
                ReliefLockedChanged?.Invoke(this, value);
        }
    }
    /// <summary>Raised when the user flips the Lock Relief 3D checkbox.</summary>
    public event System.EventHandler<bool>? ReliefLockedChanged;

    private bool _adaptiveEnabled = true;
    public bool AdaptiveEnabled { get => _adaptiveEnabled; set => this.RaiseAndSetIfChanged(ref _adaptiveEnabled, value); }

    // ── Adaptive sweep ────────────────────────────────────────────────────
    //
    // Animates the Adaptive slider across the duration using a linear ramp
    // between AdaptiveSweepStart and AdaptiveSweepEnd (#935; default 0..100,
    // same range model as the slideshow's per-leg sweep). Mode selects the curve:
    //   Forward  — Start → End
    //   Reverse  — End → Start
    //   PingPong — Start → End → Start within the duration (split in half)
    //
    // AdaptiveSweepLoop, when true, restarts the cycle on completion so the
    // sweep runs continuously until the user stops it. When false the sweep
    // runs once and stops at its terminal value.
    //
    // Each tick writes through the Adaptive property so the slider UI and
    // Main.Adaptive both stay in sync — the throttled RepaintWithAdaptive in
    // MainViewModel coalesces ticks into a steady render cadence.

    private const int AdaptiveSweepTickMs = 50;

    private AdaptiveSweepMode _adaptiveSweepMode = AdaptiveSweepMode.Forward;
    public AdaptiveSweepMode AdaptiveSweepMode
    {
        get => _adaptiveSweepMode;
        set
        {
            this.RaiseAndSetIfChanged(ref _adaptiveSweepMode, value);
            this.RaisePropertyChanged(nameof(IsForwardMode));
            this.RaisePropertyChanged(nameof(IsReverseMode));
            this.RaisePropertyChanged(nameof(IsPingPongMode));
        }
    }

    public bool IsForwardMode
    {
        get => AdaptiveSweepMode == AdaptiveSweepMode.Forward;
        set { if (value) AdaptiveSweepMode = AdaptiveSweepMode.Forward; }
    }
    public bool IsReverseMode
    {
        get => AdaptiveSweepMode == AdaptiveSweepMode.Reverse;
        set { if (value) AdaptiveSweepMode = AdaptiveSweepMode.Reverse; }
    }
    public bool IsPingPongMode
    {
        get => AdaptiveSweepMode == AdaptiveSweepMode.PingPong;
        set { if (value) AdaptiveSweepMode = AdaptiveSweepMode.PingPong; }
    }

    private bool _adaptiveSweepLoop;
    public bool AdaptiveSweepLoop
    {
        get => _adaptiveSweepLoop;
        set => this.RaiseAndSetIfChanged(ref _adaptiveSweepLoop, value);
    }

    private double _adaptiveSweepDurationSeconds = 5.0;
    public double AdaptiveSweepDurationSeconds
    {
        get => _adaptiveSweepDurationSeconds;
        set => this.RaiseAndSetIfChanged(
            ref _adaptiveSweepDurationSeconds,
            Math.Clamp(value, 0.25, 600.0));
    }

    private int _adaptiveSweepStart;
    /// <summary>Low end of the HE sweep range (0..100, default 0) (#935).</summary>
    public int AdaptiveSweepStart
    {
        get => _adaptiveSweepStart;
        set => this.RaiseAndSetIfChanged(ref _adaptiveSweepStart, Math.Clamp(value, 0, 100));
    }

    private int _adaptiveSweepEnd = 100;
    /// <summary>High end of the HE sweep range (0..100, default 100) (#935).</summary>
    public int AdaptiveSweepEnd
    {
        get => _adaptiveSweepEnd;
        set => this.RaiseAndSetIfChanged(ref _adaptiveSweepEnd, Math.Clamp(value, 0, 100));
    }

    private bool _isAdaptiveSweeping;
    public bool IsAdaptiveSweeping
    {
        get => _isAdaptiveSweeping;
        private set
        {
            this.RaiseAndSetIfChanged(ref _isAdaptiveSweeping, value);
            this.RaisePropertyChanged(nameof(AdaptiveSweepButtonLabel));
        }
    }

    public string AdaptiveSweepButtonLabel => IsAdaptiveSweeping ? "Stop Sweep" : "HE Sweep";

    private DispatcherTimer? _adaptiveSweepTimer;
    private DateTime _adaptiveSweepStartedUtc;
    private double _adaptiveSweepDurationMsSnapshot;
    // Shared-curve (Models) mode snapshot; the VM enum above is the UI's own
    // radio-button model, mapped once at Start.
    private FracturingFog.Models.AdaptiveSweepMode _adaptiveSweepActiveMode;
    private bool _adaptiveSweepActiveLoop;
    private int _adaptiveSweepActiveStart;
    private int _adaptiveSweepActiveEnd = 100;

    private void ToggleAdaptiveSweep()
    {
        if (IsAdaptiveSweeping) StopAdaptiveSweep();
        else                    StartAdaptiveSweep();
    }

    private void StartAdaptiveSweep()
    {
        if (IsAdaptiveSweeping) return;
        _adaptiveSweepDurationMsSnapshot = Math.Max(250.0, AdaptiveSweepDurationSeconds * 1000.0);
        _adaptiveSweepStartedUtc = AnimationClock.UtcNow;
        _adaptiveSweepActiveMode = AdaptiveSweepMode switch
        {
            AdaptiveSweepMode.Reverse  => FracturingFog.Models.AdaptiveSweepMode.Reverse,
            AdaptiveSweepMode.PingPong => FracturingFog.Models.AdaptiveSweepMode.PingPong,
            _                          => FracturingFog.Models.AdaptiveSweepMode.Forward,
        };
        _adaptiveSweepActiveLoop = AdaptiveSweepLoop;
        _adaptiveSweepActiveStart = AdaptiveSweepStart;
        _adaptiveSweepActiveEnd = AdaptiveSweepEnd;
        Adaptive = AdaptiveSweepMath.Initial(_adaptiveSweepActiveStart, _adaptiveSweepActiveEnd, _adaptiveSweepActiveMode);
        IsAdaptiveSweeping = true;

        // Render priority (not Background): Background is the lowest dispatch
        // tier and gets starved when the shell is busy with layout / status
        // bar / binding updates at large window sizes — that's the visible
        // sweep stutter at high resolutions. Render runs after input but
        // ahead of idle work, so 50 ms tick fires reliably without
        // monopolising the UI thread.
        _adaptiveSweepTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(AdaptiveSweepTickMs),
            DispatcherPriority.Render,
            OnAdaptiveSweepTick);
        _adaptiveSweepTimer.Start();
        AnimationClock.Started(this, "adaptive", StopAdaptiveSweep);   // #1245
    }

    private void StopAdaptiveSweep()
    {
        AnimationClock.Ended(this, "adaptive");
        _adaptiveSweepTimer?.Stop();
        _adaptiveSweepTimer = null;
        IsAdaptiveSweeping = false;
    }

    private void OnAdaptiveSweepTick(object? sender, EventArgs e)
    {
        double elapsedMs = (AnimationClock.UtcNow - _adaptiveSweepStartedUtc).TotalMilliseconds;
        double t = elapsedMs / _adaptiveSweepDurationMsSnapshot;

        if (t >= 1.0)
        {
            if (_adaptiveSweepActiveLoop)
            {
                // Restart the cycle; don't stop. Re-anchor start so phase
                // stays smooth across the wrap.
                _adaptiveSweepStartedUtc = AnimationClock.UtcNow;
                Adaptive = AdaptiveSweepMath.Initial(_adaptiveSweepActiveStart, _adaptiveSweepActiveEnd, _adaptiveSweepActiveMode);
                return;
            }
            Adaptive = AdaptiveSweepMath.Terminal(_adaptiveSweepActiveStart, _adaptiveSweepActiveEnd, _adaptiveSweepActiveMode);
            StopAdaptiveSweep();
            return;
        }

        Adaptive = AdaptiveSweepMath.Value(t, _adaptiveSweepActiveStart, _adaptiveSweepActiveEnd, _adaptiveSweepActiveMode);
    }

    /// <summary>Programmatic setter that does NOT raise the BrightnessSlide
    /// event. Used by theme-switch snap so the slider mirrors the theme's
    /// default without round-tripping back to the renderer.</summary>
    public void SetBrightnessSilent(int value)
    {
        int v = Math.Clamp(value, -100, 100);
        if (_brightness == v) return;
        _brightness = v;
        this.RaisePropertyChanged(nameof(Brightness));
        this.RaisePropertyChanged(nameof(BrightnessLabel));
    }

    public void SetContrastSilent(int value)
    {
        int v = Math.Clamp(value, -100, 100);
        if (_contrast == v) return;
        _contrast = v;
        this.RaisePropertyChanged(nameof(Contrast));
        this.RaisePropertyChanged(nameof(ContrastLabel));
    }

    public void SetAdaptiveSilent(int value)
    {
        int v = Math.Clamp(value, 0, 100);
        if (_adaptive == v) return;
        _adaptive = v;
        this.RaisePropertyChanged(nameof(Adaptive));
        this.RaisePropertyChanged(nameof(AdaptiveLabel));
    }

    public void SetGammaSilent(int value)
    {
        int v = Math.Clamp(value, -100, 100);
        if (_gamma == v) return;
        _gamma = v;
        this.RaisePropertyChanged(nameof(Gamma));
        this.RaisePropertyChanged(nameof(GammaLabel));
    }

    public void SetBandDitherSilent(bool value)
    {
        if (_bandDither == value) return;
        _bandDither = value;
        this.RaisePropertyChanged(nameof(BandDither));
    }

    public void SetBandDitherStrengthSilent(int value)
    {
        int v = Math.Clamp(value, 0, 100);
        if (_bandDitherStrength == v) return;
        _bandDitherStrength = v;
        this.RaisePropertyChanged(nameof(BandDitherStrength));
    }

    // ── Toggles ──────────────────────────────────────────────────────────

    private bool _showStatusBar = true;
    public bool ShowStatusBar
    {
        get => _showStatusBar;
        set
        {
            this.RaiseAndSetIfChanged(ref _showStatusBar, value);
            StatusBarToggled?.Invoke(this, value);
        }
    }

    private bool _showGrid;
    public bool ShowGrid
    {
        get => _showGrid;
        set
        {
            this.RaiseAndSetIfChanged(ref _showGrid, value);
            GridToggled?.Invoke(this, value);
        }
    }

    // #1559 — grid label precision. Persisted (GridLabelPrefsStore); the shell
    // pushes the settings to the render host on every change.
    private GridLabelSettings _gridLabels = GridLabelPrefsStore.Load();
    public GridLabelSettings GridLabels => _gridLabels;

    private static readonly IReadOnlyList<GridLabelMode> s_gridLabelModes =
        (GridLabelMode[])Enum.GetValues(typeof(GridLabelMode));
    public IReadOnlyList<GridLabelMode> GridLabelModes => s_gridLabelModes;

    public GridLabelMode GridLabelMode
    {
        get => _gridLabels.Mode;
        set
        {
            if (value == _gridLabels.Mode) return;
            SetGridLabels(_gridLabels with { Mode = value });
            this.RaisePropertyChanged(nameof(GridLabelDigitsEnabled));
        }
    }

    /// <summary>Decimals (Fixed) or significant figures (Scientific).</summary>
    public int GridLabelDigits
    {
        get => _gridLabels.Digits;
        set
        {
            int v = Math.Clamp(value, GridLabelSettings.MinDigits, GridLabelSettings.MaxDigits);
            if (v == _gridLabels.Digits) return;
            SetGridLabels(_gridLabels with { Digits = v });
        }
    }

    public bool GridLabelDigitsEnabled =>
        _gridLabels.Mode is GridLabelMode.Fixed or GridLabelMode.Scientific;

    private void SetGridLabels(GridLabelSettings s)
    {
        _gridLabels = s;
        this.RaisePropertyChanged(nameof(GridLabelMode));
        this.RaisePropertyChanged(nameof(GridLabelDigits));
        GridLabelPrefsStore.Save(s);
        GridLabelsChanged?.Invoke(this, s);
    }

    // Diagnostic — bypass BLA + SA on legacy MandelbrotCalculator HP path.
    // Used to isolate deep-zoom pixelation regressions. Wire to RenderHost
    // via shell event handler.
    private bool _bypassAcceleration;
    public bool BypassAcceleration
    {
        get => _bypassAcceleration;
        set
        {
            this.RaiseAndSetIfChanged(ref _bypassAcceleration, value);
            RaiseDiagnostics();
            BypassAccelerationToggled?.Invoke(this, value);
        }
    }

    private bool _bypassSeriesApproximation;
    public bool BypassSeriesApproximation
    {
        get => _bypassSeriesApproximation;
        set
        {
            this.RaiseAndSetIfChanged(ref _bypassSeriesApproximation, value);
            RaiseDiagnostics();
            BypassSeriesApproximationToggled?.Invoke(this, value);
        }
    }

    private bool _bypassDdBla;
    public bool BypassDdBla
    {
        get => _bypassDdBla;
        set
        {
            this.RaiseAndSetIfChanged(ref _bypassDdBla, value);
            RaiseDiagnostics();
            BypassDdBlaToggled?.Invoke(this, value);
        }
    }

    // SM-2 — deep-zoom rebasing A/B toggle. Rebasing is ON by default (≈100×
    // faster at extreme zoom, matching the QD render); this "Bypass Rebasing"
    // toggle turns it OFF to fall back to the legacy per-pixel QD/OD path, so
    // the checked = disabled convention matches the other Bypass toggles.
    private bool _bypassRebasing;
    public bool BypassRebasing
    {
        get => _bypassRebasing;
        set
        {
            this.RaiseAndSetIfChanged(ref _bypassRebasing, value);
            RaiseDiagnostics();
            BypassRebasingToggled?.Invoke(this, value);
        }
    }

    /// <summary>#2504 — a deep-zoom bypass is on: the rail's dot and the words in the status bar.</summary>
    public bool DiagnosticsOn => _bypassAcceleration || _bypassSeriesApproximation || _bypassDdBla || _bypassRebasing;

    public string DiagnosticsText => "Diagnostics on: " + string.Join(", ", new[]
    {
        _bypassAcceleration ? "BLA + SA" : null, _bypassSeriesApproximation ? "SA" : null,
        _bypassDdBla ? "DD-BLA" : null, _bypassRebasing ? "rebasing" : null,
    }.Where(x => x != null)) + " bypassed";

    private void RaiseDiagnostics()
    {
        this.RaisePropertyChanged(nameof(DiagnosticsOn));
        this.RaisePropertyChanged(nameof(DiagnosticsText));
    }

    // GPU compute (shallow FP32 Mandelbrot path) on/off. Mirrors Ctrl+G.
    // Checked = attempt GPU compute; the shell writes the host's *actual*
    // state back via SetGpuComputeState so the box clears when the backend
    // can't engage — no GPU kernel factory, or a session whose factory found no
    // device (D3D11 or Vulkan; #288) — matching the "didn't engage" reflection
    // MainViewModel.UseGpuCompute already does.
    private bool _useGpuCompute;
    public bool UseGpuCompute
    {
        get => _useGpuCompute;
        set
        {
            this.RaiseAndSetIfChanged(ref _useGpuCompute, value);
            UseGpuComputeToggled?.Invoke(this, value);
        }
    }

    // #1333 — dynamic preview resolution: the first interactive stage's size
    // follows the measured frame cost (host DynamicResolution). The shell pushes
    // the host's values in at startup and forwards edits.
    private bool _dynamicPreviewResolution = true;
    public bool DynamicPreviewResolution
    {
        get => _dynamicPreviewResolution;
        set
        {
            if (_dynamicPreviewResolution == value) return;
            this.RaiseAndSetIfChanged(ref _dynamicPreviewResolution, value);
            DynamicPreviewResolutionToggled?.Invoke(this, value);
        }
    }

    private double _interactiveTargetMs = 33.0;
    /// <summary>#1333 — interactive frame-time target, ms (4 … 500).</summary>
    public double InteractiveTargetMs
    {
        get => _interactiveTargetMs;
        set
        {
            double v = Math.Clamp(value, 4.0, 500.0);
            if (_interactiveTargetMs == v) return;
            this.RaiseAndSetIfChanged(ref _interactiveTargetMs, v);
            InteractiveTargetMsChanged?.Invoke(this, v);
        }
    }

    /// <summary>#1333 — load the host's values without re-firing the events.</summary>
    public void SetDynamicResolutionState(bool enabled, double targetMs)
    {
        _dynamicPreviewResolution = enabled;
        _interactiveTargetMs = targetMs;
        this.RaisePropertyChanged(nameof(DynamicPreviewResolution));
        this.RaisePropertyChanged(nameof(InteractiveTargetMs));
    }

    // #1337 — temporal AO / shadow reuse on the live 3D view (host TemporalLighting3D).
    private bool _temporalLighting3D;
    public bool TemporalLighting3D
    {
        get => _temporalLighting3D;
        set
        {
            if (_temporalLighting3D == value) return;
            this.RaiseAndSetIfChanged(ref _temporalLighting3D, value);
            TemporalLighting3DToggled?.Invoke(this, value);
        }
    }

    /// <summary>#1337 — load the host's value without re-firing the event.</summary>
    public void SetTemporalLighting3DState(bool enabled)
    {
        _temporalLighting3D = enabled;
        this.RaisePropertyChanged(nameof(TemporalLighting3D));
    }

    // #2197 — the arithmetic of the physics families' live frames on the GPU (host LivePhysicsPrecision).
    private static readonly string[] s_livePhysicsPrecisionChoices =
        { "Auto", "fp32 always", "Double" };
    /// <summary>#2197 — the choices, in <see cref="LivePrecision"/> order.</summary>
    public IReadOnlyList<string> LivePhysicsPrecisionChoices => s_livePhysicsPrecisionChoices;
    private int _livePhysicsPrecisionIndex;
    public int LivePhysicsPrecisionIndex
    {
        get => _livePhysicsPrecisionIndex;
        set
        {
            if (value < 0 || value >= s_livePhysicsPrecisionChoices.Length || _livePhysicsPrecisionIndex == value) return;
            this.RaiseAndSetIfChanged(ref _livePhysicsPrecisionIndex, value);
            LivePhysicsPrecisionChanged?.Invoke(this, (LivePrecision)value);
        }
    }

    /// <summary>#2197 — load the host's value without re-firing the event.</summary>
    public void SetLivePhysicsPrecisionState(LivePrecision precision)
    {
        _livePhysicsPrecisionIndex = (int)precision;
        this.RaisePropertyChanged(nameof(LivePhysicsPrecisionIndex));
    }

    // #1336 — the baked distance field for 3D camera moves (host DistanceFieldCache3D).
    private bool _distanceFieldCache3D;
    public bool DistanceFieldCache3D
    {
        get => _distanceFieldCache3D;
        set
        {
            if (_distanceFieldCache3D == value) return;
            this.RaiseAndSetIfChanged(ref _distanceFieldCache3D, value);
            DistanceFieldCache3DToggled?.Invoke(this, value);
        }
    }

    /// <summary>#1336 — load the host's value without re-firing the event.</summary>
    public void SetDistanceFieldCache3DState(bool enabled)
    {
        _distanceFieldCache3D = enabled;
        this.RaisePropertyChanged(nameof(DistanceFieldCache3D));
    }

    // #1493 / #1787 — GPU deep zoom (perturbation) on / off, next to GPU compute.
    // Checked = the deep-zoom frames go to the GPU. The shell applies it
    // (MandelbrotCalculator.SetGpuPerturbationFromUser, which also re-arms the session
    // latch) and writes the effective state back with SetGpuDeepZoomState. Disabled,
    // with the reason as its tooltip, when the device can't do deep zoom at all.
    private bool _useGpuDeepZoom;
    public bool UseGpuDeepZoom
    {
        get => _useGpuDeepZoom;
        set
        {
            this.RaiseAndSetIfChanged(ref _useGpuDeepZoom, value);
            UseGpuDeepZoomToggled?.Invoke(this, value);
        }
    }

    private bool _gpuDeepZoomAvailable = true;
    /// <summary>#1787 — the device can run deep zoom on the GPU.</summary>
    public bool GpuDeepZoomAvailable
    {
        get => _gpuDeepZoomAvailable;
        private set => this.RaiseAndSetIfChanged(ref _gpuDeepZoomAvailable, value);
    }

    public const string GpuDeepZoomTip =
        "Run deep-zoom frames (past zoom 1e4) on the GPU with the perturbation kernels. On a GPU with weak fp64 " +
        "(e.g. GeForce GT 710) this can be several times slower than the CPU (9e24 Deep Mini, 960\u00d7540: GPU 4.5 s, CPU 0.85 s); " +
        "the too-slow abort (FF_GPU_PERTURB_BUDGET_MS) then hands such frames back to the CPU for the rest of the session, " +
        "and turning this on again re-arms it. Unticking it turns GPU deep zoom off for this session, even where the calibration measured the GPU faster. " +
        "Launch default: the deep-route calibration's measurement, else FF_GPU_PERTURB=1 / --renderer vulkan. Not saved between sessions.";

    private string _gpuDeepZoomTooltip = GpuDeepZoomTip;
    /// <summary>#1787 — the tooltip: the explanation, or why the device can't.</summary>
    public string GpuDeepZoomTooltip
    {
        get => _gpuDeepZoomTooltip;
        private set => this.RaiseAndSetIfChanged(ref _gpuDeepZoomTooltip, value);
    }

    /// <summary>#1787 — load the effective state without re-firing the event.</summary>
    public void SetGpuDeepZoomState(bool actual, string? unavailableReason)
    {
        GpuDeepZoomAvailable = unavailableReason == null;
        GpuDeepZoomTooltip = unavailableReason == null ? GpuDeepZoomTip : "Unavailable: " + unavailableReason;
        if (_useGpuDeepZoom == actual) return;
        _useGpuDeepZoom = actual;
        this.RaisePropertyChanged(nameof(UseGpuDeepZoom));
    }

    private string _deepRouteSummary = "";
    /// <summary>#1787 — the stored deep-route calibration, for the Control Center.</summary>
    public string DeepRouteSummary
    {
        get => _deepRouteSummary;
        set => this.RaiseAndSetIfChanged(ref _deepRouteSummary, value);
    }

    /// <summary>Push the host's actual GPU-compute state onto the checkbox
    /// without re-firing <see cref="UseGpuComputeToggled"/>. Called by the
    /// shell after a toggle (read-back), on startup (initial sync), and from
    /// the Ctrl+G key path so the box and the hotkey stay in lock-step.</summary>
    public void SetGpuComputeState(bool actual)
    {
        if (_useGpuCompute == actual) return;
        _useGpuCompute = actual;
        this.RaisePropertyChanged(nameof(UseGpuCompute));
    }

    // ── Commands ──────────────────────────────────────────────────────────

    public ReactiveCommand<Unit, Unit> ResetCommand { get; }
    public ReactiveCommand<Unit, Unit> SpanCommand { get; }
    public ReactiveCommand<Unit, Unit> ScreenshotCommand { get; }
    public ReactiveCommand<Unit, Unit> WallpaperCommand { get; }
    public ReactiveCommand<Unit, Unit> PosterCommand { get; }
    public ReactiveCommand<Unit, Unit> SlideshowCommand { get; }
    public ReactiveCommand<Unit, Unit> VideoCommand { get; }
    public ReactiveCommand<Unit, Unit> CloseProgramCommand { get; }
    public ReactiveCommand<Unit, Unit> HelpCommand { get; }
    public ReactiveCommand<Unit, Unit> CloseCommand { get; }
    public ReactiveCommand<Unit, Unit> CopyCoordsCommand { get; }
    public ReactiveCommand<Unit, Unit> GoCommand { get; }
    /// <summary>#2223 — clear the live view's turn.</summary>
    public ReactiveCommand<Unit, Unit> LevelViewCommand { get; }
    public ReactiveCommand<Unit, Unit> FlipCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveViewCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteRegionCommand { get; }
    public ReactiveCommand<Unit, Unit> ExportRegionsCommand { get; }
    public ReactiveCommand<Unit, Unit> ImportRegionsCommand { get; }
    public ReactiveCommand<Unit, Unit> ExportThemeCommand { get; }
    public ReactiveCommand<Unit, Unit> ImportThemeCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteThemeCommand { get; }
    public ReactiveCommand<Unit, Unit> ReloadThemesCommand { get; }
    public ReactiveCommand<Unit, Unit> EditThemeCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveLightingToThemeCommand { get; }
    public ReactiveCommand<Unit, Unit> SlideshowSettingsCommand { get; }
    /// <summary>#789 slice B — "Travel to location…" (plan a course + start).</summary>
    public ReactiveCommand<Unit, Unit> TravelCommand { get; }
    public ReactiveCommand<Unit, Unit> AppSettingsCommand { get; }
    public ReactiveCommand<Unit, Unit> AudioSettingsCommand { get; }
    public ReactiveCommand<Unit, Unit> ServerCommand { get; }
    public ReactiveCommand<Unit, Unit> ClientCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleAdaptiveSweepCommand { get; }
    public ReactiveCommand<Unit, Unit> EditWatermarkCommand { get; }
    /// <summary>Animation Roadmap Phase 3c — opens the Animation Editor.</summary>
    public ReactiveCommand<Unit, Unit> EditAnimationCommand { get; }
    /// <summary>Scene Engine Roadmap Phase S5 — opens the Scene Editor.</summary>
    public ReactiveCommand<Unit, Unit> EditSceneCommand { get; }
    public ReactiveCommand<Unit, Unit> FfmpegSetupCommand { get; }
    public ReactiveCommand<Unit, Unit> OidnSetupCommand { get; }   // #1338
    /// <summary>#1787 — re-run the deep-zoom route calibration (background).</summary>
    public ReactiveCommand<Unit, Unit> RerunDeepRouteCalibrationCommand { get; }
    /// <summary>#1787 — forget the stored calibration (today's defaults apply).</summary>
    public ReactiveCommand<Unit, Unit> ResetDeepRouteCalibrationCommand { get; }
    public ReactiveCommand<Unit, Unit> AppDataLocationCommand { get; }

    // ── Events ────────────────────────────────────────────────────────────

    public event EventHandler? ResetClick;
    public event EventHandler? SpanClick;
    public event EventHandler? ScreenshotClick;
    /// <summary>User clicked the "Wallpaper" button — render an image sized to
    /// the union of every connected monitor's pixel bounds, regardless of the
    /// current window state. Works around the GNOME/Wayland limitation where
    /// Span mode cannot overlay the top bar + dock across multiple monitors.</summary>
    public event EventHandler? WallpaperClick;
    public event EventHandler? PosterClick;
    public event EventHandler? SlideshowClick;
    public event EventHandler? VideoClick;
    public event EventHandler? CloseProgramClick;
    public event EventHandler? HelpClick;
    public event EventHandler? CloseClick;
    public event EventHandler? CopyCoordsClick;
    public event EventHandler? GoClick;
    public event EventHandler? LevelViewClick;   // #2223
    public event EventHandler? FlipClick;
    public event EventHandler? SaveViewClick;
    public event EventHandler? DeleteRegionClick;
    public event EventHandler? ExportRegionsClick;
    public event EventHandler? ImportRegionsClick;
    public event EventHandler? ExportThemeClick;
    public event EventHandler? ImportThemeClick;
    public event EventHandler? DeleteThemeClick;
    public event EventHandler? ReloadThemesClick;
    public event EventHandler? EditThemeClick;
    /// <summary>
    /// Phase 9b/24b — user clicked "Save Lighting → Theme" in Color Themes
    /// section. Payload = currently selected theme name (may be empty). Host
    /// snapshots <c>FractalParameters.Lighting</c> into the user theme's
    /// <c>LightingPreset</c> and shows a status banner with the outcome.
    /// </summary>
    public event EventHandler<string>? SaveLightingToThemeClick;
    public event EventHandler? SlideshowSettingsClick;
    /// <summary>#789 slice B — raised by <see cref="TravelCommand"/>.</summary>
    public event EventHandler? TravelClick;
    /// <summary>Open the general application-settings dialog (animated-param
    /// ceiling override, and future app-global settings).</summary>
    public event EventHandler? AppSettingsClick;
    /// <summary>Raised by <see cref="AudioSettingsCommand"/> — opens the
    /// Audio-Reactive settings dialog standalone (not only via Slideshow).</summary>
    public event EventHandler? AudioSettingsClick;
    public event EventHandler? ServerClick;
    public event EventHandler? ClientClick;
    public event EventHandler? EditWatermarkClick;
    /// <summary>Animation Roadmap Phase 3c — user clicked "Edit Animation…"
    /// in the menu. Shell opens the Animation Editor dialog.</summary>
    public event EventHandler? EditAnimationClick;
    /// <summary>Scene Engine Roadmap Phase S5 — user clicked "Edit Scene…"
    /// in the menu. Shell opens the Scene Editor dialog.</summary>
    public event EventHandler? EditSceneClick;
    public event EventHandler? FfmpegSetupClick;
    public event EventHandler? OidnSetupClick;   // #1338
    public event EventHandler? RerunDeepRouteCalibrationClick;   // #1787
    public event EventHandler? ResetDeepRouteCalibrationClick;   // #1787
    public event EventHandler? AppDataLocationClick;

    public event EventHandler<string>? RegionComboChanged;
    public event EventHandler<string>? ColorThemeChanged;
    public event EventHandler<string>? ResolutionChanged;
    public event EventHandler<string>? QualityChanged;
    public event EventHandler<string?>? WatermarkChanged;
    public event EventHandler<bool>? UseCustomWatermarkChanged;
    public event EventHandler<bool>? OverrideRegionWatermarkChanged;
    public event EventHandler<bool>? ShowWatermarkChanged;

    public event EventHandler<int>? BrightnessSlide;
    public event EventHandler<int>? ContrastSlide;
    public event EventHandler<int>? AdaptiveSlide;
    public event EventHandler<FracturingFog.Imaging.ViewTransform>? ViewTransformChanged;
    public event EventHandler<double>? ExposureSlide;
    public event EventHandler<int>? GammaSlide;
    public event EventHandler<bool>? BandDitherToggle;
    public event EventHandler<int>? BandDitherStrengthSlide;
    public event EventHandler<bool>? AlphaPreviewToggle;

    public event EventHandler<bool>? StatusBarToggled;
    public event EventHandler<bool>? GridToggled;
    public event EventHandler<GridLabelSettings>? GridLabelsChanged;
    public event EventHandler<int?>? AaSamplesChanged;   // #2027
    public event EventHandler<bool>? BypassAccelerationToggled;
    public event EventHandler<bool>? BypassSeriesApproximationToggled;
    public event EventHandler<bool>? BypassDdBlaToggled;
    public event EventHandler<bool>? BypassRebasingToggled;
    public event EventHandler<bool>? UseGpuComputeToggled;
    /// <summary>#1493 / #1787 — the GPU deep zoom checkbox was toggled by the user.</summary>
    public event EventHandler<bool>? UseGpuDeepZoomToggled;
    public event EventHandler<bool>? DynamicPreviewResolutionToggled;   // #1333
    public event EventHandler<double>? InteractiveTargetMsChanged;      // #1333
    public event EventHandler<bool>? TemporalLighting3DToggled;         // #1337
    public event EventHandler<LivePrecision>? LivePhysicsPrecisionChanged;   // #2197
    public event EventHandler<bool>? DistanceFieldCache3DToggled;       // #1336

    public event EventHandler<IterLockEventArgs>? IterLockChanged;
}

public sealed class IterLockEventArgs : EventArgs
{
    public IterLockEventArgs(bool locked, int currentIter)
    {
        Locked = locked;
        CurrentIter = currentIter;
    }
    public bool Locked { get; }
    public int CurrentIter { get; }
}

public enum AdaptiveSweepMode
{
    Forward,
    Reverse,
    PingPong,
}
