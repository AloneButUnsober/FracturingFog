// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2127 — one step of a 2D equation where the result does not fit a double.
//
// An escaping map such as cos(3z + 1)^(2n) + c takes z from about 1 past 1e308 in a single step. The double
// interpreter returns an infinity or a NaN there, and everything read from z at the escape is lost: the
// normal (the direction of conj(z) dz/dc), log|z| for the smooth count, and the escape test itself, which a
// NaN never passes. This file evaluates the same AST once more in scaled numbers, mantissa * 2^exponent with
// the exponent held as a double, so |z| can reach 2^1e300 and a power is exp(b log a) with the exponent taken
// out before the exponential. It runs for the last step of a pixel that overflowed, not in the loop.
//
// The value rules (which operand counts as real, principal branches, what min or fold do) are those of
// SbxNode.Eval; the derivative rules are those of SbxNode.EvalD. A result with no meaning (0/0, a pole hit
// exactly, a function of an argument past double range that has no finite rule here) is NaN, and the caller
// keeps what the double interpreter gave.

using System;
using System.Numerics;

namespace FracturingFog.Models
{
    /// <summary>#2127 — a complex number M * 2^E with the larger part of M in [1, 2) and E a whole number held as
    /// a double. Zero is M = 0, E = 0; anything undefined is NaN.</summary>
    public readonly struct ScaledComplex
    {
        public readonly Complex M;
        public readonly double E;

        private ScaledComplex(Complex m, double e) { M = m; E = e; }

        public static readonly ScaledComplex Zero = default;
        public static readonly ScaledComplex NaN = new(new Complex(double.NaN, double.NaN), 0);

        public bool IsZero => M.Real == 0 && M.Imaginary == 0;
        public bool IsNaN => double.IsNaN(M.Real) || double.IsNaN(M.Imaginary) || double.IsNaN(E);

        /// <summary>m * 2^e, normalised. An infinite part of <paramref name="m"/> gives NaN: its phase is gone.</summary>
        public static ScaledComplex Of(Complex m, double e = 0)
        {
            double big = Math.Max(Math.Abs(m.Real), Math.Abs(m.Imaginary));
            if (!double.IsFinite(m.Real) || !double.IsFinite(m.Imaginary) || !double.IsFinite(e)) return NaN;
            if (big == 0) return Zero;
            int k = Math.ILogB(big);
            return new ScaledComplex(new Complex(Math.ScaleB(m.Real, -k), Math.ScaleB(m.Imaginary, -k)), e + k);
        }

        /// <summary>The number as a double pair; infinite parts past double range, zero below it.</summary>
        public Complex ToComplex()
        {
            if (IsNaN) return new Complex(double.NaN, double.NaN);
            int e = (int)Math.Clamp(E, -4000, 4000);
            return new Complex(Math.ScaleB(M.Real, e), Math.ScaleB(M.Imaginary, e));
        }

        /// <summary>True when both parts fit a double.</summary>
        public bool FitsDouble => !IsNaN && E < 1023;

        /// <summary>The natural logarithm of the magnitude; -infinity for zero.</summary>
        public double LogAbs => IsZero ? double.NegativeInfinity : Math.Log(Complex.Abs(M)) + E * Ln2;

        private const double Ln2 = 0.693147180559945309417;

        public static ScaledComplex operator -(ScaledComplex a) => new(-a.M, a.E);

        public static ScaledComplex operator +(ScaledComplex a, ScaledComplex b)
        {
            if (a.IsNaN || b.IsNaN) return NaN;
            if (a.IsZero) return b;
            if (b.IsZero) return a;
            if (a.E < b.E) (a, b) = (b, a);
            double gap = a.E - b.E;
            if (gap > 1100) return a;   // far below the last bit of either part
            int g = -(int)gap;
            return Of(new Complex(a.M.Real + Math.ScaleB(b.M.Real, g), a.M.Imaginary + Math.ScaleB(b.M.Imaginary, g)), a.E);
        }

        public static ScaledComplex operator -(ScaledComplex a, ScaledComplex b) => a + (-b);

        public static ScaledComplex operator *(ScaledComplex a, ScaledComplex b)
            => a.IsNaN || b.IsNaN ? NaN : a.IsZero || b.IsZero ? Zero : Of(a.M * b.M, a.E + b.E);

        public static ScaledComplex operator /(ScaledComplex a, ScaledComplex b)
            => a.IsNaN || b.IsNaN || b.IsZero ? NaN : a.IsZero ? Zero : Of(a.M / b.M, a.E - b.E);

        /// <summary>The principal logarithm; NaN for zero.</summary>
        public ScaledComplex Log()
            => IsNaN || IsZero ? NaN : Of(new Complex(LogAbs, Math.Atan2(M.Imaginary, M.Real)));

        /// <summary>exp of the number: the whole powers of two of e^Re go to the exponent.</summary>
        public ScaledComplex Exp()
        {
            if (IsNaN) return NaN;
            var u = ToComplex();
            if (double.IsNegativeInfinity(u.Real)) return Zero;
            if (!double.IsFinite(u.Real) || !double.IsFinite(u.Imaginary)) return NaN;   // e^(more than 1e308), or no phase
            double k = Math.Floor(u.Real / Ln2);
            double r = Math.Exp(u.Real - k * Ln2);
            return Of(new Complex(r * Math.Cos(u.Imaginary), r * Math.Sin(u.Imaginary)), k);
        }

        /// <summary>a^b on the principal branch, with Complex.Pow's rules at 0.</summary>
        public static ScaledComplex Pow(ScaledComplex a, ScaledComplex b)
        {
            if (a.IsNaN || b.IsNaN) return NaN;
            if (b.IsZero) return Of(Complex.One);
            if (a.IsZero) return b.M.Real > 0 ? Zero : NaN;
            return (b * a.Log()).Exp();
        }

        public ScaledComplex Sqrt()
        {
            if (IsNaN || IsZero) return this;
            bool odd = Math.IEEERemainder(E, 2) != 0;
            return Of(Complex.Sqrt(odd ? M * 2 : M), (odd ? E - 1 : E) / 2);
        }

        /// <summary>(cosh u, sinh u). cos u = cosh iu and sin u = -i sinh iu.</summary>
        public (ScaledComplex Cosh, ScaledComplex Sinh) CoshSinh()
        {
            if (IsNaN) return (NaN, NaN);
            var u = ToComplex();
            if (Math.Abs(u.Real) < 300) return (Of(Complex.Cosh(u)), Of(Complex.Sinh(u)));
            var p = Exp(); var q = (-this).Exp();
            var half = Of(new Complex(0.5, 0));
            return ((p + q) * half, (p - q) * half);
        }

        public ScaledComplex TimesI() => new(new Complex(-M.Imaginary, M.Real), E);
        public ScaledComplex Conjugate() => new(Complex.Conjugate(M), E);

        /// <summary>Each part mapped by <paramref name="f"/>; parts past double range are whole numbers and go
        /// through <paramref name="big"/> (its sign, or the part itself).</summary>
        internal ScaledComplex Parts(Func<double, double> f, Func<double, double, ScaledComplex> big)
        {
            if (IsNaN) return NaN;
            double e = E;
            ScaledComplex Part(double m)
            {
                double v = Math.ScaleB(m, (int)Math.Clamp(e, -4000, 4000));
                return double.IsFinite(v) ? Of(new Complex(f(v), 0)) : big(m, e);
            }
            return Part(M.Real) + Part(M.Imaginary).TimesI();
        }
    }

