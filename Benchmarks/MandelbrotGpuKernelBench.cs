// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// MandelbrotGpuKernelBench.cs — #1162 slice B: BenchmarkDotNet harness for
// MandelbrotCalculator's GPU kernel paths.
//
// Invoke via:   FracturingFog.exe --bench --filter *MandelbrotGpuKernelBench*
//
// Coverage matrix:
//   • Backend : D3D11 (Rendering.D3D MandelbrotGpuKernel, the adapter
//               D3DAdapters chooses, #2196) · Vulkan (VulkanComputeKernel, own context)
//   • Path    :
//       - SpShallow  : UseGpuCompute, zoom 1, 512 iter   (SP iteration loop)
//       - SpZoom1e3  : UseGpuCompute, seahorse @ 1e3, 2048 iter. Was SpZoom1e4 (at
//                      MaxGpuZoom) until #2204: since #1611 the fp32 kernel also
//                      needs pixels >= Fp32MinPixelUlps fp32 ulps apart, which 1e4
//                      misses at both sizes, so that case always fell back to the CPU.
//       - PerturbInPT: UseGpuPerturbation, seahorse @ 1e15, 2048 iter (every
//                      pixel inside the perturbation loop; cf. DeepHPInPT)
//       - PerturbDeep: UseGpuPerturbation, seahorse @ 1e15, 4096 iter (cf. DeepHP)
//   • Width   : 640x360 · 1920x1080
//
// Same coordinates as MandelbrotBench so CPU and GPU rows are comparable.
//
// Like GpuCalculatorBench, this refuses to time a CPU fallback: Setup checks
// MandelbrotCalculator.LastFrameUsedGpuCompute / LastFrameUsedGpuPerturbation
// after a warm frame and throws if the GPU path didn't run (no device, no
// fp64 for the perturbation kernel, …), so BenchmarkDotNet reports the case as
// failed instead of producing a CPU number.
//
// These kernels keep persistent device buffers (no per-frame device
// allocation), so there is no DeviceAlloc/op column here; the Device column
// records the adapter that ran the case.
//
// #1166 — the Resident column is the device memory those persistent buffers
// hold after the warm frame:
//   • D3D11: DXGI's per-process usage (IDXGIAdapter3.QueryVideoMemoryInfo
//     CurrentUsage), the delta from just before the kernel was created to after
//     the warm frame (context flushed), for the local (VRAM) and non-local
//     (shared system memory, e.g. the readback staging) segments. It includes
//     the driver's own overhead (shaders, constant buffers, rounding).
//   • Vulkan: the kernel's own count of the buffer memory it allocated
//     (VulkanComputeKernel.ResidentBytes), and the part on a device-local heap.

using System;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Order;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using FracturingFog.Rendering;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

using FracturingFog.Models;

namespace FracturingFog.Benchmarks;

public enum GpuKernelBackend
{
    D3D11,
    Vulkan,
}

public enum GpuKernelPath
{
    SpShallow,
    SpZoom1e3,   // #2204 — was SpZoom1e4; see the header
    PerturbInPT,
    PerturbDeep,
}

[MemoryDiagnoser]
[Orderer(SummaryOrderPolicy.FastestToSlowest)]
[Config(typeof(Config))]
public class MandelbrotGpuKernelBench
{
    /// <summary>#2204 — the SpZoom1e3 zoom: the deepest power of ten the fp32 shallow kernel
    /// resolves at both bench sizes (MandelbrotCalculator.Fp32GpuResolves; a guard test checks it).</summary>
    public const double SpZoomDeep = 1e3;

    private MandelbrotCalculator _calc = null!;
    private FracturingFog.Rendering.IGpuKernel _kernel = null!;
    private ID3D11Device? _d3dDevice;
    private ID3D11DeviceContext? _d3dContext;
    private (long Local, long NonLocal) _d3dBaseline;   // #1166 — DXGI usage before the kernel
    private bool _savedUseGpuPerturbation;

    [Params(GpuKernelBackend.D3D11, GpuKernelBackend.Vulkan)]
    public GpuKernelBackend Backend { get; set; }

    [Params(GpuKernelPath.SpShallow, GpuKernelPath.SpZoom1e3,
            GpuKernelPath.PerturbInPT, GpuKernelPath.PerturbDeep)]
    public GpuKernelPath Path { get; set; }

    [Params(640, 1920)]
    public int Width { get; set; }

    private bool IsPerturbation => Path is GpuKernelPath.PerturbInPT or GpuKernelPath.PerturbDeep;

