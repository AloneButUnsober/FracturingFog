// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2183 (spike, epic #850): parabolic implosion beyond the quadratic family. A parabolic germ with its résidu itératif,
// the Fatou coordinates from the formal series, the Lavaurs map without tables, and an escape-time loop that jumps
// through the parabolic gate. Prototype only: driven by ParabolicGateProbe.cs.
// Report: Docs/Technical/Parabolic-Beyond-Quadratic-Spike.md.
//
// Sources. Résidu itératif: J. Écalle's term, definition and the normal form z(1 + a z^N + b z^2N) -> b/a^2 read in
// X. Buff, A. L. Epstein, A parabolic Pommerenke-Levin-Yoccoz inequality, Fund. Math. 172, 2002, pages 2-3. Holomorphic
// index and its sum over the sphere: J. Milnor, Dynamics in One Complex Variable, arXiv:math/9201272, §9. Solving the
// series term by term, and using it from a radius on instead of a long orbit: O. E. Lanford III, M. Yampolsky, The fixed
// point of the parabolic renormalization operator, arXiv:1108.2801, Prop. 2.14, Thm 2.15 and §5.2. The limit theorem:
// P. Lavaurs, thesis, 1989; A. Douady, 1994; M. Shishikura, Bifurcation of parabolic fixed points, 2000 (not read).

using System;
using System.Collections.Generic;
using System.Numerics;

namespace FracturingFog.Parabolic;

/// <summary>A germ <c>w + a w² + b w³ + …</c> with one attracting and one repelling petal. <see cref="Scaled"/> holds the
/// coefficients of <c>W, W², …</c> after <c>W = a w</c>, so the first two are 1.</summary>
internal sealed class ParabolicGerm
{
    public Complex A { get; }
    public Complex B { get; }
    public Complex[] Scaled { get; }
    /// <summary>Résidu itératif, 1 − b/a² for this kind of germ (Buff and Epstein, Definition 1 with N = 1).</summary>
    public Complex Beta => 1 - Scaled[2];

    /// <param name="taylor">Coefficients of w, w², …; the first has to be 1.</param>
    public ParabolicGerm(IReadOnlyList<Complex> taylor)
    {
        A = taylor[1]; B = taylor.Count > 2 ? taylor[2] : Complex.Zero;
        Scaled = new Complex[Math.Max(3, taylor.Count)];
        Complex scale = 1;
        for (int j = 0; j < taylor.Count; j++, scale /= A) Scaled[j] = taylor[j] * scale;
        Scaled[0] = 1; Scaled[1] = 1;
    }

    /// <summary>The coefficients of <c>c_1 / Z, c_2 / Z², …</c> in the formal Fatou coordinate
    /// <c>Z − β log Z + Σ c_k Z^−k</c>, <c>Z = −1/W</c>, from <c>ψ(F) = ψ + 1</c> order by order.</summary>
    public Complex[] FatouSeries(int terms)
    {
        int n = terms + 3;
        var p = new Complex[n];                                   // F(W) = W P(W), as a series in x = 1/Z = −W
        for (int j = 0; j < n && j < Scaled.Length; j++) p[j] = (j & 1) == 0 ? Scaled[j] : -Scaled[j];
        var inverse = new Complex[n]; var log = new Complex[n];
        inverse[0] = 1;
        for (int k = 1; k < n; k++)
        {
            Complex s = 0, t = 0;
            for (int j = 1; j <= k; j++) s += p[j] * inverse[k - j];
            for (int j = 1; j < k; j++) t += j * log[j] * p[k - j];
            inverse[k] = -s; log[k] = p[k] - t / k;
        }
        var e = new Complex[n];                                   // what is left of ψ(F) − ψ − 1
        for (int k = 1; k < n - 1; k++) e[k] = inverse[k + 1] + Beta * log[k];
        var c = new Complex[terms];
        var power = new Complex[n]; power[0] = 1;
        for (int k = 1; k <= terms; k++)
        {
            var next = new Complex[n];
            for (int i = 0; i < n; i++) for (int j = 0; j + i < n; j++) next[i + j] += power[i] * p[j];
            power = next;
            c[k - 1] = e[k + 1] / k;                              // P^k = 1 − k x + …
            for (int i = 1; i + k < n - 1; i++) e[k + i] += c[k - 1] * power[i];
        }
        return c;
    }
}

