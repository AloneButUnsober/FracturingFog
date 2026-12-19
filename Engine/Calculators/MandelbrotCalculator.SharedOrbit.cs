// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Calculators/MandelbrotCalculator.SharedOrbit.cs
//
// #1826 (#1427 part 3) — calculators of the same view share one reference orbit. A deep
// progressive frame used to build the same orbit three times, serially: in each preview
// sidecar (FractalRenderHost._previewCalcs, #1333) and in the main calculator, and the
// solid-frame rescue (IterationRescue, SM-1) built it again in its probe and once more in the
// re-render. At OD depth an orbit takes seconds (p951,094: 1.57 s after #1828).
//
// A calculator that built an orbit hands it out (ShareReferenceOrbit); another is offered it
// (OfferReferenceOrbit) and, at its next orbit build, takes it when it would have built that
// same orbit: the same precision tier, the same centre (limbs, or the exact centre past OD),
// a cap the orbit covers and a period still valid at this frame's pixel size (#1614). The
// arrays are shared, not copied. Copy-on-write keeps that safe: once two calculators hold the
// arrays, the next build in either starts on fresh arrays (_refArraysShared). An orbit whose
// source has rebuilt since it was handed out is refused (its generation moved on), so a
// stale hand-out can never be taken. The adopter's generation is bumped, so its BLA / SA / LA
// tables are built afresh on the adopted orbit.
//
// Contract: hand-out, offer and the orbit builds of the calculators that share run on one
// thread (the host's calc thread, or the rescue's caller).

using System;
using FracturingFog.FFMath;

namespace FracturingFog;

public sealed partial class MandelbrotCalculator
{
    /// <summary>#1826 — a finished reference orbit another calculator of the same view can
    /// adopt (<see cref="OfferReferenceOrbit"/>). Holds the source's arrays by reference; read
    /// only.</summary>
    public sealed class SharedReferenceOrbit
    {
        internal MandelbrotCalculator Source = null!;
        internal int Gen;            // the source's _refOrbitGen when handed out
        internal int Tier;           // 0 DD, 1 QD, 2 OD, 3 AP
        internal int Limbs;
        internal double Cx0, Cx1, Cx2, Cx3, Cx4, Cx5, Cx6, Cx7;
        internal double Cy0, Cy1, Cy2, Cy3, Cy4, Cy5, Cy6, Cy7;
        internal ExactCentre? Exact;
        internal int ExactPrec;
        internal int MaxIter, RefLen;
        internal bool Escaped;
        internal int Period;
        internal double PeriodZ2;
        internal FloatExp PeriodZ2Fx;
        internal double MaxUsefulZoomLog10;
        internal double[] Zr = null!, Zi = null!, ZrLo = null!, ZiLo = null!;
        internal double[] ZrX2 = null!, ZiX2 = null!, ZrX3 = null!, ZiX3 = null!;
        internal double[] ZrX4 = null!, ZiX4 = null!, ZrX5 = null!, ZiX5 = null!;
        internal double[] ZrX6 = null!, ZiX6 = null!, ZrX7 = null!, ZiX7 = null!;

        /// <summary>The orbit's length (entries 0..RefLen are set).</summary>
        public int Length => RefLen;

        /// <summary>The precision tier it was built at (0 DD, 1 QD, 2 OD, 3 AP).</summary>
        public int PrecisionTier => Tier;

        // Still what the source holds: no build or invalidation since it was handed out.
        internal bool Current => Source._refOrbitGen == Gen && Source._refCachedTier == Tier;
    }

    /// <summary>#1826 — share reference orbits between calculators of one view (default on;
    /// FF_SHARE_ORBIT=0 turns it off: every offer is dropped, each calculator builds its own).</summary>
    public static bool ShareReferenceOrbits { get; set; } =
        Environment.GetEnvironmentVariable("FF_SHARE_ORBIT") != "0";

    private SharedReferenceOrbit? _refHandOut;        // the last hand-out (one per generation)
    private SharedReferenceOrbit? _refOffered;        // taken or dropped at the next orbit build
    private int _refAdoptions;

    /// <summary>#1826 — how many orbits this calculator adopted instead of building.
    /// Diagnostic / tests.</summary>
    public int ReferenceOrbitsAdopted => _refAdoptions;

