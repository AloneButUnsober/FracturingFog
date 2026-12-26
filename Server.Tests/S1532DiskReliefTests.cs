// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Linq;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Models;
using FracturingFog.Rendering.Lighting;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

// #1532 — Billiard Rays mirrors as solid shapes in the relief height field. The expected heights
// come from the shapes' own geometry (a half sphere: height^2 + distance^2 = radius^2) and from a
// render without the option, not from the calculator's profile function.
public class S1532DiskReliefTests
{
    private const int W = 120, H = 90;

    private static FractalParameters Params(BilliardRayMode mode = BilliardRayMode.Paths) => new()
    {
        BilliardRaysCount = 2000, BilliardRaysAngleCount = 3, BilliardRaysAngle = 90, BilliardRaysMode = mode, BilliardMaxBounces = 40,
    };

    private static BilliardRaysCalculator Render(FractalParameters p, double zoom = 0.6, double cx = 0, double cy = 0)
    {
        var c = new BilliardRaysCalculator(W, H) { FractalParameters = p, Zoom = zoom, CenterX = cx, CenterY = cy };
        c.Calculate(TestContext.Current.CancellationToken);
        return c;
    }

    // Shape height as a fraction, at distance d from the centre of a disk of radius r.
    private static double Shape(BilliardDiskProfile profile, double d, double r)
    {
        if (profile == BilliardDiskProfile.Cylinder) return 1;
        double rim = profile == BilliardDiskProfile.Dome ? r : 0.3 * r, flat = r - rim;
        if (d <= flat) return 1;
        return Math.Sqrt(Math.Max(0, rim * rim - (d - flat) * (d - flat))) / rim;
    }

