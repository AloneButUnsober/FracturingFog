// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Models/FractalCapabilities.cs
//
// Motion-class classifier for the video slideshow (multi-type roadmap #91).
// Answers "what does an unattended zoom leg *mean* for this fractal family?"
// so the slideshow can route each region to the right leg motion model
// instead of the historical Mandelbrot-only gate.
//
//   • Zoomable2D  — 2D escape-time / self-similar. Plane point-zoom reveals
//                   deeper detail (Mandelbrot, Julia, Newton, Apollonian, …).
//                   These get real zoom legs in P1 (#91).
//   • Raymarch3D  — distance-estimated raymarch. "Zoom" is a camera fly, not a
//                   plane zoom (Mandelbulb, Mandelbox, KIFS, Quaternion, …).
//                   Camera-fly legs land in P3 (#93).
//   • NonSpatial  — pan/zoom is a no-op or addresses the wrong axis (Plasma,
//                   Flame, DLA, Logistic, Buddhabrot family, IFS/L-System/
//                   attractors). Static-hold / param-sweep legs land in P4 (#94).
//
// IsUserCode flags the three families that execute user-authored code
// (UserEquation, Sandbox, UserBulb). The slideshow pool excludes them even
// when their geometry would otherwise qualify — they round-trip source by
// name/embed and are the RCE-sensitive set gated by Server/Guard/
// FractalTypeAllowlist on any networked path.
//
// NB: the name is FractalMotionCapabilities (not FractalCapabilities) — the
// latter is already the [Flags] per-pixel-data bitmask in Enums.cs.

namespace FracturingFog.Models
{
    /// <summary>
    /// What an unattended video-slideshow zoom leg means for a fractal family.
    /// See <see cref="FractalMotionCapabilities.MotionClass"/>.
    /// </summary>
    public enum FractalMotionClass
    {
        /// <summary>2D escape-time / self-similar — plane point-zoom reveals
        /// deeper detail. Real zoom legs (P1, #91).</summary>
        Zoomable2D,

        /// <summary>Raymarched 3D — "zoom" is a camera fly, not a plane zoom.
        /// Camera-fly legs (P3, #93).</summary>
        Raymarch3D,

        /// <summary>Pan/zoom is a no-op or wrong-axis — static-hold / param-sweep
        /// legs only (P4, #94).</summary>
        NonSpatial,
    }

