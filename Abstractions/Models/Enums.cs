// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

namespace FracturingFog
{
    public enum QualityLevel { Fast, Normal, High, Ultra }

    /// <summary>#1629 (epic #1623) — the CPU deep-zoom evaluator: the period-synchronised
    /// LA stages or today's BLA rows. Auto uses LA where it was measured faster, at zoom ≥ 1e30
    /// (Docs/Technical/Period-Synchronised-LA-DesignPlan.md §4.5).</summary>
    public enum DeepLaMode { Off, Auto, On }

    /// <summary>#2127 — how the User Equation, Sandbox and Compile &amp; Load calculators turn an escape into a
    /// fractional (smooth) iteration count. <see cref="Quadratic"/> assumes |z| grows as |z|², as every
    /// escape-time family here does. <see cref="Measured"/> takes the degree from the pixel's own last two
    /// iterates, so the bands and the surface normals join for any map (David Makin's calculated divergence,
    /// bibliography: makin-auto-power). <see cref="Auto"/> (default) measures it where the exponent of a power
    /// changes along the orbit or over the frame, as in <c>cos(3*z + 1)^(2*n) + c</c>.</summary>
    public enum EquationSmoothing { Auto, Quadratic, Measured }

    /// <summary>#2129 — what colours a pixel of a random User Equation that is run several times
    /// (<c>UserEquationSamples</c>): the share of its runs that escaped, their mean smooth iteration count, or the
    /// standard deviation of that count.</summary>
    public enum EscapeStatistic { Fraction, MeanSmooth, Spread }

    /// <summary>#610 — how a poster / wallpaper render at an aspect different from
    /// the on-screen window reconciles the framing. The calculator maps the complex
    /// plane by the longest pixel axis (<c>scale = 3.5/max(W,H)/Zoom</c>), so a
    /// cross-aspect export otherwise crops the short axis (top/bottom for an
    /// ultrawide wallpaper, sides for a portrait poster).
    /// <list type="bullet">
    /// <item><see cref="Aspect"/> (default) — carry the on-screen Zoom through
    /// unchanged; the short axis is cropped. Byte-identical to the pre-#610 export.</item>
    /// <item><see cref="View"/> — rescale Zoom so the whole on-screen view stays
    /// inside the output; the wider axis reveals MORE fractal instead of cropping.</item>
    /// <item><see cref="Letterbox"/> — contain the on-screen view exactly (no extra
    /// fractal), padding the surround bars with the out-of-bounds colour (#615).</item>
    /// </list></summary>
    public enum PosterAspectMode { Aspect, View, Letterbox }

    /// <summary>Tone curve applied to the raw smooth-iteration count before it
    /// is used as a 3D height field by the Oblique 3D raymarch (#130). The raw
    /// count is unbounded at the fractal boundary; the curve tames boundary
    /// dwell into terrain-like relief. <see cref="Log"/> is the default
    /// (heaviest compression); <see cref="Linear"/> is the un-tamed original.</summary>
    public enum HeightCurve2D { Linear, Sqrt, Log }

    /// <summary>Which per-pixel scalar field drives the 2D relief height (roadmap
    /// S11, #592). <see cref="Smooth"/> (default) = the smooth iteration count, the
    /// original relief source. <see cref="Trap"/> = the orbit-trap min-distance field
    /// (<c>MandelbrotCalculator.TrapBuffer</c>, populated when an orbit-trap theme is
    /// active) — literal 3D orbit-trap topography (Ring → concentric ridges, Hexagon →
    /// a hex lattice). <see cref="Blend"/> = a lerp of the two by
    /// <c>Relief2DHeightBlend</c>. Trap / Blend need an orbit-trap theme active; with
    /// none the trap field is empty and relief falls back to Smooth.
    /// <see cref="Distance"/> (#1029) = height from the exterior distance estimate to
    /// the set, in view units: the set is a raised plateau and filaments are ridges
    /// that fall away with distance (<c>Relief2DDistanceFalloff</c>). Needs a
    /// calculator that fills a distance buffer (Mandelbrot, escape-time family);
    /// others fall back to Smooth.</summary>
    /// <see cref="PrimeTerrace"/> (#1489) = terraces that step up at each prime escape
    /// count (height pi(n), tread width = prime gap) plus a distance-estimate ramp toward
    /// the set, so each tread tilts toward the set; the distance ramp's direction gives
    /// creases where two boundary points are equally near. Needs the integer escape count
    /// (Mandelbrot, escape-time family); others fall back to Smooth.
    /// <see cref="Physical"/> (#2282) = a physical field of a physics family
    /// (<c>Relief2DPhysicalField</c>): the potential its bodies move in, or the time to the outcome.
    /// Views without that field fall back to Smooth (<c>ReliefPhysicalFields.Refusal</c>).
    public enum ReliefHeightSource { Smooth, Trap, Blend, Distance, PrimeTerrace, Physical }

    /// <summary>#2282 — which physical field the <see cref="ReliefHeightSource.Physical"/> height is.
    /// <see cref="Potential"/>: the family's (effective) potential, high where the energy needed is high.
    /// <see cref="Time"/>: the time, orbits or Newton iterations to the outcome.</summary>
    public enum PhysicalHeightField { Potential, Time }

    /// <summary>How the Relief 3D raymarch turns the processed height field into
    /// world height (#1026). <see cref="Peak"/> (default, the original) scales the
    /// tallest cell in view to the full relief height and subtracts an automatic
    /// baseline every frame, so one needle panning into view flattens the rest.
    /// <see cref="Robust"/> scales a high percentile instead, so isolated needles no
    /// longer set the scale; anything above it is softly capped (#1035). <see cref="Fixed"/> uses the stored
    /// <c>Relief2DHeightRef</c> / <c>Relief2DHeightBaseline</c>, so the same field
    /// value always renders at the same height across pans, zooms and windows.</summary>
    public enum ReliefHeightMode { Peak, Robust, Fixed }

    /// <summary>Where the Relief 3D raymarch measures its hit tolerance from
    /// (#1027). The tolerance is one pixel's footprint at the ray's distance, so it
    /// grows with distance and thin far filaments merge into the floor.
    /// <see cref="Camera"/> (default, the original) measures from the camera, so it
    /// loosens with distance. <see cref="Uniform"/> measures it once, at the nearest
    /// point of the terrain, and holds it there: the whole terrain resolves detail as
    /// finely as its nearest edge, near and far alike.</summary>
    public enum ReliefDetailAnchor { Camera, Uniform }

    /// <summary>Tile shape for the RandomTile (Bourke random space-filling)
    /// calculator. All shapes are inscribed in the placement circumradius and
    /// carry the same radial-dome relief; only the paint mask differs.</summary>
    public enum RandomTileShape { Circle, Square, Triangle }

    /// <summary>Obstacle arrangement for the ChaoticBilliard (#627) scatterer.
    /// All arrangements are circular mirror disks; only the placement differs.
    /// <see cref="ThreeDisk"/> is the classic well-studied three-disk scatterer
    /// (Cantor set of trapped trajectories); <see cref="NDisk"/> scatters
    /// <c>BilliardDiskCount</c> disks pseudo-randomly (seeded) inside the play
    /// region; <see cref="Ring"/> places the disks evenly on a circle;
    /// <see cref="Custom"/> (#1504) is an explicit disk list
    /// (<c>BilliardCustomDisks</c>), edited by dragging disks in the ray-path inset.
    /// <see cref="Polygon"/> (#1538) puts <c>BilliardDiskCount</c> disks on a regular polygon of
    /// <c>BilliardPolygonSides</c> sides: one on each corner, the rest spread evenly along the edges.
    /// <see cref="SquareLattice"/> / <see cref="HexLattice"/> (#1539) take the <c>BilliardDiskCount</c>
    /// sites of a square / triangular grid nearest the origin, <c>BilliardSeparation</c> apart: the
    /// periodic Lorentz gas, cut to a finite patch.
    /// Appended last: the region snapshot stores the int value.</summary>
    public enum BilliardGeometry { ThreeDisk, NDisk, Ring, Custom, Polygon, SquareLattice, HexLattice }

    /// <summary>How a ChaoticBilliard pixel maps to a launch initial condition (#1445).
    /// <see cref="FarField"/> launches from outside the scatterer: impact parameter b
    /// along x, incoming angle phi along y. Each disk's first-hit shadow is a sine band in
    /// (b, phi), so the view is dominated by those bands and the chaotic set is thin.
    /// <see cref="PhaseSpace"/> is the Birkhoff section: the ray leaves the surface of
    /// disk 0, x = boundary angle (x * pi/2 radians, so zoom 1 spans the whole circle),
    /// y = sine of the outgoing angle to the surface normal (|y| &lt; 1). The chaotic set
    /// fills a large part of this view.</summary>
    public enum BilliardLaunchMode { FarField, PhaseSpace }

    /// <summary>How a ChaoticBilliard escape is classified into a gate (#1445).
    /// <see cref="Sector"/> buckets the exit direction into <c>BilliardGateCount</c>
    /// equal compass sectors starting at +x (the #627 behaviour). <see cref="ExitGap"/>
    /// buckets it into the n sectors centred on the gaps between the n ring disks
    /// (ThreeDisk / Ring), so the colours are the exit basins of the scatterer and
    /// rotate with it. NDisk has no ring gaps and falls back to Sector.</summary>
    public enum BilliardGateMode { Sector, ExitGap }

    /// <summary>How <see cref="FractalType.BilliardRays"/> (#1506) emits its rays into the
    /// disk array. Every sweep is deterministic for a given seed.
    /// <see cref="BSweep"/> (default): impact parameter b swept evenly across the play
    /// circle, at <c>BilliardRaysAngleCount</c> incoming directions spaced evenly round
    /// the circle from <c>BilliardRaysAngle</c> (one direction = one parallel beam).
    /// <see cref="AngleSweep"/>: an emitter swept round the play circle, each ray aimed
    /// inward within <c>BilliardRaysSpread</c> of the centre direction.
    /// <see cref="PointSource"/>: a fan from (<c>BilliardRaysSourceX</c>,
    /// <c>BilliardRaysSourceY</c>) over <c>BilliardRaysSpread</c> degrees centred on
    /// <c>BilliardRaysAngle</c>. <see cref="RandomFarField"/>: random (b, phi) far-field
    /// launches. <see cref="PhaseSpace"/>: random launches off the surface of disk 0
    /// (the ChaoticBilliard PhaseSpace section).</summary>
    public enum BilliardRaySweep { BSweep, AngleSweep, PointSource, RandomFarField, PhaseSpace }

    /// <summary>What colours a <see cref="FractalType.BilliardRays"/> pixel (#1507). Brightness is
    /// always the log ray density; this picks the hue.
    /// <see cref="Density"/>: the theme gradient over density (the S1 look).
    /// <see cref="Gate"/>: the length-weighted mix of the exit-gate colours of the rays crossing
    /// the pixel (theme gate colours when the theme is a billiard theme, else Okabe-Ito; trapped
    /// rays grey), so each exit basin's flow shows in its own colour.
    /// The rest are a length-weighted mean of one per-ray value, through the theme gradient:
    /// <see cref="Bounces"/> (log scale to the bounce cap), <see cref="PathLength"/>,
    /// <see cref="EntryAngle"/> / <see cref="ExitAngle"/> (travel direction, 0-360 degrees),
    /// <see cref="GateDistance"/> (gates between entry and exit, round the ring), and
    /// <see cref="SelfIntersects"/> (share of rays whose own path crosses itself). Rays with no
    /// value (no exit when trapped, no entry gate when launched inside the play circle) add
    /// brightness but not hue.</summary>
    public enum BilliardRayColorSource { Density, Gate, Bounces, PathLength, EntryAngle, ExitAngle, GateDistance, SelfIntersects }

    /// <summary>#1552 — the map a <see cref="FractalType.MathPlane"/> view applies to its
    /// plane and objects. <see cref="Matrix"/>: the 2x2 matrix MathPlaneM11..M22.
    /// #1553 <see cref="Complex"/>: the scene's <c>map "f(z)"</c>, with c =
    /// MathPlaneCRe + i MathPlaneCIm.</summary>
    public enum MathPlaneMapMode { None, Matrix, Complex }

    /// <summary>#1554 — a 2D escape-time family drawn under a Math Plane scene (the
    /// fractal backdrop), in the plain plane at the scene's view. Julia draws the
    /// Julia set of the plane's c (MathPlaneCRe / MathPlaneCIm), so dragging c moves
    /// both the orbit and the set; the others use their own params.
    /// #2000 — <see cref="HenonHeiles"/>, <see cref="ThreeBody"/> and <see cref="MagnetisedBlackHole"/>
    /// draw a scattering family's basin map, always in its physical plane (Hénon–Heiles Plane view,
    /// the three-body view as set, the magnetised hole's Meridional view), so trajectory paths
    /// (#1993) sit on the basins they belong to.</summary>
    public enum MathPlaneBackdrop { None, Mandelbrot, Julia, BurningShip, Tricorn, Multibrot, Phoenix, Magnet1, Magnet2, Glynn, Spider,
                                    HenonHeiles, ThreeBody, MagnetisedBlackHole,
                                    /* #2166 — the User System's basins (FractalParameters' UserSys*) */ UserSystem }

    /// <summary>#1552 — how <c>MathPlaneT</c> runs the map from the identity (t = 0) to
    /// the matrix (t = 1). <see cref="Linear"/>: (1 - t) I + t M, the usual grid morph.
    /// <see cref="Polar"/>: M = R S (rotation times stretch); the rotation angle and the
    /// stretch are interpolated, so a rotation turns instead of shrinking mid-way. Polar
    /// needs det M &gt; 0 and falls back to Linear otherwise.</summary>
    public enum MathPlaneInterpolation { Linear, Polar }

    /// <summary>What <see cref="FractalType.BilliardRays"/> draws (#1508): the ray paths, the points
    /// where rays cross, or the crossings over the paths; #1509 <see cref="Divergence"/>: where
    /// each ray parts from its sweep neighbour (alone, or <see cref="DivergenceOverPaths"/>).
    /// #1510 <see cref="Escaped"/>: each drawn ray is classed escaped (leaves through a gate without
    /// crossing any of the window's previous rays), crossing (crosses one) or trapped (never leaves);
    /// escaped rays' paths are drawn, crossings keep the crossing colouring.
    /// Appended: the region snapshot stores the int value.</summary>
    public enum BilliardRayMode { Paths, Crossings, Both, Divergence, DivergenceOverPaths, Escaped }

    /// <summary>How <see cref="BilliardRayMode.Escaped"/> colours the escaped rays' paths (#1510):
    /// by the gates between entry and exit, path length or bounces (as the matching
    /// <see cref="BilliardRayColorSource"/>), plain grey, or not at all (<see cref="Hidden"/>: only
    /// the crossings are drawn).</summary>
    public enum BilliardEscapedColour { GateDistance, PathLength, Bounces, Grey, Hidden }

