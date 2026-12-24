// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;

using FracturingFog.Calculators.Gpu;
using FracturingFog.ColorGen;
using FracturingFog.ColorGen.Parser;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Scattering;

using Xunit;

namespace FracturingFog.Server.Tests;

// #2261 — ColorGen outcome inputs (fate, time, steps, final state, monitors, energy drift) for the
// physics families. The values a theme sees are checked against references made here: a damped
// pendulum whose equations are written out in this file and handed straight to the integrator, and,
// for the built-in families, the scene's own trace of the launch at the pixel. Which input name reads
// which value is checked with a record whose every field is a different number.
[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2261OutcomeColorGenTests
{
    private static InterpretedOutcomeColorMap Theme(string src)
    {
        var map = InterpretedColorMap.TryCreate(src, null, out var err);
        Assert.Null(err);
        return Assert.IsType<InterpretedOutcomeColorMap>(map);
    }

    /// <summary>A program that writes <paramref name="input"/> on [lo, hi] into the 24 colour bits.</summary>
    private static string Encode(string input, double lo, double hi)
        => FormattableString.Invariant($"let v = saturate(({input} - ({lo})) / ({hi} - ({lo}))) * 0.99999; let a = v * 256; let b = fract(a) * 256; let c = fract(b) * 256; return rgb(floor(a) / 255, floor(b) / 255, floor(c) / 255);");

    private static double Decode(uint argb, double lo, double hi)
        => lo + (hi - lo) * ((argb & 0xFFFFFF) + 0.5) / (1 << 24) / 0.99999;

    private sealed class Capture : IOutcomeColorMap
    {
        public readonly List<OutcomeSample> Samples = new();
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; } = 256;
        public OutcomeInputs Needs { get; init; } = (OutcomeInputs)32767;
        public int Map(float smooth, float distance, int iterations) => 0;
        public int MapOutcome(in OutcomeSample s) { lock (Samples) Samples.Add(s); return unchecked((int)0xFF123456); }
    }

    // ── The language ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_Input_Reads_Its_Own_Field()
    {
        var s = new OutcomeSample
        {
            Fate = 2, FateCount = 5, Time = 11, TimeNorm = 0.375, Steps = 17, Classified = true, StateCount = 6,
            EnergyDrift = 0.625, Ftle = 21, Fli = 22, Megno = 23,
        };
        for (int k = 0; k < 8; k++) { s.State[k] = 31 + k; s.Monitors[k] = 41 + k; }
        s.FtleMax = 24; s.LyapunovSum = 25; s.InvariantDrift = 26;   // #2234
        s.HasLagrangian = true; s.LagrangianForward = 27; s.LagrangianBackward = 28;   // #2263
        for (int k = 0; k < 8; k++) s.Lyapunov[k] = 11.5 + k;
        s.Rays = new RayPixel { Density = 51, Bounces = 52, Path = 53, Entry = 54, Exit = 55, GateShare = 56, Crossings = 57, CrossValue = 58, Divergences = 59, DivergeValue = 60 };
        var expected = new Dictionary<string, double>
        {
            ["fate"] = 2, ["fateCount"] = 5, ["time"] = 11, ["timeNorm"] = 0.375, ["steps"] = 17, ["classified"] = 1,
            ["stateCount"] = 6, ["energyDrift"] = 0.625, ["ftle"] = 21, ["fli"] = 22, ["megno"] = 23,
            ["ftleMax"] = 24, ["lyapSum"] = 25, ["invariantDrift"] = 26,   // #2234
            ["lagForward"] = 27, ["lagBackward"] = 28, ["lagSum"] = 55,   // #2263
            ["rayDensity"] = 51, ["rayBounces"] = 52, ["rayPath"] = 53, ["rayEntry"] = 54, ["rayExit"] = 55, ["rayGateShare"] = 56,   // #1525
            ["rayCrossings"] = 57, ["rayCrossValue"] = 58, ["rayDivergences"] = 59, ["rayDivergeValue"] = 60,
        };
        for (int k = 0; k < 8; k++) { expected[$"s{k}"] = 31 + k; expected[$"m{k}"] = 41 + k; expected[$"lyap{k + 1}"] = 11.5 + k; }
        Assert.True(expected.Keys.ToHashSet().SetEquals(CgInputs.OutcomeScalars));   // none left out
        foreach (var (name, value) in expected)
        {
            var map = Theme(Encode(name, 0, 64));
            Assert.Equal(value, Decode(unchecked((uint)map.MapOutcome(in s)), 0, 64), 64.0 / (1 << 22));
            Assert.Equal("", map.HlslPaletteBody);
            Assert.False(ColorGenApi.Generate(Encode(name, 0, 64), "Outcome").Ok);
        }
    }

    [Theory]
    [InlineData("return hsv(fate / fateCount, 1, 1);", OutcomeInputs.Fate)]
    [InlineData("return hsv(s0 / tau, 1, 1);", OutcomeInputs.State)]
    [InlineData("return rgb(m3, energyDrift, 0);", OutcomeInputs.Monitors | OutcomeInputs.Drift)]
    [InlineData("return rgb(ftleMax, lyap2, invariantDrift);", OutcomeInputs.FtleMax | OutcomeInputs.Lyapunov | OutcomeInputs.Invariants)]
    [InlineData("return rgb(lagForward, 0, 0);", OutcomeInputs.LagrangianForward)]
    [InlineData("return rgb(lagSum, fate, 0);", OutcomeInputs.LagrangianBackward | OutcomeInputs.Fate)]
    [InlineData("return rgb(megno, stateCount, steps);", OutcomeInputs.Chaos | OutcomeInputs.State | OutcomeInputs.Fate)]
    public void A_Theme_Names_The_Groups_It_Needs(string src, OutcomeInputs needs) => Assert.Equal(needs, Theme(src).Needs);

    [Fact]
    public void A_Let_Of_The_Same_Name_Wins_So_Older_Themes_Keep_Working()
    {
        // These names were free before #2261: a theme that binds them stays a plain theme.
        const string old = "let time = smooth * 0.01; let s1 = 0.5; let steps = time + s1; return rgb(steps, s1, time);";
        var map = InterpretedColorMap.TryCreate(old, null, out var err);
        Assert.Null(err);
        Assert.IsType<InterpretedColorMap>(map);
        Assert.Equal(unchecked((int)0xFFBF8040), map!.Map(25f, 0f, 100));   // 0.75, 0.5, 0.25
        Assert.True(ColorGenApi.Generate(old, "Old").Ok);
        // The right-hand side still reads the input; from the next line on the name is the let's.
        var both = Theme("let steps = steps * 2; return rgb(steps / 255, 0, 0);");
        Assert.Equal(unchecked((int)0xFF220000), both.MapOutcome(new OutcomeSample { Steps = 17 }));
        // The older inputs still refuse to be rebound.
        Assert.Null(InterpretedColorMap.TryCreate("let smooth = 1; return rgb(smooth, 0, 0);", null, out err));
        Assert.Contains("built-in", err);
    }

    [Fact]
    public void On_Other_Types_The_Inputs_Read_Zero_And_On_Billiards_The_Fate_Is_The_Gate()
    {
        foreach (var name in CgInputs.OutcomeScalars)
            Assert.Equal(0.0, Decode(unchecked((uint)Theme(Encode(name, -32, 32)).Map(40f, 0.5f, 100)), -32, 32), 64.0 / (1 << 22));
        IBilliardColorMap bil = Theme("return rgb(fate / 4, steps / 255, timeNorm);");
        Assert.Equal(unchecked((int)0xFF800880), bil.MapBilliard(2, 3, 8, 100, 0.5f));
    }

    [Fact]
    public void The_Guide_Lists_Every_Input_And_Its_Examples_Load()
    {
        string dir = AppContext.BaseDirectory;
        while (!System.IO.File.Exists(System.IO.Path.Combine(dir, "FracturingFogCLD.sln"))) dir = System.IO.Path.GetDirectoryName(dir)!;
        string guide = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "Docs", "User", "ColorGen-UserGuide.md")).Replace("\r", "");
        string table = guide[guide.IndexOf("### 2.3 ", StringComparison.Ordinal)..guide.IndexOf("### 2.4 ", StringComparison.Ordinal)];
        foreach (var name in CgInputs.OutcomeScalars.Where(n => !(n.Length == 2 && n[0] is 's' or 'm') || n is "s0" or "s7" or "m0" or "m7").Where(n => n is not ("lyap2" or "lyap3" or "lyap4" or "lyap5" or "lyap6" or "lyap7")))
            Assert.True(table.Contains($"`{name}`"), $"{name} is not in the input table");
        string section = guide[guide.IndexOf("### 4.21 ", StringComparison.Ordinal)..guide.IndexOf("## 5. ", StringComparison.Ordinal)];
        var samples = section.Split("```cg\n").Skip(1).Select(s => s[..s.IndexOf("```", StringComparison.Ordinal)]).ToList();
        Assert.Equal(4, samples.Count);
        Assert.Equal(new[] { OutcomeInputs.State | OutcomeInputs.Fate, OutcomeInputs.Fate | OutcomeInputs.Drift, OutcomeInputs.Monitors,
            OutcomeInputs.Fate | OutcomeInputs.RayGates | OutcomeInputs.RayDensity }, samples.Select(s => Theme(s).Needs));
    }

    // ── User systems: against an integration made here ────────────────────────────────────────

    private const string Pendulum =
        "state theta omega\nparam g = 0.2 [0, 1]\ntheta' = omega\nomega' = -g*omega - sin(theta)\n" +
        "energy = omega^2/2 - cos(theta)\nmonitor spin = theta*omega\nmonitor late = t + g\n" +
        "invariant h = omega^2/2 - cos(theta)\nexit if theta > 4\nexit if theta < -4";

    // The same pendulum, written out (g = 0.2).
    private struct OwnPendulum : IScatteringSystem
    {
        public double Time, Cap;
        public int Gate;
        public readonly int Dimension => 2;
        public readonly void Derivative(ReadOnlySpan<double> s, Span<double> ds)
        {
            ds[0] = s[1];
            ds[1] = -0.2 * s[1] - Math.Sin(s[0]);
        }
        public ScatterFate Classify(ReadOnlySpan<double> s, out int body)
        {
            body = -1; Gate = -1;
            if (s[0] > 4) { Gate = 0; return ScatterFate.Escaped; }
            if (s[0] < -4) { Gate = 1; return ScatterFate.Escaped; }
            return Time >= Cap ? ScatterFate.Undecided : ScatterFate.Running;
        }
        public readonly double MaxStep(ReadOnlySpan<double> s) => 0.25;
        public void Observe(ReadOnlySpan<double> s, double h) => Time += h;
    }

    private static (int Fate, double Time, int Steps, double Theta, double Omega) Own(double a, double b, double cap)
    {
        Span<double> s = stackalloc double[] { a, b };
        var sys = new OwnPendulum { Cap = cap, Gate = -1 };
        if (sys.Classify(s, out _) != ScatterFate.Running) return (sys.Gate, 0, 0, a, b);   // decided at launch
        var o = ScatteringIntegrator.Trace(ref sys, s, new ScatterSettings { RelTol = 1e-9, AbsTol = 1e-12, MaxSteps = 100000, InitialStep = 0.05 });
        return (sys.Gate, sys.Time, o.Steps, s[0], s[1]);
    }

    private static FractalParameters PendulumParams() => new()
    {
        UserSysText = Pendulum, UserSysMaxTime = 12, UserSysTolerance = 1e-9, UserSysMaxStep = 0.25, UserSysInitialStep = 0.05,
        UserSysStepBudget = 100000, UserSysP0 = 0.2,
    };

    private static UserSystemCalculator Frame(IColorMap map, int w = 24, int h = 16, bool gpu = false)
    {
        var c = new UserSystemCalculator(w, h)
        {
            ColorMap = map, FractalParameters = PendulumParams(), CenterX = 0.3, CenterY = 0.2, Zoom = 0.4, GpuComputeAllowed = gpu,
        };
        c.Calculate(TestContext.Current.CancellationToken);
        Assert.Null(c.LastError);
        return c;
    }

    [Theory]
    [InlineData("fate", -1, 2, 1e-6)]
    [InlineData("time", 0, 16, 1e-5)]
    [InlineData("timeNorm", 0, 1, 1e-6)]
    [InlineData("steps", 0, 1024, 1e-3)]
    [InlineData("s0", -8, 8, 1e-5)]
    [InlineData("s1", -8, 8, 1e-5)]
    [InlineData("m0", -32, 32, 1e-4)]
    [InlineData("m1", 0, 16, 1e-5)]
    [InlineData("energyDrift", 0, 64, 1e-4)]
    [InlineData("stateCount", 0, 8, 1e-5)]
    [InlineData("fateCount", 0, 8, 1e-5)]
    public void A_User_System_Theme_Returns_What_A_Direct_Integration_Gives(string input, double lo, double hi, double tol)
    {
        var c = Frame(Theme(Encode(input, lo, hi)));
        int fates = 0;
        for (int i = 0; i < c.ColorBuffer.Length; i += 7)
        {
            var (a, b) = UserSystemCalculator.PlaneAt(i % 24 + 0.5, i / 24 + 0.5, 24, 16, 0.3, 0.2, 0.4);
            var own = Own(a, b, 12);
            double e0 = b * b / 2 - Math.Cos(a), e1 = own.Omega * own.Omega / 2 - Math.Cos(own.Theta);
            double expected = input switch
            {
                "fate" => own.Fate, "time" => own.Time, "timeNorm" => Math.Min(1.0, Math.Log(1 + own.Time) / Math.Log(13)), "steps" => own.Steps,
                "s0" => own.Theta, "s1" => own.Omega, "m0" => own.Theta * own.Omega, "m1" => own.Time + 0.2,
                "energyDrift" => Math.Min(64, Math.Abs(e1 - e0) / Math.Abs(e0)), _ => 2,
            };
            Assert.Equal(expected, Decode(c.ColorBuffer[i], lo, hi), tol);
            if (own.Fate >= 0) fates++;
        }
        Assert.InRange(fates, 3, 50);   // both outcomes are in the sample
    }

    [Fact]
    public void An_Outcome_Theme_Wins_Over_The_Channel_Colouring_And_Poster_And_Command_Line_Match_The_Live_Frame()
    {
        const string src = "return fate < 0 ? hsv(s0 / tau + 0.5, 0.7, 0.9) : hsv(0.12 + 0.5 * fate, 0.9, 1 - 0.6 * timeNorm);";
        var live = Frame(Theme(src));
        var p = PendulumParams();
        p.UserSysColourBy = UserSystemColourBy.Steps;
        var byChannel = new UserSystemCalculator(24, 16) { ColorMap = Theme(src), FractalParameters = p, CenterX = 0.3, CenterY = 0.2, Zoom = 0.4 };
        byChannel.Calculate(TestContext.Current.CancellationToken);
        Assert.Equal(live.ColorBuffer, byChannel.ColorBuffer);

        var snap = RegionFractalParams.Snapshot(FractalType.UserSystemBasins, PendulumParams())!;
        var q = new FractalParameters();
        RegionFractalParams.FromKeyValues(snap.ToKeyValues(), FractalType.UserSystemBasins, out var perr)!.ApplyTo(q);
        Assert.Null(perr);
        var poster = PosterRenderer.RenderToPixels(new PosterRequest
        {
            FractalType = FractalType.UserSystemBasins, Width = 24, Height = 16, CenterX = 0.3, CenterY = 0.2, Zoom = 0.4,
            MaxIterations = 256, Quality = QualityPreset.Standard, FractalParameters = q, ColorMap = Theme(src),
        }, TestContext.Current.CancellationToken, out _, out _);
        Assert.Equal(live.ColorBuffer, poster);
    }

    [Fact]
    public void The_Gpu_Route_Gives_The_Theme_The_Same_Outcome()
    {
        using var probe = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (probe == null) { Assert.Skip("no Vulkan ODE kernel on this machine"); return; }
        var before = UserSystemCalculator.GpuSelection;
        var (d3d, vk, choice) = (OdeTraceBackends.D3D11Factory, OdeTraceBackends.VulkanFactory, OdeTraceBackends.Selection);
        try
        {
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = null;
            OdeTraceBackends.VulkanFactory = () => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
            OdeTraceBackends.Selection = OdeTraceBackends.Choice.Vulkan;
            foreach (var (input, lo, hi, tol) in new[] { ("s0", -8.0, 8.0, 1e-4), ("m0", -32.0, 32.0, 1e-3), ("energyDrift", 0.0, 64.0, 1e-3), ("invariantDrift", 0.0, 64.0, 1e-3), ("time", 0.0, 16.0, 1e-3), ("fate", -1.0, 2.0, 1e-6) })
            {
                UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Gpu;
                var gpu = Frame(Theme(Encode(input, lo, hi)), gpu: true);
                Assert.StartsWith("Vulkan", gpu.LastGpuBackend);
                UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Cpu;
                var cpu = Frame(Theme(Encode(input, lo, hi)), gpu: true);
                Assert.Null(cpu.LastGpuBackend);
                int close = Enumerable.Range(0, cpu.ColorBuffer.Length)
                    .Count(i => Math.Abs(Decode(cpu.ColorBuffer[i], lo, hi) - Decode(gpu.ColorBuffer[i], lo, hi)) <= tol);
                Assert.True(close >= cpu.ColorBuffer.Length * 0.98, $"{input}: {close} of {cpu.ColorBuffer.Length} agree");
            }
        }
        finally
        {
            UserSystemCalculator.GpuSelection = before;
            OdeTraceBackends.ResetForTests();
            (OdeTraceBackends.D3D11Factory, OdeTraceBackends.VulkanFactory, OdeTraceBackends.Selection) = (d3d, vk, choice);
        }
    }

    [Fact]
    public void Monitors_Are_Checked_Like_Other_Statements()
    {
        const string head = "state x v\nx' = v\nv' = -x\n";
        Assert.True(RealSystem.TryParse(head + "monitor r2 = x^2 + v^2", out var sys, out var err), err);
        Assert.Equal("r2", Assert.Single(sys!.Monitors).Name);
        Assert.Equal("r2 (m0)", new RealSystemSymbols(sys).MonitorsLine);
        Assert.False(RealSystem.TryParse(head + "monitor x = v", out _, out err));
        Assert.Contains("already declared", err);
        Assert.False(RealSystem.TryParse(head + "monitor = v", out _, out err));
        Assert.Contains("line 4", err);
        string nine = head + string.Join("\n", Enumerable.Range(0, 9).Select(k => $"monitor q{k} = x"));
        Assert.False(RealSystem.TryParse(nine, out _, out err));
        Assert.Contains("at most 8 monitors", err);
        // The word is not reserved: a state variable may still be called monitor.
        Assert.True(RealSystem.TryParse("state monitor v\nmonitor' = v\nv' = -monitor", out _, out err), err);
        // A monitor changes nothing in the picture.
        var with = Frame(new HsvPalette());
        var p = PendulumParams();
        p.UserSysText = string.Join("\n", Pendulum.Split('\n').Where(l => !l.StartsWith("monitor", StringComparison.Ordinal)));
        var without = new UserSystemCalculator(24, 16) { ColorMap = new HsvPalette(), FractalParameters = p, CenterX = 0.3, CenterY = 0.2, Zoom = 0.4 };
        without.Calculate(TestContext.Current.CancellationToken);
        Assert.Equal(without.ColorBuffer, with.ColorBuffer);
    }

    // ── The built-in families: a one-pixel frame is one launch, at the centre ──────────────────

    private static OutcomeSample One(IFractalCalculator c, double x, double y, FractalParameters p)
    {
        var map = new Capture();
        c.ColorMap = map; ((dynamic)c).FractalParameters = p; c.CenterX = x; c.CenterY = -y;   // the view's y points down
        c.Calculate(TestContext.Current.CancellationToken);
        Assert.Equal(0xFF123456u, c.ColorBuffer[0]);
        return Assert.Single(map.Samples);
    }

    private static void Same(OutcomeSample got, int fate, int fateCount, double time, int steps, ReadOnlySpan<double> state, double tol = 0, bool chaos = true)
    {
        Assert.Equal((fate, fateCount, steps, state.Length), (got.Fate, got.FateCount, got.Steps, got.StateCount));
        Assert.Equal(time, got.Time, tol);
        Assert.InRange(got.TimeNorm, 0.0, 1.0);
        for (int k = 0; k < 8; k++) Assert.Equal(k < state.Length ? state[k] : 0.0, got.State[k], tol);
        Assert.Equal((false, 0.0, chaos), (got.Classified, got.EnergyDrift, got.HasChaos));   // the values: S2149ChaosColourTests
        Assert.True(steps > 0 && state.ToArray().Any(v => v != 0));
    }

    [Fact]
    public void Every_Built_In_Family_Hands_Over_Its_Trace()
    {
        var p = new FractalParameters();
        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];

        foreach (var (x, y) in new[] { (0.1, 0.2), (-0.3, 0.15) })
        {
            s.Clear();
            var hh = HenonHeilesScene.Build(p).Trace(x, y, s);
            Assert.True(hh.Valid);
            Same(One(new HenonHeilesCalculator(1, 1), x, y, p), hh.Exit, HenonHeilesSystem.ExitCount, hh.Time, hh.Steps, s[..4]);
            var up = UserPotentialScene.Build(p).Trace(x, y, s);
            Assert.True(up.Valid);
            var upGot = One(new UserPotentialCalculator(1, 1), x, y, p);
            Same(upGot, up.Gate, upGot.FateCount, up.Time, up.Steps, s[..4]);
            var uhScene = UserHamiltonianScene.Build(p);
            var uh = uhScene.Trace(x, y, s);
            Assert.True(uh.Valid);
            var uhGot = One(new UserHamiltonianCalculator(1, 1), x, y, p);
            Same(uhGot, uh.Gate, uhGot.FateCount, uh.Time, uh.Steps, s[..(2 * uhScene.Model.N)]);
        }

        foreach (var (x, y) in new[] { (0.4, 0.5), (-1.3, 0.4) })
        {
            var t = ThreeBodyScene.Build(p).Trace(x, y, s);
            Assert.True(t.Valid);
            Same(One(new ThreeBodyCalculator(1, 1), x, y, p), t.Gate, ThreeBodyCalculator.GateCount(ThreeBodyView.Fates), t.Time, t.Steps, s[..4]);
        }

        // The Lagrange view hands over the converged point: it is where the force vanishes.
        var lag = new FractalParameters { ThreeBodyView = ThreeBodyView.LagrangeBasins };
        var l = One(new ThreeBodyCalculator(1, 1), 0.6, 0.7, lag);
        Assert.True(l.Fate >= 0 && l.StateCount == 2);
        double mu = ThreeBodyScene.Build(lag).Mu, hs = 1e-5;
        Assert.Equal(0.0, (ThreeBodySystem.Omega(mu, l.State[0] + hs, l.State[1]) - ThreeBodySystem.Omega(mu, l.State[0] - hs, l.State[1])) / (2 * hs), 1e-6);
        Assert.Equal(0.0, (ThreeBodySystem.Omega(mu, l.State[0], l.State[1] + hs) - ThreeBodySystem.Omega(mu, l.State[0], l.State[1] - hs)) / (2 * hs), 1e-6);

        var sb = SpinningBinaryScene.Build(p).Trace(1.0, 0.7, s);
        Same(One(new SpinningBinaryCalculator(1, 1), 1.0, 0.7, p), sb.Gate, SpinningBinaryScene.GateCount, sb.Time, sb.Steps, s[..SpinningBinarySystem.StateSize]);

        var mx = MixmasterScene.Build(p).Trace(1.5, 0.8, s);
        Assert.True(mx.Valid);
        Same(One(new MixmasterCalculator(1, 1), 1.5, 0.8, p), mx.Gate, MixmasterSystem.GateCount, mx.Time, mx.Steps, s[..6]);
    }

    [Fact]
    public void Magnetised_Hole_And_Ring_Hand_Over_Their_Traces()
    {
        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
        var p = Region(FractalType.MagnetisedBlackHole, _ => true, out var rm);
        var scene = MagnetisedBhScene.Build(p);
        int seen = 0;
        for (int k = 0; k < 400 && seen < 4; k += 7)
        {
            var (x, y) = MagnetisedBlackHoleCalculator.PlaneAt(k % 20 + 0.5, k / 20 + 0.5, 20, 20, rm.CenterX, rm.CenterY, rm.Zoom);
            s.Clear();
            var o = scene.Trace(x, y, s);
            if (!o.Valid || o.Steps == 0) continue;
            Same(One(new MagnetisedBlackHoleCalculator(1, 1), x, y, p), o.Gate, MagnetisedBhSystem.GateCount, o.Time, o.Steps, s[..4]);
            seen++;
        }
        Assert.Equal(4, seen);

        var pr = Region(FractalType.BlackHoleRingOrbits, r => r.Params!.BhRingView == (int)BlackHoleRingView.Fates, out var rr);
        var ring = BhRingScene.Build(pr);
        seen = 0;
        for (int k = 0; k < 400 && seen < 4; k += 7)
        {
            var (r, ur) = BlackHoleRingCalculator.PlaneAt(k % 20 + 0.5, k / 20 + 0.5, 20, 20, rr.CenterX, rr.CenterY, rr.Zoom, ring.VelocityScale);
            double lam = r > BhRingSystem.CaptureR ? ring.EquatorLambda(r) : double.NaN;
            if (!double.IsFinite(lam) || !ring.LaunchState(r, ur, s, lam)) continue;
            var sys = ring.System(ring.FateTime);
            var settings = ring.Settings;
            var o = ScatteringIntegrator.Trace(ref sys, s, in settings);
            Same(One(new BlackHoleRingCalculator(1, 1), r, ur * ring.VelocityScale, pr), sys.Gate, BhRingSystem.GateCount, sys.Time, o.Steps, s[..5], 1e-6);
            seen++;
        }
        Assert.Equal(4, seen);
    }

    private static FractalParameters Region(FractalType type, Func<FractalRegion, bool> which, out FractalRegion region)
    {
        region = FractalRegionLibrary.Instance.BuiltIns.First(r => r.FractalType == type && which(r));
        var p = new FractalParameters();
        region.Params!.ApplyTo(p);
        return p;
    }

    [Theory]
    [InlineData(BlackHoleChannel.Fate, false)]
    [InlineData(BlackHoleChannel.Winding, true)]
    [InlineData(BlackHoleChannel.Delay, false)]
    public void Black_Hole_Rays_Hand_Over_Their_Trace_In_Every_Colouring(BlackHoleChannel channel, bool shade)
    {
        var p = new FractalParameters { BlackHoleChannel = channel, BlackHoleShadeFates = shade, BlackHoleSolidBlocks = true };
        Span<double> s = stackalloc double[6];
        var fates = new HashSet<int>();
        foreach (var (x, y) in new[] { (0.0, 0.0), (-3.0, 0.5), (3.0, 0.5), (0.5, 7.0), (11.0, 2.0) })
        {
            var c = new BlackHoleShadowCalculator(1, 1) { Zoom = 0.14 };
            var got = One(c, x, y, p);
            var scene = BlackHoleShadowCalculator.Scene.Build(p, 0.14, BlackHoleShadowCalculator.PixelPitch(1, 1, 0.14));
            var (o, sys) = scene.Trace(x, y, s, channel != BlackHoleChannel.Fate);
            int gate = o.Fate == ScatterFate.Captured ? o.Body : o.Fate == ScatterFate.Escaped ? scene.EscapedGate : -1;
            Same(got, gate, scene.Holes.Length + 1, Math.Max(0.0, sys.Delay), o.Steps, s, chaos: false);   // its own kernel, no tangent
            fates.Add(gate);
        }
        Assert.True(fates.Count >= 2);
    }
}
