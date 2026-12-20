// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// FracturingFog.Win/WindowsBootstrap.cs
//
// S-X1 carve (2026-06-23). Installs Windows-only services into the
// cross-platform AvaloniaShellBootstrap (in FracturingFog.Hosting) before
// the Avalonia shell boots:
//
//   * IHardwareInfoProvider     ← WindowsD3D11HardwareInfoProvider (Rendering.D3D)
//   * GpuKernelFactoryHook      ← DirectXRenderer downcast + MandelbrotGpuKernel (Rendering.D3D)
//   * NativeVideoWriterFactoryHook ← Mp4Writer (Rendering.D3D — Media Foundation)
//   * NativeInputBridge         ← NativeMouseForwarder subclass + Win32 GetPixel sampling
//
// FracturingFog.Win owns NativeMouseForwarder, references Rendering.D3D and
// Hosting, and is the only place the AvaloniaShellBootstrap hook surface is
// wired on Windows. The cross-platform FracturingFog.App skips this install
// entirely on Linux/macOS so the hooks stay null and the bootstrap takes its
// cross-plat code paths (Silk renderer, ffmpeg-only video, Avalonia pointer
// events, no eyedropper).

using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using FracturingFog.Hosting;
using FracturingFog.Input;
using FracturingFog.Rendering;

namespace FracturingFog.Win;

[SupportedOSPlatform("windows")]
public static class WindowsBootstrap
{
    /// <summary>
    /// Wire the Windows-only hooks on
    /// <see cref="AvaloniaShellBootstrap"/>. Call before
    /// <c>AvaloniaShell.Run</c> on every Windows entry point (legacy
    /// WinExe and the cross-plat App on its win-x64 leg).
    /// </summary>
    /// <summary>VLAO audit #291 — wire only the batch video-writer hook.
    /// The headless <c>--batch</c> dispatch runs before <see cref="Install"/>
    /// on the legacy WinExe, so that entry point calls this directly to keep
    /// Media-Foundation MP4 output (with the CLI-requested fps) available.
    /// Idempotent; safe to call again from <see cref="Install"/>.</summary>
    public static void InstallBatchVideoHook()
    {
        if (!OperatingSystem.IsWindows()) return;
        BootstrapHooks.BatchVideoWriterFactoryHook = (path, w, h, fps) =>
        {
            try { return new FracturingFog.Mp4Writer(path, w, h, fps); }
            catch { return null; /* MF init failed → BatchRenderer falls through to ffmpeg */ }
        };
    }

    /// <summary>#1611 — the headless (--batch) GPU kernel factory: D3D11 on a device
    /// of its own (the batch has no renderer to borrow one from). Lazy: nothing is
    /// created until the batch asks for it.</summary>
    /// <summary>#2302 — lets the Vulkan kernel read the compute preemption granularity of the
    /// DXGI adapter that is its device (by LUID), for its shallow band target.</summary>
    public static void InstallPreemptionHook()
    {
        if (!OperatingSystem.IsWindows()) return;
        FracturingFog.Rendering.ShallowBandBudget.PreemptionForLuid ??= FracturingFog.Rendering.D3DAdapters.ComputePreemptionForLuid;
    }

    public static void InstallBatchGpuHook()
    {
        if (!OperatingSystem.IsWindows()) return;
        InstallPreemptionHook();   // #2302
        BootstrapHooks.HeadlessGpuKernelFactoryHook =
            () => FracturingFog.Rendering.MandelbrotGpuKernel.TryCreateWithOwnDevice();
        // #1620 — the relief and froxel kernels share that kernel's device, context
        // and gate, as the live hooks below share the renderer's.
        BootstrapHooks.HeadlessReliefKernelFactoryHook = k =>
            k is FracturingFog.Rendering.MandelbrotGpuKernel mk
                ? new FracturingFog.Rendering.ReliefRaymarchGpuKernel(mk.SharedDevice.Device, mk.SharedDevice.Context, mk.SharedDevice.Gate)
                : null;
        BootstrapHooks.HeadlessFroxelKernelFactoryHook = k =>
            k is FracturingFog.Rendering.MandelbrotGpuKernel mk
                ? new FracturingFog.Rendering.FroxelGpuKernel(mk.SharedDevice.Device, mk.SharedDevice.Context, mk.SharedDevice.Gate)
                : null;
    }

