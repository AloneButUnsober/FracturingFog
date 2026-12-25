// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/FractalTypeCatalog.cs
//
// #2057 — typed catalog of the built-in fractal types: display label (moved
// out of MainViewModel.BuiltInFractalLabels), category, dimension, search
// keywords and a one-line description. Drives the toolbar Type picker
// (categorised, searchable) and any other list of types (Scene Editor shot
// picker, Quick Switch #2059). Order here is the picker's order inside each
// category and the "Default" list order.
//
// Descriptions are short, plain statements of what the type renders. The
// people and models behind each family are credited where the family is
// implemented and in Docs/Resources-Bibliography.md; the labels below keep
// the attributions they already carried in the toolbar combo.

using System;
using System.Collections.Generic;

namespace FracturingFog.Models
{
    /// <summary>Picker category for a fractal type (#2057). Order = rail order.</summary>
    public enum FractalTypeCategory
    {
        EscapeTime,
        RootFinding,
        OrbitDensity,
        JulibrotSpace,
        Raymarched3D,
        MobiusCircles,
        ChaosMaps,
        PhysicsGravity,
        PhysicsBasins,
        PhysicsWaves,
        Generative,
        MathPlane,
        UserCode,
        CalcGen,
    }

    /// <summary>One built-in fractal type as the pickers show it.</summary>
    /// <param name="Type">The enum value.</param>
    /// <param name="Label">Display name (the old toolbar combo label).</param>
    /// <param name="Category">Picker category.</param>
    /// <param name="Description">One line: what the type renders.</param>
    /// <param name="Keywords">Extra search terms (space separated).</param>
    public sealed record FractalTypeInfo(
        FractalType Type, string Label, FractalTypeCategory Category, string Description, string Keywords = "")
    {
        /// <summary>True for types rendered in 3D camera space
        /// (<see cref="ViewState.FractalViewState.IsThreeD"/>).</summary>
        public bool IsThreeD => ViewState.FractalViewState.IsThreeD(Type);

        /// <summary>True for the three Physics categories.</summary>
        public bool IsPhysics => FractalTypeCatalog.IsPhysics(Category);
    }

    /// <summary>The built-in fractal type catalog (#2057).</summary>
    public static class FractalTypeCatalog
    {
        private static FractalTypeInfo E(FractalType t, string label, FractalTypeCategory c, string desc, string kw = "")
            => new(t, label, c, desc, kw);

        private const FractalTypeCategory Esc = FractalTypeCategory.EscapeTime;
        private const FractalTypeCategory Root = FractalTypeCategory.RootFinding;
        private const FractalTypeCategory Orbit = FractalTypeCategory.OrbitDensity;
        private const FractalTypeCategory Juli = FractalTypeCategory.JulibrotSpace;
        private const FractalTypeCategory Ray = FractalTypeCategory.Raymarched3D;
        private const FractalTypeCategory Mob = FractalTypeCategory.MobiusCircles;
        private const FractalTypeCategory Chaos = FractalTypeCategory.ChaosMaps;
        private const FractalTypeCategory Grav = FractalTypeCategory.PhysicsGravity;
        private const FractalTypeCategory Basin = FractalTypeCategory.PhysicsBasins;
        private const FractalTypeCategory Wave = FractalTypeCategory.PhysicsWaves;
        private const FractalTypeCategory Gen = FractalTypeCategory.Generative;
        private const FractalTypeCategory Plane = FractalTypeCategory.MathPlane;
        private const FractalTypeCategory User = FractalTypeCategory.UserCode;
        private const FractalTypeCategory Cg = FractalTypeCategory.CalcGen;

