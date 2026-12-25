// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Render/CameraParamBinding.cs
//
// Scene Engine Roadmap — Phase S3: bind a CameraState onto the per-type camera
// fields the raymarchers actually read.
//
// Each of the 8 distance-estimation raymarchers owns its own camera triple on
// FractalParameters (MandelboxCamera*, KifsCamera*, QJuliaCamera*, QMandelCamera*,
// KleinianCamera*, BicomplexCamera*, BulbCamera* = Mandelbulb, UserBulbCamera*).
// This is the seam between the type-agnostic CameraTrack and those concrete
// fields. It is data-driven off a single FractalType -> (distance, theta, phi)
// property-name map so the round-trip test can assert every claimed field
// exists on FractalParameters and is a read/write double — i.e. every field a
// CameraKey claims is a field a raymarcher consumes.

using System;
using System.Collections.Generic;
using System.Reflection;

using FracturingFog.Models;

namespace FracturingFog.Render
{
    /// <summary>Maps a <see cref="CameraState"/> onto the per-<see cref="FractalType"/>
    /// camera fields on <see cref="FractalParameters"/>, and back. Only the 8
    /// 3D raymarch types are supported (see <see cref="SupportedTypes"/>);
    /// everything else has no orbit camera.</summary>
    public static class CameraParamBinding
    {
        /// <summary>The authoritative FractalType → camera property-name triple.
        /// The one place the per-type wiring is declared; the round-trip test
        /// validates it against <see cref="FractalParameters"/>.</summary>
        private static readonly IReadOnlyDictionary<FractalType, (string Distance, string Theta, string Phi)> Names =
            new Dictionary<FractalType, (string, string, string)>
            {
                [FractalType.Mandelbulb]           = ("BulbCameraDistance",      "BulbCameraTheta",      "BulbCameraPhi"),
                [FractalType.Mandelbox]            = ("MandelboxCameraDistance", "MandelboxCameraTheta", "MandelboxCameraPhi"),
                [FractalType.AmazingOctahedron]    = ("AmazingOctaCameraDistance", "AmazingOctaCameraTheta", "AmazingOctaCameraPhi"),   // #2229
                [FractalType.Kifs]                 = ("KifsCameraDistance",      "KifsCameraTheta",      "KifsCameraPhi"),
                [FractalType.QuaternionJulia]      = ("QJuliaCameraDistance",    "QJuliaCameraTheta",    "QJuliaCameraPhi"),
                [FractalType.QuaternionMandelbrot] = ("QMandelCameraDistance",   "QMandelCameraTheta",   "QMandelCameraPhi"),
                [FractalType.Kleinian]             = ("KleinianCameraDistance",  "KleinianCameraTheta",  "KleinianCameraPhi"),
                [FractalType.MirrorSpheres]        = ("MirrorSpheresCameraDistance", "MirrorSpheresCameraTheta", "MirrorSpheresCameraPhi"),
                [FractalType.MathPlane3D]          = ("MathPlane3DCameraDistance", "MathPlane3DCameraTheta", "MathPlane3DCameraPhi"),   // #1713
                [FractalType.CosmicWeb]            = ("CosmicWebCameraDistance", "CosmicWebCameraTheta", "CosmicWebCameraPhi"),   // #2021
                [FractalType.UserSystemVolume]     = ("UserSysVolumeCameraDistance", "UserSysVolumeCameraTheta", "UserSysVolumeCameraPhi"),   // #2167
                [FractalType.BicomplexMandelbrot]  = ("BicomplexCameraDistance", "BicomplexCameraTheta", "BicomplexCameraPhi"),
                [FractalType.Coquaternion]         = ("CoquaternionCameraDistance", "CoquaternionCameraTheta", "CoquaternionCameraPhi"),
                [FractalType.Julibrot]      = ("DualOrbitVolumeCameraDistance", "DualOrbitVolumeCameraTheta", "DualOrbitVolumeCameraPhi"),
                [FractalType.UserBulb]             = ("UserBulbCameraDistance",  "UserBulbCameraTheta",  "UserBulbCameraPhi"),
            };

