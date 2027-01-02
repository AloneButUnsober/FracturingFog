// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Batch/BatchRenderer.cs
// Headless image and video renderers driven by BatchOptions.
//
// Image path: builds a PosterRequest and calls PosterRenderer.RenderToFile.
// Video path: log-zoom interpolates from VideoStartZoom to target Zoom over
// (seconds * fps) frames; each frame runs the offscreen calculator at the
// requested resolution and is fed to Mp4Writer (Windows Media Foundation).
// PNG sequence fallback is used when MP4 init fails (or when --out points
// at a folder rather than an .mp4 file).

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

using FracturingFog.Hosting;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Lighting;

namespace FracturingFog.Batch
{
    public static class BatchRenderer
    {
        // ── Image ─────────────────────────────────────────────────────────────

        // Build a FractalParameters from the CLI options — the fractal-type params,
        // relief 3D knobs, per-light overrides and fog mask. Shared by image, video
        // and slideshow so an offline sequence carries the same Relief 3D / lighting
        // config a still export does (S6 #408 — the video/slideshow loop was flat).
        internal static FractalParameters BuildFractalParameters(BatchOptions opts)
            => BuildFractalParameters(opts, null);

        // #947 — seed from the named region: its equation source (user-code
        // types), lighting, relief snapshot and per-family params (Julia constant,
        // Newton exponent, 3D camera, non-spatial seeds, …) — the same overlay the
        // interactive video / scene exporter apply. CLI flags then override.
        internal static FractalParameters BuildFractalParameters(BatchOptions opts, FractalRegion? region)
        {
            var fp = new FractalParameters();
            if (region != null)
            {
                region.ApplyHeadlessParams(fp);   // equation source, lighting, relief
                region.ApplyFamilyParams(fp);     // per-family snapshot (#91-#94, #960)
            }
            // #1249 — the user-code equation by name or inline; --param below
            // still overrides its render settings.
            if (opts.EquationName != null || opts.EquationSource != null)
            {
                var eqFamily = region != null && opts.FractalType == FractalType.Mandelbrot
                    ? region.FractalType : opts.FractalType;
                string? eqError;
                bool ok = opts.EquationName != null
                    ? UserCodeSource.TryApplySaved(eqFamily, opts.EquationName, fp, out eqError)
                    : UserCodeSource.TryApplyInline(eqFamily, opts.EquationSource!, fp, out eqError);
                if (!ok) throw new InvalidOperationException(eqError);
            }
            // #2230 — a Fragmentarium script's controls and preset, over the equation's own
            // settings, and #2231 its distance function when no equation is given; the lighting preset, --param and the dedicated flags still win.
            if (opts.FragFile != null
                && !FragmentariumImport.TryApply(opts.FragFile, opts.FragPresetName, fp, out _, out string? fragError, opts.TranslateFrag))
                throw new InvalidOperationException(fragError);
            // #998 — a saved Lighting & FX preset replaces the lighting block
            // (over the region's own lighting); the individual lighting flags
            // below still tweak on top of it.
            if (!string.IsNullOrWhiteSpace(opts.LightingPresetName))
            {
                var preset = LightingFxPresetLibrary.Get(LightingFxPresetLibrary.Load(), opts.LightingPresetName!)
                    ?? throw new InvalidOperationException($"Lighting & FX preset '{opts.LightingPresetName}' not found.");
                preset.Data.ApplyTo(fp);
            }
            // #997 — --param Key=Value overlays any per-family setting (Julia
            // constant, 3D camera, …) on top of the region; the dedicated flags
            // below still win. Camera keys default to the rendered family.
            if (opts.Params.Count > 0)
            {
                var family = region != null && opts.FractalType == FractalType.Mandelbrot
                    ? region.FractalType : opts.FractalType;
                var overlay = RegionFractalParams.FromKeyValues(opts.Params, family, out string? paramError)
                    ?? throw new InvalidOperationException(paramError);
                overlay.ApplyTo(fp);
            }
            // #1548 — a Math Plane scene that does not parse would render as an empty
            // plane with an error banner; refuse it so batch never writes that file.
            {
                var family = region != null && opts.FractalType == FractalType.Mandelbrot
                    ? region.FractalType : opts.FractalType;
                if (family == FractalType.MathPlane
                    && !FracturingFog.Models.MathPlaneScene.TryParse(fp.MathPlaneScene, out _, out var sceneError))
                    throw new InvalidOperationException("MathPlaneScene: " + sceneError);
                // #1713 — the same for a Math Plane 3D scene.
                if (family == FractalType.MathPlane3D
                    && !FracturingFog.Models.MathPlane3DScene.TryParse(fp.MathPlane3DScene, out _, out var scene3Error))
                    throw new InvalidOperationException("MathPlane3DScene: " + scene3Error);
                // #1731 — a fractal object's settings are checked when it is meshed; refuse bad ones here.
                if (family == FractalType.MathPlane3D
                    && FracturingFog.Models.MathPlane3DScene.TryParse(fp.MathPlane3DScene, out var scene3, out _))
                    foreach (var o in scene3.Objects)
                        if (o.CurveKind == FracturingFog.Models.MathPlaneCurveKind.Fractal
                            && (FracturingFog.Models.MathPlane3DScene.IsOrbit(o)
                                ? FracturingFog.MathPlane3DOrbit.Validate(o)   // #1732
                                : FracturingFog.MathPlane3DFractalMesher.Validate(o)) is { } fractalErr)
                            throw new InvalidOperationException("MathPlane3DScene: " + fractalErr);
            }
            if (opts.BulbPower.HasValue)          fp.BulbPower          = opts.BulbPower.Value;
            if (opts.MultibrotExponent.HasValue)  fp.MultibrotExponent  = opts.MultibrotExponent.Value;
            if (!string.IsNullOrWhiteSpace(opts.LSystemPresetName))
                                                  fp.LSystemPresetName  = opts.LSystemPresetName!;
            if (opts.LSystemDepth.HasValue)       fp.LSystemDepth       = opts.LSystemDepth.Value;
            if (opts.PlasmaRoughness.HasValue)    fp.PlasmaRoughness    = opts.PlasmaRoughness.Value;
            if (opts.PlasmaSeed.HasValue)         fp.PlasmaSeed         = opts.PlasmaSeed.Value;
            if (!string.IsNullOrWhiteSpace(opts.FlamePresetName))
                                                  fp.FlamePresetName    = opts.FlamePresetName!;
            // #2130 — a preset named on the command line replaces a region's own maps. A map that does not parse is
            // refused, instead of writing a blank picture.
            if (!string.IsNullOrWhiteSpace(opts.FlamePresetName)
                && !(opts.Params?.Any(kv => kv.Key.Equals("FlameUserMaps", StringComparison.OrdinalIgnoreCase)) ?? false))
                fp.FlameUserMaps = null;
            if (!FracturingFog.Models.FlameMapText.TryParse(fp.FlameUserMaps, out _, out var flameError))
                throw new InvalidOperationException("FlameUserMaps: " + flameError);
            if (opts.FlameIterations.HasValue)    fp.FlameIterations    = opts.FlameIterations.Value;
            if (opts.FlameGamma.HasValue)         fp.FlameGamma         = opts.FlameGamma.Value;
            if (opts.FlameVibrancy.HasValue)      fp.FlameVibrancy      = opts.FlameVibrancy.Value;
            if (opts.InteriorAlpha.HasValue)      fp.InteriorAlpha      = opts.InteriorAlpha.Value;
            if (opts.Flatten is { } flat) Interior2DBackgroundCompositor.FlattenOver(fp, flat);   // #1283
            if (opts.AcidPattern.HasValue)        fp.AcidWarpPattern      = opts.AcidPattern.Value;
            if (opts.AcidFrequency.HasValue)      fp.AcidWarpFrequency    = opts.AcidFrequency.Value;
            if (opts.AcidWarpStrength.HasValue)   fp.AcidWarpWarpStrength = opts.AcidWarpStrength.Value;
            if (opts.AcidSeed.HasValue)           fp.AcidWarpSeed         = opts.AcidSeed.Value;
            if (opts.DomainWarp)                  fp.DomainWarpEnabled    = true;
            if (opts.DomainWarpStrength.HasValue) fp.DomainWarpStrength   = opts.DomainWarpStrength.Value;
            if (opts.DomainWarpFrequency.HasValue) fp.DomainWarpFrequency = opts.DomainWarpFrequency.Value;
            if (opts.Relief)                      fp.Relief2DEnabled      = true;
            if (opts.ReliefRaymarch)              fp.Relief2DRaymarch     = true;
            if (opts.ReliefHeight.HasValue)       fp.Relief2DHeightScale  = opts.ReliefHeight.Value;
            if (opts.ReliefDetailGain.HasValue)   fp.Relief2DDetailGain   = opts.ReliefDetailGain.Value;   // #518
            if (opts.ReliefDetailRadius.HasValue) fp.Relief2DDetailRadius = opts.ReliefDetailRadius.Value;  // #518
            if (opts.ReliefHeightGamma.HasValue)  fp.Relief2DHeightGamma  = opts.ReliefHeightGamma.Value;   // #518
            if (opts.ReliefStrength.HasValue)     fp.Relief2DStrength     = opts.ReliefStrength.Value;
            if (opts.ReliefLightAzimuth.HasValue) fp.Relief2DLightAzimuthDeg   = opts.ReliefLightAzimuth.Value;
            if (opts.ReliefLightElevation.HasValue) fp.Relief2DLightElevationDeg = opts.ReliefLightElevation.Value;
            if (opts.ReliefShadow.HasValue)       fp.Relief2DShadowStrength = opts.ReliefShadow.Value;
            if (opts.ReliefAbsolute)              fp.Relief2DAbsolute      = true;
            if (opts.ReliefCameraAzimuth.HasValue)   fp.Relief2DCameraAzimuthDeg   = opts.ReliefCameraAzimuth.Value;
            if (opts.ReliefCameraElevation.HasValue) fp.Relief2DCameraElevationDeg = opts.ReliefCameraElevation.Value;
            if (opts.ReliefCameraFov.HasValue)    fp.Relief2DCameraFovDeg  = opts.ReliefCameraFov.Value;
            if (opts.ReliefCameraZoom.HasValue)   fp.Relief2DCameraZoom    = opts.ReliefCameraZoom.Value;
            if (opts.ReliefCameraOrtho)           fp.Relief2DCameraOrthographic = true;
            if (opts.ReliefCameraTarget is { } rct)   // #2187
                (fp.Relief2DCameraTargetX, fp.Relief2DCameraTargetY, fp.Relief2DCameraTargetZ) = rct;
            if (opts.ReliefCameraRoll.HasValue)   fp.Relief2DCameraRoll = opts.ReliefCameraRoll.Value * Math.PI / 180.0;
            if (opts.ReliefFarDetail.HasValue)    fp.Relief2DFarDetail     = opts.ReliefFarDetail.Value;   // #520
            if (opts.ReliefHeightMode.HasValue)   fp.Relief2DHeightMode    = opts.ReliefHeightMode.Value;  // #1026
            if (opts.ReliefHeightRef.HasValue)    fp.Relief2DHeightRef     = opts.ReliefHeightRef.Value;
            if (opts.ReliefHeightBaseline.HasValue) fp.Relief2DHeightBaseline = opts.ReliefHeightBaseline.Value;
            if (opts.ReliefDetailAnchor.HasValue) fp.Relief2DDetailAnchor  = opts.ReliefDetailAnchor.Value;   // #1027
            if (opts.ReliefTrueHeight)            fp.Relief2DTrueHeight    = true;
            if (opts.ReliefTerrainSmoothing.HasValue) fp.Relief2DTerrainSmoothing = opts.ReliefTerrainSmoothing.Value;   // #1035
            if (opts.ReliefNoCanonicalField)      fp.Relief2DCanonicalField = false;   // #1028
            if (opts.ReliefCpu)                   fp.Relief2DGpuRaymarch   = false;   // #1620
            if (opts.ReliefHeightSource.HasValue) fp.Relief2DHeightSource  = opts.ReliefHeightSource.Value;    // #1029
            if (opts.ReliefHeightBlend.HasValue)  fp.Relief2DHeightBlend   = opts.ReliefHeightBlend.Value;
            if (opts.ReliefDistanceFalloff.HasValue) fp.Relief2DDistanceFalloff = opts.ReliefDistanceFalloff.Value;
            if (opts.ReliefTerraceRamp.HasValue) fp.Relief2DTerraceRamp = opts.ReliefTerraceRamp.Value;   // #1489
            if (opts.ReliefPhysicalField is { } rpf) fp.Relief2DPhysicalField = rpf;   // #2282
            if (opts.ReliefPhysicalRange is { } rpr)
            {
                fp.Relief2DPhysicalAutoLimits = false;
                fp.Relief2DPhysicalMin = rpr.Min;
                fp.Relief2DPhysicalMax = rpr.Max;
            }
            if (opts.ReliefPhysicalInvert)        fp.Relief2DPhysicalInvert = true;
            if (opts.ReliefHeightCurve is { } rhc) fp.Relief2DHeightCurve = rhc;
            if (opts.ReliefDofAperture.HasValue)  fp.Relief2DDofApertureRadius = opts.ReliefDofAperture.Value;
            if (opts.ReliefDofFocus.HasValue)     fp.Relief2DDofFocusDistance  = opts.ReliefDofFocus.Value;
            if (opts.ReliefFroxel)                fp.Relief2DFroxelVolumetrics = true;   // S6 (#408)
            if (opts.ReliefFroxelQuality is { } fq) fp.Relief2DFroxelQuality = fq;        // S6 (#408)
            if (opts.ReliefFroxelTemporal)        fp.Relief2DFroxelTemporal = true;      // S6 (#468)
            if (opts.ReliefFroxelReproject)       fp.Relief2DFroxelReproject = true;     // S6 (#408)
            if (opts.CameraExposureEv.HasValue)   fp.Relief2DCameraExposureEv = opts.CameraExposureEv.Value;   // S3 (#400)
            if (opts.Relight)                     fp.Relief2DRelight = true;             // S1 (#398)
            if (opts.RelightDiffuse.HasValue)     fp.Relief2DRelightDiffuseGain = opts.RelightDiffuse.Value;
            if (opts.RelightSpecular.HasValue)    fp.Relief2DRelightSpecularGain = opts.RelightSpecular.Value;
            if (opts.RelightAo.HasValue)          fp.Relief2DRelightAoStrength = opts.RelightAo.Value;
            if (opts.RelightAmbient.HasValue)     fp.Relief2DRelightAmbient = opts.RelightAmbient.Value;
            if (opts.ReliefFroxelFeedback.HasValue) fp.Relief2DFroxelTemporalFeedback = opts.ReliefFroxelFeedback.Value;
            if (opts.ReliefDenoiseIterations.HasValue)  fp.Relief2DDenoiseIterations = opts.ReliefDenoiseIterations.Value;   // S4 (#389)
            if (opts.ReliefDenoiseColorSigma.HasValue)  fp.Relief2DDenoiseColorSigma = opts.ReliefDenoiseColorSigma.Value;
            if (opts.ReliefDenoiseNormalSigma.HasValue) fp.Relief2DDenoiseNormalSigma = opts.ReliefDenoiseNormalSigma.Value;
            if (opts.ReliefDenoiseDepthSigma.HasValue)  fp.Relief2DDenoiseDepthSigma = opts.ReliefDenoiseDepthSigma.Value;
            if (opts.ReliefDenoiseAdaptiveSupersample.HasValue) fp.Relief2DDenoiseAdaptiveSupersample = opts.ReliefDenoiseAdaptiveSupersample.Value;   // S4 (#402)
            if (opts.ReliefDenoiseSimd.HasValue) fp.Relief2DDenoiseSimd = opts.ReliefDenoiseSimd.Value;   // #1285
            if (opts.ReliefMotionBlur.HasValue)        fp.Relief2DMotionBlurStrength = opts.ReliefMotionBlur.Value;      // S1 (#398)
            if (opts.ReliefMotionBlurSamples.HasValue) fp.Relief2DMotionBlurSamples  = opts.ReliefMotionBlurSamples.Value;
            if (opts.ReliefIsolate)               fp.Relief2DIsolate       = true;
            if (opts.ReliefIsolateNoDetail)       fp.Relief2DIsolateByDetail = false;
            if (opts.ReliefIsolateThreshold.HasValue) fp.Relief2DDetailThreshold = opts.ReliefIsolateThreshold.Value;
            if (opts.ReliefIsolateByColor)        fp.Relief2DIsolateByColor = true;
            if (!string.IsNullOrEmpty(opts.ReliefIsolateColors)) fp.Relief2DDropColorsCsv = opts.ReliefIsolateColors!;
            if (opts.ReliefIsolateTolerance.HasValue) fp.Relief2DColorTolerance = opts.ReliefIsolateTolerance.Value;

            // Per-light point / spot overrides (roadmap S8, #404). Apply each
            // non-null field onto the matching LightingFxData light; unset fields
            // keep the default. fp.Lighting is a struct → copy, mutate, write back.
            if (opts.Lights[0].HasAny || opts.Lights[1].HasAny || opts.Lights[2].HasAny)
            {
                var fxl = fp.Lighting;
                ApplyLightOverride(ref fxl.Light1, opts.Lights[0]);
                ApplyLightOverride(ref fxl.Light2, opts.Lights[1]);
                ApplyLightOverride(ref fxl.Light3, opts.Lights[2]);
                fp.Lighting = fxl;
            }

            // S6 (#408) — per-light fog contribution mask.
            if (opts.FogLightMask.HasValue)
            {
                var fxm = fp.Lighting;
                fxm.VolumeLightMask = opts.FogLightMask.Value;
                fp.Lighting = fxm;
            }

            // #373 — curated volumetric knobs. Any set → copy/mutate/write
            // fp.Lighting. Honoured by the 3D raymarchers + the relief raymarch.
            if (opts.FogDensity.HasValue || opts.FogHeightFalloff.HasValue
                || opts.VolumeSteps.HasValue || opts.VolumeAnisotropy.HasValue
                || opts.FogColor.HasValue || opts.VolumePaletteStrength.HasValue
                || opts.FogBackground || opts.FogBackgroundDistance.HasValue
                || opts.Froxel3D)
            {
                var fxv = fp.Lighting;
                if (opts.Froxel3D)                       fxv.Froxel3D              = true;   // #1068
                if (opts.Froxel3DQuality.HasValue)       fxv.Froxel3DQuality       = opts.Froxel3DQuality.Value;
                if (opts.Froxel3DShadowSteps.HasValue)   fxv.Froxel3DShadowSteps   = opts.Froxel3DShadowSteps.Value;   // #1069
                if (opts.FogBackground)                  fxv.FogBackground         = true;   // #1061
                if (opts.FogBackgroundDistance.HasValue) fxv.FogBackgroundDistance = opts.FogBackgroundDistance.Value;
                if (opts.FogDensity.HasValue)            fxv.FogDensity            = opts.FogDensity.Value;
                if (opts.FogHeightFalloff.HasValue)      fxv.FogHeightFalloff      = opts.FogHeightFalloff.Value;
                if (opts.VolumeSteps.HasValue)           fxv.VolumeSteps           = opts.VolumeSteps.Value;
                if (opts.VolumeAnisotropy.HasValue)      fxv.VolumeAnisotropy      = opts.VolumeAnisotropy.Value;
                if (opts.FogColor.HasValue)              fxv.FogColor              = opts.FogColor.Value;
                if (opts.VolumePaletteStrength.HasValue) fxv.VolumePaletteStrength = opts.VolumePaletteStrength.Value;
                fp.Lighting = fxv;
            }

            // S5 (#406) — refractive glass. Any glass flag set → copy/mutate/write
            // fp.Lighting. Unset fields keep the default (opaque when nothing given).
            if (opts.Transmission.HasValue || opts.Ior.HasValue || opts.AbsorptionDist.HasValue
                || opts.AbsorptionColor.HasValue || opts.GlassInternalMarch || opts.GlassInternalBounces.HasValue)
            {
                var fxg = fp.Lighting;
                if (opts.Transmission.HasValue)    fxg.Transmission        = opts.Transmission.Value;
                if (opts.Ior.HasValue)             fxg.Ior                 = opts.Ior.Value;
                if (opts.AbsorptionDist.HasValue)  fxg.AbsorptionDistance  = opts.AbsorptionDist.Value;
                if (opts.AbsorptionColor.HasValue) fxg.AbsorptionColor     = opts.AbsorptionColor.Value;
                if (opts.GlassInternalMarch)       fxg.RefractInternalMarch = true;
                if (opts.GlassInternalBounces.HasValue) fxg.RefractInternalBounces = opts.GlassInternalBounces.Value;
                fp.Lighting = fxg;
            }

            // #1012 — stereo output. Any stereo flag → copy/mutate/write the
            // lighting block (over the region / --lighting-preset values). The
            // poster (stills) and the video loop render every mode from it.
            if (opts.HasStereoFlags)
                fp.Lighting = BatchStereo.ApplyFlags(fp.Lighting, opts);

            // #1338 — Intel Open Image Denoise, by flag (or carried in a --lighting-preset).
            if (opts.Oidn)
            {
                var fxo = fp.Lighting;
                fxo.OidnDenoise = true;
                if (opts.OidnQuality is { } oq) fxo.OidnQuality = oq;   // #1470
                fp.Lighting = fxo;
            }
            if (fp.Lighting.OidnDenoise && !FracturingFog.Imaging.OidnDenoiser.IsAvailable
                && Interlocked.Exchange(ref s_oidnWarned, 1) == 0)
                Console.Error.WriteLine($"batch: OIDN denoise requested but unavailable ({FracturingFog.Imaging.OidnDenoiser.LoadError}); rendering without it.");

            return fp;
        }

        private static int s_oidnWarned;   // #1338 — warn once per process

        /// <summary>#1012 — the stereo flags drive --mode image / video only; say so
        /// instead of silently rendering mono slideshow / scene frames.</summary>
        private static void NoteStereoNotInThisMode(BatchOptions opts, string mode)
        {
            if (opts.HasStereoFlags)
                Console.WriteLine($"  note     : --stereo* flags apply to --mode image and video; the {mode} renders mono.");
        }

        /// <summary>#1012 — stereo is set but this render has nothing to make it
        /// from (flat 2D: no depth, no second camera). Say so rather than silently
        /// writing a mono image.</summary>
        private static void NoteIfStereoInert(FractalType type, FractalParameters fp, bool effective)
        {
            if (fp.Lighting.StereoMode != StereoMode.Off && !effective)
                Console.WriteLine($"  note     : stereo has no effect on flat {type} (no depth / second camera): use a 3D type, or --relief-raymarch.");
        }

        // #2282 — a physical height was asked for but this view has none: say so, the smooth height is drawn.
        private static void WarnIfNoPhysicalField(FractalType type, FractalParameters p)
        {
            if (p.Relief2DEnabled && p.Relief2DHeightSource == ReliefHeightSource.Physical
                && ReliefPhysicalFields.Refusal(type, p, p.Relief2DPhysicalField) is { } why)
                Console.Error.WriteLine($"batch: {BatchFlags.ReliefHeightSource} physical: {why}; the smooth height is used ({type}).");
        }

        // #949 — the user-code types (UserEquation / Sandbox / UserBulb) get
        // their equation from --equation / --equation-source (#1249) or a saved
        // region (--region); without one they render the theme's flat in-set
        // colour. Say so instead of silently writing a blank image.
        // #2388 — and refuse a text that does not compile: false = write nothing, exit 2.
        private static bool CheckUserCode(FractalType type, FractalParameters fp)
        {
            if (UserCodeCheck.IsMissing(type, fp))
            {
                Console.WriteLine($"  note    : {type} has no equation — pass --equation NAME (a saved equation), " +
                                  $"--equation-source TEXT, or --region NAME of a saved {type} region; this render will be blank.");
                return true;
            }
            if (UserCodeCheck.Error(type, fp, out string? ignored) is { } why)
            {
                Console.Error.WriteLine($"batch: this {type} does not compile: {why}");
                Console.Error.WriteLine("batch: nothing was rendered.");
                return false;
            }
            if (ignored != null) Console.Error.WriteLine($"batch: {type}: this part does not compile and is left out: {ignored}");
            return true;
        }

        // #2388 — a show leaves out the regions whose text does not compile, instead of showing blank legs.
        private static void DropBrokenRegions(System.Collections.Generic.List<FractalRegion> pool)
        {
            int before = pool.Count;
            pool.RemoveAll(r =>
            {
                if (UserCodeCheck.Error(r) is not { } why) return false;
                Console.Error.WriteLine($"batch: region '{r.Name}' is left out, its {r.FractalType} does not compile: {why}");
                return true;
            });
            if (pool.Count == 0 && before > 0)
                throw new InvalidOperationException("No region of this slideshow compiles.");
        }

