using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using Xunit;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Export;
using FracturingFog.FFMath;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.ViewState;
using FracturingFog.UI.Avalonia.ViewModels;
using LibraryService = FracturingFog.Server.Tests.SceneEditorPickerRefreshTests.LibraryService;

namespace FracturingFog.Server.Tests;

// #2188 (#2077 slice 3) — the 2D camera track. The blend is checked against its
// defining invariant (the screen point both keys share stays put), at a shallow and a
// 300-decade dive, plus exact keys, rotation, pan, the live view write, the scene JSON
// and the offline scene renderer (the --batch scene path).
public class View2DTrack2188Tests
{
    private static View2DKey K(double t, string x, string y, double l, double rot = 0)
        => new() { Time = t, CenterX = x, CenterY = y, ZoomLog10 = l, RotationDeg = rot };

    private static View2DTrack T(params View2DKey[] keys)
    {
        var t = new View2DTrack();
        t.Keys.AddRange(keys);
        return t;
    }

    private static (double Re, double Im) D(ExactCentre c) => (c.Re.ToDouble(), c.Im.ToDouble());

    // (a − b) · 10^lg as doubles, exactly enough for the check.
    private static (double Re, double Im) Scaled(ExactCentre a, ExactCentre b, double lg)
    {
        int prec = Math.Max(a.Precision, b.Precision);
        var re = BigFloat.Sub(a.Re, b.Re, prec);
        var im = BigFloat.Sub(a.Im, b.Im, prec);
        double l2 = lg * 3.3219280948873622, k = Math.Floor(l2), m = Math.Pow(2, l2 - k);
        return (re.ScaleB((long)k).ToDouble() * m, im.ScaleB((long)k).ToDouble() * m);
    }

    // a = 10^-L · e^(-iθ): world = centre + a·u for screen u (x right, y down → Re, Im).
    private static (double Re, double Im) A(double l, double rotDeg)
    {
        double s = Math.Pow(10, -l), th = -rotDeg * Math.PI / 180;
        return (s * Math.Cos(th), s * Math.Sin(th));
    }

    private static (double Re, double Im) Mul((double Re, double Im) a, (double Re, double Im) b)
        => (a.Re * b.Re - a.Im * b.Im, a.Re * b.Im + a.Im * b.Re);

    private static (double Re, double Im) Div((double Re, double Im) a, (double Re, double Im) b)
    {
        double d = b.Re * b.Re + b.Im * b.Im;
        return ((a.Re * b.Re + a.Im * b.Im) / d, (a.Im * b.Re - a.Re * b.Im) / d);
    }

