// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2478 (spike): paths that bounce off branes with tension. A path is a geodesic of hyperbolic space (it has no time, so this is not light);
// a brane of tension T is the surface at signed distance artanh T behind the hemisphere of its hole; the angles at a bounce are equal
// (Kastikainen & Shashi 2022, appendix C). Used by EowBranesProbe.Bent.cs. Report: Docs/Technical/EOW-Branes-Spike.md, section 8.
//
// Hyperboloid model, x.x = -1. With n_k the unit normal of hemisphere k, a point is kept as c_k = x.n_k and a direction as d_k = v.n_k: as many
// numbers as holes, four in space and three in the plane through three centres. Near a contact point p two of the c_k stay small while the
// others grow, so less cancels there than in ordinary coordinates.
//   flight  c(s) = c cosh s + d sinh s
//   brane   c_k = -S, S = sinh(artanh T) = T / sqrt(1 - T^2)
//   bounce  d_j -= 2 d_k (G_kj - S c_j) / (1 + S^2), G_kj = n_k.n_j (-1 for touching holes, -cosh of the distance for holes apart)
// Doubles are enough for directions down to about 1e-6 apart, double-doubles to about 1e-13; quad-doubles take the rest.

using System;
using System.Collections.Generic;

using FracturingFog.FFMath;

namespace FracturingFog.EowBranes;

/// <summary>The few operations a path needs, so that one body runs in doubles, double-doubles and quad-doubles.</summary>
internal interface IReal<T> where T : unmanaged, IReal<T>
{
    static abstract T Of(QD v);
    static abstract T operator +(T a, T b);
    static abstract T operator -(T a, T b);
    static abstract T operator *(T a, T b);
    static abstract T operator /(T a, T b);
    static abstract T operator -(T a);
    static abstract T Sqrt(T a);
    /// <summary>The value rounded to a double.</summary>
    double Near { get; }
}

internal readonly struct Real(double v) : IReal<Real>
{
    private readonly double _v = v;
    public static Real Of(QD v) => new(v.X0);
    public static Real operator +(Real a, Real b) => new(a._v + b._v);
    public static Real operator -(Real a, Real b) => new(a._v - b._v);
    public static Real operator *(Real a, Real b) => new(a._v * b._v);
    public static Real operator /(Real a, Real b) => new(a._v / b._v);
    public static Real operator -(Real a) => new(-a._v);
    public static Real Sqrt(Real a) => new(Math.Sqrt(a._v));
    public double Near => _v;
}

internal readonly struct Fine(DD v) : IReal<Fine>
{
    private readonly DD _v = v;
    public static Fine Of(QD v) => new(new DD(v.X0, v.X1));
    public static Fine operator +(Fine a, Fine b) => new(a._v + b._v);
    public static Fine operator -(Fine a, Fine b) => new(a._v - b._v);
    public static Fine operator *(Fine a, Fine b) => new(a._v * b._v);
    public static Fine operator /(Fine a, Fine b) => new(a._v / b._v);
    public static Fine operator -(Fine a) => new(-a._v);
    /// <summary>One Newton step from the double root.</summary>
    public static Fine Sqrt(Fine a)
    {
        if (!(a._v.Hi > 0)) return new(new DD(a._v.Hi == 0 ? 0 : double.NaN));
        double y = Math.Sqrt(a._v.Hi);
        return new(new DD(y) + (a._v - new DD(y).Square()) / (2 * y));
    }
    public double Near => _v.Hi;
}

internal readonly struct Finest(QD v) : IReal<Finest>
{
    private readonly QD _v = v;
    public static Finest Of(QD v) => new(v);
    public static Finest operator +(Finest a, Finest b) => new(a._v + b._v);
    public static Finest operator -(Finest a, Finest b) => new(a._v - b._v);
    public static Finest operator *(Finest a, Finest b) => new(a._v * b._v);
    public static Finest operator /(Finest a, Finest b) => new(a._v / b._v);
    public static Finest operator -(Finest a) => new(-a._v);
    public static Finest Sqrt(Finest a) => new(Root(a._v));
    public double Near => _v.X0;

    /// <summary>Two Newton steps from the double root.</summary>
    public static QD Root(QD a)
    {
        if (!(a.X0 > 0)) return a.X0 == 0 ? QD.Zero : new QD(double.NaN);
        double back = 0.5 / Math.Sqrt(a.X0); QD y = new(Math.Sqrt(a.X0));
        for (int k = 0; k < 3; k++) y += (a - y.Square()) * back;
        return y;
    }
}