        public static int RenderImage(BatchOptions opts)
        {
            var (cx, cy, zoom, iter, frType, quality, regionDispName) = ResolveRegion(opts);
            var theme = ResolveTheme(opts.ThemeName);
            string outPath = ResolveImageOutputPath(opts, regionDispName, frType);
            if (!string.IsNullOrWhiteSpace(opts.AudioPath) || opts.AudioBinds.Count > 0 || !string.IsNullOrWhiteSpace(opts.AudioPresetName))   // #1432 / #1434
                Console.WriteLine("  note    : --audio / --audio-bind / --audio-preset drive a video (--mode video); a still renders the settings' own values.");

            EnsureDirectoryForFile(outPath);
            // #1718 — the mesh is of a Math Plane 3D scene only; refuse before the render.
            if (opts.MathPlane3DMesh != null && frType != FractalType.MathPlane3D)
            {
                Console.Error.WriteLine($"batch: {BatchFlags.MathPlane3DMesh} needs the Math Plane 3D type (--fractal MathPlane3D); this render is {frType}.");
                return 2;
            }

            FracturingFog.Imaging.ImageFileFormat format = GuessImageFormat(outPath);

            // AOV EXR export (roadmap S1, #389): force the .exr writer regardless
            // of the output extension so `--aov-exr --out foo.png` still produces a
            // multi-layer EXR (foo.exr) rather than a flat PNG.
            if (opts.AovExr)
            {
                outPath = Path.ChangeExtension(outPath, ".exr");
                format = FracturingFog.Imaging.ImageFileFormat.Exr;
            }

            // #949 — a named region seeds the params (equation source for the
            // user-code types, lighting, relief, per-family snapshot: Julia
            // constant, 3D camera, seeds, …) exactly like batch video / slideshow;
            // CLI flags override on top. Previously image mode dropped all of it.
            FractalRegion? namedRegion = !string.IsNullOrWhiteSpace(opts.RegionName)
                ? FractalRegionLibrary.Instance.FindByName(opts.RegionName!)
                : null;
            var fp = BuildFractalParameters(opts, namedRegion);
            if (!CheckUserCode(frType, fp)) return 2;
            WarnIfNoPhysicalField(frType, fp);   // #2282

            // #1233 — a --x/--y limb centre is carried in full (all 8 limbs);
            // #1190 — --explore replaces the target with the best view found.
            FracturingFog.FFMath.DeepComplex? explored = CliCentre(opts);
            FracturingFog.Abstractions.Explore.ExploreView? exploredView = null;
            if (opts.Explore != null)
            {
                var start = explored ?? StartCenter(cx, cy, opts.CenterX == null && opts.CenterY == null ? namedRegion : null);
                var (sx, sl) = ResolveDepth(opts, namedRegion);   // #1878: an exact / log start
                var best = RunExplore(opts, frType, quality, theme, fp, start, zoom, namedRegion, sx, PastDouble(sl));
                if (best == null) return 2;
                exploredView = best;
                explored = best.Value.Center;
                (cx, cy, zoom) = (explored.Value.Re.X0, explored.Value.Im.X0, best.Value.Zoom);
                quality = FracturingFog.Abstractions.Explore.MinibrotJump.QualityFor(quality, zoom);
                iter = opts.Iterations ?? quality.ComputeIterationsLog10(best.Value.ZoomLog10Value);
            }

            // #1012 — the poster renders every stereo mode from fp; only say when it can't.
            NoteIfStereoInert(frType, fp,
                BatchStereo.For(frType, fp.Relief2DEnabled && fp.Relief2DRaymarch, fp.Lighting, 16, 16) != null);

            var (pfBrightness, pfContrast, pfAdaptive, pfGamma) = ResolvePostFx(opts, null);

            // Full-precision centre: when the centre comes from the region (no
            // manual --x/--y), carry its extended limbs (CenterXLo/2/3) into the
            // poster so deep regions (zoom past ~1e15) render at the right
            // coordinate. Any type — the deep-capable calculators (Mandelbrot,
            // TearDrop, CalcGen Generated*) consume them; the rest ignore them.
            FractalRegion? limbRegion =
                (opts.CenterX == null && opts.CenterY == null && explored == null) ? namedRegion : null;

            var rescueReport = new FracturingFog.IterationRescueReport();   // SM-1 (#1267)
            // #1735 — the 3D overlay draws on 3D types only; say so before rendering.
            if (opts.MathOverlay3D != null && !FracturingFog.ViewState.FractalViewState.IsThreeD(frType))
            {
                Console.Error.WriteLine($"batch: {BatchFlags.MathOverlay3D} needs a 3D fractal type (got {frType}); use {BatchFlags.MathOverlay} on 2D views.");
                return 2;
            }
            var overlay3DReport = opts.MathOverlay3D != null ? new MathOverlay3DReport() : null;
            if (opts.AaSamples is int aaN)   // #2016
            {
                quality = quality.WithAaSamples(aaN);
                Console.WriteLine($"  note    : {aaN} sample(s) per pixel ({BatchFlags.AaSamples})"
                                  + (aaN == 1 && opts.TemporalAa ? "; temporal AA off." : "."));
            }
            // #2085 — a saved custom watermark by name (the Poster form's choice).
            FracturingFog.Models.WatermarkDef? customWm = null;
            if (opts.WatermarkName != null)
            {
                customWm = FracturingFog.Models.UserWatermarkStore.Instance.GetByName(opts.WatermarkName);
                if (customWm == null)
                {
                    Console.Error.WriteLine($"batch: no saved watermark named '{opts.WatermarkName}' (Watermark Editor); "
                        + $"saved: {string.Join(", ", FracturingFog.Models.UserWatermarkStore.Instance.EnumerateNames())}");
                    return 2;
                }
            }
            // #2085 — --rotate renders the transposed size and turns it (#190).
            var (renderW, renderH) = FracturingFog.Imaging.PosterFraming.RenderSize(opts.Width, opts.Height, opts.Rotate);
            var req = new PosterRequest
            {
                FractalType = frType,
                Width = renderW,
                Height = renderH,
                TemporalAa = opts.TemporalAa && opts.AaSamples != 1,   // #1380 — a still settles like the live view; #2016: 1 spp skips it
                CenterX = cx,
                CenterXLo = limbRegion?.CenterXLo ?? 0,
                CenterX2 = limbRegion?.CenterX2 ?? 0,
                CenterX3 = limbRegion?.CenterX3 ?? 0,
                CenterY = cy,
                CenterYLo = limbRegion?.CenterYLo ?? 0,
                CenterY2 = limbRegion?.CenterY2 ?? 0,
                CenterY3 = limbRegion?.CenterY3 ?? 0,
                CenterX4 = limbRegion?.CenterX4 ?? 0, CenterX5 = limbRegion?.CenterX5 ?? 0, CenterX6 = limbRegion?.CenterX6 ?? 0, CenterX7 = limbRegion?.CenterX7 ?? 0,
                CenterY4 = limbRegion?.CenterY4 ?? 0, CenterY5 = limbRegion?.CenterY5 ?? 0, CenterY6 = limbRegion?.CenterY6 ?? 0, CenterY7 = limbRegion?.CenterY7 ?? 0,
                Zoom = zoom,
                MaxIterations = iter,
                // SM-1 (#1267) — a default cap (no --iterations) can sit below
                // a deep region's escape band and render solid; raise it then.
                IterationRescue = opts.Iterations == null ? rescueReport : null,
                // #1426 — and when the cap is not the region's saved count either, a
                // partly short frame too (the live view's rule for a formula cap).
                IterationRescuePartial = opts.Iterations == null
                    && (exploredView != null || namedRegion == null || namedRegion.Iterations <= 0),
                ColorMap = theme,
                Quality = quality,
                FractalParameters = fp,
                Rotate = opts.Rotate,   // #2085
                ViewTurnDeg = opts.ViewTurn ?? 0.0,   // #2223
                Dpi = opts.Dpi ?? 0,    // #2085 — print size metadata
                CustomWatermark = customWm,   // #2085
                RegionName = regionDispName ?? "", ThemeName = opts.ThemeName ?? "",   // #1546: watermark fields
                Path = outPath,
                Format = format,
                // Pre-composed exactly like the interactive poster path
                // (FractalRenderHost.CreatePosterRequest): "Region - Theme"
                // over the mandatory program/version line. Batch printed its
                // own "batch render" label here before, which is the kind of
                // per-surface special-casing this consolidation removes.
                // #54: watermark is on by default; --watermark/--no-watermark
                // suppresses it. Empty strings paint nothing.
                Watermark = opts.Watermark
                    ? WatermarkResolver.ComposeDefaultTopText(regionDispName, opts.ThemeName) : "",
                SubText = opts.Watermark ? WatermarkResolver.BuildDefaultSubText() : "",
                Brightness = pfBrightness,
                Contrast = pfContrast,
                Gamma = pfGamma,                       // #2290
                HistogramEq = pfAdaptive,
                // S2 (#389) — output-stage view transform / tonemap. Null leaves
                // the poster default (None = identity, byte-identical).
                ViewTransform = opts.ViewTransform ?? FracturingFog.Imaging.ViewTransform.None,
                ViewExposureEv = (float)(opts.ViewExposureEv ?? 0.0),
                // S7 (#394) — ZIP-compress the EXR when requested. Ignored for
                // non-EXR output; honoured by both the plain and AOV writers.
                ExrCompression = opts.ExrZip
                    ? FracturingFog.Imaging.ExrCompression.Zip
                    : FracturingFog.Imaging.ExrCompression.None,
                // #1305 — fractal QR code; null without --qr-payload.
                Qr = opts.BuildQrOptions(),
                KeepPreQrPixels = opts.QrMesh != null && opts.QrPayload != null,   // #1411
                MathOverlay = opts.MathOverlay,   // #1554 — pinned math overlay
                MathOverlay3D = opts.MathOverlay3D,   // #1735 — pinned 3D math overlay
                MathOverlay3DReport = overlay3DReport,
                TrustOverlay = opts.TrustOverlay.On ? opts.TrustOverlay : null,   // #2265
                TrustCapture = opts.TrustOverlay.On || opts.TrustMask != null ? new TrustOverlayCapture { Settings = opts.TrustOverlay } : null,
            };
            // #2235 — the run report: beside the picture of a trajectory type, unless told otherwise.
            var runParams = req.FractalParameters ?? new FractalParameters();
            bool wantReport = opts.RunReport is null ? RunReportBuilder.ByDefault(frType, runParams) : opts.RunReport != "off";
            if (wantReport || opts.ConvergenceCheck != null) req = req with { RunCapture = new RunReportCapture() };
            if (opts.ConvergenceCheck != null && !FracturingFog.Render.ConvergenceReport.Has(frType, runParams))
            {
                Console.Error.WriteLine($"batch: {BatchFlags.ConvergenceCheck} needs a view that integrates one trajectory per pixel (gates, exits or fates); this {frType} view does not.");
                return 2;
            }
            if (opts.BasinStats != null && !BasinFieldFamilies.Has(frType, req.FractalParameters ?? new FractalParameters()))   // #2285
            {
                Console.Error.WriteLine($"batch: {BatchFlags.BasinStats} needs a view with one outcome per pixel (Newton roots, gates, exits or fates); this {frType} view has none.");
                return 2;
            }
            // #1305 — fail before the (possibly long) render when the code cannot
            // fit: payload too large for the level, or image too small for it.
            if (req.Qr != null && FracturingFog.Imaging.Qr.QrExport.Preflight(req.Qr, opts.Width, opts.Height) is { } qrErr)
            {
                Console.Error.WriteLine($"batch: {qrErr}");
                return 2;
            }
            if (req.Qr == null && (opts.QrEcc != null || opts.QrStyle != null || opts.QrModulePx != null
                                   || opts.QrDot != null || opts.QrInvert || opts.QrNoVerify
                                   || opts.QrMask != null || opts.QrSearch != null
                                   || opts.QrShape || opts.QrVersion != null || HasBevelFlags(opts) || opts.QrRelief
                                   || opts.QrMesh != null))
                Console.WriteLine("  note    : --qr-* options have no effect without --qr-payload");
            if (req.Qr is { Relief: true } && req.FractalParameters is not { Relief2DEnabled: true, Relief2DRaymarch: true })
                Console.WriteLine("  note    : --qr-relief needs the Relief 3D raymarch (--relief-raymarch); the flat QR is used");
            else if (req.Qr != null && req.Qr.Style != FracturingFog.Imaging.QrStyle.Bevel && HasBevelFlags(opts))
                Console.WriteLine("  note    : --qr-bevel-* options have no effect without --qr-style bevel");
            // The explored / --x --y limb centre in full (octuple-double) precision.
            if (explored is { } ex) req = WithCentre(req, ex);
            // #1860 — past OD / double: the exact centre and the log zoom (an explored view moved).
            if (opts.Explore == null)
            {
                var (dExact, dLog) = ResolveDepth(opts, namedRegion);
                req = req with { CenterExact = dExact, ZoomLog10 = PastDouble(dLog) };
            }
            else if (exploredView is { } ev)
                req = req with { CenterExact = ev.Exact, ZoomLog10 = PastDouble(ev.ZoomLog10Value) };   // #1878
            // #2085 — keep the framing of the screen the view was set up on (--fit more /
            // bars against --fit-frame), through the same helper as the live Poster export.
            if (opts.Fit != PosterAspectMode.Aspect && opts.FitFrame is { } fitFrame)
                req = PosterRenderer.WithFraming(req, fitFrame.W, fitFrame.H, opts.Fit);
            else if (opts.Fit != PosterAspectMode.Aspect)
                Console.WriteLine($"  note    : {BatchFlags.Fit} {FracturingFog.Imaging.PosterFraming.Token(opts.Fit)} has no effect without {BatchFlags.FitFrame} W,H");
            req = PosterRenderer.Flattened(req, opts.Flatten);   // #1283: the bars too

            // #1401 — fractal-native QR: move to the framing (and mask) whose own
            // pattern best matches the code. The iteration count stays the one the
            // probes used, so the printed command reproduces this exact image.
            if (req.Qr != null && opts.QrSearch is { } qso)
            {
                Console.WriteLine($"QR view search ({FracturingFog.Imaging.QrSearchOptions.FormatSpec(qso)})");
                // #1380 — the search's probe renders skip the temporal samples; the
                // found view renders with them.
                var found = FracturingFog.Imaging.Qr.QrViewSearch.Run(req with { TemporalAa = false }, req.Qr, qso,
                    new Progress<FracturingFog.Imaging.Qr.QrSearchProgress>(p =>
                        Console.WriteLine($"  level {p.Level}/{p.Levels}: {p.Probes} probes, best luma change {p.BestCost:P1}")));
                req = FracturingFog.Imaging.Qr.QrViewSearch.WithView(req, found.Best) with
                {
                    Qr = req.Qr with { Mask = found.BestScore.Mask },
                    IterationRescue = null,
                };
                (cx, cy, zoom) = (found.Best.Center.Re.X0, found.Best.Center.Im.X0, found.Best.Zoom);
                Console.WriteLine($"  found   : {found.Summary}");
                Console.WriteLine($"  replay  : {BatchFlags.X} {QrCoord(found.Best.Center.Re)}"
                    + $" {BatchFlags.Y} {QrCoord(found.Best.Center.Im)}"
                    + $" {BatchFlags.Zoom} {found.Best.Zoom.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}"
                    + $" {BatchFlags.Iter} {req.MaxIterations} {BatchFlags.QrMask} {found.BestScore.Mask}");
            }

            Console.WriteLine($"Batch image render");
            Console.WriteLine($"  fractal : {frType}");
            Console.WriteLine($"  region  : {regionDispName ?? "(manual)"}");
            Console.WriteLine($"  center  : x={cx:G14} y={cy:G14}");
            Console.WriteLine($"  zoom    : {FracturingFog.ViewState.ZoomLog.Format(req.Zoom, req.DepthZoomLog10)}    iter: {iter}");   // #1860: past double from the log
            Console.WriteLine($"  theme   : {opts.ThemeName}    quality: {quality.Name}");
            Console.WriteLine($"  size    : {opts.Width}x{opts.Height}"
                + (opts.Rotate ? $" (rendered {renderW}x{renderH}, turned 90 degrees)" : "")
                + (opts.Fit != PosterAspectMode.Aspect && opts.FitFrame is { } ffr
                    ? $"  fit {FracturingFog.Imaging.PosterFraming.Token(opts.Fit)} to {ffr.W}x{ffr.H}" : ""));
            if (req.ViewTurnApplies)   // #2223
                Console.WriteLine($"  turn    : {opts.ViewTurn!.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} degrees clockwise"
                    + (req.MathOverlay != null ? " (the 2D math overlay is not drawn on a turned picture)" : ""));
            else if (opts.ViewTurn is { } vtIgnored && FracturingFog.ViewState.ViewTurn.IsTurned(vtIgnored))
                Console.WriteLine("  turn    : ignored (3D and Relief 3D keep their own cameras)");
            if (customWm != null)
                Console.WriteLine($"  mark    : {opts.WatermarkName}");
            if (pfBrightness != 0 || pfContrast != 0 || pfAdaptive != 0 || pfGamma != 0)
                Console.WriteLine($"  post-fx : brightness {pfBrightness}  contrast {pfContrast}  gamma {pfGamma}  adaptive {pfAdaptive}");
            if (req.ViewTransform != FracturingFog.Imaging.ViewTransform.None || req.ViewExposureEv != 0f)
                Console.WriteLine($"  view    : {req.ViewTransform}  exposure {req.ViewExposureEv:+0.##;-0.##;0} EV");
            if (req.Qr != null)
                Console.WriteLine($"  qr      : {FracturingFog.Imaging.QrCodeOptions.StyleName(req.Qr.Style)}  ecc {req.Qr.ErrorCorrection}"
                    + (req.Qr.Invert ? "  inverted" : "") + (req.Qr.Shape ? "  shaped" : "")
                    + (req.Qr.MinVersion > 1 ? $"  version>={req.Qr.MinVersion}" : "") + $"  \"{req.Qr.Payload}\"");
            if (req.Qr?.Style == FracturingFog.Imaging.QrStyle.Bevel)
            {
                // #1409 — say which lights the blocks get (theme or explicit / default).
                var lit = FracturingFog.Imaging.Qr.QrBevelLighting.Resolve(req.Qr, req.ColorMap, req.Rotate);
                Console.WriteLine(FormattableString.Invariant(
                    $"  qr bevel: height {req.Qr.BevelHeight:0.###}  width {req.Qr.BevelWidth:0.###}  light {lit.Source}")
                    + (lit.Lights.Count > 1 ? $" ({lit.Lights.Count} lights)" : "")
                    + (lit.Source == "explicit" ? $" {req.Qr.BevelLightSpec}" : ""));
            }
            Console.WriteLine($"  out     : {outPath}");

            using var spinner = new ConsoleSpinner("Rendering");
            try
            {
                if (opts.AovExr)
                {
                    // Multi-pass AOV render (beauty + each pass) → one multi-layer EXR.
                    var (aw, ah) = FracturingFog.Imaging.AovExrRenderer.RenderToFile(req, outPath, CancellationToken.None);
                    spinner.Stop($"saved {Path.GetFileName(outPath)} ({aw}x{ah}, {FracturingFog.Imaging.AovExrRenderer.DefaultViews.Count + 1} layers)");
                }
                else
                {
                    var result = PosterRenderer.RenderToFile(req, CancellationToken.None);
                    spinner.Stop($"saved {Path.GetFileName(outPath)} ({result.SavedWidth}x{result.SavedHeight}, {result.ElapsedMs} ms)");
                    if (opts.Verbose)   // #1640 — the time outside the render
                        Console.WriteLine("  timing  : " + BatchTiming.Format(
                            [("render", result.ElapsedMs), ("encode+write", result.EncodeMs)]));
                    NoteGpuRoute(FracturingFog.Rendering.HeadlessGpu.LastAttached);   // #1611
                    if (overlay3DReport is { Drawn: false, Reason: { } o3Why })
                Console.WriteLine($"  note    : {BatchFlags.MathOverlay3D} was not drawn: {o3Why}");
            else if (overlay3DReport is { Drawn: true, NoDepth: true })
                Console.WriteLine($"  note    : {BatchFlags.MathOverlay3D}: no depth (thin-lens depth of field), so hidden parts are not dimmed");
            if (rescueReport.RaisedTo > 0)
                        Console.WriteLine($"  note    : every pixel was in-set at {iter} iterations; re-rendered at {rescueReport.RaisedTo} (pass --iterations to fix the count)");
                    if (result.Qr is { } qr)
                    {
                        // #1410 — say whether the code was extruded, and at what camera.
                        if (req.Qr is { Relief: true } && req.FractalParameters is { Relief2DEnabled: true, Relief2DRaymarch: true } qfp)
                        {
                            double el0 = qfp.Relief2DCameraElevationDeg;
                            double el = FracturingFog.Imaging.Qr.QrReliefPlan.CappedElevation(el0, req.Qr);
                            string raised = el > el0 ? FormattableString.Invariant($" (raised from {el0:0.#}°)") : "";
                            Console.WriteLine(FormattableString.Invariant(
                                $"  qr relief: blocks {req.Qr.ReliefHeight:0.##} modules, terrain {req.Qr.ReliefTerrain:0.##}, camera elevation {el:0.#}°{raised}"));
                        }
                        Console.WriteLine($"  qr code : version {qr.Code.Version} ({qr.Code.Size}x{qr.Code.Size} modules), "
                            + $"mask {qr.Code.Mask}, {qr.Layout.ModulePixels} px/module");
                        if (qr.Shape is { } shp)
                            Console.WriteLine($"  qr shape: {shp.Summary}");
                        bool scanFailed = false;
                        if (qr.Verify is { } v)
                        {
                            Console.WriteLine($"  qr scan : {v.Summary}");
                            // #1305 — exit 8: the file is written but would not scan
                            // (3..7 already mean ffmpeg / encode / remote failures).
                            scanFailed = !v.Ok;
                        }
                        // #1411 — the printable tile, from the same render.
                        if (opts.QrMesh != null && req.Qr != null && result.PreQrPixels is { } pre)
                        {
                            var mesh = FracturingFog.Imaging.Qr.QrMesh.Export(pre, result.SavedWidth, result.SavedHeight, req.Qr, opts.QrMesh);
                            Console.WriteLine($"  qr mesh : {opts.QrMesh}");
                            if (req.Qr.MeshTerrainMm > 0 && opts.QrMesh.EndsWith(".stl", StringComparison.OrdinalIgnoreCase))
                                Console.WriteLine("  note    : an STL carries no colour; with --qr-mesh-terrain the modules are told apart by colour only (use .3mf / .obj)");
                            Console.WriteLine($"            {mesh.Summary}");
                            if (!mesh.Report.IsClosedManifold || !mesh.Scan.Ok) scanFailed = true;
                        }
                        if (scanFailed) return 8;
                    }
                }
            }
            catch
            {
                spinner.Stop("FAILED");
                throw;
            }
            // #2265 — what the trust overlay marked, and its mask.
            if (req.TrustCapture == null && opts.TrustOverlay != new FracturingFog.Render.TrustOverlaySettings())
                Console.WriteLine($"  note    : nothing was marked: that needs {BatchFlags.TrustOverlay} or {BatchFlags.TrustMask}");
            if (req.TrustCapture is { Mask: { } trust })
            {
                Console.WriteLine($"  trust   : {trust.Report.Summary()}");
                if (opts.TrustMask != null)
                {
                    var (mask, mw, mh) = (trust.ToImage(), trust.Width, trust.Height);
                    if (opts.Rotate) (mask, mw, mh) = (PosterRenderer.RotatedClockwise(mask, mw, mh), mh, mw);
                    EnsureDirectoryForFile(opts.TrustMask);
                    FracturingFog.Imaging.ImageExport.SavePixelsToFile(mask, mw, mh, opts.TrustMask, ImageFileFormat.Png, null);
                    Console.WriteLine($"  mask    : {opts.TrustMask}");
                }
            }
            // #2235 — the convergence check, then the run report that carries it.
            if (req.RunCapture is { Report: { } run, View: { } runView } ran)
            {
                if (opts.ConvergenceCheck is { } launches)
                {
                    using var checking = new ConsoleSpinner(launches > 0 ? "Checking convergence on a sample" : "Checking convergence of every launch");
                    try
                    {
                        run = run with
                        {
                            Convergence = ConvergenceCheck.Run(runView, launches, ran.Outcomes, run.Device == "GPU" ? $"GPU in {run.Precision}" : null),
                        };
                        checking.Stop("done");
                    }
                    catch { checking.Stop("FAILED"); throw; }
                }
                Console.WriteLine($"  run     : {run.Lines()[0]}");
                foreach (string line in run.Lines().Skip(1)) Console.WriteLine($"            {line}");
                foreach (string line in run.Warnings().Where(l => l != run.Convergence?.Headline)) Console.WriteLine($"  warning : {line}");
                if (opts.RunReport is { } to && to is not ("on" or "off"))
                {
                    EnsureDirectoryForFile(to);
                    RunReportBuilder.Save(run, to, outPath);
                    Console.WriteLine($"  report  : {to}");
                }
                else if (wantReport)
                    Console.WriteLine(RunReportBuilder.SaveBeside(run, outPath, out string? noReport) is { } beside
                        ? $"  report  : {beside}" : $"  note    : no run report was written: {noReport}");
            }
            // #2285 — how fractal the basin boundaries are.
            if (opts.BasinStats != null)
            {
                if (BasinStatsReport.Measure(req) is not { } basins)
                {
                    Console.Error.WriteLine($"batch: {BatchFlags.BasinStats}: no pixel of the view has an outcome to measure.");
                    return 2;
                }
                EnsureDirectoryForFile(opts.BasinStats);
                var launch = BasinStatsReport.Lyapunov(req);   // #2234
                File.WriteAllText(opts.BasinStats, BasinStatsReport.Json(req, basins, launch));
                Console.WriteLine($"  basins  : {opts.BasinStats}");
                foreach (string line in basins.Lines()) Console.WriteLine($"            {line}");
                foreach (string line in launch?.Lines() ?? Array.Empty<string>()) Console.WriteLine($"            {line}");
            }
            // #1718 — the scene's surfaces as a mesh, from the same parameters.
            if (opts.MathPlane3DMesh != null && req.FractalParameters is { } mfp)
            {
                EnsureDirectoryForFile(opts.MathPlane3DMesh);
                try
                {
                    var mesh = FracturingFog.Export.MathPlane3DMeshExporter.Export(opts.MathPlane3DMesh, mfp, CancellationToken.None);
                    Console.WriteLine($"  mesh    : {opts.MathPlane3DMesh}");
                    Console.WriteLine($"            {mesh.Summary}");
                }
                catch (InvalidOperationException meshErr)
                {
                    Console.Error.WriteLine($"batch: {BatchFlags.MathPlane3DMesh}: {meshErr.Message}");
                    return 2;
                }
            }
            return 0;
        }

        private static bool HasBevelFlags(BatchOptions o)
            => o.QrBevelHeight != null || o.QrBevelWidth != null || o.QrBevelLight != null
               || o.QrBevelSpecular != null || o.QrBevelShadow != null;

        // #1401 — a searched centre in --x / --y form (limb form when deep).
        private static string QrCoord(FracturingFog.FFMath.OD v)
            => FracturingFog.Cli.BatchCommandBuilder.Coordinate(v.X0, new[] { v.X1, v.X2, v.X3, v.X4, v.X5, v.X6, v.X7 });

        // ── EXR read-back / regrade (roadmap S2, #396) ─────────────────────────

        /// <summary>Regrade a scene-linear OpenEXR: read it back into the
        /// LinearFloatImage intermediate, apply --view-transform + --exposure, and
        /// write the tonemapped result to --out — no fractal render. The headless
        /// surface for the render-pass compositor superpower (grade a rendered .exr
        /// without re-rendering). Output format is inferred from --out's extension
        /// (e.g. .png); .exr re-encodes the display-referred result.</summary>
        public static int RenderRegrade(BatchOptions opts)
        {
            string inPath = opts.RegradeExrInput ?? "";
            if (!File.Exists(inPath))
            {
                Console.Error.WriteLine($"batch: --regrade-exr input not found: {inPath}");
                return 2;
            }

            string outPath = opts.OutputPath;
            EnsureDirectoryForFile(outPath);
            FracturingFog.Imaging.ImageFileFormat format = GuessImageFormat(outPath);

            var vt = opts.ViewTransform ?? FracturingFog.Imaging.ViewTransform.None;
            float ev = (float)(opts.ViewExposureEv ?? 0.0);

            bool ok = FracturingFog.Imaging.ExrRegrade.RenderToFile(inPath, outPath, vt, ev, format);
            if (!ok)
            {
                Console.Error.WriteLine($"batch: could not read '{inPath}' as a supported OpenEXR " +
                    "(half/float, uncompressed or ZIP, single-part scanline).");
                return 1;
            }

            Console.WriteLine($"Regraded {inPath} -> {outPath} (view={vt}, exposure={ev:0.###}).");
            return 0;
        }

