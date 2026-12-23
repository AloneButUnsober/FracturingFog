// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2249 (Physics DSL P6 on the GPU, epic #2159) — attractor rules, 'section every' and discrete maps of
// User System on the GPU ODE template. The reference is the CPU route, which S2165 holds to checks of
// its own (a direct Hénon loop, RK4 integrations). Independent checks:
//   • no system that parses is refused for these features any more, and a system without them keeps the
//     shader it had (same family key, no channels);
//   • pointwise (Vulkan, fp32 and fp64): the emitted rates or next state, exits, step cap, the ball a
//     state is in, its settle time and the section period against the CPU delegates on random states;
//   • trajectory by trajectory (Vulkan; D3D11 is the probe's, --odegpuprobe usersystem): fate, time, steps and final state of the S2165 test
//     systems, where the settle clock, the sections, the iteration number and the classify rule each
//     decide the outcome. A kernel never measured starts at 16 attempts per pass, so the settle clock and
//     the section count come back from the saved state many times in each trace;
//   • the three presets meet the #2049 pass rule on the GPU in fp32 and fp64: interior pixels that differ
//     at most max(1 in 10,000, twice the CPU's own floor).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FracturingFog;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2249UserSystemGpuP6Tests
{
    private readonly ITestOutputHelper _out;
    public S2249UserSystemGpuP6Tests(ITestOutputHelper o) => _out = o;

    private static readonly string[] Presets =
    {
        "User System - Henon Map", "User System - Duffing Wells", "User System - Driven Duffing Sections",
    };

    // The systems of S2165 (each decides its outcome by one of the features), and two that combine them.
    private static readonly (string Name, string Text, double MaxTime, double MaxStep)[] Systems =
    {
        ("settle after entry", "state x y\nx' = -x\ny' = 0\nattractor home at 0 0 radius 0.1 for 5", 200, 0.01),
        ("pass through", "state x v\nx' = v\nv' = -x\nattractor A at 1 0 radius 0.2 for 1", 30, 0.01),
        ("settle on entry", "state x v\nx' = v\nv' = -x\nattractor A at 1 0 radius 0.2", 30, 0.01),
        ("shared fates", "state x y\nx' = 3 - x\ny' = 0\nexit if x > 10\nattractor rest at 3 0 radius 0.1 for 1\nexit if x < -10", 200, 0.25),
        ("params and lets", "state x y\nparam a = 2 [0, 5]\nlet h = a/2\nx' = (1 + a) - x\ny' = -a - y\nattractor A at 1 + a, -a radius h for a/4", 100, 0.1),
        ("two balls in order", "state x y\nx' = 0.5 - 0.1*x\ny' = 0\nattractor B at 1 0 radius 1 for 3\nattractor A at 2 0 radius 1.5 for 2", 100, 0.05),
        // A driven damped oscillator: at t = 2 pi k its steady state is x = 0, v = F/c (x = (F/c) sin t).
        ("driven sections", "state x v\nparam c = 0.3 [0, 1]\nparam F = 0.5 [0, 1]\nx' = v\nv' = -c*v - x + F*cos(t)\nsection every 2*pi\nattractor S at 0, F/c radius 0.3 for 4*pi", 60, 0.1),
        ("sections alone", "state x v\nx' = v\nv' = -x - 0.1*v\nsection every 1.5\nclassify x > 0 ? 1 : 0", 20, 0.25),
        ("period from the launch", "state x v\nx' = v\nv' = -x - 0.2*v\nsection every 1 + x^2\nattractor O at 0 0 radius 0.3 for 2", 100, 0.25),
        ("counting map", "state x y\nx -> x + 1\ny -> t\nclassify mod(y + x, 3)", 10, 0.25),
        ("classify map", "state x y\nx -> x/2\ny -> y\nclassify y > 0 ? 1 : 0", 20, 0.25),
        ("swap map", "state x y\nx -> y\ny -> x\nclassify x > y ? 1 : 0", 3, 0.25),
        ("map attractor", "state x y\nx -> x/2\ny -> y/2\nattractor zero at 0 0 radius 0.01 for 3", 200, 0.25),
        ("map exits by t", "state x y\nx -> x + 0.1*y\ny -> y\nexit if t >= 7 && x > 0\nexit 4 if x < -5", 50, 0.25),
    };

    private static FractalParameters WithText(string text, double maxTime, double maxStep)
        => new() { UserSysText = text, UserSysMaxTime = maxTime, UserSysMaxStep = maxStep };

    private static FractalParameters PresetParams(string name, out FractalRegion region)
    {
        region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == name);
        var p = new FractalParameters();
        region.Params!.ApplyTo(p);
        return p;
    }

    private static IOdeTraceKernel? Vulkan() => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();

    private static OdeJob JobOf(UserSystemScene scene, bool single, IReadOnlyList<(double A, double B)> launches, int? maxSteps = null)
    {
        var job = UserSystemGpu.Job(scene, single, out var refusal);
        Assert.True(job != null, refusal);
        int dim = job!.Family.Dimension;
        return new OdeJob
        {
            Family = job.Family, FamilyParams = job.FamilyParams, RelTol = job.RelTol, AbsTol = job.AbsTol,
            InitialStep = job.InitialStep, MaxSteps = maxSteps ?? job.MaxSteps, Count = launches.Count, Single = single,
            Launches = (first, n, dst) =>
            {
                var s = new double[16];
                for (int i = 0; i < n; i++) { scene.LaunchState(launches[first + i].A, launches[first + i].B, s); Array.Copy(s, 0, dst, i * dim, dim); }
            },
        };
    }

    // ── The GPU form (no GPU) ─────────────────────────────────────────────

    [Fact]
    public void Maps_Attractors_And_Sections_Have_A_Gpu_Form()
    {
        foreach (var name in Presets)
        {
            var info = UserSystemGpu.For(UserSystemModel.For(PresetParams(name, out _).UserSysText));
            Assert.Null(info.Refusal);
            Assert.NotNull(info.Family);
        }
        string Hlsl(string text) => UserSystemGpu.For(UserSystemModel.For(text)).Family!.Hlsl;
        int Channels(string text) => UserSystemGpu.For(UserSystemModel.For(text)).Family!.Channels;
        string def = FractalParameters.UserSysDefaultText;
        Assert.Contains("#define FAM_MAP 1", Hlsl(Systems.Single(s => s.Name == "swap map").Text));
        Assert.Contains("#define FAM_MAXSTEP_CH 1", Hlsl(def + "\nsection every 1"));
        Assert.Equal(2, Channels(def + "\nsection every 1"));
        Assert.Equal(2, Channels(def + "\nattractor A at 0 0 radius 1"));
        Assert.Equal(4, Channels(def + "\nsection every 1\nattractor A at 0 0 radius 1"));

        // A system with none of them is written as before.
        Assert.Equal(0, Channels(def));
        foreach (string hook in new[] { "FAM_MAP", "FAM_CHECK_STATE", "FAM_MAXSTEP_CH", "UsCheck", "UsStart" })
            Assert.DoesNotContain(hook, Hlsl(def));
        Assert.Contains("int FamClassify(REAL y[DIM], REAL t, REAL ch[NCH], out int body) { return UsClassify(y, t, body); }", Hlsl(def));
    }

    [Fact]
    public void A_Map_Runs_Its_Iterations_Whatever_The_Step_Budget()
    {
        var p = WithText("state x y\nx -> x + 1\ny -> t", 12.7, 0.25);
        p.UserSysStepBudget = 1000;
        var scene = UserSystemScene.Build(p);
        Assert.Equal(12, scene.MapIterations);
        var job = UserSystemGpu.Job(scene, true, out _)!;
        Assert.Equal(12, job.MaxSteps);
        Assert.Equal(12.0, job.FamilyParams[0]);
        p.UserSysMaxTime = 5000;   // more iterations than the integrator's step budget
        Assert.Equal(5000, UserSystemGpu.Job(UserSystemScene.Build(p), true, out _)!.MaxSteps);
        p.UserSysMaxTime = 0.2;
        Assert.Equal(1, UserSystemScene.Build(p).MapIterations);
    }

    // ── Pointwise (Vulkan) ────────────────────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_Emitted_Functions_Match_The_Cpu_Delegates_When_Present(bool single)
    {
        using var k = Vulkan();
        if (k == null || (!single && !k.SupportsDouble)) return;
        double tol = single ? S2162UserSystemGpuTests.PointwiseTolerance : S2162UserSystemGpuTests.Fp64PointwiseTolerance;
        var texts = Presets.Select(n => (n, PresetParams(n, out _).UserSysText)).Concat(Systems.Select(s => (s.Name, s.Text)));
        const int count = 2048;
        const double timeCap = 200, stepCap = 0.25;
        var rng = new Random(2249);
        foreach (var (name, text) in texts)
        {
            var m = UserSystemModel.For(text);
            Assert.Null(m.Error);
            var sys = m.System!;
            int dim = m.Dimension, n = m.N;
            var pv = sys.Params.Select(q => single ? (double)(float)q.Value : q.Value).ToArray();
            double t = m.IsMap ? 7 : 3.25;
            var states = new double[count * dim];
            for (int i = 0; i < states.Length; i++) { double v = rng.NextDouble() * 6.0 - 3.0; states[i] = single ? (float)v : v; }
            var g = UserSystemGpu.Probe(k, m, states, count, pv, t, timeCap, stepCap, TestContext.Current.CancellationToken, single);
            Assert.True(g != null, name + ": " + k.LastError);
            var cpu = new UserSystemSystem
            {
                Model = m, Vars = new double[Math.Max(32, m.VarCount)], Out = new double[256],
                TimeCap = timeCap, StepCap = stepCap, ClipToCap = sys.Classify != null, Time = t, Gate = -1,
            };
            for (int q = 0; q < pv.Length; q++) cpu.Vars[n + 1 + q] = pv[q];
            var vars = new double[m.VarCount];
            for (int q = 0; q < pv.Length; q++) vars[n + 1 + q] = pv[q];
            bool Near(double a, double b) => a.Equals(b) || Math.Abs(a - b) <= tol * Math.Max(1.0, Math.Abs(b));
            int off = 0, inBall = 0;
            var ds = new double[dim];
            for (int i = 0; i < count; i++)
            {
                var s = states.AsSpan(i * dim, dim);
                cpu.Derivative(s, ds);
                bool ok = true;
                for (int q = 0; q < dim; q++) ok &= Near(g![i].Rates[q], ds[q]);
                cpu.Gate = -1; cpu.SettleIn = -1; cpu.SettleSince = 0;
                var fate = cpu.Classify(s, out _);
                var want = fate switch { ScatterFate.Escaped => (2, cpu.Gate), ScatterFate.Running => (0, -1), _ => (3, -1) };
                ok &= (g![i].Fate, g[i].Body) == want;
                if (!m.IsMap) ok &= Near(g[i].MaxStep, cpu.MaxStep(s));

                // The ball: straight from the parsed rules, in order.
                for (int q = 0; q < n; q++) vars[q] = s[q];
                vars[n] = m.CarriesTime ? s[n] : t;
                int inside = -1;
                double need = 0;
                for (int a = 0; a < sys.Attractors.Count && inside < 0; a++)
                {
                    double r = sys.Attractors[a].Radius.Eval(vars);
                    if (r > 0 && sys.Attractors[a].DistanceSquared.Eval(vars) <= r * r) { inside = a; need = sys.Attractors[a].SettleTime.Eval(vars); }
                }
                if (inside >= 0) inBall++;
                ok &= g[i].Inside == inside && Near(g[i].Settle, need);
                vars[n] = 0;
                ok &= Near(g[i].Period, sys.SectionEvery?.Eval(vars) ?? 0.0);
                if (!ok) off++;
            }
            _out.WriteLine($"{(single ? "fp32" : "fp64")} {name}: {off} of {count} states off; {inBall} in a ball");
            Assert.True(off <= count / 1000, $"{name}: {off} states off");
        }
    }

    // ── Trajectory by trajectory ──────────────────────────────────────────

    [Fact]
    public void Each_System_Ends_As_On_The_Cpu_On_Vulkan_When_Present()
    {
        using var k = Vulkan();
        if (k == null) return;
        Trajectories(k, single: true);
        if (k.SupportsDouble) Trajectories(k, single: false);
    }

    private void Trajectories(IOdeTraceKernel k, bool single)
    {
        const int side = 16;
        foreach (var (name, text, maxTime, maxStep) in Systems)
        {
            var scene = UserSystemScene.Build(WithText(text, maxTime, maxStep));
            Assert.Null(scene.Model.Error);
            var s = new double[16];
            var launches = new List<(double A, double B)>();
            for (int i = 0; i < side * side; i++)
            {
                double a = -2.9 + 5.9 * (i % side) / side, b = -2.9 + 5.9 * (i / side) / side;
                if (scene.NeedsIntegration(a, b, s)) launches.Add((a, b));
            }
            Assert.True(launches.Count > side, $"{name}: {launches.Count} launches");
            var r = k.Trace(JobOf(scene, single, launches), TestContext.Current.CancellationToken);
            Assert.True(r != null, name + ": " + k.LastError);
            int fates = 0, times = 0, states = 0, steps = 0;
            var seen = new HashSet<int>();
            double worstT = 0;
            for (int i = 0; i < launches.Count; i++)
            {
                var c = scene.Trace(launches[i].A, launches[i].B, s);
                var g = UserSystemGpu.OutcomeOf(scene, r!, i);
                seen.Add(c.Gate);
                if (g.Gate != c.Gate || g.Classified != c.Classified) { fates++; continue; }
                // A settle is seen at an accepted step, so its time may move by one step in fp32.
                double dt = Math.Abs(g.Time - c.Time);
                worstT = Math.Max(worstT, dt);
                if (dt > (scene.Model.IsMap ? 0 : single ? maxStep + 1e-3 : 1e-7)) { times++; continue; }
                if (g.Steps != c.Steps) steps++;
                if (single && dt > 1e-3) continue;   // another step: another state
                for (int q = 0; q < scene.Model.N; q++)
                    if (Math.Abs(r!.Final[i * scene.Model.Dimension + q] - s[q]) > (single ? 5e-3 : 1e-6) * Math.Max(1, Math.Abs(s[q]))) { states++; break; }
            }
            _out.WriteLine($"{k.Backend} {(single ? "fp32" : "fp64")} {name}: {launches.Count} launches, fates {string.Join(' ', seen.Order())}; off: {fates} fates, {times} times, {states} states; {steps} step counts; worst time {worstT:E1}");
            int allowed = single ? launches.Count / 50 : launches.Count / 200;   // launches that graze a ball
            Assert.True(fates <= allowed, $"{name}: {fates} fates off");
            Assert.True(times <= allowed, $"{name}: {times} times off");
            Assert.True(states <= allowed, $"{name}: {states} states off");
            if (!single) Assert.True(steps <= allowed, $"{name}: {steps} step counts off");
        }
    }

    // ── The presets (the #2049 pass rule) ─────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_Presets_Meet_The_Pass_Rule_When_Present(bool single)
    {
        using var k = Vulkan();
        if (k == null || (!single && !k.SupportsDouble)) return;
        const int w = 96, h = 64;
        foreach (var name in Presets)
        {
            var p = PresetParams(name, out var region);
            var scene = UserSystemScene.Build(p);
            var pSelf = PresetParams(name, out _);
            pSelf.UserSysTolerance *= 1.0 + 1e-12;
            var self = UserSystemScene.Build(pSelf);
            var pTol = PresetParams(name, out _);
            pTol.UserSysTolerance = Math.Max(pTol.UserSysTolerance, OdeTraceBackends.SingleMinRelTol) * (1.0 + 1e-12);
            var atTol = UserSystemScene.Build(pTol);
            (double A, double B) View(int i) => UserSystemCalculator.PlaneAt(i % w + 0.5, i / w + 0.5, w, h, region.CenterX, region.CenterY, region.Zoom);
            int[] cpu = new int[w * h], floor1 = new int[w * h], floor2 = new int[w * h];
            Parallel.For(0, w * h, i =>
            {
                Span<double> s = stackalloc double[16];
                var (a, b) = View(i);
                cpu[i] = Code(scene.Trace(a, b, s));
                floor1[i] = Code(self.Trace(a, b, s));
                floor2[i] = Code(atTol.Trace(a, b, s));
            });
            var st = new double[16];
            var items = Enumerable.Range(0, w * h).Where(i => { var (a, b) = View(i); return scene.NeedsIntegration(a, b, st); }).ToList();
            var r = k.Trace(JobOf(scene, single, items.Select(View).ToList()), TestContext.Current.CancellationToken);
            Assert.True(r != null, k.LastError);
            var gpu = (int[])cpu.Clone();
            for (int q = 0; q < items.Count; q++) gpu[items[q]] = Code(UserSystemGpu.OutcomeOf(scene, r!, q));
            bool Interior(int i)
            {
                int x = i % w, y = i / w;
                if (x == 0 || y == 0 || x == w - 1 || y == h - 1) return false;
                for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) if (cpu[(y + dy) * w + x + dx] != cpu[i]) return false;
                return true;
            }
            var inner = Enumerable.Range(0, w * h).Where(Interior).ToList();
            int differ = inner.Count(i => gpu[i] != cpu[i]), edge = Enumerable.Range(0, w * h).Count(i => gpu[i] != cpu[i]) - differ;
            int f1 = inner.Count(i => floor1[i] != cpu[i]), f2 = inner.Count(i => floor2[i] != cpu[i]);
            int allowed = Math.Max(inner.Count / 10_000, 2 * (single ? Math.Max(f1, f2) : f1));
            _out.WriteLine($"{(single ? "fp32" : "fp64")} {name}: {items.Count} traced, {inner.Count} interior; differs {differ} interior / {edge} edge; CPU floor {f1} / {f2} (fp32 tolerance); allowed {allowed}");
            Assert.True(inner.Count > 300, $"{name}: {inner.Count} interior pixels");
            Assert.True(differ <= allowed, $"{name}: {differ} interior pixels differ (allowed {allowed})");
        }
    }

    private static int Code(in UserSystemOutcome o) => o.Valid ? o.Gate : -2;
}
