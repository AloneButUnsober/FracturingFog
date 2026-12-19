// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2294: --vulkanplacementprobe. Where the Vulkan kernel keeps a discrete GPU's frame
// outputs (VulkanBufferPlacement). Prints:
//   • the Auto choice for this device (VulkanOutputPlacement: measured once per device
//     and driver, then stored), and the measurement if this process ran it
//     ("remeasure" drops the stored choice first);
//   • whole shallow frames in host outputs (the #1228 layout) and VRAM outputs, at
//     1920x1080 and 3840x2160: seahorse valley at 1000 iterations and the period-3
//     bulb at 10000 (periodicity check on, where host outputs cost an RTX 5080 most).
//     Wall time per frame (dispatch, copy out and the CPU readback), with the GPU
//     dispatch and copy-out stages (#1329 timestamps). Best of three after a warm-up.
//   • the frames are byte-identical in both layouts (a FAIL otherwise).
// Exit 0 = pass or SKIP; 1 = a check failed.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FracturingFog.Rendering.Vulkan;

namespace FracturingFog
{
    internal static class VulkanPlacementProbe
    {
        private sealed record View(string Name, double Cx, double Cy, double Width, int MaxIter);

        private static readonly View[] Views =
        {
            new("Seahorse valley", -0.743643887037151, 0.13182590420533, 0.004, 1000),
            new("Period-3 bulb", -0.1225611668766536, 0.7448617666197442, 0.1, 10_000),
        };

        public static int Run(string[] args)
        {
            if (args.Skip(1).Contains("remeasure")) DropStoredChoices();
            VulkanComputeKernel? auto = null;
            try { auto = VulkanComputeKernel.TryCreateWithOwnContext(VulkanBufferPlacement.Auto); } catch { }
            if (auto == null) { Console.WriteLine("vulkanplacementprobe SKIP: no Vulkan device."); return 0; }
            bool vram;
            using (auto)
            {
                Console.WriteLine($"vulkanplacementprobe: {auto.Description}");
                int before = VulkanOutputPlacement.MeasureRuns;
                vram = auto.OutputsInVram;
                if (VulkanOutputPlacement.MeasureRuns > before && VulkanOutputPlacement.LastMeasurement is { } m)
                    Console.WriteLine($"  Auto measured: host outputs {m.HostMs:F2} ms, VRAM outputs {m.DeviceMs:F2} ms " +
                                      $"(representative frame, GPU time incl. copy out) -> {(m.Vram ? "VRAM" : "host")}");
                else Console.WriteLine($"  Auto (stored for this device): {(vram ? "VRAM" : "host")} outputs");
            }

            int failures = 0;
            using var host = VulkanComputeKernel.TryCreateWithOwnContext(VulkanBufferPlacement.HostOutputs)!;
            using var dev = VulkanComputeKernel.TryCreateWithOwnContext(VulkanBufferPlacement.DeviceOutputs)!;
            if (!dev.OutputsInVram)
            {
                Console.WriteLine("  unified memory (or no device-local type): nothing is staged, both layouts are the same");
                return 0;
            }
            foreach (var (w, h) in new[] { (1920, 1080), (3840, 2160) })
                foreach (var v in Views)
                {
                    var a = Time(host, v, w, h, out var aFrame);
                    var b = Time(dev, v, w, h, out var bFrame);
                    bool same = aFrame.It.AsSpan().SequenceEqual(bFrame.It) && aFrame.Sm.AsSpan().SequenceEqual(bFrame.Sm)
                                && aFrame.Zr.AsSpan().SequenceEqual(bFrame.Zr) && aFrame.Zi.AsSpan().SequenceEqual(bFrame.Zi);
                    Console.WriteLine($"  {v.Name,-16} cap {v.MaxIter,6} {w}x{h}: host {a.Wall,7:F1} ms (dispatch {a.Dispatch,6:F1}, copy {a.Copy,5:F1}) | " +
                                      $"VRAM {b.Wall,7:F1} ms (dispatch {b.Dispatch,6:F1}, copy {b.Copy,5:F1}) | VRAM/host {b.Wall / a.Wall:F2}x{(same ? "" : "  FAIL: frames differ")}");
                    if (!same) failures++;
                }
            Console.WriteLine(failures == 0 ? "vulkanplacementprobe OK" : $"vulkanplacementprobe FAIL: {failures} check(s)");
            return failures == 0 ? 0 : 1;
        }

        private sealed class Frame
        {
            public readonly int[] It; public readonly float[] Sm, Zr, Zi, Dr, Di;
            public Frame(int n) { It = new int[n]; Sm = new float[n]; Zr = new float[n]; Zi = new float[n]; Dr = new float[n]; Di = new float[n]; }
        }

        private static (double Wall, double Dispatch, double Copy) Time(VulkanComputeKernel k, View v, int w, int h, out Frame f)
        {
            f = new Frame(w * h);
            var best = (Wall: double.PositiveInfinity, Dispatch: 0.0, Copy: 0.0);
            for (int i = 0; i < 4; i++)   // the first warms (allocation, budget, compile)
            {
                long t0 = Stopwatch.GetTimestamp();
                k.Run(w, h, v.Cx, v.Cy, v.Width / w, v.MaxIter, 4.0, f.It, f.Sm, f.Zr, f.Zi, f.Dr, f.Di);
                double wall = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                if (i > 0 && wall < best.Wall)
                    best = (wall, k.LastGpuStageTimes?.DispatchMs ?? double.NaN, k.LastGpuStageTimes?.CopyOutMs ?? double.NaN);
            }
            return best;
        }

        // "remeasure": drop every stored Vulkan output choice (the file is tiny; one per device).
        private static void DropStoredChoices()
        {
            try { if (File.Exists(VulkanOutputPlacement.StorePath)) File.Delete(VulkanOutputPlacement.StorePath); }
            catch (Exception ex) { Console.WriteLine($"  could not drop {VulkanOutputPlacement.StorePath}: {ex.Message}"); }
            VulkanOutputPlacement.ForgetLoadedStore();
        }
    }
}
