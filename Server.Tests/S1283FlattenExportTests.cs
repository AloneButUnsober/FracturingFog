// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1283: "flatten over background" at export. A see-through theme comes out opaque over
// the chosen colour from the poster path, the Poster form and the command line.

using System;
using System.IO;
using System.Linq;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.ViewModels;
using SkiaSharp;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1283FlattenExportTests
{
    private const uint Blue = 0xFF2040C0u;

    // An opaque interior and see-through colour stops: the case the default background
    // rule leaves as straight alpha.
    private sealed class SeeThroughStops : IColorMap
    {
        public ColorPaletteType Type => ColorPaletteType.GradientLinear;
        public int MaxIterations { get; set; }
        public uint InSetColor => 0xFF000000u;
        public int Map(float smooth, float distance, int iterations) => unchecked((int)0x64808040u);
    }

    private static PosterRequest Request(Interior2DBackgroundMode mode, ViewTransform vt = ViewTransform.None) => new()
    {
        FractalType = FractalType.Mandelbrot,
        CenterX = -0.5, CenterY = 0, Zoom = 0.8, MaxIterations = 200,
        Width = 96, Height = 64,
        ColorMap = new SeeThroughStops(),
        Quality = QualityPreset.Standard,
        FractalParameters = new FractalParameters { Interior2DBackground = mode },
        ViewTransform = vt,
        Format = ImageFileFormat.Png,
    };

    private static uint[] Save(PosterRequest req)
    {
        string path = Path.Combine(Path.GetTempPath(), "ff-1283-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            PosterRenderer.RenderToFile(req with { Path = path }, default);
            using var bmp = SKBitmap.Decode(path);
            return bmp.Pixels.Select(c => (uint)c).ToArray();
        }
        finally { try { File.Delete(path); } catch { } }
    }

    [Theory]
    [InlineData(Interior2DBackgroundMode.Checkerboard)]
    [InlineData(Interior2DBackgroundMode.Transparent)]
    public void See_Through_Stops_Come_Out_Opaque_Over_The_Colour(Interior2DBackgroundMode mode)
    {
        var req = Request(mode);
        var plain = Save(req);
        Assert.Contains(plain, p => p >> 24 == 100);   // precondition: straight alpha in the file

        var flat = Save(PosterRenderer.Flattened(req, Blue));
        Assert.All(flat, p => Assert.Equal(0xFFu, p >> 24));
        // 0x808040 at alpha 100 over 2040C0, by hand: (c*100 + b*155) / 255.
        uint expected = 0xFF000000u | ((0x80 * 100 + 0x20 * 155) / 255u << 16)
                      | ((0x80 * 100 + 0x40 * 155) / 255u << 8) | ((0x40 * 100 + 0xC0 * 155) / 255u);
        for (int i = 0; i < flat.Length; i++)
            Assert.Equal(plain[i] >> 24 == 100 ? expected : plain[i], flat[i]);
        Assert.Contains(flat, p => p == 0xFF000000u);  // the opaque interior is untouched
        Assert.Equal(mode, req.FractalParameters.Interior2DBackground);   // the view's own setting too
    }

    [Fact]
    public void It_Holds_With_A_View_Transform_And_Null_Changes_Nothing()
    {
        var req = Request(Interior2DBackgroundMode.Checkerboard, ViewTransform.AcesFilmic);
        Assert.All(Save(PosterRenderer.Flattened(req, Blue)), p => Assert.Equal(0xFFu, p >> 24));
        Assert.Same(req, PosterRenderer.Flattened(req, null));
    }

    [Fact]
    public void The_Bars_Of_Fit_With_Bars_Are_Flattened_Too()
    {
        var req = Request(Interior2DBackgroundMode.Checkerboard) with
        { LetterboxInnerW = 60, LetterboxInnerH = 64, SurroundColor = 0x80FF0000u };
        Assert.Contains(Save(req), p => p >> 24 == 0x80);   // precondition: the bars are see-through
        var flat = Save(PosterRenderer.Flattened(req, Blue));
        Assert.All(flat, p => Assert.Equal(0xFFu, p >> 24));
        Assert.Equal(Interior2DBackgroundCompositor.Over(0x80FF0000u, Blue), flat[0]);
    }

    private static readonly string[] s_base = { "--x", "0", "--y", "0", "--zoom", "1", "--out", "o.png" };

    [Theory]
    [InlineData("#2040C0", Blue)]
    [InlineData("2040c0", Blue)]
    [InlineData("#802040C0", Blue)]   // the colour itself cannot be see-through
    public void The_Flag_Parses(string text, uint expected)
    {
        Assert.True(BatchOptions.TryParse(s_base.Concat(new[] { "--flatten", text }).ToArray(), 0, out var o, out var e), e);
        Assert.Equal(expected, o.Flatten);
        Assert.False(BatchOptions.TryParse(s_base.Concat(new[] { "--flatten", "white" }).ToArray(), 0, out _, out var bad));
        Assert.Contains("--flatten", bad);
    }

    [Fact]
    public void The_Command_Builder_Carries_A_Solid_Background_And_Reports_The_Others()
    {
        string cmd = BatchCommandBuilder.Build(new BatchCommandSnapshot { FlattenColor = Blue });
        Assert.Matches("--flatten \"?#2040C0", cmd);
        Assert.DoesNotContain("--flatten", BatchCommandBuilder.Build(new BatchCommandSnapshot()));

        bool Gap(Interior2DBackgroundMode m) => BatchCommandBuilder.DetectGaps(new BatchCommandSnapshot
        { Parameters = new FractalParameters { Interior2DBackground = m } }).Any(g => g.Contains("2D background"));
        Assert.True(Gap(Interior2DBackgroundMode.Gradient));
        Assert.True(Gap(Interior2DBackgroundMode.Image));
        Assert.True(Gap(Interior2DBackgroundMode.Transparent));
        Assert.False(Gap(Interior2DBackgroundMode.Checkerboard));
        Assert.False(Gap(Interior2DBackgroundMode.SolidColor));
    }

    [Fact]
    public void The_Poster_Form_Hands_It_To_The_Job_And_The_Command()
    {
        var vm = new PosterViewModel(new PosterFormServices { ScreenSize = () => (1920, 1080) });
        Assert.Null(vm.Job().Flatten);
        Assert.Equal("FFFFFF", vm.FlattenHex);
        var small = vm.Job();
        var (pw, ph) = PosterViewModel.PreviewSize(small);
        vm.SetPreview(small with { Width = pw, Height = ph }, pw, ph, 100, null);
        Assert.False(vm.IsPreviewStale);

        vm.Flatten = true;
        Assert.True(vm.IsPreviewStale);                    // it changes the picture
        Assert.Equal(0xFFFFFFFFu, vm.Job().Flatten);
        vm.FlattenHex = "2040C0";
        Assert.Equal(Blue, vm.Job().Flatten);
        vm.FlattenHex = "";                                // what the picker writes for its default
        Assert.Equal(0xFFFFFFFFu, vm.Job().Flatten);

        // The form's colour replaces the live view's; without one the live view's stays.
        var live = new[] { "--region", "A", "--flatten", "#111111", "--out", "x.png" };
        var merged = vm.Job().MergeInto(live);
        Assert.Equal("#FFFFFF", merged[merged.IndexOf("--flatten") + 1]);
        Assert.Single(merged, a => a == "--flatten");
        vm.Flatten = false;
        Assert.Contains("#111111", vm.Job().MergeInto(live));
    }
}
