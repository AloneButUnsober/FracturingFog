// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Equations/RealExpression.cs
//
// #1994 — real-valued expressions of several named variables, with SYMBOLIC partial
// derivatives, for the user-written Hamiltonian families (#1994 User Potential, #1995 User
// Lens, #1997 User Hamiltonian; #1989 shares it).
//
// Parsing goes through the equation language's own front end (EquationFrontEnd, #1101) with
// a builder of its own, so the syntax, the function names and arities, `let` / `var`
// bindings, `if ... then ... else` / `?:`, and the "Did you mean" errors are exactly the
// language's. The builder makes a small real AST (RNode): constants, variables, unary and
// binary operators, calls and conditionals. Bindings are inlined (a let-bound name becomes
// its value), so every node is a pure function of the variables.
//
// Derivative(k) differentiates the tree with respect to variable k by the usual rules
// (sum, product, quotient, chain; pow with a constant or a variable exponent; conditionals
// differentiate their branches; floor / sign / comparisons are piecewise constant, so their
// derivative is 0 where it exists). The result is simplified as it is built (constants
// folded, x + 0, x * 1, x * 0 dropped), so a polynomial's gradient stays small.
//
// Compile() turns a tree into a delegate through System.Linq.Expressions (one typed
// expression, no interpretation per step), reading the variables from a double[] in the
// order given to TryParse. Small integer powers (x^2, x^3, x^4, x^-1, x^-2) compile to
// multiplications, as hand-written force code would, so a built-in family and its user-
// written twin round the same way more often. Eval() is a plain interpreter of the same
// tree, used by tests as an independent check of the compiled delegate.
//
// The values are real: the complex-only functions of the 2D language (re, im, conj, arg,
// norm, fold) and the constant i are refused with a message.
//
// #2160 — systems and their derivatives. Gradients, Jacobians and Hessians repeat the same
// subtrees many times (the product and chain rules reuse both factors). Three changes keep that
// in check:
//   * Differentiation and let-inlining are memoised by node reference (DCtx, R.Subst), so a
//     shared subtree is processed once instead of once per path to it.
//   * Compiling canonicalises the trees (RCanon: structurally equal subtrees get one id, i.e.
//     hash-consing at compile time) and emits each subtree used more than once into a block
//     local (BuildCtx), so it is computed once per call. Values are bit-identical to the
//     unshared form.
//   * RealSystemFunction compiles several outputs (and optionally their Jacobian) into one
//     delegate over (double[] variables, double[] outputs). Arrays rather than Span<double>:
//     System.Linq.Expressions cannot take byref-like parameters.
// Past RealExpression.MaxDistinctNodes distinct operations a compile is refused with a reason
// (RealExpressionTooLargeException), the idea of CalcGen's CalcGenLowering.MaxNodes. Common-
// subexpression elimination and hash-consing are textbook compiler techniques (Aho, Lam, Sethi &
// Ullman, "Compilers: Principles, Techniques, and Tools", 2nd ed., section 6.1.1 on DAGs
// for expressions); nothing here is new.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LE = System.Linq.Expressions.Expression;

namespace FracturingFog.Models
{
    /// <summary>#1994 — a node of a real expression tree (see file header).</summary>
    public abstract class RNode
    {
        private static readonly RNode[] NoKids = Array.Empty<RNode>();
        internal abstract double Eval(ReadOnlySpan<double> v);
        /// <summary>The derivative with respect to <c>c.K</c>; children go through <c>c.D</c> (memoised).</summary>
        internal abstract RNode D(DCtx c);
        /// <summary>The node as a typed expression; children go through <c>c.Of</c> (shared, #2160).</summary>
        internal abstract LE Build(BuildCtx c);
        /// <summary>The direct children, for the shared walks (uses, sizes, CSE keys).</summary>
        internal virtual RNode[] Kids => NoKids;
        /// <summary>The node's own part of its structural key (kind, operator / name / value).</summary>
        internal abstract string KeyHead { get; }
        public abstract override string ToString();
    }

    internal sealed class RConst : RNode
    {
        public readonly double Value;
        public RConst(double v) { Value = v; }
        internal override double Eval(ReadOnlySpan<double> v) => Value;
        internal override RNode D(DCtx c) => R.Zero;
        internal override LE Build(BuildCtx c) => LE.Constant(Value);
        // Bits, not the decimal text, so 0 and -0 (and NaN payloads) stay distinct.
        internal override string KeyHead => "C" + BitConverter.DoubleToInt64Bits(Value).ToString(CultureInfo.InvariantCulture);
        public override string ToString() => Value.ToString("R", CultureInfo.InvariantCulture);
    }

    internal sealed class RVar : RNode
    {
        public readonly int Index;
        public RVar(int i) { Index = i; }
        internal override double Eval(ReadOnlySpan<double> v) => v[Index];
        internal override RNode D(DCtx c) => c.DVar(Index);
        internal override LE Build(BuildCtx c) => LE.ArrayIndex(c.Vars, LE.Constant(Index));
        internal override string KeyHead => "V" + Index.ToString(CultureInfo.InvariantCulture);
        public override string ToString() => "$" + Index;
    }

    internal sealed class RUnary : RNode
    {
        public readonly char Op;   // '-' negate, '!' logical not
        public readonly RNode A;
        private readonly RNode[] _kids;
        public RUnary(char op, RNode a) { Op = op; A = a; _kids = new[] { a }; }
        internal override RNode[] Kids => _kids;
        internal override string KeyHead => "U" + Op;
        internal override double Eval(ReadOnlySpan<double> v)
            => Op == '-' ? -A.Eval(v) : (A.Eval(v) != 0 ? 0.0 : 1.0);
        internal override RNode D(DCtx c) => Op == '-' ? R.Neg(c.D(A)) : R.Zero;
        internal override LE Build(BuildCtx c)
            => Op == '-' ? LE.Negate(c.Of(A))
                         : LE.Condition(LE.NotEqual(c.Of(A), LE.Constant(0.0)), LE.Constant(0.0), LE.Constant(1.0));
        public override string ToString() => Op + "(" + A + ")";
    }

    internal sealed class RBinary : RNode
    {
        public readonly string Op;
        public readonly RNode A, B;
        private readonly RNode[] _kids;
        public RBinary(string op, RNode a, RNode b) { Op = op; A = a; B = b; _kids = new[] { a, b }; }
        internal override RNode[] Kids => _kids;
        internal override string KeyHead => "B" + Op;

