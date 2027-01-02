// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Batch/BatchOptions.cs
// Parsed command-line options for headless --batch processing.
// Flag reference: BatchFlagCatalog (also the source of --batch --help).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Rendering.Lighting;

namespace FracturingFog.Batch
{
    public enum BatchMode { Image, Video, Slideshow, Scene, Regrade, Relight }

    /// <summary>#1611 — <c>--gpu</c>: where the fractal is computed.</summary>
    public enum BatchGpuMode
    {
        /// <summary>The GPU when there is one, else the CPU (the live view's default).</summary>
        Auto,
        /// <summary>The GPU; an error exit when there is no GPU compute.</summary>
        On,
        /// <summary>The CPU only.</summary>
        Off,
    }

    /// <summary>#1788 — <c>--gpu-deep</c>: GPU deep zoom (perturbation).</summary>
    public enum BatchGpuDeepMode
    {
        /// <summary>As the live view resolves it: FF_GPU_PERTURB, the measured route, the default.</summary>
        Auto,
        /// <summary>On (the Control Center toggle ticked).</summary>
        On,
        /// <summary>Off (the toggle unticked).</summary>
        Off,
    }

    /// <summary>#1788 — <c>--deep-route-calibration</c>.</summary>
    public enum BatchDeepRouteMode
    {
        /// <summary>Use the stored per-device calibration; never run a pass.</summary>
        Auto,
        /// <summary>Ignore it: the fixed defaults (FF_DEEP_ROUTE_CALIBRATION=0).</summary>
        Off,
        /// <summary>Run a calibration pass before rendering and store it.</summary>
        Force,
    }

    /// <summary>Per-light point / spot override parsed from the <c>--lightN-*</c>
    /// flags (roadmap S8, #404). Every field is nullable so BatchRenderer applies
    /// only what the user actually passed onto <c>fp.Lighting.LightN</c>; unset
    /// fields keep the light's existing value. <see cref="HasAny"/> reports whether
    /// this light carried any override at all.</summary>
    public sealed class BatchLightOverride
    {
        public LightType? Type { get; set; }
        public double? Intensity { get; set; }         // 0..4 (0 = off)
        public double? Theta { get; set; }             // directional aim / spot cone axis
        public double? Phi { get; set; }
        public double? PosX { get; set; }              // world position (point / spot)
        public double? PosY { get; set; }
        public double? PosZ { get; set; }
        public double? Range { get; set; }             // 0..100 (0 = pure inverse-square)
        public double? SpotInnerDeg { get; set; }      // spot cone half-angles (degrees)
        public double? SpotOuterDeg { get; set; }
        public uint? Color { get; set; }               // packed 0xAARRGGBB
        public double? AreaAngularRadius { get; set; }  // 0..90 deg (0 = punctual / sharp)

        public bool HasAny =>
            Type.HasValue || Intensity.HasValue || Theta.HasValue || Phi.HasValue
            || PosX.HasValue || PosY.HasValue || PosZ.HasValue || Range.HasValue
            || SpotInnerDeg.HasValue || SpotOuterDeg.HasValue || Color.HasValue
            || AreaAngularRadius.HasValue;
    }

    /// <summary>
    /// Mirrors VideoDialog.LosslessEncodeChoice so the CL batch path offers
    /// the same lossless encoder presets the interactive Video dialog does.
    /// None = WMF H.264 MP4 (built-in Mp4Writer, no ffmpeg required).
    /// </summary>
    public enum BatchLossless
    {
        None,
        LosslessH264Mp4,
        Ffv1Mkv,
        HighQualityH264Mp4,
        /// <summary>#1053 — looping animated GIF via the built-in encoder (no
        /// ffmpeg, no audio). <c>--encode gif</c> only (slideshow / scene).</summary>
        Gif,
    }

    public sealed class BatchOptions
    {
        public BatchMode Mode { get; set; } = BatchMode.Image;

        // Region/coords source — Region takes precedence when set.
        public string? RegionName { get; set; }
        /// <summary>#1249 — saved equation (User Equation / Sandbox / User Bulb) by name.</summary>
        public string? EquationName { get; set; }
        /// <summary>#1249 — inline equation source, already decoded (\n → newline).</summary>
        public string? EquationSource { get; set; }
        public FractalType FractalType { get; set; } = FractalType.Mandelbrot;
        public double? CenterX { get; set; }
        public double? CenterY { get; set; }

        /// <summary>#1233 — the full-precision centre when --x / --y were given in
        /// limb form (<c>Hi|Lo|…</c>, up to 8 octuple-double limbs; index 0 =
        /// <see cref="CenterX"/>). Null for a plain decimal, which stays a double
        /// exactly as before.</summary>
        public double[]? CenterXLimbs { get; set; }
        public double[]? CenterYLimbs { get; set; }

        /// <summary>#1860 (epic #1428, C10) — the --x / --y text as given, read again for
        /// the exact centre (<see cref="CliExactCentre"/>) when it holds more than OD can.</summary>
        public string? CenterXText { get; set; }
        public string? CenterYText { get; set; }
        public double? Zoom { get; set; }

        /// <summary>#1860 — log10 of --zoom, set only past double's range ("--zoom 1e500"),
        /// where <see cref="Zoom"/> holds double.MaxValue.</summary>
        public double? ZoomLog10 { get; set; }

        /// <summary>#1860 — log10 of the --zoom given: <see cref="ZoomLog10"/> past double,
        /// else log10(<see cref="Zoom"/>); NaN without --zoom.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public double ZoomLog10Value => ZoomLog10 ?? (Zoom is double z ? Math.Log10(z) : double.NaN);

        /// <summary>#1860 — the exact centre --x / --y give when either holds more digits
        /// than octuple-double (read as the live CX / CY boxes read them, #1833), else null.
        /// Needs both.</summary>
        public FracturingFog.FFMath.ExactCentre? CliExactCentre()
        {
            if (CenterXText == null || CenterYText == null) return null;
            var vs = new FracturingFog.ViewState.FractalViewState();
            return FracturingFog.ViewState.ViewCentreText.Apply(vs, CenterXText, CenterYText) ? vs.CenterExact : null;
        }
        public int? Iterations { get; set; }
        /// <summary>#1615 — a Kalles Fraktaler location (.kfr) supplying the centre,
        /// zoom and iteration count; explicit --x / --y / --zoom / --iter win.</summary>
        public string? KfrPath { get; set; }

        /// <summary>#1649 — the formula and turn <see cref="ResolveKfr"/> took from the file, for the log.</summary>
        public string? KfrSummary { get; private set; }

        /// <summary>#2230 — a Fragmentarium script (.frag) whose controls and preset set the User
        /// Bulb's parameters, camera, light and quality (<see cref="ResolveFrag"/>).</summary>
        public string? FragImportPath { get; set; }
        /// <summary>#2230 — the script's preset; null = its default one.</summary>
        public string? FragPresetName { get; set; }
        /// <summary>#2230 — the script, read by <see cref="ResolveFrag"/>.</summary>
        public FracturingFog.Models.FragmentariumFile? FragFile { get; private set; }
        /// <summary>#2231 — the script's distance function becomes the equation, unless one is given.</summary>
        public bool TranslateFrag => EquationName == null && EquationSource == null;

        // Color theme by name. Default = HSV.
        public string ThemeName { get; set; } = BatchDefaults.ThemeName;

        // Output dimensions.
        public int Width { get; set; } = BatchDefaults.Width;
        public int Height { get; set; } = BatchDefaults.Height;

        // Output path. Treated as folder when video, file when image.
        public string OutputPath { get; set; } = "";
        public string? OutputName { get; set; }

        // Quality preset name. Default Standard.
        public string QualityName { get; set; } = BatchDefaults.QualityName;

        // Video-specific.
        public double VideoSeconds { get; set; } = 20.0;
        /// <summary>#1699 — --seconds was given (a script video otherwise lasts the script).</summary>
        public bool VideoSecondsSet { get; set; }
        public int VideoFps { get; set; } = 30;
        // Start zoom for video. Defaults to 0.5 (classic full view).
        public double VideoStartZoom { get; set; } = 0.5;
        // True when --start-zoom was given explicitly (3D dolly otherwise picks
        // its own wide establishing zoom, #947).
        public bool VideoStartZoomSet { get; set; }
        // When true, render in reverse: start at target, animate back to full view.
        public bool VideoReverse { get; set; }

        // #947 — per-family motion. See VideoMotionMode.
        public VideoMotionMode VideoMotion { get; set; } = VideoMotionMode.Auto;
        /// <summary>#1438 — --video-motion was given: a slideshow then ignores its preset's own motion.</summary>
        public bool VideoMotionSet { get; set; }
        // Raymarched 3D only: sweep the camera azimuth this many degrees over the
        // video (on top of the dolly / hold). 0 = no orbit.
        public double VideoOrbitDegrees { get; set; }
        /// <summary>#1438 — --orbit was given (as <see cref="VideoMotionSet"/>).</summary>
        public bool VideoOrbitSet { get; set; }
        // Disable the default constant drift on Julia / Phoenix / Glynn zooms.
        public bool VideoNoDrift { get; set; }
        // Seed for the randomised motion bits (Ken-Burns target, drift path) so a
        // batch render is reproducible.
        public int VideoSeed { get; set; }

        // Lossless encoding preset for video mode. None → built-in WMF MP4 writer.
        public BatchLossless Lossless { get; set; } = BatchLossless.None;

        // ── Slideshow mode ────────────────────────────────────────────────
        /// <summary>Name of a saved SlideshowConfig preset in the library to
        /// drive timing + filters. When null, the active config is used.</summary>
        public string? SlideshowConfigName { get; set; }
        /// <summary>Cap the headless slideshow's total wall-clock duration in
        /// seconds (encoded playback length). 0 = single full pass over the
        /// resolved region/theme set without looping.</summary>
        public double SlideshowSeconds { get; set; } = 60.0;
        /// <summary>ffmpeg preset for the final encode in slideshow mode.
        /// Defaults to HighQualityH264Mp4 (CRF 18, broad-compat).</summary>
        public BatchLossless SlideshowEncode { get; set; } = BatchLossless.HighQualityH264Mp4;
        /// <summary>Synonym of the "Slideshow: More Colors" context-menu item:
        /// when true the cycler runs 8 themes per region (Color Focus, shorter
        /// per-theme duration) instead of the default 3 (Region Focus). Affects
        /// batch slideshow cadence only; interactive slideshow honours the
        /// shell-level FocusRegion toggle.</summary>
        public bool MoreColors { get; set; }

        // ── Scene mode (Scene Engine Roadmap S7) ──────────────────────────
        /// <summary>Name of a saved SceneData in scenes.json to render offline.
        /// Required in scene mode.</summary>
        public string? SceneName { get; set; }
        /// <summary>Accumulation motion-blur sub-frames per output frame (1 = off).
        /// Higher = smoother camera/param-motion blur at N× render cost.</summary>
        public int MotionBlurSubframes { get; set; } = 1;
        /// <summary>Open-shutter fraction of the frame interval for motion blur
        /// (0.5 ≈ a 180° shutter). Clamped to (0,1].</summary>
        public double ShutterFraction { get; set; } = 0.5;
        /// <summary>#1065 — scene mode: burn the scene debug overlay (clock, shot,
        /// camera segment + pose) into every frame. Default off.</summary>
        public bool SceneDebugOverlay { get; set; }
        /// <summary>When true (the default), paint the watermark + program-name
        /// sub-line into every emitted frame across image / video / slideshow
        /// batch modes. The CLI flag inverts this: <c>--watermark</c> (alias
        /// <c>--no-watermark</c>) turns the watermark OFF. Batch parity with the
        /// interactive Save flow, which always watermarks. (Scene mode governs
        /// its own watermark through SceneRenderSettings, not this flag.)</summary>
        public bool Watermark { get; set; } = true;

        /// <summary>#2085 — <c>--watermark-name NAME</c>: draw a saved custom watermark
        /// (Watermark Editor) in place of the default "Region - Theme" top line; the
        /// program line stays. Image mode. Null = the default.</summary>
        public string? WatermarkName { get; set; }

        /// <summary>#2085 — <c>--fit crop|more|bars</c>: how the image reconciles its
        /// aspect with the screen the view was framed on (<see cref="FitFrame"/>), as
        /// the Poster form's "When the shapes differ" (#610). crop (default) = the
        /// zoom as given. Without <see cref="FitFrame"/> it has no effect (the
        /// renderer says so).</summary>
        public PosterAspectMode Fit { get; set; } = PosterAspectMode.Aspect;

        /// <summary>#2085 — <c>--fit-frame W,H</c>: the on-screen size (px) the view
        /// was framed on; needed by <c>--fit more</c> / <c>bars</c>.</summary>
        public (int W, int H)? FitFrame { get; set; }

        /// <summary>#2085 — <c>--rotate</c>: render --height × --width and turn it 90°
        /// clockwise, so the file is --width × --height with the view on its side (the
        /// Poster form's "Turn the picture", #190).</summary>
        public bool Rotate { get; set; }

        /// <summary>#2223 — <c>--view-turn DEG</c>: the picture's turn in degrees, clockwise
        /// (the live view's Turn, a 2D camera track key's rotation). A flat 2D still renders
        /// a square canvas at the same pixel size and turns it into the frame
        /// (PosterRequest.ViewTurnDeg). Null = level.</summary>
        public double? ViewTurn { get; set; }

        /// <summary>#2085 — <c>--dpi N</c>: pixels-per-inch stamped into the saved image
        /// so a printer scales it to the poster's physical size (the Poster form's print
        /// quality). Null = the encoder default.</summary>
        public int? Dpi { get; set; }
        /// <summary>#1380 — when true (the default), an image (still) at High /
        /// Ultra / Extreme also runs the quality's temporal AA, the samples the live
        /// view adds while it is still, so the file equals the settled live frame.
        /// <c>--no-taa</c> renders the sub-pixel (MSAA) pass only, for speed.</summary>
        public bool TemporalAa { get; set; } = true;

        /// <summary>#2016 — <c>--aa-samples N</c>: supersamples per pixel (1, 4, 9, 16) in
        /// place of the quality preset's, at any depth (past 1e100 batch renders in the
        /// Unbounded tier, 2×2). 1 also skips temporal AA: one sample per pixel. Null = the
        /// preset's.</summary>
        public int? AaSamples { get; set; }

        /// <summary>#2016 — the values <c>--aa-samples</c> accepts.</summary>
        public static readonly int[] AaSampleChoices = [1, 4, 9, 16];
        /// <summary>#1611 — <c>--gpu auto|on|off</c>. Shallow frames (and, with
        /// FF_GPU_PERTURB=1, deep ones) compute on the GPU as in the live view.</summary>
        public BatchGpuMode Gpu { get; set; } = BatchGpuMode.Auto;
        /// <summary>#1788 — <c>--gpu-deep auto|on|off</c>.</summary>
        public BatchGpuDeepMode GpuDeep { get; set; } = BatchGpuDeepMode.Auto;
        /// <summary>#1788 — <c>--deep-route-calibration auto|off|force</c>.</summary>
        public BatchDeepRouteMode DeepRoute { get; set; } = BatchDeepRouteMode.Auto;
        /// <summary>#1554 — <c>--math-overlay RE,IM[,STEPS]</c>: draw the axes and the
        /// orbit of the pinned point (Mandelbrot: c; Julia: z0) on the still, as the
        /// live view's math overlay does. Null = off.</summary>
        public FracturingFog.ViewState.MathOverlaySpec? MathOverlay { get; set; }

        /// <summary>#1735 — <c>--math-overlay-3d X,Y,Z[,STEPS]</c>: draw the 3D math overlay
        /// (axes, bailout sphere, the orbit of the pinned object-space point under the
        /// fractal's own step, hidden parts dimmed and dashed) on a 3D still, as the live
        /// view does. Null = off.</summary>
        public FracturingFog.ViewState.MathOverlay3DSpec? MathOverlay3D { get; set; }

        /// <summary>#2265 — <c>--trust-overlay</c> and its settings; off without the flag. Its doubts and drift limit
        /// also apply to <see cref="TrustMask"/>.</summary>
        public FracturingFog.Render.TrustOverlaySettings TrustOverlay { get; set; } = new();
        /// <summary>#2265 — <c>--trust-mask PATH</c>. Null = off.</summary>
        public string? TrustMask { get; set; }

        /// <summary>#2235 — <c>--run-report</c>: null = automatic (beside the picture for types that integrate trajectories),
        /// "on" = beside it for any type, "off" = none, else the .json file to write.</summary>
        public string? RunReport { get; set; }
        /// <summary>#2235 — <c>--convergence-check</c>: launches to check, 0 = every one. Null = off.</summary>
        public int? ConvergenceCheck { get; set; }

        /// <summary>#1718 — <c>--math-plane-3d-mesh PATH</c>: also write the Math Plane 3D
        /// scene's visible surfaces, after the map at the current t, as a mesh
        /// (.glb / .gltf / .stl). Null = off.</summary>
        public string? MathPlane3DMesh { get; set; }

        /// <summary>#2285 — write the view's basin measures to this .json file (image mode).</summary>
        public string? BasinStats { get; set; }

        /// <summary>#1718 — the file types <see cref="MathPlane3DMesh"/> writes.</summary>
        public static readonly string[] MathPlane3DMeshExtensions = { ".glb", ".gltf", ".stl" };

        // Keep PNG frame folder after successful video encode. Defaults to false
        // when --lossless is used (frames are intermediate), true otherwise.
        public bool KeepFrames { get; set; }
        public bool KeepFramesSpecified { get; set; }

        public bool Verbose { get; set; }