    /// <summary>Which crossings count when <see cref="BilliardRayMode.Escaped"/> classes a ray (#1522).
    /// Rays leaving a convex mirror side by side nearly always cross right at its surface, so with
    /// <see cref="All"/> almost nothing escapes. <see cref="AwayFromMirrors"/> ignores crossings within
    /// <c>BilliardRaysEscapeDistance</c> disk radii of a mirror surface; <see cref="NonAdjacentLegs"/>
    /// ignores those where one ray's way to a mirror crosses the other's way from the same mirror.
    /// Only the class changes: every crossing is still drawn and counted.
    /// Appended: the region snapshot stores the int value.</summary>
    public enum BilliardEscapeRule { All, AwayFromMirrors, NonAdjacentLegs }

    /// <summary>The shape a Billiard Rays mirror gets in the relief height field (#1532):
    /// <see cref="Dome"/> a half sphere, <see cref="Cylinder"/> a flat top with straight walls,
    /// <see cref="Rounded"/> a flat top with a rounded rim.
    /// Appended: the region snapshot stores the int value.</summary>
    public enum BilliardDiskProfile { Dome, Cylinder, Rounded }

    /// <summary>What colours a divergence marker (#1509). Each ray is compared with the ray emitted
    /// just before it when their launches are neighbours (the same BSweep beam, or consecutive
    /// AngleSweep / PointSource rays); the marker sits on the last mirror point both rays bounced
    /// off before their hit sequences differ. <see cref="BounceDifference"/>: |bounces - bounces|.
    /// <see cref="GateChange"/>: 1 when they leave through different gates, else 0.
    /// <see cref="Separation"/>: distance between their next hits (or exits), where they have
    /// split. <see cref="CommonBounces"/>: how many mirrors they shared first.</summary>
    public enum BilliardDivergenceValue { BounceDifference, GateChange, Separation, CommonBounces }

    /// <summary>What colours a crossing (#1508). The current ray is the later one in sweep order,
    /// the previous ray the earlier. <see cref="Count"/>: the theme gradient over crossing count.
    /// <see cref="DeltaN"/>: current minus previous bounce count at the crossing (the segment index
    /// difference), signed. <see cref="Angle"/>: the acute angle between the two rays.
    /// <see cref="PreviousFromEntry"/> / <see cref="PreviousToExit"/> /
    /// <see cref="CurrentFromEntry"/> / <see cref="CurrentToExit"/>: path length along that ray from
    /// where it entered to the crossing, or from the crossing to where it left.</summary>
    public enum BilliardCrossingValue { Count, DeltaN, Angle, PreviousFromEntry, PreviousToExit, CurrentFromEntry, CurrentToExit }

    /// <summary>How the Wada mirror spheres (#1440) colour a pixel.
    /// <see cref="Basins"/> (S1): the exit opening's categorical colour, from the
    /// billiard theme or Okabe-Ito, darkened per bounce. <see cref="Photo"/> (#1441):
    /// the 1999 photograph's physics. Each opening is covered by a coloured board
    /// (<c>MirrorSpheresOpeningColors</c>) or open to the environment (the Lighting &amp; FX
    /// sky / HDRI). The camera's own opening is dark (<c>MirrorSpheresViewerBlack</c>).
    /// Every reflection keeps the Schlick-Fresnel share of the light
    /// (<c>MirrorSpheresFresnel</c>).</summary>
    public enum MirrorSpheresMode { Basins, Photo }

    /// <summary>How the Wada mirror spheres (#1444) sit in the view. <see cref="CubeCorners"/>
    /// (default): the balls at the even-parity (±1, ±1, ±1) corners with world +y up, so no
    /// ball is on top. <see cref="VertexUp"/>: the 1999 experiment's stack, with ball 0 on
    /// top of the other three (resting on the table). The camera's θ / φ then orbit around
    /// the vertical through the top ball, and the frame keeps that ball up.</summary>
    public enum MirrorSpheresOrientation { CubeCorners, VertexUp }

    /// <summary>Arithmetic precision tier for the PrecisionField (#628) diff
    /// renderer. The map z² + c is iterated at two tiers and the per-pixel
    /// divergence of the outcome is the image. <see cref="Float"/> (32-bit) and
    /// <see cref="Double"/> (64-bit) are the hardware types; <see cref="DoubleDouble"/>
    /// (~31 digits, FFMath.DD) and <see cref="QuadDouble"/> (~62 digits, FFMath.QD)
    /// are the software extended tiers. FF has no true MPFR — these fixed tiers
    /// stand in for the scoping doc's bit-depth sweep.</summary>
    public enum PrecisionTier { Float, Double, DoubleDouble, QuadDouble }

    /// <summary>How the PrecisionField (#628) renderer combines the per-pixel
    /// difference between the two tiers' escape outcomes into one scalar.</summary>
    public enum PrecisionDiffMetric
    {
        /// <summary>L2 distance over the normalised pair (Δ smooth-iteration,
        /// Δ escape-angle). The default — balances "escaped at a different time"
        /// against "escaped in a different direction".</summary>
        L2,
        /// <summary>Absolute difference of the smooth iteration count only.</summary>
        IterationOnly,
        /// <summary>Absolute difference of the escape angle arg(z) only.</summary>
        AngleOnly,
    }

    /// <summary>
    /// Background composited behind translucent 2D pixels when the interior
    /// (in-set) region carries alpha &lt; 255 (issue #96). Only consulted by the
    /// 2D present path; 3D raymarchers use <c>LightingFxData.SkyMode</c> instead.
    /// </summary>
    public enum Interior2DBackgroundMode
    {
        /// <summary>Grey checkerboard — the F10.5 see-through editing aid.
        /// Default so the on-screen look is unchanged from the alpha-preview
        /// behaviour and translucency always reads as "see-through".</summary>
        Checkerboard,
        /// <summary>Flat fill from <c>Interior2DBgTop</c>.</summary>
        SolidColor,
        /// <summary>Vertical two-colour gradient, top = <c>Interior2DBgTop</c>,
        /// bottom = <c>Interior2DBgBottom</c>.</summary>
        Gradient,
        /// <summary>Image backdrop sampled from <c>Interior2DBgImagePath</c>,
        /// stretched to fill the viewport. Shows through both translucent
        /// interior pixels and translucent exterior colour stops.</summary>
        Image,
        /// <summary>No composite — keep straight alpha. The on-screen present is
        /// forced opaque, so this reads as opaque interior on screen and is only
        /// meaningful for PNG export (which preserves the authored alpha).</summary>
        Transparent,
    }

    /// <summary>Entire transcendental map for the TranscendentalJulia (#854)
    /// family: z → λ·f(z). Each has an essential singularity at ∞ (no escape
    /// radius) so the bailout is on a single axis, not the modulus.</summary>
    public enum TranscendentalMap
    {
        /// <summary>λ·sin z. Bail on |Im z| &gt; R.</summary>
        Sine,
        /// <summary>λ·cos z. Bail on |Im z| &gt; R.</summary>
        Cosine,
        /// <summary>λ·exp z. Bail on Re z &gt; R.</summary>
        Exp,
    }

    /// <summary>Kleinian group preset — which Schottky sphere configuration the
    /// limit-set renderer inverts through (#875, epic #850). Each is a discrete
    /// group of sphere inversions; the calculator builds the generator list from
    /// the preset + <c>KleinianSphereScale</c> (+ <c>KleinianNecklaceCount</c> for
    /// the necklace). See Docs/Technical/Kleinian-Generalization-DesignPlan.md
    /// §3.6.</summary>
    public enum KleinianPreset
    {
        /// <summary>Four spheres of radius √2·s at the even-parity ±s cube corners
        /// — the shipped default (Tier 0, byte-identical to pre-#874).</summary>
        Tetrahedral,
        /// <summary>Six spheres of radius s/√2 at the ±axis face centres; each is
        /// tangent to its four neighbours (octahedral symmetry).</summary>
        Octahedral6,
        /// <summary>Eight spheres of radius s at all ±s cube corners; each is
        /// tangent to its three edge-neighbours (cubic symmetry).</summary>
        CubeCorner8,
        /// <summary>A planar ring of <c>KleinianNecklaceCount</c> spheres, each
        /// tangent to its two neighbours — the Indra's-Pearls "necklace" group
        /// (Mumford–Series–Wright).</summary>
        NecklaceN,
        /// <summary>A user-authored inversion sphere list
        /// (<c>KleinianCustomSpheres</c>), edited in the params panel (#876).
        /// Empty falls back to the tetrahedral group.</summary>
        Custom,
    }

    /// <summary>What drives the Kleinian surface base colour (#878). The 3D
    /// distance-estimator maps a scalar through the palette; this selects that
    /// scalar. <see cref="WordLength"/> and <see cref="LastGenerator"/> expose the
    /// descent word as colour — and make the inversion-iteration count visible
    /// (the long-open question #53).</summary>
    public enum KleinianColorSource
    {
        /// <summary>Sphere-trace step count + depth (the shipped default;
        /// byte-identical to pre-#878).</summary>
        Smooth,
        /// <summary>Number of inversion steps the descent ran at the hit point —
        /// bands the surface by how deep in the fundamental-domain tiling it sits.
        /// Directly responds to <c>KleinianIterations</c>.</summary>
        WordLength,
        /// <summary>Index of the last generator applied at the hit point — a
        /// distinct band per sphere (generator basins / parity).</summary>
        LastGenerator,
    }

    /// <summary>Which derived escape-space scalar the JulibrotPair (#864)
    /// field renders. Per parameter sample <c>s</c> two orbits run under
    /// <c>u→u²+s</c> from decoupled seeds (0 and the fixed <c>c</c>); the escape
    /// geometry of the pair (locations E_z/E_c, counts n_z/n_c) yields these
    /// scalars, written to the SmoothBuffer. See
    /// Docs/Technical/Theoretical-Fractal-RnD.md §3.6.</summary>
    /// <summary>The shared nonlinear map iterated by both JulibrotPair (#864)
    /// orbits. <see cref="ComplexPlane"/> (S1, default) is the 2D square
    /// <c>u→u²+s</c>; <see cref="Quaternion"/> (S3, #866) is the Hamilton square
    /// <c>q→q²+S</c> with <c>S=(0,s_x,s_y,s_z)</c> pure-imaginary — non-degenerate
    /// by construction (the seed-0 orbit stays in the 2D subalgebra along ŝ while
    /// the decoupled c-orbit explores a different plane). See §3.6.</summary>
    public enum DualOrbitMap
    {
        /// <summary>Complex square u→u²+s (2D field / Relief terrain).</summary>
        ComplexPlane,
        /// <summary>Quaternion square q→q²+S, S pure-imaginary (4D escape
        /// geometry; scalar/vector coupling).</summary>
        Quaternion,
    }

