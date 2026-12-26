// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/FragmentariumTranslator.Lower.cs
//
// #2231 — first half of the translation (see FragmentariumTranslator.cs): walk DE() once, calling its
// functions in place, and write down every value it computes as a definition that never changes
// (static single assignment, after Cytron et al., "Efficiently Computing Static Single Assignment Form
// and the Control Dependence Graph", ACM TOPLAS 13(4), 1991; Docs/Resources-Bibliography.md
// #cytron-1991-ssa). `if` becomes a choice between the new
// and the old value, a vec4 becomes a vec3 and a number, a rotation matrix becomes the turn it
// stands for. The one loop that iterates the map is walked once, with a placeholder "name@" for what
// a variable holds at the start of a pass and "name$" for what it holds after the loop.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FracturingFog.Models
{
    public static partial class FragmentariumTranslator
    {
        // Names of the bulb language in translated expressions. A script's own names never have '='.
        private const string Z = "=z", ZPre = "=zPre", C = "=c", N = "=n", Dr = "=dr", Time = "=t", Pi = "=pi";
        /// <summary>The argument of DE; becomes c, the sampled point.</summary>
        private const string Point = "=pos";
        /// <summary>Julia ? JuliaC : pos: c in either mode.</summary>
        private const string JuliaPoint = "=jc";
        /// <summary>Before the name of a control that is an FF setting: its value at the import.</summary>
        private const string Setting = "=set:";

        private static readonly GNum Zero = Num(0), One = Num(1);
        private static GNum Num(double v) => new(v, GlslType.Float);

        // ── building expressions, simplified as they are made ─────────────────

        private static bool IsNumber(GExpr e) => e is GNum || e is GCall { Name: "vec3" } c && c.Args.All(a => a is GNum);
        private static bool IsNum(GExpr e, double v) => e is GNum n && n.Value == v;

        /// <summary>Cheap enough to be written out at every use.</summary>
        private static bool Trivial(GExpr e) => e is GName or GNum or GMember { Target: GName } || IsNumber(e)
            || e is GUnary { Op: "-", A: GName or GMember { Target: GName } };

        private static int Count(GExpr e) => e switch
        {
            GUnary u => 1 + Count(u.A),
            GBinary b => 1 + Count(b.A) + Count(b.B),
            GCond c => 1 + Count(c.If) + Count(c.Then) + Count(c.Else),
            GCall c => 1 + c.Args.Sum(Count),
            GMember m => Count(m.Target),
            _ => 1,
        };

        private static bool Splat(GExpr e, out GExpr s)
        {
            if (e is GCall { Name: "vec3" } c && c.Args[0].Equals(c.Args[1]) && c.Args[0].Equals(c.Args[2])) { s = c.Args[0]; return true; }
            s = e;
            return false;
        }

        private static GExpr Vec(GExpr x, GExpr y, GExpr z)
        {
            if (x is GMember { Field: "x" } a && y is GMember { Field: "y" } b && z is GMember { Field: "z" } c && a.Target.Equals(b.Target) && a.Target.Equals(c.Target)) return a.Target;
            return new GCall("vec3", x, y, z);
        }

        private static GExpr Neg(GExpr a) => a switch
        {
            GNum n => Num(-n.Value),
            GUnary { Op: "-" } u => u.A,
            GCall { Name: "vec3" } c when IsNumber(c) => Vec(Neg(c.Args[0]), Neg(c.Args[1]), Neg(c.Args[2])),
            _ => new GUnary("-", a),
        };

        private static GExpr Not(GExpr a) => a switch
        {
            GNum n => Num(n.Value != 0 ? 0 : 1),
            GUnary { Op: "!" } u => u.A,
            GBinary { Op: "<" } b => new GBinary(">=", b.A, b.B),
            GBinary { Op: ">" } b => new GBinary("<=", b.A, b.B),
            GBinary { Op: "<=" } b => new GBinary(">", b.A, b.B),
            GBinary { Op: ">=" } b => new GBinary("<", b.A, b.B),
            GBinary { Op: "==" } b => new GBinary("!=", b.A, b.B),
            GBinary { Op: "!=" } b => new GBinary("==", b.A, b.B),
            GBinary { Op: "&&" } b => Or(Not(b.A), Not(b.B)),
            GBinary { Op: "||" } b => And(Not(b.A), Not(b.B)),
            _ => new GUnary("!", a),
        };

        private static GExpr And(GExpr? a, GExpr? b)
        {
            if (a == null || a is GNum { Value: not 0 }) return b ?? One;
            if (b == null || b is GNum { Value: not 0 }) return a;
            if (a is GNum || b is GNum || Not(a).Equals(b)) return Zero;
            return a.Equals(b) ? a : new GBinary("&&", a, b);
        }

        private static GExpr Or(GExpr? a, GExpr? b)
        {
            if (a == null || IsNum(a, 0)) return b ?? Zero;
            if (b == null || IsNum(b, 0)) return a;
            if (a is GNum || b is GNum || Not(a).Equals(b)) return One;
            return a.Equals(b) ? a : new GBinary("||", a, b);
        }

        private static GExpr If(GExpr g, GExpr a, GExpr b)
        {
            if (g is GNum n) return n.Value != 0 ? a : b;
            return a.Equals(b) ? a : new GCond(g, a, b);
        }

        /// <summary>An operator between two values of which at least one is a number or both are of one
        /// kind. The bulb language multiplies and divides a vector by a number as GLSL does; + and -
        /// with a number are written out before they come here.</summary>
        private static GExpr Bin(string op, GExpr a, GExpr b)
        {
            if (a is GNum x && b is GNum y)
            {
                double? v = op switch
                {
                    "+" => x.Value + y.Value, "-" => x.Value - y.Value, "*" => x.Value * y.Value, "/" => x.Value / y.Value,
                    "<" => x.Value < y.Value ? 1 : 0, ">" => x.Value > y.Value ? 1 : 0, "<=" => x.Value <= y.Value ? 1 : 0,
                    ">=" => x.Value >= y.Value ? 1 : 0, "==" => x.Value == y.Value ? 1 : 0, "!=" => x.Value != y.Value ? 1 : 0,
                    _ => null,
                };
                if (v is { } r && double.IsFinite(r)) return Num(r);
            }
            switch (op)
            {
                case "+":
                    if (IsNum(a, 0) || Splat(a, out var sa) && IsNum(sa, 0)) return b;
                    if (IsNum(b, 0) || Splat(b, out var sb) && IsNum(sb, 0)) return a;
                    if (b is GUnary { Op: "-" } nb) return Bin("-", a, nb.A);
                    if (a is GUnary { Op: "-" } na0) return Bin("-", b, na0.A);
                    // n + 1 + 1
                    if (b is GNum q && a is GBinary { Op: "+", B: GNum p } inner) return Bin("+", inner.A, Num(p.Value + q.Value));
                    break;
                case "-":
                    if (IsNum(b, 0) || Splat(b, out var sc) && IsNum(sc, 0)) return a;
                    if (IsNum(a, 0) || Splat(a, out var sd) && IsNum(sd, 0)) return Neg(b);
                    if (b is GUnary { Op: "-" } nc) return Bin("+", a, nc.A);
                    if (Fold(a, b) is { } fold) return fold;
                    break;
                case "*":
                    if (Splat(a, out var ta)) { if (IsVec(b)) return Bin("*", b, ta); return Same(Bin("*", ta, b)); }
                    if (Splat(b, out var tb)) { if (IsVec(a)) return Bin("*", a, tb); return Same(Bin("*", a, tb)); }
                    if (IsNum(a, 1)) return b;
                    if (IsNum(b, 1)) return a;
                    if (IsNum(a, 0) && !IsVec(b) || IsNum(b, 0) && !IsVec(a)) return Zero;
                    if (IsNum(a, -1)) return Neg(b);
                    if (IsNum(b, -1)) return Neg(a);
                    if (a is GUnary { Op: "-" } na) return Neg(Bin("*", na.A, b));
                    if (b is GUnary { Op: "-" } nb2) return Neg(Bin("*", a, nb2.A));
                    break;
                case "/":
                    if (Splat(b, out var u)) return Splat(a, out var w) || !IsVec(a) ? Same(Bin("/", w, u)) : Bin("/", a, u);
                    if (Splat(a, out var s1) && !IsVec(b)) return Same(Bin("/", s1, b));
                    if (IsNum(b, 1)) return a;
                    break;
            }
            return new GBinary(op, a, b);

            static GExpr Same(GExpr s) => new GCall("vec3", s, s, s);
        }

        // clamp(v, -L, L) * 2 - v is the box fold.
        private static GExpr? Fold(GExpr a, GExpr v)
        {
            if (a is not GBinary { Op: "*" } m) return null;
            var c = (IsNum(m.B, 2) ? m.A : IsNum(m.A, 2) ? m.B : null) as GCall;
            return c is { Name: ClampAll } && c.Args[0].Equals(v) && Neg(c.Args[2]).Equals(c.Args[1]) && c.Args[2] is not GNum { Value: < 0 }
                ? new GCall(GlslRunner.Fold, v, c.Args[2]) : null;
        }

        /// <summary>clamp of all three components between two numbers; written out when it is still
        /// there at the end.</summary>
        private const string ClampAll = "clamp";

        private static readonly HashSet<string> VecFunctions = new(StringComparer.Ordinal) { "vec3", "cross", "normalize", GlslRunner.Turn, GlslRunner.Fold };
        private static readonly HashSet<string> NumFunctions = new(StringComparer.Ordinal) { "length", "dot", "pow", "min", "max", "floor", "sign", "atan2" };

        /// <summary>Functions the bulb language applies to a number or to each component.</summary>
        private static readonly HashSet<string> Elementwise = new(StringComparer.Ordinal)
            { "sin", "cos", "tan", "asin", "acos", "atan", "sinh", "cosh", "tanh", "exp", "log", "sqrt", "abs" };

        [ThreadStatic] private static Lowering? _current;   // for the kind of a name

        private static bool IsVec(GExpr e) => e switch
        {
            GCall c => VecFunctions.Contains(c.Name) || !NumFunctions.Contains(c.Name) && c.Args.Count > 0 && IsVec(c.Args[0]),
            GName n => _current != null && _current.IsVecName(n.Name),
            GUnary u => IsVec(u.A),
            GBinary b => b.Op is "+" or "-" or "*" or "/" && (IsVec(b.A) || IsVec(b.B)),
            GCond c => IsVec(c.Then),
            _ => false,
        };

        private static GExpr Call(string name, params GExpr[] a)
        {
            if (a.All(IsNumber) && name is not "vec3")
            {
                try
                {
                    var v = Calculator.Evaluate(new GCall(name, a), new());
                    if (v.Finite) return v.Size == 3 ? new GCall("vec3", Num(v.X), Num(v.Y), Num(v.Z)) : Num(v.X);
                }
                catch (GlslUnsupportedException) { }
            }
            switch (name)
            {
                case "vec3": return Vec(a[0], a[1], a[2]);
                // A turn keeps lengths.
                case "length" when a[0] is GCall { Name: GlslRunner.Turn } t: return Call("length", t.Args[0]);
                case "length" when a[0] is GUnary { Op: "-" } u: return Call("length", u.A);
                case "dot" when a[0] is GCall { Name: GlslRunner.Turn } t && a[1] is GCall { Name: GlslRunner.Turn } s && t.Args[1].Equals(s.Args[1]) && t.Args[2].Equals(s.Args[2]):
                    return Call("dot", t.Args[0], s.Args[0]);
                case GlslRunner.Turn:
                {
                    var axis = a[1] is GCall { Name: "normalize" } n ? n.Args[0] : a[1];   // rot does that itself
                    if (IsNum(a[2], 0)) return a[0];
                    if (a[0] is GCall { Name: GlslRunner.Turn } t && t.Args[1].Equals(axis) && Neg(t.Args[2]).Equals(a[2])) return t.Args[0];   // there and back
                    return new GCall(name, a[0], axis, a[2]);
                }
            }
            return new GCall(name, a);
        }

        [ThreadStatic] private static GlslRunner? _calculator;
        private static GlslRunner Calculator => _calculator ??= new(GlslProgram.Parse(""), new Dictionary<string, double[]>());

        /// <summary>The same expression with its names replaced, simplified again.</summary>
        private static GExpr Walk(GExpr e, Func<string, GExpr?> leaf) => e switch
        {
            GName n => leaf(n.Name) ?? n,
            GUnary { Op: "-" } u => Neg(Walk(u.A, leaf)),
            GUnary u => Not(Walk(u.A, leaf)),
            GBinary { Op: "&&" } b => And(Walk(b.A, leaf), Walk(b.B, leaf)),
            GBinary { Op: "||" } b => Or(Walk(b.A, leaf), Walk(b.B, leaf)),
            GBinary b => Bin(b.Op, Walk(b.A, leaf), Walk(b.B, leaf)),
            GCond c => If(Walk(c.If, leaf), Walk(c.Then, leaf), Walk(c.Else, leaf)),
            GCall c => Call(c.Name, c.Args.Select(a => Walk(a, leaf)).ToArray()),
            GMember m => Member(Walk(m.Target, leaf), m.Field),
            _ => e,
        };

        private static GExpr Member(GExpr t, string f)
            => t is GCall { Name: "vec3" } c ? c.Args[f == "x" ? 0 : f == "y" ? 1 : 2]
             : t is GUnary { Op: "-", A: GName } u ? Neg(new GMember(u.A, f)) : new GMember(t, f);

        // ── values while walking ──────────────────────────────────────────────

        private enum MatKind { Turn, Scale, Move, Columns }

        /// <summary>One factor of a matrix: a turn about an axis by an angle in radians (as `v * M`
        /// applies it), a scale, a shift, or its columns.</summary>
        private sealed record MatFactor(MatKind Kind, GExpr? A, GExpr? B, LVal[]? Columns);

        /// <summary>A value of the script in terms of definitions. Parts: one for a number or a vec3,
        /// two for a vec2 (x, y) or a vec4 (xyz, w), none for a matrix.</summary>
        private sealed record LVal(GlslType T, GExpr[] Parts, List<MatFactor>? Factors = null)
        {
            public GExpr E => Parts[0];
        }

        private sealed class Def
        {
            public string Id = "", Base = "";
            public GlslType T;
            public GExpr Value = Zero;
            /// <summary>Made by the translation, not named in the script.</summary>
            public bool Temp;
            public int Order;
        }

        private sealed class Var
        {
            public GlslType T;
            public string Base = "";
            public LVal? Value;
            public GlslUnsupportedException? Broken;
            /// <summary>Conditions open when it was declared: writing to it depends on later ones only.</summary>
            public int Born;
            public bool OutsideLoop;
        }

        /// <summary>One part of a variable that exists when the loop starts.</summary>
        private sealed class Cell
        {
            public string Base = "";
            /// <summary>As the script would write it: q.w for the fourth part of q.</summary>
            public string Name = "";
            public GlslType T;
            public GExpr? Before, After;
            public string In = "", Out = "";
            public bool Changes => After != null && !(After is GName n && n.Name == In);
        }

        /// <summary>A way out of the loop besides the count of passes.</summary>
        private sealed class Exit
        {
            public GExpr When = Zero;
            public GExpr?[] Cells = Array.Empty<GExpr?>();
            /// <summary>In the loop's own test, before anything of the pass has run.</summary>
            public bool AtTop;
            public GExpr[]? Returns;
            public string Key = "";
            public int Line;
            /// <summary>Definitions made before it.</summary>
            public int Order;
        }

        private sealed class Frame
        {
            public readonly Dictionary<string, Var> Vars = new(StringComparer.Ordinal);
            public readonly List<(GExpr When, LVal? Value)> Returns = new();
            public int Conditions;
            public GFunction F = null!;
        }

        private sealed record Open(int Id, GExpr When, char Kind);

        /// <summary>What a statement does to the ones after it: when it returns, leaves the loop or
        /// ends the pass. Null: never.</summary>
        private readonly record struct Leave(GExpr? Return, GExpr? Break, GExpr? Continue)
        {
            public bool Any => Return != null || Break != null || Continue != null;
            public bool Always => IsNum(Or(Or(Return, Break), Continue), 1);
        }

        private sealed class Lowering
        {
            private const int MaxDefs = 4000, MaxUnroll = 64, MaxCalls = 40;

            private readonly GlslProgram _program;
            private readonly IReadOnlyDictionary<string, string[]> _params;
            private readonly IReadOnlyDictionary<string, double[]> _values;
            private readonly bool _unrollFirst;
            private readonly Frame _globals = new();
            private readonly List<Open> _open = new();
            private readonly Dictionary<string, Def> _defs = new(StringComparer.Ordinal);
            private int _conditionIds, _calls;
            private Frame? _loopFrame;
            private int _loopMark, _unrolling;

            public readonly List<Cell> Cells = new();
            public readonly List<Exit> Exits = new();
            /// <summary>The loop's tests that are not about the count of passes are Exits; all of them.</summary>
            public readonly List<GExpr> Tests = new();
            public bool HasLoop, WritesTrap;
            public int LoopLine;
            public (string Switch, string Constant)? Julia;

            public IReadOnlyDictionary<string, Def> Defs => _defs;

            public Lowering(GlslProgram program, IReadOnlyDictionary<string, string[]> ps, IReadOnlyDictionary<string, double[]> values, bool unrollFirst)
            {
                (_program, _params, _values, _unrollFirst) = (program, ps, values, unrollFirst);
                _current = this;
            }

            public bool IsVecName(string n) => n is Z or ZPre or C or Point or JuliaPoint
                || (_defs.TryGetValue(n, out var d) ? d.T == GlslType.Vec3 : _placeholders.TryGetValue(n, out var t) ? t == GlslType.Vec3
                : _program.Uniforms.TryGetValue(n, out var u) && u == GlslType.Vec3);

            private readonly Dictionary<string, GlslType> _placeholders = new(StringComparer.Ordinal);

            private static GlslUnsupportedException No(string what, int line) => new(what, line);

            /// <summary>Keep a value under a name of its own; what is short stays as it is.</summary>
            public GExpr Store(string name, GlslType t, GExpr value, bool temp)
            {
                if (Trivial(value)) return value;
                // Definitions never change, so the same calculation is the same value.
                if (_known.TryGetValue(value, out string? same) && _defs[same].T == t) return new GName(same);
                if (_defs.Count >= MaxDefs) throw No("the distance function is too long", 0);
                var d = new Def { Id = $"{name}#{_defs.Count}", Base = name, T = t, Value = value, Temp = temp, Order = _defs.Count };
                _defs[d.Id] = d;
                _known[value] = d.Id;
                return new GName(d.Id);
            }

            private readonly Dictionary<GExpr, string> _known = new();

            /// <summary>A definition of its own even when the value is short.</summary>
            public GExpr StoreAlways(string name, GlslType t, GExpr value)
            {
                var d = new Def { Id = $"{name}#{_defs.Count}", Base = name, T = t, Value = value, Order = _defs.Count };
                _defs[d.Id] = d;
                return new GName(d.Id);
            }

            private GExpr Hoist(GExpr e) => Trivial(e) ? e : Store("v", IsVec(e) ? GlslType.Vec3 : GlslType.Float, e, true);

            // ── the whole function ────────────────────────────────────────────

            /// <summary>DE's result, with "name$" for what the loop leaves.</summary>
            public GExpr Run(GFunction de)
            {
                foreach (var g in _program.Globals)
                {
                    var v = Declare(_globals, g.Name, g.Type);
                    try { if (g.Init != null) v.Value = Convert(Lower(g.Init, _globals), g.Type, g.Line); }
                    catch (GlslUnsupportedException ex) { v.Broken = ex; }
                }
                if (_program.Functions.TryGetValue("init", out var init) && init.Find(f => f.Params.Count == 0) is { } f0) RunInit(f0);

                var frame = new Frame { F = de };
                Declare(frame, de.Params[0].Name, GlslType.Vec3).Value = new LVal(GlslType.Vec3, new GExpr[] { new GName(Point) });
                return Result(frame, de, Block(de.Body.Body, frame)).E;
            }

            // init() also prepares what only the renderer uses: a statement outside the subset spoils
            // the variables it writes and nothing else.
            private void RunInit(GFunction f)
            {
                var frame = new Frame { F = f };
                try
                {
                    foreach (var s in f.Body.Body)
                        try { Statement(s, frame); }
                        catch (GlslUnsupportedException ex) when (s is GDo { Expr: GAssign a })
                        {
                            var t = a.Target;
                            while (t is GMember or GIndex) t = t is GMember m ? m.Target : ((GIndex)t).Target;
                            if (t is GName n && _globals.Vars.TryGetValue(n.Name, out var v)) v.Broken = ex;
                        }
                }
                catch (GlslUnsupportedException ex)
                {
                    foreach (var v in _globals.Vars.Values) v.Broken ??= ex;
                }
                _open.Clear();
            }

            private static LVal Result(Frame frame, GFunction f, Leave leave)
            {
                if (f.Type == GlslType.Void) return new LVal(GlslType.Void, Array.Empty<GExpr>());
                if (leave.Return == null || !IsNum(leave.Return, 1)) throw No($"'{f.Name}' can end without returning a value", f.Line);
                LVal? r = null;
                for (int i = frame.Returns.Count - 1; i >= 0; i--)
                {
                    var (when, value) = frame.Returns[i];
                    if (value == null) throw No($"'{f.Name}' ends without a value", f.Line);
                    var v = Convert(value, f.Type, f.Line);
                    if (r == null) r = v;   // one of them always returns, so the last needs no test of its own
                    else if (v.Factors != null || r.Factors != null) throw No("a matrix that depends on a condition", f.Line);
                    else r = r with { Parts = v.Parts.Select((p, k) => If(when, p, r.Parts[k])).ToArray() };
                }
                return r!;
            }

            private Var Declare(Frame frame, string name, GlslType t)
            {
                if (t == GlslType.Void) throw No($"a variable '{name}' of type void", 0);
                var v = new Var { T = t, Base = name, Born = _conditionIds, Value = GlslProgram.IsMat(t) ? null : new LVal(t, t is GlslType.Vec2 ? new GExpr[] { Zero, Zero }
                    : t == GlslType.Vec3 ? new[] { Vec(Zero, Zero, Zero) } : t == GlslType.Vec4 ? new[] { Vec(Zero, Zero, Zero), Zero } : new GExpr[] { Zero }) };
                frame.Vars[name] = v;
                return v;
            }

            private bool Find(Frame frame, string name, out Var v)
                => frame.Vars.TryGetValue(name, out v!) || _globals.Vars.TryGetValue(name, out v!);

            // ── statements ────────────────────────────────────────────────────

            private Leave Block(IReadOnlyList<GStmt> body, Frame frame)
            {
                GExpr? ret = null, brk = null, cont = null;
                foreach (var s in body)
                {
                    var l = Statement(s, frame);
                    if (!l.Any) continue;
                    var still = Not(Or(Or(ret, brk), cont));
                    if (l.Return != null) ret = Or(ret, And(still, l.Return));
                    if (l.Break != null) brk = Or(brk, And(still, l.Break));
                    if (l.Continue != null) cont = Or(cont, And(still, l.Continue));
                    if (l.Always) break;
                    if (l.Return != null) Push(Not(l.Return), 'r');
                    if (l.Break != null) Push(Not(l.Break), 'b');
                    if (l.Continue != null) Push(Not(l.Continue), 'c');
                }
                return new Leave(ret, brk, cont);
            }

            private void Push(GExpr when, char kind) => _open.Add(new Open(++_conditionIds, when, kind));

            // A name declared in braces ends there, and may hide one outside.
            private Leave Scope(GStmt s, Frame frame)
            {
                if (s is not GBlock b) return Statement(s, frame);
                var hidden = new List<(string, Var?)>();
                foreach (var one in b.Body) if (one is GDecl d) hidden.Add((d.Name, frame.Vars.GetValueOrDefault(d.Name)));
                int mark = _open.Count;
                var l = Block(b.Body, frame);
                _open.RemoveRange(mark, _open.Count - mark);
                for (int i = hidden.Count - 1; i >= 0; i--)
                    if (hidden[i].Item2 is { } old) frame.Vars[hidden[i].Item1] = old; else frame.Vars.Remove(hidden[i].Item1);
                return l;
            }

            private Leave Statement(GStmt s, Frame frame)
            {
                switch (s)
                {
                    case GBlock: return Scope(s, frame);
                    case GDecl d:
                    {
                        var init = d.Init == null ? null : Convert(Lower(d.Init, frame), d.Type, d.Line);
                        var v = Declare(frame, d.Name, d.Type);
                        if (init != null) v.Value = Named(v, init);
                        return default;
                    }
                    case GDo e: Lower(e.Expr, frame); return default;
                    case GIf i: return Choice(i, frame);
                    case GLoop l: return Loop(l, frame);
                    case GBreak:
                        if (_unrolling == 0 && _loopFrame == frame) { AddExit(Since(_loopMark), null, s.Line, false); return default; }
                        return new Leave(null, One, null);
                    case GContinue: return new Leave(null, null, One);
                    case GReturn r:
                    {
                        var value = r.Value == null ? null : Lower(r.Value, frame);
                        if (_loopFrame == frame)
                        {
                            if (_unrolling > 0) throw No("'return' from a loop inside the loop", s.Line);
                            if (value == null || value.Factors != null) throw No("'return' without a distance inside the loop", s.Line);
                            value = Convert(value, frame.F.Type, s.Line);
                            var exit = AddExit(Since(_loopMark), value.Parts, s.Line, false);
                            frame.Returns.Add((new GName(exit.Key + "$when"), value with { Parts = value.Parts.Select((_, k) => (GExpr)new GName($"{exit.Key}$value{k}")).ToArray() }));
                            for (int k = 0; k < value.Parts.Length; k++) _placeholders[$"{exit.Key}$value{k}"] = value.T is GlslType.Vec3 or GlslType.Vec4 && k == 0 ? GlslType.Vec3 : GlslType.Float;
                            return default;
                        }
                        GExpr when = One;
                        for (int k = frame.Conditions; k < _open.Count; k++) if (_open[k].Kind != 'r') when = And(when, _open[k].When);
                        frame.Returns.Add((when, value));
                        return new Leave(One, null, null);
                    }
                    default: throw No(s.GetType().Name, s.Line);
                }
            }

            private GExpr Since(int mark)
            {
                GExpr when = One;
                for (int k = mark; k < _open.Count; k++) when = And(when, _open[k].When);
                return when;
            }

            private Leave Choice(GIf i, Frame frame)
            {
                if (i.Else != null && JuliaSwitch(i, frame) is { } both) return Scope(both, frame);
                var c = Hoist2(Bool(Lower(i.If, frame), i.Line));
                if (c is GNum n) return n.Value != 0 ? Scope(i.Then, frame) : i.Else != null ? Scope(i.Else, frame) : default;
                int mark = _open.Count;
                Push(c, 'i');
                var a = Scope(i.Then, frame);
                _open.RemoveRange(mark, _open.Count - mark);
                Leave b = default;
                if (i.Else != null)
                {
                    Push(Not(c), 'i');
                    b = Scope(i.Else, frame);
                    _open.RemoveRange(mark, _open.Count - mark);
                }
                GExpr? Join(GExpr? x, GExpr? y) => x == null && y == null ? null : Or(x == null ? null : And(c, x), y == null ? null : And(Not(c), y));
                return new Leave(Join(a.Return, b.Return), Join(a.Break, b.Break), Join(a.Continue, b.Continue));
            }

            private GExpr Hoist2(GExpr c) => Trivial(c) || c is GUnary { Op: "!", A: GName } ? c : Store("when", GlslType.Bool, c, true);

            // if (Julia) z += JuliaC; else z += pos;  — the same statement for c in both modes.
            private GStmt? JuliaSwitch(GIf i, Frame frame)
            {
                bool not = i.If is GUnary { Op: "!" };
                if ((i.If is GUnary u ? u.A : i.If) is not GName sw || !_program.Uniforms.TryGetValue(sw.Name, out var st) || st != GlslType.Bool || !_params.ContainsKey(sw.Name) || Find(frame, sw.Name, out _)) return null;
                var (on, off) = not ? (i.Else!, i.Then) : (i.Then, i.Else!);
                string onText = GlslText.Of(on), offText = GlslText.Of(off);
                foreach (var (name, v) in frame.Vars.ToList())
                {
                    if (!(v.Value is { T: GlslType.Vec3 } lv && lv.E is GName { Name: Point })) continue;
                    foreach (var (constant, t) in _program.Uniforms)
                        if (t == GlslType.Vec3 && _params.ContainsKey(constant) && GlslText.Swap(onText, constant, "@") == GlslText.Swap(offText, name, "@") && onText != offText
                            && SetJulia(sw.Name, constant))
                        {
                            // Run the "off" text with its point standing for c.
                            var keep = v.Value;
                            v.Value = new LVal(GlslType.Vec3, new GExpr[] { new GName(JuliaPoint) });
                            var block = new GBlock(new[] { off }, i.Line);
                            _restore = () => v.Value = keep;
                            return new GBlock(new GStmt[] { block, new GDo(new GCall(Restore), i.Line) }, i.Line);
                        }
                }
                return null;
            }

            private const string Restore = "$restore";
            private Action? _restore;

            private bool SetJulia(string sw, string constant)
            {
                if (Julia is { } j) return j == (sw, constant);
                Julia = (sw, constant);
                return true;
            }

            // ── loops ─────────────────────────────────────────────────────────

            private Leave Loop(GLoop l, Frame frame)
            {
                var shadow = new List<(string, Var?)>();
                void Header(GStmt? s)
                {
                    if (s is GBlock b) { foreach (var one in b.Body) Header(one); return; }
                    if (s is GDecl d) shadow.Add((d.Name, frame.Vars.GetValueOrDefault(d.Name)));
                    if (s != null) Statement(s, frame);
                }
                Header(l.First);
                bool inner = HasLoop && _loopFrame != null;
                bool fixedCount = l.While != null && Bool(Lower(l.While, frame), l.Line) is GNum && (inner || _unrollFirst);
                var leave = default(Leave);
                if (fixedCount) leave = Unroll(l, frame);
                else if (inner) throw No("a loop inside the loop whose number of passes is not fixed", l.Line);
                else if (HasLoop) throw No("a second loop; one loop over the iterations can be translated", l.Line);
                else Main(l, frame);
                for (int i = shadow.Count - 1; i >= 0; i--)
                    if (shadow[i].Item2 is { } old) frame.Vars[shadow[i].Item1] = old; else frame.Vars.Remove(shadow[i].Item1);
                return leave;
            }

            private Leave Unroll(GLoop l, Frame frame)
            {
                int mark = _open.Count;
                GExpr? ret = null, brk = null;
                _unrolling++;
                for (int pass = 0; ; pass++)
                {
                    var test = Bool(Lower(l.While!, frame), l.Line);
                    if (test is not GNum n) throw No("a loop inside the loop whose number of passes is not fixed", l.Line);
                    if (n.Value == 0) break;
                    if (pass == MaxUnroll) throw No($"a loop inside the loop of more than {MaxUnroll} passes", l.Line);
                    int at = _open.Count;
                    var o = Scope(l.Body, frame);
                    // The end of the pass: 'continue' is over, 'break' and 'return' hold on.
                    _open.RemoveRange(at, _open.Count - at);
                    var still = Not(Or(ret, brk));
                    if (o.Return != null) { ret = Or(ret, And(still, o.Return)); Push(Not(o.Return), 'r'); }
                    if (o.Break != null) { brk = Or(brk, And(still, o.Break)); Push(Not(o.Break), 'b'); }
                    if (IsNum(Or(o.Return, o.Break), 1)) break;
                    if (l.Next != null) Lower(l.Next, frame);
                }
                _unrolling--;
                _open.RemoveRange(mark, _open.Count - mark);
                return new Leave(ret, null, null);
            }

            private void Main(GLoop l, Frame frame)
            {
                if (_open.Exists(o => o.Kind != 'r' || frame.F.Name != "DE")) throw No("the loop runs only under a condition", l.Line);
                HasLoop = true;
                LoopLine = l.Line;
                _loopFrame = frame;
                _loopMark = _open.Count;
                int unrolling = _unrolling;
                _unrolling = 0;

                // Every variable that exists now gets a placeholder for its value at the start of a pass.
                var vars = _globals.Vars.Values.Concat(frame.Vars.Values).ToList();
                var parts = new List<(Var V, int Part, Cell Cell)>();
                var written = new HashSet<string>(StringComparer.Ordinal);
                Written(l.Body, written, 0);
                Written(l.Next, written, 0);
                foreach (var v in vars)
                {
                    v.OutsideLoop = true;
                    // What the loop never writes keeps its value.
                    if (GlslProgram.IsMat(v.T) || v.Value == null || !written.Contains(v.Base)) continue;
                    var ins = new GExpr[v.Value.Parts.Length];
                    for (int k = 0; k < ins.Length; k++)
                    {
                        var t = v.T is GlslType.Vec3 or GlslType.Vec4 && k == 0 ? GlslType.Vec3 : v.T is GlslType.Int or GlslType.Bool ? v.T : GlslType.Float;
                        var cell = new Cell { Base = PartName(v, k), Name = v.T == GlslType.Vec2 ? v.Base + (k == 0 ? ".x" : ".y") : v.T == GlslType.Vec4 && k == 1 ? v.Base + ".w" : v.Base, T = t, Before = v.Broken == null ? v.Value.Parts[k] : null };
                        (cell.In, cell.Out) = ($"{cell.Base}@{Cells.Count}", $"{cell.Base}${Cells.Count}");
                        _placeholders[cell.In] = _placeholders[cell.Out] = t;
                        ins[k] = new GName(cell.In);
                        Cells.Add(cell);
                        parts.Add((v, k, cell));
                    }
                    v.Value = v.Value with { Parts = ins };
                }
                _parts = parts;

                foreach (var test in Split(l.While))
                {
                    var t = Bool(Lower(test, frame), l.Line);
                    Tests.Add(t);
                    var exit = AddExit(Not(t), null, l.Line, true);
                    exit.AtTop = true;
                }
                Scope(l.Body, frame);
                _open.RemoveRange(_loopMark, _open.Count - _loopMark);
                if (l.Next != null) Lower(l.Next, frame);
                foreach (var (v, k, cell) in parts) cell.After = v.Broken != null ? null : v.Value!.Parts[k];
                foreach (var g in parts.GroupBy(p => p.V)) g.Key.Value = g.Key.Value! with { Parts = g.OrderBy(p => p.Part).Select(p => (GExpr)new GName(p.Cell.Out)).ToArray() };
                _loopFrame = null;
                _unrolling = unrolling;
            }

            private List<(Var V, int Part, Cell Cell)> _parts = new();

            /// <summary>The names a statement may write to, in the functions it calls as well.</summary>
            private void Written(GStmt? s, HashSet<string> names, int depth)
            {
                switch (s)
                {
                    case GBlock b: foreach (var one in b.Body) Written(one, names, depth); break;
                    case GDecl d: Written(d.Init, names, depth); break;
                    case GDo e: Written(e.Expr, names, depth); break;
                    case GIf i: Written(i.If, names, depth); Written(i.Then, names, depth); Written(i.Else, names, depth); break;
                    case GLoop l: Written(l.First, names, depth); Written(l.While, names, depth); Written(l.Next, names, depth); Written(l.Body, names, depth); break;
                    case GReturn r: Written(r.Value, names, depth); break;
                }
            }

            private void Written(GExpr? e, HashSet<string> names, int depth)
            {
                void Root(GExpr t)
                {
                    while (t is GMember or GIndex) t = t is GMember m ? m.Target : ((GIndex)t).Target;
                    if (t is GName n) names.Add(n.Name);
                }
                switch (e)
                {
                    case GUnary u: Written(u.A, names, depth); break;
                    case GBinary b: Written(b.A, names, depth); Written(b.B, names, depth); break;
                    case GCond c: Written(c.If, names, depth); Written(c.Then, names, depth); Written(c.Else, names, depth); break;
                    case GMember m: Written(m.Target, names, depth); break;
                    case GIndex x: Written(x.Target, names, depth); Written(x.Index, names, depth); break;
                    case GAssign a: Root(a.Target); Written(a.Value, names, depth); break;
                    case GCall c:
                        foreach (var a in c.Args) Written(a, names, depth);
                        if (!_program.Functions.TryGetValue(c.Name, out var fs) || depth > MaxCalls) break;
                        foreach (var f in fs)
                        {
                            for (int i = 0; i < f.Params.Count && i < c.Args.Count; i++) if (f.Params[i].Out) Root(c.Args[i]);
                            if (depth < 8) Written(f.Body, names, depth + 1);
                        }
                        break;
                }
            }

            // a && b && c, one by one.
            private static IEnumerable<GExpr> Split(GExpr? e)
                => e == null ? Array.Empty<GExpr>() : e is GBinary { Op: "&&" } b ? Split(b.A).Concat(Split(b.B)) : new[] { e };

            private Exit AddExit(GExpr when, GExpr[]? value, int line, bool top)
            {
                var e = new Exit
                {
                    When = when, Line = line, AtTop = top, Order = _defs.Count, Key = "exit" + Exits.Count, Returns = value,
                    Cells = _parts.Select(p => p.V.Broken != null ? null : p.V.Value!.Parts[p.Part]).ToArray<GExpr?>(),
                };
                Exits.Add(e);
                return e;
            }

            // ── writing ───────────────────────────────────────────────────────

            private static string PartName(Var v, int k) => v.T switch
            {
                GlslType.Vec2 => v.Base + (k == 0 ? "X" : "Y"),
                GlslType.Vec4 => k == 0 ? v.Base : v.Base + "W",
                _ => v.Base,
            };

            /// <summary>The parts of a value as definitions under the variable's name.</summary>
            private LVal Named(Var v, LVal value)
                => value.Factors != null ? value
                 : value with { Parts = value.Parts.Select((p, k) => Store(PartName(v, k), v.T is GlslType.Vec3 or GlslType.Vec4 && k == 0 ? GlslType.Vec3 : v.T is GlslType.Bool or GlslType.Int ? v.T : GlslType.Float, p, false)).ToArray() };

            private void Write(GExpr target, LVal value, Frame frame, int line)
            {
                switch (target)
                {
                    case GName n:
                    {
                        if (GlslRunner.Provided.ContainsKey(n.Name) && !Find(frame, n.Name, out _)) { WritesTrap = true; return; }
                        if (!Find(frame, n.Name, out var v)) throw Unknown(n.Name, line);
                        value = Convert(value, v.T, line);
                        GExpr when = One;
                        foreach (var o in _open)
                            if (o.Id > v.Born && !(o.Kind == 'r' && frame.F.Name == "DE" && !_globals.Vars.ContainsValue(v))) when = And(when, o.When);
                        if (value.Factors != null)
                        {
                            if (!IsNum(when, 1)) throw No($"the matrix '{n.Name}' depends on a condition", line);
                            if (_loopFrame != null && v.OutsideLoop) throw No($"the matrix '{n.Name}' changes from pass to pass", line);
                            v.Value = value;
                            v.Broken = null;
                            return;
                        }
                        if (v.Broken != null && IsNum(when, 1)) v.Broken = null;
                        var old = v.Value!;
                        value = value with { Parts = value.Parts.Select((p, k) => Pick(when, p, old.Parts[k])).ToArray() };
                        v.Value = Named(v, value);
                        return;
                    }
                    case GMember m:
                    {
                        if (m.Target is GName trap && GlslRunner.Provided.ContainsKey(trap.Name) && !Find(frame, trap.Name, out _)) { WritesTrap = true; return; }
                        var old = Lower(m.Target, frame);
                        var at = GlslProgram.IsVec(old.T) ? GlslRunner.Parts(m.Field, GlslProgram.Size(old.T)) : null;
                        if (at == null || at.Length != GlslProgram.Size(value.T)) throw No($"writing '.{m.Field}'", line);
                        // The whole vec3 of a vec4 needs no splitting.
                        if (old.T == GlslType.Vec4 && at.SequenceEqual(new[] { 0, 1, 2 })) { Write(m.Target, old with { Parts = new[] { value.E, old.Parts[1] } }, frame, line); return; }
                        var c = Components(old);
                        var add = Components(value);
                        for (int i = 0; i < at.Length; i++) c[at[i]] = add[i];
                        Write(m.Target, From(old.T, c), frame, line);
                        return;
                    }
                    case GIndex x when Lower(x.Index, frame).E is GNum i && i.Value is >= 0 and < 4:
                        Write(new GMember(x.Target, "xyzw"[(int)i.Value].ToString()), value, frame, line);
                        return;
                    default: throw No("writing to something that is not a variable", line);
                }
            }

            private GExpr Pick(GExpr when, GExpr now, GExpr old)
            {
                if (IsJulia(when, now, old) || when is GUnary { Op: "!" } u && IsJulia(u.A, old, now)) return new GName(JuliaPoint);
                // if (a) x = p; else x = q;  comes as two writes: the second need not ask for a third value.
                if (old is GName o && _defs.TryGetValue(o.Name, out var d) && d.Value is GCond c && Not(c.If).Equals(when)) old = c.Then;
                return If(when, now, old);
            }

            private bool IsJulia(GExpr sw, GExpr on, GExpr off)
                => sw is GName s && on is GName c && off is GName { Name: Point }
                && _program.Uniforms.TryGetValue(s.Name, out var st) && st == GlslType.Bool && _params.ContainsKey(s.Name)
                && _program.Uniforms.TryGetValue(c.Name, out var ct) && ct == GlslType.Vec3 && _params.ContainsKey(c.Name)
                && SetJulia(s.Name, c.Name);

            // ── shapes ────────────────────────────────────────────────────────

            private GExpr[] Components(LVal v)
            {
                switch (v.T)
                {
                    case GlslType.Vec2: return (GExpr[])v.Parts.Clone();
                    case GlslType.Vec3: return Three(v.E);
                    case GlslType.Vec4: return Three(v.Parts[0]).Append(v.Parts[1]).ToArray();
                    default: return new[] { v.E };
                }
            }

            private GExpr[] Three(GExpr e)
            {
                if (e is GCall { Name: "vec3" } c) return c.Args.ToArray();
                if (e is GName n && _defs.TryGetValue(n.Name, out var d) && d.Value is GCall { Name: "vec3" } k && k.Args.All(Trivial)) return k.Args.ToArray();
                e = Hoist(e);
                return new[] { Member(e, "x"), Member(e, "y"), Member(e, "z") };
            }

            private static LVal From(GlslType t, GExpr[] c) => t switch
            {
                GlslType.Vec2 => new LVal(t, new[] { c[0], c[1] }),
                GlslType.Vec3 => new LVal(t, new[] { Vec(c[0], c[1], c[2]) }),
                GlslType.Vec4 => new LVal(t, new[] { Vec(c[0], c[1], c[2]), c[3] }),
                _ => new LVal(t, new[] { c[0] }),
            };

            private static LVal Scalar(GExpr e, GlslType t = GlslType.Float) => new(t, new[] { e });

            private static LVal Convert(LVal v, GlslType to, int line)
            {
                if (v.T == to) return v;
                if (to == GlslType.Float && v.T == GlslType.Int) return v with { T = to };
                throw No($"a {GlslRunner.Word(v.T)} where a {GlslRunner.Word(to)} is needed", line);
            }

            private static GExpr Bool(LVal v, int line) => v.T == GlslType.Bool ? v.E : throw No($"a {GlslRunner.Word(v.T)} where true or false is needed", line);

            // ── expressions ───────────────────────────────────────────────────

            private GlslUnsupportedException Unknown(string name, int line)
            {
                if (_program.Unread.TryGetValue(name, out var why)) return new($"'{name}': {why.Message}", 0);
                if (_program.Uniforms.ContainsKey(name)) return No($"'{name}' is a uniform without a control, so it has no value", line);
                return No($"'{name}' is not declared in the script (it may come from an included file)", line);
            }

            private LVal Read(string name, Frame frame, int line)
            {
                if (Find(frame, name, out var v))
                {
                    if (v.Broken != null) throw new GlslUnsupportedException($"'{name}' cannot be worked out: {v.Broken.Message}", 0);
                    var value = v.Value ?? throw No($"the matrix '{name}' has no value", line);
                    return _open.Count == 0 || value.Factors != null ? value : value with { Parts = value.Parts.Select(Settled).ToArray() };
                }
                if (_program.Uniforms.TryGetValue(name, out var t))
                {
                    if (_params.ContainsKey(name))
                    {
                        GExpr F(string f) => new GMember(new GName(name), f);
                        return t switch
                        {
                            GlslType.Vec2 => new LVal(t, new[] { F("x"), F("y") }),
                            GlslType.Vec4 => new LVal(t, new[] { new GCall("vec3", F("x"), F("y"), F("z")), F("w") }),
                            _ => new LVal(t, new GExpr[] { new GName(name) }),
                        };
                    }
                    if (name is "time" or "iGlobalTime" && t == GlslType.Float) return Scalar(new GName(Time));
                    // A control that became an FF setting keeps its value; it stays a name until the text is
                    // written, so that a loop up to it is not taken for one of a fixed count.
                    if (_values.TryGetValue(name, out var x) && x.Length == GlslProgram.Size(t) && !GlslProgram.IsMat(t))
                        return From(t, x.Select((_, k) => (GExpr)new GName($"{Setting}{name}.{k}")).ToArray());
                }
                throw Unknown(name, line);
            }

            /// <summary>Inside "if (a)", a value that is p when a holds and q otherwise is p.</summary>
            private GExpr Settled(GExpr e)
            {
                while (e is GName n && _defs.TryGetValue(n.Name, out var d) && d.Value is GCond c)
                {
                    var not = Not(c.If);
                    if (_open.Exists(o => o.When.Equals(c.If))) e = c.Then;
                    else if (_open.Exists(o => o.When.Equals(not))) e = c.Else;
                    else break;
                }
                return e;
            }

            private LVal Lower(GExpr e, Frame frame)
            {
                switch (e)
                {
                    case GNum n: return Scalar(Num(n.Value), n.Type);
                    case GName n: return Read(n.Name, frame, n.Line);
                    case GUnary u:
                    {
                        var a = Lower(u.A, frame);
                        if (u.Op == "!") return Scalar(Not(Bool(a, u.Line)), GlslType.Bool);
                        if (a.Factors != null) return a with { Factors = a.Factors.Append(new MatFactor(MatKind.Scale, Num(-1), null, null)).ToList() };
                        return a with { Parts = a.Parts.Select(Neg).ToArray() };
                    }
                    case GBinary { Op: "," } b: Lower(b.A, frame); return Lower(b.B, frame);
                    case GBinary b: return Operator(b.Op, Lower(b.A, frame), Lower(b.B, frame), b.Line);
                    case GCond c:
                    {
                        var g = Bool(Lower(c.If, frame), c.Line);
                        if (g is GNum n) return Lower(n.Value != 0 ? c.Then : c.Else, frame);
                        var a = Lower(c.Then, frame);
                        var b = Lower(c.Else, frame);
                        if (a.T != b.T) { a = Convert(a, a.T == GlslType.Int ? b.T : a.T, c.Line); b = Convert(b, a.T, c.Line); }
                        if (a.Factors != null) throw No("a matrix that depends on a condition", c.Line);
                        if (a.Parts.Length > 1) g = Hoist2(g);
                        return a with { Parts = a.Parts.Select((p, k) => Pick(g, p, b.Parts[k])).ToArray() };
                    }
                    case GMember m:
                    {
                        var a = Lower(m.Target, frame);
                        var at = GlslProgram.IsVec(a.T) ? GlslRunner.Parts(m.Field, GlslProgram.Size(a.T)) : null;
                        if (at == null) throw No($"'.{m.Field}' of a {GlslRunner.Word(a.T)}", m.Line);
                        if (a.T == GlslType.Vec4 && at.SequenceEqual(new[] { 0, 1, 2 })) return new LVal(GlslType.Vec3, new[] { a.Parts[0] });
                        if (a.T == GlslType.Vec4 && at is [3]) return Scalar(a.Parts[1]);
                        var c = Components(a);
                        return From(GlslRunner.VecOf(at.Length), at.Select(i => c[i]).ToArray());
                    }
                    case GIndex x:
                    {
                        var a = Lower(x.Target, frame);
                        if (Lower(x.Index, frame).E is not GNum i) throw No("an index that is not a fixed number", x.Line);
                        if (GlslProgram.IsVec(a.T) && i.Value >= 0 && i.Value < GlslProgram.Size(a.T)) return Scalar(Components(a)[(int)i.Value]);
                        if (a.Factors is [{ Kind: MatKind.Columns } only] && i.Value >= 0 && i.Value < only.Columns!.Length) return only.Columns[(int)i.Value];
                        throw No($"[{i.Value}] of a {GlslRunner.Word(a.T)}", x.Line);
                    }
                    case GAssign a:
                    {
                        // What only colours the script's picture is not looked at.
                        var root = a.Target;
                        while (root is GMember r) root = r.Target;
                        if (root is GName trap && GlslRunner.Provided.ContainsKey(trap.Name) && !Find(frame, trap.Name, out _)) { WritesTrap = true; return Scalar(Zero); }
                        var value = Lower(a.Value, frame);
                        if (a.Op != "=") value = Operator(a.Op[..1], Lower(a.Target, frame), value, a.Line);
                        Write(a.Target, value, frame, a.Line);
                        return value;
                    }
                    case GCall { Name: Restore }: _restore?.Invoke(); return Scalar(Zero);
                    case GCall c:
                    {
                        if (_program.Functions.TryGetValue(c.Name, out var fs))
                        {
                            var args = c.Args.Select(a => Lower(a, frame)).ToArray();
                            var f = GlslRunner.Pick(fs, args.Select(a => a.T).ToArray())
                                ?? throw No($"'{c.Name}' is not written for these arguments", c.Line);
                            return Inline(f, args, c.Args, frame, c.Line);
                        }
                        return Builtin(c.Name, c.Args.Select(a => Lower(a, frame)).ToArray(), c.Line);
                    }
                    default: throw No(e.GetType().Name, e.Line);
                }
            }

            private LVal Inline(GFunction f, LVal[] args, IReadOnlyList<GExpr> targets, Frame caller, int line)
            {
                if (++_calls > MaxCalls) throw No($"'{f.Name}' calls itself, or the calls go too deep", line);
                var frame = new Frame { F = f, Conditions = _open.Count };
                for (int i = 0; i < args.Length; i++)
                {
                    if (f.Params[i].Name.Length == 0) continue;
                    var v = Declare(frame, f.Params[i].Name, f.Params[i].Type);
                    if (f.Params[i].In) v.Value = Named(v, Convert(args[i], v.T, line));
                }
                int mark = _open.Count;
                var leave = Block(f.Body.Body, frame);
                _open.RemoveRange(mark, _open.Count - mark);
                var result = Result(frame, f, leave);
                for (int i = 0; i < args.Length; i++)
                    if (f.Params[i].Out) Write(targets[i], frame.Vars[f.Params[i].Name].Value!, caller, line);
                _calls--;
                return result;
            }

            // ── operators ─────────────────────────────────────────────────────

            private LVal Operator(string op, LVal a, LVal b, int line)
            {
                if (a.Factors != null || b.Factors != null) return MatOperator(op, a, b, line);
                switch (op)
                {
                    case "&&": return Scalar(And(Bool(a, line), Bool(b, line)), GlslType.Bool);
                    case "||": return Scalar(Or(Bool(a, line), Bool(b, line)), GlslType.Bool);
                    case "^^": return Scalar(Bin("!=", Bool(a, line), Bool(b, line)), GlslType.Bool);
                    case "<": case ">": case "<=": case ">=": case "==": case "!=":
                        if (op is "==" or "!=" && a.T == b.T && GlslProgram.Size(a.T) > 1)
                        {
                            // Equal in all components.
                            GExpr all = One;
                            foreach (var (x, y) in Components(Kept(a)).Zip(Components(Kept(b)))) all = And(all, Bin("==", x, y));
                            return Scalar(op == "==" ? all : Not(all), GlslType.Bool);
                        }
                        if (GlslProgram.Size(a.T) != 1 || GlslProgram.Size(b.T) != 1) throw No($"'{op}' between vectors", line);
                        return Scalar(Bin(op, a.E, b.E), GlslType.Bool);
                }
                if (a.T == GlslType.Bool || b.T == GlslType.Bool) throw No($"'{op}' with true or false", line);
                int sa = GlslProgram.Size(a.T), sb = GlslProgram.Size(b.T);
                if (sa == 1 && sb == 1)
                {
                    bool whole = a.T == GlslType.Int && b.T == GlslType.Int;
                    if (op == "%")
                    {
                        if (!whole) throw No("'%' of something else than whole numbers", line);
                        var d = Hoist(b.E);
                        var x = Hoist(a.E);
                        return Scalar(Bin("-", x, Bin("*", d, Whole(Bin("/", x, d)))), GlslType.Int);
                    }
                    var r = Bin(op, a.E, b.E);
                    return Scalar(whole && op == "/" ? Whole(r) : r, whole ? GlslType.Int : GlslType.Float);
                }
                if (op == "%") throw No("'%' of a vector", line);
                if (sa != 1 && sb != 1 && a.T != b.T) throw No($"a {GlslRunner.Word(a.T)} with a {GlslRunner.Word(b.T)}", line);
                var t = sa == 1 ? b.T : a.T;
                // The number that goes with every component is written more than once.
                if (sa == 1 && (t != GlslType.Vec3 || op is "+" or "-")) a = a with { Parts = new[] { Hoist(a.E) } };
                if (sb == 1 && (t != GlslType.Vec3 || op is "+" or "-")) b = b with { Parts = new[] { Hoist(b.E) } };
                int n = t is GlslType.Vec3 ? 1 : 2;
                var parts = new GExpr[n];
                for (int k = 0; k < n; k++)
                {
                    bool vec = t != GlslType.Vec2 && k == 0;
                    GExpr x = sa == 1 ? a.E : a.Parts[k], y = sb == 1 ? b.E : b.Parts[k];
                    if (vec && op is "+" or "-") { if (sa == 1) x = new GCall("vec3", x, x, x); if (sb == 1) y = new GCall("vec3", y, y, y); }
                    parts[k] = op == "-" && vec ? Minus(x, y) : Bin(op, x, y);
                }
                return new LVal(t, parts);
            }

            // Seeing the box fold needs a look behind names: a = clamp(z, -1, 1); z = a * 2 - z.
            private GExpr Minus(GExpr a, GExpr b)
            {
                GExpr Behind(GExpr e) => e is GName n && _defs.TryGetValue(n.Name, out var d) ? d.Value : e;
                if (Behind(a) is GBinary { Op: "*" } m && Fold(new GBinary("*", Behind(m.A), Behind(m.B)), b) is { } fold) return fold;
                return Bin("-", a, b);
            }

            /// <summary>Whole numbers divide towards zero.</summary>
            private GExpr Whole(GExpr x)
            {
                if (x is GNum n) return Num(Math.Truncate(n.Value));
                x = Hoist(x);
                return If(Bin("<", x, Zero), Neg(Call("floor", Neg(x))), Call("floor", x));
            }

            // ── matrices ──────────────────────────────────────────────────────

            private static LVal Matrix(GlslType t, params MatFactor[] f) => new(t, Array.Empty<GExpr>(), f.ToList());
            private static GExpr Radians(GExpr degrees) => degrees is GNum n ? Num(n.Value * (Math.PI / 180)) : Bin("/", Bin("*", degrees, new GName(Pi)), Num(180));

            private LVal MatOperator(string op, LVal a, LVal b, int line)
            {
                bool ma = a.Factors != null, mb = b.Factors != null;
                if (op == "/" && ma && GlslProgram.Size(b.T) == 1) { op = "*"; b = Scalar(Bin("/", One, b.E)); }
                if (op != "*") throw No($"'{op}' with a matrix", line);
                if (ma && mb)
                {
                    if (a.T != b.T) throw No($"a {GlslRunner.Word(a.T)} times a {GlslRunner.Word(b.T)}", line);
                    return a with { Factors = a.Factors!.Concat(b.Factors!).ToList() };
                }
                var m = ma ? a : b;
                var v = ma ? b : a;
                if (GlslProgram.Size(v.T) == 1)
                {
                    if (m.T == GlslType.Mat4) throw No("a number times a mat4", line);
                    return m with { Factors = m.Factors!.Append(new MatFactor(MatKind.Scale, v.E, null, null)).ToList() };
                }
                if (GlslProgram.Size(v.T) != GlslRunner.Side(m.T)) throw No($"a {GlslRunner.Word(a.T)} times a {GlslRunner.Word(b.T)}", line);
                // v * (A B) = (v A) B, (A B) * v = A (B v).
                foreach (var f in ma ? Enumerable.Reverse(m.Factors!) : m.Factors!) v = Apply(f, v, ma, line);
                return v;
            }

            private LVal Apply(MatFactor f, LVal v, bool column, int line)
            {
                switch (f.Kind)
                {
                    case MatKind.Turn:
                    {
                        var angle = column ? Neg(f.B!) : f.B!;
                        return v with { Parts = v.Parts.Select((p, k) => k == 0 ? Call(GlslRunner.Turn, p, f.A!, angle) : p).ToArray() };
                    }
                    case MatKind.Scale:
                    {
                        var s = v.T == GlslType.Vec2 ? Hoist(f.A!) : f.A!;
                        return v with { Parts = v.Parts.Select((p, k) => v.T == GlslType.Vec4 && k == 1 ? p : Bin("*", p, s)).ToArray() };
                    }
                    case MatKind.Move:
                        if (!column) throw No("a row vector times a shift", line);
                        return v with { Parts = new[] { Bin("+", v.Parts[0], IsNum(v.Parts[1], 1) ? f.A! : Bin("*", f.A!, v.Parts[1])), v.Parts[1] } };
                    default:
                    {
                        var cols = f.Columns!;
                        if (!column) return From(v.T, cols.Select(c => Dot(v, c)).ToArray());
                        var x = Components(v);
                        LVal? sum = null;
                        for (int i = 0; i < cols.Length; i++)
                        {
                            var term = Operator("*", cols[i], Scalar(x[i]), line);
                            sum = sum == null ? term : Operator("+", sum, term, line);
                        }
                        return sum!;
                    }
                }
            }

            private LVal Construct(GlslType t, LVal[] a, int line)
            {
                if (GlslProgram.Size(t) == 1)
                {
                    if (a.Length != 1 || a[0].Factors != null) throw No($"{GlslRunner.Word(t)} of {a.Length} values", line);
                    var x = Components(a[0])[0];
                    if (t == GlslType.Bool) return Scalar(a[0].T == GlslType.Bool ? x : Bin("!=", x, Zero), t);
                    return Scalar(t == GlslType.Int && a[0].T == GlslType.Float ? Whole(x) : x, t);
                }
                if (GlslProgram.IsMat(t))
                {
                    int side = GlslRunner.Side(t);
                    if (a.Length == 1 && GlslProgram.Size(a[0].T) == 1) return Matrix(t, new MatFactor(MatKind.Scale, a[0].E, null, null));
                    if (a.Length == 1 && a[0].Factors != null)
                    {
                        // The turn and scale part of a mat4 as a mat3, or the other way round.
                        if (a[0].T == t) return a[0];
                        if (t == GlslType.Mat2 || a[0].T == GlslType.Mat2 || a[0].Factors!.Any(f => f.Kind is MatKind.Move or MatKind.Columns)) throw No($"{GlslRunner.Word(t)} of a {GlslRunner.Word(a[0].T)}", line);
                        return a[0] with { T = t };
                    }
                    var all = a.SelectMany(v => v.Factors != null ? throw No($"{GlslRunner.Word(t)} of a matrix and more", line) : Components(v)).ToArray();
                    if (all.Length != side * side) throw No($"{GlslRunner.Word(t)} of {all.Length} values", line);
                    return Matrix(t, new MatFactor(MatKind.Columns, null, null,
                        Enumerable.Range(0, side).Select(c => From(GlslRunner.VecOf(side), all.Skip(c * side).Take(side).Select(Hoist).ToArray())).ToArray()));
                }
                int n = GlslProgram.Size(t);
                if (a.Any(v => v.Factors != null)) throw No($"{GlslRunner.Word(t)} of a matrix", line);
                if (a.Length == 1 && GlslProgram.Size(a[0].T) == 1) { var s = Hoist(a[0].E); return From(t, Enumerable.Repeat(s, n).ToArray()); }
                // Keep a vec3 whole: vec4(v, w), vec3(v4).
                if (a[0].T == GlslType.Vec3 && (t == GlslType.Vec3 || t == GlslType.Vec4 && a.Length == 2 && GlslProgram.Size(a[1].T) == 1))
                    return t == GlslType.Vec3 ? a[0] : new LVal(t, new[] { a[0].E, a[1].E });
                if (a[0].T == GlslType.Vec4 && t == GlslType.Vec3) return new LVal(t, new[] { a[0].E });
                var parts = a.SelectMany(Components).ToArray();
                if (parts.Length < n || a.Length > 1 && parts.Length - GlslProgram.Size(a[^1].T) >= n) throw No($"{GlslRunner.Word(t)} of {parts.Length} values", line);
                return From(t, parts.Take(n).ToArray());
            }

            // ── functions ─────────────────────────────────────────────────────

            private GExpr Dot(LVal a, LVal b)
            {
                if (a.T == GlslType.Vec3) return Call("dot", a.E, b.E);
                if (a.T == GlslType.Vec4) return Bin("+", Call("dot", a.Parts[0], b.Parts[0]), Bin("*", a.Parts[1], b.Parts[1]));
                if (a.T == GlslType.Vec2) return Bin("+", Bin("*", a.Parts[0], b.Parts[0]), Bin("*", a.Parts[1], b.Parts[1]));
                return Bin("*", a.E, b.E);
            }

            private LVal Length(LVal a)
            {
                if (a.T == GlslType.Vec3) return Scalar(Call("length", a.E));
                if (GlslProgram.Size(a.T) == 1) return Scalar(Call("abs", a.E));
                a = a with { Parts = a.Parts.Select(Hoist).ToArray() };
                return Scalar(Call("sqrt", Dot(a, a)));
            }

            /// <summary>A function of numbers, component by component.</summary>
            private LVal Each(LVal[] a, Func<GExpr[], GExpr> f, int line)
            {
                var big = a.FirstOrDefault(v => GlslProgram.Size(v.T) > 1);
                if (big == null) return Scalar(f(a.Select(v => v.E).ToArray()));
                var c = a.Select(v => GlslProgram.Size(v.T) == 1 ? Enumerable.Repeat(Hoist(v.E), GlslProgram.Size(big.T)).ToArray()
                    : v.T == big.T ? Components(v) : throw No($"a {GlslRunner.Word(v.T)} with a {GlslRunner.Word(big.T)}", line)).ToArray();
                return From(big.T, Enumerable.Range(0, GlslProgram.Size(big.T)).Select(i => f(c.Select(v => v[i]).ToArray())).ToArray());
            }

            private LVal Builtin(string name, LVal[] a, int line)
            {
                if (GlslProgram.TypeOf(name, out var type)) return Construct(type, a, line);
                if (a.Any(v => v.Factors != null)) return MatFunction(name, a, line);
                if (a.Any(v => v.T == GlslType.Bool)) throw No($"'{name}' of true or false", line);
                LVal Two(Func<GExpr, GExpr, GExpr> f) => Each(a, v => f(v[0], v[1]), line);
                // Its argument is written twice.
                GExpr H(GExpr e) => Hoist(e);
                switch (name, a.Length)
                {
                    case ("sin" or "cos" or "tan" or "asin" or "acos" or "atan" or "sinh" or "cosh" or "tanh" or "exp" or "log" or "sqrt" or "abs", 1):
                        return new LVal(a[0].T == GlslType.Int && name != "abs" ? GlslType.Float : a[0].T, a[0].Parts.Select(p => Call(name, p)).ToArray());
                    case ("atan", 2): return Two((y, x) => Call("atan2", y, x));
                    case ("radians", 1): return new LVal(Float(a[0].T), a[0].Parts.Select((p, k) => IsVec(p) ? Bin("*", p, Num(Math.PI / 180)) : Radians(p)).ToArray());
                    case ("degrees", 1): return new LVal(Float(a[0].T), a[0].Parts.Select(p => Bin("*", p, Num(180 / Math.PI))).ToArray());
                    case ("pow", 2): return Two((x, y) => IsNum(y, 1) ? x : Call("pow", x, y));
                    case ("exp2", 1): return Each(a, v => Call("pow", Num(2), v[0]), line);
                    case ("log2", 1): return Each(a, v => Bin("/", Call("log", v[0]), Num(Math.Log(2))), line);
                    case ("inversesqrt", 1): return Each(a, v => Bin("/", One, Call("sqrt", v[0])), line);
                    case ("floor", 1): return Each(a, v => Call("floor", v[0]), line);
                    case ("ceil", 1): return Each(a, v => Neg(Call("floor", Neg(v[0]))), line);
                    case ("fract", 1): return Each(a, v => { var x = H(v[0]); return Bin("-", x, Call("floor", x)); }, line);
                    case ("round", 1): return Each(a, v => Call("floor", Bin("+", v[0], Num(0.5))), line);
                    case ("trunc", 1): return Each(a, v => Whole(v[0]), line);
                    case ("sign", 1): return Each(a, v => Call("sign", v[0]), line);
                    case ("mod", 2): return Two((x, y) => { x = H(x); y = H(y); return Bin("-", x, Bin("*", y, Call("floor", Bin("/", x, y)))); });
                    case ("min", 2): return Two((x, y) => Call("min", x, y));
                    case ("max", 2): return Two((x, y) => Call("max", x, y));
                    case ("clamp", 3):
                        if (a[0].T == GlslType.Vec3 && GlslProgram.Size(a[1].T) == 1 && GlslProgram.Size(a[2].T) == 1)
                            return a[0] with { Parts = new GExpr[] { new GCall(ClampAll, H(a[0].E), H(a[1].E), H(a[2].E)) } };
                        return Each(a, v => Clamp(v[0], v[1], v[2]), line);
                    case ("mix", 3): return Operator("+", Operator("*", a[0], Operator("-", Scalar(One), a[2] = Kept(a[2]), line), line), Operator("*", a[1], a[2], line), line);
                    case ("step", 2): return Two((edge, x) => If(Bin("<", x, edge), Zero, One));
                    case ("smoothstep", 3):
                        return Each(a, v =>
                        {
                            var lo = H(v[0]);
                            var t = H(Clamp(Bin("/", Bin("-", v[2], lo), Bin("-", v[1], lo)), Zero, One));
                            return Bin("*", Bin("*", t, t), Bin("-", Num(3), Bin("*", Num(2), t)));
                        }, line);
                    case ("length", 1): return Length(a[0]);
                    case ("distance", 2): return Length(Operator("-", a[0], a[1], line));
                    case ("dot", 2):
                        if (a[0].T != a[1].T) throw No($"dot of a {GlslRunner.Word(a[0].T)} and a {GlslRunner.Word(a[1].T)}", line);
                        return Scalar(Dot(Kept(a[0]), Kept(a[1])));
                    case ("cross", 2) when a[0].T == GlslType.Vec3 && a[1].T == GlslType.Vec3: return a[0] with { Parts = new[] { Call("cross", a[0].E, a[1].E) } };
                    case ("normalize", 1):
                        if (a[0].T == GlslType.Vec3) return a[0] with { Parts = new[] { Call("normalize", a[0].E) } };
                        a[0] = Kept(a[0]);
                        return Operator("/", a[0], Length(a[0]), line);
                    case ("reflect", 2):
                    {
                        var n = Kept(a[1]);
                        return Operator("-", a[0], Operator("*", n, Scalar(Bin("*", Num(2), Dot(n, a[0]))), line), line);
                    }
                    // Fragmentarium's MathUtils.frag: see GlslRunner.
                    case ("rotationMatrix3" or "rotationMatrix", 2) when a[0].T == GlslType.Vec3 && GlslProgram.Size(a[1].T) == 1:
                        return Matrix(name == "rotationMatrix" ? GlslType.Mat4 : GlslType.Mat3, new MatFactor(MatKind.Turn, Keep(a[0].E), Radians(a[1].E), null));
                    case ("rotationMatrixXYZ", 1) when a[0].T == GlslType.Vec3:
                    {
                        var v = Three(a[0].E);
                        return Matrix(GlslType.Mat3, new MatFactor(MatKind.Turn, Vec(One, Zero, Zero), Radians(v[0]), null),
                            new MatFactor(MatKind.Turn, Vec(Zero, One, Zero), Radians(v[1]), null), new MatFactor(MatKind.Turn, Vec(Zero, Zero, One), Radians(v[2]), null));
                    }
                    case ("translate", 1) when a[0].T == GlslType.Vec3: return Matrix(GlslType.Mat4, new MatFactor(MatKind.Move, Keep(a[0].E), null, null));
                    case ("scale4", 1) when GlslProgram.Size(a[0].T) == 1: return Matrix(GlslType.Mat4, new MatFactor(MatKind.Scale, Keep(a[0].E), null, null));
                }
                throw No($"'{name}' with {a.Length} argument{(a.Length == 1 ? "" : "s")} (it is neither GLSL that can be translated nor a function of the script)", line);

                static GlslType Float(GlslType t) => t == GlslType.Int ? GlslType.Float : t;
            }

            // Limits that are numbers in the right order can use clamp; it does not take them the wrong way round.
            private static GExpr Clamp(GExpr x, GExpr lo, GExpr hi)
                => lo is GNum a && hi is GNum b && a.Value <= b.Value ? new GCall("clamp", x, lo, hi) : Call("min", Call("max", x, lo), hi);

            /// <summary>What is left of <see cref="ClampAll"/>, component by component.</summary>
            public static GExpr[] ClampParts(GCall c, GExpr v)
                => new[] { "x", "y", "z" }.Select(f => Clamp(Member(v, f), c.Args[1], c.Args[2])).ToArray();

            private LVal Kept(LVal v) => v with { Parts = v.Parts.Select(Hoist).ToArray() };
            private GExpr Keep(GExpr e) => e is GCall { Name: "normalize" } ? e : Hoist(e);

            private LVal MatFunction(string name, LVal[] a, int line)
            {
                if (name == "transpose" && a.Length == 1)
                    return a[0] with
                    {
                        Factors = Enumerable.Reverse(a[0].Factors!).Select(f => f.Kind switch
                        {
                            MatKind.Turn => f with { B = Neg(f.B!) },
                            MatKind.Scale => f,
                            MatKind.Columns => f with { Columns = Enumerable.Range(0, f.Columns!.Length).Select(r => From(f.Columns[0].T, f.Columns.Select(c => Components(c)[r]).ToArray())).ToArray() },
                            _ => throw No("transpose of a shift", line),
                        }).ToList(),
                    };
                throw No($"'{name}' of a matrix", line);
            }
        }

        /// <summary>A statement as text, to compare two of them.</summary>
        private static class GlslText
        {
            public static string Of(GStmt? s) => s switch
            {
                null => "",
                GBlock b => string.Concat(b.Body.Select(Of)),
                GDecl d => $"{d.Type} {d.Name} = {Of(d.Init)};",
                GDo e => Of(e.Expr) + ";",
                GIf i => $"if ({Of(i.If)}) {{{Of(i.Then)}}} else {{{Of(i.Else)}}}",
                GLoop l => $"for ({Of(l.First)}{Of(l.While)};{Of(l.Next)}) {{{Of(l.Body)}}}",
                GReturn r => $"return {Of(r.Value)};",
                _ => s.GetType().Name + ";",
            };

            private static string Of(GExpr? e) => e switch
            {
                null => "",
                GNum n => n.Value.ToString("R", CultureInfo.InvariantCulture),
                GName n => $"<{n.Name}>",
                GUnary u => $"({u.Op}{Of(u.A)})",
                GBinary b => $"({Of(b.A)}{b.Op}{Of(b.B)})",
                GCond c => $"({Of(c.If)}?{Of(c.Then)}:{Of(c.Else)})",
                GCall c => $"{c.Name}({string.Join(",", c.Args.Select(Of))})",
                GMember m => $"{Of(m.Target)}.{m.Field}",
                GIndex x => $"{Of(x.Target)}[{Of(x.Index)}]",
                GAssign a => $"{Of(a.Target)}{a.Op}{Of(a.Value)}",
                _ => "?",
            };

            public static string Swap(string text, string name, string with) => text.Replace($"<{name}>", with);
        }
    }
}
