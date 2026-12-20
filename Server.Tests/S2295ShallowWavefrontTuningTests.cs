// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2295 — the shallow GPU schedule tuned per device (GpuWavefront.ResolveShallow).
// The wavefront schedule (#1340) was tuned on a GT 710 with 2^18 threads. Since #1481's
// TDR bands a GT 710 dispatch holds a few hundred thousand pixels, so 2^18 threads left
// each about two and the light frames ran up to 19% slower than one thread per pixel;
// with 2048-16384 threads they don't. An RTX 5080 wants other numbers again. So each
// backend times one thread per pixel and the wavefront at a few thread counts on a
// representative frame, once per device + driver + kernel source, and keeps the winner
// (the built-in 2^18 unless another beats it by GpuGroupShapes.MinGain). Checked:
//   • the pick: the incumbent stays on a tie, the fastest wins when it beats it,
//     one thread per pixel can win, failed candidates are left out, and nothing is
//     stored when none could be timed;
//   • the store: a stored winner is reused without timing, a value that is not a
//     candidate is tuned again;
//   • the knobs: only a thread with no Mode / Threads set (and tuning on) runs the
//     tuned schedule; Override puts back what was there;
//   • on the Vulkan device (skipped without one): a fresh kernel's first default
//     frame tunes once, a second kernel reuses the winner, and the default frame's
//     bytes equal one thread per pixel's; the tuning frames run against a scratch
//     band budget, so the frame after them still calibrates its shader (#2296); a
//     thread's override or Tune = false runs without tuning.

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Vulkan;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(MandelbrotGpuStaticsCollection.Name)]   // writes GpuWavefront.Mode / Threads / Tune
public sealed class S2295ShallowWavefrontTuningTests(ITestOutputHelper output)
{
    private static string UniqueDevice() => "test|" + Guid.NewGuid().ToString("N");

    // A modelled timer: each candidate's cost, and how often it was asked.
    private sealed class FakeTimer(Func<int, double> cost)
    {
        public int Calls;
        public double Measure(int threads) { Calls++; return cost(threads); }
    }

    private static Func<int, double> Costs(params (int Threads, double Ms)[] costs)
        => t => costs.First(c => c.Threads == t).Ms;

    private static readonly int B = GpuWavefront.BuiltInThreads;

    [Fact]
    public void The_Incumbent_Stays_Unless_Another_Beats_It_By_MinGain()
    {
        var c = GpuWavefront.ShallowCandidates;
        Assert.Equal(B, c[0]);
        Assert.Contains(0, c);
        // 2% faster: a tie, the built-in stays.
        var tie = new FakeTimer(t => t == 8192 ? 98.0 : 100.0);
        Assert.Equal((B, true), GpuWavefront.PickFastestShallow(c, tie.Measure));
        Assert.Equal(c.Count * (1 + GpuGroupShapes.Reps), tie.Calls);   // a warm-up and Reps runs each
        // 5% faster: it wins.
        Assert.Equal((8192, true), GpuWavefront.PickFastestShallow(c, t => t == 8192 ? 95.0 : 100.0));
        // The fastest of several that beat the incumbent.
        Assert.Equal((1 << 15, true), GpuWavefront.PickFastestShallow(c, t => t switch { 1 << 13 => 90.0, 1 << 15 => 89.0, _ => 100.0 }));
        // One thread per pixel can win.
        Assert.Equal((0, true), GpuWavefront.PickFastestShallow(c, t => t == 0 ? 80.0 : 100.0));
        // The best of the runs counts (a slow first run of a candidate doesn't sink it).
        int calls = 0;
        Assert.Equal((2048, true), GpuWavefront.PickFastestShallow(c, t => t == 2048 && ++calls == 3 ? 50.0 : 100.0));
    }

