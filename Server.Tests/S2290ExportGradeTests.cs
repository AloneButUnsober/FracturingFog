// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2290 — a Poster or Wallpaper export must carry the live view's image grade
// (Brightness, Contrast, Gamma and the Adaptive slider, ViewState.HistogramEq).
// FractalRenderHost.CreatePosterRequest, the builder behind both exports, never
// set PosterRequest.HistogramEq, so every interactive export rendered with
// Adaptive = 0 (#1673's Nova repro is one case of it). These tests take the live
// host's settled, displayed frame (SnapshotFrame: grade applied) and the export
// the UI would make from the same host (CreatePosterRequest → the poster's display
// buffer: render + grade + tonemap + composite, everything the file gets but the
// watermark), with every grade slider non-neutral, for one type per family group
// (escape-time, Newton / Nova, a 3D raymarcher, Relief 3D, a physics basin map).

using System;
using System.Linq;
using System.Threading;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.ViewState;
using Xunit;


namespace FracturingFog.Server.Tests;

[Collection(LiveRenderHostCollection.Name)]   // #2174: a live render host, run after the parallel phase
public sealed class S2290ExportGradeTests
{
    private const int W = 96, H = 64;
    private readonly ITestOutputHelper _out;
    public S2290ExportGradeTests(ITestOutputHelper output) => _out = output;

    private sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    // #1673's sliders: Bright -14, Cont 73, Adaptive 4 (here 40, so the Adaptive
    // effect is large enough to see), Gamma 79.
    private static FractalViewState Graded(FractalViewState s, int adaptive = 40)
    {
        s.Brightness = -14; s.Contrast = 73; s.Gamma = 79; s.HistogramEq = adaptive;
        s.Quality = QualityPreset.Standard;
        return s;
    }

    public static TheoryData<string> Views => new() { "Mandelbrot", "Julia", "Nova", "Mandelbulb", "Relief 3D", "Henon-Heiles" };

    private static FractalViewState View(string name) => name switch
    {
        "Mandelbrot" => new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.745, CenterY = 0.11, Zoom = 60, PreferredIterations = 600 },
        "Julia" => new FractalViewState { FractalType = FractalType.Julia, CenterX = 0, CenterY = 0, Zoom = 1.2, PreferredIterations = 400 },
        "Nova" => new FractalViewState { FractalType = FractalType.Nova, CenterX = 0, CenterY = 0, Zoom = 1.0, PreferredIterations = 200 },
        "Mandelbulb" => new FractalViewState
        {
            FractalType = FractalType.Mandelbulb, CenterX = 0, CenterY = 0, Zoom = 1.0,
            FractalParameters = new FractalParameters { BulbCameraDistance = 2.6 },
        },
        "Relief 3D" => new FractalViewState
        {
            FractalType = FractalType.Mandelbrot, CenterX = -0.745, CenterY = 0.11, Zoom = 60, PreferredIterations = 600,
            FractalParameters = new FractalParameters { Relief2DEnabled = true, Relief2DRaymarch = true },
        },
        "Henon-Heiles" => new FractalViewState { FractalType = FractalType.HenonHeilesBasins, CenterX = 0, CenterY = 0, Zoom = 1.0 },
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    private static (uint[] Live, PosterRequest Req) Settle(FractalViewState state)
    {
        using var host = new FractalRenderHost(new NullRenderer(), state, W, H, ColorPalette.BuiltIns[0]);
        var done = new ManualResetEventSlim(false);   // not disposed: a late event may still Set it
        host.FrameCompleted += (_, _) => done.Set();
        host.Trigger(progressive: false);
        Assert.True(done.Wait(TimeSpan.FromSeconds(120)), "no frame completed");
        Thread.Sleep(300);   // let any refine / upload after the frame land
        var live = host.SnapshotFrame(out int sw, out int sh);
        Assert.Equal((W, H), (sw, sh));
        var req = host.CreatePosterRequest(W, H, rotate: false, string.Empty, ImageFileFormat.Png);
        return (live.Take(W * H).ToArray(), req);
    }

