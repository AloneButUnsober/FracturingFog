// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #523 — Warp (palette cycling, #249) for every colour theme, and without a recalculation where the
// finished frame holds what the new colours need. Invariants:
//  - the hue turn keeps saturation, value, alpha, greys and the theme's in-set and outside colours;
//  - every built-in theme moves exactly once: a gradient in the calculation, any other after it;
//  - a live step at deep zoom calculates no frame, shows what a frame calculated at that phase shows,
//    and stopping puts back the resting frame bit for bit, anti-aliasing included;
//  - a step never cancels a frame in flight;
//  - frame k of a sequence has the colours of a still at the phase start + k / fps * rate.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Batch;
using FracturingFog.Calculators;
using FracturingFog.Cli;
using FracturingFog.ColorGen;
using FracturingFog.ColorGen.Parser;
using FracturingFog.Export;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(LiveRenderHostCollection.Name)]   // live hosts, and the phase is one static
public sealed class S523PaletteWarpTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    public S523PaletteWarpTests(ITestOutputHelper output) { _out = output; PaletteWarp.Set(0); }
    public void Dispose() => PaletteWarp.Set(0);

    private sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private static IColorMap Theme(string source)
        => InterpretedColorMap.TryCreate(source, null, out var err) ?? throw new InvalidOperationException(err);

    private static IColorMap HueTheme() => Theme("return hsv(smooth * 0.03, 0.8, 0.9);");
    private static IColorMap Gradient() => ColorPalette.BuiltIns.First(m => m is GradientColorMap and not (IOrbitAwareColorMap or IInteriorAwareColorMap or IPostProcessColorMap)
        && PaletteWarp.KindOf(m) == PaletteWarpKind.Palette);

    // ── the hue turn ─────────────────────────────────────────────────────────

    private static (int Max, int Min) Range(uint p)
    {
        int r = (int)(p >> 16) & 0xFF, g = (int)(p >> 8) & 0xFF, b = (int)p & 0xFF;
        return (Math.Max(r, Math.Max(g, b)), Math.Min(r, Math.Min(g, b)));
    }

    [Fact]
    public void The_Hue_Turn_Keeps_Saturation_Value_Alpha_Greys_And_The_Fixed_Colours()
    {
        var map = HueTheme();
        var rng = new Random(523);
        var src = new uint[60_000];
        for (int i = 0; i < src.Length; i++) src[i] = (uint)rng.NextInt64(0, 1L << 32);
        for (int i = 0; i < 256; i++) src[i] = 0x80000000u | (uint)(i * 0x010101);
        src[300] = 0x40000000u | (map.InSetColor & 0xFFFFFF);
        var dst = new uint[src.Length];
        foreach (double turns in new[] { 0.1, 1.0 / 3, 0.5, 0.77 })
        {
            PaletteWarp.TurnHue(src, dst, src.Length, turns, map);
            for (int i = 0; i < src.Length; i++)
            {
                Assert.Equal(src[i] >> 24, dst[i] >> 24);
                Assert.Equal(Range(src[i]), Range(dst[i]));
            }
            Assert.Equal(src.Take(256), dst.Take(256));
            Assert.Equal(src[300], dst[300]);
        }
        // Thirds of a turn swap the channels exactly; a whole turn is no turn.
        PaletteWarp.TurnHue(new[] { 0xFFFF2000u }, dst, 1, 1.0 / 3, map);
        Assert.True(Math.Abs((int)(dst[0] & 0xFF) - 0x20) <= 1 && ((dst[0] >> 8) & 0xFF) == 0xFF && ((dst[0] >> 16) & 0xFF) == 0, dst[0].ToString("X8"));
        PaletteWarp.TurnHue(src, dst, src.Length, 1.0, map);
        Assert.Equal(src, dst);
    }

    // ── which themes move, and where ─────────────────────────────────────────

    private static uint[] Mandelbrot(IColorMap map, double turns, int w = 72, int h = 48)
    {
        PaletteWarp.Set(turns);
        var calc = new MandelbrotCalculator(w, h) { CenterX = -0.745, CenterY = 0.11, Zoom = 12, MaxIterations = 300, ColorMap = map, Quality = QualityPreset.Draft };
        calc.Calculate(CancellationToken.None);
        return (uint[])calc.ColorBuffer.Clone();
    }

    [Fact]
    public void Every_Built_In_Theme_Moves_Exactly_Once()
    {
        var wrong = new List<string>();
        int palette = 0, hue = 0, grey = 0;
        foreach (var map in ColorPalette.BuiltIns)
        {
            string name = ColorPalette.GetStaticName(map);
            var rest = Mandelbrot(map, 0);
            var moved = Mandelbrot(map, 0.37);
            bool calculated = !rest.SequenceEqual(moved);
            bool colourful = rest.Any(p => (p & 0xFFFFFF) != (map.InSetColor & 0xFFFFFF) && Range(p).Max - Range(p).Min > 8);
            if (PaletteWarp.KindOf(map) == PaletteWarpKind.Palette)
            {
                palette++;
                if (!calculated && rest.Distinct().Count() > 2) wrong.Add($"{name}: said to turn its palette, and does not move");
            }
            else
            {
                hue++;
                if (calculated) wrong.Add($"{name}: turns its hue, but the calculation moved it too");
                PaletteWarp.Turn(moved, moved.Length, map, FractalType.Mandelbrot, null);
                if (!colourful) grey++;
                else if (rest.SequenceEqual(moved)) wrong.Add($"{name}: does not move");
            }
        }
        _out.WriteLine($"{palette} palette, {hue} hue ({grey} grey or flat here)");
        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        Assert.True(palette > 20 && hue - grey > 20);
    }

    [Fact]
    public void Wrapped_Themes_And_Types_Without_A_Theme()
    {
        Assert.Equal(PaletteWarpKind.Palette, PaletteWarp.KindOf(new BlendedColorMap(Gradient(), Gradient())));
        Assert.Equal(PaletteWarpKind.Hue, PaletteWarp.KindOf(new BlendedColorMap(Gradient(), HueTheme())));
        Assert.False(PaletteWarp.TurnsHue(HueTheme(), FractalType.MathPlane3D, null));
        var p = new FractalParameters();
        Assert.True(PaletteWarp.TurnsHue(HueTheme(), FractalType.Mandelbulb, p));
        var fx = p.Lighting; fx.DebugAov = FracturingFog.Rendering.Lighting.AovView.Normals; p.Lighting = fx;
        Assert.False(PaletteWarp.TurnsHue(HueTheme(), FractalType.Mandelbulb, p));   // data, not a picture
        Assert.True(PaletteWarp.TurnsHue(HueTheme(), FractalType.Mandelbrot, p));
    }

    // ── the ColorGen input ───────────────────────────────────────────────────

    [Fact]
    public void A_ColorGen_Theme_That_Reads_Warp_Moves_Its_Own_Colours()
    {
        const string src = "return hsv(smooth * 0.03 + warp, 0.8, 0.9);";
        var map = Theme(src);
        Assert.Equal(PaletteWarpKind.Program, PaletteWarp.KindOf(map));
        Assert.Equal(Mandelbrot(Theme("return hsv(smooth * 0.03 + 0.25, 0.8, 0.9);"), 0), Mandelbrot(map, 0.25));
        Assert.Equal("", ((IGpuHlslPalette)map).HlslPaletteBody);   // a shader would show it at rest
        PaletteWarp.Set(0.25);
        var turned = new uint[] { 0xFF804020 };
        PaletteWarp.Turn(turned, 1, map, FractalType.Mandelbrot, null);
        Assert.Equal(0xFF804020u, turned[0]);

        // The example of the ColorGen guide (3.6a).
        Assert.Equal(PaletteWarpKind.Program, PaletteWarp.KindOf(Theme("let bands = smooth * 0.03;\nlet glow  = 0.5 + 0.5 * cos(tau * (bands - warp));\nreturn hsv(bands, 0.8, 0.2 + 0.8 * glow);")));

        var orbit = Theme("return hsv(trapMin + warp, 0.8, 0.9);");
        Assert.Equal(PaletteWarpKind.Program, PaletteWarp.KindOf(orbit));
        Assert.NotEqual(Mandelbrot(orbit, 0), Mandelbrot(orbit, 0.25));

        foreach (var s in new[] { src, "return hsv(trapMin + warp, 0.8, 0.9);" })
        {
            var r = ColorGenApi.Generate(s, "WarpTheme");
            Assert.True(r.Ok, r.Error);
            Assert.Contains("in_warp    = GradientColorMap.LivePaletteRotation", r.Source);
        }
    }

    [Fact]
    public void A_Theme_That_Binds_The_Name_Warp_Keeps_Its_Meaning()
    {
        var map = Theme("let warp = 0.5;\nreturn rgb(warp, 0, 0);");
        Assert.Equal(PaletteWarpKind.Hue, PaletteWarp.KindOf(map));
        Assert.Equal(PaletteWarpKind.Program, PaletteWarp.KindOf(Theme("let warp = warp * 2;\nreturn rgb(warp, 0, 0);")));
        Assert.Throws<ColorGenParseException>(() => ColorGenParser.Parse("let smooth = 1;\nreturn rgb(smooth, 0, 0);"));
    }

    // ── the live view ────────────────────────────────────────────────────────

    // i is a point of the set's edge given exactly by a double, so this is a true deep view.
    private static FractalViewState Deep(double zoom = 1e30) => new()
    { FractalType = FractalType.Mandelbrot, CenterX = 0, CenterY = 1, Zoom = zoom, PreferredIterations = 3000, Quality = QualityPreset.Standard };

    private sealed class Live : IDisposable
    {
        public readonly FractalRenderHost Host;
        private int _frames;
        public int Frames => Volatile.Read(ref _frames);
        public Live(FractalViewState state, IColorMap map, int w = 160, int h = 96, int aa = 1)
        {
            Host = new FractalRenderHost(new NullRenderer(), state, w, h, map) { AaSamplesOverride = aa };
            Host.FrameCompleted += (_, _) => Interlocked.Increment(ref _frames);
            Host.Trigger();
            Frame(1);
        }
        public void Frame(int n)
        {
            Assert.True(SpinWait.SpinUntil(() => Frames >= n, 120_000), "no frame completed");
            Thread.Sleep(250);   // an upload or a refining sample after it
        }
        public uint[] Shown() => (uint[])Host.SnapshotFrame(out _, out _).Clone();
        // One step, repeated while the host is busy, until it is drawn from the finished frame.
        public uint[] Step(float turns)
        {
            long before = Host.WarpRecolors;
            Assert.True(SpinWait.SpinUntil(() =>
            {
                Host.SetLivePaletteRotation(turns);
                return SpinWait.SpinUntil(() => Host.WarpRecolors > before, 300);
            }, 60_000), "the step was not drawn from the finished frame");
            Thread.Sleep(50);
            return Shown();
        }
        public void Dispose() => Host.Dispose();
    }

    [Theory]
    [InlineData("hue", 1)]
    [InlineData("hue", 4)]
    [InlineData("gradient", 1)]
    [InlineData("gradient", 4)]
    [InlineData("program", 1)]
    public void Warp_At_Deep_Zoom_Calculates_No_Frame_And_Stops_On_The_Resting_One(string kind, int aa)
    {
        var map = kind switch { "hue" => HueTheme(), "gradient" => Gradient(), _ => Theme("return hsv(smooth * 0.03 + warp, 0.8, 0.9);") };
        using var live = new Live(Deep(), map, aa: aa);
        var rest = live.Shown();
        int frames = live.Frames;
        Assert.True(rest.Distinct().Count() > 20, "precondition: a picture");

        var last = rest;
        for (int i = 1; i <= 12; i++)
        {
            var now = live.Step(i * 0.07f);
            Assert.False(now.SequenceEqual(last), $"step {i} shows nothing new");
            last = now;
        }
        if (kind == "hue")
        {
            var expected = new uint[rest.Length];
            PaletteWarp.TurnHue(rest, expected, rest.Length, 12 * 0.07f, map);
            Assert.Equal(expected, last);   // the anti-aliased frame, turned
        }
        Assert.Equal(rest, live.Step(0f));
        Assert.Equal(frames, live.Frames);
    }

    [Theory]
    [InlineData("hue")]
    [InlineData("gradient")]
    [InlineData("program")]
    public void A_Step_Shows_What_A_Frame_Calculated_At_That_Phase_Shows(string kind)
    {
        IColorMap Map() => kind switch { "hue" => HueTheme(), "gradient" => Gradient(), _ => Theme("return hsv(smooth * 0.03 + warp, 0.8, 0.9);") };
        FractalViewState View() { var s = Deep(1e18); s.HistogramEq = 30; return s; }
        uint[] step, whole;
        using (var live = new Live(View(), Map()))
        {
            step = live.Step(0.3f);
            live.Host.Trigger();   // as a pan would while Warp runs
            live.Frame(2);
            whole = live.Shown();
        }
        int off = step.Zip(whole).Count(p => p.First != p.Second);
        Assert.True(off == 0, $"{off} of {step.Length} pixels differ");
    }

    [Fact]
    public void A_Frame_In_Flight_Is_Never_Cancelled_And_Warp_Off_While_It_Runs_Ends_At_Rest()
    {
        using var live = new Live(Deep(), HueTheme(), 480, 300);
        var rest = live.Shown();
        live.Host.Trigger();
        for (int i = 1; i <= 25 && live.Frames < 2; i++) { live.Host.SetLivePaletteRotation(i * 0.03f); Thread.Sleep(4); }
        live.Host.SetLivePaletteRotation(0f);
        live.Frame(2);
        Assert.Equal(2, live.Frames);
        Assert.Equal(rest, live.Shown());
    }

    [Fact]
    public void What_The_Buffers_Do_Not_Hold_Is_Calculated_Again()
    {
        var map = ColorPalette.BuiltIns.First(m => m is GradientColorMap and IOrbitAwareColorMap && PaletteWarp.KindOf(m) == PaletteWarpKind.Palette);
        var state = new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.745, CenterY = 0.11, Zoom = 12, PreferredIterations = 300, Quality = QualityPreset.Draft };
        using var live = new Live(state, map);
        var rest = live.Shown();
        live.Host.SetLivePaletteRotation(0.3f);
        live.Frame(2);
        Assert.NotEqual(rest, live.Shown());
        Assert.Equal(0, live.Host.WarpRecolors);
        live.Host.SetLivePaletteRotation(0f);
        live.Frame(3);
        Assert.Equal(rest, live.Shown());
    }

    [Fact]
    public void A_3D_Type_Turns_Its_Hue_Without_A_Render()
    {
        var state = new FractalViewState { FractalType = FractalType.Mandelbulb, Zoom = 1, FractalParameters = new FractalParameters { BulbCameraDistance = 2.6 } };
        using var live = new Live(state, HueTheme(), 96, 64);
        var rest = live.Shown();
        int frames = live.Frames;
        Assert.NotEqual(rest, live.Step(0.4f));
        Assert.Equal(rest, live.Step(0f));
        Assert.Equal(frames, live.Frames);
    }

    // ── exports and batch ────────────────────────────────────────────────────

    [Fact]
    public void An_Export_Shows_The_Live_Colours_And_Holds_One_Phase()
    {
        foreach (var map in new[] { HueTheme(), Gradient() })
        {
            using var live = new Live(Deep(1e18), map);
            var shown = live.Step(0.3f);
            var req = live.Host.CreatePosterRequest(160, 96, rotate: false, string.Empty, ImageFileFormat.Png);
            Assert.Equal(shown, PosterRenderer.RenderDisplayPixels(req, CancellationToken.None, out _, out _));
        }
        PaletteWarp.Set(0.3);
        using (PaletteWarp.Hold())
        {
            PaletteWarp.Set(0.6, live: true);
            Assert.Equal(0.3f, PaletteWarp.Phase);
        }
        PaletteWarp.Set(0.6, live: true);
        Assert.Equal(0.6f, PaletteWarp.Phase);
    }

    [Fact]
    public void A_Scene_Frame_Has_The_Colours_Of_Its_Phase()
    {
        uint[][] Render(double warp, double rate)
        {
            string dir = Path.Combine(Path.GetTempPath(), "FracturingFog", "s523", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var scene = new SceneData { Name = "warp" };
                scene.Shots.Add(new SceneShot { FractalType = FractalType.Mandelbrot, ThemeName = "HSV", DurationSeconds = 1 });
                PaletteWarp.Set(warp);
                var r = SceneVideoRenderer.Render(scene, new SceneVideoOptions
                {
                    Width = 64, Height = 48, OutputPath = dir, KeepFrames = true, Warp = warp, WarpRate = rate,
                    Settings = new SceneRenderSettings { Fps = 4, MotionBlurSubframes = 1 },
                }, null, CancellationToken.None);
                Assert.True(r.FramesWritten == 4, r.Message);
                return Directory.GetFiles(r.FrameFolder!, "*.png").OrderBy(f => f, StringComparer.Ordinal).Select(Png).ToArray();
            }
            finally { PaletteWarp.Set(0); try { Directory.Delete(dir, true); } catch { } }
        }
        var moving = Render(0.1, 0.4);
        Assert.Equal(Render(0.1, 0)[0], moving[0]);
        Assert.Equal(Render(0.4, 0)[3], moving[3]);
        Assert.NotEqual(Render(0, 0)[3], moving[3]);
    }

    private static uint[] Png(string path)
    {
        using var bmp = SkiaSharp.SKBitmap.Decode(path);
        return bmp.Pixels.Select(c => (uint)c).ToArray();
    }

    [Fact]
    public void The_Command_Builder_Carries_A_Running_Warp()
    {
        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { Fractal = FractalType.Mandelbrot, Parameters = new FractalParameters(), Warp = (0.4567, 0.15) });
        Assert.True(BatchOptions.TryParse(report.Args.Concat(new[] { "--out", "o.png" }).ToArray(), 0, out var o, out var err), err);
        Assert.Equal(0.457, o.Warp);
        Assert.Contains(report.Gaps, g => g.Contains("--warp-rate 0.15"));
        var still = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { Fractal = FractalType.Mandelbrot, Parameters = new FractalParameters() });
        Assert.DoesNotContain("--warp", still.Args);
        foreach (var bad in new[] { new[] { "--warp", "1.5" }, new[] { "--warp", "nan" }, new[] { "--warp-rate", "9" } })
            Assert.False(BatchOptions.TryParse(new[] { "--x", "0", "--y", "0", "--zoom", "1", "--out", "o.png" }.Concat(bad).ToArray(), 0, out _, out _));
    }
}
