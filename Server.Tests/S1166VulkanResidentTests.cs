// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1166 — VulkanComputeKernel counts the device memory its buffers hold (the
// bench's Resident column). Checked against what the escape-time frame
// allocates: 7 buffers, 32 B per pixel plus the 80 B params and 4 B per row,
// each rounded up to the driver's alignment; the count follows a resize down and
// returns to 0 on dispose. Skipped without a Vulkan device. Where the kernel keeps its
// outputs in VRAM (#2294: measured per device, an RTX 5080 does) each output has a
// host-visible twin the count includes, so both placements are fixed and checked here.

using System;
using FracturingFog.Rendering.Vulkan;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1166VulkanResidentTests
{
    private const long Slack = 7 * 64 * 1024;   // per-buffer alignment / granularity

    // 32 B per pixel of outputs, twice when they are staged, plus the params and row buffers
    // (host-visible: 80 B + 4 B per row).
    private static long Requested(int w, int h, bool staged) => 80 + 4L * h + (staged ? 64L : 32L) * w * h;

    private static void Frame(VulkanComputeKernel k, int w, int h)
    {
        int n = w * h;
        k.Run(w, h, -0.5, 0, 3.5 / w, 64, 4.0, new int[n], new float[n], new float[n], new float[n],
            new float[n], new float[n]);
    }

    [Theory]
    [InlineData(VulkanBufferPlacement.HostOnly)]
    [InlineData(VulkanBufferPlacement.DeviceOutputs)]
    public void The_Count_Is_What_The_Frame_Buffers_Hold(VulkanBufferPlacement placement)
    {
        var k = VulkanComputeKernel.TryCreateWithOwnContext(placement);
        if (k is null) Assert.Skip("no Vulkan device on this host");
        try
        {
            Assert.Equal(0, k.ResidentBytes);
            bool staged = k.OutputsInVram;   // false on unified memory whatever the placement
            Assert.False(staged && placement == VulkanBufferPlacement.HostOnly);

            Frame(k, 640, 480);
            long big = k.ResidentBytes;
            Assert.InRange(big, Requested(640, 480, staged), Requested(640, 480, staged) + (staged ? 2 : 1) * Slack);
            Assert.InRange(k.ResidentDeviceLocalBytes, 0, big);

            Frame(k, 160, 120);   // smaller frame: the buffers are re-created
            long small = k.ResidentBytes;
            Assert.InRange(small, Requested(160, 120, staged), Requested(160, 120, staged) + (staged ? 2 : 1) * Slack);

            Frame(k, 160, 120);   // same size: nothing new
            Assert.Equal(small, k.ResidentBytes);
        }
        finally { k.Dispose(); }
        Assert.Equal(0, k.ResidentBytes);
        Assert.Equal(0, k.ResidentDeviceLocalBytes);
    }
}
