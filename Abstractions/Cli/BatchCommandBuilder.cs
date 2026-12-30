// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Cli/BatchCommandBuilder.cs
// #361 / #362 (slices of #64) — CLI Command Builder.
//
// Turns a snapshot of the live 2D configuration into a copy/paste-ready
// `--batch` command line. This is the *reverse* of Batch/BatchOptions.TryParse;
// both sides now share the flag names + defaults in Batch/BatchFlags.cs, so the
// two cannot drift (#362). A parse-round-trip test in Server.Tests locks the
// pairing.
//
// #362 also adds FIDELITY GAP DETECTION: the live config carries fx that the
// 2D batch path has no flag for (relief, interior-alpha, stereo/SBS, domain
// warp, and unsaved themes with no name to reference). Emitting a command that
// silently drops them would produce a different image than the screen — worse
// than no command. BuildWithReport surfaces those gaps so the UI can warn.
//
// Fx that ARE carried by the theme (3D/PBR lighting via ColorThemeDef) are NOT
// treated as gaps here: --theme reproduces them. Per-fx flags for the remaining
// families are tracked in #363; as they land, the gap list shrinks.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FracturingFog.Batch;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Rendering.Lighting;

namespace FracturingFog.Cli
{
    /// <summary>
    /// Immutable snapshot of the live 2D configuration the command builder
    /// serialises. Populated by the UI from the active view-state; kept as a
    /// plain input so the builder stays pure and unit-testable without a shell.
    /// </summary>
    public sealed class BatchCommandSnapshot
    {
        public FractalType Fractal { get; init; } = FractalType.Mandelbrot;

        /// <summary>#1672 — the rendering FF_* switches the command sets in its
        /// environment prefix (<see cref="EnvPrefix"/>).</summary>
        public IReadOnlyList<EnvSetting> Environment { get; init; } = Array.Empty<EnvSetting>();

        /// <summary>#1672 — the rendering switches set in the live session (null: not
        /// known). One the prefix does not carry is a fidelity gap.</summary>
        public IReadOnlyList<EnvSetting>? LiveEnvironment { get; init; }

        /// <summary>#2018 — the environment recipe the live session was launched with
        /// (emitted as --env-recipe; the prefix still spells out its switches).</summary>
        public string? EnvRecipeName { get; init; }

        /// <summary>#2223 — the live view's turn in degrees (ViewTurn.Degrees: 0 when it
        /// does not apply); emitted as --view-turn.</summary>
        public double ViewTurnDeg { get; init; }

        // Live authoritative coordinates. Emitted verbatim (round-trippable) so
        // the command reproduces exactly what is on screen — even when a region
        // was loaded and then panned/zoomed away from its saved coordinates.
        public double CenterX { get; init; } = BatchDefaults.CenterX;
        public double CenterY { get; init; } = BatchDefaults.CenterY;
        public double Zoom { get; init; } = BatchDefaults.Zoom;

        /// <summary>#1233 — the live centre's lower octuple-double limbs (limbs
        /// 1..7, below <see cref="CenterX"/> / <see cref="CenterY"/>). When any is
        /// non-zero --x / --y are emitted in limb form <c>Hi|Lo|…</c>, so a deep
        /// view reproduces exactly; all-zero keeps the plain decimal.</summary>
        public IReadOnlyList<double> CenterXLimbs { get; init; } = Array.Empty<double>();
        public IReadOnlyList<double> CenterYLimbs { get; init; } = Array.Empty<double>();

        /// <summary>#1860 (epic #1428, C10) — the live view's exact centre (#1832: digits
        /// past OD's limbs) as plain decimal text (<c>CoordNotation.FormatExact</c>), or null
        /// when it has none. Emitted as --x / --y in place of the limbs.</summary>
        public string? CenterExactX { get; init; }
        public string? CenterExactY { get; init; }

        /// <summary>#1861 / #1860 — log10 of the live zoom (NaN: read <see cref="Zoom"/>);
        /// past double's range --zoom is written from it ("1.5E+500").</summary>
        public double ZoomLog10 { get; init; } = double.NaN;

        /// <summary>Effective iteration count in use for the current render.
        /// Emitted as <c>--iter</c> whenever &gt; 0 so the poster does not drift
        /// with the quality preset's iteration formula.</summary>
        public int Iterations { get; init; }

        public string ThemeName { get; init; } = BatchDefaults.ThemeName;
        public string QualityName { get; init; } = BatchDefaults.QualityName;
        /// <summary>#2027: the live view's anti-aliasing samples, or null for the tier's own.</summary>
        public int? AaSamples { get; init; }

        public int Width { get; init; } = BatchDefaults.Width;
        public int Height { get; init; } = BatchDefaults.Height;

        // Post-FX (parity with the interactive sliders). 0 = neutral / omit.
        public int Brightness { get; init; }
        public int Contrast { get; init; }
        public int HistogramEq { get; init; }
        public int Gamma { get; init; }   // #2290 — the live Gamma slider (--gamma)
        /// <summary>#523 — Warp runs in the live view: its phase now, in turns (<c>--warp</c>), and its
        /// speed in turns per second; null = Warp is off.</summary>
        public (double Turns, double Rate)? Warp { get; init; }

        /// <summary>Global interior alpha, 0..255 (#96). 255 = opaque (omit the
        /// flag); below 255 emits <c>--interior-alpha N</c>.</summary>
        public int InteriorAlpha { get; init; } = 255;
        /// <summary>#1283: the view's solid 2D background, or null for any other.</summary>
        public uint? FlattenColor { get; init; }
        /// <summary>#1546: the saved custom watermark on the view, by library name.</summary>
        public string? WatermarkName { get; init; }
        /// <summary>#1546: the view's watermark is a draft or the region's own, so it has no library name.</summary>
        public bool WatermarkUnsaved { get; init; }

        /// <summary>#1611 — the live view computes on the GPU (Ctrl+G). True (the
        /// default) omits the flag, since --batch defaults to <c>--gpu auto</c>;
        /// false emits <c>--gpu off</c>.</summary>
        public bool GpuCompute { get; init; } = true;

        /// <summary>#1787 — the Control Center's GPU deep zoom toggle, when the user set it
        /// this session (null = untouched). #1788: emitted as <c>--gpu-deep on|off</c>.</summary>
        public bool? GpuDeepZoomToggle { get; init; }

        /// <summary>Output-stage view transform / tonemap (roadmap S2, #389).
        /// None (default) omits the flag; anything else emits
        /// <c>--view-transform NAME</c>.</summary>
        public ViewTransform ViewTransform { get; init; } = ViewTransform.None;

        /// <summary>Exposure in stops before the view transform (roadmap S2,
        /// #389). 0 (default) omits the flag; otherwise emits <c>--exposure EV</c>.</summary>
        public double ViewExposureEv { get; init; }

        /// <summary>Fractal-specific parameters. Only the fields with a matching
        /// batch flag are read, and only for the matching fractal type.</summary>
        public FractalParameters? Parameters { get; init; }

        /// <summary>#1305 — the Control Center's fractal-QR settings when a payload
        /// is set (null = no QR). Emitted as the <c>--qr-*</c> flags.</summary>
        public QrCodeOptions? Qr { get; init; }
        /// <summary>#1554 — the live math overlay: its pinned point (null when off or
        /// not pinned), and whether it is on with only a hover point (a gap).</summary>
        public FracturingFog.ViewState.MathOverlaySpec? MathOverlay { get; init; }
        public bool MathOverlayHoverOnly { get; init; }
        /// <summary>#1734 / #1735 — the pinned 3D math overlay (null when off, not pinned or 2D);
        /// emitted as --math-overlay-3d.</summary>
        public FracturingFog.ViewState.MathOverlay3DSpec? MathOverlay3D { get; init; }

        /// <summary>#1411 — also write a QR tile mesh to this path (null = no mesh;
        /// the live seed leaves it null, the mesh is a Control Center button).</summary>
        public string? QrMeshPath { get; init; }
        /// <summary>#1718 — <c>--math-plane-3d-mesh</c> output path (null = no mesh).</summary>
        public string? MathPlane3DMeshPath { get; init; }
        /// <summary>#2285 — write the view's basin measures here (<c>--basin-stats</c>).</summary>
        public string? BasinStatsPath { get; init; }

        /// <summary>#2265 — the trust overlay, when the user asked for it on saved pictures (null = none).</summary>
        public FracturingFog.Render.TrustOverlaySettings? TrustOverlay { get; init; }
        /// <summary>#2265 — write the trust mask here (<c>--trust-mask</c>).</summary>
        public string? TrustMaskPath { get; init; }
        /// <summary>#2235 — <c>--run-report</c>: "on", "off" or a .json file (null = automatic).</summary>
        public string? RunReport { get; init; }
        /// <summary>#2235 — <c>--convergence-check</c>: launches, 0 = every one (null = off).</summary>
        public int? ConvergenceCheck { get; init; }

        /// <summary>The live per-family settings as region-snapshot
        /// <c>Key=Value</c> pairs (#997) — Julia constant, 3D camera, … — emitted
        /// as <c>--param</c>. Supplied by the host (the snapshot lives in Engine).</summary>
        public IReadOnlyList<KeyValuePair<string, string>> FamilyParams { get; init; } = Array.Empty<KeyValuePair<string, string>>();

        /// <summary>Executable name to lead the command with. The user runs from
        /// wherever the exe lives; a bare name keeps the string portable.</summary>
        public string ExecutableName { get; init; } = "FracturingFog";

        /// <summary>Placeholder token emitted for <c>--out</c>. The builder never
        /// invents a real path — the user substitutes one.</summary>
        public string OutputPlaceholder { get; init; } = "<OUTPUT.png>";

