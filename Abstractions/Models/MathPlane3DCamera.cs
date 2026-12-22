// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/MathPlane3DCamera.cs
//
// #1713 (Math Plane 3D T1) — the orbit camera of a Math Plane 3D view: z up,
// eye = target + (distance / Zoom) · (sinφ cosθ, sinφ sinθ, cosφ), looking at the
// target, perspective with a 45° vertical field of view. #1716 (T4) moved it here
// from the calculator so the Control Center's editor can project and un-project
// pointer positions exactly as the renderer does.

using System;
using FracturingFog.Models;

namespace FracturingFog;

/// <summary>#1713 — a point projected to the screen: pixel position and 1/z (view depth).</summary>
public readonly record struct Projected3D(double X, double Y, double InvZ);

/// <summary>#2088 — the view cube's camera presets: look along an axis, or along (−1, −1, −1).</summary>
public enum MathPlane3DViewPreset { Front, Back, Side, OtherSide, Top, Bottom, Iso }

/// <summary>#1713 — the orbit camera of a Math Plane 3D view.</summary>
public readonly record struct MathPlane3DCamera(
    (double X, double Y, double Z) Eye,
    (double X, double Y, double Z) Right,
    (double X, double Y, double Z) Up,
    (double X, double Y, double Z) Forward,
    double Focal, int Width, int Height)
{
    /// <summary>Near-plane distance in view space; geometry closer is clipped.</summary>
    public const double Near = 1e-3;

    /// <summary>#2077 — this camera's near plane: <see cref="Near"/>, scaled down with
    /// the camera's distance when distance-aware detail is on (a close-up keeps its
    /// foreground).</summary>
    public double NearClip { get; init; } = Near;

    /// <summary>#1760 — a sub-pixel shift of the image (pixels; the principal point moves by it).
    /// The quality AA renders the view at a grid of shifts and averages them; 0 otherwise.</summary>
    public double ShiftX { get; init; }
    public double ShiftY { get; init; }

    public const double VerticalFovDegrees = 45.0;

    /// <summary>#2088 — the polar angle the view cube's Top / Bottom use: just off the pole,
    /// where the camera still has a well-defined right vector; the same limit the
    /// on-canvas orbit (MathPlane3DSceneEdit.Orbit) clamps to.</summary>
    public const double PoleEpsilon = 0.01;

    /// <summary>#2088 — the orbit angles (θ, φ) of a view cube preset; the target and
    /// distance stay. Eye = target + d (sin φ cos θ, sin φ sin θ, cos φ), z up:
    /// Front looks along +y from −y (x right, z up), Side along −x from +x (y right),
    /// Top down the z axis (x right, y up the screen), Iso along (−1, −1, −1) from the
    /// (+, +, +) octant, the direction that shows the three axes equally foreshortened.</summary>
    public static (double Theta, double Phi) PresetAngles(MathPlane3DViewPreset preset)
    {
        const double Half = System.Math.PI / 2;
        return preset switch
        {
            MathPlane3DViewPreset.Front => (-Half, Half),
            MathPlane3DViewPreset.Back => (Half, Half),
            MathPlane3DViewPreset.Side => (0, Half),
            MathPlane3DViewPreset.OtherSide => (System.Math.PI, Half),
            MathPlane3DViewPreset.Top => (-Half, PoleEpsilon),
            MathPlane3DViewPreset.Bottom => (-Half, System.Math.PI - PoleEpsilon),
            _ => (System.Math.PI / 4, System.Math.Acos(1 / System.Math.Sqrt(3))),
        };
    }

    /// <summary>The camera for <paramref name="p"/> at view <paramref name="zoom"/>, for a
    /// <paramref name="w"/> × <paramref name="h"/> image.</summary>
    public static MathPlane3DCamera For(FractalParameters p, double zoom, int w, int h)
        => For(p.MathPlane3DCameraDistance, p.MathPlane3DCameraTheta, p.MathPlane3DCameraPhi,
               (p.MathPlane3DTargetX, p.MathPlane3DTargetY, p.MathPlane3DTargetZ), zoom, w, h,
               p.CameraRoll, p.CameraFovDegrees, AdaptiveDetailDistance(p));

    /// <summary>#2077 — the reference distance for distance-aware detail, or 0 when
    /// it is off (<see cref="FractalParameters.CameraAdaptiveDetail"/>).</summary>
    public static double AdaptiveDetailDistance(FractalParameters p)
        => p.CameraAdaptiveDetail ? (p.CameraDetailDistance > 0 && double.IsFinite(p.CameraDetailDistance) ? p.CameraDetailDistance : 1.0) : 0.0;

    /// <summary>#2021 — the same orbit camera from explicit values (the Cosmic Web family reuses it).
    /// #2077 — plus the scene pose's <paramref name="roll"/> (radians, about the view
    /// direction), vertical field of view (<paramref name="fovDegrees"/>; 0 = 45°) and,
    /// when <paramref name="detailDistance"/> &gt; 0, a near plane that shrinks with the
    /// camera's distance below it. The defaults give the pre-#2077 camera exactly.</summary>
    public static MathPlane3DCamera For(double distance, double theta, double phi,
        (double X, double Y, double Z) target, double zoom, int w, int h,
        double roll = 0.0, double fovDegrees = 0.0, double detailDistance = 0.0)
    {
        double dist = System.Math.Max(1e-6, distance) / System.Math.Max(1e-9, zoom);
        double th = theta, ph = System.Math.Clamp(phi, 1e-4, System.Math.PI - 1e-4);
        var eye = (X: target.X + dist * System.Math.Sin(ph) * System.Math.Cos(th),
                   Y: target.Y + dist * System.Math.Sin(ph) * System.Math.Sin(th),
                   Z: target.Z + dist * System.Math.Cos(ph));
        var fwd = Normalize((target.X - eye.X, target.Y - eye.Y, target.Z - eye.Z));
        var right = Normalize(Cross(fwd, (0, 0, 1)));
        var up = Cross(right, fwd);
        if (roll != 0 && double.IsFinite(roll))
        {
            double c = System.Math.Cos(roll), s = System.Math.Sin(roll);
            var r0 = right;
            right = (c * r0.X + s * up.X, c * r0.Y + s * up.Y, c * r0.Z + s * up.Z);
            up = (c * up.X - s * r0.X, c * up.Y - s * r0.Y, c * up.Z - s * r0.Z);
        }
        double focal = fovDegrees > 0 && double.IsFinite(fovDegrees)
            ? h * 0.5 / System.Math.Tan(System.Math.Clamp(fovDegrees, 1.0, 170.0) * System.Math.PI / 360.0)
            : h * 0.5 / System.Math.Tan(VerticalFovDegrees * System.Math.PI / 360.0);
        double nearClip = detailDistance > 0
            ? Near * System.Math.Clamp(dist / detailDistance, 1e-7, 1.0)
            : Near;
        return new MathPlane3DCamera(eye, right, up, fwd, focal, w, h) { NearClip = nearClip };
    }

    /// <summary>View-space (right, up, forward) coordinates of a world point.</summary>
    public (double X, double Y, double Z) View(double x, double y, double z)
    {
        double dx = x - Eye.X, dy = y - Eye.Y, dz = z - Eye.Z;
        return (dx * Right.X + dy * Right.Y + dz * Right.Z,
                dx * Up.X + dy * Up.Y + dz * Up.Z,
                dx * Forward.X + dy * Forward.Y + dz * Forward.Z);
    }

    /// <summary>A view-space point to the screen; null behind the near plane.</summary>
    public Projected3D? FromView(double vx, double vy, double vz)
        => vz <= NearClip ? null
         : new Projected3D(Width * 0.5 + ShiftX + Focal * vx / vz, Height * 0.5 + ShiftY - Focal * vy / vz, 1.0 / vz);

    /// <summary>A world point to the screen; null behind the near plane.</summary>
    public Projected3D? Project(double x, double y, double z)
    {
        var (vx, vy, vz) = View(x, y, z);
        return FromView(vx, vy, vz);
    }

    /// <summary>#1716 — the world direction (not normalised) of the ray through screen point
    /// (<paramref name="px"/>, <paramref name="py"/>): the inverse of <see cref="FromView"/>
    /// at view depth 1.</summary>
    public (double X, double Y, double Z) RayDirection(double px, double py)
    {
        double vx = (px - Width * 0.5 - ShiftX) / Focal, vy = -(py - Height * 0.5 - ShiftY) / Focal;
        return (Right.X * vx + Up.X * vy + Forward.X,
                Right.Y * vx + Up.Y * vy + Forward.Y,
                Right.Z * vx + Up.Z * vy + Forward.Z);
    }

    private static (double X, double Y, double Z) Cross((double X, double Y, double Z) a, (double X, double Y, double Z) b)
        => (a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    private static (double X, double Y, double Z) Normalize((double X, double Y, double Z) v)
    {
        double l = System.Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        return l > 0 ? (v.X / l, v.Y / l, v.Z / l) : (0, 0, 0);
    }
}
