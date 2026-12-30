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

/// <summary>#2467: editors that have the render docked: whose size the render has, where the picture is,
/// who owns whom, and every way the render window goes away and comes back.</summary>
public class DockedStudioTests
{
    /// <summary>A render host that keeps the last picture and hands pictures to the surface's mailbox, as
    /// the real one does through SurfaceRenderer.</summary>
    private sealed class Pictures : IFractalRenderer
    {
        public RenderSurfaceView? Surface;
        public PictureMailbox? Box;
        PictureMailbox? IFractalRenderer.Pictures => Box;
        public void UpdateTexture(uint[] b, int w, int h) { if (Box!.Wanted) Box.Write(b, w, h); else Box.Missed(); }
        public void Render() => Box!.Hand(false);
        public void Resize(int w, int h) { }
        public string RendererDescription => "test";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private sealed class Shown : IDisposable
    {
        public readonly Window Main;
        public readonly RenderSurfaceView Surface = new();
        public readonly RenderStage Stage;
        public readonly FractalRenderHost Host;
        public readonly List<(int, int)> Sizes = [];
        private readonly List<Window> _windows = [];

        public Shown(RenderSurfaceChoice choice = RenderSurfaceChoice.Composition)
        {
            RenderStage.PutAwayWhileDocked = false;
            Main = new Window { Width = 400, Height = 300, WindowDecorations = WindowDecorations.None, Content = Surface };
            Host = new FractalRenderHost(new Pictures { Surface = Surface, Box = Surface.Pictures }, new FractalViewState { FractalType = FractalType.Mandelbrot }, 64, 36, ColorPalette.BuiltIns[0]);
            Surface.PictureWanted += (_, _) => Host.ShowLastPictureAgain();
            Surface.Resized += (_, _) => Sizes.Add((Surface.PixelWidth, Surface.PixelHeight));
            Surface.Use(new RenderSurfacePolicy(choice, true));
            Stage = new RenderStage(Main, Surface);
            Main.Show();
            Ui.Pump();
        }

        public (PanelHostWindow Window, DockedRenderFrame Frame) Editor(double width = 1600, bool hidesOnly = true, string? key = null)
        {
            var frame = new DockedRenderFrame(new Border { Background = Brushes.DimGray }, key ?? Guid.NewGuid().ToString("N"), Host, null, () => Main);
            var w = new PanelHostWindow(frame, new PanelHostOptions("Editor", Width: width, Height: 700, MinWidth: 380, MinHeight: 300, SizeToContentHeight: false, CanResize: true, ShowInTaskbar: true));
            if (hidesOnly) w.Closing += (_, e) => { if (!Ending) { e.Cancel = true; w.Hide(); } };
            _windows.Add(w);
            w.Show(Main);
            Ui.Pump();
            return (w, frame);
        }

        public bool Ending;

        public void Send(int w, int h, uint v = 0xFF336699) { var px = new uint[w * h]; Array.Fill(px, v); Host.PresentBuffer(px, w, h); Ui.Pump(); Ui.Pump(); }

        public (int, int) Size => (Surface.PixelWidth, Surface.PixelHeight);

        public void Dispose()
        {
            Ending = true;
            foreach (var w in _windows) w.Close();
            Main.Close();
            Host.Dispose();
            RenderStage.PutAwayWhileDocked = false;
        }
    }

    private static (int, int) Of(DockedRenderFrame f) => (f.Mirror.ScreenSize.W, f.Mirror.ScreenSize.H);

    // ── size ────────────────────────────────────────────────────────────

