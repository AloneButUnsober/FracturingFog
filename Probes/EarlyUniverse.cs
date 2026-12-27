// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2190 (spike): the numerical parts behind --earlyuniverseprobe. Report: Docs/Technical/Early-Universe-Spike.md.
//
//   FloquetChart      growth rate of waves in a periodic background (preheating by parametric resonance: Kofman, Linde &
//                     Starobinsky, Phys. Rev. D 56, 3258, 1997), for Mathieu's equation (NIST DLMF ch. 28) and the
//                     Lame equation of the quartic model (Greene, Kofman, Linde & Starobinsky, Phys. Rev. D 56, 6175, 1997).
//   MathieuEdges      the same tongue edges a_n(q), b_n(q) as matrix eigenvalues (DLMF 28.4.5-28.4.8).
//   Inflation         one field rolling in a potential, and the spectra of its scalar and tensor ripples.
//   MatterSpectrum    Eisenstein & Hu's transfer function (ApJ 496, 605, 1998): primordial spectrum -> matter today.
//   PreheatLattice    two fields on a 3D periodic grid, V = x^4/4 + g x^2 y^2/2, in conformal variables.

using System;
using System.Threading.Tasks;

namespace FracturingFog.EarlyUniverse;

/// <summary>x'' + w(t) x = 0 with w = c0 + c1 s(t), s even about 0 and about half its period: the chart's pixels only change
/// c0 and c1, so s is tabulated once.</summary>
internal sealed class FloquetChart
{
    private readonly double[] _s1, _s2;
    private readonly double _h;

    /// <summary>The period of s (the growth rate is per unit of t).</summary>
    public double Period { get; }

    public FloquetChart(double period, int steps, Func<double, double> s)
    {
        Period = period;
        _h = period / 2 / steps;
        _s1 = new double[steps];
        _s2 = new double[steps];
        double g = Math.Sqrt(3) / 6;
        for (int i = 0; i < steps; i++)
        {
            _s1[i] = s((i + 0.5 - g) * _h);
            _s2[i] = s((i + 0.5 + g) * _h);
        }
    }

    /// <summary>Mathieu: w = A - 2q cos 2t, period pi.</summary>
    public static FloquetChart Mathieu(int steps) => new(Math.PI, steps, t => -2 * Math.Cos(2 * t));

    /// <summary>Lame: w = k^2 + (g^2/lambda) cn^2(t, 1/sqrt 2); cn^2 has half the period of cn.</summary>
    public static FloquetChart Lame(int steps) => new(LamePeriod / 2, steps, t => { double c = Cn(t); return c * c; });

    /// <summary>The period T = 4 K(1/sqrt 2) of cn(t, 1/sqrt 2): 7.416 in Greene et al.</summary>
    public static readonly double LamePeriod = 4 * CompleteK(0.5);

    /// <summary>The solutions u (u = 1, u' = 0) and v (v = 0, v' = 1) after half a period. Fourth-order Magnus steps
    /// (Blanes et al., Phys. Rep. 470, 151, 2009; Gauss points), each an exact 2x2 exponential, so u v' - u' v stays 1.</summary>
    public (double U, double Du, double V, double Dv) HalfPeriod(double c0, double c1)
    {
        double u = 1, du = 0, v = 0, dv = 1, h = _h, k = Math.Sqrt(3) / 12 * h * h;
        for (int i = 0; i < _s1.Length; i++)
        {
            double w1 = c0 + c1 * _s1[i], w2 = c0 + c1 * _s2[i];
            // Omega = h/2 (B1 + B2) + sqrt(3)/12 h^2 [B2, B1], B = [[0, 1], [-w, 0]]: [[d, h], [-m, -d]].
            double m = h * (w1 + w2) / 2, d = k * (w2 - w1);
            double s2 = d * d - h * m, c, s;   // Omega^2 = s2 * 1
            if (s2 < 0) { double r = Math.Sqrt(-s2); c = Math.Cos(r); s = r < 1e-8 ? 1 : Math.Sin(r) / r; }
            else { double r = Math.Sqrt(s2); c = Math.Cosh(r); s = r < 1e-8 ? 1 : Math.Sinh(r) / r; }
            double a11 = c + s * d, a12 = s * h, a21 = -s * m, a22 = c - s * d;
            (u, du) = (a11 * u + a12 * du, a21 * u + a22 * du);
            (v, dv) = (a11 * v + a12 * dv, a21 * v + a22 * dv);
        }
        return (u, du, v, dv);
    }

