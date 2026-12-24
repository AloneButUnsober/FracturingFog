// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Linq;

using FracturingFog.Models;
using FracturingFog.Scattering;

using Xunit;

namespace FracturingFog.Server.Tests;

// #2263 — the Lagrangian descriptor itself, against things known without it: closed forms, the analytic
// separatrix of the pendulum, the symmetry of a conservative system under time reversal.
public sealed class S2263LagrangianDescriptorTests
{
    private readonly ITestOutputHelper _out;
    public S2263LagrangianDescriptorTests(ITestOutputHelper output) => _out = output;

    private static UserSystemScene Scene(string text, double time = 1000, double tol = 1e-9)
    {
        var scene = UserSystemScene.Build(new FractalParameters { UserSysText = text, UserSysMaxTime = time, UserSysTolerance = tol, UserSysStepBudget = 1_000_000 });
        Assert.Null(scene.Model.Error);
        return scene;
    }

    private static ChaosValues Measure(UserSystemScene scene, double a, double b, double window, double power = 0, bool backward = true)
    {
        var o = scene.Trace(a, b, new double[16], new ChaosTrace().WantLagrangian(new(window, power, backward), tangent: false));
        Assert.True(o.Valid);
        return o.Chaos!.Value;
    }

    private const string Oscillator = "state x v\nx' = v\nv' = -x\n";

    /// <summary>On a circle of radius r at unit rate the arc length is r·τ, wherever the window ends inside a step.</summary>
    [Theory]
    [InlineData(0.05)]
    [InlineData(1.0)]
    [InlineData(7.3)]
    [InlineData(200.0)]
    public void Arc_Length_Of_A_Circle(double window)
    {
        foreach (double r in new[] { 0.01, 1.7, 300.0 })
        {
            var v = Measure(Scene(Oscillator), r * 0.6, r * 0.8, window);
            Assert.Equal(1.0, v.LagrangianForward / (r * window), 6);
            Assert.Equal(1.0, v.LagrangianBackward / (r * window), 6);
            Assert.False(v.HasIndicators);
        }
    }

    /// <summary>Over a whole period, ∫ |cos t|^½ + |sin t|^½ dt = 8 ∫₀^{π/2} sin^½ = 8 · 1.19814023473559…: the
    /// velocity's components pass zero four times.</summary>
    [Fact]
    public void P_Norm_Of_A_Circle()
    {
        const double quarter = 1.1981402347355922;
        for (int k = 0; k < 12; k++)
        {
            double a = 0.1 + 0.5 * k, r = 2.5;
            var v = Measure(Scene(Oscillator), r * Math.Cos(a), r * Math.Sin(a), 2 * Math.PI, 0.5);
            Assert.InRange(v.LagrangianForward / (8 * quarter * Math.Sqrt(r)), 1 - 2e-4, 1 + 2e-4);
            Assert.InRange(v.LagrangianBackward / (8 * quarter * Math.Sqrt(r)), 1 - 2e-4, 1 + 2e-4);
        }
        // p = 1: the total variation of x and v, 4r each.
        Assert.Equal(8 * 2.5, Measure(Scene(Oscillator), 1.5, 2.0, 2 * Math.PI, 1.0).LagrangianForward, 3);
    }

    /// <summary>The linear saddle x' = λx, y' = −λy: M_p over both directions is
    /// 2 (|x₀|^p + |y₀|^p) λ^(p−1) sinh(λpτ) / p (Lopesino et al. 2017, eq. 7).</summary>
    [Theory]
    [InlineData(0.5)]
    [InlineData(0.3)]
    [InlineData(1.0)]
    public void The_Linear_Saddle_Has_Its_Closed_Form(double p)
    {
        const double lambda = 0.7, tau = 6.3;
        var scene = Scene("state x y\nx' = 0.7*x\ny' = -0.7*y\n");
        foreach (var (x, y) in new[] { (0.3, -1.2), (1e-6, 0.4), (0.0, 0.5), (-2.0, 1e-9) })
        {
            var v = Measure(scene, x, y, tau, p);
            double want = 2 * (Math.Pow(Math.Abs(x), p) + Math.Pow(Math.Abs(y), p)) * Math.Pow(lambda, p - 1) * Math.Sinh(lambda * p * tau) / p;
            Assert.InRange((v.LagrangianForward + v.LagrangianBackward) / want, 1 - 5e-5, 1 + 5e-5);
        }
    }