    /// <summary>#1826 — the cached reference orbit, for another calculator of the same view
    /// (<see cref="OfferReferenceOrbit"/>); null when nothing is cached. The arrays are not
    /// copied.</summary>
    public SharedReferenceOrbit? ShareReferenceOrbit()
    {
        if (_refCachedTier < 0 || _refOrbitLen <= 0 || _refZr.Length <= _refOrbitLen) return null;
        if (_refHandOut is { } h && h.Gen == _refOrbitGen) return h;
        return _refHandOut = new SharedReferenceOrbit
        {
            Source = this, Gen = _refOrbitGen, Tier = _refCachedTier, Limbs = _refLimbs,
            Cx0 = _refCxHi, Cx1 = _refCxLo, Cx2 = _refCx2, Cx3 = _refCx3,
            Cx4 = _refCx4, Cx5 = _refCx5, Cx6 = _refCx6, Cx7 = _refCx7,
            Cy0 = _refCyHi, Cy1 = _refCyLo, Cy2 = _refCy2, Cy3 = _refCy3,
            Cy4 = _refCy4, Cy5 = _refCy5, Cy6 = _refCy6, Cy7 = _refCy7,
            Exact = _refExact, ExactPrec = _refExactPrec,
            MaxIter = _refCachedMaxIter, RefLen = _refOrbitLen, Escaped = _refCachedEscaped,
            Period = _refPeriod, PeriodZ2 = _refPeriodZ2, PeriodZ2Fx = _refPeriodZ2Fx,
            MaxUsefulZoomLog10 = MaxUsefulZoomLog10,
            Zr = _refZr, Zi = _refZi, ZrLo = _refZrLo, ZiLo = _refZiLo,
            ZrX2 = _refZrX2, ZiX2 = _refZiX2, ZrX3 = _refZrX3, ZiX3 = _refZiX3,
            ZrX4 = _refZrX4, ZiX4 = _refZiX4, ZrX5 = _refZrX5, ZiX5 = _refZiX5,
            ZrX6 = _refZrX6, ZiX6 = _refZiX6, ZrX7 = _refZrX7, ZiX7 = _refZiX7,
        };
    }

    /// <summary>#1826 — offer <paramref name="orbit"/> (another calculator's
    /// <see cref="ShareReferenceOrbit"/>) to this calculator's next orbit build. It is taken
    /// only where the build would have made that same orbit and the calculator's own cache
    /// would not serve; otherwise it is dropped. Null clears an offer.</summary>
    public void OfferReferenceOrbit(SharedReferenceOrbit? orbit)
    {
        _refOffered = ShareReferenceOrbits && orbit != null && orbit.Source != this ? orbit : null;
    }

    // The tier the orbit build of this frame uses (as ComputeReferenceOrbitForCenter picks it).
    private int ReferenceOrbitTierForFrame()
        => UseApReference ? 3 : Zoom > ODZoomThreshold ? 2 : (Zoom > QDZoomThreshold ? 1 : 0);

