// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// LiveSeedIterations.cs — #1426
//
// The iteration count the Command builder's live seed emits. It follows the live
// calculator's own choice (a lock, then a saved / explore count, then the quality
// formula), and then the cap the iteration rescue raised the frame on screen to
// (SM-1 #1267 for a wholly in-set frame, #1426 for a partly short one): the host
// reports that on the frame (RenderFrameInfo.IterationsRaised). Without it, batch
// rendered the seed's --iterations, which turns the rescue off, at the unraised cap:
// the solid or partly black frame the live view had replaced.

using System;

using FracturingFog.Render;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>#1426 — the live seed's iteration count, including the rescue's raise.</summary>
public static class LiveSeedIterations
{
    /// <summary>The count for the seed. <paramref name="last"/> is the last completed
    /// frame; its raise counts only when it shows the current view
    /// (<see cref="FrameOfView.Shows"/>) and the count isn't locked.</summary>
    public static int For(bool locked, int lockedIterations, int preferred, int formula,
        RenderFrameInfo? last, double viewCentreX, double viewZoomLog10)
    {
        int iter = locked ? lockedIterations : preferred > 0 ? preferred : formula;
        if (!locked && last is { IterationsRaised: > 0 } f && f.IterationsRaised > iter
            && FrameOfView.Shows(f, viewCentreX, viewZoomLog10))
            iter = f.IterationsRaised;
        return iter;
    }
}

/// <summary>#1827 / #1426 — whether a completed frame is of the current view: the same
/// centre (real part, bit for bit) and log zoom (to 1e-9).</summary>
public static class FrameOfView
{
    public static bool Shows(in RenderFrameInfo info, double viewCentreX, double viewZoomLog10)
    {
        double zl = double.IsNaN(info.ZoomLog10) ? Math.Log10(info.Zoom) : info.ZoomLog10;
        return info.CenterX.Equals(viewCentreX) && Math.Abs(zl - viewZoomLog10) <= 1e-9;
    }
}
