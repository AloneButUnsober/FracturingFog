// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Models/DataDrivenColorThemes.cs
//
// Concrete IColorMap implementations driven entirely by a ColorThemeData DTO.
// These classes let a JSON-loaded theme actually render — they slot into the
// existing GradientColorMap / CyclingGradientColorMap / GradientPhong3DBase /
// PbrGradient3DBase hierarchy without needing per-theme C# code.
//
// All four classes implement INamedColorMap so the existing ColorPalette
// reflection helpers pick up the per-instance Name / Category / Description
// instead of the (shared) static type-level metadata.

using FracturingFog.Interefaces;

using System;
using System.Collections.Generic;
using System.Linq;

namespace FracturingFog.Models
{
    /// <summary>
    /// Factory for instantiating the right runtime class for a given
    /// <see cref="ColorThemeData"/>.
    /// </summary>
    public static class DataDrivenColorThemes
    {
        /// <summary>
        /// Builds a runtime <see cref="IColorMap"/> from a serialised theme,
        /// or null if <paramref name="data"/> is missing required fields.
        /// </summary>
        public static IColorMap? Create(ColorThemeData data)
        {
            if (data == null) return null;
            if (data.Stops == null || data.Stops.Count < 2) return null;

            return data.Kind switch
            {
                ColorThemeKind.Gradient => new DataDrivenGradient(data),
                ColorThemeKind.Cycling => new DataDrivenCyclingGradient(data),
                ColorThemeKind.Phong3D => new DataDrivenPhong3D(data),
                ColorThemeKind.Pbr3D => new DataDrivenPbr3D(data),
                ColorThemeKind.OrbitTrap => new DataDrivenOrbitTrap(data),
                ColorThemeKind.Categorical => new DataDrivenBilliard(data),   // #630
                ColorThemeKind.PrimeBands => new DataDrivenPrimeBands(data),  // #1634
                ColorThemeKind.Bivariate => DataDrivenBivariate.Create(data),  // #2266
                _ => null,
            };
        }

