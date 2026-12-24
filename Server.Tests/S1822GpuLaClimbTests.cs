// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1822 — the GPU LA stage kernels (LaKernelSource: CSPerturbLA in fp64, CSPerturbLAFX in
// two floats) climb back at the step boundaries two stages share, as the CPU evaluator does
// (#1614, LaStageTable.Up).
//   • GpuInts carries Up as each step's third word, for both tables; GpuIntsNoClimb is the
//     same buffer with every Up = -1;
//   • the calculator uploads the one MandelbrotCalculator.LaAscend asks for, on all three routes;
//   • on the Vulkan device, with and without the climb: which steps a pixel takes decides the
//     last bits of its z, and in a chaotic view its count. So a kernel that walks the stages as
//     the CPU does gives the CPU's frame of the same setting on most pixels, and is far from the
//     CPU's frame of the other one. On the period-121,984 and -951,094 minibrots, both kernels.
// Against exact iteration: S1819Float2LaTests (with the climb, the default). D3D11: --gpulaprobe.

using System;
using System.Linq;
using FracturingFog.FFMath;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Vulkan;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(MandelbrotGpuStaticsCollection.Name)]   // writes UseGpuPerturbation / UseGpuLa / UseGpuLaFloatExp / GpuDeepPrecisionMode
public sealed class S1822GpuLaClimbTests : IDisposable
{
    private const int W = 64, H = 36, N = W * H;
    private readonly ITestOutputHelper _out;
    private readonly double _savedBudget = MandelbrotKernelSource.PerturbBudgetMs;
    private readonly bool _savedPerturb = MandelbrotCalculator.UseGpuPerturbation, _savedLa = MandelbrotCalculator.UseGpuLa,
        _savedLaFx = MandelbrotCalculator.UseGpuLaFloatExp;
    private readonly GpuDeepPrecision _savedPrecision = MandelbrotCalculator.GpuDeepPrecisionMode;

    public S1822GpuLaClimbTests(ITestOutputHelper output)
    {
        _out = output;
        MandelbrotKernelSource.PerturbBudgetMs = 0;   // correctness, not speed
    }

    public void Dispose()
    {
        MandelbrotKernelSource.PerturbBudgetMs = _savedBudget;
        MandelbrotCalculator.UseGpuPerturbation = _savedPerturb;
        MandelbrotCalculator.UseGpuLa = _savedLa;
        MandelbrotCalculator.UseGpuLaFloatExp = _savedLaFx;
        MandelbrotCalculator.GpuDeepPrecisionMode = _savedPrecision;
        GpuPeriodicity.Reset();
    }

    // The period-121,984 minibrot of the bench kit (Probes/DeepCostProbe.cs).
    private static readonly S1664Scenes.Scene P121984 = new("p121984",
        [-0.028041054305504548, 1.3292199503012176e-18, -5.275751227722853e-35, -4.2016807295614754e-51, 1.7176952655143277e-67, 1.0180672183123456e-83, -1.5782574900160777e-100, 8.451632690787226e-117],
        [-0.6948927538996524, 5.189489838305484e-17, 5.567887477024055e-34, 1.3766027088999295e-50, 9.932823572218873e-67, 2.5207480153941874e-83, -8.913322115858611e-100, 2.182658649920256e-116],
        1.682674e66, 3659520);

    private static S1664Scenes.Scene ByName(string n) => n switch
    {
        "p448" => S1664Scenes.P448, "p121984" => P121984, "p951094" => S1664Scenes.P951094, _ => S1664Scenes.E47,
    };

    private static MandelbrotCalculator Cpu(S1664Scenes.Scene s, bool climb)
    {
        MandelbrotCalculator.UseGpuPerturbation = false;
        var c = S1664Scenes.Calc(s, null, W, H, DeepLaMode.On, c => c.LaAscend = climb);
        Assert.True(c.LastFrameUsedLa && !c.LastFrameUsedGpuPerturbation, "precondition: CPU LA");
        return c;
    }

