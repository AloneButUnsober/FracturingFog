// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1938 (epic #1253) — the 4×4 BLA of the two-state plans (Bla4, TwoStatePlan.Level0). The frames against
// direct BigFloat iteration are S1912TwoStateTests and S1957DeepFxRestTests, which now run with it. Here:
//   • the norm bound against sampled gains |A·u| of random matrices;
//   • one step: what the linear map drops against the entry's error bound, for the plan's own exact δ step,
//     on Phoenix, Spider and prev formulas with products, a quotient, an abs fold and a non-linear c;
//   • merged entries of up to 64 steps against their bound: δ alone, ε alone and both;
//   • every skip a table accepts against the steps it replaces: off by at most the tolerance times the δ it
//     arrives at, from any direction of δ and from the one the skip nearly loses, also at 1e-200 (δ² underflows) and in scaled units;
//   • frames at 1e30 with and without the BLA: the same counts, and skips taken. The references cover both
//     traps of the skip test: Spider's stays at its fixed point (0, 0), where the step loses a direction, and
//     Phoenix's spreads by 1e30 before it falls onto an attracting cycle, so a skip over both looks harmless
//     at its end.
// Mutants (by hand):
//   • caught: the limit on |δs| inside a skip removed, the check of the arriving δs removed, K₂ or K₀ not
//     merged, w's part of B not merged, δ's scale ignored, the fold limit removed, the mixed second
//     derivative dropped, the tangent without B;
//   • survives: K₁ without its 2·K₂·a·b. The bound counts the second-order terms twice, and
//     (a·|δ|)² + (b·|ε|)² ≥ ½·(a·|δ| + b·|ε|)².

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using FracturingFog;
using FracturingFog.FFMath;
using FracturingFog.Models;
using FracturingFog.Perturbation;
using Xunit;
using static FracturingFog.Server.Tests.S1909ConjR2Tests;

namespace FracturingFog.Server.Tests;

public sealed class S1938TwoStateBlaTests(ITestOutputHelper output)
{
    private static TwoStatePlan Plan(string f) => f switch
    {
        "phoenix" => TwoStatePlan.Phoenix(0.56667, 0),
        "phoenix-complex" => TwoStatePlan.Phoenix(0.4, -0.3),
        "spider" => TwoStatePlan.Spider(0.5),
        "spider-0" => TwoStatePlan.Spider(0),
        _ => TwoStatePlan.TryCreatePrev(CalcGenLowering.ParseAndLower(f), 512.0 * 512.0, out string? why) ?? throw new InvalidOperationException(why),
    };

    private static double Len(double a, double b, double c, double d) => Math.Sqrt(a * a + b * b + c * c + d * d);

    private static (double, double, double, double) Apply(in Bla4 e, double a, double b, double c, double d, double er, double ei)
    {
        static (double, double) V(in RealMat2 m, double x, double y) => (m.M11 * x + m.M12 * y, m.M21 * x + m.M22 * y);
        var (p1, p2) = V(e.A.Zz, a, b); var (q1, q2) = V(e.A.Zw, c, d); var (r1, r2) = V(e.Bz, er, ei);
        var (s1, s2) = V(e.A.Wz, a, b); var (t1, t2) = V(e.A.Ww, c, d); var (u1, u2) = V(e.Bw, er, ei);
        return (p1 + q1 + r1, p2 + q2 + r2, s1 + t1 + u1, s2 + t2 + u2);
    }

    [Fact]
    public void Norm_Bound_Holds()
    {
        var rng = new Random(1938);
        double Next() => (rng.NextDouble() * 2 - 1) * Math.Pow(10, rng.NextDouble() * 4 - 2);
        double loosest = 1;
        for (int k = 0; k < 300; k++)
        {
            var m = new StateMat(new(Next(), Next(), Next(), Next()), new(Next(), Next(), Next(), Next()),
                                 new(Next(), Next(), Next(), Next()), new(Next(), Next(), Next(), Next()));
            var e = new Bla4(m, default, default, 0, 0, 0, 0, 0, 1);
            double max = 0;
            for (int s = 0; s < 3000; s++)
            {
                double a = rng.NextDouble() - 0.5, b = rng.NextDouble() - 0.5, c = rng.NextDouble() - 0.5, d = rng.NextDouble() - 0.5;
                double n = Len(a, b, c, d);
                var (x, y, z, w) = Apply(e, a / n, b / n, c / n, d / n, 0, 0);
                max = Math.Max(max, Len(x, y, z, w));
            }
            Assert.True(m.NormBound >= max * (1 - 1e-12), $"norm bound {m.NormBound} < gain {max}");
            loosest = Math.Max(loosest, m.NormBound / max);
        }
        output.WriteLine($"norm bound at most {loosest:F2} times the largest sampled gain");
        Assert.True(loosest < 2.0, $"the bound is {loosest} times too large");
        Assert.Equal(5e200, new RealMat2(3e200, 0, 4e200, 0).Norm, 5e186);   // overflowed when squared twice
    }

