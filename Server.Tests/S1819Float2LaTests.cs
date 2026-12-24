// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1819 — two floats per number in the float-exp LA kernel (LaKernelSource.BuildFloatExp on
// Float2KernelSource's arithmetic, #2030; sources in Docs/Resources-Bibliography.md). The
// high-period minibrots of the bench-kit (fractadyne bench-kit, WindySnowOwl, from rith's FF
// 0.7.1 report; see the bibliography) are what one float got wrong: at p15,248 half the
// pixels took another iteration count than on the CPU. The judge is exact iteration
// (fixed-point BigInteger, no perturbation) on sampled pixels. Vulkan device (skipped
// without one); the D3D11 kernel is the same source, measured by --gpulaprobe:
//   • p15,248 (1e57, 457,440 iterations): the kernel is right on as many sampled pixels as
//     CPU LA is, less one; its frame differs from CPU LA's on ≤ 2 % of pixels;
//   • p121,984 (1e66, 3.66 million iterations): its total error on the samples is no more
//     than twice CPU LA's (one float: 15 times);
//   • the band schedule and the wavefront one give the same frame, bit for bit.

using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Vulkan;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(MandelbrotGpuStaticsCollection.Name)]   // GPU statics
public sealed class S1819Float2LaTests(ITestOutputHelper output) : IDisposable
{
    private readonly double _budget = MandelbrotKernelSource.PerturbBudgetMs;
    private readonly bool _gp = MandelbrotCalculator.UseGpuPerturbation, _la = MandelbrotCalculator.UseGpuLa, _laFx = MandelbrotCalculator.UseGpuLaFloatExp;
    private readonly GpuDeepPrecision _prec = MandelbrotCalculator.GpuDeepPrecisionMode;

    public void Dispose()
    {
        MandelbrotKernelSource.PerturbBudgetMs = _budget;
        MandelbrotCalculator.UseGpuPerturbation = _gp;
        MandelbrotCalculator.UseGpuLa = _la;
        MandelbrotCalculator.UseGpuLaFloatExp = _laFx;
        MandelbrotCalculator.GpuDeepPrecisionMode = _prec;
        GpuWavefront.Reset();
    }

    private static double[] L(string s) => s.Split('|').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();

    // As S1614LaAscendTests (the kit's .kfr centres).
    private static readonly S1664Scenes.Scene P15248 = new("p15248",
        L("-0.028041054305504548|1.3292199503012176e-18|-5.275751227722853e-35|-4.198613498328184e-51|-2.6338819725348693e-68|-1.2531186861084395e-84|8.265175494285413e-101|-2.8428099960154152e-117"),
        L("-0.6948927538996524|5.189489838305484e-17|5.567887477024055e-34|1.3770883977626e-50|-1.6692666809801752e-67|-4.583534842942509e-84|4.2910480785722876e-100|-1.016687227891797e-116"),
        2.142891e57, 457440);
    private static readonly S1664Scenes.Scene P121984 = new("p121984",
        L("-0.028041054305504548|1.3292199503012176e-18|-5.275751227722853e-35|-4.2016807295614754e-51|1.7176952655143277e-67|1.0180672183123456e-83|-1.5782574900160777e-100|8.451632690787226e-117"),
        L("-0.6948927538996524|5.189489838305484e-17|5.567887477024055e-34|1.3766027088999295e-50|9.932823572218873e-67|2.5207480153941874e-83|-8.913322115858611e-100|2.182658649920256e-116"),
        1.682674e66, 3659520);

    private const int Bits = 400;

    private static BigInteger Fixed(double v)
    {
        if (v == 0) return BigInteger.Zero;
        long b = BitConverter.DoubleToInt64Bits(v);
        int shift = (int)((b >> 52) & 0x7FF) - 1075 + Bits;   // normal numbers only
        var m = new BigInteger((b & 0xFFFFFFFFFFFFFL) | (1L << 52));
        BigInteger r = shift >= 0 ? m << shift : m >> -shift;
        return v < 0 ? -r : r;
    }

    private static int Exact(BigInteger cr, BigInteger ci, int maxIter)
    {
        BigInteger er2 = new BigInteger(512 * 512) << Bits, zr = 0, zi = 0;
        for (int n = 0; n < maxIter; n++)
        {
            BigInteger zr2 = (zr * zr) >> Bits, zi2 = (zi * zi) >> Bits;
            if (zr2 + zi2 >= er2) return n;
            zi = ((zr * zi) >> (Bits - 1)) + ci;
            zr = zr2 - zi2 + cr;
        }
        return maxIter;
    }

