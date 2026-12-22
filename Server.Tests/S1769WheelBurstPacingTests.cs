// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1769 — a wheel-zoom burst on a 2D Mandelbrot showed nothing for up to a second (the S6 live
// trace: 36 steps in 1.5 s, 7 frames cancelled in turn, a 1071 ms gap). A wheel step is a
// RenderHint.Full, and Full went through a burst coalesce that fired a Trigger whenever 50 ms had
// passed since its last one: every second step at the trace's rate. Each Trigger cancelled the 2D
// frame in flight, so frames slower than that never landed until the burst ended. Full now goes
// through the #1757 pacer (one render in flight, the latest step fires when the frame lands).
//
// End to end, through MainViewModel, the input controller and a real render host: the window is
// sized until a settled frame takes 150 ms or more (slower than the old coalesce's Trigger
// interval), then the trace's burst is replayed (36 wheel steps, 42 ms apart). Independent checks:
//   - new images keep reaching the screen during the burst (rate and longest gap; previews count,
//     as the trace counted frames shown);
//   - the burst settles on the final view's full frame: the last full-size image equals a direct
//     full render of the view the wheel left, byte for byte (no trailing Trigger needed).
// Mutation checked: the old coalesce fails the rate / gap check in all three bursts.

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using FracturingFog;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(LiveRenderHostCollection.Name)]   // #2174: a live render host, run after the parallel phase
public sealed class S1769WheelBurstPacingTests
{
    private readonly ITestOutputHelper _out;
    public S1769WheelBurstPacingTests(ITestOutputHelper output) => _out = output;

    private sealed class VsyncRenderer : IFractalRenderer
    {
        public readonly ConcurrentQueue<(long Ticks, int W, int H, ulong Hash)> Shown = new();
        private ulong _hash;
        private int _tw, _th;
        private bool _has;
        public void UpdateTexture(uint[] c, int w, int h) { _hash = Hash(c, w * h); _tw = w; _th = h; _has = true; }
        public void Render()
        {
            Thread.Sleep(14);   // a vsync'd Present on a ~70 Hz display
            if (_has) Shown.Enqueue((Stopwatch.GetTimestamp(), _tw, _th, _hash));
        }
        public void Resize(int w, int h) { }
        public string RendererDescription => "vsync stub";
        public bool VSync { get; set; } = true;
        public void Dispose() { }
    }

    private static ulong Hash(uint[] c, int n)
    {
        ulong h = 1469598103934665603UL;   // FNV-1a 64
        for (int i = 0; i < n; i++) { h ^= c[i]; h *= 1099511628211UL; }
        return h ^ (ulong)n;
    }

    // A boundary point, so every zoom step about the window centre keeps slow-escaping pixels in view.
    private const double Cx = -0.77568377, Cy = 0.13646737;

    private static FractalViewState NewView() => new()
    {
        FractalType = FractalType.Mandelbrot,
        CenterX = Cx, CenterY = Cy, Zoom = 2,
        Quality = QualityPreset.Standard,   // 36 steps x 1.2 stay inside Standard's zoom range
        IterLocked = true, LockedIterations = 2048,
    };

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    // Wait until the pipeline is idle and nothing new has been presented for 300 ms.
    private static void WaitSettled(FractalRenderHost host, VsyncRenderer r)
    {
        var sw = Stopwatch.StartNew();
        int quiet = 0, lastCount = -1;
        while (sw.ElapsedMilliseconds < 30000)
        {
            Thread.Sleep(50);
            int n = r.Shown.Count;
            if (host.IsQuiescent && n == lastCount) { if (++quiet >= 6) return; }
            else quiet = 0;
            lastCount = n;
        }
        Assert.Fail("the render host did not settle in 30 s");
    }

    // The median time of a settled full frame at w x h (Trigger to FrameCompleted).
    private static double SettledMs(int w, int h)
    {
        var vs = NewView();
        var r = new VsyncRenderer();
        using var host = new FractalRenderHost(r, vs, w, h, ColorPalette.BuiltIns[0]);
        var done = new AutoResetEvent(false);
        host.FrameCompleted += (_, _) => done.Set();
        var times = new double[3];
        for (int i = 0; i < times.Length; i++)
        {
            WaitSettled(host, r);
            done.Reset();
            var sw = Stopwatch.StartNew();
            host.Trigger();
            Assert.True(done.WaitOne(30000));
            times[i] = sw.Elapsed.TotalMilliseconds;
        }
        Array.Sort(times);
        return times[1];
    }

