// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2080 — Animation Editor redesign: the shared motion sampler (AnimationMotion)
// that both the animators and the editor's curves use, and the editor view model
// (animated-only list, picker, target chips, shapes, curves, scrub, frame cost,
// loading the old editor's placeholder tracks, the Lissajous centre round trip).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using FracturingFog;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls.AnimationEditor;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.ViewModels.Animation;
using Xunit;

using FakeService = FracturingFog.Server.Tests.AnimationLifecycleTests.FakeService;

namespace FracturingFog.Server.Tests;

[Collection(AnimationBusHostCollection.Name)]   // #2198: the static AnimationBusHost
public sealed class AnimationEditor2080Tests
{
    // ── Shared sampler = what the animators play ───────────────────────────

    public static IEnumerable<object[]> ScalarModes()
        => new[] { AnimationMode.Hold, AnimationMode.Sine, AnimationMode.Triangle, AnimationMode.Linear, AnimationMode.Lissajous }
            .Select(m => new object[] { m });

    [Theory]
    [MemberData(nameof(ScalarModes))]
    public void Scalar_animator_plays_exactly_what_the_sampler_draws(AnimationMode mode)
    {
        var track = new AnimationTrack { ParamName = "X", Mode = mode, Min = -1.5, Max = 2.5, FrequencyHz = 0.37, PhaseOffsetRadians = 0.4 };
        double got = double.NaN;
        var a = new DoubleProceduralAnimator(track, v => got = v);
        double phase = track.PhaseOffsetRadians;
        for (int i = 0; i < 50; i++)
        {
            double dt = 0.013 + 0.007 * (i % 5);
            a.Tick(dt);
            phase += 2.0 * Math.PI * track.FrequencyHz * dt;          // the animator's integration
            Assert.Equal(AnimationMotion.Scalar(track, phase), got);  // bit-identical
        }
        // And the closed form the curves use agrees to rounding.
        double t = Enumerable.Range(0, 50).Sum(i => 0.013 + 0.007 * (i % 5));
        Assert.Equal(AnimationMotion.Scalar(track, AnimationMotion.PhaseAt(track, t)), got, 9);
    }

    [Theory]
    [InlineData(AnimationMode.Lissajous, 0.6, 0.6)]
    [InlineData(AnimationMode.Lissajous, 0.3, 0.8)]
    [InlineData(AnimationMode.CardioidApproach, 0.02, 0.2)]
    [InlineData(AnimationMode.Sine, 0.1, 0.9)]
    public void Complex_animator_plays_exactly_what_the_sampler_draws(AnimationMode mode, double min, double max)
    {
        var track = new AnimationTrack
        {
            ParamName = "JuliaC", Mode = mode, Min = min, Max = max, FrequencyHz = 0.21,
            PhaseOffsetRadians = 0.3, CenterX = -0.75, CenterY = 0.1,
        };
        Complex got = default;
        var a = new ComplexProceduralAnimator(track, v => got = v);
        double phase = track.PhaseOffsetRadians;
        for (int i = 0; i < 40; i++)
        {
            a.Tick(0.05);
            phase += 2.0 * Math.PI * track.FrequencyHz * 0.05;
            Assert.Equal(AnimationMotion.ComplexAt(track, phase), got);
        }
    }

