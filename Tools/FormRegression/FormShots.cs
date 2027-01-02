// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FracturingFog.Hosting;
using FracturingFog.Input;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.Client;
using FracturingFog.Server.Protocol;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.UI.Avalonia.Views.ControlCenterSections;
using FracturingFog.ViewState;
using System.Text.RegularExpressions;

namespace FracturingFog.Tools.FormRegression;

/// <summary>Opens each form in a window that is never shown on a screen, saves a picture and notes
/// where its controls are. Paths in <paramref name="hide"/> and figures about the machine's memory are
/// replaced in the forms before that, because they differ from machine to machine and change how text wraps.</summary>
internal sealed partial class FormShots(string? folder, (string Path, string Label)[] hide, string? only)
{
    public Dictionary<string, List<ControlBox>> Forms { get; } = [];
    public List<string> Failures { get; } = [];
    private readonly HashSet<Type> _seen = [];

    private sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] b, int w, int h) { }
        public void Render() { }
        public void Resize(int w, int h) { }
        public string RendererDescription => "none";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    /// <summary>Width of the `-narrow` forms: under every border where a panel changes its layout.</summary>
    private const double Narrow = 540;

    public void DrawAll()
    {
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.5, Zoom = 1 };
        FracturingFog.UI.Avalonia.ViewModels.Animation.AnimationBusHost.Initialize(() => { });
        using var host = new FractalRenderHost(new NullRenderer(), vs, 64, 36, ColorPalette.BuiltIns[0]);
        var themes = new HostColorThemeService(host);
        var help = new HostHelpContentProvider();
        var shell = new ShellViewModel(host, new FractalInputController(vs), themes, help);
        var cc = shell.EnsureControlCenter();

        WarmUp(shell);

        void Both(string name, Func<Control> view, Func<object?> vm, double w = 1000, double h = 760)
        {
            Panel(name, view, vm, w, h);
            Panel(name + "-narrow", view, vm, Narrow, h);
        }

        foreach (ControlCenterSection s in Enum.GetValues<ControlCenterSection>().Select(ControlCenterViewModel.Canonical).Distinct())
            Both("cc-" + s, () => new ControlCenterView(), () => { cc.SelectedSection = s; return cc; });
        foreach (FractalType t in Enum.GetValues<FractalType>().Distinct())
            Panel("params-" + t, () => new FractalParamsView(), () => new FractalParamsViewModel(t, new FractalParameters()), 900, 800);
        foreach (FractalType t in new[] { FractalType.Mandelbrot, FractalType.Mandelbulb, FractalType.JulibrotPair, FractalType.UserSystemBasins })
            Panel($"params-{t}-narrow", () => new FractalParamsView(), () => new FractalParamsViewModel(t, new FractalParameters()), Narrow, 800);

        Panel("params-JulibrotPair-wide", () => new FractalParamsView(), () => new FractalParamsViewModel(FractalType.JulibrotPair, new FractalParameters()), 1100, 800);

        // Both sides of each width at which a panel changes its layout (#2460).
        void Border(string name, Func<Control> view, Func<object?> vm, params double[] widths)
        {
            foreach (double at in widths)
                foreach (double w in new[] { at - 1, at }) Panel($"{name}-{w:0}", view, vm, w);
        }
        Border("home", () => Themed(new HomeSectionView()), () => cc, 560, 600, 820, 914, 980);
        Border("command", () => Themed(new CommandSectionView()), () => cc, 980);
        Border("rail", () => new ControlCenterView(), () => { cc.SelectedSection = ControlCenterSection.Home; return cc; }, 720);
        Border("mathplane", () => Themed(new MathPlanePanel()), () => shell.MathPlane, 560);
        Border("mathplane3d", () => Themed(new MathPlane3DPanel()), () => shell.MathPlane3D, 560);
        Border("lighting", () => new LightingFxDialog(), () => new FractalParamsViewModel(FractalType.Mandelbulb, new FractalParameters()), 560, 780, 933);
        Border("relief3d", () => new Relief3DDialog(), () => new FractalParamsViewModel(FractalType.Mandelbrot, new FractalParameters()), 560, 780, 933);
        foreach (double w in new[] { 320.0, 420, 640 })
            Panel($"params-IndrasPearls-{w:0}", () => new FractalParamsView(), () => new FractalParamsViewModel(FractalType.IndrasPearls, new FractalParameters()), w, 800);

        // All of it: in the Params form most sections are below the fold.
        // The table of custom inversion spheres (#1214).
        Panel("params-Kleinian-custom", () => new FractalParamsView(), () => new FractalParamsViewModel(FractalType.Kleinian, new FractalParameters()) { KleinianPreset = KleinianPreset.Custom }, 420, 800);
        Panel("usersystem-open", () => { var v = new UserSystemSectionsView { Host = "shot" }; v.OpenAll(true); return v; }, () => new FractalParamsViewModel(FractalType.UserSystemBasins, new FractalParameters()), 440, 1500);
        Panel("usersystem-sections", () => new UserSystemSectionsView(), () => new FractalParamsViewModel(FractalType.UserSystemBasins, new FractalParameters()), 440, 1800);
        Both("lighting", () => new LightingFxDialog(), () => new FractalParamsViewModel(FractalType.Mandelbulb, new FractalParameters()));
        Both("relief3d", () => new Relief3DDialog(), () => new FractalParamsViewModel(FractalType.Mandelbrot, new FractalParameters()));
        Both("userequation", () => new UserEquationView(), () => new UserEquationViewModel(new FractalParameters()));
        // With all of the inspector and a problem (#2492).
        Panel("userequation-busy", () => new UserEquationView(), () =>
        {
            var p = new FractalParameters { UserEquationSource = "rand(3)*z^2 + sni(c)", UserEquationSamples = 16, UserEquationSeed = "c", UserEquationBailoutCondition = "abs(z - prev) < 0.0001", ChaosEarlyOut = true };
            return new UserEquationViewModel(p) { AutoApply = false };
        }, 1280, 1000);
        Both("userbulb", () => new UserBulbView(), () => new UserBulbViewModel(new FractalParameters()));
        Both("sandbox", () => new SandboxView(), () => new SandboxViewModel(new FractalParameters()));
        Both("physicslab", () => new PhysicsLabView(), () => new PhysicsLabViewModel(new FractalParameters()));
        // With a system: the inspector's section names, and the drawer under the code (#2484).
        Panel("physicslab-system", () => new PhysicsLabView(), () =>
        {
            var p = new FractalParameters();
            var lab = new PhysicsLabViewModel(p, () => FractalType.UserSystemBasins) { SectionsFactory = () => (new FractalParamsViewModel(FractalType.UserSystemBasins, p), () => { }) };
            lab.RefreshSections();
            lab.Validate();
            return lab;
        }, 1000, 760);
        Both("mathstudio", () => new MathStudioView(), () => shell.MathPlane);
        Both("mathstudio3d", () => new MathStudio3DView(), () => shell.MathPlane3D);
        Both("themeeditor", () => new ColorThemeEditorView(), () => new ColorThemeEditorViewModel(themes, null, null));
        Border("themeeditor", () => new ColorThemeEditorView(), () => new ColorThemeEditorViewModel(themes, null, null), 900);   // the previews go under the settings (#2515)
        Both("scene", () => new SceneEditorView(), () => new SceneEditorViewModel(themes));
        // Where three columns had no room for the timeline (#2462).
        foreach (int w in new[] { 560, 640, 900 })
            Panel("scene-" + w, () => new SceneEditorView(), () => new SceneEditorViewModel(themes), w, 760);
        Both("colorgen", () => new ColorGenEditorView(), () => new ColorGenEditorViewModel());
        Both("morph", () => new EquationMorphView(), () => new EquationMorphViewModel());
        Both("cookbook", () => new PickerFlyoutView(), () => ExamplesPicker.Create((_, _, _, _) => Task.FromResult<global::Avalonia.Media.IImage?>(null)));
        Panel("help", () => new HelpCentreView(), () => new HelpCentreViewModel(help));
        Both("watermark", () => new WatermarkEditorView(), () => new WatermarkEditorViewModel(null));
        Panel("outputprofile", () => new OutputProfileEditorView(), () => new OutputProfileEditorViewModel());
        // The parts of Remote that ask a server and a cluster's master (#2508); here both are made up.
        ControlCenterViewModel Remote(RemotePart part)
        {
            cc.Server.Listening = _ => Task.FromResult(true);
            cc.Server.Report = _ => Task.FromResult<ConnectionCheckResult?>(new(new ServerStatusDto
            {
                UptimeSeconds = 93_000, InFlight = 2, QueueDepth = 4, Completed = 1204, Failed = 3, MaxMinutes = 240,
                LastErrorCode = "timeout", LastErrorMessage = "the render took longer than 240 minutes",
            }, 3, ""));
            cc.Cluster.Connect = new UI.Tests.FakeCluster().Connect;
            cc.RemotePart = part;
            cc.SelectedSection = ControlCenterSection.Remote;
            return cc;
        }
        Both("remote-server", () => new ControlCenterView(), () => Remote(RemotePart.Server));
        Both("remote-cluster", () => new ControlCenterView(), () => Remote(RemotePart.Cluster), 1240, 1000);
        Both("remote-cluster-details", () => new ControlCenterView(), () =>
        {
            var c = Remote(RemotePart.Cluster).Cluster;
            c.PollOnceAsync().GetAwaiter().GetResult();   // the made-up master answers at once
            (c.SelectedWorker, c.SelectedJob) = (c.Workers[0], c.Jobs[0]);
            return cc;
        }, 1240, 1500);
        Panel("toolbar", () => new ToolbarView(), () => shell, 1500, 120);
        Panel("toolbar-narrow", () => new ToolbarView(), () => shell, 700, 120);
        Panel("statusbar", () => new StatusBarView(), () => shell, 1200, 60);
        Panel("statuspill", () => new StatusPill(), () => shell, 1200, 60);
        Panel("bigbuttons", () => new BigButtonsView(), () => new BigButtonsViewModel(shell));
        var assets = FracturingFog.Assets.AssetSourceRegistry.All();
        Panel("library", () => new LibraryView(), () => new LibraryViewModel(new AssetManagerViewModel(assets), assets));
        foreach (double w in new[] { 960.0, 1400 })
            Panel($"library-list-{w:0}", () => new LibraryView(), () =>
            {
                var l = new LibraryViewModel(new AssetManagerViewModel(assets), assets);
                l.SelectedKind = l.Kinds.Single(k => k.Kind == FracturingFog.Abstractions.Assets.AssetKind.UserSystem);
                l.Layout = LibraryLayout.List;
                return l;
            }, w, 700);
        Both("poster", () => new PosterView(), () => new PosterViewModel(new PosterFormServices { AvailableBytes = () => 16L << 30 }));
        Panel("animation-860", () => new AnimationEditorView(), () => new AnimationEditorViewModel(themes, new FractalParameters()), 860, 760);
        Both("animation", () => new AnimationEditorView(), () => new AnimationEditorViewModel(themes, new FractalParameters()));
        Both("slideshow", () => new SlideshowSettingsView(), () => new SlideshowSettingsViewModel(
            new SlideshowConfigFile { Configs = { new SlideshowConfig { Name = "Default" } } }, audioReactive: false));
        Both("audio", () => new AudioSettingsView(), () => new AudioSettingsViewModel(new global::FracturingFog.Audio.AudioSettings(), null));
        var home = new VideoZoomPoint(-0.5, 0, 0, 0, 0, 0, 0, 0, 1, "Mandelbrot");
        Both("videozoom", () => new VideoZoomView(), () => new VideoZoomViewModel(home, home, [new VideoZoomRegion("Somewhere", home with { Zoom = 1000 }, 500, null)], 5e27));
        Both("regioneditor", () => new RegionEditorView(), () => new RegionEditorViewModel(themes, new RegionEditModel { OriginalName = "A region", Name = "A region" }));
        Panel("appsettings", () => new AppSettingsView(), () => new AppSettingsViewModel(null));
        Panel("scene-render", () => new SceneRenderVideoView(), () => new SceneEditorViewModel(themes));
        Picker("typepicker", PickerKind.Type, () => shell.Main.TypePicker, 980);
        Picker("typepicker-narrow", PickerKind.Type, () => shell.Main.TypePicker, 400);
        Picker("quickswitch", PickerKind.Quick, () => shell.QuickSwitch, 720);
        Picker("themepicker", PickerKind.Theme, () => shell.ThemeGallery, 1040);
        Picker("themepicker-narrow", PickerKind.Theme, () => shell.ThemeGallery, 400);
        Picker("section-discover", PickerKind.Section(ControlCenterSection.Discover), () => new SectionPanelModel(shell.EnsureControlCenter()), 400);
        Shoot("toolbox", () =>
        {
            foreach (string key in new[] { "julia-morph", "grid" }) shell.Toolbox.AddShortcut(shell.ActionOf(key)!);
            var panels = new PickerPanels(new Window(), new RenderOverlay(), () => null, () => null, () => null);
            return new Window { Content = new ToolboxView(shell, panels), Width = 80, Height = 620 };
        });
        Shoot("camerapath", () => new CameraPathEditorWindow { DataContext = new CameraPathEditorViewModel(new CameraPathEditorContext()) });
        Shoot("zoompath", () => new ZoomPathEditorWindow { DataContext = new ZoomPathEditorViewModel(new ZoomPathEditorContext()) });
        Shoot("minimap", () => new MiniMapWindow { DataContext = shell.MiniMap });
        Shoot("minidepth", () => new MiniDepthWindow());
        Shoot("postfx", () => new PostFxHudWindow { DataContext = shell.FloatingMenu });
        Shoot("statuspanel", () => new StatusPanelWindow { DataContext = shell });
        Shoot("toolbarpanel", () => new ToolbarWindow { DataContext = shell });
        Shoot("rayinset", () => new BilliardRayInsetWindow());
        Shoot("asciifx", () => AsciiFxPanelView.CreateWindow(shell.FxPanel));
        Shoot("asciifx-wide", () => { var w = AsciiFxPanelView.CreateWindow(shell.FxPanel); w.Width = 760; return w; });
        Shoot("palettebuilder", () => new global::PaletteBuilder.Views.MainWindow());
        Shoot("palettebuilder-inspector", () => new global::PaletteBuilder.Views.InspectorWindow());
        Shoot("palettebuilder-contrast", () =>
        {
            var w = new global::PaletteBuilder.Views.InspectorWindow();
            w.Populate([(0, 0, 0), (0x20, 0x50, 0xA0), (0x80, 0x80, 0x80), (0xFF, 0xCC, 0), (0xFF, 0xFF, 0xFF)]);
            w.FindControl<TabItem>("ContrastTab")!.IsSelected = true;
            return w;
        });
    }

    private static Control Themed(Control c) { FracturingFog.UI.Avalonia.Themes.RedesignTheme.Apply(c); return c; }

    /// <summary>Loads what the forms share, in a fixed order. Otherwise a form would look different
    /// depending on which ones were drawn before it: the theme list and the example equations are
    /// loaded on first use, and the font that stands in for a symbol depends on the symbols before.</summary>
    private static void WarmUp(ShellViewModel shell)
    {
        shell.ThemeGallery.Open();
        _ = shell.Main.TypePicker;
        shell.RefreshQuickSwitch();
        _ = new UserBulbViewModel(new FractalParameters());
        var symbols = new System.Text.StringBuilder();
        foreach (var (from, to) in new[] { (0x2190, 0x21FF), (0x2300, 0x23FF), (0x2460, 0x27BF), (0x2900, 0x297F), (0x2B00, 0x2BFF), (0x1F300, 0x1F6FF) })
            for (int c = from; c <= to; c++) symbols.Append(char.ConvertFromUtf32(c));
        var panel = new StackPanel();
        // A family in use is asked for symbols before the rest of the system.
        foreach (string family in new[] { "Consolas", "Cascadia Mono", "Cascadia Code", "Courier New", "Segoe UI", "Segoe UI Symbol", "Segoe UI Emoji" })
            foreach (var weight in new[] { FontWeight.Normal, FontWeight.SemiBold, FontWeight.Bold })
                panel.Children.Add(new TextBlock { Text = "Text", FontFamily = new FontFamily(family), FontWeight = weight });
        foreach (var weight in new[] { FontWeight.Normal, FontWeight.SemiBold, FontWeight.Bold })
            panel.Children.Add(new TextBlock { Text = symbols.ToString(), FontWeight = weight, TextWrapping = TextWrapping.Wrap });
        var w = new Window { Content = panel, Width = 800, Height = 600 };
        w.Show();
        Pump(3);
        w.Close();
        Pump(1);
    }

    /// <summary>Views of the app that no form above contains, so gaps are known.</summary>
    public IEnumerable<string> ViewsNotDrawn() =>
        typeof(ControlCenterView).Assembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("FracturingFog.UI.Avalonia.Views", StringComparison.Ordinal) == true
                     && !t.IsAbstract && (t.IsSubclassOf(typeof(UserControl)) || t.IsSubclassOf(typeof(Window))) && !_seen.Contains(t))
            .Select(t => t.Name).Order();

    /// <summary>As it lies on the picture or in its own window.</summary>
    private void Picker(string name, PickerKind kind, Func<object?> vm, double w) =>
        Shoot(name, () => new Window { Content = new PickerFrame(kind.Title, kind.Page()), Width = w, Height = kind.Full.Height, DataContext = vm() });

    private void Panel(string name, Func<Control> view, Func<object?> vm, double w = 1000, double h = 760) =>
        Shoot(name, () => new PanelHostWindow(view(), new PanelHostOptions(name, Width: w, Height: h, SizeToContentHeight: false,
            CanResize: true, Background: new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x16)))) { DataContext = vm() });

    private static void Pump(int n)
    {
        for (int i = 0; i < n; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    }

    private void Shoot(string name, Func<Window> make)
    {
        if (only != null && !name.Contains(only, StringComparison.OrdinalIgnoreCase)) return;
        Window? w = null;
        try
        {
            w = make();
            w.Show();
            Pump(6);
            // The Control Center's side bar slides shut on a narrow window and the arrow of a folding
            // section turns: both take real time, so wait for the end.
            if (w.GetVisualDescendants().Any(v => v is Expander or SplitView { IsPaneOpen: false })) { Thread.Sleep(400); Pump(3); }
            if (HideMachine(w)) Pump(3);
            if (folder != null) w.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
            Forms[name] = Measure(w);
            FindUnnamed(name, w);
            foreach (var v in w.GetVisualDescendants()) _seen.Add(v.GetType());
            _seen.Add(w.GetType());
        }
        catch (Exception e)
        {
            e = e.InnerException ?? e;
            Failures.Add($"{name}: {e.GetType().Name} {e.Message.Split('\n')[0]}");
        }
        finally { w?.Close(); Pump(1); }
    }

    private string Clean(string s)
    {
        foreach (var (path, label) in hide) s = s.Replace(path, label, StringComparison.OrdinalIgnoreCase);
        return Memory().Replace(s, m => $"{m.Groups[1].Value}(memory)");
    }

    // Look-ahead cache in the settings: "0 = automatic: 3,992 MB ..." and "Holds 504 frames at 1920x1080 (8.4 s".
    [GeneratedRegex(@"(automatic: |Holds )[\d.,\u00A0\u202F]+(?= MB| frames)|(?<=1920x1080 \()[\d.,]+(?= s)")]
    private static partial Regex Memory();

    private bool HideMachine(Window w)
    {
        bool any = false;
        foreach (var v in w.GetVisualDescendants().ToList())
        {
            if (v is TextBlock { Text: { } t } tb && Clean(t) is var c && c != t) { tb.SetCurrentValue(TextBlock.TextProperty, c); any = true; }
            if (v is TextBox { Text: { } u } box && Clean(u) is var d && d != u) { box.SetCurrentValue(TextBox.TextProperty, d); any = true; }
        }
        return any;
    }

    /// <summary>Buttons and help targets that a screen reader has no words for, with the form they are in (#2516).</summary>
    public List<string> Unnamed { get; } = [];
    private readonly HashSet<string> _unnamed = [];

    private void FindUnnamed(string form, Window w)
    {
        foreach (var c in w.GetVisualDescendants().OfType<Control>())
        {
            bool help = !string.IsNullOrWhiteSpace(UI.Avalonia.Controls.Help.GetTopic(c));
            if (!c.IsEffectivelyVisible || !(c is Button or global::Avalonia.Controls.Primitives.ToggleButton && c.TemplatedParent == null || help)) continue;
            string name = global::Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(c).GetName() ?? "";
            if (name.Any(char.IsLetterOrDigit)) continue;
            string text = string.Join(' ', c.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).Take(4));
            string tip = (ToolTip.GetTip(c) as string ?? "").Split('\n')[0];
            string line = $"{c.GetType().Name}#{c.Name} topic={UI.Avalonia.Controls.Help.GetTopic(c)} says=\"{name}\" text=\"{text}\" tip=\"{tip}\"";
            if (_unnamed.Add(line)) Unnamed.Add(form + "  " + line);
        }
    }

    /// <summary>Every visible control the views themselves made. Parts of a control's template are left
    /// out: they follow from it. Plain panels count only when they have a name.</summary>
    private static List<ControlBox> Measure(Window w)
    {
        var list = new List<ControlBox>();
        var count = new Dictionary<string, int>();
        foreach (var c in w.GetVisualDescendants().OfType<Control>())
        {
            if (c.TemplatedParent != null || !c.IsEffectivelyVisible) continue;
            if (c is not (TemplatedControl or TextBlock) && string.IsNullOrEmpty(c.Name)) continue;
            var at = c.TranslatePoint(default, w) ?? default;
            string text = c is TextBlock own ? own.Text ?? ""
                : c is UserControl or ScrollViewer or ItemsControl ? ""
                : c.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(x => x.IsEffectivelyVisible && !string.IsNullOrEmpty(x.Text))?.Text ?? "";
            text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Replace('|', '/');
            if (text.Length > 40) text = text[..40] + "..";
            string key = c.GetType().Name + (string.IsNullOrEmpty(c.Name) ? "" : "#" + c.Name) + (text.Length > 0 ? $" \"{text}\"" : "");
            int n = count[key] = count.GetValueOrDefault(key) + 1;
            if (n > 1) key += $" [{n}]";
            list.Add(new ControlBox(key, at.X, at.Y, c.Bounds.Width, c.Bounds.Height));
        }
        return list;
    }
}
