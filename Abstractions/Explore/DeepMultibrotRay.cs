// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Explore/DeepMultibrotRay.cs
//
// #1952 (epic #1253) — MultibrotRay past double: a parameter ray of z^d + c traced to where it lands, for a
// landing point double cannot resolve or a minibrot past zoom 1e13. (External rays and the Böttcher map are
// credited in Docs/Resources-Bibliography.md: Douady–Hubbard, Claude Heiland-Allen.) It is DeepExternalRay's
// method in base d:
//   • the trace is DeepExternalRay.Tracer of degree d: a BigFloat reference moved to the ray point at every
//     digit, the substeps solved for the offset from it;
//   • the landing point is the general deep finder's (DeepGeneralFinder on MultibrotMap): a periodic angle
//     gives the nucleus of its period, accepted when the trace end lies on that component (roots and co-roots
//     alike, as MultibrotRay); a preperiodic one gives M(l + 1, p′), p′ | p, the smallest p′ first.

using System;
using System.Collections.Generic;
using System.Threading;

using FracturingFog.FFMath;

using SMath = System.Math;

namespace FracturingFog.Abstractions.Explore;

/// <summary>#1952 — <see cref="GeneralRayLanding"/> past double. <see cref="Nucleus"/> is set for Component,
/// <see cref="Misiurewicz"/> for Misiurewicz. <see cref="ContextRadiusLog10"/> (Misiurewicz only) is log10 of a
/// view radius that shows the hub with its first ring of structure.</summary>
public readonly record struct DeepGeneralRayLanding(
    RayLandingStatus Status, BaseAngle Angle, ExactCentre RayEnd, double ScaleLog10,
    DeepGeneralNucleus Nucleus, DeepGeneralMisiurewicz Misiurewicz, string? Detail = null,
    double ContextRadiusLog10 = double.NaN);

/// <summary>#1952 — parameter-ray tracing for z^d + c past double. See the file header.</summary>
public static class DeepMultibrotRay
{
    /// <summary>Most digits the trace walks (its cost grows with the square of the digits).</summary>
    public const int DefaultMaxDigits = 4096;

    private const double Log2Of10 = 3.3219280948873622;
    // MultibrotRay's body radii in units of the size estimate (body = HomeBodyRadius · size).
    private static readonly double RootReachLog2 = SMath.Log2(MultibrotRay.RootReach * GeneralFinder.HomeBodyRadius);

    /// <summary>Trace R_θ for z^d + c to where it lands and verify the landing point in BigFloat.</summary>
    public static DeepGeneralRayLanding Land(MultibrotMap map, BaseAngle angle, int maxDigits = DefaultMaxDigits, CancellationToken ct = default)
        => Land(map, angle, DeepRayTuning.Default, maxDigits, ct);

