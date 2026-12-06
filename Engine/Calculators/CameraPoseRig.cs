// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Engine/Calculators/CameraPoseRig.cs
//
// #2077 — the shared pose hooks every 3D raymarcher's camera block calls, so the
// full scene pose (look-at target, roll, field of view, distance-aware detail;
// FractalParameters.Camera*) means the same thing in every type and on both the
// CPU and GPU paths (the GPU kernels take the basis, field of view, epsilon and
// scene radius the CPU block computes).
//
// Every hook is a no-op at the defaults (target at the origin, no roll, field of
// view 0 = the type's own, adaptive detail off): it returns its input unchanged
// and touches nothing, so a view that never sets a pose renders byte-identically
// to the pre-#2077 camera. The order inside a camera block matters:
//   1. Floor     — before the camera distance is clamped;
//   2. Place     — after the look-at basis, before the stereo eye offset;
//   3. FovScale  — instead of the fixed 60° tan;
//   4. Far       — on the scene escape radius;
//   5. DetailEps — once the DE struct exists, before the march.
//
// Sources: DetailEps scales the sphere-tracing hit threshold (J. C. Hart, "Sphere
// tracing", The Visual Computer, 1996) by the distance estimate at the camera — a
// take on the distance-scaled thresholds common in DE renderers (primary source not
// identified; Docs/Resources-Bibliography.md, Scene Engine section and
// "Citations awaiting verification"). Nothing here is claimed as new.

using System;

using FracturingFog.Models;
using FracturingFog.Rendering.Lighting;

namespace FracturingFog;

internal static class CameraPoseRig
{
    /// <summary>The smallest fraction distance-aware detail shrinks the epsilon
    /// to — about where double-precision positions near unit scale stop resolving
    /// finer steps.</summary>
    internal const double MinDetailScale = 1e-7;

    /// <summary>True when the pose moves the look-at target off the origin.</summary>
    internal static bool HasTarget(FractalParameters p)
        => p.CameraTargetX != 0 || p.CameraTargetY != 0 || p.CameraTargetZ != 0;

    /// <summary>True when the camera is free to go anywhere: a target orbit or a
    /// dive / fly-through (adaptive detail). The type's "stay outside the set"
    /// floor exists for the origin orbit only.</summary>
    internal static bool IsFree(FractalParameters p) => p.CameraAdaptiveDetail || HasTarget(p);

    /// <summary>Hook 1 — the camera-distance floor: the type's own for the origin
    /// orbit, none (0) for a free camera, so a target orbit or a dive can come as
    /// close as its keys ask. With no floor the zoom-lens factor stays 1.</summary>
    internal static double Floor(FractalParameters p, double floor) => IsFree(p) ? 0.0 : floor;

    /// <summary>Hook 2 — move the origin-orbit camera to orbit the pose target and
    /// roll its right / up vectors about the view direction (positive roll turns
    /// the camera counter-clockwise, so the picture turns clockwise). The forward
    /// vector is unchanged: the camera keeps looking at its target.</summary>
    internal static void Place(FractalParameters p, ref double camX, ref double camY, ref double camZ, double[] right, double[] up)
    {
        if (HasTarget(p))
        {
            camX += p.CameraTargetX;
            camY += p.CameraTargetY;
            camZ += p.CameraTargetZ;
        }
        Roll(p.CameraRoll, right, up);
    }

    /// <summary>Roll the basis pair (<paramref name="right"/>, <paramref name="up"/>)
    /// by <paramref name="roll"/> radians in place; 0 leaves both untouched.</summary>
    internal static void Roll(double roll, double[] right, double[] up)
    {
        if (roll == 0 || !double.IsFinite(roll)) return;
        double c = Math.Cos(roll), s = Math.Sin(roll);
        for (int i = 0; i < 3; i++)
        {
            double r = right[i], u = up[i];
            right[i] = c * r + s * u;
            up[i] = c * u - s * r;
        }
    }

    /// <summary><see cref="Roll(double, double[], double[])"/> for a camera block
    /// that keeps its basis in tuples (User Bulb).</summary>
    internal static void Roll(double roll, ref (double X, double Y, double Z) right, ref (double X, double Y, double Z) up)
    {
        if (roll == 0 || !double.IsFinite(roll)) return;
        double c = Math.Cos(roll), s = Math.Sin(roll);
        var r = right;
        var u = up;
        right = (c * r.X + s * u.X, c * r.Y + s * u.Y, c * r.Z + s * u.Z);
        up = (c * u.X - s * r.X, c * u.Y - s * r.Y, c * u.Z - s * r.Z);
    }

