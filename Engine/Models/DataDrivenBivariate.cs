// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Engine/Models/DataDrivenBivariate.cs (#2266, epic #2159 C6)
//
// The Bivariate theme kind: Dual Orbit's two-channel colouring (#1122) for every family. Two channels of
// a pixel pick a colour in a 2D palette (TwoChannelColour.cs), so a second quantity shows without
// blending it into the first.
//
//   escape-time types   smooth iterations x distance estimate, or x orbit-trap distance
//   physics types       fate x time, final angle x time, final angle x energy drift
//
// One theme carries both choices, so it works whatever type is on screen. Without equalising, an
// escape-time channel x becomes x / (x + k) and a physics channel is on its own 0..1 scale already; with
// it, each channel is replaced by its rank in the frame (TwoChannelFrame), which needs a calculator that
// finishes the frame: Mandelbrot, the escape-time and transcendental Julia families and the physics
// families. Elsewhere the plain mapping is drawn.

using System;

using FracturingFog.Interefaces;

namespace FracturingFog.Models;

/// <summary>#2266 — a theme coloured by two channels (see the file header).</summary>
public class DataDrivenBivariate : GradientColorMap, ITwoChannelColorMap, IOutcomeColorMap, IBilliardColorMap,
    IColorMapDistanceUnit, INamedColorMap, IThemePostFx
{
    /// <summary>The theme of <paramref name="data"/>: orbit-aware only when it reads the orbit trap (those
    /// themes take the slower per-iteration route).</summary>
    public static DataDrivenBivariate Create(ColorThemeData data)
        => data.TwoChannelEscape == TwoChannelEscapePair.IterationsTrap ? new DataDrivenBivariateTrap(data) : new DataDrivenBivariate(data);

    // Read by reflection (ColorPalette.GetStaticFeatures): what the escape-time channels need.
    public static ColorMapFeatures Features { get; } = ColorMapFeatures.UsesSmooth | ColorMapFeatures.UsesDistance | ColorMapFeatures.GradientBased;

    public string DisplayName { get; }
    public string DisplayCategory { get; }
    public string DisplayDescription { get; }
    public double DisplayMaxRecommendedZoom { get; }
    public int? ThemeBrightness { get; }
    public int? ThemeContrast { get; }
    public int? ThemeAdaptive { get; }

    private readonly uint _inSetColor;
    private readonly uint? _oobColor;
    uint IColorMap.InSetColor => _inSetColor;
    uint? IColorMap.OutOfBoundsColor => _oobColor;

    private readonly TwoChannelPaletteMode _palette;
    private readonly TwoChannelPhysicsPair _physics;
    private readonly TwoChannelPalette.Corner _c00, _c10, _c01, _c11;
    private readonly InSetColorData? _d00, _d10, _d01, _d11;
    private readonly double _ka, _kb;
    private double _pixelScale;

    protected OrbitTrapShape Shape { get; }
    public bool Equalise { get; }
    public virtual bool SecondIsTrap => false;

    /// <summary>Trap distances are read in hundredths of a plane unit, so the default scale fits them.</summary>
    protected const double TrapUnit = 100.0;

    protected DataDrivenBivariate(ColorThemeData data)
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
        _palette = data.TwoChannelPalette;
        _physics = data.TwoChannelPhysics;
        (_d00, _d10, _d01, _d11) = (data.CornerLowLow, data.CornerHighLow, data.CornerLowHigh, data.CornerHighHigh);
        _c00 = CornerOf(_d00, TwoChannelPalette.Dark);
        _c10 = CornerOf(_d10, TwoChannelPalette.Blue);
        _c01 = CornerOf(_d01, TwoChannelPalette.Amber);
        _c11 = CornerOf(_d11, TwoChannelPalette.Light);
        _ka = Scale(data.TwoChannelScaleA);
        _kb = Scale(data.TwoChannelScaleB);
        Equalise = data.TwoChannelEqualise;
        Shape = data.TrapShape;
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
        foreach (var s in data.Stops) Stops.Add(s.ToColorStop());

        static TwoChannelPalette.Corner CornerOf(InSetColorData? c, TwoChannelPalette.Corner fallback)
            => c == null ? fallback : TwoChannelPalette.Corner.FromRgb(c.R, c.G, c.B);
        static double Scale(float k) => float.IsFinite(k) && k > 0f ? k : 6.0;
    }

    /// <summary>The kind's settings and gradient, for <see cref="DataDrivenColorThemes.Export"/>.</summary>
    internal ColorThemeData ExportChannels()
    {
        var d = new ColorThemeData
        {
            Kind = ColorThemeKind.Bivariate,
            TwoChannelPalette = _palette,
            TwoChannelEscape = SecondIsTrap ? TwoChannelEscapePair.IterationsTrap : TwoChannelEscapePair.IterationsDistance,
            TwoChannelPhysics = _physics,
            CornerLowLow = _d00, CornerHighLow = _d10, CornerLowHigh = _d01, CornerHighHigh = _d11,
            TwoChannelScaleA = (float)_ka, TwoChannelScaleB = (float)_kb, TwoChannelEqualise = Equalise,
            TrapShape = Shape,
            InterpolationSpace = ExportInterpolationSpace, InterpolationCurve = ExportInterpolationCurve,
            TransferFunction = ExportTransferFunction, TransferStrength = ExportTransferStrength,
            PaletteGamma = ExportPaletteGamma, SparkleStride = ExportSparkleStride, SparkleBoost = ExportSparkleBoost,
            SeamlessCycle = ExportSeamlessCycle, XorLevels = ExportXorLevels, XorMask = ExportXorMask,
        };
        d.Stops.Clear();
        foreach (var s in ExportStops) d.Stops.Add(ColorStopDataExtensions.FromColorStop(s));
        return d;
    }

    public override bool ColoursFromPalette => _palette != TwoChannelPaletteMode.Corners;   // #523

    /// <summary>The 2D palette at (u, v).</summary>
    public uint ColourAt(double u, double v)
    {
        if (_palette == TwoChannelPaletteMode.Corners) return TwoChannelPalette.Square(_c00, _c10, _c01, _c11, u, v);
        int max = MaxIterations;
        return TwoChannelPalette.ByLightness(unchecked((uint)base.Map((float)(Math.Clamp(u, 0, 1) * max), 0f, max)), v);
    }

    // ── escape-time types ────────────────────────────────────────────────────

    // The distance and this scale come in the same unit (#1783), so the ratio is in pixels at any depth.
    public double PixelScale { set => _pixelScale = value; }
    public bool TakesDistanceUnit => true;

    public override int Map(float smooth, float distance, int iterations)
        => EscapeColour(smooth, distance / (_pixelScale > 0 ? _pixelScale : 1e-3));

    protected int EscapeColour(double smooth, double second)
        => unchecked((int)ColourAt(Coordinate(smooth, _ka), Coordinate(second, _kb)));

    private static double Coordinate(double x, double k)
        => double.IsPositiveInfinity(x) ? 1.0 : x > 0 ? TwoChannelPalette.Saturate(x, k) : 0.0;

    // ── physics types ────────────────────────────────────────────────────────

    public OutcomeInputs Needs => OutcomeInputs.Fate | _physics switch
    {
        TwoChannelPhysicsPair.AngleEnergy => OutcomeInputs.Drift,
        TwoChannelPhysicsPair.FtleTime => OutcomeInputs.Chaos,   // #2149
        _ => 0,
    };

    /// <summary>The raw channels of an outcome. A family without a final angle (or the FTLE, #2149) uses the
    /// fate in its place, a system without an energy the time, so the pair is never half empty.</summary>
    public bool OutcomeChannels(in OutcomeSample s, out double a, out double b)
    {
        b = _physics == TwoChannelPhysicsPair.AngleEnergy && s.HasEnergy
            ? Math.Clamp(1.0 + Math.Log10(Math.Max(s.EnergyDrift, 1e-300)) / UserSystemCalculator.DriftDecades, 0.0, 1.0)
            : Math.Clamp(s.TimeNorm, 0.0, 1.0);
        if (_physics == TwoChannelPhysicsPair.FtleTime && s.HasChaos)
        {
            a = ChaosColours.Position(ChaosIndicator.Ftle, s.Ftle);
            if (!double.IsNaN(a)) return true;
        }
        if (_physics is TwoChannelPhysicsPair.AngleTime or TwoChannelPhysicsPair.AngleEnergy && s.HasAngle)
        {
            a = 1.0 - Math.Abs(2.0 * OutcomePainter.Turn(s.Angle) - 1.0);   // 0 and a full turn meet
            return true;
        }
        a = s.Fate < 0 ? 0.0 : Math.Min(1.0, (s.Fate + 0.5) / Math.Max(1, s.FateCount));
        return s.Fate >= 0;
    }

    public int MapOutcome(in OutcomeSample s)
        => unchecked((int)(OutcomeChannels(in s, out double a, out double b) ? ColourAt(a, b) : _inSetColor));

    /// <summary>The gate families (Chaotic Billiard, Wada Mirror Spheres, …): gate x path length.</summary>
    public int MapBilliard(int gateId, int gateCount, int bounces, int maxBounces, float pathLength)
        => MapOutcome(new OutcomeSample { Fate = gateId, FateCount = gateCount, Steps = bounces, TimeNorm = pathLength });
}

