// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;

using FracturingFog.Hosting;
using FracturingFog.Input;
using FracturingFog.Inspector;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.UI.Avalonia.Views.ControlCenterSections;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2460: dragging a panel slowly over a width where its layout changes. The layout changes
/// once, stays, and depends on the width alone, not on the side it was reached from.</summary>
public class PanelWidthTests
{
    internal sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] b, int w, int h) { }
        public void Render() { }
        public void Resize(int w, int h) { }
        public string RendererDescription => "none";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private static T Part<T>(Visual root, string name) where T : Control
        => root.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    // The panel, and what tells its layouts apart.
    private static (Control View, object Vm, Func<Visual, object> Layout) Make(string panel, ShellViewModel shell)
    {
        ControlCenterViewModel Cc() { var cc = shell.EnsureControlCenter(); cc.SelectedSection = ControlCenterSection.Home; return cc; }
        FractalParamsViewModel Params(FractalType t) => new(t, new FractalParameters());
        static Control Themed(Control c) { RedesignTheme.Apply(c); return c; }
        return panel switch
        {
            "home picture" => (Themed(new HomeSectionView()), Cc(), v => Grid.GetColumn(Part<Grid>(v, "NowRows"))),
            "home tiles" => (Themed(new HomeSectionView()), Cc(), v => Part<UniformGrid>(v, "Tiles").Columns),
            "home cards" => (Themed(new HomeSectionView()), Cc(), v => (Grid.GetColumn(Part<Border>(v, "WorkspaceCard")), Part<Grid>(v, "TopRow").ColumnDefinitions.Count)),
            // As in its own window: the host scrolls, and the wide layout fills its height.
            "command" => (new ScrollViewer { Content = Themed(new CommandSectionView()) }, Cc(),
                v => (Part<Grid>(v, "CommandGrid").ColumnDefinitions.Count, double.IsNaN(v.GetVisualDescendants().OfType<CommandSectionView>().Single().Height))),
            "rail" => (new ControlCenterView(), Cc(), v => (Part<SplitView>(v, "Split").IsPaneOpen, Part<TextBlock>(v, "RailTitle").IsVisible)),
            "math plane" => (Themed(new MathPlanePanel()), shell.MathPlane, v => (Part<Border>(v, "TabBar").IsVisible, Part<Grid>(v, "Switcher").IsVisible)),
            "math plane 3d" => (Themed(new MathPlane3DPanel()), shell.MathPlane3D, v => (Part<Border>(v, "TabBar").IsVisible, Part<Grid>(v, "Switcher").IsVisible)),
            "inspector" => (new LightingFxDialog(), Params(FractalType.Mandelbulb), v => v.GetVisualDescendants().OfType<InspectorView>().Single().IsCompact),
            "dial card" => (new LightingFxDialog(), Params(FractalType.Mandelbulb),
                v => Grid.GetColumn(v.GetVisualDescendants().OfType<StackPanel>().First(p => p.Classes.Contains("dialRows")))),
            "header bar" => (new LightingFxDialog(), Params(FractalType.Mandelbulb), v =>
            {
                var bar = v.GetVisualDescendants().OfType<FlexPanel>().First(p => p.FindAncestorOfType<Border>() is { } b && b.Classes.Contains("topbar"));
                return bar.Children[1].Bounds.Y >= bar.Children[0].Bounds.Bottom;
            }),
            "chips" => (Themed(new Border { Child = new SegChoice { ItemsText = "Linear|Smoothstep|Cubic|Cosine|Step", SelectedIndex = 1 } }), new object(),
                v => v.GetVisualDescendants().OfType<RadioButton>().Select(b => b.TranslatePoint(default, v)!.Value.Y).Distinct().Count()),
            // #2513: the gallery of the fields and the settings beside it.
            "julibrot fields" => (new ScrollViewer { Content = Themed(new FracturingFog.UI.Avalonia.Views.ParamForms.SpecialForm()) }, Params(FractalType.JulibrotPair),
                v => (Grid.GetColumn(Part<StackPanel>(v, "FieldSettings")), Part<Grid>(v, "FieldGrid").ColumnDefinitions.Count)),
            _ => throw new ArgumentException(panel),
        };
    }

    // Every control of the panel's own, with its place.
    private static List<string> Places(Visual v) => v.GetVisualDescendants().OfType<Control>()
        .Where(c => c.IsEffectivelyVisible && c.TemplatedParent == null && (c.Name != null || c is Button or TextBlock))
        .Select(c => $"{c.GetType().Name} {c.Name} {c.TranslatePoint(default, v)} {c.Bounds.Size}").ToList();

    [Theory]
    [InlineData("home picture", 560)]
    [InlineData("home tiles", 600)]
    [InlineData("home picture", 820)]
    [InlineData("home cards", 820)]
    [InlineData("home picture", 914)]
    [InlineData("home tiles", 980)]
    [InlineData("command", 980)]
    [InlineData("rail", 720)]
    [InlineData("julibrot fields", 890)]
    [InlineData("math plane", 560)]
    [InlineData("math plane 3d", 560)]
    [InlineData("inspector", InspectorView.CompactBelow)]
    [InlineData("dial card", 0)]
    [InlineData("header bar", 0)]
    [InlineData("chips", 0)]
    public void Dragging_slowly_over_a_border_changes_the_layout_once_and_for_good(string panel, double border) => Ui.Run(() =>
    {
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.5, Zoom = 1 };
        using var host = new FractalRenderHost(new NullRenderer(), vs, 64, 36, ColorPalette.BuiltIns[0]);
        var shell = new ShellViewModel(host, new FractalInputController(vs), new HostColorThemeService(host), new HostHelpContentProvider());
        var (view, vm, layout) = Make(panel, shell);
        var w = view as Window ?? new Window { Content = view };
        (w.Height, w.DataContext, w.SizeToContent) = (800, vm, SizeToContent.Manual);
        w.MinWidth = 0;

        object At(double width) { w.Width = width; Ui.Pump(); return layout(w); }
        w.Width = 1400;
        w.Show();
        Ui.Pump();
        // The inspector opens the section it showed last, in another test maybe.
        w.GetVisualDescendants().OfType<InspectorView>().FirstOrDefault()?.RestorePanel(InspectorSchemas.LightingFx[0].Key, 0);
        if (border == 0)
        {
            // Where the contents decide: look for the border.
            double lo = 300, hi = 1400;
            if (panel != "chips") lo = InspectorView.CompactBelow;
            if (panel == "dial card") hi = 1200;   // wider, the inspector puts two cards side by side
            object wideThere = At(hi);
            Assert.NotEqual(wideThere, At(lo));
            while (hi - lo > 1) { double mid = Math.Floor((lo + hi) / 2); if (Equals(At(mid), wideThere)) hi = mid; else lo = mid; }
            border = hi;
        }

        object narrow = At(border - 3), wide = At(border + 3);
        Assert.NotEqual(narrow, wide);
        var up = new Dictionary<double, List<string>>();
        for (int round = 0; round < 2; round++)
        {
            int changes = 0;
            object last = At(border - 3);
            Assert.Equal(narrow, last);
            // Whole pixels: a window has no others, and Avalonia rounds a panel to them.
            for (double x = border - 3; x <= border + 3; x++)
            {
                object now = At(x);
                if (!Equals(now, last)) changes++;
                last = now;
                var places = Places(w);
                // Nothing goes on moving once the width stands still (the rail slides for a moment).
                if (panel == "rail") { Thread.Sleep(250); Ui.Pump(); places = Places(w); }
                int passes = 0;
                void Count(object? s, EventArgs e) => passes++;
                w.LayoutUpdated += Count;
                Ui.Pump();
                w.LayoutUpdated -= Count;
                Assert.Equal((x, 0), (x, passes));
                Assert.Equal(places, Places(w));
                up[x] = places;
            }
            Assert.Equal((1, wide), (changes, last));
            for (double x = border + 3; x >= border - 3; x--)
            {
                object now = At(x);
                if (!Equals(now, last)) changes++;
                last = now;
                if (panel == "rail") { Thread.Sleep(250); Ui.Pump(); }
                Assert.True(up[x].SequenceEqual(Places(w)), $"At {x} going down: {now}, view {((Control)w.Content!).Bounds.Width}, first difference {up[x].Zip(Places(w)).FirstOrDefault(p => p.First != p.Second)}");
            }
            Assert.Equal((2, narrow), (changes, last));
        }
        w.Close();
    });

    [Theory]
    [InlineData(560)]
    [InlineData(979)]
    [InlineData(980)]
    [InlineData(1400)]
    public void The_fields_of_the_command_flags_stay_inside_their_list(double width) => Ui.Run(() =>
    {
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.5, Zoom = 1 };
        using var host = new FractalRenderHost(new NullRenderer(), vs, 64, 36, ColorPalette.BuiltIns[0]);
        var shell = new ShellViewModel(host, new FractalInputController(vs), new HostColorThemeService(host), new HostHelpContentProvider());
        var (view, vm, _) = Make("command", shell);
        var w = new Window { Content = view, DataContext = vm, Width = width, Height = 800 };
        w.Show();
        Ui.Pump();
        var list = Part<ScrollViewer>(w, "FlagScroll");
        var fields = list.GetVisualDescendants().OfType<Control>().Where(c => c is TextBox or ComboBox && c.TemplatedParent == null && c.IsEffectivelyVisible).ToList();
        Assert.True(fields.Count > 20, $"{fields.Count} fields");
        foreach (var f in fields)
        {
            double right = f.TranslatePoint(new Point(f.Bounds.Width, 0), list)!.Value.X;
            Assert.True(right <= list.Bounds.Width + 0.5 && f.Bounds.Width >= 64, $"field {f.Bounds.Width:0} wide ends at {right:0} of {list.Bounds.Width:0}");
        }
        w.Close();
    });
}