        /// <summary>AOV-EXR relight round-trip (roadmap S1, #718). Read a saved multi-
        /// layer AOV EXR, recombine its captured albedo/diffuse/specular/AO layers via
        /// the light compositor under the <c>--relight-*</c> gains, write the relit
        /// result. No fractal render — relight a saved render without re-tracing.</summary>
        public static int RenderRelight(BatchOptions opts)
        {
            string inPath = opts.RelightFromInput ?? "";
            if (!File.Exists(inPath))
            {
                Console.Error.WriteLine($"batch: --relight-from input not found: {inPath}");
                return 2;
            }

            string outPath = opts.OutputPath;
            EnsureDirectoryForFile(outPath);
            FracturingFog.Imaging.ImageFileFormat format = GuessImageFormat(outPath);

            var lp = new FracturingFog.Imaging.LightCompositeParams
            {
                DiffuseGain  = opts.RelightDiffuse ?? 1.0,
                SpecularGain = opts.RelightSpecular ?? 1.0,
                AoStrength   = opts.RelightAo ?? 1.0,
                Ambient      = opts.RelightAmbient ?? 0.0,
            };

            bool ok = FracturingFog.Imaging.ExrRelight.RenderToFile(inPath, outPath, lp, format);
            if (!ok)
            {
                Console.Error.WriteLine($"batch: could not relight '{inPath}' — not a supported OpenEXR " +
                    "(half/float, uncompressed or ZIP, single-part scanline) carrying the albedo + " +
                    "diffuse AOV layers. Export it with --aov-exr on a relief-raymarch render.");
                return 1;
            }

            Console.WriteLine($"Relit {inPath} -> {outPath} " +
                $"(diffuse={lp.DiffuseGain:0.###}, specular={lp.SpecularGain:0.###}, " +
                $"ao={lp.AoStrength:0.###}, ambient={lp.Ambient:0.###}).");
            return 0;
        }

        // ── Video ─────────────────────────────────────────────────────────────

        public static int RenderVideo(BatchOptions opts)
        {
            var (cx, cy, targetZoom, iter, frType, quality, regionDispName) = ResolveRegion(opts);
            var theme = ResolveTheme(opts.ThemeName);

            // Full-precision zoom path: when a Mandelbrot region is used without
            // a manual --x/--y override, render frames through the region's
            // extended centre limbs (CenterXLo/2/3) instead of the double cx/cy
            // ResolveRegion collapses to — otherwise deep regions (zoom past
            // ~1e15) render at wrong/imprecise coordinates.
            FractalRegion? limbRegion =
                (frType == FractalType.Mandelbrot
                 && opts.CenterX == null && opts.CenterY == null
                 && !string.IsNullOrWhiteSpace(opts.RegionName))
                ? FractalRegionLibrary.Instance.FindByName(opts.RegionName!)
                : null;

            int totalFrames = (int)Math.Round(opts.VideoSeconds * opts.VideoFps);
            if (totalFrames < 2) totalFrames = 2;

            // #947 — every fractal family moves the way the interactive video
            // slideshow moves it (VideoMotionPlan): 2D plane zoom (+ constant
            // drift), 3D camera dolly (+ optional orbit), non-spatial param sweep
            // or Ken-Burns. Region params seed the frame parameters.
            FractalRegion? namedRegion = !string.IsNullOrWhiteSpace(opts.RegionName)
                ? FractalRegionLibrary.Instance.FindByName(opts.RegionName!)
                : null;
            // Deep-zoom limbs for the non-Mandelbrot poster path (CalcGen /
            // TearDrop) — only when the centre comes from the region.
            FractalRegion? limbSource = (opts.CenterX == null && opts.CenterY == null) ? namedRegion : null;

            // #1233 — a --x/--y limb centre: Mandelbrot frames render from all 8
            // limbs (deepCentre); the other deep-capable families take the QD
            // limbs through the region-limb path.
            FracturingFog.FFMath.DeepComplex? deepCentre = CliCentre(opts);
            if (deepCentre is { } dc)
            {
                limbRegion = null;
                limbSource = LimbRegion(dc, frType);
            }
            // #1860 — past OD / double: the exact centre (Mandelbrot frames) and the target's log zoom.
            var (deepExact, targetZoomLog10) = ResolveDepth(opts, namedRegion);

            // #1190 — --explore: the video zooms into the best view found. Its
            // centre is carried as a double (the explore depth stays well inside
            // double range at the default settings).
            if (opts.Explore != null)
            {
                var best = RunExplore(opts, frType, quality, theme, BuildFractalParameters(opts, namedRegion),
                                      deepCentre ?? StartCenter(cx, cy, limbSource), targetZoom, namedRegion,
                                      deepExact, PastDouble(targetZoomLog10));   // #1878: an exact / log start
                if (best == null) return 2;
                (cx, cy, targetZoom) = (best.Value.Center.Re.X0, best.Value.Center.Im.X0, best.Value.Zoom);
                quality = FracturingFog.Abstractions.Explore.MinibrotJump.QualityFor(quality, targetZoom);
                iter = opts.Iterations ?? quality.ComputeIterationsLog10(best.Value.ZoomLog10Value);
                limbRegion = null;
                limbSource = null;
                deepCentre = best.Value.Center;
                (deepExact, targetZoomLog10) = (best.Value.Exact, best.Value.ZoomLog10Value);   // #1878: the explored view
            }
            // #1699 — a Math Plane scene with a script plays it: frame k at script time k / fps.
            // #2217 — a Math Plane 3D scene's script too (MathPlane3DScriptTime).
            double scriptSeconds = 0;
            bool hasScript = false;
            if (FracturingFog.Abstractions.Animation.SceneShotScript.IsScripted(frType))
            {
                var scriptParams = BuildFractalParameters(opts, namedRegion);
                hasScript = FracturingFog.Abstractions.Animation.SceneShotScript.HasScript(frType, scriptParams);
                if (hasScript) scriptSeconds = FracturingFog.Abstractions.Animation.SceneShotScript.ScriptSeconds(frType, scriptParams);
            }
            // #1438 — the region's saved Julia morph path: every frame takes its view from the flight.
            var morph = opts.VideoMotion == VideoMotionMode.JuliaMorph && opts.Explore == null
                        && opts.CenterX == null && opts.CenterY == null
                ? namedRegion?.BuildMorphFlight(openingZoom: opts.VideoStartZoom) : null;
            var motion = VideoMotionPlan.Resolve(frType, opts.VideoMotion, out string? motionNote, hasScript, morph != null);
            if (morph != null)
            {
                if (opts.Iterations == null) iter = Math.Max(iter, morph.Iterations);
                quality = FracturingFog.Abstractions.Explore.MinibrotJump.QualityFor(
                    quality, FracturingFog.ViewState.ZoomLog.FromLog10(morph.EndZoomLog10));
                Console.WriteLine($"  morph    : {morph.Layers} layer(s), zoom 1e{morph.StartZoomLog10:F1} -> 1e{morph.EndZoomLog10:F1}");
            }
            if (motion == VideoMotionKind.Script)
                Console.WriteLine($"  script   : {scriptSeconds:0.###} s (frame k at script time k / {opts.VideoFps})");
            if (motion == VideoMotionKind.Script && !opts.VideoSecondsSet)
            {
                // The whole script, its last frame on the final state (s = D).
                totalFrames = VideoMotionPlan.ScriptFrameCount(scriptSeconds, opts.VideoFps);
            }
            var motionRng = new Random(opts.VideoSeed);

            // #1235 — Misiurewicz loop: --x/--y is the point, --zoom the loop's
            // first frame; one loop (the whole video) zooms ×|λ|^n and turns.
            FracturingFog.Abstractions.Explore.MisiurewiczLoop? loop = null;
            if (opts.VideoLoop)
            {
                if (opts.LoopMagnitude is not double loopMag)
                {
                    Console.Error.WriteLine("batch: --video-motion loop needs --loop-multiplier MAG,DEG (Snap to spiral reports it).");
                    return 2;
                }
                if (motion != VideoMotionKind.Zoom)
                {
                    Console.Error.WriteLine($"batch: --video-motion loop needs a 2D zoomable family, not {frType}.");
                    return 2;
                }
                loop = FracturingFog.Abstractions.Explore.MisiurewiczLoop.For(
                    loopMag, opts.LoopAngleDegrees ?? 0, opts.LoopPeriod ?? 0, opts.LoopCycles ?? 0);
                if (opts.VideoReverse)
                    Console.WriteLine("  note     : --reverse is ignored for a loop (it already wraps).");
            }
            // #1746 — the pinned math overlay on every frame, with that frame's view / camera.
            if (opts.MathOverlay3D != null && !FracturingFog.ViewState.FractalViewState.IsThreeD(frType))
            {
                Console.Error.WriteLine($"batch: {BatchFlags.MathOverlay3D} needs a 3D fractal type (got {frType}); use {BatchFlags.MathOverlay} on 2D views.");
                return 2;
            }
            if (opts.MathOverlay != null && loop != null)
            {
                Console.Error.WriteLine($"batch: {BatchFlags.MathOverlay} can't follow a Misiurewicz loop (the frame turns in image space) — drop one of them.");
                return 2;
            }
            var mathOverlay = opts.MathOverlay != null || opts.MathOverlay3D != null
                ? new MathOverlayFrames(opts.MathOverlay, opts.MathOverlay3D) : null;

            double startZoom, endZoom;
            switch (motion)
            {
                case VideoMotionKind.Zoom when loop != null:
                    startZoom = Math.Max(targetZoom, QualityPreset.DefaultZoomMin);
                    endZoom = loop.ZoomAt(startZoom, 1);
                    quality = FracturingFog.Abstractions.Explore.MinibrotJump.QualityFor(quality, endZoom);
                    break;
                case VideoMotionKind.Zoom:
                    startZoom = Math.Max(opts.VideoStartZoom, QualityPreset.DefaultZoomMin);
                    endZoom = Math.Max(targetZoom, QualityPreset.DefaultZoomMin);
                    break;
                case VideoMotionKind.JuliaMorph:
                    startZoom = FracturingFog.ViewState.ZoomLog.FromLog10(morph!.StartZoomLog10);
                    endZoom = FracturingFog.ViewState.ZoomLog.FromLog10(morph.EndZoomLog10);
                    break;
                case VideoMotionKind.Dolly:
                    var (wideZ, authoredZ) = VideoMotionPlan.CameraDolly(targetZoom);
                    startZoom = opts.VideoStartZoomSet ? Math.Max(opts.VideoStartZoom, 1e-9) : wideZ;
                    endZoom = authoredZ;
                    break;
                default:
                    // Hold / Ken-Burns / sweep: the authored framing throughout.
                    startZoom = endZoom = Math.Max(targetZoom, QualityPreset.DefaultZoomMin);
                    break;
            }
            // Auto on a target that IS the start view (e.g. a full-view region):
            // a zoom would be a frozen video, so Ken-Burns it instead — unless the
            // family drifts its constant (Julia / Phoenix / Glynn), which moves.
            if (motion == VideoMotionKind.Zoom && opts.VideoMotion == VideoMotionMode.Auto
                && !opts.VideoStartZoomSet
                && Math.Abs(Math.Log(endZoom / startZoom)) < 0.05
                && (opts.VideoNoDrift
                    || FracturingFog.Abstractions.Animation.ConstantDriftResolver.ConstantParamName(frType) == null))
            {
                motion = VideoMotionKind.KenBurns;
                startZoom = endZoom;
                motionNote = "target is the start view — nothing to zoom into; using Ken-Burns (--start-zoom to override).";
            }
            if (opts.VideoReverse && loop == null)
            {
                // Reverse: start at target, end at the start-zoom (full view).
                (startZoom, endZoom) = (endZoom, startZoom);
            }

            // Even-snap the output frame size; Mp4Writer requires even W/H.
            int outW = opts.Width & ~1;
            int outH = opts.Height & ~1;
            if (outW < 16) outW = 16;
            if (outH < 16) outH = 16;

            // Resolve output target.
            string outPath = opts.OutputPath;
            string baseName = !string.IsNullOrEmpty(opts.OutputName)
                ? Path.GetFileNameWithoutExtension(opts.OutputName!)
                : BuildBaseName(regionDispName, frType, cx, cy, targetZoom, opts.ThemeName, PastDouble(targetZoomLog10));   // #1860

            // ffmpeg image2 demuxer expects %06d starting at index 1. The
            // built-in WMF Mp4Writer path uses its own indexing and gets the
            // same naming so both modes produce a directly ffmpeg-encodable
            // PNG sequence.
            const string FrameNameFmt = "frame_{0:D6}.png";

            FfmpegEncoder.Preset? losslessPreset = opts.Lossless switch
            {
                BatchLossless.LosslessH264Mp4    => FfmpegEncoder.Preset.LosslessH264Mp4,
                BatchLossless.Ffv1Mkv            => FfmpegEncoder.Preset.Ffv1Mkv,
                BatchLossless.HighQualityH264Mp4 => FfmpegEncoder.Preset.HighQualityH264Mp4,
                _                                => null,
            };

            string finalVideoPath;
            string pngFolder;

            if (losslessPreset != null)
            {
                // Lossless encode through ffmpeg: --out must be a folder OR a
                // file path with the correct extension for the preset.
                string ext = FfmpegEncoder.DefaultExtensionFor(losslessPreset.Value);
                bool isFile = !string.IsNullOrEmpty(Path.GetExtension(outPath))
                              && !outPath.EndsWith('/') && !outPath.EndsWith('\\');
                if (isFile)
                {
                    EnsureDirectoryForFile(outPath);
                    finalVideoPath = outPath;
                }
                else
                {
                    Directory.CreateDirectory(outPath);
                    finalVideoPath = Path.Combine(outPath, baseName + "." + ext);
                }
                pngFolder = Path.Combine(
                    Path.GetDirectoryName(finalVideoPath) ?? ".",
                    baseName + "_frames");
            }
            else
            {
                bool isFile = outPath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);
                if (isFile)
                {
                    EnsureDirectoryForFile(outPath);
                    finalVideoPath = outPath;
                    pngFolder = Path.Combine(
                        Path.GetDirectoryName(outPath) ?? ".",
                        baseName + "_frames");
                }
                else
                {
                    Directory.CreateDirectory(outPath);
                    finalVideoPath = Path.Combine(outPath, baseName + ".mp4");
                    pngFolder = Path.Combine(outPath, baseName + "_frames");
                }
            }

            string losslessLabel = opts.Lossless switch
            {
                BatchLossless.LosslessH264Mp4    => "ffmpeg libx264 -qp 0 MP4",
                BatchLossless.Ffv1Mkv            => "ffmpeg FFV1 MKV",
                BatchLossless.HighQualityH264Mp4 => "ffmpeg libx264 CRF 18 MP4",
                _                                => "WMF H.264 MP4",
            };

            // #1012 — the frame parameters (and so the stereo plan, which fixes the
            // writer's frame size) are resolved before any writer is created.
            var fp = BuildFractalParameters(opts, namedRegion);
            if (!CheckUserCode(frType, fp)) return 2;
            WarnIfNoPhysicalField(frType, fp);   // #2282
            var stereo = BatchStereo.For(frType, fp.Relief2DEnabled && fp.Relief2DRaymarch, fp.Lighting, outW, outH);
            int frameW = stereo?.FrameW ?? outW, frameH = stereo?.FrameH ?? outH;
            NoteIfStereoInert(frType, fp, stereo != null);
            if (stereo != null && loop != null)
            {
                Console.Error.WriteLine("batch: a Misiurewicz loop turns the frame in image space, which a stereo pair can't follow — drop --stereo.");
                return 2;
            }
            if (stereo != null && motion == VideoMotionKind.KenBurns)
            {
                // Ken-Burns pans ONE rendered frame in image space; a stereo pair /
                // depth map can't be panned that way, so hold the view instead.
                motion = VideoMotionKind.Hold;
                Console.WriteLine("  note     : Ken-Burns with stereo holds the view (a stereo frame can't be panned in image space).");
            }

            Console.WriteLine($"Batch video render");
            Console.WriteLine($"  fractal  : {frType}");
            Console.WriteLine($"  region   : {regionDispName ?? "(manual)"}");
            Console.WriteLine($"  center   : x={cx:G14} y={cy:G14}");
            Console.WriteLine($"  zoom     : {startZoom:G6} → {endZoom:G6}    iter: {iter}");
            Console.WriteLine($"  motion   : {motion}{(opts.VideoOrbitDegrees != 0 ? $" + orbit {opts.VideoOrbitDegrees:G4}°" : "")}");
            if (motionNote != null) Console.WriteLine($"  note     : {motionNote}");
            if (loop != null)
                Console.WriteLine($"  loop     : x{loop.Magnitude:G6} turning {loop.AngleDegrees:G4}° per cycle, {loop.Cycles} cycle(s) = x{loop.LoopZoom:G4} zoom, "
                                + (loop.Period > 0 ? $"palette back {loop.Period} iter/cycle" : "no palette shift"));
            Console.WriteLine($"  theme    : {opts.ThemeName}    quality: {quality.Name}");
            Console.WriteLine($"  size     : {outW}x{outH}    fps: {opts.VideoFps}    frames: {totalFrames}");
            if (stereo != null) Console.WriteLine($"  stereo   : {stereo.Describe()}");
            Console.WriteLine($"  encoder  : {losslessLabel}");
            Console.WriteLine($"  out video: {finalVideoPath}");
            Console.WriteLine($"  frames   : {pngFolder}");

            if (losslessPreset != null && !FfmpegEncoder.IsAvailable())
            {
                Console.Error.WriteLine(
                    "ffmpeg.exe not found in app folder, Tools\\, Resources\\, or PATH.");
                Console.Error.WriteLine(
                    "Lossless encoding requires ffmpeg. Use --lossless none for built-in MP4.");
                return 3;
            }

            // WMF MP4 writer used only when no lossless preset selected. The
            // concrete Media-Foundation Mp4Writer lives in the Windows-only
            // Rendering.D3D assembly, which the cross-platform exe cannot
            // reference; go through BatchVideoWriterFactoryHook (wired by
            // WindowsBootstrap on Windows, null elsewhere). Null → PNG
            // sequence + ffmpeg, which every platform can run.
            IVideoWriter? mp4 = null;
            if (losslessPreset == null)
            {
                try
                {
                    mp4 = BootstrapHooks.BatchVideoWriterFactoryHook?.Invoke(
                        finalVideoPath, frameW, frameH, opts.VideoFps);
                    if (mp4 == null)
                        Console.WriteLine("  MP4 writer unavailable; PNG sequence + ffmpeg.");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  MP4 writer unavailable ({ex.Message}); PNG sequence only.");
                }
            }

            Directory.CreateDirectory(pngFolder);

            // Post-FX from CLI flags (video has no preset — cfg = null).
            var (pfBrightness, pfContrast, pfAdaptive, pfGamma) = ResolvePostFx(opts, null);
            if (pfBrightness != 0 || pfContrast != 0 || pfAdaptive != 0 || pfGamma != 0)
                Console.WriteLine($"  post-fx  : brightness {pfBrightness}  contrast {pfContrast}  gamma {pfGamma}  adaptive {pfAdaptive}");

            // #1860 — the target's zoom past double comes from its log (startZoom / endZoom
            // hold double.MaxValue there); every other zoom as before.
            double logZ0 = LnZoom(startZoom, startZoom.Equals(targetZoom) ? targetZoomLog10 : double.NaN);
            double logZ1 = LnZoom(endZoom, endZoom.Equals(targetZoom) ? targetZoomLog10 : double.NaN);

            // 100-ns ticks between frames so Mp4Writer gets a monotonic clock.
            long ticksPerFrame = (long)(10_000_000L / Math.Max(opts.VideoFps, 1));

            // S6 (#408) — Relief 3D on the offline video loop (flat before). When any
            // --relief flag is set, each frame renders through the SAME composed
            // relief+froxel path a still export uses (PosterRenderer.RenderToPixels),
            // and ONE shared FroxelHistory is threaded across frames so animated fog
            // consumes the froxel temporal-reprojection seam (#468). b/c + view
            // transform + watermark still run below (RenderToPixels returns the
            // composed relief buffer BEFORE those). Relief off → the flat fast path,
            // byte-identical.
            FractalParameters? reliefFp = opts.Relief ? fp : null;
            var reliefHistory = opts.Relief
                ? new FracturingFog.Rendering.Lighting.FroxelHistory() : null;

            // #947 — per-frame family state. Sweep: Logistic pans its r-window,
            // AcidWarp advances its flow (morph on). Orbit (3D): the region
            // snapshot's generic camera azimuth is swept and re-applied, so it
            // works for every raymarch family without per-type code. Drift
            // (Julia / Phoenix / Glynn zoom): the interactive default constant
            // path, ticked once per output frame.
            double frameCx = cx;
            double acidFlow0 = fp.AcidWarpFlow;
            if (motion == VideoMotionKind.Sweep && frType == FractalType.AcidWarp)
                fp.AcidWarpMorph = true;   // blend adjacent patterns → smooth morph
            RegionFractalParams? orbitSnap = null;
            double orbitTheta0 = 0.0;
            if (opts.VideoOrbitDegrees != 0.0)
            {
                orbitSnap = FractalMotionCapabilities.MotionClass(frType) == FractalMotionClass.Raymarch3D
                    ? RegionFractalParams.CameraSnapshot(frType, fp) : null;
                if (orbitSnap?.Cam3DTheta is double th) orbitTheta0 = th;
                else
                {
                    orbitSnap = null;
                    Console.WriteLine($"  note     : --orbit ignored — {frType} has no generic 3D camera.");
                }
            }
            // #998 — a saved animation played across the frames: each frame sets
            // the animation's pose at that frame's time (f / fps), deterministic
            // and independent of the previous frame, like the scene renderer.
            FracturingFog.Abstractions.Animation.AnimationData? animation = null;
            if (!string.IsNullOrWhiteSpace(opts.AnimationName))
            {
                animation = FracturingFog.Models.AnimationLibrary.Instance.GetByName(opts.AnimationName)
                    ?? throw new InvalidOperationException($"Animation '{opts.AnimationName}' not found.");
                int bound = FracturingFog.Abstractions.Animation.AnimationDataExtensions.ApplyAt(animation, fp, 0.0);
                Console.WriteLine($"  animation: {animation.Name} ({bound} of {animation.Tracks.Count} track(s) apply to {frType})");
                if (animation.TargetFractalTypes.Count > 0 && !animation.TargetFractalTypes.Contains(frType))
                    Console.WriteLine($"  note     : '{animation.Name}' was authored for {string.Join(", ", animation.TargetFractalTypes)}.");
            }
            // #1432 — audio→param bindings (the region's, with --audio-bind laid over
            // them) driven from the --audio file, read at each frame's time.
            var audioDrive = BuildAudioDrive(opts, namedRegion, fp, frType);
            // The animation owns param motion: no default constant drift beside it.
            var drift = (motion == VideoMotionKind.Zoom && !opts.VideoNoDrift && animation == null && loop == null)
                ? FracturingFog.Abstractions.Animation.ConstantDriftResolver.TryBuild(
                    frType, fp, opts.VideoSeconds, motionRng)
                : null;
            if (drift != null) Console.WriteLine($"  drift    : {drift.Name} (disable with --no-drift)");
            // Hold / Ken-Burns render the fractal ONCE (safe for slow generators:
            // Flame, DLA, Buddhabrot); an orbit forces per-frame renders.
            bool singleRender = orbitSnap == null && animation == null && audioDrive == null
                && motion is VideoMotionKind.Hold or VideoMotionKind.KenBurns;
            if (animation != null && motion == VideoMotionKind.KenBurns)
                Console.WriteLine("  note     : Ken-Burns pans a single rendered frame; with --animation every frame re-renders, so the view holds.");
            var kenBurns = motion == VideoMotionKind.KenBurns ? KenBurnsPath.Random(motionRng) : default;
            uint[]? heldBase = null;

            double rayProgress0 = fp.BilliardRaysProgress;   // #1524
            void ApplyFrameState(double e, int frame)
            {
                if (animation != null)
                    FracturingFog.Abstractions.Animation.AnimationDataExtensions.ApplyAt(
                        animation, fp, frame / (double)Math.Max(opts.VideoFps, 1));
                audioDrive?.ApplyFrame(frame);   // #1432 — after the animation: audio wins on a shared setting
                // #1699 — the script clock: frame k is the still at --param MathPlaneScriptTime=k/fps
                // (#2217: MathPlane3DScriptTime for a Math Plane 3D scene).
                if (motion == VideoMotionKind.Script)
                    FracturingFog.Abstractions.Animation.SceneShotScript.SetTime(frType, fp, VideoMotionPlan.ScriptFrameTime(frame, opts.VideoFps));
                if (motion == VideoMotionKind.Sweep)
                {
                    if (frType == FractalType.Logistic)
                        frameCx = VideoMotionPlan.LogisticSweepX(cx, endZoom, e);
                    else if (frType == FractalType.AcidWarp)
                        fp.AcidWarpFlow = VideoMotionPlan.AcidWarpSweepFlow(acidFlow0, e);
                    else if (FractalMotionCapabilities.SupportsVideoRayReveal(frType))   // #1524 — at an even rate, not eased
                        fp.BilliardRaysProgress = VideoMotionPlan.RayRevealProgress(rayProgress0,
                            totalFrames <= 1 ? 1.0 : frame / (double)(totalFrames - 1));
                }
                if (orbitSnap != null)
                {
                    orbitSnap.Cam3DTheta = VideoMotionPlan.OrbitTheta(orbitTheta0, opts.VideoOrbitDegrees, e);
                    orbitSnap.ApplyTo(fp);
                }
            }

