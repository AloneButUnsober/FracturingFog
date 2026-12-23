// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/ColorTheme/ColorThemeDef.cs
//
// UI-neutral mirror of the WinForms ColorThemeData hierarchy. Used by the
// Avalonia ColorThemeEditor VM so UI.Avalonia stays free of System.Drawing
// and of the runtime LightSource / PbrLightingMode classes (which live next
// to the hot-path renderer in the main project).
//
// The host's IColorThemeService bridges these neutral DTOs to the legacy
// ColorThemeData/LightSourceData/PbrMaterialBandData/InSetColorData types
// in FracturingFog.Models, so existing JSON, library, and C# export
// machinery keeps working untouched.
//
// Naming convention: legacy types end in "Data", neutral mirrors end in
// "Def", so both can live in the same FracturingFog.Models namespace.

using System.Collections.Generic;

namespace FracturingFog.Models
{
    /// <summary>UI-neutral mirror of <see cref="ColorThemeKind"/>.</summary>
    public enum ColorThemeKindDef
    {
        Gradient,
        Cycling,
        Phong3D,
        Pbr3D,
        OrbitTrap,
        // #630 — categorical billiard/scatter authoring: Stops are per-gate
        // colours, InSetColor is the trapped colour, BilliardDrive selects the
        // secondary modulation. Adapts to an IBilliardColorMap at runtime.
        Categorical,
        PrimeBands,   // #1634
        Bivariate,    // #2266
    }

    /// <summary>#2266 — the 2D palette of a <see cref="ColorThemeKindDef.Bivariate"/> theme. Member order must match the Engine enum so the adapter can cast.</summary>
    public enum TwoChannelPaletteModeDef
    {
        /// <summary>A square blended in OkLab between four corner colours.</summary>
        Corners,
        /// <summary>The theme's gradient along the first channel, its brightness along the second.</summary>
        GradientByLightness,
    }

    /// <summary>#2266 — the two channels a Bivariate theme reads on an escape-time type. Member order must match the Engine enum so the adapter can cast.</summary>
    public enum TwoChannelEscapePairDef
    {
        /// <summary>Smooth iterations x distance estimate (pixels).</summary>
        IterationsDistance,
        /// <summary>Smooth iterations x orbit-trap distance (hundredths of a plane unit).</summary>
        IterationsTrap,
    }

    /// <summary>#2266 — the two channels a Bivariate theme reads on a physics type. Member order must match the Engine enum so the adapter can cast.</summary>
    public enum TwoChannelPhysicsPairDef
    {
        /// <summary>Fate x time to the fate.</summary>
        FateTime,
        /// <summary>Final angle (folded, so a full turn has no seam) x time.</summary>
        AngleTime,
        /// <summary>Final angle x energy drift; time on a system that declares no energy.</summary>
        AngleEnergy,
        /// <summary>#2149 — finite-time Lyapunov exponent x time; the fate in its place on a type without one.</summary>
        FtleTime,
    }

    /// <summary>UI-neutral mirror of <c>PrimeBandModulus</c> (#1634). Member order must
    /// match the Engine enum so the adapter can cast.</summary>
    public enum PrimeBandModulusDef
    {
        Single,
        Mod4,
        Mod6,
    }

    /// <summary>UI-neutral mirror of <c>BilliardDrive</c> (#630). Selects how the
    /// categorical billiard theme's secondary channel (bounce count / path
    /// length) modulates the per-gate colour. Member order must match the Engine
    /// enum so the adapter can cast.</summary>
    public enum BilliardDriveDef
    {
        /// <summary>Flat per-gate colour, no secondary modulation.</summary>
        Flat,
        /// <summary>Per-gate hue, brightness fades with bounce count.</summary>
        BounceShade,
        /// <summary>Ignore the gate; ramp the stops as a gradient by path length.</summary>
        PathLength,
        /// <summary>Cycle the gate palette by bounce count (concentric bands).</summary>
        BounceCyclic,
    }

    /// <summary>UI-neutral mirror of <c>OrbitTrapShape</c> (F13). Member order
    /// must match the Engine enum so the adapter can cast.</summary>
    public enum OrbitTrapShapeDef
    {
        Point, Cross, Circle, Line, Star,
        Square, Ring, Hyperbola, Lemniscate, Cardioid,
        DiagonalCross, Triangle, Hexagon, Heart, SineWave,
        Concentric, Grid, Pinwheel, PolarRose,
        GaussianPrime,   // #1634
    }

