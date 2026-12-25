// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1980 — the chaos early-out for User Equations (idea: pauldelbrot, fractalforums.org topic 5693).
//   • against direct iteration written out here in Cartesian form, the multiplier from the closed-form
//     derivative: which pixels stop, and that they colour as in set;
//   • the rule for where it may run (ChaosEarlyOutRule): Newton and Nova steps with a convergence test pass;
//     z^2 + c, sin, Magnet and an escape-type 'Bail if' are refused, and their frames do not change;
//   • a step that is not holomorphic counts |det J|;
//   • off by default; the snapshot, --param and the Command builder carry it; the editor says why it is
//     not used on an equation.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1980UserEquationChaosTests(ITestOutputHelper output)
{
    private const int W = 96, H = 64;
    private const string Converges = "abs(z - prev) < 0.000001";

    // c times the map x(P) → x(2P) on the elliptic curve y² = x³ − x, a Lattès map (J. Milnor, "On Lattès maps",
    // arXiv:math/0402147; the form is worked out from the curve's tangents here): at c = 1 no orbit settles.
    private const string Doubling = "c * (z*z + 1)^2 / (4*z*(z*z - 1))";

    private static UserEquationCalculator Calc(string eq, string? cond, double x, double y, double zoom, int cap, Action<FractalParameters>? set = null)
    {
        var p = new FractalParameters { UserEquationSource = eq, UserEquationBailoutCondition = cond };
        set?.Invoke(p);
        var c = new UserEquationCalculator(W, H)
        { CenterX = x, CenterY = y, Zoom = zoom, MaxIterations = cap, ColorMap = ColorPalette.BuiltIns[0], FractalParameters = p };
        c.Calculate(CancellationToken.None);
        Assert.True(c.IsCompiled, eq);
        Assert.Equal("", c.BailoutConditionError);
        return c;
    }

    private static void Same(UserEquationCalculator a, UserEquationCalculator b)
    {
        Assert.Equal(a.ColorBuffer, b.ColorBuffer);
        Assert.Equal(a.IterationBuffer, b.IterationBuffer);
        Assert.Equal(a.SmoothBuffer, b.SmoothBuffer);
        Assert.Equal(a.NormalXBuffer, b.NormalXBuffer);
    }

    // z ← c·D(z), D = (z² + 1)² / (4z(z² − 1)) seeded at z₀; D′ by the quotient rule. The step the pixel stops at:
    // converged (c), escaped (e) or chaotic (x), else the cap.
    private static (char How, int N) Direct(Complex c, Complex z, double r2, int cap, double log10)
    {
        double ln = 0, t = log10 * Math.Log(10);
        var prev = Complex.Zero;
        for (int n = 0; n < cap; n++)
        {
            if (z.Real * z.Real + z.Imaginary * z.Imaginary >= r2) return ('e', n);
            if (Complex.Abs(z - prev) < 1e-6) return ('c', n);
            if (ln > t) return ('x', n);
            Complex z2 = z * z, a = z2 + 1, u = a * a, v = 4 * z * (z2 - 1);
            var d = (4 * z * a * v - u * (12 * z2 - 4)) / (v * v);
            if (n > 0) ln += Math.Log(Complex.Abs(c * d));
            prev = z; z = c * u / v;
        }
        return ('-', cap);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]    // the 'Skip Jacobian' loop
    [InlineData(false, true)]    // the condition is the only stop test
    public void It_Stops_The_Pixels_Direct_Iteration_Stops(bool skip, bool replaces)
    {
        const int cap = 3000;
        void Set(FractalParameters p)
        {
            p.UserEquationSeed = "0.3 + 0.4*i"; p.UserEquationSkipJacobian = skip; p.UserEquationBailoutReplacesModulus = replaces;
            p.EscapeRadius = 1e4;
        }
        // c near 1: chaotic orbits, with |c| < 1 pulling some to attracting cycles.
        var off = Calc(Doubling, Converges, 0.9, 0.2, 2.2, cap, Set);
        var on = Calc(Doubling, Converges, 0.9, 0.2, 2.2, cap, p => { Set(p); p.ChaosEarlyOut = true; p.ChaosEarlyOutLog10 = 60; });
        Assert.Null(on.LastChaosSkip);
        double scale = 3.5 / W / 2.2;
        int total = 0, agree = 0, chaotic = 0;
        long chaoticSteps = 0;
        for (int y = 0; y < H; y += 3)
            for (int x = 0; x < W; x += 3)
            {
                var c = new Complex(0.9 + (x - W * 0.5) * scale, 0.2 + (y - H * 0.5) * scale);
                var (how, n) = Direct(c, new Complex(0.3, 0.4), replaces ? double.PositiveInfinity : 1e8, cap, 60);
                int i = y * W + x;
                total++;
                bool stopped = on.IterationBuffer[i] >= cap && on.ColorBuffer[i] == on.ColorMap.InSetColor;
                if (how == 'x') { chaotic++; chaoticSteps += n; }
                if (stopped == (how is 'x' or '-')) agree++;
            }
        var (pixels, saved) = on.LastChaosStops;
        output.WriteLine($"{agree}/{total} agree, {chaotic} chaotic; {pixels} pixels stopped, {saved} iterations saved; in set off {off.IterationBuffer.Count(n => n >= cap)}");
        Assert.True(chaotic > total / 10, $"precondition: {chaotic} of {total} chaotic");
        Assert.True(agree >= total * 0.97, $"{agree}/{total}");   // a chaotic orbit amplifies the last bit: the stop may fall on the other side
        Assert.InRange(pixels, W * H / 10, W * H);
        Assert.True(saved > pixels * cap / 2, $"{saved} iterations saved");
        // They stop where direct iteration does, not just at some point before the cap.
        double step = cap - (double)saved / pixels, direct = (double)chaoticSteps / chaotic;
        output.WriteLine($"stopped at step {step:F1} on average, direct iteration {direct:F1}");
        Assert.InRange(step, direct * 0.93, direct * 1.07);
    }

    [Fact]
    public void A_Critical_Starting_Point_Does_Not_Pin_The_Multiplier_To_Zero()
    {
        // Nova from z0 = 1: the step's derivative is exactly 0 there, so counting it would stop nothing.
        const string nova = "z - (z^3 - 1)/(3*z^2) + c";
        var step = SandboxExpression.Parse(nova);
        Assert.Equal(0.0, ChaosEarlyOutRule.Expansion(step, Complex.One, new Complex(0.2, 0.1), 0, step.NewDualEnv(), step.NewEnv()));
        var on = Calc(nova, Converges, -0.4, 0, 3, 400, p => { p.UserEquationSeed = "1"; p.ChaosEarlyOut = true; p.ChaosEarlyOutLog10 = 3; });
        Assert.Null(on.LastChaosSkip);
        output.WriteLine($"{on.LastChaosStops}");
        Assert.True(on.LastChaosStops.Pixels > 0);
    }

    [Fact]
    public void Off_Is_The_Default_And_Changes_Nothing()
    {
        Assert.False(new FractalParameters().ChaosEarlyOut);
        var off = Calc("z - (z^3 - 1)/(3*z^2) + c", Converges, -0.4, 0, 3, 400, p => p.UserEquationSeed = "1");
        Assert.Equal((0L, 0L), off.LastChaosStops);
        Assert.Null(off.LastChaosSkip);
        // On, a frame where nothing reaches the threshold is the same frame.
        var on = Calc("z - (z^3 - 1)/(3*z^2) + c", Converges, -0.4, 0, 3, 400, p => { p.UserEquationSeed = "1"; p.ChaosEarlyOut = true; p.ChaosEarlyOutLog10 = 300; });
        Assert.Null(on.LastChaosSkip);
        Assert.Equal(0, on.LastChaosStops.Pixels);
        Same(off, on);
    }

    [Theory]
    [InlineData("z*z + c", null, "Bail if")]
    [InlineData("z*z + c", Converges, "infinity")]
    [InlineData("z*z + c", "abs(z) > 10", "infinity")]
    [InlineData("sin(z) + c", "abs(im(z)) > 50", "infinity")]
    [InlineData("((z*z + c - 1)/(2*z + c - 2))^2", Converges, "infinity")]                        // Magnet 1
    [InlineData("z - (z^3 - 1)/(3*z^2) + c", "abs(z) > 10", "tests for escape")]
    [InlineData("z - (z^3 - 1)/(3*z^2) + 0.1*prev", Converges, "prev")]
    [InlineData("z - (z^3 - 1)/((3 + n)*z^2)", Converges, "iteration number")]
    [InlineData("z - (z^3 - 1)/(3*z^2) + c", "abs(z - prev) < 0.001 || iter > 50", "iteration number")]
    [InlineData("z - (z^3 - 1)/(3*z^2) + c", Converges, null)]                                     // Nova
    [InlineData("z - 1.5*(z^4 - 1)/(4*z^3)", Converges, null)]                                     // relaxed Newton
    [InlineData("z - (z^3 - 1)/(3*z^2) + c", "abs(z^3 - 1) < 0.0001", null)]
    [InlineData(Doubling, Converges, null)]
    public void It_Runs_Only_Where_Infinity_Does_Not_Attract(string eq, string? cond, string? why)
    {
        void Set(FractalParameters p) { p.UserEquationSeed = "c"; p.ChaosEarlyOut = true; p.ChaosEarlyOutLog10 = 10; }
        var on = Calc(eq, cond, 0.1, 0.1, 1, 300, Set);
        output.WriteLine($"{eq} / {cond}: {on.LastChaosSkip ?? "runs"}, {on.LastChaosStops.Pixels} stopped");
        if (why == null) { Assert.Null(on.LastChaosSkip); return; }
        Assert.Contains(why, on.LastChaosSkip);
        Assert.Equal((0L, 0L), on.LastChaosStops);
        Same(Calc(eq, cond, 0.1, 0.1, 1, 300, p => { Set(p); p.ChaosEarlyOut = false; }), on);
    }

    [Fact]
    public void Where_C_Decides_Whether_Infinity_Attracts_The_Whole_Frame_Counts()
    {
        void Set(FractalParameters p) { p.UserEquationSeed = "0.3 + 0.4*i"; p.ChaosEarlyOut = true; }
        Assert.Null(Calc(Doubling, Converges, 0, 0, 1, 50, Set).LastChaosSkip);                    // |c| < 4 throughout
        Assert.Contains("infinity", Calc(Doubling, Converges, 0, 0, 0.25, 50, Set).LastChaosSkip);   // |c| up to 8
    }

    [Fact]
    public void A_Step_That_Is_Not_Holomorphic_Counts_The_Area()
    {
        // The same map on conj(z): |det J| = |D′|², so the same pixels stop at the same threshold.
        const string conj = "c * (conj(z)*conj(z) + 1)^2 / (4*conj(z)*(conj(z)*conj(z) - 1))";
        void Set(FractalParameters p) { p.UserEquationSeed = "0.3 + 0.4*i"; p.ChaosEarlyOut = true; p.ChaosEarlyOutLog10 = 60; p.EscapeRadius = 1e4; }
        var c = Calc(conj, Converges, 0.95, 0, 8, 2000, Set);
        Assert.Null(c.LastChaosSkip);
        Assert.False(SandboxExpression.Parse(conj).IsHolomorphic);
        output.WriteLine($"conj: {c.LastChaosStops}");
        Assert.True(c.LastChaosStops.Pixels > W * H / 10);

        var z = new Complex(0.7, -0.35); var k = new Complex(0.9, 0.1);
        foreach (var (eq, exact) in new[] { ("z*z + c", 4 * 0.6125), ("conj(z)*conj(z) + c", 4 * 0.6125), ("re(z)*3 + i*im(z)*0.5", 1.5), ("re(z) + c", 0.0) })
        {
            var s = SandboxExpression.Parse(eq);
            Assert.Equal(exact, ChaosEarlyOutRule.Expansion(s, z, k, 1, null, s.NewEnv()), 5);
            if (s.IsHolomorphic) Assert.Equal(exact, ChaosEarlyOutRule.Expansion(s, z, k, 1, s.NewDualEnv(), s.NewEnv()), 12);
        }
    }

    [Fact]
    public void The_Snapshot_Param_And_Command_Builder_Carry_It()
    {
        const FractalType t = FractalType.UserEquation;
        Assert.Null(RegionFractalParams.Snapshot(t, new FractalParameters())?.ChaosEarlyOut);
        var p = new FractalParameters { ChaosEarlyOut = true, ChaosEarlyOutLog10 = 120 };
        var snap = RegionFractalParams.Snapshot(t, p)!;
        var q = new FractalParameters();
        System.Text.Json.JsonSerializer.Deserialize<RegionFractalParams>(System.Text.Json.JsonSerializer.Serialize(snap))!.ApplyTo(q);
        Assert.True(q.ChaosEarlyOut);
        Assert.Equal(120, q.ChaosEarlyOutLog10);

        var cmd = new FracturingFog.Cli.BatchCommandSnapshot { Fractal = t, Parameters = p, FamilyParams = snap.ToKeyValues() };
        Assert.Contains("ChaosEarlyOut=", FracturingFog.Cli.BatchCommandBuilder.Build(cmd));
        var overlay = RegionFractalParams.FromKeyValues(cmd.FamilyParams, t, out var error);
        Assert.True(overlay != null, error);
        var fresh = new FractalParameters();
        overlay!.ApplyTo(fresh);
        Assert.True(fresh.ChaosEarlyOut);
        Assert.Equal(120, fresh.ChaosEarlyOutLog10);
    }
}
