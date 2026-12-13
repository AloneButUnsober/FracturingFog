using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using FracturingFog.Abstractions.Animation;
using FracturingFog.FFMath;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.UI.Avalonia.ViewModels;
using LibraryService = FracturingFog.Server.Tests.SceneEditorPickerRefreshTests.LibraryService;

namespace FracturingFog.Server.Tests;

// #2193 — the camera path editor's Zoom path mode: shape presets, timing, the closed
// loop, the morph import, the plane mapping (click → world, drag → exact nudge, wheel
// zoom about the pointer) and the editor VM's flows.
public class ZoomPath2193Tests
{
    private static View2DKey K(double t, string x, string y, double l, double rot = 0)
        => new() { Time = t, CenterX = x, CenterY = y, ZoomLog10 = l, RotationDeg = rot };

    private static View2DTrack T(params View2DKey[] keys)
    {
        var t = new View2DTrack();
        t.Keys.AddRange(keys);
        return t;
    }

    private static ExactCentre C(View2DKey k) { Assert.True(View2DTrack.TryCentre(k, out var c)); return c; }

    // ── Shapes ──────────────────────────────────────────────────────────────

    [Fact]
    public void Straight_and_rotating_shapes_join_start_and_destination()
    {
        var a = K(3, "-0.5", "0", 0, 10);
        var b = K(9, "-0.7436", "0.1318", 8, 99);
        var s = ZoomPathEditing.Straight(a, b, 12);
        Assert.Equal(new[] { 0.0, 12.0 }, s.Keys.Select(k => k.Time));
        Assert.Equal((10.0, 10.0), (s.Keys[0].RotationDeg, s.Keys[1].RotationDeg));   // the start's turn held
        Assert.Equal(("-0.7436", 8.0), (s.Keys[1].CenterX, s.Keys[1].ZoomLog10));
        var r = ZoomPathEditing.ZoomAndRotate(a, b, 12, 2);
        Assert.Equal(10.0 + 720.0, r.Keys[1].RotationDeg);
        Assert.Equal(3.0, a.Time);                                   // inputs untouched
    }

    [Fact]
    public void Zoom_to_minibrot_frames_the_period_3_minibrot()
    {
        // The period-3 minibrot on the real axis: nucleus ≈ -1.7548776662.
        Assert.True(ZoomPathEditing.TryMinibrotKey(K(0, "-1.75", "0", 1), out var key, out int period, out string why), why);
        Assert.Equal(3, period);
        var c = C(key);
        Assert.InRange(c.Re.ToDouble(), -1.80, -1.70);
        Assert.Equal(0.0, c.Im.ToDouble(), 9);
        Assert.True(key.ZoomLog10 > 1.0, $"{key.ZoomLog10}");        // frames the minibrot, deeper than the search view

        Assert.False(ZoomPathEditing.TryMinibrotKey(K(0, "nope", "0", 1), out _, out _, out why));
        Assert.Contains("can't be read", why);
    }

    // ── Timing ──────────────────────────────────────────────────────────────

    [Fact]
    public void Constant_zoom_rate_times_segments_by_their_decades()
    {
        var t = T(K(0, "-0.75", "0.1", 0), K(1, "-0.75", "0.1", 2), K(2, "-0.75", "0.1", 8));
        ZoomPathEditing.Retime(t, CameraPathTiming.ConstantSpeed, 10);
        Assert.Equal(new[] { 0.0, 2.5, 10.0 }, t.Keys.Select(k => Math.Round(k.Time, 12)));
        // One zoom ratio per second throughout: the played log zoom is linear in time.
        Assert.Equal(4.0, t.Evaluate(5).ZoomLog10, 9);

        ZoomPathEditing.Retime(t, CameraPathTiming.EaseInOut, 10);
        Assert.Equal((CameraEase.EaseIn, CameraEase.EaseOut), (t.Keys[0].Ease, t.Keys[1].Ease));

        t.Keys[1].Time = 1;                                           // per key: proportions kept (0, 1, 10 → 0, 2, 20)
        ZoomPathEditing.Retime(t, CameraPathTiming.PerKey, 20);
        Assert.Equal(new[] { 0.0, 2.0, 20.0 }, t.Keys.Select(k => Math.Round(k.Time, 12)));

        // A repeated key still gets time; a pan and a turn cost too.
        Assert.Equal(ZoomPathEditing.MinSegmentCost, ZoomPathEditing.SegmentCost(K(0, "0", "0", 3), K(1, "0", "0", 3)));
        Assert.Equal(1.0, ZoomPathEditing.SegmentCost(K(0, "0", "0", 3), K(1, "0", "0", 3, 360)), 12);
        double pan = ZoomPathEditing.SegmentCost(K(0, "0", "0", 0), K(1, "3.5", "0", 0));   // one screen width
        Assert.Equal(Math.Log10(2), pan, 9);
    }

