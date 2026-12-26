// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

// #1523 — the rays through a hovered Billiard Rays pixel. Checked against two things that do not
// use the look-up: the rendered frame (a pixel is lit exactly when rays are found in it, and by
// as many as one-ray renders light it) and a clip in world units written here.
public class S1523RaysThroughPixelTests
{
    private const int W = 80, H = 60;

    private static FractalParameters Params(BilliardRaySweep sweep = BilliardRaySweep.BSweep, int rays = 300, int minBounces = 1) => new()
    {
        BilliardRaysCount = rays, BilliardRaysAngleCount = 3, BilliardRaysAngle = 31, BilliardRaysMinBounces = minBounces,
        BilliardRaysSweep = sweep, BilliardMaxBounces = 12, BilliardRaysShowDisks = false,
    };

    private static BilliardPixelRays Find(FractalParameters p, int x, int y, double cx = 0, double cy = 0, double zoom = 0.6, int max = BilliardRayPicker.MaxDrawn)
        => BilliardRayPicker.Find(p, null, x, y, W, H, cx, cy, zoom, max, TestContext.Current.CancellationToken);

    // Length of a-b inside a world rectangle.
    private static double Inside(BilliardPoint a, BilliardPoint b, double x0, double x1, double y0, double y1)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, lo = 0, hi = 1;
        foreach (var (p0, d, mn, mx) in new[] { (a.X, dx, x0, x1), (a.Y, dy, y0, y1) })
        {
            if (Math.Abs(d) < 1e-300) { if (p0 < mn || p0 > mx) return 0; continue; }
            double ta = (mn - p0) / d, tb = (mx - p0) / d;
            lo = Math.Max(lo, Math.Min(ta, tb)); hi = Math.Min(hi, Math.Max(ta, tb));
        }
        return hi > lo ? (hi - lo) * Math.Sqrt(dx * dx + dy * dy) : 0;
    }

    [Theory]
    [InlineData(BilliardRaySweep.BSweep, 0.6, 0.0, 0.0, 1.0)]
    [InlineData(BilliardRaySweep.AngleSweep, 1.7, 0.4, -0.3, 1.0)]
    [InlineData(BilliardRaySweep.PointSource, 0.6, 0.0, 0.0, 0.5)]
    [InlineData(BilliardRaySweep.PhaseSpace, 9.0, 0.1, 0.15, 1.0)]
    public void A_Pixel_Lists_Rays_Exactly_Where_The_Frame_Is_Lit(BilliardRaySweep sweep, double zoom, double cx, double cy, double progress)
    {
        var p = Params(sweep);
        p.BilliardRaysProgress = progress;
        var c = new BilliardRaysCalculator(W, H) { FractalParameters = p, Zoom = zoom, CenterX = cx, CenterY = cy };
        c.Calculate(TestContext.Current.CancellationToken);
        double pitch = ViewCamera.PixelPitch(W, H, zoom);
        int lit = 0, dark = 0;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                double d = c.Density[y * W + x] / pitch;
                if (d > 0 && d < 1e-9) continue;   // a corner touched within rounding
                bool found = Find(p, x, y, cx, cy, zoom, max: 0).Count > 0;
                Assert.True(found == d > 0, $"pixel {x},{y}: density {d}, found {found}");
                if (found) lit++; else dark++;
            }
        Assert.True(lit > 200 && dark > 50, $"{lit} lit / {dark} dark: the view shows too little");
    }

    [Fact]
    public void The_List_Matches_A_Clip_In_World_Units_And_Misses_Nothing()
    {
        foreach (var sweep in new[] { BilliardRaySweep.BSweep, BilliardRaySweep.RandomFarField, BilliardRaySweep.PointSource })
        {
            const double zoom = 1.3, cx = 0.2, cy = 0.1;
            var p = Params(sweep, rays: 3000, minBounces: 2);
            var scene = BilliardScene.Build(p);
            var launches = BilliardRaysCalculator.BuildSweep(p, scene);
            var rng = new Random(1523);
            int busiest = 0;
            for (int t = 0; t < 60; t++)
            {
                int x = rng.Next(W), y = rng.Next(H);
                double pitch = ViewCamera.PixelPitch(W, H, zoom);
                var (wx, wy) = BilliardRaysCalculator.WorldAt(x, y, W, H, cx, cy, zoom);
                var sure = new List<int>(); var maybe = new HashSet<int>();
                for (int i = 0; i < launches.Count; i++)
                {
                    var path = new List<BilliardPoint>();
                    var o = BilliardRaysCalculator.Launch(scene, launches[i], path);
                    if (!o.Valid || o.Bounces < 2) continue;
                    double len = 0;
                    for (int k = 1; k < path.Count; k++)
                        len += Inside(path[k - 1], path[k], wx - pitch / 2, wx + pitch / 2, wy - pitch / 2, wy + pitch / 2);
                    if (len > 1e-9 * pitch) sure.Add(i); else if (len > 0) maybe.Add(i);
                }
                var hits = BilliardRayPicker.Through(scene, launches, 2, x, y, W, H, cx, cy, zoom, TestContext.Current.CancellationToken);
                Assert.Equal(sure, hits.Select(h => h.Index).Where(i => !maybe.Contains(i)));
                busiest = Math.Max(busiest, hits.Count);
            }
            Assert.True(busiest > 5, $"{sweep}: busiest pixel {busiest}");
        }
    }

    [Fact]
    public void Drawn_Paths_Are_An_Even_Sample_That_Goes_Through_The_Pixel()
    {
        var p = Params(rays: 6000);
        const double zoom = 0.6;
        double pitch = ViewCamera.PixelPitch(W, H, zoom);
        (int X, int Y, int N) best = (0, 0, 0);
        for (int y = 0; y < H; y += 3) for (int x = 0; x < W; x += 3) { int n = Find(p, x, y, max: 0).Count; if (n > best.N) best = (x, y, n); }
        Assert.True(best.N > 100);
        var set = Find(p, best.X, best.Y);
        Assert.Equal(best.N, set.Count);
        Assert.Equal(BilliardRayPicker.MaxDrawn, set.Paths.Count);
        Assert.Equal(set.Paths.Count, set.Paths.Select(q => q.Launch).Distinct().Count());
        foreach (var path in set.Paths)
            Assert.Contains(Enumerable.Range(1, path.Points.Count - 1), k => Inside(path.Points[k - 1], path.Points[k],
                set.X - pitch / 2, set.X + pitch / 2, set.Y - pitch / 2, set.Y + pitch / 2) > 0);
        // The gate counts add up to the whole set.
        Assert.Equal(set.Count, set.Gates.Split(", ").Sum(g => int.Parse(g.Split(": ")[1])));
        Assert.Matches(@"^b -?\d\.\d{4}, \d+\.\d\d deg - (gap \d-\d|trapped), \d+ bounces?$", set.Paths[0].Summary);

        Assert.Single(Find(p, best.X, best.Y, max: 1).Paths);
        var none = Find(p, -500, 3);
        Assert.Equal((0, 0, ""), (none.Count, none.Paths.Count, none.Gates));
    }

    [Fact]
    public void Pointer_To_Pixel_Follows_Client_Size_And_Turn()
    {
        Assert.Equal((10, 20), BilliardRayPicker.FramePixel(10, 20, W, H, W, H));
        // A client half the size of the frame, and one twice as large.
        Assert.Equal((21, 41), BilliardRayPicker.FramePixel(10, 20, W / 2, H / 2, W, H));
        Assert.Equal((5, 10), BilliardRayPicker.FramePixel(10, 20, 2 * W, 2 * H, W, H));
        // Turned: the camera's own input map gives the same world point, within the pixel.
        const double zoom = 1.4, cx = 0.3, cy = -0.2, turn = 37;
        double pitch = ViewCamera.PixelPitch(W, H, zoom);
        foreach (var (x, y) in new[] { (12, 9), (60, 44), (33, 51) })
        {
            var (px, py) = BilliardRayPicker.FramePixel(x, y, W, H, W, H, turn);
            var (ox, oy) = ViewTurn.ToPlane(x - W / 2.0, y - H / 2.0, turn);
            var (wx, wy) = BilliardRaysCalculator.WorldAt(px, py, W, H, cx, cy, zoom);
            Assert.InRange(wx - (cx + ox * pitch), -0.51 * pitch, 0.51 * pitch);
            Assert.InRange(wy + (cy + oy * pitch), -0.51 * pitch, 0.51 * pitch);
        }
    }

    // A panel whose look-ups run at once, or wait in Queue when it is given.
    private static BilliardRayInsetViewModel Inset(FractalParameters p, Func<(double Cx, double Cy, double Zoom)> view,
        Queue<Action>? queue = null, Func<bool>? flat = null, List<(double, double)>? asked = null) => new()
    {
        GetScene = () => BilliardRayInspector.Scene(p, null),
        TraceAtPointer = (_, _, _, _) => null,
        CanTracePointer = () => false,
        PrepareRays = (x, y, w, h) =>
        {
            if (flat?.Invoke() == false) return null;
            asked?.Add((x, y));
            var v = view();
            var (px, py) = BilliardRayPicker.FramePixel(x, y, w, h, W, H);
            return () => BilliardRayPicker.Find(p, null, px, py, W, H, v.Cx, v.Cy, v.Zoom);
        },
        RetraceRays = set => BilliardRayPicker.Retrace(p, null, set),
        RunLookup = (work, done) => { if (queue == null) done(work()); else queue.Enqueue(() => done(work())); },
    };

    private static PointerInput At(int x, int y, bool ctrl = false)
        => new(x, y, W, H, ctrl ? PointerButton.Left : PointerButton.None, ctrl ? InputModifiers.Control : InputModifiers.None);

    private static (int X, int Y) Lit(FractalParameters p)
    {
        for (int y = H / 3; y < H; y++) for (int x = W / 3; x < W; x++) if (Find(p, x, y, max: 0).Count > 4) return (x, y);
        throw new InvalidOperationException("no lit pixel");
    }

    [Fact]
    public void Pins_Keep_Their_Launches_Through_Pans_Zooms_And_Changes()
    {
        var p = Params(rays: 4000);
        var view = (Cx: 0.0, Cy: 0.0, Zoom: 0.6);
        var vm = Inset(p, () => view);
        vm.Refresh();
        var (x, y) = Lit(p);
        Assert.True(vm.Pin(At(x, y, ctrl: true)));
        var pinned = Assert.Single(vm.RayPins);
        Assert.Empty(vm.Pins);
        Assert.StartsWith("A  " + pinned.Count + " rays", vm.Status);

        view = (0.7, 0.3, 5.0);
        vm.Refresh();
        Assert.Equal(pinned.Paths.Select(q => q.Launch), vm.RayPins[0].Paths.Select(q => q.Launch));
        Assert.Equal(pinned.Paths.SelectMany(q => q.Points), vm.RayPins[0].Paths.SelectMany(q => q.Points));

        // Other mirrors: the same launches, new paths.
        p.BilliardDiskRadius *= 0.8;
        vm.Refresh();
        Assert.Equal(pinned.Paths.Select(q => q.Launch), vm.RayPins[0].Paths.Select(q => q.Launch));
        Assert.NotEqual(pinned.Paths.SelectMany(q => q.Points), vm.RayPins[0].Paths.SelectMany(q => q.Points));

        // Only the newest sets are kept.
        view = (0.0, 0.0, 0.6);
        p.BilliardDiskRadius /= 0.8;
        for (int i = 0; i < BilliardRayInsetViewModel.MaxPins + 2; i++) Assert.True(vm.Pin(At(x, y, ctrl: true)));
        Assert.Equal(BilliardRayInsetViewModel.MaxPins, vm.RayPins.Count);
        // An empty pixel pins nothing, so the press is left to the pan.
        Assert.False(vm.Pin(At(-300, 5, ctrl: true)));
        Assert.Equal(BilliardRayInsetViewModel.MaxPins, vm.RayPins.Count);
        vm.ClearPins();
        Assert.Empty(vm.RayPins);
    }

    [Fact]
    public void One_Look_Up_At_A_Time_And_The_Newest_Pointer_Wins()
    {
        var p = Params();
        var queue = new Queue<Action>();
        var asked = new List<(double, double)>();
        var vm = Inset(p, () => (0, 0, 0.6), queue, asked: asked);
        vm.Refresh();
        for (int i = 0; i < 50; i++) vm.OnHover(At(i, 20));
        Assert.Single(queue);
        Assert.Equal(new[] { (0.0, 20.0) }, asked);
        queue.Dequeue()();
        Assert.Single(queue);                 // the 48 in between are dropped
        queue.Dequeue()();
        Assert.Empty(queue);
        Assert.Equal(new[] { (0.0, 20.0), (49.0, 20.0) }, asked);
        Assert.Equal(Find(p, 49, 20).Count, vm.HoverRays!.Count);
    }

    [Fact]
    public void Text_Keeps_Its_Height_And_Says_When_It_Cannot_Look()
    {
        var p = Params(rays: 4000);
        bool flat = true;
        var vm = Inset(p, () => (0, 0, 0.6), flat: () => flat);
        vm.Refresh();
        Assert.StartsWith(BilliardRayInsetViewModel.RaysHintText, vm.Status);
        int lines = vm.Status.Split('\n').Length;
        var (x, y) = Lit(p);
        vm.OnHover(At(x, y));
        Assert.StartsWith("Hover  " + vm.HoverRays!.Count + " rays", vm.Status);
        Assert.Contains(vm.HoverRays.Paths[0].Summary, vm.Status);
        Assert.Equal(lines, vm.Status.Split('\n').Length);
        vm.OnHover(At(-300, 5));
        Assert.StartsWith("Hover  " + BilliardRayInsetViewModel.RaysNoneText, vm.Status);
        Assert.Equal(lines, vm.Status.Split('\n').Length);
        flat = false;
        vm.OnHover(At(x, y));
        Assert.Null(vm.HoverRays);
        Assert.StartsWith(BilliardRayInsetViewModel.RaysNotFlatText, vm.Status);
    }
}
