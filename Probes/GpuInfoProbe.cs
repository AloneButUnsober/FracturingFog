// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2196 (U0): --gpuinfo. Which graphics adapters this machine has and which one each of FF's
// GPU paths picks:
//   - every DXGI adapter, in DXGI order (index 0 = the default adapter; FF_GPU_ADAPTER's index
//     means this order), with its high-performance rank, dedicated memory, the D3D11 feature
//     level and whether it runs double-precision shaders (fp64);
//   - the adapter FF chooses (D3DAdapters: FF_GPU_ADAPTER, else the high-performance GPU) and why;
//   - the device each D3D11 kernel lands on (the Mandelbrot / escape-time kernel that --batch and
//     the live renderer's device use, the ODE template, the black hole tracer, the Cosmic Web
//     volume) and the Vulkan device (Vulkan ranks device types itself);
//   - whether dxc, the Vulkan shader compiler, is found (#2204);
//   - the ILGPU devices and the one the 3-D fractal kernels use (#2203, ComputeDeviceChoice);
//   - #2302: each adapter's compute and graphics preemption granularity (DXGI_ADAPTER_DESC2),
//     and the shallow band target each escape-time kernel takes from it (D3D11 from its
//     adapter, Vulkan from the adapter with its device's LUID).
// Exit 0 = every D3D11 kernel is on the chosen adapter (or no hardware adapter); 1 = one is not.
//
// Run from a Release build; the .exe needs its output piped (it is a windowed program):
//   FracturingFog.exe --gpuinfo | Tee-Object gpuinfo.txt      (or FracturingFog.com --gpuinfo)

