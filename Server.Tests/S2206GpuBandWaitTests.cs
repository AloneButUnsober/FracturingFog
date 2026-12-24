// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2206 — the D3D11 deep band wait never sleeps longer than the work queued behind the
// band (the kernel itself is Windows-only: --gpugateprobe checks its frames).

using FracturingFog.Rendering;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2206GpuBandWaitTests
{
    // Windows' default clock tick, the longest Thread.Sleep(1) may take.
    private const double TickMs = 15.625;

    [Fact]
    public void A_sleep_never_outlasts_the_queued_work()
    {
        for (double q = 0; q < 200; q += 0.05)
            foreach (bool timer in new[] { true, false })
            {
                double sleep = GpuBandWaits.For(timer, q) switch
                {
                    GpuBandWait.Spin => 0,
                    GpuBandWait.Short => GpuBandWaits.ShortSleepMs * 2,   // a late wake-up
                    _ => TickMs,
                };
                Assert.True(sleep <= q, $"timer {timer}, {q:F2} ms queued: sleeps {sleep} ms");
            }
    }

    [Theory]
    // An RTX 5080's 1080p frame at 2,048 iterations: 7 bands of 0.17 ms behind the one waited for.
    [InlineData(true, 7 * 0.17, GpuBandWait.Spin)]
    [InlineData(false, 7 * 0.17, GpuBandWait.Spin)]
    // The same card at 4,096 iterations (1.8 ms bands): a timer sleep, not a core spun for 250 ms.
    [InlineData(true, 7 * 1.8, GpuBandWait.Short)]
    [InlineData(false, 7 * 1.8, GpuBandWait.Spin)]
    // A GT 710's 9 ms bands, four behind.
    [InlineData(true, 4 * 9.0, GpuBandWait.Short)]
    [InlineData(false, 4 * 9.0, GpuBandWait.Tick)]
    // Nothing behind it (the timed bands, the last band).
    [InlineData(true, 0, GpuBandWait.Spin)]
    [InlineData(false, 0, GpuBandWait.Spin)]
    public void The_wait_follows_the_queue(bool timer, double queuedMs, GpuBandWait expected)
        => Assert.Equal(expected, GpuBandWaits.For(timer, queuedMs));
}
