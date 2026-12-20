// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2296 follow-up — calibration of the shallow band budget (ShallowBandBudget.Calibrate).
// On an RTX 5080 a deep-cap exterior frame stayed latency-bound in its bands (S1340's
// Elephant valley: 63 ms in 106 bands, 3.0 ms in one), so its own throughput never
// showed the budget. The kernels now run a short synthetic all-interior frame of the
// shader first and take the budget from its rate. Checked:
//   • the ramp on modelled GPUs (time = launch + pixels · (cap + a pixel's fixed cost) /
//     rate): an RTX 5080 reaches TargetBandMs of its rate in a few dispatches, none long;
//     a GT 710 calibrates within 10 % of its rate and keeps the floor; a heavy shader on
//     it (the orbit colour kernel's 6.6e8 steps/s) gets a floor that keeps a floor band
//     under MaxFloorBandMs;
//   • the TDR bound on random modelled GPUs, from the model alone: no calibration dispatch
//     is long, and a band of the budget, every pixel at the cap, takes at most
//     TargetBandMs (MaxFloorBandMs at the shader's floor);
//   • a bad GPU timestamp can't make the device look faster than half its wall time; a
//     dispatch that counted the wrong steps or threw fails the calibration and leaves the
//     budget; after MaxCalibrationFailures the shader stops calibrating; disabled, nothing
//     runs;
//   • when a frame calibrates (CalibrateAboveWork, again on a frame twice the size of an
//     unsaturated calibration, never with FF_SHALLOW_BANDROWS); later observations keep
//     the calibrated floor; Multibrot exponents are separate shaders;
//   • the calibration view is interior (float, as the kernels iterate) for every kind;
//   • on whatever Vulkan device the host has (skipped without one): a frame that
//     calibrates gives the same bytes as one that does not (base, colour, orbit colour);
//     calibration succeeds for every kind (the GPU counted every step it expected); the
//     worst case (every pixel at the cap) takes at most the bound per budget's worth; a
//     masked frame never calibrates.
// The D3D11 kernel is covered by --gpubandprobe shallow (calibration, worst case).

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Vulkan;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(MandelbrotGpuStaticsCollection.Name)]   // writes ShallowBandBudget.Enabled / GpuWavefront.Mode / GpuPeriodicity.Mode
public sealed class S2296ShallowCalibrationTests : IDisposable
{
    private readonly bool _savedEnabled = ShallowBandBudget.Enabled;
    private readonly int _savedRows = MandelbrotKernelSource.ShallowBandRowsOverride;

    public S2296ShallowCalibrationTests()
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
    private const double Target = ShallowBandBudget.TargetBandMs / 1000.0;      // seconds
    private const double FloorBand = ShallowBandBudget.MaxFloorBandMs / 1000.0; // seconds

    // A modelled GPU: `rate` steps per second at full occupancy, a pixel's fixed cost of
    // `perPixel` steps, `launchMs` per dispatch; the timestamps read `gpuScale` of the
    // GPU time (1 = true, null = none), the wall time 0.05 ms more.
    private sealed class Gpu(double rate, double perPixel = 48, double launchMs = 0.02, double? gpuScale = 1)
    {
        public readonly List<(int Rows, int Cap, double Ms)> Dispatches = new();

        public ShallowBandBudget.CalibrationSample Run(int width, int rows, int cap)
        {
            double px = (double)width * rows;
            double ms = launchMs + px * (cap + perPixel) / rate * 1000.0;
            Dispatches.Add((rows, cap, ms));
            return new(px * cap, gpuScale is double g ? ms * g : null, ms + 0.05);
        }
    }

    private static long Calibrate(ShallowBandBudget b, long key, Gpu gpu, int width, int height)
        => b.Calibrate(key, width, ShallowBandBudget.CalibrationRows(width, height), (rows, cap) => gpu.Run(width, rows, cap));

    // ── the ramp on modelled GPUs ────────────────────────────────────────────

