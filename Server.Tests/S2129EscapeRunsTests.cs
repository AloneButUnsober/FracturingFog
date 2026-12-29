// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2129 — a random User Equation run several times per pixel: each run draws its own numbers, the pixel shows
// what its runs did, and one run is the frame as it was.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using FracturingFog.CalculatorGen;
using FracturingFog.Calculators;
using FracturingFog.Calculators.Generated;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.CPU;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2129EscapeRunsTests(ITestOutputHelper output)
{
    /// <summary>A die thrown for the pixel at every step.</summary>
    private const string PerPixel = "z^2 + c + 0.5*(hash(c, n) - 0.5)";
    private const int W = 98, H = 72, Iter = 60;   // two columns past the last group of four

    /// <summary>Shows what it was given.</summary>
    private sealed class Probe : IColorMap
    {
        public ColorPaletteType Type => default;
        public int MaxIterations { get; set; }
        public uint? Out { get; init; }
        uint? IColorMap.OutOfBoundsColor => Out;
        uint IColorMap.InSetColor => 0xFF112233u;
        public readonly System.Collections.Concurrent.ConcurrentBag<(int Range, int Property)> Ranges = [];
        public int AtTheCap;   // the range itself is a theme's in-set colour
        public int Map(float iteration, float distance, int maxIterations) => Map(iteration, distance, maxIterations, 0, 0, 0, 0, 0, 0);
        public int Map(float iteration, float distance, int maxIterations, float nx, float ny, float zr, float zi, float dr, float di)
        {
            Ranges.Add((maxIterations, MaxIterations));
            if (iteration >= maxIterations) System.Threading.Interlocked.Increment(ref AtTheCap);
            return (int)(0x80000000u | (uint)Math.Round(iteration * 1000));
        }
    }

    private static double Shown(uint c) => (c & 0x7FFFFFFF) / 1000.0;

    private static UserEquationCalculator Live(string dsl, int samples, Action<FractalParameters>? set = null, double zoom = 1,
        IColorMap? map = null, bool moving = false, int w = W, int h = H)
    {
        var p = new FractalParameters { UserEquationSource = dsl, EscapeRadius = 512, UserEquationSamples = samples };
        set?.Invoke(p);
        var calc = new UserEquationCalculator(w, h)
        {
            Zoom = zoom, MaxIterations = Iter, ColorMap = map ?? new HsvPalette(), FractalParameters = p, LiveFrame = moving,
        };
        calc.Calculate(CancellationToken.None);
        return calc;
    }

    private static IGeneratedCalculator Hot(string dsl, int samples, Action<dynamic>? set = null, IColorMap? map = null, StopCondition stop = default)
    {
        var r = CalculatorGenHotLoad.TryCompileAndLoad(dsl, "S2129Hot", stop: stop);
        Assert.True(r.Ok, r.Error);
        var c = (IGeneratedCalculator)Activator.CreateInstance(r.CalculatorType!, W, H)!;
        c.CenterX = 0; c.CenterY = 0; c.Zoom = 1; c.MaxIterations = Iter; c.ColorMap = map ?? new HsvPalette();
        c.Samples = samples;
        set?.Invoke(c);
        c.Calculate(CancellationToken.None);
        return c;
    }

    // ── The numbers ──────────────────────────────────────────────

    // Worked out with whole numbers in Python from the description in SeededHash.cs.
    [Theory]
    [InlineData(0u, 0u, "hash(1)", 0, 2239239560u)]
    [InlineData(1u, 0u, "hash(n)", 1, 1640952352u)]
    [InlineData(0u, 1u, "hash(n)", 1, 2783199546u)]
    [InlineData(2u, 7u, "rand(7)", 3, 3910059258u)]
    [InlineData(4095u, 2147483647u, "hash(-0.75*n)", 1, 2134708491u)]
    public void The_Runs_Numbers_Are_The_Documented_Ones(uint run, uint seed, string dsl, int n, uint word)
    {
        var e = SandboxExpression.Parse(dsl).WithRun(run, seed);
        Assert.Equal(word / 4294967296.0, e.EvalStep(0, 0, n, e.NewEnv()).Real);
    }

    [Theory]
    [InlineData("z^2*(0.5 + rand(3)) + hash(2)*c", 24)]
    [InlineData("let r = rand(3) in let s = hash(r, 4) in z^2*s + r*c", 24)]
    [InlineData("(n > 2 ? hash(z, c) : hash(prev)) + hash(4)", 12)]   // two numbers a run, whatever the step
    public void Every_Evaluator_Draws_The_Same_Number_In_A_Run(string dsl, int different)
    {
        var plain = SandboxExpression.Parse(dsl);
        Assert.True(plain.DrawsNumbers);
        var seen = new HashSet<double>();
        for (uint run = 0; run < 6; run++)
        {
            var e = plain.WithRun(run, 9);
            Complex z = new(0.4, -0.3), c = new(-0.6, 0.2), prev = new(0.1, 0.1);
            for (int n = 1; n < 5; n++)
            {
                var v = e.EvalStep(z, c, n, e.NewEnv(), prev);
                seen.Add(v.Real);
                if (e.IsHolomorphic) Assert.Equal(v, e.EvalStepD(z, 1, c, n, e.NewDualEnv(), prev, 0).z);
                var (s, _) = ScaledEval.Step(e, z, 0, c, n, prev);
                Assert.True(Complex.Abs(s.ToComplex() - v) < 1e-14);
            }
        }
        Assert.Equal(different, seen.Count);
        // The expression itself is left as it was.
        Assert.Equal(SandboxExpression.Parse(dsl).EvalStep(1, 2, 3, plain.NewEnv()), plain.EvalStep(1, 2, 3, plain.NewEnv()));
    }

    [Theory]
    [InlineData("z^2 + c", false)]
    [InlineData("z^2 + hash(3)*c", false)]            // of constants: a constant, also when compiled
    [InlineData("let a = 3 in z^2 + hash(a, 1)*c", false)]
    [InlineData("z^2 + hash(3, hash(n))*c", true)]
    [InlineData("let a = n in z^2 + hash(a)*c", true)]
    [InlineData("z^2 + rand(1)*c", true)]
    [InlineData("z^2 + hash(c)", true)]
    public void A_Hash_Of_Constants_Alone_Is_No_Random_Number(string dsl, bool draws)
    {
        var e = SandboxExpression.Parse(dsl);
        Assert.Equal(draws, e.DrawsNumbers);
        Assert.Equal(!draws, ReferenceEquals(e, e.WithRun(3, 1)));
        var r = CalculatorGenHotLoad.TryCompileAndLoad(dsl, "S2129Draws");
        Assert.True(r.Ok, r.Error);
        Assert.Equal(draws, (bool)r.CalculatorType!.GetField("DrawsNumbers")!.GetRawConstantValue()!);
    }

    // ── The statistics ───────────────────────────────────────────

    [Theory]
    [InlineData(EscapeStatistic.Fraction)]
    [InlineData(EscapeStatistic.MeanSmooth)]
    [InlineData(EscapeStatistic.Spread)]
    public void A_Pixel_Shows_What_Its_Runs_Did(EscapeStatistic show)
    {
        const int K = 12;
        const uint seed = 5;
        var map = new Probe();
        var calc = Live(PerPixel, K, p => { p.UserEquationRunColour = show; p.UserEquationRandomSeed = (int)seed; }, map: map);
        Assert.Equal(K, calc.LastRuns);
        int mixed = 0;
        double scale = 3.5 / W;
        for (int y = 1; y < H; y += 3)
            for (int x = 1; x < W; x += 3)
            {
                var c = new Complex((x - W * 0.5) * scale, (y - H * 0.5) * scale);
                var counts = new List<double>();
                for (uint k = 0; k < K; k++)
                {
                    Complex z = 0;
                    for (int n = 0; n < Iter; n++)
                    {
                        double r = Complex.Abs(z);
                        if (r >= 512) { counts.Add(n + 1 - Math.Log2(Math.Log2(r))); break; }
                        z = z * z + c + 0.5 * (SeededHash.Draw(k, seed, c.Real, c.Imaginary, n, 0) - 0.5);
                    }
                }
                int i = y * W + x;
                if (counts.Count == 0)
                {
                    Assert.Equal((0xFF112233u, Iter, 0f), (calc.ColorBuffer[i], calc.IterationBuffer[i], calc.SmoothBuffer[i]));
                    continue;
                }
                if (counts.Count < K) mixed++;
                double mean = counts.Average();
                double sd = counts.Count < 2 ? 0 : Math.Sqrt(counts.Sum(v => (v - mean) * (v - mean)) / (counts.Count - 1));
                Assert.Equal(mean, calc.SmoothBuffer[i], 1e-3);   // the height field, whatever the colour
                Assert.InRange(calc.IterationBuffer[i], 0, Iter - 1);
                Assert.Equal(show switch { EscapeStatistic.Fraction => 100.0 * counts.Count / K, EscapeStatistic.MeanSmooth => mean, _ => sd },
                    Shown(calc.ColorBuffer[i]), 2e-3);
            }
        output.WriteLine($"{show}: {mixed} sampled pixels with some runs escaped");
        Assert.True(mixed > 20, $"{mixed}");
        int range = show == EscapeStatistic.Fraction ? 100 : Iter;
        Assert.All(map.Ranges, r => Assert.Equal((range, range), r));
        Assert.Equal(Iter, map.MaxIterations);
        Assert.Equal(0, map.AtTheCap);
    }

    [Fact]
    public void One_Run_Is_Grain_And_Many_Are_Smooth()
    {
        double[] Fractions(int k, int seed)
        {
            var c = Live(PerPixel, k, p => p.UserEquationRandomSeed = seed, map: new Probe());
            return k == 1 ? c.IterationBuffer.Select(n => n < Iter ? 1.0 : 0.0).ToArray()
                          : c.ColorBuffer.Select(v => v == 0xFF112233u ? 0 : Shown(v) / 100).ToArray();
        }
        double[] truth = Fractions(400, 1);
        double Error(double[] f) => Math.Sqrt(f.Zip(truth, (a, b) => (a - b) * (a - b)).Average());
        // Independent runs: a mean of K is off by sqrt(p(1 - p)/K).
        double Expected(int k) => Math.Sqrt(truth.Average(p => p * (1 - p)) * (1.0 / k + 1.0 / 400));
        foreach (int k in new[] { 1, 16, 64 })
        {
            double e = Error(Fractions(k, 2));
            output.WriteLine($"K = {k}: off by {e:F4}, independent runs {Expected(k):F4}");
            Assert.InRange(e / Expected(k), 0.9, 1.1);
        }
        Assert.InRange(truth.Count(p => p is > 0.1 and < 0.9), W * H / 20, W * H);   // precondition: a real map
    }

    [Fact]
    public void One_Sample_And_An_Equation_Without_Random_Numbers_Are_Untouched()
    {
        foreach (var (dsl, k) in new[] { (PerPixel, 1), ("z^3 - 0.4*z + c", 64), ("z^2 + hash(2)*c", 64) })
        {
            var a = Live(dsl, 1, p => p.UserEquationSamples = new FractalParameters().UserEquationSamples);
            var b = Live(dsl, k, p => p.UserEquationRunColour = EscapeStatistic.Spread);
            Assert.Equal(1, b.LastRuns);
            Assert.True(b.MaskExact);
            Assert.Equal(a.ColorBuffer, b.ColorBuffer);
            Assert.Equal(a.SmoothBuffer, b.SmoothBuffer);
            Assert.Equal(a.NormalXBuffer, b.NormalXBuffer);
        }
    }

    [Fact]
    public void The_Random_Seed_Draws_Another_Picture()
    {
        const string dice = "rand(3) < 0.5 ? z^2 + c : z^3 + c";
        var a = Live(dice, 1); var b = Live(dice, 1, p => p.UserEquationRandomSeed = 1);
        Assert.True(a.IterationBuffer.Zip(b.IterationBuffer).Count(t => t.First != t.Second) > W * H / 10);
        Assert.Equal(a.IterationBuffer, Live(dice, 1, p => p.UserEquationRandomSeed = 0).IterationBuffer);
        // It reaches the z0 seed and the Bail if as well.
        var s = Live("z^2 + c", 1, p => p.UserEquationSeed = "0.6*hash(c)");
        var t = Live("z^2 + c", 1, p => { p.UserEquationSeed = "0.6*hash(c)"; p.UserEquationRandomSeed = 1; });
        Assert.NotEqual(s.IterationBuffer, t.IterationBuffer);
        s = Live("z^2 + c", 8, p => p.UserEquationBailoutCondition = "n > 3 && hash(c) < 0.5", map: new Probe());
        Assert.Equal(8, s.LastRuns);
        Assert.Contains(s.ColorBuffer, v => v != 0xFF112233u && Shown(v) is > 1 and < 99);
        s = Live("z^2 + c", 8, p => p.UserEquationSeed = "0.6*hash(c)", map: new Probe());   // the start of each run too
        Assert.Contains(s.ColorBuffer, v => v != 0xFF112233u && Shown(v) is > 1 and < 99);
    }

    [Fact]
    public void A_Surround_Pixel_Has_No_Height_Whatever_Its_Runs_Did()
    {
        // Some runs of one may meet a Bail if first and be counted.
        EscapeRuns? kept = null;
        var runs = EscapeRuns.Start(ref kept, 3, 1);
        for (int k = 0; k < 4; k++) { runs.Add(0, 5); runs.Add(1, 7 + k); runs.Surround(2); if (k > 1) runs.Add(2, 90); runs.EndRun(); }
        var f = new EscapeRuns.Frame(new uint[3], new int[3], new float[3], new float[3], new float[3]);
        runs.Paint(f, EscapeStatistic.MeanSmooth, new Probe { Out = 0xFF445566u }, Iter, 0xFF112233u, 1, 0, CancellationToken.None);
        Assert.Equal((0xFF445566u, Iter, 0f, 0f), (f.Color[2], f.Iterations[2], f.Smooth[2], f.NormalX[2]));
        Assert.Equal(8.5, Shown(f.Color[1]), 3);
        Assert.InRange(f.NormalX[1], -1f, -0.8f);   // the slope is taken from the counted side only: 3.5 up to the right
    }

    [Fact]
    public void A_Run_That_Meets_Bail_If_Has_Ended()
    {
        // From step 4 on one run in four stops at each step; inside the set nothing else ends a run.
        void Check(IFractalCalculator c, float[] smooth, string what)
        {
            int i = H / 2 * W + W / 2;   // c = 0
            double f = Shown(c.ColorBuffer[i]);
            output.WriteLine($"{what}: {f} % at c = 0, after {smooth[i]} steps");
            Assert.InRange(f, 99.9, 100);
            Assert.InRange(smooth[i], 5, 9);     // 4 + 3 on average
        }
        var live = Live("z^2 + c", 200, p => p.UserEquationBailoutCondition = "n > 3 && rand(1) < 0.25", map: new Probe());
        Check(live, live.SmoothBuffer, "live");
        var hot = Hot("z^2 + c", 200, map: new Probe(), stop: new StopCondition("n > 3 && rand(1) < 0.25", false));
        Check(hot, ((IHeightFieldSource)hot).SmoothBuffer, "compiled");
        Assert.Equal(live.SmoothBuffer[H / 2 * W + W / 2], ((IHeightFieldSource)hot).SmoothBuffer[H / 2 * W + W / 2]);

        // A rarer stop: some runs reach the cap, and each run counts once.
        const string rare = "n > 3 && rand(1) < 0.01";
        live = Live("z^2 + c", 200, p => p.UserEquationBailoutCondition = rare, map: new Probe());
        hot = Hot("z^2 + c", 200, map: new Probe(), stop: new StopCondition(rare, false));
        double expected = 100 * (1 - Math.Pow(0.99, Iter - 4)), at0 = Shown(live.ColorBuffer[H / 2 * W + W / 2]);
        output.WriteLine($"rare: {at0} %, expected {expected:F1}");
        Assert.InRange(at0, expected - 12, expected + 12);   // three standard errors
        Assert.Equal(at0, Shown(hot.ColorBuffer[H / 2 * W + W / 2]));
    }

    // ── Normals ──────────────────────────────────────────────────

    [Theory]
    [InlineData(0)]
    [InlineData(35)]
    public void Normals_Are_The_Gradient_Of_The_Mean_Count(double rotation)
    {
        // Random numbers too small to matter: the ordinary normals are the answer.
        const int w = 240, h = 180;
        var plain = Live("z^2 + c", 1, p => p.UserEquationRotationDegrees = rotation, w: w, h: h);
        var runs = Live("z^2 + c + 1e-13*hash(z)", 4, p => p.UserEquationRotationDegrees = rotation, w: w, h: h);
        Assert.Equal(4, runs.LastRuns);
        var cos = new List<double>();
        for (int i = 0; i < w * h; i++)
            if (plain.SmoothBuffer[i] is > 1 and < 8)   // a gentle slope at this size
                cos.Add(plain.NormalXBuffer[i] * runs.NormalXBuffer[i] + plain.NormalYBuffer[i] * runs.NormalYBuffer[i]);
        cos.Sort();
        output.WriteLine($"{cos.Count} pixels, median {cos[cos.Count / 2]:F5}, 2 % below {cos[cos.Count / 50]:F4}");
        Assert.True(cos.Count > w * h / 3 && cos[cos.Count / 2] > 0.999 && cos[cos.Count / 50] > 0.97);
    }

    [Fact]
    public void Normals_Shrink_Where_The_Runs_Do_Not_Settle_Them()
    {
        var few = Live(PerPixel, 4); var many = Live(PerPixel, 256);
        double Length(UserEquationCalculator c) => Enumerable.Range(0, W * H).Where(i => c.IterationBuffer[i] < Iter && c.SmoothBuffer[i] > 4)
            .Average(i => Math.Sqrt(c.NormalXBuffer[i] * c.NormalXBuffer[i] + c.NormalYBuffer[i] * c.NormalYBuffer[i]));
        output.WriteLine($"4 runs {Length(few):F3}, 256 runs {Length(many):F3}");
        Assert.True(Length(few) + 0.1 < Length(many) && Length(many) <= 1);
        Assert.All(many.NormalXBuffer.Concat(many.NormalYBuffer), v => Assert.InRange(v, -1.0001f, 1.0001f));
    }

    // ── Compiled ─────────────────────────────────────────────────

    [Theory]
    [InlineData(PerPixel, "double")]
    [InlineData("rand(3) < 0.5 ? z^2 + c : z^3 + c", "double")]
    [InlineData("rand(3) < 0.5 ? z^2 + c : z^3 + c", "DD-HP")]
    [InlineData("rand(3) < 0.5 ? z^2 + c : z^3 + c", "QD-HP")]
    [InlineData("z^2 + c + 0.3*hash(floor(4*c), n)", "DD-HP")]
    public void Compiled_Runs_Are_The_Live_Views(string dsl, string path)
    {
        const int K = 16;
        var sw = Stopwatch.StartNew();
        var live = Live(dsl, K, p => p.UserEquationRandomSeed = 3, map: new Probe());
        double liveMs = sw.Elapsed.TotalMilliseconds;
        var hot = Hot(dsl, K, d =>
        {
            d.RandomSeed = 3;
            if (path == "double") return;
            d.UseEngine = false; d.UsePerturbation = false; d.DdDeltaZoomThreshold = 0.0;
            if (path == "QD-HP") d.QdDirectZoomThreshold = 0.0;
        }, new Probe());
        Assert.Equal(K, (int)((dynamic)hot).LastRuns);
        Assert.False(hot.MaskExact);
        if (path != "double") Assert.Equal(path, (string)((dynamic)hot).LastPrecisionLabel);
        // Rounding decides a run of a chaotic pixel now and then: one run is 6 %.
        int same = Enumerable.Range(0, W * H).Count(i => live.ColorBuffer[i] == hot.ColorBuffer[i]);
        double worst = Enumerable.Range(0, W * H).Max(i => Math.Abs(Shown(live.ColorBuffer[i]) - Shown(hot.ColorBuffer[i])) % 1e5);
        var smooth = ((IHeightFieldSource)hot).SmoothBuffer;
        int close = Enumerable.Range(0, W * H).Count(i => Math.Abs(smooth[i] - live.SmoothBuffer[i]) < 0.02);
        sw.Restart(); hot.Calculate(CancellationToken.None);
        output.WriteLine($"live {liveMs:F0} ms, compiled {sw.Elapsed.TotalMilliseconds:F0} ms");
        output.WriteLine($"{path}: {same} of {W * H} fractions equal, worst {worst:F1} %, {close} mean counts equal");
        Assert.True(same > W * H * 97 / 100 && close > W * H * 97 / 100);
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

    [Fact]
    public void The_Kernel_Draws_The_Runs_Numbers()
    {
        var cpu = Hot("z^2 + c + 0.3*hash(c, n)", 1, d => d.RandomSeed = 6);   // run 0, seed 6
        var t = cpu.GetType();
        Type tp = t.GetNestedType("GpuParams")!, px = t.GetNestedType("RawPixel")!;
        object p = Activator.CreateInstance(tp)!;
        foreach (var (name, v) in new (string, object)[] { ("Width", W), ("Height", H), ("CenterX", 0.0), ("CenterY", 0.0), ("Scale", 3.5 / W),
                     ("MaxIter", Iter), ("Bailout2", 512.0 * 512), ("HashRun", 0u), ("HashSeed", 6u) })
            tp.GetField(name)!.SetValue(p, v);
        using var ctx = Context.Create(b => b.CPU());
        using var acc = ctx.CreateCPUAccelerator(0);
        int[] Counts()
        {
            var raw = (Array)GetType().GetMethod(nameof(RunKernel), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(px, tp).Invoke(null, [acc, t, p])!;
            var f = px.GetField("Iter")!;
            return Enumerable.Range(0, W * H).Select(i => (int)f.GetValue(raw.GetValue(i))!).ToArray();
        }
        Assert.Equal(cpu.AdaptiveAaIterations!, Counts());
        tp.GetField("HashRun")!.SetValue(p, 1u);
        Assert.True(Counts().Zip(cpu.AdaptiveAaIterations!).Count(q => q.First != q.Second) > W * H / 10);
    }

    // ── The frame around it ──────────────────────────────────────

    [Fact]
    public void A_Moving_View_Takes_Few_Runs_And_Owes_The_Rest()
    {
        var moving = Live(PerPixel, 64, moving: true);
        Assert.Equal((EscapeRuns.Live, true), (moving.LastRuns, moving.LastFrameApproximate));
        Assert.Equal(Live(PerPixel, EscapeRuns.Live).ColorBuffer, moving.ColorBuffer);
        moving.LiveFrame = false;
        moving.Calculate(CancellationToken.None);
        Assert.Equal((64, false), (moving.LastRuns, moving.LastFrameApproximate));
        Assert.Equal(Live(PerPixel, 64).ColorBuffer, moving.ColorBuffer);
        Assert.False(Live(PerPixel, 6, moving: true).LastFrameApproximate);
        Assert.False(Live("z^2 + c", 64, moving: true).LastFrameApproximate);
        var hot = Hot(PerPixel, 64, d => d.LiveFrame = true);
        Assert.Equal((EscapeRuns.Live, true), ((int)((dynamic)hot).LastRuns, hot.LastFrameApproximate));
    }

    [Fact]
    public void Cancelling_Stops_Within_A_Run()
    {
        var p = new FractalParameters { UserEquationSource = PerPixel, UserEquationSamples = 4096 };
        IFractalCalculator live = new UserEquationCalculator(400, 300) { Zoom = 1, MaxIterations = 200, ColorMap = new HsvPalette(), FractalParameters = p };
        var hot = Hot(PerPixel, 4096, d => { d.Resize(400, 300); d.LiveFrame = true; });
        hot.LiveFrame = false;
        foreach (var calc in new[] { live, hot })
        {
            // #2469: from a thread of its own, and timed from the cancel. A timer waits for a free pool
            // thread, which under the full suite took longer than the limit.
            using var cts = new CancellationTokenSource();
            var sw = Stopwatch.StartNew();
            long cancelled = -1;
            var cancel = new Thread(() => { Thread.Sleep(300); Volatile.Write(ref cancelled, sw.ElapsedMilliseconds); cts.Cancel(); }) { IsBackground = true };
            cancel.Start();
            Assert.ThrowsAny<OperationCanceledException>(() => calc.Calculate(cts.Token));
            long back = sw.ElapsedMilliseconds, at = Volatile.Read(ref cancelled);
            cancel.Join();
            output.WriteLine($"{calc.GetType().Name}: cancelled at {at} ms, back at {back} ms");
            Assert.True(at >= 0 && back - at < 5000, $"cancelled at {at} ms, back at {back} ms");
        }
    }

    [Fact]
    public void The_Surround_And_The_Interior_Keep_Their_Colours()
    {
        var map = new Probe { Out = 0xFF445566u };
        var c = Live("z^2 + 0.1*c + 0.01*hash(c, n)", 8, p => p.EscapeRadius = 4, zoom: 0.2, map: map);
        double scale = 3.5 / W / 0.2;
        int o = 0, inside = 0;
        for (int i = 0; i < W * H; i++)
        {
            bool far = Complex.Abs(new((i % W - W * 0.5) * scale, (i / W - H * 0.5) * scale)) >= 4;
            if (far && c.ColorBuffer[i] == 0xFF445566u) { o++; Assert.Equal((Iter, 0f, 0f), (c.IterationBuffer[i], c.SmoothBuffer[i], c.NormalXBuffer[i])); }
            if (!far) Assert.NotEqual(0xFF445566u, c.ColorBuffer[i]);
            if (c.ColorBuffer[i] == 0xFF112233u) inside++;
        }
        Assert.True(o > 100 && inside > 100, $"{o} {inside}");
        var clear = new UserEquationCalculator(W, H)
        {
            Zoom = 1, MaxIterations = Iter, ColorMap = new Probe(), InteriorAlpha = 128,
            FractalParameters = new FractalParameters { UserEquationSource = PerPixel, UserEquationSamples = 4 },
        };
        clear.Calculate(CancellationToken.None);
        Assert.Contains(0x80112233u, clear.ColorBuffer);
        Assert.DoesNotContain(0xFF112233u, clear.ColorBuffer);
        var hot = Hot(PerPixel, 4, d => d.InteriorAlpha = 128, new Probe());
        Assert.Contains(0x80112233u, hot.ColorBuffer);
        Assert.DoesNotContain(0xFF112233u, hot.ColorBuffer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Adaptive_Contrast_Works_On_The_Mean_Count_Only(bool compiled)
    {
        foreach (var show in Enum.GetValues<EscapeStatistic>())
        {
            IFractalCalculator c = compiled ? Hot(PerPixel, 8, d => d.RunColour = show) : Live(PerPixel, 8, p => p.UserEquationRunColour = show);
            var before = (uint[])c.ColorBuffer.Clone();
            ((dynamic)c).ApplyHistogramEqualization(0.0);
            if (!compiled) Assert.Equal(before, c.ColorBuffer);   // strength 0 redraws the same picture
            ((dynamic)c).ApplyHistogramEqualization(1.0);
            Assert.Equal(show == EscapeStatistic.MeanSmooth, !before.SequenceEqual(c.ColorBuffer));
        }
    }

    [Fact]
    public void Supersampling_Averages_Whole_Pixels()
    {
        var c = Live(PerPixel, 8, p => p.AdaptiveAa = true);
        Assert.False(c.MaskExact);
        var one = (uint[])c.ColorBuffer.Clone();
        var st = Supersampling.AccumulateAlt(c, 4, CancellationToken.None);
        Assert.Equal(4L * W * H, st.PixelSamples);
        Assert.NotEqual(one, c.ColorBuffer);
        Assert.Equal((0.0, 0.0), (c.CenterX, c.CenterY));
    }

    // ── Settings ─────────────────────────────────────────────────

    [Fact]
    public void The_Settings_Travel()
    {
        const FractalType type = FractalType.UserEquation;
        var d = new FractalParameters();
        Assert.Equal((1, EscapeStatistic.Fraction, 0), (d.UserEquationSamples, d.UserEquationRunColour, d.UserEquationRandomSeed));
        var none = RegionFractalParams.Snapshot(type, d);
        Assert.True(none?.UserEquationSamples == null && none?.UserEquationRunColour == null && none?.UserEquationRandomSeed == null);

        static (int, EscapeStatistic, int) Of(FractalParameters p) => (p.UserEquationSamples, p.UserEquationRunColour, p.UserEquationRandomSeed);
        var p = new FractalParameters { UserEquationSamples = 64, UserEquationRunColour = EscapeStatistic.Spread, UserEquationRandomSeed = 11 };
        Assert.Equal(Of(p), Of(p.Clone()));
        var snap = RegionFractalParams.Snapshot(type, p)!;
        var q = new FractalParameters(); snap.ApplyTo(q);
        Assert.Equal(Of(p), Of(q));

        // The live view's command, parsed back.
        var kv = snap.ToKeyValues();
        string cmd = FracturingFog.Cli.BatchCommandBuilder.Build(new FracturingFog.Cli.BatchCommandSnapshot { Fractal = type, Parameters = p, FamilyParams = kv });
        foreach (string key in new[] { "UserEquationSamples=", "UserEquationRunColour=", "UserEquationRandomSeed=" }) Assert.Contains(key, cmd);
        var args = new List<string> { "--x", "0", "--y", "0", "--zoom", "1", "--out", "o.png" };
        foreach (var e in kv) { args.Add(FracturingFog.Batch.BatchFlags.Param); args.Add(e.Key + "=" + e.Value); }
        Assert.True(FracturingFog.Batch.BatchOptions.TryParse(args.ToArray(), 0, out var opts, out string? error), error);
        q = new FractalParameters(); RegionFractalParams.FromKeyValues(opts!.Params, type, out error)!.ApplyTo(q);
        Assert.Equal(Of(p), Of(q));
        RegionFractalParams.ResetFamilyToDefaults(type, q);
        Assert.Equal(Of(d), Of(q));

        RegionFractalParams.FromKeyValues([new("UserEquationRunColour", "MeanSmooth"), new("UserEquationSamples", "999999")], type, out error)!.ApplyTo(q);
        Assert.Equal((EscapeStatistic.MeanSmooth, 4096), (q.UserEquationRunColour, q.UserEquationSamples));

        // A saved equation, and one saved before.
        var entry = new UserEquationEntry { Name = "a", Source = PerPixel, Samples = 64, RunColour = EscapeStatistic.Spread, RandomSeed = 11 };
        var back = System.Text.Json.JsonSerializer.Deserialize<UserEquationEntry>(System.Text.Json.JsonSerializer.Serialize(entry))!;
        q = new FractalParameters(); back.ApplyRenderSettingsTo(q);
        Assert.Equal(Of(p), Of(q));
        Assert.True(back.RenderSettingsMatch(q));
        q.UserEquationRandomSeed = 12;
        Assert.False(back.RenderSettingsMatch(q));
        var old = new UserEquationEntry { Name = "b", Source = "z^2 + c" };
        Assert.DoesNotContain("Samples", System.Text.Json.JsonSerializer.Serialize(old));
        old.ApplyRenderSettingsTo(q);
        Assert.Equal(Of(d), Of(q));
        Assert.True(old.RenderSettingsMatch(q));
    }

    [Fact]
    public void Only_A_User_Equation_Takes_Them()
    {
        IGeneratedCalculator g = new MandelbrotZ3Calculator(8, 8);
        var p = new FractalParameters { UserEquationSamples = 64, UserEquationRunColour = EscapeStatistic.Spread, UserEquationRandomSeed = 4 };
        g.Take(p);
        Assert.Equal((1, EscapeStatistic.Fraction, 0), (g.Samples, g.RunColour, g.RandomSeed));
        g.Take(p, solidRegions: false);
        Assert.Equal((64, EscapeStatistic.Spread, 4), (g.Samples, g.RunColour, g.RandomSeed));
    }
}