using System;
using System.Collections.Generic;
using FracturingFog.Render;
using FracturingFog.Rendering;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace FracturingFog
{
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static class GpuInfoProbe
    {
        // DXGI_GRAPHICS_PREEMPTION_GRANULARITY (dxgi1_2.h): DMA buffer, primitive, triangle, pixel, instruction.
        private static string GraphicsPreemptionName(int g) => g switch
        {
            0 => "DMA buffer", 1 => "primitive", 2 => "triangle", 3 => "pixel", 4 => "instruction", -1 => "unknown", _ => $"unknown ({g})",
        };

        public static int Run()
        {
            string? env = Environment.GetEnvironmentVariable(D3DAdapters.EnvName);
            Console.WriteLine("gpuinfo");
            Console.WriteLine($"  {D3DAdapters.EnvName}: {(string.IsNullOrWhiteSpace(env) ? "(unset: high-performance GPU)" : env)}");

            var adapters = D3DAdapters.List();
            Console.WriteLine("  DXGI adapters (index 0 = the default adapter):");
            if (adapters.Count == 0) Console.WriteLine("    (none listed)");
            foreach (var a in adapters)
            {
                string rank = a.HighPerformanceRank >= 0 ? $"high-perf #{a.HighPerformanceRank}" : "high-perf n/a";
                var (fl, fp64) = Capabilities(a.Index);
                Console.WriteLine($"    [{a.Index}] {a.Name}{(a.Software ? " (software)" : "")}  "
                    + $"{a.DedicatedVideoMemory / (1024 * 1024):N0} MB  vendor 0x{a.VendorId:X4}  {rank}  {fl}  fp64: {fp64}");
                Console.WriteLine($"        preemption (#2302): compute {ShallowBandBudget.PreemptionName(a.ComputePreemption)}, "
                    + $"graphics {GraphicsPreemptionName(a.GraphicsPreemption)}  LUID {a.Luid:X16}");
            }

            var choice = D3DAdapters.Choose();
            string chosenName = choice.Index is int ci && ci < adapters.Count ? adapters[ci].Name : "";
            Console.WriteLine($"  Chosen: {(choice.Index is int i ? $"[{i}] {chosenName} ({choice.Reason})" : choice.Reason)}");

            Console.WriteLine("  Kernels:");
            bool ok = true;
            void Report(string what, string? device, bool? fp64, Exception? error = null)
            {
                if (error != null) { Console.WriteLine($"    {what,-34} error: {error.Message}"); return; }
                if (device == null) { Console.WriteLine($"    {what,-34} (no device)"); return; }
                bool onChoice = chosenName.Length == 0 || device == chosenName;
                if (!onChoice) ok = false;
                Console.WriteLine($"    {what,-34} {device}{(fp64 is bool d ? $"  fp64: {(d ? "yes" : "no")}" : "")}"
                    + (onChoice ? "" : "   <-- NOT the chosen adapter"));
            }

            try
            {
                using var k = MandelbrotGpuKernel.TryCreateWithOwnDevice();
                Report("D3D11 Mandelbrot / escape-time", k?.DeviceName, null);
                if (k != null)
                    Console.WriteLine($"    {"  shallow band target (#2302)",-34} {k.ShallowBandTargetMs:0} ms (compute preemption: {ShallowBandBudget.PreemptionName(k.ComputePreemption)})");
            }
            catch (Exception ex) { Report("D3D11 Mandelbrot / escape-time", null, null, ex); }
            try
            {
                using var k = OdeD3D11Kernel.TryCreateWithOwnDevice();
                Report("D3D11 ODE template (physics)", k?.DeviceName, k?.SupportsDouble);
            }
            catch (Exception ex) { Report("D3D11 ODE template (physics)", null, null, ex); }
            try
            {
                using var k = BlackHoleD3D11Kernel.TryCreateWithOwnDevice();
                Report("D3D11 black hole tracer", k?.DeviceName, null);
            }
            catch (Exception ex) { Report("D3D11 black hole tracer", null, null, ex); }
            try
            {
                using var k = CosmicWebVolumeD3D11Kernel.TryCreateWithOwnDevice();
                Report("D3D11 Cosmic Web volume", k?.DeviceName, null);
            }
            catch (Exception ex) { Report("D3D11 Cosmic Web volume", null, null, ex); }
            Console.WriteLine($"    {"D3D11 renderer (live view)",-34} the chosen adapter ({D3DAdapters.LastNote})");

            string? vk = null;
            try { vk = FracturingFog.Rendering.Vulkan.VulkanComputeKernel.ProbeDeviceName(); } catch { }
            Console.WriteLine($"    {"Vulkan (ranks device types itself)",-34} {vk ?? "(no Vulkan compute device)"}");
            try
            {
                using var vkk = vk == null ? null : FracturingFog.Rendering.Vulkan.VulkanComputeKernel.TryCreateWithOwnContext();
                if (vkk != null)
                    Console.WriteLine($"    {"  shallow band target (#2302)",-34} {vkk.ShallowBandTargetMs:0} ms (compute preemption: "
                        + $"{ShallowBandBudget.PreemptionName(vkk.ComputePreemption)}; device LUID {(vkk.DeviceLuid is long l ? l.ToString("X16") : "none")})");
            }
            catch (Exception ex) { Console.WriteLine($"    {"  shallow band target (#2302)",-34} error: {ex.Message}"); }
            // #2204 — Vulkan shaders compile at run time with dxc; without one every Vulkan frame falls back to the CPU.
            bool dxcOk = false; string dxc = "";
            try { dxcOk = FracturingFog.Rendering.Vulkan.DxcCompiler.Probe(out dxc); } catch (Exception ex) { dxc = ex.Message; }
            Console.WriteLine($"    {"Vulkan shader compiler (dxc)",-34} {(dxcOk ? dxc : "NOT FOUND (" + dxc + "): set DXC_PATH or VULKAN_SDK, or put dxc on PATH")}");

            // #2203 — the ILGPU devices (3-D fractal kernels, GPU post-FX) and the one chosen.
            Console.WriteLine("  ILGPU devices (3-D fractals, GPU post-FX):");
            try
            {
                using var ictx = FracturingFog.Calculators.Gpu.GpuAcceleratorHost.CreateContext();
                foreach (var d in FracturingFog.Calculators.Gpu.GpuAcceleratorHost.DescribeDevices(ictx))
                {
                    // ILGPU 1.5.3's memory figure is not always usable (seen: ~0 for a CUDA GT 710,
                    // huge for the CPU accelerator), so show it only for a GPU, and only when plausible.
                    double gb = d.MemoryBytes / (1024.0 * 1024 * 1024);
                    string mem = d.IsGpu && gb >= 0.1 && gb <= 1024 ? $"{gb,6:0.0} GB" : "     ? GB";
                    Console.WriteLine($"    [{d.Order}] {d.Kind,-8} {d.Name,-40} {mem}  fp64 {(d.Float64 ? "yes" : "no")}");
                }
                var dev = FracturingFog.Calculators.Gpu.GpuAcceleratorHost.ChooseGpuDevice(ictx, requireFloat64: true, out string why);
                Console.WriteLine($"    {"3-D fractals use",-34} {(dev != null ? $"{dev.AcceleratorType} {dev.Name}" : "the CPU pipeline")} ({why})");
            }
            catch (Exception ex) { Console.WriteLine($"    (ILGPU probe failed: {ex.Message})"); }

            Console.WriteLine(ok ? "gpuinfo OK" : "gpuinfo FAIL: a D3D11 kernel is not on the chosen adapter");
            return ok ? 0 : 1;
        }

        /// <summary>The D3D11 feature level and fp64 shader support of adapter <paramref name="index"/>.</summary>
        private static (string FeatureLevel, string Fp64) Capabilities(int index)
        {
            try
            {
                using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
                if (factory.EnumAdapters1((uint)index, out IDXGIAdapter1? adapter).Failure || adapter == null) return ("FL ?", "?");
                using (adapter)
                {
                    var hr = D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.None, null!,
                        out ID3D11Device? dev, out FeatureLevel fl, out ID3D11DeviceContext? ctx);
                    if (hr.Failure || dev == null) return ("no D3D11 device", "?");
                    using (dev) using (ctx)
                    {
                        bool d = false;
                        try { d = dev.CheckFeatureSupport<FeatureDataDoubles>(Vortice.Direct3D11.Feature.Doubles).DoublePrecisionFloatShaderOps; } catch { }
                        return ($"FL {fl}", d ? "yes" : "no");
                    }
                }
            }
            catch (Exception ex) { return ($"error: {ex.Message}", "?"); }
        }
    }
}