    [Fact]
    public void Failed_Candidates_Are_Left_Out_And_Nothing_Is_Stored_When_None_Is_Timed()
    {
        var c = GpuWavefront.ShallowCandidates;
        var timings = new List<GpuWavefront.ShallowTiming>();
        // The incumbent throws: the fastest of the rest wins outright (no MinGain to beat).
        Assert.Equal((1 << 17, true), GpuWavefront.PickFastestShallow(c,
            t => t == B ? throw new InvalidOperationException("lost device") : t == 1 << 17 ? 99.0 : 100.0, timings));
        Assert.DoesNotContain(timings, x => x.Threads == B);
        // NaN, zero and negative times are not times.
        Assert.Equal((8192, true), GpuWavefront.PickFastestShallow(c, t => t switch { 8192 => 50.0, 0 => double.NaN, 2048 => 0.0, _ => -1.0 }));
        // None timed: the built-in, unmeasured, and the resolve stores nothing.
        Assert.Equal((B, false), GpuWavefront.PickFastestShallow(c, _ => double.NaN));
        string device = UniqueDevice();
        Assert.Equal(B, GpuWavefront.ResolveShallow(device, "hash", _ => throw new InvalidOperationException()));
        Assert.Null(GpuGroupShapes.StoredValue(GpuGroupShapes.Key(device, GpuWavefront.ShallowSlot, "hash")));
        // A disposed kernel is not a failed candidate: it ends the tuning.
        Assert.Throws<ObjectDisposedException>(() => GpuWavefront.PickFastestShallow(c, _ => throw new ObjectDisposedException("k")));
    }

    [Fact]
    public void A_Stored_Winner_Is_Reused_And_A_Foreign_Value_Is_Tuned_Again()
    {
        string device = UniqueDevice();
        int runs = GpuWavefront.ShallowTuningRuns;
        var first = new FakeTimer(Costs((B, 33.0), (0, 44.8), (2048, 29.7), (8192, 29.6), (1 << 15, 29.8), (1 << 17, 30.2)));
        Assert.Equal(8192, GpuWavefront.ResolveShallow(device, "hash-a", first.Measure));   // the GT 710's curve
        Assert.True(first.Calls > 0);
        Assert.Equal(runs + 1, GpuWavefront.ShallowTuningRuns);
        Assert.Equal("8192", GpuGroupShapes.StoredValue(GpuGroupShapes.Key(device, GpuWavefront.ShallowSlot, "hash-a")));
        Assert.Equal(8192, GpuWavefront.LastShallowTuning!.Value.Winner);
        Assert.Equal(GpuWavefront.ShallowCandidates.Count, GpuWavefront.LastShallowTuning!.Value.Timings.Count);

        GpuGroupShapes.ForgetLoadedStore();   // a new process: the file is re-read
        var second = new FakeTimer(_ => 1.0);
        Assert.Equal(8192, GpuWavefront.ResolveShallow(device, "hash-a", second.Measure));
        Assert.Equal(0, second.Calls);
        Assert.Equal(runs + 1, GpuWavefront.ShallowTuningRuns);

        // Another kernel source is another key; a stored value that is not a candidate is tuned again.
        Assert.Equal(0, GpuWavefront.ResolveShallow(device, "hash-b", t => t == 0 ? 10.0 : 20.0));
        GpuGroupShapes.StoreValue(GpuGroupShapes.Key(device, GpuWavefront.ShallowSlot, "hash-a"), "12345");
        var third = new FakeTimer(t => t == 2048 ? 10.0 : 20.0);
        Assert.Equal(2048, GpuWavefront.ResolveShallow(device, "hash-a", third.Measure));
        Assert.True(third.Calls > 0);

        // ForgetShallow drops the device's entries (every source), nobody else's.
        string other = UniqueDevice();
        GpuWavefront.ResolveShallow(other, "hash-a", _ => 5.0);
        GpuWavefront.ForgetShallow(device);
        Assert.Null(GpuGroupShapes.StoredValue(GpuGroupShapes.Key(device, GpuWavefront.ShallowSlot, "hash-a")));
        Assert.Null(GpuGroupShapes.StoredValue(GpuGroupShapes.Key(device, GpuWavefront.ShallowSlot, "hash-b")));
        Assert.NotNull(GpuGroupShapes.StoredValue(GpuGroupShapes.Key(other, GpuWavefront.ShallowSlot, "hash-a")));
    }