    [Theory]
    [InlineData("phoenix")]
    [InlineData("phoenix-complex")]
    [InlineData("spider")]
    [InlineData("spider-0")]
    [InlineData("z^2 + c + 0.5*prev*z")]
    [InlineData("z^2 + c + 0.3*prev^2")]
    [InlineData("z^2 + c^2 + 0.3*c*prev + 0.2*c*z")]
    [InlineData("z^2 + c + 0.2*prev/(z + 2)")]
    [InlineData("(abs(re(z)) + i*abs(im(z)))^2 + c + 0.3*prev")]
    [InlineData("z^2 + c + 0.3*abs(re(prev))")]
    public void One_Step_Drops_No_More_Than_Its_Bound(string f)
    {
        var plan = Plan(f);
        var rng = new Random(38);
        double worst = 0;
        for (int k = 0; k < 3000; k++)
        {
            double Zr = rng.NextDouble() * 3 - 1.5, Zi = rng.NextDouble() * 3 - 1.5, Wr = rng.NextDouble() * 3 - 1.5, Wi = rng.NextDouble() * 3 - 1.5;
            const double Cr = -0.7, Ci = 0.3;
            if (k % 4 == 0) { Zr *= 1e-5; Wr *= 1e-5; }   // on a fold, where there is one
            double mag = Math.Pow(10, -3 - 2 * rng.NextDouble()), dc = Math.Pow(10, -3 - 2 * rng.NextDouble());
            // Tolerance 1: a step's limit is then no tighter than its second-order terms being as large as the step.
            var e = plan.Level0(Zr, Zi, Wr, Wi, Cr, Ci, 1, dc);
            double a = rng.NextDouble() - 0.5, b = rng.NextDouble() - 0.5, c = rng.NextDouble() - 0.5, d = rng.NextDouble() - 0.5, t = rng.NextDouble() * 6.3;
            mag = Math.Min(mag, 0.99 * e.Max);
            double s = mag / Len(a, b, c, d), er = dc * Math.Cos(t), ei = dc * Math.Sin(t);
            a *= s; b *= s; c *= s; d *= s;
            var (x, y, z, w) = Apply(e, a, b, c, d, er, ei);
            plan.DeltaStep(Zr, Zi, Wr, Wi, Cr, Ci, ref a, ref b, ref c, ref d, er, ei);
            double bound = e.K2 * mag * mag + e.K1 * mag * dc + e.K0 * dc * dc;
            // The floor: δ's own rounding.
            worst = Math.Max(worst, Len(x - a, y - b, z - c, w - d) / (bound + 1e-15 * (mag + dc)));
        }
        output.WriteLine($"{f}: at most {worst:F3} of the bound");
        // Half of it for a quadratic step.
        Assert.True(worst <= 0.55, $"{f}: {worst}");
        Assert.True(worst > 0.1, $"{f}: precondition, the bound is not vacuous ({worst})");
    }

    // The reference of a frame in double; the skips are compared at this orbit, so it need not be exact.
    private static (double[] Zr, double[] Zi, double[] Wr, double[] Wi, int Len) Orbit2(string f, double cr, double ci, int n)
    {
        double[] zr = new double[n + 1], zi = new double[n + 1], wr = new double[n + 1], wi = new double[n + 1];
        if (f.StartsWith("spider", StringComparison.Ordinal)) { wr[0] = cr; wi[0] = ci; }
        for (int k = 0; k < n; k++)
        {
            double a = zr[k], b = zi[k], u = wr[k], v = wi[k];
            double sr = a * a - b * b, si = 2 * a * b;
            if (f == "phoenix") (zr[k + 1], zi[k + 1], wr[k + 1], wi[k + 1]) = (sr + cr + 0.56667 * u, si + ci + 0.56667 * v, a, b);
            else if (f == "spider") (zr[k + 1], zi[k + 1], wr[k + 1], wi[k + 1]) = (sr + u, si + v, 0.5 * u + sr + u, 0.5 * v + si + v);
            else (zr[k + 1], zi[k + 1], wr[k + 1], wi[k + 1]) = (sr + cr + 0.3 * u, 2 * Math.Abs(a) * Math.Abs(b) + ci + 0.3 * v, a, b);
            if (zr[k + 1] * zr[k + 1] + zi[k + 1] * zi[k + 1] > 1e4) return (zr, zi, wr, wi, k + 1);
        }
        return (zr, zi, wr, wi, n);
    }

