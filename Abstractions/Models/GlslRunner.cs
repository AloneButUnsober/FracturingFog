// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/GlslRunner.cs
//
// #2231 — evaluates the GLSL subset of GlslSubset.cs in double precision, straight from the script:
// loops, breaks, functions with inout parameters and all. It is slow and exact, which is what the
// translation is checked against: FragmentariumTranslator compares the distance of the bulb text it
// wrote with this at sample points, and says in the import report how well they agree. Nothing here
// runs during a render.
//
// The matrix helpers at the end are not GLSL: scripts take them from Fragmentarium's MathUtils.frag.
// Their meaning (angles in degrees, `v * M` turns v by +angle about the axis, right-handed) was read
// there; see Docs/Resources-Bibliography.md (#fragmentarium-frag-format). No code of theirs is used.

using System;
using System.Collections.Generic;
using System.Linq;

namespace FracturingFog.Models
{
    /// <summary>A GLSL value. Matrices are stored by column, as GLSL does.</summary>
    public readonly struct GVal
    {
        public readonly GlslType T;
        public readonly double X, Y, Z, W;
        public readonly double[]? M;

        public GVal(GlslType t, double x, double y = 0, double z = 0, double w = 0) => (T, X, Y, Z, W, M) = (t, x, y, z, w, null);
        public GVal(GlslType t, double[] m) => (T, X, Y, Z, W, M) = (t, 0, 0, 0, 0, m);

        public static GVal F(double x) => new(GlslType.Float, x);
        public static GVal I(double x) => new(GlslType.Int, x);
        public static GVal B(bool b) => new(GlslType.Bool, b ? 1 : 0);
        public static GVal V3(double x, double y, double z) => new(GlslType.Vec3, x, y, z);

        /// <summary>A value of type <paramref name="t"/> from its components.</summary>
        public static GVal Of(GlslType t, IReadOnlyList<double> v) => GlslProgram.IsMat(t)
            ? new GVal(t, v.ToArray())
            : new GVal(t, v[0], v.Count > 1 ? v[1] : 0, v.Count > 2 ? v[2] : 0, v.Count > 3 ? v[3] : 0);

        public static GVal Zero(GlslType t) => GlslProgram.IsMat(t) ? new GVal(t, new double[GlslProgram.Size(t)]) : new GVal(t, 0);

        public int Size => GlslProgram.Size(T);
        public bool True => X != 0;
        public double this[int i] => M != null ? M[i] : i switch { 0 => X, 1 => Y, 2 => Z, _ => W };

        public GVal With(int i, double v)
        {
            if (M != null) { var m = (double[])M.Clone(); m[i] = v; return new GVal(T, m); }
            return new GVal(T, i == 0 ? v : X, i == 1 ? v : Y, i == 2 ? v : Z, i == 3 ? v : W);
        }

        public bool Finite
        {
            get { for (int i = 0; i < Size; i++) if (!double.IsFinite(this[i])) return false; return true; }
        }
    }

    public sealed class GlslRunner
    {
        /// <summary>Evaluation steps one call of DE may take; more means a loop that does not end.</summary>
        private const int Budget = 2_000_000;

        private readonly GlslProgram _program;
        private readonly Dictionary<string, GVal> _globals = new(StringComparer.Ordinal);
        private Dictionary<string, GVal> _live = null!;
        private int _left = Budget;
        private int _calls;

        /// <summary>Names the raytracers declare for a script, with their value at the start.</summary>
        internal static readonly Dictionary<string, GVal> Provided = new(StringComparer.Ordinal)
            { ["orbitTrap"] = new GVal(GlslType.Vec4, 10000, 10000, 10000, 10000) };

