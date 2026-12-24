// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1809 — the periodicity early-out of the GPU LA stage kernels (LaKernelSource: CSPerturbLA
// in fp64 and CSPerturbLAFX in two floats), the CPU evaluator's (#1804): a bit-exact repeat
// of δ where the stages restart at the top (j = 0), while the cap can't cut a step of the
// next cycle, or of z' between blocks of the AT's steps, puts the pixel in set. On under
// GpuPeriodicity; Diagnostic writes smooth = −(the iteration a pixel was caught at).
// On the Vulkan device, driven directly with a CPU LA frame's orbit, table and AT:
//   • off, on and diagnostic give the same iterations, and bit-identical smooth, final z and
//     dz/dc on escaping pixels, on a nucleus from deep inside, the period-448 minibrot
//     whole and from inside (each with the AT and with the stages alone), and an
//     exterior view;
//   • the diagnostic catches most in-set pixels of the interior views;
//   • a caught pixel is still in set at four times the cap without the check;
//   • both schedules (rows, wavefront) agree.
// The D3D11 kernels are covered by --gpudeepperiodprobe.

using System;
using System.Linq;
using FracturingFog.FFMath;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Vulkan;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(MandelbrotGpuStaticsCollection.Name)]   // writes GpuPeriodicity / PerturbBudgetMs / UseGpuPerturbation
public sealed class S1809GpuLaPeriodicityTests : IDisposable
{
    private const int W = 64, H = 48, N = W * H;
    private readonly ITestOutputHelper _out;
    private readonly double _savedBudget = MandelbrotKernelSource.PerturbBudgetMs;
    private readonly bool _savedPerturb = MandelbrotCalculator.UseGpuPerturbation;

    public S1809GpuLaPeriodicityTests(ITestOutputHelper output)
    {
        _out = output;
        MandelbrotKernelSource.PerturbBudgetMs = 0;
    }

    public void Dispose()
    {
        GpuPeriodicity.Reset();
        GpuWavefront.Reset();
        MandelbrotKernelSource.PerturbBudgetMs = _savedBudget;
        MandelbrotCalculator.UseGpuPerturbation = _savedPerturb;
    }

    private static S1664Scenes.Scene View(string name)
    {
        var p448 = S1664Scenes.P448;
        return name switch
        {
            "nucleus3 1e40" => new(name, Nucleus3(), new double[8], 0, 20000, 1e40),
            "p448 whole" => p448 with { FfZoomFixed = 4e33, Iter = 1_000_000 },   // 2,232 periods: edge pixels settle slowly
            "p448 inside" => p448 with { FfZoomFixed = 4e34, Iter = 60000 },
            _ => S1664Scenes.E47 with { Iter = 6000 },
        };
    }

    // The period-3 nucleus on the real axis, by Newton in quad-double (its reference is periodic at 1e40).
    private static double[] Nucleus3()
    {
        var c = new QD(-1.7548776662466927, 0, 0, 0);
        for (int k = 0; k < 8; k++)
        {
            QD z = QD.Zero, dz = QD.Zero;
            for (int n = 0; n < 3; n++) { dz = 2.0 * (z * dz) + 1.0; z = z * z + c; }
            c = c - z / dz;
        }
        return [c.X0, c.X1, c.X2, c.X3, 0, 0, 0, 0];
    }

    private sealed class Frame
    {
        public readonly int[] It = new int[N];
        public readonly float[] Sm = new float[N], Zr = new float[N], Zi = new float[N], Dr = new float[N], Di = new float[N];
        public double Ms;
    }

    // The view's reference orbit, LA table and AT, from a CPU LA frame.
    private sealed record Setup(S1664Scenes.Scene S, double[] Zr, double[] Zi, int RefLen, LaStageTable T, GpuLaAt At, double Scale);

    private static Setup Prepare(string name, bool at)
    {
        var s = View(name);
        MandelbrotCalculator.UseGpuPerturbation = false;
        var c = S1664Scenes.Calc(s, null, W, H, DeepLaMode.On);
        MandelbrotCalculator.UseGpuPerturbation = true;
        Assert.True(c.LastFrameUsedLa, "precondition: the CPU LA rows");
        var t = c.LaTable!;
        int len = c.ReferenceOrbitLength;
        var zr = new double[len + 1]; var zi = new double[len + 1];
        for (int i = 0; i <= len; i++) { var (re, im) = c.ReferenceOrbitPoint(i); zr[i] = re.X0; zi[i] = im.X0; }
        var g = at && c.LastLaAt is { } a ? new GpuLaAt(a.Len, a.ThrC, a.Esc2, a.RefCRe, a.RefCIm, a.CRe, a.CIm, a.InvZRe, a.InvZIm) : default;
        return new(s, zr, zi, len, t, g, 3.5 / W / S1664Scenes.FfZoom(s, W, H));
    }