        internal override double Eval(ReadOnlySpan<double> v)
        {
            if (Op == "&&") return A.Eval(v) != 0 && B.Eval(v) != 0 ? 1.0 : 0.0;
            if (Op == "||") return A.Eval(v) != 0 || B.Eval(v) != 0 ? 1.0 : 0.0;
            double a = A.Eval(v), b = B.Eval(v);
            return Op switch
            {
                "+" => a + b,
                "-" => a - b,
                "*" => a * b,
                "/" => a / b,
                "^" => R.PowValue(a, b, B),
                "<" => a < b ? 1.0 : 0.0,
                ">" => a > b ? 1.0 : 0.0,
                "<=" => a <= b ? 1.0 : 0.0,
                ">=" => a >= b ? 1.0 : 0.0,
                "==" => a == b ? 1.0 : 0.0,
                "!=" => a != b ? 1.0 : 0.0,
                _ => throw new InvalidOperationException("Unknown op " + Op),
            };
        }

        internal override RNode D(DCtx c)
        {
            switch (Op)
            {
                case "+": return R.Add(c.D(A), c.D(B));
                case "-": return R.Sub(c.D(A), c.D(B));
                case "*": return R.Add(R.Mul(c.D(A), B), R.Mul(A, c.D(B)));
                case "/":
                    // (a' b - a b') / b^2, or a' / b when b is free of the variable.
                    if (!c.Uses(B)) return R.Div(c.D(A), B);
                    return R.Div(R.Sub(R.Mul(c.D(A), B), R.Mul(A, c.D(B))), R.Pow(B, R.Const(2)));
                case "^": return R.PowD(A, B, c);
                default: return R.Zero;   // comparisons and logic: piecewise constant
            }
        }

        internal override LE Build(BuildCtx c)
        {
            if (Op == "^") return R.PowBuild(A, B, c);
            var a = c.Of(A);
            var b = c.Of(B);
            LE Bool(LE x) => LE.Condition(x, LE.Constant(1.0), LE.Constant(0.0));
            LE Truth(LE x) => LE.NotEqual(x, LE.Constant(0.0));
            return Op switch
            {
                "+" => LE.Add(a, b),
                "-" => LE.Subtract(a, b),
                "*" => LE.Multiply(a, b),
                "/" => LE.Divide(a, b),
                "<" => Bool(LE.LessThan(a, b)),
                ">" => Bool(LE.GreaterThan(a, b)),
                "<=" => Bool(LE.LessThanOrEqual(a, b)),
                ">=" => Bool(LE.GreaterThanOrEqual(a, b)),
                "==" => Bool(LE.Equal(a, b)),
                "!=" => Bool(LE.NotEqual(a, b)),
                "&&" => Bool(LE.AndAlso(Truth(a), Truth(b))),
                "||" => Bool(LE.OrElse(Truth(a), Truth(b))),
                _ => throw new InvalidOperationException("Unknown op " + Op),
            };
        }

        public override string ToString() => "(" + A + " " + Op + " " + B + ")";
    }

    internal sealed class RCond : RNode
    {
        public readonly RNode C, A, B;
        private readonly RNode[] _kids;
        public RCond(RNode c, RNode a, RNode b) { C = c; A = a; B = b; _kids = new[] { c, a, b }; }
        internal override RNode[] Kids => _kids;
        internal override string KeyHead => "?";
        internal override double Eval(ReadOnlySpan<double> v) => C.Eval(v) != 0 ? A.Eval(v) : B.Eval(v);
        internal override RNode D(DCtx c) => R.Cond(C, c.D(A), c.D(B));
        internal override LE Build(BuildCtx c)
            => LE.Condition(LE.NotEqual(c.Of(C), LE.Constant(0.0)), c.Of(A), c.Of(B));
        public override string ToString() => "(" + C + " ? " + A + " : " + B + ")";
    }

    internal sealed class RCall : RNode
    {
        public readonly string Name;
        public readonly RNode[] Args;
        public RCall(string name, RNode[] args) { Name = name; Args = args; }
        internal override RNode[] Kids => Args;
        internal override string KeyHead => "F" + Name;

        internal override double Eval(ReadOnlySpan<double> v)
        {
            double a = Args[0].Eval(v);
            double b = Args.Length > 1 ? Args[1].Eval(v) : 0;
            double c = Args.Length > 2 ? Args[2].Eval(v) : 0;
            return R.Apply(Name, a, b, c);
        }

        internal override RNode D(DCtx c)
        {
            var u = Args[0];
            RNode du = c.D(u);
            RNode Chain(RNode f) => R.Mul(f, du);
            switch (Name)
            {
                case "sin": return Chain(R.Call("cos", u));
                case "cos": return Chain(R.Neg(R.Call("sin", u)));
                case "tan": return Chain(R.Div(R.One, R.Pow(R.Call("cos", u), R.Const(2))));
                case "sinh": return Chain(R.Call("cosh", u));
                case "cosh": return Chain(R.Call("sinh", u));
                case "tanh": return Chain(R.Sub(R.One, R.Pow(R.Call("tanh", u), R.Const(2))));
                case "exp": return Chain(R.Call("exp", u));
                case "log": return Chain(R.Div(R.One, u));
                case "sqrt": return Chain(R.Div(R.Const(0.5), R.Call("sqrt", u)));
                case "sqr": return Chain(R.Mul(R.Const(2), u));
                case "abs": return Chain(R.Call("sign", u));
                case "asin": return Chain(R.Div(R.One, R.Call("sqrt", R.Sub(R.One, R.Pow(u, R.Const(2))))));
                case "acos": return Chain(R.Neg(R.Div(R.One, R.Call("sqrt", R.Sub(R.One, R.Pow(u, R.Const(2)))))));
                case "atan": return Chain(R.Div(R.One, R.Add(R.One, R.Pow(u, R.Const(2)))));
                case "asinh": return Chain(R.Div(R.One, R.Call("sqrt", R.Add(R.Pow(u, R.Const(2)), R.One))));
                case "acosh": return Chain(R.Div(R.One, R.Call("sqrt", R.Sub(R.Pow(u, R.Const(2)), R.One))));
                case "atanh": return Chain(R.Div(R.One, R.Sub(R.One, R.Pow(u, R.Const(2)))));
                case "floor": case "ceil": case "round": case "trunc": case "sign": return R.Zero;
                case "fract": return du;   // x - floor(x)
                case "pow": return R.PowD(Args[0], Args[1], c);
                case "atan2":
                {
                    // d atan2(y, x) = (x dy - y dx) / (x^2 + y^2)
                    var y = Args[0]; var x = Args[1];
                    return R.Div(R.Sub(R.Mul(x, c.D(y)), R.Mul(y, c.D(x))), R.Add(R.Pow(x, R.Const(2)), R.Pow(y, R.Const(2))));
                }
                case "min": return R.Cond(R.Bin("<=", Args[0], Args[1]), c.D(Args[0]), c.D(Args[1]));
                case "max": return R.Cond(R.Bin(">=", Args[0], Args[1]), c.D(Args[0]), c.D(Args[1]));
                case "mod":
                    // a - b floor(a / b)
                    return R.Sub(c.D(Args[0]), R.Mul(R.Call("floor", R.Div(Args[0], Args[1])), c.D(Args[1])));
                case "clamp":
                    return R.Cond(R.Bin("<", Args[0], Args[1]), c.D(Args[1]),
                                  R.Cond(R.Bin(">", Args[0], Args[2]), c.D(Args[2]), c.D(Args[0])));
                default: throw new InvalidOperationException("No derivative for " + Name);
            }
        }

