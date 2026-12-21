// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2078 — the Scene Editor timeline: the seconds ↔ pixels scale and ruler steps,
// the camera path overlay's projection, the audio lane's envelope, and the
// editor's timeline edits (reorder, edges, transitions, keys, global tracks,
// library drops, transport requests) plus the render host's Draft default.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

using FracturingFog;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Audio;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.UI.Avalonia.Controls.SceneTimeline;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

using LibraryService = FracturingFog.Server.Tests.SceneEditorPickerRefreshTests.LibraryService;

namespace FracturingFog.Server.Tests;

public sealed class SceneTimeline2078Tests
{
    // ── Timeline scale ──────────────────────────────────────────────────────

    [Fact]
    public void Scale_maps_seconds_to_pixels_and_back()
    {
        var s = new TimelineScale { PixelsPerSecond = 40, ScrollSeconds = 2 };
        Assert.Equal(TimelineScale.Pad, s.X(2), 9);
        Assert.Equal(TimelineScale.Pad + 120, s.X(5), 9);
        for (double t = -3; t < 30; t += 0.37) Assert.Equal(t, s.Seconds(s.X(t)), 9);
    }

    [Fact]
    public void Zoom_keeps_the_second_under_the_pointer()
    {
        var s = new TimelineScale { PixelsPerSecond = 20, ScrollSeconds = 1 };
        double x = 300, before = s.Seconds(x);
        s.ZoomAt(x, 2.5);
        Assert.Equal(50, s.PixelsPerSecond, 9);
        Assert.Equal(before, s.Seconds(x), 9);
        s.ZoomAt(x, 1e9);                        // clamped
        Assert.Equal(TimelineScale.MaxPixelsPerSecond, s.PixelsPerSecond);
        Assert.Equal(before, s.Seconds(x), 6);
    }

    [Fact]
    public void Fit_shows_the_whole_scene()
    {
        var s = new TimelineScale { ScrollSeconds = 9 };
        s.Fit(90, 916);
        Assert.Equal(0, s.ScrollSeconds);
        Assert.Equal(916 - TimelineScale.Pad, s.X(90), 6);
    }

    [Theory]
    [InlineData(1000, 0.1)]     // 0.056 s → 0.1
    [InlineData(100, 1.0)]      // 0.56 s → 1
    [InlineData(20, 5.0)]       // 2.8 s → 5
    [InlineData(5, 15.0)]       // 11.2 s → 15
    [InlineData(2, 30.0)]       // 28 s → 30
    [InlineData(1, 60.0)]       // 56 s → 60
    [InlineData(0.5, 200.0)]    // 112 s → 200
    public void Tick_step_is_the_smallest_nice_step_that_fits(double pps, double step)
    {
        double got = TimelineScale.TickStep(pps);
        Assert.Equal(step, got, 9);
        Assert.True(got * pps >= 56 - 1e-9);
    }

    [Fact]
    public void Ruler_labels()
    {
        Assert.Equal("2.5s", TimelineScale.Label(2.5, 0.5));
        Assert.Equal("45s", TimelineScale.Label(45, 5));
        Assert.Equal("1m", TimelineScale.Label(60, 15));
        Assert.Equal("1m30s", TimelineScale.Label(90, 15));
    }

    // ── Camera path overlay ─────────────────────────────────────────────────

    private const FractalType Bulb = FractalType.Mandelbulb;

    private static FractalParameters LiveAt(double distance, double theta, double phi, double roll = 0, double fov = 60)
    {
        var p = new FractalParameters();
        CameraParamBinding.ApplyPose(p, Bulb, new CameraState(distance, theta, phi) { Roll = roll, Fov = fov });
        return p;
    }

