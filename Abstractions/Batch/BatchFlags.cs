// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Batch/BatchFlags.cs
// #362 (slice of #64) — single source of truth for the --batch flag grammar.
//
// Both the PARSER (BatchOptions.TryParse) and the EMITTER
// (Cli.BatchCommandBuilder) reference these constants, so a flag can never be
// spelled one way on one side and another way on the other. Adding or renaming
// a shared flag is a single edit here.
//
// Every primary flag spelling is a const here (#993); only short/legacy
// aliases (-r, --secs, --tonemap, ...) stay literal in the parser. The
// metadata for each flag (kind, range, modes, relations, help) lives in
// BatchFlagCatalog, which guard tests hold in lock-step with the parser.

namespace FracturingFog.Batch
{
    /// <summary>Canonical (primary) spellings of the batch CLI flags shared
    /// between the parser and the command builder. Values are lower-case so the
    /// parser's <c>ToLowerInvariant</c> switch can match them directly.</summary>
    public static class BatchFlags
    {
        public const string Fractal        = "--fractal";
        public const string Region         = "--region";
        public const string Equation       = "--equation";          // #1249
        public const string EquationSource = "--equation-source";   // #1249
        public const string X              = "--x";
        public const string Y              = "--y";
        public const string Zoom           = "--zoom";
        public const string Iter           = "--iter";
        public const string Kfr            = "--kfr";               // #1615
        public const string FragImport     = "--frag-import";       // #2230
        public const string FragPreset     = "--frag-preset";       // #2230
        public const string Theme          = "--theme";
        public const string Quality        = "--quality";
        public const string Width          = "--width";
        public const string Height         = "--height";
        public const string Out            = "--out";
        public const string Name           = "--name";

        // Auto-explore (#1190): beam-search for an interesting view from the
        // start view (region / --x --y --zoom / the family's home view), then
        // render it; --explore-regions also writes the finalists as regions.
        public const string Explore        = "--explore";
        public const string ExploreRegions = "--explore-regions";

        // Mode selection. --slideshow / --scene name a saved config and select
        // their mode; --regrade-exr / --relight-from (below) do the same.
        public const string Mode           = "--mode";
        public const string Slideshow      = "--slideshow";
        public const string Scene          = "--scene";

        // Sequence (video / slideshow / scene) options.
        public const string Seconds        = "--seconds";
        public const string Fps            = "--fps";
        public const string StartZoom      = "--start-zoom";
        public const string Reverse        = "--reverse";
        public const string VideoMotion    = "--video-motion";
        public const string Orbit          = "--orbit";
        public const string NoDrift        = "--no-drift";
        public const string VideoSeed      = "--video-seed";
        // #1235 — Misiurewicz self-similar loop (--video-motion loop): the
        // multiplier λ as MAG,DEG, the cycle period p (palette shift), and the
        // cycles per loop.
        public const string LoopMultiplier = "--loop-multiplier";
        public const string LoopPeriod     = "--loop-period";
        public const string LoopCycles     = "--loop-cycles";
        public const string Lossless       = "--lossless";
        public const string Encode         = "--encode";
        public const string KeepFrames     = "--keep-frames";
        public const string NoKeepFrames   = "--no-keep-frames";
        public const string MoreColors     = "--more-colors";
        public const string MotionBlur     = "--motion-blur";
        // A saved animation played across the video's frames (#998).
        public const string Animation      = "--animation";
        // #1432 — an audio file that drives audio→param bindings across a video, and
        // one binding in command-line form (repeatable).
        public const string Audio          = "--audio";
        public const string AudioBind      = "--audio-bind";
        // #1434 — a named audio recipe preset (built-in or saved) as bindings.
        public const string AudioPreset    = "--audio-preset";
        public const string Shutter        = "--shutter";
        // #1065 — burn the scene debug overlay into every exported scene frame.
        public const string SceneDebugOverlay = "--scene-debug-overlay";