        /// <summary>Every built-in type, in the historical toolbar order.</summary>
        public static IReadOnlyList<FractalTypeInfo> All { get; } = new[]
        {
            E(FractalType.Mandelbrot,       "Mandelbrot", Esc, "The classic z² + c set, with deep zoom.", "z^2+c deep zoom minibrot"),
            E(FractalType.Julia,            "Julia", Esc, "z² + c with c fixed; each pixel is the starting z.", "julia set"),
            E(FractalType.BurningShip,      "Burning Ship", Esc, "Takes |Re z| and |Im z| before squaring.", "abs ship"),
            E(FractalType.Tricorn,          "Tricorn", Esc, "Anti-holomorphic conj(z)² + c.", "mandelbar conjugate"),
            E(FractalType.Multibrot,        "Multibrot", Esc, "z^d + c for a chosen exponent d.", "power exponent"),
            E(FractalType.Phoenix,          "Phoenix", Esc, "Escape-time map that also uses the previous iterate.", "previous iterate"),
            E(FractalType.Newton,           "Newton", Root, "Newton's method on a polynomial, coloured by root basin.", "roots basins convergence"),
            E(FractalType.Nova,             "Nova", Root, "Relaxed Newton iteration with c added each step.", "relaxed newton"),
            E(FractalType.BuddhaBrot,       "Buddhabrot", Orbit, "Density of the orbits of escaping points.", "orbit histogram"),
            E(FractalType.Nebulabrot,       "Nebulabrot", Orbit, "Buddhabrot with three iteration limits as colour channels.", "rgb orbit histogram"),
            E(FractalType.AntiBuddhabrot,   "Anti-Buddhabrot", Orbit, "Density of the orbits of points that never escape.", "interior orbit histogram"),
            E(FractalType.AntiNebulabrot,   "Anti-Nebulabrot", Orbit, "Anti-Buddhabrot with three iteration limits as colour channels.", "interior rgb"),
            E(FractalType.DualBuddhabrot,   "Dual Buddhabrot", Orbit, "Buddhabrot of the dual-orbit construction.", "dual orbit histogram"),
            E(FractalType.IFS,              "IFS", Gen, "Iterated function system drawn by the chaos game.", "chaos game affine barnsley"),
            E(FractalType.LSystem,          "L-System", Gen, "Lindenmayer string rewriting drawn as turtle graphics.", "lindenmayer turtle plant"),
            E(FractalType.StrangeAttractor, "Strange Attractor", Chaos, "Density of a chaotic 2D map's attractor.", "attractor clifford de jong"),
            E(FractalType.UserEquation,     "User Equation", User, "Your own escape-time equation in the DSL.", "dsl custom equation calcgen"),
            E(FractalType.Mandelbulb,       "Mandelbulb (3D)", Ray, "3D power-n bulb, distance-estimated and raymarched.", "bulb 3d"),
            E(FractalType.Mandelbox,        "Mandelbox (3D)", Ray, "Box-fold and sphere-fold 3D fractal, raymarched.", "box fold 3d"),
            E(FractalType.AmazingOctahedron, "Amazing Octahedron (3D)", Ray, "Sphere inversion, then a box fold, drawn as a running distance to a shell; a Mandelbox variant.", "amazing box fold inversion octahedron mandelbox pupukuusikko 3d"),   // #2229
            E(FractalType.Kifs,             "KIFS (3D)", Ray, "Kaleidoscopic IFS folds, raymarched.", "kaleidoscopic fold sierpinski menger 3d"),
            E(FractalType.Sandbox,          "Sandbox", User, "DSL sandbox for 2D experiments.", "dsl custom"),
            E(FractalType.UserBulb,         "User Bulb (3D)", User, "Your own 3D bulb formula in the DSL.", "dsl custom 3d bulb"),
            E(FractalType.TearDrop,         "Tear Drop", Esc, "Escape-time map z³ / c³ · (−i) + c, with deep zoom.", "teardrop rational deep zoom"),
            E(FractalType.GeneratedMandelbrotZ2, "Mandelbrot Z² (Generated)", Cg, "CalcGen-generated z² + c.", "generated calcgen z2"),
            E(FractalType.GeneratedMandelbrotZ3, "Mandelbrot Z³ (Generated)", Cg, "CalcGen-generated z³ + c.", "generated calcgen z3 cubic"),
            E(FractalType.GeneratedMandelbrotZ4, "Mandelbrot Z⁴ (Generated)", Cg, "CalcGen-generated z⁴ + c.", "generated calcgen z4 quartic"),
            E(FractalType.GeneratedMandelbrotZ5, "Mandelbrot Z⁵ (Generated)", Cg, "CalcGen-generated z⁵ + c.", "generated calcgen z5 quintic"),
            E(FractalType.GeneratedTricorn,      "Tricorn (Generated)", Cg, "CalcGen-generated Tricorn.", "generated calcgen mandelbar"),
            E(FractalType.GeneratedBurningShip,  "Burning Ship (Generated)", Cg, "CalcGen-generated Burning Ship.", "generated calcgen"),
            E(FractalType.Magnet1,               "Magnet 1", Esc, "Rational map ((z² + c − 1) / (2z + c − 2))².", "magnet rational"),
            E(FractalType.Magnet2,               "Magnet 2", Esc, "Cubic rational magnet map, squared.", "magnet rational"),
            E(FractalType.Glynn,                 "Glynn", Esc, "Julia set of z^1.5 + c.", "fractional power julia"),
            E(FractalType.Logistic,              "Logistic Bifurcation", Chaos, "Bifurcation diagram of the logistic map.", "logistic bifurcation feigenbaum"),
            E(FractalType.Lyapunov,              "Lyapunov", Chaos, "Lyapunov exponent of a logistic map forced by an A/B sequence.", "lyapunov exponent"),
            E(FractalType.TranscendentalJulia,   "Transcendental Julia", Esc, "Julia sets of exp / sin / cos maps.", "exp sin cos transcendental"),
            E(FractalType.Halley,                "Halley", Root, "Halley's root-finding method, coloured by basin.", "roots basins"),
            E(FractalType.Secant,                "Secant", Root, "Secant root-finding method, coloured by basin.", "roots basins"),
            E(FractalType.Spider,                "Spider", Esc, "Two-state recurrence where c changes every iteration.", "spider"),
            E(FractalType.QuaternionJulia,       "Quaternion Julia (3D)", Ray, "3D slice of a quaternion Julia set, raymarched.", "quaternion 4d 3d"),
            E(FractalType.QuaternionMandelbrot,  "Quaternion Mandelbrot (3D)", Ray, "3D slice of the quaternion Mandelbrot set, raymarched.", "quaternion 4d 3d"),
            E(FractalType.Plasma,                "Plasma (Diamond-Square)", Gen, "Fractal-like noise by diamond-square midpoint displacement.", "noise clouds midpoint"),
            E(FractalType.AcidWarp,              "Acid Fog (Palette Cycling)", Gen, "Procedural patterns animated by palette cycling.", "acid warp palette cycling vj"),
            E(FractalType.Flame,                 "Flame (Apophysis)", Gen, "Fractal flame IFS with non-linear variations.", "flame ifs variations"),
            E(FractalType.Apollonian,            "Apollonian Gasket", Mob, "Packing of mutually tangent circles.", "circles packing tangent"),
            E(FractalType.Kleinian,              "Kleinian Limit Set (3D)", Mob, "3D sphere-inversion limit set, raymarched.", "inversion sphere limit set 3d"),
            E(FractalType.MirrorSpheres,         "Wada Mirror Spheres (3D)", Ray, "Ray-traced reflections between four touching mirrored balls.", "wada mirror balls reflection 3d"),
            E(FractalType.BicomplexMandelbrot,   "Bicomplex Mandelbrot (3D)", Ray, "3D slice of the bicomplex Mandelbrot set.", "bicomplex tetrabrot 3d"),
            E(FractalType.Coquaternion,          "Coquaternion (3D)", Ray, "3D slice of a coquaternion (split-quaternion) set.", "split quaternion 3d"),
            E(FractalType.Julibrot,              "Julibrot (3D)", Juli, "Volume of the joint (z₀, c) Julibrot space.", "julibrot volume dual orbit 3d"),
            E(FractalType.Dla,                   "DLA (Brownian Tree)", Gen, "Diffusion-limited aggregation grown from random walkers.", "dla aggregation random walk"),
            E(FractalType.RandomTile,            "Random Tiling (Bourke)", Gen, "Fills the plane with randomly placed shapes of shrinking size.", "tiles tiling"),
            E(FractalType.ChaoticBilliard,       "Chaotic Billiard (Scatter)", Chaos, "A ray scattering among circular mirrors; each pixel is a launch.", "billiard scattering"),
            E(FractalType.BilliardRays,          "Billiard Rays (Ray Density)", Chaos, "Density of many rays bouncing in a billiard table.", "billiard rays density"),
            E(FractalType.BlackHoleShadow,       "Black Hole Shadows (Binary)", Grav, "Light bent around two black holes: shadows and sky.", "black hole lensing shadow"),
            E(FractalType.HenonHeilesBasins,     "Henon-Heiles Basins (Wada)", Basin, "Escape basins of the Hénon-Heiles potential.", "henon heiles escape basins wada"),
            E(FractalType.ThreeBodyBasins,       "Three-Body Basins (Copenhagen)", Basin, "Escape basins of the restricted three-body problem.", "three body escape basins"),
            E(FractalType.MagnetisedBlackHole,   "Magnetised Black Hole (Wald)", Grav, "Charged-particle escape basins near a magnetised black hole.", "black hole magnetic charged particle"),
            E(FractalType.SpinningBinaryBasins,  "Spinning Binaries (PN, Levin)", Basin, "Outcome basins of spinning compact binaries.", "spinning binary post newtonian"),
            E(FractalType.MixmasterBasins,       "Mixmaster Universe (Bianchi IX)", Basin, "Outcome basins of the Mixmaster cosmology.", "mixmaster cosmology"),
            E(FractalType.BlackHoleRingOrbits,   "Black Hole + Ring (Weyl)", Grav, "Test-particle orbits around a black hole with a thin ring.", "black hole ring orbits"),
            E(FractalType.UserPotentialBasins,   "User Potential (V(x, y))", Basin, "Escape basins of your own 2D potential.", "custom potential basins"),
            E(FractalType.UserHamiltonianBasins, "User Hamiltonian (H(q, p))", Basin, "Escape basins of your own Hamiltonian.", "custom hamiltonian basins"),
            E(FractalType.UserSystemBasins,      "User System (system text)", Basin, "Basins of your own dynamical system: equations, launch and fates.", "custom system ode physics pendulum basins"),
            E(FractalType.MicrolensingMap,       "Microlensing Map (caustics)", Grav, "Gravitational microlensing magnification and caustics.", "microlensing caustics magnification"),
            E(FractalType.UserSystemVolume,      "User System Volume (3D launch)", Basin, "Basins of your own system over three launch variables, raymarched in 3D.", "custom system ode physics basins 3d volume launch"),
            E(FractalType.CosmicWeb,             "Cosmic Web (Soneira-Peebles)", Grav, "Clustered 3D point set of galaxies.", "galaxies clustering 3d"),
            E(FractalType.SlitCascade,           "Slit Cascade (Double-Slit Diffraction)", Wave, "Diffraction through cascaded slits.", "double slit diffraction interference"),
            E(FractalType.TalbotCarpet,          "Talbot Carpet (Quantum Carpet)", Wave, "Near-field self-imaging pattern behind a grating.", "talbot quantum carpet grating"),
            E(FractalType.MathPlane,             "Math Plane (Cartesian)", Plane, "Interactive Cartesian plane: axes, grid and plotted objects.", "math plane plot graph"),
            E(FractalType.MathPlane3D,           "Math Plane 3D", Plane, "Interactive 3D axes and plotted objects.", "math plane 3d plot"),
            E(FractalType.PrecisionField,        "Precision Field (Fragility)", Esc, "Mandelbrot at two precisions, coloured by how far they disagree.", "precision fragility diagnostic"),
            E(FractalType.JulibrotPair,          "Julibrot Pair", Juli, "Two points of Julibrot space sharing c, coloured by their relation.", "dual orbit pair"),
            E(FractalType.IndrasPearls,          "Indra's Pearls (2D Kleinian)", Mob, "Limit set of a two-generator Möbius group.", "kleinian mobius limit set"),
        };