        internal override LE Build(BuildCtx c)
        {
            if (Name == "pow") return R.PowBuild(Args[0], Args[1], c);
            var args = Args.Select(c.Of).ToArray();
            var m = typeof(R).GetMethod(nameof(R.Apply), new[] { typeof(string), typeof(double), typeof(double), typeof(double) })!;
            System.Reflection.MethodInfo? direct = Name switch
            {
                "sin" => typeof(Math).GetMethod(nameof(Math.Sin)),
                "cos" => typeof(Math).GetMethod(nameof(Math.Cos)),
                "tan" => typeof(Math).GetMethod(nameof(Math.Tan)),
                "sinh" => typeof(Math).GetMethod(nameof(Math.Sinh)),
                "cosh" => typeof(Math).GetMethod(nameof(Math.Cosh)),
                "tanh" => typeof(Math).GetMethod(nameof(Math.Tanh)),
                "exp" => typeof(Math).GetMethod(nameof(Math.Exp)),
                "log" => typeof(Math).GetMethod(nameof(Math.Log), new[] { typeof(double) }),
                "sqrt" => typeof(Math).GetMethod(nameof(Math.Sqrt)),
                "abs" => typeof(Math).GetMethod(nameof(Math.Abs), new[] { typeof(double) }),
                "asin" => typeof(Math).GetMethod(nameof(Math.Asin)),
                "acos" => typeof(Math).GetMethod(nameof(Math.Acos)),
                "atan" => typeof(Math).GetMethod(nameof(Math.Atan)),
                "asinh" => typeof(Math).GetMethod(nameof(Math.Asinh)),
                "acosh" => typeof(Math).GetMethod(nameof(Math.Acosh)),
                "atanh" => typeof(Math).GetMethod(nameof(Math.Atanh)),
                "floor" => typeof(Math).GetMethod(nameof(Math.Floor), new[] { typeof(double) }),
                "ceil" => typeof(Math).GetMethod(nameof(Math.Ceiling), new[] { typeof(double) }),
                "trunc" => typeof(Math).GetMethod(nameof(Math.Truncate), new[] { typeof(double) }),
                "atan2" => typeof(Math).GetMethod(nameof(Math.Atan2)),
                _ => null,
            };
            if (direct != null) return LE.Call(direct, args);
            if (Name == "sqr") return LE.Multiply(args[0], args[0]);
            return LE.Call(m, LE.Constant(Name), args[0],
                           args.Length > 1 ? args[1] : LE.Constant(0.0), args.Length > 2 ? args[2] : LE.Constant(0.0));
        }

        public override string ToString() => Name + "(" + string.Join(", ", Args.Select(a => a.ToString())) + ")";
    }

    /// <summary>#1994 — simplifying constructors and the function table.</summary>
    internal static class R
    {
        public static readonly RNode Zero = new RConst(0), One = new RConst(1);

        public static RNode Const(double v) => v == 0 ? Zero : v == 1 ? One : new RConst(v);
        static bool IsC(RNode n, out double v) { if (n is RConst c) { v = c.Value; return true; } v = 0; return false; }

        public static RNode Add(RNode a, RNode b)
        {
            if (IsC(a, out var x) && IsC(b, out var y)) return Const(x + y);
            if (IsC(a, out x) && x == 0) return b;
            if (IsC(b, out y) && y == 0) return a;
            return new RBinary("+", a, b);
        }

        public static RNode Sub(RNode a, RNode b)
        {
            if (IsC(a, out var x) && IsC(b, out var y)) return Const(x - y);
            if (IsC(b, out y) && y == 0) return a;
            if (IsC(a, out x) && x == 0) return Neg(b);
            return new RBinary("-", a, b);
        }

        public static RNode Mul(RNode a, RNode b)
        {
            if (IsC(a, out var x) && IsC(b, out var y)) return Const(x * y);
            if ((IsC(a, out x) && x == 0) || (IsC(b, out y) && y == 0)) return Zero;
            if (IsC(a, out x) && x == 1) return b;
            if (IsC(b, out y) && y == 1) return a;
            if (IsC(a, out x) && x == -1) return Neg(b);
            if (IsC(b, out y) && y == -1) return Neg(a);
            return new RBinary("*", a, b);
        }

        public static RNode Div(RNode a, RNode b)
        {
            if (IsC(a, out var x) && IsC(b, out var y)) return Const(x / y);
            if (IsC(a, out x) && x == 0) return Zero;
            if (IsC(b, out y) && y == 1) return a;
            return new RBinary("/", a, b);
        }

        public static RNode Neg(RNode a)
        {
            if (IsC(a, out var x)) return Const(-x);
            if (a is RUnary { Op: '-' } u) return u.A;
            return new RUnary('-', a);
        }

        public static RNode Pow(RNode a, RNode b)
        {
            if (IsC(b, out var y))
            {
                if (y == 0) return One;
                if (y == 1) return a;
                if (IsC(a, out var x)) return Const(Math.Pow(x, y));
            }
            return new RBinary("^", a, b);
        }

        public static RNode Bin(string op, RNode a, RNode b) => new RBinary(op, a, b);

        /// <summary><paramref name="n"/> with every read of let-slot <paramref name="slot"/> replaced by
        /// <paramref name="value"/>, rebuilt through the simplifying constructors. #2160: memoised by
        /// node reference, so a chain of lets that reuse each other (a shared DAG) stays linear
        /// instead of doubling per level.</summary>
        public static RNode Subst(RNode n, int slot, RNode value)
            => Subst(n, slot, value, new Dictionary<RNode, RNode>(ReferenceEqualityComparer.Instance));