    public static void Install()
    {
        if (!OperatingSystem.IsWindows()) return;

        // S-X1b — cross-platform RendererFactory (Engine) dispatches Win32
        // HWND surfaces through Win32HwndBackend. Wire the DirectX 11/12
        // factory + probe before any surface arrives so the bootstrap's
        // RendererFactory.Create(surface) call takes the DX path on Windows.
        FracturingFog.RendererFactory.Win32HwndBackend =
            (hwnd, w, h, force) => FracturingFog.WindowsDxRendererFactory.Create(hwnd, w, h, force);
        FracturingFog.RendererFactory.Win32ProbeBackend =
            () => FracturingFog.WindowsDxRendererFactory.ProbeDescription();

        BootstrapHooks.HardwareInfoProvider =
            new WindowsD3D11HardwareInfoProvider();

        BootstrapHooks.GpuKernelFactoryHook = (renderer, gate) =>
        {
            if (renderer is FracturingFog.DirectXRenderer dx
                && dx.TryGetD3D11(out var dev, out var ctx))
            {
                return new FracturingFog.Rendering.MandelbrotGpuKernel(dev, ctx, gate);
            }
            return null;
        };

        // #162 (Slice 3d): relief-raymarch kernel over the SAME D3D11 device/context
        // the escape-time kernel uses (shared gate serialises with renderer.Render).
        BootstrapHooks.ReliefKernelFactoryHook = (renderer, gate) =>
        {
            if (renderer is FracturingFog.DirectXRenderer dx
                && dx.TryGetD3D11(out var dev, out var ctx))
            {
                return new FracturingFog.Rendering.ReliefRaymarchGpuKernel(dev, ctx, gate);
            }
            return null;
        };

        // #1972: the black hole trace's D3D11 backend, on a device of its own (created on first use,
        // only when ILGPU is unavailable or FF_GPU_BLACK_HOLE_BACKEND=d3d11). Live and batch alike.
        FracturingFog.Calculators.Gpu.BlackHoleTraceBackends.D3D11Factory = () => BlackHoleD3D11Kernel.TryCreateWithOwnDevice();
        // #2024: the Cosmic Web volume raymarch's D3D11 backend (own device, created on first volume frame).
        FracturingFog.Calculators.Gpu.CosmicWebVolumeBackends.D3D11Factory = () => CosmicWebVolumeD3D11Kernel.TryCreateWithOwnDevice();
        // #2049: the ODE families' D3D11 backend (own device, created on first GPU frame).
        FracturingFog.Calculators.Gpu.OdeTraceBackends.D3D11Factory = () => OdeD3D11Kernel.TryCreateWithOwnDevice();
        // #2253: the User System Volume's fate raymarch (D3D11 first in auto, then Vulkan).
        FracturingFog.Calculators.Gpu.UserSystemVolumeBackends.D3D11Factory = () => UserSystemVolumeD3D11Kernel.TryCreateWithOwnDevice();

        // S6 (#408): froxel-volume kernel over the SAME D3D11 device/context the
        // relief kernel uses (shared gate serialises the froxel + relief dispatches).
        BootstrapHooks.FroxelKernelFactoryHook = (renderer, gate) =>
        {
            if (renderer is FracturingFog.DirectXRenderer dx
                && dx.TryGetD3D11(out var dev, out var ctx))
            {
                return new FracturingFog.Rendering.FroxelGpuKernel(dev, ctx, gate);
            }
            return null;
        };

        BootstrapHooks.NativeVideoWriterFactoryHook = (path, w, h) =>
        {
            try { return new FracturingFog.Mp4Writer(path, w, h); }
            catch { return null; /* MF init failed → bootstrap falls through to ffmpeg */ }
        };

        InstallBatchVideoHook();
        InstallBatchGpuHook();   // #1611

        BootstrapHooks.NativeInputBridge = new WindowsNativeInputBridge();

        // S-X8 (2026-06-27) — desktop pixel sampler. Was wired only from the
        // legacy WinExe's Program.cs via WinExeColorSampleBridge (WinForms-
        // bound DesktopEyedropper wrapper), so FracturingFog.App on Windows
        // left the bridge null and the Color Theme Editor's Eyedropper
        // silently no-op'd. WindowsColorSampleBridge has no WinForms dep so
        // it works from both entry points.
        if (BootstrapHooks.ColorSampleBridge == null)
            BootstrapHooks.ColorSampleBridge = new WindowsColorSampleBridge();
    }
}

[SupportedOSPlatform("windows")]
internal sealed class WindowsNativeInputBridge : INativeInputBridge
{
    public void Attach(IntPtr surfaceHandle, IFractalInputController input)
        => NativeMouseForwarder.Attach(surfaceHandle, input);

    public void Detach() => NativeMouseForwarder.Detach();

    public Action<bool>? ContextMenuRequested
    {
        set => NativeMouseForwarder.ContextMenuRequested = value;
    }

    public Action? FocusRequested
    {
        set => NativeMouseForwarder.FocusRequested = value;
    }

    public Func<bool>? LeftDragWindowHook
    {
        set => NativeMouseForwarder.LeftDragWindowHook = value;
    }

    public Func<int, int, bool>? InspectClickHook
    {
        set => NativeMouseForwarder.InspectClickHook = value;
    }

    public bool TrySampleClient(IntPtr surfaceHandle, int clientX, int clientY,
                                 out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        var pt = new POINT { X = clientX, Y = clientY };
        if (!ClientToScreen(surfaceHandle, ref pt)) return false;

        // Win32 screen-pixel grab. Mirrors what DesktopEyedropper.SamplePixel
        // does via GDI+ CopyFromScreen, but stays inside FracturingFog.Win
        // so the bridge has no System.Drawing / WinForms dep.
        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return false;
        try
        {
            uint colorRef = GetPixel(screenDc, pt.X, pt.Y);
            if (colorRef == CLR_INVALID) return false;
            r = (byte)(colorRef & 0xFF);
            g = (byte)((colorRef >> 8) & 0xFF);
            b = (byte)((colorRef >> 16) & 0xFF);
            return true;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    private const uint CLR_INVALID = 0xFFFFFFFF;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr hdc, int nXPos, int nYPos);
}