    // Driven directly: the calculator rewrites smooth, and with it the diagnostic's marks.
    private static Frame Render(VulkanComputeKernel k, Setup u, bool fp32, int mode, int capMul = 1, int wave = GpuWavefront.On)
    {
        var f = new Frame();
        GpuPeriodicity.Mode = mode;
        GpuWavefront.PerturbMode = wave;
        try
        {
            for (int rep = 0; rep < 2; rep++)   // the second for the time (the first builds the shader)
            {
                if (fp32)
                    k.RunPerturbLaFloatExp(W, H, u.Scale, u.S.Iter * capMul, 512 * 512, -W / 2, -H / 2, u.Zr, u.Zi, u.RefLen,
                        u.T.GpuStepsFloatExp, u.T.GpuInts, u.T.Stages, u.At, f.It, f.Sm, f.Zr, f.Zi, f.Dr, f.Di);
                else
                    k.RunPerturbLa(W, H, u.Scale, u.S.Iter * capMul, 512 * 512, -W / 2, -H / 2, u.Zr, u.Zi, u.RefLen,
                        u.T.GpuSteps, u.T.GpuInts, u.T.Stages, u.At, f.It, f.Sm, f.Zr, f.Zi, f.Dr, f.Di);
                f.Ms = k.LastDispatchMs;
            }
        }
        finally { GpuPeriodicity.Reset(); GpuWavefront.Reset(); }
        return f;
    }

    private static VulkanComputeKernel Device(bool fp32)
    {
        var k = VulkanComputeKernel.TryCreateWithOwnContext();
        if (k is null) Assert.Skip("no Vulkan device on this host");
        if (!fp32 && !k.SupportsPerturbationLa) { k.Dispose(); Assert.Skip("no shaderFloat64"); }
        return k;
    }

    private static void AssertSame(string label, Frame off, Frame on, int cap)
    {
        Assert.Equal(off.It, on.It);
        static bool Eq(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
        for (int i = 0; i < N; i++)
        {
            if (off.It[i] >= cap) continue;
            Assert.True(Eq(off.Sm[i], on.Sm[i]) && Eq(off.Zr[i], on.Zr[i]) && Eq(off.Zi[i], on.Zi[i]) && Eq(off.Dr[i], on.Dr[i]) && Eq(off.Di[i], on.Di[i]),
                $"{label}: pixel {i} differs");
        }
    }

    public static TheoryData<string, bool, bool> Cases()
    {
        var d = new TheoryData<string, bool, bool>();
        foreach (bool fp32 in new[] { false, true })
        {
            foreach (bool at in new[] { true, false })
                foreach (string v in new[] { "nucleus3 1e40", "p448 whole", "p448 inside" }) d.Add(v, fp32, at);
            d.Add("3e47", fp32, true);
        }
        return d;
    }

    // With the AT, and with the stages alone.
    [Theory]
    [MemberData(nameof(Cases))]
    public void The_Check_Changes_No_Pixel_And_Catches_The_Interior(string name, bool fp32, bool at)
    {
        if (MandelbrotCalculator.LaModeOverride != null) Assert.Skip("FF_LA set");
        using var k = Device(fp32);
        var u = Prepare(name, at);
        int cap = u.S.Iter;
        string label = $"{name} {(fp32 ? "fp32x2" : "fp64")}{(u.At.Len > 0 ? $" AT {u.At.Len}" : "")}";
        var off = Render(k, u, fp32, GpuPeriodicity.Off);
        var on = Render(k, u, fp32, GpuPeriodicity.On);
        var diag = Render(k, u, fp32, GpuPeriodicity.Diagnostic);
        int inSet = off.It.Count(i => i >= cap), caught = diag.Sm.Count(v => v < 0);
        var when = diag.Sm.Where(v => v < 0).Select(v => -v).OrderBy(v => v).ToArray();
        _out.WriteLine($"{label}: {inSet}/{N} in set, caught {caught}{(caught > 0 ? $" (median at iteration {when[when.Length / 2]:F0} of {cap})" : "")}; off {off.Ms:F1} ms, on {on.Ms:F1} ms");
        AssertSame(label + " on", off, on, cap);
        AssertSame(label + " diagnostic", off, diag, cap);
        if (name == "3e47") return;
        Assert.True(inSet > N / 50, $"{label}: precondition, only {inSet} in-set pixels");
        Assert.True(caught > inSet * 0.85, $"{label}: caught only {caught} of {inSet} in-set pixels");
        // The cycle never ends: without the check, the caught pixels are in set at 4x the cap.
        var far = Render(k, u, fp32, GpuPeriodicity.Off, capMul: 4);
        for (int i = 0; i < N; i++) Assert.True(diag.Sm[i] >= 0 || far.It[i] >= 4 * cap, $"{label}: caught pixel {i} escapes at {far.It[i]}");
        var rows = Render(k, u, fp32, GpuPeriodicity.On, wave: GpuWavefront.Off);
        AssertSame(label + " row schedule", off, rows, cap);
    }

    [Fact]
    public void The_Longest_Step_Is_Read_Back_From_The_Packed_Integers()
    {
        var s = S1664Scenes.P448;
        MandelbrotCalculator.UseGpuPerturbation = false;
        var c = S1664Scenes.Calc(s, null, 64, 36);
        var t = c.LaTable;
        Assert.NotNull(t);
        Assert.Equal(t.MaxLen, GpuLaInts.MaxLen(t.GpuInts, t.Stages));
        Assert.True(t.MaxLen >= 448, $"precondition: a step of a period or more ({t.MaxLen})");
    }
}
