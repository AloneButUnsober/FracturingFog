// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2433: the measurements. Everything is read from the desktop itself (Desktop.cs).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using FracturingFog.Render;
using FracturingFog.Rendering;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace FracturingFog.Probes.RenderSurface;

internal static partial class Tests
{
    private static Desktop? s_desk;
    private static void Ok(bool ok, string what) => Program.Ok(ok, what);
    private static void Say(string s) => Program.Say(s);
    private static double Ms(long t) => Desktop.Ms(t);

    /// <summary>Controls belong to the UI thread.</summary>
    private static T Ui<T>(Func<T> make) => Dispatcher.UIThread.InvokeAsync(make).GetAwaiter().GetResult();

    private static IRoute Make(string name) => name switch { "native" => new NativeRoute(), "native3" => new NativeRoute(3), "shared" => new SharedRoute(), "ahead" => new SharedRoute { Ahead = true }, "upload" => new UploadRoute(), "app" => new AppRoute(), "appnative" => new AppRoute(RenderSurfaceChoice.Native), "auto" => new AppRoute(RenderSurfaceChoice.Auto), "upahead" => new UploadRoute { Ahead = true }, _ => throw new ArgumentException(name) };
    private static readonly string[] Routes = Only("native", "shared", "upload", "app");

    /// <summary>FF_RSP_ROUTES=native,app leaves the others out.</summary>
    private static string[] Only(params string[] all) => Environment.GetEnvironmentVariable("FF_RSP_ROUTES")?.Split(',') is { } want ? [.. all.Where(want.Contains)] : all;

