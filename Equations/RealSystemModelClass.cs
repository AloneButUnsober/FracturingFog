// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Equations/RealSystemModelClass.cs
//
// #2258 (Physics Lab P5d) — two read-only facts about a parsed system, for the Lab's badges:
//
//  * the model class: Driven / Conservative / Dissipative (or Unclassified), derived from the text.
//    An equation that reads t is an external drive. Otherwise, with an energy line, the sign of
//    dE/dt = sum_i dE/dx_i * x_i' decides (0 everywhere: conservative; <= 0: dissipative). Without
//    one (or when dE/dt changes sign), the divergence of the vector field, div f = sum_i d(x_i')/dx_i,
//    the rate of change of phase-space volume (Liouville's theorem; see Docs/Resources-Bibliography.md,
//    "Liouville's theorem" under Citations awaiting verification, and Guckenheimer & Holmes for the
//    textbook background): 0 everywhere keeps volume (conservative), <= 0 shrinks it (dissipative).
//    A map uses its Jacobian determinant the same way: |det J| = 1 keeps area / volume, < 1 shrinks it.
//    The checks are numeric, at fixed pseudo-random sample states (params at their declared values;
//    a state variable whose rate is 0, a constant such as the damping of a launch volume, is sampled
//    as a positive value, the usual sign of a physical constant). FF's own criteria; a badge, not a proof.
//
//  * the node budget: distinct operations per compiled group (the equations together, the exit rules
//    together, the attractor rules together, then each single formula), against
//    RealExpression.MaxDistinctNodes (#2160), so a refusal can say which part is too large.

using System;
using System.Collections.Generic;
using System.Linq;

namespace FracturingFog.Models
{
    /// <summary>#2258 — what kind of model a system is.</summary>
    public enum RealSystemModelKind { Unclassified, Conservative, Dissipative, Driven }

    /// <summary>#2258 — the model class and the reason in a few words.</summary>
    public sealed record RealSystemModelClass(RealSystemModelKind Kind, string Reason)
    {
        public const int Samples = 64;
        private const double RelTol = 1e-9;

        public string Label => Kind switch
        {
            RealSystemModelKind.Conservative => "Conservative",
            RealSystemModelKind.Dissipative => "Dissipative",
            RealSystemModelKind.Driven => "Driven",
            _ => "Unclassified",
        };

        public static RealSystemModelClass Of(RealSystem sys)
        {
            ArgumentNullException.ThrowIfNull(sys);
            if (sys.UsesTime) return new(RealSystemModelKind.Driven, "an equation reads t (an external drive)");
            int n = sys.State.Count;
            var rates = sys.Rates.Select(r => r.Compile()).ToArray();
            var samples = SampleStates(sys);

            if (sys.IsMap)
            {
                var jac = new Func<double[], double>[n, n];
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++)
                        jac[i, j] = sys.Rates[i].Derivative(j).Compile();
                var dets = new List<double>();
                var m = new double[n, n];
                foreach (var v in samples)
                {
                    bool ok = true;
                    for (int i = 0; i < n && ok; i++)
                        for (int j = 0; j < n && ok; j++) { m[i, j] = jac[i, j](v); ok = double.IsFinite(m[i, j]); }
                    if (ok && Determinant(m, n) is var d && double.IsFinite(d)) dets.Add(Math.Abs(d));
                }
                if (dets.Count < Samples / 4) return new(RealSystemModelKind.Unclassified, "the map's Jacobian is not finite at the sample states");
                if (dets.All(d => Math.Abs(d - 1) <= 1e-9)) return new(RealSystemModelKind.Conservative, "|det J| = 1: the map keeps area");
                if (dets.All(d => d < 1 - 1e-12)) return new(RealSystemModelKind.Dissipative, "|det J| < 1: the map shrinks area");
                return new(RealSystemModelKind.Unclassified, "|det J| is above 1 at some states");
            }

            if (sys.Energy is { } energy)
            {
                var grad = Enumerable.Range(0, n).Select(i => energy.Derivative(i).Compile()).ToArray();
                bool allZero = true, allNonPositive = true; int finite = 0;
                foreach (var v in samples)
                {
                    double sum = 0, scale = 0; bool ok = true;
                    for (int i = 0; i < n && ok; i++)
                    {
                        double term = grad[i](v) * rates[i](v);
                        ok = double.IsFinite(term);
                        sum += term; scale += Math.Abs(term);
                    }
                    if (!ok) continue;
                    finite++;
                    double tol = RelTol * scale + 1e-300;
                    if (Math.Abs(sum) > tol) allZero = false;
                    if (sum > tol) allNonPositive = false;
                }
                if (finite >= Samples / 4)
                {
                    if (allZero) return new(RealSystemModelKind.Conservative, "dE/dt = 0: the energy is kept");
                    if (allNonPositive) return new(RealSystemModelKind.Dissipative, "dE/dt <= 0: the energy is lost");
                }
            }