    // #1826 — at the orbit build, after this frame's period tolerance is set: take the offered
    // orbit where it serves this frame and the own cache doesn't. The builder's own cache check
    // still decides afterwards, so a wrong call here only costs a build, never a wrong orbit.
    private void AdoptOfferedReferenceOrbit(int maxIt)
    {
        var s = _refOffered;
        _refOffered = null;
        if (s == null || !s.Current) return;
        int tier = ReferenceOrbitTierForFrame();
        if (s.Tier != tier) return;

        double x0, x1, x2 = 0, x3 = 0, x4 = 0, x5 = 0, x6 = 0, x7 = 0;
        double y0, y1, y2 = 0, y3 = 0, y4 = 0, y5 = 0, y6 = 0, y7 = 0;
        ExactCentre? exact = null;
        int prec = 0;
        x0 = CenterX; x1 = CenterXLo; y0 = CenterY; y1 = CenterYLo;
        if (tier >= 1) { x2 = CenterX2; x3 = CenterX3; y2 = CenterY2; y3 = CenterY3; }
        if (tier == 2)
        {
            x4 = CenterX4; x5 = CenterX5; x6 = CenterX6; x7 = CenterX7;
            y4 = CenterY4; y5 = CenterY5; y6 = CenterY6; y7 = CenterY7;
        }
        if (tier == 3)
        {
            prec = BigFloat.PrecisionForZoom(ZoomLog10);
            exact = CenterExact ?? ExactCentre.FromDeep(CurrentCentreLimbs(), prec);
        }

        bool CentreIs(double c0, double c1, double c2, double c3, double c4, double c5, double c6, double c7,
                      double d0, double d1, double d2, double d3, double d4, double d5, double d6, double d7,
                      ExactCentre? e, int ePrec)
            => tier == 3
                ? e is { } ec && exact is { } xc && ec.Re == xc.Re && ec.Im == xc.Im && ePrec >= prec
                : c0 == x0 && c1 == x1 && c2 == x2 && c3 == x3 && c4 == x4 && c5 == x5 && c6 == x6 && c7 == x7
                  && d0 == y0 && d1 == y1 && d2 == y2 && d3 == y3 && d4 == y4 && d5 == y5 && d6 == y6 && d7 == y7;

        bool Serves(bool escaped, int period, int cap, double z2, FloatExp z2Fx)
            => (escaped || period > 0 || maxIt <= cap)
               && (period == 0 || z2 < _refPeriodTol2
                   || (!_refPeriodTolFx.IsZero && FloatExp.AbsLess(z2Fx, _refPeriodTolFx)));

        // The own cache would serve this frame: keep it.
        if (_refCachedTier == tier
            && CentreIs(_refCxHi, _refCxLo, _refCx2, _refCx3, _refCx4, _refCx5, _refCx6, _refCx7,
                        _refCyHi, _refCyLo, _refCy2, _refCy3, _refCy4, _refCy5, _refCy6, _refCy7,
                        _refExact, _refExactPrec)
            && Serves(_refCachedEscaped, _refPeriod, _refCachedMaxIter, _refPeriodZ2, _refPeriodZ2Fx))
            return;
        if (!CentreIs(s.Cx0, s.Cx1, s.Cx2, s.Cx3, s.Cx4, s.Cx5, s.Cx6, s.Cx7,
                      s.Cy0, s.Cy1, s.Cy2, s.Cy3, s.Cy4, s.Cy5, s.Cy6, s.Cy7, s.Exact, s.ExactPrec)
            || !Serves(s.Escaped, s.Period, s.MaxIter, s.PeriodZ2, s.PeriodZ2Fx))
            return;

        // Both now hold the arrays: whichever builds next writes fresh ones.
        s.Source._refArraysShared = true;
        _refArraysShared = true;
        _refZr = s.Zr; _refZi = s.Zi; _refZrLo = s.ZrLo; _refZiLo = s.ZiLo;
        _refZrX2 = s.ZrX2; _refZiX2 = s.ZiX2; _refZrX3 = s.ZrX3; _refZiX3 = s.ZiX3;
        _refZrX4 = s.ZrX4; _refZiX4 = s.ZiX4; _refZrX5 = s.ZrX5; _refZiX5 = s.ZiX5;
        _refZrX6 = s.ZrX6; _refZiX6 = s.ZiX6; _refZrX7 = s.ZrX7; _refZiX7 = s.ZiX7;
        _refLimbs = s.Limbs;
        _refOrbitLen = s.RefLen;
        _refOrbitGen++;   // this calculator's tables are rebuilt on the adopted orbit
        _refCxHi = s.Cx0; _refCxLo = s.Cx1; _refCx2 = s.Cx2; _refCx3 = s.Cx3;
        _refCx4 = s.Cx4; _refCx5 = s.Cx5; _refCx6 = s.Cx6; _refCx7 = s.Cx7;
        _refCyHi = s.Cy0; _refCyLo = s.Cy1; _refCy2 = s.Cy2; _refCy3 = s.Cy3;
        _refCy4 = s.Cy4; _refCy5 = s.Cy5; _refCy6 = s.Cy6; _refCy7 = s.Cy7;
        _refExact = s.Exact;
        _refExactPrec = s.ExactPrec;
        _refCachedMaxIter = s.MaxIter;
        _refCachedEscaped = s.Escaped;
        _refPeriod = s.Period;
        _refPeriodZ2 = s.PeriodZ2;
        _refPeriodZ2Fx = s.PeriodZ2Fx;
        MaxUsefulZoomLog10 = s.MaxUsefulZoomLog10;
        _refCachedTier = s.Tier;
        _refAdoptions++;
    }
}
