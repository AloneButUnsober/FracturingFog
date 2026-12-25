// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2130 — equations as the maps of a flame.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2130FlameEquationTests(ITestOutputHelper output)
{
    private const int W = 320, H = 240;
    private const uint Bg = 0xFF000000u;

    private static FlameRenderer Draw(Action<FractalParameters> set, double zoom = 1, int samples = 1_000_000)
    {
        var p = new FractalParameters { FlameIterations = samples };
        set(p);
        var f = new FlameRenderer(W, H) { Zoom = zoom, FractalParameters = p };
        f.Calculate(CancellationToken.None);
        return f;
    }

    private static bool[] Lit(FlameRenderer f) => f.ColorBuffer.Select(c => c != f.ColorMap.InSetColor).ToArray();
    private static bool LitNear(bool[] lit, Complex z, double zoom = 1, int r = 1)
    {
        double s = 3.5 / W / zoom;
        int x = (int)Math.Floor(z.Real / s + W * 0.5), y = (int)Math.Floor(z.Imaginary / s + H * 0.5);
        for (int j = y - r; j <= y + r; j++)
            for (int i = x - r; i <= x + r; i++)
                if (i >= 0 && j >= 0 && i < W && j < H && lit[j * W + i]) return true;
        return false;
    }

    // ── The text ─────────────────────────────────────────────────

    [Fact]
    public void A_Text_Gives_One_Map_A_Line()
    {
        Assert.True(FlameMapText.TryParse("  0.5*z \r\n\n 0.7: z^-2 + c\n0.3, 0.9: re(z) > 0 ? z : -z\n", out var maps, out var error), error);
        Assert.Equal(new[] { "0.5*z", "z^-2 + c", "re(z) > 0 ? z : -z" }, maps.Select(m => m.Equation));
        Assert.Equal(new[] { 1, 0.7, 0.3 }, maps.Select(m => m.Weight));
        Assert.Equal(new[] { 0.05, 0.5, 0.9 }, maps.Select(m => m.ColorIndex));
        Assert.All(maps, m => Assert.Equal(new FlameMap(1, 0, 0, 1, 0, 0, m.Weight, FlameVariation.UserEquation, 1, m.ColorIndex, Equation: m.Equation), m));
        Assert.True(FlameMapText.TryParse("re(z) > 0 ? z : 0.5", out maps, out error), error);   // its ':' ends no weight
        Assert.Equal((1.0, 0.5), (maps.Single().Weight, maps.Single().ColorIndex));
        Assert.True(FlameMapText.TryParse(" \n ", out maps, out error), error);
        Assert.Empty(maps);
        Assert.True(FlameMapText.TryParse(null, out maps, out error), error);
        Assert.Empty(maps);
        Assert.True(FlameMapText.TryParse(string.Join("\n", Enumerable.Repeat("z", FlameMapText.MaxMaps)), out maps, out error), error);
    }

    [Theory]
    [InlineData("z\n0.5: z^", "Line 2: Unexpected end of expression at character 3 of the equation.")]
    [InlineData("0: z", "Line 1: the weight")]
    [InlineData("-1: z", "Line 1: the weight")]
    [InlineData("NaN: z", "Line 1: the weight")]
    [InlineData("1, 1.5: z", "Line 1: the colour")]
    [InlineData("1, 0.5, 3: z", "Line 1: at most a weight")]
    [InlineData("z\n\n0.5:", "Line 3: the equation is missing")]
    [InlineData("z*rand(3)", "Line 1: n, iter, rand and prev")]
    [InlineData("z*n", "Line 1: n, iter, rand and prev")]
    [InlineData("iter + z", "Line 1: n, iter, rand and prev")]
    [InlineData("z - prev", "Line 1: n, iter, rand and prev")]
    public void A_Line_That_Makes_No_Map_Is_Named(string text, string start)
    {
        Assert.False(FlameMapText.TryParse(text, out _, out var error));
        Assert.StartsWith(start, error);
        var f = Draw(p => p.FlameUserMaps = text, samples: 1000);
        Assert.Equal(error, f.MapError);
        Assert.DoesNotContain(true, Lit(f));
        f.FractalParameters.FlameUserMaps = null;
        f.Calculate(CancellationToken.None);
        Assert.Null(f.MapError);
        Assert.Contains(true, Lit(f));
    }

    [Fact]
    public void Too_Many_Maps_Are_Refused()
        => Assert.False(FlameMapText.TryParse(string.Join("\n", Enumerable.Repeat("z", FlameMapText.MaxMaps + 1)), out _, out _));

    // ── The picture ──────────────────────────────────────────────

    [Theory]
    [InlineData(FlameVariation.Sinusoidal, "sin(re(z)) + i*sin(im(z))")]
    [InlineData(FlameVariation.Spherical, "z/norm(z)")]
    [InlineData(FlameVariation.Linear, "z")]
    public void An_Equation_Draws_What_The_Stock_Variation_Does(FlameVariation stock, string equation)
    {
        // Affine, amount, a second variation and the post-affine are the map's, whoever computes the variation.
        FlameMap Map(FlameVariation v, FlameVariation v2) => new(0.85, 0.4, -0.45, 0.8, 0.1, 0.2, 0.7, v, 0.8, 0.2, v2, 0.2, 0.9, -0.3, 0.35, 0.9, 0.05, -0.1, equation);
        var anchor = new FlameMap(1, 0, 0, 1, 0, 0, 0.4, FlameVariation.UserEquation, 1, 0.9, Equation: "0.5*z - 0.6 + 0.3*i");   // both in the plane
        uint[] a = Draw(p => p.FlameMaps = [Map(stock, FlameVariation.Linear), anchor]).ColorBuffer;
        uint[] b = Draw(p => p.FlameMaps = [Map(FlameVariation.UserEquation, FlameVariation.Linear), anchor]).ColorBuffer;
        uint[] c = Draw(p => p.FlameMaps = [Map(FlameVariation.Linear, FlameVariation.UserEquation) with { VariationAmount = 0.2, VariationAmount2 = 0.8 }, anchor]).ColorBuffer;
        int Off(uint[] x) => a.Zip(x).Count(t => t.First != t.Second);
        int lit = a.Count(v => v != a[0]);
        output.WriteLine($"{stock}: {Off(b)} and {Off(c)} pixels differ, {lit} are lit");
        Assert.True(lit > 500 && Off(b) <= lit / 100 && Off(c) <= lit / 100);   // a last bit moves a sample now and then
        Assert.True(a.Distinct().Count() > 50);
    }

    [Fact]
    public void Julia_Inverse_Lies_On_The_Julia_Set_Of_C()
    {
        foreach (var c in new[] { new Complex(-0.12256, 0.74486), new Complex(0.3, 0.5), new Complex(-0.8, 0.156) })
        {
            var f = Draw(p => { p.FlamePresetName = "Julia Inverse"; p.FlameCRe = c.Real; p.FlameCIm = c.Imaginary; });
            var lit = Lit(f);
            // The repelling fixed point and its preimages are on it, imaginary part down; the set is not its own mirror image.
            var beta = (1 + Complex.Sqrt(1 - 4 * c)) / 2;
            var back = Complex.Sqrt(-beta - c);
            Assert.True(LitNear(lit, beta) && LitNear(lit, -beta) && LitNear(lit, back) && LitNear(lit, -back), $"{c}");
            int both = Enumerable.Range(0, lit.Length).Count(i => lit[i] && lit[(H - 1 - i / W) * W + i % W]);
            Assert.True(both < lit.Count(v => v) / 2, $"{c}: {both}");
            // Every lit pixel is near a point that escapes slowly or not at all, and next to one that does escape.
            double s = 3.5 / W;
            int far = 0, n = 0;
            for (int i = 0; i < lit.Length; i++)
            {
                if (!lit[i]) continue;
                n++;
                int most = 0, least = 1000;
                for (int k = 0; k < 25; k++)
                {
                    Complex z = new((i % W + (k % 5 - 1) / 3.0 - W * 0.5) * s, (i / W + (k / 5 - 1) / 3.0 - H * 0.5) * s);
                    int it = 0;
                    while (it < 200 && Complex.Abs(z) < 4) { z = z * z + c; it++; }
                    most = Math.Max(most, it); least = Math.Min(least, it);
                }
                if (most < 8 || least >= 200) far++;
            }
            output.WriteLine($"c = {c}: {n} pixels lit, {far} away from the set");
            Assert.True(n > 500 && far < n / 100, $"{far} of {n}");
        }
    }

    [Fact]
    public void Weights_Set_The_Share_Of_Each_Map()
    {
        // The left and the right half of an interval, drawn as two dots: the constant maps.
        var f = Draw(p => p.FlameUserMaps = "3, 0.1: 0.5\n1, 0.9: -0.5", samples: 400_000);
        Assert.True(Lit(f).Count(v => v) == 2);
        double s = 3.5 / W;
        int At(double x) => H / 2 * W + (int)(x / s + W * 0.5);
        double Bright(int i) => Math.Max((f.ColorBuffer[i] >> 16) & 255, Math.Max((f.ColorBuffer[i] >> 8) & 255, f.ColorBuffer[i] & 255)) / 255.0;
        // Vibrancy off, gamma 1: brightness is log(hits + 1)/log(most + 1).
        f.FractalParameters.FlameVibrancy = 0;
        f.Calculate(CancellationToken.None);
        Assert.Equal(1.0, Bright(At(0.5)), 2);
        Assert.Equal(Math.Log(100_000) / Math.Log(300_000), Bright(At(-0.5)), 2);
    }

    [Fact]
    public void A_Point_That_Leaves_For_Infinity_Starts_Again()
    {
        // Every orbit of z^3 with |z| > 1 overflows, and 1/z of 0 does at once.
        foreach (string text in new[] { "z^3 + 2\n0.1: 0.5*z", "1/z\n0*z", "exp(exp(z)) + 3\nz - 1" })
        {
            var f = Draw(p => p.FlameUserMaps = text, zoom: 0.4, samples: 300_000);
            int n = Lit(f).Count(v => v);
            output.WriteLine($"{text.Replace("\n", " | ")}: {n} pixels lit");
            Assert.True(n > 0, text);
            Assert.All(f.ColorBuffer, c => Assert.Equal(Bg, c & Bg));
        }
        // Each orbit of 1.1 z overflows after some 7,400 steps and is in view for some 40 of them, between the
        // 20th and the 60th. Only new starts light more than one orbit a thread.
        int often = Lit(Draw(p => p.FlameUserMaps = "1.1*z + 0.01", zoom: 0.01, samples: 6_000_000)).Count(v => v);
        // Orbits of z^2 + 3 end within 20 steps: what comes after a new start is never counted.
        int settling = Lit(Draw(p => p.FlameUserMaps = "z^2 + 3", zoom: 0.1)).Count(v => v);
        output.WriteLine($"{often} pixels from new starts, {settling} from orbits that end while they settle");
        Assert.True(often > 60 * Environment.ProcessorCount && often > 3000);
        Assert.True(settling < 20 * Environment.ProcessorCount && settling < 1000);
    }

    [Fact]
    public void Presets_Are_All_Drawn_And_The_Same_Each_Time()
    {
        foreach (string name in FlamePresets.All.Keys)
        {
            var a = Draw(p => p.FlamePresetName = name, samples: 200_000);
            Assert.True(a.MapError == null && Lit(a).Count(v => v) > 500, name);
            if (name != "Polar Julia")   // its julia variation tosses its own coin
                Assert.Equal(a.ColorBuffer, Draw(p => p.FlamePresetName = name, samples: 200_000).ColorBuffer);
        }
        // Own maps win over both.
        var own = Draw(p => { p.FlameUserMaps = "0*z + 0.5"; p.FlameMaps = FlamePresets.All["Spherical Pair"]; });
        Assert.Equal(1, Lit(own).Count(v => v));
    }

    [Fact]
    public void Cancelling_Stops_The_Game()
    {
        var f = new FlameRenderer(W, H) { FractalParameters = new FractalParameters { FlameUserMaps = "sin(cos(exp(sin(z)))) + c\n0.5*z", FlameIterations = 2_000_000_000 } };
        // From a thread of its own, as the UI does: the game keeps every pool thread busy, a timer's included.
        using var cts = new CancellationTokenSource();
        new Thread(() => { Thread.Sleep(200); cts.Cancel(); }) { IsBackground = true }.Start();
        var sw = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => f.Calculate(cts.Token));
        Assert.True(sw.ElapsedMilliseconds < 5000, $"{sw.ElapsedMilliseconds} ms");
    }

    // ── Settings ─────────────────────────────────────────────────

    [Fact]
    public void The_Maps_Travel_With_Regions_And_The_Command_Line()
    {
        const FractalType type = FractalType.Flame;
        const string text = "0.7: z^-2 + c\n0.3, 0.9: re(z) > 0 ? z^6 : z";
        static (string?, double, double) Of(FractalParameters p) => (p.FlameUserMaps, p.FlameCRe, p.FlameCIm);
        var d = new FractalParameters();
        var none = RegionFractalParams.Snapshot(type, d)!;
        Assert.True(none.FlameUserMaps == null && none.FlameCRe == null && none.FlameCIm == null);

        var p = new FractalParameters { FlameUserMaps = text, FlameCRe = 0.25, FlameCIm = -0.5 };
        Assert.Equal(Of(p), Of(p.Clone()));
        var snap = RegionFractalParams.Snapshot(type, p)!;
        var q = new FractalParameters(); snap.ApplyTo(q);
        Assert.Equal(Of(p), Of(q));
        var back = System.Text.Json.JsonSerializer.Deserialize<RegionFractalParams>(System.Text.Json.JsonSerializer.Serialize(snap))!;
        q = new FractalParameters(); back.ApplyTo(q);
        Assert.Equal(Of(p), Of(q));

        // The live view's command stays on one line and parses back.
        string cmd = FracturingFog.Cli.BatchCommandBuilder.Build(new FracturingFog.Cli.BatchCommandSnapshot { Fractal = type, Parameters = p, FamilyParams = snap.ToKeyValues() });
        Assert.DoesNotContain('\n', cmd);
        Assert.Contains("FlameUserMaps=", cmd);
        var args = new List<string> { "--x", "0", "--y", "0", "--zoom", "1", "--out", "o.png" };
        foreach (var e in snap.ToKeyValues()) { args.Add(FracturingFog.Batch.BatchFlags.Param); args.Add(e.Key + "=" + e.Value); }
        Assert.True(FracturingFog.Batch.BatchOptions.TryParse(args.ToArray(), 0, out var opts, out string? error), error);
        q = new FractalParameters(); RegionFractalParams.FromKeyValues(opts!.Params, type, out error)!.ApplyTo(q);
        Assert.Equal(Of(p), Of(q));
        RegionFractalParams.ResetFamilyToDefaults(type, q);
        Assert.Equal(Of(d), Of(q));
    }

    private static bool s_rx;
    private static FractalParamsViewModel Panel(FractalParameters p)
    {
        if (!s_rx)
        {
            try { ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp(); }
            catch (InvalidOperationException) { /* already initialised elsewhere */ }
            s_rx = true;
        }
        return new FractalParamsViewModel(FractalType.Flame, p, flamePresets: FlamePresets.All.Keys.ToList());
    }

    [Fact]
    public void The_Panel_Keeps_The_Last_Good_Maps()
    {
        var p = new FractalParameters();
        var vm = Panel(p);
        Assert.Equal("", vm.FlameUserMaps);
        vm.FlameUserMaps = "0.5*z\n0.5*z + 0.5";
        Assert.Equal("0.5*z\n0.5*z + 0.5", p.FlameUserMaps);
        Assert.Null(vm.SelectedPresetTile);
        vm.FlameUserMaps = "0.5*z\n0.5*z +";
        Assert.StartsWith("Line 2", vm.FlameUserMapsError);
        Assert.Equal("0.5*z\n0.5*z + 0.5", p.FlameUserMaps);
        vm.FlameCRe = 0.1; vm.FlameCIm = 99;
        Assert.Equal((0.1, 4.0), (p.FlameCRe, p.FlameCIm));

        // The preset that was there before the text can be picked again.
        vm.FlamePresetName = vm.FlamePresetName;
        Assert.Equal(("", null, null), (vm.FlameUserMaps, vm.FlameUserMapsError, p.FlameUserMaps));
        Assert.NotNull(vm.SelectedPresetTile);
        vm.FlameUserMaps = "z/2"; vm.FlameUserMaps = "  ";
        Assert.Null(p.FlameUserMaps);
        Assert.Equal("z/3", Panel(new FractalParameters { FlameUserMaps = "z/3" }).FlameUserMaps);
    }
}
