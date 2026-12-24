// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/LyapunovReport.cs
//
// #2234 — what one launch of a physics family tells about its chaos: every Lyapunov exponent it has, their sum,
// the indicators of #2149, the FTLE of the launch plane, and how far the declared energy and invariants
// drifted. The engine measures it (Scattering/LyapunovReadout.cs); the UI shows it for the launch at the centre
// of the view, and --basin-stats writes it. Sources: Docs/Resources-Bibliography.md (Benettin et al. 1980,
// Shadden et al. 2005).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace FracturingFog.Models
{
    /// <summary>#2234 — one drift: |end − start| relative to the quantity's size.</summary>
    public sealed record LyapunovDrift(string Name, double Drift);

    /// <summary>#2234 — one launch, measured until its outcome.</summary>
    /// <param name="A">The launch's first view coordinate.</param>
    /// <param name="B">The launch's second view coordinate (up is positive).</param>
    /// <param name="Valid">The point is a launch.</param>
    /// <param name="Why">Why there are no figures ("": there are).</param>
    /// <param name="Fate">The outcome, or -1 undecided.</param>
    /// <param name="Time">Time measured over (a map: iterations).</param>
    /// <param name="Steps">Integrator steps.</param>
    /// <param name="IsMap">Exponents are per iteration.</param>
    /// <param name="Exponents">All exponents, in the order they were followed.</param>
    /// <param name="Megno">Mean MEGNO (2 = regular).</param>
    /// <param name="Fli">Fast Lyapunov indicator.</param>
    /// <param name="FtleMax">Largest FTLE over the launch plane.</param>
    /// <param name="Drifts">The declared energy and invariants.</param>
    public sealed record LyapunovReport(double A, double B, bool Valid, string Why, int Fate, double Time, int Steps, bool IsMap,
        IReadOnlyList<double> Exponents, double Megno, double Fli, double FtleMax, IReadOnlyList<LyapunovDrift> Drifts)
    {
        /// <summary>The sum of the exponents: the mean rate at which a small volume grows along the orbit.</summary>
        public double Sum => Exponents.Sum();

        /// <summary>The families measured: a launch per pixel, traced along equations FF can differentiate. A
        /// three-body Newton map and a launch volume have no such orbit.</summary>
        public static bool Has(FractalType t, FractalParameters p) => t switch
        {
            FractalType.HenonHeilesBasins or FractalType.UserSystemBasins => true,
            FractalType.ThreeBodyBasins => p.ThreeBodyView == ThreeBodyView.Fates,
            _ => PhysicsColouringCapabilities.UsesColourBy(t),
        };

        /// <summary>Set by the host: measure the launch at the centre of the view on screen, off the UI thread.</summary>
        public static Func<Task<LyapunovReport?>>? AtViewCentre { get; set; }

        /// <summary>The figures in a few lines, for the form and the batch log.</summary>
        public IReadOnlyList<string> Lines()
        {
            static string N(double v, string f = "0.####") => double.IsNegativeInfinity(v) ? "-inf" : double.IsFinite(v) ? v.ToString(f, CultureInfo.InvariantCulture) is "-0" ? "0" : v.ToString(f, CultureInfo.InvariantCulture) : "n/a";
            static string E(double v) => v == 0 ? "0" : double.IsFinite(v) ? v.ToString("0.0e+0", CultureInfo.InvariantCulture) : "n/a";
            string at = $"Launch at ({N(A, "0.######")}, {N(B, "0.######")})";
            string drift = Drifts.Count == 0 ? "" : "Drift: " + string.Join("  ", Drifts.Select(d => $"{d.Name} {E(d.Drift)}"));
            if (!Valid || Why.Length > 0)
                return new[] { $"{at}: {(Why.Length > 0 ? Why : "not a launch.")}", drift }.Where(l => l.Length > 0).ToArray();
            string per = IsMap ? "per iteration" : "per unit of time";
            double tiny = 1e-6 * Math.Max(1e-3, Exponents.Where(double.IsFinite).Select(Math.Abs).DefaultIfEmpty(0).Max());
            string sign = double.IsNaN(Sum) ? "" : Math.Abs(Sum) <= tiny ? " (volume is kept)" : Sum < 0 ? " (volume shrinks)" : " (volume grows)";
            var lines = new List<string>
            {
                $"{at}: {(Fate < 0 ? "undecided" : "outcome " + Fate)} at {(IsMap ? "iteration" : "t =")} {N(Time)}, {Steps.ToString("N0", CultureInfo.InvariantCulture)} steps",
                $"Lyapunov exponents, {per}: {string.Join("  ", Exponents.Select(e => N(e)))}",
                $"Sum {N(Sum)}{sign}",
                $"Launch plane FTLE {N(FtleMax)}  MEGNO {N(Megno, "0.##")}  FLI {N(Fli, "0.##")}",
            };
            if (drift.Length > 0) lines.Add(drift);
            return lines;
        }
    }
}
