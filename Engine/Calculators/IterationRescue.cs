// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// IterationRescue.cs — SM-1 (#1267)
//
// A deep Mandelbrot view renders as one flat colour when its iteration cap is
// below the escape band: every pixel runs out of iterations before escaping,
// so the whole frame counts as in-set. It is not a precision problem. It
// happens when a region was saved with no iteration count (the quality preset's
// zoom formula then caps at 2048 for Standard, 256 for Draft) or with a count
// that was too low.
//
// The rescue runs only after a frame came out entirely in-set. It climbs the
// cap ×4 at a time on a small probe of the same view until some pixel escapes,
// then re-renders the real frame at that cap. A view that is genuinely all
// interior (inside a minibrot) finds no escape up to the ceiling and is left
// as rendered. The probe keeps the frame's aspect ratio, so it covers the same
// plane extent.
//
// #1426 — partly solid frames. A cap from the quality tier's zoom formula (no
// saved, locked or explore-plan count: a Descend landing, a view the user zoomed
// to) is often short for the view without being wholly short: part of the frame
// renders black that a higher cap colours. Measured on the built-in regions at
// the Standard formula cap, 41 of 158 views were 0.2-88 % black this way. Such a
// frame shows many escapes in its last octave of iterations, [cap/2, cap). A
// frame whose black is genuine interior shows few: the escape counts of the
// pixels around a minibrot or bulb have tailed off by a cap that resolves them,
// and near a parabolic point they tail off slowly, by about 1 % of the frame per
// octave. So the partial rescue looks at a frame when at least MinInSetShare of
// it is in-set and at least MinLateShare escaped in the last octave, then climbs
// the probe x4 at a time while each step colours at least MinFreedShare of the
// frame and MinFreedOfInSet of what was black. A step below either stops the
// climb at the cap before it. It is offered only for a formula cap: a count the
// user saved or locked is theirs, and black in it may be the point (the built-in
// regions include "Lakes and Rivers", "Iterative Pools" and "Well's Bottom").

using System;
using System.Threading;

using FracturingFog.Models;

namespace FracturingFog;

/// <summary>SM-1 (#1267) — filled in by a render that ran the rescue.</summary>
public sealed class IterationRescueReport
{
    /// <summary>The cap the frame was re-rendered at, or 0 when it was left alone.</summary>
    public int RaisedTo { get; set; }
}

/// <summary>#1426 — a finished frame's pixel counts: in-set (ran out of iterations) and
/// late (escaped in the last octave of the cap, <see cref="IterationRescue.LateFrom"/>
/// up to the cap).</summary>
public readonly record struct IterationFrameCounts(int Pixels, int InSet, int Late)
{
    public double InSetShare => Pixels > 0 ? (double)InSet / Pixels : 0;
    public double LateShare => Pixels > 0 ? (double)Late / Pixels : 0;
}

public static class IterationRescue
{
    /// <summary>Highest cap the climb tries while the probe is still wholly in-set:
    /// the Extreme preset's maximum. A view that shows nothing escaping up to here is
    /// taken as genuine interior; past it, a probe of an interior the periodicity check
    /// doesn't catch costs seconds per step (before #2298 the shallow SIMD rows missed
    /// period-3+ cycles: a shallow period-3 bulb took 0.8 s to 131,072, 11 s to 2 M and
    /// 457 s to 50 M on the development machine; it now stops in detection time).</summary>
    public static readonly int Ceiling = QualityPreset.Extreme.IterMax;

    /// <summary>#1426 — highest cap a partial climb goes to once pixels escape: the
    /// explore ceiling, which an explore plan asks for at most (#1858). Each step past
    /// <see cref="Ceiling"/> must still colour part of the frame, and
    /// <see cref="ClimbWorkBudget"/> bounds its cost.</summary>
    public static int PartialCeiling => IterationLimits.ExploreCeiling;

