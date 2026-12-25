// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1980 — where the chaos early-out may run on a typed equation. The idea (pauldelbrot, fractalforums.org
// topic 5693; Docs/Resources-Bibliography.md) holds where infinity does not attract: a pixel that has not
// converged is stopped once its orbit's multiplier passes 10^200. In an escape-time picture it is wrong.
// There, exterior pixels near the boundary also have huge derivatives just before they escape, and would be
// painted in set. So a typed equation is asked first, numerically:
//   • it needs a bailout condition. Without one the escape radius alone stops a pixel: an escape-time map;
//   • far out, |f(z)| < |z| in every direction: orbits come back from infinity. z^2 + c, sin(z) and the
//     Magnet maps fail this; a Newton or Nova step passes;
//   • far out, the condition does not hold: it is a test for convergence, not one for escape;
//   • the step reads neither `prev` nor the iteration number, and the condition not the latter: the
//     multiplier of a map of z alone is what is multiplied up.

using System;
using System.Numerics;

namespace FracturingFog.Models
{
    public static class ChaosEarlyOutRule
    {
        /// <summary>Why the chaos early-out does not apply to z ← <paramref name="step"/> stopped by
        /// <paramref name="condition"/>, or null when it does. <paramref name="cs"/>: c at points of the
        /// frame (one is enough where only the equation is in question).</summary>
        public static string? Refusal(SandboxExpression step, SandboxExpression? condition, ReadOnlySpan<Complex> cs)
        {
            if (condition == null) return "needs a 'Bail if' condition that tests for convergence, e.g. abs(z - prev) < 0.0001";
            if (step.ReadsPrev) return "the equation reads prev";
            if (step.ReadsIteration || condition.ReadsIteration) return "the equation or 'Bail if' reads the iteration number";
            var env = step.NewEnv();
            var condEnv = condition.NewEnv();
            foreach (var c in cs)
                foreach (double far in (ReadOnlySpan<double>)[1e3, 1e6])
                    for (int k = 0; k < 16; k++)
                    {
                        // Off the axes and the diagonals, where a term may vanish.
                        var z = Complex.FromPolarCoordinates(far * Math.Max(1, c.Magnitude), (k + 0.37) * Math.PI / 8);
                        try
                        {
                            var f = step.EvalStep(z, c, 1, env);
                            if (!(f.Magnitude < z.Magnitude)) return "orbits can escape to infinity (escape-time map)";
                            var hit = condition.EvalStep(f, c, 1, condEnv, z);
                            if (hit.Real != 0 || hit.Imaginary != 0) return "'Bail if' holds far from 0: it tests for escape, not convergence";
                        }
                        catch (Exception) { return "the equation has no value far from 0"; }
                    }
            return null;
        }

        /// <summary>|det ∂f/∂z| at <paramref name="z"/>: |f′|² from the exact derivative of a holomorphic step
        /// (<paramref name="denv"/> from <see cref="SandboxExpression.NewDualEnv"/>), else by differences. NaN
        /// where there is none.</summary>
        public static double Expansion(SandboxExpression step, Complex z, Complex c, int n, CxDual[]? denv, SbxVal[] env)
        {
            try
            {
                if (denv != null)
                {
                    var d = step.EvalStepDz(z, c, n, denv).dfdz;
                    return d.Real * d.Real + d.Imaginary * d.Imaginary;
                }
                double h = 1e-7 * (z.Magnitude + 1e-3);
                var f = step.EvalStep(z, c, n, env);
                var x = (step.EvalStep(z + h, c, n, env) - f) / h;
                var y = (step.EvalStep(z + new Complex(0, h), c, n, env) - f) / h;
                return Math.Abs(x.Real * y.Imaginary - x.Imaginary * y.Real);
            }
            catch (Exception) { return double.NaN; }
        }
    }
}
