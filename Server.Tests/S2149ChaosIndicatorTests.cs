// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// S2149ChaosIndicatorTests.cs (#2149) — the variational equations and the chaos indicators, checked
// against things they did not come from: the families' hand-written equations and finite differences of
// them, exact solutions, two orbits launched side by side, and the limits the MEGNO papers state.

using System;
using System.Linq;

using FracturingFog.Models;
using FracturingFog.Scattering;

using Xunit;

namespace FracturingFog.Server.Tests;

public class S2149ChaosIndicatorTests
{
    private readonly ITestOutputHelper _out;
    public S2149ChaosIndicatorTests(ITestOutputHelper output) => _out = output;

    private delegate void Rate(double[] y, double[] dy);

    private static Rate Of<T>(T sys) where T : struct, IScatteringSystem => (y, dy) => sys.Derivative(y, dy);

    /// <summary>Every built-in family: its tangent field, its hand-written rates and random states to try.</summary>
    private static (string Name, TangentField Field, (string, double)[] Launch, Rate Rate, Func<Random, double[]> State)[] Families()
    {
        double U(Random r, double a, double b) => a + (b - a) * r.NextDouble();
        var ring = new BhRingScene(0.5, 20, 0.977, 3.75, 60, 5000, 200000, 10, 1e-10);
        var bin = new SpinningBinaryScene(0.4, 0.7, 0.9, 20, 70, 6, 0.4, true, SpinningBinaryOutcomeMode.Fates, 2, 1000, 20, 1e-9);
        var binC = new SpinningBinaryScene(0.4, 0.7, 0.9, 20, 70, 6, 0.4, false, SpinningBinaryOutcomeMode.Fates, 2, 1000, 20, 1e-9);
        double[] Bin(Random r)
        {
            var s = new double[13];
            for (int k = 0; k < 3; k++) s[k] = U(r, 2, 6) * (r.Next(2) * 2 - 1);
            for (int k = 3; k < 12; k++) s[k] = U(r, -0.4, 0.4);
            s[12] = U(r, 0, 10);
            return s;
        }
        return new (string, TangentField, (string, double)[], Rate, Func<Random, double[]>)[]
        {
            ("Henon-Heiles", new TangentField(FamilyTangents.HenonHeiles), Array.Empty<(string, double)>(), Of(new HenonHeilesSystem()),
                r => new[] { U(r, -1, 1), U(r, -1, 1), U(r, -1, 1), U(r, -1, 1) }),
            ("Three-Body", new TangentField(FamilyTangents.ThreeBody, ("mu", 0.3)), Array.Empty<(string, double)>(), Of(new ThreeBodySystem { Mu = 0.3 }),
                r => new[] { U(r, -2, 2), U(r, 0.2, 2), U(r, -1, 1), U(r, -1, 1) }),
            ("Spinning Binary", bin.Tangent, Array.Empty<(string, double)>(), Of(bin.System()), Bin),
            ("Spinning Binary, conservative", binC.Tangent, Array.Empty<(string, double)>(), Of(binC.System()), Bin),
            ("Magnetised BH", new TangentField(FamilyTangents.MagnetisedBh, ("b", 0.3)), new[] { ("en", 1.4), ("l", -2.2) },
                Of(new MagnetisedBhSystem { Energy = 1.4, AngularMomentum = -2.2, Field = 0.3 }),
                r => new[] { U(r, 1.2, 8), U(r, 0.4, 2.7), U(r, -1, 1), U(r, -3, 3) }),
            ("Mixmaster", new TangentField(FamilyTangents.Mixmaster), Array.Empty<(string, double)>(), Of(new MixmasterSystem()),
                r => Enumerable.Range(0, 6).Select(_ => U(r, -1.5, 0.5)).ToArray()),
            ("Black Hole + Ring", ring.Tangent, Array.Empty<(string, double)>(), Of(ring.System(100)),
                r => new[] { U(r, 3, 30), U(r, -12, 12), U(r, -0.1, 0.1), U(r, -0.1, 0.1), U(r, -0.3, 0.1) }),
        };
    }

    private static double[] Eval(TangentField f, (string, double)[] launch, double[] y, double[] v)
    {
        var c = new ChaosTrace();
        c.Begin(f, y);
        foreach (var (name, value) in launch) c.SetConstant(f.Model.Index(name), value);
        var dv = new double[y.Length];
        c.Apply(y, v, dv);
        return dv;
    }