    [Fact]
    public void A_Fast_Gpu_Reaches_Its_Budget_In_A_Few_Short_Dispatches()
    {
        var b = new ShallowBandBudget();
        var gpu = new Gpu(2.5e12);   // about an RTX 5080's
        long budget = Calibrate(b, 1, gpu, 3072, 1728);
        Assert.InRange(budget, 0.9 * 2.5e12 * Target, 2.5e12 * Target);
        Assert.InRange(gpu.Dispatches.Count, 2, 4);
        Assert.All(gpu.Dispatches, d => Assert.True(d.Ms <= 1.5 * ShallowBandBudget.CalibrationStepMs, $"{d.Ms:F1} ms"));
        Assert.True(gpu.Dispatches[0].Ms < 1, $"first dispatch {gpu.Dispatches[0].Ms:F2} ms");
        // The rate is taken on the whole calibration frame (the GPU's waves), at a high cap.
        var last = gpu.Dispatches[^1];
        Assert.Equal(ShallowBandBudget.CalibrationRows(3072, 1728), last.Rows);
        Assert.True(last.Cap >= ShallowBandBudget.CalibrationMinFinalCap);
        Assert.Equal(budget, b.For(1));
        Assert.Equal(Floor, b.FloorOf(1));
        Assert.Equal(3072L * ShallowBandBudget.CalibrationRows(3072, 1728), b.CalibratedPixels(1));
    }

    [Fact]
    public void A_Gt710_Calibrates_Close_To_Its_Rate_And_Keeps_The_Floor()
    {
        // --gpubandprobe shallow on the GT 710 (2026-12-19): the base kernel's worst case ran
        // 8.6e9 steps/s (Vulkan); cap 16 over a 1080p frame read 2.1e9 (a pixel's fixed cost).
        var b = new ShallowBandBudget();
        var gpu = new Gpu(8.6e9, perPixel: 48, launchMs: 0.05);
        Assert.Equal(Floor, Calibrate(b, 2, gpu, 1920, 1080));
        Assert.InRange(b.BestRate(2), 0.93 * 8.6e9, 8.6e9);   // taken at a high cap (90 % at the first long one, cap 464)
        Assert.Equal(Floor, b.FloorOf(2));   // a floor band of it: 116 ms at the cap
        Assert.All(gpu.Dispatches, d => Assert.True(d.Ms <= 1.5 * ShallowBandBudget.CalibrationStepMs, $"{d.Ms:F1} ms"));
    }

    [Fact]
    public void A_Heavy_Shader_On_A_Slow_Gpu_Gets_A_Floor_Under_MaxFloorBandMs()
    {
        // The GT 710's orbit colour kernel (Vulkan): 6.6e8 steps/s, so a #1481 floor band of
        // it all at the cap took 1.5 s, near the watchdog.
        var b = new ShallowBandBudget();
        const double rate = 6.6e8;
        long budget = Calibrate(b, 3, new Gpu(rate, perPixel: 48, launchMs: 0.05), 1920, 1080);
        long floor = b.FloorOf(3);
        Assert.Equal(floor, budget);
        Assert.InRange(floor, 0.85 * rate * FloorBand, rate * FloorBand);
        // Frames' observations never take it back up past the worst case.
        for (int i = 0; i < 10; i++) b.Observe(3, 6.3e8 * 0.010, 10.0);
        Assert.Equal(floor, b.For(3));
        Assert.Equal(floor, b.Observe(3, 1e3, 10.0));   // nor down past the floor
    }

    // ── the TDR bound, from the model alone ──────────────────────────────────

    [Fact]
    public void Random_Gpus_Keep_The_Tdr_Bound()
    {
        var rng = new Random(22962);
        for (int run = 0; run < 2000; run++)
        {
            double rate = Math.Pow(10, 8.8 + rng.NextDouble() * 4.6);    // 6e8 (a GT 710's heaviest) to 2.5e13
            double perPixel = rng.NextDouble() * 400;
            double launch = 0.005 + rng.NextDouble() * 0.5;
            double? scale = rng.NextDouble() < 0.1 ? null : 1.0;   // true stamps, or none (a bad one: below)
            int w = 64 + rng.Next(7680), h = 64 + rng.Next(4320);
            var gpu = new Gpu(rate, perPixel, launch, scale);
            var b = new ShallowBandBudget();
            long budget = Calibrate(b, 1, gpu, w, h);
            string at = $"run {run}: rate {rate:0.00e0}, perPixel {perPixel:F0}, {w}x{h}";
            Assert.True(b.CalibratedPixels(1) > 0, $"{at}: not calibrated");
            Assert.InRange(gpu.Dispatches.Count, 1, ShallowBandBudget.CalibrationMaxDispatches);
            // No calibration dispatch comes near the watchdog (the first is the longest it can
            // be: StartWork plus its pixels' fixed cost at the slowest rate).
            Assert.All(gpu.Dispatches, d => Assert.True(d.Ms <= 250, $"{at}: a {d.Ms:F0} ms dispatch"));
            // A band of the budget, every pixel at the cap, takes TargetBandMs at most
            // (MaxFloorBandMs at the shader's floor, which is at most the #1481 floor).
            double bandS = budget / rate;
            bool atFloor = budget <= b.FloorOf(1);
            Assert.True(bandS <= (atFloor ? FloorBand : Target) * 1.0001, $"{at}: a band of {budget:0.00e0} takes {bandS * 1000:F0} ms");
            Assert.InRange(b.FloorOf(1), ShallowBandBudget.MinFloor, Floor);
        }
    }