        // Watermark is ON by default; this flag (alias --watermark) turns it off.
        public const string NoWatermark    = "--no-watermark";
        // #2085 — Poster form parity: a saved custom watermark by name, the framing
        // against the screen the view was framed on, and the portrait rotate.
        public const string WatermarkName  = "--watermark-name";
        public const string Fit            = "--fit";
        public const string FitFrame       = "--fit-frame";
        public const string Rotate         = "--rotate";
        // #2223 — the live view's turn (degrees, clockwise): a still renders the turned frame.
        public const string ViewTurn       = "--view-turn";
        public const string Dpi            = "--dpi";
        // #1380 — skip the quality preset's temporal AA on a still (MSAA only).
        public const string NoTaa          = "--no-taa";
        public const string AaSamples      = "--aa-samples";   // #2016
        // #1611 — where the fractal is computed: auto (the GPU when there is one, as
        // the live view) / on (the GPU or an error) / off (the CPU).
        public const string Gpu            = "--gpu";
        // #1788 (#1665 S4) — GPU deep zoom: auto (env / measured route / default, as the
        // live view) / on / off (the Control Center's GPU deep zoom toggle).
        public const string GpuDeep        = "--gpu-deep";
        // #1788 — the per-device deep-route calibration: auto (use what is stored) / off
        // (ignore it: the fixed defaults) / force (run a pass first, store it).
        public const string DeepRouteCalibration = "--deep-route-calibration";
        // #1554 — the math overlay (axes + the orbit of a pinned point) on a 2D still.
        public const string MathOverlay    = "--math-overlay";
        // #1735 — the math overlay on a 3D still: axes, bailout sphere and the orbit of a pinned
        // object-space point under the fractal's own step, depth-tested against the render.
        public const string MathOverlay3D  = "--math-overlay-3d";
        // #1718 — also write a Math Plane 3D scene's surfaces as a mesh (.glb / .gltf / .stl).
        public const string MathPlane3DMesh = "--math-plane-3d-mesh";
        public const string BasinStats      = "--basin-stats";   // #2285
        // #2265 — the trust overlay on a still, and its mask as a picture.
        public const string TrustOverlay    = "--trust-overlay";
        public const string TrustDoubts     = "--trust-doubts";
        public const string TrustDrift      = "--trust-drift";
        public const string TrustColor      = "--trust-color";
        public const string TrustMask       = "--trust-mask";
        // #2235 — the run report beside a still, and the convergence check it can carry.
        public const string RunReport        = "--run-report";
        public const string ConvergenceCheck = "--convergence-check";
        public const string Verbose        = "--verbose";
        public const string Help           = "--help";

        // Remote rendering through a saved connection (#2506: from the ordinary flags, or a saved render preset).
        public const string Remote         = "--remote";
        public const string Connection     = "--connection";
        public const string MaxMinutes     = "--max-minutes";
        public const string Render         = "--render";

        public const string Brightness     = "--brightness";
        public const string Contrast       = "--contrast";
        public const string Adaptive       = "--adaptive";
        public const string Gamma          = "--gamma";   // #2290 — the live image Gamma slider
        public const string Warp           = "--warp";        // #523 — the phase of the toolbar's Warp
        public const string WarpRate       = "--warp-rate";
        public const string InteriorAlpha  = "--interior-alpha";
        public const string Flatten        = "--flatten";   // #1283

        // Output-stage view transform / tonemap (roadmap S2, #389).
        public const string ViewTransform  = "--view-transform";
        public const string Exposure       = "--exposure";

        // Multi-layer AOV OpenEXR export (roadmap S1, #389). Image mode only.
        public const string AovExr         = "--aov-exr";

        // ZIP-compress .exr output (roadmap S7, #394). Smaller, lossless, not
        // byte-stable; opt-in. Applies to any EXR the run writes.
        public const string ExrZip         = "--exr-zip";

