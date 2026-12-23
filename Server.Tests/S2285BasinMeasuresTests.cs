// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2285 (epic #2159, foundation F-B) — basin entropy, uncertainty exponent and boundary dimension of
// categorical pictures. Oracles: pictures whose boundary dimension is known (a line, a circle, the Koch
// snowflake: log 4 / log 3), entropies written out by hand, and brute-force recounts in this file.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2285BasinMeasuresTests
{
    private static readonly double Ln2 = Math.Log(2);

    private static int[] Picture(int w, int h, Func<double, double, int> f)
    {
        var c = new int[w * h];
        for (int i = 0; i < c.Length; i++) c[i] = f(i % w + 0.5, i / w + 0.5);
        return c;
    }

    // ── pictures of known dimension ──────────────────────────────────────────

    [Fact]
    public void SmoothBoundaries_HaveDimensionOne_AndStayUnderLn2()
    {
        const int N = 729;
        foreach (var c in new[]
        {
            Picture(N, N, (x, y) => 0.31 * x + y < 420 ? 0 : 1),
            Picture(N, N, (x, y) => (x - 360) * (x - 360) + (y - 350) * (y - 350) < 240 * 240 ? 0 : 1),
        })
        {
            var s = BasinMeasures.Measure(c, N, N);
            Assert.InRange(s.Alpha, 0.97, 1.02);
            Assert.InRange(s.Dimension, 0.98, 1.03);
            Assert.InRange(s.BoxDimension, 0.93, 1.07);
            Assert.InRange(s.BoundaryEntropy, 0.3, Ln2);
            Assert.False(s.PassesLn2);
            Assert.Equal(2, s.Categories);
        }
    }

    // Inside / outside the Koch snowflake: boundary dimension log 4 / log 3 = 1.2619.
    [Fact]
    public void KochSnowflake_HasItsKnownDimension()
    {
        const int N = 972;
        var pts = new System.Collections.Generic.List<(double X, double Y)>();
        void Side((double X, double Y) a, (double X, double Y) b, int depth)
        {
            if (depth == 0) { pts.Add(a); return; }
            double dx = (b.X - a.X) / 3, dy = (b.Y - a.Y) / 3;
            (double X, double Y) p = (a.X + dx, a.Y + dy), q = (a.X + 2 * dx, a.Y + 2 * dy);
            double s = Math.Sqrt(3) / 2;
            (double X, double Y) t = (p.X + dx / 2 + s * dy, p.Y + dy / 2 - s * dx);
            Side(a, p, depth - 1); Side(p, t, depth - 1); Side(t, q, depth - 1); Side(q, b, depth - 1);
        }
        (double X, double Y) V(int k) => (486 + 440 * Math.Cos(2 * Math.PI * k / 3 + 0.3), 486 + 440 * Math.Sin(2 * Math.PI * k / 3 + 0.3));
        for (int k = 0; k < 3; k++) Side(V(k), V((k + 1) % 3), 6);
        // Even-odd fill by scanline.
        var c = new int[N * N];
        for (int y = 0; y < N; y++)
        {
            double py = y + 0.5;
            var xs = new System.Collections.Generic.List<double>();
            for (int i = 0; i < pts.Count; i++)
            {
                var (a, b) = (pts[i], pts[(i + 1) % pts.Count]);
                if (a.Y > py != b.Y > py) xs.Add(a.X + (py - a.Y) / (b.Y - a.Y) * (b.X - a.X));
            }
            xs.Sort();
            for (int x = 0; x < N; x++) c[y * N + x] = xs.Count(v => v < x + 0.5) & 1;
        }
        double area = c.Sum() / (double)(N * N), tri = 3 * Math.Sqrt(3) / 4 * 440 * 440 / (N * N);
        Assert.Equal(1.6, area / tri, 2);   // the snowflake (bumps outwards) has 8/5 of the triangle's area
        var s = BasinMeasures.Measure(c, N, N);
        double koch = Math.Log(4) / Math.Log(3);
        Assert.InRange(s.Dimension, koch - 0.06, koch + 0.06);
        Assert.InRange(s.BoxDimension, koch - 0.1, koch + 0.1);
        Assert.False(s.PassesLn2);   // fractal, yet two outcomes never pass: sufficient, not necessary
    }

    // ── the figures, recounted ───────────────────────────────────────────────

    [Fact]
    public void Figures_MatchARecount()
    {
        const int W = 63, H = 41;
        var rng = new Random(5);
        var c = new int[W * H];
        for (int i = 0; i < c.Length; i++) c[i] = rng.Next(12) switch { 0 => -1, 1 when i % 7 == 0 => -2, var k => k % 3 };
        var s = BasinMeasures.Measure(c, W, H);
        double sum = 0; int boxes = 0, mixed = 0;
        for (int by = 0; by + 5 <= H; by += 5)
            for (int bx = 0; bx + 5 <= W; bx += 5)
            {
                var box = Enumerable.Range(0, 25).Select(k => c[(by + k / 5) * W + bx + k % 5]).ToArray();
                if (box.Contains(-2)) continue;
                boxes++;
                double e = box.GroupBy(v => v).Sum(g => g.Count() / 25.0 * Math.Log(25.0 / g.Count()));
                sum += e;
                if (box.Distinct().Count() > 1) mixed++;
            }
        Assert.Equal((boxes, mixed), ((int)s.Boxes, (int)s.BoundaryBoxes));
        Assert.Equal(sum / boxes, s.Entropy, 12);
        Assert.Equal(sum / mixed, s.BoundaryEntropy, 12);
        int e2 = s.Levels[1].Pixels, pairs = 0, differ = 0;
        Assert.Equal(2, e2);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                foreach (var (u, v) in new[] { (x + 2, y), (x, y + 2) })
                    if (u < W && v < H && c[y * W + x] != -2 && c[v * W + u] != -2) { pairs++; if (c[y * W + x] != c[v * W + u]) differ++; }
        Assert.Equal((double)differ / pairs, s.Levels[1].Fraction, 12);
        Assert.Equal(c.Count(v => v == -1) / (double)c.Count(v => v >= -1), s.UndecidedShare, 12);
        Assert.Equal(3, s.Categories);
    }

    [Fact]
    public void UndecidedPixelsAlongASmoothBoundary_DoNotFakeAFractal()
    {
        // Two basins, straight boundary, a line of undecided launches on it: three colours in every boundary box.
        var c = Picture(300, 300, (x, _) => x < 151 ? 0 : x < 153 ? -1 : 1);
        var s = BasinMeasures.Measure(c, 300, 300);
        Assert.True(s.BoundaryEntropy > Ln2, $"S_bb {s.BoundaryEntropy}");
        Assert.True(s.DecidedBoundaryEntropy <= Ln2, $"decided {s.DecidedBoundaryEntropy}");
        Assert.False(s.PassesLn2);
    }

    [Fact]
    public void OneOutcome_AndNoOutcome()
    {
        var one = BasinMeasures.Measure(new int[60 * 60], 60, 60);
        Assert.Equal((0.0, 0.0, 0.0), (one.Entropy, one.BoundaryEntropy, one.BoundaryFraction));
        Assert.True(double.IsNaN(one.Alpha) && double.IsNaN(one.BoxDimension));
        Assert.All(one.Lines(), l => Assert.DoesNotContain("NaN", l));
        var none = BasinMeasures.Measure(Enumerable.Repeat(-2, 3600).ToArray(), 60, 60);
        Assert.Equal(0, none.Boxes);
        Assert.False(none.PassesLn2);
    }

    // ── local fields ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData(3)]
    [InlineData(9)]
    [InlineData(21)]
    public void LocalEntropy_MatchesARecount(int window)
    {
        const int W = 37, H = 29;
        var rng = new Random(window);
        var c = new int[W * H];
        for (int i = 0; i < c.Length; i++) c[i] = i % W < 12 ? 2 : rng.Next(-2, 5);
        var e = BasinMeasures.LocalEntropy(c, W, H, window);
        int r = window / 2;
        for (int i = 0; i < c.Length; i++)
        {
            if (c[i] == -2) { Assert.True(double.IsNaN(e[i])); continue; }
            var seen = Enumerable.Range(0, c.Length).Where(j => Math.Abs(j % W - i % W) <= r && Math.Abs(j / W - i / W) <= r && c[j] >= -1).Select(j => c[j]).ToArray();
            double want = seen.GroupBy(v => v).Sum(g => g.Count() / (double)seen.Length * Math.Log(seen.Length / (double)g.Count()));
            Assert.Equal(want, e[i], 10);
        }
        Assert.Equal(0.0, e[W * (H / 2)]);   // one outcome: exactly 0
    }

    [Fact]
    public void LocalExponent_IsOneOnAStraightBoundary_AndLowInNoise()
    {
        const int N = 90;
        var line = BasinMeasures.LocalExponent(Picture(N, N, (x, _) => x < 45 ? 0 : 1), N, N, 17);
        // On the boundary, and well towards the window's edge: a flat window would fall to 0 there.
        foreach (int x in new[] { 44, 45, 47, 49, 41 }) Assert.InRange(line[45 * N + x], 0.85, 1.15);
        Assert.True(double.IsNaN(line[45 * N + 10]));
        var rng = new Random(1);
        var noise = BasinMeasures.LocalExponent(Enumerable.Range(0, N * N).Select(_ => rng.Next(3)).ToArray(), N, N, 17);
        Assert.InRange(noise[45 * N + 45], -0.15, 0.15);   // every pair differs as often: alpha = 0
    }

    [Fact]
    public void Scale_ReadsTheSameEverywhere()
    {
        Assert.Equal(0xFF10131Au, BasinFieldPass.ColourAt(BasinFieldPass.EntropyValue(0)));
        Assert.Equal(0xFFE69F00u, BasinFieldPass.ColourAt(BasinFieldPass.EntropyValue(Ln2)));
        Assert.Equal(0xFF0072B2u, BasinFieldPass.ColourAt(BasinFieldPass.ExponentValue(1)));
        Assert.Equal(0xFF10131Au, BasinFieldPass.ColourAt(BasinFieldPass.ExponentValue(double.NaN)));
        Assert.Equal(0xFFFFFFFFu, BasinFieldPass.ColourAt(BasinFieldPass.ExponentValue(0)));
    }

    // ── real families ────────────────────────────────────────────────────────

    private static PosterRequest Request(FractalType t, FractalParameters p, double x = 0, double y = 0, double zoom = 1, int w = 240, int h = 180)
        => new() { FractalType = t, Width = w, Height = h, CenterX = x, CenterY = y, Zoom = zoom, MaxIterations = 256, ColorMap = new HsvPalette(),
                   FractalParameters = p, Quality = QualityPreset.FromName("Standard") };

    private static IFractalCalculator Frame(PosterRequest r)
    {
        var c = PosterRenderer.BuildCaptureCalculator(r)!;
        c.Calculate(CancellationToken.None);
        return c;
    }

    [Fact]
    public void SmoothPotential_IsSmooth_LagrangeBasinsPassLn2()
    {
        // One boundary of the two-root potential's Newton basins, at x = 1/sqrt(3) where the Hessian vanishes.
        // Its home view piles strips up beside it, so the slope there is not yet 1 at pixel scale.
        var smooth = new FractalParameters { UserEquationPotential = "(x^2 - 1)^2 + y^2" };
        var s = BasinStatsReport.Measure(Request(FractalType.UserEquation, smooth, x: 1 / Math.Sqrt(3), zoom: 40, w: 480, h: 360))!;
        Assert.InRange(s.Dimension, 0.95, 1.08);
        Assert.False(s.PassesLn2);
        var lagrange = new FractalParameters { ThreeBodyView = ThreeBodyView.LagrangeBasins, ThreeBodyMassRatio = 0.5 };
        var l = BasinStatsReport.Measure(Request(FractalType.ThreeBodyBasins, lagrange, w: 480, h: 360))!;
        Assert.True(l.PassesLn2, $"S_bb {l.DecidedBoundaryEntropy}");
        Assert.True(l.Dimension > 1.3, $"D {l.Dimension}");
    }

    public static TheoryData<FractalType> Families()
    {
        var d = new TheoryData<FractalType>();
        foreach (FractalType t in Enum.GetValues<FractalType>())
            if (BasinFieldFamilies.Has(t)) d.Add(t);
        return d;
    }

    private static FractalParameters For(FractalType t)
    {
        var p = new FractalParameters();
        if (t == FractalType.BlackHoleRingOrbits) p.BhRingView = BlackHoleRingView.Fates;   // its section draws orbits
        if (t == FractalType.UserEquation) p.UserEquationPotential = "(x^2 - 1)^2 + y^2 + x*y^3";
        return p;
    }

    // The field drawn is the measure of the calculator's own outcomes, on every family, and off changes nothing.
    [Theory]
    [MemberData(nameof(Families))]
    public void EveryFamily_DrawsItsField(FractalType t)
    {
        foreach (var f in new[] { BasinField.Entropy, BasinField.Uncertainty })
        {
            var p = For(t);
            var plain = Frame(Request(t, p, w: 96, h: 72));
            p.BasinField = f; p.BasinWindow = 7;
            var r = Request(t, p, w: 96, h: 72);
            var c = Frame(r);
            var o = BasinFieldPass.OutcomesOf(c, t, p)!.Value;
            var v = f == BasinField.Entropy ? BasinMeasures.LocalEntropy(o.Outcomes, 96, 72, 7) : BasinMeasures.LocalExponent(o.Outcomes, 96, 72, 7);
            for (int i = 0; i < v.Length; i++)
                Assert.Equal(o.Outcomes[i] < -1 ? plain.ColorBuffer[i] : BasinFieldPass.ColourAt(f == BasinField.Entropy ? BasinFieldPass.EntropyValue(v[i]) : BasinFieldPass.ExponentValue(v[i])), c.ColorBuffer[i]);
            if (c is FracturingFog.Rendering.IAdaptiveAaCalculator aa) Assert.False(aa.MaskExact);
            Assert.Equal(SubRectTiling.BasinFieldWindow, SubRectTiling.Refusal(r, c));
            if (c is ISupportsHistogramEq he)
            {
                var before = c.ColorBuffer.ToArray();
                he.ApplyHistogramEqualization(1.0);
                Assert.Equal(before, c.ColorBuffer);
            }
        }
    }

    // ── settings, batch, form ────────────────────────────────────────────────

    [Fact]
    public void Settings_TravelWithRegionsAndClones()
    {
        var p = new FractalParameters { BasinField = BasinField.Uncertainty, BasinWindow = 15 };
        var q = p.Clone();
        Assert.Equal((p.BasinField, p.BasinWindow), (q.BasinField, q.BasinWindow));
        var rp = RegionFractalParams.Snapshot(FractalType.HenonHeilesBasins, p);
        var back = new FractalParameters();
        rp!.ApplyTo(back);
        Assert.Equal((BasinField.Uncertainty, 15), (back.BasinField, back.BasinWindow));
        Assert.Null(RegionFractalParams.Snapshot(FractalType.Mandelbrot, p)?.BasinField);
        foreach (var (w, want) in new[] { (0, 3), (8, 9), (9, 9), (500, 51) }) Assert.Equal(want, BasinFieldFamilies.Window(w));
    }

    [Fact]
    public void BasinStatsFlag_ParsesAndBuilds()
    {
        string[] still = { BatchFlags.Fractal, "Newton", "--x", "0", "--y", "0", "--zoom", "1", "--out", "o.png" };
        Assert.True(BatchOptions.TryParse(still.Append(BatchFlags.BasinStats).Append("b.json").ToArray(), 0, out var o, out var e), e);
        Assert.Equal("b.json", o.BasinStats);
        Assert.False(BatchOptions.TryParse(still.Append(BatchFlags.BasinStats).Append("b.txt").ToArray(), 0, out _, out e));
        Assert.Contains(".json", e);
        Assert.Contains(BatchFlags.BasinStats, BatchFlagCatalog.FormatUsage());
        var p = new FractalParameters { BasinField = BasinField.Entropy, BasinWindow = 13 };
        BatchCommandSnapshot Snap(string? path) => new()
        {
            Fractal = FractalType.Newton, Zoom = 1, Parameters = p, BasinStatsPath = path,
            FamilyParams = RegionFractalParams.Snapshot(FractalType.Newton, p)!.ToKeyValues(),
        };
        var report = BatchCommandBuilder.BuildWithReport(Snap("out/b.json"));
        Assert.Empty(report.Gaps);
        Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out o, out e), e);
        Assert.Equal("out/b.json", o.BasinStats);
        string line = string.Join(' ', report.Args);
        Assert.Contains("BasinField=", line);
        Assert.Contains("BasinWindow=13", line);
        Assert.DoesNotContain(BatchFlags.BasinStats, BatchCommandBuilder.BuildWithReport(Snap(null)).Args);
    }

    [Fact]
    public void Json_CarriesTheConditions()
    {
        var r = Request(FractalType.Newton, new FractalParameters());
        var s = BasinStatsReport.Measure(r)!;
        using var d = JsonDocument.Parse(BasinStatsReport.Json(r, s));
        var j = d.RootElement;
        Assert.Equal((240, 180, 256), (j.GetProperty("width").GetInt32(), j.GetProperty("height").GetInt32(), j.GetProperty("view").GetProperty("iterations").GetInt32()));
        Assert.Equal(s.Levels.Count, j.GetProperty("uncertainty").GetProperty("levels").GetArrayLength());
        Assert.Equal(s.DecidedBoundaryEntropy > Ln2, j.GetProperty("entropy").GetProperty("aboveLn2").GetBoolean());
        Assert.Null(BasinStatsReport.Measure(Request(FractalType.Julia, new FractalParameters())));
        // A field does not change what is measured.
        r.FractalParameters.BasinField = BasinField.Entropy;
        Assert.Equal(s.Lines(), BasinStatsReport.Measure(r)!.Lines());
    }

    [Fact]
    public void Form_SetsTheFieldAndShowsItsTypesFigures()
    {
        var p = new FractalParameters();
        int renders = 0;
        var vm = new BasinMeasuresViewModel(() => FractalType.Newton, () => p, () => renders++);
        Assert.True(vm.Applies);
        vm.Window = 12;
        Assert.Equal((13, 0), (p.BasinWindow, renders));   // nothing drawn from it yet
        vm.FieldIndex = 1;
        vm.Window = 21;
        Assert.Equal((BasinField.Entropy, 21, 2), (p.BasinField, p.BasinWindow, renders));
        var s = BasinStatsReport.Measure(Request(FractalType.Newton, new FractalParameters()));
        vm.Show(FractalType.Halley, s);
        Assert.DoesNotContain("alpha", vm.Text);
        vm.Show(FractalType.Newton, s);
        Assert.Contains("alpha", vm.Text);
        Assert.False(BasinFieldFamilies.Has(FractalType.UserEquation, new FractalParameters()));
        Assert.False(BasinFieldFamilies.Has(FractalType.Mandelbrot));
    }
}
