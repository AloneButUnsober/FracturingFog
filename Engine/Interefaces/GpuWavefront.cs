// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Engine/Interefaces/GpuWavefront.cs
//
// #1340 — the "wavefront" (persistent-thread) schedule of the GPU iteration
// kernels (MandelbrotKernelSource: the shallow escape-time HlslEntry and the
// deep-zoom CSPerturb / CSPerturbSA; D3D11 + Vulkan).
//
// One thread per pixel, a warp / wave runs until its slowest pixel finishes: a
// warp mixing 50-step and 50 000-step pixels idles most of its lanes. Under the
// wavefront schedule a fixed number of threads pull pixels from a global atomic
// counter (in 8×8-tile order, so a warp's lanes stay neighbours) and iterate them
// 32 steps at a time; a lane whose pixel finished takes the next one at the next
// chunk, so lanes stay busy while pixels are left. No per-pixel state leaves the
// registers, and both schedules are one compiled shader (a cbuffer flag), so each
// pixel runs the same instructions and every output is bit-identical.
//
// Shallow kernel: on by default. On a GT 710 at 1080p it was never slower (whole
// set at 512 iterations 1.1×) and 1.2–3.4× faster on views mixing fast and slow
// pixels (seahorse valley 1.5–1.7×, elephant valley 1.6× / 3.4× with the
// periodicity check, minibrot 1.9×, Phoenix 1.8×).
//
// #2295 — the shallow schedule per device. Measured again in 2026-12 (D3D11, 1080p,
// --gpuwavefrontprobe), the GT 710 ran the wavefront 0.81–1.93×: since #1481 its TDR
// bands split a frame into dispatches of a few hundred thousand pixels, and 2^18
// threads left each thread about two of them, so most threads launched, found the
// counter spent and exited, band after band. With 2048–16384 threads it runs
// 0.91–1.99× (seahorse 1.50–1.75×, minibrot with the periodicity check 1.98×). The
// one loss left is a light frame: the rabbit Julia with the periodicity check, 21.0 →
// 23.1 ms, where most pixels stop within a few chunks and a refilling lane runs the
// per-pixel set-up on its own. Claiming one pixel per atomic is not the cost: claiming
// 4 or 16 at once was slower (a warp's lanes then hold pixels far apart). On an RTX
// 5080, in one band (#2296), it ran 0.85–1.50×, its losses on frames of 0.1–2 ms.
// So, unless overridden, each backend tunes the shallow schedule once per device +
// driver + kernel source (ResolveShallow): one thread per pixel, and the wavefront at
// each of ShallowCandidates threads, timed on a representative frame (the seahorse
// valley at 1080p and 1000 iterations, through the kernel's own entry point and
// bands). The built-in 2^18 stays unless another beats it by GpuGroupShapes.MinGain.
// The winner (a thread count; 0 = one thread per pixel) is stored with the group
// shapes (ShaderCache/gpu-group-shapes.json, slot "sp-wavefront"), so the one-time
// pause is paid once per machine. FF_GPU_WAVEFRONT_TUNE=0 keeps the untuned 2^18;
// FF_GPU_WAVEFRONT_THREADS, or a Mode / Threads set on the thread, skips the tuning.
// Picks (2026-12): GT 710 D3D11 8192, Vulkan 32768 threads (probe views 0.91–1.98×);
// RTX 5080 131072 on both (D3D11 probe views 0.86–1.52×: the losses are frames of
// about 0.1 ms — whole set 0.86×, rabbit with the periodicity check 0.92× — and 2% or
// less elsewhere). On a device that fast the representative frame takes 0.2–0.5 ms, so
// near-equal candidates may swap between machines (5080 Vulkan: 131072 0.29 ms, one
// thread per pixel 0.31 ms).
//
// Deep kernels: a refill there re-runs the per-pixel set-up (the SA skip search),
// lane by lane, so a frame whose warps are already balanced runs up to ~15%
// slower, while a boundary-heavy one gains (the "Marina" preset 1.7×). The gain
// is bounded by the warp waste of the frame — Σ over 8×8 tiles of 64 · max
// iteration / Σ iterations (WarpWaste) — which was ≤ 1.17 on every view that lost
// and 1.94 on Marina. So by default (Auto) the calculator measures it on each GPU
// deep frame and runs the next one in the wavefront schedule when it is at least
// PerturbWasteThreshold; the first frame of a session runs one thread per pixel.
//
// #1386 — a first frame can be seeded from a lower-resolution frame of the same
// view: the ¼ / ½ drag previews of the progressive ladder (the host hands their
// estimate to the full-resolution calculator, free), or, opt-in
// (FF_GPU_WAVEFRONT_SEED=1), a ¼-resolution seed dispatch the calculator runs
// itself when it has no hint for a nearby view (first frame, a jump, a batch
// still). A low-resolution frame's own warp waste overstates the full frame's
// (each 8×8 tile covers 4–64× the area: Deep Mini 1.14 full, 1.41 at ¼), and
// measured with tiles of the full frame's footprint (8/k) it understates it
// (subsampled tiles); EstimateFullWaste takes the geometric mean of the two,
// which tracked the full frame on every shipped deep preset (GT 710, 1080p:
// Marina 2.14 full → 1.73 at ¼ / 1.93 at ½; Deep Mini 1.14 → 1.23 / 1.17;
// Rosette 1.13 → 1.12 / 1.11; the rest ≈ 1.0), so the same threshold applies.
// The seed dispatch costs 6–15% of a deep frame and pays back only on
// boundary-heavy views (Marina 14.1 → ~8.5 s), hence opt-in.
//
// FF_GPU_WAVEFRONT=0 turns both off; FF_GPU_WAVEFRONT_PERTURB=0 / 1 forces the
// deep kernels off / on (default auto). Both kernel assemblies link their own
// MandelbrotKernelSource, so the knobs live here, in Engine, which both
// reference (like GpuPeriodicity).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace FracturingFog.Rendering
{
    /// <summary>#1340 — schedule of the GPU iteration kernels.</summary>
    public static class GpuWavefront
    {
        /// <summary>One thread per pixel (the pre-#1340 schedule).</summary>
        public const int Off = 0;
        /// <summary>Persistent threads pulling pixels from a counter.</summary>
        public const int On = 1;
        /// <summary>Deep kernels only: on when the previous frame's
        /// <see cref="WarpWaste"/> reached <see cref="PerturbWasteThreshold"/>.</summary>
        public const int Auto = 2;

        /// <summary>Process default of <see cref="Mode"/>: <see cref="On"/>, or
        /// <see cref="Off"/> when <c>FF_GPU_WAVEFRONT=0</c>.</summary>
        public static readonly int Default =
            Environment.GetEnvironmentVariable("FF_GPU_WAVEFRONT") == "0" ? Off : On;

        /// <summary>Process default of <see cref="PerturbMode"/>: <see cref="Auto"/>,
        /// or <c>FF_GPU_WAVEFRONT_PERTURB</c> = 0 / 1.</summary>
        public static readonly int PerturbDefault = Environment.GetEnvironmentVariable("FF_GPU_WAVEFRONT_PERTURB") switch
        {
            "0" => Off,
            "1" => On,
            _ => Auto,
        };

        /// <summary>The built-in thread count, 2^18: enough to fill a large GPU (128 SMs ×
        /// 2048 resident threads). #2295 — the incumbent of the shallow tuning; a GT 710
        /// in #1481's bands runs its light frames 3–12% faster with 2048–16384.</summary>
        public const int BuiltInThreads = 1 << 18;

        private static readonly int s_envThreads =
            int.TryParse(Environment.GetEnvironmentVariable("FF_GPU_WAVEFRONT_THREADS"), out int t) && t > 0 ? t : 0;

        /// <summary>Process default thread count: <see cref="BuiltInThreads"/>, or
        /// <c>FF_GPU_WAVEFRONT_THREADS</c>.</summary>
        public static readonly int DefaultThreads = s_envThreads > 0 ? s_envThreads : BuiltInThreads;

        /// <summary>Deep kernels: pixels per thread of a band's dispatch. A band holds
        /// few pixels (the TDR budget, as few as 8 rows), so threads = pixels would
        /// leave no lane a second pixel to refill with. On a GT 710 1 to 8 time alike.</summary>
        public const int PerturbPixelsPerThread = 4;

        /// <summary>Deep kernels, <see cref="Auto"/>: the <see cref="WarpWaste"/> from
        /// which the next frame runs the wavefront schedule.</summary>
        public const double PerturbWasteThreshold = 1.4;

        /// <summary>#1386 — process default of <see cref="Seed"/>: off, or on with
        /// <c>FF_GPU_WAVEFRONT_SEED=1</c>.</summary>
        public static readonly bool SeedDefault = Environment.GetEnvironmentVariable("FF_GPU_WAVEFRONT_SEED") == "1";

        /// <summary>#1386 — the seed dispatch runs at 1/<see cref="SeedDivisor"/> of
        /// the frame's resolution per axis.</summary>
        public const int SeedDivisor = 4;

        /// <summary>#1386 — the full frame's <see cref="WarpWaste"/> estimated from a
        /// frame of the same view at 1/<paramref name="divisor"/> of its resolution per
        /// axis: the geometric mean of the low frame's waste over 8×8 tiles (an
        /// overestimate) and over tiles of the full frame's footprint, 8/divisor (an
        /// underestimate). A divisor ≤ 1 is the frame itself.</summary>
        public static double EstimateFullWaste(ReadOnlySpan<int> iter, int width, int height, double divisor)
        {
            double over = WarpWaste(iter, width, height, 8);
            if (!(divisor > 1)) return over;
            int tile = Math.Clamp((int)Math.Round(8 / divisor), 1, 8);
            return Math.Sqrt(over * WarpWaste(iter, width, height, tile));
        }

        // Thread-static like the other GPU test knobs, so a test (or a calculator's
        // hint) cannot leak into parallel work. 0 = no override; else value + 1.
        [ThreadStatic] private static int t_override;
        [ThreadStatic] private static int t_perturbOverride;
        [ThreadStatic] private static int t_threads;
        [ThreadStatic] private static bool t_perturbHint;
        [ThreadStatic] private static int t_seed;   // 0 = no override, 1 = off, 2 = on
        [ThreadStatic] private static int t_tune;   // 0 = no override, 1 = off, 2 = on

        /// <summary>Shallow kernel (and master switch): the schedule the next dispatch
        /// on this thread uses. <see cref="Off"/> also turns the deep kernels off.</summary>
        public static int Mode
        {
            get => t_override != 0 ? t_override - 1 : Default;
            set => t_override = Math.Clamp(value, Off, On) + 1;
        }

        /// <summary>Deep kernels: <see cref="Off"/>, <see cref="On"/> or <see cref="Auto"/>.</summary>
        public static int PerturbMode
        {
            get => t_perturbOverride != 0 ? t_perturbOverride - 1 : PerturbDefault;
            set => t_perturbOverride = Math.Clamp(value, Off, Auto) + 1;
        }

        /// <summary>Deep kernels, <see cref="Auto"/>: set by the calculator around a
        /// dispatch (the previous frame's warp waste reached the threshold).</summary>
        public static bool PerturbHint
        {
            get => t_perturbHint;
            set => t_perturbHint = value;
        }

        /// <summary>#1386 — deep kernels, <see cref="Auto"/>: whether a calculator with no
        /// hint for a nearby view runs the ¼-resolution seed dispatch first.</summary>
        public static bool Seed
        {
            get => t_seed != 0 ? t_seed == 2 : SeedDefault;
            set => t_seed = value ? 2 : 1;
        }

        /// <summary>Whether the next deep dispatch on this thread runs the wavefront schedule.</summary>
        public static bool UsePerturb => Mode == On && PerturbMode switch
        {
            On => true,
            Auto => t_perturbHint,
            _ => false,
        };

        /// <summary>Threads a shallow wavefront dispatch on this thread launches (at
        /// most the pixel count).</summary>
        public static int Threads
        {
            get => t_threads > 0 ? t_threads : DefaultThreads;
            set => t_threads = Math.Max(0, value);
        }

        /// <summary>Thread groups of a shallow wavefront dispatch over
        /// <paramref name="pixels"/> pixels, <paramref name="groupThreads"/> threads
        /// each (a 1D grid).</summary>
        public static uint Groups(long pixels, int groupThreads)
            => GroupsFor(Math.Min(pixels, Threads), groupThreads);

        /// <summary>#2295 — thread groups of a shallow wavefront dispatch of
        /// <paramref name="threads"/> threads (the device's tuned count) over
        /// <paramref name="pixels"/> pixels.</summary>
        public static uint Groups(long pixels, int groupThreads, int threads)
            => GroupsFor(Math.Min(pixels, Math.Max(1, threads)), groupThreads);

        /// <summary>Thread groups of a deep wavefront dispatch over a band of
        /// <paramref name="pixels"/> pixels (<see cref="PerturbPixelsPerThread"/>).</summary>
        public static uint PerturbGroups(long pixels, int groupThreads)
            => GroupsFor(Math.Min((pixels + PerturbPixelsPerThread - 1) / PerturbPixelsPerThread, Threads), groupThreads);

        private static uint GroupsFor(long threads, int groupThreads)
            => (uint)Math.Clamp((threads + groupThreads - 1) / groupThreads, 1, 65535);

        /// <summary>The frame's warp waste: Σ over 8×8 tiles of (pixels · the tile's
        /// largest iteration) / Σ iterations. 1 = every 8×8 group's pixels take the
        /// same steps; one thread per pixel spends this many times the steps the
        /// pixels need (a group runs as long as its slowest pixel), which bounds what
        /// the wavefront schedule can win. 1 for an empty or all-zero frame.</summary>
        public static double WarpWaste(ReadOnlySpan<int> iter, int width, int height) => WarpWaste(iter, width, height, 8);

        /// <summary>#1386 — <see cref="WarpWaste(ReadOnlySpan{int},int,int)"/> over
        /// <paramref name="tile"/>×<paramref name="tile"/> tiles: a frame at 1/k of the
        /// resolution, measured with 8/k tiles, covers the same footprint per tile as
        /// the full frame's 8×8 groups.</summary>
        public static double WarpWaste(ReadOnlySpan<int> iter, int width, int height, int tile)
        {
            if (width <= 0 || height <= 0 || iter.Length < width * height || tile < 1) return 1.0;
            double busy = 0, need = 0;
            for (int ty = 0; ty < height; ty += tile)
            {
                int y1 = Math.Min(height, ty + tile);
                for (int tx = 0; tx < width; tx += tile)
                {
                    int x1 = Math.Min(width, tx + tile), max = 0;
                    long sum = 0;
                    for (int y = ty; y < y1; y++)
                    {
                        var row = iter.Slice(y * width + tx, x1 - tx);
                        foreach (int v in row) { int it = Math.Max(v, 0); sum += it; if (it > max) max = it; }
                    }
                    busy += (double)max * (y1 - ty) * (x1 - tx);
                    need += sum;
                }
            }
            return need > 0 ? busy / need : 1.0;
        }

        /// <summary>Drop this thread's overrides and hint (back to the defaults).</summary>
        public static void Reset() { t_override = 0; t_perturbOverride = 0; t_threads = 0; t_perturbHint = false; t_seed = 0; t_tune = 0; }

        // ── #2295: the shallow schedule per device ───────────────────────────

        /// <summary>The store slot of the shallow schedule (with the group shapes).</summary>
        public const string ShallowSlot = "sp-wavefront";

        /// <summary>What the shallow tuning times: the built-in thread count first (it
        /// stays unless another beats it by <see cref="GpuGroupShapes.MinGain"/>), one
        /// thread per pixel (0), then thread counts from a GT 710's 2048 resident threads
        /// to half the built-in.</summary>
        public static readonly IReadOnlyList<int> ShallowCandidates = [BuiltInThreads, 0, 1 << 11, 1 << 13, 1 << 15, 1 << 17];

        /// <summary>Process default of <see cref="Tune"/>: on, or off with
        /// <c>FF_GPU_WAVEFRONT_TUNE=0</c> (the untuned built-in count).</summary>
        public static readonly bool TuneDefault = Environment.GetEnvironmentVariable("FF_GPU_WAVEFRONT_TUNE") != "0";

        /// <summary>Whether the shallow schedule may be tuned per device on this thread.</summary>
        public static bool Tune
        {
            get => t_tune != 0 ? t_tune == 2 : TuneDefault;
            set => t_tune = value ? 2 : 1;
        }

        /// <summary>Whether the next shallow dispatch on this thread runs the device's
        /// tuned schedule: tuning on, no Mode or Threads set on the thread, the wavefront
        /// not turned off (FF_GPU_WAVEFRONT=0) and no FF_GPU_WAVEFRONT_THREADS.</summary>
        public static bool ShallowTuned => Tune && t_override == 0 && t_threads == 0 && Default == On && s_envThreads == 0;

        /// <summary>The threads of the next shallow dispatch on this thread, 0 = one thread
        /// per pixel: the device's <paramref name="tuned"/> count when <see cref="ShallowTuned"/>,
        /// else <see cref="Threads"/> when <see cref="Mode"/> is on.</summary>
        public static int ShallowThreads(int tuned) => ShallowTuned ? tuned : Mode == On ? Threads : 0;

        /// <summary>Sets <see cref="Mode"/> (and <see cref="Threads"/>) on this thread until
        /// disposed, then puts back what was there. A default instance does nothing.</summary>
        public readonly struct ScheduleOverride : IDisposable
        {
            private readonly int _mode, _threads;
            private readonly bool _active;
            internal ScheduleOverride(int mode, int threads) { _mode = mode; _threads = threads; _active = true; }
            public void Dispose() { if (_active) { t_override = _mode; t_threads = _threads; } }
        }

        /// <summary>Run this thread's next dispatches in <paramref name="mode"/> (its
        /// <see cref="Threads"/> as they are) until the result is disposed.</summary>
        public static ScheduleOverride Override(int mode)
        {
            var saved = new ScheduleOverride(t_override, t_threads);
            Mode = mode;
            return saved;
        }

        /// <summary>Run this thread's next dispatches in <paramref name="mode"/> with
        /// <paramref name="threads"/> threads (0 = the default count) until the result is disposed.</summary>
        public static ScheduleOverride Override(int mode, int threads)
        {
            var saved = new ScheduleOverride(t_override, t_threads);
            Mode = mode;
            Threads = threads;
            return saved;
        }

        /// <summary>The host buffers of the representative frame (allocated once per tuning).</summary>
        public sealed class ShallowTuneFrame
        {
            public readonly int[] It = new int[ShallowTuneWidth * ShallowTuneHeight];
            public readonly float[] Sm = new float[ShallowTuneWidth * ShallowTuneHeight];
            public readonly float[] Zr = new float[ShallowTuneWidth * ShallowTuneHeight];
            public readonly float[] Zi = new float[ShallowTuneWidth * ShallowTuneHeight];
            public readonly float[] Dr = new float[ShallowTuneWidth * ShallowTuneHeight];
            public readonly float[] Di = new float[ShallowTuneWidth * ShallowTuneHeight];
        }

        /// <summary>The representative frame: the seahorse valley (the group shapes' view,
        /// 0.004 wide) at 1920×1080 and 1000 iterations. Big enough for 2^18 threads to
        /// get several pixels each; boundary-heavy, so a warp mixes fast and slow pixels.</summary>
        public const int ShallowTuneWidth = 1920, ShallowTuneHeight = 1080, ShallowTuneMaxIter = 1000;
        private const double TuneRe = -0.743643887037151, TuneIm = 0.13182590420533, TuneSpan = 0.004;

        /// <summary>Run the representative frame on <paramref name="kernel"/> with
        /// <paramref name="threads"/> threads (0 = one thread per pixel) and return its GPU
        /// dispatch time (every band), or the host's when the device has no timestamps.</summary>
        public static double RepresentativeShallow(IGpuKernel kernel, int threads, ShallowTuneFrame f)
        {
            using (Override(threads > 0 ? On : Off, threads))
                kernel.Run(ShallowTuneWidth, ShallowTuneHeight, TuneRe, TuneIm, TuneSpan / ShallowTuneWidth,
                    ShallowTuneMaxIter, 4.0, f.It, f.Sm, f.Zr, f.Zi, f.Dr, f.Di);
            return kernel.LastGpuStageTimes is { DispatchMs: > 0 } g ? g.DispatchMs : kernel.LastDispatchMs;
        }

        /// <summary>A candidate's best time in <see cref="ResolveShallow"/>.</summary>
        public readonly record struct ShallowTiming(int Threads, double BestMs)
        {
            public override string ToString() => $"{(Threads == 0 ? "per-pixel" : Threads.ToString(CultureInfo.InvariantCulture))} {BestMs:F2} ms";
        }

        /// <summary>Time every candidate (a warm-up, then <see cref="GpuGroupShapes.Reps"/>
        /// runs, the best kept) and return the fastest: the first unless another beats it by
        /// <see cref="GpuGroupShapes.MinGain"/>. A candidate whose measurement throws or is
        /// not a positive number is left out; <c>Measured</c> is false when every one was.</summary>
        public static (int Winner, bool Measured) PickFastestShallow(IReadOnlyList<int> candidates,
            Func<int, double> measureMs, List<ShallowTiming>? timings = null)
        {
            if (candidates.Count == 0) throw new ArgumentException("no candidates", nameof(candidates));
            double first = double.NaN, bestMs = double.PositiveInfinity;
            int best = candidates[0];
            bool any = false;
            for (int c = 0; c < candidates.Count; c++)
            {
                double ms = double.PositiveInfinity;
                try
                {
                    measureMs(candidates[c]);   // warm-up (compile, allocation, the budget's calibration)
                    for (int r = 0; r < GpuGroupShapes.Reps; r++)
                    {
                        double t = measureMs(candidates[c]);
                        if (t > 0 && double.IsFinite(t)) ms = Math.Min(ms, t);
                    }
                }
                catch (ObjectDisposedException) { throw; }
                catch { ms = double.PositiveInfinity; }
                if (!double.IsFinite(ms)) continue;
                any = true;
                timings?.Add(new ShallowTiming(candidates[c], ms));
                if (c == 0) first = ms;
                if (ms < bestMs) { bestMs = ms; best = candidates[c]; }
            }
            if (double.IsFinite(first) && best != candidates[0] && bestMs > first * (1 - GpuGroupShapes.MinGain))
                best = candidates[0];
            return (best, any);
        }

        private static int s_shallowTunings;

        /// <summary>How many shallow tunings this process has run (tests: a stored winner is reused).</summary>
        public static int ShallowTuningRuns => System.Threading.Volatile.Read(ref s_shallowTunings);

        /// <summary>The last shallow tuning this process ran (probes / logs).</summary>
        public static (string Key, int Winner, IReadOnlyList<ShallowTiming> Timings)? LastShallowTuning { get; private set; }

        /// <summary>The device's shallow schedule (threads, 0 = one thread per pixel): the
        /// stored winner, else a fresh tuning over <see cref="ShallowCandidates"/>, stored.
        /// When no candidate could be measured the built-in count is returned and nothing is
        /// stored, so the next process tries again.</summary>
        public static int ResolveShallow(string deviceKey, string sourceHash, Func<int, double> measureMs)
        {
            string key = GpuGroupShapes.Key(deviceKey, ShallowSlot, sourceHash);
            if (int.TryParse(GpuGroupShapes.StoredValue(key), NumberStyles.None, CultureInfo.InvariantCulture, out int stored)
                && Contains(ShallowCandidates, stored))
                return stored;
            var timings = new List<ShallowTiming>();
            long t0 = Stopwatch.GetTimestamp();
            var (winner, measured) = PickFastestShallow(ShallowCandidates, measureMs, timings);
            System.Threading.Interlocked.Increment(ref s_shallowTunings);
            LastShallowTuning = (key, winner, timings);
            Debug.WriteLine($"[GpuWavefront] {key}: {(winner == 0 ? "per-pixel" : winner)} in " +
                            $"{Stopwatch.GetElapsedTime(t0).TotalMilliseconds:F0} ms ({string.Join(", ", timings)})");
            if (measured) GpuGroupShapes.StoreValue(key, winner.ToString(CultureInfo.InvariantCulture));
            return winner;
        }

        /// <summary>Test / probe hook: forget the stored shallow schedule of
        /// <paramref name="deviceKey"/> (every kernel source), so its next kernel tunes again.</summary>
        public static void ForgetShallow(string deviceKey)
        {
            string prefix = GpuGroupShapes.Key(deviceKey, ShallowSlot, "");
            GpuGroupShapes.RemoveValues(k => k.StartsWith(prefix, StringComparison.Ordinal));
        }

        private static bool Contains(IReadOnlyList<int> list, int v)
        {
            foreach (int c in list) if (c == v) return true;
            return false;
        }
    }
}
