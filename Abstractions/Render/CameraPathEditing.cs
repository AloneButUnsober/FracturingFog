// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Render/CameraPathEditing.cs
//
// #2079 — the pure half of the camera path editor (design board 23): the views'
// coordinates (top = the horizontal plane, side = elevation / log distance /
// height along the path), moving a key in a view, shape presets per move mode,
// timing (constant speed by arc length, ease in / out, per key), the closed
// loop, the speed graph, the object's top-view silhouette from the live distance
// estimate, and picking a look-at target on the camera view.
//
// Nothing here is new technique. Constant speed retimes the keys by the path's
// arc length (as CameraPathFit already times drawn keys); a Dive measures its
// length relative to the distance, so equal steps are equal zoom ratios (the
// log-distance rate of CameraTrack's Dive). The silhouette and the pick sphere-
// trace the live distance estimate (Hart, "Sphere tracing", 1996 — see
// Docs/Resources-Bibliography.md); the pick ray is the inverse of
// CameraPathOverlay's pinhole projection.

using System;
using System.Collections.Generic;
using System.Threading;

namespace FracturingFog.Render
{
    /// <summary>#2079 — how the editor times the keys.</summary>
    public enum CameraPathTiming
    {
        /// <summary>Keys timed by arc length: constant speed along the path.</summary>
        ConstantSpeed,
        /// <summary>Constant speed, easing out of the first key and into the last.</summary>
        EaseInOut,
        /// <summary>The keys keep their own times (and eases).</summary>
        PerKey,
    }

    /// <summary>#2079 — shape presets (each belongs to one move mode).</summary>
    public enum CameraPathShape
    {
        Circle, SpiralUp, Figure8, RiseAndFall,
        StraightIn, SpiralIn, Swoop,
        FlyBy, Tunnel, Corkscrew,
    }

    /// <summary>#2079 — camera path editor maths (no UI).</summary>
    public static class CameraPathEditing
    {
        private const double TwoPi = 2 * Math.PI;

        // ── Elevation ────────────────────────────────────────────────────────

        /// <summary>Elevation above the horizontal plane, radians. For the 3D types
        /// φ is the angle from the up axis; the Relief 3D camera stores elevation in φ.</summary>
        public static double ElevationOf(in CameraState s, bool relief) => relief ? s.Phi : Math.PI / 2 - s.Phi;

        /// <summary>φ for elevation <paramref name="elevation"/> (radians).</summary>
        public static double PhiFromElevation(double elevation, bool relief) => relief ? elevation : Math.PI / 2 - elevation;

        /// <summary>The key's camera position in the editor's world: the type's own
        /// position for the 3D types; for Relief 3D, the orbit as a y-up sphere.</summary>
        public static (double X, double Y, double Z) Position(in CameraState s, CameraUpAxis up, bool relief)
            => relief
                ? CameraGeometry.PositionOf(s with { Phi = Math.PI / 2 - s.Phi }, CameraUpAxis.Y)
                : CameraGeometry.PositionOf(s, up);

        /// <summary>Top view: the position on the horizontal plane.</summary>
        public static (double A, double B) Plan((double X, double Y, double Z) p, CameraUpAxis up)
            => up == CameraUpAxis.Z ? (p.X, p.Y) : (p.X, p.Z);

        /// <summary>Height along the up axis.</summary>
        public static double Height((double X, double Y, double Z) p, CameraUpAxis up)
            => up == CameraUpAxis.Z ? p.Z : p.Y;

        private static (double X, double Y, double Z) FromPlan(double a, double b, double h, CameraUpAxis up)
            => up == CameraUpAxis.Z ? (a, b, h) : (a, h, b);

        private static (double A, double B) TargetPlan(in CameraState s, CameraUpAxis up)
            => Plan((s.TargetX, s.TargetY, s.TargetZ), up);

        // ── Moving keys in the views ─────────────────────────────────────────

