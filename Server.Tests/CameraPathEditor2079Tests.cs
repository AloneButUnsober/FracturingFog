// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2079 — the camera path editor: the editing maths (CameraPathEditing) and the
// editor view model. Replaces the #1056 draw-dialog tests (CameraPathDrawViewModelTests).

using System;
using System.Collections.Generic;
using System.Linq;

using FracturingFog.Render;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

using LibraryService = FracturingFog.Server.Tests.SceneEditorPickerRefreshTests.LibraryService;

namespace FracturingFog.Server.Tests;

public sealed class CameraPathEditor2079Tests
{
    private const double Deg = Math.PI / 180;
    private const CameraUpAxis Y = CameraUpAxis.Y;

    private static double Sphere(double x, double y, double z) => Math.Sqrt(x * x + y * y + z * z) - 1;

    private static CameraState Orbit(double d, double theta, double elevDeg, (double X, double Y, double Z) target = default)
        => new CameraState(d, theta, CameraPathEditing.PhiFromElevation(elevDeg * Deg, false))
        { TargetX = target.X, TargetY = target.Y, TargetZ = target.Z };

    private static List<(double, double)> CircleStroke(double r, int n = 120)
        => Enumerable.Range(0, n + 1).Select(i => 2 * Math.PI * i / n).Select(a => (r * Math.Cos(a), r * Math.Sin(a))).ToList();

