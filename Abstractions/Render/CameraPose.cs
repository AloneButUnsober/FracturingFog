// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Render/CameraPose.cs
//
// #2077 — the full scene camera pose: position, look-at target, roll and field of
// view, and the conversion to and from the orbit form the 3D renderers read
// (distance / azimuth / elevation around the target, see CameraState).
//
// The two forms carry the same information: a camera at P looking at T is the
// orbit camera around T at distance |P − T| in the direction of P − T. Keeping
// the keys in orbit form means every pre-#2077 scene key (target at the origin,
// no roll, the type's own field of view) already is a pose, so old scenes play
// unchanged with no conversion step.
//
// The spherical convention depends on the type's world: the raymarchers are
// y-up (P = d·(sinφ cosθ, cosφ, sinφ sinθ)), Math Plane 3D and Cosmic Web are
// z-up (P = d·(sinφ cosθ, sinφ sinθ, cosφ)). CameraParamBinding.UpAxisOf says
// which one a type uses.

using System;

namespace FracturingFog.Render
{
    /// <summary>#2077 — which world axis a type's orbit camera treats as up.</summary>
    public enum CameraUpAxis
    {
        /// <summary>y up: the distance-estimation raymarchers.</summary>
        Y,
        /// <summary>z up: Math Plane 3D and Cosmic Web.</summary>
        Z,
    }

    /// <summary>#2077 — a camera as position, look-at target, roll (radians) and
    /// vertical field of view (degrees; 0 = the type's own).</summary>
    public readonly record struct CameraPose(
        (double X, double Y, double Z) Position,
        (double X, double Y, double Z) Target,
        double Roll = 0.0,
        double FovDegrees = 0.0);

    /// <summary>#2077 — orbit form ⇄ position / target form.</summary>
    public static class CameraGeometry
    {
        /// <summary>The camera's offset from its target for an orbit at distance
        /// <paramref name="distance"/>, azimuth <paramref name="theta"/> and polar
        /// angle <paramref name="phi"/> (from the up axis).</summary>
        public static (double X, double Y, double Z) Offset(CameraUpAxis up, double distance, double theta, double phi)
        {
            double s = Math.Sin(phi);
            return up == CameraUpAxis.Z
                ? (distance * s * Math.Cos(theta), distance * s * Math.Sin(theta), distance * Math.Cos(phi))
                : (distance * s * Math.Cos(theta), distance * Math.Cos(phi), distance * s * Math.Sin(theta));
        }

        /// <summary>The camera's world position for <paramref name="state"/>.</summary>
        public static (double X, double Y, double Z) PositionOf(in CameraState state, CameraUpAxis up)
        {
            var o = Offset(up, state.Distance, state.Theta, state.Phi);
            return (state.TargetX + o.X, state.TargetY + o.Y, state.TargetZ + o.Z);
        }

        /// <summary>The orbit-form <paramref name="state"/> as a pose.</summary>
        public static CameraPose ToPose(in CameraState state, CameraUpAxis up)
            => new(PositionOf(state, up), (state.TargetX, state.TargetY, state.TargetZ), state.Roll, state.Fov);

        /// <summary>
        /// The orbit form of <paramref name="pose"/>. The azimuth is unwrapped to the
        /// turn nearest <paramref name="thetaNear"/>, so a path that keeps turning
        /// does not snap back by 2π between frames. A camera sitting on its target
        /// (no direction) keeps <paramref name="thetaNear"/> and looks along −up.
        /// </summary>
        public static CameraState FromPose(in CameraPose pose, CameraUpAxis up, double thetaNear = 0.0)
        {
            double ox = pose.Position.X - pose.Target.X;
            double oy = pose.Position.Y - pose.Target.Y;
            double oz = pose.Position.Z - pose.Target.Z;
            double d = Math.Sqrt(ox * ox + oy * oy + oz * oz);
            double theta = thetaNear, phi = 0.0;
            if (d > 0)
            {
                double ou = up == CameraUpAxis.Z ? oz : oy;
                double ob = up == CameraUpAxis.Z ? oy : oz;   // the second horizontal axis
                phi = Math.Acos(Math.Clamp(ou / d, -1.0, 1.0));
                if (ox != 0 || ob != 0)
                {
                    double raw = Math.Atan2(ob, ox);
                    theta = raw + 2 * Math.PI * Math.Round((thetaNear - raw) / (2 * Math.PI));
                }
            }
            return new CameraState(d, theta, phi)
            {
                TargetX = pose.Target.X, TargetY = pose.Target.Y, TargetZ = pose.Target.Z,
                Roll = pose.Roll, Fov = pose.FovDegrees,
            };
        }
    }
}
