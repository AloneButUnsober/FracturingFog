// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1805: --gpudeepperiodprobe. The periodicity early-out of the GPU deep kernels (plain,
// SA + BLA, float-exp, scaled fp32) on the default D3D11 hardware adapter and the Vulkan
// device (each skipped when absent; the fp64 kernels also need fp64). Per kernel:
//   • the period-3 minibrot, its nucleus as a periodic reference (stops at Z_{p+1}), on a
//     480x320 frame 0.03 wide (interior, edge, exterior): off, on and diagnostic give the
//     same iterations, and the same smooth and final z / dz on escaping pixels; the
//     diagnostic's catches; the time off vs on (best of 3);
//   • the time off vs on on the seahorse at zoom 1e5 with its full-length reference (no
//     periodic wrap: the per-block check's cost on an exterior frame).
// #1809: the same for the LA stage kernels (fp64 and two-float), with a CPU LA frame's
// orbit, table and AT: the period-3 nucleus at 1e40 (all interior), the period-448 minibrot
// at 4e33 (cap 1M; with and without the AT) and the exterior view at 3e47.
// Exit 0 = pass or SKIP; 1 = a frame differs.

using System;
using System.Diagnostics;
using System.Linq;
using FracturingFog.FFMath;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Vulkan;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace FracturingFog
{
    internal static class GpuDeepPeriodProbe
    {
        private const int W = 480, H = 320, N = W * H, MaxIter = 5000;
        private const double EscapeR2 = 512.0 * 512.0;

        private enum Kernel { Plain, SaBla, FloatExp, ScaledF32 }

        public static int Run()
        {
            bool laOnly = Environment.GetEnvironmentVariable("FF_GPUDEEPPERIOD_LA") == "1";   // the #1809 part alone
            if (Environment.GetEnvironmentVariable("FF_GPU_PERTURB_BUDGET_MS") == null)
                Environment.SetEnvironmentVariable("FF_GPU_PERTURB_BUDGET_MS", "600000");
            int failures = 0;
            var hr = D3DAdapters.CreateDevice(DriverType.Hardware, DeviceCreationFlags.None,
                new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 },
                out ID3D11Device? device, out _, out ID3D11DeviceContext? context);
            if (hr.Failure || device == null || context == null)
                Console.WriteLine($"gpudeepperiodprobe D3D11 SKIP: no hardware device (0x{hr.Code:X8}).");
            else
            {
                try
                {
                    using var k = new MandelbrotGpuKernel(device, context, new object());
                    if (!laOnly) failures += Backend("D3D11", k, f => MandelbrotGpuKernel.ForceFloatExpEntry = f);
                    failures += LaBackend("D3D11", k);
                }
                finally { context.Dispose(); device.Dispose(); }
            }
            VulkanComputeKernel? vk = null;
            try { vk = VulkanComputeKernel.TryCreateWithOwnContext(); } catch { }
            if (vk == null) Console.WriteLine("gpudeepperiodprobe Vulkan SKIP: no device.");
            else using (vk) failures += (laOnly ? 0 : Backend("Vulkan", vk, f => VulkanComputeKernel.ForceFloatExpEntry = f)) + LaBackend("Vulkan", vk);
            Console.WriteLine(failures == 0 ? "gpudeepperiodprobe OK" : $"gpudeepperiodprobe FAIL: {failures} frame(s) differ");
            return failures == 0 ? 0 : 1;
        }

        private sealed class Frame
        {
            public readonly int[] It = new int[N];
            public readonly float[] Sm = new float[N], Zr = new float[N], Zi = new float[N], Dr = new float[N], Di = new float[N];
            public double Ms;
        }

        private static (double[] Zr, double[] Zi, int Len) Orbit(double cx, double cy, int maxIter, int stopAt)
        {
            var zr = new double[maxIter + 1]; var zi = new double[maxIter + 1];
            double x = 0, y = 0; int len = Math.Min(maxIter, stopAt);
            for (int n = 0; n < maxIter; n++)
            {
                zr[n] = x; zi[n] = y;
                if (n >= stopAt) break;
                if (x * x + y * y >= EscapeR2) { len = n; break; }
                double nx = x * x - y * y + cx; y = 2 * x * y + cy; x = nx;
            }
            return (zr, zi, len);
        }

        private static Frame Render(IGpuKernel k, Kernel kind, int mode, (double[] Zr, double[] Zi, int Len) r,
            double scale, double offX0, double offY0, Action<bool> forceFx)
        {
            var f = new Frame();
            GpuPeriodicity.Mode = mode;
            try
            {
                long t0 = Stopwatch.GetTimestamp();
                switch (kind)
                {
                    case Kernel.Plain:
                        k.RunPerturb(W, H, scale, MaxIter, EscapeR2, offX0, offY0, r.Zr, r.Zi, r.Len, f.It, f.Sm, f.Zr, f.Zi, f.Dr, f.Di);
                        break;
                    case Kernel.SaBla:
                        var sa = new SeriesApproximation(r.Zr, r.Zi, r.Len);
                        var bla = new BlaTable(r.Zr, r.Zi, r.Len, Math.Sqrt(2.0) * 0.5 * W * scale);
                        k.RunPerturbSA(W, H, scale, MaxIter, EscapeR2, offX0, offY0, r.Zr, r.Zi, r.Len, 1e-3, sa.SafeMax,
                            sa.AR, sa.AI, sa.BR, sa.BI, sa.CR, sa.CI, sa.DR, sa.DI,
                            f.It, f.Sm, f.Zr, f.Zi, f.Dr, f.Di, bla.GpuCoefficients, bla.Levels);
                        break;
                    default:
                        forceFx(kind == Kernel.FloatExp);
                        try { k.RunPerturbFloatExp(W, H, scale, MaxIter, EscapeR2, offX0, offY0, r.Zr, r.Zi, r.Len, f.It, f.Sm, f.Zr, f.Zi, f.Dr, f.Di); }
                        finally { forceFx(false); }
                        break;
                }
                f.Ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            }
            finally { GpuPeriodicity.Reset(); }
            return f;
        }

        // ── #1809: the LA stage kernels ──────────────────────────────────────────

        private sealed record LaView(string Name, double[] X, double[] Y, double Zoom, int Iter, bool NoAt = false);

        private static LaView[] LaViews()
        {
            var c = new QD(-1.7548776662466927, 0, 0, 0);   // the period-3 nucleus, by Newton
            for (int k = 0; k < 8; k++)
            {
                QD z = QD.Zero, dz = QD.Zero;
                for (int n = 0; n < 3; n++) { dz = 2.0 * (z * dz) + 1.0; z = z * z + c; }
                c = c - z / dz;
            }
            // Centres: Probes/DeepCostProbe.cs (the bench kit's period-448 minibrot, conjugated) and S1630 (3e47).
            double[] px = [-0.7145519151951202, -2.0790192891565988e-17, 1.1753166641509792e-33, -8.102457136962753e-50, -1.0894092006534645e-66];
            double[] py = [-0.35402073332318235, 2.5477179573089096e-17, -6.072997541261718e-34, -1.8911088656798612e-50, -4.820603700098655e-67];
            return
            [
                new("nucleus3 1e40", [c.X0, c.X1, c.X2, c.X3, 0], new double[5], 1e40, 20000),
                new("p448 4e33", px, py, 4e33, 1_000_000),
                new("p448, no AT", px, py, 4e33, 1_000_000, NoAt: true),
                new("3e47 exterior", [-1.9918151296901943, -7.8219844803880472E-17, 1.660139930392911E-34, 8.217274172159319E-51, 0],
                    [-5.5240415753972429E-06, -2.8659813126937928E-22, 6.6910924119662832E-39, 6.2394735914401016E-55, 0], 3e47, 20000),
            ];
        }

        private static int LaBackend(string name, IGpuKernel k)
        {
            int failures = 0;
            foreach (var v in LaViews())
            {
                var c = new MandelbrotCalculator(W, H)
                {
                    Quality = FracturingFog.Models.QualityPreset.Extreme, ColorMap = new FracturingFog.Models.HsvPalette(),
                    CenterX = v.X[0], CenterXLo = v.X[1], CenterX2 = v.X[2], CenterX3 = v.X[3], CenterX4 = v.X[4],
                    CenterY = v.Y[0], CenterYLo = v.Y[1], CenterY2 = v.Y[2], CenterY3 = v.Y[3], CenterY4 = v.Y[4],
                    Zoom = v.Zoom, MaxIterations = v.Iter, LaMode = DeepLaMode.On,
                };
                c.Calculate();
                var t = c.LaTable!;
                int len = c.ReferenceOrbitLength;
                var zr = new double[len + 1]; var zi = new double[len + 1];
                for (int i = 0; i <= len; i++) { var (re, im) = c.ReferenceOrbitPoint(i); zr[i] = re.X0; zi[i] = im.X0; }
                var at = !v.NoAt && c.LastLaAt is { } a ? new GpuLaAt(a.Len, a.ThrC, a.Esc2, a.RefCRe, a.RefCIm, a.CRe, a.CIm, a.InvZRe, a.InvZIm) : default;
                double scale = 3.5 / W / v.Zoom;
                foreach (bool fp32 in new[] { false, true })
                {
                    if (!fp32 && !k.SupportsPerturbationLa) { Console.WriteLine($"  {name} LA fp64: SKIP (no fp64)"); continue; }
                    Frame Run(int mode, int reps)
                    {
                        var f = new Frame { Ms = double.MaxValue };
                        GpuPeriodicity.Mode = mode;
                        try
                        {
                            for (int r = 0; r <= reps; r++)   // the first builds the shader
                            {
                                long t0 = Stopwatch.GetTimestamp();
                                if (fp32)
                                    k.RunPerturbLaFloatExp(W, H, scale, v.Iter, EscapeR2, -W / 2, -H / 2, zr, zi, len, t.GpuStepsFloatExp, t.GpuInts, t.Stages, at, f.It, f.Sm, f.Zr, f.Zi, f.Dr, f.Di);
                                else
                                    k.RunPerturbLa(W, H, scale, v.Iter, EscapeR2, -W / 2, -H / 2, zr, zi, len, t.GpuSteps, t.GpuInts, t.Stages, at, f.It, f.Sm, f.Zr, f.Zi, f.Dr, f.Di);
                                if (r > 0) f.Ms = Math.Min(f.Ms, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                            }
                        }
                        finally { GpuPeriodicity.Reset(); }
                        return f;
                    }
                    try
                    {
                        // One timed frame is enough on the nucleus: it takes seconds without the check.
                        Frame off = Run(GpuPeriodicity.Off, v.Name == "nucleus3 1e40" ? 1 : 4), on = Run(GpuPeriodicity.On, 4), diag = Run(GpuPeriodicity.Diagnostic, 1);
                        string? diff = Diff(off, on, diag, v.Iter);
                        if (diff != null) failures++;
                        int inSet = off.It.Count(i => i >= v.Iter), caught = diag.Sm.Count(s => s < 0);
                        Console.WriteLine($"  {name,-6} LA {(fp32 ? "fp32x2" : "fp64  ")} {v.Name,-14}: {inSet,6} in set, caught {caught,6}, off {off.Ms,7:F1} ms, on {on.Ms,7:F1} ms ({off.Ms / on.Ms,6:F2}x); " +
                                          $"{(diff == null ? "off == on == diagnostic" : "DIFFERS: " + diff)}");
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"  FAIL {name} LA {(fp32 ? "fp32x2" : "fp64")} {v.Name}: {ex.GetType().Name}: {ex.Message}");
                        failures++;
                    }
                }
            }
            return failures;
        }

        // Null: the three frames agree (iterations everywhere; smooth, z and dz on escaping pixels).
        private static string? Diff(Frame off, Frame on, Frame diag, int cap)
        {
            int its = 0, bits = 0; double worst = 0;
            for (int i = 0; i < N; i++)
            {
                if (off.It[i] != on.It[i] || off.It[i] != diag.It[i]) { its++; continue; }
                if (off.It[i] >= cap) continue;
                bool same = Bits(off.Sm[i]) == Bits(diag.Sm[i]);
                foreach (var (a, b) in new[] { (off.Sm, on.Sm), (off.Zr, on.Zr), (off.Zi, on.Zi), (off.Dr, on.Dr), (off.Di, on.Di) })
                {
                    if (Bits(a[i]) == Bits(b[i])) continue;
                    same = false;
                    worst = Math.Max(worst, Math.Abs((double)a[i] - b[i]) / Math.Max(Math.Abs((double)a[i]), 1e-30));
                }
                if (!same) bits++;
            }
            if (its + bits > 0) return $"{its} iteration counts, {bits} pixels' smooth / z / dz (worst relative {worst:E1})";
            return null;
        }

        private static int Bits(float x) => BitConverter.SingleToInt32Bits(x);

        private static int Backend(string name, IGpuKernel k, Action<bool> forceFx)
        {
            Console.WriteLine($"gpudeepperiodprobe {name}: {(k as VulkanComputeKernel)?.Description ?? name}");
            int failures = 0;
            var nucleus = Orbit(-1.7548776662466927, 0, MaxIter, stopAt: 3);   // Z_0..Z_3, refLen 4
            var seahorse = Orbit(-0.743643887037151, 0.13182590420533, MaxIter, stopAt: int.MaxValue);
            foreach (Kernel kind in Enum.GetValues<Kernel>())
            {
                if (kind is Kernel.Plain or Kernel.SaBla && !k.SupportsPerturbation) { Console.WriteLine($"  {kind}: SKIP (no fp64)"); continue; }
                try
                {
                    double sc = 0.03 / W;
                    var off = Render(k, kind, GpuPeriodicity.Off, nucleus, sc, -W / 2 + 60, -H / 2, forceFx);
                    var on = Render(k, kind, GpuPeriodicity.On, nucleus, sc, -W / 2 + 60, -H / 2, forceFx);
                    var diag = Render(k, kind, GpuPeriodicity.Diagnostic, nucleus, sc, -W / 2 + 60, -H / 2, forceFx);
                    string? diff = Diff(off, on, diag, MaxIter);
                    if (diff != null) failures++;
                    int inSet = off.It.Count(i => i >= MaxIter), caught = diag.Sm.Count(s => s < 0);
                    double tOff = Enumerable.Range(0, 3).Min(_ => Render(k, kind, GpuPeriodicity.Off, nucleus, sc, -W / 2 + 60, -H / 2, forceFx).Ms);
                    double tOn = Enumerable.Range(0, 3).Min(_ => Render(k, kind, GpuPeriodicity.On, nucleus, sc, -W / 2 + 60, -H / 2, forceFx).Ms);
                    double sc2 = 3.5 / (W * 1e5);
                    double eOff = Enumerable.Range(0, 3).Min(_ => Render(k, kind, GpuPeriodicity.Off, seahorse, sc2, -W / 2, -H / 2, forceFx).Ms);
                    double eOn = Enumerable.Range(0, 3).Min(_ => Render(k, kind, GpuPeriodicity.On, seahorse, sc2, -W / 2, -H / 2, forceFx).Ms);
                    Console.WriteLine($"  {kind,-10}: minibrot {inSet} in set, caught {caught}, off {tOff,7:F1} ms, on {tOn,7:F1} ms ({tOff / tOn,5:F2}x); " +
                                      $"seahorse 1e5 off {eOff,7:F1} ms, on {eOn,7:F1} ms ({eOn / eOff - 1,6:P1}); {(diff == null ? "off == on == diagnostic" : "DIFFERS: " + diff)}");
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"  FAIL {kind}: {ex.GetType().Name}: {ex.Message}");
                    failures++;
                }
            }
            return failures;
        }
    }
}
