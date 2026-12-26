// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

// #1522 — which crossings count when Escaped mode classes a ray. The check is a brute-force
// search over all pairs of legs, with the exclusion worked out here from the disk list alone
// (distance to a circle; which circle a leg's end lies on), not from the calculator's helpers.
public class S1522EscapeRuleTests
{
    private const int W = 90, H = 70;

    private static FractalParameters Params(BilliardEscapeRule rule, double distance = 0.1, BilliardRaySweep sweep = BilliardRaySweep.BSweep,
                                            int window = 15, int rays = 700, int maxBounces = 6) => new()
    {
        BilliardRaysCount = rays, BilliardRaysAngleCount = 3, BilliardRaysAngle = 31, BilliardRaysMinBounces = 1,
        BilliardRaysSweep = sweep, BilliardRaysMode = BilliardRayMode.Escaped, BilliardRaysCrossingWindow = window,
        BilliardRaysEscapedColour = BilliardEscapedColour.Grey, BilliardMaxBounces = maxBounces,
        BilliardRaysEscapeRule = rule, BilliardRaysEscapeDistance = distance,
    };

    private static BilliardRaysCalculator Render(FractalParameters p, double zoom = 0.6, double cx = 0, double cy = 0)
    {
        var c = new BilliardRaysCalculator(W, H) { FractalParameters = p, Zoom = zoom, CenterX = cx, CenterY = cy, RecordCrossings = true };
        c.Calculate(TestContext.Current.CancellationToken);
        return c;
    }

    private sealed record Ray(List<BilliardPoint> Path, int Gate);

    private static List<Ray> Rays(FractalParameters p, BilliardScene scene)
    {
        var rays = new List<Ray>();
        foreach (var l in BilliardRaysCalculator.BuildSweep(p, scene))
        {
            var path = new List<BilliardPoint>();
            var o = BilliardRaysCalculator.Launch(scene, l, path);
            if (o.Valid && o.Bounces >= p.BilliardRaysMinBounces && path.Count >= 2) rays.Add(new(path, o.GateId));
        }
        return rays;
    }

    // Distance from the nearest disk surface, in radii of that disk.
    private static double SurfaceRadii(BilliardScene s, double x, double y)
        => Enumerable.Range(0, s.DiskCount).Min(d => (Math.Sqrt(Math.Pow(x - s.DiskX(d), 2) + Math.Pow(y - s.DiskY(d), 2)) - s.DiskR(d)) / s.DiskR(d));

    // The disk whose circle a point is on, or -1.
    private static int OnDisk(BilliardScene s, BilliardPoint q)
    {
        for (int d = 0; d < s.DiskCount; d++)
            if (Math.Abs(Math.Sqrt(Math.Pow(q.X - s.DiskX(d), 2) + Math.Pow(q.Y - s.DiskY(d), 2)) - s.DiskR(d)) < 1e-9) return d;
        return -1;
    }

