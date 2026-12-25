// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1952 (epic #1253) — the finders that still stopped at zoom 1e13: User Equation (DeepEquationMap), base-d
// rays (DeepMultibrotRay) and the Julia morph of the general families (JuliaMorph.PlanDeep). Oracles outside
// the code under test:
//   • equations that are z² + c in other clothes: z² + c itself, c·z² + 1 (w = c·z gives w² + c: the same
//     nuclei and sizes) and 2·z² + c (w = 2z: nuclei and sizes halved), against the deep z² + c finder;
//   • conj(z)² + c and the folded square against the built-in Tricorn and Burning Ship maps;
//   • cos(z) + c and z³ + z² + c: a found point is a root of the orbit written out here, of minimal period,
//     and the User Equation calculator draws it in set at the framing zoom;
//   • rays of z³ + c: the closed-form nuclei and Misiurewicz points where MultibrotRay reaches them, the set's
//     symmetries (θ → 1 − θ conjugates, θ + 1/2 negates), and the periodic angles .0(1)'s neighbours, whose
//     nuclei close in on M(2, 1) by its multiplier per digit; z² + c against DeepExternalRay.

using System;
using System.Linq;
using System.Numerics;
using System.Threading;
using FracturingFog;
using FracturingFog.Abstractions.Explore;
using FracturingFog.Explore;
using FracturingFog.FFMath;
using FracturingFog.Models;
using Xunit;
using static FracturingFog.Server.Tests.S1916DeepGeneralFinderTests;

namespace FracturingFog.Server.Tests;

public sealed class S1952DeepFamilyFinderTests(ITestOutputHelper output)
{
    private const double L2_10 = 3.3219280948873622;

    private static DeepEquationMap Map(string eq)
        => DeepEquationMap.TryCreate(new FractalParameters { UserEquationSource = eq }, out string? why) ?? throw new InvalidOperationException(why);

    private static double Dist(ExactCentre a, ExactCentre b)
    {
        int p = Math.Max(a.Precision, b.Precision);
        return Log2Of(BigFloat.Sub(a.Re.WithPrecision(p), b.Re.WithPrecision(p), p), BigFloat.Sub(a.Im.WithPrecision(p), b.Im.WithPrecision(p), p), p);
    }

    private static BigFloat B(double v, int p) => BigFloat.FromDouble(v, p);

    // ── User Equation ──

    /// <summary>f(z, c) = s-scaled forms of z² + c: nuclei at c′/s, sizes 1/s of the Mandelbrot set's.</summary>
    [Theory]
    [InlineData("z^2 + c", 1)]
    [InlineData("c*z^2 + 1", 1)]
    [InlineData("2*z^2 + c", 2)]
    public void Equations_Conjugate_To_Z_Squared_Agree_With_The_Deep_Mandelbrot_Finder(string eq, double s)
    {
        const int n = 60;
        int prec = BigFloat.PrecisionForZoom(1.25 * n + 20) + 64;
        var probe = DeepNucleusFinder.FindMinibrot(new ExactCentre(AntennaNucleus(n, prec), BigFloat.Zero(prec)), -0.6 * n);
        Assert.True(probe.Found, "precondition: the deep z² + c finder");
        double size = probe.SizeLog10, radius = size + Math.Log10(20);
        var at = new ExactCentre(BigFloat.Add(probe.Nucleus.Re.WithPrecision(prec), B(3 * Math.Pow(10, size), prec), prec), BigFloat.Zero(prec));
        var expect = DeepNucleusFinder.FindMinibrot(at, radius);
        Assert.True(expect.Found, "precondition: the deep z² + c finder in the view");
        var view = new ExactCentre(BigFloat.Mul(at.Re, B(1 / s, prec), prec), BigFloat.Zero(prec));

        var map = Map(eq);
        Assert.True(map.DeepNuclei, map.WhyNoNuclei);
        Assert.Equal(2, map.CriticalDegree);
        var got = DeepGeneralFinder.FindMinibrot(map, view, radius - Math.Log10(s), maxPeriod: 4 * n);
        output.WriteLine($"{eq}: expected p {expect.Period} size 10^{expect.SizeLog10:F3}; got {got.Status} p {got.Period} size 10^{got.SizeLog10:F3}");
        Assert.True(got.Found);
        Assert.Equal(expect.Period, got.Period);
        var scaled = new ExactCentre(BigFloat.Mul(expect.Nucleus.Re.WithPrecision(prec), B(1 / s, prec), prec), BigFloat.Zero(prec));
        Assert.True(Dist(got.Point, scaled) < expect.SizeLog10 * L2_10 - 19, "the same nucleus");
        Assert.True(Math.Abs(got.SizeLog10 + Math.Log10(s) - expect.SizeLog10) < 0.02, "the same size");
    }

