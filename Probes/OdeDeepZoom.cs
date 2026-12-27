// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// OdeDeepZoom.cs (#2133, spike) — the numerical core of OdeDeepZoomProbe: deep zoom into the fate boundaries of a flow.
//
// The idea is the escape-time deep zoom (one high-precision reference, low-precision offsets) carried over to an
// ordinary differential equation X' = f(X):
//
//   1. The view's centre is traced once in arbitrary precision (BigFloat), with a Taylor method.
//   2. The offset d of a neighbour obeys d' = f(X + d) - f(X). For a polynomial f that difference is expanded, so no
//      two nearly equal numbers are subtracted and double precision is enough for d, whatever its size.
//   3. While d is tiny that equation is linear, so its solution is one matrix for the whole picture (the variational
//      equations, two columns for the two launch axes). It is carried along the reference until the picture has grown
//      to a size s (about 1e-8), where a neighbour is an ordinary double-precision state X + d.
//   4. From there every pixel is an ordinary trace ("hand over"). Nothing is rebased: an offset of a chaotic flow
//      only has to grow once.
//
// Sources (details in Docs/Resources-Bibliography.md):
//   - Integrating the offset from a reference orbit and replacing the reference when the offset grows is Encke's method
//     of celestial mechanics; read in its modern form in Hernandez & Holman 2020 (arXiv:2010.13907, eqs. 1-7) and
//     Bartram & Wittig 2021 (arXiv:2102.00465, section 2.1). One reference for a whole picture is the escape-time
//     method (K. I. Martin; mathr 2021).
//   - Taylor method with order p = -ln(eps)/2 + 1 and step rho/e^2: Jorba & Zou 2005 (Experimental Mathematics 14).
//   - The roulette potential, its launch line and the published length 1.42e-15: Chen, Nishikawa & Motter 2017
//     (Phys. Rev. X 7, 021040), section III, appendices D and F.
//   - Henon & Heiles 1964: the potential.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

using FracturingFog.FFMath;

namespace FracturingFog;

/// <summary>The arithmetic a Taylor step needs, one implementation per number type.</summary>
internal interface IArith<T>
{
    static abstract T Add(T a, T b);
    static abstract T Mul(T a, T b);
    static abstract T Scale(T a, double b);
    static abstract T Over(T a, int n);
    static abstract double Double(T a);
}

internal readonly struct DoubleArith : IArith<double>
{
    public static double Add(double a, double b) => a + b;
    public static double Mul(double a, double b) => a * b;
    public static double Scale(double a, double b) => a * b;
    public static double Over(double a, int n) => a / n;
    public static double Double(double a) => a;
}

internal readonly struct SingleArith : IArith<float>
{
    public static float Add(float a, float b) => a + b;
    public static float Mul(float a, float b) => a * b;
    public static float Scale(float a, double b) => a * (float)b;
    public static float Over(float a, int n) => a / n;
    public static double Double(float a) => a;
}

internal readonly struct QuadArith : IArith<QD>
{
    public static QD Add(QD a, QD b) => a + b;
    public static QD Mul(QD a, QD b) => a * b;
    public static QD Scale(QD a, double b) => a * b;
    public static QD Over(QD a, int n) => a / (double)n;
    public static double Double(QD a) => (double)a;
}

internal readonly struct BigArith : IArith<BigFloat>
{
    public static BigFloat Add(BigFloat a, BigFloat b) => a + b;
    public static BigFloat Mul(BigFloat a, BigFloat b) => a * b;
    public static BigFloat Scale(BigFloat a, double b) => a * b;
    public static BigFloat Over(BigFloat a, int n) => a / BigFloat.FromDouble(n, a.Precision);
    public static double Double(BigFloat a) => a.ToDouble();
}

/// <summary>A flow with polynomial rates. Series 0..Dim-1 are the state, Dim + k is product k of two earlier series;
/// the rate of variable i is the sum of coefficient / divisor times a series.</summary>
internal sealed class PolyFlow
{
    public required int Dim { get; init; }
    public required (int A, int B)[] Products { get; init; }
    public required (int Series, int Num, int Den)[][] Rates { get; init; }
    public int Series => Dim + Products.Length;
}