    /// <summary>Derived dual-orbit scalar. The first three read the raw escape
    /// location E, which sits at radius ≥ the bailout while s sits at ≤ 2 — so they
    /// depend on the bailout radius (artistic, not intrinsic). <see cref="GreenRatio"/>
    /// and <see cref="ExternalAngleDelta"/> are bailout-independent (#970).
    /// Append only: regions persist the numeric value.</summary>
    public enum DualOrbitField
    {
        /// <summary>|E_c − E_z| — the escape-location separation of the two orbits
        /// (the default; 0 where they escape together). Bailout-dependent.</summary>
        EscapeSeparation,
        /// <summary>|M − s|, M = (E_z + E_c)/2 — residual of the escape midpoint
        /// from the parameter point. Bailout-dependent (|M − s| ≈ |M|).</summary>
        MidpointResidual,
        /// <summary>∠(E_z − s, E_c − s) — the dual-orbit angle (0..π) between the
        /// two escape directions seen from s. Bailout-dependent.</summary>
        DualOrbitAngle,
        /// <summary>n_c − n_z — the escape-count difference (predictability-horizon
        /// / exit-channel field; a basin-boundary fractal).</summary>
        DeltaN,
        /// <summary>log2(G_c / G_z) — ratio of the two orbits' Green's functions
        /// (escape potentials), = n_z − n_c. Centred diverging scale of
        /// ±<c>DualOrbitRatioSpan</c> octaves. Bailout-independent (#970).</summary>
        GreenRatio,
        /// <summary>External angle of the c-orbit minus that of the z-orbit, in
        /// turns [0, 1), both read at level 1 (z_1 = s, c_1 = c² + s). With the image
        /// on s, the z-orbit angle is the Mandelbrot parameter external angle.
        /// Bailout-independent. ComplexPlane map only (#970).</summary>
        ExternalAngleDelta,
        /// <summary>Smooth escape count of the z-orbit (seed 0) alone — the
        /// critical-orbit reference. Needs only that orbit to escape (#971).</summary>
        EscapeTimeZ,
        /// <summary>Smooth escape count of the c-orbit alone. Needs only that orbit
        /// to escape, so it stays live where the critical orbit is bounded (s in
        /// the Mandelbrot set) — the field for Julia-plane and volume slices (#971).</summary>
        EscapeTimeC,
        // ── Pair-native fields (#1116, epic #1114 S2). Read per-iteration pair data
        // (D_n = c_n − z_n, σ_n = z_n + c_n) over the window before either orbit
        // escapes. Docs/Technical/DualOrbit-Coloring-RnD.md §3.B.
        /// <summary>Secant Lyapunov exponent λ = (1/N) Σ ln|z_k + c_k| — the finite-seed
        /// Lyapunov exponent of the pair. Live in EVERY region (no interior hole):
        /// inside M_c it tends to ln|μ|/p where the orbits share cycle phase and to 0
        /// where they lag. Diverging scale ±<c>DualOrbitLyapunovSpan</c>.</summary>
        SecantLyapunov,
        /// <summary>Time for the pair's separation to grow by the ratio
        /// <c>DualOrbitDivergenceRatio</c> (finite-size-Lyapunov / predictability
        /// horizon). Continuous (log-interpolated). Interior where it never does.</summary>
        DivergenceTime,
        /// <summary>Approach depth ln(|D_0| / min|D_n|) — how much closer than they
        /// started the two orbits ever get. Compressed 1 − e^(−depth/8).</summary>
        ClosestApproach,
        /// <summary>The step at which the closest approach happens (banded).</summary>
        ClosestApproachIndex,
        /// <summary>Unwrapped winding Σ arg(z_k + c_k) / 2π — how many turns the
        /// separation vector makes. One palette unit per turn, 0 = mid-palette.
        /// ComplexPlane only.</summary>
        PairWinding,
        /// <summary>|e|² / |m|² at the end of the window, m = (z + c)/2, e = (z − c)/2
        /// (the split-complex / bicomplex coordinates): how far the pair is from
        /// behaving as one orbit. log10, ±6 decades.</summary>
        MidpointPerturbation,
        /// <summary>Length of the shared binary itinerary (sign of Im) of the two
        /// orbits from step 1. ComplexPlane only.</summary>
        ItineraryAgreement,
        // ── Interior fields (#1121, epic #1114 S7): live where the critical orbit
        // has converged to an attracting cycle. ComplexPlane only.
        /// <summary>Phase lag k ∈ {0 … p−1}: the c-orbit tracks the critical orbit
        /// k steps ahead on the shared attracting p-cycle (c_N ≈ z_{N+k}). Raw k
        /// (use a cycling / categorical theme). Live where both orbits are bounded
        /// and on the cycle (M_c); the showcase is the CxCy (Julia) slice.</summary>
        PhaseLag,
        /// <summary>Phase lag as (k + ½)/p across the palette — the p classes get
        /// evenly spaced colours whatever the period.</summary>
        PhaseLagFraction,
        /// <summary>Period p of the attracting cycle of the critical orbit (live in
        /// the hyperbolic interior of M; the c-orbit is not needed).</summary>
        CyclePeriod,
        // ── Orbit colourings per orbit (#1117, epic #1114 S3). Live everywhere:
        // bounded orbits use the minimum / average over the whole orbit.
        /// <summary>Minimum distance of the z-orbit to the trap shape
        /// (<c>DualOrbitTrapShape</c>, FF's built-in trap SDFs), d/(d + scale).</summary>
        TrapZ,
        /// <summary>Trap distance of the c-orbit.</summary>
        TrapC,
        /// <summary>trap_c − trap_z, centred: mid-palette where the orbits come
        /// equally close to the trap.</summary>
        TrapDelta,
        /// <summary>Stripe average 0.5 + 0.5·sin(density·arg u) along the z-orbit
        /// (<c>DualOrbitStripeDensity</c>), smoothed across the escape step.</summary>
        StripeZ,
        /// <summary>Stripe average along the c-orbit.</summary>
        StripeC,
        /// <summary>StripeZ × StripeC — the two stripe families multiplied (moiré
        /// where they disagree).</summary>
        StripeInterference,
        /// <summary>Triangle-inequality average along the z-orbit.</summary>
        TiaZ,
        /// <summary>Triangle-inequality average along the c-orbit.</summary>
        TiaC,
        /// <summary>The active theme samples the z-orbit: any orbit-aware theme
        /// (orbit trap, stripe, TIA, curvature …) colours from that orbit. A plain
        /// theme gets the z-orbit's escape count.</summary>
        OrbitThemeZ,
        /// <summary>The active theme samples the c-orbit.</summary>
        OrbitThemeC,
        // ── Distance estimates + final-z decomposition (#1118, epic #1114 S4).
        // ComplexPlane only.
        /// <summary>Exterior distance estimate of the z-orbit's boundary in the
        /// image plane (the Mandelbrot set on the parameter plane), in pixels,
        /// d/(d + <c>DualOrbitDEScale</c>). No value on the c-plane slice (the
        /// z-orbit does not depend on c).</summary>
        DistanceZ,
        /// <summary>Distance estimate of the c-orbit's boundary (M_c on the
        /// parameter plane, the Julia set on the c-plane slice).</summary>
        DistanceC,
        /// <summary>Ink outlines on BOTH boundaries — the z-orbit's (M) and the
        /// c-orbit's (M_c) — over the z escape time, each with its own colour
        /// (<c>DualOrbitOutlineColorZ / C</c>, width <c>DualOrbitOutlineWidth</c>).</summary>
        DualOutline,
        /// <summary>Binary decomposition (sign of Im at escape) of each orbit,
        /// XOR-ed — the two decomposition grids interfere. Two classes (0 / 1),
        /// coloured by <c>DualOrbitLagColors</c> (categorical by default).</summary>
        BinaryXor,
        /// <summary>arg E_c − arg E_z of the raw escape points, in turns.
        /// Bailout-dependent (the intrinsic version is ExternalAngleDelta).</summary>
        FinalAngleDelta,
        /// <summary>Two-path interference intensity of the orbits' Böttcher phases
        /// Φ = G + 2πiθ: I/2 with I = 1 + cos(κ·ΔG)/cosh(2πγκ·Δθ) (#1126).
        /// κ = <c>DualOrbitInterferenceK</c> (animatable), γ =
        /// <c>DualOrbitInterferenceGamma</c>; η = <c>DualOrbitWhichPath</c> scales the
        /// cosine by (1 − η) (#1567); ℓ = <c>DualOrbitAngularMomentum</c> winds each
        /// path's phase by e^{i2πℓθ} (#1568). Both orbits must escape.</summary>
        PathInterference,
        /// <summary>Phase (turns) of the summed two-path amplitude (#1126).</summary>
        PathInterferencePhase,
        /// <summary>Shannon entropy of the outcome classes of N c-seeds in a disc of
        /// radius ρ round c (Daza et al. 2016 basin entropy), scaled by ln(#classes)
        /// (#1127). <c>DualOrbitEnsembleN</c> / <c>Radius</c> / <c>Sectors</c>.</summary>
        BasinEntropy,
        /// <summary>Uncertainty exponent α (Grebogi–McDonald–Ott–Yorke): slope of the
        /// fraction of disagreeing ε-pairs vs ε; α = 2 − D_boundary (1 = smooth
        /// boundary). α/2 on the palette; no value where &lt; 2 levels disagree (#1127).</summary>
        UncertaintyExponent,
        /// <summary>Finite-time Lyapunov exponent ln σ₁ / N of the pair map
        /// (s, c₀) ↦ (z_N, c_N) — ridges are coherent-structure analogues (#1128).
        /// Centred on <c>DualOrbitFtleSpan</c>.</summary>
        Ftle,
        /// <summary>ln(σ₁/σ₂) of the pair-map Jacobian — how unequally it stretches
        /// (#1128). Scaled by <c>DualOrbitAnisotropyScale</c>.</summary>
        JacobianAnisotropy,
        /// <summary>Path interference as a domain colouring (#1592): hue = the phase of
        /// the summed amplitude on the colour-blind-safe Phase Wheel, brightness = the
        /// intensity I/2. The height (Relief) is the intensity.</summary>
        PathInterferenceDomain,
        /// <summary>Path interference as a particle build-up (#1599): detections land with
        /// probability ∝ the intensity I and accumulate into the fringes (DetectionCount,
        /// DetectionSeed, DetectionDotRadius, DetectionGain). The height is the intensity.</summary>
        PathInterferenceDetections,
    }

    /// <summary>Orientation field the Dual-Orbit LIC flow texture follows (#1128).
    /// Append only.</summary>
    public enum DualOrbitLicSource
    {
        /// <summary>No flow texture.</summary>
        Off,
        /// <summary>arg(c_N − z_N): the direction of the orbit separation.</summary>
        SeparationDirection,
        /// <summary>The gradient of the coloured value.</summary>
        FieldGradient,
        /// <summary>Along the coloured value's level sets (⊥ the gradient).</summary>
        FieldContour,
    }

    /// <summary>Which two of the four dual-orbit coordinates (c-seed x/y, parameter
    /// s x/y) the image plane spans; the other two come from fixed parameters
    /// (<c>DualOrbitCSeedX/Y</c>, <c>DualOrbitSX/SY</c>). Every choice is a 2D slice
    /// of one field F(c0, s) with z0 = 0 (#971). Name order = (image X, image Y).
    /// Append only: regions persist the numeric value.</summary>
    public enum DualOrbitSliceAxes
    {
        /// <summary>Image = (s.x, s.y), c fixed — the parameter plane (default,
        /// the shipped view; the original sx sweep extended to 2D).</summary>
        SxSy,
        /// <summary>Image = (c.x, c.y), s fixed — the dynamical (Julia-type) plane;
        /// the z-orbit is the constant critical reference.</summary>
        CxCy,
        /// <summary>Image = (c.x, s.x) — cross-section of the (c.x, c.y, s.x)
        /// volume: each row is a line through a Julia set, stacked along the sweep.</summary>
        CxSx,
        /// <summary>Image = (c.x, s.y).</summary>
        CxSy,
        /// <summary>Image = (c.y, s.x).</summary>
        CySx,
        /// <summary>Image = (c.y, s.y).</summary>
        CySy,
    }

    /// <summary>What the Dual Buddhabrot deposits for the c channels (#1125).
    /// Append only.</summary>
    public enum DualBuddhaDeposit
    {
        /// <summary>The c-orbit's trajectory (the S10 default).</summary>
        Orbits,
        /// <summary>The midpoint (z_k + c_k)/2 of the two orbits each step — the
        /// split-complex real part of the pair.</summary>
        Midpoint,
        /// <summary>One random point per step on the chord z_k → c_k (string-art
        /// density of the segment joining the two orbits).</summary>
        PairChord,
        /// <summary>Only the escape point (first point past |u| = 2) of each kept
        /// orbit — escape-space deposition. Zoom out to see it.</summary>
        EscapeLocation,
    }

    /// <summary>Outcome Nebulabrot for the Dual Buddhabrot (#1125): one outcome,
    /// split by escape count into the Low / Mid / High iteration bands. Append only.</summary>
    public enum DualBuddhaNebula
    {
        /// <summary>Off — the three outcome channels.</summary>
        Off,
        /// <summary>z-orbits that escape (the classic Nebulabrot).</summary>
        Z,
        /// <summary>c-orbits that escape while the z-orbit stays bounded.</summary>
        CB,
        /// <summary>c-orbits where both escape.</summary>
        CE,
    }

    /// <summary>How the Dual Buddhabrot composites its outcome channels (#1124).
    /// Append only.</summary>
    public enum DualBuddhaComposite
    {
        /// <summary>Each channel (Z / CB / CE) log-normalised on its own, tinted
        /// by its colour × gain and added — the sparse CB channel stays visible.</summary>
        Channels,
        /// <summary>Gain-weighted total density through the active colour theme
        /// (the classic Buddhabrot ColorMap composite).</summary>
        Theme,
    }

    /// <summary>How the 2D dual-orbit calculator colours pixels (#979). Append only.</summary>
    public enum DualOrbitColorMode
    {
        /// <summary>One derived scalar (<c>DualOrbitField</c>) through the main theme
        /// (the original behaviour).</summary>
        Field,
        /// <summary>Each orbit is its own layer — the z-orbit (seed 0) and the c-orbit
        /// each coloured by its own theme, with that theme's interior colour, alpha and
        /// out-of-bounds surround — then the two layers are blended
        /// (<c>DualOrbitLayerBlend</c>, per-layer opacity) (#939).</summary>
        PerOrbitLayers,
        /// <summary>Böttcher-ratio domain colouring (#1120, epic #1114 S6). The
        /// complex invariant log(φ_s(c₁) / φ_s(z₁)) = (G_c − G_z) + 2πi·Δθ: hue from
        /// the external-angle difference Δθ, contour bands from the Green-potential
        /// difference. Bailout-independent. Where the critical orbit is bounded
        /// (s ∈ M) it falls back to φ_s(c₁) alone. ComplexPlane only.</summary>
        BoettcherDomain,
        // ── Bivariate modes (#1122, epic #1114 S8): the two escape counts mapped
        // jointly. Colour-only (recolour from the orbit cache).
        /// <summary>2D palette lookup at (u, v) = (n_z, n_c) each mapped
        /// n/(n + <c>DualOrbitBivariateScale</c>) (<c>DualOrbitPalette2D</c>).</summary>
        Bivariate2D,
        /// <summary>As Bivariate2D after a copula transform: each channel replaced
        /// by its empirical rank, so both marginals are uniform and the whole
        /// palette is used.</summary>
        JointEqualised,
        /// <summary>n_z → OkLab lightness, n_c → OkLab b (blue↔yellow), a = 0 — the
        /// two channels on perceptually separate axes, nothing on red↔green.</summary>
        PerceptualSplit,
        /// <summary>The active theme at n_z + κ·n_c (<c>DualOrbitPhaseK</c>) — the c
        /// orbit phase-modulates the z palette (FM-synthesis analogy).</summary>
        PhaseModulated,
    }

    /// <summary>Trap frame for the dual-orbit trap fields (#1119). Append only.</summary>
    public enum DualOrbitTrapFrame
    {
        /// <summary>The trap sits still at the origin (the S3 behaviour).</summary>
        Fixed,
        /// <summary>The trap rides the other orbit: TrapC measures the c-orbit in a
        /// frame centred on z_k (turned by arg z_k, optionally scaled by |z_k|);
        /// TrapZ measures the z-orbit in the c-orbit's frame.</summary>
        CoMoving,
    }

    /// <summary>Built-in 2D palettes for the bivariate modes (#1122). Append only.</summary>
    public enum DualOrbitPalette2D
    {
        /// <summary>Bilinear in OkLab: near-black (0,0), blue (1,0), amber (0,1),
        /// near-white (1,1). Colour-blind safe.</summary>
        BlueAmberSquare,
        /// <summary>Hue from the active theme at u, brightness from v.</summary>
        ThemeByLightness,
    }

    /// <summary>How the categorical interior fields (<c>PhaseLag</c>, <c>CyclePeriod</c>)
    /// are coloured (#1121). Append only.</summary>
    public enum DualOrbitCategoricalColors
    {
        /// <summary>A fixed colour-blind-safe qualitative palette (Okabe–Ito, blue /
        /// amber first) indexed by the class — distinct whatever the theme.</summary>
        Categorical,
        /// <summary>The active theme. Small integers through a cycling theme can
        /// alias to one colour.</summary>
        Theme,
    }

    /// <summary>Where a <see cref="FractalType.SlitCascade"/> level puts its children
    /// (#1569). Append only.</summary>
    public enum SlitCascadeLayout
    {
        /// <summary>Evenly spaced along x (a 1D grating; the image is stripes).</summary>
        Line,
        /// <summary>Evenly spaced round a circle (a 2D aperture).</summary>
        Ring,
    }

    /// <summary>The grating a <see cref="FractalType.TalbotCarpet"/> propagates (#1570). Append only.</summary>
    public enum TalbotProfile
    {
        /// <summary>A square wave (Ronchi ruling) with open fraction <c>TalbotDuty</c>.</summary>
        Ronchi,
        /// <summary>A comb of infinitely thin slits: every mode equal, the sharpest carpet.</summary>
        DeltaComb,
        /// <summary>One period of the slit cascade's aperture (Line layout).</summary>
        SlitCascade,
    }

    /// <summary>What a <see cref="FractalType.TalbotCarpet"/> pixel shows (#1570). Append only.</summary>
    public enum TalbotView
    {
        /// <summary>Intensity |ψ|² on a log scale.</summary>
        Intensity,
        /// <summary>Phase arg ψ, in turns.</summary>
        Phase,
        /// <summary>Amplitude and phase together (#1592): hue = phase on the Phase Wheel,
        /// brightness = log intensity. Ignores the colour theme.</summary>
        Domain,
        /// <summary>Particle build-up (#1599): detections land with probability ∝ |ψ|² and
        /// accumulate. Ignores the colour theme.</summary>
        Detections,
    }