        // ── Fidelity-gap inputs (#362) ────────────────────────────────────────
        // Live fx state the 2D batch path cannot express. When set, the builder
        // records a gap; the command is still emitted (it reproduces everything
        // else) but the UI warns that these will not survive the round trip.

        /// <summary>2D relief / height-field shading is active
        /// (FractalParameters.Relief2DEnabled). Emits <c>--relief</c> + core
        /// knobs (#363).</summary>
        public bool ReliefEnabled { get; init; }

        /// <summary>Relief uses the oblique raymarch path (Relief2DRaymarch).
        /// Emits <c>--relief-raymarch</c>.</summary>
        public bool ReliefRaymarch { get; init; }

        // Relief core knobs. Defaults mirror FractalParameters; emitted only when
        // relief is on and the value deviates from its default.
        public double ReliefHeight { get; init; } = 1.0;

        /// <summary>#518 — filament detail-gain (1 = off), feature radius (0 = auto),
        /// height gamma (1 = off). Emitted only when non-default.</summary>
        public double ReliefDetailGain { get; init; } = 1.0;
        public int    ReliefDetailRadius { get; init; }
        public double ReliefHeightGamma { get; init; } = 1.0;
        public double ReliefStrength { get; init; } = 1.0;
        public double ReliefLightAzimuth { get; init; } = 135.0;
        public double ReliefLightElevation { get; init; } = 30.0;
        public double ReliefShadow { get; init; } = 0.6;

        /// <summary>Emboss absolute-height mode (Relief2DAbsolute).</summary>
        public bool ReliefAbsolute { get; init; }

        // Relief raymarch camera. Emitted only when relief + raymarch are on and
        // the value deviates from its default. Defaults mirror FractalParameters.
        public double ReliefCameraAzimuth { get; init; } = 0.0;
        public double ReliefCameraElevation { get; init; } = 45.0;
        public double ReliefCameraFov { get; init; } = 50.0;
        public double ReliefCameraZoom { get; init; } = 1.0;
        public bool ReliefCameraOrtho { get; init; }
        /// <summary>#2187 — orbit centre (x across, y height, z depth); emitted when not 0,0,0.</summary>
        public (double X, double Y, double Z) ReliefCameraTarget { get; init; }
        /// <summary>#2187 — roll in radians (FractalParameters.Relief2DCameraRoll); emitted in degrees.</summary>
        public double ReliefCameraRoll { get; init; }

        /// <summary>#520 — far-detail factor (1 = off). Emitted when &lt; 1.</summary>
        public double ReliefFarDetail { get; init; } = 1.0;

        /// <summary>#1026 — raymarch height normalisation. Mode emitted when not
        /// Peak; the fixed reference (&gt; 0) and baseline (≥ 0) only in Fixed mode
        /// (unset = measured per frame, omitted).</summary>
        public ReliefHeightMode ReliefHeightMode { get; init; } = ReliefHeightMode.Peak;
        public double ReliefHeightRef { get; init; }
        public double ReliefHeightBaseline { get; init; } = -1.0;

        /// <summary>#1027 — tolerance anchor; emitted when Uniform.</summary>
        public ReliefDetailAnchor ReliefDetailAnchor { get; init; } = ReliefDetailAnchor.Camera;

        /// <summary>#1027 follow-up — real-surface trace; emitted when on.</summary>
        public bool ReliefTrueHeight { get; init; }

        /// <summary>#1035 — terrain smoothing (Real height); emitted when on and non-default.</summary>
        public double ReliefTerrainSmoothing { get; init; } = 0.02;

        /// <summary>#1028 — canonical field (Real height); emitted when turned off.</summary>
        public bool ReliefCanonicalField { get; init; } = true;

        /// <summary>#1620 — GPU relief raymarch (Ctrl+Shift+G); off emits --relief-cpu.</summary>
        public bool ReliefGpu { get; init; } = true;

        /// <summary>#1029 — height source (emitted when not Smooth), its blend weight
        /// (Blend) and distance falloff (Distance), each only when non-default.</summary>
        public ReliefHeightSource ReliefHeightSource { get; init; } = ReliefHeightSource.Smooth;
        public double ReliefHeightBlend { get; init; } = 0.5;
        public double ReliefDistanceFalloff { get; init; } = 0.02;
        public double ReliefTerraceRamp { get; init; } = 1.0;   // #1489
        // #2282 — the Physical height source; range null = automatic limits.
        public PhysicalHeightField ReliefPhysicalField { get; init; } = PhysicalHeightField.Potential;
        public (double Min, double Max)? ReliefPhysicalRange { get; init; }
        public bool ReliefPhysicalInvert { get; init; }
        public HeightCurve2D ReliefHeightCurve { get; init; } = HeightCurve2D.Log;   // #2282 (had no flag)

        // Depth of field on the relief raymarch camera (roadmap S3, #389).
        // Aperture 0 = pinhole (omit both flags). Emitted only on the raymarch path.
        public double ReliefDofAperture { get; init; }
        public double ReliefDofFocus { get; init; }

        // Refractive glass on the relief raymarch shade (roadmap S5, #406). Emitted
        // only when Transmission > 0 (opaque = omit all). Ior / AbsorptionDistance /
        // AbsorptionColor emit only when they differ from the LightingFxData defaults.
        // Vector motion blur (roadmap S1, #398). Emitted only on the raymarch path
        // when strength > 0; samples emit only when non-default (8).
        public double ReliefMotionBlur { get; init; }
        public int ReliefMotionBlurSamples { get; init; } = 8;

        public double Transmission { get; init; }
        public double Ior { get; init; } = 1.5;
        public double AbsorptionDistance { get; init; } = 1.0;
        public uint AbsorptionColor { get; init; } = 0xFFFFFFFFu;
        public bool GlassInternalMarch { get; init; }
        public int GlassInternalBounces { get; init; } = 1;

        /// <summary>Froxel volumetrics on the relief raymarch (roadmap S6, #408).
        /// Emitted as <c>--relief-froxel</c> on the raymarch path.</summary>
        public bool ReliefFroxel { get; init; }

        /// <summary>Froxel resolution (roadmap S6, #408). Balanced (default) is omitted;
        /// otherwise emits <c>--relief-froxel-quality Q</c> (which itself implies froxel).</summary>
        public FracturingFog.Models.FroxelQuality ReliefFroxelQuality { get; init; } = FracturingFog.Models.FroxelQuality.Balanced;

        /// <summary>Per-light fog contribution bitmask (roadmap S6, #408). 7 (all
        /// lights fog) = default → omitted; otherwise emits <c>--fog-light-mask N</c>.</summary>
        public int FogLightMask { get; init; } = 0x7;

        // Curated volumetric knobs (#373). Each emits only when it deviates from
        // the LightingFxData default, so a scene with no fog produces no flags.
        public double FogDensity { get; init; }
        public double FogHeightFalloff { get; init; }
        public int VolumeSteps { get; init; }
        public double VolumeAnisotropy { get; init; }
        public uint FogColor { get; init; } = 0xFFFFFFFFu;
        /// <summary>#1061 — background fog + its depth.</summary>
        public bool FogBackground { get; init; }
        /// <summary>#1068 — 3D froxel volumetrics + grid quality.</summary>
        public bool Froxel3D { get; init; }
        public FracturingFog.Models.FroxelQuality Froxel3DQuality { get; init; } = FracturingFog.Models.FroxelQuality.Balanced;
        public int Froxel3DShadowSteps { get; init; }
        /// <summary>#1338 — Intel Open Image Denoise on the finished 3D / relief frame.</summary>
        public bool Oidn { get; init; }
        public FracturingFog.Models.OidnQuality OidnQuality { get; init; }   // #1470
        public double FogBackgroundDistance { get; init; } = FracturingFog.Rendering.Lighting.LightingFxData.DefaultFogBackgroundDistance;
        public double VolumePaletteStrength { get; init; }

        // Guided À-Trous denoise (S4, #389). Emitted only on the raymarch path,
        // iterations > 0. Sigmas default to the operator defaults.
        public int ReliefDenoiseIterations { get; init; }
        public double ReliefDenoiseColorSigma { get; init; } = 0.10;
        public double ReliefDenoiseNormalSigma { get; init; } = 0.30;
        public double ReliefDenoiseDepthSigma { get; init; } = 0.20;
        public bool ReliefDenoiseAdaptiveSupersample { get; init; }
        public bool ReliefDenoiseSimd { get; init; }   // #1285

        // Relief isolate masking. Emitted when relief + isolate are on.
        public bool ReliefIsolate { get; init; }
        public bool ReliefIsolateByDetail { get; init; } = true;
        public double ReliefIsolateThreshold { get; init; } = 0.6;
        public bool ReliefIsolateByColor { get; init; }
        public string ReliefIsolateColors { get; init; } = "";
        public double ReliefIsolateTolerance { get; init; } = 0.12;

        /// <summary>Domain-warp post-fx is on (DomainWarpEnabled). Emitted as
        /// <c>--domain-warp</c> (#363).</summary>
        public bool DomainWarpActive { get; init; }

        /// <summary>Domain-warp strength; emitted when domain warp is on and the
        /// value is non-zero.</summary>
        public double DomainWarpStrength { get; init; }

        /// <summary>Domain-warp frequency; emitted when domain warp is on and the
        /// value differs from the default (1.0).</summary>
        public double DomainWarpFrequency { get; init; } = 1.0;

        /// <summary>#998 — the saved Lighting &amp; FX preset the live lighting
        /// equals exactly, if any (host-matched). Emitted as
        /// <c>--lighting-preset</c>, which also carries the settings no individual
        /// flag can (AO, shadows, sky, lens, …).</summary>
        public string? LightingPresetName { get; init; }