    /// <summary>#2127 — a scaled value with its derivative with respect to c. <see cref="IsReal"/> is
    /// <see cref="SbxVal.IsReal"/>.</summary>
    public readonly struct ScaledDual
    {
        public readonly bool IsReal;
        public readonly ScaledComplex V, D;
        public ScaledDual(bool isReal, ScaledComplex v, ScaledComplex d = default) { IsReal = isReal; V = v; D = d; }
        public static ScaledDual Of(Complex v, Complex d) => new(false, ScaledComplex.Of(v), ScaledComplex.Of(d));
        internal static ScaledDual Real(double v) => new(true, ScaledComplex.Of(new Complex(v, 0)));
    }

    /// <summary>#2127 — evaluates a <see cref="SandboxExpression"/> step in scaled numbers.</summary>
    public static class ScaledEval
    {
        /// <summary>The next iterate and, for a holomorphic equation, its derivative with respect to c. The
        /// arguments are those of <see cref="SandboxExpression.EvalStepD"/>. For an equation that is not
        /// holomorphic only the value has a meaning.</summary>
        public static (ScaledComplex Z, ScaledComplex Dz) Step(SandboxExpression x, Complex z, Complex dz, Complex c, int n,
                                                              Complex prev = default, Complex dprev = default)
        {
            var env = new ScaledDual[x.EnvSize];
            env[SandboxExpression.SlotZ] = ScaledDual.Of(z, dz);
            env[SandboxExpression.SlotC] = ScaledDual.Of(c, Complex.One);
            env[SandboxExpression.SlotN] = ScaledDual.Real(n);
            env[SandboxExpression.SlotPrev] = ScaledDual.Of(prev, dprev);
            env[SandboxExpression.SlotIter] = ScaledDual.Real(n);
            var r = Eval(x.Root, env);
            return (r.V, r.D);
        }

