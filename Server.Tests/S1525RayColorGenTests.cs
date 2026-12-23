// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Linq;

using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;

using Xunit;

namespace FracturingFog.Server.Tests;

// #1525 — Billiard Rays' per-pixel aggregates as ColorGen inputs. A program writes one input into the 24
// colour bits; the value is compared with what the built-in mode of the same name accumulates.
public sealed class S1525RayColorGenTests
{
    private const int W = 64, H = 48, N = W * H;

    private static InterpretedOutcomeColorMap Theme(string src)
    {
        var map = InterpretedColorMap.TryCreate(src, null, out var err);
        Assert.Null(err);
        return Assert.IsType<InterpretedOutcomeColorMap>(map);
    }

    // Reads rayDensity too, so the pixel is the program's colour with nothing blended in.
    private static IColorMap Encode(string input, double lo, double hi)
        => Theme(FormattableString.Invariant($"let v = saturate(({input} + 0 * rayDensity - ({lo})) / ({hi} - ({lo}))) * 0.99999; let a = v * 256; let b = fract(a) * 256; let c = fract(b) * 256; return rgb(floor(a) / 255, floor(b) / 255, floor(c) / 255);"));

    private static double[] Decode(BilliardRaysCalculator c, double lo, double hi)
        => c.ColorBuffer.Select(p => lo + (hi - lo) * ((p & 0xFFFFFF) + 0.5) / (1 << 24) / 0.99999).ToArray();

    private static FractalParameters Params(BilliardRayMode mode = BilliardRayMode.Paths) => new()
    {
        BilliardRaysCount = 3000, BilliardRaysAngleCount = 3, BilliardRaysMode = mode, BilliardRaysShowDisks = false,
    };

    // Rendered as the export and the batch do.
    private static BilliardRaysCalculator Render(FractalParameters p, IColorMap map)
    {
        var c = (BilliardRaysCalculator)PosterRenderer.BuildCaptureCalculator(new PosterRequest
        {
            Width = W, Height = H, FractalType = FractalType.BilliardRays, FractalParameters = p, Zoom = 0.6, MaxIterations = 256,
            Quality = QualityPreset.Standard, ColorMap = map,
        })!;
        c.Calculate(TestContext.Current.CancellationToken);
        return c;
    }

    private static void Same(double[] expected, Func<int, bool> defined, string input, FractalParameters p, double lo = 0, double hi = 1)
    {
        var got = Decode(Render(p, Encode(input, lo, hi)), lo, hi);
        int seen = 0;
        for (int i = 0; i < N; i++)
            if (defined(i))
            {
                seen++;
                Assert.True(Math.Abs(expected[i] - got[i]) <= (hi - lo) * 2e-6, $"{input} at {i}: {got[i]}, built-in {expected[i]}");
            }
        Assert.True(seen > 100, $"{input}: only {seen} pixels compared");
    }

    [Theory]
    [InlineData("rayBounces", BilliardRayColorSource.Bounces)]
    [InlineData("rayPath", BilliardRayColorSource.PathLength)]
    [InlineData("timeNorm", BilliardRayColorSource.PathLength)]
    [InlineData("rayEntry", BilliardRayColorSource.EntryAngle)]
    [InlineData("rayExit", BilliardRayColorSource.ExitAngle)]
    public void The_Means_Are_The_Colour_Sources_Own(string input, BilliardRayColorSource source)
    {
        var p = Params();
        p.BilliardRaysColorSource = source;
        var built = Render(p, new HsvPalette());
        var mean = built.Tint0.Zip(built.TintWeight, (s, w) => w > 0 ? s / w : 0).ToArray();
        Assert.True(mean.Distinct().Count() > 100);
        // The theme takes the place of the colour source: the setting no longer matters.
        p.BilliardRaysColorSource = BilliardRayColorSource.Gate;
        Same(mean, i => built.TintWeight[i] > 0, input, p);
    }

