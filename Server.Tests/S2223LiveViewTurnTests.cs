// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2223 — live view rotation for the 2D camera track: the turn applies to flat 2D views
// only; input (ViewCamera) lands on what the turned picture shows (checked against the
// canvas + resample the host and the export render, not against the camera's own maths);
// pan and wheel zoom keep the point under the pointer; the track's pose and Capture view as
// key carry the turn; --view-turn parses, validates and round-trips through the Command
// builder; a turned still is the level still turned; and the live host renders the turned
// frame at the window size.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2223LiveViewTurnTests
{
    // ── When a turn applies ──────────────────────────────────────────────────

    [Fact]
    public void Turn_applies_to_flat_2d_views_only()
    {
        var v = new FractalViewState { FractalType = FractalType.Mandelbrot, ViewRotationDeg = 30 };
        Assert.True(ViewTurn.Applies(v));
        Assert.Equal(30, ViewTurn.Degrees(v));

        v.ViewRotationDeg = 720;                                   // whole turns: level
        Assert.False(ViewTurn.Applies(v));
        Assert.Equal(0, ViewTurn.Degrees(v));

        v.ViewRotationDeg = 30;
        v.FractalParameters.Relief2DEnabled = true;                // Relief 3D has its own camera
        Assert.False(ViewTurn.Applies(v));
        v.FractalParameters.Relief2DEnabled = false;

        v.FractalType = FractalType.Mandelbulb;                    // 3D too
        Assert.False(ViewTurn.Applies(v));
        Assert.Equal(0, ViewTurn.Degrees(v));
    }

    [Theory]
    [InlineData(190, -170)]
    [InlineData(-180, 180)]
    [InlineData(540, 180)]
    [InlineData(-30, -30)]
    [InlineData(400, 40)]
    public void Fold_keeps_the_turn_in_one_revolution(double deg, double folded)
        => Assert.Equal(folded, ViewTurn.Fold(deg), 12);

    [Fact]
    public void Reset_and_type_snap_level_the_view()
    {
        var v = new FractalViewState { ViewRotationDeg = 25 };
        v.ResetView();
        Assert.Equal(0, v.ViewRotationDeg);
        v.ViewRotationDeg = 25;
        v.SnapToFractalDefault(FractalType.BurningShip);
        Assert.Equal(0, v.ViewRotationDeg);
    }

    // ── Input lands on what the turned picture shows ─────────────────────────

    // The host (and the export) render a turned w×h frame as a side² canvas at the same
    // pixel size, then View2DRotation.Resample turns it into the frame. Mark every canvas
    // pixel with its own index, resample, and read back which canvas pixel each frame
    // pixel shows; that canvas pixel's centre is a plain grid point of the canvas. The
    // camera's world point under the frame pixel's centre must be that grid point. Quarter
    // turns sample pixel centres exactly (parity-matched canvas), so the read-back is exact.
    [Theory]
    [InlineData(64, 36, 90)]
    [InlineData(64, 36, 180)]
    [InlineData(64, 36, 270)]
    [InlineData(64, 36, -90)]
    [InlineData(38, 52, 90)]   // portrait
    [InlineData(37, 53, 270)]  // odd sides (a quarter turn is exact when both sides share parity)
    public void Camera_shows_the_point_the_turned_canvas_shows(int w, int h, double turn)
    {
        var v = new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.75, CenterY = 0.1, Zoom = 3.0, ViewRotationDeg = turn };
        var cam = new ViewCamera(v);
        int d = View2DRotation.CanvasSize(w, h);
        double zoomCanvas = v.Zoom * Math.Pow(10, View2DRotation.CanvasZoomLog10(w, h, d));
        double pitch = ViewCamera.PixelPitch(d, d, zoomCanvas);
        Assert.Equal(cam.Scale(w, h), pitch, 15);                  // same pixel size

        var canvas = new uint[d * d];
        for (int i = 0; i < canvas.Length; i++) canvas[i] = (uint)i;
        var frame = View2DRotation.Resample(canvas, d, w, h, turn);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int idx = (int)frame[y * w + x];
                int cx = idx % d, cy = idx / d;
                double wantRe = v.CenterX + (cx + 0.5 - d * 0.5) * pitch;
                double wantIm = v.CenterY + (cy + 0.5 - d * 0.5) * pitch;
                var got = cam.WorldFromScreen(x + 0.5, y + 0.5, w, h);
                Assert.Equal(wantRe, got.Re.X0, 12);
                Assert.Equal(wantIm, got.Im.X0, 12);
            }
    }

    [Fact]
    public void A_quarter_turn_clockwise_shows_the_top_on_the_right()
    {
        // Picture turned 90° clockwise: what sat above the centre is now to its right.
        var v = new FractalViewState { CenterX = 0, CenterY = 0, Zoom = 1, ViewRotationDeg = 90 };
        var cam = new ViewCamera(v);
        var right = cam.WorldFromScreen(150, 50, 100, 100);       // 100 px right of centre
        double s = cam.Scale(100, 100);
        Assert.Equal(0, right.Re.X0, 12);
        Assert.Equal(-100 * s, right.Im.X0, 12);                  // screen up = −Im (y down → Im)
    }

    [Theory]
    [InlineData(0)]
    [InlineData(37)]
    [InlineData(-120)]
    public void Wheel_zoom_and_drag_keep_the_point_under_the_pointer(double turn)
    {
        const int W = 800, H = 450;
        var v = new FractalViewState { CenterX = -0.74, CenterY = 0.12, Zoom = 50, ViewRotationDeg = turn };
        var cam = new ViewCamera(v);

        var before = cam.WorldFromScreen(610, 120, W, H);
        cam.ZoomAboutScreen(610, 120, 2.5, W, H, 1e-3, 1e300);
        var after = cam.WorldFromScreen(610, 120, W, H);
        double s = cam.Scale(W, H);
        Assert.True(Math.Abs(after.Re.X0 - before.Re.X0) < 1e-9 * s * W, $"Re moved {after.Re.X0 - before.Re.X0}");
        Assert.True(Math.Abs(after.Im.X0 - before.Im.X0) < 1e-9 * s * W, $"Im moved {after.Im.X0 - before.Im.X0}");

        // Drag the picture by (dx, dy): the point that was under the pointer follows it.
        var grabbed = cam.WorldFromScreen(300, 200, W, H);
        cam.TranslateByPixels(-45, 30, W, H);                      // content moves +45, -30 on screen
        var moved = cam.WorldFromScreen(345, 170, W, H);
        Assert.True(Math.Abs(moved.Re.X0 - grabbed.Re.X0) < 1e-9 * s * W);
        Assert.True(Math.Abs(moved.Im.X0 - grabbed.Im.X0) < 1e-9 * s * W);
    }

    [Fact]
    public void A_turn_that_does_not_apply_leaves_input_level()
    {
        var level = new FractalViewState { FractalType = FractalType.Mandelbrot, Zoom = 2 };
        var relief = new FractalViewState { FractalType = FractalType.Mandelbrot, Zoom = 2, ViewRotationDeg = 45 };
        relief.FractalParameters.Relief2DEnabled = true;
        var a = new ViewCamera(level).WorldFromScreen(10, 20, 100, 80);
        var b = new ViewCamera(relief).WorldFromScreen(10, 20, 100, 80);
        Assert.Equal(a.Re.X0, b.Re.X0);
        Assert.Equal(a.Im.X0, b.Im.X0);
    }

    // ── The track's pose and Capture view as key ─────────────────────────────

    [Fact]
    public void Pose_turns_the_view_and_capture_records_the_turn()
    {
        var v = new FractalViewState();
        Assert.True(View2DTrack.TryCentre(new View2DKey { CenterX = "-0.75", CenterY = "0.1", ZoomLog10 = 1 }, out var c));
        new View2DPose(c, 1, 400).ApplyTo(v);
        Assert.Equal(400, v.ViewRotationDeg);                      // kept as written
        Assert.Equal(40, ViewTurn.Degrees(v));                     // folded for the screen

        var key = View2DTrack.KeyFromView(v, 2.0);
        Assert.Equal(400, key.RotationDeg);                        // a spin past one turn survives capture
        Assert.Equal(15, View2DTrack.KeyFromView(v, 2.0, 15).RotationDeg);

        new View2DPose(c, 1, 0).ApplyTo(v);
        Assert.Equal(0, v.ViewRotationDeg);
    }

    [Fact]
    public void Live_animator_turns_the_view_through_a_segment()
    {
        var track = new View2DTrack();
        track.Keys.Add(new View2DKey { Time = 0, CenterX = "-0.75", CenterY = "0.1", ZoomLog10 = 0.5, RotationDeg = 0 });
        track.Keys.Add(new View2DKey { Time = 2, CenterX = "-0.75", CenterY = "0.1", ZoomLog10 = 0.5, RotationDeg = 90 });
        var v = new FractalViewState();
        var anim = new View2DTrackAnimator(track, v) { Loop = false };
        anim.Tick(1.0);
        Assert.Equal(45, v.ViewRotationDeg, 9);
        Assert.Equal(track.Evaluate(1.0).RotationDeg, v.ViewRotationDeg);
        anim.Tick(5.0);
        Assert.Equal(90, v.ViewRotationDeg, 9);
    }

    // ── --view-turn ──────────────────────────────────────────────────────────

    [Fact]
    public void View_turn_parses_and_validates()
    {
        Assert.True(BatchOptions.TryParse(["--batch", "--view-turn", "30", "--region", "Seahorse", "--out", "a.png"], 1, out var opts, out var err), err);
        Assert.Equal(30, opts!.ViewTurn);

        Assert.False(BatchOptions.TryParse(["--batch", "--view-turn", "400", "--region", "Seahorse", "--out", "a.png"], 1, out _, out var range));
        Assert.Contains("-360..360", range);
        Assert.False(BatchOptions.TryParse(["--batch", "--mode", "video", "--view-turn", "30", "--region", "Seahorse", "--out", "a.mp4"], 1, out _, out var mode));
        Assert.Contains("image mode only", mode);
    }

    [Fact]
    public void Command_builder_emits_the_turn_and_it_round_trips()
    {
        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { ThemeName = "Ember", ViewTurnDeg = 390 });
        int i = report.Args.ToList().IndexOf(BatchFlags.ViewTurn);
        Assert.True(i >= 0, "no --view-turn");
        Assert.Equal("30", report.Args[i + 1]);                    // folded into one revolution
        Assert.True(BatchOptions.TryParse(new[] { "--batch" }.Concat(report.Args).ToArray(), 1, out var back, out var err), err);
        Assert.Equal(30, back!.ViewTurn);

        Assert.DoesNotContain(BatchFlags.ViewTurn, BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { ThemeName = "Ember", ViewTurnDeg = 360 }).Args);
    }

    // ── A turned still ──────────────────────────────────────────────────────

    private static PosterRequest Still(int w, int h, double turn) => new()
    {
        FractalType = FractalType.Mandelbrot,
        CenterX = -0.75, CenterY = 0.1, Zoom = 4.0,
        MaxIterations = 200,
        Width = w, Height = h,
        ColorMap = ColorPalette.BuiltIns[0],
        Quality = QualityPreset.Draft,
        FractalParameters = new FractalParameters(),
        ViewTurnDeg = turn,
        Path = "unused.png",
        Format = ImageFileFormat.Png,
    };

    private static int MaxDiff(uint a, uint b)
    {
        int m = 0;
        for (int sh = 0; sh < 24; sh += 8) m = Math.Max(m, Math.Abs((int)((a >> sh) & 0xFF) - (int)((b >> sh) & 0xFF)));
        return m;
    }

    [Fact]
    public void A_half_turned_still_is_the_level_still_upside_down()
    {
        const int W = 64, H = 40;
        var up = PosterRenderer.RenderDisplayPixels(Still(W, H, 0), CancellationToken.None, out int w0, out int h0);
        var down = PosterRenderer.RenderDisplayPixels(Still(W, H, 180), CancellationToken.None, out int w1, out int h1);
        Assert.Equal((W, H), (w0, h0));
        Assert.Equal((W, H), (w1, h1));                            // the frame, not the canvas
        int close = 0;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                if (MaxDiff(up[y * W + x], down[(H - 1 - y) * W + (W - 1 - x)]) <= 3) close++;
        Assert.True(close >= W * H * 0.97, $"{close} of {W * H}");
        Assert.NotEqual(up, down);
    }

    [Fact]
    public void The_poster_preview_shows_the_turn_and_matches_the_saved_file()
    {
        // The form's preview renders through RenderPreviewPixels. Before, it used the
        // composed buffer, which has no turn, so a turned view previewed level.
        const int W = 64, H = 40;
        var level = PosterRenderer.RenderPreviewPixels(Still(W, H, 0), CancellationToken.None, out _, out _);
        var turned = PosterRenderer.RenderPreviewPixels(Still(W, H, 180), CancellationToken.None, out int w1, out int h1);
        Assert.Equal((W, H), (w1, h1));
        int close = 0;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                if (MaxDiff(level[y * W + x], turned[(H - 1 - y) * W + (W - 1 - x)]) <= 3) close++;
        Assert.True(close >= W * H * 0.97, $"{close} of {W * H}");

        // The saved file (no watermark) is the preview, pixel for pixel; with Rotate both
        // are the turned view turned 90° clockwise into portrait.
        string dir = Path.Combine(Path.GetTempPath(), "ff-s2223-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            foreach (bool rotate in new[] { false, true })
            {
                var req = Still(W, H, 30) with { Rotate = rotate, Path = Path.Combine(dir, $"p{rotate}.png") };   // Still has no watermark text
                var preview = PosterRenderer.RenderPreviewPixels(req, CancellationToken.None, out int pw, out int ph);
                Assert.Equal(rotate ? (H, W) : (W, H), (pw, ph));
                PosterRenderer.RenderToFile(req, CancellationToken.None);
                var (file, fw, fh) = ReadPng(req.Path);
                Assert.Equal((pw, ph), (fw, fh));
                int same = 0;
                for (int i = 0; i < preview.Length; i++)
                    if (MaxDiff(preview[i], file[i]) <= 1) same++;
                Assert.True(same >= preview.Length * 0.999, $"rotate={rotate}: {same} of {preview.Length}");
            }
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    private static (uint[] Px, int W, int H) ReadPng(string path)
    {
        using var bmp = SkiaSharp.SKBitmap.Decode(path);
        var px = new uint[bmp.Width * bmp.Height];
        for (int y = 0; y < bmp.Height; y++)
            for (int x = 0; x < bmp.Width; x++)
            {
                var c = bmp.GetPixel(x, y);
                px[y * bmp.Width + x] = (uint)(c.Alpha << 24 | c.Red << 16 | c.Green << 8 | c.Blue);
            }
        return (px, bmp.Width, bmp.Height);
    }

    [Fact]
    public void A_turn_on_relief_or_whole_turns_renders_level()
    {
        Assert.False(Still(32, 20, 360).ViewTurnApplies);
        var relief = Still(32, 20, 30) with { FractalParameters = new FractalParameters { Relief2DEnabled = true } };
        Assert.False(relief.ViewTurnApplies);
        Assert.False((Still(32, 20, 30) with { ImageWidth = 64 }).ViewTurnApplies);   // a cluster tile
        Assert.True(Still(32, 20, 30).ViewTurnApplies);
    }
}

// ── The live host ────────────────────────────────────────────────────────────

[Collection(LiveRenderHostCollection.Name)]   // #2174: a live render host, run after the parallel phase
public sealed class S2223LiveHostTurnTests
{
    private sealed class NullRenderer : FracturingFog.IFractalRenderer
    {
        public int Width, Height;
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { Width = width; Height = height; }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private static int MaxDiff(uint a, uint b)
    {
        int m = 0;
        for (int sh = 0; sh < 24; sh += 8) m = Math.Max(m, Math.Abs((int)((a >> sh) & 0xFF) - (int)((b >> sh) & 0xFF)));
        return m;
    }

    private static uint[] Frame(FractalRenderHost host, out RenderFrameInfo? info)
    {
        RenderFrameInfo? last = null;
        host.FrameCompleted += (_, i) => last = i;
        host.Trigger();
        Assert.True(SpinWait.SpinUntil(() =>
        {
            for (int k = 0; k < 3; k++)
            {
                if (!host.IsQuiescent) return false;
                Thread.Sleep(50);
            }
            return host.IsQuiescent;
        }, 60000), "the render never drained");
        info = last;
        return host.SnapshotFrame(out _, out _);
    }

    [Fact]
    public void A_turned_view_renders_its_canvas_and_shows_the_window_frame()
    {
        const int N = 48;   // square: a quarter turn of the frame covers the level frame exactly
        var vs = new FractalViewState
        {
            FractalType = FractalType.Mandelbrot, CenterX = -0.75, CenterY = 0.1, Zoom = 4.0,
            Quality = QualityPreset.Draft,
        };
        var renderer = new NullRenderer();
        using var host = new FractalRenderHost(renderer, vs, N, N, ColorPalette.BuiltIns[0]);
        host.Resize(N, N);
        var level = Frame(host, out _);
        Assert.False(host.IsViewTurned);
        Assert.Equal(N * N, level.Length);

        vs.ViewRotationDeg = 90;
        var turned = Frame(host, out var info);
        // Turned 90° clockwise: frame pixel (x, y) shows the level frame's (y, N-1-x).
        int close = 0;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
                if (MaxDiff(turned[y * N + x], level[(N - 1 - x) * N + y]) <= 3) close++;
        Assert.True(close >= N * N * 0.95, $"{close} of {N * N}");
        int d = View2DRotation.CanvasSize(N, N);
        Assert.True(host.IsViewTurned);
        Assert.Equal(d, host.Mandelbrot.Width);                    // the calculators render the canvas
        Assert.Equal((N, N), (renderer.Width, renderer.Height));   // the swap chain stays the window
        host.SnapshotFrame(out int sw, out int sh);
        Assert.Equal((N, N), (sw, sh));                            // what is shown is the window frame
        Assert.NotNull(info);
        var fi = info!.Value;
        Assert.Equal((N, N), (fi.Width, fi.Height));
        Assert.Equal(vs.Zoom, fi.Zoom, 9);                       // the view's zoom, not the canvas's


        vs.ViewRotationDeg = 0;                                    // Level: back to the window size
        Frame(host, out _);
        Assert.False(host.IsViewTurned);
        Assert.Equal(N, host.Mandelbrot.Width);
    }
}
