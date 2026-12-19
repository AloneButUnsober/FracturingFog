// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2296 — the shallow GPU kernels' TDR band budget, learned per device and shader from
// measured throughput (ShallowBandBudget). The fixed #1481 budget (1e9 iteration-pixels)
// split an RTX 5080's frames into bands smaller than one wave of threads, so a frame
// cost bands × its slowest pixel's latency (1.4-13.6x slower than one band). Checked:
//   • the policy: the budget starts at the floor (the #1481 budget), grows at most
//     MaxGrowth per observed frame, settles at TargetBandMs of the best measured
//     throughput, never drops below the floor (a GT 710's rates stay at it), is never
//     shrunk by a slower frame, ignores frames too short or without GPU timestamps,
//     stops at the ceiling, and is the floor when FF_SHALLOW_ADAPTIVE=0; on random
//     observation sequences the budget stays within [floor, max(floor, best rate ×
//     TargetBandMs)] and within MaxGrowth of the last one — the TDR bound, checked
//     against the observations, not the class's own state;
//   • sample frames: the first SettleFrames of a shader, then one in SampleEvery; an
//     unread sample frame leaves the next one a sample; ForceSample;
//   • shader keys separate kinds, themes, trap output and schedule;
//   • band sizing with a learned budget keeps #1481's coverage rule;
//   • on whatever Vulkan device the host has (skipped without one): a sample frame (the
//     FF_COUNT_STEPS variant) gives the same bytes as an uncounted one for the base,
//     colour and orbit colour kernels, both schedules; its step count is exactly the sum
//     of floor(iterations / 16) * 16 with the periodicity check off (the view has no
//     bulb-skipped pixels) and at most that with it on; and a learned budget bands the
//     frame as ShallowBands does with it, the bytes unchanged.
// The D3D11 kernel is covered by --gpubandprobe shallow (same checks).

using System;
using System.Linq;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Vulkan;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(MandelbrotGpuStaticsCollection.Name)]   // writes ShallowBandBudget.Enabled / GpuWavefront.Mode
public sealed class S2296ShallowBandBudgetTests : IDisposable
{
    private readonly bool _savedEnabled = ShallowBandBudget.Enabled;
    private readonly int _savedRows = MandelbrotKernelSource.ShallowBandRowsOverride;

    public S2296ShallowBandBudgetTests()
    {
        ShallowBandBudget.Enabled = true;
        MandelbrotKernelSource.ShallowBandRowsOverride = 0;
    }

    public void Dispose()
    {
        ShallowBandBudget.Enabled = _savedEnabled;
        MandelbrotKernelSource.ShallowBandRowsOverride = _savedRows;
        GpuWavefront.Mode = GpuWavefront.Default;
        GpuPeriodicity.Reset();
    }

    private const long Floor = ShallowBandBudget.Floor;
    private const double Target = ShallowBandBudget.TargetBandMs / 1000.0;   // seconds

    // A frame of `rate` steps per second, timed at 10 ms.
    private static long Observe(ShallowBandBudget b, long key, double rate)
        => b.Observe(key, rate * 0.010, 10.0);

    // ── policy ───────────────────────────────────────────────────────────────

    [Fact]
    public void Starts_At_The_Floor_And_Climbs_At_Most_MaxGrowth_Per_Frame_To_The_Target()
    {
        var b = new ShallowBandBudget();
        Assert.Equal(Floor, b.For(1));
        const double rate = 1.5e12;   // about an RTX 5080's, steps per second
        double target = rate * Target;
        long prev = Floor;
        int frames = 0;
        while (prev < target * (1 - 1e-9) && frames < 20)
        {
            long next = Observe(b, 1, rate);
            Assert.True(next <= prev * ShallowBandBudget.MaxGrowth, $"frame {frames}: {prev} -> {next}");
            Assert.True(next > prev, $"frame {frames}: stuck at {prev}");
            prev = next;
            frames++;
        }
        Assert.InRange(prev, target * (1 - 1e-9), target * (1 + 1e-9));
        Assert.InRange(frames, 3, 5);   // 1e9 -> 1.5e11 at x4 a frame
        Assert.Equal(prev, b.For(1));
        Assert.Equal(prev, Observe(b, 1, rate));   // settled
    }