    /// <summary>
    /// Pure, side-effect-free capability lookups for a <see cref="FractalType"/>.
    /// </summary>
    public static class FractalMotionCapabilities
    {
        /// <summary>
        /// Classifies how a video-slideshow leg should move for this family.
        /// Purely geometric — does not consider the user-code exclusion
        /// (see <see cref="IsUserCode"/>).
        /// </summary>
        public static FractalMotionClass MotionClass(FractalType type) => type switch
        {
            // ── 2D escape-time / self-similar — real plane zoom ──────────────
            FractalType.Mandelbrot => FractalMotionClass.Zoomable2D,
            FractalType.Julia => FractalMotionClass.Zoomable2D,
            FractalType.BurningShip => FractalMotionClass.Zoomable2D,
            FractalType.Tricorn => FractalMotionClass.Zoomable2D,
            FractalType.Multibrot => FractalMotionClass.Zoomable2D,
            FractalType.Phoenix => FractalMotionClass.Zoomable2D,
            FractalType.Newton => FractalMotionClass.Zoomable2D,
            FractalType.Nova => FractalMotionClass.Zoomable2D,
            FractalType.Magnet1 => FractalMotionClass.Zoomable2D,
            FractalType.Magnet2 => FractalMotionClass.Zoomable2D,
            FractalType.Glynn => FractalMotionClass.Zoomable2D,
            FractalType.Halley => FractalMotionClass.Zoomable2D,
            FractalType.Secant => FractalMotionClass.Zoomable2D,
            FractalType.Spider => FractalMotionClass.Zoomable2D,
            FractalType.TearDrop => FractalMotionClass.Zoomable2D,
            FractalType.Apollonian => FractalMotionClass.Zoomable2D,
            FractalType.ChaoticBilliard => FractalMotionClass.Zoomable2D,
            FractalType.BilliardRays => FractalMotionClass.Zoomable2D,
            FractalType.BlackHoleShadow => FractalMotionClass.Zoomable2D,   // #1923 impact-parameter plane
            FractalType.HenonHeilesBasins => FractalMotionClass.Zoomable2D, // #1942 launch plane / section
            FractalType.ThreeBodyBasins => FractalMotionClass.Zoomable2D,   // #1943 rotating-frame plane
            FractalType.MagnetisedBlackHole => FractalMotionClass.Zoomable2D, // #1944 (ρ0, ℰ) / meridional plane
            FractalType.SpinningBinaryBasins => FractalMotionClass.Zoomable2D, // #1945 (θ1, θ2) spin-angle plane
            FractalType.MixmasterBasins => FractalMotionClass.Zoomable2D,   // #1946 (u, v) / (β+, β−) plane
            FractalType.BlackHoleRingOrbits => FractalMotionClass.Zoomable2D, // #1947 equatorial section (r, u^r)
            FractalType.UserPotentialBasins => FractalMotionClass.Zoomable2D, // #1994 launch plane / section
            FractalType.UserHamiltonianBasins => FractalMotionClass.Zoomable2D, // #1997 two launch variables
            FractalType.UserSystemBasins => FractalMotionClass.Zoomable2D, // #2161 two launch state variables
            FractalType.MicrolensingMap => FractalMotionClass.Zoomable2D, // #1948 the source plane
            FractalType.SlitCascade => FractalMotionClass.Zoomable2D,   // #1569
            FractalType.TalbotCarpet => FractalMotionClass.Zoomable2D,  // #1570
            FractalType.MathPlane => FractalMotionClass.Zoomable2D,
            FractalType.PrecisionField => FractalMotionClass.Zoomable2D,
            // Dual-orbit escape-geometry (#864) — a 2D field over the s-plane.
            FractalType.JulibrotPair => FractalMotionClass.Zoomable2D,
            // Indra's Pearls (#892) — 2D Möbius-group limit set; deeper words
            // auto-reveal on zoom (Apollonian contract).
            FractalType.IndrasPearls => FractalMotionClass.Zoomable2D,
            // Markus–Lyapunov: a genuine self-similar 2D parameter plane —
            // point-zoom into (a, b) reveals structure at all scales (unlike the
            // 1D-stretched Logistic bifurcation, which stays NonSpatial).
            FractalType.Lyapunov => FractalMotionClass.Zoomable2D,
            FractalType.TranscendentalJulia => FractalMotionClass.Zoomable2D,
            FractalType.GeneratedMandelbrotZ2 => FractalMotionClass.Zoomable2D,
            FractalType.GeneratedMandelbrotZ3 => FractalMotionClass.Zoomable2D,
            FractalType.GeneratedMandelbrotZ4 => FractalMotionClass.Zoomable2D,
            FractalType.GeneratedMandelbrotZ5 => FractalMotionClass.Zoomable2D,
            FractalType.GeneratedTricorn => FractalMotionClass.Zoomable2D,
            FractalType.GeneratedBurningShip => FractalMotionClass.Zoomable2D,
            // User-code 2D escape-time — geometry is zoomable, but excluded from
            // the slideshow pool by IsUserCode.
            FractalType.UserEquation => FractalMotionClass.Zoomable2D,
            FractalType.Sandbox => FractalMotionClass.Zoomable2D,

            // ── Raymarched 3D — camera fly, not plane zoom ───────────────────
            FractalType.Mandelbulb => FractalMotionClass.Raymarch3D,
            FractalType.Mandelbox => FractalMotionClass.Raymarch3D,
            FractalType.AmazingOctahedron => FractalMotionClass.Raymarch3D,   // #2229
            FractalType.Kifs => FractalMotionClass.Raymarch3D,
            FractalType.QuaternionJulia => FractalMotionClass.Raymarch3D,
            FractalType.QuaternionMandelbrot => FractalMotionClass.Raymarch3D,
            FractalType.Kleinian => FractalMotionClass.Raymarch3D,
            // #1440 — analytic ray trace, but the same orbit camera: zoom is a dolly.
            FractalType.MirrorSpheres => FractalMotionClass.Raymarch3D,
            // #1713 — a mesh renderer, but the same orbit camera contract: zoom is a dolly.
            FractalType.MathPlane3D => FractalMotionClass.Raymarch3D,
            FractalType.CosmicWeb => FractalMotionClass.Raymarch3D,   // #2021 orbit camera, CPU point splat
            FractalType.UserSystemVolume => FractalMotionClass.Raymarch3D,   // #2167 orbit camera, fate volume
            FractalType.BicomplexMandelbrot => FractalMotionClass.Raymarch3D,
            FractalType.Coquaternion => FractalMotionClass.Raymarch3D,
            FractalType.Julibrot => FractalMotionClass.Raymarch3D,
            FractalType.UserBulb => FractalMotionClass.Raymarch3D,

            // ── Non-spatial — zoom is a no-op or addresses the wrong axis ────
            FractalType.BuddhaBrot => FractalMotionClass.NonSpatial,
            FractalType.Nebulabrot => FractalMotionClass.NonSpatial,
            FractalType.AntiBuddhabrot => FractalMotionClass.NonSpatial,
            FractalType.AntiNebulabrot => FractalMotionClass.NonSpatial,
            FractalType.DualBuddhabrot => FractalMotionClass.NonSpatial,
            FractalType.IFS => FractalMotionClass.NonSpatial,
            FractalType.LSystem => FractalMotionClass.NonSpatial,
            FractalType.StrangeAttractor => FractalMotionClass.NonSpatial,
            FractalType.Logistic => FractalMotionClass.NonSpatial,
            FractalType.Plasma => FractalMotionClass.NonSpatial,
            FractalType.AcidWarp => FractalMotionClass.NonSpatial,
            FractalType.Flame => FractalMotionClass.NonSpatial,
            FractalType.Dla => FractalMotionClass.NonSpatial,
            // Random tiling: the placement IS the image; pan/zoom can't reuse the
            // packing state, so zoom is a no-op (matches DLA). P1 ships zoom-off.
            FractalType.RandomTile => FractalMotionClass.NonSpatial,

            // Unknown/future types default to NonSpatial so a new family never
            // silently lands a broken zoom leg in the slideshow.
            _ => FractalMotionClass.NonSpatial,
        };

