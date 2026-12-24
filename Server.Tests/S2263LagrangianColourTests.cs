// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

using FracturingFog.Abstractions.Animation;
using FracturingFog.Batch;
using FracturingFog.Calculators;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Cli;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

using static FracturingFog.Server.Tests.S2234ObservablesTests;

namespace FracturingFog.Server.Tests;

// #2263 — the Lagrangian descriptor where it is used: as a colour, a theme input, region and command-line keys, an
// animated parameter and in the forms. The values themselves are checked in S2263LagrangianDescriptorTests.
[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2263LagrangianColourTests
{
    private static readonly PhysicsColourBy[] s_views = { PhysicsColourBy.LagrangianForward, PhysicsColourBy.LagrangianBackward, PhysicsColourBy.LagrangianSum };

    private sealed class Capture : IOutcomeColorMap
    {
        public readonly List<OutcomeSample> Samples = new();
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; } = 256;
        public OutcomeInputs Needs { get; init; }
        public int Map(float smooth, float distance, int iterations) => 0;
        public int MapOutcome(in OutcomeSample s) { lock (Samples) Samples.Add(s); return unchecked((int)0xFF123456); }
    }

    public static TheoryData<FractalType> Measured => new()
    {
        FractalType.ThreeBodyBasins, FractalType.UserPotentialBasins, FractalType.UserHamiltonianBasins, FractalType.HenonHeilesBasins, FractalType.UserSystemBasins,
    };
    public static TheoryData<FractalType> NotMeasured => new()
    {
        FractalType.SpinningBinaryBasins, FractalType.MixmasterBasins, FractalType.MagnetisedBlackHole, FractalType.BlackHoleRingOrbits,
    };

    /// <summary>A theme gets both sums beside the fate; each view draws its own through the palette at 240 units
    /// per unit of ln(1 + M), times the scale; the fate stays what it was; a theme that asks for the future only does not get a past.</summary>
    [Theory]
    [MemberData(nameof(Measured))]
    public void Every_Family_That_Measures_It_Draws_And_Reads_It(FractalType type)
    {
        var (p, x, y, _) = At(type);
        (x, y) = (x + 0.05, y + 0.03);   // off the mirror line, where the past is the future's mirror image
        p.PhysicsLagrangianWindow = 3;
        var both = new Capture { Needs = OutcomeInputs.Fate | OutcomeInputs.AnyLagrangian };
        One(Calculator(type), x, y, p, both);
        var s = Assert.Single(both.Samples);
        Assert.True(s.HasLagrangian && s.LagrangianForward > 0 && s.LagrangianBackward > 0);
        Assert.NotEqual(s.LagrangianForward, s.LagrangianBackward);
        var ahead = new Capture { Needs = OutcomeInputs.LagrangianForward };
        One(Calculator(type), x, y, p, ahead);
        Assert.Equal((s.LagrangianForward, true), (ahead.Samples[0].LagrangianForward, double.IsNaN(ahead.Samples[0].LagrangianBackward)));
        var alone = new Capture { Needs = OutcomeInputs.Fate };
        One(Calculator(type), x, y, p, alone);
        Assert.Equal((false, s.Fate, s.Time, s.Steps), (alone.Samples[0].HasLagrangian, alone.Samples[0].Fate, alone.Samples[0].Time, alone.Samples[0].Steps));

        var map = new HsvPalette();
        foreach (double scale in new[] { 1.0, 2.5 })
            foreach (var by in s_views)
            {
                double m = by switch
                {
                    PhysicsColourBy.LagrangianForward => s.LagrangianForward, PhysicsColourBy.LagrangianBackward => s.LagrangianBackward,
                    _ => s.LagrangianForward + s.LagrangianBackward,
                };
                var q = p.Clone();
                Show(type, q, by, scale);
                uint drawn = One(Calculator(type), x, y, q, map).ColorBuffer[0];   // sets the palette's length
                Assert.Equal(OutcomePainter.PaletteColour(map, Math.Log(1 + m) * 240 * scale), drawn);
            }

        // The p-norm and the window are read: another sum, another colour.
        p.PhysicsLagrangianNorm = LagrangianNorm.PNorm;
        var power = new Capture { Needs = OutcomeInputs.AnyLagrangian };
        One(Calculator(type), x, y, p, power);
        Assert.NotEqual(s.LagrangianForward, power.Samples[0].LagrangianForward);
        p.PhysicsLagrangianWindow = 1;
        var brief = new Capture { Needs = OutcomeInputs.AnyLagrangian };
        One(Calculator(type), x, y, p, brief);
        Assert.InRange(brief.Samples[0].LagrangianForward, 0, power.Samples[0].LagrangianForward * 0.999);
    }

    [Theory]
    [MemberData(nameof(NotMeasured))]
    public void The_Other_Families_Keep_Their_Fate_Colours(FractalType type)
    {
        var (p, x, y, _) = At(type);
        Show(type, p, PhysicsColourBy.Fate);
        uint fate = One(Calculator(type), x, y, p, new HsvPalette()).ColorBuffer[0];
        foreach (var by in s_views)
        {
            Show(type, p, by);
            Assert.Equal(fate, One(Calculator(type), x, y, p, new HsvPalette()).ColorBuffer[0]);
            var vm = new FractalParamsViewModel(type, p);
            try
            {
                Assert.Contains("no Lagrangian descriptor", vm.PhLagrangianNote);
                Assert.False(vm.PhPicksLagrangian);
            }
            finally { vm.StopAnimations(); }
        }
        var theme = new Capture { Needs = OutcomeInputs.AnyLagrangian };
        One(Calculator(type), x, y, p, theme);
        Assert.False(theme.Samples[0].HasLagrangian);
    }

    // ── User systems ──────────────────────────────────────────────────────────────────────────

    private static UserSystemCalculator User(string text, UserSystemColourBy by, IColorMap? map = null, Action<FractalParameters>? set = null)
    {
        var p = new FractalParameters { UserSysText = text, UserSysMaxTime = 12, UserSysColourBy = by, PhysicsLagrangianWindow = 6 };
        set?.Invoke(p);
        var c = new UserSystemCalculator(12, 8) { ColorMap = map ?? new HsvPalette(), FractalParameters = p, CenterX = 0.3, CenterY = 0.2, Zoom = 0.4 };
        c.Calculate(TestContext.Current.CancellationToken);
        Assert.Null(c.LastError);
        return c;
    }

    /// <summary>A pendulum has no exits here, so no launch has a fate, and every one still gets its own colour.
    /// A map has no past: its backward view keeps the fate colours and its sum is the forward part.</summary>
    [Fact]
    public void Launches_Without_A_Fate_Are_Coloured_And_A_Map_Has_No_Past()
    {
        const string pendulum = "state theta omega\ntheta' = omega\nomega' = -sin(theta)\nlaunch theta omega";
        var c = User(pendulum, UserSystemColourBy.LagrangianSum);
        Assert.All(c.GateBuffer, g => Assert.True(g < 0));
        Assert.True(c.ColorBuffer.Distinct().Count() > 40, $"{c.ColorBuffer.Distinct().Count()} colours");
        Assert.Single(User(pendulum, UserSystemColourBy.Fate).ColorBuffer.Distinct());

        const string map = "state x y\nx -> 1 - 1.4*x^2 + y\ny -> 0.3*x\nlaunch x y\nexit if x^2 + y^2 > 100";
        var fate = User(map, UserSystemColourBy.Fate);
        Assert.Equal(fate.ColorBuffer, User(map, UserSystemColourBy.LagrangianBackward).ColorBuffer);
        var forward = User(map, UserSystemColourBy.LagrangianForward).ColorBuffer;
        Assert.NotEqual(fate.ColorBuffer, forward);
        Assert.Equal(forward, User(map, UserSystemColourBy.LagrangianSum).ColorBuffer);
    }

    /// <summary>Measuring the descriptor needs no tangent equations, so a system whose tangent is too large has one. Hue =
    /// fate keeps the fate colour's hue; a theme that reads the tangent too gets both, on the CPU, with the reason.</summary>
    [Fact]
    public void It_Needs_No_Variational_Equations()
    {
        var sb = new StringBuilder("state x y z w\n");
        for (int v = 0; v < 4; v++)
        {
            sb.Append("xyzw"[v]).Append("' = ");
            for (int k = 0; k < 440; k++)
                sb.Append(k == 0 ? "" : " + ").Append(FormattableString.Invariant($"sin(x*{v * 1000 + k + 1.5}*y + z)*cos(w*{v * 1000 + k + 1.25} + x)"));
            sb.Append('\n');
        }
        string big = sb.Append("launch x y\nexit if x^2 + y^2 > 100").ToString();
        Assert.Null(UserSystemModel.For(big).TangentOrNull(out _));
        static void Short(FractalParameters p) { p.UserSysMaxTime = 0.01; p.UserSysStepBudget = 100; }
        var seen = new Capture { Needs = OutcomeInputs.LagrangianForward };
        var c = User(big, UserSystemColourBy.Fate, seen, Short);
        Assert.Null(c.LastReport!.NoChaos);
        Assert.All(seen.Samples, s => Assert.True(s.HasLagrangian && s.LagrangianForward > 0));

        var wants = ChaosWants.For(ChaosIndicator.None, 1, new Capture { Needs = OutcomeInputs.Chaos | OutcomeInputs.LagrangianBackward });
        wants = wants.AndLagrangian(LagrangianView.None, new Capture { Needs = OutcomeInputs.Chaos | OutcomeInputs.LagrangianBackward }, new FractalParameters());
        Assert.True(wants is { Tangent: true, Lagrangian.Backward: true });
        Assert.Contains("together on the CPU", wants.CpuOnly);
        Assert.Null(wants.WithoutTangent().CpuOnly);
    }

    /// <summary>A frame on the GPU is the CPU's, to the palette's rounding, in the families with a kernel, and the
    /// route says GPU.</summary>
    [Theory]
    [InlineData(FractalType.HenonHeilesBasins)]
    [InlineData(FractalType.ThreeBodyBasins)]
    [InlineData(FractalType.UserSystemBasins)]
    public void The_Gpu_Frame_Is_The_Cpus(FractalType type)
    {
        using (var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext())
            if (k is not { SupportsDouble: true }) return;
        var (p, x, y, _) = At(type);
        p.PhysicsLagrangianWindow = 4;
        var region = FractalRegionLibrary.Instance.BuiltIns.First(r => r.FractalType == type);
        uint[] Draw(bool gpu, PhysicsColourBy by, out GpuRoute route)
        {
            Show(type, p, by);
            dynamic c = type switch
            {
                FractalType.HenonHeilesBasins => new HenonHeilesCalculator(24, 16), FractalType.ThreeBodyBasins => new ThreeBodyCalculator(24, 16),
                _ => new UserSystemCalculator(24, 16),
            };
            c.ColorMap = new HsvPalette(); c.FractalParameters = p; c.CenterX = x; c.CenterY = -y; c.Zoom = region.Zoom;
            if (gpu) { ((ILiveFrameCalculator)c).GpuComputeAllowed = true; }
            ((IFractalCalculator)c).Calculate(TestContext.Current.CancellationToken);
            route = ((IGpuRouteSource)c).LastGpuRoute;
            return (uint[])((uint[])c.ColorBuffer).Clone();
        }
        var before = OdeTraceBackends.VulkanFactory;
        try
        {
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.VulkanFactory = () => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
            OdeTraceBackends.Selection = OdeTraceBackends.Choice.Vulkan;
            OdeGpuRoute.Shared = HenonHeilesCalculator.GpuSelection = UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Gpu;
            foreach (var by in s_views)
            {
                var cpu = Draw(false, by, out _);
                var gpu = Draw(true, by, out var route);
                Assert.True(route.State == GpuRouteState.Gpu, $"{type}: {route.Reason} {route.Detail}");
                int off = Enumerable.Range(0, cpu.Length).Count(i => Enumerable.Range(0, 3).Any(ch => Math.Abs((int)(cpu[i] >> 8 * ch & 255) - (int)(gpu[i] >> 8 * ch & 255)) > 1));
                Assert.True(off <= cpu.Length / 100, $"{type} {by}: {off} of {cpu.Length} pixels");
            }
        }
        finally
        {
            OdeGpuRoute.Shared = HenonHeilesCalculator.GpuSelection = UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Auto;
            OdeTraceBackends.Selection = OdeTraceBackends.Choice.Auto;
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.VulkanFactory = before;
        }
    }

    // ── Keys, command line, forms, animation ──────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(Measured))]
    public void The_Keys_Round_Trip_Through_Save_Load_And_The_Command_Line(FractalType type)
    {
        foreach (var by in s_views)
        {
            var p = new FractalParameters { PhysicsLagrangianWindow = 7.5, PhysicsLagrangianNorm = LagrangianNorm.PNorm, PhysicsLagrangianPower = 0.25 };
            Show(type, p, by);
            var snap = RegionFractalParams.Snapshot(type, p)!;
            var loaded = new FractalParameters();
            JsonSerializer.Deserialize<RegionFractalParams>(JsonSerializer.Serialize(snap))!.ApplyTo(loaded);
            Same(p, loaded);
            Same(p, p.Clone());
            var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { Fractal = type, Parameters = p, FamilyParams = snap.ToKeyValues() });
            Assert.Contains("PhysicsLagrangianWindow=7.5", report.Args);
            Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var o, out var err), err);
            var q = new FractalParameters();
            RegionFractalParams.FromKeyValues(o.Params, type, out var perr)!.ApplyTo(q);
            Assert.Null(perr);
            Same(p, q);
            if (type == FractalType.UserSystemBasins)
            {
                var saved = new FractalParameters();
                UserSystemEntry.Capture("t", type, p, null, null, null).ApplyTo(saved);
                Same(p, saved);
            }
            Assert.True(PhysicsColouringCapabilities.UsesLagrangian(type) && PhysicsColouringCapabilities.AsksForLagrangian(type, p));
            Assert.Contains(FractalAnimatableParamsMap.For(type), a => a.ParamName == "PhysicsLagrangianWindow");
            var vm = new FractalParamsViewModel(type, p);
            try
            {
                Assert.Equal((true, true, type != FractalType.UserSystemBasins), (vm.PicksLagrangian, vm.PicksLagrangianPower, vm.PhPicksLagrangian));
                Assert.Equal((7.5, 1, 0.25, ""), (vm.PhysicsLagrangianWindow, vm.PhysicsLagrangianNormIndex, vm.PhysicsLagrangianPower, vm.LagrangianNote));
                vm.PhysicsLagrangianNormIndex = -1;   // a picker whose list was replaced
                Assert.Equal(LagrangianNorm.PNorm, p.PhysicsLagrangianNorm);
                vm.PhysicsLagrangianNormIndex = 0;
                vm.PhysicsLagrangianWindow = 0; vm.PhysicsLagrangianPower = 9;
                Assert.Equal((LagrangianNorm.ArcLength, 0.01, 1.0, false), (p.PhysicsLagrangianNorm, p.PhysicsLagrangianWindow, p.PhysicsLagrangianPower, vm.PicksLagrangianPower));
            }
            finally { vm.StopAnimations(); }
        }
        Assert.Null(RegionFractalParams.Snapshot(type, new FractalParameters())?.PhysicsLagrangianWindow);   // the default is not written
    }

    [Fact]
    public void The_Form_Says_What_A_Map_Lacks()
    {
        var p = new FractalParameters { UserSysText = "state x y\nx -> 1 - 1.4*x^2 + y\ny -> 0.3*x\nlaunch x y", UserSysColourBy = UserSystemColourBy.LagrangianBackward };
        var vm = new FractalParamsViewModel(FractalType.UserSystemBasins, p);
        try
        {
            Assert.Contains("no backward sum", vm.UserSysChaosNote);
            vm.UserSysColourBy = UserSystemColourBy.LagrangianSum;
            Assert.Contains("forward part", vm.UserSysChaosNote);
            vm.UserSysColourBy = UserSystemColourBy.LagrangianForward;
            Assert.Equal("", vm.UserSysChaosNote);
            Assert.True(vm.PicksLagrangian);
            Assert.False(vm.PhPicksLagrangian);
            vm.UserSysColourBy = UserSystemColourBy.Fate;
            Assert.False(vm.PicksLagrangian);
        }
        finally { vm.StopAnimations(); }
    }

    private static void Same(FractalParameters a, FractalParameters b)
        => Assert.Equal((a.PhysicsColourBy, a.HenonHeilesChannel, a.UserSysColourBy, a.PhysicsLagrangianWindow, a.PhysicsLagrangianNorm, a.PhysicsLagrangianPower),
                        (b.PhysicsColourBy, b.HenonHeilesChannel, b.UserSysColourBy, b.PhysicsLagrangianWindow, b.PhysicsLagrangianNorm, b.PhysicsLagrangianPower));
}