/// <summary>One problem: a flow, its fates and its launch plane.</summary>
internal abstract class DeepCase
{
    public abstract string Name { get; }
    public abstract PolyFlow Flow { get; }
    /// <summary>The fate of a state, -1 = still running.</summary>
    public abstract int Fate(ReadOnlySpan<double> s);
    /// <summary>The launch state of (a, b); false = not a launch.</summary>
    public abstract bool Launch(BigFloat a, BigFloat b, int precision, BigFloat[] state);
    /// <summary>The derivatives of the launch state along a and b.</summary>
    public abstract void LaunchTangents(double[] state, double a, double b, double[] da, double[] db);
    public abstract double TimeCap { get; }

    /// <summary>The launch state in double precision.</summary>
    public bool Launch(double a, double b, double[] state)
    {
        var s = new BigFloat[Flow.Dim];
        if (!Launch(BigFloat.FromDouble(a, 128), BigFloat.FromDouble(b, 128), 128, s)) return false;
        for (int i = 0; i < s.Length; i++) state[i] = s[i].ToDouble();
        return true;
    }
}

/// <summary>Henon-Heiles, the section launch of the built-in family: x = 0, (a, b) = (y, py), px from the energy.</summary>
internal sealed class HenonHeilesCase(double energy, double timeCap) : DeepCase
{
    public override string Name => $"Henon-Heiles E = {energy}";
    public double Energy => energy;
    public override double TimeCap => timeCap;

    // x y px py | xx xy yy.  px' = -x - 2xy, py' = -y - xx + yy
    public override PolyFlow Flow { get; } = new()
    {
        Dim = 4, Products = [(0, 0), (0, 1), (1, 1)],
        Rates = [[(2, 1, 1)], [(3, 1, 1)], [(0, -1, 1), (5, -2, 1)], [(1, -1, 1), (4, -1, 1), (6, 1, 1)]],
    };

    public override int Fate(ReadOnlySpan<double> s)
        => s[0] * s[0] + s[1] * s[1] > 4.0 ? Scattering.HenonHeilesSystem.ExitOf(s[0], s[1]) : -1;

    public override bool Launch(BigFloat a, BigFloat b, int p, BigFloat[] s)
    {
        // 2 (E - V(0, a)) - b^2 with V(0, a) = a^2/2 - a^3/3
        BigFloat aa = a * a;
        BigFloat k = BigFloat.FromDouble(2 * energy, p) - aa + (aa * a) * 2.0 / BigFloat.FromDouble(3, p) - b * b;
        if (k.Sign <= 0) return false;
        s[0] = BigFloat.Zero(p); s[1] = a.WithPrecision(p); s[2] = BigFloatMath.Sqrt(k, p); s[3] = b.WithPrecision(p);
        return true;
    }

    public override void LaunchTangents(double[] s, double a, double b, double[] da, double[] db)
    {
        da[0] = 0; da[1] = 1; da[2] = (a * a - a) / s[2]; da[3] = 0;
        db[0] = 0; db[1] = 0; db[2] = -b / s[2]; db[3] = 1;
    }
}

/// <summary>The roulette of Chen, Nishikawa and Motter 2017 with their surface S2 = -r^3 cos 3t + (3/4) r^4 and friction
/// 0.2: a ball starts on the circle r = 2 at angle b with speed a along the circle.</summary>
internal sealed class RouletteCase(int turn) : DeepCase
{
    public override string Name => "Roulette S2";
    public override double TimeCap => 5000;

    // x y vx vy | xx yy xy x.xx x.yy y.xx y.yy.   r^3 cos 3t = x^3 - 3 x y^2
    //   vx' = 3xx - 3yy - 3(x.xx + x.yy) - vx/5,  vy' = -6xy - 3(y.xx + y.yy) - vy/5
    public override PolyFlow Flow { get; } = new()
    {
        Dim = 4, Products = [(0, 0), (1, 1), (0, 1), (0, 4), (0, 5), (1, 4), (1, 5)],
        Rates =
        [
            [(2, 1, 1)], [(3, 1, 1)],
            [(4, 3, 1), (5, -3, 1), (7, -3, 1), (8, -3, 1), (2, -1, 5)],
            [(6, -6, 1), (9, -3, 1), (10, -3, 1), (3, -1, 5)],
        ],
    };

