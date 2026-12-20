// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2196 (U0, epic #2195) — one adapter picker for every D3D11 / D3D12 device FF creates.
//
// D3D11CreateDevice(null, Hardware, ...) takes the DXGI *default* adapter: on a hybrid laptop,
// or a desktop whose display is on the integrated GPU, that can be the iGPU rather than the
// discrete card. Every device creation now goes through D3DAdapters.CreateDevice, which asks
// DXGI for the high-performance adapter (IDXGIFactory6.EnumAdapterByGpuPreference with
// DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE, Windows 10 1803+), or, where that interface is missing,
// the hardware adapter with the most dedicated video memory. On a one-GPU machine both are the
// default adapter, so nothing changes there.
//
// FF_GPU_ADAPTER overrides the choice: an index (as `--gpuinfo` lists the adapters), a part of
// the adapter's name ("5080", "intel"), or "default" for the old behaviour (the DXGI default
// adapter). WARP devices (tests, probes) are unaffected. A device that cannot be created on
// the chosen adapter falls back to the default adapter, and LastNote says so.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;
using FracturingFog.Render;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace FracturingFog.Rendering;

[SupportedOSPlatform("windows")]
public static class D3DAdapters
{
    /// <summary>The override switch (EnvVarCatalog).</summary>
    public const string EnvName = GpuAdapterChoice.EnvName;