        /// <summary>
        /// Snapshots a live <see cref="IColorMap"/> back into a
        /// <see cref="ColorThemeData"/> suitable for JSON export.  For built-in
        /// PBR themes whose metal/roughness function is overridden in code, the
        /// function is sampled at fixed intervals to recover a piecewise band
        /// approximation (good enough for round-trip on the existing themes,
        /// which all use piecewise-constant material functions).
        /// </summary>
        public static ColorThemeData? Export(IColorMap map)
        {
            if (map == null) return null;

            string name = ColorPalette.GetStaticName(map);
            string category = ColorPalette.GetStaticCategory(map);
            string description = ColorPalette.GetStaticDescription(map);
            double maxZoom = ColorPalette.GetStaticMaxZoom(map);
            double? maxZoomField = double.IsPositiveInfinity(maxZoom) ? null : maxZoom;

            // Post-FX defaults are per-instance metadata carried only by
            // data-driven user themes. Built-in C# themes don't implement
            // IThemePostFx so all three fields stay null (no opinion).
            int? bright = null, contrast = null, adaptive = null;
            if (map is IThemePostFx pfx)
            {
                bright = pfx.ThemeBrightness;
                contrast = pfx.ThemeContrast;
                adaptive = pfx.ThemeAdaptive;
            }

            switch (map)
            {
                case PbrGradient3DBase pbr:
                    {
                        var data = new ColorThemeData
                        {
                            Name = name,
                            Category = category,
                            Description = description,
                            MaxRecommendedZoom = maxZoomField,
                            Kind = ColorThemeKind.Pbr3D,
                            InSetColor = InSetFromMap(map),
                            OutOfBoundsColor = OutOfBoundsFromMap(map),   // #615
                            InterpolationSpace = pbr.ExportInterpolationSpace,
                            InterpolationCurve = pbr.ExportInterpolationCurve,
                            TransferFunction = pbr.ExportTransferFunction,
                            TransferStrength = pbr.ExportTransferStrength,
                            PaletteGamma = pbr.ExportPaletteGamma,
                            SparkleStride = pbr.ExportSparkleStride,
                            SparkleBoost = pbr.ExportSparkleBoost,
                            SeamlessCycle = pbr.ExportSeamlessCycle,
                            XorLevels = pbr.ExportXorLevels,
                            XorMask = pbr.ExportXorMask,
                            ColorOffset = pbr.ExportColorOffset,
                            ColorDensity = pbr.ExportColorDensity,
                            WrapMode = pbr.ExportWrapMode,
                            ScaleMode = pbr.ExportScaleMode,
                            Stops = StopsToData(pbr.ExportStops),
                            CycleSpeed = pbr.ExportCycleSpeed,
                            Steepness = pbr.ExportSteepness,
                            Ambient = pbr.ExportAmbient,
                            KeyLight = new LightSourceData(pbr.ExportKeyLight),
                            FillLight = new LightSourceData(pbr.ExportFillLight),
                            RimLight = pbr.ExportUseRimLight ? new LightSourceData(pbr.ExportRimLight) : null,
                            PbrLightingMode = pbr.ExportLightingMode,
                            MaterialBands = SampleMaterialBands(pbr),
                            Brightness = bright,
                            Contrast = contrast,
                            Adaptive = adaptive,
                        };

                        // Approximate GlowBoost as scale * t^exponent.  For piecewise
                        // pow-of-t implementations (the only kind currently in use),
                        // sampling at t=1 recovers the scale; the exponent isn't
                        // recoverable from a single sample, so we keep the default
                        // and let the user tune it.
                        float glowAtOne = pbr.ExportGlowBoost(1f);
                        data.GlowBoostScale = glowAtOne;
                        data.GlowBoostExponent = 8f;   // matches all current Cesium PBR variants
                        return data;
                    }

                case GradientPhong3DBase phong:
                    return new ColorThemeData
                    {
                        Name = name,
                        Category = category,
                        Description = description,
                        MaxRecommendedZoom = maxZoomField,
                        Kind = ColorThemeKind.Phong3D,
                        InSetColor = InSetFromMap(map),
                        OutOfBoundsColor = OutOfBoundsFromMap(map),   // #615
                        InterpolationSpace = phong.ExportInterpolationSpace,
                        InterpolationCurve = phong.ExportInterpolationCurve,
                        TransferFunction = phong.ExportTransferFunction,
                        TransferStrength = phong.ExportTransferStrength,
                        PaletteGamma = phong.ExportPaletteGamma,
                        SparkleStride = phong.ExportSparkleStride,
                        SparkleBoost = phong.ExportSparkleBoost,
                        SeamlessCycle = phong.ExportSeamlessCycle,
                        XorLevels = phong.ExportXorLevels,
                        XorMask = phong.ExportXorMask,
                        ColorOffset = phong.ExportColorOffset,
                        ColorDensity = phong.ExportColorDensity,
                        WrapMode = phong.ExportWrapMode,
                        ScaleMode = phong.ExportScaleMode,
                        Stops = StopsToData(phong.ExportStops),
                        CycleSpeed = phong.ExportCycleSpeed,
                        Steepness = phong.ExportSteepness,
                        Ambient = phong.ExportAmbient,
                        KeyLight = new LightSourceData(phong.ExportKeyLight),
                        FillLight = new LightSourceData(phong.ExportFillLight),
                        RimLight = phong.ExportUseRimLight ? new LightSourceData(phong.ExportRimLight) : null,
                        KeySpecScale = phong.ExportKeySpecScale,
                        FillSpecScale = phong.ExportFillSpecScale,
                        FillDiffScale = phong.ExportFillDiffScale,
                        RimSpecScale = phong.ExportRimSpecScale,
                        RimDiffScale = phong.ExportRimDiffScale,
                        Brightness = bright,
                        Contrast = contrast,
                        Adaptive = adaptive,
                    };

                case CyclingGradientColorMap cyc:
                    return new ColorThemeData
                    {
                        Name = name,
                        Category = category,
                        Description = description,
                        MaxRecommendedZoom = maxZoomField,
                        Kind = ColorThemeKind.Cycling,
                        InSetColor = InSetFromMap(map),
                        OutOfBoundsColor = OutOfBoundsFromMap(map),   // #615
                        InterpolationSpace = cyc.ExportInterpolationSpace,
                        InterpolationCurve = cyc.ExportInterpolationCurve,
                        TransferFunction = cyc.ExportTransferFunction,
                        TransferStrength = cyc.ExportTransferStrength,
                        PaletteGamma = cyc.ExportPaletteGamma,
                        SparkleStride = cyc.ExportSparkleStride,
                        SparkleBoost = cyc.ExportSparkleBoost,
                        SeamlessCycle = cyc.ExportSeamlessCycle,
                        XorLevels = cyc.ExportXorLevels,
                        XorMask = cyc.ExportXorMask,
                        ColorOffset = cyc.ExportColorOffset,
                        ColorDensity = cyc.ExportColorDensity,
                        WrapMode = cyc.ExportWrapMode,
                        ScaleMode = cyc.ExportScaleMode,
                        Stops = StopsToData(cyc.ExportStops),
                        CycleSpeed = cyc.ExportCycleSpeed,
                        Brightness = bright,
                        Contrast = contrast,
                        Adaptive = adaptive,
                    };

                case DataDrivenOrbitTrap trap:
                    return new ColorThemeData
                    {
                        Name = name,
                        Category = category,
                        Description = description,
                        MaxRecommendedZoom = maxZoomField,
                        Kind = ColorThemeKind.OrbitTrap,
                        InSetColor = InSetFromMap(map),
                        OutOfBoundsColor = OutOfBoundsFromMap(map),   // #615
                        TrapShape = trap.Shape,
                        TrapScale = trap.ExportTrapScale,
                        TrapPower = trap.ExportTrapPower,
                        ColorInterior = trap.ExportColorInterior,
                        GaussianLatticeScale = trap.ExportGaussianLatticeScale,   // #1634
                        GaussianTailBlock = trap.ExportGaussianTailBlock,
                        GaussianInteriorHits = trap.ExportGaussianInteriorHits,
                        InterpolationSpace = trap.ExportInterpolationSpace,
                        InterpolationCurve = trap.ExportInterpolationCurve,
                        TransferFunction = trap.ExportTransferFunction,
                        TransferStrength = trap.ExportTransferStrength,
                        PaletteGamma = trap.ExportPaletteGamma,
                        SparkleStride = trap.ExportSparkleStride,
                        SparkleBoost = trap.ExportSparkleBoost,
                        SeamlessCycle = trap.ExportSeamlessCycle,
                        XorLevels = trap.ExportXorLevels,
                        XorMask = trap.ExportXorMask,
                        Stops = StopsToData(trap.ExportStops),
                        Brightness = bright,
                        Contrast = contrast,
                        Adaptive = adaptive,
                    };

                case DataDrivenBilliard bil:   // #630
                    return new ColorThemeData
                    {
                        Name = name,
                        Category = category,
                        Description = description,
                        MaxRecommendedZoom = maxZoomField,
                        Kind = ColorThemeKind.Categorical,
                        InSetColor = InSetFromMap(map),
                        BilliardDrive = bil.Drive,
                        Stops = bil.ExportStops,
                        Brightness = bright,
                        Contrast = contrast,
                        Adaptive = adaptive,
                    };

                case DataDrivenBivariate two:   // #2266 - before the generic gradient case
                {
                    var d = two.ExportChannels();
                    d.Name = name; d.Category = category; d.Description = description;
                    d.MaxRecommendedZoom = maxZoomField;
                    d.InSetColor = InSetFromMap(map); d.OutOfBoundsColor = OutOfBoundsFromMap(map);
                    d.Brightness = bright; d.Contrast = contrast; d.Adaptive = adaptive;
                    return d;
                }

                case DataDrivenPrimeBands pb:   // #1634 - before the generic gradient case
                    return new ColorThemeData
                    {
                        Name = name,
                        Category = category,
                        Description = description,
                        MaxRecommendedZoom = maxZoomField,
                        Kind = ColorThemeKind.PrimeBands,
                        InSetColor = InSetFromMap(map),
                        OutOfBoundsColor = OutOfBoundsFromMap(map),
                        PrimeColorA = pb.ExportColorA, PrimeColorB = pb.ExportColorB,
                        PrimeColorSpecial = pb.ExportColorSpecial,
                        PrimeCompositeDim = pb.ExportCompositeDim, PrimeModulus = pb.ExportModulus,
                        InterpolationSpace = pb.ExportInterpolationSpace,
                        InterpolationCurve = pb.ExportInterpolationCurve,
                        TransferFunction = pb.ExportTransferFunction,
                        TransferStrength = pb.ExportTransferStrength,
                        PaletteGamma = pb.ExportPaletteGamma,
                        SparkleStride = pb.ExportSparkleStride,
                        SparkleBoost = pb.ExportSparkleBoost,
                        SeamlessCycle = pb.ExportSeamlessCycle,
                        XorLevels = pb.ExportXorLevels,
                        XorMask = pb.ExportXorMask,
                        Stops = StopsToData(pb.ExportStops),
                        Brightness = bright,
                        Contrast = contrast,
                        Adaptive = adaptive,
                    };

                case GradientColorMap grad:
                    return new ColorThemeData
                    {
                        Name = name,
                        Category = category,
                        Description = description,
                        MaxRecommendedZoom = maxZoomField,
                        Kind = ColorThemeKind.Gradient,
                        InSetColor = InSetFromMap(map),
                        OutOfBoundsColor = OutOfBoundsFromMap(map),   // #615
                        InterpolationSpace = grad.ExportInterpolationSpace,
                        InterpolationCurve = grad.ExportInterpolationCurve,
                        TransferFunction = grad.ExportTransferFunction,
                        TransferStrength = grad.ExportTransferStrength,
                        PaletteGamma = grad.ExportPaletteGamma,
                        SparkleStride = grad.ExportSparkleStride,
                        SparkleBoost = grad.ExportSparkleBoost,
                        SeamlessCycle = grad.ExportSeamlessCycle,
                        XorLevels = grad.ExportXorLevels,
                        XorMask = grad.ExportXorMask,
                        Stops = StopsToData(grad.ExportStops),
                        Brightness = bright,
                        Contrast = contrast,
                        Adaptive = adaptive,
                    };

                default:
                    // Algorithmic themes (HSV, Bernstein, etc.) are pure code
                    // with no exposed parameter surface — nothing meaningful to
                    // export.
                    return null;
            }
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        /// <summary>Snapshots a runtime map's in-set colour back into an
        /// <see cref="InSetColorData"/> so an edited interior (colour + alpha, F10
        /// / #96) round-trips through Export. Returns null for the default opaque
        /// black so themes without an override serialise byte-for-byte as before
        /// (an opaque-black override collapses to the identical default).</summary>
        private static InSetColorData? InSetFromMap(IColorMap map)
        {
            uint c = map.InSetColor;
            if (c == 0xFF000000u) return null;   // default → no override
            return new InSetColorData(
                (byte)((c >> 16) & 0xFF),
                (byte)((c >> 8) & 0xFF),
                (byte)(c & 0xFF))
            {
                A = (byte)((c >> 24) & 0xFF),
            };
        }

        /// <summary>#615 — snapshots a runtime map's out-of-bounds surround colour
        /// back into an <see cref="InSetColorData"/> carrier so an edited surround
        /// round-trips through Export. Returns null when the map has no override
        /// (byte-identical serialisation for themes that don't use it).</summary>
        private static InSetColorData? OutOfBoundsFromMap(IColorMap map)
        {
            if (map.OutOfBoundsColor is not uint c) return null;
            return new InSetColorData(
                (byte)((c >> 16) & 0xFF),
                (byte)((c >> 8) & 0xFF),
                (byte)(c & 0xFF))
            {
                A = (byte)((c >> 24) & 0xFF),
            };
        }

        private static List<ColorStopData> StopsToData(IReadOnlyList<ColorStop> stops)
        {
            var list = new List<ColorStopData>(stops.Count);
            // FromColorStop replaces the old `new ColorStopData(stop)` ctor;
            // the DTO moved to FracturingFog.Abstractions and the ColorStop
            // interop helpers now live as extension methods.
            foreach (var s in stops) list.Add(ColorStopDataExtensions.FromColorStop(s));
            return list;
        }

        /// <summary>
        /// Samples the PBR material function at fine intervals and groups
        /// consecutive identical (metal, roughness) results into bands.
        /// </summary>
        private static List<PbrMaterialBandData> SampleMaterialBands(PbrGradient3DBase pbr)
        {
            const int samples = 50;          // every 0.02 across [0,1]
            const float epsilon = 1e-4f;

            var bands = new List<PbrMaterialBandData>();
            float prevMetal = float.NaN, prevRough = float.NaN;

            for (int i = 0; i <= samples; i++)
            {
                float t = (float)i / samples;
                var mat = pbr.ExportMaterial(t);

                bool changed = bands.Count == 0
                            || MathF.Abs(mat.Metalness - prevMetal) > epsilon
                            || MathF.Abs(mat.Roughness - prevRough) > epsilon;

                if (changed)
                {
                    bands.Add(new PbrMaterialBandData
                    {
                        UpperT = t,                // tightened below
                        Metal = mat.Metalness,
                        Roughness = mat.Roughness,
                    });
                    prevMetal = mat.Metalness;
                    prevRough = mat.Roughness;
                }
                else if (bands.Count > 0)
                {
                    bands[^1].UpperT = t;            // extend current band
                }
            }

            // Ensure the last band acts as a catch-all.
            if (bands.Count > 0) bands[^1].UpperT = 1.0f;
            return bands;
        }
    }

