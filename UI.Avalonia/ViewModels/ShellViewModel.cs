// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/ShellViewModel.cs
//
// Step E of the Phase 2.3 MainForm cut plan. Top-level composition VM the
// Avalonia MainWindow.axaml binds to. Owns:
//
//   • MainViewModel              — state + render-host orchestration
//   • FloatingMenuViewModel      — main floating control panel
//   • Lazy dialog VMs            — ColorThemeEditor, Help Centre,
//                                   FractalParams, UserEquation, UserBulb,
//                                   ImagePalette, Sandbox, AudioSettings,
//                                   SlideshowSettings
//
// Host-provided services (constructed by the WinExe bootstrapper and
// passed in):
//
//   • IFractalRenderHost          — the render host that owns the renderer
//                                    and 11 calculators
//   • IFractalInputController     — input controller mutating the view state
//   • IColorThemeService          — bridge to ColorPalette + UserColorThemeLibrary
//   • IPaletteExtractionService   — bridge to BitmapSampler + KMeans / etc.
//   • IHelpContentProvider        — program name + live system info for
//                                    the Help Centre's Hardware page
//
// The ShellViewModel never touches System.Drawing or Vortice directly;
// it talks only to the interfaces above + the child VMs.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;
using Avalonia.Threading;
using FracturingFog.Audio;
using FracturingFog.Help;
using FracturingFog.Imaging;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Slideshow;
using FracturingFog.ViewState;
using FracturingFog.UI.Avalonia.Slideshow;
using FracturingFog.UI.Avalonia.ViewModels.Animation;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class ShellViewModel : ViewModelBase, IDisposable
{
    private readonly IColorThemeService _themeService;
    private readonly IPaletteExtractionService? _paletteService;
    private readonly IHelpContentProvider _helpProvider;

    /// <summary>Asset Manager sources (Sub-goal A). Injected by the host because
    /// the IAssetSource adapters live in Engine, which UI.Avalonia doesn't
    /// reference. Null/empty when the host wires no sources.</summary>
    private readonly System.Collections.Generic.IReadOnlyList<FracturingFog.Abstractions.Assets.IAssetSource> _assetSources;

    /// <summary>True while the host window is in borderless multi-monitor
    /// span mode. Toggled by the FloatingMenu Span button.</summary>
    private bool _isSpanning;

    /// <summary>Avalonia slideshow cycler. Lazily created on first Start.</summary>
    private SlideshowEngine? _slideshow;

    /// <summary>#789 slice B — ordered "travel to location" course consumed by
    /// the next slideshow start, then cleared. Null = ordinary random slideshow.</summary>
    private IReadOnlyList<string>? _pendingTravelCourse;

    /// <summary>Raised when the user asks to plan a travel course (the host shows
    /// the "Travel to…" dialog, then calls <see cref="StartTravelSlideshow"/>).</summary>
    public event EventHandler? TravelToRequested;

    /// <summary>#2081 — the Output profile's Record was on when this Image /
    /// Animation slideshow started: the first <see cref="SlideshowEngine.LegShown"/>
    /// starts the instant recorder (owned by the run, so Stopped ends it).</summary>
    private bool _slideshowRecordPending;

    /// <summary>Host-supplied hook invoked when an audio-reactive slideshow
    /// starts. The host (main WinExe) owns the AudioEngine lifecycle; this
    /// callback should start the engine if not already running and return
    /// its live <see cref="IBeatSource"/>. Null when no audio backend is
    /// wired (Avalonia-only test hosts) — slideshow falls back to plain
    /// wall-clock timing in that case.</summary>
    public Func<IBeatSource?>? StartAudioReactive { get; set; }

    /// <summary>#1670 — relaunch Fracturing Fog at the current view (the Environment panel's
    /// Restart). Set by the bootstrap; resolves false when the restart was cancelled or could
    /// not start.</summary>
    public Func<Task<bool>>? RestartAppAsync { get; set; }

    /// <summary>Companion to <see cref="StartAudioReactive"/>: host stops
    /// the AudioEngine when the slideshow ends.</summary>
    public Action? StopAudioReactive { get; set; }

    /// <summary>#277 — host hook that re-evaluates whether any audio-reactive
    /// consumer is active and starts or stops audio capture to match. Idempotent;
    /// call after any consumer toggles on or off. Set by the bootstrap; null in
    /// headless / test hosts. Replaces the old "left warm forever" behaviour that
    /// left a File source playing after every consumer turned off.</summary>
    public Action? ReconcileAudioCapture { get; set; }

    /// <summary>#277 — true while a scene with audio-reactive tracks is playing.
    /// Feeds the bootstrap's audio-capture demand predicate so scene audio stops
    /// with the scene.</summary>
    public bool SceneAudioActive { get; private set; }

    /// <summary>Beat-skip cadence pushed onto the SlideshowEngine when an
    /// audio-reactive slideshow starts. Host loads from
    /// <c>AudioSettingsStore</c>; <c>(8, 32)</c> matches the legacy default.</summary>
    public Func<(int BeatsPerTheme, int BeatsPerRegion, double FadeBeats)>? GetAudioBeatCadence { get; set; }

    /// <summary>Video Zoom engine — the same concrete object as the render
    /// host (FractalRenderHost implements both IFractalRenderHost and
    /// IVideoZoomController). Null only if the host doesn't implement it.</summary>
    private readonly IVideoZoomController? _video;

    /// <summary>Instant-record engine (#944/#945) — the same concrete host.
    /// Null only if the host doesn't implement it.</summary>
    private readonly ILiveRecordingController? _liveRec;

    private int _mathRefreshPosted;   // #1761 — a frame refresh is waiting on the UI thread

    public ShellViewModel(
        IFractalRenderHost renderHost,
        IFractalInputController input,
        IColorThemeService themeService,
        IHelpContentProvider helpProvider,
        IPaletteExtractionService? paletteService = null,
        System.Collections.Generic.IReadOnlyList<FracturingFog.Abstractions.Assets.IAssetSource>? assetSources = null)
    {
        if (renderHost == null) throw new ArgumentNullException(nameof(renderHost));
        if (input == null) throw new ArgumentNullException(nameof(input));
        _themeService = themeService ?? throw new ArgumentNullException(nameof(themeService));
        _helpProvider = helpProvider ?? throw new ArgumentNullException(nameof(helpProvider));
        _paletteService = paletteService;
        _assetSources = assetSources ?? System.Array.Empty<FracturingFog.Abstractions.Assets.IAssetSource>();

        Main = new MainViewModel(renderHost, input);

        // #1549 — Math Plane object editor: the Control Center section VM and the
        // render surface's edit handler (inactive unless the render is Math Plane).
        // #1757 — editor drags and orbits are pointer-driven: paced like the pan.
        MathPlane = new MathPlaneSectionViewModel(Main.ViewState, Main.RequestInteractiveRender,
            () => Main.SelectedFractalType = FractalType.MathPlane);
        // #1716 — the Math Plane 3D section / editor; both editors share the input
        // controller's edit slot through a chain (each ignores the other's type).
        MathPlane3D = new MathPlane3DSectionViewModel(Main.ViewState, Main.RequestInteractiveRender,
            () => Main.SelectedFractalType = FractalType.MathPlane3D);
        input.EditHandler = new FracturingFog.Input.PointerEditHandlerChain(MathPlane, MathPlane3D);
        MathPlane.StudioRequested += () => IsMathStudioVisible = true;   // #2087
        MathPlane.ReturnRequested += () => ReturnToPhysicsLab();   // #2256
        MathPlane3D.StudioRequested += () => IsMathStudio3DVisible = true;   // #2088
        // #1761 — after each finished frame, re-raise only what changed, and at most one refresh
        // waits on the UI thread at a time (a fast drag finishes frames faster than it drains).
        renderHost.FrameCompleted += (_, _) =>
        {
            if (System.Threading.Interlocked.Exchange(ref _mathRefreshPosted, 1) != 0) return;
            Dispatcher.UIThread.Post(() =>
            {
                System.Threading.Volatile.Write(ref _mathRefreshPosted, 0);
                MathPlane.RefreshForFrame(); MathPlane3D.RefreshForFrame();
            });
        };
        Main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedFractalType))
            {
                MathPlane.Refresh(); MathPlane3D.Refresh();
                // #2256 — Back to Physics Lab lasts while Math Plane (or the system) is showing.
                if (_labReturn is { } lr && Main.SelectedFractalType != FractalType.MathPlane && Main.SelectedFractalType != lr.Type) ClearLabReturn();
                this.RaisePropertyChanged(nameof(IsUserSystemType));
            }
        };

        // Animation Roadmap Phase 3b — app-scoped animation bus for
        // region-attached animations. Initialised once; the JumpToRegion path
        // below populates its dynamic animator set per recall. Render-completion
        // released on every FrameCompleted from the host, so the gate fires
        // regardless of which UI surface kicked the render.
        AnimationBusHost.Initialize(() => renderHost.Trigger());
        AnimationBusHost.LookAhead = renderHost as IAnimationLookAhead;   // #2198
        renderHost.FrameCompleted += (_, _) =>
            AnimationBusHost.Bus?.NotifyRenderCompleted();
        FloatingMenu = new FloatingMenuViewModel();
        // Hand the menu the theme service so its Region / Theme combos can
        // group + sort + right-click-filter themselves (parity with the
        // WinForms combos). AttachThemeService performs the initial fill.
        FloatingMenu.AttachThemeService(_themeService);
        // Seed the menu's compat-fractal-type mirror so the
        // "Compatible with {type}" menu entry shows the right name at startup
        // and ByFractalCompat (if selected later) filters against the live type.
        FloatingMenu.SetCompatFractalType(Main.SelectedFractalType);
        // Quality combo lives on FloatingMenu but its presets come from
        // QualityPreset.All — the same list MainViewModel already exposes.
        FloatingMenu.SetQualities(QualityPreset.All.Select(q => q.Name));
        FloatingMenu.SetQualitySilent(Main.SelectedQuality?.Name);
        // Dimensions combo population + ResolutionChanged → ResizeRequested
        // is handled by the host bootstrap (UI.Avalonia has no reference to
        // the main project's ResolutionDimensions table).

        // ── Wire FloatingMenu → MainViewModel / ShellViewModel ───────────
        // Region/Theme picks: forward the name into MainViewModel so the
        // toolbar labels mirror the selection, then ask the host service to
        // actually apply (mutate ViewState for a region, push a new IColorMap
        // for a theme). Without these two calls the combos were label-only —
        // user saw no view change and the symptom looked like flaky bindings.
        FloatingMenu.RegionComboChanged += (_, name) => JumpToRegion(name);
        FloatingMenu.EditWatermarkClick += (_, _) => ShowWatermarkEditor();
        FloatingMenu.EditAnimationClick += (_, _) => ShowAnimationEditor();
        FloatingMenu.EditSceneClick += (_, _) => ShowSceneEditor();
        FloatingMenu.WatermarkChanged += (_, name) => Main.SelectedCustomWatermarkName = name;
        FloatingMenu.UseCustomWatermarkChanged += (_, v) => Main.UseCustomWatermark = v;
        FloatingMenu.OverrideRegionWatermarkChanged += (_, v) => Main.OverrideRegionWatermark = v;
        FloatingMenu.ShowWatermarkChanged += (_, v) => Main.ShowWatermark = v;
        FloatingMenu.ColorThemeChanged  += (_, name) =>
        {
            Main.SetThemeName(name);
            _themeGallery?.NotifyCurrentChanged();   // #2058 toolbar button text
            if (string.IsNullOrEmpty(name)) return;
            _themeService.ApplyTheme(name);
            // ApplyTheme already calls RepaintWithPostFx; nothing else needed.

            // Phase 24 — bundled Lighting & FX preset. When the active theme
            // carries a non-null LightingPreset and the user hasn't locked
            // their lighting, snap FractalParameters.Lighting to the bundle
            // and kick a recompute (lighting affects shading, not just the
            // post-FX pass that ApplyTheme already retriggered).
            if (!Main.LightingLocked
                && _themeService.TryGetThemeLightingPreset(name, out var preset))
            {
                Main.ViewState.FractalParameters.Lighting = preset;
                // Wave 4.3 — preset-apply bypasses the VM EnvironmentName
                // setter, so kick the HDRI preload here too.
                if (!string.IsNullOrWhiteSpace(preset.EnvironmentName))
                    FracturingFog.Rendering.Lighting.HdriProbe.Preload?.Invoke(preset.EnvironmentName);
                Main.RenderHost.Trigger();
            }
        };
        FloatingMenu.ResetClick        += (_, _) => Main.ResetViewCommand.Execute().Subscribe();
        FloatingMenu.HelpClick         += (_, _) => ShowHelp();
        FloatingMenu.EditThemeClick    += (_, _) => ShowColorThemeEditor();
        FloatingMenu.ServerClick       += (_, _) => ShowServerAdmin();
        FloatingMenu.ClientClick       += (_, _) => ShowRemote();
        FloatingMenu.BrightnessSlide   += (_, v) => Main.Brightness = v;
        FloatingMenu.ContrastSlide     += (_, v) => Main.Contrast = v;
        FloatingMenu.AdaptiveSlide     += (_, v) => Main.Adaptive = v;
        FloatingMenu.ViewTransformChanged += (_, v) => Main.ViewTransform = v;
        FloatingMenu.ExposureSlide     += (_, v) => Main.ViewExposure = v;
        FloatingMenu.GammaSlide        += (_, v) => Main.Gamma = v;
        FloatingMenu.BandDitherToggle          += (_, v) => Main.BandDither = v;
        FloatingMenu.BandDitherStrengthSlide   += (_, v) => Main.BandDitherStrength = v;
        FloatingMenu.AlphaPreviewToggle        += (_, v) => Main.AlphaPreview = v;
        // Phase 24 — mirror the lighting-lock checkbox into MainViewModel so
        // the theme-change handler below can consult it. Phase 24b extends
        // the same pattern to Brightness / Contrast / Adaptive — previously
        // the FloatingMenu state never reached Main and the checkboxes were
        // dead UI.
        FloatingMenu.LightingLockedChanged += (_, v) => Main.LightingLocked = v;
        // Lock Relief 3D — mirror into Main and push to the host service so
        // region recall (ApplyRegion) knows whether to toggle relief per region.
        FloatingMenu.ReliefLockedChanged += (_, v) =>
        {
            Main.ReliefLocked = v;
            _themeService.RegionReliefLocked = v;
        };
        FloatingMenu.BrightnessLockedChanged += (_, v) => Main.BrightnessLocked = v;
        FloatingMenu.ContrastLockedChanged += (_, v) => Main.ContrastLocked = v;
        FloatingMenu.AdaptiveLockedChanged += (_, v) => Main.AdaptiveLocked = v;

        // Phase 9b/24b — "Save Lighting → Theme" snapshots the active
        // FractalParameters.Lighting block as the selected user theme's
        // bundled LightingPreset. Built-in / algorithmic themes are not in
        // the user library and the service returns false on those —
        // surface a friendly status hint in that case so the user knows
        // the click registered. The selected theme name is whichever entry
        // is currently in the FloatingMenu combo (mirrored by ColorThemeChanged).
        FloatingMenu.SaveLightingToThemeClick += (_, themeName) =>
        {
            if (string.IsNullOrWhiteSpace(themeName)
                || themeName.StartsWith("—", StringComparison.Ordinal))
            {
                Main.SetStatus("Pick a user theme first.");
                return;
            }
            var lighting = Main.ViewState.FractalParameters.Lighting;
            bool ok = _themeService.SaveLightingPresetToTheme(themeName, in lighting);
            Main.SetStatus(ok
                ? $"Lighting saved to theme: {themeName}"
                : $"Cannot save lighting to '{themeName}' — built-in or unknown theme.");
        };

        // ── Newly-wired controls (#53) ───────────────────────────────────
        // Close menu — flip the visibility flag the MainWindow binds to.
        FloatingMenu.CloseClick        += (_, _) => IsFloatingMenuVisible = false;

        // Close program — bubble up so the host (bootstrap) can shut the
        // application down through the right Avalonia lifetime API.
        FloatingMenu.CloseProgramClick += (_, _) => CloseProgramRequested?.Invoke(this, EventArgs.Empty);

        // Grid checkbox in the menu mirrors the toolbar toggle.
        FloatingMenu.GridToggled       += (_, v) => Main.ShowGrid = v;
        // #1559 — grid label precision (persisted by the menu VM).
        Main.RenderHost.GridLabels = FloatingMenu.GridLabels;
        FloatingMenu.GridLabelsChanged += (_, s) =>
        {
            Main.RenderHost.GridLabels = s;
            Main.RenderHost.RepaintWithPostFx();
        };
        // #2027 — anti-aliasing samples (persisted by the menu VM).
        Main.RenderHost.AaSamplesOverride = FloatingMenu.AaSamples;
        FloatingMenu.AaSamplesChanged += (_, n) =>
        {
            Main.RenderHost.AaSamplesOverride = n;
            Main.RenderHost.Trigger();
        };
        FloatingMenu.BypassAccelerationToggled += (_, v) =>
        {
            Main.RenderHost.MandelbrotDisableAcceleration = v;
            RebuildWindowTitle();
            Main.RenderHost.Trigger();
        };
        FloatingMenu.BypassSeriesApproximationToggled += (_, v) =>
        {
            Main.RenderHost.MandelbrotDisableSeriesApproximation = v;
            RebuildWindowTitle();
            Main.RenderHost.Trigger();
        };
        FloatingMenu.BypassDdBlaToggled += (_, v) =>
        {
            Main.RenderHost.MandelbrotDisableDdBla = v;
            RebuildWindowTitle();
            Main.RenderHost.Trigger();
        };
        FloatingMenu.BypassRebasingToggled += (_, v) =>
        {
            Main.RenderHost.MandelbrotAllowPtRebasing = !v;   // checked = bypass = off
            RebuildWindowTitle();
            Main.RenderHost.Trigger();
        };
        // GPU compute checkbox → the same host toggle Ctrl+G drives. Main's
        // setter re-reads the host, so read it back to reflect "didn't engage".
        FloatingMenu.UseGpuComputeToggled += (_, v) =>
        {
            Main.UseGpuCompute = v;
            FloatingMenu.SetGpuComputeState(Main.UseGpuCompute);
            RebuildWindowTitle();
        };
        // Initial sync so the checkbox reflects the host default at startup.
        FloatingMenu.SetGpuComputeState(Main.UseGpuCompute);

        // #1493 / #1787 — GPU deep zoom toggle + the deep-route calibration panel. The
        // host applies the toggle (on re-arms the session latch) and re-renders; the box
        // then shows the effective state (it stays off where the device can't).
        FloatingMenu.UseGpuDeepZoomToggled += (_, v) =>
        {
            Main.RenderHost.GpuDeepZoom = v;
            SyncDeepRouteUi();
            RebuildWindowTitle();
        };
        FloatingMenu.RerunDeepRouteCalibrationClick += (_, _) =>
        {
            Main.RenderHost.RerunDeepRouteCalibration();
            SyncDeepRouteUi();
        };
        FloatingMenu.ResetDeepRouteCalibrationClick += (_, _) =>
        {
            Main.RenderHost.ResetDeepRouteCalibration();
            SyncDeepRouteUi();
        };
        Main.RenderHost.DeepRouteCalibrationCompleted += (_, _) => PostToUi(() =>
        {
            SyncDeepRouteUi();
            Main.RenderHost.Trigger();   // the next frame takes the measured route
        });
        SyncDeepRouteUi();

        // #1333 — dynamic preview resolution: interaction only, so no re-render.
        FloatingMenu.DynamicPreviewResolutionToggled += (_, v) => Main.RenderHost.DynamicPreviewResolution = v;
        FloatingMenu.InteractiveTargetMsChanged += (_, v) => Main.RenderHost.InteractiveTargetMs = v;
        FloatingMenu.SetDynamicResolutionState(Main.RenderHost.DynamicPreviewResolution, Main.RenderHost.InteractiveTargetMs);
        FloatingMenu.TemporalLighting3DToggled += (_, v) => Main.RenderHost.TemporalLighting3D = v;   // #1337
        FloatingMenu.SetTemporalLighting3DState(Main.RenderHost.TemporalLighting3D);
        // #2197 — live frames only (the settle frame and every export render final), so no re-render.
        FloatingMenu.LivePhysicsPrecisionChanged += (_, v) => Main.RenderHost.LivePhysicsPrecision = v;
        FloatingMenu.SetLivePhysicsPrecisionState(Main.RenderHost.LivePhysicsPrecision);
        FloatingMenu.DistanceFieldCache3DToggled += (_, v) => Main.RenderHost.DistanceFieldCache3D = v;   // #1336
        FloatingMenu.SetDistanceFieldCache3DState(Main.RenderHost.DistanceFieldCache3D);

        // Status-bar visibility flag the MainWindow status row binds to.
        FloatingMenu.StatusBarToggled  += (_, v) => IsStatusBarVisible = v;

        // Copy CX / CY / Zoom / Iter to system clipboard via the host so
        // UI.Avalonia stays free of TopLevel.Clipboard plumbing here.
        FloatingMenu.CopyCoordsClick   += (_, _) =>
        {
            string text = FormatCoords(Main.ViewState, FloatingMenu.UsePipeNotation);
            CopyToClipboardRequested?.Invoke(this, text);
        };

        // #791 — re-render the CX/CY boxes immediately when the notation toggle
        // flips (otherwise the display only updates on the next frame).
        FloatingMenu.NotationChanged += (_, _) => RefreshCoordDisplay();

        // Save / Delete current region: bubble up so the host can pop a
        // small name-prompt + confirmation modal, then ask IColorThemeService
        // to persist. Host signals back via the args.Completion TCS pattern
        // so the editor never blocks the dispatcher.
        FloatingMenu.SaveViewClick     += (_, _) => TriggerSaveView();
        FloatingMenu.DeleteRegionClick += (_, _) => RequestDeleteRegion(Main.SelectedRegion);

        // Reload themes — pull current names back from the service in case
        // the user edited the JSON file underneath us.
        FloatingMenu.ReloadThemesClick += (_, _) =>
        {
            RefreshThemeListsFromService();
            RefreshRegionListsFromService();
        };

        // Quality combo on the menu drives MainViewModel; MainViewModel's
        // SelectedQuality setter calls Trigger() so a quality change kicks
        // a fresh render.
        FloatingMenu.QualityChanged    += (_, name) =>
        {
            if (string.IsNullOrEmpty(name)) return;
            try
            {
                var q = QualityPreset.FromName(name);
                if (q != null) Main.SelectedQuality = q;
            }
            catch { /* unknown quality name — ignore */ }
        };

        // Mirror auto-quality changes from the input controller (wheel/key
        // zoom past a tier's ZoomMax) into the menu's quality combo. The
        // toolbar combo is bound directly so it picks up SelectedQuality
        // automatically; the floating menu has its own ComboBox that needs
        // a SetQualitySilent push to avoid feedback through QualityChanged.
        Main.PropertyChanged += (_, ev) =>
        {
            if (ev.PropertyName == nameof(MainViewModel.SelectedQuality))
                FloatingMenu.SetQualitySilent(Main.SelectedQuality?.Name);
            // Fractal-type pick is a discrete nav — record it so Backspace
            // can return to the prior fractal + view.
            if (ev.PropertyName == nameof(MainViewModel.SelectedFractalType)
             || ev.PropertyName == nameof(MainViewModel.SelectedFractalEntry))
                RecordNavChange();
            // Push the active fractal type into the FloatingMenu so a
            // ByFractalCompat theme combo re-filters as the user switches
            // fractal type.
            if (ev.PropertyName == nameof(MainViewModel.SelectedFractalType))
            {
                FloatingMenu.SetCompatFractalType(Main.SelectedFractalType);
                _themeGallery?.NotifyTypeChanged();   // #2479: pinned, it is open meanwhile
            }
            // #2056 — the toolbar sub-bar also hosts the Acid Fog auto-VJ group.
            if (ev.PropertyName == nameof(MainViewModel.IsAcidFogType))
                this.RaisePropertyChanged(nameof(IsToolbarSubBarVisible));
            // Mirror watermark master toggle so the menu checkbox stays in
            // sync with the auto-enable from MainViewModel.UseCustomWatermark
            // and with right-click toggles outside the menu.
            if (ev.PropertyName == nameof(MainViewModel.ShowWatermark))
                FloatingMenu.SetShowWatermarkSilent(Main.ShowWatermark);
        };

        // Acid Fog toolbar pick → auto-select the animated "Acid Fog Spectrum"
        // theme so palette cycling is visible on selection. Runs only on the
        // genuine user pick (not silent region mirrors, which own their theme);
        // fires after the compat re-filter, so the theme is already in the combo.
        Main.AcidFogTypeSelected += (_, _) => ApplyAcidFogDefaultTheme();

        // Seed the menu mirror so the checkbox reflects the persisted state
        // on first open instead of always defaulting to unchecked.
        FloatingMenu.SetShowWatermarkSilent(Main.ShowWatermark);

        // "Go" button: parse the four coord textboxes and apply.
        FloatingMenu.GoClick           += (_, _) => ApplyCoordsFromMenu();
        FloatingMenu.LevelViewClick    += (_, _) => LevelView();   // #2223

        // Iteration lock toggle in the menu maps onto MainViewModel state.
        // Set LockedIterations FIRST so the IterLocked setter sees the user-
        // typed iter count and skips its capture-current-iter fallback —
        // otherwise the first render after the tick would use the auto-calc
        // iter and FrameCompleted would push that stale value back into the
        // menu textbox, masking the lock.
        FloatingMenu.IterLockChanged   += (_, e) =>
        {
            if (e.Locked && e.CurrentIter > 0) Main.LockedIterations = e.CurrentIter;
            Main.IterLocked = e.Locked;
        };

        // Screenshot — host saves the most-recent BGRA buffer to disk.
        FloatingMenu.ScreenshotClick   += (_, _) => ScreenshotRequested?.Invoke(this, EventArgs.Empty);

        // Wallpaper — host renders an offscreen image sized to the union of
        // every connected monitor's pixel bounds, regardless of the current
        // window state. Works around the GNOME/Wayland limitation where Span
        // mode cannot overlay the shell's top bar + dock across monitors.
        FloatingMenu.WallpaperClick    += (_, _) => WallpaperScreenshotRequested?.Invoke(this, EventArgs.Empty);

        // Export / Import user regions — host pops a file picker then asks
        // IColorThemeService to serialize / merge. After an import the host
        // refreshes the region combo so new entries show without a restart.
        FloatingMenu.ExportRegionsClick += (_, _) => ExportRegionsRequested?.Invoke(this, EventArgs.Empty);
        FloatingMenu.ImportRegionsClick += (_, _) => ImportRegionsRequested?.Invoke(this, EventArgs.Empty);

        // Flip — mirror the view across the real axis by negating every CY
        // limb (Hi + 3 low limbs) so deep-zoom precision survives. Re-parsing
        // the textbox would drop the low limbs, so we mutate the view state
        // directly and retrigger.
        FloatingMenu.FlipClick         += (_, _) => FlipVertical();

        // Slideshow settings — host pops the ported Avalonia dialog seeded
        // from the persisted SlideshowSettings, then writes back on OK.
        FloatingMenu.SlideshowSettingsClick += (_, _) => SlideshowSettingsRequested?.Invoke(this, EventArgs.Empty);

        // #789 slice B — "Travel to location…" opens the host's travel dialog.
        FloatingMenu.TravelClick += (_, _) => TravelToRequested?.Invoke(this, EventArgs.Empty);

        // General application settings — host pops the Avalonia AppSettings
        // dialog seeded from persisted AnimationSettings, saves on OK.
        FloatingMenu.AppSettingsClick += (_, _) => AppSettingsRequested?.Invoke(this, EventArgs.Empty);
        FloatingMenu.AudioSettingsClick += (_, _) => AudioSettingsRequested?.Invoke(this, EventArgs.Empty);

        // Export / Import / Delete user colour themes — same shape as the
        // region IO above. Export/Import bubble to a file picker on the host;
        // Delete confirms against the currently-selected theme then asks the
        // service. Built-in themes aren't deletable (service returns false).
        FloatingMenu.ExportThemeClick += (_, _) => ExportThemesRequested?.Invoke(this, EventArgs.Empty);
        FloatingMenu.ImportThemeClick += (_, _) => ImportThemesRequested?.Invoke(this, EventArgs.Empty);
        FloatingMenu.DeleteThemeClick += (_, _) =>
        {
            if (string.IsNullOrEmpty(Main.SelectedTheme)) return;
            var args = new ThemeMessageEventArgs(
                "Delete Theme",
                $"Delete user theme \"{Main.SelectedTheme}\"? This cannot be undone.",
                MessageSeverity.Question)
            { ExpectsConfirmation = true };
            DeleteThemeRequested?.Invoke(this, (args, Main.SelectedTheme!));
        };

        // Span — toggle borderless multi-monitor fullscreen. This VM owns the
        // intent + button label; the host owns the actual Window geometry
        // (WindowDecorations / position / size) and restores it on exit.
        FloatingMenu.SpanClick += (_, _) => ToggleSpan();

        // Poster — host pops the poster-size dialog, then runs the shared
        // PosterRenderer offscreen at the chosen resolution and saves to disk.
        FloatingMenu.PosterClick += (_, _) => PosterRequested?.Invoke(this, EventArgs.Empty);

        // Slideshow — toggle the Avalonia cycler (region + theme hard-cuts).
        // The ported VCR panel drives pause / skip / stop while it runs.
        // The VCR transport is shared between the native region/theme cycler
        // and the video slideshow. Each handler routes to whichever is active:
        // the video controller takes precedence when its slideshow is running
        // (Stop ends the run; SkipRegion/SkipTheme both advance the leg; the
        // video slideshow has no pause).
        SlideshowVcr = new SlideshowVcrViewModel();
        SlideshowVcr.PlayPauseClicked += (_, _) =>
        {
            if (_video is { IsSlideshowRunning: true }) return;
            _slideshow?.TogglePause();
            SlideshowVcr.SetPaused(_slideshow?.IsPaused ?? false);
            if (_slideshow is { IsPaused: false }) AnimationClock.Resume();   // #1245 — paused with F8
        };
        SlideshowVcr.StopClicked += (_, _) =>
        {
            if (_video is { IsSlideshowRunning: true }) _video.Stop();
            else _slideshow?.Stop();
        };
        SlideshowVcr.SkipRegionClicked += (_, _) =>
        {
            if (_video is { IsSlideshowRunning: true }) _video.SkipLeg();
            else _slideshow?.SkipRegion();
        };
        SlideshowVcr.SkipThemeClicked += (_, _) =>
        {
            if (_video is { IsSlideshowRunning: true }) _video.SkipLeg();
            else _slideshow?.SkipTheme();
        };

        FloatingMenu.SlideshowClick += (_, _) => ToggleSlideshow();

        // ── Video Zoom (#64) ─────────────────────────────────────────────
        // The Video button toggles: while a single-shot zoom or the video
        // slideshow runs, it stops; otherwise it asks the host to pop the
        // Video Zoom form (host owns ShowVideoAsync: region library + thumbnails,
        // #2083). Engine events fire on a background thread,
        // so every VM mutation is marshalled to the UI thread.
        _video = renderHost as IVideoZoomController;
        // #945 — instant record: same concrete host, record-what-you-see.
        _liveRec = renderHost as ILiveRecordingController;
        ToggleLiveRecordingCommand = ReactiveCommand.Create(ToggleLiveRecording);
        FloatingMenu.VideoClick += (_, _) =>
        {
            if (_video is { IsRunning: true }) _video.Stop();
            else VideoRequested?.Invoke(this, EventArgs.Empty);
        };
        if (_video != null)
        {
            _video.StatusChanged += (_, text) =>
                Dispatcher.UIThread.Post(() => Main.SetStatus(text));
            _video.Stopped += (_, _) =>
                Dispatcher.UIThread.Post(() =>
                {
                    FloatingMenu.VideoButtonText = "Video";
                    IsSlideshowVcrVisible = false;
                    // #946 — a run started with Record stops its capture too.
                    if (_liveRecOwnedByRun)
                    {
                        _liveRecOwnedByRun = false;
                        if (IsLiveRecording) ToggleLiveRecording();
                    }
                });
        }

        // FrameCompleted: refresh the menu's CX/CY/Zoom/Iter textboxes so
        // the user sees the live values without typing them manually. Skips
        // whichever box currently has focus — that's owned by ViewModelBase
        // consumers in the View layer; for now we just always overwrite.
        Main.RenderHost.FrameCompleted += (_, info) =>
        {
            // #791 — CX/CY display honours the notation toggle: single-value by
            // default, pipe-delimited limbs when the user opts in. The textbox
            // parser accepts BOTH on paste, so an FF-native pipe value still
            // round-trips; a pure navigation jump stays lossless via the
            // "skip re-parse of an untouched box" guard in the Go handler.
            var s = Main.ViewState;
            bool pipe = FloatingMenu.UsePipeNotation;
            FloatingMenu.UpdateCoords(
                ViewCentreText.FormatX(s, pipe),
                ViewCentreText.FormatY(s, pipe),
                ZoomLog.Format(info.Zoom, info.ZoomLog10),   // #1836: G6, any exponent
                info.Iterations.ToString(CultureInfo.InvariantCulture),
                FloatingMenu.ActiveCoordField);
            FloatingMenu.UpdateTurn(FormatTurn(s.ViewRotationDeg), FloatingMenu.ActiveCoordField);   // #2223

            // Pan/zoom settle → nav history. Each completed frame resets a
            // ~700ms debounce; when the user stops moving, RecordNavChange
            // captures the final view so Backspace can return to it. The
            // dedup inside RecordNavChange ignores idle re-renders that
            // didn't actually move the view.
            _navSettleDebounce?.Change(NavSettleDebounceMs, global::System.Threading.Timeout.Infinite);
        };
        _navSettleDebounce = new global::System.Threading.Timer(
            _ => global::Avalonia.Threading.Dispatcher.UIThread.Post(RecordNavChange),
            null, global::System.Threading.Timeout.Infinite, global::System.Threading.Timeout.Infinite);

        CancelRenderBusyCommand   = ReactiveCommand.Create(CancelCurrentBusy);
        // DEPRECATED: opens the retired FloatingMenu view. No longer bound from
        // any UI (toolbar Menu button + "M" hotkey now open the Control Center).
        // Kept only so stale bindings don't NRE; do not re-bind. See ControlCenter.
        ShowFloatingMenuCommand   = ReactiveCommand.Create(() => IsFloatingMenuVisible = !IsFloatingMenuVisible);
        ShowHelpCommand           = ReactiveCommand.Create(ShowHelp);
        ShowColorThemeEditorCommand = ReactiveCommand.Create(ShowColorThemeEditor);
        ShowControlCenterCommand    = ReactiveCommand.Create(ShowControlCenter);
        ShowRegionEditorCommand   = ReactiveCommand.Create(ShowRegionEditor);
        ShowAssetManagerCommand   = ReactiveCommand.Create(ShowAssetManager);
        ShowSceneEditorCommand    = ReactiveCommand.Create(() => ShowSceneEditor());
        ShowColorGenEditorCommand = ReactiveCommand.Create(
            () => OpenColorGenEditorRequested?.Invoke(this, EventArgs.Empty));
        ShowFractalParamsCommand  = ReactiveCommand.Create(
            () => FractalParamsRequested?.Invoke(this, EventArgs.Empty));
        FxPanel.PropertyChanged += OnFxPanelChanged;
        ShowAsciiFxPanelCommand   = ReactiveCommand.Create(
            () => AsciiFxPanelRequested?.Invoke(this, EventArgs.Empty));
        ShowLightingFxCommand     = ReactiveCommand.Create(
            () => LightingFxRequested?.Invoke(this, EventArgs.Empty));
        // #2111 — the open state for Windows ▸ Tool windows. The event is static: hold this shell weakly.
        var self = new WeakReference<ShellViewModel>(this);
        FracturingFog.UI.Avalonia.Services.WindowService.LightingFxOpenChanged += () =>
        {
            if (self.TryGetTarget(out var shell)) shell.RaisePropertyChanged(nameof(IsLightingFxVisible));
        };
        // #1245 — the slideshow and the cached player have a pause of their own that follows the clock's.
        AnimationClock.PausedChanged += () =>
        {
            if (self.TryGetTarget(out var shell)) shell.OnAnimationsPausedChanged();
        };
        ShowRelief3DCommand       = ReactiveCommand.Create(
            () => Relief3DRequested?.Invoke(this, EventArgs.Empty));
        ShowBigButtonsCommand     = ReactiveCommand.Create(ShowBigButtons);

        // Context-menu commands. Toolbar / status / grid / watermark are
        // simple flag flips; the rest delegate to the existing private
        // handlers + event raisers so a right-click reaches the same code
        // as the FloatingMenu buttons.
        ToggleToolbarCommand   = ReactiveCommand.Create(() => IsToolbarVisible = !IsToolbarVisible);
        ToggleStatusBarCommand = ReactiveCommand.Create(() => IsStatusBarVisible = !IsStatusBarVisible);
        ToggleGridCommand      = ReactiveCommand.Create(() => Main.ShowGrid = !Main.ShowGrid);
        ToggleWatermarkCommand = ReactiveCommand.Create(() => Main.ShowWatermark = !Main.ShowWatermark);
        ToggleSpanCommand      = ReactiveCommand.Create(ToggleSpan);
        ToggleSlideshowCommand = ReactiveCommand.Create(ToggleSlideshow);
        ToggleVideoCommand     = ReactiveCommand.Create(() =>
        {
            if (_video is { IsRunning: true }) _video.Stop();
            else VideoRequested?.Invoke(this, EventArgs.Empty);
        });
        SaveRegionCommand      = ReactiveCommand.Create(TriggerSaveView);
        ScreenshotCommand      = ReactiveCommand.Create(
            () => ScreenshotRequested?.Invoke(this, EventArgs.Empty));
        AsciiArtCommand        = ReactiveCommand.Create(
            () => AsciiArtRequested?.Invoke(this, EventArgs.Empty));
        AovExrCommand          = ReactiveCommand.Create(
            () => AovExrRequested?.Invoke(this, EventArgs.Empty));
        RegradeExrCommand      = ReactiveCommand.Create(
            () => RegradeExrRequested?.Invoke(this, EventArgs.Empty));
        RecordAsciiCommand     = ReactiveCommand.Create(
            () => RecordAsciiRequested?.Invoke(this, EventArgs.Empty));

        // Slideshow control commands (right-click context menu). The
        // checkbox/text state for the items is read off SlideshowLockRegion
        // + SlideshowFocusRegion at menu-open time.
        ToggleSlideshowLockRegionCommand = ReactiveCommand.Create(() =>
        {
            SlideshowLockRegion = !SlideshowLockRegion;
        });
        ToggleMiniMapCommand = ReactiveCommand.Create(() => IsMiniMapVisible = !IsMiniMapVisible);
        ToggleMiniDepthCommand = ReactiveCommand.Create(() => IsMiniDepthVisible = !IsMiniDepthVisible);
        TogglePostFxHudCommand = ReactiveCommand.Create(() => IsPostFxHudVisible = !IsPostFxHudVisible);
        ToggleBilliardRayInsetCommand = ReactiveCommand.Create(() => IsBilliardRayInsetVisible = !IsBilliardRayInsetVisible);
        ToggleStatusPanelCommand = ReactiveCommand.Create(() => IsStatusPanelVisible = !IsStatusPanelVisible);
        ToggleToolbarPanelCommand = ReactiveCommand.Create(() => IsToolbarPanelVisible = !IsToolbarPanelVisible);
        ToggleMiniModeCommand  = ReactiveCommand.Create(() => IsMiniMode = !IsMiniMode);
        ToggleToyModeCommand   = ReactiveCommand.Create(() => IsToyMode  = !IsToyMode);
        ToggleTerminalModeCommand = ReactiveCommand.Create(() => IsTerminalMode = !IsTerminalMode);
        ToggleSideBySideModeCommand = ReactiveCommand.Create(() => IsSideBySideMode = !IsSideBySideMode);

        // Push live view-state into the MiniMap VM on every frame so the
        // indicator tracks the user's pan/zoom. Mirrors legacy MainForm's
        // _miniMapPanel.RefreshIndicator() call sites.
        //
        // FrameCompleted is raised on TaskScheduler.Default (background
        // thread) — assigning the VM properties directly would raise
        // PropertyChanged off-UI-thread, and MiniMapControl.InvalidateVisual
        // silently no-ops when called outside the UI thread, leaving the
        // reticle frozen. Marshal to the UI thread the same way the
        // MiniDepth indicator refresh does (MainWindow.ConfigureMiniDepth).
        Main.RenderHost.FrameCompleted += (_, info) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                MiniMap.ActiveType = Main.ViewState.FractalType;
                MiniMap.CenterX = info.CenterX;
                MiniMap.CenterY = info.CenterY;
                MiniMap.HostZoom = info.Zoom;
            });
        };
        MiniMap.NavigationRequested += (_, pt) =>
        {
            var s = Main.ViewState;
            s.CenterX = pt.X; s.CenterXLo = 0; s.CenterX2 = 0; s.CenterX3 = 0;
            s.CenterY = pt.Y; s.CenterYLo = 0; s.CenterY2 = 0; s.CenterY3 = 0;
            Main.RenderHost.Trigger();
        };
        ToggleSlideshowFocusCommand = ReactiveCommand.Create(() =>
        {
            SlideshowFocusRegion = !SlideshowFocusRegion;
        });
    }

    // #791 — re-push CX/CY from the live view state in the current notation.
    // Called when the notation toggle flips so the display flips at once.
    private void RefreshCoordDisplay()
    {
        var s = Main.ViewState;
        bool pipe = FloatingMenu.UsePipeNotation;
        FloatingMenu.UpdateCoords(
            ViewCentreText.FormatX(s, pipe),
            ViewCentreText.FormatY(s, pipe),
            FloatingMenu.Zoom, FloatingMenu.Iter, FloatingMenu.ActiveCoordField);
    }

    private static string FormatCoords(FracturingFog.ViewState.FractalViewState s, bool pipe)
    {
        // #791 — Copy honours the notation toggle: single-value by default,
        // pipe-delimited limbs when the user opts in. Note single-value carries
        // ~29 digits; past ~1e15 zoom that is below pixel scale, so a user who
        // needs to hand off full DD/QD/OD precision (deep coord swaps) flips the
        // toggle to pipe, which the textbox parser accepts back verbatim.
        return string.Format(CultureInfo.InvariantCulture,
            "CX = {0}\nCY = {1}\nZoom = {2}",
            ViewCentreText.FormatX(s, pipe),
            ViewCentreText.FormatY(s, pipe),
            ZoomLog.Format(s.Zoom, s.ZoomLog10));   // #1836: G6, any exponent
    }

    /// <summary>Mirror the view across the real axis: negate all four CY
    /// limbs so deep-zoom precision survives, mirror the menu CY textbox,
    /// then retrigger. No-op when already on the axis.</summary>
    private void FlipVertical()
    {
        var s = Main.ViewState;
        if (s.CenterY == 0.0 && s.CenterYLo == 0.0 && s.CenterY2 == 0.0 && s.CenterY3 == 0.0)
            return;

        s.CenterY  = -s.CenterY;
        s.CenterYLo = -s.CenterYLo;
        s.CenterY2 = -s.CenterY2;
        s.CenterY3 = -s.CenterY3;

        FloatingMenu.CY = s.CenterY.ToString("G12", CultureInfo.InvariantCulture);
        Main.RenderHost.Trigger();
    }

    /// <summary>Route a command-level keyboard shortcut forwarded by the
    /// window (M / T / R / V / Escape). Pan/zoom/3D-camera keys are owned by
    /// the input controller; these UI commands have no home there, so the
    /// window hands them here. Mirrors the universal shortcuts from the
    /// WinForms <c>MainForm.OnKeyDown</c>. Returns true if consumed.</summary>
    public bool HandleCommandKey(InputKey key)
    {
        switch (key)
        {
            case InputKey.M:                       // open Control Center (main menu)
                ShowControlCenter();
                return true;
            case InputKey.T:                       // open colour-theme editor
                ShowColorThemeEditor();
                return true;
            case InputKey.R:                       // reset view
                Main.ResetViewCommand.Execute().Subscribe();
                return true;
            case InputKey.V:                       // save current view as region
                TriggerSaveView();
                return true;
            case InputKey.Escape:                  // exit span, else stop a run
                if (_isSpanning)
                {
                    _isSpanning = false;
                    FloatingMenu.SpanButtonText = "Span";
                    SpanToggleRequested?.Invoke(this, false);
                    return true;
                }
                if (_video is { IsRunning: true }) { _video.Stop(); return true; }
                if (_slideshow is { IsRunning: true }) { _slideshow.Stop(); return true; }
                return false;
        }
        return false;
    }

    /// <summary>Bubble a "save current view as a named region" request up to
    /// the host (which pops the name-prompt modal). Shared by the FloatingMenu
    /// Save-View button and the V keyboard shortcut.</summary>
    private void TriggerSaveView() => RequestSaveRegion(fromMorph: false);

    /// <summary>#1438 — Discover's Save: the save dialog with the morph path ticked.</summary>
    internal void SaveMorphPathAsRegion() => RequestSaveRegion(fromMorph: true);

    private void RequestSaveRegion(bool fromMorph)
    {
        // #1438 — the Finder's path can go with the region; ticked from the start when the Finder
        // asked, or when the view being saved is one of the path's own.
        var path = ControlCenter?.MorphPathForSaving();
        var args = new SaveRegionEventArgs(
            "Save View as Region",
            "Enter a name for this region (cancel to abort).",
            MessageSeverity.Question)
        {
            ExpectsConfirmation = true,
            MorphPath = path,
            IncludeMorphPath = path != null
                && (fromMorph || FracturingFog.Abstractions.Explore.MorphPath.IndexOfView(path, Main.ViewState) >= 0),
        };
        SaveRegionRequested?.Invoke(this, args);
    }

    /// <summary>Start or stop the Avalonia slideshow cycler. Shows / hides the
    /// VCR panel and lazily constructs the engine on first run.</summary>
    private void ToggleSlideshow()
    {
        if (_slideshow is { IsRunning: true })
        {
            _slideshow.Stop();
            return;
        }

        // A Video-type preset runs on the zoom engine, so the context-menu
        // "Slideshow" toggle must also be able to STOP a running video
        // slideshow — otherwise the button is a no-op mid-run.
        if (IsVideoRunning)
        {
            StopVideo();
            return;
        }

        // Context-menu + Floating Menu "Slideshow" buttons honour the user's
        // active saved preset — AdaptiveSweep, AudioReactive,
        // filters etc. were unreachable when this path constructed a fresh
        // default config. Falls back to defaults when the library load fails
        // (corrupt JSON / first run) so the toggle still works.
        SlideshowConfig active;
        try { active = SlideshowConfigLibrary.GetActive(SlideshowConfigLibrary.Load()); }
        catch { active = new SlideshowConfig(); }

        // Honour the preset's Type. Video routes to the zoom engine; Image and
        // Animation both run on the CPU cross-fade cycler. Without this branch
        // the context-menu / Floating Menu Slideshow buttons always ran the
        // image cycler, so a saved Video preset (e.g. "Deep Forrest Path Video")
        // rendered as a static fractal image instead of a video zoom (#45).
        if (active.Type == SlideshowType.Video)
            StartVideoSlideshowFromConfig(active);
        else
            StartSlideshowWithConfig(active);
    }

    /// <summary>Start the image slideshow from an explicit in-memory
    /// <see cref="SlideshowConfig"/>. Used by the host when the user clicked
    /// Start in the unified dialog with unsaved edits — drives the run from
    /// the dialog's working copy without touching the on-disk preset.</summary>
    public void StartSlideshowFromConfig(SlideshowConfig config)
    {
        if (config == null) return;
        if (_slideshow is { IsRunning: true }) return;
        // Route by type so a Video preset never falls through to the image
        // cycler (which would render it as a static frame — #45).
        if (config.Type == SlideshowType.Video)
        {
            StartVideoSlideshowFromConfig(config);
            return;
        }
        StartSlideshowWithConfig(config);
    }

    /// <summary>#789 slice B — host asks the shell to open the "Travel to…"
    /// dialog (the host owns the dialog UI + region library access).</summary>
    public void RaiseTravelToRequested() => TravelToRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Plan a coordinate-ordered course between two regions WITHOUT
    /// starting anything (so the host can confirm a warning first). An empty
    /// start region means "the current view's region". A result with fewer than
    /// two stops carries the reason in <see cref="CoursePlanResult.Warning"/>; a
    /// two-plus-stop result with a non-null Warning planned, but degraded (type
    /// mismatch → direct hop, or the corridor emptied the middle).</summary>
    public CoursePlanResult PlanTravel(TravelPlanRequest req)
    {
        if (req == null) return new CoursePlanResult { Warning = "No travel request." };

        string startName = string.IsNullOrEmpty(req.StartRegion)
            ? (Main.SelectedRegion ?? string.Empty)
            : req.StartRegion;
        if (string.IsNullOrEmpty(startName))
            return new CoursePlanResult { Warning = "No start region — select a region first." };
        if (string.IsNullOrEmpty(req.EndRegion))
            return new CoursePlanResult { Warning = "No end region chosen." };

        var waypoints = _themeService.GetRegionWaypoints();
        return CoursePlanner.Plan(waypoints, startName, req.EndRegion, new CoursePlanOptions
        {
            WeightXY = req.WeightXY,
            WeightZoom = req.WeightZoom,
            CorridorRadius = req.CorridorRadius,
        });
    }

    /// <summary>Start the image slideshow walking a pre-planned course in order.
    /// The host calls this after <see cref="PlanTravel"/> (and any warning
    /// confirmation). No-op for fewer than two stops.</summary>
    public void StartPlannedTravel(IReadOnlyList<string> courseNames)
    {
        if (courseNames == null || courseNames.Count < 2) return;
        if (_slideshow is { IsRunning: true }) _slideshow.Stop();

        _pendingTravelCourse = courseNames;

        SlideshowConfig active;
        try { active = SlideshowConfigLibrary.GetActive(SlideshowConfigLibrary.Load()); }
        catch { active = new SlideshowConfig(); }
        // Travel is an image journey — never route to the video engine.
        if (active.Type == SlideshowType.Video) active.Type = SlideshowType.Image;
        StartSlideshowWithConfig(active);

        Main.SetStatus($"Travel: {courseNames.Count} stops, {courseNames[0]} → {courseNames[courseNames.Count - 1]}.");
    }

    /// <summary>#789 slice C — run a pre-planned course as a continuous video
    /// journey (fly stop-to-stop) on the zoom engine instead of the image
    /// slideshow. No-op for fewer than two stops or when video is unavailable.</summary>
    public void StartPlannedVideoTravel(IReadOnlyList<string> courseNames, double secondsPerLeg)
    {
        if (_video == null || courseNames == null || courseNames.Count < 2) return;
        if (_video.IsRunning) return;

        FloatingMenu.VideoButtonText = "Stop";
        SlideshowVcr.SetPaused(false);
        IsSlideshowVcrVisible = true;
        _video.StartVideoTravel(courseNames, secondsPerLeg);
        Main.SetStatus($"Video travel: {courseNames.Count} stops, {courseNames[0]} → {courseNames[courseNames.Count - 1]}.");
    }

    private void StartSlideshowWithConfig(SlideshowConfig activeConfig)
    {
        var settings = activeConfig.Timing;

        if (_slideshow == null)
        {
            _slideshow = new SlideshowEngine(Main.RenderHost, _themeService, settings)
            {
                LockRegion = _slideshowLockRegion,
                FocusRegion = _slideshowFocusRegion,
            };
            _slideshow.Stopped += (_, _) =>
            {
                IsSlideshowVcrVisible = false;
                FloatingMenu.SlideshowButtonText = "Slideshow";
                this.RaisePropertyChanged(nameof(IsSlideshowRunning));
                FinalizeSlideshowRecording();
                // Detach beat source + tell the host to spin down its
                // AudioEngine. Detach BEFORE StopAudioReactive so the engine
                // doesn't deliver one last late beat into a stopped slideshow.
                if (_slideshow != null)
                {
                    _slideshow.BeatSource = null;
                    // Null the sink before restoring Adaptive — any in-flight
                    // sweep tick still queued on the dispatcher becomes a
                    // no-op instead of clobbering the restored value.
                    _slideshow.AdaptiveValueSink = null;
                }
                try { StopAudioReactive?.Invoke(); } catch { /* host failure must not block VCR */ }
                // Restore the pre-slideshow Adaptive value. Posted onto the
                // dispatcher so it lands after any pending sweep tick that
                // raced the Stopped event.
                if (_adaptivePreSweepValue >= 0)
                {
                    int restore = _adaptivePreSweepValue;
                    _adaptivePreSweepValue = -1;
                    Dispatcher.UIThread.Post(() => FloatingMenu.Adaptive = restore);
                }
            };
            // Mirror engine-driven region jumps into the toolbar combos so the
            // displayed region name + quality preset match what's actually
            // being rendered (and what future region saves will capture).
            _slideshow.RegionApplied += (_, regionName) => Dispatcher.UIThread.Post(() =>
            {
                Main.SetRegionName(regionName);
                Main.SetFractalTypeSilent(Main.ViewState.FractalType);
                Main.SetQualitySilent(Main.ViewState.Quality);
                FloatingMenu.SetRegionSilent(regionName);
                FloatingMenu.SetQualitySilent(Main.SelectedQuality?.Name);
                // When the slideshow honours each region's embedded watermark,
                // push the lookup into MainViewModel so the precedence resolver
                // re-emits the active watermark for the next frame. Otherwise
                // clear so leftover region embedded state doesn't persist past
                // a slideshow run that disabled per-region branding.
                Main.RegionEmbeddedWatermark = settings.UseRegionWatermark
                    ? _themeService.GetRegionEmbeddedWatermark(regionName)
                    : null;
            });
            _slideshow.ThemeApplied += (_, themeName) => Dispatcher.UIThread.Post(() =>
            {
                Main.SetThemeName(themeName);
                FloatingMenu.SetThemeSilent(themeName);
            });
            // #2081 — raised on the UI thread; starts a recorded run's capture.
            _slideshow.LegShown += (_, _) => OnSlideshowLegShown();
        }

        // Push fresh settings onto an existing engine instance too — _slideshow
        // is constructed once and reused across toggles, so without this any
        // user changes to TotalDisplayMsPerRegion / FadeSteps / fade durations
        // would never reach the running loop.
        _slideshow.ApplySettings(settings);
        _slideshow.Config = activeConfig;
        // Snapshot the live Adaptive value so the Stopped handler can put it
        // back; only when sweep will actually run, else leave -1 (skip restore).
        _adaptivePreSweepValue = activeConfig.AdaptiveSweep is { Enabled: true }
            ? FloatingMenu.Adaptive
            : -1;
        _slideshow.AdaptiveValueSink = v => Dispatcher.UIThread.Post(() => FloatingMenu.Adaptive = v);

        // Push the Post-FX snapshot before kicking the loop so the first leg
        // already renders with the preset's look. Adaptive Sweep will override
        // the Adaptive value per-tick when enabled.
        if (activeConfig.PostFx.Enabled && activeConfig.PostFx.Values != null)
        {
            var v = activeConfig.PostFx.Values;
            if (v.TryGetValue("brightness", out var b)) FloatingMenu.Brightness = (int)Math.Round(b);
            if (v.TryGetValue("contrast", out var c)) FloatingMenu.Contrast = (int)Math.Round(c);
            if (v.TryGetValue("adaptive", out var a)) FloatingMenu.Adaptive = (int)Math.Round(a);
        }

        // #2081 — arm the recording (Output profile Record); the instant
        // recorder starts when the first leg is on screen.
        StartSlideshowRecordingIfRequested(activeConfig);

        // Audio-reactive wiring: ask the host to spin up its AudioEngine and
        // hand back a live IBeatSource. The engine's OnBeat then flips
        // skip-flags per BeatsPerTheme / BeatsPerRegion and drives the
        // adaptive-sweep tick rate from BPM. Both hooks null when the host
        // doesn't carry an audio backend — slideshow falls back to plain
        // wall-clock timing in that case.
        if (activeConfig.AudioReactive)
        {
            try
            {
                if (GetAudioBeatCadence != null)
                {
                    var cadence = GetAudioBeatCadence();
                    _slideshow.BeatsPerTheme = cadence.BeatsPerTheme;
                    _slideshow.BeatsPerRegion = cadence.BeatsPerRegion;
                    _slideshow.FadeBeats = cadence.FadeBeats;
                }
                var src = StartAudioReactive?.Invoke();
                _slideshow.BeatSource = src;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[ShellViewModel] AudioReactive start failed: {ex.Message}");
                _slideshow.BeatSource = null;
            }
        }
        else
        {
            _slideshow.BeatSource = null;
        }

        // #789 slice B — hand the planned course (if any) to the engine, then
        // clear it so the following ordinary Start reverts to random order.
        _slideshow.TravelCourse = _pendingTravelCourse;
        _pendingTravelCourse = null;

        SlideshowVcr.SetPaused(false);
        IsSlideshowVcrVisible = true;
        FloatingMenu.SlideshowButtonText = "Stop";
        AnimationClock.Resume();   // #1245
        _slideshow.Start();
        this.RaisePropertyChanged(nameof(IsSlideshowRunning));
    }

    private void StartSlideshowRecordingIfRequested(SlideshowConfig cfg)
    {
        // #2081 — Image / Animation slideshows record with the same instant
        // recorder as Video slideshows and F9: it samples what is on screen at
        // the Output profile's capture rate, holds and leg animations included,
        // and the Save Recording prompt exports it in any profile format at the
        // profile's fps. (The old path only captured cross-fade frames, so a
        // run played back as a stuttering montage of transitions.) Capture
        // starts on the first LegShown, so the take opens on the first slide.
        _slideshowRecordPending = _slideshow != null && OutputProfileStore.Current.Record;
    }

    private void OnSlideshowLegShown()
    {
        if (!_slideshowRecordPending) return;
        _slideshowRecordPending = false;
        // A recording the user already started keeps going (they own its stop).
        if (IsLiveRecording) return;
        ToggleLiveRecording();
        _liveRecOwnedByRun = IsLiveRecording;
    }

    private void FinalizeSlideshowRecording()
    {
        _slideshowRecordPending = false;
        if (!_liveRecOwnedByRun) return;
        _liveRecOwnedByRun = false;
        if (IsLiveRecording) ToggleLiveRecording();
    }

    private (uint[] Buffer, int W, int H) SnapshotHostFrame()
    {
        try
        {
            var b = Main.RenderHost.SnapshotFrame(out int w, out int h);
            return (b, w, h);
        }
        catch { return (Array.Empty<uint>(), 0, 0); }
    }

    private void ApplyCoordsFromMenu()
    {
        RecordNavChange();
        bool changed = false;
        // Coord fields accept pipe-separated limbs so deep-zoom regions
        // (Hi, Lo, Lo2, Lo3 in DD/QD format) can be pasted in directly:
        //   "-1.9918151296901943|-7.821983681126658E-17"
        // A single value (no pipe) sets the Hi limb and zeros the rest.
        //
        // Skip any field whose current text matches what the host last
        // pushed via UpdateCoords — that means the user didn't touch it,
        // and re-parsing the FormatLimbs G29 string round-trips through
        // decimal sum / split which can't reconstruct the original Lo/Lo2/Lo3
        // limbs exactly. At deep zoom that drifts the centre by a visible
        // fraction of a pixel on Go.
        // #1833 — CX / CY through ViewCentreText: the limb parse as before (a decimal past
        // 28 digits now fills all eight limbs exactly), and the exact centre when the text
        // holds more than OD can.
        if (ViewCentreText.Apply(Main.ViewState,
                FloatingMenu.CX != FloatingMenu.LastPushedCX ? FloatingMenu.CX : null,
                FloatingMenu.CY != FloatingMenu.LastPushedCY ? FloatingMenu.CY : null))
            changed = true;
        if (FloatingMenu.Zoom != FloatingMenu.LastPushedZoom
            && ZoomLog.TryParse(FloatingMenu.Zoom, out double zoom, out double zoomLog))
        {
            // #1836 — past double the log carries the zoom; up to there, as before.
            if (ZoomLog.BeyondDouble(zoomLog)) Main.ViewState.SetZoomLog10(zoomLog);
            else Main.ViewState.Zoom = zoom;
            changed = true;
        }
        if (FloatingMenu.Iter != FloatingMenu.LastPushedIter
            && int.TryParse(FloatingMenu.Iter, NumberStyles.Integer, CultureInfo.InvariantCulture, out int iter)
            && iter > 0 && Main.IterLocked)
        {
            // "Go" never enables the lock (parity with legacy OnGoClick); it
            // only refreshes the held iteration count when the lock is already
            // on. When unlocked the render stays adaptive — flip the lock
            // checkbox to pin a fixed count.
            Main.LockedIterations = iter;
            changed = true;
        }
        // #2223 — the live view's turn (degrees, clockwise).
        if (FloatingMenu.Turn != FloatingMenu.LastPushedTurn
            && TryParseTurn(FloatingMenu.Turn, out double turn)
            && turn != Main.ViewState.ViewRotationDeg)
        {
            Main.ViewState.ViewRotationDeg = turn;
            changed = true;
        }
        if (changed) Main.RenderHost.Trigger();
    }

    // #2223 — the Turn box's text: degrees, invariant, up to 3 decimals.
    internal static string FormatTurn(double degrees)
        => (double.IsFinite(degrees) ? degrees : 0.0).ToString("0.###", CultureInfo.InvariantCulture);

    // #2223 — a turn typed in the box (a trailing ° is fine); false for anything else.
    internal static bool TryParseTurn(string? text, out double degrees)
    {
        degrees = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string s = text.Trim().TrimEnd('°').Trim();
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out degrees)
               && double.IsFinite(degrees) && Math.Abs(degrees) <= 1e6;
    }

    /// <summary>#2223 — clear the live view's turn (Navigate → Location → Level).</summary>
    public void LevelView()
    {
        FloatingMenu.UpdateTurn(FormatTurn(0));
        if (Main.ViewState.ViewRotationDeg == 0) return;
        Main.ViewState.ViewRotationDeg = 0;
        Main.RenderHost.Trigger();
    }

    // #791 — CX/CY notation (single-value default + pipe toggle) + parsing now
    // live in the pure, unit-tested FracturingFog.ViewState.CoordNotation so the
    // "single-value by default" contract can't be silently stomped again. The
    // Go handler below still calls TryParseLimbs, kept as a thin delegator.

    // Parse a coordinate field. Accepts three input shapes (UI-gap #16):
    //   1. Pipe-delimited limbs:  "Hi|Lo|Lo2|Lo3"  (any 1–4 segments)
    //   2. Plain numeric:         "-1.99181512969"  → Hi only
    //   3. Long decimal string:   "-1.9918151296901943521..." (> ~17 sig digits)
    //      decoded into Hi/Lo (and Lo2/Lo3 when input is precise enough) so
    //      pasting an external high-precision coordinate doesn't truncate to
    //      double precision. .NET `decimal` carries ~28 sig digits, which
    //      covers a full DD limb pair (Hi+Lo, ~31 digits) reliably; Lo2/Lo3
    //      capture whatever precision is still in the decimal residual.
    // Missing limbs default to zero. Returns true when at least Hi parsed.
    // Thin delegators to the pure CoordNotation.TryParse (#791) — accepts both
    // pipe-delimited limbs and a single decimal string on paste / manual entry.
    private static bool TryParseLimbs(string? s, out double hi, out double lo, out double l2, out double l3)
        => CoordNotation.TryParse(s, out hi, out lo, out l2, out l3);

    private static bool TryParseLimbs(string? s,
        out double hi, out double lo, out double l2, out double l3,
        out double l4, out double l5, out double l6, out double l7)
        => CoordNotation.TryParse(s, out hi, out lo, out l2, out l3, out l4, out l5, out l6, out l7);

    public MainViewModel Main { get; }
    public FloatingMenuViewModel FloatingMenu { get; }

    /// <summary>#1549 — the Math Plane section / canvas editor.</summary>
    public MathPlaneSectionViewModel MathPlane { get; }

    /// <summary>#1996 — the family's --param pairs (its region snapshot), set by the host (the
    /// UI does not reference the Engine's RegionFractalParams).</summary>
    public Func<FractalType, FracturingFog.Models.FractalParameters, IReadOnlyList<KeyValuePair<string, string>>>? FamilyParamsSerializer { get; set; }

    /// <summary>#2000 — the J key: send the launch under the pointer on a Hénon–Heiles, three-body or
    /// magnetised-black-hole or (#2166) User System view to Math Plane as a trajectory over that family's basins. Returns
    /// false (key not used) on other views.</summary>
    public bool SendPathToMathPlane()
    {
        if (!Main.TryScatterLaunchAtPointer(out var type, out double a, out double b))
        {
            if (!MainViewModel.IsPathFamily(Main.SelectedFractalType)) return false;
            Main.SetStatus("Point at the view first, then press J to send that launch's path to Math Plane.");
            return true;
        }
        var vs = Main.ViewState;
        // #1996 — the 3D families' paths go to Math Plane 3D.
        if (System.Linq.Enumerable.Contains(FracturingFog.Models.MathPlane3DScene.PathTypes, type))
        {
            var keys = FamilyParamsSerializer?.Invoke(type, vs.FractalParameters)
                       ?? (IReadOnlyList<KeyValuePair<string, string>>)Array.Empty<KeyValuePair<string, string>>();
            var sent = FracturingFog.Models.MathPlane3DScene.SendPath(type, keys, a, b, vs.FractalParameters.MathPlane3DScene);
            if (sent is not { } s3) return false;
            MathPlane3D.ApplySendPath(s3.Scene);
            Main.SetStatus($"Math Plane 3D: {s3.Name}"
                + (s3.Dropped.Count > 0 ? $" (not carried: {string.Join(", ", s3.Dropped)})" : "") + ".");
            return true;
        }
        double fromCx = vs.CenterX, fromCy = vs.CenterY, fromZoom = vs.Zoom;
        var send = FracturingFog.Models.MathPlaneTrajectory.Send(type, vs.FractalParameters, a, b, vs.CenterX, vs.CenterY, vs.Zoom);
        if (send == null)
        {
            Main.SetStatus(type == FractalType.UserSystemBasins
                ? "The system text has an error: fix it before sending a path."
                : "The Lagrange view is Newton's method, not motion: switch to Fates to send a path.");
            return true;
        }
        bool fromSystem = Main.SelectedFractalType is FractalType.UserSystemBasins or FractalType.UserSystemVolume;
        MathPlane.ApplySend(send);
        if (fromSystem) NoteLabReturn(type, fromCx, fromCy, fromZoom);   // #2256
        Main.SetStatus(send.Appended
            ? $"Added {send.Name} to the Math Plane scene."
            : $"Math Plane: {send.Name} over the {Main.SelectedFractalType} backdrop (J on the family adds more).");
        return true;
    }

    /// <summary>#1716 — the Math Plane 3D section / canvas editor.</summary>
    public MathPlane3DSectionViewModel MathPlane3D { get; }

    // ── Phase S1 Control Center shell ─────────────────────────────────────
    // Re-presents FloatingMenu + this shell's Show* commands into a nav-rail.
    // Lazily built on first open; shares FloatingMenu so the render window and
    // the shell stay in lock-step.
    private ControlCenterViewModel? _controlCenter;
    public ControlCenterViewModel? ControlCenter
    {
        get => _controlCenter;
        private set => this.RaiseAndSetIfChanged(ref _controlCenter, value);
    }

    /// <summary>#2085 — open the Control Center's Command panel with a poster's
    /// --batch command and copy it to the clipboard.</summary>
    public void OpenPosterCommand(FracturingFog.Imaging.PosterJob job)
    {
        var cc = EnsureControlCenter();
        string text = cc.SeedPosterCommand(job);
        IsControlCenterVisible = true;
        if (!string.IsNullOrEmpty(text)) RequestCopyToClipboard(text);
    }

    private void ShowControlCenter()
    {
        EnsureControlCenter();
        IsControlCenterVisible = !IsControlCenterVisible;
    }

    /// <summary>Create the Control Center VM (once) without showing it, firing
    /// <see cref="ControlCenterCreated"/> so the host wires its delegates. Returns
    /// the live VM — used by the workspace restore opener for detached panels
    /// (#494), which must reach the VM even if the Control Center was never shown.</summary>
    public ControlCenterViewModel EnsureControlCenter()
    {
        if (ControlCenter == null)
        {
            ControlCenter = new ControlCenterViewModel(this);
            // Let the host wire the Control Center's workspace prompt/picker
            // delegates (#433) — UI.Avalonia can't reach the Hosting dialogs.
            ControlCenterCreated?.Invoke(this, ControlCenter);
        }
        return ControlCenter;
    }

    /// <summary>Raised once, when the Control Center VM is first created, so the
    /// host can wire its workspace name-prompt + file-picker delegates.</summary>
    public event EventHandler<ControlCenterViewModel>? ControlCenterCreated;

    /// <summary>VCR transport for the running slideshow. Shown only while
    /// <see cref="IsSlideshowVcrVisible"/> is true.</summary>
    public SlideshowVcrViewModel SlideshowVcr { get; }

    private bool _isSlideshowVcrVisible;
    public bool IsSlideshowVcrVisible
    {
        get => _isSlideshowVcrVisible;
        set => this.RaiseAndSetIfChanged(ref _isSlideshowVcrVisible, value);
    }

    // ── Lazy dialog VMs ───────────────────────────────────────────────────

    private ColorThemeEditorViewModel? _colorThemeEditor;
    public ColorThemeEditorViewModel? ColorThemeEditor
    {
        get => _colorThemeEditor;
        private set => this.RaiseAndSetIfChanged(ref _colorThemeEditor, value);
    }

    // #2092: the Help Centre (one window for every help page and guide).
    private HelpCentreViewModel? _help;
    public HelpCentreViewModel? Help
    {
        get => _help;
        private set => this.RaiseAndSetIfChanged(ref _help, value);
    }

    private WatermarkEditorViewModel? _watermarkEditor;
    public WatermarkEditorViewModel? WatermarkEditor
    {
        get => _watermarkEditor;
        private set => this.RaiseAndSetIfChanged(ref _watermarkEditor, value);
    }

    /// <summary>Animation Roadmap Phase 3c. Lazily-constructed VM for the
    /// Animation Editor dialog; null until the first ShowAnimationEditor call.</summary>
    private AnimationEditorViewModel? _animationEditor;
    public AnimationEditorViewModel? AnimationEditor
    {
        get => _animationEditor;
        private set => this.RaiseAndSetIfChanged(ref _animationEditor, value);
    }

    /// <summary>Animation Roadmap Sub-goal B. Lazily-constructed VM for the
    /// Region Editor dialog; rebuilt per Show so it always targets the
    /// currently-selected region.</summary>
    private RegionEditorViewModel? _regionEditor;
    public RegionEditorViewModel? RegionEditor
    {
        get => _regionEditor;
        private set => this.RaiseAndSetIfChanged(ref _regionEditor, value);
    }

    /// <summary>Scene Engine Roadmap Phase S5. Lazily-constructed VM for the
    /// Scene Editor dialog; null until the first ShowSceneEditor call.</summary>
    private SceneEditorViewModel? _sceneEditor;
    public SceneEditorViewModel? SceneEditor
    {
        get => _sceneEditor;
        private set => this.RaiseAndSetIfChanged(ref _sceneEditor, value);
    }

    /// <summary>#2071: the Library over the Asset Manager core (built with it).</summary>
    private LibraryViewModel? _library;
    public LibraryViewModel? Library
    {
        get => _library;
        private set => this.RaiseAndSetIfChanged(ref _library, value);
    }

    /// <summary>#2071: a kind's browser opened on its own as a panel (MainWindow hosts it).</summary>
    public event EventHandler<FracturingFog.Abstractions.Assets.AssetKind>? LibraryPanelRequested;

    /// <summary>#2071: a Library limited to one kind (for a standalone panel), wired like the main one.</summary>
    public LibraryViewModel CreateLibraryPanel(FracturingFog.Abstractions.Assets.AssetKind kind)
    {
        if (AssetManager == null) ShowAssetManagerCore();
        var lib = new LibraryViewModel(AssetManager!, _assetSources, kind);
        WireLibrary(lib);
        return lib;
    }

    private void WireLibrary(LibraryViewModel lib)
    {
        lib.PrimaryRequested += (_, e) => PrimaryAsset(e.Kind, e.Name);
        lib.OpenRequested += (_, e) => EditAsset(e.Kind, e.Name);
        lib.PopOutRequested += (_, k) => LibraryPanelRequested?.Invoke(this, k);
        lib.Notice += (_, text) => MessageRequested?.Invoke(this, new ThemeMessageEventArgs("Library", text, MessageSeverity.Info));
    }

    /// <summary>#2071: the Library's primary action per kind (Go to region, Apply to view, …).</summary>
    private void PrimaryAsset(FracturingFog.Abstractions.Assets.AssetKind kind, string name)
    {
        switch (kind)
        {
            case FracturingFog.Abstractions.Assets.AssetKind.Region:
                JumpToRegion(name);
                FloatingMenu.SetRegionSilent(name);
                break;
            case FracturingFog.Abstractions.Assets.AssetKind.ColorTheme:
                FloatingMenu.SelectedTheme = name;   // #2503: the same pick as the Theme gallery's (picture, names, lighting)
                break;
            case FracturingFog.Abstractions.Assets.AssetKind.UserSystem:
                OpenUserSystemInLab(name);   // #2255 / #2256: the system renders and the Lab opens on it
                break;
            default:
                // Workspaces recall, presets / slideshows open on the item, scenes and
                // code open their editors: the same routes as "Open in editor".
                EditAsset(kind, name);
                break;
        }
    }

    /// <summary>Asset Manager dialog (Sub-goal A); built once on first Show.</summary>
    private AssetManagerViewModel? _assetManager;
    public AssetManagerViewModel? AssetManager
    {
        get => _assetManager;
        private set => this.RaiseAndSetIfChanged(ref _assetManager, value);
    }

    // ── Phase 3 dialogs ──────────────────────────────────────────────────

    private FFClientViewModel? _ffClient;
    public FFClientViewModel? FFClient
    {
        get => _ffClient;
        private set => this.RaiseAndSetIfChanged(ref _ffClient, value);
    }

    private ServerAdminViewModel? _serverAdmin;
    public ServerAdminViewModel? ServerAdmin
    {
        get => _serverAdmin;
        private set => this.RaiseAndSetIfChanged(ref _serverAdmin, value);
    }

    private ClusterDashboardViewModel? _clusterDashboard;
    public ClusterDashboardViewModel? ClusterDashboard
    {
        get => _clusterDashboard;
        private set => this.RaiseAndSetIfChanged(ref _clusterDashboard, value);
    }

    private JobListViewModel? _jobList;
    public JobListViewModel? JobList
    {
        get => _jobList;
        private set => this.RaiseAndSetIfChanged(ref _jobList, value);
    }

    private JobDetailViewModel? _jobDetail;
    public JobDetailViewModel? JobDetail
    {
        get => _jobDetail;
        private set => this.RaiseAndSetIfChanged(ref _jobDetail, value);
    }

    private WorkerDetailViewModel? _workerDetail;
    public WorkerDetailViewModel? WorkerDetail
    {
        get => _workerDetail;
        private set => this.RaiseAndSetIfChanged(ref _workerDetail, value);
    }

    private MasterConfigViewModel? _masterConfig;
    public MasterConfigViewModel? MasterConfig
    {
        get => _masterConfig;
        private set => this.RaiseAndSetIfChanged(ref _masterConfig, value);
    }

    // ── Window visibility flags (bound to Window.IsVisible) ──────────────

    private bool _isFloatingMenuVisible;
    public bool IsFloatingMenuVisible
    {
        get => _isFloatingMenuVisible;
        set => this.RaiseAndSetIfChanged(ref _isFloatingMenuVisible, value);
    }

    private bool _isControlCenterVisible;
    public bool IsControlCenterVisible
    {
        get => _isControlCenterVisible;
        set => this.RaiseAndSetIfChanged(ref _isControlCenterVisible, value);
    }

    /// <summary>Render-window always-on-top. MainWindow mirrors this onto its
    /// Window.Topmost; the Control Center + the context-menu "On Top" item both
    /// drive it so the two stay in sync.</summary>
    private bool _isRenderTopmost;
    public bool IsRenderTopmost
    {
        get => _isRenderTopmost;
        set => this.RaiseAndSetIfChanged(ref _isRenderTopmost, value);
    }

    private bool _isColorThemeEditorVisible;
    public bool IsColorThemeEditorVisible
    {
        get => _isColorThemeEditorVisible;
        set => this.RaiseAndSetIfChanged(ref _isColorThemeEditorVisible, value);
    }

    private bool _isWatermarkEditorVisible;
    public bool IsWatermarkEditorVisible
    {
        get => _isWatermarkEditorVisible;
        set
        {
            this.RaiseAndSetIfChanged(ref _isWatermarkEditorVisible, value);
            // Dropping the editor drops its unsaved draft, so the overlay falls
            // back to the saved-library chain instead of pinning whatever was
            // last typed. Done here rather than on CloseRequested because the
            // editor can also be dismissed by the shell without raising it.
            if (!value) Main.DraftWatermark = null;
        }
    }

    private bool _isAnimationEditorVisible;
    public bool IsAnimationEditorVisible
    {
        get => _isAnimationEditorVisible;
        set
        {
            this.RaiseAndSetIfChanged(ref _isAnimationEditorVisible, value);
            // #962 — hiding the editor (title-bar X hides, it doesn't close) is an
            // explicit stop: end its preview and restore what it moved.
            if (!value) AnimationEditor?.EndPreview();
        }
    }

    private bool _isMathStudioVisible;
    /// <summary>#2087 — the Math Studio window (Math Plane 2D with the render docked);
    /// MainWindow.SyncMathStudio shows / hides it.</summary>
    public bool IsMathStudioVisible
    {
        get => _isMathStudioVisible;
        set => this.RaiseAndSetIfChanged(ref _isMathStudioVisible, value);
    }

    private bool _isMathStudio3DVisible;
    /// <summary>#2088 — the Math Studio 3D window (Math Plane 3D with the render docked);
    /// MainWindow.SyncMathStudio3D shows / hides it.</summary>
    public bool IsMathStudio3DVisible
    {
        get => _isMathStudio3DVisible;
        set => this.RaiseAndSetIfChanged(ref _isMathStudio3DVisible, value);
    }

    private bool _isSceneEditorVisible;
    public bool IsSceneEditorVisible
    {
        get => _isSceneEditorVisible;
        set => this.RaiseAndSetIfChanged(ref _isSceneEditorVisible, value);
    }

    private bool _isRegionEditorVisible;
    public bool IsRegionEditorVisible
    {
        get => _isRegionEditorVisible;
        set => this.RaiseAndSetIfChanged(ref _isRegionEditorVisible, value);
    }

    private bool _isAssetManagerVisible;
    public bool IsAssetManagerVisible
    {
        get => _isAssetManagerVisible;
        set => this.RaiseAndSetIfChanged(ref _isAssetManagerVisible, value);
    }

    private bool _isHelpVisible;
    public bool IsHelpVisible
    {
        get => _isHelpVisible;
        set => this.RaiseAndSetIfChanged(ref _isHelpVisible, value);
    }

    private bool _isStatusBarVisible = true;
    /// <summary>Bound to the MainWindow status row's IsVisible. Toggled by
    /// the Status checkbox on FloatingMenu.</summary>
    public bool IsStatusBarVisible
    {
        get => _isStatusBarVisible;
        set => this.RaiseAndSetIfChanged(ref _isStatusBarVisible, value);
    }

    private bool _isToolbarVisible = true;
    /// <summary>Bound to the MainWindow toolbar row's IsVisible. Toggled by
    /// the Toolbar context-menu item.</summary>
    public bool IsToolbarVisible
    {
        get => _isToolbarVisible;
        set => this.RaiseAndSetIfChanged(ref _isToolbarVisible, value);
    }

    private bool _isServerAdminVisible;
    public bool IsServerAdminVisible
    {
        get => _isServerAdminVisible;
        set => this.RaiseAndSetIfChanged(ref _isServerAdminVisible, value);
    }

    private bool _isClusterDashboardVisible;
    public bool IsClusterDashboardVisible
    {
        get => _isClusterDashboardVisible;
        set => this.RaiseAndSetIfChanged(ref _isClusterDashboardVisible, value);
    }

    private bool _isJobListVisible;
    public bool IsJobListVisible
    {
        get => _isJobListVisible;
        set => this.RaiseAndSetIfChanged(ref _isJobListVisible, value);
    }

    private bool _isJobDetailVisible;
    public bool IsJobDetailVisible
    {
        get => _isJobDetailVisible;
        set => this.RaiseAndSetIfChanged(ref _isJobDetailVisible, value);
    }

    private bool _isWorkerDetailVisible;
    public bool IsWorkerDetailVisible
    {
        get => _isWorkerDetailVisible;
        set => this.RaiseAndSetIfChanged(ref _isWorkerDetailVisible, value);
    }

    private bool _isMasterConfigVisible;
    public bool IsMasterConfigVisible
    {
        get => _isMasterConfigVisible;
        set => this.RaiseAndSetIfChanged(ref _isMasterConfigVisible, value);
    }

    // ── Window title (program name + version + renderer description) ────
    // Mirrors legacy MainForm: "{ProgramName} v{ProgramVersion} — {renderer}".
    // Bootstrap sets ProgramName/ProgramVersion from HostHelpContentProvider
    // (which reads assembly version), then composes the renderer suffix once
    // the IFractalRenderer is up.

    private string _programName = "Fracturing Fog";
    public string ProgramName
    {
        get => _programName;
        set { this.RaiseAndSetIfChanged(ref _programName, value); RebuildWindowTitle(); }
    }

    private string _programVersion = "";
    public string ProgramVersion
    {
        get => _programVersion;
        set { this.RaiseAndSetIfChanged(ref _programVersion, value); RebuildWindowTitle(); }
    }

    private string _rendererDescription = "";
    public string RendererDescription
    {
        get => _rendererDescription;
        set { this.RaiseAndSetIfChanged(ref _rendererDescription, value); RebuildWindowTitle(); }
    }

    private string _windowTitle = "Fracturing Fog";
    public string WindowTitle
    {
        get => _windowTitle;
        private set => this.RaiseAndSetIfChanged(ref _windowTitle, value);
    }

    /// <summary>#1787 — push the GPU deep zoom toggle's effective state and the stored
    /// deep-route calibration onto the Control Center (also called when it opens).</summary>
    public void SyncDeepRouteUi()
    {
        var host = Main.RenderHost;
        FloatingMenu.SetGpuDeepZoomState(host.GpuDeepZoom, host.GpuDeepZoomUnavailableReason);
        FloatingMenu.DeepRouteSummary = host.DeepRouteSummary;
    }

    // #1787 — the calibration completes on its own thread.
    private static void PostToUi(Action a)
    {
        if (global::Avalonia.Threading.Dispatcher.UIThread.CheckAccess()) a();
        else global::Avalonia.Threading.Dispatcher.UIThread.Post(a);
    }

    private void RebuildWindowTitle()
    {
        string ver = string.IsNullOrEmpty(_programVersion) ? "" : $" v{_programVersion}";
        string ren = string.IsNullOrEmpty(_rendererDescription) ? "" : $"  —  {_rendererDescription}";
        string diag = BuildDiagnosticSuffix();
        WindowTitle = $"{_programName}{ver}{ren}{diag}";
    }

    private string BuildDiagnosticSuffix()
    {
        var sb = new System.Text.StringBuilder();
        if (AnimationClock.IsPaused) sb.Append("  [PAUSED]");   // #1245
        if (Main.RenderHost.MandelbrotDisableAcceleration) sb.Append("  [ACCEL OFF]");
        if (Main.RenderHost.MandelbrotDisableSeriesApproximation) sb.Append("  [SA OFF]");
        if (Main.RenderHost.MandelbrotDisableDdBla) sb.Append("  [DD-BLA OFF]");
        if (!Main.RenderHost.MandelbrotAllowPtRebasing) sb.Append("  [REBASE OFF]");
        // GPU relief raymarch is default ON (Slice 4 parity). Flag the degraded
        // state — CPU sphere-trace forced — only while relief raymarch is active,
        // so plain 2D sessions never carry the suffix.
        var rp = Main.RenderHost.ViewState.FractalParameters;
        if (rp.Relief2DEnabled && rp.Relief2DRaymarch && !rp.Relief2DGpuRaymarch)
            sb.Append("  [RELIEF GPU OFF]");
        // #1671 — saved switches this launch skipped (safe mode, or Shift at startup).
        if (FracturingFog.Cli.EnvSafeMode.Current is { Skipped.Count: > 0 } plan)
            sb.Append(plan.ShiftSkipped ? "  [SAVED SWITCHES SKIPPED]" : "  [SAFE MODE]");
        return sb.ToString();
    }

    /// <summary>Toggle BLA + SA bypass on the legacy MandelbrotCalculator HP
    /// path. Used to isolate deep-zoom precision regressions. Title gains a
    /// <c>[ACCEL OFF]</c> suffix when on. Retriggers the current frame.
    /// Drives the menu checkbox; menu event handler does the actual flag +
    /// trigger so both paths stay in lockstep.</summary>
    public void ToggleMandelbrotAcceleration()
        => FloatingMenu.BypassAcceleration = !FloatingMenu.BypassAcceleration;

    /// <summary>Toggle SA prelude bypass on the legacy MandelbrotCalculator HP
    /// path (BLA still applies). Used to isolate SA-induced artefacts vs BLA
    /// errors. Title gains a <c>[SA OFF]</c> suffix when on.</summary>
    public void ToggleMandelbrotSeriesApproximation()
        => FloatingMenu.BypassSeriesApproximation = !FloatingMenu.BypassSeriesApproximation;

    /// <summary>Toggle DD-precision BLA bypass — when on, the legacy single-
    /// precision BLA table runs (pre-Wave-2.10 behaviour). Title gains a
    /// <c>[DD-BLA OFF]</c> suffix while on.</summary>
    public void ToggleMandelbrotDdBla()
        => FloatingMenu.BypassDdBla = !FloatingMenu.BypassDdBla;

    /// <summary>Slice 4 (#158) — toggle the GPU relief-raymarch path (default ON).
    /// Bound to Ctrl+Shift+G. When off, the CPU sphere-trace (the full-FX parity
    /// oracle) renders instead; the title gains a <c>[RELIEF GPU OFF]</c> suffix
    /// while relief raymarch is active. Retriggers via the Main VM property.</summary>
    public void ToggleReliefGpuRaymarch()
        => ReliefGpuRaymarch = !ReliefGpuRaymarch;

    /// <summary>Shell-level proxy for <see cref="MainViewModel.ReliefGpuRaymarch"/>
    /// so the Control Center checkbox and the Ctrl+Shift+G hotkey drive the same
    /// path — both raise this property (keeping the checkbox in sync) and rebuild
    /// the window title (keeping the <c>[RELIEF GPU OFF]</c> suffix current).</summary>
    public bool ReliefGpuRaymarch
    {
        get => Main.ReliefGpuRaymarch;
        set
        {
            if (Main.ReliefGpuRaymarch == value) return;
            Main.ReliefGpuRaymarch = value;
            this.RaisePropertyChanged();
            RebuildWindowTitle();
        }
    }

    // ── Local server indicator (status bar dot) ──────────────────────────

    private string _localServerIndicator = "● Server: off";
    public string LocalServerIndicator
    {
        get => _localServerIndicator;
        set => this.RaiseAndSetIfChanged(ref _localServerIndicator, value);
    }

    private string _localServerBrush = "#666666";
    public string LocalServerBrush
    {
        get => _localServerBrush;
        set => this.RaiseAndSetIfChanged(ref _localServerBrush, value);
    }

    private DispatcherTimer? _serverPingTimer;
    public void StartServerPing(int defaultPort)
    {
        if (_serverPingTimer != null) return;
        // Async probe — the sync overload would Wait(500ms) on the
        // dispatcher every tick when the server is down, freezing the
        // UI thread.
        _serverPingTimer = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, async (_, _) =>
        {
            bool up = await FracturingFog.Server.ServerInstanceProbe.IsListeningAsync("127.0.0.1", defaultPort).ConfigureAwait(true);
            LocalServerIndicator = up ? $"● Server: running ({defaultPort})" : "● Server: off";
            LocalServerBrush = up ? "#5DD27B" : "#666666";
        });
        _serverPingTimer.Start();
        // Fire one immediate probe so the indicator isn't grey for 5 s on launch.
        _ = Task.Run(async () =>
        {
            bool up0 = await FracturingFog.Server.ServerInstanceProbe.IsListeningAsync("127.0.0.1", defaultPort).ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                LocalServerIndicator = up0 ? $"● Server: running ({defaultPort})" : "● Server: off";
                LocalServerBrush = up0 ? "#5DD27B" : "#666666";
            });
        });
    }

    // ── Render-busy indicator (status bar dot) ───────────────────────────
    //
    // A shared "something expensive is rendering" chip for the status bar,
    // mirroring the Server dot. Long jobs (scene export, poster prints, wallpaper,
    // server-dispatched renders) wrap their work in BeginRenderBusy(label); the
    // chip shows the most-recent active job and hides when the last one ends. The
    // dot is yellow (#FFCC00) — an in-progress signal that stays legible for
    // red/green-colorblind users. A job may pass an onCancel action; the chip then
    // shows a Cancel button that invokes it.

    private sealed class BusyEntry
    {
        public string Label = "";
        public Action? OnCancel;
    }

    private readonly System.Collections.Generic.List<BusyEntry> _busy = new();
    private readonly object _busyLock = new();

    private bool _isRenderBusy;
    /// <summary>True while at least one expensive render job is running — drives
    /// the status-bar "Rendering…" chip's visibility.</summary>
    public bool IsRenderBusy
    {
        get => _isRenderBusy;
        private set => this.RaiseAndSetIfChanged(ref _isRenderBusy, value);
    }

    private string _renderBusyText = "";
    /// <summary>Label shown in the busy chip, e.g. "● Rendering scene… 42%".</summary>
    public string RenderBusyText
    {
        get => _renderBusyText;
        private set => this.RaiseAndSetIfChanged(ref _renderBusyText, value);
    }

    private bool _renderBusyCancellable;
    /// <summary>True when the current (most-recent) job supplied a cancel action —
    /// drives the chip's Cancel button visibility.</summary>
    public bool RenderBusyCancellable
    {
        get => _renderBusyCancellable;
        private set => this.RaiseAndSetIfChanged(ref _renderBusyCancellable, value);
    }

    /// <summary>Cancel the current (most-recent) cancellable job.</summary>
    public ReactiveCommand<Unit, Unit> CancelRenderBusyCommand { get; }

    private void RefreshBusyChip()
    {
        BusyEntry? top;
        int count;
        lock (_busyLock)
        {
            count = _busy.Count;
            top = count > 0 ? _busy[^1] : null;
        }
        void Apply()
        {
            IsRenderBusy = count > 0;
            RenderBusyText = top != null ? "● " + top.Label : "";
            RenderBusyCancellable = top?.OnCancel != null;
        }
        if (Dispatcher.UIThread.CheckAccess()) Apply();
        else Dispatcher.UIThread.Post(Apply);
    }

    /// <summary>Begin an expensive render job: shows the status-bar chip with
    /// <paramref name="label"/>. Dispose the returned scope when done (safe from
    /// any thread). Concurrent jobs coexist; the chip shows the most recent.
    /// An optional <paramref name="onCancel"/> surfaces a Cancel button.</summary>
    public IDisposable BeginRenderBusy(string label, Action? onCancel = null)
    {
        var entry = new BusyEntry { Label = label, OnCancel = onCancel };
        lock (_busyLock) _busy.Add(entry);
        RefreshBusyChip();
        return new RenderBusyScope(this, entry);
    }

    /// <summary>Update a running job's chip label (e.g. progress percent). Updates
    /// the currently-shown job. No-op when nothing is busy. Safe from any thread.</summary>
    public void UpdateRenderBusy(string label)
    {
        lock (_busyLock)
        {
            if (_busy.Count == 0) return;
            _busy[^1].Label = label;
        }
        RefreshBusyChip();
    }

    private void EndRenderBusy(BusyEntry entry)
    {
        lock (_busyLock) _busy.Remove(entry);
        RefreshBusyChip();
    }

    private void CancelCurrentBusy()
    {
        Action? cancel;
        lock (_busyLock) cancel = _busy.Count > 0 ? _busy[^1].OnCancel : null;
        try { cancel?.Invoke(); } catch { /* cancel is best-effort */ }
    }

    private sealed class RenderBusyScope : IDisposable
    {
        private ShellViewModel? _owner;
        private readonly BusyEntry _entry;
        public RenderBusyScope(ShellViewModel owner, BusyEntry entry) { _owner = owner; _entry = entry; }
        public void Dispose()
        {
            var o = System.Threading.Interlocked.Exchange(ref _owner, null);
            o?.EndRenderBusy(_entry);
        }
    }

    // ── Top-level commands ────────────────────────────────────────────────

    public ReactiveCommand<Unit, bool> ShowFloatingMenuCommand { get; }
    public ReactiveCommand<Unit, Unit> ShowHelpCommand { get; }
    public ReactiveCommand<Unit, Unit> ShowColorThemeEditorCommand { get; }
    public ReactiveCommand<Unit, Unit> ShowControlCenterCommand { get; }
    public ReactiveCommand<Unit, Unit> ShowRegionEditorCommand { get; }
    public ReactiveCommand<Unit, Unit> ShowAssetManagerCommand { get; }
    /// <summary>Scene Engine Roadmap Phase S5 — opens the Scene Editor.</summary>
    public ReactiveCommand<Unit, Unit> ShowSceneEditorCommand { get; }
    public ReactiveCommand<Unit, Unit> ShowColorGenEditorCommand { get; }
    public ReactiveCommand<Unit, Unit> ShowFractalParamsCommand { get; }

    /// <summary>Opens the full ASCII FX panel (per-effect control for #229).</summary>
    public ReactiveCommand<Unit, Unit> ShowAsciiFxPanelCommand { get; }

    /// <summary>S2 — opens the standalone Volumetric Lighting &amp; FX panel
    /// (the Lighting/FX block on its own, not buried inside Fractal Params).</summary>
    public ReactiveCommand<Unit, Unit> ShowLightingFxCommand { get; }

    /// <summary>#2111 — the Lighting &amp; FX window is open; setting it opens or closes the window.</summary>
    public bool IsLightingFxVisible
    {
        get => FracturingFog.UI.Avalonia.Services.WindowService.IsLightingFxOpen;
        set
        {
            if (value != IsLightingFxVisible) LightingFxRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>#147 — opens the standalone Relief 3D panel from the shell
    /// (Control Center), independent of the Fractal Params dialog so closing
    /// Params leaves Relief 3D open.</summary>
    public ReactiveCommand<Unit, Unit> ShowRelief3DCommand { get; }

    /// <summary>Launches the standalone Big Buttons kid dialog (Color / Place /
    /// Show) from the Control Center View section and auto-closes the Control
    /// Center.</summary>
    public ReactiveCommand<Unit, Unit> ShowBigButtonsCommand { get; }

    // Context-menu commands (right-click on render surface).
    public ReactiveCommand<Unit, bool> ToggleToolbarCommand { get; }
    public ReactiveCommand<Unit, bool> ToggleStatusBarCommand { get; }
    public ReactiveCommand<Unit, bool> ToggleGridCommand { get; }
    public ReactiveCommand<Unit, bool> ToggleWatermarkCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleSpanCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleSlideshowCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleVideoCommand { get; }

    // ── Instant record (#945) ──────────────────────────────────────────────
    // One-touch capture of the render window as-is (F9 / toolbar / context
    // menu). The engine writes a lossless temp intermediate; on stop the host
    // (LiveRecordingReady) prompts for format / quality and encodes.

    /// <summary>Toggle instant recording on / off.</summary>
    public ReactiveCommand<Unit, Unit> ToggleLiveRecordingCommand { get; }

    /// <summary>Raised on the UI thread when a recording stops with frames
    /// captured. The handler owns (and must delete) <c>result.Folder</c>.</summary>
    public event EventHandler<LiveRecordingResult>? LiveRecordingReady;

    /// <summary>Display sampling rate while recording (1..60), persisted in
    /// the Quick Record prefs (#946).</summary>
    public int LiveRecordingCaptureFps => OutputProfileStore.Current.CaptureFps;   // #2081 — from the Output profile

    // True while the current recording was started by a run's Record flag
    // (Video run, or an Image / Animation slideshow) so the run's Stopped ends it.
    private bool _liveRecOwnedByRun;

    public bool IsLiveRecordingAvailable => _liveRec != null;

    private bool _isLiveRecording;
    /// <summary>Two-way for the toolbar toggle: setting it starts / stops.</summary>
    public bool IsLiveRecording
    {
        get => _isLiveRecording;
        set { if (value != _isLiveRecording) ToggleLiveRecording(); }
    }

    /// <summary>Toolbar / menu caption — "● Rec" idle, "■ 01:23" recording.</summary>
    public string LiveRecordingLabel => _isLiveRecording
        ? $"■ {FormatElapsed(_liveRec?.LiveRecordingElapsed ?? TimeSpan.Zero)}"
        : "● Rec";

    /// <summary>Board 1 stacked Rec button: the glyph line (● idle, ■ recording).</summary>
    public string LiveRecordingGlyph => _isLiveRecording ? "■" : "●";

    /// <summary>Board 1 stacked Rec button: the text line ("Rec", or the elapsed time).</summary>
    public string LiveRecordingText => _isLiveRecording
        ? FormatElapsed(_liveRec?.LiveRecordingElapsed ?? TimeSpan.Zero)
        : "Rec";

    private DispatcherTimer? _liveRecTimer;

    private static string FormatElapsed(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
                          : t.ToString(@"mm\:ss", CultureInfo.InvariantCulture);

    private void ToggleLiveRecording()
    {
        if (_liveRec == null)
        {
            Main.SetStatus("Recording is not available on this renderer.");
            this.RaisePropertyChanged(nameof(IsLiveRecording));
            return;
        }

        if (!_liveRec.IsLiveRecording)
        {
            _isLiveRecording = _liveRec.StartLiveRecording(LiveRecordingCaptureFps);
            if (_isLiveRecording)
            {
                _liveRecTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background,
                    (_, _) =>
                    {
                        this.RaisePropertyChanged(nameof(LiveRecordingLabel)); this.RaisePropertyChanged(nameof(LiveRecordingGlyph)); this.RaisePropertyChanged(nameof(LiveRecordingText));
                        if (_liveRec is { IsLiveRecording: true } lr)
                            Main.SetStatus($"● REC {FormatElapsed(lr.LiveRecordingElapsed)} — {lr.LiveRecordingFrameCount} frames (F9 to stop)");
                    });
                _liveRecTimer.Start();
            }
        }
        else
        {
            _liveRecTimer?.Stop();
            _isLiveRecording = false;
            _liveRecOwnedByRun = false;
            var result = _liveRec.StopLiveRecording();
            if (result != null) LiveRecordingReady?.Invoke(this, result);
        }
        this.RaisePropertyChanged(nameof(IsLiveRecording));
        this.RaisePropertyChanged(nameof(LiveRecordingLabel)); this.RaisePropertyChanged(nameof(LiveRecordingGlyph)); this.RaisePropertyChanged(nameof(LiveRecordingText));
    }
    public ReactiveCommand<Unit, Unit> SaveRegionCommand { get; }
    public ReactiveCommand<Unit, Unit> ScreenshotCommand { get; }
    public ReactiveCommand<Unit, Unit> AsciiArtCommand { get; }
    public ReactiveCommand<Unit, Unit> AovExrCommand { get; }
    public ReactiveCommand<Unit, Unit> RegradeExrCommand { get; }
    public ReactiveCommand<Unit, Unit> RecordAsciiCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleSlideshowLockRegionCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleSlideshowFocusCommand { get; }

    // Captured FloatingMenu.Adaptive value at slideshow start. Restored when
    // the engine stops so the user's pre-slideshow Adaptive setting comes
    // back instead of leaving the slider stuck at whatever value the
    // adaptive-sweep loop landed on (forced Loop=true under audio-reactive
    // means the sweep parks mid-cycle on Stop). -1 = no sweep this run, skip restore.
    private int _adaptivePreSweepValue = -1;

    private bool _slideshowLockRegion;
    /// <summary>Mirror of SlideshowEngine.LockRegion — when true the cycler
    /// pins the current region and rotates only themes. Setter forwards to
    /// the engine when running so toggles take effect mid-slideshow.</summary>
    public bool SlideshowLockRegion
    {
        get => _slideshowLockRegion;
        set
        {
            this.RaiseAndSetIfChanged(ref _slideshowLockRegion, value);
            if (_slideshow != null) _slideshow.LockRegion = value;
        }
    }

    private bool _slideshowFocusRegion = true;
    /// <summary>Mirror of SlideshowEngine.FocusRegion. Defaults true (Region
    /// Focus, 3 themes/region) to match legacy MainForm._slideshowFocusRegion.
    /// Menu label shows the *next* action: true → "More Colors", false →
    /// "More Regions".</summary>
    public bool SlideshowFocusRegion
    {
        get => _slideshowFocusRegion;
        set
        {
            this.RaiseAndSetIfChanged(ref _slideshowFocusRegion, value);
            if (_slideshow != null) _slideshow.FocusRegion = value;
        }
    }

    /// <summary>True while the Avalonia slideshow cycler is running. Drives
    /// enable state for the slideshow-specific context-menu items.</summary>
    public bool IsSlideshowRunning => _slideshow is { IsRunning: true };

    // ── MiniMap overlay (UI-gap #10) ─────────────────────────────────────
    // The MiniMap VM holds the thumbnail bitmap + the current view centre/
    // zoom so the indicator paints over the right pixel. The host renders
    // the thumbnail offscreen (see AvaloniaShellBootstrap.RenderMiniMap)
    // and pushes it in via SetThumbnail.
    public MiniMapViewModel MiniMap { get; } = new();

    private bool _isMiniMapVisible;
    public bool IsMiniMapVisible
    {
        get => _isMiniMapVisible;
        set
        {
            this.RaiseAndSetIfChanged(ref _isMiniMapVisible, value);
            if (value) MiniMapVisibilityChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Fires when MiniMap is shown so the host can kick a thumbnail
    /// render. Host watches via FrameCompleted for ongoing centre/zoom
    /// updates after the initial render.</summary>
    public event EventHandler? MiniMapVisibilityChanged;

    public ReactiveCommand<Unit, bool> ToggleMiniMapCommand { get; private set; } = null!;

    // ── MiniDepth overlay (UI-gap #11) ──────────────────────────────────
    private bool _isMiniDepthVisible;
    public bool IsMiniDepthVisible
    {
        get => _isMiniDepthVisible;
        set => this.RaiseAndSetIfChanged(ref _isMiniDepthVisible, value);
    }

    public ReactiveCommand<Unit, bool> ToggleMiniDepthCommand { get; private set; } = null!;

    // ── Post-FX HUD overlay (S2) ────────────────────────────────────────
    // A borderless brightness/contrast/adaptive strip tethered to a render-
    // window corner, bound to FloatingMenu (same props the Control Center
    // Post-FX panel uses). Host wires the tether in MainWindow.SyncPostFxHud.
    private bool _isPostFxHudVisible;
    public bool IsPostFxHudVisible
    {
        get => _isPostFxHudVisible;
        set => this.RaiseAndSetIfChanged(ref _isPostFxHudVisible, value);
    }

    public ReactiveCommand<Unit, bool> TogglePostFxHudCommand { get; private set; } = null!;

    // ── Chaotic-billiard ray-path inset (#1447) ─────────────────────────
    // A tethered window that traces the launch under the pointer (and pinned
    // launches) in real space. Host wires the tracing on BilliardRayInset and
    // MainWindow.SyncBilliardRayInset the window + input hooks.
    public BilliardRayInsetViewModel BilliardRayInset { get; } = new();

    private bool _isBilliardRayInsetVisible;
    public bool IsBilliardRayInsetVisible
    {
        get => _isBilliardRayInsetVisible;
        set => this.RaiseAndSetIfChanged(ref _isBilliardRayInsetVisible, value);
    }

    public ReactiveCommand<Unit, bool> ToggleBilliardRayInsetCommand { get; private set; } = null!;

    // ── Floating standalone status panel (#499) ─────────────────────────────
    // A borderless, drag-to-move window mirroring the docked status bar. Host
    // creates/positions it in MainWindow.SyncStatusPanel; registered for
    // workspace capture/restore.
    private bool _isStatusPanelVisible;
    public bool IsStatusPanelVisible
    {
        get => _isStatusPanelVisible;
        set => this.RaiseAndSetIfChanged(ref _isStatusPanelVisible, value);
    }

    public ReactiveCommand<Unit, bool> ToggleStatusPanelCommand { get; private set; } = null!;

    // ── Floating standalone toolbar panel (#514) ────────────────────────────
    // A borderless, drag-to-move/resize window mirroring the docked toolbar.
    // Host creates/positions it in MainWindow.SyncToolbarPanel; registered for
    // workspace capture/restore. Independent of the docked toolbar.
    private bool _isToolbarPanelVisible;
    public bool IsToolbarPanelVisible
    {
        get => _isToolbarPanelVisible;
        set => this.RaiseAndSetIfChanged(ref _isToolbarPanelVisible, value);
    }

    public ReactiveCommand<Unit, bool> ToggleToolbarPanelCommand { get; private set; } = null!;

    /// <summary>Host-supplied palette sampler. Returns the packed ARGB color
    /// for a smooth-iteration index against the active IColorMap. Used by
    /// MiniDepthControl to draw a theme-coloured gradient strip. Bootstrap
    /// sets this once at startup; null means MiniDepth falls back to the
    /// built-in HSV ramp.</summary>
    public Func<int, uint>? SamplePaletteColor { get; set; }

    /// <summary>#1235 — render a small Julia-set preview J_c (z² + c) at the given
    /// constant in the current theme, as 0xAARRGGBB pixels (width, height).
    /// Set by the host; called on the UI thread (it snapshots the live theme).</summary>
    public Func<double, double, int, int, uint[]?>? RenderJuliaPreview { get; set; }

    /// <summary>#1242 — set the User Equation z₀ seed (null = z₀ = 0) and
    /// re-render, through the equation editor when it is open so its seed box
    /// follows. Set by the host.</summary>
    public Action<string?>? SetUserEquationSeed { get; set; }

    /// <summary>#1952 — the User Equation of the given parameters as a map the deep finders can step in
    /// BigFloat, or null with the reason. The evaluator is the engine's, so the host sets this.</summary>
    public Func<FracturingFog.Models.FractalParameters, (FracturingFog.Abstractions.Explore.IDeepOrbitMap? Map, string? Why)>? CreateDeepEquationMap { get; set; }

    /// <summary>Auto-explore probe factory (#1190), set by the host: given a
    /// probe size, returns a renderer of square views of the CURRENT family,
    /// parameters and theme (snapshotted at the call, on the UI thread) that
    /// the explorer calls from a worker thread.</summary>
    public Func<int, Func<FracturingFog.Abstractions.Explore.ExploreView,
        System.Threading.CancellationToken, FracturingFog.Abstractions.Explore.ProbeField?>?>? CreateExploreProbe { get; set; }

    /// <summary>Host-supplied current swatch colour (packed ARGB). MiniDepth
    /// uses it to pick a high-contrast indicator colour over the gradient.</summary>
    public Func<uint>? GetCurrentSwatchArgb { get; set; }

    // ── Mini Mode (UI-gap #12) ──────────────────────────────────────────
    // Mini Mode shrinks the host window to a small borderless always-on-top
    // panel that keeps the fractal visible while the user works elsewhere.
    // Toolbar + status bar are hidden; prior window geometry restores on
    // exit. The host (MainWindow code-behind) owns the actual Window
    // mutation — ShellViewModel just signals via MiniModeToggleRequested
    // so UI.Avalonia stays free of Window.WindowState/Decorations APIs.
    private bool _isMiniMode;
    public bool IsMiniMode
    {
        get => _isMiniMode;
        set
        {
            if (this.RaiseAndSetIfChangedReturnsChanged(ref _isMiniMode, value))
                MiniModeToggleRequested?.Invoke(this, value);
        }
    }

    /// <summary>Fires when the user toggles Mini Mode. Bool payload is the
    /// target state — true to enter mini mode (shrink + borderless +
    /// topmost), false to restore the prior geometry.</summary>
    public event EventHandler<bool>? MiniModeToggleRequested;

    public ReactiveCommand<Unit, bool> ToggleMiniModeCommand { get; private set; } = null!;

    // ── Toy Mode ────────────────────────────────────────────────────────
    // Tighter than Mini Mode: borderless, no toolbar, no status bar, on
    // top, and left-click-drag moves the window (pan is sacrificed). Lives
    // alongside Mini Mode but is mutually exclusive — entering Toy exits
    // Mini and vice versa (the host handles the switch).
    private bool _isToyMode;
    public bool IsToyMode
    {
        get => _isToyMode;
        set
        {
            if (this.RaiseAndSetIfChangedReturnsChanged(ref _isToyMode, value))
                ToyModeToggleRequested?.Invoke(this, value);
        }
    }

    public event EventHandler<bool>? ToyModeToggleRequested;

    public ReactiveCommand<Unit, bool> ToggleToyModeCommand { get; private set; } = null!;

    // ── Terminal Mode (ASCII view, #228) ────────────────────────────────
    // Replaces the GPU render surface with a live ASCII / text-art render of
    // the same frame. The GPU surface can be a native window that covers Avalonia
    // content (#2439), so the host toggles its visibility off and shows the AsciiView
    // in its place. Input still flows through the InputSponge, driving the real
    // (now hidden) render underneath. The host code-behind owns the per-frame
    // ASCII pump; ShellViewModel just carries the flag + signal.
    private bool _isTerminalMode;
    public bool IsTerminalMode
    {
        get => _isTerminalMode;
        set
        {
            if (this.RaiseAndSetIfChangedReturnsChanged(ref _isTerminalMode, value))
            {
                this.RaisePropertyChanged(nameof(IsAsciiVisible));
                RaiseViewMode();
                TerminalModeToggleRequested?.Invoke(this, value);
            }
        }
    }

    /// <summary>Fires when Terminal Mode toggles. Bool payload is the target
    /// state — true to show the ASCII view, false to restore the GPU surface.</summary>
    public event EventHandler<bool>? TerminalModeToggleRequested;

    public ReactiveCommand<Unit, bool> ToggleTerminalModeCommand { get; private set; } = null!;

    // ── Side-by-side Mode (#228) ────────────────────────────────────────
    // Full GPU render on one half, live ASCII on the other. Mutually exclusive
    // with Terminal Mode (the host enforces the switch). Because the two panels
    // occupy separate columns, the native GPU HWND never overlaps the Avalonia
    // ASCII view, so both composite fine side by side.
    private bool _isSideBySideMode;
    public bool IsSideBySideMode
    {
        get => _isSideBySideMode;
        set
        {
            if (this.RaiseAndSetIfChangedReturnsChanged(ref _isSideBySideMode, value))
            {
                this.RaisePropertyChanged(nameof(IsAsciiVisible));
                RaiseViewMode();
                SideBySideModeToggleRequested?.Invoke(this, value);
            }
        }
    }

    /// <summary>Fires when Side-by-side Mode toggles.</summary>
    public event EventHandler<bool>? SideBySideModeToggleRequested;

    public ReactiveCommand<Unit, bool> ToggleSideBySideModeCommand { get; private set; } = null!;

    // ── Live ASCII recording (#230) ─────────────────────────────────────
    // While on, the host captures every live ASCII frame at wall-clock cadence,
    // so whatever is animating (zoom video / Scene / slideshow / interactive) is
    // recorded. The code-behind starts the host recorder on true, and on false
    // pops a save dialog + serialises / encodes the capture.
    private bool _isAsciiRecording;
    public bool IsAsciiRecording
    {
        get => _isAsciiRecording;
        set
        {
            if (this.RaiseAndSetIfChangedReturnsChanged(ref _isAsciiRecording, value))
                AsciiRecordingToggleRequested?.Invoke(this, value);
        }
    }

    /// <summary>Fires when live ASCII recording toggles (true = start capturing,
    /// false = stop + save).</summary>
    public event EventHandler<bool>? AsciiRecordingToggleRequested;

    /// <summary>True whenever the ASCII view is on screen (either mode). Bound by
    /// controls that should appear only when ASCII is visible (Ramp: FX).</summary>
    public bool IsAsciiVisible => IsTerminalMode || IsSideBySideMode;

    // ── #2058 Color Theme gallery ──────────────────────────────────────────

    private ThemeGalleryViewModel? _themeGallery;

    /// <summary>Toolbar Color Theme gallery (#2058). Hover previews recolour
    /// through <c>IColorThemeService.ApplyTheme</c> only; a pick goes through
    /// <see cref="FloatingMenuViewModel.SelectedTheme"/> — the same path as the
    /// old combo (lighting preset bundle included).</summary>
    public ThemeGalleryViewModel ThemeGallery => _themeGallery ??= new ThemeGalleryViewModel(
        ft => _themeService.EnumerateThemeInfos(ft),
        () => Main.SelectedFractalType,
        () => string.IsNullOrEmpty(FloatingMenu.SelectedTheme) ? _themeService.GetActiveThemeName() : FloatingMenu.SelectedTheme,
        name => _themeService.ApplyTheme(name),
        name => FloatingMenu.SelectedTheme = name,
        FracturingFog.Pickers.PickerStateStore.Shared) { Undo = NewBrowseUndo() };

    // ── #2056 toolbar mode switch (Render / Terminal / Split) ─────────────
    // One segmented group over the two existing toggles; picking a mode turns
    // the other one off first so they never stack. A false write is ignored
    // (the RadioButton group un-checks the old mode as the new one checks).

    /// <summary>Plain render view (no ASCII).</summary>
    public bool IsRenderViewMode
    {
        get => !IsTerminalMode && !IsSideBySideMode;
        set { if (value) { IsSideBySideMode = false; IsTerminalMode = false; } }
    }

    /// <summary>Full-window Terminal (ASCII) view.</summary>
    public bool IsTerminalViewMode
    {
        get => IsTerminalMode && !IsSideBySideMode;
        set { if (value) { IsSideBySideMode = false; IsTerminalMode = true; } }
    }

    /// <summary>Side-by-side render + ASCII view.</summary>
    public bool IsSplitViewMode
    {
        get => IsSideBySideMode;
        set { if (value) { IsTerminalMode = false; IsSideBySideMode = true; } }
    }

    /// <summary>The contextual sub-bar (ASCII toggles / Acid Fog auto-VJ) has content.</summary>
    public bool IsToolbarSubBarVisible => IsAsciiVisible || Main.IsAcidFogType;

    private void RaiseViewMode()
    {
        this.RaisePropertyChanged(nameof(IsRenderViewMode));
        this.RaisePropertyChanged(nameof(IsTerminalViewMode));
        this.RaisePropertyChanged(nameof(IsSplitViewMode));
        this.RaisePropertyChanged(nameof(IsToolbarSubBarVisible));
    }

    // Terminal Mode: drive the glyph ramp from the post-FX pixel luminance
    // instead of the raw smooth field, so an adaptive sweep (or brightness /
    // contrast) modulates glyph density and not just colour. The host code-behind
    // reads this in the ASCII pump and repaints when it flips.
    private bool _asciiRampFromColor;
    public bool AsciiRampFromColor
    {
        get => _asciiRampFromColor;
        set => this.RaiseAndSetIfChanged(ref _asciiRampFromColor, value);
    }

    // ASCII-native FX (#229). The host code-behind reads these in the pump,
    // repaints on change, and runs a repaint timer while an animated one is on.
    // #2499 — the same switches as the FX panel's, so what runs is what the panel shows.
    public bool AsciiFxHue { get => FxPanel.HueCycle; set => FxPanel.HueCycle = value; }
    public bool AsciiFxCrt { get => FxPanel.Crt; set => FxPanel.Crt = value; }
    public bool AsciiFxBreathe { get => FxPanel.Breathe; set => FxPanel.Breathe = value; }

    // #261 / Audio-Reactive Phase 2 — drive the ASCII FX from live audio.
    private bool _asciiFxAudioReactive;
    /// <summary>When true, the live pump routes the built ASCII FX settings
    /// through <see cref="FracturingFog.Imaging.AudioReactiveAsciiFx.Apply"/>
    /// each frame so the terminal view pulses with the music. Turning it on
    /// spins up audio capture (via <see cref="EnsureAudioModulationStarted"/>).</summary>
    public bool AsciiFxAudioReactive
    {
        get => _asciiFxAudioReactive;
        set
        {
            if (value == _asciiFxAudioReactive) return;
            _asciiFxAudioReactive = value;
            // #277 — start (on) or stop (off) capture per overall demand.
            ReconcileAudioCapture?.Invoke();
            this.RaisePropertyChanged();
        }
    }

    /// <summary>Host-supplied getter for the live audio modulation source
    /// (null when no audio backend / not yet started). Set by the bootstrap.</summary>
    public Func<FracturingFog.Audio.IAudioModulationSource?>? GetAudioModulationSource { get; set; }

    /// <summary>Host-supplied hook to ensure audio capture is running, invoked
    /// when an audio-reactive consumer turns on outside a slideshow. Set by the
    /// bootstrap.</summary>
    public Action? EnsureAudioModulationStarted { get; set; }

    /// <summary>#263 — app-scoped audio→param modulation matrix manager. Set by
    /// the bootstrap; drives fractal params from audio via the shared animation
    /// bus. Null in headless / test contexts.</summary>
    public Animation.AudioModulationManager? AudioModulation { get; set; }

    /// <summary>Full per-effect control surface (the "FX…" panel), which also keeps the
    /// presets. The pump reads its snapshot each frame.</summary>
    public AsciiFxPanelViewModel FxPanel { get; } = new();

    /// <summary>ASCII FX presets for the toolbar picker: "None", the built-in ones and the user's own.</summary>
    public System.Collections.Generic.IReadOnlyList<string> AsciiFxPresetNames => FxPanel.PresetNames;

    /// <summary>Selected FX preset, or null when the effects are not those of one.</summary>
    public string? SelectedAsciiFxPreset { get => FxPanel.SelectedPreset; set => FxPanel.SelectedPreset = value; }

    // The names under which the toolbar has what is in the panel.
    private void OnFxPanelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        string? name = e.PropertyName switch
        {
            nameof(AsciiFxPanelViewModel.HueCycle) => nameof(AsciiFxHue),
            nameof(AsciiFxPanelViewModel.Crt) => nameof(AsciiFxCrt),
            nameof(AsciiFxPanelViewModel.Breathe) => nameof(AsciiFxBreathe),
            nameof(AsciiFxPanelViewModel.SelectedPreset) => nameof(SelectedAsciiFxPreset),
            _ => null,
        };
        if (name != null) this.RaisePropertyChanged(name);
    }

    /// <summary>ASCII watermark glyph styles for the toolbar picker. Bound to the
    /// enum so the combo lists Block / PlainLabel / BoxedBanner.</summary>
    public System.Array AsciiWatermarkStyles { get; }
        = System.Enum.GetValues(typeof(FracturingFog.Imaging.AsciiWatermarkStyle));

    /// <summary>Selected ASCII watermark style. Proxies to the render host (via
    /// <see cref="MainViewModel"/>) so live Terminal + ASCII export both use it.</summary>
    public FracturingFog.Imaging.AsciiWatermarkStyle SelectedAsciiWatermarkStyle
    {
        get => Main.AsciiWatermarkStyle;
        set
        {
            if (Main.AsciiWatermarkStyle == value) return;
            Main.AsciiWatermarkStyle = value;
            this.RaisePropertyChanged();
        }
    }

    /// <summary>Build the ASCII FX settings the live pump feeds to the render host
    /// each frame: the full FX panel snapshot. Returns null when nothing is enabled so
    /// the host skips the pass.</summary>
    public FracturingFog.Imaging.AsciiFxSettings? BuildAsciiFxSettings(
        double timeSeconds, double transitionSeconds = 0.0)
    {
        var fx = FxPanel.Snapshot(timeSeconds);
        fx.TransitionTimeSeconds = transitionSeconds;
        // #261 — audio-reactive: map the live modulation frame onto the FX
        // scalars. No-op when the source is null / inactive (frame passes the
        // gate inside Apply), so the base look is preserved without audio.
        if (_asciiFxAudioReactive && GetAudioModulationSource?.Invoke() is { IsActive: true } modSrc)
            FracturingFog.Imaging.AudioReactiveAsciiFx.Apply(fx, modSrc.Sample());
        return fx.AnyEnabled ? fx : null;
    }

    /// <summary>Raised by <see cref="ShowAsciiFxPanelCommand"/>; the code-behind
    /// shows the floating FX panel window.</summary>
    public event EventHandler? AsciiFxPanelRequested;

    /// <summary>Apply a region jump: relabel the watermark, mutate ViewState
    /// via the host service, mirror the resulting fractal type into the toolbar
    /// (without snapping its centre/zoom), then trigger a render. Shared by the
    /// FloatingMenu region combo and the Color Theme Editor's region pick so
    /// both paths actually move the view instead of only relabelling it.</summary>
    /// <param name="playing">A scene shot: its animation plays whatever the region says (#256).</param>
    private void JumpToRegion(string? name, bool playing = false)
    {
        RecordNavChange();
        Main.SetRegionName(name);
        // Mirror any watermark embedded in this region into MainViewModel so
        // the precedence resolver routes it through to the next frame. Null
        // when the region doesn't exist or doesn't carry one.
        Main.RegionEmbeddedWatermark = _themeService.GetRegionEmbeddedWatermark(name ?? string.Empty);
        if (string.IsNullOrEmpty(name)) return;
        if (_themeService.ApplyRegion(name, Main.ViewState))
        {
            // ApplyRegion sets ViewState.FractalType directly (it owns the
            // region's centre/zoom, so it bypasses the SelectedFractalType
            // setter which would SnapToFractalDefault and clobber them).
            // Mirror the type into the toolbar combo without snapping.
            Main.SetFractalTypeSilent(Main.ViewState.FractalType);
            // Regions with a saved QualityPreset overwrite ViewState.Quality
            // in ApplyRegion. Mirror that into the toolbar + FloatingMenu
            // Quality combos so the UI doesn't drift out of sync with the
            // value future saves (poster / region) will actually use.
            Main.SetQualitySilent(Main.ViewState.Quality);
            FloatingMenu.SetQualitySilent(Main.SelectedQuality?.Name);
            // Phase 10b — per-region LightingOverride. Same precedence as the
            // theme preset (Phase 24): honour LightingLocked, then apply.
            // The override "wins" the race against the theme preset because
            // it runs after the region jump — themes follow region jumps in
            // most user flows, and a region's lighting tuning is more
            // specific than a theme's. Bit-identical when LightingOverride
            // is null on the region (the common case).
            if (!Main.LightingLocked)
            {
                if (_themeService.TryGetRegionLightingOverride(name, out var lightOverride))
                {
                    Main.ViewState.FractalParameters.Lighting = lightOverride;
                    // Wave 4.3 — preset-apply bypasses the VM EnvironmentName
                    // setter, so kick the HDRI preload here too.
                    if (!string.IsNullOrWhiteSpace(lightOverride.EnvironmentName))
                        FracturingFog.Rendering.Lighting.HdriProbe.Preload?.Invoke(lightOverride.EnvironmentName);
                }
                else if (_themeService.GetRegionLightingIsAuthoritative(name))
                {
                    // VLAO audit #295 — region opted into authoritative lighting
                    // but carries no override: reset to stock defaults so the
                    // region renders the same on any install instead of
                    // inheriting whatever lighting is currently dialled in.
                    Main.ViewState.FractalParameters.Lighting =
                        FracturingFog.Rendering.Lighting.LightingFxData.CreateDefault();
                }
            }
            // Animation Roadmap Phase 3b — region's attached animation, if
            // any. Wipes the prior dynamic animator set even when this region
            // has no animation attached (silent transition off). Bus starts
            // its dispatcher timer on Refresh inside LoadRegionAnimation.
            var attachedAnimName = _themeService.GetRegionAnimationName(name);
            var attachedAnim = string.IsNullOrEmpty(attachedAnimName)
                ? null
                : _themeService.GetAnimation(attachedAnimName);
            bool isAcidFog = Main.ViewState.FractalType == FracturingFog.FractalType.AcidWarp;
            bool cycles = _themeService.GetRegionCycleEnabled(name) ?? isAcidFog;
            bool hold = !playing && (attachedAnim != null || cycles) && !_themeService.GetRegionAutoStartAnimation(name);
            if (!hold && (attachedAnim != null || _heldForRegion)) AnimationClock.Resume();   // #1245 — a new animation starts moving
            AnimationBusHost.LoadRegionAnimation(
                attachedAnim,
                Main.ViewState.FractalParameters,
                AnimationSessionMode.NewSession,
                allowLookAhead: true);   // #2198 — a recalled region may play from the frame cache
            // #962 — the recall just replaced any editor preview; untick it (no restore).
            AnimationEditor?.OnRegionApplied();
            // Region opted into "use curated theme(s) only": apply its first
            // valid curated theme as the active colour theme so the saved look
            // comes back on recall. Default off → recall leaves the active theme
            // alone (no regression for regions that rely on the live theme).
            // Route through the theme combo so the same chain a user pick fires
            // runs here: syncs Main.SelectedTheme, calls ApplyTheme, honours any
            // bundled lighting preset. No-op when the theme is already active.
            if (_themeService.TryGetRegionCuratedThemeToApply(name, out var curatedTheme))
                FloatingMenu.SelectedTheme = curatedTheme;
            // #250 — palette cycling on recall. A region may carry its own Cycle
            // toggle (region editor checkbox), which wins over the toolbar Cycle
            // button so an Acid Fog look that reads better *without* the flowing
            // LUT rotation stays off. When the region has no opinion (legacy /
            // non-Acid-Fog), fall back to the type default: cycle on for Acid Fog,
            // off otherwise (so it never leaks onto a fractal not meant to cycle).
            Main.PaletteCycleEnabled = cycles;
            if (hold) HoldForRegion();   // after the cycle: switching it on lets the clock run
            // Smoke #4 — auto-enable pattern Morph when this Acid Fog region's
            // attached animation actually drives AcidWarpFlow, so the user sees
            // the morph without having to hand-toggle it. Cleared for a non-Acid-
            // Fog region, or an Acid Fog region whose animation doesn't animate
            // Flow (a plain hard-cut pattern), matching the calc's morph gate.
            // #1431 — an enabled audio binding on AcidWarpFlow counts too, else
            // the recalled audio drive would move a Flow the calc ignores.
            var regionAudioBindings = _themeService.GetRegionAudioBindings(name);
            Main.ViewState.FractalParameters.AcidWarpMorph =
                isAcidFog
                && ((attachedAnim != null
                     && attachedAnim.Tracks.Any(t => t.Enabled
                        && string.Equals(t.ParamName, "AcidWarpFlow", StringComparison.Ordinal)))
                    || AudioModulationManager.AnyEnabledFor(regionAudioBindings, "AcidWarpFlow"));
            // #268 — hydrate the audio→param manager from this region's saved
            // bindings before re-resolving, so a recalled region restores its audio
            // drive. Null / empty clears any prior region's drive.
            AudioModulation?.LoadBindings(regionAudioBindings);
            // #263 — re-resolve audio→param animators against the region's params
            // instance + fractal type (drops params the new type can't animate).
            AudioModulation?.Rebind();
            // #1438 — a region saved with its Julia morph path: back in Discover.
            if (_themeService.GetRegionMorphPath(name) is { } morphPath)
            {
                RecalledMorphPath = (morphPath, Main.ViewState.FractalType);
                ControlCenter?.LoadMorphPath(morphPath, Main.ViewState.FractalType);
            }
            Main.RenderHost.Trigger();

            // Region jump mutated FractalParameters in place — tell any open
            // param editors (Fractal Params / Relief 3D / Lighting & FX) to re-read
            // so they don't show stale values (#493). Host owns those windows.
            RegionApplied?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>#2255 — open a saved system or a built-in example. A built-in jumps to the preset
    /// region it comes from (the same picture); a saved system writes its text and settings onto the
    /// live parameters, switches to its type (User System or User System Volume) and restores the view
    /// it was saved in. Open param editors re-read, as after a region jump. False when no system has
    /// that name.</summary>
    public bool OpenUserSystem(string? name)
    {
        var e = FracturingFog.Models.UserSystemStore.Instance.Get(name);
        if (e == null) return false;
        if (e.RegionName is { Length: > 0 } region)
        {
            JumpToRegion(region);
            FloatingMenu.SetRegionSilent(region);
            return true;
        }
        RecordNavChange();
        var vs = Main.ViewState;
        var type = e.FractalType;
        bool typeChanged = vs.FractalType != type;
        vs.FractalType = type;
        e.ApplyTo(vs.FractalParameters);
        if (e.CenterX is double cx && e.CenterY is double cy && e.Zoom is double z && double.IsFinite(cx + cy + z) && z > 0)
        {
            vs.CenterX = cx; vs.CenterY = cy; vs.Zoom = z;
        }
        else if (typeChanged) vs.SnapToFractalDefault(type);
        Main.SetFractalTypeSilent(type);
        Main.RenderHost.Trigger();
        RegionApplied?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>#1649 — switch the live view to an imported .kfr's formula: its type, parameters or User
    /// Equation, and a compatible toolbar entry. The caller sets the view and renders; open param editors
    /// re-read when it calls <see cref="FinishFormulaImport"/>.</summary>
    internal void ApplyKfrFormula(FracturingFog.ViewState.KfrFormula formula)
    {
        var vs = Main.ViewState;
        if (vs.FractalType == FractalType.AcidWarp) { Main.PaletteCycleEnabled = false; Main.AcidFogAmbientEnabled = false; }
        vs.FractalType = formula.Type;
        formula.ApplyTo(vs.FractalParameters);
        if (formula.Equation != null) Main.RenderHost.CompileUserEquation(formula.Equation);
        Main.SetFractalTypeSilent(formula.Type);
        AudioModulation?.Rebind();
    }

    internal void FinishFormulaImport()
    {
        Main.RenderHost.Trigger();
        RegionApplied?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised after a successful region jump has mutated the live
    /// FractalParameters, so the host can refresh any open param-editor windows
    /// (#493).</summary>
    public event EventHandler? RegionApplied;

    // Built-in animated Acid Fog theme (AcidWarpSpectrumMap.Name). Hardcoded
    // because UI.Avalonia can't reference Engine where the theme type lives;
    // LegacyNameAliases forwards the old "Acid Warp Spectrum" name if needed.
    private const string AcidFogSpectrumThemeName = "Acid Fog Spectrum";

    /// <summary>Snap the active colour theme to the animated Acid Fog Spectrum
    /// when the user picks Acid Fog from the toolbar, so palette cycling is
    /// visible immediately. No-op if the theme isn't in the (compat-filtered)
    /// combo or is already selected. Routes through the theme combo so the same
    /// apply+sync chain a manual pick fires runs here.</summary>
    private void ApplyAcidFogDefaultTheme()
    {
        if (!FloatingMenu.ThemeNames.Contains(AcidFogSpectrumThemeName)) return;
        if (string.Equals(FloatingMenu.SelectedTheme, AcidFogSpectrumThemeName, StringComparison.Ordinal))
            return;
        FloatingMenu.SelectedTheme = AcidFogSpectrumThemeName;
    }

    private void ShowColorThemeEditor()
    {
        if (ColorThemeEditor == null)
        {
            var vm = new ColorThemeEditorViewModel(_themeService,
                initialThemeName: Main.SelectedTheme,
                initialRegionName: Main.SelectedRegion,
                viewParams: Main.ViewState.FractalParameters);
            // Wire editor events that affect the main view.
            // Region pick must actually move the view (mutate ViewState +
            // render), not just relabel the watermark — share the same jump
            // the FloatingMenu region combo uses, then mirror the pick into
            // the menu combo so the toolbar reflects it.
            vm.RegionRequested        += (_, name) => { JumpToRegion(name); FloatingMenu.SetRegionSilent(name); };
            // The editor recolours the picture itself (its preview); here only the names follow.
            vm.EditorThemeSelected    += (_, name) => NameTheme(name);
            // Global 2D interior-alpha background edits (mode / colours / image)
            // mutate the shared FractalParameters in place — just repaint.
            vm.InteriorBackgroundChanged += (_, _) => Main.RenderHost.Trigger();
            // #524 — Randomize rolled the scene 3D lighting colours in the shared
            // FractalParameters in place; just repaint.
            vm.SceneLightingChanged += (_, _) => Main.RenderHost.Trigger();
            vm.ThemeSavedToLibrary    += (_, _)    => { RefreshThemeListsFromService(); RefreshAssetManagerIfVisible(); };
            vm.HelpRequested          += (_, _)    => ShowHelp();
            // Preview pipe-through: ColorThemeEditor produces a ColorThemeDef,
            // the host translates it into an IColorMap on its IColorThemeService
            // impl and pushes onto the render host. The actual translation
            // lives outside the VM (host-owned) — we just relay.
            vm.PreviewRequested       += (_, def)  => OnColorThemePreview(def);
            // Real-time Post-FX (UI-gap #18 follow-up): the editor's
            // Brightness/Contrast/Adaptive sliders raise LivePostFxChanged
            // immediately, bypassing the 150ms preview debounce. Push the
            // current values straight into MainViewModel so the rendered
            // image responds while the user is still dragging.
            vm.LivePostFxChanged += (_, _) =>
            {
                if (!Main.BrightnessLocked && vm.UseBrightness) Main.Brightness = vm.Brightness;
                if (!Main.ContrastLocked   && vm.UseContrast)   Main.Contrast   = vm.Contrast;
                if (!Main.AdaptiveLocked   && vm.UseAdaptive)   Main.Adaptive   = vm.Adaptive;
            };
            // From-image flow currently raised by the editor when "From
            // Image…" is clicked. The host implements IPaletteExtractionService
            // and pops the ImagePaletteView; the editor consumes the returned
            // stops itself. UI.Avalonia stays free of System.Drawing.
            vm.FromImageRequested      += (_, args) => FromImageRequested?.Invoke(this, args);
            vm.SaveFileRequested       += (_, args) => SaveFileRequested?.Invoke(this, args);
            vm.MessageRequested        += (_, args) => MessageRequested?.Invoke(this, args);
            vm.ImportPaletteRequested  += (_, args) => ImportPaletteRequested?.Invoke(this, args);
            vm.ExportPaletteRequested  += (_, args) => ExportPaletteRequested?.Invoke(this, args);
            vm.SampleColorRequested    += (_, args) => SampleColorRequested?.Invoke(this, args);
            vm.UnsavedChangesPromptRequested += (_, args) => UnsavedChangesPromptRequested?.Invoke(this, args);
            ColorThemeEditor = vm;
        }
        IsColorThemeEditorVisible = true;
    }

    /// <summary>Apply a live colour-theme preview to the render host — the same
    /// pipe the Color Theme Editor uses. Relays the def to the host (which
    /// builds the IColorMap) and pushes the theme's Post-FX defaults through the
    /// MainViewModel setters so ViewState + the repaint/recalc stay in sync.
    /// Factored out so the Big Buttons "Color" dice can reuse it without a save.</summary>
    private void OnColorThemePreview(ColorThemeDef def)
    {
        ColorThemePreviewRequested?.Invoke(this, def);
        // Post-FX defaults (Brightness / Contrast / Adaptive) aren't part of the
        // IColorMap — push them through the MainViewModel setters. Mirrors legacy
        // MainForm.ApplyThemePostFx: a null field resets to neutral 0; a locked
        // slider is left untouched so the user can pin a value across edits.
        if (!Main.BrightnessLocked) Main.Brightness = def.Brightness ?? 0;
        if (!Main.ContrastLocked)   Main.Contrast   = def.Contrast   ?? 0;
        if (!Main.AdaptiveLocked)
        {
            int adaptive = def.Adaptive ?? 0;
            bool changed = adaptive != Main.Adaptive;
            Main.Adaptive = adaptive;
            // ApplyColorMap just rewrote the framebuffer with a pure palette
            // pass, dropping the prior histogram-eq layer. The Adaptive setter
            // only schedules a re-apply on a value change, so force the
            // histogram-eq pass to re-run on every preview.
            if (!changed && adaptive > 0)
                Main.RenderHost.RepaintWithAdaptive();
        }
    }

    // ── Big Buttons (kid mode) ────────────────────────────────────────────
    //
    // A large, resizable dialog with three oversized buttons (Color / Place /
    // Show) for young explorers. Each button drives the same machinery the
    // grown-up UI uses, but with zero configuration: Color randomises the whole
    // theme (Kind included) without saving; Place jumps to a random slideshow
    // region; Show toggles the slideshow. The dialog is host-owned (opened from
    // AvaloniaShellBootstrap on BigButtonsRequested) and auto-closes the Control
    // Center on launch.

    private ColorThemeEditorViewModel? _kidColorVm;

    /// <summary>"Color" button — full-randomness recolour, Kind included, with
    /// no library save. Reuses the Color Theme Editor's Randomize (the same
    /// button the editor exposes) on a headless editor VM whose preview is piped
    /// straight to the render host via <see cref="OnColorThemePreview"/>.</summary>
    public void RandomizeKidColors()
    {
        if (_kidColorVm == null)
        {
            _kidColorVm = new ColorThemeEditorViewModel(_themeService,
                initialThemeName: Main.SelectedTheme,
                initialRegionName: Main.SelectedRegion,
                viewParams: Main.ViewState.FractalParameters);
            // Match the Color Theme Editor's Random with the Experimental
            // checkbox unchecked — artful (clamped, logical) ranges, not wild.
            _kidColorVm.RandomExperimental = false;
            _kidColorVm.PreviewRequested += (_, def) => OnColorThemePreview(def);
        }
        // Full randomness = randomise the Kind too, then run the editor's own
        // Randomize (which is Kind-aware: cycle / 3D-light extras follow Kind).
        _kidColorVm.Kind = (ColorThemeKindDef)System.Random.Shared.Next(
            0, System.Enum.GetValues<ColorThemeKindDef>().Length);
        _kidColorVm.RandomizeCommand.Execute().Subscribe();
    }

    /// <summary>"Place" button — jump to a random curated slideshow region, the
    /// same pool the slideshow cycles through. Mirrors the pick into the toolbar
    /// region combo so the label stays in sync.</summary>
    public void JumpToRandomRegion()
    {
        var regions = _themeService.EnumerateSlideshowRegionNames();
        if (regions == null || regions.Count == 0) return;
        var name = regions[System.Random.Shared.Next(regions.Count)];
        JumpToRegion(name);
        FloatingMenu.SetRegionSilent(name);
    }

    /// <summary>"Show / Stop" button — start or stop the slideshow, exactly the
    /// context-menu Slideshow toggle. Public wrapper so the Big Buttons dialog
    /// can drive it.</summary>
    public void ToggleKidSlideshow() => ToggleSlideshow();

    /// <summary>Open (or re-focus) the standalone Big Buttons kid dialog and
    /// auto-close the Control Center, per the View-section launcher.</summary>
    private void ShowBigButtons()
    {
        IsControlCenterVisible = false;
        BigButtonsRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Open the Watermark Editor dialog. Public so the Poster dialog
    /// (hosted in Hosting/AvaloniaDialogs) can route its "Edit Watermark…"
    /// button through the same code path as the FloatingMenu button.</summary>
    public void ShowWatermarkEditor() => ShowWatermarkEditorInternal();

    private void ShowWatermarkEditorInternal()
    {
        if (WatermarkEditor == null)
        {
            var vm = new WatermarkEditorViewModel(initialWatermarkName: Main.SelectedCustomWatermarkName);
            // The edited watermark itself, not a name to look up: what is not saved shows too.
            vm.DrawPreview = Main.RenderHost.RenderWatermarkPreview;
            long frames = 0;
            Main.RenderHost.FrameLanded += (_, _) => System.Threading.Interlocked.Increment(ref frames);   // one editor for the life of the shell
            vm.FrameStamp = () => System.Threading.Interlocked.Read(ref frames);
            vm.RenameSaved = (from, to) =>
            {
                var src = _assetSources.FirstOrDefault(s => s.Kind == FracturingFog.Abstractions.Assets.AssetKind.Watermark);
                if (src == null || !(LibraryViewModel.RenameProvider?.Invoke(src, from, to) ?? src.Rename(from, to))) return false;
                LibraryFavourites.Renamed(src.Kind, from, to);
                return true;
            };
            vm.CopyRequested += RequestCopyToClipboard;
            vm.PreviewRequested += (_, def) => Main.DraftWatermark = def;
            vm.PreviewCancelled += (_, _) => Main.DraftWatermark = null;
            vm.WatermarkSavedToLibrary += (_, name) =>
            {
                FloatingMenu.SetWatermarks(UserWatermarkStore.Instance.EnumerateNames());
                FloatingMenu.SetWatermarkSilent(name);
                Main.SelectedCustomWatermarkName = name;
                RefreshAssetManagerIfVisible();
            };
            vm.WatermarkDeletedFromLibrary += (_, name) =>
            {
                FloatingMenu.SetWatermarks(UserWatermarkStore.Instance.EnumerateNames());
                if (string.Equals(Main.SelectedCustomWatermarkName, name, StringComparison.OrdinalIgnoreCase))
                    Main.SelectedCustomWatermarkName = null;
                RefreshAssetManagerIfVisible();
            };
            vm.MessageRequested += (_, args) => MessageRequested?.Invoke(this, args);
            vm.ImportRequested += (_, _) => AssetJsonImportRequested?.Invoke(this,
                new AssetJsonImportEventArgs(
                    FracturingFog.Abstractions.Assets.AssetKind.Watermark, "Import Watermarks"));
            WatermarkEditor = vm;
        }
        else WatermarkEditor.RefreshWatermarkNames();   // the Library may have changed them
        IsWatermarkEditorVisible = true;
        // The VM raises its first PreviewRequested from its own constructor,
        // before the handler above exists, so seed the draft here — otherwise
        // the overlay shows nothing until the first keystroke.
        if (WatermarkEditor != null && WatermarkEditor.LivePreview)
            Main.DraftWatermark = WatermarkEditor.BuildDef();
    }

    /// <summary>Animation Roadmap Phase 3c — open the Animation Editor.
    /// Modeless, lives alongside the existing editors. The preview target is
    /// the live FractalParameters record so Live Preview / Preview push
    /// onto the same params the renderer reads.</summary>
    /// <summary>#1055 — open the Animation Editor with <paramref name="animationName"/>
    /// preloaded (Scene Editor shot "Edit…"). Null / empty just opens it, so an
    /// in-progress edit isn't discarded. Names are re-pulled first so an
    /// animation created since the editor was built is selectable.</summary>
    public void ShowAnimationEditor(string? animationName)
    {
        ShowAnimationEditor();
        if (string.IsNullOrEmpty(animationName) || AnimationEditor == null) return;
        AnimationEditor.RefreshAnimationNames();
        if (AnimationEditor.AnimationNames.Contains(animationName))
            AnimationEditor.SelectedAnimation = animationName;
    }

    public void ShowAnimationEditor()
    {
        if (AnimationEditor == null)
        {
            var vm = new AnimationEditorViewModel(
                _themeService,
                Main.ViewState.FractalParameters);
            vm.AnimationSavedToLibrary += (_, _) =>
            {
                // No FloatingMenu animation dropdown today — the Save Region
                // dialog picks up the new entry on its next open via
                // EnumerateAnimationNames(). Hook stays here for the future
                // SlideshowSettings animation filter UI.
                SceneEditor?.RefreshNameLists(); // #1057 — shot Animation combos
                RefreshAssetManagerIfVisible();
            };
            vm.AnimationDeletedFromLibrary += (_, _) =>
            {
                SceneEditor?.RefreshNameLists();
                RefreshAssetManagerIfVisible();
            };
            vm.CloseRequested += (_, _) => IsAnimationEditorVisible = false;
            vm.MessageRequested += (_, args) => MessageRequested?.Invoke(this, args);
            vm.ImportRequested += (_, _) => AssetJsonImportRequested?.Invoke(this,
                new AssetJsonImportEventArgs(
                    FracturingFog.Abstractions.Assets.AssetKind.Animation, "Import Animations"));
            AnimationEditor = vm;
        }
        IsAnimationEditorVisible = true;
    }

    /// <summary>Scene Engine Roadmap Phase S5 — open the Scene Editor. Built once
    /// (retargeted by name via <paramref name="initialSceneName"/> on later
    /// opens). Preview applies a single shot's region / theme / animation to the
    /// live view; sequenced multi-shot playback with camera motion + transitions
    /// is S6.</summary>
    public void ShowSceneEditor(string? initialSceneName = null)
    {
        if (SceneEditor == null)
        {
            var vm = new SceneEditorViewModel(_themeService);
            vm.SceneSavedToLibrary   += (_, _) => RefreshAssetManagerIfVisible();
            vm.SceneDeletedFromLibrary += (_, _) => RefreshAssetManagerIfVisible();
            vm.PreviewShotRequested  += (_, shot) => PreviewSceneShot(shot);
            vm.EditAssetRequested    += (_, e) => EditSceneShotAsset(e);
            vm.DebugOverlayChanged   += (_, on) => IsSceneDebugVisible = on; // #1051
            // #1049 — "Capture" camera key: read the live camera when the live view
            // shows the shot's kind of camera (Relief 3D oblique, or that 3D type).
            vm.CaptureLiveCamera = (type, relief) =>
            {
                var p = Main.ViewState.FractalParameters;
                bool liveRelief = FracturingFog.Render.CameraParamBinding.IsReliefCamera(p);
                if (relief)
                    return liveRelief ? FracturingFog.Render.CameraParamBinding.ReadRelief(p) : null;
                return !liveRelief
                       && Main.ViewState.FractalType == type
                       && FracturingFog.Render.CameraParamBinding.Supports(type)
                    ? FracturingFog.Render.CameraParamBinding.ReadPose(p, type) : null;   // #2077 — the whole pose
            };
            // #2193 — the Zoom path editor imports the session's Julia morph path.
            vm.MorphPathKeys = () => ControlCenter?.MorphPathKeys;
            // #1438 — or the path saved with the shot's region, which comes first.
            vm.RegionMorphPathKeys = name => _themeService.GetRegionMorphPath(name) is { } p
                ? FracturingFog.Abstractions.Explore.MorphPath.Keys(p) : null;
            // #2188 — "Capture view as key" on a 2D shot: the live centre (exact) and zoom.
            vm.CaptureLiveView2D = type =>
                Main.ViewState.FractalType == type
                && !FracturingFog.ViewState.FractalViewState.IsThreeD(type)
                && !FracturingFog.Render.CameraParamBinding.IsReliefCamera(Main.ViewState.FractalParameters)
                    ? FracturingFog.Abstractions.Animation.View2DTrack.KeyFromView(Main.ViewState, 0.0) : null;
            // #2077 — "Check path": the live view's distance estimate for the shot's
            // type (only while the live view shows that type) and the live zoom.
            vm.ProbeLiveView = type => Main.ViewState.FractalType == type
                ? (Main.RenderHost?.CurrentDistanceEstimator(type), Main.ViewState.Zoom)
                : (null, 1.0);
            vm.PlaySceneRequested    += (_, scene) => PlayScene(scene);
            // #2078 — timeline transport: play from the playhead (looping the whole
            // scene or the selected shot), hold a paused / scrubbed moment, Draft.
            vm.PlayFromRequested     += (_, r) => PlayScene(r.Scene, r.StartAt, r.LoopStart, r.LoopEnd, r.Draft);
            vm.SeekRequested         += (_, s) => ShowSceneMoment(s.Scene, s.Time);
            vm.PreviewDraftChanged   += (_, on) => Main.RenderHost.DraftPlayback = on && _sceneTimeline != null;
            vm.LibraryAssets = kind => _assetSources.Where(src => src.Kind == kind).SelectMany(src => src.Enumerate());
            vm.LiveViewInfo = () => (Main.ViewState.FractalParameters, Main.ViewState.FractalType, Main.ViewState.Zoom);
            vm.LoadAudioEnvelope = (path, ct) => SceneAudioEnvelopeLoader?.Invoke(path, ct)
                ?? System.Threading.Tasks.Task.FromResult<FracturingFog.Abstractions.Animation.SceneAudioEnvelope?>(null);
            vm.ExportSceneRequested  += (_, args) => ExportSceneRequested?.Invoke(this, args);
            vm.ExportPreviewRequested += (_, args) => SceneExportPreviewRequested?.Invoke(this, args);   // #1257
            vm.BrowseAudioFileRequested += async e =>
            {
                if (SceneAudioFileBrowseRequested is { } h) await h(e);
            };
            vm.StopPreviewRequested  += (_, _) => StopScenePreview();
            vm.ResetPreviewLightingRequested += (_, _) => ResetPreviewLighting();
            vm.CloseRequested        += (_, _) => IsSceneEditorVisible = false;
            vm.MessageRequested      += (_, args) => MessageRequested?.Invoke(this, args);
            vm.ImportRequested       += (_, _) => AssetJsonImportRequested?.Invoke(this,
                new AssetJsonImportEventArgs(
                    FracturingFog.Abstractions.Assets.AssetKind.Scene, "Import Scenes"));
            SceneEditor = vm;
        }
        else
        {
            // #1057 — the editor outlives its window; libraries may have changed
            // while it was closed, so re-pull the shot picker lists on reopen.
            SceneEditor.RefreshNameLists();
        }
        if (!string.IsNullOrEmpty(initialSceneName)) SceneEditor.SelectedScene = initialSceneName;
        IsSceneEditorVisible = true;
    }

    /// <summary>#1054 / #1055 — a Scene Editor shot asked to edit one of its
    /// assets. Animation goes through <see cref="ShowAnimationEditor(string?)"/>
    /// (refreshes names; a null name just opens the editor); region / theme reuse
    /// the Asset Manager's <see cref="EditAsset"/> routing.</summary>
    private void EditSceneShotAsset(SceneEditAssetEventArgs e)
    {
        if (e.Kind == FracturingFog.Abstractions.Assets.AssetKind.Animation)
        {
            ShowAnimationEditor(e.Name);
            return;
        }
        if (e.Kind == FracturingFog.Abstractions.Assets.AssetKind.LightingFx)
        {
            // #1060 — the host owns the Lighting & FX dialog.
            SceneLightingEditRequested?.Invoke(this, e);
            return;
        }
        if (!string.IsNullOrEmpty(e.Name)) EditAsset(e.Kind, e.Name!);
    }

    /// <summary>Apply one scene shot to the live view for the editor's per-shot
    /// Preview: jump to its region (if any), set its theme override (if any), and
    /// push its param-animation onto the shared bus (if any). A static framing
    /// preview — the keyframed camera plays only under S6 scene playback.</summary>
    private void PreviewSceneShot(FracturingFog.Abstractions.Animation.SceneShot shot)
    {
        if (shot == null) return;
        if (!string.IsNullOrEmpty(shot.RegionName))
        {
            JumpToRegion(shot.RegionName, playing: true);
            FloatingMenu.SetRegionSilent(shot.RegionName);
        }
        else if (Main.SelectedFractalType != shot.FractalType)
        {
            // Region-free shot: switch the live view to the shot's fractal type
            // so Preview shows the right set (see ApplySceneSample).
            Main.SelectedFractalType = shot.FractalType;
        }
        // #1052 — the shot's theme (shot → region curated → HSV), same as export.
        // A static framing preview shows the rotation's first theme.
        BeginSceneShotTheme(shot);
        // #307 — per-shot lighting override (see ApplySceneSample).
        ApplyShotLightingOverride(shot);
        UpdatePreviewDebug(shot);
        var anim = string.IsNullOrEmpty(shot.AnimationName)
            ? null
            : _themeService.GetAnimation(shot.AnimationName!);
        if (anim != null) AnimationClock.Resume();   // #1245
        // #962 — JumpToRegion above began a new session; the shot's animation continues it.
        AnimationBusHost.LoadRegionAnimation(anim, Main.ViewState.FractalParameters,
            AnimationSessionMode.Continue);
    }

    /// <summary>#307 — apply a shot's per-shot lighting override
    /// (<see cref="FracturingFog.Abstractions.Animation.SceneShot.LightingRegionName"/>)
    /// to the live params: borrow the named region's captured Lighting &amp; FX.
    /// Mirrors the JumpToRegion per-region override + the export path
    /// (<c>SceneVideoRenderer.ResolveShot</c>): honour LightingLocked, then apply
    /// the override; an authoritative source with no override resets to stock
    /// defaults. No-op when unset, locked, or the named region is missing.</summary>
    private void ApplyShotLightingOverride(FracturingFog.Abstractions.Animation.SceneShot shot)
    {
        if (shot == null || Main.LightingLocked) return;
        ApplyShotLightingRegion(shot);
        ApplyShotLightingPreset(shot);
    }

    /// <summary>#1059 — the shot's Lighting &amp; FX preset, after the legacy
    /// region borrow (same rule + order as the export, via SceneShotLighting).</summary>
    private void ApplyShotLightingPreset(FracturingFog.Abstractions.Animation.SceneShot shot)
    {
        if (!FracturingFog.Abstractions.Animation.SceneShotLighting.HasPreset(shot)) return;
        var user = shot.LightingPresetIsBuiltIn ? null : FracturingFog.Models.LightingFxPresetLibrary.Load();
        if (!FracturingFog.Abstractions.Animation.SceneShotLighting.TryApplyPreset(
                shot, Main.ViewState.FractalParameters.Lighting, user, out var fx)) return;
        Main.ViewState.FractalParameters.Lighting = fx;
        if (!string.IsNullOrWhiteSpace(fx.EnvironmentName))
            FracturingFog.Rendering.Lighting.HdriProbe.Preload?.Invoke(fx.EnvironmentName);
    }

    private void ApplyShotLightingRegion(FracturingFog.Abstractions.Animation.SceneShot shot)
    {
        if (string.IsNullOrEmpty(shot.LightingRegionName)) return;

        if (_themeService.TryGetRegionLightingOverride(shot.LightingRegionName!, out var lightOverride))
        {
            Main.ViewState.FractalParameters.Lighting = lightOverride;
            if (!string.IsNullOrWhiteSpace(lightOverride.EnvironmentName))
                FracturingFog.Rendering.Lighting.HdriProbe.Preload?.Invoke(lightOverride.EnvironmentName);
        }
        else if (_themeService.GetRegionLightingIsAuthoritative(shot.LightingRegionName!))
        {
            Main.ViewState.FractalParameters.Lighting =
                FracturingFog.Rendering.Lighting.LightingFxData.CreateDefault();
        }
    }

    /// <summary>Stop any scene-preview param animation + scene playback
    /// (companion to <see cref="PreviewSceneShot"/> / <see cref="PlayScene"/>).</summary>
    private void StopScenePreview()
    {
        StopScene();
        // #962 — explicit stop: restore the params the preview animation moved.
        AnimationBusHost.StopAndRestore(Main.ViewState.FractalParameters);
    }

    /// <summary>#307 — snap the live view's lighting back to stock defaults for
    /// the Scene Editor's "Reset Preview Lighting" button. A per-shot lighting
    /// borrow mutates the shared live params and never self-clears, so this lets
    /// the user wipe stale scene lighting before playing a scene whose shots name
    /// no lighting source (no source → inherits current global lighting). Runs
    /// even when LightingLocked — it is an explicit user action.</summary>
    private void ResetPreviewLighting()
    {
        Main.ViewState.FractalParameters.Lighting =
            FracturingFog.Rendering.Lighting.LightingFxData.CreateDefault();
    }

    // ── Scene playback (S6) ──────────────────────────────────────────────────
    // Realtime, cut-sequenced playback: a dispatcher clock walks the S6
    // SceneTimeline; on each shot boundary the shot is applied to the live view
    // and its camera + param motion is loaded onto the shared animation bus,
    // which advances it under the same render-completion gate + ceiling as every
    // other track. Cross-fade / light-sweep / param-morph *compositing* between
    // shots (blend two rendered frames) is the offline frame-locked path's job
    // (S7) — running two 3D raymarchers live would breach the resource cap — so
    // realtime playback cuts between shots. The timeline already supplies the
    // blend factor for S7 to consume.

    private DispatcherTimer? _sceneTimer;
    private FracturingFog.Abstractions.Animation.SceneTimeline? _sceneTimeline;
    private FracturingFog.Abstractions.Animation.SceneData? _scenePlaying;
    private double _sceneClock;
    private int _sceneCurrentEntry = -1;
    private double _sceneLoopStart;
    private double _sceneLoopEnd = double.PositiveInfinity;

    /// <summary>#2078 — analyses a scene's audio file for the Scene Editor's
    /// waveform lane (set by the host: UI.Avalonia does not reference Audio).</summary>
    public Func<string, System.Threading.CancellationToken, System.Threading.Tasks.Task<FracturingFog.Abstractions.Animation.SceneAudioEnvelope?>>? SceneAudioEnvelopeLoader { get; set; }
    private DateTime _sceneLastTick;

    /// <summary>Start realtime playback of <paramref name="scene"/> on the live
    /// view. Loops at the end. A no-op (with a friendly message) for a scene
    /// with no playable shots.</summary>
    public void PlayScene(FracturingFog.Abstractions.Animation.SceneData scene)
        => PlayScene(scene, 0, 0, double.PositiveInfinity, draft: false);

    /// <summary>#2078 — play <paramref name="scene"/> from <paramref name="startAt"/>
    /// (scene seconds), looping over [<paramref name="loopStart"/>,
    /// <paramref name="loopEnd"/>) (clamped to the scene); <paramref name="draft"/>
    /// shows each frame's fast first pass only.</summary>
    public void PlayScene(FracturingFog.Abstractions.Animation.SceneData scene, double startAt,
        double loopStart, double loopEnd, bool draft)
    {
        if (scene == null) return;
        var timeline = FracturingFog.Abstractions.Animation.SceneTimeline.Build(scene);
        if (timeline.IsEmpty)
        {
            MessageRequested?.Invoke(this, new ThemeMessageEventArgs(
                "Play Scene", "This scene has no shots with a positive duration to play.",
                MessageSeverity.Warning));
            return;
        }

        StopSceneCore(notifyEditor: false);

        // A scene with audio-reactive tracks (#265) needs the capture running so
        // the tracks have a live source when their shots load onto the bus. Set
        // demand after StopScene() (which clears the prior scene's demand) so the
        // reconcile below starts — not stops — capture (#277).
        SceneAudioActive = scene.AudioTracks is { Count: > 0 };
        if (SceneAudioActive) ReconcileAudioCapture?.Invoke();

        _scenePlaying = scene;
        _sceneTimeline = timeline;
        double total = timeline.TotalDuration;
        _sceneLoopStart = Math.Clamp(double.IsFinite(loopStart) ? loopStart : 0, 0, total);
        _sceneLoopEnd = Math.Clamp(double.IsFinite(loopEnd) ? loopEnd : total, _sceneLoopStart, total);
        if (_sceneLoopEnd - _sceneLoopStart < 1e-6) (_sceneLoopStart, _sceneLoopEnd) = (0, total);
        _sceneClock = Math.Clamp(double.IsFinite(startAt) ? startAt : 0, _sceneLoopStart, _sceneLoopEnd);
        if (_sceneClock >= _sceneLoopEnd) _sceneClock = _sceneLoopStart;
        _sceneCurrentEntry = -1;
        _sceneLastTick = AnimationClock.UtcNow;
        AnimationClock.Resume();   // #1245
        Main.RenderHost.DraftPlayback = draft;

        // Apply the opening shot immediately so playback starts on-frame; a start
        // mid-shot pre-rolls the shot's motion to the playhead (#2078).
        var first = timeline.Sample(_sceneClock);
        if (ApplySceneSample(first) && first.LocalTime > 1e-6) AnimationBusHost.AdvanceSceneShot(first.LocalTime);
        ApplySceneShotScript(first);   // #1700
        UpdateSceneDebug(first);
        SceneEditor?.OnPlaybackClock(_sceneClock);

        _sceneTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, OnSceneTick);
        _sceneTimer.Start();
    }

    /// <summary>Stop scene playback and clear its bus animators. Safe to call
    /// when nothing is playing.</summary>
    public void StopScene() => StopSceneCore(notifyEditor: true);

    private void StopSceneCore(bool notifyEditor)
    {
        bool wasPlaying = _sceneTimer != null;
        _sceneTimer?.Stop();
        _sceneTimer = null;
        _sceneTimeline = null;
        _sceneThemePlan = null;
        _sceneAppliedTheme = null;
        _scenePlaying = null;
        _sceneCurrentEntry = -1;
        // #277 — drop this scene's audio demand and stop capture if nothing else
        // (Pulse / Beat FX / param bindings / slideshow) still needs it.
        if (SceneAudioActive)
        {
            SceneAudioActive = false;
            ReconcileAudioCapture?.Invoke();
        }
        // #2078 — a Draft playback leaves a soft frame: refine it once stopped.
        if (Main.RenderHost.DraftPlayback)
        {
            Main.RenderHost.DraftPlayback = false;
            if (wasPlaying && notifyEditor) Main.RenderHost.Trigger();
        }
        if (notifyEditor) SceneEditor?.OnPlaybackStopped();
    }

    /// <summary>#2078 — show one moment of <paramref name="scene"/> on the live view
    /// and hold it (the editor's paused / scrubbed playhead): the shot under
    /// <paramref name="time"/> is applied as playback would, its motion advanced
    /// to the playhead, then its animators are dropped so the frame stays.</summary>
    public void ShowSceneMoment(FracturingFog.Abstractions.Animation.SceneData scene, double time)
    {
        if (scene == null) return;
        var timeline = FracturingFog.Abstractions.Animation.SceneTimeline.Build(scene);
        if (timeline.IsEmpty) return;
        StopScene();
        _scenePlaying = scene;
        _sceneTimeline = timeline;
        _sceneCurrentEntry = -1;
        _sceneClock = Math.Clamp(time, 0, timeline.TotalDuration);
        var sample = timeline.Sample(_sceneClock);
        ApplySceneSample(sample);
        ApplySceneShotScript(sample);
        UpdateSceneDebug(sample);
        AnimationBusHost.HoldSceneShotAt(sample.LocalTime);
        // Nothing plays on: the next Play starts afresh.
        _sceneTimeline = null;
        _scenePlaying = null;
        _sceneThemePlan = null;
        _sceneCurrentEntry = -1;
    }

    private void OnSceneTick(object? sender, EventArgs e)
    {
        var tl = _sceneTimeline;
        if (tl == null || tl.IsEmpty) { StopScene(); return; }

        var now = AnimationClock.UtcNow;
        double dt = (now - _sceneLastTick).TotalSeconds;
        _sceneLastTick = now;
        if (dt <= 0) return;
        if (dt > 0.25) dt = 0.25; // guard against a stalled dispatcher jump

        _sceneClock += dt;
        bool wrapped = false;
        double span = _sceneLoopEnd - _sceneLoopStart;
        if (span > 0 && _sceneClock >= _sceneLoopEnd)
        {
            // Loop (the whole scene, or the editor's Loop shot range, #2078). A wrap
            // reloads the shot so its camera and global tracks restart in step.
            _sceneClock = _sceneLoopStart + (_sceneClock - _sceneLoopEnd) % span;
            _sceneCurrentEntry = -1;
            wrapped = true;
        }

        var sample = tl.Sample(_sceneClock);
        if (ApplySceneSample(sample) && wrapped && sample.LocalTime > 1e-6)
            AnimationBusHost.AdvanceSceneShot(sample.LocalTime);
        SceneEditor?.OnPlaybackClock(_sceneClock);
        ApplySceneShotScript(sample);
        AdvanceSceneShotTheme(sample.LocalTime);
        UpdateSceneDebug(sample);
    }

    // #1700 — a Math Plane shot plays its region's script on shot-local time, as the
    // export does (SceneVideoRenderer.ShotParamsAt). Through the section VM so its Script
    // group follows; Refresh first so a just-jumped-to region's scene is loaded.
    private void ApplySceneShotScript(FracturingFog.Abstractions.Animation.SceneSample sample)
    {
        var scene = _scenePlaying;
        if (scene == null || sample.OriginalIndex < 0 || sample.OriginalIndex >= scene.Shots.Count) return;
        var p = Main.ViewState.FractalParameters;
        var type = Main.ViewState.FractalType;
        var shot = scene.Shots[sample.OriginalIndex];
        // #2217 — a Math Plane 3D shot plays its script the same way, through the 3D section.
        if (type == FractalType.MathPlane3D)
        {
            if (!FracturingFog.Abstractions.Animation.SceneShotScript.Plays(shot, type, p)) return;
            MathPlane3D.Refresh();
            MathPlane3D.ScriptTime = Math.Max(0, sample.LocalTime);
            return;
        }
        if (FracturingFog.Abstractions.Animation.SceneShotScript.TimeFor(
                shot, type, p.MathPlaneScene, sample.LocalTime) is not double s)
            return;
        MathPlane.Refresh();
        MathPlane.ScriptTime = s;
    }

    // ── #1051 — scene debug overlay ─────────────────────────────────────────
    // Text from the pure SceneDebugInfo formatter, refreshed on every scene tick
    // (Play) and once on Preview; shown in the tethered SceneDebugHudWindow
    // (MainWindow.SyncSceneDebugHud) while IsSceneDebugVisible.

    private bool _isSceneDebugVisible;
    /// <summary>Show the scene debug overlay (toggled from the Scene Editor).</summary>
    public bool IsSceneDebugVisible
    {
        get => _isSceneDebugVisible;
        set
        {
            this.RaiseAndSetIfChanged(ref _isSceneDebugVisible, value);
            // Closing the HUD (Esc / close) unticks the editor's toggle.
            if (!value && SceneEditor != null) SceneEditor.ShowDebugOverlay = false;
            if (value && _sceneTimeline == null) SceneDebugText = _scenePreviewDebug ?? "No scene playing — press Play or a shot's Preview.";
        }
    }

    private string _sceneDebugText = string.Empty;
    public string SceneDebugText
    {
        get => _sceneDebugText;
        private set => this.RaiseAndSetIfChanged(ref _sceneDebugText, value);
    }

    private string? _scenePreviewDebug;

    private void UpdateSceneDebug(FracturingFog.Abstractions.Animation.SceneSample sample)
    {
        if (!_isSceneDebugVisible || _scenePlaying == null) return;
        SceneDebugText = FormatSceneDebug(_scenePlaying, sample, _sceneClock,
            _sceneTimeline?.TotalDuration ?? 0, preview: false);
    }

    private void UpdatePreviewDebug(FracturingFog.Abstractions.Animation.SceneShot shot)
    {
        var one = new FracturingFog.Abstractions.Animation.SceneData { Name = shot.Name, Shots = { shot } };
        var tl = FracturingFog.Abstractions.Animation.SceneTimeline.Build(one);
        if (tl.IsEmpty) { _scenePreviewDebug = null; return; }
        _scenePreviewDebug = FormatSceneDebug(one, tl.Sample(0), 0, 0, preview: true);
        if (_isSceneDebugVisible) SceneDebugText = _scenePreviewDebug;
    }

    private string FormatSceneDebug(FracturingFog.Abstractions.Animation.SceneData scene,
        FracturingFog.Abstractions.Animation.SceneSample sample, double clock, double total, bool preview)
    {
        var p = Main.ViewState.FractalParameters;
        var type = Main.ViewState.FractalType;
        bool relief = FracturingFog.Render.CameraParamBinding.IsReliefCamera(p);
        FracturingFog.Render.CameraState? pose = FracturingFog.Render.CameraParamBinding.Supports(type, p)
            ? FracturingFog.Render.CameraParamBinding.ReadFor(p, type) : null;
        return FracturingFog.Abstractions.Animation.SceneDebugInfo.Format(scene, sample, clock, total,
            pose, relief, Main.SelectedTheme, Main.LastFrameMs > 0 ? Main.LastFrameMs : null, preview);
    }

    // ── #1052 — scene shot colour themes (live) ─────────────────────────────
    // Theme selection is the shared SceneThemePlan the exporter renders (via
    // IColorThemeService.ResolveSceneShotThemes), so Preview / Play match the
    // export. Applied palette-only through ApplyTheme — like the export, a
    // scene theme never pulls in the theme's bundled lighting preset (shot /
    // region lighting keeps precedence). Before #1052 the scene paths only set
    // the theme *name*, so the palette never changed live.

    private FracturingFog.Abstractions.Animation.SceneThemePlan? _sceneThemePlan;
    private string? _sceneAppliedTheme;

    private void BeginSceneShotTheme(FracturingFog.Abstractions.Animation.SceneShot shot, double localTime = 0)
    {
        _sceneThemePlan = _themeService.ResolveSceneShotThemes(shot);
        _sceneAppliedTheme = null; // a cut always (re)applies
        string? name = _sceneThemePlan?.At(localTime) ?? shot.ThemeName;
        if (!string.IsNullOrEmpty(name)) ApplySceneTheme(name!);
    }

    private void AdvanceSceneShotTheme(double localTime)
    {
        if (_sceneThemePlan is not { Rotates: true } plan) return;
        ApplySceneTheme(plan.At(localTime));
    }

    private void ApplySceneTheme(string name)
    {
        if (string.Equals(_sceneAppliedTheme, name, StringComparison.Ordinal)) return;
        _sceneAppliedTheme = name;
        Main.SetThemeName(name);
        FloatingMenu.SetThemeSilent(name);
        _themeService.ApplyTheme(name);
    }

    /// <summary>Apply a timeline sample: when the active shot changes, jump the
    /// live view to it and (re)load its camera + param animation onto the bus.
    /// Intra-shot motion is driven by the bus, not here.</summary>
    /// <returns>True when the shot was (re)loaded onto the bus.</returns>
    private bool ApplySceneSample(FracturingFog.Abstractions.Animation.SceneSample sample)
    {
        if (sample.CurrentEntry == _sceneCurrentEntry) return false; // same shot — bus drives it
        _sceneCurrentEntry = sample.CurrentEntry;

        var scene = _scenePlaying;
        if (scene == null || sample.OriginalIndex < 0 || sample.OriginalIndex >= scene.Shots.Count) return false;
        var shot = scene.Shots[sample.OriginalIndex];

        if (!string.IsNullOrEmpty(shot.RegionName))
        {
            JumpToRegion(shot.RegionName, playing: true);
            FloatingMenu.SetRegionSilent(shot.RegionName);
        }
        else
        {
            // Region-free shot (built-in scenes): the shot names a bare fractal
            // type. Switch the live view to it — otherwise playback stays on
            // whatever type the toolbar last showed and the shot's camera drives
            // the wrong set (e.g. the "Box" shot never appears until the user
            // hand-picks Mandelbox). The full setter snaps a fractal-appropriate
            // default framing; the shot's camera track then takes over on the bus.
            if (Main.SelectedFractalType != shot.FractalType)
                Main.SelectedFractalType = shot.FractalType;
        }
        // #1052 — the shot's theme schedule, same as export; a rotating shot then
        // steps on the scene tick (see OnSceneTick → AdvanceSceneShotTheme).
        BeginSceneShotTheme(shot, sample.LocalTime);

        // #307 — per-shot lighting override by name. Borrow another region's
        // lighting after the region + theme so it wins (scene track > shot
        // override > shot region > theme > default). Mirrors the export path
        // (SceneVideoRenderer.ResolveShot). Runs before the tone-map override so
        // that override layers on the borrowed lighting rather than being lost.
        ApplyShotLightingOverride(shot);

        // Per-shot tone-map override (S8) — pin it on the live params after the
        // region jump so it survives the shot; null inherits the region's.
        if (shot.ToneMap is { } tm)
        {
            var fx = Main.ViewState.FractalParameters.Lighting;
            fx.ToneMap = tm;
            Main.ViewState.FractalParameters.Lighting = fx;
        }

        var anim = string.IsNullOrEmpty(shot.AnimationName)
            ? null
            : _themeService.GetAnimation(shot.AnimationName!);

        // This shot's exact global start — seeds the S8 global-track sweep so it
        // continues mid-timeline across the cut instead of restarting.
        double shotStart = 0.0;
        var tl = _sceneTimeline;
        if (tl != null && sample.CurrentEntry >= 0 && sample.CurrentEntry < tl.Entries.Count)
            shotStart = tl.Entries[sample.CurrentEntry].StartTime;

        AnimationBusHost.LoadSceneShot(shot, anim, Main.ViewState.FractalParameters,
            scene.GlobalTracks, shotStart,
            scene.AudioTracks, GetAudioModulationSource?.Invoke(),
            Main.ViewState.FractalType, Main.ViewState.Zoom,
            Main.ViewState);   // #2188 — a 2D shot's camera track drives the view
        return true;
    }

    /// <summary>Open the Region Editor for the region that is selected now.</summary>
    public void ShowRegionEditor() => ShowRegionEditor(null);

    /// <summary>Open the Region Editor for an explicit region name. Null falls
    /// back to the toolbar / menu selection (the render-surface "Edit Region…"
    /// path). The Asset Manager (A2) passes the row's name directly.</summary>
    public void ShowRegionEditor(string? targetName)
    {
        string? name = targetName ?? FloatingMenu.SelectedRegion ?? Main.SelectedRegion;
        // FloatingMenu placeholder / header rows start with "—" and aren't
        // real regions — treat those as "nothing selected".
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith("—", StringComparison.Ordinal))
        {
            MessageRequested?.Invoke(this, new ThemeMessageEventArgs(
                "Edit Region", "Select a region to edit first.", MessageSeverity.Info));
            return;
        }

        if (RegionEditor is { } open) { _ = Retarget(open, name); return; }
        if (_themeService.GetRegionForEdit(name) is not { } model)
        {
            MessageRequested?.Invoke(this, new ThemeMessageEventArgs(
                "Region Editor", $"Region \"{name}\" could not be loaded.", MessageSeverity.Warning));
            return;
        }
        RegionEditor = NewRegionEditor(model);
        IsRegionEditorVisible = true;
    }

    // #2496 — the editor keeps what was not saved: it asks before it takes another region.
    private async System.Threading.Tasks.Task Retarget(RegionEditorViewModel editor, string name)
    {
        IsRegionEditorVisible = true;
        await editor.OpenAsync(name);
    }

    private RegionEditorViewModel NewRegionEditor(RegionEditModel model)
    {
        var vm = new RegionEditorViewModel(_themeService, model, () => Main.ViewState)
        {
            LivePicture = () => SnapshotHostFrame() is { W: > 0, H: > 0 } f && f.Buffer.Length >= f.W * f.H
                ? FractalParamsViewModel.ToBitmap(f.Buffer, f.W, f.H) : null,
            LiveTheme = () => string.IsNullOrEmpty(FloatingMenu.SelectedTheme) ? _themeService.GetActiveThemeName() : FloatingMenu.SelectedTheme,
        };
        vm.RegionSaved += (from, saved, copy) =>
        {
            if (!copy && saved != from) RegionFavourites.Renamed(from, saved);   // #2111 — a renamed region keeps its star
            // The lists, and the name of the shown region when it is the edited one.
            bool shown = (FloatingMenu.SelectedRegion ?? Main.SelectedRegion) == from;
            RefreshRegionListsFromService();
            if (shown || vm.GeometryWillRecapture)
            {
                FloatingMenu.SetRegionSilent(saved);
                Main.SetRegionName(saved);
            }
            RefreshAssetManagerIfVisible();
        };
        vm.GoToRequested += name => { JumpToRegion(name); FloatingMenu.SetRegionSilent(name); };
        vm.EditWatermarkRequested += ShowWatermarkEditor;
        vm.CopyRequested += RequestCopyToClipboard;
        vm.ExportRequested += RequestExportRegion;
        vm.DeleteRequested += RequestDeleteRegion;
        FloatingMenu.RegionsRefreshed += (_, _) => vm.LibraryChanged();   // one editor for the life of the shell
        vm.CloseRequested += (_, _) => IsRegionEditorVisible = false;
        vm.MessageRequested += (_, args) => MessageRequested?.Invoke(this, args);
        return vm;
    }

    /// <summary>Animation Roadmap Sub-goal A — open the read-only Asset Manager
    /// (phase A1). Built once; RefreshAssets on each Show so it reflects saves
    /// made since it was first opened.</summary>
    public void ShowAssetManager()
    {
        ShowAssetManagerCore();
        IsAssetManagerVisible = true;
    }

    private void ShowAssetManagerCore()
    {
        if (AssetManager == null)
        {
            var vm = new AssetManagerViewModel(_assetSources);
            vm.CloseRequested  += (_, _) => IsAssetManagerVisible = false;
            vm.OpenRequested   += (_, e) => EditAsset(e.Kind, e.Name);
            vm.ExportRequested += (_, e) => AssetBundleExportRequested?.Invoke(this, e);
            vm.ImportRequested += (_, _) => AssetBundleImportRequested?.Invoke(this, EventArgs.Empty);
            vm.JsonImportRequested += (_, e) => AssetJsonImportRequested?.Invoke(this, e);   // #780
            AssetManager = vm;
            var lib = new LibraryViewModel(vm, _assetSources);
            WireLibrary(lib);
            Library = lib;
        }
        else
        {
            AssetManager.RefreshAssets();
        }
    }

    /// <summary>Asset Manager A2 — route a row to the type's own editor. Four
    /// types have shell-owned modeless editors that accept a name and are
    /// retargeted here directly (Region / Colour theme / Animation / Watermark).
    /// The source editors (User equation / Sandbox / UserBulb) and Slideshow
    /// configs are opened by the host — UI.Avalonia can't reach those open
    /// paths — via <see cref="AssetHostEditorRequested"/>.</summary>
    private void EditAsset(FracturingFog.Abstractions.Assets.AssetKind kind, string name)
    {
        switch (kind)
        {
            case FracturingFog.Abstractions.Assets.AssetKind.Region:
                ShowRegionEditor(name);
                break;

            case FracturingFog.Abstractions.Assets.AssetKind.ColorTheme:
                ShowColorThemeEditor();
                if (ColorThemeEditor != null) ColorThemeEditor.SelectedTheme = name;
                break;

            case FracturingFog.Abstractions.Assets.AssetKind.Animation:
                ShowAnimationEditor();
                if (AnimationEditor != null) AnimationEditor.SelectedAnimation = name;
                break;

            case FracturingFog.Abstractions.Assets.AssetKind.Watermark:
                ShowWatermarkEditor();
                if (WatermarkEditor != null) WatermarkEditor.SelectedWatermark = name;
                break;

            case FracturingFog.Abstractions.Assets.AssetKind.Scene:
                ShowSceneEditor(name);
                break;

            case FracturingFog.Abstractions.Assets.AssetKind.UserSystem:
                // #2256 — the Physics Lab is the system editor.
                OpenUserSystemInLab(name);
                break;

            case FracturingFog.Abstractions.Assets.AssetKind.Workspace:
                // "Open" a workspace = recall the arrangement (there is no editor).
                // Through the Control Center so its droplist selection follows and
                // a later Save… can't default to a stale name (#506).
                EnsureControlCenter().RecallWorkspace(name);
                break;

            case FracturingFog.Abstractions.Assets.AssetKind.LightingFx:
                // "Open" a Lighting & FX preset = mark it active and open the
                // Lighting & FX dialog, which lands on it in the recall list
                // (the user then clicks Recall to apply). No editor of its own.
                try
                {
                    var lf = FracturingFog.Models.LightingFxPresetLibrary.Load();
                    lf.ActiveName = name;
                    FracturingFog.Models.LightingFxPresetLibrary.Save(lf);
                }
                catch { /* non-fatal — dialog just opens on the prior active */ }
                LightingFxRequested?.Invoke(this, EventArgs.Empty);
                break;

            case FracturingFog.Abstractions.Assets.AssetKind.SlideshowConfig:
                // Make the clicked preset active so the Slideshow Settings
                // dialog (host-owned, opened via the shared event) opens on it.
                try
                {
                    var file = FracturingFog.Models.SlideshowConfigLibrary.Load();
                    file.ActiveName = name;
                    FracturingFog.Models.SlideshowConfigLibrary.Save(file);
                }
                catch { /* non-fatal — dialog just opens on the prior active */ }
                SlideshowSettingsRequested?.Invoke(this, EventArgs.Empty);
                break;

            default:
                // Source editors (UserEquation / SandboxEquation / UserBulb) edit
                // live params in host-owned windows UI.Avalonia can't reach.
                AssetHostEditorRequested?.Invoke(this,
                    new AssetHostEditorEventArgs(kind, name));
                break;
        }
    }

    /// <summary>Live refresh (Asset Manager deferred item): when an editor saves
    /// or deletes while the manager is open, re-enumerate the middle list so the
    /// change shows without a manual Refresh. No-op when the manager is hidden —
    /// the next Show re-enumerates anyway.</summary>
    private void RefreshAssetManagerIfVisible()
    {
        if (IsAssetManagerVisible) AssetManager?.RefreshAssets();
    }

    /// <summary>Raised for asset types whose editors the host owns (source
    /// editors + slideshow). The host (AvaloniaShellBootstrap) subscribes and
    /// opens the matching editor window.</summary>
    public event EventHandler<AssetHostEditorEventArgs>? AssetHostEditorRequested;

    /// <summary>Raised with an assembled Asset Manager export bundle (A3). The
    /// host shows a save picker and writes the zip bytes.</summary>
    public event EventHandler<AssetExportEventArgs>? AssetBundleExportRequested;

    /// <summary>Raised when the Asset Manager wants to import a bundle (A3). The
    /// host shows an open picker + overwrite prompt, reads the bytes, and calls
    /// <see cref="ImportAssetBundle"/> back with the result.</summary>
    public event EventHandler? AssetBundleImportRequested;

    /// <summary>Host entry point for bundle import. Parses the zip against the
    /// shell's own asset-source roster (so it works whether or not the Asset
    /// Manager window is open — needed for the #531 drag-drop path), routes each
    /// <c>&lt;Kind&gt;/&lt;name&gt;.json</c> entry to its source, then refreshes the
    /// editor lists of the kinds that changed plus the Asset Manager if visible.</summary>
    public AssetImportSummary ImportAssetBundle(byte[] zipBytes, bool overwrite)
    {
        var summary = new AssetImportSummary();
        if (zipBytes == null || zipBytes.Length == 0) return summary;

        var touched = new System.Collections.Generic.HashSet<FracturingFog.Abstractions.Assets.AssetKind>();
        try
        {
            using var ms = new System.IO.MemoryStream(zipBytes, writable: false);
            using var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read);
            foreach (var entry in zip.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                if (!entry.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                if (!TryAssetKindFromPath(entry.FullName, out var kind)) { summary.Failed++; continue; }

                FracturingFog.Abstractions.Assets.IAssetSource? src = null;
                foreach (var s in _assetSources)
                    if (s.Kind == kind) { src = s; break; }
                if (src == null) { summary.Failed++; continue; }

                string json;
                using (var s = entry.Open())
                    json = FracturingFog.Abstractions.ImportedJson.ReadStream(s, summary.Repairs);

                summary.Tally(src.ImportJson(json, overwrite).Status);
                touched.Add(kind);
            }
        }
        catch (Exception)
        {
            summary.Unreadable = true;
        }

        foreach (var k in touched) RefreshEditorListFor(k);
        AssetManager?.RefreshAssets();   // #780 — also for a Library panel open without the Library
        return summary;
    }

    // First path segment ("Region/Foo.json" → "Region") is the AssetKind name the
    // export wrote. Case-insensitive; tolerates back-slash separators.
    private static bool TryAssetKindFromPath(
        string fullName, out FracturingFog.Abstractions.Assets.AssetKind kind)
    {
        kind = default;
        int slash = fullName.IndexOf('/');
        if (slash <= 0) slash = fullName.IndexOf('\\');
        if (slash <= 0) return false;
        return Enum.TryParse(fullName.Substring(0, slash), ignoreCase: true, out kind);
    }

    /// <summary>#531 — raised when asset bundle file(s) are dropped on the render
    /// window. The host shows one overwrite prompt, reads each <c>.zip</c>, calls
    /// <see cref="ImportAssetBundle"/>, and reports the combined summary. Payload
    /// is the dropped local file paths (already filtered to existing files by the
    /// view; the host filters to <c>.zip</c>).</summary>
    public event EventHandler<string[]>? AssetFilesDropped;

    /// <summary>View entry point: the render window dropped these file paths.</summary>
    public void RaiseAssetFilesDropped(string[] paths)
    {
        if (paths != null && paths.Length > 0)
            AssetFilesDropped?.Invoke(this, paths);
    }

    /// <summary>Raised when an editor wants to import assets of its own kind
    /// from a JSON file. The host shows an open picker + overwrite prompt,
    /// reads the text, and calls <see cref="ImportAssetsFromJson"/> back with
    /// the result.</summary>
    public event EventHandler<AssetJsonImportEventArgs>? AssetJsonImportRequested;

    /// <summary>Host entry point for a single-kind JSON import (the per-editor
    /// Import buttons). Routes every entry in the file through the kind's own
    /// <see cref="FracturingFog.Abstractions.Assets.IAssetSource"/> — the same
    /// importer the Asset Manager's bundle uses, so a file exported from either
    /// place lands identically — then refreshes the kind's editor list.
    ///
    /// Unlike <see cref="ImportAssetBundle"/> this needs no open Asset Manager:
    /// the shell holds the source roster directly.</summary>
    public AssetImportSummary ImportAssetsFromJson(
        FracturingFog.Abstractions.Assets.AssetKind kind, string json, bool overwrite,
        FracturingFog.Abstractions.ImportTextReport? decodeReport = null)
    {
        var summary = new AssetImportSummary();
        summary.Repairs.Merge(decodeReport);

        FracturingFog.Abstractions.Assets.IAssetSource? source = null;
        foreach (var s in _assetSources)
            if (s.Kind == kind) { source = s; break; }
        if (source == null)
        {
            summary.Unreadable = true;
            return summary;
        }

        // #780 — a regions file holds the regions and the sandbox equations they use. The equations are
        // not counted, and one you already have stays as it is (like Import regions…).
        if (kind == FracturingFog.Abstractions.Assets.AssetKind.Region
            && FracturingFog.Abstractions.Assets.AssetJsonFile.TrySplitRegionsFile(json, out var regions, out var equations, summary.Repairs))
        {
            foreach (var s in _assetSources)
                if (s.Kind == FracturingFog.Abstractions.Assets.AssetKind.SandboxEquation)
                    foreach (var q in equations) s.ImportJson(q, overwrite: false);
            json = "[" + string.Join(",", regions) + "]";
        }

        var entries = FracturingFog.Abstractions.Assets.AssetJsonFile.SplitEntries(json, summary.Repairs);
        if (entries.Count == 0)
        {
            // Empty vs malformed is indistinguishable after the split; both mean
            // "nothing usable in this file", which Describe() reports as such.
            summary.Unreadable = true;
            return summary;
        }

        foreach (var entry in entries)
            summary.Tally(source.ImportJson(entry, overwrite).Status);

        RefreshEditorListFor(kind);
        AssetManager?.RefreshAssets();   // #780 — also for a Library panel open without the Library
        return summary;
    }

    // Post-import list refresh for the editor that raised the import. Only the
    // shell-owned editors with an Import button are wired; the host-owned source
    // editors (UserEquation / Sandbox / UserBulb) import against their store
    // singletons directly and refresh themselves.
    private void RefreshEditorListFor(FracturingFog.Abstractions.Assets.AssetKind kind)
    {
        switch (kind)
        {
            case FracturingFog.Abstractions.Assets.AssetKind.Region:
                RefreshRegionListsFromService();
                break;
            case FracturingFog.Abstractions.Assets.AssetKind.ColorTheme:
                RefreshThemeListsFromService();
                break;
            case FracturingFog.Abstractions.Assets.AssetKind.Scene:
                SceneEditor?.RefreshSceneNames();
                break;
            case FracturingFog.Abstractions.Assets.AssetKind.Animation:
                AnimationEditor?.RefreshAnimationNames();
                SceneEditor?.RefreshNameLists(); // #1057
                break;
            case FracturingFog.Abstractions.Assets.AssetKind.Watermark:
                WatermarkEditor?.RefreshWatermarkNames();
                // Imported watermarks are selectable from the main menu too.
                FloatingMenu.SetWatermarks(UserWatermarkStore.Instance.EnumerateNames());
                break;
            case FracturingFog.Abstractions.Assets.AssetKind.Workspace:
                ControlCenter?.RefreshWorkspaces();
                break;
        }
    }

    /// <summary>#2505 — the connections live in the Control Center's Remote section.</summary>
    private void ShowRemote()
    {
        EnsureControlCenter().SelectedSection = ControlCenterSection.Remote;
        IsControlCenterVisible = true;
    }

    /// <summary>Raised once, when the Remote section's view model is made, so the host can wire its file pickers.</summary>
    public event EventHandler<FFClientViewModel>? FFClientCreated;

    /// <summary>The Remote section's view model; made when the section is first shown.</summary>
    public FFClientViewModel EnsureFFClient()
    {
        if (FFClient == null)
        {
            FFClient = new FFClientViewModel(_themeService);
            FFClientCreated?.Invoke(this, FFClient);
            // "Send custom watermark" sends the one in use.
            FFClient.WatermarkSource = () => Main.ActiveCustomWatermark;
            Main.WhenAnyValue(x => x.SelectedCustomWatermarkName).Subscribe(_ => FFClient.WatermarkChanged());

            // #269 follow-up — surface server-dispatched renders on the shared
            // status-bar busy chip (the client view has its own status too).
            IDisposable? clientBusy = null;
            FFClient.WhenAnyValue(x => x.IsRendering).Subscribe(rendering =>
            {
                if (rendering) clientBusy ??= BeginRenderBusy("Server render…");
                else { clientBusy?.Dispose(); clientBusy = null; }
            });
            FFClient.WhenAnyValue(x => x.RenderStatus).Subscribe(s =>
            {
                if (clientBusy != null && !string.IsNullOrWhiteSpace(s))
                    UpdateRenderBusy("Server render — " + s);
            });
        }
        return FFClient;
    }

    private void ShowServerAdmin()
    {
        if (ServerAdmin == null)
        {
            ServerAdmin = new ServerAdminViewModel();
            // Close => hide via the shell visibility flag (same pattern as the
            // sibling cluster windows). The view no longer self-closes now that
            // it is a UserControl hosted by MainWindow.SyncServerAdmin.
            ServerAdmin.CloseRequested += (_, _) => IsServerAdminVisible = false;
            // SAVM exposes a "Cluster Dashboard…" button; bounce that through
            // the shell so MainWindow's SyncClusterDashboard handles the
            // window lifecycle on the same visibility-flag pattern as the
            // other floating windows.
            ServerAdmin.OpenClusterDashboardRequested += (_, _) => ShowClusterDashboard();
            // D-5e — sibling launcher for the live cluster-knob editor.
            ServerAdmin.OpenMasterConfigRequested     += (_, _) => ShowMasterConfig();
        }
        IsServerAdminVisible = true;
    }

    private void ShowMasterConfig()
    {
        if (MasterConfig == null)
        {
            MasterConfig = new MasterConfigViewModel();
            MasterConfig.CloseRequested += (_, _) => IsMasterConfigVisible = false;
        }
        IsMasterConfigVisible = true;
    }

    private void ShowClusterDashboard()
    {
        if (ClusterDashboard == null)
        {
            ClusterDashboard = new ClusterDashboardViewModel();
            ClusterDashboard.CloseRequested      += (_, _)       => IsClusterDashboardVisible = false;
            // D-5c — dashboard surfaces two drill-in points: "All Jobs"
            // opens the full paginated list, and per-row "Detail" opens
            // the tile-map view scoped to one jobId. Both route through
            // the shell so MainWindow's SyncJobList / SyncJobDetail
            // handles the window lifecycle on the same flag pattern.
            ClusterDashboard.OpenJobListRequested  += (_, _)        => ShowJobList();
            ClusterDashboard.OpenJobDetailRequested += (_, jobId)   => ShowJobDetail(jobId);
            // D-5d — per-worker drill-in from the workers grid Open button.
            ClusterDashboard.OpenWorkerDetailRequested += (_, workerId) => ShowWorkerDetail(workerId);
        }
        IsClusterDashboardVisible = true;
    }

    private void ShowWorkerDetail(string workerId)
    {
        if (string.IsNullOrEmpty(workerId)) return;
        if (WorkerDetail == null)
        {
            WorkerDetail = new WorkerDetailViewModel(workerId);
            WorkerDetail.CloseRequested += (_, _) => IsWorkerDetailVisible = false;
        }
        else
        {
            // Single-instance window like JobDetailView: swap target id; the
            // setter clears live state + immediate-polls so the operator sees
            // fresh data without waiting for the 5 s timer.
            WorkerDetail.WorkerId = workerId;
        }
        IsWorkerDetailVisible = true;
    }

    private void ShowJobList()
    {
        if (JobList == null)
        {
            JobList = new JobListViewModel();
            JobList.CloseRequested          += (_, _)     => IsJobListVisible = false;
            // Same drill-in path from the list view as from the dashboard.
            JobList.OpenJobDetailRequested  += (_, jobId) => ShowJobDetail(jobId);
        }
        IsJobListVisible = true;
    }

    private void ShowJobDetail(string jobId)
    {
        if (string.IsNullOrEmpty(jobId)) return;
        if (JobDetail == null)
        {
            JobDetail = new JobDetailViewModel(jobId);
            JobDetail.CloseRequested += (_, _) => IsJobDetailVisible = false;
        }
        else
        {
            // Single-instance window: swap target jobId. The setter clears
            // tile/worker collections + kicks an immediate poll so the
            // operator sees fresh data without waiting for the 2 s timer.
            JobDetail.JobId = jobId;
        }
        IsJobDetailVisible = true;
    }

    private void ShowHelp()
    {
        // Toggle so the same command (right-click "Help…", the toolbar's
        // Help) flips the Help Centre on/off rather than only opening it.
        // F1 is contextual since #2093 (ContextHelpService).
        if (IsHelpVisible) { IsHelpVisible = false; return; }
        EnsureHelp();
        IsHelpVisible = true;
    }

    /// <summary>
    /// #2092: opens the Help Centre at a page and section — a form's <c>?</c>
    /// button and the editors' help links (via <c>HelpViewerLauncher</c>). A
    /// second request reuses the window and adds a history step.
    /// </summary>
    public void ShowHelpAt(string docId, string? anchor)
    {
        EnsureHelp().Navigate(docId, anchor);
        IsHelpVisible = true;
    }

    /// <summary>#2093: opens the Help Centre (a workspace restoring it).</summary>
    public void ShowHelpPanel()
    {
        EnsureHelp();
        IsHelpVisible = true;
    }

    private HelpCentreViewModel EnsureHelp()
    {
        if (Help != null) return Help;
        var vm = new HelpCentreViewModel(_helpProvider);
        vm.CloseRequested += () => IsHelpVisible = false;
        vm.AppActionRequested += key => RunHelpAction(key);
        Help = vm;
        return vm;
    }

    /// <summary>
    /// #2092: runs a Help Centre "In the app" action (keys from
    /// <see cref="HelpAppActions"/>): <c>type/X</c> switches fractal, the rest
    /// open their form. Returns false for a key this shell doesn't know.
    /// </summary>
    public bool RunHelpAction(string key)
    {
        if (key.StartsWith(HelpAppActions.TypePrefix, StringComparison.Ordinal))
        {
            if (!Enum.TryParse<FractalType>(key[HelpAppActions.TypePrefix.Length..], ignoreCase: true, out var type)) return false;
            Main.SelectedFractalType = type;
            return true;
        }
        ReactiveCommand<Unit, Unit>? cmd = key.ToLowerInvariant() switch
        {
            HelpAppActions.Params => ShowFractalParamsCommand,
            "relief-3d" => ShowRelief3DCommand,
            "lighting-fx" => ShowLightingFxCommand,
            "theme-editor" => ShowColorThemeEditorCommand,
            "colorgen-editor" => ShowColorGenEditorCommand,
            "scene-editor" => ShowSceneEditorCommand,
            "regions" => ShowRegionEditorCommand,
            "assets" => ShowAssetManagerCommand,
            "control-center" => ShowControlCenterCommand,
            "ascii-fx" => ShowAsciiFxPanelCommand,
            "physics-lab" => ShowPhysicsLabCommand,   // #2256
            _ => null,
        };
        if (cmd == null) return false;
        cmd.Execute().Subscribe();
        return true;
    }

    /// <summary>Re-pull theme names from the service into the menu combo.
    /// Called after the editor saves, or by the host after import/delete.</summary>
    public void RefreshThemeListsFromService()
    {
        FloatingMenu.RefreshThemes();
        SceneEditor?.RefreshNameLists(); // #1057
    }

    // ── Host-handled events (forwarded up from child VMs) ────────────────

    /// <summary>Color theme editor produced a new ColorThemeDef preview.
    /// Host translates into IColorMap and pushes onto the render host.</summary>
    public event EventHandler<ColorThemeDef>? ColorThemePreviewRequested;

    /// <summary>ColorGen menu/toolbar entry was invoked. Host opens the
    /// dedicated ColorGenEditorView (single-instance modeless window).</summary>
    public event EventHandler? OpenColorGenEditorRequested;

    /// <summary>Editor wants to open the ImagePalette dialog. Host owns the
    /// extraction pipeline + the System.Drawing bridge; it pops the view,
    /// runs extraction, then fills <see cref="ThemeFromImageEventArgs.Stops"/>
    /// before returning.</summary>
    public event EventHandler<ThemeFromImageEventArgs>? FromImageRequested;

    /// <summary>Editor wants to save a file (JSON theme export or C# class).
    /// Host pops a SaveFileDialog and writes the content.</summary>
    public event EventHandler<ThemeSaveFileEventArgs>? SaveFileRequested;

    /// <summary>Scene Engine Roadmap S8 polish — the Scene Editor asks the host
    /// to render + encode a scene offline (the host picks the output path and
    /// drives the Engine's SceneVideoRenderer).</summary>
    public event EventHandler<SceneExportEventArgs>? ExportSceneRequested;

    /// <summary>#1257 — the Scene Editor asks the host to render the export's first
    /// frame at the export size and show it.</summary>
    public event EventHandler<SceneExportEventArgs>? SceneExportPreviewRequested;

    /// <summary>Scene Editor wants to pick the export audio file (Phase 7 / #266).
    /// The host fills <see cref="OpenFileEventArgs.Path"/> via its file picker.</summary>
    public event Func<OpenFileEventArgs, Task>? SceneAudioFileBrowseRequested;

    /// <summary>Editor or other child VM wants to show a MessageBox.</summary>
    public event EventHandler<ThemeMessageEventArgs>? MessageRequested;

    /// <summary>Editor wants to import a palette file. Host pops an
    /// OpenFilePicker, parses the file, shows the Add/Replace prompt, and
    /// fills the args' Colors + Result before completing.</summary>
    public event EventHandler<ThemeImportPaletteEventArgs>? ImportPaletteRequested;

    /// <summary>Editor wants to export the current stops as a palette file.
    /// Host pops a SaveFilePicker and writes the format keyed off the
    /// chosen extension.</summary>
    public event EventHandler<ThemeExportPaletteEventArgs>? ExportPaletteRequested;

    /// <summary>Editor wants the user to pick a screen pixel (eyedropper).
    /// Host installs the global mouse hook and fills PickedR/G/B before
    /// completing. PickedR null indicates the user cancelled.</summary>
    public event EventHandler<ThemeSampleColorEventArgs>? SampleColorRequested;

    /// <summary>Color Theme Editor raises this when dirty and the user picks
    /// a different theme or tries to close the window. Host shows the modal
    /// Save/Discard/Cancel prompt and signals the args' completion.</summary>
    public event EventHandler<UnsavedChangesPromptEventArgs>? UnsavedChangesPromptRequested;


    /// <summary>FloatingMenu's "Close Program" was clicked. Host shuts the
    /// application down via the appropriate Avalonia lifetime API.</summary>
    public event EventHandler? CloseProgramRequested;

    /// <summary>Copy text to the system clipboard. Host owns the
    /// TopLevel.Clipboard call; payload is the string to copy.</summary>
    public event EventHandler<string>? CopyToClipboardRequested;

    /// <summary>Raise <see cref="CopyToClipboardRequested"/> for callers outside
    /// this VM (e.g. the Control Center command builder, #361).</summary>
    public void RequestCopyToClipboard(string text)
        => CopyToClipboardRequested?.Invoke(this, text);

    /// <summary>Save the current view as a new user region. Host prompts
    /// the user for a name (via the message dialog), then asks
    /// <see cref="IColorThemeService"/> to persist. Args carry the
    /// confirmation TCS pattern.</summary>
    public event EventHandler<SaveRegionEventArgs>? SaveRegionRequested;

    /// <summary>#1438 — the morph path of the region opened last (a region without one leaves it),
    /// for a Control Center made later.</summary>
    internal (System.Collections.Generic.IReadOnlyList<FracturingFog.Abstractions.Explore.MorphPathStep> Path, FractalType Type)? RecalledMorphPath { get; set; }

    /// <summary>Delete an existing user region. Args carry the confirmation
    /// prompt + the region name to delete.</summary>
    public event EventHandler<(ThemeMessageEventArgs Confirm, string Name)>? DeleteRegionRequested;

    /// <summary>#2111 — ask to delete the named user region (confirmed by the host first).</summary>
    public void RequestDeleteRegion(string? name)
    {
        if (string.IsNullOrEmpty(name)) return;
        var args = new ThemeMessageEventArgs(
            "Delete Region",
            $"Delete user region \"{name}\"? This cannot be undone.",
            MessageSeverity.Question)
        { ExpectsConfirmation = true };
        DeleteRegionRequested?.Invoke(this, (args, name));
    }

    /// <summary>#2111 — export one region; the host picks the file and writes it.</summary>
    public event EventHandler<string>? ExportRegionRequested;

    /// <summary>Raises <see cref="ExportRegionRequested"/>.</summary>
    public void RequestExportRegion(string? name)
    {
        if (!string.IsNullOrEmpty(name)) ExportRegionRequested?.Invoke(this, name);
    }

    /// <summary>Save the most-recent rendered frame to a PNG. Host pops a
    /// SaveFilePicker and writes the BGRA buffer.</summary>
    public event EventHandler? ScreenshotRequested;

    /// <summary>Save the most-recent rendered frame as ASCII / text art (#226).
    /// Host pops a format chooser + SaveFilePicker and calls
    /// <c>FractalRenderHost.SaveLastFrameAsAsciiArt</c>, which consumes the real
    /// IColorMap-coloured frame buffer.</summary>
    public event EventHandler? AsciiArtRequested;

    /// <summary>S1 (#398) — export the current view as a multi-layer AOV OpenEXR
    /// (beauty + normal / depth / AO / diffuse / specular / shadow / stepcount).
    /// Host picks a .exr path and runs <c>AovExrRenderer.RenderToFile</c> at the
    /// current render dimensions. Richest on the Relief 3D raymarch (float geometry
    /// + lighting planes); a flat 2D view yields beauty-equal planes.</summary>
    public event EventHandler? AovExrRequested;

    /// <summary>S2 (#396) — EXR read-back / regrade. Host picks a scene-linear input
    /// <c>.exr</c> + an output image path, then runs <c>ExrRegrade.RenderToFile</c>
    /// with the current View transform + Exposure — tonemap a rendered EXR without
    /// re-rendering.</summary>
    public event EventHandler? RegradeExrRequested;

    /// <summary>Record the current frame's ASCII FX animation to a shareable file
    /// (#230). Host pops a SaveFilePicker (.cast / .svg / .ans) and calls
    /// <c>IFractalRenderHost.RecordAsciiAnimation</c> with the active FX settings.</summary>
    public event EventHandler? RecordAsciiRequested;

    /// <summary>Render a wallpaper-sized image at the virtual-screen union of
    /// every connected monitor, regardless of the current window state. Host
    /// reads the screen bounds off the active Window, then runs
    /// <c>PosterRenderer</c> offscreen at the computed dimensions. Use this on
    /// Linux/GNOME where Span mode cannot overlay the shell's top bar + dock.</summary>
    public event EventHandler? WallpaperScreenshotRequested;

    /// <summary>#511 (A) — open/refresh the poster PREVIEW: the host renders the
    /// current view through the exact export path (CreatePosterRequest →
    /// PosterRenderer) at the CURRENT ON-SCREEN aspect (the one Save Image / Poster
    /// use — NOT the ultrawide wallpaper union) and higher resolution, capped for
    /// speed, and shows it in a dedicated top-level window so the user can predict a
    /// Poster / Save Image export. Because #508 routes the same relief field, the
    /// preview matches the export.</summary>
    public event EventHandler? PosterPreviewRequested;

    /// <summary>#511 (A) — raise <see cref="PosterPreviewRequested"/> (from a
    /// hotkey / menu). Host handles the render + preview window.</summary>
    public void RequestPosterPreview() => PosterPreviewRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Export user-defined regions to a JSON bundle. Host pops a
    /// SaveFilePicker then calls IColorThemeService.ExportUserRegionsToFile.</summary>
    public event EventHandler? ExportRegionsRequested;

    /// <summary>Import regions from a JSON bundle. Host pops an OpenFilePicker
    /// then calls IColorThemeService.ImportRegionsFromFile and refreshes the
    /// region combo via <see cref="RefreshRegionListsFromService"/>.</summary>
    public event EventHandler? ImportRegionsRequested;

    /// <summary>Open the slideshow-settings dialog. Host seeds it from the
    /// persisted SlideshowSettings and writes back on OK.</summary>
    public event EventHandler? SlideshowSettingsRequested;

    /// <summary>Open the general application-settings dialog. Host seeds it
    /// from the persisted AnimationSettings and writes back on OK.</summary>
    public event EventHandler? AppSettingsRequested;

    /// <summary>Raised to open the Audio-Reactive settings dialog standalone
    /// (regression fix — previously reachable only from Slideshow Settings).</summary>
    public event EventHandler? AudioSettingsRequested;

    /// <summary>Export user-defined colour themes to a JSON file. Host pops a
    /// SaveFilePicker then calls IColorThemeService.ExportUserThemesToFile.</summary>
    public event EventHandler? ExportThemesRequested;

    /// <summary>Import colour themes from a JSON file. Host pops an
    /// OpenFilePicker then calls IColorThemeService.ImportThemesFromFile and
    /// refreshes the theme combo via <see cref="RefreshThemeListsFromService"/>.</summary>
    public event EventHandler? ImportThemesRequested;

    /// <summary>Delete an existing user theme. Args carry the confirmation
    /// prompt + the theme name to delete.</summary>
    public event EventHandler<(ThemeMessageEventArgs Confirm, string Name)>? DeleteThemeRequested;

    /// <summary>Toggle borderless multi-monitor fullscreen. The bool payload
    /// is true to enter span mode, false to restore the prior window geometry.
    /// Host owns the Avalonia Window manipulation.</summary>
    public event EventHandler<bool>? SpanToggleRequested;

    /// <summary>Whether span (borderless multi-monitor) mode is currently on.
    /// Read by the workspace-capture path (#433).</summary>
    public bool IsSpanning => _isSpanning;

    // Single owner of the span toggle — both the FloatingMenu Span button and
    // ToggleSpanCommand route here so the state + button label + host signal
    // stay in one place.
    private void ToggleSpan() => SetSpanState(!_isSpanning);

    /// <summary>Set span mode to an explicit state (idempotent). The workspace
    /// restore path (#433) uses this to reach a saved span state without caring
    /// about the current one.</summary>
    public void SetSpanState(bool span)
    {
        if (_isSpanning == span) return;
        _isSpanning = span;
        FloatingMenu.SpanButtonText = span ? "Back" : "Span";
        SpanToggleRequested?.Invoke(this, span);
    }

    /// <summary>FloatingMenu's Dimensions combo picked a new render size.
    /// Host resizes the MainWindow to (Width, Height). No-op when the
    /// requested size exceeds the working area — host clamps as needed.</summary>
#pragma warning disable CS0067 // raised by host subscribing via reflection / future wiring
    public event EventHandler<(int Width, int Height)>? ResizeRequested;
#pragma warning restore CS0067

    /// <summary>Render a high-resolution poster. Host pops the poster-size
    /// dialog + a SaveFilePicker, then runs the shared PosterRenderer.</summary>
    public event EventHandler? PosterRequested;

    /// <summary>User clicked the Video button (and nothing is running). Host
    /// pops the Avalonia VideoDialog; on OK it calls back into
    /// <see cref="StartVideoFromRequest"/> with the collected request.</summary>
    public event EventHandler? VideoRequested;

    /// <summary>User clicked the fractal-type Params button. Host pops the
    /// Avalonia <c>FractalParamsView</c> seeded from the shared ViewState's
    /// <c>FractalParameters</c> + active <c>FractalType</c>, and re-renders on
    /// each live change. Mirrors the legacy WinForms FractalParamsDialog.</summary>
    public event EventHandler? FractalParamsRequested;

    /// <summary>User asked for the standalone Volumetric Lighting &amp; FX panel.
    /// Host pops <c>LightingFxDialog</c> bound to a <c>FractalParamsViewModel</c>
    /// over the shared ViewState — the Lighting/FX block is type-independent, so
    /// this stays open across fractal-type changes (unlike Fractal Params).</summary>
    public event EventHandler? LightingFxRequested;

    /// <summary>#1060 — a Scene Editor shot's Lighting "Edit…": open (or retarget)
    /// the Volumetric Lighting &amp; FX dialog with the shot's preset loaded onto
    /// the live view — a user preset recalled and selected in "My FX preset", a
    /// built-in one picked in the curated list. Null name = just open it.</summary>
    public event EventHandler<SceneEditAssetEventArgs>? SceneLightingEditRequested;

    /// <summary>User asked for the standalone Relief 3D panel (#147). Host pops
    /// <c>Relief3DDialog</c> bound to a <c>FractalParamsViewModel</c> over the
    /// shared ViewState. Independent of Fractal Params — launchable from the
    /// Control Center and stays open when Params closes.</summary>
    public event EventHandler? Relief3DRequested;

    /// <summary>User asked for the standalone Big Buttons kid dialog from the
    /// Control Center View section. Host pops a <c>BigButtonsView</c> bound to a
    /// <c>BigButtonsViewModel</c> over this shell. Re-focus if already open.</summary>
    public event EventHandler? BigButtonsRequested;

    /// <summary>#2083 — the Video Zoom form's choices (From / To, swap, timing,
    /// motion, themes), remembered for the session. Replaces the dialog's statics.</summary>
    public VideoZoomChoices VideoZoomChoices { get; } = new();

    /// <summary>Begin a video zoom / slideshow from a request the host
    /// collected via the dialog. Sets the button label + (slideshow) shows the
    /// VCR transport, then drives the engine. Called on the UI thread.</summary>
    public void StartVideoFromRequest(VideoZoomRequest request)
    {
        if (_video == null || request == null) return;
        if (_video.IsRunning) return;

        FloatingMenu.VideoButtonText = "Stop";
        // #946 — "Record" in the Video dialog: capture this run with the
        // instant recorder; the Stopped handler ends it and the host shows the
        // Save Recording prompt. An already-running manual recording just
        // keeps going (the user owns its stop).
        if (request.Record && !IsLiveRecording)
        {
            ToggleLiveRecording();
            _liveRecOwnedByRun = IsLiveRecording;
        }
        if (request.IsSlideshow)
        {
            SlideshowVcr.SetPaused(false);
            IsSlideshowVcrVisible = true;
            _video.StartSlideshow(request);
        }
        else
        {
            _video.StartVideo(request);
        }
    }

    /// <summary>Build a <see cref="VideoZoomRequest"/> from the unified
    /// <see cref="SlideshowConfig"/> + active <see cref="VideoSettingsConfig"/>
    /// and start the auto video slideshow. Pushes adaptive-sweep schedule onto
    /// the controller so per-leg ramps fire as requested.</summary>
    /// <summary>True while the video engine is running (single-shot or slideshow).</summary>
    public bool IsVideoRunning => _video is { IsRunning: true };

    /// <summary>Stop the running video engine (single-shot or slideshow). No-op when idle.</summary>
    public void StopVideo() => _video?.Stop();

    public void StartVideoSlideshowFromConfig(SlideshowConfig config)
    {
        if (_video == null || config == null) return;
        if (_video.IsRunning) return;

        var v = config.Video ?? new VideoSettingsConfig();
        double secs = v.SecondsPerLeg > 0 ? v.SecondsPerLeg : FracturingFog.Slideshow.VideoLegSpeed.Medium;   // #2082: as --batch
        var prof = OutputProfileStore.Current;   // #2081 — record + video quality from the Output profile

        var req = new VideoZoomRequest
        {
            IsSlideshow = true,
            Seconds = secs,
            SlideshowSecondsOverride = secs,
            IsConstantRate = v.ConstantRate,
            IsReverse = v.Reverse,
            Record = prof.Record,
            TaaSmoothing = prof.TaaSmoothing,
            BandDither = prof.BandDither,
            BandDitherStrength = prof.BandDitherStrength,
            IterCapMode = prof.IterCapMode,
            UseRegionWatermark = config.Timing.UseRegionWatermark,
            ThemeFadeEnabled = v.ThemeFadeEnabled,
            ThemesPerLeg = v.ThemesPerLeg,
            EnableAnimations = config.EnableAnimations,
            IncludedAnimations = config.IncludedAnimations,
            FilterAnimations = config.FilterAnimations,
            RandomizeAnimationsByFractalType = config.RandomizeAnimationsByFractalType,
            AutoConstantDrift = config.AutoConstantDrift,
            VaryConstantStart = config.VaryConstantStart,
            VaryConstantSpeed = config.VaryConstantSpeed,
            KenBurnsOnHold = config.KenBurnsOnHold,
            SweepParamsOnHold = config.SweepParamsOnHold,
            Motion = config.VideoMotion,              // #954
            OrbitDegrees = config.VideoOrbitDegrees,  // #954
            // Region / theme restrictions — without these the video slideshow
            // cycled the whole library, ignoring a preset that pinned one
            // region + one theme (#45).
            IncludedRegions = config.IncludedRegions,
            IncludedColorThemes = config.IncludedColorThemes,
            FilterFractalTypes = config.FilterFractalTypes,
            FilterQualityPresets = config.FilterQualityPresets,
            RegionPick = config.RegionPick,                                                    // #2082
            RegionThemes = FracturingFog.Slideshow.SlideshowPlaylist.UsesRegionThemes(config), // #2082
            RandomSeed = config.Timing.RandomSeed,                                             // #2082
        };

        _video.VideoSweepConfig = config.AdaptiveSweep;
        _video.VideoAdaptiveValueSink = val => Dispatcher.UIThread.Post(() => FloatingMenu.Adaptive = val);

        if (config.PostFx.Enabled && config.PostFx.Values != null)
        {
            var pv = config.PostFx.Values;
            if (pv.TryGetValue("brightness", out var b)) FloatingMenu.Brightness = (int)Math.Round(b);
            if (pv.TryGetValue("contrast", out var c)) FloatingMenu.Contrast = (int)Math.Round(c);
            if (pv.TryGetValue("adaptive", out var a)) FloatingMenu.Adaptive = (int)Math.Round(a);
        }

        StartVideoFromRequest(req);
    }

    /// <summary>Re-pull region names from the service into the menu combo.
    /// Called by the host after a successful import.</summary>
    public void RefreshRegionListsFromService()
    {
        FloatingMenu.RefreshRegions();
        SceneEditor?.RefreshNameLists(); // #1057
    }

    // ── Nav history (Backspace = go back) ───────────────────────────────
    //
    // Captures discrete navigations (region jump, coord Go, fractal-type
    // change, reset, pan/zoom settle) into a stack of the last 10 view
    // states so Backspace pops the previous one and restores it. Post-hoc
    // model: every observed nav records the just-displayed state as the
    // history entry — the "current" cache holds what we last recorded so
    // we can push it before overwriting with the new state.
    private sealed record NavSnapshot(
        double Cx, double CxLo, double Cx2, double Cx3,
        double Cy, double CyLo, double Cy2, double Cy3,
        // #1320 — the OD tail, so Back returns to a view past ~1e50 exactly.
        double Cx4, double Cx5, double Cx6, double Cx7,
        double Cy4, double Cy5, double Cy6, double Cy7,
        double Zoom,
        global::FracturingFog.FractalType Type,
        string? QualityName,
        bool IterLocked,
        int LockedIterations,
        string? RegionName,
        // #1833 — the exact centre (null when the view had none).
        global::FracturingFog.FFMath.ExactCentre? Exact = null,
        // #1838 — log10 zoom past double (null below): Back restores it, and two deep
        // views with the same saturated Zoom are not the same snapshot.
        double? ZoomLog10 = null);

    private const int MaxNavHistory = 10;
    private const int NavSettleDebounceMs = 700;
    private readonly System.Collections.Generic.LinkedList<NavSnapshot> _navHistory = new();
    private NavSnapshot? _navLastSettled;
    private bool _navigatingBack;
    private global::System.Threading.Timer? _navSettleDebounce;

    private NavSnapshot CaptureNavSnapshot()
    {
        var s = Main.ViewState;
        return new NavSnapshot(
            s.CenterX, s.CenterXLo, s.CenterX2, s.CenterX3,
            s.CenterY, s.CenterYLo, s.CenterY2, s.CenterY3,
            s.CenterX4, s.CenterX5, s.CenterX6, s.CenterX7,
            s.CenterY4, s.CenterY5, s.CenterY6, s.CenterY7,
            s.Zoom, s.FractalType, s.Quality?.Name,
            s.IterLocked, s.LockedIterations,
            Main.SelectedRegion,
            s.CenterExact,
            s.ZoomBeyondDouble ? s.ZoomLog10 : null);
    }

    /// <summary>Record the current view as the most-recent settled
    /// navigation. The previous "settled" entry rolls into the history stack
    /// so Backspace can pop back to it. No-op while a back-restore is in
    /// flight (prevents the restore itself from polluting history).</summary>
    public void RecordNavChange()
    {
        if (_navigatingBack) return;
        var current = CaptureNavSnapshot();
        if (_navLastSettled != null && !_navLastSettled.Equals(current))
        {
            _navHistory.AddFirst(_navLastSettled);
            while (_navHistory.Count > MaxNavHistory) _navHistory.RemoveLast();
        }
        _navLastSettled = current;
    }

    /// <summary>Pop the previous nav state and apply it. Returns false when
    /// the history is empty (Backspace becomes a no-op at startup).</summary>
    public bool GoBack()
    {
        if (_navHistory.Count == 0) return false;
        var snap = _navHistory.First!.Value;
        _navHistory.RemoveFirst();
        ApplyNavSnapshot(snap);
        return true;
    }

    private void ApplyNavSnapshot(NavSnapshot snap, int preferredIterations = 0, double? rotation = null)
    {
        _navigatingBack = true;
        try
        {
            var s = Main.ViewState;
            s.CenterX = snap.Cx; s.CenterXLo = snap.CxLo; s.CenterX2 = snap.Cx2; s.CenterX3 = snap.Cx3;
            s.CenterY = snap.Cy; s.CenterYLo = snap.CyLo; s.CenterY2 = snap.Cy2; s.CenterY3 = snap.Cy3;
            // #1320 — restore the OD tail too (it used to be cleared, so Back to a
            // view past ~1e50 landed up to a view-width off). Shallower snapshots
            // carry zeros there, which also clears a deep view being left (#1186).
            s.CenterX4 = snap.Cx4; s.CenterX5 = snap.Cx5; s.CenterX6 = snap.Cx6; s.CenterX7 = snap.Cx7;
            s.CenterY4 = snap.Cy4; s.CenterY5 = snap.Cy5; s.CenterY6 = snap.Cy6; s.CenterY7 = snap.Cy7;
            if (snap.Exact is { } exact) s.SetCenterExact(exact);   // #1833
            if (snap.ZoomLog10 is double zl) s.SetZoomLog10(zl);   // #1838
            else s.Zoom = snap.Zoom;
            // A region / minibrot jump's first-render iteration hint belongs to
            // the view being left; the restored view recomputes (or uses its lock).
            s.PreferredIterations = preferredIterations;
            if (rotation is double turn) s.ViewRotationDeg = turn;
            s.FractalType = snap.Type;
            s.IterLocked = snap.IterLocked;
            s.LockedIterations = snap.LockedIterations;
            if (!string.IsNullOrEmpty(snap.QualityName))
            {
                var q = QualityPreset.FromName(snap.QualityName);
                if (q != null)
                {
                    s.Quality = q;
                    Main.SetQualitySilent(q);
                    FloatingMenu.SetQualitySilent(q.Name);
                }
            }
            Main.SetFractalTypeSilent(snap.Type);
            Main.SetRegionName(snap.RegionName);
            FloatingMenu.SetRegionSilent(snap.RegionName);
            Main.SetIterLockSilent(snap.IterLocked, snap.LockedIterations);
            FloatingMenu.SetIterLockSilent(snap.IterLocked, snap.LockedIterations);
            _navLastSettled = snap;
            Main.RenderHost.Trigger();
        }
        finally { _navigatingBack = false; }
    }

    public void Dispose()
    {
        Main.Dispose();
    }
}