    [Fact]
    public void Shapes_hit_their_known_points()
    {
        Assert.Equal(0.0, AnimationMotion.TriangleUnit(0), 12);
        Assert.Equal(1.0, AnimationMotion.TriangleUnit(Math.PI), 12);
        Assert.Equal(0.5, AnimationMotion.SawtoothUnit(Math.PI), 12);
        Assert.Equal(0.5, AnimationMotion.Unit(AnimationMode.Sine, 0), 12);
        Assert.Equal(1.0, AnimationMotion.Unit(AnimationMode.Sine, Math.PI / 2), 12);
        Assert.Equal(0.0, AnimationMotion.Unit(AnimationMode.Hold, 1.234), 12);

        Assert.Equal(3.0, AnimationMotion.Quantize(AnimatableParamKind.ScalarInt, 2.6));
        Assert.Equal(2.0, AnimationMotion.Quantize(AnimatableParamKind.Enum, 2.4));
        Assert.Equal(2.4, AnimationMotion.Quantize(AnimatableParamKind.ScalarDouble, 2.4));

        Assert.True(AnimationMotion.IsComplexOnly(AnimationMode.CardioidApproach));
        Assert.False(AnimationMotion.IsComplexOnly(AnimationMode.Sine));
        Assert.Equal(40.0, AnimationMotion.RepeatSeconds(new AnimationTrack { Mode = AnimationMode.Lissajous, Min = 0.2, Max = 0.4, FrequencyHz = 0.1 }), 9);
        Assert.Equal(10.0, AnimationMotion.RepeatSeconds(new AnimationTrack { Mode = AnimationMode.Lissajous, Min = 0.4, Max = 0.4, FrequencyHz = 0.1 }), 9);
        Assert.True(double.IsPositiveInfinity(AnimationMotion.PeriodSeconds(0)));
    }

    // ── Editor ────────────────────────────────────────────────────────────

    private static AnimationEditorViewModel Editor(object? target = null)
        => new(FakeService.Create(), target ?? new FractalParameters());

    [Fact]
    public void Only_animated_parameters_are_listed_and_the_rest_come_from_the_picker()
    {
        var vm = Editor();
        vm.SelectedFractalType = FractalType.Julia;
        Assert.Equal(new[] { "JuliaC" }, vm.Tracks.Select(r => r.ParamName));
        Assert.DoesNotContain(vm.AvailableParams, c => c.ParamName == "JuliaC");
        Assert.Contains(vm.AvailableParams, c => c.ParamName == "EscapeIterationScale");

        vm.ParamSearch = "escape";
        Assert.All(vm.AvailableParams, c => Assert.Contains("escape", c.ParamName, StringComparison.OrdinalIgnoreCase));
        Assert.NotEmpty(vm.AvailableParams);
        vm.ParamSearch = "";

        var row = vm.AddTrack("EscapeIterationScale")!;
        Assert.Same(row, vm.SelectedTrack);
        Assert.True(row.Enabled);
        Assert.Equal(2, vm.Tracks.Count);
        Assert.NotEqual(vm.Tracks[0].Color, row.Color);
        Assert.DoesNotContain(vm.AvailableParams, c => c.ParamName == "EscapeIterationScale");

        vm.RemoveTrack(row);
        Assert.Single(vm.Tracks);
        Assert.Contains(vm.AvailableParams, c => c.ParamName == "EscapeIterationScale");
        Assert.Null(vm.AddTrack("NoSuchParam"));
    }

    [Fact]
    public void Old_placeholder_tracks_are_skipped_on_load()
    {
        var d = FractalAnimatableParamsMap.For(FractalType.Julia).First(x => x.ParamName == "EscapeIterationScale");
        var data = new AnimationData
        {
            Name = "Old",
            TargetFractalTypes = { FractalType.Julia },
            Tracks =
            {
                new AnimationTrack { ParamName = "JuliaC", Mode = AnimationMode.Lissajous, Min = 0.7, Max = 0.7, FrequencyHz = 0.05, Enabled = true },
                // What the pre-#2080 editor saved for every untouched parameter.
                new AnimationTrack { ParamName = d.ParamName, Mode = AnimationMode.Sine, Min = d.Min, Max = d.Max, FrequencyHz = 0.1, Enabled = false },
                // Muted but edited: kept.
                new AnimationTrack { ParamName = "FaithfulImplosionApproach", Mode = AnimationMode.Triangle, Min = 0.03, Max = 0.1, FrequencyHz = 0.1, Enabled = false },
            },
        };
        var vm = Editor();
        vm.LoadData(data);
        Assert.Equal(new[] { "JuliaC", "FaithfulImplosionApproach" }, vm.Tracks.Select(r => r.ParamName));
        Assert.False(vm.Tracks[1].Enabled);
        Assert.Equal(1, vm.EnabledTrackCount);
    }

