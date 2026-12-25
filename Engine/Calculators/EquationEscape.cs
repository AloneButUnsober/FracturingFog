// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2127 — reading an escaped pixel of an equation-language calculator (User Equation, Sandbox, Compile & Load).
//
// 1. A step that leaves double range. The orbit goes from about 1 to an infinity or a NaN in one step, so the
//    last step is evaluated once more in scaled numbers (ScaledEval), which keep log|z|, arg z and dz/dc.
//
// 2. A smooth count without a fixed degree. iter + 1 - log2 log2 |z| is continuous where |z| grows as |z|^2.
//    For cos(3z + 1)^(2n) + c no degree is right, and the count jumps at every band edge. The measured count
//    is David Makin's "calculated divergence" (Fractal Forums, "Smooth iteration alternative - new ?", May
//    2010; bibliography: makin-auto-power): the degree is taken from the pixel's own last two iterates,
//
//        s = iter + 1 - t,   t = ln(l(z_N) / l(B)) / ln(l(z_N) / l(z_N-1)),
//
//    with l = log|z| and B the bailout radius. On the edge |z_N-1| = B gives t = 1 on one side, |z_N| = B
//    gives t = 0 on the other, one iteration apart: the same s, whatever the map. Two changes here:
//    l(z) = (1/2) ln(2 + |z|^2), which is log|z| for large z but stays positive and smooth down to z = 0 (a
//    one-step escape starts there; with log|z| the measured degree is undefined for |z_N-1| <= 1), and the normal:
//
// 3. The normal is the direction in which s falls fastest. With a = ln l(z_N), b = ln l(z_N-1),
//    -grad s is a positive multiple of (1 - t) grad a + t grad b, and grad ln l(z) has the direction of
//    conj(z) dz/dc. The last normal and the one before it are blended by the same fraction, so the normal too
//    is continuous across a band edge; conj(z_N) dz_N alone is not, except for a power of z.

using System;
using System.Numerics;
using FracturingFog.Models;

namespace FracturingFog;

/// <summary>#2127 — the end of one orbit, as an equation calculator hands it over.</summary>
public struct EscapeOrbit
{
    /// <summary>N, the number of steps taken.</summary>
    public int Iter;
    public Complex C;
    /// <summary>z_N, z_N-1 and (for an equation that reads prev) z_N-2.</summary>
    public Complex Z, Z1, Z2;
    /// <summary>Their exact derivatives with respect to c (<see cref="Step"/> = 0).</summary>
    public Complex Dz, Dz1, Dz2;
    /// <summary>The finite-difference step h of a map with no exact derivative: <see cref="ZP"/>,
    /// <see cref="ZP1"/> and <see cref="ZP2"/> are the same iterates at c + h. 0 = the derivatives above.</summary>
    public double Step;
    public Complex ZP, ZP1, ZP2;
    /// <summary>False when the calculator follows no derivative: the normal stays flat.</summary>
    public bool HasDerivative;
}

/// <summary>#2127 — what the buffers and the colour map take from an escaped pixel. Every field is finite.</summary>
public struct EscapeReading
{
    public float Smooth, Nx, Ny, Zr, Zi, Dr, Di;
    /// <summary>The exterior distance estimate |z| ln|z| / (2 |dz/dc|), 0 without a derivative.</summary>
    public float Distance;
}

/// <summary>#2127 — reads escaped pixels of one equation at one bailout radius. Immutable; safe to share between
/// threads.</summary>
public sealed class EquationEscape
{
    private const double Ln2 = 0.693147180559945309417;
    private const double Floor = 2.0;               // l(z) = 1/2 ln(Floor + |z|^2)
    private const double LnHuge = 709.0;            // ln of about the largest double: a value with no better reading
    private const int FloatExp2 = 120;              // iterates past the float range are handed on at this scale

    private readonly SandboxExpression _step;
    private readonly SandboxExpression? _seed;
    private readonly double _lnB, _lnLB, _lnDegree;

    public EquationEscape(SandboxExpression step, SandboxExpression? seed, double bailout2, EquationSmoothing smoothing, bool replacesModulus)
    {
        _step = step; _seed = seed;
        _lnB = 0.5 * Math.Log(bailout2);
        _lnLB = LnL(_lnB);
        Measured = !replacesModulus && double.IsFinite(_lnLB) && UsesMeasured(smoothing, step);
        double degree = Measured && EquationShape.PolynomialDegree(step) is double d && d >= 2 ? d : 2;
        _lnDegree = Math.Log(degree);
    }

    /// <summary>The count and the normal use the measured degree. Never with a bailout condition that replaces the
    /// escape radius: the band edges then are not circles |z| = B.</summary>
    public bool Measured { get; }

    /// <summary>Auto measures the degree of a map with no fixed one: a power whose exponent changes along the orbit
    /// or over the frame.</summary>
    public static bool UsesMeasured(EquationSmoothing smoothing, SandboxExpression step)
        => smoothing == EquationSmoothing.Measured || (smoothing == EquationSmoothing.Auto && EquationShape.HasVaryingPower(step));