    [Theory]
    [InlineData("phoenix", -0.05, 0.03)]
    [InlineData("spider", -0.4, 0.2)]
    [InlineData("(abs(re(z)) + i*abs(im(z)))^2 + c + 0.3*prev", -0.6, -0.2)]
    public void A_Merged_Skip_Drops_No_More_Than_Its_Bound(string f, double cr, double ci)
    {
        const double tol = 1e-2;   // δs large enough for their squares to show
        var plan = Plan(f);
        var (zr, zi, wr, wi, len) = Orbit2(f, cr, ci, 256);
        var rng = new Random(40);
        var worst = new double[3];
        for (int m = 0; m < len; m++)
            for (int l = 2; l <= 64 && m % l == 0 && m + l <= len; l *= 2)
                for (int mode = 0; mode < 3; mode++)
                {
                    // The largest ε that leaves room for δ, halved until it does.
                    Bla4 e; double dc = 1e-3;
                    do
                    {
                        dc *= 0.5;
                        var t = Enumerable.Range(m, l).Select(k => plan.Level0(zr[k], zi[k], wr[k], wi[k], cr, ci, tol, dc)).ToArray();
                        for (int w = l; w > 1; w /= 2)
                            for (int j = 0; j < w / 2; j++) t[j] = Bla4.Merge(t[2 * j], t[2 * j + 1], dc);
                        e = t[0];
                    } while (e.Max < dc * 0.1 && dc > 1e-9);
                    if (!(e.Max > 0)) continue;
                    for (int s = 0; s < 20; s++)
                    {
                        double a = rng.NextDouble() - 0.5, b = rng.NextDouble() - 0.5, c = rng.NextDouble() - 0.5, d = rng.NextDouble() - 0.5, th = rng.NextDouble() * 6.3;
                        double mag = mode == 1 ? 0 : 0.99 * e.Max, g = mag / Len(a, b, c, d), ee = mode == 0 ? 0 : dc;
                        a *= g; b *= g; c *= g; d *= g;
                        double er = ee * Math.Cos(th), ei = ee * Math.Sin(th);
                        var (x, y, z, w) = Apply(e, a, b, c, d, er, ei);
                        for (int k = 0; k < l; k++) plan.DeltaStep(zr[m + k], zi[m + k], wr[m + k], wi[m + k], cr, ci, ref a, ref b, ref c, ref d, er, ei);
                        double bound = e.K2 * mag * mag + e.K1 * mag * ee + e.K0 * ee * ee;
                        worst[mode] = Math.Max(worst[mode], Len(x - a, y - b, z - c, w - d) / (bound + 1e-15 * (mag + ee) * (1 + e.A.NormBound)));
                    }
                }
        output.WriteLine($"{f}: at most {worst[0]:F3} of the bound for δ alone, {worst[1]:F3} for ε alone, {worst[2]:F3} for both");
        for (int k = 0; k < 3; k++)
        {
            Assert.True(worst[k] <= 0.55, $"{f}: {worst[k]}");
            // Spider's steps do not read ε: it enters as δw₀ only.
            if (k != 1 || f != "spider") Assert.True(worst[k] > 0.05, $"{f}: precondition ({worst[k]})");
        }
    }

