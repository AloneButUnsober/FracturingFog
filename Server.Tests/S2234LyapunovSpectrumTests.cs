// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2234 — the Lyapunov spectrum and the FTLE of the launch plane (Engine/Scattering/LyapunovSpectrum.cs),
// held against things that do not use it: closed forms, Liouville's formula (the exponents add up to the
// mean divergence), the pairing of a Hamiltonian flow's exponents, and finite differences of real orbits.

using System;
using System.Collections.Generic;
using System.Linq;

using FracturingFog.Models;
using FracturingFog.Scattering;

using Xunit;

namespace FracturingFog.Server.Tests;

public class S2234LyapunovSpectrumTests
{
    private readonly ITestOutputHelper _out;
    public S2234LyapunovSpectrumTests(ITestOutputHelper output) => _out = output;

    private static readonly ScatterSettings s_fine = new() { RelTol = 1e-11, AbsTol = 1e-14, MaxSteps = 5_000_000, InitialStep = 0.005 };

    /// <summary>A system traced for a set time, landing on it, without its own exits.</summary>
    private struct Landed<T> : IScatteringSystem where T : struct, IScatteringSystem
    {
        public T Inner;
        public double Cap, Time;
        public readonly int Dimension => Inner.Dimension;
        public void Derivative(ReadOnlySpan<double> y, Span<double> dy) => Inner.Derivative(y, dy);
        public readonly ScatterFate Classify(ReadOnlySpan<double> y, out int body) { body = -1; return Time >= Cap ? ScatterFate.Undecided : ScatterFate.Running; }
        public double MaxStep(ReadOnlySpan<double> y) => Math.Min(Math.Min(0.25, Inner.MaxStep(y)), Math.Max(1e-12, Cap - Time));
        public void Observe(ReadOnlySpan<double> y, double h) => Time += h;
    }

    private static UserSystemScene Scene(string text, double time, double tol = 1e-10)
    {
        var s = UserSystemScene.Build(new FractalParameters { UserSysText = text, UserSysMaxTime = time, UserSysTolerance = tol, UserSysStepBudget = 5_000_000 });
        Assert.Null(s.Model.Error);
        return s;
    }

    private static ChaosTrace Run(UserSystemScene scene, double a, double b, int exponents, bool plane)
    {
        var chaos = new ChaosTrace().Want(exponents, plane);
        var s = new double[16];
        var o = scene.Trace(a, b, s, chaos);
        Assert.True(o.Valid && chaos.Time > 0);
        return chaos;
    }

    private static double Sum(ChaosTrace c) => Enumerable.Range(1, c.ExponentCount).Sum(c.Exponent);

    // ── Closed forms ────────────────────────────────────────────────────────────────────────────────

    /// <summary>x' = a x, y' = b y: every pair of directions grows by e^((a + b) t), and the launch plane (the whole
    /// state) by e^(max t). A shear x' = y has the gradient [1 T; 0 1], whose largest singular value is
    /// (T + √(T² + 4)) / 2.</summary>
    [Fact]
    public void LinearFlows_HaveTheirClosedForms()
    {
        const double T = 12;
        var saddle = Run(Scene("state x y\nx' = 0.7*x\ny' = -1.9*y\nclassify 0", T), 0.4, 0.3, 2, true);
        Assert.Equal(T, saddle.Time, 9);
        Assert.Equal(2, saddle.ExponentCount);
        Assert.Equal(0.7 - 1.9, Sum(saddle), 8);
        Assert.Equal(0.7, saddle.Values.FtlePlane, 8);
        Assert.Equal(0.7, saddle.Exponent(1), 1);          // the first vector turns into the growing direction: ln(share) / T
        var sink = Run(Scene("state x y\nx' = -0.5*x\ny' = -3*y\nclassify 0", T), 0.4, 0.3, 2, true);
        Assert.Equal(-0.5, sink.Values.FtlePlane, 8);      // everything shrinks: the largest growth is negative
        Assert.Equal(-3.5, Sum(sink), 1e-5);               // the orbit alone sets the steps (0.25 at the end): less digits here
        var shear = Run(Scene("state x y\nx' = y\ny' = 0\nclassify 0", T), 0.4, 0.3, 2, true);
        Assert.Equal(Math.Log((T + Math.Sqrt(T * T + 4)) / 2) / T, shear.Values.FtlePlane, 10);
        Assert.Equal(0, Sum(shear), 10);
        // The gradient's stretching does not depend on how the launch plane is scaled: x0 = 5 a, y0 = b.
        var scaled = Run(Scene("state x y a b\nx' = y\ny' = 0\na' = 0\nb' = 0\nlaunch a b\ninit x = 5*a\ninit y = b\nclassify 0", T), 0.4, 0.3, 4, true);
        Assert.Equal(4, scaled.ExponentCount);
        Assert.True(scaled.Values.FtlePlane < shear.Values.FtlePlane + 1e-9);   // a and b stay, so the launch moves less in proportion
    }

