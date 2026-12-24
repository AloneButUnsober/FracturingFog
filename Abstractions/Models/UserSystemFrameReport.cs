// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/UserSystemFrameReport.cs
//
// #2258 (Physics Lab P5d) — what the User System calculator tells the UI about its last frame (the
// UI does not reference Engine, as UserSystemFateShares): the route it took, the energy drift and
// step statistics behind the Drift readout, and whether the frame was cancelled or a quick look;
// plus the progress of the frame in flight (the slow-render state) and the one-shot quick-look
// request. FF's own bookkeeping; no outside source.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

using FracturingFog.Render;

namespace FracturingFog.Models
{
    /// <summary>#2258 — one finished (or cancelled) User System frame.</summary>
    /// <param name="Route">The GPU route the frame took (a cancelled frame keeps the last one, #2214).</param>
    /// <param name="Launches">Pixels that were a launch.</param>
    /// <param name="DriftCount">Launches with a measured energy drift (the system declares <c>energy</c>).</param>
    /// <param name="DriftMedian">Median relative energy drift |E_end − E_0| / |E_0| over those, or NaN.</param>
    /// <param name="DriftMax">Largest relative drift, or NaN.</param>
    /// <param name="StepsMean">Mean integrator steps (map iterations) per launch.</param>
    /// <param name="StepsMax">Most steps of one launch.</param>
    /// <param name="AtStepCap">Launches that used the whole step budget without a fate.</param>
    /// <param name="StepBudget">The step budget (<c>UserSysStepBudget</c>).</param>
    /// <param name="Cancelled">The frame was cancelled before it finished (the statistics are of the pixels done).</param>
    /// <param name="QuickLook">The frame was a quarter-size quick look.</param>
    /// <param name="ElapsedMs">Wall time of the frame.</param>
    /// <param name="Error">The system's error (the node-budget breakdown when it is too large), or null.</param>
    /// <param name="NoChaos">#2149 — why a colouring by MEGNO, FLI or FTLE was not drawn (the tangent equations
    /// are too large), or null.</param>
    /// <param name="InvariantMedian">#2234 — median over the launches of the largest drift among the declared
    /// invariants, or NaN (none declared).</param>
    /// <param name="InvariantMax">#2234 — the largest invariant drift of the frame, or NaN.</param>
    /// <param name="Tolerance">#2235 — the relative tolerance the frame ran at; NaN for a fixed-step method; null = the
    /// view's setting.</param>
    public sealed record UserSystemFrameReport(
        GpuRoute Route, long Launches, long DriftCount, double DriftMedian, double DriftMax,
        double StepsMean, int StepsMax, long AtStepCap, int StepBudget,
        bool Cancelled, bool QuickLook, double ElapsedMs, string? Error, string? NoChaos = null,
        double InvariantMedian = double.NaN, double InvariantMax = double.NaN, double? Tolerance = null)
    {
        /// <summary>The last report (null before the first User System frame).</summary>
        public static UserSystemFrameReport? Last { get; private set; }

        /// <summary>Raised on the render thread after each frame.</summary>
        public static event Action<UserSystemFrameReport>? Published;

        public static void Publish(UserSystemFrameReport r)
        {
            Last = r;
            Published?.Invoke(r);
        }

        /// <summary>Median of a list (sorted in place); NaN when empty.</summary>
        public static double Median(List<double> values)
        {
            if (values.Count == 0) return double.NaN;
            values.Sort();
            int m = values.Count / 2;
            return values.Count % 2 == 1 ? values[m] : 0.5 * (values[m - 1] + values[m]);
        }
    }

    /// <summary>#2258 — the User System frame in flight: rows done of rows, since when, on which route.
    /// Written by the calculator, read by the Physics Lab's slow-render state (polled).</summary>
    public static class UserSystemRenderProgress
    {
        private static long s_started, s_done, s_total;
        private static int s_running, s_onGpu;

        public static void Begin(int totalRows)
        {
            Interlocked.Exchange(ref s_done, 0);
            Interlocked.Exchange(ref s_total, Math.Max(1, totalRows));
            Interlocked.Exchange(ref s_started, Stopwatch.GetTimestamp());
            Volatile.Write(ref s_onGpu, 0);
            Volatile.Write(ref s_running, 1);
        }

        public static void RowDone() => Interlocked.Increment(ref s_done);
        public static void SetOnGpu(bool onGpu) => Volatile.Write(ref s_onGpu, onGpu ? 1 : 0);
        public static void End() => Volatile.Write(ref s_running, 0);

        public static bool Running => Volatile.Read(ref s_running) != 0;
        /// <summary>On the GPU the rows finish together: no fraction, only the elapsed time.</summary>
        public static bool IsOnGpu => Volatile.Read(ref s_onGpu) != 0;
        public static double Fraction => Math.Clamp((double)Interlocked.Read(ref s_done) / Math.Max(1, Interlocked.Read(ref s_total)), 0, 1);
        public static TimeSpan Elapsed => Running ? Stopwatch.GetElapsedTime(Interlocked.Read(ref s_started)) : TimeSpan.Zero;
    }

    /// <summary>#2258 — a one-shot request: the next User System frame renders at a quarter of the size
    /// (nearest-upscaled), to look at a slow system before paying for the full frame.</summary>
    public static class UserSystemQuickLook
    {
        public const double Scale = 0.25;
        private static int s_requested;

        public static void Request() => Volatile.Write(ref s_requested, 1);
        /// <summary>True once per request (the calculator takes it).</summary>
        public static bool Take() => Interlocked.Exchange(ref s_requested, 0) != 0;
    }
}
