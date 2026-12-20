// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1481: --gpubandprobe shallow. The shallow escape-time kernels (base, colour, orbit
// colour) in TDR row bands, on the default D3D11 hardware adapter and the Vulkan device
// (each skipped when absent). Checked, per backend:
//   • 960x540, the period-3 minibrot at 4000 iterations: the frame in 64-row bands and
//     in the budget's own bands is byte-identical to the frame dispatched as one band,
//     for each kernel, one thread per pixel and wavefront. A frame of another view runs
//     before each banded one, so a band that wrote the wrong rows (or none) would keep
//     that view's pixels;
//   • 1920x1080, the same view: the frame that ran past the OS watchdog on a GT 710 when
//     it was one dispatch (device removed). It runs in the budget's bands, at least
//     work / budget of them (no band over the budget: on a GT 710 one band is the crash;
//     a calibrated fast GPU may run it in one), and is checked against the same frame in
//     64-row bands; a removed device is a FAIL;
//   • the wall time of the budget's bands against one band at 960x540 (the cost of the
//     extra dispatches), and the GPU packets (#1329 timestamps) of each frame.
// #2296 — the band budget learned from measured throughput (ShallowBandBudget):
//   • 960x540, each kernel and schedule: a sample frame (the FF_COUNT_STEPS variant)
//     is byte-identical to an uncounted one, and with the periodicity check off its
//     step count is exactly the sum of floor(iterations / 16) * 16 over the pixels
//     (no bulb-skipped pixels in this view); with it on, at most that;
//   • the 1080p frame is learned from (sample frames only) for a few frames, then
//     run in the learned bands: the budget, bands, measured throughput and frame time
//     are printed, and the learned budget may not exceed TargetBandMs of the best
//     measured throughput (or the floor), the calibration's included;
//   • calibration (the follow-up): the 1080p frame is over CalibrateAboveWork, so its
//     first frame calibrates the shader. Then the TDR bound itself, independent of how
//     the budget was found: an all-interior frame at 1080p (the period-3 nucleus, the
//     periodicity check off: every pixel runs to the cap, the worst case) with a cap of
//     two budgets' worth is timed. A budget's worth of it may take at most twice
//     TargetBandMs, or 1.25 MaxFloorBandMs when the budget is the shader's floor (a
//     GT 710 sits there: its floor band is the longest band it runs).
// #2302 — the band target is the device's (ShallowBandBudget.TargetMs: 100 ms, or 1000 ms
// where the OS can preempt compute work at an instruction boundary); the bounds above use it.
// --gpubandprobe long [ms] — one controlled long single dispatch (default 1500 ms, at most
// 1800, under the 2 s watchdog): an all-interior 1920x1080 frame (periodicity off, every
// pixel to the cap) in one band, its cap ramped up from a short dispatch (each step at most
// 8x the last one's time) until a dispatch takes about the time asked for, then run three
// times. Only on a device whose compute preemption is at an instruction boundary (others
// SKIP: there a long dispatch is what the bands are for). Watch the desktop while it runs:
// a window moved or a page scrolled should stay smooth. A removed device is a FAIL.
// Exit 0 = pass or SKIP; 1 = a check failed.