    [Fact]
    public void The_docked_view_decides_the_size_and_gives_it_back() => Ui.Run(() =>
    {
        using var s = new Shown();
        Assert.Equal((400, 300), s.Size);
        var (w, f) = s.Editor();
        Assert.Equal(DockedRenderMode.Docked, f.Mode);
        Assert.True(f.Mirror.Decides);
        Assert.Equal(Of(f), s.Size);
        Assert.InRange(s.Size.Item1, 600, 1300);

        w.Width = 1700; Ui.Pump();
        Assert.Equal(Of(f), s.Size);

        // The render window shows the same picture, fitted.
        var at = s.Surface.PictureBounds;
        Assert.InRange(at.Width / at.Height / ((double)s.Size.Item1 / s.Size.Item2), 0.99, 1.01);
        Assert.True(at.Width == 400 || at.Height == 300);
        Assert.Equal(((int)at.Width, (int)at.Height), s.Surface.OwnPixels);

        s.Sizes.Clear();
        f.Float(); Ui.Pump();
        Assert.False(f.Mirror.Decides);
        Assert.Equal((400, 300), s.Size);
        Assert.Equal(new Rect(0, 0, 400, 300), s.Surface.PictureBounds);
        Assert.All(s.Sizes, z => Assert.Equal((400, 300), z));               // not first a size in between
        f.Dock(); Ui.Pump();
        Assert.Equal(Of(f), s.Size);
        w.Close(); Ui.Pump();                                                // hides
        Assert.Equal((400, 300), s.Size);
        w.Show(s.Main); Ui.Pump();
        Assert.Equal(Of(f), s.Size);
    });

    [Fact]
    public void Of_two_docked_editors_the_one_worked_in_decides_and_a_full_screen_render_window_does_itself() => Ui.Run(() =>
    {
        using var s = new Shown();
        var (a, fa) = s.Editor(1600);
        var (b, fb) = s.Editor(1900);
        Assert.Equal((false, true), (fa.Mirror.Decides, fb.Mirror.Decides));
        Assert.Equal(Of(fb), s.Size);
        s.Send(s.Size.Item1, s.Size.Item2);
        // The other one shows it fitted.
        Assert.InRange((double)Of(fa).Item1 / Of(fa).Item2 / ((double)s.Size.Item1 / s.Size.Item2), 0.99, 1.01);
        a.Activate(); Ui.Pump();
        Assert.Equal((true, false), (fa.Mirror.Decides, fb.Mirror.Decides));
        Assert.Equal(Of(fa), s.Size);
        s.Main.WindowState = WindowState.FullScreen; Ui.Pump();
        Assert.Equal((false, false), (fa.Mirror.Decides, fb.Mirror.Decides));
        Assert.Equal(s.Surface.OwnPixels, s.Size);
        s.Main.WindowState = WindowState.Normal; Ui.Pump();
        Assert.True(fa.Mirror.Decides);
        a.WindowState = WindowState.Minimized; Ui.Pump();
        Assert.True(fb.Mirror.Decides);
        b.WindowState = WindowState.Minimized; Ui.Pump();
        Assert.Equal((400, 300), s.Size);
    });

    // ── the picture ─────────────────────────────────────────────────────

    // The editor window is scaled by the user interface scale, the screen by its own.
    [Theory]
    [InlineData(1.0, 1.0)] [InlineData(1.0, 1.25)] [InlineData(1.0, 1.5)] [InlineData(0.8, 1.0)] [InlineData(1.25, 1.0)] [InlineData(1.25, 1.5)] [InlineData(0.9, 1.75)]
    public void Every_picture_pixel_is_one_screen_pixel(double ui, double screen) => Ui.Run(() =>
    {
        using var s = new Shown();
        var m = new RenderMirrorView(s.Host, null, PictureMailbox.Rank.Docked) { Decides = true };
        var w = new Window
        {
            Width = 320, Height = 220, WindowDecorations = WindowDecorations.None, Background = Brushes.Orange,
            Content = new LayoutTransformControl { LayoutTransform = new ScaleTransform(ui, ui), Child = new Border { Padding = new Thickness(7, 5), Child = m } },
        };
        w.Show(); w.SetRenderScaling(screen); Ui.Pump();
        try
        {
            var (pw, ph, scale) = m.ScreenSize;
            Assert.Equal(screen, scale);
            Assert.InRange(pw, (320 - 14 * ui) * screen - 1.5, (320 - 14 * ui) * screen + 1.5);
            var r = new Random(3);
            for (int k = 0; k < 2; k++)
            {
                var px = new uint[pw * ph];
                for (int i = 0; i < px.Length; i++) px[i] = (uint)r.NextInt64(1L << 32);
                s.Host.PresentBuffer(px, pw, ph); Ui.Pump(); Ui.Pump();
                var (got, gw) = Grab(w);
                var o = m.TranslatePoint(default, w)!.Value * screen;
                int x0 = (int)Math.Round(o.X), y0 = (int)Math.Round(o.Y), wrong = 0;
                // The outermost line can lie half outside of a view that begins between two pixels.
                for (int y = 1; y < ph - 1; y++) for (int x = 1; x < pw - 1; x++)
                    if (((got[(y0 + y) * gw + x0 + x] ^ px[y * pw + x]) & 0xFFFFFF) != 0) wrong++;
                Assert.Equal(0, wrong);
                Assert.Equal(new PixelSize(pw, ph), m.FrameSize);
            }
        }
        finally { w.Close(); }
    });