    /// <summary>Each built-in text is the family's own right-hand side, to rounding.</summary>
    [Fact]
    public void Texts_AreTheFamiliesEquations()
    {
        foreach (var (name, f, launch, rate, state) in Families())
        {
            var rnd = new Random(2149);
            var rates = f.Model.Rates;
            int n = f.Dimension;
            double worst = 0;
            for (int q = 0; q < 200; q++)
            {
                var y = state(rnd);
                var dy = new double[n];
                rate(y, dy);
                var vars = f.Variables(launch);
                for (int k = 0; k < n; k++) vars[f.Model.StateVariable[k]] = y[k];
                f.Model.Auxiliary?.Invoke(vars);
                double scale = dy.Take(n).Max(Math.Abs);
                for (int k = 0; k < rates.Count; k++)
                    worst = Math.Max(worst, Math.Abs(rates[k].Eval(vars) - dy[k]) / Math.Max(1e-300, scale));
            }
            _out.WriteLine($"{name}: worst {worst:E2} of the largest rate");
            Assert.True(worst < 1e-12, $"{name}: {worst:E3}");
        }
    }

    /// <summary>J(y) v against central differences of the hand-written equations (a carried λ follows the
    /// position, so its tangent is not one of the directions).</summary>
    [Fact]
    public void Tangents_AreFiniteDifferencesOfTheFamiliesEquations()
    {
        foreach (var (name, f, launch, rate, state) in Families())
        {
            var rnd = new Random(77);
            int n = f.Dimension;
            double worst = 0;
            bool ring = name == "Black Hole + Ring";
            for (int q = 0; q < 200; q++)
            {
                var y = state(rnd);
                var v = new double[n];
                for (int k = 0; k < n; k++) v[k] = f.Model.TangentVariable[k] < 0 ? 0 : 2 * rnd.NextDouble() - 1;
                var dv = Eval(f, launch, y, v);
                var move = (double[])v.Clone();
                if (ring)
                {
                    // λ along the move: its rate is ∇λ·u, so read ∇λ off the equations with u = the move.
                    var probe = new[] { y[0], y[1], v[0], v[1], y[4] };
                    var dp = new double[5];
                    rate(probe, dp);
                    move[4] = dp[4];
                }
                // Richardson: two step sizes cancel the h^2 term.
                double[] Diff(double h)
                {
                    var a = new double[n]; var b = new double[n]; var fa = new double[n]; var fb = new double[n];
                    for (int k = 0; k < n; k++) { a[k] = y[k] + h * move[k]; b[k] = y[k] - h * move[k]; }
                    rate(a, fa); rate(b, fb);
                    return fa.Zip(fb, (p, m) => (p - m) / (2 * h)).ToArray();
                }
                var d1 = Diff(2e-4); var d2 = Diff(1e-4);
                double scale = 0;
                for (int k = 0; k < n; k++) if (f.Model.TangentVariable[k] >= 0) scale = Math.Max(scale, Math.Abs(dv[k]));
                for (int k = 0; k < n; k++)
                {
                    if (f.Model.TangentVariable[k] < 0) { Assert.Equal(0.0, dv[k]); continue; }
                    double fd = (4 * d2[k] - d1[k]) / 3;
                    worst = Math.Max(worst, Math.Abs(fd - dv[k]) / Math.Max(1e-300, scale));
                }
            }
            _out.WriteLine($"{name}: worst {worst:E2}");
            Assert.True(worst < 1e-7, $"{name}: {worst:E3}");
        }
    }