/// <summary><c>z^d + c</c> at a cusp of the main component of the Multibrot set: multiplier exactly 1.</summary>
internal sealed class MultibrotCusp
{
    public int Degree { get; }
    public Complex Z { get; }
    public Complex C { get; }
    public ParabolicGerm Germ { get; }

    /// <param name="branch">0 … d − 2. A symmetry of the family turns one cusp into the next, so the scaled germ does not
    /// depend on it.</param>
    public MultibrotCusp(int degree, int branch = 0)
    {
        Degree = degree;
        double turn = 2 * Math.PI * branch / (degree - 1);
        Z = Complex.FromPolarCoordinates(Math.Pow(degree, -1.0 / (degree - 1)), turn);
        C = Z * (degree - 1) / degree;                            // z − z^d with z^(d−1) = 1/d
        var t = new Complex[degree];
        double binomial = degree;
        Complex power = 1.0 / degree;                             // z^(d−1), then z^(d−2), …
        for (int j = 1; j <= degree; j++)
        {
            t[j - 1] = binomial * power;
            power /= Z; binomial = binomial * (degree - j) / (j + 1);
        }
        t[0] = 1;
        Germ = new ParabolicGerm(t);
    }

    public static double Residue(int degree) => (degree + 1.0) / (3.0 * (degree - 1));

    /// <summary>The scaled germ coordinate: <c>W = (d − 1)/2 · (z/z* − 1)</c>.</summary>
    public Complex ToGerm(Complex z) => (z / Z - 1) * (0.5 * (Degree - 1));
    public Complex FromGerm(Complex w) => Z * (1 + w * (2.0 / (Degree - 1)));

    /// <summary>The number of steps one passage through the open gate takes for a nearby c, a complex number:
    /// <c>P = iπ (1/log λ₊ − 1/log λ₋)</c> from the multipliers of the two fixed points that z* splits into, Re P &gt; 0.
    /// <c>f_c^n → Φ_rep⁻¹ ∘ T(n − P) ∘ Φ_att</c>; the engine's phase is <c>α = n − P − 1</c>. For d = 2, P = π/√(c − 1/4)
    /// up to O(ε).</summary>
    public Complex GatePeriod(Complex c)
    {
        Complex delta = (c - C) * Germ.A;                         // W ↦ F(W) + δ
        Complex Split(Complex w)
        {
            for (int i = 0; i < 50; i++)
            {
                Complex value = 0, slope = 0;
                for (int j = Degree - 1; j >= 1; j--) { value = value * w + Germ.Scaled[j]; slope = slope * w + (j + 1) * Germ.Scaled[j]; }
                Complex step = (value * w * w + delta) / (slope * w);
                w -= step;
                if (step.Magnitude < 1e-17 * w.Magnitude) break;
            }
            Complex excess = 0;                                   // λ − 1, without the cancellation
            for (int j = Degree - 1; j >= 1; j--) excess = excess * w + (j + 1) * Germ.Scaled[j];
            return 1 / Log1P(excess * w);
        }
        Complex root = Complex.Sqrt(-delta);
        Complex p = Complex.ImaginaryOne * Math.PI * (Split(root) - Split(-root));
        return p.Real < 0 ? -p : p;
    }

    /// <summary>The parameter where the fixed point has multiplier e^(2πiθ): the boundary of the main component.</summary>
    public Complex Boundary(double theta)
    {
        Complex z = Z * Complex.FromPolarCoordinates(1, 2 * Math.PI * theta / (Degree - 1));
        return z * (1 - Complex.FromPolarCoordinates(1, 2 * Math.PI * theta) / Degree);
    }

    private static Complex Log1P(Complex x) => x.Magnitude > 1e-3 ? Complex.Log(1 + x)
        : x * (1 - x * (1.0 / 2 - x * (1.0 / 3 - x * (1.0 / 4 - x * (1.0 / 5 - x * (1.0 / 6 - x / 7))))));
}

/// <summary>Both Fatou coordinates and the way through the gate, for one germ.</summary>
internal sealed class ParabolicGate
{
    public const double MaxRadius = 400;
    private readonly double[] _fr, _fi, _cr, _ci;                 // F(W)/W and the series, highest power first
    private readonly double _betaR, _betaI;
    private readonly bool _real;