    /// <summary>A map: Arnold's cat x → 2x + y, y → x + y has eigenvalues φ² and φ⁻² and a symmetric matrix, so the
    /// launch plane grows by exactly φ² per iteration. One that folds a direction away has the exponent −∞ there.</summary>
    [Fact]
    public void Maps_HaveTheirClosedForms()
    {
        double phi2 = 2 * Math.Log((1 + Math.Sqrt(5)) / 2);
        var cat = Run(Scene("state x y\nx -> 2*x + y\ny -> x + y", 40), 0.1, 0.2, 2, true);
        Assert.Equal(40, cat.Time);
        Assert.Equal(phi2, cat.Values.FtlePlane, 12);
        Assert.Equal(0, Sum(cat), 12);
        Assert.Equal(phi2, cat.Exponent(1), 1);
        Assert.Equal(-phi2, cat.Exponent(2), 1);
        var fold = Run(Scene("state x y\nx -> 3*x\ny -> 3*x", 20), 0.1, 0.2, 2, true);
        Assert.Equal(double.NegativeInfinity, fold.Exponent(2));
        Assert.True(double.IsFinite(fold.Exponent(1)));
        Assert.Equal((20 * Math.Log(3) + 0.5 * Math.Log(2)) / 20, fold.Values.FtlePlane, 12);   // (1, 0) → 3^20 (1, 1)
    }

    // ── Liouville's formula and symplectic pairs ─────────────────────────────────────────────────────

    /// <summary>Lorenz's flow (Lorenz 1963) has the constant divergence −(σ + 1 + β), so its three exponents add up to
    /// it whatever the orbit does; one of them, along the flow, tends to 0; and the first is positive.</summary>
    [Fact]
    public void Lorenz_ExponentsAddUpToTheDivergence()
    {
        var scene = Scene("state x y z\nx' = 10*(y - x)\ny' = x*(28 - z) - y\nz' = x*y - 8/3*z\nlaunch x y\ninit z = 25", 400, 1e-9);
        var c = Run(scene, 1.5, 2.5, 3, false);
        _out.WriteLine($"T = {c.Time:F2}: {c.Exponent(1):F4} {c.Exponent(2):F4} {c.Exponent(3):F4}, sum {Sum(c):F9}");
        Assert.Equal(3, c.ExponentCount);
        Assert.Equal(-(10 + 1 + 8.0 / 3), Sum(c), 6);
        Assert.InRange(c.Exponent(1), 0.7, 1.1);
        Assert.InRange(c.Exponent(2), -0.03, 0.03);
    }

    /// <summary>A Hamiltonian flow keeps phase-space volume, and its exponents come in pairs ±λ. Regular orbit: all of
    /// them fall like ln T / T. Chaotic orbit (Hénon-Heiles at E = 1/6): one pair stays, one tends to 0.</summary>
    [Fact]
    public void HenonHeiles_ExponentsPair()
    {
        double[] At(double e, double y, double py, double time)
        {
            var sc = new HenonHeilesScene(e, HenonHeilesView.Section, HenonHeilesLaunch.Tangential, 0, time, 1e-11);
            var c = new ChaosTrace().Want(4, false);
            sc.Trace(y, py, new double[4], c);
            Assert.True(c.Time > time - 1);
            Assert.Equal(4, c.ExponentCount);
            return Enumerable.Range(1, 4).Select(c.Exponent).ToArray();
        }
        var regular = At(1.0 / 12, 0.1, 0.0, 4000);
        var chaotic = At(1.0 / 6, -0.1, 0.0, 4000);
        _out.WriteLine("regular " + string.Join(" ", regular.Select(v => v.ToString("F5"))) + "; chaotic " + string.Join(" ", chaotic.Select(v => v.ToString("F5"))));
        Assert.Equal(0, regular.Sum(), 6);
        Assert.Equal(0, chaotic.Sum(), 6);
        Assert.All(regular, v => Assert.InRange(v, -0.004, 0.004));
        Assert.InRange(chaotic[0], 0.03, 0.2);
        Assert.InRange(chaotic[0] + chaotic[3], -0.004, 0.004);
        Assert.InRange(chaotic[1], -0.004, 0.004);
        Assert.InRange(chaotic[2], -0.004, 0.004);
    }

    // ── Against real orbits ──────────────────────────────────────────────────────────────────────────

