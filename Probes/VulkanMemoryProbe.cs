// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2274 / #1327: --vkmemprobe [W H]. Every Vulkan compute kernel that #2274 moved onto the
// shared VulkanBuffers placement, timed in each layout on this machine's Vulkan device:
//   host            every buffer host-visible (FF_VULKAN_MEMORY=host, the layout before #2274)
//   auto            inputs and GPU-only buffers in VRAM; outputs where the device's stored
//                   escape-time choice puts them (#2294; host-cached if never measured)
//   host-outputs    inputs in VRAM, outputs host-cached (the #1228 layout)
//   device-outputs  inputs and outputs in VRAM, outputs copied out after the dispatch
// Frames (W x H, default 960 x 600, the #2274 table's size):
//   - User System volume: the fate grid traced through the GPU ODE route on the Vulkan ODE
//     kernel in fp32 (the "ODE trace" rows of #2274), 64^3; then the fate raymarch of it;
//   - Cosmic Web volume raymarch, Zeldovich preset, 128^3;
//   - black hole trace, fp32;
//   - relief raymarch and froxel volume on the representative relief scene at 1920 x 1080
//     (#1327 asks for 1080p).
// Per layout: the first frame (pipeline compile, uploads) and the best of three after it,
// wall time, plus the GPU stage times where the kernel has timestamps (relief, froxel); and
// every layout's output checked byte for byte against the host layout's.
// Exit 0 = pass or SKIP; 1 = a layout's output differs from the host layout's, or a run failed.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using FracturingFog.Calculators.Gpu;
using FracturingFog.CosmicWeb;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Lighting;
using FracturingFog.Rendering.Vulkan;
using FracturingFog.Scattering;

namespace FracturingFog
{
    internal static class VulkanMemoryProbe
    {
        private static readonly (VulkanBufferPlacement Layout, string Name)[] Layouts =
        {
            (VulkanBufferPlacement.HostOnly, "host"),
            (VulkanBufferPlacement.Auto, "auto"),
            (VulkanBufferPlacement.HostOutputs, "host-outputs"),
            (VulkanBufferPlacement.DeviceOutputs, "device-outputs"),
        };

        private sealed class Frame : ILiveFrameCalculator
        {
            public bool LiveFrame { get; set; }
            public LivePrecision LivePrecision { get; set; }
            public bool LastFrameApproximate => false;
            public bool? GpuComputeAllowed { get; set; } = true;
        }

        private static byte[] Bytes<T>(T[] a) where T : struct => MemoryMarshal.AsBytes(a.AsSpan()).ToArray();

        private static int s_failures;

        /// <summary>One kernel in every layout: <paramref name="frame"/> renders one frame on a
        /// kernel made for a layout and returns its output bytes (null = failed) and the GPU
        /// stage times if the kernel has them.</summary>
        private static void Measure(string title, Func<VulkanBufferPlacement, IDisposable?> make,
            Func<IDisposable, (byte[]? Output, GpuStageTimes? Gpu)> frame)
        {
            Console.WriteLine($"  {title}");
            byte[]? reference = null;
            double hostMs = double.NaN;
            foreach (var (layout, name) in Layouts)
            {
                IDisposable? k;
                try { k = make(layout); }
                catch (Exception ex) { Console.WriteLine($"    {name,-15} SKIP: {ex.Message}"); continue; }
                if (k == null) { Console.WriteLine($"    {name,-15} SKIP: unavailable"); continue; }
                using (k)
                {
                    try
                    {
                        var t = Stopwatch.StartNew();
                        var (first, _) = frame(k);
                        double firstMs = t.Elapsed.TotalMilliseconds;
                        double best = double.MaxValue;
                        byte[]? output = first;
                        GpuStageTimes? gpu = null;
                        for (int r = 0; r < 3 && output != null; r++)
                        {
                            t.Restart();
                            var (o, g) = frame(k);
                            double ms = t.Elapsed.TotalMilliseconds;
                            if (ms < best) { best = ms; gpu = g; }
                            output = o;
                        }
                        if (output == null) { Console.WriteLine($"    {name,-15} FAIL: the frame failed"); s_failures++; continue; }
                        string same;
                        if (reference == null) { reference = output; same = "reference"; }
                        else if (output.AsSpan().SequenceEqual(reference)) same = "same as host";
                        else { same = "DIFFERS from host FAIL"; s_failures++; }
                        if (layout == VulkanBufferPlacement.HostOnly) hostMs = best;
                        string speed = layout == VulkanBufferPlacement.HostOnly || !(hostMs > 0) ? "" : $" ({hostMs / best:0.00}x host)";
                        string gpuText = gpu is { } gs ? $"; GPU upload {gs.UploadMs:0.0} + dispatch {gs.DispatchMs:0.0} + copy-out {gs.CopyOutMs:0.0} ms" : "";
                        Console.WriteLine($"    {name,-15} first {firstMs,8:0} ms, then {best,8:0.0} ms{speed}{gpuText}; {same}");
                    }
                    catch (Exception ex) { Console.WriteLine($"    {name,-15} FAIL: {ex.Message}"); s_failures++; }
                }
            }
        }