        // Fractal QR code (#1305). Image mode only. --qr-payload turns it on;
        // the rest tune it and have no effect without a payload.
        public const string QrPayload      = "--qr-payload";
        public const string QrEcc          = "--qr-ecc";
        public const string QrStyle        = "--qr-style";
        public const string QrModulePx     = "--qr-module-px";
        public const string QrDot          = "--qr-dot";
        public const string QrInvert       = "--qr-invert";
        public const string QrNoVerify     = "--qr-no-verify";
        // #1401 — preferred mask (0..7), and the fractal-native view search.
        public const string QrMask         = "--qr-mask";
        public const string QrSearch       = "--qr-search";
        // #1402 — shape the code toward the image (QArt); minimum version.
        public const string QrShape        = "--qr-shape";
        public const string QrVersion      = "--qr-version";
        // #1409 — Bevel style (3D-look blocks lit by the theme).
        public const string QrBevelHeight   = "--qr-bevel-height";
        public const string QrBevelWidth    = "--qr-bevel-width";
        public const string QrBevelLight    = "--qr-bevel-light";
        public const string QrBevelSpecular = "--qr-bevel-specular";
        public const string QrBevelShadow   = "--qr-bevel-shadow";
        // #1410 — extrude the code into the Relief 3D raymarch (needs --relief-raymarch,
        // as the Control Center export needs Relief 3D on).
        public const string QrRelief             = "--qr-relief";
        public const string QrReliefHeight       = "--qr-relief-height";
        public const string QrReliefTerrain      = "--qr-relief-terrain";
        public const string QrReliefMinElevation = "--qr-relief-min-elevation";
        // #1411 — also write a 3D-printable QR tile (.stl / .obj / .3mf), in mm.
        public const string QrMesh        = "--qr-mesh";
        public const string QrMeshSize    = "--qr-mesh-size";
        public const string QrMeshBase    = "--qr-mesh-base";
        public const string QrMeshHeight  = "--qr-mesh-height";
        public const string QrMeshTerrain = "--qr-mesh-terrain";

        // EXR read-back / regrade (roadmap S2, #396). Value = input .exr path;
        // selects Regrade mode — read it, apply --view-transform/--exposure, write
        // to --out. No fractal render (regrade a rendered EXR without re-rendering).
        public const string RegradeExr     = "--regrade-exr";

        // AOV-EXR relight round-trip (roadmap S1, #718). Value = input multi-layer AOV
        // .exr path; selects Relight mode — read the captured albedo/diffuse/specular/AO
        // layers, recombine via LightCompositor under the --relight-* gains, write to
        // --out. No fractal render (relight a saved render without re-tracing geometry).
        public const string RelightFrom   = "--relight-from";

        public const string MultibrotExp   = "--multibrot-exp";
        public const string BulbPower      = "--bulb-power";
        public const string LSystemPreset  = "--lsystem-preset";
        public const string LSystemDepth   = "--lsystem-depth";
        public const string PlasmaRoughness = "--plasma-roughness";
        public const string PlasmaSeed     = "--plasma-seed";
        public const string FlamePreset    = "--flame-preset";
        public const string FlameIter      = "--flame-iter";
        public const string FlameGamma     = "--flame-gamma";
        public const string FlameVibrancy  = "--flame-vibrancy";

        // Any per-family setting, keyed on the region snapshot's property names
        // (#997): `--param JuliaCRe=-0.8 --param Cam3DTheta=1.2`. Repeatable.
        public const string Param          = "--param";

        // Acid Warp static pattern knobs (#363). Time-varying morph/flow/cycle
        // are animation-only and have no still-poster flag.
        public const string AcidPattern      = "--acid-pattern";
        public const string AcidFrequency    = "--acid-frequency";
        public const string AcidWarpStrength = "--acid-warp-strength";
        public const string AcidSeed         = "--acid-seed";

        // Domain-warp post-fx distortion (#363), applies to any fractal.
        public const string DomainWarp          = "--domain-warp";
        public const string DomainWarpStrength  = "--domain-warp-strength";
        public const string DomainWarpFrequency = "--domain-warp-frequency";

        // 2D heightfield relief — Tier-1 core knobs (#363). Any relief flag
        // implies relief on. Raymarch camera + isolate knobs are a follow-up.
        public const string Relief               = "--relief";
        public const string ReliefHeight         = "--relief-height";
        public const string ReliefDetailGain     = "--relief-detail-gain";
        public const string ReliefDetailRadius   = "--relief-detail-radius";
        public const string ReliefHeightGamma    = "--relief-height-gamma";
        public const string ReliefStrength       = "--relief-strength";
        public const string ReliefLightAzimuth   = "--relief-light-azimuth";
        public const string ReliefLightElevation = "--relief-light-elevation";
        public const string ReliefShadow         = "--relief-shadow";
        public const string ReliefRaymarch       = "--relief-raymarch";
        public const string ReliefAbsolute       = "--relief-absolute";