    /// <summary>The adapters DXGI reports, with their high-performance rank. Empty when DXGI fails.</summary>
    public static IReadOnlyList<GpuAdapterInfo> List()
    {
        var list = new List<GpuAdapterInfo>();
        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            for (uint i = 0; factory.EnumAdapters1(i, out IDXGIAdapter1? a).Success && a != null; i++)
            {
                using (a)
                {
                    var d = a.Description1;
                    var (compute, graphics) = Preemption(a);   // #2302
                    list.Add(new GpuAdapterInfo((int)i, d.Description.TrimEnd('\0').Trim(), (ulong)d.DedicatedVideoMemory,
                        (d.Flags & AdapterFlags.Software) != 0, d.VendorId, d.DeviceId, LuidValue(d.Luid),
                        ComputePreemption: compute, GraphicsPreemption: graphics));
                }
            }
            using var f6 = factory.QueryInterfaceOrNull<IDXGIFactory6>();
            if (f6 != null)
            {
                for (uint r = 0; ; r++)
                {
                    if (f6.EnumAdapterByGpuPreference(r, GpuPreference.HighPerformance, out IDXGIAdapter1? a).Failure || a == null) break;
                    using (a)
                    {
                        long luid = LuidValue(a.Description1.Luid);
                        int at = list.FindIndex(x => x.Luid == luid);
                        if (at >= 0 && list[at].HighPerformanceRank < 0) list[at] = list[at] with { HighPerformanceRank = (int)r };
                    }
                }
            }
        }
        catch (Exception) { /* no DXGI: no adapters listed, devices use the runtime default */ }
        return list;
    }

    private static long LuidValue(Vortice.Luid l) => ((long)l.HighPart << 32) | l.LowPart;

    /// <summary>#2302 — the adapter's compute and graphics preemption granularities
    /// (DXGI_ADAPTER_DESC2 through IDXGIAdapter2.GetDesc2; Microsoft Learn,
    /// Docs/Resources-Bibliography.md#windows-tdr), or -1 each without IDXGIAdapter2.</summary>
    private static (int Compute, int Graphics) Preemption(IDXGIAdapter1 adapter)
    {
        try
        {
            using var a2 = adapter.QueryInterfaceOrNull<IDXGIAdapter2>();
            if (a2 == null) return (-1, -1);
            var d = a2.Description2;
            return ((int)d.ComputePreemptionGranularity, (int)d.GraphicsPreemptionGranularity);
        }
        catch (Exception) { return (-1, -1); }
    }

    /// <summary>#2302 — the compute preemption granularity of the adapter with LUID
    /// <paramref name="luid"/> (a Vulkan device's deviceLUID), or -1 when none matches.
    /// ShallowBandBudget.PreemptionForLuid points here in the Windows build.</summary>
    public static int ComputePreemptionForLuid(long luid)
        => List().FirstOrDefault(a => a.Luid == luid)?.ComputePreemption ?? -1;

    /// <summary>The adapter hardware devices go on, from the process environment.</summary>
    public static GpuAdapterChoice Choose() => GpuAdapterChoice.Choose(List(), Environment.GetEnvironmentVariable(EnvName));

    /// <summary>The note of the last hardware device creation: the adapter and why, or the
    /// fallback when the chosen adapter failed. For the perf HUD and `--gpuinfo`.</summary>
    public static string LastNote { get; private set; } = "";

    /// <summary>D3D11CreateDevice on the chosen adapter (<paramref name="driver"/> Hardware), or as
    /// asked for any other driver type (WARP, Reference). Falls back to the default adapter when the
    /// chosen one cannot make the device.</summary>
    public static SharpGen.Runtime.Result CreateDevice(DriverType driver, DeviceCreationFlags flags, FeatureLevel[]? featureLevels,
        out ID3D11Device? device, out FeatureLevel featureLevel, out ID3D11DeviceContext? context)
    {
        if (driver == DriverType.Hardware)
        {
            var choice = Choose();
            if (choice.Index is int idx)
            {
                try
                {
                    using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
                    if (factory.EnumAdapters1((uint)idx, out IDXGIAdapter1? adapter).Success && adapter != null)
                    {
                        using (adapter)
                        {
                            var hr = D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, flags, featureLevels!,
                                out device, out featureLevel, out context);
                            if (hr.Success && device != null && context != null)
                            {
                                LastNote = $"{adapter.Description1.Description.TrimEnd('\0').Trim()} ({choice.Reason})";
                                return hr;
                            }
                            context?.Dispose(); device?.Dispose();
                            LastNote = $"adapter {idx} failed (0x{hr.Code:X8}); default adapter";
                        }
                    }
                }
                catch (Exception ex) { LastNote = $"adapter {idx} failed ({ex.Message}); default adapter"; }
            }
            else LastNote = choice.Reason;
        }
        return D3D11.D3D11CreateDevice(null, driver, flags, featureLevels!, out device, out featureLevel, out context);
    }

    /// <summary>CreateDevice without the feature-level out.</summary>
    public static SharpGen.Runtime.Result CreateDevice(DriverType driver, DeviceCreationFlags flags, FeatureLevel[]? featureLevels,
        out ID3D11Device? device, out ID3D11DeviceContext? context)
        => CreateDevice(driver, flags, featureLevels, out device, out _, out context);

    /// <summary>The DXGI adapter for D3D12CreateDevice (null = the default adapter). The caller disposes it.</summary>
    public static IDXGIAdapter1? AdapterForD3D12()
    {
        var choice = Choose();
        if (choice.Index is not int idx) return null;
        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            return factory.EnumAdapters1((uint)idx, out IDXGIAdapter1? a).Success ? a : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>The name of the adapter with <paramref name="luid"/> (a D3D12 device's AdapterLuid), or "".</summary>
    public static string NameForLuid(Vortice.Luid luid) => NameForLuid(LuidValue(luid));

    /// <summary>The name of the adapter with LUID <paramref name="v"/>, or "".</summary>
    public static string NameForLuid(long v)
    {
        return List().FirstOrDefault(a => a.Luid == v)?.Name ?? "";
    }

    /// <summary>The name of the adapter <paramref name="device"/> runs on ("WARP" for the software
    /// rasteriser), or <paramref name="fallback"/>.</summary>
    public static string DeviceName(ID3D11Device device, string fallback = "D3D11 device")
    {
        try
        {
            using var dxgi = device.QueryInterface<IDXGIDevice>();
            using var adapter = dxgi.GetAdapter();
            string name = adapter.Description.Description.TrimEnd('\0').Trim();
            return name.Length > 0 ? name : fallback;
        }
        catch (Exception) { return fallback; }
    }
}
