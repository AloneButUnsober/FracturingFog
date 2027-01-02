// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserBulbCalculator.cs
//
// CPU distance-estimation raymarcher for a 3D escape-time fractal whose
// per-iteration step function is supplied at runtime as a Sandbox-DSL body.
// Conceptually the 3D analogue of UserEquationCalculator: that one drives 2D
// escape-time over Complex; this one drives Mandelbulb-style raymarched 3D over
// Vec3 (or Quat). #27 Phase 3 — the source runs exclusively on the safe
// SandboxBulbExpression / SandboxBulbChain interpreter (no BCL surface, no
// assembly load). The raw-C# Roslyn compile path (WrapUserSource{,Quat,Chain})
// was removed here; a body with no DSL form surfaces an editable error instead
// of executing.
//
// User source: a Sandbox-DSL expression evaluated as
//   Vec3 Step(Vec3 z, Vec3 c, int n)  -> returns new z
//
// DE estimation: no closed-form |dz/dc| for an arbitrary user step, so we
// approximate the Jacobian numerically. Per DE call, four iteration
// trajectories run in lockstep — base c plus three perturbed-c trajectories
// (c + h·êx, c + h·êy, c + h·êz). After iteration, the three column lengths
// (|z_perturbed − z_base| / h) bound the Jacobian; we take the max column
// norm as a conservative spectral-radius proxy. Final DE: 0.5 · r / |J|
// (Lipschitz form). Hubbard–Douady's log(r)·r/|J| only holds for power maps
// z → z^p + c; arbitrary user steps (trig, hyperbolic, polynomial mixes)
// do not have power-law growth, so the log factor distorts surfaces.
//
// Cost: 4× delegate calls per DE iter (vs 1× for the heuristic path). For
// the typical 96-step raymarch × 8 DE iters × 4 normal probes per pixel
// this is the dominant work item — expect frame times in the 30–60 s range
// on midrange CPUs at 800×600. Accuracy is the trade — surfaces stay
// geometrically correct for highly non-conformal maps where the Lipschitz
// proxy would over- or under-estimate.
//
// Surface normals are forward differences on DE field (3 extra probes per
// shaded pixel; base value reused from raymarch hit).

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Calculators;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering.Lighting;

using GpuRoute = FracturingFog.Render.GpuRoute;

namespace FracturingFog;

public sealed class UserBulbCalculator : IFractalCalculator, IStereoEyeCamera, IDepthAovSource, FracturingFog.Rendering.ILowResPreviewCalculator, FracturingFog.Rendering.IAdaptiveAaCalculator, FracturingFog.Render.IGpuRouteSource, FracturingFog.Rendering.IRaymarch3DCameraSource, FracturingFog.Render.IDistanceProbeSource, FracturingFog.Render.IMarchStatsSource
{
    /// <summary>#2515 — how hard the last frame's rays had to work; null when they were not counted (GPU).</summary>
    public FracturingFog.Render.MarchStats? LastMarch { get; private set; }

    /// <summary>#1733 — the camera of the last frame (B3: overlays draw with it).</summary>
    public FracturingFog.Rendering.Raymarch3DCamera? LastCamera { get; private set; }
    /// <summary>#2077 — the distance estimator of the last frame (CameraPathProbe).</summary>
    public Func<double, double, double, double>? LastDistanceEstimator { get; private set; }

    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();

    public double CenterX { get; set; } = 0.0;
    public double CenterY { get; set; } = 0.0;
    public double Zoom { get; set; } = 1.0;
    public int MaxIterations { get; set; } = 96;

    public QualityPreset Quality { get; set; } = QualityPreset.Standard;
    public IColorMap ColorMap { get; set; } = new HsvPalette();

    public bool SupportsZoomPan => true;

    public FractalParameters FractalParameters { get; set; } = new();

    /// <inheritdoc/>
    public double StereoEyeOffset { get; set; }

    /// <inheritdoc/>
    public float[]? DepthBuffer { get; private set; }
    /// <summary>#1734 — publish the depth for the 3D math overlay.</summary>
    public bool DepthRequested { get; set; }

    public string LastError { get; private set; } = string.Empty;
    /// <summary>0-based character index into the most-recent source where the
    /// last parser error occurred. -1 when no error or error has no position.</summary>
    public int LastErrorPosition { get; private set; } = -1;
    /// <summary>Length of the offending substring at <see cref="LastErrorPosition"/>.</summary>
    public int LastErrorLength { get; private set; } = 0;
    /// <summary>#1102 — chain step of the last parse error; -1 = the single source.</summary>
    public int LastErrorStep { get; private set; } = -1;
    public bool IsCompiled => _compiled != null || _compiledQuat != null;

    /// <summary>Closed-form DE pattern detected for the currently-compiled
    /// source. <see cref="AnalyticDEKind.None"/> when no pattern matched
    /// (numerical-Jacobian DE is used in that case).</summary>
    public AnalyticDEPattern AnalyticPattern
        => _compiledQuat is not null && _quatPolynomial is { } map && Leaves(map, ParamValues(_compiledParamNames), FractalParameters.UserBulbJuliaMode || !_mapUsesC,
                Math.Max(1.0, FractalParameters.UserBulbBailout), out var e)
            ? new(AnalyticDEKind.QuatPolynomial, e.Degree) : _analyticPattern;   // #115 — asked now: the sliders decide

    /// <summary>Sample DE for mesh export. Uses currently-compiled fn + params.</summary>
    public double SampleDE(double x, double y, double z)
    {
        if (_compiled == null && _compiledQuat == null) return double.PositiveInfinity;
        double[] pArr = new double[_compiledParamNames.Length + 1];
        var ps = FractalParameters.UserBulbParams;
        if (ps != null)
        {
            for (int i = 0; i < _compiledParamNames.Length; i++)
                pArr[i] = ps.Find(q => q.Name == _compiledParamNames[i])?.Value ?? 0.0;
        }
        pArr[_compiledParamNames.Length] = FractalParameters.UserBulbTime;
        int iter = Math.Max(2, FractalParameters.UserBulbIterations);
        double bailout = Math.Max(1, FractalParameters.UserBulbBailout);
        double jacH = Math.Max(1e-8, FractalParameters.UserBulbJacobianH);
        bool jul = FractalParameters.UserBulbJuliaMode || !_mapUsesC;   // #2384 — as the render starts it
        if (_compiledQuat != null)
        {
            // #115 — exact quaternion square DE when the map is a detected
            // Square and the user opted into DE Mode = Analytic.
            if (_analyticPattern.Kind == AnalyticDEKind.Square
                && FractalParameters.UserBulbDEMode == UserBulbDEModeKind.Analytic)
            {
                return UserBulbQuatExactDE(FractalParameters.UserBulbQuatSliceW,
                    x, y, z, iter, bailout,
                    jul, FractalParameters.UserBulbJuliaCW, FractalParameters.UserBulbJuliaCX,
                    FractalParameters.UserBulbJuliaCY, FractalParameters.UserBulbJuliaCZ);
            }
            if (QuatPolynomialDE(pArr, jul, iter, bailout) is { } exact) return exact.Distance(x, y, z);
            return UserBulbQuatDE(_compiledQuat, FractalParameters.UserBulbQuatSliceW,
                x, y, z, iter, bailout, jacH, pArr,
                jul, FractalParameters.UserBulbJuliaCW, FractalParameters.UserBulbJuliaCX,
                FractalParameters.UserBulbJuliaCY, FractalParameters.UserBulbJuliaCZ);
        }
        if (FractalParameters.UserBulbDEMode == UserBulbDEModeKind.NonEscaping)
            return UserBulbNonEscapingDE(_compiled!, x, y, z, iter, jacH, pArr,
                jul, FractalParameters.UserBulbJuliaCX, FractalParameters.UserBulbJuliaCY, FractalParameters.UserBulbJuliaCZ,
                BuildNonEscaping(pArr));
        return UserBulbDE(_compiled!, x, y, z, iter, bailout, jacH, pArr,
            jul, FractalParameters.UserBulbJuliaCX, FractalParameters.UserBulbJuliaCY, FractalParameters.UserBulbJuliaCZ,
            FractalParameters.UserBulbKifsScale);
    }

    /// <summary>Build a mesh-export distance sampler that SNAPSHOTS the current
    /// compiled kernel + params, with caller-supplied iteration count and
    /// Jacobian step so an export can resolve more geometric detail than the
    /// live render (native raymarchers use analytic DEs; UserBulb's numerical
    /// Jacobian DE is smoother, so higher iterations + a smaller step close the
    /// gap — #112). The returned delegate is independent of later
    /// <see cref="FractalParameters"/> mutation, so it is safe to run on the
    /// off-thread export while the render keeps going. Returns <c>null</c> when
    /// no kernel is compiled.</summary>
    public Func<double, double, double, double>? MakeExportSampler(int iterations, double jacobianH)
    {
        if (_compiled == null && _compiledQuat == null) return null;

        double[] pArr = new double[_compiledParamNames.Length + 1];
        var ps = FractalParameters.UserBulbParams;
        if (ps != null)
            for (int i = 0; i < _compiledParamNames.Length; i++)
                pArr[i] = ps.Find(q => q.Name == _compiledParamNames[i])?.Value ?? 0.0;
        pArr[_compiledParamNames.Length] = FractalParameters.UserBulbTime;

        int iter = Math.Max(2, iterations);
        double jacH = Math.Max(1e-8, jacobianH);
        double bailout = Math.Max(1, FractalParameters.UserBulbBailout);
        bool jul = FractalParameters.UserBulbJuliaMode || !_mapUsesC;   // #2384 — as the render starts it

        if (_compiledQuat != null)
        {
            var fn = _compiledQuat;
            double sliceW = FractalParameters.UserBulbQuatSliceW;
            double jcW = FractalParameters.UserBulbJuliaCW, jcX = FractalParameters.UserBulbJuliaCX;
            double jcY = FractalParameters.UserBulbJuliaCY, jcZ = FractalParameters.UserBulbJuliaCZ;
            // #115 — snapshot exact-DE eligibility; a detected Square + DE Mode
            // Analytic exports the crisp concrete-parity field (numerical
            // Jacobian otherwise). Both branches are race-free (no shared state).
            bool exact = _analyticPattern.Kind == AnalyticDEKind.Square
                && FractalParameters.UserBulbDEMode == UserBulbDEModeKind.Analytic;
            if (exact)
                return (x, y, z) => UserBulbQuatExactDE(sliceW, x, y, z, iter, bailout,
                    jul, jcW, jcX, jcY, jcZ);
            if (QuatPolynomialDE(pArr, jul, iter, bailout) is { } polynomial) return polynomial.Distance;
            return (x, y, z) => UserBulbQuatDE(fn, sliceW, x, y, z, iter, bailout, jacH, pArr,
                jul, jcW, jcX, jcY, jcZ);
        }
        else
        {
            var fn = _compiled!;
            double jcX = FractalParameters.UserBulbJuliaCX, jcY = FractalParameters.UserBulbJuliaCY, jcZ = FractalParameters.UserBulbJuliaCZ;
            double kifsScale = FractalParameters.UserBulbKifsScale;
            // #280 — snapshot NonEscaping eligibility; export must match the
            // rendered surface (numerical Jacobian would be a different object).
            if (FractalParameters.UserBulbDEMode == UserBulbDEModeKind.NonEscaping)
            {
                var ne = BuildNonEscaping(pArr);   // snapshot once for the export loop
                return (x, y, z) => UserBulbNonEscapingDE(fn, x, y, z, iter, jacH, pArr,
                    jul, jcX, jcY, jcZ, ne);
            }
            return (x, y, z) => UserBulbDE(fn, x, y, z, iter, bailout, jacH, pArr,
                jul, jcX, jcY, jcZ, kifsScale);
        }
    }

    /// <summary>#275 — the colour of the bulb's surface for a mesh export: the colour driver and
    /// theme of the render, unlit, for a vertex and its normal. Snapshots the kernel and parameters
    /// like <see cref="MakeExportSampler"/>, whose field is passed as <paramref name="de"/>.
    /// <para>The mesh lies up to half a cell outside the surface, where the orbit is already another
    /// one, so the point first walks down the normal to where a ray would have stopped. The default
    /// driver counts ray steps and depth, which a mesh does not have: it takes the orbit
    /// trap.</para></summary>
    public FracturingFog.Export.SampleSurfaceColor? MakeExportColor(Func<double, double, double, double> de)
    {
        if (_compiled == null && _compiledQuat == null) return null;
        var p = FractalParameters;
        double[] pArr = ParamValues(_compiledParamNames);
        var fn = _compiled; var fnQ = _compiledQuat;
        bool quat = fnQ != null, jul = p.UserBulbJuliaMode || !_mapUsesC;
        double sliceW = p.UserBulbQuatSliceW, bailout = Math.Max(1, p.UserBulbBailout), eps = Math.Max(1e-6, p.UserBulbEpsilon);
        int iter = Math.Max(2, p.UserBulbIterations), axis = p.UserBulbIterComponentAxis;
        double jcW = p.UserBulbJuliaCW, jcX = p.UserBulbJuliaCX, jcY = p.UserBulbJuliaCY, jcZ = p.UserBulbJuliaCZ;
        double tx = p.UserBulbOrbitTrapX, ty = p.UserBulbOrbitTrapY, tz = p.UserBulbOrbitTrapZ;
        var driver = p.UserBulbColorDriver == BulbColorDriver.StepDepth ? BulbColorDriver.OrbitTrap : p.UserBulbColorDriver;
        var map = ColorMap;
        return (x, y, z, nx, ny, nz) =>
        {
            double first = de(x, y, z), down = 0, d = first;
            for (int k = 0; k < 16 && d >= eps && down <= 4 * first; k++)
            {
                down += d;
                d = de(x - nx * down, y - ny * down, z - nz * down);
            }
            if (!(d < eps)) down = 0;   // no surface below: a vertex on noise keeps its own place
            var cm = EvalColorMetrics(fn, fnQ, quat, sliceW, x - nx * down, y - ny * down, z - nz * down, iter, bailout, pArr,
                jul, jcW, jcX, jcY, jcZ, tx, ty, tz);
            float nA = (float)nx, nB = (float)ny;
            float value = DriverValue(driver, in cm, (nx, ny, nz), axis, ref nA, ref nB);
            return (uint)map.Map(value, 0f, 256, nA, nB) | 0xFF000000u;
        };
    }

