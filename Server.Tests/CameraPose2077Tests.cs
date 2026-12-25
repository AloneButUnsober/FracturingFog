// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2077 (slice 1) — the scene camera pose: target / roll / field of view on top of
// the orbit triple, the Dive and Fly-through move modes, the path probe, the
// per-mode path-fit rule, distance-aware detail, and their batch round trips
// (scene JSON, --param region keys, the offline scene renderer).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

using FracturingFog;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Export;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

using LibraryService = FracturingFog.Server.Tests.SceneEditorPickerRefreshTests.LibraryService;

namespace FracturingFog.Server.Tests;

public sealed class CameraPose2077Tests
{
    private static CameraTrack Track(CameraMoveMode mode, CameraInterpolation interp, params (double T, CameraState S)[] keys)
    {
        var t = new CameraTrack { Mode = mode, Interpolation = interp };
        foreach (var (time, s) in keys) t.Add(new CameraKey(time, s));
        return t;
    }

    private static double Len((double X, double Y, double Z) v) => Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);

    // ── Pose geometry ───────────────────────────────────────────────────────

    [Theory]
    [InlineData(CameraUpAxis.Y)]
    [InlineData(CameraUpAxis.Z)]
    public void Orbit_form_round_trips_through_position_and_target(CameraUpAxis up)
    {
        var rng = new Random(2077);
        for (int i = 0; i < 200; i++)
        {
            var s = new CameraState(0.1 + rng.NextDouble() * 20, (rng.NextDouble() - 0.5) * 2 * Math.PI, 0.05 + rng.NextDouble() * (Math.PI - 0.1))
            {
                TargetX = rng.NextDouble() - 0.5, TargetY = rng.NextDouble() - 0.5, TargetZ = rng.NextDouble() - 0.5,
                Roll = rng.NextDouble(), Fov = 30 + rng.NextDouble() * 60,
            };
            var back = CameraGeometry.FromPose(CameraGeometry.ToPose(s, up), up, s.Theta);
            Assert.Equal(s.Distance, back.Distance, 9);
            Assert.Equal(s.Theta, back.Theta, 9);
            Assert.Equal(s.Phi, back.Phi, 9);
            Assert.Equal((s.TargetX, s.TargetY, s.TargetZ, s.Roll, s.Fov), (back.TargetX, back.TargetY, back.TargetZ, back.Roll, back.Fov));
        }
    }

    [Fact]
    public void FromPose_unwraps_azimuth_to_the_nearest_turn()
    {
        var s = new CameraState(3, 0.2 + 4 * Math.PI, 1.0);
        var back = CameraGeometry.FromPose(CameraGeometry.ToPose(s, CameraUpAxis.Y), CameraUpAxis.Y, thetaNear: 4 * Math.PI);
        Assert.Equal(0.2 + 4 * Math.PI, back.Theta, 9);
    }

    [Fact]
    public void Y_up_position_matches_the_raymarchers_orbit_camera()
    {
        // The calculators place the camera at d·(sinφ cosθ, cosφ, sinφ sinθ).
        var p = CameraGeometry.PositionOf(new CameraState(2.5, 0.7, 1.1), CameraUpAxis.Y);
        Assert.Equal(2.5 * Math.Sin(1.1) * Math.Cos(0.7), p.X, 12);
        Assert.Equal(2.5 * Math.Cos(1.1), p.Y, 12);
        Assert.Equal(2.5 * Math.Sin(1.1) * Math.Sin(0.7), p.Z, 12);
    }

    // ── Track evaluation ────────────────────────────────────────────────────

    [Fact]
    public void Plain_orbit_track_evaluates_exactly_as_before()
    {
        // No target / roll / fov, mode Orbit: the result is the pre-#2077 blend, with
        // every extra at its default, whatever up axis or native fov is passed.
        var t = Track(CameraMoveMode.Orbit, CameraInterpolation.CatmullRom,
            (0, new CameraState(3, 0, 0.5)), (1, new CameraState(4, 1, 0.8)), (2.5, new CameraState(2, 2.5, 1.2)));
        Assert.False(t.UsesPose);
        for (double time = -0.5; time <= 3.0; time += 0.125)
        {
            var a = t.Evaluate(time);
            var b = t.Evaluate(time, CameraUpAxis.Z, 45.0);
            Assert.Equal(a, b);
            Assert.Equal((0.0, 0.0, 0.0, 0.0, 0.0), (a.TargetX, a.TargetY, a.TargetZ, a.Roll, a.Fov));
        }
    }

    [Theory]
    [InlineData(CameraInterpolation.Linear)]
    [InlineData(CameraInterpolation.CatmullRom)]
    public void Dive_moves_at_a_constant_zoom_rate(CameraInterpolation interp)
    {
        // Two keys: log(distance) is blended, so equal time steps are equal ratios.
        var t = Track(CameraMoveMode.Dive, interp,
            (0, new CameraState(10, 0.3, 1.0) { TargetX = 0.5 }), (4, new CameraState(0.001, 0.3, 1.0) { TargetX = 0.5 }));
        double ratio0 = t.Evaluate(0.5).Distance / t.Evaluate(1.0).Distance;
        for (double time = 1.0; time < 3.9; time += 0.5)
            Assert.Equal(ratio0, t.Evaluate(time).Distance / t.Evaluate(time + 0.5).Distance, 9);
        Assert.Equal(Math.Pow(10.0 / 0.001, 0.125), ratio0, 9);   // 8 equal steps over 4 decades
        Assert.Equal(0.5, t.Evaluate(2.0).TargetX, 12);
    }

    [Fact]
    public void Fly_through_blends_positions_in_world_space()
    {
        // Two keys on opposite sides of the object: an orbit blend swings round it,
        // a fly-through goes straight through the middle.
        var a = new CameraState(3, 0, Math.PI / 2);
        var b = new CameraState(3, Math.PI, Math.PI / 2);
        var fly = Track(CameraMoveMode.FlyThrough, CameraInterpolation.Linear, (0, a), (2, b));
        fly.Look = CameraLookMode.AlongPath;
        var mid = fly.Evaluate(1.0);
        var pos = CameraGeometry.PositionOf(mid, CameraUpAxis.Y);
        Assert.True(Len(pos) < 1e-9, $"fly-through midpoint {pos} should be the origin");

        var orbit = Track(CameraMoveMode.Orbit, CameraInterpolation.Linear, (0, a), (2, b));
        Assert.Equal(3.0, Len(CameraGeometry.PositionOf(orbit.Evaluate(1.0), CameraUpAxis.Y)), 9);
    }

    [Fact]
    public void Fly_through_along_path_faces_the_direction_of_travel()
    {
        var a = new CameraState(3, 0, Math.PI / 2);                 // (3, 0, 0)
        var b = new CameraState(3, Math.PI / 2, Math.PI / 2);       // (0, 0, 3)
        var fly = Track(CameraMoveMode.FlyThrough, CameraInterpolation.Linear, (0, a), (1, b));
        fly.Look = CameraLookMode.AlongPath;
        var s = fly.Evaluate(0.25);
        var pose = CameraGeometry.ToPose(s, CameraUpAxis.Y);
        var dir = (pose.Target.X - pose.Position.X, pose.Target.Y - pose.Position.Y, pose.Target.Z - pose.Position.Z);
        double l = Len(dir);
        Assert.Equal(-1 / Math.Sqrt(2), dir.Item1 / l, 9);
        Assert.Equal(0.0, dir.Item2 / l, 9);
        Assert.Equal(1 / Math.Sqrt(2), dir.Item3 / l, 9);
    }

    [Fact]
    public void Fly_through_at_target_keeps_looking_at_the_blended_target()
    {
        var a = new CameraState(2, 0.4, 1.0) { TargetX = 1 };
        var b = new CameraState(5, 2.0, 0.6) { TargetX = 1, TargetY = 2 };
        var fly = Track(CameraMoveMode.FlyThrough, CameraInterpolation.Linear, (0, a), (1, b));
        var s = fly.Evaluate(0.5);
        Assert.Equal((1.0, 1.0, 0.0), (s.TargetX, s.TargetY, s.TargetZ));
        // the position is the straight-line midpoint of the two key positions
        var pa = CameraGeometry.PositionOf(a, CameraUpAxis.Y);
        var pb = CameraGeometry.PositionOf(b, CameraUpAxis.Y);
        var p = CameraGeometry.PositionOf(s, CameraUpAxis.Y);
        Assert.Equal((pa.X + pb.X) / 2, p.X, 9);
        Assert.Equal((pa.Y + pb.Y) / 2, p.Y, 9);
        Assert.Equal((pa.Z + pb.Z) / 2, p.Z, 9);
    }

    [Fact]
    public void Mixed_field_of_view_keys_blend_from_the_native_lens()
    {
        var t = Track(CameraMoveMode.Orbit, CameraInterpolation.Linear,
            (0, new CameraState(3, 0, 1)), (1, new CameraState(3, 0, 1) { Fov = 30 }));
        Assert.True(t.UsesPose);
        Assert.Equal(52.5, t.Evaluate(0.25, CameraUpAxis.Y, 60).Fov, 9);   // 60 → 30, not 0 → 30
        Assert.Equal(41.25, t.Evaluate(0.25, CameraUpAxis.Z, 45).Fov, 9);
    }

    // ── Scene JSON (the --batch scene path loads through these options) ───────

    [Fact]
    public void Legacy_camera_json_is_unchanged_and_still_loads()
    {
        var opts = SceneLibrary.BuildJsonOptions();
        var t = Track(CameraMoveMode.Orbit, CameraInterpolation.CatmullRom,
            (0, new CameraState(3, 0, 0.5)), (2, new CameraState(4, 1, 0.8)));
        string json = JsonSerializer.Serialize(t, opts);
        foreach (var name in new[] { "TargetX", "TargetY", "TargetZ", "Roll", "Fov", "Mode", "Look" })
            Assert.DoesNotContain("\"" + name + "\"", json);

        // a pre-#2077 file (no pose keys) loads as plain orbits
        const string old = "{\"Keys\":[{\"Time\":0,\"State\":{\"Distance\":3,\"Theta\":0,\"Phi\":0.5}}],\"Interpolation\":\"Linear\"}";
        var back = JsonSerializer.Deserialize<CameraTrack>(old, opts)!;
        Assert.Equal(CameraMoveMode.Orbit, back.Mode);
        Assert.False(back.UsesPose);
        Assert.Equal(new CameraState(3, 0, 0.5), back.Keys[0].State);
    }

    [Fact]
    public void Pose_track_round_trips_through_scene_json()
    {
        var opts = SceneLibrary.BuildJsonOptions();
        var t = Track(CameraMoveMode.FlyThrough, CameraInterpolation.Bezier,
            (0, new CameraState(3, 0.1, 0.5) { TargetX = 0.25, TargetY = -0.5, TargetZ = 0.125, Roll = 0.3, Fov = 35 }),
            (2, new CameraState(0.2, 1.2, 0.9) { TargetX = 0.3 }));
        t.Look = CameraLookMode.Free;
        var scene = new SceneData { Name = "rt", Shots = { new SceneShot { Name = "s", FractalType = FractalType.Mandelbulb, Camera = t } } };
        string json = JsonSerializer.Serialize(scene, opts);
        Assert.Contains("\"FlyThrough\"", json);
        var back = JsonSerializer.Deserialize<SceneData>(json, opts)!.Shots[0].Camera!;
        Assert.Equal(CameraMoveMode.FlyThrough, back.Mode);
        Assert.Equal(CameraLookMode.Free, back.Look);
        Assert.Equal(CameraInterpolation.Bezier, back.Interpolation);
        Assert.Equal(t.Keys.Select(k => (k.Time, k.State)), back.Keys.Select(k => (k.Time, k.State)));
        Assert.Equal(t.Evaluate(0.7, CameraUpAxis.Y, 60), back.Evaluate(0.7, CameraUpAxis.Y, 60));
    }

    // ── Binding ─────────────────────────────────────────────────────────────

    [Fact]
    public void Plain_orbit_track_leaves_the_rest_of_the_pose_alone()
    {
        var p = new FractalParameters { CameraTargetX = 0.4, CameraRoll = 0.2, CameraFovDegrees = 40 };
        var t = Track(CameraMoveMode.Orbit, CameraInterpolation.Linear, (0, new CameraState(5, 1, 1)));
        CameraParamBinding.ApplyTrack(p, FractalType.Mandelbulb, t, 0, viewZoom: 3);
        Assert.Equal((5.0, 1.0, 1.0), (p.BulbCameraDistance, p.BulbCameraTheta, p.BulbCameraPhi));
        Assert.Equal((0.4, 0.2, 40.0), (p.CameraTargetX, p.CameraRoll, p.CameraFovDegrees));
        Assert.False(p.CameraAdaptiveDetail);
    }

    [Fact]
    public void Dive_writes_the_pose_undoes_the_zoom_and_turns_on_detail()
    {
        var p = new FractalParameters();
        var t = Track(CameraMoveMode.Dive, CameraInterpolation.Linear,
            (0, new CameraState(2, 1, 1) { TargetX = 0.5, Roll = 0.25, Fov = 50 }), (1, new CameraState(0.01, 1, 1) { TargetX = 0.5 }));
        CameraParamBinding.ApplyTrack(p, FractalType.Mandelbox, t, 0, viewZoom: 4);
        Assert.Equal(2.0 * 4, p.MandelboxCameraDistance, 12);   // the renderer divides by the zoom again
        Assert.Equal((0.5, 0.25, 50.0), (p.CameraTargetX, p.CameraRoll, p.CameraFovDegrees));
        Assert.True(p.CameraAdaptiveDetail);
    }

    [Fact]
    public void Math_Plane_3D_pose_target_is_its_own_target()
    {
        var p = new FractalParameters();
        var s = new CameraState(9, 0.9, 1.1) { TargetX = 2, TargetY = -1, TargetZ = 0.5, Roll = 0.1 };
        CameraParamBinding.ApplyPose(p, FractalType.MathPlane3D, s);
        Assert.Equal((2.0, -1.0, 0.5), (p.MathPlane3DTargetX, p.MathPlane3DTargetY, p.MathPlane3DTargetZ));
        Assert.Equal((0.0, 0.0, 0.0), (p.CameraTargetX, p.CameraTargetY, p.CameraTargetZ));
        Assert.Equal(s, CameraParamBinding.ReadPose(p, FractalType.MathPlane3D));
        Assert.Equal(CameraUpAxis.Z, CameraParamBinding.UpAxisOf(FractalType.MathPlane3D));
        Assert.Equal(45.0, CameraParamBinding.NativeFovDegrees(FractalType.CosmicWeb, p));
    }

    [Fact]
    public void ReadFor_returns_the_whole_pose_for_capture()
    {
        var p = new FractalParameters { CameraTargetY = 0.3, CameraFovDegrees = 25 };
        var s = CameraParamBinding.ReadFor(p, FractalType.Kleinian);
        Assert.Equal((0.3, 25.0), (s.TargetY, s.Fov));
    }

    [Fact]
    public void Math_Plane_3D_camera_takes_roll_fov_and_scaled_near_plane()
    {
        var p = new FractalParameters();
        var plain = MathPlane3DCamera.For(p, 1, 64, 48);
        Assert.Equal(MathPlane3DCamera.Near, plain.NearClip);
        p.CameraRoll = Math.PI / 2;
        p.CameraFovDegrees = 90;
        p.CameraAdaptiveDetail = true;
        p.MathPlane3DCameraDistance = 0.01;
        var c = MathPlane3DCamera.For(p, 1, 64, 48);
        Assert.Equal(24.0, c.Focal, 9);                                  // h/2 / tan(45°)
        Assert.Equal(plain.Forward.X, c.Forward.X, 12);                  // roll keeps the view direction
        Assert.True(c.NearClip < MathPlane3DCamera.Near * 0.02);         // close-up keeps its foreground
    }

    // ── Calculators: the pose reaches the rendered camera ───────────────────

    public static IEnumerable<object[]> RaymarchTypes() => new[]
    {
        new object[] { FractalType.Mandelbulb }, new object[] { FractalType.Mandelbox }, new object[] { FractalType.Kifs },
        new object[] { FractalType.QuaternionJulia }, new object[] { FractalType.QuaternionMandelbrot },
        new object[] { FractalType.Kleinian }, new object[] { FractalType.BicomplexMandelbrot },
        new object[] { FractalType.Coquaternion }, new object[] { FractalType.Julibrot },
        new object[] { FractalType.AmazingOctahedron },   // #2229
    };

    private static IFractalCalculator Calc(FractalType type, int w, int h) => type switch
    {
        FractalType.Mandelbulb => new MandelbulbCalculator(w, h),
        FractalType.Mandelbox => new MandelboxCalculator(w, h),
        FractalType.Kifs => new KifsCalculator(w, h),
        FractalType.QuaternionJulia => new QuatJuliaCalculator(w, h),
        FractalType.QuaternionMandelbrot => new QuatMandelbrotCalculator(w, h),
        FractalType.Kleinian => new KleinianCalculator(w, h),
        FractalType.BicomplexMandelbrot => new BicomplexMandelbrotCalculator(w, h),
        FractalType.Coquaternion => new CoquaternionMandelbrotCalculator(w, h),
        FractalType.Julibrot => new DualOrbitVolumeCalculator(w, h),
        FractalType.AmazingOctahedron => new AmazingOctahedronCalculator(w, h),
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    private static (Raymarch3DCamera Cam, uint[] Frame, Func<double, double, double, double>? De) Render(FractalType type, FractalParameters p, int w = 17, int h = 13)
    {
        var c = Calc(type, w, h);
        c.ColorMap = ColorPalette.BuiltIns[0];
        c.Zoom = 1.0;
        var fx = p.Lighting;
        fx.SsaoSamples = 0;
        fx.EdgeStrength = 0;
        p.Lighting = fx;
        c.GetType().GetProperty("FractalParameters")!.SetValue(c, p);
        c.Calculate(CancellationToken.None);
        var cam = ((IRaymarch3DCameraSource)c).LastCamera!.Value;
        return (cam, (uint[])c.ColorBuffer.Clone(), ((IDistanceProbeSource)c).LastDistanceEstimator);
    }

    [Theory]
    [MemberData(nameof(RaymarchTypes))]
    public void Target_roll_and_fov_place_the_rendered_camera(FractalType type)
    {
        // Orbit a target close in: the eye sits at target + orbit offset, looks at the
        // target, the roll turns right / up about the view, the lens is the pose's.
        var p = new FractalParameters();
        var s = new CameraState(1.5, 0.6, 1.0) { TargetX = 0.3, TargetY = -0.2, TargetZ = 0.1, Roll = 0.4, Fov = 40 };
        CameraParamBinding.ApplyPose(p, type, s);
        var (cam, frame, de) = Render(type, p);

        var eye = CameraGeometry.PositionOf(s, CameraUpAxis.Y);
        Assert.Equal(eye.X, cam.Eye.X, 9);
        Assert.Equal(eye.Y, cam.Eye.Y, 9);
        Assert.Equal(eye.Z, cam.Eye.Z, 9);
        var toT = (X: s.TargetX - eye.X, Y: s.TargetY - eye.Y, Z: s.TargetZ - eye.Z);
        double l = Len(toT);
        Assert.Equal(toT.X / l, cam.Forward.X, 9);
        Assert.Equal(toT.Y / l, cam.Forward.Y, 9);
        Assert.Equal(toT.Z / l, cam.Forward.Z, 9);
        Assert.Equal(Math.Tan(20 * Math.PI / 180), cam.FovScale, 12);

        // roll: the un-rolled right is cos·right − sin·up of the rolled basis
        var unrolled = Render(type, new FractalParameters().Also(q => CameraParamBinding.ApplyPose(q, type, s with { Roll = 0 }))).Cam;
        double c = Math.Cos(0.4), sn = Math.Sin(0.4);
        Assert.Equal(c * unrolled.Right.X + sn * unrolled.Up.X, cam.Right.X, 9);
        Assert.Equal(c * unrolled.Up.Y - sn * unrolled.Right.Y, cam.Up.Y, 9);

        Assert.NotNull(de);
        Assert.Contains(frame, px => px != 0);
    }

    [Fact]
    public void Adaptive_detail_is_byte_identical_at_todays_distance()
    {
        // The Mandelbulb at its default distance is well over the detail distance
        // from the surface, so turning distance-aware detail on changes nothing.
        var off = Render(FractalType.Mandelbulb, new FractalParameters(), 33, 25).Frame;
        var on = Render(FractalType.Mandelbulb, new FractalParameters { CameraAdaptiveDetail = true }, 33, 25).Frame;
        Assert.Equal(off, on);
    }

    [Fact]
    public void Adaptive_detail_changes_a_close_up()
    {
        // Walk in from outside along a ray until the bulb's own estimate says the
        // camera is 0.02 from the surface, then look further in along that ray.
        var de = Render(FractalType.Mandelbulb, new FractalParameters()).De!;
        var dir = (X: -0.8, Y: -0.36, Z: -0.48);
        var pos = (X: 2.5, Y: 1.125, Z: 1.5);
        for (int i = 0; i < 400 && de(pos.X, pos.Y, pos.Z) > 0.02; i++)
        {
            double d = de(pos.X, pos.Y, pos.Z);
            pos = (pos.X + dir.X * d, pos.Y + dir.Y * d, pos.Z + dir.Z * d);
        }
        Assert.InRange(de(pos.X, pos.Y, pos.Z), 0.0, 0.0201);
        var target = (pos.X + dir.X * 0.2, pos.Y + dir.Y * 0.2, pos.Z + dir.Z * 0.2);
        var s = CameraGeometry.FromPose(new CameraPose(pos, target), CameraUpAxis.Y);

        var p = new FractalParameters();
        CameraParamBinding.ApplyPose(p, FractalType.Mandelbulb, s);
        var off = Render(FractalType.Mandelbulb, p, 33, 25).Frame;   // a target orbit: no floor, normal epsilon
        p.CameraAdaptiveDetail = true;
        var on = Render(FractalType.Mandelbulb, p, 33, 25).Frame;    // epsilon × 0.02
        Assert.NotEqual(off, on);
    }

    // ── Path probe + per-mode path fit ──────────────────────────────────────

    private static double UnitSphere(double x, double y, double z) => Math.Sqrt(x * x + y * y + z * z) - 1.0;

    [Fact]
    public void Probe_flags_the_part_of_a_fly_through_inside_the_object()
    {
        var fly = Track(CameraMoveMode.FlyThrough, CameraInterpolation.Linear,
            (0, new CameraState(3, 0, Math.PI / 2)), (6, new CameraState(3, Math.PI, Math.PI / 2)));
        var r = CameraPathProbe.Check(fly, FractalType.Mandelbulb, UnitSphere);
        Assert.True(r.Checked);
        Assert.False(r.Clear);
        var (start, end) = Assert.Single(r.Inside);
        Assert.InRange(start, 1.95, 2.05);   // x = 3 − t → enters at x = 1 (t = 2), leaves at t = 4
        Assert.InRange(end, 3.95, 4.05);
        Assert.InRange(r.MinClearance, -1.0001, -0.999);
        Assert.Contains("enters the object", r.Describe());
    }

    [Fact]
    public void Probe_reports_a_clear_orbit_and_an_unknown_without_estimator()
    {
        var orbit = Track(CameraMoveMode.Orbit, CameraInterpolation.CatmullRom,
            (0, new CameraState(3, 0, 1)), (2, new CameraState(3, 2, 1.2)), (4, new CameraState(2.5, 4, 1)));
        var r = CameraPathProbe.Check(orbit, FractalType.Mandelbulb, UnitSphere);
        Assert.True(r.Clear);
        // an orbit at view zoom 4 sits at distance / 4 = 0.75: inside
        Assert.False(CameraPathProbe.Check(orbit, FractalType.Mandelbulb, UnitSphere, viewZoom: 4).Clear);
        var none = CameraPathProbe.Check(orbit, FractalType.MirrorSpheres, null);
        Assert.False(none.Checked);
        Assert.False(none.Clear);
    }

    [Fact]
    public void Probe_uses_the_live_frame_estimator_of_the_calculator()
    {
        var (_, _, de) = Render(FractalType.Mandelbulb, new FractalParameters());
        Assert.NotNull(de);
        var dive = Track(CameraMoveMode.Dive, CameraInterpolation.Linear,
            (0, new CameraState(3, 0.5, 1.0)), (2, new CameraState(0.001, 0.5, 1.0)));
        var r = CameraPathProbe.Check(dive, FractalType.Mandelbulb, de);
        Assert.True(r.Checked);
        Assert.False(r.Clear);   // a dive to the origin ends inside the bulb
    }

    private static List<(double, double)> Arc(double r0, double r1, int n = 40)
    {
        var pts = new List<(double, double)>();
        for (int i = 0; i <= n; i++)
        {
            double f = (double)i / n, a = Math.PI * f, r = r0 + (r1 - r0) * f;
            pts.Add((r * Math.Cos(a), r * Math.Sin(a)));
        }
        return pts;
    }

    [Fact]
    public void Path_fit_rejects_entering_the_object_for_an_orbit_only()
    {
        var pts = Arc(3.0, 0.3);   // spirals in past the object's radius (1.2)
        var orbit = CameraPathFit.Fit(pts, new CameraPathFitOptions());
        Assert.False(orbit.Ok);
        Assert.Contains("inside the object", orbit.Error);

        var dive = CameraPathFit.Fit(pts, new CameraPathFitOptions { Mode = CameraMoveMode.Dive });
        Assert.True(dive.Ok, dive.Error);
        Assert.Equal(CameraMoveMode.Dive, dive.Track!.Mode);

        var fly = CameraPathFit.Fit(pts, new CameraPathFitOptions { Mode = CameraMoveMode.FlyThrough, Look = CameraLookMode.AlongPath });
        Assert.True(fly.Ok, fly.Error);
        Assert.Equal(CameraLookMode.AlongPath, fly.Track!.Look);
    }

    [Fact]
    public void Path_fit_keeps_a_dive_off_the_exact_centre()
    {
        var pts = new List<(double, double)> { (3, 0), (1.5, 0), (0.0, 0.0) };
        var r = CameraPathFit.Fit(pts, new CameraPathFitOptions { Mode = CameraMoveMode.Dive });
        Assert.False(r.Ok);
        Assert.Contains("exact centre", r.Error);
    }

    // ── Region snapshot / --param (batch still images) ──────────────────────

    [Fact]
    public void Region_snapshot_round_trips_the_pose_and_omits_defaults()
    {
        Assert.Null(RegionFractalParams.Snapshot(FractalType.Mandelbulb, new FractalParameters())?.Cam3DTargetX);
        string plain = JsonSerializer.Serialize(RegionFractalParams.Snapshot(FractalType.Mandelbulb, new FractalParameters()));
        Assert.DoesNotContain("Cam3DTarget", plain);
        Assert.DoesNotContain("Cam3DRoll", plain);

        var live = new FractalParameters
        {
            CameraTargetX = 0.25, CameraTargetY = -0.5, CameraTargetZ = 0.75, CameraRoll = 0.3,
            CameraFovDegrees = 35, CameraAdaptiveDetail = true, CameraDetailDistance = 0.5,
        };
        var snap = RegionFractalParams.Snapshot(FractalType.Mandelbulb, live)!;
        var stored = JsonSerializer.Deserialize<RegionFractalParams>(JsonSerializer.Serialize(snap))!;
        var recalled = new FractalParameters();
        stored.ApplyTo(recalled);
        Assert.Equal((0.25, -0.5, 0.75, 0.3, 35.0, true, 0.5),
            (recalled.CameraTargetX, recalled.CameraTargetY, recalled.CameraTargetZ, recalled.CameraRoll,
             recalled.CameraFovDegrees, recalled.CameraAdaptiveDetail, recalled.CameraDetailDistance));

        // the camera-only snapshot (orbit drivers) carries the pose too
        var camOnly = RegionFractalParams.CameraSnapshot(FractalType.Mandelbulb, live)!;
        Assert.Equal(0.25, camOnly.Cam3DTargetX);
        Assert.Equal(true, camOnly.Cam3DAdaptiveDetail);
    }

    [Fact]
    public void Recalling_a_plain_region_clears_a_previous_dive()
    {
        var live = new FractalParameters { CameraTargetX = 0.5, CameraRoll = 1, CameraFovDegrees = 20, CameraAdaptiveDetail = true };
        RegionFractalParams.Snapshot(FractalType.Mandelbulb, new FractalParameters())!.ApplyTo(live);
        Assert.Equal((0.0, 0.0, 0.0, false), (live.CameraTargetX, live.CameraRoll, live.CameraFovDegrees, live.CameraAdaptiveDetail));
    }

    [Fact]
    public void Lone_param_key_keeps_the_rest_of_the_pose()
    {
        var rp = RegionFractalParams.FromKeyValues(new[] { new KeyValuePair<string, string>("Cam3DTargetX", "0.5") },
            FractalType.Mandelbox, out string? error);
        Assert.Null(error);
        Assert.Equal((int)FractalType.Mandelbox, rp!.Cam3DFamily);
        var p = new FractalParameters { CameraRoll = 0.7, MandelboxCameraDistance = 9 };
        rp.ApplyTo(p);
        Assert.Equal((0.5, 0.7, 9.0), (p.CameraTargetX, p.CameraRoll, p.MandelboxCameraDistance));
    }

    [Fact]
    public void Param_key_values_round_trip_the_pose()
    {
        var live = new FractalParameters { CameraTargetZ = -0.125, CameraFovDegrees = 72, CameraAdaptiveDetail = true };
        var kv = RegionFractalParams.Snapshot(FractalType.Kleinian, live)!.ToKeyValues();
        Assert.Contains(kv, x => x.Key == "Cam3DTargetZ");
        var back = RegionFractalParams.FromKeyValues(kv, FractalType.Kleinian, out string? error);
        Assert.Null(error);
        var p = new FractalParameters();
        back!.ApplyTo(p);
        Assert.Equal((-0.125, 72.0, true), (p.CameraTargetZ, p.CameraFovDegrees, p.CameraAdaptiveDetail));
    }

    // ── Scene editor ────────────────────────────────────────────────────────

    [Fact]
    public void Scene_editor_keeps_the_pose_and_saves_the_modes()
    {
        var (svc, _) = LibraryService.Create();
        var vm = new SceneEditorViewModel(svc);
        var row = vm.Shots.Single();
        row.FractalType = FractalType.Mandelbulb;
        var t = Track(CameraMoveMode.FlyThrough, CameraInterpolation.Linear,
            (0, new CameraState(3, 0, Math.PI / 2) { TargetX = 0.2, Roll = 0.1, Fov = 40 }),
            (6, new CameraState(3, Math.PI, Math.PI / 2)));
        t.Look = CameraLookMode.AlongPath;
        row.ReplaceCameraTrack(t);
        Assert.True(row.IsFlyThrough);

        row.CameraKeys[0].Distance = 3.5;   // an edit keeps the rest of the pose
        row.AddCameraKeyCommand.Execute().Subscribe();
        var saved = vm.BuildData().Shots[0].Camera!;
        Assert.Equal(CameraMoveMode.FlyThrough, saved.Mode);
        Assert.Equal(CameraLookMode.AlongPath, saved.Look);
        Assert.Equal((3.5, 0.2, 0.1, 40.0), (saved.Keys[0].State.Distance, saved.Keys[0].State.TargetX, saved.Keys[0].State.Roll, saved.Keys[0].State.Fov));
        Assert.Equal(saved.Keys[1].State, saved.Keys[2].State);   // + Key copies the whole last pose

        // Check path: the live view's estimate flags the crossing in yellow
        row.CameraKeys.RemoveAt(2);
        vm.ProbeLiveView = type => (UnitSphere, 1.0);
        row.CheckCameraPathCommand.Execute().Subscribe();
        Assert.True(row.PathCheckWarn);
        Assert.Contains("enters the object", row.PathCheckText);

        vm.ProbeLiveView = type => (null, 1.0);
        vm.CheckCameraPath(row);
        Assert.False(row.PathCheckWarn);
        Assert.StartsWith("Not checked", row.PathCheckText);
    }

    // ── Offline scene renderer (the --batch scene path) ─────────────────────

    [Fact]
    public void Offline_scene_render_plays_the_pose()
    {
        uint[] FirstFrame(CameraState key)
        {
            var track = Track(CameraMoveMode.Orbit, CameraInterpolation.Linear, (0, key), (1, key));
            var scene = new SceneData
            {
                Name = "FF-2077-" + Guid.NewGuid().ToString("N"),
                Shots = { new SceneShot { Name = "s", FractalType = FractalType.Mandelbulb, DurationSeconds = 0.1, Transition = SceneTransitionKind.Cut, Camera = track } },
            };
            string outDir = Path.Combine(Path.GetTempPath(), "FracturingFog", "2077-scene", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outDir);
            try
            {
                var r = SceneVideoRenderer.Render(scene, new SceneVideoOptions
                {
                    Width = 24, Height = 16, OutputPath = outDir, KeepFrames = true,
                    Settings = new SceneRenderSettings { Fps = 10, MotionBlurSubframes = 1 },
                }, null, CancellationToken.None);
                Assert.True(r.FramesWritten > 0, r.Message);
                var file = Directory.GetFiles(r.FrameFolder!, "frame_*.png").OrderBy(f => f, StringComparer.Ordinal).First();
                using var bmp = SkiaSharp.SKBitmap.Decode(file);
                var px = new uint[24 * 16];
                for (int y = 0; y < 16; y++)
                    for (int x = 0; x < 24; x++)
                        px[y * 24 + x] = (uint)bmp.GetPixel(x, y);
                try { Directory.Delete(r.FrameFolder!, recursive: true); } catch { /* best effort */ }
                return px;
            }
            finally
            {
                try { Directory.Delete(outDir, recursive: true); } catch { /* best effort */ }
            }
        }

        var plain = FirstFrame(new CameraState(3, 0.8, 1.1));
        var rolled = FirstFrame(new CameraState(3, 0.8, 1.1) { Roll = 0.6 });
        var aimed = FirstFrame(new CameraState(3, 0.8, 1.1) { TargetX = 0.6 });
        Assert.NotEqual(plain, rolled);
        Assert.NotEqual(plain, aimed);
    }
}

internal static class CameraPose2077TestExtensions
{
    public static FractalParameters Also(this FractalParameters p, Action<FractalParameters> act)
    {
        act(p);
        return p;
    }
}