        /// <param name="uniforms">The controls' values, one entry per component.</param>
        public GlslRunner(GlslProgram program, IReadOnlyDictionary<string, double[]> uniforms)
        {
            _program = program;
            foreach (var (n, v) in Provided) _globals[n] = v;
            foreach (var (n, t) in program.Uniforms)
                _globals[n] = uniforms.TryGetValue(n, out var v) && v.Length == GlslProgram.Size(t) ? GVal.Of(t, v) : GVal.Zero(t);
            _live = _globals;
            foreach (var g in program.Globals)
            {
                // A global of the script's renderer may need something outside the subset: it matters
                // only when DE reads it, and then reading it says so.
                try { _globals[g.Name] = g.Init == null ? GVal.Zero(g.Type) : Convert(Eval(g.Init, new()), g.Type, g.Line); }
                catch (GlslUnsupportedException) { _globals.Remove(g.Name); }
            }
            if (program.Functions.TryGetValue("init", out var init) && init.Find(f => f.Params.Count == 0) is { } f0)
                try { Run(f0.Body, new(), out _); }
                catch (GlslUnsupportedException) { }
        }

        /// <summary>Statements all calls of <see cref="Distance"/> have run so far.</summary>
        public long Work { get; private set; }

        /// <summary>The script's distance at a point.</summary>
        public double Distance(double x, double y, double z)
        {
            var de = _program.Functions["DE"].Find(f => f.Params.Count == 1 && f.Params[0].Type == GlslType.Vec3)!;
            _live = new Dictionary<string, GVal>(_globals, StringComparer.Ordinal);
            _left = Budget;
            _calls = 0;
            var v = Call(de, new[] { GVal.V3(x, y, z) }, null, null);
            Work += Budget - _left;
            return v.X;
        }

        /// <summary>Evaluate one expression with these variables.</summary>
        public GVal Evaluate(GExpr e, Dictionary<string, GVal> names)
        {
            _live = names;
            _left = Budget;
            return Eval(e, names);
        }

        // ── statements ────────────────────────────────────────────────────────

        private enum Go { On, Break, Continue, Return }

        private void Spend(int line)
        {
            if (--_left < 0) throw new GlslUnsupportedException("the loop does not come to an end", line);
        }

        private Go Run(GStmt s, Dictionary<string, GVal> v, out GVal result)
        {
            result = default;
            Spend(s.Line);
            switch (s)
            {
                case GBlock b:
                {
                    // A name declared in a block ends with it, and may hide one outside.
                    var hidden = new List<(string Name, bool Had, GVal Old)>();
                    var go = Go.On;
                    foreach (var one in b.Body)
                    {
                        if (one is GDecl d) hidden.Add((d.Name, v.TryGetValue(d.Name, out var old), old));
                        go = Run(one, v, out result);
                        if (go != Go.On) break;
                    }
                    for (int i = hidden.Count - 1; i >= 0; i--)
                        if (hidden[i].Had) v[hidden[i].Name] = hidden[i].Old; else v.Remove(hidden[i].Name);
                    return go;
                }
                case GDecl d:
                    v[d.Name] = d.Init == null ? GVal.Zero(d.Type) : Convert(Eval(d.Init, v), d.Type, d.Line);
                    return Go.On;
                case GDo e: Eval(e.Expr, v); return Go.On;
                case GIf i:
                    if (Eval(i.If, v).True) return Run(i.Then, v, out result);
                    return i.Else != null ? Run(i.Else, v, out result) : Go.On;
                case GLoop l:
                {
                    var firsts = l.First is GBlock fb ? fb.Body : l.First != null ? new[] { l.First } : Array.Empty<GStmt>();
                    foreach (var f in firsts) Run(f, v, out _);
                    while (l.While == null || Eval(l.While, v).True)
                    {
                        Spend(l.Line);
                        var go = Run(l.Body, v, out result);
                        if (go == Go.Break) break;
                        if (go == Go.Return) return go;
                        if (l.Next != null) Eval(l.Next, v);
                    }
                    return Go.On;
                }
                case GBreak: return Go.Break;
                case GContinue: return Go.Continue;
                case GReturn r: if (r.Value != null) result = Eval(r.Value, v); return Go.Return;
                default: throw new GlslUnsupportedException(s.GetType().Name, s.Line);
            }
        }