    /// <summary>The issue's check: on the undamped pendulum the crease of the forward descriptor lies on the
    /// separatrix, v²/2 − cos θ = 1, that is v = ±2 cos(θ/2): a launch there runs up to the saddle and stops, so M
    /// has a sharp minimum among its neighbours, which swing or turn on. The energy is analytic; the trace is not told of it.</summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.8)]
    [InlineData(-1.9)]
    public void The_Pendulums_Crease_Lies_On_Its_Separatrix(double theta)
    {
        var scene = Scene("state q v\nq' = v\nv' = -sin(q)\n", 20, 1e-11);
        double v0 = 2 * Math.Cos(theta / 2), at0 = 0, at1 = 0;
        const double step = 1e-4;
        const int n = 400;   // ±0.04 around it
        foreach (double p in new[] { 0.0, 0.5 })
        {
            double[] f = new double[2 * n + 1], b = new double[2 * n + 1];
            for (int k = -n; k <= n; k++)
            {
                var m = Measure(scene, theta, v0 + (k + 0.3) * step, 20, p);
                (f[k + n], b[k + n]) = (m.LagrangianForward, m.LagrangianBackward);
            }
            foreach (var m in new[] { f, b })
            {
                int low = Array.IndexOf(m, m.Min()) - n;
                (at0, at1) = (v0 + (low - 0.7) * step, v0 + (low + 1.3) * step);
                _out.WriteLine($"theta {theta}, p {p}: least M {m.Min():g6} at v = {v0 + (low + 0.3) * step:g8}, separatrix {v0:g8}; M at the ends {m[0]:g6}, {m[^1]:g6}");
                Assert.InRange(v0, at0, at1);
                double e = v0 * v0 / 2 - Math.Cos(theta);
                Assert.Equal(1.0, e, 12);
                Assert.True(m.Min() < 0.8 * Math.Min(m[0], m[^1]));
            }
        }
    }

    /// <summary>Hénon–Heiles is the same with every velocity turned round and time run backward, so the past of a
    /// launch covers what the future of the turned launch does — to the bit, since both are the same arithmetic.</summary>
    [Fact]
    public void Forward_And_Backward_Swap_Under_Time_Reversal()
    {
        const string hh = "state x y px py\nx' = px\ny' = py\npx' = -x - 2*x*y\npy' = -y - x^2 + y^2\nlaunch x y\n";
        string Turned(int sign) => hh + $"init px = {(sign < 0 ? "-" : "")}0.31\ninit py = {(sign < 0 ? "" : "-")}0.17\n";
        var ahead = Scene(Turned(1), 60); var back = Scene(Turned(-1), 60);
        int different = 0;
        for (int i = 0; i < 40; i++)
        {
            double a = -0.4 + 0.02 * i, b = 0.35 - 0.015 * i;
            foreach (double p in new[] { 0, 0.5 })
            {
                var v = Measure(ahead, a, b, 25, p); var w = Measure(back, a, b, 25, p);
                Assert.Equal((v.LagrangianForward, v.LagrangianBackward), (w.LagrangianBackward, w.LagrangianForward));
                if (Math.Abs(v.LagrangianForward - v.LagrangianBackward) > 1e-3 * v.LagrangianForward) different++;
            }
        }
        Assert.True(different > 60, $"{different} of 80");   // the two views are not the same picture anyway
    }

    /// <summary>The time a system carries is not ground covered, and the past reads the true (negative) time.</summary>
    [Fact]
    public void A_Driven_System_Runs_Into_Negative_Time()
    {
        var v = Measure(Scene("state x y\nx' = 1 + t\ny' = 0\n"), 0, 0, 3);
        Assert.Equal(3 + 4.5, v.LagrangianForward, 6);
        Assert.Equal(0.5 + 2, v.LagrangianBackward, 2);   // |1 − s| over 0..3: it stops and turns inside a step
        // An exit that reads t: strikes in the future only, and one for the past only there.
        v = Measure(Scene("state x y\nx' = 1\ny' = 0\nexit if t > 2\nexit if t < -4\nmaxstep = 0.01\n"), 0, 0, 10);
        Assert.Equal(2, v.LagrangianForward, 4);
        Assert.Equal(4, v.LagrangianBackward, 4);
    }