        /// <summary>Drag a key in the top view to (<paramref name="a"/>, <paramref name="b"/>).
        /// Orbit / Dive keep the elevation and target (azimuth and distance follow);
        /// Fly-through keeps the height and target and moves the position.</summary>
        public static CameraState MoveInPlan(in CameraState s, double a, double b, CameraMoveMode mode, CameraUpAxis up, bool relief)
        {
            if (mode == CameraMoveMode.FlyThrough && !relief)
            {
                var pos = Position(s, up, false);
                var moved = FromPlan(a, b, Height(pos, up), up);
                return FromPosition(s, moved, up);
            }
            var (ta, tb) = relief ? (0.0, 0.0) : TargetPlan(s, up);
            double ha = a - ta, hb = b - tb;
            double r = Math.Sqrt(ha * ha + hb * hb);
            if (!(r > 1e-12)) return s;
            double theta = Unwrap(Math.Atan2(hb, ha), s.Theta);
            double cosE = Math.Cos(ElevationOf(s, relief));
            double d = cosE > 1e-6 ? r / cosE : s.Distance;
            return s with { Distance = d, Theta = theta };
        }

        /// <summary>What the side view plots for <paramref name="mode"/>: elevation
        /// (degrees) for Orbit, log10 of the distance for Dive, height for Fly-through.</summary>
        public static double SideValue(in CameraState s, CameraMoveMode mode, CameraUpAxis up, bool relief) => mode switch
        {
            CameraMoveMode.Dive => Math.Log10(Math.Max(1e-300, s.Distance)),
            CameraMoveMode.FlyThrough when !relief => Height(Position(s, up, false), up),
            _ => ElevationOf(s, relief) * 180.0 / Math.PI,
        };

        /// <summary>Drag a key in the side view to <paramref name="value"/> (see <see cref="SideValue"/>).</summary>
        public static CameraState MoveInSide(in CameraState s, double value, CameraMoveMode mode, CameraUpAxis up, bool relief)
        {
            if (!double.IsFinite(value)) return s;
            switch (mode)
            {
                case CameraMoveMode.Dive:
                    return s with { Distance = Math.Pow(10, value) };
                case CameraMoveMode.FlyThrough when !relief:
                {
                    var pos = Position(s, up, false);
                    var (a, b) = Plan(pos, up);
                    return FromPosition(s, FromPlan(a, b, value, up), up);
                }
                default:
                {
                    double lo = relief ? CameraParamBinding.ReliefMinElevationDeg : -89.0;
                    double hi = relief ? CameraParamBinding.ReliefMaxElevationDeg : 89.0;
                    double e = Math.Clamp(value, lo, hi) * Math.PI / 180.0;
                    return s with { Phi = PhiFromElevation(e, relief) };
                }
            }
        }

        // The orbit form of a camera at world position p looking at s's target.
        private static CameraState FromPosition(in CameraState s, (double X, double Y, double Z) p, CameraUpAxis up)
        {
            var pose = new CameraPose(p, (s.TargetX, s.TargetY, s.TargetZ), s.Roll, s.Fov);
            var o = CameraGeometry.FromPose(pose, up, s.Theta);
            return o.Distance > 1e-12 ? o : s;
        }

        private static double Unwrap(double angle, double near)
            => angle + TwoPi * Math.Round((near - angle) / TwoPi);

        /// <summary>Move every key's look-at target to <paramref name="target"/>:
        /// Orbit / Dive keep each key's distance and angles (the move follows the
        /// target); Fly-through keeps the camera positions.</summary>
        public static void SetTarget(CameraTrack track, (double X, double Y, double Z) target, CameraUpAxis up)
        {
            ArgumentNullException.ThrowIfNull(track);
            foreach (var k in track.Keys)
            {
                var s = k.State;
                if (track.Mode == CameraMoveMode.FlyThrough)
                {
                    var pos = CameraGeometry.PositionOf(s, up);
                    var moved = s with { TargetX = target.X, TargetY = target.Y, TargetZ = target.Z };
                    k.State = FromPosition(moved, pos, up);
                }
                else
                {
                    k.State = s with { TargetX = target.X, TargetY = target.Y, TargetZ = target.Z };
                }
            }
        }