    /// <summary>How a <see cref="FractalType.SlitCascade"/> ring's vortex charge varies
    /// with level (#1572). Append only.</summary>
    public enum SlitCascadeChargePattern
    {
        /// <summary>Every level carries ℓ: the windings add, one coil.</summary>
        Constant,
        /// <summary>Levels alternate ℓ, −ℓ: opposite twists nest (a braid).</summary>
        Alternating,
        /// <summary>Level n carries (n + 1)·ℓ: the twist tightens with depth.</summary>
        Ramp,
    }

    /// <summary>What a <see cref="FractalType.SlitCascade"/> pixel shows (#1569). Append only.</summary>
    public enum SlitCascadeView
    {
        /// <summary>Far-field intensity I(u)/I(0) on a log scale.</summary>
        Intensity,
        /// <summary>Far-field phase arg A(u), in turns.</summary>
        Phase,
        /// <summary>The aperture: each point's share of the transmitted power (log scale).</summary>
        Aperture,
        /// <summary>The aperture coloured by each point's Hölder exponent α (#1571).</summary>
        HolderAlpha,
        /// <summary>The aperture coloured by f(α): how many leaves share the point's α (#1571).</summary>
        Spectrum,
        /// <summary>Amplitude and phase together (#1592): hue = phase on the Phase Wheel,
        /// brightness = log intensity. Ignores the colour theme.</summary>
        Domain,
        /// <summary>Particle build-up (#1599): detections land with probability ∝ the
        /// far-field intensity and accumulate. Ignores the colour theme.</summary>
        Detections,
    }

    /// <summary>Which levels of a <see cref="FractalType.SlitCascade"/> carry the
    /// which-path marker η (#1600). Append only.</summary>
    public enum SlitCascadeWhichPathPattern
    {
        /// <summary>Every level gets η.</summary>
        Constant,
        /// <summary>Level n gets η·(n + 1)/D: coherence fades with depth.</summary>
        Ramp,
        /// <summary>Levels n ≥ L get η (L = SlitCascadeWhichPathLevel): the deep, coarse
        /// fringes wash out, the shallow, fine ones stay.</summary>
        DeepOnly,
        /// <summary>Levels n &lt; L get η: the shallow, fine fringes wash out.</summary>
        ShallowOnly,
        /// <summary>The levels whose bit is set in SlitCascadeWhichPathMask get η
        /// (bit 0 = level 0).</summary>
        Chosen,
    }

    /// <summary>White-light (spectral) colouring of the Slit Cascade / Talbot Carpet
    /// intensity view (#1597). Append only.</summary>
    public enum WhiteLightMode
    {
        /// <summary>One wavelength: the plain intensity view through the colour theme.</summary>
        Off,
        /// <summary>White light, true spectral colour (CIE 1931 colour matching).</summary>
        TrueSpectrum,
        /// <summary>White light, each wavelength placed on a blue → amber axis (no red↔green):
        /// readable with red/green colour blindness.</summary>
        BlueAmber,
    }

    /// <summary>Contour lines drawn over a Domain (phase portrait) view (#1598):
    /// thin darker lines every 1/n of a turn of phase and where the amplitude |A|
    /// crosses a power of 2 (Wegert's phase-portrait contours). Append only.</summary>
    public enum DomainContourMode
    {
        /// <summary>No lines (the plain Domain view).</summary>
        Off,
        /// <summary>Lines of constant phase, every 1/n of a turn: n·|ℓ| of them meet at a vortex of charge ℓ.</summary>
        Phase,
        /// <summary>Lines where |A| crosses each power of 2.</summary>
        Modulus,
        /// <summary>Phase and modulus lines together (a conformal-style grid).</summary>
        Both,
    }

    /// <summary>Direction of the c-path's angular-momentum winding relative to the
    /// z-path in path interference (#1568). Append only.</summary>
    public enum DualOrbitWindingMode
    {
        /// <summary>Both paths wind e^{+i2πℓθ}: the cross term follows θ_c − θ_z.</summary>
        Same,
        /// <summary>The c-path winds e^{−i2πℓθ_c}: the cross term follows θ_z + θ_c.</summary>
        Opposite,
    }

    /// <summary>How the paths beyond the first two are laid out in N-path interference
    /// (#1602, <c>DualOrbitInterferencePaths</c> &gt; 2). Append only.</summary>
    public enum DualOrbitPathLayout
    {
        /// <summary>An ideal grating: path k has the z-path's phase plus k times the
        /// two-path phase step (and k times the angle offset), so the intensity is the
        /// N-slit grating function of the two-path phase difference. No extra orbits.</summary>
        Grating,
        /// <summary>Real orbits seeded at 0, c, 2c, …, (N − 1)c: equal seed spacing, but
        /// the phase steps are not equal (G is not linear in the seed). Cost ×N/2.</summary>
        Ray,
        /// <summary>Real orbits seeded at k·c/(N − 1), k = 0 … N − 1: N seeds between the
        /// two paths, nearly equal phase steps of ΔG/(N − 1). Cost ×N/2.</summary>
        Segment,
    }

    /// <summary>Hue source for <see cref="DualOrbitColorMode.BoettcherDomain"/>
    /// (#1120). Append only.</summary>
    public enum DualOrbitDomainPalette
    {
        /// <summary>Built-in cyclic map on OkLab lightness × the blue↔yellow axis
        /// (a = 0: no red↔green coding — colour-blind safe).</summary>
        BlueAmberCycle,
        /// <summary>The active colour theme, indexed by Δθ (use a cyclic theme).</summary>
        Theme,
    }

    /// <summary>How the c-orbit layer combines with the z-orbit layer in
    /// <see cref="DualOrbitColorMode.PerOrbitLayers"/> (#979). Straight-alpha W3C
    /// compositing with the z layer as backdrop. Append only.</summary>
    public enum DualOrbitLayerBlend
    {
        /// <summary>c layer drawn over the z layer (normal / source-over).</summary>
        COverZ,
        /// <summary>z layer drawn over the c layer.</summary>
        ZOverC,
        /// <summary>Screen where they overlap: 1 − (1 − z)(1 − c) — lightens.</summary>
        Screen,
        /// <summary>Multiply where they overlap: z · c — darkens.</summary>
        Multiply,
        /// <summary>Cross-fade: the two layers averaged, weighted by their opacities.</summary>
        Mix,
    }

    /// <summary>Surface colour source of the dual-orbit volume (#972). Append only.</summary>
    public enum DualOrbitVolumeColor
    {
        /// <summary>External angle of the surface point in its own Julia layer
        /// (Böttcher argument of c under u→u²+s) — ray bands wrapping each layer.
        /// Default.</summary>
        ExternalAngle,
        /// <summary>The critical (seed-0) orbit's escape count at the surface point's
        /// s — constant per horizontal layer. Layers whose s lies in the Mandelbrot
        /// set (connected Julia layer, critical orbit bounded) take the palette end,
        /// so the bands mark where the sweep crosses the Mandelbrot line. The
        /// dual-orbit reading: z-orbit colours the layer, c-orbit shapes it.</summary>
        CriticalLayer,
        /// <summary>Raymarch step / depth shading (the generic 3D default).</summary>
        Steps,
        /// <summary>The 2D <c>SecantLyapunov</c> field at the surface point's (c, s)
        /// (#1129): how fast the two orbits separate (span: DualOrbitLyapunovSpan).</summary>
        SecantLyapunov,
        /// <summary>The 2D <c>PhaseLag</c> field (#1129): which step of the shared
        /// attracting cycle the c-orbit trails the critical orbit by — sampled just
        /// inside the surface, where both orbits are bounded. Class colours follow
        /// DualOrbitLagColors.</summary>
        PhaseLag,
        /// <summary>The 2D <c>PairWinding</c> field (#1129): net turns of z − c about
        /// each other, 16 palette steps per turn.</summary>
        PairWinding,
    }

