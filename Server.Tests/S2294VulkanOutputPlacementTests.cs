// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2294 — where VulkanBufferPlacement.Auto keeps a discrete GPU's frame outputs. #1228
// kept them in host-cached memory (faster on a GT 710); on an RTX 5080 the shader's
// writes across PCIe set a ~30-40 ms floor per 7 M-pixel frame, and with the outputs
// in VRAM Vulkan tracked D3D11. Auto now measures both layouts once per device
// (VulkanOutputPlacement) and stores the choice. Checked:
//   • the rule: VRAM only when it beats host by MinGain; a missing or failed
//     measurement keeps host;
//   • the store: a choice survives a reload (a new process), unknown keys have none,
//     a damaged file reads as empty, the file is under the test data root;
//   • on whatever Vulkan device the host has (skipped without one): with the test
//     pin lifted, the first Auto kernel measures, picks by the rule from its own
//     timings and stores it; a second Auto kernel takes the stored choice without
//     measuring; the pinned layouts never measure and say where their outputs are;
//     on a discrete card the VRAM the kernel holds after a frame matches its choice,
//     and Auto's frame is byte-identical to the host-outputs frame.

using System;
using System.IO;
using System.Linq;
using FracturingFog.Abstractions;
using FracturingFog.Models;
using FracturingFog.Rendering.Vulkan;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(MandelbrotGpuStaticsCollection.Name)]   // writes VulkanOutputPlacement.ProcessOverride
public sealed class S2294VulkanOutputPlacementTests : IDisposable
{
    private readonly bool? _savedOverride = VulkanOutputPlacement.ProcessOverride;

    public void Dispose()
    {
        VulkanOutputPlacement.ProcessOverride = _savedOverride;
        VulkanOutputPlacement.ForgetLoadedStore();
    }

    // ── the rule and the store ───────────────────────────────────────────────

    [Theory]
    [InlineData(35.0, 2.0, true)]      // an RTX 5080's host-write floor against VRAM + copy
    [InlineData(3.22, 4.55, false)]    // the GT 710 (2026-12-19): the copy costs more than it saves
    [InlineData(10.0, 9.5, false)]     // under MinGain: the tie stays host
    [InlineData(11.0, 10.0, true)]     // exactly MinGain
    [InlineData(double.NaN, 1.0, false)]
    [InlineData(10.0, double.PositiveInfinity, false)]
    [InlineData(0.0, 0.0, false)]
    public void Vram_Only_When_It_Beats_Host_By_MinGain(double hostMs, double vramMs, bool vram)
        => Assert.Equal(vram, VulkanOutputPlacement.Choose(hostMs, vramMs));

    [Fact]
    public void A_Choice_Survives_A_Reload_And_A_Damaged_File_Reads_Empty()
    {
        Assert.StartsWith(Path.GetFullPath(AppDataPaths.Root), Path.GetFullPath(VulkanOutputPlacement.StorePath));   // never the user's
        string a = VulkanOutputPlacement.Key("vulkan|test-a|0000:0001|00000001");
        string b = VulkanOutputPlacement.Key("vulkan|test-b|0000:0002|00000001");
        VulkanOutputPlacement.Store(a, true, 35, 2);
        VulkanOutputPlacement.Store(b, false, 3.2, 4.6);
        VulkanOutputPlacement.ForgetLoadedStore();   // a new process: the file is re-read
        Assert.True(VulkanOutputPlacement.Stored(a));
        Assert.False(VulkanOutputPlacement.Stored(b));
        Assert.Null(VulkanOutputPlacement.Stored(VulkanOutputPlacement.Key("vulkan|unknown|0000:0003|00000001")));
        Assert.Contains(VulkanOutputPlacement.RuleVersion, a);   // a new rule re-measures

        File.WriteAllText(VulkanOutputPlacement.StorePath, "{ not json");
        VulkanOutputPlacement.ForgetLoadedStore();
        Assert.Null(VulkanOutputPlacement.Stored(a));
        VulkanOutputPlacement.Store(a, true, 35, 2);   // the next store rewrites it
        VulkanOutputPlacement.ForgetLoadedStore();
        Assert.True(VulkanOutputPlacement.Stored(a));
        File.Delete(VulkanOutputPlacement.StorePath);
    }

    // ── on a Vulkan device ───────────────────────────────────────────────────

    private static VulkanComputeKernel Kernel(VulkanBufferPlacement p)
    {
        var k = VulkanComputeKernel.TryCreateWithOwnContext(p);
        if (k is null) Assert.Skip("no Vulkan device on this host");
        return k;
    }

    private const int W = 192, H = 128, N = W * H;