    // =========================================================================
    // 1. Linear gradient
    // =========================================================================

    public sealed class DataDrivenGradient : GradientColorMap, IColorMap, INamedColorMap, IThemePostFx
    {
        public string DisplayName { get; }
        public string DisplayCategory { get; }
        public string DisplayDescription { get; }
        public double DisplayMaxRecommendedZoom { get; }

        public int? ThemeBrightness { get; }
        public int? ThemeContrast { get; }
        public int? ThemeAdaptive { get; }

        private readonly uint _inSetColor;
        uint IColorMap.InSetColor => _inSetColor;

        // #615 Phase 1 — optional beyond-escape-radius surround colour. Null ⇒
        // paint the escape gradient as before (byte-identical).
        private readonly uint? _oobColor;
        uint? IColorMap.OutOfBoundsColor => _oobColor;

        public DataDrivenGradient(ColorThemeData data)
        {
            DisplayName = data.Name;
            DisplayCategory = data.Category;
            DisplayDescription = data.Description;
            DisplayMaxRecommendedZoom = data.MaxRecommendedZoom ?? double.PositiveInfinity;
            ThemeBrightness = data.Brightness;
            ThemeContrast = data.Contrast;
            ThemeAdaptive = data.Adaptive;
            _inSetColor = data.InSetColor?.ToPackedArgb() ?? 0xFF000000u;
            _oobColor = data.OutOfBoundsColor?.ToPackedArgb();   // #615 null ⇒ no override
            InterpolationSpace = data.InterpolationSpace;
            InterpCurve = data.InterpolationCurve;
            Transfer = data.TransferFunction;
            TransferStrength = data.TransferStrength;
            PaletteGamma = data.PaletteGamma;
            SparkleStride = data.SparkleStride;
            SparkleBoost = data.SparkleBoost;
            SeamlessCycle = data.SeamlessCycle;
            XorLevels = data.XorLevels;
            XorMask = data.XorMask;
            foreach (var s in data.Stops)
                Stops.Add(s.ToColorStop());
        }
    }