        private static ScaledDual Eval(SbxNode node, ScaledDual[] env)
        {
            switch (node)
            {
                case SbxConst k: return new(k.V.IsReal, ScaledComplex.Of(k.V.AsComplex()));
                case SbxSlot s: return env[s.Slot];
                case SbxLet l: env[l.Slot] = Eval(l.Value, env); return Eval(l.Body, env);
                case SbxUnary u:
                {
                    var a = Eval(u.A, env);
                    return u.Op == '-' ? new(a.IsReal, -a.V, -a.D) : Flag(a.V, !Truth(a));
                }
                case SbxBinary b: return Binary(b, env);
                case SbxTernary t:
                {
                    var q = Eval(t.Cond, env);
                    return q.V.IsNaN ? Undefined : Eval(Truth(q) ? t.Then : t.Else, env);
                }
                case SbxCall f: return Call(f, env);
                default: return Undefined;
            }
        }

        private static readonly ScaledDual Undefined = new(false, ScaledComplex.NaN, ScaledComplex.NaN);
        private static bool Truth(ScaledDual a) => !a.V.IsZero;
        private static ScaledDual Flag(ScaledComplex about, bool v) => about.IsNaN ? Undefined : ScaledDual.Real(v ? 1 : 0);

        // SbxVal.AsReal: the value itself when real, else the magnitude.
        private static ScaledComplex AsReal(ScaledDual a)
            => a.IsReal || a.V.IsNaN ? a.V : ScaledComplex.Of(new Complex(Complex.Abs(a.V.M), 0), a.V.E);

        private static int Compare(ScaledComplex a, ScaledComplex b) => Math.Sign((a - b).M.Real);

        private static ScaledDual Binary(SbxBinary x, ScaledDual[] env)
        {
            var a = Eval(x.A, env);
            if (x.Op is "&&" or "||")
            {
                if (a.V.IsNaN || Truth(a) == (x.Op == "||")) return Flag(a.V, Truth(a));
                var r = Eval(x.B, env);
                return Flag(r.V, Truth(r));
            }
            var b = Eval(x.B, env);
            bool real = a.IsReal && b.IsReal;
            switch (x.Op)
            {
                case "+": return new(real, a.V + b.V, a.D + b.D);
                case "-": return new(real, a.V - b.V, a.D - b.D);
                case "*": return new(real, a.V * b.V, a.D * b.V + a.V * b.D);
                case "/": return new(real, a.V / b.V, (a.D * b.V - a.V * b.D) / (b.V * b.V));
                case "^": return Pow(a, b);
            }
            var p = AsReal(a); var q = AsReal(b);
            if (p.IsNaN || q.IsNaN) return Undefined;
            int cmp = Compare(p, q);
            return ScaledDual.Real(x.Op switch
            {
                "<" => cmp < 0, ">" => cmp > 0, "<=" => cmp <= 0, ">=" => cmp >= 0, "==" => cmp == 0, "!=" => cmp != 0,
                _ => throw new InvalidOperationException("Unknown op " + x.Op),
            } ? 1 : 0);
        }

