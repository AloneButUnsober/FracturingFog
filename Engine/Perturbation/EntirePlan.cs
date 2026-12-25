// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1940 (epic #1253) — λ·sin z, λ·cos z and λ·exp z on the dynamic plane (z₀ = the pixel), for the
// perturbation engine (PerturbationEngine.Entire.cs). A user formula with these functions goes through
// R2Plan (#1913); these three maps need more than that plan gives, on three points.
//
// The escape is on one axis, |Im z| > R (sin, cos) or Re z > R (exp): an entire transcendental map comes
// back from any |z|, so its modulus says nothing. Inside that strip the other coordinate has no bound: one
// step from |Im z| = 49 is already ~1e21, where a double cannot tell sin z at all. The maps are 2π-periodic
// along it, so the reference is iterated in BigFloat and kept modulo 2π.
//
// The step is built on f′(Z), not on Z. With the addition theorems, and f″ = −f for sin and cos,
//     δ′ = f′(Z)·sin δ + f(Z)·(cos δ − 1)            δ′ = f(Z)·(e^δ − 1) for exp
//     f′(Z + δ) = f′(Z)·cos δ − f(Z)·sin δ            f′(Z + δ) = f(Z)·e^δ
// and f′(Z) comes from the BigFloat reference where it is small. Taken from Z in double it would be wrong
// near a critical point: that is π/2 + kπ for sin, which a double misses by 6e-17, so a frame that spans d
// there would carry an error of 1e-16/d, and past d = 1e-16 a wrong picture. For z^d + c the question does
// not come up, since its critical point 0 is a double. f′(Z) and δ carry their own exponents: a passage of
// the critical point squares δ, and one step of λ·e^z can shrink it by e^R.
//
// Once |δ| ≥ ~1e-3 the pixel goes on without the reference, in plain double (PerturbationEngine.Alone).

using System;
using System.Runtime.CompilerServices;
using FracturingFog.FFMath;

namespace FracturingFog.Perturbation;

/// <summary>#1940 — what a pixel's step from the reference point Z needs: f′(Z) = D·2^De and f(Z).</summary>
public readonly record struct EntireStep(double Dr, double Di, int De, double Fr, double Fi);

/// <summary>#1940 — λ·sin z, λ·cos z or λ·exp z on the dynamic plane, with
/// TranscendentalJuliaCalculator's escape: |Im z| &gt; <paramref name="exitAt"/> for sin and cos,
/// Re z &gt; <paramref name="exitAt"/> for exp, or no longer a number.</summary>
public sealed class EntirePlan(TranscendentalMap map, double lambdaRe, double lambdaIm, double exitAt) : IPerturbationPlan
{
    private readonly bool _exp = map == TranscendentalMap.Exp, _cos = map == TranscendentalMap.Cosine;
    private readonly double _lr = lambdaRe, _li = lambdaIm, _at = exitAt;

    /// <summary>|δ|² from which a pixel goes on alone (tests move it).</summary>
    public double AloneFrom2 { get; init; } = 1.0 / (1 << 20);   // |δ| ≥ ~1e-3

    /// <summary>Pauldelbrot's tolerance on |f′(z)|² / |f′(Z)|² (tests raise it to send every pixel on to
    /// direct iteration).</summary>
    public double GlitchTau2 { get; init; } = PerturbationEngine.GlitchTolerance2;

    public bool ParameterPlane => false;
    public bool CanRebase => false;
    public double Bailout2 => double.PositiveInfinity;   // the modulus is not tested: see Exits
    public (double Re, double Im) InitialDerivative => (1, 0);

    /// <summary>The coordinate the escape test reads.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double Axis(double zr, double zi) => _exp ? zr : Math.Abs(zi);

    /// <summary>Past the bailout, or overflowed (sinh and exp).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Exits(double zr, double zi) => !(Axis(zr, zi) <= _at) || !double.IsFinite(zr) || !double.IsFinite(zi);

    /// <summary>z as a double, modulo 2π along the axis the map is periodic on.</summary>
    public (double Re, double Im) Reduced(BigFloat zr, BigFloat zi, double a, double b, int prec)
    {
        if (_exp) { if (Math.Abs(b) > 64) b = BigFloatMath.ModTwoPi(zi, prec).ToDouble(); }
        else if (Math.Abs(a) > 64) a = BigFloatMath.ModTwoPi(zr, prec).ToDouble();
        return (a, b);
    }

    // ── double ──

    /// <summary>f(z) and f′(z).</summary>
    public void Eval(double x, double y, out double fr, out double fi, out double gr, out double gi)
    {
        if (_exp)
        {
            double e = Math.Exp(x);
            var (s, c) = Math.SinCos(y);
            (fr, fi) = (gr, gi) = Times(_lr, _li, (e * c, e * s));
            return;
        }
        var (sx, cx) = Math.SinCos(x);
        double sh = Math.Sinh(y), ch = Math.Sqrt(1 + sh * sh);
        if (Math.Abs(sh) > 1e150) ch = Math.Abs(sh);   // where sh² would overflow
        var sin = Times(_lr, _li, (sx * ch, cx * sh));
        var cos = Times(_lr, _li, (cx * ch, -sx * sh));
        if (_cos) { (fr, fi) = cos; gr = -sin.Item1; gi = -sin.Item2; }
        else { (fr, fi) = sin; (gr, gi) = cos; }
    }