    /// <summary>#1426 — the climb stops before a probe whose estimated work (its pixels
    /// in-set at the current cap × the next cap) passes this many iterations: about
    /// four times the last step of a solid climb to <see cref="Ceiling"/> on a 96 × 54
    /// probe. The bound is on counts, not time, so a view gets the same cap on every
    /// machine and in batch.</summary>
    public const long ClimbWorkBudget = 3_000_000_000;

    /// <summary>#1426 — the share of a frame that must be in-set before the partial
    /// rescue looks at it.</summary>
    public const double MinInSetShare = 0.002;

    /// <summary>#1426 — the share of a frame that must have escaped in the last octave
    /// (<see cref="LateFrom"/> up to the cap) before the partial rescue looks at it.
    /// Measured: views short at the Standard formula cap showed 3.7-99 %, parabolic
    /// and minibrot views 0.02-1.5 %.</summary>
    public const double MinLateShare = 0.02;

    /// <summary>#1426 — a x4 step of the partial climb is taken when it colours at
    /// least this share of the probe...</summary>
    public const double MinFreedShare = 0.005;

    /// <summary>#1426 — ...and at least this share of the probe's pixels that were
    /// in-set at the cap before it.</summary>
    public const double MinFreedOfInSet = 0.10;

    /// <summary>Long side of the probe render, in pixels.</summary>
    public const int ProbeLongSide = 96;

    /// <summary>#1426 — first iteration count of a cap's last octave: a pixel escaping
    /// at <c>LateFrom(cap) &lt;= it &lt; cap</c> is late. The GPU's deferred-frame count
    /// uses the same split.</summary>
    public static int LateFrom(int cap) => cap / 2;

    /// <summary>#1426 — the frame's in-set and late pixel counts (per-row caps honoured).
    /// A deferred GPU frame that counted them on the GPU answers without reading its
    /// iterations back; one that didn't reads them back, as <see cref="IsAllInSet"/> does.</summary>
    public static IterationFrameCounts Count(MandelbrotCalculator calc)
    {
        int w = calc.Width, h = calc.Height;
        if (w <= 0 || h <= 0) return default;
        if (calc.GpuFrameCounts is { } g) return new IterationFrameCounts(w * h, g.InSet, g.Late);
        int[] it = calc.IterationBuffer;
        if (it.Length < w * h) return default;
        int[]? perRow = calc.PerRowMaxIter;
        bool rowCaps = perRow != null && perRow.Length >= h;
        int inSet = 0, late = 0;
        for (int y = 0; y < h; y++)
        {
            int cap = rowCaps && perRow![y] > 0 ? perRow[y] : calc.MaxIterations;
            int lateFrom = LateFrom(cap), rb = y * w;
            for (int x = 0; x < w; x++)
            {
                int v = it[rb + x];
                if (v >= cap) inSet++;
                else if (v >= lateFrom) late++;
            }
        }
        return new IterationFrameCounts(w * h, inSet, late);
    }

    /// <summary>#1426 — true when a frame's counts say its cap is short for part of
    /// it (see the file header): enough in-set, and enough late escapes. A wholly
    /// in-set frame is <see cref="IsAllInSet"/>'s case and is not counted here.</summary>
    public static bool LooksShort(in IterationFrameCounts c)
        => c.Pixels > 0 && c.InSet < c.Pixels
        && c.InSetShare >= MinInSetShare && c.LateShare >= MinLateShare;

    /// <summary>#1426 — whether the rescue should probe this frame: wholly in-set, or,
    /// when <paramref name="partial"/> (the cap came from the quality formula), partly
    /// short by <see cref="LooksShort"/>.</summary>
    public static bool NeedsRescue(MandelbrotCalculator calc, bool partial)
    {
        if (!partial) return IsAllInSet(calc);
        var c = Count(calc);
        return (c.Pixels > 0 && c.InSet == c.Pixels) || LooksShort(c);
    }

