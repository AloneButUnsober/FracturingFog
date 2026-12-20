// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2274 / #1327 — the Vulkan black hole, Cosmic Web volume, froxel volume, ODE, relief
// raymarch and User System volume kernels allocate through the shared VulkanBuffers (the
// #1228 placement): inputs in VRAM behind staging, GPU-only buffers (ODE state, froxel
// volume and history) in VRAM, the ODE running count in VRAM behind a readback twin,
// outputs host-cached or staged. FF_VULKAN_MEMORY=host is the layout they had before.
// Checked on whatever Vulkan device the host has (skipped without one):
//   • each kernel gives byte-identical output in every layout, against the host layout,
//     over two different inputs on one kernel (a stale staging copy, a missed upload or
//     readback shows up as a difference). Not vacuous: the two inputs give different
//     outputs, and each output carries data. The ODE kernel's exit times are the one
//     exception: they move by ~1e-12 relative from run to run in any one layout, because
//     the pass budget follows the clock and a resumed pass is not bit-exact (measured on a
//     GT 710: two host-layout runs differ on 6 of 4,000 Poincare-section items, at most
//     5.8e-12). Exits are compared exactly and times to 1e-9;
//   • on a discrete card (host-visible memory off the device-local heap) the host layout
//     holds no VRAM, the others do, and staging the outputs holds more than not;
//   • Auto stages these kernels' outputs as the device's stored choice says (#2294).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using FracturingFog;
using FracturingFog.Calculators.Gpu;
using FracturingFog.CosmicWeb;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Lighting;
using FracturingFog.Rendering.Vulkan;
using FracturingFog.Scattering;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(MandelbrotGpuStaticsCollection.Name)]   // writes VulkanOutputPlacement.ProcessOverride
public sealed class S2274VulkanKernelPlacementTests : IDisposable
{
    private readonly bool? _savedOverride = VulkanOutputPlacement.ProcessOverride;
    public void Dispose() => VulkanOutputPlacement.ProcessOverride = _savedOverride;