        private static readonly Dictionary<FractalType, FractalTypeInfo> ByType = BuildIndex();

        private static Dictionary<FractalType, FractalTypeInfo> BuildIndex()
        {
            var d = new Dictionary<FractalType, FractalTypeInfo>();
            foreach (var e in All) d[e.Type] = e;
            return d;
        }

        /// <summary>Catalog entry for a type, or null when it isn't a
        /// user-selectable built-in.</summary>
        public static FractalTypeInfo? Find(FractalType t) => ByType.TryGetValue(t, out var e) ? e : null;

        /// <summary>Display label, falling back to the enum name.</summary>
        public static string LabelOf(FractalType t) => Find(t)?.Label ?? t.ToString();

        /// <summary>True for the Physics · Gravity / Basins / Waves categories.</summary>
        public static bool IsPhysics(FractalTypeCategory c)
            => c is FractalTypeCategory.PhysicsGravity or FractalTypeCategory.PhysicsBasins or FractalTypeCategory.PhysicsWaves;

        /// <summary>Rail / group-header text for a category.</summary>
        public static string CategoryLabel(FractalTypeCategory c) => c switch
        {
            FractalTypeCategory.EscapeTime => "Escape-time",
            FractalTypeCategory.RootFinding => "Root-finding",
            FractalTypeCategory.OrbitDensity => "Orbit density",
            FractalTypeCategory.JulibrotSpace => "Julibrot space",
            FractalTypeCategory.Raymarched3D => "3D raymarched",
            FractalTypeCategory.MobiusCircles => "Möbius & circles",
            FractalTypeCategory.ChaosMaps => "Chaos & maps",
            FractalTypeCategory.PhysicsGravity => "Physics · Gravity",
            FractalTypeCategory.PhysicsBasins => "Physics · Basins",
            FractalTypeCategory.PhysicsWaves => "Physics · Waves",
            FractalTypeCategory.Generative => "Generative",
            FractalTypeCategory.MathPlane => "Math Plane",
            FractalTypeCategory.UserCode => "User code",
            FractalTypeCategory.CalcGen => "CalcGen",
            _ => c.ToString(),
        };