    /// <summary>True when every pixel of the finished frame ran out of
    /// iterations (honours per-row caps when they are set).</summary>
    public static bool IsAllInSet(MandelbrotCalculator calc)
    {
        int w = calc.Width, h = calc.Height;
        if (w <= 0 || h <= 0) return false;
        // #1332 — a deferred GPU frame counted its escaped pixels on the GPU, so the
        // iterations needn't come back just for this check.
        if (calc.GpuFrameAnyEscaped is bool anyEscaped) return !anyEscaped;
        int[] it = calc.IterationBuffer;
        if (w <= 0 || h <= 0 || it.Length < w * h) return false;
        int[]? perRow = calc.PerRowMaxIter;
        bool rowCaps = perRow != null && perRow.Length >= h;
        for (int y = 0; y < h; y++)
        {
            int cap = rowCaps && perRow![y] > 0 ? perRow[y] : calc.MaxIterations;
            int rb = y * w;
            for (int x = 0; x < w; x++)
                if (it[rb + x] < cap) return false;
        }
        return true;
    }

    /// <summary>Climbs the iteration cap on a small probe of <paramref name="src"/>'s
    /// view until some pixel escapes. Returns that cap, or 0 when nothing escapes
    /// up to <paramref name="ceiling"/> (or the climb was cancelled).</summary>
    public static int FindEscapingIterations(MandelbrotCalculator src, int ceiling, CancellationToken ct)
    {
        if (src.MaxIterations >= ceiling) return 0;
        var probe = NewProbe(src);

        // #1826 — the probe starts from the frame's orbit (a periodic one, #1614, serves every
        // cap of the climb), and the frame's re-render at the cap found takes the probe's: the
        // same centre, so neither builds the orbit again where the other's serves. Each
        // calculator checks the offer against its own frame (MandelbrotCalculator.OfferReferenceOrbit).
        probe.OfferReferenceOrbit(src.ShareReferenceOrbit());
        long cap = src.MaxIterations;
        while (cap < ceiling)
        {
            cap = Math.Min((long)ceiling, Math.Max(cap * 4, 64));
            if (ct.IsCancellationRequested) return 0;
            probe.MaxIterations = (int)cap;
            probe.Calculate(ct);
            if (ct.IsCancellationRequested) return 0;
            if (!IsAllInSet(probe))
            {
                src.OfferReferenceOrbit(probe.ShareReferenceOrbit());
                return (int)cap;
            }
        }
        return 0;
    }

    /// <summary>#1426 — the cap to re-render <paramref name="src"/>'s frame at, or 0 to
    /// leave it. Without <paramref name="partial"/> this is
    /// <see cref="FindEscapingIterations"/> to <see cref="Ceiling"/> (SM-1: the first
    /// cap at which anything escapes). With it, the climb goes on from there, and starts
    /// on a frame that is only partly in-set: each x4 step is taken while it colours
    /// <see cref="MinFreedShare"/> of the probe and <see cref="MinFreedOfInSet"/> of its
    /// black, up to <see cref="PartialCeiling"/> and within <see cref="ClimbWorkBudget"/>.
    /// One probe at the next cap gives both counts: a pixel is in-set at the lower cap
    /// exactly when its iteration count reaches it. <paramref name="workBudget"/> replaces
    /// <see cref="ClimbWorkBudget"/> (tests).</summary>
    public static int FindRescueIterations(MandelbrotCalculator src, bool partial, CancellationToken ct,
        long workBudget = ClimbWorkBudget)
    {
        if (!partial) return FindEscapingIterations(src, Ceiling, ct);
        if (src.MaxIterations >= PartialCeiling) return 0;
        var probe = NewProbe(src);
        probe.OfferReferenceOrbit(src.ShareReferenceOrbit());   // #1826, as above
        int n = probe.Width * probe.Height;
        long cap = src.MaxIterations, accepted = 0;
        int inAtCap = n;   // pixels in-set at cap; all until a probe says otherwise
        bool escaped = false;
        while (cap < PartialCeiling)
        {
            // Nothing escaped yet: SM-1's climb and ceiling. After that, the partial one.
            long ceiling = escaped ? PartialCeiling : Ceiling;
            if (cap >= ceiling) break;
            long next = Math.Min(ceiling, Math.Max(cap * 4, 64));
            if ((long)inAtCap * next > workBudget) break;
            if (ct.IsCancellationRequested) return 0;
            probe.MaxIterations = (int)next;
            probe.Calculate(ct);
            if (ct.IsCancellationRequested) return 0;
            int[] it = probe.IterationBuffer;
            int inCap = 0, inNext = 0;
            for (int i = 0; i < n; i++)
            {
                int v = it[i];
                if (v >= cap) { inCap++; if (v >= next) inNext++; }
            }
            if (inNext == n) { cap = next; inAtCap = n; continue; }   // still solid: climb on
            int freed = inCap - inNext;
            bool firstEscape = !escaped && inCap == n;   // SM-1: a solid frame takes the first escape
            escaped = true;
            if (!firstEscape && !(freed >= MinFreedShare * n && freed >= MinFreedOfInSet * inCap)) break;
            accepted = next;
            cap = next;
            inAtCap = inNext;
        }
        if (accepted > src.MaxIterations) src.OfferReferenceOrbit(probe.ShareReferenceOrbit());
        return accepted > src.MaxIterations ? (int)accepted : 0;
    }