    [Fact]
    public void A_Gt710_Never_Leaves_The_Floor()
    {
        // --gpubandprobe shallow on the GT 710 (2026-12-19): 2.9e8 (orbit theme, Vulkan) to
        // 6.3e9 (base, wavefront) steps per second; TargetBandMs of them is under 1e9.
        var b = new ShallowBandBudget();
        foreach (double rate in new[] { 2.9e8, 3.5e9, 6.3e9, 9.9e9 })
            for (int i = 0; i < 10; i++) Assert.Equal(Floor, Observe(b, 7, rate));
    }

    [Fact]
    public void A_Slower_Frame_Never_Shrinks_The_Budget()
    {
        var b = new ShallowBandBudget();
        for (int i = 0; i < 6; i++) Observe(b, 1, 1e12);
        long settled = b.For(1);
        Assert.InRange(settled, 1e12 * Target * (1 - 1e-9), 1e12 * Target * (1 + 1e-9));
        // A small preview frame is latency-bound: it measures a far lower rate.
        Assert.Equal(settled, Observe(b, 1, 1e10));
        Assert.InRange(b.BestRate(1), 1e12 * (1 - 1e-9), 1e12 * (1 + 1e-9));
    }

    [Fact]
    public void Short_Untimed_Or_Empty_Frames_Are_Not_Measured()
    {
        var b = new ShallowBandBudget();
        Assert.Equal(Floor, b.Observe(1, 1e12, ShallowBandBudget.MinMeasuredMs / 2));   // 2e15 steps/s if believed
        Assert.Equal(Floor, b.Observe(1, 1e12, null));
        Assert.Equal(Floor, b.Observe(1, 1e12, 0));
        Assert.Equal(Floor, b.Observe(1, 0, 10));
        Assert.Equal(Floor, b.Observe(1, double.NaN, 10));
        Assert.Equal(0, b.BestRate(1));
    }

    [Fact]
    public void The_Budget_Stops_At_The_Ceiling()
    {
        var b = new ShallowBandBudget();
        for (int i = 0; i < 40; i++) Observe(b, 1, 1e17);
        Assert.Equal(ShallowBandBudget.Ceiling, b.For(1));
    }

    [Fact]
    public void Disabled_Is_The_Floor_And_Counts_Nothing()
    {
        var b = new ShallowBandBudget();
        for (int i = 0; i < 6; i++) Observe(b, 1, 1e12);
        ShallowBandBudget.Enabled = false;
        Assert.Equal(Floor, b.For(1, out bool count));
        Assert.False(count);
        Assert.Equal(Floor, Observe(b, 1, 1e12));
        ShallowBandBudget.Enabled = true;
        Assert.True(b.For(1) > Floor);   // what it learned is kept
    }

    [Fact]
    public void Random_Observations_Keep_The_Tdr_Bound()
    {
        // Independent of the class's state: the bound follows from the observations alone.
        var rng = new Random(2296);
        for (int run = 0; run < 200; run++)
        {
            var b = new ShallowBandBudget();
            long prev = Floor;
            double best = 0;
            for (int i = 0; i < 30; i++)
            {
                double ms = rng.NextDouble() < 0.1 ? rng.NextDouble() * 0.6 : 0.5 + rng.NextDouble() * 200;
                double steps = Math.Pow(10, 6 + rng.NextDouble() * 9);
                double? timed = rng.NextDouble() < 0.05 ? null : ms;
                if (timed is double t && t >= ShallowBandBudget.MinMeasuredMs) best = Math.Max(best, steps / (t / 1000.0));
                long next = b.Observe(3, steps, timed);
                Assert.InRange(next, Floor, ShallowBandBudget.Ceiling);
                Assert.True(next <= Math.Max(Floor, best * Target) + 1, $"run {run} frame {i}: {next} > TargetBandMs of {best:0.00e0}/s");
                Assert.True(next <= Math.Max(Floor, prev * ShallowBandBudget.MaxGrowth), $"run {run} frame {i}: {prev} -> {next}");
                Assert.True(next >= prev, $"run {run} frame {i}: shrank {prev} -> {next}");
                prev = next;
            }
        }
    }

    // ── sample frames ────────────────────────────────────────────────────────