        // ── Keys on the path ─────────────────────────────────────────────────

        /// <summary>A key at <paramref name="time"/> holding the pose the track
        /// already plays there (adding it does not move the camera of a Linear track,
        /// and barely bends a curved one). Inserted in time order; returns it.</summary>
        public static CameraKey InsertOnPath(CameraTrack track, double time, CameraUpAxis up, double nativeFov)
        {
            ArgumentNullException.ThrowIfNull(track);
            var key = new CameraKey(time, track.Keys.Count > 0 ? track.Evaluate(time, up, nativeFov) : new CameraState(3, 0, Math.PI / 2 - 0.35));
            if (track.Mode == CameraMoveMode.FlyThrough && track.Keys.Count > 0)
            {
                // A fly-through sample faces along / at its look: keep the neighbour's
                // target so AtTarget keys stay on one target.
                int near = NearestIndex(track, time);
                var nk = track.Keys[near].State;
                var pos = CameraGeometry.PositionOf(key.State, up);
                key.State = FromPosition(key.State with { TargetX = nk.TargetX, TargetY = nk.TargetY, TargetZ = nk.TargetZ, Roll = nk.Roll, Fov = nk.Fov }, pos, up);
            }
            track.Add(key);
            return key;
        }

        private static int NearestIndex(CameraTrack track, double time)
        {
            int best = 0;
            for (int i = 1; i < track.Keys.Count; i++)
                if (Math.Abs(track.Keys[i].Time - time) < Math.Abs(track.Keys[best].Time - time)) best = i;
            return best;
        }

        /// <summary>Sort the keys by time (after a drag in the timing strip).</summary>
        public static void SortKeys(CameraTrack track)
        {
            ArgumentNullException.ThrowIfNull(track);
            track.Keys.Sort((x, y) => x.Time.CompareTo(y.Time));
        }

        // ── Timing ───────────────────────────────────────────────────────────

        /// <summary>The length of each segment between keys, sampled along the
        /// played path (<paramref name="samplesPerSegment"/> steps). A Dive measures
        /// each step relative to the camera's distance, so equal lengths are equal
        /// zoom ratios.</summary>
        public static double[] SegmentLengths(CameraTrack track, CameraUpAxis up, double nativeFov, bool relief = false, int samplesPerSegment = 32)
        {
            ArgumentNullException.ThrowIfNull(track);
            int n = track.Keys.Count;
            var len = new double[Math.Max(0, n - 1)];
            if (n < 2) return len;
            int m = Math.Clamp(samplesPerSegment, 2, 512);
            bool dive = track.Mode == CameraMoveMode.Dive;
            for (int i = 0; i < n - 1; i++)
            {
                double t0 = track.Keys[i].Time, t1 = track.Keys[i + 1].Time;
                if (!(t1 > t0))
                {
                    // Coincident keys: the straight step between them.
                    len[i] = StepLength(track.Keys[i].State, track.Keys[i + 1].State, up, relief, dive);
                    continue;
                }
                var prev = track.Evaluate(t0, up, nativeFov);
                double sum = 0;
                for (int j = 1; j <= m; j++)
                {
                    var cur = track.Evaluate(t0 + (t1 - t0) * j / m, up, nativeFov);
                    sum += StepLength(prev, cur, up, relief, dive);
                    prev = cur;
                }
                len[i] = sum;
            }
            return len;
        }

        private static double StepLength(in CameraState a, in CameraState b, CameraUpAxis up, bool relief, bool dive)
        {
            var p = Position(a, up, relief);
            var q = Position(b, up, relief);
            double dx = q.X - p.X, dy = q.Y - p.Y, dz = q.Z - p.Z;
            double step = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (!dive) return step;
            double d = 0.5 * (Math.Max(1e-300, a.Distance) + Math.Max(1e-300, b.Distance));
            return step / d;
        }

