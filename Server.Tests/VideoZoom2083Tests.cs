// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2083 — the Video Zoom "From → To" form (VideoZoomViewModel): it must build the
// same VideoZoomRequest the old code-built dialog did (target QD limbs, region
// iterations / quality, start from current view or a region, reverse via ⇄, the
// Ultra clamp, timing, slideshow fields, Output profile), remember its choices
// in the shell-owned VideoZoomChoices, and parse pasted coordinates. Also guards
// that the dialog is an .axaml view with no s_videoDialog* statics left.

using System;
using System.IO;
using System.Linq;

using FracturingFog.Abstractions;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection("OutputProfileStore")]
public sealed class VideoZoom2083Tests : IDisposable
{
    private const double Cap = 5e27;

    private static readonly VideoZoomPoint Classic = new(-0.5, 0, 0, 0, 0, 0, 0, 0, 0.13, "Mandelbrot");
    private static readonly VideoZoomPoint Live =
        new(-0.743643887037151, 1.2e-17, 3e-34, 0, 0.13182590420533, -4e-18, 0, 0, 2.5e9, "Mandelbrot");
    private static readonly VideoZoomRegion Seahorse =
        new("Seahorse", new VideoZoomPoint(-0.75, 1e-18, 0, 0, 0.1, 0, 0, 0, 1e6, "Mandelbrot"), 4000, "High");
    private static readonly VideoZoomRegion JuliaSpot =
        new("Julia spot", new VideoZoomPoint(0.1, 0, 0, 0, 0.2, 0, 0, 0, 50, "Julia"), 500, null);

    public VideoZoom2083Tests()
    {
        Directory.CreateDirectory(AppDataPaths.Root);
        OutputProfileStore.ResetForTests();
    }

    public void Dispose() => OutputProfileStore.ResetForTests();

    private static VideoZoomViewModel Vm(VideoZoomChoices? choices = null, VideoZoomPoint? live = null)
        => new(live ?? Live, Classic, new[] { Seahorse, JuliaSpot }, Cap, choices);

    [Fact]
    public void Default_is_classic_to_the_current_view_with_every_limb_kept()
    {
        var vm = Vm();
        var r = vm.BuildRequest(slideshow: false)!;

        Assert.Equal(Live.CXHi, r.TargetCXHi);
        Assert.Equal(Live.CXLo, r.TargetCXLo);
        Assert.Equal(Live.CX2, r.TargetCX2);
        Assert.Equal(Live.CYLo, r.TargetCYLo);
        Assert.Equal(Live.Zoom, r.TargetZoom);
        Assert.False(r.IsReverse);
        Assert.False(r.StartFromCurrentView);
        Assert.Null(r.StartRegionName);
        Assert.Null(r.TargetRegionName);
        Assert.Equal(8.0, r.Seconds);          // Medium
        Assert.False(r.IsSlideshow);
    }

    [Fact]
    public void A_shallow_current_view_target_is_floored_at_zoom_100()
    {
        var vm = Vm(live: Classic);
        Assert.Equal(100, vm.BuildRequest(false)!.TargetZoom);
    }

    [Fact]
    public void Region_target_carries_its_iterations_quality_and_name()
    {
        var vm = Vm();
        vm.Target.KindIndex = 1;                 // Region
        vm.Target.RegionName = "Seahorse";
        var r = vm.BuildRequest(false)!;

        Assert.Equal(-0.75, r.TargetCXHi);
        Assert.Equal(1e-18, r.TargetCXLo);
        Assert.Equal(1e6, r.TargetZoom);
        Assert.Equal(4000, r.TargetIterations);
        Assert.Equal("High", r.TargetQualityPresetName);
        Assert.Equal("Seahorse", r.TargetRegionName);
    }

    [Fact]
    public void Coordinates_target_parses_pipe_limbs_and_clamps_to_the_Ultra_cap()
    {
        var vm = Vm();
        vm.Target.KindIndex = 2;                 // Coordinates…
        vm.Target.CXText = "-1.25|1e-20";
        vm.Target.CYText = "0.02";
        vm.Target.ZoomText = "1e40";
        var r = vm.BuildRequest(false)!;

        Assert.Equal(-1.25, r.TargetCXHi);
        Assert.Equal(1e-20, r.TargetCXLo);
        Assert.Equal(Cap, r.TargetZoom);
        Assert.True(vm.HasCapNote);
    }

