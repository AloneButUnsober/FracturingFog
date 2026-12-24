// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ExtrapolationIntegrator.cs (#2235, Dynamical Systems Platform O2)
//
// The second method of the convergence check (Engine/Imaging/ConvergenceCheck.cs): the Gragg-Bulirsch-Stoer
// extrapolation method, which shares neither its formula nor its error estimate with the Dormand-Prince pair, so
// two traces that agree do not agree because they make the same mistake.
//
// One step of size H: the modified midpoint rule crosses it three times, with 2, 4 and 6 substeps. For an even
// number of substeps the error of that rule is a series in even powers of the substep (Gragg 1965, J. SIAM Numer. Anal.
// B 2, 384-403), so extrapolating the results to substep 0, as a polynomial in its square by the Aitken-Neville
// scheme, gains two orders each time: order 6 from all three, order 4 from the last two, and their difference is the
// error estimate (Bulirsch & Stoer 1966, Numer. Math. 8, 1-13, who extrapolated with rational functions). The step
// controller is the one of ScatteringIntegrator with this estimate's order: factor 0.9 err^(-1/5), clamped.
//
// More rows would be cheaper per unit of accuracy, but their steps are some ten times longer than the pair's, and the
// exits are tested once per step: such a run misses an exit that is only passed through, and then the two methods
// disagree for a reason that has nothing to do with accuracy. With three rows the steps are of the pair's size. The
// textbook account is Hairer, Nørsett & Wanner 1993, section II.9. What was read and what was not:
// Docs/Resources-Bibliography.md.

using System;
using System.Runtime.CompilerServices;

namespace FracturingFog.Scattering;

/// <summary>#2235 — see the file header.</summary>
internal static class ExtrapolationIntegrator
{
    private const int Rows = 3;
    private const double Safety = 0.9, MinFactor = 0.2, MaxFactor = 5.0;

    [SkipLocalsInit]
    internal static ScatterOutcome Trace<TSystem, THook>(ref TSystem sys, ref THook hook, Span<double> state, in ScatterSettings s, int width, int controlled)
        where TSystem : struct, IScatteringSystem
        where THook : struct, IStepHook
    {
        int n = state.Length;
        Span<double> buf = stackalloc double[width * (Rows + 5)];
        Span<double> rows = buf[..(width * Rows)], k0 = buf.Slice(Rows * width, n), k1 = buf.Slice((Rows + 1) * width, n),
                     f = buf.Slice((Rows + 2) * width, n), a = buf.Slice((Rows + 3) * width, n), b = buf.Slice((Rows + 4) * width, n);
        double rtol = s.RelTol > 0 ? s.RelTol : 1e-9, atol = s.AbsTol > 0 ? s.AbsTol : 1e-12;
        int maxSteps = Math.Max(1, s.MaxSteps), steps = 0, attempts = 0, attemptCap = (int)Math.Min(int.MaxValue, 8L * maxSteps);
        double h = Math.Min(s.InitialStep > 0 ? s.InitialStep : 0.1, sys.MaxStep(state)), lambda = 0.0;

        sys.Derivative(state, k0);
        while (steps < maxSteps && attempts < attemptCap)
        {
            attempts++;
            double hMax = sys.MaxStep(state);
            if (h > hMax) h = hMax;
            if (!(h > 0) || !double.IsFinite(h)) break;

            for (int j = 0; j < Rows; j++)
            {
                int m = 2 * (j + 1);
                double sub = h / m;
                Span<double> z0 = a, z1 = b;
                state.CopyTo(z0);
                for (int i = 0; i < n; i++) z1[i] = state[i] + sub * k0[i];
                for (int q = 1; q < m; q++)
                {
                    sys.Derivative(z1, f);
                    for (int i = 0; i < n; i++) z0[i] += 2.0 * sub * f[i];
                    var t = z0; z0 = z1; z1 = t;
                }
                // Gragg's smoothing step, (z(m-1) + z(m) + h/m f(z(m))) / 2. Here it is what looks at the end of the step:
                // the substeps before it stop short of it, and an orbit that meets a steep wall only there would go through.
                sys.Derivative(z1, f);
                var row = rows.Slice(j * width, n);
                for (int i = 0; i < n; i++) row[i] = 0.5 * (z0[i] + z1[i] + sub * f[i]);
                // Row l becomes the value extrapolated from the rows l to j.
                for (int l = j - 1; l >= 0; l--)
                {
                    double r = (double)(j + 1) / (l + 1), c = 1.0 / (r * r - 1.0);
                    Span<double> low = rows.Slice(l * width, n), up = rows.Slice((l + 1) * width, n);
                    for (int i = 0; i < n; i++) low[i] = up[i] + (up[i] - low[i]) * c;
                }
            }

            Span<double> yNew = rows[..n], other = rows.Slice(width, n);
            double err = 0.0;
            bool finite = true;
            for (int i = 0; i < n; i++)
            {
                double r = i < controlled ? Math.Abs(yNew[i] - other[i]) / (atol + rtol * Math.Max(Math.Abs(state[i]), Math.Abs(yNew[i]))) : 0.0;
                if (!double.IsFinite(r) || !double.IsFinite(yNew[i])) { finite = false; break; }
                if (r > err) err = r;
            }
            if (finite && err <= 1.0)
            {
                lambda += h;
                steps++;
                sys.Derivative(yNew, k1);
                hook.Accepted(state, k0, yNew, k1, h);
                yNew.CopyTo(state);
                k1.CopyTo(k0);
                sys.Observe(state, h);
                var fate = sys.Classify(state, out int body);
                if (fate != ScatterFate.Running)
                    return new ScatterOutcome { Fate = fate, Body = fate == ScatterFate.Captured ? body : -1, Steps = steps, Lambda = lambda };
                h *= err == 0.0 ? MaxFactor : Math.Clamp(Safety * Math.Pow(err, -1.0 / (2 * Rows - 1)), MinFactor, MaxFactor);
            }
            else
            {
                h *= finite ? Math.Clamp(Safety * Math.Pow(err, -1.0 / (2 * Rows - 1)), MinFactor, 1.0) : MinFactor;
                if (h < 1e-14 * Math.Max(1.0, lambda)) break;   // step collapsed
            }
        }
        return new ScatterOutcome { Fate = ScatterFate.Undecided, Body = -1, Steps = steps, Lambda = lambda };
    }
}
