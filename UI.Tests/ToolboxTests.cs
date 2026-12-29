// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

using FracturingFog.Hosting;
using FracturingFog.Input;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.UI.Avalonia.Views.ControlCenterSections;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2480: the toolbox on the picture and in a window of its own.</summary>
public class ToolboxTests
{
    private static readonly string SavedFile = Path.Combine(FracturingFog.Abstractions.AppDataPaths.Root, "toolbox.json");

    private sealed class Main : IDisposable
    {
        public readonly Border Sponge = new() { Background = Brushes.Transparent, Focusable = true };
        public readonly RenderOverlay Overlay = new() { Usable = true };
        public readonly Window Window;
        public readonly FractalRenderHost Host;
        public readonly ShellViewModel Shell;
        public readonly PickerPanels Panels;
        public readonly ToolboxHost Box;

        // The picture is 1200 x 800.
        public Main(bool forget = true, FractalType type = FractalType.Mandelbrot)
        {
            if (forget) { File.Delete(SavedFile); File.Delete(Path.Combine(Path.GetDirectoryName(SavedFile)!, "picker-places.json")); PickerPlaces.Reload(); }
            var vs = new FractalViewState { FractalType = type, CenterX = -0.5, Zoom = 1 };
            Host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), vs, 64, 36, ColorPalette.BuiltIns[0]);
            Shell = new ShellViewModel(Host, new FractalInputController(vs), new HostColorThemeService(Host), new HostHelpContentProvider());
            Shell.Main.SetFractalTypeSilent(type);
            Window = new Window { Width = 1200, Height = 800, WindowDecorations = WindowDecorations.None, Content = new Panel { Children = { Sponge, Overlay } } };
            Overlay.KeyboardFree += (_, _) => Sponge.Focus();
            Panels = new PickerPanels(Window, Overlay, () => null, () => null, () => null, () => new SectionPanelModel(Shell.EnsureControlCenter()));
            Box = new ToolboxHost(Shell, Panels, Window, Overlay) { Allowed = true };
            Window.Show();
            Window.Position = new PixelPoint(300, 200);
            Shell.Toolbox.IsVisible = true;
            Sponge.Focus();
            Ui.Pump();
        }

        public Rect Placed(Control c) => new(c.TranslatePoint(default, Overlay)!.Value, c.Bounds.Size);
        public Button Icon(string name) => Box.View.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);

        public void Click(Visual v, MouseButton button = MouseButton.Left)
        {
            var w = TopLevel.GetTopLevel(v)!;
            var p = v.TranslatePoint(new Point(v.Bounds.Width / 2, v.Bounds.Height / 2), w)!.Value;
            w.MouseMove(p); w.MouseDown(p, button); w.MouseUp(p, button);
            Ui.Pump();
        }

        public void Drag(Vector by)
        {
            var w = TopLevel.GetTopLevel(Box.View)!;
            var p = Box.View.Grip.TranslatePoint(new Point(10, 8), w)!.Value;
            w.MouseMove(p); w.MouseDown(p, MouseButton.Left);
            for (int i = 1; i <= 5; i++) w.MouseMove(p + by * i / 5, RawInputModifiers.LeftMouseButton);
            w.MouseUp(p + by, MouseButton.Left);
            Ui.Pump();
        }

        public void Dispose() { Box.Dispose(); Panels.Dispose(); Window.Close(); Host.Dispose(); Ui.Pump(); }
    }

    private static ControlCenterNavItem Nav(ControlCenterSection s) => ControlCenterViewModel.AllSections.Single(n => n.Section == s);
    private static IEnumerable<MenuItem> All(ItemCollection items) => items.OfType<MenuItem>().SelectMany(i => All(i.Items).Prepend(i));
    private static MenuItem Item(MenuFlyout menu, string title) => All(menu.Items).Single(i => i.Header as string == title);

    [Fact]
    public void It_Has_The_Sections_And_Their_Actions() => Ui.Run(() =>
    {
        using var m = new Main();
        Assert.Equal(ControlCenterViewModel.AllSections.Select(s => "Toolbox" + s.Section),
            m.Box.View.GetVisualDescendants().OfType<Button>().Select(b => b.Name).Where(n => n != "ToolboxFold" && n != "ToolboxAdd"));
        Assert.All(m.Box.View.GetVisualDescendants().OfType<Button>(), b => Assert.True(m.Placed(b).Bottom <= 800 && b.Bounds.Width > 0));

        var keys = m.Shell.Actions.Select(a => a.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        foreach (var s in ControlCenterViewModel.AllSections)
        {
            var menu = m.Box.View.SectionMenu(s);
            Assert.Equal(m.Shell.Actions.Where(a => a.Section == s.Section).Select(a => a.Title).Order(),
                All(menu.Items).Where(i => i.Items.Count == 0).Select(i => i.Header as string).Where(h => h != null && h != "Pop out as window" && h != $"Open {s.Label} panel").Order());
            Assert.NotNull(Item(menu, $"Open {s.Label} panel"));
        }
        // The same list behind Quick Switch.
        m.Shell.RefreshQuickSwitch();
        ((System.Windows.Input.ICommand)m.Shell.QuickSwitch.SelectChipCommand).Execute(m.Shell.QuickSwitch.Chips.Single(c => c.Chip.Label == "Commands"));
        var quick = m.Shell.QuickSwitch.Rows.Where(r => r.Entry != null).Select(r => r.Entry!.Key["qs:cmd:".Length..]).ToList();
        Assert.Equal(m.Shell.Actions.Where(a => a.InQuickSwitch).Select(a => a.Key).Order(), quick.Order());
        Assert.Equal(["reset", "record", "render"], quick.Take(3));
    });

    [Fact]
    public void What_The_Type_Cannot_Do_Is_Dimmed() => Ui.Run(() =>
    {
        using (var m = new Main())
        {
            var menu = m.Box.View.SectionMenu(Nav(ControlCenterSection.Discover));
            Assert.True(Item(menu, "Zoom to minibrot").IsEnabled && Item(menu, "Descend").IsEnabled && !Item(menu, "Critical points").IsEnabled);
        }
        using (var m = new Main(type: FractalType.Mandelbulb))
        {
            var menu = m.Box.View.SectionMenu(Nav(ControlCenterSection.Discover));
            Assert.True(!Item(menu, "Zoom to minibrot").IsEnabled && !Item(menu, "Descend").IsEnabled && !Item(menu, "Heatmap").IsEnabled);
            m.Shell.Toolbox.AddShortcut(m.Shell.ActionOf("minibrot")!);
            Ui.Pump();
            Assert.True(m.Icon("Shortcut-minibrot").Opacity < 0.5);
            m.Click(m.Icon("Shortcut-minibrot"));            // nothing happens
        }
    });

    [Fact]
    public void A_Menu_Runs_And_Gives_The_Keyboard_Back() => Ui.Run(() =>
    {
        using (var m = new Main())
        {
            Assert.False(m.Shell.FloatingMenu.ShowGrid);
            m.Click(m.Icon("ToolboxCapture"));
            var item = Popups(m).OfType<MenuItem>().Single(i => i.Header as string == "Watermark");
            bool before = m.Shell.Main.ShowWatermark;
            m.Click(item);
            Assert.Equal(!before, m.Shell.Main.ShowWatermark);
            Assert.True(m.Sponge.IsFocused);

            m.Click(m.Icon("ToolboxCapture"));
            m.Click(Popups(m).OfType<MenuItem>().Single(i => i.Header as string == "Watermark"), MouseButton.Right);
            Assert.Equal(!before, m.Shell.Main.ShowWatermark);
            Assert.Empty(Popups(m).OfType<MenuItem>());
            Assert.Equal(["watermark"], m.Shell.Toolbox.Shortcuts.Select(a => a.Key));
            m.Click(m.Icon("Shortcut-watermark"));
            Assert.Equal(before, m.Shell.Main.ShowWatermark);
            Assert.True(m.Sponge.IsFocused);
            m.Shell.Toolbox.AddShortcut(m.Shell.ActionOf("grid")!);
        }
        using (var m = new Main(forget: false))              // another run of the program
        {
            Assert.Equal(["watermark", "grid"], m.Shell.Toolbox.Shortcuts.Select(a => a.Key));
            m.Click(m.Icon("Shortcut-grid"));
            Assert.True(m.Shell.FloatingMenu.ShowGrid);
            Assert.DoesNotContain(All(m.Box.View.AddMenu().Items), i => i.Header as string == "Grid");
            m.Click(m.Icon("Shortcut-watermark"), MouseButton.Right);
            m.Click(Popups(m).OfType<MenuItem>().Single(i => i.Header as string == "Remove from the toolbox"));
            Assert.Equal(["grid"], m.Shell.Toolbox.Shortcuts.Select(a => a.Key));
        }
    });

    // The items on the screen.
    private static IEnumerable<Visual> Popups(Main m)
        => m.Box.View.OpenMenus.SelectMany(f => All(f.Items)).Where(i => i.IsAttachedToVisualTree());

    [Fact]
    public void It_Is_Moved_Snaps_Folds_And_Stays_At_Its_Edge() => Ui.Run(() =>
    {
        using (var m = new Main())
        {
            Assert.Equal(new Point(12, 12), m.Placed(m.Box.View).Position);
            m.Drag(new Vector(200, 60));
            Assert.Equal(new Point(212, 72), m.Placed(m.Box.View).Position);
            m.Drag(new Vector(-190, -55));                   // near the corner
            Assert.Equal(new Point(12, 12), m.Placed(m.Box.View).Position);
            m.Drag(new Vector(2000, 40));
            Assert.Equal(1200 - 12, m.Placed(m.Box.View).Right, 1.0);
            Assert.True(m.Sponge.IsFocused);
            m.Window.Width = 1000; Ui.Pump();
            Assert.Equal(1000 - 12, m.Placed(m.Box.View).Right, 1.0);
            double y = m.Placed(m.Box.View).Y;
            m.Click(m.Icon("ToolboxFold"));
            Assert.True(m.Placed(m.Box.View).Height < 60);
            Assert.Equal((1000d - 12, y), (m.Placed(m.Box.View).Right, m.Placed(m.Box.View).Y));
        }
        using (var m = new Main(forget: false))
        {
            Assert.True(m.Shell.Toolbox.IsFolded);
            Assert.Equal(1200 - 12, m.Placed(m.Box.View).Right, 1.0);
            m.Click(m.Icon("ToolboxFold"));
            m.Window.Height = 320; Ui.Pump(); Ui.Pump();     // two columns
            var r = m.Placed(m.Box.View);
            Assert.True(r.Width > 80 && r.Bottom <= 320 && r.Y >= 0, r.ToString());
            Assert.All(m.Box.View.GetVisualDescendants().OfType<Button>(), b => Assert.True(m.Placed(b).Bottom <= 320));
        }
    });

    [Fact]
    public void With_The_Native_Window_It_Goes_Along_In_Its_Own() => Ui.Run(() =>
    {
        using var m = new Main();
        m.Overlay.Usable = false; Ui.Pump();
        var w = m.Box.Window!;
        Assert.True(w.IsVisible && w.Owner == m.Window);
        Assert.Equal(new PixelPoint(312, 212), w.Position);
        m.Window.Position = new PixelPoint(400, 250); Ui.Pump();
        Assert.Equal(new PixelPoint(412, 262), w.Position);
        m.Overlay.Usable = true; Ui.Pump();
        Assert.True(m.Box.Window == null && !w.IsVisible && m.Box.View.Parent == m.Overlay.Floats);
        m.Box.Allowed = false; Ui.Pump();                    // Mini Mode
        Assert.False(m.Box.IsShown);
        m.Box.Allowed = true; Ui.Pump();
        Assert.True(m.Box.IsShown);
        m.Shell.ActionOf("toolbox")!.Command.Run(); Ui.Pump();
        Assert.False(m.Box.IsShown);
    });

    [Fact]
    public void A_Section_Opens_Beside_It() => Ui.Run(() =>
    {
        using var m = new Main();
        var menu = m.Box.View.SectionMenu(Nav(ControlCenterSection.Discover));
        Item(menu, "Open Discover panel").RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Ui.Pump();
        var h = m.Panels.Section(ControlCenterSection.Discover);
        Assert.True(h.OnPicture && h.IsPinned && m.Panels.IsSectionOpen(ControlCenterSection.Discover));
        var (box, panel) = (m.Placed(m.Box.View), m.Placed(h.Frame!));
        Assert.Equal((box.Right + 8, 400, 12), (panel.X, panel.Width, panel.Y));
        var view = h.Frame!.GetVisualDescendants().OfType<DiscoverSectionView>().Single();
        Assert.Same(m.Shell.ControlCenter, view.DataContext);
        Assert.Equal(Brush.Parse("#C8C864").ToString(), m.Icon("ToolboxDiscover").Background!.ToString());
        m.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        m.Window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Ui.Pump();
        Assert.False(h.IsOpen);
        Assert.True(m.Sponge.IsFocused);
        Assert.Equal(Brushes.Transparent.ToString(), m.Icon("ToolboxDiscover").Background!.ToString());

        // At the right edge it opens on the other side.
        m.Drag(new Vector(2000, 0));
        m.Panels.Section(ControlCenterSection.Look).Open(m.Box.View); Ui.Pump();
        Assert.Equal(m.Placed(m.Box.View).X - 8, m.Placed(m.Panels.Section(ControlCenterSection.Look).Frame!).Right, 1.0);
    });

    [Theory]
    [InlineData("Zoom to minibrot", "ZM")]
    [InlineData("Julia morph", "JM")]
    [InlineData("Relief 3D…", "R3")]
    [InlineData("Lighting & FX…", "LF")]
    [InlineData("Grid", "Gr")]
    [InlineData("100 %", "10")]
    public void Initials(string title, string expected) => Assert.Equal(expected, ToolboxViewModel.Initials(title));
}