    /// <summary>The ring's second derivatives satisfy the equation ν solves, ν_ρρ + ν_ρ/ρ + ν_zz = 0, and
    /// are the slopes of its gradient, near the ring too; on the axis they are those of the exact
    /// potential there, ν = −ℳ/√(b² + z²).</summary>
    [Fact]
    public void RingSecondDerivatives_SolveTheFieldEquation()
    {
        double worst = 0, slope = 0;
        const double b = 19, m = 0.7;
        foreach (double z in new[] { 0.0, 1, -7, 300 })
        {
            FamilyTangents.RingField(1e-6, z, m, b, out _, out _, out _, out double rr, out double rz, out double zz);
            double s2 = b * b + z * z, exact = m * (1 - 3 * z * z / s2) / (s2 * Math.Sqrt(s2));
            Assert.Equal(1.0, zz / exact, 9);
            Assert.Equal(-0.5, rr / exact, 9);              // ν_ρ/ρ = ν_ρρ on the axis
            Assert.True(Math.Abs(rz / exact) < 1e-6);
        }
        foreach (double rho in new[] { 0.5, 1.1, 5, 18, 18.9, 19.1, 40, 900 })
            foreach (double z in new[] { 0.0, 0.05, 1, -7, 300 })
            {
                FamilyTangents.RingField(rho, z, m, b, out double p0, out double p1, out double p2, out double rr, out double rz, out double zz);
                double n0 = 0, n1 = 0, n2 = 0;
                WeylBhRing.AddRing(rho, z, ref n0, ref n1, ref n2, m, b);
                double grad = Math.Sqrt(n1 * n1 + n2 * n2);
                Assert.Equal(1.0, p0 / n0, 11);   // the AGM of the plain equations stops at ~1e-12
                Assert.True(Math.Abs(p1 - n1) < 1e-10 * grad && Math.Abs(p2 - n2) < 1e-10 * grad, $"({rho}, {z}) gradient");
                (double R, double Z) Grad(double p, double q) { double n = 0, r = 0, s = 0; WeylBhRing.AddRing(p, q, ref n, ref r, ref s, m, b); return (r, s); }
                double size = Math.Abs(rr) + Math.Abs(rz) + Math.Abs(zz);
                worst = Math.Max(worst, Math.Abs(rr + Grad(rho, z).R / rho + zz) / size);
                double h = 1e-3 * Math.Max(rho, Math.Abs(rho - b) + Math.Abs(z)) * Math.Min(1, rho);
                h = Math.Min(h, 0.01 * (Math.Abs(rho - b) + Math.Abs(z)));
                double Sl(Func<double, double> g) => (8 * (g(h) - g(-h)) - (g(2 * h) - g(-2 * h))) / (12 * h);
                double e = Math.Max(Math.Abs(Sl(t => Grad(rho, z + t).Z) - zz), Math.Abs(Sl(t => Grad(rho, z + t).R) - rz)) / size;
                slope = Math.Max(slope, e);
            }
        _out.WriteLine($"field equation {worst:E2}, slopes {slope:E2}");
        Assert.True(worst < 1e-7, $"{worst:E3}");
        Assert.True(slope < 1e-5, $"{slope:E3}");
    }

    // ── Exact solutions ─────────────────────────────────────────────────────────────────────────────

    /// <summary>A linear system x' = A x given as two rows.</summary>
    private struct Linear : IScatteringSystem
    {
        public double A, B, C, D, Cap, Time;
        public readonly int Dimension => 2;
        public readonly void Derivative(ReadOnlySpan<double> y, Span<double> dy) { dy[0] = A * y[0] + B * y[1]; dy[1] = C * y[0] + D * y[1]; }
        public readonly ScatterFate Classify(ReadOnlySpan<double> y, out int body) { body = -1; return Time >= Cap ? ScatterFate.Undecided : ScatterFate.Running; }
        public readonly double MaxStep(ReadOnlySpan<double> y) => Math.Min(0.05, Math.Max(1e-12, Cap - Time));
        public void Observe(ReadOnlySpan<double> y, double h) => Time += h;
    }

    private static ChaosTrace RunLinear(double a, double b, double c, double d, double time, double[] seed, double[]? y0 = null)
    {
        var sys = ParseSystem($"state x p\nparam a1 = {a:R}\nparam a2 = {b:R}\nparam a3 = {c:R}\nparam a4 = {d:R}\nx' = a1*x + a2*p\np' = a3*x + a4*p");
        var f = new TangentField(TangentModel.Of(sys), sys, new[] { a, b, c, d });
        var y = y0 ?? new[] { 0.3, 0.2 };
        var chaos = new ChaosTrace();
        chaos.Begin(f, y, seed);
        var lin = new Linear { A = a, B = b, C = c, D = d, Cap = time };
        ChaosIntegrator.Trace(ref lin, y, new ScatterSettings { RelTol = 1e-11, AbsTol = 1e-14, MaxSteps = 10_000_000, InitialStep = 0.01 }, chaos);
        Assert.Equal(time, chaos.Time, 9);
        return chaos;
    }