    [Theory]
    [InlineData("conj(z)^2 + c", "tricorn", 0.7718445063460382, 1.336873900534257, 2)]
    [InlineData("(abs(re(z)) + i*abs(im(z)))^2 + c", "ship", 0, 0, 2)]
    [InlineData("z^3 + c", "cube", 0.34062501931404023, 1.2712709082638338, 3)]
    public void A_Built_In_Formula_Typed_In_Finds_What_The_Built_In_Map_Finds(string eq, string fam, double gr, double gi, int degree)
    {
        IDeepOrbitMap builtIn = fam switch { "tricorn" => new TricornMap(), "ship" => new BurningShipMap(), _ => new MultibrotMap(3) };
        double zl = 30;
        ExactCentre view;
        if (fam == "ship")   // its real axis, where minibrots are z² + c's (S1916)
        {
            int prec = BigFloat.PrecisionForZoom(70) + 64;
            var probe = DeepNucleusFinder.FindMinibrot(new ExactCentre(AntennaNucleus(40, prec), BigFloat.Zero(prec)), -24);
            zl = -probe.SizeLog10 - Math.Log10(20);
            view = new ExactCentre(BigFloat.Add(probe.Nucleus.Re.WithPrecision(prec), B(3 * Math.Pow(10, probe.SizeLog10), prec), prec), BigFloat.Zero(prec));
        }
        else view = S1909ConjR2Tests.Misiurewicz((zr, zi, cr, ci, p) => { builtIn.StepBig(ref zr, ref zi, cr, ci, p); return (zr, zi); }, gr, gi, (int)zl + 8);
        var map = Map(eq);
        Assert.Equal(degree, map.CriticalDegree);
        var expect = DeepGeneralFinder.FindMinibrot(builtIn, view, -zl, maxPeriod: 800);
        var got = DeepGeneralFinder.FindMinibrot(map, view, -zl, maxPeriod: 800);
        output.WriteLine($"{eq}: built-in {expect.Status} p {expect.Period} 10^{expect.SizeLog10:F2}; equation {got.Status} p {got.Period} 10^{got.SizeLog10:F2}");
        Assert.True(expect.Found, "precondition: the built-in map finds one");
        Assert.True(got.Found);
        Assert.Equal(expect.Period, got.Period);
        Assert.True(Dist(got.Point, expect.Point) < expect.SizeLog10 * L2_10 - 19, "the same nucleus");
        Assert.True(Math.Abs(got.SizeLog10 - expect.SizeLog10) < 0.02, "the same size");
    }

    private static readonly Step CosC = (a, b, cr, ci, p) =>
    {
        var (r, i) = BigFloatMath.CCos(a, b, p);
        return (BigFloat.Add(r, cr, p), BigFloat.Add(i, ci, p));
    };

    private static readonly Step Cubic2 = (a, b, cr, ci, p) =>   // z²·(z + 1) + c
    {
        var sr = BigFloat.Sub(BigFloat.Mul(a, a, p), BigFloat.Mul(b, b, p), p); var si = BigFloat.Mul(a, b, p).ScaleB(1);
        var ur = BigFloat.Add(a, B(1, p), p);
        return (BigFloat.Add(BigFloat.Sub(BigFloat.Mul(sr, ur, p), BigFloat.Mul(si, b, p), p), cr, p),
                BigFloat.Add(BigFloat.Add(BigFloat.Mul(sr, b, p), BigFloat.Mul(si, ur, p), p), ci, p));
    };