    // =========================================================================
    // 1b. Prime bands (#1634)
    // =========================================================================

    /// <summary>
    /// Editable form of the built-in Prime Escape (Gold-Cyan) (#1486): an escape
    /// count n that is prime gets a flat colour by class (<see cref="PrimeBandModulus"/>),
    /// every other count the theme's gradient (at smooth / MaxIterations, as the
    /// Gradient kind) dimmed by <c>PrimeCompositeDim</c>. Needs the true escape count,
    /// so it is <see cref="IColorMapHandlesInSet"/> like the built-in; calculators that
    /// only pass maxIter fall back to n = floor(smooth). Primality: the built-in's
    /// exact trial division.
    /// </summary>
    public sealed class DataDrivenPrimeBands : GradientColorMap, IColorMap, IColorMapHandlesInSet, INamedColorMap, IThemePostFx, ICategoryTheme
    {
        public string DisplayName { get; }
        public string DisplayCategory { get; }
        public string DisplayDescription { get; }
        public double DisplayMaxRecommendedZoom { get; }

        public int? ThemeBrightness { get; }
        public int? ThemeContrast { get; }
        public int? ThemeAdaptive { get; }

        private readonly uint _inSetColor;
        uint IColorMap.InSetColor => _inSetColor;
        private readonly uint? _oobColor;
        uint? IColorMap.OutOfBoundsColor => _oobColor;

        private readonly uint _colorA, _colorB, _colorSpecial;
        private uint?[]? _over;   // #2267 — PrimeBandColors: A, B, special
        public InSetColorData? ExportColorA { get; }
        public InSetColorData? ExportColorB { get; }
        public InSetColorData? ExportColorSpecial { get; }
        public float ExportCompositeDim { get; }
        public PrimeBandModulus ExportModulus { get; }

        public DataDrivenPrimeBands(ColorThemeData data)
        {
            DisplayName = data.Name;
            DisplayCategory = data.Category;
            DisplayDescription = data.Description;
            DisplayMaxRecommendedZoom = data.MaxRecommendedZoom ?? double.PositiveInfinity;
            ThemeBrightness = data.Brightness;
            ThemeContrast = data.Contrast;
            ThemeAdaptive = data.Adaptive;
            _inSetColor = data.InSetColor?.ToPackedArgb() ?? 0xFF000000u;
            _oobColor = data.OutOfBoundsColor?.ToPackedArgb();
            ExportColorA = data.PrimeColorA; ExportColorB = data.PrimeColorB; ExportColorSpecial = data.PrimeColorSpecial;
            ExportCompositeDim = Math.Clamp(data.PrimeCompositeDim, 0f, 1f);
            ExportModulus = data.PrimeModulus;
            _colorA = data.PrimeColorA?.ToPackedArgb() ?? PrimeEscapeGoldCyanMap.ColorFor(5, 5f);
            _colorB = data.PrimeColorB?.ToPackedArgb() ?? PrimeEscapeGoldCyanMap.ColorFor(3, 3f);
            _colorSpecial = data.PrimeColorSpecial?.ToPackedArgb() ?? PrimeEscapeGoldCyanMap.ColorFor(2, 2f);
            InterpolationSpace = data.InterpolationSpace;
            InterpCurve = data.InterpolationCurve;
            Transfer = data.TransferFunction;
            TransferStrength = data.TransferStrength;
            PaletteGamma = data.PaletteGamma;
            SparkleStride = data.SparkleStride;
            SparkleBoost = data.SparkleBoost;
            SeamlessCycle = data.SeamlessCycle;
            XorLevels = data.XorLevels;
            XorMask = data.XorMask;
            foreach (var s in data.Stops)
                Stops.Add(s.ToColorStop());
        }

        /// <summary>Which class prime <paramref name="n"/> falls in: 0 = special, 1 = A, 2 = B.</summary>
        public static int PrimeClass(int n, PrimeBandModulus mod) => mod switch
        {
            PrimeBandModulus.Mod4 => n == 2 ? 0 : (n & 3) == 1 ? 1 : 2,
            PrimeBandModulus.Mod6 => n is 2 or 3 ? 0 : n % 6 == 1 ? 1 : 2,
            _ => n == 2 ? 0 : 1,
        };

        // #2267 — categories in PrimeBandColors order: 0 = class A, 1 = class B, 2 = special.
        public ICategoryTheme WithCategoryColours(in ThemeCategoryColours c)
        {
            var list = UserSystemFatePalette.ParseList(c.Prime);
            if (!list.Any(e => e != null)) return this;
            var own = (DataDrivenPrimeBands)MemberwiseClone();
            own._over = list;
            return own;
        }

        public string CategoryKey => nameof(FractalParameters.PrimeBandColors);
        public string CategoryName(int k) => (ExportModulus, k) switch
        {
            (PrimeBandModulus.Mod4, 0) => "primes 1 mod 4",
            (PrimeBandModulus.Mod4, 1) => "primes 3 mod 4",
            (PrimeBandModulus.Mod6, 0) => "primes 1 mod 6",
            (PrimeBandModulus.Mod6, 1) => "primes 5 mod 6",
            (PrimeBandModulus.Mod6, _) => "2 and 3",
            (_, 0) => "odd primes",
            (_, 1) => "(unused)",
            _ => "2",
        };
        public bool IsCustom(int k) => _over is { } o && k >= 0 && k < o.Length && o[k] != null;
        public uint CategoryColour(int k) => IsCustom(k) ? _over![k]!.Value : k switch { 0 => _colorA, 1 => _colorB, _ => _colorSpecial };
        public int CategoryOf(int n) => n < 0 || !PrimeEscapeGoldCyanMap.IsPrime((uint)n) ? -1
            : PrimeClass(n, ExportModulus) switch { 0 => 2, 1 => 0, _ => 1 };

        public override int Map(float smooth, float distance, int iterations)
        {
            int n;
            if (iterations >= MaxIterations)
            {
                if (!(smooth > 0f)) return unchecked((int)_inSetColor);   // in-set sentinel
                n = (int)MathF.Floor(smooth);                              // calculator passed maxIter
            }
            else n = iterations;

            if (n >= 0 && PrimeEscapeGoldCyanMap.IsPrime((uint)n))
                return unchecked((int)CategoryColour(CategoryOf(n)));

            uint g = unchecked((uint)base.Map(smooth, distance, MaxIterations));
            float k = ExportCompositeDim;
            uint r = (uint)(((g >> 16) & 0xFF) * k + 0.5f), gg = (uint)(((g >> 8) & 0xFF) * k + 0.5f), b = (uint)((g & 0xFF) * k + 0.5f);
            return unchecked((int)((g & 0xFF000000u) | (r << 16) | (gg << 8) | b));
        }
    }