    private static RealSystem ParseSystem(string text)
        => RealSystem.TryParse(text, out var s, out var e) ? s! : throw new InvalidOperationException(e);

    /// <summary>A free particle (x' = p, p' = 0) from v = (0, 1): |v| = √(1 + t²), so
    /// Y(T) = 2(1 − atan(T)/T) exactly, and its mean tends to 2, the value for linear growth.</summary>
    [Fact]
    public void FreeParticle_MatchesTheExactMegno()
    {
        foreach (double T in new[] { 1.0, 10.0, 200.0, 5000.0 })
        {
            var c = RunLinear(0, 1, 0, 0, T, new[] { 0.0, 1.0 });
            Assert.Equal(0.5 * Math.Log(1 + T * T), c.Log, 9);
            Assert.Equal(2 * (1 - Math.Atan(T) / T), c.RawMegno, 6);
            // Mean of Y: (2/T)(T − ∫ atan(s)/s ds); by Simpson on a log grid.
            double I = 0; const int N = 20000; double x0 = Math.Log(1e-9), x1 = Math.Log(T), dx = (x1 - x0) / N;
            for (int i = 0; i <= N; i++) I += Math.Atan(Math.Exp(x0 + i * dx)) * (i == 0 || i == N ? 1 : i % 2 == 1 ? 4 : 2);
            I *= dx / 3;
            Assert.Equal(2 * (1 - I / T), c.Values.Megno, 6);
        }
        Assert.InRange(RunLinear(0, 1, 0, 0, 5000, new[] { 0.0, 1.0 }).Values.Megno, 1.99, 2.0);
    }

    /// <summary>On the growing direction of a saddle |v| = e^{λt}: Y = λT, mean λT/2, FTLE = λ, FLI = λT; on
    /// the shrinking one the FLI stays 0 and the FTLE is −λ.</summary>
    [Fact]
    public void Saddle_GrowsAtItsExponent()
    {
        const double L = 0.7, T = 50;
        var c = RunLinear(L, 0, 0, -L, T, new[] { 1.0, 0.0 }, new[] { 0.0, 1.0 });
        Assert.Equal(L * T, c.RawMegno, 6);
        Assert.Equal(L * T / 2, c.Values.Megno, 6);
        Assert.Equal(L, c.Values.Ftle, 9);
        Assert.Equal(L * T, c.Values.Fli, 7);
        var s = RunLinear(L, 0, 0, -L, T, new[] { 0.0, 1.0 }, new[] { 0.0, 1.0 });
        Assert.Equal(-L, s.Values.Ftle, 9);
        Assert.Equal(0.0, s.Values.Fli);
    }

    /// <summary>A harmonic oscillator is isochronous: neighbours never separate, so MEGNO tends to 0, not 2
    /// (the papers' d &lt; 2 near stable periodic orbits).</summary>
    [Fact]
    public void Oscillator_HasNoGrowth()
    {
        var c = RunLinear(0, 1, -1, 0, 400, new[] { 0.6, 0.8 });
        Assert.InRange(c.Values.Megno, -0.02, 0.02);
        Assert.InRange(c.Values.Fli, 0.0, 1e-6);
    }

    private static UserSystemScene MapScene(string text, double iterations)
        => UserSystemScene.Build(new FractalParameters { UserSysText = text, UserSysMaxTime = iterations });

    /// <summary>Maps: the shear map's growth is linear (mean → 2); Arnold's cat map grows by
    /// ln((3 + √5)/2) per iteration, and Y(j) = λ(j + 1) once on the growing direction.</summary>
    [Fact]
    public void Maps_FollowTheRecursion()
    {
        Span<double> s = stackalloc double[4];
        var chaos = new ChaosTrace();
        var shear = MapScene("state x p\nx -> x + p\np -> p", 20000);
        shear.Trace(0.3, 0.2, s, chaos);
        Assert.InRange(chaos.Values.Megno, 1.98, 2.02);

        double lam = Math.Log((3 + Math.Sqrt(5)) / 2);
        var cat = MapScene("state x y\nx -> mod(2*x + y, 1)\ny -> mod(x + y, 1)", 400);
        var o = cat.Trace(0.1234, 0.7391, s, chaos);
        Assert.Equal(400, o.Steps);
        Assert.InRange(chaos.Values.Ftle, lam - 0.002, lam + 0.002);
        // From a general start L(j) = λj + c0, so Y(j) = λ(j + 1) + O(1/j) and its mean λ(j + 3)/2 + O(ln j / j).
        Assert.InRange(chaos.RawMegno, lam * 401 - 0.05, lam * 401 + 0.05);
        Assert.InRange(chaos.Values.Megno, lam * 403 / 2 - 0.5, lam * 403 / 2 + 0.5);
    }