    public static async Task Run(string[] words)
    {
        try { s_desk = new Desktop(); } catch (InvalidOperationException ex) { Say(ex.Message.Trim() + "\nWindows shows nothing right now (a remote desktop window that is minimised, or a locked screen): only the parts without a screen run."); }
        if (s_desk != null) Say($"desktop {s_desk.Width}x{s_desk.Height} at {s_desk.Hz:0.#} Hz watched on {s_desk.Name}; remote session: {(GetSystemMetrics(0x1000) != 0 ? "yes" : "no")}");
        foreach (var w in words)
        {
            var t = Stopwatch.StartNew();
            if (s_desk == null && (w is "pixels" or "pace" or "slow" or "stall" or "busy" or "size" or "cost" or "big" or "auto" or "overlay" or "fallback" or "idle" or "lost")) { Say($"\n{w}: SKIPPED, needs a visible desktop"); continue; }
            switch (w)
            {
                case "info": await Info(); break;
                case "pixels": await Pixels(); break;
                case "pace": await Pace(); break;
                case "slow": await Slow(); break;
                case "stall": await Stall(); break;
                case "busy": await Busy(); break;
                case "size": await Size(); break;
                case "cost": await Cost(); break;
                case "big": await Big(); break;
                case "auto": await Auto(); break;
                case "overlay": await Overlay(); break;
                case "adapter": await Adapter(); break;
                case "lost": await Lost(); break;
                case "lock": await Lock(); break;
                case "fallback": await Fallback(); break;
                case "idle": await Idle(); break;
                case "exports": await Exports(); break;
                case "scale": await Scale(); break;
                case "defaultadapter": continue;
                default: Say("unknown word " + w); break;
            }
            Say($"  ({w}: {t.Elapsed.TotalSeconds:0.0} s)");
            if (s_desk?.Error != null) { Say("  the desktop watcher stopped: " + s_desk.Error); s_desk.Dispose(); s_desk = new Desktop(); }
        }
        s_desk?.Dispose();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetSystemMetrics(int i);

    private static string AdapterName(byte[]? luid) => luid == null ? "none" : D3DAdapters.List().FirstOrDefault(a => a.Luid == BitConverter.ToInt64(luid))?.Name ?? BitConverter.ToString(luid);

    // ── info ────────────────────────────────────────────────────────────────

    private static async Task Info()
    {
        Say("\nWhat Avalonia offers here");
        using var r = Ui(() => new SharedRoute());
        using var s = await Stage.Open(r, s_desk);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var i = r.Interop;
            Say($"  Avalonia {typeof(Application).Assembly.GetName().Version}, scale {s.Win.RenderScaling}");
            Say("  picture handles: " + string.Join(", ", i.SupportedImageHandleTypes.Select(h => $"{h} ({i.GetSynchronizationCapabilities(h)})")));
            Say("  semaphores: " + (i.SupportedSemaphoreTypes.Count == 0 ? "none" : string.Join(", ", i.SupportedSemaphoreTypes)));
            Say($"  Avalonia draws on {AdapterName(i.DeviceLuid)}; FF renders on {D3DAdapters.Choose() switch { { Index: int k } => D3DAdapters.List()[k].Name, _ => "the default" }}");
            var ff = D3DAdapters.Choose().Index is int idx ? D3DAdapters.List()[idx].Luid : D3DAdapters.List()[0].Luid;
            Ok(i.DeviceLuid is { } l && BitConverter.ToInt64(l) == ff, "both on one adapter");
            Ok(i.SupportedImageHandleTypes.Contains(KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureGlobalSharedHandle), "shared Direct3D 11 textures can be imported");
        });
        using var n = Ui(() => new NativeRoute());
        using var s2 = await Stage.Open(n, s_desk);
        var z = n.Sizes();
        Ok(z.W == z.RealW && z.H == z.RealH, $"today's native window: {z.RealW}x{z.RealH} screen pixels; its control tells FF {z.W}x{z.H}");
    }

    // ── pixels ──────────────────────────────────────────────────────────────

    private static uint[] Noise(int w, int h, int seed, bool alpha)
    {
        var r = new Random(seed); var b = new uint[w * h];
        for (int i = 0; i < b.Length; i++) b[i] = (uint)r.NextInt64(1L << 32) | (alpha ? 0u : 0xFF000000u);
        return b;
    }

    /// <summary>Soft bands, all moving: what a drag looks like, and not the worst case for a remote desktop as noise is.</summary>
    private static uint[] Smooth(int w, int h, int shift)
    {
        var b = new uint[w * h];
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double r = Math.Sqrt((x - w / 2.0) * (x - w / 2.0) + (y - h / 2.0) * (y - h / 2.0));
                uint a = (uint)(128 + 127 * Math.Sin((r + shift) * .02)), c = (uint)(128 + 127 * Math.Sin((r + shift) * .013 + 2));
                b[y * w + x] = 0xFF000000u | a << 16 | c << 8 | ((a + c) >> 1);
            }
        });
        return b;
    }

    private static (int Bad, int Max) Differ(uint[] a, uint[] b)
    {
        int bad = 0, max = 0;
        for (int i = 0; i < a.Length; i++)
        {
            if (((a[i] ^ b[i]) & 0xFFFFFF) == 0) continue;
            bad++;
            for (int s = 0; s < 24; s += 8) max = Math.Max(max, Math.Abs((int)((a[i] >> s) & 255) - (int)((b[i] >> s) & 255)));
        }
        return (bad, max);
    }

    private static void ShowStill(IRoute r, uint[] px, int w, int h, int id)
    {
        Marker.Draw(px, w, id);
        r.Present(px, w, h); Thread.Sleep(50); r.Present(px, w, h);
        for (int t = 0; t < 100 && s_desk!.LastId(0) != id; t++) Thread.Sleep(20);
        Thread.Sleep(200);
    }

    private static async Task Pixels()
    {
        Say("\nThe picture on the desktop against the frame sent (random colours, one picture pixel to one screen pixel)");
        foreach (var name in Routes)
        {
            using var r = Ui(() => Make(name));
            using var s = await Stage.Open(r, s_desk);
            var px = Noise(s.PxW, s.PxH, 1, false);
            ShowStill(r, px, s.PxW, s.PxH, 101);
            var (bad, max) = Differ(px, s_desk!.Grab(s.PxX, s.PxY, s.PxW, s.PxH));
            Ok(bad == 0, $"{name,-7} {s.PxW}x{s.PxH}: {bad} pixels differ" + (bad > 0 ? $", by up to {max}" : ""));
            px = Noise(s.PxW, s.PxH, 2, true);
            ShowStill(r, px, s.PxW, s.PxH, 102);
            (bad, max) = Differ(px, s_desk!.Grab(s.PxX, s.PxY, s.PxW, s.PxH));
            Ok(bad == 0, $"{name,-7} frame with random transparency: {bad} pixels differ" + (bad > 0 ? $", by up to {max}" : ""));
        }
        using (var r = Ui(() => new SharedRoute(opaque: false)))
        using (var s = await Stage.Open(r, s_desk))
        {
            var px = Noise(s.PxW, s.PxH, 2, true);
            ShowStill(r, px, s.PxW, s.PxH, 103);
            var (bad, max) = Differ(px, s_desk!.Grab(s.PxX, s.PxY, s.PxW, s.PxH));
            Say($"       shared without setting alpha to 255: {bad} pixels differ, by up to {max}{(bad > 0 ? " (so the copy must set it)" : "")}");
        }
        using (var r = Ui(() => new SharedRoute(nt: true)))
        using (var s = await Stage.Open(r, s_desk))
        {
            var px = Noise(s.PxW, s.PxH, 3, false);
            ShowStill(r, px, s.PxW, s.PxH, 104);
            var (bad, _) = Differ(px, s_desk!.Grab(s.PxX, s.PxY, s.PxW, s.PxH));
            Ok(bad == 0, $"shared by NT handle: {bad} pixels differ");
        }
    }

    // ── pace ────────────────────────────────────────────────────────────────

    private sealed record PaceResult(int Sent, double Fps, double Median, double P95, double Gap, double UiGap, double Cpu, double Land);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool QueryProcessCycleTime(IntPtr p, out ulong cycles);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool QueryThreadCycleTime(IntPtr t, out ulong cycles);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    private static double s_cyclesPerMs;

    /// <summary>Processor time from the cycle counter: the usual one counts in steps of 15.6 ms and misses short work.</summary>
    private static double CpuMs()
    {
        if (s_cyclesPerMs == 0)
        {
            QueryThreadCycleTime(GetCurrentThread(), out ulong a); long t = Stopwatch.GetTimestamp();
            while (Ms(Stopwatch.GetTimestamp() - t) < 100) { }
            QueryThreadCycleTime(GetCurrentThread(), out ulong b); s_cyclesPerMs = (b - a) / Ms(Stopwatch.GetTimestamp() - t);
        }
        QueryProcessCycleTime(new IntPtr(-1), out ulong c);
        return c / s_cyclesPerMs;
    }

    /// <summary>Send numbered frames for a while, each after the last has landed, as FF's pacer does.</summary>
    private static PaceResult Send(IRoute r, Stage s, double seconds, int workMs, int w = 0, int h = 0, Action? during = null)
    {
        if (w == 0) (w, h) = (s.PxW, s.PxH);
        var buf = new[] { Smooth(w, h, 0), Smooth(w, h, 90) };
        s_desk!.Watch(0, s.PxX + Marker.X, s.PxY + Marker.Y); s_desk!.Watch(1, s.PxX + 16, s.PxY - 24);
        var sent = new Dictionary<int, long>();
        for (int i = 0; i < 10; i++) { Marker.Draw(buf[i & 1], w, 60000 + i); r.Present(buf[i & 1], w, h); }
        var land = new List<double>();
        double cpu = CpuMs(); long t0 = Stopwatch.GetTimestamp(); int id = 0;
        var end = t0 + (long)(seconds * Stopwatch.Frequency);
        var side = during == null ? null : Task.Run(during);
        while (Stopwatch.GetTimestamp() < end)
        {
            var b = buf[id & 1]; id++;
            Marker.Draw(b, w, id);
            if (workMs > 0) Thread.Sleep(workMs);
            sent[id] = Stopwatch.GetTimestamp();
            r.Present(b, w, h);
            land.Add(Ms(Stopwatch.GetTimestamp() - sent[id]));
        }
        long t1 = Stopwatch.GetTimestamp();
        double cpuShare = (CpuMs() - cpu) / Ms(t1 - t0);
        land.Sort();
        side?.Wait(); Thread.Sleep(150);
        var seen = s_desk!.Seen(0).Where(x => sent.ContainsKey(x.Id) && x.At >= t0).ToArray();
        var lat = seen.Select(x => Ms(x.At - sent[x.Id])).OrderBy(x => x).ToArray();
        var ui = s_desk!.Seen(1).Where(x => x.At >= t0 && x.At <= t1).Select(x => x.At).ToArray();
        double Gap(long[] at) { double g = 0; for (int i = 1; i < at.Length; i++) g = Math.Max(g, Ms(at[i] - at[i - 1])); return at.Length < 2 ? double.NaN : g; }
        return new(id, seen.Length / (Ms(t1 - t0) / 1000), lat.Length == 0 ? double.NaN : lat[lat.Length / 2], lat.Length == 0 ? double.NaN : lat[(int)(lat.Length * .95)], Gap(seen.Select(x => x.At).ToArray()), Gap(ui), cpuShare, land[land.Count / 2]);
    }

    private static string Row(string what, PaceResult p) => $"  {what,-26} {p.Sent,4} sent, {p.Fps,5:0.0} a second seen; frame to desktop {p.Median,5:0.0} ms (95 %: {p.P95:0.0}); longest wait picture {p.Gap:0} ms, UI {p.UiGap:0} ms; CPU {p.Cpu * 100:0} % of a core";

    private static async Task Pace()
    {
        Say("\nFrames sent one after the other (each when the last has landed), 1600x900, 3 s each");
        // Faster than the screen: frames queue up.
        foreach (var work in new[] { 0, 10 })
            foreach (var name in Only("native", "native3", "shared", "upload", "app"))
            {
                using var r = Ui(() => Make(name));
                using var s = await Stage.Open(r, s_desk);
                Say(Row($"{r.Name}, {work} ms of work", Send(r, s, 2.5, work)));
            }
    }

    private static async Task Slow()
    {
        Say("\nFrames that take 50 ms each, longer than a screen refresh: nothing queues up ('ahead': the next frame starts before the last has landed)");
        foreach (var name in Only("native", "native3", "shared", "ahead", "upload", "upahead", "app"))
        {
            using var r = Ui(() => Make(name));
            using var s = await Stage.Open(r, s_desk);
            Say(Row(name switch { "ahead" => "shared, ahead", "upahead" => "upload, ahead", _ => r.Name }, Send(r, s, 3, 50)));
        }
    }

    private static async Task Stall()
    {
        Say("\nFrames sent one after the other with the UI thread blocked for 300 ms once a second");
        foreach (var name in Routes)
        {
            using var r = Ui(() => Make(name));
            using var s = await Stage.Open(r, s_desk);
            Say(Row(name, Send(r, s, 3, 0, during: () => { for (int i = 0; i < 3; i++) { Thread.Sleep(600); Dispatcher.UIThread.InvokeAsync(() => Thread.Sleep(300)).Wait(); } })));
        }
    }

    // ── size ────────────────────────────────────────────────────────────────

    private static async Task Size()
    {
        Say("\nLarger pictures scaled down into a 1600x900 view");
        foreach (var (w, h) in new[] { (1920, 1080), (3840, 2160) })
            foreach (var name in Only("native", "shared", "ahead", "upload", "app"))
            {
                using var r = Ui(() => Make(name));
                using var s = await Stage.Open(r, s_desk);
                // The marker shrinks with the picture, so it is not read here: count landed frames.
                var p = Send(r, s, 2, 0, w, h);
                Say($"  {w}x{h} {name,-7} {p.Sent / 2.0,5:0} frames a second landed, {p.Land:0.0} ms each; longest wait of the UI {p.UiGap:0} ms; CPU {p.Cpu * 100:0} % of a core");
            }
    }

    /// <summary>The largest view that fits, or FF_RSP_BIG=WxH; try it with FF_RSP_COMPOSITION too.</summary>
    private static async Task Big()
    {
        int bw = Math.Min(s_desk!.Width - 80, 3760), bh = Math.Min(s_desk.Height - 120, 2040);
        if (Environment.GetEnvironmentVariable("FF_RSP_BIG")?.Split('x') is { Length: 2 } e) (bw, bh) = (int.Parse(e[0]), int.Parse(e[1]));
        Say($"\nA view of {bw}x{bh}, one picture pixel to one screen pixel");
        foreach (var name in Only("native", "native3", "shared", "upload", "app"))
        {
            using var r = Ui(() => Make(name));
            using var s = await Stage.Open(r, s_desk, bw, bh);
            Say(Row(r.Name, Send(r, s, 1.5, 0)));
            var p = Send(r, s, 1, 0, bw / 3, bh / 3);
            Say($"  {"",-26}   frames of a third of the width and height: {p.Sent} landed in 1 s, longest wait of the UI {p.UiGap:0} ms");
            if (r is not UploadRoute u) continue;
            Thread.Sleep(300); int still = UiPulse.Frames; Thread.Sleep(1000); still = UiPulse.Frames - still;
            u.Redraw = true; Thread.Sleep(300); int again = UiPulse.Frames; Thread.Sleep(1000); again = UiPulse.Frames - again; u.Redraw = false;
            Say($"  {"",-26}   no frames sent: Avalonia draws {still} times a second while the picture stands still, {again} when it draws the same picture again each time");
        }
    }

    /// <summary>#2439: does `auto` keep the right one, by the size of the window?</summary>
    private static async Task Auto()
    {
        int bw = Math.Min(s_desk!.Width - 80, 3760), bh = Math.Min(s_desk.Height - 120, 2040);
        Say("\nauto: pictures without a pause for 5 s, then none for 1.5 s, then again");
        foreach (var (w, h) in new[] { (1600, 900), (1920, 1080), (bw, bh) })
        {
            using var r = (AppRoute)Ui(() => Make("auto"));
            using var s = await Stage.Open(r, s_desk, w, h);
            r.Changes.Clear();
            long t0 = Stopwatch.GetTimestamp();
            var p = Send(r, s, 5, 0);
            Thread.Sleep(1500);
            double turn = r.Surface.Pictures.Meter.PeriodMs, drawn = r.Surface.Pictures.Meter.DrawnMs;
            var q = Send(r, s, 2, 0);
            Say($"  {w}x{h}: {(r.Changes.Count == 0 ? "stays with Avalonia" : $"native window after {Ms(r.Changes[0].At - t0) / 1000:0.0} s")}" +
                (r.Changes.Count > 1 ? $", then {r.Changes.Count - 1} more changes" : "") +
                $"; a turn of the screen {turn:0.0} ms, with a picture {drawn:0.0} ms; {p.Fps:0.0} a second seen, afterwards {q.Fps:0.0}");
        }
    }

    private static async Task Cost()
    {
        int bw = Math.Min(s_desk!.Width - 80, 3760), bh = Math.Min(s_desk.Height - 120, 2040);
        Say("\nWhat one frame costs, waiting for the card after each step (least of 12)");
        using (var r = Ui(() => new UploadRoute()))
        using (var s = await Stage.Open(r, s_desk))
        using (var sr = Ui(() => new SharedRoute()))
        using (var s2 = await Stage.Open(sr, s_desk))
            foreach (var (w, h) in new[] { (1600, 900), (1920, 1080), (bw, bh), (3840, 2160) })
            {
                var px = Smooth(w, h, 0); double u = 99, d = 99, m = 99, c = 99;
                for (int i = 0; i < 12; i++)
                {
                    var (a, b) = r.Cost(px, w, h); u = Math.Min(u, a); d = Math.Min(d, b);
                    (a, b) = sr.Cost(px, w, h); m = Math.Min(m, a); c = Math.Min(c, b);
                    Thread.Sleep(7);
                }
                Say($"  {w}x{h}: shared: our copy to the card {m:0.0} ms, then until Avalonia has taken it {c:0.0} ms; upload: Skia's copy on the render thread {u:0.0} ms, drawing it {d:0.0} ms");
            }
        using var dev = Ui(() => new SharedRoute());
        using var st = await Stage.Open(dev, s_desk);
        foreach (var (w, h) in new[] { (1600, 900), (1920, 1080), (3840, 2160) })
            Say($"  one copy of a {w}x{h} texture on the graphics card: {CopyMs(dev.Device, dev.Context, w, h):0.00} ms");
    }

    private static double CopyMs(ID3D11Device d, ID3D11DeviceContext c, int w, int h)
    {
        var desc = new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.ShaderResource);
        using var a = d.CreateTexture2D(desc); using var b = d.CreateTexture2D(desc);
        using var dj = d.CreateQuery(new QueryDescription(QueryType.TimestampDisjoint)); using var q0 = d.CreateQuery(new QueryDescription(QueryType.Timestamp)); using var q1 = d.CreateQuery(new QueryDescription(QueryType.Timestamp));
        c.CopyResource(b, a);
        c.Begin(dj); c.End(q0); for (int i = 0; i < 20; i++) { c.CopyResource(b, a); c.CopyResource(a, b); } c.End(q1); c.End(dj);
        QueryDataTimestampDisjoint x; ulong t0, t1;
        while (!c.GetData(dj, out x)) Thread.Sleep(1);
        while (!c.GetData(q0, out t0)) { } while (!c.GetData(q1, out t1)) { }
        return (t1 - t0) * 1000.0 / x.Frequency / 40;
    }

    // ── idle ────────────────────────────────────────────────────────────────

    private static async Task Idle()
    {
        Say("\nA still picture for 3 s (with the UI pulse running, which costs the same for all)");
        foreach (var name in Routes)
        {
            using var r = Ui(() => Make(name));
            using var s = await Stage.Open(r, s_desk);
            var px = Noise(s.PxW, s.PxH, 1, false); r.Present(px, s.PxW, s.PxH);
            Thread.Sleep(500); double c = CpuMs(); var t = Stopwatch.StartNew();
            Thread.Sleep(3000);
            Say($"  {name,-7} CPU {(CpuMs() - c) / t.Elapsed.TotalMilliseconds * 100:0.0} % of a core");
        }
    }

    // ── busy ────────────────────────────────────────────────────────────────

    private const string Burn = @"RWStructuredBuffer<uint> o : register(u0); cbuffer C : register(b0) { uint n; uint3 p; }
