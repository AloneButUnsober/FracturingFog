// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json.Serialization;

using FracturingFog.Rendering.Lighting;
using FracturingFog.Security;

namespace FracturingFog.Models
{
    /// <summary>
    /// Per-fractal parameters carried by MainForm and passed to the appropriate
    /// calculator. Only the fields relevant to the active FractalType are read.
    /// </summary>
    public sealed class FractalParameters
    {
        public Complex JuliaC { get; set; } = new Complex(-0.7, 0.27015);

        /// <summary>Multiplies the escape-time iteration cap at render time
        /// (clamped ≥ 1). Default <c>1.0</c> = unchanged. Animatable: the
        /// faithful parabolic-implosion animations ramp it up as <c>c</c> nears
        /// a parabolic root (the near-parabolic orbits crawl and need more
        /// iterations), so shallow frames stay fast and deep frames stay crisp
        /// (#920 follow-up). Honoured in <c>FractalRenderHost</c> where the
        /// per-render iteration cap is set.</summary>
        public double EscapeIterationScale { get; set; } = 1.0;

        /// <summary>#1275 — Mandelbrot deep zoom: the BLA (bilinear approximation)
        /// linearisation tolerance ε. Each skipped block may drop a δ² term up to ε
        /// of the linear term. 1e-6 (default) is fast; near deep minibrots with long
        /// iteration counts it leaves some exterior pixels a few iterations off the
        /// un-skipped render (measured 12.8 % > 2 iterations at 1.6e15 / 30 000
        /// iterations). 1e-8 / 1e-10 / 1e-12 trade speed for accuracy (1e-12 ≈
        /// exact). Most views render identically at any value.</summary>
        public double BlaTolerance { get; set; } = 1e-6;

        /// <summary>#1344 — Mandelbrot: adaptive anti-aliasing. With the quality
        /// preset's sub-pixel AA on (AaSamples &gt; 1), only the pixels whose
        /// neighbourhood changes (the set boundary, or a neighbour more than
        /// <see cref="AdaptiveAaThreshold"/> apart in a colour channel) take the
        /// extra samples, each until its mean settles within
        /// <see cref="AdaptiveAaTolerance"/>; the rest keep the one-sample colour.
        /// Off by default (every pixel takes every sample, as before). #1382 / #1814 — also
        /// the other families whose pixels are computed one by one (AdaptiveAaCapabilities).</summary>
        public bool AdaptiveAa { get; set; }

        /// <summary>#1343 — Mandelbrot: solid-region skipping (Mariani–Silver). The
        /// CPU paths compute a grid of tile borders and fill a tile whose border is
        /// uniformly in-set instead of iterating its interior; other tiles split down to
        /// 16 px. Exact except where an escaping filament thinner than a pixel crosses a
        /// tile between border samples (measured 0–49 pixels of 518k on the probe views).
        /// Pays off on expensive interiors — minibrots, satellite bulbs, deep zoom,
        /// parabolic points (2–8x); a view whose interior is the main cardioid / period-2
        /// bulb (already free on the shallow path) renders ~0.7–0.9x. #1394 part 2 — also
        /// Julia and Multibrot (their in-set area is full too): 1.3–4x on Julia sets with
        /// an inside and Multibrot sets (less since #1979, whose repeat check stops most of
        /// those pixels early). #1811 — and the generated Z²–Z⁵: 22–31x on deep views inside
        /// the set. Off = every pixel iterated (byte-identical).</summary>
        public bool SolidRegionSkip { get; set; }

        /// <summary>#1394 — with <see cref="SolidRegionSkip"/>: decide per frame. The grid
        /// rows are computed first; a frame with too little costly in-set area on them
        /// (the main cardioid / period-2 bulb cost nothing) is computed whole instead, so
        /// those views render ~0.91–0.97x rather than ~0.6–0.9x. Off = always subdivide.</summary>
        public bool SolidRegionAuto { get; set; } = true;

        /// <summary>#1629 (epic #1623) — Mandelbrot deep zoom on the CPU: the
        /// period-synchronised LA evaluator (stages built with the reference orbit, method
        /// from Imagina) or the BLA rows. Auto (default) takes LA at zoom ≥ 1e30, where it
        /// measured 1.2–5x faster on FF's regions and the bench scenes, and BLA below, where
        /// BLA's SIMD rows were faster on 48 of 58 regions. On = LA at every deep zoom, also in place of GPU perturbation; Off =
        /// the BLA rows (the path before #1629). A GPU perturbation frame is unaffected
        /// unless On.</summary>
        public DeepLaMode DeepLa { get; set; } = DeepLaMode.Auto;

        /// <summary>#1344 — channel difference (0–255) to a neighbour that marks a
        /// pixel for supersampling. Lower = more pixels sampled.</summary>
        public double AdaptiveAaThreshold { get; set; } = 12.0;

        /// <summary>#1344 — a marked pixel stops sampling once the standard error of
        /// its mean colour is at most this (channel levels, 0–255) in every channel,
        /// after at least 4 samples. 0 = every marked pixel takes every sample.</summary>
        public double AdaptiveAaTolerance { get; set; } = 1.5;

        /// <summary>#1981 part 2 — with <see cref="AdaptiveAa"/>: a pixel the neighbour test marks
        /// takes no extra samples when a distance estimate puts every boundary further than
        /// <see cref="AdaptiveAaDistanceMinPx"/> pixels from its centre (exterior DE for Mandelbrot,
        /// Julia, Multibrot; the rotation-domain distance when that colouring is on). Off by default
        /// (the mask unchanged). Idea: pauldelbrot, fractalforums.org topic 5693.</summary>
        public bool AdaptiveAaDistanceSkip { get; set; }

        /// <summary>#1981 part 2 — the distance (pixels) beyond which a pixel holds no boundary:
        /// centre to corner, √2 / 2 (default).</summary>
        public double AdaptiveAaDistanceMinPx { get; set; } = 0.70710678118654752;

        // ── #920 faithful parabolic implosion (user-picked p/q) ───────────────
        /// <summary>When true, the Julia parameter is driven from the parabolic
        /// root <c>p/q</c> instead of <see cref="JuliaC"/>: the render uses
        /// <see cref="EffectiveJuliaC"/> = the near-parabolic point on the cardioid
        /// boundary, offset from the <c>p/q</c> root by
        /// <see cref="FaithfulImplosionApproach"/>. Animate the approach → 0 for the
        /// faithful implosion at any user-chosen root. Default false = use JuliaC.</summary>
        public bool FaithfulImplosion { get; set; } = false;

        /// <summary>Numerator of the target parabolic root p/q (the p/q bulb).
        /// 0 = the main-cardioid cusp c = 1/4 (period 1).</summary>
        public int FaithfulImplosionP { get; set; } = 0;

        /// <summary>Denominator of the target parabolic root p/q = the bulb period.
        /// Clamped ≥ 1.</summary>
        public int FaithfulImplosionQ { get; set; } = 1;

        /// <summary>Internal-angle distance from the p/q root along the cardioid
        /// (a positive θ-gap). Animatable: sweep → 0 to implode toward the root.
        /// Default 0.09 (a mild near-parabolic start).</summary>
        public double FaithfulImplosionApproach { get; set; } = 0.09;

        /// <summary>When true, the p/q root is a <b>satellite</b> on the period-2 bulb
        /// (the period-doubling family: p/q = 1/2 → c = −5/4, period 4). A shorthand for
        /// parent bulb 1/2; overrides <see cref="FaithfulImplosionParentP"/>/<c>Q</c>.
        /// Default false.</summary>
        public bool FaithfulImplosionSatellite { get; set; } = false;

        /// <summary>Numerator of the PARENT bulb's main-cardioid angle. The p/q root lives
        /// on this parent's boundary. Parent 0/1 = the main cardioid (default); a parent
        /// with period ≥ 2 gives general satellite / sub-bulb roots.</summary>
        public int FaithfulImplosionParentP { get; set; } = 0;

        /// <summary>Denominator of the parent bulb's main-cardioid angle = the parent bulb
        /// period. 1 = the main cardioid (default). ≥ 3 uses the general numerical
        /// bulb-boundary solver.</summary>
        public int FaithfulImplosionParentQ { get; set; } = 1;

        /// <summary>The PARENT bulb's <b>tree address</b> for deeper nesting
        /// (<b>satellites-of-satellites</b>): a chain of <c>p/q</c> internal-angle steps,
        /// outermost first, e.g. <c>"1/2 1/2"</c> = the period-4 cascade bulb, <c>"1/3 1/2"</c> =
        /// a period-2 satellite on the 1/3-bulb. When non-blank this overrides
        /// <see cref="FaithfulImplosionParentP"/>/<c>Q</c> and the
        /// <see cref="FaithfulImplosionSatellite"/> shorthand. Blank (default) = use those
        /// single-level fields. See
        /// <see cref="FracturingFog.Abstractions.Animation.ParabolicImplosionMath.ParseParentPath"/>.</summary>
        public string FaithfulImplosionParentPath { get; set; } = string.Empty;