    /// <summary>Growth rate per unit of t; 0 where the waves stay bounded. The full-period trace is 2 (u dv + du v), and with
    /// u dv - du v = 1 it gives sinh(rate * period)^2 = 4 u du v dv, which keeps its digits in a narrow tongue.</summary>
    public double Rate(double c0, double c1)
    {
        var (u, du, v, dv) = HalfPeriod(c0, c1);
        double s = 4 * u * du * v * dv;
        return s > 0 ? Math.Asinh(Math.Sqrt(s)) / Period : 0;
    }

    /// <summary>The usual way, from the trace: loses a tongue once rate * period is near 1e-8.</summary>
    public double RateFromTrace(double c0, double c1)
    {
        var (u, du, v, dv) = HalfPeriod(c0, c1);
        double t = Math.Abs(u * dv + du * v);
        return t > 1 ? Math.Acosh(t) / Period : 0;
    }

    /// <summary>Complete elliptic integral K for parameter m = k^2, by the arithmetic-geometric mean.</summary>
    public static double CompleteK(double m)
    {
        double a = 1, b = Math.Sqrt(1 - m);
        for (int i = 0; i < 8; i++) (a, b) = ((a + b) / 2, Math.Sqrt(a * b));
        return Math.PI / (2 * a);
    }

    /// <summary>cn(t, 1/sqrt 2) by descending Landen steps (the arithmetic-geometric mean scheme, DLMF 22.20(ii)).</summary>
    public static double Cn(double t)
    {
        Span<double> a = stackalloc double[8], c = stackalloc double[8];
        a[0] = 1; c[0] = Math.Sqrt(0.5);
        double b = Math.Sqrt(0.5);
        int n = 0;
        while (n < 7 && Math.Abs(c[n]) > 1e-17)
        {
            a[n + 1] = (a[n] + b) / 2;
            c[n + 1] = (a[n] - b) / 2;
            b = Math.Sqrt(a[n] * b);
            n++;
        }
        double phi = Math.Pow(2, n) * a[n] * t;
        for (int i = n; i > 0; i--) phi = (phi + Math.Asin(c[i] / a[i] * Math.Sin(phi))) / 2;
        return Math.Cos(phi);
    }
}

/// <summary>Preheating while the universe expands (Kofman, Linde &amp; Starobinsky 1997, Eqs. 37-40): X'' + (k^2/a^2 + (G sin t / 3t)^2) X = 0
/// from t = pi/2, a = (t / (pi/2))^(2/3), in units of the inflaton's mass; G = g M_p / m.</summary>
internal static class ExpandingResonance
{
    /// <summary>ln of the number of particles in the wave when the resonance is over, t = G/3 (<paramref name="swings"/>: after that
    /// many swings), counted at the inflaton's next turning point: the number means nothing while it passes 0.</summary>
    public static double LogNumber(double k, double G, double swings = double.NaN)
    {
        double t = Math.PI / 2, end = double.IsNaN(swings) ? G / 3 : swings * 2 * Math.PI;
        end = (Math.Ceiling(end / Math.PI - 0.5) + 0.5) * Math.PI;
        double W(double s) { double b = G * Math.Sin(s) / (3 * s); return k * k * Math.Pow(Math.PI / 2 / s, 4.0 / 3) + b * b; }
        double w = Math.Sqrt(W(t)), xr = 1 / Math.Sqrt(2 * w), pr = 0, xi = 0, pi = -Math.Sqrt(w / 2);
        while (t < end)
        {
            // The step follows the wave's own swing at the coupling's envelope; 4th-order Magnus with two Gauss points.
            double h = Math.Min(Math.Min(0.05, 0.25 / Math.Sqrt(k * k * Math.Pow(Math.PI / 2 / t, 4.0 / 3) + G * G / (9 * t * t))), end - t);
            double g = Math.Sqrt(3) / 6, w1 = W(t + h * (0.5 - g)), w2 = W(t + h * (0.5 + g));
            // Omega = [[d, h], [-h m, -d]], m = mean, d = -sqrt(3)/12 h^2 (w1 - w2)
            double m = (w1 + w2) / 2, d = Math.Sqrt(3) / 12 * h * h * (w2 - w1), z = d * d - h * h * m, c, s;
            if (z < 0) { double r = Math.Sqrt(-z); c = Math.Cos(r); s = r < 1e-8 ? 1 : Math.Sin(r) / r; } else { double r = Math.Sqrt(z); c = Math.Cosh(r); s = r < 1e-8 ? 1 : Math.Sinh(r) / r; }
            (xr, pr) = (c * xr + s * (d * xr + h * pr), c * pr + s * (-h * m * xr - d * pr));
            (xi, pi) = (c * xi + s * (d * xi + h * pi), c * pi + s * (-h * m * xi - d * pi));
            t += h;
        }
        w = Math.Sqrt(W(end));
        return Math.Log(Math.Max(1e-30, (pr * pr + pi * pi) / (2 * w) + w * (xr * xr + xi * xi) / 2 - 0.5));
    }
}