    /// <summary>As above; <see cref="DeepRayTuning.Plain"/> solves every substep in floatexp, for tests.</summary>
    public static DeepGeneralRayLanding Land(MultibrotMap map, BaseAngle angle, DeepRayTuning tuning, int maxDigits = DefaultMaxDigits,
                                             CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(angle);
        int d = map.Degree;
        if (angle.Base != d) return Fail(angle, default, double.NaN, $"z^{d} + c needs a base-{d} angle.");

        int p = angle.Period, l = angle.Preperiod;
        var t = new DeepExternalRay.Tracer(d, angle.ShiftedValue, tuning);
        var history = new List<ExactCentre> { t.Point };
        int periodicDigits = SMath.Min(maxDigits, SMath.Max(MultibrotRay.PeriodicMinDigits, MultibrotRay.PeriodicDigitsPerPeriod * p));
        double stopLog2 = SMath.Log2(MultibrotRay.PreperiodicStop);
        string limit = "";
        while (t.Bits < (angle.IsPeriodic ? periodicDigits : maxDigits))
        {
            ct.ThrowIfCancellationRequested();
            if (!t.Advance(ct)) { limit = " (the trace stopped early)"; break; }
            history.Add(t.Point);
            if (!angle.IsPeriodic && t.Bits >= l + 2 * p && (t.Bits - l) % p == 0
                && DistLog2(history[^1], history[^(p + 1)]) <= DistLog2(history[l + p], history[l]) + stopLog2)
            {
                // Converged relative to its first cycle: try to land, else walk one period more (a long
                // preperiod leaves the seed too far off at first).
                if (TryMisiurewicz(map, angle, history, ct) is { } early) return early;
            }
        }
        if (t.Bits < l + p) return Fail(angle, default, double.NaN, "The ray could not be traced that far.");

        var seed = t.Point;
        double scaleLog2 = ScaleLog2(history, p);
        if (!angle.IsPeriodic)
            return TryMisiurewicz(map, angle, history, ct)
                   ?? Fail(angle, seed, scaleLog2 / Log2Of10, $"No Misiurewicz point M({l + 1},{p}) found at the ray's landing point{limit}.");

        // The ray creeps into a parabolic point slowly: let Newton range out, and accept the nucleus only
        // when the trace end lies on its component.
        double capLog2 = 1 + SMath.Max(0, DistLog2(seed, new ExactCentre(BigFloat.Zero(seed.Precision), BigFloat.Zero(seed.Precision))));
        for (double reachLog2 = scaleLog2 + 2; ; reachLog2 = SMath.Min(capLog2, reachLog2 + 3))
        {
            ct.ThrowIfCancellationRequested();
            var n = DeepGeneralFinder.FindNucleus(map, seed, p, reachLog2 / Log2Of10, ct);
            if (n.Found && DistLog2(n.Point, seed) <= RootReachLog2 + n.SizeLog10 * Log2Of10)
                return new DeepGeneralRayLanding(RayLandingStatus.Component, angle, seed, scaleLog2 / Log2Of10, n, default);
            if (reachLog2 >= capLog2) break;
        }
        return Fail(angle, seed, scaleLog2 / Log2Of10, $"No period-{p} component found at the ray's landing point{limit}.");
    }

    private static DeepGeneralRayLanding? TryMisiurewicz(MultibrotMap map, BaseAngle angle, List<ExactCentre> history, CancellationToken ct)
    {
        int p = angle.Period, l = angle.Preperiod;
        var seed = history[^1];
        double scaleLog2 = ScaleLog2(history, p);
        for (double reachLog2 = scaleLog2 + 2; reachLog2 <= scaleLog2 + 12; reachLog2 += 3)
            for (int q = 1; q <= p; q++)
            {
                if (p % q != 0) continue;
                ct.ThrowIfCancellationRequested();
                var m = DeepGeneralFinder.FindMisiurewicz(map, seed, l + 1, q, reachLog2 / Log2Of10, ct);
                if (!m.Found) continue;
                double context = DistLog2(history[SMath.Min(l + p + 1, history.Count - 1)], m.Point);
                return new DeepGeneralRayLanding(RayLandingStatus.Misiurewicz, angle, seed, scaleLog2 / Log2Of10, default, m,
                                                 ContextRadiusLog10: SMath.Max(context, scaleLog2 + 9.97) / Log2Of10);
            }
        return null;
    }

    // log2 of the trace's last per-period step.
    private static double ScaleLog2(List<ExactCentre> history, int p)
    {
        int back = SMath.Min(p, history.Count - 1);
        double s = DistLog2(history[^1], history[^(back + 1)]);
        return double.IsFinite(s) ? s : -history[^1].Precision + 64;
    }

    private static double DistLog2(ExactCentre a, ExactCentre b)
    {
        int prec = SMath.Max(a.Precision, b.Precision);
        return new CFx(BigFloat.Sub(a.Re.WithPrecision(prec), b.Re.WithPrecision(prec), prec).ToFloatExp(),
                       BigFloat.Sub(a.Im.WithPrecision(prec), b.Im.WithPrecision(prec), prec).ToFloatExp()).Log2Abs();
    }

    private static DeepGeneralRayLanding Fail(BaseAngle a, ExactCentre end, double scaleLog10, string why)
        => new(RayLandingStatus.Failed, a, end, scaleLog10, default, default, why);
}