    [Fact]
    public void Closing_the_loop_repeats_the_first_key()
    {
        var t = T(K(0, "-0.5", "0", 0), K(4, "-0.75", "0.1", 3));
        Assert.False(ZoomPathEditing.IsClosed(t));
        ZoomPathEditing.Close(t, 2);
        Assert.True(ZoomPathEditing.IsClosed(t));
        Assert.Equal(6.0, t.Keys[^1].Time);
        Assert.Equal(t.Keys[0].CenterX, t.Keys[^1].CenterX);
        ZoomPathEditing.Close(t);                                     // already closed: no change
        Assert.Equal(3, t.Keys.Count);
    }

    [Fact]
    public void A_morph_path_imports_at_a_constant_zoom_rate()
    {
        var t = ZoomPathEditing.FromMorphPath(new[] { K(9, "-0.5", "0", 0), K(9, "-0.5", "0", 2), K(9, "-0.5", "0", 4) }, 10);
        Assert.Equal(new[] { 0.0, 5.0, 10.0 }, t.Keys.Select(k => Math.Round(k.Time, 12)));
    }

    // ── Plane mapping ───────────────────────────────────────────────────────

    [Fact]
    public void A_click_maps_to_the_world_point_the_export_draws_there()
    {
        var pose = new View2DPose(C(K(0, "0.25", "0", 0)), 0, 0);
        var mid = ZoomPathEditing.PointAt(pose, 0.5, 0.5, 16.0 / 9);
        Assert.Equal(0.25, mid.Re.ToDouble(), 15);
        var right = ZoomPathEditing.PointAt(pose, 1.0, 0.5, 16.0 / 9);   // half a plane width right
        Assert.Equal(0.25 + 1.75, right.Re.ToDouble(), 12);
        var down = ZoomPathEditing.PointAt(pose, 0.5, 1.0, 16.0 / 9);    // y down = +Im, half the height
        Assert.Equal(1.75 * 9 / 16, down.Im.ToDouble(), 12);

        // A quarter turn clockwise: the frame's right edge shows what was above (−Im),
        // as View2DRotation samples it (ux = c·vx + s·vy, uy = −s·vx + c·vy).
        var turned = new View2DPose(C(K(0, "0.25", "0", 0)), 0, 90);
        var r90 = ZoomPathEditing.PointAt(turned, 1.0, 0.5, 16.0 / 9);
        Assert.Equal(0.25, r90.Re.ToDouble(), 12);
        Assert.Equal(-1.75, r90.Im.ToDouble(), 12);

        // Back to plane offsets (screen widths) from the frame's centre.
        var (x, y) = ZoomPathEditing.Offset(down, pose.Centre, 0);
        Assert.Equal((0.0, 0.5 * 9 / 16), (Math.Round(x, 12), Math.Round(y, 12)));
    }

    [Fact]
    public void A_drag_nudges_the_centre_exactly_and_keeps_deep_digits()
    {
        var k = K(0, "0.25", "0", 0);
        ZoomPathEditing.Nudge(k, 0.1, 0, 0);
        Assert.Equal(0.25 + 0.35, C(k).Re.ToDouble(), 12);

        string deep = "-0.75" + new string('0', 180) + "123456789";
        var d = K(0, deep, "0.1", 190);
        ZoomPathEditing.Nudge(d, 0.5, 0, 190);                       // half a screen at 1e190
        var moved = C(d);
        var was = C(K(0, deep, "0.1", 190));
        var (dx, dy) = ZoomPathEditing.Offset(moved, was, 190);
        Assert.Equal(0.5, dx, 9);
        Assert.Equal(0.0, dy, 12);
    }