    public enum FractalType
    {
        Mandelbrot,
        Julia,
        BurningShip,
        Tricorn,
        Multibrot,
        Phoenix,
        Newton,
        Nova,
        BuddhaBrot,
        /// <summary>3-band escape-orbit replay (low/mid/high iteration windows
        /// → R/G/B channels). Same Monte Carlo sampler as Buddhabrot but emits
        /// the classic Nebulabrot composite directly.</summary>
        Nebulabrot,
        /// <summary>Buddhabrot's complement — replays orbits of points that
        /// stay bounded (do NOT escape within MaxIter). Single-channel
        /// histogram driven through the active ColorMap.</summary>
        AntiBuddhabrot,
        /// <summary>3-band variant of AntiBuddhabrot. Bands split by orbit
        /// length within MaxIter; channel selection mirrors Nebulabrot.</summary>
        AntiNebulabrot,
        IFS,
        LSystem,
        StrangeAttractor,
        UserEquation,
        Mandelbulb,
        Sandbox,
        UserBulb,
        TearDrop,
        /// <summary>CalculatorGen-emitted z² + c (drop-in replacement for the
        /// hand-tuned MandelbrotCalculator demo). Carries the generator's full
        /// pipeline: scalar + AVX2 + ILGPU GPU + perturbation + BLA. Exposed
        /// so the toolbar can switch between the legacy implementation and
        /// the generated one for direct A/B comparisons.</summary>
        GeneratedMandelbrotZ2,
        /// <summary>CalculatorGen-emitted z³ + c. Same generator pipeline as
        /// GeneratedMandelbrotZ2 — different exponent. The orbit and set
        /// shape differ visually from Mandelbrot.</summary>
        GeneratedMandelbrotZ3,
        /// <summary>CalculatorGen-emitted z⁴ + c.</summary>
        GeneratedMandelbrotZ4,
        /// <summary>CalculatorGen-emitted z⁵ + c.</summary>
        GeneratedMandelbrotZ5,
        /// <summary>CalculatorGen-emitted conj(z)² + c (Tricorn). Anti-
        /// holomorphic — distance estimate disabled, smooth-count only.</summary>
        GeneratedTricorn,
        /// <summary>CalculatorGen-emitted (|Re(z)| + i|Im(z)|)² + c
        /// (BurningShip). Non-holomorphic — DE disabled.</summary>
        GeneratedBurningShip,
        /// <summary>Magnet 1 (Pickover). Rational map
        /// z = ((z² + c − 1) / (2z + c − 2))² with a pole-clamped
        /// denominator. Bailout 10² because the orbit grows more
        /// slowly than the polynomial families.</summary>
        Magnet1,
        /// <summary>Magnet 2 (Pickover). Rational map
        /// z = ((z³ + 3(c−1)z + (c−1)(c−2)) /
        ///       (3z² + 3(c−2)z + c² − 3c + 3))²
        /// with pole-clamped denominator. Bailout 10².</summary>
        Magnet2,
        /// <summary>Glynn fractal (Earl Glynn, 1990s). Julia set of
        /// z → z^1.5 + c at the canonical c ≈ −0.2. Fractional power
        /// evaluated via polar form; non-holomorphic at the origin
        /// branch cut.</summary>
        Glynn,
        /// <summary>Logistic bifurcation diagram. x_{n+1} = r·x_n·(1−x_n)
        /// rendered as a per-column density histogram over (r, x). Not
        /// escape-time — handled by a dedicated <c>LogisticCalculator</c>
        /// alongside the Buddhabrot histogram path.</summary>
        Logistic,
        /// <summary>Markus–Lyapunov fractal (#851). A periodic {A,B} string
        /// schedules the logistic growth rate r_n between the pixel's two
        /// coordinates (a, b) ∈ (0,4]²; each pixel is coloured by the Lyapunov
        /// exponent λ = (1/N)·Σ ln|r_n·(1−2x_n)| of the forced orbit (λ&lt;0 →
        /// stable "Zircon Zity" ridges, λ&gt;0 → chaotic). Not escape-time —
        /// dedicated <c>LyapunovCalculator</c>. The signed λ rides the
        /// SmoothBuffer (PrecisionField precedent), so every 2D colour theme,
        /// ColorGen theme and Relief-3D height path works unchanged. Tunables on
        /// <c>FractalParameters</c>: <c>LyapunovSequence</c>,
        /// <c>LyapunovWarmup</c>.</summary>
        Lyapunov,
        /// <summary>Julia set of an entire transcendental map (#854):
        /// z → λ·f(z) with f ∈ {sin, cos, exp} and z₀ = the pixel. Entire maps
        /// have an essential singularity at ∞ — NO escape radius — so the
        /// bailout is non-modulus: |Im z| &gt; R for sin/cos, Re z &gt; R for
        /// exp. Devaney "exploding Julia sets" (Cantor bouquets / hairs).
        /// Dedicated <c>TranscendentalJuliaCalculator</c>; the signed derivative
        /// fills DE/normal/final-z so 2D + Relief + Phong themes work. Tunables:
        /// <c>TranscendentalMap</c>, <c>TranscendentalLambdaRe/Im</c>,
        /// <c>TranscendentalBailout</c>.</summary>
        TranscendentalJulia,
        /// <summary>Halley basins for f(z) = z^d − 1. Cubic-convergence
        /// root-finding (z := z − 2 f f' / (2 f'² − f f'')). Reuses
        /// <c>NewtonExponent</c> + <c>NewtonRelaxation</c>; basin
        /// colouring is identical to Newton.</summary>
        Halley,
        /// <summary>Secant basins for f(z) = z^d − 1. Two-point
        /// recurrence (z_{n+1} = z_n − f(z_n)·(z_n − z_{n−1}) /
        /// (f(z_n) − f(z_{n−1}))) — derivative-free root-finder. Per-
        /// pixel state carries z and z_{n−1}; initial offset is
        /// tunable via <c>SecantInitialOffset</c>.</summary>
        Secant,
        /// <summary>Spider fractal. Two-state recurrence
        /// z = z² + c, c = decay·c + z. c mutates per iteration —
        /// routed through a dedicated <c>CalculateSpider</c> path.
        /// Decay tunable via <c>SpiderCDecay</c>; 0.5 is classic
        /// Spider, 1.0 degenerates to Mandelbrot.</summary>
        Spider,
        /// <summary>Mandelbox (Tom Lowe, 2010). 3D box-fold +
        /// sphere-fold + scale iteration rendered via distance-
        /// estimation raymarching. Tunable via
        /// <c>MandelboxScale</c> (default 2.0; ≈−1.5, 2.0, 3.0 are
        /// classics), <c>MandelboxFixedRadius</c>,
        /// <c>MandelboxMinRadius</c>, plus dedicated camera /
        /// light fields. Distance estimate tracks a scalar dz
        /// magnitude through folds.</summary>
        Mandelbox,
        /// <summary>Kaleidoscopic IFS (KIFS) — repeated reflective fold +
        /// scale-from-pivot. Two built-in fold tables: Menger sponge
        /// (sort-3 + scale-3) and Sierpinski tetrahedron (3 vertex
        /// reflections + scale-2). DE: (|z|−κ) / scale^n. Tunables on
        /// <c>FractalParameters</c>: <c>KifsFold</c>, <c>KifsIterations</c>,
        /// <c>KifsScale</c>, <c>KifsOffsetX/Y/Z</c>, plus shared camera /
        /// light fields. Rendered via distance-estimation raymarching
        /// alongside the Mandelbulb and Mandelbox paths.</summary>
        Kifs,
        /// <summary>Quaternion Julia (Hart 1989). Iteration
        /// q = q² + c with q, c ∈ ℍ (Hamilton quaternions). Renderer
        /// raymarches a 3D slice through the 4D set — pixel coordinate
        /// (x,y,z) becomes q = (x,y,z, <c>QJuliaSliceW</c>). DE uses the
        /// Hubbard–Douady estimator <c>0.5·|q|·ln|q| / |dq|</c> with the
        /// derivative tracked as a quaternion dq through the Hamilton
        /// product. Tunables: <c>QJuliaCX/Y/Z/W</c> (constant c),
        /// <c>QJuliaSliceW</c>, plus shared iter / bailout / camera /
        /// light fields.</summary>
        QuaternionJulia,
        /// <summary>Quaternion Mandelbrot (Norton 1982). Same Hamilton-product
        /// squaring map as <c>QuaternionJulia</c> (q = q² + c), but c varies
        /// per pixel — the 3D raymarch walks (x, y, z) through the 4D c-space
        /// with the 4th component pinned to <c>QMandelSliceW</c>. Orbit q
        /// starts at the origin (membership test). DE uses the Hubbard–Douady
        /// estimator with derivative dq/dc updated as
        /// <c>dq := 2·q·dq + 1</c>. Tunables: <c>QMandelSliceW</c>, plus
        /// shared iter / bailout / camera / light fields.</summary>
        QuaternionMandelbrot,
        /// <summary>Plasma (diamond-square midpoint displacement).
        /// Procedural 2D noise field with fractional-Brownian statistics —
        /// not strictly a fractal but visually fractal-like. Rendered by
        /// <c>PlasmaCalculator</c> in a single pass: generate the (2ⁿ+1)²
        /// height grid, normalise, sample through the active
        /// <c>IColorMap</c>. Tunables on <c>FractalParameters</c>:
        /// <c>PlasmaRoughness</c> (0 = smooth gradient, 1 = full
        /// amplitude / very rough), <c>PlasmaSeed</c>. Pan/zoom is a
        /// no-op — the generated field IS the image.</summary>
        Plasma,
        /// <summary>Acid Warp (#247) — clean-room homage to Noah Spurrier's
        /// 1992 DOS palette-cycling demo. A non-fractal procedural field:
        /// <c>AcidWarpCalculator</c> maps each pixel through one of ~20
        /// closed-form patterns (rings, spokes, spirals, multi-centre
        /// interference, plaid, XOR moire, rose, value-noise) to a cyclic
        /// scalar sampled through the active colour map. Tunables on
        /// <c>FractalParameters</c>: <c>AcidWarpPattern</c>,
        /// <c>AcidWarpFrequency</c>, <c>AcidWarpCenterX/Y</c>,
        /// <c>AcidWarpSeed</c>. Pan/zoom is a no-op — the field IS the image;
        /// designed to pair with animated palette cycling (#249).</summary>
        AcidWarp,
        /// <summary>Flame fractal (Apophysis-style). IFS chaos game with
        /// per-map non-linear "variation" (linear, sinusoidal, spherical,
        /// swirl, polar, heart, disc, julia), gamma-corrected log-density
        /// tone-map, and per-map colour index blended through the active
        /// gradient palette. Rendered by <c>FlameRenderer</c>. Tunables on
        /// <c>FractalParameters</c>: <c>FlamePresetName</c>,
        /// <c>FlameIterations</c>, <c>FlameGamma</c>, <c>FlameVibrancy</c>,
        /// plus an optional explicit <c>FlameMaps</c> list. Pan/zoom work
        /// via the standard IFS-style attractor-fit convention.</summary>
        Flame,
        /// <summary>Apollonian gasket — recursive circle packing built from the
        /// integral (−1, 2, 2, 3) seed quadruple. Each child quadruple is
        /// generated by Vieta jumping (Descartes Circle Theorem reflection) one
        /// non-enclosing circle through the other three; recursion stops when
        /// the next circle's radius drops below
        /// <c>ApollonianMinPixelRadius</c> device pixels or depth exceeds
        /// <c>ApollonianDepth</c>. Painted big-to-small so the natural nesting
        /// emerges from overdraw. Tunables on <c>FractalParameters</c>:
        /// <c>ApollonianDepth</c>, <c>ApollonianMinPixelRadius</c>,
        /// <c>ApollonianColorByDepth</c>. Pan/zoom supported — deeper detail
        /// auto-reveals as the device pixel pitch shrinks.</summary>
        Apollonian,
        /// <summary>Kleinian limit set — 3D fractal produced by iterated
        /// inversion in a Schottky-style group of reflection spheres. First
        /// cut ships a tetrahedral 4-sphere preset (radius √2 at the four
        /// even-parity ±1 corners). DE = signed nearest-sphere distance /
        /// accumulated inversion-scale product, raymarched by sphere tracing
        /// with finite-difference normals and Phong shading. Tunables on
        /// <c>FractalParameters</c>: <c>KleinianIterations</c>,
        /// <c>KleinianSphereScale</c> (loosens / tightens the tetrahedral
        /// packing), plus shared camera / light fields.</summary>
        Kleinian,
        /// <summary>Bicomplex (tessarine) Mandelbrot. Iteration t := t² + c
        /// with t, c in the commutative 4D algebra spanned by (1, i, j, k)
        /// under i² = j² = −1, k² = +1, ij = ji = k. Renderer raymarches a
        /// 3D slice — pixel (x, y, z) ↦ c = (x, y, z, <c>BicomplexSliceW</c>).
        /// Orbit t starts at the origin; derivative dt/dc tracked through
        /// chain rule for Hubbard–Douady DE. Visually overlaps the quaternion
        /// Mandelbrot on the (i, j = 0) slice but introduces zero-divisor
        /// seam slabs (commutativity + k² = +1) absent from Hamilton-algebra
        /// renderings. Tunables: <c>BicomplexSliceW</c>, plus shared iter /
        /// bailout / camera / light fields.</summary>
        BicomplexMandelbrot,
        /// <summary>Coquaternion (split-quaternion) Mandelbrot (#853). Iteration
        /// t := t² + c in the 4D split algebra (1, i, j, k) under i² = −1,
        /// j² = k² = +1, ij = k = −ji — the non-commutative "swapped product
        /// table" sibling of the quaternion (all −1) and bicomplex (commutative)
        /// sets. Renderer raymarches a 3D slice (c = (x, y, z,
        /// <c>CoquaternionSliceW</c>)) with the same Hubbard–Douady DE. Two
        /// imaginary units squaring to +1 give an indefinite metric and a
        /// distinct silhouette. NOTE the pure split-complex 2D set degenerates
        /// to a filled square (idempotent split), so the coquaternion is the
        /// structured member of the split-algebra family. CPU-only first cut.
        /// Tunables: <c>CoquaternionSliceW</c> + shared iter / bailout / camera
        /// / light fields.</summary>
        Coquaternion,
        /// <summary>Diffusion-Limited Aggregation (Witten–Sander 1981).
        /// Stochastic 2D fractal: a seed cell sits at the grid centre;
        /// particles spawn on a launch circle just outside the current
        /// aggregate, random-walk one cell per step, and stick the first time
        /// they land adjacent to the aggregate. The resulting Brownian-tree
        /// dendrite has fractal dimension ≈ 1.71. Tunables on
        /// <c>FractalParameters</c>: <c>DlaParticles</c>, <c>DlaSeed</c>.
        /// Pan/zoom unsupported — the simulation IS the image and pan/zoom
        /// would invalidate the cached grid.</summary>
        Dla,
        /// <summary>Random space filling of the plane (Paul Bourke,
        /// https://paulbourke.net/fractals/randomtile/). Non-escape-time 2D
        /// packing: shapes of power-law-decreasing size are placed at random,
        /// non-overlapping positions (uniform spatial-hash reject), filling the
        /// plane. Seed-deterministic. Each shape is a raised dome, so Relief3D /
        /// 3D themes / volumetric ride the shared <c>IHeightFieldSource</c> path
        /// (as Apollonian does). Tunables on <c>FractalParameters</c>:
        /// <c>RandomTileCount</c>, <c>RandomTileSizeExponent</c>,
        /// <c>RandomTileSeed</c>, <c>RandomTileGap</c>,
        /// <c>RandomTileMinPixelRadius</c>, <c>RandomTileColorByIndex</c>,
        /// <c>RandomTileRelief</c>.</summary>
        RandomTile,
        /// <summary>Chaotic billiard scatter (#627). A geometric ray is launched
        /// into a 2D field of circular mirror obstacles; each pixel encodes an
        /// initial condition (impact parameter b along x, incoming angle φ along
        /// y, both mapped through the standard pan/zoom plane), and the ray
        /// reflects specularly off disks until it escapes the play region or
        /// exceeds the bounce cap. The recorded outcome — escape-gate sector
        /// (categorical), bounce count, and total path length — is the pixel
        /// value; the map from initial condition to outcome is fractal, so
        /// zooming any 1D slice of parameter space reveals structure at all
        /// scales. Not escape-time — handled by a dedicated
        /// <c>ChaoticBilliardCalculator</c>. Categorical gate colouring goes
        /// through <c>IBilliardColorMap</c> (Newton-basin precedent); the
        /// smooth/height buffer carries bounce count for Relief 3D. Tunables on
        /// <c>FractalParameters</c>: <c>BilliardGeometry</c>,
        /// <c>BilliardDiskCount</c>, <c>BilliardDiskRadius</c>,
        /// <c>BilliardSeparation</c>, <c>BilliardMaxBounces</c>,
        /// <c>BilliardGateCount</c>, <c>BilliardSeed</c>, <c>BilliardLaunchMode</c>,
        /// <c>BilliardGateMode</c>, <c>BilliardMuteMisses</c>, <c>BilliardCustomDisks</c> (#1504).</summary>
        ChaoticBilliard,
        /// <summary>Precision-sensitivity field (#628). Not a new fractal shape —
        /// it iterates Mandelbrot z² + c at two arithmetic tiers
        /// (<c>PrecisionLowTier</c> / <c>PrecisionHighTier</c>) and colours each
        /// pixel by the divergence between the two outcomes (smooth iteration
        /// count and escape angle), per <c>PrecisionDiffMetric</c>. Interior and
        /// deep-basin pixels agree between tiers and go dark; boundary filaments
        /// where the low tier loses precision light up — an empirical map of
        /// where the fractal is numerically fragile. FF has no MPFR, so the tiers
        /// are Float / Double / DoubleDouble / QuadDouble. The divergence scalar
        /// rides the SmoothBuffer, so every existing 2D colour theme, ColorGen
        /// theme and Relief-3D height path works unchanged. Handled by a dedicated
        /// <c>PrecisionFieldCalculator</c>.</summary>
        PrecisionField,
        /// <summary>Dual-orbit escape-geometry field (#863/#864, epic #850) — two
        /// points of the Julibrot (z₀, c) space sharing their parameter, coloured by
        /// their relation (#1130 novelty: DualOrbit-Coloring-RnD §8). Per parameter-space sample <c>s</c>, two
        /// orbits run under one shared map <c>u→u²+s</c> from decoupled seeds
        /// (the critical seed 0 and a fixed, independent <c>c</c>); the escape
        /// geometry of the pair — separation, midpoint residual, dual-orbit angle
        /// or Δn (<c>DualOrbitField</c>) — is written to the SmoothBuffer, so every
        /// 2D theme, ColorGen theme and Relief-3D height path applies unchanged
        /// (PrecisionField precedent: dual tier there, dual init here). The
        /// c-seed MUST be decoupled from <c>s</c> — the <c>c = s</c> case collapses
        /// to a plain Mandelbrot (kept only as a labelled control). Handled by a
        /// dedicated <c>DualOrbitEscapeCalculator</c>. See
        /// Docs/Technical/Theoretical-Fractal-RnD.md §3.6.
        /// #1155 — renamed from <c>DualOrbitEscape</c> (same value; the old name still
        /// parses via <see cref="FractalTypeNames"/>): the two orbits are two points of
        /// the Julibrot (z₀, c) space sharing their parameter.</summary>
        JulibrotPair,
        /// <summary>Indra's Pearls (#892, epic #850) — the limit set of a
        /// two-generator complex-Möbius Kleinian group, rendered as a 2D plane
        /// fractal. NOT the 3D <c>Kleinian</c> sphere-inversion solid: here the
        /// limit set Λ is a fractal *curve* on the Riemann sphere, plotted
        /// combinatorially by enumerating reduced group words over the alphabet
        /// {a, A, b, B} and accumulating their images of on-Λ seed points into a
        /// density buffer, coloured by log-density (design doc §3–§4). S1 ships
        /// the Maskit slice at μ = 2i (Mumford–Series–Wright p. 259, the "apple");
        /// Grandma's-recipe / Riley families, params UI, the curve tracer and the
        /// trace animation follow in S2–S6. Zoomable2D — deeper words auto-reveal
        /// on zoom (Apollonian contract). Handled by a dedicated
        /// <c>IndrasPearlsCalculator</c>.</summary>
        IndrasPearls,
        /// <summary>Dual-orbit escape-geometry VOLUME (#972, epic #850 / #863) — the
        /// user's original experiment (fixed seeds, s.x swept) run for every c-seed
        /// c = (x, y, 0). World X = c.x, Z = c.y, Y (up) = s.x about
        /// <c>DualOrbitVolumeSXCenter</c>; s.y fixed (<c>DualOrbitVolumeSY</c>). The
        /// solid is {(c, s.x) : the c-orbit under u→u²+s stays bounded} — a 3D slice
        /// of the 4D (z0, s) space of quadratic dynamics: every horizontal layer is
        /// the filled Julia set of s, and the c = 0 column is the Mandelbrot line
        /// at Im s = s.y. The critical (seed-0) orbit is constant per layer and
        /// colours it (<c>DualOrbitVolumeColor.CriticalLayer</c>). Analytic DE from
        /// ∂u/∂c and ∂u/∂s. CPU raymarcher (Coquaternion clone pattern).
        /// #1154 — renamed from <c>DualOrbitVolume</c> (same value; the old name still
        /// parses via <see cref="FractalTypeNames"/>): the solid is a 3D slice of the
        /// classic Julibrot (z₀, c) space.</summary>
        Julibrot,
        /// <summary>Dual Buddhabrot (#1124, epic #1114). The Buddhabrot of the
        /// dual-orbit construction: per sampled s, the critical z-orbit (seed 0) and
        /// a c-orbit (fixed seed <c>DualBuddhaCSeedX/Y</c>) under u → u² + s are
        /// deposited into joint-outcome channels — Z (z escaped; the classic
        /// Buddhabrot), CB (c escaped, z bounded: s ∈ M \ M_c) and CE (both
        /// escaped). Shares the Buddhabrot family's Monte Carlo core
        /// (samples / seed / HD / Metropolis / progressive).</summary>
        DualBuddhabrot,
        /// <summary>Wada mirror spheres (#1440, epic #1439). Four touching mirrored
        /// balls stacked as a tetrahedron, viewed through one of the four gaps between
        /// them (the Sweet, Ott and Yorke 1999 photograph). Camera rays reflect
        /// specularly (closed-form ray-sphere intersection, no distance estimator)
        /// until they leave through one of the four openings; the pixel is that
        /// opening. The four exit basins share one fractal (Wada) boundary. Handled by
        /// <c>MirrorSpheresCalculator</c>; colour through <c>IBilliardColorMap</c>
        /// (gate = opening). Tunables: <c>MirrorSpheresRadiusScale</c>,
        /// <c>MirrorSpheresMaxBounces</c>, <c>MirrorSpheresReflectance</c>,
        /// <c>MirrorSpheresMuteMisses</c>, <c>MirrorSpheresCamera*</c>; photo mode (#1441)
        /// <c>MirrorSpheresMode</c>, <c>MirrorSpheresOpeningColors</c>,
        /// <c>MirrorSpheresViewerBlack</c>, <c>MirrorSpheresFresnel</c>; #1444
        /// <c>MirrorSpheresOrientation</c>, <c>MirrorSpheresRoomColor</c>.</summary>
        MirrorSpheres,
        /// <summary>Billiard ray density (#1505 / #1506) — the chaotic-billiard disk
        /// array seen from above in real space. Many rays are emitted by a sweep
        /// (<c>BilliardRaysSweep</c>) and each one's reflecting path is accumulated,
        /// length-weighted, into a density grid; disks are drawn over it. Shares the
        /// ChaoticBilliard scene (<c>BilliardGeometry</c>, radius, separation, seed,
        /// <c>BilliardCustomDisks</c>, <c>BilliardMaxBounces</c>). Handled by
        /// <c>BilliardRaysCalculator</c>. Tunables: <c>BilliardRaysSweep</c>,
        /// <c>BilliardRaysCount</c>, <c>BilliardRaysAngleCount</c>,
        /// <c>BilliardRaysAngle</c>, <c>BilliardRaysSpread</c>,
        /// <c>BilliardRaysSourceX/Y</c>, <c>BilliardRaysSeed</c>,
        /// <c>BilliardRaysMinBounces</c>, <c>BilliardRaysShowDisks</c>; #1507
        /// <c>BilliardRaysColorSource</c> with the shared <c>BilliardGateMode</c> /
        /// <c>BilliardGateCount</c>; #1508 <c>BilliardRaysMode</c>,
        /// <c>BilliardRaysCrossingWindow</c>, <c>BilliardRaysCrossingValue</c>,
        /// <c>BilliardRaysSelfCrossings</c>; #1509 <c>BilliardRaysDivergenceValue</c>; #1510
        /// <c>BilliardRaysEscapedColour</c>, #1522 <c>BilliardRaysEscapeRule</c>,
        /// <c>BilliardRaysEscapeDistance</c>, #1532 <c>BilliardRaysDiskRelief</c>,
        /// <c>BilliardRaysDiskHeight</c>, <c>BilliardRaysDiskProfile</c>; #1511 <c>BilliardRaysProgress</c>.</summary>
        BilliardRays,
        /// <summary>Math Plane (#1547 / #1548) — an interactive Cartesian plane: axes,
        /// grid, tick labels and plotted objects (points, vectors, segments, polylines),
        /// drawn by <c>MathPlaneCalculator</c>. The scene is the text parameter
        /// <c>MathPlaneScene</c> (format in <c>MathPlaneScene.cs</c>). Not an escape-time
        /// fractal: the "math behind fractals" companion view
        /// (Docs/Technical/MathPlane-DesignPlan.md).</summary>
        MathPlane,
        /// <summary>Slit cascade (#1569, double-slit epic #1565) — a recursive aperture
        /// where every slit becomes N children whose power shares are the parent's
        /// two-slit fringe intensities; rendered as its exact Fraunhofer diffraction
        /// pattern (or the aperture itself) by <c>SlitCascadeCalculator</c>.
        /// Tunables: <c>SlitCascadeChildren</c>, <c>SlitCascadeRatio</c>,
        /// <c>SlitCascadeDepth</c>, <c>SlitCascadeSeparation</c>,
        /// <c>SlitCascadeWidth</c>, <c>SlitCascadeWavelength</c>,
        /// <c>SlitCascadeLayout</c>, <c>SlitCascadeView</c>,
        /// <c>SlitCascadeDynamicRange</c>.</summary>
        SlitCascade,
        /// <summary>Fractal Talbot carpet (#1570, double-slit epic #1565) — the
        /// paraxial near field of a periodic grating in grating periods (x) and
        /// Talbot distances (y): self-images at whole Talbot distances, fractal at
        /// irrational ones. <c>TalbotCarpetCalculator</c>. Tunables:
        /// <c>TalbotProfile</c>, <c>TalbotDuty</c>, <c>TalbotModes</c>,
        /// <c>TalbotView</c>, <c>TalbotDynamicRange</c> (the SlitCascade profile also
        /// reads the <c>SlitCascade*</c> settings).</summary>
        TalbotCarpet,
        /// <summary>#1713 (Math Plane 3D T1, #1556) — points, vectors, segments and
        /// polylines in space with axes and grid planes, drawn by a CPU z-buffer
        /// renderer under an orbit camera. Scene text <c>MathPlane3DScene</c>; camera
        /// <c>MathPlane3DCamera*</c>. Design: Docs/Technical/MathPlane3D-DesignPlan.md.</summary>
        MathPlane3D,
        /// <summary>#1923 (epic #1922) — shadows of extremally charged black holes in static
        /// balance (Majumdar-Papapetrou spacetime). Each pixel is an image-plane point of a
        /// distant camera; its null ray is traced (shared scattering integrator,
        /// <c>Engine/Scattering</c>) until it falls into a hole or escapes, and the fate map
        /// is the image: per-hole shadows plus the nested "eyebrows" along the axis.
        /// <c>BlackHoleShadowCalculator</c>. Tunables: <c>BlackHoleLayout</c>,
        /// <c>BlackHoleMass1/2</c>, <c>BlackHoleSeparation</c>, <c>BlackHoleCustom</c>,
        /// <c>BlackHoleCameraDistance</c>, <c>BlackHoleInclination</c>,
        /// <c>BlackHoleAzimuth</c>, <c>BlackHoleCaptureFraction</c>,
        /// <c>BlackHoleTolerance</c>, <c>BlackHoleMaxSteps</c>.</summary>
        BlackHoleShadow,
        /// <summary>#1942 (§2.6) — exit basins of the Hénon-Heiles potential, an open Hamiltonian
        /// from galactic dynamics. Each pixel is a launch condition at fixed energy; the motion is
        /// traced (shared scattering integrator, <c>Engine/Scattering</c>) until the particle
        /// leaves through one of the three channels, and the exit is the colour. Above the
        /// escape energy 1/6 the basins are fractal and Wada (Aguirre, Vallejo &amp; Sanjuán 2001).
        /// <c>HenonHeilesCalculator</c>. Tunables: <c>HenonHeilesEnergy</c>, <c>HenonHeilesView</c>,
        /// <c>HenonHeilesLaunch</c>, <c>HenonHeilesLaunchAngle</c>, <c>HenonHeilesChannel</c>,
        /// <c>HenonHeilesChannelScale</c>, <c>HenonHeilesMaxTime</c>, <c>HenonHeilesTolerance</c>.</summary>
        HenonHeilesBasins,
        /// <summary>#1943 (§2.6) — the planar circular restricted three-body problem in the rotating
        /// frame. Fates view: each pixel is a launch at a fixed Jacobi constant, traced (shared
        /// scattering integrator) until it crashes into a primary, escapes or stays bounded (Nagler
        /// 2004 / 2005 "crash test"). Lagrange view: Newton-Raphson on the gradient of the effective
        /// potential, coloured by which of L1-L5 each start reaches (Zotos 2016).
        /// <c>ThreeBodyCalculator</c>. Tunables: <c>ThreeBodyView</c>, <c>ThreeBodyMassRatio</c>,
        /// <c>ThreeBodyJacobi</c>, <c>ThreeBodyLaunch</c>, <c>ThreeBodyLaunchAngle</c>,
        /// <c>ThreeBodyCrashRadius</c>, <c>ThreeBodyEscapeRadius</c>, <c>ThreeBodyMaxTime</c>,
        /// <c>ThreeBodyTolerance</c>, <c>ThreeBodyNewtonIterations</c>.</summary>
        ThreeBodyBasins,
        /// <summary>#1944 (§2.6) — a charged test particle near a Schwarzschild black hole in an
        /// asymptotically uniform magnetic field (Wald's test-field solution), traced (shared
        /// scattering integrator) until it is captured or escapes up or down the field. Kick view:
        /// Bautista &amp; Vega's launch, a vertical kick from a circular orbit, over (orbit radius,
        /// energy). Meridional view: launch position in the (R, z) plane at fixed energy and
        /// angular momentum. <c>MagnetisedBlackHoleCalculator</c>. Tunables: <c>MagBhView</c>,
        /// <c>MagBhField</c>, <c>MagBhBranch</c>, <c>MagBhEnergy</c>, <c>MagBhAngularMomentum</c>,
        /// <c>MagBhLaunchAngle</c>, <c>MagBhEscapeHeight</c>, <c>MagBhMaxTime</c>,
        /// <c>MagBhTolerance</c>.</summary>
        MagnetisedBlackHole,
        /// <summary>#1945 (§2.6) — two spinning compact bodies under post-Newtonian equations of
        /// motion (2PN with spin-orbit and spin-spin coupling, optional 2.5PN radiation reaction;
        /// Kidder 1995, as used by Levin 2000). Each pixel is a pair of initial spin angles; the
        /// colour is the outcome (merge / separate / still orbiting, or which side they merge on).
        /// Levin's fractal basins are disputed in print: the help says so.
        /// <c>SpinningBinaryCalculator</c>. Tunables: <c>SpinBinMassRatio</c>, <c>SpinBinChi1/2</c>,
        /// <c>SpinBinPhi1/2</c>, <c>SpinBinSeparation</c>, <c>SpinBinVelocity</c>,
        /// <c>SpinBinRadiationReaction</c>, <c>SpinBinOutcome</c>, <c>SpinBinMergeRadius</c>,
        /// <c>SpinBinSeparateRadius</c>, <c>SpinBinMaxOrbits</c>, <c>SpinBinTolerance</c>.</summary>
        SpinningBinaryBasins,
        /// <summary>#1946 (§2.6) — the vacuum Bianchi IX ("Mixmaster") cosmology, in Cornish &amp; Levin's
        /// variables (PRL 78, 998 and PRD 55, 7489, 1997). Each pixel is an initial condition, traced
        /// (shared scattering integrator) until it settles in a Kasner epoch with u above u_exit; the colour
        /// is the axis collapsing most quickly then (their outcome). <c>MixmasterCalculator</c>. Tunables:
        /// <c>MixView</c>, <c>MixUExit</c>, <c>MixOmegaDot</c>, <c>MixOmega</c>, <c>MixAlphaDot</c>,
        /// <c>MixBetaDot</c>, <c>MixMaxTime</c>, <c>MixTolerance</c>.</summary>
        MixmasterBasins,
        /// <summary>#1947 (§2.6) — free test particles around a Schwarzschild black hole with a thin
        /// Bach-Weyl ring, an exact static axisymmetric (Weyl) superposition (Semerák &amp; Suková,
        /// MNRAS 404, 545, 2010). Section view: their Poincaré section (r, u^r) of the equatorial plane,
        /// accumulated from a row of orbits; Fates view: each section point launched and coloured by
        /// captured / hit the ring / escaped / bound. <c>BlackHoleRingCalculator</c>. Tunables:
        /// <c>BhRingView</c>, <c>BhRingMass</c>, <c>BhRingRadius</c>, <c>BhRingEnergy</c>,
        /// <c>BhRingAngularMomentum</c>, <c>BhRingVelocityScale</c>, <c>BhRingOrbits</c>,
        /// <c>BhRingOrbitTime</c>, <c>BhRingFateTime</c>, <c>BhRingColour</c>, <c>BhRingTolerance</c>.</summary>
        BlackHoleRingOrbits,
        /// <summary>#1994 — User Potential: exit basins of a user-written 2D potential V(x, y) (equation
        /// language), forces from its symbolic gradient, traced on the shared scattering integrator
        /// as Hénon–Heiles (#1942) is; optional rotating frame (Coriolis) for three-body-type problems.
        /// <c>UserPotentialCalculator</c>. Tunables: <c>UserPotentialSource</c>, <c>UserPotentialEnergy</c>,
        /// <c>UserPotentialView</c>, <c>UserPotentialLaunch</c>, <c>UserPotentialLaunchAngle</c>,
        /// <c>UserPotentialExitRadius</c>, <c>UserPotentialSectors</c>, <c>UserPotentialSectorOffset</c>,
        /// <c>UserPotentialExitIf</c>, <c>UserPotentialRotating</c>, <c>UserPotentialMaxTime</c>,
        /// <c>UserPotentialTolerance</c>, <c>UserPotentialMaxStep</c>.</summary>
        UserPotentialBasins,
        /// <summary>#1997 — General User Hamiltonian: basins of a user-written H(q, p) with 1-4 degrees of
        /// freedom; Hamilton's equations from its symbolic partials, a declarative launch (two pixel axes,
        /// fixed values, one variable solved from H = h0), exits as <see cref="UserPotentialBasins"/>, and an
        /// optional constraint projection. <c>UserHamiltonianCalculator</c>. Tunables: the <c>UserHam*</c> keys.</summary>
        UserHamiltonianBasins,
        /// <summary>#1948 — gravitational microlensing magnification maps by inverse ray shooting (Kayser,
        /// Refsdal &amp; Stabell 1986): a field of point-mass lenses with smooth convergence and shear; rays shot
        /// through the lens plane are counted per source-plane pixel. NOT a fractal (caustic networks).
        /// <c>MicrolensingCalculator</c>. Tunables: the <c>Micro*</c> keys.</summary>
        MicrolensingMap,
        /// <summary>#2021 (Cosmic Web epic #2020) — a 3D point set of "galaxies" in a periodic box, laid down
        /// by a clustering model and shown through an orbit camera as a log-density point splat. S1: the
        /// hierarchical clustering model of Soneira &amp; Peebles (AJ 83, 845, 1978). NOT a single-D fractal of
        /// the real universe (Einasto 2026): the model is self-similar only between its smallest and largest
        /// clump sizes. <c>CosmicWebCalculator</c>. Tunables: the <c>CosmicWeb*</c> keys.</summary>
        CosmicWeb,
        /// <summary>#2161 (Physics DSL P1, epic #2159) — User System: basins of a whole dynamical system
        /// written as system text (state, params, lets, equations or a potential / Hamiltonian shorthand,
        /// launch, init, exit rules, classify; Equations/RealSystem.cs), traced on the shared scattering
        /// integrator. <c>UserSystemCalculator</c>. Tunables: <c>UserSysText</c>, the param slots
        /// <c>UserSysP0</c>..<c>UserSysP7</c> and the <c>UserSys*</c> integrator keys.</summary>
        UserSystemBasins,
        /// <summary>#2167 (Physics DSL P8) — User System Volume: the fates of a user system with three
        /// launch variables (<c>launch x y z</c>) on a 3D grid over a launch box, raymarched with the
        /// orbit camera (the Cosmic Web volume renderer's camera and compositing, #2024).
        /// <c>UserSystemVolumeCalculator</c>. Tunables: the User System keys plus <c>UserSysVolume*</c>.</summary>
        UserSystemVolume,
        /// <summary>#2229 - Pupukuusikko's Amazing Octahedron (fractalforums.org, topic 5705, 2026-12-09), a
        /// variant of Tom Lowe's Amazing Box / Mandelbox: sphere inversion, then box fold, scale and + c,
        /// drawn as a running minimum of the distance to a sphere shell. Raymarched
        /// (<c>AmazingOctahedronCalculator</c>). Tunables: <c>AmazingOcta*</c>.</summary>
        AmazingOctahedron,
    }

