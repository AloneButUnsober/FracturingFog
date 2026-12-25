// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1940 (epic #1253, the part D8 left out) — λ·sin z, λ·cos z and λ·exp z past double: from
// DeepZoomThreshold the frame renders on the perturbation engine (Engine/Perturbation) with EntirePlan: a
// BigFloatMath reference (#1914), a step built on the reference's own f′(Z), and the escape on one axis.
// Below the threshold nothing changes. Design: Docs/Technical/Deep-Zoom-All-Families-DesignPlan.md (#1940).
//
// The smooth count needs the axis on both sides of the crossing. The engine hands over z one step before it
// (ExitSink), modulo 2π along the periodic axis, and the last step is taken again here with the double
// loop's own Eval. So a pixel's colour comes from the same numbers as the double loop's.

using System;
using System.Threading;
using FracturingFog.FFMath;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Perturbation;

namespace FracturingFog;

public sealed partial class TranscendentalJuliaCalculator : IDeepCentre, IDeepZoom, FracturingFog.Render.IPrecisionLabelSource
{
    /// <summary>#1940 — the switch to the engine: EscapeTimeCalculator's. The double loop still resolves
    /// pixels here, so the two agree at the switch.</summary>
    public const double DeepZoomThreshold = EscapeTimeCalculator.DeepZoomThreshold;

    /// <summary>#1940 — false keeps the double loop at any zoom (tests compare them).</summary>
    public bool AllowPerturbation { get; set; } = true;

    /// <summary>"SP", or "PT" when the last frame ran on the perturbation engine.</summary>
    public string LastPrecisionLabel { get; private set; } = "SP";

    /// <summary>The engine's diagnostics for the last deep frame.</summary>
    public PerturbationStats LastPerturbationStats { get; private set; }

    // ── IDeepCentre: the double head is CenterX / CenterY; the tail limbs and the exact centre are
    //    kept while the head is unchanged since SetDeepCentre (a writer of CenterX alone moved the view). ──
    private DeepComplex _deep;
    private double _deepStampX = double.NaN, _deepStampY = double.NaN;
    private ExactCentre? _deepExact;

    public void SetDeepCentre(DeepComplex centre, ExactCentre? exact)
    {
        CenterX = centre.Re.X0; CenterY = centre.Im.X0;
        _deep = centre; _deepStampX = CenterX; _deepStampY = CenterY;
        _deepExact = exact;
    }

    private bool DeepCurrent => _deepStampX.Equals(CenterX) && _deepStampY.Equals(CenterY);

    public DeepComplex GetDeepCentre() => DeepCurrent ? _deep : new DeepComplex(new OD(CenterX), new OD(CenterY));

    public ExactCentre? CenterExact => DeepCurrent ? _deepExact : null;

    // ── IDeepZoom ──
    private double _zoomLog10 = double.NaN, _zoomLog10Stamp;

    public double ZoomLog10 => !double.IsNaN(_zoomLog10) && _zoomLog10Stamp.Equals(Zoom) ? _zoomLog10 : Math.Log10(Zoom);

    public void SetZoomLog10(double log10)
    {
        Zoom = FracturingFog.ViewState.ZoomLog.FromLog10(log10);
        _zoomLog10 = log10;
        _zoomLog10Stamp = Zoom;
    }

    // The plan, per (f, λ, R).
    private (TranscendentalMap Map, double Re, double Im, double Bail, EntirePlan Plan)? _plan;

    private EntirePlan PlanFor(TranscendentalMap map, double re, double im, double bail)
    {
        if (_plan is { } k && k.Map == map && k.Re.Equals(re) && k.Im.Equals(im) && k.Bail.Equals(bail)) return k.Plan;
        var plan = new EntirePlan(map, re, im, bail);
        _plan = (map, re, im, bail, plan);
        return plan;
    }

    private bool TryCalculateDeep(TranscendentalMap kind, double lambdaR, double lambdaI, double bailAxis, int maxIt, IColorMap map, CancellationToken ct)
    {
        LastPrecisionLabel = "SP";
        if (!AllowPerturbation || !(Zoom >= DeepZoomThreshold)) return false;
        double zl = ZoomLog10;
        int prec = BigFloat.PrecisionForZoom(zl);
        var centre = CenterExact is { } e ? e.WithPrecision(prec) : ExactCentre.FromDeep(GetDeepCentre(), prec);
        double scale = (3.5 / Math.Max(Width, Height)) / Zoom;
        // Past double: the pixel as a FloatExp, and dz/dz₀ in the distance unit 2^ue (MandelbrotCalculator's
        // #1783; 0 below ~1e27), which WriteEscaped turns back into complex-plane units.
        double pxLog10 = Math.Log10(3.5 / Math.Max(Width, Height)) - zl;
        FloatExp? pixelFx = pxLog10 < -280 ? FloatExp.FromLog10(pxLog10) : null;
        int ue = MandelbrotCalculator.DistanceUnit(scale, pxLog10).Exp2;
        double eps = FractalParameters.BlaTolerance > 0 && double.IsFinite(FractalParameters.BlaTolerance)
            ? Math.Min(FractalParameters.BlaTolerance, PerturbationEngine.DefaultBlaEpsilon) : PerturbationEngine.DefaultBlaEpsilon;
        double logBail = Math.Log(bailAxis);
        byte[]? aaMask = PixelMask is { } pm && pm.Length == Width * Height ? pm : null;

        LastPerturbationStats = PerturbationEngine.Render(PlanFor(kind, lambdaR, lambdaI, bailAxis), centre, scale, Width, Height, maxIt,
            static (_, _, _, _, _, _) => { }, ct, marked: aaMask != null ? i => aaMask[i] != 0 : null, blaEpsilon: eps,
            pixelScale: pixelFx, derivExp2: ue,
            exitSink: (idx, iter, zr, zi, pr, pi, dr, di) =>
            {
                if (iter >= maxIt) { WriteInSet(idx, maxIt, map); return; }
                double prev = AxisValue(kind, zr, zi);
                if (iter > 0)
                {
                    prev = AxisValue(kind, pr, pi);
                    Eval(kind, pr, pi, out double fr, out double fi, out _, out _);
                    ComplexMul(lambdaR, lambdaI, fr, fi, out zr, out zi);
                }
                WriteEscaped(idx, iter, prev, AxisValue(kind, zr, zi), logBail, zr, zi, dr, di, maxIt, map, ue);
            });
        LastPrecisionLabel = "PT";
        return true;
    }
}
