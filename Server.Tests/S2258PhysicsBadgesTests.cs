// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2258 — Physics Lab P5d: Route / Model / Drift badges, the slow-render and node-budget states.
//
// Independent checks (issue done-when):
//  - the model badge agrees with a hand-classified table of the built-in examples (typed here from
//    the physics of each model, not read from the code), plus a few textbook systems;
//  - the drift readout equals the drift recomputed here from the traced end states and the energy
//    formula written in the test;
//  - each route reason appears for a system (or setup) built to trigger it, through a fake GPU kernel
//    where a device is needed.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

using FracturingFog;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2258PhysicsBadgesTests
{
    private const int W = 24, H = 16;

    private static FractalParameters Preset(string name, out FractalRegion region)
    {
        region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == name);
        var p = new FractalParameters();
        region.ApplyFamilyParams(p);
        return p;
    }

    private static UserSystemCalculator Calc(FractalParameters p, FractalRegion r, bool? gpu = null)
        => new(W, H) { ColorMap = new HsvPalette(), FractalParameters = p, CenterX = r.CenterX, CenterY = r.CenterY, Zoom = r.Zoom, GpuComputeAllowed = gpu };

    // ── Model badge ──

    /// <summary>Hand classification, from each model's physics: a drive term in t is Driven; a damping
    /// term (or a contracting map) is Dissipative; a Hamiltonian / Jacobi-constant system or a
    /// divergence-free flow is Conservative.</summary>
    public static IEnumerable<object[]> HandClassified() => new[]
    {
        new object[] { "User System - Driven Pendulum", RealSystemModelKind.Driven },          // F cos(w t)
        new object[] { "User System - Damped Pendulum Wells", RealSystemModelKind.Dissipative }, // -gamma omega
        new object[] { "User System - Duffing Wells", RealSystemModelKind.Dissipative },        // -delta v
        new object[] { "User System - Driven Duffing Sections", RealSystemModelKind.Driven },   // gamma cos(w t)
        new object[] { "User System Volume - Duffing over Damping", RealSystemModelKind.Dissipative }, // -delta v, delta >= 0
        new object[] { "User System - Henon Map", RealSystemModelKind.Dissipative },            // |det J| = b = 0.3
        new object[] { "User System - Henon-Heiles Twin", RealSystemModelKind.Conservative },   // a Hamiltonian
        new object[] { "User System - Three-Body Twin", RealSystemModelKind.Conservative },     // the Jacobi constant
    };

    [Theory]
    [MemberData(nameof(HandClassified))]
    public void The_Model_Badge_Agrees_With_The_Hand_Classified_Examples(string region, RealSystemModelKind expected)
    {
        var p = Preset(region, out _);
        Assert.True(RealSystem.TryParse(p.UserSysText, out var sys, out var err), err);
        var c = RealSystemModelClass.Of(sys!);
        Assert.True(expected == c.Kind, $"{region}: {c.Kind} ({c.Reason}), expected {expected}");
    }

    [Theory]
    [InlineData("state x v\nx' = v\nv' = -x", RealSystemModelKind.Conservative)]                          // harmonic oscillator, no energy line
    [InlineData("state x y z\nparam s = 10\nparam r = 28\nparam b = 2.667\nx' = s*(y - x)\ny' = x*(r - z) - y\nz' = x*y - b*z", RealSystemModelKind.Dissipative)]  // Lorenz: div = -(s + 1 + b)
    [InlineData("state th p\nparam K = 0.9\np -> p + K*sin(th)\nth -> th + p + K*sin(th)", RealSystemModelKind.Conservative)]  // standard map, det J = 1
    [InlineData("state x v\nx' = v\nv' = x", RealSystemModelKind.Conservative)]                           // saddle: div 0
    [InlineData("state x y\nx' = x\ny' = -2*y*x", RealSystemModelKind.Unclassified)]                       // div = 1 - 2x changes sign
    public void Textbook_Systems_Are_Classified(string text, RealSystemModelKind expected)
    {
        Assert.True(RealSystem.TryParse(text, out var sys, out var err), err);
        Assert.Equal(expected, RealSystemModelClass.Of(sys!).Kind);
    }

    // ── Drift readout ──

    [Fact]
    public void The_Drift_Readout_Equals_The_Drift_Recomputed_From_Traced_Paths()
    {
        static double E(double x, double v) => v * v / 2 - x * x / 2 + x * x * x * x / 4;   // Duffing Wells' energy line
        foreach (double delta in new[] { 0.0, 0.15 })
        {
            var p = Preset("User System - Duffing Wells", out var region);
            p.SetUserSysSlot(0, delta);
            p.UserSysMaxTime = 15;
            p.UserSysTolerance = 1e-10;
            var c = Calc(p, region);
            c.Calculate(TestContext.Current.CancellationToken);
            var r = c.LastReport!;

            var scene = UserSystemScene.Build(p);
            Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
            var drifts = new List<double>();
            long steps = 0, launches = 0;
            for (int i = 0; i < W * H; i++)
            {
                var (a, b) = UserSystemCalculator.PlaneAt(i % W + 0.5, i / W + 0.5, W, H, region.CenterX, region.CenterY, region.Zoom);
                var o = scene.Trace(a, b, s);
                if (!o.Valid) continue;
                launches++; steps += o.Steps;
                double e0 = E(a, b);
                drifts.Add(Math.Abs(E(s[0], s[1]) - e0) / Math.Max(Math.Abs(e0), 1e-12));
            }
            drifts.Sort();
            double median = drifts.Count % 2 == 1 ? drifts[drifts.Count / 2] : 0.5 * (drifts[drifts.Count / 2 - 1] + drifts[drifts.Count / 2]);
            Assert.Equal(launches, r.Launches);
            Assert.Equal(drifts.Count, r.DriftCount);
            Assert.Equal(median, r.DriftMedian, median * 1e-6 + 1e-300);   // the buffer keeps floats
            Assert.Equal(drifts[^1], r.DriftMax, drifts[^1] * 1e-6 + 1e-300);
            Assert.Equal((double)steps / launches, r.StepsMean, 9);
            if (delta == 0) Assert.True(r.DriftMax < 1e-5, $"undamped drift {r.DriftMax:E2}");
            else Assert.True(r.DriftMedian > 1e-3, $"damped drift {r.DriftMedian:E2}");
        }
    }

    [Fact]
    public void The_Drift_Readout_Is_Not_A_Check_For_Dissipative_And_Warns_For_A_Conservative_Overshoot()
    {
        UserSystemFrameReport R(double median, double max, long atCap = 0)
            => new(GpuRoute.NotRequested, 100, 100, median, max, 120, 900, atCap, 100000, false, false, 5, null);
        var ok = UserSysDriftReadout.Of(R(1e-9, 1e-7), RealSystemModelKind.Conservative, 1e-8);
        Assert.Equal(UserSysDriftState.Ok, ok.State);
        Assert.Equal("drift 1.0e-9 median · 1.0e-7 max", ok.Label);
        var warn = UserSysDriftReadout.Of(R(5e-4, 1e-2), RealSystemModelKind.Conservative, 1e-8);   // over 1000 x 1e-8
        Assert.Equal(UserSysDriftState.Warning, warn.State);
        Assert.StartsWith("⚠", warn.Label);
        var damped = UserSysDriftReadout.Of(R(0.4, 0.9), RealSystemModelKind.Dissipative, 1e-8);
        Assert.Equal(UserSysDriftState.NotACheck, damped.State);
        Assert.Contains("not a check", damped.Label);
        Assert.Equal(UserSysDriftState.NotACheck, UserSysDriftReadout.Of(R(0.4, 0.9), RealSystemModelKind.Driven, 1e-8).State);
        var capped = UserSysDriftReadout.Of(R(1e-9, 1e-7, atCap: 3), RealSystemModelKind.Conservative, 1e-8);
        Assert.Contains("3 launches at the step cap (100,000)", capped.Detail);
        var none = UserSysDriftReadout.Of(R(1e-9, 1e-7) with { DriftCount = 0 }, RealSystemModelKind.Conservative, 1e-8);
        Assert.Equal("no energy line", none.Label);
    }

    [Fact]
    public void Launches_At_The_Step_Cap_Are_Counted()
    {
        var p = Preset("User System - Duffing Wells", out var region);
        p.UserSysText = "state x v\nx' = v\nv' = -x\nexit if x > 10   // never fires: every launch runs to a cap";
        p.UserSysMaxTime = 100000;
        p.UserSysStepBudget = 1000;   // far too few steps for the time span: the launches hit the step cap
        var c = Calc(p, region);
        c.Calculate(TestContext.Current.CancellationToken);
        var r = c.LastReport!;
        long expected = 0;
        for (int i = 0; i < W * H; i++)
            if (c.GateBuffer[i] == -1 && c.StepsBuffer[i] >= 1000) expected++;
        Assert.True(expected > 0);
        Assert.Equal(expected, r.AtStepCap);
        Assert.Equal(1000, r.StepBudget);
    }

    // ── Route reasons ──

    private sealed class FakeOdeKernel : IOdeTraceKernel
    {
        public string Backend => "Fake";
        public string DeviceName => "test device";
        public string LastError => "";
        public bool SupportsDouble => true;
        public OdeResult? Trace(OdeJob job, CancellationToken ct = default)
        {
            var r = new OdeResult(job.Count, job.Family.Dimension, job.Family.Channels);
            Array.Fill(r.Fate, 0);
            return r;
        }
        public void Dispose() { }
    }

    private static string BigSystem()
    {
        // ~28,000 distinct operations in ~80k characters, in lets of 500 terms (the nesting limit is 1000).
        var sb = new StringBuilder("state x v\n");
        for (int c = 0; c < 14; c++)
        {
            sb.Append("let s").Append(c).Append(" = 0");
            for (int k = c * 500 + 1; k <= (c + 1) * 500; k++) sb.Append("+sin(").Append(k).Append("*x)");
            sb.Append('\n');
        }
        sb.Append("x' = v\nv' = -x");
        for (int c = 0; c < 14; c++) sb.Append("+s").Append(c);
        return sb.ToString();
    }

    [Fact]
    public void Each_Route_Reason_Appears_For_A_System_Built_To_Trigger_It()
    {
        var d3d = OdeTraceBackends.D3D11Factory;
        var vk = OdeTraceBackends.VulkanFactory;
        var us = UserSystemCalculator.GpuSelection;
        var fake = new FakeOdeKernel();
        var ct = TestContext.Current.CancellationToken;
        UserSysRouteBadge Run(FractalParameters p, FractalRegion r, bool? gpu, CancellationToken token = default)
        {
            var c = Calc(p, r, gpu);
            try { c.Calculate(token == default ? ct : token); } catch (OperationCanceledException) { }
            return UserSysRouteBadge.Of(c.LastReport!.Route, c.LastReport.Cancelled);
        }
        FractalParameters Pendulum(out FractalRegion r)
        {
            var p = Preset("User System - Driven Pendulum", out r);
            p.UserSysGpuPrecision = BlackHoleGpuPrecision.Single;
            p.UserSysMaxTime = 5;
            return p;
        }
        try
        {
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = null;
            OdeTraceBackends.VulkanFactory = null;
            UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Auto;

            var pend = Pendulum(out var pr);
            Assert.Equal(UserSysRouteReason.ComputeOff, Run(pend, pr, gpu: false).Reason);
            Assert.Equal(UserSysRouteReason.NoDevice, Run(pend, pr, gpu: true).Reason);

            // #2249: attractor rules have a GPU form, so with no device it is the device, not the system.
            var wells = Preset("User System - Duffing Wells", out var wr);
            wells.UserSysGpuPrecision = BlackHoleGpuPrecision.Single;
            Assert.Equal(UserSysRouteReason.NoDevice, Run(wells, wr, gpu: true).Reason);
            var refusal = UserSysRouteBadge.Of(GpuRoute.Cpu("system not on GPU", "why"));
            Assert.Equal(UserSysRouteReason.EmitterRefusal, refusal.Reason);
            Assert.Equal("CPU", refusal.Label);

            // #2163: precision Double no longer refuses the GPU; with no device it is the device.
            var dbl = Pendulum(out _);
            dbl.UserSysGpuPrecision = BlackHoleGpuPrecision.Double;
            Assert.Equal(UserSysRouteReason.NoDevice, Run(dbl, pr, gpu: true).Reason);

            var big = Pendulum(out _);
            big.UserSysText = BigSystem();
            var budget = Calc(big, pr, gpu: true);
            budget.Calculate(ct);
            var bb = UserSysRouteBadge.Of(budget.LastReport!.Route);
            Assert.Equal(UserSysRouteReason.NodeBudget, bb.Reason);
            Assert.Contains("equations:", budget.LastReport.Error);
            Assert.Contains("over the limit of 20,000", budget.LastReport.Error);

            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                Assert.Equal(UserSysRouteReason.Cancelled, Run(Pendulum(out _), pr, gpu: false, cts.Token).Reason);
            }

            // A device: the fake kernel runs the frame (GPU fp32), then a parity probe that measured the
            // CPU faster sends the same family to the CPU.
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = () => fake;
            UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Gpu;
            var onGpu = Run(Pendulum(out _), pr, gpu: true);
            Assert.Equal(UserSysRouteReason.OnGpu, onGpu.Reason);
            Assert.Equal("GPU fp32", onGpu.Label);
            var onGpu64 = Run(dbl, pr, gpu: true);   // #2163: precision Double traces in fp64
            Assert.Equal(UserSysRouteReason.OnGpu, onGpu64.Reason);
            Assert.Equal("GPU fp64", onGpu64.Label);

            UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Auto;
            var pp = Pendulum(out _);
            var key = UserSystemGpu.Job(UserSystemScene.Build(pp), true, out _)!.Family.Key;
            OdeGpuRoute.Record(OdeTraceBackends.D3D11!, key, true, new OdeGpuRoute.Measurement(1.0, 50.0, W * H));
            Assert.Equal(UserSysRouteReason.ParityProbe, Run(pp, pr, gpu: true).Reason);
        }
        finally
        {
            UserSystemCalculator.GpuSelection = us;
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = d3d;
            OdeTraceBackends.VulkanFactory = vk;
        }
    }

    // ── States ──

    [Fact]
    public void A_Quick_Look_Renders_One_Frame_At_A_Quarter_Of_The_Size()
    {
        var p = Preset("User System - Duffing Wells", out var region);
        p.UserSysMaxTime = 10;
        var c = new UserSystemCalculator(64, 40) { ColorMap = new HsvPalette(), FractalParameters = p, CenterX = region.CenterX, CenterY = region.CenterY, Zoom = region.Zoom };
        UserSystemQuickLook.Request();
        c.Calculate(TestContext.Current.CancellationToken);
        Assert.True(c.LastReport!.QuickLook);
        Assert.Equal(16 * 10, c.LastReport.Launches + c.GateBuffer.Length * 0);   // 64x40 at a quarter: 16x10 launches
        c.Calculate(TestContext.Current.CancellationToken);
        Assert.False(c.LastReport!.QuickLook);
        Assert.Equal(64 * 40, c.LastReport.Launches);
        Assert.False(UserSystemRenderProgress.Running);
    }

    [Fact]
    public void The_Slow_Render_Line_Shows_Progress_Or_The_Gpu()
    {
        Assert.Equal("Rendering… 43% · 12 s", UserSystemBadgesViewModel.SlowLine(0.43, TimeSpan.FromSeconds(12.2), onGpu: false));
        Assert.Equal("Rendering on the GPU… 3 s", UserSystemBadgesViewModel.SlowLine(0.0, TimeSpan.FromSeconds(3), onGpu: true));
    }

    [Fact]
    public void An_Over_Budget_Text_Never_Reaches_The_Render_And_The_Lab_Says_Which_Part()
    {
        LibraryTestHost.EnsureRx();
        var p = new FractalParameters();
        string good = p.UserSysText;
        var lab = new PhysicsLabViewModel(() => p, () => FractalType.UserSystemBasins) { Text = BigSystem() };
        lab.Validate();
        Assert.False(lab.IsValid);
        Assert.False(lab.Apply());
        Assert.Equal(good, p.UserSysText);
        var msg = lab.Problems.Single().Message;
        Assert.Contains("node budget of 20,000", msg);
        Assert.Contains("v'", msg);   // the per-equation counts name the equation
        Assert.True(RealSystem.TryParse(BigSystem(), out var sys, out _));
        var b = RealSystemBudget.Of(sys!);
        Assert.True(b.Over);
        Assert.True(b.Equations.Single(e => e.Part == "v'").Nodes > 20000);
    }

    // ── Wiring ──

    [Fact]
    public void The_Badges_Are_In_The_Status_Bar_And_The_Lab_Header()
    {
        string root = ParamFormXaml.RepoRoot();
        string R(params string[] q) => File.ReadAllText(Path.Combine(new[] { root }.Concat(q).ToArray()));
        Assert.Contains("views:PhysicsBadgeStrip", R("UI.Avalonia", "Views", "StatusBarView.axaml"));
        Assert.Contains("new PhysicsBadgeStrip { ShowStates = true", R("UI.Avalonia", "Views", "PhysicsLabView.cs"));
        Assert.Contains("PhysicsBadges.CancelRender", R("Hosting", "AvaloniaShellBootstrap.cs"));
        Assert.Contains("physics.badges", R("Docs", "Help", "authoring", "physics-lab.md"));
    }
}

[Collection(S2255Collection.Name)]
public sealed class S2258PhysicsBadgesStoreTests
{
    [Theory]
    [InlineData("User System - Henon Map", "Illustrative")]
    [InlineData("User System - Duffing Wells", "Physics simulation")]
    public void Provenance_Comes_From_The_Example_Author(string region, string expected)
    {
        LibraryTestHost.EnsureRx();
        UserSystemExamples.Register();
        var r = FractalRegionLibrary.Instance.BuiltIns.Single(x => x.Name == region);
        var p = new FractalParameters();
        r.ApplyFamilyParams(p);
        using var vm = new UserSystemBadgesViewModel(() => p, () => FractalType.UserSystemBasins, live: false);
        Assert.Equal(expected, vm.ProvenanceLabel);
        p.UserSysText += "\n// my change";
        Assert.Equal("", vm.ProvenanceLabel);   // the user's own text: no provenance claim
    }
}