    [Fact]
    public void Lissajous_centre_survives_load_and_save()
    {
        var data = new AnimationData
        {
            Name = "Implosion",
            TargetFractalTypes = { FractalType.Julia },
            Tracks = { new AnimationTrack { ParamName = "JuliaC", Mode = AnimationMode.Lissajous, Min = 0.01, Max = 0.01, CenterX = 0.25, CenterY = -0.05 } },
        };
        var vm = Editor();
        vm.LoadData(data);
        var t = vm.BuildData().Tracks.Single();
        Assert.Equal(0.25, t.CenterX);
        Assert.Equal(-0.05, t.CenterY);
    }

    [Fact]
    public void Target_types_are_chips_and_only_shared_parameters_are_offered()
    {
        var vm = Editor();
        vm.SelectedFractalType = FractalType.Julia;
        vm.AddTrack("EscapeIterationScale");
        Assert.True(vm.AddableTypes.Contains(FractalType.Multibrot));

        vm.AddTargetType(FractalType.Multibrot);
        Assert.Equal(new[] { FractalType.Julia, FractalType.Multibrot }, vm.BuildData().TargetFractalTypes);
        Assert.False(vm.AddableTypes.Contains(FractalType.Multibrot));
        Assert.True(vm.CanRemoveTargets);
        var multi = FractalAnimatableParamsMap.For(FractalType.Multibrot).Select(d => d.ParamName).ToHashSet();
        Assert.All(vm.AvailableParams, c => Assert.Contains(c.ParamName, multi));
        // Tracks a target lacks are flagged, not dropped.
        foreach (var row in vm.Tracks)
            Assert.Equal(!multi.Contains(row.ParamName), row.HasTargetWarning);

        vm.RemoveTargetType(FractalType.Multibrot);
        Assert.Single(vm.TargetTypes);
        vm.RemoveTargetType(FractalType.Julia);   // the last one stays
        Assert.Single(vm.TargetTypes);
        Assert.All(vm.Tracks, r => Assert.False(r.HasTargetWarning));
    }

    [Fact]
    public void Complex_only_shapes_are_disabled_for_a_scalar()
    {
        var vm = Editor();
        vm.SelectedFractalType = FractalType.Julia;
        Assert.True(vm.SelectedIsComplex);
        Assert.All(vm.ShapeItems, s => Assert.True(s.IsAvailable));
        Assert.True(vm.ShapeItems.Single(s => s.Mode == AnimationMode.Lissajous).IsSelected);

        var scalar = vm.AddTrack("EscapeIterationScale")!;
        Assert.False(vm.ShapeItems.Single(s => s.Mode == AnimationMode.Lissajous).IsAvailable);
        Assert.False(vm.ShapeItems.Single(s => s.Mode == AnimationMode.CardioidApproach).IsAvailable);
        vm.SetSelectedMode(AnimationMode.CardioidApproach);
        Assert.Equal(AnimationMode.Sine, scalar.Mode);
        vm.SetSelectedMode(AnimationMode.Triangle);
        Assert.Equal(AnimationMode.Triangle, scalar.Mode);
        Assert.True(vm.ShapeItems.Single(s => s.Mode == AnimationMode.Triangle).IsSelected);
        Assert.DoesNotContain(AnimationMode.Lissajous, scalar.AvailableModes);
    }

    [Fact]
    public void Speed_and_phase_read_as_period_and_degrees()
    {
        var vm = Editor();
        vm.SelectedFractalType = FractalType.Julia;
        var row = vm.Tracks[0];
        row.PeriodSeconds = 20;
        Assert.Equal(0.05, row.FrequencyHz, 12);
        row.FrequencyHz = 0.25;
        Assert.Equal(4.0, row.PeriodSeconds, 12);
        row.PhaseDegrees = 90;
        Assert.Equal(Math.PI / 2, row.PhaseOffsetRadians, 12);
        row.PeriodSeconds = 0;
        Assert.Equal(0.0, row.FrequencyHz);
    }

