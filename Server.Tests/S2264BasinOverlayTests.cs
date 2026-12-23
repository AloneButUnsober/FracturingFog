// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2264 (epic #2159, C4) — boundary outline, entropy shade and the marker for three or more outcomes. Oracles:
// masks written out by hand and recounts in this file, never the pass's own output.

using System;
using System.Linq;
using System.Threading;

using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2264BasinOverlayTests
{
    private const uint Base = 0xFF80A0C0u;

    private static uint[] Draw(string[] rows, FractalParameters p)
    {
        int w = rows[0].Length, h = rows.Length;
        // '.' undecided, '#' not a launch, digits outcomes
        var c = string.Concat(rows).Select(ch => ch switch { '.' => -1, '#' => -2, _ => ch - '0' }).ToArray();
        var color = Enumerable.Repeat(Base, w * h).ToArray();
        BasinFieldPass.Apply(p, c, w, h, color);
        return color;
    }

    private static string[] Mask(uint[] color, int w, Func<uint, bool> on)
        => Enumerable.Range(0, color.Length / w).Select(y => string.Concat(Enumerable.Range(0, w).Select(x => on(color[y * w + x]) ? 'X' : '-'))).ToArray();

    // Three basins meeting at a point: the marker fires exactly where a 3 x 3 window holds all three.
    [Fact]
    public void WadaMarker_FiresExactlyWhereThreeMeet()
    {
        var c = Draw(new[]
        {
            "00001111",
            "00001111",
            "00001111",
            "22222222",
            "22222222",
        }, new FractalParameters { BasinWada = true, BasinWindow = 3 });
        Assert.Equal(new[]
        {
            "--------",
            "--------",
            "---XX---",
            "---XX---",
            "--------",
        }, Mask(c, 8, v => v == 0xFFFFFFFF));
        Assert.All(c.Where(v => v != 0xFFFFFFFF), v => Assert.Equal(Base, v));
    }

    [Fact]
    public void WadaMarker_NeedsThreeDecidedOutcomes()
    {
        var p = new FractalParameters { BasinWada = true, BasinWindow = 3 };
        Assert.All(Draw(new[] { "00.11", "00.11", "00.11" }, p), v => Assert.Equal(Base, v));   // undecided is no third outcome
        Assert.All(Draw(new[] { "00#11", "00#11", "00#11" }, p), v => Assert.Equal(Base, v));
        // A pixel that is not a launch keeps its colour among the marked ones.
        // The corners at top left and bottom right see two outcomes only.
        Assert.Equal(new[] { "-XX", "X-X", "XX-" }, Mask(Draw(new[] { "012", "1#0", "201" }, p), 3, v => v == 0xFFFFFFFF));
    }

    [Fact]
    public void Outline_IsTheBoundary_AtTheAskedWidth()
    {
        string[] rows = { "0000001", "0000001", "0000001", "0000001", "000000#" };
        Func<uint, bool> dark = v => v == (0xFF000000u | BasinFieldPass.EdgeRgb);
        Assert.Equal(new[] { "-----XX", "-----XX", "-----XX", "-----XX", "-------" }, Mask(Draw(rows, new() { BasinEdge = 1 }), 7, dark));
        // Width 2: one pixel further, round corners (the last row is 1 from (5,3), and # is no launch).
        Assert.Equal(new[] { "----XXX", "----XXX", "----XXX", "----XXX", "-----X-" }, Mask(Draw(rows, new() { BasinEdge = 1, BasinEdgeWidth = 2 }), 7, dark));
        // Half strength is half way there.
        uint half = Draw(rows, new() { BasinEdge = 0.5 })[5];
        Assert.Equal((0x80 + 0x10 + 1) / 2, (int)(half >> 16 & 0xFF), 1.0);
        Assert.Equal(0xFFu, half >> 24);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(8)]
    public void WideOutline_MatchesARecount(int line)
    {
        const int W = 53, H = 37;
        var rng = new Random(line);
        var c = Enumerable.Range(0, W * H).Select(i => rng.Next(60) == 0 ? 1 : rng.Next(50) == 0 ? -2 : 0).ToArray();
        var got = BasinMeasures.Edges(c, W, H, line);
        bool Thin(int x, int y) => c[y * W + x] >= -1 && new[] { (x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1) }
            .Any(q => q.Item1 >= 0 && q.Item1 < W && q.Item2 >= 0 && q.Item2 < H && c[q.Item2 * W + q.Item1] is >= -1 and var k && k != c[y * W + x]);
        var thin = Enumerable.Range(0, W * H).Where(i => Thin(i % W, i / W)).ToArray();
        int r2 = (line - 1) * (line - 1);
        for (int i = 0; i < c.Length; i++)
            Assert.Equal(c[i] >= -1 && thin.Any(j => (j % W - i % W) * (j % W - i % W) + (j / W - i / W) * (j / W - i / W) <= r2), got[i]);
    }

    // A uniform window has entropy 0 (colour untouched); two outcomes in equal parts have ln 2 (black at 1).
    [Fact]
    public void Shade_RunsFromUntouchedToBlackAtLn2()
    {
        var even = Enumerable.Range(0, 12).Select(y => string.Concat(Enumerable.Range(0, 24).Select(x => x < 12 ? '0' : (char)('0' + (x + y) % 2)))).ToArray();
        var p = new FractalParameters { BasinShade = 1, BasinWindow = 3 };
        var c = Draw(even, p);
        Assert.Equal(Base, c[5 * 24 + 5]);
        // 5 against 4 of 9 in the checkerboard: entropy 0.687 of ln 2 = 0.693, nearly black.
        double s = 5 / 9.0 * Math.Log(9 / 5.0) + 4 / 9.0 * Math.Log(9 / 4.0);
        Assert.Equal((int)Math.Round(0x80 * (1 - s / Math.Log(2))), (int)(c[5 * 24 + 18] >> 16 & 0xFF));
        // Exactly even: the 2 x 3 corner windows hold 3 and 3.
        Assert.Equal(Math.Log(2), BasinMeasures.LocalEntropy(new[] { 0, 1, 1, 0, 0, 1 }, 2, 3, 5)[0], 12);
        Assert.Equal(0xFF000000u, Draw(new[] { "01", "10", "01" }, new() { BasinShade = 1, BasinWindow = 5 })[0]);
    }

    [Fact]
    public void Off_IsOff_AndAFieldReplacesTheOverlays()
    {
        var p = new FractalParameters();
        Assert.False(BasinFieldPass.Active(p));
        string[] rows = { "0011", "0022", "0011" };
        Assert.All(Draw(rows, p), v => Assert.Equal(Base, v));
        p.BasinEdgeWidth = 4;   // a width alone draws nothing
        Assert.False(BasinFieldPass.Active(p));
        p.BasinField = BasinField.Entropy;
        var field = Draw(rows, p);
        p.BasinEdge = 1; p.BasinWada = true; p.BasinShade = 1;
        Assert.Equal(field, Draw(rows, p));
    }

    // ── real families ────────────────────────────────────────────────────────

    private static FractalParameters With(FractalType t, bool on)
    {
        var p = new FractalParameters();
        if (t == FractalType.BlackHoleRingOrbits) p.BhRingView = BlackHoleRingView.Fates;
        if (t == FractalType.UserEquation) p.UserEquationPotential = "(x^2 - 1)^2 + y^2 + x*y^3";
        if (on) { p.BasinEdge = 0.7; p.BasinEdgeWidth = 2; p.BasinShade = 0.4; p.BasinWada = true; p.BasinWindow = 5; }
        return p;
    }

    private static PosterRequest Request(FractalType t, FractalParameters p, int w = 96, int h = 72)
        => new() { FractalType = t, Width = w, Height = h, Zoom = 1, MaxIterations = 256, ColorMap = new HsvPalette(),
                   FractalParameters = p, Quality = QualityPreset.FromName("Standard") };

    public static TheoryData<FractalType> Families() => S2285BasinMeasuresTests.Families();

    // The frame is the plain frame with the pass over it, once, also after an equalising recolour.
    [Theory]
    [MemberData(nameof(Families))]
    public void EveryFamily_DrawsTheOverlaysOnce(FractalType t)
    {
        IFractalCalculator Frame(FractalParameters q)
        {
            var c = PosterRenderer.BuildCaptureCalculator(Request(t, q))!;
            c.Calculate(CancellationToken.None);
            return c;
        }
        var off = With(t, false);
        var on = With(t, true);
        var plain = Frame(off);
        var c = Frame(on);
        var o = BasinFieldPass.OutcomesOf(c, t, on)!.Value.Outcomes;
        uint[] Over(uint[] colours) { var k = colours.ToArray(); BasinFieldPass.Apply(on, o, 96, 72, k); return k; }
        Assert.Equal(Over(plain.ColorBuffer), c.ColorBuffer);
        if (c is FracturingFog.Rendering.IAdaptiveAaCalculator aa) Assert.False(aa.MaskExact);
        Assert.Equal(SubRectTiling.BasinFieldWindow, SubRectTiling.Refusal(Request(t, on), c));
        if (c is ISupportsHistogramEq he)
        {
            ((ISupportsHistogramEq)plain).ApplyHistogramEqualization(1.0);
            he.ApplyHistogramEqualization(1.0);
            Assert.Equal(Over(plain.ColorBuffer), c.ColorBuffer);
        }
    }

    // Henon-Heiles above the escape energy is Wada (Aguirre, Vallejo & Sanjuan 2001): three exits meet along
    // nearly the whole boundary. The Newton basins of z^2 - 1 have two outcomes, so nothing is ever marked.
    [Fact]
    public void Marker_SeparatesAWadaSystemFromATwoOutcomeOne()
    {
        double Marked(FractalType t, FractalParameters p)
        {
            p.BasinWada = true; p.BasinWindow = 9;
            var c = PosterRenderer.BuildCaptureCalculator(Request(t, p, 320, 240))!;
            c.Calculate(CancellationToken.None);
            var o = BasinFieldPass.OutcomesOf(c, t, p)!.Value.Outcomes;
            var edge = BasinMeasures.Edges(o, 320, 240, 1);
            return Enumerable.Range(0, o.Length).Count(i => edge[i] && c.ColorBuffer[i] == 0xFFFFFFFF) / (double)edge.Count(e => e);
        }
        Assert.True(Marked(FractalType.HenonHeilesBasins, new()) > 0.9);
        Assert.Equal(0.0, Marked(FractalType.Newton, new() { NewtonExponent = 2 }));
    }

    // ── settings, batch, form ────────────────────────────────────────────────

    [Fact]
    public void Settings_RoundTripThroughRegionCloneAndCommandLine()
    {
        var p = With(FractalType.HenonHeilesBasins, true);
        (double, int, double, bool, int) Of(FractalParameters q) => (q.BasinEdge, q.BasinEdgeWidth, q.BasinShade, q.BasinWada, q.BasinWindow);
        Assert.Equal(Of(p), Of(p.Clone()));
        var snap = RegionFractalParams.Snapshot(FractalType.HenonHeilesBasins, p)!;
        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
        { Fractal = FractalType.HenonHeilesBasins, Zoom = 1, Parameters = p, FamilyParams = snap.ToKeyValues() });
        Assert.Empty(report.Gaps);
        Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var o, out var e), e);
        var back = new FractalParameters();
        RegionFractalParams.FromKeyValues(o.Params, FractalType.HenonHeilesBasins, out var bad)!.ApplyTo(back);
        Assert.Null(bad);
        Assert.Equal(Of(p), Of(back));
        Assert.Null(RegionFractalParams.Snapshot(FractalType.Mandelbrot, p)?.BasinEdge);
    }

    [Fact]
    public void Form_SetsTheOverlays()
    {
        var p = new FractalParameters();
        int renders = 0;
        var vm = new BasinMeasuresViewModel(() => FractalType.Newton, () => p, () => renders++);
        vm.EdgeWidth = 3;
        Assert.Equal((3, 0), (p.BasinEdgeWidth, renders));   // no line yet
        vm.Edge = 1.7; vm.Shade = 0.5; vm.Wada = true; vm.EdgeWidth = 99; vm.Wada = true;
        Assert.Equal((1.0, 0.5, true, BasinFieldFamilies.MaxEdgeWidth, 4), (p.BasinEdge, p.BasinShade, p.BasinWada, p.BasinEdgeWidth, renders));
        Assert.True(vm.OverlaysOn);
        vm.FieldIndex = 1;
        Assert.False(vm.OverlaysOn);
    }
}
