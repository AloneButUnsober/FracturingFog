// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;

using FracturingFog.Hosting;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2472: controls that lie on the render window's picture.</summary>
public class RenderOverlayTests
{
    private static uint[] Shot(Window w, out int width)
    {
        using var bmp = w.CaptureRenderedFrame()!;
        width = bmp.PixelSize.Width;
        var px = new uint[bmp.PixelSize.Width * bmp.PixelSize.Height];
        var pin = GCHandle.Alloc(px, GCHandleType.Pinned);
        try { bmp.CopyPixels(new PixelRect(bmp.PixelSize), pin.AddrOfPinnedObject(), px.Length * 4, bmp.PixelSize.Width * 4); }
        finally { pin.Free(); }
        return px;
    }

    private static void Stripes(RenderSurfaceView s, int w, int h, uint a, uint b)
    {
        var px = new uint[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = (x & 1) == 0 ? a : b;
        s.Pictures.Write(px, w, h);
        s.Pictures.Hand(false);
        Ui.Pump(); Ui.Pump();
    }

    /// <summary>One-pixel stripes come out as an even grey behind the glass, follow the next picture, and
    /// stay sharp beside it and where the round corners leave the picture free.</summary>
    [Fact]
    public void The_Picture_Behind_Glass_Is_Blurred_And_Follows_The_Picture() => Ui.Run(() =>
    {
        Glass.Choose("auto");
        var surface = new RenderSurfaceView();
        var glass = new Glass { Width = 100, Height = 60, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var w = new Window { Width = 200, Height = 120, WindowDecorations = WindowDecorations.None, Content = new Panel { Children = { surface, glass } } };
        surface.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Composition, true));
        w.Show();
        Ui.Pump();
        try
        {
            static int R(uint p) => (int)(p >> 16 & 255);
            foreach (var (a, b) in new[] { (0xFFFFFFFFu, 0xFF000000u), (0xFF404040u, 0xFF000000u) })
            {
                Stripes(surface, 200, 120, a, b);
                var px = Shot(w, out int n);
                int In(int x) => R(px[60 * n + x]);
                Assert.True(Math.Abs(In(100) - In(101)) <= 3, $"behind the glass: {In(100)}, {In(101)}");
                Assert.InRange(In(100), R(a) / 2 * 0.25, R(a) / 2 * 0.55 + 20);
                Assert.Equal(R(a), R(px[60 * n + 20]) + R(px[60 * n + 21]));
                Assert.Equal(R(a), Math.Abs(R(px[31 * n + 50]) - R(px[31 * n + 51])));   // the corner outside the curve
            }
        }
        finally { w.Close(); }
    });

    // ── Math Studio's tools on the render window ────────────────────────

    /// <summary>A render window with an input area and an overlay as MainWindow has them, and a studio in its
    /// own window.</summary>
    private sealed class Studio : IDisposable
    {
        private sealed class Pictures(PictureMailbox box) : IFractalRenderer
        {
            PictureMailbox? IFractalRenderer.Pictures => box;
            public void UpdateTexture(uint[] b, int w, int h) { if (box.Wanted) box.Write(b, w, h); else box.Missed(); }
            public void Render() => box.Hand(false);
            public void Resize(int w, int h) { }
            public string RendererDescription => "test";
            public bool VSync { get; set; }
            public void Dispose() { }
        }

        public readonly Window Main;
        public readonly RenderSurfaceView Surface = new();
        public readonly Border Sponge = new() { Background = Brushes.Transparent, Focusable = true };
        public readonly RenderOverlay Overlay = new();
        public readonly RenderStage Stage;
        public readonly FractalRenderHost Host;
        public readonly ShellViewModel Shell;
        public readonly PanelHostWindow Window;
        public readonly DockedRenderFrame Frame;
        public readonly Control Panel;
        private bool _ending;

