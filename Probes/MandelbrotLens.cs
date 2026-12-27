// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2131 (spike): the potential of the Mandelbrot set, or of a Julia set of z^d + c, as a thin gravitational lens. Not wired
// into the app; MandelbrotLensProbe.cs runs it. Report: Docs/Technical/Mandelbrot-Lens-Spike.md.
//
// Lens potential psi = k G. G is the Green function of the set: zero on the set, harmonic outside, log|c| far away (Douady &
// Hubbard; stated for M by Berteloot & Dinh 2019). Its Laplacian is 2 pi times the harmonic measure of the boundary, so this is a real
// mass distribution of total mass k, all of it on the boundary (potential theory, Ransford 1995). Outside the set G = Re Phi with
// Phi analytic, so in complex notation (Bourassa & Kantowski 1975, Witt 1990)
//
//     beta = theta - k conj(Phi'(theta)),     det A = 1 - k^2 |Phi''(theta)|^2
//
// (Schneider, Ehlers & Falco 1992; Bartelmann 2010), and the critical curves are |Phi''| = 1/k. On the set there is no deflection.
//
// Iteration: start at the point itself (z = c for M, z = the pixel for a Julia set) with z' = 1, z'' = 0 and weight 1; each step
// divides the weight by d. Then Phi' = weight z'/z and Phi'' = weight (z''/z - (z'/z)^2). Starting at z = 0 instead halves the
// weight, which halves the mass.

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.FFMath;
using FracturingFog.Lensing;

namespace FracturingFog;

/// <summary>G, Phi' and Phi'' at one point; all zero on the set.</summary>
internal readonly record struct LensJet(double G, Complex D1, Complex D2, int Steps, bool Outside);

/// <summary>A lens map, as a struct so that the shooter's loop is compiled for it.</summary>
internal interface IRayMap
{
    void Map(double x, double y, out double bx, out double by);
}