        /// <summary>
        /// True for families that execute user-authored code (UserEquation,
        /// Sandbox, UserBulb). Excluded from the video-slideshow pool regardless
        /// of motion class; gated by <c>FractalTypeAllowlist</c> on networked
        /// paths (RCE risk).
        /// </summary>
        public static bool IsUserCode(FractalType type) => type switch
        {
            FractalType.UserEquation => true,
            FractalType.Sandbox => true,
            FractalType.UserBulb => true,
            _ => false,
        };

        /// <summary>
        /// True when a region of this type is eligible for a real zoom leg in the
        /// video slideshow today (P1, #91): 2D-zoomable and not user code.
        /// Raymarch3D (P3) and NonSpatial (P4) return false until their leg
        /// motion models land.
        /// </summary>
        public static bool SupportsVideoZoomLeg(FractalType type)
            => MotionClass(type) == FractalMotionClass.Zoomable2D && !IsUserCode(type);

        /// <summary>
        /// True when a region of this type is eligible for a camera-fly leg in
        /// the video slideshow (P3, #93): raymarched-3D and not user code. The
        /// camera dolly rides the same VideoLoop zoom interpolation the 2D legs
        /// use — every 3D calculator derives its camera distance as
        /// <c>CameraDistance / Zoom</c>, so a log-lerp of Zoom from a wide
        /// establishing value to the authored framing flies the camera in.
        /// UserBulb is raymarched-3D but excluded (user code).
        /// </summary>
        public static bool SupportsVideoCameraLeg(FractalType type)
            => MotionClass(type) == FractalMotionClass.Raymarch3D && !IsUserCode(type);