    /// <summary><see cref="Roll(double, double[], double[])"/> for a camera block
    /// that keeps its basis in scalars (Mirror Spheres).</summary>
    internal static void Roll(double roll, ref double rx, ref double ry, ref double rz, ref double ux, ref double uy, ref double uz)
    {
        if (roll == 0 || !double.IsFinite(roll)) return;
        double c = Math.Cos(roll), s = Math.Sin(roll);
        (rx, ux) = (c * rx + s * ux, c * ux - s * rx);
        (ry, uy) = (c * ry + s * uy, c * uy - s * ry);
        (rz, uz) = (c * rz + s * uz, c * uz - s * rz);
    }

    /// <summary>Hook 3 — the half-height tangent of the vertical field of view:
    /// <paramref name="native"/> (the type's own expression, kept bit-exact) unless
    /// the pose sets <see cref="FractalParameters.CameraFovDegrees"/>.</summary>
    internal static double FovScale(FractalParameters p, double native)
    {
        double fov = p.CameraFovDegrees;
        return fov > 0 && double.IsFinite(fov)
            ? Math.Tan(0.5 * Math.Clamp(fov, 1.0, 170.0) * Math.PI / 180.0)
            : native;
    }

    /// <summary>Hook 4 — the scene escape radius (ray length past which a ray has
    /// missed). <paramref name="legacy"/> at the origin orbit; a free camera also
    /// reaches the object from <paramref name="camDist"/> + <paramref name="reach"/>,
    /// and a target orbit adds the target's distance from the origin (the object
    /// stays centred on the origin).</summary>
    internal static double Far(FractalParameters p, double legacy, double camDist, double reach)
    {
        if (!IsFree(p)) return legacy;
        double far = Math.Max(legacy, camDist + reach);
        if (HasTarget(p))
            far += Math.Sqrt(p.CameraTargetX * p.CameraTargetX + p.CameraTargetY * p.CameraTargetY + p.CameraTargetZ * p.CameraTargetZ);
        return far;
    }

    /// <summary>
    /// Hook 5 — distance-aware detail. With <see cref="FractalParameters.CameraAdaptiveDetail"/>
    /// on, the hit epsilon shrinks in proportion to how close the camera is to the
    /// surface: the distance estimate at the camera (a lower bound on that distance)
    /// over <see cref="FractalParameters.CameraDetailDistance"/>, capped at 1 — so at
    /// and beyond that distance the epsilon is the type's own. The shading steps
    /// (normal, AO, shadow bias) are multiples of the epsilon on both paths, so they
    /// follow. Off, the epsilon is returned unchanged and the estimator is not
    /// evaluated.
    /// </summary>
    internal static double DetailEps<TDe>(FractalParameters p, double eps, in TDe de, double camX, double camY, double camZ)
        where TDe : struct, IDistanceEstimator
        => p.CameraAdaptiveDetail ? eps * DetailScale(p, de.Evaluate(camX, camY, camZ)) : eps;

    /// <summary><see cref="DetailEps{TDe}"/> for a type whose estimator is a
    /// dispatch or delegate rather than a struct (KIFS, User Bulb):
    /// <paramref name="deAtCamera"/> runs only when adaptive detail is on.</summary>
    internal static double DetailEps(FractalParameters p, double eps, Func<double> deAtCamera)
        => p.CameraAdaptiveDetail ? eps * DetailScale(p, deAtCamera()) : eps;

    /// <summary>The epsilon factor for a camera <paramref name="distance"/> from
    /// the surface: distance / CameraDetailDistance in [MinDetailScale, 1].</summary>
    internal static double DetailScale(FractalParameters p, double distance)
    {
        double reference = p.CameraDetailDistance > 0 && double.IsFinite(p.CameraDetailDistance) ? p.CameraDetailDistance : 1.0;
        if (!double.IsFinite(distance)) return 1.0;
        return Math.Clamp(distance / reference, MinDetailScale, 1.0);
    }
}