        private GVal Call(GFunction f, GVal[] args, IReadOnlyList<GExpr>? targets, Dictionary<string, GVal>? caller)
        {
            if (++_calls > 60) throw new GlslUnsupportedException($"'{f.Name}' calls itself", f.Line);
            var v = new Dictionary<string, GVal>(StringComparer.Ordinal);
            for (int i = 0; i < args.Length; i++)
                v[f.Params[i].Name] = f.Params[i].In ? Convert(args[i], f.Params[i].Type, f.Line) : GVal.Zero(f.Params[i].Type);
            Run(f.Body, v, out var result);
            if (targets != null)
                for (int i = 0; i < args.Length; i++)
                    if (f.Params[i].Out) Assign(targets[i], v[f.Params[i].Name], caller!);
            _calls--;
            return f.Type == GlslType.Void ? default : Convert(result, f.Type, f.Line);
        }

        internal static GVal Convert(GVal v, GlslType to, int line)
        {
            if (v.T == to) return v;
            if (to == GlslType.Float && v.T == GlslType.Int) return GVal.F(v.X);
            if (to == GlslType.Int && v.T == GlslType.Int) return v;
            throw new GlslUnsupportedException($"a {Word(v.T)} where a {Word(to)} is needed", line);
        }

        internal static string Word(GlslType t) => t.ToString().ToLowerInvariant();

        // ── expressions ───────────────────────────────────────────────────────

        private GVal Read(string name, Dictionary<string, GVal> v, int line)
            => v.TryGetValue(name, out var x) || _live.TryGetValue(name, out x) ? x
             : throw new GlslUnsupportedException($"'{name}' is not declared in the script", line);

        private GVal Eval(GExpr e, Dictionary<string, GVal> v)
        {
            Spend(e.Line);
            switch (e)
            {
                case GNum n: return new GVal(n.Type, n.Value);
                case GName n: return Read(n.Name, v, n.Line);
                case GUnary u:
                {
                    var a = Eval(u.A, v);
                    return u.Op == "!" ? GVal.B(!a.True) : Map(a, x => -x);
                }
                case GBinary b:
                    if (b.Op == "&&") return GVal.B(Eval(b.A, v).True && Eval(b.B, v).True);
                    if (b.Op == "||") return GVal.B(Eval(b.A, v).True || Eval(b.B, v).True);
                    if (b.Op == ",") { Eval(b.A, v); return Eval(b.B, v); }
                    return Binary(b.Op, Eval(b.A, v), Eval(b.B, v), b.Line);
                case GCond c: return Eval(c.If, v).True ? Eval(c.Then, v) : Eval(c.Else, v);
                case GMember m: return Swizzle(Eval(m.Target, v), m.Field, m.Line);
                case GIndex i: return Index(Eval(i.Target, v), (int)Eval(i.Index, v).X, i.Line);
                case GAssign a:
                {
                    var value = Eval(a.Value, v);
                    if (a.Op != "=") value = Binary(a.Op[..1], Eval(a.Target, v), value, a.Line);
                    Assign(a.Target, value, v);
                    return value;
                }
                case GCall c:
                {
                    var args = new GVal[c.Args.Count];
                    for (int i = 0; i < args.Length; i++) args[i] = Eval(c.Args[i], v);
                    if (_program.Functions.TryGetValue(c.Name, out var fs) && Pick(fs, args.Select(a => a.T).ToArray()) is { } f)
                        return Call(f, args, c.Args, v);
                    return Builtin(c.Name, args, c.Line);
                }
                default: throw new GlslUnsupportedException(e.GetType().Name, e.Line);
            }
        }

        /// <summary>The overload these arguments call: an exact fit first, then with ints as floats.</summary>
        internal static GFunction? Pick(List<GFunction> fs, GlslType[] args)
            => fs.Find(f => f.Params.Count == args.Length && f.Params.Select((p, i) => p.Type == args[i]).All(x => x))
            ?? fs.Find(f => f.Params.Count == args.Length && f.Params.Select((p, i) => p.Type == args[i] || p.Type == GlslType.Float && args[i] == GlslType.Int).All(x => x));

