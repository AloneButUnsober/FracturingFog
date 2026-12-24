// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1936 — the critical fixed point z* (Magnet's z = 1) as a second rebase target of PerturbationEngine:
//   • R2Plan finds it (built-in and typed Magnet) and finds none where there is none;
//   • on S1911's deep views no pixel glitches and one reference is enough (they needed up to 8 references,
//     709 glitched and 588 direct BigFloat pixels). Counts and stops are S1911's own checks;
//   • what a pixel hands over there is right beyond its count: z at the stop, and |z − 1| at the stop and one
//     step before it (the smooth convergence count reads both), against direct BigFloat iteration;
//   • an in-set pixel stops once it has settled: the steps a frame runs do not grow with the cap.
// Mutants (by hand), all caught: the test |z − 1| ≤ |δ| removed, the glitch rule removed, and the pixel's c
// off by 1e-9 on the constant orbit.

using System;
using System.Linq;
using System.Threading;
using FracturingFog;
using FracturingFog.Abstractions.Explore;
using FracturingFog.FFMath;
using FracturingFog.Models;
using FracturingFog.Perturbation;
using Xunit;
using static FracturingFog.Server.Tests.S1909ConjR2Tests;

namespace FracturingFog.Server.Tests;

public sealed class S1936MagnetFixedPointTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("((z^2 + c - 1)/(2*z + c - 2))^2", true)]
    [InlineData("((z^3 + 3*(c-1)*z + (c-1)*(c-2))/(3*z^2 + 3*(c-2)*z + c^2 - 3*c + 3))^2", true)]
    [InlineData("(z^2 + c)/(z + 2)", false)]              // 1 is not fixed
    [InlineData("(z + c - 1)/c + (z - 1)*0.5", false)]   // 1 is fixed for every c, but not critical
    [InlineData("(z^2 + 1)/2 + c", false)]
    public void A_Typed_Formulas_Critical_Fixed_Point_Is_Found(string formula, bool has)
    {
        var plan = AstPlan.TryCreateAny(CalcGenLowering.ParseAndLower(formula), 100.0, out string? why);
        Assert.True(plan is R2Plan or AstPlan, why);
        Assert.Equal(has ? (1.0, 0.0) : null, (plan as IRealPerturbationPlan)?.CriticalFixedPoint);
    }

    [Fact]
    public void The_Built_In_Plans_Report_It_Only_For_Magnet()
    {
        Assert.Equal((1.0, 0.0), R2Plan.Magnet1().CriticalFixedPoint);
        Assert.Equal((1.0, 0.0), R2Plan.Magnet2().CriticalFixedPoint);
        Assert.Null(R2Plan.TearDrop().CriticalFixedPoint);
        Assert.Null(R2Plan.Tricorn().CriticalFixedPoint);
        Assert.Null(R2Plan.Nova(3, 1.0, (1, 0)).CriticalFixedPoint);   // f(1) = 1 + c
    }

    private static (R2Plan Plan, Step F, ExactCentre At, double Scale) View(bool two, int zl)
    {
        double scale = 3.5 / W / Math.Pow(10, zl);
        var at = two ? Misiurewicz(S1911RationalTests.Magnet2, -0.19515756577670856, -0.5295859425867369, zl, 2, 2)
                     : Misiurewicz(S1911RationalTests.Magnet1, -0.095089, -1.496534, zl, 3, 1);
        return (two ? R2Plan.Magnet2() : R2Plan.Magnet1(), two ? S1911RationalTests.Magnet2 : S1911RationalTests.Magnet1, Off(at, scale, zl), scale);
    }

    [Theory]
    [InlineData(false, 11, 1e-4)]
    [InlineData(false, 40, 1e-4)]
    [InlineData(false, 40, 0.0)]
    [InlineData(true, 11, 1e-4)]
    [InlineData(true, 40, 1e-4)]
    [InlineData(true, 100, 0.0)]
    public void Deep_Magnet_Needs_One_Reference_And_Hands_Over_Exact_Values(bool two, int zl, double eps)
    {
        var (plan, f, at, scale) = View(two, zl);
        const int maxIter = 2000;
        foreach (bool bla in new[] { false, true })
        {
            var it = new int[W * H]; var kind = new int[W * H];
            var z = new (double Re, double Im)[W * H]; var prev = new double[W * H];
            var conv = eps > 0 ? new PerturbationEngine.Convergence(1, 0, eps, (i, n, zr, zi, dp) => { it[i] = n; kind[i] = 2; z[i] = (zr, zi); prev[i] = dp; }) : null;
            var st = PerturbationEngine.Render(plan, at, scale, W, H, maxIter,
                useBla: bla, sink: (i, n, zr, zi, _, _) => { it[i] = n; kind[i] = n >= maxIter ? 0 : 1; z[i] = (zr, zi); }, ct: CancellationToken.None, converge: conv);

            // The same orbits in BigFloat, 96 bits past the view's.
            int p = at.Precision + 96, checkedZ = 0, checkedPrev = 0, same = 0, total = 0;
            double worstEsc = 0, worstW = 0, worstPrev = 0;
            for (int y = 2; y < H; y += 5)
                for (int x = 2; x < W; x += 5)
                {
                    int i = y * W + x; total++;
                    BigFloat cr = BigFloat.Add(at.Re.WithPrecision(p), BigFloat.FromDouble((x - W * 0.5) * scale, p), p);
                    BigFloat ci = BigFloat.Add(at.Im.WithPrecision(p), BigFloat.FromDouble((y - H * 0.5) * scale, p), p);
                    BigFloat zr = BigFloat.Zero(p), zi = BigFloat.Zero(p);
                    double W1() { double a = BigFloat.Sub(zr, BigFloat.FromDouble(1, p), p).ToDouble(), b = zi.ToDouble(); return Math.Sqrt(a * a + b * b); }
                    int n = 0, k = 0; double wPrev = double.NaN, w = double.NaN;
                    for (; n < maxIter; n++)
                    {
                        double a = zr.ToDouble(), b = zi.ToDouble();
                        if (a * a + b * b >= 100.0) { k = 1; break; }
                        wPrev = w; w = W1();
                        if (eps > 0 && w <= eps) { k = 2; break; }
                        (zr, zi) = f(zr, zi, cr, ci, p);
                    }
                    if (it[i] != n || kind[i] != k) continue;
                    same++;
                    double er = z[i].Re - zr.ToDouble(), ei = z[i].Im - zi.ToDouble();
                    if (k == 1)
                    {
                        worstEsc = Math.Max(worstEsc, Math.Sqrt(er * er + ei * ei) / Math.Sqrt(zr.ToDouble() * zr.ToDouble() + zi.ToDouble() * zi.ToDouble()));
                        checkedZ++;
                    }
                    else if (k == 2)
                    {
                        double got = Math.Sqrt((z[i].Re - 1) * (z[i].Re - 1) + z[i].Im * z[i].Im);
                        worstW = Math.Max(worstW, Math.Abs(got - w) / eps);
                        if (!double.IsNaN(prev[i])) { worstPrev = Math.Max(worstPrev, Math.Abs(prev[i] / wPrev - 1)); checkedPrev++; }
                    }
                }
            output.WriteLine($"Magnet {(two ? 2 : 1)} 1e{zl} eps {eps}, BLA {bla}: {same}/{total} counts and stops, escape z worst {worstEsc:E1} over {checkedZ}, |z-1| at the stop off by {worstW:E1} eps, the one before {worstPrev:E1} over {checkedPrev}; {st}");
            Assert.Equal((1, 0, 0), (st.References, st.GlitchedPixels, st.DirectPixels));
            Assert.True(st.FixedPointPixels > W * H / 2, $"precondition: pixels finished on the constant orbit ({st.FixedPointPixels})");
            Assert.True(same >= total * 0.98, $"{same}/{total}");
            if (eps > 0) Assert.True(checkedPrev > total / 4, $"precondition: converged pixels ({checkedPrev})");
            // The orbit is chaotic before it settles, which amplifies the BLA's own tolerance (1e-10 a skip) to
            // 6e-5 at worst here, with this rebase target or without it.
            double tol = bla ? 1e-3 : 1e-7;
            Assert.True(worstEsc < tol && worstW < tol && worstPrev < tol, $"escape z {worstEsc}, |z-1| {worstW}, before {worstPrev}");
        }
    }

    // Counts the δ steps the engine takes.
    private sealed class Counting(IRealPerturbationPlan p) : IRealPerturbationPlan
    {
        public long Steps;
        public bool ParameterPlane => p.ParameterPlane;
        public bool CanRebase => p.CanRebase;
        public double Bailout2 => p.Bailout2;
        public (double Re, double Im) InitialDerivative => p.InitialDerivative;
        public (double Re, double Im) InitialZ => p.InitialZ;
        public (double Re, double Im)? CriticalFixedPoint => p.CriticalFixedPoint;
        public bool HasPoles => p.HasPoles;
        public void RefStep(ref BigFloat zr, ref BigFloat zi, BigFloat cr, BigFloat ci, int prec) => p.RefStep(ref zr, ref zi, cr, ci, prec);
        public void DeltaStep(double zr, double zi, double cr, double ci, ref double dr, ref double di, double er, double ei)
        { Interlocked.Increment(ref Steps); p.DeltaStep(zr, zi, cr, ci, ref dr, ref di, er, ei); }
        public bool IsGlitch(double zr, double zi, double Zr, double Zi, double cr, double ci, double tau2) => p.IsGlitch(zr, zi, Zr, Zi, cr, ci, tau2);
        public Bla Level0(double zr, double zi, double cr, double ci, double e) => p.Level0(zr, zi, cr, ci, e);
        public void DerivStep(double zr, double zi, double cr, double ci, ref double a, ref double b) => p.DerivStep(zr, zi, cr, ci, ref a, ref b);
        public Bla2 Level0R2(double zr, double zi, double cr, double ci, double e, double dc) => p.Level0R2(zr, zi, cr, ci, e, dc);
        public void JacobianStep(double zr, double zi, double cr, double ci, ref RealMat2 j) => p.JacobianStep(zr, zi, cr, ci, ref j);
        public void JacobianStepScaled(double zr, double zi, double cr, double ci, ref RealMat2 j, double w) => p.JacobianStepScaled(zr, zi, cr, ci, ref j, w);
        public double PoleRatio2(double zr, double zi, double cr, double ci, double dr, double di, double er, double ei) => p.PoleRatio2(zr, zi, cr, ci, dr, di, er, ei);
    }

    [Fact]
    public void An_In_Set_Pixel_Stops_When_It_Has_Settled()
    {
        var (plan, _, at, scale) = View(false, 40);
        long Steps(int cap, out int inSet)
        {
            var c = new Counting(plan);
            int n0 = 0;
            PerturbationEngine.Render(c, at, scale, W, H, cap, (_, n, _, _, _, _) => { if (n >= cap) Interlocked.Increment(ref n0); }, CancellationToken.None);
            inSet = n0;
            return c.Steps;
        }
        long low = Steps(500, out int a), high = Steps(50_000, out int b);
        output.WriteLine($"cap 500: {low} steps, {a} in set; cap 50000: {high} steps, {b} in set");
        Assert.True(a > W * H / 4 && a == b, $"precondition: in-set pixels, the same at both caps ({a}, {b})");
        // Nothing here needs the long cap; run to it, the in-set pixels alone would take a x 49,500 more steps.
        Assert.InRange(high, low, low + low / 10);
    }
}
