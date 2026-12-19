// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// MorphClickGate.cs — #1827 (#1427 part 4)
//
// A Julia-morph step moves the view at once, but its frame takes a while at depth (seconds
// at OD). Until that frame is on screen the window still shows the previous layer: the
// host repaints the last frame as it was, not re-projected. The morph pick used to re-arm as
// soon as the step was applied, so a click in that window was read in the new layer's
// coordinates (a place other than the one under the cursor), and its finder search ran
// beside the step's render; repeated clicks piled up. The pick now waits for a frame of the
// current view: a click is only ever read against the image the user sees.

using System;

using FracturingFog.Render;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>#1827 — holds Julia-morph clicks back until the frame of the current view is on
/// screen.</summary>
public sealed class MorphClickGate
{
    /// <summary>True between a morph step and the first completed frame of the current view:
    /// clicks are not taken.</summary>
    public bool AwaitingFrame { get; private set; }

    /// <summary>A step moved the view and triggered its render.</summary>
    public void StepApplied() => AwaitingFrame = true;

    /// <summary>Stop waiting (cancel, undo, a new morph).</summary>
    public void Clear() => AwaitingFrame = false;

    /// <summary>A frame completed. True (and the gate opens) when it shows the current view:
    /// the step's frame, or the frame of wherever the user moved since. A frame of another
    /// view (an earlier job finishing late) keeps the gate shut.</summary>
    public bool FrameCompleted(in RenderFrameInfo info, double viewCentreX, double viewZoomLog10)
    {
        if (!AwaitingFrame) return false;
        double zl = double.IsNaN(info.ZoomLog10) ? Math.Log10(info.Zoom) : info.ZoomLog10;
        if (!info.CenterX.Equals(viewCentreX) || !(Math.Abs(zl - viewZoomLog10) <= 1e-9)) return false;
        AwaitingFrame = false;
        return true;
    }
}
