// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using FracturingFog;

namespace FracturingFog.Abstractions.Animation;

/// <summary>
/// Per-<see cref="FractalType"/> registry of which fields on
/// <see cref="FracturingFog.Models.FractalParameters"/> can be animated.
/// Peer of <see cref="FractalCapabilityMap"/> — same shape, different
/// question. CapabilityMap answers "what does this fractal produce?";
/// this map answers "what does this fractal consume that's safe to
/// animate?".
/// <para>
/// Source of truth is hand-maintained against the per-type visibility
/// blocks in <c>UI.Avalonia/Views/FractalParamsView.axaml</c>. Default
/// values + Min/Max derive from the property setters' clamp ranges in
/// <c>FractalParameters.cs</c> and the Animation Roadmap appendix.
/// Default arm returns an empty list — fractal types with no animatable
/// params (e.g. <see cref="FractalType.IFS"/> with only preset selection)
/// stay out of the registry intentionally.
/// </para>
/// </summary>
public static class FractalAnimatableParamsMap
{
    public static IReadOnlyList<AnimatableParamDescriptor> For(FractalType ft) => ft switch
    {
        // ── 2D escape-time — Julia c orbit, related complex params ────────
        FractalType.Julia
            => _juliaList,

        FractalType.Multibrot
            => _multibrotList,

        FractalType.Phoenix
            => _phoenixList,

        FractalType.Glynn
            => _glynnList,

        FractalType.Spider
            => _spiderList,

        // #253 — domain warp is the only animatable scalar on these.
        FractalType.BurningShip or FractalType.Tricorn
            or FractalType.Magnet1 or FractalType.Magnet2
            => _domainWarpOnlyList,

        // Newton / Halley / Secant share the polynomial-exponent + relaxation
        // pair. Secant also exposes an initial-offset complex.
        FractalType.Newton or FractalType.Halley
            => _newtonList,

        // #1294 — Nova adds the parameter-plane z0 and the Julia-plane c.
        FractalType.Nova
            => _novaList,

        FractalType.Secant
            => _secantList,

        FractalType.Logistic
            => _logisticList,

        FractalType.Lyapunov
            => _lyapunovList,

        FractalType.TranscendentalJulia
            => _transcendentalList,

        // ── Procedural / chaos-game ───────────────────────────────────────
        FractalType.IFS
            => _ifsList,

        FractalType.LSystem
            => _lsystemList,

        FractalType.StrangeAttractor
            => _attractorList,

        FractalType.Plasma
            => _plasmaList,

        FractalType.AcidWarp
            => _acidWarpList,

        FractalType.Flame
            => _flameList,

        FractalType.Apollonian
            => _apollonianList,

        FractalType.Dla
            => _dlaList,

        FractalType.RandomTile
            => _randomTileList,

        FractalType.ChaoticBilliard
            => _billiardList,

        FractalType.BilliardRays
            => _billiardRaysList,

        FractalType.MathPlane
            => _mathPlaneList,

        FractalType.SlitCascade
            => _slitCascadeList,

        FractalType.TalbotCarpet
            => _talbotList,

        FractalType.PrecisionField
            => _precisionFieldList,

        FractalType.JulibrotPair
            => _dualOrbitList,

        FractalType.DualBuddhabrot
            => _dualBuddhaList,

        FractalType.IndrasPearls
            => _indrasList,

        // ── 3D raymarched ─────────────────────────────────────────────────
        FractalType.Mandelbulb
            => _mandelbulbList,

        FractalType.UserBulb
            => _userBulbList,

        FractalType.Mandelbox
            => _mandelboxList,

        FractalType.AmazingOctahedron   // #2229
            => _amazingOctahedronList,

        FractalType.Kifs
            => _kifsList,

        FractalType.QuaternionJulia
            => _quaternionJuliaList,

        FractalType.QuaternionMandelbrot
            => _quaternionMandelbrotList,

        FractalType.Kleinian
            => _kleinianList,

        FractalType.MirrorSpheres
            => _mirrorSpheresList,

        FractalType.MathPlane3D
            => _mathPlane3DList,

        FractalType.BlackHoleShadow
            => _blackHoleShadowList,

        FractalType.HenonHeilesBasins
            => _henonHeilesList,

        FractalType.ThreeBodyBasins
            => _threeBodyList,

        FractalType.MagnetisedBlackHole
            => _magBhList,

        FractalType.SpinningBinaryBasins
            => _spinBinList,

        FractalType.MixmasterBasins
            => _mixmasterList,

        FractalType.BlackHoleRingOrbits
            => _bhRingList,

        FractalType.UserPotentialBasins
            => _userPotentialList,

        FractalType.UserHamiltonianBasins
            => _userHamiltonianList,

        FractalType.UserSystemBasins
            => _userSystemList,

        FractalType.MicrolensingMap
            => _microlensingList,

        FractalType.CosmicWeb
            => _cosmicWebList,

        FractalType.UserSystemVolume
            => _userSystemVolumeList,

        FractalType.BicomplexMandelbrot
            => _bicomplexList,

        FractalType.Coquaternion
            => _coquaternionList,

        FractalType.Julibrot
            => _dualOrbitVolumeList,

        // ── User-defined 2D ───────────────────────────────────────────────
        FractalType.UserEquation
            => _userEquationList,

        // Types with no animatable scalars in MVP (Mandelbrot itself,
        // TearDrop, Buddhabrot family, generated polynomial families,
        // Sandbox, Magnet 1/2, the burning-ship / tricorn variants). They
        // *can* host an animated Lighting block once Phase 2 lands, but
        // that's a cross-type concern — handled separately.
        _ => Array.Empty<AnimatableParamDescriptor>(),
    };

    // ── Static lists — built once, returned by reference ──────────────────
    // Names match public property names on FractalParameters.cs verbatim.
    // Reflection in the round-trip test enforces that.

    // #253 — cross-fractal domain warp. Shared across the escape-time family;
    // animate for a breathing swirl. Needs the Domain-warp toggle on and a
    // shallow zoom (inactive above EscapeTimeCalculator.MaxWarpZoom).
    private static readonly AnimatableParamDescriptor _domainWarp =
        new("DomainWarpStrength", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0,
            Notes: "#253 domain warp — animate for a breathing swirl. Needs the "
                 + "Domain-warp toggle on; shallow zoom only.");

