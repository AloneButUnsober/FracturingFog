// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using FracturingFog.Abstractions;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>
/// Avalonia <see cref="NativeControlHost"/> that exposes its child native
/// handle through <see cref="IGpuSurface"/>. The hosted renderer (DirectX 11/12
/// on Windows today; Metal/Vulkan/Skia later) attaches its swap chain to
/// <see cref="Surface"/> and watches the Resized/HandleLost events to manage
/// swap chain lifetime.
///
/// On Windows the native handle is a real HWND created by Avalonia's Win32
/// child window plumbing — drop-in compatible with the existing DXGI
/// CreateSwapChainForHwnd path. On macOS/Linux this control returns the
/// platform-equivalent handle (CAMetalLayer / X11 Window / Wayland surface)
/// and the renderer factory picks a non-DX backend.
/// </summary>
public sealed class GpuSurfaceControl : NativeControlHost
{
    private SurfaceImpl? _surface;

    /// <summary>
    /// The <see cref="IGpuSurface"/> exposed to renderers. Null until the
    /// control has been attached to a visual tree and the native handle has
    /// been created.
    /// </summary>
    public IGpuSurface? Surface => _surface;

    /// <summary>
    /// Fired the first time <see cref="Surface"/> becomes non-null. Renderer
    /// bootstrap code should subscribe here rather than reading
    /// <see cref="Surface"/> in the constructor.
    /// </summary>
    public event EventHandler? SurfaceReady;

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        var handle = base.CreateNativeControlCore(parent);
        double scale = CurrentScaling();
        var (w, h) = ScreenPixels(Bounds.Size, scale, OperatingSystem.IsMacOS());
        _surface = new SurfaceImpl(handle, w, h, PixelsPerUnit(scale, OperatingSystem.IsMacOS()));
        SurfaceReady?.Invoke(this, EventArgs.Empty);
        return handle;
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        _surface?.RaiseHandleLost();
        _surface = null;
        base.DestroyNativeControlCore(control);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var result = base.ArrangeOverride(finalSize);
        QueueSizeCheck();
        return result;
    }

    private TopLevel? _top;
    private bool _checkQueued;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        if (_top != null) _top.ScalingChanged += OnScalingChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_top != null) _top.ScalingChanged -= OnScalingChanged;
        _top = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnScalingChanged(object? sender, EventArgs e) => QueueSizeCheck();

    // #2437: the size FF calculates is the native window's own, in screen pixels, so it is read
    // after Avalonia has placed that window (it does so after the layout pass, and not at all when
    // only the screen's scale changed).
    private void QueueSizeCheck()
    {
        if (_checkQueued) return;
        _checkQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _checkQueued = false;
            if (_surface == null || _top == null) return;
            TryUpdateNativeControlPosition();
            double scale = CurrentScaling();
            var (w, h) = ScreenPixels(Bounds.Size, scale, OperatingSystem.IsMacOS());
            // Avalonia cuts the size to whole pixels in its own arithmetic, which can differ by one.
            if (OperatingSystem.IsWindows() && GetClientRect(_surface.Handle, out var r) && r.Right > 0 && r.Bottom > 0)
                (w, h) = (r.Right, r.Bottom);
            _surface.UpdateSize(w, h, PixelsPerUnit(scale, OperatingSystem.IsMacOS()));
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Screen pixels of a control of this size (#2437). On macOS a native view counts in
    /// points, as Avalonia does, and the system scales its picture.</summary>
    public static (int W, int H) ScreenPixels(Size size, double scale, bool macOS)
    {
        double k = PixelsPerUnit(scale, macOS);
        return ((int)Math.Round(size.Width * k), (int)Math.Round(size.Height * k));
    }

    /// <summary>Picture pixels in one unit of the user interface: 1 on macOS, see <see cref="ScreenPixels"/>.</summary>
    public static double PixelsPerUnit(double scale, bool macOS) => macOS || !(scale > 0) ? 1 : scale;

    [StructLayout(LayoutKind.Sequential)]
    private struct ClientRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out ClientRect rect);

    private double CurrentScaling() => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;

    private sealed class SurfaceImpl : IGpuSurface
    {
        private readonly IPlatformHandle _handle;
        private int _w;
        private int _h;
        private double _dpi;

        public SurfaceImpl(IPlatformHandle handle, int w, int h, double dpi)
        {
            _handle = handle;
            _w = w;
            _h = h;
            _dpi = dpi;
        }

        public GpuSurfaceKind Kind => OperatingSystem.IsWindows()
            ? GpuSurfaceKind.Win32Hwnd
            : OperatingSystem.IsMacOS()
                ? GpuSurfaceKind.CoreAnimationMetalLayer
                : GpuSurfaceKind.X11Window;

        public IntPtr Handle => _handle.Handle;
        public int PixelWidth => _w;
        public int PixelHeight => _h;
        public double DpiScale => _dpi;

        public event EventHandler? Resized;
        public event EventHandler? HandleLost;

        public void UpdateSize(int w, int h, double dpi)
        {
            if (w == _w && h == _h && Math.Abs(dpi - _dpi) < 0.001) return;
            _w = w;
            _h = h;
            _dpi = dpi;
            Resized?.Invoke(this, EventArgs.Empty);
        }

        public void RaiseHandleLost() => HandleLost?.Invoke(this, EventArgs.Empty);
    }
}
