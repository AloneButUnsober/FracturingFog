// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Explore/JuliaMorph.cs
//
// Interesting-location finder S5 (#1189, epic #1184). Design:
// Docs/Technical/Interesting-Location-Finder-DesignPlan.md §3.6.
//
// Julia morphing / shape stacking. Near a minibrot M there is an embedded
// Julia set (a copy of J_c for c at M) at roughly the LOG-SCALE MIDPOINT
// between the depth M was chosen from and M's own size. Zooming toward a
// deeper minibrot through an off-centre target T doubles the structure around
// T; repeating with new targets stacks the doublings into trees, X-forms and
// layered spirals.
//
// One morph step from the current view (zoom z₀):
//   1. find a minibrot Q near the clicked target T (S2's verified search, in a
//      small disk around T);
//   2. new centre = Q's nucleus;
//   3. new zoom  = z₀^(1−α) · z_Q^α, where z_Q = 1/|size_Q| frames Q itself and
//      α (default ½, the log midpoint) sets how deep toward Q the step goes.
// The view lands where Q's embedded Julia set is, so the next click picks the
// next layer. α is a tunable: α → 1 lands on Q itself (Zoom to minibrot),
// α → 0 barely moves.
//
// Batch: a morph path is just navigation ending at one view, and a plain zoom
// video into that final view passes through every stacked layer in turn — so
// the live Video zoom and `--batch --video-motion zoom --x --y --zoom` already
// render a morph-path video. #1438 adds a flight that rests at every layer of a
// path saved with a region: MorphPath.cs, `--video-motion juliamorph`.

using System;

using FracturingFog.FFMath;
using FracturingFog.Models;

using SMath = System.Math;

namespace FracturingFog.Abstractions.Explore;

/// <summary>Why a morph step was refused.</summary>
public enum JuliaMorphRefusal
{
    None,
    /// <summary>The minibrot near the target is not deeper than the current view.</summary>
    NotDeeper,
    /// <summary>The step would pass the deepest quality tier (1e100).</summary>
    TooDeep,
}

/// <summary>A planned morph step: the jump plan plus the minibrot it heads for.</summary>
public readonly record struct JuliaMorphStep(
    MinibrotJumpPlan Plan, int Period, double MinibrotZoom, JuliaMorphRefusal Refusal = JuliaMorphRefusal.None)
{
    public bool Ok => Refusal == JuliaMorphRefusal.None;
}

public static class JuliaMorph
{
    /// <summary>Default depth α: the log-scale midpoint, where the embedded
    /// Julia set of the target minibrot appears.</summary>
    public const double DefaultDepth = 0.5;

    /// <summary>Plan one morph step toward <paramref name="target"/> (a found,
    /// verified minibrot near the clicked point) from the current zoom.</summary>
    public static JuliaMorphStep Plan(
        in NucleusResult target, double currentZoom, QualityPreset currentQuality,
        bool iterLocked, int lockedIterations, double depth = DefaultDepth)
    {
        if (!target.Found) throw new ArgumentException("The morph target must be a found minibrot.", nameof(target));
        return Plan(target.Nucleus, target.Period, 1.0 / target.Size.Magnitude,
                    currentZoom, currentQuality, iterLocked, lockedIterations, depth);
    }