    /// <summary>Rules about the future do not stop the past; exits do. Neither does the time limit let the
    /// window run on.</summary>
    [Fact]
    public void What_Ends_The_Sum()
    {
        // Falls into the ball at the origin in about 2.3; in the past it runs away as e^t.
        const string sink = "state x y\nx' = -x\ny' = -y\nattractor o at 0 0 radius 0.1\nmaxstep = 0.01\n";
        var v = Measure(Scene(sink), 1, 0, 5);
        Assert.Equal(0.9, v.LagrangianForward, 4);
        Assert.Equal(1.0, v.LagrangianBackward / (Math.Exp(5) - 1), 5);
        // The exit at x > 3 stops the past at 2 and never sees the future.
        v = Measure(Scene(sink + "exit if x > 3\n"), 1, 0, 5);
        Assert.Equal(2, v.LagrangianBackward, 4);
        // The window is no longer than the time limit, in either direction.
        v = Measure(Scene(Oscillator, time: 4), 1, 0, 50);
        Assert.Equal((4.0, 4.0), (Math.Round(v.LagrangianForward, 5), Math.Round(v.LagrangianBackward, 5)));
        // A launch that is no trajectory at all (its fate is decided at once) covers nothing.
        v = Measure(Scene(sink + "exit if x > 3\n"), 4, 0, 5);
        Assert.Equal((0.0, 0.0), (v.LagrangianForward, v.LagrangianBackward));
        // A past that reaches infinity in finite time (1/8 here): the sum stops at its limit.
        v = Measure(Scene("state x y\nx' = -x^3\ny' = 0\n"), 2, 0, 5);
        Assert.InRange(v.LagrangianForward, 1.6, 1.8);
        Assert.InRange(v.LagrangianBackward, 1e6, LagrangianDescriptor.MaxValue);
        // Only the future was asked for.
        Assert.True(double.IsNaN(Measure(Scene(Oscillator), 1, 0, 5, backward: false).LagrangianBackward));
    }

    /// <summary>A map adds up its jumps; a quarter turn jumps √2·r each time. No inverse, so no past.</summary>
    [Fact]
    public void A_Map_Adds_Its_Jumps()
    {
        var scene = Scene("state x y\nx -> y\ny -> -x\n", 50);
        var v = Measure(scene, 3, 4, 12.9);
        Assert.Equal(12 * 5 * Math.Sqrt(2), v.LagrangianForward, 10);
        Assert.True(double.IsNaN(v.LagrangianBackward));
        Assert.Equal(6 * 2 * (1 + Math.Sqrt(7)), Measure(scene, 3, 4, 12, 0.5).LagrangianForward, 10);   // |Δ| = 1 and 7 in turn
        Assert.Equal(50 * 5 * Math.Sqrt(2), Measure(scene, 3, 4, 1000).LagrangianForward, 9);   // the time limit
    }

    /// <summary>Measuring changes nothing about the orbit: outcome and final state to the bit, with the descriptor
    /// alone and beside the tangent vector, whose own values are untouched too.</summary>
    [Fact]
    public void The_Orbit_Is_The_Plain_One()
    {
        var hh = new HenonHeilesScene(0.25, HenonHeilesView.Section, default, 0, 100, 1e-8);
        for (int i = 0; i < 60; i++)
        {
            double a = -0.45 + 0.017 * i, b = -0.4 + 0.013 * i;
            double[] s0 = new double[4], s1 = new double[4], s2 = new double[4], s3 = new double[4];
            var plain = hh.Trace(a, b, s0);
            var only = new ChaosTrace().WantLagrangian(new(30, 0, true), tangent: false);
            var both = new ChaosTrace().WantLagrangian(new(30, 0, true), tangent: true);
            var tangent = new ChaosTrace();
            Assert.Equal(plain, hh.Trace(a, b, s1, only));
            Assert.Equal(plain, hh.Trace(a, b, s2, both));
            Assert.Equal(plain, hh.Trace(a, b, s3, tangent));
            Assert.Equal(s0, s1); Assert.Equal(s0, s2);
            Assert.Equal((only.Values.LagrangianForward, only.Values.LagrangianBackward), (both.Values.LagrangianForward, both.Values.LagrangianBackward));
            Assert.Equal((tangent.Values.Megno, tangent.Values.Fli, tangent.Values.Ftle), (both.Values.Megno, both.Values.Fli, both.Values.Ftle));
            Assert.True(double.IsNaN(tangent.Values.LagrangianForward) && tangent.Values.HasIndicators);
        }
    }

