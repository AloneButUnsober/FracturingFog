// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Render/CameraTrack.cs
//
// Scene Engine Roadmap — Phase S3: the camera track (the new engine surface).
//
// Everything before S3 was plumbing that ships behind current behaviour; this
// is the first phase that adds a genuinely new authored thing — a time-varying
// camera pose. The 8 distance-estimation raymarchers (Mandelbulb, Mandelbox,
// KIFS, QJulia, QMandel, Kleinian, Bicomplex, UserBulb) each already consume an
// orbit camera as three scalars on FractalParameters — <Type>CameraDistance /
// Theta / Phi. A CameraTrack is a keyframed sequence of those three scalars
// plus an interpolation kind; CameraParamBinding pushes an evaluated pose onto
// the right per-type fields, and CameraTrackAnimator drives it through the
// existing animation bus tick (inheriting the bus's render-completion gate for
// free — camera motion gets the same flicker-free handshake the procedural
// tracks already have).
//
// Pure + deterministic + unit-tested; no I/O, no threading. The bus
// registration + editor UI are the consumers (S5).

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace FracturingFog.Render
{
    /// <summary>The orbit-camera pose the 3D raymarchers consume: spherical
    /// distance from the look-at target plus azimuth (<see cref="Theta"/>, around
    /// the up axis) and polar angle (<see cref="Phi"/>, from the up axis). Mirrors
    /// the <c>&lt;Type&gt;CameraDistance / Theta / Phi</c> triple on
    /// <see cref="FracturingFog.Models.FractalParameters"/>.
    /// <para>#2077 — the target, roll and field of view make it a full pose (see
    /// <see cref="CameraPose"/> / <see cref="CameraGeometry"/>). They default to the
    /// pre-#2077 camera (origin target, no roll, the type's own field of view) and
    /// are left out of saved JSON at their defaults, so older scenes load and save
    /// unchanged.</para></summary>
    public readonly record struct CameraState(double Distance, double Theta, double Phi)
    {
        /// <summary>The field of view a key with <see cref="Fov"/> 0 means when a
        /// track mixes it with explicit ones and the type's own is unknown.</summary>
        public const double DefaultFovDegrees = 60.0;

        /// <summary>#2077 — the look-at target (world units; 0 = the origin).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double TargetX { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double TargetY { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double TargetZ { get; init; }
        /// <summary>#2077 — roll about the view direction, radians.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Roll { get; init; }
        /// <summary>#2077 — vertical field of view, degrees; 0 = the type's own.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Fov { get; init; }

        /// <summary>#2077 — true when the target is not the origin.</summary>
        [JsonIgnore] public bool HasTarget => TargetX != 0 || TargetY != 0 || TargetZ != 0;

        /// <summary>Component-wise linear blend (target, roll and field of view
        /// included). <paramref name="t"/> is not clamped — callers pass a
        /// normalised [0,1] or an eased value.</summary>
        public static CameraState Lerp(in CameraState a, in CameraState b, double t)
            => new(
                a.Distance + (b.Distance - a.Distance) * t,
                a.Theta    + (b.Theta    - a.Theta)    * t,
                a.Phi      + (b.Phi      - a.Phi)      * t)
            {
                TargetX = a.TargetX + (b.TargetX - a.TargetX) * t,
                TargetY = a.TargetY + (b.TargetY - a.TargetY) * t,
                TargetZ = a.TargetZ + (b.TargetZ - a.TargetZ) * t,
                Roll    = a.Roll    + (b.Roll    - a.Roll)    * t,
                Fov     = a.Fov     + (b.Fov     - a.Fov)     * t,
            };
    }

    /// <summary>#2077 — how a <see cref="CameraTrack"/> moves the camera.</summary>
    public enum CameraMoveMode
    {
        /// <summary>Orbit the keys' targets: every pose component blends directly
        /// (the pre-#2077 behaviour). A drawn path may not enter the object.</summary>
        Orbit,

        /// <summary>Move toward a target: as <see cref="Orbit"/>, but the distance
        /// blends in log space, so a straight two-key dive closes in at a constant
        /// zoom rate (the log-distance easing of the slideshow camera-fly legs, #93).</summary>
        Dive,

        /// <summary>Free camera: the keys' positions form the path (blended in world
        /// space), and <see cref="CameraTrack.Look"/> decides where the camera faces.</summary>
        FlyThrough,
    }

    /// <summary>#2077 — where a <see cref="CameraMoveMode.FlyThrough"/> camera faces.</summary>
    public enum CameraLookMode
    {
        /// <summary>At the blended look-at targets of the keys.</summary>
        AtTarget,
        /// <summary>Along the path (its tangent), like a vehicle.</summary>
        AlongPath,
        /// <summary>The keys' own view directions, blended (the target moves with the camera).</summary>
        Free,
    }

    /// <summary>How a <see cref="CameraTrack"/> blends between adjacent keys.</summary>
    public enum CameraInterpolation
    {
        /// <summary>Straight component-wise lerp — constant velocity within a
        /// segment, a velocity discontinuity at each key.</summary>
        Linear,

        /// <summary>Uniform Catmull-Rom spline through the keys — C¹ continuous
        /// (no velocity jump at keys), tangents derived from the neighbouring
        /// keys. Overshoots slightly on sharp direction changes. The default —
        /// smooth camera moves that still pass exactly through every pose.</summary>
        CatmullRom,

        /// <summary>Cubic ease-in / ease-out between adjacent keys (Hermite with
        /// zero endpoint tangents → the camera settles to a stop at every key).
        /// Good for shot-to-shot moves that pause on each pose. Per-key handle
        /// authoring is the deferred S8 easing editor.</summary>
        Bezier,
    }

    /// <summary>Per-key time easing (S8 / Animation-roadmap D.1). Reparametrises
    /// the normalised segment parameter of the segment that <em>starts</em> at a
    /// key, so an author can control how the camera accelerates out of / into
    /// each pose — without a full Bezier-handle curve editor. Orthogonal to
    /// <see cref="CameraInterpolation"/> (which picks the spatial path shape):
    /// the ease reparametrises the segment fraction before the interpolation
    /// basis reads it, so the two compose.</summary>
    public enum CameraEase
    {
        /// <summary>No reparam — constant time flow across the segment (default;
        /// bit-identical to pre-D.1 behaviour).</summary>
        None,
        /// <summary>Accelerate out of the key (slow start): <c>u²</c>.</summary>
        EaseIn,
        /// <summary>Decelerate into the next key (fast start): <c>1-(1-u)²</c>.</summary>
        EaseOut,
        /// <summary>Ease both ends (smoothstep): <c>u²(3-2u)</c> — settles to a
        /// stop at both poses.</summary>
        EaseInOut,
    }

    /// <summary>One camera keyframe: a <see cref="CameraState"/> at a point in
    /// time (seconds from the track's start).</summary>
    public sealed class CameraKey
    {
        /// <summary>Seconds from the track start. Keys are evaluated in
        /// ascending time order (see <see cref="CameraTrack"/> remarks).</summary>
        public double Time { get; set; }

        /// <summary>The pose at <see cref="Time"/>.</summary>
        public CameraState State { get; set; }

        /// <summary>Time easing applied across the segment that starts at this
        /// key (D.1). Default <see cref="CameraEase.None"/>.</summary>
        public CameraEase Ease { get; set; } = CameraEase.None;

        public CameraKey() { }

        public CameraKey(double time, CameraState state)
        {
            Time = time;
            State = state;
        }

        public CameraKey(double time, double distance, double theta, double phi)
            : this(time, new CameraState(distance, theta, phi)) { }

        /// <summary>Reparametrise <paramref name="u"/> ∈ [0,1] per <paramref name="ease"/>.
        /// Endpoints are fixed (0→0, 1→1) so keys are always passed through
        /// exactly; only the traversal speed between them changes.</summary>
        public static double ApplyEase(CameraEase ease, double u)
        {
            if (u <= 0) return 0;
            if (u >= 1) return 1;
            return ease switch
            {
                CameraEase.EaseIn    => u * u,
                CameraEase.EaseOut   => 1.0 - (1.0 - u) * (1.0 - u),
                CameraEase.EaseInOut => u * u * (3.0 - 2.0 * u),
                _                    => u,
            };
        }
    }

    /// <summary>
    /// A keyframed camera path. <see cref="Keys"/> must be in ascending
    /// <see cref="CameraKey.Time"/> order (use <see cref="Add"/>, which inserts
    /// sorted). <see cref="Evaluate"/> clamps outside the key range and blends
    /// inside it per <see cref="Interpolation"/>.
    ///
    /// <para>Angles interpolate literally, not shortest-path: a track from
    /// θ = 0 to θ = 4π orbits twice on purpose. Authors get exactly the path
    /// their keys describe.</para>
    /// </summary>
    public sealed class CameraTrack
    {
        /// <summary>Keyframes in ascending time order.</summary>
        public List<CameraKey> Keys { get; set; } = new();

        /// <summary>Blend kind between adjacent keys. Default
        /// <see cref="CameraInterpolation.CatmullRom"/>.</summary>
        public CameraInterpolation Interpolation { get; set; } = CameraInterpolation.CatmullRom;

        /// <summary>#2077 — how the camera moves (default <see cref="CameraMoveMode.Orbit"/>,
        /// left out of saved JSON so older scenes are unchanged).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public CameraMoveMode Mode { get; set; } = CameraMoveMode.Orbit;

        /// <summary>#2077 — where a fly-through camera faces (ignored by the other modes).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public CameraLookMode Look { get; set; } = CameraLookMode.AtTarget;

        /// <summary>Absolute end time — the last key's <see cref="CameraKey.Time"/>,
        /// or 0 when empty. The animator loops / clamps against this. Tracks
        /// normally start at time 0 for a clean loop.</summary>
        public double Duration => Keys.Count == 0 ? 0.0 : Keys[Keys.Count - 1].Time;

        /// <summary>#2077 — true when the track needs the full pose: a Dive or
        /// Fly-through, or any key with a target, roll or field of view. A plain
        /// orbit track writes only the orbit triple (the pre-#2077 behaviour).</summary>
        [JsonIgnore]
        public bool UsesPose
        {
            get
            {
                if (Mode != CameraMoveMode.Orbit) return true;
                foreach (var k in Keys)
                    if (k.State.HasTarget || k.State.Roll != 0 || k.State.Fov != 0) return true;
                return false;
            }
        }

        /// <summary>Insert a key in ascending-time order.</summary>
        public void Add(CameraKey key)
        {
            ArgumentNullException.ThrowIfNull(key);
            int i = Keys.Count;
            while (i > 0 && Keys[i - 1].Time > key.Time) i--;
            Keys.Insert(i, key);
        }

        /// <summary>Evaluate the pose at <paramref name="time"/> (seconds) for a y-up
        /// type. See <see cref="Evaluate(double, CameraUpAxis, double)"/>.</summary>
        public CameraState Evaluate(double time) => Evaluate(time, CameraUpAxis.Y, CameraState.DefaultFovDegrees);

        /// <summary>Evaluate the pose at <paramref name="time"/> (seconds).
        /// Below the first key returns the first pose; above the last returns
        /// the last; between keys blends per <see cref="Interpolation"/> and
        /// <see cref="Mode"/>. <paramref name="up"/> is the type's world up axis (it
        /// shapes fly-through paths only); <paramref name="nativeFovDegrees"/> stands
        /// in for keys with field of view 0 when the track mixes them with explicit
        /// ones.</summary>
        /// <exception cref="InvalidOperationException">The track has no keys —
        /// evaluating an empty path would silently produce a degenerate
        /// zero-distance camera, so it is an explicit error.</exception>
        public CameraState Evaluate(double time, CameraUpAxis up, double nativeFovDegrees)
        {
            int n = Keys.Count;
            if (n == 0)
                throw new InvalidOperationException("CameraTrack has no keys to evaluate.");
            bool fly = Mode == CameraMoveMode.FlyThrough && n > 1;
            // Orbit / dive (and a one-key fly-through) hold the exact key pose
            // outside the key range; a fly-through recomputes its facing there.
            if (!fly)
            {
                if (n == 1 || time <= Keys[0].Time) return Keys[0].State;
                if (time >= Keys[n - 1].Time) return Keys[n - 1].State;
            }

            // Find segment [i, i+1] with Keys[i].Time <= time < Keys[i+1].Time
            // (clamped to the first / last segment for a fly-through).
            int i = 0;
            while (i < n - 2 && Keys[i + 1].Time <= time) i++;
            double t0 = Keys[i].Time;
            double t1 = Keys[i + 1].Time;
            double span = t1 - t0;
            double u = span > 0 ? (time - t0) / span : 0.0; // coincident keys → step
            u = Math.Clamp(u, 0.0, 1.0);

            // Per-key time easing (D.1): reparametrise the segment fraction using
            // the starting key's ease before the spatial basis reads it.
            u = CameraKey.ApplyEase(Keys[i].Ease, u);

            int i0 = i - 1 >= 0 ? i - 1 : i, i3 = i + 2 < n ? i + 2 : i + 1;
            var k0 = Keys[i0].State; var k1 = Keys[i].State; var k2 = Keys[i + 1].State; var k3 = Keys[i3].State;
            FovStandIn(ref k0, ref k1, ref k2, ref k3, nativeFovDegrees);

            if (fly) return EvaluateFly(k0, k1, k2, k3, u, up);

            if (Mode != CameraMoveMode.Dive)
                return Blend(k0, k1, k2, k3, u);   // the pre-#2077 orbit blend

            // Dive: the distance channel blends as log(d), so equal time steps are
            // equal zoom ratios (#93's log-distance easing). At the first / last key
            // the missing neighbour is extrapolated in a straight line (not
            // duplicated), so a Catmull-Rom dive keeps its zoom rate to the ends.
            // Both are common practice, credited in Docs/Resources-Bibliography.md
            // (Scene Engine section; primary sources awaiting verification).
            var l0 = LogDist(k0); var l1 = LogDist(k1); var l2 = LogDist(k2); var l3 = LogDist(k3);
            if (i0 == i) l0 = l0 with { Distance = 2.0 * l1.Distance - l2.Distance };
            if (i3 == i + 1) l3 = l3 with { Distance = 2.0 * l2.Distance - l1.Distance };
            var b = Blend(l0, l1, l2, l3, u);
            return b with { Distance = Math.Exp(b.Distance) };
        }

        // Keys with field of view 0 mean "the type's own"; when a segment mixes them
        // with explicit values, blend from the type's own value instead of from 0.
        private static void FovStandIn(ref CameraState a, ref CameraState b, ref CameraState c, ref CameraState d, double native)
        {
            if (a.Fov == 0 && b.Fov == 0 && c.Fov == 0 && d.Fov == 0) return;
            double f = native > 0 ? native : CameraState.DefaultFovDegrees;
            if (a.Fov == 0) a = a with { Fov = f };
            if (b.Fov == 0) b = b with { Fov = f };
            if (c.Fov == 0) c = c with { Fov = f };
            if (d.Fov == 0) d = d with { Fov = f };
        }

        private static CameraState LogDist(in CameraState s)
            => s with { Distance = Math.Log(Math.Max(1e-300, s.Distance)) };

        // Blend every component of the pose with the track's basis.
        private CameraState Blend(in CameraState p0, in CameraState p1, in CameraState p2, in CameraState p3, double u)
        {
            switch (Interpolation)
            {
                case CameraInterpolation.Linear:
                    return CameraState.Lerp(p1, p2, u);

                case CameraInterpolation.Bezier:
                    // Smoothstep = cubic Hermite with zero endpoint tangents.
                    return CameraState.Lerp(p1, p2, u * u * (3.0 - 2.0 * u));

                case CameraInterpolation.CatmullRom:
                default:
                    // Neighbour keys for the tangents; clamp at the ends so the
                    // first / last segment uses a one-sided tangent.
                    return new CameraState(
                        CatmullRom(p0.Distance, p1.Distance, p2.Distance, p3.Distance, u),
                        CatmullRom(p0.Theta,    p1.Theta,    p2.Theta,    p3.Theta,    u),
                        CatmullRom(p0.Phi,      p1.Phi,      p2.Phi,      p3.Phi,      u))
                    {
                        TargetX = CatmullRom(p0.TargetX, p1.TargetX, p2.TargetX, p3.TargetX, u),
                        TargetY = CatmullRom(p0.TargetY, p1.TargetY, p2.TargetY, p3.TargetY, u),
                        TargetZ = CatmullRom(p0.TargetZ, p1.TargetZ, p2.TargetZ, p3.TargetZ, u),
                        Roll    = CatmullRom(p0.Roll,    p1.Roll,    p2.Roll,    p3.Roll,    u),
                        Fov     = CatmullRom(p0.Fov,     p1.Fov,     p2.Fov,     p3.Fov,     u),
                    };
            }
        }

        // One coordinate along the track's spatial basis, and its derivative in u.
        private double Path(double a, double b, double c, double d, double u)
            => Interpolation switch
            {
                CameraInterpolation.Linear => b + (c - b) * u,
                CameraInterpolation.Bezier => b + (c - b) * (u * u * (3.0 - 2.0 * u)),
                _ => CatmullRom(a, b, c, d, u),
            };

        private double PathSlope(double a, double b, double c, double d, double u)
            => Interpolation switch
            {
                // Smoothstep stops at the keys; its direction is still b → c.
                CameraInterpolation.Linear or CameraInterpolation.Bezier => c - b,
                _ => 0.5 * ((-a + c) + 2.0 * (2.0 * a - 5.0 * b + 4.0 * c - d) * u
                           + 3.0 * (-a + 3.0 * b - 3.0 * c + d) * u * u),
            };

        // Fly-through: blend positions in world space, then face per Look.
        private CameraState EvaluateFly(in CameraState s0, in CameraState s1, in CameraState s2, in CameraState s3,
                                        double u, CameraUpAxis up)
        {
            var q0 = CameraGeometry.PositionOf(s0, up); var q1 = CameraGeometry.PositionOf(s1, up);
            var q2 = CameraGeometry.PositionOf(s2, up); var q3 = CameraGeometry.PositionOf(s3, up);
            var pos = (X: Path(q0.X, q1.X, q2.X, q3.X, u), Y: Path(q0.Y, q1.Y, q2.Y, q3.Y, u), Z: Path(q0.Z, q1.Z, q2.Z, q3.Z, u));
            double roll = Path(s0.Roll, s1.Roll, s2.Roll, s3.Roll, u);
            double fov = Path(s0.Fov, s1.Fov, s2.Fov, s3.Fov, u);
            double look = Math.Max(1e-12, Path(s0.Distance, s1.Distance, s2.Distance, s3.Distance, u));
            double thetaNear = s1.Theta + (s2.Theta - s1.Theta) * u;

            (double X, double Y, double Z) target;
            switch (Look)
            {
                case CameraLookMode.AlongPath:
                {
                    var dir = (X: PathSlope(q0.X, q1.X, q2.X, q3.X, u), Y: PathSlope(q0.Y, q1.Y, q2.Y, q3.Y, u), Z: PathSlope(q0.Z, q1.Z, q2.Z, q3.Z, u));
                    if (!Unit(ref dir)) dir = (q2.X - q1.X, q2.Y - q1.Y, q2.Z - q1.Z);
                    if (!Unit(ref dir)) dir = Facing(s1, q1);
                    target = (pos.X + dir.X * look, pos.Y + dir.Y * look, pos.Z + dir.Z * look);
                    break;
                }
                case CameraLookMode.Free:
                {
                    var f0 = Facing(s0, q0); var f1 = Facing(s1, q1); var f2 = Facing(s2, q2); var f3 = Facing(s3, q3);
                    var dir = (X: Path(f0.X, f1.X, f2.X, f3.X, u), Y: Path(f0.Y, f1.Y, f2.Y, f3.Y, u), Z: Path(f0.Z, f1.Z, f2.Z, f3.Z, u));
                    if (!Unit(ref dir)) dir = f1;
                    target = (pos.X + dir.X * look, pos.Y + dir.Y * look, pos.Z + dir.Z * look);
                    break;
                }
                default:   // AtTarget
                    target = (Path(s0.TargetX, s1.TargetX, s2.TargetX, s3.TargetX, u),
                              Path(s0.TargetY, s1.TargetY, s2.TargetY, s3.TargetY, u),
                              Path(s0.TargetZ, s1.TargetZ, s2.TargetZ, s3.TargetZ, u));
                    break;
            }
            return CameraGeometry.FromPose(new CameraPose(pos, target, roll, fov), up, thetaNear);
        }

        // A key's unit view direction (position → target).
        private static (double X, double Y, double Z) Facing(in CameraState s, (double X, double Y, double Z) pos)
        {
            var d = (X: s.TargetX - pos.X, Y: s.TargetY - pos.Y, Z: s.TargetZ - pos.Z);
            return Unit(ref d) ? d : (0.0, 0.0, -1.0);
        }

        private static bool Unit(ref (double X, double Y, double Z) v)
        {
            double l = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
            if (!(l > 1e-12) || !double.IsFinite(l)) return false;
            v = (v.X / l, v.Y / l, v.Z / l);
            return true;
        }

        /// <summary>Uniform Catmull-Rom basis for one component at parameter
        /// <paramref name="u"/> in [0,1] across the segment p1→p2.</summary>
        private static double CatmullRom(double p0, double p1, double p2, double p3, double u)
        {
            double u2 = u * u;
            double u3 = u2 * u;
            return 0.5 * (
                (2.0 * p1)
              + (-p0 + p2) * u
              + (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * u2
              + (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * u3);
        }
    }
}