    [Fact]
    public void Only_A_Thread_With_No_Schedule_Set_Runs_The_Tuned_One()
    {
        GpuWavefront.Reset();
        try
        {
            GpuWavefront.Tune = true;
            if (!GpuWavefront.ShallowTuned) Assert.Skip("FF_GPU_WAVEFRONT=0 or FF_GPU_WAVEFRONT_THREADS is set in this process");
            Assert.Equal(8192, GpuWavefront.ShallowThreads(8192));
            Assert.Equal(0, GpuWavefront.ShallowThreads(0));   // the device chose one thread per pixel

            GpuWavefront.Mode = GpuWavefront.On;               // a thread that asks for the wavefront gets Threads
            Assert.False(GpuWavefront.ShallowTuned);
            Assert.Equal(GpuWavefront.Threads, GpuWavefront.ShallowThreads(0));
            GpuWavefront.Mode = GpuWavefront.Off;
            Assert.Equal(0, GpuWavefront.ShallowThreads(8192));
            GpuWavefront.Reset();

            GpuWavefront.Threads = 4096;                       // a thread count alone: the wavefront at it
            Assert.False(GpuWavefront.ShallowTuned);
            Assert.Equal(4096, GpuWavefront.ShallowThreads(8192));
            GpuWavefront.Reset();

            GpuWavefront.Tune = false;                         // tuning off: the built-in count
            Assert.False(GpuWavefront.ShallowTuned);
            Assert.Equal(GpuWavefront.DefaultThreads, GpuWavefront.ShallowThreads(8192));
            GpuWavefront.Reset();
            Assert.Equal(GpuWavefront.TuneDefault, GpuWavefront.Tune);

            // Override sets both and puts back what was there, nested.
            GpuWavefront.Mode = GpuWavefront.On;
            GpuWavefront.Threads = 777;
            using (GpuWavefront.Override(GpuWavefront.Off, 0))
            {
                Assert.Equal(GpuWavefront.Off, GpuWavefront.Mode);
                using (GpuWavefront.Override(GpuWavefront.On, 2048))
                    Assert.Equal(2048, GpuWavefront.ShallowThreads(8192));
                Assert.Equal(0, GpuWavefront.ShallowThreads(8192));
            }
            Assert.Equal(GpuWavefront.On, GpuWavefront.Mode);
            Assert.Equal(777, GpuWavefront.Threads);
            GpuWavefront.Reset();
            GpuWavefront.Tune = true;
            using (GpuWavefront.Override(GpuWavefront.On, 2048)) Assert.False(GpuWavefront.ShallowTuned);
            Assert.True(GpuWavefront.ShallowTuned);            // nothing set before: nothing set after

            // A dispatch's groups: at most the pixels' worth of the given threads.
            Assert.Equal(128u, GpuWavefront.Groups(1_000_000, 64, 8192));
            Assert.Equal(2u, GpuWavefront.Groups(100, 64, 8192));
            Assert.Equal(1u, GpuWavefront.Groups(1_000_000, 64, 0));
        }
        finally { GpuWavefront.Reset(); }
    }

    // ── the Vulkan device ────────────────────────────────────────────────────

    private const int W = 512, H = 384, N = W * H, MaxIter = 2000;
    private const double Cx = -0.7453, Cy = 0.1127, Span = 0.01;   // seahorse valley: 3.9e8 iteration-pixels

    private sealed class Frame
    {
        public readonly int[] It = new int[N];
        public readonly float[] Sm = new float[N], Zr = new float[N], Zi = new float[N], Dr = new float[N], Di = new float[N];
        public bool Calibrated;
        public int WaveThreads;
    }

    private static VulkanComputeKernel Device()
    {
        var k = VulkanComputeKernel.TryCreateWithOwnContext();
        if (k is null) Assert.Skip("no Vulkan device on this host");
        return k;
    }

    // A default frame unless a schedule is given.
    private static Frame Render(VulkanComputeKernel k, int? schedule = null)
    {
        var f = new Frame();
        k.SetPalette(null);
        if (schedule is int s) GpuWavefront.Mode = s;
        try { k.Run(W, H, Cx, Cy, Span / W, MaxIter, 4.0, f.It, f.Sm, f.Zr, f.Zi, f.Dr, f.Di); }
        finally { if (schedule != null) GpuWavefront.Reset(); }
        f.Calibrated = k.LastShallowCalibrated;
        f.WaveThreads = k.LastShallowWaveThreads;
        return f;
    }

    private static string? FirstDifference(Frame a, Frame b)
    {
        for (int i = 0; i < N; i++)
        {
            if (a.It[i] != b.It[i]) return $"iter at ({i % W}, {i / W})";
            foreach (var (x, y, n) in new[] { (a.Sm, b.Sm, "smooth"), (a.Zr, b.Zr, "zr"), (a.Zi, b.Zi, "zi"), (a.Dr, b.Dr, "dr"), (a.Di, b.Di, "di") })
                if (BitConverter.SingleToInt32Bits(x[i]) != BitConverter.SingleToInt32Bits(y[i])) return $"{n} at ({i % W}, {i / W})";
        }
        return null;
    }

