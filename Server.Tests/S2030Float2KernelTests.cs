// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2030 (foundation F-N) — the two-float deep GPU kernels (Float2KernelSource: δ and the
// reference orbit as sums of two floats, no fp64) and the fp32x2 precision mode. Checked:
//   • the arithmetic itself, on the Vulkan device, with the shipped HLSL: TwoSum2 and
//     TwoProd2 exact, CMulAdd2 and CAdd2 within a few units of 2^-48 against exact integers
//     (GpuFloat2Check; D3D11 hardware and WARP run it in --fp32parityprobe arith);
//   • frames on views where the one-float kernels miss 7–13 % of the iteration counts (#2017),
//     each entry: the plain double kernel's counts on ≥ 99.5 % of pixels, and where one float
//     and two disagree the exact orbit sides with two (the oracle is independent of both
//     kernels and of the CPU route, whose BLA is itself off at the p128 view);
//   • the mode: parsing, the kernel each device gets, what Auto takes, the route's name;
//   • GpuFloat2.Split keeps 48 bits.
// Fixed-point oracle: S1331's, the #1319 method.

using System;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Vulkan;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(MandelbrotGpuStaticsCollection.Name)]   // GPU statics
public sealed class S2030Float2KernelTests(ITestOutputHelper output) : IDisposable
{
    private readonly double _budget = MandelbrotKernelSource.PerturbBudgetMs;
    private readonly bool _gp = MandelbrotCalculator.UseGpuPerturbation, _sa = MandelbrotCalculator.UseGpuSeriesApproximation,
        _bla = MandelbrotCalculator.UseGpuBla, _cal = MandelbrotCalculator.UseDeepRouteCalibration;
    private readonly GpuDeepPrecision _prec = MandelbrotCalculator.GpuDeepPrecisionMode;

    public void Dispose()
    {
        MandelbrotKernelSource.PerturbBudgetMs = _budget;
        MandelbrotCalculator.UseGpuPerturbation = _gp;
        MandelbrotCalculator.UseGpuSeriesApproximation = _sa;
        MandelbrotCalculator.UseGpuBla = _bla;
        MandelbrotCalculator.UseDeepRouteCalibration = _cal;
        MandelbrotCalculator.GpuDeepPrecisionMode = _prec;
        VulkanComputeKernel.ForceFloatExpEntry = false;
        VulkanComputeKernel.RunFloat2CheckEntry = false;
    }

    private static VulkanComputeKernel Device()
    {
        var k = VulkanComputeKernel.TryCreateWithOwnContext();
        if (k is null) Assert.Skip("no Vulkan device on this host");
        MandelbrotKernelSource.PerturbBudgetMs = 0;   // correctness, not speed: no first-band abort
        return k;
    }

    // ── the arithmetic ───────────────────────────────────────────────────────

    [Fact]
    public void The_Two_Float_Helpers_Are_Exact_On_The_Device()
    {
        using var k = Device();
        VulkanComputeKernel.RunFloat2CheckEntry = true;
        var (lines, failures) = GpuFloat2Check.Run(k);
        foreach (var l in lines) output.WriteLine(l);
        Assert.True(failures == 0, string.Join("\n", lines));
    }

    [Fact]
    public void A_Double_Splits_Into_Two_Floats_With_48_Bits()
    {
        var rng = new Random(1);
        for (int i = 0; i < 20000; i++)
        {
            double v = (rng.NextDouble() - 0.5) * Math.ScaleB(1, rng.Next(-60, 61));
            var (h, l) = GpuFloat2.Split(v);
            Assert.Equal((float)v, h);
            Assert.True(Math.Abs((double)h + l - v) <= Math.Abs(v) * Math.ScaleB(1, -48), $"{v:R}: {h:R} + {l:R}");
            // A value with at most 48 significant bits comes back exactly.
            double w = Math.ScaleB(Math.Round(Math.ScaleB(v, 47 - Math.ILogB(v))), Math.ILogB(v) - 47);
            (h, l) = GpuFloat2.Split(w);
            Assert.Equal(w, (double)h + l);
        }
        Assert.Equal((float.PositiveInfinity, 0f), GpuFloat2.Split(1e300));
        Assert.Equal((0f, 0f), GpuFloat2.Split(0));
    }

    // ── frames ───────────────────────────────────────────────────────────────

    private sealed record View(string Name, double[] X, double[] Y, double Zoom, int MaxIter, bool Scaled);

    private const int W = 160, H = 90;

    private static double[] L(string s) => s.Split('|').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();