    // =========================================================================
    // 2. Cycling gradient
    // =========================================================================

    public sealed class DataDrivenCyclingGradient : CyclingGradientColorMap, IColorMap, INamedColorMap, IThemePostFx
    {
        public string DisplayName { get; }
        public string DisplayCategory { get; }
        public string DisplayDescription { get; }
        public double DisplayMaxRecommendedZoom { get; }

        public int? ThemeBrightness { get; }
        public int? ThemeContrast { get; }
        public int? ThemeAdaptive { get; }

        private readonly float _cycleSpeed;
        protected override float CycleSpeed => _cycleSpeed;

        private readonly uint _inSetColor;
        uint IColorMap.InSetColor => _inSetColor;

        // #615 Phase 1 — optional beyond-escape-radius surround colour. Null ⇒
        // paint the escape gradient as before (byte-identical).
        private readonly uint? _oobColor;
        uint? IColorMap.OutOfBoundsColor => _oobColor;

        public DataDrivenCyclingGradient(ColorThemeData data)
        {
            DisplayName = data.Name;
            DisplayCategory = data.Category;
            DisplayDescription = data.Description;
            DisplayMaxRecommendedZoom = data.MaxRecommendedZoom ?? double.PositiveInfinity;
            ThemeBrightness = data.Brightness;
            ThemeContrast = data.Contrast;
            ThemeAdaptive = data.Adaptive;
            _cycleSpeed = data.CycleSpeed;
            _inSetColor = data.InSetColor?.ToPackedArgb() ?? 0xFF000000u;
            _oobColor = data.OutOfBoundsColor?.ToPackedArgb();   // #615 null ⇒ no override
            InterpolationSpace = data.InterpolationSpace;
            InterpCurve = data.InterpolationCurve;
            Transfer = data.TransferFunction;
            TransferStrength = data.TransferStrength;
            PaletteGamma = data.PaletteGamma;
            SparkleStride = data.SparkleStride;
            SparkleBoost = data.SparkleBoost;
            SeamlessCycle = data.SeamlessCycle;
            XorLevels = data.XorLevels;
            XorMask = data.XorMask;
            ColorOffset = data.ColorOffset;
            ColorDensity = data.ColorDensity;
            CycleWrap = data.WrapMode;
            CycleScale = data.ScaleMode;   // #1590
            foreach (var s in data.Stops)
                Stops.Add(s.ToColorStop());
        }
    }

    // =========================================================================
    // 3. Phong 3D
    // =========================================================================

    public sealed class DataDrivenPhong3D : GradientPhong3DBase, IColorMap, INamedColorMap, IThemePostFx
    {
        public string DisplayName { get; }
        public string DisplayCategory { get; }
        public string DisplayDescription { get; }
        public double DisplayMaxRecommendedZoom { get; }

        public int? ThemeBrightness { get; }
        public int? ThemeContrast { get; }
        public int? ThemeAdaptive { get; }

        private readonly float _cycleSpeed, _steepness, _ambient;
        private readonly float _keySpecScale, _fillSpecScale, _fillDiffScale;
        private readonly float _rimSpecScale, _rimDiffScale;

        protected override float CycleSpeed => _cycleSpeed;
        protected override float Steepness => _steepness;
        protected override float Ambient => _ambient;
        protected override float KeySpecScale => _keySpecScale;
        protected override float FillSpecScale => _fillSpecScale;
        protected override float FillDiffScale => _fillDiffScale;
        protected override float RimSpecScale => _rimSpecScale;
        protected override float RimDiffScale => _rimDiffScale;

        private readonly uint _inSetColor;
        uint IColorMap.InSetColor => _inSetColor;

        // #615 Phase 1 — optional beyond-escape-radius surround colour. Null ⇒
        // paint the escape gradient as before (byte-identical).
        private readonly uint? _oobColor;
        uint? IColorMap.OutOfBoundsColor => _oobColor;

        public DataDrivenPhong3D(ColorThemeData data)
        {
            DisplayName = data.Name;
            DisplayCategory = data.Category;
            DisplayDescription = data.Description;
            DisplayMaxRecommendedZoom = data.MaxRecommendedZoom ?? double.PositiveInfinity;
            ThemeBrightness = data.Brightness;
            ThemeContrast = data.Contrast;
            ThemeAdaptive = data.Adaptive;

            _cycleSpeed = data.CycleSpeed;
            _steepness = data.Steepness;
            _ambient = data.Ambient;
            _keySpecScale = data.KeySpecScale;
            _fillSpecScale = data.FillSpecScale;
            _fillDiffScale = data.FillDiffScale;
            _rimSpecScale = data.RimSpecScale;
            _rimDiffScale = data.RimDiffScale;
            _inSetColor = data.InSetColor?.ToPackedArgb() ?? 0xFF000000u;
            _oobColor = data.OutOfBoundsColor?.ToPackedArgb();   // #615 null ⇒ no override
            InterpolationSpace = data.InterpolationSpace;
            InterpCurve = data.InterpolationCurve;
            Transfer = data.TransferFunction;
            TransferStrength = data.TransferStrength;
            PaletteGamma = data.PaletteGamma;
            SparkleStride = data.SparkleStride;
            SparkleBoost = data.SparkleBoost;
            SeamlessCycle = data.SeamlessCycle;
            XorLevels = data.XorLevels;
            XorMask = data.XorMask;
            ColorOffset = data.ColorOffset;
            ColorDensity = data.ColorDensity;
            CycleWrap = data.WrapMode;
            CycleScale = data.ScaleMode;   // #1590

            foreach (var s in data.Stops)
                Stops.Add(s.ToColorStop());

            KeyLight = (data.KeyLight ?? DefaultKey()).ToLightSource();
            FillLight = (data.FillLight ?? DefaultFill()).ToLightSource();
            if (data.RimLight != null)
            {
                RimLight = data.RimLight.ToLightSource();
                UseRimLight = true;
            }
        }

        private static LightSourceData DefaultKey() => new()
        {
            Lx = -0.5f,
            Ly = 0.7f,
            Lz = 0.6f,
            DiffR = 1f,
            DiffG = 1f,
            DiffB = 1f,
            SpecR = 1f,
            SpecG = 1f,
            SpecB = 1f,
            Shininess = 64f,
        };