    [Fact]
    public void Projection_puts_the_target_at_the_centre_and_the_fov_edge_at_the_frame_edge()
    {
        // Camera on +x looking at the origin, y up: the frame's right is −z.
        var live = LiveAt(3, 0, Math.PI / 2);
        var cam = CameraPathOverlay.LiveCamera(live, Bulb, 1.0);
        Assert.Equal((3.0, 0.0, 0.0), (Math.Round(cam.Position.X, 12), Math.Round(cam.Position.Y, 12), Math.Round(cam.Position.Z, 12)));
        double h = 3 * Math.Tan(Math.PI / 6);   // half-height of the frame at the target (fov 60°)

        var c = CameraPathOverlay.Project(cam, CameraUpAxis.Y, 60, 2.0, (0, 0, 0))!.Value;
        Assert.Equal(0.5, c.X, 9);
        Assert.Equal(0.5, c.Y, 9);
        var top = CameraPathOverlay.Project(cam, CameraUpAxis.Y, 60, 2.0, (0, h, 0))!.Value;
        Assert.Equal(0.5, top.X, 9);
        Assert.Equal(0.0, top.Y, 9);
        var right = CameraPathOverlay.Project(cam, CameraUpAxis.Y, 60, 2.0, (0, 0, -2 * h))!.Value;   // aspect 2
        Assert.Equal(1.0, right.X, 9);
        Assert.Equal(0.5, right.Y, 9);
        Assert.Null(CameraPathOverlay.Project(cam, CameraUpAxis.Y, 60, 2.0, (6, 0, 0)));   // behind
    }

    [Fact]
    public void Positive_roll_turns_the_picture_clockwise()
    {
        var cam = CameraPathOverlay.LiveCamera(LiveAt(3, 0, Math.PI / 2, roll: Math.PI / 2), Bulb, 1.0);
        double h = 3 * Math.Tan(Math.PI / 6);
        var p = CameraPathOverlay.Project(cam, CameraUpAxis.Y, 60, 1.0, (0, h, 0))!.Value;   // was the top edge
        Assert.Equal(1.0, p.X, 9);                                                           // now the right edge
        Assert.Equal(0.5, p.Y, 9);
    }

    private static CameraTrack Orbit(params (double T, double Theta)[] keys)
    {
        var t = new CameraTrack { Interpolation = CameraInterpolation.Linear };
        foreach (var (time, theta) in keys) t.Add(new CameraKey(time, new CameraState(1, theta, Math.PI / 2)));
        return t;
    }

    [Fact]
    public void Overlay_draws_the_path_and_keys_seen_by_the_live_camera()
    {
        var track = Orbit((0, 0), (4, Math.PI));     // (1,0,0) → round through ±z → (−1,0,0)
        var o = CameraPathOverlay.Build(track, Bulb, LiveAt(6, 0, Math.PI / 2), 1.0, 1.0);
        Assert.Single(o.Segments);
        Assert.Equal(2, o.Keys.Count);
        Assert.Equal(new[] { 0.0, 4.0 }, o.Keys.Select(k => k.Time));
        foreach (var k in o.Keys)                  // both keys lie on the view axis
        {
            Assert.Equal(0.5, k.Point.X, 9);
            Assert.Equal(0.5, k.Point.Y, 9);
        }
        Assert.Contains(o.Segments[0], q => Math.Abs(q.X - 0.5) > 0.05);   // the arc leaves the centre
        Assert.All(o.Segments[0], q => Assert.Equal(0.5, q.Y, 9));        // in the horizontal plane
    }

    [Fact]
    public void Overlay_breaks_where_the_path_goes_behind_the_camera()
    {
        // Camera at x = 0.5: the start of the path (x = 1) is behind it.
        var o = CameraPathOverlay.Build(Orbit((0, 0), (4, Math.PI)), Bulb, LiveAt(0.5, 0, Math.PI / 2), 1.0, 1.0);
        var key = Assert.Single(o.Keys);
        Assert.Equal(4.0, key.Time);
        Assert.NotEmpty(o.Segments);
        int total = o.Segments.Sum(s => s.Count);
        Assert.True(total < 160);
    }

    [Fact]
    public void Overlay_is_empty_for_relief_and_2D_views()
    {
        var track = Orbit((0, 0), (4, 1));
        Assert.True(CameraPathOverlay.Build(track, FractalType.Mandelbrot, new FractalParameters(), 1, 1).IsEmpty);
        var relief = LiveAt(3, 0, Math.PI / 2);
        relief.Relief2DEnabled = true;
        relief.Relief2DRaymarch = true;
        Assert.True(CameraParamBinding.IsReliefCamera(relief));
        Assert.True(CameraPathOverlay.Build(track, Bulb, relief, 1, 1).IsEmpty);
    }