    /// <summary>#2229 - how far one march step of the Amazing Octahedron may go (before
    /// <c>AmazingOctaDeMultiplier</c>).</summary>
    public enum AmazingOctaStepRule
    {
        /// <summary><see cref="Bound"/> in Julia mode, <see cref="Published"/> otherwise.</summary>
        Auto,
        /// <summary>The author's distance | |z| - Shell | / dr. Quick, but an estimate: with a small
        /// Fold, and nearly always in Julia mode, a step can pass through the surface.</summary>
        Published,
        /// <summary>The same distance with the bend of the sphere inversion taken into account: a proven
        /// lower bound, so no step passes the surface even at multiplier 1. Many more steps outside
        /// Julia mode.</summary>
        Bound,
    }

    /// <summary>#2229 - what colours the Amazing Octahedron surface: how near the first iterates
    /// (<c>AmazingOctaColorIterations</c>) come to something, or the step count.</summary>
    public enum AmazingOctaColorSource
    {
        /// <summary>Distance to the origin, the default: shows the form best.</summary>
        TrapRadius,
        /// <summary>The nearest of the three coordinate planes and the squared distance to the origin:
        /// <c>min(abs(vec4(z, dot(z,z))))</c>, the trap of the author's script.</summary>
        TrapNearest,
        /// <summary>Distance to the plane x = 0.</summary>
        TrapX,
        /// <summary>Distance to the plane y = 0.</summary>
        TrapY,
        /// <summary>Distance to the plane z = 0.</summary>
        TrapZ,
        /// <summary>Sphere-trace step count + depth, as the Mandelbox and most 3D families.</summary>
        StepDepth,
    }