        /// <summary>Re-time the keys over <paramref name="duration"/> seconds.
        /// ConstantSpeed / EaseInOut place them by the path's arc length (EaseInOut
        /// also eases out of the first key and into the last, the others linear);
        /// PerKey keeps their spacing, scaled to the duration.</summary>
        public static void Retime(CameraTrack track, CameraPathTiming timing, double duration, CameraUpAxis up, double nativeFov, bool relief = false)
        {
            ArgumentNullException.ThrowIfNull(track);
            int n = track.Keys.Count;
            if (n == 0 || !(duration > 0)) return;
            if (n == 1) { track.Keys[0].Time = 0; return; }

            if (timing == CameraPathTiming.PerKey)
            {
                double t0 = track.Keys[0].Time, span = track.Keys[^1].Time - t0;
                for (int i = 0; i < n; i++)
                    track.Keys[i].Time = span > 0 ? (track.Keys[i].Time - t0) / span * duration : duration * i / (n - 1);
                return;
            }

            // Arc length needs a path to measure: lay the keys out evenly first.
            for (int i = 0; i < n; i++) track.Keys[i].Time = duration * i / (n - 1);
            var len = SegmentLengths(track, up, nativeFov, relief);
            double total = 0;
            foreach (double l in len) total += l;
            double acc = 0;
            for (int i = 0; i < n; i++)
            {
                track.Keys[i].Time = total > 0 ? duration * acc / total : duration * i / (n - 1);
                if (i < len.Length) acc += len[i];
                track.Keys[i].Ease = CameraEase.None;
            }
            track.Keys[^1].Time = duration;
            if (timing == CameraPathTiming.EaseInOut)
            {
                if (n == 2) track.Keys[0].Ease = CameraEase.EaseInOut;
                else
                {
                    track.Keys[0].Ease = CameraEase.EaseIn;
                    track.Keys[n - 2].Ease = CameraEase.EaseOut;
                }
            }
        }

        /// <summary>Speed along the played path at <paramref name="samples"/> times
        /// (world units per second; a Dive in zoom ratios per second), for the
        /// timing strip's graph.</summary>
        public static (double Time, double Speed)[] SpeedProfile(CameraTrack track, CameraUpAxis up, double nativeFov, bool relief = false, int samples = 200)
        {
            ArgumentNullException.ThrowIfNull(track);
            if (track.Keys.Count < 2) return Array.Empty<(double, double)>();
            double t0 = track.Keys[0].Time, t1 = track.Keys[^1].Time;
            if (!(t1 > t0)) return Array.Empty<(double, double)>();
            int m = Math.Clamp(samples, 8, 4096);
            bool dive = track.Mode == CameraMoveMode.Dive;
            var res = new (double, double)[m];
            double dt = (t1 - t0) / m;
            var prev = track.Evaluate(t0, up, nativeFov);
            for (int i = 0; i < m; i++)
            {
                double t = t0 + dt * (i + 1);
                var cur = track.Evaluate(t, up, nativeFov);
                res[i] = (t - dt / 2, StepLength(prev, cur, up, relief, dive) / dt);
                prev = cur;
            }
            return res;
        }

        // ── Closed loop ──────────────────────────────────────────────────────

        /// <summary>Close the path: a last key back on the first pose, <paramref name="gap"/>
        /// (default one average key gap) after the current last key (its azimuth unwrapped the nearest way
        /// round from the last key, so a circle keeps going round instead of unwinding).</summary>
        public static void Close(CameraTrack track, double? gap = null)
        {
            ArgumentNullException.ThrowIfNull(track);
            int n = track.Keys.Count;
            if (n < 2) return;
            var first = track.Keys[0].State;
            var last = track.Keys[^1].State;
            double step = gap is { } g && g > 0 ? g : (track.Keys[^1].Time - track.Keys[0].Time) / (n - 1);
            if (!(step > 0)) step = 1;
            // The first azimuth taken the nearest way round from the last key, so a
            // circle completes its turn and a figure 8 (which never winds) does not.
            var closing = first with { Theta = Unwrap(first.Theta, last.Theta) };
            track.Add(new CameraKey(track.Keys[^1].Time + step, closing) { Ease = track.Keys[^1].Ease });
        }