/// <summary>The potential lens of z^d + c in the parameter plane (M, Multibrot) or the dynamical plane (Julia).</summary>
internal readonly struct PotentialLens(double strength, bool julia = false, Complex c = default, int degree = 2, int maxIter = 1000, double bail2 = 1e16) : IRayMap
{
    public readonly double Strength = strength;
    public readonly bool Julia = julia;
    public readonly Complex C = c;
    public readonly int Degree = degree;
    public readonly int MaxIter = maxIter;
    public readonly double Bail2 = bail2;

    public LensJet Eval(double x, double y)
    {
        var p = new Complex(x, y);
        if (Degree == 2 && !Julia && InMainBodies(x, y)) return default;
        Complex z = p, d1 = Complex.One, d2 = Complex.Zero, k = Julia ? C : p;
        double add = Julia ? 0 : 1, weight = 1;
        for (int n = 0; n < MaxIter; n++)
        {
            double m = z.Real * z.Real + z.Imaginary * z.Imaginary;
            if (m > Bail2)
            {
                Complex r = d1 / z;
                return new LensJet(weight * 0.5 * Math.Log(m), weight * r, weight * (d2 / z - r * r), n, true);
            }
            if (Degree == 2)
            {
                d2 = 2 * (d1 * d1 + z * d2);
                d1 = 2 * z * d1 + add;
                z = z * z + k;
            }
            else
            {
                Complex a = Power(z, Degree - 2), b = a * z;
                d2 = Degree * ((Degree - 1) * a * d1 * d1 + b * d2);
                d1 = Degree * b * d1 + add;
                z = b * z + k;
            }
            weight /= Degree;
        }
        return default;
    }

    public static Complex Power(Complex z, int n)
    {
        Complex r = Complex.One;
        for (int i = 0; i < n; i++) r *= z;
        return r;
    }

    /// <summary>The deflection alone, without Phi'': plain doubles, for the shooter.</summary>
    public void Map(double x, double y, out double bx, out double by)
    {
        bx = x; by = y;
        if (Degree != 2) { var j = Eval(x, y); bx -= Strength * j.D1.Real; by += Strength * j.D1.Imaginary; return; }
        if (!Julia && InMainBodies(x, y)) return;
        double zr = x, zi = y, dr = 1, di = 0, kr = Julia ? C.Real : x, ki = Julia ? C.Imaginary : y, add = Julia ? 0 : 1, weight = Strength;
        for (int n = 0; n < MaxIter; n++)
        {
            double r2 = zr * zr, i2 = zi * zi, m = r2 + i2;
            if (m > Bail2)
            {
                // beta = theta - k conj(z'/z) weight
                double q = weight / m;
                bx -= q * (dr * zr + di * zi);
                by += q * (di * zr - dr * zi);
                return;
            }
            double t = 2 * (zr * dr - zi * di) + add;
            di = 2 * (zr * di + zi * dr); dr = t;
            zi = 2 * zr * zi + ki; zr = r2 - i2 + kr;
            weight *= 0.5;
        }
    }

    /// <summary>The main cardioid and the period-2 disc of M.</summary>
    public static bool InMainBodies(double x, double y)
    {
        double q = (x - 0.25) * (x - 0.25) + y * y;
        return q * (q + (x - 0.25)) <= 0.25 * y * y || (x + 1) * (x + 1) + y * y <= 0.0625;
    }

    /// <summary>Phi' and Phi'' at the same point in quad-double with a bailout of 1e60: the truth for the double recurrence.</summary>
    public (Complex D1, Complex D2) Truth(double x, double y)
    {
        var (d1, d2, n) = Truth(new QD(x), new QD(y));
        double weight = Math.ScaleB(1, -n);
        return (weight * d1, weight * d2);
    }

    /// <summary>The same times 2^steps: far inside a spiral 2^-steps is too small for a double.</summary>
    public (Complex D1, Complex D2, int Steps) Truth(QD x, QD y)
    {
        QD zr = x, zi = y, ar = new(1.0), ai = new(0.0), br = new(0.0), bi = new(0.0), kr = Julia ? new QD(C.Real) : x, ki = Julia ? new QD(C.Imaginary) : y;
        for (int n = 0; n < 4 * MaxIter; n++)
        {
            QD m = zr * zr + zi * zi;
            if ((double)m > 1e120)
            {
                QD qr = (ar * zr + ai * zi) / m, qi = (ai * zr - ar * zi) / m;
                QD sr = (br * zr + bi * zi) / m - (qr * qr - qi * qi), si = (bi * zr - br * zi) / m - qr * qi * 2.0;
                return (new Complex((double)qr, (double)qi), new Complex((double)sr, (double)si), n);
            }
            (br, bi) = ((ar * ar - ai * ai + zr * br - zi * bi) * 2.0, (ar * ai * 2.0 + zr * bi + zi * br) * 2.0);
            (ar, ai) = ((zr * ar - zi * ai) * 2.0 + new QD(Julia ? 0.0 : 1.0), (zr * ai + zi * ar) * 2.0);
            (zr, zi) = (zr * zr - zi * zi + kr, zr * zi * 2.0 + ki);
        }
        return default;
    }
}

/// <summary>A lens given by a grid of psi, with central differences and bilinear interpolation: the route a density map would take.</summary>
internal readonly struct GridLens : IRayMap
{
    private readonly double[] _ax, _ay;
    private readonly int _n;
    private readonly double _x0, _y0, _inv;

    public GridLens(Func<double, double, double> psi, int n, double x0, double y0, double size)
    {
        double h = size / (n - 1);
        var v = new double[n * n];
        Parallel.For(0, n, j => { for (int i = 0; i < n; i++) v[j * n + i] = psi(x0 + i * h, y0 + j * h); });
        _ax = new double[n * n]; _ay = new double[n * n]; _n = n; _x0 = x0; _y0 = y0; _inv = 1 / h;
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                int l = Math.Max(0, i - 1), r = Math.Min(n - 1, i + 1), b = Math.Max(0, j - 1), t = Math.Min(n - 1, j + 1);
                _ax[j * n + i] = (v[j * n + r] - v[j * n + l]) / ((r - l) * h);
                _ay[j * n + i] = (v[t * n + i] - v[b * n + i]) / ((t - b) * h);
            }
    }

    public void Map(double x, double y, out double bx, out double by)
    {
        double u = (x - _x0) * _inv, v = (y - _y0) * _inv;
        int i = Math.Clamp((int)u, 0, _n - 2), j = Math.Clamp((int)v, 0, _n - 2), p = j * _n + i;
        u -= i; v -= j;
        double a = (1 - u) * (1 - v), b = u * (1 - v), c = (1 - u) * v, d = u * v;
        bx = x - (a * _ax[p] + b * _ax[p + 1] + c * _ax[p + _n] + d * _ax[p + _n + 1]);
        by = y - (a * _ay[p] + b * _ay[p + 1] + c * _ay[p + _n] + d * _ay[p + _n + 1]);
    }
}

