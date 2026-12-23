// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/MathPlanePresets.cs
//
// #1555 (Math Plane S8) — the built-in "math behind fractals" demos. Each one is
// a scene plus the Math Plane params and a view, and names the idea it shows.
// They are read-only: loading one copies it into the view's params; editing
// afterwards never changes the built-in. Design: MathPlane-DesignPlan.md §1.
//
// Batch parity: ParamArgs() is the --param list (the region-snapshot keys) and
// ViewWorldX / ViewWorldY / Zoom the view, so every demo renders headless as
//   FracturingFog --batch --fractal MathPlane --x X --y Y --zoom Z --param ... --out a.png
// with --y = -(world y), the Math Plane's y-up convention.
//
// #1701 — the "Script:" demos play timed step / with sequences (scripted scenes,
// #1557); their step model follows Manim (bibliography #manim).
//
// The ideas are standard textbook material (complex multiplication, the
// quadratic family's orbits and cobwebs, 2x2 linear maps, the derivative as the
// local linear map); sources FF builds on are in Docs/Resources-Bibliography.md
// (#sanderson-linear-transformations, #cobweb-plot, #wegert-visual-complex-functions).
//
// #1993 — the "Path:" demos draw one launch of a scattering family (trajectory
// statement) with the curves the fractal's physics gives: the Hénon–Heiles energy
// levels V = E and V = 1/6 with the three saddles (Hénon & Heiles 1964), the
// three-body zero-velocity curve 2 Omega = C with the primaries and L1-L5 (Nagler
// 2004, the Copenhagen problem), and the magnetised hole's horizon (Bautista & Vega
// 2021). Same sources as the families (#henon-heiles-1964, #nagler-2004,
// #bautista-vega-2021).
//
// #2268 — the "Cloud:" demos draw many launches of a User System as a density: the standard map
// (Chirikov 1979, #chirikov-1979), the Henon map (Henon 1976, #henon-1976) and a driven Duffing
// oscillator sampled once per drive period (Kovacic & Brennan's book, #kovacic-brennan-duffing-2011).
// The kick, damping and drive values are FF's picks; Henon's a and b are his.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace FracturingFog.Models
{
    /// <summary>One built-in demo. <see cref="ViewWorldX"/>, <see cref="ViewWorldY"/>
    /// are the world (y-up) centre of the view.</summary>
    public sealed record MathPlanePreset(
        string Name,
        string Idea,
        string Scene,
        double ViewWorldX = 0,
        double ViewWorldY = 0,
        double Zoom = 0.4375,   // #1974: the camera's pitch (was 0.5 at 4 / width)
        MathPlaneMapMode MapMode = MathPlaneMapMode.None,
        double M11 = 1, double M12 = 1, double M21 = 0, double M22 = 1,
        double T = 1,
        MathPlaneInterpolation Interpolation = MathPlaneInterpolation.Linear,
        double CRe = -0.5, double CIm = 0.5,
        MathPlaneBackdrop Backdrop = MathPlaneBackdrop.None)
    {
        /// <summary>Copy the demo into <paramref name="p"/>: every Math Plane param is set,
        /// so nothing from the previous scene carries over.</summary>
        public void Apply(FractalParameters p)
        {
            p.MathPlaneScene = Scene;
            p.MathPlaneMapMode = MapMode;
            p.MathPlaneM11 = M11; p.MathPlaneM12 = M12; p.MathPlaneM21 = M21; p.MathPlaneM22 = M22;
            p.MathPlaneT = T;
            p.MathPlaneInterpolation = Interpolation;
            p.MathPlaneCRe = CRe; p.MathPlaneCIm = CIm;
            p.MathPlaneBackdrop = Backdrop;
            p.MathPlaneScriptTime = 0;   // #1695 — a loaded scene starts its script at the beginning
        }

        /// <summary>#1637 — the reverse of <see cref="Apply"/>: a scene holding every Math Plane
        /// param of <paramref name="p"/> and the view (world y-up centre), for My scenes.</summary>
        public static MathPlanePreset Capture(string name, FractalParameters p,
                                              double viewWorldX, double viewWorldY, double zoom, string idea = "")
            => new(name, idea, p.MathPlaneScene ?? "", viewWorldX, viewWorldY, zoom,
                   p.MathPlaneMapMode, p.MathPlaneM11, p.MathPlaneM12, p.MathPlaneM21, p.MathPlaneM22,
                   p.MathPlaneT, p.MathPlaneInterpolation, p.MathPlaneCRe, p.MathPlaneCIm, p.MathPlaneBackdrop);

        /// <summary>The <c>--param KEY=VALUE</c> values that reproduce the demo.</summary>
        public IReadOnlyList<string> ParamArgs()
        {
            var inv = CultureInfo.InvariantCulture;
            string N(double v) => v.ToString("R", inv);
            return new[]
            {
                "MathPlaneScene=" + Scene,
                "MathPlaneMapMode=" + ((int)MapMode).ToString(inv),
                "MathPlaneM11=" + N(M11), "MathPlaneM12=" + N(M12), "MathPlaneM21=" + N(M21), "MathPlaneM22=" + N(M22),
                "MathPlaneT=" + N(T),
                "MathPlaneInterpolation=" + ((int)Interpolation).ToString(inv),
                "MathPlaneCRe=" + N(CRe), "MathPlaneCIm=" + N(CIm),
                "MathPlaneBackdrop=" + ((int)Backdrop).ToString(inv),
            };
        }
    }

    public static class MathPlanePresets
    {
        private const string Basis = "vector i 1 0 #E69F00; vector j 0 1 #56B4E9";
        private const double RabbitRe = -0.12256116687665361, RabbitIm = 0.74486176661974423;

        /// <summary>#1993 — the Henon-Heiles potential V(x, y) in the plot language.</summary>
        private const string HenonHeilesV = "0.5*(x^2 + y^2) + x^2*y - y^3/3";

        // #2087 — built-in name -> topic. Kept outside the record so a saved or captured
        // scene still equals the demo it came from. Declared before All (static
        // initialisers run in order, and All fills it).
        private static readonly Dictionary<string, string> s_topicByName = new(StringComparer.Ordinal);

        /// <summary>#2087 — the Start tab's topic header of a built-in demo (one of
        /// <see cref="Topics"/>); empty for anything else (a saved scene).</summary>
        public static string TopicOf(MathPlanePreset demo)
            => s_topicByName.TryGetValue(demo.Name, out var t) && ReferenceEquals(Find(demo.Name), demo) ? t : "";

        private static MathPlanePreset? Find(string name)
        {
            foreach (var d in All) if (d.Name == name) return d;
            return null;
        }

        /// <summary>#2087 — the Start tab's topic headers, in teaching order.</summary>
        public static IReadOnlyList<string> Topics { get; } = new[]
        {
            "Complex numbers", "Orbits and periods", "Cobwebs", "Linear maps", "Animated scripts", "Physics paths", "Point clouds",
        };

        /// <summary>The built-in demos, in teaching order. #2087: grouped by topic
        /// (<see cref="TopicOf"/>, one of <see cref="Topics"/>).</summary>
        public static IReadOnlyList<MathPlanePreset> All { get; } = Grouped(new (string, MathPlanePreset[])[]
        {
            ("Complex numbers", new MathPlanePreset[] {
            new("Multiply by 1 + i",
                "Multiplying by w = 1 + i turns every point by 45 degrees and scales it by |w| = sqrt 2. "
                + "As a matrix it is [[1, -1], [1, 1]]: det = |w|^2 = 2, and no real eigenvectors (every direction turns).",
                "det on; eigen on; lengths on; " + Basis + "; vector z 2 1 #009E73",
                MapMode: MathPlaneMapMode.Matrix, M11: 1, M12: -1, M21: 1, M22: 1,
                Interpolation: MathPlaneInterpolation.Polar),
            new("z^2 doubles angles",
                "Squaring a complex number squares its length and doubles its angle: v at 30 degrees, length 1.2, "
                + "lands at 60 degrees, length 1.44. The grid's lines fold into parabolas.",
                "lengths on; map \"z^2\"; vector v 1.0392304845413265 0.6 #E69F00; curve r polar \"1.2\" #CC79A7 nolabel",
                MapMode: MathPlaneMapMode.Complex),
            new("Phase portrait of z^2 + c",
                "Colour each point z by the angle of f(z) = z^2 + c: every colour meets twice at each zero of f "
                + "(the two square roots of -c), and the contours step where |f| doubles.",
                "phase contours; map \"z^2 + c\"; axes on; grid off"),
            new("Jacobian: f'(z) is the local map",
                "Near z the map z^2 is multiplication by f'(z) = 2z: the small square turns by arg z and scales by 2|z|. "
                + "A holomorphic map is a rotate-and-scale at every point, a different one at each.",
                "map \"z^2\"; probe 1 0.5",
                ViewWorldX: 0.5, ViewWorldY: 0.8, Zoom: 0.7875, MapMode: MathPlaneMapMode.Complex),

            }),
            ("Orbits and periods", new MathPlanePreset[] {
            new("Orbit of c inside M",
                "For c inside the main cardioid the orbit of 0 under z^2 + c spirals into a fixed point: it never "
                + "leaves |z| <= 2, so c is in the Mandelbrot set.",
                "orbit 60",
                ViewWorldX: -0.5, Zoom: 0.525, CRe: -0.2, CIm: 0.3, Backdrop: MathPlaneBackdrop.Mandelbrot),
            new("Orbit of c outside M",
                "For c = 0.5 + 0.5i the orbit leaves the escape circle |z| = 2 after a few steps, so c is not in the "
                + "Mandelbrot set. Drag c to find the boundary.",
                "orbit 60",
                ViewWorldX: -0.5, Zoom: 0.525, CRe: 0.5, CIm: 0.5, Backdrop: MathPlaneBackdrop.Mandelbrot),
            new("Period 2: c = -1",
                "At c = -1 the orbit of 0 goes 0, -1, 0, -1 ...: a 2-cycle. c sits at the centre of the disk left of "
                + "the cardioid, the period-2 bulb.",
                "orbit 40",
                ViewWorldX: -0.5, Zoom: 0.525, CRe: -1, CIm: 0, Backdrop: MathPlaneBackdrop.Mandelbrot),
            new("Period 3: the rabbit",
                "At the centre of the period-3 bulb, c^3 + 2c^2 + c + 1 = 0, the orbit of 0 closes a triangle. The "
                + "backdrop is the Julia set of this c (the Douady rabbit); the triangle visits its three ears' centres.",
                "orbit 40",
                Zoom: 0.4375, CRe: RabbitRe, CIm: RabbitIm, Backdrop: MathPlaneBackdrop.Julia),

            }),
            ("Cobwebs", new MathPlanePreset[] {
            new("Cobweb: fixed point (c = -0.5)",
                "On the real axis, x -> x^2 + c. Each step goes up to the curve and across to y = x. At c = -0.5 the "
                + "staircase closes in on the crossing: an attracting fixed point.",
                "cobweb 0.9 30", Zoom: 0.7, CRe: -0.5, CIm: 0),
            new("Cobweb: period 2 (c = -1)",
                "Past c = -0.75 the fixed point repels and the cobweb settles on a square: a 2-cycle.",
                "cobweb 0.1 40", Zoom: 0.7, CRe: -1, CIm: 0),
            new("Cobweb: period 4 (c = -1.3)",
                "Past c = -1.25 the 2-cycle splits into a 4-cycle: two nested squares. The splits come faster and "
                + "faster (period doubling) along the real axis of the Mandelbrot set.",
                "cobweb 0.1 60", Zoom: 0.7, CRe: -1.3, CIm: 0),
            new("Cobweb: chaos (c = -1.9)",
                "Near c = -2 the orbit never settles: the staircase wanders over the whole interval. This is the "
                + "chaotic end of the cascade.",
                "cobweb 0.1 80", Zoom: 0.7, CRe: -1.9, CIm: 0),

            }),
            ("Linear maps", new MathPlanePreset[] {
            new("Shear",
                "[[1, 1], [0, 1]]: i stays, j leans over. Area is kept (det = 1) and only the x-axis is an eigenvector.",
                "det on; eigen on; " + Basis,
                MapMode: MathPlaneMapMode.Matrix, M11: 1, M12: 1, M21: 0, M22: 1),
            new("Rotation by 90 degrees",
                "[[0, -1], [1, 0]]: a quarter turn, det = 1, and no real eigenvectors. Polar interpolation turns the "
                + "plane instead of squashing it half-way (try Linear to see the difference).",
                "det on; eigen on; " + Basis,
                MapMode: MathPlaneMapMode.Matrix, M11: 0, M12: -1, M21: 1, M22: 0,
                Interpolation: MathPlaneInterpolation.Polar),
            new("Projection",
                "[[1, 0], [0, 0]]: everything drops onto the x-axis. det = 0 (area collapses); the eigenvalues are "
                + "1 (along x) and 0 (along y).",
                "det on; eigen on; " + Basis,
                MapMode: MathPlaneMapMode.Matrix, M11: 1, M12: 0, M21: 0, M22: 0),

            }),
            // Scripts (#1701): timed step / with sequences; Open + play script runs them.
            ("Animated scripts", new MathPlanePreset[] {
            new("Script: multiply by 1 + i",
                "A script: show a vector, then play the map z -> (1 + i) z. Every vector turns by 45 degrees and "
                + "grows by sqrt 2; the unit square's area doubles (det = 2).",
                "det on; lengths on; " + Basis + "; vector z 2 1 #009E73 hidden; "
                + "step 1 caption \"The basis: i and j\"; "
                + "step 1 show z; with caption \"A vector z = 2 + i\"; "
                + "step 3 t 1; with caption \"Multiply by 1 + i: turn 45 degrees, scale by sqrt 2\"; "
                + "step 1.5 wait; step 1 caption \"\"",
                MapMode: MathPlaneMapMode.Matrix, M11: 1, M12: -1, M21: 1, M22: 1, T: 0,
                Interpolation: MathPlaneInterpolation.Polar),
            new("Script: period doubling",
                "A script: the cobweb of x -> x^2 + c builds up, then c slides left along the real axis. The fixed "
                + "point gives way to a 2-cycle, a 4-cycle and then chaos.",
                "cobweb 0.1 1; "
                + "step 1 caption \"x -> x^2 + c at c = -0.5\"; "
                + "step 3 ease none cobweb 40; with caption \"The staircase closes in on a fixed point\"; "
                + "step 2 c -1 0; with caption \"c = -1: a 2-cycle\"; step 1 wait; "
                + "step 2 c -1.3 0; with caption \"c = -1.3: a 4-cycle\"; step 1 wait; "
                + "step 2 c -1.9 0; with caption \"c = -1.9: chaos\"; step 1.5 wait; step 1 caption \"\"",
                Zoom: 0.7, CRe: -0.5, CIm: 0),
            new("Script: c leaves the set",
                "A script: the orbit of 0 for c inside the Mandelbrot set stays bounded; drag c out past the edge "
                + "and the same orbit escapes the circle |z| = 2.",
                "orbit 1; "
                + "step 1 caption \"c inside M\"; "
                + "step 3 ease none orbit 40; with caption \"The orbit of 0 stays bounded\"; "
                + "step 4 c 0.5 0.5; with caption \"Move c out past the edge\"; "
                + "step 2 wait; with caption \"c outside M: the orbit escapes\"; step 1 caption \"\"",
                ViewWorldX: -0.5, Zoom: 0.525, CRe: -0.2, CIm: 0.3, Backdrop: MathPlaneBackdrop.Mandelbrot),
            new("Script: the rabbit orbit",
                "A script: over the Douady rabbit (the Julia set of the period-3 centre c), the orbit of 0 is "
                + "revealed step by step, then the camera moves in on its three-point cycle.",
                "orbit 1; "
                + "step 1 caption \"The Douady rabbit: the Julia set of c\"; "
                + "step 3 ease none orbit 30; with caption \"The orbit of 0 visits its three ears\"; "
                + "step 3 camera -0.12 0.35 2.5; with caption \"Period 3\"; "
                + "step 1 wait; step 2 camera 0 0; with caption \"\"",
                Zoom: 0.4375, CRe: RabbitRe, CIm: RabbitIm, Backdrop: MathPlaneBackdrop.Julia),
            }),
            ("Physics paths", new MathPlanePreset[] {
            new("Path: Henon-Heiles escape",
                "One launch in the Henon-Heiles potential at E = 0.25, traced by the exit-basin fractal's own "
                + "code. The outer curve is V = E, where the particle would stop; the inner triangle V = 1/6 "
                + "runs through the three saddles. Above 1/6 the triangle opens and the path leaves through one "
                + "of the three channels.",
                "curve level implicit \"" + HenonHeilesV + " - 0.25\" #56B4E9 nolabel; "
                + "curve escape implicit \"" + HenonHeilesV + " - 1/6\" #009E73 nolabel; "
                + "point S1 0 1 #F0E442; point S2 -0.8660254037844386 -0.5 #F0E442; point S3 0.8660254037844386 -0.5 #F0E442; "
                + "trajectory path henonheiles 0.2 0.1 tangential E=0.25 #E69F00",
                ViewWorldY: 0.3, Zoom: 0.6),
            new("Path: Copenhagen problem",
                "The restricted three-body problem with equal primaries (mu = 1/2) at Jacobi constant C = 3, in "
                + "the rotating frame. The zero-velocity curve 2 Omega = C bounds where a particle can go; one "
                + "launch stays bound round m2, another escapes. The points are the primaries and L1-L5.",
                "curve zv implicit \"x^2 + y^2 + 1/sqrt((x + 0.5)^2 + y^2) + 1/sqrt((x - 0.5)^2 + y^2) - 3\" #56B4E9 nolabel; "
                + "point m1 -0.5 0 #FFFFFF; point m2 0.5 0 #FFFFFF; "
                + "point L1 0 0 #CC79A7; point L2 1.1984061445549203 0 #CC79A7; point L3 -1.1984061445549203 0 #CC79A7; "
                + "point L4 0 0.8660254037844386 #CC79A7; point L5 0 -0.8660254037844386 #CC79A7; "
                + "trajectory bound threebody 0.9 0.2 retrograde mu=0.5 C=3 tmax=25 #009E73; "
                + "trajectory out threebody 0.2 0.3 prograde mu=0.5 C=3 #E69F00",
                Zoom: 0.8),
            new("Path: charged particle near a black hole",
                "A charged particle near a Schwarzschild black hole in a uniform magnetic field (b = 0.3), drawn "
                + "in the meridional (R, z) plane with the horizon at radius 1. Launched at the same energy and "
                + "angular momentum, one path winds in and is captured, one escapes up the field and one down.",
                "curve horizon implicit \"x^2 + y^2 - 1\" #FFFFFF nolabel; "
                + "trajectory fall magbh 3 1 135 b=0.3 E=1.5 l=1 #D55E00; "
                + "trajectory up magbh 2 1 45 b=0.3 E=1.5 l=1 #56B4E9; "
                + "trajectory down magbh 2 1 135 b=0.3 E=1.5 l=1 #F0E442",
                ViewWorldX: 2, ViewWorldY: 0.5, Zoom: 0.5),
            new("Script: a Henon-Heiles escape",
                "A script: the particle's path is drawn as it moves, bouncing round the well until it finds one "
                + "of the three exits past the saddles.",
                "curve level implicit \"" + HenonHeilesV + " - 0.25\" #56B4E9 nolabel; "
                + "curve escape implicit \"" + HenonHeilesV + " - 1/6\" #009E73 nolabel; "
                + "point S1 0 1 #F0E442; point S2 -0.8660254037844386 -0.5 #F0E442; point S3 0.8660254037844386 -0.5 #F0E442; "
                + "trajectory path henonheiles 0.2 0.1 tangential E=0.25 #E69F00 hidden; "
                + "step 1 caption \"Henon-Heiles at E = 0.25\"; "
                + "step 6 ease none draw path; with caption \"Round the well, then out through a channel\"; "
                + "step 1.5 wait; step 1 caption \"\"",
                ViewWorldY: 0.3, Zoom: 0.6),
            }),
            ("Point clouds", new MathPlanePreset[] {
            new("Cloud: the standard map",
                "A thousand launches of the standard map at kick K = 1.2, three thousand iterations each. A regular "
                + "launch stays on one curve, a ring of a KAM island; the chaotic ones wander through one even sea "
                + "around the islands.",
                "axes off; grid off; cloud sea " + MathPlaneUserSystem.Quote(StandardMapText)
                + " 0 0 6.283185307179586 6.283185307179586 tmax=3000 launches=1000 #56B4E9 nolabel",
                ViewWorldX: Math.PI, ViewWorldY: Math.PI, Zoom: 0.3),
            new("Cloud: the Henon attractor",
                "One launch of the Henon map followed for a million steps. Brighter pixels are visited more "
                + "often: the attractor is a sheaf of curves, and the visits are very uneven along it.",
                "cloud attractor " + MathPlaneUserSystem.Quote(HenonMapText)
                + " 0 0 tmax=1000000 skip=100 #E69F00 nolabel",
                Zoom: 1.1),
            new("Cloud: driven Duffing sections",
                "The double-well Duffing oscillator, pushed by a periodic drive and looked at once per drive "
                + "period. Sixty-four launches settle onto the same folded attractor; brightness is how often "
                + "a pixel is hit.",
                "cloud section " + MathPlaneUserSystem.Quote(DuffingText)
                + " -1 -1 1 1 tmax=12600 launches=64 skip=20 budget=2000000 density=equal #56B4E9 nolabel",
                Zoom: 1.0),
            }),
        });

        // #2268 — the systems of the "Cloud:" demos.
        private const string StandardMapText =
            "// The standard map, K = 1.2\nstate q p\nparam K = 1.2\n"
            + "q -> mod(q + p + K*sin(q), 2*pi)\np -> mod(p + K*sin(q), 2*pi)";
        private const string HenonMapText =
            "// The Henon map\nstate x y\nparam a = 1.4\nparam b = 0.3\nx -> 1 - a*x^2 + y\ny -> b*x";
        private const string DuffingText =
            "// Driven double-well Duffing oscillator\nstate x v\nparam delta = 0.25\nparam gamma = 0.3\nparam w = 1\n"
            + "x' = v\nv' = -delta*v + x - x^3 + gamma*cos(w*t)\nsection every 2*pi/w";

        private static MathPlanePreset[] Grouped((string Topic, MathPlanePreset[] Items)[] groups)
        {
            var all = new List<MathPlanePreset>();
            foreach (var (topic, items) in groups)
                foreach (var p in items) { s_topicByName[p.Name] = topic; all.Add(p); }
            return all.ToArray();
        }
    }
}
