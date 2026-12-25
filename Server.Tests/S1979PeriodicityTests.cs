// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1979 — the periodicity check (OrbitRepeat: Brent, bit for bit; idea: pauldelbrot, fractalforums.org
// topic 5693) in every escape-time loop. Nova's own is S1979NovaPeriodicityTests.
//   • With the check on and off every buffer of the calculator is byte-identical (all public arrays, by
//     reflection), on views full of attracting cycles, for each loop: the SIMD and scalar cores (Julia,
//     Multibrot, Tricorn, Burning Ship, Glynn), Phoenix (state z, z_{n-1}), Spider (state z, c), Magnet
//     with and without its convergence test, the domain warp, a per-row cap, User Equation (its three
//     trajectories, prev, a condition, a seed), Sandbox, Teardrop, the generated calculators (AVX2, its
//     scalar tail, prev) and the perturbation engine (a minibrot beside an escaping reference).
//   • The check fires: most in-set pixels stop early there.
//   • It must NOT fire where the state is not the whole story: a step or a condition that reads the
//     iteration number, an interior coloured from the whole orbit. Such maps are built so that a check
//     that ignored this would stop pixels which go on to escape.
//   • OrbitRepeat itself: finds every (tail, period) pair, tells +0 from −0, accepts NaN repeats.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using FracturingFog.Abstractions.Explore;
using FracturingFog.FFMath;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using Xunit;
using static FracturingFog.Server.Tests.S1909ConjR2Tests;
using Gen = FracturingFog.Calculators.Generated;

namespace FracturingFog.Server.Tests;

public sealed class S1979PeriodicityTests(ITestOutputHelper output)
{
    private const int Pw = 99, Ph = 66;   // odd width: the SIMD cores' scalar tail runs too

