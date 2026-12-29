// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// IFractalRenderer.cs
// Shared abstraction for renderer implementations. Lives in Abstractions so
// Phase 2.4 cross-platform backends (Rendering.Silk OpenGL/Vulkan, Skia
// future) can implement it without referencing the main WinExe.
//
// Namespace deliberately kept at FracturingFog (not FracturingFog.Abstractions)
// so the legacy WinForms shell and the existing Vortice DX renderers continue
// to compile against the same fully-qualified name they always did.

using System;

namespace FracturingFog;

/// <summary>
/// Common interface implemented by DirectXRenderer (D3D11), DirectX12Renderer
/// (D3D12), and SilkGLRenderer (OpenGL 3.3 — Linux/Mac). Exposes only what
/// MainForm / FractalRenderHost need.
/// </summary>
public interface IFractalRenderer : IDisposable
{
    /// <summary>Uploads a new BGRA pixel buffer and displays it on the next Render() call.</summary>
    void UpdateTexture(uint[] colorBuffer, int width, int height);

    /// <summary>Presents the current texture to the screen. Call from the UI idle loop.</summary>
    void Render();

    /// <summary>Resizes the swap chain and render target to match the new client area.</summary>
    void Resize(int width, int height);

    /// <summary>Human-readable renderer name shown in the System Info dialog.</summary>
    string RendererDescription { get; }

    /// <summary>
    /// When true (default), Present blocks for vertical blank — caps to
    /// monitor refresh. Flip false during video recording or a single-image
    /// blocking render so Present returns immediately and the calc loop is
    /// not paced by the display.
    /// </summary>
    bool VSync { get; set; }

    /// <summary>#1045 — moves on each time the renderer rebuilt its GPU device
    /// after a device loss (driver reset). GPU compute kernels built on the old
    /// device are dead; the host rebuilds them when this changes. 0 for a
    /// renderer that never rebuilds.</summary>
    int DeviceGeneration => 0;

    /// <summary>#1045 — the latest device-loss status for the status bar ("GPU
    /// reset: display restored", "... restart the app"), or null.</summary>
    string? DeviceStatus => null;

    /// <summary>#2439 — the renderer that owns the GPU device the compute kernels
    /// may borrow: this one, unless it only passes pictures on.</summary>
    IFractalRenderer DeviceOwner => this;

    /// <summary>#2439 — look whether the GPU device is still there, and rebuild it if
    /// not (#1045). For a renderer that presents nothing for a while; Render,
    /// UpdateTexture and Resize notice a loss by themselves.</summary>
    void CheckDevice() { }

    /// <summary>#2439 / #2467 — the finished pictures, for views the user interface draws itself; null when
    /// this renderer only shows them in its own window.</summary>
    FracturingFog.Render.PictureMailbox? Pictures => null;
}
