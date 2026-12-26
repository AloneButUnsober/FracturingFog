// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

// #1524 — the Sweep motion on Billiard Rays: the rays arrive over the leg.
public class S1524RayRevealTests
{
    private static FractalParameters Params(BilliardRayMode mode) => new()
    {
        BilliardRaysCount = 960, BilliardRaysAngleCount = 1, BilliardRaysMode = mode, BilliardMaxBounces = 40,
    };

    private static BilliardRaysCalculator Calc(FractalParameters p)
        => new(96, 72) { FractalParameters = p, Zoom = 0.6 };

    // The live leg's frames (batches of one render) against the headless leg's (a render per frame).
    [Theory]
    [InlineData(BilliardRayMode.Paths, 1.0)]
    [InlineData(BilliardRayMode.Crossings, 1.0)]
    [InlineData(BilliardRayMode.Escaped, 1.0)]
    [InlineData(BilliardRayMode.Paths, 0.75)]
    public void Live_Batches_Match_Headless_Frames_And_End_On_The_Normal_Render(BilliardRayMode mode, double authored)
    {
        var p = Params(mode);
        p.BilliardRaysProgress = authored;
        var normal = Calc(p);
        normal.Calculate(TestContext.Current.CancellationToken);

        int batches = VideoMotionPlan.RayRevealBatches(1.0);
        Assert.Equal(16, batches);
        var live = Calc(p);
        var frames = new List<uint[]>();
        live.ProgressiveBatchesOverride = batches;
        live.OnBatchComposited = (_, _) => frames.Add(live.ColorBuffer.ToArray());
        live.Calculate(TestContext.Current.CancellationToken);
        Assert.Equal(batches, frames.Count);
        Assert.Equal(normal.ColorBuffer, frames[^1]);
        Assert.NotEqual(normal.ColorBuffer, frames[batches / 2]);

        for (int k = 1; k <= batches; k++)
        {
            var q = p.Clone();
            q.BilliardRaysProgress = VideoMotionPlan.RayRevealProgress(authored, k / (double)batches);
            var c = Calc(q);
            c.Calculate(TestContext.Current.CancellationToken);
            Assert.Equal(c.ColorBuffer, frames[k - 1]);
        }
    }

    [Fact]
    public void Sweep_Picks_The_Reveal_And_Auto_Still_Zooms()
    {
        Assert.Equal(VideoMotionKind.Sweep, VideoMotionPlan.Resolve(FractalType.BilliardRays, VideoMotionMode.Sweep, out var note));
        Assert.Null(note);
        Assert.Equal(VideoMotionKind.Zoom, VideoMotionPlan.Resolve(FractalType.BilliardRays, VideoMotionMode.Auto, out _));
        Assert.Equal(FractalType.BilliardRays, Assert.Single(Enum.GetValues<FractalType>(), FractalMotionCapabilities.SupportsVideoRayReveal));
        Assert.Equal(0.0, VideoMotionPlan.RayRevealProgress(0.8, 0));
        Assert.Equal(0.8, VideoMotionPlan.RayRevealProgress(0.8, 1));
        Assert.Equal(240, VideoMotionPlan.RayRevealBatches(1000));
    }
}
