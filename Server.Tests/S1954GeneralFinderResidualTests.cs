// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1954 — GeneralFinder (double) accepted non-roots near Misiurewicz points: ‖∂z_p/∂c‖ ~ λ^p is huge
// there, so a Newton step J⁻¹·G is tiny even when G is O(1). A converged root is now accepted only
// when its residual is at double's noise level and that noise is small against the orbit; otherwise
// the search reports PastDouble and the Control Center hands the view to DeepGeneralFinder.
// The oracle here is outside the finder: G = z_{k+p} − z_k iterated in BigFloat (600 bits) at the
// double point the finder returned. A true root, rounded to double, leaves |G| at most about
// ‖J‖·(a few ulps of c); a spurious one leaves |G| of order 1 or larger.

using System;
using FracturingFog;
using FracturingFog.Abstractions.Explore;
using FracturingFog.FFMath;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1954GeneralFinderResidualTests(ITestOutputHelper output)
{
    private const double Eps = 2.220446049250313e-16;

    // The Burning Ship's Misiurewicz point M(3, 1) from #1916 (multiplier about 1.5).
    private static readonly V2 ShipM31 = new(0.3014809547257814, 0.4519892606922896);

    private static IDeepOrbitMap Map(string fam) => fam switch
    {
        "ship" => new BurningShipMap(),
        "tri" => new TricornMap(),
        "cube" => new MultibrotMap(3),
        _ => new MultibrotMap(2),
    };

    // |G| at c in BigFloat, and ‖∂G/∂c‖ from this test's own double orbit (only scales the bound).
    private static (double TrueG, double J) Oracle(IDeepOrbitMap dm, V2 c, int k, int p)
    {
        const int P = 600;
        var map = (IOrbitMap)dm;
        map.Start(c, out var z0, out var j);
        BigFloat cr = BigFloat.FromDouble(c.X, P), ci = BigFloat.FromDouble(c.Y, P);
        BigFloat zr = BigFloat.FromDouble(z0.X, P), zi = BigFloat.FromDouble(z0.Y, P), kr = zr, ki = zi;
        var z = z0; M2 jk = j;
        for (int i = 1; i <= k + p; i++)
        {
            dm.StepBig(ref zr, ref zi, cr, ci, P);
            map.Step(z, c, out var nz, out var a, out var b);
            j = a * j + b; z = nz;
            if (i == k) { kr = zr; ki = zi; jk = j; }
            if (zr.Exponent > 4000 || zi.Exponent > 4000) return (double.PositiveInfinity, double.NaN);
        }
        double dr = BigFloat.Sub(zr, kr, P).ToDouble(), di = BigFloat.Sub(zi, ki, P).ToDouble();
        var jg = j - jk;
        return (Math.Sqrt(dr * dr + di * di), Math.Sqrt(jg.A * jg.A + jg.B * jg.B + jg.C * jg.C + jg.D * jg.D));
    }

    private static bool IsRoot(double trueG, double j, V2 c)
        => trueG <= 1e-2 && trueG <= 1e3 * Eps * j * Math.Max(1, c.Length);

    [Fact]
    public void The_Spurious_Nucleus_From_1916_Is_Not_Accepted()
    {
        // The point the double finder returned for the ship at 1e-5 (period 79). Precondition: it is not
        // a root, z_79 is far from 0 when iterated in BigFloat.
        var dm = Map("ship");
        var spurious = new V2(0.30148095472497394, 0.4519892606924245);
        var (g, j) = Oracle(dm, spurious, 0, 79);
        output.WriteLine($"|z_79| = {g:G3}, ||J|| = {j:G3}, double noise there = {Eps * j * Math.Max(1, spurious.Length):G3}");
        Assert.True(g > 1, "precondition: the old point is not a root");
        // Newton from that very point: before #1954 it converged at once (step ≈ |G|/‖J‖ ≈ 4e-15).
        Assert.Null(GeneralFinder.FindNucleus((IOrbitMap)dm, spurious, 79, 1e-5));
    }

    [Theory]
    [InlineData(1e-3)]
    [InlineData(1e-5)]
    [InlineData(1e-7)]
    public void By_The_Ship_Misiurewicz_Point_It_Reports_Past_Double(double reach)
    {
        // These views returned spurious nuclei of period 72, 79 and 81 (|z_p| 0.87, 33 and 7e66).
        var map = (IOrbitMap)Map("ship");
        var g = GeneralFinder.FindMinibrot(map, ShipM31, reach);
        output.WriteLine($"reach {reach:E0}: {g.Status} p {g.Period}, {g.Attempts} periods tried");
        Assert.False(g.Found);
        Assert.Equal(GeneralStatus.PastDouble, g.Status);
        // The snap is unaffected: the Misiurewicz point itself is a well-conditioned root.
        var m = GeneralFinder.FindNearMisiurewicz(map, ShipM31, reach);
        Assert.True(m.Found);
        Assert.Equal((3, 1), (m.Preperiod, m.Period));
        var (mg, mj) = Oracle(Map("ship"), m.Point, m.Preperiod, m.Period);
        Assert.True(IsRoot(mg, mj, m.Point), $"M(3,1): |G| = {mg:G3}");
    }

    // Views near Misiurewicz points (dense minibrots of rising period, ‖J‖ up to 1e15) and by the
    // tips, down to the double finder's depth limit. Each must find a nucleus, and it must be a root.
    [Theory]
    [InlineData("mand", 0.0, 1.0, 1e-7)]
    [InlineData("mand", 0.0, 1.0, 1e-11)]
    [InlineData("mand", 0.0, 1.0, 1e-13)]
    [InlineData("mand", -0.10109636384562, 0.95628651080914, 1e-11)]
    [InlineData("mand", -0.10109636384562, 0.95628651080914, 1e-13)]
    [InlineData("ship", -1.99, 0.0, 1e-9)]
    [InlineData("ship", -1.99, 0.0, 1e-11)]
    [InlineData("ship", -1.99, 0.0, 1e-13)]
    [InlineData("tri", -1.99, 0.0, 1e-9)]
    [InlineData("tri", -1.99, 0.0, 1e-13)]
    [InlineData("cube", 0.34062501931660666, 1.2712298784187062, 1e-9)]    // M(2, 1) of z³ + c
    [InlineData("cube", 0.34062501931660666, 1.2712298784187062, 1e-13)]
    public void Found_Nuclei_Are_Roots(string fam, double x, double y, double reach)
    {
        var dm = Map(fam);
        var g = GeneralFinder.FindMinibrot((IOrbitMap)dm, new V2(x, y), reach);
        output.WriteLine($"{fam} ({x}, {y}) reach {reach:E0}: {g.Status} p {g.Period}");
        Assert.True(g.Found, "precondition: a nucleus within the reach (the residual test keeps true roots)");
        Assert.True((g.Point - new V2(x, y)).Length <= reach);
        var (tg, j) = Oracle(dm, g.Point, 0, g.Period);
        output.WriteLine($"   |G| in BigFloat {tg:G3}, ||J|| {j:G3}, double noise {Eps * j * Math.Max(1, g.Point.Length):G3}");
        Assert.True(IsRoot(tg, j, g.Point), $"p {g.Period}: |z_p| = {tg:G3} in BigFloat, not a root");
    }

    [Fact]
    public void The_Thresholds_Sit_Between_The_Measured_Populations()
    {
        // From the 4-family sweep (689 BigFloat-checked roots, 7 spurious): roots had |G|/noise ≤ 0.87 and
        // noise ≤ 0.046; spurious ones had |G|/noise ≥ 19, or noise ≥ 0.76.
        Assert.InRange(GeneralFinder.ResidualSlack, 0.87 * 2, 19 / 2.0);
        Assert.InRange(GeneralFinder.NoiseLimit, 0.046 * 2, 0.76 / 2);
    }
}