    // ln l for |z| = e^ln.
    private static double LnL(double ln)
        => Math.Log(ln > 300 ? ln : 0.5 * Math.Log(Floor + Math.Exp(2 * ln)));

    /// <summary>The degree-2 count, as every escape-time calculator has it, from ln|z|.</summary>
    private static double Quadratic(int iter, double ln)
        => iter + 1.0 - Math.Log2(Math.Max(1e-10, Math.Max(ln, 1e-10) / Ln2));

    /// <summary>The count of a pixel known only by its last iterate (the deep engine): with the polynomial's own
    /// degree in place of the measured one.</summary>
    public float SmoothByDegree(int iter, double lnAbs)
    {
        double t = (LnL(Math.Min(lnAbs, 1e300)) - _lnLB) / _lnDegree;
        return (float)(iter + 1.0 - Math.Clamp(t, 0, 1));
    }

    /// <summary>For an iterate inside the bailout radius, or not a number, whose value or derivative the double
    /// arithmetic lost on the way (infinity minus infinity, zero times infinity, 1/cos^2 with an infinite cos):
    /// take the last step again. True when it did pass the bailout radius; the orbit then ends there. Otherwise
    /// the iterate is put right in <paramref name="o"/>, and <paramref name="lost"/> says that it could not be:
    /// it has no meaning, or its derivative really is past double range.</summary>
    public bool Mend(ref EscapeOrbit o, out bool lost)
    {
        lost = false;
        bool fd = o.Step != 0;
        var (v, d) = LastStep(o, o.C, o.Z1, o.Dz1, o.Z2, o.Dz2);
        if (!v.IsNaN && v.LogAbs >= _lnB) return true;
        if (!Finite(o.Z))
        {
            if (!v.FitsDouble) { lost = true; return false; }
            o.Z = v.ToComplex();
        }
        if (!o.HasDerivative) return false;
        if (fd)
        {
            if (Finite(o.ZP)) return false;
            var p = LastStep(o, o.C + o.Step, o.ZP1, default, o.ZP2, default).Item1;
            if (p.FitsDouble) o.ZP = p.ToComplex(); else lost = true;
        }
        else if (!Finite(o.Dz))
        {
            if (d.FitsDouble) o.Dz = d.ToComplex(); else lost = true;
        }
        return false;
    }

    /// <summary>True when the iterate or what its derivative is made from needs <see cref="Mend"/>.</summary>
    public static bool Broken(double r2, Complex derivative)
        => double.IsNaN(r2) || !double.IsFinite(derivative.Real) || !double.IsFinite(derivative.Imaginary);

    private (ScaledComplex, ScaledComplex) LastStep(in EscapeOrbit o, Complex c, Complex z, Complex dz, Complex prev, Complex dprev)
    {
        if (o.Iter > 0) return ScaledEval.Step(_step, z, dz, c, o.Iter - 1, prev, dprev);
        return _seed != null ? ScaledEval.Step(_seed, Complex.Zero, Complex.Zero, c, 0) : (ScaledComplex.NaN, ScaledComplex.NaN);
    }

    private static bool Finite(Complex z) => double.IsFinite(z.Real) && double.IsFinite(z.Imaginary);
    private static bool FloatFinite(Complex z) => float.IsFinite((float)z.Real) && float.IsFinite((float)z.Imaginary);

    /// <summary>True when the plain formulas do not serve: the degree is measured, or z, dz/dc or their product
    /// (<paramref name="normalLength"/>, |z| |dz/dc|) left the range of the numbers that carry them.</summary>
    public bool Needed(Complex z, Complex dz, double normalLength)
        => Measured || !FloatFinite(z) || !FloatFinite(dz) || !double.IsFinite(normalLength);

