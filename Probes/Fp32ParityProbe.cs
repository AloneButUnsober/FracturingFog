// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2017 — --fp32parityprobe [W H]: the GPU deep routes against the CPU route, by
// two criteria at once, because they disagree:
//   • bit-identical colour: the share of pixels whose packed colour equals the CPU
//     route's (what rith's 0.7.2 bench reported as "same": 71-87 % for fp32);
//   • the same iteration count, and the same in / out (what #1331 reported: "~0.35 %
//     of pixels differ").
// For pixels with the same iteration count it also reports how far the smooth value
// moved, and the share of pixels whose count moved by more than 1 or 10.
// Routes: CPU (the default deep path), GPU double (FF_GPU_PERTURB_PRECISION=double,
// SA / BLA), GPU fp32 (=fp32: scaled fp32 or float-exp, whichever the view takes), and
// fp32 forced onto the float-exp entry (MandelbrotGpuKernel.ForceFloatExpEntry).
// #2030 — without FF_FP32_KFR (a directory of .kfr locations) it takes built-in views:
// three of the fractadyne bench-kit's (WindySnowOwl, bibliography #fractadyne-bench-kit:
// 40-mini-p128-1e13, 48-path-1e33, the p448 minibrot; the path also at 1e13) and FF's
// own "saprobe 1e15". Each route draws a frame twice; the second's dispatch time is shown.
// "arith" instead checks the two-float arithmetic itself on the device (GpuFloat2Check).
// D3D11 hardware device; FF_FP32_WARP=1 for the software device, FF_FP32_BACKEND=vulkan for
// Vulkan. Exit 0 always.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using FracturingFog.Interefaces;
using FracturingFog.Rendering;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace FracturingFog
{
    internal static class Fp32ParityProbe
    {
        public static int Run(string[] args)
        {
            int w = args.Length > 2 ? int.Parse(args[1]) : 960, h = args.Length > 2 ? int.Parse(args[2]) : 540;
            string? dir = Environment.GetEnvironmentVariable("FF_FP32_KFR");
            if (dir != null && !Directory.Exists(dir)) { Console.WriteLine("fp32parityprobe: FF_FP32_KFR is not a directory"); return 0; }
            if (Environment.GetEnvironmentVariable("FF_GPU_PERTURB_BUDGET_MS") == null)
                Environment.SetEnvironmentVariable("FF_GPU_PERTURB_BUDGET_MS", "600000");   // measure, don't abort

            if (Environment.GetEnvironmentVariable("FF_FP32_BACKEND")?.ToLowerInvariant() == "vulkan")   // #2030
            {
                using var vk = FracturingFog.Rendering.Vulkan.VulkanComputeKernel.TryCreateWithOwnContext();
                if (vk == null) { Console.WriteLine("fp32parityprobe: no Vulkan device"); return 0; }
                return Run(args, dir, w, h, vk, "Vulkan", () => vk.LastPerturbFloatExpWasScaledF32,
                    fx => FracturingFog.Rendering.Vulkan.VulkanComputeKernel.ForceFloatExpEntry = fx,
                    on => FracturingFog.Rendering.Vulkan.VulkanComputeKernel.RunFloat2CheckEntry = on);
            }
            var driver = Environment.GetEnvironmentVariable("FF_FP32_WARP") == "1" ? DriverType.Warp : DriverType.Hardware;
            var hr = D3DAdapters.CreateDevice(driver, DeviceCreationFlags.None,
                new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 }, out ID3D11Device? device, out _, out ID3D11DeviceContext? context);
            if (hr.Failure || device == null || context == null) { Console.WriteLine("fp32parityprobe: no D3D11 device"); return 0; }
            using var k = new MandelbrotGpuKernel(device, context, new object());
            return Run(args, dir, w, h, k, "D3D11", () => k.LastPerturbFloatExpWasScaledF32,
                fx => MandelbrotGpuKernel.ForceFloatExpEntry = fx, on => MandelbrotGpuKernel.RunFloat2CheckEntry = on);
        }

        private static int Run(string[] args, string? dir, int w, int h, IGpuKernel k, string backend,
            Func<bool> wasScaled, Action<bool> forceFloatExp, Action<bool> checkEntry)
        {
            Console.WriteLine($"fp32parityprobe {w}x{h}, {k.DeviceName} ({backend})");
            if (args.Contains("arith"))
            {
                // #2030 — the two-float helpers themselves, on this device (GpuFloat2Check).
                checkEntry(true);
                try
                {
                    var (lines, failures) = FracturingFog.Calculators.Gpu.GpuFloat2Check.Run(k);
                    foreach (var line in lines) Console.WriteLine("  " + line);
                    Console.WriteLine(failures == 0 ? "two-float arithmetic: OK" : $"two-float arithmetic: {failures} FAILED");
                }
                finally { checkEntry(false); }
                return 0;
            }
            Console.WriteLine("scene | zoom | route | same colour | same iter | same in/out | iter off >1 / >10 | same iter, |d smooth| > 0.01 / max | dispatch ms | where they differ, exact orbit: CPU right / route right");

            bool savedPerturb = MandelbrotCalculator.UseGpuPerturbation;
            var savedPrec = MandelbrotCalculator.GpuDeepPrecisionMode;
            var savedAccel = (MandelbrotCalculator.UseGpuSeriesApproximation, MandelbrotCalculator.UseGpuBla);
            try
            {
                foreach (var sc in dir == null ? BuiltIn(w, h) : FromKfr(dir, w, h))
                {
                    double zoom = sc.KfZoom;
                    MandelbrotCalculator.UseGpuPerturbation = false;
                    var cpu = DeepCostProbe.Make(sc, zoom, w, h);
                    cpu.Calculate();
                    foreach (var (name, prec, fx, plain) in new[]
                    {
                        ("GPU double", GpuDeepPrecision.Double, false, false), ("GPU double, no SA / BLA", GpuDeepPrecision.Double, false, true),
                        ("GPU fp32", GpuDeepPrecision.Fp32, false, false), ("GPU fp32, float-exp entry", GpuDeepPrecision.Fp32, true, false),
                        ("GPU fp32x2", GpuDeepPrecision.Fp32x2, false, false), ("GPU fp32x2, float-exp entry", GpuDeepPrecision.Fp32x2, true, false),   // #2030
                    })
                    {
                        if (fx && zoom > 1e30) continue;   // (float-exp there anyway)
                        MandelbrotCalculator.UseGpuSeriesApproximation = MandelbrotCalculator.UseGpuBla = !plain;
                        MandelbrotCalculator.UseGpuPerturbation = true;
                        MandelbrotCalculator.GpuDeepPrecisionMode = prec;
                        var g = DeepCostProbe.Make(sc, zoom, w, h);
                        g.GpuKernel = k;
                        forceFloatExp(fx);
                        try { g.Calculate(); g.Calculate(); } finally { forceFloatExp(false); }
                        string route = g.LastFrameUsedGpuPerturbation
                            ? (g.LastFrameUsedGpuFloatExp ? (wasScaled() ? "scaled" : "float-exp") : "double kernel")
                            : "CPU (did not take the GPU)";
                        Console.WriteLine($"| {sc.Name} | {zoom:0.0e0} | {name}: {route} | " + Compare(cpu, g, sc.Iter) + $" | {k.LastDispatchMs:F0} | {ExactVote(sc, zoom, w, h, cpu.IterationBuffer, g.IterationBuffer)} |");
                    }
                }
            }
            finally
            {
                MandelbrotCalculator.UseGpuPerturbation = savedPerturb;
                (MandelbrotCalculator.UseGpuSeriesApproximation, MandelbrotCalculator.UseGpuBla) = savedAccel;
                MandelbrotCalculator.GpuDeepPrecisionMode = savedPrec;
            }
            Console.WriteLine("fp32parityprobe done");
            return 0;
        }

        private static IEnumerable<DeepCostProbe.Scene> FromKfr(string dir, int w, int h)
        {
            foreach (var f in Directory.GetFiles(dir, "*.kfr").OrderBy(x => x, StringComparer.Ordinal))
            {
                if (!FracturingFog.ViewState.KfrLocation.TryParseMandelbrot(File.ReadAllText(f), out var loc, out var err) || loc == null)
                { Console.WriteLine($"  {Path.GetFileName(f)}: {err}"); continue; }
                yield return FromLocation(Path.GetFileNameWithoutExtension(f), loc, w, h);
            }
        }

        private static DeepCostProbe.Scene FromLocation(string name, FracturingFog.ViewState.KfrLocation loc, int w, int h)
        {
            var (X, Y) = loc.Centre();
            return new DeepCostProbe.Scene(name,
                string.Join("|", X.Select(v => v.ToString("R", CultureInfo.InvariantCulture))),
                string.Join("|", Y.Select(v => v.ToString("R", CultureInfo.InvariantCulture))), loc.FfZoom(w, h), loc.Iterations ?? 10000, true);
        }

        private static IEnumerable<DeepCostProbe.Scene> BuiltIn(int w, int h)
        {
            if (FracturingFog.ViewState.KfrLocation.TryParse(
                "Re: -7.145519235131990488163335631423597550599502471617637408317e-1\r\nIm: 3.540207347648327221719984333721934753758406620526068439482e-1\r\n"
                + "Zoom: 1.256030E13\r\nIterations: 3840\r\n", out var p128, out _) && p128 != null)
                yield return FromLocation("minibrot p128", p128, w, h);
            var path = DeepCostProbe.Scenes.First(s => s.Name.StartsWith("path", StringComparison.Ordinal));
            yield return path with { Name = "path 1e13", KfZoom = 1e13, FfZoom = true };
            yield return new DeepCostProbe.Scene("saprobe 1e15", "-1.1726999042772253|8.9529605787776783E-17|0|0|0|0|0|0",
                "-0.2968356710071185|-2.3536240906562374E-18|0|0|0|0|0|0", 1e15, 4096, true);
            yield return path with { FfZoom = true };
            yield return DeepCostProbe.Scenes.First(s => s.Name.StartsWith("p448", StringComparison.Ordinal)) with { FfZoom = true };
        }

        /// <summary>#2030 — which side is right where the two iteration counts differ: up to 48
        /// of those pixels, spread over the frame, iterated exactly (400-bit fixed point).</summary>
        private static string ExactVote(DeepCostProbe.Scene sc, double zoom, int w, int h, int[] cpu, int[] route)
        {
            const int bits = 400;
            var differ = Enumerable.Range(0, w * h).Where(i => cpu[i] != route[i]).ToArray();
            if (differ.Length == 0) return "-";
            int step = Math.Max(1, differ.Length / 48);
            var pick = differ.Where((_, i) => i % step == 0).Take(48).ToArray();
            BigInteger Centre(string limbs) => limbs.Split('|').Aggregate(BigInteger.Zero,
                (a, l) => a + LaProbe.Fixed(double.Parse(l, CultureInfo.InvariantCulture), bits));
            BigInteger cr = Centre(sc.X), ci = Centre(sc.Y);
            double scale = 3.5 / Math.Max(w, h) / zoom;
            int cpuRight = 0, routeRight = 0;
            System.Threading.Tasks.Parallel.ForEach(pick, i =>
            {
                int truth = LaProbe.Exact(cr + LaProbe.Fixed((i % w - w * 0.5) * scale, bits), ci + LaProbe.Fixed((i / w - h * 0.5) * scale, bits), sc.Iter, bits);
                if (cpu[i] == truth) System.Threading.Interlocked.Increment(ref cpuRight);
                if (route[i] == truth) System.Threading.Interlocked.Increment(ref routeRight);
            });
            return $"{cpuRight} / {routeRight} of {pick.Length}";
        }

        /// <summary>The comparison columns of <paramref name="g"/> against <paramref name="cpu"/>.</summary>
        internal static string Compare(MandelbrotCalculator cpu, MandelbrotCalculator g, int maxIter)
        {
            int[] ia = cpu.IterationBuffer, ib = g.IterationBuffer;
            float[] sa = cpu.SmoothBuffer, sb = g.SmoothBuffer;
            uint[] ca = cpu.ColorBuffer, cb = g.ColorBuffer;
            int n = ia.Length, sameColour = 0, sameIter = 0, sameInOut = 0, off1 = 0, off10 = 0, smoothMoved = 0;
            double maxSmooth = 0;
            for (int i = 0; i < n; i++)
            {
                if (ca[i] == cb[i]) sameColour++;
                if ((ia[i] >= maxIter) == (ib[i] >= maxIter)) sameInOut++;
                int d = Math.Abs(ia[i] - ib[i]);
                if (d > 1) off1++;
                if (d > 10) off10++;
                if (d != 0) continue;
                sameIter++;
                if (ia[i] >= maxIter) continue;
                double ds = Math.Abs(sa[i] - sb[i]);
                if (ds > 0.01) smoothMoved++;
                if (ds > maxSmooth) maxSmooth = ds;
            }
            string P(int c) => $"{100.0 * c / n:F2} %";
            return $"{P(sameColour)} | {P(sameIter)} | {P(sameInOut)} | {P(off1)} / {P(off10)} | {P(smoothMoved)} / {maxSmooth:F3}";
        }
    }
}