        /// <summary>#2112 board 2: the category's colour (rail dot, group header, detail caption).
        /// Hues only tell categories apart; nothing relies on red vs green.</summary>
        public static string CategoryColor(FractalTypeCategory c) => c switch
        {
            FractalTypeCategory.EscapeTime => "#6FA8FF",
            FractalTypeCategory.RootFinding => "#6FD3C0",
            FractalTypeCategory.OrbitDensity => "#C99BFF",
            FractalTypeCategory.JulibrotSpace => "#FFB36B",
            FractalTypeCategory.Raymarched3D => "#C8C864",
            FractalTypeCategory.MobiusCircles => "#7FD0F5",
            FractalTypeCategory.ChaosMaps => "#FF9E9E",
            FractalTypeCategory.PhysicsGravity => "#FFCC00",
            FractalTypeCategory.PhysicsBasins => "#FFCC00",
            FractalTypeCategory.PhysicsWaves => "#9EE0A0",
            FractalTypeCategory.Generative => "#FF9EC4",
            FractalTypeCategory.MathPlane => "#B4B4B4",
            FractalTypeCategory.UserCode => "#9FB0FF",
            FractalTypeCategory.CalcGen => "#B4B4B4",
            _ => "#B4B4B4",
        };

        /// <summary>#2112 board 2: one line after the category header in the type picker.</summary>
        public static string CategoryBlurb(FractalTypeCategory c) => c switch
        {
            FractalTypeCategory.EscapeTime => "classic z → f(z) + c iteration",
            FractalTypeCategory.RootFinding => "Newton-style convergence basins",
            FractalTypeCategory.OrbitDensity => "where orbits spend their time",
            FractalTypeCategory.JulibrotSpace => "slices through the joint c, z0 space",
            FractalTypeCategory.Raymarched3D => "3D sets drawn by distance estimation",
            FractalTypeCategory.MobiusCircles => "circle inversions and Möbius groups",
            FractalTypeCategory.ChaosMaps => "iterated maps and strange attractors",
            FractalTypeCategory.PhysicsGravity => "light and bodies under gravity",
            FractalTypeCategory.PhysicsBasins => "which outcome each start ends in",
            FractalTypeCategory.PhysicsWaves => "interference and diffraction",
            FractalTypeCategory.Generative => "patterns built by rules",
            FractalTypeCategory.MathPlane => "plot equations and fields",
            FractalTypeCategory.UserCode => "your own equations",
            FractalTypeCategory.CalcGen => "generated calculators",
            _ => "",
        };

        /// <summary>Search text for an entry: label, category, enum name,
        /// description and keywords, lower-cased.</summary>
        public static string SearchText(FractalTypeInfo e)
            => (e.Label + " " + CategoryLabel(e.Category) + " " + e.Type + " " + e.Description + " " + e.Keywords
                + (e.IsThreeD ? " 3d" : " 2d") + (e.IsPhysics ? " physics" : "")).ToLowerInvariant();
    }
}