    [Fact]
    public void Bad_coordinates_or_custom_seconds_block_Start_with_a_message()
    {
        var vm = Vm();
        vm.Target.KindIndex = 2;
        vm.Target.ZoomText = "-3";
        Assert.Null(vm.BuildRequest(false));
        Assert.Contains("Zoom", vm.ErrorText);

        vm.Target.ZoomText = "1e5";
        vm.SpeedIndex = 3;                       // Custom
        vm.CustomSecondsText = "0.1";
        Assert.Null(vm.BuildRequest(false));
        Assert.Contains("Custom duration", vm.ErrorText);

        vm.CustomSecondsText = "42";
        Assert.Equal(42, vm.BuildRequest(false)!.Seconds);
        Assert.False(vm.HasError);
    }

    [Fact]
    public void From_current_view_or_a_region_sets_the_start()
    {
        var vm = Vm();
        vm.Origin.KindIndex = 1;                 // Current view
        Assert.True(vm.BuildRequest(false)!.StartFromCurrentView);

        vm.Origin.KindIndex = 2;                 // Region
        vm.Origin.RegionName = "Seahorse";
        var r = vm.BuildRequest(false)!;
        Assert.False(r.StartFromCurrentView);
        Assert.Equal("Seahorse", r.StartRegionName);
        Assert.False(vm.HasTypeNote);

        vm.Origin.RegionName = "Julia spot";     // type differs from the Mandelbrot target
        Assert.True(vm.HasTypeNote);
    }

    [Fact]
    public void Swap_is_a_reverse_zoom_that_ends_at_the_classic_view()
    {
        var vm = Vm();
        vm.Origin.KindIndex = 2;
        vm.Origin.RegionName = "Seahorse";
        vm.SwapCommand.Execute().Subscribe();

        Assert.True(vm.IsSwapped);
        Assert.Same(vm.Target, vm.StartCard);
        Assert.Same(vm.Origin, vm.EndCard);
        Assert.True(vm.Origin.IsLocked);
        Assert.Equal("Classic full view", vm.EndCard.Summary);

        var r = vm.BuildRequest(false)!;
        Assert.True(r.IsReverse);
        Assert.Null(r.StartRegionName);          // reverse ignores the start choice
        Assert.False(r.StartFromCurrentView);

        // Depth runs from the target back out to the classic view.
        Assert.True(vm.StartDecade > vm.EndDecade);
        Assert.Contains("zoom out", vm.DepthText);
    }

    [Fact]
    public void Depth_counts_the_powers_of_ten_covered()
    {
        var vm = Vm();
        Assert.Equal(Math.Log10(0.13), vm.StartDecade!.Value, 9);
        Assert.Equal(Math.Log10(2.5e9), vm.EndDecade!.Value, 9);
        Assert.Contains("zoom in 10.3 powers of ten", vm.DepthText);
        Assert.Equal(Math.Log10(Cap), vm.MaxDecades, 9);
    }

    [Fact]
    public void Slideshow_takes_timing_motion_themes_and_the_profile_only()
    {
        OutputProfileStore.Current.Record = true;
        OutputProfileStore.Current.TaaSmoothing = 70;
        var vm = Vm();
        vm.SpeedIndex = 3;
        vm.CustomSecondsText = "20";
        vm.IsConstantRate = true;
        vm.MotionIndex = (int)VideoMotionMode.KenBurns;
        vm.OrbitDegrees = 90;
        vm.ThemeFade = true;
        vm.ThemesPerZoom = 5;
        vm.UseRegionWatermark = true;
        var r = vm.BuildRequest(slideshow: true)!;

        Assert.True(r.IsSlideshow);
        Assert.Equal(20, r.SlideshowSecondsOverride);
        Assert.True(r.IsConstantRate);
        Assert.Equal(VideoMotionMode.KenBurns, r.Motion);
        Assert.Equal(90, r.OrbitDegrees);
        Assert.True(r.ThemeFadeEnabled);
        Assert.Equal(5, r.ThemesPerLeg);
        Assert.True(r.UseRegionWatermark);
        Assert.True(r.Record);
        Assert.Equal(70, r.TaaSmoothing);

        vm.SpeedIndex = 0;                       // a preset speed: the slideshow keeps its own timing
        Assert.Null(vm.BuildRequest(true)!.SlideshowSecondsOverride);
    }