        private static RNode Subst(RNode n, int slot, RNode value, Dictionary<RNode, RNode> memo)
        {
            if (n is RConst or RVar) return n;
            if (memo.TryGetValue(n, out var done)) return done;
            RNode S(RNode x) => Subst(x, slot, value, memo);
            RNode r = n switch
            {
                RSlot s => s.Slot == slot ? value : s,
                RUnary u => u.Op == '-' ? Neg(S(u.A)) : new RUnary(u.Op, S(u.A)),
                RBinary b => b.Op switch
                {
                    "+" => Add(S(b.A), S(b.B)),
                    "-" => Sub(S(b.A), S(b.B)),
                    "*" => Mul(S(b.A), S(b.B)),
                    "/" => Div(S(b.A), S(b.B)),
                    "^" => Pow(S(b.A), S(b.B)),
                    _ => Bin(b.Op, S(b.A), S(b.B)),
                },
                RCond c => Cond(S(c.C), S(c.A), S(c.B)),
                RCall f => Call(f.Name, f.Args.Select(S).ToArray()),
                _ => n,
            };
            memo[n] = r;
            return r;
        }

        /// <summary>True when a let-slot read is left in the tree (a name read before its value).</summary>
        public static bool HasSlot(RNode n)
        {
            var seen = new HashSet<RNode>(ReferenceEqualityComparer.Instance);
            var stack = new Stack<RNode>();
            stack.Push(n);
            while (stack.Count > 0)
            {
                var x = stack.Pop();
                if (x is RSlot) return true;
                if (!seen.Add(x)) continue;
                foreach (var k in x.Kids) stack.Push(k);
            }
            return false;
        }

        public static RNode Cond(RNode c, RNode a, RNode b)
        {
            if (IsC(c, out var v)) return v != 0 ? a : b;
            if (IsC(a, out var x) && IsC(b, out var y) && x.Equals(y)) return a;
            return new RCond(c, a, b);
        }

        public static RNode Call(string name, params RNode[] args)
        {
            if (args.All(a => a is RConst))
            {
                double a0 = ((RConst)args[0]).Value;
                double a1 = args.Length > 1 ? ((RConst)args[1]).Value : 0, a2 = args.Length > 2 ? ((RConst)args[2]).Value : 0;
                return Const(Apply(name, a0, a1, a2));
            }
            return new RCall(name, args);
        }

        /// <summary>d(a^b)/dk: b a^(b-1) a' for b free of k, else a^b (b' ln a + b a' / a).</summary>
        public static RNode PowD(RNode a, RNode b, DCtx c)
        {
            if (!c.Uses(b))
            {
                if (!c.Uses(a)) return Zero;
                var e = IsC(b, out var y) ? Const(y - 1) : Sub(b, One);
                return Mul(Mul(b, Pow(a, e)), c.D(a));
            }
            return Mul(Pow(a, b), Add(Mul(c.D(b), Call("log", a)), Div(Mul(b, c.D(a)), a)));
        }

        /// <summary>a^b: small integer powers as products (x^2 = x x), else Math.Pow.</summary>
        public static LE PowBuild(RNode a, RNode b, BuildCtx ctx)
        {
            var ea = ctx.Of(a);
            if (b is RConst c && c.Value == Math.Round(c.Value) && Math.Abs(c.Value) <= 4 && c.Value != 0)
            {
                var p = LE.Parameter(typeof(double));
                int n = (int)Math.Abs(c.Value);
                LE prod = p;
                for (int i = 1; i < n; i++) prod = LE.Multiply(prod, p);
                if (c.Value < 0) prod = LE.Divide(LE.Constant(1.0), prod);
                return LE.Block(new[] { p }, LE.Assign(p, ea), prod);
            }
            return LE.Call(typeof(Math).GetMethod(nameof(Math.Pow))!, ea, ctx.Of(b));
        }

        /// <summary>The interpreter's a^b, matching <see cref="PowBuild"/>.</summary>
        public static double PowValue(double a, double b, RNode bNode)
        {
            if (bNode is RConst c && c.Value == Math.Round(c.Value) && Math.Abs(c.Value) <= 4 && c.Value != 0)
            {
                int n = (int)Math.Abs(c.Value);
                double prod = a;
                for (int i = 1; i < n; i++) prod *= a;
                return c.Value < 0 ? 1.0 / prod : prod;
            }
            return Math.Pow(a, b);
        }

        public static double Apply(string name, double a, double b, double c) => name switch
        {
            "sin" => Math.Sin(a),
            "cos" => Math.Cos(a),
            "tan" => Math.Tan(a),
            "sinh" => Math.Sinh(a),
            "cosh" => Math.Cosh(a),
            "tanh" => Math.Tanh(a),
            "exp" => Math.Exp(a),
            "log" => Math.Log(a),
            "sqrt" => Math.Sqrt(a),
            "sqr" => a * a,
            "abs" => Math.Abs(a),
            "asin" => Math.Asin(a),
            "acos" => Math.Acos(a),
            "atan" => Math.Atan(a),
            "asinh" => Math.Asinh(a),
            "acosh" => Math.Acosh(a),
            "atanh" => Math.Atanh(a),
            "floor" => Math.Floor(a),
            "ceil" => Math.Ceiling(a),
            "round" => Math.Round(a),
            "trunc" => Math.Truncate(a),
            "sign" => Math.Sign(a),
            "fract" => a - Math.Floor(a),
            "pow" => Math.Pow(a, b),
            "atan2" => Math.Atan2(a, b),
            "min" => Math.Min(a, b),
            "max" => Math.Max(a, b),
            "mod" => a - b * Math.Floor(a / b),
            "clamp" => Math.Clamp(a, Math.Min(b, c), Math.Max(b, c)),
            _ => double.NaN,
        };
    }

    /// <summary>#1994 — a parsed real expression of named variables, with symbolic partial
    /// derivatives and a compiled evaluator (see file header).</summary>
    public sealed class RealExpression
    {
        private static readonly HashSet<string> ComplexOnly = new(StringComparer.Ordinal) { "re", "im", "conj", "arg", "norm", "fold" };

        // #2128 — functions of the equation language only: a solver takes steps of any size, and tries some
        // twice, so a number drawn per evaluation would make the path depend on the solver.
        private static readonly HashSet<string> EquationOnly = new(StringComparer.Ordinal) { "hash", "rand" };
        private static bool Excluded(string f) => ComplexOnly.Contains(f) || EquationOnly.Contains(f);

        public IReadOnlyList<string> Variables { get; }
        public RNode Root { get; }
        public string Source { get; }

        private Func<double[], double>? _compiled;

        private RealExpression(string source, IReadOnlyList<string> vars, RNode root) { Source = source; Variables = vars; Root = root; }

