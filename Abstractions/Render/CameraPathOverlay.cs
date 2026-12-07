// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Render/CameraPathOverlay.cs
//
// #2078 — the Scene Editor's "Camera path overlay": a shot's camera path drawn
// over the live preview, as the live camera sees it.
//
// Each sample of the played track is placed in the world the way the renderer
// places its camera (target + orbit offset at the distance the renderer really
// uses, CameraParamBinding.RendererDistance), then projected through the live
// camera with the same pinhole model the 3D raymarchers trace their rays with
// (forward = target − eye, right = forward × world-up, up = right × forward,
// roll about forward as CameraPoseRig.Roll, half-height tan(fov / 2) scaled by
// the aspect across). The screen pan (CenterX / CenterY) is not applied, so the
// overlay lines up with an unpanned view. Pure and allocation-light; no UI.

using System;
using System.Collections.Generic;

using FracturingFog.Models;

namespace FracturingFog.Render
{
    /// <summary>A point in the frame: 0..1 across (left → right) and down (top → bottom).</summary>
    public readonly record struct OverlayPoint(double X, double Y);

    /// <summary>One camera key on the overlay (<paramref name="Time"/> = its shot seconds).</summary>
    public readonly record struct OverlayKey(int Index, OverlayPoint Point, double Time);

    /// <summary>The projected camera path.</summary>
    public sealed class CameraPathOverlayResult
    {
        public static readonly CameraPathOverlayResult Empty = new(Array.Empty<IReadOnlyList<OverlayPoint>>(), Array.Empty<OverlayKey>());

        public CameraPathOverlayResult(IReadOnlyList<IReadOnlyList<OverlayPoint>> segments, IReadOnlyList<OverlayKey> keys)
        {
            Segments = segments;
            Keys = keys;
        }

        /// <summary>Polylines of the path; broken where the path passes behind the camera.</summary>
        public IReadOnlyList<IReadOnlyList<OverlayPoint>> Segments { get; }

        /// <summary>The keys in front of the camera.</summary>
        public IReadOnlyList<OverlayKey> Keys { get; }

        public bool IsEmpty => Segments.Count == 0 && Keys.Count == 0;
    }

    /// <summary>Projects a shot's camera path into the live frame (#2078).</summary>
    public static class CameraPathOverlay
    {
        /// <summary>Points further than this many frame widths off screen break the line.</summary>
        public const double MaxOffscreen = 8.0;

        /// <summary>The live camera of <paramref name="type"/> (its pose as stored in
        /// <paramref name="live"/>, at view <paramref name="liveZoom"/>).</summary>
        public static CameraPose LiveCamera(FractalParameters live, FractalType type, double liveZoom)
        {
            ArgumentNullException.ThrowIfNull(live);
            var s = CameraParamBinding.ReadPose(live, type);
            double d = s.Distance / CameraParamBinding.ViewZoomDivisor(type, liveZoom);
            var o = CameraGeometry.Offset(CameraParamBinding.UpAxisOf(type), d, s.Theta, s.Phi);
            return new CameraPose((s.TargetX + o.X, s.TargetY + o.Y, s.TargetZ + o.Z), (s.TargetX, s.TargetY, s.TargetZ), s.Roll, s.Fov);
        }

        /// <summary>Where the renderer puts the camera for <paramref name="track"/> at
        /// <paramref name="time"/> (shot seconds) at view <paramref name="viewZoom"/>.</summary>
        public static (double X, double Y, double Z) PathPosition(CameraTrack track, FractalType type, FractalParameters? parameters, double time, double viewZoom)
        {
            ArgumentNullException.ThrowIfNull(track);
            var up = CameraParamBinding.UpAxisOf(type);
            var s = track.Evaluate(time, up, CameraParamBinding.NativeFovDegrees(type, parameters));
            double d = CameraParamBinding.RendererDistance(type, track, s.Distance, viewZoom);
            var o = CameraGeometry.Offset(up, d, s.Theta, s.Phi);
            return (s.TargetX + o.X, s.TargetY + o.Y, s.TargetZ + o.Z);
        }

