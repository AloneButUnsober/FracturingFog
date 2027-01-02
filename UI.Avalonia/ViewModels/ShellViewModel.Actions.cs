// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2480: what the shell can do, as one list. Quick Switch shows it under ">" and the toolbox on the picture as
// one menu per Control Center section. Every action runs the command, or sets the property, that its own
// button does; nothing exists here alone.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

using FracturingFog.UI.Avalonia.Services;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary><paramref name="Key"/> is saved with the toolbox's shortcuts: never change one.</summary>
/// <param name="Group">The nested menu it belongs to; null puts it in the section's menu itself.</param>
/// <param name="IsOn">Set for something that is on or off.</param>
public sealed record ShellAction(string Key, ControlCenterSection Section, string? Group, string Title, QuickCommand Command, Func<bool>? IsOn = null)
{
    public bool CanRun => Command.CanRun?.Invoke() ?? true;

    /// <summary>In Quick Switch, when it is not just "Section ▸ Title".</summary>
    public string? QuickTitle { get; init; }
    public string? QuickHint { get; init; }

    /// <summary>False for what Quick Switch does itself.</summary>
    public bool InQuickSwitch { get; init; } = true;
}

public sealed partial class ShellViewModel
{
    private IReadOnlyList<ShellAction>? _actions;

    /// <summary>In the order of the sections, and of each section's menu.</summary>
    public IReadOnlyList<ShellAction> Actions => _actions ??= BuildActions().ToList();

    public ShellAction? ActionOf(string key) => Actions.FirstOrDefault(a => a.Key == key);

    private static QuickCommand Cmd(ICommand c) => new(() => { if (c.CanExecute(null)) c.Execute(null); }, () => c.CanExecute(null));

    private static QuickCommand Flip(Func<bool> get, Action<bool> set, Func<bool>? can = null) => new(() => set(!get()), can);

    // The Control Center's own commands; its view model is built when one is asked for.
    private QuickCommand Center(Func<ControlCenterViewModel, ICommand> pick, Func<ControlCenterViewModel, bool>? applies = null) => new(
        () => { var c = pick(EnsureControlCenter()); if (c.CanExecute(null)) c.Execute(null); },
        () => { var cc = EnsureControlCenter(); return applies?.Invoke(cc) != false && pick(cc).CanExecute(null); });

