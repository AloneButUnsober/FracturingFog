// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Help/HelpDockPlacement.cs
//
// #2092: where the docked Help Centre goes. Docked, it is a full-height panel
// BESIDE the main window — against its right edge, or its left edge when the
// screen has no room on the right. Only when the main window fills the screen
// does the panel sit over the render's right edge. UI-free so the rule is
// tested; UI.Avalonia/Views/HelpDockTether applies it to the windows.

using System;

namespace FracturingFog.Help
{
    /// <summary>A rectangle in device pixels.</summary>
    public readonly record struct HelpRect(int X, int Y, int Width, int Height)
    {
        public int Right => X + Width;
        public int Bottom => Y + Height;
    }

    public enum HelpDockSide { Right, Left, Over }

    /// <summary>The docked panel's outer rectangle and the side it took.</summary>
    public readonly record struct HelpDockPlacement(HelpRect Rect, HelpDockSide Side)
    {
        /// <summary>
        /// Beside <paramref name="main"/> (the main window's outer rectangle) on
        /// its right if <paramref name="work"/> (the screen's working area) has
        /// at least <paramref name="minWidth"/> pixels there, else on its left,
        /// else over its right edge. The width is <paramref name="wantWidth"/>,
        /// shrunk to the room there is; the height matches the main window,
        /// kept inside the working area.
        /// </summary>
        public static HelpDockPlacement Place(HelpRect main, HelpRect work, int wantWidth, int minWidth)
        {
            int rightRoom = work.Right - main.Right;
            int leftRoom = main.X - work.X;
            int y = Math.Max(work.Y, main.Y);
            int h = Math.Max(1, Math.Min(main.Bottom, work.Bottom) - y);
            if (rightRoom >= minWidth)
                return new(new HelpRect(main.Right, y, Math.Min(wantWidth, rightRoom), h), HelpDockSide.Right);
            if (leftRoom >= minWidth)
            {
                int w = Math.Min(wantWidth, leftRoom);
                return new(new HelpRect(main.X - w, y, w, h), HelpDockSide.Left);
            }
            int ow = Math.Min(wantWidth, Math.Max(minWidth, main.Width / 2));
            return new(new HelpRect(main.Right - ow, y, ow, h), HelpDockSide.Over);
        }
    }
}