        /// <summary>True when the last key is back on the first pose (same angle mod 2π).</summary>
        public static bool IsClosed(CameraTrack track)
        {
            ArgumentNullException.ThrowIfNull(track);
            if (track.Keys.Count < 3) return false;
            var a = track.Keys[0].State;
            var b = track.Keys[^1].State;
            double dTheta = b.Theta - a.Theta;
            return Math.Abs(dTheta - TwoPi * Math.Round(dTheta / TwoPi)) < 1e-9
                   && Math.Abs(a.Distance - b.Distance) < 1e-9 && Math.Abs(a.Phi - b.Phi) < 1e-9
                   && a.TargetX == b.TargetX && a.TargetY == b.TargetY && a.TargetZ == b.TargetZ;
        }

        // ── Shape presets ────────────────────────────────────────────────────

        /// <summary>The presets offered for <paramref name="mode"/>.</summary>
        public static IReadOnlyList<CameraPathShape> ShapesFor(CameraMoveMode mode) => mode switch
        {
            CameraMoveMode.Dive => new[] { CameraPathShape.StraightIn, CameraPathShape.SpiralIn, CameraPathShape.Swoop },
            CameraMoveMode.FlyThrough => new[] { CameraPathShape.FlyBy, CameraPathShape.Tunnel, CameraPathShape.Corkscrew },
            _ => new[] { CameraPathShape.Circle, CameraPathShape.SpiralUp, CameraPathShape.Figure8, CameraPathShape.RiseAndFall },
        };

        public static string ShapeLabel(CameraPathShape shape) => shape switch
        {
            CameraPathShape.SpiralUp => "Spiral up",
            CameraPathShape.Figure8 => "Figure 8",
            CameraPathShape.RiseAndFall => "Rise & fall",
            CameraPathShape.StraightIn => "Straight in",
            CameraPathShape.SpiralIn => "Spiral in",
            CameraPathShape.FlyBy => "Fly-by",
            _ => shape.ToString(),
        };

        /// <summary>The move mode a preset belongs to.</summary>
        public static CameraMoveMode ModeOf(CameraPathShape shape) => shape switch
        {
            CameraPathShape.StraightIn or CameraPathShape.SpiralIn or CameraPathShape.Swoop => CameraMoveMode.Dive,
            CameraPathShape.FlyBy or CameraPathShape.Tunnel or CameraPathShape.Corkscrew => CameraMoveMode.FlyThrough,
            _ => CameraMoveMode.Orbit,
        };

