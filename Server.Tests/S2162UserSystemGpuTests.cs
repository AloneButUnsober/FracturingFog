// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2162 — Physics DSL P3: the RealExpression → HLSL emitter and the fp32 GPU route of User System.
// Independent checks:
//   • the emitted HLSL against the CPU delegate POINTWISE, before any integration: random states
//     (rounded to single precision, as the kernel reads them), every preset system plus one that
//     uses every function and operator of the real language; rates and the step cap within the
//     stated tolerance |gpu − cpu| <= PointwiseTolerance · max(1, |cpu|), the exit-rule fate and
//     body exactly (a step function — floor, round, mod, a comparison — may land on the other side
//     of its jump when single precision rounds an intermediate value: at most 1 state in 1,000);
//   • the golden twins (Hénon–Heiles, restricted three-body) and the other presets on the GPU in
//     fp32 against the CPU in fp64, under the #2049 pass rule: interior pixels (all 8 CPU
//     neighbours share the fate) may differ on at most max(1 in 10,000, 2 x the CPU floor), where
//     the floor is what the CPU itself moves at the tolerance the fp32 kernel runs (the requested
//     one floored at OdeTraceBackends.SingleMinRelTol / SingleMinAbsTol), or with its tolerance moved
//     by one part in 10^12 when that is larger;
//   • the calculator routes to the GPU (status tag "[GPU fp32]") and colours its outcomes with the
//     CPU's code; precision Double, no backend, a remembered compile failure and CPU forced each
//     keep the frame on the CPU with the reason in the route (the batch prints the same route);
//   • the emitter's own rules (products for small integer powers, shared subexpressions as locals,
//     deep chains cut, literals, every function of the language mapped, the node budget);
//   • the precision setting and FF_GPU_USER_SYSTEM survive the command line / catalogue.
// Vulkan runs here (DXC); D3D11 (FXC) is checked by --odegpuprobe usersystem (the test project
// cannot load the Windows-only backend).

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog;
using FracturingFog.Batch;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Cli;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Scattering;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2162UserSystemGpuTests
{
    private readonly ITestOutputHelper _out;
    public S2162UserSystemGpuTests(ITestOutputHelper o) => _out = o;

    /// <summary>The stated pointwise tolerance (relative to max(1, |cpu|)).</summary>
    public const double PointwiseTolerance = 1e-4;

    private static readonly string[] Presets =
    {
        "User System - Driven Pendulum", "User System - Damped Pendulum Wells",
        "User System - Henon-Heiles Twin", "User System - Three-Body Twin",
    };

    // Every function and operator of the real language, on states x, v in [-3, 3].
    private const string EveryFunctionText =
        "// every function and operator of the real language (#2162 emitter check)\n" +
        "state x v\n" +
        "param a = 0.7 [0, 2]\n" +
        "param c = 3 [0, 5]\n" +
        "let r = sqrt(x*x + v*v + 1)\n" +
        "let u = x/(r + 1)\n" +
        "x' = v + sin(x)*cos(a) - tan(0.3*x) + sinh(0.5*x) - cosh(0.3*v) + tanh(v) + exp(-r) + log(r) + sqr(x)*0.1 + abs(v)\n" +
        "v' = asin(u) + acos(v/(r + 1)) + atan(x) + asinh(v) + acosh(r) + atanh(x/(r + 2)) + floor(x) + ceil(v) + round(3*x)" +
        " + trunc(2*v) + sign(x) + fract(v) + pow(r, 1.7) + atan2(v, x) + min(x, v) + max(x, v) + mod(x, 0.7) + clamp(v, -0.5, a)" +
        " + x^3 - 1/r^2 + r^-2 + x^c + (r - 0.5)^a + (x > v ? 1 : 0) + (x < 0 && v > 0) + (x > 0 || v < 0) + (!(x > 0.5))" +
        " + (x <= v) + (x >= v) + (x == v) + (x != v) + (-x)^3 + 1e-30*x + 1e20/(r + 1e20)\n" +
        "launch x v\n" +
        "exit if x^2 + v^2 > 9\n" +
        "exit 5 if v > 2.5\n" +
        "exit floor(x + 5) if x < -2\n" +
        "maxstep = 0.1/(1 + x^2)";

    private static FractalParameters PresetParams(string name, out FractalRegion region)
    {
        region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == name);
        var p = new FractalParameters();
        region.Params!.ApplyTo(p);
        return p;
    }

    private static FracturingFog.Rendering.Vulkan.OdeVulkanKernel? Vulkan()
        => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();

    // ── Emitter rules (no GPU) ─────────────────────────────────────────────────────────────

    private static string EmitOne(string src, out int distinct)
    {
        Assert.True(RealExpression.TryParse(src, new[] { "x", "y" }, out var e, out var err), err);
        return RealExpressionHlsl.Emit(new[] { e! }, new[] { "o" }, k => $"v[{k}]", "t", "", out distinct);
    }

    [Fact]
    public void Emitter_Writes_Small_Integer_Powers_As_Products_And_Shares_Subexpressions()
    {
        Assert.Equal("o = (v[0] * v[0]);\n", EmitOne("x^2", out _));
        Assert.Equal("o = R_div((REAL)1, (v[0] * v[0] * v[0]));\n", EmitOne("x^-3", out _));   // #2163: no bare / on a REAL
        Assert.Equal("REAL t0 = (v[0] + v[1]);\no = (t0 * t0);\n", EmitOne("(x + y)^2", out _));
        Assert.Equal("o = US_pow(v[0], RL(2.5));\n", EmitOne("x^2.5", out _));
        Assert.Equal("o = US_pow(v[0], (REAL)5);\n", EmitOne("pow(x, 5)", out _));
        Assert.Equal("o = (v[0] * v[0]);\n", EmitOne("pow(x, 2)", out _));
        // sin(x + y) + cos(x + y): the sum is computed once.
        string shared = EmitOne("sin(x + y) + cos(x + y)", out _);
        Assert.Equal(1, Count(shared, "(v[0] + v[1])"));
        Assert.Contains("US_sin(t0)", shared);
        Assert.Contains("US_cos(t0)", shared);
        // Logic and comparisons give 1 / 0; a conditional tests non-zero.
        Assert.Equal("o = (v[0] != (REAL)0 && v[1] != (REAL)0 ? (REAL)1 : (REAL)0);\n", EmitOne("x && y", out _));
        Assert.Equal("o = (v[0] < v[1] ? (REAL)1 : (REAL)0);\n", EmitOne("x < y", out _));
        Assert.Equal("o = (v[0] != (REAL)0 ? (REAL)0 : (REAL)1);\n", EmitOne("!x", out _));
        Assert.Equal("o = (v[0] != (REAL)0 ? v[1] : (REAL)2);\n", EmitOne("x ? y : 2", out _));
    }

    [Fact]
    public void Emitter_Cuts_Deep_Chains_Into_Locals_And_Keeps_The_Text_Linear()
    {
        string src = "x";
        for (int i = 0; i < 200; i++) src = (i % 2 == 0 ? "sin(" : "cos(") + src + " + y)";
        string code = EmitOne(src, out int distinct);
        int locals = Count(code, "REAL t");
        _out.WriteLine($"{distinct} distinct nodes, {locals} locals, {code.Length} chars");
        Assert.True(locals >= 200 * 2 / RealExpressionHlsl.MaxInlineDepth - 2, $"{locals} locals");
        Assert.True(code.Length < 200 * 120, $"{code.Length} chars for a 200-deep chain");
        foreach (var line in code.Split('\n'))
            Assert.True(Count(line, "(") <= 2 * RealExpressionHlsl.MaxInlineDepth + 4, "a line nests too deeply: " + line);

        // sqr of sqr of ...: the base is a local, so the text does not double per level.
        string sq = "x + y";
        for (int i = 0; i < 40; i++) sq = "sqr(" + sq + ")";
        string sqCode = EmitOne(sq, out _);
        Assert.True(sqCode.Length < 40 * 60, $"{sqCode.Length} chars for 40 nested sqr");
    }

    [Fact]
    public void Emitter_Literals_Functions_And_Budget()
    {
        Assert.Equal("RL(0.1)", RealExpressionHlsl.Literal(0.1));
        Assert.Equal("(REAL)3", RealExpressionHlsl.Literal(3));
        Assert.Equal("(-(REAL)2)", RealExpressionHlsl.Literal(-2));
        Assert.Equal("(REAL)0", RealExpressionHlsl.Literal(0.0));
        Assert.Equal("(-(REAL)0)", RealExpressionHlsl.Literal(-0.0));
        Assert.Equal("US_NAN", RealExpressionHlsl.Literal(double.NaN));
        Assert.Equal("US_INF", RealExpressionHlsl.Literal(double.PositiveInfinity));
        Assert.Equal("(-US_INF)", RealExpressionHlsl.Literal(double.NegativeInfinity));
        Assert.Equal("RL(1e+20)", RealExpressionHlsl.Literal(1e20));
        Assert.Equal("(-RL(0.25))", RealExpressionHlsl.Literal(-0.25));
        Assert.StartsWith("RLX(1e+300L", RealExpressionHlsl.Literal(1e300));
        Assert.StartsWith("RLX(1e-300L", RealExpressionHlsl.Literal(1e-300));

        // Every function of the real language has a GPU form (and a prelude helper, or an inline form).
        var real = SandboxExpression.FunctionNames.Where(RealExpression.IsFunctionName).ToList();
        Assert.True(real.Count >= 29);
        foreach (var f in real)
        {
            Assert.Contains(f, RealExpressionHlsl.Functions);
            if (f is not ("sqr" or "pow")) Assert.Contains("REAL US_" + f + "(", RealExpressionHlsl.Prelude);
        }

        // The CPU's node budget applies: a system the CPU refuses is not emitted either.
        var vars = new[] { "x" };
        var big = Enumerable.Range(0, RealExpression.MaxDistinctNodes / 2 + 10)
            .Select(i => (RealExpression.TryParse($"sin(x * {i + 2})", vars, out var e, out _) ? e : null)!).ToList();
        Assert.Throws<RealExpressionTooLargeException>(() =>
            RealExpressionHlsl.Emit(big, big.Select((_, i) => "o" + i).ToList(), k => "x", "t", "", out _));

        // A variable the function may not read is an error, not silent garbage.
        Assert.True(RealExpression.TryParse("x + y", new[] { "x", "y" }, out var xy, out _));
        Assert.Throws<InvalidOperationException>(() =>
            RealExpressionHlsl.Emit(new[] { xy! }, new[] { "o" }, k => k == 0 ? "x" : null, "t", "", out _));
    }

    [Fact]
    public void The_Family_Uses_The_Template_Hook_And_Keys_By_The_System()
    {
        var m = UserSystemModel.For(FractalParameters.UserSysDefaultText);
        var info = UserSystemGpu.For(m);
        Assert.Null(info.Refusal);
        Assert.NotNull(info.Family);
        Assert.StartsWith("UserSystem.", info.Family!.Key);
        Assert.Equal(m.Dimension, info.Family.Dimension);   // theta, omega and the carried t
        Assert.Equal(3, info.Family.Dimension);
        Assert.Contains("#define FAM_MAXSTEP_T", info.Family.Hlsl);
        Assert.Contains("dy[2] = (REAL)1;", info.Family.Hlsl);   // t' = 1
        Assert.Contains("FP(2)", info.Family.Hlsl);              // gamma, a param: FP(ParamBase)
        string src = FracturingFog.Rendering.OdeKernelSource.Build(info.Family.Hlsl, info.Family.Dimension, info.Family.Channels, dbl: false);
        Assert.Contains("FAM_HMAX(y, t)", src);

        // #2353: a sine in software doubles, seven times over, took FXC two minutes, so such a system loops over the
        // stages in double; a system of plain arithmetic keeps the unrolled step, which runs faster.
        const string loop = "#if DBL\n#define FAM_STAGE_LOOP 1\n#endif";
        Assert.Contains(loop, info.Family.Hlsl);
        foreach (var (rate, loops) in new[] { ("x*v - x^3/(1 + v^2) + sqrt(abs(x)) - sign(v)", false), ("-tanh(x)", true), ("exp(-x)", true), ("atan2(x, v)", true), ("abs(x)^1.5", true) })
            Assert.Equal(loops, UserSystemGpu.For(UserSystemModel.For($"state x v\nx' = v\nv' = {rate}")).Family!.Hlsl.Contains(loop));

        // Same text = same family; another text = another key; an error has a reason.
        Assert.Same(info, UserSystemGpu.For(UserSystemModel.For(FractalParameters.UserSysDefaultText)));
        var other = UserSystemGpu.For(UserSystemModel.For(RegionFractalParams.UserSysDampedPendulumText));
        Assert.NotEqual(info.Family.Key, other.Family!.Key);
        var bad = UserSystemGpu.For(UserSystemModel.For("state x\nx' = "));
        Assert.Null(bad.Family);
        Assert.False(string.IsNullOrEmpty(bad.Refusal));

        // The built-in families still read FamMaxStep (the hook is off for them).
        string hh = FracturingFog.Rendering.OdeKernelSource.Build(HenonHeilesGpu.Family.Hlsl, 4, HenonHeilesGpu.Channels, dbl: true);
        Assert.DoesNotContain("FAM_MAXSTEP_T 1", hh);
    }

    // ── Pointwise: emitted HLSL vs the CPU delegate (Vulkan) ────────────────────────────────

    [Fact]
    public void Emitted_Hlsl_Matches_The_Cpu_Delegate_Pointwise_When_Present() => Pointwise(single: true);

    /// <summary>#2163 — the same in fp64: the software double library's functions, held to
    /// <see cref="Fp64PointwiseTolerance"/>, on states and params at full double precision.</summary>
    [Fact]
    public void Emitted_Hlsl_Matches_The_Cpu_Delegate_Pointwise_In_Fp64_When_Present() => Pointwise(single: false);

    /// <summary>#2163 — the fp64 pointwise tolerance, relative to max(1, |cpu|): each library function
    /// is within 4 ulps of .NET Math (S2163), so a rate composed of them is many decades inside it.</summary>
    public const double Fp64PointwiseTolerance = 1e-12;

    private void Pointwise(bool single)
    {
        using var k = Vulkan();
        if (k == null) return;   // no Vulkan device
        if (!single && !k.SupportsDouble) return;
        double tol = single ? PointwiseTolerance : Fp64PointwiseTolerance;
        var systems = Presets.Select(n => (n, PresetParams(n, out _).UserSysText)).ToList();
        systems.Add(("every function", EveryFunctionText));
        var rng = new Random(2162);
        foreach (var (name, text) in systems)
        {
            var m = UserSystemModel.For(text);
            Assert.Null(m.Error);
            var sys = m.System!;
            int dim = m.Dimension, n = m.N;
            var pv = sys.Params.Select(q => single ? (double)(float)q.Value : q.Value).ToArray();
            foreach (double t in new[] { 3.25, 250.0 })   // inside and past the time limit (200)
            {
                const int count = 4096;
                const double timeCap = 200.0, stepCap = 0.25;
                var states = new double[count * dim];
                for (int i = 0; i < states.Length; i++) { double v = rng.NextDouble() * 6.0 - 3.0; states[i] = single ? (float)v : v; }
                var g = UserSystemGpu.Probe(k, m, states, count, pv, t, timeCap, stepCap, TestContext.Current.CancellationToken, single);
                Assert.True(g != null, k.LastError);

                var cpu = new UserSystemSystem
                {
                    Model = m, Vars = new double[Math.Max(32, m.VarCount)], Out = new double[256],
                    TimeCap = timeCap, StepCap = stepCap, ClipToCap = sys.Classify != null, Time = t, Gate = -1,
                };
                for (int q = 0; q < pv.Length; q++) cpu.Vars[n + 1 + q] = pv[q];
                double worst = 0, worstStep = 0;
                int fateOff = 0, rateOff = 0, stepOff = 0, finite = 0;
                var ds = new double[dim];
                for (int i = 0; i < count; i++)
                {
                    var s = new ReadOnlySpan<double>(states, i * dim, dim);
                    cpu.Derivative(s, ds);
                    bool off = false;
                    for (int q = 0; q < dim; q++)
                    {
                        double c = ds[q], gq = g![i].Rates[q];
                        if (!double.IsFinite(c) || !double.IsFinite(gq)) { if (double.IsFinite(c) != double.IsFinite(gq)) off = true; continue; }
                        finite++;
                        double e = Math.Abs(gq - c) / Math.Max(1.0, Math.Abs(c));
                        if (e > tol) off = true; else worst = Math.Max(worst, e);
                    }
                    if (off) rateOff++;

                    cpu.Gate = -1;
                    var fate = cpu.Classify(s, out _);
                    (int Fate, int Body) want = fate switch
                    {
                        ScatterFate.Escaped => (2, cpu.Gate),
                        ScatterFate.Running => (0, -1),
                        _ => cpu.Time >= timeCap ? (3, UserSystemGpu.TimeLimitBody) : (3, -1),
                    };
                    if (g![i].Fate != want.Fate || g[i].Body != want.Body) fateOff++;

                    double hc = cpu.MaxStep(s), hg = g[i].MaxStep;
                    double he = Math.Abs(hg - hc) / Math.Max(1.0, Math.Abs(hc));
                    if (he > tol) stepOff++; else worstStep = Math.Max(worstStep, he);
                }
                _out.WriteLine($"{(single ? "fp32" : "fp64")} {name} t={t}: {finite} finite rates, worst {worst:E2} (rates), {worstStep:E2} (step cap); off: {rateOff} rates, {fateOff} fates, {stepOff} step caps of {count}");
                Assert.True(finite > count, $"{name}: too few finite rates ({finite})");
                Assert.True(rateOff <= count / 1000, $"{name} t={t}: {rateOff} states off in the rates");
                Assert.True(fateOff <= count / 1000, $"{name} t={t}: {fateOff} states off in the exit fate");
                Assert.True(stepOff <= count / 1000, $"{name} t={t}: {stepOff} states off in the step cap");
            }
        }
    }

    // ── Fates on the golden twins and the presets (Vulkan, fp32 / fp64 vs CPU fp64) ─────────

    [Fact]
    public void Gpu_Fp32_Fates_Meet_The_Pass_Rule_On_The_Twins_And_Presets_When_Present() => Fates(single: true);

    /// <summary>#2163 — fp64 on the GPU (the software double library) against the #2049 pass rule:
    /// interior pixels that differ at most max(1 in 10,000, twice the CPU's own floor at x(1+1e-12)).</summary>
    [Fact]
    public void Gpu_Fp64_Fates_Meet_The_Pass_Rule_On_The_Twins_And_Presets_When_Present() => Fates(single: false);

    private void Fates(bool single)
    {
        using var k = Vulkan();
        if (k == null) return;
        if (!single && !k.SupportsDouble) return;
        const int w = 96, h = 64;
        foreach (var name in Presets)
        {
            var p = PresetParams(name, out var region);
            var scene = UserSystemScene.Build(p);
            var pTol = PresetParams(name, out _);
            pTol.UserSysTolerance = Math.Max(pTol.UserSysTolerance, OdeTraceBackends.SingleMinRelTol) * (1.0 + 1e-12);
            var sceneTol = UserSystemScene.Build(pTol);
            var pSelf = PresetParams(name, out _);
            pSelf.UserSysTolerance *= 1.0 + 1e-12;
            var sceneSelf = UserSystemScene.Build(pSelf);
            // The fp32 kernel runs the requested tolerances floored as OdeTraceBackends.Params does: the
            // floor scene must run exactly those (User System's absolute tolerance is rtol x 1e-3).
            double wantAbs = Math.Max(scene.Settings.AbsTol, OdeTraceBackends.SingleMinAbsTol);
            Assert.InRange(sceneTol.Settings.AbsTol / wantAbs, 1.0 - 1e-9, 1.0 + 1e-9);

            (double, double) View(int i) => UserSystemCalculator.PlaneAt(i % w + 0.5, i / w + 0.5, w, h, region.CenterX, region.CenterY, region.Zoom);
            var cpu = new int[w * h];
            var cpuTol = new int[w * h];
            var cpuSelf = new int[w * h];
            var items = new List<int>();
            var st = new double[16];
            for (int i = 0; i < w * h; i++)
            {
                var (a, b) = View(i);
                if (scene.NeedsIntegration(a, b, st)) items.Add(i);
            }
            System.Threading.Tasks.Parallel.For(0, w * h, i =>
            {
                Span<double> s = stackalloc double[16];
                var (a, b) = View(i);
                cpu[i] = Code(scene.Trace(a, b, s));
                cpuTol[i] = Code(sceneTol.Trace(a, b, s));
                cpuSelf[i] = Code(sceneSelf.Trace(a, b, s));
            });
            var job = UserSystemGpu.Job(scene, single, out var refusal);
            Assert.True(job != null, refusal);
            var r = k.Trace(new OdeJob
            {
                Family = job!.Family, FamilyParams = job.FamilyParams, RelTol = job.RelTol, AbsTol = job.AbsTol,
                InitialStep = job.InitialStep, MaxSteps = job.MaxSteps, Count = items.Count, Single = single,
                Launches = (first, n, dst) =>
                {
                    var s = new double[16];
                    int dim = job.Family.Dimension;
                    for (int i = 0; i < n; i++) { var (a, b) = View(items[first + i]); scene.LaunchState(a, b, s); Array.Copy(s, 0, dst, i * dim, dim); }
                },
            }, TestContext.Current.CancellationToken);
            Assert.True(r != null, k.LastError);
            var gpu = (int[])cpu.Clone();   // pixels the GPU does not integrate are the CPU's (no integration)
            for (int q = 0; q < items.Count; q++) gpu[items[q]] = Code(UserSystemGpu.OutcomeOf(scene, r!, q));

            bool Interior(int i)
            {
                int x = i % w, y = i / w;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if (xx < 0 || yy < 0 || xx >= w || yy >= h || cpu[yy * w + xx] != cpu[i]) return false;
                    }
                return true;
            }
            int interior = 0, gpuIn = 0, gpuEdge = 0, floorTol = 0, floorSelf = 0, gpuVsTol = 0;
            for (int i = 0; i < w * h; i++)
            {
                bool inn = Interior(i);
                if (inn) interior++;
                if (gpu[i] != cpu[i]) { if (inn) gpuIn++; else gpuEdge++; }
                if (!inn) continue;
                if (cpuTol[i] != cpu[i]) floorTol++;
                if (cpuSelf[i] != cpu[i]) floorSelf++;
                if (gpu[i] != cpuTol[i]) gpuVsTol++;
            }
            int floor = single ? Math.Max(floorTol, floorSelf) : floorSelf;   // fp64 runs the requested tolerance
            int allowed = Math.Max(interior / 10_000, 2 * floor);
            _out.WriteLine($"{name}: {items.Count} traced, {interior} interior; GPU {(single ? "fp32" : "fp64")} differs {gpuIn} interior / {gpuEdge} edge; " +
                           $"CPU floor {floorTol} (fp32 tolerance) / {floorSelf} (x(1+1e-12)); allowed {allowed}; GPU vs CPU at the fp32 tolerance {gpuVsTol}");
            Assert.True(interior > 300, $"{name}: {interior} interior pixels");
            Assert.True(gpuIn <= allowed, $"{name}: {gpuIn} interior pixels differ (allowed {allowed})");
        }
    }

    /// <summary>One comparable code per outcome: the fate, -1 undecided, -2 not a launch.</summary>
    private static int Code(in UserSystemOutcome o) => o.Valid ? o.Gate : -2;

    // ── The calculator's route, live and headless ───────────────────────────────────────────

    private static UserSystemCalculator Render(FractalParameters p, FractalRegion region, int w = 80, int h = 54)
    {
        var c = new UserSystemCalculator(w, h)
        {
            CenterX = region.CenterX, CenterY = region.CenterY, Zoom = region.Zoom, ColorMap = new HsvPalette(), FractalParameters = p,
        };
        c.Calculate(TestContext.Current.CancellationToken);
        return c;
    }

    private static FractalParameters GpuOn(string name, BlackHoleGpuPrecision precision, out FractalRegion region)
    {
        var p = PresetParams(name, out region);
        var fx = p.Lighting; fx.UseGpuRender = true; p.Lighting = fx;
        p.UserSysGpuPrecision = precision;
        return p;
    }

    [Fact]
    public void The_Calculator_Routes_To_The_Gpu_In_Fp32_And_Colours_As_The_Cpu_When_Present()
    {
        using var probe = Vulkan();
        if (probe == null) return;
        var beforeD3D = OdeTraceBackends.D3D11Factory;
        var beforeVk = OdeTraceBackends.VulkanFactory;
        try
        {
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = null;
            OdeTraceBackends.VulkanFactory = () => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
            OdeTraceBackends.Selection = OdeTraceBackends.Choice.Vulkan;
            foreach (var name in new[] { "User System - Driven Pendulum", "User System - Damped Pendulum Wells" })
            {
                UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Gpu;
                var gpu = Render(GpuOn(name, BlackHoleGpuPrecision.Single, out var region), region);
                Assert.Equal(GpuRouteState.Gpu, gpu.LastGpuRoute.State);
                Assert.StartsWith("[GPU fp32: ", gpu.LastGpuRoute.StatusTag);   // #2196 — then the device
                Assert.StartsWith("Vulkan", gpu.LastGpuBackend);

                UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Cpu;
                var cpu = Render(GpuOn(name, BlackHoleGpuPrecision.Single, out _), region);
                Assert.Null(cpu.LastGpuBackend);
                Assert.Equal("CPU forced", cpu.LastGpuRoute.Reason);

                // Same fate → the same colour code: exact for classify fates and flat colours (the
                // time limit, full brightness); escape-time shading follows the exit time, which fp32
                // moves slightly (a unit or two) and, after a long chaotic transient, more — so most
                // pixels, not all, must agree within two units there.
                int same = 0, differ = 0, shadeOff = 0;
                for (int i = 0; i < gpu.ColorBuffer.Length; i++)
                {
                    if (gpu.GateBuffer[i] != cpu.GateBuffer[i]) { differ++; continue; }
                    same++;
                    if (gpu.ColorBuffer[i] == cpu.ColorBuffer[i]) continue;
                    int worst = 0;
                    for (int s = 0; s < 24; s += 8)
                        worst = Math.Max(worst, Math.Abs((int)((gpu.ColorBuffer[i] >> s) & 0xFF) - (int)((cpu.ColorBuffer[i] >> s) & 0xFF)));
                    if (worst > 2) shadeOff++;
                }
                _out.WriteLine($"{name}: {same} same fate ({shadeOff} shaded more than 2 units apart), {differ} differ");
                Assert.True(differ < gpu.ColorBuffer.Length / 50, $"{name}: {differ} pixels differ");
                if (name.Contains("Wells")) Assert.Equal(0, shadeOff);   // classify: no escape-time shading
                else Assert.True(shadeOff <= same / 20, $"{name}: {shadeOff} same-fate pixels shaded apart");
            }
        }
        finally
        {
            UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Auto;
            OdeTraceBackends.Selection = OdeTraceBackends.Choice.Auto;
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = beforeD3D;
            OdeTraceBackends.VulkanFactory = beforeVk;
        }
    }

    [Fact]
    public void A_Frame_The_Gpu_Cannot_Run_Stays_On_The_Cpu_With_The_Reason()
    {
        var beforeD3D = OdeTraceBackends.D3D11Factory;
        var beforeVk = OdeTraceBackends.VulkanFactory;
        const string name = "User System - Driven Pendulum";
        try
        {
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = null;
            OdeTraceBackends.VulkanFactory = null;
            UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Gpu;
            var reference = Render(PresetParams(name, out var region), region);

            // GPU render off: nothing to say.
            Assert.Equal(GpuRouteState.NotRequested, reference.LastGpuRoute.State);
            Assert.Null(reference.LastGpuRoute.StatusTag);

            // Precision Double asks for the fp64 route since #2163: here there is no backend.
            var dbl = Render(GpuOn(name, BlackHoleGpuPrecision.Double, out _), region);
            Assert.Equal(GpuRouteState.CpuFallback, dbl.LastGpuRoute.State);
            Assert.Equal("no GPU backend", dbl.LastGpuRoute.Reason);
            Assert.Equal(reference.ColorBuffer, dbl.ColorBuffer);

            // Single but no backend on this machine.
            var none = Render(GpuOn(name, BlackHoleGpuPrecision.Single, out _), region);
            Assert.Equal("no GPU backend", none.LastGpuRoute.Reason);
            Assert.Equal(reference.ColorBuffer, none.ColorBuffer);

            // A text that does not parse: the yellow frame says so, and so does the route.
            var bad = GpuOn(name, BlackHoleGpuPrecision.Single, out _);
            bad.UserSysText = "state x\nx' = (";
            var err = Render(bad, region);
            Assert.Equal("system text error", err.LastGpuRoute.Reason);
            Assert.All(err.ColorBuffer, c => Assert.Equal(UserSystemCalculator.ErrorColor, c));

            // The drag preview asks for the GPU too (#2197: previews were CPU-only); here there is none.
            var prev = new UserSystemCalculator(80, 54)
            {
                CenterX = region.CenterX, CenterY = region.CenterY, Zoom = region.Zoom, ColorMap = new HsvPalette(),
                FractalParameters = GpuOn(name, BlackHoleGpuPrecision.Single, out _), LowResPreview = true, LowResPreviewScaleOverride = 0.5,
            };
            prev.Calculate(TestContext.Current.CancellationToken);
            Assert.Equal("no GPU backend", prev.LastGpuRoute.Reason);

            // A compile that failed before is remembered: straight to the CPU, with the compiler's words.
            var job = UserSystemGpu.Job(UserSystemScene.Build(PresetParams(name, out _)), true, out _)!;
            UserSystemGpu.RememberFailure(job.Family.Key, OdeTraceBackends.Selection.ToString(), "test: HLSL compile failed — X3000");
            var failed = Render(GpuOn(name, BlackHoleGpuPrecision.Single, out _), region);
            Assert.Equal("GPU compile failed", failed.LastGpuRoute.Reason);
            Assert.Contains("X3000", failed.LastGpuRoute.Detail);
            Assert.Equal(reference.ColorBuffer, failed.ColorBuffer);
        }
        finally
        {
            UserSystemGpu.ForgetFailuresForTests();
            UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Auto;
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = beforeD3D;
            OdeTraceBackends.VulkanFactory = beforeVk;
        }
    }

    [Fact]
    public void Precision_Survives_The_Command_Line_And_The_Env_Choice_Is_Catalogued()
    {
        var p = new FractalParameters { UserSysGpuPrecision = BlackHoleGpuPrecision.Single };
        var snap = RegionFractalParams.Snapshot(FractalType.UserSystemBasins, p)!;
        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
        {
            Fractal = FractalType.UserSystemBasins, Parameters = p, FamilyParams = snap.ToKeyValues(),
        });
        Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var o, out var err), err);
        var q = new FractalParameters();
        RegionFractalParams.FromKeyValues(o.Params, FractalType.UserSystemBasins, out var perr)!.ApplyTo(q);
        Assert.Null(perr);
        Assert.Equal(BlackHoleGpuPrecision.Single, q.UserSysGpuPrecision);
        Assert.Equal(BlackHoleGpuPrecision.Double, new FractalParameters().UserSysGpuPrecision);   // opt-in
        Assert.Equal(BlackHoleGpuPrecision.Single, p.Clone().UserSysGpuPrecision);
        Assert.Contains(EnvVarCatalog.All, e => e.Name == "FF_GPU_USER_SYSTEM");
    }

    private static int Count(string s, string what)
    {
        int n = 0;
        for (int i = s.IndexOf(what, StringComparison.Ordinal); i >= 0; i = s.IndexOf(what, i + what.Length, StringComparison.Ordinal)) n++;
        return n;
    }
}