            // S3 (#568) — accumulation motion blur on the zoom video. MotionBlurSubframes
            // > 1 (with a positive shutter) averages that many sub-frames per output
            // frame, sampled across a shutter window of the inter-frame zoom step, so a
            // fast zoom reads as motion-blurred instead of strobing. Reuses the scene
            // controls (--motion-blur / --shutter). 1 sub-frame = the single-frame path
            // below (byte-identical). N× render cost.
            bool motionBlur = opts.MotionBlurSubframes > 1 && opts.ShutterFraction > 0.0
                && motion is VideoMotionKind.Zoom or VideoMotionKind.Dolly or VideoMotionKind.JuliaMorph;
            int mbSamples = Math.Max(2, opts.MotionBlurSubframes);
            double frameStep = totalFrames > 1 ? 1.0 / (totalFrames - 1) : 0.0;
            // True stereo renders the side-by-side pair per sub-frame, so it averages
            // at the frame size; every other mode averages the mono render.
            int renderN = stereo?.Kind == BatchStereoKind.True3D ? frameW * frameH : outW * outH;
            var mbAccum = motionBlur ? new MotionBlurAccumulator(renderN) : null;
            uint[]? mbBuffer = motionBlur ? new uint[renderN] : null;

            // Render one frame of the zoom at parametric time te (already eased) → zoom.
            // reliefHist is threaded only when supplied (froxel temporal seam); flat
            // frames ignore it.
            // S2 (#396) — the single-frame relief HDR beauty, captured into this
            // enclosing local when armed (null on the flat / motion-blur paths).
            float[]? zoomHdr = null;
            // #1012 — the last rendered frame's depth for the stereo post step (a 3D
            // calculator's published depth, or the Relief G-buffer capture).
            var frameDepth = new System.Runtime.CompilerServices.StrongBox<float[]?>();
            FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.ReliefAovBuffers? frameAov = null;
            bool reliefStereo = stereo?.Kind == BatchStereoKind.DepthRelief;
            uint[] RenderZoomFrame(double teLocal, FracturingFog.Rendering.Lighting.FroxelHistory? reliefHist, bool captureHdr)
            {
                if (loop != null) return RenderLoopFrame(teLocal);
                var (fz, fzl) = ZoomFromLn(logZ0 + (logZ1 - logZ0) * teLocal);   // #1860
                if (morph != null)
                {
                    // #1438 — this frame's own centre and depth, through the deep-centre route.
                    var pose = MorphPose(teLocal);
                    var dcm = pose.Centre.ToDeep();
                    (fz, fzl) = (pose.Zoom, PastDouble(pose.ZoomLog10));
                    deepCentre = dcm;
                    deepExact = pose.NeedsExactCentre ? pose.Centre : null;
                    limbRegion = null;
                    limbSource = LimbRegion(dcm, frType);
                    cx = frameCx = dcm.Re.X0;
                    cy = dcm.Im.X0;
                }
                if (reliefFp != null)
                {
                    var rreq = new PosterRequest
                    {
                        FractalType = frType, Width = outW, Height = outH,
                        CenterX = frameCx, CenterXLo = limbRegion?.CenterXLo ?? 0,
                        CenterX2 = limbRegion?.CenterX2 ?? 0, CenterX3 = limbRegion?.CenterX3 ?? 0,
                        CenterY = cy, CenterYLo = limbRegion?.CenterYLo ?? 0,
                        CenterY2 = limbRegion?.CenterY2 ?? 0, CenterY3 = limbRegion?.CenterY3 ?? 0,
                        CenterX4 = limbRegion?.CenterX4 ?? 0, CenterX5 = limbRegion?.CenterX5 ?? 0, CenterX6 = limbRegion?.CenterX6 ?? 0, CenterX7 = limbRegion?.CenterX7 ?? 0,
                        CenterY4 = limbRegion?.CenterY4 ?? 0, CenterY5 = limbRegion?.CenterY5 ?? 0, CenterY6 = limbRegion?.CenterY6 ?? 0, CenterY7 = limbRegion?.CenterY7 ?? 0,
                        Zoom = fz, ZoomLog10 = fzl, MaxIterations = iter,   // #1860
                        CenterExact = deepExact ?? limbRegion?.CentreExact,
                        ColorMap = theme, Quality = quality,
                        FractalParameters = reliefFp,
                        HistogramEq = pfAdaptive,               // HE lives on the calc, inside the request
                        FroxelHistory = reliefHist,             // #468 shared across frames
                        Path = string.Empty, Format = ImageFileFormat.Png,
                    };
                    if (deepCentre is { } rd && frameCx == cx)
                        rreq = WithCentre(rreq, rd);   // #1233 — all 8 limbs
                    if (captureHdr || reliefStereo)
                    {
                        var aov = FracturingFog.Imaging.ReliefDenoisePass.MakeCapture(reliefFp, outW, outH, captureHdr, captureGeom: reliefStereo);
                        var buf = PosterRenderer.RenderToPixels(rreq, CancellationToken.None, out _, out _, aov);
                        if (captureHdr) zoomHdr = aov?.HdrBeauty;
                        if (reliefStereo) frameAov = aov;
                        return buf;
                    }
                    return PosterRenderer.RenderToPixels(rreq, CancellationToken.None, out _, out _);
                }
                if (deepCentre is { } fd && frameCx == cx && frType == FractalType.Mandelbrot)
                    return RenderDeepMandelFrame(fd, outW, outH, fz, iter, theme, pfAdaptive, quality, fp.BlaTolerance,
                        FracturingFog.Rendering.AdaptiveAa.From(fp), fp.SolidRegionSkip, fp.SolidRegionAuto, fp,
                        deepExact, fzl);   // #1860
                return limbRegion != null && frameCx == cx
                    ? RenderRegionMandelFrame(limbRegion, outW, outH, fz, iter, theme, pfAdaptive, quality, fp.BlaTolerance,
                        FracturingFog.Rendering.AdaptiveAa.From(fp), fp.SolidRegionSkip, fp.SolidRegionAuto, fp, fzl)
                    : RenderOneFrame(frType, outW, outH, frameCx, cy, fz, iter, theme, quality, pfAdaptive,
                                     fp, limbSource, stereo, frameDepth, mathOverlay);
            }

            // #1438 — the flight's view at eased progress te; --reverse flies back up from the last layer.
            FracturingFog.Abstractions.Animation.View2DPose MorphPose(double te) => morph!.PoseAt(opts.VideoReverse ? 1.0 - te : te);

            // #1235 — one Misiurewicz-loop frame: the loop's first frame (centre on
            // the point, start zoom) turned and zoomed to loop time te.
            uint[] RenderLoopFrame(double teLocal)
            {
                var lsrc = limbSource ?? limbRegion;
                var lreq = new PosterRequest
                {
                    FractalType = frType, Width = outW, Height = outH,
                    CenterX = cx, CenterXLo = lsrc?.CenterXLo ?? 0, CenterX2 = lsrc?.CenterX2 ?? 0, CenterX3 = lsrc?.CenterX3 ?? 0,
                    CenterY = cy, CenterYLo = lsrc?.CenterYLo ?? 0, CenterY2 = lsrc?.CenterY2 ?? 0, CenterY3 = lsrc?.CenterY3 ?? 0,
                    CenterX4 = lsrc?.CenterX4 ?? 0, CenterX5 = lsrc?.CenterX5 ?? 0, CenterX6 = lsrc?.CenterX6 ?? 0, CenterX7 = lsrc?.CenterX7 ?? 0,
                    CenterY4 = lsrc?.CenterY4 ?? 0, CenterY5 = lsrc?.CenterY5 ?? 0, CenterY6 = lsrc?.CenterY6 ?? 0, CenterY7 = lsrc?.CenterY7 ?? 0,
                    Zoom = startZoom, MaxIterations = iter,
                    ColorMap = theme, Quality = quality,
                    FractalParameters = reliefFp ?? fp,
                    HistogramEq = pfAdaptive,
                    Path = string.Empty, Format = ImageFileFormat.Png,
                };
                if (deepCentre is { } ld) lreq = WithCentre(lreq, ld);
                // #1878 — past OD / double: the exact point and the start's log zoom.
                lreq = lreq with
                {
                    CenterExact = deepExact,
                    ZoomLog10 = startZoom.Equals(targetZoom) ? PastDouble(targetZoomLog10) : double.NaN,
                };
                return FracturingFog.Explore.MisiurewiczLoopRenderer.RenderFrame(lreq, loop!, teLocal, CancellationToken.None);
            }

            var progress = new ConsoleProgress("Frames");
            var sw = Stopwatch.StartNew();
            int framesWritten = 0;

            try
            {
                for (int f = 0; f < totalFrames; f++)
                {
                    // A loop runs linearly and stops one frame short of t = 1 (which
                    // is frame 0 again), so playback wraps seamlessly (#1235).
                    double t = loop != null ? (double)f / totalFrames
                             : totalFrames == 1 ? 1.0 : (double)f / (totalFrames - 1);
                    double te = loop != null ? t : VideoMotionPlan.SmoothStep(t);
                    var (frameZoom, frameZoomL10) = ZoomFromLn(logZ0 + (logZ1 - logZ0) * te);   // nominal (progress); #1860 log past double
                    if (morph != null) (frameZoom, frameZoomL10) = (MorphPose(te).Zoom, PastDouble(MorphPose(te).ZoomLog10));   // #1438
                    double eHold = VideoMotionPlan.SmootherStep(t);              // sweep / orbit / Ken-Burns

                    uint[] buffer;
                    zoomHdr = null;
                    WarpFrame(opts, f, opts.VideoFps);   // #523
                    if (opts.WarpRate != 0) heldBase = null;
                    if (singleRender)
                    {
                        // Render once, then hold or Ken-Burns the frame in image
                        // space — no recompute. Frame 0 is the full frame.
                        if (heldBase == null)
                        {
                            heldBase = RenderZoomFrame(0.0, reliefHistory, captureHdr: false);
                            // #1746 — Ken-Burns pans the one rendered frame, so the overlay is drawn on it
                            // once and pans with the picture.
                            if (mathOverlay != null && motion == VideoMotionKind.KenBurns)
                            {
                                if (stereo != null) mathOverlay.Skip("stereo frames are not drawn on");
                                else mathOverlay.Draw(heldBase, outW, outH, frType, fp, frameCx, cy, startZoom);
                            }
                        }
                        // #1012 — a True-stereo held frame is the pair (frame size).
                        buffer = new uint[heldBase.Length];
                        if (motion == VideoMotionKind.KenBurns)
                        {
                            var (rx, ry, rw, rh) = kenBurns.Rect(eHold, outW, outH);
                            FracturingFog.Abstractions.Imaging.ImageResampler
                                .ResampleRectBilinear(heldBase, outW, outH, rx, ry, rw, rh, buffer);
                        }
                        else Array.Copy(heldBase, buffer, buffer.Length);
                    }
                    else if (!motionBlur)
                    {
                        ApplyFrameState(eHold, f);
                        // S2 (#396) — capture HDR on the single-frame relief path when armed.
                        bool zoomWantHdr = ReliefHdrWanted(reliefFp,
                            opts.ViewTransform ?? FracturingFog.Imaging.ViewTransform.None, pfBrightness, pfContrast, pfGamma);
                        buffer = RenderZoomFrame(te, reliefHistory, zoomWantHdr);
                    }
                    else
                    {
                        // Average the shutter's sub-frames. The froxel temporal history
                        // advances once per OUTPUT frame (only the first sub-frame carries
                        // it) so accumulation motion blur doesn't over-blend the volume.
                        ApplyFrameState(eHold, f);
                        mbAccum!.Reset();
                        var samples = MotionBlurAccumulator.ShutterSamples(t, frameStep, opts.ShutterFraction, mbSamples);
                        for (int s = 0; s < samples.Length; s++)
                        {
                            double ts = samples[s].t;
                            double tse = ts * ts * (3.0 - 2.0 * ts);
                            var hist = (reliefFp != null && s == 0) ? reliefHistory : null;
                            mbAccum.Add(RenderZoomFrame(tse, hist, captureHdr: false), samples[s].weight);
                        }
                        mbAccum.Resolve(mbBuffer!);
                        buffer = mbBuffer!;
                    }

                    // Brightness/Contrast BGRA post-pass (parity with the
                    // interactive image); HE already baked in the frame render.
                    // True stereo renders the pair itself, so the grade runs at its size.
                    bool pairRendered = stereo?.Kind == BatchStereoKind.True3D && buffer.Length == frameW * frameH;
                    int gradeW = pairRendered ? frameW : outW, gradeH = pairRendered ? frameH : outH;
                    ApplyBrightnessContrast(buffer, gradeW * gradeH, pfBrightness, pfContrast, pfGamma);
                    // S2 (#389/#396) — view transform / tonemap, after b/c (poster order).
                    // zoomHdr non-null on the single-frame relief path when armed → the
                    // true-linear intermediate; else the plain 8-bit path.
                    ApplyViewTransform(buffer, gradeW * gradeH,
                        opts.ViewTransform ?? FracturingFog.Imaging.ViewTransform.None, opts.ViewExposureEv ?? 0.0,
                        motionBlur ? null : zoomHdr, gradeW, gradeH);

                    // #1746 — the pinned math overlay, last on the graded frame as the still draws
                    // it, with this frame's view (2D) or camera and depth (3D). A stereo frame is
                    // not drawn on, as live and the still.
                    if (mathOverlay != null && motion != VideoMotionKind.KenBurns)
                    {
                        if (stereo != null) mathOverlay.Skip("stereo frames are not drawn on");
                        else mathOverlay.Draw(buffer, outW, outH, frType, fp, frameCx, cy, frameZoom);
                    }

                    // #1012 — stereo, last on the graded frame as live: the Fake warp /
                    // autostereogram over this frame's depth, or a frame that must still
                    // be fitted to the stereo writer size.
                    if (stereo != null && !pairRendered)
                    {
                        var frameFx = fp.Lighting;
                        buffer = stereo.Kind == BatchStereoKind.True3D
                            ? stereo.FitToFrame(buffer, outW, outH)
                            : stereo.Finish(buffer, outW, outH, frameDepth.Value, frameAov, in frameFx);
                    }

                    // --watermark bakes the region/theme + program sub-line
                    // into every emitted frame so the WMF Mp4Writer path AND
                    // the PNG sequence both carry the watermark.
                    if (opts.Watermark)
                        ApplyWatermarkInPlace(buffer, frameW, frameH,
                            regionDispName ?? frType.ToString(),
                            opts.ThemeName);

                    if (mp4 != null)
                    {
                        try { mp4.WriteFrame(buffer, (long)f * ticksPerFrame); }
                        catch (Exception ex)
                        {
                            Console.WriteLine();
                            Console.WriteLine($"  MP4 write failed at frame {f}: {ex.Message}. PNG sequence continues.");
                            try { mp4.Dispose(); } catch { }
                            mp4 = null;
                        }
                    }

                    // ffmpeg image2 demuxer wants frames numbered starting at 1.
                    string framePath = Path.Combine(pngFolder,
                        string.Format(FrameNameFmt, f + 1));
                    ImageExport.SavePixelsToFile(
                        buffer, frameW, frameH, framePath, ImageFileFormat.Png,
                        watermarkText: "", fontColor: System.Drawing.Color.White, subText: "");

                    framesWritten++;
                    drift?.Tick(1.0 / opts.VideoFps);
                    progress.Report((double)(f + 1) / totalFrames,
                        $"frame {f + 1}/{totalFrames}  zoom {FracturingFog.ViewState.ZoomLog.Format(frameZoom, frameZoomL10, 4)}");
                }

                progress.Finish($"frames={framesWritten}  elapsed={sw.Elapsed.TotalSeconds:F1}s");
                if (mathOverlay != null)
                {
                    string flag = opts.MathOverlay3D != null ? BatchFlags.MathOverlay3D : BatchFlags.MathOverlay;
                    if (mathOverlay.FramesDrawn == 0)
                        Console.WriteLine($"  note    : {flag} was not drawn: {mathOverlay.SkipReason ?? "no frame could carry it"}");
                    else if (mathOverlay.SkipReason != null)
                        Console.WriteLine($"  note    : {flag} was drawn on {mathOverlay.FramesDrawn} frame(s); not on others: {mathOverlay.SkipReason}");
                    if (mathOverlay.FramesWithoutDepth > 0)
                        Console.WriteLine($"  note    : {flag}: {mathOverlay.FramesWithoutDepth} frame(s) had no depth (thin-lens depth of field), so hidden parts are not dimmed");
                }
            }
            finally
            {
                try { mp4?.Dispose(); } catch { }
            }

            // ── ffmpeg encode pass (lossless mode only) ──────────────────────
            if (losslessPreset != null)
            {
                Console.WriteLine($"Encoding {Path.GetFileName(finalVideoPath)} via ffmpeg ({losslessLabel})…");
                var encodeProgress = new ConsoleProgress("Encode");
                int lastFrame = 0;
                var encodeTask = FfmpegEncoder.EncodeAsync(
                    pngFolder, finalVideoPath, losslessPreset.Value,
                    fps: opts.VideoFps,
                    ct: CancellationToken.None,
                    onProgressLine: line =>
                    {
                        // ffmpeg stderr lines look like "frame=  123 fps= …".
                        int idx = line.IndexOf("frame=", StringComparison.OrdinalIgnoreCase);
                        if (idx < 0) return;
                        int start = idx + "frame=".Length;
                        int j = start;
                        while (j < line.Length && line[j] == ' ') j++;
                        int numStart = j;
                        while (j < line.Length && char.IsDigit(line[j])) j++;
                        if (j > numStart && int.TryParse(line.AsSpan(numStart, j - numStart), out int n))
                        {
                            lastFrame = n;
                            double frac = (double)Math.Min(n, totalFrames) / totalFrames;
                            encodeProgress.Report(frac, $"frame {n}/{totalFrames}");
                        }
                    });

                var (ok, log) = encodeTask.GetAwaiter().GetResult();
                if (ok)
                {
                    encodeProgress.Finish($"encoded {Path.GetFileName(finalVideoPath)} ({new FileInfo(finalVideoPath).Length / 1024:N0} KB)");
                }
                else
                {
                    encodeProgress.Finish("FAILED");
                    Console.Error.WriteLine("ffmpeg encode failed:");
                    Console.Error.WriteLine(TailLog(log, 2000));
                    return 4;
                }
            }

            // #1432 — mux the --audio file into the video (non-fatal: keep the silent one).
            if (!string.IsNullOrWhiteSpace(opts.AudioPath) && File.Exists(opts.AudioPath) && File.Exists(finalVideoPath))
            {
                string muxed = finalVideoPath + ".audio" + Path.GetExtension(finalVideoPath);
                var (mok, mlog) = FfmpegEncoder.MuxAudioAsync(finalVideoPath, opts.AudioPath!, muxed).GetAwaiter().GetResult();
                if (mok)
                {
                    try { File.Delete(finalVideoPath); File.Move(muxed, finalVideoPath); Console.WriteLine("  audio  : muxed"); }
                    catch (Exception ex) { Console.WriteLine($"  audio  : mux could not replace the video: {ex.Message}"); try { File.Delete(muxed); } catch { } }
                }
                else
                {
                    Console.WriteLine($"  audio  : mux failed, video kept silent: {TailLog(mlog, 300)}");
                    try { File.Delete(muxed); } catch { }
                }
            }

            // ── Cleanup ──────────────────────────────────────────────────────
            if (!opts.KeepFrames)
            {
                try { Directory.Delete(pngFolder, recursive: true); }
                catch (Exception ex)
                {
                    Console.WriteLine($"  Could not remove frame folder: {ex.Message}");
                }
            }

            Console.WriteLine($"Video saved:");
            if (File.Exists(finalVideoPath))
                Console.WriteLine($"  video  : {finalVideoPath}");
            if (Directory.Exists(pngFolder))
                Console.WriteLine($"  frames : {pngFolder}");
            return 0;
        }

        // #1432 — the audio drive for a video: null when there is no --audio, or no
        // enabled binding, or the file can't be analysed (each reported).
        private static FracturingFog.Abstractions.Animation.BatchAudioDrive? BuildAudioDrive(
            BatchOptions opts, FractalRegion? region, FractalParameters fp, FractalType frType)
        {
            // #1434 — an audio recipe preset lies between the region's bindings and
            // the --audio-bind ones; its side settings (e.g. Morph) apply to the params.
            var bindings = FracturingFog.Abstractions.Animation.BatchAudioDrive.Merge(
                FracturingFog.Abstractions.Animation.BatchAudioDrive.Merge(region?.AudioBindings, ResolveAudioPreset(opts, fp, frType)),
                opts.AudioBinds);
            if (string.IsNullOrWhiteSpace(opts.AudioPath))
            {
                if (bindings.Count > 0)
                    Console.WriteLine($"  audio    : {bindings.Count} binding(s) ({string.Join(", ", System.Linq.Enumerable.Select(bindings, b => b.ParamName))}) need --audio FILE; rendering their own values.");
                return null;
            }
            if (!File.Exists(opts.AudioPath))
                throw new InvalidOperationException($"--audio: file not found: {opts.AudioPath}");
            if (bindings.Count == 0)
            {
                Console.WriteLine($"  audio    : {opts.AudioPath} (no bindings to drive; muxed only)");
                return null;
            }
            var baked = AnalyseAudioFile(opts.AudioPath!);
            if (baked == null) return null;
            var skipped = new System.Collections.Generic.List<string>();
            var drive = FracturingFog.Abstractions.Animation.BatchAudioDrive.Create(fp, frType, baked, bindings, opts.VideoFps, skipped);
            foreach (var s in skipped) Console.WriteLine($"  audio    : skipped {s}");
            if (drive.Driven.Count == 0) return null;
            Console.WriteLine($"  audio    : {opts.AudioPath} drives {string.Join(", ", drive.Driven)}");
            return drive;
        }

        // #1432 / #1688 — analyse an --audio file once (reported on failure). An uncompressed
        // WAVE file is read in-process (no ffmpeg); anything else, or a WAVE encoding the
        // reader refuses, goes through ffmpeg.
        private static FracturingFog.Audio.OfflineAudioModulationSource? AnalyseAudioFile(string path)
        {
            var baked = FracturingFog.Audio.OfflineAudioAnalysis.AnalyzeWav(path, out string? wavError);
            string? ff = baked == null ? FfmpegEncoder.FindFfmpeg() : null;
            if (baked == null && ff != null) baked = FracturingFog.Audio.OfflineAudioAnalysis.AnalyzeFile(path, ff);
            if (baked == null)
                Console.WriteLine(ff == null
                    ? $"  audio    : '{path}' is not an uncompressed WAVE file{(wavError != null ? $" ({wavError})" : "")} and ffmpeg was not found — rendering the bindings' own values."
                    : $"  audio    : could not analyse '{path}' — rendering the bindings' own values.");
            return baked;
        }

        // #1688 — one slideshow leg's audio drive: the leg region's bindings, with
        // --audio-preset and --audio-bind laid over them, driven from the show's analysed
        // --audio. Null when the show has no audio or the leg drives nothing. The caller
        // feeds it the show's global frame index, so the music runs across legs.
        private static FracturingFog.Abstractions.Animation.BatchAudioDrive? BuildSlideshowLegAudioDrive(
            BatchOptions opts, FracturingFog.Audio.OfflineAudioModulationSource? showAudio,
            FractalRegion region, FractalParameters fp)
        {
            if (showAudio == null) return null;
            var bindings = FracturingFog.Abstractions.Animation.BatchAudioDrive.Merge(
                FracturingFog.Abstractions.Animation.BatchAudioDrive.Merge(region.AudioBindings,
                    ResolveAudioPreset(opts, fp, region.FractalType)),
                opts.AudioBinds);
            if (bindings.Count == 0) return null;
            var skipped = new System.Collections.Generic.List<string>();
            var drive = FracturingFog.Abstractions.Animation.BatchAudioDrive.Create(
                fp, region.FractalType, showAudio, bindings, opts.VideoFps > 0 ? opts.VideoFps : 30, skipped);
            foreach (var s in skipped) Console.WriteLine($"  audio     : {region.Name}: skipped {s}");
            if (drive.Driven.Count == 0) return null;
            Console.WriteLine($"  audio     : {region.Name} drives {string.Join(", ", drive.Driven)}");
            return drive;
        }

        // #1434 — the --audio-preset bindings this fractal can animate (null without the
        // flag); applies the preset's side settings to fp. An unknown name throws.
        internal static System.Collections.Generic.List<FracturingFog.Audio.AudioParamBinding>? ResolveAudioPreset(
            BatchOptions opts, FractalParameters fp, FractalType frType)
        {
            if (string.IsNullOrWhiteSpace(opts.AudioPresetName)) return null;
            var preset = FracturingFog.Audio.AudioRecipeLibrary.Find(opts.AudioPresetName)
                ?? throw new InvalidOperationException($"--audio-preset: no audio recipe named '{opts.AudioPresetName}'. Known: "
                    + string.Join(", ", System.Linq.Enumerable.Select(FracturingFog.Audio.AudioRecipeLibrary.All(), r => r.Name)));
            var bindings = preset.BindingsFor(frType);
            if (bindings.Count == 0)
            {
                Console.WriteLine($"  audio    : recipe '{preset.Name}' has no binding {frType} can animate; skipped.");
                return null;
            }
            var skipped = new System.Collections.Generic.List<string>();
            var set = FracturingFog.Audio.AudioRecipeLibrary.ApplySettings(preset, fp, skipped);
            Console.WriteLine($"  audio    : recipe '{preset.Name}' binds {string.Join(", ", System.Linq.Enumerable.Select(bindings, b => b.ParamName))}"
                + (set.Count > 0 ? $"; sets {string.Join(", ", set)}" : ""));
            foreach (var s in skipped) Console.WriteLine($"  audio    : recipe setting {s} skipped");
            return bindings;
        }