    // The fractadyne bench-kit's minibrot p128 (40-mini-p128-1e13.kfr) and spiral path
    // (48-path-1e33.kfr), by WindySnowOwl: Docs/Resources-Bibliography.md #fractadyne-bench-kit.
    private static View[] Views()
    {
        Assert.True(KfrLocation.TryParse(
            "Re: -7.145519235131990488163335631423597550599502471617637408317e-1\nIm: 3.540207347648327221719984333721934753758406620526068439482e-1\n"
            + "Zoom: 1.256030E13\nIterations: 3840\n", out var p128, out var err), err);
        var (x, y) = p128!.Centre();
        double[] px = L("-0.028041054305504548|1.3292199503012176e-18|-5.27591145479967e-35|2.798737894555097e-51"),
                 py = L("-0.6948927538996524|5.189489838305484e-17|5.567870094609155e-34|1.7818449158374648e-50");
        return
        [
            new("minibrot p128", x, y, p128.FfZoom(W, H), 3840, true),
            new("path 1e13", px, py, 1e13, 2859, true),
            new("path 1e33", px, py, 1e33, 2859, false),
        ];
    }

    private static int[] Frame(View v, VulkanComputeKernel k, GpuDeepPrecision mode, bool forceFx, Action<MandelbrotCalculator>? check = null)
    {
        double At(double[] a, int i) => i < a.Length ? a[i] : 0;
        MandelbrotCalculator.UseGpuPerturbation = true;
        MandelbrotCalculator.UseGpuSeriesApproximation = MandelbrotCalculator.UseGpuBla = false;
        MandelbrotCalculator.GpuDeepPrecisionMode = mode;
        VulkanComputeKernel.ForceFloatExpEntry = forceFx;
        var c = new MandelbrotCalculator(W, H)
        {
            Quality = QualityPreset.Extreme,
            CenterX = At(v.X, 0), CenterXLo = At(v.X, 1), CenterX2 = At(v.X, 2), CenterX3 = At(v.X, 3),
            CenterY = At(v.Y, 0), CenterYLo = At(v.Y, 1), CenterY2 = At(v.Y, 2), CenterY3 = At(v.Y, 3),
            Zoom = v.Zoom, MaxIterations = v.MaxIter, ColorMap = new HsvPalette(), GpuKernel = k,
        };
        c.Calculate(CancellationToken.None);
        VulkanComputeKernel.ForceFloatExpEntry = false;
        Assert.True(c.LastFrameUsedGpuPerturbation, $"{v.Name}: the frame did not take the GPU");
        check?.Invoke(c);
        return (int[])c.IterationBuffer.Clone();
    }

    private const int Frac = 300;

    private static BigInteger Fix(double d)
    {
        if (d == 0) return BigInteger.Zero;
        int e = Math.ILogB(d) - 52;
        var m = new BigInteger(Math.ScaleB(d, -e));
        return e + Frac >= 0 ? m << (e + Frac) : m >> -(e + Frac);
    }

    private static int ExactIter(View v, int pixel)
    {
        double scale = 3.5 / Math.Max(W, H) / v.Zoom;
        BigInteger cx = v.X.Aggregate(BigInteger.Zero, (a, l) => a + Fix(l)) + Fix((pixel % W - W * 0.5) * scale);
        BigInteger cy = v.Y.Aggregate(BigInteger.Zero, (a, l) => a + Fix(l)) + Fix((pixel / W - H * 0.5) * scale);
        BigInteger x = 0, y = 0, r2 = (BigInteger)(512 * 512) << Frac;
        for (int n = 0; n < v.MaxIter; n++)
        {
            BigInteger xx = (x * x) >> Frac, yy = (y * y) >> Frac;
            if (xx + yy >= r2) return n;
            (x, y) = (xx - yy + cx, ((x * y) >> (Frac - 1)) + cy);
        }
        return v.MaxIter;
    }

