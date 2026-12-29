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

using FracturingFog.Input;
using FracturingFog.Render;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Input;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2439: the picture drawn by Avalonia, and the mouse over it. There is no graphics card here, so
/// Skia draws from memory; the way over the card is measured by Probes/RenderSurface.</summary>
public class RenderSurfaceTests
{
    private sealed class Shown : IDisposable
    {
        public readonly Window Window;
        public readonly RenderSurfaceView View = new();
        public readonly Border Sponge = new() { Background = Brushes.Transparent };
        public readonly double Scale;
        private const double Top = 31, Left = 7;   // odd, so that a scale of 1.25 puts the view between two pixels

        public Shown(double scale, RenderSurfaceChoice choice = RenderSurfaceChoice.Composition, double w = 203, double h = 101)
        {
            Scale = scale;
            var g = new Grid { Margin = new Thickness(Left, Top, 0, 0), Width = w, Height = h,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            g.Children.Add(View);
            g.Children.Add(Sponge);
            Window = new Window { Width = 260, Height = 180, Background = Brushes.Orange, WindowDecorations = WindowDecorations.None, Content = g };
            View.Use(new RenderSurfacePolicy(choice, offered: true));
            Window.Show();
            Window.SetRenderScaling(scale);
            Ui.Pump();
        }

        public void Send(uint[] px, int w, int h) { View.Pictures.Write(px, w, h); View.Pictures.Hand(pace: false); Ui.Pump(); Ui.Pump(); }

        /// <summary>What is on the window where the view is, as many pixels as it says it has.</summary>
        public uint[] Grab()
        {
            using var bmp = Window.CaptureRenderedFrame()!;
            var at = View.TranslatePoint(default, Window)!.Value * Scale;
            var r = new PixelRect((int)Math.Round(at.X), (int)Math.Round(at.Y), View.PixelWidth, View.PixelHeight);
            var px = new uint[r.Width * r.Height];
            var pin = GCHandle.Alloc(px, GCHandleType.Pinned);
            try { bmp.CopyPixels(r, pin.AddrOfPinnedObject(), px.Length * 4, r.Width * 4); }
            finally { pin.Free(); }
            if (bmp.Format == PixelFormats.Rgba8888)
                for (int i = 0; i < px.Length; i++) px[i] = px[i] & 0xFF00FF00u | (px[i] & 0xFF) << 16 | px[i] >> 16 & 0xFF;
            return px;
        }

        public void Dispose() => Window.Close();
    }

    private static uint[] Noise(int n, int seed)
    {
        var r = new Random(seed);
        var b = new uint[n];
        for (int i = 0; i < n; i++) b[i] = (uint)r.NextInt64(1L << 32);
        return b;
    }

    private static int Different(uint[] a, uint[] b)
    {
        Assert.Equal(a.Length, b.Length);
        return a.Where((v, i) => ((v ^ b[i]) & 0xFFFFFF) != 0).Count();
    }

    // Random transparency in the picture: Avalonia would blend it with the orange behind.
    [Theory]
    [InlineData(1.0)] [InlineData(1.25)] [InlineData(1.5)] [InlineData(1.75)] [InlineData(2.0)]
    public void Every_picture_pixel_is_one_screen_pixel(double scale) => Ui.Run(() =>
    {
        using var s = new Shown(scale);
        Assert.Equal(GpuSurfaceControl.ScreenPixels(new Size(s.View.Bounds.Width, s.View.Bounds.Height), scale, OperatingSystem.IsMacOS()), (s.View.PixelWidth, s.View.PixelHeight));
        for (int k = 1; k <= 3; k++)
        {
            var px = Noise(s.View.PixelWidth * s.View.PixelHeight, k);
            s.Send(px, s.View.PixelWidth, s.View.PixelHeight);
            Assert.Equal(0, Different(px, s.Grab()));
        }
    });

    [Fact]
    public void A_smaller_picture_fills_the_view_and_a_panel_lies_over_it() => Ui.Run(() =>
    {
        using var s = new Shown(1);
        int w = s.View.PixelWidth, h = s.View.PixelHeight;
        s.Send([0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0xFFFFFFFF], 2, 2);
        var g = s.Grab();
        Assert.Equal((0xFFFF0000u, 0xFF00FF00u, 0xFF0000FFu, 0xFFFFFFFFu), (g[0], g[w - 1], g[(h - 1) * w], g[h * w - 1]));

        s.Sponge.Background = new SolidColorBrush(Color.FromArgb(128, 0, 0, 0));
        Ui.Pump();
        Assert.InRange((int)(s.Grab()[0] >> 16 & 0xFF), 120, 136);
    });