    /// <summary>Hole layout of <see cref="FractalType.BlackHoleShadow"/> (#1923).
    /// <see cref="Binary"/> (default): masses M1, M2 on the z axis at coordinate separation a,
    /// centre of mass at the origin (Shipley &amp; Dolan 2016). <see cref="Single"/>: one hole of
    /// mass M1 (extremal Reissner-Nordström). <see cref="Triangle"/> / <see cref="Square"/>:
    /// equal masses M1 at the corners of a regular polygon of side a in the x-z plane.
    /// <see cref="Custom"/>: <c>BlackHoleCustom</c> = "x,y,z,m;..." (up to four holes).</summary>
    public enum BlackHoleLayout { Binary, Single, Triangle, Square, Custom, UserLens }

    /// <summary>What colours a <see cref="FractalType.BlackHoleShadow"/> pixel (#1924).
    /// <see cref="Fate"/> (default): which hole caught the ray, escaped rays by time delay.
    /// <see cref="Winding"/>: turns swept round the capturing hole (else the hole passed
    /// closest), stripes at the nested eyebrow levels. <see cref="Delay"/>: log coordinate-time
    /// delay. <see cref="Steps"/>: log integrator steps. <see cref="ClosestApproach"/>:
    /// log(1 + m / r_min) over the holes (orbit-trap-like). <see cref="Deflection"/>: angle
    /// between launch and final direction (escaped rays).</summary>
    public enum BlackHoleChannel { Fate, Winding, Delay, Steps, ClosestApproach, Deflection }

    /// <summary>Camera projection of <see cref="FractalType.BlackHoleShadow"/> (#1925).
    /// <see cref="Parallel"/> (default): Shipley &amp; Dolan's planar congruence, parallel rays from a
    /// plane at the camera distance, so the view is exactly the impact-parameter plane.
    /// <see cref="Pinhole"/>: every ray leaves the camera point through the image point placed at
    /// the origin; unlensed rays fan out, so a sky shows parallax and lensing.</summary>
    public enum BlackHoleProjection { Parallel, Pinhole }

    /// <summary>What an escaped ray of <see cref="FractalType.BlackHoleShadow"/> sees (#1925, Fate
    /// channel). <see cref="Off"/> (default): the palette on the time delay.
    /// <see cref="Environment"/>: the Lighting &amp; FX sky (HDRI by name or .hdr / .exr path, else the
    /// background gradient). <see cref="Checker"/> / <see cref="Grid"/> / <see cref="Stars"/>:
    /// seeded procedural skies (<c>BlackHoleSkyDivisions</c>, <c>BlackHoleSkySeed</c>). Use the
    /// Pinhole projection to see the sky lensed.</summary>
    public enum BlackHoleSky { Off, Environment, Checker, Grid, Stars }

    /// <summary>Arithmetic of the black hole GPU trace (#1926). <see cref="Double"/> (default) is
    /// the CPU's arithmetic, the same image either way. <see cref="Single"/> is much faster on
    /// GPUs with slow fp64 (most consumer cards) but floors the tolerance and can move pixels
    /// on the fractal edges; the CPU path always traces in double.</summary>
    public enum BlackHoleGpuPrecision { Double, Single }

    /// <summary>#2197 — the arithmetic of live (interactive / playback) frames of the physics families
    /// on the GPU. <see cref="Auto"/> (default): fp32 on the GPU when it measures faster than the CPU,
    /// then one settle frame at the family's own precision (normally double) once the view is still.
    /// <see cref="Single"/>: always fp32 on the GPU for live frames (when there is one).
    /// <see cref="Double"/>: live frames use the family's own precision (no fp32, no settle frame).
    /// Posters, exports, video and batch renders always use the family's own precision.</summary>
    public enum LivePrecision { Auto, Single, Double }

    /// <summary>Launch space of <see cref="FractalType.HenonHeilesBasins"/> (#1942).
    /// <see cref="Plane"/> (default): the pixel is the start position (x, y), y up; speed from
    /// the energy, direction from <see cref="HenonHeilesLaunch"/>. <see cref="Section"/>: the pixel
    /// is (y, py) on the line x = 0 with px ≥ 0 from the energy (the Poincaré-section launch).</summary>
    public enum HenonHeilesView { Plane, Section }

    /// <summary>Launch direction of the <see cref="HenonHeilesView.Plane"/> view (#1942).
    /// <see cref="Tangential"/> (default): perpendicular to the position, anticlockwise.
    /// <see cref="Radial"/>: straight out from the origin. <see cref="FixedAngle"/>: the same
    /// direction everywhere (<c>HenonHeilesLaunchAngle</c>, degrees from +x). The first two are
    /// rotation-symmetric, so the basin map has the potential's threefold symmetry.</summary>
    public enum HenonHeilesLaunch { Tangential, Radial, FixedAngle }

    /// <summary>What colours a <see cref="FractalType.HenonHeilesBasins"/> pixel (#1942).
    /// <see cref="Exit"/> (default): which channel the particle leaves through.
    /// <see cref="EscapeTime"/>: log(1 + time to leave). <see cref="TurningPoints"/>: sign changes
    /// of the radial velocity. <see cref="SaddleDistance"/>: −log of the closest pass to a saddle.
    /// <see cref="FinalAngle"/> (#2262): the direction of the final position. <see cref="Megno"/> /
    /// <see cref="Fli"/> / <see cref="Ftle"/> (#2149) and <see cref="FtleMax"/> / <see cref="Lyapunov"/> (#2234):
    /// the chaos indicators, and <see cref="LagrangianForward"/> / <see cref="LagrangianBackward"/> /
    /// <see cref="LagrangianSum"/> (#2263) the Lagrangian descriptor, as in <see cref="PhysicsColourBy"/>. Append only.</summary>
    public enum HenonHeilesChannel
    {
        Exit, EscapeTime, TurningPoints, SaddleDistance, FinalAngle, Megno, Fli, Ftle, FtleMax, Lyapunov,
        LagrangianForward, LagrangianBackward, LagrangianSum,
    }

    /// <summary>What <see cref="FractalType.ThreeBodyBasins"/> shows (#1943).
    /// <see cref="Fates"/> (default): each pixel is a launch position at the Jacobi constant,
    /// coloured by crash into primary 1 / primary 2, escape, or bounded at the time limit.
    /// <see cref="LagrangeBasins"/>: each pixel starts Newton-Raphson on ∇Ω = 0, coloured by
    /// which equilibrium L1-L5 it reaches.</summary>
    public enum ThreeBodyView { Fates, LagrangeBasins }

    /// <summary>Launch direction of the <see cref="ThreeBodyView.Fates"/> view (#1943), about the
    /// centre of mass. <see cref="Prograde"/> (default): perpendicular to the position, in the
    /// primaries' sense of rotation (anticlockwise). <see cref="Retrograde"/>: the other way.
    /// <see cref="Radial"/>: straight out. <see cref="FixedAngle"/>: <c>ThreeBodyLaunchAngle</c>
    /// degrees from +x everywhere.</summary>
    public enum ThreeBodyLaunch { Prograde, Retrograde, Radial, FixedAngle }

    /// <summary>Launch space of <see cref="FractalType.MagnetisedBlackHole"/> (#1944).
    /// <see cref="Kick"/> (default): the pixel is (orbit radius ρ0, energy ℰ); the particle starts on
    /// the circular equatorial orbit at ρ0 and is kicked straight up the field to energy ℰ (the
    /// launch of Bautista &amp; Vega 2021). <see cref="Meridional"/>: the pixel is the start position
    /// (R, z), drawn mirrored about the field axis, at fixed ℰ and ℓ, launched at
    /// <c>MagBhLaunchAngle</c>.</summary>
    public enum MagnetisedBhView { Kick, Meridional }

    /// <summary>Which circular orbit the <see cref="MagnetisedBhView.Kick"/> view starts from: the ℓ+
    /// or ℓ− root of the circular-orbit condition (Bautista &amp; Vega eq. 4.2).</summary>
    public enum MagnetisedBhBranch { Plus, Minus }

    /// <summary>What colours a <see cref="FractalType.SpinningBinaryBasins"/> pixel (#1945).
    /// <see cref="Fates"/> (default): merged / separated past the separation radius / still orbiting after
    /// the orbit cap (Levin 2000's conservative criteria). <see cref="MergerSide"/>: merged with the relative
    /// position above (z &gt; 0) or below the initial orbital plane, separated, or still orbiting (after
    /// Levin's dissipative figure).</summary>
    public enum SpinningBinaryOutcomeMode { Fates, MergerSide }

    /// <summary>Launch space of <see cref="FractalType.MixmasterBasins"/> (#1946), both from Cornish &amp;
    /// Levin's PRD 55, 7489. <see cref="KasnerUV"/> (default, their Fig. 16): the pixel is (u, v) of the
    /// initial Kasner epoch, ω = <c>MixOmegaDot</c>, Ω from the constraint. <see cref="Anisotropy"/>
    /// (their Fig. 19): the pixel is (β+, β−) at Ω = <c>MixOmega</c>, (ln a)′ = <c>MixAlphaDot</c>,
    /// (ln b)′ = <c>MixBetaDot</c>, (ln c)′ from the constraint.</summary>
    public enum MixmasterView { KasnerUV, Anisotropy }

    /// <summary>What <see cref="FractalType.BlackHoleRingOrbits"/> shows (#1947). <see cref="Section"/>
    /// (default): the Poincaré section of a row of orbits. <see cref="Fates"/>: each section point launched,
    /// coloured by its fate.</summary>
    public enum BlackHoleRingView { Section, Fates }

    /// <summary>Section colouring (#1947): <see cref="Density"/> (crossings per pixel through the palette)
    /// or <see cref="ByOrbit"/> (each orbit its own Okabe-Ito colour, so islands separate).</summary>
    public enum BlackHoleRingColour { Density, ByOrbit }

    /// <summary>Which generator lays down the <see cref="FractalType.CosmicWeb"/> points: Soneira &amp; Peebles
    /// 1978 hierarchical clustering (#2021), or the Zel'dovich approximation on a Gaussian random field
    /// (#2022). Values are stored as ints: append only.</summary>
    public enum CosmicWebGenerator { SoneiraPeebles, Zeldovich, Voronoi }

    /// <summary>How a Soneira-Peebles clump places its sub-centres (#2021). <see cref="Dumbbell"/>: their final
    /// model (AJ 83, 845, 1978, Sec. IVc i), two sub-centres at a fixed separation in a random orientation.
    /// <see cref="UniformSphere"/>: their earlier model (Secs. IIa, IVa), eta sub-centres uniformly at random
    /// in the sphere.</summary>
    public enum CosmicWebPlacement { Dumbbell, UniformSphere }

    /// <summary>How many levels each Soneira-Peebles clump has (#2021): <see cref="TableI"/> draws L per clump
    /// from the paper's Table I (L = 7..12); <see cref="Fixed"/> uses <c>CosmicWebLevels</c> for every clump.</summary>
    public enum CosmicWebLevelMode { TableI, Fixed }

    /// <summary>How <see cref="FractalType.CosmicWeb"/> colours its splat (#2021). <see cref="Depth"/>: the theme
    /// at each pixel's mean depth, brightness from log density with gamma (the fractal-flame log-density
    /// display). <see cref="Density"/>: the theme at the log density (as the strange attractors).</summary>
    public enum CosmicWebColour { Depth, Density }

    /// <summary>#2024 — how the Cosmic Web points are drawn: a point splat, or a raymarched CIC density volume.</summary>
    public enum CosmicWebRender { Splat, Volume }

    /// <summary>#2167 — what a <see cref="FractalType.UserSystemVolume"/> draws: the boundaries between basins
    /// (cells with a neighbour of another fate), every decided fate, or one fate's basin.</summary>
    public enum UserSystemVolumeShow { Boundaries, Fates, OneFate }