    /// <summary>The potential is negative only inside three separate wells, which meet at the origin: once the energy is
    /// negative the ball stays in the one it is in.</summary>
    public override int Fate(ReadOnlySpan<double> s)
    {
        double x = s[0], y = s[1], rr = x * x + y * y;
        double e = 0.5 * (s[2] * s[2] + s[3] * s[3]) - (x * x * x - 3 * x * y * y) + 0.75 * rr * rr;
        if (e >= 0) return -1;
        int k = (int)Math.Round(Math.Atan2(y, x) / (2 * Math.PI / 3));
        return ((k % 3) + 3) % 3;
    }

    public override bool Launch(BigFloat a, BigFloat b, int p, BigFloat[] s)
    {
        var (sin, cos) = BigFloatMath.SinCos(b, p);
        s[0] = cos * 2.0; s[1] = sin * 2.0; s[2] = sin * a * -turn; s[3] = cos * a * turn;
        return true;
    }

    public override void LaunchTangents(double[] s, double a, double b, double[] da, double[] db)
    {
        double sin = Math.Sin(b), cos = Math.Cos(b);
        da[0] = 0; da[1] = 0; da[2] = -turn * sin; da[3] = turn * cos;
        db[0] = -2 * sin; db[1] = 2 * cos; db[2] = -turn * a * cos; db[3] = -turn * a * sin;
    }
}

/// <summary>Three degrees of freedom: V = (x^2 + y^2 + z^2)/2 + xyz, a cubic with the symmetry of a tetrahedron and four
/// saddles at energy 1/2, FF's pick as the simplest spatial relative of Henon-Heiles. Launched from x = 0 along x at
/// (y, z) = (a, b).</summary>
internal sealed class TetraCase(double energy, double timeCap) : DeepCase
{
    public override string Name => $"Tetrahedral cubic E = {energy}";
    public override double TimeCap => timeCap;
    public override PolyFlow Flow { get; } = new()
    {
        Dim = 6, Products = [(1, 2), (0, 2), (0, 1)],
        Rates = [[(3, 1, 1)], [(4, 1, 1)], [(5, 1, 1)], [(0, -1, 1), (6, -1, 1)], [(1, -1, 1), (7, -1, 1)], [(2, -1, 1), (8, -1, 1)]],
    };

    /// <summary>The saddles are at distance sqrt 3; the exits point along them.</summary>
    public override int Fate(ReadOnlySpan<double> s)
    {
        double x = s[0], y = s[1], z = s[2];
        if (x * x + y * y + z * z <= 12.0) return -1;
        double a = -x - y - z, b = -x + y + z, c = x - y + z, d = x + y - z;
        double m = Math.Max(Math.Max(a, b), Math.Max(c, d));
        return m == a ? 0 : m == b ? 1 : m == c ? 2 : 3;
    }

    public override bool Launch(BigFloat a, BigFloat b, int p, BigFloat[] s)
    {
        BigFloat k = BigFloat.FromDouble(2 * energy, p) - a * a - b * b;
        if (k.Sign <= 0) return false;
        s[0] = BigFloat.Zero(p); s[1] = a.WithPrecision(p); s[2] = b.WithPrecision(p);
        s[3] = BigFloatMath.Sqrt(k, p); s[4] = BigFloat.Zero(p); s[5] = BigFloat.Zero(p);
        return true;
    }

    public override void LaunchTangents(double[] s, double a, double b, double[] da, double[] db)
    {
        Array.Clear(da); Array.Clear(db);
        da[1] = 1; da[3] = -a / s[3];
        db[2] = 1; db[3] = -b / s[3];
    }
}

/// <summary>Taylor steps for a <see cref="PolyFlow"/> in any arithmetic.</summary>
internal static class Taylor
{
    /// <summary>Orders whose last terms, at steps of rho/e^2, are at the rounding level of double and single.</summary>
    public const int DoubleOrder = 20, SingleOrder = 9;

    /// <summary>Jorba and Zou's order for a local error <paramref name="eps"/>.</summary>
    public static int OrderFor(double log10Eps) => (int)Math.Ceiling(-log10Eps * Math.Log(10) / 2 + 1);