        public static int Run(string[] args)
        {
            var nums = args.Skip(1).Select(a => int.TryParse(a, out int v) ? v : -1).ToArray();
            int w = nums.Length >= 2 && nums[0] > 0 ? nums[0] : 960;
            int h = nums.Length >= 2 && nums[1] > 0 ? nums[1] : 600;
            string? device;
            bool autoVram;
            using (var ctx = TryContext())
            {
                if (ctx == null) { Console.WriteLine("vkmemprobe SKIP: no Vulkan device."); return 0; }
                device = ctx.PickedName;
                autoVram = VulkanHostMemory.AutoOutputsInVram(ctx);
                uint all = uint.MaxValue;
                uint hostType = VulkanHostMemory.FindType(ctx.Vk, ctx.PhysicalDevice, all, readback: true);
                bool unified = VulkanHostMemory.IsOnDeviceLocalHeap(ctx.Vk, ctx.PhysicalDevice, hostType);
                Console.WriteLine($"vkmemprobe {w}x{h} on {device}{(unified ? " (unified memory: every layout maps directly)" : "")}; " +
                                  $"auto keeps these kernels' outputs in {(autoVram ? "VRAM" : "host-cached memory")} (#2294 store)");
            }
            s_failures = 0;
            UserSystemVolume(w, h);
            CosmicWeb(w, h);
            BlackHole(w, h);
            ReliefAndFroxel();
            Console.WriteLine($"vkmemprobe {(s_failures == 0 ? "PASS" : $"FAIL ({s_failures})")}");
            return s_failures == 0 ? 0 : 1;
        }

        private static VulkanContext? TryContext()
        {
            VulkanContext? ctx = null;
            try
            {
                ctx = VulkanContext.CreateInstance();
                if (ctx.EnumerateDevices().Count == 0) { ctx.Dispose(); return null; }
                ctx.CreateComputeDevice();
                return ctx;
            }
            catch { ctx?.Dispose(); return null; }
        }

        // The fate grid through the GPU ODE route (Vulkan, fp32), then its raymarch.
        private static void UserSystemVolume(int w, int h)
        {
            const int Grid = 64;
            var region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == "User System Volume - Duffing over Damping");
            var saveD3d = OdeTraceBackends.D3D11Factory;
            var saveVk = OdeTraceBackends.VulkanFactory;
            var saveSel = OdeTraceBackends.Selection;
            var saveRoute = UserSystemCalculator.GpuSelection;
            UserSystemFateGrid? grid = null;
            var ps = new FractalParameters();
            region.Params!.ApplyTo(ps);
            ps.UserSysVolumeGrid = UserSystemFateVolume.SanitiseGrid(Grid);
            ps.UserSysGpuPrecision = BlackHoleGpuPrecision.Single;
            var box = UserSystemLaunchBox.Of(ps);
            try
            {
                Measure($"ODE trace, User System volume grid {ps.UserSysVolumeGrid}^3 (fp32, GPU ODE route)",
                    layout => OdeVulkanKernel.TryCreateWithOwnContext(layout),
                    k =>
                    {
                        var ode = (OdeVulkanKernel)k;
                        OdeTraceBackends.ResetForTests();
                        OdeTraceBackends.D3D11Factory = null;
                        OdeTraceBackends.VulkanFactory = () => new NoDispose(ode);
                        OdeTraceBackends.Selection = OdeTraceBackends.Choice.Vulkan;
                        UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Gpu;
                        var g = UserSystemFateVolume.Build(ps, box, ps.UserSysVolumeGrid, new Frame());
                        OdeTraceBackends.ResetForTests();
                        if (g.Backend == null || g.Error != null) return (null, null);
                        grid ??= g;
                        return (Bytes(g.Fates), null);
                    });
            }
            finally
            {
                OdeTraceBackends.ResetForTests();
                OdeTraceBackends.D3D11Factory = saveD3d;
                OdeTraceBackends.VulkanFactory = saveVk;
                OdeTraceBackends.Selection = saveSel;
                UserSystemCalculator.GpuSelection = saveRoute;
            }
            if (grid == null) { Console.WriteLine("  User System volume raymarch SKIP: no grid"); return; }
            var colours = grid.Colours(UserSystemCalculator.ColourFn(new HsvPalette(), 256, UserSystemScene.Build(ps)));
            var cover = UserSystemFateVolume.Coverage(grid, ps.UserSysVolumeShow, ps.UserSysVolumeFate);
            var field = UserSystemVolumeCalculator.FieldFor(grid.Grid, colours, cover);
            if (field == null) { Console.WriteLine("  User System volume raymarch SKIP: the field does not pack"); return; }
            var vp = UserSystemVolumeCalculator.ParamsFor(ps, UserSystemVolumeCalculator.CameraFor(ps, region.Zoom, w, h), grid.Grid, 0xFF101820u);
            Measure($"User System volume raymarch {grid.Grid}^3, {w}x{h}",
                layout => UserSystemVolumeVulkanKernel.TryCreateWithOwnContext(layout),
                k =>
                {
                    var f = ((UserSystemVolumeVulkanKernel)k).Render(vp, field);
                    return (f == null ? null : Bytes(f.Colour).Concat(Bytes(f.Depth)).ToArray(), null);
                });
        }