        /// <summary>
        /// True when a region of this type plays a static-hold leg in the video
        /// slideshow (P4, #94): non-spatial and not user code. Plane zoom is a
        /// no-op or wrong-axis for these, so the leg renders the authored frame
        /// once and holds it (cross-fading in/out like a zoom leg) instead of a
        /// broken zoom.
        /// </summary>
        public static bool SupportsVideoHoldLeg(FractalType type)
            => MotionClass(type) == FractalMotionClass.NonSpatial && !IsUserCode(type);

        /// <summary>
        /// True for the non-spatial families whose static-hold leg can instead
        /// run a smooth, cheap mid-leg param sweep (#806): Logistic (pan the
        /// r-window along the plane X = r axis) and AcidWarp (morph the flow
        /// position). These re-render per frame, so only families whose per-frame
        /// calc is cheap and whose sweep is visually smooth qualify — the slow or
        /// non-smooth generators (Flame, DLA, Plasma, Buddhabrot) stay static-hold
        /// / Ken-Burns. Requires <see cref="SupportsVideoHoldLeg"/>.
        /// </summary>
        public static bool SupportsVideoParamSweep(FractalType type) => type switch
        {
            FractalType.Logistic => true,
            FractalType.AcidWarp => true,
            _ => false,
        };

        /// <summary>
        /// True for the Buddhabrot-family hold legs that can render as a
        /// progressive accumulation (#806): re-present the sample buffer as it
        /// builds over the leg (the image "develops") instead of a single render.
        /// Requires <see cref="SupportsVideoHoldLeg"/>. Shares the
        /// "animate hold legs" opt-in with <see cref="SupportsVideoParamSweep"/>.
        /// </summary>
        public static bool SupportsVideoBuddhaAccumulation(FractalType type) => type switch
        {
            FractalType.BuddhaBrot => true,
            FractalType.Nebulabrot => true,
            FractalType.AntiBuddhabrot => true,
            FractalType.AntiNebulabrot => true,
            FractalType.DualBuddhabrot => true,
            _ => false,
        };

        /// <summary>
        /// #1524 — true for the 2D family the Sweep motion reveals: Billiard Rays draws its
        /// rays in the order they are emitted, over the leg. It also zooms (its Auto motion),
        /// so only an explicit Sweep picks this.
        /// </summary>
        public static bool SupportsVideoRayReveal(FractalType type) => type == FractalType.BilliardRays;

        /// <summary>True when a region of this type gets any motion leg in the
        /// video slideshow — a 2D zoom leg (P1), a 3D camera-fly leg (P3), or a
        /// non-spatial static-hold leg (P4). Only user-code families (excluded
        /// for RCE safety) return false.</summary>
        public static bool SupportsVideoLeg(FractalType type)
            => SupportsVideoZoomLeg(type)
            || SupportsVideoCameraLeg(type)
            || SupportsVideoHoldLeg(type);
    }

