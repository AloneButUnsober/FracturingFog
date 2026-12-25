// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2128 — hash(x), hash(x, y) and rand(seed) in the equation language: the same number in the live view, in every
// loop of a compiled calculator and in the ILGPU kernel; the derivative of a step that only draws one number per
// step; and the picture of the random-iteration example.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using FracturingFog.CalculatorGen;
using FracturingFog.CalculatorGen.Parser;
using FracturingFog.Calculators;
using FracturingFog.Calculators.Generated;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.CPU;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2128SeededHashTests(ITestOutputHelper output)
{
    private const string Dice = "let r = rand(7) in r < 0.5 ? z^-2 + c : z^6 + c";

    private static Complex Step(string dsl, Complex z, Complex c, int n = 0)
    {
        var e = SandboxExpression.Parse(dsl);
        return e.EvalStep(z, c, n, e.NewEnv());
    }

    // ── The function ─────────────────────────────────────────────

    // Computed with Python integers from the definition in SeededHash.cs, not from the C#.
    [Theory]
    [InlineData("hash(0)", 0, 3542436074u)]
    [InlineData("hash(1)", 0, 2239239560u)]
    [InlineData("hash(n)", 2, 3626219923u)]
    [InlineData("hash(-0.75)", 0, 559208284u)]
    [InlineData("hash(0.1)", 0, 2054704679u)]
    [InlineData("hash(0.3 + 0.4*i)", 0, 1455413738u)]
    [InlineData("hash(0.4 + 0.3*i)", 0, 3437823653u)]
    [InlineData("rand(7)", 0, 2110079190u)]
    [InlineData("rand(7)", 1, 1558350045u)]
    [InlineData("hash(n, 7)", 2, 2256205519u)]
    [InlineData("RAND(8)", 1, 264845626u)]
    [InlineData("hash(7, n)", 1, 497810314u)]
    [InlineData("hash(1e300)", 0, 1734318774u)]
    [InlineData("hash(5, 0)", 0, 2508609796u)]
    [InlineData("hash(-(0*n))", 3, 3542436074u)]        // -0 counts as 0
    [InlineData("hash(conj(0*n + 0*i))", 3, 3542436074u)]
    public void The_Number_Is_The_Documented_One(string dsl, int n, uint word)
    {
        var v = Step(dsl, 0, 0, n);
        Assert.Equal(word / 4294967296.0, v.Real);
        Assert.Equal(0.0, v.Imaginary);
    }

    [Fact]
    public void It_Lies_In_The_Range_And_Repeats()
    {
        Assert.True(uint.MaxValue / 4294967296.0 < 1);   // the largest it can be
        Assert.Equal(89572143 / 4294967296.0, SeededHash.Of(double.PositiveInfinity, 0));
        Assert.True(double.IsNaN(SeededHash.Of(double.NaN, 0)) && double.IsNaN(SeededHash.Of(0, double.NaN)));
        Assert.True(double.IsNaN(SeededHash.Of(0, 0, double.NaN, 0)) && double.IsNaN(SeededHash.Of(0, 0, 0, double.NaN)));
        var rng = new Random(1);
        double lo = 1, hi = 0;
        for (int k = 0; k < 200_000; k++)
        {
            double a = BitConverter.Int64BitsToDouble(rng.NextInt64()), b = rng.NextDouble();
            double v = SeededHash.Of(a, b);
            if (double.IsNaN(a)) continue;
            Assert.True(v is >= 0 and < 1);
            Assert.Equal(v, SeededHash.Of(a, b));
            lo = Math.Min(lo, v); hi = Math.Max(hi, v);
        }
        Assert.True(lo < 1e-3 && hi > 0.999);
    }

    // The inputs an equation feeds it: step numbers beside small seeds, and the pixels of a frame. 64 equal bins
    // of the value and 256 of successive pairs; chi-squared stays within 5 standard deviations of its mean.
    [Fact]
    public void Step_Numbers_Seeds_And_Pixels_Give_Even_Numbers()
    {
        void Even(string what, IEnumerable<double> values)
        {
            var v = values.ToArray();
            double Chi(IEnumerable<int> bins, int m, int count)
            {
                var c = new double[m];
                foreach (int b in bins) c[b]++;
                double e = (double)count / m;
                return (c.Sum(x => (x - e) * (x - e) / e) - (m - 1)) / Math.Sqrt(2 * (m - 1));
            }
            double one = Chi(v.Select(x => (int)(x * 64)), 64, v.Length);
            double two = Chi(Enumerable.Range(0, v.Length - 1).Select(i => (int)(v[i] * 16) * 16 + (int)(v[i + 1] * 16)), 256, v.Length - 1);
            output.WriteLine($"{what}: bins {one:F1}, pairs {two:F1}");
            Assert.True(Math.Abs(one) < 5 && Math.Abs(two) < 5, what);
        }
        Even("hash(n)", Enumerable.Range(0, 65536).Select(n => SeededHash.Of(n, 0)));
        Even("rand(seed) along the orbit", Enumerable.Range(0, 128 * 512).Select(k => SeededHash.Of(k % 512, 0, k / 512, 0)));
        Even("rand(seed) along the seeds", Enumerable.Range(0, 128 * 512).Select(k => SeededHash.Of(k / 512, 0, k % 512, 0)));
        Even("pixels", Enumerable.Range(0, 300 * 300).Select(k => SeededHash.Of(-2 + k % 300 * 0.01, -1.5 + k / 300 * 0.01)));
        Even("deep pixels", Enumerable.Range(0, 300 * 300).Select(k => SeededHash.Of(-0.75 + k % 300 * 1e-15, 0.1 + k / 300 * 1e-16)));
    }

    [Fact]
    public void Neighbouring_Seeds_Draw_Unrelated_Numbers()
    {
        for (int s = 0; s < 40; s++)
        {
            double sum = 0;
            for (int n = 0; n < 4096; n++) sum += (SeededHash.Of(n, 0, s, 0) - 0.5) * (SeededHash.Of(n, 0, s + 1, 0) - 0.5) * 12;
            Assert.True(Math.Abs(sum) / Math.Sqrt(4096) < 5, $"seeds {s} and {s + 1}: {sum}");
        }
    }

    [Fact]
    public void Rand_Reads_The_Step_Number_And_Not_A_Local_Called_N()
    {
        Assert.Equal(Step("hash(iter, 3)", 0, 0, 5), Step("var n = 100; return rand(3);", 0, 0, 5));
        Assert.True(SandboxExpression.Parse("z + rand(1)").ReadsIteration);
        Assert.False(SandboxExpression.Parse("z + hash(1)").ReadsIteration);
        // The words are functions only: a saved equation may use them as names.
        Assert.Equal(new Complex(6, 0), Step("let rand = 2 in let hash = 3 in rand*hash", 0, 0));
    }

    [Theory]
    [InlineData("hash()", "takes 1 or 2 arg(s), got 0")]
    [InlineData("hash(z, c, n)", "takes 1 or 2 arg(s), got 3")]
    [InlineData("rand(1, 2)", "takes 1 arg(s), got 2")]
    [InlineData("hsah(z)", "Did you mean 'hash'?")]
    public void A_Wrong_Call_Is_Reported(string dsl, string message)
        => Assert.Contains(message, Assert.Throws<FormatException>(() => SandboxExpression.Parse(dsl)).Message);

    [Fact]
    public void Plots_Take_Hash_And_Systems_Take_Neither()
    {
        Assert.True(PlotExpression.TryParse("hash(x, 2)", out var plot, out _));
        Assert.Equal(SeededHash.Of(1.5, 0, 2, 0), plot!.Eval(1.5));
        Assert.False(PlotExpression.TryParse("rand(2)", out _, out string? why));
        Assert.Contains("one number per iteration", why);
        foreach (var f in new[] { "hash", "rand" })
        {
            Assert.False(RealExpression.IsFunctionName(f));   // still free as a variable name of a system
            Assert.False(RealExpression.TryParse($"x + {f}(x)", new[] { "x" }, out _, out why));
            Assert.Contains("no random numbers", why);
        }
        Assert.Equal("hash(x[, y])", DslSignatures.Find(DslDialect.Complex2D, "hash")!.Display);
        Assert.Equal("rand(seed)", DslSignatures.Find(DslDialect.Complex2D, "rand")!.Display);
    }

    // ── The derivative ───────────────────────────────────────────

    [Theory]
    [InlineData("rand(3)*z^2 + c", true)]
    [InlineData("z^2 + c*hash(5)", true)]
    [InlineData("let r = rand(3) in let s = 2*r in z^2*s + hash(r, s)*c", true)]
    [InlineData("z^2 + c*hash(floor(n/3), n < 2 ? 1 : 0)", true)]     // the arguments themselves need no derivative
    [InlineData("z^2 + c*hash(n^1.5*0.1 + sin(n), exp(-n))", true)]
    [InlineData("z^2 + c + hash(z)", false)]
    [InlineData("z^2 + c + hash(1, prev)", false)]
    [InlineData("let w = 2*c in z^2 + c + hash(w)", false)]
    [InlineData("let w = 2*c in z^2 + c + hash(let v = w in v + 1)", false)]
    public void A_Hash_Of_The_Step_Keeps_The_Exact_Derivative(string dsl, bool holo)
    {
        var e = SandboxExpression.Parse(dsl);
        Assert.Equal(holo, e.IsHolomorphic);
        if (!holo) return;
        var env = e.NewEnv(); var denv = e.NewDualEnv();
        Complex z = new(0.3, 0.2), dz = new(0.7, -0.4), c = new(-0.4, 0.5);
        for (int n = 0; n < 12; n++)
        {
            var (v, d) = e.EvalStepD(z, dz, c, n, denv);
            var plain = e.EvalStep(z, c, n, env);
            Assert.True(Complex.Abs(v - plain) < 1e-15 * (1 + Complex.Abs(plain)), $"step {n}: {v} and {plain}");   // the same draw
            const double h = 1e-6;
            var diff = (e.EvalStep(z + h * dz, c + h, n, env) - e.EvalStep(z - h * dz, c - h, n, env)) / (2 * h);
            Assert.True(Complex.Abs(d - diff) < 1e-7, $"step {n}: {d} and {diff}");
            var (sz, sd) = ScaledEval.Step(e, z, dz, c, n);
            Assert.True(Complex.Abs(sz.ToComplex() - plain) < 1e-13 && Complex.Abs(sd.ToComplex() - d) < 1e-12, $"scaled, step {n}");
        }
    }

    [Fact]
    public void A_Step_Past_Double_Range_Rolls_The_Same_Dice()
    {
        // The scaled evaluation redoes the escaping step (#2127): its branch must be the one the step took.
        var e = SandboxExpression.Parse("(rand(4) < 0.5 ? z^2 : z^3) + hash(z)");
        int low = 0;
        for (int n = 0; n < 40; n++)
        {
            bool two = SeededHash.Of(n, 0, 4, 0) < 0.5;
            if (two) low++;
            var (z, _) = ScaledEval.Step(e, new Complex(1e200, 0), 0, 0, n);
            Assert.Equal(two ? 400 : 600, z.E * Math.Log10(2) + Math.Log10(Complex.Abs(z.M)), 6);
        }
        Assert.InRange(low, 5, 35);
        foreach (string dsl in new[] { "hash(z)", "hash(1, z)", "hash(z, 2*z)", "z^2 + hash(z, c)" })
        {
            e = SandboxExpression.Parse(dsl);
            var c = new Complex(-0.3, 0.7);
            var (small, _) = ScaledEval.Step(e, new Complex(0.5, 0.25), 0, c, 3);
            Assert.Equal(e.EvalStep(new Complex(0.5, 0.25), c, 3, e.NewEnv()).Real, small.ToComplex().Real, 14);
        }
    }

    [Theory]
    [InlineData("rand(3)*z^2 + c", 2.0)]
    [InlineData("z^3 + hash(2)*z + c", 3.0)]
    [InlineData("z^2 + hash(c)", 2.0)]
    [InlineData("z^2 + hash(z)", null)]
    [InlineData("z^2 + hash(1, z)", null)]
    public void The_Degree_Of_The_Step_Is_Known(string dsl, double? degree)
        => Assert.Equal(degree, EquationShape.PolynomialDegree(SandboxExpression.Parse(dsl)));

    // ── Compiled ─────────────────────────────────────────────────

    private const int W = 98, H = 72, Iter = 60;   // two columns past the last group of four

    private static UserEquationCalculator Live(string dsl, double zoom)
    {
        var live = new UserEquationCalculator(W, H)
        {
            Zoom = zoom, MaxIterations = Iter, ColorMap = new HsvPalette(),
            FractalParameters = new FractalParameters { UserEquationSource = dsl, EscapeRadius = 512 },
        };
        live.Compile(dsl);
        live.Calculate(CancellationToken.None);
        return live;
    }

    private static IGeneratedCalculator Hot(string dsl, double zoom, Action<dynamic>? set = null)
    {
        var r = CalculatorGenHotLoad.TryCompileAndLoad(dsl, "S2128Hot");
        Assert.True(r.Ok, r.Error);
        var c = (IGeneratedCalculator)Activator.CreateInstance(r.CalculatorType!, W, H)!;
        c.CenterX = 0; c.CenterY = 0; c.Zoom = zoom; c.MaxIterations = Iter;
        c.ColorMap = new HsvPalette();
        set?.Invoke(c);
        c.Calculate(CancellationToken.None);
        return c;
    }

    // One step decides: |z| is 0 or 1e9 after the first, so a count shows the drawn number's bits.
    [Theory]
    [InlineData("n < 1 ? (hash(c) < 0.5 ? 1e9 : 0) : 0")]
    [InlineData("n < 1 ? (hash(c, 3) < 0.5 ? 1e9 : 0) : 0")]
    [InlineData("n < 1 ? (hash(5, c) < 0.5 ? 1e9 : 0) : 0")]
    [InlineData("n < 9 ? (hash(z, n) + hash(c) < 0.6 ? 1e9 : hash(c + n)*i) : z")]
    public void Every_Pixel_Draws_The_Live_Views_Number(string dsl)
    {
        var live = Live(dsl, 1);
        int escaped = live.IterationBuffer.Count(n => n < Iter);
        Assert.InRange(escaped, W * H / 5, W * H - 1);
        int[] a = Hot(dsl, 1).AdaptiveAaIterations!;
        Assert.Equal(live.IterationBuffer, a);
        output.WriteLine($"{dsl}: {escaped} of {W * H} escape");
    }

    // Whole numbers, so that c at a higher precision gives the same argument: a die for each cell of the plane.
    [Theory]
    [InlineData("n < 1 ? (hash(floor(9*c)) < 0.5 ? 1e9 : 0) : 0")]
    [InlineData("n < 1 ? (hash(floor(9*c), 3) < 0.5 ? 1e9 : 0) : 0")]
    [InlineData("n < 1 ? (hash(5, floor(9*c)) < 0.5 ? 1e9 : 0) : 0")]
    public void Both_Parts_Count_In_The_Deep_Loops(string dsl)
    {
        var live = Live(dsl, 1);
        Assert.InRange(live.IterationBuffer.Count(n => n < Iter), W * H / 5, W * H - 1);
        foreach (string path in new[] { "DD-HP", "QD-HP" })
        {
            var c = Hot(dsl, 1, d =>
            {
                d.UseEngine = false; d.UsePerturbation = false; d.DdDeltaZoomThreshold = 0.0;
                if (path == "QD-HP") d.QdDirectZoomThreshold = 0.0;
            });
            Assert.Equal(path, (string)((dynamic)c).LastPrecisionLabel);
            int same = Enumerable.Range(0, W * H).Count(i => c.AdaptiveAaIterations![i] == live.IterationBuffer[i]);
            output.WriteLine($"{dsl} {path}: {same} of {W * H}");
            Assert.True(same > W * H * 97 / 100, $"{path}: {same} of {W * H}");   // a cell's edge may round either way
        }
    }

    [Theory]
    [InlineData(Dice, 1.0)]
    [InlineData("rand(2)*z^2 + c", 0.6)]
    [InlineData("z^2 + c*(0.5 + hash(0.1*n + 0.3))", 0.6)]                 // an argument that rounds
    [InlineData("hash(floor(n/2), 5) < 0.4 ? z^2 + c : conj(z)^3 + c", 0.8)]
    [InlineData("z^2 + c + 0.2*hash(hash(n), 2)", 0.8)]
    [InlineData("z^2 + c + 0.2*hash(4)", 0.8)]
    public void One_Draw_Per_Step_Gives_The_Same_Frame_At_Every_Precision(string dsl, double zoom)
    {
        var live = Live(dsl, zoom);
        Assert.InRange(live.IterationBuffer.Count(n => n < Iter), 500, W * H - 1);   // precondition
        foreach (string path in new[] { "double", "DD-HP", "QD-HP" })
        {
            var c = Hot(dsl, zoom, d =>
            {
                if (path == "double") return;
                d.UseEngine = false; d.UsePerturbation = false; d.DdDeltaZoomThreshold = 0.0;
                if (path == "QD-HP") d.QdDirectZoomThreshold = 0.0;
            });
            if (path != "double") Assert.Equal(path, (string)((dynamic)c).LastPrecisionLabel);
            int[] got = c.AdaptiveAaIterations!;
            int same = Enumerable.Range(0, W * H).Count(i => got[i] == live.IterationBuffer[i]);
            output.WriteLine($"{dsl} {path}: {same} of {W * H} counts equal");
            Assert.True(same > W * H * 97 / 100, $"{path}: {same} of {W * H}");   // rounding decides a chaotic pixel
        }
    }

    [Fact]
    public void A_Hash_Of_Constants_Leaves_A_Polynomial()
    {
        var p = CalculatorGenApi.Preview("z^2 + hash(4, 2)*c");
        Assert.True(p.Ok && p.SupportsPerturbation && p.SupportsDe, p.Error);
        p = CalculatorGenApi.Preview("z^2 + hash(z)*c");
        Assert.True(p.Ok && !p.SupportsPerturbation && !p.SupportsDe, p.Error);
        p = CalculatorGenApi.Preview("rand(2)*z^2 + c");
        Assert.True(p.Ok && !p.SupportsPerturbation, p.Error);
    }

    private static TPixel[] RunKernel<TPixel, TParams>(Accelerator acc, Type calc, object p) where TPixel : unmanaged where TParams : unmanaged
    {
        using var buf = acc.Allocate1D<TPixel>(W * H);
        var kernel = acc.LoadAutoGroupedStreamKernel(calc.GetMethod("Kernel", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Action<Index1D, ArrayView<TPixel>, TParams>>());
        kernel(W * H, buf.View, (TParams)p);
        acc.Synchronize();
        return buf.GetAsArray1D();
    }

    // ILGPU compiles the kernel itself here (its processor device), so its own form of the bit tricks is run.
    [Theory]
    [InlineData("n < 9 ? (hash(z, n) + hash(c) < 0.6 ? 1e9 : hash(c + n)*i) : z", 1.0, W * H)]
    [InlineData("let r = rand(7) in r < 0.5 ? 1/z^2 + c : z^6 + c", 1.0, W * H * 97 / 100)]   // ILGPU has no form of Complex.Pow, z^-2
    public void The_Kernel_Draws_The_Same_Numbers(string dsl, double zoom, int least)
    {
        var cpu = Hot(dsl, zoom);
        var t = cpu.GetType();
        Type tp = t.GetNestedType("GpuParams")!, px = t.GetNestedType("RawPixel")!;
        object p = Activator.CreateInstance(tp)!;
        double b2 = (double)t.GetField("Bailout2", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
        foreach (var (name, v) in new (string, object)[] { ("Width", W), ("Height", H), ("CenterX", 0.0), ("CenterY", 0.0),
                     ("Scale", 3.5 / (zoom * W)), ("MaxIter", Iter), ("Bailout2", b2) })
            tp.GetField(name)!.SetValue(p, v);
        using var ctx = Context.Create(b => b.CPU());
        using var acc = ctx.CreateCPUAccelerator(0);
        var raw = (Array)GetType().GetMethod(nameof(RunKernel), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(px, tp).Invoke(null, [acc, t, p])!;
        var iterOf = px.GetField("Iter")!;
        int[] got = Enumerable.Range(0, W * H).Select(i => (int)iterOf.GetValue(raw.GetValue(i))!).ToArray();
        int same = Enumerable.Range(0, W * H).Count(i => got[i] == cpu.AdaptiveAaIterations![i]);
        output.WriteLine($"{dsl}: {same} of {W * H}");
        Assert.True(same >= least, $"{same} of {W * H}");
    }

    // ── The example ──────────────────────────────────────────────

    [Fact]
    public void Shared_Dice_Draw_A_Coherent_Picture_And_The_Seed_Changes_It()
    {
        double Alike(int[] n)   // neighbours with nearly the same count
        {
            int k = 0, all = 0;
            for (int y = 0; y < H; y++)
                for (int x = 1; x < W; x++, all++) if (Math.Abs(n[y * W + x] - n[y * W + x - 1]) <= 1) k++;
            return (double)k / all;
        }
        int[] seven = Live(Dice, 1).IterationBuffer, eight = Live(Dice.Replace("7", "8"), 1).IterationBuffer;
        int[] grain = Live("let r = hash(c, n) in r < 0.5 ? z^-2 + c : z^6 + c", 1).IterationBuffer;   // a die per pixel
        double a = Alike(seven), b = Alike(eight), g = Alike(grain);
        int differ = Enumerable.Range(0, W * H).Count(i => seven[i] != eight[i]);
        output.WriteLine($"alike: seed 7 {a:P0}, seed 8 {b:P0}, a die per pixel {g:P0}; {differ} of {W * H} counts change with the seed");
        Assert.True(a > 0.8 && b > 0.8 && g < 0.75);
        Assert.True(differ > W * H / 10);
        Assert.True(seven.Distinct().Count() > 5);
    }

    // ── Text ─────────────────────────────────────────────────────

    [Theory]
    [InlineData("hash(z)", "hash(z)")]
    [InlineData("z^2 + hash(c, 3)", "z^2 + hash(c, 3)")]
    [InlineData("rand(7)*z + c", "hash(n, 7)*z + c")]
    public void Printed_And_Imported_Text_Mean_The_Same(string dsl, string same)
    {
        var ast = CalculatorGenApi.ParseEquation(dsl);
        Assert.Equal(CalculatorGenApi.ParseEquation(same), ast);
        Assert.Equal(ast, EquationParser.Parse(dsl));                                  // CalcGen's own parser
        Assert.Equal(ast, CalculatorGenApi.ParseEquation(AstPrinter.Print(ast)));
        var latex = LatexImporter.Import(AstLatexPrinter.Print(ast));
        Assert.True(latex.Ok, latex.Error);
        Assert.Equal(ast, CalculatorGenApi.ParseEquation(latex.Dsl));
        var ml = MathmlImporter.Import(AstMathmlPrinter.Print(ast));
        Assert.True(ml.Ok, ml.Error);
        Assert.Equal(ast, CalculatorGenApi.ParseEquation(ml.Dsl));
    }

    [Fact]
    public void Rand_Is_Imported_From_Latex()
    {
        var r = LatexImporter.Import("\\operatorname{rand}\\left(7\\right) z + c");
        Assert.True(r.Ok, r.Error);
        Assert.Equal(CalculatorGenApi.ParseEquation("rand(7)*z + c"), CalculatorGenApi.ParseEquation(r.Dsl));
        Assert.False(LatexImporter.Import("\\operatorname{hash}\\left(1, 2, 3\\right)").Ok);
    }
}
