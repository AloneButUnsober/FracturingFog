// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// S2265TrustOverlayTests.cs (#2265): the trust overlay.
//
//  - a pendulum at a loose tolerance: a pixel is marked exactly when the energy of its launch's end state, worked
//    out here from v^2/2 - cos x, is further from the start's than the limit;
//  - the picture under the marks, and a picture with only the mask asked for, is bit for bit the plain render;
//  - marks at the iteration cap are the points that stay bounded in a plain z^2 + c loop;
//  - a turned, letterboxed or rotated picture carries its mask along;
//  - the live view shows the marks, and a saved picture has them only when asked;
//  - the batch flags, the Command builder and the panel's settings.

using System;
using System.IO;
using System.Linq;
using System.Threading;

using FracturingFog.Batch;
using FracturingFog.Calculators;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2265TrustOverlayTests
{
    private const uint Yellow = 0xFFFFCC00;
    private static readonly TrustOverlaySettings Marker = new(TrustOverlayStyle.Marker);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Pendulum = "state x v\nx' = v\nv' = -sin(x)\nlaunch x v\nenergy = v^2/2 - cos(x)\nexit 0 if x < -12\nexit 1 if x > 12";

    private static PosterRequest Request(FractalType type, FractalParameters p, int w, int h, double cx, double cy, double zoom, int iterations = 256) => new()
    {
        FractalType = type, Width = w, Height = h, CenterX = cx, CenterY = cy, Zoom = zoom, MaxIterations = iterations,
        Quality = QualityPreset.Draft, FractalParameters = p, ColorMap = new HsvPalette(),
    };

    private static PosterRequest PendulumView(double tolerance, int w = 72, int h = 48)
        => Request(FractalType.UserSystemBasins, new FractalParameters { UserSysText = Pendulum, UserSysMaxTime = 40, UserSysTolerance = tolerance }, w, h, 0, 0, 0.5);

    private static uint[] Pixels(PosterRequest r) => PosterRenderer.RenderDisplayPixels(r, Ct, out _, out _);

    private static (uint[] Picture, TrustMask Mask) Marked(PosterRequest r, TrustOverlaySettings s)
    {
        var capture = new TrustOverlayCapture { Settings = s };
        var px = Pixels(r with { TrustOverlay = s, TrustCapture = capture });
        return (px, capture.Mask!);
    }

    [Theory]
    [InlineData(1e-3)]
    [InlineData(1e-5)]
    public void A_Loose_Pendulum_Is_Marked_Where_Its_Energy_Drifts_Past_The_Limit(double tolerance)
    {
        var req = PendulumView(tolerance);
        var scene = UserSystemScene.Build(req.FractalParameters!);
        Span<double> end = stackalloc double[Math.Max(8, scene.Model.Dimension)];
        var drifts = new double[req.Width * req.Height];
        for (int i = 0; i < drifts.Length; i++)
        {
            var (x0, v0) = UserSystemCalculator.PlaneAt(i % req.Width + 0.5, i / req.Width + 0.5, req.Width, req.Height, 0, 0, req.Zoom);
            Assert.True(scene.Trace(x0, v0, end).Valid);
            double e0 = v0 * v0 / 2 - Math.Cos(x0), e1 = end[1] * end[1] / 2 - Math.Cos(end[0]);
            drifts[i] = Math.Abs(e1 - e0) / Math.Max(Math.Abs(e0), 1e-12);
        }
        double limit = drifts.Order().ElementAt(drifts.Length * 2 / 5);   // so three in five are over it

        var s = Marker with { Doubts = TrustDoubt.Drift, DriftLimit = limit };
        var (px, mask) = Marked(req, s);
        var plain = Pixels(req);
        int marked = 0, compared = 0;
        for (int i = 0; i < px.Length; i++)
        {
            double drift = drifts[i];
            bool own = px[i] == Yellow && mask.Doubts[i] != 0;
            if (Math.Abs(drift - limit) > 1e-6 * limit)   // the flag keeps the drift in single precision
            {
                Assert.True(own == drift > limit, $"pixel {i}: drift {drift:E3}, marked {own}");
                compared++;
            }
            if (own) marked++;
            else Assert.Equal(plain[i], px[i]);
        }
        Assert.True(compared > px.Length - 5);
        Assert.InRange(marked, px.Length * 55 / 100, px.Length * 65 / 100);   // the check above saw both sides
        Assert.Equal((marked, marked), ((int)mask.Report.Marked, (int)mask.Report.Drift));
        Assert.Equal(("energy", limit), (mask.Report.DriftOf, mask.Report.DriftLimit));
    }

    [Fact]
    public void A_Tight_Pendulum_Has_No_Drift_To_Mark_And_The_Automatic_Limit_Follows_The_Tolerance()
    {
        var drift = Marker with { Doubts = TrustDoubt.Drift };
        Assert.Equal(0, Marked(PendulumView(1e-10), drift with { DriftLimit = 1e-4 }).Mask.Report.Marked);
        var auto = Marked(PendulumView(1e-8), drift).Mask.Report;
        Assert.Equal(1e-5, auto.DriftLimit, 1e-15);
        Assert.Equal(TrustLimits.Drift(1e-8, fp32: false), auto.DriftLimit);
    }

    [Fact]
    public void Friction_Is_Not_Drift()
    {
        const string damped = "state x v\nparam b = 0.2\nx' = v\nv' = -sin(x) - b*v\nlaunch x v\nenergy = v^2/2 - cos(x)\nexit 0 if x < -12";
        PosterRequest At(double b)
        {
            var p = new FractalParameters { UserSysText = damped, UserSysMaxTime = 20 };
            p.SetUserSysSlot(0, b);
            return Request(FractalType.UserSystemBasins, p, 24, 16, 0, 0, 0.5);
        }
        var s = Marker with { Doubts = TrustDoubt.Drift, DriftLimit = 1e-30 };
        Assert.True(Marked(At(0), s).Mask.Report.Drift > 0);   // the param in use, not the declared one
        var r = Marked(At(0.2), s).Mask.Report;
        Assert.Equal((0L, (string?)null), (r.Drift, r.DriftOf));

        bool? Keeps(string text, params double[] at) { Assert.True(RealSystem.TryParse(text, out var sys, out _)); return RealSystemModelClass.KeepsEnergy(sys!, at.Length == 0 ? null : at); }
        Assert.False(Keeps(damped));
        Assert.True(Keeps(damped, 0));
        Assert.False(Keeps("state x v\nx' = v\nv' = -x + cos(t)\nenergy = (x^2 + v^2)/2"));
        Assert.Null(Keeps("state x v\nx' = v\nv' = -x"));
    }

    [Fact]
    public void A_Block_Filled_From_Its_Outline_Is_Marked_With_It()
    {
        var req = PendulumView(1e-3, 96, 64);
        var s = Marker with { Doubts = TrustDoubt.Drift, DriftLimit = 1e-9 };   // every traced launch is over
        PhysicsColouringCapabilities.MakeOutcomesFlat(req.FractalType, req.FractalParameters!);
        req.FractalParameters!.PhysicsSolidBlocks = true;
        var c = (UserSystemCalculator)PosterRenderer.BuildCaptureCalculator(req)!;
        c.Calculate(Ct);
        Assert.True(c.LastSolidFilled > 0);
        var r = TrustMask.Of(c, 96, 64, req.FractalType, req.FractalParameters, s).Report;
        Assert.InRange(r.Marked, 96 * 64 * 95 / 100, 96 * 64);
        Assert.Equal(96 * 64 - c.LastSolidFilled, c.Trust!.Count().DriftCount);   // the badge counts traced launches only
    }

    [Fact]
    public void Off_Or_Mask_Only_Leaves_Every_Bit_Alone()
    {
        foreach (var req in new[] { PendulumView(1e-3), Request(FractalType.Mandelbrot, new FractalParameters(), 90, 60, -0.5, 0, 1),
                     Request(FractalType.Julia, new FractalParameters(), 90, 60, 0, 0, 1), Request(FractalType.Newton, new FractalParameters(), 90, 60, 0, 0, 1) })
        {
            var plain = Pixels(req);
            var capture = new TrustOverlayCapture { Settings = Marker };
            Assert.Equal(plain, Pixels(req with { TrustCapture = capture }));
            Assert.Equal(plain, Pixels(req with { TrustOverlay = new TrustOverlaySettings() }));
            Assert.Null(capture.Mask!.Report.NotDrawn);
            // Under the marks the rest of the picture is the same.
            var (px, mask) = Marked(req, Marker);
            for (int i = 0; i < px.Length; i++) Assert.Equal(mask.Doubts[i] != 0 ? Yellow : plain[i], px[i]);
        }
    }

    [Theory]
    [InlineData(FractalType.Mandelbrot)]
    [InlineData(FractalType.Julia)]
    public void The_Cap_Marks_Are_The_Points_That_Stay_Bounded(FractalType type)
    {
        const int W = 90, H = 60, Cap = 200;
        var p = new FractalParameters();
        var (_, mask) = Marked(Request(type, p, W, H, type == FractalType.Mandelbrot ? -0.5 : 0, 0, 1, Cap), Marker);
        var (jr, ji) = (p.EffectiveJuliaC.Real, p.EffectiveJuliaC.Imaginary);
        double pitch = ViewCamera.PixelPitch(W, H, 1);
        int wrong = 0, inside = 0;
        for (int i = 0; i < W * H; i++)
        {
            double x = (type == FractalType.Mandelbrot ? -0.5 : 0) + (i % W - W * 0.5) * pitch, y = (i / W - H * 0.5) * pitch;
            var (zr, zi, cr, ci) = type == FractalType.Mandelbrot ? (0.0, 0.0, x, y) : (x, y, jr, ji);
            int n = 0;
            for (; n < Cap && zr * zr + zi * zi <= 256; n++) (zr, zi) = (zr * zr - zi * zi + cr, 2 * zr * zi + ci);
            if (n >= Cap) inside++;
            if (n >= Cap != (mask.Doubts[i] != 0)) wrong++;
        }
        Assert.Equal(mask.Report.Marked, mask.Report.AtCap);
        // Half a pixel of phase and the bailout's few steps only move the edge.
        Assert.True(wrong <= 0.03 * W * H, $"{wrong} of {W * H} differ ({inside} inside)");
        if (type == FractalType.Mandelbrot) Assert.True(inside > W * H / 20);
    }

    [Fact]
    public void Only_The_Chosen_Doubts_Are_Marked()
    {
        var req = PendulumView(1e-3);
        var all = Marked(req, Marker with { DriftLimit = 1e-3 }).Mask;
        Assert.True(all.Report is { Undecided: > 0, Drift: > 0 });
        foreach (var d in new[] { TrustDoubt.Undecided, TrustDoubt.Drift, TrustDoubt.Stopped, TrustDoubt.AtCap })
        {
            var one = Marked(req, Marker with { DriftLimit = 1e-3, Doubts = d }).Mask;
            Assert.Equal(all.Doubts.Select(b => (byte)(b & (byte)d)), one.Doubts);
        }

        // Out of steps: stopped, not merely undecided.
        var f = TrustField.Begin(null, 6, 100, 50, 1e-6, "energy", masked: false);
        f.Set(0, 1, 40, 10, new[] { 0.0 }, 1e-9);
        f.Set(1, -1, 40, 50, new[] { 0.0 }, 1e-9);
        f.Set(2, -1, 100, 20, new[] { 0.0 }, 1.0);
        f.Set(3, -1, 40, 20, new[] { 0.0 }, 1e-9);
        f.Set(4, -1, 40, 20, new[] { double.NaN });
        f.Skip(5);
        var m = TrustMask.Of(new Kept(f), 3, 2, FractalType.UserSystemBasins, new FractalParameters(), Marker);
        Assert.Equal(new[] { TrustDoubt.None, TrustDoubt.Undecided, TrustDoubt.Stopped | TrustDoubt.Drift, TrustDoubt.Stopped, TrustDoubt.Stopped, TrustDoubt.None },
            m.Doubts.Select(b => (TrustDoubt)b));
        Assert.Equal((5L, 4L, 1L, 3L, 1L), (m.Report.Pixels, m.Report.Marked, m.Report.Undecided, m.Report.Stopped, m.Report.Drift));
    }

    private sealed record Kept(TrustField? Trust) : ITrustSource;

    [Fact]
    public void The_Styles_Mark_As_They_Say()
    {
        var req = PendulumView(1e-3, 120, 80);
        var s = Marker with { Doubts = TrustDoubt.Undecided };
        var plain = Pixels(req);

        var (grey, mask) = Marked(req, s with { Style = TrustOverlayStyle.Desaturate });
        for (int i = 0; i < grey.Length; i++)
        {
            uint r = (grey[i] >> 16) & 0xFF, g = (grey[i] >> 8) & 0xFF, b = grey[i] & 0xFF;
            if (mask.Doubts[i] != 0) Assert.True(r == g && g == b); else Assert.Equal(plain[i], grey[i]);
        }
        var twice = (uint[])grey.Clone();
        mask.Paint(twice, s with { Style = TrustOverlayStyle.Desaturate });
        Assert.Equal(grey, twice);   // a repaint of a shown frame changes nothing

        var (hatch, _) = Marked(req, s with { Style = TrustOverlayStyle.Hatch, Rgb = 0x123456 });
        int lines = 0;
        for (int i = 0; i < hatch.Length; i++)
        {
            if (hatch[i] == 0xFF123456 && mask.Doubts[i] != 0) lines++;
            else Assert.Equal(plain[i], hatch[i]);
        }
        Assert.InRange((double)lines / mask.Report.Marked, 0.15, 0.35);
        Assert.Equal((8, 18), (TrustMask.HatchPeriod(480), TrustMask.HatchPeriod(2160)));
    }

    [Fact]
    public void A_Doubt_About_The_Whole_Frame_Keeps_The_Picture()
    {
        // Past this centre's detail limit: an orbit that escapes soon, zoomed far beyond it.
        var req = Request(FractalType.Mandelbrot, new FractalParameters(), 60, 40, 0.4, 0.4, 1e30) with { Quality = QualityPreset.Standard };
        var (px, mask) = Marked(req, Marker);
        Assert.Contains("detail limit", mask.Report.WholeFrame);
        Assert.Contains("whole frame", mask.Report.Summary());
        Assert.InRange(px.Count(c => c == Yellow), px.Length * 0.15, px.Length * 0.35);   // hatched, not flat
        Assert.All(mask.ToImage(), c => Assert.Equal(0xFFFFFFFFu, c));
        Assert.Null(Marked(req, Marker with { Doubts = TrustDoubt.AtCap }).Mask.Report.WholeFrame);
        Assert.Null(Marked(req with { Zoom = 10 }, Marker).Mask.Report.WholeFrame);

        // Too deep for plain double: neighbouring pixels become the same point.
        foreach (double zoom in new[] { 1e11, 1e13, 1e15, 1e17 })
        {
            double pitch = ViewCamera.PixelPitch(60, 40, zoom);
            int distinct = Enumerable.Range(0, 60).Select(k => 0.7 + k * pitch).Distinct().Count();
            var why = Marked(Request(FractalType.Mandelbrot, new FractalParameters(), 60, 40, 0.7, 0.4, zoom), Marker).Mask.Report.WholeFrame;
            if (distinct < 60) Assert.Contains("double precision", why);
            if (zoom < 1e12) Assert.Null(why);
        }
    }

    [Fact]
    public void A_Turned_Letterboxed_Or_Rotated_Picture_Carries_Its_Mask()
    {
        var s = Marker with { Doubts = TrustDoubt.Undecided | TrustDoubt.AtCap };
        // A square frame turned a quarter is the level one's pixels moved, and so is its mask.
        var level = Request(FractalType.Mandelbrot, new FractalParameters(), 64, 64, -0.5, 0.1, 1);
        var (_, m0) = Marked(level, s);
        var (px, m1) = Marked(level with { ViewTurnDeg = 90 }, s);
        var want = PosterRenderer.RotatedClockwise(m0.ToImage(), 64, 64);
        Assert.InRange(want.Zip(m1.ToImage()).Count(p => p.First != p.Second), 0, 64 * 64 / 100);
        for (int i = 0; i < px.Length; i++) Assert.Equal(m1.Doubts[i] != 0, px[i] == Yellow);
        Assert.Equal((64L * 64, px.LongCount(c => c == Yellow)), (m1.Report.Pixels, m1.Report.Marked));   // of the picture, not its canvas

        string dir = Directory.CreateTempSubdirectory("ff2265").FullName;
        try
        {
            var capture = new TrustOverlayCapture { Settings = s };
            string file = Path.Combine(dir, "o.png");
            PosterRenderer.RenderToFile(level with
            {
                Width = 100, Height = 64, LetterboxInnerW = 64, LetterboxInnerH = 64, SurroundColor = 0xFF102030,
                TrustOverlay = s, TrustCapture = capture, Path = file, Format = ImageFileFormat.Png,
            }, Ct);
            var m = capture.Mask!;
            Assert.Equal((100, 64), (m.Width, m.Height));
            for (int y = 0; y < 64; y++) for (int x = 0; x < 100; x++)
                Assert.Equal(x is >= 18 and < 82 ? m0.Doubts[y * 64 + x - 18] : 0, m.Doubts[y * 100 + x]);
        }
        finally { Directory.Delete(dir, true); }
        Assert.Equal(new uint[] { 3, 1, 4, 2 }, PosterRenderer.RotatedClockwise(new uint[] { 1, 2, 3, 4 }, 2, 2));
    }

    [Fact]
    public void Where_Nothing_Can_Be_Marked_It_Says_Why()
    {
        string Why(FractalType t, FractalParameters p) => Marked(Request(t, p, 32, 24, 0, 0, 1), Marker).Mask.Report.NotDrawn ?? "";
        Assert.Contains("3D", Why(FractalType.Mandelbulb, new FractalParameters()));
        Assert.Contains("Relief 3D", Why(FractalType.Mandelbrot, new FractalParameters { Relief2DEnabled = true, Relief2DRaymarch = true }));
        Assert.Contains("no trust data", Why(FractalType.TalbotCarpet, new FractalParameters()));
        Assert.StartsWith("Nothing marked: ", TrustOverlayReport.None("x").Summary());
    }

    [Fact]
    public void The_Batch_Flags_Parse_And_Refuse()
    {
        BatchOptions Ok(params string[] extra)
        {
            Assert.True(BatchOptions.TryParse(new[] { "app", "--batch", "--fractal", "Julia", "--x", "0", "--y", "0", "--zoom", "1", "--out", "o.png" }.Concat(extra).ToArray(), 2, out var o, out var e), e);
            return o;
        }
        string No(params string[] extra)
        {
            Assert.False(BatchOptions.TryParse(new[] { "app", "--batch", "--fractal", "Julia", "--x", "0", "--y", "0", "--zoom", "1", "--out", "o.png" }.Concat(extra).ToArray(), 2, out _, out var e));
            return e!;
        }
        Assert.Equal(new TrustOverlaySettings(), Ok().TrustOverlay);
        var o = Ok("--trust-overlay", "Hatch", "--trust-doubts", "stopped,drift", "--trust-drift", "1e-6", "--trust-color", "#00AAFF", "--trust-mask", "m.png");
        Assert.Equal(new TrustOverlaySettings(TrustOverlayStyle.Hatch, TrustDoubt.Stopped | TrustDoubt.Drift, 1e-6, 0x00AAFF), o.TrustOverlay);
        Assert.Equal("m.png", o.TrustMask);
        Assert.False(Ok("--trust-mask", "m.png").TrustOverlay.On);

        Assert.Contains("desaturate|hatch|marker", No("--trust-overlay", "red"));
        Assert.Contains("undecided", No("--trust-overlay", "hatch", "--trust-doubts", "everything"));
        Assert.Contains("0 or more", No("--trust-overlay", "hatch", "--trust-drift", "-1"));
        Assert.Contains("RRGGBB", No("--trust-overlay", "hatch", "--trust-color", "yellow"));
        Assert.Contains(".png", No("--trust-mask", "m.jpg"));
        Assert.Contains("image mode only", No("--trust-overlay", "hatch", "--mode", "video"));
        Assert.Contains("--aov-exr", No("--trust-overlay", "hatch", "--aov-exr", "--out", "o.exr"));
    }

    [Fact]
    public void The_Command_Builder_Round_Trips()
    {
        BatchOptions Back(TrustOverlaySettings? s, string? mask, out System.Collections.Generic.IReadOnlyList<string> args)
        {
            var r = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { Fractal = FractalType.Newton, Zoom = 1, TrustOverlay = s, TrustMaskPath = mask });
            args = r.Args;
            Assert.True(BatchOptions.TryParse(new[] { "app.exe" }.Concat(r.Args).ToArray(), 1, out var o, out var e), e);
            return o;
        }
        var set = new TrustOverlaySettings(TrustOverlayStyle.Desaturate, TrustDoubt.Undecided | TrustDoubt.Frame, 2.5e-7, 0x0072B2);
        Assert.Equal(set, Back(set, null, out _).TrustOverlay);
        Assert.Equal("a b/m.png", Back(null, "a b/m.png", out _).TrustMask);
        Back(null, null, out var none);
        Assert.DoesNotContain(none, a => a.StartsWith("--trust", StringComparison.Ordinal));
        Back(Marker, null, out var plain);
        Assert.Equal(new[] { "--trust-overlay", "marker" }, plain.Where((a, i) => a == "--trust-overlay" || (i > 0 && plain[i - 1] == "--trust-overlay")));
        Assert.DoesNotContain("--trust-doubts", plain);
    }
}

