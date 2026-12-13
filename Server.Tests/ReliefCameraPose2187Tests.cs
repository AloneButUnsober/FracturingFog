using System;
using System.Linq;
using System.Text.Json;
using Xunit;
using FracturingFog;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering.Lighting;

namespace FracturingFog.Server.Tests;

// #2187 (#2077 slice 2) — the Relief 3D camera's full pose: orbit centre, roll,
// a dive past the panel's ×5, distance-aware detail, and the Dive / Fly-through
// move modes on a relief shot. Each check is against an independent invariant
// (rigid offset, a half-turn of the image, the geometric mean of a log blend,
// passing through the keys), not against the code's own formula.
public class ReliefCameraPose2187Tests
{
    private const int W = 400, H = 300;
    private const double Aspect = (double)W / H;

    private static FractalParameters P(Action<FractalParameters>? set = null)
    {
        var p = new FractalParameters
        {
            Relief2DEnabled = true,
            Relief2DRaymarch = true,
            Relief2DHeightScale = 1.2,
            Relief2DCameraAzimuthDeg = 25,
            Relief2DCameraElevationDeg = 40,
            Relief2DCameraFovDeg = 50,
        };
        set?.Invoke(p);
        return p;
    }

    private static HeightfieldRaymarch2D.ReliefCamera Cam(FractalParameters p)
        => HeightfieldRaymarch2D.BuildObliqueCamera(W, H, Aspect, 1.0, 1.0, p);

    // ── Camera geometry ──────────────────────────────────────────────────────

    [Fact]
    public void Default_pose_keeps_the_horizontal_right_vector()
    {
        var c = Cam(P());
        Assert.Equal(0.0, c.RY);                                   // exactly: the old camera
        Assert.Equal(0.0, c.RX * c.FX + c.RZ * c.FZ, 12);          // right ⟂ forward
    }

    [Fact]
    public void Target_moves_camera_rigidly()
    {
        var a = Cam(P());
        var b = Cam(P(p => { p.Relief2DCameraTargetX = 0.21; p.Relief2DCameraTargetY = 0.05; p.Relief2DCameraTargetZ = -0.13; }));
        Assert.Equal(a.CamX + 0.21, b.CamX, 12);
        Assert.Equal(a.CamY + 0.05, b.CamY, 12);
        Assert.Equal(a.CamZ - 0.13, b.CamZ, 12);
        // A pure translation: the view basis is unchanged.
        Assert.Equal(a.FX, b.FX, 12); Assert.Equal(a.FY, b.FY, 12); Assert.Equal(a.FZ, b.FZ, 12);
        Assert.Equal(a.RX, b.RX, 12); Assert.Equal(a.RZ, b.RZ, 12);
        Assert.Equal(a.UX, b.UX, 12); Assert.Equal(a.UY, b.UY, 12); Assert.Equal(a.UZ, b.UZ, 12);
    }

    [Fact]
    public void Roll_turns_the_basis_about_forward()
    {
        var a = Cam(P());
        var half = Cam(P(p => p.Relief2DCameraRoll = Math.PI));
        Assert.Equal(-a.RX, half.RX, 12); Assert.Equal(-a.RZ, half.RZ, 12); Assert.Equal(0.0, half.RY, 12);
        Assert.Equal(-a.UX, half.UX, 12); Assert.Equal(-a.UY, half.UY, 12); Assert.Equal(-a.UZ, half.UZ, 12);
        Assert.Equal(a.FX, half.FX, 12); Assert.Equal(a.FY, half.FY, 12); Assert.Equal(a.FZ, half.FZ, 12);

        // A quarter turn clockwise (the 3D cameras' sign): what sat straight up now
        // sits to the right, so the new right vector is the old up.
        var q = Cam(P(p => p.Relief2DCameraRoll = Math.PI / 2));
        Assert.Equal(a.UX, q.RX, 12); Assert.Equal(a.UY, q.RY, 12); Assert.Equal(a.UZ, q.RZ, 12);
        Assert.Equal(-a.RX, q.UX, 12); Assert.Equal(-a.RZ, q.UZ, 12);
        Assert.NotEqual(0.0, q.RY);
        Assert.Equal(1.0, q.RX * q.RX + q.RY * q.RY + q.RZ * q.RZ, 12);
    }