    [Fact]
    public void The_Density_Is_The_Built_In_Brightness()
    {
        var built = Render(Params(), new HsvPalette());
        Same(built.SmoothBuffer.Select(v => (double)v).ToArray(), i => built.Density[i] > 0, "rayDensity", Params());
    }

    [Fact]
    public void The_Gate_Mix_Matches_A_Render_With_Pure_Gate_Colours()
    {
        // Gates red, green and blue: the three tint sums are the three gates' ray lengths.
        var p = Params();
        p.BilliardRaysColorSource = BilliardRayColorSource.Gate;
        p.CategoryColors = "#FF0000,#00FF00,#0000FF";
        var built = Render(p, new HsvPalette());
        Assert.Equal(0, built.LastGateRays[0]);   // nothing trapped, so the three shares add up to 1
        var share = new double[N];
        var gate = new double[N];
        for (int i = 0; i < N; i++)
        {
            double[] t = { built.Tint0[i], built.Tint1[i], built.Tint2[i] };
            gate[i] = Array.IndexOf(t, t.Max());
            share[i] = built.TintWeight[i] > 0 ? t.Max() / built.TintWeight[i] : 0;
        }
        bool Clear(int i) => built.TintWeight[i] > 0 && new[] { built.Tint0[i], built.Tint1[i], built.Tint2[i] }.OrderByDescending(v => v).ToArray() is var t && t[0] - t[1] > 1e-4 * t[0];
        Assert.True(share.Count(s => s is > 0 and < 0.9) > 50);
        Assert.Equal(3, gate.Where((_, i) => Clear(i)).Distinct().Count());
        Same(share, i => built.TintWeight[i] > 0, "rayGateShare", Params());
        Same(gate, Clear, "fate", Params(), -1, 7);
        Same(gate, Clear, "gateId", Params(), -1, 7);
        Same(Enumerable.Repeat(3.0, N).ToArray(), i => built.TintWeight[i] > 0, "fateCount", Params(), -1, 7);
    }

    [Theory]
    [InlineData(BilliardCrossingValue.Count)]
    [InlineData(BilliardCrossingValue.DeltaN)]
    [InlineData(BilliardCrossingValue.Angle)]
    public void Crossings_Match_The_Crossing_Mode_In_Every_Mode(BilliardCrossingValue value)
    {
        var p = Params(BilliardRayMode.Both);
        p.BilliardRaysCrossingValue = value;
        var built = Render(p, new HsvPalette());
        double most = built.CrossCount.Max() + 1;
        foreach (var mode in new[] { BilliardRayMode.Both, BilliardRayMode.Crossings, BilliardRayMode.Paths })
        {
            p.BilliardRaysMode = mode;
            Same(built.CrossCount, i => built.CrossCount[i] > 0, "rayCrossings", p, 0, most);
            Same(built.CrossSum.Zip(built.CrossCount, (s, c) => c > 0 ? s / c : 0).ToArray(), i => built.CrossCount[i] > 0, "rayCrossValue", p, -64, 64);
        }
    }

    [Theory]
    [InlineData(BilliardDivergenceValue.GateChange)]
    [InlineData(BilliardDivergenceValue.BounceDifference)]
    public void Divergences_Match_The_Divergence_Mode(BilliardDivergenceValue value)
    {
        var p = Params(BilliardRayMode.DivergenceOverPaths);
        p.BilliardRaysDivergenceValue = value;
        var built = Render(p, new HsvPalette());
        double pitch = FracturingFog.ViewState.ViewCamera.PixelPitch(W, H, 0.6), most = built.DivCount.Max() / pitch + 1;
        foreach (var mode in new[] { BilliardRayMode.DivergenceOverPaths, BilliardRayMode.Divergence, BilliardRayMode.Paths })
        {
            p.BilliardRaysMode = mode;
            Same(built.DivCount.Select(v => v / pitch).ToArray(), i => built.DivCount[i] > 0, "rayDivergences", p, 0, most);
            Same(built.DivSum.Zip(built.DivCount, (s, c) => c > 0 ? s / c : 0).ToArray(), i => built.DivCount[i] > 0, "rayDivergeValue", p, -64, 64);
        }
    }