    private static double Norm((double X, double Y, double Z) v) => Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);

    // ── Editing maths ──────────────────────────────────────────────────────

    [Fact]
    public void Elevation_and_phi_round_trip_for_3D_and_relief()
    {
        // 3D types store the polar angle from the up axis; Relief 3D stores elevation.
        Assert.Equal(Math.PI / 2 - 0.3, CameraPathEditing.PhiFromElevation(0.3, relief: false), 12);
        Assert.Equal(0.3, CameraPathEditing.ElevationOf(new CameraState(3, 0, Math.PI / 2 - 0.3), false), 12);
        Assert.Equal(0.3, CameraPathEditing.PhiFromElevation(0.3, relief: true), 12);
        Assert.Equal(0.3, CameraPathEditing.ElevationOf(new CameraState(3, 0, 0.3), true), 12);
    }

    [Theory]
    [InlineData(CameraUpAxis.Y)]
    [InlineData(CameraUpAxis.Z)]
    public void Position_height_is_distance_times_sin_elevation(CameraUpAxis up)
    {
        var p = CameraPathEditing.Position(Orbit(2, 0.5, 30), up, false);
        Assert.Equal(1.0, CameraPathEditing.Height(p, up), 9);
        var (a, b) = CameraPathEditing.Plan(p, up);
        Assert.Equal(2 * Math.Cos(30 * Deg), Math.Sqrt(a * a + b * b), 9);
    }

    [Fact]
    public void MoveInPlan_orbit_lands_on_the_point_and_keeps_elevation_and_target()
    {
        var target = (1.0, 0.0, 2.0);
        var s = Orbit(3, 0, 20, target);
        var moved = CameraPathEditing.MoveInPlan(s, 1 + 3, 2 + 4, CameraMoveMode.Orbit, Y, false);   // plan = (X, Z)

        var (a, b) = CameraPathEditing.Plan(CameraPathEditing.Position(moved, Y, false), Y);
        Assert.Equal(4.0, a, 9);
        Assert.Equal(6.0, b, 9);
        Assert.Equal(20 * Deg, CameraPathEditing.ElevationOf(moved, false), 12);
        Assert.Equal((1.0, 0.0, 2.0), (moved.TargetX, moved.TargetY, moved.TargetZ));
        Assert.Equal(5 / Math.Cos(20 * Deg), moved.Distance, 9);
    }

    [Fact]
    public void MoveInPlan_orbit_unwraps_azimuth_near_the_old_one()
    {
        var s = Orbit(3, 2 * Math.PI - 0.1, 0);
        var moved = CameraPathEditing.MoveInPlan(s, 3 * Math.Cos(0.1), 3 * Math.Sin(0.1), CameraMoveMode.Orbit, Y, false);
        Assert.Equal(2 * Math.PI + 0.1, moved.Theta, 9);   // carries on round, no jump back to 0.1
    }

    [Fact]
    public void MoveInPlan_fly_through_keeps_height()
    {
        var s = Orbit(3, 0, 20);
        double h0 = CameraPathEditing.Height(CameraPathEditing.Position(s, Y, false), Y);
        var moved = CameraPathEditing.MoveInPlan(s, 1, 2, CameraMoveMode.FlyThrough, Y, false);
        var p = CameraPathEditing.Position(moved, Y, false);
        Assert.Equal((1.0, 2.0), (Math.Round(CameraPathEditing.Plan(p, Y).A, 9), Math.Round(CameraPathEditing.Plan(p, Y).B, 9)));
        Assert.Equal(h0, CameraPathEditing.Height(p, Y), 9);
    }

    [Fact]
    public void MoveInSide_sets_each_modes_side_value()
    {
        var s = Orbit(3, 0.4, 20);
        Assert.Equal(45, CameraPathEditing.SideValue(CameraPathEditing.MoveInSide(s, 45, CameraMoveMode.Orbit, Y, false), CameraMoveMode.Orbit, Y, false), 9);
        Assert.Equal(Math.Pow(10, 0.5), CameraPathEditing.MoveInSide(s, 0.5, CameraMoveMode.Dive, Y, false).Distance, 9);
        Assert.Equal(1.5, CameraPathEditing.SideValue(CameraPathEditing.MoveInSide(s, 1.5, CameraMoveMode.FlyThrough, Y, false), CameraMoveMode.FlyThrough, Y, false), 9);
        // Relief 3D elevation is clamped to its camera's range.
        var r = CameraPathEditing.MoveInSide(new CameraState(1, 0, 30 * Deg), 0, CameraMoveMode.Orbit, Y, relief: true);
        Assert.Equal(CameraParamBinding.ReliefMinElevationDeg * Deg, r.Phi, 12);
    }

    [Fact]
    public void SetTarget_orbit_moves_with_the_target_fly_through_keeps_positions()
    {
        var orbit = new CameraTrack { Mode = CameraMoveMode.Orbit };
        orbit.Add(new CameraKey(0, Orbit(3, 0, 20)));
        orbit.Add(new CameraKey(1, Orbit(3, 1, 20)));
        CameraPathEditing.SetTarget(orbit, (0.5, 0.25, -0.5), Y);
        Assert.All(orbit.Keys, k => Assert.Equal((0.5, 0.25, -0.5), (k.State.TargetX, k.State.TargetY, k.State.TargetZ)));
        Assert.Equal(3.0, orbit.Keys[1].State.Distance, 12);

        var fly = new CameraTrack { Mode = CameraMoveMode.FlyThrough };
        fly.Add(new CameraKey(0, Orbit(3, 0, 20)));
        fly.Add(new CameraKey(1, Orbit(3, 1, 20)));
        var before = fly.Keys.Select(k => CameraGeometry.PositionOf(k.State, Y)).ToArray();
        CameraPathEditing.SetTarget(fly, (0.5, 0.25, -0.5), Y);
        for (int i = 0; i < 2; i++)
        {
            var p = CameraGeometry.PositionOf(fly.Keys[i].State, Y);
            Assert.Equal(before[i].X, p.X, 9);
            Assert.Equal(before[i].Y, p.Y, 9);
            Assert.Equal(before[i].Z, p.Z, 9);
        }
    }

    [Fact]
    public void InsertOnPath_leaves_a_linear_path_unchanged()
    {
        var t = new CameraTrack { Mode = CameraMoveMode.Orbit, Interpolation = CameraInterpolation.Linear };
        t.Add(new CameraKey(0, Orbit(3, 0, 10)));
        t.Add(new CameraKey(2, Orbit(5, 1.5, 40)));
        double fov = CameraParamBinding.NativeFovDegrees(FractalType.Mandelbulb, null);
        var before = t.Evaluate(0.6, Y, fov);

        CameraPathEditing.InsertOnPath(t, 1.0, Y, fov);
        Assert.Equal(3, t.Keys.Count);
        Assert.Equal(1.0, t.Keys[1].Time);
        var after = t.Evaluate(0.6, Y, fov);
        Assert.Equal(before.Distance, after.Distance, 9);
        Assert.Equal(before.Theta, after.Theta, 9);
        Assert.Equal(before.Phi, after.Phi, 9);
    }

    [Fact]
    public void Retime_constant_speed_gives_a_flat_speed_profile()
    {
        var t = new CameraTrack { Mode = CameraMoveMode.Orbit, Interpolation = CameraInterpolation.Linear };
        // Equal quarter turns at very uneven times.
        t.Add(new CameraKey(0, Orbit(3, 0, 0)));
        t.Add(new CameraKey(0.2, Orbit(3, Math.PI / 2, 0)));
        t.Add(new CameraKey(4, Orbit(3, Math.PI, 0)));
        t.Add(new CameraKey(4.5, Orbit(3, 3 * Math.PI / 2, 0)));
        double fov = CameraState.DefaultFovDegrees;
        CameraPathEditing.Retime(t, CameraPathTiming.ConstantSpeed, 6, Y, fov);

        Assert.Equal(new[] { 0.0, 2.0, 4.0, 6.0 }, t.Keys.Select(k => Math.Round(k.Time, 6)).ToArray());
        Assert.All(t.Keys, k => Assert.Equal(CameraEase.None, k.Ease));
        var sp = CameraPathEditing.SpeedProfile(t, Y, fov);
        double expect = 3 * (3 * Math.PI / 2) / 6;   // arc length / duration
        Assert.All(sp.Skip(2).Take(sp.Length - 4), s => Assert.InRange(s.Speed, expect * 0.97, expect * 1.03));
    }

    [Fact]
    public void Retime_ease_in_out_eases_the_ends_and_per_key_keeps_spacing()
    {
        var t = new CameraTrack { Mode = CameraMoveMode.Orbit };
        for (int i = 0; i < 4; i++) t.Add(new CameraKey(i, Orbit(3, i * 0.5, 10)));
        CameraPathEditing.Retime(t, CameraPathTiming.EaseInOut, 8, Y, CameraState.DefaultFovDegrees);
        Assert.Equal(CameraEase.EaseIn, t.Keys[0].Ease);
        Assert.Equal(CameraEase.None, t.Keys[1].Ease);
        Assert.Equal(CameraEase.EaseOut, t.Keys[2].Ease);
        Assert.Equal(8.0, t.Keys[^1].Time, 9);

        var p = new CameraTrack { Mode = CameraMoveMode.Orbit };
        p.Add(new CameraKey(1, Orbit(3, 0, 10)));
        p.Add(new CameraKey(2, Orbit(3, 1, 10)));
        p.Add(new CameraKey(5, Orbit(3, 2, 10)));
        CameraPathEditing.Retime(p, CameraPathTiming.PerKey, 8, Y, CameraState.DefaultFovDegrees);
        Assert.Equal(new[] { 0.0, 2.0, 8.0 }, p.Keys.Select(k => Math.Round(k.Time, 9)).ToArray());
    }

    [Fact]
    public void Close_completes_a_circle_and_not_a_figure_eight()
    {
        var circle = new CameraTrack();
        for (int i = 0; i < 4; i++) circle.Add(new CameraKey(i, Orbit(3, i * Math.PI / 2, 10)));
        Assert.False(CameraPathEditing.IsClosed(circle));
        CameraPathEditing.Close(circle);
        Assert.Equal(5, circle.Keys.Count);
        Assert.Equal(2 * Math.PI, circle.Keys[^1].State.Theta, 12);
        Assert.Equal(4.0, circle.Keys[^1].Time, 12);
        Assert.True(CameraPathEditing.IsClosed(circle));

        // A figure 8 swings to and fro: closing it must not add a full turn.
        var eight = CameraPathEditing.Shape(CameraPathShape.Figure8, 8, 3, default, Y);
        eight.Keys.RemoveAt(eight.Keys.Count - 1);
        CameraPathEditing.Close(eight);
        Assert.Equal(0.0, eight.Keys[^1].State.Theta, 9);
        Assert.True(CameraPathEditing.IsClosed(eight));
    }

    public static IEnumerable<object[]> AllShapes()
        => Enum.GetValues<CameraPathShape>().Select(s => new object[] { s });

    [Theory]
    [MemberData(nameof(AllShapes))]
    public void Every_shape_belongs_to_its_mode_and_spans_the_duration(CameraPathShape shape)
    {
        var mode = CameraPathEditing.ModeOf(shape);
        Assert.Contains(shape, CameraPathEditing.ShapesFor(mode));
        Assert.False(string.IsNullOrWhiteSpace(CameraPathEditing.ShapeLabel(shape)));

        var t = CameraPathEditing.Shape(shape, 7, 3, (0.2, 0.1, 0), Y);
        Assert.Equal(mode, t.Mode);
        Assert.True(t.Keys.Count >= 2);
        Assert.Equal(0.0, t.Keys[0].Time, 9);
        Assert.Equal(7.0, t.Keys[^1].Time, 9);
        for (int i = 1; i < t.Keys.Count; i++) Assert.True(t.Keys[i].Time > t.Keys[i - 1].Time, $"{shape} key {i}");
        Assert.All(t.Keys, k => Assert.True(double.IsFinite(k.State.Distance) && k.State.Distance > 0));
    }

    [Fact]
    public void Relief_shapes_orbit_or_dive_never_fly()
    {
        // #2187 — the relief camera dives; its fly shapes (round a 3-D target) fall
        // back to an orbit.
        foreach (var shape in Enum.GetValues<CameraPathShape>())
        {
            var mode = CameraPathEditing.Shape(shape, 5, 1, default, Y, relief: true).Mode;
            Assert.Equal(CameraPathEditing.ModeOf(shape) == CameraMoveMode.Dive ? CameraMoveMode.Dive : CameraMoveMode.Orbit, mode);
        }
    }

    [Fact]
    public void TopSilhouette_of_the_unit_sphere_is_a_disc()
    {
        const int n = 64;
        var mask = CameraPathEditing.TopSilhouette(Sphere, Y, 0, 0, 2, 2, n)!;
        Assert.True(mask[(n / 2) * n + n / 2]);
        Assert.False(mask[0]);
        double filled = mask.Count(m => m) / (double)(n * n);
        Assert.InRange(filled, Math.PI / 16 * 0.9, Math.PI / 16 * 1.12);   // disc area / square area
    }

    [Fact]
    public void Ray_is_the_inverse_of_Project()
    {
        var pose = CameraGeometry.ToPose(Orbit(4, 0.3, 25, (0.2, 0, 0)), Y);
        double fov = 40, aspect = 16.0 / 9;
        var p = (0.3, 0.1, -0.2);
        var at = CameraPathOverlay.Project(pose, Y, fov, aspect, p)!.Value;
        var dir = CameraPathOverlay.Ray(pose, Y, fov, aspect, at)!.Value;
        var want = (p.Item1 - pose.Position.X, p.Item2 - pose.Position.Y, p.Item3 - pose.Position.Z);
        double len = Norm(want);
        Assert.Equal(want.Item1 / len, dir.X, 9);
        Assert.Equal(want.Item2 / len, dir.Y, 9);
        Assert.Equal(want.Item3 / len, dir.Z, 9);
    }

    [Fact]
    public void Pick_hits_the_near_side_of_the_sphere_and_misses_the_sky()
    {
        var pose = CameraGeometry.ToPose(Orbit(4, 0.3, 25), Y);
        var hit = CameraPathEditing.Pick(pose, Y, 40, 1, new OverlayPoint(0.5, 0.5), Sphere, 20)!.Value;
        Assert.Equal(1.0, Norm(hit), 3);
        double camLen = Norm(pose.Position);
        Assert.Equal(pose.Position.X / camLen, hit.X, 3);
        Assert.Equal(pose.Position.Y / camLen, hit.Y, 3);

        Assert.Null(CameraPathEditing.Pick(pose, Y, 40, 1, new OverlayPoint(0.02, 0.02), Sphere, 20));
    }

    // ── View model ─────────────────────────────────────────────────────────

    private static CameraPathEditorViewModel Vm(double duration = 6, CameraTrack? track = null,
        Func<double, double, double, double>? estimator = null, bool relief = false)
        => new(new CameraPathEditorContext
        {
            Type = FractalType.Mandelbulb,
            Relief = relief,
            DurationSeconds = duration,
            Track = track,
            Estimator = estimator,
        });

    [Fact]
    public void New_editor_starts_with_a_closed_circle_that_spans_the_shot()
    {
        var vm = Vm(6);
        Assert.True(vm.ClosedLoop);
        Assert.True(vm.Keys.Count >= 3);
        Assert.True(vm.CanApply);
        Assert.True(CameraPathEditing.IsClosed(vm.Effective));
        Assert.Equal(vm.Keys.Count + 1, vm.Effective.Keys.Count);
        Assert.Equal(6.0, vm.Effective.Keys[^1].Time, 9);
        Assert.Equal(CameraMoveMode.Orbit, vm.Mode);
        Assert.Equal("Origin", vm.TargetText);
    }

    [Fact]
    public void Existing_closed_track_round_trips_through_apply()
    {
        var given = CameraPathEditing.Shape(CameraPathShape.Circle, 5, 4, default, Y);
        var vm = Vm(5, given);
        Assert.True(vm.ClosedLoop);
        Assert.True(vm.TimingPerKey);
        Assert.Equal(given.Keys.Count - 1, vm.Keys.Count);

        bool? closed = null;
        vm.CloseRequested += (_, applied) => closed = applied;
        vm.ApplyCommand.Execute().Subscribe();
        Assert.True(closed);
        var r = vm.Result!;
        Assert.Equal(given.Keys.Count, r.Keys.Count);
        for (int i = 0; i < r.Keys.Count; i++)
        {
            Assert.Equal(given.Keys[i].Time, r.Keys[i].Time, 9);
            Assert.Equal(given.Keys[i].State.Theta, r.Keys[i].State.Theta, 9);
            Assert.Equal(given.Keys[i].State.Distance, r.Keys[i].State.Distance, 9);
        }
        Assert.NotSame(vm.Effective, r);
    }

    [Fact]
    public void Top_stroke_is_fitted_into_keys_at_constant_speed()
    {
        var vm = Vm(6);
        Assert.True(vm.ApplyTopStroke(CircleStroke(3)), vm.Status);
        Assert.False(vm.ClosedLoop);
        Assert.True(vm.TimingConstant);
        Assert.True(vm.Keys.Count >= 4 && vm.Keys.Count <= vm.MaxKeys);
        Assert.Equal(6.0, vm.Effective.Keys[^1].Time, 9);
        // The plan shows the horizontal position: every key sits on the drawn circle.
        foreach (var k in vm.Keys)
        {
            var (a, b) = CameraPathEditing.Plan(CameraPathEditing.Position(k.State, Y, false), Y);
            Assert.InRange(Math.Sqrt(a * a + b * b), 2.9, 3.1);
        }
    }

    [Fact]
    public void Stroke_through_the_object_is_refused_and_keeps_the_keys()
    {
        var vm = Vm(5);
        int before = vm.Keys.Count;
        var line = Enumerable.Range(0, 40).Select(i => (-3.0 + i * 0.15, 0.0)).ToList();
        Assert.False(vm.ApplyTopStroke(line));
        Assert.True(vm.StatusWarn);
        Assert.Contains("inside the object", vm.Status);
        Assert.Equal(before, vm.Keys.Count);
    }

    [Fact]
    public void Side_stroke_sets_the_elevation_of_every_key()
    {
        var vm = Vm(5);
        Assert.True(vm.ApplySideStroke(new[] { (0.0, 50.0), (1.0, 50.0) }));
        Assert.All(vm.Keys, k => Assert.Equal(50 * Deg, CameraPathEditing.ElevationOf(k.State, false), 9));
    }

    [Fact]
    public void Dragging_a_key_time_switches_to_per_key_and_holds_it()
    {
        var vm = Vm(6);
        Assert.True(vm.TimingConstant);
        vm.SetKeyTime(1, 2.2);
        Assert.True(vm.TimingPerKey);
        Assert.Equal(2.2, vm.Effective.Keys[1].Time, 6);
        Assert.Equal(6.0, vm.Effective.Keys[^1].Time, 9);

        vm.SelectedIndex = 1;
        vm.KeyEase = CameraEase.EaseInOut;
        Assert.Equal(CameraEase.EaseInOut, vm.Effective.Keys[1].Ease);
    }

    [Fact]
    public void Add_and_delete_keys()
    {
        var vm = Vm(6);
        int n = vm.Keys.Count;
        int at = vm.AddKeyAt(1.0);
        Assert.Equal(n + 1, vm.Keys.Count);
        Assert.Equal(at, vm.SelectedIndex);
        Assert.Equal(1.0, vm.Effective.Keys[at].Time, 6);

        vm.DeleteSelectedKey();
        Assert.Equal(n, vm.Keys.Count);
        Assert.False(vm.HasSelectedKey);
    }

    [Fact]
    public void Moving_a_key_in_the_top_view_moves_it_on_the_plan()
    {
        var vm = Vm(6);
        vm.MoveKeyInPlan(0, 5, 0);
        var (a, b) = CameraPathEditing.Plan(CameraPathEditing.Position(vm.Keys[0].State, Y, false), Y);
        Assert.Equal(5.0, a, 9);
        Assert.Equal(0.0, b, 9);
        vm.MoveKeyInSide(0, 60);
        Assert.Equal(60, CameraPathEditing.SideValue(vm.Keys[0].State, CameraMoveMode.Orbit, Y, false), 9);
    }

    [Fact]
    public void Shapes_switch_the_mode_and_the_loop()
    {
        var vm = Vm(6);
        vm.ApplyShape(CameraPathShape.StraightIn);
        Assert.Equal(CameraMoveMode.Dive, vm.Mode);
        Assert.False(vm.ClosedLoop);
        Assert.Contains(vm.Shapes, s => s.Shape == CameraPathShape.SpiralIn);

        vm.ApplyShape(CameraPathShape.Corkscrew);
        Assert.Equal(CameraMoveMode.FlyThrough, vm.Mode);
        Assert.True(vm.IsFlyThrough);

        vm.ApplyShape(CameraPathShape.Figure8);
        Assert.Equal(CameraMoveMode.Orbit, vm.Mode);
        Assert.True(vm.ClosedLoop);
    }

    [Fact]
    public void Relief_dives_but_does_not_pick_fly_through()
    {
        // #2187 — Relief 3D dives in the editor; fly-through is set in the Scene Editor.
        var vm = Vm(4, relief: true);
        Assert.True(vm.CanDive);
        Assert.False(vm.CanFly);
        vm.Mode = CameraMoveMode.Dive;
        Assert.Equal(CameraMoveMode.Dive, vm.Mode);
        Assert.Equal(CameraMoveMode.Dive, vm.Effective.Mode);
        var (lo, hi) = vm.SideRange;                    // log-distance, not the 0..90° elevation
        Assert.True(hi < 10 && lo < 0, $"{lo}..{hi}");
        vm.Mode = CameraMoveMode.FlyThrough;
        Assert.Equal(CameraMoveMode.Dive, vm.Mode);
        Assert.False(vm.HasEstimator);
        Assert.Null(vm.Silhouette(16, default));
    }

    [Fact]
    public void Estimator_drives_the_path_check_silhouette_and_object_size()
    {
        var vm = Vm(6, estimator: Sphere);
        Assert.True(vm.HasEstimator);
        Assert.Equal(1.0, vm.ObjectRadius, 3);
        Assert.NotNull(vm.Probe);
        Assert.Empty(vm.Probe!.Inside);           // the default circle is clear
        Assert.False(vm.StatusWarn);
        var sil = vm.Silhouette(32, default)!.Value;
        Assert.Contains(true, sil.Mask);

        // Drag a key into the sphere: those segments are flagged.
        vm.MoveKeyInPlan(0, 0.2, 0);
        Assert.NotEmpty(vm.Probe!.Inside);
        Assert.True(vm.StatusWarn);
        Assert.Contains(vm.Samples, s => s.Inside);
    }

    [Fact]
    public void Dive_from_the_origin_ends_outside_the_object()
    {
        var vm = Vm(6, estimator: Sphere);
        vm.ApplyShape(CameraPathShape.StraightIn);
        Assert.True(vm.Effective.Keys[^1].State.Distance > 1.0);
        Assert.Empty(vm.Probe!.Inside);
    }

    [Fact]
    public void Clicking_the_camera_view_picks_the_target()
    {
        var vm = Vm(6, estimator: Sphere);
        Assert.False(vm.HasPickedTarget);
        Assert.True(vm.PickTarget(new OverlayPoint(0.5, 0.5), 16.0 / 9));
        Assert.True(vm.HasPickedTarget);
        Assert.Equal(1.0, Norm(vm.Target), 3);
        Assert.All(vm.Keys, k => Assert.Equal(vm.Target, (k.State.TargetX, k.State.TargetY, k.State.TargetZ)));
        Assert.NotEqual("Origin", vm.TargetText);

        Assert.False(vm.PickTarget(new OverlayPoint(0.01, 0.01), 16.0 / 9));   // sky
        vm.ResetTargetCommand.Execute().Subscribe();
        Assert.Equal("Origin", vm.TargetText);
    }

    [Fact]
    public void Cancel_closes_without_a_result()
    {
        var vm = Vm(5);
        bool? closed = null;
        vm.CloseRequested += (_, applied) => closed = applied;
        vm.CancelCommand.Execute().Subscribe();
        Assert.False(closed);
        Assert.Null(vm.Result);
    }

    [Fact]
    public void Scene_editor_opens_the_editor_and_applies_its_track()
    {
        var (svc, state) = LibraryService.Create();
        state.Regions = new() { "Bulb" };
        state.RegionInfo["Bulb"] = (FractalType.Mandelbulb, false);
        var editor = new SceneEditorViewModel(svc);
        var row = editor.Shots.Single();
        row.SelectedRegion = "Bulb";
        row.AddCameraKeyCommand.Execute().Subscribe();
        SceneShotRowViewModel? asked = null;
        editor.DrawCameraPathRequested += (_, r) => asked = r;
        row.DrawCameraPathCommand.Execute().Subscribe();
        Assert.Same(row, asked);

        var ctx = editor.CameraPathEditorContextFor(row);
        Assert.Equal(FractalType.Mandelbulb, ctx.Type);
        Assert.Equal(row.DurationSeconds, ctx.DurationSeconds);
        Assert.Null(ctx.Estimator);              // no live view in the test

        var vm = new CameraPathEditorViewModel(ctx);
        vm.ApplyShape(CameraPathShape.SpiralUp);
        vm.ApplyCommand.Execute().Subscribe();
        row.ReplaceCameraTrack(vm.Result!);

        var shot = row.ToShot();
        Assert.Equal(vm.Result!.Keys.Count, shot.Camera!.Keys.Count);
        Assert.Equal(vm.Result.Mode, shot.Camera.Mode);
        Assert.Equal(row.DurationSeconds, shot.Camera.Keys[^1].Time, 6);
    }
}