    private static bool Meet(BilliardPoint a, BilliardPoint b, BilliardPoint c, BilliardPoint d, out double x, out double y)
    {
        static double Orient(BilliardPoint p, BilliardPoint q, BilliardPoint r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        double o1 = Orient(a, b, c), o2 = Orient(a, b, d), o3 = Orient(c, d, a), o4 = Orient(c, d, b);
        x = y = 0;
        if (!(o1 * o2 < 0 && o3 * o4 < 0)) return false;
        double t = o1 / (o1 - o2);
        x = c.X + t * (d.X - c.X); y = c.Y + t * (d.Y - c.Y);
        return true;
    }

    private static bool Counts(FractalParameters p, BilliardScene s, BilliardPoint a, BilliardPoint b, BilliardPoint c, BilliardPoint d, double x, double y)
    {
        if (p.BilliardRaysEscapeRule == BilliardEscapeRule.AwayFromMirrors) return SurfaceRadii(s, x, y) > p.BilliardRaysEscapeDistance;
        if (p.BilliardRaysEscapeRule != BilliardEscapeRule.NonAdjacentLegs) return true;
        int from1 = OnDisk(s, a), to1 = OnDisk(s, b), from2 = OnDisk(s, c), to2 = OnDisk(s, d);
        return !(to1 >= 0 && to1 == from2) && !(from1 >= 0 && from1 == to2);
    }

    private static List<BilliardRayClass> BruteForce(FractalParameters p)
    {
        var scene = BilliardScene.Build(p);
        var rays = Rays(p, scene);
        var classes = new List<BilliardRayClass>();
        for (int r = 0; r < rays.Count; r++)
        {
            if (rays[r].Gate < 0) { classes.Add(BilliardRayClass.Trapped); continue; }
            bool crossed = false;
            var a = rays[r].Path;
            for (int q = Math.Max(0, r - p.BilliardRaysCrossingWindow); q < r && !crossed; q++)
            {
                var b = rays[q].Path;
                for (int i = 1; i < a.Count && !crossed; i++)
                    for (int j = 1; j < b.Count && !crossed; j++)
                        crossed = Meet(a[i - 1], a[i], b[j - 1], b[j], out double x, out double y)
                               && Counts(p, scene, a[i - 1], a[i], b[j - 1], b[j], x, y);
            }
            classes.Add(crossed ? BilliardRayClass.Crossing : BilliardRayClass.Escaped);
        }
        return classes;
    }

    [Theory]
    [InlineData(BilliardEscapeRule.All, 0.1, BilliardRaySweep.BSweep)]
    [InlineData(BilliardEscapeRule.AwayFromMirrors, 0.02, BilliardRaySweep.BSweep)]
    [InlineData(BilliardEscapeRule.AwayFromMirrors, 0.5, BilliardRaySweep.AngleSweep)]
    [InlineData(BilliardEscapeRule.AwayFromMirrors, 0.1, BilliardRaySweep.PhaseSpace)]
    [InlineData(BilliardEscapeRule.NonAdjacentLegs, 0.1, BilliardRaySweep.BSweep)]
    [InlineData(BilliardEscapeRule.NonAdjacentLegs, 0.1, BilliardRaySweep.PointSource)]
    [InlineData(BilliardEscapeRule.NonAdjacentLegs, 0.1, BilliardRaySweep.PhaseSpace)]
    public void Classes_Match_A_Brute_Force_Search(BilliardEscapeRule rule, double distance, BilliardRaySweep sweep)
    {
        var p = Params(rule, distance, sweep, maxBounces: 3);
        var expect = BruteForce(p);
        Assert.Contains(BilliardRayClass.Escaped, expect);
        Assert.Contains(BilliardRayClass.Crossing, expect);
        Assert.Equal(expect, Render(p).RayClasses);
        // The class belongs to the ray, not the view.
        Assert.Equal(expect, Render(p, zoom: 4.0, cx: 1.9, cy: -1.4).RayClasses);
    }

    [Theory]
    [InlineData(BilliardGeometry.ThreeDisk, 6)]
    [InlineData(BilliardGeometry.HexLattice, 40)]
    public void Many_Rays_Across_Chunks_And_Window_Edges_Match(BilliardGeometry geometry, int maxBounces)
    {
        foreach (var rule in new[] { BilliardEscapeRule.AwayFromMirrors, BilliardEscapeRule.NonAdjacentLegs })
        {
            var p = Params(rule, 0.2, window: 7, rays: 9000, maxBounces: maxBounces);
            p.BilliardGeometry = geometry;
            if (geometry == BilliardGeometry.HexLattice) { p.BilliardDiskCount = 19; p.BilliardDiskRadius = 0.2; }
            Assert.Equal(BruteForce(p), Render(p).RayClasses);
        }
    }

    [Fact]
    public void The_Default_Keeps_Every_Crossing_And_Only_Classes_Change()
    {
        Assert.Equal(BilliardEscapeRule.All, new FractalParameters().BilliardRaysEscapeRule);
        var all = Render(Params(BilliardEscapeRule.All));
        foreach (var rule in new[] { BilliardEscapeRule.AwayFromMirrors, BilliardEscapeRule.NonAdjacentLegs })
        {
            var c = Render(Params(rule));
            Assert.Equal(all.CrossCount, c.CrossCount);
            Assert.Equal(all.CrossSum, c.CrossSum);
            Assert.Equal(all.LastCrossings, c.LastCrossings);
            Assert.Equal(all.LastTrappedRays, c.LastTrappedRays);
            // Leaving crossings out can only turn crossing rays into escaped ones.
            Assert.True(c.LastEscapedRays > all.LastEscapedRays, $"{rule}: {c.LastEscapedRays} vs {all.LastEscapedRays}");
            Assert.Equal(all.LastRaysDrawn, c.LastEscapedRays + c.LastCrossingRays + c.LastTrappedRays);
            for (int r = 0; r < all.RayClasses.Count; r++)
                if (all.RayClasses[r] == BilliardRayClass.Escaped) Assert.Equal(BilliardRayClass.Escaped, c.RayClasses[r]);
        }
    }

    [Fact]
    public void Ignored_Crossings_Are_Near_A_Mirror_And_Counted_Ones_Are_Not()
    {
        var p = Params(BilliardEscapeRule.AwayFromMirrors, 0.3);
        var scene = BilliardScene.Build(p);
        var c = Render(p);
        int near = 0, far = 0;
        for (int r = 0; r < c.RayClasses.Count; r++)
        {
            var own = c.Crossings.Where(x => !x.IsSelf && x.Current == r).ToList();
            if (c.RayClasses[r] == BilliardRayClass.Escaped) { Assert.All(own, x => Assert.True(SurfaceRadii(scene, x.X, x.Y) <= 0.3 + 1e-9)); near += own.Count; }
            if (c.RayClasses[r] == BilliardRayClass.Crossing) { Assert.Contains(own, x => SurfaceRadii(scene, x.X, x.Y) > 0.3 - 1e-9); far++; }
        }
        Assert.True(near > 20 && far > 20, $"{near} / {far}");
    }

    [Fact]
    public void Distance_Is_Limited_And_Never_Breaks_The_Render()
    {
        var zero = Render(Params(BilliardEscapeRule.AwayFromMirrors, 0.0));
        Assert.Equal(zero.RayClasses, Render(Params(BilliardEscapeRule.AwayFromMirrors, -5)).RayClasses);
        Assert.Equal(zero.RayClasses, Render(Params(BilliardEscapeRule.AwayFromMirrors, double.NaN)).RayClasses);
        Assert.Equal(zero.RayClasses, Render(Params(BilliardEscapeRule.All)).RayClasses);
        // The whole play circle is within ten radii: nothing counts.
        Assert.Equal(0, Render(Params(BilliardEscapeRule.AwayFromMirrors, 1e9)).LastCrossingRays);
    }

    [Fact]
    public void Settings_Reach_Batch_Through_The_Command_Builder()
    {
        var p = Params(BilliardEscapeRule.AwayFromMirrors, 0.237);
        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
        {
            Fractal = FractalType.BilliardRays, Parameters = p,
            FamilyParams = RegionFractalParams.Snapshot(FractalType.BilliardRays, p)!.ToKeyValues(),
        });
        Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var o, out var err), err);
        var q = new FractalParameters();
        RegionFractalParams.FromKeyValues(o.Params, FractalType.BilliardRays, out var perr)!.ApplyTo(q);
        Assert.Null(perr);
        Assert.Equal((BilliardEscapeRule.AwayFromMirrors, 0.237), (q.BilliardRaysEscapeRule, q.BilliardRaysEscapeDistance));
        var copy = q.Clone();
        Assert.Equal((BilliardEscapeRule.AwayFromMirrors, 0.237), (copy.BilliardRaysEscapeRule, copy.BilliardRaysEscapeDistance));
    }

    [Fact]
    public void Panel_Shows_The_Distance_Only_Where_It_Applies()
    {
        var p = new FractalParameters();
        var vm = new FractalParamsViewModel(FractalType.BilliardRays, p);
        Assert.False(vm.RaysShowsEscapeDistance);
        vm.BilliardRaysEscapeRule = BilliardEscapeRule.AwayFromMirrors;
        Assert.False(vm.RaysShowsEscapeDistance);
        vm.BilliardRaysMode = BilliardRayMode.Escaped;
        Assert.True(vm.RaysShowsEscapeDistance);
        vm.BilliardRaysEscapeDistance = 99;
        Assert.Equal(10.0, p.BilliardRaysEscapeDistance);
        vm.BilliardRaysEscapeRule = BilliardEscapeRule.NonAdjacentLegs;
        Assert.False(vm.RaysShowsEscapeDistance);
        Assert.Equal(BilliardEscapeRule.NonAdjacentLegs, p.BilliardRaysEscapeRule);
    }
}