    // ── Whole traces ────────────────────────────────────────────────────────────────────────────────

    internal delegate (double[] Final, string Outcome) Tracer(double a, double b, ChaosTrace? chaos);

    internal static (string Name, Tracer Trace, double A0, double A1, double B0, double B1)[] Scenes()
    {
        static (double[], string) Run<T>(int n, Func<double[], T> f) { var s = new double[16]; var o = f(s); return (s, o!.ToString() + "|" + System.Text.Json.JsonSerializer.Serialize(o)); }
        var hh = new HenonHeilesScene(0.2, HenonHeilesView.Section, HenonHeilesLaunch.Tangential, 0, 200, 1e-8);
        var tb = new ThreeBodyScene(0.3, ThreeBodyView.Fates, 3.1, ThreeBodyLaunch.Prograde, 0, 0.01, 10, 60, 1e-9, 50);
        var sb = new SpinningBinaryScene(0.4, 0.7, 0.9, 20, 70, 5, 0.42, false, SpinningBinaryOutcomeMode.Fates, 2, 1000, 5, 1e-9);
        var mb = new MagnetisedBhScene(MagnetisedBhView.Meridional, 0.3, MagnetisedBhBranch.Plus, 1.5, 0.5, 40, 100, 200, 1e-9);
        var mm = new MixmasterScene(MixmasterView.Anisotropy, 8, 1.0 / 3, -1, 10, 10, 1e12, 1e-9);
        var ring = new BhRingScene(0.5, 20, 0.977, 3.75, 60, 800, 200000, 10, 1e-10);
        var up = UserPotentialScene.Build(new FractalParameters { UserPotentialSource = "(x^2+y^2)/2 + x^2*y - y^3/3", UserPotentialEnergy = 0.18, UserPotentialRotating = true, UserPotentialMaxTime = 100 });
        var uh = UserHamiltonianScene.Build(new FractalParameters { UserHamMaxTime = 60, UserHamProjectEvery = 16 });
        var us = UserSystemScene.Build(new FractalParameters
        {
            UserSysText = "state x v\nparam k = 0.2\nparam F = 0.3\nx' = v\nv' = x - x^3 - k*v + F*cos(1.2*t)\nenergy = v^2/2 - x^2/2 + x^4/4\nexit if x > 1.9", UserSysMaxTime = 80,
        });
        var map = MapScene("state x p\nparam K = 1.1\np -> p + K*sin(x)\nx -> x + p + K*sin(x)\nexit if abs(p) > 9", 300);
        return new (string, Tracer, double, double, double, double)[]
        {
            ("Henon-Heiles", (a, b, c) => Run(4, s => hh.Trace(a, b, s, c)), -0.6, 0.8, -0.6, 0.6),
            ("Three-Body", (a, b, c) => Run(4, s => tb.Trace(a, b, s, c)), -2, 2, -2, 2),
            ("Spinning Binary", (a, b, c) => Run(13, s => sb.Trace(a, b, s, c)), 0, 3.1, 0, 3.1),
            ("Magnetised BH", (a, b, c) => Run(4, s => mb.Trace(a, b, s, c)), 1.5, 8, -6, 6),
            ("Mixmaster", (a, b, c) => Run(6, s => mm.Trace(a, b, s, c)), -1, 1, -1, 1),
            ("Black Hole + Ring", (a, b, c) => Run(5, s =>
            {
                if (!scene_Launch(ring, a, b, s)) return (-9, 0.0, 0);
                var sys = ring.System(ring.FateTime);
                c?.Begin(ring.Tangent, s);
                var set = ring.Settings;
                var o = ChaosIntegrator.Trace(ref sys, s, in set, c);
                return (sys.Gate, sys.Time, o.Steps);
            }), 6, 40, -0.05, 0.05),
            ("User Potential", (a, b, c) => Run(4, s => up.Trace(a, b, s, c)), -0.8, 0.8, -0.8, 0.8),
            ("User Hamiltonian", (a, b, c) => Run(8, s => uh.Trace(a, b, s, c)), -0.5, 0.5, -0.5, 0.5),
            ("User System", (a, b, c) => Run(3, s => us.Trace(a, b, s, c) with { Chaos = null }), -1.5, 1.5, -1, 1),
            ("User System map", (a, b, c) => Run(2, s => map.Trace(a, b, s, c) with { Chaos = null }), 0, 6, -2, 2),
        };
        static bool scene_Launch(BhRingScene r, double a, double b, double[] s) => r.LaunchState(a, b / r.VelocityScale * 60, s);
    }