    [Fact]
    public void Sample_Frames_Settle_Then_Come_One_In_SampleEvery()
    {
        var b = new ShallowBandBudget();
        var counted = new bool[60];
        for (int f = 0; f < counted.Length; f++)
        {
            b.For(5, out counted[f]);
            if (counted[f]) Observe(b, 5, 1e9);
        }
        for (int f = 0; f < ShallowBandBudget.SettleFrames; f++) Assert.True(counted[f], $"settle frame {f}");
        int[] after = Enumerable.Range(ShallowBandBudget.SettleFrames, counted.Length - ShallowBandBudget.SettleFrames)
                                .Where(f => counted[f]).ToArray();
        Assert.Equal(ShallowBandBudget.SettleFrames - 1 + ShallowBandBudget.SampleEvery, after[0]);
        for (int i = 1; i < after.Length; i++) Assert.Equal(ShallowBandBudget.SampleEvery, after[i] - after[i - 1]);
        // Other shaders keep their own count.
        b.For(6, out bool other);
        Assert.True(other);
    }

    [Fact]
    public void An_Unread_Sample_Frame_Leaves_The_Next_One_A_Sample_And_ForceSample_Overrides()
    {
        var b = new ShallowBandBudget();
        for (int f = 0; f < ShallowBandBudget.SettleFrames; f++) { b.For(5, out _); Observe(b, 5, 1e9); }
        for (int f = 1; f < ShallowBandBudget.SampleEvery; f++) { b.For(5, out bool c); Assert.False(c, $"frame {f}"); }
        b.For(5, out bool due);
        Assert.True(due);
        b.For(5, out bool still);   // the due frame was not observed (a deferred frame)
        Assert.True(still);
        b.ForceSample = false;
        b.For(5, out bool forcedOff);
        Assert.False(forcedOff);
        b.ForceSample = true;
        Observe(b, 5, 1e9);
        b.For(5, out bool forcedOn);
        Assert.True(forcedOn);
    }

    [Fact]
    public void Shader_Keys_Separate_Kind_Theme_Trap_And_Schedule()
    {
        int plain = MandelbrotKernelSource.VariantKey((int)FractalKind.Mandelbrot, GpuPeriodicity.On);
        int julia = MandelbrotKernelSource.VariantKey((int)FractalKind.Julia, GpuPeriodicity.On);
        var keys = new[]
        {
            ShallowBandBudget.Key(plain, null, false, false),
            ShallowBandBudget.Key(julia, null, false, false),
            ShallowBandBudget.Key(plain, "theme-a", false, false),
            ShallowBandBudget.Key(plain, "theme-b", false, false),
            ShallowBandBudget.Key(plain, "theme-a", true, false),
            ShallowBandBudget.Key(plain, null, false, true),
        };
        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.Equal(keys[2], ShallowBandBudget.Key(plain, "theme-a", false, false));
        // The counting variant is its own binary, but shares the shader's budget (hosts key it without the bit).
        Assert.NotEqual(plain, plain | MandelbrotKernelSource.CountStepsBit);
        Assert.Contains("#define FF_COUNT_STEPS", MandelbrotKernelSource.ForVariant("x", plain | MandelbrotKernelSource.CountStepsBit));
        Assert.DoesNotContain("#define FF_COUNT_STEPS", MandelbrotKernelSource.ForVariant("x", plain));   // a shader define, not an env var
        Assert.Contains("#define FF_PERIODICITY 1", MandelbrotKernelSource.ForVariant("x", plain | MandelbrotKernelSource.CountStepsBit));
    }

    // ── band sizing with a learned budget ────────────────────────────────────

    public static TheoryData<int, int, int, long> LearnedFrames() => new()
    {
        { 3072, 2304, 10_000, 4_000_000_000 }, { 3072, 2304, 10_000, 150_000_000_000 },
        { 512, 384, 100_000, 150_000_000_000 }, { 3840, 2160, 1_000_000, 150_000_000_000 },
        { 7680, 4320, 50_000_000, ShallowBandBudget.Ceiling }, { 1920, 1080, 4000, Floor },
    };