        // ── Post-FX (parity with interactive ViewState post-processing) ───────
        // Null = "not specified on the command line". Slideshow mode falls back
        // to the named SlideshowConfig.PostFx block when a flag is null; the
        // flag, when present, overrides the preset. Image/Video modes read the
        // flags only (no preset). Brightness/Contrast are BGRA post-passes;
        // Adaptive is histogram-equalization strength applied on the calculator
        // before the colour buffer is read (Mandelbrot only).
        public int? Brightness { get; set; }   // -100..100, 0 = none
        public int? Contrast { get; set; }     // -100..100, 0 = none
        public int? Adaptive { get; set; }     //    0..100, 0 = none (HistogramEq)
        /// <summary>#2290 — the live image Gamma slider, -100..100 (0 = none): gamma =
        /// 2^(value/100), applied after brightness / contrast as the live view does.</summary>
        public int? Gamma { get; set; }

        /// <summary>#523 — how far Warp has moved the colours, in turns (0..1): of a still, or at the
        /// start of a sequence.</summary>
        public double Warp { get; set; }

        /// <summary>#523 — turns per second Warp moves through a video, slideshow or scene.</summary>
        public double WarpRate { get; set; }

        /// <summary>Output-stage view transform / tonemap (roadmap S2, #389).
        /// Null = leave the FractalViewState default (None = identity, byte-
        /// identical). Applied on the poster buffer after brightness/contrast/
        /// gamma, exactly like the interactive path (image mode only today —
        /// the raw video frame path has no post-buffer stage yet).</summary>
        public ViewTransform? ViewTransform { get; set; }

        /// <summary>Export a multi-layer AOV OpenEXR (beauty + normal/depth/AO/
        /// diffuse/specular/shadow/stepcount passes) instead of a flat image
        /// (roadmap S1, #389). Image mode only; forces the .exr writer. AOVs are
        /// meaningful for 3D / relief-raymarch renders (the CPU shade path).</summary>
        public bool AovExr { get; set; }

        /// <summary>ZIP-compress any OpenEXR this run writes (roadmap S7, #394).
        /// Smaller, lossless files; not byte-stable across runtimes, so opt-in.
        /// Ignored for non-EXR output.</summary>
        public bool ExrZip { get; set; }

        // ── Fractal QR code (#1305) ──────────────────────────────────────────
        /// <summary>Text to encode as a scannable QR code composited into the
        /// image. Null = no QR. Image mode only.</summary>
        public string? QrPayload { get; set; }
        public QrErrorCorrection? QrEcc { get; set; }
        public QrStyle? QrStyle { get; set; }
        /// <summary>Pixels per module; 0 / null = auto (largest that fits).</summary>
        public int? QrModulePx { get; set; }
        /// <summary>Forced centre-square size as a fraction of the module.</summary>
        public double? QrDot { get; set; }
        public bool QrInvert { get; set; }
        /// <summary>Skip the post-save decode check.</summary>
        public bool QrNoVerify { get; set; }
        /// <summary>#1401 — preferred mask 0..7 (null = auto).</summary>
        public int? QrMask { get; set; }
        /// <summary>#1401 — search around the start view for the framing (and
        /// mask) whose own pattern best matches the code. Null = no search.</summary>
        public QrSearchOptions? QrSearch { get; set; }
        /// <summary>#1402 — shape the code toward the image (QArt).</summary>
        public bool QrShape { get; set; }
        /// <summary>#1402 — smallest QR version (1..40; null = 1).</summary>
        public int? QrVersion { get; set; }
        // #1409 — Bevel style knobs (null = default).
        public double? QrBevelHeight { get; set; }
        public double? QrBevelWidth { get; set; }
        /// <summary>The <c>--qr-bevel-light</c> spec (<c>theme</c> or <c>AZ,EL</c>), null = theme.</summary>
        public string? QrBevelLight { get; set; }
        public double? QrBevelSpecular { get; set; }
        public double? QrBevelShadow { get; set; }
        // #1410 — extrude into the relief raymarch (null = default).
        public bool QrRelief { get; set; }
        public double? QrReliefHeight { get; set; }
        public double? QrReliefTerrain { get; set; }
        public double? QrReliefMinElevation { get; set; }
        // #1411 — QR tile mesh (null = none / default).
        public string? QrMesh { get; set; }
        public double? QrMeshSize { get; set; }
        public double? QrMeshBase { get; set; }
        public double? QrMeshHeight { get; set; }
        public double? QrMeshTerrain { get; set; }

        /// <summary>The QR options these flags describe, or null without a payload.</summary>
        public QrCodeOptions? BuildQrOptions()
        {
            if (QrPayload is not { } payload) return null;
            QrCodeOptions.TryParseBevelLight(QrBevelLight ?? "theme", out bool fromTheme, out double az, out double el);
            return BuildQrCore(payload) with
            {
                BevelHeight = QrBevelHeight ?? QrCodeOptions.DefaultBevelHeight,
                BevelWidth = QrBevelWidth ?? QrCodeOptions.DefaultBevelWidth,
                BevelLightFromTheme = fromTheme,
                BevelAzimuthDeg = az,
                BevelElevationDeg = el,
                BevelSpecular = QrBevelSpecular ?? QrCodeOptions.DefaultBevelSpecular,
                BevelShadow = QrBevelShadow ?? QrCodeOptions.DefaultBevelShadow,
                Relief = QrRelief,
                ReliefHeight = QrReliefHeight ?? QrCodeOptions.DefaultReliefHeight,
                ReliefTerrain = QrReliefTerrain ?? QrCodeOptions.DefaultReliefTerrain,
                ReliefMinElevationDeg = QrReliefMinElevation ?? QrCodeOptions.DefaultReliefMinElevation,
                MeshSizeMm = QrMeshSize ?? QrCodeOptions.DefaultMeshSizeMm,
                MeshBaseMm = QrMeshBase ?? QrCodeOptions.DefaultMeshBaseMm,
                MeshHeightMm = QrMeshHeight ?? QrCodeOptions.DefaultMeshHeightMm,
                MeshTerrainMm = QrMeshTerrain ?? 0,
            };
        }

        private QrCodeOptions BuildQrCore(string payload) => new QrCodeOptions
        {
            Payload = payload,
            ErrorCorrection = QrEcc ?? QrErrorCorrection.H,
            Style = QrStyle ?? FracturingFog.Imaging.QrStyle.Steer,
            ModulePixels = QrModulePx ?? 0,
            DotFraction = QrDot ?? QrCodeOptions.DefaultDotFraction,
            Invert = QrInvert,
            Verify = !QrNoVerify,
            Mask = QrMask ?? -1,
            Shape = QrShape,
            MinVersion = QrVersion ?? 1,
        };

        /// <summary>Exposure in stops applied before the view transform (roadmap
        /// S2, #389). Null = neutral (0). Only meaningful alongside a non-None
        /// <see cref="ViewTransform"/>, but honoured on its own too.</summary>
        public double? ViewExposureEv { get; set; }

        /// <summary>EXR read-back / regrade input (roadmap S2, #396). When set,
        /// <see cref="Mode"/> is <see cref="BatchMode.Regrade"/>: the batch reads this
        /// scene-linear OpenEXR, applies the <see cref="ViewTransform"/> +
        /// <see cref="ViewExposureEv"/>, and writes the tonemapped result to
        /// <see cref="OutputPath"/> — no fractal render, so no region/coord is
        /// required. Regrade a rendered <c>.exr</c> without re-rendering.</summary>
        public string? RegradeExrInput { get; set; }

        /// <summary>AOV-EXR relight round-trip input (roadmap S1, #718). When set,
        /// <see cref="Mode"/> is <see cref="BatchMode.Relight"/>: the batch reads this
        /// multi-layer AOV OpenEXR, recombines its captured albedo/diffuse/specular/AO
        /// layers via the light compositor under the <c>--relight-*</c> gains, and writes
        /// the relit result to <see cref="OutputPath"/> — no fractal render, so no
        /// region/coord is required. Relight a saved render without re-tracing.</summary>
        public string? RelightFromInput { get; set; }

        /// <summary>Global interior (in-set) alpha, 0..255 (#96). 255 = opaque
        /// (default, legacy pixel-identical); below 255 the interior turns
        /// translucent over the theme's interior background. Null = leave the
        /// FractalParameters default. Mandelbrot 2D only.</summary>
        public int? InteriorAlpha { get; set; }

        /// <summary>#1283: flatten every see-through pixel over this colour (0xFFRRGGBB), so the
        /// output is opaque. Null = the default checkerboard rule.</summary>
        public uint? Flatten { get; set; }

        // Optional fractal-parameter overrides plumbed into FractalParameters.
        // Default null means "leave the FractalParameters default in place".
        public double? BulbPower { get; set; }
        public int? MultibrotExponent { get; set; }
        public string? LSystemPresetName { get; set; }
        public int? LSystemDepth { get; set; }
        public double? PlasmaRoughness { get; set; }
        public int? PlasmaSeed { get; set; }
        public string? FlamePresetName { get; set; }
        public int? FlameIterations { get; set; }
        public double? FlameGamma { get; set; }
        public double? FlameVibrancy { get; set; }

        /// <summary>Saved Lighting &amp; FX preset name (#998), applied over the
        /// region's lighting and under the individual lighting flags.</summary>
        public string? LightingPresetName { get; set; }

        /// <summary>#2018 — the environment recipe applied to this run (Program applies it
        /// before the parse; BatchEntry checks the name).</summary>
        public string? EnvRecipeName { get; set; }

        /// <summary>Saved animation name (#998), played across a video's frames.</summary>
        public string? AnimationName { get; set; }

        /// <summary>#1432 — audio file analysed offline to drive the audio→param
        /// bindings across a video (and muxed into it).</summary>
        public string? AudioPath { get; set; }

        /// <summary>#1432 — <c>--audio-bind</c> bindings, laid over the region's own.</summary>
        public List<FracturingFog.Audio.AudioParamBinding> AudioBinds { get; } = new();

        /// <summary>#1434 — <c>--audio-preset</c>: an audio recipe preset whose bindings
        /// sit between the region's and the <c>--audio-bind</c> ones.</summary>
        public string? AudioPresetName { get; set; }

        /// <summary>#1235 — <c>--video-motion loop</c>: a seamless Misiurewicz
        /// self-similar loop (zoom ×|λ|^n, turn −n·arg λ) instead of a plain zoom.
        /// The video path treats it as Zoom motion with its own endpoints.</summary>
        public bool VideoLoop { get; set; }
        /// <summary>|λ| and arg λ (degrees) for the loop (<c>--loop-multiplier MAG,DEG</c>).</summary>
        public double? LoopMagnitude { get; set; }
        public double? LoopAngleDegrees { get; set; }
        /// <summary>Cycle period p: the palette turns back p iterations per cycle (0 = none).</summary>
        public int? LoopPeriod { get; set; }
        /// <summary>Cycles per loop (null = auto, at least ×2 zoom).</summary>
        public int? LoopCycles { get; set; }

        /// <summary>Auto-explore (#1190): the parsed <c>--explore</c> spec, or
        /// null when the flag is absent. The image / video target becomes the
        /// best view the search finds from the start view.</summary>
        public FracturingFog.Abstractions.Explore.AutoExploreOptions? Explore { get; set; }

        /// <summary>Where <c>--explore-regions</c> writes the finalists (a regions
        /// JSON the Import Regions dialog reads). Only with --explore.</summary>
        public string? ExploreRegionsPath { get; set; }

        // ── Stereo output (#1012) — null / false = keep the lighting block's value ──
        public FracturingFog.Rendering.Lighting.StereoMode? Stereo { get; set; }
        public double? StereoEyeSep { get; set; }         // 0..0.25 world units
        public double? StereoConvergence { get; set; }    // -0.2..0.2 of eye width
        public double? StereoMaxDisparity { get; set; }   // 0..0.15 of width
        public double? StereoFov { get; set; }            // 20..120 degrees
        public FracturingFog.Rendering.Lighting.StereoLayout? StereoLayout { get; set; }
        public bool StereoSwapEyes { get; set; }
        public FracturingFog.Rendering.Lighting.AutostereoPattern? AutostereoPattern { get; set; }
        public double? AutostereoEyeSep { get; set; }     // 0.03..0.4 of width
        public double? AutostereoDepth { get; set; }      // 0.05..0.75
        public int? AutostereoSmoothing { get; set; }     // 0..32 px
        public int? AutostereoLevels { get; set; }        // 0..64
        public bool AutostereoCrossEyed { get; set; }
        public bool AutostereoNoGuideDots { get; set; }
        public int? AutostereoSeed { get; set; }
        public double? AutostereoTemporal { get; set; }   // 0..0.9 (#1013)

        /// <summary>True when any stereo flag was given.</summary>
        public bool HasStereoFlags =>
            Stereo.HasValue || StereoEyeSep.HasValue || StereoConvergence.HasValue || StereoMaxDisparity.HasValue
            || StereoFov.HasValue || StereoLayout.HasValue || StereoSwapEyes
            || AutostereoPattern.HasValue || AutostereoEyeSep.HasValue || AutostereoDepth.HasValue
            || AutostereoSmoothing.HasValue || AutostereoLevels.HasValue || AutostereoCrossEyed
            || AutostereoNoGuideDots || AutostereoSeed.HasValue || AutostereoTemporal.HasValue;

        /// <summary>Per-family settings from repeatable <c>--param Key=Value</c>
        /// (#997), in command-line order. Keys are region-snapshot property names;
        /// the batch renderer validates and applies them (Engine side) after the
        /// region's own family params and before the dedicated flags above.</summary>
        public List<KeyValuePair<string, string>> Params { get; } = new();

        // Acid Warp static pattern knobs (#363). Requires --fractal AcidWarp.
        public int? AcidPattern { get; set; }        // 0..19
        public double? AcidFrequency { get; set; }
        public double? AcidWarpStrength { get; set; }
        public int? AcidSeed { get; set; }

        // Domain-warp post-fx (#363). --domain-warp turns it on; the strength /
        // frequency knobs tune it (and imply it on when supplied).
        public bool DomainWarp { get; set; }
        public double? DomainWarpStrength { get; set; }
        public double? DomainWarpFrequency { get; set; }

        // 2D heightfield relief — Tier-1 core (#363). Any relief flag sets
        // Relief (enabled). Raymarch camera + isolate knobs are a follow-up.
        public bool Relief { get; set; }
        public bool ReliefRaymarch { get; set; }
        public double? ReliefHeight { get; set; }          // > 0
        public double? ReliefDetailGain { get; set; }      // #518 — 0..8, 1 = off
        public int?    ReliefDetailRadius { get; set; }    // #518 — 0..256, 0 = auto
        public double? ReliefHeightGamma { get; set; }     // #518 — 0.05..8, 1 = off
        public double? ReliefStrength { get; set; }        // 0..1
        public double? ReliefLightAzimuth { get; set; }    // 0..360
        public double? ReliefLightElevation { get; set; }  // -90..90
        public double? ReliefShadow { get; set; }          // 0..1
        public bool ReliefAbsolute { get; set; }           // emboss abs-height mode

        // Relief raymarch camera (#363 follow-up). Any camera flag implies relief.
        public double? ReliefCameraAzimuth { get; set; }   // 0..360
        public double? ReliefCameraElevation { get; set; } // -90..90
        public double? ReliefCameraFov { get; set; }       // 1..179
        public double? ReliefCameraZoom { get; set; }      // > 0
        /// <summary>#2187 — the relief camera's orbit centre (x across, y height, z depth).</summary>
        public (double X, double Y, double Z)? ReliefCameraTarget { get; set; }
        /// <summary>#2187 — the relief camera's roll, degrees (positive turns the picture clockwise).</summary>
        public double? ReliefCameraRoll { get; set; }
        public bool ReliefCameraOrtho { get; set; }
        public double? ReliefFarDetail { get; set; }       // #520 — 0.15..1, 1 = off
        public global::FracturingFog.ReliefHeightMode? ReliefHeightMode { get; set; }  // #1026
        public double? ReliefHeightRef { get; set; }       // #1026 — > 0 (fixed mode)
        public double? ReliefHeightBaseline { get; set; }  // #1026 — ≥ 0 (fixed mode)
        public global::FracturingFog.ReliefDetailAnchor? ReliefDetailAnchor { get; set; }  // #1027
        public bool ReliefTrueHeight { get; set; }          // #1027 follow-up
        public double? ReliefTerrainSmoothing { get; set; } // #1035 — 0..0.05 of the short axis
        public bool ReliefNoCanonicalField { get; set; }    // #1028 — Real height at the output size
        public bool ReliefCpu { get; set; }                 // #1620 — trace the relief on the CPU
        public global::FracturingFog.ReliefHeightSource? ReliefHeightSource { get; set; }  // #1029
        public double? ReliefHeightBlend { get; set; }      // #1029 — 0..1 (Blend source)
        public double? ReliefDistanceFalloff { get; set; }  // #1029 — 0.002..0.2 (Distance / PrimeTerrace)
        public double? ReliefTerraceRamp { get; set; }      // #1489 — 0..8 (PrimeTerrace source)
        public global::FracturingFog.PhysicalHeightField? ReliefPhysicalField { get; set; }   // #2282 (Physical source)
        public (double Min, double Max)? ReliefPhysicalRange { get; set; }   // #2282 — field values at the ground and at full height
        public bool ReliefPhysicalInvert { get; set; }      // #2282
        public global::FracturingFog.HeightCurve2D? ReliefHeightCurve { get; set; }   // #2282

        // Depth of field on the relief raymarch camera (roadmap S3, #389). Any
        // DOF flag implies relief + raymarch (perspective camera only).
        public double? ReliefDofAperture { get; set; }     // 0..1, 0 = pinhole
        public double? ReliefDofFocus { get; set; }        // >= 0, 0 = auto-focus origin

        // Froxel volumetrics (roadmap S6, #408). Implies relief + raymarch.
        public bool ReliefFroxel { get; set; }

        // Froxel resolution (roadmap S6, #408). null = leave default (Balanced).
        // Implies froxel + relief + raymarch.
        public FracturingFog.Models.FroxelQuality? ReliefFroxelQuality { get; set; }

        // Froxel temporal reprojection (#468). Implies froxel. Feedback 0..0.99.
        public bool ReliefFroxelTemporal { get; set; }
        public double? ReliefFroxelFeedback { get; set; }
        // Sub-cell froxel reprojection under camera motion (#408). Implies froxel temporal.
        public bool ReliefFroxelReproject { get; set; }