/// <summary>Counts of rays per source pixel; row 0 is the top (largest beta_y).</summary>
internal sealed record LensShot(int[] Counts, int Width, int Height, double Pitch, double Spacing, long Rays, long Landed)
{
    public double Magnification(int i) => Counts[i] * Spacing * Spacing / (Pitch * Pitch);
}

internal static class LensShooter
{
    /// <summary>Inverse ray shooting (Kayser, Refsdal &amp; Stabell 1986) for any lens map: a jittered grid of rays over the box
    /// (lx, ly) +- reach, counted in a source view centred on (cx, cy).</summary>
    public static LensShot Shoot<TMap>(TMap map, int w, int h, double cx, double cy, double pitch, double lx, double ly, double reach, double raysPerPixel, CancellationToken ct = default)
        where TMap : struct, IRayMap
    {
        double spacing = pitch / Math.Sqrt(raysPerPixel);
        int n = (int)Math.Ceiling(2 * reach / spacing);
        var counts = new int[w * h];
        long landed = 0;
        double inv = 1 / pitch;
        Parallel.For(0, n, new ParallelOptions { CancellationToken = ct }, j =>
        {
            long local = 0;
            for (int i = 0; i < n; i++)
            {
                var (jx, jy) = MicrolensShooter.Jitter(i, j, 1);
                map.Map(lx - reach + (i + jx) * spacing, ly - reach + (j + jy) * spacing, out double bx, out double by);
                double px = (bx - cx) * inv + 0.5 * w, py = (cy - by) * inv + 0.5 * h;
                if (!(px >= 0 && py >= 0 && px < w && py < h)) continue;
                Interlocked.Increment(ref counts[(int)py * w + (int)px]);
                local++;
            }
            Interlocked.Add(ref landed, local);
        });
        return new LensShot(counts, w, h, pitch, spacing, (long)n * n, landed);
    }

