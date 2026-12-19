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

using System;
using System.Collections.Generic;

namespace FracturingFog.Rendering
{
    public sealed class ShallowBandBudget
    {
        /// <summary>The worst-case band time aimed at, ms. The OS watchdog is about 2 s, so a
        /// clock drop or another program on the GPU leaves a wide margin.</summary>
        public const double TargetBandMs = 100;

        /// <summary>Most the budget grows per observed frame (it reaches a fast GPU's budget
        /// in a few frames, and one odd measurement can't jump it far).</summary>
        public const double MaxGrowth = 4;

        /// <summary>The floor: the fixed #1481 budget (MandelbrotKernelSource.ShallowDispatchIterBudget),
        /// validated on a GT 710.</summary>
        public const long Floor = 1_000_000_000;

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

        private readonly object _lock = new();
        private readonly Dictionary<long, State> _byShader = new();

        private sealed class State
        {
            public long Budget = Floor;
            public double BestRate;
            public int Counted;      // frames observed
            public int SinceCount;   // frames since the last observed one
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
                    double want = s.BestRate * TargetBandMs / 1000.0;
                    double next = Math.Min(want, s.Budget * MaxGrowth);
                    s.Budget = (long)Math.Clamp(next, Floor, Ceiling);
                }
                return Enabled ? s.Budget : Floor;
            }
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
        /// loop's), the trap output, the wavefront schedule.</summary>
        public static long Key(int variant, string? theme, bool trap, bool wavefront)
            => ((long)HashCode.Combine(variant, theme, trap) << 1) | (wavefront ? 1L : 0);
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

        /// <summary>The device's learned band budgets.</summary>
        ShallowBandBudget ShallowBudget { get; }
    }
}
