// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2127 — what an equation's text says about how fast it escapes: whether a power has an exponent that changes
// along the orbit or over the frame (no single degree fits it), and the degree in z when it is a polynomial.

using System;
using System.Collections.Generic;

namespace FracturingFog.Models
{
    public static class EquationShape
    {
        [Flags] private enum Dep { None = 0, Orbit = 1, Other = 2 }   // z or prev; c, n or iter

        /// <summary>True when the step raises something that reads z (or prev) to a power that is not constant, as in
        /// <c>cos(3*z + 1)^(2*n) + c</c>. The iterate then grows by a different degree at every step.</summary>
        public static bool HasVaryingPower(SandboxExpression x)
        {
            bool found = false;
            var lets = new Dictionary<int, Dep>();
            Walk(x.Root);
            return found;

            Dep Walk(SbxNode node)
            {
                switch (node)
                {
                    case SbxSlot s:
                        if (s.Slot is SandboxExpression.SlotZ or SandboxExpression.SlotPrev) return Dep.Orbit;
                        if (s.Slot < SandboxExpression.ReservedSlots) return Dep.Other;
                        return lets.TryGetValue(s.Slot, out var d) ? d : Dep.None;
                    case SbxLet l: lets[l.Slot] = Walk(l.Value); return Walk(l.Body);
                    case SbxUnary u: return Walk(u.A);
                    case SbxBinary b: { var p = Walk(b.A); var q = Walk(b.B); if (b.Op == "^") Power(p, q); return p | q; }
                    case SbxTernary t: return Walk(t.Cond) | Walk(t.Then) | Walk(t.Else);
                    case SbxCall f:
                    {
                        var all = Dep.None;
                        var arg = new Dep[f.Args.Length];
                        for (int i = 0; i < arg.Length; i++) all |= arg[i] = Walk(f.Args[i]);
                        if (f.Name == "pow") Power(arg[0], arg[1]);
                        return all;
                    }
                    default: return Dep.None;
                }
            }
            void Power(Dep b, Dep e) => found |= (b & Dep.Orbit) != 0 && e != Dep.None;
        }

        /// <summary>The degree in z of a step that is a polynomial in z, prev, c and their conjugates and parts
        /// (<c>abs</c> and <c>fold</c> count as degree 1), or null when it is anything else. A step that adds a
        /// multiple of prev^k has the larger of the two degrees.</summary>
        public static double? PolynomialDegree(SandboxExpression x)
        {
            var lets = new Dictionary<int, double?>();
            return Deg(x.Root);

            double? Deg(SbxNode node)
            {
                switch (node)
                {
                    case SbxConst: return 0;
                    case SbxSlot s:
                        if (s.Slot is SandboxExpression.SlotZ or SandboxExpression.SlotPrev) return 1;
                        if (s.Slot < SandboxExpression.ReservedSlots) return 0;
                        return lets.TryGetValue(s.Slot, out var d) ? d : null;
                    case SbxLet l: lets[l.Slot] = Deg(l.Value); return Deg(l.Body);
                    case SbxUnary u: return u.Op == '-' ? Deg(u.A) : null;
                    case SbxBinary b:
                    {
                        if (Deg(b.A) is not double p || Deg(b.B) is not double q) return null;
                        return b.Op switch
                        {
                            "+" or "-" => Math.Max(p, q),
                            "*" => p + q,
                            "/" => q == 0 ? p : null,
                            "^" => Power(p, b.B),
                            _ => null,
                        };
                    }
                    case SbxCall f:
                    {
                        if (Deg(f.Args[0]) is not double p) return null;
                        return f.Name switch
                        {
                            "sqr" or "norm" => 2 * p,
                            "conj" or "re" or "im" or "abs" or "fold" => p,
                            "pow" => Power(p, f.Args[1]),
                            "hash" => p == 0 && (f.Args.Length == 1 || Deg(f.Args[1]) == 0) ? 0 : null,   // #2128
                            _ => p == 0 && f.Args.Length == 1 ? 0 : null,
                        };
                    }
                    default: return null;
                }
            }
            static double? Power(double p, SbxNode e)
                => p == 0 && e is SbxConst ? 0
                 : e is SbxConst k && k.V.IsReal && k.V.R >= 0 && k.V.R == Math.Floor(k.V.R) ? p * k.V.R : null;
        }
    }
}