        /// <summary>The component numbers of a swizzle, or null when it is not one.</summary>
        internal static int[]? Parts(string field, int size)
        {
            if (field.Length is 0 or > 4) return null;
            foreach (string set in new[] { "xyzw", "rgba", "stpq" })
            {
                var at = field.Select(ch => set.IndexOf(ch)).ToArray();
                if (at.All(i => i >= 0 && i < size)) return at;
            }
            return null;
        }

        private static GVal Swizzle(GVal a, string field, int line)
        {
            var at = GlslProgram.IsVec(a.T) ? Parts(field, a.Size) : null;
            if (at == null) throw new GlslUnsupportedException($"'.{field}' of a {Word(a.T)}", line);
            return at.Length == 1 ? GVal.F(a[at[0]]) : GVal.Of(VecOf(at.Length), at.Select(i => a[i]).ToArray());
        }

        internal static GlslType VecOf(int n) => n switch { 1 => GlslType.Float, 2 => GlslType.Vec2, 3 => GlslType.Vec3, _ => GlslType.Vec4 };
        internal static int Side(GlslType m) => m switch { GlslType.Mat2 => 2, GlslType.Mat3 => 3, _ => 4 };

        private static GVal Index(GVal a, int i, int line)
        {
            if (GlslProgram.IsVec(a.T) && i >= 0 && i < a.Size) return GVal.F(a[i]);
            if (GlslProgram.IsMat(a.T) && i >= 0 && i < Side(a.T))
                return GVal.Of(VecOf(Side(a.T)), Enumerable.Range(0, Side(a.T)).Select(k => a[i * Side(a.T) + k]).ToArray());
            throw new GlslUnsupportedException($"[{i}] of a {Word(a.T)}", line);
        }

        private void Assign(GExpr target, GVal value, Dictionary<string, GVal> v)
        {
            switch (target)
            {
                case GName n:
                {
                    var old = Read(n.Name, v, n.Line);
                    (v.ContainsKey(n.Name) ? v : _live)[n.Name] = Convert(value, old.T, n.Line);
                    return;
                }
                case GMember m:
                {
                    var old = Eval(m.Target, v);
                    var at = GlslProgram.IsVec(old.T) ? Parts(m.Field, old.Size) : null;
                    if (at == null || at.Length != value.Size) throw new GlslUnsupportedException($"writing '.{m.Field}'", m.Line);
                    for (int i = 0; i < at.Length; i++) old = old.With(at[i], value[i]);
                    Assign(m.Target, old, v);
                    return;
                }
                case GIndex x:
                {
                    var old = Eval(x.Target, v);
                    int i = (int)Eval(x.Index, v).X;
                    if (!GlslProgram.IsVec(old.T) || i < 0 || i >= old.Size) throw new GlslUnsupportedException("writing one column of a matrix", x.Line);
                    Assign(x.Target, old.With(i, value.X), v);
                    return;
                }
                default: throw new GlslUnsupportedException("writing to something that is not a variable", target.Line);
            }
        }

        private static GVal Map(GVal a, Func<double, double> f)
        {
            if (a.M != null) return new GVal(a.T, a.M.Select(f).ToArray());
            return a.Size switch
            {
                1 => new GVal(a.T == GlslType.Bool ? GlslType.Int : a.T, f(a.X)),
                2 => new GVal(a.T, f(a.X), f(a.Y)),
                3 => new GVal(a.T, f(a.X), f(a.Y), f(a.Z)),
                _ => new GVal(a.T, f(a.X), f(a.Y), f(a.Z), f(a.W)),
            };
        }

