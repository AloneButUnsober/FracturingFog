// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2439 — the whole application with the picture drawn by Avalonia and with the native window:
//   --rendersurfaceprobe [shots=folder] [only=docked|overlay|pickers|toolbox|studio|region|watermark|colorgen|asciifx|previews|scenetext]
// Starts the real shell on settings of its own (nothing of the user's is written; only the saved calculators
// in %LOCALAPPDATA% are read), drives it with window messages to itself (the mouse pointer is left alone) and compares, on both ways and while changing
// over: the picture on the screen with the frame FF calculated, how far a drag moves the view, the frames
// a second during the drag, the right-click menu, colour inspection, and a driver reset. Then the same with
// the render docked in the Color Theme Editor (#2467), and the render window put away and fetched back.
// Then Math Studio's tools and the status line on the picture (#2472): where they are, whether the pointer
// gets to them and to the picture beside them, and what they cost a drag, with and without the blur.
// Without a visible desktop (locked, remote window minimised) the parts that look at the screen are skipped.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FracturingFog.Abstractions;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;
using SkiaSharp;

namespace FracturingFog;

internal static class RenderSurfaceAppProbe
{
    private static int s_bad;
    private static string? s_shots;
    private static string? s_only;

    private static bool Part(string name) => s_only == null || s_only == name;

