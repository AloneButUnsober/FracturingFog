// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// S2235MethodTests.cs (#2235): the fixed-step methods of the system text and the extrapolation method of the convergence
// check, against properties they must have, not against stored numbers: the order of the error, the condition
// M^T J M = J for the Jacobian of a step, energy errors that stay put or grow, exact solutions.

using System;
using System.Collections.Generic;
using System.Linq;

using FracturingFog;
using FracturingFog.Models;
using FracturingFog.Scattering;

using Xunit;

namespace Server.Tests;

public class S2235MethodTests
{
    private const string Pendulum = "state x v\nx' = v\nv' = -sin(x)\nenergy = v^2/2 - cos(x)\n";
    private const string Kepler = "state x y vx vy\nlet r = sqrt(x^2 + y^2)\npotential V = -1/r\nlaunch x vy\ninvariant spin = x*vy - y*vx\n";
    /// <summary>H = (1 + q^2)(1 + p^2) / 2: q and p do not separate.</summary>
    private const string Mixed = "state q p\nhamiltonian H = (1 + q^2)*(1 + p^2)/2\n";

    private static UserSystemScene Scene(string text, double time, double tol = 1e-8, double cap = 10.0, int budget = 50_000_000)
    {
        var s = new UserSystemScene(new FractalParameters
        {
            UserSysText = text, UserSysMaxTime = time, UserSysTolerance = tol, UserSysMaxStep = cap, UserSysInitialStep = 0.01, UserSysStepBudget = budget,
        });
        Assert.Null(s.Model.Error);
        return s;
    }

    private static double[] End(UserSystemScene scene, double a, double b)
    {
        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
        var o = scene.Trace(a, b, s);
        Assert.True(o.Valid);
        return s[..scene.Model.N].ToArray();
    }

    private static double Distance(double[] a, double[] b) => Math.Sqrt(a.Zip(b, (x, y) => (x - y) * (x - y)).Sum());

    // ── the text ─────────────────────────────────────────────────────────────

    [Fact]
    public void The_Text_Names_A_Method_And_Its_Step()
    {
        Assert.True(RealSystem.TryParse(Pendulum + "param n = 50 [10, 100]\nmethod verlet step 1/n", out var s, out var err), err);
        Assert.Equal(RealSystemMethod.Verlet, s!.Method);
        Assert.Equal(new byte[] { 0, 1 }, s.Halves);
        Assert.True(RealSystem.TryParse(Pendulum, out s, out _));
        Assert.Equal(RealSystemMethod.Adaptive, s!.Method);
        Assert.Null(s.MethodStep);
        // Interleaved positions and velocities, a constant of the launch, and a driven phase: the halves follow the equations.
        Assert.True(RealSystem.TryParse("state x vx y vy c w\nx' = vx\nvx' = -c*x - y + cos(w)\ny' = vy\nvy' = -c*y - x\nc' = 0\nw' = 2\nmethod symplectic4 step 0.1", out s, out err), err);
        Assert.Equal(new byte[] { 0, 1, 0, 1, 0, 0 }, s!.Halves);
    }

    [Theory]
    [InlineData("state x v\nx' = v\nv' = -x - 0.1*v\nmethod verlet step 0.1", "v' depends on v itself")]
    [InlineData("state a b c\na' = b\nb' = c\nc' = a\nmethod symplectic4 step 0.1", "in the same half")]
    [InlineData("state x v\nx' = v\nv' = -x\nmethod verlet step 0.1*x", "reads x")]
    [InlineData("state x v\nx' = v\nv' = -x\nmethod verlet step 0.1 + t", "reads t")]
    [InlineData("state x v\nx' = v\nv' = -x\nmethod verlet", "Expected 'step'")]
    [InlineData("state x v\nx' = v\nv' = -x\nmethod verlett step 0.1", "Did you mean 'verlet'")]
    [InlineData("state x v\nx' = v\nv' = -x\nmethod verlet step 0.1\nmaxstep = 0.1", "'maxstep' at line 5")]
    [InlineData("state x v\nx' = v\nv' = -x\nmethod verlet step 0.1\nmethod midpoint step 0.1", "given twice")]
    [InlineData("state x y\nx -> y\ny -> x\nmethod verlet step 0.1", "a map is iterated")]
    public void A_Method_That_Cannot_Work_Says_Why(string text, string part)
    {
        Assert.False(RealSystem.TryParse(text, out _, out var error));
        Assert.Contains(part, error);
    }

    [Fact]
    public void Midpoint_Takes_What_Verlet_Refuses()
    {
        Assert.Contains("Use method midpoint", UserSystemModel.For(Mixed + "method verlet step 0.1").Error);
        Assert.Null(UserSystemModel.For(Mixed + "method midpoint step 0.1").Error);
    }