    /// <summary>
    /// The DE raymarchers the shared mesh exporter (<c>RaymarchMeshSampler</c>, #101)
    /// can build an object-space distance estimator for. Single source of truth for
    /// the params panel's Export Mesh button, the sampler and the <c>--meshexport</c>
    /// gate — it lives here because UI.Avalonia cannot reference Engine, and a
    /// hand-kept UI list drifted (Coquaternion showed the button with no sampler).
    /// UserBulb is excluded: its compiled-kernel DE exports via its own editor.
    /// </summary>
    public static class MeshExportCapabilities
    {
        public static readonly FractalType[] Types =
        {
            FractalType.Mandelbulb,
            FractalType.Mandelbox,
            FractalType.AmazingOctahedron,   // #2229
            FractalType.Kifs,
            FractalType.QuaternionJulia,
            FractalType.QuaternionMandelbrot,
            FractalType.Kleinian,
            FractalType.BicomplexMandelbrot,
            FractalType.Coquaternion,
            FractalType.Julibrot,
        };

        public static bool IsMeshExportable(FractalType type) => System.Array.IndexOf(Types, type) >= 0;
    }

    /// <summary>#2262 — which physics families follow the shared colouring keys.</summary>
    public static class PhysicsColouringCapabilities
    {
        /// <summary>The family's colour follows <c>PhysicsColourBy</c> and <c>PhysicsChannelScale</c>.</summary>
        public static bool UsesColourBy(FractalType t) => t is FractalType.ThreeBodyBasins or FractalType.SpinningBinaryBasins
            or FractalType.MixmasterBasins or FractalType.MagnetisedBlackHole or FractalType.BlackHoleRingOrbits
            or FractalType.UserPotentialBasins or FractalType.UserHamiltonianBasins;

        /// <summary>The family honours <c>PhysicsShadeFates</c> (hue = fate, brightness = channel).</summary>
        public static bool UsesShadeFates(FractalType t) => UsesColourBy(t)
            || t is FractalType.HenonHeilesBasins or FractalType.UserSystemBasins or FractalType.UserSystemVolume;

        /// <summary>The Final angle colouring reads the state variable <c>PhysicsAngleState</c>.</summary>
        public static bool UsesAngleState(FractalType t) => t is FractalType.UserHamiltonianBasins or FractalType.UserSystemBasins;

        /// <summary>#2234 — the colouring shows an exponent of the Lyapunov spectrum, so it reads
        /// <c>PhysicsLyapunovIndex</c>. (A launch volume keeps no trajectories, so it shows none.)</summary>
        public static bool ShowsLyapunov(FractalType t, FractalParameters p) => t switch
        {
            FractalType.HenonHeilesBasins => p.HenonHeilesChannel == HenonHeilesChannel.Lyapunov,
            FractalType.UserSystemBasins => p.UserSysColourBy == UserSystemColourBy.Lyapunov,
            _ => UsesColourBy(t) && p.PhysicsColourBy == PhysicsColourBy.Lyapunov,
        };

        /// <summary>#2263 — the family can measure a Lagrangian descriptor: its orbit runs in plain time, and its
        /// equations can be run backward from the launch. (Not the binaries, Mixmaster, or the two black hole
        /// orbit families, whose coordinates or clocks are singular; not a launch volume, which keeps no orbits.)</summary>
        public static bool UsesLagrangian(FractalType t) => t is FractalType.HenonHeilesBasins or FractalType.ThreeBodyBasins
            or FractalType.UserPotentialBasins or FractalType.UserHamiltonianBasins or FractalType.UserSystemBasins;

        /// <summary>#2263 — the colouring asks for a Lagrangian descriptor (whether or not the family measures one).</summary>
        public static bool AsksForLagrangian(FractalType t, FractalParameters p) => t switch
        {
            FractalType.HenonHeilesBasins => p.HenonHeilesChannel >= HenonHeilesChannel.LagrangianForward,
            FractalType.UserSystemBasins => p.UserSysColourBy >= UserSystemColourBy.LagrangianForward,
            _ => UsesColourBy(t) && p.PhysicsColourBy >= PhysicsColourBy.LagrangianForward,
        };