/// <summary>Where a path from the middle ends: the opening (-1 = undecided), the number of bounces, the first hole, and the place, as shares Q_k that add up to 1.</summary>
internal readonly record struct Landing(int Exit, int Steps, int First, double Q0, double Q1, double Q2, double Q3)
{
    /// <summary>Distance of two end points in the shares; proportional to the chord on the sphere at infinity.</summary>
    public double Distance(in Landing o)
    {
        double a = Q0 - o.Q0, b = Q1 - o.Q1, c = Q2 - o.Q2, d = Q3 - o.Q3;
        return Math.Sqrt(a * a + b * b + c * c + d * d);
    }
}

/// <summary>Three equal holes in the plane through their centres, or four equal holes in space, seen from the middle; one tension for all branes.</summary>
internal sealed class BentBranes
{
    public const int MaxHoles = 4;
    private static readonly QD One = new(1), Half = new(0.5);
    private readonly QD _start, _spread, _gram, _s, _c2;
    private readonly QD[] _axes;   // centres of the holes, three numbers each

    /// <param name="cos2">Squared cosine of half the opening angle of a hole, seen from the middle.</param>
    private BentBranes(int holes, QD cos2, double tension)
    {
        N = holes; Tension = tension;
        QD sin2 = One - cos2, r3 = Finest.Root(new QD(3)), h = r3 * 0.5, t = One / r3, o = QD.Zero;
        _axes = holes == 3 ? [One, o, o, -Half, h, o, -Half, -h, o] : [t, t, t, t, -t, -t, -t, t, -t, -t, -t, t];
        _start = Finest.Root(cos2 / sin2); _spread = One / Finest.Root(sin2);
        _gram = ((holes == 3 ? -Half : new QD(-1) / 3) - cos2) / sin2;      // the first number is the cosine between two centres
        _s = new QD(tension) / Finest.Root(One - new QD(tension).Square()); _c2 = One + _s.Square();
    }

    /// <summary>Four holes in space, each touching the three others.</summary>
    public static BentBranes FourTouching(double tension) => new(4, One / 3, tension);
    /// <summary>Three holes that cover equal arcs of the circle through their centres.</summary>
    public static BentBranes ThreeInPlane(double arcDegrees, double tension) => new(3, new QD(Math.Cos(arcDegrees * Math.PI / 360)).Square(), tension);

    public int N { get; }
    public (double X, double Y, double Z) Axis(int k) => (_axes[3 * k].X0, _axes[3 * k + 1].X0, _axes[3 * k + 2].X0);
    public double Tension { get; }
    /// <summary>Distance of two hemispheres; 0 where the holes touch.</summary>
    public double Distance => Math.Acosh(Math.Max(1, -_gram.X0));
    /// <summary>Paths that met the brane they had just left; theory says none.</summary>
    public long Returns;
    public double Low = 1e5;

    /// <summary>
    /// Doubles while the path is short, then double-doubles, then quad-doubles, each from the start. A rounding error grows with the square of
    /// e^length (x.x drifts from -1), so 1e5 in doubles leaves about 1e-6, like 1e13 in double-doubles and 1e29 in quad-doubles.
    /// </summary>
    public Landing Follow(DD x, DD y, DD z, int max)
    {
        var e = Trace<Real>(x, y, z, max, 1e5);
        if (e.Exit < 0 && e.Steps < max) e = Trace<Fine>(x, y, z, max, 1e13);
        return e.Exit < 0 && e.Steps < max ? Trace<Finest>(x, y, z, max, 1e100) : e;
    }

