// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2067: layout rules for editor windows that can show the render inside
// them. Pure functions so the breakpoints and the "snap render window beside
// me" placement are unit-tested without a UI.

using System;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>How an editor window shows the render at its current width.</summary>
public enum DockedRenderMode
{
    /// <summary>Under <see cref="DockedRenderLayout.CompactBelow"/>: a workspace panel, no render strip.</summary>
    Compact,

    /// <summary>The render stays in its own window; the editor shows a slim strip with Dock / Snap.</summary>
    Floating,

    /// <summary>The render is mirrored inside the editor, beside its controls.</summary>
    Docked,
}

/// <summary>What the user chose for an editor's render.</summary>
public enum DockPreference
{
    /// <summary>Docked from <see cref="DockedRenderLayout.DockedFrom"/>, floating below.</summary>
    Auto,

    /// <summary>"Dock render here": docked whenever the editor and a usable render fit (<see cref="DockedRenderLayout.ForcedDockFrom"/>).</summary>
    Docked,

    /// <summary>"Float": the render stays in its own window at any width.</summary>
    Floating,
}

/// <summary>A screen rectangle in device-independent pixels.</summary>
public readonly record struct ScreenRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

/// <summary>Breakpoints (board 12–15) and window placement for the docked render host.</summary>
public static class DockedRenderLayout
{
    /// <summary>At or above this editor width the render is docked inside (boards 12 / 14).</summary>
    public const double DockedFrom = 1500;

    /// <summary>Below this the editor is a compact workspace panel (#2066).</summary>
    public const double CompactBelow = 560;

    /// <summary>Width an editor is widened to by "Dock render here".</summary>
    public const double DockWidth = 1560;

    /// <summary>Minimum width kept for the editor's own controls when docked.</summary>
    public const double EditorMinWidth = 600;

    /// <summary>Minimum width of the docked render.</summary>
    public const double RenderMinWidth = 320;

    /// <summary>Narrowest editor that docks when the user asked for it (screens under 1500 px).</summary>
    public const double ForcedDockFrom = EditorMinWidth + RenderMinWidth;

    /// <summary>Layout for an editor <paramref name="width"/> wide.</summary>
    public static DockedRenderMode ModeFor(double width, DockPreference preference)
    {
        if (width > 0 && width < CompactBelow) return DockedRenderMode.Compact;
        double from = preference switch
        {
            DockPreference.Floating => double.PositiveInfinity,
            DockPreference.Docked => ForcedDockFrom,
            _ => DockedFrom,
        };
        return width >= from ? DockedRenderMode.Docked : DockedRenderMode.Floating;
    }

    /// <summary>
    /// Where to put the render window so it sits beside the editor without
    /// overlapping it: to the right when it fits on the editor's screen, else
    /// to the left, else over the larger free side (shrunk to fit). The render
    /// keeps its aspect and takes the editor's height when there is room.
    /// </summary>
    public static ScreenRect SnapBeside(ScreenRect editor, ScreenRect workArea, double renderWidth, double renderHeight)
    {
        double aspect = renderWidth > 0 && renderHeight > 0 ? renderWidth / renderHeight : 16.0 / 9.0;
        double h = Math.Min(editor.Height, workArea.Height);
        double w = h * aspect;

        double rightRoom = Math.Max(0, workArea.Right - editor.Right);
        double leftRoom = Math.Max(0, editor.X - workArea.X);
        bool right = rightRoom >= w || (leftRoom < w && rightRoom >= leftRoom);
        double room = right ? rightRoom : leftRoom;
        if (w > room && room > 0)
        {
            w = room;
            h = Math.Min(h, w / aspect);
        }
        if (room <= 0)
        {
            // No free side (editor fills the screen): keep the size, put it on top at the right edge.
            w = Math.Min(w, workArea.Width);
            h = Math.Min(h, w / aspect);
            return new ScreenRect(workArea.Right - w, Clamp(editor.Y, workArea.Y, workArea.Bottom - h), w, h);
        }
        double x = right ? editor.Right : editor.X - w;
        double y = Clamp(editor.Y, workArea.Y, workArea.Bottom - h);
        return new ScreenRect(x, y, w, h);
    }

    /// <summary>Fit a render of <paramref name="renderW"/>×<paramref name="renderH"/> inside a box, keeping its aspect.</summary>
    public static (double Width, double Height) Fit(double boxW, double boxH, double renderW, double renderH)
    {
        if (boxW <= 0 || boxH <= 0 || renderW <= 0 || renderH <= 0) return (Math.Max(0, boxW), Math.Max(0, boxH));
        double s = Math.Min(boxW / renderW, boxH / renderH);
        return (renderW * s, renderH * s);
    }

    private static double Clamp(double v, double lo, double hi) => hi < lo ? lo : Math.Min(Math.Max(v, lo), hi);
}