        // Cached PropertyInfo resolved once from Names. A wrong / renamed
        // property surfaces as a null entry, which Apply/Read turn into a clear
        // exception and the round-trip test flags — static init never throws.
        private sealed record Accessor(PropertyInfo? Distance, PropertyInfo? Theta, PropertyInfo? Phi);

        private static readonly IReadOnlyDictionary<FractalType, Accessor> Props = BuildAccessors();

        private static Dictionary<FractalType, Accessor> BuildAccessors()
        {
            var t = typeof(FractalParameters);
            var map = new Dictionary<FractalType, Accessor>(Names.Count);
            foreach (var (type, n) in Names)
            {
                map[type] = new Accessor(
                    t.GetProperty(n.Distance, BindingFlags.Public | BindingFlags.Instance),
                    t.GetProperty(n.Theta,    BindingFlags.Public | BindingFlags.Instance),
                    t.GetProperty(n.Phi,      BindingFlags.Public | BindingFlags.Instance));
            }
            return map;
        }

        /// <summary>The fractal types that carry an orbit camera — exactly the
        /// 3D distance-estimation raymarchers.</summary>
        public static IReadOnlyCollection<FractalType> SupportedTypes => (IReadOnlyCollection<FractalType>)Names.Keys;

        /// <summary>True when <paramref name="type"/> has an orbit camera a
        /// <see cref="CameraTrack"/> can drive.</summary>
        public static bool Supports(FractalType type) => Names.ContainsKey(type);

        /// <summary>The (distance, theta, phi) property names for a supported
        /// type. Used by the round-trip test and by consumers building captured
        /// setters.</summary>
        public static (string Distance, string Theta, string Phi) ParamNames(FractalType type)
            => Names.TryGetValue(type, out var n)
                ? n
                : throw NotSupported(type);

        /// <summary>Write <paramref name="state"/> onto the camera fields for
        /// <paramref name="type"/>.</summary>
        public static void Apply(FractalParameters parameters, FractalType type, in CameraState state)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            var a = Resolve(type);
            a.Distance!.SetValue(parameters, state.Distance);
            a.Theta!.SetValue(parameters, state.Theta);
            a.Phi!.SetValue(parameters, state.Phi);
        }