    /// <summary>UI-neutral mirror of the PBR lighting profile enum.</summary>
    public enum PbrLightingModeDef
    {
        PBRRealistic,
        PBRBright,
    }

    /// <summary>UI-neutral mirror of <c>GradientColorSpace</c> (Phase A / F1).
    /// Member order must match the Engine enum so the adapter can cast.</summary>
    public enum GradientColorSpaceDef
    {
        Srgb,
        OkLab,
        Hsv,
    }

    /// <summary>UI-neutral mirror of <c>ColorWrapMode</c> (Phase A / F5).</summary>
    public enum ColorWrapModeDef
    {
        Repeat,
        PingPong,
        Clamp,
    }

    /// <summary>UI-neutral mirror of <c>ColorScaleMode</c> (#1590).</summary>
    public enum ColorScaleModeDef
    {
        Iterations,
        FitToRange,
    }

    /// <summary>UI-neutral mirror of <c>InterpolationCurve</c> (Phase B / F2).</summary>
    public enum InterpolationCurveDef
    {
        Linear,
        Cosine,
        Cubic,
        Step,
    }

    /// <summary>UI-neutral mirror of <c>TransferFunction</c> (Phase B / F3).</summary>
    public enum TransferFunctionDef
    {
        Linear,
        Sqrt,
        Cubic,
        Log,
        Sine,
    }

    /// <summary>One gradient stop: position in [0,1] plus opaque RGB. The
    /// optional <see cref="Midpoint"/> biases the blend of the segment that
    /// starts at this stop (Phase B / F7).</summary>
    public sealed class ColorStopDef
    {
        public float Position { get; set; }
        public byte R { get; set; }
        public byte G { get; set; }
        public byte B { get; set; }

        /// <summary>Per-stop alpha (F10). 255 = opaque (default), so a def that
        /// omits it round-trips to the historical opaque stop byte-for-byte.</summary>
        public byte A { get; set; } = 255;

        /// <summary>Segment midpoint bias in (0,1); 0.5 = linear (default).
        /// 0 / out-of-range is treated as 0.5 by the runtime.</summary>
        public float Midpoint { get; set; } = 0.5f;
    }

    /// <summary>
    /// Directional light source. Direction (Lx,Ly,Lz) is normalised by the
    /// runtime; the editor stores it raw and lets the renderer normalise.
    /// Diffuse / specular channels are 0..1 floats (matches the runtime
    /// LightSource class in FracturingFog.Models).
    /// </summary>
    public sealed class LightSourceDef
    {
        public float Lx { get; set; }
        public float Ly { get; set; }
        public float Lz { get; set; }
        public float DiffR { get; set; }
        public float DiffG { get; set; }
        public float DiffB { get; set; }
        public float SpecR { get; set; }
        public float SpecG { get; set; }
        public float SpecB { get; set; }
        public float Shininess { get; set; } = 32f;
    }

    /// <summary>One band of the PBR piecewise metal/roughness function.</summary>
    public sealed class PbrMaterialBandDef
    {
        public float UpperT { get; set; } = 1.0f;
        public float Metal { get; set; } = 0.0f;
        public float Roughness { get; set; } = 0.7f;
    }

    /// <summary>Optional override colour for in-set pixels.</summary>
    public sealed class InSetColorDef
    {
        public byte R { get; set; }
        public byte G { get; set; }
        public byte B { get; set; }

        /// <summary>Interior alpha (F10). 255 = opaque (default).</summary>
        public byte A { get; set; } = 255;
    }

    /// <summary>
    /// Full UI-neutral colour theme definition. Mirrors <c>ColorThemeData</c>
    /// 1:1 but stores everything in primitives — no <c>System.Drawing.Color</c>,
    /// no runtime <c>LightSource</c> / <c>PbrLightingMode</c> references.
    /// </summary>
    public sealed class ColorThemeDef
    {
        // ── Identity / display ────────────────────────────────────────────
        public string Name { get; set; } = "Unnamed Theme";
        public string Category { get; set; } = "User";
        public string Description { get; set; } = "";
        public double? MaxRecommendedZoom { get; set; }
        public ColorThemeKindDef Kind { get; set; } = ColorThemeKindDef.Gradient;

