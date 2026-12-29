// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Probes/ToolWindowProbe.cs
//
// #2471 — tool windows with FF's own title bar, in the whole application on a real desktop: what only
// the system can say. It is asked what it takes each spot of a window for (WM_NCHITTEST) and which
// windows it keeps on top (WS_EX_TOPMOST). Buttons are pressed by messages to the window, not by moving
// the user's mouse. Everything else about the bar is in UI.Tests/ToolWindowTests.cs.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FracturingFog.Abstractions;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;

namespace FracturingFog;

[SupportedOSPlatform("windows")]
internal static class ToolWindowProbe
{
    private static int s_bad;
    private static string? s_shots;

    /// <summary>Call before the shell starts; the probe closes it and sets the exit code.</summary>
    public static void Arm(string[] args)
    {
        string temp = Path.Combine(Path.GetTempPath(), "FracturingFog.ToolWindowProbe", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        AppDataPaths.SetProcessRootOverride(temp);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(temp, recursive: true); } catch { } };
        FfmpegPreferences.Instance.Election = FfmpegUserElection.Manual;   // no question about FFmpeg over the window
        s_shots = args.Skip(1).FirstOrDefault(a => a.StartsWith("shots=", StringComparison.Ordinal))?[6..];
        new Thread(() =>
        {
            try { Drive(); }
            catch (Exception ex) { Ok(false, "the probe itself failed: " + ex); }
            Say(s_bad == 0 ? "\nRESULT: PASS" : $"\nRESULT: {s_bad} BAD");
            Environment.ExitCode = s_bad == 0 ? 0 : 1;
            // A shell that does not close must not leave the probe behind.
            new Thread(() => { Thread.Sleep(15000); Environment.Exit(3); }) { IsBackground = true }.Start();
            Dispatcher.UIThread.Post(() => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown(Environment.ExitCode));
        }) { IsBackground = true, Name = "tool window probe" }.Start();
    }

    private static void Say(string s) => Console.WriteLine(s);
    private static void Ok(bool ok, string what) { if (!ok) s_bad++; Say($"  {(ok ? "ok " : "BAD")} {what}"); }
    private static T Ui<T>(Func<T> f) => Dispatcher.UIThread.InvokeAsync(f).GetAwaiter().GetResult();
    private static void Ui(Action f) => Dispatcher.UIThread.InvokeAsync(f).GetAwaiter().GetResult();
    private static void Settle() { Thread.Sleep(350); Ui(() => { }); }

    private static bool Until(Func<bool> done, int ms)
    {
        for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < ms; Thread.Sleep(15)) if (done()) return true;
        return done();
    }

    private static void Drive()
    {
        Say("Tool windows, whole application (#2471)");
        // Not the dispatcher before the application exists: the first thread to ask becomes the UI thread.
        if (!Until(() => Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime, 30000)
            || !Until(() => Ui(() => Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow { DataContext: ShellViewModel } }), 40000))
        { Ok(false, "the main window did not come up"); return; }
        var main = Ui(() => ((IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).MainWindow!);
        var shell = Ui(() => (ShellViewModel)main.DataContext!);
        Settle();

        PanelHostWindow Tool(WindowRole role)
        {
            Ui(() => { WindowService.Open(role); });
            Until(() => Ui(() => WindowService.Find(role) is PanelHostWindow { IsVisible: true }), 5000);
            Settle();
            return (PanelHostWindow)Ui(() => WindowService.Find(role))!;
        }
        var scene = Tool(WindowRole.SceneEditor);
        var theme = Tool(WindowRole.ColorThemeEditor);

        foreach (double scale in new[] { 1.0, 0.8, 1.5, 2.0 })
        {
            Say($"\nUI scale {scale * 100:0} %");
            Ui(() => { UiScaleService.Set(scale); theme.Width = 1000 * scale; theme.Height = 480 * scale; theme.Position = new PixelPoint(60, 40); });
            Settle();
            Spots(theme, scale);
            Shot(theme, $"theme-{scale * 100:0}");
        }
        Ui(UiScaleService.Reset);
        Settle();

        Say("\nButtons");
        var before = Ui(() => (theme.Position, theme.ClientSize));
        Press(theme, "Maximise"); Ok(Ui(() => theme.WindowState) == WindowState.Maximized, "Maximise");
        Ok(Ui(() => Button(theme, "Restore").PointToScreen(default).Y >= theme.Screens.ScreenFromWindow(theme)!.WorkingArea.Y), "the bar of a maximised window is on the screen");
        Press(theme, "Restore"); Ok(Ui(() => (theme.Position, theme.ClientSize)) == before, "Restore: same place and size");
        double wide = Ui(() => scene.ClientSize.Width);
        Press(scene, "Compact"); Ok(Ui(() => scene.IsCompact), $"Compact: {Ui(() => scene.ClientSize)}"); Shot(scene, "scene-compact");
        Press(scene, "Compact"); Ok(Math.Abs(Ui(() => scene.ClientSize.Width) - wide) < 1, $"and back: {Ui(() => scene.ClientSize)}"); Shot(scene, "scene");
        Press(scene, "Minimise"); Ok(Ui(() => scene.WindowState) == WindowState.Minimized, "Minimise");
        Ui(() => scene.WindowState = WindowState.Normal); Settle();

        Say("\nOn top (what Windows says)");
        void Top(string after, bool m, bool s, bool t)
        {
            Settle();
            var (a, b, c) = Ui(() => (IsTop(main), IsTop(scene), IsTop(theme)));
            Ok((a, b, c) == (m, s, t), $"{after}: render window {a}, Scene Editor {b}, Color Theme Editor {c}" + ((a, b, c) == (m, s, t) ? "" : $" (wanted {m}, {s}, {t})"));
        }
        Top("at the start", false, false, false);
        Press(scene, "Pin"); Top("Scene Editor pinned", false, true, false);
        Press(theme, "Pin"); Top("both pinned", false, true, true);
        Press(theme, "Pin"); Top("one unpinned", false, true, false);
        Ui(() => shell.IsRenderTopmost = true); Top("render window On Top", true, true, true);
        Press(scene, "Pin"); Top("unpinned under On Top", true, true, true);
        Press(theme, "Pin"); Ui(() => shell.IsRenderTopmost = false); Top("On Top off again", false, false, true);
        Press(theme, "Pin"); Top("nothing left", false, false, false);

        Say("\nA saved workspace");
        Ui(() => { UiScaleService.Set(1.25); });
        Settle();
        Ui(() => { theme.Position = new PixelPoint(120, 90); theme.Width = 900; theme.Height = 800; });
        Settle();
        var saved = Ui(() => WorkspaceService.Capture("probe", shell));
        var at = Ui(() => (theme.Position, theme.ClientSize));
        int height = saved.Satellites.First(x => x.Role == WindowRole.ColorThemeEditor).Height;
        Ok(height == 760, $"window 800 high, saved as {height} without the bar");
        Ui(() => { theme.Position = new PixelPoint(300, 200); theme.Width = 700; theme.Height = 500; UiScaleService.Reset(); });
        Settle();
        Ui(() => WorkspaceService.Restore(saved, shell));
        Thread.Sleep(1200); Settle();
        var now = Ui(() => (theme.Position, theme.ClientSize));
        Ok(now == at, $"restored to {now}" + (now == at ? "" : $", was {at}"));
        Ui(UiScaleService.Reset);
        Settle();

        Say("\nA hand on the edge, then another UI scale (#825)");
        var own = Ui(() => theme.ClientSize);
        Ui(() => Pull(theme, 90, 60));
        Settle();
        var pulled = Ui(() => theme.ClientSize);
        Ok(pulled.Width > own.Width + 50 && pulled.Height > own.Height + 30, $"pulled from {own} to {pulled}");
        Ui(() => UiScaleService.Set(1.25)); Settle();
        Near(pulled * 1.25, "at 125 %");
        Ui(() => theme.WindowState = WindowState.Maximized); Settle();
        Ui(() => theme.WindowState = WindowState.Normal); Settle();
        Ui(() => UiScaleService.Set(3)); Settle();
        Say($"      at the largest scale the screen allows {Ui(() => theme.ClientSize)}");
        Ui(UiScaleService.Reset); Settle();
        Near(pulled, "maximised once, then the largest scale and back to 100 %");
        void Near(Size want, string what)
        {
            var got = Ui(() => theme.ClientSize);
            Ok(Math.Abs(got.Width - want.Width) <= 2 && Math.Abs(got.Height - want.Height) <= 2, $"{what}: {got}, wanted {want}");
        }

        // Opened while the screen is too small for it (a limit stands in for the small screen).
        Ui(() => { theme.Hide(); UiScaleService.Set(2); theme.MaxWidth = 1300; theme.Show(main); }); Settle();
        double got2 = Ui(() => theme.ClientSize.Width);
        Ui(() => { theme.MaxWidth = double.PositiveInfinity; UiScaleService.Reset(); }); Settle();
        Ok(got2 < pulled.Width * 2 - 50, $"opened at 200 % with no room for {pulled.Width * 2}: {got2} wide");
        Near(pulled, "back to 100 %");

        Press(theme, "Close"); Ok(!Ui(() => theme.IsVisible), "Close");
    }

    private static void Spots(PanelHostWindow w, double scale)
    {
        var (at, client, dpi) = Ui(() => (w.PointToScreen(default), w.ClientSize, w.RenderScaling));
        int X(double x) => at.X + (int)(x * dpi);
        int Y(double y) => at.Y + (int)(y * dpi);
        double bar = 32 * scale;
        Expect("name", 2, X(60), Y(bar / 2));
        Expect("bar, last row", 2, X(200), Y(bar) - 3);
        Expect("first row of the panel", 1, X(200), Y(bar) + 2);
        Expect("middle of the panel", 1, X(client.Width / 2), Y(client.Height / 2));
        Expect("top edge", 12, X(200), Y(0) + 1);
        Expect("left edge", 10, X(0) - 4, Y(client.Height / 2));
        Expect("right edge", 11, X(client.Width) + 3, Y(client.Height / 2));
        Expect("bottom edge", 15, X(client.Width / 2), Y(client.Height) + 3);
        Expect("bottom right corner", 17, X(client.Width) + 3, Y(client.Height) + 3);
        foreach (var (name, code) in new[] { ("Compact", 1), ("Pin", 1), ("Help", 1), ("Minimise", 8), ("Maximise", 9), ("Close", 20) })
        {
            var p = Ui(() => Middle(Button(w, name)));
            Expect(name, code, p.X, p.Y);
        }

        void Expect(string spot, int code, int x, int y)
        {
            int got = Ui(() => (int)SendMessage(Handle(w), HitTest, 0, Pack(x, y)));
            if (got != code) Ok(false, $"{spot}: Windows says {Area(got)}, wanted {Area(code)}");
            else s_right.Add(spot);
        }
        Ok(s_right.Count == 15, $"{s_right.Count} of 15 spots are what they look like");
        s_right.Clear();
    }

    private static readonly List<string> s_right = [];

    private static string Area(int code) => code switch
    {
        0 => "nothing", 1 => "content", 2 => "title bar", 8 => "minimise", 9 => "maximise", 10 => "left edge", 11 => "right edge",
        12 => "top edge", 13 => "top left", 14 => "top right", 15 => "bottom edge", 16 => "bottom left", 17 => "bottom right", 20 => "close",
        _ => code.ToString(),
    };

    private static Button Button(Window w, string name)
        => w.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("bar") && b.IsVisible && AutomationProperties.GetName(b) == name);

    private static PixelPoint Middle(Control c) => c.PointToScreen(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2));

    /// <summary>The messages Windows sends for a click there.</summary>
    private static void Press(Window w, string name)
    {
        Ui(() =>
        {
            var h = Handle(w);
            var p = Middle(Button(w, name));
            var area = SendMessage(h, HitTest, 0, Pack(p.X, p.Y));
            if (area == 1)
            {
                var q = p; ScreenToClient(h, ref q);
                foreach (var (m, keys) in new[] { (0x200u, 0), (0x201u, 1), (0x202u, 0) }) SendMessage(h, m, keys, Pack(q.X, q.Y));
            }
            else foreach (uint m in new[] { 0xA0u, 0xA1u, 0xA2u }) SendMessage(h, m, area, Pack(p.X, p.Y));
        });
        Settle();
    }

    /// <summary>What Windows sends while an edge is pulled, between the two messages that say it is a hand.</summary>
    private static void Pull(Window w, int dx, int dy)
    {
        var h = Handle(w);
        GetWindowRect(h, out var r);
        SendMessage(h, 0x231, 0, 0);
        for (int i = 1; i <= 3; i++) SetWindowPos(h, 0, 0, 0, r.Right - r.Left + dx * i / 3, r.Bottom - r.Top + dy * i / 3, 0x2 | 0x4 | 0x10);
        SendMessage(h, 0x232, 0, 0);
    }

    private static void Shot(Window w, string name)
    {
        if (s_shots == null) return;
        Directory.CreateDirectory(s_shots);
        Ui(() =>
        {
            using var b = new RenderTargetBitmap(PixelSize.FromSize(w.ClientSize, w.RenderScaling), new Vector(96, 96) * w.RenderScaling);
            b.Render(w);
            b.Save(Path.Combine(s_shots, name + ".png"), new PngBitmapEncoderOptions());
        });
    }

    private const uint HitTest = 0x84;
    private static nint Pack(int x, int y) => (nint)((y << 16) | (x & 0xFFFF));
    private static nint Handle(Window w) => w.TryGetPlatformHandle()!.Handle;
    private static bool IsTop(Window w) => (GetWindowLongPtr(Handle(w), -20) & 8) != 0;

    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint h, uint m, nint w, nint l);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint h, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out Frame r);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint flags);
    private struct Frame { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool ScreenToClient(nint h, ref PixelPoint p);
}
