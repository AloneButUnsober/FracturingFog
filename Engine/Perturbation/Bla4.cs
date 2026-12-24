// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1938 (epic #1253, after D7) — the bilinear approximation for two-state plans (Phoenix, Spider, User
// Equation prev). The state is s = (z, w) in R⁴, so a skip of l steps is
//     δs_{n+l} = A·δs_n + B·ε      (A real 4×4, B real 4×2),    merged as A = A₂·A₁, B = A₂·B₁ + B₂.
// This is Zhuoran's BLA with mathr 2022's operator norms (Docs/Resources-Bibliography.md,
// #mathr-deep-zoom-2022; Bla2.cs), on a state of twice the size.
//
// When a skip holds. The one-state tables keep a radius: ε times the step's smallest gain over its second
// derivative. Two states break that: Spider's step loses a direction at z = 0, its fixed point, and so
// does Phoenix's for a small p, so the smallest gain and the radius go to 0 exactly where deep views sit.
// An entry therefore keeps a bound on what the whole skip drops,
//     |error| ≤ K₂·|δs|² + K₁·|δs|·|ε| + K₀·|ε|²,
// and is taken when that is at most the tolerance times the δs it arrives at. With a = ‖A₁‖, b = ‖B₁‖ the
// middle δs is at most a·|δs| + b·|ε|, so two skips merge by
//     K₂ = ‖A₂‖·K₂₁ + K₂₂·a²,   K₁ = ‖A₂‖·K₁₁ + 2·K₂₂·a·b + K₁₂·a,
//     K₀ = ‖A₂‖·K₀₁ + K₂₂·b² + K₁₂·b + K₀₂.
// That bound counts second-order terms, so it only holds while δs is small at every step inside the skip,
// not just at its ends: a skip may cover an orbit that spreads by 1e30 and then falls onto an attracting
// cycle, where the end looks harmless. So each step also has a limit on |δs|: K₂·|δs| ≤ tolerance·‖A‖ (its
// norm, not its smallest gain), and no fold, cut or jump (abs, atan2, floor) in reach. Limits merge as
// Bla2's radii do: min(M₁, (M₂ − b·|ε|) / a).
//
// A is kept as four 2×2 blocks. Its norm is bounded by the norm of the 2×2 matrix of the blocks' norms:
// never too small, and exact once one direction dominates a complex-linear A, as in every long skip.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace FracturingFog.Perturbation;

/// <summary>A real 4×4 matrix acting on (z, w) as (re, im) columns, in 2×2 blocks: <c>Zw</c> takes w's
/// input to z's output.</summary>
public readonly record struct StateMat(RealMat2 Zz, RealMat2 Zw, RealMat2 Wz, RealMat2 Ww)
{
    public static StateMat operator *(in StateMat x, in StateMat y) => new(
        x.Zz * y.Zz + x.Zw * y.Wz, x.Zz * y.Zw + x.Zw * y.Ww,
        x.Wz * y.Zz + x.Ww * y.Wz, x.Wz * y.Zw + x.Ww * y.Ww);

    /// <summary>An upper bound of the operator norm (see the file header).</summary>
    public double NormBound => new RealMat2(Zz.Norm, Zw.Norm, Wz.Norm, Ww.Norm).Norm;
}

/// <summary>One bilinear approximation of <see cref="L"/> steps of a two-state map: δs′ = A·δs + (Bz, Bw)·ε,
/// off by at most K2·|δs|² + K1·|δs||ε| + K0·|ε|² while |δs| &lt; <see cref="Max"/>. <see cref="R"/> is a
/// quick test only: past it no δs can pass.</summary>
public readonly record struct Bla4(StateMat A, RealMat2 Bz, RealMat2 Bw, double K2, double K1, double K0, double Max, double R, int L)
{
    private double BNorm => new RealMat2(Bz.Norm, 0, Bw.Norm, 0).Norm;

    /// <summary>One step, with <see cref="Max"/> set from its second-order terms and
    /// <paramref name="fold"/>, the |δs| that reaches the nearest fold.</summary>
    public static Bla4 Step(in StateMat a, in RealMat2 bz, in RealMat2 bw, double k2, double k1, double k0, double fold, double tol, double dcMax)
    {
        var e = new Bla4(a, bz, bw, k2, k1, k0, 0, 0, 1);
        double n = tol * a.NormBound;
        double max = k2 > 0 ? n / k2 : double.MaxValue;
        if (k1 * dcMax > n || k0 * dcMax > tol * e.BNorm) max = 0;
        return e with { Max = Math.Min(fold, max) };
    }

    /// <summary>Skip x then y, for |ε| ≤ <paramref name="dcMax"/>.</summary>
    public static Bla4 Merge(in Bla4 x, in Bla4 y, double dcMax)
    {
        double a = x.A.NormBound, b = x.BNorm, n = y.A.NormBound;
        return new Bla4(y.A * x.A, y.A.Zz * x.Bz + y.A.Zw * x.Bw + y.Bz, y.A.Wz * x.Bz + y.A.Ww * x.Bw + y.Bw,
            n * x.K2 + a * (a * y.K2),
            n * x.K1 + 2 * (a * (b * y.K2)) + a * y.K1,
            n * x.K0 + b * (b * y.K2) + b * y.K1 + y.K0,
            Math.Min(x.Max, Math.Max(0.0, y.Max - b * dcMax) / Math.Max(a, 1e-300)), 0, x.L + y.L);
    }

    /// <summary>With <see cref="R"/> set: at least the largest |δs| whose error bound can stay under
    /// <paramref name="tol"/>·(‖A‖·|δs| + ‖B‖·dcMax).</summary>
    public Bla4 WithRadius(double tol, double dcMax)
    {
        double r = double.MaxValue;
        if (K2 != 0)
        {
            double p = tol * A.NormBound - K1 * dcMax, q = dcMax * (tol * BNorm - K0 * dcMax);
            r = Math.Max(p, 0) / K2 + Math.Sqrt(Math.Max(q, 0) / K2);
        }
        return this with { R = Math.Min(Max, r) };
    }
}

