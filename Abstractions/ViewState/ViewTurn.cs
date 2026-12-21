// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/ViewState/ViewTurn.cs
//
// #2223 — the one rule for when the live view's turn (FractalViewState.ViewRotationDeg)
// reaches the screen, shared by the render host (which renders the turned frame) and
// ViewCamera (which turns input by the same angle). A turn applies to flat 2D views only:
// 3D types and Relief 3D have their own cameras, and a whole number of turns is no turn.
// The screen <-> plane map of a turned view is the 2D camera track's similarity (#2188):
// world = centre + pitch * e^(-i theta) * offset, offset in screen pixels (x right, y
// down) and theta the clockwise turn, the inverse of View2DRotation.Resample's map.

using System;

namespace FracturingFog.ViewState
{
    /// <summary>#2223 — when and by how much the live view is turned.</summary>
    public static class ViewTurn
    {
        /// <summary>True when the view state's turn applies to its type: a flat 2D view
        /// (not 3D, not Relief 3D) turned by other than a whole number of turns.</summary>
        public static bool Applies(FractalViewState? vs)
            => vs != null
               && !FractalViewState.IsThreeD(vs.FractalType)
               && !(vs.FractalParameters?.Relief2DEnabled ?? false)
               && IsTurned(vs.ViewRotationDeg);

        /// <summary>The turn that applies, folded into (-180, 180]; 0 when none applies.</summary>
        public static double Degrees(FractalViewState? vs)
            => Applies(vs) ? Fold(vs!.ViewRotationDeg) : 0.0;

        /// <summary>True when <paramref name="degrees"/> is not a whole number of turns
        /// (the 2D track's View2DPose.IsRotated rule).</summary>
        public static bool IsTurned(double degrees)
            => double.IsFinite(degrees) && Math.IEEERemainder(degrees, 360.0) != 0.0;

        /// <summary><paramref name="degrees"/> folded into (-180, 180].</summary>
        public static double Fold(double degrees)
        {
            if (!double.IsFinite(degrees)) return 0.0;
            double r = Math.IEEERemainder(degrees, 360.0);   // [-180, 180]
            return r == -180.0 ? 180.0 : r;
        }

        /// <summary>The plane offset (in pixels) a screen offset (<paramref name="ox"/>,
        /// <paramref name="oy"/>) shows in a view turned clockwise by
        /// <paramref name="degrees"/>: e^(-i theta) * (ox + i oy).</summary>
        public static (double X, double Y) ToPlane(double ox, double oy, double degrees)
        {
            if (degrees == 0.0) return (ox, oy);
            double th = degrees * Math.PI / 180.0;
            double c = Math.Cos(th), s = Math.Sin(th);
            return (c * ox + s * oy, -s * ox + c * oy);
        }
    }
}