    private static VulkanComputeKernel Device()
    {
        var k = VulkanComputeKernel.TryCreateWithOwnContext();
        if (k is null) Assert.Skip("no Vulkan device on this host");
        MandelbrotKernelSource.PerturbBudgetMs = 0;   // correctness, not speed
        return k;
    }

    private static MandelbrotCalculator Gpu(S1664Scenes.Scene s, VulkanComputeKernel k, int w, int h)
    {
        MandelbrotCalculator.UseGpuPerturbation = true;
        MandelbrotCalculator.UseGpuLa = false;
        MandelbrotCalculator.UseGpuLaFloatExp = true;
        MandelbrotCalculator.GpuDeepPrecisionMode = GpuDeepPrecision.Fp32x2;
        var g = S1664Scenes.Calc(s, k, w, h);
        Assert.True(g.LastFrameUsedGpuLaFloatExp && g.LastFrameUsedGpuFloat2, $"the float-exp LA kernel did not run: {g.LastGpuRoute.Detail}");
        Assert.Equal("fp32x2", g.LastGpuRoute.Mode);
        return g;
    }

    [Theory]
    [InlineData("p15248", 64, 36, 32)]
    [InlineData("p121984", 48, 27, 16)]
    public void The_Kernel_Is_As_Close_To_Exact_Iteration_As_Cpu_La(string name, int w, int h, int samples)
    {
        if (MandelbrotCalculator.LaModeOverride != null) Assert.Skip("FF_LA set");
        using var k = Device();
        var s = name == "p15248" ? P15248 : P121984;
        MandelbrotCalculator.UseGpuPerturbation = false;
        var cpu = S1664Scenes.Calc(s, null, w, h);
        Assert.True(cpu.LastFrameUsedLa && !cpu.LastFrameUsedGpuPerturbation, "precondition: CPU LA");
        var gpu = Gpu(s, k, w, h);

        BigInteger cr = s.X.Aggregate(BigInteger.Zero, (a, l) => a + Fixed(l)), ci = s.Y.Aggregate(BigInteger.Zero, (a, l) => a + Fixed(l));
        double scale = 3.5 / Math.Max(w, h) / S1664Scenes.FfZoom(s, w, h);
        var rng = new Random(1819);
        var idx = Enumerable.Range(0, w * h).OrderBy(_ => rng.Next()).Take(samples).ToArray();
        var ex = new int[samples];
        Parallel.For(0, samples, q => ex[q] = Exact(cr + Fixed((idx[q] % w - w * 0.5) * scale), ci + Fixed((idx[q] / w - h * 0.5) * scale), s.Iter));

        (int Ok, double Err) Score(MandelbrotCalculator c) => (Enumerable.Range(0, samples).Count(q => c.IterationBuffer[idx[q]] == ex[q]),
            Enumerable.Range(0, samples).Sum(q => Math.Abs((double)c.IterationBuffer[idx[q]] - ex[q])));
        var (okC, errC) = Score(cpu); var (okG, errG) = Score(gpu);
        double differ = Enumerable.Range(0, w * h).Count(i => gpu.IterationBuffer[i] != cpu.IterationBuffer[i]) / (double)(w * h);
        output.WriteLine($"{name}: exact on {samples} pixels: CPU LA {okC} (total error {errC}), GPU {okG} ({errG}); frames differ on {differ:P2}");
        Assert.True(ex.Distinct().Count() > samples / 2, "precondition: the samples differ");
        if (name == "p15248")
        {
            Assert.True(okC >= samples - 3, $"precondition: CPU LA is right on {okC}/{samples}");
            Assert.True(okG >= okC - 1, $"GPU {okG}, CPU LA {okC} of {samples}");
            Assert.True(differ <= 0.02, $"frames differ on {differ:P2}");
        }
        else Assert.True(errG <= 2 * errC + samples, $"GPU total error {errG}, CPU LA {errC}");
    }

    [Fact]
    public void Both_Schedules_Give_The_Same_Frame()
    {
        if (MandelbrotCalculator.LaModeOverride != null) Assert.Skip("FF_LA set");
        using var k = Device();
        GpuWavefront.PerturbMode = GpuWavefront.Off;
        var band = Gpu(P15248, k, 64, 36);
        Assert.False(band.LastFrameUsedGpuWavefront);
        GpuWavefront.PerturbMode = GpuWavefront.On;
        var wave = Gpu(P15248, k, 64, 36);
        Assert.True(wave.LastFrameUsedGpuWavefront);
        Assert.Equal(band.IterationBuffer, wave.IterationBuffer);
        Assert.Equal(band.SmoothBuffer, wave.SmoothBuffer);
        Assert.Equal(band.FinalZrBuffer, wave.FinalZrBuffer);
        Assert.Equal(band.FinalDrBuffer, wave.FinalDrBuffer);
    }
}
