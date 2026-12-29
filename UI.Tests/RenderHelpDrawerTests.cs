// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

using FracturingFog.Help;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2475: the help drawer on the main window's picture.</summary>
public class RenderHelpDrawerTests
{
    private sealed class Main : IDisposable
    {
        public readonly Border Sponge = new() { Background = Brushes.Transparent, Focusable = true };
        public readonly RenderOverlay Overlay = new() { Usable = true };
        public readonly Window Window;
        public readonly RenderHelpDrawer Drawer;
        public bool CentreOpen;

        public Main()
        {
            Window = new Window { Width = 1000, Height = 600, WindowDecorations = WindowDecorations.None, Content = new Panel { Children = { Sponge, Overlay } } };
            Overlay.KeyboardFree += (_, _) => Sponge.Focus();
            HelpDrawer.InMain = Drawer = new RenderHelpDrawer(Window, Overlay) { HelpCentreOpen = () => CentreOpen };
            Window.Show();
            Sponge.Focus();
            Ui.Pump();
        }

        public void Help(string topic) { HelpDrawer.Show(Window, About(topic, Window)); Ui.Pump(); }

        public HelpDrawerView? Page => Window.GetVisualDescendants().OfType<HelpDrawerView>().SingleOrDefault(v => v.IsEffectivelyVisible);
        public HelpDrawerViewModel Vm => (HelpDrawerViewModel)Page!.DataContext!;
        public Border Grip => Window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "HelpDrawerGrip");
        public Point At(Visual v) => v.TranslatePoint(new Point(v.Bounds.Width / 2, v.Bounds.Height / 2), Window)!.Value;
        public void Click(Point p) { Window.MouseMove(p); Window.MouseDown(p, MouseButton.Left); Window.MouseUp(p, MouseButton.Left); Ui.Pump(); }

        public void Dispose() { HelpDrawer.Close(); HelpDrawer.InMain = null; Window.Close(); }
    }

    private static HelpContextInfo About(string topic, Window on)
    {
        var target = ContextHelpService.Resolve(topic)!;
        return new HelpContextInfo(on, null, null, new HelpResolution(target, HelpResolveStep.Topic, 0), target.Title, "", []);
    }

    [Fact]
    public void It_Opens_At_The_Right_And_Leaves_The_Keyboard_With_The_Picture() => Ui.Run(() =>
    {
        using var m = new Main();
        m.Help("toolbar");
        Assert.True(m.Drawer.IsShown && !m.Drawer.HasKeyboard && m.Sponge.IsFocused);
        Assert.Same(m.Window, HelpDrawer.Owner);
        Assert.Equal(1000, m.Page!.TranslatePoint(new Point(m.Page.Bounds.Width, 0), m.Window)!.Value.X, 1);
        Assert.Same(m.Sponge, m.Window.InputHitTest(new Point(300, 300)));
        m.Help("help.centre");
        Assert.True(m.Vm.CanGoBack);

        // Its buttons and its page keep the keyboard, and × gives it back.
        var head = m.Page.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("head")).ToArray();
        int wheel = 0;
        m.Sponge.PointerWheelChanged += (_, _) => wheel++;
        m.Window.MouseWheel(m.At(m.Page), new Vector(0, -1));
        m.Click(m.At(head[2]));
        Assert.True(m.Vm.IsPinned && m.Drawer.HasKeyboard);
        m.Click(m.At(head[3]));
        Assert.Null(m.Page);
        Assert.Equal(0, wheel);
        Assert.True(m.Sponge.IsFocused, $"focused: {m.Window.FocusManager?.GetFocusedElement()}");
        Assert.Null(HelpDrawer.Owner);
        m.Help("toolbar");
        Assert.True(m.Vm.IsPinned);                       // Pin carries over
        Assert.True(m.Drawer.OnEscape());
        Assert.False(m.Drawer.OnEscape());
        Assert.Null(m.Page);
    });

    [Fact]
    public void Its_Edge_Is_Dragged_Within_Bounds_And_Remembered() => Ui.Run(() =>
    {
        using var m = new Main();
        m.Help("toolbar");
        double Drag(double by)
        {
            var p = m.At(m.Grip);
            m.Window.MouseMove(p); m.Window.MouseDown(p, MouseButton.Left);
            for (int i = 1; i <= 4; i++) m.Window.MouseMove(p + new Vector(by * i / 4, 0), RawInputModifiers.LeftMouseButton);
            m.Window.MouseUp(p + new Vector(by, 0), MouseButton.Left);
            Ui.Pump();
            return ((Control)m.Grip.Parent!).Bounds.Width;
        }
        Assert.Equal(500, Drag(-60), 1);
        Assert.Equal(500, UiScaleStore.LoadPrefs().HelpDrawerWidth, 1);
        Assert.Equal(1000 - RenderOverlay.SideLeaves, Drag(-700), 1);
        Assert.Equal(RenderOverlay.SideMinWidth, Drag(900), 1);
        Drag(-80);
        HelpDrawer.Close();
        m.Help("toolbar");
        Assert.Equal(400, ((Control)m.Grip.Parent!).Bounds.Width, 1);
        UiScaleStore.SavePrefs(new UiScalePrefs());
    });

    [Fact]
    public void Other_Controls_Make_Room_And_Without_Room_It_Waits() => Ui.Run(() =>
    {
        using var m = new Main();
        var layer = new RenderLayer { Controls = new Border(), Over = new Border(), Needs = new Size(520, 100) };
        m.Overlay.Add(layer);
        m.Help("toolbar"); Ui.Pump();
        Assert.True(layer.IsShown);
        Assert.Equal(1000 - HelpDrawer.Width, layer.Controls.Bounds.Width, 1);
        Assert.Equal(1000, layer.Over!.Bounds.Width, 1);
        m.Window.Width = 900; Ui.Pump();
        Assert.False(layer.IsShown);                      // 460 left

        m.Page!.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyEnabled).Focus();
        Assert.True(m.Drawer.HasKeyboard);
        m.Overlay.Usable = false; Ui.Pump();              // Mini Mode, or the native window took over
        Assert.True(!m.Drawer.IsShown && !m.Drawer.CanShow && !m.Drawer.OnEscape() && m.Sponge.IsFocused);
        m.Overlay.Usable = true; Ui.Pump();
        Assert.True(m.Drawer.IsShown);
        m.Window.Width = 500; Ui.Pump();
        Assert.False(m.Drawer.IsShown);
        m.Window.Width = 900; Ui.Pump();
        Assert.True(m.Drawer.IsShown);
        m.CentreOpen = true;
        Assert.False(m.Drawer.CanShow);
    });

    /// <summary>One drawer at a time: help for a form takes it from the picture, and back.</summary>
    [Fact]
    public void It_Moves_Between_The_Picture_And_A_Form() => Ui.Run(() =>
    {
        using var m = new Main();
        var form = new Window { Width = 400, Height = 300 };
        form.Show(m.Window);
        m.Help("toolbar");
        HelpDrawer.Show(form, About("help.centre", form)); Ui.Pump();
        Assert.Null(m.Page);
        Assert.Same(form, HelpDrawer.Owner);
        m.Help("toolbar");
        Assert.NotNull(m.Page);
        Assert.DoesNotContain(form.OwnedWindows, w => w.IsVisible);
        Assert.Same(m.Window, HelpDrawer.Owner);
        form.Close(); Ui.Pump();
        Assert.True(m.Drawer.IsShown);
    });
}
