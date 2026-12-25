// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #860 — the User Equation 'Bail if' condition in Compile & Load calculators. The reference is the live
// interpreter (UserEquationCalculator, #544 / #859), which iterates one pixel at a time in double; the
// invariant next to it is a condition that says what an escape radius says, which has to give the frame that
// radius gives, bit for bit, on every precision path.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Intrinsics.X86;
using System.Threading;
using FracturingFog.CalculatorGen;
using FracturingFog.Calculators;
using FracturingFog.Calculators.Generated;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.CPU;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S860StopConditionTests(ITestOutputHelper output)
{
    private const int W = 98, H = 72;   // two columns past the last group of four

    private static StopCondition Beside(string c) => new(c);
    private static StopCondition Only(string c) => new(c, ReplacesModulus: true);

    private static IGeneratedCalculator Hot(string dsl, StopCondition stop, int w = W, int h = H)
    {
        var r = CalculatorGenHotLoad.TryCompileAndLoad(dsl, "S860Hot", stop);
        Assert.True(r.Ok, $"{dsl} / {stop}: {r.Error}");
        return (IGeneratedCalculator)Activator.CreateInstance(r.CalculatorType!, w, h)!;
    }

    private static T At<T>(T c, double x, double y, double zoom, int iter) where T : IFractalCalculator
    {
        c.CenterX = x; c.CenterY = y; c.Zoom = zoom; c.MaxIterations = iter;
        c.ColorMap = new HsvPalette();
        return c;
    }

    private static T Run<T>(T c) where T : IFractalCalculator { c.Calculate(CancellationToken.None); return c; }

    private static UserEquationCalculator Live(string dsl, StopCondition stop, int w = W, int h = H)
    {
        var c = new UserEquationCalculator(w, h);
        c.FractalParameters = new FractalParameters
        {
            UserEquationSource = dsl, UserEquationBailoutCondition = stop.Source,
            UserEquationBailoutReplacesModulus = stop.ReplacesModulus, EscapeRadius = 512,
        };
        c.Compile(dsl);
        Assert.True(c.IsCompiled, c.LastError);
        return c;
    }

    private static Dictionary<string, Array> Buffers(IFractalCalculator c)
        => c.GetType().GetProperties()
            .Where(p => p.PropertyType.IsArray && p.GetIndexParameters().Length == 0 && p.Name != "PixelMask")
            .Select(p => (p.Name, A: p.GetValue(c) as Array))
            .Where(b => b.A != null && b.A.Length == c.Width * c.Height)
            .ToDictionary(b => b.Name, b => b.A!);

    private static void AssertSame(IFractalCalculator expected, IFractalCalculator actual, string what)
    {
        var e = Buffers(expected); var a = Buffers(actual);
        Assert.True(e.Count >= 5, "precondition: colours, counts, smooth values and normals are compared");
        foreach (var (name, x) in e)
            for (int i = 0; i < x.Length; i++)
                if (!Equals(x.GetValue(i), a[name].GetValue(i)))
                    Assert.Fail($"{what}: {name}[{i}] {x.GetValue(i)} vs {a[name].GetValue(i)}");
    }

    private const string CubicNewton = "n == 0 ? c : z - (z^3 - 1)/(3*z^2)";

    public static TheoryData<string, string, bool, double, double, double> Cases() => new()
    {
        // Converged: a step size, with prev and n read by the condition only.
        { "z^2 + c", "n > 0 && abs(z - prev) < 1e-3", false, -0.5, 0, 1.0 },
        { CubicNewton, "n > 0 && abs(z - prev) < 1e-6", false, 0, 0, 1.0 },
        { "z^2 + c", "n > 1 && abs(re(z)) < 0.01 || (n > 40 && !(im(z) > 0))", false, -0.5, 0, 1.0 },
        { "z^2 + c", "norm(z - (0.5 - sqrt(0.25 - c))) < 1e-4*1e-2", false, -0.5, 0, 1.0 },   // a literal product, c in the condition
        { "z^2 + c + 0.3*prev", "let d = z - prev in n > 0 && norm(d) < 1e-6", false, -0.4, 0, 1.0 },    // its own binding; prev in both
        { "conj(z)^2 + c", "arg(z) > 3", false, -0.2, 0, 1.0 },
        // The only escape test.
        { "sin(z) + c", "abs(im(z)) > 50", true, 0, 0, 0.5 },
        { "cos(z) + c", "abs(im(z)) > 50", true, 0, 0, 0.5 },
        { "exp(z) + c", "re(z) > 50", true, -2, 0, 0.45 },
        { "z^3 + c", "re(z) + im(z) > 9", true, 0, 0, 1.0 },
        { "z^2 + c", "n > 25", true, -0.5, 0, 1.0 },   // finite iterates stop at 26; overflow stops earlier
    };

    // A pixel's fate: in set, converged or escaped, with its count. The interpreter keeps IterationBuffer at the
    // cap for a converged pixel, so its count is read from the colour (the map's flat colour of the count).
    private static (string Fate, int Count)[] Fates(IFractalCalculator c, int[] iters, int maxIt)
    {
        var flat = new Dictionary<uint, int>();
        for (int i = maxIt - 1; i >= 0; i--) flat[(uint)c.ColorMap.Map(i, 0f, maxIt, 0f, 0f)] = i;
        return iters.Select((n, i) => n < maxIt ? ("escaped", n)
            : c.ColorBuffer[i] == (uint)c.ColorMap.InSetColor ? ("in set", maxIt)
            : flat.TryGetValue(c.ColorBuffer[i], out int k) ? ("converged", k) : ("unknown", -1)).ToArray();
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_Compiled_Condition_Stops_The_Orbits_The_Live_View_Stops(string dsl, string cond, bool only, double x, double y, double zoom)
    {
        const int iter = 120;
        var stop = new StopCondition(cond, only);
        var live = Run(At(Live(dsl, stop), x, y, zoom, iter));
        Assert.Equal(string.Empty, live.BailoutConditionError);
        var gen = Run(At(Hot(dsl, stop), x, y, zoom, iter));
        Assert.Equal("SP", ((dynamic)gen).LastPrecisionLabel);
        Assert.Equal(!only, (bool)gen.GetType().GetProperty("StopIsConvergence")!.GetValue(null)!);

        var a = Fates(live, live.IterationBuffer, iter);
        var b = Fates(gen, gen.AdaptiveAaIterations!, iter);
        int off = 0, colour = 0;
        for (int i = 0; i < a.Length; i++)
        {
            Assert.NotEqual("unknown", b[i].Fate);
            if (a[i] != b[i]) { off++; continue; }
            if (b[i].Fate != "escaped") Assert.Equal(live.ColorBuffer[i], gen.ColorBuffer[i]);
            else if (Math.Abs(live.SmoothBuffer[i] - ((float[])((dynamic)gen).SmoothBuffer)[i]) > 0.01) colour++;
        }
        var kinds = a.GroupBy(f => f.Fate).ToDictionary(g => g.Key, g => g.Count());
        output.WriteLine($"{dsl} [{cond}{(only ? " only" : "")}]: {string.Join(", ", kinds.Select(k => $"{k.Value} {k.Key}"))}; {off} differ, {colour} smooth values differ");
        // Preconditions: the condition is what decides here.
        Assert.True(kinds.GetValueOrDefault(only ? "escaped" : "converged") > a.Length / 50, "the condition fires");
        Assert.True(a.Select(f => f.Count).Distinct().Count() > 3 || cond == "n > 25", "at more than one count");
        // Two double implementations (Complex against fused multiply-add): chaotic pixels may part by an iterate.
        Assert.True(off <= a.Length / 50, $"{off} of {a.Length} pixels differ from the live view");
        Assert.True(colour <= a.Length / 50, $"{colour} smooth values differ from the live view");
    }

    // A condition that holds at one iterate only: a lane it stopped must not go on when it no longer holds. And
    // 0/0 at the first step: with no radius test such an orbit ends there, beside a radius it runs to the cap.
    [Theory]
    [InlineData("z^2 + c", "n == 5 && re(z) < 0", false)]
    [InlineData("z^2 + c", "n == 5 && re(z) < 0", true)]
    [InlineData("c/z + z^2", "n > 50", true)]
    [InlineData("c/z + z^2", "n > 50", false)]
    [InlineData("exp(z)/z + c", "re(z) > 50", true)]
    public void A_Stop_Is_Final_On_Every_Path(string dsl, string cond, bool only)
    {
        const int iter = 120;
        var stop = new StopCondition(cond, only);
        var live = Run(At(Live(dsl, stop), -0.45, 0.013, 1.0, iter));
        var a = Fates(live, live.IterationBuffer, iter);
        output.WriteLine($"live: {string.Join(", ", a.GroupBy(f => f).OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Count()} {g.Key}"))}");
        foreach (string path in new[] { "SP", "DD-HP", "QD-HP" })
        {
            var gen = At(Hot(dsl, stop), -0.45, 0.013, 1.0, iter);
            dynamic d = gen;
            if (path != "SP") { d.UseEngine = false; d.DdDeltaZoomThreshold = 0.0; }
            if (path == "QD-HP") d.QdDirectZoomThreshold = 0.0;
            Run(gen);
            Assert.Equal(path, (string)d.LastPrecisionLabel);
            var b = Fates(gen, gen.AdaptiveAaIterations!, iter);
            int off = Enumerable.Range(0, a.Length).Count(i => a[i] != b[i]);
            output.WriteLine($"{path}: {off} differ");
            Assert.True(off <= 20, $"{path}: {off} of {a.Length} pixels differ from the live view");
        }
    }

    // ── A condition that says what a radius says ────────────────────────────

    private static readonly Dictionary<string, Type> s_radius4 = new();

    // z² + c generated with escape radius 4 and no condition.
    private static IFractalCalculator Radius4(string dsl)
    {
        lock (s_radius4)
        {
            if (!s_radius4.TryGetValue(dsl, out var t))
            {
                var gen = CalculatorGenApi.Generate(dsl, "S860Radius", bailoutRadius: 4.0);
                Assert.True(gen.Ok, gen.Error);
                s_radius4[dsl] = t = S860Compile.Load(gen.Source, gen.ClassName);
            }
            return (IFractalCalculator)Activator.CreateInstance(t, W, H)!;
        }
    }

    [Theory]
    [InlineData("z^2 + c", "SP")]
    [InlineData("z^2 + c", "DD-HP")]
    [InlineData("z^2 + c", "QD-HP")]
    [InlineData("z^3 + c*z + c", "SP")]
    [InlineData("z^3 + c*z + c", "DD-HP")]
    [InlineData("z^2 + c + 0.3*prev", "QD-HP")]
    [InlineData("conj(z)^2 + c", "DD-HP")]
    public void A_Condition_That_Is_A_Radius_Gives_The_Frame_Of_That_Radius(string dsl, string path)
    {
        void Path(IFractalCalculator c)
        {
            dynamic d = c;
            d.UseEngine = false; d.UsePerturbation = false;
            if (path != "SP") d.DdDeltaZoomThreshold = 0.0;
            d.QdDirectZoomThreshold = path == "QD-HP" ? 0.0 : double.MaxValue;
        }
        var radius = At(Radius4(dsl), -0.4, 0, 1.0, 100);
        var cond = At((IFractalCalculator)Hot(dsl, Only("re(z)*re(z) + im(z)*im(z) >= 16")), -0.4, 0, 1.0, 100);
        Path(radius); Path(cond);
        Run(radius); Run(cond);
        Assert.Equal(path, ((dynamic)cond).LastPrecisionLabel);
        int[] n = ((IGeneratedCalculator)radius).AdaptiveAaIterations!;
        Assert.True(n.Distinct().Count() > 8 && n.Contains(100), "precondition: escapes and an interior");
        if (path == "DD-HP" && dsl == "z^2 + c")
            Assert.Equal("DD-HP4", ((dynamic)radius).LastPrecisionLabel);   // its four-lane loop has no derivative (#2368)
        else { AssertSame(radius, cond, $"{dsl} {path}"); return; }
        foreach (var name in new[] { "IterationBuffer", "SmoothBuffer" })
            Assert.Equal(Buffers(radius)[name], Buffers(cond)[name]);
    }

    [Fact]
    public void A_Condition_Beside_The_Radius_That_Never_Fires_Changes_Nothing()
    {
        foreach (bool deep in new[] { false, true })
        {
            var plain = At(Hot("z^3 + c*z + c", default), 0, 0, 1.0, 100);
            var with = At(Hot("z^3 + c*z + c", Beside("n < 0")), 0, 0, 1.0, 100);
            foreach (dynamic d in new object[] { plain, with })
                if (deep) { d.UseEngine = false; d.UsePerturbation = false; d.DdDeltaZoomThreshold = 0.0; }
            AssertSame(Run(plain), Run(with), deep ? "double-double" : "double");
        }
    }

    // ── The precision paths ─────────────────────────────────────────────────

    [Theory]
    [InlineData("z^2 + c", "n > 0 && abs(z - prev) < 1e-3", false)]
    [InlineData("n == 0 ? c : z - (z^3 - 1)/(3*z^2)", "n > 0 && abs(z - prev) < 1e-6", false)]
    [InlineData("z^2 + c", "n > 1 && norm(z) < 1e-1*1e-1", false)]
    [InlineData("sin(z) + c", "abs(im(z)) > 50", true)]
    public void Double_Double_And_Quad_Double_Stop_Where_Double_Does(string dsl, string cond, bool only)
    {
        const int iter = 80;
        (string, int)[] Frame(string path)
        {
            var c = At(Hot(dsl, new StopCondition(cond, only)), -0.4, 0.1, 0.9, iter);
            dynamic d = c;
            if (path != "SP") d.DdDeltaZoomThreshold = 0.0;
            if (path == "QD-HP") d.QdDirectZoomThreshold = 0.0;
            Run(c);
            Assert.Equal(path, d.LastPrecisionLabel);
            return Fates(c, c.AdaptiveAaIterations!, iter);
        }
        var sp = Frame("SP");
        Assert.True(sp.Count(f => f.Item1 == (only ? "escaped" : "converged")) > sp.Length / 50, "precondition: the condition fires");
        foreach (var path in new[] { "DD-HP", "QD-HP" })
        {
            var hp = Frame(path);
            int off = sp.Where((f, i) => f != hp[i]).Count();
            output.WriteLine($"{path}: {off} of {sp.Length} differ");
            Assert.True(off <= sp.Length / 50, $"{path}: {off} of {sp.Length} pixels differ from the double frame");
        }
    }

    [Fact]
    public void A_Deep_Frame_Iterates_Every_Pixel_And_Says_Why()
    {
        // The convergent basin of z² + c near its attracting fixed point: every pixel converges.
        var c = At(Hot("z^2 + c", Beside("n > 0 && abs(z - prev) < 1e-9")), -0.1, 0.1, 1e13, 500);
        c.SolidRegionSkip = true; c.SolidRegionAuto = false;
        Assert.True(c.MaskExact);
        Run(c);
        dynamic d = c;
        Assert.Equal("DD-HP", d.LastPrecisionLabel);
        Assert.Equal("the stop condition is tested on every iterate", d.EngineRefusal);
        Assert.False(c.SolidRegionsFit);
        Assert.Equal(0, c.Pass.Passes);
        var live = Run(At(Live("z^2 + c", Beside("n > 0 && abs(z - prev) < 1e-9")), -0.1, 0.1, 1e13, 500));
        Assert.Equal(live.ColorBuffer[0], c.ColorBuffer[0]);
        Assert.NotEqual((uint)c.ColorMap.InSetColor, c.ColorBuffer[0]);
        // Without the condition the same equation is on the engine there.
        var plain = Run(At(Hot("z^2 + c", default), -0.1, 0.1, 1e13, 500));
        Assert.Equal("PT", ((dynamic)plain).LastPrecisionLabel);
    }

    [Fact]
    public void The_Vector_Loop_Stops_Where_The_Scalar_One_Does()
    {
        Assert.SkipUnless(Avx2.IsSupported && Fma.IsSupported, "no AVX2");
        // The generated self-test compares the two loops pixel by pixel; tolerance one iterate.
        foreach (var (dsl, stop) in new[] { ("z^2 + c", Beside("n > 0 && abs(z - prev) < 1e-3")), ("z^2 + c", Beside("n > 3 && re(z) < -1")), ("exp(z) + c", Only("re(z) > 50")) })
        {
            var gen = CalculatorGenApi.Generate(dsl, "S860Self", includeSelfTest: true, stop: stop);
            Assert.True(gen.Ok, gen.Error);
            var self = S860Compile.Load(gen.Source, "S860SelfCalculatorSelfTest", gen.SelfTest!);
            object?[] args = { null };
            var pass = (bool)self.GetMethod("Run")!.Invoke(null, args)!;
            output.WriteLine((string)args[0]!);
            Assert.True(pass, $"{dsl} / {stop}\n{args[0]}");
        }
    }

    // The ILGPU kernel's own code, run on the processor over memory of ILGPU's processor device (a real device
    // needs ILGPU to compile the kernel for it, which not every machine can).
    private static TPixel[] RunKernel<TPixel, TParams>(Type calc, object p, int w, int h) where TPixel : unmanaged where TParams : unmanaged
    {
        using var ctx = Context.Create(b => b.CPU());
        using var acc = ctx.CreateCPUAccelerator(0);
        using var buf = acc.Allocate1D<TPixel>(w * h);
        var kernel = calc.GetMethod("Kernel", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Action<Index1D, ArrayView<TPixel>, TParams>>();
        ArrayView<TPixel> view = buf.View;
        for (int i = 0; i < w * h; i++) kernel(i, view, (TParams)p);
        return buf.GetAsArray1D();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Gpu_Kernel_Stops_Where_The_Processor_Does(bool only)
    {
        const int w = 64, h = 48, iter = 100;
        var stop = only ? Only("re(z) + im(z) > 9") : Beside("n > 0 && abs(z - prev) < 1e-3");
        var cpu = Run(At(Hot("z^2 + c", stop, w, h), -0.5, 0, 1.0, iter));
        var a = Fates(cpu, cpu.AdaptiveAaIterations!, iter);
        Assert.Contains(a, f => f.Fate == (only ? "escaped" : "converged"));
        Assert.Contains(a, f => f.Fate == "in set");

        var t = cpu.GetType();
        Type tp = t.GetNestedType("GpuParams")!, px = t.GetNestedType("RawPixel")!;
        object p = Activator.CreateInstance(tp)!;
        double b2 = (double)t.GetField("Bailout2", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
        foreach (var (name, v) in new (string, object)[] { ("Width", w), ("Height", h), ("CenterX", -0.5), ("CenterY", 0.0),
                     ("Scale", 3.5 / w), ("MaxIter", iter), ("Bailout2", b2) })
            tp.GetField(name)!.SetValue(p, v);
        var raw = (Array)GetType().GetMethod(nameof(RunKernel), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(px, tp).Invoke(null, [t, p, w, h])!;
        var iterOf = px.GetField("Iter")!;
        var b = Enumerable.Range(0, w * h).Select(i => (int)iterOf.GetValue(raw.GetValue(i))!)
            .Select(n => n < 0 ? ("converged", ~n) : n >= iter ? ("in set", iter) : ("escaped", n)).ToArray();
        Assert.True(a.Where((f, i) => f != b[i]).Count() <= a.Length / 50);

        var gpu = At(Hot("z^2 + c", stop, w, h), -0.5, 0, 1.0, iter);
        dynamic d = gpu;
        d.UseGpu = true;
        Run(gpu);
        output.WriteLine($"{(string)d.LastPrecisionLabel} {(string)d.LastGpuError}");
        var g = Fates(gpu, gpu.AdaptiveAaIterations!, iter);   // the device's frame, or the fallback's
        Assert.True(a.Where((f, i) => f != g[i]).Count() <= a.Length / 50);
    }

    // ── Colouring ───────────────────────────────────────────────────────────

    [Fact]
    public void Converged_Pixels_Keep_Their_Colour_Under_Interior_Alpha_And_Equalisation()
    {
        const int iter = 120;
        const string dsl = "z^2 + c"; var stop = Beside("n > 30 && im(z) > 0.2");   // leaves an interior too
        var live = At(Live(dsl, stop), -0.5, 0, 1.0, iter); live.InteriorAlpha = 80;
        var gen = At(Hot(dsl, stop), -0.5, 0, 1.0, iter); gen.InteriorAlpha = 80;
        Run(live); Run(gen);
        var iters = gen.AdaptiveAaIterations!;
        uint inSet = ((uint)gen.ColorMap.InSetColor & 0x00FFFFFFu) | (80u << 24);
        int converged = 0, inside = 0, same = 0;
        for (int i = 0; i < iters.Length; i++)
        {
            if (iters[i] < iter) continue;
            if (gen.ColorBuffer[i] == inSet) inside++; else { converged++; Assert.Equal(0xFFu, gen.ColorBuffer[i] >> 24); }
            Assert.Equal(0f, ((float[])((dynamic)gen).SmoothBuffer)[i]);
            if (gen.ColorBuffer[i] == live.ColorBuffer[i]) same++;
        }
        Assert.True(converged > 20 && inside > 20, $"precondition: both kinds ({converged} converged, {inside} in set)");
        Assert.True(same >= (converged + inside) * 0.98);

        var before = gen.ColorBuffer.ToArray();
        ((dynamic)gen).ApplyHistogramEqualization(1.0);
        int moved = 0;
        for (int i = 0; i < iters.Length; i++)
            if (iters[i] >= iter) Assert.Equal(before[i], gen.ColorBuffer[i]);
            else if (before[i] != gen.ColorBuffer[i]) moved++;
        Assert.True(moved > 100, "precondition: the equalisation recolours the exterior");
    }

    [Fact]
    public void The_Periodicity_Check_Sees_What_The_Condition_Reads()
    {
        // c = 0: the orbit is 0, 0, 0, … A condition on n still stops it, long after the state first repeats.
        var c = At(Hot("z^2 + c", Beside("n > 900"), 8, 8), 0, 0, 1e9, 2000);
        Run(c);
        Assert.Equal((uint)c.ColorMap.Map(901, 0f, 2000, 0f, 0f), c.ColorBuffer[4 * 8 + 4]);
        Assert.Equal(0L, (long)((dynamic)c).LastPeriodicPixels);
        // One that reads z and prev leaves the check on, and every buffer as it is without it.
        FractalFrame(true, out var on); FractalFrame(false, out var off);
        Assert.True((long)((dynamic)on).LastPeriodicPixels > 0);
        AssertSame(off, on, "periodicity");
        static void FractalFrame(bool check, out IGeneratedCalculator g)
        {
            g = At(Hot("z^2 + c", Beside("norm(z - prev) < 1e-30 && re(z) > 0.1")), -0.5, 0, 1.0, 3000);
            ((dynamic)g).Periodicity = check;
            Run(g);
        }
    }

    // ── What the generator makes of it ──────────────────────────────────────

    [Fact]
    public void No_Condition_Leaves_No_Trace_And_A_Condition_Leaves_No_Placeholder()
    {
        string Source(StopCondition s)
        {
            var g = CalculatorGenApi.Generate("z^2 + c", "S860Text", stop: s);
            Assert.True(g.Ok, g.Error);
            Assert.DoesNotContain("{{", g.Source);
            return string.Join("\n", g.Source.Split('\n').Where(l => !l.StartsWith("// Generated:")));
        }
        string plain = Source(default);
        Assert.Equal(plain, Source(new StopCondition("  ", ReplacesModulus: true)));   // blank: no condition
        Assert.DoesNotContain("Vector256<double> stopped", plain);
        Assert.DoesNotContain("converged = ", plain);
        Assert.Contains("HasStopCondition => false", plain);
        Assert.Contains("if (r2 >= Bailout2) break;", plain);
        Assert.Contains("Bailout2 = 262144;", plain);
        string only = Source(Only("abs(im(z)) > 50"));
        Assert.Contains("Bailout2 = double.PositiveInfinity;", only);
        Assert.Contains("HasStopCondition => true", only);
        Assert.Contains("HasStopCondition => true", Source(Beside("re(z) > 1")));
    }

    [Theory]
    [InlineData("abs(z - prev <", "Bail if: ")]
    [InlineData("z < foo", "Bail if: ")]
    [InlineData("sqrt(re(c)) < 2", "Bail if: ")]   // real or complex by its value: refused, as in an equation
    public void A_Condition_That_Does_Not_Compile_Is_Refused_With_The_Reason(string cond, string starts)
    {
        var g = CalculatorGenApi.Generate("z^2 + c", "S860Bad", stop: Beside(cond));
        Assert.False(g.Ok);
        Assert.StartsWith(starts, g.Error);
        Assert.Equal(string.Empty, g.Source);
        var p = CalculatorGenApi.Preview("z^2 + c", Beside(cond));
        Assert.False(p.Ok);
        Assert.StartsWith(starts, p.Error);
        Assert.False(CalculatorGenHotLoad.TryCompileAndLoad("z^2 + c", "S860Bad", Beside(cond)).Ok);
    }

    [Fact]
    public void The_Preview_Reports_What_A_Condition_Turns_Off()
    {
        Assert.True(CalculatorGenApi.Preview("z^2 + c") is { SupportsPerturbation: true, SaEnabled: true, SupportsDe: true });
        Assert.True(CalculatorGenApi.Preview("z^2 + c", Beside("n > 9")) is { Ok: true, SupportsPerturbation: false, SaEnabled: false, SupportsDe: true });
    }

    [Fact]
    public void Each_Condition_Is_Its_Own_Calculator_And_The_Same_One_Is_Reused()
    {
        Type T(StopCondition s) => CalculatorGenHotLoad.TryCompileAndLoad("z^2 + c", "S860Cache", s).CalculatorType!;
        var types = new[] { T(default), T(Beside("n > 9")), T(Only("n > 9")), T(Beside("n > 8")) };
        Assert.Equal(4, types.Distinct().Count());
        Assert.Same(types[1], T(Beside(" n > 9 ")));
        Assert.Same(types[0], T(new StopCondition(null, ReplacesModulus: true)));
    }

    // ── Saved calculators ───────────────────────────────────────────────────

    [Fact]
    public void A_Saved_Calculator_Comes_Back_With_Its_Condition()
    {
        string old = CalculatorGenHotLoad.PersistDir;
        string dir = Path.Combine(Path.GetTempPath(), "ff_s860_" + Guid.NewGuid().ToString("N"));
        CalculatorGenHotLoad.PersistDir = dir;
        try
        {
            static bool Has(Type? t, string what) => (bool)t!.GetProperty(what)!.GetValue(null)!;
            string bail = Path.Combine(dir, "S860SavedCalculator" + CalculatorGenHotLoad.StopSuffix);
            foreach (bool only in new[] { false, true })
            {
                var saved = CalculatorGenHotLoad.PersistAndLoad("z^2 + c", "S860Saved", new StopCondition(" n > 9 &&\r\n re(z) > 1 ", only));
                Assert.True(saved.Ok, saved.Error);
                Assert.True(File.Exists(bail));
                var back = Assert.Single(CalculatorGenHotLoad.LoadAllPersisted());
                Assert.Null(back.Error);
                Assert.Equal("z^2 + c", back.Equation);
                Assert.True(Has(back.CalculatorType, "HasStopCondition"));
                Assert.Equal(!only, Has(back.CalculatorType, "StopIsConvergence"));
                Assert.Same(saved.CalculatorType, back.CalculatorType);   // the warm load primes Compile & Load
            }
            // The same name saved again without one.
            Assert.True(CalculatorGenHotLoad.PersistAndLoad("z^2 + c", "S860Saved").Ok);
            Assert.False(File.Exists(bail));
            Assert.False(Has(Assert.Single(CalculatorGenHotLoad.LoadAllPersisted()).CalculatorType, "HasStopCondition"));
            // A file that does not say how the condition is used is reported, not guessed at.
            File.WriteAllText(bail, "n > 9");
            var bad = Assert.Single(CalculatorGenHotLoad.LoadAllPersisted());
            Assert.Null(bad.CalculatorType);
            Assert.Contains("S860SavedCalculator.bail.txt", bad.Error);
        }
        finally
        {
            CalculatorGenHotLoad.PersistDir = old;
            Directory.Delete(dir, recursive: true);
        }
    }
}

/// <summary>#860 — compiles generated sources the loader has no entry for (another radius, a self-test).</summary>
internal static class S860Compile
{
    public static Type Load(string source, string typeName, params string[] more)
    {
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(File.Exists).Select(p => (Microsoft.CodeAnalysis.MetadataReference)Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(p));
        var comp = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("S860_" + typeName + "_" + Guid.NewGuid().ToString("N"),
            more.Prepend(source).Select(s => Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(s)), refs,
            new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: Microsoft.CodeAnalysis.OptimizationLevel.Release, allowUnsafe: true));
        using var ms = new MemoryStream();
        var emit = comp.Emit(ms);
        Assert.True(emit.Success, string.Join("\n", emit.Diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)));
        return Assembly.Load(ms.ToArray()).GetType("FracturingFog.Calculators.Generated." + typeName, throwOnError: true)!;
    }
}
