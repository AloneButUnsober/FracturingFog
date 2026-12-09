// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2203 — which ILGPU device FF's 3-D fractal kernels and GPU post-FX go on.
//
// The ILGPU twin of GpuAdapterChoice (#2196, which covers the D3D11 / D3D12 devices). The
// pure half: given the devices an ILGPU context lists and FF_GPU_ADAPTER's value, choose one.
// Engine's GpuAcceleratorHost builds the list from ILGPU and creates the accelerator. Lives
// here, in a net10.0 assembly, so Server.Tests can check the rules without a GPU.
//
// Before #2203 the first fp64 GPU in ILGPU's order won. On a hybrid machine whose integrated
// GPU reports fp64 over OpenCL (seen: Intel Core Ultra 7 270K Plus + RTX 5080), that was the
// integrated GPU, so every 3-D GPU frame ran there instead of on the discrete card.
//
// Rules (only Cuda / OpenCL devices count as GPUs; with requireFloat64, only fp64 ones):
//   - unset / "auto": rank CUDA first, then OpenCL devices not from Intel, then Intel OpenCL
//     (Intel's OpenCL GPUs are integrated, or Arc cards that report no fp64); ties go to the
//     device with the most memory, then ILGPU's order. ILGPU 1.5 exposes no integrated /
//     unified-memory flag, so vendor and memory are the signals it has. The memory figure is
//     only a tie-break inside a rank: ILGPU 1.5.3 reported ~0 for a CUDA GT 710 on the dev
//     machine (--gpuinfo), so it never decides between kinds.
//   - "default": the first GPU in ILGPU's order (the behaviour before #2203).
//   - other text: the first GPU whose name contains it (case-insensitive). A number is
//     text here ("5080"); a DXGI adapter index matches no device name and says so.
//   - an override that matches nothing, or names a device without fp64, falls back to
//     "auto" and says so.

using System;
using System.Collections.Generic;
using System.Linq;

namespace FracturingFog.Render
{
    /// <summary>One ILGPU device, in the context's enumeration order.</summary>
    /// <param name="Order">Position in <c>Context.Devices</c>.</param>
    /// <param name="Kind">The ILGPU accelerator type: "Cuda", "OpenCL", "CPU", "Velocity".</param>
    /// <param name="Vendor">The OpenCL vendor name, or "NVIDIA" for CUDA, or "" when unknown.</param>
    /// <param name="MemoryBytes">The device memory ILGPU reports.</param>
    /// <param name="Float64">Whether the device runs double-precision kernels.</param>
    public sealed record ComputeDeviceInfo(int Order, string Kind, string Name, string Vendor, long MemoryBytes, bool Float64)
    {
        /// <summary>A GPU accelerator (CUDA or OpenCL), not a CPU backend.</summary>
        public bool IsGpu => Kind.Equals("Cuda", StringComparison.OrdinalIgnoreCase)
                          || Kind.Equals("OpenCL", StringComparison.OrdinalIgnoreCase);

        /// <summary>An Intel OpenCL device: integrated graphics, or an Arc card.</summary>
        public bool IsIntel => Vendor.Contains("Intel", StringComparison.OrdinalIgnoreCase)
                            || Name.Contains("Intel", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Which ILGPU device to create the accelerator on, and why.</summary>
    /// <param name="Order">The device's position in <c>Context.Devices</c>, or null when no GPU qualifies.</param>
    /// <param name="Reason">Short reason, for <c>--gpuinfo</c> and Help → Hardware.</param>
    public readonly record struct ComputeDeviceChoice(int? Order, string Reason)
    {
        /// <summary>The device for <paramref name="setting"/> (FF_GPU_ADAPTER's value). With
        /// <paramref name="requireFloat64"/>, devices without fp64 never qualify (the 3-D
        /// fractal kernels are double precision, #749).</summary>
        public static ComputeDeviceChoice Choose(IReadOnlyList<ComputeDeviceInfo> devices, string? setting, bool requireFloat64 = true)
        {
            var eligible = devices.Where(d => d.IsGpu && (!requireFloat64 || d.Float64)).ToList();
            string v = (setting ?? "").Trim();
            string env = GpuAdapterChoice.EnvName;

            if (eligible.Count == 0)
                return new(null, requireFloat64 ? "no fp64 GPU device" : "no GPU device");

            if (v.Equals("default", StringComparison.OrdinalIgnoreCase))
            {
                var first = eligible.OrderBy(d => d.Order).First();
                return new(first.Order, $"first GPU ILGPU lists ({env}=default)");
            }
            if (v.Length > 0 && !v.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                var hit = eligible.Where(d => d.Name.Contains(v, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(d => d.Order).FirstOrDefault();
                if (hit != null) return new(hit.Order, $"{env}={v}");
                var auto = Auto(eligible);
                bool namedNoFp64 = requireFloat64 && devices.Any(d =>
                    d.IsGpu && !d.Float64 && d.Name.Contains(v, StringComparison.OrdinalIgnoreCase));
                string why = namedNoFp64 ? "names a device without fp64" : "matches no compute device";
                return auto with { Reason = $"{env}={v} {why}; {auto.Reason}" };
            }
            return Auto(eligible);
        }

        /// <summary>Rank: CUDA (0), OpenCL not from Intel (1), Intel OpenCL (2).</summary>
        public static int Rank(ComputeDeviceInfo d)
            => d.Kind.Equals("Cuda", StringComparison.OrdinalIgnoreCase) ? 0 : d.IsIntel ? 2 : 1;

        private static ComputeDeviceChoice Auto(List<ComputeDeviceInfo> eligible)
        {
            var best = eligible.OrderBy(Rank).ThenByDescending(d => d.MemoryBytes).ThenBy(d => d.Order).First();
            string why = Rank(best) switch
            {
                0 => "CUDA GPU",
                1 => eligible.Any(d => d.IsIntel) ? "discrete-class GPU over Intel graphics" : "GPU",
                _ => "only Intel graphics available",
            };
            if (eligible.Count(d => Rank(d) == Rank(best)) > 1) why += ", most memory";
            return new(best.Order, why);
        }
    }
}