    public ParabolicGerm Germ { get; }
    /// <summary>|Z| from which the series is used; infinite when the germ is too close to a₂ = 0.</summary>
    public double Radius { get; }
    /// <summary>The largest |ψ(F) − ψ − 1| found on the circle |Z| = Radius, both petals.</summary>
    public double Residual { get; }
    public bool Usable => Residual < 1e-11;

    /// <param name="slip">Added to β, to see that a wrong one is noticed.</param>
    public ParabolicGate(ParabolicGerm germ, int terms = 16, double radius = 0, double slip = 0)
    {
        Germ = germ;
        int m = germ.Scaled.Length;
        while (m > 2 && germ.Scaled[m - 1] == Complex.Zero) m--;
        _fr = new double[m]; _fi = new double[m];
        for (int j = 0; j < m; j++) { _fr[m - 1 - j] = germ.Scaled[j].Real; _fi[m - 1 - j] = germ.Scaled[j].Imaginary; }
        Complex[] c = germ.FatouSeries(terms);
        _cr = new double[terms]; _ci = new double[terms];
        for (int k = 0; k < terms; k++) { _cr[terms - 1 - k] = c[k].Real; _ci[terms - 1 - k] = c[k].Imaginary; }
        _betaR = germ.Beta.Real + slip; _betaI = germ.Beta.Imaginary;
        _real = Array.TrueForAll(_fi, x => x == 0) && Array.TrueForAll(_ci, x => x == 0) && _betaI == 0;
        if (radius > 0) { Radius = radius; Residual = Check(radius); return; }
        // Residual · |Z| and not the residual alone: a wrong β leaves δβ/Z in one step but δβ log Z in Φ, so a large radius
        // would hide it. The second term is rounding.
        for (radius = 8; radius <= MaxRadius; radius *= 1.25)
            if ((Residual = Check(radius)) * radius < 3e-13 + 1e-15 * radius * radius) { Radius = radius; return; }
        Radius = double.PositiveInfinity;
    }

    private double Check(double r)
    {
        double worst = 0;
        for (int i = -8; i <= 8; i++)
            foreach (bool repelling in new[] { false, true })
            {
                Complex z = Complex.FromPolarCoordinates(r, i * Math.PI / 16) * (repelling ? -1 : 1);
                Complex w = -1 / z;
                Complex d = Psi(-1 / F(w), repelling) - Psi(z, repelling) - 1;
                worst = Math.Max(worst, double.IsFinite(d.Real) ? d.Magnitude : double.PositiveInfinity);
            }
        return worst;
    }

    public Complex F(Complex w)
    {
        double x = w.Real, y = w.Imaginary, r = _fr[0], s = _fi[0];
        for (int j = 1; j < _fr.Length; j++) (r, s) = (r * x - s * y + _fr[j], r * y + s * x + _fi[j]);
        return new Complex(r * x - s * y, r * y + s * x);
    }

    /// <summary>ψ(Z) = Z − β log(±Z) + Σ c_k Z^−k, principal logarithms: +Z attracting, −Z repelling (as #934).</summary>
    public Complex Psi(Complex z, bool repelling)
    {
        Complex sum = Tail(z), log = Complex.Log(repelling ? -z : z);
        return z - (_real ? new Complex(_betaR * log.Real, _betaR * log.Imaginary) : new Complex(_betaR, _betaI) * log) + sum;
    }

    private Complex Tail(Complex z)
    {
        double n = 1 / (z.Real * z.Real + z.Imaginary * z.Imaginary), x = z.Real * n, y = -z.Imaginary * n, r = _cr[0], s = _ci[0];
        for (int j = 1; j < _cr.Length; j++) (r, s) = (r * x - s * y + _cr[j], r * y + s * x + _ci[j]);
        return new Complex(r * x - s * y, r * y + s * x);
    }

    private Complex Slope(Complex z)
    {
        Complex x = 1 / z, s = 0;
        int n = _cr.Length;
        for (int j = 0; j < n; j++) s = s * x + (n - j) * new Complex(_cr[j], _ci[j]);
        return 1 - Germ.Beta * x - s * x * x;
    }

    /// <summary>True when the series can take over: W is in the attracting petal and |Z| is past the radius.</summary>
    public bool InPetal(Complex w)
    {
        double n = w.Real * w.Real + w.Imaginary * w.Imaginary;
        return w.Real <= 0 && n * Radius * Radius <= 1;           // Re Z ≥ 0, |Z| ≥ Radius
    }

