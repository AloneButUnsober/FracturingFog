// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;

using ReactiveUI;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Services;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>The parts of the Remote section (#2508).</summary>
public enum RemotePart { Connections, Server, Cluster }

/// <summary>Control Center sections. #2062 reorganised them around tasks; the
/// pre-#2062 values stay (after the new ones' first use) so saved workspaces and
/// detached-panel roles still resolve — <see cref="ControlCenterViewModel.Canonical"/>
/// maps each to the section that replaced it.</summary>
public enum ControlCenterSection
{
    /// <summary>Replaced by <see cref="Windows"/> (#2062).</summary>
    View,
    /// <summary>Replaced by <see cref="Navigate"/> + <see cref="Discover"/> (#2062).</summary>
    Explore,
    /// <summary>Replaced by <see cref="Look"/> (#2062).</summary>
    ColorLight,
    Capture,
    /// <summary>CLI Command Builder (#994), listed as "Automate" since #2062.</summary>
    Command,
    /// <summary>Replaced by <see cref="Library"/> (#2062).</summary>
    Assets,
    /// <summary>Replaced by <see cref="Remote"/>, <see cref="Performance"/> and <see cref="System"/> (#2504).</summary>
    Advanced,
    /// <summary>Math Plane object editor (#1549); shown inside <see cref="ThisFractal"/> since #2062.</summary>
    MathPlane,
    /// <summary>FF_* environment switches (#1669, epic #1667).</summary>
    Environment,
    /// <summary>Math Plane 3D object editor (#1716); shown inside <see cref="ThisFractal"/> since #2062.</summary>
    MathPlane3D,
    // ── #2062 task-based sections ──
    Home,
    Navigate,
    Discover,
    ThisFractal,
    Look,
    Windows,
    Make,
    Library,
    // ── #2504, was Advanced ──
    Remote,
    Performance,
    System,
}

/// <summary>A nav-rail entry (#2062): its group, and the group header to draw
/// above it when it is the group's first entry (null otherwise).</summary>
public sealed record ControlCenterNavItem(
    ControlCenterSection Section,
    string Label,
    string Glyph,
    string Group,
    string Keywords,
    string Subtitle = "")
{
    /// <summary>The "This fractal" entry, which shows the current type name at the right of the rail (board 9).</summary>
    public bool ShowsTypeBadge => Section == ControlCenterSection.ThisFractal;

    /// <summary>The entry that gets the yellow dot while a diagnostic bypass is on (#2504).</summary>
    public bool ShowsDiagnosticsDot => Section == ControlCenterSection.Performance;

    /// <summary>Group header shown above this entry, or null.</summary>
    public string? GroupHeader { get; init; }

    /// <summary>True when <see cref="GroupHeader"/> is set.</summary>
    public bool HasGroupHeader => GroupHeader != null;

    /// <summary>The group header in capitals, as the rail draws it (board 9).</summary>
    public string? GroupCaps => GroupHeader?.ToUpperInvariant();
}

/// <summary>
/// Phase S1 shell VM. The Control Center is a re-presentation of the existing
/// <see cref="FloatingMenuViewModel"/> (all commands + state are reused, so the
/// render window and the shell stay in lock-step) into a SplitView nav-rail +
/// sectioned content. Owns only the navigation + beginner/power state; every
/// actual control binds through <see cref="Menu"/>.
/// </summary>
public sealed partial class ControlCenterViewModel : ViewModelBase
{
    // #2062 — task-based sections, grouped. No Beginner / Power mode: every
    // section is always listed.
    private static readonly ControlCenterNavItem[] AllNav =
    {
        new(ControlCenterSection.Home,        "Home",          "⌂", "Start",        "now showing workspace quick actions recent places", "what you are looking at, and the things you do most"),
        new(ControlCenterSection.Navigate,    "Navigate",      "⌖", "Explore",      "location coordinates cx cy zoom iterations quality region go flip kfr pipe", "where you are and where you have been"),
        new(ControlCenterSection.Discover,    "Discover",      "✧", "Explore",      "find minibrot spiral julia morph period angle address critical points surprise descend auto-explore heatmap", "tools that find interesting places"),
        new(ControlCenterSection.ThisFractal, "This fractal",  "ƒ", "Explore",      "params parameters math plane 3d acid fog auto-vj type", "changes with the current type"),
        new(ControlCenterSection.Look,        "Look",          "◐", "Make it look", "theme colour color relief lighting fx post-fx brightness contrast adaptive gamma deband sweep", "colour, relief, lighting and post-FX"),
        new(ControlCenterSection.Capture,     "Capture",       "◉", "Output",       "image poster video wallpaper record slideshow text art ascii watermark", "stills, recording, slideshow, text art"),
        new(ControlCenterSection.Make,        "Make",          "▣", "Output",       "qr code mesh print", "QR codes and printable meshes"),
        new(ControlCenterSection.Command,     "Automate",      "⌨", "Output",       "command builder batch cli", "build --batch commands from the live view"),
        new(ControlCenterSection.Library,     "Library",       "▤", "Organise",     "regions themes colorgen scenes animations assets workspaces editor", "everything you have saved"),
        new(ControlCenterSection.Windows,     "Windows",       "▦", "Organise",     "mini map depth hud status toolbar panel ray paths big buttons render mini toy span on top overlays grid math overlay ui scale", "tool windows, overlays and layout"),
        new(ControlCenterSection.Remote,      "Remote",        "⇄", "System",       "advanced remote rendering server client connections certificate vault master password live cluster jobs workers tiles master settings start stop port watermark tray icon quiesce kill", "render on another computer, or let others use this one"),
        new(ControlCenterSection.Performance, "Performance",   "◔", "System",       "advanced gpu compute precision deep zoom route calibration preview temporal distance field cache diagnostics bypass bla sa rebasing", "graphics card, deep-zoom route, previews"),
        new(ControlCenterSection.Environment, "Environment",   "≡", "System",       "advanced environment switches recipes restart safe mode ff_", "switches read when Fracturing Fog starts"),
        new(ControlCenterSection.System,      "System",        "⚙", "System",       "advanced app settings ffmpeg denoiser oidn appdata data folder file locations folders save temp temporary work files shader cache pictures videos reports close quit", "settings, FFmpeg, denoiser, where files go"),
    };

    /// <summary>The section that replaced a pre-#2062 one (identity otherwise).</summary>
    public static ControlCenterSection Canonical(ControlCenterSection s) => s switch
    {
        ControlCenterSection.View        => ControlCenterSection.Windows,
        ControlCenterSection.Explore     => ControlCenterSection.Navigate,
        ControlCenterSection.ColorLight  => ControlCenterSection.Look,
        ControlCenterSection.Assets      => ControlCenterSection.Library,
        ControlCenterSection.MathPlane   => ControlCenterSection.ThisFractal,
        ControlCenterSection.MathPlane3D => ControlCenterSection.ThisFractal,
        ControlCenterSection.Advanced    => ControlCenterSection.Performance,   // #2504
        _ => s,
    };

    /// <summary>Every listed section, in rail order (for tests / search).</summary>
    public static IReadOnlyList<ControlCenterNavItem> AllSections => AllNav;

    private ControlCenterSection _selectedSection = ControlCenterSection.Home;

    public ControlCenterViewModel(ShellViewModel shell)
    {
        Shell = shell;
        Menu = shell.FloatingMenu;
        shell.SyncDeepRouteUi();   // #1787 — the deep-zoom toggle / calibration as of now
        Nav = new ObservableCollection<ControlCenterNavItem>();
        DetachSectionCommand = ReactiveCommand.Create(
            () => DetachRequested?.Invoke(this, _selectedSection));
        CommandBuilder = new CommandBuilderViewModel(BuildLiveSeed, shell.RequestCopyToClipboard);
        InitRemoteCommands();
        shell.MathPlane.ScriptVideoRequested += SeedScriptVideo;   // #1699
        shell.MathPlane3D.ScriptVideoRequested += SeedScriptVideo;   // #2217
        // #1669; #1670 — Restart relaunches through the shell (bootstrap sets RestartAppAsync).
        Environment = new EnvironmentPanelViewModel(
            restart: () => shell.RestartAppAsync?.Invoke() ?? Task.FromResult(false));
        QrCode = new QrCodeViewModel();
        // #1401 — a found QR view is plain navigation, like an explored one.
        QrCode.NavigateRequested = v => GoToExploreView(v, Shell.Main.ViewState.Quality);

        // Global UI-scale controls (#809 / S4 #813) — bound by the View section
        // next to the Size combo. Commands drive the static UiScaleService; the
        // percent label tracks it live. This VM is the app-lifetime shell VM, so
        // the static-event subscription lives as long as the app (no leak).
        UiScaleUpCommand    = ReactiveCommand.Create(UiScaleService.Increase);
        UiScaleDownCommand  = ReactiveCommand.Create(UiScaleService.Decrease);
        UiScaleResetCommand = ReactiveCommand.Create(UiScaleService.Reset);
        UiScaleService.ScaleChanged += _ => this.RaisePropertyChanged(nameof(UiScalePercent));

        Workspaces = new ObservableCollection<string>();
        SaveWorkspaceCommand   = ReactiveCommand.CreateFromTask(SaveWorkspaceAsync);
        ApplyWorkspaceCommand  = ReactiveCommand.Create(ApplyWorkspace);
        DeleteWorkspaceCommand = ReactiveCommand.CreateFromTask(DeleteWorkspaceAsync);
        ImportWorkspaceCommand = ReactiveCommand.CreateFromTask(ImportWorkspaceAsync);
        ExportWorkspaceCommand = ReactiveCommand.CreateFromTask(ExportWorkspaceAsync);
        RefreshWorkspaces();

        InitFinder();
        InitKfr();   // #1615

        InitSections();   // #2062-#2065
        RebuildNav();
    }

    /// <summary>S2 — pop the currently-selected section into its own floating
    /// window (2nd-monitor friendly). The view code-behind opens a
    /// PanelHostWindow hosting a fresh instance of the section's UserControl,
    /// bound to this same VM so the detached copy and the docked copy stay in
    /// lock-step.</summary>
    public ReactiveCommand<Unit, Unit> DetachSectionCommand { get; }

    /// <summary>Raised by <see cref="DetachSectionCommand"/> with the section to
    /// float. Handled in <c>ControlCenterView</c> code-behind (it owns the
    /// Avalonia window + control-instance factory).</summary>
    public event EventHandler<ControlCenterSection>? DetachRequested;

    /// <summary>Human label for a section — reused for the detached window's
    /// title bar so it matches the nav-rail entry.</summary>
    public static string LabelFor(ControlCenterSection section) =>
        AllNav.First(n => n.Section == Canonical(section)).Label;

    /// <summary>The shell VM — sections bind its Show* commands (Params,
    /// ColorGen, Asset Manager, Mini/Toy) that live outside FloatingMenu.</summary>
    public ShellViewModel Shell { get; }

    /// <summary>The shared FloatingMenu VM most sections bind through.</summary>
    public FloatingMenuViewModel Menu { get; }

    // ── Global UI scale (#809 / S4 #813) ──────────────────────────────────────

    /// <summary>Enlarge the UI one step (also Ctrl+=).</summary>
    public ReactiveCommand<Unit, Unit> UiScaleUpCommand { get; }

    /// <summary>Shrink the UI one step (also Ctrl+-).</summary>
    public ReactiveCommand<Unit, Unit> UiScaleDownCommand { get; }

    /// <summary>Reset the UI to 100% (also Ctrl+0).</summary>
    public ReactiveCommand<Unit, Unit> UiScaleResetCommand { get; }

    /// <summary>Current UI scale as a percent label (e.g. "120%"), tracked live
    /// via <see cref="UiScaleService.ScaleChanged"/>.</summary>
    public string UiScalePercent => $"{Math.Round(UiScaleService.Scale * 100)}%";

    // ── Window-arrangement workspaces (#433 slice 3 — #471) ──────────────────
    //
    // Save the current window layout as a named preset, recall it, and
    // import/export single-preset files. The View section binds the droplist +
    // buttons here. The host wires the three Func delegates (name prompt + file
    // pickers) to its AvaloniaDialogs helpers, since UI.Avalonia can't reference
    // the Hosting layer directly.

    /// <summary>Saved workspace names for the droplist.</summary>
    public ObservableCollection<string> Workspaces { get; }

    private string? _selectedWorkspace;
    public string? SelectedWorkspace
    {
        get => _selectedWorkspace;
        set => this.RaiseAndSetIfChanged(ref _selectedWorkspace, value);
    }

    public ReactiveCommand<Unit, Unit> SaveWorkspaceCommand { get; }
    public ReactiveCommand<Unit, Unit> ApplyWorkspaceCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteWorkspaceCommand { get; }
    public ReactiveCommand<Unit, Unit> ImportWorkspaceCommand { get; }
    public ReactiveCommand<Unit, Unit> ExportWorkspaceCommand { get; }

    /// <summary>Host prompt for a workspace name on Save (default suggested).
    /// Returns null on cancel.</summary>
    public Func<string, Task<string?>>? WorkspaceNamePromptRequested;

    /// <summary>Host open-file picker for Import. Returns the chosen path or null.</summary>
    public Func<Task<string?>>? WorkspaceImportPathRequested;

    /// <summary>Host save-file picker for Export (default filename). Returns the
    /// chosen path or null.</summary>
    public Func<string, Task<string?>>? WorkspaceExportPathRequested;

    /// <summary>Host confirm dialog for Delete. Returns true to proceed.</summary>
    public Func<string, Task<bool>>? WorkspaceDeleteConfirmRequested;

    /// <summary>Reload the droplist from the library, preserving the current
    /// selection when it still exists (else falling back to the active preset).</summary>
    public void RefreshWorkspaces()
    {
        var file = WorkspaceLayoutLibrary.Load();
        var keep = SelectedWorkspace;

        Workspaces.Clear();
        foreach (var w in file.Layouts) Workspaces.Add(w.Name);

        SelectedWorkspace =
            keep != null && Workspaces.Contains(keep) ? keep
            : (file.ActiveName != null && Workspaces.Contains(file.ActiveName) ? file.ActiveName
            : Workspaces.FirstOrDefault());
    }

    private async Task SaveWorkspaceAsync()
    {
        string suggested = SelectedWorkspace ?? $"Workspace {Workspaces.Count + 1}";
        string? name = WorkspaceNamePromptRequested is { } prompt
            ? await prompt(suggested)
            : suggested;
        if (string.IsNullOrWhiteSpace(name)) return;

        var layout = WorkspaceService.Capture(name!, Shell);
        var file = WorkspaceLayoutLibrary.Load();
        WorkspaceLayoutLibrary.Upsert(file, layout);

        RefreshWorkspaces();
        SelectedWorkspace = name;
    }

    /// <summary>#506 — recall a workspace from outside the Control Center (the
    /// render-window context menu, the Asset Manager's Open). Selects it in the
    /// droplist first, so a later Save… defaults to the recalled name instead of
    /// a stale selection that would overwrite a different preset.</summary>
    public void RecallWorkspace(string name)
    {
        RefreshWorkspaces();
        if (!Workspaces.Contains(name)) return;
        SelectedWorkspace = name;
        ApplyWorkspace();
    }

    private void ApplyWorkspace()
    {
        if (string.IsNullOrWhiteSpace(SelectedWorkspace)) return;
        var file = WorkspaceLayoutLibrary.Load();
        var layout = WorkspaceLayoutLibrary.Get(file, SelectedWorkspace!);
        if (layout != null) WorkspaceService.Restore(layout, Shell);
    }

    private async Task DeleteWorkspaceAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedWorkspace)) return;
        string name = SelectedWorkspace!;

        if (WorkspaceDeleteConfirmRequested is { } confirm && !await confirm(name))
            return;

        var file = WorkspaceLayoutLibrary.Load();
        WorkspaceLayoutLibrary.Delete(file, name);
        SelectedWorkspace = null;
        RefreshWorkspaces();
    }

    private async Task ImportWorkspaceAsync()
    {
        if (WorkspaceImportPathRequested is not { } pick) return;
        string? path = await pick();
        if (string.IsNullOrWhiteSpace(path)) return;

        var file = WorkspaceLayoutLibrary.Load();
        var names = WorkspaceLayoutLibrary.Import(file, path!);
        RefreshWorkspaces();
        if (names.Count > 0) SelectedWorkspace = names[^1];
    }

    private async Task ExportWorkspaceAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedWorkspace)) return;
        if (WorkspaceExportPathRequested is not { } pick) return;

        string name = SelectedWorkspace!;
        string? path = await pick(name + ".json");
        if (string.IsNullOrWhiteSpace(path)) return;

        var file = WorkspaceLayoutLibrary.Load();
        WorkspaceLayoutLibrary.Export(file, name, path!);
    }

    /// <summary>Nav-rail entries (all sections, or the ones matching <see cref="NavSearch"/>).</summary>
    public ObservableCollection<ControlCenterNavItem> Nav { get; }

    /// <summary>The section shown. A pre-#2062 section is mapped to the one
    /// that replaced it.</summary>
    public ControlCenterSection SelectedSection
    {
        get => _selectedSection;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedSection, Canonical(value));
            this.RaisePropertyChanged(nameof(PageTitle));
            this.RaisePropertyChanged(nameof(PageSubtitle));
        }
    }

    /// <summary>Board 9 page header: the selected section's name and its one-line summary.</summary>
    public string PageTitle => AllNav.FirstOrDefault(n => n.Section == _selectedSection)?.Label ?? "";

    /// <summary>Board 9 page header subtitle (design source ControlCenter.dc.html).</summary>
    public string PageSubtitle => AllNav.FirstOrDefault(n => n.Section == _selectedSection)?.Subtitle ?? "";

    /// <summary>#2505 — the Remote section's view model (connections, live cluster, saved render presets).</summary>
    public FFClientViewModel Remote
    {
        get
        {
            var remote = Shell.EnsureFFClient();
            if (!_remoteHooked) { _remoteHooked = true; remote.ConnectionsChanged += CommandBuilder.ConnectionsChanged; }
            return remote;
        }
    }
    private bool _remoteHooked;

    /// <summary>#71 — the System section's file locations.</summary>
    public FileLocationsViewModel FileLocations => _fileLocations ??= new FileLocationsViewModel();
    private FileLocationsViewModel? _fileLocations;

    // #2508 — the Remote section has three parts.

    /// <summary>The render server of this computer.</summary>
    public ServerAdminViewModel Server => Shell.EnsureServerAdmin();
    /// <summary>The render cluster.</summary>
    public ClusterViewModel Cluster => Shell.EnsureCluster();

    private RemotePart _remotePart;
    /// <summary>The part of the Remote section on show.</summary>
    public RemotePart RemotePart
    {
        get => _remotePart;
        set
        {
            if (_remotePart == value) return;
            this.RaiseAndSetIfChanged(ref _remotePart, value);
            foreach (var n in new[] { nameof(RemotePartIndex), nameof(ShowsConnections), nameof(ShowsServer), nameof(ShowsCluster) }) this.RaisePropertyChanged(n);
        }
    }
    public int RemotePartIndex { get => (int)RemotePart; set { if (value is >= 0 and <= 2) RemotePart = (RemotePart)value; } }
    public bool ShowsConnections => RemotePart == RemotePart.Connections;
    public bool ShowsServer => RemotePart == RemotePart.Server;
    public bool ShowsCluster => RemotePart == RemotePart.Cluster;

    // #2506 — a render on the chosen connection's server is a command like any other.

    /// <summary>The Command panel's own command, sent to the chosen connection.</summary>
    public ReactiveCommand<Unit, Unit> OpenRemoteCommandCommand { get; private set; } = null!;
    /// <summary>The picture on screen, sent to the chosen connection.</summary>
    public ReactiveCommand<Unit, Unit> RenderLiveRemotelyCommand { get; private set; } = null!;
    /// <summary>The chosen render preset of the former request form, as ordinary options.</summary>
    public ReactiveCommand<Unit, Unit> OpenRenderPresetCommand { get; private set; } = null!;

    private void InitRemoteCommands()
    {
        CommandBuilder.RemotePasswordFor = name => Remote.PasswordFor(name);
        CommandBuilder.ConnectionsRequested += () => { RemotePart = RemotePart.Connections; SelectedSection = ControlCenterSection.Remote; };
        OpenRemoteCommandCommand = ReactiveCommand.Create(() =>
        {
            CommandBuilder.RenderRemotely(Remote.SavedName);
            SelectedSection = ControlCenterSection.Command;
        });
        RenderLiveRemotelyCommand = ReactiveCommand.Create(() =>
        {
            CommandBuilder.RenderLiveViewRemotely(Remote.SavedName);
            SelectedSection = ControlCenterSection.Command;
        });
        OpenRenderPresetCommand = ReactiveCommand.Create(() =>
        {
            if (Remote.PresetArgs(out var lost) is not { } args) return;
            CommandBuilder.LoadRenderPreset(Remote.SelectedPreset!, args, lost, Remote.SavedName);
            SelectedSection = ControlCenterSection.Command;
        });
    }

    /// <summary>#1669 — the Environment section's view model.</summary>
    public EnvironmentPanelViewModel Environment { get; }

    private string _navSearch = "";
    /// <summary>#2062 — filters the rail by section name and contents
    /// (labels + keywords); Enter / "Search everything" hands the text to Quick
    /// Switch (#2059) for types, themes, regions and commands.</summary>
    public string NavSearch
    {
        get => _navSearch;
        set
        {
            if (!this.RaiseAndSetIfChangedReturnsChanged(ref _navSearch, value ?? "")) return;
            RebuildNav();
        }
    }

    /// <summary>True when <see cref="NavSearch"/> has text.</summary>
    public bool HasNavSearch => !string.IsNullOrWhiteSpace(_navSearch);

    /// <summary>Rail entries that match <paramref name="query"/> (every term in the
    /// label, group or keywords), in rail order, each with its group header.</summary>
    public static List<ControlCenterNavItem> FilterNav(string? query)
    {
        var terms = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var list = new List<ControlCenterNavItem>();
        string? lastGroup = null;
        foreach (var n in AllNav)
        {
            string hay = (n.Label + " " + n.Group + " " + n.Keywords).ToLowerInvariant();
            if (!terms.All(t => hay.Contains(t, StringComparison.OrdinalIgnoreCase))) continue;
            list.Add(n with { GroupHeader = n.Group != lastGroup ? n.Group : null });
            lastGroup = n.Group;
        }
        return list;
    }

    private void RebuildNav()
    {
        Nav.Clear();
        foreach (var n in FilterNav(_navSearch)) Nav.Add(n);
        this.RaisePropertyChanged(nameof(HasNavSearch));
        // A search that hides the current section jumps to its first hit.
        if (Nav.Count > 0 && Nav.All(n => n.Section != _selectedSection))
            SelectedSection = Nav[0].Section;
    }

    // ── CLI Command Builder (#361 / #994, slices of #64) ──────────────────────
    // The Command section (CommandBuilderViewModel) owns the composer; this VM
    // only supplies the live view as batch arguments for "Seed from live view".

    /// <summary>The Command section's model (#994).</summary>
    public CommandBuilderViewModel CommandBuilder { get; }

    /// <summary>#1305 — the Capture section's fractal QR code export. Its
    /// options also go into the live seed, so the Command builder reproduces it.</summary>
    public QrCodeViewModel QrCode { get; }

    /// <summary>#997 — host-supplied serializer of the live per-family settings
    /// to region-snapshot <c>Key=Value</c> pairs (the snapshot lives in Engine,
    /// which UI.Avalonia cannot reference). Emitted by the seed as --param.</summary>
    public Func<FractalType, FractalParameters, IReadOnlyList<KeyValuePair<string, string>>>? FamilyParamsSerializer { get; set; }

    /// <summary>Read the live configuration off the shell's MainViewModel as
    /// --batch arguments (plus the fidelity gaps it cannot express), at the
    /// requested output size.</summary>
    public LiveCommandSeed BuildLiveSeed(int width, int height) => BuildLiveSeed(width, height, null);

    /// <summary>#2494 — the batch command of one picture of an Equation Morph at the live view, and what it leaves out.</summary>
    public (string Command, IReadOnlyList<string> Gaps) MorphPictureCommand(int width, int height, string source, double t)
    {
        var seed = BuildLiveSeed(width, height, (source, t));
        string file = FormattableString.Invariant($"FracturingFog_Morph_t{t:0.###}.png");
        return (FracturingFog.Cli.ShellQuoting.Join("FracturingFog", [.. seed.Args, "--out", file], FracturingFog.Cli.ShellQuoting.Default, seed.Environment), seed.Gaps);
    }

    /// <param name="morph">#2494 — a picture of an Equation Morph in place of the live equation: its text and t.</param>
    public LiveCommandSeed BuildLiveSeed(int width, int height, (string Source, double T)? morph)
    {
        var main = Shell.Main;
        var vs = main.ViewState;

        // Effective iteration count: honour an explicit lock / region override,
        // else the quality preset's zoom-derived count — matching what the live
        // calculator uses, so the poster does not drift. #1426 — then the cap the
        // iteration rescue raised the frame on screen to.
        int iter = LiveSeedIterations.For(vs.IterLocked, vs.LockedIterations, vs.PreferredIterations,
            vs.Quality?.ComputeIterations(vs.Zoom) ?? 0, main.LastFrameInfo, vs.CenterX, vs.ZoomLog10);

        var fp = vs.FractalParameters;
        var type = main.SelectedFractalType;
        if (morph is { } m)
        {
            type = FractalType.UserEquation;
            EquationMorph.Put(fp = (fp ?? new FractalParameters()).Clone(), m.Source);
        }

        var liveEnv = FracturingFog.Cli.EnvPrefix.Live();   // #1672
        var snap = new FracturingFog.Cli.BatchCommandSnapshot
        {
            Environment = liveEnv,
            LiveEnvironment = liveEnv,
            EnvRecipeName = FracturingFog.Cli.EnvRecipeLibrary.Applied?.Name,   // #2018
            ViewTurnDeg = FracturingFog.ViewState.ViewTurn.Degrees(vs),   // #2223
            Fractal     = type,
            CenterX     = vs.CenterX,
            CenterY     = vs.CenterY,
            // #1233 — the lower octuple-double limbs: --x/--y go out in Hi|Lo|… form
            // when any is non-zero, so a deep view reproduces headless.
            CenterXLimbs = new[] { vs.CenterXLo, vs.CenterX2, vs.CenterX3, vs.CenterX4, vs.CenterX5, vs.CenterX6, vs.CenterX7 },
            CenterYLimbs = new[] { vs.CenterYLo, vs.CenterY2, vs.CenterY3, vs.CenterY4, vs.CenterY5, vs.CenterY6, vs.CenterY7 },
            Zoom        = vs.Zoom,
            ZoomLog10   = vs.ZoomLog10,                    // #1860: --zoom past double
            CenterExactX = vs.CenterExact is { } ex ? FracturingFog.ViewState.CoordNotation.FormatExact(ex.Re) : null,   // #1860
            CenterExactY = vs.CenterExact is { } ey ? FracturingFog.ViewState.CoordNotation.FormatExact(ey.Im) : null,
            Iterations  = iter,
            ThemeName   = main.SelectedTheme ?? FracturingFog.Batch.BatchDefaults.ThemeName,
            QualityName = main.SelectedQuality?.Name ?? FracturingFog.Batch.BatchDefaults.QualityName,
            AaSamples   = Shell.Main.RenderHost.AaSamplesOverride,   // #2027
            Width       = width,
            Height      = height,
            Brightness  = vs.Brightness,
            Contrast    = vs.Contrast,
            HistogramEq = vs.HistogramEq,
            Gamma       = vs.Gamma,                        // #2290 — was dropped silently
            Warp        = main.PaletteCycleEnabled ? (main.PaletteCyclePhase, main.PaletteCycleRate) : null,   // #523
            GpuCompute  = Shell.Main.RenderHost.UseGpuCompute,   // #1611 — Ctrl+G off → --gpu off
            GpuDeepZoomToggle = Shell.Main.RenderHost.GpuDeepZoomUserSetting,   // #1787 — a gap until #1788
            InteriorAlpha = fp?.InteriorAlpha ?? 255,   // #363 — now emitted as a flag
            FlattenColor = fp?.Interior2DBackground == Interior2DBackgroundMode.SolidColor ? fp.Interior2DBgTop : null,   // #1283
            WatermarkName    = main.WatermarkForCommand.Name,      // #1546
            WatermarkUnsaved = main.WatermarkForCommand.Unsaved,
            ViewTransform  = vs.ViewTransform,           // S2 (#389) — output tonemap
            ViewExposureEv = vs.ViewExposureEv,
            Qr             = QrCode.Options,            // #1305 — fractal QR code
            // #1554 — the math overlay: a pinned point is a flag, hover-only is a gap.
            MathOverlay    = Shell.Main.RenderHost.CurrentMathOverlayPin(),
            // #1735 — on a 3D view the pin is the 3D one.
            MathOverlayHoverOnly = Shell.Main.RenderHost.MathOverlayEnabled
                                   && (vs.Is3D ? Shell.Main.RenderHost.MathOverlay3DPin == null
                                               : Shell.Main.RenderHost.MathOverlayPin == null),
            MathOverlay3D  = Shell.Main.RenderHost.CurrentMathOverlay3DPin(),   // #1735 — --math-overlay-3d
            TrustOverlay   = Shell.Main.RenderHost.TrustOverlay is { On: true, InExports: true } trust ? trust : null,   // #2265
            RunReport      = fp != null && FracturingFog.Render.ConvergenceReport.Has(type, fp)
                             && !FracturingFog.Models.RunReportPrefsStore.Load().SaveBesidePictures ? "off" : null,   // #2235
            Parameters  = fp,
            MorphT      = morph?.T,
            // #998 — a saved Lighting & FX preset equal to the live lighting carries
            // the settings no individual flag can; a playing animation is a gap.
            LightingPresetName = fp != null ? MatchLightingPreset(fp) : null,
            LiveAnimationName  = FracturingFog.UI.Avalonia.ViewModels.Animation.AnimationBusHost.CurrentAnimationName,
            AudioDrivenParams  = Shell.AudioModulation?.ActiveParamNames(),   // #1432 — gap: the music is not in the command
            AudioBindings      = Shell.AudioModulation?.ActiveBindings(),     // #1432 — emitted as --audio-bind
            // #1249 — user-code equation: by saved name when it reproduces the
            // live one exactly, else the source inline.
            EquationName   = fp != null ? FracturingFog.Models.UserCodeSource.SavedNameMatching(type, fp) : null,
            EquationSource = fp != null ? FracturingFog.Models.UserCodeSource.SourceOf(type, fp) : null,
            FamilyParams = fp != null && FamilyParamsSerializer != null
                ? FamilyParamsSerializer(type, fp)
                : Array.Empty<KeyValuePair<string, string>>(),

            // Relief core knobs (#363 — Tier-1). Emitted when relief is on.
            ReliefEnabled        = fp?.Relief2DEnabled ?? false,
            ReliefRaymarch       = fp?.Relief2DRaymarch ?? false,
            ReliefHeight         = fp?.Relief2DHeightScale ?? 1.0,
            ReliefDetailGain     = fp?.Relief2DDetailGain ?? 1.0,      // #518
            ReliefDetailRadius   = fp?.Relief2DDetailRadius ?? 0,      // #518
            ReliefHeightGamma    = fp?.Relief2DHeightGamma ?? 1.0,     // #518
            ReliefStrength       = fp?.Relief2DStrength ?? 1.0,
            ReliefLightAzimuth   = fp?.Relief2DLightAzimuthDeg ?? 135.0,
            ReliefLightElevation = fp?.Relief2DLightElevationDeg ?? 30.0,
            ReliefShadow         = fp?.Relief2DShadowStrength ?? 0.6,
            ReliefAbsolute       = fp?.Relief2DAbsolute ?? false,
            ReliefCameraAzimuth  = fp?.Relief2DCameraAzimuthDeg ?? 0.0,
            ReliefCameraElevation = fp?.Relief2DCameraElevationDeg ?? 45.0,
            ReliefCameraFov      = fp?.Relief2DCameraFovDeg ?? 50.0,
            ReliefCameraZoom     = fp?.Relief2DCameraZoom ?? 1.0,
            ReliefCameraOrtho    = fp?.Relief2DCameraOrthographic ?? false,
            ReliefCameraTarget   = fp == null ? default : (fp.Relief2DCameraTargetX, fp.Relief2DCameraTargetY, fp.Relief2DCameraTargetZ),   // #2187
            ReliefCameraRoll     = fp?.Relief2DCameraRoll ?? 0.0,
            ReliefFarDetail      = fp?.Relief2DFarDetail ?? 1.0,      // #520
            ReliefHeightMode     = fp?.Relief2DHeightMode ?? FracturingFog.ReliefHeightMode.Peak,   // #1026
            ReliefHeightRef      = fp?.Relief2DHeightRef ?? 0.0,
            ReliefHeightBaseline = fp?.Relief2DHeightBaseline ?? -1.0,
            ReliefDetailAnchor   = fp?.Relief2DDetailAnchor ?? FracturingFog.ReliefDetailAnchor.Camera,   // #1027
            ReliefTrueHeight     = fp?.Relief2DTrueHeight ?? false,
            ReliefTerrainSmoothing = fp?.Relief2DTerrainSmoothing ?? 0.02,   // #1035
            ReliefCanonicalField = fp?.Relief2DCanonicalField ?? true,        // #1028
            ReliefGpu            = fp?.Relief2DGpuRaymarch ?? true,           // #1620
            ReliefHeightSource   = fp?.Relief2DHeightSource ?? FracturingFog.ReliefHeightSource.Smooth,   // #1029
            ReliefHeightBlend    = fp?.Relief2DHeightBlend ?? 0.5,
            ReliefDistanceFalloff = fp?.Relief2DDistanceFalloff ?? 0.02,
            ReliefTerraceRamp    = fp?.Relief2DTerraceRamp ?? 1.0,   // #1489
            ReliefPhysicalField  = fp?.Relief2DPhysicalField ?? FracturingFog.PhysicalHeightField.Potential,   // #2282
            ReliefPhysicalRange  = fp is { Relief2DPhysicalAutoLimits: false } ? (fp.Relief2DPhysicalMin, fp.Relief2DPhysicalMax) : null,
            ReliefPhysicalInvert = fp?.Relief2DPhysicalInvert ?? false,
            ReliefHeightCurve    = fp?.Relief2DHeightCurve ?? FracturingFog.HeightCurve2D.Log,
            ReliefDofAperture    = fp?.Relief2DDofApertureRadius ?? 0.0,   // S3 (#389)
            ReliefDofFocus       = fp?.Relief2DDofFocusDistance ?? 0.0,
            ReliefFroxel         = fp?.Relief2DFroxelVolumetrics ?? false,   // S6 (#408)
            ReliefFroxelQuality  = fp?.Relief2DFroxelQuality ?? FracturingFog.Models.FroxelQuality.Balanced,   // S6 (#408)
            FogLightMask         = fp?.Lighting.VolumeLightMask ?? 0x7,      // S6 (#408)
            FogDensity           = fp?.Lighting.FogDensity ?? 0.0,           // #373
            FogHeightFalloff     = fp?.Lighting.FogHeightFalloff ?? 0.0,
            VolumeSteps          = fp?.Lighting.VolumeSteps ?? 0,
            VolumeAnisotropy     = fp?.Lighting.VolumeAnisotropy ?? 0.0,
            FogColor             = fp?.Lighting.FogColor ?? 0xFFFFFFFFu,
            FogBackground        = fp?.Lighting.FogBackground ?? false,
            Froxel3D             = fp?.Lighting.Froxel3D ?? false,
            Froxel3DQuality      = fp?.Lighting.Froxel3DQuality ?? FracturingFog.Models.FroxelQuality.Balanced,
            Froxel3DShadowSteps  = fp?.Lighting.Froxel3DShadowSteps ?? 0,
            Oidn                 = fp?.Lighting.OidnDenoise ?? false,   // #1338
            OidnQuality          = fp?.Lighting.OidnQuality ?? FracturingFog.Models.OidnQuality.Default,   // #1470
            FogBackgroundDistance = fp?.Lighting.FogBackgroundDistance ?? FracturingFog.Rendering.Lighting.LightingFxData.DefaultFogBackgroundDistance,
            VolumePaletteStrength = fp?.Lighting.VolumePaletteStrength ?? 0.0,
            Transmission         = fp?.Lighting.Transmission ?? 0.0,        // S5 (#406)
            Ior                  = fp?.Lighting.Ior ?? 1.5,
            AbsorptionDistance   = fp?.Lighting.AbsorptionDistance ?? 1.0,
            AbsorptionColor      = fp?.Lighting.AbsorptionColor ?? 0xFFFFFFFFu,
            GlassInternalMarch   = fp?.Lighting.RefractInternalMarch ?? false,
            GlassInternalBounces = fp?.Lighting.RefractInternalBounces ?? 1,
            ReliefDenoiseIterations  = fp?.Relief2DDenoiseIterations ?? 0,   // S4 (#389)
            ReliefDenoiseColorSigma  = fp?.Relief2DDenoiseColorSigma ?? 0.10,
            ReliefDenoiseNormalSigma = fp?.Relief2DDenoiseNormalSigma ?? 0.30,
            ReliefDenoiseDepthSigma  = fp?.Relief2DDenoiseDepthSigma ?? 0.20,
            ReliefDenoiseAdaptiveSupersample = fp?.Relief2DDenoiseAdaptiveSupersample ?? false,   // S4 (#402)
            ReliefDenoiseSimd = fp?.Relief2DDenoiseSimd ?? false,   // #1285
            ReliefMotionBlur         = fp?.Relief2DMotionBlurStrength ?? 0.0,   // S1 (#398)
            ReliefMotionBlurSamples  = fp?.Relief2DMotionBlurSamples ?? 8,
            ReliefIsolate        = fp?.Relief2DIsolate ?? false,
            ReliefIsolateByDetail = fp?.Relief2DIsolateByDetail ?? true,
            ReliefIsolateThreshold = fp?.Relief2DDetailThreshold ?? 0.6,
            ReliefIsolateByColor = fp?.Relief2DIsolateByColor ?? false,
            ReliefIsolateColors  = fp?.Relief2DDropColorsCsv ?? "",
            ReliefIsolateTolerance = fp?.Relief2DColorTolerance ?? 0.12,

            // Fidelity-gap inputs (#362). These live fx have no 2D batch flag.
            ThemeIsUnsaved      = string.IsNullOrWhiteSpace(main.SelectedTheme),
            ThemeColorGenUnsaved = FracturingFog.Cli.SessionColorGenThemes.NeedsSaving(main.SelectedTheme),   // #1684
            DomainWarpActive    = fp?.DomainWarpEnabled ?? false,   // #363 — now emitted as flags
            DomainWarpStrength  = fp?.DomainWarpStrength ?? 0.0,
            DomainWarpFrequency = fp?.DomainWarpFrequency ?? 1.0,
        };

        var report = FracturingFog.Cli.BatchCommandBuilder.BuildWithReport(snap);
        return new LiveCommandSeed(report.Args, report.Gaps, OutputProfileStore.Current, report.Environment);   // #2081 — encode from the Output profile
    }

    private static string? MatchLightingPreset(FractalParameters fp)
    {
        try
        {
            return FracturingFog.Cli.LightingFidelity.MatchPreset(
                fp.Lighting, LightingFxPresetLibrary.Load().Presets);
        }
        catch { return null; }
    }
}