        /// <summary>Parse <paramref name="source"/> as a real expression of
        /// <paramref name="variables"/> (in that order for <see cref="Eval"/> and the compiled form).</summary>
        public static bool TryParse(string? source, IReadOnlyList<string> variables, out RealExpression? expr, out string? error)
        {
            expr = null;
            if (!TryParseRoot(source, variables, null, null, false, out var root, out error)) return false;
            expr = new RealExpression(source!, variables, root!);
            return true;
        }

        /// <summary>#2161 — the parse behind <see cref="TryParse"/>, with the system language's extras:
        /// <paramref name="named"/> maps top-level <c>let</c> names to their (already inlined) trees,
        /// <paramref name="later"/> names lets declared further down (name → line, for a clearer
        /// error), and <paramref name="allowDerivative"/> enables the <c>d(f, v)</c> / <c>grad(f, v)</c>
        /// builtin, resolved at parse time by symbolic differentiation.</summary>
        internal static bool TryParseRoot(string? source, IReadOnlyList<string> variables,
            IReadOnlyDictionary<string, RNode>? named, IReadOnlyDictionary<string, int>? later, bool allowDerivative,
            out RNode? root, out string? error)
        {
            root = null; error = null;
            if (string.IsNullOrWhiteSpace(source)) { error = "The expression is empty."; return false; }
            try
            {
                var b = new Builder(source, variables, named, later, allowDerivative);
                var r = new EquationFrontEnd<RNode>(source, b, Syntax, legacy: false, edits: null).ParseProgram();
                if (R.HasSlot(r)) { error = "A name is read before it is given a value."; return false; }
                int depth = RCompiler.Depth(r);
                if (depth > MaxDepth)
                {
                    // #2160: derivatives, compiling and Eval recurse over the tree; past this a deep
                    // tree would overflow the stack and end the process instead of reporting.
                    error = $"The expression is nested too deeply ({depth} levels; the limit is {MaxDepth}). " +
                            "Group long sums or products in parentheses, or name parts with let.";
                    return false;
                }
                root = r;
                return true;
            }
            catch (FormatException ex) { error = ex.Message; return false; }
        }

        /// <summary>#2161 — wrap a finished tree (variables in <paramref name="variables"/>' order).</summary>
        internal static RealExpression FromRoot(string source, IReadOnlyList<string> variables, RNode root)
            => new(source, variables, root);

        /// <summary>#2161 — true when <paramref name="name"/> is a function of the real language
        /// (so a system may not use it as a variable name).</summary>
        public static bool IsFunctionName(string name)
            => SandboxExpression.FunctionArity(name.ToLowerInvariant()) >= 0 && !Excluded(name.ToLowerInvariant());

        /// <summary>True when the expression reads variable <paramref name="k"/>.</summary>
        public bool Uses(int k) => new DCtx(k).Uses(Root);

        /// <summary>The symbolic partial derivative with respect to variable <paramref name="k"/>.</summary>
        public RealExpression Derivative(int k) => new(Source + " d/d" + Variables[k], Variables, new DCtx(k).D(Root));

        /// <summary>The symbolic partial derivative with respect to the named variable.</summary>
        public RealExpression Derivative(string variable) => Derivative(IndexOf(variable));

        /// <summary>#2149 — the tangent of a map or a system's right-hand sides: the directional derivative
        /// Σ_k ∂f/∂x_k · v_k of every expression in <paramref name="f"/> (all over the same variables),
        /// where v_k is a new variable for each index in <paramref name="moving"/>, appended after the
        /// existing ones in that order (named <c>d_NAME</c>). Variables not listed do not move.</summary>
        public static RealExpression[] Tangent(IReadOnlyList<RealExpression> f, IReadOnlyList<int> moving)
        {
            if (f == null || f.Count == 0) throw new ArgumentException("No expressions.", nameof(f));
            var vars = f[0].Variables;
            foreach (var e in f)
                if (!e.Variables.SequenceEqual(vars, StringComparer.Ordinal))
                    throw new ArgumentException("Every expression must use the same variables, in the same order.", nameof(f));
            var names = new List<string>(vars);
            var seed = new int[vars.Count];
            Array.Fill(seed, -1);
            for (int i = 0; i < moving.Count; i++)
            {
                seed[moving[i]] = vars.Count + i;
                names.Add("d_" + vars[moving[i]]);
            }
            var c = new DCtx(seed);   // one pass, so parts shared between the expressions are differentiated once
            return f.Select(e => new RealExpression("d(" + e.Source + ")", names, c.D(e.Root))).ToArray();
        }

        /// <summary>#2149 — variable <paramref name="k"/> of <paramref name="variables"/>, as an expression.</summary>
        public static RealExpression Variable(IReadOnlyList<string> variables, int k) => new(variables[k], variables, new RVar(k));

        /// <summary>#2149 — this expression times a constant.</summary>
        public RealExpression Scale(double factor)
            => new("(" + Source + ") * " + factor.ToString("R", CultureInfo.InvariantCulture), Variables, R.Mul(R.Const(factor), Root));

        public int IndexOf(string variable)
        {
            for (int i = 0; i < Variables.Count; i++) if (Variables[i] == variable) return i;
            throw new ArgumentException("Unknown variable " + variable);
        }

        /// <summary>#1995 — the sum of this and <paramref name="other"/> (same variables).</summary>
        public RealExpression Plus(RealExpression other) => new(Source + " + " + other.Source, Variables, R.Add(Root, other.Root));

        /// <summary>#1995 — the symbolic Laplacian: the sum of the second partials over every variable.</summary>
        public RealExpression Laplacian()
        {
            RNode sum = R.Zero;
            for (int k = 0; k < Variables.Count; k++) sum = R.Add(sum, new DCtx(k).D(new DCtx(k).D(Root)));
            return new RealExpression("lap(" + Source + ")", Variables, sum);
        }

        /// <summary>Interpreted value at <paramref name="values"/> (variables in order).</summary>
        public double Eval(ReadOnlySpan<double> values) => Root.Eval(values);

        /// <summary>The compiled evaluator: the variables' values in order, in a double[]. #2160:
        /// repeated subexpressions are computed once; throws <see cref="RealExpressionTooLargeException"/>
        /// past <see cref="MaxDistinctNodes"/>.</summary>
        public Func<double[], double> Compile()
        {
            if (_compiled != null) return _compiled;
            return _compiled = RCompiler.CompileScalar(Root);
        }

        /// <summary>#2160 — the deepest tree <see cref="TryParse"/> accepts (levels of nesting, after
        /// lets are inlined). Derivatives add a few levels; the recursive passes stay well inside a
        /// thread's stack.</summary>
        public const int MaxDepth = 1000;

