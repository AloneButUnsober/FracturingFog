// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2378 (spike): the q-state Potts magnet on a hierarchical lattice, where every bond is replaced by two parallel branches of `Series` bonds.
// Series = 2 is the diamond lattice, whose exact renormalisation is Magnet 1 (Derrida, De Seze & Itzykson 1983; Bhattacharjee 2024, eqs. 17 to 20);
// Series = 3 gives Magnet 2. y = exp(J/T) is the weight of a satisfied bond, q the number of spin states.
// Bibliography: Docs/Resources-Bibliography.md#potts-magnet.

using System;
using System.Numerics;

namespace FracturingFog.Potts;

internal enum Phase { None, Disordered, Ordered }

/// <summary>Everything per bond: ln|Z|, its derivative along ln y (the share of satisfied bonds, complex off the real axis) and along q.</summary>
internal readonly record struct Bond(double LnZ, Complex Energy, Complex DLnZdQ);

internal readonly record struct PottsLattice(int Series)
{
    public static readonly PottsLattice Magnet1 = new(2), Magnet2 = new(3);

    /// <summary>Bonds that replace one bond.</summary>
    public int Bonds => 2 * Series;

    /// <summary>Weights of one branch with equal ends and with different ends, for a bond of weights (u, v).</summary>
    private (Complex Same, Complex Diff) Branch(Complex u, Complex v, Complex q)
    {
        Complex a = u * u + (q - 1) * v * v, b = v * (2 * u + (q - 2) * v);
        return Series == 2 ? (a, b) : (a * u + (q - 1) * b * v, a * v + b * u + (q - 2) * b * v);
    }

    public Complex Step(Complex y, Complex q)
    {
        var (a, b) = Branch(y, 1, q); var r = a / b;
        return r * r;
    }

    public (Phase Phase, int Steps) Fate(Complex y, Complex q, int max, double near = 1e-9, double far = 1e8)
    {
        for (int n = 0; n < max; n++)
        {
            if (!(y.Magnitude < far)) return (Phase.Ordered, n);
            if ((y - 1).Magnitude < near) return (Phase.Disordered, n);
            y = Step(y, q);
        }
        return (Phase.None, max);
    }

    /// <summary>
    /// ln|Z| per bond of the infinite lattice, as the weighted sum over the orbit in homogeneous weights (u : v). Every step adds Bonds^-(j+1) times the
    /// logarithm of the factor taken out, so a pole of the map (v = 0) is an ordinary point. The two derivatives are carried along exactly.
    /// </summary>
    public Bond Evaluate(Complex y, Complex q, int terms = 30)
    {
        Complex u = y, v = 1, uy = y, vy = 0, uq = 0, vq = 0, energy = 0, dq = 0; double lnZ = 0, weight = 1;
        for (int j = 0; ; j++)
        {
            bool top = u.Magnitude >= v.Magnitude; Complex s = top ? u : v, sy = top ? uy : vy, sq = top ? uq : vq;
            lnZ += weight * Math.Log(s.Magnitude); energy += weight * (sy / s); dq += weight * (sq / s);
            (u, v, uy, vy, uq, vq) = (u / s, v / s, (uy - u / s * sy) / s, (vy - v / s * sy) / s, (uq - u / s * sq) / s, (vq - v / s * sq) / s);
            if (j == terms) return new(lnZ, energy, dq);
            // One generation: two parallel branches, so both weights are squared. Derivatives by the product rule.
            Complex A = u * u + (q - 1) * v * v, B = v * (2 * u + (q - 2) * v);
            Complex Ay = 2 * (u * uy + (q - 1) * v * vy), By = vy * (2 * u + (q - 2) * v) + v * (2 * uy + (q - 2) * vy);
            Complex Aq = 2 * (u * uq + (q - 1) * v * vq) + v * v, Bq = vq * (2 * u + (q - 2) * v) + v * (2 * uq + (q - 2) * vq) + v * v;
            if (Series == 3)
                (A, B, Ay, By, Aq, Bq) = (A * u + (q - 1) * B * v, A * v + B * u + (q - 2) * B * v,
                    Ay * u + A * uy + (q - 1) * (By * v + B * vy), Ay * v + A * vy + By * u + B * uy + (q - 2) * (By * v + B * vy),
                    Aq * u + A * uq + (q - 1) * (Bq * v + B * vq) + B * v, Aq * v + A * vq + Bq * u + B * uq + (q - 2) * (Bq * v + B * vq) + B * v);
            (u, v, uy, vy, uq, vq) = (A * A, B * B, 2 * A * Ay, 2 * B * By, 2 * A * Aq, 2 * B * Bq);
            weight /= Bonds;
        }
    }

    /// <summary>The ordering temperature as y = exp(J/T): the repelling fixed point above 1, and the slope of the map there.</summary>
    public (double Y, double Slope) Critical(double q)
    {
        double lo = 1 + 1e-9, hi = 100;   // below it y falls to 1, above it y grows
        for (int i = 0; i < 200; i++) { double m = (lo + hi) / 2; if (Step(m, q).Real < m) lo = m; else hi = m; }
        double h = 1e-5 * lo;
        return (lo, (Step(lo + h, q).Real - Step(lo - h, q).Real) / (2 * h));
    }

    /// <summary>ln Z of generation n by summing every spin: the check that needs no renormalisation.</summary>
    public double LnZBySpins(double y, int q, int generation)
    {
        var bonds = new System.Collections.Generic.List<(int A, int B)> { (0, 1) }; int spins = 2;
        for (int g = 0; g < generation; g++)
        {
            var next = new System.Collections.Generic.List<(int, int)>();
            foreach (var (a, b) in bonds)
                for (int branch = 0; branch < 2; branch++)
                {
                    int from = a;
                    for (int k = 1; k < Series; k++) { next.Add((from, spins)); from = spins++; }
                    next.Add((from, b));
                }
            bonds = next;
        }
        var s = new int[spins]; double z = 0;
        while (true)
        {
            int same = 0; foreach (var (a, b) in bonds) if (s[a] == s[b]) same++;
            z += Math.Pow(y, same);
            int i = 0; while (i < spins && ++s[i] == q) s[i++] = 0;
            if (i == spins) return Math.Log(z);
        }
    }

    /// <summary>ln Z of generation n by the recursion: the same sum stopped early, closed by Z of one bond, q (y + q - 1).</summary>
    public double LnZByMap(double y, double q, int generation)
    {
        double sum = 0, bonds = Math.Pow(Bonds, generation); Complex z = y;
        for (int j = 0; j < generation; j++)
        {
            bonds /= Bonds; sum += bonds * 2 * Math.Log(Branch(z, 1, q).Diff.Magnitude); z = Step(z, q);
        }
        return sum + Math.Log((q * (z + q - 1)).Magnitude);
    }
}