        /// <summary>#1249 — user-code types: the saved equation that reproduces
        /// the live one exactly (source and settings; host-matched), emitted as
        /// <c>--equation</c>. Otherwise <see cref="EquationSource"/> is emitted
        /// inline.</summary>
        public string? EquationName { get; init; }

        /// <summary>#1249 — the live equation source of a user-code type.</summary>
        public string? EquationSource { get; init; }

        /// <summary>#2494 — the equation is one picture of an Equation Morph, at this t. The morph itself is a gap (#2495).</summary>
        public double? MorphT { get; init; }

        /// <summary>#998 — the animation playing in the live view, if any. A still
        /// command captures one moment of it; reported so the user can pick it
        /// under --animation for a video.</summary>
        public string? LiveAnimationName { get; init; }

        /// <summary>#1432 — parameters the live view is driving from audio
        /// (enabled audio→param bindings). No batch flag reproduces them yet, so
        /// they are reported as a fidelity gap.</summary>
        public IReadOnlyList<string>? AudioDrivenParams { get; init; }

        /// <summary>#1432 — the live audio→param bindings themselves (enabled and
        /// driving), emitted as <c>--audio-bind</c> so a video with <c>--audio FILE</c>
        /// reproduces the drive.</summary>
        public IReadOnlyList<FracturingFog.Audio.AudioParamBinding>? AudioBindings { get; init; }

        /// <summary>The active theme is a custom/edited palette with no saved
        /// name to reference. The command cannot emit <c>--theme</c> for it, so
        /// the poster falls back to the batch default (HSV).</summary>
        public bool ThemeIsUnsaved { get; init; }

        /// <summary>#1684 — the active theme is a ColorGen theme loaded this session
        /// (Compile &amp; Load) that is not saved as loaded. Batch loads only the saved
        /// ColorGen library, so it would render the saved version or fall back to HSV:
        /// reported as a fidelity gap.</summary>
        public bool ThemeColorGenUnsaved { get; init; }
    }

    /// <summary>Result of <see cref="BatchCommandBuilder.BuildWithReport"/>:
    /// the command string plus any fidelity gaps the caller should surface.</summary>
    public sealed class CommandBuildReport
    {
        public string Command { get; }
        public IReadOnlyList<string> Gaps { get; }
        public bool HasGaps => Gaps.Count > 0;

        /// <summary>The argument tokens after <c>--batch</c>, unquoted — exactly
        /// what <c>BatchOptions.TryParse</c> receives (#994).</summary>
        public IReadOnlyList<string> Args { get; }

        /// <summary>#1672 — the switches for the environment prefix.</summary>
        public IReadOnlyList<EnvSetting> Environment { get; }

        public CommandBuildReport(string command, IReadOnlyList<string> args, IReadOnlyList<string> gaps,
            IReadOnlyList<EnvSetting>? environment = null)
        {
            Command = command;
            Args = args;
            Gaps = gaps;
            Environment = environment ?? Array.Empty<EnvSetting>();
        }
    }

    public static class BatchCommandBuilder
    {
        /// <summary>Serialise <paramref name="snap"/> to a single-line
        /// <c>--batch</c> command string (no gap report).</summary>
        public static string Build(BatchCommandSnapshot snap) => BuildWithReport(snap).Command;