/// <summary>Mathieu's characteristic values from the recurrences DLMF 28.4.5-28.4.8, as eigenvalues of a symmetric
/// tridiagonal matrix (bisection on its Sturm count): no differential equation involved.</summary>
internal static class MathieuEdges
{
    /// <summary>a_n(q), n &gt;= 0.</summary>
    public static double A(int n, double q) => n % 2 == 0 ? Eigen(0, 0, Math.Sqrt(2) * q, q, n / 2) : Eigen(1, q, q, q, n / 2);

    /// <summary>b_n(q), n &gt;= 1.</summary>
    public static double B(int n, double q) => n % 2 == 0 ? Eigen(2, 0, q, q, n / 2 - 1) : Eigen(1, -q, q, q, n / 2);

    /// <summary>Eigenvalue number <paramref name="index"/> of diag (first + 2j)^2 (plus <paramref name="corner"/> at the top)
    /// with off-diagonals <paramref name="off0"/>, off, off...</summary>
    private static double Eigen(int first, double corner, double off0, double off, int index)
    {
        const int size = 60;
        double lo = -2 * Math.Abs(off) - 10, hi = Math.Pow(first + 2 * index + 2, 2) + 4 * Math.Abs(off) + 10;
        for (int it = 0; it < 200 && hi - lo > 1e-15 * Math.Max(1, Math.Abs(lo)); it++)
        {
            double mid = (lo + hi) / 2;
            int below = 0;
            double d = 1;
            for (int j = 0; j < size; j++)
            {
                double diag = Math.Pow(first + 2 * j, 2) + (j == 0 ? corner : 0), o = j == 0 ? 0 : j == 1 ? off0 : off;
                d = diag - mid - (j == 0 ? 0 : o * o / d);
                if (d == 0) d = 1e-300;
                if (d < 0) below++;
            }
            if (below > index) hi = mid; else lo = mid;
        }
        return (lo + hi) / 2;
    }
}

/// <summary>One scalar field with potential V(x), in units of the reduced Planck mass, against the number of e-folds.</summary>
internal sealed class Inflation
{
    private readonly Func<double, double> _v, _dv;

    /// <summary>The field at which eps = 1 and the state there.</summary>
    public double[] N { get; }
    public double[] X { get; }
    public double[] Speed { get; }
    /// <summary>ln H at each stored step (V is only fixed up to its scale here).</summary>
    public double[] LnH { get; }

    private const double Step = 5e-4;