    // ── Preview render path ─────────────────────────────────────────────────

    // As HostColorThemeService.RenderView2DPose builds it (the WinExe isn't testable
    // here): OD limbs, the exact centre past log zoom 100, the log zoom past double.
    private static uint[] Preview(View2DPose pose, int w = 48, int h = 27)
    {
        double zoom = FracturingFog.ViewState.ZoomLog.FromLog10(pose.ZoomLog10);
        var quality = FracturingFog.Abstractions.Explore.MinibrotJump.QualityFor(QualityPreset.Standard, zoom);
        var od = pose.Centre.ToDeep();
        var req = new FracturingFog.Imaging.PosterRequest
        {
            Width = w, Height = h,
            CenterX = od.Re.X0, CenterXLo = od.Re.X1, CenterX2 = od.Re.X2, CenterX3 = od.Re.X3,
            CenterX4 = od.Re.X4, CenterX5 = od.Re.X5, CenterX6 = od.Re.X6, CenterX7 = od.Re.X7,
            CenterY = od.Im.X0, CenterYLo = od.Im.X1, CenterY2 = od.Im.X2, CenterY3 = od.Im.X3,
            CenterY4 = od.Im.X4, CenterY5 = od.Im.X5, CenterY6 = od.Im.X6, CenterY7 = od.Im.X7,
            Zoom = zoom,
            CenterExact = pose.ZoomLog10 > View2DPose.ExactCentreZoomLog10 ? pose.Centre : null,
            ZoomLog10 = FracturingFog.ViewState.ZoomLog.BeyondDouble(pose.ZoomLog10) ? pose.ZoomLog10 : double.NaN,
            MaxIterations = quality.ComputeIterationsLog10(pose.ZoomLog10),
            FractalType = FractalType.Mandelbrot,
            ColorMap = ColorPalette.BuiltIns[0],
            Quality = quality,
            FractalParameters = new FractalParameters(),
        };
        var px = FracturingFog.Imaging.PosterRenderer.RenderToPixels(req, System.Threading.CancellationToken.None, out int ow, out int oh);
        Assert.Equal((w, h), (ow, oh));
        return px;
    }

    [Fact]
    public void The_preview_render_path_takes_the_exact_centre_past_od()
    {
        // The dense real Misiurewicz point (see View2DTrack2188Tests) and a point
        // ~8 pixels away at 1e200: one OD value, two different pictures.
        const string M = "-1.54368901269207636157085597180174798652520329765098393524080403783116867392797386648515791457605912546212082922636706018927875646332214101152290921890529272299278169715758295042217008951856341070038520012800028236647726177998690";
        var c1 = C(K(0, M, "0", 200));
        Assert.True(View2DTrack.TryCentre(K(0, M, "0", 200), out var e1));
        var c2 = e1.TranslatePixels(1.0, 0, Math.Pow(10, -200), -200, e1.Precision);   // + 1e-200
        Assert.Equal(c1.ToDeep().Re, c2.ToDeep().Re);
        var a = Preview(new View2DPose(c1, 200, 0));
        var b = Preview(new View2DPose(c2, 200, 0));
        Assert.True(a.Distinct().Count() > 3, "a flat preview at 1e200");
        Assert.NotEqual(a, b);
    }

    // ── Editor VM ───────────────────────────────────────────────────────────

    private static ZoomPathEditorViewModel Vm(View2DTrack? track = null, View2DKey? live = null, FractalType type = FractalType.Mandelbrot,
                                              View2DKey[]? morph = null)
        => new(new ZoomPathEditorContext { Type = type, DurationSeconds = 10, Track = track, LiveKey = live, MorphPath = morph });

    [Fact]
    public void A_fresh_editor_zooms_to_the_live_view_or_three_decades_in()
    {
        var plain = Vm();
        Assert.Equal(2, plain.Effective.Keys.Count);
        Assert.Equal((0.0, 3.0), (plain.Effective.Keys[0].ZoomLog10, plain.Effective.Keys[1].ZoomLog10));
        Assert.Equal(10.0, plain.Effective.Duration);

        var live = Vm(live: K(0, "-0.7436", "0.1318", 6));
        Assert.Equal(("-0.7436", 6.0), (live.Effective.Keys[1].CenterX, live.Effective.Keys[1].ZoomLog10));
        Assert.True(live.HasLiveKey);
        Assert.Equal(live.Samples.Count, 241);
        Assert.False(live.StatusWarn);
    }