    [Fact]
    public void Curves_and_path_come_from_the_shared_sampler()
    {
        var vm = Editor();
        vm.SelectedFractalType = FractalType.Julia;
        vm.Duration = 20;
        Assert.Equal(20.0, vm.ChartLength);

        var scalar = vm.AddTrack("EscapeIterationScale")!;
        scalar.Mode = AnimationMode.Triangle;
        scalar.FrequencyHz = 0.1;   // one cycle in 10 s
        var pts = vm.SampleCurve(scalar, 200);
        Assert.Equal(0.0, pts[0].Y, 9);
        Assert.Equal(1.0, pts[50].Y, 9);   // t = 5 s, the triangle's top
        Assert.Equal(0.0, pts[100].Y, 9);

        var c = vm.Tracks.Single(r => r.ParamName == "JuliaC");
        c.Mode = AnimationMode.Lissajous;
        c.Min = c.Max = 0.5;
        c.CenterX = -0.2; c.CenterY = 0.1;
        var path = vm.ComplexPath(c);
        Assert.All(path, p => Assert.Equal(0.5, Math.Sqrt((p.Re + 0.2) * (p.Re + 0.2) + (p.Im - 0.1) * (p.Im - 0.1)), 9));
        var at = vm.ValueAt(c, 3.0);
        Assert.Equal(AnimationMotion.ComplexAt(c.ToTrack(), AnimationMotion.PhaseAt(c.ToTrack(), 3.0)), at);

        vm.Duration = 0;   // 0 = loops
        Assert.Null(vm.Duration);
        Assert.InRange(vm.ChartLength, 10, 120);
    }

    [Fact]
    public void Scrubbing_holds_the_live_params_at_that_moment_and_stop_restores()
    {
        AnimationBusHost.Initialize(() => { });
        var p = new FractalParameters { JuliaC = new Complex(-0.8, 0.156) };
        var vm = Editor(p);
        vm.SelectedFractalType = FractalType.Julia;
        var row = vm.Tracks.Single();
        row.Mode = AnimationMode.Lissajous;
        row.Min = row.Max = 0.6;
        row.FrequencyHz = 0.1;

        vm.ScrubTo(2.5);
        Assert.Equal(2.5, vm.Playhead);
        var want = vm.ValueAt(row, 2.5);
        Assert.Equal(want.Real, p.JuliaC.Real, 12);
        Assert.Equal(want.Imaginary, p.JuliaC.Imaginary, 12);
        vm.EndScrub();

        vm.EndPreview();
        Assert.Equal(new Complex(-0.8, 0.156), p.JuliaC);
    }

    [Fact]
    public void Frame_cost_counts_the_playing_tracks()
    {
        var vm = Editor();
        vm.SelectedFractalType = FractalType.Julia;
        vm.AddTrack("EscapeIterationScale");
        Assert.Equal(2, vm.EnabledTrackCount);
        Assert.Contains("1 cheap", vm.CostText);
        Assert.Contains("1 expensive", vm.CostText);
        Assert.Equal(vm.EnabledTrackCount > vm.Ceiling, vm.OverCeiling);
        vm.Tracks[1].Enabled = false;
        Assert.Equal(1, vm.EnabledTrackCount);
    }

    [Fact]
    public void Shape_glyphs_and_range_snap()
    {
        foreach (var m in Enum.GetValues<AnimationMode>())
        {
            var g = MotionShapeGlyph.GlyphPoints(m);
            Assert.True(g.Count > 10);
            Assert.All(g, p => { Assert.InRange(p.X, 0, 1); Assert.InRange(p.Y, 0, 1); });
        }
        Assert.Equal(0.123, RangeBar.Snap(0.12345, 0, 1.5), 12);
        Assert.Equal(7.0, RangeBar.Snap(7.0004, 1, 6), 12);
    }
}