        /// <summary>#2160 — the compile budget: distinct operations after shared subexpressions are
        /// merged. Past it, compiling refuses with a reason rather than building something
        /// pathological (the idea of CalcGen's <c>CalcGenLowering.MaxNodes</c>).</summary>
        public const int MaxDistinctNodes = 20000;

        /// <summary>#2160 — operations in the tree written out in full, with no sharing (saturates at
        /// <see cref="long.MaxValue"/>). The size a compiler without shared subexpressions would emit.</summary>
        public long TreeNodeCount => RCompiler.TreeSize(new[] { Root });

        /// <summary>#2160 — distinct operations once structurally equal subtrees are merged.</summary>
        public int DistinctNodeCount => RCompiler.Canonicalise(new[] { Root }).Count;

        /// <summary>The tree as text (variables as $index), for diagnostics.</summary>
        public override string ToString() => Root.ToString();

        // ── Builder ──

        private static readonly EquationSyntax Syntax = new(
            AllowMembers: false,
            TypeKeywords: new HashSet<string>(StringComparer.Ordinal) { "var", "double" },
            NonAssignableWords: new HashSet<string>(StringComparer.Ordinal) { "let", "in", "return", "if" });

        private sealed class Builder : IEquationBuilder<RNode>
        {
            private readonly string _src;
            private readonly IReadOnlyList<string> _names;
            private readonly Dictionary<string, int> _scope = new(StringComparer.Ordinal);
            private readonly IReadOnlyDictionary<string, RNode>? _named;   // #2161 top-level lets
            private readonly IReadOnlyDictionary<string, int>? _later;     // #2161 lets declared below
            private readonly bool _allowD;                                  // #2161 d(f, v) / grad(f, v)
            private int _next;

            public Builder(string src, IReadOnlyList<string> names, IReadOnlyDictionary<string, RNode>? named = null,
                           IReadOnlyDictionary<string, int>? later = null, bool allowDerivative = false)
            {
                _src = src; _names = names; _next = names.Count;
                _named = named; _later = later; _allowD = allowDerivative;
                for (int i = 0; i < names.Count; i++) _scope[names[i]] = i;
            }

            private string At(int pos) => EquationSyntax.At(_src, pos);
            public Exception Error(string message, int position, int length = 1) => new FormatException(message);
            public RNode Number(double value) => R.Const(value);

            public RNode Identifier(string name, int position)
            {
                if (_scope.TryGetValue(name, out int slot))
                    return slot < _names.Count ? new RVar(slot) : new RSlot(slot);
                if (_named != null && _named.TryGetValue(name, out var tree)) return tree;
                switch (name.ToLowerInvariant())
                {
                    case "pi": return R.Const(Math.PI);
                    case "e": return R.Const(Math.E);
                    case "i": throw new FormatException($"'i' at {At(position)}: this expression is real (no complex numbers).");
                }
                if (_later != null && _later.TryGetValue(name, out int line))
                    throw new FormatException(
                        $"'{name}' at {At(position)} is a let declared further down (line {line}); move that let above this line.");
                throw new FormatException(
                    $"Unknown identifier '{name}' at {At(position)}.{EquationSyntax.DidYouMean(name, Candidates())}");
            }

            private IEnumerable<string> Candidates()
            {
                foreach (var v in _names) yield return v;
                yield return "pi"; yield return "e";
                foreach (var k in _scope.Keys) yield return k;
                if (_named != null) foreach (var k in _named.Keys) yield return k;
                foreach (var f in SandboxExpression.FunctionNames) if (!Excluded(f)) yield return f;
            }

            public RNode Call(string name, int nameStart, IReadOnlyList<RNode> args)
            {
                string lname = name.ToLowerInvariant();
                if (_allowD && lname is "d" or "grad") return Derivative(name, nameStart, args);
                if (ComplexOnly.Contains(lname))
                    throw new FormatException($"Function '{name}' at {At(nameStart)} is for complex numbers; this expression is real.");
                if (EquationOnly.Contains(lname))
                    throw new FormatException($"Function '{name}' at {At(nameStart)} belongs to iterated equations; this expression has no random numbers.");
                int expected = SandboxExpression.FunctionArity(lname);
                if (expected < 0)
                    throw new FormatException(
                        $"Unknown function '{name}' at {At(nameStart)}.{EquationSyntax.DidYouMean(lname, SandboxExpression.FunctionNames.Where(f => !Excluded(f)))}");
                if (args.Count != expected)
                    throw new FormatException($"Function '{name}' at {At(nameStart)} takes {expected} arg(s), got {args.Count}.");
                return R.Call(lname, args.ToArray());
            }

            // #2161 — d(f, v): the symbolic partial derivative of f with respect to variable v,
            // taken now (RealExpression.Derivative's rules), so the compiled system holds the result.
            private RNode Derivative(string name, int nameStart, IReadOnlyList<RNode> args)
            {
                if (args.Count != 2)
                    throw new FormatException($"'{name}' at {At(nameStart)} takes 2 arguments, d(expression, variable); got {args.Count}.");
                if (args[1] is not RVar v)
                    throw new FormatException(
                        $"The second argument of '{name}' at {At(nameStart)} must be a variable name ({string.Join(", ", _names)}).");
                if (R.HasSlot(args[0]))
                    throw new FormatException(
                        $"'{name}' at {At(nameStart)} cannot differentiate a local 'let ... in' name; declare it with a top-level let instead.");
                return new DCtx(v.Index).D(args[0]);
            }

            public RNode Unary(char op, RNode operand) => op == '-' ? R.Neg(operand) : new RUnary(op, operand);
            public RNode Binary(string op, RNode a, RNode b)
            {
                return op switch
                {
                    "+" => R.Add(a, b),
                    "-" => R.Sub(a, b),
                    "*" => R.Mul(a, b),
                    "/" => R.Div(a, b),
                    "^" => R.Pow(a, b),
                    _ => R.Bin(op, a, b),
                };
            }
            public RNode Ternary(RNode cond, RNode then, RNode otherwise) => R.Cond(cond, then, otherwise);
            public RNode Member(RNode target, char axis) => throw new FormatException("Member access is not part of this language.");
            // The value is parsed before the name is bound, and the body after: inline the value
            // wherever the body reads the name.
            public RNode Let(int slot, RNode value, RNode body) => R.Subst(body, slot, value);
            public RNode IfThenCondition(RNode cond, List<(int Pos, int Len, string Text)>? edits) => cond;