    // ── the order of the error ───────────────────────────────────────────────

    [Theory]
    [InlineData("verlet", Pendulum, 2)]
    [InlineData("symplectic4", Pendulum, 4)]
    [InlineData("midpoint", Pendulum, 2)]
    [InlineData("midpoint", Mixed, 2)]
    // t in the kicks and in the drifts.
    [InlineData("verlet", "state x v\nx' = v*(1 + 0.3*sin(t))\nv' = -sin(x) + 0.5*cos(2*t)\n", 2)]
    [InlineData("symplectic4", "state x v\nx' = v*(1 + 0.3*sin(t))\nv' = -sin(x) + 0.5*cos(2*t)\n", 4)]
    [InlineData("midpoint", "state x v\nx' = v*(1 + 0.3*sin(t))\nv' = -sin(x) + 0.5*cos(2*t)\n", 2)]
    public void Halving_The_Step_Divides_The_Error_By_Two_To_The_Order(string method, string text, int order)
    {
        // classify makes the last step land on the time limit.
        text += "classify -1\n";
        double[] exact = End(Scene(text, 4.0, tol: 1e-13, cap: 0.05), 0.7, 0.4);
        double Error(double h) => Distance(End(Scene(text + $"method {method} step {h}", 4.0), 0.7, 0.4), exact);
        double measured = Math.Log2(Error(0.1) / Error(0.05));
        Assert.InRange(measured, order - 0.15, order + 0.3);
    }

    // ── the Jacobian of a step ───────────────────────────────────────────────

    /// <summary>The largest entry of M^T J M - J for M = d(end)/d(launch) after <paramref name="time"/>, by central differences.</summary>
    private static double Unsymplectic(string text, double time, double tol)
    {
        var scene = Scene(text + "classify -1\n", time, tol);
        const double d = 1e-4;
        double[] Column(double da, double db)
        {
            double[] D(double e) => End(scene, 0.7 + e * da, 0.4 + e * db).Zip(End(scene, 0.7 - e * da, 0.4 - e * db), (p, m) => (p - m) / (2 * e)).ToArray();
            double[] one = D(d), two = D(2 * d);
            return one.Zip(two, (p, q) => (4 * p - q) / 3).ToArray();   // Richardson: the difference's own error is d^4
        }
        double[] x = Column(1, 0), v = Column(0, 1);
        return Math.Abs(x[0] * v[1] - x[1] * v[0] - 1);   // two dimensions: M^T J M = det(M) J
    }

    [Theory]
    [InlineData("verlet", Pendulum)]
    [InlineData("symplectic4", Pendulum)]
    [InlineData("midpoint", Pendulum)]
    [InlineData("midpoint", Mixed)]
    public void A_Step_Is_Symplectic_However_Long_It_Is(string method, string text)
        => Assert.True(Unsymplectic(text + $"method {method} step 0.4\n", 2.0, 1e-8) < 1e-9);

    [Fact]
    public void An_Adaptive_Step_With_The_Same_Error_Is_Not()
        => Assert.True(Unsymplectic(Pendulum, 2.0, 1e-3) > 1e-6);

    // ── long runs ────────────────────────────────────────────────────────────

    /// <summary>The largest relative energy error in the first and the last tenth of a run, and the angular momentum's.</summary>
    private static (double Early, double Late, double Spin) EnergyErrors(string text, double time, double a, double b, double tol = 1e-8)
    {
        var scene = Scene(text, time, tol, cap: 1.0);
        var path = new ScatterPathRecorder(scene.Model.N + 1, 2_000_000);
        var o = scene.TracePath(a, b, path);
        Assert.True(o.Time >= time);
        Assert.True(path.Count > 1000);
        double[] State(int i) => Enumerable.Range(0, scene.Model.N).Select(k => path[i, k]).ToArray();
        double e0 = scene.EnergyAt(State(0), 0), early = 0, late = 0;
        for (int i = 0; i < path.Count; i++)
        {
            double t = path[i, scene.Model.N], err = Math.Abs(scene.EnergyAt(State(i), t) - e0) / Math.Abs(e0);
            if (t <= 0.1 * time) early = Math.Max(early, err);
            if (t >= 0.9 * time) late = Math.Max(late, err);
        }
        return (early, late, o.HasInvariants ? o.InvariantDrift : 0);
    }