    [Fact]
    public void A_Bad_Timestamp_Cannot_Make_The_Gpu_Look_Faster_Than_Half_Its_Wall_Time()
    {
        var b = new ShallowBandBudget();
        var gpu = new Gpu(1e11, gpuScale: 0.1);   // stamps 10x too short
        long budget = Calibrate(b, 1, gpu, 1920, 1080);
        Assert.True(b.CalibratedPixels(1) > 0);
        Assert.True(budget <= 2 * 1e11 * Target * 1.0001, $"{budget:0.00e0}");
        Assert.All(gpu.Dispatches, d => Assert.True(d.Ms <= 4 * ShallowBandBudget.CalibrationStepMs, $"{d.Ms:F1} ms"));
    }

    // ── failures ─────────────────────────────────────────────────────────────

    [Fact]
    public void Wrong_Counts_Or_A_Throw_Fail_The_Calibration_And_Keep_The_Budget()
    {
        var b = new ShallowBandBudget();
        int calls = 0;
        // Pixels escaped (a quarter of the steps), then too many steps, then a throw.
        Assert.Equal(Floor, b.Calibrate(1, 1920, 1080, (rows, cap) => { calls++; return new(1920.0 * rows * cap / 4, 10, 10); }));
        Assert.Equal(Floor, b.Calibrate(2, 1920, 1080, (rows, cap) => { calls++; return new(1920.0 * rows * cap * 2, 10, 10); }));
        Assert.Equal(Floor, b.Calibrate(3, 1920, 1080, (rows, cap) => { calls++; throw new InvalidOperationException("no variant"); }));
        Assert.Equal(3, calls);   // each stops at its first bad dispatch
        foreach (long key in new long[] { 1, 2, 3 })
        {
            Assert.Equal(0, b.CalibratedPixels(key));
            Assert.Equal(0, b.BestRate(key));
        }
        // A shader that keeps failing stops calibrating.
        Assert.True(b.WantsCalibration(3, 1920, 1080, 4000));
        b.Calibrate(3, 1920, 1080, (_, _) => throw new InvalidOperationException("again"));
        Assert.False(b.WantsCalibration(3, 1920, 1080, 4000));
    }

    [Fact]
    public void A_Ramp_That_Never_Gets_Long_Enough_Fails()
    {
        var b = new ShallowBandBudget();
        // Every dispatch reads 0.01 ms: the cap runs out before any is long enough to time.
        Assert.Equal(Floor, b.Calibrate(1, 64, 64, (rows, cap) => new(64.0 * rows * cap, 0.01, 0.01)));
        Assert.Equal(0, b.CalibratedPixels(1));
    }

    [Fact]
    public void Disabled_Runs_Nothing()
    {
        var b = new ShallowBandBudget();
        ShallowBandBudget.Enabled = false;
        try
        {
            Assert.False(b.WantsCalibration(1, 3840, 2160, 100_000));
            Assert.Equal(Floor, b.Calibrate(1, 3840, 2160, (_, _) => throw new InvalidOperationException("ran")));
        }
        finally { ShallowBandBudget.Enabled = true; }
    }

    // ── when a frame calibrates ──────────────────────────────────────────────