    private (double, double) Derivative(double x, double y)
    {
        Eval(x, y, out _, out _, out double gr, out double gi);
        return (gr, gi);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (double, double) Times(double a, double b, (double R, double I) z)
        => b == 0 ? (a * z.R, a * z.I) : (a * z.R - b * z.I, a * z.I + b * z.R);

    // ── the reference ──

    public void RefStep(ref BigFloat zr, ref BigFloat zi, BigFloat cr, BigFloat ci, int prec)
        => (zr, zi) = TimesLambda(_exp ? BigFloatMath.CExp(zr, zi, prec) : _cos ? BigFloatMath.CCos(zr, zi, prec) : BigFloatMath.CSin(zr, zi, prec), prec);

    private (BigFloat, BigFloat) TimesLambda((BigFloat R, BigFloat I) z, int prec)
    {
        var a = BigFloat.FromDouble(_lr, prec);
        if (_li == 0) return (BigFloat.Mul(a, z.R, prec), BigFloat.Mul(a, z.I, prec));
        var b = BigFloat.FromDouble(_li, prec);
        return (BigFloat.Sub(BigFloat.Mul(a, z.R, prec), BigFloat.Mul(b, z.I, prec), prec),
                BigFloat.Add(BigFloat.Mul(a, z.I, prec), BigFloat.Mul(b, z.R, prec), prec));
    }

    /// <summary>The step's constants at the reference point z (as doubles, reduced: a, b), f(z) = n.</summary>
    public EntireStep StepAt(double a, double b, BigFloat zr, BigFloat zi, BigFloat nr, BigFloat ni, int prec)
    {
        double fr = nr.ToDouble(), fi = ni.ToDouble();
        if (_exp) return Scaled(nr, ni, fr, fi);
        var (dr, di) = Derivative(a, b);
        // By a critical point: cos z or sin z in double keeps 1e-16, not 1e-16 of a small value.
        if (!(dr * dr + di * di < (_lr * _lr + _li * _li) * (1.0 / (1 << 20)))) return new EntireStep(dr, di, 0, fr, fi);
        var (r, i) = TimesLambda(_cos ? BigFloatMath.CSin(zr, zi, prec) : BigFloatMath.CCos(zr, zi, prec), prec);
        return _cos ? Scaled(-r, -i, fr, fi) : Scaled(r, i, fr, fi);
    }

    // D = (x, y), with an exponent of its own only below double's comfortable range.
    private static EntireStep Scaled(BigFloat x, BigFloat y, double fr, double fi)
    {
        FloatExp u = x.ToFloatExp(), v = y.ToFloatExp();
        long e = Math.Max(u.M == 0 ? long.MinValue : u.E, v.M == 0 ? long.MinValue : v.E);
        if (e >= -900) return new EntireStep(x.ToDouble(), y.ToDouble(), 0, fr, fi);
        if (e < -1_000_000) return new EntireStep(0, 0, 0, fr, fi);   // 0, or as good: no orbit grows by 10^300000
        return new EntireStep(u.ScaleB(-e).ToDouble(), v.ScaleB(-e).ToDouble(), (int)e, fr, fi);
    }

    // ── the pixel ──

    /// <summary>One step of the pixel at Z + δ, δ = d·2^s with |δ| &lt; ~1e-3 (s = 0, or |δ| &lt; ~2^−200):
    /// δ′ = n·2^ns and f′(Z + δ) = g·2^ge. True when the pixel is much nearer to a critical point than the
    /// reference is (Pauldelbrot's test on f′): then g and n cancelled.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Step(in EntireStep e, double dr, double di, int s,
                     out double nr, out double ni, out int ns, out double gr, out double gi, out int ge)
    {
        double Dr = e.Dr, Di = e.Di;
        if (_exp)
        {
            double xr = dr, xi = di;   // e^δ − 1, in units of 2^s
            ns = s + e.De; ge = e.De;
            if (s == 0)
            {
                // δ(1 + δ/2(1 + δ/3(1 + δ/4(1 + δ/5))))
                double hr = 1 + dr * 0.2, hi = di * 0.2;
                Horner(ref hr, ref hi, dr, di, 0.25);
                Horner(ref hr, ref hi, dr, di, 1.0 / 3);
                Horner(ref hr, ref hi, dr, di, 0.5);
                xr = dr * hr - di * hi; xi = dr * hi + di * hr;
                gr = Dr + (Dr * xr - Di * xi); gi = Di + (Dr * xi + Di * xr);
            }
            else { gr = Dr; gi = Di; }
            nr = Dr * xr - Di * xi; ni = Dr * xi + Di * xr;
            return false;   // |f′(z)| = |f′(Z)|·e^{Re δ}
        }
        if (s == 0)
        {
            if (e.De != 0) { Dr = Math.ScaleB(Dr, e.De); Di = Math.ScaleB(Di, e.De); }   // far below f(Z)·δ here
            double ur = dr * dr - di * di, ui = 2 * dr * di;   // u = δ²
            // sin δ = δ(1 − u/6(1 − u/20)), cos δ − 1 = −u/2(1 − u/12(1 − u/30))
            double ar = 1 - ur * 0.05, ai = -ui * 0.05;
            Horner(ref ar, ref ai, ur, ui, -1.0 / 6);
            double sr = dr * ar - di * ai, si = dr * ai + di * ar;
            double br = 1 - ur * (1.0 / 30), bi = -ui * (1.0 / 30);
            Horner(ref br, ref bi, ur, ui, -1.0 / 12);
            double kr = -0.5 * (ur * br - ui * bi), ki = -0.5 * (ur * bi + ui * br);
            nr = Dr * sr - Di * si + (e.Fr * kr - e.Fi * ki);
            ni = Dr * si + Di * sr + (e.Fr * ki + e.Fi * kr);
            gr = Dr + (Dr * kr - Di * ki) - (e.Fr * sr - e.Fi * si);
            gi = Di + (Dr * ki + Di * kr) - (e.Fr * si + e.Fi * sr);
            ns = ge = 0;
            return gr * gr + gi * gi < GlitchTau2 * (Dr * Dr + Di * Di);
        }
        // |δ| < 2^−200: f′(Z + δ) = f′(Z) − f(Z)·δ, δ′ = δ·(f′(Z) − f(Z)·δ/2), in units of the larger term.
        int ld = Dr == 0 && Di == 0 ? int.MinValue : e.De + Math.ILogB(Math.Max(Math.Abs(Dr), Math.Abs(Di)));
        int E = Math.Max(s, ld);
        double wr = Math.ScaleB(Dr, e.De - E), wi = Math.ScaleB(Di, e.De - E), q = Math.ScaleB(1.0, s - E);
        double fr = (e.Fr * dr - e.Fi * di) * q, fi = (e.Fr * di + e.Fi * dr) * q;
        gr = wr - fr; gi = wi - fi; ge = E;
        double mr = wr - 0.5 * fr, mi = wi - 0.5 * fi;
        nr = dr * mr - di * mi; ni = dr * mi + di * mr; ns = s + E;
        return gr * gr + gi * gi < GlitchTau2 * (wr * wr + wi * wi);
    }

