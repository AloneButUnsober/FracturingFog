// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#1546 — data fields in a custom watermark's top line.</summary>
public class S1546WatermarkFieldsTests
{
    private static WatermarkFields Sample() => WatermarkFields.Of(FractalType.Mandelbrot, "Seahorse Valley", "Fire",
        "-0.75", "0.1", "1500", 2000, "High", 3840, 2160);

    [Fact]
    public void Every_field_is_filled_in()
    {
        var f = Sample();
        string text = string.Join("|", WatermarkFields.Names.Select(n => "{" + n + "}"));
        Assert.Equal($"{FractalTypeCatalog.LabelOf(FractalType.Mandelbrot)}|Seahorse Valley|Fire|-0.75|0.1|1500|2000|High|3840 x 2160|{f.Date}",
            WatermarkFields.Expand(text, () => f));
        Assert.Matches(@"^\d{4}-\d\d-\d\d$", f.Date);
    }

    [Theory]
    [InlineData("My picture", "My picture")]
    [InlineData("{Region} / {ZOOM}", "Seahorse Valley / 1500")]
    [InlineData("{nope} {} {zoom", "{nope} {} {zoom")]
    [InlineData("{{x}}", "{-0.75}")]
    public void Case_is_ignored_and_anything_else_stays_as_typed(string text, string expected)
        => Assert.Equal(expected, WatermarkFields.Expand(text, Sample));

    [Fact]
    public void Plain_text_never_asks_for_values()
        => Assert.Equal("plain", WatermarkFields.Expand("plain", () => throw new InvalidOperationException()));

    [Fact]
    public void A_value_that_looks_like_a_field_is_not_filled_in_again()
        => Assert.Equal("{theme}", WatermarkFields.Expand("{region}", () => Sample() with { Region = "{theme}" }));

    [Fact]
    public void The_resolver_fills_in_a_custom_and_a_region_watermark_but_not_the_default_line()
    {
        WatermarkRender R(WatermarkDef? custom, WatermarkDef? region, string name) => WatermarkResolver.Resolve(
            custom, region, false, custom != null, name, "Fire", "P", "1", new RgbDef(1, 2, 3), Sample);
        var def = new WatermarkDef { Name = "w", Text = "at {zoom}" };
        Assert.Equal("at 1500", R(def, null, "r").TopText);
        Assert.Equal("at 1500", R(null, def, "r").TopText);
        Assert.Equal("{zoom} - Fire", R(null, null, "{zoom}").TopText);   // a region's name is a name
        Assert.Equal("at {zoom}", def.Text);
        Assert.StartsWith("P v1", R(def, null, "r").SubText);
    }

    [Fact]
    public void A_view_gives_its_full_centre_and_a_zoom_past_double()
    {
        var s = new FractalViewState { CenterX = -0.5, CenterXLo = 1e-20, CenterY = 0.25, Zoom = 2 };
        var f = WatermarkFields.Of(s, null, null, 0, 10, 20);
        Assert.Equal("-0.49999999999999999999", f.X);
        Assert.Equal(("0.25", "2", "", "", ""), (f.Y, f.Zoom, f.Iterations, f.Region, f.Theme));
        Assert.Equal("1E+400", ZoomLog.Format(double.MaxValue, 400));
    }

    [Fact]
    public void A_poster_request_gives_the_saved_size_and_the_raised_iterations()
    {
        var req = new PosterRequest
        {
            FractalType = FractalType.Mandelbrot, Width = 40, Height = 20, CenterX = -0.75, CenterY = 0.1, Zoom = 1500,
            MaxIterations = 100, RegionName = "R", ThemeName = "T", Quality = QualityPreset.High,
            ColorMap = null!, FractalParameters = new FractalParameters(), Path = "", Format = ImageFileFormat.Png,
        };
        var f = PosterRenderer.WatermarkFieldsOf(req, 20, 40);
        Assert.Equal(("R", "T", "-0.75", "0.1", "1500", "100", "20 x 40"), (f.Region, f.Theme, f.X, f.Y, f.Zoom, f.Iterations, f.Size));
        req = req with { IterationRescue = new IterationRescueReport { RaisedTo = 400 } };
        Assert.Equal("400", PosterRenderer.WatermarkFieldsOf(req, 20, 40).Iterations);
    }

    [Fact]
    public void The_command_names_a_saved_watermark_and_reports_an_unsaved_one()
    {
        var named = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { WatermarkName = "My mark" });
        Assert.True(BatchOptions.TryParse(named.Args.ToArray(), 0, out var o, out var err), err);
        Assert.Equal("My mark", o.WatermarkName);
        Assert.DoesNotContain(named.Gaps, g => g.StartsWith("Watermark"));

        var draft = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { WatermarkUnsaved = true });
        Assert.DoesNotContain(BatchFlags.WatermarkName, draft.Args);
        Assert.Contains(draft.Gaps, g => g.StartsWith("Watermark"));
    }

    [Fact]
    public void The_editor_puts_a_field_at_the_cursor()
    {
        var vm = new WatermarkEditorViewModel(null) { Text = "at !" };
        WatermarkDef? shown = null;
        vm.PreviewRequested += (_, d) => shown = d;
        Assert.Equal(9, vm.InsertField("zoom", 3));
        Assert.Equal("at {zoom}!", vm.Text);
        Assert.Equal("at {zoom}!", shown?.Text);
    }

    [Fact]
    public void A_saved_picture_draws_the_values()
    {
        string dir = System.IO.Directory.CreateTempSubdirectory("ff1546").FullName;
        try
        {
            byte[] Draw(string text)
            {
                string path = System.IO.Path.Combine(dir, "p.png");
                PosterRenderer.RenderToFile(new PosterRequest
                {
                    FractalType = FractalType.Mandelbrot, Width = 320, Height = 120, CenterX = -0.75, CenterY = 0.1, Zoom = 1500,
                    MaxIterations = 60, RegionName = "R", Quality = QualityPreset.Draft, ColorMap = new HsvPalette(),
                    FractalParameters = new FractalParameters(), Path = path, Format = ImageFileFormat.Png,
                    SubText = "P", CustomWatermark = new WatermarkDef { Name = "w", Text = text },
                }, System.Threading.CancellationToken.None);
                return System.IO.File.ReadAllBytes(path);
            }
            var typed = Draw("R 1500 320 x 120");
            Assert.Equal(typed, Draw("{region} {zoom} {size}"));
            Assert.NotEqual(typed, Draw("{nope}"));
        }
        finally { System.IO.Directory.Delete(dir, true); }
    }
}
