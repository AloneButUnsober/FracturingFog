// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Equations/RealExpressionText.cs
//
// #2256 (Physics Lab P5b) — a RealExpression written back as equation-language text with its
// variable names, for the Physics Lab's "What FF will integrate" (the equations after the
// potential / hamiltonian shorthand and the lets are expanded) and the Jacobian cells. Infix with
// the fewest brackets the precedence needs; numbers in their shortest round-trip form. The text
// parses back to the same values (a test holds it to that). FF's own; nothing here is borrowed.

using System.Globalization;
using System.Linq;
using System.Text;

namespace FracturingFog.Models
{
    public static class RealExpressionText
    {
        /// <summary><paramref name="e"/> as text over its own variable names.</summary>
        public static string Format(RealExpression e) => Format(e.Root, e.Variables);

        /// <summary>True when <paramref name="e"/> is the constant 0 (a Jacobian cell to dim).</summary>
        public static bool IsZero(RealExpression e) => e.Root is RConst c && c.Value == 0;

        internal static string Format(RNode n, System.Collections.Generic.IReadOnlyList<string> names)
        {
            var sb = new StringBuilder();
            Write(sb, n, names, 0);
            return sb.ToString();
        }

        // Precedence: || 1, && 2, comparisons 3, + - 4, * / 5, unary minus / not 6, ^ 7, atoms 8.
        private static int Prec(RNode n) => n switch
        {
            RBinary b => b.Op switch
            {
                "||" => 1,
                "&&" => 2,
                "==" or "!=" or "<" or "<=" or ">" or ">=" => 3,
                "+" or "-" => 4,
                "*" or "/" => 5,
                "^" => 7,
                _ => 3,
            },
            RUnary => 6,
            RCond => 0,
            RConst c when c.Value < 0 => 6,
            _ => 8,
        };

        private static void Write(StringBuilder sb, RNode n, System.Collections.Generic.IReadOnlyList<string> names, int outer)
        {
            bool wrap = Prec(n) < outer;
            if (wrap) sb.Append('(');
            switch (n)
            {
                case RConst c:
                    sb.Append(Number(c.Value));
                    break;
                case RVar v:
                    sb.Append(v.Index >= 0 && v.Index < names.Count ? names[v.Index] : "$" + v.Index);
                    break;
                case RUnary u:
                    sb.Append(u.Op);
                    Write(sb, u.A, names, 6);
                    break;
                case RBinary b:
                {
                    int p = Prec(b);
                    // Left-associative operators: the right side needs brackets at equal precedence
                    // (a - (b - c)); ^ is right-associative, so its left side does ((a^b)^c).
                    bool rightAssoc = b.Op == "^";
                    Write(sb, b.A, names, rightAssoc ? p + 1 : p);
                    sb.Append(b.Op == "^" ? "^" : b.Op is "*" or "/" ? b.Op : " " + b.Op + " ");
                    Write(sb, b.B, names, rightAssoc ? p : p + 1);
                    break;
                }
                case RCond k:
                    Write(sb, k.C, names, 1);
                    sb.Append(" ? ");
                    Write(sb, k.A, names, 1);
                    sb.Append(" : ");
                    Write(sb, k.B, names, 0);
                    break;
                case RCall f:
                    sb.Append(f.Name).Append('(');
                    for (int i = 0; i < f.Args.Length; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        Write(sb, f.Args[i], names, 0);
                    }
                    sb.Append(')');
                    break;
                default:
                    sb.Append(n.ToString());
                    break;
            }
            if (wrap) sb.Append(')');
        }

        private static string Number(double v)
        {
            if (double.IsPositiveInfinity(v)) return "(1/0)";
            if (double.IsNegativeInfinity(v)) return "(-1/0)";
            if (double.IsNaN(v)) return "(0/0)";
            if (v == System.Math.PI) return "pi";
            if (v == -System.Math.PI) return "-pi";
            if (v == System.Math.E) return "e";
            return v.ToString("R", CultureInfo.InvariantCulture).Replace("E", "e");
        }
    }
}