/// <summary>The live view: what is shown, what is saved.</summary>
[Collection(LiveRenderHostCollection.Name)]
public sealed class S2265LiveTrustOverlayTests
{
    private const int W = 96, H = 64;
    private const uint Yellow = 0xFFFFCC00;

    private sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] c, int w, int h) { }
        public void Render() { }
        public void Resize(int w, int h) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private static bool WaitFor(Func<bool> done)
    {
        for (int i = 0; i < 400 && !done(); i++) Thread.Sleep(25);
        return done();
    }

    private static int YellowPixels(uint[] px) => px.Count(c => (c | 0xFF000000) == Yellow);

    [Fact]
    public void The_Screen_Has_The_Marks_And_A_Saved_Picture_Only_When_Asked()
    {
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot };
        vs.CenterX = -0.5; vs.CenterY = 0; vs.Zoom = 1; vs.Quality = QualityPreset.Draft;
        using var host = new FractalRenderHost(new NullRenderer(), vs, W, H, ColorPalette.BuiltIns[0]) { UseGpuCompute = false };
        int frames = 0;
        host.FrameCompleted += (_, _) => Interlocked.Increment(ref frames);
        host.Trigger();
        Assert.True(WaitFor(() => Volatile.Read(ref frames) > 0));
        uint[] Shown() => host.SnapshotFrame(out _, out _);
        Assert.Equal(0, YellowPixels(Shown()));
        Assert.Null(host.LastTrustOverlay);

        int before = Volatile.Read(ref frames);
        host.TrustOverlay = new TrustOverlaySettings(TrustOverlayStyle.Marker);
        Assert.True(WaitFor(() => YellowPixels(Shown()) > 0), "the marks appear on a repaint");
        Assert.Equal(before, Volatile.Read(ref frames));   // no recompute
        Assert.Equal(host.LastTrustOverlay!.AtCap, YellowPixels(Shown()));

        string dir = Directory.CreateTempSubdirectory("ff2265").FullName;
        try
        {
            int Saved(string name)
            {
                string f = Path.Combine(dir, name);
                host.SaveLastFrameToPng(f);
                using var bmp = SkiaSharp.SKBitmap.Decode(f);
                int n = 0;
                for (int y = 0; y < bmp.Height; y++) for (int x = 0; x < bmp.Width; x++) if ((uint)bmp.GetPixel(x, y) == Yellow) n++;
                return n;
            }
            PosterRequest Poster() => host.CreatePosterRequest(W, H, false, "o.png", ImageFileFormat.Png);
            Assert.Equal(0, Saved("plain.png"));
            Assert.Null(Poster().TrustOverlay);
            host.TrustOverlay = host.TrustOverlay with { InExports = true };
            Assert.True(Saved("marked.png") > 100);
            Assert.Equal(host.TrustOverlay, Poster().TrustOverlay);
        }
        finally { Directory.Delete(dir, true); }

        host.TrustOverlay = new TrustOverlaySettings();
        Assert.True(WaitFor(() => YellowPixels(Shown()) == 0), "off takes them away");
    }

    [Fact]
    public void The_Panel_Sets_The_Host()
    {
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot };
        using var host = new FractalRenderHost(new NullRenderer(), vs, W, H, ColorPalette.BuiltIns[0]);
        var vm = new TrustOverlayViewModel(host);
        Assert.False(vm.IsOn);
        vm.StyleIndex = 2;
        Assert.True(vm.IsOn && vm.UsesColour && vm.Undecided && vm.Drift && vm.AtCap && vm.Stopped && vm.Frame && !vm.InExports);
        vm.AtCap = false; vm.InExports = true; vm.DriftLimitText = "2e-6"; vm.Colour = global::Avalonia.Media.Color.FromRgb(1, 2, 3);
        Assert.Equal(new TrustOverlaySettings(TrustOverlayStyle.Hatch, TrustDoubt.All & ~TrustDoubt.AtCap, 2e-6, 0x010203, true), host.TrustOverlay);
        vm.DriftLimitText = "-3";
        Assert.NotNull(vm.DriftError);
        Assert.Equal(2e-6, host.TrustOverlay.DriftLimit);
        vm.DriftLimitText = "";
        Assert.Null(vm.DriftError);
        Assert.Equal(0, host.TrustOverlay.DriftLimit);
        vm.StyleIndex = 1;
        Assert.False(vm.UsesColour);
        Assert.Equal(4, vm.Styles.Count);
    }
}