            var diag = Enumerable.Range(0, n).Select(i => sys.Rates[i].Derivative(i).Compile()).ToArray();
            bool volZero = true, volNonPositive = true; int count = 0;
            foreach (var v in samples)
            {
                double sum = 0, scale = 0; bool ok = true;
                for (int i = 0; i < n && ok; i++)
                {
                    double term = diag[i](v);
                    ok = double.IsFinite(term);
                    sum += term; scale += Math.Abs(term);
                }
                if (!ok) continue;
                count++;
                double tol = RelTol * scale + 1e-300;
                if (Math.Abs(sum) > tol) volZero = false;
                if (sum > tol) volNonPositive = false;
            }
            if (count < Samples / 4) return new(RealSystemModelKind.Unclassified, "the equations are not finite at the sample states");
            if (volZero) return new(RealSystemModelKind.Conservative, "div f = 0: phase-space volume is kept");
            if (volNonPositive) return new(RealSystemModelKind.Dissipative, "div f <= 0: phase-space volume shrinks");
            return new(RealSystemModelKind.Unclassified, "div f changes sign");
        }

        /// <summary>#2234 — does the motion keep the declared invariant <paramref name="k"/>? True when dI/dt =
        /// sum_i dI/dx_i * x_i' + dI/dt is 0 at the sample states (a map: I after one iteration equals I
        /// before), false when it is not, null when it is not finite at enough of them. A drift of an
        /// invariant the equations do not keep says nothing about the integration.</summary>
        public static bool? Keeps(RealSystem sys, int k)
        {
            ArgumentNullException.ThrowIfNull(sys);
            return Keeps(sys, sys.Invariants[k].Value, sys.Invariants[k].Size, null);
        }

        /// <summary>#2265 — <see cref="Keeps(RealSystem, int)"/> for the energy, with the params at
        /// <paramref name="paramValues"/> (null = as declared): friction or a drive changes it, so its drift says
        /// nothing about the integration. Null also without an energy.</summary>
        public static bool? KeepsEnergy(RealSystem sys, IReadOnlyList<double>? paramValues = null)
        {
            ArgumentNullException.ThrowIfNull(sys);
            return sys.Energy is { } e ? Keeps(sys, e, null, paramValues) : null;
        }

        private static bool? Keeps(RealSystem sys, RealExpression quantity, RealExpression? sizeOf, IReadOnlyList<double>? paramValues)
        {
            int n = sys.State.Count, finite = 0;
            var value = quantity.Compile();
            var size = sizeOf?.Compile() ?? (v => Math.Abs(value(v)));
            var rates = sys.Rates.Select(r => r.Compile()).ToArray();
            var grad = sys.IsMap ? null : Enumerable.Range(0, n + 1).Select(i => quantity.Derivative(i).Compile()).ToArray();
            foreach (var v in SampleStates(sys, paramValues))
            {
                double change, scale;
                if (grad == null)
                {
                    var w = (double[])v.Clone();
                    for (int i = 0; i < n; i++) w[i] = rates[i](v);
                    w[sys.TimeIndex] = v[sys.TimeIndex] + 1;
                    change = value(w) - value(v);
                    scale = Math.Max(size(w), size(v));
                }
                else
                {
                    change = grad[n](v); scale = Math.Abs(change);   // the explicit t (n = TimeIndex)
                    for (int i = 0; i < n; i++)
                    {
                        double term = grad[i](v) * rates[i](v);
                        change += term; scale += Math.Abs(term);
                    }
                }
                if (!double.IsFinite(change) || !double.IsFinite(scale)) continue;
                finite++;
                if (Math.Abs(change) > RelTol * scale + 1e-300) return false;
            }
            return finite >= Samples / 4 ? true : null;
        }