        public Studio(bool three)
        {
            RenderStage.PutAwayWhileDocked = false;
            Main = new Window { Width = 900, Height = 600, WindowDecorations = WindowDecorations.None, Content = new Panel { Children = { Surface, Sponge, Overlay } } };
            var vs = new FractalViewState { FractalType = three ? FractalType.MathPlane3D : FractalType.MathPlane };
            Host = new FractalRenderHost(new Pictures(Surface.Pictures), vs, 64, 36, ColorPalette.BuiltIns[0]);
            Surface.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Composition, true));
            Overlay.Usable = true;
            Overlay.KeyboardFree += (_, _) => Sponge.Focus();
            Stage = new RenderStage(Main, Surface) { Overlay = Overlay };
            var input = new FractalInputController(vs);
            Shell = new ShellViewModel(Host, input, new HostColorThemeService(Host), new HostHelpContentProvider());
            Main.Show();
            Panel = three ? new MathStudio3DView() : new MathStudioView();
            Frame = new DockedRenderFrame(Panel, Guid.NewGuid().ToString("N"), Host, input, () => Main);
            Window = new PanelHostWindow(Frame, new PanelHostOptions("Studio", Width: 700, Height: 800, MinWidth: 380, MinHeight: 300, SizeToContentHeight: false, CanResize: true, ShowInTaskbar: true))
            { DataContext = three ? Shell.MathPlane3D : Shell.MathPlane };
            Window.Closing += (_, e) => { if (!_ending) { e.Cancel = true; Window.Hide(); } };
            Window.Show(Main);
            Ui.Pump(); Ui.Pump();
        }

        public Control? Tools(Visual under) => under.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(c => c is MathPlaneToolStrip or MathPlane3DToolStrip && c.IsEffectivelyVisible);

        public bool RowInPanel => Panel is MathStudioView
            ? Window.GetVisualDescendants().OfType<MathPlanePanel>().Single().ShowToolRow
            : Window.GetVisualDescendants().OfType<MathPlane3DPanel>().Single().ShowToolRow;

        /// <summary>The tools are in exactly one place.</summary>
        public void AreOn(string where, string when)
        {
            Shell.MathPlane.RefreshForFrame(); Shell.MathPlane3D.RefreshForFrame();   // what a finished frame does
            Ui.Pump(); Ui.Pump();
            string now = (Tools(Main) != null ? "render " : "") + (Tools(Window) != null && Window.IsVisible ? (Frame.Mode == DockedRenderMode.Docked ? "docked " : "panel ") : "");
            Assert.True(now.Trim() == where, $"{when}: the tools are on '{now.Trim()}', not '{where}'");
        }

        public void Dispose() { _ending = true; Window.Close(); Shell.Dispose(); Main.Close(); Host.Dispose(); }
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public void The_Tools_Are_Where_The_Render_Is(bool three) => Ui.Run(() =>
    {
        using var s = new Studio(three);
        s.AreOn("render", "opened, floating");
        s.Frame.Dock();
        s.AreOn("docked", "docked");
        s.Frame.Float();
        s.AreOn("render", "floated");
        s.Overlay.Usable = false;                       // the native window took over, or Mini Mode
        s.AreOn("panel", "without overlay");
        s.Overlay.Usable = true;
        s.AreOn("render", "with it again");
        s.Main.Width = 300; Ui.Pump();
        s.AreOn("panel", "small render window");
        s.Main.Width = 900; Ui.Pump();
        s.AreOn("render", "large again");
        s.Shell.Main.SelectedFractalType = FractalType.Mandelbrot;
        s.AreOn("", "another type");
        s.Shell.Main.SelectedFractalType = three ? FractalType.MathPlane3D : FractalType.MathPlane;
        s.AreOn("render", "back to the Math Plane");
        s.Window.Close();
        s.AreOn("", "studio closed");
        s.Window.Show(s.Main);
        s.AreOn("render", "studio opened again");
        s.Window.Width = 420; Ui.Pump();
        s.AreOn("render", "compact studio");
        s.Frame.Dock(); Ui.Pump();
        if (s.Frame.Mode == DockedRenderMode.Docked) s.AreOn("docked", "docked from compact");
    });

    [Fact]
    public void The_Drag_Read_Out_Survives_The_Change_Of_Place() => Ui.Run(() =>
    {
        using var s = new Studio(false);
        MathPlaneDragReadout? In(Visual v) => v.GetVisualDescendants().OfType<MathPlaneDragReadout>().SingleOrDefault();
        var over = In(s.Main)!;
        Assert.Equal((s.Overlay.Bounds.Size, false, true), (over.Bounds.Size, over.IsHitTestVisible, over.IsVisible));
        s.Overlay.Usable = false; Ui.Pump();
        s.Frame.Dock(); Ui.Pump(); Ui.Pump();
        Assert.Same(over, In(s.Window));
        Assert.True(over.IsEffectivelyVisible);
        Assert.Null(In(s.Main));
    });

    /// <summary>A click on a tool works it and gives the keyboard back; no press, wheel or right-drag on a
    /// control reaches the picture, and everything beside the controls does.</summary>
    [Theory] [InlineData(false)] [InlineData(true)]
    public void The_Pointer_Goes_To_The_Control_Or_To_The_Picture(bool three) => Ui.Run(() =>
    {
        using var s = new Studio(three);
        int seen = 0;
        s.Sponge.PointerPressed += (_, _) => seen++;
        s.Sponge.PointerWheelChanged += (_, _) => seen++;
        Rect On(Control c) => new Rect(c.Bounds.Size).TransformToAABB(c.TransformToVisual(s.Main)!.Value);
        var strip = s.Tools(s.Main)!;
        var tools = strip.GetVisualDescendants().OfType<Button>().ToArray();
        s.Sponge.Focus();
        var third = On(tools[2]).Center;
        s.Main.MouseMove(third); s.Main.MouseDown(third, MouseButton.Left); s.Main.MouseUp(third, MouseButton.Left); Ui.Pump();
        string tool = three ? s.Shell.MathPlane3D.ActiveTool.ToString() : s.Shell.MathPlane.ActiveTool.ToString();
        Assert.Equal(((tools[2].Tag as MathPlaneToolItem)?.Tool.ToString() ?? (tools[2].Tag as MathPlane3DToolItem)?.Tool.ToString()), tool);
        Assert.True(s.Sponge.IsFocused);

        foreach (var glass in s.Main.GetVisualDescendants().OfType<Glass>().Where(g => g.IsEffectivelyVisible && g.IsHitTestVisible))
        {
            var p = On(glass).TopLeft + new Point(4, On(glass).Height / 2);
            s.Main.MouseMove(p); s.Main.MouseWheel(p, new Vector(0, 1));
            s.Main.MouseDown(p, MouseButton.Right); s.Main.MouseMove(p + new Vector(0, 30), RawInputModifiers.RightMouseButton); s.Main.MouseUp(p + new Vector(0, 30), MouseButton.Right);
        }
        Assert.Equal(0, seen);
        foreach (var p in new[] { new Point(450, 300), new Point(80, 500), new Point(30, 592), On(strip).BottomLeft + new Point(5, 12) })
        {
            int before = seen;
            s.Main.MouseMove(p); s.Main.MouseWheel(p, new Vector(0, 1)); s.Main.MouseDown(p, MouseButton.Left); s.Main.MouseUp(p, MouseButton.Left);
            Assert.True(seen == before + 2, $"{p} did not reach the picture");
        }
    });

    [Fact]
    public void Esc_Is_Select_And_The_Keyboard_Stays_For_The_Space_Bar() => Ui.Run(() =>
    {
        using var s = new Studio(false);
        var b = s.Tools(s.Main)!.GetVisualDescendants().OfType<Button>().ElementAt(2);
        b.Focus();
        s.Main.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None); s.Main.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None); Ui.Pump();
        Assert.Equal((MathPlaneTool.Point, true), (s.Shell.MathPlane.ActiveTool, b.IsFocused));
        Assert.True(s.Shell.MathPlane.OnEscape());
        Assert.Equal(MathPlaneTool.Select, s.Shell.MathPlane.ActiveTool);
    });

    // ── the status line ─────────────────────────────────────────────────

    [Fact]
    public void The_Status_Line_Lets_The_Pointer_Through_And_The_Layers_End_Above_It() => Ui.Run(() =>
    {
        using var s = new Studio(false);
        double Hint() => s.Main.GetVisualDescendants().OfType<Glass>().Where(g => g.IsEffectivelyVisible && !g.IsHitTestVisible && g.Child is TextBlock).Select(g => g.TranslatePoint(new Point(0, g.Bounds.Height), s.Main)!.Value.Y).Single();
        double free = Hint();
        s.Overlay.Bottom = new StatusPill { DataContext = s.Shell };
        Ui.Pump(); Ui.Pump();
        var pill = s.Main.GetVisualDescendants().OfType<StatusPill>().Single();
        double top = pill.TranslatePoint(default, s.Main)!.Value.Y;
        Assert.True(pill.Bounds.Height >= 24 && top < free && Hint() <= top, $"pill at {top}, hint ends at {Hint()}");
        Assert.Same(s.Sponge, s.Main.InputHitTest(new Point(40, top + pill.Bounds.Height / 2)));
        var more = pill.GetVisualDescendants().OfType<Button>().Last(x => x.IsEffectivelyVisible);
        var at = more.TranslatePoint(new Point(more.Bounds.Width / 2, more.Bounds.Height / 2), s.Main)!.Value;
        Assert.Contains(more, (s.Main.InputHitTest(at) as Visual)!.GetSelfAndVisualAncestors());
        Assert.True(s.Overlay.HasSomething);
        s.Overlay.Bottom = null; Ui.Pump(); Ui.Pump();
        Assert.Equal(free, Hint());
    });

    [Fact]
    public void Blur_Goes_When_Asked_To_Save_Time_Unless_The_User_Wants_It() => Ui.Run(() =>
    {
        try
        {
            var g = new Glass();
            var w = new Window { Content = g }; w.Show(); Ui.Pump();
            Glass.Choose("on"); Assert.False(Glass.GiveUpBlur()); Assert.NotNull(g.BackdropEffect);
            Glass.Choose("auto"); Assert.True(Glass.GiveUpBlur()); Assert.Null(g.BackdropEffect); Assert.False(Glass.GiveUpBlur());
            Glass.Choose("off"); Assert.False(Glass.Blur);
            w.Close();
        }
        finally { Glass.Choose("auto"); }
    });
}
