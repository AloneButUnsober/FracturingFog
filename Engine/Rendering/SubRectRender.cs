// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// SubRectRender.cs
//
// #2199 (U3 of #2195) — exact sub-rectangle renders for cluster tiles. A calculator that
// implements ISubRectRender can render only the pixels [x0, x0 + Width) x [y0, y0 + Height)
// of a virtual FrameWidth x FrameHeight frame, mapping each pixel through the frame's own
// geometry (the frame's pixel pitch and centre). A tile rendered this way holds the same
// bytes as the same pixels of the whole frame: no per-tile centre / zoom round-off, which
// the classic tile path (TilePlanner's 3.5 / max(W, H) / Zoom formula) cannot promise for
// families with their own axes (y-up, view modes, ViewCamera.PixelPitch).
//
// A family reports SubRectRefusal (non-null) for settings under which one of its passes
// reads neighbouring pixels or the whole frame (solid blocks fill from a block's ring, the
// black hole's double-double edge fix-up follows edges across the frame, a section view
// plots orbits seeded across the frame). The cluster then refuses to tile that request.

namespace FracturingFog.Rendering;

/// <summary>#2199 — where a calculator's buffer sits in a larger frame. Default (all zero) =
/// the buffer is the whole frame.</summary>
public readonly record struct SubRectFrame(int FrameWidth, int FrameHeight, int OffsetX, int OffsetY)
{
    /// <summary>True when the buffer is a sub-rectangle of a larger frame.</summary>
    public bool Active => FrameWidth > 0 && FrameHeight > 0;

    /// <summary>The frame size and the buffer's offset in it: the frame when
    /// <see cref="Active"/>, else the buffer itself (<paramref name="width"/> x
    /// <paramref name="height"/>, offset 0).</summary>
    public (int W, int H, int X, int Y) Resolve(int width, int height)
        => Active ? (FrameWidth, FrameHeight, OffsetX, OffsetY) : (width, height, 0, 0);
}

/// <summary>#2199 — a calculator that renders an exact sub-rectangle of a larger frame
/// (cluster tiles). The buffer stays <c>Width</c> x <c>Height</c>; <see cref="Frame"/> says
/// where it sits.</summary>
public interface ISubRectRender
{
    /// <summary>The frame this buffer is part of; default = the buffer is the frame.</summary>
    SubRectFrame Frame { get; set; }

    /// <summary>Null when a sub-rectangle render equals the same pixels of the whole frame
    /// under the current settings; else why not (a pass reads neighbouring pixels).</summary>
    string? SubRectRefusal { get; }
}