        /// <summary>Project the world point <paramref name="p"/> through
        /// <paramref name="camera"/> into a frame of <paramref name="aspect"/> (width /
        /// height). Null when the point is behind (or almost on) the camera.</summary>
        public static OverlayPoint? Project(in CameraPose camera, CameraUpAxis upAxis, double nativeFovDegrees, double aspect, (double X, double Y, double Z) p)
        {
            if (!Basis(camera, upAxis, out var right, out var up, out var fwd, out double near)) return null;
            double fov = camera.FovDegrees > 0 && double.IsFinite(camera.FovDegrees) ? camera.FovDegrees : nativeFovDegrees;
            double tanHalf = Math.Tan(0.5 * Math.Clamp(fov, 1.0, 170.0) * Math.PI / 180.0);
            return ProjectWith(camera.Position, right, up, fwd, near, tanHalf, aspect > 0 ? aspect : 1.0, p);
        }

        /// <summary>#2079 — the unit direction of the pinhole ray through frame point
        /// <paramref name="at"/> (0..1, y down): the inverse of <see cref="Project"/>.
        /// Null when the camera has no direction.</summary>
        public static (double X, double Y, double Z)? Ray(in CameraPose camera, CameraUpAxis upAxis, double nativeFovDegrees, double aspect, OverlayPoint at)
        {
            if (!Basis(camera, upAxis, out var right, out var up, out var fwd, out _)) return null;
            double fov = camera.FovDegrees > 0 && double.IsFinite(camera.FovDegrees) ? camera.FovDegrees : nativeFovDegrees;
            double tanHalf = Math.Tan(0.5 * Math.Clamp(fov, 1.0, 170.0) * Math.PI / 180.0);
            double a = aspect > 0 && double.IsFinite(aspect) ? aspect : 1.0;
            double u = (2 * at.X - 1) * tanHalf * a, v = (1 - 2 * at.Y) * tanHalf;
            double x = fwd.X + u * right.X + v * up.X, y = fwd.Y + u * right.Y + v * up.Y, z = fwd.Z + u * right.Z + v * up.Z;
            double l = Math.Sqrt(x * x + y * y + z * z);
            return l > 0 ? (x / l, y / l, z / l) : null;
        }

        /// <summary>The whole path of <paramref name="track"/> (<paramref name="samples"/>
        /// points over its keys) and its keys, seen by the live camera.</summary>
        public static CameraPathOverlayResult Build(CameraTrack track, FractalType type, FractalParameters live, double liveZoom, double aspect, int samples = 160)
        {
            ArgumentNullException.ThrowIfNull(track);
            ArgumentNullException.ThrowIfNull(live);
            if (track.Keys.Count == 0 || CameraParamBinding.IsReliefCamera(live) || !CameraParamBinding.Supports(type))
                return CameraPathOverlayResult.Empty;

            var upAxis = CameraParamBinding.UpAxisOf(type);
            var camera = LiveCamera(live, type, liveZoom);
            if (!Basis(camera, upAxis, out var right, out var up, out var fwd, out double near))
                return CameraPathOverlayResult.Empty;
            double fov = camera.FovDegrees > 0 && double.IsFinite(camera.FovDegrees) ? camera.FovDegrees : CameraParamBinding.NativeFovDegrees(type, live);
            double tanHalf = Math.Tan(0.5 * Math.Clamp(fov, 1.0, 170.0) * Math.PI / 180.0);
            double a = aspect > 0 && double.IsFinite(aspect) ? aspect : 1.0;

            double t0 = track.Keys[0].Time, t1 = track.Keys[^1].Time;
            int n = Math.Clamp(samples, 2, 4096);
            var segments = new List<IReadOnlyList<OverlayPoint>>();
            List<OverlayPoint>? current = null;
            for (int i = 0; i < n; i++)
            {
                double t = t1 > t0 ? t0 + (t1 - t0) * i / (n - 1) : t0;
                var q = ProjectWith(camera.Position, right, up, fwd, near, tanHalf, a, PathPosition(track, type, live, t, liveZoom));
                if (q is { } pt)
                {
                    current ??= new List<OverlayPoint>();
                    current.Add(pt);
                }
                else if (current != null)
                {
                    if (current.Count > 1) segments.Add(current);
                    current = null;
                }
            }
            if (current is { Count: > 1 }) segments.Add(current);

            var keys = new List<OverlayKey>(track.Keys.Count);
            for (int k = 0; k < track.Keys.Count; k++)
            {
                var q = ProjectWith(camera.Position, right, up, fwd, near, tanHalf, a, PathPosition(track, type, live, track.Keys[k].Time, liveZoom));
                if (q is { } pt) keys.Add(new OverlayKey(k, pt, track.Keys[k].Time));
            }
            return new CameraPathOverlayResult(segments, keys);
        }