    private IEnumerable<ShellAction> BuildActions()
    {
        var m = FloatingMenu;
        ShellAction A(string key, ControlCenterSection s, string? group, string title, QuickCommand cmd, string? quick = null, string? hint = null, Func<bool>? on = null)
            => new(key, s, group, title, cmd, on) { QuickTitle = quick, QuickHint = hint };

        const ControlCenterSection home = ControlCenterSection.Home, nav = ControlCenterSection.Navigate, find = ControlCenterSection.Discover,
            type = ControlCenterSection.ThisFractal, look = ControlCenterSection.Look, capture = ControlCenterSection.Capture, make = ControlCenterSection.Make,
            library = ControlCenterSection.Library, windows = ControlCenterSection.Windows,
            remote = ControlCenterSection.Remote, performance = ControlCenterSection.Performance, system = ControlCenterSection.System;

        yield return A("change-type", home, "Change", "Fractal type…", Center(cc => cc.BrowseTypesCommand)) with { InQuickSwitch = false };
        yield return A("change-region", home, "Change", "Region…", Center(cc => cc.BrowseRegionsCommand)) with { InQuickSwitch = false };
        yield return A("change-theme", home, "Change", "Colour theme…", Center(cc => cc.BrowseThemesCommand)) with { InQuickSwitch = false };
        yield return A("quick-switch", home, null, "Find anything…", new QuickCommand(RequestQuickSwitch)) with { InQuickSwitch = false };
        yield return A("save-region", home, null, "Save this view as a region…", Cmd(m.SaveViewCommand));
        yield return A("save-workspace", home, null, "Save workspace…", Center(cc => cc.SaveWorkspaceCommand));
        yield return A("control-center", home, null, "Control Center", Cmd(ShowControlCenterCommand), "Control Center", "Command · M");

        yield return A("reset", nav, null, "Reset view", Cmd(Main.ResetViewCommand), "Reset view", "Command · toolbar Reset");
        yield return A("back", nav, null, "Back to the view before", new QuickCommand(() => GoBack()));
        yield return A("level", nav, null, "Turn level", Cmd(m.LevelViewCommand));
        yield return A("flip-y", nav, null, "Flip Y", Cmd(m.FlipCommand));
        yield return A("copy-coords", nav, null, "Copy coordinates", Cmd(m.CopyCoordsCommand));
        yield return A("import-kfr", nav, null, "Import .kfr…", Center(cc => cc.ImportKfrCommand));

        yield return A("minibrot", find, "Find", "Zoom to minibrot", Center(cc => cc.ZoomToMinibrotCommand, cc => cc.MinibrotToolsApply), "Explore ▸ Zoom to minibrot", "Command · Control Center Explore");
        yield return A("spiral", find, "Find", "Snap to spiral", Center(cc => cc.SnapToSpiralCommand, cc => cc.MinibrotToolsApply), "Explore ▸ Snap to spiral", "Command · Control Center Explore");
        yield return A("julia-morph", find, "Find", "Julia morph", Center(cc => cc.JuliaMorphCommand, cc => cc.MinibrotToolsApply), "Explore ▸ Julia morph", "Command · Control Center Explore");
        yield return A("period", find, "Find", "Detect period", Center(cc => cc.DetectPeriodCommand, cc => cc.DetectPeriodApplies), "Explore ▸ Detect period", "Command · Control Center Explore");
        yield return A("critical-points", find, "Find", "Critical points", Center(cc => cc.FindCriticalPointsCommand, cc => cc.IsUserEquation));
        yield return A("surprise", find, "Auto-explore", "Surprise me", Center(cc => cc.SurpriseMeCommand, cc => cc.AutoExploreApplies), "Explore ▸ Surprise me", "Command · Control Center Explore");
        yield return A("descend", find, "Auto-explore", "Descend", Center(cc => cc.DescendCommand, cc => cc.AutoExploreApplies));
        yield return A("heatmap", find, null, "Heatmap", Flip(() => EnsureControlCenter().ShowHeatmap, v => EnsureControlCenter().ShowHeatmap = v, () => EnsureControlCenter().AutoExploreApplies),
            on: () => ControlCenter?.ShowHeatmap == true);

        yield return A("params", type, null, "Fractal parameters…", Cmd(ShowFractalParamsCommand), "Fractal parameters…", "Command · P");
        yield return A("physics-lab", type, null, "Physics Lab…", Cmd(ShowPhysicsLabCommand), "Physics Lab…", "Command · write and edit physics systems");   // #2256
        yield return A("math-plane", type, null, "Switch to Math Plane", new QuickCommand(() => ((ICommand)MathPlane.SwitchToMathPlaneCommand).Execute(null)));
        yield return A("math-plane-3d", type, null, "Switch to Math Plane 3D", new QuickCommand(() => ((ICommand)MathPlane3D.SwitchCommand).Execute(null)));

        yield return A("theme-editor", look, null, "Color Theme Editor…", Cmd(ShowColorThemeEditorCommand), "Color Theme Editor…", "Command · toolbar Edit (theme)");
        yield return A("relief-3d", look, null, "Relief 3D…", Cmd(ShowRelief3DCommand));
        yield return A("lighting-fx", look, null, "Lighting & FX…", Cmd(ShowLightingFxCommand));
        yield return A("warp", look, "Motion", "Warp", Flip(() => Main.PaletteCycleEnabled, v => Main.PaletteCycleEnabled = v), "Warp (palette cycling) on / off", "Command · toolbar Warp", () => Main.PaletteCycleEnabled);
        yield return A("pulse", look, "Motion", "Pulse", Flip(() => Main.AudioViewBreathe, v => Main.AudioViewBreathe = v), "Pulse (audio view-breathe) on / off", "Command · toolbar Pulse", () => Main.AudioViewBreathe);
        yield return A("deband", look, null, "Deband", Flip(() => m.BandDither, v => m.BandDither = v), on: () => m.BandDither);
        yield return A("export-theme", look, "Theme files", "Export current theme…", Cmd(m.ExportThemeCommand));
        yield return A("import-themes", look, "Theme files", "Import themes…", Cmd(m.ImportThemeCommand));
        yield return A("reload-themes", look, "Theme files", "Reload themes from disk", Cmd(m.ReloadThemesCommand));

        yield return A("image", capture, null, "Save image", Cmd(m.ScreenshotCommand));
        yield return A("poster", capture, null, "Poster…", Cmd(m.PosterCommand));
        yield return A("video", capture, null, "Video…", Cmd(m.VideoCommand));
        yield return A("wallpaper", capture, null, "Wallpaper", Cmd(m.WallpaperCommand));
        yield return A("record", capture, null, "Record", new QuickCommand(() => IsLiveRecording = !IsLiveRecording, () => IsLiveRecordingAvailable), "Record (start / stop)", "Command · F9", () => IsLiveRecording);
        yield return A("slideshow", capture, "Slideshow", "Start / stop", Cmd(m.SlideshowCommand));
        yield return A("slideshow-settings", capture, "Slideshow", "Slideshow settings…", Cmd(m.SlideshowSettingsCommand));
        yield return A("audio-settings", capture, "Slideshow", "Audio settings…", Cmd(m.AudioSettingsCommand));
        yield return A("travel", capture, "Slideshow", "Travel to location…", Cmd(m.TravelCommand));
        yield return A("pause-animations", capture, "Animations", "Pause / resume all", new QuickCommand(ToggleAnimationsPaused, () => Animation.AnimationClock.IsPaused || AnyAnimationRunning), "Pause / resume all animations", "Command · F8");   // #1245
        yield return A("stop-animations", capture, "Animations", "Stop all", new QuickCommand(StopAnimations), "Stop all animations", "Command · Shift+F8");
        yield return A("text-art", capture, "Text art", "Text art…", Cmd(AsciiArtCommand));
        yield return A("record-ascii", capture, "Text art", "Record ASCII…", Cmd(RecordAsciiCommand));
        yield return A("watermark", capture, null, "Watermark", Flip(() => Main.ShowWatermark, v => Main.ShowWatermark = v), on: () => Main.ShowWatermark);

        yield return A("qr-image", make, null, "Export QR image…", Center(cc => cc.QrCode.ExportCommand));
        yield return A("qr-mesh", make, null, "Export QR mesh…", Center(cc => cc.QrCode.MeshExportCommand));

        yield return A("open-library", library, null, "Open Library…", Cmd(ShowAssetManagerCommand));
        yield return A("region-editor", library, null, "Region Editor…", Cmd(ShowRegionEditorCommand), "Region editor…", "Command · toolbar Edit (region)");
        yield return A("colorgen-editor", library, null, "ColorGen Editor…", Cmd(ShowColorGenEditorCommand));
        yield return A("scene-editor", library, null, "Scene Editor…", Cmd(m.EditSceneCommand));
        yield return A("animation-editor", library, null, "Animation Editor…", Cmd(m.EditAnimationCommand));

        yield return A("render", windows, "Show as", "Render", new QuickCommand(() => IsRenderViewMode = true), "Render view", "Command · mode switch", () => IsRenderViewMode);
        yield return A("terminal", windows, "Show as", "Terminal", new QuickCommand(() => IsTerminalViewMode = true), "Terminal mode", "Command · mode switch", () => IsTerminalViewMode);
        yield return A("split", windows, "Show as", "Split", new QuickCommand(() => IsSplitViewMode = true), "Split view (render + ASCII)", "Command · mode switch", () => IsSplitViewMode);
        yield return A("mini-mode", windows, "Show as", "Mini Mode", Cmd(ToggleMiniModeCommand));
        yield return A("toy-mode", windows, "Show as", "Toy Mode", Cmd(ToggleToyModeCommand));
        yield return A("span", windows, "Show as", "Span all screens", Cmd(m.SpanCommand));
        yield return A("mini-map", windows, "Tool windows", "Mini Map", Flip(() => IsMiniMapVisible, v => IsMiniMapVisible = v), on: () => IsMiniMapVisible);
        yield return A("mini-depth", windows, "Tool windows", "Mini Depth", Flip(() => IsMiniDepthVisible, v => IsMiniDepthVisible = v), on: () => IsMiniDepthVisible);
        yield return A("post-fx-hud", windows, "Tool windows", "Post-FX HUD", Flip(() => IsPostFxHudVisible, v => IsPostFxHudVisible = v), on: () => IsPostFxHudVisible);
        yield return A("status-panel", windows, "Tool windows", "Status Panel", Flip(() => IsStatusPanelVisible, v => IsStatusPanelVisible = v), on: () => IsStatusPanelVisible);
        yield return A("toolbar-panel", windows, "Tool windows", "Toolbar Panel", Flip(() => IsToolbarPanelVisible, v => IsToolbarPanelVisible = v), on: () => IsToolbarPanelVisible);
        yield return A("ray-paths", windows, "Tool windows", "Ray Paths", Flip(() => IsBilliardRayInsetVisible, v => IsBilliardRayInsetVisible = v), on: () => IsBilliardRayInsetVisible);
        yield return A("grid", windows, "On the picture", "Grid", Flip(() => m.ShowGrid, v => m.ShowGrid = v), on: () => m.ShowGrid);
        yield return A("math-overlay", windows, "On the picture", "Math overlay", Flip(() => Main.MathOverlay, v => Main.MathOverlay = v), on: () => Main.MathOverlay);
        yield return A("status-on-picture", windows, "On the picture", "Status line", Flip(() => StatusBadges.OnPicture, v => StatusBadges.OnPicture = v), on: () => StatusBadges.OnPicture);
        yield return A("toolbox", windows, "On the picture", "Toolbox", Flip(() => Toolbox.IsVisible, v => Toolbox.IsVisible = v), "Toolbox on the picture, on / off", "Command · B", () => Toolbox.IsVisible);
        yield return A("ui-bigger", windows, "Text size", "Bigger", new QuickCommand(UiScaleService.Increase), "UI scale: bigger", "Command · Ctrl + +");
        yield return A("ui-smaller", windows, "Text size", "Smaller", new QuickCommand(UiScaleService.Decrease), "UI scale: smaller", "Command · Ctrl + -");
        yield return A("ui-100", windows, "Text size", "100 %", new QuickCommand(UiScaleService.Reset), "UI scale: 100 %", "Command · Ctrl + 0");

        yield return A("gpu-compute", performance, null, "GPU compute", Flip(() => m.UseGpuCompute, v => m.UseGpuCompute = v), on: () => m.UseGpuCompute);
        yield return A("server", remote, null, "Server…", Cmd(m.ServerCommand), "This computer as server", "Command · let others render here");
        yield return A("cluster", remote, null, "Cluster…", new QuickCommand(() => ShowRemotePart(RemotePart.Cluster)), "Render cluster", "Command · workers and jobs");
        yield return A("client", remote, null, "Connections…", Cmd(m.ClientCommand), "Remote connections", "Command · render on another computer");
        yield return A("app-settings", system, null, "App Settings…", Cmd(m.AppSettingsCommand));
        yield return A("ffmpeg", system, "Set up", "FFmpeg…", Cmd(m.FfmpegSetupCommand));
        yield return A("denoiser", system, "Set up", "Denoiser…", Cmd(m.OidnSetupCommand));
        yield return A("data-folder", system, "Set up", "AppData location…", Cmd(m.AppDataLocationCommand));
        yield return A("file-locations", system, "Set up", "File locations…", new QuickCommand(() =>
        {
            EnsureControlCenter().SelectedSection = ControlCenterSection.System;
            IsControlCenterVisible = true;
        }), "File locations", "Command · folders for pictures, videos, work files");
        yield return A("help", system, null, "Help", Cmd(ShowHelpCommand), "Help", "Command · F1");
        yield return A("close-program", system, null, "Close Program", Cmd(m.CloseProgramCommand), "Close Fracturing Fog", "Command · Ctrl+Q");
    }

    // What Quick Switch shows before anything is typed.
    private static readonly string[] s_quickFirst =
    [
        "reset", "record", "render", "terminal", "split", "warp", "pulse", "pause-animations", "stop-animations", "params", "region-editor",
        "theme-editor", "control-center", "help", "physics-lab", "minibrot", "spiral", "period", "julia-morph", "surprise",
    ];

    private IEnumerable<(string Key, string Title, string Hint, QuickCommand Cmd)> QuickCommands()
    {
        int Rank(ShellAction a) { int i = Array.IndexOf(s_quickFirst, a.Key); return i < 0 ? s_quickFirst.Length : i; }
        foreach (var a in Actions.Where(a => a.InQuickSwitch).OrderBy(Rank))
        {
            string section = ControlCenterViewModel.LabelFor(a.Section);
            yield return (a.Key, a.QuickTitle ?? $"{section} ▸ {a.Title}", a.QuickHint ?? $"Command · Control Center {section}", a.Command);
        }
    }

    // ── the toolbox ───────────────────────────────────────────────────────

    private ToolboxViewModel? _toolbox;

    /// <summary>#2480: the column of icons on the picture.</summary>
    public ToolboxViewModel Toolbox => _toolbox ??= new ToolboxViewModel(this);
}