    /// <summary>Carrying the tangent vector changes nothing about the orbit: the outcome (fate, time, steps,
    /// channels) and the final state are the same bits.</summary>
    [Fact]
    public void Outcomes_AreTheSameWithAndWithoutIndicators()
    {
        foreach (var (name, trace, a0, a1, b0, b1) in Scenes())
        {
            var rnd = new Random(9);
            int ran = 0; double fli = 0;
            for (int q = 0; q < 24; q++)
            {
                double a = a0 + (a1 - a0) * rnd.NextDouble(), b = b0 + (b1 - b0) * rnd.NextDouble();
                var chaos = new ChaosTrace();
                var plain = trace(a, b, null);
                var with = trace(a, b, chaos);
                Assert.Equal(plain.Outcome, with.Outcome);
                Assert.Equal(plain.Final.Select(BitConverter.DoubleToInt64Bits), with.Final.Select(BitConverter.DoubleToInt64Bits));
                if (chaos.Time > 0)
                {
                    ran++;
                    fli = Math.Max(fli, chaos.Values.Fli);
                    Assert.True(double.IsFinite(chaos.Values.Megno + chaos.Values.Fli + chaos.Values.Ftle), name);
                }
            }
            _out.WriteLine($"{name}: {ran} of 24 launches ran, largest FLI {fli:F2}");
            Assert.True(ran >= 6, $"{name}: only {ran} launches ran");
            Assert.True(fli > 0.5, $"{name}: FLI {fli}");
        }
    }

    // ── Known orbits (the issue's acceptance test) ──────────────────────────────────────────────────

    /// <summary>ln of the growth of a separation, measured with two orbits only: launch a second orbit
    /// 1e-7 away along <paramref name="seed"/>, and pull it back to that distance after every unit of time
    /// (Benettin et al. 1980's procedure). No derivative of the equations is used.</summary>
    private static (double Log, double[] AtTimes) TwoOrbits(double[] launch, double[] seed, int time, double tol)
    {
        const double d0 = 1e-7;
        var set = new ScatterSettings { RelTol = tol, AbsTol = tol * 1e-3, MaxSteps = 1_000_000, InitialStep = 0.02 };
        double norm = Math.Sqrt(seed.Sum(v => v * v));
        var a = (double[])launch.Clone();
        var b = launch.Zip(seed, (y, v) => y + d0 * v / norm).ToArray();
        double log = 0;
        var at = new double[time];
        for (int k = 0; k < time; k++)
        {
            var one = new Timed { Cap = 1 }; var two = new Timed { Cap = 1 };
            ScatteringIntegrator.Trace(ref one, a, in set);
            ScatteringIntegrator.Trace(ref two, b, in set);
            double d = Math.Sqrt(a.Zip(b, (p, q) => (q - p) * (q - p)).Sum());
            log += Math.Log(d / d0);
            at[k] = log;
            for (int i = 0; i < a.Length; i++) b[i] = a[i] + (b[i] - a[i]) * d0 / d;
        }
        return (log, at);
    }

    /// <summary>Hénon-Heiles for a set time, without the family's exits.</summary>
    private struct Timed : IScatteringSystem
    {
        public double Cap, Time;
        public readonly int Dimension => 4;
        public readonly void Derivative(ReadOnlySpan<double> y, Span<double> dy) => new HenonHeilesSystem().Derivative(y, dy);
        public readonly ScatterFate Classify(ReadOnlySpan<double> y, out int body) { body = -1; return Time >= Cap ? ScatterFate.Undecided : ScatterFate.Running; }
        public readonly double MaxStep(ReadOnlySpan<double> y) => Math.Min(0.25, Math.Max(1e-12, Cap - Time));
        public void Observe(ReadOnlySpan<double> y, double h) => Time += h;
    }

