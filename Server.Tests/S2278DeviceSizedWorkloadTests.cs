// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2278 — DeviceSizedWorkload, with a synthetic baseline (milliseconds proportional to pixels),
// so the sizing and the inconclusive outcome are checked without a fast device.

using System.Collections.Generic;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2278DeviceSizedWorkloadTests
{
    [Fact]
    public void A_Slow_Device_Keeps_The_Starting_Frame()
    {
        int calls = 0;
        var fit = DeviceSizedWorkload.Size(256, 192, 8_000_000, (w, h) => { calls++; return 60; }, _ => { });
        Assert.Equal((256, 192, true), (fit.W, fit.H, fit.Reached));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void A_Fast_Device_Grows_The_Frame_Until_The_Floor_Keeping_The_Aspect()
    {
        var sizes = new List<(int, int)>();
        // 0.7 ms at 256x192, linear in pixels: 30 ms needs ~43x the pixels, a factor of 6.5+.
        var fit = DeviceSizedWorkload.Size(256, 192, 8_000_000, (w, h) => { sizes.Add((w, h)); return 0.7 * w * h / (256.0 * 192); }, _ => { });
        Assert.True(fit.Reached);
        Assert.True(fit.BaselineMs >= DeviceSizedWorkload.FloorMs);
        Assert.Equal((2048, 1536), (fit.W, fit.H));   // factor 8: factor 6 gives 25.2 ms
        Assert.Equal(new[] { (256, 192), (384, 288), (512, 384), (768, 576), (1024, 768), (1536, 1152), (2048, 1536) }, sizes);
        foreach (var (w, h) in sizes) Assert.Equal(256 * h, 192 * w);
    }

    [Fact]
    public void A_Device_Too_Fast_At_The_Largest_Size_Is_Inconclusive_With_The_Numbers()
    {
        var fit = DeviceSizedWorkload.Size(256, 192, 2_000_000, (w, h) => 1e-6 * w * h, _ => { });
        Assert.False(fit.Reached);
        Assert.Equal((1536, 1152), (fit.W, fit.H));   // the largest size under 2 M pixels
        string m = fit.Inconclusive("off");
        Assert.Contains("inconclusive", m);
        Assert.Contains("1536x1152", m);
        Assert.Contains("1.8 ms", m);
        Assert.Contains("30 ms floor", m);
    }
}