    [Fact]
    public void The_last_picture_stays_when_the_window_is_drawn_again() => Ui.Run(() =>
    {
        using var s = new Shown(1);
        var px = Noise(s.View.PixelWidth * s.View.PixelHeight, 5);
        s.Send(px, s.View.PixelWidth, s.View.PixelHeight);
        s.Window.Background = Brushes.Teal;
        Ui.Pump();
        s.View.InvalidateVisual();
        Ui.Pump();
        Assert.Equal(0, Different(px, s.Grab()));
    });

    [Fact]
    public void Changing_over_asks_for_the_picture_again() => Ui.Run(() =>
    {
        using var s = new Shown(1, RenderSurfaceChoice.Native);
        Assert.False(s.View.DrawsPictures);
        var px = Noise(203 * 101, 6);
        var asked = new List<bool>();
        s.View.DrawsPicturesChanged += (_, _) =>
        {
            asked.Add(s.View.DrawsPictures);
            if (s.View.DrawsPictures) { s.View.Pictures.Write(px, 203, 101); s.View.Pictures.Hand(false); }
        };
        s.View.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Composition, true));
        Ui.Pump(); Ui.Pump();
        Assert.Equal((203, 101), (s.View.PixelWidth, s.View.PixelHeight));
        Assert.Equal(0, Different(px, s.Grab()));
        s.View.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Native, true));
        Ui.Pump(); Ui.Pump();
        Assert.Equal([true, false], asked);
        Assert.Equal(203 * 101, Different(px, s.Grab()) + px.Count(p => (p & 0xFFFFFF) == 0xFFA500));   // the window behind
    });

    // ── the mouse ───────────────────────────────────────────────────────

    private sealed class Heard : IFractalInputController
    {
        public readonly List<string> Calls = [];
        public PointerInput Last;
        public FracturingFog.ViewState.FractalViewState ViewState => null!;
        private void Add(string what, PointerInput e) { Last = e; Calls.Add($"{what} {e.Buttons} {e.X},{e.Y}"); }
        public void OnPointerDown(PointerInput e) => Add("down", e);
        public void OnPointerMove(PointerInput e) { Last = e; if (e.Buttons != PointerButton.None) Calls.Add("move"); }
        public void OnPointerUp(PointerInput e) => Add("up", e);
        public void OnPointerDoubleClick(PointerInput e) => Add("double", e);
        public void OnWheel(WheelInput e) => Calls.Add($"wheel {e.Delta} {e.X},{e.Y} of {e.ClientWidth}x{e.ClientHeight}");
        public bool OnKeyDown(KeyInput e) => false;
        public Func<PointerInput, bool>? ReliefFocusPickHandler { get; set; }
        public Func<PointerInput, bool>? PointPickHandler { get; set; }
        public Func<PointerInput, bool>? InspectClickHandler { get; set; }
        public Action<PointerInput>? HoverObserver { get; set; }
        public IPointerEditHandler? EditHandler { get; set; }
#pragma warning disable CS0067
        public event EventHandler<InputCursorRequest>? CursorRequested;
        public event EventHandler<ViewChangedArgs>? ViewChanged;
        public event EventHandler<InputStatusMessage>? StatusRequested;
        public event EventHandler<SelectionBoxChange?>? SelectionBoxChanged;
#pragma warning restore CS0067
        public string[] Take() { var c = Calls.ToArray(); Calls.Clear(); return c; }
    }

    [Theory]
    [InlineData(1.0)] [InlineData(1.5)] [InlineData(1.75)]
    public void The_mouse_counts_in_picture_pixels(double scale) => Ui.Run(() =>
    {
        using var s = new Shown(scale);
        var c = new Heard();
        using var token = AvaloniaInputAdapter.Attach(s.Sponge, c, new SurfaceInput());
        var origin = s.View.TranslatePoint(default, s.Window)!.Value;
        foreach (var (x, y) in new[] { (0, 0), (17, 90), (s.View.PixelWidth - 1, s.View.PixelHeight - 1) })
        {
            // The middle of that picture pixel.
            s.Window.MouseMove(origin + new Point((x + .5) / scale, (y + .5) / scale));
            Assert.Equal(new PointerInput(x, y, s.View.PixelWidth, s.View.PixelHeight, PointerButton.None, InputModifiers.None), c.Last);
        }
        s.Window.MouseWheel(origin + new Point(10.5 / scale, 20.5 / scale), new Vector(0, 1));
        Assert.Equal([$"wheel 120 10,20 of {s.View.PixelWidth}x{s.View.PixelHeight}"], c.Take());
    });

    [Fact]
    public void Clicks_that_are_not_the_fractals_are_told_apart_as_in_the_native_window() => Ui.Run(() =>
    {
        using var s = new Shown(1);
        var c = new Heard();
        bool drag = false, inspect = false;
        var menus = new List<bool>();
        var picked = new List<(int, int)>();
        s.Sponge.ContextMenu = new ContextMenu { ItemsSource = new[] { "menu" } };
        using var token = AvaloniaInputAdapter.Attach(s.Sponge, c, new SurfaceInput
        {
            DragWindow = _ => drag,
            Inspect = (x, y) => { if (inspect) picked.Add((x, y)); return inspect; },
            RightReleased = menus.Add,
        });
        var o = s.View.TranslatePoint(default, s.Window)!.Value;
        void Press(MouseButton b, double x, double y) => s.Window.MouseDown(o + new Point(x, y), b);
        void Release(MouseButton b, double x, double y) => s.Window.MouseUp(o + new Point(x, y), b);

        Press(MouseButton.Left, 20, 20); Release(MouseButton.Left, 20, 20);
        Press(MouseButton.Left, 20, 20); Release(MouseButton.Left, 20, 20);
        Assert.Equal(["down Left 20,20", "up Left 20,20", "double Left 20,20", "up Left 20,20"], c.Take());

        Press(MouseButton.Right, 40, 40); Release(MouseButton.Right, 42, 41);        // a click: the menu
        Press(MouseButton.Right, 40, 40); s.Window.MouseMove(o + new Point(60, 40), RawInputModifiers.RightMouseButton); Release(MouseButton.Right, 60, 40);
        Assert.Equal([false, true], menus);                                          // a drag: none
        Assert.Equal(["down Right 40,40", "up Right 42,41", "down Right 40,40", "move", "up Right 60,40"], c.Take());
        Assert.False(s.Sponge.ContextMenu.IsOpen);                                   // opened by FF, not by Avalonia as well

        inspect = true;
        Press(MouseButton.Left, 90, 30); Release(MouseButton.Left, 90, 30);
        Assert.Equal([(90, 30)], picked);
        inspect = false; drag = true;
        Press(MouseButton.Left, 150, 30); Release(MouseButton.Left, 150, 30);
        Assert.Equal(["up Left 90,30", "up Left 150,30"], c.Take());                 // no press, so nothing starts
    });

    /// <summary>What lies over the picture, as MainWindow's input area does, covers it after the window became
    /// smaller at once, and while an editor decides the picture's size.</summary>
    [Fact]
    public void What_Lies_Over_The_Picture_Follows_Every_Change_Of_Size() => Ui.Run(() =>
    {
        var view = new RenderSurfaceView();
        var over = new Border { Background = Brushes.Transparent };
        view.PictureMoved += (_, _) => over.Margin = view.BesidePicture;
        view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Composition, offered: true));
        var w = new Window { Width = 1000, Height = 500, WindowDecorations = WindowDecorations.None, Content = new Panel { Children = { view, over } } };
        w.Show();
        try
        {
            foreach (var docked in new (int, int, double)?[] { null, (300, 400, 1), null })
            {
                view.RenderAt(docked);
                foreach (var (width, height) in new[] { (1000, 500), (300, 200), (900, 700), (290, 690), (1000, 500) })
                {
                    (w.Width, w.Height) = (width, height); Ui.Pump();
                    Assert.Equal(view.PictureBounds, over.Bounds);
                    Assert.True(over.Bounds.Width > 100, $"{width}x{height}: {over.Bounds}");
                }
            }
        }
        finally { w.Close(); }
    });
}
