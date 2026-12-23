// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// RealExpressionHlsl.cs (#2162, Physics DSL P3 — epic #2159)
//
// Real expressions (RealExpression, #1994) written as HLSL for the GPU ODE template
// (Rendering.D3D/OdeKernelSource, #2049). ColorGen's HLSL emitter (ColorGen/Emitters) is the
// precedent; this one starts from the canonicalised tree of #2160 instead of a parse tree:
//
//   • Shared subexpressions become HLSL locals: a node used more than once (by distinct parents or
//     outputs, after RCanon merges structurally equal subtrees) is computed once into
//     "REAL <prefix>N = ...;" and read by name. A chain nested deeper than MaxInlineDepth is cut
//     into locals as well, so the text grows linearly with the tree and no line nests too deeply.
//   • The arithmetic follows the COMPILED CPU delegate (RNode.Build, R.PowBuild, R.Apply), which is
//     what the CPU route runs: a^n for a constant integer 1 <= |n| <= 4 is a product (x^-2 =
//     1 / (x x)); any other power keeps Math.Pow's sign rule for a negative base (an integer
//     exponent gives a signed result, any other is not a number); round rounds halves to even
//     (Math.Round); mod is a − b floor(a / b); clamp orders its bounds; comparisons give 1 or 0;
//     && / || / ! / ?: treat any non-zero value as true, as the delegate does.
//   • Every function goes through a helper of the prelude (US_sin, US_pow, ...), written in REAL
//     over the template's R_* names: HLSL intrinsics in single precision (fp32), the software
//     double library of #2163 (Rendering.D3D/SoftDoubleSource.cs, FDLIBM ports) in double.
//     asinh / acosh / atanh use the logarithmic forms of NIST DLMF §4.37(iv) (eqs. 4.37.16 and
//     4.37.19; see Docs/Resources-Bibliography.md#dlmf-inverse-hyperbolic). sinh / cosh / tanh are
//     written out from exp so FXC and DXC agree (tanh from exp(−2|x|), which cannot overflow);
//     near 0 these compositions keep an absolute, not a relative, error of about one ulp of 1.
//     Division is R_div (cs_5_0 has no double divide), so the text is the same in both precisions.
//     In double, pow is the FDLIBM port itself, which already has Math.Pow's special cases.
//   • Literals: integers below 2^24 as (REAL)n, exact in both precisions; others through the
//     template's RL() macro at full "R" precision; NaN / ±Infinity / −0 by bits.
//
// The node budget is the CPU's (RealExpression.MaxDistinctNodes): a system the CPU refuses is not
// emitted either.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FracturingFog.Models
{
    public static class RealExpressionHlsl
    {
        /// <summary>A chain nested deeper than this is cut into locals.</summary>
        public const int MaxInlineDepth = 24;

        /// <summary>The helpers the emitted code calls, in either precision: the template's R_*
        /// names are the HLSL intrinsics in float and the software double library (#2163) in
        /// double. Insert once per shader, after the template's REAL / RL / Finite definitions.</summary>
        public static string Prelude { get; } = """
#if DBL
#define US_NAN SD_NAN
#define US_INF SD_INF
#define RLX(d, f) d
#else
#define US_NAN asfloat(0x7FC00000u)
#define US_INF asfloat(0x7F800000u)
#define RLX(d, f) f
#endif
REAL US_sin(REAL a) { return R_sin(a); }
REAL US_cos(REAL a) { return R_cos(a); }
REAL US_tan(REAL a) { return R_tan(a); }
REAL US_sinh(REAL a) { return (R_exp(a) - R_exp(-a)) * (REAL)0.5; }
REAL US_cosh(REAL a) { return (R_exp(a) + R_exp(-a)) * (REAL)0.5; }
REAL US_tanh(REAL a) { REAL e = R_exp((REAL)(-2) * abs(a)); REAL r = R_div((REAL)1 - e, (REAL)1 + e); return a < (REAL)0 ? -r : r; }
REAL US_exp(REAL a) { return R_exp(a); }
REAL US_log(REAL a) { return R_log(a); }
REAL US_sqrt(REAL a) { return R_sqrt(a); }
REAL US_abs(REAL a) { return abs(a); }
REAL US_asin(REAL a) { return R_asin(a); }
REAL US_acos(REAL a) { return R_acos(a); }
REAL US_atan(REAL a) { return R_atan(a); }
// DLMF 4.37.16, by odd symmetry so a large negative argument does not cancel.
REAL US_asinh(REAL a) { REAL x = abs(a); REAL r = R_log(x + R_sqrt(x * x + (REAL)1)); return a < (REAL)0 ? -r : r; }
// DLMF 4.37.19 (a >= 1; not a number below), with (a - 1)(a + 1) so a near 1 keeps its digits.
REAL US_acosh(REAL a) { return R_log(a + R_sqrt((a - (REAL)1) * (a + (REAL)1))); }
// DLMF §4.37(iv), the logarithmic form of arctanh (|a| < 1).
REAL US_atanh(REAL a) { return (REAL)0.5 * R_log(R_div((REAL)1 + a, (REAL)1 - a)); }
REAL US_floor(REAL a) { return R_floor(a); }
REAL US_ceil(REAL a) { return R_ceil(a); }
REAL US_trunc(REAL a) { return R_trunc(a); }
#if DBL
REAL US_sign(REAL a) { return a > (REAL)0 ? (REAL)1 : (a < (REAL)0 ? (REAL)(-1) : (REAL)0); }
#else
REAL US_sign(REAL a) { return (REAL)sign(a); }
#endif
REAL US_fract(REAL a) { return a - R_floor(a); }
// Math.Round: halves to even.
REAL US_round(REAL a)
{
    REAL f = R_floor(a);
    REAL d = a - f;
    if (d > (REAL)0.5) return f + (REAL)1;
    if (d < (REAL)0.5) return f;
    return f * (REAL)0.5 == R_floor(f * (REAL)0.5) ? f : f + (REAL)1;
}
#if DBL
// The FDLIBM port already has Math.Pow's special cases (a negative base, ±0, ±∞; #2163).
REAL US_pow(REAL a, REAL b) { return R_pow(a, b); }
#else
// Math.Pow's sign rule: a negative base with an integer exponent gives a signed result, else not a number.
REAL US_pow(REAL a, REAL b)
{
    if (b == (REAL)0) return (REAL)1;
    REAL m = R_pow(abs(a), b);
    if (!(a < (REAL)0)) return m;
    if (R_floor(b) != b) return US_NAN;
    return R_floor(b * (REAL)0.5) != b * (REAL)0.5 ? -m : m;
}
#endif
REAL US_atan2(REAL y, REAL x) { return R_atan2(y, x); }
REAL US_min(REAL a, REAL b) { return min(a, b); }
REAL US_max(REAL a, REAL b) { return max(a, b); }
REAL US_mod(REAL a, REAL b) { return a - b * R_floor(R_div(a, b)); }
REAL US_clamp(REAL a, REAL b, REAL c) { REAL lo = min(b, c); REAL hi = max(b, c); return a < lo ? lo : (a > hi ? hi : a); }
// A condition is true when it is non-zero and a number (the exit rules' test).
bool US_true(REAL v) { return v != (REAL)0 && (Finite(v) || abs(v) > (REAL)0); }
""";

        /// <summary>The functions the emitter maps (every function of the real language).</summary>
        public static IReadOnlyCollection<string> Functions => s_functions;

        private static readonly HashSet<string> s_functions = new(StringComparer.Ordinal)
        {
            "sin", "cos", "tan", "sinh", "cosh", "tanh", "exp", "log", "sqrt", "sqr", "abs",
            "asin", "acos", "atan", "asinh", "acosh", "atanh", "floor", "ceil", "round", "trunc",
            "sign", "fract", "pow", "atan2", "min", "max", "mod", "clamp",
        };

        /// <summary>HLSL statements that compute <paramref name="outputs"/> (all over the same
        /// variables) and assign output i to <paramref name="targets"/>[i]. <paramref name="variable"/>
        /// gives the HLSL text of variable k, or null where it may not be read (an error).
        /// Locals are named <paramref name="localPrefix"/>0, 1, ... Throws
        /// <see cref="RealExpressionTooLargeException"/> past the node budget and
        /// <see cref="InvalidOperationException"/> for a variable that may not be read here.
        /// #2149 — with <paramref name="reciprocal"/> (the HLSL function that gives 1 / x) a / b is written a * r
        /// with r = 1 / b computed once per denominator, and sin and cos of one argument come from one R_sincos.
        /// The last digit can differ from the CPU's, but a derivative divides by the same few denominators
        /// dozens of times, and each software double function is a page of inlined code.</summary>
        public static string Emit(IReadOnlyList<RealExpression> outputs, IReadOnlyList<string> targets,
            Func<int, string?> variable, string localPrefix, string indent, out int distinctNodes, string? reciprocal = null)
        {
            if (outputs.Count != targets.Count) throw new ArgumentException("One target per output.", nameof(targets));
            var roots = new RNode[outputs.Count];
            for (int i = 0; i < roots.Length; i++) roots[i] = outputs[i].Root;
            var canon = RCompiler.Canonicalise(roots);
            if (canon.Count > RealExpression.MaxDistinctNodes)
                throw new RealExpressionTooLargeException(canon.Count, RealExpression.MaxDistinctNodes);
            distinctNodes = canon.Count;
            var names = outputs.Count > 0 ? outputs[0].Variables : Array.Empty<string>();
            var ctx = new Ctx(canon, roots, variable, names, localPrefix, indent, reciprocal);
            for (int i = 0; i < roots.Length; i++)
            {
                var (text, _, _) = ctx.Of(roots[i]);
                ctx.Out.Append(indent).Append(targets[i]).Append(" = ").Append(text).Append(";\n");
            }
            return ctx.Out.ToString();
        }

        /// <summary>The HLSL text of a constant (see the file header).</summary>
        public static string Literal(double v)
        {
            if (double.IsNaN(v)) return "US_NAN";
            if (double.IsPositiveInfinity(v)) return "US_INF";
            if (double.IsNegativeInfinity(v)) return "(-US_INF)";
            if (v == 0) return double.IsNegative(v) ? "(-(REAL)0)" : "(REAL)0";
            double a = Math.Abs(v);
            string body;
            if (a == Math.Floor(a) && a < 16777216.0)
                body = "(REAL)" + a.ToString("0", CultureInfo.InvariantCulture);
            else
            {
                string s = a.ToString("R", CultureInfo.InvariantCulture).Replace("E", "e");
                if (!s.Contains('.') && !s.Contains('e')) s += ".0";
                // Past the float range the single build reads its own value (the double one keeps every digit).
                if (a > 3.0e38) body = "RLX(" + s + "L, US_INF)";
                else if (a < 1.0e-37) body = "RLX(" + s + "L, (REAL)0)";
                else body = "RL(" + s + ")";
            }
            return v < 0 ? "(-" + body + ")" : body;
        }

        private sealed class Ctx
        {
            private readonly RCanon _canon;
            private readonly int[] _uses;
            private readonly (string Text, int Depth, bool Simple)?[] _done;
            private readonly Func<int, string?> _variable;
            private readonly IReadOnlyList<string> _names;
            private readonly string _prefix, _indent;
            private readonly Dictionary<int, string>? _reciprocals;   // #2149: node id -> the local holding 1 / node
            private readonly string? _reciprocal;
            private readonly Dictionary<(string Name, int Arg), int>? _sinCos;   // #2149: the sin and cos nodes by argument
            private int _locals;
            public readonly StringBuilder Out = new();

            public Ctx(RCanon canon, RNode[] roots, Func<int, string?> variable, IReadOnlyList<string> names, string prefix, string indent,
                       string? reciprocal)
            {
                _reciprocal = reciprocal;
                if (reciprocal != null)
                {
                    _reciprocals = new Dictionary<int, string>();
                    _sinCos = new Dictionary<(string, int), int>();
                    for (int id = 0; id < canon.Count; id++)
                        if (canon.Rep[id] is RCall { Name: "sin" or "cos" } f) _sinCos[(f.Name, canon.KidIds[id][0])] = id;
                }
                _canon = canon; _variable = variable; _names = names; _prefix = prefix; _indent = indent;
                _uses = new int[canon.Count];
                _done = new (string, int, bool)?[canon.Count];
                for (int id = 0; id < canon.Count; id++)
                    foreach (int k in canon.KidIds[id]) _uses[k]++;
                foreach (var r in roots) _uses[canon.IdOf[r]]++;
            }

            /// <summary>Text, inline nesting depth, and whether the text is a name or a leaf.</summary>
            public (string Text, int Depth, bool Simple) Of(RNode n)
            {
                int id = _canon.IdOf[n];
                if (_done[id] is { } d) return d;
                var rep = _canon.Rep[id];
                (string Text, int Depth, bool Simple) r;
                if (rep is RConst c) r = (Literal(c.Value), 0, true);
                else if (rep is RVar v) r = (Variable(v.Index), 0, true);
                else
                {
                    var (text, depth) = Text(rep);
                    r = (text, depth, false);
                    if (_uses[id] > 1 || depth > MaxInlineDepth) r = (Local(text), 0, true);
                }
                _done[id] = r;
                return r;
            }

            private string Variable(int k)
            {
                string? s = _variable(k);
                if (s == null)
                    throw new InvalidOperationException($"'{(k < _names.Count ? _names[k] : "$" + k)}' cannot be read here.");
                return s;
            }

            private string Local(string text)
            {
                string name = _prefix + _locals++.ToString(CultureInfo.InvariantCulture);
                Out.Append(_indent).Append("REAL ").Append(name).Append(" = ").Append(text).Append(";\n");
                return name;
            }

            /// <summary>#2149 — sin or cos of an argument whose other one is wanted too: both from one call
            /// (null: only this one is).</summary>
            private string? SinCos(RCall f)
            {
                int arg = _canon.KidIds[_canon.IdOf[f]][0];
                if (!_sinCos!.TryGetValue(("sin", arg), out int s) || !_sinCos.TryGetValue(("cos", arg), out int c)) return null;
                string a = Of(f.Args[0]).Text, k = _locals++.ToString(CultureInfo.InvariantCulture);
                string sn = _prefix + "s" + k, cn = _prefix + "c" + k;
                Out.Append(_indent).Append($"REAL {sn}, {cn}; R_sincos({a}, {sn}, {cn});\n");
                _done[s] = (sn, 0, true);
                _done[c] = (cn, 0, true);
                return f.Name == "sin" ? sn : cn;
            }

            /// <summary>#2149 — 1 / node: a literal, or a local computed once. A power's or a product's comes
            /// from its factors' reciprocals.</summary>
            private string Reciprocal(RNode n)
            {
                int id = _canon.IdOf[n];
                if (_reciprocals!.TryGetValue(id, out var have)) return have;
                var rep = _canon.Rep[id];
                string text;
                if (rep is RConst c && c.Value != 0) text = Literal(1.0 / c.Value);
                else if (rep is RBinary { Op: "*" } p) text = Local(Reciprocal(p.A) + " * " + Reciprocal(p.B));
                else if (rep is RBinary { Op: "^", B: RConst { Value: 2 or 3 or 4 } e } q)
                {
                    string r = Reciprocal(q.A);
                    text = Local(string.Join(" * ", System.Linq.Enumerable.Repeat(r, (int)e.Value)));
                }
                else text = Local(_reciprocal + "(" + Of(rep).Text + ")");
                return _reciprocals[id] = text;
            }

            /// <summary>The node as a name or leaf (a local when it is not one already), for a value read twice.</summary>
            private string Atom(RNode n)
            {
                var r = Of(n);
                if (r.Simple) return r.Text;
                string name = Local(r.Text);
                _done[_canon.IdOf[n]] = (name, 0, true);
                return name;
            }

            private (string, int) Text(RNode n)
            {
                switch (n)
                {
                    case RUnary u:
                    {
                        var (a, da, _) = Of(u.A);
                        return u.Op == '-'
                            ? ("(-" + a + ")", da + 1)
                            : ("(" + a + " != (REAL)0 ? (REAL)0 : (REAL)1)", da + 1);
                    }
                    case RBinary b:
                    {
                        if (b.Op == "^") return Pow(b.A, b.B);
                        var (a, da, _) = Of(b.A);
                        if (_reciprocals != null && b.Op == "/")
                            return b.A is RConst { Value: 1 } ? (Reciprocal(b.B), 0) : ("(" + a + " * " + Reciprocal(b.B) + ")", da + 1);
                        var (c, dc, _) = Of(b.B);
                        int d = Math.Max(da, dc) + 1;
                        return b.Op switch
                        {
                            "+" or "-" or "*" => ("(" + a + " " + b.Op + " " + c + ")", d),
                            "/" => ("R_div(" + a + ", " + c + ")", d),
                            "<" or ">" or "<=" or ">=" or "==" or "!=" => ("(" + a + " " + b.Op + " " + c + " ? (REAL)1 : (REAL)0)", d),
                            "&&" or "||" => ("(" + a + " != (REAL)0 " + b.Op + " " + c + " != (REAL)0 ? (REAL)1 : (REAL)0)", d),
                            _ => throw new InvalidOperationException("Unknown operator " + b.Op),
                        };
                    }
                    case RCond q:
                    {
                        var (c, dc, _) = Of(q.C);
                        var (a, da, _) = Of(q.A);
                        var (e, de, _) = Of(q.B);
                        return ("(" + c + " != (REAL)0 ? " + a + " : " + e + ")", Math.Max(dc, Math.Max(da, de)) + 1);
                    }
                    case RCall f:
                    {
                        if (f.Name == "pow") return Pow(f.Args[0], f.Args[1]);
                        if (f.Name == "sqr") { string x = Atom(f.Args[0]); return ("(" + x + " * " + x + ")", 1); }
                        if (_sinCos != null && f.Name is "sin" or "cos" && SinCos(f) is { } sc) return (sc, 0);
                        if (!s_functions.Contains(f.Name)) throw new InvalidOperationException($"Function '{f.Name}' has no GPU form.");
                        var sb = new StringBuilder("US_").Append(f.Name).Append('(');
                        int d = 0;
                        for (int i = 0; i < f.Args.Length; i++)
                        {
                            var (a, da, _) = Of(f.Args[i]);
                            if (i > 0) sb.Append(", ");
                            sb.Append(a);
                            d = Math.Max(d, da);
                        }
                        return (sb.Append(')').ToString(), d + 1);
                    }
                    default:
                        throw new InvalidOperationException("Node " + n.GetType().Name + " has no GPU form.");
                }
            }

            // R.PowBuild: a constant integer exponent 1..4 in size is a product, else Math.Pow.
            private (string, int) Pow(RNode a, RNode b)
            {
                if (b is RConst c && c.Value == Math.Round(c.Value) && Math.Abs(c.Value) <= 4 && c.Value != 0)
                {
                    string x = Atom(a);
                    int n = (int)Math.Abs(c.Value);
                    var sb = new StringBuilder(x);
                    for (int i = 1; i < n; i++) sb.Append(" * ").Append(x);
                    string prod = "(" + sb + ")";
                    return (c.Value < 0 ? "R_div((REAL)1, " + prod + ")" : prod, 1);
                }
                var (ta, da, _) = Of(a);
                var (tb, db, _) = Of(b);
                return ("US_pow(" + ta + ", " + tb + ")", Math.Max(da, db) + 1);
            }
        }
    }
}