        /// <summary>Component by component; a scalar goes with every component of the other.</summary>
        private static GVal Zip(GVal a, GVal b, Func<double, double, double> f, int line)
        {
            if (a.Size == 1 && b.Size == 1) return new GVal(a.T == GlslType.Int && b.T == GlslType.Int ? GlslType.Int : GlslType.Float, f(a.X, b.X));
            if (a.Size != 1 && b.Size != 1 && a.T != b.T) throw new GlslUnsupportedException($"a {Word(a.T)} with a {Word(b.T)}", line);
            var t = a.Size == 1 ? b.T : a.T;
            int n = GlslProgram.Size(t);
            var v = new double[n];
            for (int i = 0; i < n; i++) v[i] = f(a.Size == 1 ? a.X : a[i], b.Size == 1 ? b.X : b[i]);
            return GVal.Of(t, v);
        }

        private static GVal Binary(string op, GVal a, GVal b, int line)
        {
            switch (op)
            {
                case "+": return Zip(a, b, (x, y) => x + y, line);
                case "-": return Zip(a, b, (x, y) => x - y, line);
                case "*":
                    if (GlslProgram.IsMat(a.T) && b.Size > 1 || GlslProgram.IsMat(b.T) && a.Size > 1) return Product(a, b, line);
                    return Zip(a, b, (x, y) => x * y, line);
                case "/":
                    if (a.T == GlslType.Int && b.T == GlslType.Int) return GVal.I(Math.Truncate(a.X / b.X));
                    return Zip(a, b, (x, y) => x / y, line);
                case "%":
                    if (a.T == GlslType.Int && b.T == GlslType.Int) return GVal.I(a.X - b.X * Math.Truncate(a.X / b.X));
                    throw new GlslUnsupportedException("'%' of something else than whole numbers", line);
                case "<": return GVal.B(a.X < b.X);
                case ">": return GVal.B(a.X > b.X);
                case "<=": return GVal.B(a.X <= b.X);
                case ">=": return GVal.B(a.X >= b.X);
                case "^^": return GVal.B(a.True != b.True);
                case "==": case "!=":
                {
                    bool same = a.Size == b.Size;
                    for (int i = 0; same && i < a.Size; i++) same = a[i] == b[i];
                    return GVal.B(same == (op == "=="));
                }
                default: throw new GlslUnsupportedException($"'{op}'", line);
            }
        }

        private static GVal Product(GVal a, GVal b, int line)
        {
            bool ma = GlslProgram.IsMat(a.T), mb = GlslProgram.IsMat(b.T);
            int n = Side(ma ? a.T : b.T);
            if ((ma ? n : a.Size) != (mb ? Side(b.T) : b.Size)) throw new GlslUnsupportedException($"a {Word(a.T)} times a {Word(b.T)}", line);
            if (ma && mb)
            {
                var m = new double[n * n];
                for (int c = 0; c < n; c++)
                    for (int r = 0; r < n; r++)
                        for (int k = 0; k < n; k++) m[c * n + r] += a[k * n + r] * b[c * n + k];
                return new GVal(a.T, m);
            }
            var v = new double[n];
            for (int i = 0; i < n; i++)
                for (int k = 0; k < n; k++) v[i] += ma ? a[k * n + i] * b[k] : a[k] * b[i * n + k];
            return GVal.Of(VecOf(n), v);
        }

        // ── functions ─────────────────────────────────────────────────────────

        private static double Dot(GVal a, GVal b)
        {
            double s = 0;
            for (int i = 0; i < a.Size; i++) s += a[i] * b[i];
            return s;
        }