        // ── Gradient ──────────────────────────────────────────────────────
        public List<ColorStopDef> Stops { get; set; } = new();

        // ── Orbit Trap (F13, Kind == OrbitTrap) ───────────────────────────
        /// <summary>Trap shape the orbit distance is measured against. Default Point.</summary>
        public OrbitTrapShapeDef TrapShape { get; set; } = OrbitTrapShapeDef.Point;
        /// <summary>Trap distances above this clamp to the gradient end. Default 2.</summary>
        public float TrapScale { get; set; } = 2f;
        /// <summary>Trap-distance response exponent; smaller expands small trap
        /// values into the gradient body. Default 0.35.</summary>
        public float TrapPower { get; set; } = 0.35f;
        /// <summary>Colour in-set (non-escaping) pixels by the accumulated orbit
        /// (F14). Default false ⇒ flat interior.</summary>
        public bool ColorInterior { get; set; } = false;
        /// <summary>#1634 — GaussianPrime shape: lattice scale (0.5..16), tail block
        /// (0 = whole orbit) and interior-by-hit-fraction.</summary>
        public float GaussianLatticeScale { get; set; } = 6f;
        public int GaussianTailBlock { get; set; } = 10;
        public bool GaussianInteriorHits { get; set; } = false;

        // ── Prime bands (#1634, Kind == PrimeBands) ───────────────────────
        /// <summary>Class-A / class-B / special prime colours; null = the built-in's
        /// gold / cyan / white.</summary>
        public InSetColorDef? PrimeColorA { get; set; }
        public InSetColorDef? PrimeColorB { get; set; }
        public InSetColorDef? PrimeColorSpecial { get; set; }
        /// <summary>Brightness of the gradient on non-prime counts, 0..1.</summary>
        public float PrimeCompositeDim { get; set; } = 0.25f;
        public PrimeBandModulusDef PrimeModulus { get; set; } = PrimeBandModulusDef.Mod4;

        // ── Two channels (#2266, Kind == Bivariate) ───────────────────────
        public TwoChannelPaletteModeDef TwoChannelPalette { get; set; } = TwoChannelPaletteModeDef.Corners;
        public TwoChannelEscapePairDef TwoChannelEscape { get; set; } = TwoChannelEscapePairDef.IterationsDistance;
        public TwoChannelPhysicsPairDef TwoChannelPhysics { get; set; } = TwoChannelPhysicsPairDef.FateTime;
        /// <summary>Corner colours at (first, second) channel = low/low, high/low, low/high, high/high;
        /// null = near-black, blue, amber, near-white.</summary>
        public InSetColorDef? CornerLowLow { get; set; }
        public InSetColorDef? CornerHighLow { get; set; }
        public InSetColorDef? CornerLowHigh { get; set; }
        public InSetColorDef? CornerHighHigh { get; set; }
        /// <summary>The escape-time value that sits in the middle of each axis (not used when equalised).</summary>
        public float TwoChannelScaleA { get; set; } = 6f;
        public float TwoChannelScaleB { get; set; } = 6f;
        /// <summary>Spread both channels evenly over the frame.</summary>
        public bool TwoChannelEqualise { get; set; } = false;

        // ── Categorical / Billiard (#630, Kind == Categorical) ────────────
        /// <summary>Secondary modulation for a categorical billiard theme. The
        /// gate palette is <see cref="Stops"/> (index = gate), the trapped
        /// colour is <see cref="InSetColor"/>. Default Flat.</summary>
        public BilliardDriveDef BilliardDrive { get; set; } = BilliardDriveDef.Flat;