/// <summary>The hierarchical table of <see cref="Bla4"/> (BlaTable's layout). An entry is 240 bytes, so the
/// table starts at the skips of two steps (a one-step entry is never applied), and at longer ones for a very
/// long reference: at most <see cref="MaxEntries"/> in all.</summary>
public sealed class Bla4Table
{
    public const int MaxEntries = 1 << 18;

    public readonly int RefLen, MinLevel, Levels;
    private readonly double _tol, _dcMax;
    private readonly int[] _start, _len;   // by level − MinLevel
    public readonly Bla4[] Data;

    public Bla4Table(Func<int, Bla4> level0, int refLen, double tol, double dcMax, CancellationToken ct = default, int maxEntries = MaxEntries)
    {
        RefLen = refLen; _tol = tol; _dcMax = dcMax;
        int maxLevel = 0;
        while ((2L << maxLevel) <= refLen) maxLevel++;
        int min = 1;
        while (min < maxLevel && ((long)refLen >> min) * 2 > maxEntries) min++;
        MinLevel = min;
        Levels = Math.Max(0, maxLevel - min + 1);
        _start = new int[Levels]; _len = new int[Levels];
        int total = 0;
        for (int k = 0; k < Levels; k++) { _start[k] = total; _len[k] = refLen >> (k + min); total += _len[k]; }
        Data = new Bla4[total];
        if (Levels == 0) return;

        var po = new ParallelOptions { CancellationToken = ct };
        void For(int n, Action<int> body)
        {
            if (n < 256) { for (int i = 0; i < n; i++) body(i); return; }
            Parallel.For(0, (n + 255) / 256, po, b => { for (int i = b * 256, e = Math.Min(n, i + 256); i < e; i++) body(i); });
        }
        For(_len[0], i =>
        {
            // The shortest kept skip, merged from its single steps as a tree, like the levels above.
            var t = new Bla4[1 << min];
            for (int j = 0; j < t.Length; j++) t[j] = level0((i << min) + j);
            for (int w = t.Length; w > 1; w >>= 1)
                for (int j = 0; j < w / 2; j++) t[j] = Bla4.Merge(t[2 * j], t[2 * j + 1], dcMax);
            Data[i] = t[0].WithRadius(tol, dcMax);
        });
        for (int k = 1; k < Levels; k++)
        {
            int prev = _start[k - 1], cur = _start[k];
            For(_len[k], i => Data[cur + i] = Bla4.Merge(Data[prev + 2 * i], Data[prev + 2 * i + 1], dcMax).WithRadius(tol, dcMax));
        }
    }

    /// <summary>Take the longest skip from reference index <paramref name="n"/> that ends by
    /// <paramref name="end"/>. δ and ε are in units of 2^<paramref name="exp"/> (so the values may be far
    /// below double's range). The index into <see cref="Data"/> with δ replaced, or −1.</summary>
    public int TryApply(int n, int end, ref double dzr, ref double dzi, ref double dwr, ref double dwi, double er, double ei, double dcMax, int exp)
    {
        int top = n == 0 ? MinLevel + Levels - 1 : Math.Min(MinLevel + Levels - 1, System.Numerics.BitOperations.TrailingZeroCount(n));
        if (top < MinLevel) return -1;
        // |δs| from above by twice its largest part, and |δs′| from below by its largest: no squares to underflow.
        double d = 2 * Math.Max(Math.Max(Math.Abs(dzr), Math.Abs(dzi)), Math.Max(Math.Abs(dwr), Math.Abs(dwi)));
        double real = exp == 0 ? d : Math.ScaleB(d, exp);
        for (int k = top; k >= MinLevel; k--)
        {
            int l = 1 << k, idx = n >> k, j = k - MinLevel;
            if (idx >= _len[j] || n + l > end) continue;
            ref readonly var e = ref Data[_start[j] + idx];
            if (!(real < e.R)) continue;
            double a = e.A.Zz.M11 * dzr + e.A.Zz.M12 * dzi + (e.A.Zw.M11 * dwr + e.A.Zw.M12 * dwi) + (e.Bz.M11 * er + e.Bz.M12 * ei);
            double b = e.A.Zz.M21 * dzr + e.A.Zz.M22 * dzi + (e.A.Zw.M21 * dwr + e.A.Zw.M22 * dwi) + (e.Bz.M21 * er + e.Bz.M22 * ei);
            double c = e.A.Wz.M11 * dzr + e.A.Wz.M12 * dzi + (e.A.Ww.M11 * dwr + e.A.Ww.M12 * dwi) + (e.Bw.M11 * er + e.Bw.M12 * ei);
            double g = e.A.Wz.M21 * dzr + e.A.Wz.M22 * dzi + (e.A.Ww.M21 * dwr + e.A.Ww.M22 * dwi) + (e.Bw.M21 * er + e.Bw.M22 * ei);
            double lost = d * (e.K2 * real) + dcMax * (e.K1 * real + e.K0 * _dcMax);
            double got = Math.Max(Math.Max(Math.Abs(a), Math.Abs(b)), Math.Max(Math.Abs(c), Math.Abs(g)));
            if (!(lost <= _tol * got)) continue;   // also a NaN from an overflowed bound
            dzr = a; dzi = b; dwr = c; dwi = g;
            return _start[j] + idx;
        }
        return -1;
    }
}