    /// <summary>The attracting Fatou coordinate; NaN when the orbit does not reach the petal.</summary>
    public Complex PhiAtt(Complex w, int limit = 100_000)
    {
        for (int k = 0; k < limit; k++)
        {
            if (InPetal(w)) return Psi(-1 / w, false) - k;
            w = F(w);
            if (!(w.Real * w.Real + w.Imaginary * w.Imaginary < 1e12)) break;
        }
        return new Complex(double.NaN, double.NaN);
    }

    /// <summary>The point of the repelling petal with ψ = <paramref name="s"/>, for Re s ≤ −Radius − a few.</summary>
    public Complex FromRepelling(Complex s)
    {
        Complex z = s + Germ.Beta * Complex.Log(-s);
        for (int i = 0; i < 20; i++)
        {
            Complex step = (Psi(z, true) - s) / Slope(z);
            z -= step;
            if (step.Magnitude < 1e-15 * z.Magnitude) break;
        }
        return -1 / z;
    }

    /// <summary>Steps to hold back so that the series is valid at σ − m.</summary>
    public int Hold(double re) => (int)Math.Ceiling(re + Radius + 4 + Math.Abs(_betaR) * Math.Log(Radius));

    /// <summary>The Lavaurs map f ∘ Φ_rep⁻¹ ∘ T_α ∘ Φ_att in the scaled germ coordinate.</summary>
    public Complex Lavaurs(Complex w, Complex alpha)
    {
        Complex sigma = PhiAtt(w) + alpha;
        if (!double.IsFinite(sigma.Real)) return sigma;
        int m = Math.Max(0, Hold(sigma.Real));
        w = FromRepelling(sigma - m);
        for (int j = 0; j <= m; j++) w = F(w);
        return w;
    }
}

/// <summary>What the loop found for one point: whether it got away, the number of f_c steps to escape, a smooth version of
/// it, and how often the orbit went through the gate. The count depends on Re P, so it can be negative when P is given
/// near 0: only P mod 1 matters to the set itself.</summary>
internal readonly record struct GateEscape(bool Escaped, long Steps, double Smooth, int Gates, int Work);

/// <summary>The filled Lavaurs set as an escape-time picture. Instead of the P steps through a nearly closed gate the
/// orbit takes one jump.</summary>
internal static class LavaursEscape
{
    public const double Bailout = 100;

    public static GateEscape At(MultibrotCusp cusp, ParabolicGate gate, Complex z, Complex period, int maxGates, int maxWork = 20_000)
    {
        Complex w = cusp.ToGerm(z);
        double unit = 2.0 / (cusp.Degree - 1), size = cusp.Z.Magnitude;
        long steps = 0; int gates = 0;
        double limit = Bailout / size;
        for (int work = 0; work < maxWork; work++)
        {
            double zr = 1 + unit * w.Real, zi = unit * w.Imaginary, m2 = zr * zr + zi * zi;
            if (m2 > limit * limit)
                return new(true, steps, steps + 1 - Math.Log(0.5 * Math.Log(m2 * size * size) / Math.Log(Bailout)) / Math.Log(cusp.Degree), gates, work);
            if (gate.InPetal(w))
            {
                if (++gates > maxGates) return new(false, 0, 0, gates, work);
                Complex s = gate.Psi(-1 / w, false) - period;
                int n = -gate.Hold(s.Real);                       // s + n is where the series is valid again
                w = gate.FromRepelling(s + n);
                steps += n;
                continue;
            }
            w = gate.F(w); steps++;
        }
        return new(false, 0, 0, gates, maxWork);
    }

    /// <summary>The same count by iterating z^d + c and nothing else.</summary>
    public static GateEscape Direct(int degree, Complex c, Complex start, long maxSteps)
    {
        double x = start.Real, y = start.Imaginary;
        for (long k = 0; k < maxSteps; k++)
        {
            double m2 = x * x + y * y;
            if (m2 > Bailout * Bailout) return new(true, k, k + 1 - Math.Log(0.5 * Math.Log(m2) / Math.Log(Bailout)) / Math.Log(degree), 0, 0);
            double r = x, s = y;
            for (int j = 1; j < degree; j++) (r, s) = (r * x - s * y, r * y + s * x);
            x = r + c.Real; y = s + c.Imaginary;
        }
        return new(false, 0, 0, 0, 0);
    }
}
