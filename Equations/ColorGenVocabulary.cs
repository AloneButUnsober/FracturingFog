// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;

namespace FracturingFog.Models
{
    /// <summary>#2498 — the words of the ColorGen language with a line about each, for the code box and the editor's Language
    /// tab. The language itself is in ColorGen/Parser; a test keeps these lists the same as its tables.</summary>
    public static class ColorGenVocabulary
    {
        public sealed record Input(string Name, string Doc);

        public sealed record InputGroup(string Title, IReadOnlyList<Input> Inputs);

        public static readonly HashSet<string> Keywords = new(StringComparer.Ordinal) { "let", "return", "true", "false" };

        public static readonly IReadOnlyList<Input> Constants =
        [
            new("pi", "3.14159…"), new("tau", "2 pi, one turn."), new("e", "2.71828…"), new("phi", "The golden ratio, 1.618…"),
        ];

        /// <summary>The channels of a colour, after a dot.</summary>
        public static readonly IReadOnlyList<Input> Channels = [new("r", "Red, 0 to 1."), new("g", "Green, 0 to 1."), new("b", "Blue, 0 to 1.")];

        public static readonly IReadOnlyList<InputGroup> Inputs =
        [
            new("Every pixel",
            [
                new("smooth", "Smooth iteration count at escape."),
                new("dist", "Distance to the set from outside, in the units of pxScale; 0 inside."),
                new("iter", "Iterations until escape; maxIter inside the set."),
                new("maxIter", "The iteration limit of the picture."),
                new("t", "smooth / maxIter, 0 to 1."),
                new("nx", "Surface normal, x part, -1 to 1."),
                new("ny", "Surface normal, y part, -1 to 1."),
                new("zr", "Last z, real part."),
                new("zi", "Last z, imaginary part."),
                new("dzr", "Last dz/dc, real part."),
                new("dzi", "Last dz/dc, imaginary part."),
                new("arg", "Angle of the last z, in radians."),
                new("mag", "Size of the last z."),
                new("isInSet", "1 inside the set, else 0."),
                new("pxScale", "Width of a pixel in the plane."),
                new("warp", "How far Warp has turned, 0 to 1; 0 when it is off (CPU only)."),
            ]),
            new("Orbit (CPU only)",
            [
                new("trap", "Smallest distance of the orbit to the shape picked under Trap shape."),
                new("trapMin", "Smallest distance of the orbit to 0."),
                new("trapCross", "Smallest distance of the orbit to an axis."),
                new("trapRing", "Smallest distance of the orbit to a circle of radius 0.3 at -1."),
                new("trapHyperbola", "Smallest distance of the orbit to |re * im| = 1."),
                new("trapHexagon", "Smallest distance of the orbit to a hexagon."),
                new("stripeAvg", "Stripe average of the orbit, 0 to 1."),
                new("tiaAvg", "Triangle-inequality average of the orbit."),
                new("curvature", "Mean turn of the orbit per step, 0 to pi."),
                new("lyapunov", "Mean log |2z|: how fast neighbours part."),
                new("gaussian", "Mean distance to the nearest Gaussian integer, 0 to 0.71."),
                new("expSmooth", "Mean of exp(-|z|)."),
            ]),
            new("Chaotic Billiard, Wada Mirror Spheres (CPU only)",
            [
                new("gateId", "The gate the ball left through, from 0; -1 when trapped."),
                new("gateCount", "How many gates there are."),
                new("bounceCount", "Bounces until it left."),
                new("maxBounces", "The bounce limit."),
                new("pathLength", "Length of the path, about 0 to 1."),
            ]),
            new("Julibrot Pair, Slit Cascade, Talbot Carpet (CPU only)",
            [
                new("waveIntensity", "Intensity as a part of the largest possible, 0 to 1."),
                new("waveLevel", "What the Intensity view shows, 0 to 1."),
                new("wavePhase", "Phase of the wave in turns, 0 to 1."),
                new("waveDeltaG", "Pair: phase between the two paths, in radians."),
                new("waveDeltaTheta", "Pair: difference of the external angles, -1/2 to 1/2 turn."),
                new("waveWhichPath", "Pair: the which-path setting."),
                new("waveAngularMomentum", "Pair: the angular momentum setting."),
                new("wavePaths", "Pair: the number of paths."),
                new("waveAlpha", "Cascade: Holder exponent of the pixel; 0 off the set."),
                new("waveFAlpha", "Cascade: f(alpha); 0 off the set."),
                new("waveAlphaMin", "Cascade: smallest alpha."),
                new("waveAlphaMax", "Cascade: largest alpha."),
                new("waveOnSet", "Cascade: 1 on the aperture set, else 0."),
                new("waveFirstChild", "Cascade: child chosen at the first level; -1 off the set."),
                new("waveLastChild", "Cascade: child chosen at the deepest level; -1 off the set."),
                new("waveChildren", "Cascade: the number of children."),
                new("waveXi", "Talbot: position across, in grating periods."),
                new("waveZeta", "Talbot: position along, in Talbot distances."),
            ]),
            new("Physics types (CPU only)",
            [
                new("fate", "Which outcome the motion reached, from 0; -1 for none. Billiard Rays: the dominant gate."),
                new("fateCount", "How many outcomes there are."),
                new("time", "Simulated time until the outcome."),
                new("timeNorm", "time on a log scale, 0 to 1."),
                new("steps", "Steps of the integrator."),
                new("classified", "User System: 1 when the classify line gave the fate."),
                new("stateCount", "How many variables the state has."),
                .. Enumerable.Range(0, 8).Select(k => new Input("s" + k, $"Final state, variable {k + 1}.")),
                .. Enumerable.Range(0, 8).Select(k => new Input("m" + k, $"User System: monitor line {k + 1} at the end.")),
                new("energyDrift", "User System: relative change of the energy line."),
                new("ftle", "Growth of a small gap per unit of time."),
                new("fli", "Largest log growth of a small gap."),
                new("megno", "Near 2 on regular motion; grows on chaotic motion."),
                new("ftleMax", "Fastest growth over every direction in the picture."),
                .. Enumerable.Range(1, 8).Select(k => new Input("lyap" + k, $"Lyapunov exponent {k}, largest first.")),
                new("lyapSum", "Sum of all the Lyapunov exponents."),
                new("invariantDrift", "User System: largest change of an invariant line."),
                new("lagForward", "Ground covered after the launch."),
                new("lagBackward", "Ground covered before the launch."),
                new("lagSum", "Ground covered before and after the launch."),
            ]),
            new("Billiard Rays (CPU only)",
            [
                new("rayDensity", "How much ray length crosses the pixel, log scale, 0 to 1."),
                new("rayBounces", "Mean bounces, log scale, 0 to 1."),
                new("rayPath", "Mean path length, 0 to 1."),
                new("rayEntry", "Mean direction the rays came in with, in turns."),
                new("rayExit", "Mean direction the rays left with, in turns."),
                new("rayGateShare", "Part of the ray length that belongs to the dominant gate."),
                new("rayCrossings", "Crossings in the pixel."),
                new("rayCrossValue", "Mean of the value picked under Crossing colour."),
                new("rayDivergences", "Length of the parting legs in the pixel."),
                new("rayDivergeValue", "Mean of the value picked under Divergence colour."),
            ]),
        ];

        /// <summary>Every input and constant with its line.</summary>
        public static readonly IReadOnlyDictionary<string, string> Names =
            Inputs.SelectMany(g => g.Inputs).Concat(Constants).ToDictionary(i => i.Name, i => i.Doc, StringComparer.Ordinal);
    }
}