    [Trait(TestSpeed.Name, TestSpeed.Slow)]
    [Fact]
    public void A_wheel_burst_keeps_showing_frames_and_settles_on_the_final_view()
    {
        // Size the window until a settled frame takes 150 ms or more: the old coalesce fired a
        // Trigger about every 85 ms of a 42 ms-step burst, so it cancelled every such frame.
        int w = 480, h = 280;
        double frameMs = SettledMs(w, h);
        for (int k = 0; k < 6 && frameMs < 150 && w < 2560; k++)
        {
            double s = Math.Sqrt(Math.Clamp(220.0 / Math.Max(frameMs, 1.0), 1.5, 16.0));
            w = Math.Min(2560, (int)(w * s)); h = Math.Min(1488, (int)(h * s));
            frameMs = SettledMs(w, h);
        }
        _out.WriteLine($"window {w} x {h}: a settled frame takes {frameMs:0} ms");
        if (frameMs < 120)
        {
            _out.WriteLine("this machine renders the largest window too fast to starve; nothing to check");
            return;
        }

        // The rate and gap are wall-clock checks: judged on the best of up to three bursts, as the
        // drag checks are (#1770). Every burst must pass the settle check.
        string? timing = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            timing = Burst(attempt, w, h);
            if (timing == null) return;
            _out.WriteLine($"#{attempt}: timing check failed ({timing}), bursting again");
        }
        Assert.Fail($"in all three bursts: {timing}");
    }

    // One burst; returns the failed timing check, or null. The settle check asserts.
    private string? Burst(int attempt, int w, int h)
    {
        var vs = NewView();
        var r = new VsyncRenderer();
        using var host = new FractalRenderHost(r, vs, w, h, ColorPalette.BuiltIns[0]);
        var input = new FractalInputController(vs);
        using var vm = new MainViewModel(host, input);   // its constructor triggers the first frame
        WaitSettled(host, r);
        while (r.Shown.TryDequeue(out _)) { }

        const int Steps = 36, StepMs = 42;   // the trace's second burst: 36 steps in 1.5 s
        long start = Stopwatch.GetTimestamp(), tick = Stopwatch.Frequency * StepMs / 1000;
        for (int i = 1; i <= Steps; i++)
        {
            input.OnWheel(new WheelInput(w / 2, h / 2, w, h, 120, InputModifiers.None));
            long next = start + i * tick;
            while (Stopwatch.GetTimestamp() < next) Thread.SpinWait(50);   // Sleep(n) rounds up to ~15 ms on Windows
        }
        long end = Stopwatch.GetTimestamp();
        WaitSettled(host, r);
        var shown = r.Shown.ToArray();

        // New images during the burst (a Present of the image already on screen shows nothing new).
        var fresh = new System.Collections.Generic.List<long>();
        ulong? prev = null;
        foreach (var s in shown.Where(s => s.Ticks <= end))
        {
            if (s.Hash != prev) fresh.Add(s.Ticks);
            prev = s.Hash;
        }
        double burstMs = Ms(end - start);
        var times = new[] { start }.Concat(fresh).Append(end).ToList();
        double maxGap = times.Zip(times.Skip(1), (a, b) => Ms(b - a)).Max();
        double fps = fresh.Count * 1000.0 / burstMs;
        _out.WriteLine($"BURST #{attempt}: {burstMs:0} ms, {Steps} steps: {fresh.Count} new images ({fps:0}/s), max gap {maxGap:0} ms");

        // The burst settles on the final view's full frame: the last full-size image is a direct
        // full render of the view the wheel left.
        Assert.Contains(shown, s => s.W == w && s.H == h);
        var settled = shown.Last(s => s.W == w && s.H == h);
        Assert.Equal(1.0, vs.Zoom / (Math.Pow(1.2, Steps) * 2), 9);   // every step applied
        while (r.Shown.TryDequeue(out _)) { }
        host.Trigger();
        WaitSettled(host, r);
        var direct = r.Shown.ToArray().Last(s => s.W == w && s.H == h);
        Assert.True(direct.Hash == settled.Hash, "the burst did not settle on the final view's full frame");

        return !(fps >= 8) ? $"{fresh.Count} new images in {burstMs:0} ms of wheel steps ({fps:0}/s)"
             : !(maxGap < 300) ? $"a {maxGap:0} ms gap with no new image during the burst ({fresh.Count} shown)"
             : null;
    }
}