    /// <summary>The built-in families measure what a user system with their equations does.</summary>
    [Fact]
    public void Built_In_Families_Agree_With_Their_Equations_Typed_In()
    {
        const string hhText = "state x y px py\nx' = px\ny' = py\npx' = -x - 2*x*y\npy' = -y - x^2 + y^2\nlaunch y py\n" +
                              "init x = 0\ninit px = sqrt(2*(1/8 - y^2/2 + y^3/3) - py^2)\nexit if x^2 + y^2 > 4\nmaxstep = 0.25\n";
        const string tbText = "state x y vx vy\nlet mu = 0.2\nlet a = (1-mu)/((x+mu)^2+y^2)^1.5\nlet b = mu/((x-1+mu)^2+y^2)^1.5\n" +
                              "x' = vx\ny' = vy\nvx' = x - a*(x+mu) - b*(x-1+mu) + 2*vy\nvy' = y - a*y - b*y - 2*vx\nlaunch x y\n" +
                              "init vx = 0\ninit vy = sqrt(x^2 + y^2 + 2*(1-mu)/sqrt((x+mu)^2+y^2) + 2*mu/sqrt((x-1+mu)^2+y^2) - 3)\n" +
                              "exit if (x+mu)^2+y^2 < 1e-4\nexit if (x-1+mu)^2+y^2 < 1e-4\nexit if x^2+y^2 > 100\nmaxstep = 0.02\n";
        var hh = new HenonHeilesScene(0.125, HenonHeilesView.Section, default, 0, 200, 1e-10);
        var tb = ThreeBodyScene.Build(new FractalParameters
        {
            ThreeBodyMassRatio = 0.2, ThreeBodyJacobi = 3, ThreeBodyLaunch = ThreeBodyLaunch.FixedAngle, ThreeBodyLaunchAngle = 90,
            ThreeBodyCrashRadius = 0.01, ThreeBodyEscapeRadius = 10, ThreeBodyMaxTime = 200, ThreeBodyTolerance = 1e-10,
        });
        var up = UserPotentialScene.Build(new FractalParameters
        {
            UserPotentialSource = "0.5*(x^2+y^2)+x^2*y-y^3/3", UserPotentialView = UserPotentialView.Section, UserPotentialEnergy = 0.125,
            UserPotentialMaxTime = 200, UserPotentialTolerance = 1e-10,
        });
        // The default Hamiltonian is Hénon–Heiles; once with its energy put right every 25 steps.
        var uh = new[] { 0, 25 }.Select(n => UserHamiltonianScene.Build(new FractalParameters { UserHamEnergy = 0.125, UserHamMaxTime = 200, UserHamTolerance = 1e-10, UserHamProjectEvery = n })).ToArray();
        var hhUser = Scene(hhText, 200, 1e-10); var tbUser = Scene(tbText, 200, 1e-10);
        int checkedHh = 0, checkedTb = 0;
        for (int i = 0; i < 30; i++)
        {
            double a = -0.3 + 0.02 * i, b = 0.25 - 0.017 * i;
            foreach (double p in new[] { 0, 0.5 })
            {
                ChaosTrace Want(double window) => new ChaosTrace().WantLagrangian(new(window, p, true), tangent: false);
                var c = Want(20);
                if (hh.Trace(a, b, new double[4], c).Valid)
                {
                    checkedHh++;
                    var want = Measure(hhUser, a, b, 20, p);
                    Near(want.LagrangianForward, c.Values.LagrangianForward, 3e-5); Near(want.LagrangianBackward, c.Values.LagrangianBackward, 3e-5);
                    var u = Want(20);
                    up.Trace(a, b, new double[4], u);
                    Near(want.LagrangianForward, u.Values.LagrangianForward, 3e-5); Near(want.LagrangianBackward, u.Values.LagrangianBackward, 3e-5);
                    foreach (var scene in uh)
                    {
                        u = Want(20);
                        scene.Trace(a, b, new double[4], u);
                        Near(want.LagrangianForward, u.Values.LagrangianForward, 3e-5); Near(want.LagrangianBackward, u.Values.LagrangianBackward, 3e-5);
                    }
                }
                var t = Want(2);
                double x = 0.35 + 0.01 * i, y = 0.3 + 0.012 * i;
                if (tb.Trace(x, y, new double[4], t).Valid)
                {
                    checkedTb++;
                    var want = Measure(tbUser, x, y, 2, p);
                    Near(want.LagrangianForward, t.Values.LagrangianForward, 1e-3); Near(want.LagrangianBackward, t.Values.LagrangianBackward, 1e-3);
                }
            }
        }
        Assert.True(checkedHh >= 40 && checkedTb >= 40, $"{checkedHh}, {checkedTb}");
    }

    private static void Near(double want, double got, double relative)
        => Assert.True(Math.Abs(want - got) <= relative * Math.Max(1e-3, Math.Abs(want)), $"{got} against {want}");
}