        /// <summary>#2049 — the family honours <c>PhysicsSolidBlocks</c>. (Hénon-Heiles and the black hole
        /// shadows have their own switch.)</summary>
        public static bool UsesSolidBlocks(FractalType t) => UsesColourBy(t) || t is FractalType.UserSystemBasins;

        /// <summary>#2049 — these settings draw every outcome in one flat colour, which solid blocks need. A
        /// theme can still shade on top; the engine checks that.</summary>
        public static bool FlatOutcomes(FractalType t, FractalParameters p) => t switch
        {
            FractalType.HenonHeilesBasins => p.HenonHeilesChannel == HenonHeilesChannel.Exit && (!p.HenonHeilesShadeExits || p.CategoryShade <= 0),
            FractalType.UserSystemBasins => p.UserSysColourBy == UserSystemColourBy.Fate && p.UserSysShadeByTime <= 0,
            FractalType.BlackHoleRingOrbits when p.BhRingView != BlackHoleRingView.Fates => false,
            _ => UsesSolidBlocks(t) && p.PhysicsColourBy == PhysicsColourBy.Fate && p.CategoryShade <= 0,
        };

        /// <summary>#2049 — set what <see cref="FlatOutcomes"/> asks for (the ring's view too).</summary>
        public static void MakeOutcomesFlat(FractalType t, FractalParameters p)
        {
            switch (t)
            {
                case FractalType.HenonHeilesBasins:
                    p.HenonHeilesChannel = HenonHeilesChannel.Exit;
                    p.HenonHeilesShadeExits = false;
                    break;
                case FractalType.UserSystemBasins:
                    p.UserSysColourBy = UserSystemColourBy.Fate;
                    p.UserSysShadeByTime = 0;
                    break;
                default:
                    if (t == FractalType.BlackHoleRingOrbits) p.BhRingView = BlackHoleRingView.Fates;
                    p.PhysicsColourBy = PhysicsColourBy.Fate;
                    p.CategoryShade = 0;
                    break;
            }
        }
    }

    /// <summary>#1335 — the families whose primary march honours
    /// <see cref="FractalParameters.MarchRelaxation"/> (over-relaxed sphere tracing):
    /// the DE raymarchers, with three left out. User Bulb: a numeric DE is not a
    /// true distance bound, so the overlap test could pass a step through the
    /// surface. Coquaternion: the same, measured — ω 1.5 lost 5% of its hits (2% of
    /// the pixels flipped). Kleinian: its limit-set DE made the relaxed march slower
    /// (up to 45% when zoomed in), and it has its own under-relaxation knob
    /// (KleinianDeFactor).</summary>
    /// <summary>#1382 — the families whose supersampling can be adaptive: Mandelbrot
    /// (#1344), the ten 3D raymarchers, whose CPU march honours a pixel mask, and the
    /// other 2D escape-time and root-finding families.</summary>
    public static class AdaptiveAaCapabilities
    {
        public static bool Supports(FractalType type) => type == FractalType.Mandelbrot || RidesAlong(type);

        /// <summary>The families whose region snapshot carries the settings beside their
        /// own block (Mandelbrot's block holds them itself).</summary>
        public static bool RidesAlong(FractalType type) => IsRaymarch3D(type) || IsEscapeTime2D(type) || IsRayTraced2D(type);

        /// <summary>#1969 — the 2D ray tracers that implement <c>IAdaptiveAaCalculator</c>: the black
        /// hole shadows (each pixel one traced ray; the lensed sky aliases without AA).</summary>
        public static bool IsRayTraced2D(FractalType type) => type is FractalType.BlackHoleShadow or FractalType.HenonHeilesBasins or FractalType.UserPotentialBasins or FractalType.UserHamiltonianBasins or FractalType.UserSystemBasins or FractalType.ThreeBodyBasins
            or FractalType.MagnetisedBlackHole or FractalType.SpinningBinaryBasins
            or FractalType.MixmasterBasins   // #1942 #1943 #1944 #1945 #1946
            or FractalType.BlackHoleRingOrbits;   // #1814: the Fates view (the section view takes full samples)