    // h ← 1 + k·x·h
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Horner(ref double hr, ref double hi, double xr, double xi, double k)
    {
        double r = 1 + k * (xr * hr - xi * hi);
        hi = k * (xr * hi + xi * hr);
        hr = r;
    }

    /// <summary>The skip over one step: A = f′(Z), and the radius in which the dropped f(Z)·δ²/2 stays below
    /// ε of f′(Z)·δ, δ³ below the same, and the pixel cannot leave the strip the reference is in.</summary>
    public Bla Level0(in EntireStep e, double zr, double zi, double epsilon)
    {
        double d = Math.Sqrt(e.Dr * e.Dr + e.Di * e.Di), f = Math.Sqrt(e.Fr * e.Fr + e.Fi * e.Fi);
        double r = Math.Min(Math.Min(epsilon * d / f, Math.Sqrt(epsilon)), _at - Axis(zr, zi));
        if (e.De != 0 || !(d > 1e-60) || !(r > 0)) r = 0;   // 1e-60: no product of skips underflows
        return new Bla(e.Dr, e.Di, 0, 0, r * r, 1);
    }

    // ── IPerturbationPlan in terms of Z alone (the engine's own loop for this plan uses the forms above) ──

    public bool IsGlitch(double zr, double zi, double Zr, double Zi, double cr, double ci, double tau2)
    {
        var (a, b) = Derivative(zr, zi); var (c, d) = Derivative(Zr, Zi);
        return a * a + b * b < tau2 * (c * c + d * d);
    }

    private EntireStep At(double zr, double zi)
    {
        Eval(zr, zi, out double fr, out double fi, out double dr, out double di);
        return new EntireStep(dr, di, 0, fr, fi);
    }

    public void DeltaStep(double zr, double zi, double cr, double ci, ref double dr, ref double di, double er, double ei)
    {
        Step(At(zr, zi), dr, di, 0, out double nr, out double ni, out _, out _, out _, out _);
        dr = nr; di = ni;
    }

    public void DerivStep(double zr, double zi, double cr, double ci, ref double dvr, ref double dvi)
    {
        var (a, b) = Derivative(zr, zi);
        double r = a * dvr - b * dvi; dvi = a * dvi + b * dvr; dvr = r;
    }

    public void DerivStepScaled(double zr, double zi, double cr, double ci, ref double dvr, ref double dvi, double cWeight)
        => DerivStep(zr, zi, cr, ci, ref dvr, ref dvi);   // no ∂f/∂c on the dynamic plane

    public Bla Level0(double zr, double zi, double cr, double ci, double epsilon) => Level0(At(zr, zi), zr, zi, epsilon);
}
