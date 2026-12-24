// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Render/FrameTrust.cs
//
// #2272 (foundation F-C, trust and diagnostics surface) — what a frame can say about how far to trust it,
// and where the status bar's per-type texts come from. Per pixel: TrustFlag, kept by the calculators that
// integrate trajectories (Engine: TrustField). Per frame: FrameTrust, counted from those flags, from a
// basin picture's outcomes or from the escape counts, and carried on RenderFrameInfo. FF's own
// bookkeeping; no outside source.

using System;

namespace FracturingFog.Render
{
    /// <summary>#2272 — why a pixel's value is in doubt.</summary>
    [Flags]
    public enum TrustFlag : byte
    {
        None = 0,
        /// <summary>No outcome was reached.</summary>
        Undecided = 1,
        /// <summary>The integrator's step budget ran out before the time limit.</summary>
        StepCap = 2,
        /// <summary>The step size collapsed before the time limit (a singularity, or a tolerance the arithmetic cannot meet).</summary>
        StepCollapsed = 4,
        /// <summary>The state ended as NaN or infinity.</summary>
        NonFinite = 8,
        /// <summary>The pixel is not a launch: nothing to trust or doubt.</summary>
        NotALaunch = 128,
    }

    /// <summary>#2272 — one frame's trust numbers. A null count means the type does not have that quantity
    /// (or its counts stayed on the GPU), which is not the same as 0.</summary>
    /// <param name="Pixels">Pixels counted: the launches of a basin picture, every pixel of an escape-time one.</param>
    /// <param name="Undecided">Pixels that reached no outcome.</param>
    /// <param name="AtIterationCap">Escape-time pixels that used every iteration (drawn as in the set).</param>
    /// <param name="LateEscapes">Escape-time pixels that escaped in the last half of the iterations (many: more iterations would free more).</param>
    /// <param name="StepCap">Undecided because the step budget ran out.</param>
    /// <param name="StepCollapsed">Undecided because the step size collapsed.</param>
    /// <param name="NonFinite">Undecided because the state stopped being a number.</param>
    /// <param name="DriftOf">Name of the conserved quantity whose drift was measured, or null.</param>
    /// <param name="DriftCount">Launches it was measured on.</param>
    /// <param name="DriftMedian">Median relative drift (to about 1 %), or NaN.</param>
    /// <param name="DriftMax">Largest relative drift, or NaN.</param>
    /// <param name="Tolerance">The integrator's relative tolerance; NaN when it has none (#2235: a fixed-step method).</param>
    public sealed record FrameTrust(long Pixels, long? Undecided = null, long? AtIterationCap = null, long LateEscapes = 0,
        long StepCap = 0, long StepCollapsed = 0, long NonFinite = 0,
        string? DriftOf = null, long DriftCount = 0, double DriftMedian = double.NaN, double DriftMax = double.NaN,
        double Tolerance = double.NaN);

    /// <summary>#2272 — a calculator that names the arithmetic of its last frame ("SP", "QD-PT", "AP-PT LA").
    /// Texts that are not an arithmetic go through <see cref="IFrameReadoutSource"/>.</summary>
    public interface IPrecisionLabelSource
    {
        string? LastPrecisionLabel { get; }
    }

    /// <summary>#2272 — a calculator with something of its own to say about its last frame: counts, a
    /// measured dimension, or why it could not draw.</summary>
    public interface IFrameReadoutSource
    {
        /// <summary>One line, or null.</summary>
        string? LastReadout { get; }
        /// <summary>The line is a problem (a parse error, a limit passed), not a measurement.</summary>
        bool LastReadoutIsProblem => false;
    }
}
