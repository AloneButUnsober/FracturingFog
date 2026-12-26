// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserEquationCalculator.cs
//
// Renders an escape-time fractal whose per-iteration step function is supplied
// at runtime by the user as a `Complex` expression. #27 Phase 3 — the source
// runs exclusively on the safe `SandboxExpression` interpreter (no BCL surface,
// no assembly load): the historical C# `Complex.*` form is translated to the
// Sandbox DSL by `EquationPreprocessor` and evaluated by the interpreter. The
// raw-C# Roslyn compile path was removed here (see the surface-reduction plan);
// a source with no DSL representation now surfaces an editable error instead of
// executing. Runs scalar (no SIMD) — interpreter overhead per pixel means it is
// slower than the typed kernels, but interactive at 800×600 with modest
// iteration counts.

using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.CalculatorGen;
using FracturingFog.FFMath;
using FracturingFog.Interefaces;
using FracturingFog.Models;

namespace FracturingFog;

public sealed partial class UserEquationCalculator : IFractalCalculator, IPhysicalFieldSource, FracturingFog.Render.IPrecisionLabelSource, FracturingFog.Render.IFrameReadoutSource, IDeepCentre, FracturingFog.Rendering.IAdaptiveAaCalculator, IHeightFieldSource, ITrapFieldSource, ISupportsHistogramEq, FracturingFog.Rendering.ILiveFrameCalculator
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();

    // ── Phase 11 — surface normals via numerical Jacobian ──────────────────
    //
    // Mandelbrot's typed kernel computes ∂z/∂c analytically (dz' = 2z·dz + 1
    // for z² + c). User-supplied equations have no closed-form derivative
    // available, so we run a parallel-perturbation trajectory per pixel:
    // base (z, c) + perturbed (zP, c + h). At escape, dz/dc ≈ (zP − z) / h.
    // Cost: 2× delegate calls per iteration vs the analytic path.
    //
    // Analytic functions are conformal so a single Re-axis perturbation is
    // enough — Cauchy-Riemann gives dz/dIm(c) = i · dz/dRe(c). Hubbard-Douady
    // escape-potential gradient then yields (nx, ny) routed to the
    // five-parameter ColorMap.Map overload. 2D themes ignore them; 3D Phong
    // themes light the user equation's escape surface for free.

    /// <summary>X component of the escape-potential gradient at escape, in
    /// [-1, 1]. 0 for in-set pixels. Consumed by 3D Phong themes via the
    /// five-parameter ColorMap.Map overload.</summary>
    public float[] NormalXBuffer { get; private set; } = Array.Empty<float>();

    /// <summary>Y component of the escape-potential gradient. See
    /// <see cref="NormalXBuffer"/>.</summary>
    public float[] NormalYBuffer { get; private set; } = Array.Empty<float>();

    /// <summary>#726 — per-pixel smooth (continuous) iteration count, satisfying
    /// <see cref="IHeightFieldSource"/> so Relief 3D can extrude a User Equation
    /// fractal as a heightfield (the last mainstream 2D family that had no relief
    /// path). Escaped pixels carry the same smooth value the colour map receives;
    /// in-set / converged / out-of-bounds-surround pixels read 0 (no relief), matching
    /// the flattened-normal convention. Same length / layout as <see cref="ColorBuffer"/>.</summary>
    public float[] SmoothBuffer { get; private set; } = Array.Empty<float>();

    /// <summary>#726 (orbit-trap slice) — per-pixel orbit-trap min-distance
    /// (<see cref="OrbitAccumulator.TrapMin"/>), satisfying <see cref="ITrapFieldSource"/>
    /// so Relief 3D can extrude the DSL fractal's orbit-trap topography (Trap / Blend
    /// height source), not just the smooth count. Filled only when an orbit-trap theme
    /// runs (<c>ColorMap is IOrbitAwareColorMap</c>); 0 otherwise and for in-set pixels
    /// unless the theme colours the interior — matching the Mandelbrot convention. Same
    /// length / layout as <see cref="ColorBuffer"/>.</summary>
    public float[] TrapBuffer { get; private set; } = Array.Empty<float>();

    // #845 — per-pixel fields for the histogram-equalization recolor. Only plain
    // smooth-escaped pixels carry IterationBuffer < MaxIterations; in-set /
    // converged (#544) / OOB-surround (#615) pixels are stamped MaxIterations so
    // HE skips them (and BuildCdf excludes them). FinalZ / dz-dc reproduce the
    // nine-parameter ColorMap.Map call escaped pixels are coloured through.
    public int[] IterationBuffer { get; private set; } = Array.Empty<int>();
    public float[] FinalZrBuffer { get; private set; } = Array.Empty<float>();
    public float[] FinalZiBuffer { get; private set; } = Array.Empty<float>();
    public float[] FinalDrBuffer { get; private set; } = Array.Empty<float>();

    /// <summary>#1931 — the finite-difference step of the numeric Jacobian for pixel pitch
    /// <paramref name="pixelScale"/> at c = (<paramref name="cx"/>, <paramref name="cy"/>):
    /// min(1e-6, pitch / 1000), floored at 1e-13 max(1, |c|).</summary>
    public static double JacobianStep(double pixelScale, double cx, double cy)
    {
        double h = Math.Min(1e-6, Math.Abs(pixelScale) * 1e-3);
        double floor = 1e-13 * Math.Max(1.0, Math.Max(Math.Abs(cx), Math.Abs(cy)));
        return double.IsFinite(h) ? Math.Max(h, floor) : 1e-6;
    }
    public float[] FinalDiBuffer { get; private set; } = Array.Empty<float>();

    public double CenterX { get; set; } = 0.0;
    public double CenterY { get; set; } = 0.0;
    public double Zoom { get; set; } = 1.0;
    public int MaxIterations { get; set; } = 256;

    /// <summary>#96/#382 — global interior alpha (0..255). Scales the alpha of
    /// the in-set colour so the interior can composite over the chosen
    /// <c>Interior2DBackground</c>. 255 = opaque (bit-identical to before). Set
    /// from <c>FractalParameters.InteriorAlpha</c> by the render host / poster
    /// builder, mirroring the Mandelbrot canonical path.</summary>
    public int InteriorAlpha { get; set; } = 255;

    // ── High-precision centre limbs ─────────────────────────────────────────
    //
    // The input controller anchors box-zoom, double-click recenter, and
    // wheel zoom in DD/QD precision so the cursor pixel stays under the
    // cursor across the operation. Plain `CenterX` (Hi only) drops the
    // Lo / L2 / L3 limbs on the way to render — at zoom > ~1e15, one Hi
    // ULP is ~100 pixels, so the rendered centre snaps to a coarse grid
    // and clicked-pixel anchoring stops working (the user sees the box
    // zoom land in a "different nearby location"). These extra limbs let
    // Calculate() sum the per-pixel coord as DD or QD and cast the Hi
    // limb back to double for the per-pixel iteration body — the
    // iteration itself stays plain double (delegate-bound Complex), but
    // the per-pixel anchor maps correctly into the complex plane.
    public double CenterXLo { get; set; }
    public double CenterX2 { get; set; }
    public double CenterX3 { get; set; }
    public double CenterYLo { get; set; }
    public double CenterY2 { get; set; }
    public double CenterY3 { get; set; }

    // #1906 (epic #1253, D1) — IDeepCentre: the full centre. This calculator's tiers use the
    // limbs above (Hi, Lo, X2, X3); the OD tail and the exact centre are kept so the centre
    // reads back as set.
    private double _deepX4, _deepX5, _deepX6, _deepX7, _deepY4, _deepY5, _deepY6, _deepY7;
    private ExactCentre? _deepExact;
    private DeepComplex _deepExactStamp;

    public void SetDeepCentre(DeepComplex centre, ExactCentre? exact)
    {
        OD re = centre.Re, im = centre.Im;
        CenterX = re.X0; CenterXLo = re.X1; CenterX2 = re.X2; CenterX3 = re.X3;
        CenterY = im.X0; CenterYLo = im.X1; CenterY2 = im.X2; CenterY3 = im.X3;
        _deepX4 = re.X4; _deepX5 = re.X5; _deepX6 = re.X6; _deepX7 = re.X7;
        _deepY4 = im.X4; _deepY5 = im.X5; _deepY6 = im.X6; _deepY7 = im.X7;
        _deepExact = exact;
        _deepExactStamp = centre;
    }

    public DeepComplex GetDeepCentre() => new(
        new OD(CenterX, CenterXLo, CenterX2, CenterX3, _deepX4, _deepX5, _deepX6, _deepX7),
        new OD(CenterY, CenterYLo, CenterY2, CenterY3, _deepY4, _deepY5, _deepY6, _deepY7));

    public ExactCentre? CenterExact
        => _deepExact is { } e && ExactCentre.SameLimbs(_deepExactStamp, GetDeepCentre()) ? e : null;


    public QualityPreset Quality { get; set; } = QualityPreset.Standard;
    public IColorMap ColorMap { get; set; } = new HsvPalette();

    public bool SupportsZoomPan => true;

    /// <summary>#1382 — adaptive anti-aliasing (Supersampling.AccumulateAlt): with a
    /// mask (Width × Height bytes) Calculate computes only the pixels whose byte is
    /// non-zero; the others keep their buffer contents. Each pixel is computed from its
    /// own coordinate alone, so a marked pixel gets exactly a full frame's bytes.</summary>
    public byte[]? PixelMask { get; set; }
    public FracturingFog.Rendering.AdaptiveAa AdaptiveAa => FracturingFog.Rendering.AdaptiveAa.From(FractalParameters);
    public bool MaskExact => LastRuns <= 1   // #2129: the normals of several runs read the neighbours
        && (string.IsNullOrWhiteSpace(FractalParameters.UserEquationPotential) || !BasinFieldPass.Active(FractalParameters));   // #2285
    int[]? FracturingFog.Rendering.IAdaptiveAaCalculator.AdaptiveAaIterations => IterationBuffer;

    public FractalParameters FractalParameters { get; set; } = new();

    /// <summary>Most recent compile error, or empty string when last compile succeeded.</summary>
    public string LastError { get; private set; } = string.Empty;

    /// <summary>True if last compile produced a usable step function on the
    /// safe DSL interpreter.</summary>
    public bool IsCompiled => _sbx != null;

    // #27 Phase 3 — the source's only execution path. The C# `Complex.*` form
    // is translated to the Sandbox DSL and parsed into _sbx; the render loop
    // walks it (no BCL surface, no assembly load). The raw-C# Roslyn delegate
    // was removed in Phase 3.
    private SandboxExpression? _sbx;
    // Reason the DSL path could not represent the source (untranslatable
    // construct or parse failure). Surfaced to the user as the compile error.
    private string? _dslError;
    private string _compiledSource = string.Empty;

    // #542 — optional seed expression for z0. Empty ⇒ z0 = 0 (Mandelbrot orbit,
    // legacy). A DSL expression over `c` (and constants) evaluated once per
    // pixel before iteration: `c` ⇒ z0 = pixel (Julia), a critical-point
    // expression ⇒ the correct Mandelbrot for non-polynomial families. Parsed
    // as bare DSL (no C# preprocessor). A parse failure leaves it null (z0 = 0)
    // and is recorded in <see cref="SeedError"/>.
    private SandboxExpression? _seedSbx;
    private string _compiledSeed = string.Empty;

    /// <summary>Parse error for the z0 seed expression, or empty when the seed
    /// is empty or parsed cleanly. Surfaced by the editor alongside the main
    /// compile status.</summary>
    public string SeedError { get; private set; } = string.Empty;

    // #544 — optional convergence bailout: a boolean DSL condition over z / prev
    // / c / n / iter. Empty ⇒ escape-radius test only. When it becomes true the
    // orbit stops early and the pixel is classified "converged" (coloured by
    // convergence speed), enabling Newton / Magnet / Nova style maps whose
    // interesting region converges rather than escapes. Typical form:
    // `abs(z - prev) &lt; 0.0001`.
    private SandboxExpression? _condSbx;
    private string _compiledCond = string.Empty;

    /// <summary>Parse error for the convergence bailout condition, or empty when
    /// it is unset or parsed cleanly.</summary>
    public string BailoutConditionError { get; private set; } = string.Empty;

    /// <summary>True when the last successful compile runs on the safe DSL
    /// interpreter. Always true after a successful compile now that the DSL is
    /// the only path; retained for callers that branch on it.</summary>
    public bool UsingDsl => _sbx != null;

    public UserEquationCalculator(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        Width = width;
        Height = height;
        int n = width * height;
        ColorBuffer = new uint[n];
        NormalXBuffer = new float[n];
        NormalYBuffer = new float[n];
        SmoothBuffer = new float[n];   // #726 — relief height source
        TrapBuffer = new float[n];     // #726 — orbit-trap relief height source
        IterationBuffer = new int[n];  // #845 — HE escaped-pixel classifier
        FinalZrBuffer = new float[n];
        FinalZiBuffer = new float[n];
        FinalDrBuffer = new float[n];
        FinalDiBuffer = new float[n];
    }

    /// <summary>
    /// Compiles the user source. The source is a `Complex`-valued expression in
    /// the historical System.Numerics.Complex form (Complex.Sin/Cos/Pow/…,
    /// new Complex(a,b), arithmetic on z/c/n), optionally wrapped in
    /// `return … ;`.
    ///
    /// #27 Phase 3 — the source is translated to the safe Sandbox DSL by
    /// <see cref="EquationPreprocessor"/> and, when it translates and parses,
    /// executed by an interpreter with no BCL surface. There is no raw-C#
    /// Roslyn path any more: a construct with no DSL form surfaces an editable
    /// error (<see cref="LastError"/>) and does not execute.
    /// </summary>
    public void Compile(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            _sbx = null;
            LastError = "Source is empty";
            return;
        }

        // The safe interpreted DSL is the only execution path. Translate the
        // historical C# `Complex.*` form to the Sandbox DSL and, when it
        // translates cleanly and parses, run it through SandboxExpression:
        // no Roslyn, no BCL surface, no assembly load.
        if (TryCompileDsl(source)) return;

        // #27 Phase 3 — no Roslyn fallback. A source the DSL cannot represent
        // (member access, an unsupported member, a statement block) no longer
        // executes; surface why, so the user can rewrite it in DSL terms.
        _sbx = null;
        LastError = string.IsNullOrEmpty(_dslError)
            ? "This equation can't be expressed in the safe expression language. " +
              "Use DSL forms: sin cos tan exp log sqrt conj re im arg pow, `^` for powers, and z / c / n."
            : _dslError;
    }

    /// <summary>
    /// Translate the source to the safe DSL via
    /// <see cref="EquationPreprocessor"/> and, if no unsupported construct is
    /// flagged and the result parses, install the parsed
    /// <see cref="SandboxExpression"/>. Returns true on success. On failure
    /// sets <see cref="_dslError"/> (why the DSL declined) and leaves _sbx null.
    /// </summary>
    private bool TryCompileDsl(string source)
    {
        _dslError = null;

        // Translate C# → DSL. A diagnostic means an unsupported construct
        // (member access, Complex.Abs, a statement block, …) — no DSL form.
        string dsl = EquationPreprocessor.Preprocess(source, out PreprocessDiagnostic? diag);
        if (diag != null)
        {
            _dslError = diag.Message;
            _sbx = null;
            return false;
        }

        try
        {
            var expr = SandboxExpression.Parse(dsl);
            _sbx = expr;
            _compiledSource = source;
            LastError = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            // Parsed to DSL text but the DSL grammar rejected it (e.g. an
            // operator with no DSL form). Keep it editable; report crisply.
            _dslError = ex.Message;
            _sbx = null;
            return false;
        }
    }

    /// <summary>#1979 — stop a pixel whose orbit repeats its state bit for bit (<see cref="OrbitRepeat"/>): it
    /// is in set at any cap. On by default; every buffer is byte-identical either way.</summary>
    public bool Periodicity { get; set; } = true;

    /// <summary>#1980 — why the last frame did not use the chaos early-out although it is on
    /// (<see cref="ChaosEarlyOutRule"/>); null when it did, or when it is off.</summary>
    public string? LastChaosSkip { get; private set; }

    /// <summary>#1980 — the pixels of the last frame that the chaos early-out stopped, and the iterations
    /// they had left.</summary>
    public (long Pixels, long IterationsSaved) LastChaosStops => (Interlocked.Read(ref _chaosStops), Interlocked.Read(ref _chaosSaved));

    private long _chaosStops, _chaosSaved;

    private long _periodicPixels;

    /// <summary>#1979 — the pixels of the last frame that the check stopped.</summary>
    public long LastPeriodicPixels => Interlocked.Read(ref _periodicPixels);

    // ── #2129: a random equation run several times per pixel ─────

    /// <summary>#2129 — the runs per pixel of the last frame; 1 = an ordinary frame.</summary>
    public int LastRuns { get; private set; } = 1;

    /// <summary>#2129 — a frame drawn while the view moves takes few runs; the host then asks for the full
    /// count.</summary>
    public bool LiveFrame { get; set; }
    public bool LastFrameApproximate { get; private set; }
    LivePrecision FracturingFog.Rendering.ILiveFrameCalculator.LivePrecision { get; set; }
    bool? FracturingFog.Rendering.ILiveFrameCalculator.GpuComputeAllowed { get; set; }

    private FracturingFog.Rendering.EscapeRuns? _runs;

    // The colour shows something other than the smooth count, which adaptive contrast works on.
    private bool RunsShowOther => LastRuns > 1 && FractalParameters.UserEquationRunColour != EscapeStatistic.MeanSmooth;

    private void CalculateRuns(SandboxExpression sbx, SandboxExpression? seed, SandboxExpression? cond, uint randomSeed, CancellationToken ct)
    {
        var runs = FracturingFog.Rendering.EscapeRuns.Start(ref _runs, Width, Height);
        for (uint k = 0; k < LastRuns; k++)
        {
            ct.ThrowIfCancellationRequested();
            CalculateFrame(sbx.WithRun(k, randomSeed), seed?.WithRun(k, randomSeed), cond?.WithRun(k, randomSeed), runs, ct);
            runs.EndRun();
        }
        double rot = FractalParameters.UserEquationRotationDegrees * Math.PI / 180.0;
        runs.Paint(new(ColorBuffer, IterationBuffer, SmoothBuffer, NormalXBuffer, NormalYBuffer), FractalParameters.UserEquationRunColour,
            ColorMap, MaxIterations, InteriorAlphaStamp.ScaleArgbAlpha(ColorMap.InSetColor, InteriorAlpha),
            Math.Cos(rot), Math.Sin(rot), ct);
        // The runs end at different places: no last iterate, no trap distance.
        foreach (var b in new[] { FinalZrBuffer, FinalZiBuffer, FinalDrBuffer, FinalDiBuffer, TrapBuffer }) Array.Clear(b);
    }

    public void Calculate(CancellationToken ct = default)
    {
        LastRuns = 1; LastFrameApproximate = false;   // #2129
        Interlocked.Exchange(ref _periodicPixels, 0);
        Interlocked.Exchange(ref _chaosStops, 0); Interlocked.Exchange(ref _chaosSaved, 0);   // #1980
        LastChaosSkip = null;
        ResetRotationDomain();   // #1984
        if (TryCalculateRealNewton(ct)) return;   // #1989 — a real potential: Newton basins, not escape time
        // Lazily (re)compile from FractalParameters.UserEquationSource whenever it
        // differs from what is currently compiled — NOT only when nothing is compiled
        // yet. #726 / #327: the relief-field twin (_reliefFieldAltCalc) and preview
        // sidecars (_altPreviewCalc*) only ever get FractalParameters + Calculate (no
        // explicit Compile() like the UI drives on the display calc), and every saved
        // equation shares FractalType.UserEquation, so the by-type twin cache is reused
        // across a switch. Gating this on `_sbx == null` left the twin stuck on the
        // first equation's compiled delegate — relief "frozen" on one render while the
        // 2D colour (display calc, recompiled by the UI) kept updating. Recompiling on
        // source change here fixes it and makes Calculate self-healing for any consumer.
        // Compile sets _compiledSource, so an unchanged source is a no-op (the display
        // path stays byte-identical — the UI already keeps _compiledSource in sync).
        // #745 / #1088 — one source in one language: a CalcGen equation
        // (UserEquationUseCalcGen) is interpreted here too, so poster / batch /
        // relief twins (plain UserEquationCalculators) draw it without the
        // compiled hot-load calc. A C#-style source is translated by Compile.
        string? effSource = FractalParameters.UserEquationSource;
        if (!string.IsNullOrWhiteSpace(effSource) && effSource != _compiledSource)
        {
            Compile(effSource);
        }

        var sbx = _sbx;   // #27 Phase 3 — safe DSL interpreter is the only path
        if (sbx == null)
        {
            // No compiled equation — fill with theme InSetColor so the screen
            // is at least not stale.
            Array.Clear(ColorBuffer);
            uint bg = ColorMap.InSetColor;
            for (int i = 0; i < ColorBuffer.Length; i++) ColorBuffer[i] = bg;
            Array.Fill(IterationBuffer, MaxIterations);   // #845 — nothing escaped
            return;
        }

        // #542 — (re)compile the z0 seed lazily when its source changes. Empty
        // ⇒ no seed (z0 = 0). Parsed as bare DSL; a parse failure is recorded
        // and the seed is dropped (falls back to z0 = 0) rather than aborting.
        string seedSrc = FractalParameters.UserEquationSeed?.Trim() ?? string.Empty;
        if (seedSrc != _compiledSeed)
        {
            _compiledSeed = seedSrc;
            if (seedSrc.Length == 0) { _seedSbx = null; SeedError = string.Empty; }
            else
            {
                try { _seedSbx = SandboxExpression.Parse(seedSrc); SeedError = string.Empty; }
                catch (Exception ex) { _seedSbx = null; SeedError = $"z0 seed: {ex.Message}"; }
            }
        }
        var seed = _seedSbx;

        // #544 — (re)compile the convergence bailout condition lazily. Empty ⇒
        // no early stop. Parse failure recorded; condition dropped.
        string condSrc = FractalParameters.UserEquationBailoutCondition?.Trim() ?? string.Empty;
        if (condSrc != _compiledCond)
        {
            _compiledCond = condSrc;
            if (condSrc.Length == 0) { _condSbx = null; BailoutConditionError = string.Empty; }
            else
            {
                try { _condSbx = SandboxExpression.Parse(condSrc); BailoutConditionError = string.Empty; }
                catch (Exception ex) { _condSbx = null; BailoutConditionError = $"bailout condition: {ex.Message}"; }
            }
        }
        var cond = _condSbx;

        // #1908 — a polynomial equation past double: the perturbation engine.
        if (TryCalculateDeep(sbx, seed, cond, ct)) return;

        // #2129 — the random seed, and several runs of each pixel. Without random numbers neither does anything.
        bool draws = sbx.DrawsNumbers || seed?.DrawsNumbers == true || cond?.DrawsNumbers == true;
        uint randomSeed = unchecked((uint)FractalParameters.UserEquationRandomSeed);
        LastRuns = FracturingFog.Rendering.EscapeRuns.Count(FractalParameters.UserEquationSamples, draws, LiveFrame);
        LastFrameApproximate = LastRuns < FracturingFog.Rendering.EscapeRuns.Count(FractalParameters.UserEquationSamples, draws, live: false);
        if (LastRuns > 1) CalculateRuns(sbx, seed, cond, randomSeed, ct);
        else CalculateFrame(sbx.WithRun(0, randomSeed), seed?.WithRun(0, randomSeed), cond?.WithRun(0, randomSeed), null, ct);
    }

    // One frame of the escape-time interpreter; with runs (#2129) one run of it, whose pixels go there instead of
    // into the frame's buffers.
    private void CalculateFrame(SandboxExpression sbx, SandboxExpression? seed, SandboxExpression? cond,
        FracturingFog.Rendering.EscapeRuns? runs, CancellationToken ct)
    {
        ColorMap.MaxIterations = MaxIterations;
        double scale = (3.5 / Math.Max(Width, Height)) / Zoom;
        int maxIt = MaxIterations;
        double centerX = CenterX;
        double centerY = CenterY;
        int width = Width;
        int height = Height;
        // #541 — escape radius from FractalParameters (0 = legacy |z|² = 1024).
        double bailout2 = FractalParameters.EscapeRadius > 0.0
            ? FractalParameters.EscapeRadius * FractalParameters.EscapeRadius
            : 1024.0; // generous default for arbitrary maps
        // #859 — condition-replaces-modulus: when set (and a bailout condition
        // exists) the modulus test is disabled so the DSL condition is the sole
        // escape (non-modulus / transcendental / convergence maps). effBailout2
        // = +∞ never trips on a finite |z|² but DOES trip on an overflow to
        // +Infinity, so exp-style runaway still terminates; a NaN guard covers
        // the rest. The condition-trigger is then coloured as a normal exterior
        // escape (converged=false) → full smooth/normal/DE theming.
        bool replacesModulus = FractalParameters.UserEquationBailoutReplacesModulus && cond != null;
        double effBailout2 = replacesModulus ? double.PositiveInfinity : bailout2;
        // #615 Phase 1 — optional dedicated colour for the beyond-escape-radius
        // surround (the flat disk seen when zoomed out). null ⇒ paint the escape
        // gradient as before (byte-identical). escapeRadius = sqrt(bailout2).
        uint? oobColor = ColorMap.OutOfBoundsColor;
        double escapeRadius = Math.Sqrt(bailout2);

        // Precision-tier selection. When the low limbs carry real data
        // (input controller is anchoring in DD or QD) the per-pixel coord
        // must be summed in matching precision or the rendered image
        // disagrees with where the user clicked. Iteration body stays
        // plain double — only the (cx, cy) starting point benefits.
        bool useQD = CenterX2 != 0.0 || CenterX3 != 0.0
                  || CenterY2 != 0.0 || CenterY3 != 0.0;
        bool useDD = !useQD && (CenterXLo != 0.0 || CenterYLo != 0.0);

        QD cxQd = useQD ? new QD(centerX, CenterXLo, CenterX2, CenterX3) : default;
        QD cyQd = useQD ? new QD(centerY, CenterYLo, CenterY2, CenterY3) : default;
        DD cxDd = useDD ? new DD(centerX, CenterXLo) : default;
        DD cyDd = useDD ? new DD(centerY, CenterYLo) : default;

        double rot = FractalParameters.UserEquationRotationDegrees * Math.PI / 180.0;
        double cosA = Math.Cos(rot);
        double sinA = Math.Sin(rot);
        bool skipJacobian = FractalParameters.UserEquationSkipJacobian || runs != null;   // #2129: normals from the mean count

        // #545 — when the step map (and any seed) is holomorphic we carry an
        // EXACT dz/dc via forward-mode duals instead of the finite-difference
        // second trajectory. Non-holomorphic maps (abs/conj/re/im/arg/ternary…)
        // keep the numeric Jacobian, so abs-family equations are unchanged.
        bool useAnalytic = !skipJacobian
                        && sbx.IsHolomorphic
                        && (seed == null || seed.IsHolomorphic);

        // P5: gate orbit sampling once per render. Non-orbit themes pay nothing.
        var orbitMap = runs == null ? ColorMap as IOrbitAwareColorMap : null;

        // #583 — colour in-set (non-escaping) pixels by the accumulated orbit
        // instead of a flat interior fill. Only meaningful for orbit-aware
        // themes (they already sample the orbit every iteration, so `acc` holds
        // a full-orbit statistic even on bounded pixels). Off ⇒ byte-identical.
        // #583 flag OR #590 (F14) theme-driven request. Either turns on
        // interior-orbit colouring for an orbit-aware theme.
        bool colorInterior = orbitMap != null
            && (FractalParameters.UserEquationColorInterior || orbitMap.WantsInteriorColor);

        // #382: pre-scale the in-set colour's alpha by the global InteriorAlpha
        // knob once (multiplies any alpha the theme's InSetColor already carries).
        // InteriorAlpha == 255 leaves the colour bit-identical.
        uint inSet = ColorMap.InSetColor;
        if (InteriorAlpha < 255)
        {
            uint a = (inSet >> 24) & 0xFFu;
            uint na = (a * (uint)InteriorAlpha) / 255u;
            inSet = (inSet & 0x00FFFFFFu) | (na << 24);
        }

        // #1979 — the state is z, or (z, prev) when the step or the condition reads prev; a formula that reads
        // the iteration number has none. An interior coloured from the whole orbit needs every iteration.
        bool cycles = Periodicity && !colorInterior && !sbx.ReadsIteration && cond?.ReadsIteration != true;
        bool stateHasPrev = sbx.ReadsPrev || cond?.ReadsPrev == true;

        // #1980 — the opt-in chaos early-out, only for maps where infinity does not attract. c at the frame's
        // corners, edges and centre: whether it attracts can depend on c.
        bool chaosOut = FractalParameters.ChaosEarlyOut;
        double chaosLog2Sq = NewtonCalculator.ChaosLog2Squared(FractalParameters.ChaosEarlyOutLog10);
        if (chaosOut)
        {
            var cs = new Complex[9];
            for (int k = 0; k < 9; k++)
            {
                double ox = (k % 3 - 1) * 0.5 * width * scale, oy = (k / 3 - 1) * 0.5 * height * scale;
                cs[k] = new Complex(centerX + ox * cosA - oy * sinA, centerY + ox * sinA + oy * cosA);
            }
            LastChaosSkip = ChaosEarlyOutRule.Refusal(sbx, cond, cs);
            chaosOut = LastChaosSkip == null;
        }

        // #2127 — the smooth count and the normal of a map with no fixed degree, and of a step that leaves
        // double range. The plain formulas below stand for every other pixel.
        var escape = new EquationEscape(sbx, seed, effBailout2, FractalParameters.UserEquationSmoothing, replacesModulus);

        byte[]? aaMask = runs == null && PixelMask is { } aaPm && aaPm.Length == width * height ? aaPm : null;   // #1382
        Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            if (ct.IsCancellationRequested) return;
            long stopped = 0;   // #1979
            long chaosStops = 0, chaosSaved = 0;   // #1980
            CxDual[]? chaosDual = chaosOut && sbx.IsHolomorphic ? sbx.NewDualEnv() : null;
            double dy = (y - height * 0.5) * scale;
            double dyCos = dy * cosA;
            double dySin = dy * sinA;
            int rowBase = y * width;

            // One env per row for the DSL interpreter (holds z/c/n + let-slots;
            // mutated in place per step).
            SbxVal[] env = sbx.NewEnv();
            // #543 — pv is the previous iterate z_{n-1}, bound to the `prev` slot.
            Complex Step(Complex zz, Complex cc, int it, Complex pv) => sbx.EvalStep(zz, cc, it, env, pv);
            // #542 — per-row env for the z0 seed (null when no seed). Evaluated
            // with z=0, n=0 and the pixel's c: `c` ⇒ z0 = pixel (Julia).
            SbxVal[]? seedEnv = seed?.NewEnv();
            Complex Seed(Complex cc) => seed!.EvalStep(Complex.Zero, cc, 0, seedEnv!);
            // #544 — per-row env for the convergence bailout condition. True when
            // the (boolean) condition fires on the current iterate.
            SbxVal[]? condEnv = cond?.NewEnv();
            bool Cond(Complex zz, Complex cc, int it, Complex pv)
            {
                var r = cond!.EvalStep(zz, cc, it, condEnv!, pv);
                return r.Real != 0.0 || r.Imaginary != 0.0;
            }
            // #545 — per-row dual env for the exact forward-mode dz/dc. StepD
            // carries (z, dz) and (prev, dprev); SeedD gives (z0, dz0/dc).
            CxDual[]? dualEnv = useAnalytic ? sbx.NewDualEnv() : null;
            (Complex z, Complex dz) StepD(Complex zz, Complex dzz, Complex cc, int it, Complex pv, Complex dpv)
                => sbx.EvalStepD(zz, dzz, cc, it, dualEnv!, pv, dpv);
            // #2127 — the last iterates and derivatives, as EquationEscape takes them.
            EscapeOrbit End(int n, Complex cc, Complex z0, Complex z1, Complex z2, Complex d0, Complex d1, Complex d2,
                            double step, Complex p0, Complex p1, Complex p2) => new()
            {
                Iter = n, C = cc, Z = z0, Z1 = z1, Z2 = z2, HasDerivative = !skipJacobian,
                Dz = d0, Dz1 = d1, Dz2 = d2, Step = useAnalytic || skipJacobian ? 0 : step, ZP = p0, ZP1 = p1, ZP2 = p2,
            };
            CxDual[]? seedDualEnv = (useAnalytic && seed != null) ? seed!.NewDualEnv() : null;
            (Complex z, Complex dz) SeedD(Complex cc)
                => seed!.EvalStepD(Complex.Zero, Complex.Zero, cc, 0, seedDualEnv!);
            for (int x = 0; x < width; x++)
            {
                if (aaMask != null && aaMask[rowBase + x] == 0) continue;   // #1382
                double dx = (x - width * 0.5) * scale;
                double cx, cy;
                if (useQD)
                {
                    // Sum centre + per-pixel offset in QD, take Hi limb.
                    // dx and dy are plain doubles (offset within ~1 pixel
                    // of scale); QD's implicit double promotion handles
                    // the addition.
                    var cxFull = cxQd + (dx * cosA - dySin);
                    var cyFull = cyQd + (dx * sinA + dyCos);
                    cx = cxFull.X0;
                    cy = cyFull.X0;
                }
                else if (useDD)
                {
                    var cxFull = cxDd + (dx * cosA - dySin);
                    var cyFull = cyDd + (dx * sinA + dyCos);
                    cx = cxFull.Hi;
                    cy = cyFull.Hi;
                }
                else
                {
                    cx = centerX + dx * cosA - dySin;
                    cy = centerY + dx * sinA + dyCos;
                }
                var c = new Complex(cx, cy);
                // #1931 — the numeric Jacobian's step follows the pixel: a thousandth of a pixel, but
                // never above the old absolute 1e-6 (so shallow frames, where 1e-6 was already
                // sub-pixel, are unchanged) and never below 1e-13 |c| (so c + h stays a distinct
                // double with ~3 significant digits of step). The absolute 1e-6 was ~1e5 pixels at
                // 1e11 and differenced unrelated orbits.
                double h = JacobianStep(scale, cx, cy);
                var cP = new Complex(cx + h, cy);
                // #542 — seed z0 (default 0). zP seeds at the perturbed cP so the
                // numerical Jacobian stays consistent with the seeded trajectory.
                // #545 — in analytic mode dz/dz0 come from the seed's dual; zP is
                // unused (no second trajectory).
                Complex z, dz = Complex.Zero, prevDz = Complex.Zero;
                Complex zP = Complex.Zero;
                if (useAnalytic)
                {
                    if (seed != null) (z, dz) = SeedD(c);
                    else z = Complex.Zero;      // dz0 = 0: z0 is c-independent
                }
                else
                {
                    z = seed != null ? Seed(c) : Complex.Zero;
                    zP = seed != null ? Seed(cP) : Complex.Zero;
                }
                Complex prevZ = Complex.Zero, prevZP = Complex.Zero;   // #543 z_{n-1}
                Complex prev2Z = Complex.Zero, prev2Dz = Complex.Zero, prev2ZP = Complex.Zero;   // #2127 z_{n-2}
                bool lost = false;                                      // #2127: an iterate that could not be put right
                bool converged = false;                                 // #544
                OrbitAccumulator acc = default;
                if (orbitMap != null) orbitMap.InitOrbit(out acc);
                var rep = OrbitRepeat4.Start();   // #1979
                bool Repeats(int n, Complex zz, Complex pv)
                {
                    if (!cycles || (n & OrbitRepeat.StrideMask) != OrbitRepeat.StrideMask) return false;
                    if (!(stateHasPrev ? rep.Hit(zz.Real, zz.Imaginary, pv.Real, pv.Imaginary) : rep.Hit(zz.Real, zz.Imaginary, 0, 0))) return false;
                    stopped++;
                    return true;
                }
                // #1980 — the orbit's multiplier |Π f′(z_n)|² (|det Π J| for a step that is not holomorphic) as
                // mul · 2^mulE, over the steps taken so far. From the first iterate on: a parameter plane
                // starts at a critical point, which would pin the product to 0.
                double mul = 1; long mulE = 0;
                bool Chaotic(int n, Complex zz)
                {
                    if (FracturingFog.Perturbation.PerturbationEngine.Chaotic(mul, mulE, chaosLog2Sq))
                    {
                        chaosStops++; chaosSaved += maxIt - n;
                        return true;
                    }
                    if (n > 0)
                        FracturingFog.Perturbation.PerturbationEngine.MulIn(ref mul, ref mulE,
                            ChaosEarlyOutRule.Expansion(sbx, zz, c, n, chaosDual, env));
                    return false;
                }
                int iter;
                if (skipJacobian)
                {
                    // Skip parallel-perturbation trajectory — halves delegate
                    // call cost. 3D Phong themes degrade to flat lighting
                    // because surface normals come out zero, but 2D themes
                    // are unaffected.
                    for (iter = 0; iter < maxIt; iter++)
                    {
                        double r2 = z.Real * z.Real + z.Imaginary * z.Imaginary;
                        if (r2 >= effBailout2 || (replacesModulus && double.IsNaN(r2))) break;
                        if (!lost && EquationEscape.Broken(r2, default))   // #2127
                        {
                            var o = End(iter, c, z, prevZ, prev2Z, dz, prevDz, prev2Dz, h, zP, prevZP, prev2ZP);
                            if (escape.Mend(ref o, out lost)) break;
                            z = o.Z;
                            r2 = z.Real * z.Real + z.Imaginary * z.Imaginary;
                        }
                        if (orbitMap != null && iter > 0)
                            orbitMap.Sample(ref acc, z.Real, z.Imaginary, cx, cy, iter);
                        if (cond != null && Cond(z, c, iter, prevZ)) { converged = !replacesModulus; break; }   // #544/#859
                        if (chaosOut && Chaotic(iter, z)) { iter = maxIt; break; }   // #1980: after the stop tests
                        try { var zn = Step(z, c, iter, prevZ); prev2Z = prevZ; prevZ = z; z = zn; }
                        catch { iter = maxIt; break; }
                        if (Repeats(iter, z, prevZ)) { iter = maxIt; break; }
                    }
                }
                else if (useAnalytic)
                {
                    // #545 — single trajectory carrying the exact dz/dc dual.
                    for (iter = 0; iter < maxIt; iter++)
                    {
                        double r2 = z.Real * z.Real + z.Imaginary * z.Imaginary;
                        if (r2 >= effBailout2 || (replacesModulus && double.IsNaN(r2))) break;
                        if (!lost && EquationEscape.Broken(r2, dz))   // #2127
                        {
                            var o = End(iter, c, z, prevZ, prev2Z, dz, prevDz, prev2Dz, h, zP, prevZP, prev2ZP);
                            if (escape.Mend(ref o, out lost)) break;
                            z = o.Z; dz = o.Dz;
                            r2 = z.Real * z.Real + z.Imaginary * z.Imaginary;
                        }
                        if (orbitMap != null && iter > 0)
                            orbitMap.Sample(ref acc, z.Real, z.Imaginary, cx, cy, iter);
                        if (cond != null && Cond(z, c, iter, prevZ)) { converged = !replacesModulus; break; }   // #544/#859
                        if (chaosOut && Chaotic(iter, z)) { iter = maxIt; break; }   // #1980: after the stop tests
                        try
                        {
                            var (zn, dzn) = StepD(z, dz, c, iter, prevZ, prevDz);
                            prev2Z = prevZ; prev2Dz = prevDz;
                            prevZ = z; prevDz = dz;
                            z = zn; dz = dzn;
                        }
                        catch { iter = maxIt; break; }
                        if (Repeats(iter, z, prevZ)) { iter = maxIt; break; }
                    }
                }
                else
                {
                    for (iter = 0; iter < maxIt; iter++)
                    {
                        double r2 = z.Real * z.Real + z.Imaginary * z.Imaginary;
                        if (r2 >= effBailout2 || (replacesModulus && double.IsNaN(r2))) break;
                        if (!lost && EquationEscape.Broken(r2, zP))   // #2127
                        {
                            var o = End(iter, c, z, prevZ, prev2Z, dz, prevDz, prev2Dz, h, zP, prevZP, prev2ZP);
                            if (escape.Mend(ref o, out lost)) break;
                            z = o.Z; zP = o.ZP;
                            r2 = z.Real * z.Real + z.Imaginary * z.Imaginary;
                        }
                        if (orbitMap != null && iter > 0)
                            orbitMap.Sample(ref acc, z.Real, z.Imaginary, cx, cy, iter);
                        if (cond != null && Cond(z, c, iter, prevZ)) { converged = !replacesModulus; break; }   // #544/#859
                        if (chaosOut && Chaotic(iter, z)) { iter = maxIt; break; }   // #1980: after the stop tests
                        try
                        {
                            var zn = Step(z, c, iter, prevZ);
                            var zpn = Step(zP, cP, iter, prevZP);
                            prev2Z = prevZ; prev2ZP = prevZP;
                            prevZ = z; prevZP = zP;
                            z = zn; zP = zpn;
                        }
                        catch { iter = maxIt; break; }
                        if (Repeats(iter, z, prevZ)) { iter = maxIt; break; }   // zP is no part of an in-set pixel
                    }
                }
                int idx = rowBase + x;
                if (runs != null && (iter >= maxIt || converged))   // #2129: a run that converged ended too
                {
                    if (iter < maxIt) runs.Add(idx, iter);
                    continue;
                }
                if (iter >= maxIt)
                {
                    IterationBuffer[idx] = maxIt;   // #845 — in-set: HE skips
                    NormalXBuffer[idx] = 0f;
                    NormalYBuffer[idx] = 0f;
                    SmoothBuffer[idx] = 0f;   // #726 — in-set = no relief
                    // #726 (trap) — keep the accumulated trap distance for in-set
                    // pixels only when the theme colours the interior (Mandelbrot
                    // convention); otherwise flat 0.
                    TrapBuffer[idx] = colorInterior && acc.TrapMin != float.MaxValue ? acc.TrapMin : 0f;
                    if (colorInterior)
                    {
                        // #583 — bounded pixel: colour from the full-orbit
                        // accumulator (trap min / stripe / TIA). Honour the
                        // global InteriorAlpha knob for parity with the flat path.
                        uint oc = (uint)orbitMap!.MapInteriorWithOrbit(maxIt, in acc);
                        if (InteriorAlpha < 255)
                        {
                            uint a = (oc >> 24) & 0xFFu;
                            uint na = (a * (uint)InteriorAlpha) / 255u;
                            oc = (oc & 0x00FFFFFFu) | (na << 24);
                        }
                        ColorBuffer[idx] = oc;
                    }
                    else
                    {
                        ColorBuffer[idx] = inSet;   // #382: alpha pre-scaled above
                    }
                }
                else if (converged)
                {
                    // #544 — converged (bailout condition fired): |z| is small so
                    // the log-log smoothing is invalid; band by convergence speed
                    // (raw iteration). Normals are undefined here → flat.
                    IterationBuffer[idx] = maxIt;   // #845 — converged: HE skips (raw-iter coloured)
                    NormalXBuffer[idx] = 0f;
                    NormalYBuffer[idx] = 0f;
                    SmoothBuffer[idx] = 0f;   // #726 — converged (small |z|) = no relief
                    TrapBuffer[idx] = colorInterior && acc.TrapMin != float.MaxValue ? acc.TrapMin : 0f;   // #726 (trap)
                    ColorBuffer[idx] = orbitMap != null
                        ? (uint)orbitMap.MapWithOrbit(iter, 0f, maxIt, 0f, 0f, in acc)
                        : (uint)ColorMap.Map(iter, 0f, maxIt, 0f, 0f);
                }
                else
                {
                    double mag = Math.Sqrt(z.Real * z.Real + z.Imaginary * z.Imaginary);
                    float smooth = (float)(iter + 1.0 - Math.Log2(Math.Max(1e-10, Math.Log2(Math.Max(mag, 1.0 + 1e-10)))));

                    // #588 — carry dz/dc out of the normal block so the escape
                    // value AND derivative reach the nine-param Map overload.
                    // finalZ themes (Potential, Binary/Argument Decomposition,
                    // Iter+FinalZ, domain/field-line) were previously dead on the
                    // interpreter path because it only ever called the 5-param
                    // overload. 0 for the skip-Jacobian case (dz unavailable).
                    double dzdcR = 0.0, dzdcI = 0.0, m = 0.0;
                    float nx, ny;
                    if (skipJacobian)
                    {
                        nx = 0f;
                        ny = 0f;
                    }
                    else
                    {
                        // Hubbard-Douady normal: u = Re(conj(z) · dz/dc),
                        // v = -Im(conj(z) · dz/dc). #545 — analytic mode carries
                        // the EXACT dz/dc in `dz`; otherwise fall back to the
                        // finite difference (zP − z) / h (Cauchy-Riemann gives the
                        // Im column for free on the analytic fn).
                        dzdcR = useAnalytic ? dz.Real : (zP.Real - z.Real) / h;
                        dzdcI = useAnalytic ? dz.Imaginary : (zP.Imaginary - z.Imaginary) / h;
                        double u = z.Real * dzdcR + z.Imaginary * dzdcI;          // Re(z̄ · dzdc)
                        double v = -(z.Real * dzdcI - z.Imaginary * dzdcR);       // -Im(z̄ · dzdc)
                        m = Math.Sqrt(u * u + v * v);
                        if (m > 1e-12) { nx = (float)(u / m); ny = (float)(v / m); }
                        else { nx = 0f; ny = 0f; }
                    }
                    float fzr = (float)z.Real, fzi = (float)z.Imaginary, fdr = (float)dzdcR, fdi = (float)dzdcI;
                    if (escape.Needed(z, new Complex(dzdcR, dzdcI), m))   // #2127
                    {
                        var plain = new EscapeReading { Smooth = smooth, Nx = nx, Ny = ny, Zr = fzr, Zi = fzi, Dr = fdr, Di = fdi };
                        var r = escape.Read(End(iter, c, z, prevZ, prev2Z, dz, prevDz, prev2Dz, h, zP, prevZP, prev2ZP), plain, m);
                        (smooth, nx, ny, fzr, fzi, fdr, fdi) = (r.Smooth, r.Nx, r.Ny, r.Zr, r.Zi, r.Dr, r.Di);
                    }
                    if (runs != null)   // #2129
                    {
                        if (oobColor != null && Interefaces.IColorMap.IsOutOfBounds(cx, cy, escapeRadius)) runs.Surround(idx);
                        else runs.Add(idx, smooth);
                        continue;
                    }
                    NormalXBuffer[idx] = nx;
                    NormalYBuffer[idx] = ny;
                    SmoothBuffer[idx] = smooth;   // #726 — escaped = relief height
                    // #845 — plain smooth-escaped pixel: HE-eligible. Store the
                    // iter + the nine-param Map inputs so the equalizer reproduces
                    // this pixel's colour exactly (strength 0) / recolours it (>0).
                    IterationBuffer[idx] = iter;
                    FinalZrBuffer[idx] = fzr;
                    FinalZiBuffer[idx] = fzi;
                    FinalDrBuffer[idx] = fdr;
                    FinalDiBuffer[idx] = fdi;
                    // #726 (trap) — escaped pixels always carry the trap min-distance
                    // when an orbit-trap theme ran (else 0), the orbit-trap relief source.
                    TrapBuffer[idx] = orbitMap != null && acc.TrapMin != float.MaxValue ? acc.TrapMin : 0f;

                    // #588 — pass finalZ (z at escape) + dz/dc to the nine-param
                    // overload. Themes that ignore them default back to the
                    // five-param path (byte-identical); finalZ themes light up.
                    ColorBuffer[idx] = orbitMap != null
                        ? (uint)orbitMap.MapWithOrbit(smooth, 0f, maxIt, nx, ny, in acc)
                        : (uint)ColorMap.Map(smooth, 0f, maxIt, nx, ny, fzr, fzi, fdr, fdi);

                    // #615 — beyond-escape-radius surround: paint the flat OOB
                    // colour and flatten normals so downstream post-process (emboss
                    // / AO) does not re-shade the surround.
                    if (oobColor is uint oob &&
                        Interefaces.IColorMap.IsOutOfBounds(cx, cy, escapeRadius))
                    {
                        ColorBuffer[idx] = oob;
                        IterationBuffer[idx] = maxIt;   // #845 — OOB surround: HE skips (flat colour)
                        NormalXBuffer[idx] = 0f;
                        NormalYBuffer[idx] = 0f;
                        SmoothBuffer[idx] = 0f;   // #726 — OOB surround = no relief
                        TrapBuffer[idx] = 0f;     // #726 (trap) — OOB surround = no relief
                    }
                }
            }
            if (stopped != 0) Interlocked.Add(ref _periodicPixels, stopped);
            if (chaosStops != 0) { Interlocked.Add(ref _chaosStops, chaosStops); Interlocked.Add(ref _chaosSaved, chaosSaved); }
        });
        if (runs == null) ApplyRotationDomain(sbx, seed, cond, effBailout2, replacesModulus, scale, cosA, sinA, aaMask, ct);   // #1984 opt-in
    }

    // ── #845 histogram equalization (DSL escape-time) ─────────────────────────
    // Reuses the shared CDF (HistogramEqualizer.BuildCdf) but recolours through
    // DslHistogramEqualizer so only plain smooth-escaped pixels change; in-set /
    // #544 converged / #615 OOB-surround pixels are left as Calculate wrote them.
    // Inert under orbit-trap themes — escaped pixels there are coloured via
    // MapWithOrbit, which the CDF remap cannot reproduce. Picked up by the
    // display alt-path / poster / batch / video via `alt is ISupportsHistogramEq`.

    public bool BuildHistogramCdf(out double[]? cdf, out int bins, out int sourceMaxIter)
    {
        sourceMaxIter = MaxIterations;
        if (ColorMap is IOrbitAwareColorMap || RunsShowOther) { cdf = null; bins = 0; return false; }
        return HistogramEqualizer.BuildCdf(
            Width, Height, MaxIterations, IterationBuffer, SmoothBuffer, out cdf, out bins);
    }

    public void ApplyHistogramEqualization(double strength)
    {
        if (!BuildHistogramCdf(out double[]? cdf, out int bins, out int sourceMaxIter)) return;
        ApplyHistogramEqualizationWithCdf(cdf!, bins, sourceMaxIter, strength);
    }

    public void ApplyHistogramEqualizationWithCdf(double[] cdf, int bins, int sourceMaxIter, double strength)
        => ApplyHistogramEqualizationWithCdf(cdf, bins, sourceMaxIter, strength, 0.0, out _, out _);

    public void ApplyHistogramEqualizationWithCdf(
        double[] cdf, int bins, int sourceMaxIter, double strength, double ditherIterStrength,
        out long escapedCount, out long saturatedCount)
    {
        if (ColorMap is IOrbitAwareColorMap || RunsShowOther) { escapedCount = 0; saturatedCount = 0; return; }
        DslHistogramEqualizer.ApplyWithCdf(
            ColorBuffer, Width, Height, MaxIterations, ColorMap,
            IterationBuffer, SmoothBuffer, NormalXBuffer, NormalYBuffer,
            FinalZrBuffer, FinalZiBuffer, FinalDrBuffer, FinalDiBuffer,
            cdf, bins, sourceMaxIter, strength, ditherIterStrength,
            out escapedCount, out saturatedCount);
    }
}