    [Fact]
    public async Task Shapes_apply_from_the_first_key_to_the_destination()
    {
        var vm = Vm(T(K(0, "-0.5", "0", 0), K(4, "-1.75", "0", 1)));
        Assert.True(vm.TimingPerKey);                                 // a given track keeps its timing
        await vm.ApplyShapeAsync(ZoomPathShape.ZoomAndRotate);
        Assert.Equal(360.0, vm.Effective.Keys[1].RotationDeg);
        Assert.True(vm.TimingConstant);
        await vm.ApplyShapeAsync(ZoomPathShape.ZoomToMinibrot);
        Assert.False(vm.StatusWarn, vm.Status);
        Assert.Contains("period-3", vm.Status);
        Assert.InRange(C(vm.Effective.Keys[1]).Re.ToDouble(), -1.80, -1.70);

        var julia = Vm(type: FractalType.Julia);
        Assert.False(julia.CanMinibrot);
        await julia.ApplyShapeAsync(ZoomPathShape.ZoomToMinibrot);
        Assert.True(julia.StatusWarn);
    }

    [Fact]
    public void Closed_loop_timing_and_key_edits()
    {
        var vm = Vm(T(K(0, "-0.5", "0", 0), K(5, "-0.75", "0.1", 2), K(10, "-0.75", "0.1", 6)));
        vm.Timing = CameraPathTiming.ConstantSpeed;
        vm.ClosedLoop = true;
        var e = vm.Effective;
        Assert.Equal(4, e.Keys.Count);
        Assert.True(ZoomPathEditing.IsClosed(e));
        Assert.True(vm.IsClosingKey(3));
        Assert.Equal(10.0, e.Duration, 9);
        // The return (6 decades out plus its pan) is timed by its cost like the others.
        Assert.True(e.Keys[3].Time - e.Keys[2].Time > e.Keys[1].Time - e.Keys[0].Time);

        vm.SelectedKey = 3;                                           // the closing key selects the first
        Assert.Equal(0, vm.SelectedKey);
        vm.SelectedKey = 1;
        vm.KeyZoomText = "1e4";
        Assert.Equal(4.0, vm.Effective.Keys[1].ZoomLog10, 9);
        vm.KeyZoomText = "deep";                                      // unreadable: kept, warned
        Assert.True(vm.StatusWarn);
        Assert.Equal(4.0, vm.Effective.Keys[1].ZoomLog10, 9);
        vm.KeyRotationDeg = 45;
        Assert.Equal(45.0, vm.Effective.Keys[1].RotationDeg);
        vm.KeyCenterX = "-0.7436438870371587047521915";
        Assert.Equal("-0.7436438870371587047521915", vm.Effective.Keys[1].CenterX);

        vm.MoveKeyTime(1, 2.0);
        Assert.True(vm.TimingPerKey);
        Assert.Equal(2.0, vm.Effective.Keys[1].Time, 9);
        vm.SetKeyZoom(2, 7.5);
        Assert.Equal(7.5, vm.Effective.Keys[2].ZoomLog10);

        vm.DeleteKeyCommand.Execute().Subscribe();                    // key 1 selected
        Assert.Equal(2, vm.KeyCount);
        vm.SelectedKey = 0;
        vm.DeleteKeyCommand.Execute().Subscribe();                    // keeps two
        Assert.Equal(2, vm.KeyCount);
        Assert.True(vm.StatusWarn);

        vm.Playhead = 3;
        vm.AddKeyAtPlayheadCommand.Execute().Subscribe();
        Assert.Equal(3, vm.KeyCount);
        Assert.Equal(1, vm.SelectedKey);

        vm.ApplyCommand.Execute().Subscribe();
        Assert.NotNull(vm.Result);
        Assert.True(ZoomPathEditing.IsClosed(vm.Result!));
    }