    // ── The buffer ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("p448")]
    [InlineData("3e47")]
    [InlineData("p121984")]
    public void The_Step_Integers_Carry_The_Climb_Index(string name)
    {
        var c = Cpu(ByName(name), climb: true);
        var t = c.LaTable!;
        int len = c.ReferenceOrbitLength;
        var zr = new double[len + 1]; var zi = new double[len + 1];
        for (int i = 0; i <= len; i++) { var (re, im) = c.ReferenceOrbitPoint(i); zr[i] = re.X0; zi[i] = im.X0; }
        var fx = LaStageTableFx.Build(zr, zi, len)!;
        Check(t.GpuInts, t.GpuIntsNoClimb, t.Stages, t.Up, [.. t.Data.Select(d => (d.Len, d.Next))], t.StageStart, t.StageCount);
        Check(fx.GpuInts, fx.GpuIntsNoClimb, fx.Stages, fx.Up, [.. fx.Data.Select(d => (d.Len, d.Next))], fx.StageStart, fx.StageCount);
        Assert.Same(t.GpuInts, t.GpuInts);   // built once: the backends keep a buffer per array
        Assert.Same(t.GpuIntsNoClimb, t.GpuIntsNoClimb);

        static void Check(uint[] a, uint[] flat, int stages, int[] up, (int Len, int Next)[] steps, int[] start, int[] count)
        {
            Assert.True(up.Count(u => u >= 0) == Enumerable.Range(1, stages - 1).Sum(k => count[k]), "precondition: every step above stage 0 is mapped");
            Assert.Equal(2 * stages + 3 * steps.Length, a.Length);
            Assert.Equal(a.Length, flat.Length);
            for (int k = 0; k < stages; k++)
            {
                Assert.Equal((uint)start[k], a[2 * k]); Assert.Equal((uint)count[k], a[2 * k + 1]);
                Assert.Equal(a[2 * k], flat[2 * k]); Assert.Equal(a[2 * k + 1], flat[2 * k + 1]);
            }
            for (int i = 0; i < steps.Length; i++)
            {
                int o = 2 * stages + 3 * i;
                Assert.Equal(steps[i], ((int)a[o], (int)a[o + 1]));
                Assert.Equal(steps[i], ((int)flat[o], (int)flat[o + 1]));
                Assert.Equal(up[i], (int)a[o + 2]);
                Assert.Equal(-1, (int)flat[o + 2]);
            }
        }
    }

    // ── Which buffer the calculator uploads ──────────────────────────────────────

    // Takes the deep frames and keeps the step integers it was given.
    private sealed class Recorder(bool fp64) : IGpuKernel
    {
        public uint[]? Ints; public int Stages;
        public bool SupportsPerturbation => true;
        public bool SupportsPerturbationLa => fp64;
        public bool SupportsPerturbationLaFloatExp => !fp64;
        public bool SupportsPerturbationFloatExp => !fp64;
        public bool SupportsPerturbationFloat2 => !fp64;
        public bool HasGpuPalette => false;
        public void SetPalette(FracturingFog.Interefaces.IGpuHlslPalette? palette) { }
        public double LastDispatchMs => 0;
        public double LastReadbackMs => 0;
        public void Dispose() { }
        public void Run(int width, int height, double centerX, double centerY, double scale, int maxIter, double bailout2,
            int[] iterDst, float[] smoothDst, float[] finalZrDst, float[] finalZiDst, float[] finalDrDst, float[] finalDiDst,
            int[]? perRowMaxIter = null, FractalKind kind = FractalKind.Mandelbrot, float param0 = 0f, float param1 = 0f,
            uint[]? colorDst = null, float[]? trapDst = null, GpuDomainWarp warp = default) => throw new InvalidOperationException("a deep view");
        public void RunPerturbLa(int width, int height, double scale, int maxIter, double escapeRadius2, double offsetX0, double offsetY0,
            double[] refZr, double[] refZi, int refLen, double[] laSteps, uint[] laInts, int stages, GpuLaAt at,
            int[] iterDst, float[] smoothDst, float[] finalZrDst, float[] finalZiDst, float[] finalDrDst, float[] finalDiDst)
        { Ints = laInts; Stages = stages; Array.Fill(iterDst, maxIter); }
        public void RunPerturbLaFloatExp(int width, int height, double scale, int maxIter, double escapeRadius2, double offsetX0, double offsetY0,
            double[] refZr, double[] refZi, int refLen, uint[] laStepsFx, uint[] laInts, int stages, GpuLaAt at,
            int[] iterDst, float[] smoothDst, float[] finalZrDst, float[] finalZiDst, float[] finalDrDst, float[] finalDiDst, int scaleExp2 = 0)
        { Ints = laInts; Stages = stages; Array.Fill(iterDst, maxIter); }
    }

    [Theory]
    [InlineData("fp64")]
    [InlineData("two floats")]
    [InlineData("past double's range")]   // MandelbrotCalculator.GpuFx.cs, over the float-exp table
    public void The_Calculator_Uploads_The_Climb_As_LaAscend_Says(string route)
    {
        if (MandelbrotCalculator.LaModeOverride != null) Assert.Skip("FF_LA set");
        bool fp64 = route == "fp64";
        MandelbrotCalculator.UseGpuPerturbation = true;
        MandelbrotCalculator.UseGpuLa = fp64;
        MandelbrotCalculator.UseGpuLaFloatExp = !fp64;
        MandelbrotCalculator.GpuDeepPrecisionMode = fp64 ? GpuDeepPrecision.Double : GpuDeepPrecision.Fp32x2;
        var up = new int[2][];
        var rest = new uint[2][];
        for (int climb = 0; climb < 2; climb++)
        {
            var k = new Recorder(fp64);
            if (route[0] != 'p') S1664Scenes.Calc(S1664Scenes.E47, k, W, H, DeepLaMode.On, c => c.LaAscend = climb == 1);
            else
            {
                // S1882's view: c = i (z settles into a cycle of two), past double's zoom range.
                const int zl = 320;
                int prec = BigFloat.PrecisionForZoom(zl);
                var centre = new ExactCentre(BigFloat.Zero(prec), BigFloat.FromDouble(1, prec));
                var c = new MandelbrotCalculator(W, H)
                {
                    Quality = QualityPreset.Extreme, MaxIterations = 600 + 4 * zl, ColorMap = new HsvPalette(),
                    CenterX = 0, CenterY = 1, GpuKernel = k, LaMode = DeepLaMode.On, LaAscend = climb == 1,
                };
                c.SetZoomLog10(zl);
                c.SetDepth(centre);
                c.Calculate();
            }
            Assert.True(k.Ints != null && k.Stages >= 2, "precondition: the LA kernel was asked for a frame with two stages or more");
            int o = 2 * k.Stages;
            up[climb] = [.. k.Ints.Skip(o).Where((_, i) => i % 3 == 2).Select(v => (int)v)];
            rest[climb] = [.. k.Ints.Where((_, i) => i < o || (i - o) % 3 != 2)];
        }
        Assert.All(up[0], u => Assert.Equal(-1, u));
        Assert.Contains(up[1], u => u > 0);
        Assert.Equal(rest[0], rest[1]);
    }