    [Theory]
    [InlineData("cos(z) + c", -2.985955174315809, -1.221405955021176, 30)]
    [InlineData("z^3 + z^2 + c", -1.164783739069138, -0.4297782216734111, 30)]
    [InlineData("z^3 + z^2 + c", -1.164783739069138, -0.4297782216734111, 70)]
    public void A_Deep_Minibrot_Of_An_Equation_Is_A_Root_And_Renders_In_Set(string eq, double gr, double gi, int zl)
    {
        var f = eq.StartsWith("cos", StringComparison.Ordinal) ? CosC : Cubic2;
        var view = S1909ConjR2Tests.Misiurewicz((zr, zi, cr, ci, p) => f(zr, zi, cr, ci, p), gr, gi, zl + 8);
        var map = Map(eq);
        var got = DeepGeneralFinder.FindMinibrot(map, view, -zl, maxPeriod: 800);
        output.WriteLine($"{eq} 1e{zl}: {got.Status} p {got.Period} size 10^{got.SizeLog10:F2} zoom 10^{got.ZoomLog10:F2}, {got.Attempts} attempts");
        Assert.True(got.Found);
        Assert.True(Dist(got.Point, view) <= -zl * L2_10 + 1e-9, "inside the view");
        int q = got.Point.Precision + 64;
        Assert.True(RootStepLog2(f, got.Point, 0, got.Period, q) < -zl * L2_10 - 40, "a root, by the orbit written out here");
        for (int d = 1; d < got.Period; d++)
            if (got.Period % d == 0) Assert.True(RootStepLog2(f, got.Point, 0, d, q) > -zl * L2_10 - 30, $"minimal period: {d} is a root too");

        var calc = new UserEquationCalculator(32, 32)
        {
            MaxIterations = Math.Max(2000, 40 * got.Period),
            ColorMap = ColorPalette.BuiltIns[0], FractalParameters = new FractalParameters { UserEquationSource = eq },
        };
        calc.SetZoomLog10(got.ZoomLog10);
        calc.SetDeepCentre(got.Point.ToDeep(), got.Point);
        calc.Calculate(CancellationToken.None);
        int inSet = calc.IterationBuffer.Take(32 * 32).Count(v => v >= calc.MaxIterations);
        output.WriteLine($"  calculator: centre {calc.IterationBuffer[16 * 32 + 16]} / {calc.MaxIterations}, {inSet}/1024 in set ({calc.LastPrecisionLabel})");
        Assert.Equal("PT", calc.LastPrecisionLabel);
        Assert.True(calc.IterationBuffer[16 * 32 + 16] >= calc.MaxIterations, "the nucleus pixel escapes");
        Assert.InRange(inSet, 60, 900);   // framed: a body with room around it
    }

    /// <summary>Beside a critical point away from 0 the derivative is z − z* times a factor, and a rounded z has
    /// lost the difference: z³ + z² + c at −2/3 + 10⁻³⁰, f′ = z(3z + 2).</summary>
    [Fact]
    public void The_Jacobian_Keeps_Its_Digits_Beside_A_Critical_Point_Off_Zero()
    {
        const int p = 400;
        var z = BigFloat.Add(BigFloat.Div(B(-2, p), B(3, p), p), BigFloat.Div(B(1, p), BigFloat.Parse("1e30", p), p), p);
        Map("z^3 + z^2 + c").Jacobians(z, BigFloat.Zero(p), B(0.1, p), B(0.2, p), p, out var a, out var b);
        output.WriteLine($"f′ = {a.A:E6}");
        Assert.Equal(-2e-30, a.A, 1e-40);
        Assert.Equal(a.A, a.D);
        Assert.Equal(M2.Identity, b);
        // conj: the double matrices, both parts of them.
        Map("conj(z)^2 + c*conj(c)*z").Jacobians(B(0.5, p), B(0.25, p), B(0.1, p), B(0.2, p), p, out a, out b);
        // x² − y² + |c|²·x, −2xy + |c|²·y: ∂/∂c = 2·Re c·z, 2·Im c·z.
        void Near(M2 want, M2 have) => Assert.True((want - have).Norm < 1e-14, $"{have} instead of {want}");
        Near(new M2(2 * 0.5 + 0.05, -2 * 0.25, -2 * 0.25, -2 * 0.5 + 0.05), a);
        Near(new M2(0.2 * 0.5, 0.4 * 0.5, 0.2 * 0.25, 0.4 * 0.25), b);
    }

    [Theory]
    [InlineData("z^2 + z + c", "critical")]
    [InlineData("exp(z) + c", "critical")]
    [InlineData("z^2.5 + c", "fractional")]
    [InlineData("c + 1", "does not depend")]
    public void Without_A_Critical_Start_The_Minibrot_Search_Is_Refused_With_The_Reason(string eq, string reason)
    {
        var map = Map(eq);
        Assert.False(map.DeepNuclei);
        Assert.Contains(reason, map.WhyNoNuclei);
        Assert.Equal(GeneralStatus.NotFound, DeepGeneralFinder.FindMinibrot(map, new ExactCentre(B(-0.75, 200), B(0.1, 200)), -15).Status);
    }