    private static readonly double[] s_seed = FamilyTangents.HenonHeiles.Seed;
    private static HenonHeilesScene Section(double e, double time, double tol = 1e-10)
        => new(e, HenonHeilesView.Section, HenonHeilesLaunch.Tangential, 0, time, tol);

    /// <summary>The indicators' logarithm is the one two real orbits show, on a regular and on a chaotic
    /// orbit, for as long as rounding lets the two computations follow the same orbit.</summary>
    [Fact]
    public void HenonHeiles_LogGrowth_IsTheTwoOrbitOne()
    {
        foreach (var (y, py) in new[] { (0.55, 0.0), (-0.016, 0.0) })
        {
            var scene = Section(0.125, 150, 1e-12);
            var s = new double[4];
            Assert.True(scene.LaunchState(y, py, s));
            var (log, at) = TwoOrbits(s, s_seed, 150, 1e-12);
            var chaos = new ChaosTrace();
            scene.Trace(y, py, s, chaos);
            _out.WriteLine($"y0 = {y}: tangent {chaos.Log:F5}, two orbits {log:F5}");
            Assert.InRange(chaos.Log, log - 0.002, log + 0.002);
        }
    }

    /// <summary>"Done when" of #2149: on a regular orbit the mean MEGNO tends to 2; on chaotic ones it
    /// grows linearly, at half the Lyapunov exponent (here the two-orbit one).</summary>
    [Fact]
    public void HenonHeiles_Megno_TellsRegularFromChaotic()
    {
        var s = new double[4];
        var chaos = new ChaosTrace();
        // Y = 2 − ln(1 + λt)²/(λt) + ... (Maffione, Giordano & Cincotta): from below, slowly.
        double last = double.MaxValue;
        foreach (double T in new[] { 500.0, 2000.0, 8000.0, 32000.0 })
        {
            Section(0.125, T).Trace(0.55, 0, s, chaos);
            double off = Math.Abs(chaos.Values.Megno - 2);
            _out.WriteLine($"regular, T = {T}: <Y> {chaos.Values.Megno:F4}, FLI {chaos.Values.Fli:F2}, FTLE {chaos.Values.Ftle:E2}");
            Assert.True(off < 0.55 * last, $"T = {T}: {off}");
            last = off;
        }
        Assert.True(last < 0.04, $"{last}");

        // Chaotic orbits computed two ways part after a while, so only averages can agree: eight launches at
        // E = 1/6, where almost every orbit is chaotic. (At E = 1/8 orbits stick to the islands for
        // thousands of time units and single exponents scatter by a factor of two, both ways alike.)
        const double E = 1.0 / 6 - 1e-9;
        const int launches = 8;
        var times = new[] { 2000.0, 4000.0, 8000.0 };
        var mean = new double[times.Length, launches];
        var ftle = new double[launches];
        var two = new double[launches];
        System.Threading.Tasks.Parallel.For(0, launches, i =>
        {
            double y = -0.016 + 0.001 * i;
            var z = new double[4];
            var c = new ChaosTrace();
            for (int k = 0; k < times.Length; k++) { Section(E, times[k]).Trace(y, 0, z, c); mean[k, i] = c.Values.Megno; ftle[i] = c.Values.Ftle; }
            Section(E, 1).LaunchState(y, 0, z);
            two[i] = TwoOrbits(z, s_seed, 8000, 1e-9).Log / 8000;
        });
        double lambda = two.Average();
        double Mean(int k) => Enumerable.Range(0, launches).Average(i => mean[k, i]);
        _out.WriteLine($"chaotic: <Y> {Mean(0):F1}, {Mean(1):F1}, {Mean(2):F1} at T = 2000, 4000, 8000; FTLE {ftle.Average():F4}, two-orbit exponent {lambda:F4}");
        Assert.InRange(ftle.Average() / lambda, 0.93, 1.07);
        Assert.InRange(Mean(2) / (lambda * 8000 / 2), 0.9, 1.1);
        Assert.InRange(Mean(1) / Mean(0), 1.8, 2.2);
        Assert.InRange(Mean(2) / Mean(1), 1.8, 2.2);
    }