    /// <summary>#2257 — what a User System pixel's colour shows (Physics Lab › Colouring). <see cref="Fate"/>:
    /// the fate's colour (<c>UserSysFateColors</c>, else the default fate palette), darker for later
    /// outcomes by <c>UserSysShadeByTime</c>. <see cref="TimeToFate"/> / <see cref="Steps"/> /
    /// <see cref="EnergyDrift"/>: the active palette on ln(1 + t), ln(1 + steps) or 16 + log10(relative
    /// drift of the declared energy), times 24 × <c>UserSysChannelScale</c> palette units.
    /// <see cref="FinalAngle"/> (#2262): the state variable <c>PhysicsAngleState</c> where the launch ended,
    /// one turn on the Phase Wheel. <see cref="Megno"/> / <see cref="Fli"/> / <see cref="Ftle"/> (#2149): the
    /// chaos indicators, as in <see cref="PhysicsColourBy"/>, and so are <see cref="FtleMax"/> and
    /// <see cref="Lyapunov"/> (#2234). <see cref="InvariantDrift"/> (#2234): the largest drift among the declared
    /// invariants, on the energy drift's scale. <see cref="LagrangianForward"/> / <see cref="LagrangianBackward"/> /
    /// <see cref="LagrangianSum"/> (#2263): the Lagrangian descriptor, as in <see cref="PhysicsColourBy"/>; a map has
    /// only the forward one. Append only.</summary>
    public enum UserSystemColourBy
    {
        Fate, TimeToFate, Steps, EnergyDrift, FinalAngle, Megno, Fli, Ftle, FtleMax, Lyapunov, InvariantDrift,
        LagrangianForward, LagrangianBackward, LagrangianSum,
    }

    /// <summary>#2235 — how the convergence check traces a launch again: at a tighter tolerance, or with a second method.</summary>
    public enum IntegrationCheck : byte { None, Tighter, SecondMethod }

    /// <summary>#2262 — what colours a pixel of the physics families without a channel setting of their own
    /// (three-body, spinning binaries, Mixmaster, magnetised black hole, black hole and ring, user potential,
    /// user Hamiltonian). <see cref="Fate"/> (default): the outcome's colour, darker for later outcomes.
    /// <see cref="Time"/> / <see cref="Steps"/>: ln(1 + time) / ln(1 + integrator steps) through the active
    /// palette. <see cref="FinalAngle"/>: the family's angle at the end, one turn on the Phase Wheel.
    /// #2149 — how fast launches next to each other part, on a fixed scale of its own for every theme:
    /// <see cref="Megno"/> the mean MEGNO (2 = regular motion, larger = chaotic), <see cref="Fli"/> the fast
    /// Lyapunov indicator (the largest log growth reached), <see cref="Ftle"/> the finite-time Lyapunov
    /// exponent (log growth over time). #2234 — <see cref="FtleMax"/> the largest finite-time exponent over every
    /// direction the launch can be moved in the picture, whose ridges trace the boundaries between flows;
    /// <see cref="Lyapunov"/> one exponent of the Lyapunov spectrum, or their sum (<c>PhysicsLyapunovIndex</c>).
    /// #2263 — <see cref="LagrangianForward"/> / <see cref="LagrangianBackward"/> / <see cref="LagrangianSum"/>:
    /// the Lagrangian descriptor M, how much ground the launch covers in the next <c>PhysicsLagrangianWindow</c> of
    /// time, in the last, or in both, as ln(1 + M) through the active palette. On three-body fates, user
    /// potentials and user Hamiltonians; the other families keep their fate colours. Append only.</summary>
    public enum PhysicsColourBy
    {
        Fate, Time, Steps, FinalAngle, Megno, Fli, Ftle, FtleMax, Lyapunov,
        LagrangianForward, LagrangianBackward, LagrangianSum,
    }

    /// <summary>#2263 — what a Lagrangian descriptor adds up along the orbit. <see cref="ArcLength"/> (default): the
    /// length of the orbit in phase space (Mancho et al. 2013). <see cref="PNorm"/>: the sum over the state
    /// variables of |rate|^p, p = <c>PhysicsLagrangianPower</c> (Lopesino et al. 2017), with sharper creases.</summary>
    public enum LagrangianNorm { ArcLength, PNorm }

    /// <summary>Launch space of <see cref="FractalType.UserPotentialBasins"/> (#1994), as
    /// <see cref="HenonHeilesView"/>: Plane (pixel = position) or Section (pixel = (y, vy) on x = 0).</summary>
    public enum UserPotentialView { Plane, Section }

    /// <summary>#1948 — the lens of <see cref="FractalType.MicrolensingMap"/>: a star field, or one
    /// unit-mass lens at the origin (the analytic check case).</summary>
    public enum MicrolensLayout { Field, Single }

    /// <summary>#1948 — star masses: all 1, or uniform in [MicroMassMin, 1].</summary>
    public enum MicrolensMassFunction { Equal, UniformRange }

    public enum RenderProfile { Preview, Final }

    /// <summary>
    /// Bitmask describing which per-pixel data a fractal calculator surfaces to
    /// the active <see cref="FracturingFog.Interefaces.IColorMap"/> at render
    /// time. Used by the slideshow / video slideshow + UI to filter out themes
    /// whose required data the active fractal cannot supply (e.g. orbit-trap
    /// themes need <see cref="SuppliesOrbit"/>, interior themes need
    /// <see cref="SuppliesInterior"/>, Phong/PBR 3D themes need
    /// <see cref="SuppliesNormals"/>).
    /// </summary>
    [Flags]
    public enum FractalCapabilities
    {
        None               = 0,
        /// <summary>Calculator fills <c>nx, ny</c> surface-normal channels
        /// (calls the 5-param <c>Map(..., nx, ny)</c> overload).</summary>
        SuppliesNormals    = 1 << 0,
        /// <summary>Calculator supplies a valid exterior distance estimate.</summary>
        SuppliesDE         = 1 << 1,
        /// <summary>Calculator routes orbit-aware themes through a scalar path
        /// that calls <c>IOrbitAwareColorMap.Sample</c> once per iteration.</summary>
        SuppliesOrbit      = 1 << 2,
        /// <summary>Calculator runs cycle detection over in-set pixels and
        /// dispatches to <c>IInteriorAwareColorMap.MapInterior</c>.</summary>
        SuppliesInterior   = 1 << 3,
        /// <summary>Calculator passes <c>finalZr, finalZi</c> at escape (9-param overload).</summary>
        SuppliesFinalZ     = 1 << 4,
        /// <summary>Calculator passes <c>dzdcR, dzdcI</c> at escape (9-param overload).</summary>
        SuppliesDerivative = 1 << 5,
        /// <summary>Calculator produces output amenable to histogram equalisation
        /// (smooth-count distribution dense enough that the EQ slider helps).</summary>
        SuppliesHistogram  = 1 << 6,
    }

    /// <summary>
    /// Per-<see cref="FractalType"/> lookup of which calculator features are
    /// available to colour maps at render time. Single source of truth for
    /// theme / fractal compatibility filtering. Add new fractal types to the
    /// switch — the default arm conservatively returns <c>None</c>.
    /// </summary>
    public static class FractalCapabilityMap
    {
        public static FractalCapabilities For(FractalType ft) => ft switch
        {
            // Holomorphic 2D escape-time set — full pipeline.
            FractalType.Mandelbrot
                or FractalType.Julia
                or FractalType.Multibrot
                or FractalType.GeneratedMandelbrotZ2
                or FractalType.GeneratedMandelbrotZ3
                or FractalType.GeneratedMandelbrotZ4
                or FractalType.GeneratedMandelbrotZ5
                or FractalType.Phoenix
                or FractalType.Spider
                or FractalType.Magnet1
                or FractalType.Magnet2
                => FractalCapabilities.SuppliesNormals
                 | FractalCapabilities.SuppliesDE
                 | FractalCapabilities.SuppliesOrbit
                 | FractalCapabilities.SuppliesInterior
                 | FractalCapabilities.SuppliesFinalZ
                 | FractalCapabilities.SuppliesDerivative
                 | FractalCapabilities.SuppliesHistogram,

            // Antiholomorphic / non-holomorphic 2D. conj(z)² (and |z| in Burning
            // Ship) is not complex-differentiable, so there is no exact analytic
            // dz/dc. The kernels still track an *approximate* derivative (see
            // TricornKernel: "track as if Mandelbrot"), and the escape-time /
            // generated / TearDrop calculators already fill DistanceBuffer from
            // it — so SuppliesDE exposes the DistanceField theme family with a
            // plausible (not metrically exact) estimate. SuppliesDerivative is
            // withheld: derivative-bailout themes assume an analytic dz/dc.
            FractalType.BurningShip
                or FractalType.Tricorn
                or FractalType.GeneratedBurningShip
                or FractalType.GeneratedTricorn
                or FractalType.Glynn
                or FractalType.TearDrop
                => FractalCapabilities.SuppliesNormals
                 | FractalCapabilities.SuppliesDE
                 | FractalCapabilities.SuppliesOrbit
                 | FractalCapabilities.SuppliesFinalZ
                 | FractalCapabilities.SuppliesHistogram,

            // Entire transcendental Julia (#854). Tracks a chain-rule derivative
            // (DE / normal / final-z) but no per-iteration orbit sampling, so
            // SuppliesOrbit is withheld.
            FractalType.TranscendentalJulia
                => FractalCapabilities.SuppliesNormals
                 | FractalCapabilities.SuppliesDE
                 | FractalCapabilities.SuppliesFinalZ
                 | FractalCapabilities.SuppliesHistogram,

            // Newton-like root finders — basins + iteration shading.
            FractalType.Newton
                or FractalType.Nova
                or FractalType.Halley
                or FractalType.Secant
                => FractalCapabilities.SuppliesNormals
                 | FractalCapabilities.SuppliesFinalZ
                 | FractalCapabilities.SuppliesHistogram,

            // 3D distance-estimation raymarchers — normals + DE only.
            FractalType.Mandelbulb
                or FractalType.Kleinian
                or FractalType.Mandelbox
                or FractalType.AmazingOctahedron   // #2229
                or FractalType.QuaternionJulia
                or FractalType.QuaternionMandelbrot
                or FractalType.Kifs
                or FractalType.BicomplexMandelbrot
                or FractalType.Coquaternion
                or FractalType.Julibrot
                or FractalType.UserBulb
                => FractalCapabilities.SuppliesNormals
                 | FractalCapabilities.SuppliesDE,

            // User-equation / Sandbox — orbit-aware via IOrbitAwareColorMap
            // dispatch in the per-pixel loop (P5). Interior (Brent cycle
            // detection) remains out of scope.
            FractalType.UserEquation
                or FractalType.Sandbox
                => FractalCapabilities.SuppliesNormals
                 | FractalCapabilities.SuppliesOrbit
                 | FractalCapabilities.SuppliesHistogram,

            // Apollonian gasket — direct-color circle packing. Not escape-time,
            // but each disk is painted as a lit sphere-imposter that supplies a
            // per-pixel surface normal (nx, ny) to the 3D Phong/Relief themes
            // (ApollonianCalculator.PaintDisk). No orbit / DE / final-z data.
            FractalType.Apollonian
                => FractalCapabilities.SuppliesNormals
                 | FractalCapabilities.SuppliesHistogram,

            // Wada mirror spheres (#1440) — categorical exit opening through
            // IBilliardColorMap only; no normals / DE / orbit data for themes.
            FractalType.MirrorSpheres => FractalCapabilities.None,

            // #1923 — black hole shadows: categorical fate through IBilliardColorMap, or the
            // 3-param Map on the escaped rays' delay; no normals / DE / orbit data.
            FractalType.BlackHoleShadow => FractalCapabilities.None,

            // #1942 — Hénon-Heiles exit basins: categorical exit through IBilliardColorMap, or
            // the 3-param Map on a channel; no normals / DE / orbit data.
            FractalType.HenonHeilesBasins => FractalCapabilities.None,

            // #1943 — restricted three-body: categorical fate / Lagrange basin through
            // IBilliardColorMap (or INewtonColorMap for the Lagrange view); no normals / DE / orbit data.
            FractalType.ThreeBodyBasins => FractalCapabilities.None,

            // #1944 — magnetised black hole: categorical fate through IBilliardColorMap; no
            // normals / DE / orbit data.
            FractalType.MagnetisedBlackHole => FractalCapabilities.None,

            // #1945 — spinning binaries: categorical outcome through IBilliardColorMap; no
            // normals / DE / orbit data.
            FractalType.SpinningBinaryBasins => FractalCapabilities.None,

            // #1946 — Mixmaster: categorical collapsing axis through IBilliardColorMap; no
            // normals / DE / orbit data.
            FractalType.MixmasterBasins => FractalCapabilities.None,

            // #1947 — black hole + ring: section density / categorical fates; no normals / DE / orbit data.
            FractalType.BlackHoleRingOrbits => FractalCapabilities.None,
            FractalType.UserPotentialBasins => FractalCapabilities.None,
            FractalType.UserHamiltonianBasins => FractalCapabilities.None,
            FractalType.UserSystemBasins => FractalCapabilities.None,   // #2161 categorical fates
            FractalType.UserSystemVolume => FractalCapabilities.None,   // #2167 categorical fates in 3D
            FractalType.MicrolensingMap => FractalCapabilities.None,
            // #2021 — Cosmic Web: a log-density point splat; no normals / DE / orbit data.
            FractalType.CosmicWeb => FractalCapabilities.None,

            // #1713 — Math Plane 3D draws its own colours (a diagram, no per-pixel data).
            FractalType.MathPlane3D => FractalCapabilities.None,

            // Histogram / chaos-game families — no normals, no orbit data
            // surfaced to per-pixel themes (each calculator paints through the
            // 3-param Map overload only).
            FractalType.IFS
                or FractalType.LSystem
                or FractalType.StrangeAttractor
                or FractalType.BuddhaBrot
                or FractalType.Nebulabrot
                or FractalType.AntiBuddhabrot
                or FractalType.AntiNebulabrot
                or FractalType.DualBuddhabrot
                or FractalType.Dla
                or FractalType.Flame
                or FractalType.Plasma
                or FractalType.AcidWarp
                or FractalType.Logistic
                or FractalType.Lyapunov
                or FractalType.ChaoticBilliard
                or FractalType.BilliardRays
                or FractalType.SlitCascade   // #1569 — log intensity on the SmoothBuffer
                or FractalType.TalbotCarpet  // #1570
                or FractalType.PrecisionField
                // Dual-orbit escape-geometry (#864) — a derived escape-space scalar
                // over the SmoothBuffer (PrecisionField precedent).
                or FractalType.JulibrotPair
                // Indra's Pearls (#892) — combinatorial word-enumeration point
                // cloud coloured by log-density; no normals / orbit / DE surfaced.
                or FractalType.IndrasPearls
                => FractalCapabilities.SuppliesHistogram,

            _ => FractalCapabilities.None,
        };
    }

}