    /// <summary>Rolls from <paramref name="start"/> (far up the slope) to the end of inflation, dx/dN = p with eps = p^2/2.</summary>
    public Inflation(Func<double, double> v, Func<double, double> dv, double start, double maxN = 400)
    {
        _v = v; _dv = dv;
        double x = start, p = -dv(x) / v(x);
        int cap = (int)(maxN / Step), n = 0;
        var xs = new double[cap + 1]; var ps = new double[cap + 1];
        xs[0] = x; ps[0] = p;
        while (n < cap && p * p / 2 < 1)
        {
            Rk4(ref x, ref p, Step);
            n++;
            xs[n] = x; ps[n] = p;
        }
        N = new double[n + 1]; X = xs[..(n + 1)]; Speed = ps[..(n + 1)]; LnH = new double[n + 1];
        for (int i = 0; i <= n; i++)
        {
            N[i] = i * Step;
            LnH[i] = 0.5 * Math.Log(v(xs[i]) / (3 - ps[i] * ps[i] / 2));
        }
    }

    /// <summary>x'' = -(3 - eps)(x' + V'/V) with ' = d/dN: the field equation and Friedmann's.</summary>
    private double Acc(double x, double p) => -(3 - p * p / 2) * (p + _dv(x) / _v(x));

    private void Rk4(ref double x, ref double p, double h)
    {
        double a1 = Acc(x, p), x2 = x + h / 2 * p, p2 = p + h / 2 * a1, a2 = Acc(x2, p2);
        double x3 = x + h / 2 * p2, p3 = p + h / 2 * a2, a3 = Acc(x3, p3);
        double x4 = x + h * p3, p4 = p + h * a3, a4 = Acc(x4, p4);
        x += h / 6 * (p + 2 * p2 + 2 * p3 + p4);
        p += h / 6 * (a1 + 2 * a2 + 2 * a3 + a4);
    }

    /// <summary>Index of the step <paramref name="left"/> e-folds before the end.</summary>
    public int Before(double left) => (int)Math.Round((N[^1] - left) / Step);

    /// <summary>Lowest order in slow roll, from the potential at the exact field value: n_s = 1 - 6 eps + 2 eta, r = 16 eps.</summary>
    public (double Ns, double R) SlowRoll(double left)
    {
        double x = X[Before(left)], h = 1e-4 * Math.Max(1, Math.Abs(x));
        double v = _v(x), d = _dv(x) / v, dd = (_dv(x + h) - _dv(x - h)) / (2 * h) / v;
        return (1 - 3 * d * d + 2 * dd, 8 * d * d);
    }

    /// <summary>The spectra themselves: the ripples' own equations solved mode by mode from deep inside the horizon
    /// (Mukhanov-Sasaki; Sasaki, Prog. Theor. Phys. 76, 1036, 1986), then n_s = 1 + d ln P/d ln k and r = P_tensor/P_scalar at the wave that leaves the horizon
    /// <paramref name="left"/> e-folds before the end.</summary>
    public (double Ns, double R) Spectra(double left)
    {
        const int span = 200;   // 0.1 e-folds either side
        int at = Before(left);
        double s0 = Power(at - span, false), s1 = Power(at + span, false), t = Power(at, true), s = Power(at, false);
        double lnk0 = N[at - span] + LnH[at - span], lnk1 = N[at + span] + LnH[at + span];
        return (1 + Math.Log(s1 / s0) / (lnk1 - lnk0), t / s);
    }

    /// <summary>P(k) for the wave with k = a H at step <paramref name="cross"/>, up to a constant shared by both spectra.
    /// In N, y'' + (3 - eps + 2 p'/p) y' + (k/aH)^2 y = 0 for the scalar ripple (p = dx/dN); without the p'/p for a tensor one.</summary>
    private double Power(int cross, bool tensor)
    {
        // Real and imaginary parts, from 5 e-folds inside the horizon to 8 outside. ln(a) = N, a(0) = 1.
        int i0 = Math.Max(0, cross - (int)(5 / Step)), i1 = Math.Min(N.Length - 3, cross + (int)(8 / Step));
        i1 -= (i1 - i0) % 2;
        double lnk = N[cross] + LnH[cross];
        double Friction(int i) { double p = Speed[i], e = p * p / 2; return 3 - e + (tensor ? 0 : 2 * Acc(X[i], p) / p); }
        double Spring(int i) => Math.Exp(2 * (lnk - N[i] - LnH[i]));
        double q0 = tensor ? 0.25 : Speed[i0] * Speed[i0];
        // Quantum vacuum deep inside: |y|^2 = 1/(2 k a^2 q), and the exact de Sitter wave (w + i) e^{iw}, w = k/(aH).
        double amp = Math.Exp(-0.5 * lnk - N[i0]) / Math.Sqrt(2 * q0), w0 = Math.Sqrt(Spring(i0));
        double slope = tensor ? 0 : -Acc(X[i0], Speed[i0]) / Speed[i0];
        double yr = amp, yi = amp / w0, dr = slope * yr, di = slope * yi - amp * w0, h = 2 * Step;
        for (int i = i0; i + 2 <= i1; i += 2)
        {
            double f0 = Friction(i), g0 = Spring(i), f1 = Friction(i + 1), g1 = Spring(i + 1), f2 = Friction(i + 2), g2 = Spring(i + 2);
            Mode(ref yr, ref dr, h, f0, g0, f1, g1, f2, g2);
            Mode(ref yi, ref di, h, f0, g0, f1, g1, f2, g2);
        }
        double power = Math.Exp(3 * lnk) * (yr * yr + yi * yi);
        return tensor ? 2 * power : power;   // two polarisations
    }