    [Theory]
    [InlineData("z^2 + c + prev", null, null, "prev")]
    [InlineData("z^2 + c + 0.01*n", null, null, "n")]
    [InlineData("z^2 + c", "0.1", null, "seed")]
    [InlineData("z^2 + c", null, "abs(z) > 4", "condition")]
    [InlineData("abs(z) + c", null, null, "abs")]
    [InlineData("z^2 +", null, null, "")]
    [InlineData("", null, null, "source")]
    public void What_The_Renderer_Does_Not_Take_Deep_Has_No_Deep_Map(string eq, string? seed, string? cond, string reason)
    {
        var p = new FractalParameters { UserEquationSource = eq, UserEquationSeed = seed, UserEquationBailoutCondition = cond };
        Assert.Null(DeepEquationMap.TryCreate(p, out string? why));
        Assert.False(string.IsNullOrWhiteSpace(why));
        Assert.Contains(reason, why);
    }

    [Fact]
    public void A_Misiurewicz_Point_Of_A_Non_Critical_Start_Is_Refound_Deep()
    {
        Step f = (a, b, cr, ci, p) =>
        {
            var x = BigFloat.Add(BigFloat.Sub(BigFloat.Mul(a, a, p), BigFloat.Mul(b, b, p), p), a, p);
            return (BigFloat.Add(x, cr, p), BigFloat.Add(BigFloat.Add(BigFloat.Mul(a, b, p).ScaleB(1), b, p), ci, p));
        };
        const int zl = 40;
        int prec = BigFloat.PrecisionForZoom(zl + 4);
        var exact = S1909ConjR2Tests.Misiurewicz((zr, zi, cr, ci, p) => f(zr, zi, cr, ci, p), -0.751873937197378, 1.0339820609759678, zl + 8);
        var seed = new ExactCentre(BigFloat.Add(exact.Re.WithPrecision(prec), B(0.2e-40, prec), prec), exact.Im.WithPrecision(prec));
        var got = DeepGeneralFinder.FindNearMisiurewicz(Map("z^2 + z + c"), seed, -zl, maxOrbit: 24, maxPeriod: 4);
        output.WriteLine($"M({got.Preperiod},{got.Period}) × 2^{got.MultiplierLog2:F3}");
        Assert.True(got.Found);
        Assert.Equal((3, 1), (got.Preperiod, got.Period));
        Assert.True(Dist(got.Point, exact) < -zl * L2_10 - 20);
        Assert.Equal(Math.Log2(3.184965893668485), got.MultiplierLog2, 1e-9);
    }

    [Fact]
    public void The_Depth_Limit_Of_A_Jump_Follows_The_Equation()
    {
        Assert.Equal(QualityPreset.Deepest.ZoomMax, FamilyDepth.MaxZoomFor(FractalType.UserEquation, Map("z^2 + c")));
        var shallow = new UserEquationMap(SandboxExpression.Parse("abs(z) + c"), null, 0, "abs(z) + c");
        Assert.Equal(AutoExplorer.DoubleMaxZoom, FamilyDepth.MaxZoomFor(FractalType.UserEquation, shallow));
        Assert.Equal(FamilyDepth.MaxZoomFor(FractalType.Multibrot), FamilyDepth.MaxZoomFor(FractalType.Multibrot, new MultibrotMap(3)));
    }

    // ── rays of z^d + c ──

    [Theory]
    [InlineData(1, 7)]
    [InlineData(1, 6)]
    [InlineData(5, 12)]
    [InlineData(11, 56)]
    public void In_Base_2_A_Ray_Lands_Where_The_Deep_Mandelbrot_Ray_Does(int p, int q)
    {
        var bin = DeepExternalRay.Land(ExternalAngle.FromFraction(p, q));
        var gen = DeepMultibrotRay.Land(new MultibrotMap(2), BaseAngle.FromFraction(p, q, 2));
        output.WriteLine($"{p}/{q}: {bin.Status} / {gen.Status} {gen.Detail}");
        Assert.Equal(bin.Status, gen.Status);
        bool comp = bin.Status == RayLandingStatus.Component;
        if (comp) Assert.Equal(bin.Nucleus.Period, gen.Nucleus.Period);
        else Assert.Equal((bin.Misiurewicz.Preperiod, bin.Misiurewicz.Period), (gen.Misiurewicz.Preperiod, gen.Misiurewicz.Period));
        Assert.True(Dist(comp ? bin.Nucleus.Nucleus : bin.Misiurewicz.Point, comp ? gen.Nucleus.Point : gen.Misiurewicz.Point) < -70);
        // (A periodic trace walks a different number of digits in the two classes.)
        if (!comp) Assert.True(Dist(bin.RayEnd, gen.RayEnd) < bin.ScaleLog10 * L2_10 + 1, "the traces end together");
    }