        // d(a^b) = a^b (b' ln a + b a'/a), and at a = 0 with a constant real exponent of at least 1 the
        // derivative b a^(b-1) a' (CxDual.Pow).
        private static ScaledDual Pow(ScaledDual a, ScaledDual b)
        {
            var v = ScaledComplex.Pow(a.V, b.V);
            if (a.IsReal && b.IsReal)
            {
                // Math.Pow: a negative base takes whole exponents only, and the result is real.
                if (a.V.M.Real < 0 && b.V.ToComplex().Real is var w && Math.IEEERemainder(w, 1) != 0) return Undefined;
                v = ScaledComplex.Of(new Complex(v.M.Real, 0), v.E);
            }
            bool real = a.IsReal && b.IsReal;
            if (a.V.IsZero)
            {
                var e = b.V.ToComplex();
                return new(real, v, b.D.IsZero && e.Imaginary == 0 && e.Real >= 1 ? (e.Real == 1 ? a.D : ScaledComplex.Zero)
                    : a.D.IsZero && b.D.IsZero ? ScaledComplex.Zero : ScaledComplex.NaN);
            }
            var d = b.V * a.D / a.V;
            if (!b.D.IsZero) d += b.D * a.V.Log();
            return new(real, v, v * d);
        }

        // #2128 — the number the plain evaluation of this step drew: the same dice decide the redone step.
        private static ScaledDual Hash(SbxCall f, ScaledDual[] env)
        {
            if (f.StepArgs != null) return ScaledDual.Real(f.StepHash(env[SandboxExpression.SlotN].V.ToComplex().Real));
            var x = Eval(f.Args[0], env);
            var y = f.Args.Length > 1 ? Eval(f.Args[1], env) : x;
            if (x.V.IsNaN || y.V.IsNaN) return Undefined;
            Complex a = x.V.ToComplex(), b = y.V.ToComplex();
            return ScaledDual.Real(f.Args.Length > 1 ? SeededHash.Of(a.Real, a.Imaginary, b.Real, b.Imaginary)
                                                     : SeededHash.Of(a.Real, a.Imaginary));
        }

