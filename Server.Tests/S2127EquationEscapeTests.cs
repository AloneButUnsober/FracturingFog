// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2127 — equations that leave double range in one step, and equations with no fixed degree.
//
// What the pictures are checked against does not come from the code under test:
//  * cos(3z + 1)^(2n) + c has log z_N = 2n log cos(3 z_N-1 + 1) and d log z_N = -6n tan(3 z_N-1 + 1) dz_N-1 once
//    c is far below the last bit of z_N: written out here by hand on this file's own orbit.
//  * the normal of the measured count is minus its gradient: differenced from the rendered counts.
//  * a band edge is found by bisection in c; the count and the normal have one limit there.
//  * scaled evaluation agrees with the plain evaluator wherever that one does not overflow.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using FracturingFog.CalculatorGen;
using FracturingFog.Calculators.Generated;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2127EquationEscapeTests(ITestOutputHelper output)
{
    private const string CosMap = "cos(3*z + 1)^(2*n) + c", TanMap = "(1 + 2*tan(3*z + 1)^2)^n + c";
    private const int W = 98, H = 72, MaxIt = 300;
    private static readonly double Spiral = (2 * Math.PI - 4) / 3;   // the spiral centre of the issue, 0.7611

    private static UserEquationCalculator Render(string eq, double bailout, double cx, double cy, double zoom, EquationSmoothing mode,
                                                 int w = W, int h = H, int maxIt = MaxIt, Action<FractalParameters>? set = null)
    {
        var p = new FractalParameters { UserEquationSource = eq, EscapeRadius = bailout, UserEquationSmoothing = mode };
        set?.Invoke(p);
        var c = new UserEquationCalculator(w, h)
        {
            CenterX = cx, CenterY = cy, Zoom = zoom, MaxIterations = maxIt, ColorMap = new HsvPalette(),
            AllowPerturbation = false, FractalParameters = p,
        };
        c.Calculate(CancellationToken.None);
        return c;
    }

    private static void AssertFinite(UserEquationCalculator c, int i)
        => Assert.True(new[] { c.SmoothBuffer, c.NormalXBuffer, c.NormalYBuffer, c.FinalZrBuffer, c.FinalZiBuffer, c.FinalDrBuffer, c.FinalDiBuffer }
            .All(b => float.IsFinite(b[i])), $"pixel {i}");

    private static Complex PixelC(int i, double cx, double cy, double zoom)
    {
        double scale = 3.5 / Math.Max(W, H) / zoom;
        return new Complex(cx + (i % W - W * 0.5) * scale, cy + (i / W - H * 0.5) * scale);
    }

    // The orbit of the cos map by hand: the escaping step in log form. Null when it does not escape.
    private static (int N, double LnAbs, double Arg, Complex Slope, bool Past)? CosOrbit(Complex c, double bailout)
    {
        Complex z = 0, dz = 0;
        for (int n = 0; n < MaxIt; n++)
        {
            if (Complex.Abs(z) >= bailout) return (n, Math.Log(Complex.Abs(z)), z.Phase, dz / z, false);
            var u = 3 * z + 1;
            Complex lnCos, tan;
            if (Math.Abs(u.Imaginary) > 200)   // cos u = e^(-+iu)/2, tan u = +-i
            {
                double s = Math.Sign(u.Imaginary);
                lnCos = -s * Complex.ImaginaryOne * u - Math.Log(2);
                tan = s * Complex.ImaginaryOne;
            }
            else { lnCos = Complex.Log(Complex.Cos(u)); tan = Complex.Tan(u); }
            var ln = 2 * n * lnCos;
            var slope = -6 * n * tan * dz;
            if (ln.Real > 690) return (n + 1, ln.Real, ln.Imaginary, slope, true);
            z = n == 0 ? 1 + c : Complex.Exp(ln) + c;
            dz = n == 0 ? 1 : Complex.Exp(ln) * slope + 1;
        }
        return null;
    }

    [Theory]
    [InlineData(2, 1500)]     // a late step: large exponents
    [InlineData(32, 30)]
    [InlineData(1e3, 30)]
    [InlineData(1e10, 30)]
    public void An_Overflowed_Step_Gives_The_Normal_The_Size_And_The_Phase(double bailout, double zoom)
    {
        double cx = Spiral, cy = 0;
        var c = Render(CosMap, bailout, cx, cy, zoom, EquationSmoothing.Quadratic);
        int past = 0, agree = 0, wrongCount = 0;
        var angle = new List<double>(); var phase = new List<double>();
        for (int i = 0; i < W * H; i++)
        {
            AssertFinite(c, i);
            var o = CosOrbit(PixelC(i, cx, cy, zoom), bailout);
            if (c.IterationBuffer[i] == (o?.N ?? MaxIt)) agree++; else { wrongCount++; continue; }
            if (o is not { Past: true } q) continue;
            past++;
            Assert.True(c.NormalXBuffer[i] != 0 || c.NormalYBuffer[i] != 0, $"pixel {i} is flat");
            angle.Add(Math.Abs(new Complex(c.NormalXBuffer[i], -c.NormalYBuffer[i]).Phase - q.Slope.Phase) % (2 * Math.PI));
            phase.Add(Math.Abs(Math.IEEERemainder(Math.Atan2(c.FinalZiBuffer[i], c.FinalZrBuffer[i]) - q.Arg, 2 * Math.PI)));
            double smooth = q.N + 1 - Math.Log2(q.LnAbs / Math.Log(2));
            Assert.InRange(c.SmoothBuffer[i], smooth - 1e-2, smooth + 1e-2);
        }
        Assert.True(past > 150, $"precondition: overflowed pixels ({past})");
        // A NaN never passed the bailout test: such pixels were painted in set. Rounding decides a few chaotic ones.
        Assert.True(wrongCount < W * H / 100, $"{wrongCount} pixels end at another step than the orbit by hand");
        for (int i = 0; i < angle.Count; i++) angle[i] = Math.Min(angle[i], 2 * Math.PI - angle[i]);
        angle.Sort(); phase.Sort();
        output.WriteLine($"bailout {bailout:g}: {past} past double range, normal off by median {angle[past / 2]:g2}, 99 % {angle[past * 99 / 100]:g2}; phase {phase[past * 99 / 100]:g2}");
        // The phase is 2n times that of a cosine of about e^(3 |z_N-1|): at 1e10 a double keeps some three digits of it.
        Assert.True(angle[past * 99 / 100] < 1e-3 && phase[past * 99 / 100] < (bailout > 1e6 ? 1e-2 : 1e-3));
    }

    [Theory]
    [InlineData(TanMap)]                                  // 1/cos^2 with an infinite cos, in the middle of the orbit
    [InlineData("conj(cos(3*z + 1)^(2*n)) + c")]          // the finite-difference path
    [InlineData("abs(z)^(5*n)*exp(i*z) + c")]
    [InlineData("exp(exp(z^2)) + c")]
    [InlineData("z^2*exp(prev) + c")]
    public void No_Escaped_Pixel_Is_Flat_Or_Infinite_At_Any_Bailout(string eq)
    {
        foreach (double b in new[] { 2.0, 1e3, 1e10 })
            foreach (var mode in new[] { EquationSmoothing.Quadratic, EquationSmoothing.Measured })
            {
                var c = Render(eq, b, 0.6, 0.1, 1.5, mode);
                int escaped = 0, flat = 0;
                for (int i = 0; i < W * H; i++)
                {
                    AssertFinite(c, i);
                    if (c.IterationBuffer[i] >= MaxIt) continue;
                    escaped++;
                    if (c.NormalXBuffer[i] == 0 && c.NormalYBuffer[i] == 0) flat++;
                }
                Assert.True(escaped > W * H / 4, $"precondition: {escaped} escaped");
                Assert.True(flat <= escaped / 500, $"{eq}, bailout {b:g}, {mode}: {flat} of {escaped} flat");
            }
    }

    // z^2 exp(prev) + c: log z_N = 2 log z_N-1 + z_N-2 and d log z_N = 2 dz_N-1 / z_N-1 + dz_N-2, by hand. The iterate
    // before the last one counts.
    [Fact]
    public void An_Equation_That_Reads_Prev_Overflows_Into_The_Right_Direction()
    {
        const double b = 1e6, cx = 1.2, cy = 0.4, zoom = 2;
        var r = Render("z^2*exp(prev) + c", b, cx, cy, zoom, EquationSmoothing.Quadratic);
        var off = new List<double>(); int wrong = 0;
        for (int i = 0; i < W * H; i++)
        {
            var c = PixelC(i, cx, cy, zoom);
            Complex z = 0, dz = 0, z1 = 0, dz1 = 0;
            for (int n = 0; n < MaxIt && Complex.Abs(z) < b; n++)
            {
                double ln = 2 * Math.Log(Complex.Abs(z)) + z1.Real;
                if (ln > 700)
                {
                    var slope = 2 * dz / z + dz1;
                    if (r.IterationBuffer[i] != n + 1) { wrong++; break; }
                    off.Add(Math.Abs((new Complex(r.NormalXBuffer[i], -r.NormalYBuffer[i]) / slope).Phase));
                    Assert.InRange(r.SmoothBuffer[i], n + 2 - Math.Log2(ln / Math.Log(2)) - 1e-2, n + 2 - Math.Log2(ln / Math.Log(2)) + 1e-2);
                    break;
                }
                var e = Complex.Exp(z1);
                (z, dz, z1, dz1) = (z * z * e + c, 2 * z * dz * e + z * z * e * dz1 + 1, z, dz);
            }
        }
        Assert.True(off.Count > 100 && wrong < off.Count / 50, $"precondition: {off.Count} overflowed, {wrong} at another step");
        off.Sort();
        output.WriteLine($"{off.Count} past double range, off by median {off[off.Count / 2]:g2}, 99 % {off[off.Count * 99 / 100]:g2}");
        Assert.True(off[off.Count * 99 / 100] < 1e-3);
    }

    // sin / cos and tan are one function; the quotient is infinity over infinity from |Im z| = 710 on.
    [Fact]
    public void A_Quotient_Of_Overflows_Is_The_Function_It_Stands_For()
    {
        const string body = "*z^3 + c";
        var tan = Render("tan(z^2)" + body, 1e4, 0, 0, 0.4, EquationSmoothing.Quadratic);
        var quot = Render("sin(z^2)/cos(z^2)" + body, 1e4, 0, 0, 0.4, EquationSmoothing.Quadratic);
        int same = Enumerable.Range(0, W * H).Count(i => tan.IterationBuffer[i] == quot.IterationBuffer[i]
            && Math.Abs(tan.NormalXBuffer[i] - quot.NormalXBuffer[i]) < 1e-2 && Math.Abs(tan.NormalYBuffer[i] - quot.NormalYBuffer[i]) < 1e-2);
        Assert.True(tan.IterationBuffer.Count(n => n < MaxIt) > W * H / 4, "precondition: escaped pixels");
        Assert.True(same > W * H * 97 / 100, $"{same} of {W * H} agree");
    }

    // ── the measured count ──────────────────────────────────────────────────

    // One pixel at c: the frame is so small that its half-pixel offset does not matter.
    private static (int N, double S, Complex Normal) At(string eq, double b, EquationSmoothing mode, Complex c)
    {
        var k = Render(eq, b, c.Real, c.Imaginary, 1e13, mode, 1, 1, 60);
        return (k.IterationBuffer[0], k.SmoothBuffer[0], new Complex(k.NormalXBuffer[0], k.NormalYBuffer[0]));
    }

    [Theory]
    [InlineData(CosMap, 32, true)]
    [InlineData(CosMap, 1e10, true)]
    [InlineData(TanMap, 2, true)]
    [InlineData("sin(z) + c", 32, true)]
    [InlineData("exp(z) + c", 1e3, true)]
    [InlineData("z^3 + c", 32, true)]
    [InlineData("z^2 + c", 4, true)]
    [InlineData("z*exp(z)*prev + z + c", 32, true)]
    [InlineData("(abs(z) < 1e9 ? z^3 : z^2) + c", 32, true)]   // finite differences
    [InlineData("conj(z)^3 + c", 32, false)]                    // the count; its normal is no gradient (Cauchy-Riemann)
    public void The_Count_And_The_Normal_Join_At_A_Band_Edge(string eq, double bailout, bool normals)
    {
        var rng = new Random(2127);
        var count = new List<double>(); var plain = new List<double>(); var turn = new List<double>();
        for (int tries = 0; tries < 400 && count.Count < 25; tries++)
        {
            var a = new Complex(rng.NextDouble() * 3 - 1.5, rng.NextDouble() * 3 - 1.5);
            var b = a + Complex.FromPolarCoordinates(0.05, rng.NextDouble() * 6.28);
            int na = At(eq, bailout, EquationSmoothing.Measured, a).N, nb = At(eq, bailout, EquationSmoothing.Measured, b).N;
            if (na == nb || Math.Min(na, nb) < 1) continue;
            if (na > nb) { (a, b) = (b, a); (na, nb) = (nb, na); }
            for (int k = 0; k < 44; k++)   // a keeps the smaller count
            {
                var m = (a + b) / 2;
                if (At(eq, bailout, EquationSmoothing.Measured, m).N <= na) a = m; else b = m;
            }
            var p = At(eq, bailout, EquationSmoothing.Measured, a); var q = At(eq, bailout, EquationSmoothing.Measured, b);
            // Where the iterate just inside the radius does not leave at the next step the picture itself is torn.
            if (q.N != p.N + 1) continue;
            count.Add(Math.Abs(p.S - q.S));
            turn.Add(Math.Abs((q.Normal / p.Normal).Phase));
            plain.Add(Math.Abs(At(eq, bailout, EquationSmoothing.Quadratic, a).S - At(eq, bailout, EquationSmoothing.Quadratic, b).S));
        }
        Assert.True(count.Count >= 12, $"precondition: {count.Count} edges found");
        output.WriteLine($"{eq}, bailout {bailout:g}: {count.Count} edges, count jumps by at most {count.Max():g2} (degree 2: {plain.Max():g2}), the normal turns by at most {turn.Max():g2}");
        Assert.True(count.Max() < 1e-3, $"the count jumps by {count.Max()}");
        if (normals) Assert.True(turn.Max() < 2e-2, $"the normal turns by {turn.Max()}");
        if (eq != "z^2 + c") Assert.True(plain.Max() > 0.2, "precondition: the degree-2 count jumps here");
    }

    [Theory]
    [InlineData(CosMap, 32, 0.95, 0.45, 40)]
    [InlineData(CosMap, 1e10, 0.95, 0.45, 40)]
    [InlineData(TanMap, 32, 1.4, 0.15, 40)]
    [InlineData("sin(z) + c", 32, 0.2, 1.4, 40)]
    [InlineData("z^3 + c", 32, 0.7, 0.8, 40)]
    [InlineData("(abs(z) < 1e9 ? z^3 : z^2) + c", 32, 0.7, 0.8, 40)]
    public void The_Normal_Points_Where_The_Count_Falls_Fastest(string eq, double bailout, double cx, double cy, double zoom)
    {
        var c = Render(eq, bailout, cx, cy, zoom, EquationSmoothing.Measured);
        var off = new List<double>();
        for (int y = 1; y < H - 1; y++)
            for (int x = 1; x < W - 1; x++)
            {
                int i = y * W + x, n = c.IterationBuffer[i];
                if (n >= MaxIt) continue;
                double s = c.SmoothBuffer[i], l = c.SmoothBuffer[i - 1], r = c.SmoothBuffer[i + 1], t = c.SmoothBuffer[i - W], b = c.SmoothBuffer[i + W];
                var g = new Complex(l - r, t - b);
                // Resolved places only: the two one-sided differences agree and are well above a float's last bits.
                if (Complex.Abs(g) < 2e-3 || Math.Abs(l + r - 2 * s) + Math.Abs(t + b - 2 * s) > 0.02 * Complex.Abs(g)) continue;
                off.Add(Math.Abs((new Complex(c.NormalXBuffer[i], c.NormalYBuffer[i]) / g).Phase));
            }
        Assert.True(off.Count > 300, $"precondition: {off.Count} resolved pixels");
        off.Sort();
        output.WriteLine($"{eq}, bailout {bailout:g}: {off.Count} pixels, off by median {off[off.Count / 2]:g2}, 99 % {off[off.Count * 99 / 100]:g2}");
        Assert.True(off[off.Count / 2] < 0.01 && off[off.Count * 99 / 100] < 0.05);
    }

    [Fact]
    public void Auto_Measures_Only_A_Changing_Exponent_And_Leaves_Every_Other_Picture()
    {
        foreach (string eq in new[] { CosMap, TanMap, "z^n + c", "pow(sin(z), iter) + c", "z^c + z", "let k = 2*n in z^k + c", "z^z + c" })
            Assert.True(EquationShape.HasVaryingPower(SandboxExpression.Parse(eq)), eq);
        foreach (string eq in new[] { "z^2 + c", "z^3 + c*n", "sin(z)^4 + c", "z^(1 + 2) + c", "z^2.5 + c", "2^z + c", "c^n + z*z", "exp(n*z) + c", "let k = 3 in z^k + c", "conj(z)^2 + c/z" })
        {
            Assert.False(EquationShape.HasVaryingPower(SandboxExpression.Parse(eq)), eq);
            var auto = Render(eq, 0, -0.4, 0.2, 1, EquationSmoothing.Auto); var two = Render(eq, 0, -0.4, 0.2, 1, EquationSmoothing.Quadratic);
            Assert.Equal(two.ColorBuffer, auto.ColorBuffer);
            Assert.Equal(two.SmoothBuffer, auto.SmoothBuffer);
            Assert.Equal(two.NormalXBuffer, auto.NormalXBuffer);
        }
        var measured = Render(CosMap, 0, Spiral, 0, 10, EquationSmoothing.Measured);
        Assert.Equal(measured.SmoothBuffer, Render(CosMap, 0, Spiral, 0, 10, EquationSmoothing.Auto).SmoothBuffer);
        Assert.NotEqual(measured.SmoothBuffer, Render(CosMap, 0, Spiral, 0, 10, EquationSmoothing.Quadratic).SmoothBuffer);
    }

    [Fact]
    public void A_Condition_That_Replaces_The_Radius_Keeps_The_Degree_2_Count()
    {
        void Set(FractalParameters p) { p.UserEquationBailoutCondition = "abs(im(z)) > 50"; p.UserEquationBailoutReplacesModulus = true; }
        var a = Render("sin(z) + c", 0, 1, 0.5, 1, EquationSmoothing.Measured, set: Set);
        var b = Render("sin(z) + c", 0, 1, 0.5, 1, EquationSmoothing.Quadratic, set: Set);
        Assert.Contains(a.IterationBuffer, n => n < MaxIt);
        Assert.Equal(b.SmoothBuffer, a.SmoothBuffer);
        Assert.All(a.SmoothBuffer, s => Assert.True(float.IsFinite(s)));

        var hot = CalculatorGenHotLoad.TryCompileAndLoad("sin(z) + c", "S2127Stop", new StopCondition("abs(im(z)) > 50", ReplacesModulus: true));
        Assert.True(hot.Ok, hot.Error);
        float[] Compiled(EquationSmoothing mode)
        {
            var g = (IGeneratedCalculator)Activator.CreateInstance(hot.CalculatorType!, W, H)!;
            (g.CenterX, g.CenterY, g.Zoom, g.MaxIterations) = (1, 0.5, 1, MaxIt);
            g.ColorMap = new HsvPalette();
            g.Take(new FractalParameters { UserEquationSmoothing = mode }, solidRegions: false);
            g.Calculate(CancellationToken.None);
            dynamic d = g; return d.SmoothBuffer;
        }
        Assert.Equal(Compiled(EquationSmoothing.Quadratic), Compiled(EquationSmoothing.Measured));
    }

    [Fact]
    public void Skip_Jacobian_Stays_Flat_With_The_Same_Counts()
    {
        var full = Render(CosMap, 1e3, Spiral, 0, 10, EquationSmoothing.Auto);
        var skip = Render(CosMap, 1e3, Spiral, 0, 10, EquationSmoothing.Auto, set: p => p.UserEquationSkipJacobian = true);
        Assert.Equal(full.IterationBuffer, skip.IterationBuffer);
        Assert.Equal(full.SmoothBuffer, skip.SmoothBuffer);
        Assert.All(skip.NormalXBuffer, v => Assert.Equal(0f, v));
    }

    // Past 1e13 a polynomial runs on the perturbation engine, which hands over the last iterate only.
    [Fact]
    public void A_Deep_Polynomial_Uses_Its_Own_Degree()
    {
        // c^2 = w - 1 with w^3 = 1: the critical orbit 0, c, wc, wc, ... lands on a fixed point, a tip of the set.
        var tip = Complex.Sqrt(Complex.FromPolarCoordinates(1, 2 * Math.PI / 3) - 1);
        UserEquationCalculator Deep(bool engine)
        {
            var c = new UserEquationCalculator(64, 48)
            {
                CenterX = tip.Real, CenterY = tip.Imaginary, Zoom = 2e13, MaxIterations = 2000, ColorMap = new HsvPalette(), AllowPerturbation = engine,
                FractalParameters = new FractalParameters { UserEquationSource = "z^3 + c", EscapeRadius = 1e4, UserEquationSmoothing = EquationSmoothing.Measured },
            };
            c.Calculate(CancellationToken.None);
            return c;
        }
        var a = Deep(true); var b = Deep(false);
        Assert.Equal(("PT", "SP"), (a.LastPrecisionLabel, b.LastPrecisionLabel));
        var both = Enumerable.Range(0, 64 * 48).Where(i => a.IterationBuffer[i] < 2000 && a.IterationBuffer[i] == b.IterationBuffer[i]).ToArray();
        Assert.True(both.Length > 300, $"precondition: {both.Length} pixels escape at one count on both routes");
        var d = both.Select(i => (double)Math.Abs(a.SmoothBuffer[i] - b.SmoothBuffer[i])).Order().ToArray();
        output.WriteLine($"{both.Length} pixels, median {d[d.Length / 2]:g2}, 95 % {d[d.Length * 95 / 100]:g2}");
        Assert.True(d[d.Length / 2] < 0.02);
    }

    // ── Compile & Load, Sandbox, settings ───────────────────────────────────

    [Theory]
    [InlineData(CosMap, 0.95, 0.45, 2.0, EquationSmoothing.Auto)]
    [InlineData(CosMap, 0.95, 0.45, 2.0, EquationSmoothing.Quadratic)]
    [InlineData(TanMap, 0.6, 0.1, 1.5, EquationSmoothing.Auto)]
    [InlineData(TanMap, 0.6, 0.1, 1.5, EquationSmoothing.Quadratic)]
    [InlineData("sin(z) + c", 0.5, 1.2, 1.5, EquationSmoothing.Quadratic)]
    [InlineData("sin(z) + c", 0.5, 1.2, 1.5, EquationSmoothing.Measured)]
    [InlineData("z^3 + c", 0.4, 0.8, 2.0, EquationSmoothing.Measured)]
    [InlineData("exp(z)*z + 0.3*prev + c", 0.6, 0.1, 1.5, EquationSmoothing.Measured)]
    public void Compile_And_Load_Draws_What_The_Live_View_Draws(string eq, double cx, double cy, double zoom, EquationSmoothing mode)
    {
        var hot = CalculatorGenHotLoad.TryCompileAndLoad(eq, "S2127Hot");
        Assert.True(hot.Ok, hot.Error);
        Compare(hot.CalculatorType!, eq, cx, cy, zoom, mode, W, H);
        Compare(hot.CalculatorType!, eq, cx, cy, zoom, mode, 3, 2000);   // no group of four: the scalar loop alone
    }

    private void Compare(Type type, string eq, double cx, double cy, double zoom, EquationSmoothing mode, int W, int H)
    {
        var g = (IGeneratedCalculator)Activator.CreateInstance(type, W, H)!;
        (g.CenterX, g.CenterY, g.Zoom, g.MaxIterations) = (cx, cy, zoom, MaxIt);
        g.ColorMap = new HsvPalette();
        g.Take(new FractalParameters { UserEquationSmoothing = mode }, solidRegions: false);
        g.Calculate(CancellationToken.None);
        var live = Render(eq, 512, cx, cy, zoom, mode, W, H);   // the generated bailout radius
        dynamic d = g;
        float[] s = d.SmoothBuffer, nx = d.NormalXBuffer, ny = d.NormalYBuffer;
        int[] n = g.AdaptiveAaIterations!;
        // The generator follows no derivative for an equation that reads n or prev: flat there, as before.
        bool normals = eq.StartsWith("sin") || eq.StartsWith("z^3");
        int escaped = 0, same = 0, past = 0;
        for (int i = 0; i < W * H; i++)
        {
            Assert.True(float.IsFinite(s[i] + nx[i] + ny[i]), $"pixel {i}");
            if (Math.Max(Math.Abs(live.FinalZrBuffer[i]), Math.Abs(live.FinalZiBuffer[i])) > 1e30) past++;
            if (live.IterationBuffer[i] < MaxIt) escaped++;
            if (n[i] == live.IterationBuffer[i] && Math.Abs(s[i] - live.SmoothBuffer[i]) < 0.02
                && (normals ? Math.Abs(nx[i] - live.NormalXBuffer[i]) + Math.Abs(ny[i] - live.NormalYBuffer[i]) < 0.05 : nx[i] == 0 && ny[i] == 0)) same++;
        }
        output.WriteLine($"{eq} {mode} {W} x {H}: {escaped} escaped, {past} of them huge, {same} of {W * H} agree");
        if (!eq.StartsWith("z^3")) Assert.True(past >= 5, "precondition: steps past the float range");
        Assert.True(escaped > W * H / 4, "precondition: escaped pixels");
        Assert.True(same > W * H * 95 / 100, $"{same} of {W * H} agree");
    }

    [Fact]
    public void The_Sandbox_Type_Takes_The_Setting()
    {
        SandboxCalculator Box(EquationSmoothing mode)
        {
            var c = new SandboxCalculator(W, H)
            {
                CenterX = 0.7, CenterY = 0.8, Zoom = 1, MaxIterations = MaxIt, ColorMap = new HsvPalette(),
                FractalParameters = new FractalParameters { SandboxSource = CosMap, EscapeRadius = 1e3, UserEquationSmoothing = mode },
            };
            c.Calculate(CancellationToken.None);
            return c;
        }
        var auto = Box(EquationSmoothing.Auto); var two = Box(EquationSmoothing.Quadratic);
        var live = Render(CosMap, 1e3, 0.7, 0.8, 1, EquationSmoothing.Auto);
        Assert.NotEqual(two.SmoothBuffer, auto.SmoothBuffer);
        Assert.All(two.SmoothBuffer, v => Assert.True(float.IsFinite(v)));
        int same = Enumerable.Range(0, W * H).Count(i => Math.Abs(auto.SmoothBuffer[i] - live.SmoothBuffer[i]) < 1e-3);
        Assert.True(same > W * H * 99 / 100, $"{same} of {W * H}");
        int flat = Enumerable.Range(0, W * H).Count(i => two.IterationBuffer[i] < MaxIt && two.NormalXBuffer[i] == 0 && two.NormalYBuffer[i] == 0);
        Assert.True(flat < W * H / 500, $"{flat} flat");
    }

    [Theory]
    [InlineData(FractalType.UserEquation)]
    [InlineData(FractalType.Sandbox)]
    public void The_Setting_Travels_With_Regions_And_The_Command_Line(FractalType type)
    {
        Assert.Equal(EquationSmoothing.Auto, new FractalParameters().UserEquationSmoothing);
        Assert.Null(RegionFractalParams.Snapshot(type, new FractalParameters())?.UserEquationSmoothing);
        var p = new FractalParameters { UserEquationSmoothing = EquationSmoothing.Measured };
        Assert.Equal(EquationSmoothing.Measured, p.Clone().UserEquationSmoothing);
        var snap = RegionFractalParams.Snapshot(type, p)!;
        var q = new FractalParameters(); snap.ApplyTo(q);
        Assert.Equal(EquationSmoothing.Measured, q.UserEquationSmoothing);
        var byName = RegionFractalParams.FromKeyValues([new("UserEquationSmoothing", "Quadratic")], type, out string? error);
        Assert.Null(error);
        q = new FractalParameters(); byName!.ApplyTo(q);
        Assert.Equal(EquationSmoothing.Quadratic, q.UserEquationSmoothing);

        // The live view's command, parsed back.
        var kv = snap.ToKeyValues();
        string cmd = FracturingFog.Cli.BatchCommandBuilder.Build(new FracturingFog.Cli.BatchCommandSnapshot { Fractal = type, Parameters = p, FamilyParams = kv });
        Assert.Contains("UserEquationSmoothing=", cmd);
        var args = new List<string> { "--x", "0", "--y", "0", "--zoom", "1", "--out", "o.png" };
        foreach (var e in kv) { args.Add(FracturingFog.Batch.BatchFlags.Param); args.Add(e.Key + "=" + e.Value); }
        Assert.True(FracturingFog.Batch.BatchOptions.TryParse(args.ToArray(), 0, out var opts, out error), error);
        q = new FractalParameters(); RegionFractalParams.FromKeyValues(opts!.Params, type, out error)!.ApplyTo(q);
        Assert.Equal(EquationSmoothing.Measured, q.UserEquationSmoothing);
        RegionFractalParams.ResetFamilyToDefaults(type, q);
        Assert.Equal(EquationSmoothing.Auto, q.UserEquationSmoothing);
    }

    [Fact]
    public void A_Built_In_Generated_Type_Does_Not_Take_The_User_Equations_Setting()
    {
        IGeneratedCalculator g = new MandelbrotZ3Calculator(8, 8);
        var p = new FractalParameters { UserEquationSmoothing = EquationSmoothing.Measured };
        g.Take(p);
        Assert.Equal(EquationSmoothing.Auto, g.Smoothing);
        g.Take(p, solidRegions: false);
        Assert.Equal(EquationSmoothing.Measured, g.Smoothing);
    }

    // ── scaled evaluation ───────────────────────────────────────────────────

    public static TheoryData<string> Steps => new(
        "z^2 + c", "z^2.5 - c/z", "pow(z, 1.5 + 0.5*i) + c", "sin(z)*cos(c)", "tan(z) + sinh(z)/cosh(c)", "tanh(z) + c", "exp(z*c)", "log(z) + sqrt(c)",
        "sqr(z) - prev", "asin(z) + acos(c)", "atan(z)", "asinh(z) + atanh(c)", "acosh(z + 2)", "let w = z*z in w*w + c/w", "z^n + c", "(-z)^3 + iter*c",
        "abs(z)*conj(c)", "norm(z) + re(c)*i + im(z)", "arg(z)*c", "fold(z)^2 + c", "floor(3*z) + ceil(2*c)", "round(5*z)/7 + trunc(4*c)", "fract(3*z) + sign(c)",
        "mod(5*z, 2) + c", "min(abs(z), 0.7) + max(re(c), 0.1)", "clamp(re(z), 0 - 0.5, 0.5) + c", "atan2(im(z), re(z)) + c", "abs(z) < 1 ? z^2 + c : z/c",
        "re(z) > 0 && im(c) > 0 || !(n > 3) ? z : c", "sqrt(re(z)) + log(re(c))", "(0 - 2)^n + re(z)^2", "if abs(z) >= 0.5 then z^3 else c^3");

    [Theory]
    [MemberData(nameof(Steps))]
    public void Scaled_Evaluation_Agrees_With_The_Plain_One(string eq)
    {
        var x = SandboxExpression.Parse(eq);
        var env = x.NewEnv(); var denv = x.NewDualEnv();
        var rng = new Random(7);
        double worst = 0;
        for (int k = 0; k < 300; k++)
        {
            Complex R() => new(rng.NextDouble() * 4 - 2, rng.NextDouble() * 4 - 2);
            Complex z = R(), dz = R(), c = R(), p = R(), dp = R();
            int n = k % 9;
            var (v, d) = ScaledEval.Step(x, z, dz, c, n, p, dp);
            var plain = x.EvalStep(z, c, n, env, p);
            worst = Math.Max(worst, Complex.Abs(v.ToComplex() - plain) / Math.Max(1e-3, Complex.Abs(plain)));
            if (!x.IsHolomorphic) continue;
            var (pz, pd) = x.EvalStepD(z, dz, c, n, denv, p, dp);
            worst = Math.Max(worst, Complex.Abs(v.ToComplex() - pz) / Math.Max(1e-3, Complex.Abs(pz)));
            worst = Math.Max(worst, Complex.Abs(d.ToComplex() - pd) / Math.Max(1e-3, Complex.Abs(pd)));
        }
        Assert.True(worst < 1e-10, $"{eq}: off by {worst:g3}");
    }

    [Theory]
    [InlineData("exp(z)", 5000, 2, 5000, 2)]                       // ln e^z = z
    [InlineData("sinh(z)", 5000, 2, 5000 - 0.693147180559945, 2)]
    [InlineData("cos(z)", 2, 5000, 5000 - 0.693147180559945, -2)]   // e^(-iz)/2
    [InlineData("(exp(z)^3)^2", 5000, 0.1, 30000, 0.6)]
    [InlineData("sqrt(exp(z))", 5000, 2, 2500, 1)]
    [InlineData("exp(z) - 1e300*exp(300)", 5000, 2, 5000, 2)]
    [InlineData("exp(z)/exp(z - 1 - i)", 5000, 2, 1, 1)]
    [InlineData("conj(exp(z))", 5000, 2, 5000, -2)]
    [InlineData("abs(exp(z))", 5000, 2, 5000, 0)]
    [InlineData("norm(exp(z))", 5000, 2, 10000, 0)]
    [InlineData("max(abs(exp(z)), 3)", 5000, 2, 5000, 0)]
    [InlineData("exp(log(exp(z))/2)", 5000, 2, 2500, 1)]
    public void Past_Double_Range_The_Size_And_The_Phase_Are_Kept(string eq, double re, double im, double ln, double arg)
    {
        var (v, d) = ScaledEval.Step(SandboxExpression.Parse(eq), new Complex(re, im), Complex.One, 0, 0);
        Assert.False(v.IsNaN);
        Assert.Equal(ln, v.LogAbs, 6);
        Assert.Equal(0, Math.IEEERemainder(v.M.Phase - arg, 2 * Math.PI), 6);
        if (eq == "cos(z)") Assert.True(Complex.Abs((d / v).ToComplex() + Complex.ImaginaryOne) < 1e-12);   // -tan z = -i
    }

    [Theory]
    [InlineData("c/z")]
    [InlineData("z/z")]
    [InlineData("log(z)")]
    [InlineData("(0 - 1)^0.5 + re(z)")]
    public void A_Value_With_No_Meaning_Stays_One(string eq)
        => Assert.True(ScaledEval.Step(SandboxExpression.Parse(eq), 0, 1, 1, 0).Z.IsNaN);

    [Theory]
    [InlineData("z^2 + c", 2.0)]
    [InlineData("z^3 + c*z^5 - conj(z)^2", 5.0)]
    [InlineData("let w = z*z + c in w^2 + prev", 4.0)]
    [InlineData("sqr(z)/3 + pow(prev, 3)", 3.0)]
    [InlineData("sin(z) + c", null)]
    [InlineData("z^n + c", null)]
    [InlineData("1/z + c", null)]
    [InlineData("z^2.5 + c", null)]
    public void The_Degree_Of_A_Polynomial(string eq, double? degree)
        => Assert.Equal(degree, EquationShape.PolynomialDegree(SandboxExpression.Parse(eq)));
}