    [Fact]
    public void Frames_Over_CalibrateAboveWork_Calibrate_Once_And_Again_On_A_Frame_Twice_An_Unsaturated_One()
    {
        var b = new ShallowBandBudget();
        long limit = ShallowBandBudget.CalibrateAboveWork;
        Assert.False(b.WantsCalibration(1, 512, 384, (int)(limit / (512 * 384))));        // under it (the tuning frames)
        Assert.False(b.WantsCalibration(1, 512, 384, 1000));                                // the group-shape / placement frame
        Assert.True(b.WantsCalibration(1, 512, 384, (int)(limit / (512 * 384)) + 1));      // over it, one band or not
        Assert.False(b.WantsCalibration(1, 1920, 1080, 4000, bandRowsOverride: 64));        // FF_SHALLOW_BANDROWS

        // Calibrated on a small frame (a preview: the GPU not full), at a rate whose budget
        // a 4K frame at 20 000 iterations still needs bands for.
        b.Calibrated(1, 512 * 384, 2e11);
        Assert.False(b.WantsCalibration(1, 512, 384, 20_000));     // the same size
        Assert.False(b.WantsCalibration(1, 700, 384, 20_000));     // under twice the size
        Assert.True(b.WantsCalibration(1, 3840, 2160, 20_000));    // twice and banded: again
        Assert.False(b.WantsCalibration(1, 3840, 2160, 10));       // twice, but one band
        b.Calibrated(1, 3840L * ShallowBandBudget.CalibrationRows(3840, 2160), 2.5e11);
        Assert.False(b.WantsCalibration(1, 7680, 4320, 1_000_000));   // calibrated on a full GPU: never again
    }

    [Fact]
    public void A_Calibration_Raises_The_Budget_Past_MaxGrowth_And_Keeps_The_Best_Rate()
    {
        var b = new ShallowBandBudget();
        b.Observe(1, 1e10 * 0.010, 10.0);   // a latency-bound frame: 1e10 steps/s
        Assert.Equal(Floor, b.For(1));
        Assert.Equal((long)(2e12 * Target), b.Calibrated(1, 1 << 22, 2e12));
        Assert.Equal((long)(2e12 * Target), b.Calibrated(1, 1 << 22, 1e12));   // a slower calibration keeps the best
        Assert.Equal((long)(2e12 * Target), b.Observe(1, 1e10 * 0.010, 10.0));
    }

    [Fact]
    public void Multibrot_Exponents_Are_Separate_Shaders()
    {
        int v = MandelbrotKernelSource.VariantKey((int)FractalKind.Multibrot, GpuPeriodicity.On);
        var keys = new[] { 0, 3, 4, 8 }.Select(d => ShallowBandBudget.Key(v, null, false, false, d)).ToArray();
        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.Equal(ShallowBandBudget.Key(v, null, false, false), keys[0]);
    }

    // ── the calibration view ─────────────────────────────────────────────────