            public void CheckLetName(string name, int position)
            {
                if (((IList<string>)_names).Contains(name) || name is "pi" or "e" or "i" or "let" or "in")
                    throw new FormatException($"Cannot rebind reserved name '{name}' at {At(position)}.");
            }
            public void CheckAssignName(string name, int position) => CheckLetName(name, position);

            public (int Slot, int Prior, bool HadPrior) Bind(string name)
            {
                bool had = _scope.TryGetValue(name, out int prior);
                int slot = _next++;
                _scope[name] = slot;
                return (slot, prior, had);
            }

            public void Unbind(string name, int prior, bool hadPrior)
            {
                if (hadPrior) _scope[name] = prior; else _scope.Remove(name);
            }

            public bool TryGetBound(string name, out RNode node)
            {
                if (_scope.TryGetValue(name, out int slot))
                {
                    node = slot < _names.Count ? new RVar(slot) : new RSlot(slot);
                    return true;
                }
                node = null!;
                return false;
            }

            public int Mark() => _next;
            public void Reset(int mark) => _next = mark;
        }
    }

    /// <summary>A read of a let-bound name, before inlining (never left in a finished tree).</summary>
    internal sealed class RSlot : RNode
    {
        public readonly int Slot;
        public RSlot(int s) { Slot = s; }
        internal override double Eval(ReadOnlySpan<double> v) => throw new InvalidOperationException("unbound slot");
        internal override RNode D(DCtx c) => throw new InvalidOperationException("unbound slot");
        internal override LE Build(BuildCtx c) => throw new InvalidOperationException("unbound slot");
        internal override string KeyHead => "S" + Slot.ToString(CultureInfo.InvariantCulture);
        public override string ToString() => "#" + Slot;
    }

    /// <summary>#2160 — one differentiation pass with respect to variable <see cref="K"/>: the
    /// derivative and the "reads K" test are memoised by node reference, so a shared subtree is
    /// differentiated once (the plain recursion doubled its work per level of sharing).</summary>
    internal sealed class DCtx
    {
        public readonly int K;
        private readonly int[]? _seed;   // #2149: variable -> the variable holding its tangent, or -1
        private readonly Dictionary<RNode, RNode> _d = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<RNode, bool> _uses = new(ReferenceEqualityComparer.Instance);
        public DCtx(int k) { K = k; }

        /// <summary>#2149 — a directional derivative: variable k moves at the rate held by variable
        /// <paramref name="seed"/>[k] (-1 = it does not move). One pass gives J v, so the result grows with
        /// the expression, not with the number of variables as a full Jacobian does.</summary>
        public DCtx(int[] seed) { K = -1; _seed = seed; }

        /// <summary>The derivative of variable <paramref name="index"/> itself.</summary>
        public RNode DVar(int index)
            => _seed == null ? (index == K ? R.One : R.Zero)
             : _seed[index] >= 0 ? new RVar(_seed[index]) : R.Zero;

        private bool Moves(int index) => _seed == null ? index == K : _seed[index] >= 0;

        public RNode D(RNode n)
        {
            if (n is RConst) return R.Zero;
            if (_d.TryGetValue(n, out var r)) return r;
            r = n.D(this);
            _d[n] = r;
            return r;
        }

        public bool Uses(RNode n)
        {
            switch (n)
            {
                case RVar v: return Moves(v.Index);
                case RConst: return false;
            }
            if (_uses.TryGetValue(n, out bool u)) return u;
            u = false;
            foreach (var k in n.Kids) if (Uses(k)) { u = true; break; }
            _uses[n] = u;
            return u;
        }
    }

    /// <summary>#2160 — structural canonical ids: two nodes get the same id when they have the same
    /// kind, operator / name / value and the same children ids (hash-consing, done once per compile
    /// rather than in a global table, so building stays lock-free).</summary>
    internal sealed class RCanon
    {
        public readonly Dictionary<RNode, int> IdOf = new(ReferenceEqualityComparer.Instance);
        public readonly List<RNode> Rep = new();
        public readonly List<int[]> KidIds = new();
        private readonly Dictionary<string, int> _byKey = new(StringComparer.Ordinal);
        public int Count => Rep.Count;

        public int Id(RNode n)
        {
            if (IdOf.TryGetValue(n, out int id)) return id;
            var kids = n.Kids;
            var ids = new int[kids.Length];
            for (int i = 0; i < kids.Length; i++) ids[i] = Id(kids[i]);
            string key = n.KeyHead + "(" + string.Join(",", ids) + ")";
            if (!_byKey.TryGetValue(key, out id))
            {
                id = Rep.Count;
                Rep.Add(n);
                KidIds.Add(ids);
                _byKey[key] = id;
            }
            IdOf[n] = id;
            return id;
        }
    }

    /// <summary>#2160 — emits a canonicalised tree as one typed expression. A node used more than
    /// once (by distinct parents or outputs) is computed once into a block local; everything else
    /// is inlined. Values are bit-identical to the unshared form: the same operations run in the
    /// same order, each once. Shared nodes under a conditional are computed unconditionally, which
    /// is safe because the language is pure (no side effects; a NaN in an untaken branch is
    /// discarded).</summary>
    internal sealed class BuildCtx
    {
        public readonly System.Linq.Expressions.ParameterExpression Vars;
        private readonly RCanon _canon;
        private readonly int[] _uses;
        private readonly LE?[] _emitted;
        public readonly List<System.Linq.Expressions.ParameterExpression> Locals = new();
        public readonly List<LE> Statements = new();

        public BuildCtx(System.Linq.Expressions.ParameterExpression vars, RCanon canon, IEnumerable<int> rootIds)
        {
            Vars = vars; _canon = canon;
            _uses = new int[canon.Count];
            _emitted = new LE?[canon.Count];
            for (int id = 0; id < canon.Count; id++)
                foreach (int k in canon.KidIds[id]) _uses[k]++;
            foreach (int r in rootIds) _uses[r]++;
        }

        public LE Of(RNode n)
        {
            int id = _canon.IdOf[n];
            if (_emitted[id] is { } done) return done;
            var rep = _canon.Rep[id];
            LE e = rep.Build(this);
            if (_uses[id] > 1 && rep is not (RConst or RVar))
            {
                var local = LE.Variable(typeof(double));
                Locals.Add(local);
                Statements.Add(LE.Assign(local, e));
                e = local;
            }
            return _emitted[id] = e;
        }
    }

    /// <summary>#2160 — the compile entry points over <see cref="RCanon"/> + <see cref="BuildCtx"/>.</summary>
    internal static class RCompiler
    {
        public static RCanon Canonicalise(IEnumerable<RNode> roots)
        {
            var c = new RCanon();
            foreach (var r in roots) c.Id(r);
            return c;
        }