    /// <summary>Follows the path that starts in the middle in the direction (x, y, z), of any length.</summary>
    /// <param name="tooFar">Gives up at this value of e^length.</param>
    public Landing Trace<T>(DD x, DD y, DD z, int max, double tooFar) where T : unmanaged, IReal<T>
    {
        Span<T> c = stackalloc T[MaxHoles], d = stackalloc T[MaxHoles];
        T start = T.Of(_start), gram = T.Of(_gram), s = T.Of(_s), c2 = T.Of(_c2), half = T.Of(Half), one = T.Of(One);
        T vx = T.Of(new QD(x)), vy = T.Of(new QD(y)), vz = T.Of(new QD(z)), size = T.Of(_spread) / T.Sqrt(vx * vx + vy * vy + vz * vz);
        for (int k = 0; k < N; k++)
        {
            c[k] = start;
            d[k] = -((vx * T.Of(_axes[3 * k]) + vy * T.Of(_axes[3 * k + 1]) + vz * T.Of(_axes[3 * k + 2])) * size);
        }
        int first = -1, last = -1, steps = 0; double far = 1;
        for (; steps < max; steps++)
        {
            int hit = -1; T u = one; double near = double.PositiveInfinity;            // u = e^s
            for (int k = 0; k < N; k++)
            {
                // a u^2 + S u + b = 0 with a = (c + d) / 2, b = (c - d) / 2
                T a = half * (c[k] + d[k]);
                if (k == last) { if (Tension > 0 && a.Near < 0) System.Threading.Interlocked.Increment(ref Returns); continue; }
                T t;
                if (Tension >= 0)                                                      // behind the hemisphere: met by every path that ends in the hole
                {
                    if (!(a.Near < 0)) continue;
                    T b = half * (c[k] - d[k]), q = s * s - (a + a) * (b + b);
                    t = (s + T.Sqrt(q)) / -(a + a);
                }
                else                                                                   // in front of it: grazing paths go on
                {
                    T b = half * (c[k] - d[k]), q = s * s - (a + a) * (b + b);
                    if (q.Near < 0 || b.Near <= 0) continue;
                    t = (b + b) / (T.Sqrt(q) - s);
                    if (!(t.Near > 1)) continue;
                }
                if (t.Near < near) { near = t.Near; u = t; hit = k; }
            }
            if (hit < 0) return End<T>(c, d, steps, first);
            far *= near;
            if (!(far < tooFar)) break;
            T back = one / u;
            for (int k = 0; k < N; k++)
            {
                T a = half * (c[k] + d[k]) * u, b = half * (c[k] - d[k]) * back;
                c[k] = a + b; d[k] = a - b;
            }
            c[hit] = -s;
            T push = (d[hit] + d[hit]) / c2;
            for (int j = 0; j < N; j++) d[j] = j == hit ? -d[j] : d[j] - push * (gram - s * c[j]);
            if (first < 0) first = hit;
            last = hit;
        }
        return End<T>(c, d, steps, first) with { Exit = -1 };
    }

    // The end point at infinity is the null vector x + v. An opening lies opposite its hole, so there that share is the largest.
    private Landing End<T>(ReadOnlySpan<T> c, ReadOnlySpan<T> d, int steps, int first) where T : unmanaged, IReal<T>
    {
        Span<double> q = stackalloc double[MaxHoles]; q.Clear();
        double sum = 0; int exit = 0;
        for (int k = 0; k < N; k++) { q[k] = (c[k] + d[k]).Near; sum += q[k]; if (q[k] > q[exit]) exit = k; }
        return new(exit, steps, first, q[0] / sum, q[1] / sum, q[2] / sum, q[3] / sum);
    }
}

