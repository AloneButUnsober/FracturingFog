// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2433 (U-S1): can Avalonia draw FF's rendered picture itself? RenderSurfaceProbe [words].
// Default: about a minute and a half; "all": about four minutes. See Docs/Technical/Render-Surface-Spike.md.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Themes.Fluent;

namespace FracturingFog.Probes.RenderSurface;

internal static class Program
{
    public static string[] Words = [];
    private static int s_bad;

    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);

    [STAThread]
    public static int Main(string[] args)
    {
        Words = args.Length > 0 ? args : ["info", "pixels", "pace", "slow", "overlay", "adapter", "lost", "fallback"];
        if (Words.Contains("all")) Words = ["info", "pixels", "scale", "overlay", "adapter", "exports", "lost", "lock", "fallback", "pace", "slow", "stall", "big", "size", "cost", "busy", "idle"];
        var b = AppBuilder.Configure<App>().UsePlatformDetect();
        var o = new Win32PlatformOptions();
        if (Environment.GetEnvironmentVariable("FF_RSP_COMPOSITION") is { Length: > 0 } cm) o.CompositionMode = [Enum.Parse<Win32CompositionMode>(cm, true), Win32CompositionMode.RedirectionSurface];
        if (Environment.GetEnvironmentVariable("FF_RSP_RENDERING") is { Length: > 0 } rm) o.RenderingMode = [Enum.Parse<Win32RenderingMode>(rm, true)];
        // FF's adapter rule, so both sides use one card on a machine with two.
        long want = FracturingFog.Rendering.D3DAdapters.Choose() is { Index: int i } ? FracturingFog.Rendering.D3DAdapters.List()[i].Luid : 0;
        o.GraphicsAdapterSelectionCallback = list => { for (int k = 0; k < list.Count; k++) if (list[k].DeviceLuid is { } l && BitConverter.ToInt64(l) == want) return k; return 0; };
        if (Words.Contains("defaultadapter")) o.GraphicsAdapterSelectionCallback = null;
        b.With(o).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
        return 0;
    }

    public static void Ok(bool ok, string what) { if (!ok) s_bad++; Console.WriteLine($"  {(ok ? "ok  " : "BAD ")} {what}"); }
    public static void Say(string s) => Console.WriteLine(s);

    private sealed class App : Application
    {
        public override void Initialize() => Styles.Add(new FluentTheme());

        public override void OnFrameworkInitializationCompleted()
        {
            timeBeginPeriod(1);
            var life = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
            _ = Task.Run(async () =>
            {
                try { await Tests.Run(Words); Say(s_bad == 0 ? "\nnothing wrong" : $"\n{s_bad} thing(s) wrong (see BAD)"); }
                catch (Exception ex) { Say("FAILED " + ex); }
                Dispatcher.UIThread.Post(() => life.Shutdown());
            });
            base.OnFrameworkInitializationCompleted();
        }
    }
}

/// <summary>A window with a strip for the UI pulse on top and one route's view below it.</summary>
internal sealed class Stage : IDisposable
{
    public readonly Window Win;
    public readonly Grid Area = new();
    private readonly UiPulse _pulse = new() { Width = Marker.Width, Height = Marker.Rows };
    private readonly Canvas _strip;
    public int PxW, PxH, PxX, PxY;
    /// <summary>Screen pixels in one Avalonia unit (1.5 on a screen set to 150 %). All sizes here are screen pixels.</summary>
    public double K = 1;

    private struct Rect4 { public int L, T, R, B; }
    [DllImport("user32.dll")] private static extern IntPtr SendMessageW(IntPtr h, uint msg, IntPtr w, ref Rect4 rect);

    /// <summary>UI thread, window open: undo the screen's scale. FF_RSP_DPI=144 pretends a screen at 150 %.</summary>
    private void Fit(int w, int h)
    {
        if (int.TryParse(Environment.GetEnvironmentVariable("FF_RSP_DPI"), out int dpi) && Win.TryGetPlatformHandle() is { } hw)
        {
            var r = new Rect4 { L = Win.Position.X, T = Win.Position.Y, R = Win.Position.X + w, B = Win.Position.Y + h };
            SendMessageW(hw.Handle, 0x02E0, dpi | dpi << 16, ref r);   // WM_DPICHANGED
        }
        K = Win.RenderScaling;
        Win.Width = w / K; Win.Height = (h + 32) / K;
        _strip.Height = 32 / K; Canvas.SetLeft(_pulse, 16 / K); Canvas.SetTop(_pulse, 8 / K); _pulse.Scale(K);
    }

    private Stage(int w, int h, int x, int y)
    {
        var strip = _strip = new Canvas { Height = 32, Background = Brushes.DimGray };
        Canvas.SetLeft(_pulse, 16); Canvas.SetTop(_pulse, 8);
        strip.Children.Add(_pulse);
        var t = new TextBlock { Text = "Fracturing Fog render surface probe (#2433): closes by itself", Foreground = Brushes.White };
        Canvas.SetLeft(t, 300); Canvas.SetTop(t, 6); strip.Children.Add(t);
        var g = new DockPanel();
        DockPanel.SetDock(strip, Dock.Top); g.Children.Add(strip); g.Children.Add(Area);
        Win = new Window
        {
            Title = "Render surface probe", Width = w, Height = h + 32, Position = new PixelPoint(x, y), WindowStartupLocation = WindowStartupLocation.Manual,
            WindowDecorations = WindowDecorations.None, Topmost = true, ShowActivated = false, CanResize = false, Content = g, Background = Brushes.Orange,   // not black: a see-through picture must show
        };
    }

    public static async Task<Stage> Open(IRoute? route, Desktop? desk, int w = 1600, int h = 900, int x = 40, int y = 40, Control? view = null)
    {
        var s = await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var st = new Stage(w, h, x, y);
            st.Area.Children.Add(view ?? route!.View);
            st.Win.Show();
            st.Fit(w, h);
            return st;
        });
        if (route != null && view == null) await route.Ready.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(400);
        await s.Place(desk);
        return s;
    }

    public async Task Place(Desktop? desk)
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            double k = Win.RenderScaling;
            var p = Area.PointToScreen(new Point(0, 0));
            (PxX, PxY) = (p.X, p.Y);
            (PxW, PxH) = ((int)Math.Round(Area.Bounds.Width * k), (int)Math.Round(Area.Bounds.Height * k));
        });
        if (desk == null) return;
        desk.Watch(0, PxX + Marker.X, PxY + Marker.Y);
        desk.Watch(1, PxX + 16, PxY - 24);
    }

    public void Dispose() => Dispatcher.UIThread.InvokeAsync(() => { Area.Children.Clear(); Win.Close(); }).GetAwaiter().GetResult();
}