    private static void RequireTuning()
    {
        GpuWavefront.Reset();
        if (!GpuWavefront.ShallowTuned) Assert.Skip("tuning is off in this process (FF_GPU_WAVEFRONT=0 / _TUNE=0 / _THREADS)");
    }

    [Fact]
    public void A_Default_Frame_Tunes_Once_Per_Device_And_Matches_One_Thread_Per_Pixel()
    {
        RequireTuning();
        using var k = Device();
        GpuWavefront.ForgetShallow(k.GroupShapeDeviceKey);
        int runs = GpuWavefront.ShallowTuningRuns;
        var def = Render(k);
        Assert.Equal(runs + 1, GpuWavefront.ShallowTuningRuns);
        var tuning = GpuWavefront.LastShallowTuning!.Value;
        output.WriteLine($"tuned {k.ShallowWaveThreads}: {string.Join(", ", tuning.Timings)}");
        Assert.Contains(k.ShallowWaveThreads, GpuWavefront.ShallowCandidates);
        Assert.Equal(GpuWavefront.ShallowCandidates.Count, tuning.Timings.Count);   // every candidate timed
        Assert.Equal(k.ShallowWaveThreads, def.WaveThreads);
        Assert.Equal(k.ShallowWaveThreads > 0, k.LastFrameWavefront);

        // The schedule never changes a byte.
        var off = Render(k, GpuWavefront.Off);
        Assert.Equal(0, off.WaveThreads);
        Assert.Null(FirstDifference(def, off));
        var on = Render(k, GpuWavefront.On);
        Assert.Equal(GpuWavefront.Threads, on.WaveThreads);
        Assert.Null(FirstDifference(on, off));

        // The next kernel on this device reuses the winner without timing.
        using var k2 = Device();
        var again = Render(k2);
        Assert.Equal(runs + 1, GpuWavefront.ShallowTuningRuns);
        Assert.Equal(k.ShallowWaveThreads, k2.ShallowWaveThreads);
        Assert.Equal(k.ShallowWaveThreads, again.WaveThreads);
        Assert.Null(FirstDifference(again, off));
    }

    [Fact]
    public void The_Tuning_Frames_Leave_The_Frames_Band_Budget_Alone()
    {
        RequireTuning();
        using var k = Device();
        GpuWavefront.ForgetShallow(k.GroupShapeDeviceKey);
        int runs = GpuWavefront.ShallowTuningRuns;
        // The tuning's 1080p frames calibrate this very shader (#2296) in their scratch budget;
        // the frame after them, over CalibrateAboveWork, must still calibrate it in its own.
        var f = Render(k);
        Assert.Equal(runs + 1, GpuWavefront.ShallowTuningRuns);
        Assert.True(f.Calibrated, "the frame's budget was already calibrated: the tuning frames wrote to it");
        Assert.False(Render(k).Calibrated);   // and only once
    }

    [Fact]
    public void A_Thread_Override_Or_Tune_Off_Runs_Without_Tuning()
    {
        RequireTuning();
        using var k = Device();
        GpuWavefront.ForgetShallow(k.GroupShapeDeviceKey);
        int runs = GpuWavefront.ShallowTuningRuns;
        Assert.Equal(GpuWavefront.Threads, Render(k, GpuWavefront.On).WaveThreads);
        Assert.Equal(0, Render(k, GpuWavefront.Off).WaveThreads);
        GpuWavefront.Threads = 4096;
        try { Assert.Equal(4096, Render(k).WaveThreads); }
        finally { GpuWavefront.Reset(); }
        GpuWavefront.Tune = false;
        try { Assert.Equal(GpuWavefront.DefaultThreads, Render(k).WaveThreads); }
        finally { GpuWavefront.Reset(); }
        Assert.Equal(runs, GpuWavefront.ShallowTuningRuns);
        Assert.Equal(GpuWavefront.BuiltInThreads, k.ShallowWaveThreads);   // unresolved
        // The first default frame then tunes.
        var f = Render(k);
        Assert.Equal(runs + 1, GpuWavefront.ShallowTuningRuns);
        Assert.Equal(k.ShallowWaveThreads, f.WaveThreads);
    }
}