        /// <summary>
        /// A fresh track of <paramref name="shape"/>: <paramref name="distance"/> is
        /// the orbit radius (or the dive's start, or the fly-through's scale) around
        /// <paramref name="target"/>; <paramref name="closeDistance"/> is how near a
        /// dive ends. Keys are timed at constant speed over <paramref name="duration"/>.
        /// Relief 3D gets the Orbit and Dive shapes on its azimuth / elevation / zoom
        /// camera (#2187); its fly shapes fall back to a circle.
        /// </summary>
        public static CameraTrack Shape(CameraPathShape shape, double duration, double distance,
            (double X, double Y, double Z) target, CameraUpAxis up, bool relief = false, double closeDistance = 0,
            CameraInterpolation interpolation = CameraInterpolation.CatmullRom)
        {
            double d = distance > 0 && double.IsFinite(distance) ? distance : 3.0;
            double near = closeDistance > 0 && closeDistance < d ? closeDistance : d * 0.02;
            var mode = relief && ModeOf(shape) == CameraMoveMode.FlyThrough ? CameraMoveMode.Orbit : ModeOf(shape);
            var track = new CameraTrack { Mode = mode, Interpolation = interpolation };
            if (mode == CameraMoveMode.FlyThrough)
                track.Look = shape == CameraPathShape.FlyBy ? CameraLookMode.AtTarget : CameraLookMode.AlongPath;

            CameraState Orbit(double dist, double theta, double elevDeg)
            {
                double lo = relief ? CameraParamBinding.ReliefMinElevationDeg : -89.0;
                double hi = relief ? CameraParamBinding.ReliefMaxElevationDeg : 89.0;
                double e = Math.Clamp(elevDeg, lo, hi) * Math.PI / 180.0;
                var s = new CameraState(dist, theta, PhiFromElevation(e, relief));
                return relief ? s : s with { TargetX = target.X, TargetY = target.Y, TargetZ = target.Z };
            }

            CameraState At((double A, double B, double H) local)
            {
                var (ta, tb) = Plan(target, up);
                double th = Height(target, up);
                var p = FromPlan(ta + local.A, tb + local.B, th + local.H, up);
                var t = new CameraState(1, 0, Math.PI / 2) { TargetX = target.X, TargetY = target.Y, TargetZ = target.Z };
                return FromPosition(t, p, up);
            }

            var states = new List<CameraState>();
            switch (shape)
            {
                case CameraPathShape.SpiralUp:
                    for (int i = 0; i <= 8; i++) states.Add(Orbit(d, TwoPi * i / 8, -10 + 70.0 * i / 8));
                    break;
                case CameraPathShape.Figure8:
                    for (int i = 0; i <= 8; i++)
                    {
                        double u = TwoPi * i / 8;
                        states.Add(Orbit(d, 1.2 * Math.Sin(u), 35 * Math.Sin(2 * u) + (relief ? 45 : 0)));
                    }
                    break;
                case CameraPathShape.RiseAndFall:
                    for (int i = 0; i <= 4; i++) states.Add(Orbit(d, Math.PI * i / 4, (relief ? 15 : 0) + 60 * Math.Sin(Math.PI * i / 4)));
                    break;
                case CameraPathShape.StraightIn:
                    states.Add(Orbit(d, 0, 20));
                    states.Add(Orbit(near, 0, 20));
                    break;
                case CameraPathShape.SpiralIn:
                    for (int i = 0; i <= 6; i++) states.Add(Orbit(d * Math.Pow(near / d, i / 6.0), TwoPi * i / 6, 20));
                    break;
                case CameraPathShape.Swoop:
                    states.Add(Orbit(d, 0, 60));
                    states.Add(Orbit(Math.Sqrt(d * near), 0.6, 20));
                    states.Add(Orbit(near, 0.9, 8));
                    break;
                case CameraPathShape.FlyBy:
                    for (int i = 0; i <= 2; i++) states.Add(At((-2 * d + 2 * d * i, 0.6 * d, 0.3 * d)));
                    break;
                case CameraPathShape.Tunnel:
                    for (int i = 0; i <= 2; i++) states.Add(At((-2 * d + 2 * d * i, 0, 0.0)));
                    // A key exactly on the target has no direction: nudge the middle one.
                    states[1] = At((0.0, 0.02 * d, 0.0));
                    break;
                case CameraPathShape.Corkscrew:
                    for (int i = 0; i <= 8; i++)
                    {
                        double u = 2 * TwoPi * i / 8;
                        states.Add(At((-2 * d + 4 * d * i / 8, 0.5 * d * Math.Cos(u), 0.5 * d * Math.Sin(u))));
                    }
                    break;
                case CameraPathShape.Circle:
                default:
                    for (int i = 0; i <= 4; i++) states.Add(Orbit(d, TwoPi * i / 4, relief ? 35 : 20));
                    break;
            }

            // Relief 3D's fly shapes need a 3-D target: they fall back to a circle.
            if (relief && ModeOf(shape) != CameraMoveMode.Orbit && shape != CameraPathShape.StraightIn
                && shape != CameraPathShape.SpiralIn && shape != CameraPathShape.Swoop)
            {
                states.Clear();
                for (int i = 0; i <= 4; i++) states.Add(Orbit(d, TwoPi * i / 4, 35));
            }

            for (int i = 0; i < states.Count; i++) track.Add(new CameraKey(i, states[i]));
            Retime(track, CameraPathTiming.ConstantSpeed, duration > 0 ? duration : 5, relief ? CameraUpAxis.Y : up,
                CameraState.DefaultFovDegrees, relief);
            return track;
        }