        // ── Gradient interpolation (Phase A F1 / Phase B F2, F3) ──────────
        /// <summary>Colour space the LUT blends stops in (F1). Default Srgb.</summary>
        public GradientColorSpaceDef InterpolationSpace { get; set; } = GradientColorSpaceDef.Srgb;
        /// <summary>Segment blend shape (F2). Default Linear.</summary>
        public InterpolationCurveDef InterpolationCurve { get; set; } = InterpolationCurveDef.Linear;
        /// <summary>Transfer curve on the mapping scalar (F3). Default Linear.</summary>
        public TransferFunctionDef TransferFunction { get; set; } = TransferFunctionDef.Linear;
        /// <summary>Identity↔transfer blend in [0,1] (F3). Default 1.</summary>
        public float TransferStrength { get; set; } = 1f;
        /// <summary>Per-theme palette gamma baked into the LUT (F6). Default 1 (neutral).</summary>
        public float PaletteGamma { get; set; } = 1f;

        // ── Cycling / 3D ──────────────────────────────────────────────────
        public float CycleSpeed { get; set; } = 0.02f;

        // ── Cycling phase / density / wrap (Phase A F4, F5) ───────────────
        /// <summary>Additive phase applied to the cycling parameter (F4). Default 0.</summary>
        public float ColorOffset { get; set; } = 0f;
        /// <summary>Multiplies cycling frequency (F4). Default 1.</summary>
        public float ColorDensity { get; set; } = 1f;
        /// <summary>Boundary behaviour of the cycling parameter (F5). Default Repeat.</summary>
        public ColorWrapModeDef WrapMode { get; set; } = ColorWrapModeDef.Repeat;
        /// <summary>#1590 — cycle on iterations (default) or fit to 0..MaxIterations.</summary>
        public ColorScaleModeDef ScaleMode { get; set; } = ColorScaleModeDef.Iterations;

        // ── Palette post-fx (baked into the LUT) ─────────────────────────
        /// <summary>Sparkle stride (#254 / IDEA-4): brighten every Nth LUT
        /// entry. 0 = disabled (default).</summary>
        public int SparkleStride { get; set; } = 0;
        /// <summary>Sparkle brightness boost (#254 / IDEA-4) as a fraction of
        /// white. 0 = disabled.</summary>
        public float SparkleBoost { get; set; } = 0f;
        /// <summary>Seamless-under-rotation toggle (#255 / IDEA-5): close the
        /// LUT loop so palette cycling shows no seam. Opt-in; default false.</summary>
        public bool SeamlessCycle { get; set; } = false;
        /// <summary>XOR index post-transform levels (#252 / IDEA-2). &gt;1 shatters
        /// the gradient into a plaid / moiré; 0 = off.</summary>
        public int XorLevels { get; set; } = 0;
        /// <summary>XOR mask for the quantised index (#252 / IDEA-2).</summary>
        public int XorMask { get; set; } = 0;

        // ── 3D shared (Phong + PBR) ──────────────────────────────────────
        public float Steepness { get; set; } = 1.6f;
        public float Ambient { get; set; } = 0.12f;
        public LightSourceDef? KeyLight { get; set; }
        public LightSourceDef? FillLight { get; set; }
        public LightSourceDef? RimLight { get; set; }

        // ── Phong3D extras ───────────────────────────────────────────────
        public float KeySpecScale { get; set; } = 0.85f;
        public float FillSpecScale { get; set; } = 0.25f;
        public float FillDiffScale { get; set; } = 0.35f;
        public float RimSpecScale { get; set; } = 1.0f;
        public float RimDiffScale { get; set; } = 0.20f;

        // ── PBR extras ───────────────────────────────────────────────────
        public PbrLightingModeDef PbrLightingMode { get; set; } = PbrLightingModeDef.PBRRealistic;
        public float GlowBoostExponent { get; set; } = 8f;
        public float GlowBoostScale { get; set; } = 0f;
        public List<PbrMaterialBandDef> MaterialBands { get; set; } = new();

        // ── In-set override ──────────────────────────────────────────────
        public InSetColorDef? InSetColor { get; set; }

        // ── Out-of-bounds surround override (#615) ───────────────────────
        /// <summary>Optional dedicated colour for the beyond-escape-radius
        /// surround (the flat disk seen when zoomed out). Null = paint the
        /// escape gradient as before. Reuses the InSetColorDef R/G/B/A carrier.</summary>
        public InSetColorDef? OutOfBoundsColor { get; set; }

        // ── Post-FX defaults (optional) ──────────────────────────────────
        public int? Brightness { get; set; }
        public int? Contrast { get; set; }
        public int? Adaptive { get; set; }
    }
}
