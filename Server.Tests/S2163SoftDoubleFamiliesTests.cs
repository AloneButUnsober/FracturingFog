// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2163 (Physics DSL P4) — the #2049 families that stayed on the CPU for want of double transcendentals
// (Magnetised Black Hole, Mixmaster, Black Hole + Ring) on the GPU through the software double library.
// Independent checks:
//   • pointwise (OdeFamilyProbe): at states taken from CPU trajectories, the GPU's rates, step cap, end
//     test and (Mixmaster) projection equal the C# system's to 1e-12 of the state's rate scale: a wrong
//     or reordered term in a port shows here, before any integration;
//   • short traces follow the CPU's: the same steps to within 1e-4 of its final state, on every trace
//     that the CPU itself does not move off by more than 1e-7 when its launch moves by one ulp
//     (AssertTracesMatch says why these, and why not a fixed bound on every trace);
//   • Vulkan fp64 gives the interior pixels the CPU's fate within the #2049 pass rule (at most
//     max(1 in 10,000, twice the floor the CPU meets against itself with its tolerance moved by one part
//     in 10^12) interior pixels differ);
//   • the template's FAM_STAGE_LOOP form integrates as the unrolled step does: Spinning Binary traced
//     both ways takes the same steps to the same states (not bit for bit: the compilers contract
//     multiply-adds differently in the two shapes);
//   • each calculator routes to the GPU in fp64 (Mixmaster stays fp64 in a live fp32 frame, double only;
//     Black Hole + Ring's Section view stays on the CPU), and the precision settings survive the
//     command line.

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog;
using FracturingFog.Batch;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Cli;
using FracturingFog.Models;
using FracturingFog.Scattering;
using Xunit;

namespace FracturingFog.Server.Tests;