using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Vulkan;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace FracturingFog
{
    internal static class GpuShallowBandProbe
    {
        private const double Cx = -1.7548776662466927, Cy = 0.0, Span = 0.04;   // period-3 minibrot
        private const double OtherCx = -0.7453, OtherCy = 0.1127, OtherSpan = 0.01;
        private const int MaxIter = 4000;

        private enum Variant { Base, Colour, Orbit }

        public static int Run()
        {
            int failures = 0;
            var hr = D3DAdapters.CreateDevice(DriverType.Hardware, DeviceCreationFlags.None,
                new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 },
                out ID3D11Device? device, out _, out ID3D11DeviceContext? context);
            if (hr.Failure || device == null || context == null)
                Console.WriteLine($"gpubandprobe shallow D3D11 SKIP: no hardware device (0x{hr.Code:X8}).");
            else
            {
                try
                {
                    using var k = new MandelbrotGpuKernel(device, context, new object());
                    failures += Backend("D3D11", k, typeof(MandelbrotGpuKernel).Assembly, k);
                }
                finally { context.Dispose(); device.Dispose(); }
            }

            VulkanComputeKernel? vk = null;
            try { vk = VulkanComputeKernel.TryCreateWithOwnContext(); } catch { }
            if (vk == null) Console.WriteLine("gpubandprobe shallow Vulkan SKIP: no device.");
            else using (vk) failures += Backend("Vulkan", vk, typeof(VulkanComputeKernel).Assembly, vk);

            Console.WriteLine(failures == 0 ? "gpubandprobe shallow OK" : $"gpubandprobe shallow FAIL: {failures} check(s)");
            return failures == 0 ? 0 : 1;
        }

        /// <summary>#2302 — --gpubandprobe long [ms]: one controlled long single dispatch per
        /// backend, on devices the OS can preempt at an instruction boundary.</summary>
        public static int Long(string[] args)
        {
            double targetMs = 1500;
            if (args.Length > 2 && double.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double t) && double.IsFinite(t))
                targetMs = Math.Clamp(t, 100, 1800);
            Console.WriteLine($"gpubandprobe long: one all-interior 1920x1080 dispatch of about {targetMs:F0} ms per backend, " +
                              "only where compute preemption is at an instruction boundary (#2302).");
            Console.WriteLine("  While it runs, move a window or scroll a page: the desktop should stay smooth.");
            int failures = 0;
            var hr = D3DAdapters.CreateDevice(DriverType.Hardware, DeviceCreationFlags.None,
                new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 },
                out ID3D11Device? device, out _, out ID3D11DeviceContext? context);
            if (hr.Failure || device == null || context == null)
                Console.WriteLine($"gpubandprobe long D3D11 SKIP: no hardware device (0x{hr.Code:X8}).");
            else
            {
                try
                {
                    using var k = new MandelbrotGpuKernel(device, context, new object());
                    failures += LongOn("D3D11", k, typeof(MandelbrotGpuKernel).Assembly, k, targetMs);
                }
                finally { context.Dispose(); device.Dispose(); }
            }
            VulkanComputeKernel? vk = null;
            try { vk = VulkanComputeKernel.TryCreateWithOwnContext(); } catch { }
            if (vk == null) Console.WriteLine("gpubandprobe long Vulkan SKIP: no device.");
            else using (vk) failures += LongOn("Vulkan", vk, typeof(VulkanComputeKernel).Assembly, vk, targetMs);
            Console.WriteLine(failures == 0 ? "gpubandprobe long OK" : $"gpubandprobe long FAIL: {failures} check(s)");
            return failures == 0 ? 0 : 1;
        }

        private static int LongOn(string name, IGpuKernel k, Assembly asm, IShallowBandStats stats, double targetMs)
        {
            if (stats.ComputePreemption != ShallowBandBudget.PreemptInstruction)
            {
                Console.WriteLine($"gpubandprobe long {name} SKIP: compute preemption at {ShallowBandBudget.PreemptionName(stats.ComputePreemption)} " +
                                  "granularity (a long single dispatch could run past the watchdog there).");
                return 0;
            }
            const int W = 1920, H = 1080, N = W * H;
            var src = asm.GetType("FracturingFog.Rendering.MandelbrotKernelSource", throwOnError: true)!;
            var overrideField = src.GetField("ShallowBandRowsOverride")!;
            var view = ShallowBandBudget.CalibrationView(0, 0f);   // the period-3 nucleus: every pixel interior
            var it = new int[N];
            float[] sm = new float[N], zr = new float[N], zi = new float[N], dr = new float[N], di = new float[N];
            k.SetPalette(null);
            Console.WriteLine($"gpubandprobe long {name}: {(k as VulkanComputeKernel)?.Description ?? name}, band target {stats.ShallowBudget.TargetMs:F0} ms");
            (double Ms, double GpuMs, double WallMs, bool AllAtCap) Dispatch(int cap)
            {
                int saved = (int)overrideField.GetValue(null)!;
                overrideField.SetValue(null, 1 << 20);   // one band
                GpuPeriodicity.Mode = GpuPeriodicity.Off;
                double wall;
                try
                {
                    long t0 = Stopwatch.GetTimestamp();
                    k.Run(W, H, view.CenterX, view.CenterY, view.Scale, cap, 4.0, it, sm, zr, zi, dr, di);
                    wall = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                }
                finally { overrideField.SetValue(null, saved); GpuPeriodicity.Reset(); }
                if (stats.LastShallowBandCount != 1) throw new InvalidOperationException($"{stats.LastShallowBandCount} bands, not one");
                double gpu = k.LastGpuStageTimes?.DispatchMs ?? double.NaN;
                return (double.IsFinite(gpu) && gpu > 0 ? gpu : wall, gpu, wall, it.All(i => i == cap));
            }
            int failures = 0;
            try
            {
                int cap = 64;
                var d = Dispatch(cap);
                for (int step = 0; step < 16 && d.Ms < 0.9 * targetMs; step++)
                {
                    double aim = Math.Min(targetMs, 8 * Math.Max(d.Ms, 0.5));
                    int next = (int)Math.Min(int.MaxValue / 2, cap * aim / Math.Max(d.Ms, 0.5));
                    if (next <= cap) break;
                    cap = next;
                    d = Dispatch(cap);
                    Console.WriteLine($"  ramp: cap {cap,10:N0}  {d.Ms,8:F1} ms");
                }
                for (int run = 1; run <= 3; run++)
                {
                    d = Dispatch(cap);
                    Console.WriteLine($"  run {run}: cap {cap:N0}, one band, GPU {d.GpuMs:F1} ms, wall {d.WallMs:F1} ms, every pixel at the cap: {d.AllAtCap}");
                    if (!d.AllAtCap) { Console.Error.WriteLine($"  FAIL {name} run {run}: not every pixel ran to the cap"); failures++; }
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"  FAIL {name}: {ex.GetType().Name}: {ex.Message}");
                failures++;
            }
            return failures;
        }

        private static IGpuHlslPalette OrbitTheme()
        {
            bool prev = InterpretedOrbitColorMap.GpuEnabled;
            InterpretedOrbitColorMap.GpuEnabled = true;
            try
            {
                var t = InterpretedColorMap.TryCreate(
                    "return hsv(fract(trapMin + trapCross + trapRing + trapHyperbola + trapHexagon + stripeAvg * 3.0 + tiaAvg + curvature * 0.1), " +
                    "saturate(0.3 + gaussian), saturate(0.2 + expSmooth + lyapunov * 0.05));", null, out var err);
                if (t is not InterpretedOrbitColorMap) throw new InvalidOperationException("orbit theme: " + err);
                return (IGpuHlslPalette)t;
            }
            finally { InterpretedOrbitColorMap.GpuEnabled = prev; }
        }

        private static int Backend(string name, IGpuKernel k, Assembly asm, IShallowBandStats stats)
        {
            Console.WriteLine($"gpubandprobe shallow {name}: {(k as VulkanComputeKernel)?.Description ?? name}");
            // MandelbrotKernelSource is linked into both backend assemblies; each bands with its own copy.
            var src = asm.GetType("FracturingFog.Rendering.MandelbrotKernelSource", throwOnError: true)!;
            var overrideField = src.GetField("ShallowBandRowsOverride")!;
            var colour = ColorPalette.BuiltIns.OfType<IGpuHlslPalette>().First();
            var orbit = OrbitTheme();
            int failures = 0;

            Frame Render(int w, int h, Variant variant, int schedule, int rows, bool other = false, bool? count = false,
                         (double Cx, double Cy, double Scale, int MaxIter)? view = null)
            {
                var f = new Frame(w * h);
                k.SetPalette(variant switch { Variant.Colour => colour, Variant.Orbit => orbit, _ => null });
                if (variant != Variant.Base && !k.HasGpuPalette) throw new InvalidOperationException($"{variant} palette did not compile");
                int saved = (int)overrideField.GetValue(null)!;
                overrideField.SetValue(null, rows);
                GpuWavefront.Mode = schedule;
                stats.ShallowBudget.ForceSample = count;   // #2296 (false: the #1481 checks run uncounted)
                try
                {
                    double cx = other ? OtherCx : Cx, cy = other ? OtherCy : Cy, span = other ? OtherSpan : Span;
                    var (vx, vy, vs, vi) = view ?? (cx, cy, span / w, MaxIter);
                    long t0 = Stopwatch.GetTimestamp();
                    k.Run(w, h, vx, vy, vs, vi, 4.0, f.It, f.Sm, f.Zr, f.Zi, f.Dr, f.Di, null,
                          FractalKind.Mandelbrot, 0f, 0f,
                          colorDst: variant == Variant.Base ? null : f.Col, trapDst: variant == Variant.Orbit ? f.Trap : null);
                    f.Ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                }
                finally { overrideField.SetValue(null, saved); GpuWavefront.Reset(); stats.ShallowBudget.ForceSample = null; }
                f.Bands = stats.LastShallowBandCount;
                f.Budget = stats.LastShallowBandBudget;
                f.Steps = stats.LastShallowSteps;
                f.Calibrated = stats.LastShallowCalibrated;
                f.Packets = k.LastGpuStageTimes?.Packets ?? -1;
                f.DispatchMs = k.LastGpuStageTimes?.DispatchMs ?? double.NaN;
                return f;
            }

            // #2296 — the step count against the frame's own iterations (16-step units).
            static long Units(Frame f) => f.It.Sum(i => (long)(i >> 4) << 4);

            const int WholeFrame = 1 << 20;   // rounds to whole groups, then clamps to the height: one band
            foreach (Variant variant in Enum.GetValues<Variant>())
                foreach (int schedule in new[] { GpuWavefront.Off, GpuWavefront.On })
                {
                    string label = $"{variant}, {(schedule == GpuWavefront.On ? "wavefront" : "one thread per pixel")}";
                    try
                    {
                        // 960x540: banded == one band.
                        const int w = 960, h = 540;
                        var whole = Render(w, h, variant, schedule, WholeFrame);
                        foreach (int rows in new[] { 64, 0 })
                        {
                            Render(w, h, variant, schedule, WholeFrame, other: true);   // dirty every buffer
                            var banded = Render(w, h, variant, schedule, rows);
                            string? diff = banded.FirstDifference(whole, w);
                            if (diff != null || banded.Bands < (rows == 0 ? 1 : 2) || whole.Bands != 1)
                            {
                                Console.Error.WriteLine($"  FAIL {label} {w}x{h}, {(rows == 0 ? "budget" : rows + "-row")} bands " +
                                                        $"({banded.Bands}): {diff ?? "band count"}");
                                failures++;
                            }
                        }
                        double tWhole = Enumerable.Range(0, 3).Min(_ => Render(w, h, variant, schedule, WholeFrame).Ms);
                        var auto = Enumerable.Range(0, 3).Select(_ => Render(w, h, variant, schedule, 0)).MinBy(f => f.Ms)!;
                        Console.WriteLine($"  {label,-36} {w}x{h}: one band {tWhole,7:F1} ms, {auto.Bands} budget band(s) " +
                                          $"{auto.Ms,7:F1} ms ({auto.Ms / tWhole:F2}x), {auto.Packets} GPU packet(s)");

                        // 1920x1080: the frame that reset the GT 710 as one dispatch.
                        const int bw = 1920, bh = 1080;
                        Render(bw, bh, variant, schedule, 64, other: true);
                        var big = Render(bw, bh, variant, schedule, 0);
                        Render(bw, bh, variant, schedule, 0, other: true);
                        var big64 = Render(bw, bh, variant, schedule, 64);
                        string? bigDiff = big.FirstDifference(big64, bw);
                        // No band may hold more than the budget: at least work / budget bands.
                        // (One band is right where the budget covers the frame: a calibrated
                        // RTX 5080 runs it in one; the GT 710's floor needs nine.)
                        long bigWork = (long)bw * bh * MaxIter;
                        int minBands = big.Budget > 0 ? (int)Math.Ceiling((double)bigWork / big.Budget) : int.MaxValue;
                        if (bigDiff != null || big.Bands < minBands)
                        {
                            Console.Error.WriteLine($"  FAIL {label} {bw}x{bh}: {bigDiff ?? $"{big.Bands} band(s), the budget {big.Budget:0.##e0} needs at least {minBands}"}");
                            failures++;
                        }
                        Console.WriteLine($"  {label,-36} {bw}x{bh}: {big.Bands} budget bands {big.Ms,7:F1} ms, " +
                                          $"{big.Packets} GPU packet(s), == 64-row bands: {bigDiff == null}");

                        // #2296: a sample frame == an uncounted one; its step count, periodicity off / on.
                        foreach (int mode in new[] { GpuPeriodicity.Off, GpuPeriodicity.On })
                        {
                            GpuPeriodicity.Mode = mode;
                            Frame uncounted, counted;
                            try
                            {
                                uncounted = Render(w, h, variant, schedule, 0);
                                Render(w, h, variant, schedule, 0, other: true);
                                counted = Render(w, h, variant, schedule, 0, count: true);
                            }
                            finally { GpuPeriodicity.Reset(); }
                            string? countDiff = counted.FirstDifference(uncounted, w);
                            long units = Units(uncounted);
                            bool stepsOk = mode == GpuPeriodicity.Off ? counted.Steps == units : counted.Steps > 0 && counted.Steps <= units;
                            if (countDiff != null || !stepsOk || uncounted.Steps != -1)
                            {
                                Console.Error.WriteLine($"  FAIL {label} periodicity {mode}: sample frame {countDiff ?? "== uncounted"}, " +
                                                        $"steps {counted.Steps} vs {units} (uncounted frame {uncounted.Steps})");
                                failures++;
                            }
                        }

                        // #2296: learn the 1080p frame's budget (its first frame calibrates, then sample
                        // frames), then run it in the learned bands.
                        stats.ShallowBudget.Reset();
                        var calFrame = Render(bw, bh, variant, schedule, 0, count: false);
                        double calMs = calFrame.Ms;
                        double calRate = stats.ShallowBudget.BestRate(ShallowKey(variant, schedule));
                        double best = 0;   // steps per second, as the budget measures it
                        for (int i = 0; i < 6; i++)
                        {
                            var learn = Render(bw, bh, variant, schedule, 0, count: true);
                            if (learn.Steps > 0 && learn.DispatchMs >= ShallowBandBudget.MinMeasuredMs)
                                best = Math.Max(best, learn.Steps / (learn.DispatchMs / 1000.0));
                        }
                        var learned = Enumerable.Range(0, 3).Select(_ => Render(bw, bh, variant, schedule, 0)).MinBy(f => f.Ms)!;
                        double cap = Math.Max(ShallowBandBudget.Floor, Math.Max(best, calRate) * stats.ShallowBudget.TargetMs / 1000.0);
                        string? learnedDiff = learned.FirstDifference(big64, bw);
                        Console.WriteLine($"  {label,-36} {bw}x{bh}: {(calFrame.Calibrated ? $"calibrated {calRate:0.00e0} steps/s (first frame {calMs:F1} ms), " : "not calibrated, ")}" +
                                          $"learned budget {learned.Budget:0.00e0} ({learned.Bands} band(s)), " +
                                          $"{best:0.00e0} steps/s measured, {learned.Ms,7:F1} ms, == 64-row bands: {learnedDiff == null}");
                        long floor = stats.ShallowBudget.FloorOf(ShallowKey(variant, schedule));
                        cap = Math.Max(cap, floor);
                        if (learnedDiff != null || !calFrame.Calibrated || learned.Budget < floor || learned.Budget > cap * 1.0001 + 1)
                        {
                            Console.Error.WriteLine($"  FAIL {label} learned budget {learned.Budget:0.00e0} (cap {cap:0.00e0}, calibrated {calFrame.Calibrated}): {learnedDiff ?? "budget"}");
                            failures++;
                        }

                        // The TDR bound: a budget's worth of the worst case takes about the device's target
                        // (MaxFloorBandMs at most at the shader's floor).
                        {
                            var nucleus = ShallowBandBudget.CalibrationView(0, 0f);
                            int worstCap = (int)Math.Clamp(2.0 * learned.Budget / ((double)bw * bh), 16, int.MaxValue / 2);
                            GpuPeriodicity.Mode = GpuPeriodicity.Off;
                            Frame worst;
                            long worstFloor;
                            try
                            {
                                worst = Render(bw, bh, variant, schedule, 0, view: (nucleus.CenterX, nucleus.CenterY, nucleus.Scale, worstCap));
                                worstFloor = stats.ShallowBudget.FloorOf(ShallowKey(variant, schedule));   // the periodicity-off shader's
                            }
                            finally { GpuPeriodicity.Reset(); }
                            // (The periodicity-off shader is its own key: it calibrated for this frame.)
                            double perBudgetMs = worst.DispatchMs * worst.Budget / ((double)bw * bh * worstCap);
                            bool atFloor = worst.Budget <= worstFloor;
                            double limit = atFloor ? 1.25 * ShallowBandBudget.MaxFloorBandMs : 2 * stats.ShallowBudget.TargetMs;
                            bool inSet = worst.It.All(i => i == worstCap);
                            Console.WriteLine($"  {label,-36} {bw}x{bh}: worst case cap {worstCap}: {worst.Bands} band(s) at {worst.Budget:0.00e0}" +
                                              $"{(atFloor ? " (the floor)" : "")}, GPU {worst.DispatchMs:F1} ms, a budget's worth {perBudgetMs:F1} ms (limit {limit:F0})");
                            if (!inSet || !(perBudgetMs <= limit))
                            {
                                Console.Error.WriteLine($"  FAIL {label} worst case: {(inSet ? $"a budget's worth took {perBudgetMs:F1} ms" : "not every pixel ran to the cap")}");
                                failures++;
                            }
                        }
                        stats.ShallowBudget.Reset();
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"  FAIL {label}: {ex.GetType().Name}: {ex.Message}");
                        failures++;
                        if (ex.Message.Contains("removed", StringComparison.OrdinalIgnoreCase)
                            || ex.Message.Contains("DEVICE_LOST", StringComparison.OrdinalIgnoreCase))
                            return failures;   // nothing more runs on a lost device
                    }
                }
            k.SetPalette(null);
            return failures;

            // The shader key the kernel learns the 1080p frame under (periodicity at its default).
            long ShallowKey(Variant variant, int schedule)
            {
                // MandelbrotKernelSource.VariantKey (linked into both backends: called through src).
                int v = (int)src.GetMethod("VariantKey")!.Invoke(null, new object[] { (int)FractalKind.Mandelbrot, GpuPeriodicity.Mode })!;
                string? theme = variant switch { Variant.Colour => colour.PaletteId, Variant.Orbit => orbit.PaletteId, _ => null };
                return ShallowBandBudget.Key(v, theme, variant == Variant.Orbit, schedule == GpuWavefront.On);
            }
        }

        private sealed class Frame
        {
            public readonly int[] It; public readonly float[] Sm, Zr, Zi, Dr, Di, Trap; public readonly uint[] Col;
            public double Ms, DispatchMs; public int Bands, Packets; public long Budget, Steps; public bool Calibrated;

            public Frame(int n)
            {
                It = new int[n]; Sm = new float[n]; Zr = new float[n]; Zi = new float[n]; Dr = new float[n]; Di = new float[n];
                Trap = new float[n]; Col = new uint[n];
            }

            public string? FirstDifference(Frame o, int w)
            {
                for (int i = 0; i < It.Length; i++)
                {
                    if (It[i] != o.It[i] || Col[i] != o.Col[i] || Bits(Sm[i]) != Bits(o.Sm[i]) || Bits(Zr[i]) != Bits(o.Zr[i])
                        || Bits(Zi[i]) != Bits(o.Zi[i]) || Bits(Dr[i]) != Bits(o.Dr[i]) || Bits(Di[i]) != Bits(o.Di[i])
                        || Bits(Trap[i]) != Bits(o.Trap[i]))
                        return $"pixel ({i % w}, {i / w})";
                }
                return null;
            }

            private static int Bits(float f) => BitConverter.SingleToInt32Bits(f);
        }
    }
}