        /// <summary>The 2D alt calculators that implement <c>IAdaptiveAaCalculator</c>:
        /// EscapeTimeCalculator's families, the root finders (Newton, Nova, Halley,
        /// Secant), the transcendental Julia sets, Lyapunov and user equations; #1814: the
        /// generated families, Teardrop, Sandbox, the precision field, the chaotic billiard,
        /// the slit cascade, the Talbot carpet and the Julibrot pair. Every one computes a
        /// pixel from its own coordinate alone. The rest of the 2D families take full samples:
        /// they plot orbits or points over the frame (Logistic, attractors, Buddhabrots, flames,
        /// IFS, L-systems, billiard rays, microlensing, Apollonian, Indra's Pearls) or draw with
        /// vector graphics that are already smooth (the Math Planes).</summary>
        public static bool IsEscapeTime2D(FractalType type) => type is
            FractalType.Julia or FractalType.BurningShip or FractalType.Tricorn
            or FractalType.Multibrot or FractalType.Phoenix or FractalType.Magnet1
            or FractalType.Magnet2 or FractalType.Glynn or FractalType.Spider
            or FractalType.Newton or FractalType.Nova or FractalType.Halley
            or FractalType.Secant or FractalType.TranscendentalJulia
            or FractalType.Lyapunov or FractalType.UserEquation
            or FractalType.GeneratedMandelbrotZ2 or FractalType.GeneratedMandelbrotZ3
            or FractalType.GeneratedMandelbrotZ4 or FractalType.GeneratedMandelbrotZ5
            or FractalType.GeneratedTricorn or FractalType.GeneratedBurningShip
            or FractalType.TearDrop or FractalType.Sandbox or FractalType.PrecisionField
            or FractalType.ChaoticBilliard or FractalType.SlitCascade
            or FractalType.TalbotCarpet or FractalType.JulibrotPair;

        /// <summary>The 3D raymarchers (the alt calculators that implement
        /// <c>IAdaptiveAaCalculator</c>).</summary>
        public static bool IsRaymarch3D(FractalType type) => type is
            FractalType.Mandelbulb or FractalType.Mandelbox or FractalType.Kifs
            or FractalType.QuaternionJulia or FractalType.QuaternionMandelbrot
            or FractalType.Kleinian or FractalType.BicomplexMandelbrot
            or FractalType.Coquaternion or FractalType.Julibrot or FractalType.UserBulb
            or FractalType.AmazingOctahedron;   // #2229
    }

    /// <summary>#1343 / #1394 / #1811 — the families with solid-region skipping: the step is a
    /// polynomial in the pixel's coordinate, so the in-set area has no holes. (Burning Ship and
    /// Tricorn are not; Phoenix, Magnet, Glynn and Spider are not polynomials either.)</summary>
    public static class SolidRegionCapabilities
    {
        public static bool Supports(FractalType type) => type is FractalType.Mandelbrot
            or FractalType.Julia or FractalType.Multibrot || RidesAlong(type);

        /// <summary>The families whose region snapshot has no block of its own to hold the settings.</summary>
        public static bool RidesAlong(FractalType type) => type is
            FractalType.GeneratedMandelbrotZ2 or FractalType.GeneratedMandelbrotZ3
            or FractalType.GeneratedMandelbrotZ4 or FractalType.GeneratedMandelbrotZ5;
    }

    public static class MarchRelaxationCapabilities
    {
        public static bool UsesMarchRelaxation(FractalType type) => type is
            FractalType.Mandelbulb or FractalType.Mandelbox or FractalType.Kifs
            or FractalType.QuaternionJulia or FractalType.QuaternionMandelbrot
            or FractalType.BicomplexMandelbrot or FractalType.Julibrot
            or FractalType.AmazingOctahedron;   // #2229
    }
}
