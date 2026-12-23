// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;

using FracturingFog.Batch;
using FracturingFog.Calculators;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

// #2267 — per-category colours and the legend. Every family is rendered through the export's own
// calculator factory and compared, pixel by pixel, with the colours asked for; the legend is compared
// with a separate count of the calculator's buffer.
[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2267CategoryColoursTests
{
    private static readonly uint[] Asked = { 0xFF102030, 0xFF405060, 0xFF708090, 0xFFA0B0C0, 0xFFD0E0F0, 0xFF0A1B2C, 0xFF3D4E5F, 0xFF607182 };
    private static readonly string List = string.Join(",", Asked.Select(UserSystemFatePalette.Hex));

    private static IFractalCalculator Render(FractalType t, FractalParameters p, IColorMap? map = null, double zoom = 1.0, int w = 48, int h = 32, int iters = 96)
    {
        // The ring's default frame has no launch in its fates view: take the preset's.
        var at = t == FractalType.BlackHoleRingOrbits ? FractalRegionLibrary.Instance.BuiltIns.First(r => r.FractalType == t && r.Params?.BhRingView == (int)BlackHoleRingView.Fates) : null;
        var c = PosterRenderer.BuildCaptureCalculator(new PosterRequest
        {
            CenterX = at?.CenterX ?? 0, CenterY = at?.CenterY ?? 0,
            Width = w, Height = h, FractalType = t, FractalParameters = p, Zoom = at?.Zoom ?? zoom, MaxIterations = iters,
            Quality = QualityPreset.Standard, ColorMap = map ?? new HsvPalette(),
        })!;
        c.Calculate(TestContext.Current.CancellationToken);
        return c;
    }

    // Category per pixel: >= 0 the category, -1 none, below: not counted.
    private static int[] CategoriesOf(IFractalCalculator c) => c switch
    {
        NewtonCalculator n => n.BasinBuffer,
        HalleyCalculator n => n.BasinBuffer,
        SecantCalculator n => n.BasinBuffer,
        HenonHeilesCalculator n => n.ExitBuffer.Select(g => (int)g).ToArray(),
        BlackHoleShadowCalculator n => n.FateBuffer.Select(g => (int)g).ToArray(),
        _ => ((sbyte[])((dynamic)c).GateBuffer).Select(g => (int)g).ToArray(),
    };

    public static TheoryData<FractalType, double, string> Families => new()
    {
        { FractalType.Newton, 1.0, "" }, { FractalType.Nova, 1.0, "" }, { FractalType.Halley, 1.0, "" }, { FractalType.Secant, 1.0, "" },
        { FractalType.ChaoticBilliard, 1.0, "" }, { FractalType.HenonHeilesBasins, 1.0, "" },
        { FractalType.ThreeBodyBasins, 1.0, "" }, { FractalType.ThreeBodyBasins, 1.0, "L" },
        { FractalType.SpinningBinaryBasins, 1.0, "" }, { FractalType.MixmasterBasins, 1.0, "" },
        { FractalType.MagnetisedBlackHole, 1.0, "" }, { FractalType.BlackHoleRingOrbits, 1.0, "F" },
        { FractalType.UserPotentialBasins, 1.0, "" }, { FractalType.UserHamiltonianBasins, 1.0, "" },
        { FractalType.MirrorSpheres, 1.0, "" }, { FractalType.BlackHoleShadow, 0.14, "" },
    };

    private static FractalParameters Params(FractalType t, string view)
    {
        var p = new FractalParameters { SpinBinMaxOrbits = 4, BhRingFateTime = 300, BilliardMuteMisses = false, MirrorSpheresMuteMisses = false };
        if (view == "L") p.ThreeBodyView = ThreeBodyView.LagrangeBasins;
        if (view == "F")
        {
            FractalRegionLibrary.Instance.BuiltIns.First(r => r.FractalType == t && r.Params?.BhRingView == (int)BlackHoleRingView.Fates).ApplyFamilyParams(p);
            p.BhRingFateTime = 3000;
        }
        return p;
    }

    [Theory]
    [MemberData(nameof(Families))]
    public void The_Asked_Colours_Are_On_Their_Categories_Exactly_Whatever_The_Theme(FractalType type, double zoom, string view)
    {
        foreach (IColorMap map in new IColorMap[] { new HsvPalette(), new BilliardGatesShadedMap(), new NewtonBasinShadedMap() })
        {
            var p = Params(type, view);
            var before = Render(type, p, map, zoom);
            uint[] plain = (uint[])before.ColorBuffer.Clone();
            p.CategoryColors = List;
            p.CategoryShade = 0;
            var c = Render(type, p, map, zoom);
            int[] cat = CategoriesOf(c);
            Assert.Equal(CategoriesOf(before), cat);   // colours only
            var seen = new HashSet<int>();
            for (int i = 0; i < cat.Length; i++)
            {
                if (cat[i] >= 0) { seen.Add(cat[i]); Assert.Equal(Asked[cat[i]], c.ColorBuffer[i]); }
                else Assert.Equal(plain[i], c.ColorBuffer[i]);
            }
            Assert.True(seen.Count >= 2, $"{type}: only {seen.Count} categories in the frame");
        }
    }

    [Theory]
    [MemberData(nameof(Families))]
    public void Giving_A_Category_Its_Default_Colour_Changes_Nothing(FractalType type, double zoom, string view)
    {
        if (type is FractalType.Newton or FractalType.Nova or FractalType.Halley or FractalType.Secant) return;   // hues, not a fixed palette
        var p = Params(type, view);
        uint[] plain = (uint[])Render(type, p, null, zoom).ColorBuffer.Clone();
        p.CategoryColors = "#E69F00,#56B4E9,#009E73,#F0E442,#0072B2,#D55E00,#CC79A7";   // Okabe-Ito, the families' own
        if (type == FractalType.BlackHoleShadow) p.CategoryColors = "#E69F00,#56B4E9";   // the holes: escaped rays draw the delay, not a colour
        Assert.Equal(plain, Render(type, p, null, zoom).ColorBuffer);
    }

    [Theory]
    [MemberData(nameof(Families))]
    public void The_Legend_Counts_The_Frame(FractalType type, double zoom, string view)
    {
        var p = Params(type, view);
        p.CategoryColors = "," + UserSystemFatePalette.Hex(Asked[1]);   // category 1 only
        var c = Render(type, p, null, zoom);
        var frame = CategoryLegend.Of(c, type, p)!;
        int[] cat = CategoriesOf(c);
        long total = cat.Count(k => k >= -1);
        Assert.Equal((type, "CategoryColors", "pixels", total), (frame.Type, frame.Key, frame.Unit, frame.Total));
        Assert.Equal(1.0, frame.Rows.Sum(frame.ShareOf), 12);
        foreach (var r in frame.Rows) Assert.Equal(cat.Count(k => k == r.Index), r.Count);
        Assert.Equal(-1, frame.Rows[^1].Index);
        Assert.Equal((Asked[1], true), (frame.Rows[1].Colour, frame.Rows[1].Custom));
        Assert.False(frame.Rows[0].Custom);
        Assert.Equal(frame.Rows.Count, frame.Rows.Select(r => r.Name).Distinct().Count());
    }

    [Fact]
    public void The_Adaptive_Recolour_Keeps_The_Root_Colours()
    {
        var p = new FractalParameters { CategoryColors = List, CategoryShade = 0 };
        foreach (var t in new[] { FractalType.Newton, FractalType.Nova, FractalType.Halley, FractalType.Secant })
        {
            dynamic c = Render(t, p);
            uint[] before = (uint[])((uint[])c.ColorBuffer).Clone();
            c.ApplyHistogramEqualization(1.0);
            int[] cat = CategoriesOf(c);
            Assert.Equal(before, (uint[])c.ColorBuffer);
            Assert.Contains(cat, k => k > 0);
        }
    }

    [Fact]
    public void Billiard_Rays_Take_The_Gate_Colours_And_Count_Rays()
    {
        var p = new FractalParameters { BilliardRaysColorSource = BilliardRayColorSource.Gate, CategoryColors = List };
        var scene = BilliardScene.Build(p);
        foreach (IColorMap map in new IColorMap[] { new HsvPalette(), new BilliardGatesMap() })
        {
            var tint = BilliardRaysCalculator.TintOf(BilliardRayColorSource.Gate, scene, map, scene.Launch(0.3, 0.2), Array.Empty<BilliardPoint>());
            int gate = scene.Launch(0.3, 0.2).GateId;
            Assert.True(gate >= 0);
            Assert.Equal((((Asked[gate] >> 16) & 255) / 255.0, ((Asked[gate] >> 8) & 255) / 255.0, (Asked[gate] & 255) / 255.0), (tint.C0, tint.C1, tint.C2));
        }
        var c = (BilliardRaysCalculator)Render(FractalType.BilliardRays, p);
        var frame = CategoryLegend.Of(c, FractalType.BilliardRays, p)!;
        Assert.Equal(("rays", (long)c.LastRaysDrawn), (frame.Unit, frame.Total));
        Assert.Equal(Asked[0], frame.Rows[0].Colour);
    }

    // ── Prime bands ────────────────────────────────────────────────────────────────────────────

    private static bool Prime(int n)
    {
        for (int d = 2; d * d <= n; d++) if (n % d == 0) return false;
        return n > 1;
    }

    private static int[] Escapes(object c) => c is MandelbrotCalculator m ? m.IterationBuffer : ((EscapeTimeCalculator)c).IterationBuffer;
    private static uint[] Pixels(object c) => c is MandelbrotCalculator m ? m.ColorBuffer : ((EscapeTimeCalculator)c).ColorBuffer;

    private static object Escape(FractalType t, FractalParameters p, IColorMap map)
    {
        if (t != FractalType.Mandelbrot) return Render(t, p, map, 1.0, 64, 48, 200);
        var c = new MandelbrotCalculator(64, 48) { CenterX = -0.6, Zoom = 1, MaxIterations = 200, ColorMap = CategoryThemes.With(map, p) };
        c.Calculate(TestContext.Current.CancellationToken);
        return c;
    }

    public static TheoryData<FractalType, PrimeBandModulus?> PrimeThemes => new()
    {
        { FractalType.Mandelbrot, null }, { FractalType.Julia, null }, { FractalType.Mandelbrot, PrimeBandModulus.Mod4 },
        { FractalType.Mandelbrot, PrimeBandModulus.Mod6 }, { FractalType.BurningShip, PrimeBandModulus.Single },
    };

    private static IColorMap PrimeTheme(PrimeBandModulus? mod) => mod is not { } m ? new PrimeEscapeGoldCyanMap()
        : new DataDrivenPrimeBands(new ColorThemeData { Name = "t", Kind = ColorThemeKind.PrimeBands, PrimeModulus = m,
            Stops = { new ColorStopData { Position = 0, R = 10, G = 20, B = 30 }, new ColorStopData { Position = 1, R = 200, G = 210, B = 220 } } });

    [Theory]
    [MemberData(nameof(PrimeThemes))]
    public void Prime_Bands_Take_The_Regions_Colours(FractalType type, PrimeBandModulus? mod)
    {
        var map = PrimeTheme(mod);
        var plain = Escape(type, new FractalParameters(), map);
        var p = new FractalParameters { PrimeBandColors = "#102030,,#708090" };   // class A and special; B keeps the theme's
        var c = Escape(type, p, map);
        int[] n = Escapes(c);
        uint[] was = Pixels(plain), now = Pixels(c);
        Assert.Equal(Escapes(plain), n);
        var counts = new long[3];
        long others = 0;
        for (int i = 0; i < n.Length; i++)
        {
            if (n[i] >= 200) { Assert.Equal(was[i], now[i]); continue; }
            int k = !Prime(n[i]) ? -1 : n[i] == 2 ? 2 : mod == PrimeBandModulus.Mod6 ? (n[i] == 3 ? 2 : n[i] % 6 == 1 ? 0 : 1)
                : mod == PrimeBandModulus.Single ? 0 : n[i] % 4 == 1 ? 0 : 1;
            if (k < 0) others++; else counts[k]++;
            Assert.Equal(k is 0 or 2 ? Asked[k] : was[i], now[i]);
        }
        var frame = CategoryLegend.Of(c, type, p)!;
        Assert.Equal("PrimeBandColors", frame.Key);
        Assert.Equal(others, frame.Rows[^1].Count);
        foreach (var r in frame.Rows.SkipLast(1)) Assert.Equal((counts[r.Index], r.Index != 1), (r.Count, r.Custom));
        Assert.Equal(1.0, frame.Rows.Sum(frame.ShareOf), 12);
        Assert.True(counts[0] > 0 && others > 0);
    }

    [Fact]
    public void The_Prime_Themes_Shader_Follows_Its_Colours()
    {
        var map = new PrimeEscapeGoldCyanMap();
        string id = map.PaletteId, body = map.HlslPaletteBody;
        var own = (PrimeEscapeGoldCyanMap)CategoryThemes.With(map, new FractalParameters { PrimeBandColors = "#102030,#405060,#708090" });
        Assert.NotEqual(id, own.PaletteId);
        foreach (uint c in Asked.Take(3))   // the shader rounds c * 255 back to the same byte
            Assert.Contains(FormattableString.Invariant($"float3({((c >> 16) & 255) / 255.0:0.0########}, {((c >> 8) & 255) / 255.0:0.0########}, {(c & 255) / 255.0:0.0########})"), own.HlslPaletteBody);
        Assert.DoesNotContain("float3(1.0, 0.8, 0.0)", own.HlslPaletteBody);
        // The shared theme is untouched, the same settings give the same copy, and clearing gives the theme back.
        Assert.Equal((id, body), (map.PaletteId, map.HlslPaletteBody));
        Assert.Same(own, CategoryThemes.With(own, new FractalParameters { PrimeBandColors = "#102030,#405060,#708090" }));
        Assert.Same(map, CategoryThemes.With(own, new FractalParameters()));
        var hsv = new HsvPalette();
        Assert.Same(hsv, CategoryThemes.With(hsv, new FractalParameters { PrimeBandColors = "#102030" }));
    }

    // ── Cycle Period ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Periods_Take_The_Regions_Colours()
    {
        var map = new CyclePeriodMap();
        var plain = (MandelbrotCalculator)Escape(FractalType.Mandelbrot, new FractalParameters(), map);
        var p = new FractalParameters { PeriodColors = List.Substring(0, 23), CategoryShade = 0 };   // periods 1-3
        var c = (MandelbrotCalculator)Escape(FractalType.Mandelbrot, p, map);
        var counts = new Dictionary<int, long>();
        for (int i = 0; i < c.ColorBuffer.Length; i++)
        {
            if (c.IterationBuffer[i] < 200) { Assert.Equal(plain.ColorBuffer[i], c.ColorBuffer[i]); continue; }
            int period = c.InteriorPeriodBuffer[i];
            counts[period] = counts.GetValueOrDefault(period) + 1;
            if (period is >= 1 and <= 3) Assert.Equal(Asked[period - 1], c.ColorBuffer[i]);
        }
        Assert.True(counts[1] > 0 && counts[2] > 0 && counts[3] > 0);
        var frame = CategoryLegend.Of(c, FractalType.Mandelbrot, p)!;
        Assert.Equal(("PeriodColors", counts.Values.Sum()), (frame.Key, frame.Total));
        foreach (var r in frame.Rows.Where(r => r.Index >= 0)) Assert.Equal((counts[r.Index + 1], r.Index < 3), (r.Count, r.Custom));
        Assert.Equal(1.0, frame.Rows.Sum(frame.ShareOf), 12);
        Assert.True(frame.Rows.Count <= CategoryLegend.MaxRows + 2);
        Assert.Null(CategoryLegend.Of(Escape(FractalType.Mandelbrot, p, new HsvPalette()), FractalType.Mandelbrot, p));
    }

    // ── Keys ───────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(FractalType.Newton)]
    [InlineData(FractalType.Nova)]
    [InlineData(FractalType.Halley)]
    [InlineData(FractalType.Secant)]
    [InlineData(FractalType.ChaoticBilliard)]
    [InlineData(FractalType.BilliardRays)]
    [InlineData(FractalType.BlackHoleShadow)]
    [InlineData(FractalType.HenonHeilesBasins)]
    [InlineData(FractalType.ThreeBodyBasins)]
    [InlineData(FractalType.SpinningBinaryBasins)]
    [InlineData(FractalType.MixmasterBasins)]
    [InlineData(FractalType.MagnetisedBlackHole)]
    [InlineData(FractalType.BlackHoleRingOrbits)]
    [InlineData(FractalType.UserPotentialBasins)]
    [InlineData(FractalType.UserHamiltonianBasins)]
    [InlineData(FractalType.MirrorSpheres)]
    [InlineData(FractalType.Mandelbrot)]
    [InlineData(FractalType.BurningShip)]
    public void The_Keys_Round_Trip(FractalType type)
    {
        bool own = CategoryColourFamilies.Has(type);
        var p = new FractalParameters { PrimeBandColors = "#102030,,#708090", PeriodColors = "#A0B0C0", CategoryShade = 0.25 };
        if (own) { p.CategoryColors = ",#405060"; p.CategoryColorsFamily = CategoryColourFamilies.Of(type); }
        (string, string, string, double) Of(FractalParameters q) => (q.CategoryColorsFor(type), q.PrimeBandColors, q.PeriodColors, q.CategoryShade);

        var snap = RegionFractalParams.Snapshot(type, p)!;
        var region = System.Text.Json.JsonSerializer.Deserialize<FractalRegion>(System.Text.Json.JsonSerializer.Serialize(new FractalRegion { FractalType = type, Params = snap }))!;
        var loaded = new FractalParameters();
        region.FractalType = type;
        region.ApplyFamilyParams(loaded);
        Assert.Equal(Of(p), Of(loaded));
        Assert.Equal(Of(p), Of(p.Clone()));

        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { Fractal = type, Parameters = p, FamilyParams = snap.ToKeyValues() });
        Assert.DoesNotContain(report.Gaps, g => g.Contains("Color", StringComparison.Ordinal) || g.Contains("Category", StringComparison.Ordinal));
        Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var o, out var err), err);
        var q = new FractalParameters();
        RegionFractalParams.FromKeyValues(o.Params, type, out var perr)!.ApplyTo(q);
        Assert.Null(perr);
        Assert.Equal(Of(p), Of(q));

        // Nothing at the defaults; recalling such a region clears what was live.
        var bare = RegionFractalParams.Snapshot(type, new FractalParameters())?.ToKeyValues() ?? new List<KeyValuePair<string, string>>();
        Assert.DoesNotContain(bare, kv => kv.Key is "CategoryColors" or "CategoryShade" or "PrimeBandColors" or "PeriodColors");
        new FractalRegion { FractalType = type }.ApplyFamilyParams(loaded);
        Assert.Equal(Of(new FractalParameters()), Of(loaded));
    }

    [Fact]
    public void One_Familys_Colours_Do_Not_Reach_The_Next()
    {
        var p = new FractalParameters();
        new FractalRegion { FractalType = FractalType.Newton, Params = new RegionFractalParams { CategoryColors = List } }.ApplyFamilyParams(p);
        Assert.Equal(List, p.CategoryColorsFor(FractalType.Halley));   // roots too
        foreach (var t in Enum.GetValues<FractalType>())
            if (t is not (FractalType.Newton or FractalType.Halley or FractalType.Secant)) Assert.Equal("", p.CategoryColorsFor(t));
        Assert.Null(RegionFractalParams.Snapshot(FractalType.ChaoticBilliard, p)!.CategoryColors);
    }

    // ── The form ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_Legend_Rows_Edit_The_Keys()
    {
        var p = new FractalParameters { CategoryColors = "#FFFFFF", CategoryColorsFamily = "gates" };   // left by another type
        var vm = new FractalParamsViewModel(FractalType.Newton, p);
        Assert.False(vm.HasCategories);
        var c = Render(FractalType.Newton, p);
        vm.ShowCategories(CategoryLegend.Of(c, FractalType.Newton, p));
        Assert.True(vm.HasCategories && vm.CategoryHasShade);
        Assert.Equal(CategoryLegend.Of(c, FractalType.Newton, p)!.Rows.Select(r => r.Name), vm.Categories.Select(r => r.Name));
        Assert.All(vm.Categories, r => Assert.False(r.IsCustom));
        Assert.False(vm.Categories[^1].CanRecolour);

        var row = vm.Categories[1];
        row.SetColour("#405060");
        Assert.Equal((",#405060", "roots"), (p.CategoryColors, p.CategoryColorsFamily));
        c = Render(FractalType.Newton, p);
        vm.ShowCategories(CategoryLegend.Of(c, FractalType.Newton, p));
        Assert.Same(row, vm.Categories[1]);   // updated in place
        Assert.Equal((0xFF405060u, true), (row.Colour, row.IsCustom));
        Assert.EndsWith(" %", row.ShareText);

        vm.CategorySharedPaletteCommand.Execute().Subscribe();
        Assert.Equal(string.Join(",", Enumerable.Range(0, vm.Categories.Count - 1).Select(k => UserSystemFatePalette.Hex(UserSystemFatePalette.DefaultFor(k)))), p.CategoryColors);
        vm.CategoryShade = 0.5;
        Assert.Equal(0.5, p.CategoryShade);
        vm.CategoryResetCommand.Execute().Subscribe();
        Assert.Equal(("", 1.0), (p.CategoryColors, p.CategoryShade));

        vm.ShowCategories(CategoryLegend.Of(c, FractalType.ChaoticBilliard, p) is { } f ? f with { Type = FractalType.ChaoticBilliard } : null);
        Assert.True(vm.HasCategories);   // another type's frame is not this form's
        vm.ShowCategories(null);
        Assert.False(vm.HasCategories);
    }
}