        /// <summary>Serialise <paramref name="snap"/> and collect any fidelity
        /// gaps (live fx the 2D batch path cannot reproduce).</summary>
        public static CommandBuildReport BuildWithReport(BatchCommandSnapshot snap)
        {
            if (snap == null) throw new ArgumentNullException(nameof(snap));

            // Raw (unquoted) argument tokens after "--batch"; quoted for the shell
            // only when joined into the command string below (#994 — the Command
            // panel loads these tokens directly).
            var parts = new List<string>(24);

            // Fractal type — always explicit so the command is self-describing.
            parts.Add(BatchFlags.Fractal);
            parts.Add(snap.Fractal.ToString());

            // #1249 — the equation of a user-code type: by saved name when that
            // reproduces it exactly, else inline (UserCodeSource.Encode: one line).
            if (UserCodeSource.IsUserCode(snap.Fractal))
            {
                if (!string.IsNullOrWhiteSpace(snap.EquationName))
                {
                    parts.Add(BatchFlags.Equation);
                    parts.Add(snap.EquationName!);
                }
                else if (!string.IsNullOrWhiteSpace(snap.EquationSource))
                {
                    parts.Add(BatchFlags.EquationSource);
                    parts.Add(UserCodeSource.Encode(snap.EquationSource!.Trim()));
                }
            }

            // Live coordinates + iterations — always emitted for exact fidelity.
            // #1860 — an exact centre as its decimal digits, a zoom past double from its log.
            bool exact = snap.CenterExactX != null && snap.CenterExactY != null;
            parts.Add(BatchFlags.X);    parts.Add(exact ? snap.CenterExactX! : Coordinate(snap.CenterX, snap.CenterXLimbs));
            parts.Add(BatchFlags.Y);    parts.Add(exact ? snap.CenterExactY! : Coordinate(snap.CenterY, snap.CenterYLimbs));
            parts.Add(BatchFlags.Zoom); parts.Add(ZoomText(snap.Zoom, snap.ZoomLog10));
            if (snap.Iterations > 0)
            {
                parts.Add(BatchFlags.Iter);
                parts.Add(snap.Iterations.ToString(CultureInfo.InvariantCulture));
            }

            // Theme — emit unless it is the batch default (HSV) or unsaved (no
            // name to reference). An unsaved theme is recorded as a gap below.
            if (!snap.ThemeIsUnsaved &&
                !string.IsNullOrWhiteSpace(snap.ThemeName) &&
                !string.Equals(snap.ThemeName, BatchDefaults.ThemeName, StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(BatchFlags.Theme);
                parts.Add(snap.ThemeName);
            }

            // Quality — emit unless the batch default (Standard).
            if (!string.IsNullOrWhiteSpace(snap.QualityName) &&
                !string.Equals(snap.QualityName, BatchDefaults.QualityName, StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(BatchFlags.Quality);
                parts.Add(snap.QualityName);
            }

            if (snap.AaSamples is int aa) { parts.Add(BatchFlags.AaSamples); parts.Add(aa.ToString(CultureInfo.InvariantCulture)); }   // #2027

            // Output size — always explicit (deterministic poster dimensions).
            parts.Add(BatchFlags.Width);  parts.Add(snap.Width.ToString(CultureInfo.InvariantCulture));
            parts.Add(BatchFlags.Height); parts.Add(snap.Height.ToString(CultureInfo.InvariantCulture));

            // Post-FX — only when non-neutral.
            if (snap.Brightness != 0)  { parts.Add(BatchFlags.Brightness); parts.Add(snap.Brightness.ToString(CultureInfo.InvariantCulture)); }
            if (snap.Contrast != 0)    { parts.Add(BatchFlags.Contrast);   parts.Add(snap.Contrast.ToString(CultureInfo.InvariantCulture)); }
            if (snap.Gamma != 0)       { parts.Add(BatchFlags.Gamma);      parts.Add(snap.Gamma.ToString(CultureInfo.InvariantCulture)); }   // #2290
            if (snap.Warp is { } warp && Math.Round(warp.Turns, 3) != 0) { parts.Add(BatchFlags.Warp); parts.Add(Num(Math.Round(warp.Turns, 3))); }   // #523
            if (snap.HistogramEq != 0) { parts.Add(BatchFlags.Adaptive);   parts.Add(snap.HistogramEq.ToString(CultureInfo.InvariantCulture)); }
            if (snap.InteriorAlpha < 255) { parts.Add(BatchFlags.InteriorAlpha); parts.Add(snap.InteriorAlpha.ToString(CultureInfo.InvariantCulture)); }
            if (snap.FlattenColor is { } flat) { parts.Add(BatchFlags.Flatten); parts.Add(HexColor(0xFF000000u | flat)); }   // #1283
            if (!string.IsNullOrWhiteSpace(snap.WatermarkName)) { parts.Add(BatchFlags.WatermarkName); parts.Add(snap.WatermarkName); }   // #1546
            if (!snap.GpuCompute) { parts.Add(BatchFlags.Gpu); parts.Add("off"); }   // #1611
        // #1788 — the GPU deep zoom toggle, when set. With GPU compute off the live view has
        // no kernel, so its deep frames are on the CPU as --gpu off's are: nothing to emit.
        if (snap.GpuDeepZoomToggle is { } deep && snap.GpuCompute)
        { parts.Add(BatchFlags.GpuDeep); parts.Add(deep ? "on" : "off"); }

            // View transform / tonemap (S2, #389) — only when non-identity.
            if (snap.ViewTransform != ViewTransform.None)
            {
                parts.Add(BatchFlags.ViewTransform);
                parts.Add(ViewTransformFlagValue(snap.ViewTransform));
            }
            if (snap.ViewExposureEv != 0.0)
            {
                parts.Add(BatchFlags.Exposure);
                parts.Add(snap.ViewExposureEv.ToString("0.###", CultureInfo.InvariantCulture));
            }

            // #1554 — the pinned math overlay.
            if (snap.MathOverlay is { } mo)
            {
                parts.Add(BatchFlags.MathOverlay);
                parts.Add(mo.ToFlagValue());
            }
            // #1735 — the pinned 3D math overlay.
            else if (snap.MathOverlay3D is { } m3)
            {
                parts.Add(BatchFlags.MathOverlay3D);
                parts.Add(m3.ToFlagValue());
            }

            // Fractal QR code (#1305) — payload plus the knobs that deviate from
            // their defaults.
            AppendQr(parts, snap.Qr, snap.QrMeshPath);

            // #2285 — the basin measures.
            if (!string.IsNullOrEmpty(snap.BasinStatsPath))
            {
                parts.Add(BatchFlags.BasinStats);
                parts.Add(snap.BasinStatsPath);
            }

            // #2265 — the trust overlay and its mask.
            bool trustOn = snap.TrustOverlay is { On: true };
            if (trustOn || !string.IsNullOrEmpty(snap.TrustMaskPath))
            {
                var trust = snap.TrustOverlay ?? new FracturingFog.Render.TrustOverlaySettings();
                if (trustOn) { parts.Add(BatchFlags.TrustOverlay); parts.Add(trust.Style.ToString().ToLowerInvariant()); }
                if (trust.Doubts != FracturingFog.Render.TrustDoubt.All)
                { parts.Add(BatchFlags.TrustDoubts); parts.Add(FracturingFog.Render.TrustOverlaySettings.FormatDoubts(trust.Doubts)); }
                if (trust.DriftLimit > 0)
                { parts.Add(BatchFlags.TrustDrift); parts.Add(trust.DriftLimit.ToString("R", CultureInfo.InvariantCulture)); }
                if (trustOn && trust.Rgb != FracturingFog.Render.TrustOverlaySettings.DefaultRgb)
                { parts.Add(BatchFlags.TrustColor); parts.Add(FracturingFog.Render.TrustOverlaySettings.FormatColour(trust.Rgb)); }
                if (!string.IsNullOrEmpty(snap.TrustMaskPath)) { parts.Add(BatchFlags.TrustMask); parts.Add(snap.TrustMaskPath); }
            }

            // #2235 — the run report and the convergence check.
            if (!string.IsNullOrEmpty(snap.RunReport)) { parts.Add(BatchFlags.RunReport); parts.Add(snap.RunReport); }
            if (snap.ConvergenceCheck is { } check) { parts.Add(BatchFlags.ConvergenceCheck); parts.Add(check <= 0 ? "full" : check.ToString(CultureInfo.InvariantCulture)); }

            // #1718 — the Math Plane 3D mesh export.
            if (!string.IsNullOrEmpty(snap.MathPlane3DMeshPath))
            {
                parts.Add(BatchFlags.MathPlane3DMesh);
                parts.Add(snap.MathPlane3DMeshPath);
            }

            // Domain-warp post-fx (any fractal). Emit the toggle, plus knobs when
            // they deviate from their defaults.
            if (snap.DomainWarpActive)
            {
                parts.Add(BatchFlags.DomainWarp);
                if (snap.DomainWarpStrength != 0.0)
                { parts.Add(BatchFlags.DomainWarpStrength); parts.Add(Num(snap.DomainWarpStrength)); }
                if (snap.DomainWarpFrequency != 1.0)
                { parts.Add(BatchFlags.DomainWarpFrequency); parts.Add(Num(snap.DomainWarpFrequency)); }
            }

            // 2D relief (any fractal the poster renders relief for). Master flag
            // plus core knobs when they deviate from their defaults.
            if (snap.ReliefEnabled)
            {
                parts.Add(BatchFlags.Relief);
                if (snap.ReliefRaymarch) parts.Add(BatchFlags.ReliefRaymarch);
                if (snap.ReliefAbsolute) parts.Add(BatchFlags.ReliefAbsolute);
                if (snap.ReliefHeight != 1.0)          { parts.Add(BatchFlags.ReliefHeight);         parts.Add(Num(snap.ReliefHeight)); }
                if (snap.ReliefDetailGain != 1.0)      { parts.Add(BatchFlags.ReliefDetailGain);     parts.Add(Num(snap.ReliefDetailGain)); }
                if (snap.ReliefDetailRadius != 0)      { parts.Add(BatchFlags.ReliefDetailRadius);   parts.Add(snap.ReliefDetailRadius.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
                if (snap.ReliefHeightGamma != 1.0)     { parts.Add(BatchFlags.ReliefHeightGamma);    parts.Add(Num(snap.ReliefHeightGamma)); }
                if (snap.ReliefHeightSource != ReliefHeightSource.Smooth)
                {
                    parts.Add(BatchFlags.ReliefHeightSource);
                    parts.Add(snap.ReliefHeightSource.ToString().ToLowerInvariant());
                    if (snap.ReliefHeightSource == ReliefHeightSource.Blend && snap.ReliefHeightBlend != 0.5)
                    { parts.Add(BatchFlags.ReliefHeightBlend); parts.Add(Num(snap.ReliefHeightBlend)); }
                    if (snap.ReliefHeightSource is ReliefHeightSource.Distance or ReliefHeightSource.PrimeTerrace
                        && snap.ReliefDistanceFalloff != 0.02)
                    { parts.Add(BatchFlags.ReliefDistanceFalloff); parts.Add(Num(snap.ReliefDistanceFalloff)); }
                    if (snap.ReliefHeightSource == ReliefHeightSource.PrimeTerrace && snap.ReliefTerraceRamp != 1.0)   // #1489
                    { parts.Add(BatchFlags.ReliefTerraceRamp); parts.Add(Num(snap.ReliefTerraceRamp)); }
                    if (snap.ReliefHeightSource == ReliefHeightSource.Physical)   // #2282
                    {
                        if (snap.ReliefPhysicalField != PhysicalHeightField.Potential)
                        { parts.Add(BatchFlags.ReliefPhysicalField); parts.Add(snap.ReliefPhysicalField.ToString().ToLowerInvariant()); }
                        if (snap.ReliefPhysicalRange is { } range && range.Min != range.Max)
                        {
                            parts.Add(BatchFlags.ReliefPhysicalRange);
                            parts.Add(Num(Math.Min(range.Min, range.Max)) + "," + Num(Math.Max(range.Min, range.Max)));
                        }
                        if (snap.ReliefPhysicalInvert) parts.Add(BatchFlags.ReliefPhysicalInvert);
                    }
                }
                if (snap.ReliefHeightCurve != HeightCurve2D.Log)
                { parts.Add(BatchFlags.ReliefHeightCurve); parts.Add(snap.ReliefHeightCurve.ToString().ToLowerInvariant()); }
                if (snap.ReliefStrength != 1.0)        { parts.Add(BatchFlags.ReliefStrength);       parts.Add(Num(snap.ReliefStrength)); }
                if (snap.ReliefLightAzimuth != 135.0)  { parts.Add(BatchFlags.ReliefLightAzimuth);   parts.Add(Num(snap.ReliefLightAzimuth)); }
                if (snap.ReliefLightElevation != 30.0) { parts.Add(BatchFlags.ReliefLightElevation); parts.Add(Num(snap.ReliefLightElevation)); }
                if (snap.ReliefShadow != 0.6)          { parts.Add(BatchFlags.ReliefShadow);         parts.Add(Num(snap.ReliefShadow)); }

                // Raymarch camera framing — only relevant on the raymarch path.
                if (snap.ReliefRaymarch)
                {
                    if (snap.ReliefCameraOrtho) parts.Add(BatchFlags.ReliefCameraOrtho);
                    // #1620 — --gpu off already traces on the CPU.
                    if (!snap.ReliefGpu && snap.GpuCompute) parts.Add(BatchFlags.ReliefCpu);
                    if (snap.ReliefFarDetail != 1.0) { parts.Add(BatchFlags.ReliefFarDetail); parts.Add(Num(snap.ReliefFarDetail)); }
                    if (snap.ReliefTrueHeight)
                    {
                        parts.Add(BatchFlags.ReliefTrueHeight);
                        if (snap.ReliefTerrainSmoothing != 0.02) { parts.Add(BatchFlags.ReliefTerrainSmoothing); parts.Add(Num(snap.ReliefTerrainSmoothing)); }
                        if (!snap.ReliefCanonicalField) parts.Add(BatchFlags.ReliefNoCanonicalField);
                    }
                    if (snap.ReliefDetailAnchor == ReliefDetailAnchor.Uniform) { parts.Add(BatchFlags.ReliefDetailAnchor); parts.Add("uniform"); }
                    if (snap.ReliefHeightMode != ReliefHeightMode.Peak)
                    {
                        parts.Add(BatchFlags.ReliefHeightMode);
                        parts.Add(snap.ReliefHeightMode == ReliefHeightMode.Robust ? "robust" : "fixed");
                        if (snap.ReliefHeightMode == ReliefHeightMode.Fixed)
                        {
                            if (snap.ReliefHeightRef > 0.0)       { parts.Add(BatchFlags.ReliefHeightRef);      parts.Add(Num(snap.ReliefHeightRef)); }
                            if (snap.ReliefHeightBaseline >= 0.0) { parts.Add(BatchFlags.ReliefHeightBaseline); parts.Add(Num(snap.ReliefHeightBaseline)); }
                        }
                    }
                    if (snap.ReliefCameraAzimuth != 0.0)    { parts.Add(BatchFlags.ReliefCameraAzimuth);   parts.Add(Num(snap.ReliefCameraAzimuth)); }
                    if (snap.ReliefCameraElevation != 45.0) { parts.Add(BatchFlags.ReliefCameraElevation); parts.Add(Num(snap.ReliefCameraElevation)); }
                    if (snap.ReliefCameraFov != 50.0)       { parts.Add(BatchFlags.ReliefCameraFov);       parts.Add(Num(snap.ReliefCameraFov)); }
                    if (snap.ReliefCameraZoom != 1.0)       { parts.Add(BatchFlags.ReliefCameraZoom);      parts.Add(Num(snap.ReliefCameraZoom)); }
                    if (snap.ReliefCameraTarget != default)   // #2187
                    {
                        parts.Add(BatchFlags.ReliefCameraTarget);
                        parts.Add(Num(snap.ReliefCameraTarget.X) + "," + Num(snap.ReliefCameraTarget.Y) + "," + Num(snap.ReliefCameraTarget.Z));
                    }
                    if (snap.ReliefCameraRoll != 0.0)       { parts.Add(BatchFlags.ReliefCameraRoll);      parts.Add(Num(snap.ReliefCameraRoll * 180.0 / System.Math.PI)); }

                    // Depth of field (S3, #389) — emit only when the lens is open.
                    if (snap.ReliefDofAperture > 0.0)
                    {
                        parts.Add(BatchFlags.DofAperture); parts.Add(Num(snap.ReliefDofAperture));
                        if (snap.ReliefDofFocus > 0.0) { parts.Add(BatchFlags.DofFocus); parts.Add(Num(snap.ReliefDofFocus)); }
                    }

                    // Vector motion blur (S1, #398) — emit only when the effect is on.
                    if (snap.ReliefMotionBlur > 0.0)
                    {
                        parts.Add(BatchFlags.ReliefMotionBlur); parts.Add(Num(snap.ReliefMotionBlur));
                        if (snap.ReliefMotionBlurSamples != 8)
                        {
                            parts.Add(BatchFlags.ReliefMotionBlurSamples);
                            parts.Add(snap.ReliefMotionBlurSamples.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        }
                    }

                    // Refractive glass (S5, #406) — emit only when transmissive.
                    // --transmission carries the value (implies raymarch on replay);
                    // ior / absorption emit only when they differ from the defaults.
                    if (snap.Transmission > 0.0)
                    {
                        parts.Add(BatchFlags.Transmission); parts.Add(Num(snap.Transmission));
                        if (snap.Ior != 1.5)                { parts.Add(BatchFlags.Ior); parts.Add(Num(snap.Ior)); }
                        if (snap.AbsorptionDistance != 1.0) { parts.Add(BatchFlags.AbsorptionDist); parts.Add(Num(snap.AbsorptionDistance)); }
                        if (snap.AbsorptionColor != 0xFFFFFFFFu) { parts.Add(BatchFlags.AbsorptionColor); parts.Add(HexColor(snap.AbsorptionColor)); }
                        if (snap.GlassInternalMarch)        parts.Add(BatchFlags.GlassInternalMarch);
                        // Internal-reflection bounces emit only when set past the
                        // default 1 (and only meaningful with the internal march on).
                        if (snap.GlassInternalMarch && snap.GlassInternalBounces > 1)
                        { parts.Add(BatchFlags.GlassInternalBounces); parts.Add(snap.GlassInternalBounces.ToString(CultureInfo.InvariantCulture)); }
                    }

                    // Froxel volumetrics (S6, #408). A non-Balanced quality flag implies
                    // froxel, so emit the bare --relief-froxel only at Balanced.
                    if (snap.ReliefFroxel)
                    {
                        if (snap.ReliefFroxelQuality != FracturingFog.Models.FroxelQuality.Balanced)
                        {
                            parts.Add(BatchFlags.ReliefFroxelQuality);
                            parts.Add(snap.ReliefFroxelQuality.ToString());
                        }
                        else
                        {
                            parts.Add(BatchFlags.ReliefFroxel);
                        }
                    }

                    // Guided À-Trous denoise (S4, #389) — emit only when on. The
                    // sigmas ride along only when the pass runs and they differ
                    // from the pure operator's defaults (0.10 / 0.30 / 0.20).
                    if (snap.ReliefDenoiseIterations > 0)
                    {
                        parts.Add(BatchFlags.Denoise); parts.Add(snap.ReliefDenoiseIterations.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        if (snap.ReliefDenoiseColorSigma != 0.10)  { parts.Add(BatchFlags.DenoiseColorSigma);  parts.Add(Num(snap.ReliefDenoiseColorSigma)); }
                        if (snap.ReliefDenoiseNormalSigma != 0.30) { parts.Add(BatchFlags.DenoiseNormalSigma); parts.Add(Num(snap.ReliefDenoiseNormalSigma)); }
                        if (snap.ReliefDenoiseDepthSigma != 0.20)  { parts.Add(BatchFlags.DenoiseDepthSigma);  parts.Add(Num(snap.ReliefDenoiseDepthSigma)); }
                        if (snap.ReliefDenoiseAdaptiveSupersample)  parts.Add(BatchFlags.DenoiseAdaptiveSs);   // S4 (#402)
                        if (snap.ReliefDenoiseSimd)                 parts.Add(BatchFlags.DenoiseSimd);         // #1285
                    }
                }

                // Isolate masking.
                if (snap.ReliefIsolate)
                {
                    parts.Add(BatchFlags.ReliefIsolate);
                    if (!snap.ReliefIsolateByDetail) parts.Add(BatchFlags.ReliefIsolateNoDetail);
                    if (snap.ReliefIsolateThreshold != 0.6) { parts.Add(BatchFlags.ReliefIsolateThreshold); parts.Add(Num(snap.ReliefIsolateThreshold)); }
                    if (snap.ReliefIsolateByColor) parts.Add(BatchFlags.ReliefIsolateByColor);
                    if (!string.IsNullOrEmpty(snap.ReliefIsolateColors)) { parts.Add(BatchFlags.ReliefIsolateColors); parts.Add(snap.ReliefIsolateColors); }
                    if (snap.ReliefIsolateTolerance != 0.12) { parts.Add(BatchFlags.ReliefIsolateTolerance); parts.Add(Num(snap.ReliefIsolateTolerance)); }
                }
            }

            // A matching saved Lighting & FX preset (#998) — before the individual
            // lighting flags, which the batch applies on top of it.
            if (!string.IsNullOrWhiteSpace(snap.LightingPresetName))
            {
                parts.Add(BatchFlags.LightingPreset);
                parts.Add(snap.LightingPresetName!);
            }

            // #2018 — the launch's environment recipe, so the log names the route.
            if (!string.IsNullOrWhiteSpace(snap.EnvRecipeName))
            {
                parts.Add(BatchFlags.EnvRecipe);
                parts.Add(snap.EnvRecipeName!);
            }

            // #2223 — the live view's turn: a still renders the turned frame.
            if (FracturingFog.ViewState.ViewTurn.IsTurned(snap.ViewTurnDeg))
            {
                parts.Add(BatchFlags.ViewTurn);
                parts.Add(Num(FracturingFog.ViewState.ViewTurn.Fold(snap.ViewTurnDeg)));
            }

            // Per-light fog contribution mask (roadmap S6, #408) — only when it
            // deviates from the all-lights-fog default (7).
            if (snap.FogLightMask != 0x7)
            {
                parts.Add(BatchFlags.FogLightMask);
                parts.Add(snap.FogLightMask.ToString(CultureInfo.InvariantCulture));
            }

            // Curated volumetric knobs (#373) — each only when it deviates from the
            // LightingFxData default (a scene with no fog emits nothing).
            if (snap.FogDensity != 0.0)            { parts.Add(BatchFlags.FogDensity);            parts.Add(Num(snap.FogDensity)); }
            if (snap.FogHeightFalloff != 0.0)      { parts.Add(BatchFlags.FogHeightFalloff);      parts.Add(Num(snap.FogHeightFalloff)); }
            if (snap.VolumeSteps != 0)             { parts.Add(BatchFlags.VolumeSteps);           parts.Add(snap.VolumeSteps.ToString(CultureInfo.InvariantCulture)); }
            if (snap.VolumeAnisotropy != 0.0)      { parts.Add(BatchFlags.VolumeAnisotropy);      parts.Add(Num(snap.VolumeAnisotropy)); }
            if (snap.FogColor != 0xFFFFFFFFu)      { parts.Add(BatchFlags.FogColor);              parts.Add(HexColor(snap.FogColor)); }
            if (snap.Froxel3D)
            {
                // A non-Balanced quality implies the switch, so emit the bare flag only at Balanced.
                if (snap.Froxel3DQuality != FracturingFog.Models.FroxelQuality.Balanced)
                { parts.Add(BatchFlags.Froxel3DQuality); parts.Add(snap.Froxel3DQuality.ToString()); }
                else parts.Add(BatchFlags.Froxel3D);
                if (snap.Froxel3DShadowSteps > 0)
                { parts.Add(BatchFlags.Froxel3DShadowSteps); parts.Add(snap.Froxel3DShadowSteps.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
            }
            if (snap.Oidn)
            {
                // #1470: a quality implies the switch, so emit the bare flag only at Default.
                if (snap.OidnQuality != FracturingFog.Models.OidnQuality.Default)
                { parts.Add(BatchFlags.OidnQuality); parts.Add(snap.OidnQuality.ToString()); }
                else parts.Add(BatchFlags.Oidn);   // #1338
            }
            if (snap.FogBackground)
            {
                if (snap.FogBackgroundDistance > 0
                    && snap.FogBackgroundDistance != FracturingFog.Rendering.Lighting.LightingFxData.DefaultFogBackgroundDistance)
                { parts.Add(BatchFlags.FogBackgroundDistance); parts.Add(Num(snap.FogBackgroundDistance)); }
                else parts.Add(BatchFlags.FogBackground);
            }
            if (snap.VolumePaletteStrength != 0.0) { parts.Add(BatchFlags.VolumePaletteStrength); parts.Add(Num(snap.VolumePaletteStrength)); }

            // Per-light flags (roadmap S8, #404/#490). Positional lights emit their
            // full type/pos/range/cone set (implying relief on replay); directional
            // lights emit only the fields that deviate from their slot default
            // (aim / intensity / colour / area) and do NOT force relief. Reads the
            // live Lighting off Parameters.
            AppendLights(parts, snap);

            // Stereo output (#1012) — side-by-side pair or autostereogram.
            AppendStereo(parts, snap);

            // Fractal-specific parameters that have batch flags. Emitted only for
            // the matching fractal type so unrelated defaults never clutter.
            AppendFractalParams(parts, snap);

            // Every other per-family setting (#997). Keys a dedicated flag above
            // already carries are skipped so each value appears once.
            foreach (var (key, value) in snap.FamilyParams)
            {
                if (ParamKeysCoveredByFlags.Contains(key)) continue;
                parts.Add(BatchFlags.Param);
                parts.Add(key + "=" + value);
            }

            // #1432 — the live audio bindings, one --audio-bind each (name order).
            if (snap.AudioBindings != null)
                foreach (var ab in snap.AudioBindings.Where(b => b != null && b.Enabled)
                                                     .OrderBy(b => b.ParamName, StringComparer.Ordinal))
                {
                    parts.Add(BatchFlags.AudioBind);
                    parts.Add(FracturingFog.Audio.AudioBindSpec.Format(ab));
                }

            // Output path placeholder — always last, always a placeholder.
            parts.Add(BatchFlags.Out);
            parts.Add(snap.OutputPlaceholder);

            return new CommandBuildReport(Join(snap.ExecutableName, parts), parts, DetectGaps(snap), snap.Environment);
        }

        /// <summary>Region-snapshot keys whose value a dedicated flag already
        /// emits (--multibrot-exp, --bulb-power, the L-System / plasma / flame /
        /// Acid Warp flags, --domain-warp*), so --param does not repeat them.</summary>
        public static readonly IReadOnlySet<string> ParamKeysCoveredByFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MultibrotExponent", "BulbPower",
            "LSystemPresetName", "LSystemDepth",
            "PlasmaRoughness", "PlasmaSeed",
            "FlamePresetName", "FlameGamma", "FlameVibrancy",
            "AcidWarpPattern", "AcidWarpFrequency", "AcidWarpWarpStrength",
            "DomainWarpEnabled", "DomainWarpStrength", "DomainWarpFrequency",
        };

        /// <summary>#1305 — the <c>--qr-*</c> flags for <paramref name="qr"/>;
        /// nothing without a payload.</summary>
        public static void AppendQr(List<string> parts, QrCodeOptions? qr, string? meshPath = null)
        {
            if (qr == null || string.IsNullOrEmpty(qr.Payload)) return;
            parts.Add(BatchFlags.QrPayload);
            parts.Add(qr.Payload);
            if (qr.ErrorCorrection != QrErrorCorrection.H)
            { parts.Add(BatchFlags.QrEcc); parts.Add(qr.ErrorCorrection.ToString()); }
            if (qr.Style != QrStyle.Steer)
            { parts.Add(BatchFlags.QrStyle); parts.Add(QrCodeOptions.StyleName(qr.Style)); }
            if (qr.ModulePixels != 0)
            { parts.Add(BatchFlags.QrModulePx); parts.Add(qr.ModulePixels.ToString(CultureInfo.InvariantCulture)); }
            if (qr.DotFraction != QrCodeOptions.DefaultDotFraction)
            { parts.Add(BatchFlags.QrDot); parts.Add(Num(qr.DotFraction)); }
            if (qr.Invert) parts.Add(BatchFlags.QrInvert);
            if (!qr.Verify) parts.Add(BatchFlags.QrNoVerify);
            if (qr.Mask >= 0)
            { parts.Add(BatchFlags.QrMask); parts.Add(qr.Mask.ToString(CultureInfo.InvariantCulture)); }
            if (qr.Shape) parts.Add(BatchFlags.QrShape);
            if (qr.MinVersion > 1)
            { parts.Add(BatchFlags.QrVersion); parts.Add(qr.MinVersion.ToString(CultureInfo.InvariantCulture)); }
            // #1410 — extruded into the relief raymarch (the relief flags themselves
            // come from the live relief settings).
            if (qr.Relief)
            {
                parts.Add(BatchFlags.QrRelief);
                if (qr.ReliefHeight != QrCodeOptions.DefaultReliefHeight)
                { parts.Add(BatchFlags.QrReliefHeight); parts.Add(Num(qr.ReliefHeight)); }
                if (qr.ReliefTerrain != QrCodeOptions.DefaultReliefTerrain)
                { parts.Add(BatchFlags.QrReliefTerrain); parts.Add(Num(qr.ReliefTerrain)); }
                if (qr.ReliefMinElevationDeg != QrCodeOptions.DefaultReliefMinElevation)
                { parts.Add(BatchFlags.QrReliefMinElevation); parts.Add(Num(qr.ReliefMinElevationDeg)); }
            }
            // #1411 — the tile mesh and its sizes (only with a mesh path).
            if (!string.IsNullOrEmpty(meshPath))
            {
                parts.Add(BatchFlags.QrMesh); parts.Add(meshPath);
                if (qr.MeshSizeMm != QrCodeOptions.DefaultMeshSizeMm)
                { parts.Add(BatchFlags.QrMeshSize); parts.Add(Num(qr.MeshSizeMm)); }
                if (qr.MeshBaseMm != QrCodeOptions.DefaultMeshBaseMm)
                { parts.Add(BatchFlags.QrMeshBase); parts.Add(Num(qr.MeshBaseMm)); }
                if (qr.MeshHeightMm != QrCodeOptions.DefaultMeshHeightMm)
                { parts.Add(BatchFlags.QrMeshHeight); parts.Add(Num(qr.MeshHeightMm)); }
                if (qr.MeshTerrainMm != 0)
                { parts.Add(BatchFlags.QrMeshTerrain); parts.Add(Num(qr.MeshTerrainMm)); }
            }
            // #1409 — the bevel knobs only mean something for the Bevel style.
            if (qr.Style == QrStyle.Bevel)
            {
                if (qr.BevelHeight != QrCodeOptions.DefaultBevelHeight)
                { parts.Add(BatchFlags.QrBevelHeight); parts.Add(Num(qr.BevelHeight)); }
                if (qr.BevelWidth != QrCodeOptions.DefaultBevelWidth)
                { parts.Add(BatchFlags.QrBevelWidth); parts.Add(Num(qr.BevelWidth)); }
                if (!qr.BevelLightFromTheme)
                { parts.Add(BatchFlags.QrBevelLight); parts.Add(qr.BevelLightSpec); }
                if (qr.BevelSpecular != QrCodeOptions.DefaultBevelSpecular)
                { parts.Add(BatchFlags.QrBevelSpecular); parts.Add(Num(qr.BevelSpecular)); }
                if (qr.BevelShadow != QrCodeOptions.DefaultBevelShadow)
                { parts.Add(BatchFlags.QrBevelShadow); parts.Add(Num(qr.BevelShadow)); }
            }
        }

        /// <summary>List the live fx the emitted command cannot reproduce.
        /// Empty when the 2D config is fully expressible.</summary>
        public static IReadOnlyList<string> DetectGaps(BatchCommandSnapshot snap)
        {
            var gaps = new List<string>();
            gaps.AddRange(EnvPrefix.Gaps(snap.LiveEnvironment, snap.Environment));   // #1672
            // #1861 reported views past 1e100 and exact centres here; since #1860 --x / --y
            // carry the exact centre and --zoom any depth, so neither is a gap.
            if (snap.ThemeIsUnsaved)
                gaps.Add("Custom/unsaved theme (save it first so the command can reference it by name; falls back to HSV)");
            else if (snap.ThemeColorGenUnsaved)
                gaps.Add($"ColorGen theme '{snap.ThemeName}' is not saved as loaded (Save it in the ColorGen editor under the same name; batch reads the saved library, so it renders the saved version or falls back to HSV) (#1684)");
            // #998 — Lighting & FX settings no flag carries, unless a saved preset
            // reproduces the whole block.
            if (string.IsNullOrWhiteSpace(snap.LightingPresetName) && snap.Parameters != null)
            {
                var missing = LightingFidelity.UnexpressedFields(snap.Parameters.Lighting);
                if (missing.Count > 0)
                    gaps.Add("Lighting & FX settings with no batch flag (" + string.Join(", ", missing.Take(6))
                             + (missing.Count > 6 ? $", +{missing.Count - 6} more" : "")
                             + ") — save them as a Lighting & FX preset and re-seed to use --lighting-preset");
            }
            // #1283: --flatten carries a solid 2D background; the others have no flag.
            if (snap.Parameters?.Interior2DBackground is Interior2DBackgroundMode.Gradient or Interior2DBackgroundMode.Image or Interior2DBackgroundMode.Transparent)
                gaps.Add($"2D background '{snap.Parameters.Interior2DBackground}' has no batch flag: see-through pixels show the checkerboard (use a solid background, which --flatten carries)");
            if (snap.WatermarkUnsaved)   // #1546
                gaps.Add("Watermark that is not in the library (a draft, or the region's own): the command draws the default region / theme line (save it in the Watermark Editor and choose it to carry it)");
            // #1249 — a user-code type with no equation renders blank.
            if (UserCodeSource.IsUserCode(snap.Fractal)
                && string.IsNullOrWhiteSpace(snap.EquationName) && string.IsNullOrWhiteSpace(snap.EquationSource)
                && !snap.FamilyParams.Any(kv => kv.Key == nameof(FractalParameters.UserBulbChain) && !string.IsNullOrWhiteSpace(kv.Value)))   // #2318 — a chain draws without one
                gaps.Add($"{snap.Fractal} has no equation (the render is blank) — write or load one first");
            if (snap.MorphT is { } morph)   // #2494
                gaps.Add($"Equation Morph: the command draws one picture, at t = {morph.ToString("0.###", CultureInfo.InvariantCulture)}; a whole morph (video or PNG sequence) has no batch flag yet (#2495)");
            if (snap.Warp is { } warp)   // #523
                gaps.Add($"Warp is running (a still shows one moment of it, --warp; for a video or slideshow set {BatchFlags.WarpRate} {Num(warp.Rate)})");
            if (!string.IsNullOrWhiteSpace(snap.LiveAnimationName))
                gaps.Add($"Live animation '{snap.LiveAnimationName}' (a still shows one moment of it; for a video choose it under --animation)");
            // #1432 — audio→param bindings follow live capture. The command carries them
            // (--audio-bind) when it has them, but the music itself is not in it: a video
            // needs --audio FILE, and a still renders the settings' current values.
            if (snap.AudioDrivenParams is { Count: > 0 } audio)
                gaps.Add("Audio-driven parameters (" + string.Join(", ", audio) + ") follow the live audio input: "
                         + (snap.AudioBindings is { Count: > 0 } ? "the command carries their --audio-bind; " : "")
                         + "render a video with --mode video --audio FILE to drive them (a still renders their current values) (#1432)");
            // #1925 — a black hole sky from the Lighting & FX environment whose HDRI file is
            // missing renders the background gradient instead (in batch and live alike).
            if (snap.Fractal == FractalType.BlackHoleShadow && snap.Parameters is { } bp
                && bp.BlackHoleSky == BlackHoleSky.Environment
                && bp.Lighting.SkyMode == FracturingFog.Rendering.Lighting.SkyMode.Hdri
                && bp.Lighting.EnvironmentName is { Length: > 0 } env
                && System.IO.Path.IsPathRooted(env) && !System.IO.File.Exists(env))
                gaps.Add($"Black hole sky HDRI '{env}' not found (the sky falls back to the background gradient) (#1925)");
            // #1554 — a hover-only math overlay follows the pointer; nothing to pin.
            if (snap.MathOverlayHoverOnly)
                gaps.Add("Math overlay with no pinned point (the hover orbit is live only) — pin a point to render it with --math-overlay (2D) or --math-overlay-3d (3D)");
            // #1787 / #1788 — the GPU deep zoom toggle is no longer a gap: --gpu-deep carries it.
            // #1380 — the quality's temporal AA is no longer a gap: a batch still runs
            // the same samples the live view settles with (--no-taa skips them).
            return gaps;
        }

        /// <summary>#1012 — emit the stereo flags for the live lighting block: the
        /// mode, then each setting that deviates from its default. A side-by-side
        /// pair with no eye separation renders mono live, so it emits nothing
        /// (the batch would otherwise default the separation). Autostereogram
        /// values are sanitised exactly as the renderer does
        /// (<c>Autostereogram.FromLighting</c>), so an older preset's zero fields
        /// never produce an out-of-range flag.</summary>
        private static void AppendStereo(List<string> parts, BatchCommandSnapshot snap)
        {
            if (snap.Parameters == null) return;
            var fx = snap.Parameters.Lighting;
            switch (fx.StereoMode)
            {
                case StereoMode.Fake:
                case StereoMode.True:
                    if (fx.StereoEyeSeparation <= 0.0) return;
                    parts.Add(BatchFlags.Stereo); parts.Add(fx.StereoMode == StereoMode.Fake ? "fake" : "true");
                    parts.Add(BatchFlags.StereoEyeSep); parts.Add(Num(Math.Min(fx.StereoEyeSeparation, 0.25)));
                    if (fx.StereoConvergence != 0.0)
                    { parts.Add(BatchFlags.StereoConvergence); parts.Add(Num(Math.Clamp(fx.StereoConvergence, -0.2, 0.2))); }
                    if (fx.StereoMode == StereoMode.Fake)
                    {
                        if (fx.StereoMaxDisparity != 0.03)
                        { parts.Add(BatchFlags.StereoMaxDisparity); parts.Add(Num(Math.Clamp(fx.StereoMaxDisparity, 0.0, 0.15))); }
                        if (fx.StereoFovDegrees != 60.0)
                        { parts.Add(BatchFlags.StereoFov); parts.Add(Num(Math.Clamp(fx.StereoFovDegrees, 20.0, 120.0))); }
                    }
                    if (fx.StereoLayout == StereoLayout.HalfSbs) { parts.Add(BatchFlags.StereoLayout); parts.Add("half"); }
                    if (fx.StereoSwapEyes) parts.Add(BatchFlags.StereoSwapEyes);
                    return;

                case StereoMode.Autostereogram:
                    parts.Add(BatchFlags.Stereo); parts.Add("autostereogram");
                    if (fx.StereoAutoPattern != AutostereoPattern.RandomDots)
                    {
                        parts.Add(BatchFlags.AutostereoPattern);
                        parts.Add(fx.StereoAutoPattern == AutostereoPattern.ThemeDots ? "theme" : "texture");
                    }
                    double sep = fx.StereoAutoEyeSep > 0 ? Math.Clamp(fx.StereoAutoEyeSep, 0.03, 0.4) : 0.125;
                    if (Math.Abs(sep - 0.125) > 1e-12) { parts.Add(BatchFlags.AutostereoEyeSep); parts.Add(Num(sep)); }
                    double mu = fx.StereoAutoDepthOfField > 0 ? Math.Clamp(fx.StereoAutoDepthOfField, 0.05, 0.75) : 1.0 / 3.0;
                    if (Math.Abs(mu - 1.0 / 3.0) > 1e-9) { parts.Add(BatchFlags.AutostereoDepth); parts.Add(Num(mu)); }
                    int blur = Math.Clamp(fx.StereoAutoBlur, 0, 32);
                    if (blur != 3) { parts.Add(BatchFlags.AutostereoSmoothing); parts.Add(blur.ToString(CultureInfo.InvariantCulture)); }
                    int levels = Math.Clamp(fx.StereoAutoLevels, 0, 64);
                    if (levels != 6) { parts.Add(BatchFlags.AutostereoLevels); parts.Add(levels.ToString(CultureInfo.InvariantCulture)); }
                    if (fx.StereoAutoCrossEyed) parts.Add(BatchFlags.AutostereoCrossEyed);
                    if (!fx.StereoAutoGuideDots) parts.Add(BatchFlags.AutostereoNoGuideDots);
                    if (fx.StereoAutoSeed != 1 && fx.StereoAutoSeed >= 0)
                    { parts.Add(BatchFlags.AutostereoSeed); parts.Add(fx.StereoAutoSeed.ToString(CultureInfo.InvariantCulture)); }
                    double temporal = Math.Clamp(fx.StereoAutoTemporal, 0.0, 0.9);
                    if (Math.Abs(temporal - 0.5) > 1e-12)
                    { parts.Add(BatchFlags.AutostereoTemporal); parts.Add(Num(temporal)); }
                    return;
            }
        }

        /// <summary>Emit <c>--lightN-*</c> flags (roadmap S8, #404/#490) for the
        /// three lights. Positional (point/spot) lights emit their full field set;
        /// directional lights emit only the fields that deviate from their slot
        /// <see cref="LightingFxData.CreateDefault"/> baseline (aim / intensity /
        /// colour / area). An all-default lighting set emits nothing.</summary>
        private static void AppendLights(List<string> parts, BatchCommandSnapshot snap)
        {
            var p = snap.Parameters;
            if (p == null) return;
            AppendLight(parts, 1, p.Lighting.Light1);
            AppendLight(parts, 2, p.Lighting.Light2);
            AppendLight(parts, 3, p.Lighting.Light3);
        }

        private static void AppendLight(List<string> parts, int n, DirectionalLight d)
        {
            // #490 — directional lights are expressible in batch WITHOUT forcing
            // relief. Emit only the fields that deviate from this slot's
            // CreateDefault baseline so untouched lights stay terse and an
            // all-default set emits nothing. Type is omitted (directional is the
            // slot default — the parser keeps it when --lightN-type is absent, and
            // emitting `type directional` is unnecessary; positional emission below
            // is what implies relief on replay).
            if (d.Type == LightType.Directional)
            {
                var (dth, dph) = DefaultLightDir(n);
                if (d.Theta != dth || d.Phi != dph)
                {
                    parts.Add(BatchFlags.LightFlag(n, BatchFlags.LightFieldDir));
                    parts.Add(Num(d.Theta) + "," + Num(d.Phi));
                }
                if (d.Intensity != DefaultLightIntensity(n))
                {
                    parts.Add(BatchFlags.LightFlag(n, BatchFlags.LightFieldIntensity));
                    parts.Add(Num(d.Intensity));
                }
                if (d.Color != DefaultLightColor(n))
                {
                    parts.Add(BatchFlags.LightFlag(n, BatchFlags.LightFieldColor));
                    parts.Add(HexColor(d.Color));
                }
                if (d.AreaAngularRadius != 0.0)
                {
                    parts.Add(BatchFlags.LightFlag(n, BatchFlags.LightFieldArea));
                    parts.Add(Num(d.AreaAngularRadius));
                }
                return;
            }

            // Positional (point / spot) — full emission; the type flag implies
            // relief-raymarch on replay (#490 keeps this coupling intentional).
            parts.Add(BatchFlags.LightFlag(n, BatchFlags.LightFieldType));
            parts.Add(d.Type == LightType.Spot ? "spot" : "point");

            parts.Add(BatchFlags.LightFlag(n, BatchFlags.LightFieldIntensity));
            parts.Add(Num(d.Intensity));

            parts.Add(BatchFlags.LightFlag(n, BatchFlags.LightFieldDir));
            parts.Add(Num(d.Theta) + "," + Num(d.Phi));

            parts.Add(BatchFlags.LightFlag(n, BatchFlags.LightFieldPos));
            parts.Add(Num(d.PosX) + "," + Num(d.PosY) + "," + Num(d.PosZ));

            if (d.Range != 0.0)
            {
                parts.Add(BatchFlags.LightFlag(n, BatchFlags.LightFieldRange));
                parts.Add(Num(d.Range));
            }

            if (d.Type == LightType.Spot)
            {
                parts.Add(BatchFlags.LightFlag(n, BatchFlags.LightFieldCone));
                parts.Add(Num(d.SpotInnerDeg) + "," + Num(d.SpotOuterDeg));
            }

            // Colour (roadmap S8, #404). Emit only when it deviates from this
            // slot's default so unchanged lights stay terse; the parser keeps the
            // slot default when the flag is absent, so this round-trips exactly.
            if (d.Color != DefaultLightColor(n))
            {
                parts.Add(BatchFlags.LightFlag(n, BatchFlags.LightFieldColor));
                parts.Add(HexColor(d.Color));
            }

            // Area angular radius (roadmap S8, #404) — a finite emitter size that
            // softens the shadow penumbra. Emit only when set; 0 = punctual (the
            // parser's default), so an unchanged light stays terse. Directional
            // area lights are covered by the directional-emit decouple (#490).
            if (d.AreaAngularRadius != 0.0)
            {
                parts.Add(BatchFlags.LightFlag(n, BatchFlags.LightFieldArea));
                parts.Add(Num(d.AreaAngularRadius));
            }
        }

        /// <summary>The <see cref="LightingFxData.CreateDefault"/> colour for light
        /// slot <paramref name="n"/> (1..3) — the parser's baseline when
        /// <c>--lightN-color</c> is omitted.</summary>
        private static uint DefaultLightColor(int n) => n switch
        {
            1 => 0xFFFFFFFFu,   // white key
            2 => 0xFFB0C8FFu,   // cool fill
            3 => 0xFFFFC890u,   // warm rim
            _ => 0xFFFFFFFFu,
        };

        /// <summary>The <see cref="LightingFxData.CreateDefault"/> aim (theta, phi
        /// in radians) for light slot <paramref name="n"/> (1..3) — the parser's
        /// baseline when <c>--lightN-dir</c> is omitted (#490 directional emit).</summary>
        private static (double theta, double phi) DefaultLightDir(int n) => n switch
        {
            1 => (Math.PI * 0.25, Math.PI * 0.45),
            2 => (Math.PI * 1.25, Math.PI * 0.55),
            3 => (Math.PI * 0.75, Math.PI * 0.30),
            _ => (Math.PI * 0.25, Math.PI * 0.45),
        };

        /// <summary>The <see cref="LightingFxData.CreateDefault"/> intensity for
        /// light slot <paramref name="n"/> — 1.0 for the key (slot 1), 0 for the
        /// fill / rim (slots 2/3) — the parser's baseline when
        /// <c>--lightN-intensity</c> is omitted (#490 directional emit).</summary>
        private static double DefaultLightIntensity(int n) => n == 1 ? 1.0 : 0.0;

        /// <summary>Format a packed 0xAARRGGBB colour as <c>#RRGGBB</c> (opaque) or
        /// <c>#AARRGGBB</c> (when alpha ≠ FF), matching the parser's hex grammar.</summary>
        private static string HexColor(uint c)
            => ((c >> 24) & 0xFF) == 0xFF
                ? "#" + (c & 0x00FFFFFFu).ToString("X6", System.Globalization.CultureInfo.InvariantCulture)
                : "#" + c.ToString("X8", System.Globalization.CultureInfo.InvariantCulture);

        private static void AppendFractalParams(List<string> parts, BatchCommandSnapshot snap)
        {
            var p = snap.Parameters;
            if (p == null) return;

            switch (snap.Fractal)
            {
                case FractalType.Multibrot:
                    parts.Add(BatchFlags.MultibrotExp);
                    parts.Add(p.MultibrotExponent.ToString(CultureInfo.InvariantCulture));
                    break;

                case FractalType.Mandelbulb:
                    parts.Add(BatchFlags.BulbPower);
                    parts.Add(Num(p.BulbPower));
                    break;

                case FractalType.LSystem:
                    parts.Add(BatchFlags.LSystemPreset);
                    parts.Add(p.LSystemPresetName);
                    parts.Add(BatchFlags.LSystemDepth);
                    parts.Add(p.LSystemDepth.ToString(CultureInfo.InvariantCulture));
                    break;

                case FractalType.Plasma:
                    parts.Add(BatchFlags.PlasmaRoughness);
                    parts.Add(Num(p.PlasmaRoughness));
                    parts.Add(BatchFlags.PlasmaSeed);
                    parts.Add(p.PlasmaSeed.ToString(CultureInfo.InvariantCulture));
                    break;

                case FractalType.Flame:
                    parts.Add(BatchFlags.FlamePreset);
                    parts.Add(p.FlamePresetName);
                    parts.Add(BatchFlags.FlameIter);
                    parts.Add(p.FlameIterations.ToString(CultureInfo.InvariantCulture));
                    parts.Add(BatchFlags.FlameGamma);
                    parts.Add(Num(p.FlameGamma));
                    parts.Add(BatchFlags.FlameVibrancy);
                    parts.Add(Num(p.FlameVibrancy));
                    break;

                case FractalType.AcidWarp:
                    // Static pattern knobs only — morph / flow / palette-cycle are
                    // animation and have no meaning for a still poster.
                    parts.Add(BatchFlags.AcidPattern);
                    parts.Add(p.AcidWarpPattern.ToString(CultureInfo.InvariantCulture));
                    parts.Add(BatchFlags.AcidFrequency);
                    parts.Add(Num(p.AcidWarpFrequency));
                    parts.Add(BatchFlags.AcidWarpStrength);
                    parts.Add(Num(p.AcidWarpWarpStrength));
                    parts.Add(BatchFlags.AcidSeed);
                    parts.Add(p.AcidWarpSeed.ToString(CultureInfo.InvariantCulture));
                    break;
            }
        }

        /// <summary>Round-trippable invariant formatting for a double so the
        /// parsed value reproduces the live one bit-for-bit.</summary>
        private static string Num(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        /// <summary>#1860 — --zoom text: the round-trip double, or past double's range the
        /// log's scientific form (16 significant digits), which <c>ZoomLog.TryParse</c> reads.</summary>
        public static string ZoomText(double zoom, double zoomLog10)
            => double.IsFinite(zoomLog10) && FracturingFog.ViewState.ZoomLog.BeyondDouble(zoomLog10)
                ? FracturingFog.ViewState.ZoomLog.FormatLog10(zoomLog10, 17)
                : Num(zoom);

        /// <summary>#1235 — the tokens that turn a live command into a Misiurewicz
        /// loop video: <c>--mode video --video-motion loop --loop-multiplier MAG,DEG
        /// [--loop-period P] [--loop-cycles N]</c> (cycles only when not automatic).</summary>
        public static IReadOnlyList<string> LoopVideoArgs(FracturingFog.Abstractions.Explore.MisiurewiczLoop loop)
        {
            var a = new List<string>
            {
                BatchFlags.Mode, "video",
                BatchFlags.VideoMotion, "loop",
                BatchFlags.LoopMultiplier,
                FracturingFog.Abstractions.Explore.MisiurewiczLoop.FormatMultiplier(loop.Magnitude, loop.AngleDegrees),
            };
            if (loop.Period > 0) { a.Add(BatchFlags.LoopPeriod); a.Add(loop.Period.ToString(CultureInfo.InvariantCulture)); }
            if (loop.Cycles != FracturingFog.Abstractions.Explore.MisiurewiczLoop.AutoCycles(loop.Magnitude))
            { a.Add(BatchFlags.LoopCycles); a.Add(loop.Cycles.ToString(CultureInfo.InvariantCulture)); }
            return a;
        }

        /// <summary>#1699 — the tokens that turn a live Math Plane command into a video of its
        /// script: <c>--mode video --video-motion script</c> (the length defaults to the script's).</summary>
        public static IReadOnlyList<string> ScriptVideoArgs()
            => new[] { BatchFlags.Mode, "video", BatchFlags.VideoMotion, "script" };

        /// <summary>#1233 — a centre coordinate: the plain decimal when the lower
        /// limbs are all zero (byte-identical to before), else <c>Hi|Lo|…</c> up to
        /// the last non-zero limb, every limb round-trippable.</summary>
        public static string Coordinate(double hi, IReadOnlyList<double> lower)
        {
            int last = -1;
            for (int k = 0; k < lower.Count && k < 7; k++) if (lower[k] != 0) last = k;
            if (last < 0) return Num(hi);
            var sb = new System.Text.StringBuilder(Num(hi));
            for (int k = 0; k <= last; k++) sb.Append('|').Append(Num(lower[k]));
            return sb.ToString();
        }

        /// <summary>Short flag spelling for a view transform, matching the aliases
        /// <see cref="BatchOptions.TryParseViewTransform"/> accepts.</summary>
        private static string ViewTransformFlagValue(ViewTransform vt) => vt switch
        {
            ViewTransform.Reinhard   => "reinhard",
            ViewTransform.AcesFilmic => "aces",
            ViewTransform.AgX        => "agx",
            ViewTransform.Filmic     => "filmic",
            _                        => "none",
        };

        /// <summary>Join an executable name and raw batch arguments into one
        /// copy/paste command line: <c>EXE --batch ARGS...</c>, each token quoted
        /// as needed (#994 — shared with the Command panel).</summary>
        public static string Join(string executableName, IEnumerable<string> args)
        {
            var sb = new System.Text.StringBuilder(Token(executableName)).Append(" --batch");
            foreach (var a in args) sb.Append(' ').Append(Token(a));
            return sb.ToString();
        }

        /// <summary>Quote a token when it contains whitespace or characters a
        /// shell would split on; escape embedded double quotes.</summary>
        public static string Token(string value)
        {
            value ??= string.Empty;
            bool needsQuote = value.Length == 0 || value.IndexOfAny(QuoteTriggers) >= 0;
            if (!needsQuote) return value;
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static readonly char[] QuoteTriggers = { ' ', '\t', '"', '\'', '<', '>', '&', '|', '(', ')' };
    }
}