    /// <summary>The launch plane's stretching from orbits only: the launch and its neighbours in a and b, traced to the
    /// same time; the 2-column gradient by differences, over the launch's own 2-column gradient. Only the first
    /// <paramref name="counted"/> components are coordinates of the motion.</summary>
    private static double ByDifferences<T>(ILaunchMap launch, Func<double[], T> make, int n, int counted, double a, double b, double time, double h) where T : struct, IScatteringSystem
    {
        double[] Start(double x, double y) { var s = new double[20]; Assert.True(launch.Launch(x, y, s)); return s; }
        double[] End(double x, double y)
        {
            var s = Start(x, y);
            var sys = new Landed<T> { Inner = make(s), Cap = time };
            ScatteringIntegrator.Trace(ref sys, s.AsSpan(0, n), in s_fine);
            return s;
        }
        double[] Column(Func<double, double, double[]> f, bool first) => (first ? f(a + h, b) : f(a, b + h)).Zip(first ? f(a - h, b) : f(a, b - h), (p, q) => (p - q) / (2 * h)).Take(counted).ToArray();
        double Dot(double[] u, double[] v) => u.Zip(v, (p, q) => p * q).Sum();
        var (p0, p1, m0, m1) = (Column(Start, true), Column(Start, false), Column(End, true), Column(End, false));
        // Largest generalised eigenvalue of (MᵀM) x = λ (PᵀP) x.
        double pa = Dot(p0, p0), pb = Dot(p0, p1), pc = Dot(p1, p1), ma = Dot(m0, m0), mb = Dot(m0, m1), mc = Dot(m1, m1);
        double A = pa * pc - pb * pb, B = ma * pc + mc * pa - 2 * mb * pb, C = ma * mc - mb * mb;
        return 0.5 * Math.Log((B + Math.Sqrt(Math.Max(0, B * B - 4 * A * C))) / (2 * A)) / time;
    }

    private (double Got, double Want) Compare<T>(string name, ILaunchMap launch, TangentField field, TangentField? constants, Func<double[], T> make, int n, double a, double b, double time, int counted = 0)
        where T : struct, IScatteringSystem
    {
        var s = new double[20];
        Assert.True(launch.Launch(a, b, s), name);
        var chaos = new ChaosTrace().Want(1, true);
        chaos.Begin(field, s.AsSpan(0, n));
        if (constants != null)   // Magnetised Black Hole: the launch's own ℰ and ℓ
            for (int k = 0; k < constants.Model.ConstantVariables.Length; k++) chaos.SetConstant(constants.Model.ConstantVariables[k], s[n + k]);
        chaos.BeginPlane(launch, a, b, constants);
        var sys = new Landed<T> { Inner = make(s), Cap = time };
        ChaosIntegrator.Trace(ref sys, s.AsSpan(0, n), in s_fine, chaos);
        Assert.Equal(time, chaos.Time, 8);
        double want = ByDifferences(launch, make, n, counted > 0 ? counted : n, a, b, time, 1e-7);
        _out.WriteLine($"{name}: FTLE of the launch plane {chaos.Values.FtlePlane:F7}, by differences {want:F7}, of one vector {chaos.Values.Ftle:F7}");
        return (chaos.Values.FtlePlane, want);
    }