    private static void Mode(ref double y, ref double d, double h, double f0, double g0, double f1, double g1, double f2, double g2)
    {
        double a1 = -f0 * d - g0 * y, y2 = y + h / 2 * d, d2 = d + h / 2 * a1, a2 = -f1 * d2 - g1 * y2;
        double y3 = y + h / 2 * d2, d3 = d + h / 2 * a2, a3 = -f1 * d3 - g1 * y3;
        double y4 = y + h * d3, d4 = d + h * a3, a4 = -f2 * d4 - g2 * y4;
        y += h / 6 * (d + 2 * d2 + 2 * d3 + d4);
        d += h / 6 * (a1 + 2 * a2 + 2 * a3 + a4);
    }
}

/// <summary>The matter spectrum today from the primordial one: Eisenstein &amp; Hu 1998, Eqs. 2-7, 10-12, 14-24 (with baryon
/// waves) or 26, 28-31 (without), k in 1/Mpc.</summary>
internal sealed class MatterSpectrum
{
    private readonly double _om, _fb, _fc, _h, _t27, _keq, _s, _silk, _ac, _bc, _ab, _bb, _node, _as, _ns, _ampl, _wm, _wb;
    private const double C = 299792.458;   // km/s

    public MatterSpectrum(double wb, double wc, double hubble, double lnAs, double ns, double t0 = 2.7255)
    {
        _wm = wb + wc; _wb = wb;
        _h = hubble / 100; _om = _wm / (_h * _h);
        _fb = wb / _wm; _fc = wc / _wm;
        _t27 = t0 / 2.7;
        double t4 = Math.Pow(_t27, 4), zeq = 2.5e4 * _wm / t4;
        _keq = 7.46e-2 * _wm / (_t27 * _t27);
        double b1 = 0.313 * Math.Pow(_wm, -0.419) * (1 + 0.607 * Math.Pow(_wm, 0.674)), b2 = 0.238 * Math.Pow(_wm, 0.223);
        double zd = 1291 * Math.Pow(_wm, 0.251) / (1 + 0.659 * Math.Pow(_wm, 0.828)) * (1 + b1 * Math.Pow(wb, b2));
        double rd = 31.5 * wb / t4 * 1000 / zd, req = 31.5 * wb / t4 * 1000 / zeq;
        _s = 2 / (3 * _keq) * Math.Sqrt(6 / req) * Math.Log((Math.Sqrt(1 + rd) + Math.Sqrt(rd + req)) / (1 + Math.Sqrt(req)));
        _silk = 1.6 * Math.Pow(wb, 0.52) * Math.Pow(_wm, 0.73) * (1 + Math.Pow(10.4 * _wm, -0.95));
        double a1 = Math.Pow(46.9 * _wm, 0.670) * (1 + Math.Pow(32.1 * _wm, -0.532));
        double a2 = Math.Pow(12.0 * _wm, 0.424) * (1 + Math.Pow(45.0 * _wm, -0.582));
        _ac = Math.Pow(a1, -_fb) * Math.Pow(a2, -_fb * _fb * _fb);
        double c1 = 0.944 / (1 + Math.Pow(458 * _wm, -0.708)), c2 = Math.Pow(0.395 * _wm, -0.0266);
        _bc = 1 / (1 + c1 * (Math.Pow(_fc, c2) - 1));
        double y = (1 + zeq) / (1 + zd), sy = Math.Sqrt(1 + y);
        double g = y * (-6 * sy + (2 + 3 * y) * Math.Log((sy + 1) / (sy - 1)));
        _ab = 2.07 * _keq * _s * Math.Pow(1 + rd, -0.75) * g;
        _bb = 0.5 + _fb + (3 - 2 * _fb) * Math.Sqrt(Math.Pow(17.2 * _wm, 2) + 1);
        _node = 8.41 * Math.Pow(_wm, 0.435);
        _as = Math.Exp(lnAs) * 1e-10; _ns = ns;
        // delta(k, today) = (2/5) (k c/H0)^2 / Omega_m * R * T(k) * D, with D = a in the matter era.
        _ampl = 0.4 * Math.Pow(C / (100 * _h), 2) / _om * Growth();
    }