    [Fact]
    public void Choices_are_remembered_for_the_session()
    {
        var choices = new VideoZoomChoices();
        var vm = Vm(choices);
        vm.Origin.KindIndex = 2;
        vm.Origin.RegionName = "Seahorse";
        vm.Target.KindIndex = 1;
        vm.Target.RegionName = "Julia spot";
        vm.SpeedIndex = 2;
        vm.MotionIndex = (int)VideoMotionMode.Hold;
        vm.OrbitDegrees = 45;
        vm.StartCommand.Execute().Subscribe();
        Assert.NotNull(vm.Result);

        var again = Vm(choices);
        Assert.Equal(2, again.Origin.KindIndex);
        Assert.Equal("Seahorse", again.Origin.RegionName);
        Assert.Equal(1, again.Target.KindIndex);
        Assert.Equal("Julia spot", again.Target.RegionName);
        Assert.Equal(2, again.SpeedIndex);
        Assert.Equal((int)VideoMotionMode.Hold, again.MotionIndex);
        Assert.Equal(45m, again.OrbitDegrees);
    }

    [Fact]
    public void Cancel_returns_no_request()
    {
        var vm = Vm();
        bool? closed = null;
        vm.CloseRequested += (_, ok) => closed = ok;
        vm.CancelCommand.Execute().Subscribe();
        Assert.False(closed);
        Assert.Null(vm.Result);
    }

    [Theory]
    [InlineData("-0.75 0.1 1e6", "-0.75", "0.1", "1e6")]
    [InlineData("-0.75, 0.1, 1e6", "-0.75", "0.1", "1e6")]
    [InlineData("cx=-0.75|1e-18\ncy=0.1\nzoom=2.5e9", "-0.75|1e-18", "0.1", "2.5e9")]
    [InlineData("zoom: 40 cx: 0.25 cy: -0.5", "0.25", "-0.5", "40")]
    public void Pasted_views_parse(string text, string cx, string cy, string zoom)
    {
        Assert.True(VideoZoomViewModel.TryParsePastedView(text, out var x, out var y, out var z));
        Assert.Equal((cx, cy, zoom), (x, y, z));
    }

    [Theory]
    [InlineData("")]
    [InlineData("-0.75 0.1")]
    [InlineData("a b c")]
    [InlineData("-0.75 0.1 -5")]
    public void Bad_pastes_are_refused(string text)
        => Assert.False(VideoZoomViewModel.TryParsePastedView(text, out _, out _, out _));

    [Fact]
    public void Paste_switches_the_target_to_coordinates()
    {
        var vm = Vm();
        Assert.True(vm.Target.PasteCoordinates("0.3 -0.02 5e7"));
        Assert.True(vm.Target.IsCoordinates);
        var r = vm.BuildRequest(false)!;
        Assert.Equal(0.3, r.TargetCXHi);
        Assert.Equal(5e7, r.TargetZoom);
    }

    [Fact]
    public void The_form_is_an_axaml_view_and_the_statics_are_gone()
    {
        string root = ParamFormXaml.RepoRoot();
        string dialogs = File.ReadAllText(Path.Combine(root, "Hosting", "AvaloniaDialogs.cs"));
        Assert.DoesNotContain("s_videoDialog", dialogs);
        Assert.Contains("new VideoZoomView { DataContext = vm }", dialogs);
        Assert.DoesNotContain("\"vidspeed\"", dialogs);

        string view = File.ReadAllText(Path.Combine(root, "UI.Avalonia", "Views", "VideoZoomView.axaml"));
        foreach (var b in new[] { "SwapCommand", "StartCard", "EndCard", "ZoomDepthBar", "SpeedIndex", "MotionIndex", "OrbitDegrees", "ThemeFade", "OutputProfileLine" })
            Assert.Contains(b, view);
    }
}