    [Theory]
    [InlineData("verlet")]
    [InlineData("symplectic4")]
    [InlineData("midpoint")]
    public void The_Energy_Error_Stays_Where_It_Started(string method)
    {
        var (early, late, _) = EnergyErrors(Pendulum + $"method {method} step 0.1", 5000, 1.5, 0);
        Assert.True(early > 1e-9, "a step this long has an error to see");
        Assert.InRange(late / early, 0.9, 1.1);
        // An eccentric Kepler orbit (e = 0.5), about 80 turns.
        (early, late, double spin) = EnergyErrors(Kepler + $"method {method} step 0.02", 500, 1, Math.Sqrt(0.5));
        Assert.InRange(late / early, 0.8, 1.25);
        Assert.True(spin < 1e-11, $"angular momentum moved by {spin}");   // a quadratic invariant is kept to rounding
    }

    [Fact]
    public void An_Adaptive_Run_Drifts_In_Proportion_To_The_Time()
    {
        var (early, late, _) = EnergyErrors(Pendulum, 5000, 1.5, 0, tol: 1e-5);
        Assert.InRange(late / early, 7, 14);   // ten times the time
        (early, late, _) = EnergyErrors(Kepler, 500, 1, Math.Sqrt(0.5), tol: 1e-5);
        Assert.True(late / early > 5, $"{early} to {late}");
    }

    [Fact]
    public void On_A_Long_Run_Verlet_Ends_Closer_To_Its_Energy_Than_An_Adaptive_Run_Of_The_Same_Cost()
    {
        // The adaptive run at 1e-3 takes no fewer force evaluations (six a step) than Verlet at 0.1 (one).
        const double T = 20000;
        var rk = Scene(Pendulum, T, tol: 1e-4, cap: 1.0);
        var verlet = Scene(Pendulum + "method verlet step 0.1", T);
        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
        var a = rk.Trace(1.5, 0, s);
        var b = verlet.Trace(1.5, 0, s);
        Assert.True(6L * a.Steps > b.Steps / 2, $"{a.Steps} against {b.Steps}");
        Assert.True(a.EnergyDrift > 20 * b.EnergyDrift, $"{a.EnergyDrift} against {b.EnergyDrift}");
    }

    // ── the tangent map ──────────────────────────────────────────────────────

    [Theory]
    [InlineData("verlet", Pendulum)]
    [InlineData("symplectic4", Pendulum)]
    [InlineData("midpoint", Mixed)]
    public void The_Exponents_Of_A_Symplectic_Run_Add_Up_To_Zero(string method, string text)
    {
        var scene = Scene(text + $"method {method} step 0.2", 200);
        var chaos = new ChaosTrace().Want(2, false);
        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
        var o = scene.Trace(0.7, 0.4, s, chaos);
        Assert.True(o.Steps >= 1000);
        Assert.True(o.Valid && Math.Abs(chaos.Exponent(1)) > 1e-4, "each exponent is far from zero after a finite time");
        Assert.InRange(Math.Abs(chaos.Exponent(1) + chaos.Exponent(2)), 0, 1e-12);
        // And the orbit is the one traced without them (the midpoint rule's iteration also waits for the tangent
        // vectors to settle, so its last bits differ).
        double[] alone = End(scene, 0.7, 0.4), beside = s[..2].ToArray();
        if (method == "midpoint") Assert.True(Distance(alone, beside) < 1e-11);
        else Assert.Equal(alone, beside);
    }

    // ── sections and limits ──────────────────────────────────────────────────

    [Fact]
    public void Steps_Land_On_The_Sections_And_Are_All_The_Same()
    {
        var scene = Scene("state x v\nx' = v\nv' = -sin(x) + 0.3*cos(t)\nsection every 2*pi\nmethod verlet step 0.1", 200);
        var sections = scene.SectionTrace(0.5, 0, 20, out var o);
        Assert.Equal(20, sections.Count);
        for (int k = 0; k < sections.Count; k++) Assert.Equal(2 * Math.PI * k, sections[k][0], 9);
        Assert.Equal(19 * 63, o.Steps);   // 2 pi / 0.1 = 62.8: 63 steps a section, none of them a sliver
    }

    [Fact]
    public void A_Step_That_Is_Not_A_Positive_Number_Leaves_The_Launch_Undecided()
    {
        var scene = Scene(Pendulum + "method verlet step 0 - 1", 10);
        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
        var o = scene.Trace(1, 0, s);
        Assert.Equal((true, -1, 0), (o.Valid, o.Gate, o.Steps));
        // The form's largest step caps the text's.
        Assert.Equal(0.05, Scene(Pendulum + "method verlet step 0.4", 10, cap: 0.05).Settings.FixedStep);
    }

    // ── extrapolation ────────────────────────────────────────────────────────