/// <summary>#2266 — the Bivariate theme with the orbit-trap distance as its second escape-time channel, on
/// the types that sample the orbit; the others give it the distance estimate.</summary>
public sealed class DataDrivenBivariateTrap : DataDrivenBivariate, IOrbitAwareColorMap
{
    public static new ColorMapFeatures Features { get; } = ColorMapFeatures.UsesSmooth | ColorMapFeatures.UsesOrbitTrap | ColorMapFeatures.GradientBased;

    private readonly OrbitTrapBaseMap _shape;

    internal DataDrivenBivariateTrap(ColorThemeData data) : base(data) => _shape = DataDrivenOrbitTrap.ShapeImpl(data.TrapShape);

    public override bool SecondIsTrap => true;

    public void InitOrbit(out OrbitAccumulator acc) => _shape.InitOrbit(out acc);

    public void Sample(ref OrbitAccumulator acc, double zr, double zi, double cr, double ci, int iter)
        => _shape.Sample(ref acc, zr, zi, cr, ci, iter);

    public int MapWithOrbit(float smooth, float distance, int iterations, float nx, float ny, in OrbitAccumulator acc)
        => EscapeColour(smooth, acc.TrapMin == float.MaxValue ? 0.0 : acc.TrapMin * TrapUnit);
}
