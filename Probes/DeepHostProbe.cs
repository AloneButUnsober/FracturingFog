// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2206: --deephostprobe [W H] (default 960 540). Where a GPU deep frame's time goes that the
// GPU itself doesn't spend: per view and backend, the median of FF_DEEPHOST_REPS frames
// (default 5) of
//   total    the whole Calculate();
//   orbit    from the start to the reference orbit's end;
//   tables   the SA / BLA (or LA) tables for the kernel;
//   dispatch the kernel's bands, wall time; "gpu" is the GPU's own time for them
//            (timestamps, #1329) and "idle" the difference;
//   readback the copy and the unpacking into the host's arrays; "copy" is the GPU's part;
//   colour   the host pass over every pixel (smooth, distance, normals, palette);
//   bands    how many dispatches, and how many of them are queued at once (D3D11);
//   CPU      the same view on the CPU route, for comparison.
// Views: MandelbrotGpuKernelBench's two (seahorse 1e15 at 2,048 and 4,096 iterations), a view
// inside the period-3 nucleus at 1e28 (cap 30,000: long bands on paper, short ones in fact),
// and the bench kit's spiral at 1e33.
// FF_DEEPHOST_VIEW filters the views by name, FF_DEEPHOST_BACKEND=d3d11|vulkan the backends,
// FF_DEEPHOST_CPU=0 skips the CPU column. FF_PERTURB_BANDROWS=N cuts the frame in bands of N rows.
// Exit 0 always (a measurement).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Vulkan;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace FracturingFog
{
    internal static class DeepHostProbe
    {
        private sealed record View(string Name, double[] X, double[] Y, double Zoom, int Iter);

        private static readonly View[] Views =
        [
            new("InPT 1e15", [-0.743643887037151], [0.131825904205330], 1e15, 2048),
            new("Deep 1e15", [-0.743643887037151], [0.131825904205330], 1e15, 4096),
            new("nucleus3 1e28", [-1.7548776662466927, -3.552187509647825e-17], [0], 1e28, 30000),
            // The bench kit's spiral path (Probes/DeepCostProbe.cs, "path 1e33").
            new("spiral 1e33", [-0.028041054305504548, 1.3292199503012176e-18, -5.27591145479967e-35, 2.798737894555097e-51],
                [-0.6948927538996524, 5.189489838305484e-17, 5.567870094609155e-34, 1.7818449158374648e-50], 1e33, 2859),
        ];

        public static int Run(string[] args)
        {
            int w = args.Length > 2 ? int.Parse(args[1]) : 960, h = args.Length > 2 ? int.Parse(args[2]) : 540;
            int reps = int.TryParse(Environment.GetEnvironmentVariable("FF_DEEPHOST_REPS"), out int r) && r > 0 ? r : 5;
            if (Environment.GetEnvironmentVariable("FF_GPU_PERTURB_BUDGET_MS") == null)   // measured, not guarded
                Environment.SetEnvironmentVariable("FF_GPU_PERTURB_BUDGET_MS", "600000");
            string? only = Environment.GetEnvironmentVariable("FF_DEEPHOST_BACKEND")?.ToLowerInvariant();
            string? view = Environment.GetEnvironmentVariable("FF_DEEPHOST_VIEW");
            var views = Views.Where(v => view == null || v.Name.Contains(view, StringComparison.OrdinalIgnoreCase)).ToArray();
            Console.WriteLine($"deephostprobe {w}x{h}, median of {reps} (ms)");

            var cpu = new Dictionary<string, double>();
            if (Environment.GetEnvironmentVariable("FF_DEEPHOST_CPU") != "0")
                foreach (var v in views)
                {
                    MandelbrotCalculator.UseGpuPerturbation = false;
                    var c = Make(v, w, h, null);
                    c.Calculate();
                    var t = new List<double>();
                    for (int i = 0; i < reps; i++) { var sw = Stopwatch.StartNew(); c.Calculate(); t.Add(sw.Elapsed.TotalMilliseconds); }
                    cpu[v.Name] = Median(t);
                }

            if (only != "vulkan")
            {
                var hr = D3DAdapters.CreateDevice(DriverType.Hardware, DeviceCreationFlags.None,
                    new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 }, out ID3D11Device? device, out _, out ID3D11DeviceContext? context);
                if (hr.Failure || device == null || context == null) Console.WriteLine("  D3D11 SKIP: no hardware device");
                else
                {
                    try { using var k = new MandelbrotGpuKernel(device, context, new object()); Backend("D3D11", k, views, cpu, w, h, reps); }
                    finally { context.Dispose(); device.Dispose(); }
                }
            }
            if (only != "d3d11")
            {
                VulkanComputeKernel? vk = null;
                try { vk = VulkanComputeKernel.TryCreateWithOwnContext(); } catch (Exception ex) { Console.WriteLine($"  Vulkan: {ex.Message}"); }
                if (vk == null) Console.WriteLine("  Vulkan SKIP: no device");
                else using (vk) Backend("Vulkan", vk, views, cpu, w, h, reps);
            }
            Console.WriteLine("deephostprobe done");
            return 0;
        }

        private static void Backend(string name, IGpuKernel k, View[] views, Dictionary<string, double> cpu, int w, int h, int reps)
        {
            Console.WriteLine($"  {name}: {k.DeviceName ?? name}");
            MandelbrotCalculator.UseGpuPerturbation = true;
            foreach (var v in views)
            {
                try
                {
                    var c = Make(v, w, h, k);
                    c.Calculate();   // warm: shaders, buffers
                    if (!c.LastFrameUsedGpuPerturbation)
                    { Console.WriteLine($"    {v.Name,-14} not on the GPU: {c.LastGpuRoute.Detail ?? c.LastGpuRoute.Reason}"); continue; }
                    var rows = new List<double[]>();
                    for (int i = 0; i < reps; i++)
                    {
                        var sw = Stopwatch.StartNew();
                        c.Calculate();
                        double total = sw.Elapsed.TotalMilliseconds;
                        var t = c.LastGpuDeepHostTimes;
                        double gpu = k.LastGpuStageTimes?.DispatchMs ?? double.NaN, copy = k.LastGpuStageTimes?.CopyOutMs ?? double.NaN;
                        rows.Add([total, t.OrbitMs, t.TablesMs, k.LastDispatchMs, gpu, k.LastDispatchMs - gpu, k.LastReadbackMs, copy, t.ColourMs]);
                    }
                    double M(int col) => Median(rows.Select(x => x[col]).ToList());
                    string bands = k is MandelbrotGpuKernel d ? $"{d.LastPerturbBandCount} bands, {d.LastPerturbLookahead + 1} queued" : "";
                    Console.WriteLine($"    {v.Name,-14} total {M(0),7:F1} | orbit {M(1),5:F1} tables {M(2),5:F1} | dispatch {M(3),7:F1} (gpu {M(4),7:F1}, idle {M(5),6:F1}) | " +
                                      $"readback {M(6),5:F1} (copy {M(7),4:F1}) | colour {M(8),5:F1} | CPU {(cpu.TryGetValue(v.Name, out double cm) ? cm : double.NaN),6:F1} | {bands}; {c.LastGpuRoute.Mode}");
                }
                catch (Exception ex) { Console.WriteLine($"    {v.Name,-14} FAIL {ex.GetType().Name}: {ex.Message}"); }
            }
        }

        private static MandelbrotCalculator Make(View v, int w, int h, IGpuKernel? k)
        {
            static double At(double[] a, int i) => i < a.Length ? a[i] : 0;
            return new MandelbrotCalculator(w, h)
            {
                Quality = QualityPreset.Extreme, ColorMap = new HsvPalette(), GpuKernel = k, UseGpuCompute = false,
                CenterX = At(v.X, 0), CenterXLo = At(v.X, 1), CenterX2 = At(v.X, 2), CenterX3 = At(v.X, 3),
                CenterY = At(v.Y, 0), CenterYLo = At(v.Y, 1), CenterY2 = At(v.Y, 2), CenterY3 = At(v.Y, 3),
                Zoom = v.Zoom, MaxIterations = v.Iter,
            };
        }

        private static double Median(List<double> v) { v.Sort(); return v[v.Count / 2]; }
    }
}