        // Relief raymarch camera (#363 follow-up). Only meaningful with
        // --relief-raymarch; all imply relief on.
        public const string ReliefCameraAzimuth   = "--relief-camera-azimuth";
        public const string ReliefCameraElevation = "--relief-camera-elevation";
        public const string ReliefCameraFov       = "--relief-camera-fov";
        public const string ReliefCameraZoom      = "--relief-camera-zoom";
        public const string ReliefCameraOrtho     = "--relief-camera-ortho";
        public const string ReliefCameraTarget    = "--relief-camera-target";   // #2187
        public const string ReliefCameraRoll      = "--relief-camera-roll";     // #2187
        public const string ReliefFarDetail       = "--relief-far-detail";
        // #1026 — raymarch height normalisation (peak / robust / fixed).
        public const string ReliefHeightMode      = "--relief-height-mode";
        public const string ReliefHeightRef       = "--relief-height-ref";
        public const string ReliefHeightBaseline  = "--relief-height-baseline";
        // #1027 — where the raymarch hit tolerance is measured from.
        public const string ReliefDetailAnchor    = "--relief-detail-anchor";
        // #1027 follow-up — trace the real surface (opt-in; default = the plate look).
        public const string ReliefTrueHeight      = "--relief-true-height";
        public const string ReliefTerrainSmoothing = "--relief-terrain-smoothing";   // #1035
        public const string ReliefNoCanonicalField = "--relief-no-canonical-field";  // #1028
        public const string ReliefCpu             = "--relief-cpu";                 // #1620
        // #1029 — relief height source (was region/UI only) + its knobs.
        public const string ReliefHeightSource     = "--relief-height-source";
        public const string ReliefHeightBlend      = "--relief-height-blend";
        public const string ReliefDistanceFalloff  = "--relief-distance-falloff";
        public const string ReliefTerraceRamp      = "--relief-terrace-ramp";   // #1489
        // #2282 — the physical height source, and the curve every source is drawn with.
        public const string ReliefPhysicalField    = "--relief-physical-field";
        public const string ReliefPhysicalRange    = "--relief-physical-range";
        public const string ReliefPhysicalInvert   = "--relief-physical-invert";
        public const string ReliefHeightCurve      = "--relief-height-curve";

        // Depth of field on the relief raymarch camera (roadmap S3, #389). Any
        // DOF flag implies --relief-raymarch (DOF is perspective-camera only).
        public const string DofAperture           = "--dof-aperture";
        public const string DofFocus              = "--dof-focus";

        // Froxel (frustum-voxel) volumetrics on the relief raymarch (roadmap S6,
        // #408). Implies --relief-raymarch; only affects a scene with fog active.
        public const string ReliefFroxel          = "--relief-froxel";
        public const string ReliefFroxelQuality   = "--relief-froxel-quality";
        // Froxel temporal reprojection (stable animated fog across frames, #468).
        // Implies --relief-froxel; only meaningful for a video/slideshow sequence.
        public const string ReliefFroxelTemporal  = "--relief-froxel-temporal";
        public const string ReliefFroxelFeedback  = "--relief-froxel-feedback";
        // Sub-cell froxel reprojection under continuous camera motion (#408). Implies
        // --relief-froxel-temporal; keeps animated fog anchored in the world as the
        // camera moves (vs the same-cell re-seed).
        public const string ReliefFroxelReproject = "--relief-froxel-reproject";

        // Per-light fog contribution bitmask (roadmap S6, #408). bit n = light n+1
        // lights the fog in-scatter. 0..7; default 7 (all). Surface lighting is
        // unaffected — a cleared bit drops the light from the fog only.
        public const string FogLightMask          = "--fog-light-mask";