    /// <summary>As above for any family (S7 #1191): the target is a nucleus,
    /// its period, and the zoom that frames its minibrot
    /// (<paramref name="minibrotZoom"/>). <paramref name="maxZoom"/> is the
    /// family's precision limit.</summary>
    public static JuliaMorphStep Plan(
        DeepComplex nucleus, int period, double minibrotZoom,
        double currentZoom, QualityPreset currentQuality,
        bool iterLocked, int lockedIterations, double depth = DefaultDepth,
        double maxZoom = double.PositiveInfinity)
    {
        if (!(currentZoom > 0)) throw new ArgumentOutOfRangeException(nameof(currentZoom));
        if (!(depth > 0 && depth <= 1)) throw new ArgumentOutOfRangeException(nameof(depth), depth, "Depth α must be in (0, 1].");

        if (!(minibrotZoom > currentZoom))
            return new JuliaMorphStep(default, period, minibrotZoom, JuliaMorphRefusal.NotDeeper);

        double zoom = SMath.Exp((1 - depth) * SMath.Log(currentZoom) + depth * SMath.Log(minibrotZoom));
        var plan = zoom <= maxZoom
            ? MinibrotJump.At(nucleus, zoom, period, currentQuality, iterLocked, lockedIterations)
            : null;
        return plan is MinibrotJumpPlan p
            ? new JuliaMorphStep(p, period, minibrotZoom)
            : new JuliaMorphStep(default, period, minibrotZoom, JuliaMorphRefusal.TooDeep);
    }

    /// <summary>#1876 (epic #1428, C7d) — a morph step toward a minibrot found past
    /// octuple-double (<see cref="DeepNucleusFinder"/>), from the current log10 zoom: the
    /// new log zoom is (1−α)·log z₀ + α·log z_Q (z_Q = 1/|Size|), centred on the exact
    /// nucleus. No depth limit (the Unbounded tier).</summary>
    public static JuliaMorphStep PlanDeep(
        in DeepNucleusResult target, double currentZoomLog10, QualityPreset currentQuality,
        bool iterLocked, int lockedIterations, double depth = DefaultDepth)
    {
        if (!target.Found) throw new ArgumentException("The morph target must be a found minibrot.", nameof(target));
        return PlanDeep(target.Nucleus, target.Period, -target.SizeLog10, currentZoomLog10, currentQuality, iterLocked, lockedIterations, depth);
    }

    /// <summary>#1952 — the same for the other families (<see cref="DeepGeneralFinder"/>): z_Q is the zoom
    /// that frames the minibrot, as <see cref="GeneralNucleus.Zoom"/> is for the double finders.
    /// <paramref name="maxZoomLog10"/> is the family's limit (<see cref="FamilyDepth"/>).</summary>
    public static JuliaMorphStep PlanDeep(
        in DeepGeneralNucleus target, double currentZoomLog10, QualityPreset currentQuality,
        bool iterLocked, int lockedIterations, double depth = DefaultDepth, double maxZoomLog10 = double.PositiveInfinity)
    {
        if (!target.Found) throw new ArgumentException("The morph target must be a found minibrot.", nameof(target));
        return PlanDeep(target.Point, target.Period, target.ZoomLog10, currentZoomLog10, currentQuality, iterLocked, lockedIterations, depth, maxZoomLog10);
    }

    private static JuliaMorphStep PlanDeep(
        ExactCentre nucleus, int period, double minibrotZoomLog10, double currentZoomLog10, QualityPreset currentQuality,
        bool iterLocked, int lockedIterations, double depth, double maxZoomLog10 = double.PositiveInfinity)
    {
        if (!double.IsFinite(currentZoomLog10)) throw new ArgumentOutOfRangeException(nameof(currentZoomLog10));
        if (!(depth > 0 && depth <= 1)) throw new ArgumentOutOfRangeException(nameof(depth), depth, "Depth α must be in (0, 1].");

        double minibrotZoom = FracturingFog.ViewState.ZoomLog.FromLog10(minibrotZoomLog10);
        if (!(minibrotZoomLog10 > currentZoomLog10))
            return new JuliaMorphStep(default, period, minibrotZoom, JuliaMorphRefusal.NotDeeper);

        double zoomLog10 = (1 - depth) * currentZoomLog10 + depth * minibrotZoomLog10;
        if (!(zoomLog10 <= maxZoomLog10))
            return new JuliaMorphStep(default, period, minibrotZoom, JuliaMorphRefusal.TooDeep);
        var plan = MinibrotJump.AtDeep(nucleus, zoomLog10, period, currentQuality, iterLocked, lockedIterations);
        return new JuliaMorphStep(plan, period, minibrotZoom);
    }
}