// Shares the static OdeTraceBackends kernels (ResetForTests disposes them): one serial collection.
[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2163SoftDoubleFamiliesTests
{
    private readonly ITestOutputHelper _out;
    public S2163SoftDoubleFamiliesTests(ITestOutputHelper o) => _out = o;

    private static FractalRegion Preset(string name) => FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == name);

    private static FractalParameters Params(FractalRegion region)
    {
        var p = new FractalParameters();
        region.Params!.ApplyTo(p);
        return p;
    }

    private static OdeResult? Trace(FracturingFog.Rendering.Vulkan.OdeVulkanKernel k, OdeJobTemplate t, int count, Action<int, double[]> launch)
        => k.Trace(new OdeJob
        {
            Family = t.Family, FamilyParams = t.FamilyParams, RelTol = t.RelTol, AbsTol = t.AbsTol,
            InitialStep = t.InitialStep, MaxSteps = t.MaxSteps, Count = count, Single = t.Single,
            Launches = (first, n, dst) =>
            {
                int dim = t.Family.Dimension;
                var st = new double[dim];
                for (int i = 0; i < n; i++) { launch(first + i, st); Array.Copy(st, 0, dst, i * dim, dim); }
            },
        }, TestContext.Current.CancellationToken);

    /// <summary>A family's fates on a frame: the CPU's (two tolerances) and the GPU's, as gate per pixel
    /// (−2 where there is no launch, which the GPU never sees).</summary>
    private sealed record Frame(int W, int H, int[] Cpu, int[] Cpu2, List<int> Items);

    private int PassRule(string name, Frame f, OdeResult r, Func<int, int> gpuGate)
    {
        bool Interior(int i)
        {
            int x = i % f.W, y = i / f.W;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int xx = x + dx, yy = y + dy;
                    if (xx < 0 || yy < 0 || xx >= f.W || yy >= f.H || f.Cpu[yy * f.W + xx] != f.Cpu[i]) return false;
                }
            return true;
        }
        int interior = 0, gpuDiff = 0, floor = 0;
        for (int q = 0; q < f.Items.Count; q++)
        {
            int i = f.Items[q];
            if (!Interior(i)) continue;
            interior++;
            if (gpuGate(q) != f.Cpu[i]) gpuDiff++;
            if (f.Cpu2[i] != f.Cpu[i]) floor++;
        }
        int allowed = Math.Max(interior / 10_000, 2 * floor);
        _out.WriteLine($"{name}: {f.Items.Count} traced, {interior} interior, GPU differs {gpuDiff}, CPU floor {floor}, allowed {allowed}");
        Assert.True(interior > f.Items.Count / 4, $"{name}: too few interior pixels ({interior}) for the rule to mean anything");
        Assert.True(gpuDiff <= allowed, $"{name}: {gpuDiff} interior pixels differ (allowed {allowed})");
        return interior;
    }

    /// <summary>Short traces against the CPU's. <paramref name="cpu"/>(i, variant) is the CPU's trace of
    /// launch i (final state, steps): variant 0 as is, 1 with the launch moved by one ulp.
    ///
    /// Not a fixed bound on every trace. The GPU rounds differently somewhere in most steps (a different
    /// order of operations, the software double functions' last bit), and one ulp in a stage also moves
    /// the step controller's error estimate (large cancelling terms) and so the step size: the GPU's
    /// trace runs through slightly different states and steps. Where the flow stretches (a close pass by
    /// Black Hole + Ring's singular ring) the traces then part by any amount up to the trace's size. A
    /// trace counts as ulp-sensitive when the CPU itself, with the launch moved by one ulp, ends more than
    /// 1e-7 from where it ends otherwise or takes a different number of steps: the flow stretches it by
    /// more than ~1e9. Every other trace must take the CPU's steps (all but 1%) and end within 1e-4 of
    /// its state (a few hundred steps × ~1e-16 × under 1e9 ≈ 3e-5); at most a third may be sensitive,
    /// so the check covers most of the frame.
    /// (Black Hole + Ring, FateTime 10, 936 launches, measured 2026-12-15: on the traces the CPU did not
    /// move off with a one-ulp launch change, the GPU took the same steps and ended at most 3.2e-5 away;
    /// the CPU moved its own sensitive traces by up to 2.5e-2 with that one-ulp change.)</summary>
    private void AssertTracesMatch(string name, int dim, int stride, int count, OdeResult r, Func<int, int, (double[] Final, int Steps)?> cpu)
    {
        static double Diff(ReadOnlySpan<double> a, double[] b, int dim)
        {
            double w = 0;
            for (int k = 0; k < dim; k++)
            {
                double d = Math.Abs(a[k] - b[k]) / Math.Max(1.0, Math.Abs(b[k]));
                if (!(d <= w)) w = d;
            }
            return w;
        }
        var sensitive = new bool[count];
        var gpuDiff = new double[count];
        var gpuSteps = new bool[count];
        System.Threading.Tasks.Parallel.For(0, count, q =>
        {
            var c0 = cpu(q, 0)!.Value;
            sensitive[q] = cpu(q, 1) is not { } a || a.Steps != c0.Steps || Diff(a.Final, c0.Final, dim) > 1e-7;
            gpuSteps[q] = r.Steps[q] != c0.Steps;
            gpuDiff[q] = Diff(r.Final.AsSpan(q * stride, dim), c0.Final, dim);
        });
        int nSens = 0, stepsOff = 0;
        double worst = 0, worstSens = 0;
        for (int q = 0; q < count; q++)
        {
            if (sensitive[q]) { nSens++; if (!(gpuDiff[q] <= worstSens)) worstSens = gpuDiff[q]; continue; }
            if (gpuSteps[q]) { stepsOff++; continue; }
            if (!(gpuDiff[q] <= worst)) worst = gpuDiff[q];
        }
        _out.WriteLine($"{name}: {count} short traces, {nSens} ulp-sensitive (GPU up to {worstSens:E2} off on those); on the rest steps differ on {stepsOff}, worst final-state difference {worst:E2}");
        Assert.True(nSens <= count / 3, $"{name}: {nSens} of {count} traces are ulp-sensitive: too few left for the check");
        Assert.True(stepsOff <= count / 100, $"{name}: the step count differs on {stepsOff} of {count - nSens} insensitive traces");
        Assert.True(worst <= 1e-4, $"{name}: an insensitive trace ends {worst:E2} from the CPU's state");
    }

    /// <summary>Pointwise: <paramref name="cpu"/>(state, t) gives the C# rates, step cap, end test and body
    /// (and the projection, or null); the probe's must equal them to 1e-12 of the state's rate scale.</summary>
    private void AssertPointwise(string name, OdeJobTemplate t, List<double[]> states, double[] times, bool projects,
        Func<double[], double, (double[] Rates, double MaxStep, int Fate, int Body, double[]? Projected)> cpu)
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null || !k.SupportsDouble) return;
        int dim = t.Family.Dimension;
        var flat = new double[states.Count * dim];
        for (int i = 0; i < states.Count; i++) Array.Copy(states[i], 0, flat, i * dim, dim);
        double worstRate = 0, worstStep = 0, worstProj = 0;
        int fateOff = 0;
        foreach (double time in times)
        {
            var g = OdeFamilyProbe.Run(k, t.Family, t.FamilyParams, flat, states.Count, time, projects, ct: TestContext.Current.CancellationToken);
            Assert.True(g != null, k.LastError);
            for (int i = 0; i < states.Count; i++)
            {
                var c = cpu((double[])states[i].Clone(), time);
                double scale = 0;
                for (int j = 0; j < dim; j++) scale = Math.Max(scale, Math.Abs(c.Rates[j]));
                for (int j = 0; j < dim; j++)
                {
                    double d = Math.Abs(g![i].Rates[j] - c.Rates[j]) / Math.Max(Math.Abs(c.Rates[j]), scale);
                    if (!(d <= worstRate)) worstRate = scale == 0 && g[i].Rates[j] == 0 ? worstRate : d;
                }
                double ds = Math.Abs(g![i].MaxStep - c.MaxStep) / Math.Abs(c.MaxStep);
                if (!(ds <= worstStep)) worstStep = ds;
                if (g[i].Fate != c.Fate || g[i].Body != c.Body) fateOff++;
                if (projects)
                {
                    double ps = 0;
                    for (int j = 0; j < dim; j++) ps = Math.Max(ps, Math.Abs(c.Projected![j]));
                    for (int j = 0; j < dim; j++)
                    {
                        double d = Math.Abs(g[i].Projected![j] - c.Projected![j]) / Math.Max(Math.Abs(c.Projected[j]), ps);
                        if (!(d <= worstProj)) worstProj = d;
                    }
                }
            }
        }
        _out.WriteLine($"{name}: {states.Count} states x {times.Length} times: worst rate error {worstRate:E2}, step cap {worstStep:E2}"
                       + (projects ? $", projection {worstProj:E2}" : "") + $"; end test differs on {fateOff}");
        Assert.True(worstRate <= 1e-12, $"{name}: rate error {worstRate:E2}");
        Assert.True(worstStep <= 1e-12, $"{name}: step cap error {worstStep:E2}");
        Assert.True(worstProj <= 1e-12, $"{name}: projection error {worstProj:E2}");
        Assert.Equal(0, fateOff);
    }

    [Fact]
    public void MagnetisedBh_Ports_Its_System_Pointwise_And_Short_Traces_Follow_The_Cpu_On_Vulkan_Fp64()
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null || !k.SupportsDouble) return;   // no Vulkan fp64 device
        foreach (var name in new[] { "Magnetised Black Hole - Kick Basins", "Magnetised Black Hole - Meridional Upward Launch" })
        {
            var region = Preset(name);
            var p = Params(region);
            p.MagBhMaxTime = 1.0;   // short: no chaos to amplify an ulp
            var scene = MagnetisedBhScene.Build(p);
            const int w = 40, h = 24;
            var launches = new List<double[]>();
            for (int i = 0; i < w * h; i++)
            {
                var (a, c) = MagnetisedBlackHoleCalculator.PlaneAt(i % w + 0.5, i / w + 0.5, w, h, region.CenterX, region.CenterY, region.Zoom);
                var st = new double[MagnetisedBhGpu.StateSize];
                if (MagnetisedBhGpu.Launch(scene, a, c, st)) launches.Add(st);
            }
            Assert.True(launches.Count > 100, $"{name}: {launches.Count} launches");
            (double[] Final, int Steps)? Cpu(double[] launch, int variant)
            {
                var st = (double[])launch.Clone();
                if (variant == 1) st[0] = Math.BitIncrement(st[0]);
                var sys = new MagnetisedBhSystem { Energy = st[4], AngularMomentum = st[5], Field = scene.Field, EscapeHeight = scene.EscapeHeight, TimeCap = scene.TimeCap, Gate = -1 };
                var settings = scene.Settings;
                int steps = ScatteringIntegrator.Trace(ref sys, st, in settings).Steps;
                return (st, steps);
            }
            var job = MagnetisedBhGpu.Job(scene, single: false);
            AssertPointwise(name, job, launches.Concat(launches.Select(l => Cpu(l, 0)!.Value.Final)).ToList(), new[] { 0.0, scene.TimeCap }, false, (st, time) =>
            {
                var sys = new MagnetisedBhSystem { Energy = st[4], AngularMomentum = st[5], Field = scene.Field, EscapeHeight = scene.EscapeHeight, TimeCap = scene.TimeCap, Time = time, Gate = -1 };
                var dy = new double[MagnetisedBhGpu.StateSize];
                sys.Derivative(st, dy);
                var fate = sys.Classify(st, out _);
                return (dy, sys.MaxStep(st), (int)fate, fate is ScatterFate.Captured or ScatterFate.Escaped ? sys.Gate : -1, null);
            });
            var r = Trace(k, job, launches.Count, (i, st) => Array.Copy(launches[i], st, MagnetisedBhGpu.StateSize));
            Assert.NotNull(r);
            AssertTracesMatch(name, 4, MagnetisedBhGpu.StateSize, launches.Count, r!, (q, v) => Cpu(launches[q], v));
        }
    }

    [Fact]
    public void MagnetisedBh_Vulkan_Fp64_Meets_The_Pass_Rule()
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null || !k.SupportsDouble) return;
        foreach (var name in new[] { "Magnetised Black Hole - Kick Basins", "Magnetised Black Hole - Meridional Upward Launch" })
        {
            var region = Preset(name);
            var p = Params(region);
            var scene = MagnetisedBhScene.Build(p);
            var p2 = Params(region);
            p2.MagBhTolerance *= 1.0 + 1e-12;
            var scene2 = MagnetisedBhScene.Build(p2);
            const int w = 64, h = 40;
            (double, double) View(int i) => MagnetisedBlackHoleCalculator.PlaneAt(i % w + 0.5, i / w + 0.5, w, h, region.CenterX, region.CenterY, region.Zoom);
            var f = new Frame(w, h, new int[w * h], new int[w * h], new List<int>());
            for (int i = 0; i < w * h; i++)
            {
                var (a, c) = View(i);
                if (MagnetisedBhGpu.Launch(scene, a, c, new double[MagnetisedBhGpu.StateSize])) f.Items.Add(i);
                else f.Cpu[i] = f.Cpu2[i] = -2;
            }
            System.Threading.Tasks.Parallel.ForEach(f.Items, i =>
            {
                Span<double> st = stackalloc double[MagnetisedBhGpu.StateSize];
                var (a, c) = View(i);
                f.Cpu[i] = scene.Trace(a, c, st).Gate;
                f.Cpu2[i] = scene2.Trace(a, c, st).Gate;
            });
            var r = Trace(k, MagnetisedBhGpu.Job(scene, single: false), f.Items.Count,
                (q, st) => { var (a, c) = View(f.Items[q]); MagnetisedBhGpu.Launch(scene, a, c, st); });
            Assert.NotNull(r);
            PassRule(name, f, r!, q => MagnetisedBhGpu.OutcomeOf(r!, q).Gate);
        }
    }

    [Fact]
    public void Mixmaster_Ports_Its_System_Pointwise_And_Short_Traces_Follow_The_Cpu_On_Vulkan_Fp64()
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null || !k.SupportsDouble) return;
        foreach (var name in new[] { "Mixmaster - Kasner Basins", "Mixmaster - Anisotropy Plane" })
        {
            var region = Preset(name);
            var p = Params(region);
            p.MixMaxTime = 20.0;   // a few bounces and several projected segments, before chaos can amplify an ulp
            var scene = MixmasterScene.Build(p);
            const int w = 40, h = 24;
            var launches = new List<(double X, double Y)>();
            var states = new List<double[]>();
            for (int i = 0; i < w * h; i++)
            {
                var (x, y) = MixmasterCalculator.PlaneAt(i % w + 0.5, i / w + 0.5, w, h, region.CenterX, region.CenterY, region.Zoom);
                var st = new double[MixmasterGpu.StateSize];
                if (scene.LaunchState(x, y, st)) { launches.Add((x, y)); states.Add(st); }
            }
            Assert.True(launches.Count > 100, $"{name}: {launches.Count} launches");
            (double[] Final, int Steps)? Cpu(int q, int variant)
            {
                var st = new double[MixmasterGpu.StateSize];
                var (x, y) = launches[q];
                var o = scene.Trace(variant == 1 ? Math.BitIncrement(x) : x, y, st);
                return o.Valid ? (st, o.Steps) : null;
            }
            var cpu0 = Enumerable.Range(0, launches.Count).Select(q => Cpu(q, 0)!.Value).ToArray();
            Assert.Contains(cpu0, c => c.Steps > 2 * MixmasterScene.SegmentSteps);   // the segment restarts ran
            var job = MixmasterGpu.Job(scene);
            AssertPointwise(name, job, states.Concat(cpu0.Select(c => c.Final)).ToList(), new[] { 0.0, scene.TimeCap }, true, (st, time) =>
            {
                var sys = scene.System();
                sys.Time = time;
                var dy = new double[MixmasterGpu.StateSize];
                sys.Derivative(st, dy);
                var fate = sys.Classify(st, out _);
                var proj = (double[])st.Clone();
                MixmasterScene.Project(proj);
                return (dy, sys.MaxStep(st), (int)fate, fate == ScatterFate.Escaped ? sys.Gate : -1, proj);
            });
            var r = Trace(k, job, launches.Count, (i, st) => scene.LaunchState(launches[i].X, launches[i].Y, st));
            Assert.NotNull(r);
            AssertTracesMatch(name, MixmasterGpu.StateSize, MixmasterGpu.StateSize, launches.Count, r!, (q, v) => v == 0 ? cpu0[q] : Cpu(q, v));
        }
    }

    [Fact]
    public void Mixmaster_Vulkan_Fp64_Meets_The_Pass_Rule()
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null || !k.SupportsDouble) return;
        foreach (var name in new[] { "Mixmaster - Kasner Basins", "Mixmaster - Anisotropy Plane" })
        {
            var region = Preset(name);
            var p = Params(region);
            var scene = MixmasterScene.Build(p);
            var p2 = Params(region);
            p2.MixTolerance *= 1.0 + 1e-12;
            var scene2 = MixmasterScene.Build(p2);
            const int w = 128, h = 80;   // the basins are mostly boundary: at 64 x 40 under a quarter of the pixels are interior
            (double, double) View(int i) => MixmasterCalculator.PlaneAt(i % w + 0.5, i / w + 0.5, w, h, region.CenterX, region.CenterY, region.Zoom);
            var f = new Frame(w, h, new int[w * h], new int[w * h], new List<int>());
            for (int i = 0; i < w * h; i++)
            {
                var (x, y) = View(i);
                if (scene.LaunchState(x, y, new double[MixmasterGpu.StateSize])) f.Items.Add(i);
                else f.Cpu[i] = f.Cpu2[i] = -2;
            }
            System.Threading.Tasks.Parallel.ForEach(f.Items, i =>
            {
                Span<double> st = stackalloc double[MixmasterGpu.StateSize];
                var (x, y) = View(i);
                f.Cpu[i] = scene.Trace(x, y, st).Gate;
                f.Cpu2[i] = scene2.Trace(x, y, st).Gate;
            });
            var r = Trace(k, MixmasterGpu.Job(scene), f.Items.Count,
                (q, st) => { var (x, y) = View(f.Items[q]); scene.LaunchState(x, y, st); });
            Assert.NotNull(r);
            PassRule(name, f, r!, q => MixmasterGpu.OutcomeOf(r!, q).Gate);
        }
    }

    private static (BhRingScene Scene, FractalRegion Region, double[] LamCol) BhRing(int w, int h, Action<FractalParameters>? tweak = null)
    {
        var region = Preset("Black Hole + Ring - Fates");
        var p = Params(region);
        tweak?.Invoke(p);
        var scene = BhRingScene.Build(p);
        double pitch = FracturingFog.ViewState.ViewCamera.PixelPitch(w, h, region.Zoom);
        var lam = new double[w];
        for (int x = 0; x < w; x++)
        {
            double r = region.CenterX + (x + 0.5 - w * 0.5) * pitch;
            lam[x] = r > BhRingSystem.CaptureR ? scene.EquatorLambda(r) : double.NaN;
        }
        return (scene, region, lam);
    }

    [Fact]
    public void BhRing_Ports_Its_System_Pointwise_And_Short_Traces_Follow_The_Cpu_On_Vulkan_Fp64()
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null || !k.SupportsDouble) return;
        const int w = 40, h = 24;
        var (scene, region, lam) = BhRing(w, h, p => p.BhRingFateTime = 10.0);
        var launches = new List<double[]>();
        for (int i = 0; i < w * h; i++)
        {
            var (r0, ur) = BlackHoleRingCalculator.PlaneAt(i % w + 0.5, i / w + 0.5, w, h, region.CenterX, region.CenterY, region.Zoom, scene.VelocityScale);
            var st = new double[BlackHoleRingGpu.StateSize];
            if (double.IsFinite(lam[i % w]) && scene.LaunchState(r0, ur, st, lam[i % w])) launches.Add(st);
        }
        Assert.True(launches.Count > 100, $"{launches.Count} launches");
        (double[] Final, int Steps)? Cpu(double[] launch, int variant)
        {
            var st = (double[])launch.Clone();
            if (variant == 1) st[0] = Math.BitIncrement(st[0]);
            var sys = scene.System(scene.FateTime);
            var settings = scene.Settings;
            int steps = ScatteringIntegrator.Trace(ref sys, st, in settings).Steps;
            return (st, steps);
        }
        var job = BlackHoleRingGpu.Job(scene);
        AssertPointwise("Black Hole + Ring", job, launches.Concat(launches.Select(l => Cpu(l, 0)!.Value.Final)).ToList(), new[] { 0.0, scene.FateTime }, false, (st, time) =>
        {
            var sys = scene.System(scene.FateTime);
            sys.Time = time;
            var dy = new double[BlackHoleRingGpu.StateSize];
            sys.Derivative(st, dy);
            var fate = sys.Classify(st, out _);
            return (dy, sys.MaxStep(st), (int)fate, fate is ScatterFate.Captured or ScatterFate.Escaped ? sys.Gate : -1, null);
        });
        var res = Trace(k, job, launches.Count, (q, st) => Array.Copy(launches[q], st, BlackHoleRingGpu.StateSize));
        Assert.NotNull(res);
        AssertTracesMatch("Black Hole + Ring", BlackHoleRingGpu.StateSize, BlackHoleRingGpu.StateSize, launches.Count, res!, (q, v) => Cpu(launches[q], v));
    }

    [Fact]
    public void BhRing_Vulkan_Fp64_Meets_The_Pass_Rule()
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null || !k.SupportsDouble) return;
        const int w = 64, h = 40;
        var (scene, region, lam) = BhRing(w, h);
        var (scene2, _, _) = BhRing(w, h, p => p.BhRingTolerance *= 1.0 + 1e-12);
        bool Launch(int i, Span<double> s)
        {
            var (r, ur) = BlackHoleRingCalculator.PlaneAt(i % w + 0.5, i / w + 0.5, w, h, region.CenterX, region.CenterY, region.Zoom, scene.VelocityScale);
            return double.IsFinite(lam[i % w]) && scene.LaunchState(r, ur, s, lam[i % w]);
        }
        var f = new Frame(w, h, new int[w * h], new int[w * h], new List<int>());
        for (int i = 0; i < w * h; i++)
        {
            if (Launch(i, new double[BlackHoleRingGpu.StateSize])) f.Items.Add(i);
            else f.Cpu[i] = f.Cpu2[i] = -2;
        }
        System.Threading.Tasks.Parallel.ForEach(f.Items, i =>
        {
            Span<double> st = stackalloc double[BlackHoleRingGpu.StateSize];
            Launch(i, st);
            var st2 = st.ToArray();
            var sys = scene.System(scene.FateTime);
            var settings = scene.Settings;
            ScatteringIntegrator.Trace(ref sys, st, in settings);
            f.Cpu[i] = sys.Gate;
            var sys2 = scene2.System(scene2.FateTime);
            var settings2 = scene2.Settings;
            ScatteringIntegrator.Trace(ref sys2, st2, in settings2);
            f.Cpu2[i] = sys2.Gate;
        });
        var r = Trace(k, BlackHoleRingGpu.Job(scene), f.Items.Count, (q, st) => Launch(f.Items[q], st));
        Assert.NotNull(r);
        PassRule("Black Hole + Ring - Fates", f, r!, q => BlackHoleRingGpu.OutcomeOf(r!, q).Gate);
    }

    [Fact]
    public void The_Stage_Loop_Form_Integrates_As_The_Unrolled_Step()
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null || !k.SupportsDouble) return;
        const int w = 24, h = 16;
        var region = Preset("Spinning Binary - Levin Conservative");
        var p = Params(region);
        p.SpinBinMaxOrbits = 3.0;
        var scene = SpinningBinaryScene.Build(p);
        var plain = SpinningBinaryGpu.Job(scene, single: false);
        var looped = plain with { Family = plain.Family with { Key = plain.Family.Key + ".stageloop", Hlsl = "#define FAM_STAGE_LOOP 1\n" + plain.Family.Hlsl } };
        void Launch(int i, double[] st)
        {
            var (a, b) = SpinningBinaryCalculator.PlaneAt(i % w + 0.5, i / w + 0.5, w, h, region.CenterX, region.CenterY, region.Zoom);
            scene.LaunchState(a, b, st);
        }
        var r1 = Trace(k, plain, w * h, Launch);
        var r2 = Trace(k, looped, w * h, Launch);
        Assert.NotNull(r1);
        Assert.NotNull(r2);
        int n = SpinningBinarySystem.StateSize, stepsOff = 0, fateOff = 0;
        double worst = 0;
        for (int i = 0; i < w * h; i++)
        {
            if (r1!.Fate[i] != r2!.Fate[i] || r1.Body[i] != r2.Body[i]) fateOff++;
            if (r1.Steps[i] != r2.Steps[i]) { stepsOff++; continue; }
            for (int c = 0; c < n; c++)
                worst = Math.Max(worst, Math.Abs(r1.Final[i * n + c] - r2.Final[i * n + c]) / Math.Max(1.0, Math.Abs(r1.Final[i * n + c])));
        }
        _out.WriteLine($"stage loop vs unrolled: fates differ on {fateOff}, steps on {stepsOff} of {w * h}; worst state difference {worst:E2}");
        Assert.Equal(0, fateOff);
        Assert.True(stepsOff <= w * h / 20, $"steps differ on {stepsOff}");
        Assert.True(worst <= 1e-5, $"state difference {worst:E2}");
    }

    /// <summary>A one-variable family whose rate is NaN past y = 1.5 (from bits: the compilers need not
    /// keep NaN through arithmetic), constant 1 below. Launched at 1 with h = 1, the fourth stage passes
    /// 1.5, so the C# rejects the step (its error ratio is not finite) and accepts it at h = 0.2.</summary>
    private const string NanStageFamily = """
#if DBL
#define NAN_RATE asdouble(0x00000000u, 0x7ff80000u)
#else
#define NAN_RATE asfloat(0x7fc00000u)
#endif
void FamDeriv(REAL y[DIM], out REAL dy[DIM]) { dy[0] = y[0] > RL(1.5) ? NAN_RATE : RL(1.0); }
REAL FamMaxStep(REAL y[DIM]) { return RL(10.0); }
void FamInit(REAL y[DIM], inout REAL ch[NCH]) { }
void FamObserve(REAL y[DIM], REAL h, inout REAL ch[NCH]) { }
int FamClassify(REAL y[DIM], REAL t, REAL ch[NCH], out int body) { body = -1; if (t >= FP(0)) return 3; return 0; }
""";

    [Fact]
    public void A_Step_With_A_Nan_Stage_Is_Rejected_In_Fp64_In_Both_Forms()
    {
        // #2163 found the template's Finite (v - v == 0) folded to true, so a NaN error estimate passed as an
        // accepted step and the trace ran on to its step budget; Finite now tests the exponent bits. The fp32
        // build still accepts such a step (#2280), so only fp64 is held here.
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null || !k.SupportsDouble) return;
        foreach (bool loop in new[] { false, true })
        {
            var fam = new OdeFamily(loop ? "S2163NanStageLoop" : "S2163NanStageUnrolled", 1, 0,
                (loop ? "#define FAM_STAGE_LOOP 1\n" : "") + NanStageFamily);
            var r = k.Trace(new OdeJob
            {
                Family = fam, FamilyParams = new[] { 100.0 }, RelTol = 1e-3, AbsTol = 1e-6,
                InitialStep = 1.0, MaxSteps = 1, Count = 1, Single = false,
                Launches = (first, n, dst) => dst[0] = 1.0,
            }, TestContext.Current.CancellationToken);
            Assert.NotNull(r);
            string form = loop ? "stage loop" : "unrolled";
            _out.WriteLine($"{form}: steps {r!.Steps[0]}, t {r.T[0]:R}, y {r.Final[0]:R}");
            Assert.Equal(1, r.Steps[0]);
            Assert.True(double.IsFinite(r.Final[0]), $"{form}: the NaN step was accepted (y {r.Final[0]})");
            Assert.Equal(0.2, r.T[0], 12);     // rejected at h = 1 (factor 0.2 after a non-finite error), accepted at 0.2
            Assert.Equal(1.2, r.Final[0], 12);
        }
    }

    private static T OnVulkan<T>(Func<T> run)
    {
        var beforeFactory = OdeTraceBackends.VulkanFactory;
        try
        {
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.VulkanFactory = () => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
            OdeTraceBackends.Selection = OdeTraceBackends.Choice.Vulkan;
            OdeGpuRoute.Shared = OdeGpuRoute.Mode.Gpu;
            return run();
        }
        finally
        {
            OdeGpuRoute.Shared = OdeGpuRoute.Mode.Auto;
            OdeTraceBackends.Selection = OdeTraceBackends.Choice.Auto;
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.VulkanFactory = beforeFactory;
        }
    }

    private static FractalParameters GpuParams(string preset, Action<FractalParameters>? tweak = null)
    {
        var p = Params(Preset(preset));
        var fx = p.Lighting; fx.UseGpuRender = true; p.Lighting = fx;
        tweak?.Invoke(p);
        return p;
    }

    [Fact]
    public void The_Calculators_Route_To_The_Gpu_In_Fp64()
    {
        using (var probe = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext())
            if (probe == null || !probe.SupportsDouble) return;
        var ct = TestContext.Current.CancellationToken;
        OnVulkan(() =>
        {
            var mr = Preset("Magnetised Black Hole - Kick Basins");
            var mb = new MagnetisedBlackHoleCalculator(16, 10)
            {
                CenterX = mr.CenterX, CenterY = mr.CenterY, Zoom = mr.Zoom, ColorMap = new HsvPalette(),
                FractalParameters = GpuParams(mr.Name, p => p.MagBhMaxTime = 50.0),
            };
            mb.Calculate(ct);
            Assert.StartsWith("Vulkan", mb.LastGpuBackend);
            Assert.EndsWith("fp64", mb.LastGpuBackend);
            Assert.Contains(mb.GateBuffer, g => g >= 0);

            var xr = Preset("Mixmaster - Kasner Basins");
            var mx = new MixmasterCalculator(16, 10)
            {
                CenterX = xr.CenterX, CenterY = xr.CenterY, Zoom = xr.Zoom, ColorMap = new HsvPalette(),
                FractalParameters = GpuParams(xr.Name), LiveFrame = true, LivePrecision = LivePrecision.Single,
            };
            mx.Calculate(ct);
            Assert.StartsWith("Vulkan", mx.LastGpuBackend);
            Assert.EndsWith("fp64", mx.LastGpuBackend);   // double only, even in a live fp32 frame
            Assert.False(mx.LastFrameApproximate);
            Assert.Contains(mx.GateBuffer, g => g >= 0);

            var br = Preset("Black Hole + Ring - Fates");
            var bh = new BlackHoleRingCalculator(16, 10)
            {
                CenterX = br.CenterX, CenterY = br.CenterY, Zoom = br.Zoom, ColorMap = new HsvPalette(),
                FractalParameters = GpuParams(br.Name, p => p.BhRingFateTime = 200.0),
            };
            bh.Calculate(ct);
            Assert.StartsWith("Vulkan", bh.LastGpuBackend);
            Assert.EndsWith("fp64", bh.LastGpuBackend);
            Assert.Contains(bh.GateBuffer, g => g >= 0);

            var sr = Preset("Black Hole + Ring - Poincare Section");
            var sec = new BlackHoleRingCalculator(16, 10)
            {
                CenterX = sr.CenterX, CenterY = sr.CenterY, Zoom = sr.Zoom, ColorMap = new HsvPalette(),
                FractalParameters = GpuParams(sr.Name, p => { p.BhRingOrbits = 2; p.BhRingOrbitTime = 200.0; }),
            };
            sec.Calculate(ct);
            Assert.Equal(FracturingFog.Render.GpuRouteState.CpuFallback, sec.LastGpuRoute.State);
            Assert.Null(sec.LastGpuBackend);
            return 0;
        });
    }

    [Fact]
    public void The_Precision_Setting_Survives_The_Command_Line()
    {
        const FractalType type = FractalType.MagnetisedBlackHole;
        var q0 = new FractalParameters { MagBhGpuPrecision = BlackHoleGpuPrecision.Single };
        var snap = RegionFractalParams.Snapshot(type, q0)!;
        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
        {
            Fractal = type, Parameters = q0, FamilyParams = snap.ToKeyValues(),
        });
        Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var o, out var err), err);
        var q = new FractalParameters();
        RegionFractalParams.FromKeyValues(o.Params, type, out var perr)!.ApplyTo(q);
        Assert.Null(perr);
        Assert.Equal(BlackHoleGpuPrecision.Single, q.MagBhGpuPrecision);
        // Clone carries it too (the live view and the batch both clone the parameters).
        var c = q0.Clone();
        Assert.Equal(BlackHoleGpuPrecision.Single, c.MagBhGpuPrecision);
    }
}