    // ── Audio envelope ──────────────────────────────────────────────────────

    private static AudioModulationFrame Frame(float rms, float bass = 0f)
        => new(bass, 0, 0, 0, 0, rms, 0, 0, 0, 0, false, 120, true);

    [Fact]
    public void Envelope_samples_a_seekable_source_and_reads_peaks()
    {
        var env = SceneAudioEnvelope.Sample(t => Frame((float)(t / 10.0), t >= 5 ? 1f : 0f), 10.0, 0.5);
        Assert.Equal(20, env.Frames.Length);
        Assert.Equal(10.0, env.DurationSeconds, 9);
        Assert.Equal(0.25f, env.At(2.6).Rms, 6);           // frame at 2.5 s
        Assert.False(env.At(10.5).IsActive);                // past the end
        Assert.Equal(0.45f, env.PeakRms(4.0, 4.9), 6);      // frames 4.0 and 4.5
        Assert.Equal(0f, env.PeakSignal(AudioSignalKind.Bass, 0, 4.9));
        Assert.Equal(1f, env.PeakSignal(AudioSignalKind.Bass, 4.9, 5.2));
        Assert.Equal(0f, env.PeakRms(20, 30));
        Assert.Empty(SceneAudioEnvelope.Sample(_ => Frame(1), 0).Frames);
    }

    // ── Editor: shots on the timeline ───────────────────────────────────────

    private static SceneEditorViewModel Editor(params double[] durations)
    {
        var (svc, state) = LibraryService.Create();
        state.Regions.AddRange(new[] { "Alpha", "Beta" });
        state.Themes.AddRange(new[] { "Ember", "Ice" });
        state.Animations.Add("Spin");
        var vm = new SceneEditorViewModel(svc);
        var first = vm.Shots.Single();
        first.DurationSeconds = durations.Length > 0 ? durations[0] : 5;
        for (int i = 1; i < durations.Length; i++)
        {
            vm.AddShotCommand.Execute().Subscribe();
            vm.Shots[^1].DurationSeconds = durations[i];
        }
        return vm;
    }

    [Fact]
    public void Slots_follow_the_playback_timeline()
    {
        var vm = Editor(4, 0, 6);
        vm.Shots[2].Transition = SceneTransitionKind.Crossfade;
        vm.Shots[2].TransitionSeconds = 1.5;
        var slots = vm.ShotSlots();
        Assert.Equal(2, slots.Count);                       // a 0 s shot takes no time
        Assert.Equal((0.0, 4.0), (slots[0].Start, slots[0].End));
        Assert.Equal((4.0, 10.0, 1.5), (slots[1].Start, slots[1].End, slots[1].TransitionSeconds));
        Assert.Equal(10, vm.TotalSeconds);
        Assert.Same(vm.Shots[2], vm.SlotAt(7)!.Value.Row);
        Assert.Same(vm.Shots[2], vm.SlotAt(99)!.Value.Row);
        Assert.Null(vm.SlotOf(vm.Shots[1]));
    }

    [Fact]
    public void Dragging_clips_reorders_and_resizes()
    {
        var vm = Editor(4, 6);
        var a = vm.Shots[0];
        var changed = 0;
        vm.TimelineChanged += (_, _) => changed++;
        vm.MoveShot(a, 1);
        Assert.Same(a, vm.Shots[1]);
        Assert.True(vm.IsDirty);
        Assert.True(changed > 0);
        Assert.Equal(6, vm.SlotOf(a)!.Value.Start);

        vm.SetShotDuration(a, 2.34);
        Assert.Equal(2.3, a.DurationSeconds, 9);            // snapped to 0.1 s
        vm.SetShotDuration(a, -5);
        Assert.Equal(SceneEditorViewModel.MinShotSeconds, a.DurationSeconds, 9);
    }