    /// <summary>The coefficients of every series up to order n; the states' order 0 is set by the caller.
    /// Layout: c[series * (n + 1) + order].</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Coefficients<T, TA>(PolyFlow f, T[] c, int n) where TA : struct, IArith<T>
    {
        int w = n + 1;
        for (int k = 0; k <= n; k++)
        {
            for (int p = 0; p < f.Products.Length; p++)
            {
                var (a, b) = f.Products[p];
                int ia = a * w, ib = b * w;
                T sum;
                if (a == b)
                {
                    // a square: the two halves of the sum are equal
                    int half = (k - 1) / 2;
                    if (k == 0) sum = TA.Mul(c[ia], c[ia]);
                    else
                    {
                        sum = TA.Mul(c[ia], c[ia + k]);
                        for (int j = 1; j <= half; j++) sum = TA.Add(sum, TA.Mul(c[ia + j], c[ia + k - j]));
                        sum = TA.Add(sum, sum);
                        if ((k & 1) == 0) sum = TA.Add(sum, TA.Mul(c[ia + k / 2], c[ia + k / 2]));
                    }
                }
                else
                {
                    sum = TA.Mul(c[ia], c[ib + k]);
                    for (int j = 1; j <= k; j++) sum = TA.Add(sum, TA.Mul(c[ia + j], c[ib + k - j]));
                }
                c[(f.Dim + p) * w + k] = sum;
            }
            if (k < n) Rates<T, TA>(f, c, w, k);
        }
    }

    /// <summary>The coefficients of the offset d of a neighbour of X: every product a b of series becomes
    /// da b + a db + da db, the last only if <paramref name="full"/> (without it: the variational equations).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Offsets<T, TA>(PolyFlow f, T[] x, int xw, T[] d, int n, bool full) where TA : struct, IArith<T>
    {
        int w = n + 1;
        for (int k = 0; k <= n; k++)
        {
            for (int p = 0; p < f.Products.Length; p++)
            {
                var (a, b) = f.Products[p];
                T sum = TA.Add(TA.Mul(d[a * w], x[b * xw + k]), TA.Mul(x[a * xw], d[b * w + k]));
                for (int j = 1; j <= k; j++)
                    sum = TA.Add(sum, TA.Add(TA.Mul(d[a * w + j], x[b * xw + k - j]), TA.Mul(x[a * xw + j], d[b * w + k - j])));
                if (full)
                    for (int j = 0; j <= k; j++) sum = TA.Add(sum, TA.Mul(d[a * w + j], d[b * w + k - j]));
                d[(f.Dim + p) * w + k] = sum;
            }
            if (k < n) Rates<T, TA>(f, d, w, k);
        }
    }

    private static void Rates<T, TA>(PolyFlow f, T[] c, int w, int k) where TA : struct, IArith<T>
    {
        for (int i = 0; i < f.Dim; i++)
        {
            var r = f.Rates[i];
            T sum = Term(r[0]);
            for (int m = 1; m < r.Length; m++) sum = TA.Add(sum, Term(r[m]));
            c[i * w + k + 1] = TA.Over(sum, k + 1);
        }

        T Term((int Series, int Num, int Den) q)
        {
            T v = c[q.Series * w + k];
            if (q.Num != 1) v = TA.Scale(v, q.Num);
            return q.Den == 1 ? v : TA.Over(v, q.Den);
        }
    }

    /// <summary>The step rho / e^2, rho from the last two orders of the state.</summary>
    public static double StepOf<T, TA>(PolyFlow f, T[] c, int n) where TA : struct, IArith<T>
    {
        int w = n + 1;
        double size = 1.0, last = 0.0, before = 0.0;
        for (int i = 0; i < f.Dim; i++)
        {
            size = Math.Max(size, Math.Abs(TA.Double(c[i * w])));
            last = Math.Max(last, Math.Abs(TA.Double(c[i * w + n])));
            before = Math.Max(before, Math.Abs(TA.Double(c[i * w + n - 1])));
        }
        double rho = Math.Min(Math.Pow(size / last, 1.0 / n), Math.Pow(size / before, 1.0 / (n - 1)));
        return Math.Min(rho * Math.Exp(-2.0), 1.0);
    }

    /// <summary>The states at time h of the step (Horner).</summary>
    public static void Advance<T, TA>(PolyFlow f, T[] c, int n, double h, Span<T> to) where TA : struct, IArith<T>
    {
        int w = n + 1;
        for (int i = 0; i < f.Dim; i++)
        {
            T v = c[i * w + n];
            for (int k = n - 1; k >= 0; k--) v = TA.Add(TA.Scale(v, h), c[i * w + k]);
            to[i] = v;
        }
    }

