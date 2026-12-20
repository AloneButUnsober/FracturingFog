// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2302 — the shallow band target per device (ShallowBandBudget.TargetFor).
// A band waits for its slowest pixel, so a big frame at a high cap paid one pixel's
// whole run per band on an RTX 5080 (cap-100k whole set, 3072x2304: 6 bands 39.8 ms,
// one band 11.8 ms). Windows starts a TDR only when the GPU can neither finish nor
// preempt its task within the timeout, so a device whose compute work the OS can
// preempt at an instruction boundary takes PreemptibleTargetBandMs; every other
// granularity, and an unknown one, keeps TargetBandMs. Checked:
//   • the target: instruction → 1000 ms, DMA buffer / dispatch / thread group / thread /
//     unknown → 100 ms; FF_SHALLOW_BAND_MS's value wins, clamped to [10, 1500] ms, and a
//     value that is not a number is ignored;
//   • the budget follows the target: a calibration or an observed frame sets it to
//     TargetMs of the best rate;
//   • PreemptionOfLuid: unknown without the hook or when it throws;
//   • on the Vulkan device (skipped without one): its LUID; a kernel takes its target from
//     the hook's answer for that LUID (stand-in hooks: the test assembly has no DXGI);
//     with the instruction target a 1080p frame runs in fewer bands, its bytes those of
//     the 100 ms kernel's frame.