    private struct Exact : IScatteringSystem
    {
        public double Time, Cap, Longest;
        public readonly int Dimension => 2;
        public readonly void Derivative(ReadOnlySpan<double> y, Span<double> dy) { dy[0] = y[1]; dy[1] = -y[0]; }
        public readonly ScatterFate Classify(ReadOnlySpan<double> y, out int body) { body = -1; return Time >= Cap ? ScatterFate.Escaped : ScatterFate.Running; }
        public readonly double MaxStep(ReadOnlySpan<double> y) => Math.Min(Longest, Cap - Time);
        public void Observe(ReadOnlySpan<double> y, double h) => Time += h;
    }

    private static double OscillatorError(ScatterMethod method, double tol, double longest, out int steps)
    {
        var sys = new Exact { Cap = 20, Longest = longest };
        Span<double> y = stackalloc double[] { 1.0, 0.0 };
        var o = ScatteringIntegrator.Trace(ref sys, y, new ScatterSettings { RelTol = tol, AbsTol = tol * 1e-3, MaxSteps = 1_000_000, InitialStep = longest, Method = method });
        Assert.Equal(ScatterFate.Escaped, o.Fate);
        steps = o.Steps;
        return Math.Max(Math.Abs(y[0] - Math.Cos(sys.Time)), Math.Abs(y[1] + Math.Sin(sys.Time)));
    }

    [Fact]
    public void Extrapolation_Has_Order_Six_And_Follows_Its_Tolerance()
    {
        // Fixed steps (a tolerance that never refuses): halving divides the error by 2^6.
        double coarse = OscillatorError(ScatterMethod.Extrapolation, 1.0, 0.5, out _), fine = OscillatorError(ScatterMethod.Extrapolation, 1.0, 0.25, out _);
        Assert.InRange(Math.Log2(coarse / fine), 5.5, 6.7);
        double last = 1;
        foreach (double tol in new[] { 1e-4, 1e-7, 1e-10 })
        {
            double e = OscillatorError(ScatterMethod.Extrapolation, tol, 10, out int steps);
            Assert.True(e < 100 * tol, $"tolerance {tol}: error {e}");
            Assert.True(e < last);
            last = e;
            OscillatorError(ScatterMethod.DormandPrince, tol, 10, out int dp);
            Assert.InRange((double)steps / dp, 0.4, 2.5);   // steps of the pair's size: exits are tested as often
        }
    }

    /// <summary>Free flight into a wall about 1/200 thick: the kinetic energy comes back whole. A step that looks no further than
    /// its last substep goes through when the wall lies past it.</summary>
    [Theory]
    [InlineData(IntegrationCheck.Tighter)]
    [InlineData(IntegrationCheck.SecondMethod)]
    public void A_Steep_Wall_At_The_End_Of_A_Long_Step_Is_Seen(IntegrationCheck check)
    {
        var scene = new UserSystemScene(new FractalParameters
        {
            UserSysText = "state x v\nx' = v\nv' = -200*exp(200*(x - 1))\nexit 0 if x > 1.2\nclassify x < 0 ? 1 : 2", UserSysMaxTime = 40, UserSysTolerance = 1e-8,
            UserSysMaxStep = 10, UserSysInitialStep = 0.01, UserSysStepBudget = 1_000_000, IntegrationCheck = check,
        });
        for (int i = 0; i < 400; i++)
        {
            double x = -3 + 0.0071 * i, v = 0.2 + 0.0017 * i;
            var s = new double[2];
            Assert.True(scene.Trace(x, v, s).Gate == 1 && Math.Abs(s[1] + v) < 1e-7, $"from {x}, {v}: ends at {s[0]}, {s[1]}");
        }
    }

    [Theory]
    [InlineData(Pendulum)]
    [InlineData(Kepler)]
    [InlineData(Mixed)]
    [InlineData("state x v\nx' = v\nv' = -0.2*v - sin(x) + 0.5*cos(2*t)\n")]
    public void Two_Methods_That_Share_Nothing_Agree(string text)
    {
        var scene = Scene(text + "classify -1\n", 10, tol: 1e-12, cap: 1.0);
        double[] a = End(scene, 1, 0.7);
        var p = new FractalParameters
        {
            UserSysText = text + "classify -1\n", UserSysMaxTime = 10, UserSysTolerance = 1e-9, UserSysMaxStep = 1.0, UserSysInitialStep = 0.01,
            UserSysStepBudget = 1_000_000, IntegrationCheck = IntegrationCheck.SecondMethod,
        };
        double[] b = End(new UserSystemScene(p), 1, 0.7);
        Assert.NotEqual(a, b);   // it was another method
        Assert.True(Distance(a, b) < 1e-9, $"{Distance(a, b)}");
    }
}