    /// <summary>Trace a state to its fate. Returns the fate (-1 at the time limit), the time and the steps.</summary>
    public static (int Fate, double Time, int Steps) Trace<T, TA>(DeepCase q, T[] state, double time, int order) where TA : struct, IArith<T>
    {
        var f = q.Flow;
        var c = new T[f.Series * (order + 1)];
        Span<double> d = stackalloc double[f.Dim];
        int steps = 0;
        while (true)
        {
            for (int i = 0; i < f.Dim; i++) d[i] = TA.Double(state[i]);
            int fate = q.Fate(d);
            if (fate >= 0 || time >= q.TimeCap) return (fate, time, steps);
            for (int i = 0; i < f.Dim; i++) c[i * (order + 1)] = state[i];
            Coefficients<T, TA>(f, c, order);
            // The step as a short binary fraction, so that multiplying by it is cheap in any arithmetic.
            double h = Short(StepOf<T, TA>(f, c, order));
            if (!(h > 1e-12)) return (-1, time, steps);
            Advance<T, TA>(f, c, order, h, state);
            time += h; steps++;
        }
    }

    public static double Short(double h) => double.IsFinite(h) && h > 0 ? BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(h) & ~0xFFFFFFFFFFL) : 0;
}

/// <summary>The reference: the centre's trajectory, traced in arbitrary precision, kept in double precision with its
/// Taylor coefficients and the two launch tangents at every step.</summary>
internal sealed class DeepReference
{
    private const int Order = Taylor.DoubleOrder;

    public required DeepCase Case { get; init; }
    /// <summary>Half the width of the picture.</summary>
    public required double Scale { get; init; }
    public List<double> Times { get; } = [];
    public List<double> Steps { get; } = [];
    /// <summary>State at the start of each step.</summary>
    public List<double[]> States { get; } = [];
    /// <summary>Coefficients of every series over each step, in double.</summary>
    public List<double[]> Coefficients { get; } = [];
    /// <summary>Tangents times <see cref="Scale"/> at the start of each step, along a and b.</summary>
    public List<double[]> TangentA { get; } = [];
    public List<double[]> TangentB { get; } = [];
    /// <summary>The centre's own fate, if it ended before the picture had grown.</summary>
    public int Fate { get; private set; } = -1;
    public double Milliseconds { get; private set; }

    public static double Norm(double[] v) { double m = 0; foreach (double x in v) m = Math.Max(m, Math.Abs(x)); return m; }

    /// <summary>Trace the centre until the picture has grown to <paramref name="until"/>: in quad-double while its 62 digits
    /// are enough, else in <see cref="BigFloat"/> (four to five times slower at the same number of digits).</summary>
    public static DeepReference? Build(DeepCase q, BigFloat a, BigFloat b, double scale, double until = 0.05, double digits = 0)
    {
        if (digits == 0) digits = Math.Max(0, -Math.Log10(scale)) + 14;     // local error: 1e-14 of the picture
        int precision = (int)Math.Ceiling(digits * 3.33) + 24;
        return digits <= 54
            ? Build<QD, QuadArith>(q, a, b, scale, until, digits, 240, DeepTruth.ToQuad)
            : Build<BigFloat, BigArith>(q, a, b, scale, until, digits, precision, v => v);
    }

    private static DeepReference? Build<T, TA>(DeepCase q, BigFloat a, BigFloat b, double scale, double until, double digits, int precision, Func<BigFloat, T> from) where TA : struct, IArith<T>
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int n = Taylor.OrderFor(-digits);
        var f = q.Flow;
        var start = new BigFloat[f.Dim];
        if (!q.Launch(a.WithPrecision(precision), b.WithPrecision(precision), precision, start)) return null;
        T[] x = Array.ConvertAll(start, v => from(v));
        var r = new DeepReference { Case = q, Scale = scale };
        var s = Array.ConvertAll(x, TA.Double);
        var ta = new double[f.Dim]; var tb = new double[f.Dim];
        q.LaunchTangents(s, a.ToDouble(), b.ToDouble(), ta, tb);
        for (int i = 0; i < f.Dim; i++) { ta[i] *= scale; tb[i] *= scale; }