    // What the colour map is given at a surface point, for every driver but StepDepth (the ray's own).
    // An orbit that ended in NaN gives 0. The GPU twin is UserBulbShadeKernel.DriverValue.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float DriverValue(BulbColorDriver driver, in ColorMetrics cm, (double X, double Y, double Z) nrm,
        int iterAxis, ref float nA, ref float nB)
    {
        switch (driver)
        {
            case BulbColorDriver.OrbitTrap:
                return (float)(double.IsInfinity(cm.TrapMin) ? 0 : cm.TrapMin * 128.0);
            case BulbColorDriver.EscapeAngle:
                return NotNaN((float)((cm.EscapeAngle + Math.PI) * (128.0 / Math.PI)));
            case BulbColorDriver.FinalMagnitude:
                return cm.FinalR * 32.0 < 255.0 ? (float)(cm.FinalR * 32.0) : 255f;
            case BulbColorDriver.IterComponent:
                double comp = iterAxis == 1 ? cm.FinalZ.Y : iterAxis == 2 ? cm.FinalZ.Z : cm.FinalZ.X;
                return NotNaN((float)((comp + 2.0) * 64.0));
            default:   // Normal
                nA = (float)nrm.Y; nB = (float)nrm.Z;
                return (float)((nrm.X + 1.0) * 128.0);
        }
    }

    private static float NotNaN(float v) => float.IsNaN(v) ? 0f : v;

    // One launch of a User Bulb kernel: output, settings, depth / normal / HDR buffers, albedo table.
    private delegate bool GpuBulbRun(uint[] output, GpuRenderParams q, float[]? depth, float[]? normal, float[]? hdr, uint[] albedo);

    /// <summary>When true, render at half resolution and nearest-upscale into
    /// ColorBuffer. Used by MainForm during camera drag for interactive frame
    /// rate; full-res render fires after drag ends.</summary>
    public bool LowResPreview { get; set; } = false;
    /// <summary>#1373 — the host preview stage's scale for the next frame (null: the default).</summary>
    public double? LowResPreviewScaleOverride { get; set; }

    /// <summary>#1382 — adaptive anti-aliasing (Supersampling.AccumulateAlt): with a
    /// mask the CPU march computes only the marked pixels of a jittered sample.</summary>
    public byte[]? PixelMask { get; set; }
    public FracturingFog.Rendering.AdaptiveAa AdaptiveAa => FracturingFog.Rendering.AdaptiveAa.From(FractalParameters);
    public bool MaskExact => FractalParameters is { } maskFp && ScreenSpacePost.PixelLocal3D(maskFp.Lighting);

    private Func<Vec3, Vec3, int, double[], Vec3>? _compiled;
    private Func<Quat, Quat, int, double[], Quat>? _compiledQuat;
    private string[] _compiledParamNames = Array.Empty<string>();
    private string _compiledSource = string.Empty;
    private UserBulbAxisModeKind _compiledAxisMode = UserBulbAxisModeKind.Vec3;
    private UserBulbCompilerKind _compiledCompiler = UserBulbCompilerKind.Roslyn;
    private AnalyticDEPattern _analyticPattern = new(AnalyticDEKind.None, 0);
    // #115 — the compiled quaternion map with its derivative; null when it is no polynomial, and for
    // the plain square, which has its own estimate.
    private UserBulbQuatPolynomial? _quatPolynomial;

    /// <summary>#115 — a quaternion polynomial's distance with the present sliders and constant.</summary>
    private sealed record QuatPolynomialField(UserBulbQuatPolynomial Map, QuatEscape Escape, double SliceW, int Iterations, double Bailout, double Skin,
        bool Julia, Quat Constant, double[] Params)
    {
        public double Distance(double x, double y, double z) => Map.Distance(Escape, SliceW, x, y, z, Iterations, Bailout, Skin, Julia, Constant, Params);
    }

    /// <summary>The exact distance of DE mode Analytic, or null where the numerical one stays.
    /// <paramref name="skin"/>: see <see cref="UserBulbQuatPolynomial.Distance"/>; 0 for a mesh.</summary>
    private QuatPolynomialField? QuatPolynomialDE(double[] pArr, bool julia, int iterations, double bailout, double skin = 0)
    {
        var p = FractalParameters;
        if (_quatPolynomial is null || _compiledQuat is null || p.UserBulbDEMode != UserBulbDEModeKind.Analytic) return null;
        return Leaves(_quatPolynomial, pArr, julia, bailout, out var escape)
            ? new(_quatPolynomial, escape, p.UserBulbQuatSliceW, iterations, bailout, skin, julia, JuliaConstant, pArr) : null;
    }

    private Quat JuliaConstant => new(FractalParameters.UserBulbJuliaCW, FractalParameters.UserBulbJuliaCX, FractalParameters.UserBulbJuliaCY, FractalParameters.UserBulbJuliaCZ);

    private bool Leaves(UserBulbQuatPolynomial map, double[] pArr, bool julia, double bailout, out QuatEscape escape)
    {
        // Outside Julia mode c is the point: at most the cull sphere's edge, off the origin by the slice.
        double reach = Math.Max(0.1, FractalParameters.UserBulbCullRadius), slice = FractalParameters.UserBulbQuatSliceW;
        return map.TryEscape(pArr, julia ? JuliaConstant : null, Math.Sqrt(reach * reach + slice * slice), bailout, out escape);
    }
    // #281 — optional user-authored NonEscaping dr body (vec mode only). When
    // present it supplies the running-derivative recurrence for the NonEscaping
    // DE; otherwise the runner uses the numerical two-trajectory tangent (#280).
    private SandboxBulbExpression? _deBody;
    private ThreadLocal<SbxVal3[]>? _deBodyEnv;
    private string _compiledDeBody = string.Empty;
    // #2228 — optional distance body: this iteration's distance candidate (default 1/dr).
    private SandboxBulbExpression? _distBody;
    private ThreadLocal<SbxVal3[]>? _distBodyEnv;
    private string _compiledDistBody = string.Empty;
    private string? _gateParamNames;
    // True when the compiled step references the sample point `c`. Maps that
    // don't (pure z-folds: KIFS Menger/Sierpinski, Kaleidoscopic-IFS chains)
    // are position-independent under the Mandelbrot seeding (z=0, c=point) and
    // render blank; they need the orbit seeded AT the sample point instead.
    // Default true = classic z=0 + c seeding (safe for z^p+c style maps).
    private bool _mapUsesC = true;
    private readonly UserBulbTemporalCache _cache = new();
    private UserBulbGpuCalculator? _gpu;
    private UserBulbSandboxGpuCompiler? _sandboxGpu;

    public UserBulbCalculator(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        Width = width;
        Height = height;
        ColorBuffer = new uint[width * height];
    }

    /// <summary>
    /// Compiles the user source. Body of:
    ///   Vec3 Step(Vec3 z, Vec3 c, int n) { ... }
    /// Available APIs: full System.Math (re-exported via static import) and
    /// Vec3 (FracturingFog.Models). Vec3 exposes Sin/Cos/Sinh/Cosh/etc as
    /// component-wise statics so users can write Vec3.Sin(z) or just use
    /// Math.Sin(z.X) inside a `new Vec3(...)`.
    /// </summary>
    /// <summary>True when <paramref name="source"/> references the sample
    /// point `c` as a standalone identifier (ignoring `//` and block comments).
    /// Used to pick the orbit seeding convention: maps that use `c` seed at
    /// z=0 (Mandelbrot style); maps that don't seed at the sample point (KIFS
    /// style) so they aren't position-invariant.</summary>
    private static bool SourceReferencesC(string? source)
    {
        if (string.IsNullOrEmpty(source)) return false;
        // Strip comments so `c` in prose ("try c instead of...") doesn't count.
        string stripped = Regex.Replace(source, @"//[^\n]*", " ");
        stripped = Regex.Replace(stripped, @"/\*.*?\*/", " ", RegexOptions.Singleline);
        return Regex.IsMatch(stripped, @"\bc\b");
    }

    /// <summary>#1110 — the step runs on the typed Expression-tree compile (no
    /// SbxVal3 on the hot path). False on the dynamic #283 delegate or the
    /// interpreter; the reason is in <see cref="TypedFallbackReason"/>.</summary>
    public bool IsTypedCompiled { get; private set; }

    /// <summary>#1110 — why the typed compile fell back (null when it didn't).</summary>
    public string? TypedFallbackReason { get; private set; }

    public void Compile(string source)
    {
        IsTypedCompiled = false;
        TypedFallbackReason = null;
        LastErrorPosition = -1;
        LastErrorLength = 0;
        LastErrorStep = -1;
        var chain = FractalParameters.UserBulbChain;
        bool useChain = chain != null && chain.Count > 0;

        // Decide the orbit seeding convention. A step that never references the
        // sample point `c` (KIFS folds, Kaleidoscopic-IFS) is position-invariant
        // under z=0 seeding and would render blank; seed such maps at the point.
        if (useChain)
        {
            _mapUsesC = false;
            foreach (var st in chain!)
                if (SourceReferencesC(st.Source)) { _mapUsesC = true; break; }
        }
        else
        {
            _mapUsesC = SourceReferencesC(source);
        }

        if (!useChain && string.IsNullOrWhiteSpace(source))
        {
            _compiled = null;
            _compiledQuat = null;
            LastError = "Source is empty";
            return;
        }

        var axisMode = FractalParameters.UserBulbAxisMode;
        var paramNames = ValidateAndExtractParamNames(FractalParameters.UserBulbParams);

        // #27 Phase 3 — the Sandbox DSL is the only compiler. The raw-C# Roslyn
        // path (WrapUserSource{,Quat,Chain} + full-BCL CSharpCompilation) and
        // its trusted-origin fallback were removed here. The persisted
        // FractalParameters.UserBulbCompiler selector is ignored; a raw-C# body
        // (or any construct with no DSL form) fails the DSL parse below and
        // surfaces an editable error rather than executing. No origin gate is
        // needed because the interpreter has no BCL surface.
        if (axisMode == UserBulbAxisModeKind.Quat)
        {
            if (useChain) CompileSandboxChainQuat(chain!, paramNames);
            else CompileSandboxQuat(source, paramNames);
        }
        else
        {
            if (useChain) CompileSandboxChain(chain!, paramNames);
            else CompileSandbox(source, paramNames);
        }

        // #281 / #2228 — compile the optional NonEscaping dr and distance bodies (vec
        // mode only). A parse failure surfaces via LastError but does NOT invalidate the
        // step: the NonEscaping runner falls back to the numerical tangent / 1/dr.
        CompileDeBody(axisMode, paramNames);
        CompileDistanceBody(axisMode, paramNames);
    }

    /// <summary>#281 — parse the user-authored NonEscaping <c>dr</c> body into a
    /// scalar Sandbox expression. In scope: z, c, n, the named params, animation
    /// <c>t</c>, and the previous <c>dr</c> / <c>de</c> (injected as trailing
    /// scalars). Vec3 axis mode only — NonEscaping is not wired for Quat. On any
    /// failure the body is dropped (null) and the runner uses the tangent
    /// estimate; the message is appended to <see cref="LastError"/> so the editor
    /// can surface it without discarding a valid step compile.</summary>
    private void CompileDeBody(UserBulbAxisModeKind axisMode, string[] paramNames)
    {
        _deBody = null;
        _deBodyEnv = null;
        string body = FractalParameters.UserBulbDeBody ?? string.Empty;
        _compiledDeBody = body;
        if (axisMode != UserBulbAxisModeKind.Vec3 || string.IsNullOrWhiteSpace(body))
            return;
        try
        {
            var expr = SandboxBulbExpression.Parse(body, RecurrenceNames(paramNames));
            expr.TryCompile(quatMode: false);   // #283 / #1110 — typed JIT of the dr recurrence, #27-safe.
            int envSize = expr.EnvSize;
            _deBodyEnv = new ThreadLocal<SbxVal3[]>(() => new SbxVal3[envSize]);
            _deBody = expr;
        }
        catch (Exception ex)
        {
            _deBody = null;
            _deBodyEnv = null;
            string msg = "DE body: " + ex.Message;
            LastError = string.IsNullOrEmpty(LastError) ? msg : LastError + "  |  " + msg;
        }
    }

    /// <summary>The scalars both NonEscaping bodies see, in the order <see cref="BuildNonEscaping"/>
    /// fills them: the named params, t, dr, de, offset. #2228 — <c>offset</c> is 1, or 0 in Julia
    /// mode (the d c / d c term), so one body serves both; a user's own parameter called
    /// <c>offset</c> keeps its meaning (an empty name takes the place without binding it).</summary>
    private static System.Collections.Generic.List<string> RecurrenceNames(string[] paramNames)
        => new(paramNames) { "t", "dr", "de", Array.IndexOf(paramNames, "offset") < 0 ? "offset" : "" };

    /// <summary>#2228 — parse the distance body. Same rules as <see cref="CompileDeBody"/>, with the
    /// post-step <c>z</c> and the vector <c>zPre</c>. A body that returns a vec is refused.</summary>
    private void CompileDistanceBody(UserBulbAxisModeKind axisMode, string[] paramNames)
    {
        _distBody = null;
        _distBodyEnv = null;
        string body = FractalParameters.UserBulbDistanceBody ?? string.Empty;
        _compiledDistBody = body;
        if (axisMode != UserBulbAxisModeKind.Vec3 || string.IsNullOrWhiteSpace(body))
            return;
        try
        {
            var expr = SandboxBulbExpression.Parse(body, RecurrenceNames(paramNames), "zPre");
            int envSize = expr.EnvSize;
            var probe = new SbxVal3[envSize];
            Array.Fill(probe, SbxVal3.R(1.0));
            probe[SandboxBulbExpression.SlotZ] = probe[SandboxBulbExpression.SlotC] = SbxVal3.V(new Vec3(0.5, 0.5, 0.5));
            if (expr.Root.Eval(probe).Kind != SbxKind.Real)
                throw new InvalidOperationException("the result must be a number, not a vec (use length(…) or a component).");
            expr.TryCompile(quatMode: false);
            _distBodyEnv = new ThreadLocal<SbxVal3[]>(() => new SbxVal3[envSize]);
            _distBody = expr;
        }
        catch (Exception ex)
        {
            string msg = "Distance body: " + ex.Message;
            LastError = string.IsNullOrEmpty(LastError) ? msg : LastError + "  |  " + msg;
        }
    }

    /// <summary>Compile via SandboxBulbExpression interpreter. Adapter delegate
    /// matches Roslyn signature so the raymarch loop stays compiler-agnostic.
    /// Per-thread env scratch avoids per-Step allocation.</summary>
    private void CompileSandbox(string source, string[] paramNames)
    {
        try
        {
            var extras = new System.Collections.Generic.List<string>(paramNames.Length + 1);
            extras.AddRange(paramNames);
            extras.Add("t");
            var expr = SandboxBulbExpression.Parse(source, extras);
            // #283 — JIT the AST (System.Linq.Expressions, #27-safe). Silent
            // fallback to the interpreter on failure; the probe below exercises
            // whichever path is now active.
            expr.TryCompile(quatMode: false);   // #1110 — typed when kinds resolve
            IsTypedCompiled = expr.IsTypedCompiled(false);
            TypedFallbackReason = expr.TypedFallbackReason;
            int envSize = expr.EnvSize;
            var envLocal = new System.Threading.ThreadLocal<SbxVal3[]>(() => new SbxVal3[envSize]);
            Func<Vec3, Vec3, int, double[], Vec3> fn = (z, c, n, pp) =>
                expr.EvalStep(z, c, n, envLocal.Value!, pp.AsSpan());

            // Probe.
            double[] probeParams = new double[paramNames.Length + 1];
            Vec3 probe;
            try
            {
                probe = fn(Vec3.Zero, new Vec3(0.5, 0.5, 0.5), 0, probeParams);
                if (!double.IsFinite(probe.X + probe.Y + probe.Z))
                    probe = fn(Vec3.Zero, new Vec3(0.5, 0.5, 0.5), 0, ParamValues(paramNames));
                // #2231 — a non-escaping orbit starts at the sample point, never at 0, so a polar
                // step (acos(z.z/length(z))) only has to work away from it.
                if (!double.IsFinite(probe.X + probe.Y + probe.Z) && FractalParameters.UserBulbDEMode == UserBulbDEModeKind.NonEscaping)
                    probe = fn(new Vec3(0.5, 0.4, 0.3), new Vec3(0.5, 0.4, 0.3), 0, ParamValues(paramNames));
            }
            catch (Exception probeEx)
            { LastError = $"Step function threw on probe: {probeEx.Message}"; _compiled = null; _compiledQuat = null; return; }
            if (!double.IsFinite(probe.X) || !double.IsFinite(probe.Y) || !double.IsFinite(probe.Z))
            { LastError = "Step function returned non-finite components on probe input."; _compiled = null; _compiledQuat = null; return; }

            _compiled = fn;
            _compiledQuat = null;
            _compiledSource = source;
            _compiledAxisMode = UserBulbAxisModeKind.Vec3;
            _compiledCompiler = UserBulbCompilerKind.Sandbox;
            _compiledParamNames = paramNames;
            _analyticPattern = UserBulbAnalyticDE.DetectSandbox(expr.Root);
            LastError = string.Empty;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            if (ex is SbxParseException spe) { LastErrorPosition = spe.Position; LastErrorLength = spe.Length; LastErrorStep = spe.StepIndex; }
            _compiled = null;
            _compiledQuat = null;
        }
    }

    /// <summary>Sandbox compiler for Quat axis mode. Parses the same DSL, but
    /// evaluates with Quat-tagged z/c slots and returns a Quat→Quat delegate.</summary>
    private void CompileSandboxQuat(string source, string[] paramNames)
    {
        try
        {
            var extras = new System.Collections.Generic.List<string>(paramNames.Length + 1);
            extras.AddRange(paramNames);
            extras.Add("t");
            var expr = SandboxBulbExpression.Parse(source, extras);
            expr.TryCompile(quatMode: true);   // #283 / #1110 — typed JIT, #27-safe, silent fallback.
            IsTypedCompiled = expr.IsTypedCompiled(true);
            TypedFallbackReason = expr.TypedFallbackReason;
            int envSize = expr.EnvSize;
            var envLocal = new System.Threading.ThreadLocal<SbxVal3[]>(() => new SbxVal3[envSize]);
            Func<Quat, Quat, int, double[], Quat> fnQ = (z, c, n, pp) =>
                expr.EvalStepQuat(z, c, n, envLocal.Value!, pp.AsSpan());

            double[] probeParams = new double[paramNames.Length + 1];
            Quat probe;
            try
            {
                probe = fnQ(Quat.Zero, new Quat(0.5, 0.5, 0.5, 0.5), 0, probeParams);
                if (!double.IsFinite(probe.W + probe.X + probe.Y + probe.Z))
                    probe = fnQ(Quat.Zero, new Quat(0.5, 0.5, 0.5, 0.5), 0, ParamValues(paramNames));
            }
            catch (Exception probeEx)
            { LastError = $"Step function threw on probe: {probeEx.Message}"; _compiled = null; _compiledQuat = null; return; }
            if (!double.IsFinite(probe.W) || !double.IsFinite(probe.X) || !double.IsFinite(probe.Y) || !double.IsFinite(probe.Z))
            { LastError = "Step function returned non-finite components on probe input."; _compiled = null; _compiledQuat = null; return; }

            _compiled = null;
            _compiledQuat = fnQ;
            _compiledSource = source;
            _compiledAxisMode = UserBulbAxisModeKind.Quat;
            _compiledCompiler = UserBulbCompilerKind.Sandbox;
            _compiledParamNames = paramNames;
            // #1100 — detect q² + c so DE Mode = Analytic reaches the exact
            // quaternion DE (#115) again.
            _analyticPattern = UserBulbAnalyticDE.DetectSandboxQuat(expr.Root);
            _quatPolynomial = _analyticPattern.Kind == AnalyticDEKind.None ? UserBulbQuatPolynomial.TryCreate(expr, out _) : null;
            LastError = string.Empty;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            if (ex is SbxParseException spe) { LastErrorPosition = spe.Position; LastErrorLength = spe.Length; LastErrorStep = spe.StepIndex; }
            _compiled = null;
            _compiledQuat = null;
        }
    }

    private void CompileSandboxChainQuat(System.Collections.Generic.List<UserBulbChainStep> steps, string[] paramNames)
    {
        try
        {
            var extras = new System.Collections.Generic.List<string>(paramNames.Length + 1);
            extras.AddRange(paramNames);
            extras.Add("t");
            var chain = SandboxBulbChain.Parse(steps, extras);
            chain.TryCompile(quatMode: true);   // #1110 — typed JIT; dynamic per step, then the interpreter, as fallbacks
            IsTypedCompiled = chain.IsTypedCompiled(true);
            TypedFallbackReason = chain.TypedFallbackReason;
            int envSize = chain.EnvSize;
            var envLocal = new System.Threading.ThreadLocal<SbxVal3[]>(() => new SbxVal3[envSize]);
            Func<Quat, Quat, int, double[], Quat> fnQ = (z, c, n, pp) =>
                chain.EvalStepQuat(z, c, n, envLocal.Value!, pp.AsSpan());

            double[] probeParams = new double[paramNames.Length + 1];
            Quat probe;
            try
            {
                probe = fnQ(Quat.Zero, new Quat(0.5, 0.5, 0.5, 0.5), 0, probeParams);
                if (!double.IsFinite(probe.W + probe.X + probe.Y + probe.Z))
                    probe = fnQ(Quat.Zero, new Quat(0.5, 0.5, 0.5, 0.5), 0, ParamValues(paramNames));
            }
            catch (Exception probeEx)
            { LastError = $"Step function threw on probe: {probeEx.Message}"; _compiled = null; _compiledQuat = null; return; }
            if (!double.IsFinite(probe.W) || !double.IsFinite(probe.X) || !double.IsFinite(probe.Y) || !double.IsFinite(probe.Z))
            { LastError = "Step function returned non-finite components on probe input."; _compiled = null; _compiledQuat = null; return; }

            _compiled = null;
            _compiledQuat = fnQ;
            _compiledSource = string.Join("\n##\n", steps.ConvertAll(s => s.OutputName + ":" + s.Source));
            _compiledAxisMode = UserBulbAxisModeKind.Quat;
            _compiledCompiler = UserBulbCompilerKind.Sandbox;
            _compiledParamNames = paramNames;
            _quatPolynomial = UserBulbQuatPolynomial.TryCreate(chain, out _);
            _analyticPattern = new AnalyticDEPattern(AnalyticDEKind.None, 0);
            LastError = string.Empty;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            if (ex is SbxParseException spe) { LastErrorPosition = spe.Position; LastErrorLength = spe.Length; LastErrorStep = spe.StepIndex; }
            _compiled = null;
            _compiledQuat = null;
        }
    }

    /// <summary>Compile a chain of Sandbox steps. Each step references prior
    /// step outputs by name. Final z = last step's return.</summary>
    private void CompileSandboxChain(System.Collections.Generic.List<UserBulbChainStep> steps, string[] paramNames)
    {
        try
        {
            var extras = new System.Collections.Generic.List<string>(paramNames.Length + 1);
            extras.AddRange(paramNames);
            extras.Add("t");
            var chain = SandboxBulbChain.Parse(steps, extras);
            chain.TryCompile(quatMode: false);   // #1110 — typed JIT; dynamic per step, then the interpreter, as fallbacks
            IsTypedCompiled = chain.IsTypedCompiled(false);
            TypedFallbackReason = chain.TypedFallbackReason;
            int envSize = chain.EnvSize;
            var envLocal = new System.Threading.ThreadLocal<SbxVal3[]>(() => new SbxVal3[envSize]);
            Func<Vec3, Vec3, int, double[], Vec3> fn = (z, c, n, pp) =>
                chain.EvalStep(z, c, n, envLocal.Value!, pp.AsSpan());

            double[] probeParams = new double[paramNames.Length + 1];
            Vec3 probe;
            try
            {
                probe = fn(Vec3.Zero, new Vec3(0.5, 0.5, 0.5), 0, probeParams);
                if (!double.IsFinite(probe.X + probe.Y + probe.Z))
                    probe = fn(Vec3.Zero, new Vec3(0.5, 0.5, 0.5), 0, ParamValues(paramNames));
                // #2231 — a non-escaping orbit starts at the sample point, never at 0, so a polar
                // step (acos(z.z/length(z))) only has to work away from it.
                if (!double.IsFinite(probe.X + probe.Y + probe.Z) && FractalParameters.UserBulbDEMode == UserBulbDEModeKind.NonEscaping)
                    probe = fn(new Vec3(0.5, 0.4, 0.3), new Vec3(0.5, 0.4, 0.3), 0, ParamValues(paramNames));
            }
            catch (Exception probeEx)
            { LastError = $"Step function threw on probe: {probeEx.Message}"; _compiled = null; _compiledQuat = null; return; }
            if (!double.IsFinite(probe.X) || !double.IsFinite(probe.Y) || !double.IsFinite(probe.Z))
            { LastError = "Step function returned non-finite components on probe input."; _compiled = null; _compiledQuat = null; return; }

            _compiled = fn;
            _compiledQuat = null;
            _compiledSource = string.Join("\n##\n", steps.ConvertAll(s => s.OutputName + ":" + s.Source));
            _compiledAxisMode = UserBulbAxisModeKind.Vec3;
            _compiledCompiler = UserBulbCompilerKind.Sandbox;
            _compiledParamNames = paramNames;
            // Chain analytic-DE detection: applies when the final step's
            // power-map operand traces back through Lipschitz-≤1 folds.
            // AcceptAuto in DE mode = Auto catches mis-detects at runtime.
            _analyticPattern = UserBulbAnalyticDE.DetectSandboxChain(chain);
            LastError = string.Empty;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            if (ex is SbxParseException spe) { LastErrorPosition = spe.Position; LastErrorLength = spe.Length; LastErrorStep = spe.StepIndex; }
            _compiled = null;
            _compiledQuat = null;
        }
    }

    private static readonly System.Text.RegularExpressions.Regex IdentRe =
        new(@"^[A-Za-z_][A-Za-z0-9_]*$");

    private static readonly System.Collections.Generic.HashSet<string> ReservedParamNames = new() { "t", "z", "c", "n", "dr", "de" };

    private static string[] ValidateAndExtractParamNames(System.Collections.Generic.List<UserBulbParam> ps)
    {
        if (ps == null || ps.Count == 0) return Array.Empty<string>();
        var seen = new System.Collections.Generic.HashSet<string>();
        var names = new System.Collections.Generic.List<string>(ps.Count);
        foreach (var p in ps)
        {
            if (string.IsNullOrWhiteSpace(p.Name)) continue;
            if (!IdentRe.IsMatch(p.Name)) continue;
            if (ReservedParamNames.Contains(p.Name)) continue;
            if (!seen.Add(p.Name)) continue;
            names.Add(p.Name);
        }
        return names.ToArray();
    }

    /// <summary>#2228 — the parameters' current values and the time, in the order a compiled step
    /// takes them. The compile check tries a step with every parameter at 0 first, then with these:
    /// a map that divides by a parameter is only undefined at 0.</summary>
    private double[] ParamValues(string[] names)
    {
        var v = new double[names.Length + 1];
        for (int i = 0; i < names.Length; i++)
            v[i] = FractalParameters.UserBulbParams?.Find(q => q.Name == names[i])?.Value ?? 0.0;
        v[names.Length] = FractalParameters.UserBulbTime;
        return v;
    }

    /// <summary>#1173-M — GPU route of the last frame (GPU, or CPU and why).</summary>
    public GpuRoute LastGpuRoute { get; private set; }

    public void Calculate(CancellationToken ct = default)
    {
        DepthBuffer = null;   // #1009 — never describe an older frame
        if (PixelMask is null) LastMarch = null;   // #2515: an anti-aliasing pass over some pixels keeps the frame's own
        // Lazy compile / recompile when source, chain, or axis mode changes.
        string chainKey = FractalParameters.UserBulbChain == null || FractalParameters.UserBulbChain.Count == 0
            ? string.Empty
            : string.Join("\n##\n", FractalParameters.UserBulbChain.ConvertAll(s => s.OutputName + ":" + s.Source));
        string effectiveSource = string.IsNullOrEmpty(chainKey)
            ? (FractalParameters.UserBulbSource ?? string.Empty)
            : chainKey;
        // #27 Phase 3 — the compiler selector no longer participates: the
        // Sandbox DSL is the only path, so a recompile is driven purely by
        // source / axis-mode changes.
        string names = FractalParameters.UserBulbParams == null ? string.Empty
            : string.Join("\n", FractalParameters.UserBulbParams.ConvertAll(q => q.Name));
        bool needsCompile =
            (_compiled == null && _compiledQuat == null)
            || _compiledAxisMode != FractalParameters.UserBulbAxisMode
            || effectiveSource != _compiledSource
            // #281 — DE body edits must re-parse (it compiles alongside the step).
            || (FractalParameters.UserBulbDeBody ?? string.Empty) != _compiledDeBody
            || (FractalParameters.UserBulbDistanceBody ?? string.Empty) != _compiledDistBody   // #2228
            || names != _gateParamNames;   // #2318 — a recalled region can bring other parameters to the same text
        _gateParamNames = names;
        if (needsCompile && (!string.IsNullOrWhiteSpace(FractalParameters.UserBulbSource) || !string.IsNullOrEmpty(chainKey)))
        {
            Compile(FractalParameters.UserBulbSource ?? string.Empty);
            _compiledSource = effectiveSource;
        }

        var fn = _compiled;
        var fnQ = _compiledQuat;
        bool quatMode = FractalParameters.UserBulbAxisMode == UserBulbAxisModeKind.Quat;
        if ((quatMode && fnQ == null) || (!quatMode && fn == null))
        {
            Array.Clear(ColorBuffer);
            uint bg = ColorMap.InSetColor;
            for (int i = 0; i < ColorBuffer.Length; i++) ColorBuffer[i] = bg;
            return;
        }
        double sliceW = FractalParameters.UserBulbQuatSliceW;

        // Build param-value array matching compiled names plus trailing time
        // slot. Out-of-band edits (added/removed params since compile) result
        // in 0-fills; recompile triggers when names change via dialog.
        double[] pArr = new double[_compiledParamNames.Length + 1];
        var ps = FractalParameters.UserBulbParams;
        if (ps != null)
        {
            for (int i = 0; i < _compiledParamNames.Length; i++)
            {
                var entry = ps.Find(q => q.Name == _compiledParamNames[i]);
                pArr[i] = entry?.Value ?? 0.0;
            }
        }
        pArr[_compiledParamNames.Length] = FractalParameters.UserBulbTime;

        bool juliaMode = FractalParameters.UserBulbJuliaMode;
        // A map that never references `c` is position-invariant under z=0
        // seeding (blank render). Seed it at the sample point instead — this is
        // exactly the Julia-mode seeding path (perturb the point, c held const),
        // and with jc defaulting to 0 the unused `c` is harmless. Real Julia
        // mode still forces point-seeding regardless.
        if (!_mapUsesC) juliaMode = true;
        double jcX = FractalParameters.UserBulbJuliaCX;
        double jcY = FractalParameters.UserBulbJuliaCY;
        double jcZ = FractalParameters.UserBulbJuliaCZ;
        double jcW = FractalParameters.UserBulbJuliaCW;
        var colorDriver = FractalParameters.UserBulbColorDriver;
        double trapX = FractalParameters.UserBulbOrbitTrapX;
        double trapY = FractalParameters.UserBulbOrbitTrapY;
        double trapZ = FractalParameters.UserBulbOrbitTrapZ;
        int iterAxis = FractalParameters.UserBulbIterComponentAxis;

        bool clipEnabled = FractalParameters.UserBulbClipPlaneEnabled;
        var (clipNX, clipNY, clipNZ) = Normalize3(
            FractalParameters.UserBulbClipPlaneNX,
            FractalParameters.UserBulbClipPlaneNY,
            FractalParameters.UserBulbClipPlaneNZ);
        double clipD = FractalParameters.UserBulbClipPlaneD;

        // Lighting: the three lights, shadow and sky come from FractalParameters.Lighting (read as
        // fx below); the dialog edits it directly (#2307). Only its AO / fog knobs are separate.
        int aoSamples = FractalParameters.UserBulbAOSamples;
        double aoStrength = FractalParameters.UserBulbAOStrength;
        double fogDensity = FractalParameters.UserBulbFogDensity;

        ColorMap.MaxIterations = 256;

        bool lowRes = LowResPreview;
        int fullW = Width;
        int fullH = Height;
        int ss = lowRes ? 1 : Math.Clamp(FractalParameters.UserBulbSuperSample, 1, 4);
        // #1373 — the host preview stage may ask for its own scale; else the ½ preview.
        var lrDims = LowResPreviewScaleOverride is { } lrs
            ? FracturingFog.Rendering.LowResPreview.ComputeDims(fullW, fullH, FracturingFog.Rendering.LowResPreview.EffectiveScale(true, lrs, 0.5))
            : new FracturingFog.Rendering.LowResPreview.Dims(Math.Max(1, fullW / 2), Math.Max(1, fullH / 2));
        int width = lowRes ? lrDims.Width : fullW * ss;
        int height = lowRes ? lrDims.Height : fullH * ss;
        uint[] renderBuffer = (lowRes || ss > 1) ? new uint[width * height] : ColorBuffer;
        int deIter = Math.Max(2, FractalParameters.UserBulbIterations);
        int maxSteps = Math.Max(16, FractalParameters.UserBulbMaxSteps);
        double eps = Math.Max(1e-5, FractalParameters.UserBulbEpsilon);
        double bailout = Math.Max(1.0, FractalParameters.UserBulbBailout);
        double jacH = Math.Max(1e-8, FractalParameters.UserBulbJacobianH);
        double cullRadius = Math.Max(0.1, FractalParameters.UserBulbCullRadius);
        double cullRadiusSq = cullRadius * cullRadius;
        // > 0 engages the scalar KIFS/Mandelbox running-derivative DE (Vec3
        // path only) instead of the numerical Jacobian. See UserBulbDE.
        double kifsScale = quatMode ? 0.0 : FractalParameters.UserBulbKifsScale;

        // DE mode selection. Auto: use analytic if pattern detected AND probe agrees.
        // Vec3-only (fn is null in Quat mode; quat has its own exact-DE path below).
        var deMode = FractalParameters.UserBulbDEMode;
        bool useAnalytic =
            !quatMode && !juliaMode && kifsScale <= 0.0 && (
                (deMode == UserBulbDEModeKind.Analytic && _analyticPattern.Kind != AnalyticDEKind.None)
                || (deMode == UserBulbDEModeKind.Auto && _analyticPattern.Kind != AnalyticDEKind.None
                    && UserBulbAnalyticDE.AcceptAuto(fn!, _analyticPattern, deIter, bailout, jacH, pArr)));
        double analyticPower = _analyticPattern.Power;

        // #280 — Non-escaping DE (vec mode only). Seeds at the sample point,
        // running min(1/dr), stability clamp instead of escape. Mutually
        // exclusive with useAnalytic (which requires DE mode Analytic/Auto).
        bool useNonEsc = !quatMode && deMode == UserBulbDEModeKind.NonEscaping;
        var ne = useNonEsc ? BuildNonEscaping(pArr) : default;

        // Vec-mode DE selection captured once so every raymarch / cone / normal
        // / AO site shares one policy (mirrors quatSample). Delegate indirection
        // is negligible against the 2–4 fn calls each DE evaluation makes.
        Func<double, double, double, double> vecSample =
              useNonEsc   ? (x, y, z) => UserBulbNonEscapingDE(fn!, x, y, z, deIter, jacH, pArr, juliaMode, jcX, jcY, jcZ, ne)
            : useAnalytic ? (x, y, z) => UserBulbAnalyticDE.PowerDE(fn!, x, y, z, deIter, bailout, analyticPower, pArr)
            :               (x, y, z) => UserBulbDE(fn!, x, y, z, deIter, bailout, jacH, pArr, juliaMode, jcX, jcY, jcZ, kifsScale);

        // #115 — exact full-derivative quaternion DE for q²+c. Opt-in via
        // DE Mode = Analytic (kept out of Auto/default pending in-GUI sign-off;
        // the numerical Jacobian stays the fallback). Gated to a detected Square
        // map so 2·q·dq is the correct recurrence.
        bool quatExact = quatMode
            && _analyticPattern.Kind == AnalyticDEKind.Square
            && deMode == UserBulbDEModeKind.Analytic;
        // #115 — every other quaternion polynomial, also under DE mode Analytic only.
        var quatField = quatMode && !quatExact ? QuatPolynomialDE(pArr, juliaMode, deIter, bailout, 0.5 * eps) : null;
        Func<double, double, double, double> quatSample = quatField != null ? quatField.Distance : quatExact
            ? (x, y, z) => UserBulbQuatExactDE(sliceW, x, y, z, deIter, bailout, juliaMode, jcW, jcX, jcY, jcZ)
            : (x, y, z) => UserBulbQuatDE(fnQ!, sliceW, x, y, z, deIter, bailout, jacH, pArr, juliaMode, jcW, jcX, jcY, jcZ);

        double camDist = FractalParameters.UserBulbCameraDistance / Math.Max(0.05, Zoom);
        double camTheta = FractalParameters.UserBulbCameraTheta;
        double camPhi = FractalParameters.UserBulbCameraPhi;

        // Orbit camera around target = (CenterX, -CenterY, 0). CenterX/Y is the
        // user pan in world units. Camera distance from target shrinks with
        // Zoom so the same world point stays centered on screen at every zoom
        // level. Previous build added pan to ray-angle u/v instead, which made
        // the apparent center drift as camDist changed.
        double targetX = CenterX;
        double targetY = -CenterY;
        double targetZ = 0.0;

        // #2077 — the scene pose's target moves the look-at point on top of the
        // pan; the cull sphere stays on the pan target (the object does not move).
        double lookX = targetX, lookY = targetY, lookZ = targetZ;
        if (CameraPoseRig.HasTarget(FractalParameters))
        {
            lookX += FractalParameters.CameraTargetX;
            lookY += FractalParameters.CameraTargetY;
            lookZ += FractalParameters.CameraTargetZ;
        }

        double camX = lookX + camDist * Math.Sin(camPhi) * Math.Cos(camTheta);
        double camY = lookY + camDist * Math.Cos(camPhi);
        double camZ = lookZ + camDist * Math.Sin(camPhi) * Math.Sin(camTheta);

        var fwd = Normalize3(lookX - camX, lookY - camY, lookZ - camZ);
        const double worldUpX = 0, worldUpY = 1, worldUpZ = 0;
        var right = Normalize3(
            fwd.Y * worldUpZ - fwd.Z * worldUpY,
            fwd.Z * worldUpX - fwd.X * worldUpZ,
            fwd.X * worldUpY - fwd.Y * worldUpX);
        var up = (
            X: right.Y * fwd.Z - right.Z * fwd.Y,
            Y: right.Z * fwd.X - right.X * fwd.Z,
            Z: right.X * fwd.Y - right.Y * fwd.X);
        CameraPoseRig.Roll(FractalParameters.CameraRoll, ref right, ref up);   // #2077

        // Phase 20b — true per-eye camera offset along the right basis.
        double eyeOffset = StereoEyeOffset;
        if (eyeOffset != 0)
        {
            camX += right.X * eyeOffset;
            camY += right.Y * eyeOffset;
            camZ += right.Z * eyeOffset;
        }

        double aspect = (double)width / height;
        double fovRad = FractalParameters.UserBulbFovDegrees * Math.PI / 180.0;
        double fovScale = CameraPoseRig.FovScale(FractalParameters, Math.Tan(0.5 * Math.Clamp(fovRad, 0.05, Math.PI - 0.05)));   // #2077 — the pose's field of view wins when set
        eps = CameraPoseRig.DetailEps(FractalParameters, eps,   // #2077 — distance-aware detail
            () => quatMode ? quatSample(camX, camY, camZ) : vecSample(camX, camY, camZ));
        LastDistanceEstimator = quatMode ? quatSample : vecSample;   // #2077 — path probe
        // #1079 — the froxel volume frames this exact camera (pan is already in the
        // orbit target, so no NDC pan).
        var froxelView = ScreenSpacePost.Froxel3DViewOf(camX, camY, camZ, fwd.X, fwd.Y, fwd.Z,
            right.X, right.Y, right.Z, up.X, up.Y, up.Z, fovScale, 0.0, 0.0, camDist);
        LastCamera = FracturingFog.Rendering.Raymarch3DCamera.From(froxelView, width, height);   // #1733

        // The legacy single-light vector (GPU fields): Light 1's direction (#2307).
        var light1 = FractalParameters.Lighting.Light1;
        var light = Normalize3(
            Math.Sin(light1.Phi) * Math.Cos(light1.Theta),
            Math.Cos(light1.Phi),
            Math.Sin(light1.Phi) * Math.Sin(light1.Theta));

        // Phase 1c — Lighting struct is authoritative. Legacy
        // FractalParameters.UserBulb{Light*,Ambient,Ao*,Fog*,Bg*} fields are
        // no longer copied here — the FractalParamsView Lighting & FX block
        // drives Light1/2/3, ambient, AO, fog, and sky colours. The User Bulb
        // dialog's own AO / Fog knobs override it when set (#536, below).
        var fx = FractalParameters.Lighting;
        if (DepthRequested) fx.OverlayDepth = true;   // #1734 — the 3D math overlay wants the depth
        // #536 — the dialog's Fog, when set, is the scene's fog: it wins over the
        // Lighting value (which used to win, leaving the dialog knob dead), and it
        // fogs the background as well as the object — rays that miss get the
        // background fog (#1061) instead of a crisp sky behind a fogged bulb. Set
        // before the froxel split, so with Froxel 3D on it drives that volume.
        if (fogDensity > 0)
        {
            fx.FogDensity = fogDensity;
            fx.FogBackground = true;
        }
        // #1068 — froxel volumetrics: shade fog-free + arm the depth G-buffer;
        // the volume is composited after SSAO from the unstripped froxelFx.
        var froxelFx = fx;
        fx = ScreenSpacePost.FogFreeForFroxel3D(in fx);
        // Vol-color slice D (#180) — bake the active theme gradient for the
        // volumetric palette remap (no-op unless VolumePaletteStrength > 0).
        VolumePaletteBaker.Bake(ref fx, ColorMap);
        // #536 — the dialog's AO samples win when set (the Lighting value used to
        // win whenever it was non-zero, so dialog changes did nothing).
        if (aoSamples > 0) fx.AoSamples = aoSamples;
        if (fx.AoStrength == 0) fx.AoStrength = aoStrength;
        // Sky colours: a Lighting with no sky (0) gets the stock dark sky, as before #2307
        // (the old UserBulbBg* defaults, which are LightingFxData's defaults).
        if (fx.BgTopColor == 0) fx.BgTopColor = 0xFF202040u;
        if (fx.BgBottomColor == 0) fx.BgBottomColor = 0xFF101020u;

        // DE delegate captured once for ShadingPipeline AO / shadow / volume
        // walks. Mode dispatch matches the primary raymarch above so AO walks
        // sample the same surface (quat / analytic-power / numeric Jacobian).
        DistanceEstimator deDelegate = (x, y, z) => quatMode ? quatSample(x, y, z) : vecSample(x, y, z);

        // Phase 4 — G-buffer for SSAO post-pass. Skipped during low-res preview
        // because the SSAO pass is much heavier than the preview budget allows.
        // Allocated at render-buffer dimensions so SSAO runs before downsample.
        // #1009 — also for edge ink / screen-space DoF (were SSAO-only), and even
        // in low-res preview when depth is an output (Fake stereo), so the
        // preview frames stay side-by-side instead of flicking to mono.
        bool wantDepthOut = ScreenSpacePost.WantsDepthOutput(in fx);
        float[]? depthBuf = null;
        float[]? normalBuf = null;
        if ((!lowRes && ScreenSpacePost.WantsGBuffer(in fx)) || wantDepthOut)
        {
            depthBuf = new float[width * height];
            normalBuf = new float[3 * width * height];
            ScreenSpacePost.ClearGBuffer(depthBuf, normalBuf);
        }
        // Phase 7 — HDR buffer for tonemap/bloom. Same low-res gate as SSAO.
        float[]? hdrBuf = null;
        bool wantPost = !lowRes && (fx.ToneMap != ToneMapOperator.None || fx.BloomStrength > 0);
        if (wantPost)
        {
            hdrBuf = new float[3 * width * height];
            ScreenSpacePost.ClearHdrBuffer(hdrBuf);
        }

        // #1336 — the live view's distance-field cache (acquired for the CPU march
        // below; null on the GPU route and whenever the true DE is marched).
        DistanceField? field = null;

        const int tileSize = 16;
        int tilesX = (width + tileSize - 1) / tileSize;
        int tilesY = (height + tileSize - 1) / tileSize;
        // Cone-march prepass: for each tile, march a cone with widened eps
        // along the tile center ray and cache tMin (entry distance to surface
        // candidate). Per-pixel raymarch starts there with a 5% safety margin.
        // #1173-A — a local function so the GPU path hands the kernel the same hints:
        // the StepDepth colour counts steps from this start, so it must match.
        double[] ConeMarchTileHints()
        {
        double[] tileTMin = new double[tilesX * tilesY];
        double coneEps = eps * tileSize * 0.5;
        Parallel.For(0, tilesY, new ParallelOptions { CancellationToken = ct }, ty =>
        {
            if (ct.IsCancellationRequested) return;
            int cy = Math.Min(height - 1, ty * tileSize + tileSize / 2);
            double v = (1.0 - 2.0 * (cy + 0.5) / height) * fovScale;
            for (int tx = 0; tx < tilesX; tx++)
            {
                int cx = Math.Min(width - 1, tx * tileSize + tileSize / 2);
                double u = (2.0 * (cx + 0.5) / width - 1.0) * fovScale * aspect;
                double rdx = right.X * u + up.X * v + fwd.X;
                double rdy = right.Y * u + up.Y * v + fwd.Y;
                double rdz = right.Z * u + up.Z * v + fwd.Z;
                var dn = Normalize3(rdx, rdy, rdz);
                rdx = dn.X; rdy = dn.Y; rdz = dn.Z;

                double ocx = camX - targetX;
                double ocy = camY - targetY;
                double ocz = camZ - targetZ;
                double bS = ocx * rdx + ocy * rdy + ocz * rdz;
                double cS = ocx * ocx + ocy * ocy + ocz * ocz - cullRadiusSq;
                double disc = bS * bS - cS;
                if (disc < 0) { tileTMin[ty * tilesX + tx] = double.PositiveInfinity; continue; }
                double sq = Math.Sqrt(disc);
                double tEn = Math.Max(0.0, -bS - sq);
                double tEx = -bS + sq;
                if (tEx < 0) { tileTMin[ty * tilesX + tx] = double.PositiveInfinity; continue; }

                double px = camX + rdx * tEn;
                double py = camY + rdy * tEn;
                double pz = camZ + rdz * tEn;
                double tT = tEn;
                double tMin = double.PositiveInfinity;
                int coneSteps = Math.Max(8, maxSteps / 4);
                for (int s = 0; s < coneSteps; s++)
                {
                    if (ct.IsCancellationRequested) return;
                    double d = field is not null ? field.Sample(px, py, pz)
                             : quatMode ? quatSample(px, py, pz) : vecSample(px, py, pz);
                    if (d < coneEps) { tMin = tT; break; }
                    if (tT > tEx + 1.0) break;
                    px += rdx * d; py += rdy * d; pz += rdz * d;
                    tT += d;
                }
                tileTMin[ty * tilesX + tx] = tMin;
            }
        });
        return tileTMin;
        }

        // GPU path. Three routes:
        //   (a) Sandbox-DSL quat-mode (Wave 4.6) — kernel runs analytic power-DE
        //       when an analytic pattern is detected AND !juliaMode; otherwise
        //       falls into a 5-trajectory numerical-Jacobian DE (and accepts
        //       Julia mode by holding c constant at the Julia parameter).
        //   (b) Sandbox-DSL vec-mode — analytic-power only (vec-Julia /
        //       vec-numerical on GPU is out of scope this wave).
        //   (c) Legacy path — UserBulbGpuCalculator's built-in triplex power DE
        //       (vec only, !juliaMode, analytic only).
        // #1173-A / G2.4 — all three run UserBulbShadeKernel: the family kernels'
        // shading (3 lights, shadows, AO, PBR, reflections, volumetrics, sky / HDRI,
        // colour-map albedo, AOV views) plus depth / normal / HDR G-buffers for the
        // post stack, which then runs here exactly as on the CPU path. Before this the
        // GPU frame was one Lambert light over a 0.15 ambient and a sine rainbow, with
        // AOV views and stereo depth forced onto the CPU.
        // Falls through to CPU on any failure.
        // #1173-A — the GPU DE must be the one the CPU picked (the frames are the same
        // surface only then). #1112 — the sandbox kernel now carries every CPU DE but two:
        // Vec3 analytic power or numerical Jacobian (Julia included), quaternion numerical
        // Jacobian or the exact q²+c DE. The scalar KIFS DE and the non-escaping DE (#280)
        // stay on the CPU. The legacy (built-in triplex) path serves Vec3 analytic only.
        bool sandbox = _compiledCompiler == UserBulbCompilerKind.Sandbox;
        bool sandboxQuatGpu = sandbox && quatMode;
        bool sandboxVecGpu = sandbox && !quatMode && !useNonEsc;
        bool vecAnalyticGpuOk = !quatMode && useAnalytic;
        // #1173-M / #1112 — say why the GPU isn't used: the first failing
        // condition of the gate below (null-equivalent default = may try it).
        LastGpuRoute = FractalParameters.UserBulbBackend != UserBulbBackendKind.GPU ? GpuRoute.NotRequested
            : lowRes ? GpuRoute.Cpu("preview frame", "low-res preview frames render on the CPU")
            : kifsScale > 0.0 ? GpuRoute.Cpu("scalar KIFS DE", "the scalar KIFS DE renders on the CPU only")
            : useNonEsc && !quatMode ? GpuRoute.Cpu("non-escaping DE", "the non-escaping DE (#280) renders on the CPU only")
            : sandboxQuatGpu || sandboxVecGpu || vecAnalyticGpuOk ? default
            : quatMode ? GpuRoute.Cpu("quaternion compiler", "quaternion mode runs on the GPU only with the sandbox compiler")
            : GpuRoute.Cpu("Vec3 numerical DE", "the Vec3 numerical DE runs on the GPU only with the sandbox compiler");
        if (FractalParameters.UserBulbBackend == UserBulbBackendKind.GPU
            && !lowRes
            && kifsScale <= 0.0   // scalar KIFS DE is CPU-only
            && (sandboxQuatGpu || sandboxVecGpu || vecAnalyticGpuOk))
        {
            string? gpuFailure = null;   // #1173-M — last GPU route error this frame
            // The CPU's DE, as the kernel's UseAnalyticDE code: Vec3 1 = analytic power,
            // 0 = numerical Jacobian; quaternion 2 = exact q²+c (#1112), 0 = numerical.
            // The kernel of any other quaternion polynomial has the exact distance only (#115).
            int gpuDeKind = quatMode ? (quatExact ? 2 : 0) : (useAnalytic ? 1 : 0);

            // gp.LightX/Y/Z + L1* feed the legacy single-light fields; the shared
            // kernel lights from GpuShadingParams (all three lights, as the CPU Shade).
            bool l1Positional = fx.Light1.Type != LightType.Directional && fx.Light1.Intensity > 0;
            var lightVec = l1Positional
                ? Normalize3(
                    Math.Sin(fx.Light1.Phi) * Math.Cos(fx.Light1.Theta),
                    Math.Cos(fx.Light1.Phi),
                    Math.Sin(fx.Light1.Phi) * Math.Sin(fx.Light1.Theta))
                : light;
            var gp = new GpuRenderParams
            {
                Width = width, Height = height,
                CamX = camX, CamY = camY, CamZ = camZ,
                TargetX = targetX, TargetY = targetY, TargetZ = targetZ,
                FwdX = fwd.X, FwdY = fwd.Y, FwdZ = fwd.Z,
                RightX = right.X, RightY = right.Y, RightZ = right.Z,
                UpX = up.X, UpY = up.Y, UpZ = up.Z,
                FovScale = fovScale, Aspect = aspect,
                LightX = lightVec.X, LightY = lightVec.Y, LightZ = lightVec.Z,
                DEIter = deIter, MaxSteps = maxSteps,
                Eps = eps, Bailout = bailout, CullRadiusSq = cullRadiusSq,
                Power = analyticPower,
                QuatSliceW = FractalParameters.UserBulbQuatSliceW,
                InSetColor = ColorMap.InSetColor,
                // Wave 4.6 — quat-mode Julia + numerical-Jacobian fields.
                JuliaMode = juliaMode ? 1 : 0,
                JuliaCW = jcW, JuliaCX = jcX, JuliaCY = jcY, JuliaCZ = jcZ,
                JacH = jacH,
                UseAnalyticDE = gpuDeKind,
                EscapeGain = quatField?.Escape.Gain ?? 0, EscapeLevel = quatField?.Escape.Level ?? 0, EscapeDegree = quatField?.Escape.Degree ?? 0,
                // S8 (#484/#488) — primary-light positional resolve.
                L1Type = l1Positional ? (int)fx.Light1.Type : 0,
                L1PX = fx.Light1.PosX, L1PY = fx.Light1.PosY, L1PZ = fx.Light1.PosZ,
                L1Range = fx.Light1.Range,
                L1InnerCos = Math.Cos(fx.Light1.SpotInnerDeg * Math.PI / 180.0),
                L1OuterCos = Math.Cos(fx.Light1.SpotOuterDeg * Math.PI / 180.0),
                // #1173-A — the CPU trace's clip plane and colour driver.
                ClipEnabled = clipEnabled ? 1 : 0,
                ClipNX = clipNX, ClipNY = clipNY, ClipNZ = clipNZ, ClipD = clipD,
                ColorDriver = (int)colorDriver,
                TrapX = trapX, TrapY = trapY, TrapZ = trapZ, TrapFrom = juliaMode ? 0 : 1, IterAxis = iterAxis,   // #1202
            };

            // #1173-A — the shared kernel's inputs: the raymarch block, the CPU Shade's
            // lighting, the colour map baked over the StepDepth axis (256 / maxSteps, t·4;
            // the other drivers' values need their own range) and the HDRI.
            // The CPU's cone-march hints ride after the user parameters (+ t).
            double[] hints = ConeMarchTileHints();
            var gpuP = new double[pArr.Length + hints.Length];
            Array.Copy(pArr, gpuP, pArr.Length);
            Array.Copy(hints, 0, gpuP, pArr.Length, hints.Length);
            gp.HintOffset = pArr.Length; gp.HintTilesX = tilesX; gp.HintTileSize = tileSize;
            var rp = UserBulbGpuDispatch.Raymarch(in gp);
            var sp = GpuShadingParams.Build(in fx);
            double ocLen = Math.Sqrt((camX - targetX) * (camX - targetX) + (camY - targetY) * (camY - targetY) + (camZ - targetZ) * (camZ - targetZ));
            double gpuSceneRadius = ocLen + Math.Sqrt(cullRadiusSq) + 2.0;   // the march stops at the sphere exit + 1
            // #1202 — the trap is at most the bailout plus the trap point's own distance from 0; the
            // component has no bound (the last iterate overshoots). Out of a table's reach, the colours
            // are mapped here, pixel by pixel, between two passes.
            double driverRange = colorDriver switch
            {
                BulbColorDriver.StepDepth => 0.0,
                BulbColorDriver.OrbitTrap => 128.0 * (bailout + Math.Sqrt(trapX * trapX + trapY * trapY + trapZ * trapZ)),
                BulbColorDriver.IterComponent => double.PositiveInfinity,
                _ => 256.0,
            };
            bool mapHere = !(driverRange <= GpuAlbedoLut.WideStep * (GpuAlbedoLut.MaxSamples - 1));
            uint[] albedoLut = GpuAlbedoLut.Bake(ColorMap, 256.0, 4.0, gpuSceneRadius, ref sp, mapHere ? 0.0 : driverRange);
            uint[]? hdriEnv = GpuHdriEnv.Resolve(in fx, ref sp);
            // G-buffers as the CPU path allocated them above; normal + HDR only for the
            // beauty view (an AOV view encodes its own colour).
            bool beauty = fx.DebugAov == AovView.Beauty;
            float[]? gDepth = depthBuf;
            float[]? gNormal = beauty ? normalBuf : null;
            float[]? gHdr = beauty ? hdrBuf : null;

            // One frame on either route's kernel.
            bool GpuFrame(GpuBulbRun run)
            {
                if (!mapHere) return run(renderBuffer, gp, gDepth, gNormal, gHdr, albedoLut);
                var inputs = new float[3 * width * height];   // value, n.x, n.y
                var own = new uint[width * height];
                var pass = gp;
                pass.ColorPass = 1;
                if (!run(own, pass, null, inputs, null, albedoLut)) return false;
                Parallel.For(0, height, y =>
                {
                    for (int i = y * width; i < (y + 1) * width; i++)
                        own[i] = float.IsNaN(inputs[3 * i]) ? 0u : (uint)ColorMap.Map(inputs[3 * i], 0f, 256, inputs[3 * i + 1], inputs[3 * i + 2]);
                });
                pass.ColorPass = 2;
                return run(renderBuffer, pass, gDepth, gNormal, gHdr, own);
            }

            bool gpuOk = false;
            string gpuDevice = "GPU";
            // (a) Sandbox path: vec + quat. Wave 4.5 — chain mode now compiles
            // each step body via the emitter, inlines all step bodies into a
            // single Step() with prior-step outputs visible by name as typed
            // locals. CPU fallback on any failure.
            bool useChainPath = FractalParameters.UserBulbChain != null
                                 && FractalParameters.UserBulbChain.Count > 0;
            if (_compiledCompiler == UserBulbCompilerKind.Sandbox)
            {
                _sandboxGpu ??= new UserBulbSandboxGpuCompiler();
                bool orbitColours = colorDriver is not (BulbColorDriver.StepDepth or BulbColorDriver.Normal);
                bool compiled = useChainPath
                    ? _sandboxGpu.TryCompileChain(
                          FractalParameters.UserBulbChain!,
                          _compiledParamNames,
                          quatMode: quatMode, orbitColours, quatField?.Map)
                    : _sandboxGpu.TryCompile(
                          FractalParameters.UserBulbSource ?? string.Empty,
                          _compiledParamNames,
                          quatMode: quatMode, orbitColours, quatField?.Map);
                if (compiled && GpuFrame((o, q, d, n, h, a) => _sandboxGpu.Render(o, gpuP, rp, sp, q, fx.VolumePalette, d, n, h, a, hdriEnv, ct)))
                {
                    gpuOk = true;
                    gpuDevice = _sandboxGpu.DeviceLabel ?? "GPU";
                }
                else
                {
                    LastError = _sandboxGpu.LastError;
                    gpuFailure = _sandboxGpu.LastError;
                }
                // Fall through to legacy GPU (vec only) + then CPU.
            }

            // (b) Legacy path — vec only, the built-in triplex power DE.
            if (!gpuOk && !quatMode && useAnalytic)
            {
                var trans = UserBulbIlgpuTranslator.Translate(FractalParameters.UserBulbSource);
                if (trans.Ok)
                {
                    _gpu ??= new UserBulbGpuCalculator();
                    if (GpuFrame((o, q, d, n, h, a) => _gpu.Render(o, gpuP, rp, sp, q, fx.VolumePalette, d, n, h, a, hdriEnv, ct)))
                    {
                        gpuOk = true;
                        gpuDevice = _gpu.DeviceLabel ?? "GPU";
                    }
                    else
                    {
                        LastError = _gpu.LastError;
                        gpuFailure = _gpu.LastError;
                    }
                }
            }

            if (gpuOk)
            {
                LastGpuRoute = GpuRoute.OnGpu(gpuDevice);
                // #1173-A — the CPU path's post tail on the kernel's frame + G-buffers
                // (SSAO, froxel, HDR DoF, tonemap / bloom, edge ink), then the depth
                // publish, the supersample downsample and the HUD.
                ScreenSpacePost.ApplyPost3D(renderBuffer, gHdr, gDepth, gNormal, width, height,
                    false, in fx, in froxelView, in froxelFx, new DelegateDeAdapter(deDelegate));
                DepthBuffer = ScreenSpacePost.PublishDepth(depthBuf, width, height, fullW, fullH, in fx);
                if (ss > 1)
                    DownsampleBox(renderBuffer, width, height, ColorBuffer, fullW, fullH, ss);
                ScreenSpacePost.FinishFrame3D(ColorBuffer, fullW, fullH, in fx, preview: lowRes);
                return;
            }
            // #1173-M — every GPU route above declined or failed.
            // (#1173-M mapping: "GPU too slow", "device faulted", … as the families report it.)
            LastGpuRoute = string.IsNullOrEmpty(gpuFailure)
                ? GpuRoute.Cpu("GPU error", "no GPU route compiled for this User Bulb source")
                : Gpu3DRoute.DeviceFailure(gpuFailure);
        }

        // Temporal cache: identity blit on unchanged scene+camera.
        string sceneKey = lowRes ? string.Empty : BuildSceneKey();
        // #1009 — an identity blit replays colour only (no depth), so skip the
        // temporal cache while depth is wanted as an output.
        bool tempReuse = FractalParameters.UserBulbTemporalReuse && !lowRes && !wantDepthOut;
        if (tempReuse)
        {
            var decision = _cache.Decide(sceneKey, width, height, camX, camY, camZ, fwd.X, fwd.Y, fwd.Z);
            if (decision == ReuseDecision.Identity && _cache.Buffer != null)
            {
                Array.Copy(_cache.Buffer, ColorBuffer, ColorBuffer.Length);
                // #84 — cache stores a HUD-free frame; redraw the HUD on replay.
                ScreenSpacePost.FinishFrame3D(ColorBuffer, fullW, fullH, in fx, preview: lowRes);
                return;
            }
        }

        // #1336 — march the baked field while only the camera moves (null without a
        // cache, before the bake's coarse grid, or with the camera too close for its
        // voxels). The field's cube is the cull sphere's, about the origin (the DE's
        // frame), so a pan does not re-bake.
        field = DistanceFieldCache.Current?.Acquire(BuildDeKey(quatMode, useAnalytic, quatExact || quatField != null, useNonEsc, kifsScale),
            0, 0, 0, cullRadius, eps, camX, camY, camZ, camDist, 2.0 * fovScale / height,
            quatMode ? quatSample : vecSample);
        if (field is not null) deDelegate = field.Sample;
        double normalH = field is null ? eps * 2 : Math.Max(eps * 2, 0.5 * field.Voxel);

        double[] tileTMin = ConeMarchTileHints();

        // #1337 — the live view's temporal AO / shadow reuse (no-op without a cache).
        // The scene is BuildSceneKey's (the source, the DE knobs, the lighting).
        TemporalLighting.BeginFrame(width, height,
            new PinholeCamera(camX, camY, camZ, right.X, right.Y, right.Z, up.X, up.Y, up.Z,
                fwd.X, fwd.Y, fwd.Z, fovScale, aspect, 0.0, 0.0),
            TemporalLighting.SceneKey(in fx, eps, (sceneKey.Length > 0 ? sceneKey : BuildSceneKey()).GetHashCode()),
            usable: eyeOffset == 0 && fx.DebugAov == AovView.Beauty);

        // #1382 — adaptive AA: only the marked pixels (a full-size, full-detail frame).
        byte[]? mask = !lowRes && width == fullW && height == fullH
            && PixelMask is { } pmask && pmask.Length == width * height ? pmask : null;
        long marchRays = 0, marchSteps = 0, marchStuck = 0;   // #2515
        Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            if (ct.IsCancellationRequested) return;
            double v = (1.0 - 2.0 * (y + 0.5) / height) * fovScale;
            int rowBase = y * width;
            int rowRays = 0, rowStuck = 0;
            long rowSteps = 0;
            for (int x = 0; x < width; x++)
            {
                if (mask != null && mask[rowBase + x] == 0) continue;   // #1382
                double u = (2.0 * (x + 0.5) / width - 1.0) * fovScale * aspect;
                double rdx = right.X * u + up.X * v + fwd.X;
                double rdy = right.Y * u + up.Y * v + fwd.Y;
                double rdz = right.Z * u + up.Z * v + fwd.Z;
                var dn = Normalize3(rdx, rdy, rdz);
                rdx = dn.X; rdy = dn.Y; rdz = dn.Z;

                // Bounding sphere clip: ray vs sphere centered on target,
                // radius = cullRadius. Skip raymarch entirely if miss.
                double ocx = camX - targetX;
                double ocy = camY - targetY;
                double ocz = camZ - targetZ;
                double bSphere = ocx * rdx + ocy * rdy + ocz * rdz;
                double cSphere = ocx * ocx + ocy * ocy + ocz * ocz - cullRadiusSq;
                double discSphere = bSphere * bSphere - cSphere;
                int idx = rowBase + x;
                // #1201 — a ray that misses the cull sphere is a background ray
                // like any other miss: MissColor honours the sky backdrop toggle,
                // the HDRI sky and the background fog. (It used UserBulb's own
                // gradient, so the backdrop changed at the sphere's silhouette.)
                if (discSphere < 0)
                {
                    renderBuffer[idx] = ShadingPipeline.MissColor(rdx, rdy, rdz, in fx, ColorMap.InSetColor);
                    continue;
                }
                double sqrtDisc = Math.Sqrt(discSphere);
                double tEnter = -bSphere - sqrtDisc;
                double tExit = -bSphere + sqrtDisc;
                if (tExit < 0)
                {
                    renderBuffer[idx] = ShadingPipeline.MissColor(rdx, rdy, rdz, in fx, ColorMap.InSetColor);
                    continue;
                }
                double tStart = Math.Max(0.0, tEnter);

                // Cone-march tile hint: start at tile tMin with safety margin.
                // Infinity = center ray missed; corners may still hit, so do
                // NOT skip — fall back to sphere entry.
                int tileIdx = (y / tileSize) * tilesX + (x / tileSize);
                double hint = tileTMin[tileIdx];
                if (!double.IsInfinity(hint))
                    tStart = Math.Max(tStart, hint * 0.9);

                double px = camX + rdx * tStart;
                double py = camY + rdy * tStart;
                double pz = camZ + rdz * tStart;
                double tTotal = tStart;
                bool hit = false;
                int hitStep = 0;
                double hitDist = 0.0;

                int step = 0;
                for (; step < maxSteps; step++)
                {
                    if (ct.IsCancellationRequested) return;
                    double dist = field is not null ? field.Sample(px, py, pz)
                                : quatMode ? quatSample(px, py, pz) : vecSample(px, py, pz);
                    if (dist < eps)
                    {
                        // Clip plane: if surface point is on positive side of plane, skip past.
                        if (clipEnabled && (px * clipNX + py * clipNY + pz * clipNZ - clipD) > 0)
                        {
                            double skip = Math.Max(eps * 2, 0.01);
                            px += rdx * skip; py += rdy * skip; pz += rdz * skip;
                            tTotal += skip;
                            continue;
                        }
                        hit = true;
                        hitStep = step;
                        hitDist = dist;
                        break;
                    }
                    if (tTotal > tExit + 1.0) break;
                    px += rdx * dist; py += rdy * dist; pz += rdz * dist;
                    tTotal += dist;
                }
                rowRays++;
                rowSteps += Math.Min(step + 1, maxSteps);
                if (step == maxSteps) rowStuck++;

                if (!hit)
                {
                    // Ray-miss → sky backdrop when toggle on, ColorMap
                    // InSetColor when off. SkyColorHdri routes through HDRI
                    // sample when SkyMode=Hdri + HDRI loaded, gradient
                    // BgBottomColor → BgTopColor otherwise.
                    renderBuffer[idx] = ShadingPipeline.MissColor(rdx, rdy, rdz, in fx, ColorMap.InSetColor);
                    continue;
                }

                // Forward-diff normals: reuse hitDist as f(p), 3 extra probes.
                double h = normalH;   // #1336: half a voxel on the cached field (smooth preview normals)
                double invH = 1.0 / h;
                double dxp, dyp, dzp;
                if (field is not null)
                {
                    dxp = field.Sample(px + h, py, pz);
                    dyp = field.Sample(px, py + h, pz);
                    dzp = field.Sample(px, py, pz + h);
                }
                else
                {
                    dxp = quatMode ? quatSample(px + h, py, pz) : vecSample(px + h, py, pz);
                    dyp = quatMode ? quatSample(px, py + h, pz) : vecSample(px, py + h, pz);
                    dzp = quatMode ? quatSample(px, py, pz + h) : vecSample(px, py, pz + h);
                }
                double n0 = (dxp - hitDist) * invH;
                double n1 = (dyp - hitDist) * invH;
                double n2 = (dzp - hitDist) * invH;
                var nrm = Normalize3(n0, n1, n2);

                // Color driver: feeds ColorMap.Map. Default StepDepth = step + depth.
                float smooth;
                float nA = (float)nrm.X, nB = (float)nrm.Y;
                if (colorDriver == BulbColorDriver.StepDepth)
                {
                    smooth = (float)hitStep * (256f / Math.Max(1, maxSteps))
                           + (float)(tTotal * 4.0);
                }
                else
                {
                    var cm = EvalColorMetrics(fn, fnQ, quatMode, sliceW, px, py, pz, deIter, bailout, pArr,
                        juliaMode, jcW, jcX, jcY, jcZ, trapX, trapY, trapZ);
                    smooth = DriverValue(colorDriver, in cm, nrm, iterAxis, ref nA, ref nB);
                }
                uint baseColor = (uint)ColorMap.Map(smooth, 0f, 256, nA, nB);

                // Phase 1b — shading delegated to shared pipeline. Lambert +
                // 3-light + DE-cone AO + exp fog computed inside
                // ShadingPipeline.Shade. Bit-identical to the inline path it
                // replaced (uses the packed-albedo overload to avoid
                // byte→float→byte roundtrip quantization).
                var inputs = new ShadingInputs(
                    px, py, pz, nrm.X, nrm.Y, nrm.Z,
                    rdx, rdy, rdz, tTotal, hitDist, hitStep, eps);
                renderBuffer[idx] = ShadingPipeline.Shade(
                    in inputs, baseColor, in fx, deDelegate,
                    idx, depthBuf, normalBuf, hdrBuf);
            }
            Interlocked.Add(ref marchRays, rowRays);
            Interlocked.Add(ref marchSteps, rowSteps);
            Interlocked.Add(ref marchStuck, rowStuck);
        });
        if (mask is null) LastMarch = new FracturingFog.Render.MarchStats(marchRays, marchSteps, marchStuck);

        // Phase 4 — SSAO post-pass on the render-resolution buffer (before
        // downsample/upscale composites it into ColorBuffer). Never in low-res
        // preview (the G-buffer only exists there for the #1009 depth output).
        if (depthBuf is not null && normalBuf is not null && !lowRes)
            ScreenSpacePost.ApplySsao(renderBuffer, depthBuf, normalBuf, width, height, in fx);
        ScreenSpacePost.ApplyFroxel3D(renderBuffer, hdrBuf, depthBuf, width, height,
            in froxelView, in froxelFx, new DelegateDeAdapter(deDelegate));   // #1068 / #1078 shadowed by the DE

        // Phase 21b — HDR DoF (hex-bokeh 3-pass) runs before tonemap so bright
        // highlights bloom into proper bokeh discs instead of clipping first.
        if (hdrBuf is not null && depthBuf is not null)
            ScreenSpacePost.ApplyHdrDof(hdrBuf, depthBuf, width, height, in fx);

        // Phase 7 — Tonemap + bloom. Operates on renderBuffer (pre-downsample).
        if (hdrBuf is not null)
            ScreenSpacePost.ApplyToneMapBloom(renderBuffer, hdrBuf, width, height, in fx);

        // Phase 23 — Sobel-on-normal edge ink. Operates on tonemapped bytes
        // pre-downsample so ink lines stay sharp through the upscale pass.
        if (depthBuf is not null && normalBuf is not null && !lowRes)
            ScreenSpacePost.ApplyEdgeInk(renderBuffer, depthBuf, normalBuf, width, height, in fx);

        // #1009 — publish the depth for post-frame passes (Fake stereo),
        // resampled from the preview / supersample render dims to ColorBuffer dims.
        DepthBuffer = ScreenSpacePost.PublishDepth(depthBuf, width, height, fullW, fullH, in fx);

        if (lowRes)
        {
            UpscaleNearest(renderBuffer, width, height, ColorBuffer, fullW, fullH);
        }
        else if (ss > 1)
        {
            DownsampleBox(renderBuffer, width, height, ColorBuffer, fullW, fullH, ss);
        }

        // #1336 / #1337 — never keep an approximate frame (a cached field, or reused AO /
        // shadows) for the identity blit: the settle frame of the same view would replay
        // it instead of rendering in full.
        bool approximate = field is not null || TemporalLighting.Current?.LastFrameApproximate == true;
        if (!lowRes && ss == 1 && tempReuse && !approximate)
        {
            // Save buffer for identity blit. Hit-data arrays empty (reproject
            // path not wired yet — Identity decision doesn't need them).
            var empty = Array.Empty<double>();
            var emptyB = Array.Empty<bool>();
            _cache.Save(ColorBuffer, empty, empty, empty, emptyB,
                width, height, sceneKey,
                camX, camY, camZ,
                targetX, targetY, targetZ,
                fwd.X, fwd.Y, fwd.Z,
                right.X, right.Y, right.Z,
                up.X, up.Y, up.Z,
                fovScale, aspect);
        }

        // #84 — light-direction compass etc. Drawn last on the final full-res
        // buffer, AFTER the temporal-cache save above so the cached frame stays
        // HUD-free (the identity-blit path redraws the HUD on replay). Self-guards.
        ScreenSpacePost.FinishFrame3D(ColorBuffer, fullW, fullH, in fx, preview: lowRes);
    }

    /// <summary>#1336 — the distance-field cache key: every input of the DE the march
    /// samples (the source, the DE knobs and mode, Julia c, the parameter bank, time),
    /// and nothing of the camera, the lighting or the colouring.</summary>
    private long BuildDeKey(bool quatMode, bool useAnalytic, bool quatExact, bool useNonEsc, double kifsScale)
    {
        var p = FractalParameters;
        var h = new HashCode();
        h.Add(_compiledSource ?? "");
        h.Add(quatMode); h.Add(useAnalytic); h.Add(quatExact); h.Add(useNonEsc); h.Add(kifsScale);
        h.Add(p.UserBulbIterations); h.Add(p.UserBulbBailout); h.Add(p.UserBulbJacobianH);
        h.Add(p.UserBulbCullRadius); h.Add((int)p.UserBulbDEMode);
        h.Add(p.UserBulbNonEscDEMultiplier); h.Add(p.UserBulbNonEscStabilityAxis); h.Add(p.UserBulbNonEscStabilityLimit);
        h.Add(p.UserBulbDeBody ?? ""); h.Add(p.UserBulbDistanceBody ?? ""); h.Add(p.UserBulbNonEscBailout);   // #2228
        h.Add(p.UserBulbNonEscDistanceAtEnd);   // #2231
        h.Add((int)p.UserBulbAxisMode); h.Add(p.UserBulbQuatSliceW);
        h.Add(p.UserBulbTime);
        h.Add(p.UserBulbJuliaMode); h.Add(p.UserBulbJuliaCX); h.Add(p.UserBulbJuliaCY); h.Add(p.UserBulbJuliaCZ); h.Add(p.UserBulbJuliaCW);
        if (p.UserBulbParams != null)
            foreach (var pp in p.UserBulbParams) { h.Add(pp.Name); h.Add(pp.Value); }
        return ((long)h.ToHashCode() << 32) ^ (uint)0x55425542;   // "UBUB"
    }

    private string BuildSceneKey()
    {
        var p = FractalParameters;
        // Hash params bank values (named scalars passed to user fn).
        double paramsHash = 0;
        if (p.UserBulbParams != null)
            foreach (var pp in p.UserBulbParams) paramsHash = paramsHash * 31.0 + pp.Value;
        return string.Join("|",
            _compiledSource ?? "",
            p.UserBulbIterations, p.UserBulbBailout,
            p.UserBulbMaxSteps, p.UserBulbEpsilon, p.UserBulbJacobianH,
            p.UserBulbCullRadius, (int)p.UserBulbDEMode,
            p.UserBulbNonEscDEMultiplier, p.UserBulbNonEscStabilityAxis, p.UserBulbNonEscStabilityLimit,
            p.UserBulbDeBody ?? "", p.UserBulbDistanceBody ?? "", p.UserBulbNonEscBailout,   // #2228
            p.UserBulbNonEscDistanceAtEnd,   // #2231
            (int)p.UserBulbAxisMode, p.UserBulbQuatSliceW,
            // Animation time — required so playback invalidates cache each frame.
            p.UserBulbTime,
            // Julia mode + c
            p.UserBulbJuliaMode, p.UserBulbJuliaCX, p.UserBulbJuliaCY, p.UserBulbJuliaCZ, p.UserBulbJuliaCW,
            // Color driver inputs
            (int)p.UserBulbColorDriver, p.UserBulbOrbitTrapX, p.UserBulbOrbitTrapY, p.UserBulbOrbitTrapZ,
            p.UserBulbIterComponentAxis,
            // Lighting + FX + sky. Since Phase 1c the LIVE `p.Lighting` struct is
            // authoritative (3 lights incl. point/spot type + pos + cone, AO, fog,
            // sky, tonemap, …); the legacy `p.UserBulb{Light*,AO*,Fog*,Bg*}` fields
            // are no longer copied into it, so keying on them silently missed
            // lighting edits — a point/spot switch didn't repaint until nav/equation
            // changed the key (S8, #404). Key on the whole struct's signature.
            p.Lighting.SceneSignature(),
            // The dialog's AO / fog knobs override the Lighting values when set
            // (#536), so keep them in the key too. (Its lights and sky are Lighting: #2307.)
            p.UserBulbAOSamples, p.UserBulbAOStrength, p.UserBulbFogDensity,
            // View + clip
            p.UserBulbFovDegrees, p.UserBulbSuperSample,
            p.UserBulbClipPlaneEnabled, p.UserBulbClipPlaneNX, p.UserBulbClipPlaneNY, p.UserBulbClipPlaneNZ, p.UserBulbClipPlaneD,
            paramsHash,
            ColorMap?.GetType().Name ?? "");
    }

    private static void DownsampleBox(uint[] src, int srcW, int srcH, uint[] dst, int dstW, int dstH, int ss)
    {
        Parallel.For(0, dstH, y =>
        {
            int dRow = y * dstW;
            for (int x = 0; x < dstW; x++)
            {
                int sx0 = x * ss;
                int sy0 = y * ss;
                int rSum = 0, gSum = 0, bSum = 0;
                int cnt = 0;
                for (int dy = 0; dy < ss; dy++)
                {
                    int sRow = (sy0 + dy) * srcW;
                    for (int dx = 0; dx < ss; dx++)
                    {
                        uint p = src[sRow + sx0 + dx];
                        rSum += (int)((p >> 16) & 0xFF);
                        gSum += (int)((p >> 8) & 0xFF);
                        bSum += (int)(p & 0xFF);
                        cnt++;
                    }
                }
                byte rb = (byte)(rSum / cnt);
                byte gb = (byte)(gSum / cnt);
                byte bb = (byte)(bSum / cnt);
                dst[dRow + x] = 0xFF000000u | ((uint)rb << 16) | ((uint)gb << 8) | bb;
            }
        });
    }

    /// <summary>Nearest-neighbor upscale of src into dst. Used by LowResPreview
    /// path; cheap (one indexed read per output pixel).</summary>
    private static void UpscaleNearest(
        uint[] src, int srcW, int srcH,
        uint[] dst, int dstW, int dstH)
    {
        Parallel.For(0, dstH, y =>
        {
            int sy = Math.Min(srcH - 1, y * srcH / dstH);
            int sRow = sy * srcW;
            int dRow = y * dstW;
            for (int x = 0; x < dstW; x++)
            {
                int sx = Math.Min(srcW - 1, x * srcW / dstW);
                dst[dRow + x] = src[sRow + sx];
            }
        });
    }

    /// <summary>
    /// DE for user-supplied step. Iterates z_{n+1} = fn(z_n, c, n) from z = 0
    /// with c = world-space sample point. Numerical Jacobian: three parallel
    /// trajectories run with c perturbed by +h on each axis. Column lengths
    /// of (z_perturbed − z_base) / h bound dz/dc; max column length acts as
    /// the spectral-radius proxy. Final DE: 0.5 · r / |J| (Lipschitz form,
    /// works for arbitrary growth profiles).
    ///
    /// Cost = 4× delegate calls per DE iteration (1 base + 3 perturbed).
    ///
    /// Caller (Compile) smoke-tests the delegate for throw/non-finite so this
    /// hot loop omits try/catch; non-finite r breaks early.
    /// </summary>
    /// <summary>Exact full-derivative quaternion DE for the squaring map
    /// q := q² + c (#115). Propagates the orbital derivative through the
    /// Hamilton product — <c>dq := 2·q·dq</c> — the same Hubbard–Douady
    /// estimator the concrete <c>QuatJuliaCalculator</c> uses, giving a crisp,
    /// concrete-parity render + mesh in place of the numerical Jacobian's noise.
    ///
    /// Convention matches UserBulb Quat mode exactly: a quaternion is
    /// <c>Quat(W, X, Y, Z)</c>, the sample point maps to (X, Y, Z) with
    /// W = <paramref name="sliceW"/>, and the Hamilton product is
    /// <c>Quat.operator*</c> — the very operator the compiled <c>z*z</c> kernel
    /// runs, so the DE surface coincides with the rendered surface. Julia mode:
    /// seed = sample, c = constant, dq₀ = identity. Escape-time mode: seed = 0,
    /// c = sample, dq₀ = 0 with a +1 (dc/dc) added each iteration.
    ///
    /// VALID ONLY for the pure square map — callers MUST gate on a detected
    /// <see cref="AnalyticDEKind.Square"/> pattern. Note <c>2·q·dq</c> is the
    /// standard Hart–Sandin estimator (left-multiply), not the literal
    /// non-commutative Fréchet derivative; parity target is the concrete
    /// calculator, which uses the identical recurrence.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double UserBulbQuatExactDE(
        double sliceW, double sx, double sy, double sz,
        int iter, double bailout,
        bool juliaMode, double jcW, double jcX, double jcY, double jcZ)
    {
        Quat q, c, dq;
        if (juliaMode)
        {
            q  = new Quat(sliceW, sx, sy, sz);
            c  = new Quat(jcW, jcX, jcY, jcZ);
            dq = Quat.Identity;                 // d q / d(seed) = 1
        }
        else
        {
            q  = Quat.Zero;
            c  = new Quat(sliceW, sx, sy, sz);
            dq = Quat.Zero;                      // d q / d c, seeded 0
        }

        double bail2 = bailout * bailout;
        double q2 = q.LengthSquared;
        for (int i = 0; i < iter; i++)
        {
            // dq := 2·q·dq  (+ identity for escape-time: derivative of the
            // added c). Update BEFORE q so it uses the pre-step q, matching
            // the concrete QuatJuliaCalculator ordering.
            dq = 2.0 * (q * dq);
            if (!juliaMode) dq += Quat.Identity;
            q = q * q + c;
            q2 = q.LengthSquared;
            if (!double.IsFinite(q2) || q2 > bail2) break;
        }

        double d2 = dq.LengthSquared;
        if (!double.IsFinite(q2) || !double.IsFinite(d2) || d2 < 1e-30) return 0.0;
        if (q2 < 1.0) return 0.0;                // interior / converged — surface hit
        double qMag = Math.Sqrt(q2);
        return 0.5 * qMag * Math.Log(qMag) / Math.Sqrt(d2);
    }

    /// <summary>Quaternion numerical-Jacobian DE. Perturb c.W/X/Y/Z (5
    /// trajectories total). Project z to Vec3 (X/Y/Z) for raymarch position.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double UserBulbQuatDE(
        Func<Quat, Quat, int, double[], Quat> fn,
        double sliceW, double cx, double cy, double cz,
        int iter, double bailout, double h, double[] pArr,
        bool juliaMode, double jcW, double jcX, double jcY, double jcZ)
    {
        Quat cBase, cPw, cPx, cPy, cPz;
        Quat z, zw, zx, zy, zz;
        if (juliaMode)
        {
            cBase = cPw = cPx = cPy = cPz = new Quat(jcW, jcX, jcY, jcZ);
            z = new Quat(sliceW, cx, cy, cz);
            zw = new Quat(sliceW + h, cx, cy, cz);
            zx = new Quat(sliceW, cx + h, cy, cz);
            zy = new Quat(sliceW, cx, cy + h, cz);
            zz = new Quat(sliceW, cx, cy, cz + h);
        }
        else
        {
            cBase = new Quat(sliceW, cx, cy, cz);
            cPw = new Quat(sliceW + h, cx, cy, cz);
            cPx = new Quat(sliceW, cx + h, cy, cz);
            cPy = new Quat(sliceW, cx, cy + h, cz);
            cPz = new Quat(sliceW, cx, cy, cz + h);
            z = zw = zx = zy = zz = Quat.Zero;
        }
        double r = 0;
        for (int i = 0; i < iter; i++)
        {
            r = z.Length;
            if (!double.IsFinite(r) || r > bailout) break;
            z  = fn(z,  cBase, i, pArr);
            zw = fn(zw, cPw,   i, pArr);
            zx = fn(zx, cPx,   i, pArr);
            zy = fn(zy, cPy,   i, pArr);
            zz = fn(zz, cPz,   i, pArr);
        }
        double j0 = (zw - z).Length / h;
        double j1 = (zx - z).Length / h;
        double j2 = (zy - z).Length / h;
        double j3 = (zz - z).Length / h;
        double dr = Math.Max(Math.Max(j0, j1), Math.Max(j2, j3));
        return 0.5 * r / Math.Max(dr, 1e-10);
    }

    /// <summary>Scalar KIFS/Mandelbox distance estimator. The user map is a
    /// composition of isometric folds/rotations (|det| = 1) and a uniform linear
    /// scale, so a small perturbation grows by |scale| per iteration; track that
    /// with a scalar running derivative instead of a finite-difference Jacobian.
    /// This is the only DE that handles per-iteration rotation across a fold's
    /// discontinuity planes — the numerical Jacobian straddles those planes and
    /// blows up. Orbit is seeded at the sample point (KIFS maps ignore c).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double UserBulbKifsDE(
        Func<Vec3, Vec3, int, double[], Vec3> fn,
        double cx, double cy, double cz,
        int iter, double bailout, double scale, double[] pArr)
    {
        Vec3 z = new(cx, cy, cz);
        Vec3 cWorld = z;              // held constant; KIFS maps don't read c
        double absScale = Math.Abs(scale);
        double dr = 1.0;
        double r = 0.0;
        for (int i = 0; i < iter; i++)
        {
            r = z.Length;
            if (!double.IsFinite(r) || r > bailout) break;
            z = fn(z, cWorld, i, pArr);
            dr *= absScale;
        }
        // Linear escape estimate: distance to the fractal ≈ |z| / dr.
        return r / Math.Max(dr, 1e-30);
    }

    /// <summary>What the NonEscaping runner needs besides the step: its knobs and the two
    /// optional user bodies, as delegates (null = the built-in rule).
    /// <paramref name="DrStep"/> (#281): pre-step z, c, n, previous dr / de → the new dr; null
    /// uses the numerical tangent. <paramref name="Distance"/> (#2228): post-step z, pre-step z,
    /// c, n, this iteration's dr, de so far → the candidate; null uses 1/dr.
    /// <paramref name="AtEnd"/> (#2231): only the last step's candidate counts.</summary>
    private readonly record struct NonEscaping(
        double Mult, int Axis, double Limit, double BailoutSq, bool AtEnd,
        Func<Vec3, Vec3, int, double, double, double>? DrStep,
        Func<Vec3, Vec3, Vec3, int, double, double, double>? Distance);

    /// <summary>The runner's settings for one render or export. Per-thread scratch arrays keep
    /// the bodies allocation-free under the parallel raymarch; the extras follow
    /// <see cref="RecurrenceNames"/> (pArr already holds [params…, t]).</summary>
    private NonEscaping BuildNonEscaping(double[] pArr)
    {
        var p = FractalParameters;
        double bail = p.UserBulbNonEscBailout;
        double limit = p.UserBulbNonEscStabilityLimit;
        double offset = p.UserBulbJuliaMode ? 0.0 : 1.0;
        int baseLen = pArr.Length;   // params + t
        var exLocal = _deBody == null && _distBody == null ? null! : new ThreadLocal<double[]>(() => new double[baseLen + 6]);
        Func<Vec3, Vec3, int, double, double, double>? drStep = null;
        if (_deBody is { } drExpr && _deBodyEnv is { } drEnv)
            drStep = (zPre, c, n, drPrev, dePrev) =>
            {
                double[] ex = exLocal.Value!;
                Array.Copy(pArr, ex, baseLen);
                ex[baseLen] = drPrev;
                ex[baseLen + 1] = dePrev;
                ex[baseLen + 2] = offset;
                return drExpr.EvalStep(zPre, c, n, drEnv.Value!, ex).X;
            };
        Func<Vec3, Vec3, Vec3, int, double, double, double>? distance = null;
        if (_distBody is { } distExpr && _distBodyEnv is { } distEnv)
            distance = (z, zPre, c, n, dr, de) =>
            {
                double[] ex = exLocal.Value!;
                Array.Copy(pArr, ex, baseLen);
                ex[baseLen] = dr;
                ex[baseLen + 1] = de;
                ex[baseLen + 2] = offset;
                ex[baseLen + 3] = zPre.X; ex[baseLen + 4] = zPre.Y; ex[baseLen + 5] = zPre.Z;
                return distExpr.EvalStep(z, c, n, distEnv.Value!, ex).X;
            };
        return new NonEscaping(p.UserBulbNonEscDEMultiplier, Math.Clamp(p.UserBulbNonEscStabilityAxis, 0, 2),
            limit > 0 ? Math.Max(1e-3, limit) : double.PositiveInfinity,   // #2228: 0 = no clamp
            bail > 0 ? bail * bail : double.PositiveInfinity, p.UserBulbNonEscDistanceAtEnd,
            drStep, distance);
    }

    /// <summary>#2228 — take iteration <paramref name="n"/>'s candidate into the running minimum.
    /// False: the orbit passed the |z| bailout and stops here.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TakeCandidate(in NonEscaping ne, Vec3 z, Vec3 zPre, Vec3 c, int n, double dr, ref double de, ref LastStep last)
    {
        if (ne.AtEnd)
        {
            // #2231 — a step that overflowed does not count; the one before it stays the last.
            double r2 = z.X * z.X + z.Y * z.Y + z.Z * z.Z;
            if (!double.IsFinite(r2)) return false;
            last = new LastStep(true, z, zPre, n, dr);
            return !(r2 > ne.BailoutSq);
        }
        Candidate(in ne, z, zPre, c, n, dr, ref de);
        return !(z.X * z.X + z.Y * z.Y + z.Z * z.Z > ne.BailoutSq);
    }

    /// <summary>#2231 — the orbit's last step, kept for a distance taken at its end.</summary>
    private readonly record struct LastStep(bool Taken, Vec3 Z, Vec3 ZPre, int N, double Dr);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Candidate(in NonEscaping ne, Vec3 z, Vec3 zPre, Vec3 c, int n, double dr, ref double de)
    {
        if (ne.Distance is { } distance)
        {
            double cand = distance(z, zPre, c, n, dr, de);
            if (cand < de && double.IsFinite(cand)) de = cand;   // NaN fails the first test
        }
        else if (dr > 1e-30)
        {
            double cand = 1.0 / dr;
            if (cand < de) de = cand;
        }
    }

    /// <summary>#280 — Non-escaping running-derivative DE. For maps whose
    /// orbits never escape (pseudo-Kleinian / lattice maps such as the Amoser
    /// complex-sine), the escape-time Jacobian and analytic-power estimators do
    /// not apply. Instead the orbit is seeded AT the sample point and a running
    /// derivative bound <c>dr</c> is accumulated; the distance estimate is the
    /// running minimum of <c>1/dr</c> over the orbit, scaled by
    /// the DE multiplier (the reference "DEMultiplier" / "FudgeFactor").
    ///
    /// The per-iteration expansion factor (<c>stretch</c>) is measured
    /// numerically here via a two-trajectory tangent method: a companion point
    /// offset by <paramref name="h"/> is stepped in lockstep and renormalised to
    /// distance h each iteration, so <c>|Δz|/h</c> tracks the local operator
    /// norm along the dominant expanding direction. Cost is 2 delegate calls per
    /// iteration (vs 4 for the numerical Jacobian). When a user-authored
    /// <paramref name="drStep"/> body is supplied (#281) the companion
    /// trajectory is dropped to a single orbit: the body returns the new
    /// <c>dr</c> directly from the pre-step orbit point, and it owns the whole
    /// recurrence (including any additive offset), so the runner only
    /// accumulates <c>de = min(de, 1/dr)</c>, or #2228 the user's distance body in
    /// place of <c>1/dr</c>.
    ///
    /// #2231 — with "distance at the end" only the last step's candidate counts, which is how
    /// escape-time and KIFS estimators are written.
    ///
    /// There is no escape test unless the |z| bailout is set (#2228) — only a
    /// stability clamp on one component to bail
    /// before the hyperbolic terms overflow to non-finite. Julia mode holds
    /// <c>c</c> at the Julia constant with derivative offset 0; Mandelbrot mode
    /// holds <c>c</c> at the sample point with offset 1 (the d c / d c term).
    /// See Docs/Technical/NonEscaping-DE-DevPlan.md.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double UserBulbNonEscapingDE(
        Func<Vec3, Vec3, int, double[], Vec3> fn,
        double px, double py, double pz,
        int iter, double h, double[] pArr,
        bool juliaMode, double jcX, double jcY, double jcZ,
        in NonEscaping ne)
    {
        int stabAxis = ne.Axis;
        double stabLimit = ne.Limit, deMult = ne.Mult;
        var drStep = ne.DrStep;
        Vec3 z = new(px, py, pz);
        Vec3 c;
        double offset;
        if (juliaMode) { c = new Vec3(jcX, jcY, jcZ); offset = 0.0; }
        else           { c = z;                       offset = 1.0; }

        // #281 — single-trajectory path: the user dr body supplies the whole
        // recurrence from the pre-step orbit point. The runner still owns the
        // stability clamp and the de = min(1/dr) accumulation.
        if (drStep != null)
        {
            double drU = 1.0;
            double deU = 1e20;
            LastStep lastU = default;
            for (int i = 0; i < iter; i++)
            {
                double comp = stabAxis == 0 ? z.X : stabAxis == 2 ? z.Z : z.Y;
                if (!double.IsFinite(comp) || Math.Abs(comp) > stabLimit) break;

                Vec3 zPre = z;
                z = fn(z, c, i, pArr);
                drU = drStep(zPre, c, i, drU, deU);
                if (!double.IsFinite(drU)) break;
                if (!TakeCandidate(in ne, z, zPre, c, i, drU, ref deU, ref lastU)) break;
            }
            if (lastU.Taken) Candidate(in ne, lastU.Z, lastU.ZPre, c, lastU.N, lastU.Dr, ref deU);
            if (!double.IsFinite(deU)) return 1e20;
            return deMult * deU;
        }

        // Companion tangent point, initially offset by h along +x; renormalised
        // to length h each iteration so the finite difference stays linear.
        Vec3 zc = new(px + h, py, pz);
        double invH = 1.0 / h;
        double dr = 1.0;
        double de = 1e20;   // sentinel: never-updated → far miss (matches ref frag)
        LastStep last = default;
        for (int i = 0; i < iter; i++)
        {
            double clampComp = stabAxis == 0 ? z.X : stabAxis == 2 ? z.Z : z.Y;
            if (!double.IsFinite(clampComp) || Math.Abs(clampComp) > stabLimit) break;

            Vec3 zPre = z;
            z  = fn(z,  c, i, pArr);
            zc = fn(zc, c, i, pArr);

            double sep = (zc - z).Length;
            double stretch = sep * invH;
            if (!double.IsFinite(stretch)) break;

            dr = stretch * dr + offset;
            if (!TakeCandidate(in ne, z, zPre, c, i, dr, ref de, ref last)) break;

            // Renormalise companion back to distance h along the current
            // separation direction (dominant-Lyapunov tangent method).
            if (sep > 1e-30) zc = z + (zc - z) * (h / sep);
            else             zc = new Vec3(z.X + h, z.Y, z.Z);
        }
        if (last.Taken) Candidate(in ne, last.Z, last.ZPre, c, last.N, last.Dr, ref de);
        if (!double.IsFinite(de)) return 1e20;
        return deMult * de;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double UserBulbDE(
        Func<Vec3, Vec3, int, double[], Vec3> fn,
        double cx, double cy, double cz,
        int iter, double bailout, double h, double[] pArr,
        bool juliaMode, double jcX, double jcY, double jcZ, double kifsScale)
    {
        if (kifsScale > 0.0)
            return UserBulbKifsDE(fn, cx, cy, cz, iter, bailout, kifsScale, pArr);

        Vec3 cBase, cPx, cPy, cPz;
        Vec3 z, zx, zy, zz;
        if (juliaMode)
        {
            cBase = cPx = cPy = cPz = new Vec3(jcX, jcY, jcZ);
            z  = new Vec3(cx,     cy,     cz);
            zx = new Vec3(cx + h, cy,     cz);
            zy = new Vec3(cx,     cy + h, cz);
            zz = new Vec3(cx,     cy,     cz + h);
        }
        else
        {
            cBase = new Vec3(cx, cy, cz);
            cPx = new Vec3(cx + h, cy, cz);
            cPy = new Vec3(cx, cy + h, cz);
            cPz = new Vec3(cx, cy, cz + h);
            z = zx = zy = zz = Vec3.Zero;
        }
        double r = 0.0;
        for (int i = 0; i < iter; i++)
        {
            r = z.Length;
            if (!double.IsFinite(r) || r > bailout) break;
            z  = fn(z,  cBase, i, pArr);
            zx = fn(zx, cPx,   i, pArr);
            zy = fn(zy, cPy,   i, pArr);
            zz = fn(zz, cPz,   i, pArr);
        }

        // Forward-diff Jacobian column lengths: |∂z/∂c_axis| ≈ |z_pert − z| / h.
        double j0 = (zx - z).Length / h;
        double j1 = (zy - z).Length / h;
        double j2 = (zz - z).Length / h;
        double dr = Math.Max(Math.Max(j0, j1), j2);

        return 0.5 * r / Math.Max(dr, 1e-10);
    }

    private readonly struct ColorMetrics
    {
        public readonly double TrapMin;
        public readonly double EscapeAngle;
        public readonly double FinalR;
        public readonly Vec3 FinalZ;
        public readonly int EscapeIter;
        public ColorMetrics(double trapMin, double escapeAngle, double finalR, Vec3 finalZ, int escapeIter)
        {
            TrapMin = trapMin; EscapeAngle = escapeAngle; FinalR = finalR; FinalZ = finalZ; EscapeIter = escapeIter;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ColorMetrics EvalColorMetrics(
        Func<Vec3, Vec3, int, double[], Vec3>? fn,
        Func<Quat, Quat, int, double[], Quat>? fnQ,
        bool quatMode, double sliceW,
        double px, double py, double pz,
        int iter, double bailout, double[] pArr,
        bool juliaMode, double jcW, double jcX, double jcY, double jcZ,
        double trapX, double trapY, double trapZ)
    {
        // #2385 — outside Julia mode every orbit starts at 0, which is also the default trap point: with
        // the start counted, every surface point had the same distance.
        int trapFrom = juliaMode ? 0 : 1;
        double trapMin = double.PositiveInfinity;
        Vec3 finalZ = Vec3.Zero;
        double finalR = 0.0;
        int escapeIter = iter;
        if (quatMode && fnQ != null)
        {
            Quat c, z;
            if (juliaMode) { c = new Quat(jcW, jcX, jcY, jcZ); z = new Quat(sliceW, px, py, pz); }
            else { c = new Quat(sliceW, px, py, pz); z = Quat.Zero; }
            for (int i = 0; i < iter; i++)
            {
                finalR = z.Length;
                if (!double.IsFinite(finalR) || finalR > bailout) { escapeIter = i; break; }
                var zv = z.ToVec3();
                double td = Math.Sqrt((zv.X - trapX) * (zv.X - trapX) + (zv.Y - trapY) * (zv.Y - trapY) + (zv.Z - trapZ) * (zv.Z - trapZ));
                if (td < trapMin && i >= trapFrom) trapMin = td;
                z = fnQ(z, c, i, pArr);
            }
            finalZ = z.ToVec3();
        }
        else if (fn != null)
        {
            Vec3 c, z;
            if (juliaMode) { c = new Vec3(jcX, jcY, jcZ); z = new Vec3(px, py, pz); }
            else { c = new Vec3(px, py, pz); z = Vec3.Zero; }
            for (int i = 0; i < iter; i++)
            {
                finalR = z.Length;
                if (!double.IsFinite(finalR) || finalR > bailout) { escapeIter = i; break; }
                double td = Math.Sqrt((z.X - trapX) * (z.X - trapX) + (z.Y - trapY) * (z.Y - trapY) + (z.Z - trapZ) * (z.Z - trapZ));
                if (td < trapMin && i >= trapFrom) trapMin = td;
                z = fn(z, c, i, pArr);
            }
            finalZ = z;
        }
        double escapeAngle = Math.Atan2(finalZ.Y, finalZ.X);
        return new ColorMetrics(trapMin, escapeAngle, finalR, finalZ, escapeIter);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void AccumulateLight(
        double intensity, uint color,
        double lx, double ly, double lz,
        (double X, double Y, double Z) nrm,
        ref double sR, ref double sG, ref double sB)
    {
        if (intensity <= 0) return;
        double diffuse = Math.Max(0.0, nrm.X * lx + nrm.Y * ly + nrm.Z * lz) * intensity;
        sR += ((color >> 16) & 0xFF) * diffuse;
        sG += ((color >> 8) & 0xFF) * diffuse;
        sB += (color & 0xFF) * diffuse;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (double X, double Y, double Z) Normalize3(double x, double y, double z)
    {
        double len = Math.Sqrt(x * x + y * y + z * z);
        if (len < 1e-10) return (0.0, 0.0, 0.0);
        double inv = 1.0 / len;
        return (x * inv, y * inv, z * inv);
    }
}