    [Theory]
    [InlineData(3, 1, 8)]
    [InlineData(3, 1, 4)]
    [InlineData(3, 0, 1)]
    [InlineData(3, 1, 6)]
    [InlineData(3, 5, 6)]
    [InlineData(3, 1, 26)]
    [InlineData(4, 1, 15)]
    [InlineData(4, 1, 12)]
    [InlineData(6, 7, 35)]
    public void Shallow_A_Ray_Lands_Where_The_Double_Ray_Does(int d, int p, int q)
    {
        var map = new MultibrotMap(d); var angle = BaseAngle.FromFraction(p, q, d);
        var dbl = MultibrotRay.Land(map, angle);
        var got = DeepMultibrotRay.Land(map, angle);
        output.WriteLine($"z^{d}+c {p}/{q}: {dbl.Status} / {got.Status} {got.Detail}; body {dbl.Nucleus.BodyRadius:G4}, size 10^{got.Nucleus.SizeLog10:F2}");
        Assert.NotEqual(RayLandingStatus.Failed, dbl.Status);
        Assert.Equal(dbl.Status, got.Status);
        var (at, point) = dbl.Status == RayLandingStatus.Component ? (dbl.Nucleus.Point, got.Nucleus.Point) : (dbl.Misiurewicz.Point, got.Misiurewicz.Point);
        Assert.True(Math.Abs(at.X - point.Re.ToDouble()) + Math.Abs(at.Y - point.Im.ToDouble()) < 1e-12);
        if (dbl.Status == RayLandingStatus.Component) Assert.Equal(dbl.Nucleus.Period, got.Nucleus.Period);
        else
        {
            Assert.Equal((dbl.Misiurewicz.Preperiod, dbl.Misiurewicz.Period), (got.Misiurewicz.Preperiod, got.Misiurewicz.Period));
            Assert.InRange(got.ContextRadiusLog10, Math.Log10(dbl.ContextRadius) - 1.5, Math.Log10(dbl.ContextRadius) + 1.5);
        }
    }

    // .(0 1…1), n digits: the angles close in on .0(1) = 1/6, which lands on M(2, 1) of z³ + c at c² = ω − 1.
    private static BaseAngle Near(int n) => BaseAngle.FromDigits(3, "", "0" + new string('1', n - 1));

    [Fact]
    public void Deep_Periodic_Rays_Close_In_On_The_Misiurewicz_Point_By_Its_Multiplier()
    {
        const int n = 40, prec = 600;
        var map = new MultibrotMap(3);
        // c = √(ω − 1), ω = e^{2πi/3}; the fixed point is z₂ = c³ + c and λ = 3·z₂², |λ| = 3√3.
        var m = S1909ConjR2Tests.Misiurewicz((zr, zi, cr, ci, p) => { map.StepBig(ref zr, ref zi, cr, ci, p); return (zr, zi); },
                                             0.34062501931404023, 1.2712298784187062, 90, 2, 1);
        var c = new Complex(m.Re.ToDouble(), m.Im.ToDouble());
        Assert.True(Complex.Abs(c * c - (Complex.FromPolarCoordinates(1, 2 * Math.PI / 3) - 1)) < 1e-14, "precondition: M(2, 1)");
        Complex z2 = c * c * c + c, lambda = 3 * z2 * z2;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var a = DeepMultibrotRay.Land(map, Near(n));
        var b = DeepMultibrotRay.Land(map, Near(n + 1));
        output.WriteLine($"{a.Status} p {a.Nucleus.Period} size 10^{a.Nucleus.SizeLog10:F1}, zoom 10^{a.Nucleus.ZoomLog10:F1}; {b.Status} p {b.Nucleus.Period}; {clock.ElapsedMilliseconds} ms; {a.Detail}");
        Assert.Equal((RayLandingStatus.Component, RayLandingStatus.Component), (a.Status, b.Status));
        Assert.Equal((n, n + 1), (a.Nucleus.Period, b.Nucleus.Period));
        Assert.True(a.Nucleus.ZoomLog10 > 30, "precondition: past double");
        CFx Off(ExactCentre p) => new(BigFloat.Sub(p.Re.WithPrecision(prec), m.Re.WithPrecision(prec), prec).ToFloatExp(),
                                      BigFloat.Sub(p.Im.WithPrecision(prec), m.Im.WithPrecision(prec), prec).ToFloatExp());
        var r = Off(a.Nucleus.Point) / Off(b.Nucleus.Point);
        output.WriteLine($"ratio {r.Re.ToDouble():F9} + {r.Im.ToDouble():F9}i, λ = {lambda}");
        Assert.True(Complex.Abs(new Complex(r.Re.ToDouble(), r.Im.ToDouble()) - lambda) < 1e-6);
        int q = a.Nucleus.Point.Precision + 64;
        Step f = (x, y, cr, ci, p) => { map.StepBig(ref x, ref y, cr, ci, p); return (x, y); };
        Assert.True(RootStepLog2(f, a.Nucleus.Point, 0, n, q) < a.Nucleus.SizeLog10 * L2_10 - 40, "a root");
    }