        private static ScaledDual Call(SbxCall f, ScaledDual[] env)
        {
            if (f.Name == "hash") return Hash(f, env);
            var x = Eval(f.Args[0], env);
            ScaledComplex v = x.V, d = x.D;
            if (f.Args.Length > 1)
            {
                var y = Eval(f.Args[1], env);
                if (f.Name == "pow") return Pow(x, y);
                var p = AsReal(x); var q = AsReal(y);
                if (p.IsNaN || q.IsNaN) return Undefined;
                switch (f.Name)
                {
                    case "min": return new(true, Compare(p, q) <= 0 ? p : q);
                    case "max": return new(true, Compare(p, q) >= 0 ? p : q);
                    case "atan2":
                    {
                        double top = Math.Max(p.IsZero ? double.NegativeInfinity : p.E, q.IsZero ? double.NegativeInfinity : q.E);
                        double Part(ScaledComplex u) => u.IsZero ? 0 : Math.ScaleB(u.M.Real, (int)Math.Max(u.E - top, -4000));
                        return ScaledDual.Real(Math.Atan2(Part(p), Part(q)));
                    }
                    case "clamp":
                    {
                        var hi = AsReal(Eval(f.Args[2], env));
                        if (hi.IsNaN || Compare(q, hi) > 0) return Undefined;
                        return new(true, Compare(p, q) < 0 ? q : Compare(p, hi) > 0 ? hi : p);
                    }
                    case "mod":   // a part past double range has no fractional part left to centre
                    {
                        double w = q.ToComplex().Real;
                        return new(x.IsReal, w == 0 ? v : v.Parts(t => t - w * Math.Floor(t / w + 0.5), (_, _) => ScaledComplex.NaN));
                    }
                }
                return Undefined;
            }
            if (v.IsNaN) return Undefined;
            var u = v.ToComplex();
            bool fits = v.FitsDouble;
            var one = ScaledComplex.Of(Complex.One);
            ScaledDual Fn(ScaledComplex fv, ScaledComplex slope) => new(x.IsReal, fv, d.IsZero ? d : d * slope);
            switch (f.Name)
            {
                case "exp": { var r = v.Exp(); return Fn(r, r); }
                case "cosh": { var (ch, sh) = v.CoshSinh(); return Fn(ch, sh); }
                case "sinh": { var (ch, sh) = v.CoshSinh(); return Fn(sh, ch); }
                case "cos": { var (ch, sh) = v.TimesI().CoshSinh(); return Fn(ch, sh.TimesI()); }          // -sin u = i sinh iu
                case "sin": { var (ch, sh) = v.TimesI().CoshSinh(); return Fn(-sh.TimesI(), ch); }
                case "tanh": { var (ch, sh) = v.CoshSinh(); return Fn(sh / ch, one / (ch * ch)); }
                case "tan": { var (ch, sh) = v.TimesI().CoshSinh(); return Fn(-sh.TimesI() / ch, one / (ch * ch)); }
                case "log": return new(x.IsReal && u.Real > 0, v.Log(), d.IsZero ? d : d / v);
                case "sqrt": { var r = v.Sqrt(); return new(x.IsReal && u.Real >= 0, r, d.IsZero ? d : d / (r + r)); }
                case "sqr": return Fn(v * v, v + v);
                case "abs": return new(true, ScaledComplex.Of(new Complex(Complex.Abs(v.M), 0), v.E));
                case "norm": return new(true, ScaledComplex.Of(new Complex(v.M.Real * v.M.Real + v.M.Imaginary * v.M.Imaginary, 0), 2 * v.E));
                case "conj": return new(x.IsReal, v.Conjugate());
                case "re": return new(true, ScaledComplex.Of(new Complex(v.M.Real, 0), v.E));
                case "im": return new(true, ScaledComplex.Of(new Complex(v.M.Imaginary, 0), v.E));
                case "arg": return ScaledDual.Real(Math.Atan2(v.M.Imaginary, v.M.Real));
                case "fold": return new(x.IsReal, ScaledComplex.Of(new Complex(Math.Abs(v.M.Real), Math.Abs(v.M.Imaginary)), v.E));
                case "floor": return new(x.IsReal, v.Parts(Math.Floor, Whole));
                case "ceil": return new(x.IsReal, v.Parts(Math.Ceiling, Whole));
                case "round": return new(x.IsReal, v.Parts(Math.Round, Whole));
                case "trunc": return new(x.IsReal, v.Parts(Math.Truncate, Whole));
                case "fract": return new(x.IsReal, v.Parts(t => t - Math.Floor(t), (_, _) => ScaledComplex.Zero));
                case "sign": return new(x.IsReal, v.Parts(t => Math.Sign(t), (m, _) => ScaledComplex.Of(new Complex(Math.Sign(m), 0))));
            }
            // The inverse functions: the double rules, for an argument that fits a double.
            if (!fits) return Undefined;
            var dual = f.EvalDAt(u);
            return new(x.IsReal && dual.V.Imaginary == 0, ScaledComplex.Of(dual.V), d.IsZero ? d : d * ScaledComplex.Of(dual.D));
        }

        private static ScaledComplex Whole(double m, double e) => ScaledComplex.Of(new Complex(m, 0), e);
    }
}