    /// <summary>The same rays for a potential lens, skipping blocks of the lens plane that cannot reach the view. A block at a
    /// safe distance from the set moves by at most r (1 + k |Phi''|) plus a second-order margin across its radius r; a block near the
    /// set is split until it is <paramref name="leaf"/> rays wide and then shot, or left out once it is narrower than <paramref name="floor"/>
    /// (0 = never): there are too many of those in a deep view, and they carry little light. <paramref name="left"/> is their
    /// total area.</summary>
    public static LensShot ShootBlocks(PotentialLens map, int w, int h, double cx, double cy, double pitch, double lx, double ly, double reach, double raysPerPixel, out double left, double floor = 0, int leaf = 16)
    {
        double spacing = pitch / Math.Sqrt(raysPerPixel);
        long n = (long)Math.Ceiling(2 * reach / spacing), top = leaf; while (top < n) top *= 2;
        var counts = new int[w * h]; long landed = 0, rays = 0, dropped = 0; double inv = 1 / pitch, hw = 0.5 * w * pitch, hh = 0.5 * h * pitch;
        var work = new List<(long I, long J, long N)> { (0, 0, top) };
        while (work.Count > 0)
        {
            var next = new System.Collections.Concurrent.ConcurrentBag<(long, long, long)>();
            Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, work.Count), range =>
            {
                long mine = 0, hit = 0, lost = 0;
                for (int q = range.Item1; q < range.Item2; q++)
                {
                    var (bi, bj, bn) = work[q];
                    if (bi >= n || bj >= n) continue;
                    double x = lx - reach + (bi + 0.5 * bn) * spacing, y = ly - reach + (bj + 0.5 * bn) * spacing, r = 0.7072 * bn * spacing; bool safe = false;
                    var j = map.Eval(x, y);
                    if (j.Outside)
                    {
                        double a = Complex.Abs(j.D1), d = 0.25 * (1 - Math.Exp(-2 * j.G)) / a;     // at least this far from the set
                        if (r < 0.25 * d)
                        {
                            safe = true;
                            double move = r * (1 + map.Strength * Complex.Abs(j.D2)) + 12 * map.Strength * r * r * a / (d * d);
                            if (Math.Abs(x - map.Strength * j.D1.Real - cx) > hw + move || Math.Abs(y + map.Strength * j.D1.Imaginary - cy) > hh + move) continue;
                        }
                    }
                    else if (!map.Julia && map.Degree == 2 && InsideBy(x, y) > r)
                    {
                        safe = true;                                                             // no deflection
                        if (Math.Abs(x - cx) > hw + r || Math.Abs(y - cy) > hh + r) continue;
                    }
                    if (!safe && bn * spacing < floor) { lost += bn * bn; continue; }
                    if (bn > leaf) { long m = bn / 2; next.Add((bi, bj, m)); next.Add((bi + m, bj, m)); next.Add((bi, bj + m, m)); next.Add((bi + m, bj + m, m)); continue; }
                    for (long v = bj; v < bj + bn && v < n; v++)
                        for (long u = bi; u < bi + bn && u < n; u++)
                        {
                            var (jx, jy) = MicrolensShooter.Jitter((int)u, (int)v, 1); mine++;
                            map.Map(lx - reach + (u + jx) * spacing, ly - reach + (v + jy) * spacing, out double bx, out double by);
                            double px = (bx - cx) * inv + 0.5 * w, py = (cy - by) * inv + 0.5 * h;
                            if (px >= 0 && py >= 0 && px < w && py < h) { Interlocked.Increment(ref counts[(int)py * w + (int)px]); hit++; }
                        }
                }
                Interlocked.Add(ref rays, mine); Interlocked.Add(ref landed, hit); Interlocked.Add(ref dropped, lost);
            });
            work = [.. next];
        }
        left = dropped * spacing * spacing;
        return new LensShot(counts, w, h, pitch, spacing, rays, landed);
    }

    /// <summary>A lower bound for the distance from a point of the cardioid or the period-2 disc to the edge of that body.</summary>
    private static double InsideBy(double x, double y)
    {
        double disc = 0.25 - Math.Sqrt((x + 1) * (x + 1) + y * y);
        // |multiplier| = |1 - sqrt(1 - 4c)| < 1 on the cardioid; the multiplier's derivative is 2/|sqrt(1 - 4c)|.
        Complex s = Complex.Sqrt(new Complex(1 - 4 * x, -4 * y)); double m = Complex.Abs(1 - s);
        return Math.Max(disc, m < 1 ? 0.25 * (1 - m) * Complex.Abs(s) * 0.5 : 0);
    }

    /// <summary>How far from the lens an image of a source at distance b can be, for a point lens of mass k (the M lens is one from afar).</summary>
    public static double Reach(double b, double k) => 0.5 * (b + Math.Sqrt(b * b + 4 * k));
}