        private static LightSourceData DefaultFill() => new()
        {
            Lx = 0.6f,
            Ly = -0.4f,
            Lz = 0.5f,
            DiffR = 0.4f,
            DiffG = 0.4f,
            DiffB = 0.5f,
            SpecR = 0.3f,
            SpecG = 0.3f,
            SpecB = 0.4f,
            Shininess = 32f,
        };
    }

    // =========================================================================
    // 4. PBR 3D
    // =========================================================================

    public sealed class DataDrivenPbr3D : PbrGradient3DBase, IColorMap, INamedColorMap, IThemePostFx
    {
        public string DisplayName { get; }
        public string DisplayCategory { get; }
        public string DisplayDescription { get; }
        public double DisplayMaxRecommendedZoom { get; }

        public int? ThemeBrightness { get; }
        public int? ThemeContrast { get; }
        public int? ThemeAdaptive { get; }

        private readonly float _cycleSpeed, _steepness, _ambient;
        private readonly PbrLightingMode _lightingMode;
        private readonly float _glowExp, _glowScale;
        private readonly PbrMaterialBandData[] _bands;

        protected override float CycleSpeed => _cycleSpeed;
        protected override float Steepness => _steepness;
        protected override float Ambient => _ambient;
        protected override PbrLightingMode LightingMode => _lightingMode;

        private readonly uint _inSetColor;
        uint IColorMap.InSetColor => _inSetColor;

        // #615 Phase 1 — optional beyond-escape-radius surround colour. Null ⇒
        // paint the escape gradient as before (byte-identical).
        private readonly uint? _oobColor;
        uint? IColorMap.OutOfBoundsColor => _oobColor;

        public DataDrivenPbr3D(ColorThemeData data)
        {
            DisplayName = data.Name;
            DisplayCategory = data.Category;
            DisplayDescription = data.Description;
            DisplayMaxRecommendedZoom = data.MaxRecommendedZoom ?? double.PositiveInfinity;
            ThemeBrightness = data.Brightness;
            ThemeContrast = data.Contrast;
            ThemeAdaptive = data.Adaptive;

            _cycleSpeed = data.CycleSpeed;
            _steepness = data.Steepness;
            _ambient = data.Ambient;
            _lightingMode = data.PbrLightingMode;
            _glowExp = data.GlowBoostExponent;
            _glowScale = data.GlowBoostScale;
            _inSetColor = data.InSetColor?.ToPackedArgb() ?? 0xFF000000u;
            _oobColor = data.OutOfBoundsColor?.ToPackedArgb();   // #615 null ⇒ no override
            InterpolationSpace = data.InterpolationSpace;
            InterpCurve = data.InterpolationCurve;
            Transfer = data.TransferFunction;
            TransferStrength = data.TransferStrength;
            PaletteGamma = data.PaletteGamma;
            SparkleStride = data.SparkleStride;
            SparkleBoost = data.SparkleBoost;
            SeamlessCycle = data.SeamlessCycle;
            XorLevels = data.XorLevels;
            XorMask = data.XorMask;
            ColorOffset = data.ColorOffset;
            ColorDensity = data.ColorDensity;
            CycleWrap = data.WrapMode;
            CycleScale = data.ScaleMode;   // #1590
            _bands = (data.MaterialBands?.Count ?? 0) > 0
                                ? data.MaterialBands!.ToArray()
                                : new[]
                                  {
                                      new PbrMaterialBandData
                                      {
                                          UpperT = 1.0f,
                                          Metal = 0.0f,
                                          Roughness = 0.7f,
                                      }
                                  };

            foreach (var s in data.Stops)
                Stops.Add(s.ToColorStop());

            KeyLight = (data.KeyLight ?? DefaultKey()).ToLightSource();
            FillLight = (data.FillLight ?? DefaultFill()).ToLightSource();
            if (data.RimLight != null)
            {
                RimLight = data.RimLight.ToLightSource();
                UseRimLight = true;
            }
        }

        protected override float GlowBoost(float t)
            => _glowScale <= 0f ? 0f : _glowScale * MathF.Pow(t, _glowExp);

        protected override PbrMaterial BuildMaterial(float t, float r, float g, float b)
        {
            // First band whose UpperT exceeds t wins; final band acts as catch-all.
            for (int i = 0; i < _bands.Length - 1; i++)
            {
                if (t < _bands[i].UpperT)
                    return new PbrMaterial(r, g, b, _bands[i].Metal, _bands[i].Roughness);
            }
            var last = _bands[^1];
            return new PbrMaterial(r, g, b, last.Metal, last.Roughness);
        }

        private static LightSourceData DefaultKey() => new()
        {
            Lx = -0.5f,
            Ly = 0.7f,
            Lz = 0.7f,
            DiffR = 1.2f,
            DiffG = 1.2f,
            DiffB = 1.3f,
            SpecR = 0f,
            SpecG = 0f,
            SpecB = 0f,
            Shininess = 1f,
        };

        private static LightSourceData DefaultFill() => new()
        {
            Lx = 0.6f,
            Ly = -0.4f,
            Lz = 0.5f,
            DiffR = 0.3f,
            DiffG = 0.4f,
            DiffB = 0.6f,
            SpecR = 0f,
            SpecG = 0f,
            SpecB = 0f,
            Shininess = 1f,
        };
    }

    // =========================================================================
    // 5. Orbit Trap (F13 / #589)
    // =========================================================================

    /// <summary>
    /// Data-driven orbit-trap theme.  Reuses the whole gradient stack
    /// (<see cref="OrbitTrapPowerBaseMap"/> : <see cref="GradientColorMap"/>) and
    /// **delegates the per-iteration distance measurement** to the built-in trap
    /// sampler for the chosen <see cref="OrbitTrapShape"/> — so no shape maths is
    /// duplicated.  The gradient (this theme's own stops + the F1-F9 knobs) maps
    /// the running minimum trap distance through the tunable
    /// <see cref="TrapScale"/> / <see cref="TrapPower"/> response.
    /// </summary>
    // Re-list IOrbitAwareColorMap (already implemented by the base) so this
    // type's public WantsInteriorColor re-implements the interface's default
    // member — otherwise the base's default (false) wins and F14 never engages.
    public sealed class DataDrivenOrbitTrap : OrbitTrapPowerBaseMap, IOrbitAwareColorMap, INamedColorMap, IThemePostFx
    {
        public string DisplayName { get; }
        public string DisplayCategory { get; }
        public string DisplayDescription { get; }
        public double DisplayMaxRecommendedZoom { get; }

