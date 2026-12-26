// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2268 (epic #2159 C8) — the Math Plane `cloud` statement and the density accumulator. Oracles: the
// standard map and the driven Duffing oscillator iterated here in plain code, with this file's own launch
// grid and pixel binning; densities recomputed from the hit counts.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Scattering;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2268DensityCloudTests
{
    private const int W = 240, H = 180;
    private const double Tau = 2 * Math.PI;

    private const string StandardMap = "state q p\nparam K = 1.2\nq -> mod(q + p + K*sin(q), 2*pi)\np -> mod(p + K*sin(q), 2*pi)";
    private const string Duffing = "state x v\nparam delta = 0.25\nparam gamma = 0.3\nx' = v\nv' = -delta*v + x - x^3 + gamma*cos(t)";

    private static string Cloud(string system, string rest, string name = "c") => $"cloud {name} {MathPlaneUserSystem.Quote(system)} {rest}";

    private static MathPlaneObject Only(string text)
    {
        Assert.True(MathPlaneScene.TryParse(text, out var s, out var e), e?.ToString());
        Assert.Equal(s, Reparse(s));
        return s.Objects[^1];
    }

    private static MathPlaneScene Reparse(MathPlaneScene s)
    {
        Assert.True(MathPlaneScene.TryParse(s.Serialize(), out var again, out var e), e?.ToString());
        return again;
    }

    private static MathPlaneCalculator Calc(string scene, double wx = Math.PI, double wy = Math.PI, double zoom = 0.4)
    {
        var c = new MathPlaneCalculator(W, H) { CenterX = wx, CenterY = -wy, Zoom = zoom, FractalParameters = new FractalParameters { MathPlaneScene = scene } };
        c.Calculate(CancellationToken.None);
        Assert.Null(c.LastSceneError);
        return c;
    }

    private static DensityAccumulator Hits(MathPlaneCalculator c, MathPlaneObject o, double drawn = 1)
        => c.CloudDensity(o, W, H, drawn, (x, y) => MathPlaneCalculator.ToPixel(x, y, W, H, c.CenterX, c.CenterY, c.Zoom));

    // ── the standard map, iterated here ──────────────────────────────────────

    // 60 launches on a 10 x 6 grid of a 2pi x 1.2pi box, 500 iterations.
    private static List<(double Q, double P)[]> Orbits(double k, int n)
    {
        static double Wrap(double v) => v - Tau * Math.Floor(v / Tau);
        var all = new List<(double, double)[]>();
        for (int row = 0; row < 6; row++)
            for (int col = 0; col < 10; col++)
            {
                double q = (col + 0.5) * Tau / 10, p = (row + 0.5) * 1.2 * Math.PI / 6;
                var orbit = new (double, double)[n + 1];
                orbit[0] = (q, p);
                for (int i = 1; i <= n; i++)
                {
                    double kick = k * Math.Sin(q);
                    (q, p) = (Wrap(q + p + kick), Wrap(p + kick));
                    orbit[i] = (q, p);
                }
                all.Add(orbit);
            }
        return all;
    }

    private static string Box => FormattableString.Invariant($"0 0 {Tau:R} {1.2 * Math.PI:R}");

    [Fact]
    public void StandardMap_HitsMatchAPlainIteration()
    {
        var o = Only(Cloud(StandardMap, Box + " tmax=500 launches=60 K=0.9"));
        // Zoomed in, so some points fall outside the frame.
        var c = Calc("", Math.PI, Math.PI, 1.0);
        var acc = Hits(c, o);
        double pitch = MathPlaneCalculator.Pitch(W, H, 1.0);
        var want = new uint[W * H];
        long inside = 0, all = 0;
        foreach (var orbit in Orbits(0.9, 500))
            foreach (var (q, p) in orbit)
            {
                all++;
                double x = Math.Floor((q - Math.PI) / pitch + W / 2.0), y = Math.Floor(H / 2.0 - (p - Math.PI) / pitch);
                if (x < 0 || y < 0 || x >= W || y >= H) continue;
                want[(int)y * W + (int)x]++;
                inside++;
            }
        Assert.Equal(60 * 501, all);
        Assert.Equal(all, c.CloudOf(o).Points);
        Assert.Equal(all, acc.Inside + acc.Outside);
        Assert.Equal(inside, acc.Hits.Sum(h => (long)h));
        Assert.InRange(inside, 1000, all - 1000);
        // Chaotic orbits amplify the last bit, so compare pixels where rounding cannot reach: the first 12 steps.
        var early = Only(Cloud(StandardMap, Box + " tmax=12 launches=60 K=0.9"));
        var few = new uint[W * H];
        foreach (var orbit in Orbits(0.9, 12))
            foreach (var (q, p) in orbit)
            {
                double x = Math.Floor((q - Math.PI) / pitch + W / 2.0), y = Math.Floor(H / 2.0 - (p - Math.PI) / pitch);
                if (x >= 0 && y >= 0 && x < W && y < H) few[(int)y * W + (int)x]++;
            }
        int off = Hits(c, early).Hits.Zip(few, (a, b) => a == b ? 0 : 1).Sum();
        Assert.True(off <= 4, $"{off} pixels differ");
    }

    // A launch on an island ring stays on a curve; one in the sea fills an area. So their pixel counts part
    // by far, and the picture's islands stay empty of the sea's points.
    [Fact]
    public void StandardMap_SeaAndIslandsSeparate()
    {
        var c = Calc("");
        // With q -> q + p + K sin q the fixed point q = pi, p = 0 is stable for 0 < K < 4.
        int Pixels(string at) => Hits(c, Only(Cloud(StandardMap, at + " tmax=20000"))).Hits.Count(h => h > 0);
        int ring = Pixels("3.4 0.0"), sea = Pixels("0.05 0.05");
        Assert.True(sea > 20 * ring, $"ring {ring} pixels, sea {sea}");
        var seaHits = Hits(c, Only(Cloud(StandardMap, "0.05 0.05 tmax=200000")));
        var (x, y) = MathPlaneCalculator.ToPixel(Math.PI, 0.02, W, H, c.CenterX, c.CenterY, c.Zoom);
        for (int dy = -4; dy <= 0; dy++)
            for (int dx = -4; dx <= 4; dx++) Assert.Equal(0u, seaHits.Hits[((int)y + dy) * W + (int)x + dx]);
    }

    // ── sections of differential equations ───────────────────────────────────

    [Fact]
    public void DuffingSections_LieAtMultiplesOfThePeriod()
    {
        string every = FormattableString.Invariant($"every={Tau:R}");
        var o = Only(Cloud(Duffing, $"0.3 -0.2 {every} tmax=26 tol=1e-11"));
        var got = new MathPlaneCalculator(8, 8).CloudOf(o);
        Assert.Null(got.Error);
        // Classical RK4 with 4000 steps a period.
        double x = 0.3, v = -0.2;
        static (double, double) F(double t, double x, double v) => (v, -0.25 * v + x - x * x * x + 0.3 * Math.Cos(t));
        const int N = 4000;
        double h = Tau / N;
        var want = new List<double> { x, v };
        for (int k = 0; k < 4; k++)
        {
            for (int i = 0; i < N; i++)
            {
                double t = (k * N + i) * h;
                var (a1, b1) = F(t, x, v);
                var (a2, b2) = F(t + h / 2, x + h / 2 * a1, v + h / 2 * b1);
                var (a3, b3) = F(t + h / 2, x + h / 2 * a2, v + h / 2 * b2);
                var (a4, b4) = F(t + h, x + h * a3, v + h * b3);
                x += h / 6 * (a1 + 2 * a2 + 2 * a3 + a4); v += h / 6 * (b1 + 2 * b2 + 2 * b3 + b4);
            }
            want.Add(x); want.Add(v);
        }
        Assert.Equal(want.Count, got.Launches[0].Length);
        for (int i = 0; i < want.Count; i++) Assert.Equal(want[i], got.Launches[0][i], 6);
        // The system's own rule and the key are the same thing; skip drops the first points; plot=t,x draws time.
        var own = new MathPlaneCalculator(8, 8).CloudOf(Only(Cloud(Duffing + "\nsection every 2*pi", "0.3 -0.2 tmax=26 tol=1e-11 skip=2 plot=t,x")));
        Assert.Equal(6, own.Launches[0].Length);
        Assert.Equal(2 * Tau, own.Launches[0][0], 9);
        Assert.Equal(want[4], own.Launches[0][1], 6);
    }

    // ── tone, tint, drawing ──────────────────────────────────────────────────

    [Fact]
    public void Tone_FollowsTheHits()
    {
        var acc = new DensityAccumulator(4, 1);
        foreach (var (px, n) in new[] { (0, 1), (1, 9), (3, 99) }) for (int i = 0; i < n; i++) acc.Add(px + 0.5, 0.5);
        acc.Add(-0.1, 0); acc.Add(4, 0); acc.Add(double.NaN, 0);
        Assert.Equal((109L, 3L), (acc.Inside, acc.Outside));
        void Is(DensityScale s, params double[] want) { var t = acc.Tone(s); for (int i = 0; i < 4; i++) Assert.Equal(want[i], t[i], 6); }
        Is(DensityScale.Off, 1, 1, 0, 1);
        Is(DensityScale.Linear, 1 / 99.0, 1 / 11.0, 0, 1);
        Is(DensityScale.Log, Math.Log10(2) / 2, 0.5, 0, 1);
        Is(DensityScale.Equal, 1 / 6.0, 0.5, 0, 5 / 6.0);
    }

    [Fact]
    public void Drawing_ShadesTheObjectsColourByDensity()
    {
        string cloud = Cloud(StandardMap, Box + " tmax=800 launches=60 #C08040 nolabel");
        var c = Calc("axes off; grid off; ticks off; " + cloud);
        var acc = Hits(c, Only(cloud));
        uint most = acc.Hits.Max();
        for (int i = 0; i < W * H; i++)
        {
            if (acc.Hits[i] == 0) { Assert.Equal(MathPlaneCalculator.BackgroundColor, c.ColorBuffer[i]); continue; }
            double k = 0.25 + 0.75 * Math.Log(1 + acc.Hits[i]) / Math.Log(1 + most);
            uint got = c.ColorBuffer[i];
            Assert.InRange(((got >> 16) & 0xFF) - 0xC0 * k, -0.51, 0.51);
            Assert.InRange((got & 0xFF) - 0x40 * k, -0.51, 0.51);
        }
        var off = Calc("axes off; grid off; ticks off; " + cloud.Replace("nolabel", "").Replace("launches=60", "launches=60 density=off") + "nolabel");
        Assert.All(Enumerable.Range(0, W * H).Where(i => acc.Hits[i] > 0), i => Assert.Equal(0xFFC08040u, off.ColorBuffer[i]));
    }

    [Fact]
    public void Tint_ByFateAndLaunch()
    {
        // Two launches move apart in straight lines and leave by different exits.
        const string Two = "state x y\nx -> x + 0.1*sign(x)\ny -> y\nexit if x < -1\nexit if x > 1";
        var c = Calc("", 0, 0, 0.6);
        uint At(DensityAccumulator a, double x)
        {
            var (px, py) = MathPlaneCalculator.ToPixel(x, 0.5, W, H, c.CenterX, c.CenterY, c.Zoom);
            return a.MeanColour((int)py * W + (int)px);
        }
        var fate = Hits(c, Only(Cloud(Two, "-0.6 0.5 0.6 0.5 launches=2 tint=fate")));   // launched at x = -0.3 and 0.3
        Assert.Equal(UserSystemFatePalette.DefaultFor(0), At(fate, -0.3));
        Assert.Equal(UserSystemFatePalette.DefaultFor(1), At(fate, 0.3));
        var launch = Hits(c, Only(Cloud(Two, "-0.6 0.5 0.6 0.5 launches=2 tint=launch")));
        Assert.Equal(MathPlaneScene.DefaultPalette[0], At(launch, -0.3));
        Assert.Equal(MathPlaneScene.DefaultPalette[1], At(launch, 0.3));
        var mixed = new DensityAccumulator(1, 1, colours: true);
        mixed.Add(0, 0, 0xFF0000FF); mixed.Add(0, 0, 0xFF0000FF); mixed.Add(0, 0, 0xFFFF0000);
        Assert.Equal(0xFF5500AAu, mixed.MeanColour(0));
    }

    [Fact]
    public void Script_DrawsPointsInOrder_AndPosterDrawsTheSame()
    {
        string cloud = Cloud(StandardMap, Box + " tmax=399 launches=60");
        var c = Calc("");
        Assert.Equal(60 * 100, Hits(c, Only(cloud), 0.25) is var q ? q.Inside + q.Outside : 0);
        string scene = "axes off; " + cloud + "; step 2 ease none draw c; step 1 hide c";
        FractalParameters At(double t) => new() { MathPlaneScene = scene, MathPlaneScriptTime = t };
        uint[] Live(double t)
        {
            var m = new MathPlaneCalculator(W, H) { CenterX = Math.PI, CenterY = -Math.PI, Zoom = 0.4, FractalParameters = At(t) };
            m.Calculate(CancellationToken.None);
            return m.ColorBuffer;
        }
        int Lit(uint[] b) => b.Count(x => x != MathPlaneCalculator.BackgroundColor);
        Assert.True(Lit(Live(0.5)) < Lit(Live(1.0)) && Lit(Live(1.0)) < Lit(Live(2.0)));
        Assert.NotEqual(Live(2.0), Live(2.5));   // fading out
        foreach (double t in new[] { 0.5, 2.5 })
        {
            // The calculator every export frame is drawn with.
            var req = new PosterRequest { FractalType = FractalType.MathPlane, Width = W, Height = H, CenterX = Math.PI, CenterY = -Math.PI, Zoom = 0.4,
                                          MaxIterations = 256, ColorMap = new HsvPalette(), FractalParameters = At(t), Quality = QualityPreset.FromName("Standard") };
            var poster = (IFractalCalculator)PosterRenderer.BuildCaptureCalculator(req, W, H)!;
            (poster.CenterX, poster.CenterY, poster.Zoom) = (req.CenterX, req.CenterY, req.Zoom);
            poster.Calculate(CancellationToken.None);
            Assert.Equal(Live(t), poster.ColorBuffer);
        }
    }

    [Fact]
    public void Cancelling_StopsTheTrace()
    {
        var c = new MathPlaneCalculator(W, H) { FractalParameters = new FractalParameters { MathPlaneScene = Cloud(StandardMap, "0 0 6 6 tmax=4999 launches=2000") } };
        // #2351 - cancel from a thread of its own: a CancellationTokenSource timer needs a free pool
        // thread, and under suite load the whole trace could finish before it got one.
        using var cts = new CancellationTokenSource();
        var cancel = new Thread(() => { Thread.Sleep(20); cts.Cancel(); }) { IsBackground = true, Priority = ThreadPriority.Highest };
        cancel.Start();
        Assert.ThrowsAny<OperationCanceledException>(() => c.Calculate(cts.Token));
        cancel.Join();
        c.Calculate(CancellationToken.None);   // and the next render is whole
        var whole = c.CloudOf(Only(Cloud(StandardMap, "0 0 6 6 tmax=4999 launches=2000")));
        Assert.Equal((10_000_000L, false), (whole.Points, whole.Cut));   // exactly the limit is not cut
    }

    // ── statement text ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("0 0 launches=5", "opposite corner")]
    [InlineData("0 0 6", "two more numbers")]
    [InlineData("0", "launch point")]
    [InlineData("0 0 every=1", "'every' does not apply")]
    [InlineData("0 0 density=bright", "off, linear, log, equal")]
    [InlineData("0 0 tint=red", "none, fate, launch")]
    [InlineData("0 0 6 6 launches=2.5", "whole number")]
    [InlineData("0 0 6 6 launches=100000 tmax=1000", "more than 10000000 points")]
    [InlineData("0 0 6 6 launches=2000 tmax=5000", "more than 10000000 points")]
    [InlineData("0 0 speed=1", "launches, skip, every, density, tint")]
    public void BadStatements_SayWhatIsWrong(string rest, string part)
    {
        Assert.False(MathPlaneScene.TryParse(Cloud(StandardMap, rest), out _, out var e));
        Assert.Contains(part, e!.Message);
    }

    [Fact]
    public void Equations_NeedASamplingTime()
    {
        Assert.False(MathPlaneScene.TryParse(Cloud(Duffing, "0 0"), out _, out var e));
        Assert.Contains("every=T", e!.Message);
        Assert.False(MathPlaneScene.TryParse(Cloud(Duffing + "\nsection every 1", "0 0 every=2"), out _, out e));
        Assert.Contains("its own 'section every'", e!.Message);
        var k = MathPlaneUserSystem.CloudOf(Only(Cloud(Duffing, "0 0 1 1 every=0.5 DENSITY=log".Replace("DENSITY", "density"))));
        Assert.Equal(new MathPlaneCloudKeys(200, 0, 0.5, DensityScale.Log, MathPlaneCloudTint.None), k);
    }
}