        private static string TailLog(string log, int maxChars)
        {
            if (string.IsNullOrEmpty(log)) return "(no output)";
            return log.Length <= maxChars ? log : "…" + log[^maxChars..];
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        // fp: per-family parameters (#947 — region snapshot + CLI; null = defaults).
        // limbs: region whose QD centre limbs ride along for deep non-Mandelbrot
        // zooms (CalcGen / TearDrop); null = double centre only.
        // #2198 — internal: --animcacheprobe checks the look-ahead cache's frames against it.
        internal static uint[] RenderOneFrame(
            FractalType frType, int w, int h,
            double cx, double cy, double zoom, int iter,
            IColorMap theme, QualityPreset quality, int adaptive = 0,
            FractalParameters? fp = null, FractalRegion? limbs = null,
            BatchStereo? stereo = null, System.Runtime.CompilerServices.StrongBox<float[]?>? depthOut = null,
            MathOverlayFrames? overlay = null)
        {
            fp ??= new FractalParameters();
            IFractalCalculator? alt = PosterRenderer.BuildCaptureCalculator(new PosterRequest
            {
                FractalType = frType,
                Width = w,
                Height = h,
                CenterX = cx,
                CenterXLo = limbs?.CenterXLo ?? 0, CenterX2 = limbs?.CenterX2 ?? 0, CenterX3 = limbs?.CenterX3 ?? 0,
                CenterY = cy,
                CenterYLo = limbs?.CenterYLo ?? 0, CenterY2 = limbs?.CenterY2 ?? 0, CenterY3 = limbs?.CenterY3 ?? 0,
                CenterX4 = limbs?.CenterX4 ?? 0, CenterX5 = limbs?.CenterX5 ?? 0, CenterX6 = limbs?.CenterX6 ?? 0, CenterX7 = limbs?.CenterX7 ?? 0,
                CenterY4 = limbs?.CenterY4 ?? 0, CenterY5 = limbs?.CenterY5 ?? 0, CenterY6 = limbs?.CenterY6 ?? 0, CenterY7 = limbs?.CenterY7 ?? 0,
                Zoom = zoom,
                MaxIterations = iter,
                Quality = quality,
                ColorMap = theme,
                FractalParameters = fp,
            });
            // Only Mandelbrot legitimately has no capture calculator (it renders
            // below). Anything else used to fall through and silently render a
            // Mandelbrot — fail loudly instead (#947).
            if (alt == null && frType != FractalType.Mandelbrot)
                throw new NotSupportedException($"No offline calculator for fractal type {frType}.");

            if (alt != null)
            {
                // #1012 — True stereo on a 3D raymarcher: both eye renders; the
                // frame is the side-by-side pair (graded downstream at its size).
                if (stereo?.Kind == BatchStereoKind.True3D)
                {
                    var tfx = fp.Lighting;
                    var pair = StereoRender.RenderTrueStereo(alt, in tfx, CancellationToken.None);
                    if (pair != null)
                    {
                        var (pw, ph) = StereoRender.OutputDims(w, h, tfx.StereoLayout);
                        PaletteWarp.Turn(pair, pw * ph, theme, frType, fp);   // #523
                        CompositeInteriorAlpha(pair, pw, ph, theme, fp);
                        ApplyMoire(pair, pw, ph, fp, cx, cy, zoom);   // #1488
                        return pair;
                    }
                }
                // #145: escape-time alt calculators equalize through the shared
                // HistogramEqualizer core just like Mandelbrot; non-escape-time
                // families don't implement the capability and carry no HE.
                // Brightness/contrast still apply downstream on the buffer.
                overlay?.BeforeCalculate(alt);   // #1746 — a 3D overlay asks for depth
                alt.Calculate(CancellationToken.None);
                overlay?.AfterCalculate(alt);    // #1746 — this unjittered sample's camera + depth
                // #1344 — the quality preset's sub-pixel AA, as the live view runs it;
                // #1381 — adaptive contrast per sample, before the average.
                var altSs = alt.SupportsZoomPan
                    ? FracturingFog.Rendering.Supersampling.AccumulateAlt(alt, quality.AaSamples, CancellationToken.None, adaptive)
                    : default;
                NoteGpuRoute(alt);   // #1173-M
                // #1012 — the depth a 3D raymarcher published (Fake / autostereogram).
                if (depthOut != null) depthOut.Value = (alt as IDepthAovSource)?.DepthBuffer;
                FracturingFog.Rendering.Supersampling.FinishHistogramEq(alt, in altSs, adaptive);
                var altBuf = CopyBuffer(alt.ColorBuffer, w, h);
                PaletteWarp.Turn(altBuf, w * h, theme, frType, fp);   // #523
                CompositeInteriorAlpha(altBuf, w, h, theme, fp);
                ApplyMoire(altBuf, w, h, fp, cx, cy, zoom);   // #1488
                return altBuf;
            }

            var calc = new MandelbrotCalculator(w, h)
            {
                CenterX = cx,
                CenterY = cy,
                Zoom = zoom,
                MaxIterations = iter,
                ColorMap = CategoryThemes.With(theme, fp),   // #2267
                Quality = quality,
                BlaTolerance = fp.BlaTolerance,   // #1275
                SolidRegionSkip = fp.SolidRegionSkip,   // #1343
                SolidRegionAuto = fp.SolidRegionAuto,   // #1394
                LaMode = fp.DeepLa,                     // #1629
                InteriorAlpha = fp.InteriorAlpha,       // #1283: --interior-alpha reaches video frames too
            };
            FracturingFog.Rendering.HeadlessGpu.Attach(calc);   // #1611 — batch on the GPU
            calc.Calculate(CancellationToken.None);
            NoteGpuRoute(calc);
            var ss = FracturingFog.Rendering.Supersampling.AccumulateMandelbrot(calc, quality.AaSamples,
                FracturingFog.Rendering.AdaptiveAa.From(fp), CancellationToken.None, adaptive);   // #1344, #1381
            FracturingFog.Rendering.Supersampling.FinishHistogramEq(calc, in ss, adaptive);
            FracturingFog.Rendering.Lighting.ScreenSpacePost.ApplySsao2D(calc, fp);   // #1448
            var buf = CopyBuffer(calc.ColorBuffer, w, h);
            PaletteWarp.Turn(buf, w * h, theme, FractalType.Mandelbrot, fp);   // #523
            CompositeInteriorAlpha(buf, w, h, theme, fp);
            ApplyMoire(buf, w, h, fp, cx, cy, zoom);   // #1488
            return buf;
        }

        // #1173-M — when a calculator was asked for the GPU but rendered on the
        // CPU, say why on stderr, once per distinct reason (a video would
        // otherwise repeat it every frame). Headless runs have no HUD, and a
        // silent fallback is how #1164 went unnoticed.
        private static string? s_lastGpuNote;

        private static void NoteGpuRoute(object? calc)
        {
            // #1640 — the device was never opened for this view.
            if (FracturingFog.Rendering.HeadlessGpu.LastNotOpened is { } notOpened)
            {
                if (notOpened == s_lastGpuNote) return;
                s_lastGpuNote = notOpened;
                Console.Error.WriteLine($"batch: GPU not opened, rendering on the CPU: {notOpened}");
                return;
            }
            if (calc is not FracturingFog.Render.IGpuRouteSource src) return;
            var route = src.LastGpuRoute;
            if (route.State != FracturingFog.Render.GpuRouteState.CpuFallback) return;
            string note = route.Detail ?? route.Reason ?? "unknown reason";
            if (note == s_lastGpuNote) return;
            s_lastGpuNote = note;
            Console.Error.WriteLine($"batch: GPU not used, rendering on the CPU: {note}");
        }

        // True when every pixel in the buffer is opaque black (0xFF000000).
        // Used by the batch slideshow loop to drop region/theme combinations
        // that render as a hole (full in-set under a black-in-set palette,
        // or insufficient iter depth at extreme zoom).
        // #22 — slideshow parity with the interactive SlideshowEngine (#437): a leg
        // frame is blank when one colour covers ≥ 99.5 % of it (any flat colour,
        // not only black, and a few stray pixels don't count).
        private static bool IsSolidFrame(uint[] pixels, int n)
            => FracturingFog.Slideshow.SolidFrame.IsEffectivelySolid(pixels, n);

        // #22 — the region's theme pool as the interactive slideshow builds it: the
        // themes suited to the region's zoom (ColorPalette.GetPaletteNamesForZoom),
        // narrowed by the preset's included themes; an include list that matches
        // none of them is ignored (ApplyThemeFilter's rule).
        private static System.Collections.Generic.List<string> SlideshowThemesForZoom(
            double zoom, System.Collections.Generic.HashSet<string>? included)
        {
            var forZoom = FracturingFog.Models.ColorPalette.GetPaletteNamesForZoom(zoom);
            if (included == null) return forZoom;
            var filtered = forZoom.FindAll(included.Contains);
            return filtered.Count > 0 ? filtered : forZoom;
        }

        // #22 — the region's iteration count as the interactive slideshow uses it:
        // the saved count, else the quality preset's zoom formula (batch used a
        // flat 1000). A Mandelbrot region that renders fully in-set at that count
        // (#437 / #1267: every theme would be one flat colour) is raised once per
        // run to a count at which pixels escape. Cached per region.
        private static int SlideshowIterations(FractalRegion region,
            System.Collections.Generic.Dictionary<string, int> cache)
        {
            if (cache.TryGetValue(region.Name, out int cached)) return cached;
            var quality = region.QualityPreset ?? QualityPreset.Standard;
            int iters = region.Iterations > 0 ? region.Iterations : quality.ComputeIterations(region.Zoom);
            if (region.FractalType == FractalType.Mandelbrot)
            {
                try
                {
                    var probe = new MandelbrotCalculator(96, 54)
                    {
                        CenterX = region.CenterX, CenterXLo = region.CenterXLo,
                        CenterX2 = region.CenterX2, CenterX3 = region.CenterX3,
                        CenterY = region.CenterY, CenterYLo = region.CenterYLo,
                        CenterY2 = region.CenterY2, CenterY3 = region.CenterY3,
                        CenterX4 = region.CenterX4, CenterX5 = region.CenterX5, CenterX6 = region.CenterX6, CenterX7 = region.CenterX7,
                        CenterY4 = region.CenterY4, CenterY5 = region.CenterY5, CenterY6 = region.CenterY6, CenterY7 = region.CenterY7,
                        Zoom = region.Zoom, MaxIterations = iters,
                        ColorMap = new HsvPalette(), Quality = quality,
                    };
                    probe.Calculate(CancellationToken.None);
                    if (IterationRescue.IsAllInSet(probe))
                    {
                        int found = IterationRescue.FindEscapingIterations(probe, IterationRescue.Ceiling, CancellationToken.None);
                        if (found > iters)
                        {
                            Console.WriteLine($"  note      : {region.Name} is in-set at {iters} iterations; using {found}");
                            iters = found;
                        }
                    }
                }
                catch { /* keep the formula count */ }
            }
            cache[region.Name] = iters;
            return iters;
        }

        // #22 / #434 — a random theme for a slideshow slot, of a kind that suits the
        // region's fractal type (the interactive SlideshowEngine.GenerateRandomTheme).
        private static (string Name, IColorMap Map) RandomSlideshowTheme(
            FractalRegion region, Random rng, bool experimental)
        {
            var kinds = FracturingFog.Imaging.RandomThemeGenerator.KindsFor(FractalCapabilityMap.For(region.FractalType));
            var kind = kinds[rng.Next(kinds.Length)];
            var def = FracturingFog.Imaging.RandomThemeGenerator.Generate(
                kind, rng.Next(1, int.MaxValue), experimental, name: $"Random {kind}");
            var map = HostColorThemeService.BuildColorMap(def) ?? ResolveTheme("HSV");
            return (def.Name, map);
        }

        // Default interior-alpha params for the headless video / slideshow paths.
        // Neither leg threads the interactive Interior(2D) knobs, so the composite
        // runs against the canonical default state (Checkerboard backdrop) — the
        // same thing the on-screen present shows a user who never touched them.
        private static readonly FractalParameters s_defaultInteriorFp = new();

        // #96 / F10.5 parity for headless video + slideshow frames. The D3D
        // present ignores alpha (always opaque) and composites authored
        // translucency — translucent-interior themes (InSetColor.A < 255, e.g.
        // Cuba Vacation) and per-colour-stop exterior alpha — over the theme's
        // Interior2DBackground. The image path already gets this through
        // PosterRenderer; the raw-calculator video/slideshow frames did not, so
        // a translucent theme exported straight alpha (flattened to black by the
        // encoder) instead of matching the window. Opaque themes are a no-op
        // (the compositor's gate early-returns), so this is byte-identical for
        // the common case.
        // #523 — --warp / --warp-rate: the phase of a sequence's frame.
        private static void WarpFrame(BatchOptions opts, int frame, int fps)
        {
            if (opts.WarpRate != 0) PaletteWarp.Set(PaletteWarp.At(opts.Warp, opts.WarpRate, frame / (double)Math.Max(1, fps)));
        }

        private static void CompositeInteriorAlpha(
            uint[] buf, int w, int h, IColorMap? theme, FractalParameters? fp = null)
        {
            Interior2DBackgroundCompositor.Composite(
                buf, buf, w, h, fp ?? s_defaultInteriorFp,
                theme?.InSetColor ?? 0xFF000000u,
                alphaPreview: false, srcAlreadyProcessed: false);
        }

        // #1488 — the coprime moiré layer, after the interior composite as on the live
        // and poster paths. No-op without parameters or at strength 0.
        private static void ApplyMoire(uint[] buf, int w, int h, FractalParameters? fp,
            double cx = double.NaN, double cy = double.NaN, double zoom = double.NaN)
        {
            if (fp == null) return;
            var fx = fp.Lighting;
            FracturingFog.Rendering.CoprimeMoire.Apply(buf, w, h, in fx, cx, cy, zoom);   // #1633 view for the anchor
        }

        private static uint[] CopyBuffer(uint[] src, int w, int h)
        {
            int n = w * h;
            if (src.Length == n) return (uint[])src.Clone();
            var dst = new uint[n];
            Array.Copy(src, dst, Math.Min(src.Length, n));
            return dst;
        }

        // ── Post-FX (parity with interactive ViewState post-processing) ────────

        // Number of frames a cross-fade of <paramref name="fadeMs"/> spans at
        // <paramref name="fps"/>. Mirrors the interactive fade's wall-clock
        // duration (the fade ms floor of 50 matches SlideshowEngine); minimum
        // two frames so a fade is never a single hard-cut frame.
        private static int FadeFrames(int fadeMs, int fps)
            => Math.Max(2, (int)Math.Round(Math.Max(50, fadeMs) / 1000.0 * fps));

        // Resolve effective brightness / contrast / adaptive(HE) values.
        // CLI flags (when present) override the named preset's PostFx block;
        // a null flag falls back to the preset (Image/Video pass cfg = null,
        // so they read the flags only). Clamped to the interactive ranges.
        // Apply a per-light --lightN-* override (roadmap S8, #404) onto a light,
        // field by field. Unset (null) fields keep the light's current value.
        private static void ApplyLightOverride(ref DirectionalLight d, BatchLightOverride o)
        {
            if (!o.HasAny) return;
            if (o.Type.HasValue)         d.Type = o.Type.Value;
            if (o.Intensity.HasValue)    d.Intensity = o.Intensity.Value;
            if (o.Theta.HasValue)        d.Theta = o.Theta.Value;
            if (o.Phi.HasValue)          d.Phi = o.Phi.Value;
            if (o.PosX.HasValue)         d.PosX = o.PosX.Value;
            if (o.PosY.HasValue)         d.PosY = o.PosY.Value;
            if (o.PosZ.HasValue)         d.PosZ = o.PosZ.Value;
            if (o.Range.HasValue)        d.Range = o.Range.Value;
            if (o.SpotInnerDeg.HasValue) d.SpotInnerDeg = o.SpotInnerDeg.Value;
            if (o.SpotOuterDeg.HasValue) d.SpotOuterDeg = o.SpotOuterDeg.Value;
            if (o.Color.HasValue)        d.Color = o.Color.Value;
            if (o.AreaAngularRadius.HasValue) d.AreaAngularRadius = o.AreaAngularRadius.Value;
        }

        private static (int brightness, int contrast, int adaptive, int gamma) ResolvePostFx(
            BatchOptions opts, FracturingFog.Models.SlideshowConfig? cfg)
        {
            int b = opts.Brightness ?? ReadPostFxValue(cfg, "Brightness", 0);
            int c = opts.Contrast   ?? ReadPostFxValue(cfg, "Contrast", 0);
            int a = opts.Adaptive   ?? ReadPostFxValue(cfg, "HistogramEq", 0);
            int g = opts.Gamma      ?? ReadPostFxValue(cfg, "Gamma", 0);   // #2290
            return (Math.Clamp(b, -100, 100), Math.Clamp(c, -100, 100), Math.Clamp(a, 0, 100), Math.Clamp(g, -100, 100));
        }

        private static int ReadPostFxValue(
            FracturingFog.Models.SlideshowConfig? cfg, string key, int fallback)
        {
            var pf = cfg?.PostFx;
            if (pf == null || !pf.Enabled || pf.Values == null) return fallback;
            return pf.Values.TryGetValue(key, out double v) ? (int)Math.Round(v) : fallback;
        }

        // In-place brightness/contrast BGRA post-pass. Same math as
        // FractalRenderHost.UploadProcessedBuffer so batch output matches the
        // interactive image: contrast pivots around mid-grey (127.5), then
        // brightness offsets in 0..255 space.
        // S2 (#389) — output-stage view transform / tonemap on a video / slideshow
        // frame, layered on the brightness/contrast pass exactly as the poster path
        // (PosterRenderer) does, so an offline video frame matches a still export.
        // None short-circuits (byte-identical); exposure is only honoured with a
        // transform selected (mirrors ViewTransformOps.Apply + the poster gate).
        // S2 (#396) — true when an offline relief frame should capture its pre-clamp
        // HDR beauty so the view transform tonemaps real headroom (the same
        // producer→consumer path the poster + live paths use). Gated exactly like
        // those: a transform selected, a NEUTRAL b/c grade (b/c is applied to the
        // 8-bit frame BEFORE the transform), a relief-RAYMARCH scene, and denoise off
        // (the HDR plane is pre-denoise, so a guided denoise keeps the 8-bit tonemap).
        private static bool ReliefHdrWanted(
            FractalParameters? reliefFp, FracturingFog.Imaging.ViewTransform vt, int brightness, int contrast, int gamma)
            => vt != FracturingFog.Imaging.ViewTransform.None
               && brightness == 0 && contrast == 0 && gamma == 0   // #2290: the live gate (liveNeutralGrade) checks gamma too
               && reliefFp is { Relief2DEnabled: true, Relief2DRaymarch: true }
               && !FracturingFog.Imaging.ReliefDenoisePass.Enabled(reliefFp);
               // S12 (#655/#652) — froxel-in-HDR: the froxel post-pass now composites its
               // volume into the captured HDR beauty too, so froxel fog survives the tonemap
               // and HDR capture is no longer gated off under froxel.

        // S2 (#396) — when a captured relief HDR beauty is supplied, tonemap the
        // true-linear intermediate (FromHdrByteScale) so highlights above 1.0 survive
        // instead of the clamped 8-bit buffer; a no-HDR pixel decodes the fallback and
        // matches the 8-bit path byte-for-byte. hdrBeauty null → the plain 8-bit path.
        private static void ApplyViewTransform(uint[] buf, int n, FracturingFog.Imaging.ViewTransform vt,
            double exposureEv, float[]? hdrBeauty = null, int w = 0, int h = 0)
        {
            if (vt == FracturingFog.Imaging.ViewTransform.None) return;
            if (hdrBeauty != null && w > 0 && h > 0 && hdrBeauty.Length == (long)w * h * 3)
            {
                var tone = FracturingFog.Imaging.LinearFloatImage
                    .FromHdrByteScale(hdrBeauty, buf, w, h)
                    .ApplyViewTransform(vt, (float)exposureEv)
                    .ToBgra();
                Array.Copy(tone, buf, Math.Min(buf.Length, tone.Length));
            }
            else
                ViewTransformOps.Apply(buf, n, vt, (float)exposureEv);
        }

        // #2290 — gamma (the live Gamma slider) runs last, through the same LUT as the
        // live upload pass and the poster (PosterRenderer.GammaLut).
        private static void ApplyBrightnessContrast(uint[] buf, int n, int brightness, int contrast, int gamma)
        {
            if (brightness == 0 && contrast == 0 && gamma == 0) return;
            float contrastFactor = 1f + contrast / 100f;
            float brightnessOffset255 = brightness / 100f * 255f;
            byte[]? lut = gamma != 0 ? FracturingFog.Imaging.PosterRenderer.GammaLut(gamma) : null;
            int len = Math.Min(n, buf.Length);
            for (int i = 0; i < len; i++)
            {
                uint p = buf[i];
                float r = (p >> 16) & 0xFF;
                float g = (p >> 8) & 0xFF;
                float b = p & 0xFF;
                r = (r - 127.5f) * contrastFactor + 127.5f + brightnessOffset255;
                g = (g - 127.5f) * contrastFactor + 127.5f + brightnessOffset255;
                b = (b - 127.5f) * contrastFactor + 127.5f + brightnessOffset255;
                byte R = (byte)Math.Clamp(r, 0f, 255f);
                byte G = (byte)Math.Clamp(g, 0f, 255f);
                byte B = (byte)Math.Clamp(b, 0f, 255f);
                if (lut != null) { R = lut[R]; G = lut[G]; B = lut[B]; }
                buf[i] = 0xFF000000u | ((uint)R << 16) | ((uint)G << 8) | B;
            }
        }

        // Render one Mandelbrot frame for a region at an arbitrary zoom, honouring
        // the region's full-precision centre limbs + quality. Adaptive HE (when
        // > 0) is applied on the calculator before the buffer is copied out.
        // Shared by the video-slideshow leg loop (many zoom frames per region).
        private static uint[] RenderRegionMandelFrame(
            FractalRegion region, int w, int h, double zoom, int iter, IColorMap theme, int adaptive,
            QualityPreset? quality = null, double blaTolerance = FracturingFog.FFMath.BlaTable.DefaultEpsilon,
            FracturingFog.Rendering.AdaptiveAa? aa = null, bool solidRegionSkip = false, bool solidRegionAuto = true,
            FractalParameters? moireFp = null, double zoomLog10 = double.NaN)
        {
            var calc = new MandelbrotCalculator(w, h)
            {
                BlaTolerance = blaTolerance,   // #1275
                SolidRegionSkip = solidRegionSkip,   // #1343
                SolidRegionAuto = solidRegionAuto,   // #1394
                LaMode = moireFp?.DeepLa ?? DeepLaMode.Auto,   // #1629
                InteriorAlpha = moireFp?.InteriorAlpha ?? 255,   // #1283
                CenterX = region.CenterX, CenterXLo = region.CenterXLo,
                CenterX2 = region.CenterX2, CenterX3 = region.CenterX3,
                CenterY = region.CenterY, CenterYLo = region.CenterYLo,
                CenterY2 = region.CenterY2, CenterY3 = region.CenterY3,
                CenterX4 = region.CenterX4, CenterX5 = region.CenterX5, CenterX6 = region.CenterX6, CenterX7 = region.CenterX7,
                CenterY4 = region.CenterY4, CenterY5 = region.CenterY5, CenterY6 = region.CenterY6, CenterY7 = region.CenterY7,
                Zoom = zoom,
                MaxIterations = iter,
                ColorMap = CategoryThemes.With(theme, moireFp),   // #2267
                Quality = quality ?? region.QualityPreset ?? QualityPreset.Standard,
            };
            calc.SetDepth(region.CentreExact, zoomLog10);   // #1860: past OD / double
            FracturingFog.Rendering.HeadlessGpu.Attach(calc);   // #1611 — batch on the GPU
            calc.Calculate(CancellationToken.None);
            NoteGpuRoute(calc);
            var ss = FracturingFog.Rendering.Supersampling.AccumulateMandelbrot(calc, calc.Quality.AaSamples,
                aa ?? FracturingFog.Rendering.AdaptiveAa.Off, CancellationToken.None, adaptive);   // #1344, #1381
            FracturingFog.Rendering.Supersampling.FinishHistogramEq(calc, in ss, adaptive);
            FracturingFog.Rendering.Lighting.ScreenSpacePost.ApplySsao2D(calc, moireFp);   // #1448
            var buf = CopyBuffer(calc.ColorBuffer, w, h);
            PaletteWarp.Turn(buf, w * h, theme, FractalType.Mandelbrot, moireFp);   // #523
            CompositeInteriorAlpha(buf, w, h, theme, moireFp);
            ApplyMoire(buf, w, h, moireFp, region.CenterX, region.CenterY, zoom);   // #1488
            return buf;
        }

        // #948 — one frame of ANY region type. Mandelbrot keeps its dedicated
        // full-precision path; every other family renders through the offline
        // capture calculator with the region's per-family params (fp) and QD
        // centre limbs. centerXOverride = Logistic sweep (drops the limbs).
        private static uint[] RenderRegionFrame(
            FractalRegion region, FractalParameters fp, int w, int h, double zoom, int iter,
            IColorMap theme, int adaptive, double? centerXOverride = null, double zoomLog10 = double.NaN)
        {
            if (region.FractalType == FractalType.Mandelbrot && centerXOverride == null)
                return RenderRegionMandelFrame(region, w, h, zoom, iter, theme, adaptive, blaTolerance: fp.BlaTolerance,
                    aa: FracturingFog.Rendering.AdaptiveAa.From(fp), solidRegionSkip: fp.SolidRegionSkip, solidRegionAuto: fp.SolidRegionAuto, moireFp: fp,
                    zoomLog10: zoomLog10);   // #1860
            return RenderOneFrame(region.FractalType, w, h,
                centerXOverride ?? region.CenterX, region.CenterY, zoom, iter, theme,
                region.QualityPreset ?? QualityPreset.Standard, adaptive,
                fp, centerXOverride == null ? region : null);
        }

        // S6 (#408 / #468) — Relief 3D frame for a slideshow leg. Renders the
        // region+theme through the SAME composed relief+froxel path a still
        // export uses (PosterRenderer.RenderToPixels), carrying the region's
        // extended-precision centre limbs so deep regions land correctly. The
        // shared FroxelHistory (when supplied) is threaded across frames so the
        // froxel temporal-reprojection seam animates; pass null on the throwaway
        // sub-renders of a cross-fade so temporal accumulation stays coherent
        // along the dominant theme timeline. Post-fx b/c + view transform +
        // watermark run in the caller (RenderToPixels returns the composed
        // relief buffer BEFORE those), exactly like the video loop.
        private static uint[] RenderReliefRegionFrame(
            FractalRegion region, int w, int h, double zoom, int iter,
            IColorMap theme, int adaptive, FractalParameters reliefFp,
            FracturingFog.Rendering.Lighting.FroxelHistory? history,
            QualityPreset? quality = null)
            => RenderReliefRegionFrame(region, w, h, zoom, iter, theme, adaptive, reliefFp,
                history, captureHdr: false, out _, quality);

        // S2 (#396) — as above, but with an optional HDR-beauty capture: when
        // <paramref name="captureHdr"/> is set the relief render fills the pre-clamp
        // linear beauty into <paramref name="hdrBeauty"/> so the caller's view
        // transform tonemaps the true-linear intermediate. Off → hdrBeauty null and
        // the GPU fast path is kept (byte-identical), exactly like the 10-arg overload.
        private static uint[] RenderReliefRegionFrame(
            FractalRegion region, int w, int h, double zoom, int iter,
            IColorMap theme, int adaptive, FractalParameters reliefFp,
            FracturingFog.Rendering.Lighting.FroxelHistory? history,
            bool captureHdr, out float[]? hdrBeauty,
            QualityPreset? quality = null)
        {
            var rreq = new PosterRequest
            {
                FractalType = region.FractalType, Width = w, Height = h,   // #948 — any 2D type
                CenterX = region.CenterX, CenterXLo = region.CenterXLo,
                CenterX2 = region.CenterX2, CenterX3 = region.CenterX3,
                CenterY = region.CenterY, CenterYLo = region.CenterYLo,
                CenterY2 = region.CenterY2, CenterY3 = region.CenterY3,
                CenterX4 = region.CenterX4, CenterX5 = region.CenterX5, CenterX6 = region.CenterX6, CenterX7 = region.CenterX7,
                CenterY4 = region.CenterY4, CenterY5 = region.CenterY5, CenterY6 = region.CenterY6, CenterY7 = region.CenterY7,
                Zoom = zoom, MaxIterations = iter,
                ColorMap = theme,
                Quality = quality ?? region.QualityPreset ?? QualityPreset.Standard,
                FractalParameters = reliefFp,
                HistogramEq = adaptive,                 // HE lives on the calc, inside the request
                FroxelHistory = history,                // #468 shared across frames (null on fade sub-renders)
                Path = string.Empty, Format = ImageFileFormat.Png,
            };
            if (captureHdr)
            {
                var aov = FracturingFog.Imaging.ReliefDenoisePass.MakeCapture(reliefFp, w, h, captureHdr: true);
                var buf = PosterRenderer.RenderToPixels(rreq, CancellationToken.None, out _, out _, aov);
                hdrBeauty = aov?.HdrBeauty;
                return buf;
            }
            hdrBeauty = null;
            return PosterRenderer.RenderToPixels(rreq, CancellationToken.None, out _, out _);
        }

        // Cross-fade helper: write `fadeFrames` blended frames from `from` to
        // `to` into the PNG sequence, honouring the total frame budget. Returns
        // the number of frames written. Shared by region + theme boundary fades.
        private static int WriteCrossFade(
            PngSequenceWriter pngWriter, uint[] from, uint[] to, int n,
            int fadeFrames, int budgetRemaining)
        {
            if (from.Length != to.Length) return 0;
            var blend = new uint[to.Length];
            int written = 0;
            for (int s = 1; s <= fadeFrames && written < budgetRemaining; s++)
            {
                float a = s / (float)fadeFrames;
                float ia = 1f - a;
                for (int i = 0; i < n; i++)
                {
                    uint o = from[i], nw = to[i];
                    byte rB = (byte)(((o >> 16) & 0xFF) * ia + ((nw >> 16) & 0xFF) * a);
                    byte gB = (byte)(((o >> 8) & 0xFF) * ia + ((nw >> 8) & 0xFF) * a);
                    byte bB = (byte)((o & 0xFF) * ia + (nw & 0xFF) * a);
                    blend[i] = 0xFF000000u | ((uint)rB << 16) | ((uint)gB << 8) | bB;
                }
                pngWriter.WriteFrame(blend);
                written++;
            }
            return written;
        }

        // In-memory per-pixel lerp `from`→`to` at weight `a` (0..1). Used by the
        // concurrent theme cross-fade so the blended frame can still be zoomed,
        // post-processed, and watermarked before it is written.
        private static uint[] BlendFrames(uint[] from, uint[] to, float a, int n)
        {
            var outb = new uint[to.Length];
            float ia = 1f - a;
            int len = Math.Min(n, Math.Min(from.Length, to.Length));
            for (int i = 0; i < len; i++)
            {
                uint o = from[i], nw = to[i];
                byte rB = (byte)(((o >> 16) & 0xFF) * ia + ((nw >> 16) & 0xFF) * a);
                byte gB = (byte)(((o >> 8) & 0xFF) * ia + ((nw >> 8) & 0xFF) * a);
                byte bB = (byte)((o & 0xFF) * ia + (nw & 0xFF) * a);
                outb[i] = 0xFF000000u | ((uint)rB << 16) | ((uint)gB << 8) | bB;
            }
            return outb;
        }

        // Video-slideshow render loop: one animated leg per region — moved per
        // family via VideoMotionPlan (#948: 2D zoom vStartZoom → target, 3D dolly,
        // sweep / Ken-Burns / hold for non-spatial), cross-fading between
        // regions over regionFadeFrames. Each leg is split into themesPerLeg
        // theme segments; at each segment boundary the theme cross-fades over
        // themeFadeFrames CONCURRENTLY with the zoom (the fade blends both
        // themes rendered at the live zoom, consuming normal zoom frames) so the
        // video never stalls — mirroring the interactive video-slideshow.
        private static int RenderVideoSlideshowLegs(
            PngSequenceWriter pngWriter,
            System.Collections.Generic.List<FractalRegion> regionPool,
            System.Collections.Generic.List<string> regionNames,
            ShuffleBag<string> regionBag,
            System.Collections.Generic.List<string> themePool,
            Random rng,
            int outW, int outH, int totalFrames, int legFrames,
            int regionFadeFrames, int themeFadeFrames, int themesPerLeg,
            double startZoom, bool reverse, bool watermark,
            int pfBrightness, int pfContrast, int pfAdaptive, int pfGamma,
            FracturingFog.Imaging.ViewTransform viewTransform, double viewExposureEv,
            bool reliefOn,
            FracturingFog.Rendering.Lighting.FroxelHistory? reliefHistory,
            BatchOptions opts, FracturingFog.Models.SlideshowConfig cfg,
            System.Collections.Generic.IReadOnlyList<FracturingFog.Abstractions.Animation.AnimationData> animLibrary,
            FracturingFog.Audio.OfflineAudioModulationSource? showAudio)
        {
            uint[]? prevFrame = null;
            int framesWritten = 0;
            int lastTheme = -1;
            int n = outW * outH;
            var motionRng = new Random(opts.VideoSeed);
            bool driftAllowed = cfg.AutoConstantDrift && !opts.VideoNoDrift;
            // #1438 — the preset's own motion and orbit, as live, unless the command line sets them.
            var showMotion = opts.VideoMotionSet ? opts.VideoMotion : cfg.VideoMotion;
            double orbitDegrees = opts.VideoOrbitSet ? opts.VideoOrbitDegrees : cfg.VideoOrbitDegrees;
            double legSeconds = legFrames / (double)Math.Max(1, opts.VideoFps);

            while (framesWritten < totalFrames)
            {
                string regionName = regionBag.Draw(regionNames);
                var region = regionPool.Find(r =>
                    string.Equals(r.Name, regionName, StringComparison.Ordinal));
                if (region == null) break;

                // #948 — each leg moves the way its family moves (VideoMotionPlan,
                // shared with batch video #947 and the interactive slideshow's
                // routing): 2D zoom (+ constant drift), 3D camera dolly (+ orbit),
                // Logistic / AcidWarp sweep, other non-spatial Ken-Burns / hold.
                // Fresh params per leg — drift / sweep / orbit mutate them.
                var type = region.FractalType;
                var fp = BuildFractalParameters(opts, region);
                // #1438 — a Julia morph leg looks at a new view every frame (viewRegion).
                var morph = showMotion == VideoMotionMode.JuliaMorph ? region.BuildMorphFlight(openingZoom: startZoom) : null;
                var viewRegion = region;
                var motion = VideoMotionPlan.Resolve(type, showMotion, out _, hasMorphPath: morph != null);
                bool relief = reliefOn && FractalMotionCapabilities.MotionClass(type) == FractalMotionClass.Zoomable2D;

                int iter = region.Iterations > 0 ? region.Iterations : 1000;
                if (morph != null) iter = Math.Max(iter, morph.Iterations);
                double target = Math.Max(region.Zoom, QualityPreset.DefaultZoomMin);
                double z0, z1;
                switch (motion)
                {
                    case VideoMotionKind.Zoom:
                        z0 = startZoom; z1 = target; break;
                    case VideoMotionKind.JuliaMorph:
                        z0 = FracturingFog.ViewState.ZoomLog.FromLog10(morph!.StartZoomLog10);
                        z1 = FracturingFog.ViewState.ZoomLog.FromLog10(morph.EndZoomLog10);
                        break;
                    case VideoMotionKind.Dolly:
                        (z0, z1) = VideoMotionPlan.CameraDolly(region.Zoom);
                        if (opts.VideoStartZoomSet) z0 = startZoom;
                        target = z1;
                        break;
                    default:
                        z0 = z1 = target; break;
                }
                // A full-view 2D region has nothing to zoom into — Ken-Burns it
                // (unless its constant drifts), as batch video does.
                if (motion == VideoMotionKind.Zoom && showMotion == VideoMotionMode.Auto
                    && !opts.VideoStartZoomSet && Math.Abs(Math.Log(z1 / z0)) < 0.05
                    && (!driftAllowed
                        || FracturingFog.Abstractions.Animation.ConstantDriftResolver.ConstantParamName(type) == null))
                {
                    motion = VideoMotionKind.KenBurns;
                    z0 = z1;
                }
                if (reverse) (z0, z1) = (z1, z0);
                // #1860 — a region past double: its zoom from its log.
                double targetLog10 = region.ZoomLog10Value;
                double logZ0 = LnZoom(z0, z0.Equals(target) ? targetLog10 : double.NaN);
                double logZ1 = LnZoom(z1, z1.Equals(target) ? targetLog10 : double.NaN);
                double frameZoomLog10 = PastDouble(targetLog10);

                // Per-leg family state.
                double cx0 = region.CenterX;
                double? frameCx = null;
                double acidFlow0 = fp.AcidWarpFlow;
                double rayProgress0 = fp.BilliardRaysProgress;   // #1524
                if (motion == VideoMotionKind.Sweep && type == FractalType.AcidWarp) fp.AcidWarpMorph = true;
                RegionFractalParams? orbitSnap = null;
                double orbitTheta0 = 0.0;
                if (orbitDegrees != 0.0
                    && FractalMotionCapabilities.MotionClass(type) == FractalMotionClass.Raymarch3D)
                {
                    orbitSnap = RegionFractalParams.CameraSnapshot(type, fp);
                    if (orbitSnap?.Cam3DTheta is double th) orbitTheta0 = th; else orbitSnap = null;
                }
                // #1311 — the leg's animation (EnableAnimations) on the leg clock, as the
                // interactive video engine builds leg animators per leg; the default
                // constant drift stays off a constant the animation already drives.
                var legAnim = FracturingFog.Slideshow.SlideshowLegMotion.PickLegAnimation(
                    cfg, animLibrary, type, region.AnimationName, rng.Next);
                bool constantAnimated = FracturingFog.Slideshow.SlideshowLegMotion.Drives(
                    legAnim, FracturingFog.Abstractions.Animation.ConstantDriftResolver.ConstantParamName(type));
                var drift = (motion == VideoMotionKind.Zoom && driftAllowed && !constantAnimated)
                    ? FracturingFog.Abstractions.Animation.ConstantDriftResolver.TryBuild(type, fp, legSeconds, motionRng)
                    : null;
                // #1688 — the region's audio bindings at the show's frame time.
                var legAudio = BuildSlideshowLegAudioDrive(opts, showAudio, region, fp);
                bool singleRender = orbitSnap == null && legAnim == null && legAudio == null
                    && motion is VideoMotionKind.Hold or VideoMotionKind.KenBurns;
                var kenBurns = motion == VideoMotionKind.KenBurns ? KenBurnsPath.Random(motionRng) : default;
                // #1311 — the Adaptive value of the frame being rendered (the sweep's,
                // or the fixed post-fx value when the preset doesn't sweep).
                int frameAdaptive = FracturingFog.Slideshow.SlideshowLegMotion.AdaptiveAt(cfg, 0, legFrames, pfAdaptive);
                if (legAnim != null)
                    Console.WriteLine($"  animation : {region.Name} plays '{legAnim.Name}'");

                uint[] Render(double zoom, IColorMap map, FracturingFog.Rendering.Lighting.FroxelHistory? hist,
                              bool wantHdr, out float[]? hdr)
                {
                    hdr = null;
                    if (relief && frameCx == null)
                        return RenderReliefRegionFrame(viewRegion, outW, outH, zoom, iter, map, frameAdaptive, fp, hist, wantHdr, out hdr);
                    return RenderRegionFrame(viewRegion, fp, outW, outH, zoom, iter, map, frameAdaptive, frameCx, frameZoomLog10);
                }

                // Pick up to themesPerLeg distinct non-black themes for this leg,
                // probing each at the authored framing (target). Single-render
                // legs keep the probe as the theme's held base (no re-render —
                // matters for the slow generators: Flame, DLA, Buddhabrot).
                var legThemeNames = new System.Collections.Generic.List<string>(themesPerLeg);
                var legThemeMaps = new System.Collections.Generic.List<IColorMap>(themesPerLeg);
                var heldBases = new System.Collections.Generic.List<uint[]>(themesPerLeg);
                // #2082 — "Region's own" themes narrow the pool to the region's curated list.
                var legPool = FracturingFog.Slideshow.SlideshowPlaylist.UsesRegionThemes(cfg)
                    ? FracturingFog.Slideshow.SlideshowPlaylist.ThemesForRegion(themePool, region.CuratedThemes)
                    : themePool;
                if (legPool.Count != themePool.Count) lastTheme = -1;
                int attempts = Math.Max(1, legPool.Count);
                for (int at = 0; at < attempts && legThemeMaps.Count < themesPerLeg; at++)
                {
                    int ti;
                    do { ti = rng.Next(legPool.Count); }
                    while (legPool.Count > 1 && ti == lastTheme);
                    lastTheme = ti;
                    var name = legPool[ti];
                    if (legThemeNames.Contains(name)) continue;
                    var map = ResolveTheme(name);
                    var probe = RenderRegionFrame(region, fp, outW, outH, target, iter, map, frameAdaptive, zoomLog10: PastDouble(targetLog10));
                    if (IsSolidFrame(probe, n)) continue;   // #22 — any flat colour, as interactive
                    legThemeNames.Add(name);
                    legThemeMaps.Add(map);
                    heldBases.Add(relief && singleRender
                        ? RenderReliefRegionFrame(region, outW, outH, target, iter, map, frameAdaptive, fp, null)
                        : probe);
                }
                if (legThemeMaps.Count == 0) continue; // no non-black theme; next region

                int legThemes = legThemeMaps.Count;
                int segLen = Math.Max(1, legFrames / legThemes);
                // Theme cross-fade runs CONCURRENTLY with the motion: the fade
                // consumes ordinary leg frames (each a blend of the outgoing and
                // incoming theme at that frame's live state) rather than inserting
                // frozen frames. Capped to the segment so it completes in time.
                int themeFade = Math.Min(themeFadeFrames, segLen);
                var sw = Stopwatch.StartNew();
                int legFramesWritten = 0;
                Console.Write($"  leg [{framesWritten}/{totalFrames}]: {region.Name} ({type}, {motion}) / " +
                              $"{string.Join(",", legThemeNames)} zoom {z0:G4}->{z1:G4} … ");

                // #1311 — a swept single-render leg re-renders its held base once per
                // Adaptive value it reaches (values repeat across the sweep).
                int heldAdaptive0 = frameAdaptive;
                var heldBySweep = new System.Collections.Generic.Dictionary<(int, int), uint[]>();
                uint[] HeldBase(int k)
                {
                    bool warps = opts.WarpRate != 0;   // #523 — every frame has its own colours
                    if (!warps && frameAdaptive == heldAdaptive0) return heldBases[k];
                    if (!warps && heldBySweep.TryGetValue((k, frameAdaptive), out var b)) return b;
                    b = relief
                        ? RenderReliefRegionFrame(region, outW, outH, target, iter, legThemeMaps[k], frameAdaptive, fp, null)
                        : RenderRegionFrame(region, fp, outW, outH, target, iter, legThemeMaps[k], frameAdaptive, zoomLog10: PastDouble(targetLog10));
                    if (!warps) heldBySweep[(k, frameAdaptive)] = b;
                    return b;
                }
                uint[] HeldFrame(int k, double e)
                {
                    var outb = new uint[n];
                    var held = HeldBase(k);
                    if (motion == VideoMotionKind.KenBurns)
                    {
                        var (rx, ry, rw, rh) = kenBurns.Rect(e, outW, outH);
                        FracturingFog.Abstractions.Imaging.ImageResampler
                            .ResampleRectBilinear(held, outW, outH, rx, ry, rw, rh, outb);
                    }
                    else Array.Copy(held, outb, n);
                    return outb;
                }

                for (int f = 0; f < legFrames && framesWritten + legFramesWritten < totalFrames; f++)
                {
                    double t = legFrames == 1 ? 1.0 : (double)f / (legFrames - 1);
                    double te = VideoMotionPlan.SmoothStep(t);
                    double eHold = VideoMotionPlan.SmootherStep(t);
                    double frameZoom;
                    (frameZoom, frameZoomLog10) = ZoomFromLn(logZ0 + (logZ1 - logZ0) * te);   // #1860
                    if (morph != null)
                    {
                        var pose = morph.PoseAt(reverse ? 1.0 - te : te);   // #1438
                        viewRegion = region.LookingAt(pose);
                        (frameZoom, frameZoomLog10) = (pose.Zoom, PastDouble(pose.ZoomLog10));
                    }
                    int seg = Math.Min(legThemes - 1, f / segLen);
                    frameAdaptive = FracturingFog.Slideshow.SlideshowLegMotion.AdaptiveAt(cfg, f, legFrames, pfAdaptive);   // #1311
                    WarpFrame(opts, framesWritten + legFramesWritten, opts.VideoFps);   // #523

                    if (!singleRender)
                    {
                        if (legAnim != null)   // #1311 — the leg's animation at the leg clock
                            FracturingFog.Abstractions.Animation.AnimationDataExtensions.ApplyAt(
                                legAnim, fp, FracturingFog.Slideshow.SlideshowLegMotion.AnimationSeconds(f, opts.VideoFps));
                        legAudio?.ApplyFrame(framesWritten + legFramesWritten);   // #1688 — after it: audio wins
                        if (motion == VideoMotionKind.Sweep && type == FractalType.Logistic)
                            frameCx = VideoMotionPlan.LogisticSweepX(cx0, target, eHold);
                        else if (motion == VideoMotionKind.Sweep && type == FractalType.AcidWarp)
                            fp.AcidWarpFlow = VideoMotionPlan.AcidWarpSweepFlow(acidFlow0, eHold);
                        else if (motion == VideoMotionKind.Sweep && FractalMotionCapabilities.SupportsVideoRayReveal(type))
                            fp.BilliardRaysProgress = VideoMotionPlan.RayRevealProgress(rayProgress0, t);   // #1524
                        if (orbitSnap != null)
                        {
                            orbitSnap.Cam3DTheta = VideoMotionPlan.OrbitTheta(orbitTheta0, orbitDegrees, eHold);
                            orbitSnap.ApplyTo(fp);
                        }
                    }

                    // A theme boundary opens a fade window at the start of a new
                    // segment: blend the previous theme into the new one while the
                    // motion keeps advancing. Outside the window one theme renders.
                    int intoSeg = f - seg * segLen;
                    uint[] frame;
                    float[]? legHdr = null;                 // S2 (#396) — steady-frame HDR beauty, null on fades
                    if (seg > 0 && intoSeg < themeFade)
                    {
                        float a = (intoSeg + 1) / (float)themeFade;
                        // Fade sub-renders pass null history so the shared froxel
                        // temporal timeline is not double-advanced (#468).
                        var fromFrame = singleRender ? HeldFrame(seg - 1, eHold) : Render(frameZoom, legThemeMaps[seg - 1], null, false, out _);
                        var toFrame = singleRender ? HeldFrame(seg, eHold) : Render(frameZoom, legThemeMaps[seg], null, false, out _);
                        frame = BlendFrames(fromFrame, toFrame, a, n);
                    }
                    else if (singleRender)
                    {
                        frame = HeldFrame(seg, eHold);
                    }
                    else
                    {
                        bool legWantHdr = relief && ReliefHdrWanted(fp, viewTransform, pfBrightness, pfContrast, pfGamma);
                        frame = Render(frameZoom, legThemeMaps[seg], reliefHistory, legWantHdr, out legHdr);
                    }
                    drift?.Tick(1.0 / Math.Max(1, opts.VideoFps));

                    ApplyBrightnessContrast(frame, n, pfBrightness, pfContrast, pfGamma);
                    ApplyViewTransform(frame, n, viewTransform, viewExposureEv, legHdr, outW, outH);   // S2 (#389/#396)
                    if (watermark)
                        ApplyWatermarkInPlace(frame, outW, outH, region.Name, legThemeNames[seg]);

                    // Region boundary cross-fade (between different regions)
                    // stays a frozen fade — the previous leg has ended.
                    if (f == 0 && prevFrame != null)
                    {
                        legFramesWritten += WriteCrossFade(
                            pngWriter, prevFrame, frame, n, regionFadeFrames,
                            totalFrames - (framesWritten + legFramesWritten));
                    }

                    if (framesWritten + legFramesWritten >= totalFrames) break;
                    pngWriter.WriteFrame(frame);
                    legFramesWritten++;
                    prevFrame = frame;
                }

                framesWritten += legFramesWritten;
                sw.Stop();
                Console.WriteLine($"{legFramesWritten} frames in {sw.ElapsedMilliseconds} ms");
            }
            return framesWritten;
        }

        // In-place watermark composite for batch video + slideshow buffers.
        //
        // Batch used to hand-roll its own content ("Region" + "Theme: X",
        // hardcoded white) and its own layout via the legacy GDI+ overload,
        // which is how it drifted out of step with every other surface. It now
        // goes through WatermarkResolver for content and WatermarkPainterSkia
        // for pixels, exactly like the live overlay and the save paths — and
        // paints straight onto the BGRA buffer, so the System.Drawing detour
        // (and the Windows-only constraint it carried) is gone.
        private static void ApplyWatermarkInPlace(
            uint[] pixels, int w, int h, string? regionName, string? themeName)
        {
            var wm = BuildBatchWatermark(regionName, themeName, pixels, w, h);
            if (wm == null) return;
            WatermarkPainterSkia.PaintOntoBgra(pixels, w, h, wm);
        }

        // Default-path watermark for headless renders: "Region - Theme" over
        // the mandatory program/version line, auto-contrasted against the
        // pixels the block will sit on. Batch has no custom-watermark CLI
        // surface, so the resolver's custom branches are unreachable here —
        // it is still the resolver that decides, not this call site.
        private static WatermarkRender? BuildBatchWatermark(
            string? regionName, string? themeName, uint[] pixels, int w, int h)
        {
            if (string.IsNullOrEmpty(regionName) && string.IsNullOrEmpty(themeName)) return null;

            var auto = ImageExport.ComputeContrastColor(
                System.Drawing.Color.White, watermark: true, pixels: pixels, imgW: w, imgH: h);

            return WatermarkResolver.Resolve(
                activeCustom: null,
                regionEmbedded: null,
                overrideRegionWatermark: false,
                useCustomWatermark: false,
                regionName: regionName ?? string.Empty,
                themeName: themeName ?? string.Empty,
                programName: WatermarkResolver.DefaultProgramName,
                programVersion: WatermarkResolver.DetectProgramVersion(),
                defaultTextColor: new RgbDef(auto.R, auto.G, auto.B));
        }

        // ── Slideshow ─────────────────────────────────────────────────────────
        //
        // Headless image-slideshow render. Loads a SlideshowConfig from the
        // library, builds a region/theme pool that honours the preset's filters,
        // and walks legs picking a random region+theme each time. Per leg a CPU
        // cross-fade interpolates from the previous frame to the new frame
        // (matching the interactive engine's FadeAsync); dwell extends the leg
        // by holding the final frame for the remaining theme budget. Frames are
        // pushed into a PngSequenceWriter and post-encoded with ffmpeg.
        //
        // Every fractal type is eligible (#948): regions render through
        // RenderRegionFrame with their own per-family params, and the preset's
        // fractal-type filter narrows the pool like the interactive engine.
        public static int RenderSlideshow(BatchOptions opts)
        {
            NoteStereoNotInThisMode(opts, "slideshow");
            var rng = new Random();

            // 1. Load + resolve preset.
            var configFile = FracturingFog.Models.SlideshowConfigLibrary.Load();
            FracturingFog.Models.SlideshowConfig cfg;
            if (!string.IsNullOrWhiteSpace(opts.SlideshowConfigName))
            {
                cfg = configFile.Configs.Find(c =>
                    string.Equals(c.Name, opts.SlideshowConfigName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException(
                        $"Slideshow preset '{opts.SlideshowConfigName}' not found in slideshow-configs.json. " +
                        $"Available: {string.Join(", ", configFile.Configs.ConvertAll(c => c.Name))}");
            }
            else
            {
                cfg = FracturingFog.Models.SlideshowConfigLibrary.GetActive(configFile);
            }

            // #2082 — a fixed preset seed plays the same order as the interactive
            // slideshow and the Slideshow form's Up next strip (themes and motion
            // draw from rng; the region order has its own RNG, as in SlideshowEngine).
            int presetSeed = cfg.Timing.RandomSeed;
            if (presetSeed != 0) rng = new Random(presetSeed);
            var regionRng = FracturingFog.Slideshow.SlideshowPlaylist.RegionRandom(presetSeed);

            // 2. Build region pool — every fractal type (#948), filtered by the
            // preset's region pick / fractal-type / quality restrictions through
            // the shared playlist filter (#2082). A filter that matches nothing
            // (or an empty hand-pick) is authoritative: no fallback to the full
            // pool, matching the interactive SlideshowEngine.
            // #1438 — a Julia morph video slideshow draws from the regions with a saved morph path, as live.
            var poolMotion = cfg.Type != FracturingFog.Models.SlideshowType.Video ? VideoMotionMode.Auto
                : opts.VideoMotionSet ? opts.VideoMotion : cfg.VideoMotion;
            var allRegions = new System.Collections.Generic.List<FractalRegion>(FractalRegionLibrary.Instance.SlideshowRegionsFor(poolMotion));
            if (poolMotion == VideoMotionMode.JuliaMorph)
            {
                allRegions.RemoveAll(r => r.BuildMorphFlight() == null);
                if (allRegions.Count == 0)
                    throw new InvalidOperationException("Julia morph motion: no region has a saved morph path (Discover, Julia morph, Save).");
            }
            var keepRegions = new System.Collections.Generic.HashSet<string>(
                FracturingFog.Slideshow.SlideshowPlaylist.FilterRegions(
                    allRegions.ConvertAll(r => new FracturingFog.Slideshow.SlideshowRegionInfo(
                        r.Name, r.FractalType.ToString(), r.QualityPreset?.Name ?? "Standard")),
                    cfg),
                StringComparer.Ordinal);
            var regionPool = allRegions.FindAll(r => keepRegions.Contains(r.Name));
            if (regionPool.Count == 0)
                throw new InvalidOperationException(
                    cfg.RegionPick != FracturingFog.Models.SlideshowRegionPick.AllMatching && (cfg.IncludedRegions == null || cfg.IncludedRegions.Count == 0)
                        ? "The preset's region pick is empty (hand-picked / favourites with no regions)."
                        : "No regions match the preset's filters (included regions / fractal types / quality).");
            DropBrokenRegions(regionPool);
            bool regionOwnThemes = FracturingFog.Slideshow.SlideshowPlaylist.UsesRegionThemes(cfg);   // #2082

            // 3. Build theme pool.
            var themeAll = FracturingFog.Models.ColorPalette.GetPaletteNames();
            var themePool = new System.Collections.Generic.List<string>();
            var incThemes = cfg.IncludedColorThemes != null && cfg.IncludedColorThemes.Count > 0
                ? new System.Collections.Generic.HashSet<string>(cfg.IncludedColorThemes, StringComparer.OrdinalIgnoreCase)
                : null;
            foreach (var n in themeAll)
            {
                if (incThemes != null && !incThemes.Contains(n)) continue;
                themePool.Add(n);
            }
            if (themePool.Count == 0) themePool.AddRange(themeAll);
            if (themePool.Count == 0)
                throw new InvalidOperationException("No color themes available.");

            // 4. Frame budget + temp output folder.
            int outW = opts.Width & ~1;
            int outH = opts.Height & ~1;
            if (outW < 16) outW = 16;
            if (outH < 16) outH = 16;
            int fps = opts.VideoFps > 0 ? opts.VideoFps : 30;
            int totalFrames = (int)Math.Round(opts.SlideshowSeconds * fps);
            if (totalFrames < fps) totalFrames = fps; // 1s minimum

            string tempRoot = global::FracturingFog.Abstractions.FileLocations.Work(
                "FracturingFog",
                "batch-slideshow",
                DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(tempRoot);

            // 5. Compute cadence from preset timing.
            //
            // Mirror the interactive SlideshowEngine's structure (Bug fix):
            //   • ONE region is held for a full "region leg" of N theme
            //     sub-legs — N = 3 (Region Focus) or 8 (Color Focus,
            //     --more-colors) — instead of drawing a fresh random region
            //     every leg. Regions are drawn without replacement via a
            //     shuffle-bag so every region shows once before any repeat,
            //     no back-to-back (parity with SlideshowEngine._regionBag).
            //   • The first theme sub-leg of a region is a REGION cross-fade
            //     (RegionFadeMs); the remaining sub-legs are THEME cross-fades
            //     (ColorThemeFadeMs). The fade DURATION is honoured in
            //     wall-clock: the fade spans (fadeMs/1000 × fps) frames rather
            //     than a fixed FadeSteps count — the old code wrote exactly
            //     FadeSteps frames (~0.7 s @ 22 steps / 30 fps) which read as a
            //     hard-cut compared with the interactive 2 s fade.
            // --more-colors flips the cadence to Color Focus (8 themes/region,
            // shorter per-theme dwell) — synonym of the "Slideshow: More
            // Colors" context-menu item in the interactive UI.
            int themesPerRegion = opts.MoreColors ? 8 : 3;
            int totalRegionMs = Math.Max(3_000, cfg.Timing.TotalDisplayMsPerRegion);
            int legMs = Math.Max(800, totalRegionMs / themesPerRegion); // full per-theme leg incl. fade
            int legFrames = Math.Max(1, (int)Math.Round(legMs / 1000.0 * fps));
            int regionFadeFrames = FadeFrames(cfg.Timing.RegionFadeMs, fps);
            int themeFadeFrames = FadeFrames(cfg.Timing.ColorThemeFadeMs, fps);

            // Video-slideshow cadence (Type == Video): one animated zoom leg per
            // region — zoom from vStartZoom into the region's target zoom over
            // legSeconds — with a cross-fade between regions (RegionFadeMs).
            bool videoType = cfg.Type == FracturingFog.Models.SlideshowType.Video;
            double legSeconds = cfg.Video?.SecondsPerLeg > 0 ? cfg.Video.SecondsPerLeg : 8.0;
            int videoLegFrames = Math.Max(2, (int)Math.Round(legSeconds * fps));
            int videoThemesPerLeg = Math.Clamp(cfg.Video?.ThemesPerLeg ?? 3, 1, 8);
            double vStartZoom = Math.Max(opts.VideoStartZoom, QualityPreset.DefaultZoomMin);
            bool vReverse = opts.VideoReverse || (cfg.Video?.Reverse ?? false);

            // Post-FX: CLI flags override the preset's PostFx block.
            var (pfBrightness, pfContrast, pfAdaptive, pfGamma) = ResolvePostFx(opts, cfg);

            FfmpegEncoder.Preset encodePreset = opts.SlideshowEncode switch
            {
                BatchLossless.LosslessH264Mp4 => FfmpegEncoder.Preset.LosslessH264Mp4,
                BatchLossless.Ffv1Mkv => FfmpegEncoder.Preset.Ffv1Mkv,
                _ => FfmpegEncoder.Preset.HighQualityH264Mp4,
            };

            Console.WriteLine($"Batch slideshow render");
            Console.WriteLine($"  preset    : {cfg.Name}");
            Console.WriteLine($"  regions   : {regionPool.Count}  themes: {themePool.Count}");
            Console.WriteLine($"  size      : {outW}x{outH}  fps: {fps}  duration: {opts.SlideshowSeconds:G4}s ({totalFrames} frames)");
            Console.WriteLine($"  type      : {cfg.Type}");
            if (videoType)
                Console.WriteLine($"  cadence   : {legSeconds:G4}s zoom legs ({videoLegFrames} f/leg), " +
                                  $"{videoThemesPerLeg} themes/leg, start-zoom {vStartZoom:G4}" +
                                  $"{(vReverse ? " reverse" : "")}, fade region {regionFadeFrames}f / theme {themeFadeFrames}f");
            else
            {
                Console.WriteLine($"  cadence   : {themesPerRegion} themes/region, {legFrames} frames/leg");
                Console.WriteLine($"  fade      : region {regionFadeFrames}f / theme {themeFadeFrames}f");
            }
            Console.WriteLine($"  post-fx   : brightness {pfBrightness}  contrast {pfContrast}  gamma {pfGamma}  adaptive {pfAdaptive}");
            // #1311 — leg animations and the Adaptive sweep play per frame, as in the
            // interactive engines (SlideshowLegMotion). Only the beat-timed sweep has no
            // batch equivalent: it falls back to the leg cadence, as interactive does
            // before a BPM is known.
            bool animateLegs = FracturingFog.Slideshow.SlideshowLegMotion.AnimatesLegs(cfg);
            bool sweepLegs = FracturingFog.Slideshow.SlideshowLegMotion.SweepsAdaptive(cfg);
            var animLibrary = animateLegs
                ? (System.Collections.Generic.IReadOnlyList<FracturingFog.Abstractions.Animation.AnimationData>)
                    FracturingFog.Models.AnimationLibrary.Instance.Animations
                : Array.Empty<FracturingFog.Abstractions.Animation.AnimationData>();
            if (animateLegs)
                Console.WriteLine($"  animation : each region plays its animation ({animLibrary.Count} in the library)");
            if (sweepLegs)
                Console.WriteLine($"  sweep     : adaptive {cfg.AdaptiveSweep.Start} -> {cfg.AdaptiveSweep.End} " +
                                  $"({cfg.AdaptiveSweep.Mode}{(cfg.AdaptiveSweep.Loop ? ", loop" : "")}) per leg");
            if (sweepLegs && cfg.AudioReactive)
                Console.WriteLine("  note      : beat-timed adaptive sweep needs live audio; batch sweeps once per leg (#1311)");
            // #1688 — --audio drives each leg's region bindings (the music runs across the
            // show) and is muxed into the output.
            FracturingFog.Audio.OfflineAudioModulationSource? showAudio = null;
            if (!string.IsNullOrWhiteSpace(opts.AudioPath))
            {
                if (!File.Exists(opts.AudioPath))
                    throw new InvalidOperationException($"--audio: file not found: {opts.AudioPath}");
                showAudio = AnalyseAudioFile(opts.AudioPath!);
                Console.WriteLine($"  audio     : {opts.AudioPath}{(showAudio != null ? " (drives the legs' audio bindings; muxed)" : "")}");
            }
            Console.WriteLine($"  temp      : {tempRoot}");
            Console.WriteLine($"  encode    : {(opts.SlideshowEncode == BatchLossless.Gif ? "GIF (built-in)" : encodePreset.ToString())}");
            Console.WriteLine($"  out       : {opts.OutputPath}");

            // 6. Render loop — outer region (shuffle-bag). Image type cycles
            // themes per region with static cross-fades; Video type plays one
            // animated zoom leg per region with cross-fades between regions.
            using var pngWriter = new PngSequenceWriter(tempRoot, outW, outH);
            var regionNames = regionPool.ConvertAll(r => r.Name);
            var regionBag = new ShuffleBag<string>(n => regionRng.Next(n), StringComparer.Ordinal);   // #2082 seeded
            uint[]? prevFrame = null;
            int framesWritten = 0;

            // S6 (#408) — Relief 3D on the offline slideshow (both video-zoom legs
            // and the still-image cross-fade loop rendered flat before). When any
            // --relief flag is set, leg frames render through the composed
            // relief+froxel path (RenderReliefRegionFrame); one shared FroxelHistory
            // threads the froxel temporal seam (#468) across the show. Relief off →
            // the flat fast path, byte-identical.
            // #948 — per-region frame params: the region's equation / lighting /
            // per-family snapshot with the CLI flags layered on top. Relief only
            // composes on 2D escape-time regions (the heightfield is a 2D field).
            var regionFp = new System.Collections.Generic.Dictionary<string, FractalParameters>(StringComparer.Ordinal);
            FractalParameters FpFor(FractalRegion r)
            {
                if (!regionFp.TryGetValue(r.Name, out var f))
                    regionFp[r.Name] = f = BuildFractalParameters(opts, r);
                return f;
            }
            bool reliefOn = opts.Relief;
            bool ReliefFor(FractalRegion r) => reliefOn
                && FractalMotionCapabilities.MotionClass(r.FractalType) == FractalMotionClass.Zoomable2D;
            var reliefHistory = opts.Relief
                ? new FracturingFog.Rendering.Lighting.FroxelHistory() : null;
            if (reliefOn)
                Console.WriteLine("  relief    : 3D raymarch per frame" +
                    (opts.ReliefFroxelTemporal ? " (froxel temporal ON)" : ""));

            if (videoType)
            {
                framesWritten = RenderVideoSlideshowLegs(
                    pngWriter, regionPool, regionNames, regionBag, themePool, rng,
                    outW, outH, totalFrames, videoLegFrames,
                    regionFadeFrames, themeFadeFrames, videoThemesPerLeg,
                    vStartZoom, vReverse, opts.Watermark,
                    pfBrightness, pfContrast, pfAdaptive, pfGamma,
                    opts.ViewTransform ?? FracturingFog.Imaging.ViewTransform.None, opts.ViewExposureEv ?? 0.0,
                    reliefOn, reliefHistory, opts, cfg, animLibrary, showAudio);
            }
            else
            {
            // #22 — per-run caches + the interactive slideshow's random-theme switch.
            var slideIters = new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);
            bool randomThemes = cfg.Timing.RandomizeThemes;
            while (framesWritten < totalFrames)
            {
                string regionName = regionBag.Draw(regionNames);
                var region = regionPool.Find(r =>
                    string.Equals(r.Name, regionName, StringComparison.Ordinal));
                if (region == null) break; // pool emptied unexpectedly
                int lastTheme = -1;
                // #22 — zoom-suited theme pool and the interactive iteration count.
                var regionThemes = SlideshowThemesForZoom(region.Zoom, incThemes);
                if (regionThemes.Count == 0) regionThemes = themePool;
                if (regionOwnThemes)   // #2082 — "Region's own" themes
                    regionThemes = new System.Collections.Generic.List<string>(
                        FracturingFog.Slideshow.SlideshowPlaylist.ThemesForRegion(regionThemes, region.CuratedThemes));
                int regionIter = SlideshowIterations(region, slideIters);
                // #22 / #436 — with a single region the next cycle stays on it, so its
                // first theme change is a theme fade, not a region fade into itself.
                bool sameRegionAgain = regionNames.Count == 1 && prevFrame != null;

                // #1311 — the region's animation, picked once and played from the
                // region's start across its theme legs (#987), on fresh params so the
                // pose never leaks into a later visit. Null = static region.
                var legAnim = FracturingFog.Slideshow.SlideshowLegMotion.PickLegAnimation(
                    cfg, animLibrary, region.FractalType, region.AnimationName, rng.Next);
                bool regionAudible = showAudio != null;
                var regionFrameFp = legAnim != null || regionAudible ? BuildFractalParameters(opts, region) : FpFor(region);
                if (legAnim != null)
                    Console.WriteLine($"  animation : {region.Name} plays '{legAnim.Name}'");
                // #1688 — the region's audio bindings, read at the show's frame time.
                var legAudio = BuildSlideshowLegAudioDrive(opts, showAudio, region, regionFrameFp);
                int regionFrame = 0;   // frames written since the region began (animation clock)
                bool movingLegs = legAnim != null || sweepLegs || legAudio != null || opts.WarpRate != 0;   // #523
                // Pose of frame k of the region: animation at the region clock, then the
                // audio at the show's frame (audio wins on a shared setting, as video mode).
                void PoseAt(int frameInRegion, int showFrame)
                {
                    if (legAnim != null)
                        FracturingFog.Abstractions.Animation.AnimationDataExtensions.ApplyAt(
                            legAnim, regionFrameFp, FracturingFog.Slideshow.SlideshowLegMotion.AnimationSeconds(frameInRegion, fps));
                    legAudio?.ApplyFrame(showFrame);
                    WarpFrame(opts, showFrame, fps);   // #523
                }

                for (int tIdx = 0; tIdx < themesPerRegion && framesWritten < totalFrames; tIdx++)
                {
                    // Pick a non-black theme (retry up to one pass over the
                    // pool). HE is applied on the calculator before the colour
                    // buffer is read; the all-black test runs on the final
                    // coloured buffer so an HE-flattened frame is judged fairly.
                    uint[]? currFrame = null;
                    string? themeChosen = null;
                    IColorMap? mapChosen = null;
                    long calcMs = 0;
                    // #437 parity: one pass through the region's themes, or 6 random draws.
                    int attempts = randomThemes ? 6 : Math.Max(1, regionThemes.Count);
                    for (int at = 0; at < attempts; at++)
                    {
                        string themeName;
                        IColorMap theme;
                        if (randomThemes)
                        {
                            (themeName, theme) = RandomSlideshowTheme(region, rng, cfg.Timing.RandomizeThemesExperimental);
                        }
                        else
                        {
                            int ti;
                            do { ti = rng.Next(regionThemes.Count); }
                            while (regionThemes.Count > 1 && ti == lastTheme);
                            lastTheme = ti;
                            themeName = regionThemes[ti];
                            theme = ResolveTheme(themeName);
                        }

                        // #948 — any region type (HE + interior-alpha composite
                        // happen inside RenderRegionFrame, on an owned buffer).
                        // #1311 — at the leg's first pose and first sweep value.
                        PoseAt(regionFrame, framesWritten);
                        var sw = Stopwatch.StartNew();
                        var frame = RenderRegionFrame(region, regionFrameFp, outW, outH, region.Zoom, regionIter, theme,
                            FracturingFog.Slideshow.SlideshowLegMotion.AdaptiveAt(cfg, 0, legFrames, pfAdaptive));
                        sw.Stop();
                        calcMs = sw.ElapsedMilliseconds;

                        if (IsSolidFrame(frame, outW * outH)) continue;
                        currFrame = frame;
                        themeChosen = themeName;
                        mapChosen = theme;
                        break;
                    }
                    if (currFrame == null) break; // no non-solid theme this region

                    // Relief 3D: the flat calc above only selected a non-black
                    // theme; re-render the chosen frame through the composed
                    // relief+froxel path (shared history threads the froxel
                    // temporal seam across the still show). #408/#468.
                    float[]? ssHdr = null;
                    if (ReliefFor(region) && themeChosen != null)
                    {
                        var reliefFp = regionFrameFp;
                        int iterR = regionIter;
                        // S2 (#396) — capture the relief still's HDR beauty when armed.
                        bool ssWantHdr = ReliefHdrWanted(reliefFp,
                            opts.ViewTransform ?? FracturingFog.Imaging.ViewTransform.None, pfBrightness, pfContrast, pfGamma);
                        currFrame = RenderReliefRegionFrame(
                            region, outW, outH, region.Zoom, iterR,
                            mapChosen ?? ResolveTheme(themeChosen),
                            FracturingFog.Slideshow.SlideshowLegMotion.AdaptiveAt(cfg, 0, legFrames, pfAdaptive),
                            reliefFp, reliefHistory, ssWantHdr, out ssHdr);
                    }

                    // Brightness/Contrast BGRA post-pass (parity with the
                    // interactive UploadProcessedBuffer), baked before the fade
                    // so cross-fades interpolate the processed image.
                    ApplyBrightnessContrast(currFrame, outW * outH, pfBrightness, pfContrast, pfGamma);
                    ApplyViewTransform(currFrame, outW * outH,
                        opts.ViewTransform ?? FracturingFog.Imaging.ViewTransform.None, opts.ViewExposureEv ?? 0.0,
                        ssHdr, outW, outH);   // S2 (#389/#396)

                    if (opts.Watermark)
                        ApplyWatermarkInPlace(currFrame, outW, outH,
                            region.Name, themeChosen);

                    Console.Write($"  leg [{framesWritten}/{totalFrames}]: {region.Name} / {themeChosen} … ");

                    int fadeFrames = tIdx == 0 && !sameRegionAgain ? regionFadeFrames : themeFadeFrames;
                    int legFramesWritten = 0;

                    if (movingLegs)
                    {
                        // #1311 — a leg that moves renders every frame: the animation's
                        // pose at the region clock and the sweep's Adaptive value at the
                        // leg clock. The fade blends the previous leg's last frame into
                        // the moving frames (the interactive theme fade rides the
                        // animation's frames, #987). Sweep-only legs repeat values, so
                        // their finished frames are cached by Adaptive value.
                        var legMap = mapChosen ?? ResolveTheme(themeChosen!);
                        var sweepCache = legAnim == null && legAudio == null && opts.WarpRate == 0 ? new System.Collections.Generic.Dictionary<int, uint[]>() : null;
                        sweepCache?.Add(FracturingFog.Slideshow.SlideshowLegMotion.AdaptiveAt(cfg, 0, legFrames, pfAdaptive), currFrame);
                        uint[] LegFrame(int k)
                        {
                            if (k == 0) return currFrame!;
                            int adaptiveK = FracturingFog.Slideshow.SlideshowLegMotion.AdaptiveAt(cfg, k, legFrames, pfAdaptive);
                            if (sweepCache != null && sweepCache.TryGetValue(adaptiveK, out var cached)) return cached;
                            PoseAt(regionFrame + k, framesWritten + k);
                            float[]? hdrK = null;
                            uint[] fk;
                            if (ReliefFor(region))
                            {
                                bool wantHdr = ReliefHdrWanted(regionFrameFp,
                                    opts.ViewTransform ?? FracturingFog.Imaging.ViewTransform.None, pfBrightness, pfContrast, pfGamma);
                                fk = RenderReliefRegionFrame(region, outW, outH, region.Zoom, regionIter, legMap, adaptiveK,
                                    regionFrameFp, reliefHistory, wantHdr, out hdrK);
                            }
                            else
                                fk = RenderRegionFrame(region, regionFrameFp, outW, outH, region.Zoom, regionIter, legMap, adaptiveK);
                            ApplyBrightnessContrast(fk, outW * outH, pfBrightness, pfContrast, pfGamma);
                            ApplyViewTransform(fk, outW * outH,
                                opts.ViewTransform ?? FracturingFog.Imaging.ViewTransform.None, opts.ViewExposureEv ?? 0.0,
                                hdrK, outW, outH);
                            if (opts.Watermark) ApplyWatermarkInPlace(fk, outW, outH, region.Name, themeChosen);
                            sweepCache?.Add(adaptiveK, fk);
                            return fk;
                        }

                        bool fadeIn = prevFrame != null && prevFrame.Length == currFrame.Length;
                        int legLen = Math.Max(legFrames, fadeIn ? fadeFrames : 0);
                        uint[] last = currFrame;
                        for (int k = 0; k < legLen && framesWritten + legFramesWritten < totalFrames; k++)
                        {
                            last = LegFrame(k);
                            if (fadeIn && k < fadeFrames)
                                pngWriter.WriteFrame(BlendFrames(prevFrame!, last, (k + 1) / (float)fadeFrames, outW * outH));
                            else
                                pngWriter.WriteFrame(last);
                            legFramesWritten++;
                        }
                        framesWritten += legFramesWritten;
                        regionFrame += legFramesWritten;
                        prevFrame = last;
                        Console.WriteLine($"{legFramesWritten} frames ({(legAnim != null ? "animated" : legAudio != null ? "audio" : opts.WarpRate != 0 ? "warp" : "swept")}) in {calcMs} ms first frame");
                        continue;
                    }

                    // Cross-fade prev → curr. Skipped only for the very first
                    // frame of the whole show (no prior frame to fade from).
                    if (prevFrame != null && prevFrame.Length == currFrame.Length)
                    {
                        var blend = new uint[currFrame.Length];
                        int n = outW * outH;
                        for (int s = 1; s <= fadeFrames && framesWritten + legFramesWritten < totalFrames; s++)
                        {
                            float a = s / (float)fadeFrames;
                            float ia = 1f - a;
                            for (int i = 0; i < n; i++)
                            {
                                uint o = prevFrame[i], nw = currFrame[i];
                                byte rB = (byte)(((o >> 16) & 0xFF) * ia + ((nw >> 16) & 0xFF) * a);
                                byte gB = (byte)(((o >> 8) & 0xFF) * ia + ((nw >> 8) & 0xFF) * a);
                                byte bB = (byte)((o & 0xFF) * ia + (nw & 0xFF) * a);
                                blend[i] = 0xFF000000u | ((uint)rB << 16) | ((uint)gB << 8) | bB;
                            }
                            pngWriter.WriteFrame(blend);
                            legFramesWritten++;
                        }
                    }

                    // Dwell — hold the final frame to fill the leg budget.
                    int holdFrames = Math.Max(0, legFrames - legFramesWritten);
                    int remaining = totalFrames - (framesWritten + legFramesWritten);
                    if (holdFrames > remaining) holdFrames = remaining;
                    for (int s = 0; s < holdFrames; s++)
                    {
                        pngWriter.WriteFrame(currFrame);
                        legFramesWritten++;
                    }

                    framesWritten += legFramesWritten;
                    prevFrame = currFrame;
                    Console.WriteLine($"{legFramesWritten} frames in {calcMs} ms");
                }
            }
            }

            pngWriter.Dispose();
            Console.WriteLine($"Captured {framesWritten} frames.");

            // 7. Encode + emit.
            if (string.IsNullOrWhiteSpace(opts.OutputPath))
            {
                Console.WriteLine($"No --out given; PNG sequence kept at: {tempRoot}");
                return 0;
            }

            string outPath = opts.OutputPath;
            string outExt = Path.GetExtension(outPath).ToLowerInvariant();
            bool slideshowGif = opts.SlideshowEncode == BatchLossless.Gif;
            string presetExt = slideshowGif ? ".gif" : "." + FfmpegEncoder.DefaultExtensionFor(encodePreset);
            if (string.IsNullOrEmpty(outExt))
                outPath = Path.Combine(outPath, $"FracturingFog_Slideshow_{DateTime.Now:yyyyMMdd_HHmmss}{presetExt}");
            EnsureDirectoryForFile(outPath);

            if (!slideshowGif && !FfmpegEncoder.IsAvailable())
            {
                Console.Error.WriteLine($"ffmpeg.exe not found — keeping PNG sequence at {tempRoot}.");
                return 1;
            }

            Console.Write($"Encoding {Path.GetFileName(outPath)} with {(slideshowGif ? "built-in GIF encoder" : "ffmpeg")} … ");
            var encSw = Stopwatch.StartNew();
            var (ok, log) = slideshowGif
                // #1053 — GIF leg: built-in encoder over the same PNG sequence.
                ? FracturingFog.Imaging.GifFolderEncoder.Encode(tempRoot, outPath, fps)
                : FfmpegEncoder
                    .EncodeAsync(tempRoot, outPath, encodePreset, fps: fps)
                    .GetAwaiter().GetResult();
            encSw.Stop();
            if (!ok)
            {
                Console.WriteLine($"FAILED ({encSw.ElapsedMilliseconds} ms)");
                Console.Error.WriteLine(log);
                Console.Error.WriteLine($"PNG sequence kept at: {tempRoot}");
                return 1;
            }
            Console.WriteLine($"done ({encSw.ElapsedMilliseconds} ms)");

            // #1688 — mux the --audio file into the slideshow (non-fatal: keep the silent one).
            if (!string.IsNullOrWhiteSpace(opts.AudioPath) && File.Exists(opts.AudioPath) && File.Exists(outPath))
            {
                if (slideshowGif)
                    Console.WriteLine("  audio  : a GIF has no sound track; not muxed");
                else
                {
                    string muxed = outPath + ".audio" + Path.GetExtension(outPath);
                    var (mok, mlog) = FfmpegEncoder.MuxAudioAsync(outPath, opts.AudioPath!, muxed).GetAwaiter().GetResult();
                    if (mok)
                    {
                        try { File.Delete(outPath); File.Move(muxed, outPath); Console.WriteLine("  audio  : muxed"); }
                        catch (Exception ex) { Console.WriteLine($"  audio  : mux could not replace the video: {ex.Message}"); try { File.Delete(muxed); } catch { } }
                    }
                    else
                    {
                        Console.WriteLine($"  audio  : mux failed, video kept silent: {TailLog(mlog, 300)}");
                        try { File.Delete(muxed); } catch { }
                    }
                }
            }

            if (!opts.KeepFrames)
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
            else
            {
                Console.WriteLine($"PNG sequence kept at: {tempRoot}");
            }
            return 0;
        }

        // ── Scene (Scene Engine Roadmap S7) ─────────────────────────────────
        //
        // Offline, frame-locked render of a saved SceneData to MP4 via the
        // cross-platform SceneVideoRenderer (PNG sequence → ffmpeg). Adds
        // accumulation motion blur (--motion-blur N) and frame-composited
        // cross-fades the realtime S6 path deferred here. The scene + animation
        // libraries are loaded by BatchEntry before dispatch.
        public static int RenderScene(BatchOptions opts)
        {
            NoteStereoNotInThisMode(opts, "scene");
            var scene = FracturingFog.Models.SceneLibrary.Instance.GetByName(opts.SceneName);
            if (scene == null)
            {
                var names = FracturingFog.Models.SceneLibrary.Instance.Scenes
                    .ConvertAll(s => s.Name);
                Console.Error.WriteLine(
                    $"Scene '{opts.SceneName}' not found in scenes.json. " +
                    $"Available: {(names.Count == 0 ? "(none)" : string.Join(", ", names))}");
                return 3;
            }

            var encodePreset = opts.SlideshowEncode switch
            {
                BatchLossless.LosslessH264Mp4 => FfmpegEncoder.Preset.LosslessH264Mp4,
                BatchLossless.Ffv1Mkv         => FfmpegEncoder.Preset.Ffv1Mkv,
                _                             => FfmpegEncoder.Preset.HighQualityH264Mp4,
            };

            bool sceneGif = opts.SlideshowEncode == BatchLossless.Gif;
            var sceneOpts = new FracturingFog.Export.SceneVideoOptions
            {
                Width = opts.Width,
                Height = opts.Height,
                Encode = encodePreset,
                EncodeGif = sceneGif,
                OutputPath = opts.OutputPath,
                KeepFrames = opts.KeepFrames,
                DebugOverlay = opts.SceneDebugOverlay,   // #1065
                Warp = opts.Warp, WarpRate = opts.WarpRate,   // #523
                Settings = new FracturingFog.Abstractions.Animation.SceneRenderSettings
                {
                    Fps = opts.VideoFps,
                    MotionBlurSubframes = opts.MotionBlurSubframes,
                    ShutterFraction = opts.ShutterFraction,
                },
            };

            int outW = opts.Width & ~1;
            int outH = opts.Height & ~1;
            Console.WriteLine($"Batch scene render");
            Console.WriteLine($"  scene       : {scene.Name}  ({scene.Shots.Count} shots, {scene.TotalDurationSeconds:G4}s authored)");
            Console.WriteLine($"  size        : {outW}x{outH}  fps: {opts.VideoFps}");
            Console.WriteLine($"  motion blur : {opts.MotionBlurSubframes} subframe(s), shutter {opts.ShutterFraction:G3}");
            Console.WriteLine($"  encode      : {(sceneGif ? "GIF (built-in)" : encodePreset.ToString())}");
            if (opts.SceneDebugOverlay) Console.WriteLine("  overlay     : scene debug (burned in)");
            Console.WriteLine($"  out         : {opts.OutputPath}");

            if (sceneGif && opts.VideoFps > FracturingFog.Imaging.GifFolderEncoder.MaxFaithfulFps)
                Console.WriteLine($"  note        : GIF frames can't be shorter than 1/{FracturingFog.Imaging.GifFolderEncoder.MaxFaithfulFps} s — {opts.VideoFps} fps plays back slower.");
            if (!sceneGif && !FfmpegEncoder.IsAvailable())
                Console.WriteLine("  note        : ffmpeg not found — will keep the PNG sequence instead of encoding.");

            // Phase 7 (#266) — deterministic audio-reactive export: analyse the
            // scene's audio file into a seekable modulation source, sampled at each
            // frame's scene time, and mux it into the encoded video. Headless, so no
            // live capture; reproducible from the file alone.
            if (scene.AudioTracks is { Count: > 0 } && !string.IsNullOrWhiteSpace(scene.AudioFilePath))
            {
                string? ff = FfmpegEncoder.FindFfmpeg();
                if (ff != null)
                {
                    var baked = FracturingFog.Audio.OfflineAudioAnalysis.AnalyzeFile(scene.AudioFilePath, ff);
                    if (baked != null)
                    {
                        sceneOpts.AudioSource = baked;
                        sceneOpts.AudioMuxPath = scene.AudioFilePath;
                        Console.WriteLine($"  audio       : {scene.AudioFilePath}  (audio-reactive)");
                    }
                    else Console.WriteLine($"  audio       : could not analyse '{scene.AudioFilePath}' — rendering silent.");
                }
            }

            var progress = new ConsoleProgress("Frames");
            var result = FracturingFog.Export.SceneVideoRenderer.Render(
                scene, sceneOpts,
                (frac, line) => progress.Report(frac, line),
                CancellationToken.None);
            progress.Finish(result.Ok ? $"frames={result.FramesWritten}" : "incomplete");

            if (result.Ok)
            {
                if (!string.IsNullOrEmpty(result.VideoPath))
                    Console.WriteLine($"Scene saved: {result.VideoPath}");
                else if (!string.IsNullOrEmpty(result.FrameFolder))
                    Console.WriteLine($"PNG sequence kept at: {result.FrameFolder}");
                return 0;
            }

            Console.Error.WriteLine(result.Message ?? "Scene render failed.");
            // ffmpeg-missing left a recoverable PNG sequence — not a hard failure.
            return string.IsNullOrEmpty(result.FrameFolder) ? 4 : 1;
        }

        // ── Full-precision centre (#1233) ─────────────────────────────────────

        /// <summary>The --x/--y centre when either was given in limb form
        /// (Hi|Lo|…), else null (plain decimals stay doubles, as before).</summary>
        internal static FracturingFog.FFMath.DeepComplex? CliCentre(BatchOptions opts)
        {
            if (opts.CliExactCentre() is { } exact) return exact.ToDeep();   // #1860: its OD split
            if (opts.CenterXLimbs == null && opts.CenterYLimbs == null) return null;
            if (opts.CenterX == null || opts.CenterY == null) return null;
            var x = opts.CenterXLimbs ?? new[] { opts.CenterX.Value, 0, 0, 0, 0, 0, 0, 0 };
            var y = opts.CenterYLimbs ?? new[] { opts.CenterY.Value, 0, 0, 0, 0, 0, 0, 0 };
            return FracturingFog.FFMath.DeepComplex.FromLimbs(x[0], x[1], x[2], x[3], x[4], x[5], x[6], x[7],
                                                              y[0], y[1], y[2], y[3], y[4], y[5], y[6], y[7]);
        }

        // ── Depth past OD / double (#1860, epic #1428 C10) ───────────────────────

        /// <summary>#1860 — the view's depth past OD: the exact centre (--x / --y text, else
        /// the region's when its centre is used) and log10 of the zoom (--zoom, else the
        /// region's; NaN with neither).</summary>
        internal static (FracturingFog.FFMath.ExactCentre? Exact, double ZoomLog10) ResolveDepth(BatchOptions opts, FractalRegion? region)
        {
            var exact = opts.CliExactCentre()
                ?? (opts.CenterX == null && opts.CenterY == null ? region?.CentreExact : null);
            double zl = opts.Zoom != null ? opts.ZoomLog10Value : region?.ZoomLog10Value ?? double.NaN;
            return (exact, zl);
        }

        /// <summary>#1860 — the log zoom a request / calculator carries: past double, else NaN
        /// (the double zoom is the zoom, unchanged).</summary>
        internal static double PastDouble(double zoomLog10)
            => double.IsFinite(zoomLog10) && FracturingFog.ViewState.ZoomLog.BeyondDouble(zoomLog10) ? zoomLog10 : double.NaN;

        /// <summary>#1860 — a zoom's natural log: from its log10 past double, else Math.Log.</summary>
        internal static double LnZoom(double zoom, double zoomLog10)
            => double.IsNaN(PastDouble(zoomLog10)) ? Math.Log(zoom) : zoomLog10 * Math.Log(10.0);

        /// <summary>#1860 — a frame's zoom from its natural log: Math.Exp as before within
        /// double, else double.MaxValue with the log10 to carry.</summary>
        internal static (double Zoom, double Log10) ZoomFromLn(double ln)
        {
            double l10 = ln / Math.Log(10.0);
            if (!double.IsNaN(PastDouble(l10))) return (double.MaxValue, l10);
            double z = Math.Exp(ln);
            return (double.IsFinite(z) ? z : double.MaxValue, double.NaN);
        }

        /// <summary>#1860 — a view past the Extreme tier's ceiling renders in the Unbounded
        /// tier (#1861), as the live wheel promotes it.</summary>
        internal static QualityPreset QualityForDepth(QualityPreset q, double zoomLog10)
        {
            if (!(zoomLog10 > Math.Log10(QualityPreset.Extreme.ZoomMax)) || q.Tier >= QualityTier.Unbounded) return q;
            Console.WriteLine($"  note    : zoom 1e{zoomLog10:F0} is past the {q.Name} tier; rendering in {QualityPreset.Unbounded.Name}.");
            return QualityPreset.Unbounded;
        }

        /// <summary>A poster request centred on <paramref name="c"/> (all 8 limbs).</summary>
        internal static PosterRequest WithCentre(PosterRequest req, FracturingFog.FFMath.DeepComplex c) => req with
        {
            CenterX = c.Re.X0, CenterXLo = c.Re.X1, CenterX2 = c.Re.X2, CenterX3 = c.Re.X3,
            CenterX4 = c.Re.X4, CenterX5 = c.Re.X5, CenterX6 = c.Re.X6, CenterX7 = c.Re.X7,
            CenterY = c.Im.X0, CenterYLo = c.Im.X1, CenterY2 = c.Im.X2, CenterY3 = c.Im.X3,
            CenterY4 = c.Im.X4, CenterY5 = c.Im.X5, CenterY6 = c.Im.X6, CenterY7 = c.Im.X7,
        };

        /// <summary>A transient region carrying a centre's limbs for the
        /// region-limb frame path (all eight since #1320; the QD-only families
        /// read the first four).</summary>
        private static FractalRegion LimbRegion(FracturingFog.FFMath.DeepComplex c, FractalType t) => new()
        {
            FractalType = t,
            Centre = c,
        };

        /// <summary>One Mandelbrot video frame at the full octuple-double centre.</summary>
        private static uint[] RenderDeepMandelFrame(
            FracturingFog.FFMath.DeepComplex c, int w, int h, double zoom, int iter, IColorMap theme, int adaptive,
            QualityPreset quality, double blaTolerance = FracturingFog.FFMath.BlaTable.DefaultEpsilon,
            FracturingFog.Rendering.AdaptiveAa? aa = null, bool solidRegionSkip = false, bool solidRegionAuto = true,
            FractalParameters? moireFp = null, FracturingFog.FFMath.ExactCentre? exact = null, double zoomLog10 = double.NaN)
        {
            var calc = new MandelbrotCalculator(w, h)
            {
                BlaTolerance = blaTolerance,   // #1275
                SolidRegionSkip = solidRegionSkip,   // #1343
                SolidRegionAuto = solidRegionAuto,   // #1394
                LaMode = moireFp?.DeepLa ?? DeepLaMode.Auto,   // #1629
                InteriorAlpha = moireFp?.InteriorAlpha ?? 255,   // #1283
                CenterX = c.Re.X0, CenterXLo = c.Re.X1, CenterX2 = c.Re.X2, CenterX3 = c.Re.X3,
                CenterX4 = c.Re.X4, CenterX5 = c.Re.X5, CenterX6 = c.Re.X6, CenterX7 = c.Re.X7,
                CenterY = c.Im.X0, CenterYLo = c.Im.X1, CenterY2 = c.Im.X2, CenterY3 = c.Im.X3,
                CenterY4 = c.Im.X4, CenterY5 = c.Im.X5, CenterY6 = c.Im.X6, CenterY7 = c.Im.X7,
                Zoom = zoom,
                MaxIterations = iter,
                ColorMap = CategoryThemes.With(theme, moireFp),   // #2267
                Quality = quality,
            };
            calc.SetDepth(exact, zoomLog10);   // #1860: past OD / double
            FracturingFog.Rendering.HeadlessGpu.Attach(calc);   // #1611 — batch on the GPU
            calc.Calculate(CancellationToken.None);
            NoteGpuRoute(calc);
            var ss = FracturingFog.Rendering.Supersampling.AccumulateMandelbrot(calc, quality.AaSamples,
                aa ?? FracturingFog.Rendering.AdaptiveAa.Off, CancellationToken.None, adaptive);   // #1344, #1381
            FracturingFog.Rendering.Supersampling.FinishHistogramEq(calc, in ss, adaptive);
            FracturingFog.Rendering.Lighting.ScreenSpacePost.ApplySsao2D(calc, moireFp);   // #1448
            var buf = CopyBuffer(calc.ColorBuffer, w, h);
            PaletteWarp.Turn(buf, w * h, theme, FractalType.Mandelbrot, moireFp);   // #523
            CompositeInteriorAlpha(buf, w, h, theme, moireFp);
            ApplyMoire(buf, w, h, moireFp, c.Re.X0, c.Im.X0, zoom);   // #1488
            return buf;
        }

        // ── Auto-explore (#1190) ──────────────────────────────────────────────

        private static FracturingFog.FFMath.DeepComplex StartCenter(double cx, double cy, FractalRegion? limbs)
            => limbs == null
                ? new FracturingFog.FFMath.DeepComplex(cx, cy)
                : FracturingFog.FFMath.DeepComplex.FromLimbs(
                    limbs.CenterX, limbs.CenterXLo, limbs.CenterX2, limbs.CenterX3,
                    limbs.CenterX4, limbs.CenterX5, limbs.CenterX6, limbs.CenterX7,
                    limbs.CenterY, limbs.CenterYLo, limbs.CenterY2, limbs.CenterY3,
                    limbs.CenterY4, limbs.CenterY5, limbs.CenterY6, limbs.CenterY7);

        /// <summary>Run the --explore beam search from the start view and report
        /// it; writes --explore-regions when asked. Null (after printing why) when
        /// the family cannot be explored or the start view cannot be probed.</summary>
        internal static FracturingFog.Abstractions.Explore.ExploreView? RunExplore(
            BatchOptions opts, FractalType frType, QualityPreset quality, IColorMap theme,
            FractalParameters fp, FracturingFog.FFMath.DeepComplex start, double zoom, FractalRegion? sourceRegion,
            FracturingFog.FFMath.ExactCentre? startExact = null, double startZoomLog10 = double.NaN)
        {
            if (!FracturingFog.Abstractions.Explore.AutoExplorer.Supports(frType))
            {
                Console.Error.WriteLine($"batch: --explore does not support {frType} (3D, stochastic and non-pannable families are excluded).");
                return null;
            }
            var o = opts.Explore! with { MaxZoom = FracturingFog.Abstractions.Explore.AutoExplorer.MaxZoomFor(frType) };
            var template = new PosterRequest
            {
                FractalType = frType, ColorMap = theme, Quality = quality, FractalParameters = fp,
                Path = string.Empty, Format = FracturingFog.Imaging.ImageFileFormat.Png,
            };
            Console.WriteLine($"Auto-explore  {FracturingFog.Abstractions.Explore.AutoExplorer.FormatSpec(o)}");
            var sw = Stopwatch.StartNew();
            var result = FracturingFog.Abstractions.Explore.AutoExplorer.Run(
                new FracturingFog.Abstractions.Explore.ExploreView(start, zoom, startExact, startZoomLog10), o,
                FracturingFog.Explore.ExploreProbe.For(template, o.ProbeSize));
            if (result.Best == null)
            {
                Console.Error.WriteLine($"batch: --explore could not probe {frType} at the start view.");
                return null;
            }
            Console.WriteLine($"  {result.Probes} probes, {sw.ElapsedMilliseconds} ms, stop: {result.Stop}");
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var n in result.Best.Path())
                Console.WriteLine($"  L{n.Level}  x={n.View.Center.Re.X0.ToString("G17", inv)} y={n.View.Center.Im.X0.ToString("G17", inv)} "
                                + $"zoom={FracturingFog.ViewState.ZoomLog.Format(n.View.Zoom, n.View.ZoomLog10)}  score {n.Score.Total.ToString("F3", inv)}");
            Console.WriteLine($"  best: {result.Best.Score}");

            if (!string.IsNullOrWhiteSpace(opts.ExploreRegionsPath))
            {
                var regions = ExploreRegions(result, frType, quality, o.Seed, sourceRegion);
                EnsureDirectoryForFile(opts.ExploreRegionsPath!);
                File.WriteAllText(opts.ExploreRegionsPath!, System.Text.Json.JsonSerializer.Serialize(
                    regions, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine($"  regions: {regions.Count} written to {opts.ExploreRegionsPath}");
            }
            return result.Best.View;
        }

        /// <summary>The finalists as regions (best first), in the plain-list
        /// JSON shape Import Regions reads.</summary>
        internal static System.Collections.Generic.List<FractalRegion> ExploreRegions(
            FracturingFog.Abstractions.Explore.AutoExploreResult result, FractalType frType,
            QualityPreset quality, int seed, FractalRegion? sourceRegion)
        {
            var regions = new System.Collections.Generic.List<FractalRegion>();
            int k = 0;
            foreach (var n in result.Finalists)
            {
                var c = n.View.Center;
                var q = FracturingFog.Abstractions.Explore.MinibrotJump.QualityFor(quality, n.View.Zoom);
                regions.Add(new FractalRegion
                {
                    Name = $"Explore {frType} seed {seed} #{++k}",
                    FractalType = frType,
                    CenterX = c.Re.X0, CenterXLo = c.Re.X1, CenterX2 = c.Re.X2, CenterX3 = c.Re.X3,
                    CenterX4 = c.Re.X4, CenterX5 = c.Re.X5, CenterX6 = c.Re.X6, CenterX7 = c.Re.X7,
                    CenterY = c.Im.X0, CenterYLo = c.Im.X1, CenterY2 = c.Im.X2, CenterY3 = c.Im.X3,
                    CenterY4 = c.Im.X4, CenterY5 = c.Im.X5, CenterY6 = c.Im.X6, CenterY7 = c.Im.X7,
                    Zoom = n.View.Zoom,
                    ZoomLog10 = PastDouble(n.View.ZoomLog10Value) is var zl && !double.IsNaN(zl) ? zl : null,   // #1878
                    Iterations = q.ComputeIterationsLog10(n.View.ZoomLog10Value),
                    QualityPreset = q,
                    // The start region's per-family snapshot (Julia constant, ...).
                    Params = sourceRegion?.Params,
                });
                if (n.View.Exact is { } ex) regions[^1].SetCentreExact(ex);   // #1878
            }
            return regions;
        }

        internal static (double cx, double cy, double zoom, int iter,
                        FractalType frType, QualityPreset quality, string? regionName)
            ResolveRegion(BatchOptions opts)
        {
            FractalRegion? region = null;
            if (!string.IsNullOrWhiteSpace(opts.RegionName))
            {
                region = FractalRegionLibrary.Instance.FindByName(opts.RegionName!);
                if (region == null)
                    throw new InvalidOperationException(
                        $"Region '{opts.RegionName}' not found. Names are case-insensitive; check user/regions.json.");
            }

            double cx, cy, zoom;
            int iter;
            FractalType frType;
            QualityPreset quality;

            if (region != null)
            {
                cx = opts.CenterX ?? region.CenterX;
                cy = opts.CenterY ?? region.CenterY;
                zoom = opts.Zoom ?? region.Zoom;
                iter = opts.Iterations ?? (region.Iterations > 0 ? region.Iterations : 1000);
                frType = opts.FractalType != FractalType.Mandelbrot ? opts.FractalType : region.FractalType;
                quality = !string.Equals(opts.QualityName, "Standard", StringComparison.OrdinalIgnoreCase)
                    ? QualityPreset.FromName(opts.QualityName)
                    : (region.QualityPreset ?? QualityPreset.Standard);
            }
            else if (opts.Explore != null && opts.CenterX == null)
            {
                // #1190 — --explore alone starts from the family's home view.
                var home = new FracturingFog.ViewState.FractalViewState();
                home.SnapToFractalDefault(opts.FractalType);
                (cx, cy, zoom) = (home.CenterX, home.CenterY, home.Zoom);
                iter = opts.Iterations ?? 1000;
                frType = opts.FractalType;
                quality = QualityPreset.FromName(opts.QualityName);
            }
            else
            {
                cx = opts.CenterX!.Value;
                cy = opts.CenterY!.Value;
                zoom = opts.Zoom!.Value;
                iter = opts.Iterations ?? 1000;
                frType = opts.FractalType;
                quality = QualityPreset.FromName(opts.QualityName);
            }
            quality = QualityForDepth(quality, ResolveDepth(opts, region).ZoomLog10);   // #1860

            return (cx, cy, zoom, iter, frType, quality, region?.Name);
        }

        private static IColorMap ResolveTheme(string name)
        {
            // Exact match first.
            var theme = FracturingFog.Models.ColorPalette.GetPaletteByName(name);
            if (!IsDefaultHsvFallback(theme, name)) return theme;

            // Case-insensitive retry against the full palette list. Shells often
            // mangle case (Tab-completion, lower-case habits), so a name like
            // "hsv" or "chromostereopsis ember/frost" should still hit.
            var names = FracturingFog.Models.ColorPalette.GetPaletteNames();
            foreach (var n in names)
            {
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
                    return FracturingFog.Models.ColorPalette.GetPaletteByName(n);
            }

            // Miss. Warn loudly so the user notices the silent HSV fallback,
            // and surface up to 5 nearest matches to catch typos like
            // "Chromosteropsis" vs "Chromostereopsis".
            Console.Error.WriteLine($"batch: theme '{name}' not found — falling back to HSV.");
            var suggestions = NearestThemeNames(name, names, 5);
            if (suggestions.Count > 0)
                Console.Error.WriteLine($"  did you mean: {string.Join(", ", suggestions)}");
            return theme;
        }

        private static bool IsDefaultHsvFallback(IColorMap theme, string requested)
        {
            // GetPaletteByName returns a fresh HsvPalette when the name misses.
            // It also legitimately returns the real HSV palette when the user
            // asked for "HSV". Distinguish by checking the requested name.
            if (theme is not FracturingFog.Models.HsvPalette) return false;
            return !string.Equals(requested, FracturingFog.Models.HsvPalette.Name, StringComparison.OrdinalIgnoreCase);
        }

        private static System.Collections.Generic.List<string> NearestThemeNames(
            string query, System.Collections.Generic.List<string> names, int max)
        {
            string q = query.ToLowerInvariant();
            var scored = new System.Collections.Generic.List<(int dist, string name)>(names.Count);
            foreach (var n in names)
            {
                int d = LevenshteinDistance(q, n.ToLowerInvariant());
                scored.Add((d, n));
            }
            scored.Sort((a, b) => a.dist.CompareTo(b.dist));
            // Only keep suggestions that are reasonably close — beyond half the
            // query length the suggestion is noise.
            int cutoff = System.Math.Max(3, q.Length / 2);
            var result = new System.Collections.Generic.List<string>();
            foreach (var (dist, n) in scored)
            {
                if (dist > cutoff) break;
                result.Add(n);
                if (result.Count >= max) break;
            }
            return result;
        }

        private static int LevenshteinDistance(string a, string b)
        {
            if (a.Length == 0) return b.Length;
            if (b.Length == 0) return a.Length;
            var prev = new int[b.Length + 1];
            var curr = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                curr[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    curr[j] = System.Math.Min(
                        System.Math.Min(curr[j - 1] + 1, prev[j] + 1),
                        prev[j - 1] + cost);
                }
                (prev, curr) = (curr, prev);
            }
            return prev[b.Length];
        }

        private static string ResolveImageOutputPath(BatchOptions opts, string? regionName, FractalType frType)
        {
            string outPath = opts.OutputPath;

            // If the user gave a directory or a path without an image extension,
            // synthesize a filename.
            bool isDirHint = outPath.EndsWith('/') || outPath.EndsWith('\\') || Directory.Exists(outPath);
            // Every extension GuessImageFormat recognises counts as a file path;
            // otherwise a typed `foo.exr` / `foo.jpg` is mistaken for a directory
            // and a synthesized `.png` lands inside it (roadmap S7, #394, #1543).
            bool hasImageExt = BatchOutputPath.HasImageExtension(outPath);

            if (isDirHint || !hasImageExt)
            {
                string baseName = !string.IsNullOrEmpty(opts.OutputName)
                    ? Path.GetFileNameWithoutExtension(opts.OutputName!)
                    : BuildBaseName(regionName, frType,
                        opts.CenterX ?? 0, opts.CenterY ?? 0,
                        opts.Zoom ?? 1, opts.ThemeName);
                Directory.CreateDirectory(outPath);
                outPath = Path.Combine(outPath, baseName + ".png");
            }

            return outPath;
        }

        internal static string BuildBaseName(
            string? regionName, FractalType frType,
            double cx, double cy, double zoom, string theme, double zoomLog10 = double.NaN)
        {
            string safeRegion = string.IsNullOrEmpty(regionName)
                ? "manual"
                : SanitizeFileName(regionName!);
            string safeTheme = SanitizeFileName(theme);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            return $"FF_{frType}_{safeRegion}_{safeTheme}_z{FracturingFog.ViewState.ZoomLog.Format(zoom, zoomLog10, 4)}_{stamp}".Replace(' ', '_');
        }

        private static string SanitizeFileName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Replace(' ', '_');
        }

        private static FracturingFog.Imaging.ImageFileFormat GuessImageFormat(string path) =>
            Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".bmp" => FracturingFog.Imaging.ImageFileFormat.Bmp,
                ".tif" or ".tiff" => FracturingFog.Imaging.ImageFileFormat.Tiff,
                ".jpg" or ".jpeg" => FracturingFog.Imaging.ImageFileFormat.Jpeg,
                ".gif" => FracturingFog.Imaging.ImageFileFormat.Gif,
                ".webp" => FracturingFog.Imaging.ImageFileFormat.Webp,
                // roadmap S7: a typed `.exr` --out routes through OpenExrWriter
                // (scene-linear HDR half RGBA) even without --aov-exr.
                ".exr" => FracturingFog.Imaging.ImageFileFormat.Exr,
                _ => FracturingFog.Imaging.ImageFileFormat.Png,
            };

        private static void EnsureDirectoryForFile(string filePath)
        {
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }
    }
}