    private static (uint[] Px, int W) Grab(Window w)
    {
        using var bmp = w.CaptureRenderedFrame()!;
        var px = new uint[bmp.PixelSize.Width * bmp.PixelSize.Height];
        var pin = GCHandle.Alloc(px, GCHandleType.Pinned);
        try { bmp.CopyPixels(new PixelRect(bmp.PixelSize), pin.AddrOfPinnedObject(), px.Length * 4, bmp.PixelSize.Width * 4); }
        finally { pin.Free(); }
        if (bmp.Format == PixelFormats.Rgba8888)
            for (int i = 0; i < px.Length; i++) px[i] = px[i] & 0xFF00FF00u | (px[i] & 0xFF) << 16 | px[i] >> 16 & 0xFF;
        return (px, bmp.PixelSize.Width);
    }

    [Fact]
    public void A_view_that_appears_shows_the_last_picture_without_a_new_calculation() => Ui.Run(() =>
    {
        using var s = new Shown(RenderSurfaceChoice.Native);                  // the pictures so far went to the native window
        s.Send(64, 36);
        Assert.False(s.Surface.Pictures.Wanted);
        var (w, f) = s.Editor();
        int shown = 0;
        f.Mirror.FrameShown += (_, _) => shown++;
        Ui.Pump(); Ui.Pump();
        Assert.Equal(new PixelSize(64, 36), f.Mirror.FrameSize);
        Assert.NotNull(f.Mirror.CaptureBitmap());
        s.Send(70, 40);
        Assert.Equal(new PixelSize(70, 40), f.Mirror.FrameSize);
        Assert.True(shown > 0);
        w.WindowState = WindowState.Minimized; Ui.Pump();
        Assert.False(s.Surface.Pictures.Wanted);                              // nothing is copied for a view nobody sees
        s.Send(80, 45);
        Assert.Equal(new PixelSize(70, 40), f.Mirror.FrameSize);
        w.WindowState = WindowState.Normal; Ui.Pump(); Ui.Pump();
        Assert.Equal(new PixelSize(80, 45), f.Mirror.FrameSize);
        w.Close(); Ui.Pump();
        Assert.False(s.Surface.Pictures.Wanted);
    });

    [Fact]
    public void Compare_lays_the_kept_picture_over_the_left_part() => Ui.Run(() =>
    {
        using var s = new Shown();
        var m = new RenderMirrorView(s.Host, null, PictureMailbox.Rank.Docked) { Decides = true };
        var w = new Window { Width = 300, Height = 200, WindowDecorations = WindowDecorations.None, Content = m };
        w.Show(); Ui.Pump();
        try
        {
            s.Send(300, 200, 0xFF2040C0);
            m.CompareImage = m.CaptureBitmap();
            s.Send(300, 200, 0x00C04020);                                     // and transparent, which must not show
            m.IsComparing = true; Ui.Pump();
            var (px, gw) = Grab(w);
            Assert.Equal((0xFF2040C0u, 0xFFC04020u), (px[60 * gw + 40], px[60 * gw + 260]));
        }
        finally { w.Close(); }
    });

    // ── keys and clicks over the docked picture ─────────────────────────

