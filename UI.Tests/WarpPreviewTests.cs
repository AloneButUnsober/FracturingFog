// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FracturingFog.Hosting;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;

using SkiaSharp;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2514: swatches that move as Warp does, and the small picture of the ASCII FX panel.</summary>
public class WarpPreviewTests : IDisposable
{
    public void Dispose() => MotionPreference.Forced = null;

    private static T[] All<T>(Visual v) where T : Visual => v.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible).ToArray();

    private static string? Folder => Environment.GetEnvironmentVariable("FF_LAB_PICTURE") is { Length: > 0 } f ? f : null;
    private static void Picture(Window w, string name) { if (Folder is { } f) w.CaptureRenderedFrame()!.Save(Path.Combine(f, name + ".png")); }

    // Four phases of three colours, each of its own.
    private static readonly WarpFrames Small = new([.. Enumerable.Range(0, 12).Select(i => 0xFF000000u | (uint)(i * 20) << 16 | (uint)(255 - i * 20))], 3);

    [Fact]
    public void The_Phase_Picks_The_Row_And_Between_Two_Rows_It_Is_A_Mix() => Ui.Run(() =>
    {
        using var rows = WarpStrip.Picture(Small);
        using var bmp = new SKBitmap(new SKImageInfo(201, 20, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bmp);
        for (int eighth = 0; eighth < 8; eighth++)
        {
            WarpStrip.Draw(canvas, rows, 201, 20, eighth / 8.0);
            int a = eighth / 2, b = (a + eighth % 2) % 4;
            for (int c = 0; c < 3; c++)
            {
                int x = c * 100;   // the colours lie at the left edge, in the middle and at the right edge
                double want = (Small.Pixels[a * 3 + c] >> 16 & 255) * 0.5 + (Small.Pixels[b * 3 + c] >> 16 & 255) * 0.5;
                foreach (int y in new[] { 0, 10, 19 }) Assert.InRange(bmp.GetPixel(x, y).Red, want - 2.5, want + 2.5);
            }
        }
    });

    [Fact]
    public void The_Clock_Runs_Forward_At_The_Rate_Of_Warp() => Ui.Run(() =>
    {
        double before = WarpClock.Rate;
        try
        {
            WarpClock.Rate = 0.25;
            long now = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency;
            double at = WarpClock.Turns(now), then = WarpClock.Turns(now + 2 * System.Diagnostics.Stopwatch.Frequency);
            Assert.Equal(0.5, (then - at + 1) % 1, 9);
            // The render goes the same way: PaletteWarp.At adds the rate.
            Assert.True(PaletteWarp.At(0, 0.25, 1) > 0);
        }
        finally { WarpClock.Rate = before; }
    });

    [Fact]
    public void A_Strip_Runs_Only_While_It_Can_Be_Seen() => Ui.Run(() =>
    {
        MotionPreference.Forced = false;
        var strip = new WarpStrip { Width = 100, Height = 20 };
        var around = new Border { Child = strip };
        var w = new Window { Width = 300, Height = 200, Content = around };
        w.Show(); Ui.Pump();
        Assert.False(strip.Runs);   // no colours yet
        strip.Frames = Small; Ui.Pump();
        Assert.True(strip.Runs);
        around.IsVisible = false; Ui.Pump();
        Assert.False(strip.Runs);
        around.IsVisible = true; Ui.Pump();
        Assert.True(strip.Runs);
        w.WindowState = WindowState.Minimized; Ui.Pump();
        Assert.False(strip.Runs);
        w.WindowState = WindowState.Normal; Ui.Pump();
        Assert.True(strip.Runs);
        around.Child = null; Ui.Pump();
        Assert.False(strip.Runs);
        around.Child = strip; Ui.Pump();
        Assert.True(strip.Runs);
        using (var shot = w.CaptureRenderedFrame()!) Assert.True(Coloured(shot, strip, w));   // it is drawn again as well
        MotionPreference.Forced = true;
        strip.Frames = null; strip.Frames = Small; Ui.Pump();
        Assert.False(strip.Runs);
        strip.Frames = null; Ui.Pump();
        Assert.False(strip.Runs);
        w.Close();
    });

    private static bool Coloured(global::Avalonia.Media.Imaging.Bitmap shot, Visual v, Visual top)
    {
        var at = v.TranslatePoint(new Point(50, 10), top)!.Value;
        var px = new byte[4];
        var pin = System.Runtime.InteropServices.GCHandle.Alloc(px, System.Runtime.InteropServices.GCHandleType.Pinned);
        try { shot.CopyPixels(new PixelRect((int)at.X, (int)at.Y, 1, 1), pin.AddrOfPinnedObject(), 4, 4); }
        finally { pin.Free(); }
        return px[0] != px[2];   // the colours of Small go from blue to red, the window is grey
    }

    private static ThemeGalleryViewModel Gallery(List<string> asked)
    {
        ThemeInfo T(string n) => new(n, "GradientLinear", "Cat", "", true, [0xFF000000, 0xFFFFFFFF]);
        return new ThemeGalleryViewModel(_ => Enumerable.Range(0, 200).Select(i => T($"Word{(char)('A' + i / 26)}{(char)('A' + i % 26)}")).ToList(), () => FractalType.Mandelbrot, () => null, _ => asked.Add("PICTURE"), _ => asked.Add("PICTURE"), null)
        { WarpSource = (n, s, p) => { asked.Add(n); return new uint[s * p]; } };
    }

    [Fact]
    public void Show_Warp_Moves_The_Swatches_Of_The_Cards_In_View() => Ui.Run(() =>
    {
        MotionPreference.Forced = false;
        var asked = new List<string>();
        var vm = Gallery(asked);
        var view = new ThemePickerView { DataContext = vm };
        var w = new Window { Width = 1040, Height = 680, Content = view };
        w.Show(); vm.Open(); Ui.Pump();
        Assert.Empty(asked);
        Assert.DoesNotContain(All<WarpStrip>(view), s => s.Runs);
        vm.ShowWarp = true; Ui.Pump();
        var strips = All<WarpStrip>(view);
        Assert.True(strips.Length > 3 && strips.All(s => s.Runs));
        Assert.InRange(asked.Count, strips.Length, 60);   // not all 200 themes
        Assert.DoesNotContain("PICTURE", asked);
        vm.Search = "WordA"; Ui.Pump();
        Assert.All(All<WarpStrip>(view), s => Assert.True(s.Runs));
        vm.ShowWarp = false; Ui.Pump();
        Assert.DoesNotContain(All<WarpStrip>(view), s => s.Runs);
        // Less motion: the button says why it is off.
        MotionPreference.Forced = true;
        vm.Open(); Ui.Pump();
        var button = All<Control>(view).Single(c => c.Name == "ShowWarpButton");
        Assert.False(button.IsEnabled);
        Assert.Contains("less motion", (string)ToolTip.GetTip(button)!);
        w.Close();
        // A gallery without a source has no such button.
        Assert.False(new ThemeGalleryViewModel(_ => [], () => FractalType.Mandelbrot, () => null, _ => { }, _ => { }, null).HasShowWarp);
    });

    [Fact]
    public void The_Themes_Of_A_Region_Move_While_Its_Cycle_Is_On() => Ui.Run(() =>
    {
        MotionPreference.Forced = false;
        var live = new FractalViewState { FractalType = FractalType.AcidWarp };
        using var host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), live, 320, 200, ColorPalette.BuiltIns[0]);
        var service = new HostColorThemeService(host);
        string theme = service.EnumerateThemeInfos(null)[0].Name;
        var vm = new RegionEditorViewModel(service, new RegionEditModel { OriginalName = "R", Name = "R", FractalTypeName = nameof(FractalType.AcidWarp), CuratedThemes = [theme] }, () => live);
        var w = new Window { Width = 1180, Height = 720, Content = new RegionEditorView(), DataContext = vm };
        w.Show(); Ui.Pump();
        Assert.True(vm.ShowCycleToggle);
        vm.CycleEnabled = false; Ui.Pump();
        var strips = All<WarpStrip>(w);
        Assert.NotEmpty(strips);
        Assert.DoesNotContain(strips, s => s.Runs);
        vm.CycleEnabled = true; Ui.Pump();
        Assert.All(strips, s => Assert.True(s.Runs));
        Picture(w, "region-cycle");
        vm.CycleEnabled = false; Ui.Pump();
        Assert.DoesNotContain(strips, s => s.Runs);
        w.Close();
        if (Folder == null) return;
        var gallery = new ThemeGalleryViewModel(service.EnumerateThemeInfos, () => FractalType.Mandelbrot, () => theme, _ => { }, _ => { }, null) { WarpSource = service.SampleWarp };
        var g = new Window { Width = 1040, Height = 680, Content = new ThemePickerView { DataContext = gallery } };
        g.Show(); gallery.Open(); Ui.Pump();
        Picture(g, "gallery-still");
        gallery.ShowWarp = true; Ui.Pump();
        Picture(g, "gallery-warp");
        g.Close();
    });

    private static void Wait(Func<bool> done, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(done))] string what = "")
    {
        for (var t = System.Diagnostics.Stopwatch.StartNew(); !done() && t.ElapsedMilliseconds < 8000;)
        {
            // Timers run in a loop of the dispatcher only.
            var frame = new DispatcherFrame();
            DispatcherTimer.RunOnce(() => frame.Continue = false, TimeSpan.FromMilliseconds(20));
            Dispatcher.UIThread.PushFrame(frame);
            Ui.Pump();
        }
        Assert.True(done(), what);
    }

    [Fact]
    public void The_Ascii_Preview_Is_The_Picture_With_The_Effects_And_Rests_When_Nothing_Moves() => Ui.Run(() =>
    {
        MotionPreference.Forced = false;
        using var host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.5, Zoom = 1 }, 320, 200, ColorPalette.BuiltIns[0]) { ShowWatermark = false };
        var vm = new AsciiFxPanelViewModel { PreviewHost = () => host };
        var w = AsciiFxPanelView.CreateWindow(vm);
        w.Show(); Ui.Pump();
        host.Trigger();
        var p = w.GetVisualDescendants().OfType<AsciiFxPreview>().Single();
        Wait(() => !p.Shown.IsEmpty);
        Assert.False(p.Runs);
        var view = p.GetVisualDescendants().OfType<AsciiView>().Single();
        AsciiFrame Live(AsciiFxSettings? fx) => host.RenderLastFrameAscii(p.Shown.Cols, view.CellAspect, true, false, false, fx: fx)!.Value;
        void Same(AsciiFrame want) { Assert.Equal(want.Rows, p.Shown.Rows); Assert.Equal(want.Glyphs, p.Shown.Glyphs); Assert.Equal(want.Colors, p.Shown.Colors); }
        Same(Live(null));
        vm.Invert = true; Ui.Pump();
        Same(Live(vm.Snapshot()));
        Assert.False(p.Runs);   // it does not move
        vm.HueCycle = true; Ui.Pump();
        Assert.True(p.Runs);
        var first = p.Shown.Colors;
        Wait(() => !p.Shown.Colors.SequenceEqual(first));
        Picture(w, "ascii-preview");
        // Rain has a state: that of the live view goes on as if there were no preview.
        vm.HueCycle = vm.Invert = false; vm.MatrixRain = true;
        vm.WantsPreview = false; Ui.Pump();
        Assert.False(p.Runs);
        vm.WantsPreview = true; Ui.Pump();
        Assert.True(p.Runs);
        vm.ShownOnPicture = true; Ui.Pump();
        Assert.False(p.Runs);
        vm.ShownOnPicture = false; Ui.Pump();
        MotionPreference.Forced = true;
        vm.MatrixRainDensity = 0.5; Ui.Pump();
        Assert.False(p.Runs);
        w.Close();
    });
}