        // The renderers' basis (see MandelbulbCalculator / MathPlane3DCamera.For):
        // right = forward × world-up, up = right × forward, then the pose roll.
        private static bool Basis(in CameraPose camera, CameraUpAxis upAxis,
            out (double X, double Y, double Z) right, out (double X, double Y, double Z) up,
            out (double X, double Y, double Z) fwd, out double near)
        {
            right = up = fwd = default;
            near = 0;
            double fx = camera.Target.X - camera.Position.X, fy = camera.Target.Y - camera.Position.Y, fz = camera.Target.Z - camera.Position.Z;
            double dist = Math.Sqrt(fx * fx + fy * fy + fz * fz);
            if (!(dist > 0) || !double.IsFinite(dist)) return false;
            fwd = (fx / dist, fy / dist, fz / dist);
            var w = upAxis == CameraUpAxis.Z ? (X: 0.0, Y: 0.0, Z: 1.0) : (X: 0.0, Y: 1.0, Z: 0.0);
            double rx = fwd.Y * w.Z - fwd.Z * w.Y, ry = fwd.Z * w.X - fwd.X * w.Z, rz = fwd.X * w.Y - fwd.Y * w.X;
            double rl = Math.Sqrt(rx * rx + ry * ry + rz * rz);
            if (!(rl > 1e-12)) return false;   // looking straight along the up axis
            right = (rx / rl, ry / rl, rz / rl);
            up = (right.Y * fwd.Z - right.Z * fwd.Y, right.Z * fwd.X - right.X * fwd.Z, right.X * fwd.Y - right.Y * fwd.X);
            double roll = camera.Roll;
            if (roll != 0 && double.IsFinite(roll))
            {
                double c = Math.Cos(roll), s = Math.Sin(roll);
                var r0 = right;
                var u0 = up;
                right = (c * r0.X + s * u0.X, c * r0.Y + s * u0.Y, c * r0.Z + s * u0.Z);
                up = (c * u0.X - s * r0.X, c * u0.Y - s * r0.Y, c * u0.Z - s * r0.Z);
            }
            near = dist * 1e-3;
            return true;
        }

        private static OverlayPoint? ProjectWith((double X, double Y, double Z) eye,
            (double X, double Y, double Z) right, (double X, double Y, double Z) up, (double X, double Y, double Z) fwd,
            double near, double tanHalf, double aspect, (double X, double Y, double Z) p)
        {
            double dx = p.X - eye.X, dy = p.Y - eye.Y, dz = p.Z - eye.Z;
            double vz = dx * fwd.X + dy * fwd.Y + dz * fwd.Z;
            if (!(vz > near)) return null;
            double vx = dx * right.X + dy * right.Y + dz * right.Z;
            double vy = dx * up.X + dy * up.Y + dz * up.Z;
            double x = 0.5 + 0.5 * (vx / vz) / (tanHalf * aspect);
            double y = 0.5 - 0.5 * (vy / vz) / tanHalf;
            if (!double.IsFinite(x) || !double.IsFinite(y) || Math.Abs(x - 0.5) > MaxOffscreen || Math.Abs(y - 0.5) > MaxOffscreen) return null;
            return new OverlayPoint(x, y);
        }
    }
}
