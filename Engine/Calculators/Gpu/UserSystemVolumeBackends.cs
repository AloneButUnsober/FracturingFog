// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserSystemVolumeBackends.cs (#2253, Physics DSL P8 follow-up — epic #2159)
//
// The D3D11 and Vulkan backends of the User System Volume's fate raymarch (one HLSL source,
// Rendering.D3D/UserSystemVolumeKernelSource; the CPU reference is Scattering/UserSystemFateVolume
// .Pixel). They sit next to the Cosmic Web volume's (#2024) and follow its pattern: the Engine does
// not reference the backends, the host and the batch set the factories, each kernel owns its device /
// context, a backend that cannot start is remembered as unavailable, and the field is uploaded once
// per field instance (camera moves only re-march).
//
// The field (UserSystemVolumeField) packs what the CPU keeps in five float grids into two: per cell
// one uint, 0 for an empty cell (coverage 0) or 0x01RRGGBB for a drawn one (coverage 1, the cell's
// colour), and the smoothed coverage the shading gradient is taken on. The kernel rebuilds coverage
// and colour x coverage from the uint exactly as the CPU's grids hold them (0 / 1 and 0..255 are exact
// in float), so the two sample the same numbers. Coverage is 0 or 1 by construction
// (UserSystemFateVolume.Coverage); a field with any other value is not packed and the CPU marches.
//
// Choice (FF_GPU_USER_SYSTEM_VOLUME, or Selection for tests):
//   auto    D3D11, else Vulkan, else the CPU;
//   d3d11 / vulkan  that backend only (the CPU when it is unavailable);
//   cpu     always the CPU reference.
// On top of the choice, the frame's gate (OdeGpuRoute.Gate: GPU compute in the live view, GPU render
// elsewhere, --gpu off) decides whether the GPU is used at all, as for the trace.

using System;
using System.Threading;

using FracturingFog.CosmicWeb;

namespace FracturingFog.Calculators.Gpu;

/// <summary>#2253 — the packed field of a User System Volume frame: per cell 0 (empty) or 0x01RRGGBB
/// (coverage 1, the colour), and the smoothed coverage (the shading gradient's field).</summary>
public sealed class UserSystemVolumeField
{
    public int Grid { get; }
    public uint[] Cells { get; }
    public float[] Smooth { get; }

    public UserSystemVolumeField(int grid, uint[] cells, float[] smooth)
    {
        Grid = grid; Cells = cells; Smooth = smooth;
    }

    /// <summary>The flag that marks a drawn cell (coverage 1).</summary>
    public const uint Drawn = 0x01000000u;

    /// <summary>The cells for the colours (0xAARRGGBB) and a 0 / 1 coverage; null when a coverage is neither
    /// (the CPU marches such a field). The cells hold the coverage exactly, so equal cells mean an equal
    /// smoothed coverage too.</summary>
    public static uint[]? PackCells(uint[] colours, float[] cover)
    {
        var cells = new uint[cover.Length];
        for (int i = 0; i < cover.Length; i++)
        {
            float w = cover[i];
            if (w == 0f) continue;
            if (w != 1f) return null;
            cells[i] = Drawn | (colours[i] & 0x00FFFFFFu);
        }
        return cells;
    }
}

/// <summary>#2253 — a GPU backend for the User System Volume's fate raymarch.</summary>
public interface IUserSystemVolumeKernel : IDisposable
{
    /// <summary>"D3D11" or "Vulkan".</summary>
    string Backend { get; }
    string DeviceName { get; }
    string LastError { get; }
    /// <summary>Raymarch a frame; null on failure or cancellation (the caller marches on the CPU). The field is
    /// uploaded once per <see cref="UserSystemVolumeField"/> instance.</summary>
    CosmicWebVolumeFrame? Render(in CosmicWebVolumeParams p, UserSystemVolumeField field, CancellationToken ct = default);
    /// <summary>The longest single dispatch of the last frame, in ms (the GPU timeout budget; the probe reports it).</summary>
    double LongestPassMs { get; }
}

public static class UserSystemVolumeBackends
{
    public enum Choice { Auto, Cpu, D3D11, Vulkan }

    public const string EnvName = "FF_GPU_USER_SYSTEM_VOLUME";

    public static Func<IUserSystemVolumeKernel?>? D3D11Factory { get; set; }
    public static Func<IUserSystemVolumeKernel?>? VulkanFactory { get; set; }

    private static readonly object s_gate = new();
    private static IUserSystemVolumeKernel? s_d3d11, s_vulkan;
    private static bool s_d3d11Failed, s_vulkanFailed;

    /// <summary>The backend choice (env FF_GPU_USER_SYSTEM_VOLUME); a set value overrides for the calling thread only (tests).</summary>
    public static Choice Selection
    {
        get => t_selection ?? s_env;
        set => t_selection = value;
    }
    [ThreadStatic] private static Choice? t_selection;
    private static readonly Choice s_env = Parse(Environment.GetEnvironmentVariable(EnvName));

    public static Choice Parse(string? s) => (s ?? "").Trim().ToLowerInvariant() switch
    {
        "cpu" or "off" or "0" => Choice.Cpu,
        "d3d11" or "d3d" or "dx11" => Choice.D3D11,
        "vulkan" or "vk" => Choice.Vulkan,
        _ => Choice.Auto,
    };

    public static IUserSystemVolumeKernel? D3D11 => Get(ref s_d3d11, ref s_d3d11Failed, D3D11Factory);
    public static IUserSystemVolumeKernel? Vulkan => Get(ref s_vulkan, ref s_vulkanFailed, VulkanFactory);

    private static IUserSystemVolumeKernel? Get(ref IUserSystemVolumeKernel? slot, ref bool failed, Func<IUserSystemVolumeKernel?>? factory)
    {
        lock (s_gate)
        {
            if (slot != null || failed || factory == null) return slot;
            try { slot = factory(); }
            catch (Exception) { slot = null; }
            if (slot == null) failed = true;
            return slot;
        }
    }

    /// <summary>The kernel for <paramref name="choice"/>, or null for the CPU.</summary>
    public static IUserSystemVolumeKernel? KernelFor(Choice choice) => choice switch
    {
        Choice.Cpu => null,
        Choice.D3D11 => D3D11,
        Choice.Vulkan => Vulkan,
        _ => D3D11 ?? Vulkan,
    };

    /// <summary>Reset the cached kernels (tests).</summary>
    public static void ResetForTests()
    {
        lock (s_gate)
        {
            try { s_d3d11?.Dispose(); } catch { }
            try { s_vulkan?.Dispose(); } catch { }
            s_d3d11 = s_vulkan = null;
            s_d3d11Failed = s_vulkanFailed = false;
        }
    }
}