    [Fact]
    public void A_Theme_That_Leaves_The_Density_Alone_Is_Faded_Like_A_Colour_Source()
    {
        // A constant colour through the theme and through the Gate source (every gate that colour).
        var p = Params(BilliardRayMode.Both);
        var themed = Render(p, Theme("return rgb(1, 0.6 + 0 * fate, 0.2);"));
        p.BilliardRaysColorSource = BilliardRayColorSource.Gate;
        p.CategoryColors = "#FF9933,#FF9933,#FF9933";
        var built = Render(p, new HsvPalette());
        Assert.Equal(built.SmoothBuffer, themed.SmoothBuffer);   // the relief height is the mode's
        int Off(uint a, uint b) => Enumerable.Range(0, 3).Max(k => Math.Abs((int)((a >> (8 * k)) & 255) - (int)((b >> (8 * k)) & 255)));
        // Background aside (each theme's own), at most the rounding of the averaged gate colour.
        uint bg = themed.ColorBuffer[Array.FindIndex(themed.Density, d => d <= 0)], builtBg = built.ColorBuffer[Array.FindIndex(built.Density, d => d <= 0)];
        Assert.Equal(builtBg, bg);
        Assert.All(Enumerable.Range(0, N), i => Assert.True(Off(built.ColorBuffer[i], themed.ColorBuffer[i]) <= 1, $"pixel {i}"));
    }

    [Fact]
    public void Trapped_Rays_Win_Only_Where_They_Have_The_Most_Length()
    {
        // Few bounces allowed: rays that would bounce again count as trapped.
        var p = Params();
        p.BilliardMaxBounces = 8;
        p.BilliardRaysMinBounces = 7;
        p.BilliardRaysCount = 60_000;
        p.BilliardRaysColorSource = BilliardRayColorSource.Gate;
        p.CategoryColors = "#000000,#000000,#000000";   // only the trapped colour is left in the sums
        p.BilliardSeparation = 1.2;
        var built = Render(p, new HsvPalette());
        Assert.True(built.LastGateRays[0] > 0);
        double tr = ((BilliardRaysCalculator.TrappedColor >> 16) & 255) / 255.0;
        var trapped = built.Tint0.Zip(built.TintWeight, (s, w) => w > 0 ? s / w / tr : 0).ToArray();
        var fate = Decode(Render(p, Encode("fate", -1, 7)), -1, 7);
        Assert.Contains(trapped, t => t > 0.51);
        for (int i = 0; i < N; i++)
        {
            if (built.TintWeight[i] <= 0) continue;
            if (trapped[i] > 0.51) Assert.Equal(-1, fate[i], 1e-3);
            if (trapped[i] < 0.24) Assert.True(fate[i] > -0.5);   // some gate has more than a third of the rest
        }
    }

    [Fact]
    public void Other_Types_Read_Zero_As_For_The_Billiard_Inputs()
    {
        foreach (string name in new[] { "rayDensity", "rayBounces", "rayPath", "rayEntry", "rayExit", "rayGateShare", "rayCrossings", "rayCrossValue", "rayDivergences", "rayDivergeValue" })
        {
            var map = Theme($"return rgb({name} > 0 || {name} < 0 ? 1 : 0, 0, 0);");
            Assert.Equal(0xFF000000u, unchecked((uint)map.Map(40f, 0.5f, 100)));
            Assert.Equal(0xFF000000u, unchecked((uint)map.MapBilliard(1, 3, 5, 100, 0.5f)));
            Assert.False(FracturingFog.ColorGen.ColorGenApi.Generate($"return rgb({name}, 0, 0);", "Rays").Ok);
        }
    }
}