using System;
using FracturingFog.Interefaces;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Vulkan;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(MandelbrotGpuStaticsCollection.Name)]   // writes ShallowBandBudget.PreemptionForLuid
public sealed class S2302BandTargetTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(ShallowBandBudget.PreemptInstruction, ShallowBandBudget.PreemptibleTargetBandMs)]
    [InlineData(ShallowBandBudget.PreemptThread, ShallowBandBudget.TargetBandMs)]
    [InlineData(ShallowBandBudget.PreemptThreadGroup, ShallowBandBudget.TargetBandMs)]
    [InlineData(ShallowBandBudget.PreemptDispatch, ShallowBandBudget.TargetBandMs)]
    [InlineData(ShallowBandBudget.PreemptDmaBuffer, ShallowBandBudget.TargetBandMs)]
    [InlineData(ShallowBandBudget.PreemptUnknown, ShallowBandBudget.TargetBandMs)]
    [InlineData(17, ShallowBandBudget.TargetBandMs)]
    public void The_Target_Follows_The_Preemption_Granularity(int granularity, double expected)
    {
        Assert.Equal(expected, ShallowBandBudget.TargetFor(granularity, null));
        Assert.Equal(expected, ShallowBandBudget.TargetFor(granularity, " "));
        Assert.Equal(expected, ShallowBandBudget.TargetFor(granularity, "fast"));   // not a number: ignored
        Assert.Equal(expected, ShallowBandBudget.TargetFor(granularity, "NaN"));
    }

    [Fact]
    public void The_Setting_Wins_Within_Its_Range()
    {
        Assert.Equal(250, ShallowBandBudget.TargetFor(ShallowBandBudget.PreemptDmaBuffer, "250"));
        Assert.Equal(250.5, ShallowBandBudget.TargetFor(ShallowBandBudget.PreemptInstruction, "250.5"));   // invariant culture
        Assert.Equal(ShallowBandBudget.MinTargetBandMs, ShallowBandBudget.TargetFor(ShallowBandBudget.PreemptInstruction, "1"));
        Assert.Equal(ShallowBandBudget.MaxTargetBandMs, ShallowBandBudget.TargetFor(ShallowBandBudget.PreemptDmaBuffer, "60000"));
        Assert.True(ShallowBandBudget.MaxTargetBandMs < 2000, "the setting may not reach the 2 s watchdog");
        Assert.True(ShallowBandBudget.PreemptibleTargetBandMs <= 1000, "half the watchdog, in case the preemption does not happen");
    }

    [Fact]
    public void The_Budget_Is_The_Target_Of_The_Best_Rate()
    {
        if (!ShallowBandBudget.Enabled) Assert.Skip("FF_SHALLOW_ADAPTIVE=0: the fixed budget");
        const long key = 42;
        const double rate = 2.5e10;   // steps per second, a fast GPU's
        foreach (double target in new[] { ShallowBandBudget.TargetBandMs, ShallowBandBudget.PreemptibleTargetBandMs, 250.0 })
        {
            var b = new ShallowBandBudget { TargetMs = target };
            long budget = b.Calibrated(key, 1 << 20, rate);
            Assert.Equal((long)Math.Min(rate * target / 1000.0, ShallowBandBudget.Ceiling), budget);

            // An observed frame climbs to the same target (MaxGrowth per frame).
            var o = new ShallowBandBudget { TargetMs = target };
            long next = 0;
            for (int i = 0; i < 12; i++) next = o.Observe(key, rate * 0.05, 50);   // 50 ms at the rate
            Assert.Equal((long)Math.Min(rate * target / 1000.0, ShallowBandBudget.Ceiling), next);
        }
        Assert.Equal(ShallowBandBudget.TargetBandMs, new ShallowBandBudget().TargetMs);   // a budget nobody set
    }

    [Fact]
    public void An_Unset_Or_Failing_Hook_Means_Unknown()
    {
        var saved = ShallowBandBudget.PreemptionForLuid;
        try
        {
            ShallowBandBudget.PreemptionForLuid = null;
            Assert.Equal(ShallowBandBudget.PreemptUnknown, ShallowBandBudget.PreemptionOfLuid(0x1310A));
            ShallowBandBudget.PreemptionForLuid = _ => throw new InvalidOperationException("no DXGI");
            Assert.Equal(ShallowBandBudget.PreemptUnknown, ShallowBandBudget.PreemptionOfLuid(0x1310A));
            ShallowBandBudget.PreemptionForLuid = l => l == 0x1310A ? ShallowBandBudget.PreemptInstruction : ShallowBandBudget.PreemptUnknown;
            Assert.Equal(ShallowBandBudget.PreemptInstruction, ShallowBandBudget.PreemptionOfLuid(0x1310A));
            Assert.Equal(ShallowBandBudget.PreemptUnknown, ShallowBandBudget.PreemptionOfLuid(0x2EF19008));
        }
        finally { ShallowBandBudget.PreemptionForLuid = saved; }
    }

    // ── the Vulkan device ────────────────────────────────────────────────────

    private static VulkanComputeKernel Device()
    {
        var k = VulkanComputeKernel.TryCreateWithOwnContext();
        if (k is null) Assert.Skip("no Vulkan device on this host");
        return k;
    }

    // A kernel created with the hook answering `granularity` for its LUID.
    private static VulkanComputeKernel DeviceAnswering(int granularity, out long luid)
    {
        var k = Device();
        luid = 0;
        if (k.DeviceLuid is not long l) { k.Dispose(); Assert.Skip("the Vulkan device reports no LUID (deviceLUIDValid false)"); return null!; }
        luid = l;
        ShallowBandBudget.PreemptionForLuid = x => x == l ? granularity : ShallowBandBudget.PreemptUnknown;
        return k;
    }

    [Fact]
    public void A_Vulkan_Kernel_Takes_The_Target_Of_The_Adapter_With_Its_Luid()
    {
        var saved = ShallowBandBudget.PreemptionForLuid;
        try
        {
            using (var k = DeviceAnswering(ShallowBandBudget.PreemptInstruction, out long luid))
            {
                output.WriteLine($"{k.DeviceName}: LUID {luid:X16}");
                Assert.NotEqual(0, luid);
                Assert.Equal(ShallowBandBudget.PreemptInstruction, k.ComputePreemption);
                Assert.Equal(ShallowBandBudget.TargetFor(ShallowBandBudget.PreemptInstruction), k.ShallowBandTargetMs);
                Assert.Equal(k.ShallowBandTargetMs, k.ShallowBudget.TargetMs);
            }
            using (var k = DeviceAnswering(ShallowBandBudget.PreemptDmaBuffer, out _))
            {
                Assert.Equal(ShallowBandBudget.PreemptDmaBuffer, k.ComputePreemption);
                Assert.Equal(ShallowBandBudget.TargetFor(ShallowBandBudget.PreemptDmaBuffer), k.ShallowBudget.TargetMs);
            }
            ShallowBandBudget.PreemptionForLuid = null;   // no hook (a test run, a non-Windows build): unknown
            using (var k = Device())
            {
                Assert.Equal(ShallowBandBudget.PreemptUnknown, k.ComputePreemption);
                Assert.Equal(ShallowBandBudget.TargetFor(ShallowBandBudget.PreemptUnknown), k.ShallowBudget.TargetMs);
            }
        }
        finally { ShallowBandBudget.PreemptionForLuid = saved; }
    }

    private const int W = 1920, H = 1080, N = W * H, MaxIter = 4000;
    private const double Cx = -1.7548776662466927, Cy = 0.0, Span = 0.04;   // the period-3 minibrot (#1481's frame)

    private sealed class Frame
    {
        public readonly int[] It = new int[N];
        public readonly float[] Sm = new float[N], Zr = new float[N], Zi = new float[N], Dr = new float[N], Di = new float[N];
        public int Bands;
        public long Budget;
    }

    private static Frame Render(VulkanComputeKernel k)
    {
        var f = new Frame();
        k.SetPalette(null);
        k.Run(W, H, Cx, Cy, Span / W, MaxIter, 4.0, f.It, f.Sm, f.Zr, f.Zi, f.Dr, f.Di);
        f.Bands = k.LastShallowBandCount;
        f.Budget = k.LastShallowBandBudget;
        return f;
    }

    private static string? FirstDifference(Frame a, Frame b)
    {
        for (int i = 0; i < N; i++)
        {
            if (a.It[i] != b.It[i]) return $"iter at ({i % W}, {i / W})";
            foreach (var (x, y, n) in new[] { (a.Sm, b.Sm, "smooth"), (a.Zr, b.Zr, "zr"), (a.Zi, b.Zi, "zi"), (a.Dr, b.Dr, "dr"), (a.Di, b.Di, "di") })
                if (BitConverter.SingleToInt32Bits(x[i]) != BitConverter.SingleToInt32Bits(y[i])) return $"{n} at ({i % W}, {i / W})";
        }
        return null;
    }

    [Fact]
    public void The_Preemptible_Target_Runs_A_Frame_In_Fewer_Bands_With_The_Same_Bytes()
    {
        if (!ShallowBandBudget.Enabled) Assert.Skip("FF_SHALLOW_ADAPTIVE=0: the fixed budget");
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ShallowBandBudget.TargetEnvName)))
            Assert.Skip($"{ShallowBandBudget.TargetEnvName} is set in this process");
        var saved = ShallowBandBudget.PreemptionForLuid;
        try
        {
            // One kernel, one calibration: both targets read the same measured rate (two kernels
            // calibrating apart read different rates when other tests share the GPU).
            // #1481's frame: 8.3e9 iteration-pixels at the cap; a GT 710 runs it in ~0.3 s in all.
            using var k = DeviceAnswering(ShallowBandBudget.PreemptDmaBuffer, out _);
            Assert.Equal(ShallowBandBudget.TargetBandMs, k.ShallowBudget.TargetMs);
            Render(k);   // calibrates the shader
            var coarse = Render(k);
            long key = ShallowBandBudget.Key(MandelbrotKernelSource.VariantKey(0, GpuPeriodicity.Mode), null, false, k.LastFrameWavefront);
            Assert.Equal(coarse.Budget, k.ShallowBudget.Current(key));

            // The instruction target: observed frames climb to it (MaxGrowth per frame).
            k.ShallowBudget.TargetMs = ShallowBandBudget.PreemptibleTargetBandMs;
            k.ShallowBudget.ForceSample = true;
            try { for (int i = 0; i < 4; i++) Render(k); }
            finally { k.ShallowBudget.ForceSample = null; }
            var fine = Render(k);
            double best = k.ShallowBudget.BestRate(key);   // steps per second, the calibration's included
            long floor = k.ShallowBudget.FloorOf(key);
            output.WriteLine($"best rate {best:0.00e0} steps/s, floor {floor:0.00e0}; 100 ms: {coarse.Bands} band(s) at {coarse.Budget:0.00e0}; " +
                             $"1000 ms: {fine.Bands} band(s) at {fine.Budget:0.00e0}");
            Assert.True(best > 0, "no rate measured");
            // Each budget is its target's worth of the best rate, within [floor, ceiling].
            Assert.True(coarse.Budget <= Math.Max(floor, best * ShallowBandBudget.TargetBandMs / 1000.0) * 1.0001 + 1, $"100 ms budget {coarse.Budget:0.00e0}");
            Assert.True(fine.Budget <= Math.Max(floor, Math.Min(ShallowBandBudget.Ceiling, best * ShallowBandBudget.PreemptibleTargetBandMs / 1000.0)) * 1.0001 + 1,
                        $"1000 ms budget {fine.Budget:0.00e0}");
            Assert.True(fine.Budget >= coarse.Budget, $"budget {fine.Budget:0.00e0} < {coarse.Budget:0.00e0}");
            Assert.True(fine.Bands <= coarse.Bands, $"{fine.Bands} bands > {coarse.Bands}");
            if (coarse.Bands > 1 && fine.Budget >= 2 * coarse.Budget)
                Assert.True(fine.Bands < coarse.Bands, $"{fine.Bands} bands, as many as at 100 ms");
            Assert.Null(FirstDifference(fine, coarse));
        }
        finally { ShallowBandBudget.PreemptionForLuid = saved; }
    }
}