/// <summary>
/// Closed paths between three branes in the plane through their centres, one for every cyclic word without repeats, and the dimension their
/// stretching factors give: the zero of det(1 - L_s) with tr L_s^n = sum over words of length n of |F|^-s / (1 - 1/F). The determinant is cut
/// off at the longest word (Jenkinson &amp; Pollicott 2002; McCluskey &amp; Manning 1983 for dimension = zero of the pressure).
/// </summary>
internal sealed class ClosedPaths
{
    private readonly double _rho, _t;
    private readonly double[][] _n = new double[3][], _c = new double[3][], _e = new double[3][];   // normal, nearest point and tangent of hemisphere k
    private readonly List<double>[] _factors;

    public ClosedPaths(double arcDegrees, double tension, int longest)
    {
        double a = arcDegrees * Math.PI / 360, cot = Math.Cos(a) / Math.Sin(a), csc = 1 / Math.Sin(a);
        _t = tension; _rho = Math.Atanh(tension);
        for (int k = 0; k < 3; k++)
        {
            double f = 2 * Math.PI * k / 3, x = Math.Cos(f), y = Math.Sin(f);
            _n[k] = [-cot, -x * csc, -y * csc]; _c[k] = [csc, x * cot, y * cot]; _e[k] = [0, -y, x];
        }
        _factors = new List<double>[longest + 1];
        for (int n = 2; n <= longest; n++)
        {
            _factors[n] = [];
            var w = new int[n]; w[0] = 0; w[1] = 1;                                     // three rotations, two mirror images: 0, 1 first, times 6
            for (int bits = 0; bits < 1 << (n - 2); bits++)
            {
                for (int i = 2; i < n; i++) w[i] = (w[i - 1] + 1 + (bits >> (i - 2) & 1)) % 3;
                if (w[n - 1] == 0) continue;
                _factors[n].Add(Factor(w));
            }
        }
    }

    /// <summary>Paths for which Newton's method did not settle, and paths that run through the brane in between.</summary>
    public int Lost, Blocked;
    public int Words;
    /// <summary>Stretching factor of the path to and fro between two branes.</summary>
    public double Shortest => _factors[2][0];

    private static double Dot(double[] a, double[] b) => -a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

    // Point t of brane k and its derivative; the second derivative is the point without its part along n.
    private void Point(int k, double t, double[] x, double[] dx, double[] ddx)
    {
        double cr = Math.Cosh(_rho), sr = Math.Sinh(_rho), ch = Math.Cosh(t), sh = Math.Sinh(t);
        for (int i = 0; i < 3; i++)
        {
            ddx[i] = cr * (_c[k][i] * ch + _e[k][i] * sh);
            x[i] = ddx[i] - sr * _n[k][i];
            dx[i] = cr * (_c[k][i] * sh + _e[k][i] * ch);
        }
    }