        /// <summary>Read the current camera pose off <paramref name="parameters"/>
        /// for <paramref name="type"/>. Inverse of <see cref="Apply"/>.</summary>
        public static CameraState Read(FractalParameters parameters, FractalType type)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            var a = Resolve(type);
            return new CameraState(
                (double)a.Distance!.GetValue(parameters)!,
                (double)a.Theta!.GetValue(parameters)!,
                (double)a.Phi!.GetValue(parameters)!);
        }

        private static Accessor Resolve(FractalType type)
        {
            if (!Props.TryGetValue(type, out var a))
                throw NotSupported(type);
            if (a.Distance is null || a.Theta is null || a.Phi is null)
                throw new InvalidOperationException(
                    $"CameraParamBinding: a camera property for {type} is missing on FractalParameters " +
                    "(the name map is out of sync). Run the round-trip test.");
            return a;
        }

        // ── #2077 — full pose (target, roll, field of view) ───────────────────
        // The orbit triple above is per type; the rest of the pose lives in shared
        // fields (FractalParameters.CameraTarget* / CameraRoll / CameraFovDegrees),
        // except Math Plane 3D, whose own target fields already are its orbit target.

        /// <summary>#2077 — the world up axis of <paramref name="type"/>'s orbit camera.</summary>
        public static CameraUpAxis UpAxisOf(FractalType type)
            => type is FractalType.MathPlane3D or FractalType.CosmicWeb or FractalType.UserSystemVolume ? CameraUpAxis.Z : CameraUpAxis.Y;

        /// <summary>#2077 — the field of view (degrees) <paramref name="type"/> uses
        /// when the pose asks for its own (CameraFovDegrees 0).</summary>
        public static double NativeFovDegrees(FractalType type, FractalParameters? parameters)
            => type switch
            {
                FractalType.MathPlane3D or FractalType.CosmicWeb or FractalType.UserSystemVolume => MathPlane3DCamera.VerticalFovDegrees,
                FractalType.UserBulb => parameters?.UserBulbFovDegrees ?? CameraState.DefaultFovDegrees,
                _ => CameraState.DefaultFovDegrees,
            };

        /// <summary>#2077 — write the whole pose (orbit triple, target, roll, field
        /// of view) for <paramref name="type"/>.</summary>
        public static void ApplyPose(FractalParameters parameters, FractalType type, in CameraState state)
        {
            Apply(parameters, type, state);
            if (type == FractalType.MathPlane3D)
                (parameters.MathPlane3DTargetX, parameters.MathPlane3DTargetY, parameters.MathPlane3DTargetZ)
                    = (state.TargetX, state.TargetY, state.TargetZ);
            else
                (parameters.CameraTargetX, parameters.CameraTargetY, parameters.CameraTargetZ)
                    = (state.TargetX, state.TargetY, state.TargetZ);
            parameters.CameraRoll = state.Roll;
            parameters.CameraFovDegrees = state.Fov;
        }

        /// <summary>#2077 — the whole pose for <paramref name="type"/>. Inverse of
        /// <see cref="ApplyPose"/>.</summary>
        public static CameraState ReadPose(FractalParameters parameters, FractalType type)
        {
            var s = Read(parameters, type);
            var (tx, ty, tz) = type == FractalType.MathPlane3D
                ? (parameters.MathPlane3DTargetX, parameters.MathPlane3DTargetY, parameters.MathPlane3DTargetZ)
                : (parameters.CameraTargetX, parameters.CameraTargetY, parameters.CameraTargetZ);
            return s with { TargetX = tx, TargetY = ty, TargetZ = tz, Roll = parameters.CameraRoll, Fov = parameters.CameraFovDegrees };
        }

        /// <summary>
        /// #2077 — play <paramref name="track"/> at <paramref name="time"/> onto
        /// <paramref name="parameters"/>. One entry point for live playback and the
        /// offline scene / batch renderers, so both agree:
        /// <list type="bullet">
        /// <item>a track whose keys are plain orbits (no target, roll or field of
        /// view, mode Orbit) writes only the orbit triple, exactly as before #2077 —
        /// a region's own target and lens are kept;</item>
        /// <item>a pose track writes the full pose; Dive and Fly-through also turn on
        /// distance-aware detail (<see cref="FractalParameters.CameraAdaptiveDetail"/>)
        /// and undo the view's zoom dolly (<paramref name="viewZoom"/>), so the
        /// camera sits exactly where the keys put it;</item>
        /// <item>a Relief 3D raymarch drives its oblique camera: a plain orbit track
        /// writes the orbit triple as before; a pose track (#2187) adds the orbit
        /// centre, roll and field of view, dives in log space and flies through the
        /// relief's world (see <see cref="ApplyReliefTrack"/>).</item>
        /// </list>
        /// </summary>
        public static void ApplyTrack(FractalParameters parameters, FractalType type, CameraTrack track, double time, double viewZoom = 1.0)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            ArgumentNullException.ThrowIfNull(track);
            if (IsReliefCamera(parameters)) { ApplyReliefTrack(parameters, track, time); return; }
            var state = track.Evaluate(time, UpAxisOf(type), NativeFovDegrees(type, parameters));
            if (!track.UsesPose) { Apply(parameters, type, state); return; }
            bool free = track.Mode != CameraMoveMode.Orbit;
            if (free && double.IsFinite(viewZoom) && viewZoom > 0)
                state = state with { Distance = state.Distance * ZoomDivisor(type, viewZoom) };
            ApplyPose(parameters, type, state);
            if (free) parameters.CameraAdaptiveDetail = true;
        }

        /// <summary>#2077 — the camera-to-target distance the renderer ends up using
        /// for a key <paramref name="distance"/> played by <paramref name="track"/>
        /// at view <paramref name="viewZoom"/>: a dive / fly-through key's own
        /// distance (<see cref="ApplyTrack"/> undoes the zoom), an orbit key's
        /// distance over the zoom (the renderers dolly by distance / zoom).
        /// Ignores the type's "stay outside the set" floor on origin orbits.</summary>
        public static double RendererDistance(FractalType type, CameraTrack track, double distance, double viewZoom)
        {
            ArgumentNullException.ThrowIfNull(track);
            if (track.Mode != CameraMoveMode.Orbit || !double.IsFinite(viewZoom) || viewZoom <= 0) return distance;
            return distance / ZoomDivisor(type, viewZoom);
        }

        /// <summary>#2078 — the divisor each renderer applies to its orbit distance at view
        /// <paramref name="zoom"/> (the camera sits at Distance / divisor from its target).</summary>
        public static double ViewZoomDivisor(FractalType type, double zoom)
            => ZoomDivisor(type, double.IsFinite(zoom) && zoom > 0 ? zoom : 1.0);

        // The divisor each renderer applies to the orbit distance (Distance / Zoom).
        private static double ZoomDivisor(FractalType type, double zoom)
            => type is FractalType.MathPlane3D or FractalType.CosmicWeb or FractalType.UserSystemVolume ? System.Math.Max(1e-9, zoom) : System.Math.Max(0.05, zoom);

        // ── #1049 — Relief 3D oblique camera ──────────────────────────────────
        // A Relief 3D region renders a 2D fractal type as an oblique raymarched
        // heightfield, so its camera is not keyed by FractalType: it is whichever
        // params have the relief raymarch on. The orbit triple maps onto the
        // relief camera as θ (radians) ↔ azimuth (degrees, wrapped to ±180),
        // φ (radians) ↔ elevation above the ground (degrees, 5–89, the panel's
        // range) and distance ↔ 1 / frame-fill zoom (zoom 0.2–5), so "further"
        // means the same thing for every camera a scene drives.

        /// <summary>Relief elevation limits (degrees) — the Relief 3D panel's range.</summary>
        public const double ReliefMinElevationDeg = 5.0, ReliefMaxElevationDeg = 89.0;
        /// <summary>Relief frame-fill zoom limits — the Relief 3D panel's range.</summary>
        public const double ReliefMinZoom = 0.2, ReliefMaxZoom = 5.0;

        /// <summary>True when <paramref name="parameters"/> render a Relief 3D
        /// raymarch, whose oblique camera a track can drive.</summary>
        public static bool IsReliefCamera(FractalParameters? parameters)
            => parameters is { Relief2DEnabled: true, Relief2DRaymarch: true };

        /// <summary>True when a camera track can drive these params: a Relief 3D
        /// raymarch, or one of the 3D orbit-camera types.</summary>
        public static bool Supports(FractalType type, FractalParameters? parameters)
            => IsReliefCamera(parameters) || Supports(type);

        /// <summary>Write <paramref name="state"/> onto whichever camera these params
        /// use — the relief camera when the relief raymarch is on, else the
        /// <paramref name="type"/> orbit camera.</summary>
        public static void ApplyFor(FractalParameters parameters, FractalType type, in CameraState state)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            if (IsReliefCamera(parameters)) ApplyRelief(parameters, state);
            else Apply(parameters, type, state);
        }

        /// <summary>Read the camera these params use: the Relief 3D orbit, or the
        /// type's whole pose (#2077 — orbit, target, roll, field of view; see
        /// <see cref="ReadPose"/>). <see cref="ApplyFor"/> writes the orbit only;
        /// <see cref="ApplyPose"/> / <see cref="ApplyTrack"/> write the rest.</summary>
        public static CameraState ReadFor(FractalParameters parameters, FractalType type)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            return IsReliefCamera(parameters) ? ReadRelief(parameters) : ReadPose(parameters, type);   // #2077 — the whole pose
        }

        /// <summary>Write an orbit pose onto the Relief 3D camera (clamped to the
        /// panel's ranges; azimuth wrapped to (−180, 180]).</summary>
        public static void ApplyRelief(FractalParameters parameters, in CameraState state)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            double az = state.Theta * (180.0 / System.Math.PI);
            az -= 360.0 * System.Math.Ceiling((az - 180.0) / 360.0);
            double el = System.Math.Clamp(state.Phi * (180.0 / System.Math.PI), ReliefMinElevationDeg, ReliefMaxElevationDeg);
            double dist = state.Distance > 0 ? state.Distance : 1.0;
            parameters.Relief2DCameraAzimuthDeg = az;
            parameters.Relief2DCameraElevationDeg = el;
            parameters.Relief2DCameraZoom = System.Math.Clamp(1.0 / dist, ReliefMinZoom, ReliefMaxZoom);
        }

        /// <summary>Read the Relief 3D camera as a pose: the orbit triple plus (#2187)
        /// the orbit centre (<see cref="CameraState.TargetX"/> / Y / Z = world x,
        /// height, depth), roll, and the field of view when it is not the panel's
        /// default (0 = the camera's own).</summary>
        public static CameraState ReadRelief(FractalParameters parameters)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            double zoom = parameters.Relief2DCameraZoom > 0 ? parameters.Relief2DCameraZoom : 1.0;
            return new CameraState(
                1.0 / zoom,
                parameters.Relief2DCameraAzimuthDeg * (System.Math.PI / 180.0),
                parameters.Relief2DCameraElevationDeg * (System.Math.PI / 180.0))
            {
                TargetX = parameters.Relief2DCameraTargetX,
                TargetY = parameters.Relief2DCameraTargetY,
                TargetZ = parameters.Relief2DCameraTargetZ,
                Roll = parameters.Relief2DCameraRoll,
                Fov = parameters.Relief2DCameraFovDeg == ReliefDefaultFovDeg ? 0.0 : parameters.Relief2DCameraFovDeg,
            };
        }

        // ── #2187 (#2077 slice 2) — the Relief 3D camera's full pose ──────────

        /// <summary>The Relief 3D camera's default field of view (degrees).</summary>
        public const double ReliefDefaultFovDeg = 50.0;
        /// <summary>Relief field-of-view limits (degrees) — the renderer's clamp.</summary>
        public const double ReliefMinFovDeg = 15.0, ReliefMaxFovDeg = 100.0;
        /// <summary>The largest frame-fill zoom a pose track may reach (a dive's end);
        /// matches the renderer's <c>HeightfieldRaymarch2D.MaxPoseZoom</c>.</summary>
        public const double ReliefMaxPoseZoom = 10000.0;

        /// <summary>Write a full pose onto the Relief 3D camera: the orbit triple (zoom
        /// up to <see cref="ReliefMaxPoseZoom"/>, so a dive can close in), the orbit
        /// centre, the roll, and the field of view when the pose sets one (0 keeps the
        /// camera's own).</summary>
        public static void ApplyReliefPose(FractalParameters parameters, in CameraState state)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            ApplyRelief(parameters, state);
            double dist = state.Distance > 0 ? state.Distance : 1.0;
            parameters.Relief2DCameraZoom = System.Math.Clamp(1.0 / dist, ReliefMinZoom, ReliefMaxPoseZoom);
            parameters.Relief2DCameraTargetX = Finite(state.TargetX);
            parameters.Relief2DCameraTargetY = Finite(state.TargetY);
            parameters.Relief2DCameraTargetZ = Finite(state.TargetZ);
            parameters.Relief2DCameraRoll = Finite(state.Roll);
            if (state.Fov > 0 && double.IsFinite(state.Fov))
                parameters.Relief2DCameraFovDeg = System.Math.Clamp(state.Fov, ReliefMinFovDeg, ReliefMaxFovDeg);

            static double Finite(double v) => double.IsFinite(v) ? v : 0.0;
        }

        /// <summary>
        /// #2187 — play <paramref name="track"/> on the Relief 3D camera.
        /// <list type="bullet">
        /// <item>A plain orbit track writes the orbit triple only (as before #2187).</item>
        /// <item>A pose track in Orbit or Dive mode blends the relief pose directly
        /// (Dive: the distance, 1 / zoom, in log space — a constant zoom rate) and
        /// writes it with <see cref="ApplyReliefPose"/>.</item>
        /// <item>Fly-through blends camera positions in the relief's world: each key
        /// becomes a position around its orbit centre at its world radius (the
        /// renderer's framing distance at a 16:9 window, the elevation's
        /// foreshortening and the field of view included), the path is evaluated
        /// there, and the result is turned back into a relief pose.</item>
        /// <item>Dive and Fly-through turn on distance-aware detail.</item>
        /// </list>
        /// </summary>
        public static void ApplyReliefTrack(FractalParameters parameters, CameraTrack track, double time)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            ArgumentNullException.ThrowIfNull(track);
            if (!track.UsesPose) { ApplyRelief(parameters, track.Evaluate(time)); return; }
            double native = parameters.Relief2DCameraFovDeg > 0 ? parameters.Relief2DCameraFovDeg : ReliefDefaultFovDeg;
            ApplyReliefPose(parameters, EvaluateRelief(track, time, native));
            if (track.Mode != CameraMoveMode.Orbit) parameters.CameraAdaptiveDetail = true;
        }

        /// <summary>#2187 — the relief pose <paramref name="track"/> plays at
        /// <paramref name="time"/> (see <see cref="ApplyReliefTrack"/>);
        /// <paramref name="nativeFovDeg"/> stands in for keys with field of view 0.</summary>
        public static CameraState EvaluateRelief(CameraTrack track, double time, double nativeFovDeg = ReliefDefaultFovDeg)
        {
            ArgumentNullException.ThrowIfNull(track);
            if (track.Mode != CameraMoveMode.FlyThrough || track.Keys.Count < 2)
                return track.Evaluate(time, CameraUpAxis.Y, nativeFovDeg);
            var world = new CameraTrack { Interpolation = track.Interpolation, Mode = track.Mode, Look = track.Look };
            foreach (var k in track.Keys)
                world.Keys.Add(new CameraKey { Time = k.Time, Ease = k.Ease, State = ReliefToWorld(k.State, nativeFovDeg) });
            return ReliefFromWorld(world.Evaluate(time, CameraUpAxis.Y, nativeFovDeg), nativeFovDeg);
        }

        // The relief renderer frames at extent · foreshorten(el) / (tan(fov / 2) · zoom),
        // extent = ½·√(a² + 1) on the window aspect a (capped at 2.2); a track knows no
        // window, so the world radius uses 16:9.
        private static readonly double ReliefNominalExtent = 0.5 * System.Math.Sqrt((16.0 / 9.0) * (16.0 / 9.0) + 1.0);

        private static double ReliefWorldScale(double elevation, double fovDeg)
        {
            double fore = System.Math.Clamp(System.Math.Sin(elevation), 0.3, 1.0);
            double fov = System.Math.Clamp(fovDeg, ReliefMinFovDeg, ReliefMaxFovDeg) * (System.Math.PI / 180.0);
            return ReliefNominalExtent * fore / System.Math.Tan(fov * 0.5);
        }

        /// <summary>#2187 — a relief pose (distance 1 / zoom, θ = azimuth, φ = elevation)
        /// as a y-up world pose for <see cref="CameraGeometry"/>: the world radius, the
        /// polar angle π/2 − elevation and the azimuth measured as the geometry measures
        /// it (π/2 − azimuth). The orbit centre is already in world units.</summary>
        public static CameraState ReliefToWorld(in CameraState relief, double nativeFovDeg)
        {
            double el = System.Math.Clamp(relief.Phi, ReliefMinElevationDeg * System.Math.PI / 180.0, ReliefMaxElevationDeg * System.Math.PI / 180.0);
            double fov = relief.Fov > 0 ? relief.Fov : nativeFovDeg;
            double d = (relief.Distance > 0 ? relief.Distance : 1.0) * ReliefWorldScale(el, fov);
            return relief with { Distance = d, Theta = System.Math.PI / 2 - relief.Theta, Phi = System.Math.PI / 2 - el };
        }

        /// <summary>#2187 — inverse of <see cref="ReliefToWorld"/>.</summary>
        public static CameraState ReliefFromWorld(in CameraState world, double nativeFovDeg)
        {
            double el = System.Math.PI / 2 - world.Phi;
            double fov = world.Fov > 0 ? world.Fov : nativeFovDeg;
            double d = world.Distance / ReliefWorldScale(el, fov);
            return world with { Distance = d, Theta = System.Math.PI / 2 - world.Theta, Phi = el };
        }

        private static ArgumentOutOfRangeException NotSupported(FractalType type)
            => new(nameof(type), type, "FractalType has no orbit camera (not a 3D raymarch type).");
    }
}