    [Theory]
    [InlineData(BilliardDiskProfile.Dome, BilliardRayMode.Paths, 0.6, 0.0, 0.0)]
    [InlineData(BilliardDiskProfile.Dome, BilliardRayMode.Crossings, 1.4, 0.5, -0.4)]
    [InlineData(BilliardDiskProfile.Cylinder, BilliardRayMode.DivergenceOverPaths, 0.6, 0.0, 0.0)]
    [InlineData(BilliardDiskProfile.Rounded, BilliardRayMode.Both, 0.9, -0.3, 0.2)]
    public void Disks_Take_Their_Shape_And_Nothing_Else_Changes(BilliardDiskProfile profile, BilliardRayMode mode, double zoom, double cx, double cy)
    {
        var p = Params(mode);
        var plain = Render(p, zoom, cx, cy);
        p.BilliardRaysDiskRelief = true; p.BilliardRaysDiskHeight = 2.5; p.BilliardRaysDiskProfile = profile;
        var raised = Render(p, zoom, cx, cy);
        Assert.Equal(plain.ColorBuffer, raised.ColorBuffer);
        Assert.Equal(plain.Density, raised.Density);
        Assert.Equal(plain.CrossCount, raised.CrossCount);

        var scene = BilliardScene.Build(p);
        double full = 2.5 * plain.SmoothBuffer.Max();
        Assert.True(full > 0);
        int inside = 0, outside = 0;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                var (wx, wy) = BilliardRaysCalculator.WorldAt(x, y, W, H, cx, cy, zoom);
                double want = double.NaN;
                for (int k = 0; k < scene.DiskCount; k++)
                {
                    double d = Math.Sqrt(Math.Pow(wx - scene.DiskX(k), 2) + Math.Pow(wy - scene.DiskY(k), 2));
                    if (d <= scene.DiskR(k)) want = Shape(profile, d, scene.DiskR(k)) * full;
                }
                int i = y * W + x;
                if (double.IsNaN(want)) { Assert.Equal(plain.SmoothBuffer[i], raised.SmoothBuffer[i]); outside++; }
                else { Assert.Equal(want, raised.SmoothBuffer[i], 1e-5); inside++; }
            }
        Assert.True(inside > 500 && outside > 500, $"{inside} / {outside}");
    }

    [Fact]
    public void Disks_Stand_Without_Rays_And_Bad_Heights_Are_Limited()
    {
        var p = Params();
        p.BilliardRaysProgress = 0;   // no ray in view: heights are multiples of 1
        p.BilliardRaysDiskRelief = true;
        p.BilliardRaysDiskProfile = BilliardDiskProfile.Cylinder;
        Assert.Equal(3f, Render(p).SmoothBuffer.Max());
        p.BilliardRaysDiskHeight = 1e9;
        Assert.Equal(20f, Render(p).SmoothBuffer.Max());
        p.BilliardRaysDiskHeight = double.NaN;
        Assert.Equal(0f, Render(p).SmoothBuffer.Max());
    }

    [Fact]
    public void Relief_Keeps_The_Whole_Disk_Above_The_Ground()
    {
        var p = Params();
        p.Relief2DEnabled = true; p.Relief2DRaymarch = true;
        p.BilliardRaysDiskRelief = true;
        // A close view, where the disks fill much of the frame.
        var c = Render(p, zoom: 1.6);
        // The measured ground would lie inside the disks ...
        var measured = HeightfieldRaymarch2D.MeasureHeightNormalization(c.SmoothBuffer, W, H, p);
        Assert.True(measured!.Value.Baseline > 0.2, $"baseline {measured.Value.Baseline}: this view does not show the problem");
        // ... so the relief gets a field whose ground is 0, with the same curve heights.
        foreach (var curve in new[] { HeightCurve2D.Log, HeightCurve2D.Linear, HeightCurve2D.Sqrt })
        {
            p.Relief2DHeightCurve = curve;
            var field = ReliefHeightField.For(c, c.SmoothBuffer, null, W * H, W, H, p);
            Assert.Equal(0.0, HeightfieldRaymarch2D.MeasureHeightNormalization(field, W, H, p)!.Value.Baseline);
            var heights = PhysicalHeight.Decode(field, W * H);
            for (int i = 0; i < W * H; i += 7)
            {
                double s = c.SmoothBuffer[i];
                Assert.Equal(curve switch { HeightCurve2D.Linear => s, HeightCurve2D.Sqrt => Math.Sqrt(1 + s) - 1, _ => Math.Log(1 + s) }, heights[i], 1e-5);
            }
        }
    }

    [Fact]
    public void Other_Fractals_And_The_Option_Off_Are_Left_Alone()
    {
        var p = Params();
        p.Relief2DEnabled = true; p.Relief2DRaymarch = true;
        var c = Render(p);
        Assert.Same(c.SmoothBuffer, ReliefHeightField.For(c, c.SmoothBuffer, null, W * H, W, H, p));
        p.BilliardRaysDiskRelief = true;   // left on from an earlier Billiard Rays view
        var other = new ChaoticBilliardCalculator(W, H) { FractalParameters = p, Zoom = 1 };
        other.Calculate(TestContext.Current.CancellationToken);
        var same = ReliefHeightField.For(other, other.SmoothBuffer, null, W * H, W, H, p);
        Assert.Same(other.SmoothBuffer, same);
        Assert.False(PhysicalHeight.IsEncoded(same, p));
        // The flat hillshade has no measured ground, so it reads the heights as they are.
        p.Relief2DRaymarch = false;
        Assert.Same(c.SmoothBuffer, ReliefHeightField.For(c, c.SmoothBuffer, null, W * H, W, H, p));
    }

    [Fact]
    public void Settings_Reach_Regions_Batch_And_The_Panel()
    {
        var p = Params();
        var vm = new FractalParamsViewModel(FractalType.BilliardRays, p);
        Assert.False(vm.BilliardRaysDiskRelief);
        vm.BilliardRaysDiskRelief = true;
        vm.BilliardRaysDiskHeight = 99;
        Assert.Equal(20.0, p.BilliardRaysDiskHeight);
        vm.BilliardRaysDiskHeight = 1.75;
        vm.BilliardRaysDiskProfile = BilliardDiskProfile.Rounded;

        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
        {
            Fractal = FractalType.BilliardRays, Parameters = p,
            FamilyParams = RegionFractalParams.Snapshot(FractalType.BilliardRays, p)!.ToKeyValues(),
        });
        Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var o, out var err), err);
        var q = new FractalParameters();
        RegionFractalParams.FromKeyValues(o.Params, FractalType.BilliardRays, out var perr)!.ApplyTo(q);
        Assert.Null(perr);
        q = q.Clone();
        Assert.Equal((true, 1.75, BilliardDiskProfile.Rounded), (q.BilliardRaysDiskRelief, q.BilliardRaysDiskHeight, q.BilliardRaysDiskProfile));
    }
}
