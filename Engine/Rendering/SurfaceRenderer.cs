// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2439: the renderer the host talks to when its surface can draw pictures itself.

using System;
using FracturingFog.Render;

namespace FracturingFog;

/// <summary>
/// Sends each picture to the user interface's render thread, or to the native renderer when the
/// surface says so. The native renderer stays alive either way: the GPU kernels (escape time, relief,
/// froxels) borrow its device. As it presents nothing while the user interface draws, its device is
/// looked after here, so that a driver reset is still noticed (#1045).
/// </summary>
public sealed class SurfaceRenderer : IFractalRenderer
{
    private readonly IFractalRenderer _native;
    private readonly IPictureSurface _surface;
    private (int W, int H) _size;

    public SurfaceRenderer(IFractalRenderer native, IPictureSurface surface)
    {
        _native = native;
        _surface = surface;
        _size = Fits(surface.OwnPixels);
    }

    public PictureMailbox Pictures => _surface.Pictures;

    // The native window shows it and somebody can see it.
    private bool ByWindow => !_surface.DrawsPictures && _surface.OnScreen;

    public void UpdateTexture(uint[] colorBuffer, int width, int height)
    {
        if (Pictures.Wanted) Pictures.Write(colorBuffer, width, height);
        else Pictures.Missed();
        if (ByWindow) { FitNative(); _native.UpdateTexture(colorBuffer, width, height); }
    }

    public void Render()
    {
        if (ByWindow)
        {
            Pictures.Hand(pace: false);   // to docked views; the wait for the screen is the window's, below
            FitNative();
            _native.Render();
        }
        else { _native.CheckDevice(); Pictures.Hand(VSync); }
    }

    /// <summary>The size pictures are calculated at. The native window keeps its own, which is another
    /// one while an editor has the render docked (#2467), and scales them.</summary>
    public void Resize(int width, int height) { if (ByWindow) FitNative(); }

    // The native window's buffers are left as they are while nobody sees them.
    private void FitNative()
    {
        var now = Fits(_surface.OwnPixels);
        if (now == _size) return;
        _size = now;
        _native.Resize(now.W, now.H);
    }

    private static (int W, int H) Fits((int W, int H) p) => (Math.Max(1, p.W), Math.Max(1, p.H));

    public string RendererDescription => _native.RendererDescription + (_surface.DrawsPictures ? " · Avalonia surface" : " · native window");

    public bool VSync { get => _native.VSync; set => _native.VSync = value; }

    public int DeviceGeneration => _native.DeviceGeneration;
    public string? DeviceStatus => _native.DeviceStatus;
    public IFractalRenderer DeviceOwner => _native;
    public void CheckDevice() => _native.CheckDevice();

    public void Dispose()
    {
        _surface.Pictures.Stop();
        _native.Dispose();
    }
}