        /// <summary>The sample variable vectors: state in [-2, 2] (a constant state in [0.05, 1.05]),
        /// t in [0, 10], params at their declared values or
        /// <paramref name="paramValues"/>. Fixed seed: the same text, the same answer.</summary>
        public static List<double[]> SampleStates(RealSystem sys, IReadOnlyList<double>? paramValues = null)
        {
            int n = sys.State.Count;
            var constant = new bool[n];
            for (int i = 0; i < n; i++)
                constant[i] = RealExpressionText.IsZero(sys.Rates[i]);
            var rng = new Random(2258);
            var list = new List<double[]>(Samples);
            for (int k = 0; k < Samples; k++)
            {
                var v = new double[sys.Variables.Count];
                for (int i = 0; i < n; i++)
                    v[i] = constant[i] ? 0.05 + rng.NextDouble() : -2 + 4 * rng.NextDouble();
                if (sys.TimeIndex < v.Length && !sys.IsMap) v[sys.TimeIndex] = 10 * rng.NextDouble();
                for (int p = 0; p < sys.Params.Count; p++)
                {
                    int idx = sys.Variables.Count - sys.Params.Count + p;
                    if (idx >= 0 && idx < v.Length) v[idx] = paramValues != null && p < paramValues.Count ? paramValues[p] : sys.Params[p].Value;
                }
                list.Add(v);
            }
            return list;
        }

        private static double Determinant(double[,] src, int n)
        {
            var a = (double[,])src.Clone();
            double det = 1;
            for (int c = 0; c < n; c++)
            {
                int piv = c;
                for (int r = c + 1; r < n; r++) if (Math.Abs(a[r, c]) > Math.Abs(a[piv, c])) piv = r;
                if (a[piv, c] == 0) return 0;
                if (piv != c) { for (int k = 0; k < n; k++) (a[c, k], a[piv, k]) = (a[piv, k], a[c, k]); det = -det; }
                det *= a[c, c];
                for (int r = c + 1; r < n; r++)
                {
                    double f = a[r, c] / a[c, c];
                    for (int k = c; k < n; k++) a[r, k] -= f * a[c, k];
                }
            }
            return det;
        }
    }

    /// <summary>#2258 — one compiled part of a system and its distinct operations.</summary>
    public sealed record RealSystemBudgetPart(string Part, int Nodes)
    {
        public bool Over => Nodes > RealExpression.MaxDistinctNodes;
    }

    /// <summary>#2258 — the node budget of #2160, per compiled group, so a refusal can say what is too large.</summary>
    public sealed record RealSystemBudget(IReadOnlyList<RealSystemBudgetPart> Groups, IReadOnlyList<RealSystemBudgetPart> Equations)
    {
        public int Limit => RealExpression.MaxDistinctNodes;
        public bool Over => Groups.Any(g => g.Over);

        public static RealSystemBudget Of(RealSystem sys)
        {
            ArgumentNullException.ThrowIfNull(sys);
            var groups = new List<RealSystemBudgetPart>
            {
                new("equations", Union(sys.Rates)),
            };
            if (sys.Exits.Count > 0)
                groups.Add(new("exit rules", Union(sys.Exits.SelectMany(e => e.Fate == null ? new[] { e.Condition } : new[] { e.Condition, e.Fate }))));
            if (sys.Attractors.Count > 0)
                groups.Add(new("attractor rules", Union(sys.Attractors.SelectMany(a => new[] { a.DistanceSquared, a.Radius, a.SettleTime }))));
            if (sys.Energy != null) groups.Add(new("energy", sys.Energy.DistinctNodeCount));
            if (sys.Monitors.Count > 0) groups.Add(new("monitors", Union(sys.Monitors.Select(m => m.Value))));   // #2261
            if (sys.Invariants.Count > 0) groups.Add(new("invariants", Union(sys.Invariants.SelectMany(m => new[] { m.Value, m.Size }))));   // #2234
            if (sys.Classify != null) groups.Add(new("classify", sys.Classify.DistinctNodeCount));
            if (sys.SectionEvery != null) groups.Add(new("section every", sys.SectionEvery.DistinctNodeCount));
            if (sys.MaxStep != null) groups.Add(new("max step", sys.MaxStep.DistinctNodeCount));
            var eqs = sys.Rates.Select((r, i) => new RealSystemBudgetPart((sys.IsMap ? sys.State[i] + " ->" : sys.State[i] + "'"), r.DistinctNodeCount)).ToList();
            return new RealSystemBudget(groups, eqs);
        }

        private static int Union(IEnumerable<RealExpression> exprs) => RCompiler.Canonicalise(exprs.Select(e => e.Root)).Count;

        /// <summary>One line per group ("equations 23,410 of 20,000 ← over"), then each equation's own count.</summary>
        public string Describe()
        {
            var lines = Groups.Select(g => $"{g.Part}: {g.Nodes:N0} distinct operations{(g.Over ? $" (over the limit of {Limit:N0})" : "")}").ToList();
            lines.Add("each equation alone: " + string.Join(", ", Equations.Select(e => $"{e.Part} {e.Nodes:N0}")));
            return string.Join(Environment.NewLine, lines);
        }
    }
}