    /// <summary>Read the pixel. <paramref name="plain"/> holds the plain formulas' values; without the measured
    /// degree the ones that are finite stay as they are.</summary>
    public EscapeReading Read(in EscapeOrbit o, in EscapeReading plain, double normalLength)
    {
        var r = plain;
        bool fd = o.Step != 0;
        Complex dz = !o.HasDerivative ? Complex.Zero : fd ? (o.ZP - o.Z) / o.Step : o.Dz;

        ScaledComplex v, d;
        if (Finite(o.Z) && Finite(dz)) { v = ScaledComplex.Of(o.Z); d = ScaledComplex.Of(dz); }
        else
        {
            (v, d) = LastStep(o, o.C, o.Z1, o.Dz1, o.Z2, o.Dz2);
            if (!o.HasDerivative) d = ScaledComplex.Zero;
            else if (fd)   // dz/z = ln(z(c + h) / z(c)) / h: the difference of the logarithms, not of the values
                d = v * (LastStep(o, o.C + o.Step, o.ZP1, default, o.ZP2, default).Item1 / v).Log() * ScaledComplex.Of(1 / o.Step);
        }
        double ln = v.IsNaN ? LnHuge : v.LogAbs;

        if (Measured)
        {
            double a = LnL(ln), t;
            var grad = Gradient(v, d, ln, a);
            if (o.Iter == 0) t = Math.Clamp((a - _lnLB) / Ln2, 0, 1);
            else
            {
                var z1 = ScaledComplex.Of(o.Z1);
                double ln1 = z1.LogAbs, b = LnL(ln1);
                t = a > b ? Math.Clamp((a - _lnLB) / (a - b), 0, 1) : 0;
                if (o.HasDerivative && t > 0)
                {
                    var d1 = ScaledComplex.Of(fd ? (o.ZP1 - o.Z1) / o.Step : o.Dz1);
                    var g1 = Gradient(z1, d1, ln1, b);
                    if (!g1.IsNaN) grad = grad * ScaledComplex.Of(1 - t) + g1 * ScaledComplex.Of(t);
                }
            }
            r.Smooth = (float)(o.Iter + 1.0 - t);
            Direction(grad, ref r);
        }
        else
        {
            if (!float.IsFinite(r.Smooth)) r.Smooth = (float)Quadratic(o.Iter, ln);
            if (!double.IsFinite(normalLength)) Direction(v.IsZero ? ScaledComplex.Zero : d / v, ref r);
        }
        if (!o.HasDerivative) { r.Nx = 0f; r.Ny = 0f; }
        r.Distance = DistanceEstimate(v, d, ln);

        // The colour maps and the histogram equaliser take z and dz/dc as floats. Past that range both are
        // divided by one power of two: arg z, arg dz and dz/z stay exact, |z| stays large.
        if (!FloatFinite(o.Z) || !FloatFinite(dz))
        {
            double cut = !v.IsNaN && v.E > FloatExp2 ? v.E - FloatExp2 : 0;
            (r.Zr, r.Zi) = ToFloats(v, cut);
            (r.Dr, r.Di) = ToFloats(d, cut);
        }
        return r;
    }

    /// <summary>Read a pixel of which only the last iterate is known: the perturbation engine's. dz/dc is in units
    /// of 2^<paramref name="derivExp2"/>. The measured count uses the polynomial's own degree. A dz/dc past
    /// the float range at depth goes to the colour map as before (infinite), as on the Mandelbrot route.</summary>
    public EscapeReading ReadLast(int iter, Complex z, Complex dz, int derivExp2, bool hasDerivative, in EscapeReading plain, double normalLength)
    {
        var r = plain;
        var v = ScaledComplex.Of(z);
        var d = hasDerivative ? ScaledComplex.Of(dz, derivExp2) : ScaledComplex.Zero;
        double ln = v.IsNaN ? LnHuge : v.LogAbs;
        if (Measured) r.Smooth = SmoothByDegree(iter, ln);
        else if (!float.IsFinite(r.Smooth)) r.Smooth = (float)Quadratic(iter, ln);
        if (hasDerivative && !double.IsFinite(normalLength)) Direction(v.IsZero ? ScaledComplex.Zero : d / v, ref r);
        r.Distance = DistanceEstimate(v, d, ln);
        if (!float.IsFinite(r.Zr) || !float.IsFinite(r.Zi))
        {
            double cut = !v.IsNaN && v.E > FloatExp2 ? v.E - FloatExp2 : 0;
            (r.Zr, r.Zi) = ToFloats(v, cut);
            (r.Dr, r.Di) = ToFloats(d, cut);
        }
        return r;
    }

    // grad ln l(z) as the complex number whose conjugate is the gradient: (dz/z) |z|^2 / (Floor + |z|^2) / l.
    private static ScaledComplex Gradient(ScaledComplex z, ScaledComplex dz, double ln, double lnL)
    {
        if (z.IsZero || dz.IsZero) return ScaledComplex.Zero;
        double weight = 1 / (1 + Floor * Math.Exp(-2 * ln));
        return dz / z * ScaledComplex.Of(weight * Math.Exp(-lnL));
    }

    // From log|z| and dz/z, so that it holds where z and dz/dc themselves do not fit.
    private static float DistanceEstimate(ScaledComplex z, ScaledComplex dz, double ln)
    {
        if (z.IsNaN || dz.IsNaN || dz.IsZero || !(ln > 0)) return 0f;
        double e = Math.Exp(Math.Log(0.5 * ln) - (dz / z).LogAbs);
        return e <= float.MaxValue ? (float)e : float.MaxValue;
    }

    private static void Direction(ScaledComplex g, ref EscapeReading r)
    {
        if (g.IsNaN || g.IsZero) { r.Nx = 0f; r.Ny = 0f; return; }
        double m = Complex.Abs(g.M);
        r.Nx = (float)(g.M.Real / m); r.Ny = (float)(-g.M.Imaginary / m);
    }

    private static (float, float) ToFloats(ScaledComplex x, double cut)
    {
        if (x.IsNaN) return (0f, 0f);
        int e = (int)Math.Clamp(x.E - cut, -2000, FloatExp2);
        return ((float)Math.ScaleB(x.M.Real, e), (float)Math.ScaleB(x.M.Imaginary, e));
    }
}
