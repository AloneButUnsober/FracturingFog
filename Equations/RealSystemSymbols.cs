// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Equations/RealSystemSymbols.cs
//
// #2256 (Physics Lab P5b) — what the Physics Lab's Symbols panel shows for a parsed system: the
// declared names, the fates in fate order, the equations FF integrates (the potential / hamiltonian
// shorthand and the lets expanded, as RealExpressionText) and, on demand, the Jacobian
// d(rate_i)/d(state_j) by the same symbolic rules as d(f, v). Read-only: nothing here changes what
// renders.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FracturingFog.Models
{
    /// <summary>#2256 — one equation as integrated: <c>x'</c> (or <c>x -></c> for a map) and its
    /// right-hand side.</summary>
    public sealed record RealSystemEquation(string Lhs, string Rhs);

    /// <summary>#2256 — one Jacobian cell: d(rate of <see cref="Row"/>)/d(<see cref="Column"/>).</summary>
    public sealed record RealSystemJacobianCell(int Row, int Column, string Text, bool IsZero, RealExpression Expression);

    public sealed class RealSystemSymbols
    {
        public RealSystem System { get; }

        public RealSystemSymbols(RealSystem system) => System = system ?? throw new ArgumentNullException(nameof(system));

        public string StateLine => string.Join(" ", System.State);

        public string ParamsLine => System.Params.Count == 0 ? "—"
            : string.Join("   ", System.Params.Select(p => $"{p.Name} = {Num(p.Value)}"));

        public string LetsLine => System.LetNames.Count == 0 ? "—" : string.Join(" ", System.LetNames);

        /// <summary>The fates in fate order (exit and attractor rules share the numbering), then the
        /// classify rule, if any.</summary>
        public IReadOnlyList<string> Fates
        {
            get
            {
                var list = new List<(int Ordinal, string Text)>();
                foreach (var a in System.Attractors) list.Add((a.Ordinal, $"{a.Ordinal}: {a.Name} (attractor)"));
                foreach (var x in System.Exits)
                    list.Add((x.Ordinal, x.Fate == null ? $"{x.Ordinal}: exit {x.Ordinal}" : $"{x.Ordinal}: exit (fate = {RealExpressionText.Format(x.Fate)})"));
                var fates = list.OrderBy(f => f.Ordinal).Select(f => f.Text).ToList();
                if (System.Classify != null) fates.Add("classify " + RealExpressionText.Format(System.Classify));
                return fates;
            }
        }

        public string FatesLine => Fates.Count == 0 ? "— (no exit, attractor or classify rule: every launch is undecided)" : string.Join(" · ", Fates);

        /// <summary>The energy, then the declared monitors with their ColorGen names (#2261).</summary>
        public string MonitorsLine
        {
            get
            {
                var parts = new List<string>();
                if (System.Energy != null) parts.Add("energy");
                for (int k = 0; k < System.Monitors.Count; k++) parts.Add($"{System.Monitors[k].Name} (m{k})");
                return parts.Count == 0 ? "—" : string.Join(" · ", parts);
            }
        }

        /// <summary>#2234 — the declared invariants, each with whether the equations keep it.</summary>
        public string InvariantsLine => System.Invariants.Count == 0 ? "—" : string.Join(" · ", System.Invariants.Select((v, k) =>
            v.Name + (RealSystemModelClass.Keeps(System, k) switch { true => " (kept)", false => " (not kept by the equations)", _ => "" })));

        public string KindLine => (System.IsMap ? "discrete map" : "differential equations")
            + (System.Shorthand switch
            {
                RealSystemShorthand.Potential => ", from a potential",
                RealSystemShorthand.Hamiltonian => ", from a Hamiltonian",
                _ => "",
            })
            + (System.UsesTime ? ", reads t" : "")
            + (System.SectionEvery != null ? ", sampled once per section period" : "");

        /// <summary>The equations FF integrates (or iterates), shorthand and lets expanded.</summary>
        public IReadOnlyList<RealSystemEquation> Equations => System.State
            .Select((s, i) => new RealSystemEquation(System.IsMap ? s + " ->" : s + "'", RealExpressionText.Format(System.Rates[i])))
            .ToList();

        /// <summary>The energy (monitor) expression, expanded, or null.</summary>
        public string? EnergyText => System.Energy == null ? null : RealExpressionText.Format(System.Energy);

        /// <summary>The Jacobian of the rates by the state variables, row by row (rows = equations,
        /// columns = state variables). Up to <paramref name="max"/> × <paramref name="max"/>.</summary>
        public IReadOnlyList<RealSystemJacobianCell> Jacobian(int max = 16)
        {
            int n = Math.Min(System.State.Count, max);
            var cells = new List<RealSystemJacobianCell>(n * n);
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    var d = System.Rates[i].Derivative(j);
                    cells.Add(new RealSystemJacobianCell(i, j, RealExpressionText.Format(d), RealExpressionText.IsZero(d), d));
                }
            return cells;
        }

        /// <summary>Distinct operations in the rates after shared parts merge (what the node budget
        /// of #2160 counts for the equations).</summary>
        public int RateNodes => System.Rates.Sum(r => r.DistinctNodeCount);

        private static string Num(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
    }
}