    /// <summary>The tangent of a map against #1128's exact pair-map Jacobian [[a, 0], [b, d]]: with both
    /// orbits and their shared parameter as one real map, the vector after N steps is
    /// (a δs, b δs + d δc, δs). Its growth per step never exceeds #1128's FTLE, the largest over all
    /// directions (up to the constant δs part).</summary>
    [Fact]
    public void DualOrbitJacobian_PredictsTheTangentMap()
    {
        const string text = "state zx zy cx cy sx sy\nzx -> zx^2 - zy^2 + sx\nzy -> 2*zx*zy + sy\ncx -> cx^2 - cy^2 + sx\n" +
                            "cy -> 2*cx*cy + sy\nsx -> sx\nsy -> sy\nlaunch cx cy\nparam a = 0\nparam b = 0\ninit sx = a\ninit sy = b";
        const int N = 60;
        foreach (var (cx, cy, sx, sy) in new[] { (0.1, 0.05, -0.12, 0.6), (0.3, -0.2, -0.75, 0.05), (-0.4, 0.1, -1.0, 0.1) })
        {
            var scene = UserSystemScene.Build(new FractalParameters { UserSysText = text, UserSysMaxTime = N, UserSysP0 = sx, UserSysP1 = sy });
            Assert.Null(scene.Model.Error);
            var chaos = new ChaosTrace();
            Span<double> s = stackalloc double[8];
            Assert.Equal(N, scene.Trace(cx, cy, s, chaos).Steps);
            var j = DualOrbitEscapeCalculator.RunJacobian(cx, cy, sx, sy, N, 1e6);
            Assert.Equal(N, j.N);
            var v = scene.Tangent!.Model.Seed;
            double norm = Math.Sqrt(v.Sum(x => x * x));
            var dz = new System.Numerics.Complex(v[0], v[1]) / norm;
            var dc = new System.Numerics.Complex(v[2], v[3]) / norm;
            var ds = new System.Numerics.Complex(v[4], v[5]) / norm;
            var a = new System.Numerics.Complex(j.Ar, j.Ai) * Math.Exp(j.LogA);
            var b = new System.Numerics.Complex(j.Br, j.Bi) * Math.Exp(j.LogB);
            var d = new System.Numerics.Complex(j.Dr, j.Di) * Math.Exp(j.LogD);
            // z starts at 0, so the first step (2z = 0) forgets δz.
            double len = Math.Sqrt(Math.Pow((a * ds).Magnitude, 2) + Math.Pow((b * ds + d * dc).Magnitude, 2) + Math.Pow(ds.Magnitude, 2));
            _out.WriteLine($"tangent {chaos.Log:F9}, Jacobian {Math.Log(len):F9}, largest {j.LnSingularValues().LnSigma1:F5}");
            Assert.Equal(Math.Log(len), chaos.Log, 8);
            Assert.True(chaos.Log <= 0.5 * Math.Log(Math.Exp(2 * j.LnSingularValues().LnSigma1) + 1) + 1e-9);
        }
    }

    /// <summary>A Mixmaster tangent vector stays on the constraint, δH = 0, as the state does.</summary>
    [Fact]
    public void Mixmaster_TangentKeepsTheConstraint()
    {
        var scene = new MixmasterScene(MixmasterView.Anisotropy, 1000, 1.0 / 3, -1, 10, 7, 1e5, 1e-10);
        var s = new double[6];
        var chaos = new ChaosTrace();
        double worst = 0, slowest = double.MaxValue;
        foreach (var (x, y) in new[] { (0.2, 0.3), (-0.5, 0.1), (0.05, -0.6) })
        {
            var o = scene.Trace(x, y, s, chaos);
            var v = chaos.Vector;
            double k = Math.Sqrt(s[3] * s[3] + s[4] * s[4] + s[5] * s[5]);
            double size = k * Math.Sqrt(v[3] * v[3] + v[4] * v[4] + v[5] * v[5]) + k * k * Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
            double off = Math.Abs(FamilyTangents.MixmasterConstraintChange(s, v)) / size;
            _out.WriteLine($"({x}, {y}): {o.Steps} steps, velocity {k:E2}, dH {off:E2}, FLI {chaos.Values.Fli:F2}, <Y> {chaos.Values.Megno:F2}");
            worst = Math.Max(worst, off);
            slowest = Math.Min(slowest, k);
        }
        Assert.True(worst < 1e-6, $"{worst:E3}");
        Assert.True(slowest < 0.1, $"the launches bounce: {slowest:E3}");
    }
}