        // Per-light fog contribution bitmask (roadmap S6, #408). null = leave default
        // (all lights fog). 0..7.
        public int? FogLightMask { get; set; }

        // Curated volumetric-lighting knobs (#373). null = leave the LightingFxData
        // default. Applied to FractalParameters.Lighting by BatchRenderer.
        public double? FogDensity { get; set; }            // Beer-Lambert density, >= 0
        public double? FogHeightFalloff { get; set; }      // ground-hugging falloff, >= 0
        public int? VolumeSteps { get; set; }              // in-scatter step count, 0..256
        public double? VolumeAnisotropy { get; set; }      // HG phase g, -1..1
        public uint? FogColor { get; set; }                // medium tint, packed 0x??RRGGBB
        public bool FogBackground { get; set; }            // #1061 fog the ray-miss background
        public double? FogBackgroundDistance { get; set; } // #1061 depth the background is fogged over
        public bool Froxel3D { get; set; }                 // #1068 froxel volumetrics on the 3D raymarchers
        public bool Oidn { get; set; }                     // #1338 Intel Open Image Denoise on the finished 3D / relief frame
        public FracturingFog.Models.OidnQuality? OidnQuality { get; set; }   // #1470 (turns Oidn on)
        public FracturingFog.Models.FroxelQuality? Froxel3DQuality { get; set; } // #1068
        public int? Froxel3DShadowSteps { get; set; }      // #1069 DE shadow steps (shafts)
        public double? VolumePaletteStrength { get; set; } // palette-map cross-fade, 0..1

        // S4 (#389) — guided À-Trous denoise on the relief raymarch.
        public int? ReliefDenoiseIterations { get; set; }  // 0 = off
        public double? ReliefDenoiseColorSigma { get; set; }
        public double? ReliefDenoiseNormalSigma { get; set; }
        public double? ReliefDenoiseDepthSigma { get; set; }
        public bool? ReliefDenoiseAdaptiveSupersample { get; set; }  // S4 (#402) — drop AA SS when denoise on
        public bool? ReliefDenoiseSimd { get; set; }  // #1285 — SIMD À-Trous path

        // Vector motion blur (roadmap S1, #398). Strength 0 = off; any flag implies
        // relief + raymarch. Only visible in a sequence render (needs the motion AOV).
        public double? ReliefMotionBlur { get; set; }        // strength, 0 = off
        public int? ReliefMotionBlurSamples { get; set; }    // taps, 2..64
        public double? CameraExposureEv { get; set; }        // S3 (#400) in-camera exposure, stops (-16..16)

        // S1 (#398) relight in post. Enable + per-layer gains (imply --relief-raymarch).
        public bool Relight { get; set; }
        public double? RelightDiffuse { get; set; }          // diffuse gain, >= 0
        public double? RelightSpecular { get; set; }         // specular gain, >= 0
        public double? RelightAo { get; set; }               // AO strength, >= 0
        public double? RelightAmbient { get; set; }          // flat ambient, >= 0

        // Relief isolate masking (#363 follow-up). Any isolate flag implies
        // relief + isolate on. NoDetail turns OFF the default detail isolation.
        public bool ReliefIsolate { get; set; }
        public bool ReliefIsolateNoDetail { get; set; }
        public double? ReliefIsolateThreshold { get; set; }  // 0..1
        public bool ReliefIsolateByColor { get; set; }
        public string? ReliefIsolateColors { get; set; }     // CSV hex/rgb
        public double? ReliefIsolateTolerance { get; set; }  // 0..1

        // Refractive glass (roadmap S5, #406). Each is applied onto fp.Lighting when
        // present; any of them implies relief + raymarch (transmission is a relief-
        // raymarch shade feature). See BatchFlags for the grammar.
        public double? Transmission { get; set; }        // 0..1, 0 = opaque
        public double? Ior { get; set; }                 // 1..3, default look 1.5
        public double? AbsorptionDist { get; set; }      // > 0, Beer-Lambert reference
        public uint? AbsorptionColor { get; set; }       // packed 0xAARRGGBB glass tint
        public bool GlassInternalMarch { get; set; }     // full two-surface march
        public int? GlassInternalBounces { get; set; }   // internal-reflection budget [1,6]

        // Per-light point / spot overrides (roadmap S8, #404). Index 0..2 = the
        // three LightingFxData lights. Only the fields the user passed are set
        // (nullable); BatchRenderer applies each non-null onto fp.Lighting.LightN.
        // Any per-light flag implies relief + raymarch (positional lights are a
        // relief-raymarch feature). See BatchFlags.LightFlag for the grammar.
        public BatchLightOverride[] Lights { get; } =
            { new BatchLightOverride(), new BatchLightOverride(), new BatchLightOverride() };

        // ── Phase 3 remote rendering ──────────────────────────────────────
        /// <summary>True when --remote was passed; flips dispatch into the
        /// FFClientConnection path. --connection is required and the local
        /// rendering pipeline is bypassed; the request comes from the ordinary flags
        /// (#2506), or from the preset --render names.</summary>
        public bool Remote { get; set; }

        /// <summary>Required with --remote. Names a saved entry in
        /// %APPDATA%\FracturingFog\client-connections.json.</summary>
        public string? RemoteConnection { get; set; }

        /// <summary>--render: a saved preset in
        /// %APPDATA%\FracturingFog\client-render-presets.json is the whole request.</summary>
        public string? RemotePreset { get; set; }

        /// <summary>#2506 — --max-minutes: the longest time to ask the server for.</summary>
        public int? RemoteMaxMinutes { get; set; }

        /// <summary>#2506 — the render flags given beside --render, which the preset replaces.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public IReadOnlyList<string> RemoteUnread { get; private set; } = Array.Empty<string>();

