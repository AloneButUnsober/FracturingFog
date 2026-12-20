// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Engine/Interefaces/ShallowBandBudget.cs
//
// #2296 — the TDR band budget of the shallow escape-time kernels, learned per
// device (one instance per GPU kernel object) and per shader from measured
// throughput.
//
// #1481 split every shallow frame into row bands of at most
// MandelbrotKernelSource.ShallowDispatchIterBudget (1e9) iteration-pixels
// (rows · width · cap), each its own GPU packet, so a GT 710 never runs one
// packet past the ~2 s OS watchdog. On an RTX 5080 those bands hold fewer
// threads than the GPU runs at once. Each band then takes as long as its
// slowest pixel, the bands run one after another, and the frame costs
// bands × that latency instead of its work: 1.4-13.6x slower than one band.
//
// The kernels now count the steps they ran (gWork's first slots). With the
// frame's GPU dispatch time that gives the throughput T the device reached,
// steps per second. T is a lower bound of what the device can do on that
// shader: a band where every pixel runs to the cap is the cheapest work per
// step there is (no divergence, no per-pixel overhead counted as work). So a
// band of TargetBandMs · T iteration-pixels takes at most about TargetBandMs,
// even if all of its pixels run to the cap.
//
// The budget never drops below the #1481 constant (the GT 710 sits at it:
// its learned budget comes out below it), grows by at most MaxGrowth per
// observed frame, and follows the best throughput seen for the shader (a
// small preview frame is latency-bound and measures a low T; it must not
// shrink the main frame's bands).
//
// Counting costs a GT 710 about 4 % of a frame (an atomic add per pixel), so
// the kernels count only on sample frames: the first SettleFrames of a shader
// (the budget climbs to a fast GPU's in about four), then every SampleEvery-th.
//
// Calibration (#2296 follow-up). A frame's own throughput only finds the budget
// when the frame is interior-heavy. On an RTX 5080 a deep-cap exterior view
// (S1340's Elephant valley: 3072x1728, cap 20 000, exterior pixels 64 steps on
// average but up to 18 732) stays latency-bound in its bands: each band takes as
// long as its slowest warp, so steps / time comes out near the budget the band
// was cut with and the budget barely grows (63 ms in 106 bands; 3.0 ms in one).
// So before the first frame of a shader that needs more than one band, the
// kernel runs a short synthetic frame of the same shader with the periodicity
// check off (its per-step cost is the same, one compare per 32-step block),
// every pixel interior (CalibrationView), so every pixel runs to the cap: the
// worst case per pixel at full occupancy. Its counted steps / time is the rate
// the budget needs: a band of TargetBandMs · rate iteration-pixels takes about
// TargetBandMs even if all of its pixels run to the cap, because no warp of a
// real band runs longer than a warp of the synthetic one. The ramp starts small
// (CalibrationStartWork over CalibrationMinPixels) and grows the rows, then the
// cap, until a dispatch takes CalibrationMs, each step aimed at
// CalibrationStepMs from the last one's wall time (the time is affine in rows
// and cap, so the aim is an upper bound): no calibration dispatch comes near
// the watchdog. The rate is taken at a cap of CalibrationMinFinalCap or more,
// where a pixel's fixed cost is a small share (at cap 16 a GT 710 read 2.1e9
// steps/s for 8.6e9). On the GT 710 the calibrated rates match the worst-case
// frames within 3 % (--gpubandprobe shallow). A GT 710 calibrates below the floor, which then
// holds, except where a floor band of the shader could pass MaxFloorBandMs (its
// orbit colour kernel): there the shader's floor drops to match. So any frame
// over CalibrateAboveWork calibrates its shader once, banded or not.
//
// #2302 — the target per device. A band waits for its slowest pixel before the
// next one starts, so a big frame at a high cap pays one pixel's whole run per band
// even when its real work is small: on an RTX 5080 the cap-100k whole set at
// 3072x2304 ran 39.8 ms in 6 bands against 11.8 ms in one (D3D11; Vulkan 45.1 against
// 12.8). On that card the bands ran one after another on both backends, and why is
// not established: no Microsoft page read says that D3D11 orders dispatches that
// write the same UAV, and the Vulkan band loop puts no barrier between bands (one
// submission each), while submission order alone defines no execution dependency
// (Vulkan specification, "Synchronization and Cache Control"). The bands exist for
// the watchdog, and Windows starts a TDR when the GPU can neither finish nor preempt
// its current task within the timeout (2 s by default; Microsoft Learn, "WDDM
// Support for Timeout Detection and Recovery"). A device whose compute work the OS
// can preempt at an instruction boundary
// (DXGI_ADAPTER_DESC2.ComputePreemptionGranularity =
// DXGI_COMPUTE_PREEMPTION_INSTRUCTION_BOUNDARY) can be preempted part-way through a
// band, persistent wavefront threads included, so there the target is
// PreemptibleTargetBandMs: still half the timeout, in case the preemption does not
// happen. Coarser granularities (DMA buffer, dispatch, thread group, thread) wait
// for running work to end, and a wavefront thread group runs for its whole band, so
// those devices, and those whose granularity is unknown, keep TargetBandMs. The
// D3D11 kernel reads its adapter's granularity; the Vulkan kernel matches its
// device to the DXGI adapter by LUID (VkPhysicalDeviceIDProperties.deviceLUID)
// through PreemptionForLuid, set by the Windows build. FF_SHALLOW_BAND_MS sets the
// target on every device (MinTargetBandMs..MaxTargetBandMs). Sources (Microsoft Learn's
// TDR, GPU preemption and DXGI pages; the Vulkan reference page and specification):
// Docs/Resources-Bibliography.md#windows-tdr, #vulkan-physical-device-id and
// #vulkan-spec-synchronization. That a preemptible device needs no short bands is
// FF's inference from the TDR page. Spike result (2026-12-20): the RTX 5080 reports
// dispatch granularity and the GT 710 DMA buffer, so both keep 100 ms and the
// 5080's tails remain (its cap-100k frames +2 to +32 ms against one band; the whole
// set 3.3x on D3D11, 3.5x on Vulkan).
// Overlapping and resumable bands are parked in Docs/Technical/Idea-Parking-Lot.md.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace FracturingFog.Rendering
{
    public sealed class ShallowBandBudget
    {
        /// <summary>The worst-case band time aimed at, ms. The OS watchdog is about 2 s, so a
        /// clock drop or another program on the GPU leaves a wide margin.</summary>
        public const double TargetBandMs = 100;

        /// <summary>#2302 — the worst-case band time aimed at on a device whose compute work
        /// the OS can preempt at an instruction boundary: half the 2 s watchdog, so a band
        /// still ends inside it if the preemption does not happen.</summary>
        public const double PreemptibleTargetBandMs = 1000;

        /// <summary>#2302 — the range FF_SHALLOW_BAND_MS may set, ms.</summary>
        public const double MinTargetBandMs = 10, MaxTargetBandMs = 1500;

        /// <summary>#2302 — the switch that sets the target on every device (EnvVarCatalog).</summary>
        public const string TargetEnvName = "FF_SHALLOW_BAND_MS";

        /// <summary>#2302 — DXGI_COMPUTE_PREEMPTION_GRANULARITY's values (dxgi1_2.h), and
        /// <see cref="PreemptUnknown"/> where no adapter reported one.</summary>
        public const int PreemptUnknown = -1, PreemptDmaBuffer = 0, PreemptDispatch = 1,
            PreemptThreadGroup = 2, PreemptThread = 3, PreemptInstruction = 4;

        /// <summary>#2302 — the compute preemption granularity of the DXGI adapter with a
        /// LUID (<see cref="PreemptUnknown"/> when none matches). Set by the Windows build
        /// (D3DAdapters); the Vulkan kernel asks it with its device's LUID.</summary>
        public static Func<long, int>? PreemptionForLuid { get; set; }

        /// <summary>#2302 — <see cref="PreemptionForLuid"/> of <paramref name="luid"/>, or
        /// <see cref="PreemptUnknown"/> when it is unset or fails.</summary>
        public static int PreemptionOfLuid(long luid)
        {
            try { return PreemptionForLuid?.Invoke(luid) ?? PreemptUnknown; }
            catch (Exception) { return PreemptUnknown; }
        }

        /// <summary>#2302 — the band target for a device of compute preemption
        /// <paramref name="granularity"/>: FF_SHALLOW_BAND_MS when set (clamped), else
        /// <see cref="PreemptibleTargetBandMs"/> at an instruction boundary and
        /// <see cref="TargetBandMs"/> otherwise.</summary>
        public static double TargetFor(int granularity) => TargetFor(granularity, Environment.GetEnvironmentVariable(TargetEnvName));

        /// <summary>#2302 — <see cref="TargetFor(int)"/> with the switch's value given.</summary>
        public static double TargetFor(int granularity, string? setting)
        {
            if (!string.IsNullOrWhiteSpace(setting)
                && double.TryParse(setting, NumberStyles.Float, CultureInfo.InvariantCulture, out double ms) && double.IsFinite(ms))
                return Math.Clamp(ms, MinTargetBandMs, MaxTargetBandMs);
            return granularity == PreemptInstruction ? PreemptibleTargetBandMs : TargetBandMs;
        }

        /// <summary>#2302 — a granularity's name, for probes and logs.</summary>
        public static string PreemptionName(int granularity) => granularity switch
        {
            PreemptDmaBuffer => "DMA buffer",
            PreemptDispatch => "dispatch",
            PreemptThreadGroup => "thread group",
            PreemptThread => "thread",
            PreemptInstruction => "instruction",
            PreemptUnknown => "unknown",
            _ => $"unknown ({granularity})",
        };

        /// <summary>#2302 — this device's worst-case band time aimed at, ms
        /// (<see cref="TargetFor(int)"/>; the kernel sets it from its device).</summary>
        public double TargetMs { get; set; } = TargetBandMs;

        /// <summary>Most the budget grows per observed frame (it reaches a fast GPU's budget
        /// in a few frames, and one odd measurement can't jump it far).</summary>
        public const double MaxGrowth = 4;

        /// <summary>The floor: the fixed #1481 budget (MandelbrotKernelSource.ShallowDispatchIterBudget),
        /// validated on a GT 710 with the base kernel. A calibrated shader's floor is lower
        /// when a band of it could pass <see cref="MaxFloorBandMs"/> (a GT 710's orbit
        /// colour kernel calibrates at 6.6e8-9.7e8 steps/s: a floor band of it all at the
        /// cap would take 1.0-1.5 s, near the watchdog).</summary>
        public const long Floor = 1_000_000_000;

        /// <summary>The longest worst-case band a calibrated shader's floor allows, ms (a
        /// quarter of the Windows TDR watchdog's 2 s default: Microsoft Learn, "WDDM Support
        /// for Timeout Detection and Recovery (TDR)"; Docs/Resources-Bibliography.md#windows-tdr).</summary>
        public const double MaxFloorBandMs = 500;

        /// <summary>The lowest a calibrated floor goes.</summary>
        public const long MinFloor = Floor / 100;

        /// <summary>The ceiling (keeps rows · width · cap arithmetic and the kernels'
        /// step counters far from overflow).</summary>
        public const long Ceiling = 1_000_000_000_000;

        /// <summary>A frame's measurement is used only when its dispatches took at least this
        /// long (shorter ones are dominated by launch overhead and timer resolution).</summary>
        public const double MinMeasuredMs = 0.5;

        /// <summary>Frames of a shader counted in a row before sampling starts.</summary>
        public const int SettleFrames = 6;

        /// <summary>After settling, a shader is counted on one frame in this many.</summary>
        public const int SampleEvery = 8;

        /// <summary>A calibration dispatch long enough to time: the ramp stops at the first
        /// one that takes at least this long (ms).</summary>
        public const double CalibrationMs = 8;

        /// <summary>What each calibration step aims at (ms), from the last one's wall time.</summary>
        public const double CalibrationStepMs = 12;

        /// <summary>The first calibration dispatch's iteration-pixels, over
        /// <see cref="CalibrationMinPixels"/> (a GT 710 runs it in 4-50 ms, base to orbit
        /// colour kernel).</summary>
        public const long CalibrationStartWork = Floor / 32;

        /// <summary>A frame of more iteration-pixels than this calibrates its shader if it is
        /// not yet calibrated, even in one band: a heavy shader on a slow GPU can run a
        /// floor band past <see cref="MaxFloorBandMs"/>. (The group-shape tuning and #2294
        /// placement frames, 512x384 at 1000 iterations, stay under it.)</summary>
        public const long CalibrateAboveWork = Floor / 4;

        /// <summary>The smallest calibration cap, and its step: a pixel's steps are counted
        /// in units of 16 (MandelbrotKernelSource.ShallowWorkUnitShift).</summary>
        public const int CalibrationCapUnit = 16;

        /// <summary>The largest calibration cap.</summary>
        public const int CalibrationMaxCap = 1 << 24;

        /// <summary>The smallest cap a calibration's rate is taken at: below it a pixel's
        /// fixed cost (set-up, outputs, the counter's atomic) is a visible share of its
        /// steps and the rate comes out low (a GT 710's first dispatch, cap 16 over a
        /// 1080p frame, is already long enough: 2.1e9 steps/s against 8.6e9 at the cap).</summary>
        public const int CalibrationMinFinalCap = 1024;

        /// <summary>The fewest pixels a calibration dispatch shrinks to (to raise its cap on
        /// a slow GPU: one that runs cap 16 over a big frame in CalibrationMs fills with far
        /// fewer threads than this).</summary>
        public const long CalibrationMinPixels = 1 << 16;

        /// <summary>Most calibration dispatches per calibration.</summary>
        public const int CalibrationMaxDispatches = 8;

        /// <summary>Most pixels of a calibration frame (its rows are the frame's first ones).</summary>
        public const long CalibrationMaxPixels = 1 << 22;

        /// <summary>A frame this large fills any current GPU: a shader calibrated on one is
        /// not calibrated again. One calibrated on a smaller frame (lower occupancy, a lower
        /// rate) is calibrated again on a frame twice its size.</summary>
        public const long SaturatedPixels = 1 << 21;

        /// <summary>A shader whose calibration failed this many times keeps the frames' own
        /// measurements.</summary>
        public const int MaxCalibrationFailures = 2;

        private readonly object _lock = new();
        private readonly Dictionary<long, State> _byShader = new();

        private sealed class State
        {
            public long Budget = Floor;
            public long FloorBudget = Floor;   // lowered by a calibration (MaxFloorBandMs)
            public double CalibratedRate;      // the best calibration's rate, steps per second
            public double BestRate;
            public int Counted;      // frames observed
            public int SinceCount;   // frames since the last observed one
            public long CalibratedPixels;   // the largest calibration frame, 0 = none
            public int CalibrationFailures;
        }

        /// <summary>FF_SHALLOW_ADAPTIVE=0 keeps the fixed #1481 budget (and counts nothing).</summary>
        public static bool Enabled { get; set; } =
            Environment.GetEnvironmentVariable("FF_SHALLOW_ADAPTIVE") != "0";

        /// <summary>Tests and probes: true = every frame is a sample frame, false = none is,
        /// null = <see cref="SettleFrames"/> then one in <see cref="SampleEvery"/>.</summary>
        public bool? ForceSample { get; set; }

        /// <summary>The band budget (iteration-pixels per dispatch) for the shader
        /// <paramref name="shaderKey"/>.</summary>
        public long For(long shaderKey) => For(shaderKey, out _);

        /// <summary>The band budget for the shader <paramref name="shaderKey"/>, and whether
        /// this frame should count its steps (a sample frame). Each call is one frame: a
        /// sample frame that is not observed (its count could not be read) leaves the next
        /// frame a sample frame.</summary>
        public long For(long shaderKey, out bool count)
        {
            if (!Enabled) { count = false; return Floor; }
            lock (_lock)
            {
                var s = Get(shaderKey);
                s.SinceCount++;
                count = ForceSample ?? (s.Counted < SettleFrames || s.SinceCount >= SampleEvery);
                return s.Budget;
            }
        }

        private State Get(long shaderKey)
        {
            if (!_byShader.TryGetValue(shaderKey, out var s)) _byShader[shaderKey] = s = new State();
            return s;
        }

        /// <summary>A finished frame of the shader: <paramref name="steps"/> loop steps (the
        /// kernel's count, an underestimate) in <paramref name="dispatchMs"/> of GPU dispatch
        /// time (timestamps; null or non-positive when the device has none). Returns the
        /// budget for the next frame.</summary>
        public long Observe(long shaderKey, double steps, double? dispatchMs)
        {
            lock (_lock)
            {
                var s = Get(shaderKey);
                s.Counted++;
                s.SinceCount = 0;
                if (dispatchMs is double ms && ms >= MinMeasuredMs && steps > 0 && double.IsFinite(steps))
                {
                    double rate = steps / (ms / 1000.0);   // steps per second
                    if (rate > s.BestRate) s.BestRate = rate;
                    double want = s.BestRate * TargetMs / 1000.0;
                    double next = Math.Min(want, s.Budget * MaxGrowth);
                    s.Budget = (long)Math.Clamp(next, s.FloorBudget, Ceiling);
                }
                return Enabled ? s.Budget : Floor;
            }
        }

        // ── calibration ──────────────────────────────────────────────────────

        /// <summary>A calibration dispatch's result: the steps it counted, its GPU dispatch
        /// time (timestamps; null when the device has none) and its wall time from submit
        /// to the read of the count, ms.</summary>
        public readonly record struct CalibrationSample(double Steps, double? GpuMs, double WallMs);

        /// <summary>The synthetic view of a calibration frame: every pixel interior, none
        /// bulb-skipped. Mandelbrot: the period-3 minibrot's nucleus (superattracting; the
        /// cardioid / period-2 skip covers c = 0). The other kinds: c (Julia: z0, with c = 0)
        /// next to 0, where z falls to a fixed point; Phoenix's p = 0. Multibrot keeps its
        /// exponent (the cost per step). Scale: the pixel size.</summary>
        public readonly record struct CalibrationFrame(double CenterX, double CenterY, double Scale, float Param0, float Param1);

        /// <summary>The calibration view of fractal kind <paramref name="kind"/>
        /// (IGpuKernel.FractalKind values).</summary>
        public static CalibrationFrame CalibrationView(int kind, float param0)
            => kind == 0
                ? new CalibrationFrame(-1.7548776662466927, 0.0, 1e-9, 0f, 0f)
                : new CalibrationFrame(0.0, 0.0, 1e-9, kind == 4 ? param0 : 0f, 0f);

        /// <summary>Whether the next frame of the shader (<paramref name="width"/> x
        /// <paramref name="height"/>, cap <paramref name="maxIter"/>) should calibrate first:
        /// the shader has not been calibrated and the frame is over
        /// <see cref="CalibrateAboveWork"/>; or the frame needs more than one band at the
        /// current budget and the shader was calibrated only on a frame less than half this
        /// one's size that did not fill the GPU. A forced band height (FF_SHALLOW_BANDROWS)
        /// never calibrates.</summary>
        public bool WantsCalibration(long shaderKey, int width, int height, int maxIter, int bandRowsOverride = 0)
        {
            if (!Enabled || bandRowsOverride > 0 || width <= 0 || height <= 0) return false;
            long pixels = (long)width * height;
            lock (_lock)
            {
                var s = Get(shaderKey);
                double work = (double)pixels * Math.Max(1, maxIter);
                if (s.CalibrationFailures >= MaxCalibrationFailures) return false;
                if (s.CalibratedPixels == 0) return work > CalibrateAboveWork;
                return work > s.Budget && s.CalibratedPixels < SaturatedPixels
                    && Math.Min(pixels, CalibrationMaxPixels) >= 2 * s.CalibratedPixels;
            }
        }

        /// <summary>The rows of a calibration frame for a frame <paramref name="width"/> x
        /// <paramref name="height"/>: all of them, or the first ones up to
        /// <see cref="CalibrationMaxPixels"/>.</summary>
        public static int CalibrationRows(int width, int height)
            => (int)Math.Clamp(CalibrationMaxPixels / Math.Max(1, width), 1, Math.Max(1, height));

        /// <summary>The first calibration cap, for a first dispatch of <paramref name="pixels"/> pixels.</summary>
        public static int FirstCalibrationCap(long pixels)
            => RoundCap(CalibrationStartWork / (double)Math.Max(1, pixels));

        private static int RoundCap(double cap)
        {
            double c = Math.Clamp(cap, CalibrationCapUnit, CalibrationMaxCap);
            return (int)(Math.Floor(c / CalibrationCapUnit) * CalibrationCapUnit);
        }

        /// <summary>Calibrate the shader for frames <paramref name="width"/> pixels wide, up
        /// to <paramref name="rows"/> rows (<see cref="CalibrationRows"/>): run the ramp with
        /// <paramref name="dispatch"/> (one synthetic frame of the first <c>rows</c> rows at
        /// cap <c>cap</c>, see <see cref="CalibrationView"/>), then set the budget from the
        /// rate of the first dispatch that took <see cref="CalibrationMs"/>.
        /// <para>The first dispatch is <see cref="CalibrationStartWork"/> over
        /// <see cref="CalibrationMinPixels"/> (whatever a pixel's fixed cost, it is short).
        /// Each next one is aimed at <see cref="CalibrationStepMs"/> from the last one's wall
        /// time (x2 to x64; the time is affine in rows and cap, so the aim is an upper
        /// bound), growing the rows first (a fast GPU needs the whole frame's threads, and
        /// their waves, to fill), then the cap. One long enough below
        /// <see cref="CalibrationMinFinalCap"/> is run again on fewer rows at a higher cap,
        /// the same work, while it has rows to give.</para>
        /// <para>A dispatch that counted under half its pixels × cap (pixels escaped or were
        /// skipped: not the workload) or over it fails the calibration, as do a ramp that
        /// never got long enough and a dispatch that throws; the budget is then unchanged.
        /// Returns the budget.</para></summary>
        public long Calibrate(long shaderKey, int width, int rows, Func<int, int, CalibrationSample> dispatch)
        {
            if (!Enabled || width <= 0 || rows <= 0) return Current(shaderKey);
            int maxRows = rows;
            int minRows = (int)Math.Clamp((CalibrationMinPixels + width - 1) / width, 1, maxRows);
            rows = minRows;
            int cap = FirstCalibrationCap((long)width * rows);
            try
            {
                for (int i = 0; i < CalibrationMaxDispatches; i++)
                {
                    var r = dispatch(rows, cap);
                    double expected = (double)width * rows * cap;
                    if (!(r.Steps >= 0.5 * expected) || !(r.Steps <= 1.001 * expected))
                    {
                        System.Diagnostics.Debug.WriteLine($"[ShallowBandBudget] calibration counted {r.Steps:0} steps, expected {expected:0}");
                        break;
                    }
                    double wall = Math.Max(r.WallMs, 1e-3);
                    // GPU time when there is one; never under half the wall time (a bad stamp
                    // must not make the device look faster than the host saw it run).
                    double ms = Math.Max(r.GpuMs is double g && g > 0 ? g : wall, 0.5 * wall);
                    bool atMax = cap >= CalibrationMaxCap && rows >= maxRows;
                    if (ms >= CalibrationMs || (atMax && ms >= MinMeasuredMs))
                    {
                        int shrink = Math.Min(CalibrationMinFinalCap / cap, rows / minRows);
                        if (shrink < 2 || cap >= CalibrationMaxCap)
                            return Calibrated(shaderKey, (long)width * maxRows, r.Steps / (ms / 1000.0));
                        rows /= shrink;   // the same work: the time stays about the same
                        cap = RoundCap((double)cap * shrink);
                        continue;
                    }
                    if (atMax) break;
                    double grow = Math.Clamp(CalibrationStepMs / wall, 2, 64);
                    int nextRows = (int)Math.Min(maxRows, Math.Max(rows, Math.Floor(rows * grow)));
                    grow *= (double)rows / nextRows;   // what the rows did not take
                    rows = nextRows;
                    if (grow > 1.0001) cap = RoundCap(cap * grow);
                }
            }
            catch (Exception ex) when (ex is not ObjectDisposedException)
            {
                // The frame goes on with the budget it has (a calibration variant that did
                // not compile, a lost device: the frame's own path reports that).
                System.Diagnostics.Debug.WriteLine($"[ShallowBandBudget] calibration failed: {ex.Message}");
            }
            lock (_lock)
            {
                var s = Get(shaderKey);
                s.CalibrationFailures++;
                return s.Budget;
            }
        }

        /// <summary>A calibration's rate (steps per second) on a frame of
        /// <paramref name="pixels"/> pixels. The shader's floor becomes
        /// <see cref="MaxFloorBandMs"/> of the best calibrated rate (within
        /// [<see cref="MinFloor"/>, <see cref="Floor"/>]), and the budget goes straight to
        /// <see cref="TargetMs"/> of the best rate known, within [that floor,
        /// <see cref="Ceiling"/>] (no <see cref="MaxGrowth"/>: the rate is the worst case,
        /// measured; the budget drops when the new floor says a floor band was too long).
        /// Returns the budget.</summary>
        public long Calibrated(long shaderKey, long pixels, double rate)
        {
            lock (_lock)
            {
                var s = Get(shaderKey);
                s.CalibratedPixels = Math.Max(s.CalibratedPixels, pixels);
                if (double.IsFinite(rate) && rate > 0)
                {
                    s.CalibratedRate = Math.Max(s.CalibratedRate, rate);
                    s.BestRate = Math.Max(s.BestRate, rate);
                    s.FloorBudget = (long)Math.Clamp(s.CalibratedRate * MaxFloorBandMs / 1000.0, MinFloor, Floor);
                    s.Budget = (long)Math.Clamp(s.BestRate * TargetMs / 1000.0, s.FloorBudget, Ceiling);
                }
                return Enabled ? s.Budget : Floor;
            }
        }

        /// <summary>The shader's floor (<see cref="Floor"/>, or lower once calibrated).</summary>
        public long FloorOf(long shaderKey)
        {
            lock (_lock) return _byShader.TryGetValue(shaderKey, out var s) ? s.FloorBudget : Floor;
        }

        /// <summary>The shader's budget now, without counting a frame (<see cref="For(long, out bool)"/> counts one).</summary>
        public long Current(long shaderKey)
        {
            if (!Enabled) return Floor;
            lock (_lock) return _byShader.TryGetValue(shaderKey, out var s) ? s.Budget : Floor;
        }

        /// <summary>The pixels of the shader's largest calibration frame (0 = none).</summary>
        public long CalibratedPixels(long shaderKey)
        {
            lock (_lock) return _byShader.TryGetValue(shaderKey, out var s) ? s.CalibratedPixels : 0;
        }

        /// <summary>The best throughput measured for the shader, steps per second (0 = none).</summary>
        public double BestRate(long shaderKey)
        {
            lock (_lock) return _byShader.TryGetValue(shaderKey, out var s) ? s.BestRate : 0;
        }

        /// <summary>Forget every shader's measurements (device change, tests).</summary>
        public void Reset()
        {
            lock (_lock) _byShader.Clear();
        }

        /// <summary>The shader key of a shallow frame: the compiled variant (kind,
        /// periodicity) and what changes its cost per step: the colour theme compiled into
        /// it (null = none; an orbit theme's per-step code can cost many times the base
        /// loop's), the trap output, the wavefront schedule, and Multibrot's integer
        /// exponent (<paramref name="exponent"/>; 0 for the other kinds: z^d costs more
        /// per step as d grows).</summary>
        public static long Key(int variant, string? theme, bool trap, bool wavefront, int exponent = 0)
            => ((long)HashCode.Combine(variant, theme, trap, exponent) << 1) | (wavefront ? 1L : 0);
    }

    /// <summary>#2296 — a GPU kernel's shallow band state (probes, tests).</summary>
    public interface IShallowBandStats
    {
        /// <summary>The TDR row bands of the last shallow frame.</summary>
        int LastShallowBandCount { get; }

        /// <summary>The band budget (iteration-pixels per dispatch) the last shallow frame was split with.</summary>
        long LastShallowBandBudget { get; }

        /// <summary>The loop steps the last shallow frame counted, -1 when it was not a counted frame.</summary>
        long LastShallowSteps { get; }

        /// <summary>Whether the last shallow frame calibrated its shader first (ShallowBandBudget.Calibrate).</summary>
        bool LastShallowCalibrated { get; }

        /// <summary>The device's learned band budgets.</summary>
        ShallowBandBudget ShallowBudget { get; }

        /// <summary>#2302 — the device's compute preemption granularity
        /// (<see cref="ShallowBandBudget.PreemptInstruction"/> etc.), or
        /// <see cref="ShallowBandBudget.PreemptUnknown"/>.</summary>
        int ComputePreemption { get; }
    }
}
