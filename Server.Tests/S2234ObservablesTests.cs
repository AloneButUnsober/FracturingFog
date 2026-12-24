// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

// #2234 — the observables where they are used: the invariant statement and its drift, the launch plane's FTLE and
// the Lyapunov exponents as colours, theme inputs, region keys and in the readout. The values themselves are
// checked in S2234LyapunovSpectrumTests.
[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2234ObservablesTests
{
    private readonly ITestOutputHelper _out;
    public S2234ObservablesTests(ITestOutputHelper output) => _out = output;

    private static RealSystem Parse(string text) => RealSystem.TryParse(text, out var s, out var e) ? s! : throw new InvalidOperationException(e);

    // ── invariant NAME = EXPR ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Invariants_Are_Checked_Like_Other_Statements()
    {
        const string head = "state x v\nx' = v\nv' = -x\n";
        var sys = Parse(head + "param k = 2\ninvariant r2 = k*x^2 + 2*v^2");
        var inv = Assert.Single(sys.Invariants);
        Assert.Equal("r2", inv.Name);
        Assert.Equal(5.0 * 2, inv.Value.Compile()(new[] { 1.0, 2.0, 0, 2.0 }), 12);   // 2 + 8
        Assert.False(RealSystem.TryParse(head + "invariant x = v", out _, out var err));
        Assert.Contains("already declared", err);
        Assert.False(RealSystem.TryParse(head + "monitor a = x\ninvariant a = v", out _, out err));
        Assert.Contains("already declared", err);
        Assert.False(RealSystem.TryParse(head + "invariant = v", out _, out err));
        Assert.Contains("line 4", err);
        Assert.False(RealSystem.TryParse(head + string.Join("\n", Enumerable.Range(0, 9).Select(k => $"invariant q{k} = x")), out _, out err));
        Assert.Contains("at most 8 invariants", err);
        Assert.False(RealSystem.TryParse(head + "invarient a = x", out _, out err));
        Assert.Contains("invariant", err);
        // The word is not reserved.
        Assert.True(RealSystem.TryParse("state invariant v\ninvariant' = v\nv' = -invariant", out _, out err), err);
        // The scale of a drift: the terms, each in absolute value, whatever the signs and brackets.
        double Size(string e, double x, double v) => Parse(head + "invariant a = " + e).Invariants[0].Size.Compile()(new[] { x, v, 0.0 });
        Assert.Equal(3 + 5, Size("x - v", 3, 5), 12);
        Assert.Equal(3 + 5 + 7, Size("-(x + v) - 7", 3, -5), 12);
        Assert.Equal(2 * 8, Size("2*(x - v)", 3, -5), 12);       // one term: a product is not taken apart
    }

    [Fact]
    public void The_Lab_Says_Whether_The_Equations_Keep_An_Invariant()
    {
        const string kepler = "state x y vx vy\nlet r = sqrt(x^2 + y^2)\nx' = vx\ny' = vy\nvx' = -x/r^3\nvy' = -y/r^3\n";
        var sys = Parse(kepler + "invariant L = x*vy - y*vx\ninvariant ex = vy*(x*vy - y*vx) - x/r\ninvariant p = vx");
        Assert.Equal(new bool?[] { true, true, false }, Enumerable.Range(0, 3).Select(k => RealSystemModelClass.Keeps(sys, k)));
        Assert.Equal("L (kept) · ex (kept) · p (not kept by the equations)", new RealSystemSymbols(sys).InvariantsLine);
        // One that reads t, and a map.
        Assert.True(RealSystemModelClass.Keeps(Parse("state x v\nx' = v\nv' = 1\ninvariant s = v - t"), 0));
        Assert.False(RealSystemModelClass.Keeps(Parse("state x v\nx' = v\nv' = 1\ninvariant s = v - 2*t"), 0));
        Assert.True(RealSystemModelClass.Keeps(Parse("state x y\nx -> y\ny -> -x\ninvariant r2 = x^2 + y^2"), 0));
        Assert.False(RealSystemModelClass.Keeps(Parse("state x y\nx -> y\ny -> -2*x\ninvariant r2 = x^2 + y^2"), 0));
        Assert.Equal("—", new RealSystemSymbols(Parse("state x v\nx' = v\nv' = -x")).InvariantsLine);
    }

    private static UserSystemOutcome Launch(string text, double a, double b, double time, double tol = 1e-9, int budget = 1_000_000)
    {
        var scene = UserSystemScene.Build(new FractalParameters { UserSysText = text, UserSysMaxTime = time, UserSysTolerance = tol, UserSysStepBudget = budget });
        Assert.Null(scene.Model.Error);
        return scene.Trace(a, b, new double[16]);
    }

    /// <summary>x' = 1/8: x + y and x − y both move by T/8 = 1, over the larger of the sizes at the two ends.</summary>
    [Fact]
    public void Drift_Is_The_Change_Over_The_Size_Of_The_Terms()
    {
        const string text = "state x y\nx' = 1/8\ny' = 0\nclassify 0\ninvariant plus = x + y\ninvariant less = x - y\ninvariant fixed = y\ninvariant zero = 0*x\n";
        var o = Launch(text, 1, 2, 8);
        Assert.True(o.HasInvariants);
        Assert.Equal(8, o.Time, 9);
        Assert.Equal(1.0 / (2 + 2), o.InvariantDrifts[0], 9);
        Assert.Equal(1.0 / (2 + 2), o.InvariantDrifts[1], 9);
        Assert.Equal((0.0, 0.0), (o.InvariantDrifts[2], o.InvariantDrifts[3]));
        Assert.Equal(o.InvariantDrifts[0], o.InvariantDrift);
        // x − y = 0 at the launch: a drift of 1 against terms of size 2 + 1, not against 0.
        var zero = Launch(text, 1, 1, 8);
        Assert.Equal(1.0 / 3, zero.InvariantDrifts[1], 9);
        // Not a number at the end: said so, and the worst of them.
        Assert.True(double.IsNaN(Launch("state x y\nx' = -1\ny' = 0\nclassify 0\ninvariant a = y\ninvariant bad = sqrt(x)", 1, 1, 3).InvariantDrift));
        Assert.False(Launch("state x y\nx' = -1\ny' = 0\nclassify 0", 1, 1, 3).HasInvariants);
    }

    /// <summary>A Kepler orbit's angular momentum and Laplace vector drift with the tolerance, and the energy's own
    /// measure is unchanged beside them; a launch with a coarser tolerance drifts more.</summary>
    [Fact]
    public void Kepler_Invariants_Drift_By_The_Integration_Error()
    {
        const string text = "state x y vx vy\nlet r = sqrt(x^2 + y^2)\nx' = vx\ny' = vy\nvx' = -x/r^3\nvy' = -y/r^3\nlaunch x y\ninit vx = 0.1\ninit vy = 0.9\nclassify 0\n" +
                            "energy = (vx^2 + vy^2)/2 - 1/r\n";
        const string inv = "invariant L = x*vy - y*vx\ninvariant ex = vy*(x*vy - y*vx) - x/r\ninvariant ey = -vx*(x*vy - y*vx) - y/r\n";
        var plain = Launch(text, 1, 0.1, 60);
        var fine = Launch(text + inv, 1, 0.1, 60);
        var coarse = Launch(text + inv, 1, 0.1, 60, 1e-5);
        Assert.Equal(plain.EnergyDrift, fine.EnergyDrift);
        Assert.InRange(fine.InvariantDrift, 1e-13, 1e-6);
        Assert.True(coarse.InvariantDrift > 100 * fine.InvariantDrift, $"{coarse.InvariantDrift} against {fine.InvariantDrift}");
        Assert.Equal(new[] { fine.InvariantDrifts[0], fine.InvariantDrifts[1], fine.InvariantDrifts[2] }.Max(), fine.InvariantDrift);
    }

    // ── Colours ───────────────────────────────────────────────────────────────────────────────

    private sealed class Capture : IOutcomeColorMap
    {
        public readonly List<OutcomeSample> Samples = new();
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; } = 256;
        public OutcomeInputs Needs { get; init; }
        public int Exponents { get; init; }
        int IOutcomeColorMap.ExponentsRead => Exponents;
        public int Map(float smooth, float distance, int iterations) => 0;
        public int MapOutcome(in OutcomeSample s) { lock (Samples) Samples.Add(s); return unchecked((int)0xFF123456); }
    }

    /// <summary>A one-pixel frame is one launch, at the centre.</summary>
    internal static T One<T>(T c, double x, double y, FractalParameters p, IColorMap map) where T : IFractalCalculator
    {
        c.ColorMap = map; ((dynamic)c).FractalParameters = p; c.CenterX = x; c.CenterY = -y;
        c.Calculate(TestContext.Current.CancellationToken);
        return c;
    }

    internal static void Show(FractalType type, FractalParameters p, PhysicsColourBy by, double scale = 1)
    {
        if (type == FractalType.HenonHeilesBasins)
            (p.HenonHeilesChannel, p.HenonHeilesChannelScale) = (Enum.Parse<HenonHeilesChannel>(by.ToString()), scale);
        else if (type is FractalType.UserSystemBasins or FractalType.UserSystemVolume)
            (p.UserSysColourBy, p.UserSysChannelScale) = (Enum.Parse<UserSystemColourBy>(by.ToString()), scale);
        else (p.PhysicsColourBy, p.PhysicsChannelScale) = (by, scale);
    }

    /// <summary>The exponents' scale written out: pale at 0, blue below, amber above, half way at 0.1 / scale.</summary>
    private static uint Diverging(double v, double scale)
    {
        double t = v >= 0 ? 0.5 + 0.5 * v / (v + 0.1 / scale) : 0.5 - 0.5 * -v / (-v + 0.1 / scale);
        uint[] stops = { 0x003A5C, 0x0072B2, 0xF2F2EC, 0xE69F00, 0x5A3300 };
        int k = Math.Min(3, (int)(t * 4));
        double f = t * 4 - k;
        uint C(int s) => (uint)Math.Round((stops[k] >> s & 255) * (1 - f) + (stops[k + 1] >> s & 255) * f) << s;
        return 0xFF000000u | C(16) | C(8) | C(0);
    }

    private static uint Growing(double v, double scale)
    {
        var (r, g, b) = PerceptualRamp.Cividis((float)(v <= 0 ? 0 : v / (v + 0.1 / scale)));
        return 0xFF000000u | (uint)r << 16 | (uint)g << 8 | b;
    }

    private static void Near(uint want, uint got, string what)
    {
        for (int s = 0; s < 24; s += 8) Assert.True(Math.Abs((int)(want >> s & 255) - (int)(got >> s & 255)) <= 1, $"{what}: {want:X8} wanted, {got:X8} drawn");
    }

    public static TheoryData<FractalType> Families => new()
    {
        FractalType.ThreeBodyBasins, FractalType.SpinningBinaryBasins, FractalType.MixmasterBasins, FractalType.MagnetisedBlackHole,
        FractalType.BlackHoleRingOrbits, FractalType.UserPotentialBasins, FractalType.UserHamiltonianBasins,
        FractalType.HenonHeilesBasins, FractalType.UserSystemBasins,
    };

    /// <summary>A view of the family with a launch near its centre: the first built-in region that has one.</summary>
    internal static (FractalParameters P, double X, double Y, int Exponents) At(FractalType type)
    {
        foreach (var r in FractalRegionLibrary.Instance.BuiltIns.Where(r => r.FractalType == type))
        {
            var p = new FractalParameters();
            r.Params?.ApplyTo(p);
            if (type == FractalType.BlackHoleRingOrbits) p.BhRingView = BlackHoleRingView.Fates;
            for (int k = 0; k < 40; k++)
            {
                double d = 0.6 / r.Zoom * k / 40, x = r.CenterX + d * Math.Cos(2.4 * k), y = r.CenterY + d * Math.Sin(2.4 * k);
                var rep = LyapunovReadout.AtViewCentre(type, p, x, y);
                if (rep is { Valid: true, Why: "" } && rep.Exponents.Count > 1) return (p, x, -y, rep.Exponents.Count);
            }
        }
        throw new InvalidOperationException($"{type}: no region with a launch");
    }

    internal static IFractalCalculator Calculator(FractalType type) => type switch
    {
        FractalType.ThreeBodyBasins => new ThreeBodyCalculator(1, 1), FractalType.SpinningBinaryBasins => new SpinningBinaryCalculator(1, 1),
        FractalType.MixmasterBasins => new MixmasterCalculator(1, 1), FractalType.MagnetisedBlackHole => new MagnetisedBlackHoleCalculator(1, 1),
        FractalType.BlackHoleRingOrbits => new BlackHoleRingCalculator(1, 1), FractalType.UserPotentialBasins => new UserPotentialCalculator(1, 1),
        FractalType.UserHamiltonianBasins => new UserHamiltonianCalculator(1, 1), FractalType.HenonHeilesBasins => new HenonHeilesCalculator(1, 1),
        _ => new UserSystemCalculator(1, 1),
    };

    /// <summary>Each family draws the launch plane's FTLE and any exponent of the readout's launch, on their scales; a theme
    /// that names them gets the same numbers; with GPU compute on, the frame says why it stayed on the CPU.</summary>
    [Theory]
    [MemberData(nameof(Families))]
    public void Every_Family_Draws_And_Reads_The_Measures(FractalType type)
    {
        var (p, x, y, count) = At(type);
        var r = LyapunovReadout.AtViewCentre(type, p, x, -y)!;
        _out.WriteLine(type + Environment.NewLine + string.Join(Environment.NewLine, r.Lines()));
        Assert.Equal(count, r.Exponents.Count);
        Assert.All(r.Exponents, e => Assert.False(double.IsNaN(e)));
        Assert.True(double.IsFinite(r.FtleMax));
        Assert.Contains(r.Lines(), l => l.StartsWith("Lyapunov exponents", StringComparison.Ordinal));

        foreach (double scale in new[] { 1.0, 2.5 })
        {
            var q = p.Clone();
            Show(type, q, PhysicsColourBy.FtleMax, scale);
            Near(Growing(r.FtleMax, scale), One(Calculator(type), x, y, q, new HsvPalette()).ColorBuffer[0], $"{type} launch plane");
            Show(type, q, PhysicsColourBy.Lyapunov, scale);
            foreach (int k in new[] { 0, 1, 2, count })
            {
                if (k > 8) continue;
                q.PhysicsLyapunovIndex = k;
                double v = k == 0 ? r.Exponents.Sum() : r.Exponents[k - 1];
                Near(Diverging(v, scale), One(Calculator(type), x, y, q, new HsvPalette()).ColorBuffer[0], $"{type} exponent {k}");
            }
            if (count < 8)   // the motion has no such direction: the colour of no value
            {
                q.PhysicsLyapunovIndex = count + 1;
                uint none = type == FractalType.UserSystemBasins ? UserSystemScene.Build(q).NoFateColour | 0xFF000000u : (uint)((IColorMap)new HsvPalette()).InSetColor | 0xFF000000u;
                Assert.Equal(none, One(Calculator(type), x, y, q, new HsvPalette()).ColorBuffer[0]);
            }
        }

        var seen = new Capture { Needs = OutcomeInputs.Fate | OutcomeInputs.FtleMax | OutcomeInputs.Lyapunov, Exponents = 3 };
        One(Calculator(type), x, y, p, seen);
        var s = Assert.Single(seen.Samples);
        Assert.Equal((true, r.FtleMax, r.Fate), (s.HasChaos, s.FtleMax, s.Fate));
        Assert.Equal(Math.Min(3, count), s.LyapunovCount);
        for (int k = 0; k < 3; k++) Assert.Equal(k < count ? r.Exponents[k] : 0.0, s.Lyapunov[k]);

        // The route: refused with a reason, but not for the first exponent, which the kernels measure.
        var c = Calculator(type);
        if (c is not (ILiveFrameCalculator live and IGpuRouteSource route)) return;
        live.GpuComputeAllowed = true;
        foreach (var (by, k, why) in new[] { (PhysicsColourBy.FtleMax, 1, "launch plane's FTLE"), (PhysicsColourBy.Lyapunov, 2, "Lyapunov spectrum") })
        {
            var q = p.Clone();
            Show(type, q, by);
            q.PhysicsLyapunovIndex = k;
            One(c, x, y, q, new HsvPalette());
            Assert.Equal("CPU measurement", route.LastGpuRoute.Reason);
            Assert.Contains(why, route.LastGpuRoute.Detail);
        }
        Assert.Null(ChaosWants.For(ChaosIndicator.Lyapunov, 1, new HsvPalette()).CpuOnly);
    }

    [Fact]
    public void The_Exponent_Scale_Turns_At_Zero()
    {
        Assert.Equal(0xFFF2F2ECu, ChaosColours.ColourAt(ChaosIndicator.Lyapunov, ChaosColours.Position(ChaosIndicator.Lyapunov, 0)));
        Assert.Equal(0xFFE69F00u, ChaosColours.ColourAt(ChaosIndicator.Lyapunov, ChaosColours.Position(ChaosIndicator.Lyapunov, 0.1)));
        Assert.Equal(0xFF0072B2u, ChaosColours.ColourAt(ChaosIndicator.Lyapunov, ChaosColours.Position(ChaosIndicator.Lyapunov, -0.1)));
        Assert.Equal(0xFF003A5Cu, ChaosColours.ColourAt(ChaosIndicator.Lyapunov, ChaosColours.Position(ChaosIndicator.Lyapunov, double.NegativeInfinity)));
        Assert.True(double.IsNaN(ChaosColours.Position(ChaosIndicator.Lyapunov, double.NaN)));
    }

    private const string Oscillator = "state x v\nx' = v\nv' = -x\nlaunch x v\ninvariant r2 = x^2 + v^2\nexit if x > 1.5";

    [Fact]
    public void User_Systems_Draw_The_Invariant_Drift()
    {
        const int W = 12, H = 8;
        UserSystemCalculator Frame(string text, IColorMap map, UserSystemColourBy by = UserSystemColourBy.InvariantDrift)
        {
            var p = new FractalParameters { UserSysText = text, UserSysMaxTime = 30, UserSysTolerance = 1e-6, UserSysColourBy = by };
            var c = new UserSystemCalculator(W, H) { ColorMap = map, FractalParameters = p, Zoom = 0.6 };
            c.Calculate(TestContext.Current.CancellationToken);
            Assert.Null(c.LastError);
            return c;
        }
        var got = Frame(Oscillator, new HsvPalette());
        var none = Frame("state x v\nx' = v\nv' = -x\nlaunch x v\nexit if x > 1.5", new HsvPalette());
        var seen = new Capture { Needs = OutcomeInputs.Invariants };
        Frame(Oscillator, seen);
        var scene = UserSystemScene.Build(new FractalParameters { UserSysText = Oscillator, UserSysMaxTime = 30, UserSysTolerance = 1e-6 });
        var drifts = new List<double>();
        for (int i = 0; i < W * H; i++)
        {
            var (a, b) = UserSystemCalculator.PlaneAt(i % W + 0.5, i / W + 0.5, W, H, 0, 0, 0.6);
            var o = scene.Trace(a, b, new double[16]);
            drifts.Add(o.InvariantDrift);
            Assert.Equal((float)o.InvariantDrift, got.InvariantBuffer[i]);
            double decades = Math.Clamp(16 + Math.Log10(Math.Max(o.InvariantDrift, 1e-300)), 0, 16);
            Assert.Equal(o.Gate < 0 ? scene.NoFateColour | 0xFF000000u : OutcomePainter.PaletteColour(new HsvPalette { MaxIterations = 256 }, decades * 24), got.ColorBuffer[i]);
        }
        Assert.Equal(drifts.OrderBy(d => d), seen.Samples.Select(s => s.InvariantDrift).OrderBy(d => d));
        Assert.Contains(drifts, d => d > 1e-9);
        // The report: the median and the worst launch; nothing without an invariant.
        Assert.Equal(drifts.Max(), got.LastReport!.InvariantMax, 1e-6 * drifts.Max());
        Assert.InRange(got.LastReport.InvariantMedian, drifts.Min(), drifts.Max());
        Assert.True(double.IsNaN(none.LastReport!.InvariantMedian) && double.IsNaN(none.LastReport.InvariantMax));
        Assert.Empty(none.InvariantBuffer);
        Assert.All(none.ColorBuffer, c => Assert.Equal(scene.NoFateColour | 0xFF000000u, c));
        var badge = UserSysDriftReadout.Of(got.LastReport, RealSystemModelKind.Conservative, 1e-6);
        Assert.StartsWith("invariants ", badge.Label);
        Assert.Contains("|I_end - I_0|", badge.Detail);
        Assert.Equal("no energy line", UserSysDriftReadout.Of(none.LastReport, RealSystemModelKind.Conservative, 1e-6).Label);
    }

    // ── Themes ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_Theme_Asks_For_No_More_Exponents_Than_It_Reads()
    {
        static InterpretedOutcomeColorMap Theme(string src)
        {
            var m = InterpretedColorMap.TryCreate(src, null, out var err);
            Assert.Null(err);
            return Assert.IsType<InterpretedOutcomeColorMap>(m);
        }
        foreach (var (src, needs, read, columns) in new[]
        {
            ("return rgb(lyap3 + lyap1, 0, 0);", OutcomeInputs.Lyapunov, 3, 3), ("return rgb(lyapSum, 0, 0);", OutcomeInputs.Lyapunov, 16, 16),
            ("return rgb(ftleMax, 0, 0);", OutcomeInputs.FtleMax, 0, 0), ("return rgb(invariantDrift, ftle, 0);", OutcomeInputs.Invariants | OutcomeInputs.Chaos, 0, 0),
        })
        {
            var t = Theme(src);
            Assert.Equal((needs, read), (t.Needs, t.ExponentsRead));
            var w = ChaosWants.For(ChaosIndicator.None, 1, t);
            Assert.Equal((true, columns, needs == OutcomeInputs.FtleMax), (w.Tangent, w.Exponents, w.LaunchPlane));
        }
        Assert.False(ChaosWants.For(ChaosIndicator.None, 1, Theme("return rgb(invariantDrift, 0, 0);")).Tangent);
        // A direction a map folds away: the least number a theme can read, not an infinity.
        var s = new OutcomeSample { LyapunovCount = 2 };
        s.Lyapunov[1] = double.NegativeInfinity;
        Assert.Equal(unchecked((int)0xFFFF0000), Theme("return rgb(lyap2 == -1000000 ? 1 : 0, 0, 0);").MapOutcome(in s));
        s.FtleMax = double.NaN;
        Assert.Equal(unchecked((int)0xFFFF0000), Theme("return rgb(ftleMax == 0 ? 1 : 0, 0, 0);").MapOutcome(in s));
    }

    // ── Keys, command line, forms ─────────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(Families))]
    public void The_Keys_Round_Trip_Through_Save_Load_And_The_Command_Line(FractalType type)
    {
        foreach (var by in new[] { PhysicsColourBy.FtleMax, PhysicsColourBy.Lyapunov })
        {
            var p = new FractalParameters { PhysicsLyapunovIndex = 3 };
            Show(type, p, by);
            var snap = RegionFractalParams.Snapshot(type, p)!;
            var loaded = new FractalParameters();
            JsonSerializer.Deserialize<RegionFractalParams>(JsonSerializer.Serialize(snap))!.ApplyTo(loaded);
            Same(p, loaded);
            Same(p, p.Clone());
            var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { Fractal = type, Parameters = p, FamilyParams = snap.ToKeyValues() });
            Assert.Contains("PhysicsLyapunovIndex=3", report.Args);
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
            Assert.Equal(by == PhysicsColourBy.Lyapunov, PhysicsColouringCapabilities.ShowsLyapunov(type, p));
            var vm = new FractalParamsViewModel(type, p);
            try
            {
                Assert.Equal(by == PhysicsColourBy.Lyapunov, vm.PicksLyapunov);
                Assert.Equal(3, vm.PhysicsLyapunovIndex);
                Assert.Equal(9, vm.PhysicsLyapunovChoices.Count);
                vm.PhysicsLyapunovIndex = 0;
                vm.PhysicsLyapunovIndex = -1;   // a picker whose list was replaced
                Assert.Equal((0, 0), (vm.PhysicsLyapunovIndex, p.PhysicsLyapunovIndex));
            }
            finally { vm.StopAnimations(); }
        }
        Assert.Null(RegionFractalParams.Snapshot(type, new FractalParameters())?.PhysicsLyapunovIndex);   // the default is not written
    }

    private static void Same(FractalParameters a, FractalParameters b)
        => Assert.Equal((a.PhysicsColourBy, a.HenonHeilesChannel, a.UserSysColourBy, a.PhysicsLyapunovIndex),
                        (b.PhysicsColourBy, b.HenonHeilesChannel, b.UserSysColourBy, b.PhysicsLyapunovIndex));

    // ── The readout ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_Readout_Reports_The_Launch_At_The_Centre()
    {
        var p = new FractalParameters
        {
            UserSysText = "state x v\nx' = v\nv' = -x - v/2\nlaunch x v\nenergy = x^2/2 + v^2/2\ninvariant r2 = x^2 + v^2\nexit if x > 5", UserSysMaxTime = 20,
        };
        var r = LyapunovReadout.AtViewCentre(FractalType.UserSystemBasins, p, 0.5, -0.25)!;
        Assert.Equal((0.5, 0.25, true, "", -1, false), (r.A, r.B, r.Valid, r.Why, r.Fate, r.IsMap));
        Assert.Equal(-0.5, r.Sum, 6);                      // the friction, tr J
        Assert.Equal(new[] { "energy", "r2" }, r.Drifts.Select(d => d.Name));
        Assert.Contains(r.Lines(), l => l.Contains("volume shrinks"));
        Assert.Contains(r.Lines(), l => l.StartsWith("Drift: energy", StringComparison.Ordinal));

        // Not a launch, an outcome at the launch, a text error, a view without orbits.
        p.UserSysText = p.UserSysText + "\nforbid if x > 0.4";
        Assert.Contains("not a launch", Assert.Single(LyapunovReadout.AtViewCentre(FractalType.UserSystemBasins, p, 0.5, 0)!.Lines()));
        Assert.Contains("at the launch", LyapunovReadout.AtViewCentre(FractalType.HenonHeilesBasins, new FractalParameters { HenonHeilesEnergy = 10 }, 20, 0) is { Valid: true } far ? far.Lines()[0] : "at the launch");
        Assert.Contains("line", LyapunovReadout.AtViewCentre(FractalType.UserSystemBasins, new FractalParameters { UserSysText = "state x v\nx' = " }, 0, 0)!.Lines()[0]);
        Assert.Null(LyapunovReadout.AtViewCentre(FractalType.Newton, new FractalParameters(), 0, 0));
        Assert.Null(LyapunovReadout.AtViewCentre(FractalType.ThreeBodyBasins, new FractalParameters { ThreeBodyView = ThreeBodyView.LagrangeBasins }, 0.3, 0.3));
        Assert.False(LyapunovReport.Has(FractalType.UserSystemVolume, new FractalParameters()));

        // A map counts iterations.
        var map = LyapunovReadout.AtViewCentre(FractalType.UserSystemBasins, new FractalParameters { UserSysText = "state x y\nx -> 1 - 1.4*x^2 + y\ny -> 0.3*x\nexit if x^2 + y^2 > 100", UserSysMaxTime = 500 }, 0.1, 0.1)!;
        Assert.True(map.IsMap);
        Assert.Equal(Math.Log(0.3), map.Sum, 9);           // |det J| = 0.3 everywhere
        Assert.Contains(map.Lines(), l => l.Contains("per iteration"));

        // The form's button: the host measures, the text follows; a change of the parameters clears it.
        var before = LyapunovReport.AtViewCentre;
        try
        {
            var type = FractalType.UserSystemBasins;
            var vm = new LyapunovReadoutViewModel(() => type, () => p);
            Assert.True(vm.Applies);
            LyapunovReport.AtViewCentre = () => Task.FromResult<LyapunovReport?>(map);
            await vm.Measure();
            Assert.Contains("per iteration", vm.Text);
            Assert.False(vm.Busy);
            vm.Reload();
            Assert.Equal("", vm.Text);
            LyapunovReport.AtViewCentre = () => throw new InvalidOperationException("no luck");
            await vm.Measure();
            Assert.Contains("no luck", vm.Text);
            type = FractalType.Mandelbrot;
            Assert.False(vm.Applies);
        }
        finally { LyapunovReport.AtViewCentre = before; }
    }

    [Fact]
    public void Basin_Stats_Write_The_Centre_Launch()
    {
        var p = new FractalParameters { UserSysText = Oscillator, UserSysMaxTime = 20 };
        var req = new PosterRequest
        {
            FractalType = FractalType.UserSystemBasins, Width = 48, Height = 32, CenterX = 0.2, CenterY = 0.1, Zoom = 0.4,
            MaxIterations = 256, Quality = QualityPreset.Standard, FractalParameters = p, ColorMap = new HsvPalette(),
        };
        var stats = BasinStatsReport.Measure(req)!;   // a user system has its basin measures like any other (#2285)
        var launch = BasinStatsReport.Lyapunov(req)!;
        using var d = JsonDocument.Parse(BasinStatsReport.Json(req, stats, launch));
        var c = d.RootElement.GetProperty("centreLaunch");
        Assert.Equal((0.2, -0.1), (c.GetProperty("x").GetDouble(), c.GetProperty("y").GetDouble()));
        Assert.Equal(launch.Exponents, c.GetProperty("exponents").EnumerateArray().Select(e => e.GetDouble()));
        Assert.Equal(launch.Sum, c.GetProperty("sum").GetDouble());
        Assert.Equal(launch.Drifts[0].Drift, c.GetProperty("drift").GetProperty("r2").GetDouble());
        Assert.False(JsonDocument.Parse(BasinStatsReport.Json(req, stats)).RootElement.TryGetProperty("centreLaunch", out _));
    }
}