        public int? ThemeBrightness { get; }
        public int? ThemeContrast { get; }
        public int? ThemeAdaptive { get; }

        private readonly OrbitTrapBaseMap _shape;
        private readonly float _trapScale, _trapPower;
        private readonly bool _colorInterior;
        private readonly uint _inSetColor;

        /// <summary>Selected trap shape (exported for round-trip).</summary>
        public OrbitTrapShape Shape { get; }
        public float ExportTrapScale => _trapScale;
        public float ExportTrapPower => _trapPower;
        public bool ExportColorInterior => _colorInterior;
        // #1634 — GaussianPrime shape settings (round-trip).
        public float ExportGaussianLatticeScale { get; }
        public int ExportGaussianTailBlock { get; }
        public bool ExportGaussianInteriorHits { get; }

        protected override float TrapScale => _trapScale;
        protected override float TrapPower => _trapPower;

        // F14 — theme-driven interior orbit colouring (implements the
        // IOrbitAwareColorMap default member).
        public bool WantsInteriorColor => _colorInterior;

        uint IColorMap.InSetColor => _inSetColor;

        // #615 Phase 1 — optional beyond-escape-radius surround colour.
        private readonly uint? _oobColor;
        uint? IColorMap.OutOfBoundsColor => _oobColor;

        public DataDrivenOrbitTrap(ColorThemeData data)
        {
            DisplayName = data.Name;
            DisplayCategory = data.Category;
            DisplayDescription = data.Description;
            DisplayMaxRecommendedZoom = data.MaxRecommendedZoom ?? double.PositiveInfinity;
            ThemeBrightness = data.Brightness;
            ThemeContrast = data.Contrast;
            ThemeAdaptive = data.Adaptive;

            Shape = data.TrapShape;
            _trapScale = data.TrapScale > 0f ? data.TrapScale : 2f;
            _trapPower = data.TrapPower > 0f ? data.TrapPower : 0.35f;
            _colorInterior = data.ColorInterior;
            ExportGaussianLatticeScale = data.GaussianLatticeScale > 0f ? data.GaussianLatticeScale : 6f;
            ExportGaussianTailBlock = Math.Max(0, data.GaussianTailBlock);
            ExportGaussianInteriorHits = data.GaussianInteriorHits;
            _shape = data.TrapShape == OrbitTrapShape.GaussianPrime   // #1634 — tunable sampler
                ? new OrbitTrapGaussianPrimeMap(ExportGaussianLatticeScale, ExportGaussianTailBlock, ExportGaussianInteriorHits)
                : ShapeImpl(data.TrapShape);
            _inSetColor = data.InSetColor?.ToPackedArgb() ?? 0xFF000000u;
            _oobColor = data.OutOfBoundsColor?.ToPackedArgb();   // #615 null ⇒ no override

            InterpolationSpace = data.InterpolationSpace;
            InterpCurve = data.InterpolationCurve;
            Transfer = data.TransferFunction;
            TransferStrength = data.TransferStrength;
            PaletteGamma = data.PaletteGamma;
            SparkleStride = data.SparkleStride;
            SparkleBoost = data.SparkleBoost;
            SeamlessCycle = data.SeamlessCycle;
            XorLevels = data.XorLevels;
            XorMask = data.XorMask;
            foreach (var s in data.Stops)
                Stops.Add(s.ToColorStop());
        }

        // Delegate the orbit hooks to the shape sampler; MapWithOrbit is
        // inherited from OrbitTrapPowerBaseMap and maps acc.TrapMin through this
        // theme's own gradient + TrapScale/TrapPower.
        public override void InitOrbit(out OrbitAccumulator acc) => _shape.InitOrbit(out acc);

        public override void Sample(ref OrbitAccumulator acc,
                                    double zr, double zi, double cr, double ci, int iter)
            => _shape.Sample(ref acc, zr, zi, cr, ci, iter);

        // #1634 — GaussianPrime with interior hits: in-set pixels map the cycle's
        // Gaussian-prime hit fraction (the built-in Gaussian Prime Hits) instead of the
        // trap distance. A full hit share sits at the gradient start, where a trap
        // distance of 0 (the orbit on a prime) also maps. Otherwise the interface default.
        public int MapInteriorWithOrbit(int iterations, in OrbitAccumulator acc)
            => Shape == OrbitTrapShape.GaussianPrime && ExportGaussianInteriorHits
                ? MapNormalized(1f - GaussianPrimeHitsMap.HitFraction(acc), 0f)
                : MapWithOrbit(0f, 0f, iterations, 0f, 0f, in acc);

        /// <summary>Maps a trap shape to the built-in sampler that measures it.
        /// Only single-channel (TrapMin) shapes are exposed — the bespoke
        /// two-channel maps (Pickover / Biomorph) carry their own MapWithOrbit
        /// and are not data-driven here. Internal so the ColorGen `trap` input
        /// (#611) reuses the same factory — one source of truth for shape→SDF.</summary>
        internal static OrbitTrapBaseMap ShapeImpl(OrbitTrapShape shape) => shape switch
        {
            OrbitTrapShape.Point         => new OrbitTrapPointMap(),
            OrbitTrapShape.Cross         => new OrbitTrapCrossMap(),
            OrbitTrapShape.Circle        => new OrbitTrapCircleMap(),
            OrbitTrapShape.Line          => new OrbitTrapLineMap(),
            OrbitTrapShape.Star          => new OrbitTrapStarMap(),
            OrbitTrapShape.Square        => new OrbitTrapSquareMap(),
            OrbitTrapShape.Ring          => new OrbitTrapRingMap(),
            OrbitTrapShape.Hyperbola     => new OrbitTrapHyperbolaMap(),
            OrbitTrapShape.Lemniscate    => new OrbitTrapLemniscateMap(),
            OrbitTrapShape.Cardioid      => new OrbitTrapCardioidMap(),
            OrbitTrapShape.DiagonalCross => new OrbitTrapDiagonalCrossMap(),
            OrbitTrapShape.Triangle      => new OrbitTrapTriangleMap(),
            OrbitTrapShape.Hexagon       => new OrbitTrapHexagonMap(),
            OrbitTrapShape.Heart         => new OrbitTrapHeartMap(),
            OrbitTrapShape.SineWave      => new OrbitTrapSineWaveMap(),
            OrbitTrapShape.Concentric    => new OrbitTrapConcentricMap(),
            OrbitTrapShape.Grid          => new OrbitTrapGridMap(),
            OrbitTrapShape.Pinwheel      => new OrbitTrapPinwheelMap(),
            OrbitTrapShape.PolarRose     => new OrbitTrapPolarRoseMap(),
            OrbitTrapShape.GaussianPrime => new OrbitTrapGaussianPrimeMap(),   // #1634 — built-in defaults
            _                            => new OrbitTrapPointMap(),
        };
    }