        // The route disposes the kernel it was handed; the probe owns it.
        private sealed class NoDispose(IOdeTraceKernel inner) : IOdeTraceKernel
        {
            public string Backend => inner.Backend;
            public string DeviceName => inner.DeviceName;
            public string LastError => inner.LastError;
            public bool SupportsDouble => inner.SupportsDouble;
            public double LongestPassMs => inner.LongestPassMs;
            public OdeResult? Trace(OdeJob job, System.Threading.CancellationToken ct = default) => inner.Trace(job, ct);
            public void Dispose() { }
        }

        private static void CosmicWeb(int w, int h)
        {
            var region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == "Cosmic Web - Zeldovich Web Forming");
            var p = new FractalParameters();
            region.Params!.ApplyTo(p);
            p.CosmicWebRender = CosmicWebRender.Volume;
            var pts = CosmicWebCalculator.PointsFor(p);
            int gs = DensityGrid.SanitiseGrid(128);
            var grid = DensityGrid.Build(pts, gs, p.CosmicWebVolumeSmoothing);
            var lut = VolumeRaymarch.BakeLut(new HsvPalette());
            var vp = CosmicWebCalculator.VolumeParamsFor(p, CosmicWebCalculator.CameraFor(p, region.Zoom, w, h), gs, 0xFF000000u);
            Measure($"Cosmic Web volume raymarch {gs}^3, {w}x{h}",
                layout => CosmicWebVolumeVulkanKernel.TryCreateWithOwnContext(layout),
                k =>
                {
                    var f = ((CosmicWebVolumeVulkanKernel)k).Render(vp, grid, lut);
                    return (f == null ? null : Bytes(f.Colour).Concat(Bytes(f.Depth)).ToArray(), null);
                });
        }

        private static void BlackHole(int w, int h)
        {
            var p = new FractalParameters();
            double zoom = BlackHoleShadowCalculator.DefaultZoom;
            var scene = BlackHoleShadowCalculator.Scene.Build(p, zoom, BlackHoleShadowCalculator.PixelPitch(w, h, zoom));
            var gp = BlackHoleShadowGpuCalculator.ParamsFor(scene, w, h, 0, 0, zoom);
            Measure($"black hole trace (fp32), {w}x{h}",
                layout => BlackHoleVulkanKernel.TryCreateWithOwnContext(layout),
                k =>
                {
                    var o = ((BlackHoleVulkanKernel)k).Trace(gp, single: true);
                    return (o == null ? null : Bytes(o.Packed).Concat(Bytes(o.Data)).ToArray(), null);
                });
        }

        // #1327: the representative relief scene (fog, shadows, AO) at 1080p, its beauty and
        // depth filled by the Vulkan relief kernel (too big for the CPU twin).
        private static void ReliefAndFroxel()
        {
            const int W = 1920, H = 1080;
            RaymarchGroupShapes.Scene s;
            using (var fill = ReliefRaymarchVulkanKernel.TryCreateWithOwnContext())
            {
                if (fill == null) { Console.WriteLine("  relief / froxel SKIP: no Vulkan relief kernel"); return; }
                s = RaymarchGroupShapes.Capture(W, H, fill: fill);
            }
            Measure($"relief raymarch {W}x{H} (colour + AOVs)",
                layout => ReliefRaymarchVulkanKernel.TryCreateWithOwnContext(layout),
                k =>
                {
                    var r = (ReliefRaymarchVulkanKernel)k;
                    var col = new uint[W * H]; var nrm = new float[W * H * 3]; var dep = new float[W * H];
                    r.Run(s.Relief, s.Field, s.Keep, s.Albedo, col, nrm, dep);
                    return (Bytes(col).Concat(Bytes(nrm)).Concat(Bytes(dep)).ToArray(), r.LastGpuStageTimes);
                });
            Measure($"froxel volume {W}x{H} ({s.Froxel.Grid.DimX}x{s.Froxel.Grid.DimY}x{s.Froxel.Grid.DimZ} froxels)",
                layout => FroxelVolumeVulkanKernel.TryCreateWithOwnContext(layout),
                k =>
                {
                    var f = (FroxelVolumeVulkanKernel)k;
                    var dst = new uint[W * H];
                    f.Composite(s.Froxel, s.Beauty, s.Depth, W, H, dst);
                    return (Bytes(dst), f.LastGpuStageTimes);
                });
        }
    }
}