    [Theory]
    [MemberData(nameof(LearnedFrames))]
    public void Bands_Cover_Every_Row_Once_Within_A_Learned_Budget(int w, int h, int maxIter, long budget)
    {
        const int groupRows = 8;
        var bands = MandelbrotKernelSource.ShallowBands(w, h, maxIter, groupRows, iterBudget: budget);
        long perRow = (long)w * maxIter;
        int next = 0;
        for (int b = 0; b < bands.Length; b++)
        {
            var (rowBase, rows) = bands[b];
            bool last = b == bands.Length - 1;
            Assert.Equal(next, rowBase);
            Assert.True(rows > 0);
            if (!last) Assert.Equal(0, rows % groupRows);
            if (rows > groupRows) Assert.True(rows * perRow <= budget, $"band {b}: {rows * perRow} > {budget}");
            if (!last) Assert.True((rows + groupRows) * perRow > budget, $"band {b}: room for more");
            next += rows;
        }
        Assert.Equal(h, next);
        if ((long)h * perRow <= budget) Assert.Single(bands);
    }

    // ── Vulkan: sample frames ────────────────────────────────────────────────

    private const int W = 256, H = 192, N = W * H;
    private const double Cx = -1.7548776662466927, Cy = 0.0, Span = 0.04;   // period-3 minibrot: no bulb-skipped pixels
    private const int MaxIter = 4000;

    public enum Variant { Base, Colour, Orbit }

    private sealed class Frame
    {
        public readonly int[] It = new int[N];
        public readonly float[] Sm = new float[N], Zr = new float[N], Zi = new float[N], Dr = new float[N], Di = new float[N], Trap = new float[N];
        public readonly uint[] Col = new uint[N];
        public long Steps, Budget;
        public int Bands;
    }

    private static VulkanComputeKernel Device()
    {
        var k = VulkanComputeKernel.TryCreateWithOwnContext();
        if (k is null) Assert.Skip("no Vulkan device on this host");
        return k;
    }

    private static IGpuHlslPalette Palette(Variant v)
    {
        if (v == Variant.Colour) return ColorPalette.BuiltIns.OfType<IGpuHlslPalette>().First();
        bool prev = InterpretedOrbitColorMap.GpuEnabled;
        InterpretedOrbitColorMap.GpuEnabled = true;
        try
        {
            var m = InterpretedColorMap.TryCreate(
                "return hsv(saturate(trapMin + stripeAvg * 0.3 + tiaAvg * 0.2), saturate(0.4 + trapRing), saturate(0.3 + curvature * 0.1));",
                null, out string? err);
            Assert.Null(err);
            return Assert.IsAssignableFrom<IGpuHlslPalette>(m);
        }
        finally { InterpretedOrbitColorMap.GpuEnabled = prev; }
    }

    private static Frame Render(VulkanComputeKernel k, Variant variant, int schedule, int periodicity, bool? count,
                                double cx = Cx, int bandRows = 0)
    {
        var f = new Frame();
        k.SetPalette(variant == Variant.Base ? null : Palette(variant));
        if (variant != Variant.Base) Assert.True(k.HasGpuPalette, $"{variant} palette did not compile");
        GpuWavefront.Mode = schedule;
        GpuPeriodicity.Mode = periodicity;
        k.ShallowBudget.ForceSample = count;
        MandelbrotKernelSource.ShallowBandRowsOverride = bandRows;
        try
        {
            k.Run(W, H, cx, Cy, Span / W, MaxIter, 4.0, f.It, f.Sm, f.Zr, f.Zi, f.Dr, f.Di, null,
                  FractalKind.Mandelbrot, 0f, 0f,
                  colorDst: variant == Variant.Base ? null : f.Col,
                  trapDst: variant == Variant.Orbit ? f.Trap : null);
        }
        finally
        {
            GpuWavefront.Mode = GpuWavefront.Default;
            GpuPeriodicity.Reset();
            k.ShallowBudget.ForceSample = null;
            MandelbrotKernelSource.ShallowBandRowsOverride = 0;
        }
        f.Steps = k.LastShallowSteps;
        f.Budget = k.LastShallowBandBudget;
        f.Bands = k.LastShallowBandCount;
        return f;
    }