        private static GVal Builtin(string name, GVal[] a, int line)
        {
            if (GlslProgram.TypeOf(name, out var type)) return Construct(type, a, line);
            GVal F(Func<double, double> f) => Map(a[0].T == GlslType.Int ? GVal.F(a[0].X) : a[0], f);
            switch (name, a.Length)
            {
                case ("radians", 1): return F(x => x * (Math.PI / 180));
                case ("degrees", 1): return F(x => x * (180 / Math.PI));
                case ("sin", 1): return F(Math.Sin);
                case ("cos", 1): return F(Math.Cos);
                case ("tan", 1): return F(Math.Tan);
                case ("asin", 1): return F(Math.Asin);
                case ("acos", 1): return F(Math.Acos);
                case ("atan", 1): return F(Math.Atan);
                case ("atan", 2): return Zip(a[0], a[1], Math.Atan2, line);
                case ("sinh", 1): return F(Math.Sinh);
                case ("cosh", 1): return F(Math.Cosh);
                case ("tanh", 1): return F(Math.Tanh);
                case ("pow", 2): return Zip(a[0], a[1], Math.Pow, line);
                case ("exp", 1): return F(Math.Exp);
                case ("log", 1): return F(Math.Log);
                case ("exp2", 1): return F(x => Math.Pow(2, x));
                case ("log2", 1): return F(x => Math.Log(x) / Math.Log(2));
                case ("sqrt", 1): return F(Math.Sqrt);
                case ("inversesqrt", 1): return F(x => 1 / Math.Sqrt(x));
                case ("abs", 1): return Map(a[0], Math.Abs);
                case ("sign", 1): return Map(a[0], x => x > 0 ? 1 : x < 0 ? -1 : 0);
                case ("floor", 1): return F(Math.Floor);
                case ("ceil", 1): return F(Math.Ceiling);
                case ("fract", 1): return F(x => x - Math.Floor(x));
                case ("trunc", 1): return F(Math.Truncate);
                case ("round", 1): return F(x => Math.Floor(x + 0.5));
                case ("mod", 2): return Zip(a[0], a[1], (x, y) => x - y * Math.Floor(x / y), line);
                case ("min", 2): return Zip(a[0], a[1], Math.Min, line);
                case ("max", 2): return Zip(a[0], a[1], Math.Max, line);
                case ("clamp", 3): return Zip(Zip(a[0], a[1], Math.Max, line), a[2], Math.Min, line);
                case ("mix", 3):
                    if (a[2].T == GlslType.Bool) break;
                    return Zip(Zip(a[0], Zip(GVal.F(1), a[2], (x, y) => x - y, line), (x, y) => x * y, line), Zip(a[1], a[2], (x, y) => x * y, line), (x, y) => x + y, line);
                case ("step", 2): return Zip(a[0], a[1], (e, x) => x < e ? 0 : 1, line);
                case ("smoothstep", 3):
                {
                    var t = Zip(Zip(a[2], a[0], (x, y) => x - y, line), Zip(a[1], a[0], (x, y) => x - y, line), (x, y) => Math.Clamp(x / y, 0, 1), line);
                    return Map(t, x => x * x * (3 - 2 * x));
                }
                case ("length", 1): return GVal.F(Math.Sqrt(Dot(a[0], a[0])));
                case ("distance", 2): { var d = Zip(a[0], a[1], (x, y) => x - y, line); return GVal.F(Math.Sqrt(Dot(d, d))); }
                case ("dot", 2): return GVal.F(Dot(a[0], a[1]));
                case ("cross", 2): return GVal.V3(a[0].Y * a[1].Z - a[0].Z * a[1].Y, a[0].Z * a[1].X - a[0].X * a[1].Z, a[0].X * a[1].Y - a[0].Y * a[1].X);
                case ("normalize", 1): { double l = Math.Sqrt(Dot(a[0], a[0])); return Map(a[0], x => x / l); }
                case ("reflect", 2): { double d = 2 * Dot(a[1], a[0]); return Zip(a[0], a[1], (x, n) => x - d * n, line); }
                case ("rotationMatrix3", 2): return new GVal(GlslType.Mat3, Rotation(a[0], a[1].X, 3));
                case ("rotationMatrix", 2): return new GVal(GlslType.Mat4, Rotation(a[0], a[1].X, 4));
                case ("rotationMatrixXYZ", 1):
                    return Product(Product(new GVal(GlslType.Mat3, Rotation(GVal.V3(1, 0, 0), a[0].X, 3)), new GVal(GlslType.Mat3, Rotation(GVal.V3(0, 1, 0), a[0].Y, 3)), line),
                                   new GVal(GlslType.Mat3, Rotation(GVal.V3(0, 0, 1), a[0].Z, 3)), line);
                case ("translate", 1): { var m = Unit(4); m[12] = a[0].X; m[13] = a[0].Y; m[14] = a[0].Z; return new GVal(GlslType.Mat4, m); }
                case ("scale4", 1): { var m = Unit(4); m[0] = m[5] = m[10] = a[0].X; return new GVal(GlslType.Mat4, m); }
                // The translation's own words, never a script's: a turn by an angle in radians.
                case ("atan2", 2): return Zip(a[0], a[1], Math.Atan2, line);
                case (Turn, 3): return Product(a[0], new GVal(GlslType.Mat3, Rotation(Map(a[1], x => x / Math.Sqrt(Dot(a[1], a[1]))), a[2].X * (180 / Math.PI), 3)), line);
                case (Fold, 2): return Map(a[0], x => Math.Abs(x) > a[1].X ? Math.Sign(x) * 2 * a[1].X - x : x);
            }
            throw new GlslUnsupportedException($"'{name}' with {a.Length} argument{(a.Length == 1 ? "" : "s")} (it is neither GLSL that can be translated nor a function of the script)", line);
        }