    [GlobalSetup]
    public void Setup()
    {
        string device;
        (_kernel, device) = Backend switch
        {
            GpuKernelBackend.D3D11 => CreateD3D11Kernel(),
            GpuKernelBackend.Vulkan => CreateVulkanKernel(),
            _ => throw new ArgumentOutOfRangeException(nameof(Backend)),
        };

        if (IsPerturbation && !_kernel.SupportsPerturbation)
            throw new InvalidOperationException(
                $"{Backend} '{device}' has no fp64 shader support, so the GPU perturbation kernel can't run.");

        int height = Width == 640 ? 360 : 1080;
        _calc = new MandelbrotCalculator(Width, height)
        {
            ColorMap = new HsvPalette(),
            GpuKernel = _kernel,
            UseGpuCompute = !IsPerturbation,
        };
        // Process-wide static (V6 #82); restored in Cleanup.
        _savedUseGpuPerturbation = MandelbrotCalculator.UseGpuPerturbation;
        MandelbrotCalculator.UseGpuPerturbation = IsPerturbation;

        switch (Path)
        {
            case GpuKernelPath.SpShallow:
                _calc.CenterX = -0.5; _calc.CenterY = 0.0;
                _calc.Zoom = 1.0; _calc.MaxIterations = 512;
                break;
            case GpuKernelPath.SpZoom1e3:
                _calc.CenterX = -0.743643887037151; _calc.CenterY = 0.131825904205330;
                _calc.Zoom = SpZoomDeep; _calc.MaxIterations = 2048;
                break;
            case GpuKernelPath.PerturbInPT:
                _calc.CenterX = -0.743643887037151; _calc.CenterY = 0.131825904205330;
                _calc.Zoom = 1e15; _calc.MaxIterations = 2048;
                break;
            case GpuKernelPath.PerturbDeep:
                _calc.CenterX = -0.743643887037151; _calc.CenterY = 0.131825904205330;
                _calc.Zoom = 1e15; _calc.MaxIterations = 4096;
                break;
        }

        // Warm frame: compiles / loads shaders and proves the GPU path ran.
        _calc.Calculate();
        bool ranOnGpu = IsPerturbation ? _calc.LastFrameUsedGpuPerturbation : _calc.LastFrameUsedGpuCompute;
        if (!ranOnGpu)
        {
            // The calculator's GPU-PERTURB-TOO-SLOW guard turns the static off
            // for the session when the estimated frame exceeds its time budget;
            // the app would render this view on the CPU too.
            string why = IsPerturbation && !MandelbrotCalculator.UseGpuPerturbation
                ? " The calculator's too-slow guard disabled GPU perturbation (estimated frame over its time budget on this device)."
                : "";
            // #2204 — say why: the calculator records the fallback reason on its route
            // (e.g. "GPU dispatch failed: dxc ..." for a Vulkan shader that would not compile).
            string route = _calc.LastGpuRoute.Detail ?? _calc.LastGpuRoute.Reason ?? "";
            throw new InvalidOperationException(
                $"{Backend}/{Path}: the frame fell back to the CPU on '{device}'.{why}" +
                (route.Length > 0 ? $" Calculator says: {route}." : "") +
                " Refusing to time a CPU fallback as a GPU number.");
        }

        string key = CaseMetrics.Key(new (string, object?)[]
        {
            (nameof(Backend), Backend),
            (nameof(Path), Path),
            (nameof(Width), Width),
        });
        CaseMetrics.Record(CaseMetrics.Device, key, device);
        CaseMetrics.Record(CaseMetrics.Resident, key, ResidentAfterWarmFrame());
        CaseMetrics.Record(CaseMetrics.GpuClock, key, GpuClockStages());
    }