    [Fact]
    public void Transition_handle_turns_a_cut_into_a_crossfade_within_the_shot()
    {
        var vm = Editor(4, 3);
        var b = vm.Shots[1];
        b.Transition = SceneTransitionKind.Cut;
        b.TransitionSeconds = 0;
        vm.SetShotTransition(b, 1.04);
        Assert.Equal(SceneTransitionKind.Crossfade, b.Transition);
        Assert.Equal(1.0, b.TransitionSeconds, 9);
        vm.SetShotTransition(b, 99);
        Assert.Equal(3.0, b.TransitionSeconds, 9);          // no longer than the shot
        vm.SetShotDuration(b, 2);
        Assert.Equal(2.0, b.TransitionSeconds, 9);          // shortening the shot trims it
    }

    // ── Editor: camera keys ─────────────────────────────────────────────────

    private static SceneShotRowViewModel BulbShot(SceneEditorViewModel vm)
    {
        var row = vm.Shots[0];
        row.FractalType = Bulb;
        row.DurationSeconds = 6;
        var t = new CameraTrack { Interpolation = CameraInterpolation.Linear };
        t.Add(new CameraKey(0, new CameraState(3, 0, 1.2)));
        t.Add(new CameraKey(4, new CameraState(5, 2, 0.8)));
        row.ReplaceCameraTrack(t);
        return row;
    }

    [Fact]
    public void A_key_added_on_the_camera_lane_does_not_move_the_camera()
    {
        var vm = Editor(6);
        var row = BulbShot(vm);
        var before = row.BuildCameraTrack()!;
        var key = vm.AddCameraKeyAt(row, 1.04)!;
        Assert.Equal(1.0, key.Time, 9);
        Assert.Equal(3, row.CameraKeys.Count);
        Assert.Equal(new[] { 0.0, 1.0, 4.0 }, row.CameraKeys.Select(k => k.Time));
        Assert.Same(key, vm.SelectedCameraKey);
        Assert.Equal(1, vm.InspectorTab);
        var after = row.BuildCameraTrack()!;
        foreach (double t in new[] { 0.0, 0.5, 1.0, 2.5, 4.0, 5.0 })
        {
            var x = before.Evaluate(t);
            var y = after.Evaluate(t);
            Assert.Equal(x.Distance, y.Distance, 9);
            Assert.Equal(x.Theta, y.Theta, 9);
            Assert.Equal(x.Phi, y.Phi, 9);
        }
    }

    [Fact]
    public void Dragging_a_key_retimes_and_keeps_the_keys_in_order()
    {
        var vm = Editor(6);
        var row = BulbShot(vm);
        var first = row.CameraKeys[0];
        vm.RetimeCameraKey(row, first, 5.03);
        Assert.Equal(new[] { 4.0, 5.0 }, row.CameraKeys.Select(k => k.Time));
        Assert.Same(first, row.CameraKeys[1]);
        vm.RetimeCameraKey(row, first, 60);
        Assert.Equal(6.0, first.Time, 9);                   // inside the shot

        vm.SelectCameraKey(row, first);
        vm.RemoveSelectedKey();
        Assert.Single(row.CameraKeys);
        Assert.Null(vm.SelectedCameraKey);
    }

    [Fact]
    public void No_camera_keys_on_a_2D_shot()
    {
        var vm = Editor(6);
        vm.Shots[0].FractalType = FractalType.Mandelbrot;
        Assert.Null(vm.AddCameraKeyAt(vm.Shots[0], 1));
    }

    // ── #2224: a 2-D shot's 2D keys on the Camera lane ──────────────────────

    private static SceneShotRowViewModel ZoomShot(SceneEditorViewModel vm)
    {
        var row = vm.Shots[0];
        row.FractalType = FractalType.Mandelbrot;
        row.DurationSeconds = 6;
        var t = new View2DTrack { Interpolation = CameraInterpolation.Linear };
        t.Keys.Add(new View2DKey { Time = 0, CenterX = "-0.75", CenterY = "0.1", ZoomLog10 = 0 });
        t.Keys.Add(new View2DKey { Time = 4, CenterX = "-0.75", CenterY = "0.1", ZoomLog10 = 4 });
        row.ReplaceView2DTrack(t);
        return row;
    }