    // =========================================================================
    // 6. Categorical billiard / scatter (#630)
    // =========================================================================

    /// <summary>
    /// User-authored categorical colouring for the chaotic-billiard scatterer
    /// (#630). Unlike the gradient-derived data-driven maps this is standalone:
    /// the billiard outcome is a categorical escape-gate id plus two continuous
    /// secondaries (bounce count, path length), routed through
    /// <see cref="IBilliardColorMap.MapBilliard"/> — the same contract the
    /// built-in <c>BilliardThemes</c> use. The authored theme reuses the theme
    /// <see cref="ColorThemeData.Stops"/> as the per-gate palette (index = gate),
    /// <see cref="ColorThemeData.InSetColor"/> as the trapped colour, and
    /// <see cref="ColorThemeData.BilliardDrive"/> as the secondary modulation.
    /// </summary>
    public sealed class DataDrivenBilliard : IBilliardColorMap, INamedColorMap, IThemePostFx
    {
        public string DisplayName { get; }
        public string DisplayCategory { get; }
        public string DisplayDescription { get; }
        public double DisplayMaxRecommendedZoom { get; }

        public int? ThemeBrightness { get; }
        public int? ThemeContrast { get; }
        public int? ThemeAdaptive { get; }

        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; } = 256;

        /// <summary>Secondary modulation (exposed for Export round-trip).</summary>
        public BilliardDrive Drive { get; }

        // Per-gate palette (packed 0xAARRGGBB) in stop order, the trapped colour,
        // a 256-entry gradient LUT (PathLength drive + non-billiard fallback), and
        // the source stop list for Export.
        private readonly int[] _gate;
        private readonly uint _trapped;
        private readonly int[] _lut;
        private readonly List<ColorStopData> _stops;

        uint IColorMap.InSetColor => _trapped;

        /// <summary>Source stops, copied, so Export can round-trip the palette.</summary>
        public List<ColorStopData> ExportStops
        {
            get
            {
                var copy = new List<ColorStopData>(_stops.Count);
                foreach (var s in _stops)
                    copy.Add(new ColorStopData { Position = s.Position, R = s.R, G = s.G, B = s.B, A = s.A, Midpoint = s.Midpoint });
                return copy;
            }
        }

        public DataDrivenBilliard(ColorThemeData data)
        {
            DisplayName = data.Name;
            DisplayCategory = data.Category;
            DisplayDescription = data.Description;
            DisplayMaxRecommendedZoom = data.MaxRecommendedZoom ?? double.PositiveInfinity;
            ThemeBrightness = data.Brightness;
            ThemeContrast = data.Contrast;
            ThemeAdaptive = data.Adaptive;
            Drive = data.BilliardDrive;
            _trapped = data.InSetColor?.ToPackedArgb() ?? 0xFF000000u;

            _stops = new List<ColorStopData>(data.Stops ?? new List<ColorStopData>());
            // Gate palette follows stop position order (BuildDef sorts on save).
            _stops.Sort((a, b) => a.Position.CompareTo(b.Position));

            int n = Math.Max(1, _stops.Count);
            _gate = new int[n];
            for (int i = 0; i < _stops.Count; i++)
            {
                var s = _stops[i];
                _gate[i] = unchecked((int)(((uint)s.A << 24) | ((uint)s.R << 16) | ((uint)s.G << 8) | s.B));
            }
            if (_stops.Count == 0) _gate[0] = unchecked((int)0xFF808080u);

            _lut = BuildLut(_stops);
        }

        // Non-billiard fallback (e.g. the editor swatch preview) — sample the
        // palette as a gradient so the theme still shows something defensible.
        public int Map(float smooth, float distance, int iterations)
        {
            float t = iterations > 0 ? smooth / iterations : 0f;
            t = Math.Clamp(t, 0f, 0.999999f);
            return _lut[(int)(t * 256) & 255];
        }

        public int MapBilliard(int gateId, int gateCount, int bounces, int maxBounces, float pathLength)
        {
            if (gateId < 0) return unchecked((int)_trapped);   // trapped set

            int n = _gate.Length;
            switch (Drive)
            {
                case BilliardDrive.PathLength:
                {
                    float t = Math.Clamp(pathLength, 0f, 0.999999f);
                    return _lut[(int)(t * 256) & 255];
                }
                case BilliardDrive.BounceCyclic:
                    return _gate[((bounces % n) + n) % n];
                case BilliardDrive.BounceShade:
                {
                    int baseCol = _gate[gateId % n];
                    float shade = 1f - MathF.Min(MathF.Log2(bounces + 1) / 8f, 0.8f);
                    return BilliardColorHelper.Shade(baseCol, shade);
                }
                default: // Flat
                    return _gate[gateId % n];
            }
        }

        // Builds a 256-entry sRGB gradient LUT from the (position-sorted) stops.
        private static int[] BuildLut(List<ColorStopData> stops)
        {
            var lut = new int[256];
            if (stops.Count == 0)
            {
                for (int i = 0; i < 256; i++) lut[i] = unchecked((int)0xFF808080u);
                return lut;
            }
            if (stops.Count == 1)
            {
                int c = unchecked((int)(0xFF000000u | ((uint)stops[0].R << 16) | ((uint)stops[0].G << 8) | stops[0].B));
                for (int i = 0; i < 256; i++) lut[i] = c;
                return lut;
            }
            for (int i = 0; i < 256; i++)
            {
                float t = i / 255f;
                // Find the segment [a,b] with a.Position <= t <= b.Position.
                ColorStopData a = stops[0], b = stops[^1];
                for (int k = 0; k < stops.Count - 1; k++)
                {
                    if (t >= stops[k].Position && t <= stops[k + 1].Position)
                    {
                        a = stops[k]; b = stops[k + 1]; break;
                    }
                    if (t < stops[0].Position) { a = b = stops[0]; break; }
                    if (t > stops[^1].Position) { a = b = stops[^1]; break; }
                }
                float span = b.Position - a.Position;
                float f = span > 1e-6f ? (t - a.Position) / span : 0f;
                f = Math.Clamp(f, 0f, 1f);
                byte r = (byte)(a.R + (b.R - a.R) * f);
                byte g = (byte)(a.G + (b.G - a.G) * f);
                byte bl = (byte)(a.B + (b.B - a.B) * f);
                lut[i] = unchecked((int)(0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | bl));
            }
            return lut;
        }
    }
}