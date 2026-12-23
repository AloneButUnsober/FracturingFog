// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;

using FracturingFog.Batch;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Cli;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Scattering;

using Xunit;

namespace FracturingFog.Server.Tests;

// #2262 — "hue = fate, brightness = channel" for every physics family, the final-angle channel and the
// Categorical themes' second drive. The black-hole path is pinned by a verbatim copy of its #1924
// formula, kept here from before the code moved; the other families are checked against the time, steps
// and final state of their own trace with the arithmetic written out in the test.
[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2262FateShadingTests
{
    // The #1924 formula, copied from BlackHoleShadowCalculator before #2262 moved it. Do not "simplify".
    private static uint Golden(int gate, int gateCount, double v, double windRadians, IBilliardColorMap? billiard, uint undecided)
    {
        if (gate < 0) return undecided | 0xFF000000u;
        double t = double.IsFinite(v) ? v / 24.0 : 0.0;
        double frac = t - Math.Floor(t);
        float bright = (float)(0.3 + 0.7 * (1.0 - Math.Abs(2.0 * frac - 1.0)));
        if (billiard != null)
        {
            int halfTurns = (int)Math.Clamp(Math.Floor(windRadians / Math.PI), 0, 32);
            return unchecked((uint)billiard.MapBilliard(gate, gateCount, halfTurns, 32, Math.Clamp((float)frac, 0f, 1f))) | 0xFF000000u;
        }
        return Shaded(gate, bright);
    }

    private static readonly int[] Okabe = { 0xE69F00, 0x56B4E9, 0x009E73, 0xF0E442, 0x0072B2, 0xD55E00, 0xCC79A7 };

    private static uint Shaded(int gate, float k) => Dim(Okabe[gate % 7], k);

    private static uint Dim(int c, float k)
        => 0xFF000000u | (uint)(byte)(((c >> 16) & 255) * k) << 16 | (uint)(byte)(((c >> 8) & 255) * k) << 8 | (byte)((c & 255) * k);

    [Theory]
    [InlineData(BlackHoleChannel.Winding, 1.0)]
    [InlineData(BlackHoleChannel.Delay, 1.0)]
    [InlineData(BlackHoleChannel.Steps, 0.4)]
    [InlineData(BlackHoleChannel.ClosestApproach, 2.5)]
    [InlineData(BlackHoleChannel.Deflection, 1.0)]
    public void The_Black_Hole_Shading_Is_Bit_For_Bit_What_It_Was(BlackHoleChannel channel, double scale)
    {
        const int w = 30, h = 18;
        var p = new FractalParameters { BlackHoleChannel = channel, BlackHoleShadeFates = true, BlackHoleChannelScale = scale };
        foreach (IColorMap map in new IColorMap[] { new HsvPalette(), new BilliardBounceCyclicMap(), new BilliardGatesShadedMap(), new BilliardPathLengthMap() })
        {
            var c = new BlackHoleShadowCalculator(w, h) { ColorMap = map, FractalParameters = p, Zoom = 0.14 };
            c.Calculate(TestContext.Current.CancellationToken);
            var scene = BlackHoleShadowCalculator.Scene.Build(p, 0.14, BlackHoleShadowCalculator.PixelPitch(w, h, 0.14));
            Span<double> s = stackalloc double[6];
            var fates = new HashSet<int>();
            for (int i = 0; i < w * h; i++)
            {
                var (x, y) = BlackHoleShadowCalculator.PlaneAt(i % w + 0.5, i / w + 0.5, w, h, 0, 0, 0.14);
                var (o, sys) = scene.Trace(x, y, s, true);
                int gate = o.Fate == ScatterFate.Captured ? o.Body : o.Fate == ScatterFate.Escaped ? scene.EscapedGate : -1;
                fates.Add(gate);
                double v = scene.ChannelValue(channel, o, sys, s) * (24.0 * scale);
                Assert.Equal(Golden(gate, scene.Holes.Length + 1, v, sys.Wind[scene.ReferenceHole(o, sys)], map as IBilliardColorMap, map.InSetColor), c.ColorBuffer[i]);
            }
            Assert.True(fates.Count >= 3);
        }
    }

    // ── The other families: a one-pixel frame is one launch, at the centre ─────────────────────

    private static uint One(IFractalCalculator c, double x, double y, FractalParameters p, IColorMap map)
    {
        c.ColorMap = map; ((dynamic)c).FractalParameters = p; c.CenterX = x; c.CenterY = -y;   // the view's y points down
        c.Calculate(TestContext.Current.CancellationToken);
        return c.ColorBuffer[0];
    }

    /// <summary>A palette whose colour is the smooth value itself (24 bits over 0..1000).</summary>
    private sealed class Raw : IColorMap
    {
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; } = 1000;
        public int Map(float smooth, float distance, int iterations) => (int)Math.Round(smooth / 1000.0 * 0xFFFFFF);
    }

    /// <summary>A categorical theme that reports what it was handed: fate, bounces, path.</summary>
    private sealed class Seen : IBilliardColorMap
    {
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; } = 1000;
        public int Map(float smooth, float distance, int iterations) => 0;
        public int MapBilliard(int gate, int gates, int bounces, int max, float path) => (gate + 1) << 16 | bounces << 8 | (int)(path * 255);
    }

    private static double Frac(double v) => v - Math.Floor(v);

    /// <summary>The expected colours of one launch in every shared colouring, written out from its trace.</summary>
    private static void Check(Func<IFractalCalculator> make, double x, double y, int fate, double time, int steps, double angle, Action<FractalParameters>? set = null)
    {
        foreach (var (by, scale) in new[] { (PhysicsColourBy.Time, 1.0), (PhysicsColourBy.Time, 0.3), (PhysicsColourBy.Steps, 0.5), (PhysicsColourBy.FinalAngle, 1.0), (PhysicsColourBy.FinalAngle, 2.6) })
        {
            var p = new FractalParameters { PhysicsColourBy = by, PhysicsChannelScale = scale };
            set?.Invoke(p);
            double raw = by == PhysicsColourBy.Time ? Math.Log(1 + time) : by == PhysicsColourBy.Steps ? Math.Log(1 + steps) : Frac(angle / (2 * Math.PI));
            double k = by == PhysicsColourBy.FinalAngle ? Math.Max(1, Math.Round(scale)) : scale;
            IFractalCalculator c = make();
            ((dynamic)c).MaxIterations = 1000;
            uint flat = One(c, x, y, p, new Raw()) & 0xFFFFFF;
            if (by == PhysicsColourBy.FinalAngle) Assert.Equal(PhaseWheelBlueAmberMap.ColorAt(raw * k) & 0xFFFFFF, flat);
            else if (fate < 0) Assert.Equal(((IColorMap)new Raw()).InSetColor & 0xFFFFFF, flat);
            else Assert.Equal((float)(raw * 24 * k % 999), flat / (double)0xFFFFFF * 1000, 1e-3);

            p.PhysicsShadeFates = true;
            double f = Frac(raw * k);
            float bright = (float)(0.3 + 0.7 * (1 - Math.Abs(2 * f - 1)));
            uint shaded = One(c, x, y, p, new Raw());
            if (fate < 0) { Assert.Equal(((IColorMap)new Raw()).InSetColor & 0xFFFFFF, shaded & 0xFFFFFF); continue; }
            Near(Shaded(fate, bright), shaded);
            uint seen = One(c, x, y, p, new Seen()) & 0xFFFFFF;
            Assert.Equal((uint)(fate + 1), seen >> 16);
            Assert.Equal((uint)Math.Min(64, Math.Floor(4 * raw * k)), seen >> 8 & 255);
        }
        var plain = new FractalParameters();
        set?.Invoke(plain);
        var on = new FractalParameters { PhysicsShadeFates = true, PhysicsChannelScale = 3 };   // no channel: no effect
        set?.Invoke(on);
        Assert.Equal(One(make(), x, y, plain, new HsvPalette()), One(make(), x, y, on, new HsvPalette()));
    }

    private static void Near(uint a, uint b)
    {
        for (int s = 0; s < 24; s += 8) Assert.InRange((int)(a >> s & 255) - (int)(b >> s & 255), -1, 1);
    }

    [Fact]
    public void Every_Family_Draws_Time_Steps_And_Its_Angle_And_Stripes_Its_Fates()
    {
        var p = new FractalParameters();
        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
        foreach (var (x, y) in new[] { (0.1, 0.2), (-0.3, 0.15) })
        {
            var up = UserPotentialScene.Build(p).Trace(x, y, s);
            Check(() => new UserPotentialCalculator(1, 1), x, y, up.Gate, up.Time, up.Steps, Math.Atan2(s[1], s[0]));
            var uh = UserHamiltonianScene.Build(p).Trace(x, y, s);
            Check(() => new UserHamiltonianCalculator(1, 1), x, y, uh.Gate, uh.Time, uh.Steps, s[1], q => q.PhysicsAngleState = 1);
        }
        foreach (var (x, y) in new[] { (0.4, 0.5), (-1.3, 0.4) })
        {
            var t = ThreeBodyScene.Build(p).Trace(x, y, s);
            Check(() => new ThreeBodyCalculator(1, 1), x, y, t.Gate, t.Time, t.Steps, Math.Atan2(s[1], s[0]));
        }
        var sb = SpinningBinaryScene.Build(p).Trace(1.0, 0.7, s);
        Check(() => new SpinningBinaryCalculator(1, 1), 1.0, 0.7, sb.Gate, sb.Time, sb.Steps, s[12]);
        var mx = MixmasterScene.Build(p).Trace(1.5, 0.8, s);
        Check(() => new MixmasterCalculator(1, 1), 1.5, 0.8, mx.Gate, mx.Time, mx.Steps,
              Math.Atan2((s[1] - s[2]) / Math.Sqrt(3), (s[1] + s[2] - 2 * s[0]) / 3));

        var pm = Region(FractalType.MagnetisedBlackHole, _ => true, out var rm);
        int seen = 0;
        for (int k = 0; k < 400 && seen < 3; k += 7)
        {
            var (x, y) = MagnetisedBlackHoleCalculator.PlaneAt(k % 20 + 0.5, k / 20 + 0.5, 20, 20, rm.CenterX, rm.CenterY, rm.Zoom);
            var o = MagnetisedBhScene.Build(pm).Trace(x, y, s);
            if (!o.Valid || o.Steps == 0) continue;
            Check(() => new MagnetisedBlackHoleCalculator(1, 1), x, y, o.Gate, o.Time, o.Steps, s[1], q => rm.Params!.ApplyTo(q));
            seen++;
        }
        Assert.Equal(3, seen);
    }

    private static FractalParameters Region(FractalType type, Func<FractalRegion, bool> which, out FractalRegion region)
    {
        region = FractalRegionLibrary.Instance.BuiltIns.First(r => r.FractalType == type && which(r));
        var p = new FractalParameters();
        region.Params!.ApplyTo(p);
        return p;
    }

    [Fact]
    public void Henon_Heiles_Stripes_Its_Exits_And_Draws_The_Final_Direction()
    {
        Span<double> s = stackalloc double[4];
        var p = new FractalParameters();
        var o = HenonHeilesScene.Build(p).Trace(0.1, 0.2, s);
        Assert.True(o.Exit >= 0);
        p.HenonHeilesChannel = HenonHeilesChannel.FinalAngle;
        Assert.Equal(PhaseWheelBlueAmberMap.ColorAt(Frac(Math.Atan2(s[1], s[0]) / (2 * Math.PI))), One(new HenonHeilesCalculator(1, 1), 0.1, 0.2, p, new HsvPalette()));
        p.PhysicsShadeFates = true;
        foreach (var (channel, raw) in new[] { (HenonHeilesChannel.EscapeTime, Math.Log(1 + o.Time)), (HenonHeilesChannel.TurningPoints, o.Turns / 4.0) })
        {
            p.HenonHeilesChannel = channel; p.HenonHeilesChannelScale = 0.7;
            Near(Shaded(o.Exit, (float)(0.3 + 0.7 * (1 - Math.Abs(2 * Frac(raw * 0.7) - 1)))), One(new HenonHeilesCalculator(1, 1), 0.1, 0.2, p, new HsvPalette()));
        }
    }

    // ── User systems ──────────────────────────────────────────────────────────────────────────

    private const string Pendulum =
        "state omega theta\nparam g = 0.2 [0, 1]\nomega' = -g*omega - sin(theta)\ntheta' = omega\nlaunch theta omega\n" +
        "energy = omega^2/2 - cos(theta)\nexit if theta > 4\nexit if theta < -4";

    private static UserSystemCalculator Frame(IColorMap map, Action<FractalParameters> set, int w = 40, int h = 26)
    {
        var p = new FractalParameters { UserSysText = Pendulum, UserSysMaxTime = 12, UserSysP0 = 0.2 };
        set(p);
        var c = new UserSystemCalculator(w, h) { ColorMap = map, FractalParameters = p, CenterX = 0.3, CenterY = 0.2, Zoom = 0.4 };
        c.Calculate(TestContext.Current.CancellationToken);
        Assert.Null(c.LastError);
        return c;
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.5)]
    public void Bounce_Cyclic_On_A_User_System_Shows_Bands_Of_The_Time_To_Fate(double scale)
    {
        var map = new BilliardBounceCyclicMap();
        var c = Frame(map, p => p.UserSysChannelScale = scale);
        var bands = new HashSet<int>();
        for (int i = 0; i < c.ColorBuffer.Length; i++)
        {
            Assert.True(c.GateBuffer[i] >= -1);
            double u = 4 * c.SmoothBuffer[i] * scale;   // SmoothBuffer = ln(1 + time to fate)
            if (Math.Abs(u - Math.Round(u)) < 1e-5) continue;
            int band = Math.Min(64, (int)Math.Floor(u));
            Assert.Equal(unchecked((uint)map.MapBilliard(c.GateBuffer[i], 2, band, 64, 0.5f)) | 0xFF000000u, c.ColorBuffer[i]);
            if (c.GateBuffer[i] >= 0) bands.Add(band);
        }
        Assert.True(bands.Count >= 4, $"{bands.Count} bands");
    }

    [Fact]
    public void The_Final_Angle_Of_A_Pendulum_Is_Wrapped_Onto_The_Phase_Wheel()
    {
        var wheel = Frame(new HsvPalette(), p => { p.UserSysColourBy = UserSystemColourBy.FinalAngle; p.PhysicsAngleState = 1; });
        var state = InterpretedColorMap.TryCreate("return rgb(fract(s1 / tau), fract(s0 / tau), 0);", null, out _)!;
        var raw = Frame(state, _ => { });   // the turn of theta in red, 8 bits
        int noFate = 0;
        for (int i = 0; i < raw.ColorBuffer.Length; i++)
        {
            double turn = (raw.ColorBuffer[i] >> 16 & 255) / 255.0;
            double best = Enumerable.Range(-6, 13).Min(d => Dist(PhaseWheelBlueAmberMap.ColorAt(turn + d / 1530.0), wheel.ColorBuffer[i]));
            Assert.True(best <= 3, $"pixel {i}: {best}");
            if (wheel.GateBuffer[i] < 0) noFate++;
        }
        Assert.InRange(noFate, 50, raw.ColorBuffer.Length - 50);   // launches with no fate are coloured too
        // The angle state past the last variable: no angle, the no-fate colour.
        var none = Frame(new HsvPalette(), p => { p.UserSysColourBy = UserSystemColourBy.FinalAngle; p.PhysicsAngleState = 5; });
        Assert.All(none.ColorBuffer, c => Assert.Equal(UserSystemFatePalette.NoFate | 0xFF000000u, c));
    }

    private static double Dist(uint a, uint b)
        => Math.Max(Math.Abs((int)(a >> 16 & 255) - (int)(b >> 16 & 255)), Math.Max(Math.Abs((int)(a >> 8 & 255) - (int)(b >> 8 & 255)), Math.Abs((int)(a & 255) - (int)(b & 255))));

    [Fact]
    public void User_System_Stripes_Keep_The_Users_Fate_Colours()
    {
        var c = Frame(new HsvPalette(), p => { p.UserSysColourBy = UserSystemColourBy.TimeToFate; p.PhysicsShadeFates = true; p.UserSysFateColors = "#4080C0,#E0A020"; p.UserSysNoFateColor = "#123456"; });
        for (int i = 0; i < c.ColorBuffer.Length; i++)
        {
            if (c.GateBuffer[i] < 0) { Assert.Equal(0xFF123456u, c.ColorBuffer[i]); continue; }
            float bright = (float)(0.3 + 0.7 * (1 - Math.Abs(2 * Frac(c.SmoothBuffer[i]) - 1)));
            Near(Dim(c.GateBuffer[i] == 0 ? 0x4080C0 : 0xE0A020, bright), c.ColorBuffer[i]);
        }
    }

    // ── The keys ──────────────────────────────────────────────────────────────────────────────

    public static TheoryData<FractalType> Families => new()
    {
        FractalType.ThreeBodyBasins, FractalType.SpinningBinaryBasins, FractalType.MixmasterBasins, FractalType.MagnetisedBlackHole,
        FractalType.BlackHoleRingOrbits, FractalType.UserPotentialBasins, FractalType.UserHamiltonianBasins,
        FractalType.HenonHeilesBasins, FractalType.UserSystemBasins, FractalType.UserSystemVolume,
    };

    [Theory]
    [MemberData(nameof(Families))]
    public void The_Keys_Round_Trip_Through_Save_Load_And_The_Command_Line(FractalType type)
    {
        bool channel = PhysicsColouringCapabilities.UsesColourBy(type), angle = PhysicsColouringCapabilities.UsesAngleState(type);
        var p = new FractalParameters { PhysicsShadeFates = true };
        if (channel) { p.PhysicsColourBy = PhysicsColourBy.FinalAngle; p.PhysicsChannelScale = 2.5; }
        if (angle) p.PhysicsAngleState = 3;
        if (type == FractalType.HenonHeilesBasins) p.HenonHeilesChannel = HenonHeilesChannel.FinalAngle;
        if (type == FractalType.UserSystemBasins) p.UserSysColourBy = UserSystemColourBy.FinalAngle;
        var snap = RegionFractalParams.Snapshot(type, p)!;

        var json = System.Text.Json.JsonSerializer.Deserialize<RegionFractalParams>(System.Text.Json.JsonSerializer.Serialize(snap))!;
        var loaded = new FractalParameters();
        json.ApplyTo(loaded);
        Same(p, loaded);

        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { Fractal = type, Parameters = p, FamilyParams = snap.ToKeyValues() });
        Assert.DoesNotContain(report.Gaps, g => g.Contains("Physics", StringComparison.Ordinal));
        Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var o, out var err), err);
        var q = new FractalParameters();
        RegionFractalParams.FromKeyValues(o.Params, type, out var perr)!.ApplyTo(q);
        Assert.Null(perr);
        Same(p, q);
        Same(p, p.Clone());

        if (type is FractalType.UserSystemBasins or FractalType.UserSystemVolume)
        {
            var saved = new FractalParameters();   // the user system library keeps them too
            UserSystemEntry.Capture("t", type, p, null, null, null).ApplyTo(saved);
            Assert.Equal((p.PhysicsShadeFates, p.PhysicsAngleState), (saved.PhysicsShadeFates, saved.PhysicsAngleState));
        }

        // At the defaults nothing is written, and recalling such a region clears what was live.
        Assert.DoesNotContain(RegionFractalParams.Snapshot(type, new FractalParameters())!.ToKeyValues(), kv => kv.Key.StartsWith("Physics", StringComparison.Ordinal));
        RegionFractalParams.ResetFamilyToDefaults(type, q);
        Same(new FractalParameters(), q);
    }

    private static void Same(FractalParameters a, FractalParameters b)
        => Assert.Equal((a.PhysicsColourBy, a.PhysicsShadeFates, a.PhysicsChannelScale, a.PhysicsAngleState, a.HenonHeilesChannel, a.UserSysColourBy),
                        (b.PhysicsColourBy, b.PhysicsShadeFates, b.PhysicsChannelScale, b.PhysicsAngleState, b.HenonHeilesChannel, b.UserSysColourBy));

    [Fact]
    public void The_Panel_Shows_The_Rows_Per_Type_And_Writes_The_Keys()
    {
        var p = new FractalParameters();
        FracturingFog.UI.Avalonia.ViewModels.FractalParamsViewModel Vm(FractalType t) => new(t, p);
        foreach (var t in Enum.GetValues<FractalType>())
            if (t != FractalType.BlackHoleRingOrbits) Assert.Equal(PhysicsColouringCapabilities.UsesColourBy(t), Vm(t).PhColourRows);
        var ring = Vm(FractalType.BlackHoleRingOrbits);
        ring.BhRingView = BlackHoleRingView.Section;
        Assert.False(ring.PhColourRows);
        ring.BhRingView = BlackHoleRingView.Fates;
        Assert.True(ring.PhColourRows);

        var uh = Vm(FractalType.UserHamiltonianBasins);
        Assert.True(uh.BasViewTab && !uh.PhUsesChannel && !uh.PhPicksAngle);
        uh.UserHamDimension = 3;
        uh.PhysicsColourBy = PhysicsColourBy.FinalAngle;
        uh.PhysicsShadeFates = true;
        uh.PhysicsChannelScale = 1000;
        uh.PhysicsAngleState = 4;
        Assert.True(uh.PhUsesChannel && uh.PhPicksAngle);
        Assert.Equal(new[] { "x", "y", "z", "px", "py", "pz" }, uh.PhysicsAngleNames);
        uh.PhysicsAngleState = -1;   // a picker whose list was swapped: ignored
        Assert.Equal((PhysicsColourBy.FinalAngle, true, 100.0, 4), (p.PhysicsColourBy, p.PhysicsShadeFates, p.PhysicsChannelScale, p.PhysicsAngleState));

        p.UserSysText = Pendulum;
        p.PhysicsAngleState = 1;
        var us = Vm(FractalType.UserSystemBasins);
        Assert.Equal(new[] { "omega", "theta" }, us.PhysicsAngleNames);
        Assert.False(us.UserSysPicksAngle);
        us.UserSysColourBy = UserSystemColourBy.FinalAngle;
        Assert.True(us.UserSysPicksAngle && us.UserSysColourIsChannel);
        Assert.Equal("theta", us.PhysicsAngleNames[us.PhysicsAngleState]);
    }
}
