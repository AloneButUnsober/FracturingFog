// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// DualOrbitEscapeCalculator.cs (#863 / #864, epic #850)
//
// Dual-orbit escape-geometry field (#1130: the two orbits are two points of the
// Julibrot (z₀, c) space sharing their parameter; FF's contribution is colouring
// their RELATION, not the sets — Docs/Technical/DualOrbit-Coloring-RnD.md §8) (session notes
// 2026-09-17; Docs/Technical/Theoretical-Fractal-RnD.md §3.6). Per parameter-
// space sample s = (sx, sy), run TWO orbits under one shared complex-square map
// u_{n+1} = u_n² + s, differing only in initial condition:
//   • z-orbit: u0 = 0            (the critical orbit — its escape set is the
//                                 Mandelbrot set of the s-plane)
//   • c-orbit: u0 = c            (a fixed, independent seed — DECOUPLED from s)
// Capture each orbit's escape location E and smooth escape count n, then render a
// derived escape-space scalar (DualOrbitField: separation |E_c−E_z|, midpoint
// residual |M−s|, dual-orbit angle, or Δn) to the SmoothBuffer — so every 2D
// theme, ColorGen theme and Relief-3D height path colours it unchanged (the
// PrecisionFieldCalculator #628 precedent: dual TIER there, dual INIT here).
//
// Intrinsic fields (#970): E sits at radius ≥ the bailout while s sits at ≤ 2, so
// the three escape-LOCATION fields (separation / residual / angle) depend on the
// bailout radius. GreenRatio (log2 G_c/G_z = n_z − n_c) and ExternalAngleDelta
// (Böttcher angles by backward lifting) are bailout-independent.
//
// Pair accumulator (#1115, epic #1114): when pair channels are requested
// (PairChannels / a field that needs them) both orbits iterate in lockstep and
// per-iteration pair data lands in PairPlanes — see DualOrbitEscapeCalculator.Pair.cs.
// None (the default) keeps the original per-orbit path below byte-for-byte.
//
// Per-orbit layers (#979, #939): DualOrbitColorMode.PerOrbitLayers colours each
// orbit as its own layer — its own theme (DualOrbitThemeZ / DualOrbitThemeC by
// name, or injected), that theme's interior colour × InteriorAlpha and #615
// surround — then blends the c layer with the z layer (DualOrbitLayerBlend,
// per-layer opacity). The two "discs" users see are M (z bounded) with M_c ⊂ M
// (c bounded) inside it, and the exterior level sets centred on 0 (z) and −c² (c).
//
// Slice axes (#971): every view is a 2D slice of one field F(c0, s) with z0 = 0.
// DualOrbitSliceAxes picks which two of (c.x, c.y, s.x, s.y) the image spans; the
// other two come from DualOrbitCSeedX/Y and DualOrbitSX/SY. SxSy (default) is the
// parameter plane; CxCy the dynamical (Julia-type) plane; CxSx a cross-section of
// the (c.x, c.y, s.x) volume — the user's original s.x sweep stacked over c.
//
// The c-seed MUST be decoupled from s. Setting c = s makes the c-orbit the
// z-orbit advanced one step (c_n = z_{n+1}), so E_c = E_z, D ≡ 0, Δn ≡ −1 and the
// dual fields collapse to a plain Mandelbrot exterior — kept only as the labelled
// "Mandelbrot control" (DualOrbitCEqualsS). See §3.6 "Seed-decoupling degeneracy".

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Interefaces;
using FracturingFog.Models;

namespace FracturingFog;