    /// <summary>D today, flat matter + Lambda (Heath, MNRAS 179, 351, 1977): (5/2) Om E(1) times the integral of da/(a E)^3.</summary>
    public double Growth()
    {
        const int n = 20000;
        double sum = 0;
        for (int i = 0; i < n; i++)
        {
            double a = (i + 0.5) / n;
            sum += Math.Pow(a / (_om + (1 - _om) * a * a * a), 1.5) / n;
        }
        return 2.5 * _om * sum;
    }

    private static double T0(double q, double alpha, double beta)
    {
        double l = Math.Log(Math.E + 1.8 * beta * q), c = 14.2 / alpha + 386 / (1 + 69.9 * Math.Pow(q, 1.08));
        return l / (l + c * q * q);
    }

    public double Transfer(double k)
    {
        double q = k / (13.41 * _keq), ks = k * _s, f = 1 / (1 + Math.Pow(ks / 5.4, 4));
        double tc = f * T0(q, 1, _bc) + (1 - f) * T0(q, _ac, _bc);
        double st = ks / Math.Cbrt(1 + Math.Pow(_node / ks, 3));
        double tb = (T0(q, 1, 1) / (1 + Math.Pow(ks / 5.2, 2)) + _ab / (1 + Math.Pow(_bb / ks, 3)) * Math.Exp(-Math.Pow(k / _silk, 1.4)))
            * (st < 1e-4 ? 1 : Math.Sin(st) / st);
        return _fb * tb + _fc * tc;
    }

    /// <summary>The short form without baryon waves (Eqs. 26 and 28-31).</summary>
    public double Smooth(double k)
    {
        double s = 44.5 * Math.Log(9.83 / _wm) / Math.Sqrt(1 + 10 * Math.Pow(_wb, 0.75));
        double a = 1 - 0.328 * Math.Log(431 * _wm) * _fb + 0.38 * Math.Log(22.3 * _wm) * _fb * _fb;
        double shape = _om * _h * (a + (1 - a) / (1 + Math.Pow(0.43 * k * s, 4)));
        double q = k / _h * _t27 * _t27 / shape, l = Math.Log(2 * Math.E + 1.8 * q), c = 14.2 + 731 / (1 + 62.5 * q);
        return l / (l + c * q * q);
    }

    public double SoundHorizon => _s;
    public double H => _h;
    public double OmegaM => _om;

    /// <summary>Variance of the density per unit of ln k today (linear theory), pivot 0.05/Mpc.</summary>
    public double Delta2(double k, bool smooth = false)
    {
        double t = smooth ? Smooth(k) : Transfer(k), a = _ampl * k * k * t;
        return _as * Math.Pow(k / 0.05, _ns - 1) * a * a;
    }