        /// <summary>The parent-bulb tree address as a chain of <c>(p, q)</c> steps: the parsed
        /// <see cref="FaithfulImplosionParentPath"/> when set, else the
        /// <see cref="FaithfulImplosionSatellite"/> shorthand (1/2), else the single-level
        /// <see cref="FaithfulImplosionParentP"/>/<c>Q</c> (empty for the main cardioid).</summary>
        public (int p, int q)[] FaithfulParentChain
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(FaithfulImplosionParentPath))
                    return FracturingFog.Abstractions.Animation.ParabolicImplosionMath.ParseParentPath(FaithfulImplosionParentPath);
                if (FaithfulImplosionSatellite) return new[] { (1, 2) };
                if (FaithfulImplosionParentQ > 1) return new[] { (FaithfulImplosionParentP, FaithfulImplosionParentQ) };
                return System.Array.Empty<(int, int)>();
            }
        }

        /// <summary>The effective near-parabolic period = deepest addressed bulb period ×
        /// <see cref="FaithfulImplosionQ"/> — what the iteration law scales against.</summary>
        public int FaithfulEffectivePeriod =>
            FracturingFog.Abstractions.Animation.ParabolicImplosionMath.EffectiveParentPeriod(
                FaithfulImplosionQ, FaithfulParentChain);

        /// <summary>The Julia parameter the render actually uses: the faithful
        /// implosion's near-parabolic point when <see cref="FaithfulImplosion"/> is
        /// on, else the plain <see cref="JuliaC"/>. Routes through
        /// <see cref="FaithfulParentChain"/> (path / satellite / single-level).</summary>
        public Complex EffectiveJuliaC
        {
            get
            {
                if (!FaithfulImplosion) return JuliaC;
                return FracturingFog.Abstractions.Animation.ParabolicImplosionMath.ImplosionC(
                    FaithfulImplosionP, FaithfulImplosionQ, FaithfulImplosionApproach, FaithfulParentChain);
            }
        }

        public int MultibrotExponent { get; set; } = 3;

        public Complex PhoenixP { get; set; } = new Complex(0.56667, 0.0);

        /// <summary>Constant c for the Glynn fractal (Julia set of
        /// z → z^1.5 + c). Default −0.2 produces the canonical
        /// dendrite. Real part dominates the dendrite tilt; small
        /// imaginary tweaks deform it asymmetrically.</summary>
        public Complex GlynnC { get; set; } = new Complex(-0.2, 0.0);

        /// <summary>Logistic bifurcation burn-in iterations — discarded
        /// before density accumulation starts so transients don't
        /// pollute the attractor histogram. Plot count = MaxIterations
        /// − LogisticBurnIn (clamped &gt;= 1).</summary>
        public int LogisticBurnIn { get; set; } = 1000;

        /// <summary>Logistic seed x₀ ∈ (0, 1). Default 0.5 — any
        /// non-fixed-point seed lands on the same attractor after
        /// burn-in, but extreme values (near 0 or 1) lengthen the
        /// transient.</summary>
        public double LogisticSeed { get; set; } = 0.5;

        /// <summary>Markus–Lyapunov (#851) forcing string over {A, B}. Each
        /// character selects which pixel axis supplies the logistic growth rate
        /// that iteration (A → a / x-axis, anything else → b / y-axis). Classic
        /// examples: "AB", "AABAB", "BBBBBBAAAAAA". Empty falls back to "AB".</summary>
        public string LyapunovSequence { get; set; } = "AB";

        /// <summary>Markus–Lyapunov warm-up iterations discarded before the
        /// exponent sum starts, so the orbit settles onto its attractor first.
        /// Plot count = MaxIterations − LyapunovWarmup (clamped ≥ 1).</summary>
        public int LyapunovWarmup { get; set; } = 200;

        /// <summary>Transcendental Julia (#854) map selector: z → λ·f(z) with
        /// f ∈ {sin, cos, exp}.</summary>
        public TranscendentalMap TranscendentalMap { get; set; } = TranscendentalMap.Sine;
        /// <summary>Real part of the multiplier λ. Default 1.0 (structured
        /// exploding sine). For λ·exp z, |λ| &lt; 1/e ≈ 0.37 gives a Cantor
        /// bouquet; larger λ explodes the Julia set to the whole plane.</summary>
        public double TranscendentalLambdaRe { get; set; } = 1.0;
        /// <summary>Imaginary part of the multiplier λ.</summary>
        public double TranscendentalLambdaIm { get; set; } = 0.0;
        /// <summary>Non-modulus bailout R for the escape axis (|Im z| for
        /// sin/cos, Re z for exp). Entire maps have no escape radius, so this is
        /// the axis threshold, not a magnitude. Default 50.</summary>
        public double TranscendentalBailout { get; set; } = 50.0;

        public Complex[]? NewtonPolyCoeffs { get; set; }

        public List<AffineMap>? IFSMaps { get; set; }

        public string? UserEquationSource { get; set; }

        /// <summary>
        /// Name of the saved <see cref="UserEquationEntry"/> the current source
        /// came from. Null when the user has typed a custom equation that doesn't
        /// match any saved entry. Region save/recall uses this to round-trip
        /// the equation by reference (name) rather than copying source into JSON.
        /// </summary>
        public string? UserEquationName { get; set; }

        /// <summary>
        /// View rotation applied to the UserEquation parameter plane, in degrees
        /// (CCW). Rotates the (dx, dy) pixel offset before adding to center so the
        /// rendered fractal appears tilted. 0 = unrotated.
        /// </summary>
        public double UserEquationRotationDegrees { get; set; } = 0.0;

        /// <summary>
        /// #1088 — the equation in <see cref="UserEquationSource"/> is meant for
        /// CalcGen (Compile &amp; Load / Generate) rather than only the live
        /// interpreter. Replaces the old DSL-tab source + active-tab pair: there is
        /// one source in one language, and the interpreter renders it either way
        /// (live, headless, relief twins), so this flag never changes the image;
        /// it routes the editor.
        /// </summary>
        public bool UserEquationUseCalcGen { get; set; }

        /// <summary>
        /// When true, the UserEquation calculator skips its parallel-perturbation
        /// Jacobian trajectory (2× delegate calls per iteration) and emits zero
        /// surface normals at escape. 3D Phong themes degrade to flat lighting,
        /// but throughput roughly doubles for expensive equations. Default false
        /// preserves the full-fidelity Hubbard-Douady gradient path.
        /// </summary>
        public bool UserEquationSkipJacobian { get; set; } = false;

        /// <summary>#2127 — how an escaped pixel of the User Equation, Sandbox and Compile &amp; Load
        /// calculators gets its smooth iteration count, and with it the surface normal: the degree-2 formula,
        /// or the degree measured on the pixel's last two iterates. Auto measures it only for a map whose
        /// exponent changes; every other equation is byte-identical.</summary>
        public EquationSmoothing UserEquationSmoothing { get; set; } = EquationSmoothing.Auto;

        /// <summary>#2129 — runs per pixel of a User Equation that draws random numbers (<c>hash</c>,
        /// <c>rand</c>), each with its own numbers; the pixel shows <see cref="UserEquationRunColour"/> over them.
        /// 1 (default) = off, byte-identical. No effect on an equation without random numbers. At most 4096.</summary>
        public int UserEquationSamples { get; set; } = 1;

        /// <summary>#2129 — the most runs per pixel.</summary>
        public const int MaxUserEquationSamples = 4096;

        /// <summary>#2129 — what the runs of a pixel are coloured by (from 2 <see cref="UserEquationSamples"/> on).</summary>
        public EscapeStatistic UserEquationRunColour { get; set; } = EscapeStatistic.Fraction;

        /// <summary>#2129 — changes every random number of the User Equation, its z0 seed and its Bail if. 0
        /// (default) = the numbers as the text gives them. A <c>hash</c> of constants alone stays as it is.</summary>
        public int UserEquationRandomSeed { get; set; }

        /// <summary>#1989 — when set, the User Equation draws real 2D Newton basins instead of an
        /// escape-time map: this is a scalar potential Φ(x, y) and each pixel runs Newton-Raphson on
        /// ∇Φ = 0 (symbolic gradient and Hessian), coloured by the root it reaches. Null/empty = off.</summary>
        public string? UserEquationPotential { get; set; }

        /// <summary>#1989 — the roots the real-Newton mode colours by, "x, y; x, y; ...". Null/empty =
        /// discovered from the frame.</summary>
        public string? UserEquationNewtonRoots { get; set; }

        /// <summary>#542 — optional seed for the iteration start value z0, as a
        /// bare CalcGen-DSL expression over <c>c</c> (the pixel) and constants.
        /// Null/empty ⇒ z0 = 0 (Mandelbrot orbit; legacy, byte-identical).
        /// <c>c</c> ⇒ z0 = pixel (Julia — pair with a literal constant in the
        /// step, e.g. <c>log(sin(abs(1/z))) + (-1.55*i)</c>). A critical-point
        /// expression gives the correct Mandelbrot set for non-polynomial
        /// families whose critical point is not 0.</summary>
        public string? UserEquationSeed { get; set; }

        /// <summary>#544 — optional convergence bailout: a boolean CalcGen-DSL
        /// condition over <c>z</c> / <c>prev</c> / <c>c</c> / <c>n</c> /
        /// <c>iter</c>. Null/empty ⇒ escape-radius test only (legacy). When it
        /// becomes true the orbit stops early and the pixel is classified
        /// "converged" and coloured by convergence speed, enabling Newton /
        /// Magnet / Nova style maps whose interesting region converges rather
        /// than escapes. Typical form: <c>abs(z - prev) &lt; 0.0001</c>.</summary>
        public string? UserEquationBailoutCondition { get; set; }

        /// <summary>#859 — when true AND a bailout condition is set, that
        /// condition becomes the SOLE escape test: the modulus bailout
        /// (<c>|z|² ≥ R²</c>) is disabled so a non-modulus condition like
        /// <c>abs(im(z)) &gt; 50</c> (entire transcendental maps: λ·sin/exp z)
        /// or <c>re(z) &gt; 50</c> controls escape without being shadowed by the
        /// modulus test. A non-finite guard stops runaway overflow (exp). In
        /// this mode the condition-trigger is coloured through the EXTERIOR
        /// smooth+normal+DE path (full theming) rather than the raw-iter
        /// "converged" path. Default false = legacy behaviour (modulus + the
        /// #544 converged path), byte-identical. Honoured by the live DSL
        /// calculators (UserEquation + Sandbox) and, compiled in, by CalcGen
        /// calculators (Compile &amp; Load, #860).</summary>
        public bool UserEquationBailoutReplacesModulus { get; set; } = false;

        /// <summary>
        /// Source for the Sandbox fractal — a restricted expression DSL parsed by
        /// <see cref="SandboxExpression"/>. Safe to evaluate in untrusted contexts:
        /// no BCL access, no IO, no reflection.
        /// </summary>
        public string? SandboxSource { get; set; }

        /// <summary>
        /// Name of the saved <see cref="SandboxEquationEntry"/> the current source
        /// came from. Round-tripped by region save/recall the same way
        /// <see cref="UserEquationName"/> is.
        /// </summary>
        public string? SandboxName { get; set; }

        public string IFSPresetName { get; set; } = "Sierpinski Triangle";
        public int IFSIterations { get; set; } = 2_000_000;

        public string LSystemPresetName { get; set; } = "Hilbert";
        public int LSystemDepth { get; set; } = 5;

        /// <summary>Plasma diamond-square roughness coefficient. Per
        /// subdivision the displacement amplitude is multiplied by
        /// 2^(−roughness). roughness=0 collapses to a smooth bilinear
        /// gradient; roughness=1 preserves full amplitude at every level
        /// (very rocky terrain). Default 0.55 matches the visually
        /// "cloudy" Apophysis-style plasma palette.</summary>
        public double PlasmaRoughness { get; set; } = 0.55;

        /// <summary>PRNG seed for the Plasma calculator. Same (W, H, seed,
        /// roughness) deterministically produces the same field.</summary>
        public int PlasmaSeed { get; set; } = 12345;

        /// <summary>Number of distinct Acid Warp patterns (#247). Single source
        /// of truth shared by <c>AcidWarpCalculator</c> (Engine) and the params
        /// view-model (UI, which references only Abstractions). The pattern
        /// selector is taken modulo this.</summary>
        public const int AcidWarpPatternCount = 20;

        /// <summary>When true the Acid Warp calculator renders the animated
        /// "ACID FOG" title card (#250) — a clean-room homage to the Acid Warp
        /// intro, distinct in name and styling — over the current pattern field.
        /// A dedicated flag (not an out-of-range <see cref="AcidWarpPattern"/>
        /// sentinel) so the params-panel Pattern control never coerces it away.
        /// Process-only: never persisted to a region or animation.</summary>
        public bool AcidWarpTitleCard { get; set; } = false;

        /// <summary>Acid Warp pattern selector (#247). Index into the
        /// clean-room procedural pattern table in <c>AcidWarpCalculator</c>;
        /// wrapped modulo the pattern count so any value is legal. Each pattern
        /// is a closed-form map from pixel coordinate to a cyclic scalar
        /// sampled through the active colour map. Default 0 = concentric
        /// rings.</summary>
        public int AcidWarpPattern { get; set; } = 0;

        /// <summary>Global frequency scale for the Acid Warp pattern (#247) —
        /// multiplies ring / wave / spoke density. Default 1.0.</summary>
        public double AcidWarpFrequency { get; set; } = 1.0;

        /// <summary>Acid Warp pattern centre X in normalised units where the
        /// shorter screen axis spans [-1, 1] and 0 is screen centre (#247).
        /// Shifts the focus of radial / angular patterns.</summary>
        public double AcidWarpCenterX { get; set; } = 0.0;

        /// <summary>Acid Warp pattern centre Y (see <see cref="AcidWarpCenterX"/>).</summary>
        public double AcidWarpCenterY { get; set; } = 0.0;

        /// <summary>PRNG seed for the Acid Warp stochastic patterns (#247).
        /// Deterministic: same (pattern, seed, size) yields the same
        /// field.</summary>
        public int AcidWarpSeed { get; set; } = 12345;

        /// <summary>Acid Warp domain-warp strength (#253 / IDEA-3). Displaces the
        /// pattern sampling coordinate by a smooth interference field before the
        /// pattern is evaluated, folding straight rings/waves into organic
        /// swirls. 0 = no warp (default); ~0.1–0.5 is a pleasant range.</summary>
        public double AcidWarpWarpStrength { get; set; } = 0.0;

        /// <summary>Acid Warp continuous pattern morph toggle (#247 follow-up).
        /// When false (default) the pattern selector is the discrete integer
        /// <see cref="AcidWarpPattern"/> and animating it hard-cuts between
        /// fields. When true the calculator instead reads the continuous
        /// <see cref="AcidWarpFlow"/> position and blends adjacent patterns in
        /// field space, so animating Flow melts smoothly from one pattern into
        /// the next — the flowing, never-settling classic Acid Warp motion.
        /// Byte-identical to the discrete path when off.</summary>
        public bool AcidWarpMorph { get; set; } = false;

        /// <summary>Acid Warp continuous pattern position, active only when
        /// <see cref="AcidWarpMorph"/> is true. The integer part (mod the
        /// pattern count) selects the base pattern; the fractional part is the
        /// blend weight toward the next pattern. Animate it 0 → pattern-count
        /// for an endless morph through every pattern, wrapping seamlessly.
        /// Default 0.0 (== pattern 0, no blend).</summary>
        public double AcidWarpFlow { get; set; } = 0.0;

        /// <summary>Cross-fractal domain-warp toggle (#253 / IDEA-3). When true
        /// the 2D escape-time family (Julia, Burning Ship, Tricorn, Multibrot,
        /// Magnet, Glynn, Phoenix, Spider) displaces each pixel's sampling
        /// coordinate by a smooth sine-interference field before iterating,
        /// folding the fractal into organic swirls. Off (default) or
        /// <see cref="DomainWarpStrength"/> == 0 → byte-identical to the
        /// un-warped fractal. Only active at shallow zoom (the deep-zoom
        /// perturbation path is intentionally excluded).</summary>
        public bool DomainWarpEnabled { get; set; } = false;

        /// <summary>Cross-fractal domain-warp strength (#253 / IDEA-3). Fraction
        /// of the half-view span the warp field may displace a coordinate by.
        /// 0 = no warp (default, byte-identical); ~0.05–0.4 is a pleasant range.
        /// Requires <see cref="DomainWarpEnabled"/>.</summary>
        public double DomainWarpStrength { get; set; } = 0.0;

        /// <summary>Cross-fractal domain-warp frequency (#253 / IDEA-3). Spatial
        /// density of the warp field — higher folds the fractal at a finer
        /// scale. Default 1.0.</summary>
        public double DomainWarpFrequency { get; set; } = 1.0;

        /// <summary>Optional explicit Flame-fractal map list. When null the
        /// renderer falls back to <see cref="FlamePresetName"/> from
        /// <c>FlamePresets.All</c>.</summary>
        public List<FlameMap>? FlameMaps { get; set; }

        /// <summary>#2130 — the flame's maps as equations, one per line (<see cref="FlameMapText"/>). Set, it
        /// replaces the preset and <see cref="FlameMaps"/>. Null = off.</summary>
        public string? FlameUserMaps { get; set; }

        /// <summary>#2130 — the constant <c>c</c> of the flame's equations. Default: the c of Douady's rabbit.</summary>
        public double FlameCRe { get; set; } = -0.12256;
        /// <summary>#2130 — see <see cref="FlameCRe"/>.</summary>
        public double FlameCIm { get; set; } = 0.74486;

        /// <summary>Built-in Flame preset name. Default Sierpinski-Variation
        /// is the simplest visually-distinct flame (Sierpinski IFS with
        /// sinusoidal variation per leg).</summary>
        public string FlamePresetName { get; set; } = "Sierpinski Variation";

        /// <summary>Chaos-game sample count per render. Flames need an order
        /// of magnitude more samples than plain IFS because variations
        /// spread density and gamma tone-map needs a fat histogram.</summary>
        public int FlameIterations { get; set; } = 8_000_000;

        /// <summary>Gamma applied to the log-density before palette lookup.
        /// Apophysis default 2.2. Lower = punchier highlights, higher = more
        /// dynamic range in dim regions.</summary>
        public double FlameGamma { get; set; } = 2.2;

        /// <summary>Vibrancy ∈ [0, 1] (Apophysis term). Blends the gamma-
        /// corrected colour back toward the linear colour: 1 = full
        /// gamma-on-colour (saturated highlights), 0 = pure linear
        /// (preserves filament tint). Default 0.8.</summary>
        public double FlameVibrancy { get; set; } = 0.8;

        public string AttractorPresetName { get; set; } = "Clifford";
        public int AttractorIterations { get; set; } = 2_000_000;
        public double AttractorA { get; set; } = -1.4;
        public double AttractorB { get; set; } = 1.6;
        public double AttractorC { get; set; } = 1.0;
        public double AttractorD { get; set; } = 0.7;

        public int NewtonExponent { get; set; } = 3;
        public double NewtonRelaxation { get; set; } = 1.0;

        /// <summary>#1294 — Nova renders the relaxed Newton map plus a constant,
        /// z := z − R·f(z)/f′(z) + c, for f(z) = z^d − 1. False (default) = the
        /// parameter plane: c is the pixel and every orbit starts at
        /// <see cref="NovaZ0"/>. True = the Julia plane: z₀ is the pixel and c is
        /// <see cref="NovaJuliaC"/>.</summary>
        public bool NovaJuliaMode { get; set; } = false;

        /// <summary>#1294 — Nova parameter-plane start point z₀. Default 1, a root
        /// of z^d − 1 and so a critical point of the Newton map (exactly so at
        /// relaxation R = 1): the orbit of a critical point decides which c give
        /// an attracting cycle.</summary>
        public Complex NovaZ0 { get; set; } = new Complex(1.0, 0.0);

        /// <summary>#1294 — the fixed c added each step in Nova Julia mode.</summary>
        public Complex NovaJuliaC { get; set; } = new Complex(-0.5, 0.0);

        /// <summary>#1980 — opt-in chaos early-out for maps where nothing escapes (Nova, Newton, and User
        /// Equations of that kind: ChaosEarlyOutRule): a pixel
        /// that has not converged stops once its orbit's multiplier |Π f′(z_n)| passes
        /// 10^<see cref="ChaosEarlyOutLog10"/>, and colours as non-converged (as at the iteration cap).
        /// Off by default (frames unchanged). Idea: pauldelbrot, fractalforums.org topic 5693.</summary>
        public bool ChaosEarlyOut { get; set; } = false;

        /// <summary>#1980 — the early-out's threshold, log10 of the multiplier (default 200).</summary>
        public double ChaosEarlyOutLog10 { get; set; } = 200;

        /// <summary>#1981 — opt-in rotation-domain colouring for non-converged pixels (Julia, Phoenix,
        /// Magnet 1 / 2, Newton, Nova; #1984 holomorphic User Equations). Each is classified by its orbit's Lyapunov exponent λ: a rotation
        /// domain (|λ| below max(<see cref="RotationDomainEpsilon"/>, <see cref="RotationDomainBound"/> / N);
        /// Siegel disks, Herman rings) shades from <see cref="RotationDomainEdgeColor"/> at its boundary
        /// to <see cref="RotationDomainColor"/> by the |f′| / |f″| distance estimate; a chaotic orbit
        /// (λ above it) paints <see cref="RotationDomainChaosColor"/>; an attracting one keeps its colour.
        /// Double tier only. Off by default (frames unchanged). Idea: pauldelbrot, fractalforums.org topic 5693.</summary>
        public bool RotationDomainColoring { get; set; } = false;

        /// <summary>#1981 — the Lyapunov threshold ε (nats per step; default 1e-5, the post's).</summary>
        public double RotationDomainEpsilon { get; set; } = 1e-5;

        /// <summary>#1981 — the bound K on |log|Π f′|| in nats: a finite-N orbit in a rotation domain has
        /// |λ| ≈ K / N, so the threshold is max(ε, K / N) (default 16).</summary>
        public double RotationDomainBound { get; set; } = 16;

        /// <summary>#1981 — pixels of distance over which a rotation domain shades from edge to centre colour.</summary>
        public double RotationDomainShadeWidth { get; set; } = 24;

        /// <summary>#1981 — a rotation domain's colour away from its boundary (ARGB).</summary>
        public uint RotationDomainColor { get; set; } = 0xFF4FB3FFu;

        /// <summary>#1981 — a rotation domain's colour at its boundary (ARGB).</summary>
        public uint RotationDomainEdgeColor { get; set; } = 0xFF0A1C40u;

        /// <summary>#1981 — the colour of a chaotic non-converged orbit (ARGB; yellow, not red).</summary>
        public uint RotationDomainChaosColor { get; set; } = 0xFFFFCC00u;

        /// <summary>Initial prev-z offset for the Secant basin renderer.
        /// Secant's two-point recurrence is undefined when prev = z, so
        /// the first prev is set to (pixel + offset). Default (0.5, 0)
        /// gives a stable starting chord across the unit-roots
        /// configuration; the imaginary component biases the early
        /// chord direction without changing the asymptotic basins.</summary>
        public Complex SecantInitialOffset { get; set; } = new Complex(0.5, 0.0);

        /// <summary>Spider c-decay coefficient. Each iteration
        /// updates c := decay · c + z. Default 0.5 = canonical
        /// Spider. decay = 1.0 cancels mutation (degenerates to
        /// Mandelbrot); decay = 0 reseeds c to z each step
        /// (heavy chaos). Clamped to [0, 1] in the calculator.</summary>
        public double SpiderCDecay { get; set; } = 0.5;

        /// <summary>Magnet 1 / 2 (#852): colour the basin of the attracting
        /// fixed point z = 1 by *convergence rate* rather than leaving it flat
        /// InSetColor. The Magnet maps are renormalizations of the Ising model
        /// with two attractors (z → 1 and z → ∞); plain escape-time colouring
        /// captures only the → ∞ basin. When true (default — the
        /// mathematically-honest look), the calculator also breaks on
        /// |z − 1| &lt; <see cref="MagnetConvergenceEpsilon"/> and shades those
        /// pixels by a smooth convergence count through the active palette.
        /// When false the family renders as plain escape-time (byte-identical
        /// to before #852). Only consulted for Magnet1 / Magnet2.</summary>
        public bool MagnetConvergence { get; set; } = true;

        /// <summary>Distance threshold |z − 1| below which a Magnet orbit is
        /// treated as converged to the z = 1 fixed point (see
        /// <see cref="MagnetConvergence"/>). Smaller = tighter basins / more
        /// iterations before a pixel counts as converged. Default 1e-4.</summary>
        public double MagnetConvergenceEpsilon { get; set; } = 1e-4;

        public int BuddhaSamples { get; set; } = 500_000;
        public int BuddhaIterLow { get; set; } = 500;
        public int BuddhaIterMid { get; set; } = 5_000;
        public int BuddhaIterHigh { get; set; } = 50_000;

        /// <summary>#1218 — Buddhabrot / Nebulabrot (escaping orbits): an orbit that
        /// escapes in fewer steps is not drawn. The fast escapers are the bulk of the
        /// samples and wash the |c| &lt;= 2 disc with a flat haze (Nebulabrot's red
        /// disc); 0 draws them all. The Anti types keep bounded orbits and ignore it.
        /// Default 12, as the Dual Buddhabrot's DualBuddhaMinIter.</summary>
        public int BuddhaMinIter { get; set; } = 12;

        /// <summary>Output blend for the Buddhabrot family. NebulabrotBands
        /// keeps the classic three-band R/G/B composite; ColorMap log-norms
        /// a single-channel hit histogram and feeds it through the active
        /// IColorMap. Defaults differ per FractalType (single-channel calcs
        /// pick ColorMap, 3-band calcs pick NebulabrotBands).</summary>
        public BuddhaColorMode BuddhaColorMode { get; set; } = BuddhaColorMode.NebulabrotBands;

        /// <summary>Render quality for the Buddhabrot family. Standard matches
        /// the classic per-pixel splat. HighDefinition enables stochastic
        /// bilinear splatting (4-tap subpixel jitter), real-axis mirror sample
        /// duplication (free 2× effective sample count), joint-channel
        /// normalisation, and low-hit noise-floor rejection. HD trades ~15-20%
        /// extra CPU per sample for substantially smoother filaments and a
        /// cleaner background (no speckle lift).</summary>
        public BuddhaQualityMode BuddhaQualityMode { get; set; } = BuddhaQualityMode.Standard;

        /// <summary>Use Metropolis-Hastings importance sampling. When the
        /// view is zoomed in, the vast majority of uniform random samples
        /// produce orbits that don't enter the viewport — MH concentrates
        /// samples on c values whose orbits hit pixels the user can see.
        /// Big quality gain when zoomed, small loss when fully zoomed out.</summary>
        public bool BuddhaMetropolis { get; set; } = false;

        /// <summary>Progressive accumulation: split the sample budget into
        /// chunks and composite to the output buffer between chunks. The
        /// user can cancel mid-render and still get a usable image. Cost is
        /// a few extra composites per render (cheap relative to sampling).</summary>
        public bool BuddhaProgressive { get; set; } = false;

        /// <summary>Deterministic RNG seed for the Buddhabrot family Monte
        /// Carlo sampler. Because Buddha is an alt calculator with no cheap
        /// recolor path, any setting change forces a full re-sample; without a
        /// fixed seed each re-sample is a different random realization, so the
        /// fractal appears to 'morph' when unrelated settings (color theme,
        /// quality, lighting) change. A fixed seed makes identical params
        /// render an identical image. Change the seed to draw a different
        /// (but reproducible) sampling of the same fractal. (#193)</summary>
        public int BuddhaSeed { get; set; } = 12345;

        /// <summary>#837 — automatic zoom-detail compensation for the Buddhabrot
        /// family. A zoomed viewport catches far fewer of the fixed-domain
        /// sample orbits, so per-pixel hit counts collapse and the frame goes
        /// dark/grainy (sparse coverage, not under-normalisation). When true and
        /// the view is zoomed past <see cref="BuddhaZoomCompensationThreshold"/>,
        /// the sampler scales the effective sample budget with zoom (capped: ×64
        /// with uniform sampling, shared with the window factor; ×8 with
        /// Metropolis). #1224 — uniform sampling stays on up to zoom 100, where
        /// it is far faster than Metropolis for less noise; past it (and always
        /// for Dual Buddhabrot, past the threshold) Metropolis-Hastings turns
        /// on, concentrating samples on c values whose orbits reach the visible
        /// pixels. Below the threshold this is a no-op, so zoomed-out renders are
        /// byte-identical to before. The structural change on zoom (a density
        /// plot re-populates as the contributing orbit set changes) is
        /// algorithm-inherent and unaffected.</summary>
        public bool BuddhaZoomCompensation { get; set; } = true;

        /// <summary>#1224 — <see cref="BuddhaSamples"/> is the budget for a
        /// 640×480 frame; a larger frame samples proportionally more, so the
        /// hit density (brightness, grain) does not fall as the window grows.
        /// Never scales down. Uniform sampling only: Metropolis already deposits
        /// thousands of hits per pixel. Off = the same budget at every size.</summary>
        public bool BuddhaScaleSamplesWithWindow { get; set; } = true;

        // ── Dual Buddhabrot (#1124, epic #1114 S10) ─────────────────────────
        /// <summary>Default per-channel colours — colour-blind-safe blue / amber /
        /// near-white (no red↔green coding).</summary>
        public const uint DualBuddhaDefaultColorZ = 0xFF2659F2u, DualBuddhaDefaultColorCB = 0xFFFFB81Au,
                          DualBuddhaDefaultColorCE = 0xFFE6E6F2u;
        /// <summary>c-orbit seed (real). Sweeping it re-textures the CB / CE channels
        /// while the Z channel (classic Buddhabrot) stays fixed.</summary>
        public double DualBuddhaCSeedX { get; set; } = 0.5;
        /// <summary>c-orbit seed (imaginary). Off-axis seeds break the real-axis
        /// symmetry of the c channels (HD mirror sampling is turned off for them).</summary>
        public double DualBuddhaCSeedY { get; set; } = 0.0;
        /// <summary>Minimum escape count for an orbit to be deposited (all channels).
        /// Drops fast escapers that otherwise wash the |s| ≤ 2 disc. 0 = classic.</summary>
        public int DualBuddhaMinIter { get; set; } = 12;
        /// <summary>Channel composite: per-channel colours (default) or theme.</summary>
        public DualBuddhaComposite DualBuddhaComposite { get; set; } = DualBuddhaComposite.Channels;
        public uint DualBuddhaColorZ { get; set; } = DualBuddhaDefaultColorZ;
        public uint DualBuddhaColorCB { get; set; } = DualBuddhaDefaultColorCB;
        public uint DualBuddhaColorCE { get; set; } = DualBuddhaDefaultColorCE;
        /// <summary>Per-channel gain (0 hides the channel).</summary>
        public double DualBuddhaGainZ { get; set; } = 1.0;
        public double DualBuddhaGainCB { get; set; } = 1.0;
        public double DualBuddhaGainCE { get; set; } = 0.35;
        /// <summary>Dual Buddhabrot c-channel deposition (#1125).</summary>
        public DualBuddhaDeposit DualBuddhaDeposit { get; set; } = DualBuddhaDeposit.Orbits;
        /// <summary>Dual Buddhabrot outcome Nebulabrot (#1125): Off, or one outcome
        /// banded by BuddhaIterLow / BuddhaIterMid.</summary>
        public DualBuddhaNebula DualBuddhaNebula { get; set; } = DualBuddhaNebula.Off;
        /// <summary>Dual Buddhabrot anti mode (#1125): deposit bounded orbits —
        /// R = z for s ∈ M \ M_c, G = c for s ∈ M_c, B = z for s ∈ M_c.</summary>
        public bool DualBuddhaAnti { get; set; } = false;

        // Mandelbox (Tom Lowe, 2010). Box-fold + sphere-fold + scale DE.
        /// <summary>Mandelbox scale parameter. Per iter:
        /// z = scale · sphereFold(boxFold(z)) + c. Default 2.0;
        /// −1.5 (Juliabox-like inversion), 2.0 (canonical), 3.0
        /// (open-pore variants) are classic values.</summary>
        public double MandelboxScale { get; set; } = 2.0;
        /// <summary>Fixed radius for the sphere-fold band. Points with
        /// |z| in [minRadius, fixedRadius] scale by fixedR²/|z|².
        /// Default 1.0.</summary>
        public double MandelboxFixedRadius { get; set; } = 1.0;
        /// <summary>Inner radius for the sphere-fold. Points with
        /// |z| &lt; minRadius scale uniformly by fixedR²/minR² (a
        /// constant per-iteration zoom). Default 0.5.</summary>
        public double MandelboxMinRadius { get; set; } = 0.5;
        /// <summary>DE inner iteration count. Higher = sharper folds,
        /// more time per step. Default 12.</summary>
        public int MandelboxIterations { get; set; } = 12;
        /// <summary>Bailout for the DE inner loop. |z|² above this exits
        /// early so deep escape doesn't waste cycles. Default 1024.</summary>
        public double MandelboxBailout { get; set; } = 1024.0;
        public double MandelboxCameraDistance { get; set; } = 12.0;
        public double MandelboxCameraTheta { get; set; } = Math.PI * 0.25;
        public double MandelboxCameraPhi { get; set; } = Math.PI * 0.35;
        public double MandelboxLightTheta { get; set; } = Math.PI * 0.25;
        public double MandelboxLightPhi { get; set; } = Math.PI * 0.45;
        public int MandelboxMaxSteps { get; set; } = 128;
        public double MandelboxEpsilon { get; set; } = 0.0015;

        // #2229 - Amazing Octahedron (Pupukuusikko, fractalforums.org topic 5705, 2026-12-09), a
        // variant of Tom Lowe's Amazing Box. Formula: Engine/Calculators/AmazingOctahedronCalculator.cs.
        /// <summary>Scale: z = Scale * fold(invert(z)) + c. Default 1; -5..5.</summary>
        public double AmazingOctaScale { get; set; } = 1.0;
        /// <summary>Box fold limit, applied after the sphere inversion. Default 0.56; smaller gives a
        /// larger and smoother octahedron.</summary>
        public double AmazingOctaFold { get; set; } = 0.56;
        /// <summary>MaxR: radius of the sphere inversion z * MaxR^2 / |z|^2. Default 1.</summary>
        public double AmazingOctaInversionRadius { get; set; } = 1.0;
        /// <summary>MinR: inside this radius the inversion is a constant zoom MaxR^2 / MinR^2.
        /// Default 1e-10 (never reached: a pure inversion).</summary>
        public double AmazingOctaInnerRadius { get; set; } = 1e-10;
        /// <summary>Radius of the sphere every iterate is measured against. Default 0.32.</summary>
        public double AmazingOctaShellRadius { get; set; } = 0.32;
        /// <summary>Iterations of the running minimum. Default 30.</summary>
        public int AmazingOctaIterations { get; set; } = 30;
        /// <summary>Stop iterating once |z| is above this. Default 1000.</summary>
        public double AmazingOctaBailout { get; set; } = 1000.0;
        /// <summary>Every march step is this times the distance estimate. Default 0.5, the author's value;
        /// lower it when rays step through the surface (small Fold), or raise it to 1 with the Bound rule.</summary>
        public double AmazingOctaDeMultiplier { get; set; } = 0.5;
        /// <summary>The author's distance, or the proven lower bound (Auto: the bound in Julia mode).</summary>
        public AmazingOctaStepRule AmazingOctaStepRule { get; set; } = AmazingOctaStepRule.Auto;
        /// <summary>Julia mode: add the constant JuliaX / Y / Z instead of the sample point.</summary>
        public bool AmazingOctaJulia { get; set; } = false;
        public double AmazingOctaJuliaX { get; set; } = 0.8;
        public double AmazingOctaJuliaY { get; set; } = 0.2;
        public double AmazingOctaJuliaZ { get; set; } = 0.2;
        /// <summary>What colours the surface (an orbit trap, or steps + depth).</summary>
        public AmazingOctaColorSource AmazingOctaColorSource { get; set; } = AmazingOctaColorSource.TrapRadius;
        /// <summary>How many iterations feed the colour trap. Few give broad areas of one colour, many
        /// give fine grain. Default 3.</summary>
        public int AmazingOctaColorIterations { get; set; } = 3;
        public double AmazingOctaCameraDistance { get; set; } = 2.0;
        public double AmazingOctaCameraTheta { get; set; } = Math.PI * 0.25;
        public double AmazingOctaCameraPhi { get; set; } = Math.PI * 0.35;
        public double AmazingOctaLightTheta { get; set; } = Math.PI * 0.25;
        public double AmazingOctaLightPhi { get; set; } = Math.PI * 0.45;
        public int AmazingOctaMaxSteps { get; set; } = 256;
        public double AmazingOctaEpsilon { get; set; } = 0.001;

        // KIFS (Kaleidoscopic IFS). Repeated reflective fold + scale-from-pivot
        // DE. KifsFold selects which fold table runs per iter:
        //   Menger     — Knighty's sort-3 fold, scale 3 from (1,1,1).
        //   Sierpinski — 3 vertex reflections, scale 2 from (1,1,1).
        public KifsFoldKind KifsFold { get; set; } = KifsFoldKind.Menger;
        /// <summary>DE inner iter count. Higher = sharper detail, slower.
        /// Default 14 — Menger sponge reads as recognisable at this depth.</summary>
        public int KifsIterations { get; set; } = 14;
        /// <summary>Per-iter linear scale applied after fold. Defaults are
        /// fold-specific; the calculator picks 3.0 for Menger and 2.0 for
        /// Sierpinski when this is left at sentinel 0.</summary>
        public double KifsScale { get; set; } = 0.0;
        public double KifsOffsetX { get; set; } = 1.0;
        public double KifsOffsetY { get; set; } = 1.0;
        public double KifsOffsetZ { get; set; } = 1.0;
        /// <summary>Bailout for DE inner loop. |z|² above this exits early.</summary>
        public double KifsBailout { get; set; } = 1024.0;
        public double KifsCameraDistance { get; set; } = 4.0;
        public double KifsCameraTheta { get; set; } = Math.PI * 0.25;
        public double KifsCameraPhi { get; set; } = Math.PI * 0.35;
        public double KifsLightTheta { get; set; } = Math.PI * 0.25;
        public double KifsLightPhi { get; set; } = Math.PI * 0.45;
        public int KifsMaxSteps { get; set; } = 160;
        public double KifsEpsilon { get; set; } = 0.0012;

        // Quaternion Julia (Hart 1989). q_{n+1} = q_n² + c with q ∈ ℍ.
        // Renderer raymarches a 3D slice of the 4D set — pixel maps to
        // (x,y,z) ∈ ℝ³, the 4th component is pinned to QJuliaSliceW.
        /// <summary>Constant quaternion c, x component.</summary>
        public double QJuliaCX { get; set; } = -0.2;
        /// <summary>Constant quaternion c, y component.</summary>
        public double QJuliaCY { get; set; } = 0.4;
        /// <summary>Constant quaternion c, z component.</summary>
        public double QJuliaCZ { get; set; } = -0.4;
        /// <summary>Constant quaternion c, w component.</summary>
        public double QJuliaCW { get; set; } = -0.4;
        /// <summary>W component of the 3D slice plane through ℍ. Pixel
        /// (x,y,z) becomes q = (x,y,z, QJuliaSliceW). Sliding this slider
        /// reveals different 3D cross-sections of the same 4D set.</summary>
        public double QJuliaSliceW { get; set; } = 0.0;
        /// <summary>DE inner iteration count. Higher = sharper detail
        /// but more cycles per ray sample. Default 11 — quaternion Julia
        /// detail saturates around iter 10–14.</summary>
        public int QJuliaIterations { get; set; } = 11;
        /// <summary>|q|² escape threshold. 16 = canonical Hart bailout.</summary>
        public double QJuliaBailout { get; set; } = 16.0;
        public double QJuliaCameraDistance { get; set; } = 4.0;
        public double QJuliaCameraTheta { get; set; } = Math.PI * 0.25;
        public double QJuliaCameraPhi { get; set; } = Math.PI * 0.35;
        public double QJuliaLightTheta { get; set; } = Math.PI * 0.25;
        public double QJuliaLightPhi { get; set; } = Math.PI * 0.45;
        public int QJuliaMaxSteps { get; set; } = 160;
        public double QJuliaEpsilon { get; set; } = 0.0012;

        // Quaternion Mandelbrot (Norton 1982 / Holroyd). Same q := q² + c
        // squaring map as QuatJulia but c varies per pixel — c = (x, y, z,
        // QMandelSliceW) with the 3D raymarcher walking (x, y, z) through the
        // 4D c-space. q starts at the origin (membership test). DE uses the
        // Hubbard–Douady estimator with derivative dq/dc updated as
        // dq := 2·q·dq + 1 each iter.
        /// <summary>W component of the 4D slice plane through ℍ in c-space.
        /// Pixel (x, y, z) becomes c = (x, y, z, QMandelSliceW). Sliding this
        /// reveals different 3D cross-sections of the same 4D set.</summary>
        public double QMandelSliceW { get; set; } = 0.0;
        /// <summary>Reserved — alternate slice plane Z constant when a future
        /// slice-axis selector lets pixel.z route to c.W instead. Currently
        /// unused (raymarched z always feeds c.Z).</summary>
        public double QMandelSliceZ { get; set; } = 0.0;
        /// <summary>DE inner iteration count. Default 11 — quaternion
        /// Mandelbrot detail saturates around iter 10–14.</summary>
        public int QMandelIterations { get; set; } = 11;
        /// <summary>|q|² escape threshold. 16 = canonical Hart bailout.</summary>
        public double QMandelBailout { get; set; } = 16.0;
        public double QMandelCameraDistance { get; set; } = 4.0;
        public double QMandelCameraTheta { get; set; } = Math.PI * 0.25;
        public double QMandelCameraPhi { get; set; } = Math.PI * 0.35;
        public double QMandelLightTheta { get; set; } = Math.PI * 0.25;
        public double QMandelLightPhi { get; set; } = Math.PI * 0.45;
        public int QMandelMaxSteps { get; set; } = 160;
        public double QMandelEpsilon { get; set; } = 0.0012;
        // #909 — dual-orbit surface colouring (the 3D quaternion dual-orbit
        // render, deferred from #866). Renders the detailed quaternion Mandelbrot
        // solid but colours each surface point c by a SECOND orbit's escape
        // behaviour: a decoupled seed q0 = (seedX, seedY, seedZ, 0) iterated
        // under q²+c. The seed-0 orbit is bounded on the surface, so the c-orbit
        // (a Julia-style probe at that parameter) textures the solid with the
        // dual-orbit escape geometry. Default off = byte-identical.
        /// <summary>#909 — colour the quaternion Mandelbrot surface by a decoupled
        /// second orbit's smooth escape count (the 3D dual-orbit render).</summary>
        public bool QMandelDualOrbitColor { get; set; } = false;
        /// <summary>Decoupled second-orbit seed (vector part) for the dual-orbit
        /// surface colouring (#909).</summary>
        public double QMandelDualSeedX { get; set; } = 0.4;
        public double QMandelDualSeedY { get; set; } = 0.3;
        public double QMandelDualSeedZ { get; set; } = 0.2;

        // 2D heightfield relief (#102 Phase 1). Opt-in post-pass that treats the
        // escape-potential (smooth iteration count) as a height field and adds
        // real raised relief + horizon cast shadows on top of the active theme —
        // unlike the per-pixel Phong "3D" themes, which only emboss the slope.
        // Applies to escape-time 2D fractals (Mandelbrot, Tricorn, Burning Ship,
        // Julia, Multibrot, …). Ignored by 3D raymarchers and direct-colour
        // families (Apollonian etc.).
        /// <summary>Master toggle for the 2D heightfield relief post-pass.
        /// Default off (bit-identical to the flat/emboss render).</summary>
        public bool Relief2DEnabled { get; set; } = false;
        /// <summary>Vertical exaggeration of the height field (world height per
        /// normalised smooth-count unit). Larger = deeper carving + longer
        /// shadows. Default 1.0.</summary>
        public double Relief2DHeightScale { get; set; } = 1.0;
        /// <summary>Light compass direction in degrees (0 = +x/right, 90 = up).
        /// Default 135 (upper-left key light).</summary>
        public double Relief2DLightAzimuthDeg { get; set; } = 135.0;
        /// <summary>Light elevation above the plane in degrees. Lower = longer,
        /// more dramatic cast shadows. Default 30.</summary>
        public double Relief2DLightElevationDeg { get; set; } = 30.0;
        /// <summary>Cast-shadow darkness [0,1]. 0 = shadows computed but not
        /// applied; 1 = fully black shadows. Default 0.6.</summary>
        public double Relief2DShadowStrength { get; set; } = 0.6;
        /// <summary>Overall blend of the relief lighting against the flat themed
        /// colour [0,1]. 0 = flat (bypass); 1 = full relief. Default 1.0.</summary>
        public double Relief2DStrength { get; set; } = 1.0;
        /// <summary>#127 — ABSOLUTE-height relief (Phase-1 emboss path only). When
        /// false (default) relief is RELATIVE: a flat surface reads neutral and
        /// only real slopes shade, so a shallow whole-set view (near-flat exterior
        /// potential) changes little overall. When true, the flat-normal baseline
        /// is not subtracted, so the whole exterior surface tilts and shades by its
        /// orientation to the light — restoring a strong global 3D read on shallow
        /// views. No effect on the raymarch path (<see cref="Relief2DRaymarch"/>),
        /// which is already an absolute 3D surface.</summary>
        public bool Relief2DAbsolute { get; set; } = false;

        // #102 Phase 2 — oblique heightfield RAYMARCH. Instead of the screen-
        // space hillshade post-pass (Phase 1, above), extrude the smooth-count
        // height field into a true 3D surface z = h(x,y) and raymarch it from an
        // oblique camera, routing through the full ShadingPipeline. Gives real
        // perspective relief, a silhouette, and — because it is now a 3D scene —
        // volumetric fog / god-rays via the shared LightingFxData (the FX dialog
        // FogDensity / VolumeSteps knobs). Terrain height still comes from
        // Relief2DHeightScale; the sun + fog come from the Lighting struct.
        /// <summary>When true (and <see cref="Relief2DEnabled"/>), replace the
        /// flat 2D image with an oblique 3D raymarch of the height field. Default
        /// off — the Phase 1 hillshade post-pass runs instead.</summary>
        public bool Relief2DRaymarch { get; set; } = false;
        /// <summary>Oblique camera azimuth in degrees, orbiting the terrain around
        /// the up axis. 0 = looking along −Z toward the scene. Default 0.</summary>
        public double Relief2DCameraAzimuthDeg { get; set; } = 0.0;
        /// <summary>Oblique camera elevation above the ground plane in degrees.
        /// 90 = top-down (flat-looking); low = raking, dramatic silhouette.
        /// Default 45.</summary>
        public double Relief2DCameraElevationDeg { get; set; } = 45.0;
        /// <summary>Vertical field of view of the oblique camera in degrees.
        /// Default 50.</summary>
        public double Relief2DCameraFovDeg { get; set; } = 50.0;
        /// <summary>Frame-fill zoom for the oblique camera. 1.0 = the auto-framing
        /// that fills the window with the terrain; &gt;1 pulls the camera in (terrain
        /// larger, edges may clip); &lt;1 pulls back (more margin). Default 1.0.</summary>
        public double Relief2DCameraZoom { get; set; } = 1.0;

        // #2187 (#2077 slice 2) — the Relief 3D camera's full pose. The camera orbits
        // a centre on the terrain instead of the domain centre, rolls about its view
        // direction, and (with CameraAdaptiveDetail) tightens its hit tolerance by its
        // distance to the terrain. All 0 = the pre-#2187 camera, byte-identical.
        /// <summary>Orbit centre offset across the terrain (world x; the domain spans
        /// ±aspect/2). 0 = the domain centre.</summary>
        public double Relief2DCameraTargetX { get; set; }
        /// <summary>Orbit centre offset in height (world y, terrain units), added to the
        /// camera and its look-at point alike. 0 = the base plane.</summary>
        public double Relief2DCameraTargetY { get; set; }
        /// <summary>Orbit centre offset in depth (world z; the domain spans ±0.5).</summary>
        public double Relief2DCameraTargetZ { get; set; }
        /// <summary>Roll about the view direction, radians (positive turns the image
        /// clockwise, as the 3D cameras' <see cref="CameraRoll"/>).</summary>
        public double Relief2DCameraRoll { get; set; }

        // #132 Oblique 3D raymarch fidelity wave.
        /// <summary>Orthographic (parallel) projection instead of perspective.
        /// Removes the perspective stretch that grows with frame-fill/FOV — a
        /// clean "relief-map" look. Default false (perspective).</summary>
        public bool Relief2DCameraOrthographic { get; set; } = false;

        // S3 (#389) — thin-lens depth of field. Nearly free in the raymarcher:
        // the aperture jitters the ray origin, the focus distance keeps one plane
        // sharp. Perspective only (ortho has no lens). CPU relief path.
        /// <summary>Lens aperture radius in world units for depth of field.
        /// 0 = pinhole (no DOF, byte-identical default); larger = shallower focus /
        /// stronger bokeh. Quality scales with <see cref="Relief2DSupersample"/>
        /// (the lens is integrated over the supersample taps).</summary>
        public double Relief2DDofApertureRadius { get; set; } = 0.0;
        /// <summary>Focus distance along the view ray in world units — the plane
        /// kept sharp. ≤ 0 auto-focuses on the world origin (the fractal centre).
        /// Only consulted when <see cref="Relief2DDofApertureRadius"/> &gt; 0.</summary>
        public double Relief2DDofFocusDistance { get; set; } = 0.0;

        /// <summary>Roadmap S3 (#389/#400) — in-camera exposure in STOPS (EV). A
        /// camera-stage exposure applied to the relief beauty in linear light (×2^EV),
        /// independent of the S2 output view transform (the camera exposes the scene;
        /// the view transform still tonemaps the result afterwards). Part of the
        /// cinematic camera so it saves + animates with the camera. 0 (default) →
        /// byte-identical. Only the relief-raymarch path.</summary>
        public double Relief2DCameraExposureEv { get; set; } = 0.0;

        // ── Roadmap S4 (#389) — guided À-Trous denoise ────────────────────────
        // AO / soft shadow / reflections are Monte Carlo (noisy); the raymarch
        // now emits float normal + depth AOVs (#416), so an edge-avoiding À-Trous
        // wavelet pass (Dammertz 2010) can pay that noise down keyed on those
        // guides — smoothing within a surface, stopping at geometric edges — for
        // fewer supersamples at equal quality. Raymarch path only (needs the AOVs).
        /// <summary>Number of À-Trous denoise passes over the relief beauty, guided
        /// by the render's own float normal + depth AOVs. 0 = off (byte-identical
        /// default). Each pass doubles the tap dilation, so N passes reach a
        /// (2^(N+1)−1)-wide footprint. Only the oblique raymarch
        /// (<see cref="Relief2DRaymarch"/>) supplies the guides; a non-zero value
        /// forces the CPU relief trace (the GPU kernel emits no AOVs yet).</summary>
        public int Relief2DDenoiseIterations { get; set; } = 0;
        /// <summary>Denoise colour edge-stop. Smaller = sharper (stops at fainter
        /// colour differences); larger = smoother. Squared-RGB distance in [0,1].</summary>
        public double Relief2DDenoiseColorSigma { get; set; } = 0.10;
        /// <summary>Denoise normal edge-stop — smaller keeps geometric creases
        /// crisp. Consulted via the captured normal AOV.</summary>
        public double Relief2DDenoiseNormalSigma { get; set; } = 0.30;
        /// <summary>Denoise depth edge-stop — smaller keeps silhouettes crisp.
        /// Consulted via the captured world-units depth AOV.</summary>
        public double Relief2DDenoiseDepthSigma { get; set; } = 0.20;

        /// <summary>S4 (#402) — SVGF temporal denoise. When true (and the denoise is on),
        /// the relief denoise pass accumulates the noisy signal across frames — reproject
        /// the previous denoised frame along the motion-vector AOV and blend — then drives
        /// the À-Trous colour edge-stop by the per-pixel variance, so noise averages down
        /// over time and unconverged pixels filter wider. Needs a sequence render carrying
        /// a persistent SvgfHistory + a previous-frame camera; a single still (no history)
        /// falls back to the plain spatial denoise. Default false → byte-identical.</summary>
        public bool Relief2DDenoiseTemporal { get; set; } = false;

        /// <summary>History weight for <see cref="Relief2DDenoiseTemporal"/> (0..0.98) — how
        /// much of the reprojected previous frame to retain each frame. Higher = a longer,
        /// smoother trail (more temporal lag). Default 0.8.</summary>
        public double Relief2DDenoiseTemporalFeedback { get; set; } = 0.8;

        /// <summary>Variance-guiding strength for <see cref="Relief2DDenoiseTemporal"/> — how
        /// hard the per-pixel variance loosens the À-Trous colour edge-stop (0 = variance
        /// ignored). Default 4.</summary>
        public double Relief2DDenoiseVarianceScale { get; set; } = 4.0;

        /// <summary>S4 (#402) — adaptive-supersample coupling. When on AND the
        /// denoiser is active (<see cref="Relief2DDenoiseIterations"/> &gt; 0), the
        /// CPU relief raymarch drops its anti-alias supersample (the guided À-Trous
        /// filter cleans up the extra Monte-Carlo noise), so a denoised render costs
        /// far fewer primary rays for a comparable look — the whole point of the
        /// denoiser. See <c>DenoiseSupersampleCoupling</c> for the SS→SS mapping.
        /// Default OFF, and it never changes anything while denoise is off, so the
        /// single-frame path stays byte-identical.</summary>
        public bool Relief2DDenoiseAdaptiveSupersample { get; set; } = false;

        /// <summary>#1285 — run the À-Trous denoiser on its SIMD path
        /// (<c>AtrousParams.UseSimd</c>): several pixels per instruction, a faster
        /// denoise stage.
        /// Not byte-identical to the scalar path (float32, reordered sums), so it is
        /// off by default and the scalar path stays the reference. Falls back to
        /// scalar when SIMD isn't hardware-accelerated. Only bites when
        /// <see cref="Relief2DDenoiseIterations"/> &gt; 0.</summary>
        public bool Relief2DDenoiseSimd { get; set; } = false;

        /// <summary>S1 (#398) — per-pixel vector motion blur strength. 0 (default) = off.
        /// &gt;0 smears the relief beauty along the motion-vector AOV, scaled by this
        /// factor (1 = the full inter-frame screen displacement). Only bites when the
        /// motion AOV is populated (a sequence render supplying a previous-frame camera),
        /// so a still frame stays crisp; forces the CPU relief trace (motion capture)
        /// when &gt;0. Default 0 → byte-identical.</summary>
        public double Relief2DMotionBlurStrength { get; set; } = 0.0;

        /// <summary>Number of taps averaged along each pixel's motion vector for
        /// <see cref="Relief2DMotionBlurStrength"/> (more = smoother streak). Clamped to
        /// [2, 64]. Ignored while the strength is 0.</summary>
        public int Relief2DMotionBlurSamples { get; set; } = 8;

        /// <summary>Anti-alias supersampling factor: N×N rays per pixel, averaged.
        /// 1 = off, 2–4 = progressively smoother silhouette/edges at N² cost.
        /// Default 2.</summary>
        public int Relief2DSupersample { get; set; } = 2;
        /// <summary>Tone curve applied to the smooth-count height field before
        /// raymarching. Default <see cref="HeightCurve2D.Log"/> (tames boundary
        /// spikes into terrain).</summary>
        public HeightCurve2D Relief2DHeightCurve { get; set; } = HeightCurve2D.Log;

        /// <summary>S11 (#592) — which per-pixel field the relief height is built from:
        /// the smooth iteration count (default, the original source), the orbit-trap
        /// min-distance field, or a blend. <see cref="ReliefHeightSource.Trap"/> /
        /// <see cref="ReliefHeightSource.Blend"/> require an orbit-trap theme active
        /// (which populates <c>MandelbrotCalculator.TrapBuffer</c>); with none the trap
        /// field is empty and relief falls back to Smooth. Mandelbrot only for now.</summary>
        public ReliefHeightSource Relief2DHeightSource { get; set; } = ReliefHeightSource.Smooth;
        /// <summary>S11 (#592) — blend weight for <see cref="ReliefHeightSource.Blend"/>:
        /// 0 = all smooth, 1 = all trap. Ignored for the pure Smooth / Trap sources.
        /// Default 0.5.</summary>
        public double Relief2DHeightBlend { get; set; } = 0.5;

        /// <summary>#1029 — Distance height source: how far (as a fraction of the
        /// view's short axis) the height falls to about a third away from the set.
        /// Smaller = narrow ridges hugging the boundary; larger = broad hills.
        /// Clamped 0.002..0.2. View-relative, so it looks the same at any window size
        /// and zoom depth.</summary>
        public double Relief2DDistanceFalloff { get; set; } = 0.02;

        /// <summary>#1489 — PrimeTerrace height source: weight of the distance ramp that
        /// tilts each tread toward the set, in terrace steps (0 = flat treads, pure
        /// staircase; 1 = a ramp as tall as one step). Shares the ramp's reach with the
        /// Distance source (<see cref="Relief2DDistanceFalloff"/>). Clamped 0..8.</summary>
        public double Relief2DTerraceRamp { get; set; } = 1.0;

        /// <summary>#2282 — Physical height source: which field of the physics family is the height.</summary>
        public PhysicalHeightField Relief2DPhysicalField { get; set; } = PhysicalHeightField.Potential;

        /// <summary>#2282 — Physical height source: true (default) = the family's own limits, or the range of the
        /// values in view where it has none. False = <see cref="Relief2DPhysicalMin"/> to
        /// <see cref="Relief2DPhysicalMax"/>, in the field's own units; equal values mean automatic.</summary>
        public bool Relief2DPhysicalAutoLimits { get; set; } = true;
        /// <summary>#2282 — field value drawn at the ground (everything lower is cut off there).</summary>
        public double Relief2DPhysicalMin { get; set; } = 0.0;
        /// <summary>#2282 — field value drawn at full height (everything higher is cut off there).</summary>
        public double Relief2DPhysicalMax { get; set; } = 0.0;
        /// <summary>#2282 — turn the terrain upside down: wells become hills.</summary>
        public bool Relief2DPhysicalInvert { get; set; } = false;

        /// <summary>#518 — local filament detail gain (unsharp high-pass on the
        /// height field). Raises/sharpens the fractal structure RELATIVE to the base
        /// "slab" it sits on, which the global <see cref="Relief2DHeightScale"/>
        /// (a uniform multiplier) cannot. 1.0 = off (byte-identical); higher = the
        /// ridges grow out of the slab. Clamped 0..8.</summary>
        public double Relief2DDetailGain { get; set; } = 1.0;

        /// <summary>#518 — blur radius (field cells) for the detail-gain base. 0 =
        /// auto (~1.5% of the field short axis). Larger = a coarser "slab" base, so
        /// broader features count as detail. Clamped 0..256.</summary>
        public int Relief2DDetailRadius { get; set; } = 0;

        /// <summary>#518 — height gamma: exponent on the normalised height field
        /// (h' = hmax·(h/hmax)^gamma). &gt; 1 expands the top-end (filament) contrast
        /// against the base; &lt; 1 flattens it. 1.0 = off (byte-identical). Clamped
        /// 0.05..8.</summary>
        public double Relief2DHeightGamma { get; set; } = 1.0;

        /// <summary>#1026 — how the raymarch normalises relief height:
        /// <see cref="ReliefHeightMode.Peak"/> (default, byte-identical) re-measures
        /// the tallest cell and the baseline every frame; Robust uses a high
        /// percentile; Fixed uses <see cref="Relief2DHeightRef"/> /
        /// <see cref="Relief2DHeightBaseline"/> so height stays put across views.</summary>
        public ReliefHeightMode Relief2DHeightMode { get; set; } = ReliefHeightMode.Peak;

        /// <summary>#1026 — Fixed mode: the height (above the baseline, in tone-curve
        /// units) that renders at the full relief height. 0 = measure it per frame
        /// (the Peak value). Set by "Lock current height".</summary>
        public double Relief2DHeightRef { get; set; } = 0.0;

        /// <summary>#1026 — Fixed mode: the height (tone-curve units) subtracted as
        /// the ground level. Negative = measure it per frame (the automatic
        /// baseline). Set by "Lock current height".</summary>
        public double Relief2DHeightBaseline { get; set; } = -1.0;

        /// <summary>#1027 — where the raymarch measures its hit tolerance from.
        /// <see cref="ReliefDetailAnchor.Camera"/> (default, byte-identical) grows it
        /// with distance; <see cref="ReliefDetailAnchor.Uniform"/> holds it at the
        /// nearest terrain's tolerance so far filaments resolve like near ones.</summary>
        public ReliefDetailAnchor Relief2DDetailAnchor { get; set; } = ReliefDetailAnchor.Camera;

        /// <summary>#1027 follow-up — trace the relief's real surface. Off (default)
        /// keeps the established Relief 3D look: on most windows the raymarch
        /// settles on the top of the terrain box, so the fractal reads as a shaded
        /// plate, byte-identical to before #1027. On = the #1027 surface hit test,
        /// empty-space skip and field downsample, so the terrain has its true
        /// height — which for an iteration-count field is still spiky (terrain
        /// shaping is follow-up work).</summary>
        public bool Relief2DTrueHeight { get; set; } = false;

        /// <summary>#1035 — Real height only: smooth the height field over this
        /// fraction of the view's short axis (0 = off, clamped 0..0.05), so the thin
        /// needle walls an iteration-count field forms around the set read as
        /// cliffs and mounds. View-relative, so it looks the same at any window
        /// size. Colour stays sharp (it comes from the albedo). Ignored by the
        /// default plate look.</summary>
        public double Relief2DTerrainSmoothing { get; set; } = 0.02;

        /// <summary>#1028 — Real height only: shape the terrain on one fixed grid
        /// (short axis <see cref="Relief2DFieldFloor"/>) whatever the window size, so
        /// a small and a large window show the same heights and only the sharpness
        /// differs. A field finer than the grid is area-downsampled to it; a window
        /// smaller than the grid gets an anti-alias blur of about one pixel, which the
        /// terrain smoothing normally already covers. Off = the #1035 behaviour (the
        /// field is shaped at the output size). Ignored by the default plate look.
        /// Default true.</summary>
        public bool Relief2DCanonicalField { get; set; } = true;

        /// <summary>Bicubic (Catmull-Rom) height sampling instead of bilinear —
        /// smoother terrain on deep zoom, at extra sample cost. Default false.</summary>
        public bool Relief2DBicubicHeight { get; set; } = false;
        /// <summary>Render a base ground plane at y=0 around the terrain so the
        /// silhouette sits on the ground and cast shadows land on it (instead of
        /// a floating slab against sky). Default true.</summary>
        public bool Relief2DGroundPlane { get; set; } = true;
        /// <summary>Auto-fill sensible AO / soft-shadow / specular / ambient
        /// defaults for the raymarch when the corresponding Lighting FX knobs are
        /// still at zero, so Oblique 3D looks good out of the box. Explicit
        /// non-zero user values always win. Default true.</summary>
        public bool Relief2DAutoShade { get; set; } = true;

        /// <summary>VLAO audit #296 — when auto-shade is on, keep explicit user
        /// zeros on the AO / shadow *enable* knobs (AoSamples, ShadowSteps)
        /// instead of refilling them. Lets a user disable AO or shadows while
        /// still letting auto-shade supply the harmless look defaults (ambient,
        /// specular, soft-k). Default false = legacy behaviour (fill every
        /// zero). Full unset-vs-explicit-zero disambiguation would need a
        /// sentinel across the DTO/UI; this covers the common footgun.</summary>
        public bool Relief2DAutoShadeKeepExplicitZeros { get; set; } = false;

        // #135 — isolate filaments as a standalone 3D object. When on, dropped
        // cells produce no surface (rays pass through) and ray-miss pixels are
        // written transparent (alpha 0) so the kept fractal floats alone and
        // exports as a cutout. Two cull selectors (combinable): local detail and
        // colour-drop. Best paired with ShowSkyBackdrop off + ground plane off.
        /// <summary>Edge fade for the oblique raymarch: ramp the height field to
        /// the base plane over this fraction of each image edge, so fractal
        /// structure that runs off the frame tapers out instead of extruding into
        /// streaky "arms" at the border. 0 = off. Default 0.04.</summary>
        public double Relief2DEdgeFade { get; set; } = 0.04;

        /// <summary>#143 — compute the relief HEIGHT FIELD at a resolution floor
        /// (see <see cref="Relief2DFieldFloor"/>) independent of the display size,
        /// instead of reusing the display-resolution smooth-count buffer. At small
        /// windows the display-res field undersamples the fractal boundary and each
        /// filament collapses into an isolated tall needle ("hedgehog"); a floor-res
        /// field makes every window match the maximized look. Only affects the
        /// oblique raymarch (Relief2DRaymarch) on escape-time 2D types; no effect
        /// when the window is already at or above the floor. Default true.</summary>
        public bool Relief2DHiResField { get; set; } = true;
        /// <summary>#143 — short-axis pixel floor for the hi-res relief field
        /// (see <see cref="Relief2DHiResField"/>). The field is computed at this
        /// many pixels on its shorter side (aspect preserved) whenever the display
        /// is smaller, so relief quality is decoupled from window size. Higher =
        /// smoother terrain at small windows but more escape-time compute on the
        /// base frame. Clamped to [480, 2160]. Default 1080.</summary>
        public int Relief2DFieldFloor { get; set; } = 1080;

        /// <summary>#520 (part 3) — settle-based full detail. When on, the live
        /// oblique raymarch renders normally during pan/zoom, then a short moment
        /// after the view stops moving it re-renders the relief at a higher internal
        /// supersample (more rays → tighter far cone → distant filaments resolve like
        /// the poster) and presents that. The next interaction drops back to the fast
        /// render. Opt-in (default false) → no change to the live loop; the settle
        /// re-render costs extra time only while the view is idle.</summary>
        public bool Relief2DSettleDetail { get; set; } = false;

        /// <summary>#520 — far-detail resolving power for the oblique raymarch. The
        /// sphere-trace's cone tolerance grows with distance as
        /// <c>eps0 + pixelAngle·t</c>; at low output resolution the far cone fattens
        /// so thin distant filaments merge into the floor. This factor multiplies
        /// <c>pixelAngle</c> (tighter far cone) and raises the step budget so those
        /// far filaments resolve as tall as the near ones — the poster look, live.
        /// 1.0 = off (byte-identical); lower = more far detail at more march cost.
        /// Clamped [0.15, 1.0].</summary>
        public double Relief2DFarDetail { get; set; } = 1.0;

        /// <summary>#162 (Slice 3d) — dispatch the oblique relief raymarch on the
        /// GPU (Rendering.D3D / Rendering.Vulkan compute kernel) instead of the CPU
        /// sphere trace, when the host has a relief kernel attached. Default ON as
        /// of Slice 4 (#158) completion: the GPU kernel now reproduces the CPU
        /// render's full ShadingPipeline FX stack (PBR spec, soft shadow, AO, IBL +
        /// HDRI env, triplanar, fog + volumetric, reflections, FBM cloud-noise) at
        /// CPU-twin parity, verified by the D3D/WARP + Vulkan/GT710 device gates.
        /// Only affects the raymarch path (<see cref="Relief2DRaymarch"/>) on
        /// escape-time 2D types; with no kernel attached (software backend, non-relief
        /// session, poster/wallpaper export) the CPU path runs regardless. The CPU
        /// render stays the fidelity fallback and the parity oracle. Toggle at
        /// runtime with Ctrl+Shift+G.</summary>
        public bool Relief2DGpuRaymarch { get; set; } = true;

        /// <summary>Roadmap S6 (#389/#408) — opt-in froxel (frustum-voxel) volumetrics
        /// on the relief raymarch. When on (and fog is active), the beauty renders
        /// fog-free and a camera-frustum froxel volume is populated + integrated once,
        /// then composited over the frame by per-pixel depth — one depth-indexed read
        /// per pixel instead of the per-pixel background in-scatter march. Forces the
        /// CPU trace (the composite is a CPU post-pass). Default OFF → byte-identical.</summary>
        public bool Relief2DFroxelVolumetrics { get; set; } = false;

        /// <summary>Roadmap S6 (#389/#408) — opt-in temporal reprojection for the froxel
        /// volume. When on (with froxel volumetrics), each frame's per-cell scatter +
        /// extinction is exponentially blended with the previous frame's before
        /// integration (feedback = <see cref="Relief2DFroxelTemporalFeedback"/>), so
        /// animated fog (drifting FBM noise, pulsing density, moving lights) reads as a
        /// stable volume instead of flickering. History is invalidated when the camera
        /// grid changes (near/far), so a large camera move re-seeds cleanly. The CPU
        /// froxel post-pass and BOTH GPU froxel kernels (D3D + Vulkan) carry their own
        /// per-cell history, so temporal runs on-device now (#562/#563) — it no longer
        /// forces the CPU path. Default OFF → byte-identical.</summary>
        public bool Relief2DFroxelTemporal { get; set; } = false;

        /// <summary>Roadmap S6 (#389/#408) — froxel temporal feedback weight in [0,1):
        /// the fraction of the PREVIOUS frame kept each frame (history·feedback +
        /// current·(1-feedback)). Higher = smoother but slower to react; 0 = no history
        /// (single-frame). Default 0.9. Ignored unless <see cref="Relief2DFroxelTemporal"/>.</summary>
        public double Relief2DFroxelTemporalFeedback { get; set; } = 0.9;

        /// <summary>Roadmap S6 (#389/#408) — sub-cell froxel temporal reprojection.
        /// The base temporal blend reuses the previous frame's SAME cell, which is only
        /// correct for a static camera (it ghosts / smears under continuous camera
        /// motion, and a near/far change re-seeds the whole volume). When this is on,
        /// each current cell's WORLD position is transformed into the previous frame's
        /// froxel coordinates and the history is trilinearly resampled there, so animated
        /// fog stays anchored in the world as the camera pans / orbits / dollies. Off
        /// (default) keeps the same-cell blend → byte-identical. Ignored unless
        /// <see cref="Relief2DFroxelTemporal"/> is also on.</summary>
        public bool Relief2DFroxelReproject { get; set; } = false;

        /// <summary>Roadmap S6 (#389/#408) — froxel volume resolution (see
        /// <see cref="FroxelQuality"/>). Scales the froxel grid dims for both the
        /// CPU post-pass and the GPU froxel kernel. Default <see cref="FroxelQuality.Balanced"/>
        /// (24×24×48) → byte-identical to pre-quality-knob renders. Ignored unless
        /// <see cref="Relief2DFroxelVolumetrics"/>.</summary>
        public FroxelQuality Relief2DFroxelQuality { get; set; } = FroxelQuality.Balanced;

        /// <summary>Roadmap S1 (#389/#398) — relight in post from the captured lighting
        /// passes. When on, the relief beauty is REBUILT by recombining the per-pixel
        /// diffuse / specular / AO the raymarch already resolves (the ShadeComponents
        /// AOV) with the surface albedo under the gains + tints below — the compositor
        /// payoff without a re-trace of the geometry. It recombines the DIRECT lighting
        /// layers only (SSS / reflections are out of scope); fog still composites over
        /// the relit surface. Forces the CPU trace (the components AOV is CPU-captured).
        /// Off (default) → the full shaded beauty, byte-identical.</summary>
        public bool Relief2DRelight { get; set; } = false;

        /// <summary>S1 (#398) relight — diffuse contribution gain. Default 1.</summary>
        public double Relief2DRelightDiffuseGain { get; set; } = 1.0;
        /// <summary>S1 (#398) relight — specular contribution gain. Default 1.</summary>
        public double Relief2DRelightSpecularGain { get; set; } = 1.0;
        /// <summary>S1 (#398) relight — ambient-occlusion strength on the diffuse +
        /// ambient term. Default 1.</summary>
        public double Relief2DRelightAoStrength { get; set; } = 1.0;
        /// <summary>S1 (#398) relight — flat ambient added to the diffuse term. Default 0.</summary>
        public double Relief2DRelightAmbient { get; set; } = 0.0;
        /// <summary>S1 (#398) relight — diffuse tint (0xAARRGGBB, white = none).</summary>
        public uint Relief2DRelightDiffuseTint { get; set; } = 0xFFFFFFFFu;
        /// <summary>S1 (#398) relight — specular tint (0xAARRGGBB, white = none).</summary>
        public uint Relief2DRelightSpecularTint { get; set; } = 0xFFFFFFFFu;

        /// <summary>Slice 4f (#170) — empty-space-skip acceleration. Builds a
        /// coarse max-height grid over the compressed field and lets the sphere
        /// trace leap the empty air above flat interior (where the slope-limited
        /// point DE crawls) straight down to the block-max plane. Purely a step-
        /// count optimisation on the SAME surface — a conservative skip that never
        /// overshoots the first hit. Default OFF (the byte-identical reference
        /// march). #1027 — always on under <see cref="Relief2DTrueHeight"/>, whose
        /// world-space hit test needs it to reach fine terrain within the step
        /// budget; the CPU trace now consumes the same grid as the twin and both GPU
        /// kernels. Only affects the raymarch path.</summary>
        public bool Relief2DEmptySkip { get; set; } = false;

        /// <summary>Master toggle: isolate the kept fractal as a standalone 3D
        /// object over a transparent background. Default false.</summary>
        public bool Relief2DIsolate { get; set; } = false;
        /// <summary>Drop cells whose local surface detail (normalised height
        /// gradient) is below <see cref="Relief2DDetailThreshold"/> — removes the
        /// flat background + smooth plateau, keeping fine filaments. Default true.</summary>
        public bool Relief2DIsolateByDetail { get; set; } = true;
        /// <summary>Detail cull DROP FRACTION, [0,1]: cull the flattest share of
        /// cells by local gradient (a quantile, robust to boundary spikes).
        /// Higher = drop more, keeping only the sharpest filaments. Default 0.6.</summary>
        public double Relief2DDetailThreshold { get; set; } = 0.6;
        /// <summary>Drop cells whose themed colour matches one of
        /// <see cref="Relief2DDropColorsCsv"/> within
        /// <see cref="Relief2DColorTolerance"/>. Default false.</summary>
        public bool Relief2DIsolateByColor { get; set; } = false;
        /// <summary>Comma-separated ARGB/RGB hex colours to drop (e.g.
        /// "FF102030, 405060"). Empty = none.</summary>
        public string Relief2DDropColorsCsv { get; set; } = "";
        /// <summary>Colour-match tolerance for the colour-drop cull, [0,1]
        /// (fraction of the max RGB distance). Default 0.12.</summary>
        public double Relief2DColorTolerance { get; set; } = 0.12;

        // #138 mesh export knobs — control the exported heightfield mesh
        // (HeightfieldMeshExporter) independently of the on-screen raymarch.
        /// <summary>Mesh relief height in world units (the exported emboss depth).
        /// The raymarch uses ~0.35; the mesh defaults gentler (0.15) because a
        /// full-height relief of a fractal boundary is a forest of spikes when
        /// seen from the side in Blender. Higher = more dramatic + spikier.
        /// Default 0.15.</summary>
        public double Relief2DMeshHeight { get; set; } = 0.15;
        /// <summary>Mesh smoothing [0,1]: 0 = raw (max detail, spiky), 1 = heavy
        /// (despike median + grayscale close + blur). Trades fractal detail for a
        /// clean continuous surface. Default 0.5.</summary>
        public double Relief2DMeshSmoothing { get; set; } = 0.5;
        /// <summary>Mesh detail = grid resolution (cells on the longer axis).
        /// Higher = finer fractal detail AND a bigger file. Default 512.</summary>
        public int Relief2DMeshGrid { get; set; } = 512;
        /// <summary>Mesh file-size budget in megabytes. When &gt; 0, the effective
        /// grid is clamped down so the estimated output stays under this size
        /// (caps <see cref="Relief2DMeshGrid"/>). 0 = unlimited. Default 0.</summary>
        public double Relief2DMeshMaxMB { get; set; } = 0.0;
        /// <summary>Contoured underside [0,1]: mirror this fraction of the
        /// (smoothed) top relief onto the exported mesh's base, so the back
        /// carries the fractal contour instead of being dead flat. Reuses the
        /// same smoothed height field, so no spikes are reintroduced. 0 = flat
        /// back, 1 = the back bulges as deep as the top rises. Default 0.6.</summary>
        public double Relief2DMeshUnderside { get; set; } = 0.6;

        // Apollonian gasket (Descartes Circle Theorem recursive packing).
        /// <summary>Maximum recursion depth for the Vieta-jump tree. The
        /// inside-R sub-gaskets sit several levels deeper than the cusp circles
        /// around the (−1, 2, 2, 3) seed, so the default is generous enough to
        /// let those branches finish without the pixel-radius cutoff firing
        /// before the sub-gasket starts. Default 24.</summary>
        public int ApollonianDepth { get; set; } = 24;
        /// <summary>Stop recursing when the next generated circle would draw
        /// at fewer than this many device pixels of radius. Higher = lighter
        /// renders, faster; lower = more detail at the cost of pile-up at
        /// kissing-point cusps. Default 0.75.</summary>
        public double ApollonianMinPixelRadius { get; set; } = 0.75;
        /// <summary>When true, each circle is coloured by its recursion depth
        /// modulo palette size. When false, colour is driven by log(radius)
        /// — a smoother gradient that emphasises scale instead of generation.
        /// Default true.</summary>
        public bool ApollonianColorByDepth { get; set; } = true;
        /// <summary>Dome relief for 3D (normal-mapped) themes. Each gasket circle
        /// is shaded as a lit sphere-imposter; this scales how fast the surface
        /// normal tilts from the disk centre (flat, facing the viewer) to the
        /// rim (grazing). 0 = flat discs (no relief); 1 = full hemisphere.
        /// Ignored by flat 2D themes. Default 1.0.</summary>
        public double ApollonianRelief { get; set; } = 1.0;

        // Diffusion-Limited Aggregation (Witten–Sander 1981).
        /// <summary>Number of random-walk particles launched into the
        /// aggregate. Aggregate cell count = DlaParticles + 1 (initial
        /// seed). Higher = denser tree, longer render. Default 8000 fills
        /// a 512² canvas with a recognisable dendrite in well under a
        /// second.</summary>
        public int DlaParticles { get; set; } = 8000;
        /// <summary>PRNG seed for the Witten–Sander walk. Identical (W, H,
        /// seed, particles) reproduce the same tree. Default 12345.</summary>
        public int DlaSeed { get; set; } = 12345;

        // Random space filling of the plane (Paul Bourke —
        // https://paulbourke.net/fractals/randomtile/). Non-escape-time 2D
        // packing; forks the Apollonian rasterizer + relief machinery.
        /// <summary>Maximum number of shapes to place. Placement stops early if
        /// the power-law radius falls below <see cref="RandomTileMinPixelRadius"/>.
        /// Default 4000 fills a canvas with a recognisable tiling in well under
        /// a second at the default exponent.</summary>
        public int RandomTileCount { get; set; } = 4000;
        /// <summary>Size falloff exponent α. Shape i radius = rMax / (i + k)^(1/α).
        /// Larger α → a few big shapes plus many tiny ones (heavier tail);
        /// smaller α → more uniform sizes. Default 1.6.</summary>
        public double RandomTileSizeExponent { get; set; } = 1.6;
        /// <summary>PRNG seed for the placement draws. Identical (W, H, seed,
        /// count, exponent, gap) reproduce the same tiling. Default 1.</summary>
        public int RandomTileSeed { get; set; } = 1;
        /// <summary>Extra margin between shapes as a fraction of the candidate
        /// radius. 0 = shapes may kiss; higher = looser packing with visible
        /// background between tiles. Default 0.0.</summary>
        public double RandomTileGap { get; set; } = 0.0;
        /// <summary>Stop placing when the next power-law radius would draw at
        /// fewer than this many device pixels. Higher = lighter/faster; lower =
        /// denser fill. Default 0.75.</summary>
        public double RandomTileMinPixelRadius { get; set; } = 0.75;
        /// <summary>When true, each shape is coloured by its placement index
        /// modulo palette size. When false, colour is driven by log(radius) —
        /// a gradient that emphasises scale instead of placement order.
        /// Default true.</summary>
        public bool RandomTileColorByIndex { get; set; } = true;
        /// <summary>Dome relief for 3D (normal-mapped) themes. Each shape is
        /// shaded as a lit sphere-imposter (sphere-cap profile written to the
        /// height field). 0 = flat discs (no relief, fast path); 1 = full
        /// hemisphere. Ignored by flat 2D themes. Default 1.0.</summary>
        public double RandomTileRelief { get; set; } = 1.0;
        /// <summary>Tile shape. Circle (default), Square or Triangle — all
        /// inscribed in the placement circumradius, carrying the same radial-dome
        /// relief. Non-circle shapes get a random per-tile rotation.</summary>
        public RandomTileShape RandomTileShape { get; set; } = RandomTileShape.Circle;

        // Chaotic billiard scatter (#627). A geometric ray reflects specularly
        // off a field of circular mirror disks; the pixel encodes the launch
        // initial condition (impact parameter b along x, incoming angle φ along
        // y) mapped through the standard pan/zoom plane. Non-escape-time — the
        // outcome (escape-gate sector / bounce count / path length) is the pixel.
        /// <summary>Obstacle arrangement — ThreeDisk (classic scatterer),
        /// NDisk (seeded random field of <see cref="BilliardDiskCount"/> disks),
        /// or Ring (disks evenly on a circle). Default ThreeDisk.</summary>
        public BilliardGeometry BilliardGeometry { get; set; } = BilliardGeometry.ThreeDisk;
        /// <summary>Number of mirror disks for the NDisk / Ring arrangements.
        /// Ignored by ThreeDisk (always 3). Clamped to [1, 64]. Default 5.</summary>
        public int BilliardDiskCount { get; set; } = 5;
        /// <summary>Disk radius in world units. The play region spans roughly
        /// [-2, 2]. The default 0.8 with separation 1 puts the ThreeDisk centres
        /// √3 apart, a centre-distance / radius ratio of ≈ 2.17: nearly touching,
        /// the regime where the trapped set and the Wada exit basins are wide
        /// enough to see (#1445; the #627 default 0.4 gave ≈ 4.3, mostly direct
        /// escapes).</summary>
        public double BilliardDiskRadius { get; set; } = 0.8;
        /// <summary>Centre-to-centre spacing for ThreeDisk / Ring, in world
        /// units (radius of the circle the disk centres sit on). Larger =
        /// wider gaps, simpler basins; smaller = tighter gaps, deeper chaos.
        /// Default 1.0.</summary>
        public double BilliardSeparation { get; set; } = 1.0;
        /// <summary>Maximum reflections before a trajectory is declared trapped
        /// (assigned the trapped gate). Higher resolves deeper trapped sets at
        /// linear cost. Clamped to [1, 4096]. Default 256.</summary>
        public int BilliardMaxBounces { get; set; } = 256;
        /// <summary>Number of angular escape-gate sectors the exit direction is
        /// bucketed into (the categorical outcome) in <see cref="BilliardGateMode.Sector"/>
        /// mode. ExitGap mode uses the ring disk count instead. Clamped to [2, 64].
        /// Default 6.</summary>
        public int BilliardGateCount { get; set; } = 6;
        /// <summary>PRNG seed for the NDisk random arrangement. Identical
        /// (geometry, count, radius, seed) reproduce the same field. Default 1.</summary>
        public int BilliardSeed { get; set; } = 1;
        /// <summary>Pixel → launch mapping (#1445): FarField (b, phi) or the
        /// PhaseSpace Birkhoff section off disk 0. Default FarField.</summary>
        public BilliardLaunchMode BilliardLaunchMode { get; set; } = BilliardLaunchMode.FarField;
        /// <summary>Escape classification (#1445): ExitGap colours by which gap
        /// between ring disks the ray leaves through; Sector is the #627 compass
        /// bucketing. Default ExitGap.</summary>
        public BilliardGateMode BilliardGateMode { get; set; } = BilliardGateMode.ExitGap;
        /// <summary>Draw rays that never hit a mirror as a muted background (#1445),
        /// so the scattered rays carry the picture. Default true.</summary>
        public bool BilliardMuteMisses { get; set; } = true;
        /// <summary>#1504 — the <see cref="BilliardGeometry.Custom"/> disk list,
        /// <c>x,y,r;x,y,r;...</c> in world units (invariant culture). Empty = no
        /// custom layout yet (Custom then falls back to ThreeDisk). Kept when the
        /// geometry is switched away, so switching back restores the layout.</summary>
        public string BilliardCustomDisks { get; set; } = string.Empty;
        /// <summary>#1548 — the <see cref="FractalType.MathPlane"/> scene in its text
        /// form (<see cref="MathPlaneScene"/>; one line, statements separated by ';').
        /// Default: the basis vectors i and j.</summary>
        public string MathPlaneScene { get; set; } = FracturingFog.Models.MathPlaneScene.DefaultText;
        /// <summary>#1552 — the Math Plane map (None = the plain plane).</summary>
        public MathPlaneMapMode MathPlaneMapMode { get; set; } = MathPlaneMapMode.None;
        /// <summary>#1552 — the map's matrix [[M11, M12], [M21, M22]] (columns are the
        /// images of i-hat and j-hat). Default: the shear [[1, 1], [0, 1]].</summary>
        public double MathPlaneM11 { get; set; } = 1.0;
        public double MathPlaneM12 { get; set; } = 1.0;
        public double MathPlaneM21 { get; set; } = 0.0;
        public double MathPlaneM22 { get; set; } = 1.0;
        /// <summary>#1552 — map progress: 0 = identity, 1 = the full map. Animatable.</summary>
        public double MathPlaneT { get; set; } = 1.0;
        /// <summary>#1552 — how <see cref="MathPlaneT"/> interpolates the map.</summary>
        public MathPlaneInterpolation MathPlaneInterpolation { get; set; } = MathPlaneInterpolation.Linear;
        /// <summary>#1553 — the c a complex map reads (<c>z^2 + c</c>): real and imaginary
        /// parts. Separate numbers so keyframes can move c. Default -0.5 + 0.5i.</summary>
        public double MathPlaneCRe { get; set; } = -0.5;
        public double MathPlaneCIm { get; set; } = 0.5;
        /// <summary>#1554 — the escape-time family drawn under the scene (None = the plain background).</summary>
        public MathPlaneBackdrop MathPlaneBackdrop { get; set; } = MathPlaneBackdrop.None;
        /// <summary>#1695 — the moment of the scene's script drawn, in seconds (0 = the scene
        /// as written; past the script's end holds its final state). Ignored without steps.</summary>
        public double MathPlaneScriptTime { get; set; }

        // ── #2077 — scene camera pose (shared by every 3D camera type) ─────────
        // The per-type orbit triple (<Type>CameraDistance / Theta / Phi) places the
        // camera around a look-at target; these extend it to a full pose. All default
        // to "off" (target at the origin, no roll, the type's own field of view, no
        // distance-aware detail), so a view that never sets them renders exactly as
        // before. Math Plane 3D keeps its own target (MathPlane3DTarget*); Relief 3D
        // does not read these yet (#2077 slice 2).

        /// <summary>#2077 — the point the 3D camera orbits and looks at, in world
        /// units (0, 0, 0 = the origin, the pre-#2077 camera).</summary>
        public double CameraTargetX { get; set; }
        public double CameraTargetY { get; set; }
        public double CameraTargetZ { get; set; }
        /// <summary>#2077 — camera roll about the view direction, radians (0 = none).</summary>
        public double CameraRoll { get; set; }
        /// <summary>#2077 — vertical field of view in degrees; 0 = the type's own
        /// (60° for the raymarchers, 45° for Math Plane 3D / Cosmic Web,
        /// <see cref="UserBulbFovDegrees"/> for User Bulb).</summary>
        public double CameraFovDegrees { get; set; }
        /// <summary>#2077 — distance-aware detail: when on, the hit epsilon (and the
        /// normal / AO / shadow steps built from it) shrinks with the camera's
        /// distance from the surface (the distance estimate at the camera) below
        /// <see cref="CameraDetailDistance"/>, the near plane of Math Plane 3D / Cosmic
        /// Web shrinks with the camera distance, and the camera may come closer than
        /// the type's safety floor, so close-ups stay sharp. Off by default
        /// (byte-identical); dive and fly-through shots turn it on.</summary>
        public bool CameraAdaptiveDetail { get; set; }
        /// <summary>#2077 — the camera-to-surface distance at and above which the
        /// detail is the type's normal epsilon (adaptive detail only).</summary>
        public double CameraDetailDistance { get; set; } = 1.0;

        /// <summary>#1713 — the <see cref="FractalType.MathPlane3D"/> scene (MathPlane3DScene text format).</summary>
        public string MathPlane3DScene { get; set; } = FracturingFog.Models.MathPlane3DScene.DefaultText;
        /// <summary>#1713 — the orbit camera: distance from the target (divided by the view's Zoom),
        /// azimuth theta about +z and polar angle phi from +z (z up), in radians.</summary>
        public double MathPlane3DCameraDistance { get; set; } = 9.0;
        public double MathPlane3DCameraTheta { get; set; } = 0.9;
        public double MathPlane3DCameraPhi { get; set; } = 1.1;
        /// <summary>#1713 — the point the camera orbits and looks at.</summary>
        public double MathPlane3DTargetX { get; set; }
        public double MathPlane3DTargetY { get; set; }
        public double MathPlane3DTargetZ { get; set; }
        /// <summary>#1715 — the 3×3 map is drawn (off = the plain space).</summary>
        public bool MathPlane3DMapOn { get; set; }
        /// <summary>#1715 — the map's matrix, row r column c (columns are the images of i, j and k).
        /// Default: the shear with i ↦ i, j ↦ i + j, k ↦ k.</summary>
        public double MathPlane3DM11 { get; set; } = 1.0;
        public double MathPlane3DM12 { get; set; } = 1.0;
        public double MathPlane3DM13 { get; set; }
        public double MathPlane3DM21 { get; set; }
        public double MathPlane3DM22 { get; set; } = 1.0;
        public double MathPlane3DM23 { get; set; }
        public double MathPlane3DM31 { get; set; }
        public double MathPlane3DM32 { get; set; }
        public double MathPlane3DM33 { get; set; } = 1.0;
        /// <summary>#1715 — map progress: 0 = identity, 1 = the full map. Animatable.</summary>
        public double MathPlane3DT { get; set; } = 1.0;
        /// <summary>#1715 — how <see cref="MathPlane3DT"/> interpolates the map (polar: Higham + slerp).</summary>
        public MathPlaneInterpolation MathPlane3DInterpolation { get; set; } = MathPlaneInterpolation.Linear;
        /// <summary>#2217 — the Math Plane 3D scene script's clock (seconds); the scene is drawn as
        /// it stands at this time (MathPlane3DScript.Evaluate). Animatable.</summary>
        public double MathPlane3DScriptTime { get; set; }

        // ── Black hole shadows (#1923, epic #1922) — Majumdar-Papapetrou null geodesics ──
        /// <summary>Hole layout (see <see cref="FracturingFog.BlackHoleLayout"/>). Default Binary.</summary>
        public BlackHoleLayout BlackHoleLayout { get; set; } = BlackHoleLayout.Binary;
        /// <summary>Mass of hole 1 (Binary) / every hole (Single, Triangle, Square), geometric units. Default 1.</summary>
        public double BlackHoleMass1 { get; set; } = 1.0;
        /// <summary>Mass of hole 2 (Binary). Default 1.</summary>
        public double BlackHoleMass2 { get; set; } = 1.0;
        /// <summary>Coordinate separation a (Binary) / polygon side (Triangle, Square). Default 2 (Shipley &amp; Dolan's default).</summary>
        public double BlackHoleSeparation { get; set; } = 2.0;
        /// <summary>Custom holes "x,y,z,m;..." (up to four), used by the Custom layout, and by the UserLens
        /// layout (#1995) as its capture spheres.</summary>
        public string BlackHoleCustom { get; set; } = string.Empty;
        /// <summary>#1995 — the UserLens layout's field U(x, y, z) (equation language). Default: the default
        /// binary's U, 1 + 1/|x - (0,0,1)| + 1/|x - (0,0,-1)|.</summary>
        public string BlackHoleLensSource { get; set; } = BlackHoleLensDefaultSource;
        /// <summary>#1995 — the default lens: the default binary written as U.</summary>
        public const string BlackHoleLensDefaultSource = "1 + 1/sqrt(x^2 + y^2 + (z - 1)^2) + 1/sqrt(x^2 + y^2 + (z + 1)^2)";
        /// <summary>#1995 — UserLens capture threshold: a ray is captured where U exceeds it (0 = off, capture only
        /// by the listed holes). Default 0.</summary>
        public double BlackHoleLensCapture { get; set; }
        /// <summary>Distance of the launch plane (distant camera) from the origin. Default 50 (Shipley &amp; Dolan's r_max).
        /// Raised to at least 10 and 4x the hole extent.</summary>
        public double BlackHoleCameraDistance { get; set; } = 50.0;
        /// <summary>Camera inclination in degrees from the -z axis (90 = side-on to a z-axis binary). Default 90.</summary>
        public double BlackHoleInclination { get; set; } = 90.0;
        /// <summary>Camera azimuth about z in degrees. Default 0.</summary>
        public double BlackHoleAzimuth { get; set; } = 0.0;
        /// <summary>A ray is captured inside CaptureFraction x the hole's mass (isotropic coordinate radius).
        /// Default 0.25 (#1970; was 0.02): still well inside the single-hole photon sphere (r = m), and no
        /// fate changed at the default view, while captured rays stop sooner.</summary>
        public double BlackHoleCaptureFraction { get; set; } = 0.25;
        /// <summary>Integrator relative tolerance per step at the default zoom; tightened in proportion as
        /// the view zooms in (#1970). Default 1e-7 (was 1e-9: 2.4x slower with no fate changed).</summary>
        public double BlackHoleTolerance { get; set; } = 1e-7;
        /// <summary>Accepted-step cap; past it a ray is undecided. Default 20 000.</summary>
        public int BlackHoleMaxSteps { get; set; } = 20_000;
        /// <summary>#1924 — colouring channel (see <see cref="FracturingFog.BlackHoleChannel"/>). Default Fate.</summary>
        public BlackHoleChannel BlackHoleChannel { get; set; } = BlackHoleChannel.Fate;
        /// <summary>#1924 — keep each fate's colour and use the channel as brightness stripes. Default false.</summary>
        public bool BlackHoleShadeFates { get; set; }
        /// <summary>#1924 — palette density of the channel (1 = 24 palette units per unit of the channel). Default 1.</summary>
        public double BlackHoleChannelScale { get; set; } = 1.0;
        /// <summary>#1925 — camera projection (see <see cref="FracturingFog.BlackHoleProjection"/>). Default Parallel.</summary>
        public BlackHoleProjection BlackHoleProjection { get; set; } = BlackHoleProjection.Parallel;
        /// <summary>#1925 — background for escaped rays (see <see cref="FracturingFog.BlackHoleSky"/>). Default Off.</summary>
        public BlackHoleSky BlackHoleSky { get; set; } = BlackHoleSky.Off;
        /// <summary>#1925 — procedural sky divisions per half turn (checker / grid cells; stars 16x finer). Default 12.</summary>
        public int BlackHoleSkyDivisions { get; set; } = 12;
        /// <summary>#1925 — star-field seed. Default 1.</summary>
        public int BlackHoleSkySeed { get; set; } = 1;
        /// <summary>#1925 — sky rotation about the vertical (y) axis, degrees. Default 0.</summary>
        public double BlackHoleSkyRotation { get; set; } = 0.0;
        /// <summary>#1970 — solid blocks (Fate colouring): a 16 px block whose outer ring is all one
        /// hole's shadow is filled without tracing its inside. Faster in shadow-heavy views; can miss
        /// an island of another fate wholly inside a block. Default false.</summary>
        public bool BlackHoleSolidBlocks { get; set; }
        /// <summary>#1926 — GPU trace arithmetic (see <see cref="FracturingFog.BlackHoleGpuPrecision"/>). Default Double.</summary>
        public BlackHoleGpuPrecision BlackHoleGpuPrecision { get; set; } = BlackHoleGpuPrecision.Double;
        /// <summary>#1927 — past double precision (about x10^10), retrace the fate edges in double-double
        /// (Fate colouring). Exact edges, slower deep frames. Default true.</summary>
        public bool BlackHoleDdEdges { get; set; } = true;

        // ── Hénon-Heiles exit basins (#1942) ─────────────────────────────
        /// <summary>#1942 — energy E of every launch. Above the escape energy 1/6 the three
        /// channels open; just above it transients are long, at large E the boundaries thin.
        /// Default 0.25.</summary>
        public double HenonHeilesEnergy { get; set; } = 0.25;
        /// <summary>#1942 — launch space (see <see cref="FracturingFog.HenonHeilesView"/>). Default Plane.</summary>
        public HenonHeilesView HenonHeilesView { get; set; } = HenonHeilesView.Plane;
        /// <summary>#1942 — launch direction in the Plane view (see <see cref="FracturingFog.HenonHeilesLaunch"/>). Default Tangential.</summary>
        public HenonHeilesLaunch HenonHeilesLaunch { get; set; } = HenonHeilesLaunch.Tangential;
        /// <summary>#1942 — FixedAngle launch direction, degrees from +x. Default 0.</summary>
        public double HenonHeilesLaunchAngle { get; set; } = 0.0;
        /// <summary>#1942 — colouring channel (see <see cref="FracturingFog.HenonHeilesChannel"/>). Default Exit.</summary>
        public HenonHeilesChannel HenonHeilesChannel { get; set; } = HenonHeilesChannel.Exit;
        /// <summary>#1942 — palette units per unit of the channel value (non-Exit channels). Default 1.</summary>
        public double HenonHeilesChannelScale { get; set; } = 1.0;
        /// <summary>#1942 — time limit; a particle still inside then is undecided. Default 200.</summary>
        public double HenonHeilesMaxTime { get; set; } = 200.0;
        /// <summary>#1942 — integrator relative tolerance per step. Default 1e-8.</summary>
        public double HenonHeilesTolerance { get; set; } = 1e-8;
        /// <summary>#2049 — GPU trace precision of final frames (when the GPU is allowed: OdeGpuRoute.Gate, #2197). Default Double.</summary>
        public BlackHoleGpuPrecision HenonHeilesGpuPrecision { get; set; } = BlackHoleGpuPrecision.Double;
        /// <summary>#2049 — shade each exit colour by escape time (Exit channel, no billiard theme). Default true.</summary>
        public bool HenonHeilesShadeExits { get; set; } = true;
        /// <summary>#2049 — solid blocks: fill uniform 16 x 16 tiles from their traced ring (only with flat exit colours). Default off.</summary>
        public bool HenonHeilesSolidBlocks { get; set; }

        // ── Restricted three-body basins (#1943) ─────────────────────────
        /// <summary>#1943 — Fates or Lagrange basins (see <see cref="FracturingFog.ThreeBodyView"/>). Default Fates.</summary>
        public ThreeBodyView ThreeBodyView { get; set; } = ThreeBodyView.Fates;
        /// <summary>#1943 — mass ratio μ of the smaller primary (0 &lt; μ ≤ 1/2). 1/2 is the Copenhagen problem. Default 0.5.</summary>
        public double ThreeBodyMassRatio { get; set; } = 0.5;
        /// <summary>#1943 — Jacobi constant C = 2Ω − v² of every launch (Fates view). Lower C = more energy. Default 3.</summary>
        public double ThreeBodyJacobi { get; set; } = 3.0;
        /// <summary>#1943 — launch direction (see <see cref="FracturingFog.ThreeBodyLaunch"/>). Default Prograde.</summary>
        public ThreeBodyLaunch ThreeBodyLaunch { get; set; } = ThreeBodyLaunch.Prograde;
        /// <summary>#1943 — FixedAngle launch direction, degrees from +x. Default 0.</summary>
        public double ThreeBodyLaunchAngle { get; set; } = 0.0;
        /// <summary>#1943 — a particle this close to a primary has crashed into it. Default 0.01.</summary>
        public double ThreeBodyCrashRadius { get; set; } = 0.01;
        /// <summary>#1943 — a particle this far from the centre of mass has escaped. Default 10.</summary>
        public double ThreeBodyEscapeRadius { get; set; } = 10.0;
        /// <summary>#1943 — time limit; a particle with no fate by then is bounded. Default 100.</summary>
        public double ThreeBodyMaxTime { get; set; } = 100.0;
        /// <summary>#1943 — integrator relative tolerance per step. Default 1e-9.</summary>
        public double ThreeBodyTolerance { get; set; } = 1e-9;
        /// <summary>#1943 — Newton-Raphson iteration cap (Lagrange view). Default 60.</summary>
        public int ThreeBodyNewtonIterations { get; set; } = 60;
        /// <summary>#2049 — GPU trace precision of the Fates view's final frames (when the GPU is allowed: OdeGpuRoute.Gate, #2197). Default Double.</summary>
        public BlackHoleGpuPrecision ThreeBodyGpuPrecision { get; set; } = BlackHoleGpuPrecision.Double;

        // ── Magnetised black hole (#1944) ────────────────────────────────
        /// <summary>#1944 — launch space (see <see cref="FracturingFog.MagnetisedBhView"/>). Default Kick.</summary>
        public MagnetisedBhView MagBhView { get; set; } = MagnetisedBhView.Kick;
        /// <summary>#1944 — interaction strength b = qB r_g / (2m) (units of the horizon radius
        /// r_g = 2M; charge and field enter only as this product). Default 0.3.</summary>
        public double MagBhField { get; set; } = 0.3;
        /// <summary>#1944 — circular-orbit branch ℓ± of the Kick view. Default Plus.</summary>
        public MagnetisedBhBranch MagBhBranch { get; set; } = MagnetisedBhBranch.Plus;
        /// <summary>#1944 — specific energy ℰ of every launch (Meridional view). Default 1.5.</summary>
        public double MagBhEnergy { get; set; } = 1.5;
        /// <summary>#1944 — specific canonical axial angular momentum ℓ (Meridional view). Default 1.</summary>
        public double MagBhAngularMomentum { get; set; } = 1.0;
        /// <summary>#1944 — Meridional launch direction, degrees from +R towards +z. Default 0.</summary>
        public double MagBhLaunchAngle { get; set; } = 0.0;
        /// <summary>#1944 — escaped once |z| passes this (units of r_g). Default 100 (Bautista &amp; Vega used 1000).</summary>
        public double MagBhEscapeHeight { get; set; } = 100.0;
        /// <summary>#1944 — proper-time limit (units of r_g); undecided past it. Default 1000.</summary>
        public double MagBhMaxTime { get; set; } = 1000.0;
        /// <summary>#1944 — integrator relative tolerance per step. Default 1e-9.</summary>
        public double MagBhTolerance { get; set; } = 1e-9;
        /// <summary>#2163 — GPU trace precision of final frames (when the GPU is allowed: OdeGpuRoute.Gate, #2197). Default Double.</summary>
        public BlackHoleGpuPrecision MagBhGpuPrecision { get; set; } = BlackHoleGpuPrecision.Double;

        // ── Spinning compact binaries (#1945) ────────────────────────────
        /// <summary>#1945 — mass ratio m2/m1 (≤ 1). Default 1/3 (Levin 2000's conservative basin figure).</summary>
        public double SpinBinMassRatio { get; set; } = 1.0 / 3.0;
        /// <summary>#1945 — spin of body 1, S1/m1² (0..1). Default 0.6.</summary>
        public double SpinBinChi1 { get; set; } = 0.6;
        /// <summary>#1945 — spin of body 2, S2/m2² (0..1). Default 0.6.</summary>
        public double SpinBinChi2 { get; set; } = 0.6;
        /// <summary>#1945 — azimuth of spin 1 about +z, degrees (the pixel sets the polar angles). Default 0.</summary>
        public double SpinBinPhi1 { get; set; } = 0.0;
        /// <summary>#1945 — azimuth of spin 2 about +z, degrees. Default 0.</summary>
        public double SpinBinPhi2 { get; set; } = 0.0;
        /// <summary>#1945 — initial separation in units of the total mass. Default 5.</summary>
        public double SpinBinSeparation { get; set; } = 5.0;
        /// <summary>#1945 — initial relative speed (perpendicular to the separation). Default 0.45.</summary>
        public double SpinBinVelocity { get; set; } = 0.45;
        /// <summary>#1945 — include 2.5PN radiation reaction (the dissipative term the dispute is about). Default false.</summary>
        public bool SpinBinRadiationReaction { get; set; }
        /// <summary>#1945 — outcome colouring (see <see cref="FracturingFog.SpinningBinaryOutcomeMode"/>). Default Fates.</summary>
        public SpinningBinaryOutcomeMode SpinBinOutcome { get; set; } = SpinningBinaryOutcomeMode.Fates;
        /// <summary>#1945 — merged once the separation falls below this (total-mass units). Default 2.</summary>
        public double SpinBinMergeRadius { get; set; } = 2.0;
        /// <summary>#1945 — separated once the separation passes this. Default 1000 (Levin's r/m &gt; 1000).</summary>
        public double SpinBinSeparateRadius { get; set; } = 1000.0;
        /// <summary>#1945 — orbits after which a binary counts as still orbiting. Default 50 (Levin's).</summary>
        public double SpinBinMaxOrbits { get; set; } = 50.0;
        /// <summary>#1945 — integrator relative tolerance per step. Default 1e-9.</summary>
        public double SpinBinTolerance { get; set; } = 1e-9;
        /// <summary>#2049 — GPU trace precision of final frames (when the GPU is allowed: OdeGpuRoute.Gate, #2197). Default Double.</summary>
        public BlackHoleGpuPrecision SpinBinGpuPrecision { get; set; } = BlackHoleGpuPrecision.Double;

        // ── Mixmaster (Bianchi IX) universe (#1946) ─────────────────────
        /// <summary>#1946 — launch space (see <see cref="FracturingFog.MixmasterView"/>). Default KasnerUV.</summary>
        public MixmasterView MixView { get; set; } = MixmasterView.KasnerUV;
        /// <summary>#1946 — exit once a Kasner epoch has u above this. Default 8 (Cornish &amp; Levin's basins).</summary>
        public double MixUExit { get; set; } = 8.0;
        /// <summary>#1946 — ω = Ω′ of the KasnerUV launch. Default 1/3 (theirs).</summary>
        public double MixOmegaDot { get; set; } = 1.0 / 3.0;
        /// <summary>#1946 — Ω of the Anisotropy launch. Default −1 (theirs).</summary>
        public double MixOmega { get; set; } = -1.0;
        /// <summary>#1946 — (ln a)′ of the Anisotropy launch. Default 10 (theirs).</summary>
        public double MixAlphaDot { get; set; } = 10.0;
        /// <summary>#1946 — (ln b)′ of the Anisotropy launch. Default 10 (theirs).</summary>
        public double MixBetaDot { get; set; } = 10.0;
        /// <summary>#1946 — arc-length limit λ in (ln a, ln b, ln c) space; undecided past it (the epochs lengthen geometrically, so it is large). Default 1e30.</summary>
        public double MixMaxTime { get; set; } = 1e30;
        /// <summary>#1946 — integrator relative tolerance per step. Default 1e-9.</summary>
        public double MixTolerance { get; set; } = 1e-9;

        // ── Black hole + Bach-Weyl ring (#1947) ──────────────────────────
        /// <summary>#1947 — Section or Fates (see <see cref="FracturingFog.BlackHoleRingView"/>). Default Section.</summary>
        public BlackHoleRingView BhRingView { get; set; } = BlackHoleRingView.Section;
        /// <summary>#1947 — ring mass in units of the black hole mass. Default 0.5.</summary>
        public double BhRingMass { get; set; } = 0.5;
        /// <summary>#1947 — ring radius r_ring (Schwarzschild-like, units of M; Weyl b = √(r(r − 2M))). Default 20.</summary>
        public double BhRingRadius { get; set; } = 20.0;
        /// <summary>#1947 — specific energy ℰ of every orbit. Default 0.977 (Semerák &amp; Suková Fig. 10).</summary>
        public double BhRingEnergy { get; set; } = 0.977;
        /// <summary>#1947 — specific angular momentum ℓ (units of M). Default 3.75 (theirs).</summary>
        public double BhRingAngularMomentum { get; set; } = 3.75;
        /// <summary>#1947 — vertical axis = u^r × this. Default 60.</summary>
        public double BhRingVelocityScale { get; set; } = 60.0;
        /// <summary>#1947 — orbits in the Section row. Default 48.</summary>
        public int BhRingOrbits { get; set; } = 48;
        /// <summary>#1947 — proper time each Section orbit is followed (units of M). Default 200000 (Semerák &amp; Suková ran 150000-250000).</summary>
        public double BhRingOrbitTime { get; set; } = 200000.0;
        /// <summary>#1947 — proper-time limit of a Fates launch; bound past it. Default 5000.</summary>
        public double BhRingFateTime { get; set; } = 5000.0;
        /// <summary>#1947 — Section colouring (see <see cref="FracturingFog.BlackHoleRingColour"/>). Default ByOrbit.</summary>
        public BlackHoleRingColour BhRingColour { get; set; } = BlackHoleRingColour.ByOrbit;
        /// <summary>#1947 — integrator relative tolerance per step. Default 1e-11.</summary>
        public double BhRingTolerance { get; set; } = 1e-11;

        // ── Cosmic Web (#2021, epic #2020) ────────────────────────────────
        /// <summary>#2021 — which generator lays the points down. Default SoneiraPeebles.</summary>
        public CosmicWebGenerator CosmicWebGenerator { get; set; } = CosmicWebGenerator.SoneiraPeebles;
        /// <summary>#2021 — random seed of the point set.</summary>
        public int CosmicWebSeed { get; set; } = 1978;
        /// <summary>#2021 — side of the periodic box, h^-1 Mpc. Default 100.</summary>
        public double CosmicWebBoxSize { get; set; } = 100.0;
        /// <summary>#2021 — number of top-level clumps in the box. Default 310: the clump density of Soneira &amp; Peebles,
        /// 3.1e-4 h^3 Mpc^-3 (AJ 83, 845, 1978, Sec. IVc iii), times 100^3.</summary>
        public int CosmicWebClumps { get; set; } = 310;
        /// <summary>#2021 — Dumbbell (their final model) or UniformSphere (their earlier one). Default Dumbbell.</summary>
        public CosmicWebPlacement CosmicWebPlacement { get; set; } = CosmicWebPlacement.Dumbbell;
        /// <summary>#2021 — eta, sub-clumps per clump (UniformSphere; Dumbbell is always 2). Default 2.</summary>
        public int CosmicWebEta { get; set; } = 2;
        /// <summary>#2021 — lambda, size ratio of successive levels after the first (Eq. 19). Default 1.76.</summary>
        public double CosmicWebLambda { get; set; } = 1.76;
        /// <summary>#2021 — size ratio of the first two levels, d1/d2 (Eq. 18). Default 1.10.</summary>
        public double CosmicWebFirstRatio { get; set; } = 1.10;
        /// <summary>#2021 — top-level size, h^-1 Mpc: the dumbbell separation d1 (Eq. 17) or the sphere radius R. Default 11.35.</summary>
        public double CosmicWebTopSize { get; set; } = 11.35;
        /// <summary>#2021 — levels per clump from the paper's Table I, or fixed. Default TableI.</summary>
        public CosmicWebLevelMode CosmicWebLevelMode { get; set; } = CosmicWebLevelMode.TableI;
        /// <summary>#2021 — levels per clump when the level mode is Fixed. Default 9.</summary>
        public int CosmicWebLevels { get; set; } = 9;
        /// <summary>#2021 — most points generated; whole clumps past it are dropped. Default 4,000,000.</summary>
        public int CosmicWebPointCap { get; set; } = 4_000_000;
        /// <summary>#2021 — splat radius in pixels (below 0.75: one pixel). Default 1.</summary>
        public double CosmicWebPointSize { get; set; } = 1.0;
        /// <summary>#2021 — 0..1: how much a point at the back of the box is dimmed. Default 0.5.</summary>
        public double CosmicWebDepthFade { get; set; } = 0.5;
        /// <summary>#2021 — Depth (hue by depth, brightness by density) or Density (theme by density). Default Depth.</summary>
        public CosmicWebColour CosmicWebColour { get; set; } = CosmicWebColour.Depth;
        /// <summary>#2021 — gamma of the Depth colouring's brightness, log density^(1/gamma). Default 2.2.</summary>
        public double CosmicWebGamma { get; set; } = 2.2;
        /// <summary>#2022 — Zel'dovich: particles per side (a power of two, 16..256; N^3 particles). Default 128.</summary>
        public int CosmicWebGrid { get; set; } = 128;
        /// <summary>#2022 — Zel'dovich: spectral index n of the linear power spectrum P(k) ~ k^n. Default -2.</summary>
        public double CosmicWebSpectralIndex { get; set; } = -2.0;
        /// <summary>#2022 — Zel'dovich: Gaussian smoothing length of the field, in grid cells. Default 2.</summary>
        public double CosmicWebSmoothing { get; set; } = 2.0;
        /// <summary>#2022 — Zel'dovich: growth factor D, in units of the rms linear density contrast (shell crossing near 1). Default 1.</summary>
        public double CosmicWebGrowth { get; set; } = 1.0;
        /// <summary>#2023 — measure the fractal dimension function D(r) of the points (status bar). Default off.</summary>
        public bool CosmicWebMeasure { get; set; }
        /// <summary>#2023 — points sampled for the D(r) pair counts (1,000..100,000). Default 20,000.</summary>
        public int CosmicWebMeasureSample { get; set; } = 20_000;
        /// <summary>#2023 — draw the D(r) inset into the frame while measuring. Default on.</summary>
        public bool CosmicWebDimensionOverlay { get; set; } = true;
        /// <summary>#2024 — Splat (points) or Volume (raymarched CIC density grid). Default Splat.</summary>
        public CosmicWebRender CosmicWebRender { get; set; } = CosmicWebRender.Splat;
        /// <summary>#2024 — volume: density grid cells per side (a power of two, 32..256). Default 128.</summary>
        public int CosmicWebVolumeGrid { get; set; } = 128;
        /// <summary>#2024 — volume: Gaussian smoothing of the deposited density, in cells. Default 0.75.</summary>
        public double CosmicWebVolumeSmoothing { get; set; } = 0.75;
        /// <summary>#2024 — volume: extinction per box side at the densest cell. Default 12.</summary>
        public double CosmicWebVolumeOpacity { get; set; } = 12.0;
        /// <summary>#2024 — volume: raymarch steps across the box diagonal (8..4096). Default 384.</summary>
        public int CosmicWebVolumeSteps { get; set; } = 384;
        /// <summary>#2025 — Voronoi: number of nuclei (cells) in the box (2..4096). Default 64.</summary>
        public int CosmicWebVoronoiNuclei { get; set; } = 64;
        /// <summary>#2025 — Voronoi: number of galaxies (1..8,000,000). Default 400,000.</summary>
        public int CosmicWebVoronoiPoints { get; set; } = 400_000;
        /// <summary>#2025 — Voronoi: weight of field galaxies (left where they start). Default 0.1.</summary>
        public double CosmicWebVoronoiField { get; set; } = 0.1;
        /// <summary>#2025 — Voronoi: weight of wall galaxies. Default 0.35.</summary>
        public double CosmicWebVoronoiWalls { get; set; } = 0.35;
        /// <summary>#2025 — Voronoi: weight of filament (edge) galaxies. Default 0.35.</summary>
        public double CosmicWebVoronoiFilaments { get; set; } = 0.35;
        /// <summary>#2025 — Voronoi: weight of cluster (vertex) galaxies. Default 0.2.</summary>
        public double CosmicWebVoronoiClusters { get; set; } = 0.2;
        /// <summary>#2025 — Voronoi: Gaussian width of walls, filaments and clusters, Mpc/h. Default 0.5.</summary>
        public double CosmicWebVoronoiThickness { get; set; } = 0.5;
        /// <summary>#2024 — volume: emission gain (glow without extra opacity). Default 4.</summary>
        public double CosmicWebVolumeBrightness { get; set; } = 4.0;
        /// <summary>#2021 — orbit camera distance from the box centre, in box sides. Default 2.2.</summary>
        public double CosmicWebCameraDistance { get; set; } = 2.2;
        /// <summary>#2021 — orbit camera azimuth (radians). Default 0.6.</summary>
        public double CosmicWebCameraTheta { get; set; } = 0.6;
        /// <summary>#2021 — orbit camera polar angle from +z (radians). Default 1.1.</summary>
        public double CosmicWebCameraPhi { get; set; } = 1.1;

        // ── User Potential (#1994) ────────────────────────────────────────
        /// <summary>#1994 — the potential V(x, y) in the equation language. Default: Hénon–Heiles.</summary>
        public string UserPotentialSource { get; set; } = UserPotentialDefaultSource;
        /// <summary>#1994 — the default potential: Hénon–Heiles (#1942), so the default frame is that family's basins.</summary>
        public const string UserPotentialDefaultSource = "(x^2 + y^2)/2 + x^2*y - y^3/3";
        /// <summary>#1994 — energy E of every launch. Default 0.25.</summary>
        public double UserPotentialEnergy { get; set; } = 0.25;
        /// <summary>#1994 — launch space (see <see cref="FracturingFog.UserPotentialView"/>). Default Plane.</summary>
        public UserPotentialView UserPotentialView { get; set; } = UserPotentialView.Plane;
        /// <summary>#1994 — launch direction in the Plane view. Default Tangential.</summary>
        public HenonHeilesLaunch UserPotentialLaunch { get; set; } = HenonHeilesLaunch.Tangential;
        /// <summary>#1994 — FixedAngle launch direction, degrees from +x. Default 0.</summary>
        public double UserPotentialLaunchAngle { get; set; } = 0.0;
        /// <summary>#1994 — exit radius: past it the particle leaves through a sector. Default 2.</summary>
        public double UserPotentialExitRadius { get; set; } = 2.0;
        /// <summary>#1994 — number of equal exit sectors (1-16). Default 3.</summary>
        public int UserPotentialSectors { get; set; } = 3;
        /// <summary>#1994 — angle of sector 0's centre, degrees from +x. Default 90 (Hénon–Heiles numbering).</summary>
        public double UserPotentialSectorOffset { get; set; } = 90.0;
        /// <summary>#1994 — optional "exit if" expression in x, y, vx, vy, t: a value &gt;= 0 stops the
        /// trace with that gate; negative keeps going. Empty = sectors only.</summary>
        public string UserPotentialExitIf { get; set; } = "";
        /// <summary>#1994 — rotating frame (adds the Coriolis force 2(vy, -vx)). Default off.</summary>
        public bool UserPotentialRotating { get; set; }
        /// <summary>#1994 — time limit: a particle still inside is undecided. Default 200.</summary>
        public double UserPotentialMaxTime { get; set; } = 200.0;
        /// <summary>#1994 — integrator relative tolerance per step. Default 1e-8.</summary>
        public double UserPotentialTolerance { get; set; } = 1e-8;
        /// <summary>#1994 — largest integrator step (time units). Default 0.25.</summary>
        public double UserPotentialMaxStep { get; set; } = 0.25;

        // ── User Hamiltonian (#1997) ──────────────────────────────────────
        /// <summary>#1997 — the default H: Hénon–Heiles, H = (px^2 + py^2)/2 + V(x, y), so the default frame (section x = 0, solve px) is that family's Section view.</summary>
        public const string UserHamDefaultSource = "(px^2 + py^2)/2 + (x^2 + y^2)/2 + x^2*y - y^3/3";
        /// <summary>#1997 — the Hamiltonian H(q, p) in the equation language. Default: Hénon–Heiles.</summary>
        public string UserHamSource { get; set; } = UserHamDefaultSource;
        /// <summary>#1997 — degrees of freedom N (1-4): coordinates x, y, z, w and momenta px, py, pz, pw. Default 2.</summary>
        public int UserHamDimension { get; set; } = 2;
        /// <summary>#1997 — the variable across the view (pixel axis A). Default y.</summary>
        public string UserHamAxisA { get; set; } = "y";
        /// <summary>#1997 — the variable up the view (pixel axis B). Default py.</summary>
        public string UserHamAxisB { get; set; } = "py";
        /// <summary>#1997 — fixed values, name=expression; ... (in order; unset variables are 0). Default x=0.</summary>
        public string UserHamFixed { get; set; } = "x=0";
        /// <summary>#1997 — the variable solved from H = h0 (empty: none). Default px.</summary>
        public string UserHamSolveFor { get; set; } = "px";
        /// <summary>#1997 — which root of H = h0: +1 searches upward from 0, -1 downward. Default +1.</summary>
        public int UserHamSolveSign { get; set; } = 1;
        /// <summary>#1997 — the constraint value h0 of H. Default 0.25.</summary>
        public double UserHamEnergy { get; set; } = 0.25;
        /// <summary>#1997 — exit radius on the coordinates. Default 2.</summary>
        public double UserHamExitRadius { get; set; } = 2.0;
        /// <summary>#1997 — exit sectors on (x, y) (1-16). Default 3.</summary>
        public int UserHamSectors { get; set; } = 3;
        /// <summary>#1997 — centre of sector 0, degrees from +x. Default 90.</summary>
        public double UserHamSectorOffset { get; set; } = 90.0;
        /// <summary>#1997 — optional exit rule in the variables and t: >= 0 stops with that gate. Default empty.</summary>
        public string UserHamExitIf { get; set; } = "";
        /// <summary>#1997 — time limit (undecided after it). Default 200.</summary>
        public double UserHamMaxTime { get; set; } = 200.0;
        /// <summary>#1997 — integrator relative tolerance. Default 1e-8.</summary>
        public double UserHamTolerance { get; set; } = 1e-8;
        /// <summary>#1997 — largest integrator step. Default 0.25.</summary>
        public double UserHamMaxStep { get; set; } = 0.25;
        /// <summary>#1997 — constraint projection every K steps (0 = off). Default 0.</summary>
        public int UserHamProjectEvery { get; set; } = 0;

        // ── User System (#2161, Physics DSL P1) ──────────────────────────
        /// <summary>#2161 — the default system: a driven, damped pendulum (the plan's §3.1 example; the
        /// model is the one Baker &amp; Gollub's textbook is built on; the values are FF's picks, chosen so
        /// the two run-away directions have clean basins), fate = which way it runs away 10 turns. The
        /// param defaults below match its declared params.</summary>
        public const string UserSysDefaultText =
            "// Driven, damped pendulum: which way does it run away?\n" +
            "state theta omega\n" +
            "param gamma = 0.5  [0, 1]\n" +
            "param F     = 1.35 [0, 3]\n" +
            "param w     = 0.67 [0, 3]\n" +
            "let   s = sin(theta)\n" +
            "theta' = omega\n" +
            "omega' = -gamma*omega - s + F*cos(w*t)\n" +
            "energy = omega^2/2 - cos(theta)\n" +
            "launch theta omega\n" +
            "exit if theta > 20*pi     // runs away forwards, 10 turns (fate 0)\n" +
            "exit if theta < -20*pi    // runs away backwards (fate 1)";
        /// <summary>#2235 — how the physics families trace a launch again for the convergence check. Not a setting: it is
        /// never saved, copied or shown, and only the check sets it, on its own copy.</summary>
        [JsonIgnore] public IntegrationCheck IntegrationCheck { get; set; }

        /// <summary>#2161 — the system text (Equations/RealSystem.cs). Default: the driven pendulum.</summary>
        public string UserSysText { get; set; } = UserSysDefaultText;
        /// <summary>#2161 — value of the system's 1st declared param (slot 0). Default 0.5 (gamma).</summary>
        public double UserSysP0 { get; set; } = 0.5;
        /// <summary>#2161 — value of the 2nd declared param (slot 1). Default 1.35 (F).</summary>
        public double UserSysP1 { get; set; } = 1.35;
        /// <summary>#2161 — value of the 3rd declared param (slot 2). Default 0.67 (w).</summary>
        public double UserSysP2 { get; set; } = 0.67;
        /// <summary>#2161 — value of the 4th declared param (slot 3). Default 0.</summary>
        public double UserSysP3 { get; set; }
        /// <summary>#2161 — value of the 5th declared param (slot 4). Default 0.</summary>
        public double UserSysP4 { get; set; }
        /// <summary>#2161 — value of the 6th declared param (slot 5). Default 0.</summary>
        public double UserSysP5 { get; set; }
        /// <summary>#2161 — value of the 7th declared param (slot 6). Default 0.</summary>
        public double UserSysP6 { get; set; }
        /// <summary>#2161 — value of the 8th declared param (slot 7). Default 0.</summary>
        public double UserSysP7 { get; set; }
        /// <summary>#2161 — time limit: past it the launch is classified (classify) or undecided. Default 200.</summary>
        public double UserSysMaxTime { get; set; } = 200.0;
        /// <summary>#2161 — integrator relative tolerance per step. Default 1e-8.</summary>
        public double UserSysTolerance { get; set; } = 1e-8;
        /// <summary>#2161 — largest integrator step (the text's maxstep can only lower it). Default 0.25.</summary>
        public double UserSysMaxStep { get; set; } = 0.25;
        /// <summary>#2161 — first trial step. Default 0.05.</summary>
        public double UserSysInitialStep { get; set; } = 0.05;
        /// <summary>#2161 — accepted-step budget per launch (undecided past it). Default 200000.</summary>
        public int UserSysStepBudget { get; set; } = 200000;
        /// <summary>#2162 — GPU precision when the GPU is allowed (OdeGpuRoute.Gate, #2197): Single traces on the GPU in fp32
        /// (the tolerance is floored at 2e-5, so basin edges can move); Double traces in fp64 on a GPU with
        /// doubles (#2163, the software double library for the functions), while live frames may still use
        /// fp32 (the host's live precision). Default Double.</summary>
        public BlackHoleGpuPrecision UserSysGpuPrecision { get; set; } = BlackHoleGpuPrecision.Double;
        /// <summary>#2167 — a system with three launch variables (<c>launch x y z</c>): the third one's value
        /// in the 2D User System view (the slice through the launch volume). Default 0.</summary>
        public double UserSysLaunchC { get; set; }
        /// <summary>#2257 — the fate colours, comma-separated <c>#RRGGBB</c> in fate order (exit, attractor
        /// and classify rules numbered 0, 1, … in text order); an empty or invalid entry keeps that fate's
        /// default (<see cref="UserSystemFatePalette.Default"/>). Empty (default) = the default palette.
        /// A categorical colour theme still overrides it.</summary>
        public string UserSysFateColors { get; set; } = "";
        /// <summary>#2257 — the colour of launches with no fate yet (undecided at the time or step limit),
        /// <c>#RRGGBB</c>; empty (default) = <see cref="UserSystemFatePalette.NoFate"/> (#2A2A2A).</summary>
        public string UserSysNoFateColor { get; set; } = "";
        /// <summary>#2257 — what the colour shows: the fate, time to fate, steps or energy drift. Default Fate.</summary>
        public UserSystemColourBy UserSysColourBy { get; set; } = UserSystemColourBy.Fate;
        /// <summary>#2257 — Fate colouring: how much darker the latest outcomes are (0 = flat fate
        /// colours, 1 = black at the time limit). Default 0.75 (the shading before #2257).</summary>
        public double UserSysShadeByTime { get; set; } = 0.75;
        /// <summary>#2257 — palette units per unit of the Time / Steps / Energy drift channel, times 24.
        /// Default 1 (0.01–100).</summary>
        public double UserSysChannelScale { get; set; } = 1.0;

        // ── Physics families: shared colouring (#2262) ─────────────────────
        /// <summary>#2262 — what the colour shows on the physics families without their own channel setting
        /// (see <see cref="FracturingFog.PhysicsColourBy"/>). Default Fate.</summary>
        public PhysicsColourBy PhysicsColourBy { get; set; } = PhysicsColourBy.Fate;
        /// <summary>#2262 — with a channel other than the fate: keep each fate's colour and show the channel
        /// as brightness stripes. For every physics family with fates, Hénon-Heiles and the user systems
        /// (whose channels are their own settings) included; black holes have
        /// <see cref="BlackHoleShadeFates"/>. Default false.</summary>
        public bool PhysicsShadeFates { get; set; }
        /// <summary>#2262 — palette density of <see cref="PhysicsColourBy"/> (1 = 24 palette units, one stripe,
        /// per unit of the channel; an angle repeats this many times per turn, rounded). It also sets the
        /// bands a Categorical theme's bounce drive gets on a user Hamiltonian. Default 1 (0.01–100).</summary>
        public double PhysicsChannelScale { get; set; } = 1.0;
        /// <summary>#2262 — user systems and user Hamiltonians, Final angle colouring: the state variable read
        /// as an angle in radians, counted from 0 in the order of the text (user Hamiltonian: the positions,
        /// then the momenta), 0–7. Default 0.</summary>
        public int PhysicsAngleState { get; set; }
        /// <summary>#2234 — the Lyapunov colouring of every physics family: which exponent of the spectrum it
        /// shows, 1 (the largest direction followed) to 8, or 0 for the sum of all of them (the mean rate at
        /// which the flow stretches or shrinks a volume). Default 1.</summary>
        public int PhysicsLyapunovIndex { get; set; } = 1;
        /// <summary>#2263 — the Lagrangian descriptor colourings: how far along the orbit to measure, in the
        /// system's own time (a map: iterations), in each direction. Never longer than the family's time
        /// limit. Default 10 (0.01–100000).</summary>
        public double PhysicsLagrangianWindow { get; set; } = 10.0;
        /// <summary>#2263 — what the descriptor adds up. Default the arc length.</summary>
        public LagrangianNorm PhysicsLagrangianNorm { get; set; } = LagrangianNorm.ArcLength;
        /// <summary>#2263 — the p of <see cref="LagrangianNorm.PNorm"/>. Default 0.5 (0.05–1).</summary>
        public double PhysicsLagrangianPower { get; set; } = 0.5;
        /// <summary>#2049 — solid blocks: trace the ring of each 16 x 16 tile and fill the inside when the whole
        /// ring has one outcome. Runs only with one flat colour per outcome
        /// (<see cref="PhysicsColouringCapabilities.FlatOutcomes"/>, no theme that shades) and without Relief 3D;
        /// it can miss an island of another outcome wholly inside a tile. For the families of
        /// <see cref="PhysicsColouringCapabilities.UsesSolidBlocks"/>; Hénon-Heiles and the black hole shadows
        /// have their own switch. Default false.</summary>
        public bool PhysicsSolidBlocks { get; set; }

        // ── Category colours (#2267) ───────────────────────────────────────
        /// <summary>#2267 — colours of the family's categories (roots, gates, holes, exits, fates, openings) as
        /// comma-separated hex, category 0 first; an empty entry or "" is that category's default. A colour set
        /// here also wins over a categorical or Newton theme. Default "".</summary>
        public string CategoryColors { get; set; } = "";
        /// <summary>#2267 — the family <see cref="CategoryColors"/> was set for
        /// (<see cref="CategoryColourFamilies.Of"/>), "" = any. Not a region key: a region's list is its own
        /// family's.</summary>
        public string CategoryColorsFamily { get; set; } = "";
        /// <summary>#2267 — how strongly the family's shading (later = darker) shows on its built-in and
        /// overridden category colours: 1 (default) as always, 0 flat colours.</summary>
        public double CategoryShade { get; set; } = 1.0;
        /// <summary>#2267 — prime-band themes: the colours of class A, class B and the special primes, as
        /// comma-separated hex; an empty entry keeps the theme's own. Default "".</summary>
        public string PrimeBandColors { get; set; } = "";
        /// <summary>#2267 — the Cycle Period theme: the colours of period 1, 2, 3, … as comma-separated hex; an
        /// empty entry keeps the theme's hue. Default "".</summary>
        public string PeriodColors { get; set; } = "";

        // ── Basin fields (#2285) ───────────────────────────────────────────
        /// <summary>#2285 — draw a measure of the outcomes round each pixel instead of the outcome's colour, on
        /// the types with outcomes (<see cref="BasinFieldFamilies"/>): local basin entropy or the local
        /// uncertainty exponent. Default None.</summary>
        public BasinField BasinField { get; set; } = BasinField.None;
        /// <summary>#2285 — side in pixels of the window round each pixel <see cref="BasinField"/> measures; an
        /// even number counts as the next odd one. Default 9 (3–51).</summary>
        public int BasinWindow { get; set; } = BasinFieldFamilies.DefaultWindow;

        // #2264 — drawn over the outcome colours (not over a BasinField).
        /// <summary>How dark the boundary between outcomes is drawn: 0 off, 1 near black.</summary>
        public double BasinEdge { get; set; } = 0.0;
        /// <summary>Thickness of that line in pixels, on each side of the boundary (1 to
        /// <see cref="BasinFieldFamilies.MaxEdgeWidth"/>).</summary>
        public int BasinEdgeWidth { get; set; } = 1;
        /// <summary>How much mixed outcomes darken a pixel: at 1, a <see cref="BasinWindow"/> with two outcomes in
        /// equal parts (entropy ln 2) is black.</summary>
        public double BasinShade { get; set; } = 0.0;
        /// <summary>Paint white every pixel whose <see cref="BasinWindow"/> holds three or more outcomes.</summary>
        public bool BasinWada { get; set; }

        /// <summary>#2267 — <see cref="CategoryColors"/> as it applies to <paramref name="type"/>: "" for a type
        /// without categories, or when the list was set for another family.</summary>
        public string CategoryColorsFor(FractalType type)
        {
            string family = CategoryColourFamilies.Of(type);
            return family.Length == 0 || !(string.IsNullOrEmpty(CategoryColorsFamily) || CategoryColorsFamily == family)
                ? "" : CategoryColors ?? "";
        }

        // ── User System Volume (#2167) ─────────────────────────────────────
        /// <summary>#2167 — launch box centre on the first launch variable. Default 0.</summary>
        public double UserSysVolumeCenterA { get; set; }
        /// <summary>#2167 — launch box centre on the second launch variable. Default 0.</summary>
        public double UserSysVolumeCenterB { get; set; }
        /// <summary>#2167 — launch box centre on the third launch variable. Default 0.</summary>
        public double UserSysVolumeCenterC { get; set; }
        /// <summary>#2167 — launch box width on the first launch variable. Default 4.</summary>
        public double UserSysVolumeSpanA { get; set; } = 4.0;
        /// <summary>#2167 — launch box width on the second launch variable. Default 4.</summary>
        public double UserSysVolumeSpanB { get; set; } = 4.0;
        /// <summary>#2167 — launch box width on the third launch variable. Default 4.</summary>
        public double UserSysVolumeSpanC { get; set; } = 4.0;
        /// <summary>#2167 — fate grid cells per side (16..256); one launch per cell. Default 96.</summary>
        public int UserSysVolumeGrid { get; set; } = 96;
        /// <summary>#2167 — what the volume draws. Default Boundaries.</summary>
        public UserSystemVolumeShow UserSysVolumeShow { get; set; } = UserSystemVolumeShow.Boundaries;
        /// <summary>#2167 — the fate drawn when <see cref="UserSysVolumeShow"/> is OneFate. Default 0.</summary>
        public int UserSysVolumeFate { get; set; }
        /// <summary>#2167 — extinction per box side of a drawn cell. Default 40.</summary>
        public double UserSysVolumeOpacity { get; set; } = 40.0;
        /// <summary>#2167 — raymarch steps across the box diagonal (8..4096). Default 384.</summary>
        public int UserSysVolumeSteps { get; set; } = 384;
        /// <summary>#2167 — orbit camera distance from the box centre, in box sides. Default 2.2.</summary>
        public double UserSysVolumeCameraDistance { get; set; } = 2.2;
        /// <summary>#2167 — orbit camera azimuth (radians). Default 0.6.</summary>
        public double UserSysVolumeCameraTheta { get; set; } = 0.6;
        /// <summary>#2167 — orbit camera polar angle from +z (radians). Default 1.1.</summary>
        public double UserSysVolumeCameraPhi { get; set; } = 1.1;

        /// <summary>#2161 — slot <paramref name="k"/> (0-7) of <see cref="UserSysP0"/>..<see cref="UserSysP7"/>.</summary>
        public double GetUserSysSlot(int k) => k switch
        {
            0 => UserSysP0, 1 => UserSysP1, 2 => UserSysP2, 3 => UserSysP3,
            4 => UserSysP4, 5 => UserSysP5, 6 => UserSysP6, 7 => UserSysP7,
            _ => throw new ArgumentOutOfRangeException(nameof(k)),
        };

        /// <summary>#2161 — set slot <paramref name="k"/> (0-7).</summary>
        public void SetUserSysSlot(int k, double value)
        {
            switch (k)
            {
                case 0: UserSysP0 = value; break;
                case 1: UserSysP1 = value; break;
                case 2: UserSysP2 = value; break;
                case 3: UserSysP3 = value; break;
                case 4: UserSysP4 = value; break;
                case 5: UserSysP5 = value; break;
                case 6: UserSysP6 = value; break;
                case 7: UserSysP7 = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(k));
            }
        }

        /// <summary>#2161 — set the slots to the declared values of <see cref="UserSysText"/>'s params
        /// (slots past the declared count to 0). Only <paramref name="slots"/> true are touched (null =
        /// all). Nothing changes when the params cannot be read.</summary>
        public void ResetUserSysSlots(Func<int, bool>? slots = null)
        {
            if (!RealSystem.TryReadParams(UserSysText, out var ps, out _)) return;
            for (int k = 0; k < RealSystem.ParamSlots; k++)
                if (slots == null || slots(k)) SetUserSysSlot(k, k < ps.Count ? ps[k].Value : 0.0);
        }

        // ── Microlensing (#1948) ─────────────────────────────────────────
        /// <summary>#1948 — Field (a star field) or Single (one unit-mass lens, the check case). Default Field.</summary>
        public MicrolensLayout MicroLayout { get; set; } = MicrolensLayout.Field;
        /// <summary>#1948 — convergence in stars kappa_*. Default 0.4.</summary>
        public double MicroKappaStars { get; set; } = 0.4;
        /// <summary>#1948 — smooth convergence kappa_c. Default 0.</summary>
        public double MicroKappaSmooth { get; set; } = 0.0;
        /// <summary>#1948 — external shear gamma (along the axes). Default 0.3.</summary>
        public double MicroShear { get; set; } = 0.3;
        /// <summary>#1948 — radius of the star disc, Einstein radii. Default 12.</summary>
        public double MicroFieldRadius { get; set; } = 12.0;
        /// <summary>#1948 — star positions (and ray jitter) seed. Default 1.</summary>
        public int MicroSeed { get; set; } = 1;
        /// <summary>#1948 — Equal masses or uniform in [MicroMassMin, 1]. Default Equal.</summary>
        public MicrolensMassFunction MicroMassFunction { get; set; } = MicrolensMassFunction.Equal;
        /// <summary>#1948 — smallest mass of the UniformRange mass function. Default 0.1.</summary>
        public double MicroMassMin { get; set; } = 0.1;
        /// <summary>#1948 — rays an unlensed source pixel receives (accuracy vs time). Default 4.</summary>
        public double MicroRaysPerPixel { get; set; } = 4.0;
        /// <summary>#1948 — padding of the shooting region around the view's preimage, Einstein radii. Rays scattered in from beyond it are lost (the missing share falls roughly as 1 / pad: about 13% at 2, 4% at 6 for kappa 0.4). Default 4.</summary>
        public double MicroPad { get; set; } = 4.0;
        /// <summary>#1948 — palette spread per decade of magnification. Default 1.</summary>
        public double MicroColourScale { get; set; } = 1.0;
        /// <summary>#2007 — draw the light-curve inset: a source track over the map and the magnification
        /// along it in a panel at the bottom of the frame. Default off.</summary>
        public bool MicroLightCurve { get; set; }
        /// <summary>#2007 — a point on the source track (source-plane x, Einstein radii). Default 0.</summary>
        public double MicroTrackX { get; set; } = 0.0;
        /// <summary>#2007 — a point on the source track (source-plane y). Default 0.3 (a single lens's impact
        /// parameter for a horizontal track).</summary>
        public double MicroTrackY { get; set; } = 0.3;
        /// <summary>#2007 — the track's direction, degrees from +x. Default 0.</summary>
        public double MicroTrackAngle { get; set; } = 0.0;

        // ── Slit cascade (#1569, double-slit epic #1565) ──────────────────
        /// <summary>Slit cascade: children per slit, N (2..16). N ≥ 3 for the fringe
        /// weights to differ (a symmetric pair is a plain Cantor set).</summary>
        public int SlitCascadeChildren { get; set; } = 6;
        /// <summary>Slit cascade: scale ratio r of a child to its parent (0.01..0.5).</summary>
        public double SlitCascadeRatio { get; set; } = 0.3;
        /// <summary>Slit cascade: number of levels D (1..12).</summary>
        public int SlitCascadeDepth { get; set; } = 4;
        /// <summary>Slit cascade: two-slit separation d of the fringe that weights the
        /// children (aperture units).</summary>
        public double SlitCascadeSeparation { get; set; } = 1.0;
        /// <summary>Slit cascade: two-slit width w (the fringe envelope; 0 = no envelope).</summary>
        public double SlitCascadeWidth { get; set; } = 0.2;
        /// <summary>Slit cascade: wavelength λ (the screen distance folded in). Larger λ =
        /// wider fringes, so fewer children fall on dark fringes.</summary>
        public double SlitCascadeWavelength { get; set; } = 0.6;
        /// <summary>Slit cascade: where each level's children sit (line or ring).</summary>
        public SlitCascadeLayout SlitCascadeLayout { get; set; } = SlitCascadeLayout.Ring;
        /// <summary>Slit cascade: what the pixel shows (intensity, phase, aperture).</summary>
        public SlitCascadeView SlitCascadeView { get; set; } = SlitCascadeView.Intensity;
        /// <summary>Slit cascade: decades of intensity (or aperture mass) the log scale spans.</summary>
        public double SlitCascadeDynamicRange { get; set; } = 6.0;
        /// <summary>Slit cascade: the order q of the generalized dimension D_q shown in
        /// the status bar beside D₀, D₁, D₂ (#1571). Readout only.</summary>
        public double SlitCascadeQ { get; set; } = 3.0;
        /// <summary>Slit cascade: orbital-angular-momentum charge ℓ — each ring child
        /// gets the phase e^{iℓφ} from its angle φ, making a vortex (Ring layout only;
        /// the ring carries ℓ reduced into (−N/2, N/2]). 0 = off (#1572).</summary>
        public int SlitCascadeCharge { get; set; } = 0;
        /// <summary>Slit cascade: how the charge varies with level (#1572).</summary>
        public SlitCascadeChargePattern SlitCascadeChargePattern { get; set; } = SlitCascadeChargePattern.Constant;
        /// <summary>Slit cascade: which-path strength η ∈ [0, 1] at the marked levels
        /// (#1600). A marked level's cross terms are scaled by 1 − η: 0 = interferes as
        /// before, 1 = its children add as intensities. Default 0 (off).</summary>
        public double SlitCascadeWhichPath { get; set; } = 0.0;
        /// <summary>Slit cascade: which levels carry η (#1600).</summary>
        public SlitCascadeWhichPathPattern SlitCascadeWhichPathPattern { get; set; } = SlitCascadeWhichPathPattern.Constant;
        /// <summary>Slit cascade: the cut level L of DeepOnly / ShallowOnly (#1600).</summary>
        public int SlitCascadeWhichPathLevel { get; set; } = 1;
        /// <summary>Slit cascade: the Chosen pattern's levels, bit n = level n (#1600).</summary>
        public int SlitCascadeWhichPathMask { get; set; } = 1;
        // ── Detection build-up (#1599): shared by the Detections views of Slit Cascade,
        // Talbot Carpet and Julibrot Pair (PathInterferenceDetections). ──
        /// <summary>Detections: how many particles have landed (0..50,000,000). Raising it
        /// only adds dots (the same seed gives the same first detections).</summary>
        public int DetectionCount { get; set; } = 20000;
        /// <summary>Detections: random seed (same seed = same image, live or poster).</summary>
        public int DetectionSeed { get; set; } = 1;
        /// <summary>Detections: dot radius in pixels (0 = one pixel, max 8).</summary>
        public int DetectionDotRadius { get; set; } = 1;
        /// <summary>Detections: exposure per detection — brightness = 1 − exp(−gain·dots).</summary>
        public double DetectionGain { get; set; } = 0.5;
        // ── White light (#1597): Slit Cascade / Talbot Carpet intensity views. ──
        /// <summary>White light: wavelengths sampled across 380–720 nm (1..81). Cost ×K per
        /// pixel; 1 = the 550 nm render.</summary>
        public int WhiteLightSamples { get; set; } = 24;
        /// <summary>Slit cascade: white-light colouring of the Intensity view (#1597).</summary>
        public WhiteLightMode SlitCascadeWhiteLight { get; set; } = WhiteLightMode.Off;
        /// <summary>Talbot carpet: white-light colouring of the Intensity view (#1597).</summary>
        public WhiteLightMode TalbotWhiteLight { get; set; } = WhiteLightMode.Off;
        /// <summary>Slit cascade: contour lines over the Domain view (#1598). Off = none.</summary>
        public DomainContourMode SlitCascadeDomainContours { get; set; } = DomainContourMode.Off;
        /// <summary>Slit cascade: phase lines per turn, n (1..64), for the Domain contours (#1598).</summary>
        public int SlitCascadeContourCount { get; set; } = 8;

        // ── Talbot carpet (#1570, double-slit epic #1565) ─────────────────
        /// <summary>Talbot carpet: the grating (Ronchi, δ-comb, or the slit cascade).</summary>
        public TalbotProfile TalbotProfile { get; set; } = TalbotProfile.Ronchi;
        /// <summary>Talbot carpet: the Ronchi grating's open fraction of each period (0..1).</summary>
        public double TalbotDuty { get; set; } = 0.3;
        /// <summary>Talbot carpet: Fourier modes kept each side, M (sum over |n| ≤ M).
        /// More modes = sharper grating edges = finer fractal detail; cost is O(M) per pixel.</summary>
        public int TalbotModes { get; set; } = 32;
        /// <summary>Talbot carpet: intensity or phase.</summary>
        public TalbotView TalbotView { get; set; } = TalbotView.Intensity;
        /// <summary>Talbot carpet: decades below the mean intensity the log scale reaches
        /// (the top is the brightest the grating allows).</summary>
        public double TalbotDynamicRange { get; set; } = 2.0;
        /// <summary>Talbot carpet: contour lines over the Domain view (#1598). Off = none.</summary>
        public DomainContourMode TalbotDomainContours { get; set; } = DomainContourMode.Off;
        /// <summary>Talbot carpet: phase lines per turn, n (1..64), for the Domain contours (#1598).</summary>
        public int TalbotContourCount { get; set; } = 8;
        /// <summary>Talbot carpet: draw the transverse intensity |ψ(ξ, ζ₀)|² at ζ₀ =
        /// TalbotSliceZeta as a curve over the carpet, and show its box-counting graph
        /// dimension in the status bar (#1601). Off by default.</summary>
        public bool TalbotSliceOverlay { get; set; } = false;
        /// <summary>Talbot carpet: the distance ζ₀ (in Talbot distances) of the slice
        /// overlay (#1601). Default (3 − √5)/2, Berry &amp; Klein's golden distance. Animatable.</summary>
        public double TalbotSliceZeta { get; set; } = 0.3819660112501051;
        /// <summary>#1538 — sides of the <see cref="BilliardGeometry.Polygon"/> layout (3 = triangle,
        /// 6 = hexagon, 8 = octagon ...). Clamped to [3, 12]. Default 6.</summary>
        public int BilliardPolygonSides { get; set; } = 6;
        /// <summary>#1539 — fill the <see cref="BilliardGeometry.Polygon"/> interior with disks on a grid
        /// at the perimeter spacing, as well as the perimeter. Default off.</summary>
        public bool BilliardPolygonFill { get; set; }
        /// <summary>#1539 — rotation of the lattice geometries, degrees anticlockwise. Clamped to
        /// [-180, 180]. Default 0.</summary>
        public double BilliardLatticeRotation { get; set; }

        // ── Billiard Rays (#1506) — ray-density render of the billiard scene ──
        /// <summary>How rays are emitted (see <see cref="FracturingFog.BilliardRaySweep"/>). Default BSweep.</summary>
        public BilliardRaySweep BilliardRaysSweep { get; set; } = BilliardRaySweep.BSweep;
        /// <summary>Total rays emitted. Clamped to [1, 2 000 000]. Default 20 000.</summary>
        public int BilliardRaysCount { get; set; } = 20_000;
        /// <summary>BSweep: number of beam directions, evenly spaced round the circle from
        /// <see cref="BilliardRaysAngle"/>. Clamped to [1, 360]. Default 1 (one parallel beam).</summary>
        public int BilliardRaysAngleCount { get; set; } = 1;
        /// <summary>Beam direction (BSweep: first beam's travel direction; PointSource: fan
        /// centre) in degrees from +x, anticlockwise. Default 0 (rays travel left to right).</summary>
        public double BilliardRaysAngle { get; set; } = 0.0;
        /// <summary>Angular spread in degrees: AngleSweep, rays aimed within +-spread/2 of
        /// the centre direction; PointSource, the fan's full width. Clamped to [0, 360].
        /// Default 30.</summary>
        public double BilliardRaysSpread { get; set; } = 30.0;
        /// <summary>PointSource origin, world units. Default (-2.5, 0), left of the array.</summary>
        public double BilliardRaysSourceX { get; set; } = -2.5;
        public double BilliardRaysSourceY { get; set; } = 0.0;
        /// <summary>Seed for the random sweeps (RandomFarField / PhaseSpace) and the
        /// AngleSweep aim offsets. Default 1.</summary>
        public int BilliardRaysSeed { get; set; } = 1;
        /// <summary>Rays with fewer reflections are not drawn. 0 draws every ray; the default
        /// 2 drops straight misses and rays that glance off one disk's outside and leave.</summary>
        public int BilliardRaysMinBounces { get; set; } = 2;
        /// <summary>Draw the mirror disks over the density. Default true.</summary>
        public bool BilliardRaysShowDisks { get; set; } = true;
        /// <summary>#1507 — what sets each pixel's hue (see <see cref="FracturingFog.BilliardRayColorSource"/>).
        /// Default Density (the S1 look).</summary>
        public BilliardRayColorSource BilliardRaysColorSource { get; set; } = BilliardRayColorSource.Density;
        /// <summary>#1508 — paths, crossings, or both. Default Paths (the S1 / S2 look).</summary>
        public BilliardRayMode BilliardRaysMode { get; set; } = BilliardRayMode.Paths;
        /// <summary>#1508 — each ray is checked for crossings against this many rays drawn just
        /// before it (0 = none). Clamped to [0, 50 000]; cost grows with it. Default 100.</summary>
        public int BilliardRaysCrossingWindow { get; set; } = 100;
        /// <summary>#1508 — what colours a crossing (see <see cref="FracturingFog.BilliardCrossingValue"/>).
        /// Default DeltaN.</summary>
        public BilliardCrossingValue BilliardRaysCrossingValue { get; set; } = BilliardCrossingValue.DeltaN;
        /// <summary>#1508 — also draw where a ray crosses its own path. Default false (always
        /// counted separately).</summary>
        public bool BilliardRaysSelfCrossings { get; set; } = false;
        /// <summary>#1509 — what colours a divergence marker (see
        /// <see cref="FracturingFog.BilliardDivergenceValue"/>). Default BounceDifference.</summary>
        public BilliardDivergenceValue BilliardRaysDivergenceValue { get; set; } = BilliardDivergenceValue.BounceDifference;
        /// <summary>#1510 — how Escaped mode colours the escaped rays (see
        /// <see cref="FracturingFog.BilliardEscapedColour"/>). Default GateDistance.</summary>
        public BilliardEscapedColour BilliardRaysEscapedColour { get; set; } = BilliardEscapedColour.GateDistance;
        /// <summary>#1522 — which crossings count for Escaped mode's classes (see
        /// <see cref="FracturingFog.BilliardEscapeRule"/>). Default All.</summary>
        public BilliardEscapeRule BilliardRaysEscapeRule { get; set; } = BilliardEscapeRule.All;
        /// <summary>#1522 — AwayFromMirrors: a crossing closer to a mirror's surface than this many
        /// of that mirror's radii does not count. Clamped to [0, 10]. Default 0.3.</summary>
        public double BilliardRaysEscapeDistance { get; set; } = 0.3;
        /// <summary>#1532 — raise the mirror disks in the height field, so Relief 3D shows them as
        /// solid shapes standing in the rays. Default false.</summary>
        public bool BilliardRaysDiskRelief { get; set; } = false;
        /// <summary>#1532 — height of a raised disk, as a multiple of the tallest ray terrain.
        /// Clamped to [0, 20]. Default 3.</summary>
        public double BilliardRaysDiskHeight { get; set; } = 3.0;
        /// <summary>#1532 — shape of a raised disk (see <see cref="FracturingFog.BilliardDiskProfile"/>). Default Dome.</summary>
        public BilliardDiskProfile BilliardRaysDiskProfile { get; set; } = BilliardDiskProfile.Dome;
        /// <summary>#1511 — fraction of the sweep emitted, in emission order (the first
        /// floor(progress x count) rays). Animate it 0 to 1 to watch the rays arrive.
        /// Clamped to [0, 1]. Default 1.</summary>
        public double BilliardRaysProgress { get; set; } = 1.0;

        // Precision-sensitivity field (#628). Mandelbrot z² + c iterated at two
        // arithmetic tiers; the per-pixel divergence of the outcome is the image.
        /// <summary>Lower arithmetic tier of the precision-diff pair. Default
        /// Float (32-bit) — loses precision first, lighting up fragile boundary
        /// filaments against the Double reference.</summary>
        public PrecisionTier PrecisionLowTier { get; set; } = PrecisionTier.Float;
        /// <summary>Upper (reference) arithmetic tier of the precision-diff pair.
        /// Default Double (64-bit). Set to DoubleDouble / QuadDouble to probe
        /// deep-zoom fragility that Double itself cannot resolve.</summary>
        public PrecisionTier PrecisionHighTier { get; set; } = PrecisionTier.Double;
        /// <summary>How the two tiers' outcomes are combined into one divergence
        /// scalar. Default L2 over (Δ smooth-iteration, Δ escape-angle).</summary>
        public PrecisionDiffMetric PrecisionDiffMetric { get; set; } = PrecisionDiffMetric.L2;

        // Dual-orbit escape-geometry field (#863/#864). Two orbits per parameter
        // sample s under u→u²+s, from the critical seed 0 and a fixed decoupled c;
        // a derived escape-space scalar goes to the SmoothBuffer.
        /// <summary>The shared map both orbits iterate: ComplexPlane (default) or
        /// Quaternion q²+S (#866).</summary>
        public DualOrbitMap DualOrbitMap { get; set; } = DualOrbitMap.ComplexPlane;
        /// <summary>Which derived escape-space scalar is rendered. Default
        /// EscapeSeparation |E_c − E_z|.</summary>
        public DualOrbitField DualOrbitField { get; set; } = DualOrbitField.EscapeSeparation;
        /// <summary>The fixed, independent c-orbit seed (real part). MUST stay
        /// decoupled from s — c = s collapses to a Mandelbrot control.</summary>
        public double DualOrbitCSeedX { get; set; } = 0.5;
        /// <summary>The fixed c-orbit seed (imaginary part).</summary>
        public double DualOrbitCSeedY { get; set; } = 0.0;
        /// <summary>Quaternion mode: the third imaginary component of the c-orbit
        /// seed. A non-zero value (or a non-zero <see cref="DualOrbitSZ"/>) puts the
        /// c-orbit in a different plane from the seed-0 orbit — the source of the
        /// quaternion richness (#866).</summary>
        public double DualOrbitCSeedZ { get; set; } = 0.3;
        /// <summary>Quaternion mode: the fixed s_z component of S=(0,s_x,s_y,s_z)
        /// — the decoupling / phase dial (§3.6). 0 keeps S in the s_x/s_y plane.</summary>
        public double DualOrbitSZ { get; set; } = 0.0;
        /// <summary>Mandelbrot-control mode: seed the c-orbit from s itself. The
        /// degenerate case (dual fields collapse to a plain Mandelbrot exterior) —
        /// exposed only for comparison. Default off.</summary>
        public bool DualOrbitCEqualsS { get; set; } = false;
        /// <summary>Escape (bailout) radius both orbits iterate to. Default 128.
        /// The escape-location fields (separation / residual / angle) change with it;
        /// GreenRatio and ExternalAngleDelta do not (#970).</summary>
        public double DualOrbitBailout { get; set; } = 128.0;
        /// <summary>GreenRatio half-range in octaves: log2(G_c/G_z) = ±span maps to
        /// the palette ends, 0 to mid-palette (#970).</summary>
        public double DualOrbitRatioSpan { get; set; } = 8.0;
        /// <summary>SecantLyapunov half-range in nats per step: λ = ±span maps to the
        /// palette ends, 0 (neutral pair) to mid-palette (#1116).</summary>
        public double DualOrbitLyapunovSpan { get; set; } = 2.0;
        /// <summary>DivergenceTime amplification ratio ρ: the field is the time for
        /// the pair separation to first exceed ρ·|D_0| (#1116). Must be &gt; 1.</summary>
        public double DualOrbitDivergenceRatio { get; set; } = 4.0;
        /// <summary>BoettcherDomain: contour bands per unit of Green-potential
        /// difference (0 = no contours) (#1120).</summary>
        public double DualOrbitContourDensity { get; set; } = 6.0;
        /// <summary>BoettcherDomain: also draw angular grid lines (Δθ multiples of
        /// 1/density) (#1120).</summary>
        public bool DualOrbitDomainGrid { get; set; } = false;
        /// <summary>BoettcherDomain hue source (#1120).</summary>
        public DualOrbitDomainPalette DualOrbitDomainPalette { get; set; } = DualOrbitDomainPalette.BlueAmberCycle;
        /// <summary>BoettcherDomain: dim pixels where φ_s(c₁) is not analytically
        /// defined — G(c₁) ≤ G(0), below the critical point's level — where the
        /// lifted angle has branch cuts (visible seams) (#1120). Default on.</summary>
        public bool DualOrbitDomainMarkCuts { get; set; } = true;
        /// <summary>PhaseLag / CyclePeriod colouring: categorical palette (default) or
        /// the active theme (#1121).</summary>
        public DualOrbitCategoricalColors DualOrbitLagColors { get; set; } = DualOrbitCategoricalColors.Categorical;
        /// <summary>Trap shape for TrapZ / TrapC / TrapDelta — FF's built-in trap
        /// SDFs (#1117).</summary>
        public OrbitTrapShapeDef DualOrbitTrapShape { get; set; } = OrbitTrapShapeDef.Point;
        /// <summary>Trap distance scale k: a trap distance d maps to d/(d + k) (#1117).</summary>
        public double DualOrbitTrapScale { get; set; } = 0.25;
        /// <summary>Trap frame for TrapZ / TrapC / TrapDelta: Fixed or co-moving with
        /// the other orbit (#1119).</summary>
        public DualOrbitTrapFrame DualOrbitTrapFrame { get; set; } = DualOrbitTrapFrame.Fixed;
        /// <summary>Co-moving trap: turn the trap with arg of the frame orbit (#1119).</summary>
        public bool DualOrbitTrapRotate { get; set; } = true;
        /// <summary>Co-moving trap: scale the trap by |frame orbit| (#1119).</summary>
        public bool DualOrbitTrapScaleByOrbit { get; set; } = false;
        /// <summary>Trap angle in degrees, any frame (animatable) (#1119).</summary>
        public double DualOrbitTrapAngle { get; set; } = 0.0;
        /// <summary>Relief split (#1123): publish the height (SmoothBuffer — Relief,
        /// SSAO) from <see cref="DualOrbitHeightField"/> instead of the coloured
        /// scalar. Off = height is the colour scalar (the original behaviour).</summary>
        public bool DualOrbitSplitHeight { get; set; } = false;
        /// <summary>Relief split: the field the height comes from (#1123).</summary>
        public DualOrbitField DualOrbitHeightField { get; set; } = DualOrbitField.SecantLyapunov;
        /// <summary>Path interference κ (the "ħ" knob, animatable; colour-only) (#1126).</summary>
        public double DualOrbitInterferenceK { get; set; } = 20.0;
        /// <summary>Path interference γ: weight of the external-angle damping (0 = pure
        /// fringes, the default; 1 = Φ as written, which brings in the S6 angle branch
        /// cuts as seams; colour-only) (#1126).</summary>
        public double DualOrbitInterferenceGamma { get; set; } = 0.0;
        /// <summary>Path interference η: which-path measurement strength — scales the
        /// cross term by (1 − η). 0 = fully coherent fringes (the default, identical
        /// to #1126); 1 = no fringes. Intensity field only; colour-only, animatable
        /// (#1567, double-slit epic #1565).</summary>
        public double DualOrbitWhichPath { get; set; } = 0.0;
        /// <summary>Path interference ℓ: angular-momentum winding — each path gets
        /// e^{i·2πℓθ} from its external angle, twisting the fringes into |ℓ|-armed
        /// spirals. Integer so the phase stays single-valued; 0 = off (the default,
        /// identical to #1126). Colour-only (#1568, double-slit epic #1565).</summary>
        public int DualOrbitAngularMomentum { get; set; } = 0;
        /// <summary>Path interference: whether the c-path winds the same way as the
        /// z-path (cross term follows θ_c − θ_z) or the opposite way (θ_z + θ_c)
        /// (#1568). Colour-only.</summary>
        public DualOrbitWindingMode DualOrbitWindingMode { get; set; } = DualOrbitWindingMode.Same;
        /// <summary>Path interference: contour lines over the PathInterferenceDomain field
        /// (#1598). Off = none. Colour-only.</summary>
        public DomainContourMode DualOrbitInterferenceContours { get; set; } = DomainContourMode.Off;
        /// <summary>Path interference: phase lines per turn, n (1..64), for the domain
        /// contours (#1598). Colour-only.</summary>
        public int DualOrbitInterferenceContourCount { get; set; } = 8;
        /// <summary>Path interference: number of paths N (2..12). 2 = the two-path field
        /// (the default, identical to #1126); more paths sharpen the bright fringes like
        /// an N-slit grating. Re-iterates when changed (#1602).</summary>
        public int DualOrbitInterferencePaths { get; set; } = 2;
        /// <summary>Path interference: layout of the paths beyond the first two (#1602).</summary>
        public DualOrbitPathLayout DualOrbitPathLayout { get; set; } = DualOrbitPathLayout.Grating;
        /// <summary>Ensemble fields: number of c-seeds per pixel (#1127). Cost ×N.</summary>
        public int DualOrbitEnsembleN { get; set; } = 32;
        /// <summary>Ensemble fields: radius ρ of the seed disc round c (#1127).</summary>
        public double DualOrbitEnsembleRadius { get; set; } = 0.02;
        /// <summary>Ensemble outcome classes: 0 = bounded / escaped; K ≥ 1 = bounded +
        /// K external-angle sectors (#1127).</summary>
        public int DualOrbitEnsembleSectors { get; set; } = 0;
        /// <summary>UncertaintyExponent: number of ε levels ε_k = ρ·2^−(k+1) (#1127).
        /// Cost ×(1 + levels).</summary>
        public int DualOrbitUncertaintyLevels { get; set; } = 4;
        /// <summary>Ftle: ±span (nats per step) maps to the palette ends (#1128).</summary>
        public double DualOrbitFtleSpan { get; set; } = 1.5;
        /// <summary>JacobianAnisotropy: A = ln(σ₁/σ₂) maps to A/(A + scale) (#1128).</summary>
        public double DualOrbitAnisotropyScale { get; set; } = 20.0;
        /// <summary>LIC flow-texture orientation source (#1128). Off = none.</summary>
        public DualOrbitLicSource DualOrbitLicSource { get; set; } = DualOrbitLicSource.Off;
        /// <summary>LIC streamline half-length in pixels (colour-only) (#1128).</summary>
        public int DualOrbitLicLength { get; set; } = 12;
        /// <summary>LIC texture strength 0..1 (colour-only) (#1128).</summary>
        public double DualOrbitLicStrength { get; set; } = 0.8;
        /// <summary>#1144 — smooth SecantLyapunov / PairWinding across the escape step
        /// (blend the N- and (N−1)-step window values by the fractional escape
        /// count), removing the escape-band terraces. Off = the original values.</summary>
        public bool DualOrbitLyapunovSmooth { get; set; } = false;
        /// <summary>Stripe density for StripeZ / StripeC / StripeInterference (#1117).</summary>
        public double DualOrbitStripeDensity { get; set; } = 5.0;
        /// <summary>DistanceZ / DistanceC: a distance of d pixels maps to d/(d + scale)
        /// (#1118).</summary>
        public double DualOrbitDEScale { get; set; } = 8.0;
        /// <summary>DualOutline line width in pixels (#1118).</summary>
        public double DualOrbitOutlineWidth { get; set; } = 1.5;
        /// <summary>DualOutline colour of the z-orbit's boundary (M): blue.</summary>
        public uint DualOrbitOutlineColorZ { get; set; } = 0xFF0072B2u;
        /// <summary>DualOutline colour of the c-orbit's boundary (M_c): amber.</summary>
        public uint DualOrbitOutlineColorC { get; set; } = 0xFFE69F00u;
        /// <summary>Bivariate modes: 2D palette (#1122).</summary>
        public DualOrbitPalette2D DualOrbitPalette2D { get; set; } = DualOrbitPalette2D.BlueAmberSquare;
        /// <summary>Bivariate modes: an escape count n maps to n/(n + scale) (#1122).</summary>
        public double DualOrbitBivariateScale { get; set; } = 6.0;
        /// <summary>PhaseModulated: κ in n_z + κ·n_c (animatable) (#1122).</summary>
        public double DualOrbitPhaseK { get; set; } = 0.5;
        /// <summary>Which two of (c.x, c.y, s.x, s.y) the image spans (#971).
        /// Default SxSy = the parameter plane (shipped view, byte-identical).</summary>
        public DualOrbitSliceAxes DualOrbitSliceAxes { get; set; } = DualOrbitSliceAxes.SxSy;
        /// <summary>Fixed s.x when s.x is not an image axis — the user's original
        /// sweep coordinate (animate it to replay the sweep) (#971).</summary>
        public double DualOrbitSX { get; set; } = -0.78;
        /// <summary>Fixed s.y when s.y is not an image axis (#971).</summary>
        public double DualOrbitSY { get; set; } = 0.15;
        /// <summary>Colour mode (#979): Field (default, one scalar through the main
        /// theme) or PerOrbitLayers (each orbit its own themed layer, blended).</summary>
        public DualOrbitColorMode DualOrbitColorMode { get; set; } = DualOrbitColorMode.Field;
        /// <summary>PerOrbitLayers: theme name for the z-orbit (seed 0) layer.
        /// Empty = the main theme. Default = the built-in blue gradient: with the
        /// c layer's amber it separates on the blue–yellow axis, which red/green
        /// colour vision keeps (#980).</summary>
        public string DualOrbitThemeZ { get; set; } = DualOrbitDefaultThemeZ;
        /// <summary>PerOrbitLayers: theme name for the c-orbit layer. Empty = the
        /// main theme. Default = the built-in amber "Sunrise" gradient, bright at
        /// the low smooth counts where the far field lands (#980).</summary>
        public string DualOrbitThemeC { get; set; } = DualOrbitDefaultThemeC;
        public const string DualOrbitDefaultThemeZ = "MS Standard Blue (Gradient)";
        public const string DualOrbitDefaultThemeC = "MS Standard Sunrise (Gradient)";
        /// <summary>PerOrbitLayers: how the c layer combines with the z layer.</summary>
        public DualOrbitLayerBlend DualOrbitLayerBlend { get; set; } = DualOrbitLayerBlend.COverZ;
        /// <summary>PerOrbitLayers: z-layer opacity, 0..1 (multiplies the theme's own alpha).</summary>
        public double DualOrbitOpacityZ { get; set; } = 1.0;
        /// <summary>PerOrbitLayers: c-layer opacity, 0..1. Default 0.6 so both
        /// layers read on first switch.</summary>
        public double DualOrbitOpacityC { get; set; } = 0.6;

        // Indra's Pearls (#892/#893, epic #850) — 2D complex-Möbius Kleinian
        // group limit set. The generator matrices are DERIVED from these scalar
        // parameters (Maskit μ / Grandma traces / Riley c) by the family
        // factories in IndrasGroup.cs; the matrices themselves are never stored.
        /// <summary>Which two-generator family the limit set is built from
        /// (Maskit slice / Grandma's recipe / Riley slice). Default Maskit — the
        /// μ = 2i "apple" (MSW p. 259).</summary>
        public IndrasGroupFamily IndrasFamily { get; set; } = IndrasGroupFamily.Maskit;
        /// <summary>Maskit slice parameter μ (real / imaginary). Default 2i — a is
        /// parabolic, the classic "apple" limit set.</summary>
        public double IndrasMaskitMuRe { get; set; } = 0.0;
        public double IndrasMaskitMuIm { get; set; } = 2.0;
        /// <summary>Grandma's-recipe traces ta, tb (each complex). tab is derived
        /// from the Markov identity. Default (1.87 ± 0.1 i) — a quasi-Fuchsian
        /// group.</summary>
        public double IndrasGrandmaTaRe { get; set; } = 1.87;
        public double IndrasGrandmaTaIm { get; set; } = 0.1;
        public double IndrasGrandmaTbRe { get; set; } = 1.87;
        public double IndrasGrandmaTbIm { get; set; } = -0.1;
        /// <summary>Grandma's recipe: pick the second root of the Markov quadratic
        /// for tab (the two solutions give different — often mirror — groups).</summary>
        public bool IndrasGrandmaSecondSolution { get; set; } = false;
        /// <summary>Riley slice parameter c (real / imaginary). Two parabolic
        /// generators; default (0.1, 0.93).</summary>
        public double IndrasRileyCRe { get; set; } = 0.1;
        public double IndrasRileyCIm { get; set; } = 0.93;
        /// <summary>Reduced-word enumeration depth cap. Word count grows ~4·3^(d−1);
        /// deeper = finer limit set at higher cost. Default 12.</summary>
        public int IndrasMaxWordDepth { get; set; } = 12;
        /// <summary>Point-cloud (BFS density) vs curve-trace (DFS special words).
        /// Curve trace lands in S3 (#894); until then it renders as the point
        /// cloud.</summary>
        public IndrasRenderMode IndrasRenderMode { get; set; } = IndrasRenderMode.PointCloud;
        /// <summary>What per-pixel integer drives the palette (#896): Density
        /// (default, byte-identical), WordLength, LastGenerator or Parity. Mapped
        /// through the active IColorMap, so any palette applies.</summary>
        public IndrasColorSource IndrasColorSource { get; set; } = IndrasColorSource.Density;

        // Kleinian limit set (3D, sphere-inversion Schottky group).
        /// <summary>Which Schottky sphere configuration the limit-set renderer
        /// inverts through (#875). Tetrahedral = the shipped default (byte-
        /// identical to pre-#874). The calculator builds the generator list from
        /// this + <c>KleinianSphereScale</c> (+ <c>KleinianNecklaceCount</c>).</summary>
        public KleinianPreset KleinianPreset { get; set; } = KleinianPreset.Tetrahedral;
        /// <summary>Sphere count for the <see cref="KleinianPreset.NecklaceN"/>
        /// preset — the planar Indra's-Pearls ring size. Ignored by other presets.
        /// Default 6; clamped to [3, 24].</summary>
        public int KleinianNecklaceCount { get; set; } = 6;
        /// <summary>User-authored inversion sphere list for the
        /// <see cref="KleinianPreset.Custom"/> preset (#876). Edited in the params
        /// panel; each entry is one inversion generator. Empty falls back to the
        /// tetrahedral group.</summary>
        public List<KleinianSphereDef> KleinianCustomSpheres { get; set; } = new();
        /// <summary>Rotation-fold angle in degrees applied after each inversion
        /// step (#877) — twists the limit set (rotated pseudo-Kleinian). 0 =
        /// un-rotated / byte-identical; applies to every preset + Custom.</summary>
        public double KleinianRotationAngle { get; set; } = 0.0;
        /// <summary>Rotation-fold axis (need not be normalized). Default +Y.</summary>
        public double KleinianRotationAxisX { get; set; } = 0.0;
        public double KleinianRotationAxisY { get; set; } = 1.0;
        public double KleinianRotationAxisZ { get; set; } = 0.0;
        /// <summary>What drives the Kleinian surface base colour (#878). Smooth =
        /// the shipped default (byte-identical). WordLength / LastGenerator colour
        /// by the descent word.</summary>
        public KleinianColorSource KleinianColorSource { get; set; } = KleinianColorSource.Smooth;
        /// <summary>Sphere-trace under-relaxation factor (#881): each march step is
        /// scaled by this before advancing. 1 = the shipped full step (byte-
        /// identical); &lt; 1 takes shorter steps so the ray does not overshoot the
        /// limit set near cusps → crisper cusps at the cost of more steps. Clamped
        /// to [0.1, 1]. (A full analytic-Jacobian DE would be identical to the
        /// shipped scalar DE for the current conformal inversion+rotation family —
        /// see the design plan §3.5 — so this relaxation knob is the cusp-sharpening
        /// tool instead.)</summary>
        public double KleinianDeFactor { get; set; } = 1.0;
        /// <summary>Inversion-iteration cap for the Kleinian DE. Higher =
        /// sharper limit-set boundary, slower per ray sample. Default 16
        /// covers the visible boundary; deep cusps need 24+.</summary>
        public int KleinianIterations { get; set; } = 16;
        /// <summary>Tetrahedral sphere arrangement scale. Centres sit at
        /// (±s, ±s, ±s) with even parity and radius √2·s. At s = 1 the four
        /// spheres are mutually tangent at the edge midpoints and the
        /// fundamental domain shrinks to a single point at the origin;
        /// smaller scales separate the spheres and open the domain.</summary>
        public double KleinianSphereScale { get; set; } = 1.0;
        /// <summary>Sphere-trace step cap. Default 160.</summary>
        public int KleinianMaxSteps { get; set; } = 160;
        /// <summary>Hit threshold for the sphere-trace DE. Default 0.0012.</summary>
        public double KleinianEpsilon { get; set; } = 0.0012;
        public double KleinianCameraDistance { get; set; } = 4.0;
        public double KleinianCameraTheta { get; set; } = Math.PI * 0.25;
        public double KleinianCameraPhi { get; set; } = Math.PI * 0.35;
        public double KleinianLightTheta { get; set; } = Math.PI * 0.25;
        public double KleinianLightPhi { get; set; } = Math.PI * 0.45;

        // Wada mirror spheres (#1440). Four mirrored balls at the even-parity
        // (±1, ±1, ±1) cube corners; rays reflect until they leave through one of
        // the four openings between the balls.
        /// <summary>Ball radius as a fraction of the tangent radius √2: 1 = every pair
        /// touches (the 1999 experiment), smaller opens the gaps. Clamped to [0.05, 1].
        /// Default 1.</summary>
        public double MirrorSpheresRadiusScale { get; set; } = 1.0;
        /// <summary>Reflections before a ray is declared trapped. Deep boundary detail
        /// needs many (Bourke's renders used 1000). Clamped to [1, 4096]. Default 128.</summary>
        public int MirrorSpheresMaxBounces { get; set; } = 128;
        /// <summary>Fraction of the light each reflection keeps (colour × reflectance^bounces):
        /// deep-scattered rays near the basin boundaries darken. 1 = lossless. Default 0.85.</summary>
        public double MirrorSpheresReflectance { get; set; } = 0.85;
        /// <summary>Draw rays that miss every ball as a muted background. Default true.</summary>
        public bool MirrorSpheresMuteMisses { get; set; } = true;
        /// <summary>Orbit camera distance from the centre. Default 4 (the opening fills the middle third).</summary>
        public double MirrorSpheresCameraDistance { get; set; } = 4.0;
        /// <summary>Camera azimuth. The default (−π/4) with the default elevation looks
        /// straight in through the opening opposite the ball at (−1, −1, 1).</summary>
        public double MirrorSpheresCameraTheta { get; set; } = -Math.PI * 0.25;
        /// <summary>Camera elevation from +y. Default acos(1/√3) ≈ 0.9553 (see theta).</summary>
        public double MirrorSpheresCameraPhi { get; set; } = 0.9553166181245093;
        /// <summary>#1441 — Basins (categorical exit colour) or Photo (the 1999
        /// photograph's lighting). Default Basins.</summary>
        public MirrorSpheresMode MirrorSpheresMode { get; set; } = MirrorSpheresMode.Basins;
        /// <summary>#1441 — Photo mode: what lies beyond each of the four openings, as a
        /// comma-separated list in opening order: <c>#RRGGBB</c> (a coloured board) or
        /// <c>env</c> (open to the Lighting &amp; FX sky / HDRI). Missing or malformed entries
        /// use the default. Default: vermillion, blue, white, black. These stand in for the
        /// photo's red board, blue board and white cloth, with Okabe-Ito vermillion and blue
        /// for the red / blue pair (colour-blind safe).</summary>
        public string MirrorSpheresOpeningColors { get; set; } = "#D55E00,#0072B2,#F2F2F2,#000000";   // = Engine MirrorSpheresPalette.DefaultText
        /// <summary>#1441 — Photo mode: the opening the camera looks in through shows
        /// black (the dark room and photographer), whatever its colour entry. Default true.</summary>
        public bool MirrorSpheresViewerBlack { get; set; } = true;
        /// <summary>#1441 — Photo mode: each reflection keeps the Schlick-Fresnel share
        /// F0 + (1 − F0)(1 − cos θ)⁵ with F0 = <see cref="MirrorSpheresReflectance"/>, so
        /// grazing bounces lose less than head-on ones. Off = F0 per bounce. Default true.</summary>
        public bool MirrorSpheresFresnel { get; set; } = true;
        /// <summary>#1444 — CubeCorners (default, world +y up) or VertexUp (ball 0 on top
        /// of the other three, as in the 1999 photograph). In VertexUp the camera's θ / φ
        /// orbit around the vertical through the top ball.</summary>
        public MirrorSpheresOrientation MirrorSpheresOrientation { get; set; } = MirrorSpheresOrientation.CubeCorners;
        /// <summary>#1444 — Photo mode: what rays that never enter the chamber show (the
        /// room reflected in the balls' outer sides). <c>env</c> (default) = the Lighting
        /// &amp; FX sky / HDRI; <c>#RRGGBB</c> = a plain room (the photograph's dark room is
        /// <c>#000000</c>).</summary>
        public string MirrorSpheresRoomColor { get; set; } = "env";

        // Bicomplex Mandelbrot (tessarine algebra, commutative; i² = j² = −1,
        // k² = +1, ij = ji = k). Raymarched 3D slice; pixel (x, y, z) routes
        // to (c.1, c.i, c.j) with c.k pinned to BicomplexSliceW.
        /// <summary>k-component slice constant for the bicomplex Mandelbrot.
        /// Pixel (x, y, z) becomes c = (x, y, z, sliceW). 0 collapses the slice
        /// to a 3D extrusion of the standard 2D Mandelbrot; non-zero values
        /// expose the zero-divisor seam slabs unique to the tessarine algebra.</summary>
        public double BicomplexSliceW { get; set; } = 0.0;
        /// <summary>Wave 5.14 — which 4D axis takes the slice constant. Default
        /// K (legacy behaviour: pixel walks (1, i, j), constant rides on k).</summary>
        public BicomplexSliceAxis BicomplexSliceAxis { get; set; } = BicomplexSliceAxis.K;
        /// <summary>DE inner iteration count. Default 11.</summary>
        public int BicomplexIterations { get; set; } = 11;
        /// <summary>|t|² escape threshold. 16 = canonical Hart bailout.</summary>
        public double BicomplexBailout { get; set; } = 16.0;
        public double BicomplexCameraDistance { get; set; } = 4.0;
        public double BicomplexCameraTheta { get; set; } = Math.PI * 0.25;
        public double BicomplexCameraPhi { get; set; } = Math.PI * 0.35;
        public double BicomplexLightTheta { get; set; } = Math.PI * 0.25;
        public double BicomplexLightPhi { get; set; } = Math.PI * 0.45;
        public int BicomplexMaxSteps { get; set; } = 160;
        public double BicomplexEpsilon { get; set; } = 0.0012;

        // Coquaternion (split-quaternion) Mandelbrot (#853). Split 4D algebra
        // i² = −1, j² = k² = +1, ij = k = −ji (non-commutative). Raymarched 3D
        // slice; pixel (x, y, z) routes to (c.1, c.i, c.j) with c.k pinned to
        // CoquaternionSliceW. Mirrors the Bicomplex tunables (first cut is
        // CPU-only, k-axis slice only).
        /// <summary>k-component slice constant for the coquaternion Mandelbrot.
        /// 0 extrudes the (1, i, j) slice; non-zero rotates through the split
        /// metric.</summary>
        public double CoquaternionSliceW { get; set; } = 0.0;
        /// <summary>DE inner iteration count. Default 11.</summary>
        public int CoquaternionIterations { get; set; } = 11;
        /// <summary>|t|² escape threshold. 16 = canonical Hart bailout.</summary>
        public double CoquaternionBailout { get; set; } = 16.0;
        public double CoquaternionCameraDistance { get; set; } = 4.0;
        public double CoquaternionCameraTheta { get; set; } = Math.PI * 0.25;
        public double CoquaternionCameraPhi { get; set; } = Math.PI * 0.35;
        public double CoquaternionLightTheta { get; set; } = Math.PI * 0.25;
        public double CoquaternionLightPhi { get; set; } = Math.PI * 0.45;
        public int CoquaternionMaxSteps { get; set; } = 160;
        public double CoquaternionEpsilon { get; set; } = 0.0012;

        // Dual-orbit escape-geometry volume (#972). World X = c.x, Z = c.y,
        // Y (up) = s.x − DualOrbitVolumeSXCenter; s.y fixed. Every horizontal layer
        // is the filled Julia set of s = s.x + i·s.y.
        /// <summary>Fixed Im s of every layer. 0 makes the volume mirror-symmetric
        /// (real layers); a small non-zero value twists the stack. Default 0.15.</summary>
        public double DualOrbitVolumeSY { get; set; } = 0.15;
        /// <summary>s.x at world Y = 0 (the vertical centre of the stack). Default
        /// −0.75 centres the Mandelbrot line's extent [−2, ¼].</summary>
        public double DualOrbitVolumeSXCenter { get; set; } = -0.75;
        /// <summary>DE inner iteration count. Default 48.</summary>
        public int DualOrbitVolumeIterations { get; set; } = 48;
        /// <summary>|u| escape radius for the DE. Default 64.</summary>
        public double DualOrbitVolumeBailout { get; set; } = 64.0;
        /// <summary>Half-height of the rendered slab |Y| ≤ h (s.x within centre ± h).
        /// Beyond the Mandelbrot line's extent the layers are Cantor dust reaching
        /// to infinity; the slab also cuts flat caps showing a Julia cross-section.
        /// Default 1.4 (s.x ∈ [−2.15, 0.65]).</summary>
        public double DualOrbitVolumeHalfHeight { get; set; } = 1.4;
        public DualOrbitVolumeColor DualOrbitVolumeColor { get; set; } = DualOrbitVolumeColor.ExternalAngle;
        public double DualOrbitVolumeCameraDistance { get; set; } = 4.5;
        public double DualOrbitVolumeCameraTheta { get; set; } = Math.PI * 0.25;
        public double DualOrbitVolumeCameraPhi { get; set; } = Math.PI * 0.35;
        public double DualOrbitVolumeLightTheta { get; set; } = Math.PI * 0.25;
        public double DualOrbitVolumeLightPhi { get; set; } = Math.PI * 0.35;
        public int DualOrbitVolumeMaxSteps { get; set; } = 220;
        public double DualOrbitVolumeEpsilon { get; set; } = 0.001;

        // Mandelbulb camera + DE settings.
        public double BulbPower { get; set; } = 8.0;
        public int BulbIterations { get; set; } = 8;
        public double BulbCameraDistance { get; set; } = 3.0;
        public double BulbCameraTheta { get; set; } = Math.PI * 0.25;  // azimuth (around Y)
        public double BulbCameraPhi { get; set; } = Math.PI * 0.35;    // elevation
        public double BulbLightTheta { get; set; } = Math.PI * 0.25;
        public double BulbLightPhi { get; set; } = Math.PI * 0.45;
        public int BulbMaxSteps { get; set; } = 96;
        public double BulbEpsilon { get; set; } = 0.0015;

        /// <summary>#1335 — over-relaxed sphere tracing (after Keinert et al. 2014)
        /// for the DE raymarchers' primary rays: Mandelbulb, Mandelbox, KIFS (with
        /// its Menger / Sierpinski GPU kernels), quaternion Julia / Mandelbrot,
        /// Bicomplex and Julibrot, CPU and GPU alike
        /// (MarchRelaxationCapabilities). Each step is up to this × the distance
        /// estimate; when consecutive spheres stop overlapping, the ray backs up to
        /// the plain step, so it finds the same surface in fewer steps (CPU frames
        /// 5–35% faster at 1.3–1.6, family-dependent). 1 = the plain march
        /// (default, byte-identical). The shape is the same, but the colour is
        /// not: the 3D surface colour index is the step count plus depth, so
        /// themes that read it (HSV and other gradients) change hue noticeably.
        /// These DEs are not strict distance bounds either, so a few silhouette
        /// pixels can land on a neighbouring surface. Clamped to [1, 2]. Not User Bulb or Coquaternion
        /// (their DEs are not distance bounds: holes) or Kleinian (slower there;
        /// see KleinianDeFactor).</summary>
        public double MarchRelaxation { get; set; } = 1.0;

        // ── UserBulb: user-supplied 3D iteration step rendered Mandelbulb-style.
        // Source is C# expression body of: Vec3 Step(Vec3 z, Vec3 c, int n).
        public string? UserBulbSource { get; set; }
        public string? UserBulbName { get; set; }
        public int UserBulbIterations { get; set; } = 8;
        public double UserBulbBailout { get; set; } = 16.0;      // |z| escape threshold
        public double UserBulbCameraDistance { get; set; } = 3.0;
        public double UserBulbCameraTheta { get; set; } = Math.PI * 0.25;
        public double UserBulbCameraPhi { get; set; } = Math.PI * 0.35;
        // #2307 — the dialog's light direction is Light 1 of the Lighting & FX block (see the
        // 3-light block below for why these are [JsonIgnore] aliases).
        [JsonIgnore] public double UserBulbLightTheta { get => Lighting.Light1.Theta; set { var l = Lighting; l.Light1.Theta = value; Lighting = l; } }
        [JsonIgnore] public double UserBulbLightPhi { get => Lighting.Light1.Phi; set { var l = Lighting; l.Light1.Phi = value; Lighting = l; } }
        public int UserBulbMaxSteps { get; set; } = 96;
        public double UserBulbEpsilon { get; set; } = 0.0015;
        /// <summary>Finite-diff perturbation magnitude for numerical Jacobian DE.</summary>
        public double UserBulbJacobianH { get; set; } = 1e-4;
        /// <summary>Radius of bounding sphere around fractal target. Rays that miss this sphere
        /// skip raymarching entirely. Set large enough to enclose any feature; 2.5 covers all
        /// standard bulbs/Mandelboxes.</summary>
        public double UserBulbCullRadius { get; set; } = 2.5;
        /// <summary>Per-iteration linear scale factor for the scalar KIFS/Mandelbox
        /// distance estimator. When &gt; 0 the DE uses a running-derivative
        /// (dr *= |scale| each iteration, DE = |z|/dr) instead of the numerical
        /// Jacobian — correct for fold+rotation IFS maps whose folds have
        /// discontinuities the finite-difference Jacobian cannot handle. 0 =
        /// disabled (use the selected DE mode). The user declares this because it
        /// cannot be inferred from arbitrary chain source.</summary>
        public double UserBulbKifsScale { get; set; }
        /// <summary>DE mode: Auto picks analytic when source matches a known power map and
        /// a probe validates within tolerance; Analytic forces analytic (mis-detect = wrong
        /// surface); Numerical forces numerical Jacobian.</summary>
        public UserBulbDEModeKind UserBulbDEMode { get; set; } = UserBulbDEModeKind.Auto;
        /// <summary>#280 — global multiplier on the NonEscaping DE result (the
        /// forum "DEMultiplier" / "FudgeFactor"). &lt;1 pulls the surface in to
        /// suppress overstepping on pointy features; the reference default is
        /// 0.5. Only consulted when <see cref="UserBulbDEMode"/> is NonEscaping.</summary>
        public double UserBulbNonEscDEMultiplier { get; set; } = 0.5;
        /// <summary>#280 — component whose magnitude triggers the NonEscaping
        /// stability clamp (0 = x, 1 = y, 2 = z). This is a numeric-overflow
        /// guard, NOT an escape test: the orbit is bounded, but the hyperbolic
        /// terms (cosh/sinh) can overflow to non-finite before the iteration cap.
        /// The reference frag clamps on y (or z in the elevation-swapped port).</summary>
        public int UserBulbNonEscStabilityAxis { get; set; } = 1;
        /// <summary>#280 — magnitude threshold for the NonEscaping stability
        /// clamp on <see cref="UserBulbNonEscStabilityAxis"/>. Reference: 8. #2228 — 0 = no
        /// clamp (for maps that only need <see cref="UserBulbNonEscBailout"/>, or neither).</summary>
        public double UserBulbNonEscStabilityLimit { get; set; } = 8.0;
        /// <summary>#2228 — NonEscaping: stop the orbit once |z| passes this, after the step's
        /// distance candidate has been taken (the running-minimum estimators of the box-fold
        /// family do this). 0 = off, which is how the estimator worked before.</summary>
        public double UserBulbNonEscBailout { get; set; }
        /// <summary>#2231 — NonEscaping: take the distance once, from the last step, instead of the
        /// smallest over the orbit. Escape-time and KIFS estimators (0.5*log(r)*r/dr,
        /// length(z)/dr) are of this kind. Off is how the estimator worked before.</summary>
        public bool UserBulbNonEscDistanceAtEnd { get; set; }
        /// <summary>#281 — optional user-authored NonEscaping DE body. A Sandbox
        /// DSL scalar expression evaluated once per iteration that returns the
        /// new running derivative bound <c>dr</c>. In scope: the pre-step orbit
        /// point <c>z</c>, the constant <c>c</c>, iteration <c>n</c>, animation
        /// <c>t</c>, the named params, and the previous <c>dr</c> / <c>de</c>.
        /// The runner owns the accumulation <c>de = min(de, 1/dr)</c> and the
        /// final <c>DEMultiplier · de</c>. Null/empty → the runner falls back to
        /// the numerical two-trajectory tangent estimate (#280). Only consulted
        /// when <see cref="UserBulbDEMode"/> is NonEscaping and axis mode is
        /// Vec3. See Docs/Technical/NonEscaping-DE-DevPlan.md.</summary>
        public string? UserBulbDeBody { get; set; }
        /// <summary>#2228 — optional user-authored NonEscaping distance body: a Sandbox DSL
        /// scalar expression evaluated once per iteration that returns this iteration's distance
        /// candidate, of which the runner keeps the smallest. In scope: the post-step point
        /// <c>z</c>, the pre-step point <c>zPre</c>, <c>c</c>, <c>n</c>, <c>t</c>, the named
        /// params, this iteration's <c>dr</c>, the smallest candidate so far <c>de</c>, and
        /// <c>offset</c>. Null/empty → <c>1/dr</c>, as before.</summary>
        public string? UserBulbDistanceBody { get; set; }
        /// <summary>Enable identity-blit cache when scene+camera unchanged between renders.</summary>
        public bool UserBulbTemporalReuse { get; set; } = true;
        /// <summary>Render backend. GPU mode requires source pass UserBulbIlgpuTranslator
        /// validation; otherwise falls back to CPU.</summary>
        public UserBulbBackendKind UserBulbBackend { get; set; } = UserBulbBackendKind.CPU;
        /// <summary>Algebra mode: Vec3 (3D triplex) or Quat (4D Hamilton). Affects step signature.</summary>
        public UserBulbAxisModeKind UserBulbAxisMode { get; set; } = UserBulbAxisModeKind.Vec3;
        /// <summary>Step-function compiler. Sandbox = restricted DSL (no BCL,
        /// shareable; Vec3 + Quat, CPU + GPU) — the default since #27 Phase 2c.
        /// Roslyn = full C# body; the Sandbox path falls back to it for a
        /// trusted origin when a body has no DSL form.</summary>
        public UserBulbCompilerKind UserBulbCompiler { get; set; } = UserBulbCompilerKind.Sandbox;
        /// <summary>#27 Phase 0 — trust provenance of the user-code source
        /// (UserEquationSource / UserBulbSource) carried by this params object.
        /// Gates the raw-C# Roslyn compile: ExternalFile (loaded from a shared
        /// region/scene file) is refused under the default security policy.
        /// [JsonIgnore] so a hostile file cannot forge a trusted value —
        /// deserialized params default to Interactive, and disk-load boundaries
        /// stamp ExternalFile explicitly. Carried by Clone.</summary>
        [JsonIgnore]
        public UserCodeOrigin UserCodeOrigin { get; set; } = UserCodeOrigin.Interactive;
        /// <summary>W component of 4D slice plane (Quat mode only). c.W = this value.</summary>
        public double UserBulbQuatSliceW { get; set; } = 0.0;
        /// <summary>Named scalar params exposed in compiled step source. Live-tweakable.</summary>
        public List<UserBulbParam> UserBulbParams { get; set; } = new();
        /// <summary>Animation time global. Exposed inside user step as 'double t'.</summary>
        public double UserBulbTime { get; set; } = 0.0;
        /// <summary>Julia mode: hold c constant at UserBulbJuliaC; perturb initial z for Jacobian.</summary>
        public bool UserBulbJuliaMode { get; set; } = false;
        public double UserBulbJuliaCX { get; set; } = -0.2;
        public double UserBulbJuliaCY { get; set; } = 0.4;
        public double UserBulbJuliaCZ { get; set; } = 0.0;
        public double UserBulbJuliaCW { get; set; } = 0.0;
        /// <summary>Scalar driver feeding ColorMap.Map. Defaults to StepDepth (existing behavior).</summary>
        public BulbColorDriver UserBulbColorDriver { get; set; } = BulbColorDriver.StepDepth;
        public double UserBulbOrbitTrapX { get; set; } = 0.0;
        public double UserBulbOrbitTrapY { get; set; } = 0.0;
        public double UserBulbOrbitTrapZ { get; set; } = 0.0;
        public int UserBulbIterComponentAxis { get; set; } = 0; // 0=X, 1=Y, 2=Z
        // ── 3-light shading ───
        // #2307 — the User Bulb dialog's lights, shadow and sky edit the Lighting & FX block
        // directly: these are aliases of Lighting, the one copy the renderer reads (since Phase
        // 1c it ignored the old separate fields, so the dialog knobs changed nothing). They are
        // [JsonIgnore]: Lighting is saved, and the old fields in existing files held values that
        // never rendered, so loading them must not move the lights. Kept as properties for the
        // dialog, the light-compass drag (#84) and the #1313 --param keys.
        [JsonIgnore] public double UserBulbLight1Intensity { get => Lighting.Light1.Intensity; set { var l = Lighting; l.Light1.Intensity = value; Lighting = l; } }
        [JsonIgnore] public uint UserBulbLight1Color { get => Lighting.Light1.Color; set { var l = Lighting; l.Light1.Color = value; Lighting = l; } }
        [JsonIgnore] public double UserBulbLight2Theta { get => Lighting.Light2.Theta; set { var l = Lighting; l.Light2.Theta = value; Lighting = l; } }
        [JsonIgnore] public double UserBulbLight2Phi { get => Lighting.Light2.Phi; set { var l = Lighting; l.Light2.Phi = value; Lighting = l; } }
        [JsonIgnore] public double UserBulbLight2Intensity { get => Lighting.Light2.Intensity; set { var l = Lighting; l.Light2.Intensity = value; Lighting = l; } }
        [JsonIgnore] public uint UserBulbLight2Color { get => Lighting.Light2.Color; set { var l = Lighting; l.Light2.Color = value; Lighting = l; } }
        [JsonIgnore] public double UserBulbLight3Theta { get => Lighting.Light3.Theta; set { var l = Lighting; l.Light3.Theta = value; Lighting = l; } }
        [JsonIgnore] public double UserBulbLight3Phi { get => Lighting.Light3.Phi; set { var l = Lighting; l.Light3.Phi = value; Lighting = l; } }
        [JsonIgnore] public double UserBulbLight3Intensity { get => Lighting.Light3.Intensity; set { var l = Lighting; l.Light3.Intensity = value; Lighting = l; } }
        [JsonIgnore] public uint UserBulbLight3Color { get => Lighting.Light3.Color; set { var l = Lighting; l.Light3.Color = value; Lighting = l; } }
        /// <summary>#2307 — the shadow penumbra constant k of the Lighting &amp; FX block
        /// (<see cref="LightingFxData.ShadowSoftK"/>: higher = harder edges; shadows need
        /// Lighting's shadow steps on).</summary>
        [JsonIgnore] public double UserBulbShadowSoft { get => Lighting.ShadowSoftK; set { var l = Lighting; l.ShadowSoftK = value; Lighting = l; } }
        public int UserBulbAOSamples { get; set; } = 0;
        public double UserBulbAOStrength { get; set; } = 0.4;
        public double UserBulbFogDensity { get; set; } = 0.0;
        // #2307 — the sky gradient of the Lighting & FX block.
        [JsonIgnore] public uint UserBulbBgTopColor { get => Lighting.BgTopColor; set { var l = Lighting; l.BgTopColor = value; Lighting = l; } }
        [JsonIgnore] public uint UserBulbBgBottomColor { get => Lighting.BgBottomColor; set { var l = Lighting; l.BgBottomColor = value; Lighting = l; } }
        // ── Camera / view ───
        public double UserBulbFovDegrees { get; set; } = 60.0;
        public double UserBulbDoFAperture { get; set; } = 0.0; // 0 = off
        public double UserBulbDoFFocusDist { get; set; } = 3.0;
        public int UserBulbDoFSamples { get; set; } = 8;
        public bool UserBulbClipPlaneEnabled { get; set; } = false;
        public double UserBulbClipPlaneNX { get; set; } = 0.0;
        public double UserBulbClipPlaneNY { get; set; } = 1.0;
        public double UserBulbClipPlaneNZ { get; set; } = 0.0;
        public double UserBulbClipPlaneD { get; set; } = 0.0;
        public int UserBulbSuperSample { get; set; } = 1; // 1, 2, 4

        /// <summary>P2 — per-raymarcher low-res interactive preview scale factor.
        /// 0.5 = render at half-res, upscale nearest. 1.0 = legacy full-res (no
        /// preview path). Range clamped at [0.25, 1.0] by callers. Each
        /// raymarcher checks its own <c>LowResPreview</c> flag before honouring
        /// this knob — flag off = bit-identical legacy regardless of value.</summary>
        public double LowResPreviewScale { get; set; } = 0.5;

        /// <summary>Optional chain of named-output steps. When non-empty, replaces
        /// UserBulbSource. Final z = last step's return value.</summary>
        public List<UserBulbChainStep> UserBulbChain { get; set; } = new();

        /// <summary>
        /// Shared lighting + post-FX parameters consumed by every 3D raymarcher.
        /// Replaces per-fractal duplicates (Bulb*Light*, UserBulb*Light*, etc.)
        /// going forward. Defaults reproduce the pre-Phase-1 single-light look
        /// so renders are pixel-identical until a calculator opts in.
        /// </summary>
        public LightingFxData Lighting { get; set; } = LightingFxData.CreateDefault();

        // ── Interior alpha (2D) — issue #96 ──────────────────────────────────
        // Global opacity of the in-set (interior) region for 2D escape-time
        // fractals. Applies to the whole in-set region regardless of theme; a
        // per-theme interior alpha (color theme editor) is a planned follow-up.

        /// <summary>Global opacity of the in-set (interior) region, 0..255.
        /// 255 = opaque (legacy, pixel-identical). Below 255 the interior turns
        /// translucent and composites over <see cref="Interior2DBackground"/>.
        /// Scales any alpha a theme already authored (interior-aware maps emit
        /// opaque today, so this sets it). Currently honoured on the canonical
        /// Mandelbrot path only.</summary>
        public int InteriorAlpha { get; set; } = 255;

        /// <summary>Escape radius (|z| bailout) for the DSL escape-time paths —
        /// the User Equation interpreter, the Sandbox type, and CalcGen
        /// Generate/Hot-Load. 0 = auto: each path keeps its legacy default
        /// (interpreter |z|² = 1024, i.e. r = 32; CalcGen r = 512). A value &gt; 0
        /// overrides all three (interpreter squares it for the |z|² test). Larger
        /// r suits slow-escaping transcendental maps (log/sin) and reduces smooth-
        /// colour banding; smaller r suits fast or near-convergent maps. #541.</summary>
        public double EscapeRadius { get; set; } = 0.0;

        /// <summary>#583 — colour IN-SET (non-escaping) pixels of the User-Equation
        /// path by their accumulated orbit state instead of a flat interior fill.
        /// Only affects orbit-aware themes (Orbit Trap / Stripe / TIA), which
        /// sample the orbit every iteration; for those, bounded pixels get the
        /// same trap / stripe colour the exterior does (Fragmentarium-style all-
        /// pixel orbit colouring). Non-orbit themes are unaffected. Default false
        /// ⇒ byte-identical flat interior.</summary>
        public bool UserEquationColorInterior { get; set; } = false;

        /// <summary>Background composited behind translucent 2D pixels.
        /// Checkerboard (default) preserves the F10.5 see-through look; Solid /
        /// Gradient paint a colour backdrop; Transparent keeps straight alpha
        /// for export.</summary>
        public Interior2DBackgroundMode Interior2DBackground { get; set; }
            = Interior2DBackgroundMode.Checkerboard;

        /// <summary>Top colour of the Gradient background and the fill of the
        /// Solid background (packed 0xAARRGGBB).</summary>
        public uint Interior2DBgTop { get; set; } = 0xFF202040u;

        /// <summary>Bottom (horizon) colour of the Gradient background
        /// (packed 0xAARRGGBB).</summary>
        public uint Interior2DBgBottom { get; set; } = 0xFF101020u;

        /// <summary>Path to the image used when
        /// <see cref="Interior2DBackground"/> is <c>Image</c>. Stretched to fill
        /// the viewport; shows through translucent interior AND colour-stop
        /// pixels. Null/empty falls back to a flat fill.</summary>
        public string? Interior2DBgImagePath { get; set; }

        public FractalParameters Clone()
        {
            return new FractalParameters
            {
                JuliaC = JuliaC,
                EscapeIterationScale = EscapeIterationScale,
                BlaTolerance = BlaTolerance,
                AdaptiveAa = AdaptiveAa,                         // #1344
                SolidRegionSkip = SolidRegionSkip,               // #1343
                SolidRegionAuto = SolidRegionAuto,               // #1394
                DeepLa = DeepLa,                                 // #1629
                AdaptiveAaThreshold = AdaptiveAaThreshold,
                AdaptiveAaTolerance = AdaptiveAaTolerance,
                AdaptiveAaDistanceSkip = AdaptiveAaDistanceSkip,     // #1981 part 2
                AdaptiveAaDistanceMinPx = AdaptiveAaDistanceMinPx,
                FaithfulImplosion = FaithfulImplosion,
                FaithfulImplosionP = FaithfulImplosionP,
                FaithfulImplosionQ = FaithfulImplosionQ,
                FaithfulImplosionApproach = FaithfulImplosionApproach,
                FaithfulImplosionSatellite = FaithfulImplosionSatellite,
                FaithfulImplosionParentP = FaithfulImplosionParentP,
                FaithfulImplosionParentQ = FaithfulImplosionParentQ,
                FaithfulImplosionParentPath = FaithfulImplosionParentPath,
                MultibrotExponent = MultibrotExponent,
                PhoenixP = PhoenixP,
                GlynnC = GlynnC,
                LogisticBurnIn = LogisticBurnIn,
                LogisticSeed = LogisticSeed,
                LyapunovSequence = LyapunovSequence,
                LyapunovWarmup = LyapunovWarmup,
                TranscendentalMap = TranscendentalMap,
                TranscendentalLambdaRe = TranscendentalLambdaRe,
                TranscendentalLambdaIm = TranscendentalLambdaIm,
                TranscendentalBailout = TranscendentalBailout,
                NewtonPolyCoeffs = NewtonPolyCoeffs is null ? null : (Complex[])NewtonPolyCoeffs.Clone(),
                IFSMaps = IFSMaps is null ? null : new List<AffineMap>(IFSMaps),
                UserEquationSource = UserEquationSource,
                UserEquationName = UserEquationName,
                UserEquationRotationDegrees = UserEquationRotationDegrees,
                UserEquationUseCalcGen = UserEquationUseCalcGen,
                UserEquationSkipJacobian = UserEquationSkipJacobian,
                UserEquationSmoothing = UserEquationSmoothing,   // #2127
                UserEquationSamples = UserEquationSamples,   // #2129
                UserEquationRunColour = UserEquationRunColour,
                UserEquationRandomSeed = UserEquationRandomSeed,
                UserEquationPotential = UserEquationPotential,
                UserEquationNewtonRoots = UserEquationNewtonRoots,
                UserEquationSeed = UserEquationSeed,
                UserEquationBailoutCondition = UserEquationBailoutCondition,
                UserEquationBailoutReplacesModulus = UserEquationBailoutReplacesModulus,
                SandboxSource = SandboxSource,
                SandboxName = SandboxName,
                IFSPresetName = IFSPresetName,
                IFSIterations = IFSIterations,
                LSystemPresetName = LSystemPresetName,
                LSystemDepth = LSystemDepth,
                PlasmaRoughness = PlasmaRoughness,
                PlasmaSeed = PlasmaSeed,
                AcidWarpPattern = AcidWarpPattern,
                AcidWarpFrequency = AcidWarpFrequency,
                AcidWarpCenterX = AcidWarpCenterX,
                AcidWarpCenterY = AcidWarpCenterY,
                AcidWarpSeed = AcidWarpSeed,
                AcidWarpWarpStrength = AcidWarpWarpStrength,
                AcidWarpMorph = AcidWarpMorph,
                AcidWarpFlow = AcidWarpFlow,
                AcidWarpTitleCard = AcidWarpTitleCard,
                DomainWarpEnabled = DomainWarpEnabled,
                DomainWarpStrength = DomainWarpStrength,
                DomainWarpFrequency = DomainWarpFrequency,
                FlameMaps = FlameMaps is null ? null : new List<FlameMap>(FlameMaps),
                FlameUserMaps = FlameUserMaps,
                FlameCRe = FlameCRe,
                FlameCIm = FlameCIm,
                FlamePresetName = FlamePresetName,
                FlameIterations = FlameIterations,
                FlameGamma = FlameGamma,
                FlameVibrancy = FlameVibrancy,
                AttractorPresetName = AttractorPresetName,
                AttractorIterations = AttractorIterations,
                AttractorA = AttractorA, AttractorB = AttractorB,
                AttractorC = AttractorC, AttractorD = AttractorD,
                NewtonExponent = NewtonExponent,
                NewtonRelaxation = NewtonRelaxation,
                NovaJuliaMode = NovaJuliaMode,
                NovaZ0 = NovaZ0,
                NovaJuliaC = NovaJuliaC,
                ChaosEarlyOut = ChaosEarlyOut,             // #1980
                ChaosEarlyOutLog10 = ChaosEarlyOutLog10,
                RotationDomainColoring = RotationDomainColoring,   // #1981
                RotationDomainEpsilon = RotationDomainEpsilon,
                RotationDomainBound = RotationDomainBound,
                RotationDomainShadeWidth = RotationDomainShadeWidth,
                RotationDomainColor = RotationDomainColor,
                RotationDomainEdgeColor = RotationDomainEdgeColor,
                RotationDomainChaosColor = RotationDomainChaosColor,
                SecantInitialOffset = SecantInitialOffset,
                SpiderCDecay = SpiderCDecay,
                MagnetConvergence = MagnetConvergence,
                MagnetConvergenceEpsilon = MagnetConvergenceEpsilon,
                BuddhaSamples = BuddhaSamples,
                BuddhaIterLow = BuddhaIterLow,
                BuddhaIterMid = BuddhaIterMid,
                BuddhaIterHigh = BuddhaIterHigh,
                BuddhaMinIter = BuddhaMinIter,
                BuddhaColorMode = BuddhaColorMode,
                BuddhaQualityMode = BuddhaQualityMode,
                BuddhaMetropolis = BuddhaMetropolis,
                BuddhaProgressive = BuddhaProgressive,
                BuddhaSeed = BuddhaSeed,
                BuddhaZoomCompensation = BuddhaZoomCompensation,
                BuddhaScaleSamplesWithWindow = BuddhaScaleSamplesWithWindow,
                DualBuddhaCSeedX = DualBuddhaCSeedX,
                DualBuddhaCSeedY = DualBuddhaCSeedY,
                DualBuddhaMinIter = DualBuddhaMinIter,
                DualBuddhaComposite = DualBuddhaComposite,
                DualBuddhaColorZ = DualBuddhaColorZ,
                DualBuddhaColorCB = DualBuddhaColorCB,
                DualBuddhaColorCE = DualBuddhaColorCE,
                DualBuddhaGainZ = DualBuddhaGainZ,
                DualBuddhaGainCB = DualBuddhaGainCB,
                DualBuddhaGainCE = DualBuddhaGainCE,
                DualBuddhaDeposit = DualBuddhaDeposit,
                DualBuddhaNebula = DualBuddhaNebula,
                DualBuddhaAnti = DualBuddhaAnti,
                MandelboxScale = MandelboxScale,
                MandelboxFixedRadius = MandelboxFixedRadius,
                MandelboxMinRadius = MandelboxMinRadius,
                MandelboxIterations = MandelboxIterations,
                MandelboxBailout = MandelboxBailout,
                MandelboxCameraDistance = MandelboxCameraDistance,
                MandelboxCameraTheta = MandelboxCameraTheta,
                MandelboxCameraPhi = MandelboxCameraPhi,
                MandelboxLightTheta = MandelboxLightTheta,
                MandelboxLightPhi = MandelboxLightPhi,
                MandelboxMaxSteps = MandelboxMaxSteps,
                MandelboxEpsilon = MandelboxEpsilon,
                AmazingOctaScale = AmazingOctaScale,   // #2229
                AmazingOctaFold = AmazingOctaFold,
                AmazingOctaInversionRadius = AmazingOctaInversionRadius,
                AmazingOctaInnerRadius = AmazingOctaInnerRadius,
                AmazingOctaShellRadius = AmazingOctaShellRadius,
                AmazingOctaIterations = AmazingOctaIterations,
                AmazingOctaBailout = AmazingOctaBailout,
                AmazingOctaDeMultiplier = AmazingOctaDeMultiplier,
                AmazingOctaStepRule = AmazingOctaStepRule,
                AmazingOctaJulia = AmazingOctaJulia,
                AmazingOctaJuliaX = AmazingOctaJuliaX,
                AmazingOctaJuliaY = AmazingOctaJuliaY,
                AmazingOctaJuliaZ = AmazingOctaJuliaZ,
                AmazingOctaColorSource = AmazingOctaColorSource,
                AmazingOctaColorIterations = AmazingOctaColorIterations,
                AmazingOctaCameraDistance = AmazingOctaCameraDistance,
                AmazingOctaCameraTheta = AmazingOctaCameraTheta,
                AmazingOctaCameraPhi = AmazingOctaCameraPhi,
                AmazingOctaLightTheta = AmazingOctaLightTheta,
                AmazingOctaLightPhi = AmazingOctaLightPhi,
                AmazingOctaMaxSteps = AmazingOctaMaxSteps,
                AmazingOctaEpsilon = AmazingOctaEpsilon,
                KifsFold = KifsFold,
                KifsIterations = KifsIterations,
                KifsScale = KifsScale,
                KifsOffsetX = KifsOffsetX,
                KifsOffsetY = KifsOffsetY,
                KifsOffsetZ = KifsOffsetZ,
                KifsBailout = KifsBailout,
                KifsCameraDistance = KifsCameraDistance,
                KifsCameraTheta = KifsCameraTheta,
                KifsCameraPhi = KifsCameraPhi,
                KifsLightTheta = KifsLightTheta,
                KifsLightPhi = KifsLightPhi,
                KifsMaxSteps = KifsMaxSteps,
                KifsEpsilon = KifsEpsilon,
                QJuliaCX = QJuliaCX,
                QJuliaCY = QJuliaCY,
                QJuliaCZ = QJuliaCZ,
                QJuliaCW = QJuliaCW,
                QJuliaSliceW = QJuliaSliceW,
                QJuliaIterations = QJuliaIterations,
                QJuliaBailout = QJuliaBailout,
                QJuliaCameraDistance = QJuliaCameraDistance,
                QJuliaCameraTheta = QJuliaCameraTheta,
                QJuliaCameraPhi = QJuliaCameraPhi,
                QJuliaLightTheta = QJuliaLightTheta,
                QJuliaLightPhi = QJuliaLightPhi,
                QJuliaMaxSteps = QJuliaMaxSteps,
                QJuliaEpsilon = QJuliaEpsilon,
                QMandelSliceW = QMandelSliceW,
                QMandelSliceZ = QMandelSliceZ,
                QMandelIterations = QMandelIterations,
                QMandelBailout = QMandelBailout,
                QMandelCameraDistance = QMandelCameraDistance,
                QMandelCameraTheta = QMandelCameraTheta,
                QMandelCameraPhi = QMandelCameraPhi,
                QMandelLightTheta = QMandelLightTheta,
                QMandelLightPhi = QMandelLightPhi,
                QMandelMaxSteps = QMandelMaxSteps,
                QMandelEpsilon = QMandelEpsilon,
                QMandelDualOrbitColor = QMandelDualOrbitColor,
                QMandelDualSeedX = QMandelDualSeedX,
                QMandelDualSeedY = QMandelDualSeedY,
                QMandelDualSeedZ = QMandelDualSeedZ,
                Relief2DEnabled = Relief2DEnabled,
                Relief2DHeightScale = Relief2DHeightScale,
                Relief2DLightAzimuthDeg = Relief2DLightAzimuthDeg,
                Relief2DLightElevationDeg = Relief2DLightElevationDeg,
                Relief2DShadowStrength = Relief2DShadowStrength,
                Relief2DStrength = Relief2DStrength,
                Relief2DAbsolute = Relief2DAbsolute,
                Relief2DRaymarch = Relief2DRaymarch,
                Relief2DCameraAzimuthDeg = Relief2DCameraAzimuthDeg,
                Relief2DCameraElevationDeg = Relief2DCameraElevationDeg,
                Relief2DCameraFovDeg = Relief2DCameraFovDeg,
                Relief2DDofApertureRadius = Relief2DDofApertureRadius,
                Relief2DDofFocusDistance = Relief2DDofFocusDistance,
                Relief2DCameraExposureEv = Relief2DCameraExposureEv,
                Relief2DDenoiseIterations = Relief2DDenoiseIterations,
                Relief2DDenoiseColorSigma = Relief2DDenoiseColorSigma,
                Relief2DDenoiseNormalSigma = Relief2DDenoiseNormalSigma,
                Relief2DDenoiseDepthSigma = Relief2DDenoiseDepthSigma,
                Relief2DDenoiseTemporal = Relief2DDenoiseTemporal,
                Relief2DDenoiseTemporalFeedback = Relief2DDenoiseTemporalFeedback,
                Relief2DDenoiseVarianceScale = Relief2DDenoiseVarianceScale,
                Relief2DDenoiseAdaptiveSupersample = Relief2DDenoiseAdaptiveSupersample,
                Relief2DDenoiseSimd = Relief2DDenoiseSimd,
                Relief2DMotionBlurStrength = Relief2DMotionBlurStrength,
                Relief2DMotionBlurSamples = Relief2DMotionBlurSamples,
                Relief2DRelight = Relief2DRelight,
                Relief2DRelightDiffuseGain = Relief2DRelightDiffuseGain,
                Relief2DRelightSpecularGain = Relief2DRelightSpecularGain,
                Relief2DRelightAoStrength = Relief2DRelightAoStrength,
                Relief2DRelightAmbient = Relief2DRelightAmbient,
                Relief2DRelightDiffuseTint = Relief2DRelightDiffuseTint,
                Relief2DRelightSpecularTint = Relief2DRelightSpecularTint,
                Relief2DCameraZoom = Relief2DCameraZoom,
                Relief2DCameraTargetX = Relief2DCameraTargetX,
                Relief2DCameraTargetY = Relief2DCameraTargetY,
                Relief2DCameraTargetZ = Relief2DCameraTargetZ,
                Relief2DCameraRoll = Relief2DCameraRoll,
                Relief2DCameraOrthographic = Relief2DCameraOrthographic,
                Relief2DSupersample = Relief2DSupersample,
                Relief2DHeightCurve = Relief2DHeightCurve,
                Relief2DHeightSource = Relief2DHeightSource,
                Relief2DHeightBlend = Relief2DHeightBlend,
                Relief2DDistanceFalloff = Relief2DDistanceFalloff,
                Relief2DTerraceRamp = Relief2DTerraceRamp,
                Relief2DPhysicalField = Relief2DPhysicalField,
                Relief2DPhysicalAutoLimits = Relief2DPhysicalAutoLimits,
                Relief2DPhysicalMin = Relief2DPhysicalMin,
                Relief2DPhysicalMax = Relief2DPhysicalMax,
                Relief2DPhysicalInvert = Relief2DPhysicalInvert,
                Relief2DDetailGain = Relief2DDetailGain,
                Relief2DDetailRadius = Relief2DDetailRadius,
                Relief2DHeightGamma = Relief2DHeightGamma,
                Relief2DHeightMode = Relief2DHeightMode,
                Relief2DHeightRef = Relief2DHeightRef,
                Relief2DHeightBaseline = Relief2DHeightBaseline,
                Relief2DDetailAnchor = Relief2DDetailAnchor,
                Relief2DTrueHeight = Relief2DTrueHeight,
                Relief2DTerrainSmoothing = Relief2DTerrainSmoothing,
                Relief2DCanonicalField = Relief2DCanonicalField,
                Relief2DBicubicHeight = Relief2DBicubicHeight,
                Relief2DGroundPlane = Relief2DGroundPlane,
                Relief2DAutoShade = Relief2DAutoShade,
                Relief2DAutoShadeKeepExplicitZeros = Relief2DAutoShadeKeepExplicitZeros,
                Relief2DEdgeFade = Relief2DEdgeFade,
                // #510 — froxel (frustum-voxel) volumetrics fields were omitted from Clone,
                // so a cloned params (region/preset/scene snapshot, batch copy) silently
                // dropped froxel fog + its temporal settings.
                Relief2DFroxelVolumetrics = Relief2DFroxelVolumetrics,
                Relief2DFroxelTemporal = Relief2DFroxelTemporal,
                Relief2DFroxelTemporalFeedback = Relief2DFroxelTemporalFeedback,
                Relief2DFroxelReproject = Relief2DFroxelReproject,
                Relief2DFroxelQuality = Relief2DFroxelQuality,
                Relief2DHiResField = Relief2DHiResField,
                Relief2DFieldFloor = Relief2DFieldFloor,
                Relief2DSettleDetail = Relief2DSettleDetail,
                Relief2DFarDetail = Relief2DFarDetail,
                Relief2DGpuRaymarch = Relief2DGpuRaymarch,
                Relief2DEmptySkip = Relief2DEmptySkip,
                Relief2DIsolate = Relief2DIsolate,
                Relief2DIsolateByDetail = Relief2DIsolateByDetail,
                Relief2DDetailThreshold = Relief2DDetailThreshold,
                Relief2DIsolateByColor = Relief2DIsolateByColor,
                Relief2DDropColorsCsv = Relief2DDropColorsCsv,
                Relief2DColorTolerance = Relief2DColorTolerance,
                Relief2DMeshHeight = Relief2DMeshHeight,
                Relief2DMeshSmoothing = Relief2DMeshSmoothing,
                Relief2DMeshGrid = Relief2DMeshGrid,
                Relief2DMeshMaxMB = Relief2DMeshMaxMB,
                Relief2DMeshUnderside = Relief2DMeshUnderside,
                ApollonianDepth = ApollonianDepth,
                ApollonianMinPixelRadius = ApollonianMinPixelRadius,
                ApollonianColorByDepth = ApollonianColorByDepth,
                ApollonianRelief = ApollonianRelief,
                DlaParticles = DlaParticles,
                DlaSeed = DlaSeed,
                RandomTileCount = RandomTileCount,
                RandomTileSizeExponent = RandomTileSizeExponent,
                RandomTileSeed = RandomTileSeed,
                RandomTileGap = RandomTileGap,
                RandomTileMinPixelRadius = RandomTileMinPixelRadius,
                RandomTileColorByIndex = RandomTileColorByIndex,
                RandomTileRelief = RandomTileRelief,
                RandomTileShape = RandomTileShape,
                BilliardGeometry = BilliardGeometry,
                BilliardDiskCount = BilliardDiskCount,
                BilliardDiskRadius = BilliardDiskRadius,
                BilliardSeparation = BilliardSeparation,
                BilliardMaxBounces = BilliardMaxBounces,
                BilliardGateCount = BilliardGateCount,
                BilliardSeed = BilliardSeed,
                BilliardLaunchMode = BilliardLaunchMode,
                BilliardGateMode = BilliardGateMode,
                BilliardMuteMisses = BilliardMuteMisses,
                BilliardCustomDisks = BilliardCustomDisks,
                MathPlaneScene = MathPlaneScene,
                MathPlaneMapMode = MathPlaneMapMode,
                MathPlaneM11 = MathPlaneM11,
                MathPlaneM12 = MathPlaneM12,
                MathPlaneM21 = MathPlaneM21,
                MathPlaneM22 = MathPlaneM22,
                MathPlaneT = MathPlaneT,
                MathPlaneInterpolation = MathPlaneInterpolation,
                MathPlaneCRe = MathPlaneCRe,
                MathPlaneCIm = MathPlaneCIm,
                MathPlaneBackdrop = MathPlaneBackdrop,
                MathPlaneScriptTime = MathPlaneScriptTime,
                CameraTargetX = CameraTargetX,   // #2077
                CameraTargetY = CameraTargetY,
                CameraTargetZ = CameraTargetZ,
                CameraRoll = CameraRoll,
                CameraFovDegrees = CameraFovDegrees,
                CameraAdaptiveDetail = CameraAdaptiveDetail,
                CameraDetailDistance = CameraDetailDistance,
                MathPlane3DScene = MathPlane3DScene,
                MathPlane3DCameraDistance = MathPlane3DCameraDistance,
                MathPlane3DCameraTheta = MathPlane3DCameraTheta,
                MathPlane3DCameraPhi = MathPlane3DCameraPhi,
                MathPlane3DTargetX = MathPlane3DTargetX,
                MathPlane3DTargetY = MathPlane3DTargetY,
                MathPlane3DTargetZ = MathPlane3DTargetZ,
                MathPlane3DMapOn = MathPlane3DMapOn,
                MathPlane3DM11 = MathPlane3DM11,
                MathPlane3DM12 = MathPlane3DM12,
                MathPlane3DM13 = MathPlane3DM13,
                MathPlane3DM21 = MathPlane3DM21,
                MathPlane3DM22 = MathPlane3DM22,
                MathPlane3DM23 = MathPlane3DM23,
                MathPlane3DM31 = MathPlane3DM31,
                MathPlane3DM32 = MathPlane3DM32,
                MathPlane3DM33 = MathPlane3DM33,
                MathPlane3DT = MathPlane3DT,
                MathPlane3DInterpolation = MathPlane3DInterpolation,
                MathPlane3DScriptTime = MathPlane3DScriptTime,
                BlackHoleLayout = BlackHoleLayout,
                BlackHoleMass1 = BlackHoleMass1,
                BlackHoleMass2 = BlackHoleMass2,
                BlackHoleSeparation = BlackHoleSeparation,
                BlackHoleCustom = BlackHoleCustom,
                BlackHoleLensSource = BlackHoleLensSource,
                BlackHoleLensCapture = BlackHoleLensCapture,
                BlackHoleCameraDistance = BlackHoleCameraDistance,
                BlackHoleInclination = BlackHoleInclination,
                BlackHoleAzimuth = BlackHoleAzimuth,
                BlackHoleCaptureFraction = BlackHoleCaptureFraction,
                BlackHoleTolerance = BlackHoleTolerance,
                BlackHoleMaxSteps = BlackHoleMaxSteps,
                BlackHoleChannel = BlackHoleChannel,
                BlackHoleShadeFates = BlackHoleShadeFates,
                BlackHoleChannelScale = BlackHoleChannelScale,
                BlackHoleProjection = BlackHoleProjection,
                BlackHoleSky = BlackHoleSky,
                BlackHoleSkyDivisions = BlackHoleSkyDivisions,
                BlackHoleSkySeed = BlackHoleSkySeed,
                BlackHoleSkyRotation = BlackHoleSkyRotation,
                BlackHoleSolidBlocks = BlackHoleSolidBlocks,
                BlackHoleGpuPrecision = BlackHoleGpuPrecision,
                BlackHoleDdEdges = BlackHoleDdEdges,
                HenonHeilesEnergy = HenonHeilesEnergy,
                HenonHeilesView = HenonHeilesView,
                HenonHeilesLaunch = HenonHeilesLaunch,
                HenonHeilesLaunchAngle = HenonHeilesLaunchAngle,
                HenonHeilesChannel = HenonHeilesChannel,
                HenonHeilesChannelScale = HenonHeilesChannelScale,
                HenonHeilesMaxTime = HenonHeilesMaxTime,
                HenonHeilesTolerance = HenonHeilesTolerance,
                HenonHeilesGpuPrecision = HenonHeilesGpuPrecision,
                HenonHeilesShadeExits = HenonHeilesShadeExits,
                HenonHeilesSolidBlocks = HenonHeilesSolidBlocks,
                ThreeBodyView = ThreeBodyView,
                ThreeBodyMassRatio = ThreeBodyMassRatio,
                ThreeBodyJacobi = ThreeBodyJacobi,
                ThreeBodyLaunch = ThreeBodyLaunch,
                ThreeBodyLaunchAngle = ThreeBodyLaunchAngle,
                ThreeBodyCrashRadius = ThreeBodyCrashRadius,
                ThreeBodyEscapeRadius = ThreeBodyEscapeRadius,
                ThreeBodyMaxTime = ThreeBodyMaxTime,
                ThreeBodyTolerance = ThreeBodyTolerance,
                ThreeBodyNewtonIterations = ThreeBodyNewtonIterations,
                ThreeBodyGpuPrecision = ThreeBodyGpuPrecision,
                MagBhView = MagBhView,
                MagBhField = MagBhField,
                MagBhBranch = MagBhBranch,
                MagBhEnergy = MagBhEnergy,
                MagBhAngularMomentum = MagBhAngularMomentum,
                MagBhLaunchAngle = MagBhLaunchAngle,
                MagBhEscapeHeight = MagBhEscapeHeight,
                MagBhMaxTime = MagBhMaxTime,
                MagBhTolerance = MagBhTolerance,
                MagBhGpuPrecision = MagBhGpuPrecision,
                SpinBinMassRatio = SpinBinMassRatio,
                SpinBinChi1 = SpinBinChi1,
                SpinBinChi2 = SpinBinChi2,
                SpinBinPhi1 = SpinBinPhi1,
                SpinBinPhi2 = SpinBinPhi2,
                SpinBinSeparation = SpinBinSeparation,
                SpinBinVelocity = SpinBinVelocity,
                SpinBinRadiationReaction = SpinBinRadiationReaction,
                SpinBinOutcome = SpinBinOutcome,
                SpinBinMergeRadius = SpinBinMergeRadius,
                SpinBinSeparateRadius = SpinBinSeparateRadius,
                SpinBinMaxOrbits = SpinBinMaxOrbits,
                SpinBinTolerance = SpinBinTolerance,
                SpinBinGpuPrecision = SpinBinGpuPrecision,
                MixView = MixView,
                MixUExit = MixUExit,
                MixOmegaDot = MixOmegaDot,
                MixOmega = MixOmega,
                MixAlphaDot = MixAlphaDot,
                MixBetaDot = MixBetaDot,
                MixMaxTime = MixMaxTime,
                MixTolerance = MixTolerance,
                BhRingView = BhRingView,
                BhRingMass = BhRingMass,
                BhRingRadius = BhRingRadius,
                BhRingEnergy = BhRingEnergy,
                BhRingAngularMomentum = BhRingAngularMomentum,
                BhRingVelocityScale = BhRingVelocityScale,
                BhRingOrbits = BhRingOrbits,
                BhRingOrbitTime = BhRingOrbitTime,
                BhRingFateTime = BhRingFateTime,
                BhRingColour = BhRingColour,
                BhRingTolerance = BhRingTolerance,
                UserPotentialSource = UserPotentialSource,
                UserPotentialEnergy = UserPotentialEnergy,
                UserPotentialView = UserPotentialView,
                UserPotentialLaunch = UserPotentialLaunch,
                UserPotentialLaunchAngle = UserPotentialLaunchAngle,
                UserPotentialExitRadius = UserPotentialExitRadius,
                UserPotentialSectors = UserPotentialSectors,
                UserPotentialSectorOffset = UserPotentialSectorOffset,
                UserPotentialExitIf = UserPotentialExitIf,
                UserPotentialRotating = UserPotentialRotating,
                UserPotentialMaxTime = UserPotentialMaxTime,
                UserPotentialTolerance = UserPotentialTolerance,
                UserPotentialMaxStep = UserPotentialMaxStep,
                UserHamSource = UserHamSource,
                UserHamDimension = UserHamDimension,
                UserHamAxisA = UserHamAxisA,
                UserHamAxisB = UserHamAxisB,
                UserHamFixed = UserHamFixed,
                UserHamSolveFor = UserHamSolveFor,
                UserHamSolveSign = UserHamSolveSign,
                UserHamEnergy = UserHamEnergy,
                UserHamExitRadius = UserHamExitRadius,
                UserHamSectors = UserHamSectors,
                UserHamSectorOffset = UserHamSectorOffset,
                UserHamExitIf = UserHamExitIf,
                UserHamMaxTime = UserHamMaxTime,
                UserHamTolerance = UserHamTolerance,
                UserHamMaxStep = UserHamMaxStep,
                UserHamProjectEvery = UserHamProjectEvery,
                UserSysText = UserSysText,
                UserSysP0 = UserSysP0, UserSysP1 = UserSysP1, UserSysP2 = UserSysP2, UserSysP3 = UserSysP3,
                UserSysP4 = UserSysP4, UserSysP5 = UserSysP5, UserSysP6 = UserSysP6, UserSysP7 = UserSysP7,
                UserSysMaxTime = UserSysMaxTime,
                UserSysTolerance = UserSysTolerance,
                UserSysMaxStep = UserSysMaxStep,
                UserSysInitialStep = UserSysInitialStep,
                UserSysStepBudget = UserSysStepBudget,
                UserSysGpuPrecision = UserSysGpuPrecision,
                UserSysLaunchC = UserSysLaunchC,
                UserSysFateColors = UserSysFateColors,
                UserSysNoFateColor = UserSysNoFateColor,
                UserSysColourBy = UserSysColourBy,
                UserSysShadeByTime = UserSysShadeByTime,
                UserSysChannelScale = UserSysChannelScale,
                PhysicsColourBy = PhysicsColourBy, PhysicsShadeFates = PhysicsShadeFates,   // #2262
                PhysicsChannelScale = PhysicsChannelScale, PhysicsAngleState = PhysicsAngleState, PhysicsLyapunovIndex = PhysicsLyapunovIndex,
                PhysicsLagrangianWindow = PhysicsLagrangianWindow, PhysicsLagrangianNorm = PhysicsLagrangianNorm, PhysicsLagrangianPower = PhysicsLagrangianPower,
                PhysicsSolidBlocks = PhysicsSolidBlocks,   // #2049
                CategoryColors = CategoryColors, CategoryColorsFamily = CategoryColorsFamily, CategoryShade = CategoryShade,   // #2267
                BasinField = BasinField, BasinWindow = BasinWindow,   // #2285
                BasinEdge = BasinEdge, BasinEdgeWidth = BasinEdgeWidth, BasinShade = BasinShade, BasinWada = BasinWada,   // #2264
                PrimeBandColors = PrimeBandColors, PeriodColors = PeriodColors,
                UserSysVolumeCenterA = UserSysVolumeCenterA, UserSysVolumeCenterB = UserSysVolumeCenterB, UserSysVolumeCenterC = UserSysVolumeCenterC,
                UserSysVolumeSpanA = UserSysVolumeSpanA, UserSysVolumeSpanB = UserSysVolumeSpanB, UserSysVolumeSpanC = UserSysVolumeSpanC,
                UserSysVolumeGrid = UserSysVolumeGrid,
                UserSysVolumeShow = UserSysVolumeShow,
                UserSysVolumeFate = UserSysVolumeFate,
                UserSysVolumeOpacity = UserSysVolumeOpacity,
                UserSysVolumeSteps = UserSysVolumeSteps,
                UserSysVolumeCameraDistance = UserSysVolumeCameraDistance,
                UserSysVolumeCameraTheta = UserSysVolumeCameraTheta,
                UserSysVolumeCameraPhi = UserSysVolumeCameraPhi,
                MicroLayout = MicroLayout,
                MicroKappaStars = MicroKappaStars,
                MicroKappaSmooth = MicroKappaSmooth,
                MicroShear = MicroShear,
                MicroFieldRadius = MicroFieldRadius,
                MicroSeed = MicroSeed,
                MicroMassFunction = MicroMassFunction,
                MicroMassMin = MicroMassMin,
                MicroRaysPerPixel = MicroRaysPerPixel,
                MicroPad = MicroPad,
                MicroColourScale = MicroColourScale,
                MicroLightCurve = MicroLightCurve,
                MicroTrackX = MicroTrackX,
                MicroTrackY = MicroTrackY,
                MicroTrackAngle = MicroTrackAngle,
                CosmicWebGenerator = CosmicWebGenerator,
                CosmicWebSeed = CosmicWebSeed,
                CosmicWebBoxSize = CosmicWebBoxSize,
                CosmicWebClumps = CosmicWebClumps,
                CosmicWebPlacement = CosmicWebPlacement,
                CosmicWebEta = CosmicWebEta,
                CosmicWebLambda = CosmicWebLambda,
                CosmicWebFirstRatio = CosmicWebFirstRatio,
                CosmicWebTopSize = CosmicWebTopSize,
                CosmicWebLevelMode = CosmicWebLevelMode,
                CosmicWebLevels = CosmicWebLevels,
                CosmicWebPointCap = CosmicWebPointCap,
                CosmicWebPointSize = CosmicWebPointSize,
                CosmicWebDepthFade = CosmicWebDepthFade,
                CosmicWebColour = CosmicWebColour,
                CosmicWebGamma = CosmicWebGamma,
                CosmicWebGrid = CosmicWebGrid,
                CosmicWebSpectralIndex = CosmicWebSpectralIndex,
                CosmicWebSmoothing = CosmicWebSmoothing,
                CosmicWebGrowth = CosmicWebGrowth,
                CosmicWebMeasure = CosmicWebMeasure,
                CosmicWebMeasureSample = CosmicWebMeasureSample,
                CosmicWebDimensionOverlay = CosmicWebDimensionOverlay,
                CosmicWebRender = CosmicWebRender,
                CosmicWebVolumeGrid = CosmicWebVolumeGrid,
                CosmicWebVolumeSmoothing = CosmicWebVolumeSmoothing,
                CosmicWebVolumeOpacity = CosmicWebVolumeOpacity,
                CosmicWebVolumeSteps = CosmicWebVolumeSteps,
                CosmicWebVoronoiNuclei = CosmicWebVoronoiNuclei,
                CosmicWebVoronoiPoints = CosmicWebVoronoiPoints,
                CosmicWebVoronoiField = CosmicWebVoronoiField,
                CosmicWebVoronoiWalls = CosmicWebVoronoiWalls,
                CosmicWebVoronoiFilaments = CosmicWebVoronoiFilaments,
                CosmicWebVoronoiClusters = CosmicWebVoronoiClusters,
                CosmicWebVoronoiThickness = CosmicWebVoronoiThickness,
                CosmicWebVolumeBrightness = CosmicWebVolumeBrightness,
                CosmicWebCameraDistance = CosmicWebCameraDistance,
                CosmicWebCameraTheta = CosmicWebCameraTheta,
                CosmicWebCameraPhi = CosmicWebCameraPhi,
                SlitCascadeChildren = SlitCascadeChildren,
                SlitCascadeRatio = SlitCascadeRatio,
                SlitCascadeDepth = SlitCascadeDepth,
                SlitCascadeSeparation = SlitCascadeSeparation,
                SlitCascadeWidth = SlitCascadeWidth,
                SlitCascadeWavelength = SlitCascadeWavelength,
                SlitCascadeLayout = SlitCascadeLayout,
                SlitCascadeView = SlitCascadeView,
                SlitCascadeDynamicRange = SlitCascadeDynamicRange,
                SlitCascadeQ = SlitCascadeQ,
                SlitCascadeCharge = SlitCascadeCharge,
                SlitCascadeChargePattern = SlitCascadeChargePattern,
                SlitCascadeWhichPath = SlitCascadeWhichPath,
                SlitCascadeWhichPathPattern = SlitCascadeWhichPathPattern,
                SlitCascadeWhichPathLevel = SlitCascadeWhichPathLevel,
                SlitCascadeWhichPathMask = SlitCascadeWhichPathMask,
                SlitCascadeDomainContours = SlitCascadeDomainContours,
                DetectionCount = DetectionCount,
                WhiteLightSamples = WhiteLightSamples,
                SlitCascadeWhiteLight = SlitCascadeWhiteLight,
                TalbotWhiteLight = TalbotWhiteLight,
                TalbotSliceOverlay = TalbotSliceOverlay,
                TalbotSliceZeta = TalbotSliceZeta,
                DetectionSeed = DetectionSeed,
                DetectionDotRadius = DetectionDotRadius,
                DetectionGain = DetectionGain,
                SlitCascadeContourCount = SlitCascadeContourCount,
                TalbotProfile = TalbotProfile,
                TalbotDuty = TalbotDuty,
                TalbotModes = TalbotModes,
                TalbotView = TalbotView,
                TalbotDynamicRange = TalbotDynamicRange,
                TalbotDomainContours = TalbotDomainContours,
                TalbotContourCount = TalbotContourCount,
                BilliardPolygonSides = BilliardPolygonSides,
                BilliardPolygonFill = BilliardPolygonFill,
                BilliardLatticeRotation = BilliardLatticeRotation,
                BilliardRaysSweep = BilliardRaysSweep,
                BilliardRaysCount = BilliardRaysCount,
                BilliardRaysAngleCount = BilliardRaysAngleCount,
                BilliardRaysAngle = BilliardRaysAngle,
                BilliardRaysSpread = BilliardRaysSpread,
                BilliardRaysSourceX = BilliardRaysSourceX,
                BilliardRaysSourceY = BilliardRaysSourceY,
                BilliardRaysSeed = BilliardRaysSeed,
                BilliardRaysMinBounces = BilliardRaysMinBounces,
                BilliardRaysShowDisks = BilliardRaysShowDisks,
                BilliardRaysColorSource = BilliardRaysColorSource,
                BilliardRaysMode = BilliardRaysMode,
                BilliardRaysCrossingWindow = BilliardRaysCrossingWindow,
                BilliardRaysCrossingValue = BilliardRaysCrossingValue,
                BilliardRaysSelfCrossings = BilliardRaysSelfCrossings,
                BilliardRaysDivergenceValue = BilliardRaysDivergenceValue,
                BilliardRaysEscapedColour = BilliardRaysEscapedColour,
                BilliardRaysEscapeRule = BilliardRaysEscapeRule,
                BilliardRaysEscapeDistance = BilliardRaysEscapeDistance,
                BilliardRaysDiskRelief = BilliardRaysDiskRelief,
                BilliardRaysDiskHeight = BilliardRaysDiskHeight,
                BilliardRaysDiskProfile = BilliardRaysDiskProfile,
                BilliardRaysProgress = BilliardRaysProgress,
                PrecisionLowTier = PrecisionLowTier,
                PrecisionHighTier = PrecisionHighTier,
                PrecisionDiffMetric = PrecisionDiffMetric,
                DualOrbitMap = DualOrbitMap,
                DualOrbitField = DualOrbitField,
                DualOrbitCSeedX = DualOrbitCSeedX,
                DualOrbitCSeedY = DualOrbitCSeedY,
                DualOrbitCSeedZ = DualOrbitCSeedZ,
                DualOrbitSZ = DualOrbitSZ,
                DualOrbitCEqualsS = DualOrbitCEqualsS,
                DualOrbitBailout = DualOrbitBailout,
                DualOrbitRatioSpan = DualOrbitRatioSpan,
                DualOrbitLyapunovSpan = DualOrbitLyapunovSpan,
                DualOrbitDivergenceRatio = DualOrbitDivergenceRatio,
                DualOrbitContourDensity = DualOrbitContourDensity,
                DualOrbitDomainGrid = DualOrbitDomainGrid,
                DualOrbitDomainPalette = DualOrbitDomainPalette,
                DualOrbitDomainMarkCuts = DualOrbitDomainMarkCuts,
                DualOrbitLagColors = DualOrbitLagColors,
                DualOrbitTrapShape = DualOrbitTrapShape,
                DualOrbitTrapScale = DualOrbitTrapScale,
                DualOrbitTrapFrame = DualOrbitTrapFrame,
                DualOrbitTrapRotate = DualOrbitTrapRotate,
                DualOrbitTrapScaleByOrbit = DualOrbitTrapScaleByOrbit,
                DualOrbitTrapAngle = DualOrbitTrapAngle,
                DualOrbitSplitHeight = DualOrbitSplitHeight,
                DualOrbitHeightField = DualOrbitHeightField,
                DualOrbitInterferenceK = DualOrbitInterferenceK,
                DualOrbitInterferenceGamma = DualOrbitInterferenceGamma,
                DualOrbitWhichPath = DualOrbitWhichPath,
                DualOrbitAngularMomentum = DualOrbitAngularMomentum,
                DualOrbitWindingMode = DualOrbitWindingMode,
                DualOrbitInterferenceContours = DualOrbitInterferenceContours,
                DualOrbitInterferenceContourCount = DualOrbitInterferenceContourCount,
                DualOrbitInterferencePaths = DualOrbitInterferencePaths,   // #1602
                DualOrbitPathLayout = DualOrbitPathLayout,
                DualOrbitEnsembleN = DualOrbitEnsembleN,
                DualOrbitEnsembleRadius = DualOrbitEnsembleRadius,
                DualOrbitEnsembleSectors = DualOrbitEnsembleSectors,
                DualOrbitUncertaintyLevels = DualOrbitUncertaintyLevels,
                DualOrbitFtleSpan = DualOrbitFtleSpan,
                DualOrbitAnisotropyScale = DualOrbitAnisotropyScale,
                DualOrbitLicSource = DualOrbitLicSource,
                DualOrbitLicLength = DualOrbitLicLength,
                DualOrbitLicStrength = DualOrbitLicStrength,
                DualOrbitLyapunovSmooth = DualOrbitLyapunovSmooth,
                DualOrbitStripeDensity = DualOrbitStripeDensity,
                DualOrbitDEScale = DualOrbitDEScale,
                DualOrbitOutlineWidth = DualOrbitOutlineWidth,
                DualOrbitOutlineColorZ = DualOrbitOutlineColorZ,
                DualOrbitOutlineColorC = DualOrbitOutlineColorC,
                DualOrbitPalette2D = DualOrbitPalette2D,
                DualOrbitBivariateScale = DualOrbitBivariateScale,
                DualOrbitPhaseK = DualOrbitPhaseK,
                DualOrbitSliceAxes = DualOrbitSliceAxes,
                DualOrbitSX = DualOrbitSX,
                DualOrbitSY = DualOrbitSY,
                DualOrbitColorMode = DualOrbitColorMode,
                DualOrbitThemeZ = DualOrbitThemeZ,
                DualOrbitThemeC = DualOrbitThemeC,
                DualOrbitLayerBlend = DualOrbitLayerBlend,
                DualOrbitOpacityZ = DualOrbitOpacityZ,
                DualOrbitOpacityC = DualOrbitOpacityC,
                IndrasFamily = IndrasFamily,
                IndrasMaskitMuRe = IndrasMaskitMuRe,
                IndrasMaskitMuIm = IndrasMaskitMuIm,
                IndrasGrandmaTaRe = IndrasGrandmaTaRe,
                IndrasGrandmaTaIm = IndrasGrandmaTaIm,
                IndrasGrandmaTbRe = IndrasGrandmaTbRe,
                IndrasGrandmaTbIm = IndrasGrandmaTbIm,
                IndrasGrandmaSecondSolution = IndrasGrandmaSecondSolution,
                IndrasRileyCRe = IndrasRileyCRe,
                IndrasRileyCIm = IndrasRileyCIm,
                IndrasMaxWordDepth = IndrasMaxWordDepth,
                IndrasRenderMode = IndrasRenderMode,
                IndrasColorSource = IndrasColorSource,
                KleinianPreset = KleinianPreset,
                KleinianNecklaceCount = KleinianNecklaceCount,
                KleinianCustomSpheres = KleinianCustomSpheres.ConvertAll(s => s.Clone()),
                KleinianRotationAngle = KleinianRotationAngle,
                KleinianRotationAxisX = KleinianRotationAxisX,
                KleinianRotationAxisY = KleinianRotationAxisY,
                KleinianRotationAxisZ = KleinianRotationAxisZ,
                KleinianColorSource = KleinianColorSource,
                KleinianDeFactor = KleinianDeFactor,
                KleinianIterations = KleinianIterations,
                KleinianSphereScale = KleinianSphereScale,
                KleinianMaxSteps = KleinianMaxSteps,
                KleinianEpsilon = KleinianEpsilon,
                KleinianCameraDistance = KleinianCameraDistance,
                KleinianCameraTheta = KleinianCameraTheta,
                KleinianCameraPhi = KleinianCameraPhi,
                KleinianLightTheta = KleinianLightTheta,
                KleinianLightPhi = KleinianLightPhi,
                MirrorSpheresRadiusScale = MirrorSpheresRadiusScale,
                MirrorSpheresMaxBounces = MirrorSpheresMaxBounces,
                MirrorSpheresReflectance = MirrorSpheresReflectance,
                MirrorSpheresMuteMisses = MirrorSpheresMuteMisses,
                MirrorSpheresCameraDistance = MirrorSpheresCameraDistance,
                MirrorSpheresCameraTheta = MirrorSpheresCameraTheta,
                MirrorSpheresCameraPhi = MirrorSpheresCameraPhi,
                MirrorSpheresMode = MirrorSpheresMode,
                MirrorSpheresOpeningColors = MirrorSpheresOpeningColors,
                MirrorSpheresViewerBlack = MirrorSpheresViewerBlack,
                MirrorSpheresFresnel = MirrorSpheresFresnel,
                MirrorSpheresOrientation = MirrorSpheresOrientation,
                MirrorSpheresRoomColor = MirrorSpheresRoomColor,
                BicomplexSliceW = BicomplexSliceW,
                BicomplexSliceAxis = BicomplexSliceAxis,
                BicomplexIterations = BicomplexIterations,
                BicomplexBailout = BicomplexBailout,
                BicomplexCameraDistance = BicomplexCameraDistance,
                BicomplexCameraTheta = BicomplexCameraTheta,
                BicomplexCameraPhi = BicomplexCameraPhi,
                BicomplexLightTheta = BicomplexLightTheta,
                BicomplexLightPhi = BicomplexLightPhi,
                BicomplexMaxSteps = BicomplexMaxSteps,
                BicomplexEpsilon = BicomplexEpsilon,
                CoquaternionSliceW = CoquaternionSliceW,
                CoquaternionIterations = CoquaternionIterations,
                CoquaternionBailout = CoquaternionBailout,
                CoquaternionCameraDistance = CoquaternionCameraDistance,
                CoquaternionCameraTheta = CoquaternionCameraTheta,
                CoquaternionCameraPhi = CoquaternionCameraPhi,
                CoquaternionLightTheta = CoquaternionLightTheta,
                CoquaternionLightPhi = CoquaternionLightPhi,
                CoquaternionMaxSteps = CoquaternionMaxSteps,
                CoquaternionEpsilon = CoquaternionEpsilon,
                DualOrbitVolumeSY = DualOrbitVolumeSY,
                DualOrbitVolumeSXCenter = DualOrbitVolumeSXCenter,
                DualOrbitVolumeIterations = DualOrbitVolumeIterations,
                DualOrbitVolumeBailout = DualOrbitVolumeBailout,
                DualOrbitVolumeHalfHeight = DualOrbitVolumeHalfHeight,
                DualOrbitVolumeColor = DualOrbitVolumeColor,
                DualOrbitVolumeCameraDistance = DualOrbitVolumeCameraDistance,
                DualOrbitVolumeCameraTheta = DualOrbitVolumeCameraTheta,
                DualOrbitVolumeCameraPhi = DualOrbitVolumeCameraPhi,
                DualOrbitVolumeLightTheta = DualOrbitVolumeLightTheta,
                DualOrbitVolumeLightPhi = DualOrbitVolumeLightPhi,
                DualOrbitVolumeMaxSteps = DualOrbitVolumeMaxSteps,
                DualOrbitVolumeEpsilon = DualOrbitVolumeEpsilon,
                BulbPower = BulbPower,
                BulbIterations = BulbIterations,
                BulbCameraDistance = BulbCameraDistance,
                BulbCameraTheta = BulbCameraTheta,
                BulbCameraPhi = BulbCameraPhi,
                BulbLightTheta = BulbLightTheta,
                BulbLightPhi = BulbLightPhi,
                BulbMaxSteps = BulbMaxSteps,
                BulbEpsilon = BulbEpsilon,
                MarchRelaxation = MarchRelaxation,
                UserBulbSource = UserBulbSource,
                UserBulbName = UserBulbName,
                UserBulbIterations = UserBulbIterations,
                UserBulbBailout = UserBulbBailout,
                UserBulbCameraDistance = UserBulbCameraDistance,
                UserBulbCameraTheta = UserBulbCameraTheta,
                UserBulbCameraPhi = UserBulbCameraPhi,
                UserBulbMaxSteps = UserBulbMaxSteps,
                UserBulbEpsilon = UserBulbEpsilon,
                UserBulbJacobianH = UserBulbJacobianH,
                UserBulbCullRadius = UserBulbCullRadius,
                UserBulbKifsScale = UserBulbKifsScale,
                UserBulbDEMode = UserBulbDEMode,
                // #2198 — were dropped by Clone (found by S2198's Clone completeness test).
                UserBulbNonEscDEMultiplier = UserBulbNonEscDEMultiplier,
                UserBulbNonEscStabilityAxis = UserBulbNonEscStabilityAxis,
                UserBulbNonEscStabilityLimit = UserBulbNonEscStabilityLimit,
                UserBulbDeBody = UserBulbDeBody,
                UserBulbDistanceBody = UserBulbDistanceBody,
                UserBulbNonEscBailout = UserBulbNonEscBailout,
                UserBulbNonEscDistanceAtEnd = UserBulbNonEscDistanceAtEnd,
                UserBulbTemporalReuse = UserBulbTemporalReuse,
                UserBulbBackend = UserBulbBackend,
                UserBulbAxisMode = UserBulbAxisMode,
                UserBulbCompiler = UserBulbCompiler,
                UserCodeOrigin = UserCodeOrigin,
                UserBulbQuatSliceW = UserBulbQuatSliceW,
                UserBulbParams = UserBulbParams.ConvertAll(p => p.Clone()),
                UserBulbTime = UserBulbTime,
                UserBulbJuliaMode = UserBulbJuliaMode,
                UserBulbJuliaCX = UserBulbJuliaCX,
                UserBulbJuliaCY = UserBulbJuliaCY,
                UserBulbJuliaCZ = UserBulbJuliaCZ,
                UserBulbJuliaCW = UserBulbJuliaCW,
                UserBulbColorDriver = UserBulbColorDriver,
                UserBulbOrbitTrapX = UserBulbOrbitTrapX,
                UserBulbOrbitTrapY = UserBulbOrbitTrapY,
                UserBulbOrbitTrapZ = UserBulbOrbitTrapZ,
                UserBulbIterComponentAxis = UserBulbIterComponentAxis,
                UserBulbAOSamples = UserBulbAOSamples,
                UserBulbAOStrength = UserBulbAOStrength,
                UserBulbFogDensity = UserBulbFogDensity,
                UserBulbFovDegrees = UserBulbFovDegrees,
                UserBulbDoFAperture = UserBulbDoFAperture,
                UserBulbDoFFocusDist = UserBulbDoFFocusDist,
                UserBulbDoFSamples = UserBulbDoFSamples,
                UserBulbClipPlaneEnabled = UserBulbClipPlaneEnabled,
                UserBulbClipPlaneNX = UserBulbClipPlaneNX,
                UserBulbClipPlaneNY = UserBulbClipPlaneNY,
                UserBulbClipPlaneNZ = UserBulbClipPlaneNZ,
                UserBulbClipPlaneD = UserBulbClipPlaneD,
                UserBulbSuperSample = UserBulbSuperSample,
                LowResPreviewScale = LowResPreviewScale,
                UserBulbChain = UserBulbChain.ConvertAll(s => s.Clone()),
                Lighting = Lighting, // struct value-copy; EnvironmentName is string (immutable). Also the UserBulb light / sky aliases (#2307)
                InteriorAlpha = InteriorAlpha,
                EscapeRadius = EscapeRadius,
                UserEquationColorInterior = UserEquationColorInterior,
                Interior2DBackground = Interior2DBackground,
                Interior2DBgTop = Interior2DBgTop,
                Interior2DBgBottom = Interior2DBgBottom,
                Interior2DBgImagePath = Interior2DBgImagePath
            };
        }
    }

    /// <summary>
    /// Affine map for IFS chaos game. x' = a·x + b·y + e, y' = c·x + d·y + f. Picked with weight.
    /// </summary>
    public readonly record struct AffineMap(double A, double B, double C, double D, double E, double F, double Weight);

    /// <summary>Apophysis-style variation. Each map runs its affine pre-
    /// transform, then a single non-linear "variation" warps the output.
    /// Slice 1 ships <see cref="Linear"/> (identity); slices 2–3 add the
    /// other stock variations and their tone-map / palette glue.</summary>
    public enum FlameVariation
    {
        /// <summary>v0 — identity. f(x,y) = (x, y).</summary>
        Linear = 0,
        /// <summary>v1 — sinusoidal. f = (sin x, sin y).</summary>
        Sinusoidal = 1,
        /// <summary>v2 — spherical. f = (x, y) / (x² + y²).</summary>
        Spherical = 2,
        /// <summary>v3 — swirl. r² = x²+y²; f = (x sin r² − y cos r², x cos r² + y sin r²).</summary>
        Swirl = 3,
        /// <summary>v5 — polar. θ = atan2(x,y); r = √(x²+y²); f = (θ/π, r − 1).</summary>
        Polar = 5,
        /// <summary>v6 — handkerchief unused; this slot is heart. f = r·(sin(θ·r), −cos(θ·r)).</summary>
        Heart = 6,
        /// <summary>v8 — disc. f = (θ/π · sin(π r), θ/π · cos(π r)).</summary>
        Disc = 8,
        /// <summary>v13 — julia. r = √(x²+y²); θ = atan2(x,y); φ = θ/2 + nπ;
        /// f = √r · (cos φ, sin φ).</summary>
        Julia = 13,

        // Wave 5.11 — next 10 Apophysis stock variations.

        /// <summary>v4 — horseshoe. f = (1/r) · (x² − y², 2 x y).</summary>
        Horseshoe = 4,
        /// <summary>v9 — spiral. f = (cos θ + sin r, sin θ − cos r) / r.</summary>
        Spiral = 9,
        /// <summary>v10 — hyperbolic. f = (sin θ / r, r · cos θ).</summary>
        Hyperbolic = 10,
        /// <summary>v11 — diamond. f = (sin θ · cos r, cos θ · sin r).</summary>
        Diamond = 11,
        /// <summary>v12 — ex. p = sin³(θ+r); q = cos³(θ−r);
        /// f = r · (p + q, p − q).</summary>
        Ex = 12,
        /// <summary>v14 — bent. Quadrant-dependent piecewise scale.</summary>
        Bent = 14,
        /// <summary>v16 — fisheye. f = (2 / (r+1)) · (y, x).</summary>
        Fisheye = 16,
        /// <summary>v18 — exponential. f = e^(x−1) · (cos(π y), sin(π y)).</summary>
        Exponential = 18,
        /// <summary>v19 — power. f = r^sin(θ) · (cos θ, sin θ).</summary>
        Power = 19,
        /// <summary>v20 — cosine. f = (cos(π x) · cosh y, −sin(π x) · sinh y).</summary>
        Cosine = 20,

        /// <summary>#2130 — the map's own <see cref="FlameMap.Equation"/>, with z = x + i y the point after the
        /// pre-affine. Not a number of the paper's list.</summary>
        UserEquation = 1000,
    }

    /// <summary>
    /// Flame fractal map. Pre-affine + up to two blended non-linear
    /// variations + post-affine + per-map colour index. Apophysis-equivalent.
    ///
    /// Pre-affine:  p  = A·v + t
    /// Variations:  q  = Σ amount_i · V_i(p)
    /// Post-affine: q' = P·q + tp
    ///
    /// The post-affine (Pa..Pf) defaults to the identity (1, 0, 0, 1, 0, 0)
    /// so single-variation legacy presets behave as before.
    /// </summary>
    public readonly record struct FlameMap(
        double A, double B, double C, double D, double E, double F,
        double Weight,
        FlameVariation Variation,
        double VariationAmount,
        double ColorIndex,
        FlameVariation Variation2 = FlameVariation.Linear,
        double VariationAmount2 = 0.0,
        double Pa = 1.0, double Pb = 0.0, double Pc = 0.0, double Pd = 1.0,
        double Pe = 0.0, double Pf = 0.0,
        string? Equation = null);   // #2130: what a UserEquation variation evaluates

    /// <summary>KIFS fold table choice. Each value selects a different
    /// reflective-fold + scale combination inside KifsCalculator's DE.</summary>
    public enum KifsFoldKind
    {
        /// <summary>Menger sponge fold — Knighty's sort-3 + scale-3
        /// from (1,1,1). Produces the classic cube-with-holes shape.</summary>
        Menger,
        /// <summary>Sierpinski tetrahedron fold — 3 vertex reflections +
        /// scale-2 from (1,1,1). Produces the tetra gasket.</summary>
        Sierpinski,
        /// <summary>Octahedron fold — Menger's sort-3 without the
        /// corner-mirror Z-fold. Yields the octahedral gasket dual
        /// of the Sierpinski tetra. Scale 2 default.</summary>
        Octahedron,
        /// <summary>Dodecahedron fold — three φ-based plane mirrors
        /// (Knighty). Produces icosahedral / pentagonal symmetry.</summary>
        Dodecahedron,
        /// <summary>Mandelbox-style box-fold at ±1 + per-iter Y-axis
        /// rotation (~7.5°) + scale. Produces a Mandelbox-flavoured
        /// twisted-cube limit set inside the fixed-dr KIFS scheme.</summary>
        MandelboxRot,
    }

    /// <summary>
    /// Bicomplex Mandelbrot 4D slice-axis selector. The pixel maps (x, y, z)
    /// onto three of the four algebra basis vectors (1, i, j, k); the fourth
    /// takes <see cref="FractalParameters.BicomplexSliceW"/>. Bicomplex
    /// algebra is commutative, so the resulting iteration math has a clean
    /// dependence on which axis routes the constant.
    /// </summary>
    public enum BicomplexSliceAxis
    {
        /// <summary>k-axis (default — visually similar to quat Mandelbrot
        /// on the (i,j) slice, with zero-divisor seam slabs when sliceW != 0).</summary>
        K = 0,
        /// <summary>j-axis (slice constant rides on the imaginary-j slot,
        /// pixel walks (1, i, k) — exposes the k²=+1 split direction).</summary>
        J = 1,
        /// <summary>i-axis (slice constant rides on i, pixel walks (1, j, k)).</summary>
        I = 2,
        /// <summary>Real axis (constant rides on the scalar slot — exposes the
        /// 3D (i, j, k) imaginary-only slice).</summary>
        R = 3,
    }

    public enum UserBulbDEModeKind
    {
        Auto,
        Analytic,
        Numerical,
        /// <summary>Non-escaping running-derivative DE (#280). Seeds the orbit
        /// AT the sample point, runs a single (or finite-diff) trajectory with
        /// no escape test — only a stability clamp — accumulates
        /// <c>de = min(de, 1/dr)</c> across the orbit, and returns
        /// <c>DEMultiplier · de</c>. Targets pseudo-Kleinian / lattice maps
        /// (Amoser complex-sine) whose orbits never escape, where the
        /// escape-time Jacobian/analytic estimators do not apply. See
        /// Docs/Technical/NonEscaping-DE-DevPlan.md.</summary>
        NonEscaping,
    }

    public enum UserBulbBackendKind
    {
        CPU,
        GPU,
    }

    public enum UserBulbAxisModeKind
    {
        Vec3,
        Quat,
    }

    /// <summary>Step-function compiler. Roslyn = full C# expression body with
    /// BCL access (legacy default, GPU-translatable). Sandbox = restricted
    /// DSL parsed by SandboxBulbExpression — no BCL, safe to share, but
    /// CPU-only and slightly slower per Step call.</summary>
    public enum UserBulbCompilerKind
    {
        Roslyn,
        Sandbox,
    }

    /// <summary>Output blend for the Buddhabrot family.</summary>
    public enum BuddhaColorMode
    {
        /// <summary>Classic three-band R/G/B composite. Three iter windows
        /// (Low/Mid/High) → three hit buffers → log-normalised channels.</summary>
        NebulabrotBands,
        /// <summary>Single hit buffer, log-normalised, driven through the
        /// active <see cref="IColorMap"/>. High iter cap = MaxIterations.</summary>
        ColorMap,
    }

    /// <summary>Render quality for the Buddhabrot family.</summary>
    public enum BuddhaQualityMode
    {
        /// <summary>Classic nearest-pixel splat, per-channel log normalisation.
        /// Fastest; matches reference Buddhabrot output.</summary>
        Standard,
        /// <summary>Stochastic bilinear splat (subpixel anti-aliasing),
        /// real-axis mirror sampling (free 2× effective samples), joint
        /// channel normalisation, low-hit noise-floor reject. Slower but
        /// markedly smoother filaments and clean background.</summary>
        HighDefinition,
    }

    public enum BulbColorDriver
    {
        StepDepth,
        OrbitTrap,
        EscapeAngle,
        FinalMagnitude,
        IterComponent,
        Normal,
    }

    /// <summary>Roadmap S6 (#389/#408) — froxel volume resolution. Scales the
    /// camera-frustum froxel grid (X×Y×Z) that <c>FroxelCameraVolume.BuildGrid</c>
    /// frames; higher = finer fog detail + smoother depth transitions at more
    /// populate/integrate cost. Both the CPU post-pass and the GPU froxel kernel
    /// read the grid dims from the same build, so this drives both in lock-step.
    /// <see cref="Balanced"/> is the historical default (24×24×48) — a Balanced
    /// scene is byte-identical to pre-quality-knob renders.</summary>
    public enum FroxelQuality
    {
        /// <summary>16×16×32 — cheapest; coarser fog, faster populate/integrate.</summary>
        Low,
        /// <summary>24×24×48 — the historical default (byte-identical).</summary>
        Balanced,
        /// <summary>32×32×96 — near-dense Z for the smoothest depth transitions;
        /// costliest.</summary>
        High,
    }
}