    [Fact]
    public void Deep_Landings_Keep_The_Sets_Symmetries()
    {
        var map = new MultibrotMap(3); var angle = Near(24);
        var (p, q) = angle.Fraction;
        var at = DeepMultibrotRay.Land(map, angle);
        var conj = DeepMultibrotRay.Land(map, BaseAngle.FromFraction(q - p, q, 3));      // −θ
        var turned = DeepMultibrotRay.Land(map, BaseAngle.FromFraction(2 * p + q, 2 * q, 3));   // θ + 1/2
        Assert.Equal((RayLandingStatus.Component, RayLandingStatus.Component, RayLandingStatus.Component), (at.Status, conj.Status, turned.Status));
        double tiny = at.Nucleus.SizeLog10 * L2_10 - 15;
        Assert.True(Dist(conj.Nucleus.Point, new ExactCentre(at.Nucleus.Point.Re, -at.Nucleus.Point.Im)) < tiny, "conjugate");
        Assert.True(Dist(turned.Nucleus.Point, new ExactCentre(-at.Nucleus.Point.Re, -at.Nucleus.Point.Im)) < tiny, "negated");
    }

    [Fact]
    public void A_Long_Preperiod_Lands_On_A_Deep_Misiurewicz_Point()
    {
        // .0 1^40 (0): beside .0(1), so within λ^−40 of M(2, 1), with a preperiod of 41.
        var map = new MultibrotMap(3);
        var r = DeepMultibrotRay.Land(map, BaseAngle.FromDigits(3, "0" + new string('1', 40), "0"));
        output.WriteLine($"{r.Status} M({r.Misiurewicz.Preperiod},{r.Misiurewicz.Period}) context 10^{r.ContextRadiusLog10:F1} {r.Detail}");
        Assert.Equal(RayLandingStatus.Misiurewicz, r.Status);
        Assert.Equal((42, 1), (r.Misiurewicz.Preperiod, r.Misiurewicz.Period));
        Step f = (x, y, cr, ci, p) => { map.StepBig(ref x, ref y, cr, ci, p); return (x, y); };
        Assert.True(RootStepLog2(f, r.Misiurewicz.Point, 42, 1, r.Misiurewicz.Point.Precision + 200) < r.ContextRadiusLog10 * L2_10 - 30, "a root");
        Assert.True(r.ContextRadiusLog10 < -20, "precondition: past double");
    }