/// <summary>What the Mandelbrot lens should give, from routes that do not use the recurrence above.</summary>
internal static class LensTruth
{
    /// <summary>b_0 .. b_count of the map Psi(w) = w + sum b_m w^-m from outside the unit disc to outside M (Jungreis 1985;
    /// recurrence of Ewing &amp; Schober 1992).</summary>
    public static double[] Laurent(int count)
    {
        int levels = 1;
        while ((1L << (levels + 1)) - 1 <= count + 1) levels++;
        // beta[n][m]; beta[n][0] = 1, zero for 1 <= m < 2^(n+1) - 1.
        var beta = new double[levels + 2][];
        for (int n = 0; n < beta.Length; n++) { beta[n] = new double[count + 2]; beta[n][0] = 1; }
        for (int m = 1; m <= count + 1; m++)
            for (int n = levels; n >= 0; n--)
            {
                long first = (1L << (n + 1)) - 1;
                if (m < first) continue;
                double s = beta[n + 1][m] - beta[0][m - (int)first];
                for (long k = first; k <= m - first; k++) s -= beta[n][k] * beta[n][m - k];
                beta[n][m] = 0.5 * s;
            }
        return beta[0][1..];
    }

    /// <summary>c = Psi(w) and Phi', Phi'' there: Phi(Psi(w)) = log w gives Phi' = 1/(w Psi').</summary>
    public static (Complex C, Complex D1, Complex D2) FromSeries(double[] b, Complex w)
    {
        Complex c = w, s1 = Complex.One, s2 = Complex.Zero, inv = 1 / w, p = Complex.One;
        for (int m = 0; m < b.Length; m++)
        {
            c += b[m] * p;                                   // b_m w^-m
            s1 -= m * b[m] * p * inv;
            s2 += (double)m * (m + 1) * b[m] * p * inv * inv;
            p *= inv;
        }
        Complex d1 = 1 / (w * s1);
        return (c, d1, -(s1 + w * s2) * d1 * d1 / s1);
    }

    /// <summary>The centres of all components whose period divides n: the 2^(n-1) roots of the n-th iterate of 0 as a polynomial in c
    /// (Ehrlich-Aberth iteration).</summary>
    public static Complex[] Centres(int n)
    {
        int count = 1 << (n - 1);
        var r = new Complex[count];
        for (int i = 0; i < count; i++) r[i] = new Complex(-0.5, 0) + Complex.FromPolarCoordinates(1.6, 2 * Math.PI * (i + 0.37) / count);
        for (int it = 0; it < 500; it++)
        {
            double move = 0;
            var next = new Complex[count];
            Parallel.For(0, count, i =>
            {
                Complex z = r[i], d = 1;
                for (int k = 1; k < n; k++) { d = 2 * z * d + 1; z = z * z + r[i]; }
                Complex q = z / d, s = 0;
                for (int j = 0; j < count; j++) if (j != i) s += 1 / (r[i] - r[j]);
                next[i] = r[i] - q / (1 - q * s);
            });
            for (int i = 0; i < count; i++) move = Math.Max(move, Complex.Abs(next[i] - r[i]));
            r = next;
            if (move < 1e-15) break;
        }
        return r;
    }
}

/// <summary>The lens in a deep view: one high-precision reference orbit, every pixel a small offset from it, with rebasing (Zhuoran)
/// and, optionally, bilinear steps (BLA). The derivatives are carried in units of the view (s z' and s^2 z''), so they stay near 1 at
/// escape at any depth and need no wider number type.</summary>
internal sealed class DeepLens
{
    public readonly double Size;
    public readonly int RefSteps;
    private readonly double[] _zr, _zi;
    private readonly List<(Complex A, Complex B, double R)[]> _bla = [];
    public const double Bail2 = 1e16;