    // Every public array of the calculator (colour, iteration, smooth, distance, normals, final z / dz, trap).
    internal static List<(string Name, Array A)> Buffers(object c) => c.GetType()
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.PropertyType.IsArray && p.Name.EndsWith("Buffer", StringComparison.Ordinal) && p.GetIndexParameters().Length == 0)
        .Select(p => (p.Name, (Array)p.GetValue(c)!)).ToList();

    internal static void AssertSameBuffers(object expected, object actual, string what)
    {
        var a = Buffers(expected); var b = Buffers(actual);
        Assert.True(a.Count >= 3, $"precondition: {what} has buffers ({a.Count})");
        for (int k = 0; k < a.Count; k++)
        {
            Assert.Equal(a[k].A.Length, b[k].A.Length);
            for (int i = 0; i < a[k].A.Length; i++)
                if (!Equals(a[k].A.GetValue(i), b[k].A.GetValue(i)))
                    Assert.Fail($"{what}: {a[k].Name}[{i}] is {a[k].A.GetValue(i)} without the check, {b[k].A.GetValue(i)} with it");
        }
    }

    private void Compare(string name, Func<bool, IFractalCalculator> make, int maxIter, double minShare = 0.5, double minInSet = 0.05)
    {
        dynamic off = make(false), on = make(true);
        off.Calculate(CancellationToken.None);
        on.Calculate(CancellationToken.None);
        int inSet = ((int[])on.IterationBuffer).Count(n => n >= maxIter);
        long stopped = on.LastPeriodicPixels;
        output.WriteLine($"{name}: {inSet} in-set of {Pw * Ph}, {stopped} stopped early");
        Assert.Equal(0L, (long)off.LastPeriodicPixels);
        AssertSameBuffers(off, on, name);
        Assert.True(inSet >= minInSet * Pw * Ph, $"{name}: precondition: in-set pixels ({inSet})");
        Assert.True(stopped >= minShare * inSet, $"{name}: most in-set pixels stop early ({stopped} of {inSet})");
        Assert.True(stopped <= inSet, $"{name}: {stopped} stopped, {inSet} in set");
    }

    private static EscapeTimeCalculator Escape(FractalType t, double x, double y, double zoom, int cap, bool on, Action<FractalParameters>? set = null)
    {
        var p = new FractalParameters();
        set?.Invoke(p);
        return new EscapeTimeCalculator(Pw, Ph)
        {
            FractalType = t, CenterX = x, CenterY = y, Zoom = zoom, MaxIterations = cap, ColorMap = ColorPalette.BuiltIns[0],
            Quality = QualityPreset.Ultra, FractalParameters = p, Periodicity = on,
        };
    }

    [Theory]
    [InlineData("Julia rabbit (SIMD)", FractalType.Julia, 0, 0, 1, 1500)]
    [InlineData("Julia, real c (SIMD)", FractalType.Julia, 0, 0, 1, 1500)]
    [InlineData("Multibrot 3 (SIMD)", FractalType.Multibrot, 0, 0, 1, 1500)]
    [InlineData("Multibrot 9 (scalar)", FractalType.Multibrot, 0, 0, 1, 700)]
    [InlineData("Tricorn", FractalType.Tricorn, 0, 0, 1, 1501)]
    [InlineData("Burning Ship", FractalType.BurningShip, -0.4, -0.4, 1, 1502)]
    [InlineData("Phoenix", FractalType.Phoenix, 0, 0, 1, 1503)]
    [InlineData("Spider", FractalType.Spider, 0, 0, 1, 1500)]
    [InlineData("Glynn", FractalType.Glynn, 0, 0, 1, 1500)]
    [InlineData("Magnet 1, no convergence test", FractalType.Magnet1, 1.5, 0, 0.5, 1500)]
    [InlineData("Magnet 2, no convergence test", FractalType.Magnet2, 1.5, 0, 0.5, 1500)]
    public void Escape_Time_Frames_Are_Byte_Identical(string name, FractalType t, double x, double y, double zoom, int cap)
        => Compare(name, on => Escape(t, x, y, zoom, cap, on, p =>
        {
            p.JuliaC = name.Contains("real") ? new(-0.5, 0) : new(-0.123, 0.745);
            p.MultibrotExponent = name.Contains('9') ? 9 : 3;
            p.MagnetConvergence = false;
            p.GlynnC = new(0.1, 0);   // an attracting fixed point (the default c has no interior)
        }), cap, minInSet: 0.04);

    [Fact]
    public void Magnet_With_Its_Convergence_Test_Is_Byte_Identical()
    {
        // The basin of 1 stops at the convergence test; what is left in set are the minibrots' cycles.
        foreach (var t in new[] { FractalType.Magnet1, FractalType.Magnet2 })
        {
            var off = Escape(t, 1.5, 0, 0.5, 1500, false); var on = Escape(t, 1.5, 0, 0.5, 1500, true);
            Assert.True(on.FractalParameters.MagnetConvergence, "precondition: the default");
            off.Calculate(CancellationToken.None); on.Calculate(CancellationToken.None);
            int inSet = on.IterationBuffer.Count(n => n >= 1500);
            output.WriteLine($"{t}: {inSet} in-set, {on.LastPeriodicPixels} stopped early");
            Assert.True(inSet > 20 && on.LastPeriodicPixels > inSet / 3, "precondition: cycles besides z = 1");
            AssertSameBuffers(off, on, t.ToString());
        }
    }

    [Theory]
    [InlineData(FractalType.Julia)]
    [InlineData(FractalType.Phoenix)]
    [InlineData(FractalType.Glynn)]
    [InlineData(FractalType.Spider)]
    [InlineData(FractalType.Magnet1)]
    public void A_Row_Under_A_Lower_Cap_And_A_Warp_Are_Byte_Identical(FractalType t)
    {
        // Under a lower row cap a pixel at that cap is coloured from its last z, so the check stays out.
        foreach (bool warp in new[] { false, true })
        {
            EscapeTimeCalculator Make(bool on)
            {
                const int cap = 1800;
                var c = Escape(t, 0, 0, 1, cap, on, p =>
                {
                    p.JuliaC = new(-0.123, 0.745); p.MagnetConvergence = false; p.GlynnC = new(0.1, 0);
                    if (warp) { p.DomainWarpEnabled = true; p.DomainWarpStrength = 0.2; p.DomainWarpFrequency = 2; }
                });
                c.PerRowMaxIter = Enumerable.Range(0, Ph).Select(y => y % 3 == 1 ? cap / 2 : cap).ToArray();
                return c;
            }
            var off = Make(false); var on = Make(true);
            off.Calculate(CancellationToken.None); on.Calculate(CancellationToken.None);
            output.WriteLine($"{t}, warp {warp}: {on.LastPeriodicPixels} stopped");
            Assert.True(on.LastPeriodicPixels >= 50, $"precondition: {on.LastPeriodicPixels} stopped");
            AssertSameBuffers(off, on, $"{t}, warp {warp}");
        }
    }

    // ── User Equation, Sandbox, Teardrop ──────────────────────────────────────

    private static UserEquationCalculator User(string eq, bool on, int cap, Action<FractalParameters>? set = null, IColorMap? map = null,
                                               double x = 0, double y = 0, double zoom = 1)
    {
        var p = new FractalParameters { UserEquationSource = eq };
        set?.Invoke(p);
        return new UserEquationCalculator(Pw, Ph)
        {
            CenterX = x, CenterY = y, Zoom = zoom, MaxIterations = cap, ColorMap = map ?? ColorPalette.BuiltIns[0],
            Quality = QualityPreset.Ultra, FractalParameters = p, Periodicity = on,
        };
    }

    [Theory]
    [InlineData("exact derivative", "z*z + c", "", false)]
    [InlineData("numeric derivative", "conj(z)^2 + c", "", false)]
    [InlineData("no derivative", "z*z + c", "", true)]
    [InlineData("reads prev", "z*z + c + 0.3*prev", "", false)]
    [InlineData("a condition with prev", "z - (z^3 - 1)/(3*z^2) + c", "abs(z - prev) < 0.000001", false)]
    [InlineData("a statement block", "var a = z*z; return a + c;", "", false)]
    public void User_Equation_Frames_Are_Byte_Identical(string name, string eq, string cond, bool skip)
        => Compare(name, on => User(eq, on, 1200, p =>
        {
            p.UserEquationBailoutCondition = cond; p.UserEquationSkipJacobian = skip;
            if (cond.Length > 0) { p.UserEquationSeed = "1"; p.EscapeRadius = 1e6; }
        }, x: cond.Length > 0 ? -0.45 : 0, zoom: cond.Length > 0 ? 12 : 1), 1200,
           minShare: cond.Length > 0 ? 0.2 : 0.5);   // a converged pixel's iteration buffer reads the cap too

    [Theory]
    // The orbit sits on an exact cycle for 300 iterations, then the iteration number moves it.
    [InlineData("z*z + (n > 300 ? 3 : 0) + 0*c", "")]
    [InlineData("z*z + (iter > 300 ? 3 : 0) + 0*c", "")]
    [InlineData("z*z + 0*c", "n > 300")]
    public void A_Formula_That_Reads_The_Iteration_Number_Is_Not_Checked(string eq, string cond)
    {
        var on = User(eq, true, 1200, p => p.UserEquationBailoutCondition = cond);
        on.Calculate(CancellationToken.None);
        Assert.Equal(0, on.LastPeriodicPixels);
        var off = User(eq, false, 1200, p => p.UserEquationBailoutCondition = cond);
        off.Calculate(CancellationToken.None);
        Assert.True(off.ColorBuffer.All(px => px != off.ColorMap.InSetColor), "precondition: every pixel leaves late");
        AssertSameBuffers(off, on, eq + " | " + cond);

        var sOn = new SandboxCalculator(Pw, Ph) { MaxIterations = 1200, ColorMap = ColorPalette.BuiltIns[0], Zoom = 1,
            FractalParameters = new FractalParameters { SandboxSource = eq, UserEquationBailoutCondition = cond } };
        sOn.Calculate(CancellationToken.None);
        Assert.Equal(0, sOn.LastPeriodicPixels);
        Assert.True(sOn.IterationBuffer.All(n => n < 1200), "precondition: every pixel leaves late");
    }

    [Theory]
    [InlineData("abs(z) < 0.5 ? prev + 1 + 0*c : 0", "")]                          // the step reads prev
    [InlineData("abs(z) < 0.5 ? 1 + 0*c : (abs(z) < 1.5 ? 2 : z + 2)", "abs(prev) > 25 && abs(z) > 1000", 32)]
    public void A_Formula_That_Reads_Prev_Compares_It_Too(string eq, string cond, int leaves = 64)
    {
        // z is 0 at every check of the first formula while prev counts 1, 2, 3 … up to the escape radius 32.
        var on = User(eq, true, 1200, p => p.UserEquationBailoutCondition = cond);
        var off = User(eq, false, 1200, p => p.UserEquationBailoutCondition = cond);
        on.Calculate(CancellationToken.None); off.Calculate(CancellationToken.None);
        output.WriteLine($"leaves at {off.IterationBuffer.Min()} to {off.IterationBuffer.Max()}");
        Assert.InRange(off.IterationBuffer.Max(), leaves / 2, 2 * leaves);
        AssertSameBuffers(off, on, eq + " | " + cond);
        Assert.Equal(0, on.LastPeriodicPixels);
    }

    [Fact]
    public void An_Interior_Coloured_From_The_Orbit_Runs_Every_Iteration()
    {
        var map = ColorPalette.BuiltIns.First(m => m is IOrbitAwareColorMap);
        var on = User("z*z + c", true, 900, p => p.UserEquationColorInterior = true, map);
        var off = User("z*z + c", false, 900, p => p.UserEquationColorInterior = true, map);
        on.Calculate(CancellationToken.None); off.Calculate(CancellationToken.None);
        Assert.Equal(0, on.LastPeriodicPixels);
        AssertSameBuffers(off, on, "orbit interior");
        // The same theme with a flat interior may stop.
        if (!((IOrbitAwareColorMap)map).WantsInteriorColor)
            Compare("orbit theme, flat interior", b => User("z*z + c", b, 900, null, map), 900);
    }

    [Theory]
    [InlineData("z*z + c")]
    [InlineData("z*z + c + 0.3*prev")]
    public void Sandbox_Frames_Are_Byte_Identical(string eq)
        => Compare("Sandbox " + eq, on => new SandboxCalculator(Pw, Ph)
        {
            MaxIterations = 1200, ColorMap = ColorPalette.BuiltIns[0], Zoom = 1, Periodicity = on,
            FractalParameters = new FractalParameters { SandboxSource = eq },
        }, 1200);

    [Fact]
    public void Teardrop_Frames_Are_Byte_Identical()
        => Compare("Teardrop", on => new TearDropCalculator(Pw, Ph)
        {
            MaxIterations = 1500, ColorMap = ColorPalette.BuiltIns[0], CenterX = 0, CenterY = 0, Zoom = 1, Periodicity = on,
        }, 1500, minShare: 0.4, minInSet: 0.01);

    // ── The generated calculators ─────────────────────────────────────────────

    [Theory]
    [InlineData(typeof(Gen.MandelbrotZ2Calculator))]
    [InlineData(typeof(Gen.MandelbrotZ4Calculator))]
    [InlineData(typeof(Gen.TricornCalculator))]
    [InlineData(typeof(Gen.BurningShipCalculator))]
    [InlineData(typeof(Gen.MandelbrotPhoenixCalculator))]
    public void Generated_Frames_Are_Byte_Identical(Type t)
        => Compare(t.Name, on =>
        {
            dynamic c = Activator.CreateInstance(t, Pw, Ph)!;
            c.MaxIterations = 1500; c.ColorMap = ColorPalette.BuiltIns[0]; c.Zoom = 1.0; c.Periodicity = on;
            return (IFractalCalculator)c;
        }, 1500);

    [Theory]
    [InlineData("z*z + (if iter > 300 then 3 else 0) + 0*c")]             // an exact cycle that the iteration number ends
    [InlineData("if abs(z) < 0.5 then prev + 1 + 0*c else 0")]             // z repeats while prev counts up
    public void A_Generated_Formula_Compares_All_Of_Its_State(string dsl)
    {
        var hot = FracturingFog.CalculatorGen.CalculatorGenHotLoad.TryCompileAndLoad(dsl, "S1979State");
        Assert.True(hot.Ok, hot.Error);
        IFractalCalculator Make(bool on)
        {
            dynamic c = Activator.CreateInstance(hot.CalculatorType!, Pw, Ph)!;
            c.MaxIterations = 1500; c.ColorMap = ColorPalette.BuiltIns[0]; c.Zoom = 1.0; c.Periodicity = on;
            ((IFractalCalculator)c).Calculate(CancellationToken.None);
            return (IFractalCalculator)c;
        }
        dynamic on = Make(true), off = Make(false);
        Assert.True(((int[])off.IterationBuffer).All(n => n < 1500), "precondition: every pixel leaves late");
        AssertSameBuffers((IFractalCalculator)off, (IFractalCalculator)on, dsl);
        Assert.Equal(0L, (long)on.LastPeriodicPixels);
    }

    // ── The perturbation engine ───────────────────────────────────────────────

    // A minibrot near a Misiurewicz point, framed so that it covers part of the view and the frame's centre
    // (the reference) lies outside it: the reference escapes, so in-set pixels rebase for good.
    private (ExactCentre Centre, double Zoom, DeepGeneralNucleus M) Beside(IDeepOrbitMap map, ExactCentre at, double radiusLog10)
    {
        var m = DeepGeneralFinder.FindMinibrot(map, at, radiusLog10);
        Assert.True(m.Found, $"precondition: a minibrot near the {map.Name} point ({m.Status}, {m.Attempts} attempts)");
        int prec = m.Point.Precision;
        double zoom = Math.Pow(10, m.ZoomLog10);
        var c = new ExactCentre(BigFloat.Add(m.Point.Re, BigFloat.FromDouble(0.9 / zoom, prec), prec),
                                BigFloat.Add(m.Point.Im, BigFloat.FromDouble(0.7 / zoom, prec), prec));
        output.WriteLine($"{map.Name}: period {m.Period}, zoom 1e{m.ZoomLog10:F1}");
        return (c, zoom, m);
    }

    [Theory]
    [InlineData(FractalType.Multibrot)]
    [InlineData(FractalType.Tricorn)]
    [InlineData(FractalType.BurningShip)]
    public void Engine_Frames_Are_Byte_Identical(FractalType t)
    {
        var (map, at) = t switch
        {
            FractalType.Multibrot => ((IDeepOrbitMap)new MultibrotMap(3), Misiurewicz(Cube, -0.23026540906830995, 1.3276480964335278, 24)),
            FractalType.Tricorn => (new TricornMap(), Misiurewicz(TricornStep, 0.7718445063460382, 1.336873900534257, 24)),
            _ => (new BurningShipMap(), ExactCentre.FromDeep(new DeepComplex(new OD(-1.9), new OD(0)), 256)),   // on its antenna
        };
        var (centre, zoom, m) = Beside(map, at, -8);
        Assert.True(zoom >= EscapeTimeCalculator.DeepZoomThreshold, $"precondition: deep ({zoom:G3})");
        int cap = Math.Max(4000, 60 * m.Period);
        Compare($"{t} on the engine", on =>
        {
            var c = Escape(t, 0, 0, zoom, cap, on, p => p.MultibrotExponent = 3);
            ((IDeepCentre)c).SetDeepCentre(centre.ToDeep(), centre);
            return c;
        }, cap, minShare: 0.3, minInSet: 0.02);
    }

    private static readonly Step Cube = (a, b, cr, ci, p) =>
    {
        BigFloat a2 = BigFloat.Mul(a, a, p), b2 = BigFloat.Mul(b, b, p), sr = BigFloat.Sub(a2, b2, p), ab = BigFloat.Mul(a, b, p),
                 si = BigFloat.Add(ab, ab, p);
        return (BigFloat.Add(BigFloat.Sub(BigFloat.Mul(sr, a, p), BigFloat.Mul(si, b, p), p), cr, p),
                BigFloat.Add(BigFloat.Add(BigFloat.Mul(sr, b, p), BigFloat.Mul(si, a, p), p), ci, p));
    };

    // ── OrbitRepeat ───────────────────────────────────────────────────────────

    [Fact]
    public void OrbitRepeat_Finds_Every_Cycle_And_Nothing_Else()
    {
        for (int tail = 0; tail <= 40; tail++)
            for (int period = 1; period <= 40; period++)
            {
                var rep = OrbitRepeat.Start(); var rep4 = OrbitRepeat4.Start(); var v = OrbitRepeatV.Start(); var a = OrbitRepeat256.Start();
                int at = -1, at4 = -1, atV = -1, atA = -1;
                for (int n = 0; n < 400 && (at < 0 || at4 < 0 || atV < 0 || atA < 0); n++)
                {
                    int s = n < tail ? n : tail + (n - tail) % period;
                    double x = 1 + s, y = -s;
                    if (at < 0 && rep.Hit(x, y)) at = n;
                    if (at4 < 0 && rep4.Hit(1, 1, x, y)) at4 = n;   // the change is in the second half only
                    if (atV < 0 && v.Hits(new(x), new(y)) == System.Numerics.Vector<long>.AllBitsSet) atV = n;
                    if (atA < 0 && a.Hits(System.Runtime.Intrinsics.Vector256.Create(x), System.Runtime.Intrinsics.Vector256.Create(y))
                                    == System.Runtime.Intrinsics.Vector256<long>.AllBitsSet) atA = n;
                }
                Assert.True(at >= tail + period, $"tail {tail}, period {period}: hit at {at}, before the state can repeat");
                Assert.True(at <= 4 * (tail + period) + 4, $"tail {tail}, period {period}: hit only at {at}");
                Assert.Equal(at, at4); Assert.Equal(at, atV); Assert.Equal(at, atA);
            }
    }

    [Fact]
    public void An_Orbit_That_Settles_On_The_Real_Line_Stops_And_Nothing_Else_Does()
    {
        // y halves each step from 1; x repeats at once. The bitwise test has to wait for y to underflow.
        static int At(Func<int, double> x, Func<int, double> y, bool real)
        {
            var r = OrbitRepeat.Start(); var v = OrbitRepeatV.Start(); int at = -1, atV = -1;
            for (int n = 0; n < 3000; n++)
            {
                if (at < 0 && (real ? r.HitReal(x(n), y(n)) : r.Hit(x(n), y(n)))) at = n;
                if (atV < 0 && v.Hits(new(x(n)), new(y(n))) == System.Numerics.Vector<long>.AllBitsSet) atV = n;
            }
            if (real) Assert.Equal(at, atV);
            return at;
        }
        double Halve(int n) => Math.ScaleB(1, -n);
        int slow = At(_ => 0.3, Halve, false), fast = At(_ => 0.3, Halve, true);
        output.WriteLine($"y halving: the bitwise test stops at {slow}, the real-line test at {fast}");
        Assert.True(slow > 1074, "precondition: y has to reach zero");
        Assert.InRange(fast, 200, 600);
        Assert.Equal(-1, At(n => 0.3 + n * 1e-9, n => Halve(n), true));                // x moves
        Assert.Equal(-1, At(_ => 0.3, n => Halve(100) * (1 + 1e-9 * n), true));        // y small, but not that small
        Assert.Equal(-1, At(_ => 0.3, n => Halve(900) * Math.Pow(1.1, n), true));      // y tiny and growing: it leaves the line
        Assert.Equal(-1, At(_ => 0.3, n => Halve(300) * (1 - 1e-6 * n), true));        // y tiny, not shrinking to speak of
    }

    [Fact]
    public void OrbitRepeat_Compares_Bits()
    {
        var r = OrbitRepeat.Start();
        Assert.False(r.Hit(0.0, 1.0));
        Assert.False(r.Hit(-0.0, 1.0));      // −0 is another state
        r = OrbitRepeat.Start();
        Assert.False(r.Hit(double.NaN, 1.0));
        Assert.True(r.Hit(double.NaN, 1.0)); // an orbit stuck on NaN repeats
    }

    [Fact]
    public void The_Expression_Knows_What_It_Reads()
    {
        static SandboxExpression P(string s) => SandboxExpression.Parse(s);
        Assert.False(P("z*z + c").ReadsIteration);
        Assert.True(P("z*z + c + n").ReadsIteration);
        Assert.True(P("z < 1 ? z : iter*c").ReadsIteration);
        Assert.True(P("let a = sin(n) in z*a").ReadsIteration);
        Assert.False(P("z*z + c").ReadsPrev);
        Assert.True(P("z*z + pow(prev, 2)").ReadsPrev);
        Assert.True(P("-(prev) + c").ReadsPrev);
    }
}
