// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Globalization;

namespace FracturingFog.Models
{
    /// <summary>A morph of two User Equations (Wave 2.9, #2494): the picture at t is an equation of its own, the blend
    /// <c>(1 - t) * (A) + t * (B)</c>. The panel, its export and Copy as command all draw that text.</summary>
    public static class EquationMorph
    {
        public static string Synthesize(string a, string b, double t)
        {
            ArgumentNullException.ThrowIfNull(a);
            ArgumentNullException.ThrowIfNull(b);
            a = a.Trim();
            b = b.Trim();
            if (a.Length == 0) throw new ArgumentException("Equation A is empty.", nameof(a));
            if (b.Length == 0) throw new ArgumentException("Equation B is empty.", nameof(b));
            // The ends are the equations themselves.
            if (!(t > 0.0)) return a;
            if (t >= 1.0) return b;
            string At(double v) => v.ToString("0.#########", CultureInfo.InvariantCulture);   // no exponent
            return $"({At(1.0 - t)}) * ({a}) + ({At(t)}) * ({b})";
        }

        /// <summary>What is wrong with the pair, or null.</summary>
        public static string? Validate(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a)) return "Equation A is empty.";
            if (string.IsNullOrWhiteSpace(b)) return "Equation B is empty.";
            if (!EquationLanguage.TryParse(a.Trim(), out _, out string? error)) return "Equation A: " + error;
            if (!EquationLanguage.TryParse(b.Trim(), out _, out error)) return "Equation B: " + error;
            return EquationLanguage.TryParse(Synthesize(a, b, 0.5), out _, out error) ? null : "The blend: " + error;
        }

        /// <summary>t of frame <paramref name="i"/> of <paramref name="frames"/>; the first is A and the last is B.</summary>
        public static double At(int i, int frames) => frames <= 1 ? 0.0 : (double)i / (frames - 1);

        /// <summary>Makes <paramref name="p"/> draw <paramref name="source"/> as a User Equation. Its other settings stay
        /// (escape radius, Bail if, seed, smoothing, ...); a Newton function would hide the equation, so it goes.</summary>
        public static void Put(FractalParameters p, string source)
        {
            p.UserEquationSource = source;
            p.UserEquationName = null;
            p.UserEquationUseCalcGen = false;
            p.UserEquationPotential = p.UserEquationNewtonRoots = null;
            p.UserCodeOrigin = FracturingFog.Security.UserCodeOrigin.Interactive;
        }
    }
}