        /// <summary>rot(v, axis, angle) and boxfold(v, limit) of the bulb language, in translated text.</summary>
        internal const string Turn = "$rot", Fold = "$boxfold";

        private static double[] Unit(int n) { var m = new double[n * n]; for (int i = 0; i < n; i++) m[i * n + i] = 1; return m; }

        // Column c holds what `v * M` puts into component c: row c of the right-handed rotation.
        private static double[] Rotation(GVal axis, double degrees, int n)
        {
            double c = Math.Cos(degrees * (Math.PI / 180)), s = Math.Sin(degrees * (Math.PI / 180)), k = 1 - c;
            double x = axis.X, y = axis.Y, z = axis.Z;
            var m = Unit(n);
            (m[0], m[1], m[2]) = (c + k * x * x, k * x * y - s * z, k * x * z + s * y);
            (m[n], m[n + 1], m[n + 2]) = (k * x * y + s * z, c + k * y * y, k * y * z - s * x);
            (m[2 * n], m[2 * n + 1], m[2 * n + 2]) = (k * x * z - s * y, k * y * z + s * x, c + k * z * z);
            return m;
        }

        private static GVal Construct(GlslType t, GVal[] a, int line)
        {
            int n = GlslProgram.Size(t);
            if (n == 1)
            {
                if (a.Length != 1) throw new GlslUnsupportedException($"{Word(t)} of {a.Length} values", line);
                double x = a[0][0];
                return new GVal(t, t == GlslType.Int ? Math.Truncate(x) : t == GlslType.Bool ? (x != 0 ? 1 : 0) : x);
            }
            if (GlslProgram.IsMat(t))
            {
                int side = Side(t);
                if (a.Length == 1 && a[0].Size == 1) return Map(new GVal(t, Unit(side)), x => x * a[0].X);
                if (a.Length == 1 && GlslProgram.IsMat(a[0].T))
                {
                    int from = Side(a[0].T);
                    var m = Unit(side);
                    for (int c = 0; c < Math.Min(side, from); c++) for (int r = 0; r < Math.Min(side, from); r++) m[c * side + r] = a[0][c * from + r];
                    return new GVal(t, m);
                }
            }
            else if (a.Length == 1 && a[0].Size == 1) return GVal.Of(t, Enumerable.Repeat(a[0].X, n).ToArray());
            var parts = new List<double>();
            foreach (var v in a) for (int i = 0; i < v.Size && parts.Count < n; i++) parts.Add(v[i]);
            if (parts.Count != n) throw new GlslUnsupportedException($"{Word(t)} of {parts.Count} values", line);
            return GVal.Of(t, parts);
        }
    }
}
