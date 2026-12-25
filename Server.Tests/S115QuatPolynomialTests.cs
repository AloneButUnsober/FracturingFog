// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #115 — User Bulb, quaternion mode, DE mode Analytic: the exact distance of a polynomial map.
//
// The derivative is checked against differences of the map itself, the distance against the set (a
// step must not pass a point of it, which is what a distance estimate promises) and the GPU against the
// CPU. Where the estimate would be wrong the numerical Jacobian has to stay, so the refusals are
// tested as well as the maps taken.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using FracturingFog.Calculators;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering.Lighting;
using ILGPU;
using ILGPU.Runtime;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S115QuatPolynomialTests(ITestOutputHelper output)
{
    private static readonly string[] s_names = ["a", "t"];
    private static readonly double[] s_values = [0.7, 0.25];
    private static readonly Quat s_julia = new(-0.1, 0.45, 0.3, 0.1);

    private static UserBulbQuatPolynomial? Map(string source, out string? why)
        => UserBulbQuatPolynomial.TryCreate(SandboxBulbExpression.Parse(source, s_names), out why);

    private static Func<Quat, Quat, Quat> Plain(string source)
    {
        var e = SandboxBulbExpression.Parse(source, s_names);
        var env = new SbxVal3[e.EnvSize];
        return (z, c) => e.EvalStepQuat(z, c, 0, env, s_values);
    }

    private static Quat Some(Random r, double size = 1.5)
        => new((2 * r.NextDouble() - 1) * size, (2 * r.NextDouble() - 1) * size, (2 * r.NextDouble() - 1) * size, (2 * r.NextDouble() - 1) * size);

    // ── The derivative ───────────────────────────────────────────────────────

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(32)]
    public void A_Power_And_Its_Derivative_In_Any_Direction(int n)
    {
        var r = new Random(n + 1);
        for (int k = 0; k < 200; k++)
        {
            Quat q = Some(r, 0.6), dq = Some(r, 1);
            if (k == 0) q = new Quat(0.5, 0, 0, 0);          // on the real axis: no direction for the vector part
            if (k == 1) q = default;
            Quat Power(Quat of) { var v = Quat.Identity; for (int i = 0; i < n; i++) v *= of; return v; }
            var jet = QuatPowerJet.Of(q, n);
            Assert.True((jet.Value(q) - Power(q)).Length < 1e-12);
            const double h = 1e-5;
            var slope = (Power(q + h * dq) - Power(q - h * dq)) * (1 / (2 * h));
            double off = (jet.Derivative(q, dq) - slope).Length;
            Assert.True(off < 1e-6 * (1 + slope.Length), $"n {n}, point {k}: off by {off:E1}");
        }
    }

    public static TheoryData<string> Taken() =>
    [
        "z^3 + c", "z*z*z*z + c", "z^2 + 0.4*z + c", "z*z - a*z + c", "c*z*z + z", "z^2*c - z", "qmul(qmul(z, qvec(0.6, 0, 0, 0.8)), z) + c",
        "qmul(z, c) + qmul(c, z^2)", "qconj(z)^2 + c", "qconj(z*c)*z^2", "-(z^2) - (-c)", "qpow(z, 3)/2 + c", "pow(z, 5) + c", "(z^2)^2 + c",
        "(z + c)^3", "z^3 + norm(z)*z + c", "z^2 + vec(z.y, a, z.w) + c", "qvec(z.x*z.w, z.y^2, z.x - z.z, 3*z.w^2 - norm(c)) + z^2",
        "let u = z*z in let v = u*c in u*v - u + 1 + t*c", "(let u = z*z in u*c) + (let u = c*c in u*z)", "let u = z in (let u = u*c in u*u) + u", "z^2*z + 0.5 + c", "z^0 + z^1 + z^2 + c", "norm(z - c)*z + z^2/a",
    ];

    [Theory]
    [MemberData(nameof(Taken))]
    public void The_Derivative_Is_The_Maps_Own(string source)
    {
        var map = Map(source, out string? why);
        Assert.True(map is not null, why);
        var plain = Plain(source);
        var r = new Random(5);
        for (int k = 0; k < 100; k++)
        {
            Quat z = Some(r), c = Some(r), dx = Some(r, 1), dy = Some(r, 1), dz = Some(r, 1);
            double dc = k % 2;
            Quat next = z, ex = dx, ey = dy, ez = dz;
            map!.Step(ref next, ref ex, ref ey, ref ez, c, dc, s_values);
            var v = plain(z, c);
            Assert.True((next - v).Length <= 1e-12 * (1 + v.Length), $"value off by {(next - v).Length:E1}");
            const double h = 1e-5;
            void Same(Quat got, Quat d, Quat axis)
            {
                var slope = (plain(z + h * d, c + h * dc * axis) - plain(z - h * d, c - h * dc * axis)) * (1 / (2 * h));
                Assert.True((got - slope).Length < 1e-6 * (1 + slope.Length), $"point {k}: derivative {got.Length:G5}, difference {slope.Length:G5}, off by {(got - slope).Length:E1}");
            }
            Same(ex, dx, new Quat(0, 1, 0, 0));
            Same(ey, dy, new Quat(0, 0, 1, 0));
            Same(ez, dz, new Quat(0, 0, 0, 1));
        }
    }

    [Theory]
    [InlineData("z^2.5 + c", "whole number")]
    [InlineData("z^a + c", "whole number")]
    [InlineData("z^(-1) + c", "whole number")]
    [InlineData("z^33 + c", "whole number")]
    [InlineData("abs(z)^2 + c", "'abs'")]
    [InlineData("qinv(z) + c", "'qinv'")]
    [InlineData("z/norm(z) + c", "a division")]
    [InlineData("z^2 + n*c", "iteration number")]
    [InlineData("z.x > 0 ? z^2 + c : z^3 + c", "a condition")]
    [InlineData("vec(z.x, z.y, z.z)^2 + c", "triplex")]
    [InlineData("vec(z.x, z.y, z.z)*z + c", "a vector")]
    public void What_Is_No_Polynomial_Is_Named(string source, string reason)
    {
        Assert.Null(Map(source, out string? why));
        Assert.Contains(reason, why);
    }

    // ── The distance ─────────────────────────────────────────────────────────

    public static TheoryData<string, bool, int> Drawn() => new()
    {
        { "z^3 + c", true, 3 }, { "z^3 - 0.75*z + c", false, 3 }, { "z^4 + c", true, 4 }, { "qmul(qmul(z, qvec(0.6, 0, 0, 0.8)), z) + c", true, 2 },
        { "z*z + qvec(0.3, 0, 0.2, 0.5)*z + c", true, 2 }, { "qconj(z)^2 + c", false, 2 }, { "1.3*z^2 + c", true, 2 }, { "c*z*z + z", true, 2 },
    };

    /// <summary>The promise: from a point outside, nothing of the set is nearer. Rays are marched with
    /// full steps, and the way of each step is searched for points still bounded after 60 iterations.</summary>
    [Theory]
    [MemberData(nameof(Drawn))]
    public void No_Step_Passes_The_Set(string source, bool julia, int degree)
    {
        const double Bailout = 8, Slice = 0.1;
        var map = Map(source, out _)!;
        var plain = Plain(source);
        Assert.True(map.TryEscape(s_values, julia ? s_julia : null, 2.3, Bailout, out var escape));
        Assert.Equal(degree, escape.Degree);
        bool Bounded(double x, double y, double z)
        {
            var at = new Quat(Slice, x, y, z);
            Quat q = julia ? at : default, c = julia ? s_julia : at;
            for (int i = 0; i < 60; i++) { q = plain(q, c); if (!(q.LengthSquared <= Bailout * Bailout)) return false; }
            return true;
        }
        int hits = 0, inside = 0, passed = 0, steps = 0;
        var r = new Random(11);
        for (int k = 0; k < 60; k++)
        {
            double u = 2 * r.NextDouble() - 1, a = 2 * Math.PI * r.NextDouble(), s = Math.Sqrt(1 - u * u);
            double ox = 2.2 * s * Math.Cos(a), oy = 2.2 * s * Math.Sin(a), oz = 2.2 * u;
            double tx = 0.8 * (r.NextDouble() - 0.5), ty = 0.8 * (r.NextDouble() - 0.5), tz = 0.8 * (r.NextDouble() - 0.5);
            double len = Math.Sqrt((tx - ox) * (tx - ox) + (ty - oy) * (ty - oy) + (tz - oz) * (tz - oz));
            double dx = (tx - ox) / len, dy = (ty - oy) / len, dz = (tz - oz) / len;
            for (double t = 0; t < 4.4 && steps < 40_000;)
            {
                double d = map.Distance(escape, Slice, ox + dx * t, oy + dy * t, oz + dz * t, 8, Bailout, 0, julia, s_julia, s_values);
                steps++;
                if (d < 1e-3) { hits++; if (Bounded(ox + dx * (t + 0.02), oy + dy * (t + 0.02), oz + dz * (t + 0.02))) inside++; break; }
                for (int j = 1; j <= 8; j++)
                    if (Bounded(ox + dx * (t + d * j / 9), oy + dy * (t + d * j / 9), oz + dz * (t + d * j / 9))) { passed++; break; }
                t += d;
            }
        }
        output.WriteLine($"{source}: {hits} hits, {inside} with the set 0.02 behind, {steps / 60.0:F0} steps a ray, level {escape.Level:F2}");
        Assert.True(hits > 5, "precondition: rays that end on a surface");
        Assert.Equal(0, passed);
    }

    /// <summary>Far out the estimate's leading term is known: z^n has the potential ln|z|, and the
    /// distance to a ball of radius 1 is then a third to a whole of |z|·ln|z|.</summary>
    [Fact]
    public void A_Ball_Has_The_Distance_Of_A_Ball()
    {
        // z³ without a constant: the set is the unit ball.
        var map = Map("z^3 + 0*c", out _)!;
        Assert.True(map.TryEscape(s_values, default(Quat), 0, 8, out var escape));
        Assert.Equal(0.0, escape.Gain, 9);
        foreach (double r in new[] { 1.001, 1.05, 1.5, 3.0 })
        {
            double d = map.Distance(escape, 0, 0, r, 0, 20, 8, 0, true, default, s_values);
            // The Frobenius norm of three columns that each grow by 3^n·r^(3^n − 1): √3 times one of them, no less.
            Assert.InRange(d, 0.2 * (r - 1), r - 1);
        }
        Assert.Equal(0.0, map.Distance(escape, 0, 0, 0.9, 0, 20, 8, 0, true, default, s_values));
        Assert.Equal(0.0, map.Distance(escape, 0, 0, 0, 0, 20, 8, 0, true, default, s_values));
    }

    [Fact]
    public void The_Skin_Is_Added_And_Only_That()
    {
        var map = Map("z^3 + c", out _)!;
        Assert.True(map.TryEscape(s_values, s_julia, 0, 8, out var escape));
        double At(double x, double skin) => map.Distance(escape, 0.1, x, 0.2, 0.1, 10, 8, skin, true, s_julia, s_values);
        Assert.Equal(At(1.6, 0) + 0.01, At(1.6, 0.01), 12);
        // Through the surface the value still falls, so a normal can be taken there.
        double edge = 1.6;
        while (At(edge, 0) > 0) edge -= 1e-4;
        Assert.True(At(edge, 0.01) > 0);
        Assert.True(At(edge - 2e-4, 0.01) < At(edge, 0.01));
    }

    /// <summary>Maps whose orbits do not leave as a·|z|^n in every direction: the estimate would be wrong.</summary>
    [Theory]
    [InlineData("z + c", true, 8)]                       // grows by adding
    [InlineData("3*z + c", true, 8)]                     // leaves, but |z| grows by a factor, not a power
    [InlineData("z*z - z*z + z + c", true, 8)]           // the leading terms cancel
    [InlineData("c*z*z + 0.2", false, 8)]                // the leading factor is the point
    [InlineData("c*z*z + z", false, 8)]
    [InlineData("z*z + 0.3*c*z*z + c", false, 60)]       // partly the point: 0.3 to 1.7 times z²
    [InlineData("z*z - norm(z)", true, 8)]               // vanishes for a real z
    [InlineData("z*z + c", false, 2)]                    // |c| up to 2.3: a point past 2 can come back
    [InlineData("0.05*z^3 + c", true, 4)]                // points out to 4.6 stay
    [InlineData("qvec(z.x^2, z.y^2, z.z^2, z.w^3) + c", true, 8)]   // degree 3 in one direction, 2 in the others
    public void The_Estimate_Is_Refused_Where_It_Would_Be_Wrong(string source, bool julia, double bailout)
    {
        var map = Map(source, out string? why);
        Assert.True(map is not null, why);
        Assert.False(map!.TryEscape(s_values, julia ? s_julia : null, 2.3, bailout, out _));
    }

    /// <summary>A slider can take the leading term away; the same compiled map then has no estimate.</summary>
    [Fact]
    public void The_Sliders_Decide_At_The_Time()
    {
        var map = Map("a*z^3 + z^2 + c", out _)!;
        Assert.True(map.TryEscape([1.0, 0], s_julia, 0, 8, out var cubic));
        Assert.True(map.TryEscape([0.0, 0], s_julia, 0, 8, out var square));
        Assert.Equal((3, 2), (cubic.Degree, square.Degree));
        Assert.False(map.TryEscape([double.NaN, 0], s_julia, 0, 8, out _));
    }

    /// <summary>The leading term is ten times weaker in some directions: the potential must be the
    /// lowest one, wherever the 48 directions tried happen to lie.</summary>
    [Fact]
    public void The_Weakest_Direction_Sets_The_Gain()
    {
        // |next z| is √((w² + x²)² + 0.01·(y² + z²)²): on the unit sphere least near w = x = 0.
        var map = Map("qvec(0.1*z.y*z.y + 0.1*z.z*z.z, 0, 0, z.w*z.w + z.x*z.x)", out _)!;
        Assert.True(map.TryEscape(s_values, default(Quat), 0, 200, out var escape));
        double least = double.PositiveInfinity;
        for (int i = 0; i <= 10_000; i++) { double u = i / 10_000.0; least = Math.Min(least, Math.Sqrt((1 - u) * (1 - u) + 0.01 * u * u)); }
        Assert.Equal(Math.Log(least), escape.Gain, 3);
    }

    // ── In the calculator ────────────────────────────────────────────────────

    private static FractalParameters Bulb(string source, bool julia, UserBulbDEModeKind mode, bool gpu = false, params string[] chain)
    {
        var p = new FractalParameters
        {
            UserBulbSource = source, UserBulbAxisMode = UserBulbAxisModeKind.Quat, UserBulbCompiler = UserBulbCompilerKind.Sandbox,
            UserBulbBackend = gpu ? UserBulbBackendKind.GPU : UserBulbBackendKind.CPU, UserBulbDEMode = mode,
            UserBulbIterations = 8, UserBulbBailout = 8, UserBulbMaxSteps = 96, UserBulbQuatSliceW = 0.1, UserBulbTemporalReuse = false,
            UserBulbJuliaMode = julia, UserBulbJuliaCW = s_julia.W, UserBulbJuliaCX = s_julia.X, UserBulbJuliaCY = s_julia.Y, UserBulbJuliaCZ = s_julia.Z,
            Lighting = LightingFxData.CreateDefault(),
        };
        p.UserBulbParams.Add(new UserBulbParam { Name = "a", Value = 0.7 });
        for (int i = 0; i < chain.Length; i++) p.UserBulbChain.Add(new UserBulbChainStep { OutputName = "s" + i, Source = chain[i] });
        return p;
    }

    private static UserBulbCalculator Compiled(FractalParameters p, int w = 64, int h = 48)
    {
        var calc = new UserBulbCalculator(w, h) { FractalParameters = p, ColorMap = ColorPalette.BuiltIns[39] };
        calc.Compile(p.UserBulbSource!);
        Assert.True(string.IsNullOrEmpty(calc.LastError), calc.LastError);
        return calc;
    }

    [Fact]
    public void The_Badge_Names_The_Degree_And_Follows_The_Settings()
    {
        var calc = Compiled(Bulb("c*z*z + z", julia: true, UserBulbDEModeKind.Auto));
        Assert.Equal(new AnalyticDEPattern(AnalyticDEKind.QuatPolynomial, 2), calc.AnalyticPattern);
        calc.FractalParameters.UserBulbJuliaMode = false;      // the leading factor is the point now
        Assert.Equal(AnalyticDEKind.None, calc.AnalyticPattern.Kind);
        Assert.Equal(AnalyticDEKind.Square, Compiled(Bulb("z*z + c", true, UserBulbDEModeKind.Auto)).AnalyticPattern.Kind);
        Assert.Equal(AnalyticDEKind.None, Compiled(Bulb("z^3/(1 + norm(z)) + c", true, UserBulbDEModeKind.Auto)).AnalyticPattern.Kind);
        // A vector map after a quaternion one keeps nothing of it.
        calc.FractalParameters.UserBulbJuliaMode = true;
        calc.FractalParameters.UserBulbAxisMode = UserBulbAxisModeKind.Vec3;
        calc.Compile("sin(z) + c");
        Assert.Equal(AnalyticDEKind.None, calc.AnalyticPattern.Kind);
    }

    /// <summary>Only DE mode Analytic asks for it: Auto and Numerical draw what they did.</summary>
    [Fact]
    public void Auto_And_Numerical_Keep_The_Numerical_Jacobian()
    {
        double At(UserBulbDEModeKind mode) => Compiled(Bulb("z^3 + c", true, mode)).SampleDE(1.4, 0.3, 0.2);
        Assert.Equal(At(UserBulbDEModeKind.Numerical), At(UserBulbDEModeKind.Auto));
        Assert.NotEqual(At(UserBulbDEModeKind.Numerical), At(UserBulbDEModeKind.Analytic));
        // What it cannot take falls back to the same.
        double Fold(UserBulbDEModeKind mode) => Compiled(Bulb("z^3/(1 + norm(z)) + c", true, mode)).SampleDE(1.4, 0.3, 0.2);
        Assert.Equal(Fold(UserBulbDEModeKind.Numerical), Fold(UserBulbDEModeKind.Analytic));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Points_Mesh_And_Map_Agree(bool julia)
    {
        var p = Bulb("z^3 - a*z + c", julia, UserBulbDEModeKind.Analytic);
        var calc = Compiled(p);
        var mesh = calc.MakeExportSampler(8, 8)!;
        var map = UserBulbQuatPolynomial.TryCreate(SandboxBulbExpression.Parse(p.UserBulbSource!, s_names), out _)!;
        double[] values = [0.7, p.UserBulbTime];
        double reach = Math.Sqrt(p.UserBulbCullRadius * p.UserBulbCullRadius + 0.01);
        Assert.True(map.TryEscape(values, julia ? s_julia : null, reach, 8, out var escape));
        int outside = 0;
        for (int i = 0; i < 40; i++)
        {
            double x = 0.05 * i, y = 0.3, z = -0.2, want = map.Distance(escape, 0.1, x, y, z, 8, 8, 0, julia, s_julia, values);
            Assert.Equal(want, mesh(x, y, z));
            Assert.Equal(want, calc.SampleDE(x, y, z));
            if (want > 0) outside++;
        }
        Assert.InRange(outside, 5, 35);
    }

    [Fact]
    public void A_Chain_Is_The_Map_Of_Its_Steps_Together()
    {
        var chain = Compiled(Bulb("", true, UserBulbDEModeKind.Analytic, false, "z*z", "s0*z - a*z", "s1 + c"));
        var one = Compiled(Bulb("z^3 - a*z + c", true, UserBulbDEModeKind.Analytic));
        Assert.Equal(new AnalyticDEPattern(AnalyticDEKind.QuatPolynomial, 3), chain.AnalyticPattern);
        var numerical = Compiled(Bulb("z^3 - a*z + c", true, UserBulbDEModeKind.Numerical));
        for (int i = 0; i < 20; i++)
        {
            double x = 1.0 + 0.05 * i, want = one.SampleDE(x, 0.3, -0.2);
            Assert.Equal(want, chain.SampleDE(x, 0.3, -0.2), 10);
            if (want > 0.01) Assert.NotEqual(want, numerical.SampleDE(x, 0.3, -0.2), 6);
        }
    }

    private static double MeanDrift(uint[] a, uint[] b)
    {
        long sum = 0;
        for (int i = 0; i < a.Length; i++)
            for (int s = 0; s < 24; s += 8) sum += Math.Abs((int)((a[i] >> s) & 0xFF) - (int)((b[i] >> s) & 0xFF));
        return sum / (a.Length * 3.0);
    }

    /// <summary>A smooth body gets a smooth picture: neighbouring normals differ little. The numerical
    /// distance ends rays inside the set, where there is no normal.</summary>
    [Fact]
    public void The_Surface_Has_Normals_Everywhere()
    {
        double Rough(UserBulbDEModeKind mode)
        {
            var p = Bulb("z^3 - 0.75*z + c", julia: false, mode);
            p.UserBulbIterations = 12;
            var fx = p.Lighting; fx.DebugAov = AovView.Normals; p.Lighting = fx;
            var calc = Compiled(p, 96, 72);
            calc.Calculate(CancellationToken.None);
            var c = calc.ColorBuffer;
            int body = 0, jumps = 0;
            for (int y = 0; y < 72; y++)
                for (int x = 1; x < 96; x++)
                {
                    uint l = c[y * 96 + x - 1], r = c[y * 96 + x];
                    if ((l & 0xFFFFFF) == 0 || (r & 0xFFFFFF) == 0) continue;
                    body++;
                    if (MeanDrift([l], [r]) > 24) jumps++;
                }
            Assert.True(body > 300, $"precondition: a surface ({body})");
            return jumps / (double)body;
        }
        double exact = Rough(UserBulbDEModeKind.Analytic), numerical = Rough(UserBulbDEModeKind.Numerical);
        output.WriteLine($"jumps between neighbours: exact {exact:P1}, numerical {numerical:P1}");
        Assert.True(exact < 0.02, $"{exact:P1} of the neighbours jump");
    }

    // ── On the GPU ───────────────────────────────────────────────────────────

    private static T OnCpuAccelerator<T>(Func<T> body)
    {
        using var ctx = GpuAcceleratorHost.CreateContext();
        using var acc = ctx.Devices.First(d => d.AcceleratorType == AcceleratorType.CPU).CreateAccelerator(ctx);
        GpuAcceleratorHost.SetTestOverride(acc);
        try { return body(); }
        finally { GpuAcceleratorHost.SetTestOverride(null); }
    }

    public enum Case { Cubic, Point, Twisted, Parts, Chain, Trap }

    [Theory]
    [InlineData(Case.Cubic)]
    [InlineData(Case.Point)]
    [InlineData(Case.Twisted)]
    [InlineData(Case.Parts)]
    [InlineData(Case.Chain)]
    [InlineData(Case.Trap)]
    public void The_Gpu_Draws_The_Same_Picture(Case which)
    {
        FractalParameters P(bool gpu, UserBulbDEModeKind mode)
        {
            var p = which switch
            {
                Case.Point => Bulb("z^3 - 0.75*z + c", false, mode, gpu),
                Case.Twisted => Bulb("qmul(qmul(z, qvec(0.6, 0, 0, 0.8)), z) + 0.2*qconj(z) + c", true, mode, gpu),
                Case.Parts => Bulb("z^2/a + vec(0.2*z.y, 0, 0.1*norm(z)) + c", true, mode, gpu),
                Case.Chain => Bulb("", true, mode, gpu, "z*z", "s0*z - a*z + c"),
                _ => Bulb("a*z^3 + c", true, mode, gpu),
            };
            if (which == Case.Trap) (p.UserBulbColorDriver, p.UserBulbOrbitTrapX) = (BulbColorDriver.OrbitTrap, 0.2);
            return p;
        }
        OnCpuAccelerator(() =>
        {
            (uint[] Color, GpuRoute Route) Draw(bool gpu, UserBulbDEModeKind mode)
            {
                var calc = Compiled(P(gpu, mode));
                calc.Calculate(CancellationToken.None);
                Assert.True(string.IsNullOrEmpty(calc.LastError), calc.LastError);
                return ((uint[])calc.ColorBuffer.Clone(), calc.LastGpuRoute);
            }
            var g = Draw(true, UserBulbDEModeKind.Analytic);
            Assert.True(g.Route.State == GpuRouteState.Gpu, $"not on the GPU ({g.Route.Reason}: {g.Route.Detail})");
            var c = Draw(false, UserBulbDEModeKind.Analytic).Color;
            double same = MeanDrift(g.Color, c), other = MeanDrift(c, Draw(false, UserBulbDEModeKind.Numerical).Color);
            output.WriteLine($"{which}: drift {same:F3}, from the numerical picture {other:F2}");
            Assert.True(c.Count(q => q != c[0]) > c.Length / 20, "precondition: a surface");
            Assert.True(other > 1.0, "precondition: the two distances draw different pictures");
            Assert.True(same < 0.5, $"GPU vs CPU mean drift {same:F2}");
            return 0;
        });
    }

    /// <summary>One calculator, as in the dialog: the kernel of one distance must not serve the other.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Switching_The_Mode_Switches_The_Kernel(bool chained)
    {
        FractalParameters P(UserBulbDEModeKind mode, bool gpu) => chained ? Bulb("", true, mode, gpu, "z*z", "s0*z + c") : Bulb("z^3 + c", true, mode, gpu);
        OnCpuAccelerator(() =>
        {
            var calc = Compiled(P(UserBulbDEModeKind.Numerical, true));
            foreach (var mode in new[] { UserBulbDEModeKind.Numerical, UserBulbDEModeKind.Analytic, UserBulbDEModeKind.Numerical })
            {
                calc.FractalParameters = P(mode, true);
                calc.Calculate(CancellationToken.None);
                Assert.Equal(GpuRouteState.Gpu, calc.LastGpuRoute.State);
                var cpu = Compiled(P(mode, false));
                cpu.Calculate(CancellationToken.None);
                double same = MeanDrift(calc.ColorBuffer, cpu.ColorBuffer);
                Assert.True(same < 1.0, $"{mode}: GPU vs CPU mean drift {same:F2}");
            }
            return 0;
        });
    }
}
