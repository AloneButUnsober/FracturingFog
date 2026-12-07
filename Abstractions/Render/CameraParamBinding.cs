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
                [FractalType.Kifs]                 = ("KifsCameraDistance",      "KifsCameraTheta",      "KifsCameraPhi"),
                [FractalType.QuaternionJulia]      = ("QJuliaCameraDistance",    "QJuliaCameraTheta",    "QJuliaCameraPhi"),
                [FractalType.QuaternionMandelbrot] = ("QMandelCameraDistance",   "QMandelCameraTheta",   "QMandelCameraPhi"),
                [FractalType.Kleinian]             = ("KleinianCameraDistance",  "KleinianCameraTheta",  "KleinianCameraPhi"),
                [FractalType.MirrorSpheres]        = ("MirrorSpheresCameraDistance", "MirrorSpheresCameraTheta", "MirrorSpheresCameraPhi"),
                [FractalType.MathPlane3D]          = ("MathPlane3DCameraDistance", "MathPlane3DCameraTheta", "MathPlane3DCameraPhi"),   // #1713
                [FractalType.CosmicWeb]            = ("CosmicWebCameraDistance", "CosmicWebCameraTheta", "CosmicWebCameraPhi"),   // #2021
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
            => type is FractalType.MathPlane3D or FractalType.CosmicWeb ? CameraUpAxis.Z : CameraUpAxis.Y;

        /// <summary>#2077 — the field of view (degrees) <paramref name="type"/> uses
        /// when the pose asks for its own (CameraFovDegrees 0).</summary>
        public static double NativeFovDegrees(FractalType type, FractalParameters? parameters)
            => type switch
            {
                FractalType.MathPlane3D or FractalType.CosmicWeb => MathPlane3DCamera.VerticalFovDegrees,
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
        /// <item>a Relief 3D raymarch drives its oblique camera from the orbit triple
        /// (its full pose is #2077 slice 2).</item>
        /// </list>
        /// </summary>
        public static void ApplyTrack(FractalParameters parameters, FractalType type, CameraTrack track, double time, double viewZoom = 1.0)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            ArgumentNullException.ThrowIfNull(track);
            if (IsReliefCamera(parameters)) { ApplyRelief(parameters, track.Evaluate(time)); return; }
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
            => type is FractalType.MathPlane3D or FractalType.CosmicWeb ? System.Math.Max(1e-9, zoom) : System.Math.Max(0.05, zoom);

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

        /// <summary>Read the Relief 3D camera as an orbit pose.</summary>
        public static CameraState ReadRelief(FractalParameters parameters)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            double zoom = parameters.Relief2DCameraZoom > 0 ? parameters.Relief2DCameraZoom : 1.0;
            return new CameraState(
                1.0 / zoom,
                parameters.Relief2DCameraAzimuthDeg * (System.Math.PI / 180.0),
                parameters.Relief2DCameraElevationDeg * (System.Math.PI / 180.0));
        }

        private static ArgumentOutOfRangeException NotSupported(FractalType type)
            => new(nameof(type), type, "FractalType has no orbit camera (not a 3D raymarch type).");
    }
}