    private static readonly VulkanBufferPlacement[] Layouts =
    {
        VulkanBufferPlacement.HostOnly, VulkanBufferPlacement.Auto,
        VulkanBufferPlacement.HostOutputs, VulkanBufferPlacement.DeviceOutputs,
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // One run: the outputs as bytes (per input), the VRAM the kernel's buffers peaked at, and
    // (ODE) the exit times compared to a tolerance rather than bit for bit.
    private sealed record Run(VulkanBufferPlacement Layout, List<byte[]> Outputs, long PeakVram, List<double[]>? Times = null);

    private static byte[] Bytes<T>(T[] a) where T : struct => MemoryMarshal.AsBytes(a.AsSpan()).ToArray();

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    /// <summary>Discrete = the host-visible memory the old layout used is off the device-local
    /// heap; null without a Vulkan device.</summary>
    private static bool? Discrete()
    {
        VulkanContext? ctx = null;
        try
        {
            ctx = VulkanContext.CreateInstance();
            if (ctx.EnumerateDevices().Count == 0) return null;
            ctx.CreateComputeDevice();
            uint all = uint.MaxValue;
            uint hostType = VulkanHostMemory.FindType(ctx.Vk, ctx.PhysicalDevice, all, readback: true);
            return VulkanHostMemory.FindDeviceLocalType(ctx.Vk, ctx.PhysicalDevice, all) != null
                   && !VulkanHostMemory.IsOnDeviceLocalHeap(ctx.Vk, ctx.PhysicalDevice, hostType);
        }
        catch { return null; }
        finally { ctx?.Dispose(); }
    }

    /// <summary>Every layout against the host layout, and the VRAM each holds.</summary>
    private static void AssertLayouts(string kernel, Func<VulkanBufferPlacement, Run?> run)
    {
        var runs = new List<Run>();
        foreach (var layout in Layouts)
        {
            var r = run(layout);
            if (r is null) Assert.Skip("no Vulkan device on this host");
            runs.Add(r);
        }
        var host = runs[0];
        Assert.Equal(2, host.Outputs.Count);
        Assert.False(host.Outputs[0].AsSpan().SequenceEqual(host.Outputs[1]), $"{kernel}: precondition: the two inputs give the same output");
        foreach (var o in host.Outputs)   // ODE: the exits are a few gates; the times carry the data
            Assert.True(o.Distinct().Count() > (host.Times is null ? 8 : 1), $"{kernel}: precondition: an output without data");
        if (host.Times is not null)
            foreach (var tm in host.Times)
                Assert.True(tm.Distinct().Count() > 8, $"{kernel}: precondition: exit times without data");
        foreach (var r in runs.Skip(1))
            for (int i = 0; i < host.Outputs.Count; i++)
            {
                Assert.True(r.Outputs[i].AsSpan().SequenceEqual(host.Outputs[i]),
                    $"{kernel}: {r.Layout} differs from the host layout on input {i}");
                if (host.Times is null) continue;
                double[] a = host.Times[i], b = r.Times![i];
                Assert.Equal(a.Length, b.Length);
                for (int q = 0; q < a.Length; q++)
                    Assert.True(Math.Abs(a[q] - b[q]) <= 1e-9 * Math.Max(1.0, Math.Abs(a[q])),
                        $"{kernel}: {r.Layout} time {b[q]} against the host layout's {a[q]} (input {i}, item {q})");
            }

        if (Discrete() != true) return;   // unified memory: nothing is staged
        var by = runs.ToDictionary(r => r.Layout, r => r.PeakVram);
        Assert.Equal(0, by[VulkanBufferPlacement.HostOnly]);
        Assert.True(by[VulkanBufferPlacement.HostOutputs] > 0, $"{kernel}: host-outputs keeps nothing in VRAM");
        Assert.True(by[VulkanBufferPlacement.DeviceOutputs] > by[VulkanBufferPlacement.HostOutputs],
            $"{kernel}: device-outputs ({by[VulkanBufferPlacement.DeviceOutputs]} B) holds no more VRAM than host-outputs ({by[VulkanBufferPlacement.HostOutputs]} B)");
        Assert.True(by[VulkanBufferPlacement.Auto] > 0, $"{kernel}: auto keeps nothing in VRAM");
    }

    // ── black hole ──

    private const int BhW = 64, BhH = 40;

    private static BlackHoleGpuParams BhParams(double zoom)
    {
        var p = new FractalParameters();
        var scene = BlackHoleShadowCalculator.Scene.Build(p, zoom, BlackHoleShadowCalculator.PixelPitch(BhW, BhH, zoom));
        return BlackHoleShadowGpuCalculator.ParamsFor(scene, BhW, BhH, 0, 0, zoom);
    }

    [Fact]
    public void Black_Hole_Is_The_Same_In_Every_Layout()
    {
        var inputs = new[] { BhParams(BlackHoleShadowCalculator.DefaultZoom), BhParams(BlackHoleShadowCalculator.DefaultZoom * 3) };
        AssertLayouts("black hole", layout =>
        {
            using var k = BlackHoleVulkanKernel.TryCreateWithOwnContext(layout);
            if (k is null) return null;
            Assert.Equal(layout, k.Placement);
            var outs = new List<byte[]>();
            foreach (var gp in inputs)
            {
                var o = k.Trace(gp, single: true, Ct);   // fp32: every Vulkan device has it
                Assert.True(o != null, k.LastError);
                outs.Add(Concat(Bytes(o!.Packed), Bytes(o.Data)));
            }
            return new Run(layout, outs, k.PeakDeviceLocalBytes);
        });
    }

    // ── Cosmic Web volume ──

    [Fact]
    public void Cosmic_Web_Volume_Is_The_Same_In_Every_Layout()
    {
        var p = new FractalParameters
        {
            CosmicWebGenerator = CosmicWebGenerator.Zeldovich, CosmicWebGrid = 32, CosmicWebGrowth = 1.2, CosmicWebSeed = 5,
            CosmicWebVolumeGrid = 64, CosmicWebVolumeSmoothing = 0.5, CosmicWebVolumeOpacity = 15, CosmicWebVolumeBrightness = 20, CosmicWebGamma = 0.5,
        };
        var grids = new List<CosmicWebDensityGrid>();
        foreach (int seed in new[] { 5, 11 })
        {
            p.CosmicWebSeed = seed;
            var pts = CosmicWebCalculator.PointsFor(p, Ct);
            grids.Add(CosmicWebCalculator.VolumeGridFor(pts, p, Ct));
        }
        var lut = VolumeRaymarch.BakeLut(new HsvPalette());
        var cam = CosmicWebCalculator.CameraFor(p, 1.0, 160, 100);
        AssertLayouts("Cosmic Web volume", layout =>
        {
            using var k = CosmicWebVolumeVulkanKernel.TryCreateWithOwnContext(layout);
            if (k is null) return null;
            Assert.Equal(layout, k.Placement);
            var outs = new List<byte[]>();
            foreach (var grid in grids)   // the second grid replaces the uploaded one
            {
                var vp = CosmicWebCalculator.VolumeParamsFor(p, cam, grid.Grid, 0xFF000000u);
                var f = k.Render(vp, grid, lut, Ct);
                Assert.True(f != null, k.LastError);
                outs.Add(Concat(Bytes(f!.Colour), Bytes(f.Depth)));
            }
            return new Run(layout, outs, k.PeakDeviceLocalBytes);
        });
    }

    // ── User System volume ──

    [Fact]
    public void User_System_Volume_Is_The_Same_In_Every_Layout()
    {
        var region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == "User System Volume - Duffing over Damping");
        var p = new FractalParameters();
        region.Params!.ApplyTo(p);
        p.UserSysVolumeGrid = 32;
        var grid = UserSystemVolumeCalculator.GridFor(p, Ct);
        Assert.Null(grid.Error);
        var colours = grid.Colours(UserSystemCalculator.ColourFn(new HsvPalette(), 256, UserSystemScene.Build(p)));
        var cover = UserSystemFateVolume.Coverage(grid, p.UserSysVolumeShow, p.UserSysVolumeFate);
        var field = UserSystemVolumeCalculator.FieldFor(grid.Grid, colours, cover);
        Assert.NotNull(field);
        var views = new List<CosmicWebVolumeParams>();
        foreach (var (theta, phi, zoom) in new[] { (0.6, 1.1, region.Zoom), (2.4, 0.5, 1.6) })
        {
            p.UserSysVolumeCameraTheta = theta; p.UserSysVolumeCameraPhi = phi;
            views.Add(UserSystemVolumeCalculator.ParamsFor(p, UserSystemVolumeCalculator.CameraFor(p, zoom, 160, 100), grid.Grid, 0xFF101820u));
        }
        AssertLayouts("User System volume", layout =>
        {
            using var k = UserSystemVolumeVulkanKernel.TryCreateWithOwnContext(layout);
            if (k is null) return null;
            Assert.Equal(layout, k.Placement);
            var outs = new List<byte[]>();
            foreach (var vp in views)   // the second view reuses the uploaded field
            {
                var f = k.Render(vp, field!, Ct);
                Assert.True(f != null, k.LastError);
                outs.Add(Concat(Bytes(f!.Colour), Bytes(f.Depth)));
            }
            return new Run(layout, outs, k.PeakDeviceLocalBytes);
        });
    }