    [Fact]
    public void LaunchPlane_IsTheGradientOfRealOrbits_ForEveryFamily()
    {
        var got = new List<(string Name, double Got, double Want)>();
        void Add(string name, (double, double) r) => got.Add((name, r.Item1, r.Item2));
        var hh = new HenonHeilesScene(1.0 / 6, HenonHeilesView.Section, HenonHeilesLaunch.Tangential, 0, 200, 1e-8);
        Add("Henon-Heiles, section", Compare("Henon-Heiles, section", hh, hh.Tangent, null, _ => new HenonHeilesSystem(), 4, -0.1, 0.05, 40));
        var hx = new HenonHeilesScene(0.2, HenonHeilesView.Plane, HenonHeilesLaunch.Tangential, 0, 200, 1e-8);
        Add("Henon-Heiles, exits", Compare("Henon-Heiles, exits", hx, hx.Tangent, null, _ => new HenonHeilesSystem(), 4, 0.2, 0.1, 12));
        var tb = new ThreeBodyScene(0.3, ThreeBodyView.Fates, 3.1, ThreeBodyLaunch.Prograde, 0, 0.01, 10, 60, 1e-9, 50);
        Add("Three-Body", Compare("Three-Body", tb, tb.Tangent, null, _ => new ThreeBodySystem { Mu = 0.3 }, 4, -0.1, 0.35, 6));
        var sb = new SpinningBinaryScene(0.4, 0.7, 0.9, 20, 70, 5, 0.42, false, SpinningBinaryOutcomeMode.Fates, 2, 1000, 5, 1e-9);
        Add("Spinning Binary", Compare("Spinning Binary", sb, sb.Tangent, null, _ => sb.System(), 13, 1.1, 2.0, 60, counted: 12));   // not the orbit angle, a counter nothing reads
        foreach (var (view, a, b) in new[] { (MagnetisedBhView.Kick, 4.0, 1.2), (MagnetisedBhView.Meridional, 4.0, 2.0) })
        {
            var mb = new MagnetisedBhScene(view, 0.3, MagnetisedBhBranch.Plus, 1.5, 0.5, 40, 100, 200, 1e-9);
            var launchField = new TangentField(FamilyTangents.MagnetisedBhLaunch, ("b", mb.Field));
            Add("Magnetised BH, " + view, Compare("Magnetised BH, " + view, mb, mb.Tangent, launchField,
                s => new MagnetisedBhSystem { Energy = s[4], AngularMomentum = s[5], Field = mb.Field }, 4, a, b, 20));
        }
        var mm = new MixmasterScene(MixmasterView.Anisotropy, 8, 1.0 / 3, -1, 10, 10, 1e12, 1e-9);
        Add("Mixmaster", Compare("Mixmaster", mm, mm.Tangent, null, _ => new MixmasterSystem(), 6, 0.3, 0.2, 6));
        var ring = new BhRingScene(0.5, 20, 0.977, 3.75, 60, 800, 200000, 10, 1e-10);
        Add("Black Hole + Ring", Compare("Black Hole + Ring", ring, ring.Tangent, null, _ => ring.System(1e9), 5, 15, 0.01, 200, counted: 4));   // not λ, a function of the position
        var up = UserPotentialScene.Build(new FractalParameters { UserPotentialSource = "(x^2+y^2)/2 + x^2*y - y^3/3", UserPotentialEnergy = 0.15, UserPotentialRotating = false, UserPotentialMaxTime = 100 });
        foreach (var (name, x, y) in got) Assert.True(Math.Abs(x - y) <= 2e-6 + 1e-5 * Math.Abs(y), $"{name}: {x} against {y}");

        // The scenes' own traces measure the same thing through their exits and segments: they start the columns.
        var c = new ChaosTrace().Want(4, true);
        up.Trace(0.2, 0.1, new double[4], c);
        Assert.True(double.IsFinite(c.Values.FtlePlane) && c.Values.FtlePlane >= c.Values.Ftle - 0.2, $"{c.Values}");
        Assert.Equal(0, Sum(c), 6);
    }

    // ── Nothing else changes ─────────────────────────────────────────────────────────────────────────

    /// <summary>With the extra columns the outcome, the final state and #2149's three indicators are the same bits, and
    /// the first exponent is the FTLE.</summary>
    [Fact]
    public void Orbit_AndIndicators_AreTheSameBits()
    {
        foreach (var (name, trace, a0, a1, b0, b1) in S2149ChaosIndicatorTests.Scenes())
        {
            var rnd = new Random(11);
            int ran = 0, plane = 0, count = 0;
            for (int q = 0; q < 16; q++)
            {
                double a = a0 + (a1 - a0) * rnd.NextDouble(), b = b0 + (b1 - b0) * rnd.NextDouble();
                var one = new ChaosTrace(); var all = new ChaosTrace().Want(16, true);
                var plain = trace(a, b, one);
                var with = trace(a, b, all);
                Assert.Equal(plain.Outcome, with.Outcome);
                Assert.Equal(plain.Final.Select(BitConverter.DoubleToInt64Bits), with.Final.Select(BitConverter.DoubleToInt64Bits));
                Assert.Equal((one.Values.Megno, one.Values.Fli, one.Values.Ftle), (all.Values.Megno, all.Values.Fli, all.Values.Ftle));
                Assert.Equal(0, one.Values.ExponentCount);
                Assert.True(double.IsNaN(one.Values.FtlePlane));
                if (!(all.Time > 0)) continue;
                ran++;
                count = Math.Max(count, all.ExponentCount);
                Assert.Equal(all.Values.Ftle, all.Exponent(1));
                if (double.IsFinite(all.Values.FtlePlane)) plane++;
            }
            _out.WriteLine($"{name}: {ran} of 16 ran, {count} exponents, {plane} with a launch-plane FTLE");
            Assert.True(ran >= 4, name);
            // The black hole + ring's scene starts its own columns in the calculator, not in the test's trace.
            if (name != "Black Hole + Ring") Assert.True(plane >= ran - 1, $"{name}: {plane} of {ran}");
            int free = name switch
            {
                "Spinning Binary" => 12, "Mixmaster" => 5, "User Hamiltonian" => 0, "User System" or "User System map" => 2, _ => 4,
            };
            if (free > 0) Assert.Equal(free, count);
        }
    }
}