        // Curated volumetric-lighting knobs (#373, slice of #363). Write to
        // FractalParameters.Lighting; reproduced by the poster path for the 3D
        // raymarchers + the Relief 3D raymarch (both run ShadingPipeline
        // volumetric in-scatter). Non-3D fractals keep the defaults, so these
        // only bite on a scene that actually has fog. Key light dir/intensity,
        // per-light fog mask, LOD/noise/self-shadow knobs stay at sane defaults.
        public const string FogDensity            = "--fog-density";
        public const string FogHeightFalloff      = "--fog-height-falloff";
        public const string VolumeSteps           = "--volume-steps";
        public const string VolumeAnisotropy      = "--volume-anisotropy";
        public const string FogColor              = "--fog-color";
        public const string FogBackground         = "--fog-background";          // #1061
        public const string FogBackgroundDistance = "--fog-background-distance"; // #1061
        public const string Froxel3D              = "--froxel-3d";                // #1068
        public const string Froxel3DQuality       = "--froxel-3d-quality";        // #1068
        public const string Froxel3DShadowSteps   = "--froxel-3d-shadow-steps";   // #1069
        public const string VolumePaletteStrength = "--volume-palette-strength";

        // A saved Lighting & FX preset (#580) applied wholesale to the lighting
        // block before the individual lighting flags (#998).
        public const string LightingPreset        = "--lighting-preset";

        // #2018 — a named environment recipe (FF_* switch set) applied to the run.
        public const string EnvRecipe             = "--env-recipe";

        // Stereo output (#1012, epic #1014): side-by-side pairs (Fake depth-
        // parallax warp / True two-eye render) and single-image autostereograms.
        // Applied onto the lighting block after --lighting-preset, like the
        // other lighting flags. Effective on 3D types and --relief (flat 2D has
        // no depth / second camera).
        public const string Stereo                = "--stereo";
        public const string StereoEyeSep          = "--stereo-eye-sep";
        public const string StereoConvergence     = "--stereo-convergence";
        public const string StereoMaxDisparity    = "--stereo-max-disparity";
        public const string StereoFov             = "--stereo-fov";
        public const string StereoLayout          = "--stereo-layout";
        public const string StereoSwapEyes        = "--stereo-swap-eyes";
        public const string AutostereoPattern     = "--autostereo-pattern";
        public const string AutostereoEyeSep      = "--autostereo-eye-sep";
        public const string AutostereoDepth       = "--autostereo-depth";
        public const string AutostereoSmoothing   = "--autostereo-smoothing";
        public const string AutostereoLevels      = "--autostereo-levels";
        public const string AutostereoCrossEyed   = "--autostereo-cross-eyed";
        public const string AutostereoNoGuideDots = "--autostereo-no-guide-dots";
        public const string AutostereoSeed        = "--autostereo-seed";
        public const string AutostereoTemporal    = "--autostereo-temporal";

        // Guided À-Trous denoise on the relief raymarch (roadmap S4, #389). Keyed
        // on the render's own float normal/depth AOVs. Any denoise flag implies
        // --relief-raymarch (only the raymarch emits the guides). 0 passes = off.
        public const string Denoise               = "--denoise";
        public const string Oidn                  = "--oidn";                     // #1338 Intel Open Image Denoise (3D + relief)
        public const string OidnQuality           = "--oidn-quality";             // #1470
        public const string DenoiseColorSigma     = "--denoise-color-sigma";
        public const string DenoiseNormalSigma    = "--denoise-normal-sigma";
        public const string DenoiseDepthSigma     = "--denoise-depth-sigma";
        public const string DenoiseAdaptiveSs     = "--denoise-adaptive-ss";
        public const string DenoiseSimd           = "--denoise-simd";   // #1285

        // Per-pixel vector motion blur driven by the S1 motion-vector AOV (roadmap S1,
        // #398). Smears the relief beauty along each pixel's screen motion vector. Only
        // bites when the motion AOV is populated (a sequence render with a previous-frame
        // camera). Implies --relief-raymarch; strength 0 = off. Samples imply strength on.
        public const string ReliefMotionBlur        = "--relief-motion-blur";
        public const string ReliefMotionBlurSamples = "--relief-motion-blur-samples";