        // ── Silhouette and pick ──────────────────────────────────────────────

        /// <summary>
        /// The object seen from above: a <paramref name="size"/> × <paramref name="size"/>
        /// mask over the square of half-width <paramref name="halfWidth"/> centred at
        /// (<paramref name="centreA"/>, <paramref name="centreB"/>) on the horizontal
        /// plane (row 0 = +B). A cell is set when a ray straight down from
        /// <paramref name="halfHeight"/> above the plane reaches the surface of
        /// <paramref name="estimator"/> (sphere tracing). Null when cancelled.
        /// </summary>
        public static bool[]? TopSilhouette(Func<double, double, double, double> estimator, CameraUpAxis up,
            double centreA, double centreB, double halfWidth, double halfHeight, int size, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(estimator);
            int n = Math.Clamp(size, 4, 512);
            double cell = 2 * halfWidth / n;
            double eps = Math.Max(1e-6, cell * 0.25);
            var mask = new bool[n * n];
            for (int row = 0; row < n; row++)
            {
                if (ct.IsCancellationRequested) return null;
                double b = centreB + halfWidth - (row + 0.5) * cell;
                for (int col = 0; col < n; col++)
                {
                    double a = centreA - halfWidth + (col + 0.5) * cell;
                    double h = halfHeight;
                    for (int step = 0; step < 256 && h > -halfHeight; step++)
                    {
                        var p = FromPlan(a, b, h, up);
                        double de = estimator(p.X, p.Y, p.Z);
                        if (double.IsNaN(de) || de < eps) { mask[row * n + col] = true; break; }
                        h -= Math.Max(de, eps);
                    }
                }
            }
            return mask;
        }

        /// <summary>
        /// The first surface point of <paramref name="estimator"/> under frame point
        /// <paramref name="at"/> (0..1, y down) of <paramref name="camera"/>: the
        /// pinhole ray of <see cref="CameraPathOverlay"/>, sphere-traced up to
        /// <paramref name="maxDistance"/>. Null when the ray misses.
        /// </summary>
        public static (double X, double Y, double Z)? Pick(in CameraPose camera, CameraUpAxis up, double nativeFovDegrees, double aspect,
            OverlayPoint at, Func<double, double, double, double> estimator, double maxDistance, int maxSteps = 512)
        {
            ArgumentNullException.ThrowIfNull(estimator);
            if (CameraPathOverlay.Ray(camera, up, nativeFovDegrees, aspect, at) is not { } dir) return null;
            var o = camera.Position;
            double dx = camera.Target.X - o.X, dy = camera.Target.Y - o.Y, dz = camera.Target.Z - o.Z;
            double scale = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double eps = Math.Max(1e-9, scale * 1e-4);
            double t = 0;
            for (int i = 0; i < maxSteps && t < maxDistance; i++)
            {
                var p = (X: o.X + dir.X * t, Y: o.Y + dir.Y * t, Z: o.Z + dir.Z * t);
                double de = estimator(p.X, p.Y, p.Z);
                if (double.IsNaN(de)) return null;
                if (de < eps) return p;
                t += de;
            }
            return null;
        }
    }
}