    public DeepLens(BigFloat cr, BigFloat ci, double size, int maxIter, double eps, double reach = 2)
    {
        Size = size;
        int p = cr.Precision; var zr = cr; var zi = ci; var lr = new List<double> { 0, cr.ToDouble() }; var li = new List<double> { 0, ci.ToDouble() };
        while (lr.Count <= maxIter)
        {
            var rr = BigFloat.Mul(zr, zr, p); var ii = BigFloat.Mul(zi, zi, p); var ri = BigFloat.Mul(zr, zi, p);
            zr = BigFloat.Add(BigFloat.Sub(rr, ii, p), cr, p); zi = BigFloat.Add(BigFloat.Add(ri, ri, p), ci, p);
            double a = zr.ToDouble(), b = zi.ToDouble(); lr.Add(a); li.Add(b);
            if (a * a + b * b > 1e6) break;
        }
        _zr = [.. lr]; _zi = [.. li]; RefSteps = _zr.Length - 1;
        if (eps <= 0) return;
        double dc = reach * size;
        // Step from Z_m to Z_m+1 (m >= 1); merged in pairs (Zhuoran 2022: validity radius, dc at most reach view sizes).
        var level = new (Complex A, Complex B, double R)[RefSteps - 1];
        for (int m = 1; m < RefSteps; m++) { var z = new Complex(_zr[m], _zi[m]); level[m - 1] = (2 * z, Complex.One, eps * Complex.Abs(z)); }
        while (level.Length > 0)
        {
            _bla.Add(level);
            var up = new (Complex A, Complex B, double R)[level.Length / 2];
            for (int i = 0; i < up.Length; i++)
            {
                var x = level[2 * i]; var y = level[2 * i + 1];
                double a = Complex.Abs(x.A);
                up[i] = (y.A * x.A, y.A * x.B + y.B, Math.Max(0, Math.Min(x.R, (y.R - Complex.Abs(x.B) * dc) / a)));
            }
            level = up;
        }
    }

    /// <summary>s Phi' and s^2 Phi'' at the centre + s (u, v), both times 2^steps, and the steps; zero when it does not escape.</summary>
    public (Complex D1, Complex D2, int Steps, long Work) Eval(double u, double v, int maxIter)
    {
        double s = Size, cr = s * u, ci = s * v, dr = cr, di = ci, ar = s, ai = 0, br = 0, bi = 0; int m = 1, n = 0; long work = 0;
        while (n < maxIter)
        {
            double zr = _zr[m] + dr, zi = _zi[m] + di, z2 = zr * zr + zi * zi, d2 = dr * dr + di * di;
            if (z2 > Bail2)
            {
                Complex z = new(zr, zi), r = new Complex(ar, ai) / z;
                return (r, new Complex(br, bi) / z - r * r, n, work);
            }
            if (z2 < d2 || m == RefSteps) { dr = zr; di = zi; m = 0; d2 = z2; }
            work++;
            if (_bla.Count > 0 && m > 0)
            {
                // The largest block that starts here and is still valid.
                int at = m - 1, best = -1;
                for (int l = 0; l < _bla.Count && (at & ((1 << l) - 1)) == 0; l++)
                {
                    int i = at >> l;
                    if (i >= _bla[l].Length || !(d2 < _bla[l][i].R * _bla[l][i].R) || n + (1 << l) > maxIter) break;
                    best = l;
                }
                if (best >= 1)
                {
                    var (A, B, _) = _bla[best][at >> best];
                    double t = A.Real * dr - A.Imaginary * di + B.Real * cr - B.Imaginary * ci; di = A.Real * di + A.Imaginary * dr + B.Real * ci + B.Imaginary * cr; dr = t;
                    t = A.Real * ar - A.Imaginary * ai + B.Real * s; ai = A.Real * ai + A.Imaginary * ar + B.Imaginary * s; ar = t;
                    t = A.Real * br - A.Imaginary * bi; bi = A.Real * bi + A.Imaginary * br; br = t;
                    m += 1 << best; n += 1 << best;
                    continue;
                }
            }
            double fr = _zr[m] + dr, fi = _zi[m] + di, e;
            e = 2 * (ar * ar - ai * ai + fr * br - fi * bi); bi = 2 * (2 * ar * ai + fr * bi + fi * br); br = e;
            e = 2 * (fr * ar - fi * ai) + s; ai = 2 * (fr * ai + fi * ar); ar = e;
            double gr = 2 * _zr[m] + dr, gi = 2 * _zi[m] + di;
            e = gr * dr - gi * di + cr; di = gr * di + gi * dr + ci; dr = e;
            m++; n++;
        }
        return default;
    }
}