    [Fact]
    public void Keys_are_hit_exactly_and_zoom_moves_at_a_constant_rate()
    {
        var t = T(K(0, "-0.75", "0.1", 0), K(2, "-0.7436438870371587", "0.1318259042053120", 6));
        var p0 = t.Evaluate(0);
        Assert.True(View2DTrack.TryCentre(t.Keys[0], out var c0));
        Assert.True(BigFloat.Sub(p0.Centre.Re, c0.Re, 200).IsZero && BigFloat.Sub(p0.Centre.Im, c0.Im, 200).IsZero);
        var p1 = t.Evaluate(2);
        Assert.True(View2DTrack.TryCentre(t.Keys[1], out var c1));
        Assert.True(BigFloat.Sub(p1.Centre.Re, c1.Re, 200).IsZero && BigFloat.Sub(p1.Centre.Im, c1.Im, 200).IsZero);
        Assert.Equal(3.0, t.Evaluate(1).ZoomLog10, 12);      // halfway in time = halfway in log zoom
        Assert.Equal(1.5, t.Evaluate(0.5).ZoomLog10, 12);
        Assert.Equal(6.0, t.Evaluate(99).ZoomLog10);           // held past the end
    }

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(0.0, 90.0)]
    [InlineData(30.0, -45.0)]
    public void The_shared_screen_point_stays_put(double rot0, double rot1)
    {
        var k0 = K(0, "-0.75", "0.1", 0, rot0);
        var k1 = K(1, "-0.74", "0.13", 2, rot1);
        var t = T(k0, k1);
        View2DTrack.TryCentre(k0, out var c0);
        View2DTrack.TryCentre(k1, out var c1);
        var delta = (c1.Re.ToDouble() - c0.Re.ToDouble(), c1.Im.ToDouble() - c0.Im.ToDouble());
        var a0 = A(0, rot0); var a1 = A(2, rot1);
        var u = Div(delta, (a0.Re - a1.Re, a0.Im - a1.Im));     // the fixed screen point

        foreach (double time in new[] { 0.2, 0.5, 0.8 })
        {
            var p = t.Evaluate(time);
            // (c(t) − c1) = (a1 − a(t))·U, i.e. c(t) + a(t)·U = c1 + a1·U for every t.
            var at = A(p.ZoomLog10, p.RotationDeg);
            var lhs = Div((p.Centre.Re.ToDouble() - c1.Re.ToDouble(), p.Centre.Im.ToDouble() - c1.Im.ToDouble()), at);
            var rhs = Mul(Div((a1.Re - at.Re, a1.Im - at.Im), at), u);
            Assert.Equal(rhs.Re, lhs.Re, 9);
            Assert.Equal(rhs.Im, lhs.Im, 9);
            Assert.Equal(rot0 + (rot1 - rot0) * time, p.RotationDeg, 12);
        }
    }

    [Fact]
    public void A_300_decade_dive_keeps_the_fixed_point_at_every_depth()
    {
        // The deep key: 0.01 across from c0 plus a 1e-299-sized step, written out in full
        // (≈310 digits), at zoom 1e300.
        string deepX = "-0.74" + new string('0', 296) + "123456789";
        string deepY = "0.1" + new string('0', 298) + "987654321";
        var k0 = K(0, "-0.75", "0.1", 0);
        var k1 = K(1, deepX, deepY, 300);
        var t = T(k0, k1);
        // Both keys read at the deep key's precision: "0.1" is exactly the 0.1 the deep
        // key's text starts with (a shallow binary 0.1 would differ by ~1e-21).
        View2DTrack.TryCentre(k1, out var c1);
        View2DTrack.TryCentre(k0, out var c0, c1.Precision);
        // U = (c1 − c0)/(a0 − a1), a0 = 1, a1 = 1e-300: the fixed screen point, ≈ (0.01, 1e-299).
        var delta = Scaled(c1, c0, 0);
        double den = 1 - 1e-300;
        var u = (delta.Re / den, delta.Im / den);
        foreach (double time in new[] { 0.25, 0.5, 0.9, 0.99, 0.999 })
        {
            var p = t.Evaluate(time);
            Assert.Equal(300 * time, p.ZoomLog10, 9);
            // In units of the current view: (c(t) − c1)·10^L(t) = (10^(L(t)−300) − 1)·U.
            // Exact BigFloat difference against a double U: needs ~L(t)+10 good digits.
            var off = Scaled(p.Centre, c1, p.ZoomLog10);
            double f = Math.Pow(10, p.ZoomLog10 - 300) - 1;
            // Error in screen units, against |f·U| (a component 297 decades below the
            // other is below any screen precision).
            double er = off.Re - f * u.Item1, ei = off.Im - f * u.Item2;
            double scale = Math.Abs(f) * Math.Sqrt(u.Item1 * u.Item1 + u.Item2 * u.Item2);
            Assert.True(Math.Sqrt(er * er + ei * ei) <= 1e-9 * scale, $"t={time}: error {er:R}, {ei:R} vs {scale:R}");
        }
        var end = t.Evaluate(1);
        Assert.True(BigFloat.Sub(end.Centre.Re, c1.Re, 1200).IsZero);
        Assert.True(BigFloat.Sub(end.Centre.Im, c1.Im, 1200).IsZero);
        Assert.True(end.NeedsExactCentre);
    }

    [Fact]
    public void Pure_rotation_and_pure_pan()
    {
        var turn = T(K(0, "0.25", "0", 1, 0), K(1, "0.25", "0", 1, 90)).Evaluate(0.5);
        Assert.Equal(0.25, D(turn.Centre).Re, 15);
        Assert.Equal(0.0, D(turn.Centre).Im, 15);
        Assert.Equal(45.0, turn.RotationDeg, 12);

        var pan = T(K(0, "0", "0", 2), K(1, "1", "-0.5", 2)).Evaluate(0.25);
        Assert.Equal(0.25, D(pan.Centre).Re, 12);
        Assert.Equal(-0.125, D(pan.Centre).Im, 12);
    }

    [Fact]
    public void Catmull_rom_on_evenly_spaced_log_zoom_stays_linear()
    {
        var t = T(K(0, "0", "0", 0), K(1, "0", "0", 1), K(2, "0", "0", 2));
        t.Interpolation = CameraInterpolation.CatmullRom;
        Assert.Equal(0.5, t.Evaluate(0.5).ZoomLog10, 12);
        Assert.Equal(1.25, t.Evaluate(1.25).ZoomLog10, 12);
    }

    [Fact]
    public void Unreadable_centre_is_reported()
    {
        var t = T(K(0, "minus one", "0", 0), K(1, "0", "0", 1));
        Assert.False(View2DTrack.TryCentre(t.Keys[0], out _));
        Assert.Throws<FormatException>(() => t.Evaluate(0.5));
    }

    [Fact]
    public void Pose_writes_the_view_at_every_depth()
    {
        var v = new FractalViewState();
        View2DTrack.TryCentre(K(0, "-1.25", "0.0625", 50), out var c);
        new View2DPose(c, 50, 0).ApplyTo(v);
        Assert.Equal(-1.25, v.CenterX);
        Assert.Equal(1e50, v.Zoom, 1e36);
        Assert.Null(v.CenterExact);                            // OD holds it

        string deep = "-1.25" + new string('0', 140) + "7";
        View2DTrack.TryCentre(K(0, deep, "0.0625", 150), out var cd);
        new View2DPose(cd, 150, 0).ApplyTo(v);
        Assert.NotNull(v.CenterExact);
        Assert.True(BigFloat.Sub(v.CenterExact!.Value.Re, cd.Re, 700).IsZero);

        new View2DPose(cd, 400, 0).ApplyTo(v);
        Assert.True(v.ZoomBeyondDouble);
        Assert.Equal(400, v.ZoomLog10, 9);
    }

    [Fact]
    public void Key_from_view_round_trips_the_live_centre()
    {
        var v = new FractalViewState { CenterX = -0.7436438870371587, CenterY = 0.1318259042053120 };
        v.SetZoomLog10(12);
        var key = View2DTrack.KeyFromView(v, 3.0, 15);
        Assert.Equal(3.0, key.Time);
        Assert.Equal(12, key.ZoomLog10, 12);
        Assert.Equal(15, key.RotationDeg);
        Assert.True(View2DTrack.TryCentre(key, out var c));
        Assert.Equal(v.CenterX, c.Re.ToDouble());
        Assert.Equal(v.CenterY, c.Im.ToDouble());
    }

    // ── Scene JSON ───────────────────────────────────────────────────────────

    private static SceneData Scene(View2DTrack? track) => new()
    {
        Name = "FF-2188-" + Guid.NewGuid().ToString("N"),
        Shots = { new SceneShot { Name = "s", FractalType = FractalType.Mandelbrot, DurationSeconds = 0.1, Transition = SceneTransitionKind.Cut, Camera2D = track } },
    };

    [Fact]
    public void Scene_json_omits_an_unused_track_and_round_trips_a_used_one()
    {
        var opts = SceneLibrary.BuildJsonOptions();
        string plain = JsonSerializer.Serialize(Scene(null), opts);
        Assert.DoesNotContain("Camera2D", plain);

        var track = T(K(0, "-0.75", "0.1", 0, 0), K(1, "-0.7436438870371587", "0.131825904205312", 9.5, 30));
        track.Keys[0].Ease = CameraEase.EaseInOut;
        track.Interpolation = CameraInterpolation.CatmullRom;
        var back = JsonSerializer.Deserialize<SceneData>(JsonSerializer.Serialize(Scene(track), opts), opts)!;
        var t2 = back.Shots[0].Camera2D!;
        Assert.Equal(CameraInterpolation.CatmullRom, t2.Interpolation);
        Assert.Equal(2, t2.Keys.Count);
        Assert.Equal("-0.7436438870371587", t2.Keys[1].CenterX);
        Assert.Equal(9.5, t2.Keys[1].ZoomLog10);
        Assert.Equal(30, t2.Keys[1].RotationDeg);
        Assert.Equal(CameraEase.EaseInOut, t2.Keys[0].Ease);
    }

    // ── Scene editor ────────────────────────────────────────────────────────

    [Fact]
    public void Scene_editor_edits_captures_and_saves_a_2d_track()
    {
        var (svc, _) = LibraryService.Create();
        var vm = new SceneEditorViewModel(svc);
        var row = vm.Shots.Single();
        row.FractalType = FractalType.Mandelbrot;
        Assert.True(row.Supports2DCamera);
        Assert.False(row.Supports3DCamera);
        Assert.Null(vm.BuildData().Shots[0].Camera2D);         // no keys: nothing saved

        // Capture needs the live view on the shot's type.
        vm.CaptureLiveView2D = type => type == FractalType.Mandelbrot ? K(0, "-0.75", "0.1", 2) : null;
        row.CaptureView2DKeyCommand.Execute().Subscribe();
        row.AddView2DKeyCommand.Execute().Subscribe();         // the last again, 1 s on, 10× closer
        Assert.Equal(2, row.Camera2DKeys.Count);
        Assert.Equal((1.0, 3.0), (row.Camera2DKeys[1].Time, row.Camera2DKeys[1].ToKey().ZoomLog10));
        row.Camera2DKeys[1].ZoomText = "1e500";
        row.Camera2DKeys[1].RotationDeg = 45;
        Assert.True(row.Camera2DKeys[1].IsValid);
        row.Camera2DKeys[1].CenterX = "nope";
        Assert.False(row.Camera2DKeys[1].IsValid);
        row.Camera2DKeys[1].CenterX = "-0.7436438870371587047521915";
        row.Camera2DInterpolation = CameraInterpolation.CatmullRom;
        Assert.Contains("2 2D keys", vm.CameraSummary);

        var saved = vm.BuildData().Shots[0].Camera2D!;
        Assert.Equal(CameraInterpolation.CatmullRom, saved.Interpolation);
        Assert.Equal(500, saved.Keys[1].ZoomLog10, 9);
        Assert.Equal(45, saved.Keys[1].RotationDeg);
        Assert.Equal("-0.7436438870371587047521915", saved.Keys[1].CenterX);

        // Load it back into a fresh row; a 3D type drops the 2D track on save.
        var shot = vm.BuildData().Shots[0];
        row.Populate(shot);
        Assert.Equal(2, row.Camera2DKeys.Count);
        Assert.Equal(CameraInterpolation.CatmullRom, row.Camera2DInterpolation);
        row.FractalType = FractalType.Mandelbulb;
        Assert.False(row.Supports2DCamera);
        Assert.Null(vm.BuildData().Shots[0].Camera2D);

        row.Camera2DKeys[0].RemoveCommand.Execute().Subscribe();
        Assert.Single(row.Camera2DKeys);
    }

    [Fact]
    public void Live_animator_plays_the_track_on_the_view()
    {
        var v = new FractalViewState { FractalType = FractalType.Mandelbrot };
        var a = new View2DTrackAnimator(T(K(0, "-0.75", "0.1", 0), K(2, "-0.75", "0.1", 4)), v);
        a.Tick(1.0);
        Assert.Equal(100, v.Zoom, 1e-9);
        Assert.Equal(-0.75, v.CenterX, 15);
        var bad = new View2DTrackAnimator(T(K(0, "x", "0.1", 0), K(2, "-0.75", "0.1", 4)), v);
        bad.Tick(1.0);                                     // unreadable: switches itself off
        Assert.False(bad.IsEnabled);
        Assert.Equal(100, v.Zoom, 1e-9);
    }

    // ── Offline scene renderer (the --batch --scene path) ────────────────────

    private const int W = 32, H = 24;

    private static uint[] FirstFrame(SceneData scene)
    {
        string outDir = Path.Combine(Path.GetTempPath(), "FracturingFog", "2188-scene", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outDir);
        try
        {
            var r = SceneVideoRenderer.Render(scene, new SceneVideoOptions
            {
                Width = W, Height = H, OutputPath = outDir, PreviewFirstFrame = true,
                Settings = new SceneRenderSettings { Fps = 10, MotionBlurSubframes = 1 },
            }, null, CancellationToken.None);
            Assert.True(r.PreviewPixels != null, r.Message);
            return r.PreviewPixels!;
        }
        finally
        {
            try { Directory.Delete(outDir, recursive: true); } catch { /* best effort */ }
        }
    }

    [Fact]
    public void A_track_at_the_shot_view_renders_the_shot_unchanged()
    {
        var plain = FirstFrame(Scene(null));
        var held = FirstFrame(Scene(T(K(0, "0", "0", 0))));    // a region-free shot: centre 0, zoom 1
        Assert.Equal(plain, held);
        var moved = FirstFrame(Scene(T(K(0, "-0.75", "0.1", 1.5))));
        Assert.NotEqual(plain, moved);
    }

    [Fact]
    public void A_key_past_the_od_centre_renders_through_the_exact_centre()
    {
        // The real Misiurewicz point c^3 + 2c^2 + 2c + 2 = 0 (z3 = -z2 is then a fixed
        // point), to 220 digits: on the boundary, so 1e200 still shows structure, and its
        // digits are dense, so the ~127-digit OD centre can't hold it. A second centre
        // ~8 pixels away (+1e-200, pixel ≈ 1.2e-201) rounds to the same OD value; only the
        // exact centre the shot hands the renderer past log zoom 100 tells them apart.
        const string M = "-1.54368901269207636157085597180174798652520329765098393524080403783116867392797386648515791457605912546212082922636706018927875646332214101152290921890529272299278169715758295042217008951856341070038520012800028236647726177998690";
        const string x2 = "-1.54368901269207636157085597180174798652520329765098393524080403783116867392797386648515791457605912546212082922636706018927875646332214101152290921890529272299278169715758295042217008951856341070038519012800028236647726177998690";   // M + 1e-200
        View2DTrack.TryCentre(K(0, M, "0", 200), out var e1);
        View2DTrack.TryCentre(K(0, x2, "0", 200), out var e2);
        Assert.Equal(e1.ToDeep().Re, e2.ToDeep().Re);           // the OD centre can't tell them apart
        var a = FirstFrame(Scene(T(K(0, M, "0", 200))));
        var b = FirstFrame(Scene(T(K(0, x2, "0", 200))));
        Assert.True(a.Distinct().Count() > 3, "a flat frame at 1e200");
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void A_half_turn_renders_the_picture_upside_down()
    {
        var up = FirstFrame(Scene(T(K(0, "-0.75", "0.1", 0.6, 0))));
        var down = FirstFrame(Scene(T(K(0, "-0.75", "0.1", 0.6, 180))));
        int close = 0;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                if (MaxDiff(up[y * W + x], down[(H - 1 - y) * W + (W - 1 - x)]) <= 3) close++;
        Assert.True(close >= W * H * 0.97, $"{close} of {W * H}");
        Assert.NotEqual(up, down);
    }

    [Fact]
    public void The_scene_json_renders_the_same_frame()
    {
        var scene = Scene(T(K(0, "-0.75", "0.1", 1.0, 20), K(1, "-0.745", "0.11", 2.0, 40)));
        var opts = SceneLibrary.BuildJsonOptions();
        var back = JsonSerializer.Deserialize<SceneData>(JsonSerializer.Serialize(scene, opts), opts)!;
        Assert.Equal(FirstFrame(scene), FirstFrame(back));
        Assert.False(SceneRenderPlan.Build(back, new SceneRenderSettings { Fps = 10 }).IsEmpty);
    }

    [Fact]
    public void Resample_turns_exactly_on_quarter_turns_and_crops_at_zero()
    {
        int w = 6, h = 4, d = View2DRotation.CanvasSize(w, h);
        Assert.Equal(0, (d - w) & 1);
        Assert.True(d * d >= w * w + h * h);
        var canvas = new uint[d * d];
        for (int i = 0; i < canvas.Length; i++) canvas[i] = 0xFF000000u | (uint)i;
        int ox = (d - w) / 2, oy = (d - h) / 2;
        var none = View2DRotation.Resample(canvas, d, w, h, 0);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                Assert.Equal(canvas[(y + oy) * d + x + ox], none[y * w + x]);
        // A quarter turn clockwise: the output's top row shows the canvas's left column.
        var quarter = View2DRotation.Resample(canvas, d, w, h, 90);
        double half = d * 0.5 - 0.5;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double vx = x + 0.5 - w * 0.5, vy = y + 0.5 - h * 0.5;
                int ux = (int)Math.Round(vy + half), uy = (int)Math.Round(-vx + half);
                Assert.Equal(canvas[uy * d + ux], quarter[y * w + x]);
            }
        Assert.Equal(Math.Log10(6.0 / d), View2DRotation.CanvasZoomLog10(w, h, d), 15);
    }

    private static int MaxDiff(uint a, uint b)
    {
        int m = 0;
        for (int s = 0; s < 24; s += 8) m = Math.Max(m, Math.Abs((int)((a >> s) & 0xFF) - (int)((b >> s) & 0xFF)));
        return m;
    }
}