    /// <summary>Call before the shell starts; the probe closes it and sets the exit code.</summary>
    public static void Arm(string[] args)
    {
        string temp = Path.Combine(Path.GetTempPath(), "FracturingFog.RenderSurfaceProbe", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        AppDataPaths.SetProcessRootOverride(temp);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(temp, recursive: true); } catch { } };
        FfmpegPreferences.Instance.Election = FfmpegUserElection.Manual;   // no question about FFmpeg over the window
        s_shots = args.Skip(1).FirstOrDefault(a => a.StartsWith("shots=", StringComparison.Ordinal))?[6..];
        s_only = args.FirstOrDefault(a => a.StartsWith("only=", StringComparison.Ordinal))?[5..];
        new Thread(() =>
        {
            try { Drive().GetAwaiter().GetResult(); }
            catch (Exception ex) { Ok(false, "the probe itself failed: " + ex); }
            Say(s_bad == 0 ? "\nRESULT: PASS" : $"\nRESULT: {s_bad} BAD");
            Environment.ExitCode = s_bad == 0 ? 0 : 1;
            // A shell that does not close must not leave the probe behind.
            new Thread(() => { Thread.Sleep(15000); Environment.Exit(3); }) { IsBackground = true }.Start();
            Dispatcher.UIThread.Post(() => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown(Environment.ExitCode));
        }) { IsBackground = true, Name = "render surface probe" }.Start();
    }

    private static void Say(string s) => Console.WriteLine(s);
    private static void Ok(bool ok, string what) { if (!ok) s_bad++; Say($"  {(ok ? "ok " : "BAD")} {what}"); }
    private static T Ui<T>(Func<T> f) => Dispatcher.UIThread.InvokeAsync(f).GetAwaiter().GetResult();
    private static void Ui(Action f) => Dispatcher.UIThread.InvokeAsync(f).GetAwaiter().GetResult();

    private static bool Until(Func<bool> done, int ms)
    {
        for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < ms; Thread.Sleep(15)) if (done()) return true;
        return done();
    }

    private static MainWindow s_win = null!;
    private static RenderSurfaceView s_view = null!;
    private static FractalRenderHost s_host = null!;
    private static IntPtr s_top;

    private static async Task Drive()
    {
        Say("Render surface, whole application (#2439)");
        // Not the dispatcher before the application exists: the first thread to ask becomes the UI thread.
        if (!Until(() => Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime, 30000)
            || !Until(() => Ui(() => Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow { DataContext: ShellViewModel } }), 40000))
        { Ok(false, "the main window did not come up"); return; }
        int landed = 0;
        Ui(() =>
        {
            s_win = (MainWindow)((IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).MainWindow!;
            s_view = s_win.FindControl<RenderSurfaceView>("GpuSurface")!;
            s_host = (FractalRenderHost)((ShellViewModel)s_win.DataContext!).Main.RenderHost;
            s_host.FrameLanded += (_, _) => Interlocked.Increment(ref landed);
            s_win.Topmost = true;
            s_top = s_win.TryGetPlatformHandle()!.Handle;
        });
        Until(() => landed > 0, 20000); Settle();
        bool screen = DesktopVisible();
        Say($"  {Ui(() => ((ShellViewModel)s_win.DataContext!).RendererDescription)}; view {s_view.PixelWidth}x{s_view.PixelHeight}, scale {Ui(() => s_win.RenderScaling)}" + (screen ? "" : "; NO VISIBLE DESKTOP: what the screen shows is not checked"));
        bool started = s_view.DrawsPictures;
        Ok(started == RenderSurfaceExpected(), $"starts {(started ? "drawn by Avalonia" : "in the native window")}, as FF_RENDER_SURFACE={Environment.GetEnvironmentVariable("FF_RENDER_SURFACE") ?? "auto"} says");

        var moved = new Dictionary<bool, (double, double)>();
        foreach (bool draws in s_only != null ? [] : new[] { true, false, true })
        {
            var t = Stopwatch.StartNew();
            Ui(() => s_view.Use(new RenderSurfacePolicy(draws ? RenderSurfaceChoice.Composition : RenderSurfaceChoice.Native, true)));
            long took = t.ElapsedMilliseconds;
            Say($"\n{(draws ? "Drawn by Avalonia" : "Native window")} (changing over took the UI {took} ms)");
            if (screen) Screen("right after the change, before a new frame", $"{(draws ? "avalonia" : "native")}-changed");
            Settle();
            Size(draws, "at rest");
            if (screen) Screen("at rest", $"{(draws ? "avalonia" : "native")}-rest");
            Drag(draws, moved, () => landed);
            if (screen) Screen("after the drag", $"{(draws ? "avalonia" : "native")}-dragged");
            Menu(draws);
            if (moved.Count < 2 || !draws) Modes(draws, screen, () => landed);
            if (draws) Inspect("at the end");
        }
        foreach (bool draws in Part("docked") ? new[] { true, false } : []) Docked(draws, screen, () => landed);
        if (Part("overlay")) Overlay(screen, () => landed);
        if (Part("pickers")) Pickers(screen);
        if (Part("toolbox")) Toolbox(screen);
        if (Part("studio")) Studio(screen);
        if (Part("region")) Regions(screen);
        if (Part("watermark")) Watermarks(screen);
        if (Part("colorgen")) ColorGen(screen);
        if (Part("asciifx")) AsciiFx(screen);
        if (Part("previews")) Previews(screen, () => landed);
        if (Part("scenetext")) SceneText(screen);
        if (s_only != null) return;
        Ui(() => s_view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Composition, true)));
        Settle();
        Ok(Math.Abs(moved[true].Item1 - moved[false].Item1) + Math.Abs(moved[true].Item2 - moved[false].Item2) < 1e-6, $"the same drag moves the view equally far on both ways ({moved[true].Item1:G6}, {moved[true].Item2:G6})");
        Lost(screen);
        await Task.CompletedTask;
    }

    private static bool RenderSurfaceExpected() => RenderSurfacePolicy.Parse(Environment.GetEnvironmentVariable("FF_RENDER_SURFACE")) != RenderSurfaceChoice.Native;

    private static void Settle()
    {
        int quiet = 0;
        Until(() => (quiet = s_host.IsQuiescent ? quiet + 1 : 0) > 12, 30000);
        Ui(() => { });
        Thread.Sleep(150);
    }

    private static void Size(bool draws, string when)
    {
        s_host.SnapshotFrame(out int w, out int h);
        var (r, _) = ViewRect();
        Ok(w == s_view.PixelWidth && h == s_view.PixelHeight && Math.Abs(r.W - w) <= 1 && Math.Abs(r.H - h) <= 1,
            $"{when}: calculated {w}x{h}, the view says {s_view.PixelWidth}x{s_view.PixelHeight} and covers {r.W}x{r.H} screen pixels");
        // Where the mouse works, in the window's units.
        var (hands, eyes) = Ui(() => { var g = s_win.FindControl<Border>("InputSponge")!; return (g.Bounds, s_view.PictureBounds.Translate((Vector)s_view.Bounds.Position)); });
        Ok(Math.Abs(hands.X - eyes.X) + Math.Abs(hands.Y - eyes.Y) + Math.Abs(hands.Right - eyes.Right) + Math.Abs(hands.Bottom - eyes.Bottom) < 1, $"{when}: the pointer works on all of the picture ({hands.Width:0}x{hands.Height:0} of {eyes.Width:0}x{eyes.Height:0})");
        bool native = IsWindowVisible(s_view.Handle);
        Ok(native == !draws, $"{when}: the native window is {(native ? "visible" : "hidden")}");
    }

    private struct Box { public int X, Y, W, H; }

    // The view on the screen, and its place in the top window.
    private static (Box Screen, Box Client) ViewRect() => Ui(() =>
    {
        double k = s_win.RenderScaling;
        var at = s_view.TranslatePoint(default, s_win)!.Value;
        var p = s_view.PointToScreen(default);
        int w = (int)Math.Round(s_view.Bounds.Width * k), h = (int)Math.Round(s_view.Bounds.Height * k);
        return (new Box { X = p.X, Y = p.Y, W = w, H = h }, new Box { X = (int)Math.Round(at.X * k), Y = (int)Math.Round(at.Y * k), W = w, H = h });
    });

    // ── the screen ──────────────────────────────────────────────────────

    private static uint[] Grab(Box b)
    {
        IntPtr dc = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(dc), bmp = CreateCompatibleBitmap(dc, b.W, b.H), old = SelectObject(mem, bmp);
        var px = new uint[b.W * b.H];
        try
        {
            BitBlt(mem, 0, 0, b.W, b.H, dc, b.X, b.Y, 0x00CC0020 | 0x40000000);
            var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = b.W, biHeight = -b.H, biPlanes = 1, biBitCount = 32 };
            SelectObject(mem, old);
            GetDIBits(mem, bmp, 0, (uint)b.H, px, ref bi, 0);
        }
        finally { DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, dc); }
        return px;
    }

    private static void Screen(string when, string name, Box? at = null)
    {
        var frame = s_host.SnapshotPresentedFrame(out int w, out int h);
        var r = at ?? ViewRect().Screen;
        if (w != r.W || h != r.H) { Ok(false, $"{when}: the frame is {w}x{h}, the view {r.W}x{r.H}"); return; }
        int bad = 0; uint[] got = [];
        // The desktop is put together a refresh or two later.
        Until(() =>
        {
            got = Grab(r); bad = 0;
            for (int i = 0; i < got.Length; i++) if (((got[i] ^ frame[i]) & 0xFFFFFF) != 0) bad++;
            return bad == 0;
        }, 1200);
        string where = "";
        if (bad > 0)
        {
            var off = Enumerable.Range(0, got.Length).Where(i => ((got[i] ^ frame[i]) & 0xFFFFFF) != 0).ToArray();
            where = $", between {off.Min(i => i % r.W)}, {off.Min(i => i / r.W)} and {off.Max(i => i % r.W)}, {off.Max(i => i / r.W)}";
        }
        Ok(bad == 0, $"{when}: {bad} of {got.Length} pixels on the screen differ from the calculated frame{where}");
        if (s_shots == null) return;
        Directory.CreateDirectory(s_shots);
        for (int i = 0; i < got.Length; i++) got[i] |= 0xFF000000u;
        using var bmp = new SKBitmap(new SKImageInfo(r.W, r.H, SKColorType.Bgra8888, SKAlphaType.Opaque));
        Marshal.Copy((int[])(object)got, 0, bmp.GetPixels(), got.Length);
        using var file = File.Create(Path.Combine(s_shots, name + ".png"));
        bmp.Encode(file, SKEncodedImageFormat.Png, 90);
    }

    // ── the mouse ───────────────────────────────────────────────────────

    // Messages to whichever window gets the mouse, in its own coordinates.
    private static void Send(bool draws, uint msg, int keys, int x, int y)
    {
        var (_, c) = ViewRect();
        if (draws) { x += c.X; y += c.Y; }
        PostMessageW(draws ? s_top : s_view.Handle, msg, keys, (IntPtr)((y << 16) | (x & 0xFFFF)));
    }

    private static void Drag(bool draws, Dictionary<bool, (double, double)> moved, Func<int> landed)
    {
        var state = s_host.ViewState;
        Ui(() => { state.CenterX = -0.5; state.CenterY = 0; state.Zoom = 1; s_host.Trigger(); });
        Settle();
        double x0 = state.CenterX, y0 = state.CenterY;
        int w = s_view.PixelWidth, h = s_view.PixelHeight, x = w / 2, y = h / 2, n0 = landed();
        var t = Stopwatch.StartNew();
        Send(draws, 0x0201, 1, x, y);
        const int steps = 120;
        for (int i = 1; i <= steps; i++) { Thread.Sleep(8); Send(draws, 0x0200, 1, x + i, y + i / 2); }
        double seconds = t.Elapsed.TotalSeconds;
        int frames = landed() - n0;
        Send(draws, 0x0202, 0, x + steps, y + steps / 2);
        Settle();
        double pitch = ViewCamera.PixelPitch(w, h, 1), dx = (state.CenterX - x0) / pitch, dy = (state.CenterY - y0) / pitch;
        moved[draws] = (dx, dy);
        double off = Math.Max(Math.Abs(Math.Abs(dx) - steps), Math.Abs(Math.Abs(dy) - steps / 2));
        Ok(off < 0.005, $"a drag of {steps}, {steps / 2} pixels moved the view {dx:0.000}, {dy:0.000} pixels (off by {off:0.00}); {frames / seconds:0} frames a second while dragging");
    }

    private static void Menu(bool draws)
    {
        var sponge = Ui(() => s_win.FindControl<Border>("InputSponge")!);
        int x = s_view.PixelWidth / 3, y = s_view.PixelHeight / 3;
        bool Open() => Ui(() => sponge.ContextMenu?.IsOpen == true);
        Send(draws, 0x0204, 2, x, y); Send(draws, 0x0205, 0, x + 1, y);
        bool click = Until(Open, 1500);
        Ui(() => sponge.ContextMenu?.Close());
        Until(() => !Open(), 1000);
        Send(draws, 0x0204, 2, x, y);
        for (int i = 1; i <= 20; i++) { Thread.Sleep(5); Send(draws, 0x0200, 2, x + 3 * i, y + 2 * i); }
        Send(draws, 0x0205, 0, x + 60, y + 40);
        bool drag = Until(Open, 500);
        Ui(() => sponge.ContextMenu?.Close());
        Ok(click && !drag, $"right click {(click ? "opens" : "does not open")} the menu, a right drag {(drag ? "opens it too" : "does not")}");
        Settle();
    }

    // Everything that moves, hides or resizes the view.
    private static void Modes(bool draws, bool screen, Func<int> landed)
    {
        var shell = Ui(() => (ShellViewModel)s_win.DataContext!);
        void After(string what, bool look = true)
        {
            Settle();
            Size(draws, what);
            if (draws) Inspect(what);
            if (screen && look) Screen(what, $"{(draws ? "avalonia" : "native")}-{what.Replace(' ', '-')}");
        }
        double w0 = Ui(() => s_win.Width), h0 = Ui(() => s_win.Height);
        Ui(() => { s_win.Width = w0 - 213; s_win.Height = h0 - 101; });
        After("a smaller window");
        Ui(() => { s_win.Width = w0; s_win.Height = h0; });
        After("the old size");

        Ui(() => s_win.WindowState = WindowState.Maximized);
        After("maximised", look: false);   // other programs' shadows and notices can lie over the edges of the screen
        Ui(() => s_win.WindowState = WindowState.Normal);
        After("from maximised");

        Ui(() => shell.IsSideBySideMode = true);
        After("side by side");
        Ui(() => shell.IsSideBySideMode = false);
        Ui(() => shell.IsTerminalMode = true);
        Settle();
        int n = landed();
        Ui(() => s_host.Trigger());
        Ok(Until(() => landed() > n, 5000) && !Ui(() => s_view.IsEffectivelyVisible) && !IsWindowVisible(s_view.Handle), "Terminal mode: neither the picture nor the native window shows, and frames still come");
        Ui(() => shell.IsTerminalMode = false);
        After("back from Terminal mode");

        Ui(() => s_win.WindowState = WindowState.Minimized);
        Thread.Sleep(500);
        n = landed();
        var t = Stopwatch.StartNew();
        for (int i = 0; i < 3; i++) { int k = landed(); Ui(() => s_host.Trigger()); Until(() => landed() > k, 5000); }
        Ok(landed() >= n + 3 && t.ElapsedMilliseconds < 5000, $"minimised: three more frames in {t.ElapsedMilliseconds} ms, nobody is held up");
        Ui(() => s_win.WindowState = WindowState.Normal);
        After("restored");
    }

    // ── the render docked in an editor (#2467) ──────────────────────────

    private static void Docked(bool draws, bool screen, Func<int> landed)
    {
        string way = draws ? "avalonia" : "native";
        Say($"\nDocked in the Color Theme Editor, render window {(draws ? "drawn by Avalonia" : "native")}");
        Ui(() => s_view.Use(new RenderSurfacePolicy(draws ? RenderSurfaceChoice.Composition : RenderSurfaceChoice.Native, true)));
        Settle();
        var own = (s_view.PixelWidth, s_view.PixelHeight);
        var life = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        DockedRenderFrame? frame = null;
        void Open() => Ui(() => { ((ShellViewModel)s_win.DataContext!).ShowColorThemeEditorCommand.Execute().Subscribe(); });
        Open();
        bool Found() => Ui(() => (frame = life.Windows.Where(w => w.IsVisible).SelectMany(w => w.GetVisualDescendants().OfType<DockedRenderFrame>()).FirstOrDefault()) != null);
        if (!Until(Found, 5000)) { Ok(false, "the editor did not open"); return; }
        var editor = Ui(() => frame!.Window!);
        var stage = Ui(() => RenderStage.Of(s_win)!);
        Ui(() =>
        {
            editor.Topmost = true;
            editor.Width = 1500; editor.Height = 800;
            editor.Position = new PixelPoint(20, 20);
            frame!.Dock();
        });
        Until(() => Ui(() => frame!.Mirror.Decides), 3000);
        Settle();
        var mirror = Ui(() => frame!.Mirror);
        (int W, int H) Own() => Ui(() => (mirror.ScreenSize.W, mirror.ScreenSize.H));
        Box At() => Ui(() =>
        {
            var v = mirror.GetVisualDescendants().OfType<PictureView>().First();
            var p = v.PointToScreen(default);
            return new Box { X = p.X, Y = p.Y, W = mirror.ScreenSize.W, H = mirror.ScreenSize.H };
        });
        // The controls lie over the picture.
        void Bare(bool bare) => Ui(() => { foreach (var c in new[] { mirror.TopOverlay, mirror.TopRightOverlay, mirror.BottomOverlay, mirror.CornerOverlay }) if (c is Control k) k.Opacity = bare ? 0 : 1; });
        void Same(string what)
        {
            // The editor's own panels still grow after it opened (its histogram comes with the first frame).
            var size = Own();
            var still = Stopwatch.StartNew();
            Ok(Until(() => { var now = Own(); if (now != size) { size = now; still.Restart(); } return still.ElapsedMilliseconds > 700; }, 10000), $"{what}: the editor's layout has come to rest");
            Settle();
            s_host.SnapshotFrame(out int w, out int h);
            Ok((w, h) == Own(), $"{what}: calculated {w}x{h}, the docked view covers {Own().W}x{Own().H} screen pixels");
            if (!screen) return;
            Bare(true);
            Screen(what + ", docked view", $"docked-{way}-{what.Replace(' ', '-')}", At());
            Bare(false);
        }
        Same("docked");
        Ui(() => { editor.Width += 87; editor.Height -= 53; });
        Settle();
        Same("a larger editor");
        var fit = Ui(() => s_view.PictureBounds);
        double wrong = Math.Abs(fit.Width / fit.Height * Own().H / Own().W - 1);
        Ok(wrong < 0.01 && fit.Width <= Ui(() => s_view.Bounds.Width) + 0.5, $"the render window shows it fitted, {fit.Width:0}x{fit.Height:0}");

        var state = s_host.ViewState;
        Ui(() => { state.CenterX = -0.5; state.CenterY = 0; state.Zoom = 1; s_host.Trigger(); });
        Settle();
        var top = Ui(() => editor.TryGetPlatformHandle()!.Handle);
        var c = Ui(() => { var o = mirror.GetVisualDescendants().OfType<PictureView>().First().TranslatePoint(default, editor)!.Value * editor.RenderScaling; return ((int)Math.Round(o.X), (int)Math.Round(o.Y)); });
        void Mouse(uint msg, int keys, int x, int y) => PostMessageW(top, msg, keys, (IntPtr)(((y + c.Item2) << 16) | ((x + c.Item1) & 0xFFFF)));
        const int steps = 120;
        int x0 = Own().W / 2, y0 = Own().H / 2, n0 = landed();
        double cx = state.CenterX, cy = state.CenterY;
        var t = Stopwatch.StartNew();
        Mouse(0x0201, 1, x0, y0);
        for (int i = 1; i <= steps; i++) { Thread.Sleep(8); Mouse(0x0200, 1, x0 + i, y0 + i / 2); }
        double rate = (landed() - n0) / t.Elapsed.TotalSeconds;
        Mouse(0x0202, 0, x0 + steps, y0 + steps / 2);
        Settle();
        double pitch = ViewCamera.PixelPitch(Own().W, Own().H, 1), off = Math.Max(Math.Abs(Math.Abs(state.CenterX - cx) / pitch - steps), Math.Abs(Math.Abs(state.CenterY - cy) / pitch - steps / 2));
        Ok(off < 0.005, $"a drag in the docked view moves it by as much (off by {off:0.00} pixels); {rate:0} frames a second while dragging");
        Same("after the drag");

        // Away and back, every way.
        bool Away() => Ui(() => s_win.WindowState == WindowState.Minimized);
        bool Here() => !Away();
        void Back(string how, Action back, bool docked)
        {
            if (!Until(Away, 3000)) { Ok(false, $"before {how}: the render window did not go away"); return; }
            Settle();
            Same("render window away");
            Ui(back);
            bool ok = Until(Here, 3000);
            Settle();
            s_host.SnapshotFrame(out int w, out int h);
            Ok(ok && (w, h) == (docked ? Own() : own), $"back by {how}: the render is {w}x{h}");
        }
        Ui(() => s_win.WindowState = WindowState.Minimized);
        Thread.Sleep(500);
        Ok(Ui(() => editor.IsVisible) && Ui(() => mirror.Decides), "minimising the render window leaves the editor alone");
        Ui(() => s_win.WindowState = WindowState.Normal);
        Settle();
        // Open tool windows stay where they are when the render window goes, also the one docked beside it.
        Ui(() =>
        {
            var shell = (ShellViewModel)s_win.DataContext!;
            shell.ShowControlCenterCommand.Execute().Subscribe();
            shell.ShowHelpCommand.Execute().Subscribe();
        });
        Window[] Tools() => Ui(() => life.Windows.Where(w => w.IsVisible && w.GetVisualDescendants().Any(v => v is ControlCenterView or HelpCentreView)).ToArray());
        Until(() => Tools().Length == 2, 5000);
        var tools = Tools();
        Ui(() => { foreach (var h in tools) if (h.GetVisualDescendants().OfType<HelpCentreView>().FirstOrDefault()?.DataContext is HelpCentreViewModel m) m.IsDocked = true; });
        Settle();
        PixelPoint[] Places() => Ui(() => tools.Select(w => w.Position).ToArray());
        bool[] Shown() => Ui(() => tools.Select(w => IsWindowVisible(w.TryGetPlatformHandle()!.Handle)).ToArray());
        var places = Places();
        Ui(() => stage.Toggle());
        Until(Away, 3000); Settle();
        Ok(tools.Length == 2 && Shown().All(v => v) && Places().SequenceEqual(places), $"Control Center and the docked Help stay open and in place ({string.Join("; ", places)} then {string.Join("; ", Places())})");
        Ui(() => stage.Toggle());
        Until(Here, 3000); Settle();
        Ok(tools.Length == 2 && Shown().All(v => v) && Ui(() => tools.All(w => w.Owner == s_win)), "and they belong to the render window again");
        Ui(() => { foreach (var w in tools) w.Close(); });   // they lie over the picture
        Settle();
        Ui(() => stage.Toggle());
        Back("F7", () => stage.Toggle(), true);
        Ui(() => stage.Choose(true));
        Back("switching the choice off", () => stage.Choose(false), true);
        Ui(() => stage.Choose(true));
        Back("floating the render", () => frame!.Float(), false);
        Ui(() => frame!.Dock());
        Back("closing the editor", () => editor.Close(), false);
        Ui(() => stage.Choose(false));
        Settle();
        Size(draws, "without the editor");
        if (screen) Screen("without the editor", $"docked-{way}-after");
    }

    // ── controls on the picture (#2472) ─────────────────────────────────

    private static void Overlay(bool screen, Func<int> landed)
    {
        Say("\nControls on the picture");
        var shell = Ui(() => (ShellViewModel)s_win.DataContext!);
        var life = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        Ui(() => { s_view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Composition, true)); Glass.Choose("on"); });
        Settle();
        var type = Ui(() => shell.Main.SelectedFractalType);

        // Cost first, over an ordinary fractal: the status line and its badges along the whole width.
        var state = s_host.ViewState;
        double Rate(string what)
        {
            Ui(() => { state.CenterX = -0.5; state.CenterY = 0; state.Zoom = 1; s_host.Trigger(); });
            Settle();
            int w = s_view.PixelWidth, h = s_view.PixelHeight, x = w / 2, y = h / 2;
            Send(true, 0x0201, 1, x, y);
            for (int i = 1; i <= 40; i++) { Thread.Sleep(8); Send(true, 0x0200, 1, x + i % 60, y); }
            Ui(() => s_view.Meter?.Reset());
            int n0 = landed();
            var t = Stopwatch.StartNew();
            for (int i = 41; t.ElapsedMilliseconds < 4000; i++) { Thread.Sleep(8); Send(true, 0x0200, 1, x + i % 60, y + i / 7 % 40); }
            double rate = (landed() - n0) / t.Elapsed.TotalSeconds, drawn = Ui(() => s_view.Meter?.DrawnMs ?? 0);
            Send(true, 0x0202, 0, x, y);
            Settle();
            Say($"      {what}: {rate:0} frames a second while dragging, {drawn:0.0} ms from one drawn picture to the next");
            return rate;
        }
        double bare = Rate("nothing on the picture");
        s_host.SnapshotFrame(out int fw, out int fh);
        var plain = s_host.SnapshotPresentedFrame(out _, out _).ToArray();
        Ui(() => shell.StatusBadges.OnPicture = true);
        Settle();
        Ok(Until(() => Ui(() => s_win.GetVisualDescendants().OfType<StatusPill>().Any(p => p.IsEffectivelyVisible)), 2000), "the status line lies on the picture");
        Ok(s_host.SnapshotPresentedFrame(out int pw, out int ph).AsSpan().SequenceEqual(plain) && (pw, ph) == (fw, fh), "the frame that screenshots and videos take is the same with it");
        double blurred = Rate("status line, blurred");
        if (screen) Shoot("overlay-status");
        Ui(() => Glass.Choose("off"));
        double flat = Rate("status line, not blurred");
        if (screen) Shoot("overlay-status-flat");
        Ok(flat > 0.85 * bare, $"without blur a drag keeps its rate ({flat:0} of {bare:0})");
        Say($"      the blur costs {(flat > 0 ? 100 * (1 - blurred / flat) : 0):0} % of the frames");
        // The whole screen, where a slow card has the most to do.
        var normal = Ui(() => s_win.WindowState);
        Ui(() => s_win.WindowState = WindowState.Maximized);
        Settle();
        flat = Rate($"{s_view.PixelWidth}x{s_view.PixelHeight}, not blurred");
        Ui(() => Glass.Choose("on"));
        blurred = Rate($"{s_view.PixelWidth}x{s_view.PixelHeight}, blurred");
        Say($"      the blur costs {(flat > 0 ? 100 * (1 - blurred / flat) : 0):0} % of the frames");
        // What `auto` does about it: first without the blur, and only then the native window.
        Ui(() => { Glass.Choose("auto"); s_view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Auto, true)); });
        Rate("the same, left to itself");
        bool blur = Ui(() => Glass.Blur), avalonia = s_view.DrawsPictures;
        Ok(avalonia || !blur, $"left to itself: blur {(blur ? "kept" : "given up")}, picture {(avalonia ? "still drawn by Avalonia" : "handed to the native window")}");
        Ui(() => { Glass.Choose("on"); s_view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Composition, true)); s_win.WindowState = normal; });
        Settle();
        bool There() => Ui(() => s_win.FindControl<RenderOverlay>("Overlay")!.HasSomething);
        foreach (var (mode, set) in new (string, Action<bool>)[]
        {
            ("Mini Mode", on => shell.IsMiniMode = on), ("Toy Mode", on => shell.IsToyMode = on),
            ("Terminal", on => shell.IsTerminalMode = on), ("Split", on => shell.IsSideBySideMode = on), ("Span", shell.SetSpanState),
        })
        {
            Ui(() => set(true)); Thread.Sleep(250);
            bool gone = !There();
            Ui(() => set(false)); Thread.Sleep(250);
            bool back = Until(There, 3000);
            Ok(gone && back, $"{mode}: {(gone ? "nothing" : "SOMETHING")} on the picture, and {(back ? "" : "NOT ")}back after it");
        }
        Settle();

        HelpOnThePicture(screen, shell, life);

        foreach (bool three in new[] { false, true })
        {
            string name = three ? "Math Studio 3D" : "Math Studio";
            Ui(() =>
            {
                shell.Main.SelectedFractalType = three ? FractalType.MathPlane3D : FractalType.MathPlane;
                if (three) shell.IsMathStudio3DVisible = true; else shell.IsMathStudioVisible = true;
            });
            DockedRenderFrame? frame = null;
            Until(() => Ui(() => (frame = life.Windows.Where(w => w.IsVisible).SelectMany(w => w.GetVisualDescendants().OfType<DockedRenderFrame>()).FirstOrDefault()) != null), 5000);
            if (frame == null) { Ok(false, $"{name} did not open"); return; }
            Ui(() => { frame.Float(); s_win.Activate(); });
            Settle();
            Control? Strip() => s_win.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c is MathPlaneToolStrip or MathPlane3DToolStrip && c.IsEffectivelyVisible);
            Ok(Until(() => Ui(() => Strip() != null), 3000), $"{name}: its tools lie on the render window");
            if (Ui(Strip) is not { } strip) continue;
            if (screen)
            {
                Ui(() => frame.Window!.Opacity = 0);   // it lies over the render window
                Shoot(three ? "overlay-3d" : "overlay-2d");
                Ui(() => frame.Window!.Opacity = 1);
            }
            string Tool() => Ui(() => three ? shell.MathPlane3D.ActiveTool.ToString() : shell.MathPlane.ActiveTool.ToString());
            string before = Tool();
            var at = Ui(() => { var b = strip.GetVisualDescendants().OfType<Button>().ElementAt(2); var p = b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), s_view)!.Value * s_win.RenderScaling; return ((int)p.X, (int)p.Y); });
            Send(true, 0x0200, 0, at.Item1, at.Item2); Send(true, 0x0201, 1, at.Item1, at.Item2); Send(true, 0x0202, 0, at.Item1, at.Item2);
            Ok(Until(() => Tool() != before, 1500), $"{name}: a click takes the tool ({before} then {Tool()})");
            Ok(Until(() => Ui(() => s_win.FindControl<Border>("InputSponge")!.IsFocused), 1000), $"{name}: and the keyboard is the picture's again");
            PostMessageW(s_top, 0x0100, 0x1B, IntPtr.Zero); PostMessageW(s_top, 0x0101, 0x1B, unchecked((IntPtr)(int)0xC0000001));
            Ok(Until(() => Tool() is "Select", 1500), $"{name}: Esc is Select ({Tool()})");
            Ui(() => s_view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Native, true)));
            Settle();
            Ok(Ui(() => Strip() == null && frame.GetVisualDescendants().OfType<Control>().Any(c => c is MathPlaneToolStrip or MathPlane3DToolStrip && c.IsEffectivelyVisible)), $"{name}: with the native window they are in the panel");
            Ui(() => s_view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Composition, true)));
            Settle();
            Ok(Ui(() => Strip() != null), $"{name}: and on the picture again");
            Ui(() => { shell.IsMathStudioVisible = false; shell.IsMathStudio3DVisible = false; });
            Ok(Until(() => Ui(() => Strip() == null), 2000), $"{name}: closed, they are gone");
        }
        Ui(() => { shell.StatusBadges.OnPicture = false; shell.Main.SelectedFractalType = type; Glass.Choose("auto"); });
        Settle();
    }

    // #2475: F1 with the keyboard on the picture.
    private static void HelpOnThePicture(bool screen, ShellViewModel shell, IClassicDesktopStyleApplicationLifetime life)
    {
        static void Key(int vk) { PostMessageW(s_top, 0x0100, vk, IntPtr.Zero); PostMessageW(s_top, 0x0101, vk, unchecked((IntPtr)(int)0xC0000001)); }
        bool Open() => Ui(() => s_win.GetVisualDescendants().OfType<HelpDrawerView>().Any(v => v.IsEffectivelyVisible));
        Ui(() => { s_win.Activate(); s_win.FindControl<Border>("InputSponge")!.Focus(); });
        var at = (s_view.PixelWidth / 4, s_view.PixelHeight / 2);
        Send(true, 0x0200, 0, at.Item1, at.Item2);
        Key(0x70);
        Ok(Until(Open, 5000), "F1 opens help on the picture");
        Settle();
        if (screen) Shoot("overlay-help");
        Ok(Ui(() => !shell.IsHelpVisible && !life.Windows.Any(w => w.GetType().Name == "DrawerWindow")), "and no window for it");
        double x = state().CenterX;
        Send(true, 0x0201, 1, at.Item1, at.Item2);
        for (int i = 1; i <= 10; i++) { Thread.Sleep(15); Send(true, 0x0200, 1, at.Item1 + 6 * i, at.Item2); }
        Send(true, 0x0202, 0, at.Item1 + 60, at.Item2);
        Settle();
        Ok(state().CenterX != x, "a drag beside it moves the view");
        Key(0x70);
        Ok(Until(() => !Open(), 2000), "F1 again closes it");
        Key(0x70); Until(Open, 3000);
        Key(0x1B);
        Ok(Until(() => !Open(), 2000), "Esc closes it");
        Ui(() => s_view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Native, true)));
        Settle();
        Key(0x70);
        Ok(Until(() => Ui(() => shell.IsHelpVisible), 5000) && !Open(), "with the native window F1 opens the Help Centre");
        Ui(() => { shell.IsHelpVisible = false; s_view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Composition, true)); });
        Settle();
        static FracturingFog.ViewState.FractalViewState state() => s_host.ViewState;
    }

    // ── the movable pickers (#2479) ─────────────────────────────────────

    private static void Pickers(bool screen)
    {
        Say("\nPickers on the picture");
        var shell = Ui(() => (ShellViewModel)s_win.DataContext!);
        Ui(() => { s_view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Composition, true)); s_win.Activate(); });
        Settle();
        var panels = Ui(() => PickerPanels.Current!);
        double k = Ui(() => s_win.RenderScaling);

        // In the client area of a window, by messages; a panel's own window has its own.
        static IntPtr HandleOf(Window w) => w.TryGetPlatformHandle()!.Handle;
        PixelPoint In(Visual v, double fx = 0.5) => Ui(() => { var top = (Window)TopLevel.GetTopLevel(v)!; var p = v.TranslatePoint(new Point(v.Bounds.Width * fx, v.Bounds.Height / 2), top)!.Value * top.RenderScaling; return new PixelPoint((int)p.X, (int)p.Y); });
        // The pointer keeps its place in a window that follows it.
        void DragBy(Control handle, int dx, int dy, bool follows)
        {
            WaitDrawn();
            var (win, p) = (Ui(() => HandleOf((Window)TopLevel.GetTopLevel(handle)!)), In(handle, 0.3));
            MouseTo(win, 0x0200, 0, p); MouseTo(win, 0x0201, 1, p);
            // To a place on the screen, as a hand does: a step that went astray (the real pointer lies in the
            // way, the window snaps to an edge) is put right by the next one.
            PixelPoint Place() => Ui(() => ((Window)TopLevel.GetTopLevel(handle)!).Position);
            var from = follows ? Place() : default;
            void Step(int i) => MouseTo(win, 0x0200, 1, p + new PixelPoint(dx * i / 20, dy * i / 20) - (follows ? Place() - from : default));
            for (int i = 1; i <= 20; i++) { Thread.Sleep(15); Step(i); }
            if (follows) { WaitDrawn(); Step(20); }
            MouseTo(win, 0x0202, 0, follows ? p : p + new PixelPoint(dx, dy));
            WaitDrawn();
        }

        var button = Ui(() => s_win.GetVisualDescendants().OfType<Button>().First(b => b.Name == "TypePickerButton"));
        var h = panels.Type;
        var type = Ui(() => shell.Main.SelectedFractalType);
        ClickOn(button);
        Ok(Until(() => Ui(() => h.OnPicture), 3000), "a click on the Type button opens the picker on the picture");
        Settle();
        if (screen) Shoot("picker-type");
        Send(true, 0x0201, 1, s_view.PixelWidth - 40, s_view.PixelHeight - 40); Send(true, 0x0202, 0, s_view.PixelWidth - 40, s_view.PixelHeight - 40);
        Ok(Until(() => Ui(() => !h.IsOpen), 2000), "a press beside it closes it");

        ClickOn(button); Until(() => Ui(() => h.OnPicture), 3000);
        ClickOn(Ui(() => h.Frame!.Pin));
        Ok(Until(() => Ui(() => h.IsPinned), 2000), "it can be pinned");
        for (int i = 0; i < 3; i++) { KeyTo(s_top, 0x28); Thread.Sleep(40); }
        Ok(Until(() => Ui(() => shell.Main.SelectedFractalType) != type, 3000), $"pinned, the arrow keys show another type ({type} then {Ui(() => shell.Main.SelectedFractalType)})");
        Settle();
        Send(true, 0x0200, 0, s_view.PixelWidth - 40, s_view.PixelHeight - 40);
        Ok(Until(() => Ui(() => Math.Abs(h.Frame!.Opacity - PickerPanelHost.Faded) < 0.01), 2000), "with the pointer on the picture it fades");
        if (screen) Shoot("picker-type-faded");

        var at = Ui(() => h.Frame!.PointToScreen(default));
        DragBy(Ui(() => h.Frame!.Header), 160, 60, follows: false);
        var to = Ui(() => h.Frame!.PointToScreen(default));
        Ok(Ui(() => h.OnPicture) && Math.Abs(to.X - at.X - 160) <= 2, $"its header moves it ({to.X - at.X}, {to.Y - at.Y} pixels)");
        DragBy(Ui(() => h.Frame!.Header), 0, -(int)(400 * k), follows: false);
        Ok(Until(() => Ui(() => h.Window is { IsVisible: true }), 1500), "dragged beyond the picture it has a window of its own");
        if (Ui(() => h.Window) is { } own)
        {
            var place = Ui(() => own.Position);
            Ok(Ui(() => own.Topmost == s_win.Topmost && own.Owner == s_win && !own.ShowInTaskbar), $"which belongs to the render window (at {place.X}, {place.Y}; see-through {Ui(() => own.ActualTransparencyLevel.ToString())})");
            var before = Ui(() => shell.Main.SelectedFractalType);
            Ui(own.Activate); Thread.Sleep(150);
            KeyTo(Ui(() => HandleOf(own)), 0x28);
            Ok(Until(() => Ui(() => shell.Main.SelectedFractalType) != before, 3000), "and shows types from there");
            Settle();
            DragBy(Ui(() => h.Frame!.Header), 0, (int)(440 * k), follows: true);
            Ok(Until(() => Ui(() => h.OnPicture), 1500), "dropped on the picture it is part of it again");
        }
        KeyTo(s_top, 0x1B);
        Ok(Until(() => Ui(() => !h.IsOpen && shell.Main.SelectedFractalType == type), 3000), $"Esc closes it, and the picture is {type} again");
        Settle();
        Ok(Until(() => Ui(() => s_win.FindControl<Border>("InputSponge")!.IsFocused), 1000), "the keyboard is the picture's");

        Ui(() => panels.Theme.Open(s_win.GetVisualDescendants().OfType<Button>().First(b => b.Name == "ThemePickerButton")));
        Settle();
        if (screen) Shoot("picker-theme");
        Moves(panels.Theme, "Theme gallery", k, DragBy);
        Ui(() => panels.Type.Open()); Moves(panels.Type, "Type picker", k, DragBy);
        Ui(shell.RequestQuickSwitch); Moves(panels.Quick, "Quick Switch", k, DragBy);
        foreach (var s in new[] { ControlCenterSection.Look, ControlCenterSection.Discover, ControlCenterSection.Windows })
        {
            Ui(() => panels.Section(s).Open()); Moves(panels.Section(s), $"{s} section", k, DragBy);
        }
        Ui(() => shell.RequestQuickSwitch());
        Settle();
        if (screen) Shoot("picker-quick");
        Ui(() => s_view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Native, true)));
        Ok(Until(() => Ui(() => !panels.Quick.IsOpen), 2000), "when the native window takes over, an unpinned one closes");
        Settle();
        ClickOn(button);
        Ok(Until(() => Ui(() => h.Window is { IsVisible: true }), 3000), "and the button opens a window");
        Ui(() => s_view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Composition, true)));
        Ok(Until(() => Ui(() => h.OnPicture), 3000), "pinned, it comes back when Avalonia draws the picture again");
        Ui(() => { h.Cancel(); panels.CloseAll(); });
        Settle();
    }

    // ── the toolbox (#2480) ─────────────────────────────────────────────

    private static void Toolbox(bool screen)
    {
        Say("\nToolbox on the picture");
        var shell = Ui(() => (ShellViewModel)s_win.DataContext!);
        Ui(() => { s_view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Composition, true)); s_win.Activate(); s_win.FindControl<Border>("InputSponge")!.Focus(); });
        Settle();
        var panels = Ui(() => PickerPanels.Current!);
        static ToolboxView? Find() => s_win.GetVisualDescendants().OfType<ToolboxView>().FirstOrDefault();   // on the UI thread
        static ToolboxView? Box() => Ui(Find);
        Button Named(string name) => Ui(() => Find()!.GetVisualDescendants().OfType<Button>().First(b => b.Name == name));
        MenuItem? Item(string title) => Ui(() => Find()?.OpenMenus.SelectMany(m => m.Items.OfType<MenuItem>()).FirstOrDefault(i => i.Header as string == title && i.IsAttachedToVisualTree()));

        KeyTo(s_top, 0x42);
        Ok(Until(() => Box() != null, 3000), "B puts it on the picture");
        Settle();
        if (Box() is not { } box) return;
        if (screen) Shoot("toolbox");

        ClickOn(Named("ToolboxCapture"));
        Ok(Until(() => Item("Watermark") != null, 3000), "an icon opens its menu");
        if (screen) Shoot("toolbox-menu");
        bool mark = Ui(() => shell.Main.ShowWatermark);
        if (Item("Watermark") is { } item) ClickOn(item);
        Ok(Until(() => Ui(() => shell.Main.ShowWatermark) != mark, 3000), "a click in the menu does what it says");
        Settle();
        Ok(Until(() => Ui(() => s_win.FindControl<Border>("InputSponge")!.IsFocused && s_win.IsActive), 1500), "then the keyboard is the picture's");
        Ui(() => shell.Main.ShowWatermark = mark);

        Ui(() => PickerPlaces.Set("section-" + ControlCenterSection.Discover, new() { Pinned = true }));   // the pickers' part has moved it
        var h = Ui(() => { var p = panels.Section(ControlCenterSection.Discover); p.Open(box); return p; });
        Ok(Until(() => Ui(() => h.OnPicture), 3000), "a section opens on the picture");
        Settle();
        var (a, b) = Ui(() => (box.PointToScreen(new Point(box.Bounds.Width, 0)), h.Frame!.PointToScreen(default)));
        Ok(b.X > a.X && b.X - a.X < 24, $"beside the toolbox ({b.X - a.X} pixels)");
        if (screen) Shoot("toolbox-panel");
        KeyTo(s_top, 0x1B);
        Ok(Until(() => Ui(() => !h.IsOpen), 2000), "Esc closes it");

        var from = Ui(() => box.PointToScreen(default));
        DragOn(Ui(() => box.Grip), 200, 90);
        var to = Ui(() => box.PointToScreen(default));
        Ok(Math.Abs(to.X - from.X - 200) <= 2, $"its grip moves it ({to.X - from.X}, {to.Y - from.Y} pixels)");

        Ui(() => s_view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Native, true)));
        Window? own = null;
        Ok(Until(() => (own = Ui(() => s_win.OwnedWindows.FirstOrDefault(w => w.IsVisible && w.GetVisualDescendants().OfType<ToolboxView>().Any()))) != null, 3000), "with the native window it has one of its own");
        Settle();
        if (own != null)
        {
            var place = Ui(() => own.Position);
            Ok(Math.Abs(place.X - to.X) <= 2 && Math.Abs(place.Y - to.Y) <= 2, $"at the same place ({place.X - to.X}, {place.Y - to.Y} pixels off)");
            if (screen) Shoot("toolbox-window");
            var main = Ui(() => s_win.Position);
            Ui(() => s_win.Position = main + new PixelPoint(30, 20)); Settle();
            Ok(Ui(() => own.Position) == place + new PixelPoint(30, 20), "and goes along with the render window");
            Ui(() => s_win.Position = main); Settle();
        }
        Ui(() => s_view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Composition, true)));
        Ok(Until(() => Box() != null, 3000) && Ui(() => own?.IsVisible != true), "it comes back when Avalonia draws the picture again");
        Ui(() => { s_win.Activate(); s_win.FindControl<Border>("InputSponge")!.Focus(); });
        KeyTo(s_top, 0x42);
        Ok(Until(() => Box() == null, 3000), "B takes it away");
        Settle();
    }

    // What the pointer hits is what was drawn last, and in a disconnected remote session a frame takes 0.3 s.
    // #2494: the Equation Studio with its Examples picker and Morph panel, on the application's own host.
    private static void Studio(bool screen)
    {
        Say("\nEquation Studio: examples and Morph");
        var shell = Ui(() => (ShellViewModel)s_win.DataContext!);
        var life = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        Ui(() => shell.Main.SelectedFractalType = FractalType.UserEquation);
        Settle();
        Ui(() => { shell.ShowFractalParamsCommand.Execute().Subscribe(); });
        UserEquationViewModel? editor = null;
        T? Panel<T>() where T : Visual => life.Windows.Where(w => w.IsVisible).SelectMany(w => w.GetVisualDescendants().OfType<T>()).FirstOrDefault();   // on the UI thread
        if (!Until(() => Ui(() => (editor = Panel<UserEquationView>()?.DataContext as UserEquationViewModel) != null), 8000)) { Ok(false, "the studio did not open"); return; }
        Settle();

        Ui(() => { editor!.OpenCookbookCommand.Execute().Subscribe(); });
        PickerViewModel? picker = null;
        Ok(Until(() => Ui(() => (picker = PickerPanels.Current!.Examples(() => null).Frame?.Page.DataContext as PickerViewModel)?.DetailPicture != null), 10000), "the Examples picker opens with a picture");
        if (screen) Shoot("studio-examples");
        Ui(() => picker!.Choose(picker.Rows.First(r => r.Entry?.Title == "Magnet 1").Entry!));
        Settle();
        var p = s_host.ViewState.FractalParameters!;
        Ok(p.UserEquationSource!.StartsWith("((z*z + c - 1)") && s_host.ViewState is { CenterX: 0.5, Zoom: 0.6 }, "an example is drawn at its own view");

        Ui(() => { editor!.OpenMorphCommand.Execute().Subscribe(); });
        EquationMorphViewModel? morph = null;
        if (!Until(() => Ui(() => (morph = Panel<EquationMorphView>()?.DataContext as EquationMorphViewModel) != null), 5000)) { Ok(false, "Morph did not open"); return; }
        Ok(Until(() => Ui(() => morph!.Strip.All(f => f.Picture != null)), 20000), "the strip has six pictures");
        uint[] Live() { Settle(); return (uint[])s_host.SnapshotFrame(out _, out _).Clone(); }
        var before = Live();
        var strip = Ui(() => morph!.Strip.Select(f => f.Picture).ToArray());
        Ui(() => { morph!.B.Text = "z^3 + c"; morph.T = 0.5; morph.ShowOnRender = true; });
        var blend = Live();
        Ok(!before.SequenceEqual(blend), "Show t on render changes the picture");
        if (screen) Shoot("studio-morph");
        Ui(() => morph!.ShowOnRender = false);
        Ok(before.SequenceEqual(Live()), "and turning it off brings the picture back");
        Ok(Until(() => Ui(() => morph!.Strip.Where((f, i) => !ReferenceEquals(f.Picture, strip[i])).Count() == 6), 20000), "the strip was drawn again for another equation");
        var again = Ui(() => morph!.Strip[0].Picture);
        Ui(() => { s_host.ViewState.Zoom *= 2; s_host.Trigger(); });
        Ok(Until(() => Ui(() => !ReferenceEquals(morph!.Strip[0].Picture, again)), 20000), "and for another view");
        before = Live();

        string folder = Path.Combine(AppDataPaths.Root, "morph");
        foreach (var format in new[] { FracturingFog.Render.LiveRecordingFormat.PngSequence, FracturingFog.Render.LiveRecordingFormat.Mp4H264 })
        {
            var t = Stopwatch.StartNew();
            Ui(() => { FracturingFog.Models.OutputProfileStore.Current.Format = format; morph!.Folder = folder; morph.FrameCount = 5; morph.StartCommand.Execute().Subscribe(); });
            Until(() => Ui(() => !morph!.Running), 120000);
            Say($"  {Ui(() => morph!.Status)} ({t.ElapsedMilliseconds} ms)");
            var made = Directory.Exists(folder) ? Directory.GetFileSystemEntries(folder) : [];
            Ok(format == FracturingFog.Render.LiveRecordingFormat.PngSequence
                ? made.Length == 1 && Directory.GetFiles(made[0], "*.png").Length == 5
                : made.Any(f => f.EndsWith(".mp4") && new FileInfo(f).Length > 1000), $"{format} is written");
        }
        Ok(before.SequenceEqual(Live()), "the live picture is still the same");
        Ui(() => { foreach (var w in life.Windows.Where(w => w != s_win).ToArray()) w.Close(); });
        Settle();
    }

    // #2496: the editor beside the render: the picture, a captured view, a save, and a region that waits for F8 (#256).
    private static void Regions(bool screen)
    {
        Say("\nRegion Editor");
        var shell = Ui(() => (ShellViewModel)s_win.DataContext!);
        var life = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        string fog = shell.ThemeService.EnumerateRegionInfos().First(r => r.Type == FractalType.AcidWarp).Name;
        Ui(() => { shell.FloatingMenu.SelectedRegion = fog; shell.ShowRegionEditor(fog); });
        RegionEditorViewModel vm = Ui(() => shell.RegionEditor!);
        Ok(Until(() => Ui(() => vm.Picture != null), 15000), "the editor opens with a picture of the region");
        Settle();
        Ui(() => vm.RefreshCurrent());
        Ok(!Ui(() => vm.ViewDiffers), "at the region, the current view does not differ");
        Ok(Ui(() => shell.Main.PaletteCycleEnabled && !shell.WindowTitle.Contains("[PAUSED]")), "its palette rotation runs");

        Ui(() => { vm.AutoStart = false; vm.Name = "Probe fog"; });
        Ok(Ui(() => vm.Save(null)) && Ui(() => vm.SelectedRegion) == "Probe fog", "a built-in region is saved as a copy");
        Ui(() => vm.GoToCommand.Execute().Subscribe());
        Settle();
        Ok(Ui(() => shell.WindowTitle.Contains("[PAUSED]")), "opened, the copy waits");
        uint[] Live() => (uint[])s_host.SnapshotFrame(out _, out _).Clone();
        var held = Live();
        Thread.Sleep(700);
        Ok(held.SequenceEqual(Live()), "and nothing moves");
        Ui(() => shell.ToggleAnimationsPaused());
        Ok(Until(() => !held.SequenceEqual(Live()), 5000), "F8 starts it");

        Ui(() => { shell.StopAnimations(); shell.Main.SelectedFractalType = FractalType.Mandelbrot; s_host.ViewState.Zoom = 3; s_host.Trigger(); });
        Settle();
        Ui(() => vm.CaptureCurrentViewCommand.Execute().Subscribe());
        Ok(Ui(() => vm.Picture is Avalonia.Media.Imaging.Bitmap b && b.PixelSize.Width == s_view.PixelWidth), "a captured view shows the render");
        if (screen) Shoot("region-editor");
        Ok(Ui(() => vm.Save(null)) && shell.ThemeService.GetRegionForEdit("Probe fog") is { Zoom: 3, FractalTypeName: "Mandelbrot" }, "and is stored");

        Ui(() => shell.ThemeService.DeleteRegion("Probe fog"));
        Ui(() => shell.RefreshRegionListsFromService());
        Ok(!Ui(() => shell.IsRegionEditorVisible), "the editor closes with a deleted region");
        Ui(() => { foreach (var w in life.Windows.Where(w => w != s_win).ToArray()) w.Close(); });
        Settle();
    }

    // #2497: the editor over the real render: its picture follows the render, and the overlay goes with the editor.
    private static void Watermarks(bool screen)
    {
        Say("\nWatermark Editor");
        var shell = Ui(() => (ShellViewModel)s_win.DataContext!);
        var life = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        Ui(() => { shell.Main.ShowWatermark = false; shell.Main.SelectedFractalType = FractalType.Mandelbrot; });
        Settle();
        uint[] Live() { Settle(); return (uint[])s_host.SnapshotFrame(out _, out _).Clone(); }
        var plain = Live();
        Ui(() => shell.ShowWatermarkEditor());
        var vm = Ui(() => shell.WatermarkEditor!);
        Ok(Until(() => Ui(() => vm.Picture != null), 8000), "the editor opens with a picture");
        Ui(() => vm.Text = "{type}, zoom {zoom}");
        Ok(!plain.SequenceEqual(Live()), "the live render shows what is not saved");
        Thread.Sleep(1200);   // let the picture settle on this frame
        var picture = Ui(() => vm.Picture);
        Ui(() => { s_host.ViewState.Zoom *= 3; s_host.Trigger(); });
        Ok(Until(() => Ui(() => !ReferenceEquals(picture, vm.Picture)), 8000), "the picture follows the render");
        if (screen) Shoot("watermark-editor");
        Ui(() => { s_host.ViewState.Zoom /= 3; vm.Name = "Probe mark"; });
        Ok(Ui(() => vm.Save(null)) && FracturingFog.Models.UserWatermarkStore.Instance.Exists("Probe mark"), "it is saved");
        Ui(() => vm.Name = "Probe mark 2");
        Ok(Ui(() => vm.Save(null)) && !FracturingFog.Models.UserWatermarkStore.Instance.Exists("Probe mark"), "and renamed");
        Ui(() => { foreach (var w in life.Windows.Where(w => w != s_win).ToArray()) w.Close(); s_host.Trigger(); });
        Ok(plain.SequenceEqual(Live()), "closed, the render is as it was, without a watermark");
        FracturingFog.Models.UserWatermarkStore.Instance.Remove("Probe mark 2");
    }

    // #2498: a theme from the editor to the render, the theme list and the saved library.
    private static void ColorGen(bool screen)
    {
        Say("\nColorGen Editor");
        var shell = Ui(() => (ShellViewModel)s_win.DataContext!);
        var life = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        Ui(() => { shell.Main.ShowWatermark = false; shell.Main.SelectedFractalType = FractalType.Mandelbrot; });
        Settle();
        var before = Ui(() => s_host.ColorMap)!;
        Ui(() => ((System.Windows.Input.ICommand)shell.ShowColorGenEditorCommand).Execute(null));
        Window? win = null;
        Ok(Until(() => Ui(() => (win = life.Windows.FirstOrDefault(w => w.DataContext is ColorGenEditorViewModel)) != null), 8000), "the editor opens");
        if (win == null) return;
        var vm = Ui(() => (ColorGenEditorViewModel)win.DataContext!);
        Ok(Ui(() => ReferenceEquals(before, s_host.ColorMap) && vm.Strip != null), "with the colours of its theme, and the render as it was");
        static string Active() => FracturingFog.Models.ColorPalette.GetStaticName(s_host.ColorMap!);
        static string[] Loaded() => FracturingFog.Models.ColorPalette.HotLoadedPalettes.Select(FracturingFog.Models.ColorPalette.GetStaticName).ToArray();
        Ui(() => { vm.ThemeName = "Probe colours"; vm.Source = "return rgb(0, isInSet, 1);"; });
        Ok(Until(() => Ui(() => Active() == "Probe colours"), 8000), "an edit goes to the render by itself");
        Settle();
        var pixels = s_host.SnapshotFrame(out _, out _);
        Ok(pixels.All(p => (p & 0xFFFFFF) is 0x0000FF or 0x00FFFF), "which has its colours and no others");
        Ui(() => vm.Source = "return rgb(0, isInSte, 1);");
        Ok(Until(() => Ui(() => vm.Problems.Count == 1), 8000) && Ui(Active) == "Probe colours", "a mistake does not");
        Ui(() => { ((System.Windows.Input.ICommand)vm.ApplyFixCommand).Execute(null); vm.Category = "Probe"; vm.Save(null); vm.ThemeName = "Probe colours 2"; vm.Save(null); });
        Ok(Ui(() => Active() == "Probe colours 2" && Loaded().Count(n => n.StartsWith("Probe")) == 1), "saved and renamed, and once in the list");
        Ok(FracturingFog.Models.ColorGenThemeLoader.RegisterSaved().Count == 0
           && FracturingFog.Models.ColorPalette.GetStaticCategory(FracturingFog.Models.ColorPalette.HotLoadedPalettes.Single(m => FracturingFog.Models.ColorPalette.GetStaticName(m) == "Probe colours 2")) == "Probe",
           "batch reads it with its category");
        if (screen) Shoot("colorgen-editor");
        Ui(() =>
        {
            foreach (var w in life.Windows.Where(w => w != s_win).ToArray()) w.Close();
            FracturingFog.Models.UserColorGenStore.Instance.Remove("Probe colours 2");
            FracturingFog.Models.ColorPalette.RemoveHotLoaded("Probe colours 2");
            s_host.ApplyColorMap(before);
        });
        Settle();
    }

    // #2499: the panel over the live text art, and a preset with a colour that the panel has no control for.
    private static void AsciiFx(bool screen)
    {
        Say("\nASCII FX panel");
        var shell = Ui(() => (ShellViewModel)s_win.DataContext!);
        var life = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        Ui(() => { shell.Main.ShowWatermark = false; shell.Main.SelectedFractalType = FractalType.Mandelbrot; });
        Settle();
        Ui(() => { shell.IsTerminalMode = true; ((System.Windows.Input.ICommand)shell.ShowAsciiFxPanelCommand).Execute(null); });
        Window? Panel() => life.Windows.FirstOrDefault(w => w is PanelHostWindow { Panel: AsciiFxPanelView });
        Ok(Until(() => Ui(() => Panel() is { IsVisible: true } p && p.Title == "ASCII FX \u00b7 0 of 28 on"), 8000), "the panel opens and says that nothing is on");
        AsciiFrame Art() => Ui(() => s_host.RenderLastFrameAscii(80, 0.5, true, false, false, fx: shell.BuildAsciiFxSettings(0)))!.Value;
        bool Tinted(AsciiFrame f, Func<uint, bool> like) => f.Colors.Any(c => (c & 0xFFFFFF) != 0) && f.Colors.All(c => (c & 0xFFFFFF) == 0 || like(c));
        static bool Amber(uint c) => (c >> 16 & 255) >= (c >> 8 & 255) && (c & 255) == 0;
        Ok(!Tinted(Art(), Amber), "the text art has the colours of the theme");
        Ui(() => shell.SelectedAsciiFxPreset = "Amber Terminal");
        Ok(Tinted(Art(), Amber) && Ui(() => Panel()!.Title!.Contains(" 2 of 28")), "Amber Terminal, chosen in the toolbar, is amber, and the panel shows its two effects");
        Ui(() => { shell.FxPanel.Vignette = true; shell.FxPanel.SavePreset("Probe amber"); shell.FxPanel.Clear(); });
        Ok(Ui(() => shell.BuildAsciiFxSettings(0)) == null, "All off");
        Ui(() => shell.SelectedAsciiFxPreset = "Probe amber");
        Ok(Tinted(Art(), Amber) && Ui(() => shell.FxPanel.OnCount) == 3, "an own preset, from the toolbar's list");
        if (screen) Shoot("ascii-fx");
        Ui(() =>
        {
            ((System.Windows.Input.ICommand)shell.FxPanel.DeletePresetCommand).Execute(null);
            shell.FxPanel.Clear();
            Panel()!.Close();
            shell.IsTerminalMode = false;
        });
        Ok(Ui(() => Panel() == null && shell.AsciiFxPresetNames.Count == FracturingFog.Imaging.AsciiFxPresets.Names.Count), "closed, and the preset is gone");
        Settle();
    }

    // #2514: what the moving swatches of an open gallery and the ASCII preview cost a drag of the picture.
    private static void Previews(bool screen, Func<int> landed)
    {
        Say("\nMoving previews");
        var shell = Ui(() => (ShellViewModel)s_win.DataContext!);
        var life = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        if (Ui(() => MotionPreference.Reduced)) { Say("  the system asks for less motion: nothing to measure"); return; }
        Ui(() => { s_view.Use(new RenderSurfacePolicy(RenderSurfaceChoice.Composition, true)); s_win.Activate(); shell.Main.SelectedFractalType = FractalType.Mandelbrot; });
        Settle();

        // Frames a second, and the longest time without one, while the picture is dragged beside the panel.
        (double Fps, double Gap) Run()
        {
            var state = s_host.ViewState;
            Ui(() => { state.CenterX = -0.5; state.CenterY = 0; state.Zoom = 1; s_host.Trigger(); });
            Settle();
            int x = s_view.PixelWidth - 200, y = s_view.PixelHeight / 2, n0 = landed(), last = n0;
            double gap = 0, since = 0;
            var t = Stopwatch.StartNew();
            Send(true, 0x0201, 1, x, y);
            for (int i = 1; i <= 110; i++)
            {
                Thread.Sleep(8);
                Send(true, 0x0200, 1, x - 60 + (int)(60 * Math.Cos(i * 0.06)), y + (int)(60 * Math.Sin(i * 0.06)));
                if (landed() is var n && n != last) { last = n; since = t.Elapsed.TotalMilliseconds; }
                gap = Math.Max(gap, t.Elapsed.TotalMilliseconds - since);
            }
            double fps = (landed() - n0) / t.Elapsed.TotalSeconds;
            Send(true, 0x0202, 0, x, y);
            return (fps, gap);
        }
        void Compare(string what, Action<bool> move, Func<int> running)
        {
            var still = new List<(double Fps, double Gap)>();
            var moving = new List<(double Fps, double Gap)>();
            Run();   // warm
            for (int i = 0; i < 12; i++)
                foreach (bool on in i % 2 == 0 ? new[] { false, true } : new[] { true, false })
                {
                    Ui(() => move(on));
                    WaitDrawn();
                    int n = Ui(running);
                    if (on ? n == 0 : n > 0) Ok(false, $"{what}: {n} move");
                    (on ? moving : still).Add(Run());
                }
            static (double Mean, double Error) Of(List<(double Fps, double Gap)> r)
            {
                double mean = r.Average(v => v.Fps);
                return (mean, Math.Sqrt(r.Sum(v => (v.Fps - mean) * (v.Fps - mean)) / (r.Count - 1) / r.Count));
            }
            var (a, ea) = Of(still);
            var (b, eb) = Of(moving);
            double noise = 2 * Math.Sqrt(ea * ea + eb * eb);
            string said = $"{what}: still {a:0.0} \u00b1 {ea:0.0}, moving {b:0.0} \u00b1 {eb:0.0} frames a second; longest gap {still.Max(v => v.Gap):0} and {moving.Max(v => v.Gap):0} ms";
            // Without a screen Avalonia draws a few times a second only, so the previews cost next to nothing.
            if (screen) Ok(a - b <= Math.Max(noise, 0.05 * a), said);
            else Say("  NOT JUDGED, no visible desktop: " + said);
        }

        var panels = Ui(() => PickerPanels.Current!);
        Ui(() =>
        {
            PickerPlaces.Set("theme", new PickerPlace { Pinned = true, X = 0, Y = 0, Width = 620, Height = 686 });
            panels.Theme.Open();
        });
        Ok(Until(() => Ui(() => panels.Theme.OnPicture), 3000), "the theme gallery is open on the picture, pinned");
        Settle();
        var took = Stopwatch.StartNew();
        int cards = Ui(() => { took.Restart(); shell.ThemeGallery.ShowWarp = true; s_win.UpdateLayout(); took.Stop(); return s_win.GetVisualDescendants().OfType<WarpStrip>().Count(s => s.Runs); });
        Ok(cards > 1, $"Show Warp: {cards} swatches move, made in {took.Elapsed.TotalMilliseconds:0.0} ms on the UI thread");
        Compare("Theme gallery", on => shell.ThemeGallery.ShowWarp = on, () => s_win.GetVisualDescendants().OfType<WarpStrip>().Count(s => s.Runs));
        if (screen)
        {
            Ui(() => shell.ThemeGallery.ShowWarp = false); WaitDrawn(); Shoot("gallery-still");
            Ui(() => shell.ThemeGallery.ShowWarp = true); WaitDrawn(); Shoot("gallery-warp");
        }
        Ui(() => { shell.ThemeGallery.ShowWarp = false; panels.Theme.Close(); });
        Settle();

        Ui(() => ((System.Windows.Input.ICommand)shell.ShowAsciiFxPanelCommand).Execute(null));
        PanelHostWindow? Panel() => life.Windows.OfType<PanelHostWindow>().FirstOrDefault(w => w.Panel is AsciiFxPanelView);
        Ok(Until(() => Ui(() => Panel() is { IsVisible: true }), 8000), "the ASCII FX panel is open");
        Ui(() => { var p = Panel()!; p.Position = s_win.Position + new PixelPoint(40, 120); s_win.Activate(); });
        Settle();
        Ui(() =>
        {
            var art = s_host.NewAsciiFxPreview()!;
            took.Restart(); art.Take(48, 2, false); double take = took.Elapsed.TotalMilliseconds;
            var fx = new FracturingFog.Imaging.AsciiFxSettings { HueCycle = true, Plasma = true, MatrixRain = true, Bloom = true };
            took.Restart(); for (int i = 0; i < 200; i++) { fx.TimeSeconds = i * 0.066; art.Play(fx); }
            Say($"  the ASCII preview takes a picture in {take:0.0} ms and a step of four effects in {took.Elapsed.TotalMilliseconds / 200:0.000} ms");
        });
        Compare("ASCII FX preview", on => { shell.FxPanel.HueCycle = on; shell.FxPanel.Plasma = on; }, () => Panel()!.GetVisualDescendants().OfType<AsciiFxPreview>().Count(p => p.Runs));
        if (screen) { Ui(() => shell.FxPanel.HueCycle = true); Thread.Sleep(600); Shoot("ascii-preview"); }
        Ui(() => { shell.FxPanel.Clear(); Panel()!.Close(); });
        Settle();
    }

    // #2220: the scene text of both Math Studios: an edit reaches the render when it is applied.
    private static void SceneText(bool screen)
    {
        Say("\nMath Plane scene text");
        var shell = Ui(() => (ShellViewModel)s_win.DataContext!);
        var life = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        foreach (bool three in new[] { false, true })
        {
            string z = three ? " 0" : "", tag = three ? "3D" : "2D";
            Ui(() =>
            {
                shell.Main.ShowWatermark = false;
                shell.Main.SelectedFractalType = three ? FractalType.MathPlane3D : FractalType.MathPlane;
                if (three) { shell.MathPlane3D.SceneText = $"v1; vector v 1 0{z} #E69F00"; shell.IsMathStudio3DVisible = true; }
                else { shell.MathPlane.SceneText = $"v1; vector v 1 0{z} #E69F00"; shell.IsMathStudioVisible = true; }
            });
            Settle();
            UserControl? panel = null;
            Ok(Until(() => Ui(() => (panel = life.Windows.SelectMany(w => w.GetVisualDescendants()).OfType<UserControl>()
                .FirstOrDefault(p => three ? p is MathPlane3DPanel { InStudio: true } : p is MathPlanePanel { InStudio: true })) != null), 8000), $"{tag}: Math Studio opens");
            if (panel == null) continue;
            var box = Ui(() => panel.FindControl<MathPlaneSceneEditor>("SceneEditor")!);
            Ui(() => panel.FindControl<MenuItem>("MenuSceneText")!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
            Ok(Until(() => Ui(() => box.IsEffectivelyVisible && box.Editor.IsCodeView && box.Editor.Text == $"v1\nvector v 1 0{z} #E69F00"), 5000), $"{tag}: the text shows in the code view, a statement on each line");
            uint[] Live() { Settle(); return (uint[])s_host.SnapshotFrame(out _, out _).Clone(); }
            bool Has(uint[] f, uint rgb) => f.Any(p => (p & 0xFFFFFF) == rgb);
            var before = Live();
            Ok(Has(before, 0xE69F00) && !Has(before, 0x56B4E9), $"{tag}: the picture has the arrow only");
            Ui(() => box.Editor.Text += $"\nsegment s -1 -1{z} 1 -1{z} #56B4E9");
            Ok(Ui(() => box.IsPending) && !Has(Live(), 0x56B4E9), $"{tag}: typing does not change the picture yet");
            Ui(() => box.Apply());
            Ok(Has(Live(), 0x56B4E9) && Ui(() => box.Error) == null, $"{tag}: applied, the line is drawn");
            Ui(() => box.Editor.Text += "\nstep 1 move q 1 1" + z);
            Ok(Until(() => Ui(() => box.Error != null && box.Editor.CurrentError != null), 5000), $"{tag}: a mistake is marked a moment later: {Ui(() => box.Error)}");
            if (three)
                Ok(Ui(() => MathPlaneSceneLanguage.Complete("fractal F Mandelbulb Bulb", 25, true,
                       t => FamilyParamKeys.Of(t, FractalParamsViewModel.FamilyParamsSerializer))?.Items.Any(i => i.Text == "BulbPower=")) == true, "3D: a fractal's settings are listed from the application's own snapshot");
            double small = Ui(() => box.Editor.Bounds.Height);
            DragOn(Ui(() => box.Grip), 0, -120);
            Ok(Ui(() => Math.Abs(box.Editor.Bounds.Height - small - 120 / s_win.RenderScaling)) < 3, $"{tag}: its grip makes the box taller ({small:F0} to {Ui(() => box.Editor.Bounds.Height):F0})");
            if (screen) Shoot("scene-text-" + tag);
            Ui(() => DslEditorPrefsService.SetSize(MathPlaneSceneEditor.HeightKey, null));
            Ui(() => { shell.IsMathStudioVisible = false; shell.IsMathStudio3DVisible = false; });
            Settle();
        }
    }

    private static void WaitDrawn()
    {
        for (int i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background).GetAwaiter().GetResult();
            Ui(() => Avalonia.Rendering.Composition.ElementComposition.GetElementVisual(s_win)!.Compositor.RequestCompositionBatchCommitAsync().Rendered).Wait(3000);
        }
    }

    private static void KeyTo(IntPtr win, int vk) { PostMessageW(win, 0x0100, vk, IntPtr.Zero); PostMessageW(win, 0x0101, vk, unchecked((IntPtr)(int)0xC0000001)); }

    private static void MouseTo(IntPtr win, uint msg, int keys, PixelPoint p) => PostMessageW(win, msg, keys, (IntPtr)((p.Y << 16) | (p.X & 0xFFFF)));

    // The window the control lies in (a menu has its own), and its middle there.
    private static (IntPtr Win, PixelPoint At) Middle(Visual v) => Ui(() =>
    {
        var top = TopLevel.GetTopLevel(v)!;
        var p = v.TranslatePoint(new Point(v.Bounds.Width / 2, v.Bounds.Height / 2), top)!.Value * top.RenderScaling;
        return (top.TryGetPlatformHandle()!.Handle, new PixelPoint((int)p.X, (int)p.Y));
    });

    private static void ClickOn(Visual v)
    {
        WaitDrawn();
        var (win, p) = Middle(v);
        MouseTo(win, 0x0200, 0, p); MouseTo(win, 0x0201, 1, p); MouseTo(win, 0x0202, 0, p);
    }

    private static void DragOn(Visual v, int dx, int dy)
    {
        WaitDrawn();
        var (win, p) = Middle(v);
        MouseTo(win, 0x0200, 0, p); MouseTo(win, 0x0201, 1, p);
        for (int i = 1; i <= 20; i++) { Thread.Sleep(15); MouseTo(win, 0x0200, 1, p + new PixelPoint(dx * i / 20, dy * i / 20)); }
        MouseTo(win, 0x0202, 0, p + new PixelPoint(dx, dy));
        WaitDrawn();
    }

    // How long the application stands still while a panel leaves the picture and comes back: all of its
    // controls are built again for the other window. The Theme gallery once had 5400 (#2479).
    private static void Moves(PickerPanelHost h, string name, double k, Action<Control, int, int, bool> drag)
    {
        // The longest time that a key press or a pointer move would have had to wait.
        static double Held(Action act)
        {
            double worst = 0;
            bool done = false;
            var beat = new Thread(() =>
            {
                while (!Volatile.Read(ref done))
                {
                    var t = Stopwatch.StartNew();
                    Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input).GetAwaiter().GetResult();
                    worst = Math.Max(worst, t.Elapsed.TotalMilliseconds);
                    Thread.Sleep(2);
                }
            }) { IsBackground = true };
            beat.Start();
            act();
            Volatile.Write(ref done, true);
            beat.Join();
            return worst;
        }
        if (!Until(() => Ui(() => h.OnPicture), 3000)) { Ok(false, $"{name}: opens on the picture"); return; }
        Settle();
        int up = (int)((Ui(() => h.Frame!.TranslatePoint(default, s_win)!.Value.Y) + 60) * k);
        double leave = Held(() => { drag(Ui(() => h.Frame!.Header), 0, -up, false); Settle(); });
        bool left = Ui(() => h.Window != null);
        int count = Ui(() => h.Frame!.GetVisualDescendants().Count());
        double back = Held(() => { drag(Ui(() => h.Frame!.Header), 0, up, true); Settle(); });
        bool returned = Ui(() => h.OnPicture);
        var list = Ui(() => h.Frame!.GetVisualDescendants().OfType<ScrollViewer>().MaxBy(s => s.Extent.Height));
        double scroll = Held(() => { for (int j = 0; j < 20; j++) { Ui(() => list!.Offset += new Vector(0, 60)); Thread.Sleep(15); } Settle(); });
        double size = Held(() => { Ui(() => h.Frame!.Fit.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent))); Settle(); });
        Ok(left && returned && leave < 1500 && back < 1500, $"{name}: out of the picture and back without a long wait (ms: out {leave:F0}, back {back:F0}, scrolled {scroll:F0}, narrow or full {size:F0}; {count} controls)");
        Ui(h.Cancel);
        Settle();
    }

    // What the screen shows, for a look; it is not compared with anything.
    private static void Shoot(string name)
    {
        if (s_shots == null) return;
        Thread.Sleep(300);
        var r = ViewRect().Screen;
        var got = Grab(r);
        Directory.CreateDirectory(s_shots);
        for (int i = 0; i < got.Length; i++) got[i] |= 0xFF000000u;
        using var bmp = new SKBitmap(new SKImageInfo(r.W, r.H, SKColorType.Bgra8888, SKAlphaType.Opaque));
        Marshal.Copy((int[])(object)got, 0, bmp.GetPixels(), got.Length);
        using var file = File.Create(Path.Combine(s_shots, name + ".png"));
        bmp.Encode(file, SKEncodedImageFormat.Png, 90);
    }

    private static void Inspect(string when)
    {
        var frame = s_host.SnapshotPresentedFrame(out int w, out int h);
        var r = new Random(5);
        int bad = 0;
        for (int i = 0; i < 500; i++)
        {
            int x = r.Next(w), y = r.Next(h);
            if (!s_view.TryPixel(x, y, out byte cr, out byte cg, out byte cb) || (frame[y * w + x] & 0xFFFFFF) != (uint)(cr << 16 | cg << 8 | cb)) bad++;
        }
        Ok(bad == 0, $"{when}: the colour under the mouse is the picture's at 500 places ({bad} wrong)");
    }

    // ── a driver reset ──────────────────────────────────────────────────

    // FF's own device is lost (simulated) while it presents nothing; the next frame must notice.
    private static void Lost(bool screen)
    {
        Say("\nDriver reset while Avalonia draws");
        if (s_host.Renderer.DeviceOwner is not DirectXRenderer dx) { Say("  skipped: not the Direct3D 11 presenter"); return; }
        int gen = dx.DeviceGeneration;
        bool gpu = s_host.UseGpuCompute;
        dx.SimulateDeviceLoss();
        Ui(() => s_host.Trigger());
        bool back = Until(() => dx.DeviceGeneration > gen, 5000);
        Settle();
        Ui(() => s_host.Trigger());
        Settle();
        Ok(back, $"FF's device is rebuilt (generation {gen} to {dx.DeviceGeneration}); GPU compute {(gpu ? "on" : "off")} before, {(s_host.UseGpuCompute ? "on" : "off")} after");
        if (screen) Screen("after the reset", "avalonia-reset");
    }

    // ── Windows ─────────────────────────────────────────────────────────

    private static bool DesktopVisible()
    {
        IntPtr d = OpenInputDesktop(0, false, 1);
        if (d == IntPtr.Zero) return false;
        CloseDesktop(d);
        // A minimised remote desktop answers with black.
        var b = ViewRect().Screen;
        return Until(() => Grab(b).Any(v => (v & 0xFFFFFF) != 0), 1500);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER { public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant; }

    [DllImport("user32.dll")] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr h);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fx, int fy, uint op);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, uint[] bits, ref BITMAPINFOHEADER bi, uint usage);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
}