    private static int Diff(uint[] a, uint[] b, int tol)
    {
        int n = 0;
        for (int i = 0; i < a.Length; i++)
            for (int k = 0; k < 3; k++)
                if (Math.Abs((int)((a[i] >> (8 * k)) & 0xFF) - (int)((b[i] >> (8 * k)) & 0xFF)) > tol) { n++; break; }
        return n;
    }

    [Fact]
    public void The_Export_Request_Carries_Every_Grade_Slider()
    {
        var (_, req) = Settle(Graded(View("Mandelbrot")));
        Assert.Equal((-14, 73, 79, 40), (req.Brightness, req.Contrast, req.Gamma, req.HistogramEq));
    }

    [Theory]
    [MemberData(nameof(Views))]
    public void The_Export_Matches_The_Settled_Live_Frame_With_A_Non_Neutral_Grade(string view)
    {
        var (live, req) = Settle(Graded(View(view)));
        var export = PosterRenderer.RenderDisplayPixels(req, CancellationToken.None, out int w, out int h);
        Assert.Equal((W, H), (w, h));
        int exact = Diff(live, export, 0), off = Diff(live, export, 2);
        _out.WriteLine($"{view}: {exact} of {W * H} px differ, {off} by more than 2 levels");
        Assert.True(off == 0, $"{view}: {off} px differ by more than 2 levels between the live frame and the export");

        // Precondition: the grade is visible, so a dropped slider would show.
        var ungraded = PosterRenderer.RenderDisplayPixels(
            req with { Brightness = 0, Contrast = 0, Gamma = 0, HistogramEq = 0 }, CancellationToken.None, out _, out _);
        Assert.True(Diff(export, ungraded, 2) > W * H / 50, $"{view}: precondition: the grade changes the export");
    }

    // Adaptive works on the escape-time and Newton calculators (ISupportsHistogramEq);
    // the 3D raymarchers and the relief raymarch shade without it.
    [Theory]
    [InlineData("Mandelbrot")]
    [InlineData("Julia")]
    [InlineData("Nova")]
    public void Adaptive_Alone_Reaches_The_Export(string view)
    {
        var (live, req) = Settle(Neutral(Graded(View(view), adaptive: 60)));
        var export = PosterRenderer.RenderDisplayPixels(req, CancellationToken.None, out _, out _);
        Assert.Equal(0, Diff(live, export, 2));
        var without = PosterRenderer.RenderDisplayPixels(req with { HistogramEq = 0 }, CancellationToken.None, out _, out _);
        Assert.True(Diff(export, without, 2) > W * H / 50, $"{view}: precondition: Adaptive changes the export");
    }

    private static FractalViewState Neutral(FractalViewState s)
    {
        s.Brightness = 0; s.Contrast = 0; s.Gamma = 0;
        return s;
    }
}

/// <summary>#2290 — the live Gamma slider was the one grade slider --batch could not
/// express: the Command builder dropped it silently. Now --gamma parses, is range-checked
/// like the live slider, and round-trips from the live seed (BatchCommandBuilderTests has
/// the full snapshot round trip).</summary>
public sealed class S2290BatchGammaTests
{
    private static string[] Args(params string[] tail)
        => new[] { "app.exe", "--batch", "--x", "0", "--y", "0", "--zoom", "1", "--out", "out.png" }.Concat(tail).ToArray();

    [Theory]
    [InlineData("79", 79)]
    [InlineData("-100", -100)]
    [InlineData("100", 100)]
    public void Gamma_Parses(string value, int expected)
    {
        Assert.True(BatchOptions.TryParse(Args("--gamma", value), startIndex: 2, out var opts, out var err), err);
        Assert.Equal(expected, opts.Gamma);
    }

    [Theory]
    [InlineData("101")]
    [InlineData("-101")]
    public void Gamma_Outside_The_Slider_Range_Is_Rejected(string value)
    {
        Assert.False(BatchOptions.TryParse(Args("--gamma", value), startIndex: 2, out _, out var err));
        Assert.Contains("--gamma", err);
    }

    [Fact]
    public void The_Builder_Emits_Gamma_Only_When_Set()
    {
        Assert.DoesNotContain("--gamma", BatchCommandBuilder.Build(new BatchCommandSnapshot()));
        Assert.Contains("--gamma -14", BatchCommandBuilder.Build(new BatchCommandSnapshot { Gamma = -14 }));
    }
}