    // The direction a skip shrinks the most: A⁻¹ of a random vector, twice over (δ → A⁻¹δ favours it).
    private static double[] WeakDirection(in StateMat m, Random rng)
    {
        double[] rows =
        [
            m.Zz.M11, m.Zz.M12, m.Zw.M11, m.Zw.M12, m.Zz.M21, m.Zz.M22, m.Zw.M21, m.Zw.M22,
            m.Wz.M11, m.Wz.M12, m.Ww.M11, m.Ww.M12, m.Wz.M21, m.Wz.M22, m.Ww.M21, m.Ww.M22,
        ];
        double[] v = [rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5];
        for (int pass = 0; pass < 2; pass++)
        {
            var a = (double[])rows.Clone();
            for (int c = 0; c < 4; c++)
            {
                int p = Enumerable.Range(c, 4 - c).MaxBy(r => Math.Abs(a[r * 4 + c]));
                if (p != c) { for (int k = 0; k < 4; k++) (a[p * 4 + k], a[c * 4 + k]) = (a[c * 4 + k], a[p * 4 + k]); (v[p], v[c]) = (v[c], v[p]); }
                double d = a[c * 4 + c]; if (Math.Abs(d) < 1e-300) d = 1e-300;
                for (int r = c + 1; r < 4; r++)
                {
                    double q = a[r * 4 + c] / d;
                    for (int k = c; k < 4; k++) a[r * 4 + k] -= q * a[c * 4 + k];
                    v[r] -= q * v[c];
                }
            }
            for (int c = 3; c >= 0; c--)
            {
                for (int k = c + 1; k < 4; k++) v[c] -= a[c * 4 + k] * v[k];
                double d = a[c * 4 + c]; v[c] /= Math.Abs(d) < 1e-300 ? 1e-300 : d;
            }
            double n = v.Max(Math.Abs);
            for (int k = 0; k < 4; k++) v[k] /= n;
        }
        return v;
    }

    [Theory]
    [InlineData("phoenix", -0.05, 0.03, 1e-30, 0)]
    [InlineData("phoenix", -0.05, 0.03, 1e-230, 0)]
    [InlineData("phoenix", -0.05, 0.03, 1e-30, -1500)]
    [InlineData("spider", -0.4, 0.2, 1e-30, 0)]
    [InlineData("(abs(re(z)) + i*abs(im(z)))^2 + c + 0.3*prev", -0.6, -0.2, 1e-30, 0)]
    public void Every_Skip_Matches_Its_Steps(string f, double cr, double ci, double e0, int exp)
    {
        const double tol = 1e-6;
        var plan = Plan(f);
        var (zr, zi, wr, wi, len) = Orbit2(f, cr, ci, 600);
        Assert.True(len == 600, $"precondition: a bounded reference ({len})");
        double dc = Math.ScaleB(e0, exp);   // the real |ε|max; 0 at exp = −1500, where δ is scaled
        var t = new Bla4Table(k => plan.Level0(zr[k], zi[k], wr[k], wi[k], cr, ci, tol, dc), len, tol, dc);
        var rng = new Random(39);
        double worst = 0; int skips = 0, longest = 0, tried = 0, refused = 0;
        for (int m = 0; m < len; m += 2)
            for (double mag = exp == 0 ? 0.1 : 1; mag > e0 * 1e-3; mag *= 0.1)
            {
                double a = rng.NextDouble() - 0.5, b = rng.NextDouble() - 0.5, c = rng.NextDouble() - 0.5, d = rng.NextDouble() - 0.5;
                bool weak = exp == 0 && rng.Next(2) == 0;
                if (weak)
                {
                    // Of the longest entry this |δ| passes the limits of, from below it to its edge.
                    int at = -1;
                    for (int start = 0, li = 2; start < t.Data.Length; start += len / li, li *= 2)
                        if (m % li == 0 && m + li <= len && mag < t.Data[start + m / li].Max) at = start + m / li;
                    if (at >= 0) { var v = WeakDirection(t.Data[at].A, rng); (a, b, c, d) = (v[0], v[1], v[2], v[3]); }
                }
                tried++;
                double s = mag / Len(a, b, c, d);
                a *= s; b *= s; c *= s; d *= s;
                double x = a, y = b, z = c, w = d, er = e0 * 0.6, ei = -e0 * 0.7;
                int bi = t.TryApply(m, len, ref x, ref y, ref z, ref w, er, ei, e0, exp);
                if (bi < 0) { refused++; Assert.Equal((a, b, c, d), (x, y, z, w)); continue; }
                int l = t.Data[bi].L;
                Assert.Equal(0, m % l);
                skips++; longest = Math.Max(longest, l);
                // The steps, on δ scaled to where a double still holds it with its square (2^−400 below ε there).
                int q = exp == 0 ? 0 : -400;
                double g = Math.ScaleB(1, q);
                a *= g; b *= g; c *= g; d *= g;
                for (int k = 0; k < l; k++)
                    plan.DeltaStep(zr[m + k], zi[m + k], wr[m + k], wi[m + k], cr, ci, ref a, ref b, ref c, ref d, er * g, ei * g);
                a /= g; b /= g; c /= g; d /= g;
                double u = 1 / Math.Max(Math.Max(Math.Abs(a), Math.Abs(b)), Math.Max(Math.Abs(c), Math.Abs(d)));
                // Along the direction a skip loses, δ's own rounding outweighs what is left of it, with or
                // without the skip: not counted.
                double rounding = 4e-16 * l * t.Data[bi].A.NormBound * (mag * u) / tol;
                worst = Math.Max(worst, Len((x - a) * u, (y - b) * u, (z - c) * u, (w - d) * u) / (Len(a * u, b * u, c * u, d * u) + rounding));
            }
        output.WriteLine($"{f} at {e0:E0}·2^{exp}: {skips} skips of {tried}, longest {longest}, worst error {worst:E2} (tolerance {tol:E0})");
        if (exp != 0) Assert.Equal(0, refused);   // every δ is far below every limit: its scale is known
        Assert.True(skips > 300 && longest >= 32, $"precondition: long skips ({skips}, {longest})");
        Assert.True(worst <= tol, $"{f}: {worst}");
        if (e0 > 1e-100 && exp == 0) Assert.True(worst > tol * 1e-3, $"{f}: precondition, skips near the tolerance ({worst})");
    }