    // ── The walk ─────────────────────────────────────────────────────────────────

    // The kernels are driven directly: the calculator runs the fp64 one to 1e50 only, and no
    // view there shows the climb (3e47 takes half the steps and gives the same frame).
    [Theory]
    [InlineData("p121984")]
    [InlineData("p951094")]
    public void The_Kernels_Walk_The_Stages_As_The_Cpu_Does(string name)
    {
        using var k = VulkanComputeKernel.TryCreateWithOwnContext();
        if (k is null) Assert.Skip("no Vulkan device on this host");
        var s = ByName(name);
        var c = Cpu(s, false);
        var climbing = Cpu(s, true);
        var t = c.LaTable!;
        int len = c.ReferenceOrbitLength;
        var zr = new double[len + 1]; var zi = new double[len + 1];
        for (int i = 0; i <= len; i++) { var (re, im) = c.ReferenceOrbitPoint(i); zr[i] = re.X0; zi[i] = im.X0; }
        var at = c.LastLaAt is { } a ? new GpuLaAt(a.Len, a.ThrC, a.Esc2, a.RefCRe, a.RefCIm, a.CRe, a.CIm, a.InvZRe, a.InvZIm) : default;
        double scale = 3.5 / Math.Max(W, H) / S1664Scenes.FfZoom(s, W, H);

        int[] Gpu(bool fp32, uint[] ints)
        {
            var it = new int[N]; var f = new float[5][];
            for (int q = 0; q < 5; q++) f[q] = new float[N];
            if (fp32) k.RunPerturbLaFloatExp(W, H, scale, s.Iter, 512 * 512, -W / 2, -H / 2, zr, zi, len, t.GpuStepsFloatExp, ints, t.Stages, at, it, f[0], f[1], f[2], f[3], f[4]);
            else k.RunPerturbLa(W, H, scale, s.Iter, 512 * 512, -W / 2, -H / 2, zr, zi, len, t.GpuSteps, ints, t.Stages, at, it, f[0], f[1], f[2], f[3], f[4]);
            return it;
        }
        static int Differ(int[] x, int[] y) => Enumerable.Range(0, N).Count(i => x[i] != y[i]);
        int[][] cpu = [c.IterationBuffer, climbing.IterationBuffer];
        int cpus = Differ(cpu[0], cpu[1]);
        Assert.True(cpus > N / 5, $"precondition: the climb changes the frame ({cpus} counts)");
        _out.WriteLine($"{name}: CPU LA steps {c.LastLaWork.LaSteps:N0} -> {climbing.LastLaWork.LaSteps:N0}; the CPU's two frames differ in {cpus} counts of {N}");
        Assert.True(k.SupportsPerturbationLaFloatExp);
        foreach (bool fp32 in k.SupportsPerturbationLa ? new[] { true, false } : [true])
        {
            int[][] gpu = [Gpu(fp32, t.GpuIntsNoClimb), Gpu(fp32, t.GpuInts)];
            int same0 = Differ(gpu[0], cpu[0]), same1 = Differ(gpu[1], cpu[1]), cross0 = Differ(gpu[0], cpu[1]), cross1 = Differ(gpu[1], cpu[0]);
            _out.WriteLine($"{(fp32 ? "two floats" : "fp64")} against the CPU's same setting: {same0} (no climb), {same1} (climb); against the other: {cross0}, {cross1}");
            // #1809 with the climb: the periodicity check changes no count.
            GpuPeriodicity.Mode = GpuPeriodicity.Off;
            int[] off = Gpu(fp32, t.GpuInts);
            GpuPeriodicity.Reset();
            Assert.True(off.AsSpan().SequenceEqual(gpu[1]), "the periodicity check changed a count");
            Assert.True(same0 < cross0 / 2, $"no climb: {same0} from the CPU's, {cross0} from its climbing frame");
            Assert.True(same1 < cross1 / 2, $"climb: {same1} from the CPU's, {cross1} from its frame without");
        }
    }
}