    private static string? FirstDifference(Frame a, Frame b)
    {
        for (int i = 0; i < N; i++)
        {
            if (a.It[i] != b.It[i]) return $"iter at ({i % W}, {i / W})";
            if (a.Col[i] != b.Col[i]) return $"colour at ({i % W}, {i / W})";
            foreach (var (x, y, n) in new[] { (a.Sm, b.Sm, "smooth"), (a.Zr, b.Zr, "zr"), (a.Zi, b.Zi, "zi"),
                                              (a.Dr, b.Dr, "dr"), (a.Di, b.Di, "di"), (a.Trap, b.Trap, "trap") })
                if (BitConverter.SingleToInt32Bits(x[i]) != BitConverter.SingleToInt32Bits(y[i])) return $"{n} at ({i % W}, {i / W})";
        }
        return null;
    }

    private static long Units(Frame f) => f.It.Sum(i => (long)(i >> 4) << 4);

    public static TheoryData<Variant, int> Kernels() => new()
    {
        { Variant.Base, GpuWavefront.Off }, { Variant.Base, GpuWavefront.On },
        { Variant.Colour, GpuWavefront.Off }, { Variant.Colour, GpuWavefront.On },
        { Variant.Orbit, GpuWavefront.Off }, { Variant.Orbit, GpuWavefront.On },
    };

    [Theory]
    [MemberData(nameof(Kernels))]
    public void A_Sample_Frame_Equals_An_Uncounted_One_And_Counts_Its_Steps(Variant variant, int schedule)
    {
        using var k = Device();
        foreach (int periodicity in new[] { GpuPeriodicity.Off, GpuPeriodicity.On })
        {
            Frame plain = Render(k, variant, schedule, periodicity, count: false);
            Assert.Equal(-1, plain.Steps);
            Assert.True(plain.It.Distinct().Count() > 50, "precondition: a flat frame");
            Render(k, variant, schedule, periodicity, count: false, cx: -0.7453);   // dirty every buffer
            Frame counted = Render(k, variant, schedule, periodicity, count: true);
            Assert.Null(FirstDifference(plain, counted));
            long units = Units(plain);
            if (periodicity == GpuPeriodicity.Off) Assert.Equal(units, counted.Steps);
            else Assert.InRange(counted.Steps, 1, units);
        }
    }

    [Fact]
    public void A_Wavefront_Sample_Frame_In_Bands_Equals_One_Band()
    {
        // The band counters sit past the step counter in a counting frame.
        using var k = Device();
        Frame whole = Render(k, Variant.Base, GpuWavefront.On, GpuPeriodicity.On, count: true, bandRows: H);
        Assert.Equal(1, whole.Bands);
        Render(k, Variant.Base, GpuWavefront.On, GpuPeriodicity.On, count: true, cx: -0.7453, bandRows: H);
        Frame banded = Render(k, Variant.Base, GpuWavefront.On, GpuPeriodicity.On, count: true, bandRows: 64);
        Assert.True(banded.Bands >= 3, $"{banded.Bands} bands");
        Assert.Null(FirstDifference(whole, banded));
        Assert.Equal(whole.Steps, banded.Steps);
    }

    [Fact]
    public void A_Learned_Budget_Bands_The_Frame_As_ShallowBands_Does()
    {
        using var k = Device();
        Frame first = Render(k, Variant.Base, GpuWavefront.Off, GpuPeriodicity.Off, count: false);
        Assert.Equal(Floor, first.Budget);
        double best = 0;
        for (int i = 0; i < ShallowBandBudget.SettleFrames; i++)
        {
            Render(k, Variant.Base, GpuWavefront.Off, GpuPeriodicity.Off, count: true);
            if (k.LastGpuStageTimes is { DispatchMs: >= ShallowBandBudget.MinMeasuredMs } t && k.LastShallowSteps > 0)
                best = Math.Max(best, k.LastShallowSteps / (t.DispatchMs / 1000.0));
        }
        Frame learned = Render(k, Variant.Base, GpuWavefront.Off, GpuPeriodicity.Off, count: false);
        Assert.InRange(learned.Budget, Floor, (long)Math.Max(Floor, best * Target) + 1);
        Assert.Equal(MandelbrotKernelSource.ShallowBands(W, H, MaxIter, 64, null, learned.Budget).Length, learned.Bands);
        Assert.Null(FirstDifference(first, learned));
    }
}
