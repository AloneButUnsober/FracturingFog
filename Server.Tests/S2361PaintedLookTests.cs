// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2361 — the Painted themes are their overflow: a brightness up to 1.35 packed without a clamp.
// These hold that look against a well-meant clamp. The GPU side is in S2028GpuDeepShadeTests.

using System;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2361PaintedLookTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Painted_Wraps_Its_Bright_Channel(bool reversed)
    {
        IColorMap map = reversed ? new PaintedReversed() : new Painted();
        // Hue 0 (red), distance 0: 1.35 * 255 = 344, which wraps to 88. Clamped it would be 255.
        int c = map.Map(0f, 0f, 1000);
        Assert.Equal(88, (c >> 16) & 255);
        // Far from the set the brightness is below 1 and nothing wraps.
        Assert.Equal(89, (map.Map(0f, 100f, 1000) >> 16) & 255);
        // Between them, the brightest unwrapped red.
        Assert.InRange((map.Map(0f, 9f, 1000) >> 16) & 255, 250, 255);
    }

    [Fact]
    public void Pastelly_Has_The_Same_Colour_At_Distance_Zero_As_Next_To_It()
    {
        var map = new Pastelly();
        for (float s = 0.5f; s < 200f; s += 0.7f)
        {
            int at = map.Map(s, 0f, 1000), near = map.Map(s, 1e-4f, 1000);
            for (int k = 0; k < 24; k += 8)
                Assert.InRange(((at >> k) & 255) - ((near >> k) & 255), -1, 1);
        }
    }
}