    // Stretching factor of the closed path that visits the branes in the order w: positions where the length is stationary, by Newton's method.
    private double Factor(int[] w)
    {
        int n = w.Length; Words++;
        var t = new double[n]; var x = new double[n][]; var dx = new double[n][]; var ddx = new double[n][];
        for (int i = 0; i < n; i++) { x[i] = new double[3]; dx[i] = new double[3]; ddx[i] = new double[3]; }
        var g = new double[n]; var h = new double[n, n];
        double worst = 1;
        for (int step = 0; step < 60 && worst > 1e-13; step++)
        {
            for (int i = 0; i < n; i++) Point(w[i], t[i], x[i], dx[i], ddx[i]);
            Array.Clear(g); Array.Clear(h);
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;                                                    // length = arcosh(p), p = -x_i.x_j
                double p = -Dot(x[i], x[j]), pi = -Dot(dx[i], x[j]), pj = -Dot(x[i], dx[j]), q = Math.Sqrt(p * p - 1), f = 1 / q, f2 = -p / (q * q * q);
                g[i] += f * pi; g[j] += f * pj;
                h[i, i] += f * -Dot(ddx[i], x[j]) + f2 * pi * pi; h[j, j] += f * -Dot(x[i], ddx[j]) + f2 * pj * pj;
                double m = f * -Dot(dx[i], dx[j]) + f2 * pi * pj; h[i, j] += m; h[j, i] += m;
            }
            worst = 0; foreach (double v in g) worst = Math.Max(worst, Math.Abs(v));
            var move = Solve(h, g);
            double size = 0; foreach (double v in move) size = Math.Max(size, Math.Abs(v));
            for (int i = 0; i < n; i++) t[i] -= move[i] * Math.Min(1, 0.5 / size);
        }
        if (!(worst < 1e-10)) { Lost++; return double.NaN; }
        // Neighbouring paths: flight (cosh, sinh; sinh, cosh), bounce at angle a to the brane (1, 0; -2 T / sin a, 1), signs left out.
        double a11 = 1, a12 = 0, a21 = 0, a22 = 1; bool blocked = false;
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n, third = 3 - w[i] - w[j];
            double p = -Dot(x[i], x[j]), s = Math.Acosh(p), q = Math.Sinh(s), ch = p;
            (a11, a12, a21, a22) = (ch * a11 + q * a21, ch * a12 + q * a22, q * a11 + ch * a21, q * a12 + ch * a22);
            double along = 0; for (int k = 0; k < 3; k++) along += (k == 0 ? -1 : 1) * dx[j][k] * (x[i][k] - p * x[j][k]);
            along /= q * Math.Sqrt(Dot(dx[j], dx[j]));                                  // cosine of the angle between path and brane
            double kick = -2 * _t / Math.Sqrt(1 - along * along);
            a21 += kick * a11; a22 += kick * a12;
            // least distance to the third brane along this piece
            double c0 = Dot(x[i], _n[third]), d0 = (Dot(x[j], _n[third]) - p * c0) / q, u = Math.Atanh(Math.Clamp(-d0 / c0, -0.999999999, 0.999999999));
            u = Math.Clamp(u, 0, s);
            if (c0 * Math.Cosh(u) + d0 * Math.Sinh(u) < -Math.Sinh(_rho)) blocked = true;
        }
        if (blocked) Blocked++;
        double half = 0.5 * Math.Abs(a11 + a22);
        return (half + Math.Sqrt(half * half - 1)) * (n % 2 == 0 ? 1 : -1);             // every bounce turns the order of neighbours round
    }

    private static double[] Solve(double[,] a, double[] b)
    {
        int n = b.Length; var x = (double[])b.Clone();
        for (int c = 0; c < n; c++)
        {
            int p = c; for (int r = c + 1; r < n; r++) if (Math.Abs(a[r, c]) > Math.Abs(a[p, c])) p = r;
            if (p != c) { for (int k = 0; k < n; k++) (a[c, k], a[p, k]) = (a[p, k], a[c, k]); (x[c], x[p]) = (x[p], x[c]); }
            for (int r = c + 1; r < n; r++) { double f = a[r, c] / a[c, c]; for (int k = c; k < n; k++) a[r, k] -= f * a[c, k]; x[r] -= f * x[c]; }
        }
        for (int c = n - 1; c >= 0; c--) { for (int k = c + 1; k < n; k++) x[c] -= a[c, k] * x[k]; x[c] /= a[c, c]; }
        return x;
    }

    /// <summary>The dimension from words up to the given length.</summary>
    public double Dimension(int longest)
    {
        double Determinant(double s)
        {
            var c = new double[longest + 1]; c[0] = 1;                                  // exp(-sum t_n / n) in powers: m c_m = -sum t_n c_(m-n)
            var t = new double[longest + 1];
            for (int n = 2; n <= longest; n++) foreach (double f in _factors[n]) t[n] += 6 * Math.Pow(Math.Abs(f), -s) / (1 - 1 / f);
            double sum = 1;
            for (int m = 1; m <= longest; m++) { for (int n = 1; n <= m; n++) c[m] -= t[n] * c[m - n] / m; sum += c[m]; }
            return sum;
        }
        double lo = 0.02, hi = 1.2;
        for (int k = 0; k < 60; k++) { double s = 0.5 * (lo + hi); if (Determinant(s) < 0) lo = s; else hi = s; }
        return 0.5 * (lo + hi);
    }
}