    [Fact]
    public void Keys_and_colour_picking_work_over_the_docked_picture() => Ui.Run(() =>
    {
        using var s = new Shown();
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot };
        var m = new RenderMirrorView(s.Host, new FractalInputController(vs), PictureMailbox.Rank.Docked) { Decides = true };
        var w = new Window { Width = 300, Height = 200, WindowDecorations = WindowDecorations.None, Content = m };
        w.Show(); Ui.Pump();
        double x0 = vs.CenterX;
        var keys = new List<Key>();
        m.KeyLeftOver += (_, e) => keys.Add(e.Key);
        var before = AvaloniaShell.InspectColourHook;
        try
        {
            s.Send(300, 200, 0xFF2040C0);
            var got = new List<(byte, byte, byte)>();
            AvaloniaShell.InspectColourHook = (r, g, b) => { got.Add((r, g, b)); return true; };
            w.MouseDown(new Point(100, 100), MouseButton.Left); w.MouseUp(new Point(100, 100), MouseButton.Left);
            Assert.Equal([((byte)0x20, (byte)0x40, (byte)0xC0)], got);
            w.KeyPressQwerty(PhysicalKey.G, RawInputModifiers.None);          // the grid: the render window's shortcut
            w.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.None);          // a pan: the controller's
            Assert.Equal([Key.G], keys);
            Assert.NotEqual(x0, vs.CenterX);
        }
        finally { AvaloniaShell.InspectColourHook = before; w.Close(); }
    });

    // #2468: a right-drag moves the workspace as one unit, except over the render, where the button is the picture's.
    [Theory]
    [InlineData("frame")] [InlineData("2d")] [InlineData("3d")]
    public void A_right_drag_belongs_to_the_docked_picture_and_moves_the_workspace_elsewhere(string studio) => Ui.Run(() =>
    {
        using var s = new Shown();
        var vs = s.Host.ViewState;
        vs.FractalType = FractalType.Mandelbulb;
        var input = new FractalInputController(vs);
        var shell = new ShellViewModel(s.Host, input, new HostColorThemeService(s.Host), new HostHelpContentProvider());
        Control view = studio switch { "2d" => new MathStudioView(), "3d" => new MathStudio3DView(), _ => new Border { Background = Brushes.DimGray } };
        var f = new DockedRenderFrame(view, Guid.NewGuid().ToString("N"), s.Host, input, () => s.Main);
        var w = new PanelHostWindow(f, new PanelHostOptions("Editor", Width: 1600, Height: 800, MinWidth: 380, MinHeight: 300, SizeToContentHeight: false, CanResize: true, ShowInTaskbar: true))
        { DataContext = studio switch { "2d" => shell.MathPlane, "3d" => shell.MathPlane3D, _ => null } };
        w.Show(s.Main); Ui.Pump();
        WindowService.RegisterWindow(WindowRole.RenderWindow, s.Main);
        WindowService.RegisterWindow(WindowRole.MathStudio3D, w);
        try
        {
            f.Dock(); Ui.Pump(); Ui.Pump();
            Assert.Equal(DockedRenderMode.Docked, f.Mode);
            vs.FractalType = FractalType.Mandelbulb;
            Rect On(Control c) => new Rect(c.Bounds.Size).TransformToAABB(c.TransformToVisual(w)!.Value);
            (PixelPoint, PixelPoint) Places() => (s.Main.Position, w.Position);
            var before = Places();
            var by = new Vector(60, 25);
            void Drag(Point p)
            {
                w.MouseMove(p); w.MouseDown(p, MouseButton.Right);
                w.MouseMove(p + by, RawInputModifiers.RightMouseButton); Ui.Pump();
            }

            // The picture: the camera turns while the button is down, and no longer.
            double theta = vs.FractalParameters.BulbCameraTheta, phi = vs.FractalParameters.BulbCameraPhi;
            var at = On(f.Mirror).Center;
            Drag(at);
            Assert.Equal(before, Places());
            double turned = vs.FractalParameters.BulbCameraTheta;
            Assert.NotEqual((theta, phi), (turned, vs.FractalParameters.BulbCameraPhi));
            w.MouseUp(at + by, MouseButton.Right);
            w.MouseMove(at + by * 3); Ui.Pump();
            Assert.Equal(turned, vs.FractalParameters.BulbCameraTheta);

            // What lies over the picture: a near miss of the picture must not move the windows either.
            var over = new List<Control?> { f.Mirror.TopOverlay as Control, f.Mirror.TopRightOverlay as Control, f.Mirror.CornerOverlay as Control, f.Mirror.TopRightTaken };
            Assert.Equal(studio == "frame" ? 3 : 4, over.Count(o => o is { IsEffectivelyVisible: true }));
            int menus = 0;
            w.AddHandler(Control.ContextRequestedEvent, (_, _) => menus++);
            foreach (var o in over)
            {
                if (o is not { IsEffectivelyVisible: true }) continue;
                var p = On(o).Center;
                Drag(p); w.MouseUp(p + by, MouseButton.Right); Ui.Pump();
                Assert.Equal((before, 0), (Places(), menus));                 // nor open the help menu where it ends
                w.MouseDown(p, MouseButton.Right); w.MouseUp(p, MouseButton.Right); Ui.Pump();
                Assert.Equal((before, 1), (Places(), menus));                 // a click does
                menus = 0;
            }

            // The editor's own controls.
            var form = studio == "frame" ? On(view).Center : new Point(w.Width - 40, w.Height / 2);
            Assert.False(On(f.Mirror).Contains(form));
            Drag(form); w.MouseUp(form + by, MouseButton.Right); Ui.Pump();
            var d = new PixelPoint(60, 25);
            Assert.Equal((before.Item1 + d, before.Item2 + d), Places());
        }
        finally { w.Close(); shell.Dispose(); }
    });

    // #2468: the render window shows a docked render fitted; the zoom box drawn there belongs to the picture.
    [Fact]
    public void The_zoom_box_of_a_fitted_view_is_drawn_under_the_pointer() => Ui.Run(() =>
    {
        using var s = new Shown();
        var input = new FractalInputController(s.Host.ViewState);
        var shell = new ShellViewModel(s.Host, input, new HostColorThemeService(s.Host), new HostHelpContentProvider());
        try
        {
            const int w = 160, h = 90, k = 4;                                 // the view is four times the picture
            uint[] Picture()
            {
                var px = new uint[w * h];
                for (int i = 0; i < px.Length; i++) if (!s.Surface.Pictures.TryPixel(i % w, i / w, w, h, out px[i])) return [];
                return px;
            }
            void Until(Func<bool> done, string what)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (!done()) { Assert.True(clock.ElapsedMilliseconds < 15000, what); Thread.Sleep(10); Ui.Pump(); }
            }
            bool landed = false;
            s.Host.FrameCompleted += (_, _) => landed = true;
            s.Host.Resize(w, h);
            s.Host.Trigger(progressive: false);
            Until(() => landed && Picture().Distinct().Count() > 1, "no picture");
            var before = Picture();
            input.OnPointerDown(new PointerInput(40 * k, 20 * k, w * k, h * k, PointerButton.Right, InputModifiers.None));
            input.OnPointerMove(new PointerInput(120 * k, 70 * k, w * k, h * k, PointerButton.Right, InputModifiers.None));
            Until(() => !Picture().SequenceEqual(before), "no outline");
            var now = Picture();
            var drawn = Enumerable.Range(0, w * h).Where(i => now[i] != before[i]).ToList();
            Assert.InRange(drawn.Min(i => i % w), 37, 40); Assert.InRange(drawn.Max(i => i % w), 119, 123);
            Assert.InRange(drawn.Min(i => i / w), 17, 20); Assert.InRange(drawn.Max(i => i / w), 69, 73);
        }
        finally { shell.Dispose(); }
    });

    // The switch shares the corner with the bar of the frame, Math Studio's pills and the view cube.
    [Theory]
    [InlineData("frame", 1600)] [InlineData("frame", 1250)] [InlineData("frame", 1000)] [InlineData("frame", 930)]
    [InlineData("2d", 1600)] [InlineData("2d", 1000)] [InlineData("3d", 1600)] [InlineData("3d", 1000)]
    public void The_switch_covers_nothing_and_nothing_covers_it(string studio, double width) => Ui.Run(() =>
    {
        using var s = new Shown();
        var shell = new ShellViewModel(s.Host, new FractalInputController(s.Host.ViewState), new HostColorThemeService(s.Host), new HostHelpContentProvider());
        Control view = studio switch { "2d" => new MathStudioView(), "3d" => new MathStudio3DView(), _ => new Border { Background = Brushes.DimGray } };
        var f = new DockedRenderFrame(view, Guid.NewGuid().ToString("N"), s.Host, null, () => s.Main);
        (view as MathStudioView)?.AttachFrame(f);
        (view as MathStudio3DView)?.AttachFrame(f);
        var w = new PanelHostWindow(f, new PanelHostOptions("Editor", Width: width, Height: 800, MinWidth: 380, MinHeight: 300, SizeToContentHeight: false, CanResize: true, ShowInTaskbar: true))
        { DataContext = studio switch { "2d" => shell.MathPlane, "3d" => shell.MathPlane3D, _ => null } };
        w.Show(s.Main); Ui.Pump();
        try
        {
            f.Dock(); w.Width = width; Ui.Pump(); Ui.Pump();
            Assert.Equal(DockedRenderMode.Docked, f.Mode);
            var me = Assert.IsType<Glass>(f.Mirror.TopRightOverlay);
            Rect On(Control c) => new Rect(c.Bounds.Size).TransformToAABB(c.TransformToVisual(w)!.Value);
            var at = On(me);
            Assert.True(On(f.Mirror).Contains(at), $"{at} outside of {On(f.Mirror)}");
            foreach (var p in new[] { at.Center, at.TopLeft + new Point(at.Height / 2, 3), at.BottomRight - new Point(at.Height / 2, 3) })
                Assert.True((w.InputHitTest(p) as Visual)?.GetSelfAndVisualAncestors().Contains(me) == true, $"something lies over the switch at {p}");
            var others = new List<Control?> { f.Mirror.TopOverlay as Control, f.Mirror.TopRightTaken };
            others.AddRange(w.GetVisualDescendants().OfType<MathPlane3DViewCube>());
            foreach (var o in others) if (o is { IsEffectivelyVisible: true }) Assert.False(On(o).Intersects(at), $"{o.GetType().Name} {On(o)} and the switch {at}");
            Assert.Equal(studio != "frame", f.Mirror.TopRightTaken != null);
        }
        finally { w.Close(); shell.Dispose(); }
    });

    // #2220: the panel with the scene text can be made wider, and neither side can be pushed away.
    [Theory]
    [InlineData("2d")]
    [InlineData("3d")]
    public void The_panel_of_a_docked_Math_Studio_can_be_made_wider(string studio) => Ui.Run(() =>
    {
        using var s = new Shown();
        DslEditorPrefsService.SetSize(StudioColumns.WidthKey, null);
        var shell = new ShellViewModel(s.Host, new FractalInputController(s.Host.ViewState), new HostColorThemeService(s.Host), new HostHelpContentProvider());
        PanelHostWindow Open(double width, out Control view)
        {
            view = studio == "2d" ? new MathStudioView() : new MathStudio3DView();
            var f = new DockedRenderFrame(view, Guid.NewGuid().ToString("N"), s.Host, null, () => s.Main);
            var w = new PanelHostWindow(f, new PanelHostOptions("Editor", Width: width, Height: 800, MinWidth: 380, MinHeight: 300, SizeToContentHeight: false, CanResize: true, ShowInTaskbar: true))
            { DataContext = studio == "2d" ? shell.MathPlane : shell.MathPlane3D };
            w.Show(s.Main); Ui.Pump(); f.Dock(); w.Width = width; Ui.Pump(); Ui.Pump();
            Assert.Equal(DockedRenderMode.Docked, f.Mode);
            return w;
        }
        static GridSplitter Split(Control v) => v.GetVisualDescendants().OfType<GridSplitter>().First();
        static double Panel(Control v) => ((Grid)Split(v).Parent!).ColumnDefinitions[2].ActualWidth;
        static double Picture(Control v) => ((Grid)Split(v).Parent!).ColumnDefinitions[0].ActualWidth;
        void Drag(Window w, Control v, double by)
        {
            var p = Split(v).TranslatePoint(new Point(2, 300), w)!.Value;
            w.MouseMove(p); w.MouseDown(p, MouseButton.Left);
            w.MouseMove(p + new Point(by / 2, 0), RawInputModifiers.LeftMouseButton); w.MouseMove(p + new Point(by, 0), RawInputModifiers.LeftMouseButton);
            w.MouseUp(p + new Point(by, 0), MouseButton.Left); Ui.Pump();
        }
        try
        {
            var w = Open(1600, out var v);
            Assert.Equal(480, Panel(v), 1.0);
            Drag(w, v, -200);
            Assert.Equal(680, Panel(v), 2.0);
            Drag(w, v, -2000);
            Assert.True(Picture(v) >= StudioColumns.RenderMin - 1, $"the picture has {Picture(v)}");
            Drag(w, v, 5000);
            Assert.Equal(StudioColumns.PanelMin, Panel(v), 2.0);
            Drag(w, v, -500);
            double wide = Panel(v);
            Assert.True(wide > 800);
            w.Close(); Ui.Pump();
            w = Open(1600, out v);
            Assert.Equal(wide, Panel(v), 2.0);
            w.Close(); Ui.Pump();
            w = Open(1100, out v);   // a smaller window: the picture is still there
            Assert.True(Picture(v) >= StudioColumns.RenderMin - 1, $"the picture has {Picture(v)}");
            w.Close(); Ui.Pump();
        }
        finally { DslEditorPrefsService.SetSize(StudioColumns.WidthKey, null); shell.Dispose(); }
    });

    // ── windows ─────────────────────────────────────────────────────────

    [Fact]
    public void A_docked_editor_stands_on_its_own_and_a_floating_one_belongs_to_the_render_window() => Ui.Run(() =>
    {
        using var s = new Shown();
        var (w, f) = s.Editor();
        Assert.Null(w.Owner);
        s.Main.WindowState = WindowState.Minimized; Ui.Pump();
        Assert.True(w.IsVisible);
        Assert.Equal((true, w), (f.Mirror.Decides, s.Stage.Owner));           // a dialog opened now belongs to it
        s.Main.WindowState = WindowState.Normal; Ui.Pump();
        Assert.Same(s.Main, s.Stage.Owner);
        f.Float(); Ui.Pump();
        Assert.Same(s.Main, w.Owner);
        w.Width = 800; Ui.Pump();
        f.Dock(); Ui.Pump(); Ui.Pump();
        Assert.Null(w.Owner);
    });

    public enum Back { Float, Close, Key, Taskbar, Choice, Narrow, SnapBeside, ReallyClose }

    [Theory]
    [InlineData(Back.Float)] [InlineData(Back.Close)] [InlineData(Back.Key)] [InlineData(Back.Taskbar)]
    [InlineData(Back.Choice)] [InlineData(Back.Narrow)] [InlineData(Back.SnapBeside)] [InlineData(Back.ReallyClose)]
    public void The_render_window_goes_away_and_every_way_back_works(Back how) => Ui.Run(() =>
    {
        using var s = new Shown();
        var tool = new Window { Width = 200, Height = 100 };
        s.Stage.Show(tool);
        s.Main.WindowState = WindowState.Maximized; Ui.Pump();
        s.Stage.Choose(true);
        Assert.False(s.Stage.IsAway);                                         // nobody has the render
        var (w, f) = s.Editor(hidesOnly: how != Back.ReallyClose);
        s.Stage.SettleNow(); Ui.Pump();
        Assert.True(s.Stage.IsAway);
        Assert.Equal(WindowState.Minimized, s.Main.WindowState);
        Assert.Equal(WindowState.Maximized, s.Stage.Placement.State);         // what a saved workspace gets
        Assert.True(w.IsVisible);
        Assert.Same(w, tool.Owner);                                           // open tools stay open
        Assert.Equal(Of(f), s.Size);
        var late = new Window { Width = 200, Height = 100 };
        s.Stage.Show(late);
        Assert.Same(w, late.Owner);

        switch (how)
        {
            case Back.Float: f.Float(); break;
            case Back.Close: case Back.ReallyClose: w.Close(); break;
            case Back.Key: s.Stage.Toggle(); break;
            case Back.Taskbar: s.Main.WindowState = WindowState.Maximized; break;
            case Back.Choice: s.Stage.Choose(false); break;
            case Back.Narrow: w.Width = 700; Ui.Pump(); s.Stage.SettleNow(); break;
            case Back.SnapBeside: f.SnapBeside(); break;
        }
        Ui.Pump();
        Assert.False(s.Stage.IsAway);
        Assert.Equal(how == Back.SnapBeside ? WindowState.Normal : WindowState.Maximized, s.Main.WindowState);
        Assert.True(tool.IsVisible && late.IsVisible);
        Assert.Same(s.Main, tool.Owner);
        Assert.Same(s.Main, late.Owner);
        s.Stage.SettleNow(); Ui.Pump();                                       // called back: it stays
        Assert.False(s.Stage.IsAway);
        Assert.Equal(how is Back.Close or Back.ReallyClose, !w.IsVisible);
        if (how is Back.Key or Back.Taskbar)
        {
            Assert.True(f.Mirror.Decides);
            f.Float(); Ui.Pump(); f.Dock(); Ui.Pump(); Ui.Pump(); s.Stage.SettleNow();
            Assert.True(s.Stage.IsAway);                                      // docked again: the choice holds
        }
        tool.Close(); late.Close();
    });

    [Fact]
    public void The_key_works_without_the_standing_choice_and_only_with_a_docked_editor() => Ui.Run(() =>
    {
        using var s = new Shown();
        s.Stage.Toggle();
        Assert.Equal(WindowState.Normal, s.Main.WindowState);                 // it would be the only window
        var (w, f) = s.Editor();
        s.Stage.SettleNow();
        Assert.False(s.Stage.IsAway);                                         // off at first
        s.Stage.Toggle(); Ui.Pump(); s.Stage.SettleNow();
        Assert.True(s.Stage.IsAway);
        s.Stage.Toggle(); Ui.Pump(); s.Stage.SettleNow();
        Assert.False(s.Stage.IsAway);
        s.Stage.Toggle(); Ui.Pump();
        w.Close(); Ui.Pump();
        Assert.Equal((false, WindowState.Normal), (s.Stage.IsAway, s.Main.WindowState));
    });

    [Fact]
    public void Another_docked_editor_takes_over_and_a_question_is_answered_first() => Ui.Run(() =>
    {
        using var s = new Shown();
        var tool = new Window { Width = 200, Height = 100 };
        s.Stage.Show(tool);
        var (a, _) = s.Editor(); var (b, _) = s.Editor();
        var ask = new Window { Width = 100, Height = 80 };
        _ = ask.ShowDialog(s.Main);
        s.Stage.Choose(true); Ui.Pump();
        Assert.False(s.Stage.IsAway);                                         // a dialog belongs to the render window
        ask.Close(); Ui.Pump(); s.Stage.SettleNow(); Ui.Pump();
        Assert.True(s.Stage.IsAway);
        Assert.Same(b, tool.Owner);
        b.Close(); Ui.Pump(); s.Stage.SettleNow();
        Assert.True(s.Stage.IsAway && a.IsVisible && tool.IsVisible);
        Assert.Same(a, tool.Owner);
        a.Close(); Ui.Pump();
        Assert.Equal((WindowState.Normal, true), (s.Main.WindowState, tool.IsVisible));
        Assert.Same(s.Main, tool.Owner);
        tool.Close();
    });

    [Fact]
    public void Closing_the_render_window_asks_the_editors_that_stand_on_their_own() => Ui.Run(() =>
    {
        using var s = new Shown();
        var (w, _) = s.Editor();
        bool closed = false, gone = false;
        s.Main.Closed += (_, _) => closed = true;
        w.Closed += (_, _) => gone = true;
        s.Main.Close(); Ui.Pump();
        Assert.Equal((false, false), (closed, w.IsVisible));                  // the editor went first, as an owned window does
        w.Show(s.Main); Ui.Pump();
        s.Ending = true;                                                      // the app ends: its handlers let go
        s.Main.Close(); Ui.Pump();
        Assert.True(closed && gone);
    });
}