[numthreads(64,1,1)] void CS(uint3 id : SV_DispatchThreadID) { uint x = id.x + 1; for (uint i = 0; i < n; i++) x = x * 1664525u + 1013904223u; o[id.x] = x; }";

    private sealed class Burner : IDisposable
    {
        private readonly ID3D11DeviceContext _c; private readonly ID3D11ComputeShader _cs; private readonly ID3D11Buffer _b, _k; private readonly ID3D11UnorderedAccessView _u; private readonly ID3D11Query _q;
        public readonly double OneMs; public readonly uint N;

        public Burner(ID3D11Device d, ID3D11DeviceContext c, double targetMs)
        {
            _c = c;
            var code = Vortice.D3DCompiler.Compiler.Compile(Burn, "CS", "burn", "cs_5_0");
            _cs = d.CreateComputeShader(code.Span);
            _b = d.CreateBuffer(new BufferDescription(65536 * 4, BindFlags.UnorderedAccess, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 4));
            _u = d.CreateUnorderedAccessView(_b);
            _k = d.CreateBuffer(new BufferDescription(16, BindFlags.ConstantBuffer));
            _q = d.CreateQuery(new QueryDescription(QueryType.Event));
            N = 200; Queue(1); Finish();
            for (int i = 0; i < 16; i++)
            {
                OneMs = double.MaxValue;                           // the shortest of 4: one slow answer must not end this early
                for (int k = 0; k < 4; k++) { var t = Stopwatch.StartNew(); Queue(1); Finish(); OneMs = Math.Min(OneMs, t.Elapsed.TotalMilliseconds); }
                if (OneMs > targetMs * 0.8) break;
                N = (uint)Math.Min(N * Math.Clamp(targetMs / Math.Max(OneMs, .05), 1.2, 4), 4e6);
            }
        }

        public void Queue(int times)
        {
            _c.UpdateSubresource(new[] { N, 0u, 0u, 0u }, _k);
            _c.CSSetShader(_cs); _c.CSSetConstantBuffer(0, _k); _c.CSSetUnorderedAccessView(0, _u);
            for (int i = 0; i < times; i++) { _c.Dispatch(1024, 1, 1); if (i % 4 == 3) _c.Flush(); }
            _c.CSSetUnorderedAccessView(0, null);
        }

        /// <summary>The whole job, measured.</summary>
        public double Job(int times) { Finish(); var t = Stopwatch.StartNew(); Queue(times); Finish(); return t.Elapsed.TotalMilliseconds; }

        public void Finish() { _c.End(_q); while (!_c.IsDataAvailable(_q)) Thread.Sleep(0); }
        public void Dispose() { _q.Dispose(); _u.Dispose(); _k.Dispose(); _b.Dispose(); _cs.Dispose(); }
    }

    private static async Task Busy()
    {
        Say("\nA graphics card job of about 300 ms before every frame, in pieces of about 5 ms, 3 s each");
        const int pieces = 60;
        {
            using var r = Ui(() => new NativeRoute());
            using var s = await Stage.Open(r, s_desk);
            r.Renderer.TryGetD3D11(out var d, out var c);
            using var b = new Burner(d, c, 5);
            Say($"  the job takes {b.Job(pieces):0} ms");
            Say(Row("native", Send(new Wrapped(r, () => b.Queue(pieces)), s, 3, 0)));
        }
        foreach (var wait in new[] { false, true })
        {
            using var r = Ui(() => new SharedRoute { WaitForCopy = wait });
            using var s = await Stage.Open(r, s_desk);
            using var b = new Burner(r.Device, r.Context, 5);
            Say($"  the job takes {b.Job(pieces):0} ms");
            r.Before = () => b.Queue(pieces);
            Say(Row(wait ? "shared, after the job" : "shared, at once", Send(r, s, 3, 0)));
            r.Before = null;
        }
        {
            using var r = Ui(() => new UploadRoute());
            using var s = await Stage.Open(r, s_desk);
            D3DAdapters.CreateDevice(DriverType.Hardware, DeviceCreationFlags.BgraSupport, null, out var d, out var c).CheckError();
            using (d) using (c)
            using (var b = new Burner(d!, c!, 5))
            {
                Say($"  the job takes {b.Job(pieces):0} ms");
                Say(Row("upload, after the job", Send(new Wrapped(r, () => { b.Queue(pieces); b.Finish(); }), s, 3, 0)));
            }
        }
    }

    private sealed class Wrapped(IRoute r, Action before) : IRoute
    {
        public string Name => r.Name; public Control View => r.View; public Task Ready => r.Ready;
        public void Present(uint[] b, int w, int h) { before(); r.Present(b, w, h); }
        public void Dispose() { }
    }

    // ── overlay ─────────────────────────────────────────────────────────────

    private static async Task Overlay()
    {
        Say("\nAn Avalonia panel over the picture (left half solid, right half see-through), and a second window with the same picture");
        foreach (var name in Routes)
        {
            using var r = Ui(() => Make(name));
            using var s = await Stage.Open(r, s_desk);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                double k = s.K;
                var g = new Grid { Width = 200 / k, Height = 100 / k, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, Margin = new Thickness(400 / k, 300 / k, 0, 0) };
                g.Children.Add(new Border { Width = 100 / k, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, Background = new SolidColorBrush(Color.FromRgb(0x20, 0x40, 0x60)) });
                g.Children.Add(new Border { Width = 100 / k, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Background = new SolidColorBrush(Color.FromArgb(128, 0, 0, 0)) });
                s.Area.Children.Add(g);
            });
            var px = new uint[s.PxW * s.PxH]; Array.Fill(px, 0xFFC08040u);
            ShowStill(r, px, s.PxW, s.PxH, 201);
            var got = s_desk!.Grab(s.PxX + 400, s.PxY + 300, 200, 100);
            uint a = got[50 * 200 + 50] & 0xFFFFFF, b = got[50 * 200 + 150] & 0xFFFFFF;
            bool seen = a == 0x204060 && Near(b, 0x604020);
            Ok(seen == (name != "native"), $"{name,-7} {(seen ? "the panel shows" : "covers the panel")}: solid {a:X6} (panel 204060), see-through {b:X6} (expected 604020, picture C08040)");
            if (r is SharedRoute sr)
            {
                using var s2 = await Stage.Open(null, s_desk, 500, 300, 1000, 500, await Dispatcher.UIThread.InvokeAsync(() => new SurfaceView(sr.Surface)));
                r.Present(px, s.PxW, s.PxH); Thread.Sleep(300);
                uint c = s_desk!.Grab(s2.PxX + 250, s2.PxY + 200, 1, 1)[0] & 0xFFFFFF;
                Ok(c == 0xC08040, $"shared  the second window shows {c:X6}");
            }
            if (r is UploadRoute)
            {
                using var r2 = Ui(() => new UploadRoute());       // this route has no common texture: each window copies the frame
                using var s2 = await Stage.Open(r2, s_desk, 500, 300, 1000, 500);
                r.Present(px, s.PxW, s.PxH); r2.Present(px, s.PxW, s.PxH); Thread.Sleep(300);
                uint c = s_desk!.Grab(s2.PxX + 250, s2.PxY + 200, 1, 1)[0] & 0xFFFFFF;
                Ok(c == 0xC08040, $"upload  the second window shows {c:X6}");
            }
        }
    }

    private static bool Near(uint a, uint b) { for (int s = 0; s < 24; s += 8) if (Math.Abs((int)((a >> s) & 255) - (int)((b >> s) & 255)) > 1) return false; return true; }

    // ── scale, exports: Avalonia's own snapshot of the picture, no desktop needed ──

    private static async Task<uint[]> Snapshot(SurfaceView v, int w, int h, double scaling, double extra = 0)
    {
        var bmp = await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            v.Visual!.Size = new(w / scaling + extra, h / scaling);
            var c = ElementComposition.GetElementVisual(v)!.Compositor;
            return await c.CreateCompositionVisualSnapshot(v.Visual, scaling);
        }).WaitAsync(TimeSpan.FromSeconds(10));
        if (bmp.PixelSize != new PixelSize(w, h)) throw new InvalidOperationException($"snapshot is {bmp.PixelSize}, not {w}x{h}");
        var r = new uint[w * h];
        using var png = new System.IO.MemoryStream();
        bmp.Save(png); png.Position = 0;
        using var sk = SkiaSharp.SKBitmap.Decode(png, new SkiaSharp.SKImageInfo(w, h, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Unpremul));
        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(sk.GetPixelSpan()).CopyTo(r);
        return r;
    }

    private static async Task Scale()
    {
        Say("\nOne picture pixel to one screen pixel at other screen scales (Avalonia's snapshot of the shared picture)");
        using var r = Ui(() => new SharedRoute());
        using var s = await Stage.Open(r, s_desk!);
        foreach (var k in new[] { 1.0, 1.25, 1.5, 1.75, 2.0 })
        {
            var px = Noise(1400, 840, 11, false);
            r.Present(px, 1400, 840);
            var (bad, max) = Differ(px, await Snapshot(r.SurfaceView, 1400, 840, k));
            Ok(bad == 0, $"{k * 100:0} %: {bad} pixels differ" + (bad > 0 ? $", by up to {max}" : ""));
        }
        var q = Noise(1400, 840, 11, false);
        var (off, _) = Differ(q, await Snapshot(r.SurfaceView, 1400, 840, 1, -.5));
        Ok(off > q.Length / 2, $"control, the view half a pixel too narrow: {off} pixels differ, so the check can fail");
    }

    private static async Task Exports()
    {
        Say("\nThe same texture written by Direct3D 12 and by Vulkan");
        using var r = Ui(() => new SharedRoute(nt: true));
        using var s = await Stage.Open(r, s_desk!);
        long luid = await Dispatcher.UIThread.InvokeAsync(() => BitConverter.ToInt64(r.Interop.DeviceLuid!));
        const int w = 1600, h = 900;
        foreach (var api in new[] { "Direct3D 12", "Vulkan" })
            try
            {
                using var img = new SharedImage(r.Device, w, h, nt: true);
                var px = Noise(w, h, api.Length, false);
                string note;
                if (api == "Vulkan") note = VulkanWriter.Write(img, px, luid, 5);
                else
                {
                    using var f = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
                    IDXGIAdapter1? a; uint i = 0;
                    while (f.EnumAdapters1(i++, out a).Success && a != null && (((long)a.Description1.Luid.HighPart << 32) | a.Description1.Luid.LowPart) != luid) a.Dispose();
                    using (a) note = $"written, {D3D12Writer.Write(r.Device, r.Context, img, px, a!, 5):0.0} ms a frame";
                }
                Say($"       {api}: {note}");
                if (!note.Contains("written")) continue;
                await r.Show(img).WaitAsync(TimeSpan.FromSeconds(5));
                var (bad, max) = Differ(px, await Snapshot(r.SurfaceView, w, h, 1));
                Ok(bad == 0, $"{api}: {bad} pixels differ in Avalonia" + (bad > 0 ? $", by up to {max}" : ""));
                await Dispatcher.UIThread.InvokeAsync(async () => await img.Imported!.DisposeAsync());
            }
            catch (Exception ex) { Ok(false, $"{api}: {ex.GetType().Name}: {ex.Message.Split('\n')[0].Trim()}"); }
    }

    // ── adapter ─────────────────────────────────────────────────────────────

    private static async Task Adapter()
    {
        Say("\nA texture made on another graphics card");
        using var r = Ui(() => new SharedRoute());
        using var s = await Stage.Open(r, s_desk);
        long mine = await Dispatcher.UIThread.InvokeAsync(() => BitConverter.ToInt64(r.Interop.DeviceLuid!));
        using var f = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        for (uint i = 0; f.EnumAdapters1(i, out IDXGIAdapter1? a).Success && a != null; i++)
            using (a)
            {
                long l = ((long)a.Description1.Luid.HighPart << 32) | a.Description1.Luid.LowPart;
                if (l == mine) continue;
                foreach (bool nt in new[] { false, true })
                {
                    string what = $"{a.Description1.Description.TrimEnd('\0').Trim()}{(nt ? ", NT handle" : "")}";
                    try
                    {
                        D3D11.D3D11CreateDevice(a, DriverType.Unknown, DeviceCreationFlags.BgraSupport, null!, out ID3D11Device? d, out ID3D11DeviceContext? c).CheckError();
                        using (d) using (c)
                        using (var img = new SharedImage(d!, 256, 256, nt))
                        {
                            var im = await Dispatcher.UIThread.InvokeAsync(() => img.Import(r.Interop));
                            try { await im.ImportCompleted.WaitAsync(TimeSpan.FromSeconds(5)); Say($"       {what}: taken"); }
                            catch (Exception ex) { Say($"       {what}: refused with an exception that can be caught ({ex.GetType().Name}: {ex.Message.Split('\n')[0].Trim()})"); }
                        }
                    }
                    catch (Exception ex) { Say($"       {what}: no texture ({ex.Message.Split('\n')[0].Trim()})"); }
                }
            }
        if (s_desk == null) return;
        var p = Send(r, s, 1, 0);
        Ok(p.Fps > 20, $"the right card still works afterwards ({p.Fps:0} frames a second)");
    }

    // ── lost ────────────────────────────────────────────────────────────────

    private static async Task Lost()
    {
        Say("\nThe renderer loses its device");
        using (var r = Ui(() => new SharedRoute()))
        using (var s = await Stage.Open(r, s_desk))
        {
            var a = Send(r, s, 1, 0);
            var t = Stopwatch.StartNew(); r.LoseDevice(); double ms = t.Elapsed.TotalMilliseconds;
            var b = Send(r, s, 1, 0);
            Ok(b.Fps > a.Fps * .7, $"device thrown away and made again in {ms:0} ms: {a.Fps:0} frames a second before, {b.Fps:0} after");
        }
    }

    /// <summary>Frames of Avalonia's render thread, and turns of its UI thread, in a while.</summary>
    private static (int Render, int Ui) Alive(int ms)
    {
        int before = UiPulse.Frames, turns = 0; bool stop = false;
        var t = Task.Run(() => { while (!Volatile.Read(ref stop)) { var op = Dispatcher.UIThread.InvokeAsync(() => { }); if (op.GetTask().Wait(50)) turns++; Thread.Sleep(5); } });
        Thread.Sleep(ms); Volatile.Write(ref stop, true); t.Wait(500);
        return (UiPulse.Frames - before, turns);
    }

    private static async Task Lock()
    {
        Say("\nA frame handed over before it is finished (needs no screen: counted inside Avalonia)");
        using var r = Ui(() => new SharedRoute());
        using var s = await Stage.Open(r, s_desk);
        var px = Noise(800, 600, 1, false);
        r.Present(px, 800, 600);
        var a = Alive(1000);
        Say($"       before: {a.Render} frames, {a.Ui} turns of the UI thread a second");
        using var img = new SharedImage(r.Device, 800, 600, false);
        img.Mutex.AcquireSync(0, 1000);                            // we write, and never finish
        var import = await Dispatcher.UIThread.InvokeAsync(() => img.Import(r.Interop)); await import.ImportCompleted;
        var shown = r.Show(img);
        a = Alive(1500);
        img.Mutex.ReleaseSync(1);
        bool back = await Task.WhenAny(shown, Task.Delay(3000)) == shown;
        var b = Alive(1000);
        Say($"       never released: {a.Render} frames, {a.Ui} turns of the UI thread in 1.5 s; released: {(back ? "goes on" : "still stuck")}, {b.Render} frames, {b.Ui} turns in 1 s");
        // The renderer dies while it holds the lock: its device goes away.
        D3DAdapters.CreateDevice(DriverType.Hardware, DeviceCreationFlags.BgraSupport, null, out var d, out var c).CheckError();
        var dead = new SharedImage(d!, 800, 600, false);
        import = await Dispatcher.UIThread.InvokeAsync(() => dead.Import(r.Interop)); await import.ImportCompleted;
        dead.Mutex.AcquireSync(0, 1000);
        shown = r.Show(dead);
        Thread.Sleep(200);
        c!.ClearState(); c.Flush(); dead.Dispose(); c.Dispose(); d!.Dispose();
        a = Alive(1500);
        string end = shown.IsFaulted ? "the update failed with " + shown.Exception!.InnerException!.GetType().Name + ": " + shown.Exception.InnerException.Message.Split('\n')[0].Trim() : shown.IsCompleted ? "the update went through" : "the update still waits";
        Say($"       the renderer's device goes away while it holds the lock: {a.Render} frames, {a.Ui} turns in 1.5 s; {end}");
        r.Present(px, 800, 600);
        a = Alive(1000);
        Ok(a.Render > 0, $"afterwards {a.Render} frames, {a.Ui} turns a second");
    }

    // ── fallback ────────────────────────────────────────────────────────────

    private static async Task Fallback()
    {
        Say("\nBack to the native window while running");
        var r = Ui(() => new SharedRoute());
        using var s = await Stage.Open(r, s_desk);
        Send(r, s, .5, 0);
        IRoute n = null!; var t = Stopwatch.StartNew(); long t0 = Stopwatch.GetTimestamp();
        await Dispatcher.UIThread.InvokeAsync(() => { n = new NativeRoute(); s.Area.Children.Clear(); s.Area.Children.Add(n.View); });
        await n.Ready.WaitAsync(TimeSpan.FromSeconds(10));
        var px = Noise(s.PxW, s.PxH, 7, false); Marker.Draw(px, s.PxW, 777); n.Present(px, s.PxW, s.PxH);
        for (int i = 0; i < 100 && s_desk!.LastId(0) != 777; i++) Thread.Sleep(5);
        var hit = s_desk!.Seen(0).LastOrDefault(x => x.Id == 777);
        Ok(hit.Id == 777, $"composition to native: first native frame on the desktop after {Ms(hit.At - t0):0} ms");
        r.Dispose();
        var p = Send(n, s, 1, 0); Ok(p.Fps > 15, $"native runs on at {p.Fps:0} frames a second");
        t0 = Stopwatch.GetTimestamp();
        SharedRoute r2 = null!;
        n.Dispose();
        await Dispatcher.UIThread.InvokeAsync(() => { r2 = new SharedRoute(); s.Area.Children.Clear(); s.Area.Children.Add(r2.View); });
        await r2.Ready.WaitAsync(TimeSpan.FromSeconds(10));
        Marker.Draw(px, s.PxW, 778); r2.Present(px, s.PxW, s.PxH);
        for (int i = 0; i < 100 && s_desk!.LastId(0) != 778; i++) Thread.Sleep(5);
        hit = s_desk!.Seen(0).LastOrDefault(x => x.Id == 778);
        Ok(hit.Id == 778, $"native to composition: first frame on the desktop after {Ms(hit.At - t0):0} ms");
        r2.Dispose();
    }
}