    // ── ODE (resumable passes: the state carried in VRAM, the running count read back) ──

    [Fact]
    public void Ode_Is_The_Same_In_Every_Layout()
    {
        const int w = 96, h = 64;
        var jobs = new List<(HenonHeilesScene Scene, List<int> Items, Func<int, (double, double)> View)>();
        foreach (var name in new[] { "Henon-Heiles - Exit Basins", "Henon-Heiles - Poincare Section" })
        {
            var region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == name);
            var p = new FractalParameters();
            region.Params!.ApplyTo(p);
            var scene = HenonHeilesScene.Build(p);
            (double, double) View(int i) => HenonHeilesCalculator.PlaneAt(i % w + 0.5, i / w + 0.5, w, h, region.CenterX, region.CenterY, region.Zoom);
            var items = new List<int>();
            var s = new double[4];
            for (int i = 0; i < w * h; i++)
            {
                var (a, b) = View(i);
                if (scene.LaunchState(a, b, s) && s[0] * s[0] + s[1] * s[1] <= 4.0) items.Add(i);
            }
            jobs.Add((scene, items, View));
        }
        AssertLayouts("ODE", layout =>
        {
            using var k = OdeVulkanKernel.TryCreateWithOwnContext(layout);
            if (k is null) return null;
            Assert.Equal(layout, k.Placement);
            bool single = !k.SupportsDouble;
            var outs = new List<byte[]>();
            var times = new List<double[]>();
            foreach (var (scene, items, view) in jobs)
            {
                var o = HenonHeilesGpu.Trace(k, scene, items, view, single, Ct);
                Assert.True(o != null, k.LastError);
                outs.Add(Bytes(o!.Select(x => (int)x.Exit).ToArray()));
                times.Add(o.Select(x => x.Time).ToArray());
            }
            return new Run(layout, outs, k.PeakDeviceLocalBytes, times);
        });
    }

    // ── relief raymarch + froxel volume (the representative relief frame and a turned one) ──

    private const int RW = 160, RH = 112;

    private static RaymarchGroupShapes.Scene[] ReliefScenes()
    {
        var turned = RaymarchGroupShapes.Params();
        turned.Relief2DCameraAzimuthDeg = 140;
        return new[] { RaymarchGroupShapes.Capture(RW, RH), RaymarchGroupShapes.Capture(RW, RH, turned) };
    }

    [Fact]
    public void Relief_Raymarch_Is_The_Same_In_Every_Layout()
    {
        var scenes = ReliefScenes();
        AssertLayouts("relief", layout =>
        {
            using var k = ReliefRaymarchVulkanKernel.TryCreateWithOwnContext(layout);
            if (k is null) return null;
            Assert.Equal(layout, k.Placement);
            var outs = new List<byte[]>();
            foreach (var s in scenes)
            {
                var col = new uint[RW * RH];
                var nrm = new float[RW * RH * 3];
                var dep = new float[RW * RH];
                k.Run(s.Relief, s.Field, s.Keep, s.Albedo, col, nrm, dep);
                outs.Add(Concat(Bytes(col), Bytes(nrm), Bytes(dep)));
            }
            return new Run(layout, outs, k.PeakDeviceLocalBytes);
        });
    }

    [Fact]
    public void Froxel_Volume_Is_The_Same_In_Every_Layout()
    {
        var scenes = ReliefScenes();
        AssertLayouts("froxel", layout =>
        {
            using var k = FroxelVolumeVulkanKernel.TryCreateWithOwnContext(layout);
            if (k is null) return null;
            Assert.Equal(layout, k.Placement);
            var outs = new List<byte[]>();
            foreach (var s in scenes)
            {
                // Temporal: the second frame of each scene blends the history the first left in VRAM.
                var dst = new uint[RW * RH];
                k.Composite(s.Froxel, s.Beauty, s.Depth, RW, RH, dst, feedback: 0.5);
                k.Composite(s.Froxel, s.Beauty, s.Depth, RW, RH, dst, feedback: 0.5);
                outs.Add(Bytes(dst));
            }
            return new Run(layout, outs, k.PeakDeviceLocalBytes);
        });
    }

    // ── Auto takes the device's stored output choice (#2294) ──

    [Fact]
    public void Auto_Stages_The_Outputs_As_The_Stored_Choice_Says()
    {
        if (Discrete() is not bool discrete) { Assert.Skip("no Vulkan device on this host"); return; }
        if (!discrete) Assert.Skip("unified memory: nothing is staged");
        var s = ReliefScenes()[0];
        long Peak(bool vram)
        {
            VulkanOutputPlacement.ProcessOverride = vram;
            using var k = ReliefRaymarchVulkanKernel.TryCreateWithOwnContext(VulkanBufferPlacement.Auto)!;
            k.Run(s.Relief, s.Field, s.Keep, s.Albedo, new uint[RW * RH], new float[RW * RH * 3], new float[RW * RH]);
            return k.PeakDeviceLocalBytes;
        }
        long host = Peak(false), vram = Peak(true);
        // The colour and AOV outputs: 4 + 16 bytes a pixel.
        Assert.True(vram - host >= 20L * RW * RH, $"auto with the outputs in VRAM holds {vram} B, with them on the host {host} B");
    }
}
