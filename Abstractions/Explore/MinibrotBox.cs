// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Explore/MinibrotBox.cs
//
// #1438 — where a found minibrot is on the screen: Detect period's "Show" box. The complex atom
// size maps the whole set onto the minibrot (NucleusFinder: world = nucleus + size · w for a
// point w of the main set), so the set's own bounding box, scaled, turned and seen through the
// view's turn, bounds the minibrot. A minibrot smaller than a few pixels gets a box of
// MinPixels around its nucleus so it can still be found by eye.

using System;
using System.Numerics;

using FracturingFog.FFMath;
using FracturingFog.ViewState;

using SMath = System.Math;

namespace FracturingFog.Abstractions.Explore;

public static class MinibrotBox
{
    /// <summary>The smallest box side, in pixels.</summary>
    public const int MinPixels = 24;

    // The Mandelbrot set's bounding box about its nucleus 0: the needle's tip at -2, the
    // cardioid's right side (~0.47), the bulbs at ±1.123.
    private const double Left = -2.0, Right = 0.48, Half = 1.125;

    /// <summary>The box in render pixels (it may reach past the frame), or null when no part of
    /// it is in the frame.</summary>
    public static (int X, int Y, int W, int H)? For(in NucleusResult found, FractalViewState view, int width, int height)
        => found.Found
            ? For(ExactCentre.FromDeep(found.Nucleus, BigFloat.PrecisionForZoom(view.ZoomLog10)),
                  SMath.Log10(found.Size.Magnitude), found.Size.Phase, view, width, height)
            : null;

    /// <summary>The same past octuple-double (<see cref="DeepNucleusFinder"/>).</summary>
    public static (int X, int Y, int W, int H)? For(in DeepNucleusResult found, FractalViewState view, int width, int height)
        => found.Found
            ? For(found.Nucleus, found.SizeLog10,
                  SMath.Atan2((found.Size.Im / found.Size.Magnitude()).ToDouble(), (found.Size.Re / found.Size.Magnitude()).ToDouble()),
                  view, width, height)
            : null;

    private static (int, int, int, int)? For(ExactCentre nucleus, double sizeLog10, double sizeAngle, FractalViewState view, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (width <= 0 || height <= 0) return null;
        double perWidth = SMath.Max(width, height);     // pixels per PlaneExtent / zoom
        var centre = view.GetCenterExact(SMath.Max(nucleus.Precision, BigFloat.PrecisionForZoom(view.ZoomLog10)));
        var (dx, dy) = Animation.ZoomPathEditing.Offset(nucleus, centre, view.ZoomLog10);
        // Screen = e^{iθ} · world offset (world = centre + scale · e^{-iθ} · screen).
        Complex turn = Complex.FromPolarCoordinates(1.0, view.ViewRotationDeg * SMath.PI / 180.0);
        Complex at = new Complex(dx, dy) * perWidth * turn;
        Complex unit = Complex.FromPolarCoordinates(
            SMath.Pow(10, sizeLog10 + view.ZoomLog10) * perWidth / ViewCamera.PlaneExtent, sizeAngle) * turn;

        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var corner in new[] { new Complex(Left, -Half), new Complex(Left, Half), new Complex(Right, -Half), new Complex(Right, Half) })
        {
            var p = at + unit * corner;
            x0 = SMath.Min(x0, p.Real); x1 = SMath.Max(x1, p.Real);
            y0 = SMath.Min(y0, p.Imaginary); y1 = SMath.Max(y1, p.Imaginary);
        }
        if (x1 - x0 < MinPixels) { x0 = at.Real - MinPixels * 0.5; x1 = at.Real + MinPixels * 0.5; }
        if (y1 - y0 < MinPixels) { y0 = at.Imaginary - MinPixels * 0.5; y1 = at.Imaginary + MinPixels * 0.5; }
        x0 += width * 0.5; x1 += width * 0.5; y0 += height * 0.5; y1 += height * 0.5;
        if (!(x1 > 0 && y1 > 0 && x0 < width && y0 < height)) return null;
        // A view deep inside a minibrot: keep the numbers in int range.
        x0 = SMath.Max(x0, -width); y0 = SMath.Max(y0, -height);
        x1 = SMath.Min(x1, 2.0 * width); y1 = SMath.Min(y1, 2.0 * height);
        return ((int)SMath.Floor(x0), (int)SMath.Floor(y0), (int)SMath.Ceiling(x1 - x0), (int)SMath.Ceiling(y1 - y0));
    }
}