        var c = new T[f.Series * (n + 1)];
        var d = new double[f.Series * (Order + 1)];
        double t = 0;
        while (true)
        {
            r.Times.Add(t); r.States.Add((double[])s.Clone()); r.TangentA.Add((double[])ta.Clone()); r.TangentB.Add((double[])tb.Clone());
            r.Fate = q.Fate(s);
            if (r.Fate >= 0 || t >= q.TimeCap || Math.Max(Norm(ta), Norm(tb)) > until) break;
            for (int i = 0; i < f.Dim; i++) c[i * (n + 1)] = x[i];
            Taylor.Coefficients<T, TA>(f, c, n);
            double h = Taylor.Short(Taylor.StepOf<T, TA>(f, c, n));
            var kept = new double[f.Series * (Order + 1)];
            for (int i = 0; i < f.Series; i++)
                for (int k = 0; k <= Math.Min(n, Order); k++) kept[i * (Order + 1) + k] = TA.Double(c[i * (n + 1) + k]);
            r.Coefficients.Add(kept); r.Steps.Add(h);
            Taylor.Advance<T, TA>(f, c, n, h, x);
            foreach (var tan in new[] { ta, tb })
            {
                for (int i = 0; i < f.Dim; i++) d[i * (Order + 1)] = tan[i];
                Taylor.Offsets<double, DoubleArith>(f, kept, Order + 1, d, Order, full: false);
                Taylor.Advance<double, DoubleArith>(f, d, Order, h, tan);
            }
            for (int i = 0; i < f.Dim; i++) s[i] = TA.Double(x[i]);
            t += h;
        }
        r.Milliseconds = clock.Elapsed.TotalMilliseconds;
        return r;
    }

    /// <summary>The first step at which the picture has grown to <paramref name="s"/> (the last one if it never does).</summary>
    public int StepAt(double s)
    {
        for (int k = 0; k < Times.Count; k++)
            if (Math.Max(Norm(TangentA[k]), Norm(TangentB[k])) >= s) return k;
        return Times.Count - 1;
    }

    /// <summary>A pixel at (u, v), each in -1..1: hand over at step k, then an ordinary double trace.</summary>
    public (int Fate, double Time, int Steps) Pixel(int k, double u, double v)
    {
        var x = new double[Case.Flow.Dim];
        for (int i = 0; i < x.Length; i++) x[i] = States[k][i] + (u * TangentA[k][i] + v * TangentB[k][i]);
        return Taylor.Trace<double, DoubleArith>(Case, x, Times[k], Taylor.DoubleOrder);
    }

    /// <summary>How far a pixel at the corner (u, v) is from the linear step at step k, as a part of the grown view: the
    /// test that one reference and one matrix are good enough (the place of an escape-time glitch test).</summary>
    public double Bend(int k, double u, double v)
    {
        var f = Case.Flow;
        const int W = Order + 1;
        var d = new double[f.Series * W]; var at = new double[f.Dim];
        for (int i = 0; i < f.Dim; i++) at[i] = u * TangentA[0][i] + v * TangentB[0][i];
        for (int j = 0; j < k; j++)
        {
            for (int i = 0; i < f.Dim; i++) d[i * W] = at[i];
            Taylor.Offsets<double, DoubleArith>(f, Coefficients[j], W, d, Order, full: true);
            Taylor.Advance<double, DoubleArith>(f, d, Order, Steps[j], at);
        }
        double off = 0;
        for (int i = 0; i < f.Dim; i++) off = Math.Max(off, Math.Abs(at[i] - (u * TangentA[k][i] + v * TangentB[k][i])));
        return off / Math.Max(Norm(TangentA[k]), Norm(TangentB[k]));
    }

    /// <summary>The same with the offset integrated on its own from step k until it has the size <paramref name="until"/>.</summary>
    public (int Fate, double Time, int Steps) PixelOffset<T, TA>(int k, double u, double v, double until, int order, Func<double, T> from) where TA : struct, IArith<T>
    {
        var f = Case.Flow;
        int xw = Order + 1, w = order + 1, steps = 0;
        var d = new T[f.Series * w];
        var x = new T[f.Series * xw];
        var at = new T[f.Dim];
        for (int i = 0; i < f.Dim; i++) at[i] = from(u * TangentA[k][i] + v * TangentB[k][i]);
        for (; k < Steps.Count; k++, steps++)
        {
            double size = 0;
            for (int i = 0; i < f.Dim; i++) size = Math.Max(size, Math.Abs(TA.Double(at[i])));
            if (size >= until) break;
            for (int i = 0; i < x.Length; i++) x[i] = from(Coefficients[k][i]);
            for (int i = 0; i < f.Dim; i++) d[i * w] = at[i];
            Taylor.Offsets<T, TA>(f, x, xw, d, order, full: true);
            Taylor.Advance<T, TA>(f, d, order, Steps[k], at);
        }
        for (int i = 0; i < f.Dim; i++) at[i] = TA.Add(from(States[k][i]), at[i]);
        var o = Taylor.Trace<T, TA>(Case, at, Times[k], order);
        return (o.Fate, o.Time, o.Steps + steps);
    }
}

