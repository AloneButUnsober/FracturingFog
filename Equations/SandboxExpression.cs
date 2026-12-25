// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Models/SandboxExpression.cs
//
// Safe expression DSL for the Sandbox fractal type. Parses a user-supplied
// string into an AST that an interpreter evaluates per pixel. Unlike the
// Roslyn-backed UserEquationCalculator, this has no access to the BCL — only
// the operators, functions, and constants enumerated below. No file IO, no
// reflection, no P/Invoke, no allocation beyond AST + per-thread env array.
//
// Grammar (#1101: parsed by the shared EquationFrontEnd; this file supplies
// the 2D builder — slots, constants, functions — plus the AST and interpreter):
//   program  := block
//   block    := "return" expr ";"?                              ; block value
//             | "if" "(" expr ")" "return" expr ";"? block       ; guard -> ternary
//             | "if" "(" expr ")" IDENT "=" expr ";"? block      ; if-seed -> let
//             | (TYPE? IDENT "=" expr ";"?) block                ; decl/assign -> let
//             | expr ";"?                                        ; terminal expression
//   expr     := let_expr
//   let_expr := "let" IDENT "=" expr "in" expr | if_expr | ternary
//   if_expr  := "if" or_expr "then" expr "else" expr          ; #1085 CalcGen form
//             | "if" "(" expr ")" "then" expr "else" expr
//
// #1085 — `if <cond> then <a> else <b>` is the CalcGen DSL's conditional; it is
// sugar for `cond ? a : b`, so a DSL-tab equation runs on the interpreter (the
// poster / batch path) instead of failing to parse. Language version 1 read a
// comparison operand `abs(x)` in such a condition as |x|² (CalcGen's old
// meaning); since #1088 `abs` is |x| everywhere and saved sources were
// rewritten to `norm(x)` (ParseLegacy / EquationMigration).
//
// Statement blocks (#27 Phase 5b): a saved C# equation may be a sequence of
// statements — typed / `var` declarations, reassignments (`z = z*z + c;`), a
// leading `if (n==0) z = ...;` seed, an early `if (cond) return ...;` guard,
// and a final `return`. Each binding statement desugars to a `let` over the
// remaining block; reassignment shadows the prior binding; the terminal
// `return` / bare expression is the block's value. This is a front-end only:
// still no BCL, no loops, no side effects, no braces — the same pure,
// terminating evaluator runs, and assignment is let-binding, not mutation.
// TYPE is one of var/Complex/double/int/float/long/decimal (ignored — the
// value's own kind is what matters at runtime).
//   ternary  := or_expr ("?" expr ":" expr)?
//   or_expr  := and_expr ("||" and_expr)*
//   and_expr := not_expr ("&&" not_expr)*
//   not_expr := "!" not_expr | cmp_expr
//   cmp_expr := add_expr ((<|>|<=|>=|==|!=) add_expr)?
//   add_expr := mul_expr (("+"|"-") mul_expr)*
//   mul_expr := unary (("*"|"/") unary)*
//   unary    := ("-"|"+") unary | pow_expr     ; #1088: -z^2 = -(z^2)
//   pow_expr := primary ("^" unary)?           ; right-assoc
//   (Language version 1, before #1088: pow_expr := unary ("^" pow_expr)?, so
//   -z^2 was (-z)^2; ParseLegacy keeps that reading for EquationMigration.)
//   primary  := NUMBER | IDENT | IDENT "(" args ")" | "(" expr ")"
//
// Comments: `//` to end-of-line and `/* */` blocks are skipped (a lone `/`
// stays division).
//
// Built-in identifiers:
//   z, c, n               (input slots, refreshed per iteration)
//   prev                  (previous iterate z_{n-1}; 0 before the first step)
//   iter                  (iteration index as a real; alias of n — CalcGen parity)
//   pi, e, i              (constants; also accepted case-insensitively as
//                          PI / E / I so translated C# equations resolve)
// Functions:
//   sin cos tan sinh cosh tanh exp log sqrt sqr abs conj re im arg
//   norm                                      (|x|², squared magnitude; #1085)
//   asin acos atan asinh acosh atanh          (1-arg; complex outside real domain)
//   floor sign fract round ceil trunc         (1-arg; per-component)
//   fold                                      (1-arg; (|Re|,|Im|) burning-ship fold)
//   pow(z,w) atan2(y,x) min(a,b) max(a,b)     (2-arg)
//   mod(x,p)                                  (2-arg; centered per-component)
//   clamp(x,lo,hi)                            (3-arg; real-valued)
//   hash(x) hash(x,y) rand(seed)              (#2128; a real in [0, 1), SeededHash;
//                                              rand(seed) is hash(n, seed))

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace FracturingFog.Models
{
    public readonly struct SbxVal
    {
        public readonly bool IsReal;
        public readonly double R;
        public readonly double I;

        public SbxVal(double r) { IsReal = true; R = r; I = 0.0; }
        public SbxVal(double r, double i) { IsReal = false; R = r; I = i; }
        public SbxVal(Complex z) { IsReal = false; R = z.Real; I = z.Imaginary; }

        public Complex AsComplex() => new Complex(R, I);
        public double AsReal() => IsReal ? R : Math.Sqrt(R * R + I * I);
        public bool AsBool() => (IsReal ? R : Math.Sqrt(R * R + I * I)) != 0.0;

        public static SbxVal Real(double r) => new SbxVal(r);
        public static SbxVal Cx(double r, double i) => new SbxVal(r, i);
        public static SbxVal Cx(Complex z) => new SbxVal(z);

        public static SbxVal Add(SbxVal a, SbxVal b)
            => a.IsReal && b.IsReal ? Real(a.R + b.R) : new SbxVal(a.R + b.R, a.I + b.I);
        public static SbxVal Sub(SbxVal a, SbxVal b)
            => a.IsReal && b.IsReal ? Real(a.R - b.R) : new SbxVal(a.R - b.R, a.I - b.I);
        public static SbxVal Mul(SbxVal a, SbxVal b)
        {
            if (a.IsReal && b.IsReal) return Real(a.R * b.R);
            // (ar + ai i)(br + bi i) = (ar*br - ai*bi) + (ar*bi + ai*br) i
            return new SbxVal(a.R * b.R - a.I * b.I, a.R * b.I + a.I * b.R);
        }
        public static SbxVal Div(SbxVal a, SbxVal b)
        {
            if (a.IsReal && b.IsReal) return Real(a.R / b.R);
            double denom = b.R * b.R + b.I * b.I;
            if (denom == 0.0) return new SbxVal(double.PositiveInfinity, 0.0);
            return new SbxVal((a.R * b.R + a.I * b.I) / denom, (a.I * b.R - a.R * b.I) / denom);
        }
        public static SbxVal Neg(SbxVal a) => a.IsReal ? Real(-a.R) : new SbxVal(-a.R, -a.I);
        public static SbxVal Pow(SbxVal a, SbxVal b)
        {
            if (a.IsReal && b.IsReal) return Real(Math.Pow(a.R, b.R));
            return Cx(Complex.Pow(a.AsComplex(), b.AsComplex()));
        }
    }

    /// <summary>Forward-mode complex dual: a value paired with its derivative
    /// with respect to c (#545). Used to carry an EXACT dz/dc through the
    /// iteration instead of the finite-difference second trajectory. Only the
    /// holomorphic operator set implements <see cref="SbxNode.EvalD"/>; a tree
    /// that touches a non-holomorphic op (abs/conj/re/im/arg/ternary/…) is
    /// routed to the numeric Jacobian by <see cref="SandboxExpression.IsHolomorphic"/>.</summary>
    public readonly struct CxDual
    {
        public readonly Complex V;   // value
        public readonly Complex D;   // d/dc
        public CxDual(Complex v, Complex d) { V = v; D = d; }
        public static CxDual Const(Complex v) => new CxDual(v, Complex.Zero);

        /// <summary>a^b with d(a^b) = a^b · (b'·ln a + b·a'/a). At a = 0 with a
        /// constant real exponent b ≥ 1 that form is 0·∞ (NaN); the derivative
        /// is b·a^{b−1}·a' there — a' for b = 1, else 0 (#1242: critical points
        /// such as z = 0 of z^d + c).</summary>
        public static CxDual Pow(CxDual a, CxDual b)
        {
            Complex v = Complex.Pow(a.V, b.V);
            if (a.V == Complex.Zero && b.D == Complex.Zero && b.V.Imaginary == 0 && b.V.Real >= 1)
                return new CxDual(v, b.V.Real == 1 ? a.D : Complex.Zero);
            return new CxDual(v, v * (b.D * Complex.Log(a.V) + b.V * a.D / a.V));
        }
    }

    public abstract class SbxNode
    {
        public abstract SbxVal Eval(SbxVal[] env);

        /// <summary>Forward-mode dual evaluation (#545). Overridden only by the
        /// holomorphic node/op set; the base throws so an accidental
        /// non-holomorphic node (which <see cref="SandboxExpression.IsHolomorphic"/>
        /// should have screened out) fails loud rather than returning a bogus
        /// derivative.</summary>
        public virtual CxDual EvalD(CxDual[] env)
            => throw new NotSupportedException("non-holomorphic node has no analytic derivative");

        /// <summary>True when the whole subtree is complex-differentiable
        /// (holomorphic) so <see cref="EvalD"/> is exact end to end.</summary>
        public abstract bool IsHolo { get; }
    }

    public sealed class SbxConst : SbxNode
    {
        public readonly SbxVal V;
        public SbxConst(SbxVal v) { V = v; }
        public override SbxVal Eval(SbxVal[] env) => V;
        public override CxDual EvalD(CxDual[] env) => CxDual.Const(V.AsComplex());
        public override bool IsHolo => true;
    }

    public sealed class SbxSlot : SbxNode
    {
        public readonly int Slot;
        public SbxSlot(int s) { Slot = s; }
        public override SbxVal Eval(SbxVal[] env) => env[Slot];
        public override CxDual EvalD(CxDual[] env) => env[Slot];
        public override bool IsHolo => true;
    }

    public sealed class SbxLet : SbxNode
    {
        public readonly int Slot;
        public readonly SbxNode Value;
        public readonly SbxNode Body;
        public SbxLet(int slot, SbxNode value, SbxNode body) { Slot = slot; Value = value; Body = body; }
        public override SbxVal Eval(SbxVal[] env)
        {
            env[Slot] = Value.Eval(env);
            return Body.Eval(env);
        }
        public override CxDual EvalD(CxDual[] env)
        {
            env[Slot] = Value.EvalD(env);
            return Body.EvalD(env);
        }
        public override bool IsHolo => Value.IsHolo && Body.IsHolo;
    }

    public sealed class SbxUnary : SbxNode
    {
        public readonly char Op; // '-' or '!'
        public readonly SbxNode A;
        public SbxUnary(char op, SbxNode a) { Op = op; A = a; }
        public override SbxVal Eval(SbxVal[] env)
        {
            var v = A.Eval(env);
            return Op == '-' ? SbxVal.Neg(v) : SbxVal.Real(v.AsBool() ? 0.0 : 1.0);
        }
        public override CxDual EvalD(CxDual[] env)
        {
            // Only unary minus is holomorphic; '!' is screened out by IsHolo.
            var a = A.EvalD(env);
            return new CxDual(-a.V, -a.D);
        }
        public override bool IsHolo => Op == '-' && A.IsHolo;
    }

    public sealed class SbxBinary : SbxNode
    {
        public readonly string Op;
        public readonly SbxNode A, B;
        public SbxBinary(string op, SbxNode a, SbxNode b) { Op = op; A = a; B = b; }
        public override SbxVal Eval(SbxVal[] env)
        {
            // Short-circuit logical ops.
            if (Op == "&&") return SbxVal.Real(A.Eval(env).AsBool() && B.Eval(env).AsBool() ? 1.0 : 0.0);
            if (Op == "||") return SbxVal.Real(A.Eval(env).AsBool() || B.Eval(env).AsBool() ? 1.0 : 0.0);

            var a = A.Eval(env);
            var b = B.Eval(env);
            return Op switch
            {
                "+"  => SbxVal.Add(a, b),
                "-"  => SbxVal.Sub(a, b),
                "*"  => SbxVal.Mul(a, b),
                "/"  => SbxVal.Div(a, b),
                "^"  => SbxVal.Pow(a, b),
                "<"  => SbxVal.Real(a.AsReal() <  b.AsReal() ? 1.0 : 0.0),
                ">"  => SbxVal.Real(a.AsReal() >  b.AsReal() ? 1.0 : 0.0),
                "<=" => SbxVal.Real(a.AsReal() <= b.AsReal() ? 1.0 : 0.0),
                ">=" => SbxVal.Real(a.AsReal() >= b.AsReal() ? 1.0 : 0.0),
                "==" => SbxVal.Real(a.AsReal() == b.AsReal() ? 1.0 : 0.0),
                "!=" => SbxVal.Real(a.AsReal() != b.AsReal() ? 1.0 : 0.0),
                _    => throw new InvalidOperationException("Unknown op " + Op)
            };
        }

        public override CxDual EvalD(CxDual[] env)
        {
            // Only the holomorphic arithmetic ops reach here (IsHolo screens
            // out comparisons / logicals).
            var a = A.EvalD(env);
            var b = B.EvalD(env);
            switch (Op)
            {
                case "+": return new CxDual(a.V + b.V, a.D + b.D);
                case "-": return new CxDual(a.V - b.V, a.D - b.D);
                case "*": return new CxDual(a.V * b.V, a.D * b.V + a.V * b.D);  // product rule
                case "/":
                {
                    Complex v = a.V / b.V;
                    return new CxDual(v, (a.D * b.V - a.V * b.D) / (b.V * b.V));  // quotient rule
                }
                case "^": return CxDual.Pow(a, b);
                default: throw new NotSupportedException("non-holomorphic op '" + Op + "'");
            }
        }

        public override bool IsHolo =>
            (Op == "+" || Op == "-" || Op == "*" || Op == "/" || Op == "^")
            && A.IsHolo && B.IsHolo;
    }

    public sealed class SbxTernary : SbxNode
    {
        public readonly SbxNode Cond, Then, Else;
        public SbxTernary(SbxNode c, SbxNode t, SbxNode e) { Cond = c; Then = t; Else = e; }
        public override SbxVal Eval(SbxVal[] env) => Cond.Eval(env).AsBool() ? Then.Eval(env) : Else.Eval(env);
        // Data-dependent branch: derivative is discontinuous at the boundary
        // locus, so the analytic path declines it and the numeric Jacobian runs.
        public override bool IsHolo => false;
    }

    public sealed class SbxCall : SbxNode
    {
        public readonly string Name;
        public readonly SbxNode[] Args;
        public SbxCall(string name, SbxNode[] args) { Name = name; Args = args; }

        public override SbxVal Eval(SbxVal[] env)
        {
            // Multi-arg functions first (evaluate their own args).
            switch (Name)
            {
                case "pow":   return SbxVal.Pow(Args[0].Eval(env), Args[1].Eval(env));
                case "hash":  return SbxVal.Real(Hash(Args, env));   // #2128
                // atan2/min/max/clamp are real-valued: operands projected via
                // AsReal (signed value if real, magnitude if complex) — mirrors
                // the 3D bulb DSL's min/max/clamp semantics.
                case "atan2": return SbxVal.Real(Math.Atan2(Args[0].Eval(env).AsReal(), Args[1].Eval(env).AsReal()));
                case "min":   return SbxVal.Real(Math.Min(Args[0].Eval(env).AsReal(), Args[1].Eval(env).AsReal()));
                case "max":   return SbxVal.Real(Math.Max(Args[0].Eval(env).AsReal(), Args[1].Eval(env).AsReal()));
                case "clamp": return SbxVal.Real(Math.Clamp(Args[0].Eval(env).AsReal(), Args[1].Eval(env).AsReal(), Args[2].Eval(env).AsReal()));
                // mod: centered per-component modulo (matches Vec3.Mod's
                // x - p*floor(x/p + 0.5)); period from the 2nd operand's AsReal.
                case "mod":
                {
                    var m = Args[0].Eval(env);
                    double p = Args[1].Eval(env).AsReal();
                    if (m.IsReal) return SbxVal.Real(CenteredMod(m.R, p));
                    return new SbxVal(CenteredMod(m.R, p), CenteredMod(m.I, p));
                }
            }

            var x = Args[0].Eval(env);
            switch (Name)
            {
                case "sin":  return x.IsReal ? SbxVal.Real(Math.Sin(x.R))   : SbxVal.Cx(Complex.Sin(x.AsComplex()));
                case "cos":  return x.IsReal ? SbxVal.Real(Math.Cos(x.R))   : SbxVal.Cx(Complex.Cos(x.AsComplex()));
                case "tan":  return x.IsReal ? SbxVal.Real(Math.Tan(x.R))   : SbxVal.Cx(Complex.Tan(x.AsComplex()));
                case "sinh": return x.IsReal ? SbxVal.Real(Math.Sinh(x.R))  : SbxVal.Cx(Complex.Sinh(x.AsComplex()));
                case "cosh": return x.IsReal ? SbxVal.Real(Math.Cosh(x.R))  : SbxVal.Cx(Complex.Cosh(x.AsComplex()));
                case "tanh": return x.IsReal ? SbxVal.Real(Math.Tanh(x.R))  : SbxVal.Cx(Complex.Tanh(x.AsComplex()));
                case "exp":  return x.IsReal ? SbxVal.Real(Math.Exp(x.R))  : SbxVal.Cx(Complex.Exp(x.AsComplex()));
                case "log":  return x.IsReal && x.R > 0
                                ? SbxVal.Real(Math.Log(x.R))
                                : SbxVal.Cx(Complex.Log(x.AsComplex()));
                case "sqrt": return x.IsReal && x.R >= 0
                                ? SbxVal.Real(Math.Sqrt(x.R))
                                : SbxVal.Cx(Complex.Sqrt(x.AsComplex()));
                // #27 Phase 5a — sqr(x) = x² (the CalcGen DSL has this; the live
                // interpreter did not). Complex square (a+bi)² = (a²−b², 2ab).
                case "sqr":  return x.IsReal
                                ? SbxVal.Real(x.R * x.R)
                                : SbxVal.Cx(x.R * x.R - x.I * x.I, 2.0 * x.R * x.I);
                // Inverse trig / hyperbolic: real result inside the principal
                // real domain, complex continuation outside it.
                case "asin":  return x.IsReal && x.R >= -1 && x.R <= 1 ? SbxVal.Real(Math.Asin(x.R)) : SbxVal.Cx(Complex.Asin(x.AsComplex()));
                case "acos":  return x.IsReal && x.R >= -1 && x.R <= 1 ? SbxVal.Real(Math.Acos(x.R)) : SbxVal.Cx(Complex.Acos(x.AsComplex()));
                case "atan":  return x.IsReal ? SbxVal.Real(Math.Atan(x.R)) : SbxVal.Cx(Complex.Atan(x.AsComplex()));
                case "asinh": return x.IsReal ? SbxVal.Real(Math.Asinh(x.R)) : SbxVal.Cx(ComplexAsinh(x.AsComplex()));
                case "acosh": return x.IsReal && x.R >= 1 ? SbxVal.Real(Math.Acosh(x.R)) : SbxVal.Cx(ComplexAcosh(x.AsComplex()));
                case "atanh": return x.IsReal && x.R > -1 && x.R < 1 ? SbxVal.Real(Math.Atanh(x.R)) : SbxVal.Cx(ComplexAtanh(x.AsComplex()));
                case "abs":  return SbxVal.Real(x.IsReal ? Math.Abs(x.R) : Math.Sqrt(x.R * x.R + x.I * x.I));
                // #1085 — squared magnitude |x|² (a condition `abs` meant this before #1088).
                case "norm": return SbxVal.Real(x.IsReal ? x.R * x.R : x.R * x.R + x.I * x.I);
                case "conj": return x.IsReal ? x : new SbxVal(x.R, -x.I);
                case "re":   return SbxVal.Real(x.R);
                case "im":   return SbxVal.Real(x.IsReal ? 0.0 : x.I);
                case "arg":  return SbxVal.Real(x.IsReal ? (x.R < 0 ? Math.PI : 0.0) : Math.Atan2(x.I, x.R));
                // Per-component (reduce to scalar when real).
                case "floor": return x.IsReal ? SbxVal.Real(Math.Floor(x.R)) : new SbxVal(Math.Floor(x.R), Math.Floor(x.I));
                case "sign":  return x.IsReal ? SbxVal.Real(Math.Sign(x.R)) : new SbxVal(Math.Sign(x.R), Math.Sign(x.I));
                // #27 Phase 5a — CalcGen parity + fractal-useful per-component fns.
                // fold = (|Re|, |Im|), the burning-ship abs-fold (matches CalcGen).
                case "fold":  return x.IsReal ? SbxVal.Real(Math.Abs(x.R)) : new SbxVal(Math.Abs(x.R), Math.Abs(x.I));
                // fract = x - floor(x) (domain warping / tiling / Kali-style maps).
                case "fract": return x.IsReal ? SbxVal.Real(x.R - Math.Floor(x.R)) : new SbxVal(x.R - Math.Floor(x.R), x.I - Math.Floor(x.I));
                case "round": return x.IsReal ? SbxVal.Real(Math.Round(x.R)) : new SbxVal(Math.Round(x.R), Math.Round(x.I));
                case "ceil":  return x.IsReal ? SbxVal.Real(Math.Ceiling(x.R)) : new SbxVal(Math.Ceiling(x.R), Math.Ceiling(x.I));
                case "trunc": return x.IsReal ? SbxVal.Real(Math.Truncate(x.R)) : new SbxVal(Math.Truncate(x.R), Math.Truncate(x.I));
                default:     throw new InvalidOperationException("Unknown function " + Name);
            }
        }

        // ── #2128: hash ──────────────────────────────────────────────

        /// <summary>#2128 — the arguments of a <c>hash</c> that reads no z, c or prev, with their let names
        /// replaced by what they stand for; null for any other call. Such a hash is one number per step for
        /// every pixel: its derivative is 0, and the equation stays holomorphic.</summary>
        public SbxNode[]? StepArgs { get; internal set; }

        /// <summary>#2129 — the run and the random seed a <c>hash</c> draws with (<see cref="SandboxExpression.WithRun"/>).</summary>
        public uint Run { get; internal init; }
        /// <summary>#2129 — see <see cref="Run"/>.</summary>
        public uint Seed { get; internal init; }

        /// <summary>#2129 — a <c>hash</c> whose number depends on the run: any but one of constants alone, which
        /// is a constant (CalcGen folds it).</summary>
        public bool Draws => Name == "hash" && !(StepArgs != null && !Array.Exists(StepArgs, SandboxExpression.ReadsStep));

        [ThreadStatic] private static SbxVal[]? t_stepEnv;

        /// <summary>The value of a hash with <see cref="StepArgs"/> at step <paramref name="n"/>. The
        /// derivative and scaled paths use it too: another order of rounding in an argument would draw
        /// another number.</summary>
        public double StepHash(double n)
        {
            var env = t_stepEnv ??= new SbxVal[SandboxExpression.ReservedSlots];
            env[SandboxExpression.SlotN] = env[SandboxExpression.SlotIter] = SbxVal.Real(n);
            return Hash(StepArgs!, env);
        }

        private double Hash(SbxNode[] args, SbxVal[] env)
        {
            var x = args[0].Eval(env);
            return Draw(x.AsComplex(), args.Length == 1 ? null : args[1].Eval(env).AsComplex());
        }

        /// <summary>#2129 — the number of these argument values in this node's run.</summary>
        internal double Draw(Complex x, Complex? y) => y is { } b
            ? SeededHash.Draw(Run, Seed, x.Real, x.Imaginary, b.Real, b.Imaginary)
            : SeededHash.Draw(Run, Seed, x.Real, x.Imaginary);

        // #545 — holomorphic single-argument functions whose analytic derivative
        // EvalD implements. Everything else (abs/conj/re/im/arg/floor/sign/fold/
        // fract/round/ceil/trunc/min/max/clamp/atan2/mod) is non-holomorphic and
        // routes to the numeric Jacobian via IsHolo.
        private static readonly System.Collections.Generic.HashSet<string> HoloUnary = new(StringComparer.Ordinal)
        {
            "sin","cos","tan","sinh","cosh","tanh","exp","log","sqrt","sqr",
            "asin","acos","atan","asinh","acosh","atanh",
        };

        public override CxDual EvalD(CxDual[] env)
        {
            // pow(a,b) is the only holomorphic multi-arg fn.
            if (Name == "pow")
            {
                return CxDual.Pow(Args[0].EvalD(env), Args[1].EvalD(env));
            }
            if (Name == "hash" && StepArgs != null) return CxDual.Const(StepHash(env[SandboxExpression.SlotN].V.Real));

            return Unary(Args[0].EvalD(env));
        }

        /// <summary>#2127 — a one-argument holomorphic function and its slope at <paramref name="u"/>.</summary>
        internal CxDual EvalDAt(Complex u) => Unary(new CxDual(u, Complex.One));

        private CxDual Unary(CxDual u)
        {
            Complex v, d;
            switch (Name)
            {
                case "sin":  v = Complex.Sin(u.V);  d = Complex.Cos(u.V) * u.D; break;
                case "cos":  v = Complex.Cos(u.V);  d = -Complex.Sin(u.V) * u.D; break;
                case "tan":  { var c = Complex.Cos(u.V); v = Complex.Tan(u.V); d = u.D / (c * c); break; }
                case "sinh": v = Complex.Sinh(u.V); d = Complex.Cosh(u.V) * u.D; break;
                case "cosh": v = Complex.Cosh(u.V); d = Complex.Sinh(u.V) * u.D; break;
                case "tanh": { var ch = Complex.Cosh(u.V); v = Complex.Tanh(u.V); d = u.D / (ch * ch); break; }
                case "exp":  v = Complex.Exp(u.V);  d = v * u.D; break;
                case "log":  v = Complex.Log(u.V);  d = u.D / u.V; break;
                case "sqrt": v = Complex.Sqrt(u.V); d = u.D / (2.0 * v); break;
                case "sqr":  v = u.V * u.V;         d = 2.0 * u.V * u.D; break;
                case "asin": v = Complex.Asin(u.V); d = u.D / Complex.Sqrt(Complex.One - u.V * u.V); break;
                case "acos": v = Complex.Acos(u.V); d = -u.D / Complex.Sqrt(Complex.One - u.V * u.V); break;
                case "atan": v = Complex.Atan(u.V); d = u.D / (Complex.One + u.V * u.V); break;
                case "asinh": v = ComplexAsinh(u.V); d = u.D / Complex.Sqrt(u.V * u.V + Complex.One); break;
                case "acosh": v = ComplexAcosh(u.V); d = u.D / Complex.Sqrt(u.V * u.V - Complex.One); break;
                case "atanh": v = ComplexAtanh(u.V); d = u.D / (Complex.One - u.V * u.V); break;
                default: throw new NotSupportedException("non-holomorphic function '" + Name + "'");
            }
            return new CxDual(v, d);
        }

        public override bool IsHolo =>
            Name == "pow"
                ? Args.Length == 2 && Args[0].IsHolo && Args[1].IsHolo
                : Name == "hash" ? StepArgs != null
                : HoloUnary.Contains(Name) && Args.Length == 1 && Args[0].IsHolo;

        // x - p*floor(x/p + 0.5): centered modulo into [-p/2, p/2). Matches
        // Vec3.Mod so the 2D and 3D DSLs share one 'mod' meaning.
        private static double CenteredMod(double x, double p)
            => p == 0.0 ? x : x - p * Math.Floor(x / p + 0.5);

        // Complex inverse-hyperbolic continuations (no BCL Complex.Asinh etc.).
        private static Complex ComplexAsinh(Complex z) => Complex.Log(z + Complex.Sqrt(z * z + Complex.One));
        private static Complex ComplexAcosh(Complex z) => Complex.Log(z + Complex.Sqrt(z * z - Complex.One));
        private static Complex ComplexAtanh(Complex z) => 0.5 * Complex.Log((Complex.One + z) / (Complex.One - z));
    }

    /// <summary>Parsed Sandbox expression that can be evaluated per pixel.</summary>
    public sealed class SandboxExpression
    {
        public SbxNode Root { get; }
        public int EnvSize { get; }

        // Slots 0..4 reserved: z, c, n, prev, iter.
        public const int SlotZ = 0;
        public const int SlotC = 1;
        public const int SlotN = 2;
        // #543 — CalcGen-parity slots. prev = previous iterate z_{n-1} (0 before
        // the first step, matching CalcGen's `pr = 0` init). iter = iteration
        // index as a real, an alias of `n` kept so equations authored against the
        // CalcGen DSL (which spells the counter `iter`) parse unchanged here.
        public const int SlotPrev = 3;
        public const int SlotIter = 4;
        public const int ReservedSlots = 5;

        /// <summary>#1086 — the language's built-in identifiers (input slots and
        /// constants). Statement / let locals are added per source.</summary>
        public static readonly IReadOnlyList<string> BuiltInIdentifiers =
            new[] { "z", "c", "n", "prev", "iter", "pi", "e", "i" };

        /// <summary>#1086 — every built-in function, lower-case.</summary>
        public static readonly IReadOnlyList<string> FunctionNames = new[]
        {
            "sin", "cos", "tan", "sinh", "cosh", "tanh", "exp", "log", "sqrt", "sqr",
            "abs", "norm", "conj", "re", "im", "arg",
            "asin", "acos", "atan", "asinh", "acosh", "atanh",
            "floor", "sign", "fold", "fract", "round", "ceil", "trunc",
            "pow", "atan2", "min", "max", "mod", "clamp", "hash", "rand",
        };

        /// <summary>#1086 — argument count of a built-in function (lower-case
        /// name), or -1 when the name is not a function. The largest count, where
        /// a function takes fewer as well (<see cref="FunctionMinArity"/>).</summary>
        public static int FunctionArity(string name) => name switch
        {
            "sin" or "cos" or "tan" or "sinh" or "cosh" or "tanh"
                or "exp" or "log" or "sqrt" or "sqr"
                or "abs" or "norm" or "conj" or "re" or "im" or "arg"
                or "asin" or "acos" or "atan"
                or "asinh" or "acosh" or "atanh"
                or "floor" or "sign" or "fold" or "fract"
                or "round" or "ceil" or "trunc" or "rand" => 1,
            "pow" or "atan2" or "min" or "max" or "mod" or "hash" => 2,
            "clamp" => 3,
            _ => -1
        };

        /// <summary>#2128 — the smallest argument count: <c>hash</c> takes one or two.</summary>
        public static int FunctionMinArity(string name) => name == "hash" ? 1 : FunctionArity(name);

        /// <summary>#2128 — the message for a wrong argument count, or null when <paramref name="count"/> is right.</summary>
        internal static string? ArityError(string lname, int count)
        {
            int max = FunctionArity(lname), min = FunctionMinArity(lname);
            if (count >= min && count <= max) return null;
            return $"takes {(min == max ? $"{max}" : $"{min} or {max}")} arg(s), got {count}.";
        }

        private SandboxExpression(SbxNode root, int envSize)
        {
            Root = root; EnvSize = envSize;
            MarkStepHashes(root, new Dictionary<int, SbxNode?>());
        }

        // #2128 — sets SbxCall.StepArgs. Returns the node with its lets inlined when it reads no z, c or prev
        // (a value of the step number only), else null.
        private static SbxNode? MarkStepHashes(SbxNode node, Dictionary<int, SbxNode?> lets)
        {
            switch (node)
            {
                case SbxConst: return node;
                case SbxSlot s:
                    if (s.Slot is SlotN or SlotIter) return s;
                    return s.Slot >= ReservedSlots && lets.TryGetValue(s.Slot, out var v) ? v : null;
                case SbxLet l:
                    lets[l.Slot] = MarkStepHashes(l.Value, lets);
                    return MarkStepHashes(l.Body, lets);
                case SbxUnary u:
                    return MarkStepHashes(u.A, lets) is { } a ? new SbxUnary(u.Op, a) : null;
                case SbxBinary b:
                {
                    var p = MarkStepHashes(b.A, lets); var q = MarkStepHashes(b.B, lets);
                    return p != null && q != null ? new SbxBinary(b.Op, p, q) : null;
                }
                case SbxTernary t:
                {
                    var p = MarkStepHashes(t.Cond, lets); var q = MarkStepHashes(t.Then, lets); var r = MarkStepHashes(t.Else, lets);
                    return p != null && q != null && r != null ? new SbxTernary(p, q, r) : null;
                }
                case SbxCall f:
                {
                    var args = new SbxNode[f.Args.Length];
                    bool all = true;
                    for (int i = 0; i < args.Length; i++)
                        if (MarkStepHashes(f.Args[i], lets) is { } g) args[i] = g; else all = false;
                    if (!all) return null;
                    if (f.Name == "hash") f.StepArgs = args;
                    return new SbxCall(f.Name, args) { StepArgs = f.StepArgs, Run = f.Run, Seed = f.Seed };
                }
                default: return null;
            }
        }

        // ── #2129: runs ─────────────────────────────────────────────

        internal static bool ReadsStep(SbxNode n) => Reads(n, SlotN) || Reads(n, SlotIter);

        /// <summary>#2129 — the expression draws random numbers: it has a <c>hash</c> or <c>rand</c> of
        /// something that changes with the pixel, the step or the orbit.</summary>
        public bool DrawsNumbers => Any(Root, n => n is SbxCall { Draws: true });

        /// <summary>#2129 — the expression with the numbers of run <paramref name="run"/> and the random seed
        /// <paramref name="seed"/>. Run 0 with seed 0 is the expression as parsed. A copy: this one stays as it
        /// is, so frames on other threads may use it.</summary>
        public SandboxExpression WithRun(uint run, uint seed)
            => DrawsNumbers ? new SandboxExpression(Rerun(Root, run, seed), EnvSize) : this;

        private static SbxNode Rerun(SbxNode n, uint run, uint seed)
        {
            SbxNode R(SbxNode x) => Rerun(x, run, seed);
            return n switch
            {
                SbxLet l => new SbxLet(l.Slot, R(l.Value), R(l.Body)),
                SbxUnary u => new SbxUnary(u.Op, R(u.A)),
                SbxBinary b => new SbxBinary(b.Op, R(b.A), R(b.B)),
                SbxTernary t => new SbxTernary(R(t.Cond), R(t.Then), R(t.Else)),
                SbxCall c => c.Draws ? new SbxCall(c.Name, Array.ConvertAll(c.Args, R)) { Run = run, Seed = seed }
                                     : new SbxCall(c.Name, Array.ConvertAll(c.Args, R)),
                _ => n,
            };
        }

        private static bool Any(SbxNode n, Predicate<SbxNode> test) => test(n) || n switch
        {
            SbxLet l => Any(l.Value, test) || Any(l.Body, test),
            SbxUnary u => Any(u.A, test),
            SbxBinary b => Any(b.A, test) || Any(b.B, test),
            SbxTernary t => Any(t.Cond, test) || Any(t.Then, test) || Any(t.Else, test),
            SbxCall c => Array.Exists(c.Args, a => Any(a, test)),
            _ => false,
        };

        public static SandboxExpression Parse(string source)
        {
            var (root, envSize) = ParseWith(source, legacy: false, edits: null);
            return new SandboxExpression(root, envSize);
        }

        /// <summary>#1088 — parse with the PRE-#1088 (language version 1) rules:
        /// unary minus binds tighter than <c>^</c> (<c>-x^y</c> = <c>(-x)^y</c>),
        /// and a comparison operand that is directly <c>abs(x)</c> inside an
        /// <c>if … then</c> condition means |x|². When <paramref name="edits"/> is
        /// given, it collects the text edits that make the source mean the same
        /// thing under the current rules (EquationMigration applies them).</summary>
        public static SandboxExpression ParseLegacy(string source, List<(int Pos, int Len, string Text)>? edits = null)
        {
            var (root, envSize) = ParseWith(source, legacy: true, edits: edits);
            return new SandboxExpression(root, envSize);
        }

        public SbxVal[] NewEnv() => new SbxVal[EnvSize];

        /// <summary>#1979 — true when the expression reads the iteration number (<c>n</c> or <c>iter</c>): the
        /// step is then not a function of the orbit's state, and a repeated state proves no cycle.</summary>
        public bool ReadsIteration => Reads(Root, SlotN) || Reads(Root, SlotIter);

        /// <summary>#1979 — true when the expression reads <c>prev</c>: the orbit's state is (z, prev).</summary>
        public bool ReadsPrev => Reads(Root, SlotPrev);

        private static bool Reads(SbxNode n, int slot) => n switch
        {
            SbxSlot s => s.Slot == slot,
            SbxLet l => Reads(l.Value, slot) || Reads(l.Body, slot),
            SbxUnary u => Reads(u.A, slot),
            SbxBinary b => Reads(b.A, slot) || Reads(b.B, slot),
            SbxTernary t => Reads(t.Cond, slot) || Reads(t.Then, slot) || Reads(t.Else, slot),
            SbxCall c => System.Array.Exists(c.Args, a => Reads(a, slot)),
            SbxConst => false,
            _ => true,   // an unknown node: assume it reads everything
        };

        /// <summary>Evaluate with the given z, c, iteration; env must come from
        /// <see cref="NewEnv"/>. <paramref name="prev"/> is the previous iterate
        /// z_{n-1}, bound to the <c>prev</c> slot (#543); it defaults to 0 so
        /// callers that don't track it stay source-compatible and equations that
        /// don't reference <c>prev</c> are unaffected.</summary>
        public Complex EvalStep(Complex z, Complex c, int n, SbxVal[] env, Complex prev = default)
        {
            env[SlotZ] = SbxVal.Cx(z);
            env[SlotC] = SbxVal.Cx(c);
            env[SlotN] = SbxVal.Real(n);
            env[SlotPrev] = SbxVal.Cx(prev);   // #543
            env[SlotIter] = SbxVal.Real(n);    // #543 — iter is an alias of n
            return Root.Eval(env).AsComplex();
        }

        /// <summary>True when the whole expression is holomorphic, so the exact
        /// forward-mode derivative (<see cref="EvalStepD"/>) is available (#545).
        /// A tree touching any non-holomorphic op (abs/conj/re/im/arg/ternary/…)
        /// returns false and the caller keeps the finite-difference Jacobian.</summary>
        public bool IsHolomorphic => Root.IsHolo;

        public CxDual[] NewDualEnv() => new CxDual[EnvSize];

        /// <summary>Forward-mode dual step (#545): given the current iterate
        /// <paramref name="z"/> and its derivative <paramref name="dz"/> = dz/dc,
        /// return the next iterate and its EXACT derivative. c seeds dc = 1,
        /// prev carries <paramref name="dprev"/> = dz_{n-1}/dc, and n/iter are
        /// constants (d = 0). Only valid when <see cref="IsHolomorphic"/>.</summary>
        public (Complex z, Complex dz) EvalStepD(
            Complex z, Complex dz, Complex c, int n, CxDual[] denv,
            Complex prev = default, Complex dprev = default)
        {
            denv[SlotZ] = new CxDual(z, dz);
            denv[SlotC] = new CxDual(c, Complex.One);
            denv[SlotN] = CxDual.Const(n);
            denv[SlotPrev] = new CxDual(prev, dprev);
            denv[SlotIter] = CxDual.Const(n);
            var r = Root.EvalD(denv);
            return (r.V, r.D);
        }

        /// <summary>#1242 — the step and its exact partial derivative ∂f/∂z at
        /// fixed c (z seeds 1, c / prev / n are constants). Only valid when
        /// <see cref="IsHolomorphic"/>.</summary>
        public (Complex f, Complex dfdz) EvalStepDz(Complex z, Complex c, int n, CxDual[] denv, Complex prev = default)
        {
            denv[SlotZ] = new CxDual(z, Complex.One);
            denv[SlotC] = CxDual.Const(c);
            denv[SlotN] = CxDual.Const(n);
            denv[SlotPrev] = CxDual.Const(prev);
            denv[SlotIter] = CxDual.Const(n);
            var r = Root.EvalD(denv);
            return (r.V, r.D);
        }

        /// <summary>#1984 — the step's directional derivative at fixed c along the tangent
        /// (<paramref name="dz"/>, <paramref name="dprev"/>) of (z, prev): ∂f/∂z·dz + ∂f/∂prev·dprev
        /// (c, n constant). Only valid when <see cref="IsHolomorphic"/>.</summary>
        public (Complex f, Complex df) EvalStepTangent(Complex z, Complex dz, Complex c, int n, CxDual[] denv,
                                                       Complex prev, Complex dprev)
        {
            denv[SlotZ] = new CxDual(z, dz);
            denv[SlotC] = CxDual.Const(c);
            denv[SlotN] = CxDual.Const(n);
            denv[SlotPrev] = new CxDual(prev, dprev);
            denv[SlotIter] = CxDual.Const(n);
            var r = Root.EvalD(denv);
            return (r.V, r.D);
        }

        // ── Parser ────────────────────────────────────────────────────────────
        // #1101 — the syntax lives in EquationFrontEnd (shared with the User Bulb
        // 3D language); this builder supplies the 2D language: complex values,
        // the input slots, constants, functions and the version-1 condition rule.

        private static readonly EquationSyntax Syntax = new(
            AllowMembers: false,
            TypeKeywords: new HashSet<string>(StringComparer.Ordinal) { "var", "Complex", "double", "int", "float", "long", "decimal" },
            NonAssignableWords: new HashSet<string>(StringComparer.Ordinal) { "let", "in", "return", "if" });

        private static (SbxNode Root, int EnvSize) ParseWith(string source, bool legacy, List<(int Pos, int Len, string Text)>? edits)
        {
            var b = new Builder(source ?? string.Empty, legacy);
            var root = new EquationFrontEnd<SbxNode>(source ?? string.Empty, b, Syntax, legacy, edits).ParseProgram();
            return (root, b.EnvSize);
        }

        private sealed class Builder : IEquationBuilder<SbxNode>
        {
            private readonly string _src;
            private readonly bool _legacy;
            private readonly Dictionary<string, int> _scope = new(StringComparer.Ordinal);
            // #1088 — call positions for the version-1 condition `abs` → `norm` edit.
            private readonly Dictionary<SbxNode, int> _callStart = new(ReferenceEqualityComparer.Instance);
            public int EnvSize;

            public Builder(string src, bool legacy)
            {
                _src = src;
                _legacy = legacy;
                _scope["z"] = SlotZ;
                _scope["c"] = SlotC;
                _scope["n"] = SlotN;
                _scope["prev"] = SlotPrev;   // #543
                _scope["iter"] = SlotIter;   // #543
                EnvSize = ReservedSlots;
            }

            private string At(int pos) => EquationSyntax.At(_src, pos);

            public Exception Error(string message, int position, int length = 1) => new FormatException(message);

            public SbxNode Number(double value) => new SbxConst(SbxVal.Real(value));

            public SbxNode Identifier(string name, int position)
            {
                // Scope wins over the built-in constants so a statement-block local
                // named `e`/`i`/`pi` (#27 Phase 5b) shadows the constant, as in C#.
                if (_scope.TryGetValue(name, out int slot)) return new SbxSlot(slot);
                if (name == "pi") return new SbxConst(SbxVal.Real(Math.PI));
                if (name == "e")  return new SbxConst(SbxVal.Real(Math.E));
                if (name == "i")  return new SbxConst(SbxVal.Cx(0.0, 1.0));
                // #27 Phase 5a — the C# Math spellings `E` / `PI` (and any case
                // variant of the constants), after scope.
                switch (name.ToLowerInvariant())
                {
                    case "pi": return new SbxConst(SbxVal.Real(Math.PI));
                    case "e":  return new SbxConst(SbxVal.Real(Math.E));
                    case "i":  return new SbxConst(SbxVal.Cx(0.0, 1.0));
                }
                throw new FormatException(
                    $"Unknown identifier '{name}' at {At(position)}.{EquationSyntax.DidYouMean(name, IdentifierCandidates())}");
            }

            private IEnumerable<string> IdentifierCandidates()
            {
                foreach (var b in BuiltInIdentifiers) yield return b;
                foreach (var k in _scope.Keys) yield return k;
                foreach (var f in FunctionNames) yield return f;
            }

            public SbxNode Call(string name, int nameStart, IReadOnlyList<SbxNode> args)
            {
                string lname = name.ToLowerInvariant();
                int expected = FunctionArity(lname);
                if (expected < 0)
                    throw new FormatException(
                        $"Unknown function '{name}' at {At(nameStart)}.{EquationSyntax.DidYouMean(lname, FunctionNames)}");
                if (ArityError(lname, args.Count) is { } wrong)
                    throw new FormatException($"Function '{name}' at {At(nameStart)} {wrong}");
                // #2128 — rand(seed) is hash(n, seed), whatever a local named n holds.
                var call = lname == "rand"
                    ? new SbxCall("hash", new[] { new SbxSlot(SlotN), args[0] })
                    : new SbxCall(lname, System.Linq.Enumerable.ToArray(args));
                if (_legacy) _callStart[call] = nameStart;   // #1088 — migration edit positions
                return call;
            }

            public SbxNode Unary(char op, SbxNode operand) => new SbxUnary(op, operand);
            public SbxNode Binary(string op, SbxNode a, SbxNode b) => new SbxBinary(op, a, b);
            public SbxNode Ternary(SbxNode cond, SbxNode then, SbxNode otherwise) => new SbxTernary(cond, then, otherwise);
            public SbxNode Member(SbxNode target, char axis) => throw new FormatException("Member access is not part of the 2D language.");
            public SbxNode Let(int slot, SbxNode value, SbxNode body) => new SbxLet(slot, value, body);

            // Language version 1 (#1085, retired by #1088): a comparison operand
            // that is directly abs(x) meant |x|² in an `if … then` condition —
            // read as norm(x), and migrated by rewriting the `abs` to `norm`.
            // Recurses through && / || / !.
            public SbxNode IfThenCondition(SbxNode cond, List<(int Pos, int Len, string Text)>? edits)
                => _legacy ? CalcGenCondition(cond, edits) : cond;

            private SbxNode CalcGenCondition(SbxNode n, List<(int Pos, int Len, string Text)>? edits) => n switch
            {
                SbxBinary b when b.Op is "&&" or "||"
                    => new SbxBinary(b.Op, CalcGenCondition(b.A, edits), CalcGenCondition(b.B, edits)),
                SbxBinary b when b.Op is "<" or ">" or "<=" or ">=" or "==" or "!="
                    => new SbxBinary(b.Op, AbsToNorm(b.A, edits), AbsToNorm(b.B, edits)),
                SbxUnary u when u.Op == '!' => new SbxUnary('!', CalcGenCondition(u.A, edits)),
                _ => n,
            };

            private SbxNode AbsToNorm(SbxNode n, List<(int Pos, int Len, string Text)>? edits)
            {
                if (n is not SbxCall { Name: "abs" } c) return n;
                if (edits != null && _callStart.TryGetValue(c, out int at)) edits.Add((at, 3, "norm"));
                return new SbxCall("norm", c.Args);
            }

            public void CheckLetName(string name, int position)
            {
                if (name is "z" or "c" or "n" or "prev" or "iter" or "pi" or "e" or "i" or "let" or "in")
                    throw new FormatException($"Cannot rebind reserved name '{name}' at {At(position)}.");
            }

            public void CheckAssignName(string name, int position) { }

            public (int Slot, int Prior, bool HadPrior) Bind(string name)
            {
                bool hadPrior = _scope.TryGetValue(name, out int prior);
                int slot = EnvSize++;
                _scope[name] = slot;
                return (slot, prior, hadPrior);
            }

            public void Unbind(string name, int prior, bool hadPrior)
            {
                if (hadPrior) _scope[name] = prior;
                else _scope.Remove(name);
            }

            public bool TryGetBound(string name, out SbxNode node)
            {
                if (_scope.TryGetValue(name, out int slot)) { node = new SbxSlot(slot); return true; }
                node = null!;
                return false;
            }

            public int Mark() => EnvSize;
            public void Reset(int mark) => EnvSize = mark;
        }
    }
}