        public static bool TryParse(string[] args, int startIndex, out BatchOptions opts, out string? error)
        {
            opts = new BatchOptions();
            error = null;
            var given = new List<BatchFlagSpec>();   // #2506

            for (int i = startIndex; i < args.Length; i++)
            {
                string a = args[i];
                if (BatchFlagCatalog.Find(a) is { } known) given.Add(known);
                switch (a.ToLowerInvariant())
                {
                    case BatchFlags.Mode:
                    case "-m":
                        if (!Next(args, ref i, a, out string mv, out error)) return false;
                        if (string.Equals(mv, "image", StringComparison.OrdinalIgnoreCase)) opts.Mode = BatchMode.Image;
                        else if (string.Equals(mv, "video", StringComparison.OrdinalIgnoreCase)) opts.Mode = BatchMode.Video;
                        else if (string.Equals(mv, "slideshow", StringComparison.OrdinalIgnoreCase)) opts.Mode = BatchMode.Slideshow;
                        else if (string.Equals(mv, "scene", StringComparison.OrdinalIgnoreCase)) opts.Mode = BatchMode.Scene;
                        else { error = $"Unknown --mode '{mv}'. Use image|video|slideshow|scene."; return false; }
                        break;

                    case BatchFlags.Slideshow:
                        if (!Next(args, ref i, a, out string sname, out error)) return false;
                        opts.Mode = BatchMode.Slideshow;
                        opts.SlideshowConfigName = sname;
                        break;

                    case BatchFlags.Scene:
                        if (!Next(args, ref i, a, out string scName, out error)) return false;
                        opts.Mode = BatchMode.Scene;
                        opts.SceneName = scName;
                        break;

                    case BatchFlags.MotionBlur:
                    case "--subframes":
                        if (!NextInt(args, ref i, a, out int mbv, out error)) return false;
                        opts.MotionBlurSubframes = mbv;
                        break;

                    case BatchFlags.Shutter:
                        if (!NextDouble(args, ref i, a, out double shv, out error)) return false;
                        opts.ShutterFraction = shv;
                        break;

                    case BatchFlags.SceneDebugOverlay:
                        opts.SceneDebugOverlay = true;
                        break;

                    case BatchFlags.Encode:
                        if (!Next(args, ref i, a, out string evl, out error)) return false;
                        switch (evl.ToLowerInvariant())
                        {
                            case "h264hq":
                            case "hq":
                            case "highqualityh264mp4":
                                opts.SlideshowEncode = BatchLossless.HighQualityH264Mp4; break;
                            case "h264":
                            case "lossless-h264":
                            case "losslessh264mp4":
                                opts.SlideshowEncode = BatchLossless.LosslessH264Mp4; break;
                            case "ffv1":
                            case "ffv1mkv":
                                opts.SlideshowEncode = BatchLossless.Ffv1Mkv; break;
                            case "gif":
                                opts.SlideshowEncode = BatchLossless.Gif; break;
                            default:
                                error = $"Unknown --encode '{evl}'. Use h264hq|h264|ffv1|gif.";
                                return false;
                        }
                        break;

                    case BatchFlags.Region:
                    case "-r":
                        if (!Next(args, ref i, a, out string rv, out error)) return false;
                        opts.RegionName = rv;
                        break;

                    case BatchFlags.Equation:
                        if (!Next(args, ref i, a, out string eqn, out error)) return false;
                        if (opts.EquationSource != null) { error = $"{BatchFlags.Equation} and {BatchFlags.EquationSource} cannot be combined."; return false; }
                        opts.EquationName = eqn;
                        break;

                    case BatchFlags.EquationSource:
                        if (!Next(args, ref i, a, out string eqs, out error)) return false;
                        if (opts.EquationName != null) { error = $"{BatchFlags.Equation} and {BatchFlags.EquationSource} cannot be combined."; return false; }
                        if (string.IsNullOrWhiteSpace(eqs)) { error = $"{BatchFlags.EquationSource} needs the equation text."; return false; }
                        opts.EquationSource = FracturingFog.Models.UserCodeSource.Decode(eqs);
                        break;

                    case BatchFlags.Fractal:
                    case "-f":
                        if (!Next(args, ref i, a, out string fv, out error)) return false;
                        if (!FractalTypeNames.TryParse(fv, ignoreCase: true, out var ft))
                        {
                            error = $"Unknown --fractal '{fv}'. Valid: {string.Join(", ", Enum.GetNames<FractalType>())}";
                            return false;
                        }
                        opts.FractalType = ft;
                        break;

                    case BatchFlags.X:
                    {
                        if (!Next(args, ref i, a, out string xs, out error)) return false;
                        if (!TryParseCoordinate(xs, out var xl)) { error = CoordinateError(a, xs); return false; }
                        opts.CenterX = xl[0];
                        opts.CenterXLimbs = xl.Length > 1 ? Pad8(xl) : null;
                        opts.CenterXText = xs;   // #1860
                        break;
                    }

                    case BatchFlags.Y:
                    {
                        if (!Next(args, ref i, a, out string ys, out error)) return false;
                        if (!TryParseCoordinate(ys, out var yl)) { error = CoordinateError(a, ys); return false; }
                        opts.CenterY = yl[0];
                        opts.CenterYLimbs = yl.Length > 1 ? Pad8(yl) : null;
                        opts.CenterYText = ys;   // #1860
                        break;
                    }

                    case BatchFlags.Kfr:
                        if (!Next(args, ref i, a, out string kp, out error)) return false;
                        opts.KfrPath = kp;
                        break;

                    case BatchFlags.FragImport:   // #2230
                        if (!Next(args, ref i, a, out string fragPath, out error)) return false;
                        opts.FragImportPath = fragPath;
                        break;

                    case BatchFlags.FragPreset:   // #2230
                        if (!Next(args, ref i, a, out string fragPreset, out error)) return false;
                        opts.FragPresetName = fragPreset;
                        break;

                    case "--z":
                    case BatchFlags.Zoom:
                    {
                        // #1860 — past double too: "1e500" (ZoomLog, #1836).
                        if (!Next(args, ref i, a, out string zs, out error)) return false;
                        if (!FracturingFog.ViewState.ZoomLog.TryParse(zs, out double zv, out double zl))
                            { error = $"{a}: '{zs}' is not a zoom (a positive number; past double's range as 1e500)."; return false; }
                        opts.Zoom = zv;
                        opts.ZoomLog10 = FracturingFog.ViewState.ZoomLog.BeyondDouble(zl) ? zl : null;
                        break;
                    }

                    case "--i":
                    case BatchFlags.Iter:
                    case "--iterations":
                        if (!NextInt(args, ref i, a, out int iv, out error)) return false;
                        opts.Iterations = iv;
                        break;

                    case BatchFlags.Theme:
                    case "-t":
                        if (!Next(args, ref i, a, out string tv, out error)) return false;
                        opts.ThemeName = tv;
                        break;

                    case BatchFlags.Width:
                    case "-w":
                        if (!NextInt(args, ref i, a, out int wv, out error)) return false;
                        opts.Width = wv;
                        break;

                    case BatchFlags.Height:
                    case "-h":
                        if (!NextInt(args, ref i, a, out int hv, out error)) return false;
                        opts.Height = hv;
                        break;

                    case BatchFlags.Out:
                    case "-o":
                        if (!Next(args, ref i, a, out string ov, out error)) return false;
                        opts.OutputPath = ov;
                        break;

                    case BatchFlags.Name:
                    case "-n":
                        if (!Next(args, ref i, a, out string nv, out error)) return false;
                        opts.OutputName = nv;
                        break;

                    case BatchFlags.Quality:
                    case "-q":
                        if (!Next(args, ref i, a, out string qv, out error)) return false;
                        opts.QualityName = qv;
                        break;

                    case BatchFlags.Seconds:
                    case "--secs":
                        if (!NextDouble(args, ref i, a, out double sv, out error)) return false;
                        opts.VideoSeconds = sv;
                        opts.VideoSecondsSet = true;   // #1699 — a script video takes the script's length otherwise
                        break;

                    case BatchFlags.Fps:
                        if (!NextInt(args, ref i, a, out int fpsv, out error)) return false;
                        opts.VideoFps = fpsv;
                        break;

                    case BatchFlags.StartZoom:
                        if (!NextDouble(args, ref i, a, out double sz, out error)) return false;
                        opts.VideoStartZoom = sz;
                        opts.VideoStartZoomSet = true;
                        break;

                    case BatchFlags.VideoMotion:
                        if (!Next(args, ref i, a, out string vmv, out error)) return false;
                        opts.VideoMotionSet = true;
                        switch (vmv.ToLowerInvariant())
                        {
                            case "auto":     opts.VideoMotion = VideoMotionMode.Auto; break;
                            case "zoom":     opts.VideoMotion = VideoMotionMode.Zoom; break;
                            case "hold":     opts.VideoMotion = VideoMotionMode.Hold; break;
                            case "kenburns": opts.VideoMotion = VideoMotionMode.KenBurns; break;
                            case "sweep":    opts.VideoMotion = VideoMotionMode.Sweep; break;
                            // #1699 — play the Math Plane scene's script (frame k at s = k / fps).
                            case "script":   opts.VideoMotion = VideoMotionMode.Script; break;
                            // #1438 — fly through the region's saved Julia morph path.
                            case "juliamorph": opts.VideoMotion = VideoMotionMode.JuliaMorph; break;
                            // #1235 — a zoom with the loop's endpoints, turn and palette shift.
                            case "loop":     opts.VideoMotion = VideoMotionMode.Zoom; opts.VideoLoop = true; break;
                            default:
                                error = $"--video-motion must be auto|zoom|hold|kenburns|sweep|loop|script|juliamorph (got '{vmv}').";
                                return false;
                        }
                        break;

                    case BatchFlags.Orbit:
                        if (!NextDouble(args, ref i, a, out double orv, out error)) return false;
                        opts.VideoOrbitDegrees = orv;
                        opts.VideoOrbitSet = true;
                        break;

                    case BatchFlags.NoDrift:
                        opts.VideoNoDrift = true;
                        break;

                    case BatchFlags.VideoSeed:
                        if (!NextInt(args, ref i, a, out int vsd, out error)) return false;
                        opts.VideoSeed = vsd;
                        break;

                    case BatchFlags.Reverse:
                        opts.VideoReverse = true;
                        break;

                    case BatchFlags.Lossless:
                    case "-l":
                        if (!Next(args, ref i, a, out string lv, out error)) return false;
                        switch (lv.ToLowerInvariant())
                        {
                            case "none":   opts.Lossless = BatchLossless.None; break;
                            case "h264":
                            case "lossless-h264":
                            case "losslessh264mp4":
                                opts.Lossless = BatchLossless.LosslessH264Mp4; break;
                            case "ffv1":
                            case "ffv1mkv":
                                opts.Lossless = BatchLossless.Ffv1Mkv; break;
                            case "h264hq":
                            case "hq":
                            case "highqualityh264mp4":
                                opts.Lossless = BatchLossless.HighQualityH264Mp4; break;
                            default:
                                error = $"Unknown --lossless '{lv}'. Use none|h264|ffv1|h264hq.";
                                return false;
                        }
                        break;

                    case BatchFlags.KeepFrames:
                        opts.KeepFrames = true;
                        opts.KeepFramesSpecified = true;
                        break;

                    case BatchFlags.MoreColors:
                    case "--more-colours":
                        opts.MoreColors = true;
                        break;

                    // #54: watermark is ON by default for every mode; the flag
                    // inverts to mean "turn it off". --no-watermark is a clearer
                    // alias for the same action.
                    case "--watermark":
                    case BatchFlags.NoWatermark:
                        opts.Watermark = false;
                        break;

                    case BatchFlags.WatermarkName:   // #2085
                        if (!Next(args, ref i, a, out string wmn, out error)) return false;
                        opts.WatermarkName = wmn;
                        break;

                    case BatchFlags.Fit:   // #2085
                        if (!Next(args, ref i, a, out string fitv, out error)) return false;
                        if (!PosterFraming.TryParseToken(fitv, out var fitMode))
                        {
                            error = $"{BatchFlags.Fit} must be crop, more or bars (got '{fitv}').";
                            return false;
                        }
                        opts.Fit = fitMode;
                        break;

                    case BatchFlags.FitFrame:   // #2085
                    {
                        if (!Next(args, ref i, a, out string ffv, out error)) return false;
                        var parts = ffv.Split(new[] { ',', 'x', 'X' }, StringSplitOptions.TrimEntries);
                        if (parts.Length != 2
                            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ffw)
                            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ffh)
                            || ffw < 16 || ffh < 16)
                        {
                            error = $"{BatchFlags.FitFrame} expects W,H in pixels, each 16 or more (got '{ffv}').";
                            return false;
                        }
                        opts.FitFrame = (ffw, ffh);
                        break;
                    }

                    case BatchFlags.Rotate:   // #2085
                        opts.Rotate = true;
                        break;

                    case BatchFlags.ViewTurn:   // #2223
                        if (!NextDouble(args, ref i, a, out double vturn, out error)) return false;
                        opts.ViewTurn = vturn;
                        break;

                    case BatchFlags.Dpi:   // #2085
                        if (!NextInt(args, ref i, a, out int dpiv, out error)) return false;
                        opts.Dpi = dpiv;
                        break;

                    case BatchFlags.NoKeepFrames:
                        opts.KeepFrames = false;
                        opts.KeepFramesSpecified = true;
                        break;

                    case BatchFlags.NoTaa:   // #1380
                        opts.TemporalAa = false;
                        break;

                    case BatchFlags.AaSamples:   // #2016
                        if (!NextInt(args, ref i, a, out int aav, out error)) return false;
                        if (Array.IndexOf(AaSampleChoices, aav) < 0)
                        {
                            error = $"{BatchFlags.AaSamples} must be 1, 4, 9 or 16 (got {aav}).";
                            return false;
                        }
                        opts.AaSamples = aav;
                        break;

                    case BatchFlags.Gpu:   // #1611
                    {
                        if (!Next(args, ref i, a, out string gv, out error)) return false;
                        switch (gv.ToLowerInvariant())
                        {
                            case "auto": opts.Gpu = BatchGpuMode.Auto; break;
                            case "on":   opts.Gpu = BatchGpuMode.On;   break;
                            case "off":  opts.Gpu = BatchGpuMode.Off;  break;
                            default:
                                error = $"--gpu must be auto|on|off (got '{gv}').";
                                return false;
                        }
                        break;
                    }

                    case BatchFlags.GpuDeep:   // #1788
                    {
                        if (!Next(args, ref i, a, out string dv, out error)) return false;
                        switch (dv.ToLowerInvariant())
                        {
                            case "auto": opts.GpuDeep = BatchGpuDeepMode.Auto; break;
                            case "on":   opts.GpuDeep = BatchGpuDeepMode.On;   break;
                            case "off":  opts.GpuDeep = BatchGpuDeepMode.Off;  break;
                            default:
                                error = $"--gpu-deep must be auto|on|off (got '{dv}').";
                                return false;
                        }
                        break;
                    }

                    case BatchFlags.DeepRouteCalibration:   // #1788
                    {
                        if (!Next(args, ref i, a, out string drv, out error)) return false;
                        switch (drv.ToLowerInvariant())
                        {
                            case "auto":  opts.DeepRoute = BatchDeepRouteMode.Auto;  break;
                            case "off":   opts.DeepRoute = BatchDeepRouteMode.Off;   break;
                            case "force": opts.DeepRoute = BatchDeepRouteMode.Force; break;
                            default:
                                error = $"--deep-route-calibration must be auto|off|force (got '{drv}').";
                                return false;
                        }
                        break;
                    }

                    case BatchFlags.MathOverlay:   // #1554
                    {
                        if (!Next(args, ref i, a, out string mov, out error)) return false;
                        if (!FracturingFog.ViewState.MathOverlaySpec.TryParse(mov, out var mo, out string? moErr))
                        { error = $"{a} {moErr}."; return false; }
                        opts.MathOverlay = mo;
                        break;
                    }

                    case BatchFlags.MathOverlay3D:   // #1735
                    {
                        if (!Next(args, ref i, a, out string m3v, out error)) return false;
                        if (!FracturingFog.ViewState.MathOverlay3DSpec.TryParse(m3v, out var m3, out string? m3Err))
                        { error = $"{a} {m3Err}."; return false; }
                        opts.MathOverlay3D = m3;
                        break;
                    }

                    case BatchFlags.BasinStats:   // #2285
                        if (!Next(args, ref i, a, out string bsp, out error)) return false;
                        opts.BasinStats = bsp;
                        break;

                    case BatchFlags.TrustOverlay:   // #2265
                    {
                        if (!Next(args, ref i, a, out string tos, out error)) return false;
                        FracturingFog.Render.TrustOverlayStyle? style = tos.ToLowerInvariant() switch
                        {
                            "desaturate" => FracturingFog.Render.TrustOverlayStyle.Desaturate,
                            "hatch" => FracturingFog.Render.TrustOverlayStyle.Hatch,
                            "marker" => FracturingFog.Render.TrustOverlayStyle.Marker,
                            _ => null,
                        };
                        if (style == null) { error = $"{a} must be desaturate|hatch|marker (got '{tos}')."; return false; }
                        opts.TrustOverlay = opts.TrustOverlay with { Style = style.Value };
                        break;
                    }

                    case BatchFlags.TrustDoubts:
                    {
                        if (!Next(args, ref i, a, out string tds, out error)) return false;
                        if (!FracturingFog.Render.TrustOverlaySettings.TryParseDoubts(tds, out var doubts))
                        { error = $"{a} takes all, or a list of undecided,stopped,drift,cap,frame (got '{tds}')."; return false; }
                        opts.TrustOverlay = opts.TrustOverlay with { Doubts = doubts };
                        break;
                    }

                    case BatchFlags.TrustDrift:
                    {
                        if (!NextDouble(args, ref i, a, out double tdv, out error)) return false;
                        if (!(tdv >= 0) || double.IsInfinity(tdv)) { error = $"{a} must be 0 or more."; return false; }
                        opts.TrustOverlay = opts.TrustOverlay with { DriftLimit = tdv };
                        break;
                    }

                    case BatchFlags.TrustColor:
                    {
                        if (!Next(args, ref i, a, out string tcv, out error)) return false;
                        if (!FracturingFog.Render.TrustOverlaySettings.TryParseColour(tcv, out uint trgb))
                        { error = $"{a} must be RRGGBB (got '{tcv}')."; return false; }
                        opts.TrustOverlay = opts.TrustOverlay with { Rgb = trgb };
                        break;
                    }

                    case BatchFlags.TrustMask:
                        if (!Next(args, ref i, a, out string tmp, out error)) return false;
                        opts.TrustMask = tmp;
                        break;

                    case BatchFlags.RunReport:   // #2235
                        if (!Next(args, ref i, a, out string rrp, out error)) return false;
                        opts.RunReport = rrp.ToLowerInvariant() is "on" or "off" ? rrp.ToLowerInvariant() : rrp;
                        break;

                    case BatchFlags.ConvergenceCheck:
                    {
                        if (!Next(args, ref i, a, out string ccs, out error)) return false;
                        if (string.Equals(ccs, "full", StringComparison.OrdinalIgnoreCase)) { opts.ConvergenceCheck = 0; break; }
                        if (!int.TryParse(ccs, NumberStyles.None, CultureInfo.InvariantCulture, out int ccn) || ccn < 100)
                            { error = $"{a} takes \"full\" (every launch) or how many launches to check, at least 100."; return false; }
                        opts.ConvergenceCheck = ccn;
                        break;
                    }

                    case BatchFlags.MathPlane3DMesh:   // #1718
                        if (!Next(args, ref i, a, out string m3p, out error)) return false;
                        opts.MathPlane3DMesh = m3p;
                        break;

                    case BatchFlags.Verbose:
                    case "-v":
                        opts.Verbose = true;
                        break;

                    case BatchFlags.Brightness:
                        if (!NextInt(args, ref i, a, out int brv, out error)) return false;
                        opts.Brightness = brv;
                        break;

                    case BatchFlags.Contrast:
                        if (!NextInt(args, ref i, a, out int ctv, out error)) return false;
                        opts.Contrast = ctv;
                        break;

                    case BatchFlags.Gamma:   // #2290
                        if (!NextInt(args, ref i, a, out int gmv, out error)) return false;
                        opts.Gamma = gmv;
                        break;

                    case BatchFlags.Warp:   // #523
                        if (!NextDouble(args, ref i, a, out double wpv, out error)) return false;
                        opts.Warp = wpv;
                        break;

                    case BatchFlags.WarpRate:
                        if (!NextDouble(args, ref i, a, out double wrv, out error)) return false;
                        opts.WarpRate = wrv;
                        break;

                    case BatchFlags.Adaptive:
                    case "--histogram-eq":
                        if (!NextInt(args, ref i, a, out int adv, out error)) return false;
                        opts.Adaptive = adv;
                        break;

                    case BatchFlags.InteriorAlpha:
                        if (!NextInt(args, ref i, a, out int iav, out error)) return false;
                        opts.InteriorAlpha = iav;
                        break;

                    case BatchFlags.Flatten:   // #1283
                        if (!Next(args, ref i, a, out string flv, out error)) return false;
                        if (!TryParseHexColor(flv, out uint flu))
                        { error = $"{a} expected a hex colour like \"#RRGGBB\", got '{flv}'."; return false; }
                        opts.Flatten = 0xFF000000u | flu;
                        break;

                    case BatchFlags.ViewTransform:
                    case "--tonemap":
                        if (!Next(args, ref i, a, out string vtv, out error)) return false;
                        if (!TryParseViewTransform(vtv, out var vt))
                        {
                            error = $"Unknown --view-transform '{vtv}'. Use none|reinhard|aces|agx|filmic.";
                            return false;
                        }
                        opts.ViewTransform = vt;
                        break;

                    case BatchFlags.Exposure:
                        if (!NextDouble(args, ref i, a, out double exv, out error)) return false;
                        opts.ViewExposureEv = exv;
                        break;

                    case BatchFlags.RegradeExr:
                        if (!Next(args, ref i, a, out string rgv, out error)) return false;
                        opts.RegradeExrInput = rgv;
                        opts.Mode = BatchMode.Regrade;
                        break;

                    case BatchFlags.RelightFrom:
                        if (!Next(args, ref i, a, out string rlf, out error)) return false;
                        opts.RelightFromInput = rlf;
                        opts.Mode = BatchMode.Relight;
                        break;

                    case BatchFlags.AovExr:
                        opts.AovExr = true;
                        break;

                    case BatchFlags.ExrZip:
                        opts.ExrZip = true;
                        break;

                    // ── Fractal QR code (#1305) ──
                    case BatchFlags.QrPayload:
                        if (!Next(args, ref i, a, out string qrp, out error)) return false;
                        opts.QrPayload = qrp;
                        break;

                    case BatchFlags.QrEcc:
                        if (!Next(args, ref i, a, out string qre, out error)) return false;
                        if (!QrCodeOptions.TryParseErrorCorrection(qre, out var qecc))
                        {
                            error = $"Unknown --qr-ecc '{qre}'. Use L|M|Q|H.";
                            return false;
                        }
                        opts.QrEcc = qecc;
                        break;

                    case BatchFlags.QrStyle:
                        if (!Next(args, ref i, a, out string qrs, out error)) return false;
                        if (!QrCodeOptions.TryParseStyle(qrs, out var qstyle))
                        {
                            error = $"Unknown --qr-style '{qrs}'. Use dots|steer|halftone.";
                            return false;
                        }
                        opts.QrStyle = qstyle;
                        break;

                    case BatchFlags.QrModulePx:
                        if (!NextInt(args, ref i, a, out int qrm, out error)) return false;
                        opts.QrModulePx = qrm;
                        break;

                    case BatchFlags.QrDot:
                        if (!NextDouble(args, ref i, a, out double qrd, out error)) return false;
                        opts.QrDot = qrd;
                        break;

                    case BatchFlags.QrInvert:
                        opts.QrInvert = true;
                        break;

                    case BatchFlags.QrNoVerify:
                        opts.QrNoVerify = true;
                        break;

                    case BatchFlags.QrMask:
                        if (!NextInt(args, ref i, a, out int qmask, out error)) return false;
                        opts.QrMask = qmask;
                        break;

                    case BatchFlags.QrShape:
                        opts.QrShape = true;
                        break;

                    case BatchFlags.QrVersion:
                        if (!NextInt(args, ref i, a, out int qver, out error)) return false;
                        opts.QrVersion = qver;
                        break;

                    case BatchFlags.QrBevelHeight:
                        if (!NextDouble(args, ref i, a, out double qbh, out error)) return false;
                        opts.QrBevelHeight = qbh;
                        break;

                    case BatchFlags.QrBevelWidth:
                        if (!NextDouble(args, ref i, a, out double qbw, out error)) return false;
                        opts.QrBevelWidth = qbw;
                        break;

                    case BatchFlags.QrBevelLight:
                        if (!Next(args, ref i, a, out string qbl, out error)) return false;
                        if (!QrCodeOptions.TryParseBevelLight(qbl, out _, out _, out _))
                        {
                            error = $"Bad --qr-bevel-light '{qbl}'. Use theme or AZ,EL (degrees, elevation 1..89).";
                            return false;
                        }
                        opts.QrBevelLight = qbl.Trim();
                        break;

                    case BatchFlags.QrBevelSpecular:
                        if (!NextDouble(args, ref i, a, out double qbs, out error)) return false;
                        opts.QrBevelSpecular = qbs;
                        break;

                    case BatchFlags.QrBevelShadow:
                        if (!NextDouble(args, ref i, a, out double qbsh, out error)) return false;
                        opts.QrBevelShadow = qbsh;
                        break;

                    case BatchFlags.QrRelief:
                        opts.QrRelief = true;
                        break;

                    case BatchFlags.QrReliefHeight:
                        if (!NextDouble(args, ref i, a, out double qrh, out error)) return false;
                        opts.QrReliefHeight = qrh;
                        break;

                    case BatchFlags.QrReliefTerrain:
                        if (!NextDouble(args, ref i, a, out double qrt, out error)) return false;
                        opts.QrReliefTerrain = qrt;
                        break;

                    case BatchFlags.QrReliefMinElevation:
                        if (!NextDouble(args, ref i, a, out double qre2, out error)) return false;
                        opts.QrReliefMinElevation = qre2;
                        break;

                    case BatchFlags.QrMesh:
                        if (!Next(args, ref i, a, out string qmp, out error)) return false;
                        opts.QrMesh = qmp;
                        break;

                    case BatchFlags.QrMeshSize:
                        if (!NextDouble(args, ref i, a, out double qms, out error)) return false;
                        opts.QrMeshSize = qms;
                        break;

                    case BatchFlags.QrMeshBase:
                        if (!NextDouble(args, ref i, a, out double qmb, out error)) return false;
                        opts.QrMeshBase = qmb;
                        break;

                    case BatchFlags.QrMeshHeight:
                        if (!NextDouble(args, ref i, a, out double qmh, out error)) return false;
                        opts.QrMeshHeight = qmh;
                        break;

                    case BatchFlags.QrMeshTerrain:
                        if (!NextDouble(args, ref i, a, out double qmt, out error)) return false;
                        opts.QrMeshTerrain = qmt;
                        break;

                    case BatchFlags.QrSearch:
                        if (!Next(args, ref i, a, out string qsearch, out error)) return false;
                        if (!QrSearchOptions.TryParseSpec(qsearch, out var qso, out error)) return false;
                        opts.QrSearch = qso;
                        break;

                    case BatchFlags.BulbPower:
                        if (!NextDouble(args, ref i, a, out double bpv, out error)) return false;
                        opts.BulbPower = bpv;
                        break;

                    case BatchFlags.MultibrotExp:
                    case "--multibrot-power":
                        if (!NextInt(args, ref i, a, out int mev, out error)) return false;
                        opts.MultibrotExponent = mev;
                        break;

                    case BatchFlags.LSystemPreset:
                    case "--lsystem":
                        if (!Next(args, ref i, a, out string lspv, out error)) return false;
                        opts.LSystemPresetName = lspv;
                        break;

                    case BatchFlags.LSystemDepth:
                        if (!NextInt(args, ref i, a, out int lsdv, out error)) return false;
                        opts.LSystemDepth = lsdv;
                        break;

                    case BatchFlags.PlasmaRoughness:
                        if (!NextDouble(args, ref i, a, out double prv, out error)) return false;
                        opts.PlasmaRoughness = prv;
                        break;

                    case BatchFlags.PlasmaSeed:
                        if (!NextInt(args, ref i, a, out int psv, out error)) return false;
                        opts.PlasmaSeed = psv;
                        break;

                    case BatchFlags.FlamePreset:
                    case "--flame":
                        if (!Next(args, ref i, a, out string fpv, out error)) return false;
                        opts.FlamePresetName = fpv;
                        break;

                    case BatchFlags.FlameIter:
                        if (!NextInt(args, ref i, a, out int fiv, out error)) return false;
                        opts.FlameIterations = fiv;
                        break;

                    case BatchFlags.FlameGamma:
                        if (!NextDouble(args, ref i, a, out double fgv, out error)) return false;
                        opts.FlameGamma = fgv;
                        break;

                    case BatchFlags.FlameVibrancy:
                        if (!NextDouble(args, ref i, a, out double fvv, out error)) return false;
                        opts.FlameVibrancy = fvv;
                        break;

                    case BatchFlags.LightingPreset:
                        if (!Next(args, ref i, a, out string lpv, out error)) return false;
                        opts.LightingPresetName = lpv;
                        break;

                    case BatchFlags.EnvRecipe:   // #2018
                        if (!Next(args, ref i, a, out string envRecipeValue, out error)) return false;
                        opts.EnvRecipeName = envRecipeValue;
                        break;

                    case BatchFlags.Animation:
                        if (!Next(args, ref i, a, out string anv, out error)) return false;
                        opts.AnimationName = anv;
                        break;

                    case BatchFlags.Audio:
                        if (!Next(args, ref i, a, out string auv, out error)) return false;
                        opts.AudioPath = auv;
                        break;

                    case BatchFlags.AudioBind:
                        if (!Next(args, ref i, a, out string abv, out error)) return false;
                        if (!FracturingFog.Audio.AudioBindSpec.TryParse(abv, out var abb, out string? aberr))
                            { error = $"{a}: {aberr}"; return false; }
                        opts.AudioBinds.Add(abb);
                        break;

                    case BatchFlags.AudioPreset:
                        if (!Next(args, ref i, a, out string arpv, out error)) return false;
                        opts.AudioPresetName = arpv;
                        break;

                    case BatchFlags.LoopMultiplier:
                    {
                        if (!Next(args, ref i, a, out string lmv, out error)) return false;
                        if (!FracturingFog.Abstractions.Explore.MisiurewiczLoop.TryParseMultiplier(lmv, out double lmMag, out double lmDeg))
                        { error = $"{a}: expects MAG,DEG with MAG > 1 (|λ| and arg λ in degrees), got '{lmv}'."; return false; }
                        opts.LoopMagnitude = lmMag;
                        opts.LoopAngleDegrees = lmDeg;
                        break;
                    }

                    case BatchFlags.LoopPeriod:
                        if (!NextInt(args, ref i, a, out int loopPv, out error)) return false;
                        if (loopPv < 0) { error = $"{a} must be >= 0."; return false; }
                        opts.LoopPeriod = loopPv;
                        break;

                    case BatchFlags.LoopCycles:
                        if (!NextInt(args, ref i, a, out int lcv, out error)) return false;
                        if (lcv < 1 || lcv > FracturingFog.Abstractions.Explore.MisiurewiczLoop.MaxCycles)
                        { error = $"{a} must be 1..{FracturingFog.Abstractions.Explore.MisiurewiczLoop.MaxCycles}."; return false; }
                        opts.LoopCycles = lcv;
                        break;

                    case BatchFlags.Explore:
                    {
                        if (!Next(args, ref i, a, out string explV, out error)) return false;
                        if (!FracturingFog.Abstractions.Explore.AutoExplorer.TryParseSpec(explV, out var explO, out string? explErr))
                        { error = $"{BatchFlags.Explore}: {explErr}"; return false; }
                        opts.Explore = explO;
                        break;
                    }

                    case BatchFlags.ExploreRegions:
                        if (!Next(args, ref i, a, out string erv, out error)) return false;
                        opts.ExploreRegionsPath = erv;
                        break;

                    // ── Stereo output (#1012) ──
                    case BatchFlags.Stereo:
                        if (!Next(args, ref i, a, out string stv, out error)) return false;
                        switch (stv.ToLowerInvariant())
                        {
                            case "off":  opts.Stereo = FracturingFog.Rendering.Lighting.StereoMode.Off; break;
                            case "fake": opts.Stereo = FracturingFog.Rendering.Lighting.StereoMode.Fake; break;
                            case "true": opts.Stereo = FracturingFog.Rendering.Lighting.StereoMode.True; break;
                            case "autostereogram":
                            case "auto":
                                opts.Stereo = FracturingFog.Rendering.Lighting.StereoMode.Autostereogram; break;
                            default:
                                error = $"Unknown --stereo '{stv}'. Use off|fake|true|autostereogram.";
                                return false;
                        }
                        break;

                    case BatchFlags.StereoEyeSep:
                        if (!NextDouble(args, ref i, a, out double sesv, out error)) return false;
                        opts.StereoEyeSep = sesv;
                        break;

                    case BatchFlags.StereoConvergence:
                        if (!NextDouble(args, ref i, a, out double scv, out error)) return false;
                        opts.StereoConvergence = scv;
                        break;

                    case BatchFlags.StereoMaxDisparity:
                        if (!NextDouble(args, ref i, a, out double smdv, out error)) return false;
                        opts.StereoMaxDisparity = smdv;
                        break;

                    case BatchFlags.StereoFov:
                        if (!NextDouble(args, ref i, a, out double sfv, out error)) return false;
                        opts.StereoFov = sfv;
                        break;

                    case BatchFlags.StereoLayout:
                        if (!Next(args, ref i, a, out string slv, out error)) return false;
                        switch (slv.ToLowerInvariant())
                        {
                            case "full": opts.StereoLayout = FracturingFog.Rendering.Lighting.StereoLayout.FullSbs; break;
                            case "half": opts.StereoLayout = FracturingFog.Rendering.Lighting.StereoLayout.HalfSbs; break;
                            default:
                                error = $"Unknown --stereo-layout '{slv}'. Use full|half.";
                                return false;
                        }
                        break;

                    case BatchFlags.StereoSwapEyes:
                        opts.StereoSwapEyes = true;
                        break;

                    case BatchFlags.AutostereoPattern:
                        if (!Next(args, ref i, a, out string aspat, out error)) return false;
                        switch (aspat.ToLowerInvariant())
                        {
                            case "dots":    opts.AutostereoPattern = FracturingFog.Rendering.Lighting.AutostereoPattern.RandomDots; break;
                            case "theme":   opts.AutostereoPattern = FracturingFog.Rendering.Lighting.AutostereoPattern.ThemeDots; break;
                            case "texture": opts.AutostereoPattern = FracturingFog.Rendering.Lighting.AutostereoPattern.FractalTexture; break;
                            default:
                                error = $"Unknown --autostereo-pattern '{aspat}'. Use dots|theme|texture.";
                                return false;
                        }
                        break;

                    case BatchFlags.AutostereoEyeSep:
                        if (!NextDouble(args, ref i, a, out double aesv, out error)) return false;
                        opts.AutostereoEyeSep = aesv;
                        break;

                    case BatchFlags.AutostereoDepth:
                        if (!NextDouble(args, ref i, a, out double asdepth, out error)) return false;
                        opts.AutostereoDepth = asdepth;
                        break;

                    case BatchFlags.AutostereoSmoothing:
                        if (!NextInt(args, ref i, a, out int asmv, out error)) return false;
                        opts.AutostereoSmoothing = asmv;
                        break;

                    case BatchFlags.AutostereoLevels:
                        if (!NextInt(args, ref i, a, out int alv, out error)) return false;
                        opts.AutostereoLevels = alv;
                        break;

                    case BatchFlags.AutostereoCrossEyed:
                        opts.AutostereoCrossEyed = true;
                        break;

                    case BatchFlags.AutostereoNoGuideDots:
                        opts.AutostereoNoGuideDots = true;
                        break;

                    case BatchFlags.AutostereoTemporal:
                        if (!NextDouble(args, ref i, a, out double astv, out error)) return false;
                        opts.AutostereoTemporal = astv;
                        break;

                    case BatchFlags.AutostereoSeed:
                        if (!NextInt(args, ref i, a, out int asdv, out error)) return false;
                        opts.AutostereoSeed = asdv;
                        break;

                    case BatchFlags.Param:
                        if (!Next(args, ref i, a, out string pkv, out error)) return false;
                        int eq = pkv.IndexOf('=');
                        if (eq <= 0 || string.IsNullOrWhiteSpace(pkv.Substring(0, eq)))
                            { error = $"{a} expects KEY=VALUE (e.g. JuliaCRe=-0.8), got '{pkv}'."; return false; }
                        opts.Params.Add(new KeyValuePair<string, string>(pkv.Substring(0, eq).Trim(), pkv.Substring(eq + 1)));
                        break;

                    case BatchFlags.AcidPattern:
                        if (!NextInt(args, ref i, a, out int apv, out error)) return false;
                        opts.AcidPattern = apv;
                        break;

                    case BatchFlags.AcidFrequency:
                        if (!NextDouble(args, ref i, a, out double afv, out error)) return false;
                        opts.AcidFrequency = afv;
                        break;

                    case BatchFlags.AcidWarpStrength:
                        if (!NextDouble(args, ref i, a, out double awv, out error)) return false;
                        opts.AcidWarpStrength = awv;
                        break;

                    case BatchFlags.AcidSeed:
                        if (!NextInt(args, ref i, a, out int asv, out error)) return false;
                        opts.AcidSeed = asv;
                        break;

                    case BatchFlags.DomainWarp:
                        opts.DomainWarp = true;
                        break;

                    case BatchFlags.DomainWarpStrength:
                        if (!NextDouble(args, ref i, a, out double dwsv, out error)) return false;
                        opts.DomainWarpStrength = dwsv;
                        opts.DomainWarp = true;
                        break;

                    case BatchFlags.DomainWarpFrequency:
                        if (!NextDouble(args, ref i, a, out double dwfv, out error)) return false;
                        opts.DomainWarpFrequency = dwfv;
                        opts.DomainWarp = true;
                        break;

                    case BatchFlags.Relief:
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefRaymarch:
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefHeight:
                        if (!NextDouble(args, ref i, a, out double rhv, out error)) return false;
                        opts.ReliefHeight = rhv;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefDetailGain:
                        if (!NextDouble(args, ref i, a, out double rdg, out error)) return false;
                        opts.ReliefDetailGain = rdg;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefDetailRadius:
                        if (!NextInt(args, ref i, a, out int rdr, out error)) return false;
                        opts.ReliefDetailRadius = rdr;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefHeightGamma:
                        if (!NextDouble(args, ref i, a, out double rhg, out error)) return false;
                        opts.ReliefHeightGamma = rhg;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefStrength:
                        if (!NextDouble(args, ref i, a, out double rsv, out error)) return false;
                        opts.ReliefStrength = rsv;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefLightAzimuth:
                        if (!NextDouble(args, ref i, a, out double rlav, out error)) return false;
                        opts.ReliefLightAzimuth = rlav;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefLightElevation:
                        if (!NextDouble(args, ref i, a, out double rlev, out error)) return false;
                        opts.ReliefLightElevation = rlev;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefShadow:
                        if (!NextDouble(args, ref i, a, out double rshv, out error)) return false;
                        opts.ReliefShadow = rshv;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefAbsolute:
                        opts.ReliefAbsolute = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefCameraAzimuth:
                        if (!NextDouble(args, ref i, a, out double rcav, out error)) return false;
                        opts.ReliefCameraAzimuth = rcav;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefCameraElevation:
                        if (!NextDouble(args, ref i, a, out double rcev, out error)) return false;
                        opts.ReliefCameraElevation = rcev;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefCameraFov:
                        if (!NextDouble(args, ref i, a, out double rcfv, out error)) return false;
                        opts.ReliefCameraFov = rcfv;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefCameraZoom:
                        if (!NextDouble(args, ref i, a, out double rczv, out error)) return false;
                        opts.ReliefCameraZoom = rczv;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefCameraOrtho:
                        opts.ReliefCameraOrtho = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefCameraTarget:   // #2187
                    {
                        if (!Next(args, ref i, a, out string rctv, out error)) return false;
                        var rct = rctv.Split(',', StringSplitOptions.TrimEntries);
                        if (rct.Length != 3
                            || !double.TryParse(rct[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double rcx)
                            || !double.TryParse(rct[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double rcy)
                            || !double.TryParse(rct[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double rcz)
                            || !double.IsFinite(rcx) || !double.IsFinite(rcy) || !double.IsFinite(rcz))
                        {
                            error = $"{BatchFlags.ReliefCameraTarget} expects X,Y,Z (x across, y height, z depth; got '{rctv}').";
                            return false;
                        }
                        opts.ReliefCameraTarget = (rcx, rcy, rcz);
                        opts.Relief = true;
                        break;
                    }

                    case BatchFlags.ReliefCameraRoll:   // #2187
                        if (!NextDouble(args, ref i, a, out double rcrv, out error)) return false;
                        opts.ReliefCameraRoll = rcrv;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefFarDetail:
                        if (!NextDouble(args, ref i, a, out double rfd, out error)) return false;
                        opts.ReliefFarDetail = rfd;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefHeightMode:
                        if (!Next(args, ref i, a, out string rhm, out error)) return false;
                        switch (rhm.ToLowerInvariant())
                        {
                            case "peak":   opts.ReliefHeightMode = global::FracturingFog.ReliefHeightMode.Peak; break;
                            case "robust": opts.ReliefHeightMode = global::FracturingFog.ReliefHeightMode.Robust; break;
                            case "fixed":  opts.ReliefHeightMode = global::FracturingFog.ReliefHeightMode.Fixed; break;
                            default:
                                error = $"Unknown --relief-height-mode '{rhm}'. Use peak|robust|fixed.";
                                return false;
                        }
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefHeightRef:
                        if (!NextDouble(args, ref i, a, out double rhr, out error)) return false;
                        opts.ReliefHeightRef = rhr;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefHeightBaseline:
                        if (!NextDouble(args, ref i, a, out double rhb, out error)) return false;
                        opts.ReliefHeightBaseline = rhb;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefTrueHeight:
                        opts.ReliefTrueHeight = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefHeightSource:
                        if (!Next(args, ref i, a, out string rhs, out error)) return false;
                        switch (rhs.ToLowerInvariant())
                        {
                            case "smooth":   opts.ReliefHeightSource = global::FracturingFog.ReliefHeightSource.Smooth; break;
                            case "trap":     opts.ReliefHeightSource = global::FracturingFog.ReliefHeightSource.Trap; break;
                            case "blend":    opts.ReliefHeightSource = global::FracturingFog.ReliefHeightSource.Blend; break;
                            case "distance": opts.ReliefHeightSource = global::FracturingFog.ReliefHeightSource.Distance; break;
                            case "primeterrace": opts.ReliefHeightSource = global::FracturingFog.ReliefHeightSource.PrimeTerrace; break;   // #1489
                            case "physical": opts.ReliefHeightSource = global::FracturingFog.ReliefHeightSource.Physical; break;   // #2282
                            default:
                                error = $"Unknown --relief-height-source '{rhs}'. Use smooth|trap|blend|distance|primeterrace|physical.";
                                return false;
                        }
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefHeightBlend:
                        if (!NextDouble(args, ref i, a, out double rhbl, out error)) return false;
                        opts.ReliefHeightBlend = rhbl;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefDistanceFalloff:
                        if (!NextDouble(args, ref i, a, out double rdf, out error)) return false;
                        opts.ReliefDistanceFalloff = rdf;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefTerraceRamp:   // #1489
                        if (!NextDouble(args, ref i, a, out double rtr, out error)) return false;
                        opts.ReliefTerraceRamp = rtr;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefPhysicalField:   // #2282
                        if (!Next(args, ref i, a, out string rpf, out error)) return false;
                        switch (rpf.ToLowerInvariant())
                        {
                            case "potential": opts.ReliefPhysicalField = global::FracturingFog.PhysicalHeightField.Potential; break;
                            case "time":      opts.ReliefPhysicalField = global::FracturingFog.PhysicalHeightField.Time; break;
                            default: error = $"Unknown {a} '{rpf}'. Use potential|time."; return false;
                        }
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefPhysicalRange:   // #2282
                    {
                        if (!Next(args, ref i, a, out string rpr, out error)) return false;
                        var ends = rpr.Split(',');
                        if (ends.Length != 2
                            || !double.TryParse(ends[0].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double rlo)
                            || !double.TryParse(ends[1].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double rhi)
                            || !double.IsFinite(rlo) || !double.IsFinite(rhi) || !(rlo < rhi))
                        { error = $"{a}: expects MIN,MAX with MIN < MAX (field values at the ground and at full height), got '{rpr}'."; return false; }
                        opts.ReliefPhysicalRange = (rlo, rhi);
                        opts.Relief = true;
                        break;
                    }

                    case BatchFlags.ReliefPhysicalInvert:   // #2282
                        opts.ReliefPhysicalInvert = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefHeightCurve:   // #2282
                        if (!Next(args, ref i, a, out string rhc, out error)) return false;
                        switch (rhc.ToLowerInvariant())
                        {
                            case "log":    opts.ReliefHeightCurve = global::FracturingFog.HeightCurve2D.Log; break;
                            case "sqrt":   opts.ReliefHeightCurve = global::FracturingFog.HeightCurve2D.Sqrt; break;
                            case "linear": opts.ReliefHeightCurve = global::FracturingFog.HeightCurve2D.Linear; break;
                            default: error = $"Unknown {a} '{rhc}'. Use log|sqrt|linear."; return false;
                        }
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefTerrainSmoothing:
                        if (!NextDouble(args, ref i, a, out double rts, out error)) return false;
                        opts.ReliefTerrainSmoothing = rts;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefNoCanonicalField:   // #1028
                        opts.ReliefNoCanonicalField = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefCpu:   // #1620
                        opts.ReliefCpu = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefDetailAnchor:
                        if (!Next(args, ref i, a, out string rda, out error)) return false;
                        switch (rda.ToLowerInvariant())
                        {
                            case "camera": opts.ReliefDetailAnchor = global::FracturingFog.ReliefDetailAnchor.Camera; break;
                            case "uniform": opts.ReliefDetailAnchor = global::FracturingFog.ReliefDetailAnchor.Uniform; break;
                            default:
                                error = $"Unknown --relief-detail-anchor '{rda}'. Use camera|uniform.";
                                return false;
                        }
                        opts.Relief = true;
                        break;

                    case BatchFlags.DofAperture:
                        if (!NextDouble(args, ref i, a, out double dofa, out error)) return false;
                        opts.ReliefDofAperture = dofa;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.DofFocus:
                        if (!NextDouble(args, ref i, a, out double doff, out error)) return false;
                        opts.ReliefDofFocus = doff;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefFroxel:
                        opts.ReliefFroxel = true;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.Glass:
                        opts.Transmission ??= 0.9;   // bare shorthand → visible glass
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefMotionBlur:
                        if (!NextDouble(args, ref i, a, out double mblur, out error)) return false;
                        opts.ReliefMotionBlur = mblur;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.CameraExposure:
                        if (!NextDouble(args, ref i, a, out double camEv, out error)) return false;
                        opts.CameraExposureEv = camEv;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefMotionBlurSamples:
                        if (!NextInt(args, ref i, a, out int mbsamp, out error)) return false;
                        opts.ReliefMotionBlurSamples = mbsamp;
                        opts.ReliefMotionBlur ??= 1.0;   // samples imply the effect on
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.Relight:
                        opts.Relight = true;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.RelightDiffuse:
                        if (!NextDouble(args, ref i, a, out double rlD, out error)) return false;
                        opts.RelightDiffuse = rlD; opts.Relight = true;
                        opts.ReliefRaymarch = true; opts.Relief = true;
                        break;

                    case BatchFlags.RelightSpecular:
                        if (!NextDouble(args, ref i, a, out double rlS, out error)) return false;
                        opts.RelightSpecular = rlS; opts.Relight = true;
                        opts.ReliefRaymarch = true; opts.Relief = true;
                        break;

                    case BatchFlags.RelightAo:
                        if (!NextDouble(args, ref i, a, out double rlAo, out error)) return false;
                        opts.RelightAo = rlAo; opts.Relight = true;
                        opts.ReliefRaymarch = true; opts.Relief = true;
                        break;

                    case BatchFlags.RelightAmbient:
                        if (!NextDouble(args, ref i, a, out double rlAmb, out error)) return false;
                        opts.RelightAmbient = rlAmb; opts.Relight = true;
                        opts.ReliefRaymarch = true; opts.Relief = true;
                        break;

                    case BatchFlags.Transmission:
                        if (!NextDouble(args, ref i, a, out double trv, out error)) return false;
                        opts.Transmission = trv;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.Ior:
                        if (!NextDouble(args, ref i, a, out double iorv, out error)) return false;
                        opts.Ior = iorv;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.AbsorptionDist:
                        if (!NextDouble(args, ref i, a, out double absv, out error)) return false;
                        opts.AbsorptionDist = absv;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.AbsorptionColor:
                        if (!Next(args, ref i, a, out string acv, out error)) return false;
                        if (!TryParseHexColor(acv, out uint acu))
                        {
                            error = $"{a} expected a hex colour like \"#RRGGBB\" or \"#AARRGGBB\", got '{acv}'.";
                            return false;
                        }
                        opts.AbsorptionColor = acu;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.GlassInternalMarch:
                        opts.GlassInternalMarch = true;
                        opts.Transmission ??= 0.9;   // the march only bites when glass is on
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.GlassInternalBounces:
                        if (!NextInt(args, ref i, a, out int gib, out error)) return false;
                        if (gib < 1 || gib > 6)
                        {
                            error = $"{a} expected an integer 1-6, got '{gib}'.";
                            return false;
                        }
                        opts.GlassInternalBounces = gib;
                        opts.GlassInternalMarch = true;   // bounces only bite with the internal march
                        opts.Transmission ??= 0.9;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefFroxelQuality:
                        if (!Next(args, ref i, a, out string fq, out error)) return false;
                        if (!Enum.TryParse<FracturingFog.Models.FroxelQuality>(fq, ignoreCase: true, out var fqv))
                        {
                            error = $"Unknown {BatchFlags.ReliefFroxelQuality} '{fq}'. Valid: {string.Join(", ", Enum.GetNames<FracturingFog.Models.FroxelQuality>())}";
                            return false;
                        }
                        opts.ReliefFroxelQuality = fqv;
                        opts.ReliefFroxel = true;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefFroxelTemporal:
                        opts.ReliefFroxelTemporal = true;
                        opts.ReliefFroxel = true;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefFroxelReproject:
                        opts.ReliefFroxelReproject = true;
                        opts.ReliefFroxelTemporal = true;   // reprojection is a temporal sub-mode
                        opts.ReliefFroxel = true;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefFroxelFeedback:
                        if (!NextDouble(args, ref i, a, out double rff, out error)) return false;
                        opts.ReliefFroxelFeedback = rff;
                        opts.ReliefFroxelTemporal = true;
                        opts.ReliefFroxel = true;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.FogLightMask:
                        if (!NextInt(args, ref i, a, out int flm, out error)) return false;
                        opts.FogLightMask = flm;
                        break;

                    // Curated volumetric knobs (#373). No relief implication — they
                    // set FractalParameters.Lighting, honoured by the 3D raymarchers
                    // and (when the user also enables --relief-raymarch) the relief
                    // volumetric path.
                    case BatchFlags.FogDensity:
                        if (!NextDouble(args, ref i, a, out double fgd, out error)) return false;
                        opts.FogDensity = fgd;
                        break;

                    case BatchFlags.FogHeightFalloff:
                        if (!NextDouble(args, ref i, a, out double fhf, out error)) return false;
                        opts.FogHeightFalloff = fhf;
                        break;

                    case BatchFlags.VolumeSteps:
                        if (!NextInt(args, ref i, a, out int vst, out error)) return false;
                        opts.VolumeSteps = vst;
                        break;

                    case BatchFlags.VolumeAnisotropy:
                        if (!NextDouble(args, ref i, a, out double van, out error)) return false;
                        opts.VolumeAnisotropy = van;
                        break;

                    // #1068 — froxel volumetrics on the 3D raymarchers.
                    case BatchFlags.Froxel3D:
                        opts.Froxel3D = true;
                        break;

                    // #1338 — Intel Open Image Denoise (3D families + relief raymarch).
                    case BatchFlags.Oidn:
                        opts.Oidn = true;
                        break;

                    case BatchFlags.OidnQuality:   // #1470
                        if (!Next(args, ref i, a, out string oq, out error)) return false;
                        if (int.TryParse(oq, out _) || !Enum.TryParse<FracturingFog.Models.OidnQuality>(oq, ignoreCase: true, out var oqv))
                        {
                            error = $"Unknown {BatchFlags.OidnQuality} '{oq}'. Valid: {string.Join(", ", Enum.GetNames<FracturingFog.Models.OidnQuality>())}";
                            return false;
                        }
                        opts.OidnQuality = oqv;
                        opts.Oidn = true;
                        break;

                    case BatchFlags.Froxel3DQuality:
                        if (!Next(args, ref i, a, out string f3q, out error)) return false;
                        if (!Enum.TryParse<FracturingFog.Models.FroxelQuality>(f3q, ignoreCase: true, out var f3qv))
                        {
                            error = $"Unknown {BatchFlags.Froxel3DQuality} '{f3q}'. Valid: {string.Join(", ", Enum.GetNames<FracturingFog.Models.FroxelQuality>())}";
                            return false;
                        }
                        opts.Froxel3DQuality = f3qv;
                        opts.Froxel3D = true;
                        break;

                    case BatchFlags.Froxel3DShadowSteps:
                        if (!NextInt(args, ref i, a, out int f3s, out error)) return false;
                        opts.Froxel3DShadowSteps = f3s;
                        opts.Froxel3D = true;
                        break;

                    // #1061 — fog the background (ray-miss) pixels too.
                    case BatchFlags.FogBackground:
                        opts.FogBackground = true;
                        break;

                    case BatchFlags.FogBackgroundDistance:
                        if (!NextDouble(args, ref i, a, out double fbd, out error)) return false;
                        opts.FogBackgroundDistance = fbd;
                        opts.FogBackground = true;   // a depth only bites with the background fog on
                        break;

                    case BatchFlags.FogColor:
                        if (!Next(args, ref i, a, out string fcv, out error)) return false;
                        if (!TryParseHexColor(fcv, out uint fcu))
                        {
                            error = $"{a} expected a hex colour like \"#RRGGBB\" or \"#AARRGGBB\", got '{fcv}'.";
                            return false;
                        }
                        opts.FogColor = fcu;
                        break;

                    case BatchFlags.VolumePaletteStrength:
                        if (!NextDouble(args, ref i, a, out double vps, out error)) return false;
                        opts.VolumePaletteStrength = vps;
                        break;

                    case BatchFlags.Denoise:
                        if (!NextInt(args, ref i, a, out int dni, out error)) return false;
                        opts.ReliefDenoiseIterations = dni;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.DenoiseColorSigma:
                        if (!NextDouble(args, ref i, a, out double dncs, out error)) return false;
                        opts.ReliefDenoiseColorSigma = dncs;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.DenoiseNormalSigma:
                        if (!NextDouble(args, ref i, a, out double dnns, out error)) return false;
                        opts.ReliefDenoiseNormalSigma = dnns;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.DenoiseDepthSigma:
                        if (!NextDouble(args, ref i, a, out double dnds, out error)) return false;
                        opts.ReliefDenoiseDepthSigma = dnds;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.DenoiseAdaptiveSs:
                        // Boolean flag — coupling only bites when --denoise > 0.
                        opts.ReliefDenoiseAdaptiveSupersample = true;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.DenoiseSimd:
                        // #1285 — boolean; only bites when --denoise > 0.
                        opts.ReliefDenoiseSimd = true;
                        opts.ReliefRaymarch = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefIsolate:
                        opts.ReliefIsolate = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefIsolateNoDetail:
                        opts.ReliefIsolateNoDetail = true;
                        opts.ReliefIsolate = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefIsolateThreshold:
                        if (!NextDouble(args, ref i, a, out double ritv, out error)) return false;
                        opts.ReliefIsolateThreshold = ritv;
                        opts.ReliefIsolate = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefIsolateByColor:
                        opts.ReliefIsolateByColor = true;
                        opts.ReliefIsolate = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefIsolateColors:
                        if (!Next(args, ref i, a, out string ricv, out error)) return false;
                        opts.ReliefIsolateColors = ricv;
                        opts.ReliefIsolateByColor = true;
                        opts.ReliefIsolate = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.ReliefIsolateTolerance:
                        if (!NextDouble(args, ref i, a, out double ricotv, out error)) return false;
                        opts.ReliefIsolateTolerance = ricotv;
                        opts.ReliefIsolate = true;
                        opts.Relief = true;
                        break;

                    case BatchFlags.Remote:
                        opts.Remote = true;
                        break;

                    case BatchFlags.Connection:
                        if (!Next(args, ref i, a, out string conn, out error)) return false;
                        opts.RemoteConnection = conn;
                        break;

                    case BatchFlags.Render:
                        if (!Next(args, ref i, a, out string preset, out error)) return false;
                        opts.RemotePreset = preset;
                        break;

                    case BatchFlags.MaxMinutes:
                        if (!NextInt(args, ref i, a, out int maxMinutes, out error)) return false;
                        opts.RemoteMaxMinutes = maxMinutes;
                        break;

                    case BatchFlags.Help:
                    case "-?":
                        error = "__help__";
                        return false;

                    default:
                        if (!TryConsumeLightFlag(args, ref i, a, opts, out bool matched, out error))
                            return false;   // matched --lightN-*, but its value was invalid
                        if (!matched) { error = $"Unknown argument: {a}"; return false; }
                        break;
                }
            }

            // Validation
            if (opts.Remote)
            {
                if (string.IsNullOrWhiteSpace(opts.RemoteConnection))
                    { error = "--remote requires --connection NAME"; return false; }
                if (string.IsNullOrWhiteSpace(opts.OutputPath))
                    { error = "--remote requires --out PATH for the returned bytes"; return false; }
                if (opts.RemoteMaxMinutes is < 1)
                    { error = $"{BatchFlags.MaxMinutes} must be at least 1."; return false; }
                if (opts.RemotePreset != null)
                {
                    if (string.IsNullOrWhiteSpace(opts.RemotePreset))
                        { error = $"{BatchFlags.Render} needs the name of a saved render preset."; return false; }
                    // The saved preset is the request: the other render flags are not read (the
                    // run names them), and the server's RequestLimits check the rest.
                    opts.RemoteUnread = given.Where(s => !BatchFlagCatalog.AppliesWithRenderPreset(s)).Select(s => s.Name).Distinct().ToArray();
                    return true;
                }
                // #2506 — the ordinary flags are the request, and one a server cannot do stops the command.
                if (opts.Mode is not (BatchMode.Image or BatchMode.Video))
                    { error = $"{BatchFlags.Remote} renders {BatchFlags.Mode} image or video; a {opts.Mode.ToString().ToLowerInvariant()} runs on this computer only."; return false; }
                var mode = opts.Mode;
                var refused = given.Select(s => BatchFlagCatalog.RemoteRefusal(s, mode)).OfType<string>().Distinct().ToList();
                if (refused.Count > 0)
                    { error = $"a server cannot do {string.Join(", ", refused)}: leave {(refused.Count == 1 ? "it" : "them")} out, or render on this computer."; return false; }
                if (opts.FractalType is FractalType.UserEquation or FractalType.Sandbox or FractalType.UserBulb)
                    { error = $"a server does not render {opts.FractalType}: it runs no equations from outside."; return false; }
                // The rest is checked as for a render on this computer.
            }

            // Regrade (EXR read-back, #396) is a standalone utility mode: read an
            // .exr, tonemap it, write it. No fractal render → no region/coord/size
            // requirement (output dims come from the EXR). Just an input + an output.
            if (opts.Mode == BatchMode.Regrade)
            {
                if (string.IsNullOrWhiteSpace(opts.RegradeExrInput))
                    { error = "--regrade-exr requires an input .exr path."; return false; }
                if (string.IsNullOrWhiteSpace(opts.OutputPath))
                    { error = "--regrade-exr requires --out PATH."; return false; }
                if (opts.ViewExposureEv is < -16.0 or > 16.0)
                    { error = "--exposure must be -16..16 (stops)."; return false; }
                return true;
            }

            // Relight round-trip (AOV-EXR read-back, #718) is a standalone utility mode:
            // read a multi-layer AOV .exr, recombine its lighting passes, write it. No
            // fractal render → no region/coord/size requirement (dims come from the EXR).
            // The --relight-* gains are range-checked below (shared with the live path).
            if (opts.Mode == BatchMode.Relight)
            {
                if (string.IsNullOrWhiteSpace(opts.RelightFromInput))
                    { error = "--relight-from requires an input .exr path."; return false; }
                if (string.IsNullOrWhiteSpace(opts.OutputPath))
                    { error = "--relight-from requires --out PATH."; return false; }
                if (opts.RelightDiffuse is < 0.0 or > 8.0)
                    { error = "--relight-diffuse must be 0..8."; return false; }
                if (opts.RelightSpecular is < 0.0 or > 8.0)
                    { error = "--relight-specular must be 0..8."; return false; }
                if (opts.RelightAo is < 0.0 or > 4.0)
                    { error = "--relight-ao must be 0..4."; return false; }
                if (opts.RelightAmbient is < 0.0 or > 4.0)
                    { error = "--relight-ambient must be 0..4."; return false; }
                return true;
            }

            // #1615 — the .kfr is read by ResolveKfr after the parse; here only the
            // combinations it can never satisfy.
            if (opts.KfrPath != null)
            {
                if (!string.IsNullOrWhiteSpace(opts.RegionName))
                    { error = $"{BatchFlags.Kfr} and {BatchFlags.Region} cannot be combined."; return false; }
                if (opts.EquationName != null || opts.EquationSource != null)   // #1649 — the file names its formula
                    { error = $"{BatchFlags.Kfr} brings its own formula; it cannot be combined with {(opts.EquationName != null ? BatchFlags.Equation : BatchFlags.EquationSource)}."; return false; }
                if (opts.FragImportPath != null)
                    { error = $"{BatchFlags.Kfr} and {BatchFlags.FragImport} cannot be combined."; return false; }
            }

            // #2230 — the script itself is read, and the family checked, by ResolveFrag after the parse.
            if (opts.FragImportPath != null && !string.IsNullOrWhiteSpace(opts.RegionName))
                { error = $"{BatchFlags.FragImport} and {BatchFlags.Region} cannot be combined."; return false; }

            // Slideshow + scene modes pull their region/theme set from the named
            // config / scene shots — no region/coord requirement.
            if (opts.Mode != BatchMode.Slideshow && opts.Mode != BatchMode.Scene
                && string.IsNullOrWhiteSpace(opts.RegionName))
            {
                // --explore may start from the family's home view (no coordinates).
                bool noCoords = opts.CenterX == null && opts.CenterY == null && opts.Zoom == null;
                if (opts.Explore != null && noCoords) { }
                else if (opts.KfrPath == null && opts.FragImportPath == null && (opts.CenterX == null || opts.CenterY == null || opts.Zoom == null))
                {
                    error = "Must specify --region NAME, --kfr FILE, --frag-import FILE, or all of --x --y --zoom (and optionally --iter), or --explore alone (starts at the family's home view).";
                    return false;
                }
            }

            if (string.IsNullOrWhiteSpace(opts.OutputPath))
            {
                error = "Missing --out PATH.";
                return false;
            }

            if (opts.Width < 16 || opts.Height < 16)
            {
                error = "Width/height must be at least 16.";
                return false;
            }

            // #1612 — past the deepest tier's ceiling the render collapses to one
            // flat colour and used to exit 0, which a timing script can't tell from a
            // real image. Refuse it. #1860 — the deepest tier is Unbounded (#1861): no
            // ceiling, a view past 1e100 renders in it.
            double zoomCeiling = QualityPreset.Deepest.ZoomMax;
            if (opts.Zoom > zoomCeiling)
            {
                error = $"--zoom {opts.Zoom.Value.ToString("G4", CultureInfo.InvariantCulture)} is past the deepest supported zoom "
                      + $"({zoomCeiling.ToString("G4", CultureInfo.InvariantCulture)}); deeper zoom is tracked in #1428.";
                return false;
            }
            if (opts.VideoStartZoomSet && opts.VideoStartZoom > zoomCeiling)
            {
                error = $"--start-zoom {opts.VideoStartZoom.ToString("G4", CultureInfo.InvariantCulture)} is past the deepest supported zoom "
                      + $"({zoomCeiling.ToString("G4", CultureInfo.InvariantCulture)}); deeper zoom is tracked in #1428.";
                return false;
            }

            // Post-FX range checks (parity with the interactive sliders).
            if (opts.Brightness is < -100 or > 100)
                { error = "--brightness must be -100..100."; return false; }
            if (opts.Contrast is < -100 or > 100)
                { error = "--contrast must be -100..100."; return false; }
            if (opts.Gamma is < -100 or > 100)
                { error = "--gamma must be -100..100."; return false; }
            if (opts.Warp is not (>= 0 and <= 1))   // #523
                { error = "--warp must be 0..1 (turns)."; return false; }
            if (opts.WarpRate is not (>= -5 and <= 5))
                { error = "--warp-rate must be -5..5 (turns per second)."; return false; }
            if (opts.Adaptive is < 0 or > 100)
                { error = "--adaptive must be 0..100."; return false; }
            if (opts.InteriorAlpha is < 0 or > 255)
                { error = "--interior-alpha must be 0..255."; return false; }
            if (opts.ViewExposureEv is < -16.0 or > 16.0)
                { error = "--exposure must be -16..16 (stops)."; return false; }
            if (opts.AovExr && opts.Mode != BatchMode.Image)
                { error = "--aov-exr is image mode only."; return false; }
            // #2085 — the Poster form's framing, rotate and named watermark.
            if (opts.Mode != BatchMode.Image
                && (opts.Fit != PosterAspectMode.Aspect || opts.FitFrame != null || opts.Rotate || opts.WatermarkName != null || opts.Dpi != null))
                { error = $"{BatchFlags.Fit}, {BatchFlags.FitFrame}, {BatchFlags.Rotate}, {BatchFlags.Dpi} and {BatchFlags.WatermarkName} are image mode only."; return false; }
            if (opts.Dpi is < 1 or > 9600)
                { error = $"{BatchFlags.Dpi} must be 1..9600."; return false; }
            // #2223 — the view's turn: a still only, -360..360 degrees.
            if (opts.ViewTurn != null && opts.Mode != BatchMode.Image)
                { error = $"{BatchFlags.ViewTurn} is image mode only (a scene's 2D camera track turns a video)."; return false; }
            if (opts.ViewTurn is { } viewTurnDeg && (!double.IsFinite(viewTurnDeg) || viewTurnDeg < -360.0 || viewTurnDeg > 360.0))
                { error = $"{BatchFlags.ViewTurn} must be -360..360 (degrees, clockwise)."; return false; }
            if (opts.WatermarkName != null && !opts.Watermark)
                { error = $"{BatchFlags.WatermarkName} cannot be combined with {BatchFlags.NoWatermark}."; return false; }
            if (opts.WatermarkName != null && string.IsNullOrWhiteSpace(opts.WatermarkName))
                { error = $"{BatchFlags.WatermarkName} needs a saved watermark name."; return false; }
            // #1305 — fractal QR code.
            if (opts.QrModulePx is < 0 or > QrCodeOptions.MaxModulePixels)
                { error = $"--qr-module-px must be 0..{QrCodeOptions.MaxModulePixels} (0 = auto)."; return false; }
            if (opts.QrVersion is < 1 or > 40)
                { error = "--qr-version must be 1..40."; return false; }
            if (opts.QrMask is < 0 or > 7)
                { error = "--qr-mask must be 0..7."; return false; }
            if (opts.QrSearch != null && opts.Explore != null)
                { error = "--qr-search cannot be combined with --explore (both choose the view)."; return false; }
            if (opts.QrDot is < QrCodeOptions.MinDotFraction or > QrCodeOptions.MaxDotFraction)
                { error = $"--qr-dot must be {QrCodeOptions.MinDotFraction}..{QrCodeOptions.MaxDotFraction}."; return false; }
            if (opts.QrBevelHeight is < QrCodeOptions.MinBevelHeight or > QrCodeOptions.MaxBevelHeight)
                { error = $"--qr-bevel-height must be {QrCodeOptions.MinBevelHeight}..{QrCodeOptions.MaxBevelHeight}."; return false; }
            if (opts.QrBevelWidth is < QrCodeOptions.MinBevelWidth or > QrCodeOptions.MaxBevelWidth)
                { error = $"--qr-bevel-width must be {QrCodeOptions.MinBevelWidth}..{QrCodeOptions.MaxBevelWidth}."; return false; }
            if (opts.QrBevelSpecular is < 0 or > 1)
                { error = "--qr-bevel-specular must be 0..1."; return false; }
            if (opts.QrBevelShadow is < 0 or > 1)
                { error = "--qr-bevel-shadow must be 0..1."; return false; }
            if (opts.QrReliefHeight is < QrCodeOptions.MinReliefHeight or > QrCodeOptions.MaxReliefHeight)
                { error = $"--qr-relief-height must be {QrCodeOptions.MinReliefHeight}..{QrCodeOptions.MaxReliefHeight}."; return false; }
            if (opts.QrReliefTerrain is < 0 or > 1)
                { error = "--qr-relief-terrain must be 0..1."; return false; }
            if (opts.MathOverlay3D != null && opts.MathOverlay != null)
                { error = $"{BatchFlags.MathOverlay3D} and {BatchFlags.MathOverlay} cannot be combined (one is for 3D views, the other for 2D)."; return false; }
            // #1746 — stills and video frames draw the pinned overlay. A slideshow or scene shows many
            // regions, and a pinned point belongs to one view, so it is an error there, never a silent drop.
            if ((opts.MathOverlay3D != null || opts.MathOverlay != null) && opts.Mode is BatchMode.Slideshow or BatchMode.Scene)
                { error = $"{(opts.MathOverlay3D != null ? BatchFlags.MathOverlay3D : BatchFlags.MathOverlay)} draws on a still or a --mode video; a slideshow or scene shows many views, and a pinned point belongs to one."; return false; }
            if (opts.BasinStats != null)
            {
                if (opts.Mode != BatchMode.Image) { error = $"{BatchFlags.BasinStats} is image mode only."; return false; }
                if (!string.Equals(System.IO.Path.GetExtension(opts.BasinStats), ".json", StringComparison.OrdinalIgnoreCase))
                    { error = $"{BatchFlags.BasinStats} writes a .json file."; return false; }
            }
            // #2265
            if (opts.TrustOverlay != new FracturingFog.Render.TrustOverlaySettings() || opts.TrustMask != null)
            {
                if (opts.Mode != BatchMode.Image) { error = "The --trust-* flags are image mode only."; return false; }
                if (opts.AovExr) { error = "The --trust-* flags do not go with --aov-exr (it writes layers, not a finished picture)."; return false; }
                if (opts.TrustMask != null && !string.Equals(System.IO.Path.GetExtension(opts.TrustMask), ".png", StringComparison.OrdinalIgnoreCase))
                    { error = $"{BatchFlags.TrustMask} writes a .png file."; return false; }
            }
            // #2235
            if (opts.RunReport != null || opts.ConvergenceCheck != null)
            {
                if (opts.Mode != BatchMode.Image) { error = $"{(opts.RunReport != null ? BatchFlags.RunReport : BatchFlags.ConvergenceCheck)} is image mode only."; return false; }
                if (opts.RunReport is not (null or "on" or "off") && !string.Equals(System.IO.Path.GetExtension(opts.RunReport), ".json", StringComparison.OrdinalIgnoreCase))
                    { error = $"{BatchFlags.RunReport} takes on, off or a .json file to write."; return false; }
            }
            if (opts.MathPlane3DMesh != null
                && System.Array.IndexOf(MathPlane3DMeshExtensions, System.IO.Path.GetExtension(opts.MathPlane3DMesh).ToLowerInvariant()) < 0)
                { error = "--math-plane-3d-mesh must be a .glb, .gltf or .stl path."; return false; }
            if (opts.QrMesh != null)
            {
                string mext = System.IO.Path.GetExtension(opts.QrMesh).ToLowerInvariant();
                if (mext is not (".stl" or ".obj" or ".3mf"))
                    { error = "--qr-mesh must be a .stl, .obj or .3mf path."; return false; }
            }
            if (opts.QrMeshSize is < QrCodeOptions.MinMeshSizeMm or > QrCodeOptions.MaxMeshSizeMm)
                { error = $"--qr-mesh-size must be {QrCodeOptions.MinMeshSizeMm}..{QrCodeOptions.MaxMeshSizeMm} mm."; return false; }
            if (opts.QrMeshBase is < QrCodeOptions.MinMeshBaseMm or > QrCodeOptions.MaxMeshBaseMm)
                { error = $"--qr-mesh-base must be {QrCodeOptions.MinMeshBaseMm}..{QrCodeOptions.MaxMeshBaseMm} mm."; return false; }
            if (opts.QrMeshHeight is < QrCodeOptions.MinMeshHeightMm or > QrCodeOptions.MaxMeshHeightMm)
                { error = $"--qr-mesh-height must be {QrCodeOptions.MinMeshHeightMm}..{QrCodeOptions.MaxMeshHeightMm} mm."; return false; }
            if (opts.QrMeshTerrain is < 0 or > QrCodeOptions.MaxMeshTerrainMm)
                { error = $"--qr-mesh-terrain must be 0..{QrCodeOptions.MaxMeshTerrainMm} mm."; return false; }
            if (opts.QrReliefMinElevation is < QrCodeOptions.MinReliefElevation or > 89)
                { error = $"--qr-relief-min-elevation must be {QrCodeOptions.MinReliefElevation}..89."; return false; }
            if (opts.QrPayload != null)
            {
                if (opts.QrPayload.Length == 0)
                    { error = "--qr-payload must not be empty."; return false; }
                if (System.Text.Encoding.UTF8.GetByteCount(opts.QrPayload) > QrCodeOptions.MaxPayloadBytes)
                    { error = $"--qr-payload is longer than the largest QR code holds ({QrCodeOptions.MaxPayloadBytes} bytes)."; return false; }
                if (opts.Mode != BatchMode.Image)
                    { error = "--qr-payload is image mode only."; return false; }
                if (opts.AovExr)
                    { error = "--qr-payload cannot be combined with --aov-exr (the QR is composited into a flat image)."; return false; }
            }
            if (opts.AcidPattern is < 0 or >= FractalParameters.AcidWarpPatternCount)
                { error = $"--acid-pattern must be 0..{FractalParameters.AcidWarpPatternCount - 1}."; return false; }
            if (opts.ReliefHeight is <= 0)
                { error = "--relief-height must be > 0."; return false; }
            if (opts.ReliefDetailGain is < 0 or > 8)
                { error = "--relief-detail-gain must be 0..8 (1 = off)."; return false; }
            if (opts.ReliefDetailRadius is < 0 or > 256)
                { error = "--relief-detail-radius must be 0..256 (0 = auto)."; return false; }
            if (opts.ReliefHeightGamma is < 0.05 or > 8)
                { error = "--relief-height-gamma must be 0.05..8 (1 = off)."; return false; }
            if (opts.ReliefStrength is < 0 or > 1)
                { error = "--relief-strength must be 0..1."; return false; }
            if (opts.ReliefShadow is < 0 or > 1)
                { error = "--relief-shadow must be 0..1."; return false; }
            if (opts.ReliefLightAzimuth is < 0 or > 360)
                { error = "--relief-light-azimuth must be 0..360."; return false; }
            if (opts.ReliefLightElevation is < -90 or > 90)
                { error = "--relief-light-elevation must be -90..90."; return false; }
            if (opts.ReliefCameraAzimuth is < 0 or > 360)
                { error = "--relief-camera-azimuth must be 0..360."; return false; }
            if (opts.ReliefCameraElevation is < -90 or > 90)
                { error = "--relief-camera-elevation must be -90..90."; return false; }
            if (opts.ReliefCameraFov is < 1 or > 179)
                { error = "--relief-camera-fov must be 1..179."; return false; }
            if (opts.ReliefCameraZoom is <= 0)
                { error = "--relief-camera-zoom must be > 0."; return false; }
            if (opts.ReliefCameraRoll is < -360 or > 360)
                { error = "--relief-camera-roll must be -360..360 degrees."; return false; }
            if (opts.ReliefFarDetail is < 0.15 or > 1.0)
                { error = "--relief-far-detail must be 0.15..1 (1 = off, lower = more far detail)."; return false; }
            // #1026 — the fixed reference / baseline belong to fixed mode; either one
            // alone selects it.
            if (opts.ReliefHeightBlend is < 0 or > 1)
                { error = "--relief-height-blend must be 0..1 (0 = all smooth, 1 = all trap)."; return false; }
            if (opts.ReliefDistanceFalloff is < 0.002 or > 0.2)
                { error = "--relief-distance-falloff must be 0.002..0.2 (fraction of the view's short axis)."; return false; }
            if (opts.ReliefTerraceRamp is < 0 or > 8)
                { error = "--relief-terrace-ramp must be 0..8 (terrace steps; 0 = flat treads)."; return false; }
            if (opts.ReliefTerrainSmoothing is < 0 or > 0.05)
                { error = "--relief-terrain-smoothing must be 0..0.05 (fraction of the view's short axis; 0 = off)."; return false; }
            if (opts.ReliefHeightRef is <= 0)
                { error = "--relief-height-ref must be > 0."; return false; }
            if (opts.ReliefHeightBaseline is < 0)
                { error = "--relief-height-baseline must be >= 0."; return false; }
            if (opts.ReliefHeightRef.HasValue || opts.ReliefHeightBaseline.HasValue)
            {
                if (opts.ReliefHeightMode is { } rhmode && rhmode != global::FracturingFog.ReliefHeightMode.Fixed)
                    { error = "--relief-height-ref / --relief-height-baseline need --relief-height-mode fixed."; return false; }
                opts.ReliefHeightMode = global::FracturingFog.ReliefHeightMode.Fixed;
            }
            if (opts.ReliefFroxelFeedback is < 0.0 or > 0.99)
                { error = "--relief-froxel-feedback must be 0..0.99."; return false; }
            if (opts.ReliefDofAperture is < 0 or > 1)
                { error = "--dof-aperture must be 0..1."; return false; }
            if (opts.ReliefDofFocus is < 0)
                { error = "--dof-focus must be >= 0."; return false; }
            if (opts.Transmission is < 0.0 or > 1.0)
                { error = "--transmission must be 0..1."; return false; }
            // #1012 — stereo ranges (the Lighting & FX dialog's).
            if (opts.StereoEyeSep is < 0.0 or > 0.25)
                { error = "--stereo-eye-sep must be 0..0.25 (world units)."; return false; }
            if (opts.StereoConvergence is < -0.2 or > 0.2)
                { error = "--stereo-convergence must be -0.2..0.2."; return false; }
            if (opts.StereoMaxDisparity is < 0.0 or > 0.15)
                { error = "--stereo-max-disparity must be 0..0.15."; return false; }
            if (opts.StereoFov is < 20.0 or > 120.0)
                { error = "--stereo-fov must be 20..120 (degrees)."; return false; }
            if (opts.AutostereoEyeSep is < 0.03 or > 0.4)
                { error = "--autostereo-eye-sep must be 0.03..0.4 (fraction of the width)."; return false; }
            if (opts.AutostereoDepth is < 0.05 or > 0.75)
                { error = "--autostereo-depth must be 0.05..0.75."; return false; }
            if (opts.AutostereoSmoothing is < 0 or > 32)
                { error = "--autostereo-smoothing must be 0..32 (pixels)."; return false; }
            if (opts.AutostereoLevels is < 0 or > 64)
                { error = "--autostereo-levels must be 0..64 (0 = continuous)."; return false; }
            if (opts.AutostereoTemporal is < 0.0 or > 0.9)
                { error = "--autostereo-temporal must be 0..0.9."; return false; }
            if (opts.AutostereoSeed is < 0)
                { error = "--autostereo-seed must be >= 0."; return false; }
            if (opts.Ior is < 1.0 or > 3.0)
                { error = "--ior must be 1..3."; return false; }
            if (opts.AbsorptionDist is <= 0.0)
                { error = "--absorption-dist must be > 0."; return false; }
            if (opts.ReliefMotionBlur is < 0.0 or > 4.0)
                { error = "--relief-motion-blur must be 0..4."; return false; }
            if (opts.ReliefMotionBlurSamples is < 2 or > 64)
                { error = "--relief-motion-blur-samples must be 2..64."; return false; }
            if (opts.CameraExposureEv is < -16.0 or > 16.0)
                { error = "--camera-exposure must be -16..16 (stops)."; return false; }
            if (opts.RelightDiffuse is < 0.0 or > 8.0)
                { error = "--relight-diffuse must be 0..8."; return false; }
            if (opts.RelightSpecular is < 0.0 or > 8.0)
                { error = "--relight-specular must be 0..8."; return false; }
            if (opts.RelightAo is < 0.0 or > 4.0)
                { error = "--relight-ao must be 0..4."; return false; }
            if (opts.RelightAmbient is < 0.0 or > 4.0)
                { error = "--relight-ambient must be 0..4."; return false; }
            if (opts.ReliefDenoiseIterations is < 0 or > 8)
                { error = "--denoise must be 0..8 (passes)."; return false; }
            if (opts.ReliefDenoiseColorSigma is <= 0)
                { error = "--denoise-color-sigma must be > 0."; return false; }
            if (opts.ReliefDenoiseNormalSigma is <= 0)
                { error = "--denoise-normal-sigma must be > 0."; return false; }
            if (opts.ReliefDenoiseDepthSigma is <= 0)
                { error = "--denoise-depth-sigma must be > 0."; return false; }
            if (opts.ReliefIsolateThreshold is < 0 or > 1)
                { error = "--relief-isolate-threshold must be 0..1."; return false; }
            if (opts.ReliefIsolateTolerance is < 0 or > 1)
                { error = "--relief-isolate-tolerance must be 0..1."; return false; }

            if (opts.FogLightMask is < 0 or > 7)
                { error = "--fog-light-mask must be 0..7 (bit n = light n+1 lights the fog)."; return false; }

            // Curated volumetric knobs (#373).
            if (opts.FogDensity is < 0 or > 10)
                { error = "--fog-density must be 0..10."; return false; }
            if (opts.FogHeightFalloff is < 0 or > 10)
                { error = "--fog-height-falloff must be 0..10."; return false; }
            if (opts.Froxel3DShadowSteps is < 0 or > 128)
                { error = "--froxel-3d-shadow-steps must be 0..128."; return false; }
            if (opts.FogBackgroundDistance is < 0.5 or > 100)
                { error = "--fog-background-distance must be 0.5..100 (world units)."; return false; }
            if (opts.VolumeSteps is < 0 or > 256)
                { error = "--volume-steps must be 0..256 (in-scatter step count; 0 = exp fog only)."; return false; }
            if (opts.VolumeAnisotropy is < -1 or > 1)
                { error = "--volume-anisotropy must be -1..1 (Henyey-Greenstein phase g)."; return false; }
            if (opts.VolumePaletteStrength is < 0 or > 1)
                { error = "--volume-palette-strength must be 0..1."; return false; }

            // Per-light point / spot overrides (roadmap S8, #404).
            for (int li = 0; li < opts.Lights.Length; li++)
            {
                var L = opts.Lights[li];
                int n = li + 1;
                if (L.Intensity is < 0 or > 4)
                    { error = $"--light{n}-intensity must be 0..4."; return false; }
                if (L.Range is < 0 or > 100)
                    { error = $"--light{n}-range must be 0..100."; return false; }
                if (L.SpotInnerDeg is < 0 or > 90)
                    { error = $"--light{n}-cone inner must be 0..90 (degrees)."; return false; }
                if (L.SpotOuterDeg is < 0 or > 90)
                    { error = $"--light{n}-cone outer must be 0..90 (degrees)."; return false; }
                if (L.AreaAngularRadius is < 0 or > 90)
                    { error = $"--light{n}-area must be 0..90 (angular radius, degrees; 0 = punctual)."; return false; }
            }

            if (opts.Mode == BatchMode.Slideshow)
            {
                // VideoSeconds reuses --seconds parser; mirror into slideshow.
                opts.SlideshowSeconds = opts.VideoSeconds;
                if (opts.SlideshowSeconds < 0.0 || opts.SlideshowSeconds > 7_200.0)
                    { error = "--seconds for slideshow must be 0..7200 (2 hours)."; return false; }
                if (opts.VideoFps < 1 || opts.VideoFps > 240)
                    { error = "--fps must be 1..240."; return false; }
            }

            if (opts.Mode == BatchMode.Video)
            {
                if (opts.VideoSeconds < 0.5 || opts.VideoSeconds > 600.0)
                    { error = "--seconds must be 0.5..600."; return false; }
                if (opts.VideoFps < 1 || opts.VideoFps > 240)
                    { error = "--fps must be 1..240."; return false; }
                if (System.Math.Abs(opts.VideoOrbitDegrees) > 3600.0)
                    { error = "--orbit must be within ±3600 degrees."; return false; }
                if (!opts.KeepFramesSpecified)
                    opts.KeepFrames = opts.Lossless == BatchLossless.None;
            }

            if (opts.Mode == BatchMode.Scene)
            {
                if (string.IsNullOrWhiteSpace(opts.SceneName))
                    { error = "Scene mode requires --scene NAME."; return false; }
                if (opts.VideoFps < 1 || opts.VideoFps > 240)
                    { error = "--fps must be 1..240."; return false; }
                if (opts.MotionBlurSubframes < 1 || opts.MotionBlurSubframes > 64)
                    { error = "--motion-blur must be 1..64."; return false; }
                if (opts.ShutterFraction <= 0.0 || opts.ShutterFraction > 1.0)
                    { error = "--shutter must be in (0, 1]."; return false; }
            }

            return true;
        }

        /// <summary>Map a friendly --view-transform name to the enum. Accepts the
        /// short aliases the interactive selector shows (aces, agx) as well as the
        /// exact enum names.</summary>
        internal static bool TryParseViewTransform(string s, out FracturingFog.Imaging.ViewTransform vt)
        {
            switch (s.Trim().ToLowerInvariant())
            {
                case "none":     vt = FracturingFog.Imaging.ViewTransform.None; return true;
                case "reinhard": vt = FracturingFog.Imaging.ViewTransform.Reinhard; return true;
                case "aces":
                case "acesfilmic": vt = FracturingFog.Imaging.ViewTransform.AcesFilmic; return true;
                case "agx":      vt = FracturingFog.Imaging.ViewTransform.AgX; return true;
                case "filmic":
                case "hable":    vt = FracturingFog.Imaging.ViewTransform.Filmic; return true;
                default:
                    // Fall back to the exact enum spelling for forward-compat.
                    return Enum.TryParse(s, ignoreCase: true, out vt)
                        && Enum.IsDefined(vt);
            }
        }

        /// <summary>Parse a <c>--lightN-field</c> flag (roadmap S8, #404) onto
        /// <paramref name="opts"/>.Lights[N-1]. <paramref name="matched"/> is true
        /// when <paramref name="a"/> was a per-light flag (whether or not the value
        /// parsed). Returns false only when a per-light flag matched but its value
        /// was invalid (<paramref name="err"/> set). Any per-light flag implies
        /// relief + raymarch (positional lights are a relief-raymarch feature).</summary>
        private static bool TryConsumeLightFlag(string[] args, ref int i, string a,
            BatchOptions opts, out bool matched, out string? err)
        {
            matched = false; err = null;
            string s = a.ToLowerInvariant();
            // Grammar: --light<N>-<field>, N ∈ 1..3.
            if (!s.StartsWith("--light", StringComparison.Ordinal) || s.Length < 9) return true;
            char digit = s[7];
            if (digit < '1' || digit > '3' || s[8] != '-') return true;
            int idx = digit - '1';
            string field = s.Substring(9);
            var light = opts.Lights[idx];

            switch (field)
            {
                case BatchFlags.LightFieldType:
                    if (!Next(args, ref i, a, out string tv, out err)) { matched = true; return false; }
                    matched = true;
                    switch (tv.Trim().ToLowerInvariant())
                    {
                        case "directional": case "dir": light.Type = LightType.Directional; break;
                        case "point":       light.Type = LightType.Point; break;
                        case "spot":        light.Type = LightType.Spot; break;
                        default: err = $"{a} expected directional|point|spot, got '{tv}'."; return false;
                    }
                    break;

                case BatchFlags.LightFieldIntensity:
                    if (!NextDouble(args, ref i, a, out double iv, out err)) { matched = true; return false; }
                    matched = true; light.Intensity = iv;
                    break;

                case BatchFlags.LightFieldDir:
                    if (!Next(args, ref i, a, out string dv, out err)) { matched = true; return false; }
                    matched = true;
                    if (!TryParseCsvDoubles(dv, 2, out double[] dvv)) { err = $"{a} expected \"theta,phi\", got '{dv}'."; return false; }
                    light.Theta = dvv[0]; light.Phi = dvv[1];
                    break;

                case BatchFlags.LightFieldPos:
                    if (!Next(args, ref i, a, out string pv, out err)) { matched = true; return false; }
                    matched = true;
                    if (!TryParseCsvDoubles(pv, 3, out double[] pvv)) { err = $"{a} expected \"x,y,z\", got '{pv}'."; return false; }
                    light.PosX = pvv[0]; light.PosY = pvv[1]; light.PosZ = pvv[2];
                    break;

                case BatchFlags.LightFieldRange:
                    if (!NextDouble(args, ref i, a, out double rv, out err)) { matched = true; return false; }
                    matched = true; light.Range = rv;
                    break;

                case BatchFlags.LightFieldCone:
                    if (!Next(args, ref i, a, out string cv, out err)) { matched = true; return false; }
                    matched = true;
                    if (!TryParseCsvDoubles(cv, 2, out double[] cvv)) { err = $"{a} expected \"inner,outer\", got '{cv}'."; return false; }
                    light.SpotInnerDeg = cvv[0]; light.SpotOuterDeg = cvv[1];
                    break;

                case BatchFlags.LightFieldColor:
                    if (!Next(args, ref i, a, out string colv, out err)) { matched = true; return false; }
                    matched = true;
                    if (!TryParseHexColor(colv, out uint colu)) { err = $"{a} expected a hex colour like \"#RRGGBB\" or \"#AARRGGBB\", got '{colv}'."; return false; }
                    light.Color = colu;
                    break;

                case BatchFlags.LightFieldArea:
                    if (!NextDouble(args, ref i, a, out double arv, out err)) { matched = true; return false; }
                    matched = true; light.AreaAngularRadius = arv;
                    break;

                default:
                    return true;   // --lightN- prefix but unknown field → not ours
            }

            // #490 — force the relief raymarch path ONLY when the flag actually
            // implies it: a positional light TYPE (point/spot), or the
            // positional-only fields (pos / range / cone). Plain directional
            // fields (type directional, dir, intensity, color, area) must NOT flip
            // replay to relief — lights apply to every 3D family and the 2D shade
            // path, not just relief. (Was: any --lightN-* forced relief, which
            // silently switched a Mandelbulb / flat-2D scene to relief-raymarch.)
            bool positionalImplied =
                field == BatchFlags.LightFieldPos ||
                field == BatchFlags.LightFieldRange ||
                field == BatchFlags.LightFieldCone ||
                (field == BatchFlags.LightFieldType && light.Type != LightType.Directional);
            if (positionalImplied)
            {
                opts.Relief = true;
                opts.ReliefRaymarch = true;
            }
            return true;
        }

        /// <summary>Parse a hex colour to packed 0xAARRGGBB. Accepts an optional
        /// leading '#' or "0x"; 6 digits (RRGGBB, alpha forced to FF) or 8 digits
        /// (AARRGGBB). Returns false on any other length or a non-hex digit.</summary>
        public static bool TryParseHexColor(string s, out uint color)
        {
            color = 0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            string h = s.Trim();
            if (h.StartsWith("#", StringComparison.Ordinal)) h = h.Substring(1);
            else if (h.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) h = h.Substring(2);
            if (h.Length != 6 && h.Length != 8) return false;
            if (!uint.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) return false;
            color = h.Length == 6 ? (0xFF000000u | v) : v;   // 6 digits → opaque
            return true;
        }

        /// <summary>Parse exactly <paramref name="count"/> comma-separated invariant
        /// doubles. Returns false on the wrong count or an unparseable field.</summary>
        public static bool TryParseCsvDoubles(string s, int count, out double[] values)
        {
            values = Array.Empty<double>();
            var parts = (s ?? string.Empty).Split(',');
            if (parts.Length != count) return false;
            var outv = new double[count];
            for (int k = 0; k < count; k++)
                if (!double.TryParse(parts[k].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out outv[k]))
                    return false;
            values = outv;
            return true;
        }

        /// <summary>#1233 — a centre coordinate: a plain decimal (parsed as a
        /// double, exactly as before) or octuple-double limbs <c>Hi|Lo|…</c>
        /// (2..8 finite doubles, each written round-trippably), the form the
        /// Command builder emits for deep views. <paramref name="limbs"/> holds
        /// one value for a decimal, the given limbs otherwise.</summary>
        public static bool TryParseCoordinate(string? s, out double[] limbs)
        {
            limbs = Array.Empty<double>();
            if (string.IsNullOrWhiteSpace(s)) return false;
            // #1860 — a decimal with more digits than a double holds fills all eight limbs
            // (CoordNotation, as the live CX / CY boxes); past OD the exact centre carries
            // the rest (CliExactCentre). Up to 17 digits it stays a double, as before.
            if (!s.Contains('|') && FracturingFog.FFMath.ExactCentre.SignificantDigits(s.Trim()) > 17)
            {
                if (!FracturingFog.ViewState.CoordNotation.TryParse(s,
                        out double h0, out double h1, out double h2, out double h3,
                        out double h4, out double h5, out double h6, out double h7)
                    || !double.IsFinite(h0)) return false;
                limbs = new[] { h0, h1, h2, h3, h4, h5, h6, h7 };
                return true;
            }
            var parts = s.Split('|');
            if (parts.Length > 8) return false;
            var v = new double[parts.Length];
            for (int k = 0; k < parts.Length; k++)
                if (!double.TryParse(parts[k].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[k])
                    || !double.IsFinite(v[k])) return false;
            limbs = v;
            return true;
        }

        private static string CoordinateError(string flag, string value)
            => $"{flag}: '{value}' is not a coordinate (a number, or octuple-double limbs Hi|Lo|... up to 8).";

        /// <summary>#1615 — fill the view from <see cref="KfrPath"/> (run after
        /// <see cref="TryParse"/>, before any render). Explicit --x / --y / --zoom /
        /// --iter keep their values; the zoom converts for the output frame (KF spans
        /// the height with 4 / zoom, FF's Mandelbrot max(W, H) with 3.5 / zoom).
        /// #1649 — it also sets the fractal type, its parameters (under the --param given) or the User
        /// Equation, and the turn. No-op without --kfr.</summary>
        public static bool ResolveKfr(BatchOptions opts, out string? error)
        {
            error = null;
            if (opts.KfrPath == null) return true;
            string flag = BatchFlags.Kfr;
            string text;
            try { text = System.IO.File.ReadAllText(opts.KfrPath); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                { error = $"{flag}: can't read '{opts.KfrPath}': {ex.Message}"; return false; }
            if (!FracturingFog.ViewState.KfrLocation.TryParse(text, out var kfr, out string? why))
                { error = $"{flag} '{opts.KfrPath}': {why}"; return false; }
            var formula = kfr!.Formula;   // #1649
            if (opts.FractalType != FractalType.Mandelbrot && opts.FractalType != formula.Type)
                { error = $"{flag} '{opts.KfrPath}': its formula is {formula.Describe()}, not {BatchFlags.Fractal} {opts.FractalType}. Leave {BatchFlags.Fractal} out: the file sets it."; return false; }
            opts.FractalType = formula.Type;
            opts.EquationSource = formula.Equation;
            opts.Params.InsertRange(0, formula.Params());
            if (kfr.TurnDeg != 0 && opts.ViewTurn == null)
            {
                if (opts.Mode != BatchMode.Image)
                    { error = $"{flag} '{opts.KfrPath}': RotateAngle turns the view by {kfr.TurnDeg:0.###} degrees, and only a still image can be turned."; return false; }
                opts.ViewTurn = kfr.TurnDeg;
            }
            var (x, y) = kfr.Centre();
            // #1876 — the file's centre text too, so CliExactCentre reads its digits past OD
            // (the conjugate when ImagPointsUp, as Centre()).
            if (opts.CenterX == null && opts.CenterY == null && kfr.CentreExact() is { } kx)
                (opts.CenterXText, opts.CenterYText) = kx.ToStrings();
            if (opts.CenterX == null) { opts.CenterX = x[0]; opts.CenterXLimbs = x; }
            if (opts.CenterY == null) { opts.CenterY = y[0]; opts.CenterYLimbs = y; }
            if (opts.Zoom == null)
            {
                double zl = kfr.FfZoomLog10(opts.Width, opts.Height);
                opts.Zoom = kfr.FfZoom(opts.Width, opts.Height);
                opts.ZoomLog10 = FracturingFog.ViewState.ZoomLog.BeyondDouble(zl) ? zl : null;   // #1876
            }
            opts.Iterations ??= kfr.Iterations;
            if (kfr.TooDeep(opts.ZoomLog10 ?? Math.Log10(opts.Zoom.Value)) is { } deep)   // #1649
                { error = $"{flag} '{opts.KfrPath}': {deep}"; return false; }
            opts.KfrSummary = $"{formula.Describe()}{(kfr.TurnDeg != 0 ? $", turned {kfr.TurnDeg.ToString("0.###", CultureInfo.InvariantCulture)} degrees" : "")}";
            if (opts.Zoom > QualityPreset.Deepest.ZoomMax)   // #1860: none since #1861
                { error = $"{flag} '{opts.KfrPath}': zoom {opts.Zoom:G4} at {opts.Width}x{opts.Height} is past the deepest zoom ({QualityPreset.Deepest.ZoomMax:G3})."; return false; }
            return true;
        }

        /// <summary>#2230 — read the script of <see cref="FragImportPath"/> (run after
        /// <see cref="TryParse"/>, before any render) and check its preset. The script's camera is
        /// given for no pan and zoom 1, so those are the view unless --x / --y / --zoom say otherwise.
        /// <paramref name="report"/> says what the import does with each value. #2231 — without an
        /// equation of its own the run needs the script's, so one that cannot be translated is an error.
        /// No-op without --frag-import.</summary>
        public static bool ResolveFrag(BatchOptions opts, out FracturingFog.Models.FragImportReport? report, out string? error)
        {
            report = null;
            error = null;
            if (opts.FragImportPath == null)
            {
                if (opts.FragPresetName == null) return true;
                error = $"{BatchFlags.FragPreset} needs {BatchFlags.FragImport} FILE.";
                return false;
            }
            if (opts.FractalType != FractalType.UserBulb)
            {
                error = $"{BatchFlags.FragImport} sets up a User Bulb: add {BatchFlags.Fractal} UserBulb (got {BatchFlags.Fractal} {opts.FractalType}).";
                return false;
            }
            string where = $"{BatchFlags.FragImport} '{opts.FragImportPath}'";
            if (!FracturingFog.Models.FragmentariumFile.TryReadFile(opts.FragImportPath, out var file, out string? why)
                || !FracturingFog.Models.FragmentariumImport.TryApply(file!, opts.FragPresetName, new FractalParameters(), out report, out why, opts.TranslateFrag))
                { error = $"{where}: {why}"; return false; }
            if (report!.Refusal is { } refusal)
            {
                error = $"{where}: its distance function cannot be translated: {refusal} Give the equation with {BatchFlags.Equation} or {BatchFlags.EquationSource} to use the script's controls and preset only.";
                return false;
            }
            opts.FragFile = file;
            opts.CenterX ??= 0;
            opts.CenterY ??= 0;
            opts.Zoom ??= 1;
            return true;
        }

        private static double[] Pad8(double[] l)
        {
            var r = new double[8];
            Array.Copy(l, r, l.Length);
            return r;
        }

        private static bool Next(string[] a, ref int i, string flag, out string v, out string? err)
        {
            if (i + 1 >= a.Length) { v = ""; err = $"{flag} requires a value."; return false; }
            v = a[++i]; err = null; return true;
        }

        private static bool NextInt(string[] a, ref int i, string flag, out int v, out string? err)
        {
            if (!Next(a, ref i, flag, out string s, out err)) { v = 0; return false; }
            if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                { err = $"{flag} expected integer, got '{s}'."; return false; }
            return true;
        }

        private static bool NextDouble(string[] a, ref int i, string flag, out double v, out string? err)
        {
            if (!Next(a, ref i, flag, out string s, out err)) { v = 0; return false; }
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                { err = $"{flag} expected number, got '{s}'."; return false; }
            return true;
        }
    }
}
