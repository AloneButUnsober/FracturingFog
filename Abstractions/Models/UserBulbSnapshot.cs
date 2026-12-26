// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Models/UserBulbSnapshot.cs
//
// Versioned export envelope for a UserBulb equation. Wraps a UserBulbEntry
// (Name/Source/Promoted/Chain) plus the runtime knobs that materially affect
// what the equation renders — axis mode, Julia params, camera, lights,
// colour driver, render budget, view, animation, named params.
//
// Used by UserBulbStore.ExportSnapshot / ImportSnapshot to write/read .fbulb
// files. Every knob is nullable so a snapshot that omits a field leaves the
// corresponding FractalParameters slot untouched on import — keeps the format
// forward-compatible (older readers ignore unknown fields, newer fields
// applied opportunistically by newer readers).
//
// Legacy fallback: ImportSnapshot detects a bare UserBulbEntry JSON (no
// Version field) and constructs a snapshot with only Entry populated, so
// pre-Wave-4.13 .fbulb files round-trip without breaking.

using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace FracturingFog.Models
{
    public sealed class UserBulbSnapshot
    {
        public const int CurrentVersion = 1;

        public int Version { get; set; } = CurrentVersion;

        public UserBulbEntry Entry { get; set; } = new();

        // ── Axis / compiler ────────────────────────────────────────────
        public UserBulbAxisModeKind? AxisMode { get; set; }
        public UserBulbCompilerKind? Compiler { get; set; }
        public UserBulbDEModeKind? DEMode { get; set; }
        public UserBulbBackendKind? Backend { get; set; }
        public double? QuatSliceW { get; set; }

        // ── Julia ──────────────────────────────────────────────────────
        public bool? JuliaMode { get; set; }
        public double? JuliaCX { get; set; }
        public double? JuliaCY { get; set; }
        public double? JuliaCZ { get; set; }
        public double? JuliaCW { get; set; }

        // ── Camera + lights ────────────────────────────────────────────
        public double? CameraDistance { get; set; }
        public double? CameraTheta { get; set; }
        public double? CameraPhi { get; set; }
        // #2230 — the rest of the view (FractalParameters.Camera*), written when it is not the
        // plain orbit around the origin: an imported Fragmentarium camera needs all of it.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double[]? CameraTarget { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? CameraRoll { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? CameraFov { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? AdaptiveDetailDistance { get; set; }
        public double? LightTheta { get; set; }
        public double? LightPhi { get; set; }
        public double? Light1Intensity { get; set; }
        public double? Light2Intensity { get; set; }
        public double? Light3Intensity { get; set; }
        public int? AOSamples { get; set; }
        public double? FogDensity { get; set; }

        // ── Colour driver ──────────────────────────────────────────────
        public BulbColorDriver? ColorDriver { get; set; }
        public double? OrbitTrapX { get; set; }
        public double? OrbitTrapY { get; set; }
        public double? OrbitTrapZ { get; set; }
        public int? IterComponentAxis { get; set; }

        // ── Render budget ──────────────────────────────────────────────
        public int? Iterations { get; set; }
        public int? MaxSteps { get; set; }
        public double? Epsilon { get; set; }
        public double? Bailout { get; set; }
        public double? JacobianH { get; set; }
        public double? CullRadius { get; set; }
        public double? KifsScale { get; set; }
        // #280 — NonEscaping DE (only consulted when DEMode == NonEscaping).
        public double? NonEscDEMultiplier { get; set; }
        public int? NonEscStabilityAxis { get; set; }
        public double? NonEscStabilityLimit { get; set; }
        // #281 — optional user-authored NonEscaping dr body (Sandbox DSL).
        public string? DeBody { get; set; }
        // #2228 — optional distance body (null = 1/dr) and |z| bailout (0 = off).
        public string? DistanceBody { get; set; }
        public double? NonEscBailout { get; set; }
        // #2231 — the distance is taken after the last step, not as the smallest of all.
        public bool? NonEscDistanceAtEnd { get; set; }

        // ── View ───────────────────────────────────────────────────────
        public double? FovDegrees { get; set; }
        public bool? ClipPlaneEnabled { get; set; }
        public int? SuperSample { get; set; }

        // ── Animation ──────────────────────────────────────────────────
        public double? Time { get; set; }
        public double? AnimSpeed { get; set; }
        public double? AnimLoopSeconds { get; set; }

        // Mesh-export knobs (#112) — export-only grid resolution + object-space
        // half-extent. Persisted so a saved bulb reopens with the export detail
        // the user dialled in, not the defaults.
        public int? ExportGridN { get; set; }
        public double? ExportRange { get; set; }
        // Marching-cubes iso level. Lower crispens (keeps filaments); higher
        // fuses gaps. ExportIsoAbsolute switches it from a cell-size fraction
        // (iso = step·this) to an absolute object-space distance.
        public double? ExportIsoScale { get; set; }
        public bool? ExportIsoAbsolute { get; set; }
        // Box-average s×s×s DE stencil per grid corner (1 = single sample) to
        // antialias sub-cell filaments.
        public int? ExportSuperSamples { get; set; }
        // Crease angle (deg); faces differing by more keep a hard edge. 180 =
        // smooth everything.
        public double? ExportCreaseDegrees { get; set; }
        // Seal the mesh where the solid crosses a sample-cube face (#422). Default
        // on → a watertight, print-ready solid even when the fractal exits the box.
        public bool? ExportCapBoundary { get; set; }
        // Isosurface mesher: Marching Cubes (smooth) or Dual contouring (sharp
        // creases). Null → default (Marching Cubes).
        public MeshingMode? ExportMeshingMode { get; set; }
        // Run the export-time manifold repair (drop degenerate/duplicate faces + fix
        // winding). Null → default (off).
        public bool? ExportRepair { get; set; }
        // #274 — loose pieces with fewer triangles are left out (null / 0 = keep all), or all but
        // the largest.
        public int? ExportMinPieceTriangles { get; set; }
        public bool? ExportLargestPieceOnly { get; set; }
        // #275 — write the bulb's colours into the mesh (null = on).
        public bool? ExportColour { get; set; }

        // ── Named params (UserBulbParam.Value / Min / Max) ─────────────
        public List<UserBulbParam>? Params { get; set; }

        private static readonly FractalParameters Defaults = new();   // read only

        /// <summary>#2230 — take the look-at point, roll, own field of view and adaptive detail of
        /// <paramref name="p"/>, each only when it is off its default.</summary>
        public void TakeCameraPose(FractalParameters p)
        {
            CameraTarget = p.CameraTargetX != 0 || p.CameraTargetY != 0 || p.CameraTargetZ != 0
                ? new[] { p.CameraTargetX, p.CameraTargetY, p.CameraTargetZ } : null;
            CameraRoll = p.CameraRoll != 0 ? p.CameraRoll : null;
            CameraFov = p.CameraFovDegrees != 0 ? p.CameraFovDegrees : null;
            AdaptiveDetailDistance = p.CameraAdaptiveDetail ? p.CameraDetailDistance : null;
        }

        /// <summary>
        /// Apply the render fields this snapshot carries to <paramref name="p"/> (the
        /// <see cref="FractalParameters"/> side; the editor's own animation / export knobs are
        /// the caller's). The compiler is always pinned to Sandbox (#27 Phase 3).
        /// <para>#2316 — with <paramref name="resetMissing"/> (loading a saved bulb), a field the
        /// snapshot does not carry goes back to its default instead of keeping the previous
        /// bulb's value. Built-ins carry only what they need, so before this a bulb picked after
        /// the KIFS preset kept its KIFS scale (the scalar KIFS estimator then marched every bulb
        /// as banded balls), after a Quat bulb kept Algebra = Quat, and kept the previous DE
        /// mode, iterations, cull radius and parameters. Two fields are not reset: the lights
        /// (Lighting &amp; FX's Light 1–3, shared with the rest of the app since #2307) and the
        /// CPU / GPU backend (a device choice, not part of the bulb's look). Without it (a .fbulb
        /// import), a missing field leaves the current value, as the file format promises.</para>
        /// </summary>
        public void ApplyRenderFieldsTo(FractalParameters p, bool resetMissing)
        {
            var d = resetMissing ? Defaults : p;
            p.UserBulbAxisMode = AxisMode ?? d.UserBulbAxisMode;
            p.UserBulbCompiler = UserBulbCompilerKind.Sandbox;
            p.UserBulbDEMode = DEMode ?? d.UserBulbDEMode;
            if (Backend is { } backend) p.UserBulbBackend = backend;
            p.UserBulbQuatSliceW = QuatSliceW ?? d.UserBulbQuatSliceW;
            p.UserBulbJuliaMode = JuliaMode ?? d.UserBulbJuliaMode;
            p.UserBulbJuliaCX = JuliaCX ?? d.UserBulbJuliaCX;
            p.UserBulbJuliaCY = JuliaCY ?? d.UserBulbJuliaCY;
            p.UserBulbJuliaCZ = JuliaCZ ?? d.UserBulbJuliaCZ;
            p.UserBulbJuliaCW = JuliaCW ?? d.UserBulbJuliaCW;
            p.UserBulbCameraDistance = CameraDistance ?? d.UserBulbCameraDistance;
            p.UserBulbCameraTheta = CameraTheta ?? d.UserBulbCameraTheta;
            p.UserBulbCameraPhi = CameraPhi ?? d.UserBulbCameraPhi;
            if (CameraTarget is { Length: 3 } at) (p.CameraTargetX, p.CameraTargetY, p.CameraTargetZ) = (at[0], at[1], at[2]);
            else (p.CameraTargetX, p.CameraTargetY, p.CameraTargetZ) = (d.CameraTargetX, d.CameraTargetY, d.CameraTargetZ);
            p.CameraRoll = CameraRoll ?? d.CameraRoll;
            p.CameraFovDegrees = CameraFov ?? d.CameraFovDegrees;
            p.CameraAdaptiveDetail = AdaptiveDetailDistance.HasValue || d.CameraAdaptiveDetail;
            p.CameraDetailDistance = AdaptiveDetailDistance ?? d.CameraDetailDistance;
            if (LightTheta is { } lt) p.UserBulbLightTheta = lt;
            if (LightPhi is { } lp) p.UserBulbLightPhi = lp;
            if (Light1Intensity is { } l1) p.UserBulbLight1Intensity = l1;
            if (Light2Intensity is { } l2) p.UserBulbLight2Intensity = l2;
            if (Light3Intensity is { } l3) p.UserBulbLight3Intensity = l3;
            p.UserBulbAOSamples = AOSamples ?? d.UserBulbAOSamples;
            p.UserBulbFogDensity = FogDensity ?? d.UserBulbFogDensity;
            p.UserBulbColorDriver = ColorDriver ?? d.UserBulbColorDriver;
            p.UserBulbOrbitTrapX = OrbitTrapX ?? d.UserBulbOrbitTrapX;
            p.UserBulbOrbitTrapY = OrbitTrapY ?? d.UserBulbOrbitTrapY;
            p.UserBulbOrbitTrapZ = OrbitTrapZ ?? d.UserBulbOrbitTrapZ;
            p.UserBulbIterComponentAxis = IterComponentAxis ?? d.UserBulbIterComponentAxis;
            p.UserBulbIterations = Iterations ?? d.UserBulbIterations;
            p.UserBulbMaxSteps = MaxSteps ?? d.UserBulbMaxSteps;
            p.UserBulbEpsilon = Epsilon ?? d.UserBulbEpsilon;
            p.UserBulbBailout = Bailout ?? d.UserBulbBailout;
            p.UserBulbJacobianH = JacobianH ?? d.UserBulbJacobianH;
            p.UserBulbCullRadius = CullRadius ?? d.UserBulbCullRadius;
            p.UserBulbKifsScale = KifsScale ?? d.UserBulbKifsScale;
            p.UserBulbNonEscDEMultiplier = NonEscDEMultiplier ?? d.UserBulbNonEscDEMultiplier;
            p.UserBulbNonEscStabilityAxis = NonEscStabilityAxis ?? d.UserBulbNonEscStabilityAxis;
            p.UserBulbNonEscStabilityLimit = NonEscStabilityLimit ?? d.UserBulbNonEscStabilityLimit;
            p.UserBulbNonEscBailout = NonEscBailout ?? d.UserBulbNonEscBailout;
            p.UserBulbNonEscDistanceAtEnd = NonEscDistanceAtEnd ?? d.UserBulbNonEscDistanceAtEnd;
            // DeBody / DistanceBody: not here. A bulb with no body writes no field (nulls elided), so
            // the caller that loads a saved bulb force-sets them (UserBulbEntry.ApplyTo, #281).
            p.UserBulbFovDegrees = FovDegrees ?? d.UserBulbFovDegrees;
            p.UserBulbClipPlaneEnabled = ClipPlaneEnabled ?? d.UserBulbClipPlaneEnabled;
            p.UserBulbSuperSample = SuperSample ?? d.UserBulbSuperSample;
            p.UserBulbTime = Time ?? d.UserBulbTime;

            if (Params is { Count: > 0 } srcParams)
            {
                p.UserBulbParams.Clear();
                foreach (var prm in srcParams) p.UserBulbParams.Add(prm.Clone());
            }
            else if (resetMissing)
                p.UserBulbParams.Clear();
        }
    }
}