    private static readonly AnimatableParamDescriptor[] _juliaList =
    {
        new("JuliaC", AnimatableParamKind.Complex, Min: 0.05, Max: 1.5,
            Notes: "Classic orbit-around-the-Mandelbrot-boundary sweep."),
        // #920 — iteration ramp for the faithful parabolic implosion: rises as c
        // nears a parabolic root so the near-parabolic crawl stays resolved.
        new("EscapeIterationScale", AnimatableParamKind.ScalarDouble, Min: 1.0, Max: 6.0,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Multiplies the iteration cap (≥1). Ramp it up as c approaches a parabolic root."),
        // #920 user-picked p/q — the faithful implosion's approach depth (θ-gap to the
        // p/q root). Sweep → 0 to implode; needs FaithfulImplosion on + p/q chosen.
        new("FaithfulImplosionApproach", AnimatableParamKind.ScalarDouble, Min: 0.02, Max: 0.14,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Faithful implosion: internal-angle distance to the p/q root; sweep → 0 to implode."),
        _domainWarp,
    };

    private static readonly AnimatableParamDescriptor[] _multibrotList =
    {
        new("MultibrotExponent", AnimatableParamKind.ScalarInt, Min: 2, Max: 8),
        _domainWarp,
    };

    private static readonly AnimatableParamDescriptor[] _phoenixList =
    {
        new("PhoenixP", AnimatableParamKind.Complex, Min: 0.0, Max: 1.5),
        _domainWarp,
    };

    private static readonly AnimatableParamDescriptor[] _glynnList =
    {
        new("GlynnC", AnimatableParamKind.Complex, Min: 0.05, Max: 1.0),
        _domainWarp,
    };

    private static readonly AnimatableParamDescriptor[] _spiderList =
    {
        new("SpiderCDecay", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0),
        _domainWarp,
    };

    // BurningShip / Tricorn / Magnet 1&2 have no other animatable scalar; the
    // domain warp (#253) is their sole animatable knob.
    private static readonly AnimatableParamDescriptor[] _domainWarpOnlyList =
    {
        _domainWarp,
    };

    private static readonly AnimatableParamDescriptor[] _newtonList =
    {
        new("NewtonExponent", AnimatableParamKind.ScalarInt, Min: 2, Max: 8),
        new("NewtonRelaxation", AnimatableParamKind.ScalarDouble, Min: 0.1, Max: 2.0),
    };

    private static readonly AnimatableParamDescriptor[] _novaList =
    {
        new("NewtonExponent", AnimatableParamKind.ScalarInt, Min: 2, Max: 8),
        new("NewtonRelaxation", AnimatableParamKind.ScalarDouble, Min: 0.1, Max: 2.0),
        new("NovaZ0", AnimatableParamKind.Complex, Min: 0.05, Max: 2.0),
        new("NovaJuliaC", AnimatableParamKind.Complex, Min: 0.0, Max: 1.5),
    };

    private static readonly AnimatableParamDescriptor[] _secantList =
    {
        new("NewtonExponent", AnimatableParamKind.ScalarInt, Min: 2, Max: 8),
        new("NewtonRelaxation", AnimatableParamKind.ScalarDouble, Min: 0.1, Max: 2.0),
        new("SecantInitialOffset", AnimatableParamKind.Complex, Min: 0.05, Max: 1.5),
    };

    private static readonly AnimatableParamDescriptor[] _transcendentalList =
    {
        new("TranscendentalLambdaRe", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0,
            Notes: "Real part of λ — morphs the exploding Julia set."),
        new("TranscendentalLambdaIm", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0,
            Notes: "Imaginary part of λ — rotates the hairs / bouquet."),
    };

    // Talbot carpet (#1570) — the grating's opening and sharpness.
    private static readonly AnimatableParamDescriptor[] _talbotList =
    {
        new("TalbotDuty", AnimatableParamKind.ScalarDouble, Min: 0.02, Max: 0.98,
            Notes: "Ronchi open fraction — the carpet's weave changes; duty ½ kills every even order (#1570)."),
        new("TalbotModes", AnimatableParamKind.ScalarInt, Min: 1.0, Max: 512.0,
            Notes: "Fourier modes M — the carpet sharpens from smooth waves to its fractal limit (#1570)."),
        new("TalbotSliceZeta", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0,
            Notes: "Talbot carpet slice distance ζ₀ — the profile overlay walks down the carpet: shifted copies at simple fractions, fractal in between (#1601)."),
        new("DetectionCount", AnimatableParamKind.ScalarInt, Min: 0.0, Max: 2000000.0,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Detections view: particles landed so far — sweep it up and the fringes build out of single dots (#1599)."),
    };

    // Slit cascade (#1569) — the fringe that weights the children, and the scale.
    private static readonly AnimatableParamDescriptor[] _slitCascadeList =
    {
        new("SlitCascadeWavelength", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: 4.0,
            Notes: "Wavelength λ — the fringes breathe, children slide on and off dark fringes, the weights (and the dimension) change (#1569)."),
        new("SlitCascadeSeparation", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 6.0,
            Notes: "Two-slit separation d — more fringes across the children as d grows (#1569)."),
        new("SlitCascadeRatio", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: 0.5,
            Notes: "Child scale r — the cascade tightens or opens (#1569)."),
        new("SlitCascadeCharge", AnimatableParamKind.ScalarInt, Min: -12.0, Max: 12.0,
            Notes: "Vortex charge ℓ on the ring children — steps the filament twist (#1572)."),
        new("SlitCascadeWhichPath", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0,
            Notes: "Which-path strength η at the marked levels — those levels' fringes wash out while the rest keep theirs (#1600)."),
        new("DetectionCount", AnimatableParamKind.ScalarInt, Min: 0.0, Max: 2000000.0,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Detections view: particles landed so far — sweep it up and the fringes build out of single dots (#1599)."),
    };

    private static readonly AnimatableParamDescriptor[] _lyapunovList =
    {
        new("LyapunovWarmup", AnimatableParamKind.ScalarInt, Min: 0, Max: 5000,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Re-runs the full per-pixel forced orbit each tick — animate slowly."),
    };

    private static readonly AnimatableParamDescriptor[] _logisticList =
    {
        new("LogisticBurnIn", AnimatableParamKind.ScalarInt, Min: 0, Max: 5000,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Re-runs full burn-in accumulator each tick — animate slowly."),
        new("LogisticSeed", AnimatableParamKind.ScalarDouble, Min: 0.001, Max: 0.999,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Re-runs full burn-in accumulator each tick."),
    };

    private static readonly AnimatableParamDescriptor[] _ifsList =
    {
        new("IFSIterations", AnimatableParamKind.ScalarInt, Min: 100_000, Max: 20_000_000,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Resamples the entire IFS each tick — clamp animation rate."),
    };

    private static readonly AnimatableParamDescriptor[] _lsystemList =
    {
        new("LSystemDepth", AnimatableParamKind.ScalarInt, Min: 0, Max: 12,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Exponential growth in element count — sweep slowly."),
    };

    private static readonly AnimatableParamDescriptor[] _attractorList =
    {
        new("AttractorA", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0),
        new("AttractorB", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0),
        new("AttractorC", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0),
        new("AttractorD", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0),
    };

    private static readonly AnimatableParamDescriptor[] _plasmaList =
    {
        new("PlasmaRoughness", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0),
        new("PlasmaSeed", AnimatableParamKind.ScalarInt, Min: 0, Max: 1_000_000,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Seed change regenerates the noise field — flashes at high rates."),
    };

    private static readonly AnimatableParamDescriptor[] _acidWarpList =
    {
        new("AcidWarpFrequency", AnimatableParamKind.ScalarDouble, Min: 0.1, Max: 8.0),
        new("AcidWarpCenterX", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0),
        new("AcidWarpCenterY", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0),
        new("AcidWarpPattern", AnimatableParamKind.ScalarInt, Min: 0, Max: 19,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Discrete pattern pick — hard-cuts between fields. For a smooth "
                 + "transition enable Morph and animate AcidWarpFlow instead."),
        new("AcidWarpFlow", AnimatableParamKind.ScalarDouble,
            Min: 0, Max: FracturingFog.Models.FractalParameters.AcidWarpPatternCount,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Continuous pattern position (needs Morph on). Animate 0 → "
                 + "pattern-count for an endless morph through every pattern, "
                 + "wrapping seamlessly. Blends two fields per pixel — expensive.",
            Wraps: true),
    };

    private static readonly AnimatableParamDescriptor[] _flameList =
    {
        new("FlameGamma", AnimatableParamKind.ScalarDouble, Min: 0.5, Max: 4.0),
        new("FlameVibrancy", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0),
        new("FlameCRe", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0,
            Notes: "Real part of c in the flame's equations (own maps; the Julia Inverse and Julia Coral presets)."),
        new("FlameCIm", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0,
            Notes: "Imaginary part of c in the flame's equations."),
    };

    private static readonly AnimatableParamDescriptor[] _apollonianList =
    {
        new("ApollonianDepth", AnimatableParamKind.ScalarInt, Min: 2, Max: 36,
            Notes: "Recursive — high values cost cubic-ish."),
        new("ApollonianMinPixelRadius", AnimatableParamKind.ScalarDouble, Min: 0.25, Max: 4.0),
    };

    // Chaotic billiard (#627). Both continuous geometry knobs morph the basin
    // structure smoothly — animate the gap opening/closing for a scatter reveal.
    private static readonly AnimatableParamDescriptor[] _billiardList =
    {
        new("BilliardSeparation", AnimatableParamKind.ScalarDouble, Min: 0.5, Max: 2.5,
            Notes: "Disk spacing — widening opens escape gaps, simplifying basins."),
        new("BilliardDiskRadius", AnimatableParamKind.ScalarDouble, Min: 0.1, Max: 0.9,
            Notes: "Disk size — larger disks narrow the gaps toward deeper chaos."),
    };

    // MathPlane (#1552) — the map's progress t (identity -> matrix) and the matrix
    // itself. Animating t 0 -> 1 is the grid-morph video; the entries move M.
    private static readonly AnimatableParamDescriptor[] _mathPlaneList =
    {
        new("MathPlaneT", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0,
            Notes: "Map progress: 0 = identity, 1 = the full matrix. Animate 0 to 1 to watch the plane transform."),
        new("MathPlaneM11", AnimatableParamKind.ScalarDouble, Min: -4.0, Max: 4.0, Notes: "Matrix row 1, column 1 (i-hat's x)."),
        new("MathPlaneM12", AnimatableParamKind.ScalarDouble, Min: -4.0, Max: 4.0, Notes: "Matrix row 1, column 2 (j-hat's x)."),
        new("MathPlaneM21", AnimatableParamKind.ScalarDouble, Min: -4.0, Max: 4.0, Notes: "Matrix row 2, column 1 (i-hat's y)."),
        new("MathPlaneM22", AnimatableParamKind.ScalarDouble, Min: -4.0, Max: 4.0, Notes: "Matrix row 2, column 2 (j-hat's y)."),
        // #1553 — the c of a complex map such as z^2 + c.
        new("MathPlaneCRe", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0, Notes: "Complex map: real part of c."),
        new("MathPlaneCIm", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0, Notes: "Complex map: imaginary part of c."),
        // #1695 — the scene script's clock (seconds); a Linear track plays the script.
        new("MathPlaneScriptTime", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 60.0, Notes: "Script time in seconds (scripted scenes)."),
    };

    // BilliardRays (#1506) — the shared billiard scene plus the sweep's beam angle.
    private static readonly AnimatableParamDescriptor[] _billiardRaysList =
    {
        new("BilliardSeparation", AnimatableParamKind.ScalarDouble, Min: 0.5, Max: 2.5,
            Notes: "Disk spacing — widening opens escape gaps, simplifying the ray web."),
        new("BilliardDiskRadius", AnimatableParamKind.ScalarDouble, Min: 0.1, Max: 0.9,
            Notes: "Disk size — larger disks trap rays longer."),
        new("BilliardRaysAngle", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 360.0,
            Notes: "Beam / fan direction in degrees — rotating it sweeps the beam round the array."),
        // #1511 — the rays arrive in emission order as this runs 0 -> 1.
        new("BilliardRaysProgress", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0,
            Notes: "Fraction of the sweep emitted — animate 0 to 1 to watch the rays arrive in order."),
        new("BilliardRaysEscapeDistance", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 2.0,
            Notes: "Escaped mode with the AwayFromMirrors rule — widening it lets more rays count as escaped."),
        new("BilliardRaysDiskHeight", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 10.0,
            Notes: "Raised disks in Relief 3D — the mirrors grow out of the ray terrain."),
    };

    // PrecisionField (#632, Renderer C2). The two tiers form a precision
    // ladder Float(0) → Double(1) → DoubleDouble(2) → QuadDouble(3). Sweeping
    // the low tier upward while the high tier stays pinned at QuadDouble is the
    // convergence animation: each step, the low-tier outcome agrees with the
    // reference over more of the frame, so the divergence field dims toward
    // black — the per-pixel *rate* at which a pixel settles is the image. Both
    // are Expensive: every tick re-iterates the fractal at BOTH tiers (QD is
    // the heaviest arithmetic in the codebase), so animate slowly. Enum kind →
    // Min/Max are ladder indices, driven with a Linear ramp 0 → 3.
    private static readonly AnimatableParamDescriptor[] _precisionFieldList =
    {
        new("PrecisionLowTier", AnimatableParamKind.Enum, Min: 0, Max: 3,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Convergence sweep — ramp Float(0)→QuadDouble(3) with the "
                 + "reference tier pinned at QuadDouble; the field dims as the "
                 + "low tier catches up. Re-iterates both tiers each tick."),
        new("PrecisionHighTier", AnimatableParamKind.Enum, Min: 0, Max: 3,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Reference (ceiling) tier — usually pinned; animate only to "
                 + "sweep the reference itself. Re-iterates both tiers each tick."),
    };

    private static readonly AnimatableParamDescriptor[] _dlaList =
    {
        new("DlaParticles", AnimatableParamKind.ScalarInt, Min: 1000, Max: 50_000,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Each tick re-runs the random-walk simulation. Animate slowly."),
    };

    // RandomTile (Bourke). Two axes animate cleanly; the rest reshuffle the
    // packing every tick (a deliberate boil, not a smooth tween) — labelled so
    // the editor / cost-ceiling can treat them accordingly (cf. DLA).
    private static readonly AnimatableParamDescriptor[] _randomTileList =
    {
        // Placement is a deterministic prefix, so growing the count only *adds*
        // tiles — existing ones stay put. A genuine fill-in reveal.
        new("RandomTileCount", AnimatableParamKind.ScalarInt, Min: 100, Max: 20_000,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Monotonic fill-in reveal — existing tiles stay put; re-renders each tick."),
        // Shading only — placement is cached (#338), so this is a paint-only
        // re-render and morphs smoothly.
        new("RandomTileRelief", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 2.0,
            Cost: AnimatableParamCost.Cheap,
            Notes: "Smooth — shading only; placement cached, paint-only re-render."),
        // The regenerating axes: any change reshuffles the whole packing.
        new("RandomTileSizeExponent", AnimatableParamKind.ScalarDouble, Min: 0.5, Max: 3.0,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Regenerates the packing each tick (boil) — deliberate effect, not a tween."),
        new("RandomTileGap", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Regenerates the packing each tick (boil) — deliberate effect, not a tween."),
        new("RandomTileMinPixelRadius", AnimatableParamKind.ScalarDouble, Min: 0.5, Max: 8.0,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Regenerates the packing each tick (boil) — deliberate effect, not a tween."),
    };

    // Dual-orbit escape-geometry (#864/#866). Sweeping the decoupled c-seed
    // animates the texture on a stationary body; the quaternion s_z is the
    // "decoupling / phase dial" (flat control → rich scattering). Every tick
    // re-iterates the dual field, so Expensive.
    private static readonly AnimatableParamDescriptor[] _dualOrbitList =
    {
        new("DualOrbitCSeedX", AnimatableParamKind.ScalarDouble, Min: -1.5, Max: 1.5,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Sweeps the c-seed real — texture-morph on a fixed silhouette (§3.6)."),
        new("DualOrbitCSeedY", AnimatableParamKind.ScalarDouble, Min: -1.5, Max: 1.5,
            Cost: AnimatableParamCost.Expensive),
        new("DualOrbitCSeedZ", AnimatableParamKind.ScalarDouble, Min: -1.5, Max: 1.5,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Quaternion c-seed 3rd component."),
        new("DualOrbitSZ", AnimatableParamKind.ScalarDouble, Min: -1.5, Max: 1.5,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Quaternion s_z decoupling dial — a literal 'turning-on' from flat control to rich scattering (§3.6)."),
        new("DualOrbitSX", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 0.5,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Fixed s.x when not an image axis — animating it replays the original sx sweep (e.g. in the c-plane: a walk through Julia sets) (#971)."),
        new("DualOrbitSY", AnimatableParamKind.ScalarDouble, Min: -1.5, Max: 1.5,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Fixed s.y when not an image axis (#971)."),
        new("DualOrbitOpacityZ", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Per-orbit layers: z-orbit layer opacity — fade the Mandelbrot 'disc' in / out (#980)."),
        new("DualOrbitOpacityC", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Per-orbit layers: c-orbit layer opacity — cross-fade the c-seed's 'disc' against the z layer (#980)."),
        new("DualOrbitPhaseK", AnimatableParamKind.ScalarDouble, Min: -4.0, Max: 4.0,
            Notes: "PhaseModulated: κ in n_z + κ·n_c — the c-orbit sweeps the z palette's phase (#1122). Recolour only."),
        new("DualOrbitTrapAngle", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 360.0,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Trap fields: turns the trap shape (degrees), fixed or co-moving frame — spin the trap (#1119).",
            Wraps: true),
        new("DualOrbitInterferenceK", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 60.0,
            Notes: "Path interference κ (the 'ħ' knob) — sweeping it makes the fringes shimmer (#1126). Recolour only."),
        new("DualOrbitWhichPath", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0,
            Notes: "Path interference η (which-path measurement) — sweep 0 → 1 and the fringes collapse (#1567). Recolour only."),
        new("DualOrbitAngularMomentum", AnimatableParamKind.ScalarInt, Min: -12.0, Max: 12.0,
            Notes: "Path interference ℓ (angular-momentum winding) — steps the spiral-arm count (#1568). Recolour only."),
        new("DualOrbitInterferencePaths", AnimatableParamKind.ScalarInt, Min: 2.0, Max: 12.0,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Path interference N (number of paths) — the bright fringes narrow like an N-slit grating as N steps up (#1602). Re-iterates."),
        new("DetectionCount", AnimatableParamKind.ScalarInt, Min: 0.0, Max: 2000000.0,
            Notes: "PathInterferenceDetections: particles landed so far — the fringes build out of single dots (#1599). Recolour only."),
    };

    // Dual Buddhabrot (#1124). Sweeping the c-seed re-textures the c channels on
    // a fixed classic body; channel gains cross-fade the outcomes. The seed is a
    // full Monte Carlo re-sample per tick (Expensive); gains only re-composite.
    private static readonly AnimatableParamDescriptor[] _dualBuddhaList =
    {
        new("DualBuddhaCSeedX", AnimatableParamKind.ScalarDouble, Min: -1.5, Max: 1.5,
            Cost: AnimatableParamCost.Expensive,
            Notes: "c-seed real — the CB / CE filaments re-texture while Z stays fixed."),
        new("DualBuddhaCSeedY", AnimatableParamKind.ScalarDouble, Min: -1.5, Max: 1.5,
            Cost: AnimatableParamCost.Expensive),
        new("DualBuddhaGainZ", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 2.0),
        new("DualBuddhaGainCB", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 2.0),
        new("DualBuddhaGainCE", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 2.0),
    };

    // Indra's Pearls (#895) — the marquee "group degenerating into a limit curve"
    // animation. Sweeping the group parameter toward the Maskit-slice boundary
    // walks through cusp groups. Every tick rebuilds the two-generator group and
    // re-enumerates the limit set, so each is Expensive.
    private static readonly AnimatableParamDescriptor[] _indrasList =
    {
        new("IndrasMaskitMuRe", AnimatableParamKind.ScalarDouble, Min: -3.0, Max: 3.0,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Maskit μ real part — a horizontal sweep along the slice crosses successive cusp groups (the marquee)."),
        new("IndrasMaskitMuIm", AnimatableParamKind.ScalarDouble, Min: 0.5, Max: 3.0,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Maskit μ imag part — approach 2i (the parabolic 'apple' cusp) to watch the group degenerate onto a limit curve."),
        new("IndrasGrandmaTaRe", AnimatableParamKind.ScalarDouble, Min: -3.0, Max: 3.0,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Grandma trace ta real — morphs the quasi-Fuchsian group."),
        new("IndrasGrandmaTaIm", AnimatableParamKind.ScalarDouble, Min: -3.0, Max: 3.0,
            Cost: AnimatableParamCost.Expensive),
        new("IndrasGrandmaTbRe", AnimatableParamKind.ScalarDouble, Min: -3.0, Max: 3.0,
            Cost: AnimatableParamCost.Expensive),
        new("IndrasGrandmaTbIm", AnimatableParamKind.ScalarDouble, Min: -3.0, Max: 3.0,
            Cost: AnimatableParamCost.Expensive),
        new("IndrasRileyCRe", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0,
            Cost: AnimatableParamCost.Expensive),
        new("IndrasRileyCIm", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0,
            Cost: AnimatableParamCost.Expensive),
    };

    private static readonly AnimatableParamDescriptor[] _mandelbulbList =
    {
        new("BulbPower", AnimatableParamKind.ScalarDouble, Min: 2.0, Max: 12.0,
            Cost: AnimatableParamCost.Moderate,
            Notes: "Classic 2→8 sweep produces the canonical bulb morph."),
        new("BulbIterations", AnimatableParamKind.ScalarInt, Min: 4, Max: 16,
            Cost: AnimatableParamCost.Moderate),
    };

    private static readonly AnimatableParamDescriptor[] _userBulbList =
    {
        new("BulbPower", AnimatableParamKind.ScalarDouble, Min: 2.0, Max: 12.0,
            Cost: AnimatableParamCost.Moderate),
        new("UserBulbIterations", AnimatableParamKind.ScalarInt, Min: 4, Max: 16,
            Cost: AnimatableParamCost.Moderate),
        new("UserBulbTime", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1000.0,
            Cost: AnimatableParamCost.Moderate,
            Notes: "Monotonic time uniform — set linear motion, never bounded."),
    };

    private static readonly AnimatableParamDescriptor[] _mandelboxList =
    {
        new("MandelboxScale", AnimatableParamKind.ScalarDouble, Min: -3.0, Max: 3.0,
            Cost: AnimatableParamCost.Moderate,
            Notes: "Avoid scale ≈ ±1 — degenerate; raise bailout or skip."),
        new("MandelboxFixedRadius", AnimatableParamKind.ScalarDouble, Min: 0.5, Max: 2.0,
            Cost: AnimatableParamCost.Moderate),
        new("MandelboxMinRadius", AnimatableParamKind.ScalarDouble, Min: 0.1, Max: 1.0,
            Cost: AnimatableParamCost.Moderate),
        new("MandelboxIterations", AnimatableParamKind.ScalarInt, Min: 4, Max: 32,
            Cost: AnimatableParamCost.Moderate),
    };

    // #2229
    private static readonly AnimatableParamDescriptor[] _amazingOctahedronList =
    {
        new("AmazingOctaScale", AnimatableParamKind.ScalarDouble, Min: 0.5, Max: 2.0,
            Cost: AnimatableParamCost.Moderate,
            Notes: "Negative scales fill most of space."),
        new("AmazingOctaFold", AnimatableParamKind.ScalarDouble, Min: 0.3, Max: 1.0,
            Cost: AnimatableParamCost.Moderate,
            Notes: "Smaller folds need a lower step factor (AmazingOctaDeMultiplier)."),
        new("AmazingOctaInversionRadius", AnimatableParamKind.ScalarDouble, Min: 0.5, Max: 2.0,
            Cost: AnimatableParamCost.Moderate),
        new("AmazingOctaShellRadius", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0,
            Cost: AnimatableParamCost.Moderate),
        new("AmazingOctaJuliaX", AnimatableParamKind.ScalarDouble, Min: -1.5, Max: 1.5,
            Cost: AnimatableParamCost.Moderate,
            Notes: "Julia mode only."),
        new("AmazingOctaJuliaY", AnimatableParamKind.ScalarDouble, Min: -1.5, Max: 1.5,
            Cost: AnimatableParamCost.Moderate),
        new("AmazingOctaJuliaZ", AnimatableParamKind.ScalarDouble, Min: -1.5, Max: 1.5,
            Cost: AnimatableParamCost.Moderate),
        new("AmazingOctaIterations", AnimatableParamKind.ScalarInt, Min: 4, Max: 40,
            Cost: AnimatableParamCost.Moderate),
    };

    private static readonly AnimatableParamDescriptor[] _kifsList =
    {
        new("KifsScale", AnimatableParamKind.ScalarDouble, Min: 0.5, Max: 4.0,
            Cost: AnimatableParamCost.Moderate),
        new("KifsOffsetX", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0,
            Cost: AnimatableParamCost.Moderate),
        new("KifsOffsetY", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0,
            Cost: AnimatableParamCost.Moderate),
        new("KifsOffsetZ", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 2.0,
            Cost: AnimatableParamCost.Moderate),
        new("KifsIterations", AnimatableParamKind.ScalarInt, Min: 4, Max: 32,
            Cost: AnimatableParamCost.Moderate),
    };

    private static readonly AnimatableParamDescriptor[] _quaternionJuliaList =
    {
        new("QJuliaCX", AnimatableParamKind.ScalarDouble, Min: -1.0, Max: 1.0,
            Cost: AnimatableParamCost.Moderate),
        new("QJuliaCY", AnimatableParamKind.ScalarDouble, Min: -1.0, Max: 1.0,
            Cost: AnimatableParamCost.Moderate),
        new("QJuliaCZ", AnimatableParamKind.ScalarDouble, Min: -1.0, Max: 1.0,
            Cost: AnimatableParamCost.Moderate),
        new("QJuliaCW", AnimatableParamKind.ScalarDouble, Min: -1.0, Max: 1.0,
            Cost: AnimatableParamCost.Moderate),
        new("QJuliaSliceW", AnimatableParamKind.ScalarDouble, Min: -1.0, Max: 1.0,
            Cost: AnimatableParamCost.Moderate,
            Notes: "Slices through the 4D set — the iconic quaternion morph."),
    };

    private static readonly AnimatableParamDescriptor[] _quaternionMandelbrotList =
    {
        new("QMandelSliceW", AnimatableParamKind.ScalarDouble, Min: -1.0, Max: 1.0,
            Cost: AnimatableParamCost.Moderate,
            Notes: "Slices through the 4D set."),
    };

    private static readonly AnimatableParamDescriptor[] _kleinianList =
    {
        new("KleinianSphereScale", AnimatableParamKind.ScalarDouble, Min: 0.5, Max: 1.5,
            Cost: AnimatableParamCost.Moderate),
        new("KleinianIterations", AnimatableParamKind.ScalarInt, Min: 4, Max: 32,
            Cost: AnimatableParamCost.Moderate),
    };

    // Wada mirror spheres (#1440): shrinking the balls opens the gaps and the
    // basins simplify; reflectance fades the deep-scattered boundary.
    // #1923 — black hole shadows: separation and masses (the eyebrows grow as the holes
    // close in) and the camera angles. Every change re-traces every ray.
    private static readonly AnimatableParamDescriptor[] _blackHoleShadowList =
    {
        new("BlackHoleSeparation", AnimatableParamKind.ScalarDouble, Min: 0.2, Max: 20.0,
            Notes: "Coordinate separation of the holes: closer holes grow bigger eyebrows."),
        new("BlackHoleMass1", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: 4.0, Notes: "Mass of hole 1."),
        new("BlackHoleMass2", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: 4.0, Notes: "Mass of hole 2 (Binary)."),
        new("BlackHoleInclination", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 180.0,
            Notes: "Camera inclination from the -z axis in degrees (90 = side-on)."),
        new("BlackHoleAzimuth", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 360.0, Notes: "Camera azimuth about z in degrees."),
        new("BlackHoleCameraDistance", AnimatableParamKind.ScalarDouble, Min: 5.0, Max: 200.0,
            Notes: "#1928 — camera distance (pinhole: the holes grow as it closes in; parallel: little change)."),
        new("BlackHoleChannelScale", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: 10.0,
            Notes: "#1924 — palette density of the colouring channel (stripes per unit)."),
        new("BlackHoleSkyRotation", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 360.0,
            Notes: "#1925 — turns the sky behind the holes (watch the lensed copies move)."),
    };

    // #1942 — Hénon-Heiles exit basins: the energy (the main dial: the boundaries thin as it
    // rises) and the fixed launch angle. Every change re-traces every launch.
    private static readonly AnimatableParamDescriptor[] _henonHeilesList =
    {
        new("HenonHeilesEnergy", AnimatableParamKind.ScalarDouble, Min: 0.17, Max: 1.0,
            Notes: "Launch energy: just above 1/6 the transients are long, higher energies thin the boundaries."),
        new("HenonHeilesLaunchAngle", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 360.0,
            Notes: "FixedAngle launch direction in degrees."),
        new("HenonHeilesChannelScale", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: 10.0,
            Notes: "Palette density of the colouring channel."),
        new("PhysicsLagrangianWindow", AnimatableParamKind.ScalarDouble, Min: 0.01, Max: 1000.0, Notes: "#2263 Lagrangian colourings: how far along the orbit to measure, in each direction."),
    };

    // #1943 — restricted three-body: the mass ratio (both views) and the Jacobi constant
    // (Fates: lower C opens the necks round L1-L3). Every change re-traces every pixel.
    private static readonly AnimatableParamDescriptor[] _threeBodyList =
    {
        new("ThreeBodyMassRatio", AnimatableParamKind.ScalarDouble, Min: 0.001, Max: 0.5,
            Notes: "Mass ratio of the smaller primary (0.5 = Copenhagen)."),
        new("ThreeBodyJacobi", AnimatableParamKind.ScalarDouble, Min: 2.0, Max: 4.5,
            Notes: "Jacobi constant of every launch: lower values carry more energy and open the escape necks."),
        new("ThreeBodyLaunchAngle", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 360.0,
            Notes: "FixedAngle launch direction in degrees."),
        new("PhysicsChannelScale", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: 10.0, Notes: "#2262 palette density of the colouring channel (stripes per unit)."),
        new("PhysicsLagrangianWindow", AnimatableParamKind.ScalarDouble, Min: 0.01, Max: 1000.0, Notes: "#2263 Lagrangian colourings: how far along the orbit to measure, in each direction."),
    };

    // #1944 — magnetised black hole: the interaction strength (both views), and the
    // Meridional energy / angular momentum / launch angle. Every change re-traces every pixel.
    private static readonly AnimatableParamDescriptor[] _magBhList =
    {
        new("MagBhField", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0,
            Notes: "Interaction strength b = qB r_g / 2m: stronger fields mix the exits more."),
        new("MagBhEnergy", AnimatableParamKind.ScalarDouble, Min: 1.0, Max: 4.0,
            Notes: "Energy of every launch (Meridional view)."),
        new("MagBhAngularMomentum", AnimatableParamKind.ScalarDouble, Min: -5.0, Max: 5.0,
            Notes: "Axial angular momentum of every launch (Meridional view)."),
        new("MagBhLaunchAngle", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 360.0,
            Notes: "Meridional launch direction in degrees."),
        new("PhysicsChannelScale", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: 10.0, Notes: "#2262 palette density of the colouring channel (stripes per unit)."),
    };

    // #1945 — spinning binaries: spin magnitudes, spin azimuths and the initial speed. Every
    // change re-integrates every binary (slow).
    private static readonly AnimatableParamDescriptor[] _spinBinList =
    {
        new("SpinBinChi1", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0, Notes: "Spin of body 1 (S1/m1²)."),
        new("SpinBinChi2", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0, Notes: "Spin of body 2 (S2/m2²)."),
        new("SpinBinPhi1", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 360.0, Notes: "Azimuth of spin 1 in degrees."),
        new("SpinBinVelocity", AnimatableParamKind.ScalarDouble, Min: 0.1, Max: 0.7, Notes: "Initial relative speed."),
        new("PhysicsChannelScale", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: 10.0, Notes: "#2262 palette density of the colouring channel (stripes per unit)."),
    };

    // #1946 — Mixmaster: the exit threshold and the Anisotropy launch rates.
    private static readonly AnimatableParamDescriptor[] _mixmasterList =
    {
        new("MixUExit", AnimatableParamKind.ScalarDouble, Min: 3.0, Max: 16.0, Notes: "Exit once a Kasner epoch has u above this."),
        new("MixAlphaDot", AnimatableParamKind.ScalarDouble, Min: 1.0, Max: 20.0, Notes: "(ln a)' of the Anisotropy launch."),
        new("MixOmega", AnimatableParamKind.ScalarDouble, Min: -3.0, Max: 0.0, Notes: "Volume variable Omega of the Anisotropy launch."),
        new("PhysicsChannelScale", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: 10.0, Notes: "#2262 palette density of the colouring channel (stripes per unit)."),
    };

    // #1947 — black hole + ring: the ring mass (the regular -> chaotic transition), its radius and
    // the orbits' energy. Every frame re-integrates every orbit.
    private static readonly AnimatableParamDescriptor[] _bhRingList =
    {
        new("BhRingMass", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 2.0, Notes: "Ring mass / black hole mass: 0 is plain Schwarzschild (integrable)."),
        new("BhRingRadius", AnimatableParamKind.ScalarDouble, Min: 6.0, Max: 40.0, Notes: "Ring radius in units of M."),
        new("BhRingEnergy", AnimatableParamKind.ScalarDouble, Min: 0.9, Max: 1.0, Notes: "Specific energy of the orbits."),
        new("PhysicsChannelScale", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: 10.0, Notes: "#2262 palette density of the colouring channel (stripes per unit)."),
    };

    // #1948 — microlensing: convergence and shear.
    // #2021 — Cosmic Web: the orbit camera (re-splats only) and the hierarchy's size ratio (regenerates).
    private static readonly AnimatableParamDescriptor[] _cosmicWebList =
    {
        new("CosmicWebCameraDistance", AnimatableParamKind.ScalarDouble, Min: 0.3, Max: 20.0, Notes: "Camera distance from the box centre, in box sides."),
        new("CosmicWebCameraTheta", AnimatableParamKind.ScalarDouble, Min: -System.Math.PI, Max: System.Math.PI, Notes: "Camera azimuth about the z axis."),
        new("CosmicWebCameraPhi", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: System.Math.PI - 0.05, Notes: "Camera polar angle from +z."),
        new("CosmicWebLambda", AnimatableParamKind.ScalarDouble, Min: 1.2, Max: 3.0, Notes: "Size ratio of successive levels: D = log eta / log lambda. Regenerates the points every frame."),
        new("CosmicWebDepthFade", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0, Notes: "How much the back of the box is dimmed."),
        new("CosmicWebGrowth", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 3.0, Notes: "Zel'dovich growth factor D: 0 is the uniform grid, about 1 shell crossing. Re-displaces only (the field is cached)."),
    };

    private static readonly AnimatableParamDescriptor[] _microlensingList =
    {
        new("MicroKappaStars", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 2.0, Notes: "Convergence in stars."),
        new("MicroKappaSmooth", AnimatableParamKind.ScalarDouble, Min: -1.0, Max: 2.0, Notes: "Smooth convergence."),
        new("MicroShear", AnimatableParamKind.ScalarDouble, Min: -1.5, Max: 1.5, Notes: "External shear."),
    };

    // #1997 — User Hamiltonian: the constraint value and the sector offset.
    private static readonly AnimatableParamDescriptor[] _userHamiltonianList =
    {
        new("UserHamEnergy", AnimatableParamKind.ScalarDouble, Min: -10.0, Max: 10.0, Notes: "The constraint value h0 of H."),
        new("UserHamSectorOffset", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 360.0, Notes: "Angle of exit sector 0's centre, degrees."),
        new("PhysicsChannelScale", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: 10.0, Notes: "#2262 palette density of the colouring channel (stripes per unit)."),
        new("PhysicsLagrangianWindow", AnimatableParamKind.ScalarDouble, Min: 0.01, Max: 1000.0, Notes: "#2263 Lagrangian colourings: how far along the orbit to measure, in each direction."),
    };

    // #2161 — User System: the eight param slots (bound to the system text's params in order) and
    // the time limit. Slot ranges are wide; the form's sliders use each param's declared range.
    private static readonly AnimatableParamDescriptor[] _userSystemList =
    {
        new("UserSysP0", AnimatableParamKind.ScalarDouble, Min: -100.0, Max: 100.0, Notes: "The system's 1st declared param."),
        new("UserSysP1", AnimatableParamKind.ScalarDouble, Min: -100.0, Max: 100.0, Notes: "The system's 2nd declared param."),
        new("UserSysP2", AnimatableParamKind.ScalarDouble, Min: -100.0, Max: 100.0, Notes: "The system's 3rd declared param."),
        new("UserSysP3", AnimatableParamKind.ScalarDouble, Min: -100.0, Max: 100.0, Notes: "The system's 4th declared param."),
        new("UserSysP4", AnimatableParamKind.ScalarDouble, Min: -100.0, Max: 100.0, Notes: "The system's 5th declared param."),
        new("UserSysP5", AnimatableParamKind.ScalarDouble, Min: -100.0, Max: 100.0, Notes: "The system's 6th declared param."),
        new("UserSysP6", AnimatableParamKind.ScalarDouble, Min: -100.0, Max: 100.0, Notes: "The system's 7th declared param."),
        new("UserSysP7", AnimatableParamKind.ScalarDouble, Min: -100.0, Max: 100.0, Notes: "The system's 8th declared param."),
        new("UserSysMaxTime", AnimatableParamKind.ScalarDouble, Min: 1.0, Max: 100000.0, Notes: "Time limit of every launch."),
        new("UserSysLaunchC", AnimatableParamKind.ScalarDouble, Min: -1000.0, Max: 1000.0, Notes: "#2167 the third launch variable's value (launch x y z): sweeps the slice through the launch volume."),
        new("UserSysShadeByTime", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0, Notes: "#2257 Fate colouring: how much darker the latest outcomes are."),
        new("UserSysChannelScale", AnimatableParamKind.ScalarDouble, Min: 0.01, Max: 100.0, Notes: "#2257 palette scale of the Time / Steps / Energy drift colourings (cycles the palette)."),
        new("PhysicsLagrangianWindow", AnimatableParamKind.ScalarDouble, Min: 0.01, Max: 1000.0, Notes: "#2263 Lagrangian colourings: how far along the orbit to measure, in each direction."),
    };

    // #2167 — User System Volume: the params, the time limit, the opacity and the orbit camera.
    // A param or time-limit key re-traces the whole grid every frame (slow); camera keys only re-march.
    private static readonly AnimatableParamDescriptor[] _userSystemVolumeList =
    {
        new("UserSysP0", AnimatableParamKind.ScalarDouble, Min: -100.0, Max: 100.0, Notes: "The system's 1st declared param (re-traces the grid)."),
        new("UserSysP1", AnimatableParamKind.ScalarDouble, Min: -100.0, Max: 100.0, Notes: "The system's 2nd declared param (re-traces the grid)."),
        new("UserSysP2", AnimatableParamKind.ScalarDouble, Min: -100.0, Max: 100.0, Notes: "The system's 3rd declared param (re-traces the grid)."),
        new("UserSysP3", AnimatableParamKind.ScalarDouble, Min: -100.0, Max: 100.0, Notes: "The system's 4th declared param (re-traces the grid)."),
        new("UserSysMaxTime", AnimatableParamKind.ScalarDouble, Min: 1.0, Max: 100000.0, Notes: "Time limit of every launch (re-traces the grid)."),
        new("UserSysVolumeOpacity", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1000.0, Notes: "Extinction per box side of a drawn cell."),
        new("UserSysVolumeCameraDistance", AnimatableParamKind.ScalarDouble, Min: 0.3, Max: 20.0, Notes: "Camera distance from the box centre, in box sides."),
        new("UserSysVolumeCameraTheta", AnimatableParamKind.ScalarDouble, Min: -System.Math.PI, Max: System.Math.PI, Notes: "Camera azimuth about the z axis."),
        new("UserSysVolumeCameraPhi", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: System.Math.PI - 0.05, Notes: "Camera polar angle from +z."),
    };

    // #1994 — User Potential: the energy, the launch angle and the sector offset.
    private static readonly AnimatableParamDescriptor[] _userPotentialList =
    {
        new("UserPotentialEnergy", AnimatableParamKind.ScalarDouble, Min: -10.0, Max: 10.0, Notes: "Energy E of every launch."),
        new("UserPotentialLaunchAngle", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 360.0, Notes: "FixedAngle launch direction, degrees."),
        new("UserPotentialSectorOffset", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 360.0, Notes: "Angle of exit sector 0's centre, degrees."),
        new("PhysicsChannelScale", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: 10.0, Notes: "#2262 palette density of the colouring channel (stripes per unit)."),
        new("PhysicsLagrangianWindow", AnimatableParamKind.ScalarDouble, Min: 0.01, Max: 1000.0, Notes: "#2263 Lagrangian colourings: how far along the orbit to measure, in each direction."),
    };

    // #1713 — Math Plane 3D: the orbit camera.
    private static readonly AnimatableParamDescriptor[] _mathPlane3DList =
    {
        new("MathPlane3DCameraDistance", AnimatableParamKind.ScalarDouble, Min: 1.0, Max: 60.0, Notes: "Camera distance from the target."),
        new("MathPlane3DCameraTheta", AnimatableParamKind.ScalarDouble, Min: -System.Math.PI, Max: System.Math.PI, Notes: "Camera azimuth about +z (radians)."),
        new("MathPlane3DCameraPhi", AnimatableParamKind.ScalarDouble, Min: 0.05, Max: System.Math.PI - 0.05, Notes: "Camera polar angle from +z (radians)."),
        new("MathPlane3DT", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 1.0,
            Notes: "Map progress: 0 = identity, 1 = the full 3x3 matrix. Animate 0 to 1 to watch space transform."),
        new("MathPlane3DM11", AnimatableParamKind.ScalarDouble, Min: -4.0, Max: 4.0, Notes: "Matrix row 1, column 1 (i-hat's x)."),
        new("MathPlane3DM12", AnimatableParamKind.ScalarDouble, Min: -4.0, Max: 4.0, Notes: "Matrix row 1, column 2 (j-hat's x)."),
        new("MathPlane3DM13", AnimatableParamKind.ScalarDouble, Min: -4.0, Max: 4.0, Notes: "Matrix row 1, column 3 (k-hat's x)."),
        new("MathPlane3DM21", AnimatableParamKind.ScalarDouble, Min: -4.0, Max: 4.0, Notes: "Matrix row 2, column 1 (i-hat's y)."),
        new("MathPlane3DM22", AnimatableParamKind.ScalarDouble, Min: -4.0, Max: 4.0, Notes: "Matrix row 2, column 2 (j-hat's y)."),
        new("MathPlane3DM23", AnimatableParamKind.ScalarDouble, Min: -4.0, Max: 4.0, Notes: "Matrix row 2, column 3 (k-hat's y)."),
        new("MathPlane3DM31", AnimatableParamKind.ScalarDouble, Min: -4.0, Max: 4.0, Notes: "Matrix row 3, column 1 (i-hat's z)."),
        new("MathPlane3DM32", AnimatableParamKind.ScalarDouble, Min: -4.0, Max: 4.0, Notes: "Matrix row 3, column 2 (j-hat's z)."),
        new("MathPlane3DM33", AnimatableParamKind.ScalarDouble, Min: -4.0, Max: 4.0, Notes: "Matrix row 3, column 3 (k-hat's z)."),
        // #2217 — the scene script's clock (seconds); a Linear track plays the script.
        new("MathPlane3DScriptTime", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 60.0, Notes: "Script time in seconds (scripted 3D scenes)."),
    };

    private static readonly AnimatableParamDescriptor[] _mirrorSpheresList =
    {
        new("MirrorSpheresRadiusScale", AnimatableParamKind.ScalarDouble, Min: 0.5, Max: 1.0,
            Cost: AnimatableParamCost.Moderate,
            Notes: "Ball radius / touching radius; 1 = the touching 1999 stack."),
        new("MirrorSpheresReflectance", AnimatableParamKind.ScalarDouble, Min: 0.3, Max: 1.0,
            Cost: AnimatableParamCost.Moderate),
    };

    private static readonly AnimatableParamDescriptor[] _bicomplexList =
    {
        new("BicomplexSliceW", AnimatableParamKind.ScalarDouble, Min: -1.0, Max: 1.0,
            Cost: AnimatableParamCost.Moderate,
            Notes: "Slices through the 4D bicomplex set."),
    };

    private static readonly AnimatableParamDescriptor[] _coquaternionList =
    {
        new("CoquaternionSliceW", AnimatableParamKind.ScalarDouble, Min: -1.0, Max: 1.0,
            Cost: AnimatableParamCost.Moderate,
            Notes: "Slices through the 4D coquaternion (split-quaternion) set."),
    };

    // Dual-orbit volume (#972): s.y is the fourth coordinate of the (z0, s) space
    // the volume slices — sweeping it twists / re-forms every Julia layer.
    private static readonly AnimatableParamDescriptor[] _dualOrbitVolumeList =
    {
        new("DualOrbitVolumeSY", AnimatableParamKind.ScalarDouble, Min: -0.8, Max: 0.8,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Im s of every layer — slices the 4D (z0, s) space; 0 = mirror-symmetric real stack."),
        new("DualOrbitVolumeSXCenter", AnimatableParamKind.ScalarDouble, Min: -2.0, Max: 0.5,
            Cost: AnimatableParamCost.Expensive,
            Notes: "Slides the s.x sweep window vertically through the stack."),
    };

    private static readonly AnimatableParamDescriptor[] _userEquationList =
    {
        new("UserEquationRotationDegrees", AnimatableParamKind.ScalarDouble, Min: 0.0, Max: 360.0,
            Notes: "Cycles through a full rotation. Wrap is at 360.",
            Wraps: true),
    };
}
