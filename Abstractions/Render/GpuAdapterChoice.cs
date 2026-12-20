// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2196 (U0, epic #2195) — which graphics adapter FF's D3D11 / D3D12 devices go on.
//
// The pure half of the picker (Rendering.D3D's D3DAdapters enumerates DXGI and creates the
// devices): given the adapters DXGI lists and FF_GPU_ADAPTER's value, choose one. Lives here,
// in a net10.0 assembly, so Server.Tests can check the rules without a D3D11 device.
//
// Rules:
//   - unset / "auto": the first hardware adapter in DXGI's high-performance order
//     (IDXGIFactory6.EnumAdapterByGpuPreference, HIGH_PERFORMANCE); where that API is missing,
//     the hardware adapter with the most dedicated video memory. On a one-GPU machine that is
//     the default adapter, so nothing changes there.
//   - "default": the DXGI default adapter (adapter 0, the behaviour before #2196).
//   - a number: that adapter, by DXGI index (as `--gpuinfo` lists them); a number that is no
//     index ("5080") is tried as part of a name.
//   - other text: the first adapter whose name contains it (case-insensitive), hardware first.
//   - an override that matches nothing falls back to "auto" and says so.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FracturingFog.Render
{
    /// <summary>One DXGI adapter, in DXGI enumeration order (index 0 = the default adapter).</summary>
    /// <param name="Index">Position in IDXGIFactory1.EnumAdapters1 order; what FF_GPU_ADAPTER's index means.</param>
    /// <param name="HighPerformanceRank">Position in DXGI's high-performance order (0 = first), or -1
    /// when the GPU preference API is unavailable.</param>
    /// <param name="ComputePreemption">#2302 — DXGI_ADAPTER_DESC2.ComputePreemptionGranularity
    /// (DXGI_COMPUTE_PREEMPTION_GRANULARITY: 0 DMA buffer, 1 dispatch, 2 thread group, 3 thread,
    /// 4 instruction), or -1 when the adapter has no IDXGIAdapter2.</param>
    /// <param name="GraphicsPreemption">#2302 — DXGI_ADAPTER_DESC2.GraphicsPreemptionGranularity, or -1.</param>
    public sealed record GpuAdapterInfo(int Index, string Name, ulong DedicatedVideoMemory, bool Software,
        uint VendorId, uint DeviceId, long Luid, int HighPerformanceRank = -1,
        int ComputePreemption = -1, int GraphicsPreemption = -1);

    /// <summary>Which adapter to create hardware devices on, and why.</summary>
    /// <param name="Index">The adapter's DXGI index, or null for the runtime's default adapter.</param>
    /// <param name="Reason">Short reason, for `--gpuinfo` and the perf HUD.</param>
    public readonly record struct GpuAdapterChoice(int? Index, string Reason)
    {
        /// <summary>The override switch (EnvVarCatalog).</summary>
        public const string EnvName = "FF_GPU_ADAPTER";

        /// <summary>The adapter for <paramref name="setting"/> (FF_GPU_ADAPTER's value).</summary>
        public static GpuAdapterChoice Choose(IReadOnlyList<GpuAdapterInfo> adapters, string? setting)
        {
            string v = (setting ?? "").Trim();
            if (v.Equals("default", StringComparison.OrdinalIgnoreCase))
                return new(null, $"default adapter ({EnvName}=default)");
            if (v.Length > 0 && !v.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                // A number is an adapter index; one that is not ("5080") is tried as part of a name.
                GpuAdapterInfo? hit = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx)
                    ? adapters.FirstOrDefault(a => a.Index == idx)
                    : null;
                hit ??= adapters.Where(a => a.Name.Contains(v, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(a => a.Software ? 1 : 0).ThenBy(a => a.Index).FirstOrDefault();
                if (hit != null) return new(hit.Index, $"{EnvName}={v}");
                var auto = Auto(adapters);
                return auto with { Reason = $"{EnvName}={v} matches no adapter; {auto.Reason}" };
            }
            return Auto(adapters);
        }

        private static GpuAdapterChoice Auto(IReadOnlyList<GpuAdapterInfo> adapters)
        {
            var hardware = adapters.Where(a => !a.Software).ToList();
            if (hardware.Count == 0) return new(null, "default adapter (no hardware adapter listed)");
            var ranked = hardware.Where(a => a.HighPerformanceRank >= 0).OrderBy(a => a.HighPerformanceRank).FirstOrDefault();
            if (ranked != null) return new(ranked.Index, "high-performance GPU");
            var most = hardware.OrderByDescending(a => a.DedicatedVideoMemory).ThenBy(a => a.Index).First();
            return new(most.Index, "most video memory (no GPU preference API)");
        }

        /// <summary>A short form of an adapter name for the status bar: vendor and brand words
        /// dropped ("NVIDIA GeForce RTX 5080" → "RTX 5080", "Intel(R) UHD Graphics 770" →
        /// "UHD Graphics 770", "Cuda NVIDIA GeForce GT 710" → "Cuda GT 710", "Microsoft Basic
        /// Render Driver" → "WARP").</summary>
        public static string ShortName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "GPU";
            string s = name.Trim();
            if (s.Contains("Basic Render Driver", StringComparison.OrdinalIgnoreCase)) return "WARP";
            foreach (var junk in new[] { "(R)", "(TM)", "(tm)", "(r)" }) s = s.Replace(junk, "", StringComparison.Ordinal);
            var drop = new[] { "NVIDIA", "GeForce", "Intel", "AMD", "Microsoft" };
            s = string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(w => !drop.Contains(w, StringComparer.OrdinalIgnoreCase)));
            return s.Length == 0 ? name.Trim() : s;
        }
    }
}
