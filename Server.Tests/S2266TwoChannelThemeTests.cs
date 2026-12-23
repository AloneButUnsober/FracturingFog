// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2266 (epic #2159 C6) — the Bivariate theme kind. Oracles: Dual Orbit's own bivariate frames (the new
// kind must reproduce them from the same channels, with test-side ranks), a KS check that equalised
// channels are uniform, colour-difference between palette corners under simulated colour-vision
// deficiency with the simulation and CIELAB written here, and the batch / server round trips.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;

using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Hosting;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2266TwoChannelThemeTests
{
    private const int W = 200, H = 150;

    private static List<ColorStopData> Stops() => new()
    {
        new() { Position = 0f, R = 0x00, G = 0x72, B = 0xB2 },
        new() { Position = 1f, R = 0xE6, G = 0x9F, B = 0x00 },
    };

    private static ColorThemeData Data(Action<ColorThemeData>? set = null)
    {
        var d = new ColorThemeData { Name = "Two", Kind = ColorThemeKind.Bivariate, Stops = Stops() };
        set?.Invoke(d);
        return d;
    }

    private static DataDrivenBivariate Theme(Action<ColorThemeData>? set = null) => (DataDrivenBivariate)DataDrivenColorThemes.Create(Data(set))!;

    private static MandelbrotCalculator Render(IColorMap map, double cx = -0.6, double cy = 0, double zoom = 1, int maxIter = 400)
    {
        var c = new MandelbrotCalculator(W, H) { CenterX = cx, CenterY = cy, Zoom = zoom, MaxIterations = maxIter, ColorMap = map };
        c.Calculate(CancellationToken.None);
        return c;
    }

    // ── golden: Dual Orbit ───────────────────────────────────────────────────

    // Dual Orbit publishes the coordinates it coloured with. The new kind, given the same coordinates (and for
    // the plain mode the same scale), must give the same pixels.
    [Theory]
    [InlineData(DualOrbitColorMode.Bivariate2D, DualOrbitPalette2D.BlueAmberSquare)]
    [InlineData(DualOrbitColorMode.Bivariate2D, DualOrbitPalette2D.ThemeByLightness)]
    [InlineData(DualOrbitColorMode.JointEqualised, DualOrbitPalette2D.BlueAmberSquare)]
    [InlineData(DualOrbitColorMode.JointEqualised, DualOrbitPalette2D.ThemeByLightness)]
    public void ReproducesDualOrbit(DualOrbitColorMode mode, DualOrbitPalette2D palette)
    {
        var gradient = DataDrivenColorThemes.Create(new ColorThemeData { Name = "g", Kind = ColorThemeKind.Gradient, Stops = Stops() })!;
        var dual = new DualOrbitEscapeCalculator(W, H)
        {
            CenterX = -0.5, Zoom = 1, MaxIterations = 300, ColorMap = gradient,
            FractalParameters = new FractalParameters { DualOrbitColorMode = mode, DualOrbitPalette2D = palette, DualOrbitBivariateScale = 9 },
        };
        dual.Calculate();
        var two = Theme(d => d.TwoChannelPalette = palette == DualOrbitPalette2D.BlueAmberSquare
            ? TwoChannelPaletteMode.Corners : TwoChannelPaletteMode.GradientByLightness);
        two.MaxIterations = 300;
        int n = 0;
        for (int i = 0; i < W * H; i++)
        {
            if (float.IsNaN(dual.BivariateU[i])) continue;
            Assert.Equal(dual.ColorBuffer[i], two.ColourAt(dual.BivariateU[i], dual.BivariateV[i]));
            n++;
        }
        Assert.True(n > W * H / 2);
    }

    // The channel transforms themselves, against Dual Orbit's coordinates: rebuild its two smooth counts by
    // rendering them through a Field-free route is not possible, so take the inverse of n / (n + k), feed
    // the counts to the shared frame pass and compare with its equalised render.
    [Fact]
    public void FrameEqualisation_MatchesDualOrbitsJointEqualised()
    {
        DualOrbitEscapeCalculator Dual(DualOrbitColorMode m)
        {
            var c = new DualOrbitEscapeCalculator(W, H)
            {
                CenterX = -0.5, Zoom = 1, MaxIterations = 300, ColorMap = new HsvPalette(),
                FractalParameters = new FractalParameters { DualOrbitColorMode = m, DualOrbitBivariateScale = 6 },
            };
            c.Calculate();
            return c;
        }
        var plain = Dual(DualOrbitColorMode.Bivariate2D);
        var joint = Dual(DualOrbitColorMode.JointEqualised);
        // Only the pixels where both orbits escape have two values; Dual Orbit ranks each channel over all of
        // its own escaped pixels, so do the same: rank here, colour through the theme.
        float[] u = plain.BivariateU, v = plain.BivariateV;
        double[] us = u.Where(x => !float.IsNaN(x) && x < 1f).Select(x => (double)x).OrderBy(x => x).ToArray();
        double[] vs = v.Where(x => !float.IsNaN(x) && x < 1f).Select(x => (double)x).OrderBy(x => x).ToArray();
        static double MidRank(double[] s, double x)
        {
            int lo = Array.FindIndex(s, y => y >= x), hi = Array.FindIndex(s, y => y > x);
            return 0.5 * (lo + (hi < 0 ? s.Length : hi)) / s.Length;
        }
        var two = Theme();
        int seen = 0;
        for (int i = 0; i < u.Length; i += 37)
        {
            if (float.IsNaN(u[i]) || u[i] >= 1f || v[i] >= 1f) continue;
            uint want = joint.ColorBuffer[i], got = two.ColourAt(MidRank(us, u[i]), MidRank(vs, v[i]));
            // float(n / (n + k)) can merge two neighbouring counts: a rank step of 1 / N, below a colour step.
            for (int sh = 0; sh < 24; sh += 8)
                Assert.InRange((int)((got >> sh) & 0xFF) - (int)((want >> sh) & 0xFF), -1, 1);
            seen++;
        }
        Assert.True(seen > 200, $"{seen}");
    }

    // ── escape-time channels ─────────────────────────────────────────────────

    [Fact]
    public void PlainMapping_IsSaturatedIterationsAndPixelDistance()
    {
        var map = Theme(d => { d.TwoChannelScaleA = 12; d.TwoChannelScaleB = 4; });
        var c = Render(map);
        double pitch = 3.5 / Math.Max(W, H);
        int checkedPixels = 0;
        for (int i = 0; i < W * H; i++)
        {
            if (c.IterationBuffer[i] >= 400) { Assert.Equal(0xFF000000u, c.ColorBuffer[i]); continue; }
            double n = Math.Max(0, c.SmoothBuffer[i]), d = c.DistanceBuffer[i] / pitch;
            Assert.Equal(map.ColourAt(n / (n + 12), d / (d + 4)), c.ColorBuffer[i]);
            checkedPixels++;
        }
        Assert.True(checkedPixels > 10000);
    }

    // Kolmogorov-Smirnov distance of each channel's coordinate from uniform. The palette is replaced by one
    // whose colour gives the coordinate back: u in red, v in blue.
    private sealed class Probe : ITwoChannelColorMap, IOutcomeColorMap
    {
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; }
        public bool Equalise => true;
        public bool SecondIsTrap => false;
        public int Map(float s, float d, int it) => 0;
        public uint ColourAt(double u, double v) => 0xFF000000u | ((uint)(u * 4095.99) << 12) | (uint)(v * 4095.99);
        public bool OutcomeChannels(in OutcomeSample s, out double a, out double b) { a = s.Fate; b = s.TimeNorm; return s.Fate >= 0; }
        public OutcomeInputs Needs => OutcomeInputs.Fate;
        public int MapOutcome(in OutcomeSample s) => 0;
    }

    private static (double U, double V) Ks(IEnumerable<uint> colours)
    {
        var u = new List<double>(); var v = new List<double>();
        foreach (uint c in colours) { u.Add(((c >> 12) & 0xFFF) / 4095.0); v.Add((c & 0xFFF) / 4095.0); }
        static double D(List<double> x)
        {
            x.Sort();
            double worst = 0;
            for (int i = 0; i < x.Count; i++) worst = Math.Max(worst, Math.Max(Math.Abs(x[i] - i / (double)x.Count), Math.Abs((i + 1) / (double)x.Count - x[i])));
            return worst;
        }
        return (D(u), D(v));
    }

    [Theory]
    [InlineData(-0.7453, 0.1127, 60.0)]
    [InlineData(-1.7685, 0.0012, 400.0)]
    public void Equalised_MarginalsAreUniform(double cx, double cy, double zoom)
    {
        var c = Render(new Probe(), cx, cy, zoom, 1200);
        var (u, v) = Ks(Enumerable.Range(0, W * H).Where(i => c.IterationBuffer[i] < 1200).Select(i => c.ColorBuffer[i]));
        Assert.True(u < 0.02 && v < 0.02, $"KS {u:F4} {v:F4}");
        // Not a property the plain mapping has on this view.
        var plain = Enumerable.Range(0, W * H).Where(i => c.IterationBuffer[i] < 1200).Select(i => c.SmoothBuffer[i] / (c.SmoothBuffer[i] + 6.0)).OrderBy(x => x).ToArray();
        Assert.True(plain.Select((x, i) => Math.Abs(x - i / (double)plain.Length)).Max() > 0.2);
    }

    // The contrast slider and the cheap recolour redraw the frame from its buffers: with equal ranks the
    // picture must not change.
    [Fact]
    public void Equalised_SurvivesRecolourAndAdaptiveContrast()
    {
        var c = Render(Theme(d => d.TwoChannelEqualise = true), -0.7453, 0.1127, 60);
        var want = (uint[])c.ColorBuffer.Clone();
        c.ApplyBandDitherRecolor(0.0);
        Assert.Equal(want, c.ColorBuffer);
        c.ApplyHistogramEqualization(0.8);
        Assert.Equal(want, c.ColorBuffer);
        Assert.NotEqual(want, Render(Theme(), -0.7453, 0.1127, 60).ColorBuffer);
    }

    [Fact]
    public void TrapPair_ReadsTheOrbitTrap()
    {
        var map = Theme(d => { d.TwoChannelEscape = TwoChannelEscapePair.IterationsTrap; d.TrapShape = OrbitTrapShape.Circle; d.TwoChannelScaleB = 20; });
        Assert.IsAssignableFrom<IOrbitAwareColorMap>(map);
        Assert.False(Theme() is IOrbitAwareColorMap);
        var c = Render(map);
        var trap = Render(DataDrivenColorThemes.Create(new ColorThemeData { Name = "t", Kind = ColorThemeKind.OrbitTrap, TrapShape = OrbitTrapShape.Circle, Stops = Stops() })!);
        Assert.Equal(trap.TrapBuffer, c.TrapBuffer);
        for (int i = 0; i < W * H; i += 7)
        {
            if (c.IterationBuffer[i] >= 400) continue;
            double n = Math.Max(0, c.SmoothBuffer[i]), t = c.TrapBuffer[i] * 100.0;
            Assert.Equal(map.ColourAt(n / (n + 6), t / (t + 20)), c.ColorBuffer[i]);
        }
        var eq = Render(Theme(d => { d.TwoChannelEscape = TwoChannelEscapePair.IterationsTrap; d.TwoChannelEqualise = true; }));
        Assert.True(eq.ColorBuffer.Distinct().Count() > 1000);
    }

    [Theory]
    [InlineData(FractalType.Julia)]
    [InlineData(FractalType.TranscendentalJulia)]
    public void OtherEscapeFamilies_Equalise(FractalType type)
    {
        IFractalCalculator c = type == FractalType.Julia
            ? new EscapeTimeCalculator(W, H) { FractalType = FractalType.Julia, Zoom = 1, MaxIterations = 300, ColorMap = new Probe() }
            : new TranscendentalJuliaCalculator(W, H) { Zoom = 1, MaxIterations = 300, ColorMap = new Probe() };
        c.Calculate(CancellationToken.None);
        int[] it = c is EscapeTimeCalculator e ? e.IterationBuffer : ((TranscendentalJuliaCalculator)c).IterationBuffer;
        float[] dist = c is EscapeTimeCalculator e2 ? e2.DistanceBuffer : ((TranscendentalJuliaCalculator)c).DistanceBuffer;
        var used = Enumerable.Range(0, W * H).Where(i => it[i] < 300).ToArray();
        Assert.True(used.Length > 1000, $"{used.Length}");
        // Ranks keep the order of the channel (ties share one).
        var byV = used.OrderBy(i => dist[i]).Select(i => (int)(c.ColorBuffer[i] & 0xFFF)).ToArray();
        for (int k = 1; k < byV.Length; k++) Assert.True(byV[k] >= byV[k - 1]);
        Assert.True(byV[0] < 200 && byV[^1] > 3900, $"{byV[0]} {byV[^1]}");
    }

    // ── physics channels ─────────────────────────────────────────────────────

    private static OutcomeSample Sample(int fate, double t, double? angle = null, double? drift = null) => new()
    {
        Fate = fate, FateCount = 3, TimeNorm = t, HasAngle = angle != null, Angle = angle ?? 0, HasEnergy = drift != null, EnergyDrift = drift ?? 0,
    };

    [Fact]
    public void PhysicsPairs_ReadTheirChannels()
    {
        var fate = Theme();
        Assert.True(fate.OutcomeChannels(Sample(1, 0.25), out double a, out double b));
        Assert.Equal((0.5, 0.25), (a, b));
        Assert.False(fate.OutcomeChannels(Sample(-1, 0.25), out _, out _));
        Assert.Equal(unchecked((int)0xFF000000u), fate.MapOutcome(Sample(-1, 0.25)));

        var angle = Theme(d => d.TwoChannelPhysics = TwoChannelPhysicsPair.AngleTime);
        Assert.True(angle.OutcomeChannels(Sample(-1, 0.5, Math.PI / 2), out a, out _));
        Assert.Equal(0.5, a, 12);
        angle.OutcomeChannels(Sample(0, 0.5, 1e-9), out double start, out _);
        angle.OutcomeChannels(Sample(0, 0.5, 2 * Math.PI - 1e-9), out double end, out _);
        Assert.Equal(start, end, 6);   // no seam after a turn
        angle.OutcomeChannels(Sample(2, 0.5), out a, out _);
        Assert.Equal(2.5 / 3, a, 12);  // no angle: the fate

        var energy = Theme(d => d.TwoChannelPhysics = TwoChannelPhysicsPair.AngleEnergy);
        energy.OutcomeChannels(Sample(0, 0.3, 1, 1e-8), out _, out b);
        Assert.Equal(0.5, b, 12);      // 8 of 16 decades
        energy.OutcomeChannels(Sample(0, 0.3, 1), out _, out b);
        Assert.Equal(0.3, b, 12);      // no energy: the time
        Assert.True((energy.Needs & OutcomeInputs.Drift) != 0 && (fate.Needs & OutcomeInputs.Drift) == 0);
    }

    public static IEnumerable<object[]> PhysicsTypes() => new[]
    {
        FractalType.HenonHeilesBasins, FractalType.ThreeBodyBasins, FractalType.SpinningBinaryBasins, FractalType.MixmasterBasins,
        FractalType.MagnetisedBlackHole, FractalType.UserPotentialBasins, FractalType.UserHamiltonianBasins, FractalType.UserSystemBasins,
        FractalType.BlackHoleShadow,
    }.Select(t => new object[] { t });

    // Every physics family, against the calculator's own fate and time buffers: each fate has one first coordinate,
    // increasing with the fate; the second one follows the time and is spread evenly; the plain theme draws a
    // different picture; adaptive AA and tiles stay off.
    [Theory]
    [MemberData(nameof(PhysicsTypes))]
    public void PhysicsFamilies_EqualiseTheFrame(FractalType type)
    {
        uint[] Draw(IColorMap map, out IFractalCalculator calc)
        {
            var req = new PosterRequest
            {
                FractalType = type, Width = 48, Height = 36, Zoom = type == FractalType.BlackHoleShadow ? 0.3 : 1, MaxIterations = 300,
                ColorMap = map, FractalParameters = new FractalParameters(), Quality = QualityPreset.FromName("Normal"),
            };
            calc = (IFractalCalculator)PosterRenderer.BuildCaptureCalculator(req, 48, 36)!;
            calc.ColorMap = map; calc.MaxIterations = 300; calc.Zoom = req.Zoom;
            if (type == FractalType.MagnetisedBlackHole)
                (calc.CenterX, calc.Zoom) = (MagnetisedBlackHoleCalculator.DefaultCenterX, MagnetisedBlackHoleCalculator.DefaultZoom);
            calc.Calculate(CancellationToken.None);
            return calc.ColorBuffer;
        }
        var eq = Draw(Theme(d => d.TwoChannelEqualise = true), out var calc);
        var plain = Draw(Theme(), out _);
        Assert.NotEqual(plain, eq);

        var probe = Draw(new Probe(), out var pc);
        T Buffer<T>(params string[] names) => (T)names.Select(n => pc.GetType().GetProperty(n)?.GetValue(pc)).First(b => b is T)!;
        var gate = Buffer<sbyte[]>("GateBuffer", "ExitBuffer", "FateBuffer");
        var time = Buffer<float[]>("SmoothBuffer");
        var used = Enumerable.Range(0, probe.Length).Where(i => gate[i] >= 0).ToArray();
        Assert.True(used.Length > 100, $"{used.Length} outcomes");
        var first = used.GroupBy(i => gate[i]).OrderBy(g => g.Key).Select(g => Assert.Single(g.Select(i => (probe[i] >> 12) & 0xFFF).Distinct())).ToArray();
        for (int k = 1; k < first.Length; k++) Assert.True(first[k] > first[k - 1]);
        // (The shadow's smooth value is 0 on captured rays, whatever their time.)
        // The buffer is the time in float: outcomes equal there may differ in double, so compare across ties only.
        int highest = -1;
        foreach (var tie in used.Where(i => type != FractalType.BlackHoleShadow || time[i] > 0).GroupBy(i => time[i]).OrderBy(g => g.Key))
        {
            int lo = tie.Min(i => (int)(probe[i] & 0xFFF)), hi = tie.Max(i => (int)(probe[i] & 0xFFF));
            Assert.True(lo >= highest, $"time {tie.Key}: {lo} after {highest}");
            highest = hi;
        }
        double mean = used.Average(i => (probe[i] & 0xFFF) / 4095.0);
        Assert.InRange(mean, 0.49, 0.51);   // mid-ranks average one half whatever the ties
        if (calc is FracturingFog.Rendering.IAdaptiveAaCalculator aa) Assert.False(aa.MaskExact);
        Assert.Equal(SubRectTiling.WholeFrameTheme, SubRectTiling.Refusal(new PosterRequest
            { FractalType = type, Width = 48, Height = 36, ColorMap = Theme(d => d.TwoChannelEqualise = true), FractalParameters = new FractalParameters() }, calc));
    }

    // ── colour-vision deficiency ─────────────────────────────────────────────

    // Machado, Oliveira & Fernandes 2009, severity 1.0, applied in linear RGB; CIE 1976 difference in CIELAB (D65).
    private static readonly double[][] Machado =
    {
        new[] { 1.0, 0, 0, 0, 1, 0, 0, 0, 1 },
        new[] { 0.152286, 1.052583, -0.204868, 0.114503, 0.786281, 0.099216, -0.003882, -0.048116, 1.051998 },
        new[] { 0.367322, 0.860646, -0.227968, 0.280085, 0.672501, 0.047413, -0.011820, 0.042940, 0.968881 },
        new[] { 1.255528, -0.076749, -0.178779, -0.078411, 0.930809, 0.147602, 0.004733, 0.691367, 0.303900 },
    };

    private static double[] Lab(uint c, double[] m)
    {
        static double Lin(uint v) { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        double r0 = Lin((c >> 16) & 0xFF), g0 = Lin((c >> 8) & 0xFF), b0 = Lin(c & 0xFF);
        double r = Math.Clamp(m[0] * r0 + m[1] * g0 + m[2] * b0, 0, 1), g = Math.Clamp(m[3] * r0 + m[4] * g0 + m[5] * b0, 0, 1), b = Math.Clamp(m[6] * r0 + m[7] * g0 + m[8] * b0, 0, 1);
        static double F(double t) => t > 216.0 / 24389 ? Math.Cbrt(t) : (24389.0 / 27 * t + 16) / 116;
        double x = F((0.4124564 * r + 0.3575761 * g + 0.1804375 * b) / 0.95047), y = F(0.2126729 * r + 0.7151522 * g + 0.0721750 * b),
               z = F((0.0193339 * r + 0.1191920 * g + 0.9503041 * b) / 1.08883);
        return new[] { 116 * y - 16, 500 * (x - y), 200 * (y - z) };
    }

    [Fact]
    public void BuiltInPalettes_KeepTheirCornersApart()
    {
        foreach (var map in ColorPalette.BuiltIns.OfType<DataDrivenBivariate>())
            foreach (var m in Machado)
            {
                var lab = new[] { (0.0, 0.0), (1, 0), (0, 1), (1, 1) }.Select(p => Lab(map.ColourAt(p.Item1, p.Item2), m)).ToArray();
                for (int i = 0; i < 4; i++)
                    for (int j = 0; j < i; j++)
                    {
                        double de = Math.Sqrt(lab[i].Zip(lab[j], (p, q) => (p - q) * (p - q)).Sum());
                        Assert.True(de >= 25, $"{map.DisplayName}: corners {j} and {i} are {de:F1} apart");
                    }
            }
    }

    // ── data, editor, batch, cluster ─────────────────────────────────────────

    private static ColorThemeData Full() => Data(d =>
    {
        d.TwoChannelPalette = TwoChannelPaletteMode.GradientByLightness; d.TwoChannelEscape = TwoChannelEscapePair.IterationsTrap;
        d.TwoChannelPhysics = TwoChannelPhysicsPair.AngleEnergy; d.TwoChannelEqualise = true; d.TwoChannelScaleA = 3; d.TwoChannelScaleB = 11;
        d.TrapShape = OrbitTrapShape.Hexagon; d.CornerLowLow = new InSetColorData { R = 1, G = 2, B = 3, A = 255 };
        d.CornerHighLow = new InSetColorData { R = 4, G = 5, B = 6, A = 255 }; d.CornerLowHigh = new InSetColorData { R = 7, G = 8, B = 9, A = 255 };
        d.CornerHighHigh = new InSetColorData { R = 10, G = 11, B = 12, A = 255 }; d.InSetColor = new InSetColorData { R = 40, G = 41, B = 42, A = 255 };
    });

    private static string Key(ColorThemeData d) => string.Join("|", d.Kind, d.TwoChannelPalette, d.TwoChannelEscape, d.TwoChannelPhysics,
        d.TwoChannelEqualise, d.TwoChannelScaleA, d.TwoChannelScaleB, d.TrapShape, d.CornerLowLow?.R, d.CornerHighLow?.R, d.CornerLowHigh?.R,
        d.CornerHighHigh?.R, d.InSetColor?.R, d.Stops.Count, d.Stops[0].B);

    [Fact]
    public void RoundTrips_DataMapDefJson()
    {
        var d = Full();
        string key = Key(d);
        Assert.Equal(key, Key(DataDrivenColorThemes.Export(DataDrivenColorThemes.Create(d)!)!));
        // Through the editor: data -> def -> view-model -> def -> data.
        var adapter = typeof(AvaloniaShellBootstrap).Assembly.GetType("FracturingFog.Hosting.ColorThemeDefAdapter")!;
        var def = (ColorThemeDef)adapter.GetMethod("ToDef", new[] { typeof(ColorThemeData) })!.Invoke(null, new object[] { d })!;
        var vm = new ColorThemeEditorViewModel(AnimationLifecycleTests.FakeService.Create(), null, null);
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        typeof(ColorThemeEditorViewModel).GetMethod("LoadDef", Hidden)!.Invoke(vm, new object[] { def });
        Assert.True(vm.IsBivariate && vm.ShowBivariate && vm.ShowTwoChannelTrap && !vm.ShowTwoChannelCorners);
        var built = typeof(ColorThemeEditorViewModel).GetMethod("BuildDef", Hidden)!.Invoke(vm, null)!;
        Assert.Equal(key, Key((ColorThemeData)adapter.GetMethod("ToData", new[] { typeof(ColorThemeDef) })!.Invoke(null, new[] { built })!));
        var opts = new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        Assert.Equal(key, Key(System.Text.Json.JsonSerializer.Deserialize<ColorThemeData>(System.Text.Json.JsonSerializer.Serialize(d, opts), opts)!));
        foreach (var map in ColorPalette.BuiltIns.OfType<DataDrivenBivariate>())
        {
            var again = (DataDrivenBivariate)DataDrivenColorThemes.Create(DataDrivenColorThemes.Export(map)!)!;
            Assert.Equal(map.ColourAt(0.3, 0.8), again.ColourAt(0.3, 0.8));
            Assert.Equal((map.Equalise, map.SecondIsTrap), (again.Equalise, again.SecondIsTrap));
        }
    }

    [Fact]
    public void BuiltIns_AreOfferedWhereTheyWork()
    {
        var maps = ColorPalette.BuiltIns.OfType<DataDrivenBivariate>().ToList();
        Assert.Equal(4, maps.Count);
        foreach (var m in maps)
        {
            Assert.True(ColorPalette.IsCompatible(m, FractalType.Mandelbrot));
            Assert.True(ColorPalette.IsCompatible(m, FractalType.HenonHeilesBasins));
            Assert.True(ColorPalette.IsCompatible(m, FractalType.UserSystemBasins));
            Assert.False(ColorPalette.IsCompatible(m, FractalType.LSystem));
            Assert.All(m.DisplayName, ch => Assert.True(ch < 128));
        }
    }

    // The theme travels by name: the Command builder's line, parsed back, renders the same pixels.
    [Fact]
    public void Batch_ThemeNameRendersTheSamePixels()
    {
        const string name = "Two Channels - Equalised";
        string line = BatchCommandBuilder.Build(new BatchCommandSnapshot { OutputPlaceholder = "x.png", ThemeName = name, CenterX = -0.7453, CenterY = 0.1127, Zoom = 60, Iterations = 400 });
        Assert.True(BatchOptions.TryParse(CommandLineSplitter.Split(line, CommandShell.Cmd).ToArray(), 2, out var opts, out var error), error);
        Assert.Equal(name, opts.ThemeName);
        var live = Render(ColorPalette.BuiltIns.First(m => ColorPalette.GetStaticName(m) == name), -0.7453, 0.1127, 60);
        var again = Render(ColorPalette.GetPaletteByName(opts.ThemeName), -0.7453, 0.1127, 60);
        Assert.Equal(live.ColorBuffer, again.ColorBuffer);
    }

    [Fact]
    public void Cluster_RefusesToTileAnEqualisedTheme()
    {
        static FracturingFog.Server.Protocol.RenderRequestDto Req(string theme) => new()
            { FractalType = "Mandelbrot", ThemeName = theme, Width = 4000, Height = 3000, Mode = "image" };
        Assert.Equal(SubRectTiling.WholeFrameTheme, FracturingFog.ServerHost.HostFractalRenderEngine.ThemeTileRefusal(Req("Two Channels - Equalised")));
        Assert.Null(FracturingFog.ServerHost.HostFractalRenderEngine.ThemeTileRefusal(Req("Two Channels - Blue Amber")));
    }
}
