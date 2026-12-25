// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1811 — solid-region skipping for the generated (CalculatorGen) polynomials Z²–Z⁵. The invariants of
// S1343SolidRegionTests / S1394SolidRegionJuliaTests, each against an independent full render:
//   • every pixel the skip did not fill is byte-identical in every per-pixel buffer; a filled pixel is so
//     whenever the full render finds it in-set, and the one failure mode (an escaping channel thinner than
//     a pixel) is counted and bounded over random boundary views;
//   • no SIMD batch computes a pixel twice, and every pixel is computed or filled;
//   • Auto decides on the share measured here on the full render's grid rows, and a declined frame is the
//     full one;
//   • a deep (perturbation) frame's passes share one reference orbit, with the same result as rebuilding it;
//   • only polynomials in z and c skip: the generated Burning Ship and Tricorn, and other equations, do not;
//   • batch parity: the region snapshot, --param and the Command builder carry the option, the poster
//     honours it, the view model shows it; the samples of an anti-aliased frame are masked, not subdivided.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FracturingFog.CalculatorGen;
using FracturingFog.CalculatorGen.Parser;
using FracturingFog.Calculators.Generated;
using FracturingFog.FFMath;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Perturbation;
using FracturingFog.Rendering;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1811SolidRegionGeneratedTests(ITestOutputHelper output)
{
    private const int W = 320, H = 200;   // multiples of 8: every pixel on a SIMD batch path

    // c = e^{iθ}/2 − e^{2iθ}/4 at the golden mean θ = 2π·0.618…, on the main cardioid.
    private const double SiegelX = -0.3905408702184, SiegelY = -0.5867879073469687;

    private static IGeneratedCalculator New(int d, int w = W, int h = H) => d switch
    {
        2 => new MandelbrotZ2Calculator(w, h),
        3 => new MandelbrotZ3Calculator(w, h),
        4 => new MandelbrotZ4Calculator(w, h),
        5 => new MandelbrotZ5Calculator(w, h),
        _ => throw new ArgumentOutOfRangeException(nameof(d)),
    };

    private static IGeneratedCalculator Set(IGeneratedCalculator c, double x, double y, double zoom, int iter, bool skip, bool auto = false)
    {
        c.CenterX = x; c.CenterY = y; c.Zoom = zoom; c.MaxIterations = iter;
        c.ColorMap = new HsvPalette();
        c.SolidRegionSkip = skip; c.SolidRegionAuto = auto;
        c.Pass.Capture = true;
        // What an earlier frame left in the buffers: a filled pixel has to overwrite all of it.
        foreach (var a in Buffers(c).Values)
        {
            if (a is uint[] u) Array.Fill(u, 0xDEADBEEFu);
            else if (a is int[] n) Array.Fill(n, -77);
            else if (a is float[] f) Array.Fill(f, -1234.5f);
        }
        return c;
    }

    private static IGeneratedCalculator Calc(int d, double x, double y, double zoom, int iter, bool skip, bool auto = false)
        => Set(New(d), x, y, zoom, iter, skip, auto);

    private static T Run<T>(T c) where T : IFractalCalculator { c.Calculate(CancellationToken.None); return c; }

    private static Dictionary<string, Array> Buffers(IFractalCalculator c)
        => c.GetType().GetProperties()
            .Where(p => p.PropertyType.IsArray && p.GetIndexParameters().Length == 0 && p.Name != "PixelMask")
            .Select(p => (p.Name, A: p.GetValue(c) as Array))
            .Where(b => b.A != null && b.A.Length == c.Width * c.Height)
            .ToDictionary(b => b.Name, b => b.A!);

    private static string? PixelDiff(Dictionary<string, Array> a, Dictionary<string, Array> b, int i)
    {
        foreach (var (name, x) in a)
            if (!Equals(x.GetValue(i), b[name].GetValue(i))) return $"{name} {x.GetValue(i)} vs {b[name].GetValue(i)}";
        return null;
    }

    private static int[] Iters(IGeneratedCalculator c) => c.AdaptiveAaIterations!;

    private static void AssertFrameEqual(IGeneratedCalculator expected, IGeneratedCalculator actual, string what)
    {
        var e = Buffers(expected); var a = Buffers(actual);
        Assert.True(e.Count >= 5, "precondition: colours, counts, smooth values and normals are compared");
        for (int i = 0; i < expected.Width * expected.Height; i++)
            if (PixelDiff(e, a, i) is { } d) Assert.Fail($"{what}: pixel {i} differs: {d}");
    }

    // (filled, wrong = filled but escaping in the full render); asserts everything else is exact.
    private static (long Filled, long Wrong, long InSet) Compare(IGeneratedCalculator off, IGeneratedCalculator on, int maxIt)
    {
        var fm = on.Pass.FilledMask!;
        var eb = Buffers(off); var ab = Buffers(on);
        Assert.True(eb.Count >= 5);
        long filled = 0, wrong = 0, inSet = 0;
        for (int i = 0; i < off.Width * off.Height; i++)
        {
            bool offIn = Iters(off)[i] >= maxIt;
            if (offIn) inSet++;
            if (fm[i] == 0)
            {
                Assert.True(PixelDiff(eb, ab, i) is null, $"computed pixel {i} differs from the full render: {PixelDiff(eb, ab, i)}");
                continue;
            }
            filled++;
            if (offIn) Assert.True(PixelDiff(eb, ab, i) is null, $"filled in-set pixel {i} differs from the full render: {PixelDiff(eb, ab, i)}");
            else wrong++;
        }
        Assert.Equal(filled, on.Pass.FilledPixels);
        return (filled, wrong, inSet);
    }

    [Theory]
    [InlineData("Z2 whole set", 2, -0.75, 0.0, 1.0, 1000)]
    [InlineData("Z2 period-3 minibrot", 2, -1.7548776662466927, 0.0, 80.0, 2000)]
    [InlineData("Z2 seahorse valley", 2, -0.7436, 0.1318, 60.0, 2000)]
    [InlineData("Z3 whole set", 3, 0.0, 0.0, 1.0, 1000)]
    [InlineData("Z3 bulb", 3, 0.0, 0.9, 30.0, 2000)]
    [InlineData("Z4 whole set", 4, 0.0, 0.0, 1.0, 1000)]
    [InlineData("Z5 whole set", 5, 0.0, 0.0, 1.0, 1000)]
    public void Frames_Equal_The_Full_Render_Except_Rare_Filled_Channels(string name, int d, double x, double y, double zoom, int iter)
    {
        var off = Run(Calc(d, x, y, zoom, iter, false));
        var on = Run(Calc(d, x, y, zoom, iter, true));
        var (filled, wrong, inSet) = Compare(off, on, iter);
        output.WriteLine($"{name}: in-set {inSet}, filled {filled} in {on.Pass.Passes} passes, filled but escaping {wrong}");
        Assert.Equal(0, off.Pass.Passes);
        Assert.True(on.Pass.Passes > 0);
        Assert.True(filled > inSet / 10, $"precondition: the skip fills ({filled} of {inSet} in-set)");
        Assert.True(wrong <= W * H / 2000, $"{wrong} filled pixels escape in the full render");   // ≤ 0.05 %
    }

    [Fact]
    public void Random_Boundary_Views_Keep_Wrong_Fills_Rare()
    {
        // Views centred on the boundary of the main component of zᵈ + c (|z| = d^(-1/(d-1)) fixed points),
        // where an escaping channel can be thinner than a pixel.
        var rng = new Random(1811);
        long totalFilled = 0, totalWrong = 0, frames = 0;
        for (int n = 0; n < 16; n++)
        {
            int d = 2 + n % 4;
            double r = Math.Pow(d, -1.0 / (d - 1)), t = rng.NextDouble() * 2 * Math.PI;
            double cx = r * Math.Cos(t) - Math.Pow(r, d) * Math.Cos(d * t), cy = r * Math.Sin(t) - Math.Pow(r, d) * Math.Sin(d * t);
            double zoom = Math.Pow(10, rng.NextDouble() * 2);
            var off = Run(Calc(d, cx, cy, zoom, 2000, false));
            var on = Run(Calc(d, cx, cy, zoom, 2000, true));
            var (f, wr, _) = Compare(off, on, 2000);
            totalFilled += f; totalWrong += wr; frames++;
        }
        output.WriteLine($"{frames} views: filled {totalFilled}, filled but escaping {totalWrong} ({totalWrong / (double)(frames * W * H):P4} of all pixels)");
        Assert.True(totalFilled > W * H);                                  // precondition: the skip fills
        Assert.True(totalWrong <= frames * W * H / 2000, $"{totalWrong} wrong fills");
    }

    [Theory]
    [InlineData(2, W, false)]
    [InlineData(3, W, true)]
    [InlineData(5, 323, false)]   // 323: the last 3 columns run the scalar tail
    public void No_Pixel_Is_Computed_Twice_And_Every_Pixel_Is_Computed_Or_Filled(int d, int w, bool auto)
    {
        double x = d == 2 ? -0.75 : 0;
        var off = Run(Set(New(d, w), x, 0, 1, 1000, false));
        var on = Run(Set(New(d, w), x, 0, 1, 1000, true, auto));
        var count = on.Pass.ComputeCount!;
        var fm = on.Pass.FilledMask!;
        Assert.True(on.Pass.FilledPixels > 0, "precondition: the skip fills");
        for (int i = 0; i < w * H; i++)
            Assert.True(count[i] == 1 ^ fm[i] == 1 && count[i] <= 1, $"pixel ({i % w}, {i / w}): computed {count[i]} times, filled {fm[i]}");
        Compare(off, on, 1000);
        // The batch neighbours of a 1-px grid column were computed with it, not again.
        int sideLanes = 0, col = MandelbrotCalculator.SolidTileSize;
        for (int yy = 1; yy < H - 1; yy++) if (count[yy * w + col + 1] == 1) sideLanes++;
        Assert.True(sideLanes > 0, "precondition: batch neighbours of the grid columns");
    }

    // The share of the grid rows' pixels in runs of ≥ 2·MinTile in-set pixels, from the full render.
    private static double ExpectedShare(IGeneratedCalculator off)
    {
        var rows = new List<int>();
        for (int v = 0; v < H - 1; v += MandelbrotCalculator.SolidTileSize) rows.Add(v);
        rows.Add(H - 1);
        long costly = 0;
        foreach (int y in rows)
        {
            int run = 0;
            for (int x = 0; x <= W; x++)
            {
                if (x < W && Iters(off)[y * W + x] >= off.MaxIterations) { run++; continue; }
                if (run >= 2 * MandelbrotCalculator.SolidMinTile) costly += run;
                run = 0;
            }
        }
        return costly / (double)(rows.Count * W);
    }

    [Theory]
    [InlineData(2, -0.75, 0.0, 1.0, false)]
    [InlineData(4, 0.0, 0.0, 1.0, false)]
    [InlineData(2, 0.0, 1.0, 200.0, true)]      // a dendrite tip: no inside
    [InlineData(3, 1.5, 1.5, 10.0, true)]       // outside the set
    public void Auto_Decides_On_The_Full_Renders_Grid_Rows_And_A_Declined_Frame_Is_The_Full_One(int d, double x, double y, double zoom, bool declines)
    {
        var off = Run(Calc(d, x, y, zoom, 1000, false));
        var on = Run(Calc(d, x, y, zoom, 1000, true, auto: true));
        double expected = ExpectedShare(off);
        output.WriteLine($"Z{d} ({x}, {y}) at {zoom}: share {expected:P2}, declined {on.Pass.Declined}");
        Assert.Equal(expected, on.Pass.CostlyShare, 12);
        Assert.Equal(declines, on.Pass.Declined);
        Assert.Equal(declines, expected < MandelbrotCalculator.SolidAutoMinCostlyShare);
        if (!declines) { Compare(off, on, 1000); return; }
        Assert.Equal(0, on.Pass.FilledPixels);
        AssertFrameEqual(off, on, "declined frame");
    }

    [Theory]
    [InlineData(2, -1.7548776662466927, 0.0, true)]    // a minibrot's centre: all of it inside
    [InlineData(3, 0.38490017945975047, 0.0, true)]    // the cusp of z³ + c, 2/(3√3)
    [InlineData(2, SiegelX, SiegelY, true)]            // a Siegel point of the cardioid: inside and outside
    [InlineData(2, -1.7548776662466927, 0.0, false)]   // the double-double loop
    public void A_Deep_Frame_Fills_With_The_Same_Exactness(int d, double x, double y, bool engine)
    {
        const int w = 200, h = 130, iter = 3000;
        IGeneratedCalculator Make(bool skip)
        {
            var c = Set(New(d, w, h), x, y, 1e14, iter, skip);
            ((dynamic)c).UseEngine = engine;
            ((dynamic)c).Quality = QualityPreset.Extreme;
            return c;
        }
        var off = Run(Make(false));
        var on = Run(Make(true));
        string label = ((dynamic)on).LastPrecisionLabel;
        Assert.Equal(engine ? "PT" : "DD-HP4", label);   // precondition: the deep path
        var (filled, wrong, inSet) = Compare(off, on, iter);
        output.WriteLine($"Z{d} deep ({x}, {y}) [{label}]: in-set {inSet}, filled {filled} in {on.Pass.Passes} passes, wrong {wrong}");
        Assert.True(filled > w * h / 4, $"precondition: the skip fills ({filled})");
        Assert.Equal(0, wrong);
    }

    [Fact]
    public void The_Passes_Of_A_Deep_Frame_Share_One_Reference_And_Match_Rebuilding_It()
    {
        // The same marked pixels, in two passes over one FrameReference and in two over fresh ones, at a view
        // whose centre escapes late and whose pixels rebase and skip along the reference.
        var plan = new PowerPlan(2, parameterPlane: true);
        var centre = new ExactCentre(BigFloat.FromDouble(-1.7548776662466927, 256), BigFloat.FromDouble(1e-15, 256));
        const int w = 64, h = 48, iter = 2000;
        const double scale = 3.0 / 1e14 / 48;
        (int[] It, double[] Zr, PerturbationStats[] St) Frame(Func<PerturbationEngine.FrameReference?> reference)
        {
            var it = new int[w * h]; var zr = new double[w * h];
            var st = new PerturbationStats[2];
            for (int pass = 0; pass < 2; pass++)
            {
                int parity = pass;
                st[pass] = PerturbationEngine.Render(plan, centre, scale, w, h, iter,
                    (idx, n, a, b, da, db) => { it[idx] = n; zr[idx] = a; },
                    CancellationToken.None, marked: i => ((i % w + i / w) & 1) == parity, frameReference: reference());
            }
            return (it, zr, st);
        }
        var shared = new PerturbationEngine.FrameReference();
        var one = Frame(() => shared);
        var rebuilt = Frame(() => null);
        Assert.Equal(rebuilt.It, one.It);
        Assert.Equal(rebuilt.Zr, one.Zr);
        Assert.Equal(rebuilt.St[1].ReferenceLength, one.St[1].ReferenceLength);
        Assert.True(one.St[0].ReferenceLength > 10, "precondition: a reference orbit was built");
        Assert.Equal(1, shared.Built);
    }

    // ── Which equations skip ────────────────────────────────────────────────

    [Theory]
    [InlineData("z*z + c", true)]
    [InlineData("z^3 + c*z^2 - 2*z + c^2 + 0.1*i", true)]
    [InlineData("-(z^2) + c", true)]
    [InlineData("sqr(z) + c", true)]
    [InlineData("conj(z)^2 + c", false)]
    [InlineData("z^2/(z + 2) + c", false)]
    [InlineData("z^2 + 1/c", false)]
    [InlineData("z^2.5 + c", false)]
    [InlineData("sin(z) + c", false)]
    [InlineData("z^2 + c + 0.3*prev", false)]
    [InlineData("z*re(z) + c", false)]
    [InlineData("if re(z) > 0 then z^2 + c else z^3 + c", false)]
    public void Only_A_Polynomial_In_Z_And_C_Skips(string dsl, bool fits)
    {
        var r = CalculatorGenHotLoad.TryCompileAndLoad(dsl, "S1811Fits");
        Assert.True(r.Ok, dsl + ": " + r.Error);
        var c = (IGeneratedCalculator)Activator.CreateInstance(r.CalculatorType!, W, H)!;
        Assert.Equal(fits, c.SolidRegionsFit);
        Run(Set(c, 0, 0, 1, 200, true));
        Assert.Equal(fits, c.Pass.Passes > 0);
        // The equation language writes z^(-2) another way; a tree that has it as a power is no polynomial.
        Assert.False(AstHelpers.IsPolynomialInZAndC(new Pow(new ZRef(), -2)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_Generated_Burning_Ship_And_Tricorn_Run_Unchanged(bool ship)
    {
        IGeneratedCalculator Make(bool skip) => Set(ship
            ? new FracturingFog.Calculators.Generated.BurningShipCalculator(W, H)
            : new FracturingFog.Calculators.Generated.TricornCalculator(W, H), ship ? -0.5 : 0, ship ? -0.5 : 0, 1, 500, skip);
        var off = Run(Make(false));
        var on = Run(Make(true));
        Assert.Equal(0, on.Pass.Passes);
        AssertFrameEqual(off, on, "no skip");
    }

    [Fact]
    public void Off_And_A_Small_Frame_Run_Unchanged()
    {
        var off = Run(Calc(2, -0.75, 0, 1, 500, false));
        Assert.Equal(0, off.Pass.Passes);
        Assert.Null(off.Pass.FilledMask);
        var small = Run(Set(New(2, 100, 80), -0.75, 0, 1, 500, true));   // too small for the 64-px grid
        Assert.Equal(0, small.Pass.Passes);
    }

    [Fact]
    public void A_Frame_After_A_Solid_One_Is_Whole_Again()
    {
        var c = Run(Calc(3, 0, 0, 1, 500, true));
        Assert.True(c.Pass.FilledPixels > 0);
        c.SolidRegionSkip = false;
        c.CenterX = 0.3;
        Run(c);
        Assert.Equal(0, c.Pass.Passes);
        AssertFrameEqual(Run(Calc(3, 0.3, 0, 1, 500, false)), c, "after");
    }

    [Fact]
    public void Interior_Alpha_Is_Stamped_Once_On_The_Finished_Frame()
    {
        // It multiplies the in-set alpha: run per masked pass it would compound.
        var off = Calc(4, 0, 0, 1, 1000, false); off.InteriorAlpha = 128; Run(off);
        var on = Calc(4, 0, 0, 1, 1000, true); on.InteriorAlpha = 128; Run(on);
        Assert.True(on.Pass.FilledPixels > 0);
        Assert.Equal(0, Compare(off, on, 1000).Wrong);
        Assert.Contains(on.ColorBuffer, c => c >> 24 == 128);   // precondition: the stamp ran
    }

    [Fact]
    public void An_Adaptive_Frame_Skips_On_Its_First_Sample_And_Masks_The_Others()
    {
        uint[] Aa(bool skip, out SupersampleStats st)
        {
            var c = Calc(2, -0.75, 0, 1, 500, skip);
            c.AdaptiveAa = new AdaptiveAa { Enabled = true };
            Run(c);
            Assert.Equal(skip, c.Pass.Passes > 0);
            st = Supersampling.AccumulateAlt(c, 4, CancellationToken.None, histogramEq: 0);
            Assert.Equal(0, c.Pass.Passes);   // the last sample ran over the mask alone
            return c.ColorBuffer.Take(W * H).ToArray();
        }
        var off = Aa(false, out var sOff);
        var on = Aa(true, out var sOn);
        Assert.Equal(sOff.Marked, sOn.Marked);
        Assert.InRange(sOn.Marked, 1, W * H - 1);
        Assert.Equal(off, on);
    }

    // ── Batch parity ───────────────────────────────────────────────────────────

    private static readonly FractalType[] Types =
        { FractalType.GeneratedMandelbrotZ2, FractalType.GeneratedMandelbrotZ3, FractalType.GeneratedMandelbrotZ4, FractalType.GeneratedMandelbrotZ5 };

    [Fact]
    public void The_Snapshot_Param_And_Command_Builder_Carry_The_Option()
    {
        foreach (var type in Types)
        {
            Assert.Null(RegionFractalParams.Snapshot(type, new FractalParameters())?.SolidRegionSkip);
            var p = new FractalParameters { SolidRegionSkip = true, SolidRegionAuto = false };
            var kv = RegionFractalParams.Snapshot(type, p)!.ToKeyValues();
            string cmd = FracturingFog.Cli.BatchCommandBuilder.Build(new FracturingFog.Cli.BatchCommandSnapshot { Fractal = type, Parameters = p, FamilyParams = kv });
            Assert.Contains("SolidRegionSkip=", cmd);
            Assert.Contains("SolidRegionAuto=", cmd);
            var args = new List<string> { "--x", "0", "--y", "0", "--zoom", "1", "--out", "o.png" };
            foreach (var e in kv) { args.Add(FracturingFog.Batch.BatchFlags.Param); args.Add(e.Key + "=" + e.Value); }
            Assert.True(FracturingFog.Batch.BatchOptions.TryParse(args.ToArray(), 0, out var opts, out var err), err);
            var overlay = RegionFractalParams.FromKeyValues(opts.Params, type, out var error);
            Assert.True(overlay != null, error);
            var q = new FractalParameters();
            overlay!.ApplyTo(q);
            Assert.True(q.SolidRegionSkip && !q.SolidRegionAuto, type.ToString());
            RegionFractalParams.ResetFamilyToDefaults(type, q);
            Assert.True(!q.SolidRegionSkip && q.SolidRegionAuto, type.ToString());
        }
        // Not where it does nothing.
        Assert.Null(RegionFractalParams.Snapshot(FractalType.GeneratedTricorn, new FractalParameters { SolidRegionSkip = true, AdaptiveAa = true })?.SolidRegionSkip);
    }

    [Fact]
    public void The_Poster_Hands_The_Setting_To_The_Calculator()
    {
        foreach (var type in Types)
            foreach (bool skip in new[] { true, false })
            {
                var c = FracturingFog.Imaging.PosterRenderer.BuildCaptureCalculator(new FracturingFog.Imaging.PosterRequest
                {
                    FractalType = type, Width = W, Height = H, CenterX = type == FractalType.GeneratedMandelbrotZ2 ? -0.75 : 0, Zoom = 1, MaxIterations = 500,
                    Quality = QualityPreset.Standard, ColorMap = new HsvPalette(),
                    FractalParameters = new FractalParameters { SolidRegionSkip = skip, SolidRegionAuto = false, InteriorAlpha = 77 }, Path = string.Empty,
                });
                var g = Assert.IsAssignableFrom<IGeneratedCalculator>(c);
                Run(g);
                Assert.Equal(skip, g.Pass.FilledPixels > 0);
                Assert.Equal(77, g.InteriorAlpha);
            }
    }

    [Fact]
    public void The_View_Model_Shows_It_For_The_Polynomials()
    {
        static bool Shows(FractalType t) => new FracturingFog.UI.Avalonia.ViewModels.FractalParamsViewModel(t, new FractalParameters()).HasSolidRegionSkip;
        foreach (var t in Types) Assert.True(Shows(t), t.ToString());
        foreach (var t in new[] { FractalType.GeneratedTricorn, FractalType.GeneratedBurningShip, FractalType.UserEquation, FractalType.TearDrop })
            Assert.False(Shows(t), t.ToString());
        // The capability list is what the built-in calculators say of themselves.
        foreach (var t in Enum.GetValues<FractalType>())
        {
            if (!t.ToString().StartsWith("Generated", StringComparison.Ordinal)) continue;
            var g = (IGeneratedCalculator)FracturingFog.Imaging.PosterRenderer.BuildCaptureCalculator(new FracturingFog.Imaging.PosterRequest
            {
                FractalType = t, Width = 8, Height = 8, Zoom = 1, MaxIterations = 10, Quality = QualityPreset.Standard,
                ColorMap = new HsvPalette(), FractalParameters = new FractalParameters(), Path = string.Empty,
            })!;
            Assert.Equal(g.SolidRegionsFit, SolidRegionCapabilities.Supports(t));
        }
    }
}