    [Fact]
    public void Zoom_past_five_pulls_the_camera_in()
    {
        var five = Cam(P(p => p.Relief2DCameraZoom = 5));
        var fifty = Cam(P(p => p.Relief2DCameraZoom = 50));
        // The camera sits on the same ray from the aim point, at a tenth of the radius.
        // The camera sits on the same orbit sphere direction at a tenth of the radius.
        Assert.Equal(five.CamX / 10.0, fifty.CamX, 12);
        Assert.Equal(five.CamY / 10.0, fifty.CamY, 12);
        Assert.Equal(five.CamZ / 10.0, fifty.CamZ, 12);
        var huge = Cam(P(p => p.Relief2DCameraZoom = 1e9));       // clamped to the pose limit
        Assert.Equal(five.CamY * 5.0 / HeightfieldRaymarch2D.MaxPoseZoom, huge.CamY, 15);
    }

    [Fact]
    public void Distance_aware_detail_tightens_close_in_and_is_off_by_default()
    {
        var off = Cam(P(p => p.Relief2DCameraZoom = 400));
        var offAgain = Cam(P(p => { p.Relief2DCameraZoom = 400; p.CameraAdaptiveDetail = false; }));
        Assert.Equal(off.Eps0, offAgain.Eps0);
        var on = Cam(P(p => { p.Relief2DCameraZoom = 400; p.CameraAdaptiveDetail = true; }));
        Assert.True(on.Eps0 < off.Eps0, $"{on.Eps0} !< {off.Eps0}");
        Assert.True(on.MaxSteps >= off.MaxSteps);
        // From the usual distance (well outside the reference) nothing changes.
        var far = Cam(P(p => { p.CameraAdaptiveDetail = true; p.CameraDetailDistance = 0.01; }));
        Assert.Equal(Cam(P()).Eps0, far.Eps0);
    }

    // ── Rendered image ───────────────────────────────────────────────────────

    private static (uint[] albedo, float[] height) Mandelbrot(int w, int h)
    {
        var calc = new MandelbrotCalculator(w, h)
        {
            CenterX = -0.75, CenterY = 0.0, Zoom = 1.0, MaxIterations = 300,
            ColorMap = new MonoBandMap(),
        };
        calc.Calculate(default);
        return ((uint[])calc.ColorBuffer.Clone(), (float[])calc.SmoothBuffer.Clone());
    }

