// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Cli;
using FracturingFog.Export;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering.Lighting;

using SkiaSharp;

using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#2494 — the frames of an equation morph and their export.</summary>
public class S2494EquationMorphTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ff-s2494-" + Guid.NewGuid().ToString("N"));

    public S2494EquationMorphTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static PosterRequest Template(FractalType type = FractalType.UserEquation) => new()
    {
        Width = 96, Height = 64, CenterX = -0.3, CenterY = 0, Zoom = 0.7, MaxIterations = 80, FractalType = type,
        ColorMap = ColorPalette.BuiltIns[0], Quality = QualityPreset.Standard, FractalParameters = new FractalParameters(),
    };

    private static uint[] Pixels(PosterRequest req) => PosterRenderer.RenderDisplayPixels(req, CancellationToken.None, out _, out _);

    private EquationMorphJob Job(int frames, LiveRecordingFormat format, string name)
        => new(Template(), "z*z + c", "z^3 + c", frames, new LiveRecordingExportOptions { Format = format, Fps = 10 }, Path.Combine(_dir, name));

    [Fact]
    public void The_Blend_Is_An_Equation_And_Its_Ends_Are_The_Equations()
    {
        Assert.Equal("z*z + c", EquationMorph.Synthesize(" z*z + c ", "z^3", 0));
        Assert.Equal("z^3", EquationMorph.Synthesize("z*z + c", "z^3", 1));
        string tiny = EquationMorph.Synthesize("z*z", "z^3", 1.0 / 99999);
        Assert.DoesNotContain("E", tiny);
        Assert.Null(EquationMorph.Validate("let w = z*z in w + c", "z^3 + c"));   // a let in brackets
        Assert.Equal([0, 0.25, 0.5, 0.75, 1], Enumerable.Range(0, 5).Select(i => EquationMorph.At(i, 5)));
    }

    [Fact]
    public void A_Frame_Draws_Its_Own_Equation_Whatever_The_View_Had()
    {
        var plain = Pixels(EquationMorphVideo.Frame(Template(), "z*z + c"));
        Assert.True(plain.Distinct().Count() > 5);
        // Another type, a Newton function, a saved name and the relief field of the picture on screen.
        var t = Template(FractalType.Mandelbulb);
        t.FractalParameters!.UserEquationPotential = "x^3 - 1";
        t.FractalParameters.UserEquationName = "other";
        t = t with { ReliefField = new float[96 * 64], ReliefFieldW = 96, ReliefFieldH = 64 };
        Assert.Equal(plain, Pixels(EquationMorphVideo.Frame(t, "z*z + c")));
        Assert.Equal("x^3 - 1", t.FractalParameters.UserEquationPotential);   // the view is not touched
        Assert.NotEqual(plain, Pixels(EquationMorphVideo.Frame(t, "0.5 * (z*z + c) + 0.5 * (z^3 + c)")));
        // The settings of the editor count.
        t.FractalParameters.EscapeRadius = 100;
        Assert.NotEqual(plain, Pixels(EquationMorphVideo.Frame(t, "z*z + c")));
    }

    [Fact]
    public async Task A_Png_Sequence_Goes_From_A_To_B()
    {
        int last = 0;
        var done = await EquationMorphVideo.RunAsync(Job(4, LiveRecordingFormat.PngSequence, "seq"), ffmpegAllowed: false, frameDone: new Counter(n => last = n));
        Assert.True(done.Ok, done.Log);
        Assert.Equal((4, 4), (done.Frames, last));
        var files = Directory.GetFiles(Path.Combine(_dir, "seq"), "*.png").Order().ToArray();
        Assert.Equal(4, files.Length);
        Assert.Equal(Pixels(EquationMorphVideo.Frame(Template(), "z*z + c")).Select(x => x | 0xFF000000), Load(files[0]));
        Assert.Equal(Pixels(EquationMorphVideo.Frame(Template(), "z^3 + c")).Select(x => x | 0xFF000000), Load(files[3]));
        Assert.NotEqual(Load(files[1]), Load(files[2]));
    }

    // #871: a relief view in stereo gives a side by side video, twice as wide.
    [Fact]
    public async Task A_Stereo_View_Exports_Side_By_Side()
    {
        var t = Template();
        t.FractalParameters!.Relief2DEnabled = true;
        t.FractalParameters.Relief2DRaymarch = true;
        var fx = t.FractalParameters.Lighting;
        fx.StereoMode = StereoMode.Fake;
        fx.StereoLayout = StereoLayout.FullSbs;
        fx.StereoEyeSeparation = 0.1;
        fx.StereoMaxDisparity = 0.05;
        t.FractalParameters.Lighting = fx;
        var done = await EquationMorphVideo.RunAsync(Job(2, LiveRecordingFormat.PngSequence, "sbs") with { Template = t }, ffmpegAllowed: false);
        Assert.True(done.Ok, done.Log);
        using var bmp = SKBitmap.Decode(Directory.GetFiles(Path.Combine(_dir, "sbs"), "*.png").Order().Last());
        Assert.Equal((192, 64), (bmp.Width, bmp.Height));
        int differ = 0;
        for (int y = 0; y < 64; y++) for (int x = 0; x < 96; x++) if (bmp.GetPixel(x, y) != bmp.GetPixel(x + 96, y)) differ++;
        Assert.True(differ > 50, $"only {differ} pixels differ between the eyes");
    }

    [Fact]
    public async Task Stop_Keeps_The_Frames_So_Far_And_Cancel_Keeps_Nothing()
    {
        using var stop = new CancellationTokenSource();
        var done = await EquationMorphVideo.RunAsync(Job(50, LiveRecordingFormat.Gif, "a.gif"), ffmpegAllowed: false, frameDone: new Counter(n => { if (n == 3) stop.Cancel(); }), stop: stop.Token);
        Assert.True(done.Ok, done.Log);
        Assert.Equal(3, done.Frames);
        using (var gif = SKCodec.Create(Path.Combine(_dir, "a.gif"))) Assert.Equal((3, 96, 64), (gif.FrameCount, gif.Info.Width, gif.Info.Height));

        using var abandon = new CancellationTokenSource();
        done = await EquationMorphVideo.RunAsync(Job(50, LiveRecordingFormat.Gif, "b.gif"), ffmpegAllowed: false, frameDone: new Counter(n => { if (n == 2) abandon.Cancel(); }), abandon: abandon.Token);
        Assert.False(done.Ok);
        Assert.False(File.Exists(Path.Combine(_dir, "b.gif")));
    }

    [Fact]
    public async Task What_Cannot_Be_Written_Is_Said_Before_Or_The_Frames_Are_Kept()
    {
        var no = await EquationMorphVideo.RunAsync(Job(50, LiveRecordingFormat.WebmVp9, "a.webm"), ffmpegAllowed: false);
        Assert.Equal((false, 0), (no.Ok, no.Frames));
        Assert.Contains("ffmpeg", no.Log);

        Directory.CreateDirectory(Path.Combine(_dir, "taken.gif"));
        // A folder has the name.
        var kept = await EquationMorphVideo.RunAsync(Job(2, LiveRecordingFormat.Gif, "taken.gif"), ffmpegAllowed: false);
        Assert.False(kept.Ok);
        try { Assert.Equal(2, Directory.GetFiles(kept.Kept!, "f_*.png").Length); }
        finally { Directory.Delete(kept.Kept!, true); }
    }

    [Fact]
    public void The_Command_Of_A_Morph_Picture_Says_What_It_Leaves_Out()
    {
        static BatchCommandSnapshot Snap(double? t) => new() { Fractal = FractalType.UserEquation, EquationSource = "z*z + c", Parameters = new FractalParameters(), MorphT = t };
        Assert.DoesNotContain(BatchCommandBuilder.DetectGaps(Snap(null)), g => g.Contains("Morph"));
        var report = BatchCommandBuilder.BuildWithReport(Snap(0.25));
        Assert.Contains(report.Gaps, g => g.StartsWith("Equation Morph") && g.Contains("0.25"));
        Assert.Contains("z*z + c", report.Args);
    }

    private static uint[] Load(string file)
    {
        using var bmp = SKBitmap.Decode(file);
        return bmp.Pixels.Select(p => (uint)p).ToArray();
    }

    // Progress<T> reports on another thread, later.
    private sealed class Counter(Action<int> seen) : IProgress<int> { public void Report(int value) => seen(value); }
}