    /// <summary>The trace's substeps run in double while the offsets are normal doubles, in floatexp past that,
    /// which is deeper than a test can afford to walk. Forced to floatexp from the start, the trace ends at the
    /// same point.</summary>
    [Theory]
    [InlineData(3, 24)]
    [InlineData(5, 12)]
    public void The_Trace_Is_The_Same_In_Floatexp(int d, int n)
    {
        var map = new MultibrotMap(d);
        var angle = BaseAngle.FromDigits(d, "", "0" + new string('1', n - 1));
        var fast = DeepMultibrotRay.Land(map, angle);
        var plain = DeepMultibrotRay.Land(map, angle, DeepRayTuning.Plain);
        double apart = Dist(fast.RayEnd, plain.RayEnd);
        output.WriteLine($"z^{d}+c, period {n}: {fast.Status} / {plain.Status}, ends 2^{apart:F0} apart, last step 2^{fast.ScaleLog10 * L2_10:F0}");
        Assert.Equal((RayLandingStatus.Component, RayLandingStatus.Component), (fast.Status, plain.Status));
        Assert.Equal((n, n), (fast.Nucleus.Period, plain.Nucleus.Period));
        Assert.True(apart < fast.ScaleLog10 * L2_10 - 10);
        Assert.True(Dist(fast.Nucleus.Point, plain.Nucleus.Point) < fast.Nucleus.SizeLog10 * L2_10 - 15);
    }

    /// <summary>Every period-p angle lands on a component of period p, and every component is met by exactly d
    /// of them (its root's two rays and d − 2 co-roots): d^p − d angles, (d^p − d)/d components for a prime p.
    /// A landing on a neighbour of the right one breaks the count.</summary>
    [Theory]
    [InlineData(3, 3, 8)]
    [InlineData(4, 3, 15)]
    public void The_Periodic_Angles_Share_Out_The_Components_Evenly(int d, int p, int components)
    {
        var map = new MultibrotMap(d);
        int q = (int)Math.Pow(d, p) - 1;
        var hits = new System.Collections.Generic.List<(ExactCentre At, int Count)>();
        for (int n = 1; n < q; n++)
        {
            var angle = BaseAngle.FromFraction(n, q, d);
            if (angle.Period != p) continue;   // a fixed angle: the main body
            var r = DeepMultibrotRay.Land(map, angle);
            Assert.True(r.Status == RayLandingStatus.Component, $"{n}/{q}: {r.Status} {r.Detail}");
            Assert.Equal(p, r.Nucleus.Period);
            int i = hits.FindIndex(h => Dist(h.At, r.Nucleus.Point) < -60);
            if (i < 0) hits.Add((r.Nucleus.Point, 1)); else hits[i] = (hits[i].At, hits[i].Count + 1);
        }
        output.WriteLine($"z^{d}+c, period {p}: {string.Join(' ', hits.Select(h => h.Count))}");
        Assert.Equal(components, hits.Count);
        Assert.All(hits, h => Assert.Equal(d, h.Count));
    }

    [Fact]
    public void A_Wrong_Base_Is_Refused()
        => Assert.Equal(RayLandingStatus.Failed, DeepMultibrotRay.Land(new MultibrotMap(3), BaseAngle.FromFraction(1, 7, 2)).Status);

    // ── Julia morph ──

    [Fact]
    public void A_Deep_Morph_Step_Goes_Half_Way_In_Log_Zoom()
    {
        var point = new ExactCentre(B(-1.75, 300), B(0.01, 300));
        var q = new DeepGeneralNucleus(GeneralStatus.Found, point, 77, -60, 1);
        var step = JuliaMorph.PlanDeep(q, 20, QualityPreset.Standard, false, 0);
        Assert.True(step.Ok);
        Assert.Equal(77, step.Period);
        Assert.Equal(0.5 * (20 + q.ZoomLog10), step.Plan.ZoomLog10, 1e-9);
        Assert.Equal(point, step.Plan.CenterExact);
        Assert.Equal(q.ZoomLog10, JuliaMorph.PlanDeep(q, 20, QualityPreset.Standard, false, 0, depth: 1).Plan.ZoomLog10, 1e-9);
        Assert.Equal(JuliaMorphRefusal.NotDeeper, JuliaMorph.PlanDeep(q, 60, QualityPreset.Standard, false, 0).Refusal);
        Assert.Equal(JuliaMorphRefusal.TooDeep, JuliaMorph.PlanDeep(q, 20, QualityPreset.Standard, false, 0, maxZoomLog10: 30).Refusal);
        // The step in double, where both apply (the zoom that frames the minibrot is the same notion).
        var small = q with { SizeLog10 = -9 };
        var dbl = JuliaMorph.Plan(point.ToDeep(), 77, Math.Pow(10, small.ZoomLog10), 1e4, QualityPreset.Standard, false, 0);
        Assert.Equal(Math.Log10(dbl.Plan.Zoom), JuliaMorph.PlanDeep(small, 4, QualityPreset.Standard, false, 0).Plan.ZoomLog10, 1e-9);
    }
}