    private static MandelbrotCalculator NewProbe(MandelbrotCalculator src)
    {
        int w = Math.Max(1, src.Width), h = Math.Max(1, src.Height);
        int pw = w >= h ? ProbeLongSide : Math.Max(8, ProbeLongSide * w / h);
        int ph = h >= w ? ProbeLongSide : Math.Max(8, ProbeLongSide * h / w);
        return new MandelbrotCalculator(pw, ph)
        {
            CenterX = src.CenterX, CenterXLo = src.CenterXLo, CenterX2 = src.CenterX2, CenterX3 = src.CenterX3,
            CenterX4 = src.CenterX4, CenterX5 = src.CenterX5, CenterX6 = src.CenterX6, CenterX7 = src.CenterX7,
            CenterY = src.CenterY, CenterYLo = src.CenterYLo, CenterY2 = src.CenterY2, CenterY3 = src.CenterY3,
            CenterY4 = src.CenterY4, CenterY5 = src.CenterY5, CenterY6 = src.CenterY6, CenterY7 = src.CenterY7,
            Zoom = src.Zoom,
            // Single sample: the probe only needs iteration counts. A plain
            // palette keeps it off the slower orbit-theme path.
            Quality = src.Quality,
            ColorMap = new HsvPalette(),
            DisableAcceleration = src.DisableAcceleration,
            DisableSeriesApproximation = src.DisableSeriesApproximation,
            DisableDdBla = src.DisableDdBla,
            BlaTolerance = src.BlaTolerance,   // #1275
            SolidRegionSkip = src.SolidRegionSkip,   // #1343
            SolidRegionAuto = src.SolidRegionAuto,   // #1394
            LaMode = src.LaMode,                     // #1629
        };
    }

    /// <summary>When <paramref name="calc"/>'s finished frame is entirely in-set (or,
    /// with <paramref name="partial"/>, partly short by <see cref="LooksShort"/>: #1426,
    /// for a cap from the quality formula), finds a cap at which pixels escape
    /// (<see cref="FindRescueIterations"/>) and re-renders at it. Returns the new cap,
    /// or 0 when the frame was left as rendered.</summary>
    public static int TryRescue(MandelbrotCalculator calc, CancellationToken ct, bool partial = false)
    {
        if (ct.IsCancellationRequested || !NeedsRescue(calc, partial)) return 0;
        int found = FindRescueIterations(calc, partial, ct);
        if (found <= calc.MaxIterations || ct.IsCancellationRequested) return 0;
        calc.MaxIterations = found;
        calc.Calculate(ct);
        return found;
    }
}