        // S3 (#400) — in-camera exposure (stops). Implies --relief-raymarch.
        public const string CameraExposure          = "--camera-exposure";
        // S1 (#398) — relight in post from the captured lighting passes. --relight
        // enables it; the gains scale each recombined layer. All imply --relief-raymarch.
        public const string Relight               = "--relight";
        public const string RelightDiffuse       = "--relight-diffuse";
        public const string RelightSpecular      = "--relight-specular";
        public const string RelightAo            = "--relight-ao";
        public const string RelightAmbient       = "--relight-ambient";

        // Relief isolate masking (#363 follow-up). --relief-isolate turns it on;
        // sub-knobs imply it on.
        public const string ReliefIsolate          = "--relief-isolate";
        public const string ReliefIsolateNoDetail  = "--relief-isolate-no-detail";
        public const string ReliefIsolateThreshold = "--relief-isolate-threshold";
        public const string ReliefIsolateByColor   = "--relief-isolate-by-color";
        public const string ReliefIsolateColors    = "--relief-isolate-colors";
        public const string ReliefIsolateTolerance = "--relief-isolate-tolerance";

        // Refractive / transmissive glass on the relief raymarch (roadmap S5, #406).
        // Any glass flag implies --relief-raymarch (transmission renders on the
        // raymarch shade path). --glass is a bare shorthand that turns transmission
        // on at a sensible default (0.9) if no explicit --transmission is given.
        //   transmission     = double 0..1 (0 = opaque; default look for --glass = 0.9)
        //   ior              = double 1..3 (index of refraction; default 1.5 = glass)
        //   absorption-dist  = double > 0 (Beer-Lambert reference distance for the tint)
        //   absorption-color = "#RRGGBB" / "#AARRGGBB" (glass tint; default clear white)
        //   glass-internal-march = flag (full two-surface march: real thickness + exit
        //                          refraction vs the single-interface approximation)
        public const string Glass               = "--glass";
        public const string Transmission        = "--transmission";
        public const string Ior                 = "--ior";
        public const string AbsorptionDist      = "--absorption-dist";
        public const string AbsorptionColor     = "--absorption-color";
        public const string GlassInternalMarch  = "--glass-internal-march";
        public const string GlassInternalBounces = "--glass-internal-bounces";

        // Per-light point / spot lights on the relief raymarch (roadmap S8, #404).
        // The three lights are addressed by number (1..3); LightFlag composes the
        // canonical spelling so the parser (BatchOptions) and emitter
        // (BatchCommandBuilder) can never disagree. Fields:
        //   type      = directional | point | spot
        //   intensity = double (0..4; 0 = off)
        //   dir       = "theta,phi" radians (directional aim / spot cone axis)
        //   pos       = "x,y,z" world position (point / spot)
        //   range     = double (0..100 world units; 0 = pure inverse-square)
        //   cone      = "inner,outer" spot half-angles in degrees
        //   color     = "#RRGGBB" / "#AARRGGBB" (hex; '#' and '0x' optional)
        public const string LightFieldType      = "type";
        public const string LightFieldIntensity = "intensity";
        public const string LightFieldDir       = "dir";
        public const string LightFieldPos       = "pos";
        public const string LightFieldRange     = "range";
        public const string LightFieldCone      = "cone";
        public const string LightFieldColor     = "color";
        public const string LightFieldArea      = "area";

        /// <summary>Canonical spelling of a per-light flag, e.g.
        /// <c>LightFlag(2, LightFieldPos)</c> → <c>"--light2-pos"</c>. Shared by the
        /// parser and the command builder (roadmap S8, #404).</summary>
        public static string LightFlag(int lightNumber, string field)
            => "--light" + lightNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + field;
    }

    /// <summary>Default values shared between the parser (what it initialises an
    /// unset option to) and the builder (what it treats as "omit this flag").
    /// Keeping them here means the builder can never disagree with the parser
    /// about, say, whether "Standard" quality is the default.</summary>
    public static class BatchDefaults
    {
        public const string ThemeName   = "HSV";
        public const string QualityName = "Standard";
        public const int    Width       = 1920;
        public const int    Height      = 1080;

        // View-state defaults used to seed a builder snapshot when the caller
        // supplies nothing. Mirror FractalViewState's own defaults.
        public const double CenterX = -0.5;
        public const double CenterY = 0.0;
        public const double Zoom    = 0.13;
    }
}