    /// <summary>rms density in spheres of radius <paramref name="r"/> Mpc/h.</summary>
    public double Sigma(double r, bool smooth = false, double kMin = 1e-5, double kMax = 50)
    {
        const int n = 40000;
        double rm = r / _h, sum = 0, dl = Math.Log(kMax / kMin) / n;
        for (int i = 0; i < n; i++)
        {
            double k = kMin * Math.Exp((i + 0.5) * dl), x = k * rm;
            double w = x < 1e-2 ? 1 - x * x / 10 : 3 * (Math.Sin(x) - x * Math.Cos(x)) / (x * x * x);
            sum += Delta2(k, smooth) * w * w * dl;
        }
        return Math.Sqrt(sum);
    }
}

/// <summary>Two real fields on an n^3 periodic grid: x'' = lap x - x^3 - g x y^2, y'' = lap y - g x^2 y. Conformal time and
/// fields, so for this potential the expansion drops out (Greene et al. 1997). Leapfrog, 7-point Laplacian: the scheme
/// LATTICEEASY uses (Felder &amp; Tkachev, Comput. Phys. Commun. 178, 929, 2008), without its expansion part.</summary>
internal sealed class PreheatLattice
{
    public readonly int Side;
    public readonly double Dx, G;
    public readonly double[] X, Y, Vx, Vy;

    public PreheatLattice(int side, double box, double g)
    {
        Side = side; Dx = box / side; G = g;
        int n = side * side * side;
        X = new double[n]; Y = new double[n]; Vx = new double[n]; Vy = new double[n];
        Array.Fill(X, 1.0);
    }

    /// <summary>Adds dt times the forces to the speeds.</summary>
    public void Kick(double dt)
    {
        int n = Side;
        double inv = 1 / (Dx * Dx);
        Parallel.For(0, n, z =>
        {
            int zu = (z + 1) % n * n * n, zd = (z + n - 1) % n * n * n, z0 = z * n * n;
            for (int y = 0; y < n; y++)
            {
                int y0 = y * n, yu = (y + 1) % n * n, yd = (y + n - 1) % n * n;
                for (int x = 0; x < n; x++)
                {
                    int xu = x + 1 == n ? 0 : x + 1, xd = x == 0 ? n - 1 : x - 1, i = z0 + y0 + x;
                    double a = X[i], b = Y[i];
                    double la = X[z0 + y0 + xu] + X[z0 + y0 + xd] + X[z0 + yu + x] + X[z0 + yd + x] + X[zu + y0 + x] + X[zd + y0 + x] - 6 * a;
                    double lb = Y[z0 + y0 + xu] + Y[z0 + y0 + xd] + Y[z0 + yu + x] + Y[z0 + yd + x] + Y[zu + y0 + x] + Y[zd + y0 + x] - 6 * b;
                    Vx[i] += dt * (la * inv - a * a * a - G * a * b * b);
                    Vy[i] += dt * (lb * inv - G * a * a * b);
                }
            }
        });
    }

    public void Drift(double dt)
    {
        int n = Side;
        Parallel.For(0, n, z =>
        {
            for (int i = z * n * n; i < (z + 1) * n * n; i++) { X[i] += dt * Vx[i]; Y[i] += dt * Vy[i]; }
        });
    }

    public void Step(double dt, int count)
    {
        Kick(dt / 2);
        for (int s = 0; s < count; s++) { Drift(dt); Kick(s + 1 < count ? dt : dt / 2); }
    }

    /// <summary>Mean energy per cell.</summary>
    public double Energy()
    {
        int n = Side;
        double inv = 1 / (Dx * Dx), sum = 0;
        for (int z = 0; z < n; z++)
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int i = (z * n + y) * n + x, u = (z * n + y) * n + (x + 1) % n, v = (z * n + (y + 1) % n) * n + x, w = ((z + 1) % n * n + y) * n + x;
                    double a = X[i], b = Y[i];
                    double ga = Sq(X[u] - a) + Sq(X[v] - a) + Sq(X[w] - a), gb = Sq(Y[u] - b) + Sq(Y[v] - b) + Sq(Y[w] - b);
                    sum += (Vx[i] * Vx[i] + Vy[i] * Vy[i]) / 2 + (ga + gb) * inv / 2 + a * a * a * a / 4 + G * a * a * b * b / 2;
                }
        return sum / ((double)n * n * n);
    }

    private static double Sq(double v) => v * v;
}
