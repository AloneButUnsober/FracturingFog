// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2085 — the Poster form (Poster Print + Poster Preview merged).
//   * PosterFraming: the overlay's screen frame agrees with the complex spans the
//     export actually renders (an independent calculation, not the same formula).
//   * PosterRenderer.WithFraming: the shared View / Letterbox reconciliation used
//     by the live export and the batch.
//   * Batch parity: --fit / --fit-frame / --rotate / --dpi / --watermark-name parse,
//     validate, sit in the catalog, and the form's "Copy as command" round-trips.
//   * PosterViewModel: paper presets, units, orientation, ratio lock, DPI, framing,
//     stale preview, read-out and warning.

using System;
using System.Linq;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class PosterForm2085Tests
{
    // ── Framing maths ───────────────────────────────────────────────────────

    // Complex units across a W×H buffer at zoom z (the calculator's mapping).
    private static (double X, double Y) Span(int w, int h, double z)
        => (w * 3.5 / Math.Max(w, h) / z, h * 3.5 / Math.Max(w, h) / z);

    [Theory]
    [InlineData(1920, 1080, 7200, 10800)]   // landscape screen, portrait poster
    [InlineData(1920, 1080, 10800, 7200)]   // landscape poster, 3:2
    [InlineData(1280, 734, 5760, 1080)]     // ultrawide
    [InlineData(1080, 1920, 3840, 2160)]    // portrait screen, landscape output
    public void Screen_frame_matches_the_rendered_complex_spans(int sw, int sh, int ow, int oh)
    {
        const double z = 3.0;
        var screen = Span(sw, sh, z);
        foreach (var mode in new[] { PosterAspectMode.Aspect, PosterAspectMode.View })
        {
            double f = mode == PosterAspectMode.View ? PosterFraming.ViewZoomFactor(sw, sh, ow, oh) : 1.0;
            var output = Span(ow, oh, z * f);
            var (fw, fh) = PosterFraming.ScreenFrame(sw, sh, ow, oh, mode);
            Assert.Equal(screen.X / output.X, fw / ow, 9);
            Assert.Equal(screen.Y / output.Y, fh / oh, 9);
        }
    }

    [Theory]
    [InlineData(1920, 1080, 7200, 10800)]
    [InlineData(1280, 734, 5760, 1080)]
    public void Show_more_keeps_the_whole_view_and_touches_one_side(int sw, int sh, int ow, int oh)
    {
        var (fw, fh) = PosterFraming.ScreenFrame(sw, sh, ow, oh, PosterAspectMode.View);
        Assert.True(fw <= ow + 1e-6 && fh <= oh + 1e-6);
        Assert.Equal(1.0, Math.Max(fw / ow, fh / oh), 6);
        Assert.Equal((double)sw / sh, fw / fh, 6);
    }

    [Fact]
    public void Fit_with_bars_frame_is_the_letterbox_inner_rect()
    {
        var (iw, ih) = PosterFraming.LetterboxInner(1920, 1080, 7200, 10800);
        var (fw, fh) = PosterFraming.ScreenFrame(1920, 1080, 7200, 10800, PosterAspectMode.Letterbox);
        Assert.InRange(Math.Abs(fw - iw), 0, 1.0);
        Assert.InRange(Math.Abs(fh - ih), 0, 1.0);
        Assert.Equal(7200, iw);   // the width is the limiting side
    }

    [Fact]
    public void Fill_crop_cuts_the_sides_of_a_landscape_view_on_portrait_paper()
    {
        var (fw, fh) = PosterFraming.ScreenFrame(1920, 1080, 7200, 10800, PosterAspectMode.Aspect);
        Assert.True(fw > 7200);    // the view is wider than the paper: sides cut
        Assert.True(fh < 10800);   // and the paper shows more above and below
    }

    [Fact]
    public void Render_size_transposes_when_turned()
    {
        Assert.Equal((10800, 7200), PosterFraming.RenderSize(7200, 10800, rotate: true));
        Assert.Equal((7200, 10800), PosterFraming.RenderSize(7200, 10800, rotate: false));
        Assert.Equal((10800, 7200), new PosterJob(7200, 10800, true, PosterAspectMode.Aspect, FrameW: 1920, FrameH: 1080, null, "png").RenderSize);
    }

    [Theory]
    [InlineData("crop", PosterAspectMode.Aspect)]
    [InlineData("more", PosterAspectMode.View)]
    [InlineData("bars", PosterAspectMode.Letterbox)]
    [InlineData("Letterbox", PosterAspectMode.Letterbox)]
    public void Fit_tokens_round_trip(string token, PosterAspectMode mode)
    {
        Assert.True(PosterFraming.TryParseToken(token, out var m));
        Assert.Equal(mode, m);
        Assert.True(PosterFraming.TryParseToken(PosterFraming.Token(m), out var back));
        Assert.Equal(m, back);
    }

    [Fact]
    public void Mode_labels_follow_the_board()
    {
        Assert.Equal("Fill (crop)", PosterFraming.Label(PosterAspectMode.Aspect));
        Assert.Equal("Show more", PosterFraming.Label(PosterAspectMode.View));
        Assert.Equal("Fit with bars", PosterFraming.Label(PosterAspectMode.Letterbox));
    }

    // ── WithFraming (live export + batch) ───────────────────────────────────

    private static PosterRequest Req(int w, int h, double zoom = 2.0, double zoomLog10 = double.NaN)
        => new() { Width = w, Height = h, Zoom = zoom, ZoomLog10 = zoomLog10 };

    [Fact]
    public void With_framing_crop_is_unchanged()
    {
        var r = Req(7200, 10800);
        Assert.Same(r, PosterRenderer.WithFraming(r, 1920, 1080, PosterAspectMode.Aspect));
    }

    [Fact]
    public void With_framing_more_rescales_the_zoom()
    {
        var r = PosterRenderer.WithFraming(Req(7200, 10800), 1920, 1080, PosterAspectMode.View);
        Assert.Equal(2.0 * PosterFraming.ViewZoomFactor(1920, 1080, 7200, 10800), r.Zoom, 12);
        Assert.Equal(0, r.LetterboxInnerW);
    }

    [Fact]
    public void With_framing_bars_sets_the_inner_rect_and_its_zoom()
    {
        var r = PosterRenderer.WithFraming(Req(7200, 10800), 1920, 1080, PosterAspectMode.Letterbox);
        var (iw, ih) = PosterFraming.LetterboxInner(1920, 1080, 7200, 10800);
        Assert.Equal((iw, ih), (r.LetterboxInnerW, r.LetterboxInnerH));
        Assert.Equal(2.0 * PosterFraming.ViewZoomFactor(1920, 1080, iw, ih), r.Zoom, 12);
    }

    [Fact]
    public void With_framing_past_double_shifts_the_log_zoom()
    {
        var r = PosterRenderer.WithFraming(Req(7200, 10800, zoom: 1e300, zoomLog10: 400), 1920, 1080, PosterAspectMode.View);
        Assert.Equal(400 + Math.Log10(PosterFraming.ViewZoomFactor(1920, 1080, 7200, 10800)), r.ZoomLog10, 9);
    }

    // ── Batch flags ─────────────────────────────────────────────────────────

    private static BatchOptions Parse(params string[] extra)
    {
        var args = new[] { "--x", "-0.5", "--y", "0", "--zoom", "1", "--out", "p.png" }.Concat(extra).ToArray();
        Assert.True(BatchOptions.TryParse(args, 0, out var o, out var err), err);
        return o;
    }

    private static string ParseError(params string[] extra)
    {
        var args = new[] { "--x", "-0.5", "--y", "0", "--zoom", "1", "--out", "p.png" }.Concat(extra).ToArray();
        Assert.False(BatchOptions.TryParse(args, 0, out _, out var err));
        return err ?? "";
    }

    [Fact]
    public void Poster_flags_parse()
    {
        var o = Parse("--fit", "bars", "--fit-frame", "1920,1080", "--rotate", "--dpi", "300", "--watermark-name", "Studio");
        Assert.Equal(PosterAspectMode.Letterbox, o.Fit);
        Assert.Equal((1920, 1080), o.FitFrame);
        Assert.True(o.Rotate);
        Assert.Equal(300, o.Dpi);
        Assert.Equal("Studio", o.WatermarkName);
        Assert.Equal((1280, 720), Parse("--fit-frame", "1280x720").FitFrame);
    }

    [Fact]
    public void Poster_flags_validate()
    {
        Assert.Equal(PosterAspectMode.View, Parse("--fit", "more").Fit);   // a note at render time, not an error
        Assert.Contains("crop, more or bars", ParseError("--fit", "wide"));
        Assert.Contains("--no-watermark", ParseError("--watermark-name", "Studio", "--no-watermark"));
        Assert.Contains("image mode only", ParseError("--mode", "video", "--rotate"));
        Assert.Contains("--dpi", ParseError("--dpi", "0"));
        Assert.Contains("--fit-frame", ParseError("--fit-frame", "1920"));
    }

    [Fact]
    public void Poster_flags_are_in_the_catalog()
    {
        foreach (var f in new[] { BatchFlags.Fit, BatchFlags.FitFrame, BatchFlags.Rotate, BatchFlags.Dpi, BatchFlags.WatermarkName })
            Assert.NotNull(BatchFlagCatalog.Find(f));
        Assert.Equal(PosterFraming.FitTokens, BatchFlagCatalog.Find(BatchFlags.Fit)!.Choices);
        Assert.Equal(BatchFlagSource.Watermark, BatchFlagCatalog.Find(BatchFlags.WatermarkName)!.Source);
    }

    [Fact]
    public void Copy_as_command_round_trips_through_the_parser()
    {
        var job = new PosterJob(7200, 10800, true, PosterAspectMode.View, FrameW: 1920, FrameH: 1080, "Studio", "tiff", 300);
        var live = new[] { "--x", "-0.5", "--y", "0", "--zoom", "1", "--width", "1920", "--height", "1080", "--out", "old.png" };
        var args = job.MergeInto(live);
        Assert.Single(args, a => a == BatchFlags.Width);
        Assert.Single(args, a => a == BatchFlags.Out);
        Assert.True(BatchOptions.TryParse(args.ToArray(), 0, out var o, out var err), err);
        Assert.Equal((7200, 10800), (o.Width, o.Height));
        Assert.True(o.Rotate);
        Assert.Equal(300, o.Dpi);
        Assert.Equal(PosterAspectMode.View, o.Fit);
        Assert.Equal((1920, 1080), o.FitFrame);
        Assert.Equal("Studio", o.WatermarkName);
        Assert.Equal("poster.tiff", o.OutputPath);

        // And the Command panel's composer accepts it without dropping a flag.
        var composer = new CommandComposer();
        composer.Load(args);
        Assert.Null(composer.Validate());
        Assert.Equal("1920,1080", composer.ValueOf(BatchFlags.FitFrame));
        Assert.True(composer.IsSelected(BatchFlags.Rotate));
    }

    [Fact]
    public void Crop_needs_no_frame_in_the_command()
    {
        var args = new PosterJob(3840, 2160, false, PosterAspectMode.Aspect, FrameW: 1920, FrameH: 1080, null, "png").BatchArgs();
        Assert.DoesNotContain(BatchFlags.Fit, args);
        Assert.DoesNotContain(BatchFlags.FitFrame, args);
        Assert.DoesNotContain(BatchFlags.WatermarkName, args);
    }

    // ── DPI in the file ─────────────────────────────────────────────────────

    [Fact]
    public void Png_records_the_print_dpi_before_the_image_data()
    {
        var px = Enumerable.Repeat(0xFF336699u, 32 * 16).ToArray();
        using var ms = new System.IO.MemoryStream();
        ParallelPngWriter.Write(ms, px, 32, 16, dpi: 300);
        var bytes = ms.ToArray();
        int phys = IndexOf(bytes, "pHYs"u8), idat = IndexOf(bytes, "IDAT"u8);
        Assert.True(phys > 0 && phys < idat);
        uint ppm = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(phys + 4));
        Assert.Equal(11811u, ppm);                 // 300 / 0.0254 m
        Assert.Equal(300.0, ppm * 0.0254, 1);      // reads back as 300 DPI
        Assert.Equal(1, bytes[phys + 12]);         // unit: the metre

        using var plain = new System.IO.MemoryStream();
        ParallelPngWriter.Write(plain, px, 32, 16);
        Assert.Equal(-1, IndexOf(plain.ToArray(), "pHYs"u8));   // no DPI: unchanged output
    }

    private static int IndexOf(byte[] hay, ReadOnlySpan<byte> needle) => hay.AsSpan().IndexOf(needle);

    // ── Form ────────────────────────────────────────────────────────────────

    private static PosterViewModel Vm(Func<PosterJob, long>? estimate = null, long avail = 0, params string[] marks)
        => new(new PosterFormServices
        {
            ScreenSize = () => (1920, 1080),
            EstimateBytes = estimate,
            AvailableBytes = () => avail,
            WatermarkNames = marks,
        });

    [Fact]
    public void Default_is_a_24_by_36_inch_portrait_at_300_dpi()
    {
        var vm = Vm();
        Assert.Equal((7200, 10800), (vm.PixelWidth, vm.PixelHeight));
        Assert.True(vm.IsPortrait);
        Assert.Contains(vm.Presets, p => p.Label == "24 × 36 in" && p.IsChecked);
    }

    [Fact]
    public void A4_preset_and_units()
    {
        var vm = Vm();
        vm.Presets.Single(p => p.Label == "A4").IsChecked = true;
        Assert.Equal((2480, 3508), (vm.PixelWidth, vm.PixelHeight));   // 210 × 297 mm at 300 DPI
        vm.Unit = PaperUnit.Cm;
        Assert.Equal(21.0m, vm.WidthValue);
        Assert.Equal(29.7m, vm.HeightValue);
        vm.Unit = PaperUnit.Px;
        Assert.Equal(2480m, vm.WidthValue);
    }

    [Fact]
    public void Orientation_swaps_width_and_height()
    {
        var vm = Vm();
        vm.OrientationItems[1].IsChecked = true;   // Landscape
        Assert.Equal((10800, 7200), (vm.PixelWidth, vm.PixelHeight));
        Assert.False(vm.IsPortrait);
        vm.Presets.Single(p => p.Label == "Letter").IsChecked = true;   // paper keeps the orientation
        Assert.Equal((3300, 2550), (vm.PixelWidth, vm.PixelHeight));
    }

    [Fact]
    public void Typing_a_side_makes_it_custom_and_the_lock_keeps_the_ratio()
    {
        var vm = Vm();
        vm.WidthValue = 12;
        Assert.Equal((3600, 10800), (vm.PixelWidth, vm.PixelHeight));
        Assert.True(vm.Presets.Single(p => p.Preset == null).IsChecked);   // Custom
        vm.RatioLock = true;
        vm.HeightValue = 18;
        Assert.Equal((1800, 5400), (vm.PixelWidth, vm.PixelHeight));
    }

    [Fact]
    public void Dpi_keeps_paper_size_but_a_screen_size_keeps_pixels()
    {
        var vm = Vm();
        vm.DpiItems[2].IsChecked = true;   // 600
        Assert.Equal((14400, 21600), (vm.PixelWidth, vm.PixelHeight));
        vm.Presets.Single(p => p.Label == "4K UHD").IsChecked = true;
        Assert.Equal((3840, 2160), (vm.PixelWidth, vm.PixelHeight));
        vm.DpiItems[0].IsChecked = true;   // 150
        Assert.Equal((3840, 2160), (vm.PixelWidth, vm.PixelHeight));
        vm.DpiItems[3].IsChecked = true;   // Custom
        Assert.True(vm.IsCustomDpi);
        vm.DpiValue = 254;
        Assert.Equal(254, vm.Job().Dpi);
    }

    [Fact]
    public void Mode_and_turn_move_the_frame()
    {
        var vm = Vm();
        Assert.True(vm.FrameW > 1);                      // Fill (crop): the view's sides are cut
        vm.Mode = PosterAspectMode.View;
        Assert.True(vm.FrameW <= 1 + 1e-9 && vm.FrameH <= 1 + 1e-9);
        Assert.True(vm.Modes.Single(m => m.Mode == PosterAspectMode.View).IsChecked);
        vm.Mode = PosterAspectMode.Aspect;
        vm.Rotate = true;                                // a landscape render turned onto portrait paper
        var (rw, rh) = PosterFraming.ScreenFrame(1920, 1080, 10800, 7200, PosterAspectMode.Aspect);
        Assert.Equal(rh / 7200, vm.FrameW, 9);
        Assert.Equal(rw / 10800, vm.FrameH, 9);
        Assert.Equal("your screen (16:9)", vm.FrameLabel);
    }

    [Fact]
    public void Job_carries_everything_the_export_needs()
    {
        var vm = Vm(marks: "Studio");
        vm.Mode = PosterAspectMode.Letterbox;
        vm.Format = "bmp";
        Assert.Null(vm.Job().WatermarkName);
        vm.Watermark = "Studio";
        var j = vm.Job();
        Assert.Equal(new PosterJob(7200, 10800, false, PosterAspectMode.Letterbox, FrameW: 1920, FrameH: 1080, "Studio", "bmp", 300), j);
    }

    [Fact]
    public void Preview_goes_stale_on_framing_changes_only()
    {
        var vm = Vm(marks: "Studio");
        var small = vm.Job() with { Width = PosterViewModel.PreviewSize(vm.Job()).W, Height = PosterViewModel.PreviewSize(vm.Job()).H };
        Assert.Equal((1067, 1600), (small.Width, small.Height));
        vm.SetPreview(small, small.Width, small.Height, 2000, null);
        Assert.False(vm.IsPreviewStale);
        vm.Watermark = "Studio";
        vm.Format = "tiff";
        Assert.False(vm.IsPreviewStale);                 // the pixels don't change
        vm.Mode = PosterAspectMode.View;
        Assert.True(vm.IsPreviewStale);
        Assert.Contains("settings changed", vm.StaleText);
    }

    [Fact]
    public void Read_out_scales_the_preview_time_and_warns_on_memory()
    {
        var vm = Vm(estimate: j => (long)j.Width * j.Height * 40, avail: 4L << 30);
        Assert.Contains("77.8 MP", vm.OutputText);
        Assert.Contains("render a preview", vm.TimeText);
        vm.SetPreview(vm.Job() with { Width = 1067, Height = 1600 }, 1067, 1600, 1000, null);
        // 77.76 MP / 1.7072 MP × 1 s ≈ 46 s.
        Assert.Contains("46 s", vm.TimeText);
        Assert.True(vm.HasMemoryWarning);                // ~2.9 GB of 4 GB
        Assert.Contains("#191", vm.MemoryWarning);
        vm.DpiItems[0].IsChecked = true;                 // 150 DPI: a quarter of the pixels
        Assert.False(vm.HasMemoryWarning);
    }

    [Fact]
    public async Task Render_preview_uses_the_capped_job_and_render_hands_back_the_full_one()
    {
        PosterJob? rendered = null, saved = null;
        var vm = new PosterViewModel(new PosterFormServices
        {
            ScreenSize = () => (1920, 1080),
            RenderPreview = (j, ct) => { rendered = j; return Task.FromResult<PosterPreviewPixels?>(new PosterPreviewPixels(new uint[j.Width * j.Height], j.Width, j.Height, 500)); },
            ToImage = _ => null,   // no Avalonia platform in the test host
            Render = j => saved = j,
        });
        vm.Mode = PosterAspectMode.Letterbox;
        await vm.RenderPreviewAsync();
        Assert.Equal((1067, 1600), (rendered!.Width, rendered.Height));
        Assert.Equal(PosterAspectMode.Letterbox, rendered.Fit);   // the preview carries the framing mode
        Assert.Contains("up to date", vm.StaleText);              // the preview was recorded
        Assert.Equal((1067, 1600), (vm.PreviewPixelWidth, vm.PreviewPixelHeight));
        bool closed = false;
        vm.CloseRequested += (_, ok) => closed = ok;
        vm.RenderCommand.Execute().Subscribe();
        Assert.True(closed);
        Assert.Equal((7200, 10800), (saved!.Width, saved.Height));
    }
}
