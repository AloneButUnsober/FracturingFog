// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2439: who shows the picture, the user interface itself or a native child window.

using System;
using FracturingFog.Abstractions;

namespace FracturingFog.Render;

/// <summary>FF_RENDER_SURFACE.</summary>
public enum RenderSurfaceChoice { Auto, Native, Composition }

/// <summary>A surface on which the user interface can draw the pictures itself, with the native window
/// it also has as the other way.</summary>
public interface IPictureSurface : IGpuSurface
{
    /// <summary>Finished pictures on their way to the user interface's render thread.</summary>
    PictureMailbox Pictures { get; }

    /// <summary>True: the user interface draws the picture. False: the native window shows it.</summary>
    bool DrawsPictures { get; }

    /// <summary>Raised on the UI thread after <see cref="DrawsPictures"/> changed. The handler presents
    /// the last picture again, so that the new way has something to show.</summary>
    event EventHandler? DrawsPicturesChanged;

    /// <summary>The surface's own size in screen pixels. <see cref="IGpuSurface.PixelWidth"/> and
    /// <see cref="IGpuSurface.PixelHeight"/> are the size to calculate at, which is another one while an
    /// editor has the render docked (#2467). Any thread.</summary>
    (int W, int H) OwnPixels { get; }

    /// <summary>False while the window is minimised: nothing is drawn in it. Any thread.</summary>
    bool OnScreen { get; }

    /// <summary>Raised on the UI thread when the surface shows pictures again and has none: the handler
    /// presents the last one again.</summary>
    event EventHandler? PictureWanted;

    /// <summary>Follow a policy from now on. UI thread.</summary>
    void Use(RenderSurfacePolicy policy);

    /// <summary>The colour of the picture at a point of this surface, in screen pixels.</summary>
    bool TryPixel(int x, int y, out byte r, out byte g, out byte b);
}

/// <summary>Decides which of the two ways shows the picture.</summary>
public sealed class RenderSurfacePolicy
{
    private long _tooLarge = long.MaxValue;

    /// <param name="choice">What the user asked for.</param>
    /// <param name="offered">The user interface drawing the picture is the normal way here: Windows with the Direct3D 11 presenter.</param>
    public RenderSurfacePolicy(RenderSurfaceChoice choice, bool offered)
    {
        Choice = choice;
        Draws = choice == RenderSurfaceChoice.Composition || (choice == RenderSurfaceChoice.Auto && offered);
        Watches = choice == RenderSurfaceChoice.Auto && offered;
    }

    public RenderSurfaceChoice Choice { get; }

    /// <summary>The user interface should draw.</summary>
    public bool Draws { get; private set; }

    /// <summary>`auto`: may change over by what is measured.</summary>
    public bool Watches { get; private set; }

    /// <summary>Why the native window took over, for the status bar; null when it did not.</summary>
    public string? Reason { get; private set; }

    /// <summary>A window of this many pixels cannot be redrawn in time. Returns whether to change over.</summary>
    public bool TooSlow(long pixels)
    {
        if (!Watches || !Draws) return false;
        _tooLarge = Math.Min(_tooLarge, pixels);
        Draws = false;
        Reason = "the graphics card redraws a window of this size too slowly";
        return true;
    }

    /// <summary>The user interface's graphics are out of reach: never try again. Returns whether to change over.</summary>
    public bool Unavailable()
    {
        bool drew = Draws;
        Draws = Watches = false;
        Reason = "the user interface draws without graphics access";
        return drew;
    }

    /// <summary>The window has another size. Back to drawing when it is clearly smaller than the one that
    /// was too slow, and to the native window at once when it is about as large. Returns whether to change over.</summary>
    public bool Resized(long pixels)
    {
        if (!Watches || _tooLarge == long.MaxValue) return false;
        bool draws = pixels < 0.75 * _tooLarge || (pixels < 0.95 * _tooLarge && Draws);
        if (draws == Draws) return false;
        Draws = draws;
        return true;
    }

    /// <summary>Unknown words count as auto.</summary>
    public static RenderSurfaceChoice Parse(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "native" => RenderSurfaceChoice.Native,
        "composition" => RenderSurfaceChoice.Composition,
        _ => RenderSurfaceChoice.Auto,
    };
}
