// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1940 (epic #1253) — λ·sin z, λ·cos z and λ·exp z past double: EntirePlan, its pixel loop
// (PerturbationEngine.Entire.cs) and TranscendentalJuliaCalculator's deep path. The oracle is direct BigFloat
// iteration (BigFloatMath) written out here, with the double loop's rule: |Im z| > R, or Re z > R for exp.
//   • counts, the crossing (the smooth count) and dz/dz₀ at repelling fixed points of each map, 1e11 to
//     1e100, and past double at 1e320;
//   • passages of a critical point, where f′ from a rounded Z, and a reference with only the zoom's
//     precision, both give a wrong picture;
//   • a view whose second point is a fixed point plus 2π·10¹⁵: the reference has to be stored modulo 2π;
//   • a bailout of 1000, where sinh and exp overflow a double before the axis test can see it;
//   • the calculator at the 1e11 switch against its double loop, with a mask, and its depth entry;
//   • BigFloatMath.ModTwoPi, and SinCos past 1e15, where it threw.

using System;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using FracturingFog;
using FracturingFog.Abstractions.Explore;
using FracturingFog.FFMath;
using FracturingFog.Models;
using FracturingFog.Perturbation;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1940TranscendentalJuliaDeepTests(ITestOutputHelper output)
{
    private const int W = 48, H = 32;
    private static BigFloat B(double v, int p) => BigFloat.FromDouble(v, p);

    private static (BigFloat R, BigFloat I) M((BigFloat R, BigFloat I) a, (BigFloat R, BigFloat I) b, int p)
        => (BigFloat.Sub(BigFloat.Mul(a.R, b.R, p), BigFloat.Mul(a.I, b.I, p), p),
            BigFloat.Add(BigFloat.Mul(a.R, b.I, p), BigFloat.Mul(a.I, b.R, p), p));

    // λ·f(z) and λ·f′(z).
    private static (BigFloat R, BigFloat I) F(TranscendentalMap map, Complex l, (BigFloat R, BigFloat I) z, int p)
        => M((B(l.Real, p), B(l.Imaginary, p)), map switch
        {
            TranscendentalMap.Exp => BigFloatMath.CExp(z.R, z.I, p),
            TranscendentalMap.Cosine => BigFloatMath.CCos(z.R, z.I, p),
            _ => BigFloatMath.CSin(z.R, z.I, p),
        }, p);

    private static (BigFloat R, BigFloat I) Df(TranscendentalMap map, Complex l, (BigFloat R, BigFloat I) z, int p)
    {
        if (map == TranscendentalMap.Exp) return F(map, l, z, p);
        var (r, i) = F(map == TranscendentalMap.Sine ? TranscendentalMap.Cosine : TranscendentalMap.Sine, l, z, p);
        return map == TranscendentalMap.Sine ? (r, i) : (-r, -i);
    }

    private static Complex Cd(TranscendentalMap map, Complex l, Complex z)
        => l * (map switch { TranscendentalMap.Exp => Complex.Exp(z), TranscendentalMap.Cosine => Complex.Cos(z), _ => Complex.Sin(z) });

    private static Complex DCd(TranscendentalMap map, Complex l, Complex z)
        => l * (map switch { TranscendentalMap.Exp => Complex.Exp(z), TranscendentalMap.Cosine => -Complex.Sin(z), _ => Complex.Cos(z) });

    // z with λ·f(z) = target (null: z itself, a fixed point), by Newton from a double guess.
    private static ExactCentre Solve(TranscendentalMap map, Complex l, Complex guess, (BigFloat R, BigFloat I)? target, int p)
    {
        for (int k = 0; k < 60; k++)
        {
            var g = Cd(map, l, guess) - (target is { } t ? new Complex(t.R.ToDouble(), t.I.ToDouble()) : guess);
            guess -= g / (DCd(map, l, guess) - (target == null ? 1 : 0));
        }
        (BigFloat R, BigFloat I) z = (B(guess.Real, p), B(guess.Imaginary, p));
        for (int k = 0; k < 14; k++)
        {
            var f = F(map, l, z, p); var d = Df(map, l, z, p);
            var to = target ?? z;
            var gr = (R: BigFloat.Sub(f.R, to.R, p), I: BigFloat.Sub(f.I, to.I, p));
            if (target == null) d = (BigFloat.Sub(d.R, B(1, p), p), d.I);
            var n = BigFloat.Add(BigFloat.Mul(d.R, d.R, p), BigFloat.Mul(d.I, d.I, p), p);
            var q = M(gr, (d.R, -d.I), p);
            z = (BigFloat.Sub(z.R, BigFloat.Div(q.R, n, p), p), BigFloat.Sub(z.I, BigFloat.Div(q.I, n, p), p));
        }
        return new ExactCentre(z.R, z.I);
    }

    private static double Axis(TranscendentalMap map, double zr, double zi) => map == TranscendentalMap.Exp ? zr : Math.Abs(zi);

    // The count, the axis one step before and at the escape.
    private static (int N, double Prev, double Cur) Direct(TranscendentalMap map, Complex l, double bail, (BigFloat R, BigFloat I) z, int maxIter, int p)
    {
        double prev = double.NaN;
        for (int n = 0; n < maxIter; n++)
        {
            double a = z.R.ToDouble(), b = z.I.ToDouble(), cur = Axis(map, a, b);
            if (cur > bail || !double.IsFinite(a) || !double.IsFinite(b)) return (n, prev, cur);
            prev = cur;
            z = F(map, l, z, p);
        }
        return (maxIter, prev, prev);
    }

    // The double loop's crossing, from the oracle's axis values.
    private static double Smooth(int n, double prev, double cur, double bail)
    {
        if (n == 0 || !(cur > prev) || !(prev > 0)) return n;
        double f = (Math.Log(bail) - Math.Log(prev)) / (Math.Log(cur) - Math.Log(prev));
        return n - 1 + Math.Clamp(double.IsNaN(f) ? 0 : f, 0, 1);
    }

    private static (TranscendentalMap Map, Complex L, Complex Guess) View(string v) => v switch
    {
        "sin" => (TranscendentalMap.Sine, 1.0, new Complex(7.4977, 2.7687)),            // sin z = z
        "sin-c" => (TranscendentalMap.Sine, new Complex(0.9, 0.4), new Complex(7.5, 2.7)),
        "cos" => (TranscendentalMap.Cosine, 1.0, new Complex(-9.11, 2.95)),              // cos z = z
        "exp" => (TranscendentalMap.Exp, 0.3, new Complex(1.78, 0)),                     // the bouquet's repelling real point
        "exp-c" => (TranscendentalMap.Exp, 1.0, new Complex(2.0623, 7.5886)),            // e^z = z
        _ => throw new ArgumentException(v),
    };

    private static TranscendentalJuliaCalculator Calc(TranscendentalMap map, Complex l, double bail, ExactCentre c, double zl, int maxIter, int w = W, int h = H)
    {
        var calc = new TranscendentalJuliaCalculator(w, h)
        {
            MaxIterations = maxIter, ColorMap = ColorPalette.BuiltIns[0], Zoom = zl < 300 ? Math.Pow(10, zl) : 1e300,
            FractalParameters = new FractalParameters
            {
                TranscendentalMap = map, TranscendentalLambdaRe = l.Real, TranscendentalLambdaIm = l.Imaginary, TranscendentalBailout = bail,
            },
        };
        calc.SetDeepCentre(c.ToDeep(), c);
        if (zl >= 300) calc.SetZoomLog10(zl);
        return calc;
    }

    // The calculator's counts and smooth counts, and the engine's dz/dz₀, on every third pixel.
    private PerturbationStats Check(string name, TranscendentalMap map, Complex l, double bail, ExactCentre centre, double zl, int maxIter, int minDistinct, bool derivative = true)
    {
        int p = centre.Precision + 96;
        var calc = Calc(map, l, bail, centre, zl, maxIter);
        calc.Calculate(CancellationToken.None);
        Assert.Equal("PT", calc.LastPrecisionLabel);
        int e2 = -(int)Math.Round(zl * Math.Log2(10));
        var pixel = FloatExp.FromLog10(Math.Log10(3.5 / W) - zl);
        var dz = new (double R, double I)[W * H];
        PerturbationEngine.Render(new EntirePlan(map, l.Real, l.Imaginary, bail), centre, pixel.ToDouble(), W, H, maxIter,
            (_, _, _, _, _, _) => { }, CancellationToken.None, pixelScale: zl > 280 ? pixel : null, derivExp2: -e2,
            exitSink: (idx, _, _, _, _, _, a, b) => dz[idx] = (a, b));

        BigFloat At(double v) => BigFloat.Mul(BigFloat.FromDouble(v, p), BigFloat.FromDouble(pixel.M, p), p).ScaleB(pixel.E);
        int total = 0, eq = 0, stable = 0, sm = 0, smooth = 0, dvBad = 0, dv = 0, nm = 0, nmBad = 0;
        var seen = new System.Collections.Generic.HashSet<int>();
        string ex = "";
        double worst = 0;
        object gate = new();
        int step = maxIter > 1000 ? 12 : zl > 200 || (zl > 90 && maxIter > 300) ? 6 : 3;   // the oracle's cost grows with the zoom cubed
        Parallel.For(0, (H / step) * (W / step), k =>
            {
                int x = 1 + step * (k % (W / step)), y = 1 + step * (k / (W / step));
                var z = (R: BigFloat.Add(centre.Re.WithPrecision(p), At(x - W * 0.5), p), I: BigFloat.Add(centre.Im.WithPrecision(p), At(y - H * 0.5), p));
                var (n, prev, cur) = Direct(map, l, bail, z, maxIter, p);
                var moved = Direct(map, l, bail, (BigFloat.Add(z.R, At(1e-9), p), z.I), maxIter, p);
                int idx = y * W + x;
                double dr = 0, di = 0, nx = 0, ny = 0;
                if (derivative && n > 1 && n < maxIter)
                {
                    // dz_n/dz₀ by the chain rule in BigFloat, in units of 2^−e2.
                    var (u, d) = (z, (R: B(1, p), I: BigFloat.Zero(p)));
                    for (int j = 0; j < n; j++) { d = M(Df(map, l, u, p), d, p); u = F(map, l, u, p); }
                    dr = d.R.ScaleB(e2).ToDouble(); di = d.I.ScaleB(e2).ToDouble();
                    var q = M(u, (d.R, -d.I), p);   // the normal, z·conj(dz) of length 1
                    double qr = q.R.ScaleB(e2).ToDouble(), qi = q.I.ScaleB(e2).ToDouble(), ql = Math.Sqrt(qr * qr + qi * qi);
                    if (ql > 1e-25 && double.IsFinite(ql)) (nx, ny) = (qr / ql, qi / ql);
                }
                lock (gate)
                {
                total++; seen.Add(n);
                if (n == moved.N) stable++;
                if (calc.IterationBuffer[idx] != n) { if (n == moved.N && ex.Length < 200) ex += $"({x},{y}) {calc.IterationBuffer[idx]} vs {n}; "; return; }
                eq++;
                if (n >= maxIter) return;
                double want = Smooth(n, prev, cur, bail), wantMoved = Smooth(moved.N, moved.Prev, moved.Cur, bail);
                if (Math.Abs(want - wantMoved) < 1e-3)
                {
                    smooth++;
                    double off = Math.Abs(calc.SmoothBuffer[idx] - want);
                    worst = Math.Max(worst, off);
                    if (off < 5e-3) sm++;
                }
                if (derivative && n > 1)
                {
                    if (!double.IsFinite(dr) || !double.IsFinite(di)) return;
                    dv++;
                    if (!(Math.Sqrt(Math.Pow(dz[idx].R - dr, 2) + Math.Pow(dz[idx].I - di, 2)) <= 1e-4 * Math.Sqrt(dr * dr + di * di))) dvBad++;   // 0 and 0 past e^(−10¹⁰)
                    if (nx != 0 || ny != 0) { nm++; if (calc.NormalXBuffer[idx] * nx + calc.NormalYBuffer[idx] * ny < 0.9999) nmBad++; }
                }
                }
            });
        output.WriteLine($"{name}: {eq}/{total} counts equal, {stable} stable, {seen.Count} distinct ({seen.Min()}..{seen.Max()}); smooth {sm}/{smooth} (worst {worst:E1}), derivative off on {dvBad}/{dv}, normal off on {nmBad}/{nm}; {calc.LastPerturbationStats}");
        Assert.True(seen.Count >= minDistinct, $"{name}: precondition, structure ({seen.Count})");
        Assert.True(stable >= total * 0.9, $"{name}: precondition, above the chaotic floor ({stable}/{total})");
        Assert.True(eq >= stable - total / 50, $"{name}: {eq}/{total}, {stable} stable. {ex}");
        Assert.True(sm >= smooth * 0.98 && smooth > total / 20, $"{name}: smooth counts {sm}/{smooth}");
        if (derivative) Assert.True(dv > total / 20 && dvBad <= dv / 25 && nmBad <= nm / 50 && nm > dv / 4, $"{name}: derivative off on {dvBad} of {dv}, normal on {nmBad} of {nm}");
        // A frame that leans on direct BigFloat iteration takes minutes at 1080p.
        Assert.True(calc.LastPerturbationStats.DirectPixels <= W * H / 100, $"{name}: {calc.LastPerturbationStats.DirectPixels} direct pixels");
        return calc.LastPerturbationStats;
    }

    [Theory]
    [InlineData("sin", 11)]
    [InlineData("cos", 11)]
    [InlineData("exp-c", 11)]
    [InlineData("sin", 40)]
    [InlineData("sin", 100)]
    [InlineData("sin-c", 40)]
    [InlineData("cos", 40)]
    [InlineData("cos", 100)]
    [InlineData("exp", 40)]
    [InlineData("exp-c", 40)]
    [InlineData("exp-c", 100)]
    [InlineData("sin", 320)]
    [InlineData("exp-c", 320)]
    public void Matches_Direct_Iteration_At_A_Repelling_Fixed_Point(string view, int zl)
    {
        var (map, l, guess) = View(view);
        double grow = Math.Log10(DCd(map, l, guess).Magnitude);
        Assert.True(grow > 0.1, "precondition: repelling");
        var c = Solve(map, l, guess, null, BigFloat.PrecisionForZoom(zl) + 96);
        Check($"{view} 1e{zl}", map, l, 50, c, zl, (int)(zl / grow) + 60, 5);
    }

    /// <summary>z₁ = z* + 2π·10¹⁵ (sin z* = z*): a double's last digit there is ~1, so the reference's own
    /// sine is noise unless it is kept modulo 2π.</summary>
    [Theory]
    [InlineData(40)]
    [InlineData(100)]
    public void A_Reference_Far_Along_The_Periodic_Axis_Is_Kept_Modulo_Two_Pi(int zl)
    {
        int p = BigFloat.PrecisionForZoom(zl) + 96;
        var star = Solve(TranscendentalMap.Sine, 1.0, new Complex(7.4977, 2.7687), null, p);
        var far = BigFloat.Add(star.Re, BigFloat.Mul(BigFloatMath.Pi(p + 64).ScaleB(1), B(1e15, p), p), p);
        // sin z₀ = far + i·Im z*, z₀ ≈ π/2 + i·ln(2·far): far from the axis, inside the strip.
        var c = Solve(TranscendentalMap.Sine, 1.0, new Complex(Math.PI / 2 - star.Im.ToDouble() / far.ToDouble(), Math.Log(2 * far.ToDouble())), (far, star.Im), p);
        var z1 = F(TranscendentalMap.Sine, 1.0, (c.Re, c.Im), p);
        Assert.True(BigFloat.Sub(z1.R, far, p).ToDouble() is var e && Math.Abs(e) < 1e-20 && z1.R.ToDouble() > 6e15, "precondition: z₁");
        Check($"far 1e{zl}", TranscendentalMap.Sine, 1.0, 50, c, zl, 2 * zl, 5);
    }

    /// <summary>A centre whose orbit follows a repelling fixed point of λ·sin z (λ real) and then lands on the critical
    /// point π/2. There the frame shrinks from its span d to d², and it grows again along the critical orbit,
    /// which stays on the real line and is chaotic. The wide frame holds pixels that have left the reference
    /// by then beside pixels that have not; the narrow ones lose their span again when they leave, and at
    /// 1e-290 d² is no double. The centre is a third of a frame off, so the reference's f′ there is as large as
    /// the pixels' and has to be right.</summary>
    [Theory]
    [InlineData(1e-290)]
    [InlineData(1e-60)]
    [InlineData(1e-20)]
    [InlineData(1e-10)]
    [InlineData(1e-3)]
    [InlineData(0.05)]
    [InlineData(0.5)]
    public void A_Passage_Of_The_Critical_Point_Matches_Direct_Iteration(double span)
    {
        Complex l = span > 1e-50 ? 4.0 : 20.0;   // 20: the critical orbit grows by ~10 a step, 4: by ~2
        int back = span > 1e-50 ? 70 : 28, cap = back + 160 - (int)((span > 1e-50 ? 8 : 3) * Math.Log10(span));
        int p = 700 + (int)(-2 * Math.Log2(span));
        (BigFloat R, BigFloat I) w = (BigFloatMath.Pi(p).ScaleB(-1), BigFloat.Zero(p));
        double growth = 0;
        for (int k = 0; k < back; k++)
        {
            var g = Math.PI - Complex.Asin(new Complex(w.R.ToDouble(), 0) / l);   // the branch with a repelling fixed point
            var s = Solve(TranscendentalMap.Sine, l, new Complex(g.Real, 0), w, p);
            w = (s.Re, BigFloat.Zero(p));
            growth += Math.Log10(DCd(TranscendentalMap.Sine, l, new Complex(w.R.ToDouble(), 0)).Magnitude);
        }
        double zl = Math.Log10(3.5 / span) + growth;
        int own = BigFloat.PrecisionForZoom(zl);
        var off = BigFloat.Mul(FloatExpB(FloatExp.FromLog10(Math.Log10(3.5) - zl), p), B(0.3, p), p);
        var st = Check($"critical, span {span}, 1e{zl:F1}", TranscendentalMap.Sine, l, 50, new ExactCentre(BigFloat.Add(w.R, off, p), BigFloat.Zero(p)), zl,
                       cap, span > 1e-50 ? 4 : 2, derivative: span > 1e-100);
        output.WriteLine($"{own} bits by the zoom, {st.ReferenceBits} used");
        // The pixels come within (d/W)² of each other, which the zoom does not say.
        if (span <= 1e-60) Assert.True(st.ReferenceBits >= -2 * Math.Log2(span) + 48, "precondition: the passage needs more bits than the zoom");
        if (span >= 1e-3) Assert.Equal(own, st.ReferenceBits);
    }

    private static BigFloat FloatExpB(FloatExp v, int p) => BigFloat.FromDouble(v.M, p).ScaleB(v.E);

    /// <summary>A centre whose own orbit escapes before the frame has grown to 1e-3: every pixel leaves on the
    /// reference's last step (or the one next to it), and needs no other reference.</summary>
    [Theory]
    [InlineData("sin")]
    [InlineData("exp-c")]
    public void A_Reference_That_Escapes_Takes_Its_Frame_Along(string view)
    {
        var (map, l, guess) = View(view);
        int p = BigFloat.PrecisionForZoom(52) + 96;
        var c = Solve(map, l, guess, null, p);
        var off = BigFloat.Mul(B(1e-40, p), B(0.7, p), p);
        c = new ExactCentre(BigFloat.Add(c.Re, off, p), BigFloat.Add(c.Im, off, p));
        var st = Check($"{view}, an escaping centre", map, l, 50, c, 52, 300, 1);
        Assert.True(st.ReferenceLength < 100 && st.References == 1 && st.AlonePixels == 0, $"{st}");
    }

    /// <summary>Points drawn to the attracting point 0 of ½·sin z: the frame shrinks by half on every step for
    /// 3,000 steps, and no picture depends on it, so the reference keeps the zoom's precision.</summary>
    [Fact]
    public void An_Attracted_Frame_Does_Not_Ask_For_More_Bits()
    {
        int p = BigFloat.PrecisionForZoom(40);
        var calc = Calc(TranscendentalMap.Sine, 0.5, 50, new ExactCentre(B(0.7, p), B(0.2, p)), 40, 3000);
        calc.Calculate(CancellationToken.None);
        Assert.All(calc.IterationBuffer, n => Assert.Equal(3000, n));
        Assert.Equal(p, calc.LastPerturbationStats.ReferenceBits);
    }

    /// <summary>An orbit that repeats exactly in double is in set without the rest of its steps: cos z at its
    /// attracting fixed point 0.739…, a frame of it beside escaping pixels, against direct iteration.</summary>
    [Fact]
    public void A_Repeating_Orbit_Stops_And_Is_In_Set()
    {
        var (map, l, guess) = View("cos");
        var c = Solve(map, l, guess, null, 400);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var calc = Calc(map, l, 50, c, 40, 3_000_000);
        calc.Calculate(CancellationToken.None);
        int inSet = calc.IterationBuffer.Count(n => n == 3_000_000);
        output.WriteLine($"{inSet} in set, {clock.ElapsedMilliseconds} ms");
        Assert.True(inSet > W * H / 5 && inSet < W * H * 4 / 5, $"precondition: both kinds ({inSet})");
        var few = Calc(map, l, 50, c, 40, 400);
        few.Calculate(CancellationToken.None);
        for (int i = 0; i < W * H; i++)
            Assert.Equal(few.IterationBuffer[i] == 400 ? 3_000_000 : few.IterationBuffer[i], calc.IterationBuffer[i]);
    }

    /// <summary>No skip where a pixel inside its radius could leave the strip that the reference is still in.</summary>
    [Fact]
    public void A_Skip_Stays_Inside_The_Strip()
    {
        var plan = new EntirePlan(TranscendentalMap.Sine, 1, 0, 50);
        const double room = 1e-9;
        var z = (R: B(0.3, 200), I: B(50 - room, 200));
        BigFloat nr = z.R, ni = z.I;
        plan.RefStep(ref nr, ref ni, z.R, z.R, 200);
        var s = plan.StepAt(0.3, 50 - room, z.R, z.I, nr, ni, 200);
        Assert.True(Math.Sqrt(plan.Level0(s, 0.3, 50 - room, 1e-6).R2) <= room * 1.001);
        Assert.True(Math.Sqrt(plan.Level0(s, 0.3, 40, 1e-6).R2) > 1e-7, "precondition: it is the strip that limits it");
    }

    /// <summary>Every pixel called a glitch: each reference hands it on, until it goes to direct iteration,
    /// whose escape test and point before the escape are their own code.</summary>
    [Fact]
    public void Direct_Pixels_Hand_Over_The_Same_Exit()
    {
        const int w = 24, h = 16, maxIter = 110;
        var (map, l, guess) = View("sin");
        var c = Solve(map, l, guess, null, 400);
        double scale = 3.5 / w / 1e40;
        (int N, double Zr, double Zi, double Pr, double Pi)[] Run(EntirePlan q, out PerturbationStats st)
        {
            var o = new (int, double, double, double, double)[w * h];
            st = PerturbationEngine.Render(q, c, scale, w, h, maxIter, (_, _, _, _, _, _) => { }, CancellationToken.None,
                exitSink: (i, n, a, b, pa, pb, _, _) => o[i] = (n, a, b, pa, pb));
            return o;
        }
        var free = Run(new EntirePlan(map, l.Real, l.Imaginary, 50), out var fs);
        var direct = Run(new EntirePlan(map, l.Real, l.Imaginary, 50) { GlitchTau2 = double.PositiveInfinity }, out var ds);
        output.WriteLine($"references {fs}\ndirect {ds}");
        Assert.True(ds.DirectPixels > w * h / 2 && ds.References == PerturbationEngine.MaxReferences && fs.DirectPixels == 0, "precondition: both ways are used");
        int same = 0;
        for (int i = 0; i < w * h; i++)
        {
            Assert.Equal(direct[i].N, free[i].N);
            if (direct[i].N >= maxIter) { same++; continue; }   // in set: no crossing
            if (Math.Abs(Math.IEEERemainder(free[i].Pr - direct[i].Pr, 2 * Math.PI)) < 1e-4 && Math.Abs(free[i].Pi - direct[i].Pi) < 1e-4) same++;
        }
        Assert.True(same >= w * h * 0.98, $"{same}/{w * h}");
    }

    /// <summary>R = 1000: sinh and exp overflow a double on the way out, so the axis at the escape is ∞.</summary>
    [Theory]
    [InlineData("sin")]
    [InlineData("exp-c")]
    public void A_Bailout_Past_Doubles_Range_Escapes_At_The_Overflow(string view)
    {
        var (map, l, guess) = View(view);
        var c = Solve(map, l, guess, null, BigFloat.PrecisionForZoom(40) + 96);
        Check($"{view} R = 1000", map, l, 1000, c, 40, 110, 4, derivative: false);
    }

    /// <summary>The engine against BigFloat at 1e11 is above; here the double loop, which is the rougher of the
    /// two by then (e^z's last phase, sin of a number near 5e21, is noise in it, so its normals are left out).</summary>
    [Theory]
    [InlineData("sin")]
    [InlineData("cos")]
    [InlineData("exp-c")]
    public void The_Calculator_Agrees_With_Its_Double_Loop_At_The_Switch(string view)
    {
        const int w = 96, h = 64;
        var (map, l, guess) = View(view);
        var c = Solve(map, l, guess, null, 300);
        var deep = Calc(map, l, 50, c, 11, 400, w, h);
        deep.Calculate(CancellationToken.None);
        Assert.Equal("PT", deep.LastPrecisionLabel);
        var sp = Calc(map, l, 50, c, 11, 400, w, h);
        sp.AllowPerturbation = false;
        sp.Calculate(CancellationToken.None);
        Assert.Equal("SP", sp.LastPrecisionLabel);

        int n = w * h, it = 0, smooth = 0, dist = 0, esc = 0, colour = 0;
        for (int i = 0; i < n; i++)
        {
            if (deep.IterationBuffer[i] == sp.IterationBuffer[i]) it++;
            if (deep.ColorBuffer[i] == sp.ColorBuffer[i]) colour++;
            if (sp.IterationBuffer[i] >= 400 || deep.IterationBuffer[i] != sp.IterationBuffer[i]) continue;
            esc++;
            if (Math.Abs(deep.SmoothBuffer[i] - sp.SmoothBuffer[i]) < 0.1) smooth++;
            if (Math.Abs(deep.DistanceBuffer[i] - sp.DistanceBuffer[i]) <= 0.1f * Math.Abs(sp.DistanceBuffer[i])) dist++;
        }
        output.WriteLine($"{view}: counts {it}/{n}, colours {colour}/{n}; escaped {esc}: smooth {smooth}, distance {dist}; {sp.IterationBuffer.Distinct().Count()} distinct");
        Assert.True(sp.IterationBuffer.Distinct().Count() >= 4 && esc > n / 4, "precondition: structure");
        Assert.True(it >= n * 0.98, $"counts {it}/{n}");
        Assert.True(smooth >= esc * 0.95 && dist >= esc * 0.9, $"smooth {smooth}, distance {dist} of {esc}");
    }

    [Fact]
    public void A_Masked_Deep_Frame_Leaves_The_Other_Pixels_Alone()
    {
        var (map, l, guess) = View("sin");
        var c = Solve(map, l, guess, null, 400);
        var full = Calc(map, l, 50, c, 40, 110);
        full.Calculate(CancellationToken.None);
        var masked = Calc(map, l, 50, c, 40, 110);
        masked.PixelMask = Enumerable.Range(0, W * H).Select(i => (byte)(i % 5 == 0 ? 1 : 0)).ToArray();
        masked.Calculate(CancellationToken.None);
        for (int i = 0; i < W * H; i++)
        {
            Assert.Equal(i % 5 == 0 ? full.ColorBuffer[i] : 0u, masked.ColorBuffer[i]);
            Assert.Equal(i % 5 == 0 ? full.IterationBuffer[i] : 0, masked.IterationBuffer[i]);
        }
    }

    [Fact]
    public void The_Switch_The_Limit_And_The_Deep_Centre()
    {
        Assert.Equal(QualityPreset.Deepest.ZoomMax, FamilyDepth.MaxZoomFor(FractalType.TranscendentalJulia));
        var (map, l, guess) = View("sin");
        var c = Solve(map, l, guess, null, 400);
        var calc = Calc(map, l, 50, c, 10.9, 50, 16, 16);
        calc.Calculate(CancellationToken.None);
        Assert.Equal("SP", calc.LastPrecisionLabel);
        Assert.Equal(c, calc.CenterExact);
        calc.CenterX += 1;   // a writer of the head alone: the tail and the exact centre no longer apply
        Assert.Null(calc.CenterExact);
        Assert.Equal(calc.CenterX, calc.GetDeepCentre().Re.X0);
        Assert.Equal(0, calc.GetDeepCentre().Re.X1);
    }

    // ── BigFloatMath ──

    /// <summary>e^{−10¹⁰} and e^{−10²⁰}, which an orbit of λ·e^z meets: the guard bits followed the size of the
    /// argument (hours), and past 1e15 Exp threw.</summary>
    [Fact]
    public void Functions_Of_A_Vanishing_Argument_Cost_Nothing_And_Hold()
    {
        const int p = 200;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var x = BigFloatMath.Exp(B(-1e10, p), p);
        Assert.False(x.IsZero);
        var (s, c) = BigFloatMath.SinCos(x, p);
        Assert.Equal(0, s.CompareTo(x));
        Assert.Equal(0, c.CompareTo(B(1, p)));
        var (sr, si) = BigFloatMath.CSin(BigFloat.Zero(p), x, p);   // i·sinh x
        Assert.True(sr.IsZero);
        Assert.Equal(0, si.CompareTo(x));
        Assert.True(BigFloatMath.Exp(B(-1e20, p), p).IsZero);
        Assert.True(clock.ElapsedMilliseconds < 2000, $"{clock.ElapsedMilliseconds} ms");
        // Either side of the cut-off: sin x = x − x³/6 + …, against the series at a higher precision.
        foreach (int e in new[] { -100, -103, -104, -105, -106, -120 })
        {
            var t = B(1.5, p).ScaleB(e);
            var want = BigFloat.Sub(t, BigFloat.Div(BigFloat.Mul(BigFloat.Mul(t, t, 600), t, 600), B(6, 600), 600), 600);
            var off = BigFloat.Sub(BigFloatMath.SinCos(t, p).Sin, want, 600);
            Assert.True(off.IsZero || Math.Abs(BigFloat.Div(off, t, p).ToDouble()) < Math.ScaleB(1, -p + 2), $"2^{e}");
        }
    }

    [Theory]
    [InlineData(3e2)]
    [InlineData(-7.3e14)]
    [InlineData(1e21)]
    [InlineData(-1e200)]
    public void SinCos_And_ModTwoPi_Hold_For_Any_Size(double x)
    {
        const int p = 200;
        var bx = B(x, p);
        var r = BigFloatMath.ModTwoPi(bx, p);
        Assert.True(Math.Abs(r.ToDouble()) <= Math.PI + 1e-12);
        // x − r is a whole number of turns, by a π of another precision.
        int wide = 1200;
        var turns = BigFloat.Div(BigFloat.Sub(bx.WithPrecision(wide), r.WithPrecision(wide), wide), BigFloatMath.Pi(wide).ScaleB(1), wide);
        Assert.True(Math.Abs(BigFloat.Sub(turns, BigFloatMath.Round(turns, wide), wide).ToDouble()) < 1e-55);
        // The angle sum, sin(x + 1) = sin x cos 1 + cos x sin 1, and sin² + cos² = 1.
        var (s, c) = BigFloatMath.SinCos(bx, p);
        var (s1, c1) = BigFloatMath.SinCos(B(1, p), p);
        var (sum, _) = BigFloatMath.SinCos(BigFloat.Add(bx.WithPrecision(wide), B(1, wide), wide), p);
        Assert.True(Math.Abs(BigFloat.Sub(sum, BigFloat.Add(BigFloat.Mul(s, c1, p), BigFloat.Mul(c, s1, p), p), p).ToDouble()) < 1e-55);
        Assert.True(Math.Abs(BigFloat.Sub(BigFloat.Add(BigFloat.Mul(s, s, p), BigFloat.Mul(c, c, p), p), B(1, p), p).ToDouble()) < 1e-55);
    }
}