/// <summary>Ground truth: every pixel traced on its own in quad-double (about 62 digits) from its own launch point, with no
/// reference, no offset and no linear step.</summary>
internal static class DeepTruth
{
    public static QD ToQuad(BigFloat v)
    {
        double a = v.ToDouble(); v -= BigFloat.FromDouble(a, v.Precision);
        double b = v.ToDouble(); v -= BigFloat.FromDouble(b, v.Precision);
        double c = v.ToDouble(); v -= BigFloat.FromDouble(c, v.Precision);
        return new QD(a, b, c, v.ToDouble());
    }

    public static (int Fate, double Time, int Steps) Pixel(DeepCase q, BigFloat a, BigFloat b, double du, double dv, double digits)
    {
        const int P = 240;
        var s = new BigFloat[q.Flow.Dim];
        if (!q.Launch(a.WithPrecision(P) + BigFloat.FromDouble(du, P), b.WithPrecision(P) + BigFloat.FromDouble(dv, P), P, s)) return (-2, 0, 0);
        var x = new QD[s.Length];
        for (int i = 0; i < x.Length; i++) x[i] = ToQuad(s[i]);
        return Taylor.Trace<QD, QuadArith>(q, x, 0, Taylor.OrderFor(-digits));
    }
}

/// <summary>A line of launches, or a descent along it.</summary>
internal static class DeepLine
{
    /// <summary>Below this half-width a line is traced from a reference, above it straight from its launch points.</summary>
    public const double Direct = 1e-7;
    /// <summary>The size at which a picture is handed over to the double trace.</summary>
    public const double HandOver = 1e-8;

    /// <summary>The fates of n launches a + scale * u, u from -1 to 1, at fixed b.</summary>
    public static int[] Scan(DeepCase q, BigFloat a, BigFloat b, double scale, int n, bool parallel, out double growthTime)
    {
        var fates = new int[n];
        growthTime = double.NaN;
        Action<int> one;
        if (scale > Direct)
        {
            double a0 = a.ToDouble(), b0 = b.ToDouble();
            one = i =>
            {
                var s = new double[q.Flow.Dim];
                fates[i] = q.Launch(a0 + scale * U(i, n), b0, s) ? Taylor.Trace<double, DoubleArith>(q, s, 0, Taylor.DoubleOrder).Fate : -2;
            };
        }
        else
        {
            var r = DeepReference.Build(q, a, b, scale, HandOver);
            if (r == null) { Array.Fill(fates, -2); return fates; }
            int k = r.Times.Count - 1;
            growthTime = r.Times[k];
            one = i => fates[i] = r.Pixel(k, U(i, n), 0).Fate;
        }
        if (parallel) Parallel.For(0, n, one); else for (int i = 0; i < n; i++) one(i);
        return fates;
    }

    public static double U(int i, int n) => 2.0 * i / (n - 1) - 1.0;

    /// <summary>Follow the boundary down to a half-width: at each level pick one pair of neighbours with different fates
    /// at random and look closer there. Returns the centre along a.</summary>
    public static BigFloat Descend(DeepCase q, BigFloat a, BigFloat b, ref double scale, double target, Random rng, int precision)
    {
        const int N = 1025;
        a = a.WithPrecision(precision);
        while (scale > target)
        {
            var fates = Scan(q, a, b, scale, N, true, out _);
            var pairs = new List<int>();
            for (int i = 0; i + 1 < N; i++) if (fates[i] >= 0 && fates[i + 1] >= 0 && fates[i] != fates[i + 1]) pairs.Add(i);
            if (pairs.Count == 0) throw new InvalidOperationException($"no boundary left at half-width {scale:0.0e+0}");
            int k = pairs[rng.Next(pairs.Count)];
            a += BigFloat.FromDouble(scale * (U(k, N) + 1.0 / (N - 1)), precision);
            scale = Math.Max(target, scale / 128);
        }
        return a;
    }
}