    /// <summary>#1329 — the median per-stage GPU time of three frames, from the
    /// kernel's timestamp queries.</summary>
    private string GpuClockStages()
    {
        var up = new System.Collections.Generic.List<double>();
        var dis = new System.Collections.Generic.List<double>();
        var cp = new System.Collections.Generic.List<double>();
        for (int i = 0; i < 3; i++)
        {
            _calc.Calculate();
            if (_kernel.LastGpuStageTimes is not { } t) return "n/a (no GPU timestamps)";
            up.Add(t.UploadMs); dis.Add(t.DispatchMs); cp.Add(t.CopyOutMs);
        }
        static double Median(System.Collections.Generic.List<double> v) { v.Sort(); return v[v.Count / 2]; }
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"up {Median(up):0.00} / dis {Median(dis):0.00} / cp {Median(cp):0.00} ms");
    }

    /// <summary>#1166 — the kernel's resident device memory after the warm frame
    /// (see the header).</summary>
    private string ResidentAfterWarmFrame()
    {
        if (_kernel is FracturingFog.Rendering.Vulkan.VulkanComputeKernel vk)
            return $"{CaseMetrics.FormatMegabytes(vk.ResidentBytes)} " +
                   $"({CaseMetrics.FormatMegabytes(vk.ResidentDeviceLocalBytes)} device-local)";
        if (_d3dDevice == null) return "-";
        _d3dContext?.Flush();
        var now = DxgiUsage(_d3dDevice);
        if (now.Local < 0 || _d3dBaseline.Local < 0) return "n/a (no IDXGIAdapter3)";
        return $"{CaseMetrics.FormatMegabytes(now.Local - _d3dBaseline.Local)} VRAM + " +
               $"{CaseMetrics.FormatMegabytes(now.NonLocal - _d3dBaseline.NonLocal)} shared";
    }

    /// <summary>This process's DXGI video-memory usage on the device's adapter,
    /// local and non-local segment; -1 when the adapter has no IDXGIAdapter3.</summary>
    private static (long Local, long NonLocal) DxgiUsage(ID3D11Device device)
    {
        try
        {
            using var dxgiDevice = device.QueryInterface<IDXGIDevice>();
            using var adapter = dxgiDevice.GetAdapter();
            using var adapter3 = adapter.QueryInterface<IDXGIAdapter3>();
            var local = adapter3.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local);
            var nonLocal = adapter3.QueryVideoMemoryInfo(0, MemorySegmentGroup.NonLocal);
            return ((long)local.CurrentUsage, (long)nonLocal.CurrentUsage);
        }
        catch { return (-1, -1); }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        MandelbrotCalculator.UseGpuPerturbation = _savedUseGpuPerturbation;
        _calc = null!;
        _kernel?.Dispose();
        _kernel = null!;
        _d3dContext?.Dispose();
        _d3dContext = null;
        _d3dDevice?.Dispose();
        _d3dDevice = null;
    }

    [Benchmark]
    public void Calculate() => _calc.Calculate();

    private (FracturingFog.Rendering.IGpuKernel, string) CreateD3D11Kernel()
    {
        var hr = D3DAdapters.CreateDevice(DriverType.Hardware, DeviceCreationFlags.None,
            new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 },
            out ID3D11Device? device, out _, out ID3D11DeviceContext? context);
        if (hr.Failure || device == null || context == null)
            throw new InvalidOperationException($"No D3D11 hardware device (0x{hr.Code:X8}).");
        _d3dDevice = device;
        _d3dContext = context;

        string name = "D3D11 hardware adapter";
        try
        {
            using var dxgiDevice = device.QueryInterface<IDXGIDevice>();
            using var adapter = dxgiDevice.GetAdapter();
            name = adapter.Description.Description;
        }
        catch { /* name is cosmetic */ }

        context.Flush();
        _d3dBaseline = DxgiUsage(device);   // #1166 — before the kernel's buffers
        return (new FracturingFog.Rendering.MandelbrotGpuKernel(device, context, new object()), $"D3D11 {name}");
    }

    private static (FracturingFog.Rendering.IGpuKernel, string) CreateVulkanKernel()
    {
        var kernel = FracturingFog.Rendering.Vulkan.VulkanComputeKernel.TryCreateWithOwnContext()
            ?? throw new InvalidOperationException("No Vulkan compute device available.");
        return (kernel, kernel.Description);
    }

    private sealed class Config : ManualConfig
    {
        public Config()
        {
            // Same in-process job as MandelbrotBench (see the toolchain note
            // there). The Device column also depends on running in-process.
            AddJob(Job.Default
                .WithToolchain(InProcessEmitToolchain.Instance)
                .WithWarmupCount(2)
                .WithIterationCount(5)
                .WithInvocationCount(1)
                .WithUnrollFactor(1));
            AddDiagnoser(MemoryDiagnoser.Default);
            AddColumn(new CaseMetricColumn(CaseMetrics.Device,
                "GPU adapter that ran the case (backend + device name)",
                isNumeric: false, UnitType.Dimensionless));
            AddColumn(new CaseMetricColumn(CaseMetrics.Resident,
                "Device memory the kernel holds after a warm frame (D3D11: DXGI per-process usage delta; Vulkan: the kernel's own allocations)",
                isNumeric: false, UnitType.Dimensionless));
            AddColumn(new CaseMetricColumn(CaseMetrics.GpuClock,
                "Per-stage GPU time on the device clock (timestamp queries; median of 3 frames): upload / dispatch / copy-out",
                isNumeric: false, UnitType.Dimensionless));
        }
    }
}
