// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// AmazingOctahedronGpuCalculator.cs
//
// #2229 - ILGPU-backed GPU raymarcher for the Amazing Octahedron: the shared kernel body
// (GpuSurfaceKernel) over AmazingOctahedronDe, the struct the CPU march uses. Formula and credit:
// Engine/Calculators/AmazingOctahedronCalculator.cs.

using System;
using System.Threading;

using ILGPU;
using ILGPU.Runtime;

namespace FracturingFog.Calculators.Gpu;

public sealed class AmazingOctahedronGpuCalculator : IDisposable
{
    private Action<Index1D, ArrayView<uint>, GpuRaymarchParams, GpuShadingParams, AmazingOctahedronDe, double, ArrayView<uint>, ArrayView<float>, ArrayView<float>, ArrayView<float>, ArrayView<uint>, ArrayView<uint>>? _kernel;
    private bool _initFailed;
    // #1169 — set once a device proved too slow for this kernel; per family and
    // device, process-wide, so new calculator instances don't re-probe it.
    private static (Accelerator Device, string Message)? s_tooSlow;
    public string LastError { get; private set; } = string.Empty;

    private bool TryInit()
    {
        if (_kernel != null) return true;
        if (_initFailed) return false;
        if (!GpuAcceleratorHost.TryAcquire(out var acc))
        {
            LastError = GpuAcceleratorHost.LastError;
            _initFailed = true;
            return false;
        }
        try
        {
            _kernel = acc.LoadAutoGroupedStreamKernel<
                Index1D, ArrayView<uint>, GpuRaymarchParams, GpuShadingParams, AmazingOctahedronDe, double, ArrayView<uint>, ArrayView<float>, ArrayView<float>, ArrayView<float>, ArrayView<uint>, ArrayView<uint>>(GpuSurfaceKernel.Render);
            return true;
        }
        catch (Exception ex)
        {
            LastError = $"Amazing Octahedron GPU kernel load failed: {ex.GetBaseException().Message}";
            _initFailed = true;
            return false;
        }
    }

    public bool Render(uint[] outBuffer, GpuRaymarchParams r, GpuShadingParams sp, AmazingOctahedronDe surface, double sceneRadius, uint[]? palette = null, float[]? depthOut = null, CancellationToken ct = default, float[]? normalOut = null, float[]? hdrOut = null, uint[]? albedoLut = null, uint[]? hdri = null)
    {
        if (!TryInit() || _kernel == null) return false;
        if (!GpuAcceleratorHost.TryAcquire(out var acc)) return false;
        if (s_tooSlow is { } slow && ReferenceEquals(slow.Device, acc)) { LastError = slow.Message; return false; }
        try
        {
            int total = r.Width * r.Height;
            using var dev = GpuMemoryStats.Allocate1D<uint>(acc, total);
            // Slice D GPU parity — upload the theme palette LUT (or a length-1
            // dummy when off) so the kernel arity stays fixed; the kernel gates
            // on VolumePaletteStrength + LUT length.
            uint[] lut = palette is { Length: >= 2 } ? palette : GpuKernelUtils.PaletteOff;
            using var devLut = GpuMemoryStats.Allocate1D<uint>(acc, lut.Length);
            devLut.CopyFromCPU(lut);
            // #1070 — optional per-pixel ray distance (+Inf = miss), the CPU
            // depth G-buffer contract, for the froxel composite. Off → a
            // length-1 dummy so the kernel arity stays fixed.
            bool wantDepth = depthOut != null && depthOut.Length == total;
            using var devDepth = GpuMemoryStats.Allocate1D<float>(acc, wantDepth ? total : 1);
            // #1172 — optional normal + HDR G-buffers (3 floats / pixel); length-1 dummies when off.
            bool wantNormal = normalOut != null && normalOut.Length == 3 * total;
            bool wantHdr = hdrOut != null && hdrOut.Length == 3 * total;
            using var devNormal = GpuMemoryStats.Allocate1D<float>(acc, wantNormal ? 3L * total : 1);
            using var devHdr = GpuMemoryStats.Allocate1D<float>(acc, wantHdr ? 3L * total : 1);
            // #1172 / G2.2 — colour-map albedo LUT (GpuAlbedoLut), or the length-1 "off" dummy.
            uint[] alb = albedoLut is { Length: >= 2 } ? albedoLut : GpuKernelUtils.PaletteOff;
            using var devAlbedo = GpuMemoryStats.Allocate1D<uint>(acc, alb.Length);
            devAlbedo.CopyFromCPU(alb);
            // #1173-B / G2.3 — flattened HDRI environment (GpuHdriEnv), or the length-1 "off" dummy.
            uint[] env = hdri is { Length: >= 2 } ? hdri : GpuKernelUtils.PaletteOff;
            using var devHdri = GpuMemoryStats.Allocate1D<uint>(acc, env.Length);
            devHdri.CopyFromCPU(env);
            // #1170 — tiled under the GPU watchdog; byte-identical to one launch.
            var kernel = _kernel;
            var run = GpuTiledDispatch.Run(acc, r, (n, rt) => kernel(n, dev.View, rt, sp, surface, sceneRadius, devLut.View, devDepth.View, devNormal.View, devHdr.View, devAlbedo.View, devHdri.View), ct);
            if (run == GpuDispatchResult.TooSlow)
            {
                // #1169 — this device can't render this kernel in useful time; stay on the CPU.
                LastError = GpuTiledDispatch.TooSlowMessage("Amazing Octahedron");
                s_tooSlow = (acc, LastError);
                return false;
            }
            if (run != GpuDispatchResult.Completed) return false;
            dev.CopyToCPU(outBuffer);
            if (wantDepth) devDepth.CopyToCPU(depthOut!);
            if (wantNormal) devNormal.CopyToCPU(normalOut!);
            if (wantHdr) devHdr.CopyToCPU(hdrOut!);
            return true;
        }
        catch (Exception ex)
        {
            LastError = $"Amazing Octahedron GPU render failed: {ex.Message}";
            GpuAcceleratorHost.ReportRenderFault(acc, ex);
            return false;
        }
    }

    public void Dispose() => _kernel = null;
}