    private static (int[] It, float[] Sm, float[] Zr, float[] Zi) Frame(VulkanComputeKernel k)
    {
        var it = new int[N]; var sm = new float[N]; var zr = new float[N]; var zi = new float[N];
        k.Run(W, H, -0.743643887037151, 0.13182590420533, 0.004 / W, 1000, 4.0, it, sm, zr, zi, new float[N], new float[N]);
        return (it, sm, zr, zi);
    }

    [Fact]
    public void Auto_Measures_Once_Per_Device_And_Then_Takes_The_Stored_Choice()
    {
        VulkanOutputPlacement.ProcessOverride = null;
        if (File.Exists(VulkanOutputPlacement.StorePath)) File.Delete(VulkanOutputPlacement.StorePath);
        VulkanOutputPlacement.ForgetLoadedStore();

        bool first;
        bool canStage;
        using (var k = Kernel(VulkanBufferPlacement.Auto))
        {
            using (var probe = Kernel(VulkanBufferPlacement.DeviceOutputs)) canStage = probe.OutputsInVram;
            int before = VulkanOutputPlacement.MeasureRuns;
            first = k.OutputsInVram;
            if (!canStage)
            {
                // Unified memory: nothing is staged, so nothing is measured.
                Assert.Equal(before, VulkanOutputPlacement.MeasureRuns);
                Assert.False(first);
                return;
            }
            Assert.Equal(before + 1, VulkanOutputPlacement.MeasureRuns);
            Assert.NotNull(VulkanOutputPlacement.LastMeasurement);
            var m = VulkanOutputPlacement.LastMeasurement!.Value;
            Assert.Equal(VulkanOutputPlacement.Choose(m.HostMs, m.DeviceMs), m.Vram);
            Assert.Equal(m.Vram, first);
            Assert.True(m.HostMs > 0 && m.DeviceMs > 0, $"timings {m.HostMs} / {m.DeviceMs}");
            Assert.Equal(first, VulkanOutputPlacement.Stored(m.Key));
        }

        VulkanOutputPlacement.ForgetLoadedStore();   // a new process
        using (var k = Kernel(VulkanBufferPlacement.Auto))
        {
            int before = VulkanOutputPlacement.MeasureRuns;
            Assert.Equal(first, k.OutputsInVram);
            Assert.Equal(before, VulkanOutputPlacement.MeasureRuns);
        }
    }

    [Fact]
    public void Pinned_Layouts_Never_Measure_And_Say_Where_Their_Outputs_Are()
    {
        VulkanOutputPlacement.ProcessOverride = null;
        int before = VulkanOutputPlacement.MeasureRuns;
        using (var k = Kernel(VulkanBufferPlacement.DeviceOutputs)) _ = k.OutputsInVram;   // true on a discrete card, false on unified memory
        using (var k = Kernel(VulkanBufferPlacement.HostOutputs)) Assert.False(k.OutputsInVram);
        using (var k = Kernel(VulkanBufferPlacement.HostOnly)) Assert.False(k.OutputsInVram);
        Assert.Equal(before, VulkanOutputPlacement.MeasureRuns);
    }

    [Fact]
    public void The_Vram_A_Kernel_Holds_Matches_Its_Choice_And_The_Frames_Agree()
    {
        // Under the test pin and lifted to each answer: Auto follows the choice it reports.
        var reference = default((int[] It, float[] Sm, float[] Zr, float[] Zi));
        using (var k = Kernel(VulkanBufferPlacement.HostOutputs)) reference = Frame(k);
        long frameBytes = 32L * N;
        foreach (bool pin in new[] { false, true })
        {
            VulkanOutputPlacement.ProcessOverride = pin;
            using var k = Kernel(VulkanBufferPlacement.Auto);
            var f = Frame(k);
            Assert.True(f.It.AsSpan().SequenceEqual(reference.It) && f.Sm.AsSpan().SequenceEqual(reference.Sm)
                        && f.Zr.AsSpan().SequenceEqual(reference.Zr) && f.Zi.AsSpan().SequenceEqual(reference.Zi),
                        $"auto ({(pin ? "VRAM" : "host")} outputs) frame differs from host-outputs");
            bool vram = k.OutputsInVram;
            if (vram) Assert.True(k.ResidentDeviceLocalBytes >= frameBytes - 4L * N, $"VRAM outputs but {k.ResidentDeviceLocalBytes} B in VRAM");
            else Assert.True(k.ResidentDeviceLocalBytes < frameBytes / 2, $"host outputs but {k.ResidentDeviceLocalBytes} B in VRAM");
            if (!pin) Assert.False(vram);
        }
    }
}