    // ── frames ──

    private static (int[] It, PerturbationStats St, double Ms) Frame(TwoStatePlan plan, ExactCentre c, double scale, int maxIter, bool bla)
    {
        var it = new int[W * H];
        var sw = Stopwatch.StartNew();
        var st = PerturbationEngine.RenderTwoState(plan, c, scale, W, H, maxIter, (i, n, _, _, _, _) => it[i] = n, CancellationToken.None, useBla: bla);
        return (it, st, sw.Elapsed.TotalMilliseconds);
    }

    [Theory]
    [InlineData("phoenix", 2000)]
    [InlineData("spider", 2000)]
    [InlineData("spider-0", 2000)]
    [InlineData("(abs(re(z)) + i*abs(im(z)))^2 + c + 0.3*prev", 2000)]
    public void Frames_Are_The_Same_With_And_Without(string f, int maxIter)
    {
        // A point between c that escape and c that don't: bisection on the count, on a line from inside.
        var plan = Plan(f);
        const int p = 220;
        BigFloat B(double v) => BigFloat.FromDouble(v, p);
        int Count(BigFloat t)
        {
            var it = new int[1];
            PerturbationEngine.RenderTwoState(plan, new ExactCentre(BigFloat.Mul(t, B(0.83), p), BigFloat.Mul(t, B(0.41), p)), 1e-45, 1, 1, maxIter,
                (i, n, _, _, _, _) => it[i] = n, CancellationToken.None, useBla: false);
            return it[0];
        }
        BigFloat lo = B(0), hi = B(3);
        for (int k = 0; k < 110; k++)
        {
            var mid = BigFloat.Mul(BigFloat.Add(lo, hi, p), B(0.5), p);
            if (Count(mid) >= 400) lo = mid; else hi = mid;
        }
        var centre = new ExactCentre(BigFloat.Mul(lo, B(0.83), p), BigFloat.Mul(lo, B(0.41), p));
        const double scale = 1e-31;
        var off = Frame(plan, centre, scale, maxIter, false);
        var on = Frame(plan, centre, scale, maxIter, true);
        int eq = Enumerable.Range(0, W * H).Count(i => off.It[i] == on.It[i]), distinct = off.It.Distinct().Count();
        output.WriteLine($"{f}: {eq}/{W * H} equal, {distinct} distinct, {off.Ms:F1} -> {on.Ms:F1} ms; {on.St}");
        Assert.True(distinct >= 2, $"precondition: structure ({distinct})");
        Assert.True(eq >= W * H * 0.99, $"{f}: {eq}");
        Assert.True(on.St.BlaSkips > W * H, $"skips taken ({on.St.BlaSkips})");
        Assert.Equal(0, off.St.BlaSkips);
    }
}