    [Fact]
    public void Roll_half_turn_renders_the_picture_upside_down()
    {
        int w = 160, h = 120;
        var (albedo, height) = Mandelbrot(w, h);
        FractalParameters R(double roll) => P(p =>
        {
            p.Relief2DSupersample = 1;
            p.Relief2DGroundPlane = false;
            p.Relief2DCameraRoll = roll;
        });
        var a = new uint[w * h];
        var b = new uint[w * h];
        HeightfieldRaymarch2D.Render(albedo, height, w, h, R(0), a, out double hitA);
        HeightfieldRaymarch2D.Render(albedo, height, w, h, R(Math.PI), b, out double hitB);
        Assert.True(hitA > 0.05, $"hit {hitA}");
        Assert.Equal(hitA, hitB, 2);

        int close = 0, differs = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                uint pa = a[y * w + x], pb = b[(h - 1 - y) * w + (w - 1 - x)];
                if (MaxChannelDiff(pa, pb) <= 3) close++;
                if (a[y * w + x] != b[y * w + x]) differs++;
            }
        Assert.True(close >= w * h * 0.98, $"only {close} of {w * h} pixels match the half-turned image");
        Assert.True(differs > w * h / 10, "roll π left the picture unchanged");
    }

    private static int MaxChannelDiff(uint a, uint b)
    {
        int m = 0;
        for (int s = 0; s < 24; s += 8) m = Math.Max(m, Math.Abs((int)((a >> s) & 0xFF) - (int)((b >> s) & 0xFF)));
        return m;
    }

    // ── Track playback ───────────────────────────────────────────────────────

    private static CameraTrack Track(CameraMoveMode mode, params (double T, CameraState S)[] keys)
    {
        var t = new CameraTrack { Mode = mode, Interpolation = CameraInterpolation.Linear };
        foreach (var (time, s) in keys) t.Add(new CameraKey(time, s));
        return t;
    }

    private static double Deg(double d) => d * Math.PI / 180.0;

    [Fact]
    public void Pose_round_trips_through_the_relief_params()
    {
        var p = P();
        var pose = new CameraState(0.25, Deg(30), Deg(55)) { TargetX = 0.2, TargetY = 0.03, TargetZ = -0.1, Roll = 0.3, Fov = 35 };
        CameraParamBinding.ApplyReliefPose(p, pose);
        Assert.Equal(4.0, p.Relief2DCameraZoom, 12);
        Assert.Equal(35.0, p.Relief2DCameraFovDeg, 12);
        var back = CameraParamBinding.ReadRelief(p);
        Assert.Equal(0.25, back.Distance, 12);
        Assert.Equal(Deg(30), back.Theta, 12);
        Assert.Equal(Deg(55), back.Phi, 12);
        Assert.Equal((0.2, 0.03, -0.1), (back.TargetX, back.TargetY, back.TargetZ));
        Assert.Equal(0.3, back.Roll);
        Assert.Equal(35.0, back.Fov);

        // A dive's close end: past the panel's ×5, up to the pose limit.
        CameraParamBinding.ApplyReliefPose(p, new CameraState(0.002, 0, Deg(40)));
        Assert.Equal(500.0, p.Relief2DCameraZoom, 9);
        CameraParamBinding.ApplyReliefPose(p, new CameraState(1e-9, 0, Deg(40)));
        Assert.Equal(CameraParamBinding.ReliefMaxPoseZoom, p.Relief2DCameraZoom);
    }

    [Fact]
    public void Plain_orbit_track_writes_only_the_orbit_triple()
    {
        var p = P(q => { q.Relief2DCameraTargetX = 0.3; q.Relief2DCameraRoll = 0.1; });
        var track = Track(CameraMoveMode.Orbit, (0, new CameraState(1, 0, Deg(45))), (1, new CameraState(0.5, Deg(90), Deg(30))));
        Assert.False(track.UsesPose);
        CameraParamBinding.ApplyTrack(p, FractalType.Mandelbrot, track, 1.0);
        Assert.Equal(2.0, p.Relief2DCameraZoom, 9);
        Assert.Equal(0.3, p.Relief2DCameraTargetX);   // left as the region set it
        Assert.Equal(0.1, p.Relief2DCameraRoll);
        Assert.False(p.CameraAdaptiveDetail);
    }

    [Fact]
    public void Dive_blends_zoom_at_a_constant_rate()
    {
        var p = P();
        var track = Track(CameraMoveMode.Dive,
            (0, new CameraState(1.0, 0, Deg(40)) { TargetX = 0.1 }),
            (2, new CameraState(0.01, 0, Deg(40)) { TargetX = 0.1 }));
        CameraParamBinding.ApplyTrack(p, FractalType.Mandelbrot, track, 1.0);
        // Halfway in time = halfway in log zoom: the geometric mean, ×10.
        Assert.Equal(10.0, p.Relief2DCameraZoom, 6);
        Assert.Equal(0.1, p.Relief2DCameraTargetX, 12);
        Assert.True(p.CameraAdaptiveDetail);
        CameraParamBinding.ApplyTrack(p, FractalType.Mandelbrot, track, 0.5);
        Assert.Equal(Math.Pow(100, 0.25), p.Relief2DCameraZoom, 6);
    }

    [Fact]
    public void Fly_through_passes_through_its_keys()
    {
        var k0 = new CameraState(1.0, Deg(-40), Deg(30));
        var k1 = new CameraState(0.3, Deg(10), Deg(20)) { TargetX = 0.15, TargetZ = -0.05 };
        var k2 = new CameraState(0.5, Deg(60), Deg(50)) { TargetX = -0.1, TargetY = 0.02 };
        var track = Track(CameraMoveMode.FlyThrough, (0, k0), (1, k1), (2, k2));
        foreach (var (t, k) in new[] { (0.0, k0), (1.0, k1), (2.0, k2) })
        {
            var p = P();
            CameraParamBinding.ApplyTrack(p, FractalType.Mandelbrot, track, t);
            var got = CameraParamBinding.ReadRelief(p);
            Assert.Equal(k.Distance, got.Distance, 6);
            Assert.Equal(k.Phi, got.Phi, 6);
            Assert.Equal(0.0, Math.IEEERemainder(k.Theta - got.Theta, 2 * Math.PI), 6);
            Assert.Equal(k.TargetX, got.TargetX, 6);
            Assert.Equal(k.TargetY, got.TargetY, 6);
            Assert.Equal(k.TargetZ, got.TargetZ, 6);
            Assert.True(p.CameraAdaptiveDetail);
        }

        // Between two keys the camera crosses the space between them, not round
        // the orbit: the world positions of the halfway pose lie on the chord.
        var mid = CameraParamBinding.EvaluateRelief(track, 0.5);
        var w0 = CameraGeometry.PositionOf(CameraParamBinding.ReliefToWorld(k0, 50), CameraUpAxis.Y);
        var w1 = CameraGeometry.PositionOf(CameraParamBinding.ReliefToWorld(k1, 50), CameraUpAxis.Y);
        var wm = CameraGeometry.PositionOf(CameraParamBinding.ReliefToWorld(mid, 50), CameraUpAxis.Y);
        Assert.Equal(0.5 * (w0.X + w1.X), wm.X, 6);
        Assert.Equal(0.5 * (w0.Y + w1.Y), wm.Y, 6);
        Assert.Equal(0.5 * (w0.Z + w1.Z), wm.Z, 6);
    }

    [Fact]
    public void World_conversion_is_invertible_and_matches_the_renderer_aim()
    {
        var s = new CameraState(0.4, Deg(35), Deg(25)) { TargetX = 0.1, Roll = 0.2, Fov = 40 };
        var back = CameraParamBinding.ReliefFromWorld(CameraParamBinding.ReliefToWorld(s, 50), 50);
        Assert.Equal(s.Distance, back.Distance, 12);
        Assert.Equal(s.Theta, back.Theta, 12);
        Assert.Equal(s.Phi, back.Phi, 12);
        Assert.Equal(s.TargetX, back.TargetX);

        // The world position's horizontal direction is the renderer's: the camera
        // sits at azimuth θ (x = sin θ, z = cos θ) round the orbit centre.
        var w = CameraGeometry.PositionOf(CameraParamBinding.ReliefToWorld(s, 50), CameraUpAxis.Y);
        var c = Cam(P(p => { p.Relief2DCameraAzimuthDeg = 35; p.Relief2DCameraElevationDeg = 25; p.Relief2DCameraTargetX = 0.1; }));
        double ang = Math.Atan2(w.X - 0.1, w.Z), angR = Math.Atan2(c.CamX - 0.1, c.CamZ);
        Assert.Equal(angR, ang, 9);
    }

    // ── Region, batch and command builder ────────────────────────────────────

    [Fact]
    public void Region_snapshot_carries_the_pose_and_omits_it_at_zero()
    {
        var p = P(q => { q.Relief2DCameraTargetX = 0.2; q.Relief2DCameraTargetY = 0.01; q.Relief2DCameraTargetZ = -0.3; q.Relief2DCameraRoll = 0.4; });
        var snap = Relief3DSettings.Snapshot(p)!;
        var copy = new FractalParameters();
        snap.ApplyTo(copy);
        Assert.Equal((0.2, 0.01, -0.3, 0.4), (copy.Relief2DCameraTargetX, copy.Relief2DCameraTargetY, copy.Relief2DCameraTargetZ, copy.Relief2DCameraRoll));

        string plain = JsonSerializer.Serialize(Relief3DSettings.Snapshot(P())!);
        Assert.DoesNotContain("CameraTarget", plain);
        Assert.DoesNotContain("CameraRoll", plain);
        var round = JsonSerializer.Deserialize<Relief3DSettings>(JsonSerializer.Serialize(snap))!;
        Assert.Equal(0.4, round.CameraRoll);
        Assert.Equal(-0.3, round.CameraTargetZ);

        var clone = p.Clone();
        Assert.Equal(0.2, clone.Relief2DCameraTargetX);
        Assert.Equal(0.4, clone.Relief2DCameraRoll);
    }

    private static readonly string[] View = { "--x", "0", "--y", "0", "--zoom", "1", "--out", "out.png" };

    [Fact]
    public void Batch_flags_parse_and_validate()
    {
        var args = View.Concat(new[] { "--relief-raymarch", "--relief-camera-target", "0.1,0.02,-0.2", "--relief-camera-roll", "30" }).ToArray();
        Assert.True(BatchOptions.TryParse(args, 0, out var o, out var err), err);
        Assert.Equal((0.1, 0.02, -0.2), o.ReliefCameraTarget);
        Assert.Equal(30.0, o.ReliefCameraRoll);
        Assert.True(o.Relief);

        Assert.False(BatchOptions.TryParse(View.Concat(new[] { "--relief-raymarch", "--relief-camera-target", "0.1,0.2" }).ToArray(), 0, out _, out err));
        Assert.Contains("X,Y,Z", err);
        Assert.False(BatchOptions.TryParse(View.Concat(new[] { "--relief-raymarch", "--relief-camera-roll", "400" }).ToArray(), 0, out _, out err));
        Assert.Contains("-360..360", err);
    }

    [Fact]
    public void Command_builder_emits_the_pose_and_it_parses_back()
    {
        var snap = new BatchCommandSnapshot
        {
            Fractal = FractalType.Mandelbrot,
            CenterX = -0.5, CenterY = 0, Zoom = 1,
            ReliefEnabled = true,
            ReliefRaymarch = true,
            ReliefCameraTarget = (0.25, 0.0, -0.125),
            ReliefCameraRoll = Math.PI / 6,
        };
        string cmd = BatchCommandBuilder.Build(snap);
        Assert.Contains("--relief-camera-target 0.25,0,-0.125", cmd);
        var argv = CommandLineSplitter.Split(cmd, CommandShell.PowerShell).Select(a => a == "<OUTPUT.png>" ? "out.png" : a).ToArray();
        int start = Array.IndexOf(argv, "--batch") + 1;
        Assert.True(BatchOptions.TryParse(argv, start, out var o, out var err), err);
        Assert.Equal((0.25, 0.0, -0.125), o.ReliefCameraTarget);
        Assert.Equal(30.0, o.ReliefCameraRoll!.Value, 9);

        // The default pose emits nothing.
        string plain = BatchCommandBuilder.Build(new BatchCommandSnapshot
        {
            Fractal = FractalType.Mandelbrot, CenterX = -0.5, CenterY = 0, Zoom = 1,
            ReliefEnabled = true, ReliefRaymarch = true,
        });
        Assert.DoesNotContain("--relief-camera-target", plain);
        Assert.DoesNotContain("--relief-camera-roll", plain);
    }
}