    public static TheoryData<int, float> Kinds() => new()
    {
        { 0, 0f }, { 1, 0f }, { 2, 0f }, { 3, 0f }, { 4, 3f }, { 4, 5f }, { 4, 8f }, { 5, -0.5f },
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void The_Calibration_View_Is_Interior_For_Every_Kind(int kind, float param0)
    {
        // As the kernels iterate it (HlslEntry, float), at the corners and centre of a
        // calibration frame of a 32K-wide (and tall) frame: far past any real one.
        var view = ShallowBandBudget.CalibrationView(kind, param0);
        Assert.Equal(kind == 4 ? param0 : 0f, view.Param0);
        Assert.Equal(0f, view.Param1);
        float cxHi = (float)view.CenterX, cxLo = (float)(view.CenterX - cxHi);
        float cyHi = (float)view.CenterY, cyLo = (float)(view.CenterY - cyHi);
        float sHi = (float)view.Scale, sLo = (float)(view.Scale - sHi);
        const float half = 1 << 14;
        foreach (float fx in new[] { -half, 0f, half })
            foreach (float fy in new[] { -half, 0f, half })
            {
                float cx = cxHi + fx * sHi + cxLo + fx * sLo;
                float cy = cyHi + fy * sHi + cyLo + fy * sLo;
                if (kind == 0) Assert.False(BulbSkipped(cx, cy), $"({fx}, {fy}) is bulb-skipped");
                float zr = kind == 1 ? cx : 0f, zi = kind == 1 ? cy : 0f;
                float cr = kind == 1 ? view.Param0 : cx, ci = kind == 1 ? view.Param1 : cy;
                float pzr = 0f, pzi = 0f;
                for (int it = 0; it < 20_000; it++)
                {
                    float fzr = kind == 2 ? MathF.Abs(zr) : zr, fzi = kind == 2 ? MathF.Abs(zi) : kind == 3 ? -zi : zi;
                    Assert.True(fzr * fzr + fzi * fzi < 4f, $"kind {kind} ({fx}, {fy}) escaped at {it}");
                    float nzr, nzi;
                    if (kind == 4) (nzr, nzi) = Pow(fzr, fzi, (int)view.Param0);
                    else (nzr, nzi) = (fzr * fzr - fzi * fzi, 2f * fzr * fzi);
                    nzr += cr; nzi += ci;
                    if (kind == 5) { nzr += view.Param0 * pzr - view.Param1 * pzi; nzi += view.Param0 * pzi + view.Param1 * pzr; }
                    (pzr, pzi, zr, zi) = (zr, zi, nzr, nzi);
                }
            }
    }

    private static (float, float) Pow(float zr, float zi, int d)
    {
        float r = 1f, i = 0f;
        for (int k = 0; k < d; k++) (r, i) = (r * zr - i * zi, r * zi + i * zr);
        return (r, i);
    }

    // The kernel's closed-form cardioid / period-2 bulb skip (InCardioid, InPeriod2Bulb).
    private static bool BulbSkipped(double cx, double cy)
    {
        double bx = cx + 1.0;
        if (bx * bx + cy * cy <= 0.0625) return true;
        double xm = cx - 0.25, q = xm * xm + cy * cy;
        return q * (q + xm) <= 0.25 * cy * cy;
    }

    // ── Vulkan ───────────────────────────────────────────────────────────────

    // Over CalibrateAboveWork (3.9e8 iteration-pixels): the first frame calibrates.
    private const int W = 512, H = 384, N = W * H, MaxIter = 2000;
    private const double Cx = -1.7548776662466927, Cy = 0.0, Span = 0.04;   // period-3 minibrot
    private const double OtherCx = -0.7453, OtherCy = 0.1127, OtherSpan = 0.01;

    public enum Variant { Base, Colour, Orbit }

    private sealed class Frame
    {
        public readonly int[] It = new int[N];
        public readonly float[] Sm = new float[N], Zr = new float[N], Zi = new float[N], Dr = new float[N], Di = new float[N], Trap = new float[N];
        public readonly uint[] Col = new uint[N];
        public bool Calibrated;
        public long Budget;
        public double DispatchMs;
    }

    private static VulkanComputeKernel Device()
    {
        var k = VulkanComputeKernel.TryCreateWithOwnContext();
        if (k is null) Assert.Skip("no Vulkan device on this host");
        return k;
    }

    private static IGpuHlslPalette? Palette(Variant v)
    {
        if (v == Variant.Base) return null;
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

    private static Frame Render(VulkanComputeKernel k, Variant variant, double cx = Cx, double cy = Cy, double scale = Span / W,
                                int maxIter = MaxIter, FractalKind kind = FractalKind.Mandelbrot, float p0 = 0f, float p1 = 0f)
    {
        var f = new Frame();
        k.SetPalette(Palette(variant));
        if (variant != Variant.Base) Assert.True(k.HasGpuPalette, $"{variant} palette did not compile");
        k.Run(W, H, cx, cy, scale, maxIter, 4.0, f.It, f.Sm, f.Zr, f.Zi, f.Dr, f.Di, null, kind, p0, p1,
              colorDst: variant == Variant.Base ? null : f.Col, trapDst: variant == Variant.Orbit ? f.Trap : null);
        f.Calibrated = k.LastShallowCalibrated;
        f.Budget = k.LastShallowBandBudget;
        f.DispatchMs = k.LastGpuStageTimes?.DispatchMs ?? double.NaN;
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

    [Theory]
    [InlineData(Variant.Base, GpuWavefront.Off)]
    [InlineData(Variant.Base, GpuWavefront.On)]
    [InlineData(Variant.Colour, GpuWavefront.Off)]
    [InlineData(Variant.Orbit, GpuWavefront.On)]
    public void A_Calibrating_Frame_Equals_One_That_Does_Not(Variant variant, int schedule)
    {
        using var k = Device();
        GpuWavefront.Mode = schedule;
        ShallowBandBudget.Enabled = false;   // the #1481 bands, no calibration
        Frame plain = Render(k, variant);
        Assert.False(plain.Calibrated);
        Assert.True(plain.It.Distinct().Count() > 50, "precondition: a flat frame");
        ShallowBandBudget.Enabled = true;
        Render(k, variant, OtherCx, OtherCy, OtherSpan / W);   // dirty every buffer (and calibrate this shader)
        k.ShallowBudget.Reset();
        Frame calibrating = Render(k, variant);
        Assert.True(calibrating.Calibrated);
        Assert.Null(FirstDifference(plain, calibrating));
        Frame after = Render(k, variant);
        Assert.False(after.Calibrated);
        Assert.Null(FirstDifference(plain, after));
    }

    public static TheoryData<FractalKind, float, float> GpuKinds() => new()
    {
        { FractalKind.Mandelbrot, 0f, 0f }, { FractalKind.Julia, -0.8f, 0.156f }, { FractalKind.BurningShip, 0f, 0f },
        { FractalKind.Tricorn, 0f, 0f }, { FractalKind.Multibrot, 3f, 0f }, { FractalKind.Multibrot, 7f, 0f },
        { FractalKind.Phoenix, -0.5f, 0f },
    };

    [Theory]
    [MemberData(nameof(GpuKinds))]
    public void Every_Kind_Calibrates(FractalKind kind, float p0, float p1)
    {
        // The GPU counted the steps the calibration expected (every pixel interior, none
        // skipped): a calibration that counted fewer fails and leaves no calibrated frame.
        using var k = Device();
        Frame f = Render(k, Variant.Base, 0.0, 0.0, 3.0 / W, kind: kind, p0: p0, p1: p1);
        Assert.True(f.Calibrated);
        int v = MandelbrotKernelSource.VariantKey((int)kind, GpuPeriodicity.Mode);
        long key = ShallowBandBudget.Key(v, null, false, GpuWavefront.Mode == GpuWavefront.On, kind == FractalKind.Multibrot ? (int)p0 : 0);
        Assert.Equal((long)W * H, k.ShallowBudget.CalibratedPixels(key));
        Assert.True(k.ShallowBudget.BestRate(key) > 0);
    }

    [Fact]
    public void The_Worst_Case_Takes_At_Most_The_Bound_Per_Budgets_Worth()
    {
        // Every pixel at the cap (the calibration view, the periodicity check off): a band of
        // the budget takes TargetBandMs (MaxFloorBandMs at the shader's floor) at most.
        using var k = Device();
        GpuPeriodicity.Mode = GpuPeriodicity.Off;
        var view = ShallowBandBudget.CalibrationView(0, 0f);
        Frame first = Render(k, Variant.Base, view.CenterX, view.CenterY, view.Scale);   // calibrates
        Assert.True(first.Calibrated);
        int cap = (int)Math.Clamp(2.0 * first.Budget / N, 16, int.MaxValue / 2);
        Frame worst = Render(k, Variant.Base, view.CenterX, view.CenterY, view.Scale, maxIter: cap);
        Assert.All(worst.It, i => Assert.Equal(cap, i));
        if (double.IsNaN(worst.DispatchMs)) Assert.Skip("no GPU timestamps on this device");
        long key = ShallowBandBudget.Key(MandelbrotKernelSource.VariantKey(0, GpuPeriodicity.Off), null, false, GpuWavefront.Mode == GpuWavefront.On);
        bool atFloor = worst.Budget <= k.ShallowBudget.FloorOf(key);
        double perBudgetMs = worst.DispatchMs * worst.Budget / ((double)N * cap);
        double limit = atFloor ? 1.25 * ShallowBandBudget.MaxFloorBandMs : 2 * k.ShallowBudget.TargetMs;   // #2302: the device's target
        Assert.True(perBudgetMs <= limit, $"a budget's worth ({worst.Budget:0.00e0}) took {perBudgetMs:F1} ms, limit {limit:F0}");
    }

    [Fact]
    public void A_Masked_Frame_Never_Calibrates()
    {
        using var k = Device();
        var mark = new byte[N];
        for (int i = 0; i < N; i += 3) mark[i] = 1;
        k.PixelMask = GpuPixelMask.FromBytes(mark, W, H);
        try { Assert.False(Render(k, Variant.Base).Calibrated); }
        finally { k.PixelMask = null; }
        Assert.True(Render(k, Variant.Base).Calibrated);
    }
}