    [Fact]
    public void Aim_add_import_and_overview_zoom()
    {
        var vm = Vm(morph: new[] { K(0, "-0.5", "0", 0), K(0, "-0.75", "0.1", 2), K(0, "-0.7436", "0.1318", 5) });
        // Aim the last key at the right edge of the camera view at the playhead (t = 0: the start view).
        vm.Playhead = 0;
        Assert.True(vm.AimAt(1.0, 0.5));
        Assert.Equal(-0.5 + 1.75, C(vm.Effective.Keys[^1]).Re.ToDouble(), 9);

        int n = vm.KeyCount;
        vm.AddKeyAt(0.1, 0);                                          // a new last key there, ten times closer
        Assert.Equal(n + 1, vm.KeyCount);
        Assert.Equal(vm.Effective.Keys[^2].ZoomLog10 + 1, vm.Effective.Keys[^1].ZoomLog10, 9);
        var ov = vm.OverviewPose;
        var (ax, _) = ZoomPathEditing.Offset(C(vm.Effective.Keys[^1]), ov.Centre, ov.ZoomLog10);
        Assert.Equal(0.1, ax, 9);

        // The wheel keeps the plane point under the pointer.
        var p = ZoomPathEditing.PointAt(ov, 0.5 + 0.2, 0.5 + 0.1 * ZoomPathEditorViewModel.ViewAspect, ZoomPathEditorViewModel.ViewAspect);
        vm.ZoomOverview(0.5, 0.2, 0.1);
        var (px, py) = ZoomPathEditing.Offset(p, vm.OverviewPose.Centre, vm.OverviewPose.ZoomLog10);
        Assert.Equal((0.2, 0.1), (Math.Round(px, 9), Math.Round(py, 9)));
        Assert.Equal(ov.ZoomLog10 + 0.5, vm.OverviewPose.ZoomLog10, 12);

        Assert.True(vm.HasMorphPath);
        vm.ImportMorphPathCommand.Execute().Subscribe();
        Assert.Equal(3, vm.KeyCount);
        Assert.Equal(new[] { 0.0, 2.0, 5.0 }, vm.Effective.Keys.Select(k => k.ZoomLog10));
        Assert.Contains("2 layers", vm.Status);

        vm.DurationSeconds = 20;                                      // constant rate: retimed over the new length
        Assert.Equal(20.0, vm.Effective.Duration, 9);
        var ks = vm.Effective.Keys;
        double c0 = ZoomPathEditing.SegmentCost(ks[0], ks[1]), c1 = ZoomPathEditing.SegmentCost(ks[1], ks[2]);
        Assert.Equal(20.0 * c0 / (c0 + c1), ks[1].Time, 9);
    }

    [Fact]
    public void Scene_editor_hands_the_shot_to_the_editor_and_takes_the_result()
    {
        var (svc, _) = LibraryService.Create();
        var vm = new SceneEditorViewModel(svc);
        var row = vm.Shots.Single();
        row.FractalType = FractalType.Mandelbrot;
        row.DurationSeconds = 8;
        vm.CaptureLiveView2D = type => type == FractalType.Mandelbrot ? K(0, "-0.75", "0.1", 4) : null;
        vm.MorphPathKeys = () => new[] { K(0, "-0.5", "0", 0), K(0, "-0.75", "0.1", 2) };

        var ctx = vm.ZoomPathEditorContextFor(row);
        Assert.Equal((FractalType.Mandelbrot, 8.0), (ctx.Type, ctx.DurationSeconds));
        Assert.Null(ctx.Track);
        Assert.Equal(4.0, ctx.LiveKey!.ZoomLog10);
        Assert.Equal(2, ctx.MorphPath!.Count);

        var editor = new ZoomPathEditorViewModel(ctx);
        editor.Interpolation = CameraInterpolation.CatmullRom;
        editor.ApplyCommand.Execute().Subscribe();
        row.ReplaceView2DTrack(editor.Result!);
        Assert.Equal(2, row.Camera2DKeys.Count);
        Assert.Equal(CameraInterpolation.CatmullRom, row.Camera2DInterpolation);
        var saved = vm.BuildData().Shots[0].Camera2D!;
        Assert.Equal(4.0, saved.Keys[1].ZoomLog10);
        Assert.Equal(8.0, saved.Keys[1].Time, 9);
        Assert.NotNull(vm.ZoomPathEditorContextFor(row).Track);      // reopening hands the keys back
    }
}