    [Fact]
    public void Two_Float_Frames_Take_The_Double_Kernels_And_The_Exact_Orbits_Iterations()
    {
        using var k = Device();
        foreach (var v in Views())
            foreach (bool forceFx in v.Scaled ? new[] { false, true } : [false])
            {
                string name = $"{v.Name} {(v.Scaled && !forceFx ? "scaled" : "float-exp")}";
                var two = Frame(v, k, GpuDeepPrecision.Fp32x2, forceFx, c =>
                {
                    Assert.True(c.LastFrameUsedGpuFloatExp && c.LastFrameUsedGpuFloat2, $"{name}: the two-float kernel did not run");
                    Assert.Equal(v.Scaled && !forceFx, k.LastPerturbFloatExpWasScaledF32);
                    Assert.StartsWith("[GPU fp32x2: ", c.LastGpuRoute.StatusTag);
                });
                var one = Frame(v, k, GpuDeepPrecision.Fp32, forceFx, c => Assert.False(c.LastFrameUsedGpuFloat2));
                Assert.True(two.Distinct().Count() > 20, $"{name}: precondition, a busy frame");

                var differ = Enumerable.Range(0, W * H).Where(i => one[i] != two[i]).ToArray();
                Assert.True(differ.Length > W * H / 50, $"{name}: precondition, one float misses only {differ.Length} pixels here");
                var pick = differ.Where((_, i) => i % Math.Max(1, differ.Length / 40) == 0).Take(40).ToArray();
                int twoRight = 0, oneRight = 0;
                Parallel.ForEach(pick, i =>
                {
                    int truth = ExactIter(v, i);
                    if (two[i] == truth) Interlocked.Increment(ref twoRight);
                    if (one[i] == truth) Interlocked.Increment(ref oneRight);
                });
                output.WriteLine($"{name}: one float and two differ on {differ.Length} pixels; exact orbit: two right on {twoRight}, one on {oneRight} of {pick.Length}");
                Assert.True(twoRight >= pick.Length * 9 / 10, $"{name}: two floats right on only {twoRight} of {pick.Length}");

                if (!k.SupportsPerturbation) continue;
                var dbl = Frame(v, k, GpuDeepPrecision.Double, false, c => Assert.False(c.LastFrameUsedGpuFloatExp));
                int same = Enumerable.Range(0, W * H).Count(i => dbl[i] == two[i]);
                output.WriteLine($"{name}: the double kernel's count on {100.0 * same / (W * H):F2} % of pixels");
                Assert.True(same >= W * H * 0.995, $"{name}: only {same} of {W * H} pixels take the double kernel's count");
            }
    }

    // ── the mode ─────────────────────────────────────────────────────────────

    private sealed class FakeKernel(bool fp64, bool one, bool two) : IGpuKernel
    {
        public bool HasGpuPalette => false;
        public double LastDispatchMs => 0;
        public double LastReadbackMs => 0;
        public bool SupportsPerturbation => fp64;
        public bool SupportsPerturbationFloatExp => one;
        public bool SupportsPerturbationFloat2 => two;
        public void SetPalette(FracturingFog.Interefaces.IGpuHlslPalette? palette) { }
        public void Run(int width, int height, double centerX, double centerY, double scale, int maxIter, double bailout2,
            int[] iterDst, float[] smoothDst, float[] finalZrDst, float[] finalZiDst, float[] finalDrDst, float[] finalDiDst,
            int[]? perRowMaxIter = null, FractalKind kind = FractalKind.Mandelbrot, float param0 = 0f, float param1 = 0f,
            uint[]? colorDst = null, float[]? trapDst = null, GpuDomainWarp warp = default) { }
        public void Dispose() { }
    }

    [Theory]
    [InlineData("fp32x2", GpuDeepPrecision.Fp32x2)]
    [InlineData(" FP32X2 ", GpuDeepPrecision.Fp32x2)]
    [InlineData("float2", GpuDeepPrecision.Fp32x2)]
    [InlineData("fp32", GpuDeepPrecision.Fp32)]
    public void The_Mode_Parses(string value, GpuDeepPrecision expected)
        => Assert.Equal(expected, MandelbrotCalculator.ParseGpuDeepPrecision(value));

    [Fact]
    public void Each_Mode_Gets_The_Nearest_Kernel_The_Device_Has()
    {
        MandelbrotCalculator.UseDeepRouteCalibration = false;   // no measured choice
        const GpuDeepPrecision auto = GpuDeepPrecision.Auto, dbl = GpuDeepPrecision.Double, one = GpuDeepPrecision.Fp32, two = GpuDeepPrecision.Fp32x2;
        // (mode, fp64, one-float kernel, two-float kernel) → what runs
        foreach (var (mode, fp64, k1, k2, expect) in new[]
        {
            (auto, true, true, true, dbl),      // fp64 present and nothing measured: as before
            (auto, false, true, true, two),     // no fp64: two floats, not one
            (auto, false, true, false, one),
            (auto, false, false, false, dbl),   // nothing to run: the caller sees no fp64
            (one, true, true, true, one),       // asked for by name
            (two, true, true, true, two),
            (two, true, true, false, one),
            (dbl, false, true, true, dbl),
        })
        {
            MandelbrotCalculator.GpuDeepPrecisionMode = mode;
            var k = new FakeKernel(fp64, k1, k2);
            Assert.True(MandelbrotCalculator.ResolveDeepPrecision(k) == expect, $"{mode}, fp64 {fp64}, one {k1}, two {k2}: {MandelbrotCalculator.ResolveDeepPrecision(k)}");
            Assert.Equal(expect != dbl, MandelbrotCalculator.UseFloatExpKernel(k));
        }
    }
}