public sealed partial class DualOrbitEscapeCalculator : IFractalCalculator, FracturingFog.Rendering.IAdaptiveAaCalculator, IHeightFieldSource, ISupportsCheapRecolor
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();

    // The derived escape-space scalar (scaled to [0, maxIter]) doubles as the
    // Relief-3D height field — unless the height is split onto its own channel
    // (#1123, DualOrbitSplitHeight; .Height.cs).
    public float[] SmoothBuffer => _heightBuf ?? _scalar;
    private float[] _scalar = Array.Empty<float>();

    public double CenterX { get; set; } = -0.5;
    public double CenterY { get; set; } = 0.0;
    public double Zoom { get; set; } = 1.0;
    public int MaxIterations { get; set; } = 256;

    public QualityPreset Quality { get; set; } = QualityPreset.Standard;
    public IColorMap ColorMap { get; set; } = new HsvPalette();

    public bool SupportsZoomPan => true;

    public FractalParameters FractalParameters { get; set; } = new();

    /// <summary>#1814 — adaptive anti-aliasing (Supersampling.AccumulateAlt): with a mask
    /// (Width × Height bytes) Calculate computes only the pixels whose byte is non-zero; the
    /// others keep their buffer contents.</summary>
    public byte[]? PixelMask { get; set; }
    public FracturingFog.Rendering.AdaptiveAa AdaptiveAa => FracturingFog.Rendering.AdaptiveAa.From(FractalParameters);
    public bool MaskExact => MaskIsExact();

    private byte[]? _aaMask;   // this frame's PixelMask, when it applies
    private bool Skip(int idx) => _aaMask != null && _aaMask[idx] == 0;

    // #1814 — a pixel's colour comes from its own two orbits, except where a pass reads the whole frame: the
    // LIC streamlines, contour lines, detections, the rank-equalised palette, and a height split onto its own
    // field (a second calculator renders that).
    private bool MaskIsExact()
    {
        var fp = FractalParameters;
        if (fp.DualOrbitLicSource != DualOrbitLicSource.Off || fp.DualOrbitSplitHeight
            || fp.DualOrbitColorMode == DualOrbitColorMode.JointEqualised) return false;
        if (fp.DualOrbitColorMode != DualOrbitColorMode.Field) return true;
        return fp.DualOrbitField != DualOrbitField.PathInterferenceDetections
            && !(fp.DualOrbitField == DualOrbitField.PathInterferenceDomain && fp.DualOrbitInterferenceContours != DomainContourMode.Off);
    }

    /// <summary>PerOrbitLayers (#979): explicit theme for the z-orbit layer. When
    /// set it wins over <c>FractalParameters.DualOrbitThemeZ</c> (host / export /
    /// test injection); null resolves the name.</summary>
    public IColorMap? LayerThemeZ { get; set; }
    /// <summary>PerOrbitLayers: explicit theme for the c-orbit layer (see
    /// <see cref="LayerThemeZ"/>).</summary>
    public IColorMap? LayerThemeC { get; set; }

    /// <summary>Layer theme names that did not resolve on the last Calculate — the
    /// main theme was used in their place (the UI surfaces a warning, #980).</summary>
    public IReadOnlyList<string> UnresolvedLayerThemes { get; private set; } = Array.Empty<string>();

    // Bailout radius (FractalParameters.DualOrbitBailout, default 128) — large for
    // a smooth continuous escape count. Snapshotted per Calculate().
    private readonly struct Bailout
    {
        public readonly double R, R2, LogR;
        public Bailout(double r) { R = r; R2 = r * r; LogR = Math.Log(r); }
    }

    public DualOrbitEscapeCalculator(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        Width = width;
        Height = height;
        ColorBuffer = new uint[width * height];
        _scalar = new float[width * height];
        _cacheKey = null;   // #981 — the orbit cache is per frame size
    }

    // One orbit's escape outcome.
    private readonly struct Orbit
    {
        public readonly bool Escaped;
        public readonly double Ex, Ey;    // escape location (u at escape)
        public readonly double SmoothN;   // continuous escape count
        public Orbit(bool escaped, double ex, double ey, double smoothN)
        { Escaped = escaped; Ex = ex; Ey = ey; SmoothN = smoothN; }
    }

    // Iterate u_{n+1} = u² + s from (u0x, u0y) to the escape radius. When
    // `args` is non-empty, arg(u_n) is recorded for every n up to the escape index
    // (the external-angle lift reads it); it needs length ≥ maxIter + 1.
    private static Orbit Run(double u0x, double u0y, double sx, double sy, int maxIter,
        in Bailout b, Span<double> args, out int escapeIndex)
    {
        double zx = u0x, zy = u0y;
        bool track = !args.IsEmpty;
        for (int n = 0; n < maxIter; n++)
        {
            if (track) args[n] = Math.Atan2(zy, zx);
            double x2 = zx * zx, y2 = zy * zy;
            double r2 = x2 + y2;
            if (r2 > b.R2)
            {
                // Continuous (fractional) escape count.
                double logZn = Math.Log(r2) * 0.5;
                double nu = Math.Log(logZn / b.LogR) / Math.Log(2.0);
                escapeIndex = n;
                return new Orbit(true, zx, zy, n - nu);
            }
            double nzx = x2 - y2 + sx;
            zy = 2.0 * zx * zy + sy;
            zx = nzx;
        }
        escapeIndex = -1;
        return new Orbit(false, zx, zy, maxIter);
    }

    /// <summary>External angle, in turns [0, 1), of the level-1 point u_1 = u0² + s
    /// under u → u² + s — i.e. arg φ_s(u_1)/2π with φ_s the Böttcher coordinate.
    /// Read off the escaped orbit by backward lifting: at escape arg u_N ≈ arg φ(u_N);
    /// each step back halves the angle, choosing the half (t/2 or t/2 + ½) nearest
    /// arg u_k — no branch-cut product. For u0 = 0 this is the Mandelbrot parameter
    /// external angle of s. Returns NaN if the orbit does not escape within maxIter.
    /// Bailout-independent up to O(|s|/R²).</summary>
    public static double ExternalAngleTurns(double u0x, double u0y, double sx, double sy,
        int maxIter, double bailout = 128.0)
    {
        var args = new double[maxIter + 1];
        Run(u0x, u0y, sx, sy, maxIter, new Bailout(bailout), args, out int n);
        return n < 0 ? double.NaN : LiftToLevel1(args, n);
    }

    private static double LiftToLevel1(ReadOnlySpan<double> args, int escapeIndex)
    {
        const double TwoPi = 2.0 * Math.PI;
        double t = Frac(args[escapeIndex] / TwoPi);
        // Seed already past the bailout: u_1 ≈ u_0², so the level-1 angle doubles.
        if (escapeIndex == 0) return Frac(2.0 * t);
        for (int k = escapeIndex - 1; k >= 1; k--)
        {
            double a = Frac(args[k] / TwoPi);
            double t0 = 0.5 * t, t1 = t0 + 0.5;
            t = CircDist(t0, a) <= CircDist(t1, a) ? t0 : t1;
        }
        return t;
    }

    private static double Frac(double x) { double f = x - Math.Floor(x); return f >= 1.0 ? 0.0 : f; }
    private static double CircDist(double a, double b) { double d = Math.Abs(a - b) % 1.0; return Math.Min(d, 1.0 - d); }

    // One quaternion orbit's escape outcome (Hamilton square, real slot = qx).
    private readonly struct QOrbit
    {
        public readonly bool Escaped;
        public readonly double Ex, Ey, Ez, Ew;   // escape location (4D)
        public readonly double SmoothN;
        public readonly int N;                   // escape index, −1 if bounded
        public QOrbit(bool escaped, double ex, double ey, double ez, double ew, double smoothN, int n)
        { Escaped = escaped; Ex = ex; Ey = ey; Ez = ez; Ew = ew; SmoothN = smoothN; N = n; }
    }

    // Iterate q_{n+1} = q² + C, q² = (qx²−qy²−qz²−qw², 2qx·qy, 2qx·qz, 2qx·qw).
    private static QOrbit RunQuat(double q0x, double q0y, double q0z, double q0w,
        double cx, double cy, double cz, double cw, int maxIter, in Bailout b)
    {
        double qx = q0x, qy = q0y, qz = q0z, qw = q0w;
        for (int n = 0; n < maxIter; n++)
        {
            double r2 = qx * qx + qy * qy + qz * qz + qw * qw;
            if (r2 > b.R2)
            {
                double logZn = Math.Log(r2) * 0.5;
                double nu = Math.Log(logZn / b.LogR) / Math.Log(2.0);
                return new QOrbit(true, qx, qy, qz, qw, n - nu, n);
            }
            double nqx = qx * qx - qy * qy - qz * qz - qw * qw;
            double nqy = 2.0 * qx * qy;
            double nqz = 2.0 * qx * qz;
            double nqw = 2.0 * qx * qw;
            qx = nqx + cx; qy = nqy + cy; qz = nqz + cz; qw = nqw + cw;
        }
        return new QOrbit(false, qx, qy, qz, qw, maxIter, -1);
    }

    // ── Two-phase render with an orbit cache (#981) ─────────────────────────
    //
    // Iterate() runs both orbits per pixel and caches what colouring needs: the
    // z / c smooth counts, escaped + "escaped by step 1" flags, and SmoothBuffer
    // (field scalar, or the z layer in layer mode). Colorize() turns the cache
    // into ColorBuffer with the CURRENT theme(s), interior alpha, blend and
    // opacities. Calculate() skips Iterate() when nothing that affects the
    // orbits changed (GeometryKey), so theme / layer-theme / blend / opacity /
    // interior-alpha edits — which arrive as a full Trigger() — recolour in
    // place; Recolor() (ISupportsCheapRecolor) is Colorize() alone.

    // Every input that changes the orbits or the cached scalar. Colour-only
    // inputs (themes, interior alpha, blend, opacities) are deliberately absent.
    private readonly record struct GeometryKey(
        int Width, int Height, double CenterX, double CenterY, double Zoom, int MaxIter,
        DualOrbitMap Map, bool CEqualsS, double CX, double CY, double SX, double SY,
        DualOrbitSliceAxes Axes, double CSeedZ, double SZ, double Bailout,
        bool Layers, DualOrbitField Field, double RatioSpan,
        DualOrbitPairChannels Pair, double PairRatio, double LyapunovSpan, bool Domain,
        int TrapShape, double TrapScale, double StripeDensity, double DEScale,
        DualOrbitTrapFrame TrapFrame, bool TrapRotate, bool TrapScaleByOrbit, double TrapAngle,
        int EnsembleN, double EnsembleRadius, int EnsembleSectors, int UncertaintyLevels,
        double FtleSpan, double AnisotropyScale, bool LicSeparation, bool LyapunovSmooth,
        int InterfPaths, DualOrbitPathLayout PathLayout);

    private GeometryKey? _cacheKey;
    private float[] _smZ = Array.Empty<float>(), _smC = Array.Empty<float>();
    private float[] _thZ = Array.Empty<float>(), _thC = Array.Empty<float>();
    // #1117 — orbit-theme colours (field / per layer); 0 = use the default path.
    private uint[] _ocol = Array.Empty<uint>(), _lcolZ = Array.Empty<uint>(), _lcolC = Array.Empty<uint>();
    private bool _usedOrbitThemes;
    // #1118 — per-orbit image-plane distance estimates (image units; NaN = none).
    private float[] _deZ = Array.Empty<float>(), _deC = Array.Empty<float>();
    private byte[] _flags = Array.Empty<byte>();
    private const byte FlagZEsc = 1, FlagCEsc = 2, FlagZFirst = 4, FlagCFirst = 8;
    // #1116 / #1121 — a pair-native or interior field has no value here (interior colour).
    private const byte FlagPairDead = 16;

    /// <summary>True when the last Calculate() reused the cached orbits instead of
    /// iterating (diagnostics / tests).</summary>
    public bool LastCalculateReusedOrbits { get; private set; }

    private GeometryKey CurrentKey()
    {
        var fp = FractalParameters;
        // Bivariate modes (#1122) read exactly what layer mode caches (n_z, n_c,
        // flags), so they share its key: switching between them recolours.
        bool layers = fp.DualOrbitColorMode == DualOrbitColorMode.PerOrbitLayers || IsBivariateMode(fp.DualOrbitColorMode);
        bool domain = fp.DualOrbitColorMode == DualOrbitColorMode.BoettcherDomain;
        var pair = PairChannels | ChannelsFor(fp.DualOrbitField, layers || domain);
        return new GeometryKey(
            Width, Height, CenterX, CenterY, Zoom, Math.Max(16, MaxIterations),
            fp.DualOrbitMap, fp.DualOrbitCEqualsS, fp.DualOrbitCSeedX, fp.DualOrbitCSeedY,
            fp.DualOrbitSX, fp.DualOrbitSY, fp.DualOrbitSliceAxes, fp.DualOrbitCSeedZ, fp.DualOrbitSZ,
            Math.Clamp(fp.DualOrbitBailout, 2.0, 1e6),
            layers,
            layers || domain ? default : fp.DualOrbitField,
            layers ? 0.0 : Math.Max(1e-3, fp.DualOrbitRatioSpan),
            pair,
            // Always in the key (like RatioSpan) so the #981 reflection guard can
            // classify them as geometry regardless of the selected field.
            Math.Max(1.0 + 1e-9, PairDivergenceRatio ?? fp.DualOrbitDivergenceRatio),
            Math.Max(1e-3, fp.DualOrbitLyapunovSpan),
            domain,
            // #1117 — always keyed (reflection guard: geometry).
            (int)fp.DualOrbitTrapShape, Math.Max(1e-6, fp.DualOrbitTrapScale), fp.DualOrbitStripeDensity,
            Math.Max(1e-6, fp.DualOrbitDEScale),   // #1118
            // #1119 — always keyed (reflection guard: geometry).
            fp.DualOrbitTrapFrame, fp.DualOrbitTrapRotate, fp.DualOrbitTrapScaleByOrbit, fp.DualOrbitTrapAngle,
            // #1127 — always keyed (reflection guard: geometry).
            Math.Clamp(fp.DualOrbitEnsembleN, 1, 4096), Math.Max(1e-12, fp.DualOrbitEnsembleRadius),
            Math.Clamp(fp.DualOrbitEnsembleSectors, 0, 64), Math.Clamp(fp.DualOrbitUncertaintyLevels, 2, 12),
            // #1128 — Jacobian palette mapping happens in Iterate; only the LIC
            // separation source needs iteration data (gradient sources recolour).
            Math.Max(1e-6, fp.DualOrbitFtleSpan), Math.Max(1e-6, fp.DualOrbitAnisotropyScale),
            fp.DualOrbitLicSource == DualOrbitLicSource.SeparationDirection,
            fp.DualOrbitLyapunovSmooth,   // #1144 — always keyed (geometry)
            // #1602 — always keyed (reflection guard: geometry; real layouts add orbits).
            ClampPaths(fp.DualOrbitInterferencePaths), fp.DualOrbitPathLayout);
    }

    public void Calculate(CancellationToken ct = default)
    {
        var key = CurrentKey();
        _aaMask = PixelMask is { } aaPm && aaPm.Length == Width * Height && MaskExact ? aaPm : null;
        LastCalculateReusedOrbits = _cacheKey is GeometryKey k && k.Equals(key);
        if (!LastCalculateReusedOrbits)
        {
            _cacheKey = null;                 // invalid until Iterate completes
            Iterate(key, ct);
            if (ct.IsCancellationRequested) return;
            if (_aaMask == null) _cacheKey = key;   // #1814: a masked frame's cache is not whole
        }
        if (!_heightOnly) { Colorize(key, ct); if (!ct.IsCancellationRequested) ApplyLic(key); }   // #1128
        else if (!key.Layers && !key.Domain && IsInterferenceField(key.Field)) RefreshInterference(key);   // #1126
        // #1117 — an orbit-aware theme's accumulator is not cached: re-iterate
        // on every Calculate (Recolor then falls back to Calculate too).
        if (_usedOrbitThemes) _cacheKey = null;
        UpdateHeight(ct);   // #1123
    }

    /// <summary>#981 — rebuild ColorBuffer from the cached orbits with the current
    /// theme(s) and colour parameters, without iterating. Falls back to a full
    /// Calculate() when the cache is missing or stale.</summary>
    public void Recolor()
    {
        var key = CurrentKey();
        _aaMask = null;
        if (_cacheKey is GeometryKey k && k.Equals(key)) { Colorize(key, CancellationToken.None); ApplyLic(key); UpdateHeight(CancellationToken.None); }
        else Calculate();
    }

    private void Iterate(in GeometryKey key, CancellationToken ct)
    {
        int n = Width * Height;
        if (_smZ.Length != n) { _smZ = new float[n]; _smC = new float[n]; _flags = new byte[n]; }

        int maxIter = key.MaxIter;
        var map = key.Map;
        var field = key.Field;
        bool cEqualsS = key.CEqualsS;
        double fixedCX = key.CX, fixedCY = key.CY, fixedSX = key.SX, fixedSY = key.SY;
        var axes = key.Axes;
        double cSeedZ = key.CSeedZ, sZ = key.SZ;
        var bail = new Bailout(key.Bailout);
        double ratioSpan = key.RatioSpan;
        bool layers = key.Layers;
        bool domain = key.Domain;
        bool fieldOff = layers || domain;   // no field scalar is computed

        double pixelPitch = FracturingFog.ViewState.ViewCamera.PixelPitch(Width, Height, Zoom);   // #1974: the camera's scale
        int width = Width, height = Height;
        double centerX = CenterX, centerY = CenterY;
        bool quat = map == DualOrbitMap.Quaternion;
        bool interfField = !fieldOff && IsInterferenceField(field);   // #1126
        bool ensembleField = !fieldOff && !quat && IsEnsembleField(field);   // #1127
        int ensN = key.EnsembleN, ensSectors = key.EnsembleSectors, ensLevels = key.UncertaintyLevels;
        double ensRho = key.EnsembleRadius;
        bool jacField = !fieldOff && !quat && IsJacobianField(field);   // #1128
        bool licSep = key.LicSeparation;
        if (licSep && _sepDir.Length != n) _sepDir = new float[n];
        float[] sepArr = _sepDir;
        double ftleSpan = key.FtleSpan, anisoScale = key.AnisotropyScale;
        bool storeAngles = domain || interfField;
        // #1602 — extra real-orbit paths (Ray / Segment layouts, N > 2).
        int extraPaths = interfField && !quat && key.PathLayout != DualOrbitPathLayout.Grating ? key.InterfPaths - 2 : 0;
        bool rayLayout = key.PathLayout == DualOrbitPathLayout.Ray;
        if (extraPaths > 0 && _smX.Length != n * extraPaths) { _smX = new float[n * extraPaths]; _thX = new float[n * extraPaths]; }
        if (extraPaths == 0) { _smX = Array.Empty<float>(); _thX = Array.Empty<float>(); }
        float[] smXArr = _smX, thXArr = _thX;
        bool angles = !quat && (storeAngles || (!fieldOff && field == DualOrbitField.ExternalAngleDelta));
        float[] smZArr = _smZ, smCArr = _smC; byte[] flagArr = _flags;
        // #1120 — level-1 external angles per orbit (turns; NaN = bounded).
        if (storeAngles && _thZ.Length != n) { _thZ = new float[n]; _thC = new float[n]; }
        float[] thZArr = _thZ, thCArr = _thC;
        var pairCh = key.Pair;
        double pairEps = key.PairRatio;
        double lyapSpan = key.LyapunovSpan;
        bool lyapSmooth = key.LyapunovSmooth;   // #1144
        bool pairField = !fieldOff && IsPairField(field);
        bool interiorField = !fieldOff && IsInteriorField(field);   // #1121

        // #1117 — per-orbit sampling: scalar trap / stripe / TIA fields, the
        // orbit-theme fields, and orbit-aware layer themes (complex map only).
        bool orbitScalar = !fieldOff && !quat && IsOrbitScalarField(field);
        bool orbitThemeField = !fieldOff && !quat && IsOrbitThemeField(field);
        var (readZ, readC) = orbitScalar || orbitThemeField ? OrbitsRead(field) : (false, false);
        IOrbitAwareColorMap? fieldTheme = orbitThemeField ? ColorMap as IOrbitAwareColorMap : null;
        if (fieldTheme != null) fieldTheme.MaxIterations = maxIter;
        IOrbitAwareColorMap? trapSampler = orbitScalar && IsTrapField(field) ? TrapSampler(key.TrapShape) : null;
        bool stats = orbitScalar && (IsStripeField(field) || IsTiaField(field));
        IOrbitAwareColorMap? layerThemeZ = null, layerThemeC = null;
        if (layers && !quat && FractalParameters.DualOrbitColorMode == DualOrbitColorMode.PerOrbitLayers)
        {
            var ignored = new List<string>();
            layerThemeZ = ResolveLayerTheme(LayerThemeZ, FractalParameters.DualOrbitThemeZ, ignored) as IOrbitAwareColorMap;
            layerThemeC = ResolveLayerTheme(LayerThemeC, FractalParameters.DualOrbitThemeC, ignored) as IOrbitAwareColorMap;
            if (layerThemeZ != null) layerThemeZ.MaxIterations = maxIter;
            if (layerThemeC != null) layerThemeC.MaxIterations = maxIter;
        }
        // #1119 — a co-moving (or turned) trap runs both orbits in lockstep instead.
        IOrbitAwareColorMap? framedTrap = trapSampler != null && NeedsFrame(key.TrapFrame, key.TrapAngle) ? trapSampler : null;
        var trapFrame = FrameFor(key.TrapFrame, key.TrapRotate, key.TrapScaleByOrbit, key.TrapAngle);
        IOrbitAwareColorMap? unframedTrap = framedTrap == null ? trapSampler : null;
        IOrbitAwareColorMap? samplerZ = layers ? layerThemeZ : readZ ? (fieldTheme ?? unframedTrap) : null;
        IOrbitAwareColorMap? samplerC = layers ? layerThemeC : readC ? (fieldTheme ?? unframedTrap) : null;
        bool sampleZ = samplerZ != null || (stats && readZ);
        bool sampleC = samplerC != null || (stats && readC);
        _usedOrbitThemes = fieldTheme != null || layerThemeZ != null || layerThemeC != null;
        double stripeDensity = key.StripeDensity, trapScale = key.TrapScale;
        uint orbitInterior = InteriorAlphaStamp.ScaleArgbAlpha(ColorMap.InSetColor, FractalParameters.InteriorAlpha);
        // Orbit-theme colours (0 = "no orbit colour here": the default path).
        if (fieldTheme != null && _ocol.Length != n) _ocol = new uint[n];
        if (layerThemeZ != null && _lcolZ.Length != n) _lcolZ = new uint[n];
        if (layerThemeC != null && _lcolC.Length != n) _lcolC = new uint[n];
        uint[] ocol = _ocol, lcolZ = _lcolZ, lcolC = _lcolC;
        bool trapOut = orbitScalar && IsTrapField(field);
        // Fields that can have "no value" (FlagPairDead): pair / interior fields,
        // and the S3 orbit fields under the quaternion map (complex-only).
        // #1118 — distance estimates / decomposition (complex-only).
        bool distField = !fieldOff && !quat && IsDistanceField(field);
        bool decompField = !fieldOff && !quat && IsDecompField(field);
        bool dReadZ = distField && field != DualOrbitField.DistanceC;
        bool dReadC = distField && field != DualOrbitField.DistanceZ;
        if (distField && _deZ.Length != n) { _deZ = new float[n]; _deC = new float[n]; }
        float[] deZArr = _deZ, deCArr = _deC;
        DistancePixelScale = pixelPitch;
        DistanceBuffer = distField ? (DistanceBuffer.Length == n ? DistanceBuffer : new float[n]) : Array.Empty<float>();
        float[] distBuf = DistanceBuffer;
        double deScale = key.DEScale;
        bool deadable = pairField || interiorField || (!fieldOff && IsEnsembleField(field))
            || (!fieldOff && quat && (IsJacobianField(field) || field == DualOrbitField.ExternalAngleDelta))
            || (!fieldOff && (field == DualOrbitField.DistanceZ || field == DualOrbitField.DistanceC))
            || (!fieldOff && quat && (IsOrbitScalarField(field) || IsOrbitThemeField(field)
                                      || IsDistanceField(field) || IsDecompField(field) || IsInterferenceField(field)));
        TrapBuffer = trapOut ? (TrapBuffer.Length == n ? TrapBuffer : new float[n]) : Array.Empty<float>();
        float[] trapBuf = TrapBuffer;
        DualOrbitPairPlanes? planes = pairCh == DualOrbitPairChannels.None ? null
            : PairPlanes is { } old && old.Channels == pairCh && old.Length == n ? old
            : new DualOrbitPairPlanes(pairCh, n);
        PairPlanes = planes;

        Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            if (ct.IsCancellationRequested) return;
            int rowBase = y * width;
            double imgY = centerY + (y - height * 0.5) * pixelPitch;
            // Per-row arg buffers for the external-angle lift (ExternalAngleDelta only).
            double[] argsZ = angles ? new double[maxIter + 1] : Array.Empty<double>();
            double[] argsC = angles ? new double[maxIter + 1] : Array.Empty<double>();
            // #1127 — ensemble scratch.
            int[] ensClasses = ensembleField ? new int[ensN] : Array.Empty<int>();
            int[] ensCounts = ensembleField ? new int[EnsembleClassCount(ensSectors)] : Array.Empty<int>();
            double[] ensArgs = ensembleField && ensSectors > 0 ? new double[maxIter + 1] : Array.Empty<double>();
            for (int x = 0; x < width; x++)
            {
                if (Skip(rowBase + x)) continue;
                double imgX = centerX + (x - width * 0.5) * pixelPitch;
                // Resolve the image point to (s, c): two coords from the pixel, the
                // other two from the fixed params (#971).
                double sx = fixedSX, sy = fixedSY, cSeedX = fixedCX, cSeedY = fixedCY;
                switch (axes)
                {
                    case DualOrbitSliceAxes.CxCy: cSeedX = imgX; cSeedY = imgY; break;
                    case DualOrbitSliceAxes.CxSx: cSeedX = imgX; sx = imgY; break;
                    case DualOrbitSliceAxes.CxSy: cSeedX = imgX; sy = imgY; break;
                    case DualOrbitSliceAxes.CySx: cSeedY = imgX; sx = imgY; break;
                    case DualOrbitSliceAxes.CySy: cSeedY = imgX; sy = imgY; break;
                    default: sx = imgX; sy = imgY; break;
                }

                double scalar;
                bool zEsc, cEsc; int nZ, nC; double smZ, smC;
                double pairScalar = 0.0; bool pairLive = true;
                if (quat)
                {
                    // C = (0, s_x, s_y, s_z) pure-imaginary. z-orbit seed 0; c-orbit
                    // seed the decoupled pure-imaginary (cx, cy, cz) — a different
                    // plane, so the pair diverges in 4D (non-degenerate).
                    QOrbit oz, oc;
                    if (planes != null)
                    {
                        var acc = PairAccum.Create(pairCh, pairEps);
                        if (cEqualsS) RunQuatPair(0, sx, sy, sZ, 0, sx, sy, sZ, maxIter, bail, ref acc, out oz, out oc);
                        else RunQuatPair(0, cSeedX, cSeedY, cSeedZ, 0, sx, sy, sZ, maxIter, bail, ref acc, out oz, out oc);
                        WritePlanes(planes, rowBase + x, acc, quat: true);
                        if (pairField) pairScalar = PairScalar(field, acc, maxIter, lyapSpan, quat: true, out pairLive, lyapSmooth);
                    }
                    else
                    {
                        oz = RunQuat(0, 0, 0, 0, 0, sx, sy, sZ, maxIter, bail);
                        oc = cEqualsS
                            ? RunQuat(0, sx, sy, sZ, 0, sx, sy, sZ, maxIter, bail)
                            : RunQuat(0, cSeedX, cSeedY, cSeedZ, 0, sx, sy, sZ, maxIter, bail);
                    }
                    scalar = fieldOff ? 0.0 : pairField ? pairScalar : ScalarQ(field, oz, oc, sx, sy, sZ, maxIter, bail, ratioSpan);
                    // Interior (#1121) and S3 orbit (#1117) fields are complex-only.
                    if (interiorField || IsOrbitScalarField(field) || IsOrbitThemeField(field)
                        || IsDistanceField(field) || IsDecompField(field) || IsInterferenceField(field)
                        || IsEnsembleField(field) || IsJacobianField(field)
                        || field == DualOrbitField.ExternalAngleDelta) { scalar = 0.0; pairLive = false; }   // #1129: no Böttcher angle in 4D
                    if (licSep) sepArr[rowBase + x] = float.NaN;
                    if (storeAngles) { thZArr[rowBase + x] = float.NaN; thCArr[rowBase + x] = float.NaN; }
                    zEsc = oz.Escaped; cEsc = oc.Escaped; nZ = oz.N; nC = oc.N;
                    smZ = oz.SmoothN; smC = oc.SmoothN;
                }
                else
                {
                    Orbit oz, oc;
                    if (planes != null)
                    {
                        var acc = PairAccum.Create(pairCh, pairEps);
                        if (cEqualsS) RunPair(0.0, 0.0, sx, sy, sx, sy, maxIter, bail, argsZ, argsC, true, ref acc, out oz, out nZ, out oc, out nC);
                        else RunPair(0.0, 0.0, cSeedX, cSeedY, sx, sy, maxIter, bail, argsZ, argsC, false, ref acc, out oz, out nZ, out oc, out nC);
                        WritePlanes(planes, rowBase + x, acc, quat: false);
                        if (pairField) pairScalar = PairScalar(field, acc, maxIter, lyapSpan, quat: false, out pairLive, lyapSmooth);
                    }
                    else
                    {
                        oz = Run(0.0, 0.0, sx, sy, maxIter, bail, argsZ, out nZ);
                        oc = cEqualsS
                            ? Run(sx, sy, sx, sy, maxIter, bail, argsC, out nC)
                            : Run(cSeedX, cSeedY, sx, sy, maxIter, bail, argsC, out nC);
                    }
                    // #1117 — per-orbit sampling (re-runs only the sampled orbit
                    // with identical arithmetic, so oz / oc are unchanged).
                    OrbitAccumulator accZ = default, accC = default;
                    OrbitStats stZ = default, stC = default;
                    if (sampleZ)
                    {
                        if (samplerZ != null) samplerZ.InitOrbit(out accZ);
                        oz = RunSampled(0.0, 0.0, sx, sy, maxIter, bail, Span<double>.Empty, samplerZ,
                            stats && readZ, stripeDensity, ref accZ, ref stZ, out _);
                    }
                    if (sampleC)
                    {
                        if (samplerC != null) samplerC.InitOrbit(out accC);
                        oc = cEqualsS
                            ? RunSampled(sx, sy, sx, sy, maxIter, bail, Span<double>.Empty, samplerC, stats && readC, stripeDensity, ref accC, ref stC, out _)
                            : RunSampled(cSeedX, cSeedY, sx, sy, maxIter, bail, Span<double>.Empty, samplerC, stats && readC, stripeDensity, ref accC, ref stC, out _);
                    }
                    if (framedTrap != null)
                    {
                        framedTrap.InitOrbit(out accZ); framedTrap.InitOrbit(out accC);
                        RunFramed(cEqualsS ? sx : cSeedX, cEqualsS ? sy : cSeedY, sx, sy, maxIter, bail,
                            framedTrap, trapFrame, readZ, readC, ref accZ, ref accC);
                    }
                    int pix = rowBase + x;
                    if (orbitScalar)
                    {
                        pairScalar = OrbitScalar(field, accZ, accC, stZ, stC, oz, oc, trapScale, maxIter);
                        if (trapOut)
                        {
                            float tm = field == DualOrbitField.TrapC ? accC.TrapMin : accZ.TrapMin;
                            trapBuf[pix] = tm == float.MaxValue ? 0f : tm;
                        }
                    }
                    else if (orbitThemeField)
                    {
                        var o = readZ ? oz : oc;
                        if (fieldTheme != null)
                        {
                            var acc = readZ ? accZ : accC;
                            ocol[pix] = o.Escaped || fieldTheme.WantsInteriorColor
                                ? OrbitThemeColor(fieldTheme, o, acc, maxIter, 0u) : 0u;
                        }
                        pairScalar = o.Escaped ? Math.Max(LiveFloor, o.SmoothN) : 0.0;
                    }
                    if (distField)
                    {
                        double dez = double.NaN, dec = double.NaN;
                        if (dReadZ)
                        {
                            var o = RunDeriv(0.0, 0.0, sx, sy, maxIter, bail, 0.0, 0.0, out double ax, out double ay, out double gx, out double gy);
                            if (o.Escaped) dez = ImageDE(o.Ex, o.Ey, ax, ay, gx, gy, axes);
                        }
                        if (dReadC)
                        {
                            var o = cEqualsS
                                ? RunDeriv(sx, sy, sx, sy, maxIter, bail, 1.0, 0.0, out double ax, out double ay, out double gx, out double gy)
                                : RunDeriv(cSeedX, cSeedY, sx, sy, maxIter, bail, 0.0, 1.0, out ax, out ay, out gx, out gy);
                            if (o.Escaped) dec = ImageDE(o.Ex, o.Ey, ax, ay, gx, gy, axes);
                        }
                        deZArr[pix] = (float)dez; deCArr[pix] = (float)dec;
                        double de = field == DualOrbitField.DistanceC ? dec : dez;
                        distBuf[pix] = double.IsNaN(de) ? 0f : (float)de;
                        if (field == DualOrbitField.DualOutline)
                            pairScalar = oz.Escaped ? Math.Max(LiveFloor, oz.SmoothN) : 0.0;
                        else if (double.IsNaN(de)) { pairScalar = 0.0; pairLive = false; }
                        else
                        {
                            double px = de / pixelPitch;
                            pairScalar = Math.Clamp(px / (px + deScale) * maxIter, LiveFloor, maxIter);
                        }
                    }
                    else if (decompField)
                        pairScalar = DecompScalar(field, oz, oc, maxIter);
                    if (layerThemeZ != null)
                        lcolZ[pix] = oz.Escaped || layerThemeZ.WantsInteriorColor ? OrbitThemeColor(layerThemeZ, oz, accZ, maxIter, 0u) : 0u;
                    if (layerThemeC != null)
                        lcolC[pix] = oc.Escaped || layerThemeC.WantsInteriorColor ? OrbitThemeColor(layerThemeC, oc, accC, maxIter, 0u) : 0u;
                    if (storeAngles)
                    {
                        thZArr[rowBase + x] = nZ >= 0 ? (float)LiftToLevel1(argsZ, nZ) : float.NaN;
                        thCArr[rowBase + x] = nC >= 0 ? (float)LiftToLevel1(argsC, nC) : float.NaN;
                    }
                    if (extraPaths > 0)   // #1602 — after the c lift: argsC is scratch now
                    {
                        double ux = cEqualsS ? sx : cSeedX, uy = cEqualsS ? sy : cSeedY;
                        for (int j = 0; j < extraPaths; j++)
                        {
                            double t = ExtraPathSeed(j, extraPaths + 2, rayLayout);
                            var o = Run(t * ux, t * uy, sx, sy, maxIter, bail, argsC, out int nk);
                            int slot = pix * extraPaths + j;
                            smXArr[slot] = (float)Math.Max(LiveFloor, o.SmoothN);
                            thXArr[slot] = nk >= 0 ? (float)LiftToLevel1(argsC, nk) : float.NaN;
                        }
                    }
                    if (interiorField) pairScalar = InteriorScalar(field, oz, oc, sx, sy, maxIter, out pairLive);
                    if (jacField || licSep)   // #1128
                    {
                        var jac = RunJacobian(cEqualsS ? sx : cSeedX, cEqualsS ? sy : cSeedY, sx, sy, maxIter, bail);
                        if (jacField) pairScalar = JacobianScalar(field, jac, ftleSpan, anisoScale, maxIter);
                        if (licSep)
                            sepArr[rowBase + x] = jac.SepX == 0 && jac.SepY == 0 ? float.NaN : (float)Math.Atan2(jac.SepY, jac.SepX);
                    }
                    if (ensembleField)
                        pairScalar = EnsembleScalar(field, cEqualsS ? sx : cSeedX, cEqualsS ? sy : cSeedY, sx, sy,
                            maxIter, bail, ensN, ensRho, ensSectors, ensLevels, ensClasses, ensCounts, ensArgs, out pairLive);
                    scalar = fieldOff ? 0.0
                        : interfField ? LiveFloor   // #1126 — rebuilt per colour pass (κ, γ colour-only)
                        : pairField || interiorField || ensembleField || jacField || orbitScalar || orbitThemeField || distField || decompField ? pairScalar
                        : angles
                        ? AngleDeltaScalar(argsZ, nZ, argsC, nC, maxIter)
                        : Scalar(field, oz, oc, sx, sy, maxIter, bail, ratioSpan);
                    zEsc = oz.Escaped; cEsc = oc.Escaped;
                    smZ = oz.SmoothN; smC = oc.SmoothN;
                }

                int idx = rowBase + x;
                // Layer colours clamp at LiveFloor and cast to float anyway, so the
                // cached value is exactly what the colour phase would have used.
                smZArr[idx] = (float)Math.Max(LiveFloor, smZ);
                smCArr[idx] = (float)Math.Max(LiveFloor, smC);
                flagArr[idx] = (byte)((zEsc ? FlagZEsc : 0) | (cEsc ? FlagCEsc : 0)
                    | (nZ >= 0 && nZ <= 1 ? FlagZFirst : 0) | (nC >= 0 && nC <= 1 ? FlagCFirst : 0)
                    | (deadable && !pairLive ? FlagPairDead : 0));
                // Relief height / histogram: the field scalar, or the z layer in
                // layer mode (0 = bounded).
                // Domain mode: the c-orbit's escape count (live wherever the
                // domain colour is).
                _scalar[idx] = layers ? (zEsc ? smZArr[idx] : 0f)
                    : domain ? (cEsc ? smCArr[idx] : 0f)
                    : deadable && !pairLive ? 0f : (float)scalar;
            }
        });
        if (_aaMask != null) return;   // the readouts keep the whole frame's values
        if (ensembleField && field == DualOrbitField.BasinEntropy && !ct.IsCancellationRequested) EnsembleAggregates(maxIter);
        else { BasinEntropyMean = BasinEntropyBoundaryMean = BasinBoundaryFraction = double.NaN; }
    }

    private void Colorize(in GeometryKey key, CancellationToken ct)
    {
        int maxIter = key.MaxIter;
        ColorMap.MaxIterations = maxIter;
        var field = key.Field;
        // Layer styles only in true PerOrbitLayers (bivariate modes share the key).
        bool layers = key.Layers && FractalParameters.DualOrbitColorMode == DualOrbitColorMode.PerOrbitLayers;

        // #978 — theme interior colour × global interior alpha (the #96/#97 knob,
        // same scaling as InteriorAlphaStamp), and the #615 out-of-bounds surround.
        // Both are written inline; the host's Interior2DBackgroundCompositor then
        // composites any translucency over the backdrop, live and in export.
        uint interiorColor = InteriorAlphaStamp.ScaleArgbAlpha(
            ColorMap.InSetColor, FractalParameters.InteriorAlpha);
        uint? oobColor = ColorMap.OutOfBoundsColor;

        // #979 — per-orbit layers: each orbit through its own theme.
        LayerStyle styleZ = default, styleC = default;
        var blend = FractalParameters.DualOrbitLayerBlend;
        if (layers)
        {
            var missing = new List<string>();
            styleZ = new LayerStyle(ResolveLayerTheme(LayerThemeZ, FractalParameters.DualOrbitThemeZ, missing),
                FractalParameters.InteriorAlpha, FractalParameters.DualOrbitOpacityZ, maxIter);
            styleC = new LayerStyle(ResolveLayerTheme(LayerThemeC, FractalParameters.DualOrbitThemeC, missing),
                FractalParameters.InteriorAlpha, FractalParameters.DualOrbitOpacityC, maxIter);
            UnresolvedLayerThemes = missing;
        }
        else UnresolvedLayerThemes = Array.Empty<string>();

        int width = Width, height = Height;
        float[] smZArr = _smZ, smCArr = _smC; byte[] flagArr = _flags;
        if (flagArr.Length < width * height) return;   // nothing cached yet
        // #1118 — dual outline (colour-only: width / colours).
        bool dualOutline = !layers && field == DualOrbitField.DualOutline && key.Map == DualOrbitMap.ComplexPlane
            && _deZ.Length == width * height;
        double pitch = FracturingFog.ViewState.ViewCamera.PixelPitch(Width, Height, Zoom);
        double outlineWidth = Math.Max(1e-3, FractalParameters.DualOrbitOutlineWidth);
        uint outlineZ = FractalParameters.DualOrbitOutlineColorZ, outlineC = FractalParameters.DualOrbitOutlineColorC;
        // #1117 — orbit-theme colours computed during Iterate.
        int interiorAlpha = FractalParameters.InteriorAlpha;
        bool fieldOrbit = !layers && IsOrbitThemeField(field) && ColorMap is IOrbitAwareColorMap
            && key.Map == DualOrbitMap.ComplexPlane && _ocol.Length == width * height;
        bool lzOrbit = layers && key.Map == DualOrbitMap.ComplexPlane && _lcolZ.Length == width * height
            && ResolveLayerTheme(LayerThemeZ, FractalParameters.DualOrbitThemeZ, new List<string>()) is IOrbitAwareColorMap;
        bool lcOrbit = layers && key.Map == DualOrbitMap.ComplexPlane && _lcolC.Length == width * height
            && ResolveLayerTheme(LayerThemeC, FractalParameters.DualOrbitThemeC, new List<string>()) is IOrbitAwareColorMap;
        // #1121 — categorical colours for PhaseLag / CyclePeriod (theme-independent).
        bool categorical = !layers && FractalParameters.DualOrbitLagColors == DualOrbitCategoricalColors.Categorical
            && (field == DualOrbitField.PhaseLag || field == DualOrbitField.CyclePeriod || field == DualOrbitField.BinaryXor);

        if (key.Domain)
        {
            ColorizeDomain(key, interiorColor, oobColor, ct);
            return;
        }
        if (!key.Layers && IsInterferenceField(field)) RefreshInterference(key);   // #1126
        bool domainField = !layers && field == DualOrbitField.PathInterferenceDomain
            && _interfPhase.Length == width * height;   // #1592
        double paths = key.InterfPaths;   // #1602
        // #1593 — a wave theme colours the theme-coloured interference fields from the
        // pixel's wave quantities (RefreshInterference filled _interfI / _interfPhase).
        var waveMap = WaveTheme(key);
        bool waveField = !layers && waveMap != null && _interfI.Length == width * height;
        var waveFp = FractalParameters;
        double waveTwoLogR = 2.0 * Math.Log(key.Bailout);
        // #1598 — contour lines over the domain field: side buffers (NaN = not a
        // domain pixel), then DomainContours after the pass.
        var contours = domainField ? FractalParameters.DualOrbitInterferenceContours : DomainContourMode.Off;
        if (contours != DomainContourMode.Off)
        {
            DomainContours.Ensure(ref _ctTurns, ref _ctK, ref _ctLog2, width * height);
            Array.Fill(_ctTurns, float.NaN);
        }
        float[] ctTurns = _ctTurns, ctK = _ctK, ctLog2 = _ctLog2;
        // #1599 — detection build-up: weights = the intensity I/2 on live pixels; −1 marks
        // pixels off the detector (interior, surround), which keep their colour.
        bool detField = !layers && field == DualOrbitField.PathInterferenceDetections;
        if (detField)
        {
            if (_detWeights.Length != width * height) { _detWeights = new double[width * height]; DetectionCounts = new int[width * height]; }
            Array.Fill(_detWeights, -1.0);
        }
        double[] detW = _detWeights;
        if (key.Layers && IsBivariateMode(FractalParameters.DualOrbitColorMode))   // #1122
        {
            ColorizeBivariate(FractalParameters.DualOrbitColorMode, maxIter, interiorColor, oobColor);
            return;
        }

        Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            if (ct.IsCancellationRequested) return;
            int rowBase = y * width;
            for (int x = 0; x < width; x++)
            {
                int idx = rowBase + x;
                if (Skip(idx)) continue;
                byte f = flagArr[idx];
                bool zEsc = (f & FlagZEsc) != 0, cEsc = (f & FlagCEsc) != 0;
                bool zFirst = (f & FlagZFirst) != 0, cFirst = (f & FlagCFirst) != 0;
                if (layers)
                {
                    uint lz = lzOrbit ? styleZ.OrbitColor(zEsc, zFirst, _lcolZ[idx], interiorAlpha)
                                      : styleZ.Color(zEsc, zFirst, smZArr[idx], maxIter);
                    uint lc = lcOrbit ? styleC.OrbitColor(cEsc, cFirst, _lcolC[idx], interiorAlpha)
                                      : styleC.Color(cEsc, cFirst, smCArr[idx], maxIter);
                    ColorBuffer[idx] = BlendLayers(lz, styleZ.Opacity, lc, styleC.Opacity, blend);
                    continue;
                }
                // Interior = the field has no value (keyed on the orbits, NOT on
                // smooth == 0: legacy fields can be a legitimate 0, e.g. the c = s
                // control's separation). Surround = every orbit the field reads
                // escaped by step 1 (#615's "no structure develops", seed-agnostic).
                if (dualOutline)
                {
                    uint baseCol = !zEsc ? interiorColor
                        : oobColor is uint ob && zFirst ? ob
                        : unchecked((uint)ColorMap.Map(smZArr[idx], 0f, maxIter));
                    ColorBuffer[idx] = OutlineColor(baseCol, (float)(_deZ[idx] / pitch), (float)(_deC[idx] / pitch),
                        outlineWidth, outlineZ, outlineC);
                    continue;
                }
                bool live = (f & FlagPairDead) == 0
                    && (IsPairField(field) || IsInteriorField(field) || FieldLive(field, zEsc, cEsc));
                // #1117 — an orbit theme that colours the interior paints bounded pixels.
                if (!live && fieldOrbit && _ocol[idx] != 0u)
                {
                    ColorBuffer[idx] = InteriorAlphaStamp.ScaleArgbAlpha(_ocol[idx], interiorAlpha);
                    continue;
                }
                if (!live)
                    ColorBuffer[idx] = interiorColor;
                else if (oobColor is uint oob && FieldOutOfBounds(field, zFirst, cFirst))
                    ColorBuffer[idx] = oob;
                else if (categorical)
                    ColorBuffer[idx] = CategoricalColor(field, _scalar[idx])!.Value;
                else if (fieldOrbit)
                    ColorBuffer[idx] = _ocol[idx];
                else if (detField)   // #1599 — painted after sampling
                    detW[idx] = _scalar[idx];
                else if (domainField)   // #1592 — hue = phase, brightness = I/2
                {
                    double kk = Math.Clamp(_scalar[idx] / (double)maxIter, 0.0, 1.0);
                    ColorBuffer[idx] = PhaseWheelBlueAmberMap.ColorAt(_interfPhase[idx], kk);
                    if (contours != DomainContourMode.Off)
                    {
                        // |A|² = I = N·(I/N) for N unit paths (#1602); log₂|A| = ½·log₂ I.
                        ctTurns[idx] = _interfPhase[idx]; ctK[idx] = (float)kk;
                        ctLog2[idx] = kk > 0.0 ? (float)(0.5 * Math.Log2(paths * kk)) : float.NaN;
                    }
                }
                else if (waveField)   // #1593
                    ColorBuffer[idx] = unchecked((uint)waveMap!.MapWave(PairWave(idx, (int)paths, waveFp, waveTwoLogR)));
                else
                    ColorBuffer[idx] = unchecked((uint)ColorMap.Map(_scalar[idx], 0f, maxIter));
            }
        });
        if (contours != DomainContourMode.Off)
            DomainContours.Apply(ColorBuffer, ctTurns, ctK, ctLog2, width, height, contours,
                FractalParameters.DualOrbitInterferenceContourCount, ct);
        if (detField)
        {
            var fp = FractalParameters;
            DetectionBuildUp.Sample(detW, fp.DetectionCount, fp.DetectionSeed, DetectionCounts, ct);
            DetectionBuildUp.Paint(DetectionCounts, width, height, fp.DetectionDotRadius, fp.DetectionGain, ColorBuffer, null, maxIter, ct, only: detW);
        }
    }

    // #1599 — detection weights (I/2 per live pixel) and the last build-up's per-pixel counts.
    private double[] _detWeights = Array.Empty<double>();
    /// <summary>PathInterferenceDetections: detections per pixel in the last colour pass (#1599).</summary>
    public int[] DetectionCounts { get; private set; } = Array.Empty<int>();

    private float[] _ctTurns = Array.Empty<float>(), _ctK = Array.Empty<float>(), _ctLog2 = Array.Empty<float>();   // #1598

    // 4D escape-geometry scalar (quaternion mode). s lives at the pure-imaginary
    // point (0, sx, sy, sz); distances / angles use the Euclidean 4D metric.
    private static double ScalarQ(DualOrbitField field, in QOrbit oz, in QOrbit oc,
        double sx, double sy, double sz, int maxIter, in Bailout b, double ratioSpan)
    {
        if (field == DualOrbitField.EscapeTimeZ) return oz.Escaped ? Math.Max(LiveFloor, oz.SmoothN) : 0.0;
        if (field == DualOrbitField.EscapeTimeC) return oc.Escaped ? Math.Max(LiveFloor, oc.SmoothN) : 0.0;
        if (!oz.Escaped || !oc.Escaped) return 0.0;
        // s as a 4D point (real part 0).
        double s0 = 0.0, s1 = sx, s2 = sy, s3 = sz;
        switch (field)
        {
            case DualOrbitField.EscapeSeparation:
            {
                double dx = oc.Ex - oz.Ex, dy = oc.Ey - oz.Ey, dz = oc.Ez - oz.Ez, dw = oc.Ew - oz.Ew;
                double d = Math.Sqrt(dx * dx + dy * dy + dz * dz + dw * dw);
                return Math.Min(d / (2.0 * b.R), 1.0) * maxIter;
            }
            case DualOrbitField.MidpointResidual:
            {
                double mx = 0.5 * (oz.Ex + oc.Ex), my = 0.5 * (oz.Ey + oc.Ey);
                double mz = 0.5 * (oz.Ez + oc.Ez), mw = 0.5 * (oz.Ew + oc.Ew);
                double rx = mx - s0, ry = my - s1, rz = mz - s2, rw = mw - s3;
                double r = Math.Sqrt(rx * rx + ry * ry + rz * rz + rw * rw);
                return Math.Min(r / (2.0 * b.R), 1.0) * maxIter;
            }
            case DualOrbitField.GreenRatio:
                // |q²| = |q|² for quaternions, so the smooth count and G are the
                // same construction as the complex case.
                return GreenRatioScalar(oz.SmoothN, oc.SmoothN, ratioSpan, maxIter);
            case DualOrbitField.DualOrbitAngle:
            {
                double azx = oz.Ex - s0, azy = oz.Ey - s1, azz = oz.Ez - s2, azw = oz.Ew - s3;
                double acx = oc.Ex - s0, acy = oc.Ey - s1, acz = oc.Ez - s2, acw = oc.Ew - s3;
                double dot = azx * acx + azy * acy + azz * acz + azw * acw;
                double mag = Math.Sqrt((azx * azx + azy * azy + azz * azz + azw * azw)
                                     * (acx * acx + acy * acy + acz * acz + acw * acw));
                if (mag < 1e-18) return 0.0;
                double ang = Math.Acos(Math.Clamp(dot / mag, -1.0, 1.0));
                return (ang / Math.PI) * maxIter;
            }
            case DualOrbitField.DeltaN:
            {
                double dn = oc.SmoothN - oz.SmoothN;
                double t = 0.5 + 0.5 * Math.Clamp(dn / maxIter, -1.0, 1.0);
                return t * maxIter;
            }
            default:
                return 0.0;
        }
    }

    // Derived escape-space scalar, normalised to [0, maxIter] for the palette /
    // height field. Interior (either orbit never escaped) reads 0 — dark, flat.
    private static double Scalar(DualOrbitField field, in Orbit oz, in Orbit oc,
        double sx, double sy, int maxIter, in Bailout b, double ratioSpan)
    {
        // Single-orbit fields: live wherever that one orbit escapes (#971).
        if (field == DualOrbitField.EscapeTimeZ) return oz.Escaped ? Math.Max(LiveFloor, oz.SmoothN) : 0.0;
        if (field == DualOrbitField.EscapeTimeC) return oc.Escaped ? Math.Max(LiveFloor, oc.SmoothN) : 0.0;
        if (!oz.Escaped || !oc.Escaped) return 0.0;

        switch (field)
        {
            case DualOrbitField.EscapeSeparation:
            {
                double dx = oc.Ex - oz.Ex, dy = oc.Ey - oz.Ey;
                double d = Math.Sqrt(dx * dx + dy * dy);
                return Math.Min(d / (2.0 * b.R), 1.0) * maxIter;
            }
            case DualOrbitField.MidpointResidual:
            {
                double mx = 0.5 * (oz.Ex + oc.Ex), my = 0.5 * (oz.Ey + oc.Ey);
                double rx = mx - sx, ry = my - sy;
                double r = Math.Sqrt(rx * rx + ry * ry);
                return Math.Min(r / (2.0 * b.R), 1.0) * maxIter;
            }
            case DualOrbitField.GreenRatio:
                return GreenRatioScalar(oz.SmoothN, oc.SmoothN, ratioSpan, maxIter);
            case DualOrbitField.DualOrbitAngle:
            {
                // Angle between (E_z − s) and (E_c − s), in [0, π].
                double azx = oz.Ex - sx, azy = oz.Ey - sy;
                double acx = oc.Ex - sx, acy = oc.Ey - sy;
                double dot = azx * acx + azy * acy;
                double mag = Math.Sqrt((azx * azx + azy * azy) * (acx * acx + acy * acy));
                if (mag < 1e-18) return 0.0;
                double ang = Math.Acos(Math.Clamp(dot / mag, -1.0, 1.0));   // [0, π]
                return (ang / Math.PI) * maxIter;
            }
            case DualOrbitField.DeltaN:
            {
                // n_c − n_z centred at maxIter/2 so 0 difference is mid-palette.
                double dn = oc.SmoothN - oz.SmoothN;
                double t = 0.5 + 0.5 * Math.Clamp(dn / maxIter, -1.0, 1.0);
                return t * maxIter;
            }
            default:
                return 0.0;
        }
    }

    // ── Per-orbit layers (#979) ──────────────────────────────────────────────

    // One orbit's layer: its theme plus the precomputed interior / surround colours.
    private readonly struct LayerStyle
    {
        public readonly IColorMap Map;
        public readonly uint Interior;
        public readonly uint? Surround;
        public readonly double Opacity;
        public LayerStyle(IColorMap map, int interiorAlpha, double opacity, int maxIter)
        {
            Map = map;
            map.MaxIterations = maxIter;
            Interior = InteriorAlphaStamp.ScaleArgbAlpha(map.InSetColor, interiorAlpha);
            Surround = map.OutOfBoundsColor;
            Opacity = Math.Clamp(opacity, 0.0, 1.0);
        }

        // #1117 — orbit-aware layer theme: the colour computed during Iterate
        // (0 = none: bounded without theme interior → the layer interior).
        public uint OrbitColor(bool escaped, bool escapedByStep1, uint orbitColor, int interiorAlpha)
        {
            if (!escaped)
                return orbitColor == 0u ? Interior : InteriorAlphaStamp.ScaleArgbAlpha(orbitColor, interiorAlpha);
            if (Surround is uint oob && escapedByStep1) return oob;
            return orbitColor;
        }

        // Bounded -> the theme's interior (x global interior alpha); escaped by
        // step 1 -> the theme's surround when it sets one; else the gradient.
        public uint Color(bool escaped, bool escapedByStep1, float smooth, int maxIter)
        {
            if (!escaped) return Interior;
            if (Surround is uint oob && escapedByStep1) return oob;
            return unchecked((uint)Map.Map(smooth, 0f, maxIter));
        }
    }

    // Explicit theme wins; empty name = main theme; an unknown name falls back to
    // the main theme and is reported (GetPaletteByName answers a miss with a fresh
    // HSV palette, so "found" means not-HSV or the name really is HSV).
    private IColorMap ResolveLayerTheme(IColorMap? explicitTheme, string? name, List<string> missing)
    {
        if (explicitTheme != null) return explicitTheme;
        if (string.IsNullOrWhiteSpace(name)) return ColorMap;
        var theme = ColorPalette.GetPaletteByName(name);
        if (theme is HsvPalette && !string.Equals(name, HsvPalette.Name, StringComparison.OrdinalIgnoreCase))
        {
            missing.Add(name);
            return ColorMap;
        }
        return theme;
    }

    /// <summary>Composite the c-orbit layer with the z-orbit layer (#979). Straight
    /// alpha, W3C separable blending with z as backdrop and c as source (roles
    /// swapped for <see cref="DualOrbitLayerBlend.ZOverC"/>); each layer's alpha is
    /// its theme alpha × its opacity. <see cref="DualOrbitLayerBlend.Mix"/> is a
    /// premultiplied cross-fade weighted by the opacities. Fully transparent result
    /// → 0x00000000.</summary>
    public static uint BlendLayers(uint z, double opacityZ, uint c, double opacityC, DualOrbitLayerBlend mode)
    {
        const double inv = 1.0 / 255.0;
        double azRaw = ((z >> 24) & 0xFF) * inv, acRaw = ((c >> 24) & 0xFF) * inv;
        double az = azRaw * opacityZ, ac = acRaw * opacityC;
        double zr = ((z >> 16) & 0xFF) * inv, zg = ((z >> 8) & 0xFF) * inv, zb = (z & 0xFF) * inv;
        double cr = ((c >> 16) & 0xFF) * inv, cg = ((c >> 8) & 0xFF) * inv, cb = (c & 0xFF) * inv;

        double ao, r, g, b;
        if (mode == DualOrbitLayerBlend.Mix)
        {
            double wsum = opacityZ + opacityC;
            if (wsum <= 0) return 0u;
            double w = opacityC / wsum;
            double am = (1 - w) * azRaw + w * acRaw;
            if (am <= 0) return 0u;
            r = ((1 - w) * azRaw * zr + w * acRaw * cr) / am;
            g = ((1 - w) * azRaw * zg + w * acRaw * cg) / am;
            b = ((1 - w) * azRaw * zb + w * acRaw * cb) / am;
            ao = am * Math.Max(opacityZ, opacityC);
        }
        else
        {
            bool zOnTop = mode == DualOrbitLayerBlend.ZOverC;
            // backdrop (ab, bk*) and source (asrc, src*)
            double ab = zOnTop ? ac : az, asrc = zOnTop ? az : ac;
            double bkr = zOnTop ? cr : zr, bkg = zOnTop ? cg : zg, bkb = zOnTop ? cb : zb;
            double srr = zOnTop ? zr : cr, srg = zOnTop ? zg : cg, srb = zOnTop ? zb : cb;
            ao = asrc + ab * (1 - asrc);
            if (ao <= 0) return 0u;
            r = Channel(bkr, srr, ab, asrc, ao, mode);
            g = Channel(bkg, srg, ab, asrc, ao, mode);
            b = Channel(bkb, srb, ab, asrc, ao, mode);
        }
        return (ToByte(ao) << 24) | (ToByte(r) << 16) | (ToByte(g) << 8) | ToByte(b);

        static double Channel(double back, double src, double ab, double asrc, double ao, DualOrbitLayerBlend m)
        {
            double mixed = m switch
            {
                DualOrbitLayerBlend.Screen => back + src - back * src,
                DualOrbitLayerBlend.Multiply => back * src,
                _ => src,   // normal (COverZ / ZOverC)
            };
            return (asrc * (1 - ab) * src + asrc * ab * mixed + (1 - asrc) * ab * back) / ao;
        }
        static uint ToByte(double v) => (uint)Math.Clamp((int)Math.Round(v * 255.0), 0, 255);
    }

    // Which orbits a field reads: the single-orbit fields need only theirs; every
    // other field needs both (#978).
    private static bool FieldLive(DualOrbitField field, bool zEscaped, bool cEscaped) => field switch
    {
        DualOrbitField.EscapeTimeZ => zEscaped,
        DualOrbitField.EscapeTimeC => cEscaped,
        // #1117 — traps / stripes / TIA are defined for bounded orbits too.
        >= DualOrbitField.TrapZ and <= DualOrbitField.TiaC => true,
        DualOrbitField.OrbitThemeZ => zEscaped,
        DualOrbitField.OrbitThemeC => cEscaped,
        DualOrbitField.DistanceZ => zEscaped,     // #1118
        DualOrbitField.DistanceC => cEscaped,
        DualOrbitField.DualOutline => true,
        DualOrbitField.BasinEntropy or DualOrbitField.UncertaintyExponent => true,   // #1127 (dead via FlagPairDead)
        DualOrbitField.Ftle or DualOrbitField.JacobianAnisotropy => true,           // #1128 (defined for bounded pairs too)
        _ => zEscaped && cEscaped,
    };

    // #615 surround: the orbit(s) the field reads escaped by step 1, so no
    // structure develops. For the parameter plane that is |s| ≥ R for the z-orbit
    // and |c² + s| ≥ R for the c-orbit.
    private static bool FieldOutOfBounds(DualOrbitField field, bool z, bool c)
    {
        return field switch
        {
            DualOrbitField.EscapeTimeZ => z,
            DualOrbitField.EscapeTimeC => c,
            DualOrbitField.TrapZ or DualOrbitField.StripeZ or DualOrbitField.TiaZ or DualOrbitField.OrbitThemeZ
                or DualOrbitField.DistanceZ or DualOrbitField.DualOutline => z,
            DualOrbitField.TrapC or DualOrbitField.StripeC or DualOrbitField.TiaC or DualOrbitField.OrbitThemeC
                or DualOrbitField.DistanceC => c,
            _ => z && c,
        };
    }

    // A live (both-escaped) value must never read exactly 0: SmoothBuffer 0 is the
    // bounded / in-set sentinel that Relief height and histogram paths key on.
    private const double LiveFloor = 1e-3;

    // log2(G_c / G_z) = n_z − n_c exactly (G = log R · 2^−smoothN), on a centred
    // diverging scale: ±span octaves → palette ends, 0 → mid-palette.
    private static double GreenRatioScalar(double smoothZ, double smoothC, double span, int maxIter)
    {
        double octaves = smoothZ - smoothC;
        return Math.Max(LiveFloor, (0.5 + 0.5 * Math.Clamp(octaves / span, -1.0, 1.0)) * maxIter);
    }

    // (θ_c − θ_z) mod 1 at level 1, scaled to [0, maxIter). 0 unless both escape.
    private static double AngleDeltaScalar(double[] argsZ, int nZ, double[] argsC, int nC, int maxIter)
    {
        if (nZ < 0 || nC < 0) return 0.0;
        double d = Frac(LiftToLevel1(argsC, nC) - LiftToLevel1(argsZ, nZ));
        return Math.Max(LiveFloor, d * maxIter);
    }
}