    [Fact]
    public void A_2D_key_added_on_the_camera_lane_does_not_move_the_zoom()
    {
        var vm = Editor(6);
        var row = ZoomShot(vm);
        Assert.True(row.Supports2DCamera);   // precondition: the lane routes to 2D keys
        var before = row.BuildView2DTrack()!;
        var key = vm.AddCamera2DKeyAt(row, 2.04)!;
        Assert.Equal(2.0, key.Time, 9);
        Assert.Equal(new[] { 0.0, 2.0, 4.0 }, row.Camera2DKeys.Select(k => k.Time));
        Assert.Same(key, vm.SelectedCamera2DKey);
        Assert.Null(vm.SelectedCameraKey);
        Assert.Equal(0, vm.InspectorTab);   // edited in the shot's Camera (2D) section
        var after = row.BuildView2DTrack()!;
        foreach (double s in new[] { 0.0, 1.0, 2.0, 3.0, 4.0, 5.0 })
            Assert.Equal(before.Evaluate(s).ZoomLog10, after.Evaluate(s).ZoomLog10, 9);
        Assert.Contains("Camera lane", vm.CameraSummary);
    }

    [Fact]
    public void A_2D_key_drags_retime_in_order_and_Delete_removes_it()
    {
        var vm = Editor(6);
        var row = ZoomShot(vm);
        var first = row.Camera2DKeys[0];
        vm.RetimeCamera2DKey(row, first, 5.03);
        Assert.Equal(new[] { 4.0, 5.0 }, row.Camera2DKeys.Select(k => k.Time));
        Assert.Same(first, row.Camera2DKeys[1]);
        vm.RetimeCamera2DKey(row, first, 60);
        Assert.Equal(6.0, first.Time, 9);   // inside the shot
        Assert.Equal(new[] { 4.0, 6.0 }, row.BuildView2DTrack()!.Keys.Select(k => k.Time));   // saved

        vm.SelectCamera2DKey(row, first);
        vm.RemoveSelectedKey();
        Assert.Single(row.Camera2DKeys);
        Assert.Null(vm.SelectedCamera2DKey);
    }

    [Fact]
    public void No_2D_lane_key_without_a_played_zoom_or_on_a_3D_shot()
    {
        var vm = Editor(6);
        var row = vm.Shots[0];
        row.FractalType = FractalType.Mandelbrot;
        Assert.Empty(row.Camera2DKeys);
        Assert.Null(vm.AddCamera2DKeyAt(row, 1));   // no keys: Capture view as key starts it
        var bulb = BulbShot(vm);
        Assert.Null(vm.AddCamera2DKeyAt(bulb, 1));
    }

    [Fact]
    public void Picking_a_3D_key_or_another_shot_drops_the_2D_key_selection()
    {
        var vm = Editor(6, 6);
        var row = ZoomShot(vm);
        vm.SelectCamera2DKey(row, row.Camera2DKeys[0]);
        vm.SelectShot(vm.Shots[1]);
        Assert.Null(vm.SelectedCamera2DKey);
    }

    // ── Editor: global tracks ───────────────────────────────────────────────

    [Fact]
    public void Global_tracks_add_key_move_remove_and_save()
    {
        var vm = Editor(4, 6);
        var tr = vm.AddGlobalTrack(SceneGlobalTarget.Vignette);
        Assert.DoesNotContain(SceneGlobalTarget.Vignette, vm.AvailableGlobalTargets);
        Assert.Same(tr, vm.AddGlobalTrack(SceneGlobalTarget.Vignette));    // one per look
        Assert.Contains(vm.Lanes, l => l.Kind == SceneLaneKind.Global && ReferenceEquals(l.Item, tr));
        double v0 = SceneEditorViewModel.GlobalTargetDefault(SceneGlobalTarget.Vignette);
        Assert.Equal(new[] { (0.0, v0), (10.0, v0) }, tr.Keys.Select(k => (k.Time, k.Value)));

        var mid = vm.AddGlobalKeyAt(tr, 5.02);
        Assert.Equal(5.0, mid.Time, 9);
        Assert.Equal(v0, mid.Value, 9);                     // holds the track's value there
        vm.MoveGlobalKey(tr, mid, 2.0, 0.75);
        Assert.Equal(new[] { 0.0, 2.0, 10.0 }, tr.Keys.Select(k => k.Time));
        Assert.Equal(0.75, tr.ValueAt(2.0)!.Value, 9);

        var saved = vm.BuildData().GlobalTracks.Single();
        Assert.Equal(SceneGlobalTarget.Vignette, saved.Target);
        Assert.Equal(new[] { 0.0, 2.0, 10.0 }, saved.Keys.Select(k => k.Time));
        Assert.Equal(0.75, saved.Evaluate(2.0), 9);

        vm.SelectGlobalKey(tr, mid);
        Assert.Equal("Track key", vm.KeyTabHeader);
        vm.RemoveSelectedKey();
        Assert.Equal(2, tr.Keys.Count);

        vm.RemoveGlobalTrack(tr);
        Assert.Empty(vm.BuildData().GlobalTracks);
        Assert.DoesNotContain(vm.Lanes, l => l.Kind == SceneLaneKind.Global);
    }