        /// <summary>The depth of the tree (1 for a leaf), without recursion.</summary>
        public static int Depth(RNode root)
        {
            var depth = new Dictionary<RNode, int>(ReferenceEqualityComparer.Instance);
            var stack = new Stack<(RNode Node, bool Expanded)>();
            stack.Push((root, false));
            while (stack.Count > 0)
            {
                var (n, expanded) = stack.Pop();
                if (depth.ContainsKey(n)) continue;
                if (!expanded)
                {
                    stack.Push((n, true));
                    foreach (var k in n.Kids) if (!depth.ContainsKey(k)) stack.Push((k, false));
                    continue;
                }
                int d = 0;
                foreach (var k in n.Kids) d = Math.Max(d, depth[k]);
                depth[n] = d + 1;
            }
            return depth[root];
        }

        /// <summary>The size of the trees written out in full (no sharing), saturating.</summary>
        public static long TreeSize(IEnumerable<RNode> roots)
        {
            var memo = new Dictionary<RNode, long>(ReferenceEqualityComparer.Instance);
            long Size(RNode n)
            {
                if (memo.TryGetValue(n, out long s)) return s;
                s = 1;
                foreach (var k in n.Kids)
                {
                    long ks = Size(k);
                    s = ks > long.MaxValue - s ? long.MaxValue : s + ks;
                }
                return memo[n] = s;
            }
            long total = 0;
            foreach (var r in roots)
            {
                long rs = Size(r);
                total = rs > long.MaxValue - total ? long.MaxValue : total + rs;
            }
            return total;
        }

        private static RCanon Checked(IReadOnlyList<RNode> roots)
        {
            var canon = Canonicalise(roots);
            if (canon.Count > RealExpression.MaxDistinctNodes)
                throw new RealExpressionTooLargeException(canon.Count, RealExpression.MaxDistinctNodes);
            return canon;
        }

        public static Func<double[], double> CompileScalar(RNode root)
        {
            var canon = Checked(new[] { root });
            var v = LE.Parameter(typeof(double[]), "v");
            var ctx = new BuildCtx(v, canon, new[] { canon.IdOf[root] });
            var result = ctx.Of(root);
            var body = ctx.Locals.Count == 0 ? result
                     : LE.Block(typeof(double), ctx.Locals, ctx.Statements.Append(result));
            return LE.Lambda<Func<double[], double>>(body, v).Compile();
        }

        public static Action<double[], double[]> CompileSystem(IReadOnlyList<RNode> roots, out int distinct)
        {
            var canon = Checked(roots);
            distinct = canon.Count;
            var v = LE.Parameter(typeof(double[]), "v");
            var o = LE.Parameter(typeof(double[]), "o");
            var ctx = new BuildCtx(v, canon, roots.Select(r => canon.IdOf[r]));
            for (int i = 0; i < roots.Count; i++)
            {
                var e = ctx.Of(roots[i]);   // appends the shared locals this output needs first
                ctx.Statements.Add(LE.Assign(LE.ArrayAccess(o, LE.Constant(i)), e));
            }
            if (ctx.Statements.Count == 0) ctx.Statements.Add(LE.Empty());
            var body = LE.Block(typeof(void), ctx.Locals, ctx.Statements);
            return LE.Lambda<Action<double[], double[]>>(body, v, o).Compile();
        }
    }

    /// <summary>#2160 — refused compile: too many distinct operations (see
    /// <see cref="RealExpression.MaxDistinctNodes"/>).</summary>
    public sealed class RealExpressionTooLargeException : InvalidOperationException
    {
        public int Nodes { get; }
        public int Limit { get; }
        public RealExpressionTooLargeException(int nodes, int limit)
            : base($"too large to compile: {nodes} distinct operations after shared parts are merged (limit {limit}). " +
                   "Simplify the expression, or name repeated parts with let.")
        { Nodes = nodes; Limit = limit; }
    }

    /// <summary>#2160 — several real expressions of the same variables (and optionally their
    /// Jacobian) compiled into ONE delegate that writes every output, with subexpressions shared
    /// across all of them. Outputs: the values in order, then (with the Jacobian) entry
    /// ∂f_i/∂x_j at <c>ValueCount + i * Variables.Count + j</c>.</summary>
    public sealed class RealSystemFunction
    {
        private readonly Action<double[], double[]> _eval;

        public IReadOnlyList<string> Variables { get; }
        public int ValueCount { get; }
        public bool HasJacobian { get; }
        public int OutputCount { get; }
        /// <summary>Distinct operations compiled (after sharing).</summary>
        public int DistinctNodes { get; }
        /// <summary>Operations in the outputs written out in full (what separate, unshared delegates would compile).</summary>
        public long TreeNodes { get; }

        private RealSystemFunction(IReadOnlyList<string> vars, int values, bool jac, IReadOnlyList<RNode> roots)
        {
            Variables = vars; ValueCount = values; HasJacobian = jac; OutputCount = roots.Count;
            TreeNodes = RCompiler.TreeSize(roots);
            _eval = RCompiler.CompileSystem(roots, out int distinct);
            DistinctNodes = distinct;
        }

        /// <summary>Compile <paramref name="values"/> (all over the same variables, in the same
        /// order). Throws <see cref="RealExpressionTooLargeException"/> past the budget.</summary>
        public static RealSystemFunction Compile(IReadOnlyList<RealExpression> values, bool jacobian = false)
        {
            if (values == null || values.Count == 0) throw new ArgumentException("No expressions to compile.", nameof(values));
            var vars = values[0].Variables;
            foreach (var e in values)
                if (!e.Variables.SequenceEqual(vars, StringComparer.Ordinal))
                    throw new ArgumentException("Every expression of a system must use the same variables, in the same order.", nameof(values));
            var roots = new List<RNode>(values.Count * (jacobian ? 1 + vars.Count : 1));
            foreach (var e in values) roots.Add(e.Root);
            if (jacobian)
                foreach (var e in values)
                    for (int j = 0; j < vars.Count; j++) roots.Add(new DCtx(j).D(e.Root));
            return new RealSystemFunction(vars, values.Count, jacobian, roots);
        }

        /// <summary>Write every output into <paramref name="outputs"/> (length ≥ <see cref="OutputCount"/>)
        /// from <paramref name="variables"/> (length ≥ <c>Variables.Count</c>). No allocation.</summary>
        public void Evaluate(double[] variables, double[] outputs) => _eval(variables, outputs);
    }
}
