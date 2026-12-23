// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using FracturingFog.Batch;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

// #2149 — the chaos indicators as colours. The values themselves are checked in S2149ChaosIndicatorTests; here
// each family's calculator must draw, for one launch, the colour of the value its scene's trace gives, with the
// scales and the shading written out in this file. A view that cannot measure them keeps its fate colours.
[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2149ChaosColourTests
{
    private const PhysicsColourBy Megno = PhysicsColourBy.Megno, Fli = PhysicsColourBy.Fli, Ftle = PhysicsColourBy.Ftle;

    // ── The scales ────────────────────────────────────────────────────────────────────────────

    /// <summary>The place on the scale, written out: MEGNO 0.5 at 2, half way up at 6; FLI 10; FTLE 0.1.</summary>
    private static double Place(PhysicsColourBy by, ChaosValues v, double scale)
    {
        static double S(double x, double half) => x <= 0 ? 0 : x / (x + half);
        return by switch
        {
            Megno => v.Megno >= 2 ? 0.5 + 0.5 * S(v.Megno - 2, 4 / scale) : Math.Max(0, v.Megno) / 4,
            Fli => S(v.Fli, 10 / scale),
            _ => S(v.Ftle, 0.1 / scale),
        };
    }

    private static uint Colour(PhysicsColourBy by, double t)
    {
        if (by != Megno) { var (r, g, b) = PerceptualRamp.Cividis((float)t); return 0xFF000000u | (uint)r << 16 | (uint)g << 8 | b; }
        uint[] stops = { 0x003A5C, 0x0072B2, 0xF2F2EC, 0xE69F00, 0x5A3300 };
        int k = Math.Min(3, (int)(t * 4));
        double f = t * 4 - k;
        uint C(int s) => (uint)Math.Round((stops[k] >> s & 255) * (1 - f) + (stops[k + 1] >> s & 255) * f) << s;
        return 0xFF000000u | C(16) | C(8) | C(0);
    }

    [Fact]
    public void The_Scales_Have_Fixed_Points_And_Read_Without_Hue()
    {
        Assert.Equal(0xFFF2F2ECu, ChaosColours.ColourAt(ChaosIndicator.Megno, ChaosColours.Position(ChaosIndicator.Megno, 2)));
        Assert.Equal(0xFFE69F00u, ChaosColours.ColourAt(ChaosIndicator.Megno, ChaosColours.Position(ChaosIndicator.Megno, 6)));
        Assert.Equal(0xFF5A3300u, ChaosColours.ColourAt(ChaosIndicator.Megno, ChaosColours.Position(ChaosIndicator.Megno, double.PositiveInfinity)));
        Assert.Equal(0.5, ChaosColours.Position(ChaosIndicator.Fli, 10));
        Assert.Equal(0.5, ChaosColours.Position(ChaosIndicator.Fli, 5, 2), 12);
        Assert.Equal(0.5, ChaosColours.Position(ChaosIndicator.Ftle, 0.1));
        Assert.Equal(0.0, ChaosColours.Position(ChaosIndicator.Ftle, -1));   // a gap that shrank
        Assert.True(double.IsNaN(ChaosColours.Position(ChaosIndicator.Megno, double.NaN)));

        // Lightness alone carries the scales: always up for FLI / FTLE; up to 2 and down after it for MEGNO.
        static double Light(uint c) => 0.2126 * (c >> 16 & 255) + 0.7152 * (c >> 8 & 255) + 0.0722 * (c & 255);
        double fli = -1, meg = Light(ChaosColours.ColourAt(ChaosIndicator.Megno, 0)) - 1;
        for (int k = 0; k <= 32; k++)
        {
            double f = Light(ChaosColours.ColourAt(ChaosIndicator.Fli, k / 32.0)), m = Light(ChaosColours.ColourAt(ChaosIndicator.Megno, k / 32.0));
            Assert.True(f > fli, $"{k}: {fli} -> {f}");
            Assert.True(k <= 16 ? m > meg : m < meg, $"{k}: {meg} -> {m}");
            (fli, meg) = (f, m);
        }
    }

    // ── Every family: a one-pixel frame is one launch, at the centre ───────────────────────────

    /// <summary>A categorical theme that reports what it was handed: fate, bounces, path.</summary>
    private sealed class Seen : IBilliardColorMap
    {
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; } = 1000;
        public int Map(float smooth, float distance, int iterations) => 0;
        public int MapBilliard(int gate, int gates, int bounces, int max, float path) => (gate + 1) << 16 | bounces << 8 | (int)(path * 255);
    }

    /// <summary>A theme that colours outcomes itself and keeps what it was given.</summary>
    private sealed class Capture : IOutcomeColorMap
    {
        public readonly List<OutcomeSample> Samples = new();
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; } = 256;
        public OutcomeInputs Needs { get; init; }
        public int Map(float smooth, float distance, int iterations) => 0;
        public int MapOutcome(in OutcomeSample s) { lock (Samples) Samples.Add(s); return unchecked((int)0xFF123456); }
    }

    private static T One<T>(T c, double x, double y, FractalParameters p, IColorMap map) where T : IFractalCalculator
    {
        c.ColorMap = map; ((dynamic)c).FractalParameters = p; c.CenterX = x; c.CenterY = -y;   // the view's y points down
        c.Calculate(TestContext.Current.CancellationToken);
        return c;
    }

    private static void Near(uint a, uint b)
    {
        for (int s = 0; s < 24; s += 8) Assert.InRange((int)(a >> s & 255) - (int)(b >> s & 255), -1, 1);
    }

    /// <summary>One launch against <paramref name="v"/>, the indicators of its scene's own trace.</summary>
    private static void Check(FractalType type, Func<IFractalCalculator> make, double x, double y, int fate, ChaosValues v, Action<FractalParameters>? set = null)
    {
        Assert.True(v.Fli > 0 && double.IsFinite(v.Megno), $"{type} ({x}, {y}): {v}");
        foreach (var by in new[] { Megno, Fli, Ftle })
            foreach (double scale in new[] { 1.0, 2.5 })
            {
                var p = new FractalParameters();
                set?.Invoke(p);
                Show(type, p, by, scale);
                double t = Place(by, v, scale);
                Near(Colour(by, t), One(make(), x, y, p, new HsvPalette()).ColorBuffer[0]);

                p.PhysicsShadeFates = true;
                var none = (uint)((IColorMap)new HsvPalette()).InSetColor | 0xFF000000u;
                uint shaded = One(make(), x, y, p, new HsvPalette()).ColorBuffer[0], seen = One(make(), x, y, p, new Seen()).ColorBuffer[0] & 0xFFFFFF;
                if (fate < 0) { if (type != FractalType.UserSystemBasins) Assert.Equal(none, shaded); continue; }
                uint fateColour = Plain(fate);
                float bright = (float)(0.3 + 0.7 * t);
                Near((uint)(byte)((fateColour >> 16 & 255) * bright) << 16 | (uint)(byte)((fateColour >> 8 & 255) * bright) << 8 | (byte)((fateColour & 255) * bright), shaded);
                Assert.Equal((uint)(fate + 1), seen >> 16);
                Assert.InRange((int)(seen >> 8 & 255) - (int)Math.Round(64 * t), -1, 1);
                Assert.InRange((int)(seen & 255) - (int)(255 * t), -1, 1);
            }

        // A theme that names an indicator gets it, whatever the colouring; one that does not costs nothing.
        var q = new FractalParameters();
        set?.Invoke(q);
        foreach (bool wants in new[] { true, false })
        {
            var map = new Capture { Needs = wants ? OutcomeInputs.Fate | OutcomeInputs.Chaos : OutcomeInputs.Fate };
            One(make(), x, y, q, map);
            var s = Assert.Single(map.Samples);
            Assert.Equal(wants ? (true, v.Megno, v.Fli, v.Ftle) : (false, 0.0, 0.0, 0.0), (s.HasChaos, s.Megno, s.Fli, s.Ftle));
        }
    }

    private static readonly uint[] Okabe = { 0xE69F00, 0x56B4E9, 0x009E73, 0xF0E442, 0x0072B2, 0xD55E00, 0xCC79A7 };
    private static uint Plain(int fate) => Okabe[fate % 7];

    private static void Show(FractalType type, FractalParameters p, PhysicsColourBy by, double scale = 1)
    {
        if (type == FractalType.HenonHeilesBasins)
            (p.HenonHeilesChannel, p.HenonHeilesChannelScale) = (Enum.Parse<HenonHeilesChannel>(by.ToString()), scale);
        else if (type is FractalType.UserSystemBasins or FractalType.UserSystemVolume)
            (p.UserSysColourBy, p.UserSysChannelScale) = (Enum.Parse<UserSystemColourBy>(by.ToString()), scale);
        else (p.PhysicsColourBy, p.PhysicsChannelScale) = (by, scale);
    }

    private static FractalParameters Region(string name, out FractalRegion region)
    {
        region = FractalRegionLibrary.Instance.BuiltIns.First(r => r.Name == name);
        var p = new FractalParameters();
        region.Params!.ApplyTo(p);
        return p;
    }

    [Fact]
    public void Every_Family_Draws_Its_Indicators()
    {
        var p = new FractalParameters();
        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
        var chaos = new ChaosTrace();

        var hh = HenonHeilesScene.Build(p).Trace(0.1, 0.2, s, chaos.Clear());
        Check(FractalType.HenonHeilesBasins, () => new HenonHeilesCalculator(1, 1), 0.1, 0.2, hh.Exit, chaos.Values);
        var up = UserPotentialScene.Build(p).Trace(0.1, 0.2, s, chaos.Clear());
        Check(FractalType.UserPotentialBasins, () => new UserPotentialCalculator(1, 1), 0.1, 0.2, up.Gate, chaos.Values);
        var uh = UserHamiltonianScene.Build(p).Trace(0.1, 0.2, s, chaos.Clear());
        Check(FractalType.UserHamiltonianBasins, () => new UserHamiltonianCalculator(1, 1), 0.1, 0.2, uh.Gate, chaos.Values);
        foreach (var (x, y) in new[] { (0.4, 0.5), (-1.3, 0.4) })
        {
            var tb = ThreeBodyScene.Build(p).Trace(x, y, s, chaos.Clear());
            Check(FractalType.ThreeBodyBasins, () => new ThreeBodyCalculator(1, 1), x, y, tb.Gate, chaos.Values);
        }
        var sb = SpinningBinaryScene.Build(p).Trace(1.0, 0.7, s, chaos.Clear());
        Check(FractalType.SpinningBinaryBasins, () => new SpinningBinaryCalculator(1, 1), 1.0, 0.7, sb.Gate, chaos.Values);
        var mx = MixmasterScene.Build(p).Trace(1.5, 0.8, s, chaos.Clear());
        Check(FractalType.MixmasterBasins, () => new MixmasterCalculator(1, 1), 1.5, 0.8, mx.Gate, chaos.Values);

        var region = FractalRegionLibrary.Instance.BuiltIns.First(r => r.FractalType == FractalType.MagnetisedBlackHole);
        var pm = new FractalParameters();
        region.Params!.ApplyTo(pm);
        int seen = 0;
        for (int k = 0; k < 400 && seen < 2; k += 7)
        {
            var (x, y) = MagnetisedBlackHoleCalculator.PlaneAt(k % 20 + 0.5, k / 20 + 0.5, 20, 20, region.CenterX, region.CenterY, region.Zoom);
            var o = MagnetisedBhScene.Build(pm).Trace(x, y, s, chaos.Clear());
            if (!o.Valid || o.Steps == 0) continue;
            Check(FractalType.MagnetisedBlackHole, () => new MagnetisedBlackHoleCalculator(1, 1), x, y, o.Gate, chaos.Values, q => region.Params!.ApplyTo(q));
            seen++;
        }
        Assert.Equal(2, seen);
    }

    [Fact]
    public void The_Ring_Fates_View_Draws_Its_Indicators_And_The_Section_Does_Not_Need_Them()
    {
        var region = FractalRegionLibrary.Instance.BuiltIns.First(r => r.FractalType == FractalType.BlackHoleRingOrbits && r.Params!.BhRingView == (int)BlackHoleRingView.Fates);
        var p = new FractalParameters();
        region.Params!.ApplyTo(p);
        var scene = BhRingScene.Build(p);
        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
        const int w = 6, h = 4;
        var c = new BlackHoleRingCalculator(w, h) { CenterX = region.CenterX, CenterY = region.CenterY, Zoom = region.Zoom, ColorMap = new HsvPalette(), FractalParameters = p };
        c.Calculate(TestContext.Current.CancellationToken);
        var (fates, gates) = ((uint[])c.ColorBuffer.Clone(), (sbyte[])c.GateBuffer.Clone());
        p.PhysicsColourBy = Fli;
        c.Calculate(TestContext.Current.CancellationToken);
        Assert.Equal(gates, c.GateBuffer);
        var chaos = new ChaosTrace();
        int seen = 0;
        for (int i = 0; i < w * h; i++)
        {
            var (r, ur) = BlackHoleRingCalculator.PlaneAt(i % w + 0.5, i / w + 0.5, w, h, region.CenterX, region.CenterY, region.Zoom, scene.VelocityScale);
            if (!scene.LaunchState(r, ur, s)) { Assert.Equal(fates[i], c.ColorBuffer[i]); continue; }
            var sys = scene.System(scene.FateTime);
            var settings = scene.Settings;
            chaos.Begin(scene.Tangent, s);
            ChaosIntegrator.Trace(ref sys, s, in settings, chaos);
            Near(Colour(Fli, Place(Fli, chaos.Values, 1)), c.ColorBuffer[i]);
            seen++;
        }
        Assert.True(seen >= 4, $"{seen}");

        // The Section view plots crossings, so the setting changes nothing there.
        p.BhRingView = BlackHoleRingView.Section;
        c.Calculate(TestContext.Current.CancellationToken);
        var section = (uint[])c.ColorBuffer.Clone();
        p.PhysicsColourBy = PhysicsColourBy.Fate;
        c.Calculate(TestContext.Current.CancellationToken);
        Assert.Equal(c.ColorBuffer, section);
    }

    // ── User systems ──────────────────────────────────────────────────────────────────────────

    private const string Pendulum =
        "state omega theta\nparam g = 0.2 [0, 1]\nomega' = -g*omega - sin(theta)\ntheta' = omega\nlaunch theta omega\n" +
        "energy = omega^2/2 - cos(theta)\nexit if theta > 4\nexit if theta < -4";

    private static UserSystemCalculator User(string text, UserSystemColourBy by, int w = 12, int h = 8, Action<FractalParameters>? set = null)
    {
        var p = new FractalParameters { UserSysText = text, UserSysMaxTime = 12, UserSysP0 = 0.2, UserSysColourBy = by };
        set?.Invoke(p);
        var c = new UserSystemCalculator(w, h) { ColorMap = new HsvPalette(), FractalParameters = p, CenterX = 0.3, CenterY = 0.2, Zoom = 0.4 };
        c.Calculate(TestContext.Current.CancellationToken);
        Assert.Null(c.LastError);
        return c;
    }

    [Theory]
    [InlineData(Pendulum)]
    [InlineData("state x y\nx -> 1 - 1.4*x^2 + y\ny -> 0.3*x\nlaunch x y\nexit if x^2 + y^2 > 100")]
    public void User_Systems_Draw_Their_Indicators(string text)
    {
        var fate = User(text, UserSystemColourBy.Fate);
        var chaos = new ChaosTrace();
        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
        foreach (var by in new[] { Megno, Fli, Ftle })
        {
            var c = User(text, Enum.Parse<UserSystemColourBy>(by.ToString()));
            Assert.Equal(fate.GateBuffer, c.GateBuffer);
            Assert.Null(c.LastReport!.NoChaos);
            var scene = UserSystemScene.Build(((FractalParameters)((dynamic)c).FractalParameters));
            int growing = 0;
            for (int i = 0; i < c.ColorBuffer.Length; i++)
            {
                var (a, b) = UserSystemCalculator.PlaneAt(i % 12 + 0.5, i / 12 + 0.5, 12, 8, 0.3, 0.2, 0.4);
                var o = scene.Trace(a, b, s, chaos.Clear());
                Assert.True(o.Chaos != null);
                if (o.Chaos!.Value.Fli > 1) growing++;
                Near(Colour(by, Place(by, o.Chaos.Value, 1)), c.ColorBuffer[i]);
            }
            Assert.True(growing > 10, $"{growing}");
        }
    }

    /// <summary>A system that compiles, whose tangent equations do not: under 20,000 operations, each sine
    /// adding a cosine and the products of the chain rule.</summary>
    private static string TooLargeForATangent()
    {
        var sb = new StringBuilder("state x y z w\n");
        for (int v = 0; v < 4; v++)
        {
            sb.Append("xyzw"[v]).Append("' = ");
            for (int k = 0; k < 440; k++)
                sb.Append(k == 0 ? "" : " + ").Append(FormattableString.Invariant($"sin(x*{v * 1000 + k + 1.5}*y + z)*cos(w*{v * 1000 + k + 1.25} + x)"));
            sb.Append('\n');
        }
        return sb.Append("launch x y\nexit if x^2 + y^2 > 100").ToString();
    }

    [Fact]
    public void Where_They_Cannot_Be_Measured_The_Fates_Keep_Their_Colours_And_Something_Says_Why()
    {
        // A user system whose tangent equations pass the size limit.
        string big = TooLargeForATangent();
        var model = UserSystemModel.For(big);
        Assert.Null(model.Error);
        Assert.Null(model.TangentOrNull(out string? why));
        Assert.StartsWith("The variational equations are ", why);
        static void Short(FractalParameters p) { p.UserSysMaxTime = 0.01; p.UserSysStepBudget = 100; }
        var fate = User(big, UserSystemColourBy.Fate, 3, 2, Short);
        var c = User(big, UserSystemColourBy.Megno, 3, 2, Short);
        Assert.Equal(fate.ColorBuffer, c.ColorBuffer);
        Assert.Equal(why, c.LastReport!.NoChaos);
        Assert.Equal("no chaos indicators: " + why, c.LastPrecisionLabel);
        Assert.Null(fate.LastReport!.NoChaos);

        // The Lagrange view of the three-body type: a root finder, not a motion.
        var p = new FractalParameters { ThreeBodyView = ThreeBodyView.LagrangeBasins };
        uint[] Draw() { var t = new ThreeBodyCalculator(24, 16) { ColorMap = new HsvPalette(), FractalParameters = p, Zoom = 0.6 }; t.Calculate(TestContext.Current.CancellationToken); return t.ColorBuffer; }
        var plain = Draw();
        p.PhysicsColourBy = Megno;
        Assert.Equal(plain, Draw());
        Assert.True(plain.Distinct().Count() > 3);

        // The panel says so for a launch volume, and for the system above once a frame has reported.
        var up = new FractalParameters { UserSysText = Pendulum, UserSysColourBy = UserSystemColourBy.Megno };
        var volume = new FractalParamsViewModel(FractalType.UserSystemVolume, up);
        var basins = new FractalParamsViewModel(FractalType.UserSystemBasins, up);
        try
        {
            Assert.Contains("volume", volume.UserSysChaosNote);
            Assert.Equal("", basins.UserSysChaosNote);
            volume.UserSysColourBy = UserSystemColourBy.Fate;
            Assert.Equal("", volume.UserSysChaosNote);
        }
        finally { volume.StopAnimations(); basins.StopAnimations(); }
    }

    // ── Themes ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_ColorGen_Theme_And_The_Ftle_Pair_Read_The_Values()
    {
        var p = new FractalParameters();
        Span<double> s = stackalloc double[4];
        var chaos = new ChaosTrace();
        var o = HenonHeilesScene.Build(p).Trace(0.1, 0.2, s, chaos);
        foreach (var (name, value) in new[] { ("megno", chaos.Values.Megno), ("fli", chaos.Values.Fli), ("ftle", chaos.Values.Ftle) })
        {
            var map = InterpretedColorMap.TryCreate($"return rgb({name} / 20, 0, 0);", null, out var err);
            Assert.Null(err);
            uint got = One(new HenonHeilesCalculator(1, 1), 0.1, 0.2, p, map!).ColorBuffer[0];
            Assert.InRange((int)(got >> 16 & 255) - value / 20 * 255, -1.01, 1.01);
            Assert.True((got >> 16 & 255) is > 0 and < 255);
        }

        var pair = (DataDrivenBivariate)DataDrivenColorThemes.Create(new ColorThemeData
        {
            Name = "pair", Kind = ColorThemeKind.Bivariate, TwoChannelPhysics = TwoChannelPhysicsPair.FtleTime,
            Stops = new() { new() { Position = 0f, R = 0x00, G = 0x72, B = 0xB2 }, new() { Position = 1f, R = 0xE6, G = 0x9F, B = 0x00 } },
        })!;
        Assert.True((pair.Needs & OutcomeInputs.Chaos) != 0);
        var sample = new OutcomeSample { Fate = -1, FateCount = 3, TimeNorm = 0.25, HasChaos = true, Ftle = 0.1 };
        Assert.True(pair.OutcomeChannels(sample, out double a, out double b));   // drawn for a launch with no fate too
        Assert.Equal((0.5, 0.25), (a, b));
        sample.HasChaos = false;
        Assert.False(pair.OutcomeChannels(sample, out _, out _));
        sample.Fate = 1;
        Assert.True(pair.OutcomeChannels(sample, out a, out _));
        Assert.Equal(0.5, a, 12);   // no exponent: the fate
        var seen = new Capture { Needs = pair.Needs };
        One(new HenonHeilesCalculator(1, 1), 0.1, 0.2, p, seen);
        Assert.Equal(chaos.Values.Ftle, Assert.Single(seen.Samples).Ftle);
        Assert.Equal(o.Exit, seen.Samples[0].Fate);
    }

    // ── The keys ──────────────────────────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(S2262FateShadingTests.Families), MemberType = typeof(S2262FateShadingTests))]
    public void The_Choice_Round_Trips_Through_Save_Load_And_The_Command_Line(FractalType type)
    {
        foreach (var by in new[] { Megno, Fli, Ftle })
        {
            var p = new FractalParameters();
            Show(type, p, by, 1.5);
            var snap = RegionFractalParams.Snapshot(type, p)!;
            var loaded = new FractalParameters();
            System.Text.Json.JsonSerializer.Deserialize<RegionFractalParams>(System.Text.Json.JsonSerializer.Serialize(snap))!.ApplyTo(loaded);
            Same(p, loaded);
            var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { Fractal = type, Parameters = p, FamilyParams = snap.ToKeyValues() });
            string key = type == FractalType.HenonHeilesBasins ? "HenonHeilesChannel" : type is FractalType.UserSystemBasins or FractalType.UserSystemVolume ? "UserSysColourBy" : "PhysicsColourBy";
            Assert.Contains(report.Args, a => a.StartsWith(key + "=", StringComparison.Ordinal));
            Assert.Contains(key, RegionFractalParams.FromKeyValues(new Dictionary<string, string> { [key] = by.ToString() }, type, out _)!.ToKeyValues().Select(kv => kv.Key));   // by name too
            Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var o, out var err), err);
            var q = new FractalParameters();
            RegionFractalParams.FromKeyValues(o.Params, type, out var perr)!.ApplyTo(q);
            Assert.Null(perr);
            Same(p, q);
            if (type is FractalType.UserSystemBasins)
            {
                var saved = new FractalParameters();   // the user system library
                UserSystemEntry.Capture("t", type, p, null, null, null).ApplyTo(saved);
                Assert.Equal((p.UserSysColourBy, p.UserSysChannelScale), (saved.UserSysColourBy, saved.UserSysChannelScale));
            }
        }
    }

    private static void Same(FractalParameters a, FractalParameters b)
        => Assert.Equal((a.PhysicsColourBy, a.PhysicsChannelScale, a.HenonHeilesChannel, a.HenonHeilesChannelScale, a.UserSysColourBy, a.UserSysChannelScale),
                        (b.PhysicsColourBy, b.PhysicsChannelScale, b.HenonHeilesChannel, b.HenonHeilesChannelScale, b.UserSysColourBy, b.UserSysChannelScale));

    // ── The preset ────────────────────────────────────────────────────────────────────────────

    /// <summary>The Hénon–Heiles section at E = 1/8: nothing leaves, and the frame holds regular islands (MEGNO
    /// near or below 2, pale to blue) and a chaotic sea (amber to brown) of comparable size.</summary>
    [Fact]
    public void The_Megno_Preset_Shows_Islands_In_A_Chaotic_Sea()
    {
        const int w = 60, h = 40;
        var p = Region("Henon-Heiles - MEGNO Section", out var r);
        var c = new HenonHeilesCalculator(w, h) { ColorMap = new HsvPalette(), FractalParameters = p, CenterX = r.CenterX, CenterY = r.CenterY, Zoom = r.Zoom };
        c.Calculate(TestContext.Current.CancellationToken);
        int regular = 0, chaotic = 0, launches = 0;
        var scene = HenonHeilesScene.Build(p);
        Span<double> s = stackalloc double[4];
        for (int i = 0; i < w * h; i++)
        {
            var (x, y) = HenonHeilesCalculator.PlaneAt(i % w + 0.5, i / w + 0.5, w, h, r.CenterX, r.CenterY, r.Zoom);
            if (!scene.LaunchState(x, y, s)) continue;
            launches++;
            Assert.Equal(-1, c.ExitBuffer[i]);
            int red = (int)(c.ColorBuffer[i] >> 16 & 255), blue = (int)(c.ColorBuffer[i] & 255);
            if (red - blue > 60) chaotic++; else regular++;
        }
        Assert.True(launches > 300 && regular > launches / 4 && chaotic > launches / 4, $"{launches}: {regular} regular, {chaotic} chaotic");
    }
}