    [Fact]
    public void Loading_a_scene_brings_its_global_tracks_and_is_not_an_edit()
    {
        var data = new SceneData { Name = "Saved" };
        data.Shots.Add(new SceneShot { Name = "one", FractalType = Bulb, DurationSeconds = 8 });
        var g = new SceneGlobalTrack { Target = SceneGlobalTarget.Exposure };
        g.Add(new SceneGlobalKey(0, 1.0));
        g.Add(new SceneGlobalKey(8, 1.6));
        data.GlobalTracks.Add(g);

        var vm = new SceneEditorViewModel(SceneLoader.Create(data));
        vm.SelectedScene = "Saved";
        var row = Assert.Single(vm.GlobalTracks);
        Assert.Equal(SceneGlobalTarget.Exposure, row.Target);
        Assert.False(vm.IsDirty);
        Assert.Equal(0, vm.PlayheadSeconds);

        var back = vm.BuildData().GlobalTracks.Single();       // round trip
        Assert.Equal(g.Keys.Select(k => (k.Time, k.Value)), back.Keys.Select(k => (k.Time, k.Value)));

        row.Keys[1].Value = 1.4;
        Assert.True(vm.IsDirty);
    }

    // ── Editor: library ─────────────────────────────────────────────────────

    [Fact]
    public void Library_cards_list_the_tab_and_filter_by_search()
    {
        var vm = Editor(5);
        Assert.Equal(new[] { "Alpha", "Beta" }, vm.LibraryItems.Select(i => i.Name));
        vm.LibraryThemesTab = true;
        Assert.Equal(SceneLibraryTab.Themes, vm.LibraryTab);
        Assert.Equal(new[] { "Ember", "Ice" }, vm.LibraryItems.Select(i => i.Name));
        vm.LibrarySearch = "ic";
        Assert.Equal(new[] { "Ice" }, vm.LibraryItems.Select(i => i.Name));
    }

    [Fact]
    public void Dropping_a_region_adds_a_shot_and_a_theme_assigns_it()
    {
        var vm = Editor(5, 5);
        var row = vm.AddShotFromRegion("Beta", 1);
        Assert.Same(row, vm.Shots[1]);
        Assert.Equal("Beta", row.SelectedRegion);
        Assert.Same(row, vm.SelectedShot);
        Assert.True(vm.IsDirty);

        Assert.True(vm.AssignToShot(vm.Shots[0], SceneLibraryTab.Themes, "Ice"));
        Assert.Equal("Ice", vm.Shots[0].SelectedTheme);
        Assert.Same(vm.Shots[0], vm.SelectedShot);
        Assert.True(vm.AssignToShot(null, SceneLibraryTab.Animations, "Spin"));   // the selected shot
        Assert.Equal("Spin", vm.Shots[0].SelectedAnimation);
        Assert.False(vm.AssignToShot(vm.Shots[0], SceneLibraryTab.Themes, "Missing"));

        vm.ActivateLibraryItem(new SceneLibraryItem(SceneLibraryTab.Regions, "Alpha"));
        Assert.Equal("Alpha", vm.Shots[^1].SelectedRegion);
    }

    // ── Editor: transport ───────────────────────────────────────────────────

    [Fact]
    public void Play_asks_the_shell_to_play_from_the_playhead_and_loop_the_shot()
    {
        var vm = Editor(4, 6);
        var plays = new List<ScenePlaybackRequest>();
        vm.PlayFromRequested += (_, r) => plays.Add(r);
        var seeks = new List<double>();
        vm.SeekRequested += (_, s) => seeks.Add(s.Time);

        vm.Scrub(5, commit: false);
        Assert.Empty(seeks);
        vm.Scrub(5, commit: true);                              // stopped: show that moment
        Assert.Equal(new[] { 5.0 }, seeks);

        vm.PlayPauseCommand.Execute().Subscribe();
        var r = Assert.Single(plays);
        Assert.Equal((5.0, 0.0, 10.0, false), (r.StartAt, r.LoopStart, r.LoopEnd, r.Draft));
        Assert.True(vm.IsPlaying);
        vm.OnPlaybackClock(7.2);
        Assert.Equal(7.2, vm.PlayheadSeconds);
        Assert.Equal("00:07.2 / 00:10.0", vm.TimeText);

        vm.SelectShot(vm.Shots[1]);
        vm.PreviewDraft = true;
        vm.LoopShot = true;                                     // restarts within the shot
        Assert.Equal((7.2, 4.0, 10.0, true), (plays[^1].StartAt, plays[^1].LoopStart, plays[^1].LoopEnd, plays[^1].Draft));
        vm.SelectShot(vm.Shots[0]);
        vm.LoopShot = false;
        vm.LoopShot = true;
        Assert.Equal((0.0, 0.0, 4.0), (plays[^1].StartAt, plays[^1].LoopStart, plays[^1].LoopEnd));   // outside → shot start

        vm.PlayPauseCommand.Execute().Subscribe();              // pause holds the frame
        Assert.False(vm.IsPlaying);
        Assert.Equal(0.0, seeks[^1]);
        vm.OnPlaybackClock(3);                                  // ignored when stopped
        Assert.Equal(0.0, vm.PlayheadSeconds);
    }

    [Fact]
    public void Draft_preview_is_off_by_default_on_every_render_host()
    {
        var host = System.Reflection.DispatchProxy.Create<IFractalRenderHost, NullProxy>();
        Assert.False(host.DraftPlayback);
        host.DraftPlayback = true;
        Assert.False(host.DraftPlayback);
    }

    public class NullProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            var rt = method!.ReturnType;
            return rt == typeof(void) ? null : rt.IsValueType ? Activator.CreateInstance(rt) : null;
        }
    }

    // ── Guards ──────────────────────────────────────────────────────────────

    [Fact]
    public void The_editor_is_a_docked_timeline_and_render_video_has_its_own_window()
    {
        string view = File.ReadAllText(Path.Combine(ParamFormXaml.RepoRoot(), "UI.Avalonia", "Views", "SceneEditorView.axaml"));
        Assert.Contains("<tl:SceneTimelineCanvas x:Name=\"Timeline\"", view);
        Assert.Contains("Command=\"{Binding RenderVideoCommand}\"", view);
        Assert.DoesNotContain("ExportCommand", view);
        string code = File.ReadAllText(Path.Combine(ParamFormXaml.RepoRoot(), "UI.Avalonia", "Views", "SceneEditorView.axaml.cs"));
        Assert.Contains("IDockedRenderClient", code);
        Assert.Contains("new SceneRenderVideoView", code);
        string main = File.ReadAllText(Path.Combine(ParamFormXaml.RepoRoot(), "UI.Avalonia", "Views", "MainWindow.axaml.cs"));
        Assert.Contains("new SceneEditorView(), \"SceneEditor\"", main);
    }

    // A scene service that serves one saved scene (everything else: defaults).
    public class SceneLoader : DispatchProxy
    {
        private SceneData _scene = null!;

        public static IColorThemeService Create(SceneData scene)
        {
            var svc = DispatchProxy.Create<IColorThemeService, SceneLoader>();
            ((SceneLoader)(object)svc)._scene = scene;
            return svc;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IColorThemeService.GetScene))
                return string.Equals((string?)args![0], _scene.Name, StringComparison.Ordinal) ? _scene : null;
            var rt = method.ReturnType;
            if (rt == typeof(void)) return null;
            if (rt != typeof(string) && rt.IsAssignableFrom(typeof(string[]))) return Array.Empty<string>();
            return rt.IsValueType ? Activator.CreateInstance(rt) : null;
        }
    }
}
