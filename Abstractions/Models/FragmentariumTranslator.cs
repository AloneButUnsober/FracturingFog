// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/FragmentariumTranslator.cs
//
// #2231 — translate the distance function of a Fragmentarium script, float DE(vec3 pos), into the
// three texts of a User Bulb: the step, the running derivative and the distance.
//
// A User Bulb repeats z -> step(z, c, n) with one more number, dr, beside it. So the script's loop has
// to be of that kind, and this file finds out whether it is:
//   - what the loop carries from pass to pass is one vec3 (z), at most one number (dr), and things
//     that follow from those: a counter, a power of a constant, a value like r = length(z);
//   - the result is either worked out from what the loop leaves (escape-time and KIFS scripts; the
//     bulb then takes its distance once, at the end of the orbit), or it is the smallest of a value
//     per pass (Pupukuusikko's Amazing Octahedron is one; the bulb then keeps the smallest);
//   - the loop ends after a fixed number of passes, or when |z| passes a limit.
// Anything else is refused, naming what stands in the way. The script's own derivative and distance
// are kept as they are, so the shape is the script's and its controls keep working; FF's own
// estimators (Numerical runs on the graphics card) can be chosen afterwards.
//
// Fragmentarium: Mikael Hvidtfeldt Christensen (Syntopia); see Docs/Resources-Bibliography.md
// (#fragmentarium-frag-format). Amazing Octahedron: #pupukuusikko-amazing-octahedron.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace FracturingFog.Models
{
    /// <summary>The distance function of a script as User Bulb text, and what to set beside it.</summary>
    public sealed class FragTranslation
    {
        public string Step { get; init; } = "";
        public string DrBody { get; init; } = "";
        public string DistanceBody { get; init; } = "";
        /// <summary>The distance is taken once, after the last step, not as the smallest of all.</summary>
        public bool AtEnd { get; init; }
        /// <summary>The orbit stops beyond this |z|; 0 = never.</summary>
        public double MaxZ { get; init; }
        /// <summary>Steps, as many as the script's loop does at the imported values.</summary>
        public int Iterations { get; init; }
        /// <summary>The switch and the constant of "Julia ? JuliaC : pos", when the script has it.</summary>
        public string? JuliaSwitch { get; init; }
        public string? JuliaConstant { get; init; }
        /// <summary>The script's controls the texts use.</summary>
        public IReadOnlySet<string> Uses { get; init; } = new HashSet<string>();
        /// <summary>Controls whose value set <see cref="MaxZ"/> or <see cref="Iterations"/>.</summary>
        public IReadOnlySet<string> SetsMaxZ { get; init; } = new HashSet<string>();
        public IReadOnlySet<string> SetsIterations { get; init; } = new HashSet<string>();
        public bool WritesOrbitTrap { get; init; }
        /// <summary>What is not exactly as in the script.</summary>
        public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
        /// <summary>Points compared with the script; those with the same distance, and within 5 %.</summary>
        public int Points { get; init; }
        public int Same { get; init; }
        public int Close { get; init; }
        /// <summary>How far the surface reaches from the origin: 0 when no ray met it, infinity when it
        /// goes on beyond <see cref="FragmentariumTranslator.Outside"/>.</summary>
        public double Reach { get; init; }
    }

    public static partial class FragmentariumTranslator
    {
        /// <summary>The share of sample points whose distance has to be within 5 % of the script's.</summary>
        public const double LeastClose = 0.5;

        /// <summary>Steps a User Bulb can do (the editor's limits).</summary>
        public const int LeastSteps = 2, MostSteps = 64;

        /// <summary>Where the rays that look for the surface start.</summary>
        public const double Outside = 40;

        private const int CheckPoints = 200, FewestPoints = 20;
        /// <summary>Statements of the script each half of the check may run: a second or two. A usual
        /// script needs a tenth of it.</summary>
        private const long CheckWork = 15_000_000;
        private const int MaxPasses = 100_000;

        /// <summary>Translate <paramref name="code"/>. <paramref name="names"/> gives the User Bulb
        /// parameters of each control (one per component), <paramref name="values"/> the value of every
        /// control, including those that became FF settings. False with the reason when it cannot.</summary>
        public static bool TryTranslate(string code, IReadOnlyDictionary<string, string[]> names, IReadOnlyDictionary<string, double[]> values,
            out FragTranslation? translation, out string? refusal)
        {
            translation = null;
            refusal = null;
            try
            {
                var program = GlslProgram.Parse(code);
                if (!program.Functions.TryGetValue("DE", out var des) || des.Find(f => f.Params.Count == 1 && f.Params[0].Type == GlslType.Vec3 && f.Type == GlslType.Float) is not { } de)
                {
                    refusal = "the script has no distance function 'float DE(vec3 pos)'.";
                    return false;
                }
                // A loop of a fixed count inside another is written out; when that leaves no loop at all,
                // the loop of a fixed count is the one over the iterations.
                var low = new Lowering(program, names, values, unrollFirst: true);
                GExpr? result = null;
                GlslUnsupportedException? why = null;
                try { result = low.Run(de); }
                catch (GlslUnsupportedException ex) { why = ex; }
                if (!low.HasLoop)
                {
                    low = new Lowering(program, names, values, unrollFirst: false);
                    result = low.Run(de);
                    if (!low.HasLoop) throw new GlslUnsupportedException("DE has no loop: it is one fixed shape, and a User Bulb needs a step to repeat", de.Line);
                }
                else if (why != null) throw why;
                translation = new Shape(program, low, result!, names, values).Translate();
                return true;
            }
            catch (GlslUnsupportedException ex) { refusal = ex.Message.TrimEnd('.') + "."; return false; }
            finally { _current = null; }
        }

        /// <summary>A value that has to be known and is not, in the text being written.</summary>
        private sealed class MissingException : Exception
        {
            public string Name { get; }
            public MissingException(string name) : base(name) => Name = name;
        }

        /// <summary>One of the three texts: definitions in order, then the value.</summary>
        private sealed class Body
        {
            public readonly List<(string Id, GExpr Value)> Lines = new();
            public GExpr Result = Zero;

            public GVal Run(Dictionary<string, GVal> names)
            {
                foreach (var (id, v) in Lines) names[id] = Calculator.Evaluate(v, names);
                return Calculator.Evaluate(Result, names);
            }
        }

        private enum ExitKind { Top, End, Middle }

        private sealed class Shape
        {
            private readonly GlslProgram _program;
            private readonly Lowering _low;
            private readonly GExpr _result;
            private readonly IReadOnlyDictionary<string, string[]> _names;
            private readonly IReadOnlyDictionary<string, double[]> _values;
            private readonly List<string> _notes = new();
            private readonly Dictionary<string, Cell> _in = new(StringComparer.Ordinal), _out = new(StringComparer.Ordinal);
            private readonly Dictionary<string, HashSet<string>> _leaves = new(StringComparer.Ordinal);
            /// <summary>Value at the start of pass n, for what depends on n alone.</summary>
            private readonly Dictionary<Cell, GExpr> _closed = new();
            /// <summary>Value at the start of a pass, from z and dr there.</summary>
            private readonly Dictionary<Cell, GExpr> _derived = new();
            private readonly Dictionary<string, GExpr> _turnedBack = new(StringComparer.Ordinal);
            private Cell _z = null!;
            private Cell? _dr, _min;
            private string _zEnd = "", _drEnd = "";
            private Exit? _exit;
            private ExitKind _exitKind;
            private double _maxZ;
            private int _passes;
            private readonly bool _juliaOn;
            private readonly double[] _juliaC = new double[3];

            public Shape(GlslProgram program, Lowering low, GExpr result, IReadOnlyDictionary<string, string[]> names, IReadOnlyDictionary<string, double[]> values)
            {
                (_program, _low, _result, _names, _values) = (program, low, result, names, values);
                foreach (var c in low.Cells) { _in[c.In] = c; _out[c.Out] = c; }
                if (low.Julia is { } j)
                {
                    _juliaOn = values.TryGetValue(j.Switch, out var on) && on[0] != 0;
                    if (values.TryGetValue(j.Constant, out var jc) && jc.Length == 3) _juliaC = jc;
                }
            }

            private static GlslUnsupportedException No(string what, int line = 0) => new(what, line);

            // ── what depends on what ──────────────────────────────────────────

            private HashSet<string> Leaves(GExpr e)
            {
                var set = new HashSet<string>(StringComparer.Ordinal);
                Collect(e, set);
                return set;
            }

            private void Collect(GExpr e, HashSet<string> to)
            {
                switch (e)
                {
                    case GName n:
                        if (_low.Defs.TryGetValue(n.Name, out var d))
                        {
                            if (!_leaves.TryGetValue(n.Name, out var l)) _leaves[n.Name] = l = Leaves(d.Value);
                            to.UnionWith(l);
                        }
                        else to.Add(n.Name);
                        break;
                    case GUnary u: Collect(u.A, to); break;
                    case GBinary b: Collect(b.A, to); Collect(b.B, to); break;
                    case GCond c: Collect(c.If, to); Collect(c.Then, to); Collect(c.Else, to); break;
                    case GCall c: foreach (var a in c.Args) Collect(a, to); break;
                    case GMember m: Collect(m.Target, to); break;
                }
            }

            /// <summary>Does it change from pass to pass?</summary>
            private bool Varies(GExpr e) => Leaves(e).Any(n => _in.TryGetValue(n, out var c) && c.Changes);

            /// <summary>The expression with every definition written out; null when that gets long.</summary>
            private GExpr? Pure(GExpr e, int limit = 300)
            {
                int left = limit;
                GExpr? Leaf(string id)
                {
                    if (!_low.Defs.TryGetValue(id, out var d)) return null;
                    if ((left -= Count(d.Value)) < 0) throw new MissingException(id);
                    return Walk(d.Value, Leaf);
                }
                try { return Walk(e, Leaf); }
                catch (MissingException) { return null; }
            }

            /// <summary>The same calculation with other values for some names.</summary>
            private GExpr Copy(GExpr e, Func<string, GExpr?> with)
            {
                var done = new Dictionary<string, GExpr>(StringComparer.Ordinal);
                GExpr? Leaf(string id)
                {
                    if (with(id) is { } w) return w;
                    if (!_low.Defs.TryGetValue(id, out var d)) return null;
                    if (done.TryGetValue(id, out var r)) return r;
                    r = Leaves(new GName(id)).Any(l => with(l) != null) ? _low.Store(d.Base, d.T, Walk(d.Value, Leaf), d.Temp) : new GName(id);
                    return done[id] = r;
                }
                return Walk(e, Leaf);
            }

            // ── the shape of the loop ─────────────────────────────────────────

            public FragTranslation Translate()
            {
                foreach (var c in _low.Cells) if (c.Changes) Close(c);
                CountPasses();

                Follow();
                FindState();
                ChooseExit();

                var step = Extract(_z.After!, StepContext());
                var (distance, atEnd) = Distance();
                bool usesDr = Leaves(distance.Result).Contains(Dr) || distance.Lines.Any(l => Leaves(l.Value).Contains(Dr));
                var dr = _dr != null && usesDr ? Extract(_dr.After!, StepContext()) : new Body { Result = One };

                var texts = new[] { step, dr, distance }.Select(Tidy).ToArray();
                // A step without c is run with c at the Julia constant, whatever the mode: name it when
                // the other two need the point.
                bool Uses(Body b, string n) => b.Lines.Select(l => l.Value).Append(b.Result).SelectMany(Names).Contains(n);
                if (Uses(texts[0], Dr))
                    throw No($"the next point depends on '{_dr!.Name}', a number that changes from pass to pass; the step of a User Bulb has the point alone", _low.LoopLine);
                if (!_juliaOn && !Uses(texts[0], C) && texts.Skip(1).Any(b => Uses(b, C))) texts[0].Result = new GBinary("+", texts[0].Result, new GBinary("*", Zero, new GName(C)));
                var check = Check(texts[0], texts[1], texts[2], atEnd);
                foreach (var (name, x) in _usedSettings.OrderBy(p => p.Key, StringComparer.Ordinal))
                    _notes.Add($"{name} is an FF setting now; inside the distance it stays {string.Join(",", x.Select(q => q.ToString("0.######", CultureInfo.InvariantCulture)))}");
                var uses = new HashSet<string>(StringComparer.Ordinal);
                foreach (var b in texts)
                    foreach (var e in b.Lines.Select(l => l.Value).Append(b.Result))
                        foreach (string n in Names(e)) if (_names.ContainsKey(n)) uses.Add(n);
                return new FragTranslation
                {
                    Step = Print(texts[0], true), DrBody = Print(texts[1], false), DistanceBody = Print(texts[2], false),
                    AtEnd = atEnd, MaxZ = _maxZ, Iterations = _passes,
                    JuliaSwitch = _low.Julia?.Switch, JuliaConstant = _low.Julia?.Constant, Uses = uses,
                    SetsMaxZ = _exit == null ? new() : Leaves(_exit.When).Where(_names.ContainsKey).ToHashSet(StringComparer.Ordinal),
                    SetsIterations = _low.Exits.Where(e => Counts(e.When)).SelectMany(e => Leaves(e.When)).Where(_names.ContainsKey).ToHashSet(StringComparer.Ordinal),
                    WritesOrbitTrap = _low.WritesTrap, Notes = _notes,
                    Points = check.Points, Same = check.Same, Close = check.Close, Reach = check.Reach,
                };
            }

            // i = i + 1 and s = s * 2: known at the start of every pass.
            private void Close(Cell c)
            {
                if (c.Before == null || c.T == GlslType.Vec3 || Varies(c.Before) || Pure(c.After!) is not GBinary b) return;
                bool left = b.A is GName a && a.Name == c.In, right = b.B is GName r && r.Name == c.In;
                var other = left ? b.B : b.A;
                if (left == right || Varies(other)) return;
                var n = new GName(N);
                // Keep the names of the script where it has one for the factor.
                if (c.After is GName id && _low.Defs[id.Name].Value is GBinary direct && direct.Op == b.Op && (left ? direct.B : direct.A) is { } own && !Varies(own)) other = own;
                switch (b.Op)
                {
                    case "+": _closed[c] = Bin("+", c.Before, Bin("*", other, n)); break;
                    case "-" when left: _closed[c] = Bin("-", c.Before, Bin("*", other, n)); break;
                    case "*": _closed[c] = Bin("*", c.Before, Call("pow", other, n)); _factors.Add(c); break;
                    case "/" when left: _closed[c] = Bin("/", c.Before, Call("pow", other, n)); _factors.Add(c); break;
                }
            }

            private readonly HashSet<Cell> _factors = new();

            /// <summary>Is this test about the number of passes alone?</summary>
            private bool Counts(GExpr when) => Leaves(when).All(n => !_in.TryGetValue(n, out var c) || !c.Changes || _closed.ContainsKey(c)) && Leaves(when).All(n => n != Point && n != JuliaPoint);

            private List<Exit> StateExits => _low.Exits.Where(e => !Counts(e.When)).ToList();

            private void CountPasses()
            {
                var counts = _low.Exits.Where(e => Counts(e.When)).Select(e => (Exit: e, Body: Extract(e.When, new Context()))).ToList();
                if (counts.Count == 0) throw No("the loop has no limit on the number of its passes", _low.LoopLine);
                if (counts.Exists(c => c.Exit.Returns != null)) throw No("a 'return' after a certain number of passes", _low.LoopLine);
                for (int n = 0; n <= MaxPasses; n++)
                    foreach (var (exit, body) in counts)
                    {
                        var v = Values(n);
                        if (!body.Run(v).True) continue;
                        // Left in the middle of a pass: what came before it was still done.
                        _passes = exit.AtTop || !exit.Cells.Where((c, i) => c != null && _low.Cells[i].T == GlslType.Vec3 && !(c is GName g && g.Name == _low.Cells[i].In)).Any() ? n : n + 1;
                        if (_passes < LeastSteps) throw No($"at these values the loop does {_passes} pass{(_passes == 1 ? "" : "es")}; a User Bulb does at least {LeastSteps} steps", _low.LoopLine);
                        if (_passes > MostSteps)
                        {
                            _notes.Add($"the loop does {_passes} passes at these values, FF at most {MostSteps} steps");
                            _passes = MostSteps;
                        }
                        return;
                    }
                throw No("the loop does not come to an end", _low.LoopLine);
            }

            /// <summary>The controls, the settings and the pass number, for a calculation.</summary>
            private Dictionary<string, GVal> Values(double n)
            {
                var v = new Dictionary<string, GVal>(StringComparer.Ordinal)
                    { [N] = GVal.F(n), [Pi] = GVal.F(Math.PI), [Time] = GVal.F(0), [C] = GVal.V3(0, 0, 0) };
                foreach (var (name, type) in _program.Uniforms)
                    if (_values.TryGetValue(name, out var x) && x.Length == GlslProgram.Size(type))
                        v[name] = GVal.Of(type is GlslType.Int or GlslType.Bool ? GlslType.Float : type, x);
                return v;
            }

            /// <summary>Variables whose value goes from one pass to the next, as far as the result needs
            /// them. One that is worked out afresh in every pass (r = length(z)) is not among them.</summary>
            private readonly List<Cell> _carried = new();
            private readonly List<Cell> _closedUsed = new();

            private void Follow()
            {
                var seen = new HashSet<(Cell, bool)>();
                var todo = new Queue<(Cell C, bool AtStart)>();
                void Take(GExpr? e)
                {
                    if (e == null) return;
                    foreach (string n in Leaves(e))
                    {
                        bool start = _in.TryGetValue(n, out var c);
                        if ((start || _out.TryGetValue(n, out c)) && c!.Changes) { if (seen.Add((c, start))) todo.Enqueue((c, start)); }
                        else if (n.StartsWith("exit", StringComparison.Ordinal) && n.Contains('$'))
                            foreach (var x in _low.Exits) if (n.StartsWith(x.Key + "$", StringComparison.Ordinal)) { Take(x.When); foreach (var r in x.Returns!) Take(r); }
                    }
                }
                Take(_result);
                while (todo.Count > 0)
                {
                    var (c, start) = todo.Dequeue();
                    if (_closed.ContainsKey(c)) { if (!_closedUsed.Contains(c)) _closedUsed.Add(c); continue; }
                    if (start)
                    {
                        if (c == _min) continue;
                        if (c.Before == null) throw No($"'{c.Name}' has no value before the loop", _low.LoopLine);
                        _carried.Add(c);
                        Take(c.After);
                        continue;
                    }
                    if (c.T != GlslType.Vec3 && Candidate(c.After!, c) is { } x)
                    {
                        if (_min != null) throw No($"two running minima ('{_min.Name}' and '{c.Name}')", _low.LoopLine);
                        if (c.Before == null) throw No($"'{c.Name}' has no value before the loop", _low.LoopLine);
                        _min = c;
                        Take(x);
                        continue;
                    }
                    Take(c.After);
                    int at = _low.Cells.IndexOf(c);
                    foreach (var e in _low.Exits)
                    {
                        // Left before the pass did anything: what the variable holds is the last pass's.
                        bool untouched = e.Cells[at] is GName now && now.Name == c.In
                            && _low.Cells.Select((v, i) => (v, i)).All(p => p.v.T != GlslType.Vec3 || e.Cells[p.i] is GName q && q.Name == p.v.In);
                        if (!untouched) Take(e.Cells[at]);
                    }
                }
            }

            private const double Far = 1e20;

            /// <summary>What a name stands for, one level deep.</summary>
            private GExpr Open(GExpr e)
            {
                while (e is GName n && _low.Defs.TryGetValue(n.Name, out var d)) e = d.Value;
                return e;
            }

            private bool Same(GExpr a, GExpr b) => a.Equals(b) || Open(a).Equals(Open(b)) || Pure(a) is { } p && p.Equals(Pure(b));

            /// <summary>What a pass offers to "d = min(d, x)": x, or <see cref="Far"/> when it leaves d as
            /// it is; null when d is not kept that way.</summary>
            private GExpr? Candidate(GExpr e, Cell d)
            {
                bool Has(GExpr x) => Leaves(x).Contains(d.In);
                switch (e)
                {
                    case GName n when n.Name == d.In: return Num(Far);
                    case GName n when _low.Defs.TryGetValue(n.Name, out var def): return Has(e) ? Candidate(def.Value, d) : null;
                    case GCall { Name: "min" } m:
                    {
                        var (a, b) = Has(m.Args[0]) ? (m.Args[0], m.Args[1]) : (m.Args[1], m.Args[0]);
                        if (!Has(a) || Has(b) || Candidate(a, d) is not { } x) return null;
                        return IsNum(x, Far) ? b : Call("min", x, b);
                    }
                    case GCond c:
                    {
                        // if (x < d) d = x;
                        if (Open(c.If) is GBinary { Op: "<" or "<=" } lt && Open(lt.B) is GName l && l.Name == d.In && !Has(c.Then) && Same(lt.A, c.Then) && Candidate(c.Else, d) is { } rest)
                            return IsNum(rest, Far) ? c.Then : Call("min", c.Then, rest);
                        if (Has(c.If) || Candidate(c.Then, d) is not { } p || Candidate(c.Else, d) is not { } q) return null;
                        return If(c.If, p, q);
                    }
                    default: return null;
                }
            }

            private void FindState()
            {
                var points = _carried.Where(c => c.T == GlslType.Vec3).ToList();
                if (points.Count == 0) throw No("the loop moves no point (vec3) from pass to pass", _low.LoopLine);
                if (points.Count > 1) throw No($"the loop changes more than one point: {string.Join(", ", points.Select(c => $"'{c.Name}'"))}; a User Bulb carries z alone", _low.LoopLine);
                _z = points[0];
                _zEnd = End(_z);
                TurnBack();

                var numbers = _carried.Where(c => c != _z).ToList();
                foreach (var c in numbers.ToList())
                    if (Derive(c)) numbers.Remove(c);
                if (numbers.Count == 1) { _dr = numbers[0]; _drEnd = End(_dr); }
                else if (numbers.Count > 1)
                {
                    // One of them may give the others.
                    foreach (var c in numbers.Where(c => !Leaves(_z.After!).Contains(c.In)))
                    {
                        _dr = c;
                        _drEnd = End(c);
                        if (numbers.All(o => o == c || Derive(o))) return;
                        foreach (var o in numbers) _derived.Remove(o);
                    }
                    throw No($"the loop carries more than a point and one number: {string.Join(", ", numbers.Select(c => $"'{c.Name}'"))} all change from pass to pass", _low.LoopLine);
                }
                else if (_closedUsed.Find(c => _factors.Contains(c) && !Leaves(_z.After!).Contains(c.In)) is { } factor)
                {
                    // s *= Scale: the running derivative of a KIFS.
                    _closed.Remove(factor);
                    _dr = factor;
                    _drEnd = End(factor);
                }
            }

            private string End(Cell c)
            {
                if (c.After is GName n && _low.Defs.ContainsKey(n.Name)) return n.Name;
                c.After = _low.StoreAlways(c.Base, c.T, c.After!);
                return ((GName)c.After).Name;
            }

            // z = rot(w, axis, angle) at the end of a pass: w is z turned back.
            private void TurnBack()
            {
                GExpr z = new GName(_z.In);
                for (string id = _zEnd; _low.Defs.TryGetValue(id, out var d);)
                {
                    if (d.Value is GCall { Name: GlslRunner.Turn } t && t.Args[0] is GName w && !Varies(t.Args[1]) && !Varies(t.Args[2])) z = Call(GlslRunner.Turn, z, t.Args[1], Neg(t.Args[2]));
                    else if (d.Value is GUnary { Op: "-", A: GName u }) { w = u; z = Neg(z); }
                    else return;
                    id = w.Name;
                    if (!_low.Defs.ContainsKey(id)) return;
                    _turnedBack[id] = z;
                }
            }

            /// <summary>r = length(z) at the end of a pass is a value of z alone, so the next pass can
            /// work it out again.</summary>
            private bool Derive(Cell c)
            {
                int left = 200;
                GExpr? Leaf(string id)
                {
                    if (id == _zEnd) return new GName(_z.In);
                    if (_dr != null && id == _drEnd) return new GName(_dr.In);
                    if (_turnedBack.TryGetValue(id, out var t)) return t;
                    if (_low.Defs.TryGetValue(id, out var d))
                    {
                        if (!Varies(new GName(id))) return new GName(id);
                        if ((left -= Count(d.Value)) < 0) throw new MissingException(id);
                        return Walk(d.Value, Leaf);
                    }
                    if (_in.TryGetValue(id, out var cell) && cell.Changes) throw new MissingException(id);
                    return null;
                }
                GExpr later;
                try { later = Walk(c.After!, Leaf); }
                catch (MissingException) { return false; }

                // Is it that before the first pass, too?
                bool same = true;
                var rng = new Random(7);
                try
                {
                    var before = Extract(c.Before!, new Context { FirstPass = true });
                    var after = Extract(later, new Context { FirstPass = true, Pre = Z });
                    for (int i = 0; i < 6 && same; i++)
                    {
                        var v = Values(0);
                        v[Z] = v[C] = GVal.V3(rng.NextDouble() * 4 - 2, rng.NextDouble() * 4 - 2, rng.NextDouble() * 4 - 2);
                        double a = before.Run(new(v)).X, b = after.Run(new(v)).X;
                        same = Math.Abs(a - b) <= 1e-9 * Math.Max(1, Math.Abs(a));
                    }
                }
                catch (MissingException) { same = false; }
                _derived[c] = _low.Store(c.Base, c.T, same ? later : If(Bin("<", new GName(N), One), c.Before!, later), false);
                return true;
            }

            // ── the way out ───────────────────────────────────────────────────

            private ExitKind KindOf(Exit e)
            {
                bool At(Cell? c, bool start)
                    => c == null || e.Cells[_low.Cells.IndexOf(c)] is { } now && (start ? now is GName n && n.Name == c.In : now.Equals(c.After));
                return At(_z, true) && At(_dr, true) ? ExitKind.Top : At(_z, false) && At(_dr, false) ? ExitKind.End : ExitKind.Middle;
            }

            private void ChooseExit()
            {
                var exits = StateExits;
                bool exact = false;
                foreach (var e in exits)
                {
                    var kind = KindOf(e);
                    foreach (var part in Parts(e.When))
                        if (Limit(part, kind, out double limit, out bool sure) && (_exit == null || sure && !exact))
                            (_exit, _exitKind, _maxZ, exact) = (e, kind, limit, sure);
                }
                if (_exit == null && exits.Count > 0 && exits.Exists(e => e.Returns != null))
                    throw No("the loop returns a distance under a condition that is not a limit on the length of the point", exits.Find(e => e.Returns != null)!.Line);
                foreach (var e in exits)
                {
                    if (e != _exit)
                    {
                        if (e.Returns != null) throw No("the loop has more than one way out with a distance of its own", e.Line);
                        _notes.Add($"line {e.Line}: the loop also ends on a condition that is not a limit on the length of the point; it goes on here");
                    }
                    else if (Parts(e.When).Count() > 1) _notes.Add($"line {e.Line}: of the conditions that end the loop, the one on the length of the point is kept");
                }
                if (_exit != null && !exact) _notes.Add($"line {_exit.Line}: the loop ends on a length in the middle of a pass; here the length after the step is tested against {_maxZ:0.###}, which is about the same");

                static IEnumerable<GExpr> Parts(GExpr e) => e is GBinary { Op: "||" } b ? Parts(b.A).Concat(Parts(b.B)) : new[] { e };
            }

            /// <summary>Is this "|z| > limit", or a power of |z|? Tried with numbers, so it does not
            /// matter how the script writes it.</summary>
            private bool Limit(GExpr when, ExitKind kind, out double limit, out bool sure)
            {
                limit = 0;
                sure = kind != ExitKind.Middle;
                if (when is GName w && _low.Defs.TryGetValue(w.Name, out var def)) when = def.Value;
                if (when is not GBinary { Op: ">" or ">=" or "<" or "<=" } b) return false;
                var (big, small) = b.Op[0] == '>' ? (b.A, b.B) : (b.B, b.A);
                if (Varies(small) || !Varies(big)) return false;
                Body? length = null;
                if (sure)
                    try { length = Extract(big, kind == ExitKind.Top ? new Context { Pre = Z, Plain = true } : new Context { Post = true }); }
                    catch (MissingException) { }
                if (length == null)
                {
                    // The point as it was then, whatever pass it is in.
                    sure = false;
                    try { length = Extract(Copy(big, id => id == _z.In || _low.Defs.TryGetValue(id, out var d) && d.T == GlslType.Vec3 && Varies(new GName(id)) ? new GName(Z) : null), new Context()); }
                    catch (Exception ex) when (ex is MissingException or GlslUnsupportedException) { return false; }
                }
                double edge = Extract(small, new Context()).Run(Values(0)).X;
                if (!sure && LimitAfter(big, edge) is { } after) { limit = after; return true; }
                var rng = new Random(11);
                for (int power = 1; power <= 2; power++)
                {
                    double factor = double.NaN;
                    bool fits = true;
                    for (int i = 0; i < 6 && fits; i++)
                    {
                        var v = Values(3);
                        v[C] = GVal.V3(rng.NextDouble(), rng.NextDouble(), rng.NextDouble());
                        v[Dr] = GVal.F(1 + 3 * rng.NextDouble());
                        var z = GVal.V3(rng.NextDouble() * 9 - 4, rng.NextDouble() * 9 - 4, rng.NextDouble() * 9 - 4);
                        v[Z] = z;
                        double f = length.Run(v).X / Math.Pow(Math.Sqrt(z.X * z.X + z.Y * z.Y + z.Z * z.Z), power);
                        if (double.IsNaN(factor)) factor = f;
                        fits = double.IsFinite(f) && f > 0 && Math.Abs(f - factor) <= 1e-9 * factor;
                    }
                    if (!fits) continue;
                    limit = Math.Pow(edge / factor, 1.0 / power);
                    return double.IsFinite(limit) && limit > 0;
                }
                return false;
            }

            /// <summary>How long the point is after a pass in whose middle <paramref name="big"/> just
            /// reaches <paramref name="edge"/>; null when that is not about the same everywhere.</summary>
            private double? LimitAfter(GExpr big, double edge)
            {
                Body middle, step;
                try { (middle, step) = (Extract(big, StepContext()), Extract(_z.After!, StepContext())); }
                catch (Exception ex) when (ex is MissingException or GlslUnsupportedException) { return null; }
                var rng = new Random(13);
                var found = new List<double>();
                for (int i = 0; i < 25; i++)
                {
                    double h = rng.NextDouble() * 2 - 1, a = rng.NextDouble() * 2 * Math.PI, s = Math.Sqrt(1 - h * h);
                    var v = Values(3);
                    v[C] = GVal.V3(rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1);
                    v[Dr] = GVal.F(1);
                    bool Beyond(double r) { v[Z] = GVal.V3(r * s * Math.Cos(a), r * s * Math.Sin(a), r * h); return middle.Run(new(v)).X > edge; }
                    double lo = 1e-3, hi = 1e6;
                    if (Beyond(lo) || !Beyond(hi)) return null;
                    for (int k = 0; k < 60; k++) { double m = Math.Sqrt(lo * hi); if (Beyond(m)) hi = m; else lo = m; }
                    Beyond(hi);
                    var z = step.Run(new(v));
                    found.Add(Math.Sqrt(z.X * z.X + z.Y * z.Y + z.Z * z.Z));
                }
                found.Sort();
                return double.IsFinite(found[^1]) && found[0] > 0 && found[^1] < 3 * found[0] ? found[12] : null;
            }

            private GExpr? AfterOf(string id) => _in.TryGetValue(id, out var c) && c.Changes ? c.After : null;

            /// <summary>The value of something noted at the way out, once the loop is over.</summary>
            private GExpr AtExit(GExpr then) => _exitKind == ExitKind.Top ? Copy(then, AfterOf) : then;

            private GExpr Left(Cell c)
            {
                if (_exit == null || _exitKind == ExitKind.Middle) return c.After!;
                var then = _exit.Cells[_low.Cells.IndexOf(c)]!;
                if (_exitKind == ExitKind.Top) return then is GName n && n.Name == c.In ? c.After! : Copy(then, AfterOf);
                return then.Equals(c.After) ? then : If(_exit.When, then, c.After!);
            }

            // ── the texts ─────────────────────────────────────────────────────

            private sealed class Context
            {
                /// <summary>The name of the point before the step; null: not to be used.</summary>
                public string? Pre;
                /// <summary>The point and dr after the step have names (the distance text).</summary>
                public bool Post;
                /// <summary>dr before the step has a name (the dr text).</summary>
                public bool PreDr;
                /// <summary>Before pass 0: the point is DE's argument, and dr its first value.</summary>
                public bool FirstPass;
                /// <summary>The point as it is, without what the script does to it before the loop.</summary>
                public bool Plain;
            }

            private static Context StepContext() => new() { Pre = Z, PreDr = true };

            private readonly SortedDictionary<string, double[]> _usedSettings = new(StringComparer.Ordinal);

            private GExpr? Known(string id, Context x)
            {
                if (x.Post)
                {
                    if (id == _zEnd) return new GName(Z);
                    if (id == _drEnd) return new GName(Dr);
                    if (_turnedBack.TryGetValue(id, out var t)) return Walk(t, n => n == _z.In ? new GName(Z) : null);
                }
                if (id[0] == '=')
                {
                    if (id.StartsWith(Setting, StringComparison.Ordinal))
                    {
                        int dot = id.LastIndexOf('.');
                        string name = id[Setting.Length..dot];
                        return Num(_values[name][int.Parse(id[(dot + 1)..], CultureInfo.InvariantCulture)]);
                    }
                    if (id == JuliaPoint) return new GName(C);
                    if (id == Point)
                        return !_juliaOn || x.FirstPass ? new GName(C) : throw No("in Julia mode the loop still uses the point itself, and a User Bulb then has the constant alone");
                    return null;
                }
                if (_in.TryGetValue(id, out var c))
                {
                    if (!c.Changes) return c.Before ?? throw No($"'{c.Name}' has no value before the loop", _low.LoopLine);
                    if (c == _z)
                    {
                        if (x.Pre == null) throw new MissingException(id);
                        return x.Plain ? new GName(x.Pre) : x.FirstPass ? First(c, x.Pre) : Start(c, x.Pre, new GName(x.Pre), x.Pre);
                    }
                    if (c == _dr)
                    {
                        if (x.FirstPass) return First(c, x.Pre ?? C);
                        if (!x.PreDr) throw new MissingException(id);
                        return Start(c, x.Pre!, new GName(Dr), "dr" + x.Pre);
                    }
                    if (_closed.TryGetValue(c, out var f)) return f;
                    if (_derived.TryGetValue(c, out var d)) return d;
                    throw new MissingException(id);
                }
                if (_out.TryGetValue(id, out c)) return c.Changes ? Left(c) : c.Before ?? throw No($"'{c.Name}' has no value before the loop", _low.LoopLine);
                if (_exit != null && id.StartsWith(_exit.Key + "$", StringComparison.Ordinal))
                {
                    string what = id[(_exit.Key.Length + 1)..];
                    return AtExit(what == "when" ? _exit.When : _exit.Returns![int.Parse(what["value".Length..], CultureInfo.InvariantCulture)]);
                }
                return null;
            }

            private readonly Dictionary<string, GExpr> _starts = new(StringComparer.Ordinal);

            private GExpr First(Cell c, string pre) => Copy(c.Before!, n => n == Point ? new GName(pre) : null);

            /// <summary>The value at the start of a pass: the one carried over, and before the first pass
            /// what the script starts with.</summary>
            private GExpr Start(Cell c, string pre, GExpr carried, string key)
            {
                if (c == _z ? c.Before is GName { Name: Point } : IsNum(c.Before!, 1)) return carried;
                if (_starts.TryGetValue(key, out var s)) return s;
                return _starts[key] = _low.Store(c.Base, c.T, If(Bin("<", new GName(N), One), First(c, pre), carried), false);
            }

            private Body Extract(GExpr target, Context x)
            {
                var done = new Dictionary<string, GExpr>(StringComparer.Ordinal);
                var body = new Body();
                var lines = new List<(int Order, string Id, GExpr Value)>();
                int depth = 0;
                GExpr? Leaf(string id)
                {
                    if (done.TryGetValue(id, out var r)) return r;
                    if (++depth > 2000) throw No("the distance function is too long", _low.LoopLine);
                    if (Known(id, x) is { } k) r = k is GName same && same.Name == id ? k : Walk(k, n => n is Z or ZPre or C or Dr or N or Time or Pi ? null : Leaf(n));
                    else if (_low.Defs.TryGetValue(id, out var d))
                    {
                        var v = Walk(d.Value, Leaf);
                        if (Trivial(v)) r = v;
                        else { lines.Add((lines.Count, id, v)); r = new GName(id); }
                    }
                    else r = new GName(id);
                    depth--;
                    return done[id] = r;
                }
                body.Result = Walk(target, Leaf);
                body.Lines.AddRange(lines.Select(l => (l.Id, l.Value)));
                return body;
            }

            private (Body, bool AtEnd) Distance()
            {
                if (_min == null)
                {
                    foreach (var x in new[] { new Context { Post = true }, new Context { Post = true, Pre = ZPre } })
                        try { return (Extract(_result, x), true); }
                        catch (MissingException) { }
                    throw No("the distance needs a value from the middle of the last pass that a User Bulb does not keep", _low.LoopLine);
                }

                if (!Rises(_result)) throw No($"what is returned must be the running minimum '{_min.Name}', at most times or plus a constant", _low.LoopLine);
                var candidate = Candidate(_min.After!, _min)!;
                if (_exit != null && _exitKind == ExitKind.End && !_exit.Cells[_low.Cells.IndexOf(_min)]!.Equals(_min.After))
                    candidate = If(_exit.When, Candidate(_exit.Cells[_low.Cells.IndexOf(_min)]!, _min) ?? Num(Far), candidate);
                GExpr Offer(GExpr v) => Copy(_result, n => n == _min.Out ? v : null);
                GExpr WithFirst(GExpr v) => _min.Before is GNum { Value: >= 100 } ? v : If(Bin("<", new GName(N), One), Call("min", Twice(v), _min.Before!), Twice(v));
                GExpr Twice(GExpr v) => Trivial(v) ? v : _low.Store(_min.Base, GlslType.Float, v, false);

                candidate = Twice(candidate);
                foreach (var x in new[] { new Context { Post = true }, new Context { Post = true, Pre = ZPre } })
                    try { return (Extract(Offer(WithFirst(candidate)), x), false); }
                    catch (MissingException) { }
                // Taken before the step: it is the next pass's, and pass 0's comes with the first.
                try
                {
                    var next = Twice(Copy(candidate, AfterOf));
                    var first = Copy(candidate, n => n == _dr?.In ? First(_dr!, ZPre) : null);
                    var body = Extract(Offer(WithFirst(If(Bin("<", new GName(N), One), Call("min", first, next), next))), new Context { Post = true, Pre = ZPre });
                    if (_passes <= LeastSteps) throw No("at these values the loop has too few passes for this kind of distance", _low.LoopLine);
                    _passes--;
                    return (body, false);
                }
                catch (MissingException) { }
                throw No($"the distance '{_min.Name}' needs a value from the middle of a pass that a User Bulb does not keep", _low.LoopLine);
            }

            /// <summary>Does it grow with the running minimum and depend on nothing else of the loop? Then
            /// the smallest of its values is its value at the smallest.</summary>
            private bool Rises(GExpr e)
            {
                bool Fixed(GExpr x) => !Leaves(x).Any(n => _out.TryGetValue(n, out var c) && c.Changes || n.StartsWith("exit", StringComparison.Ordinal) && n.Contains('$'));
                bool Positive(GExpr x) => Fixed(x) && !Leaves(x).Contains(Point) && Extract(x, new Context()).Run(Values(0)).X > 0;
                return e switch
                {
                    GName n when n.Name == _min!.Out => true,
                    GName n when _low.Defs.TryGetValue(n.Name, out var d) => Rises(d.Value),
                    GBinary { Op: "*" } b => Rises(b.A) && Positive(b.B) || Rises(b.B) && Positive(b.A),
                    GBinary { Op: "/" } b => Rises(b.A) && Positive(b.B),
                    GBinary { Op: "+" } b => Rises(b.A) && Fixed(b.B) || Rises(b.B) && Fixed(b.A),
                    GBinary { Op: "-" } b => Rises(b.A) && Fixed(b.B),
                    GCall { Name: "min" or "max" } c => Rises(c.Args[0]) && Fixed(c.Args[1]) || Rises(c.Args[1]) && Fixed(c.Args[0]),
                    GCond c => Fixed(c.If) && (Rises(c.Then) || Fixed(c.Then)) && (Rises(c.Else) || Fixed(c.Else)),
                    _ => false,
                };
            }

            // ── tidying ───────────────────────────────────────────────────────

            private static IEnumerable<string> Names(GExpr e) => e switch
            {
                GName n => new[] { n.Name },
                GUnary u => Names(u.A),
                GBinary b => Names(b.A).Concat(Names(b.B)),
                GCond c => Names(c.If).Concat(Names(c.Then)).Concat(Names(c.Else)),
                // Written out per component later.
                GCall { Name: ClampAll } c when IsVec(c.Args[0]) => c.Args.SelectMany(a => Names(a).Concat(Names(a)).Concat(Names(a))),
                GCall c => c.Args.SelectMany(Names),
                GMember m => Names(m.Target),
                _ => Array.Empty<string>(),
            };

            /// <summary>Put what is used once where it is used, except what the script gave a name.</summary>
            private Body Tidy(Body b)
            {
                var uses = b.Lines.SelectMany(l => Names(l.Value)).Concat(Names(b.Result)).GroupBy(n => n, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
                var put = new Dictionary<string, GExpr>(StringComparer.Ordinal);
                GExpr? Leaf(string id) => put.GetValueOrDefault(id);
                var r = new Body();
                for (int i = 0; i < b.Lines.Count; i++)
                {
                    var (id, raw) = b.Lines[i];
                    if (!uses.ContainsKey(id)) continue;
                    var v = Expand(Walk(raw, Leaf));
                    var def = _low.Defs[id];
                    bool last = b.Result is GName n && n.Name == id;
                    if (Trivial(v) || uses[id] == 1 && (def.Temp || last || Count(v) <= 3) && Count(v) <= 60) put[id] = v;
                    else r.Lines.Add((id, v));
                }
                r.Result = Expand(Walk(b.Result, Leaf));
                // A second look: a simplification may have dropped the last use of a line.
                var used = new HashSet<string>(Names(r.Result), StringComparer.Ordinal);
                for (int i = r.Lines.Count - 1; i >= 0; i--)
                    if (used.Contains(r.Lines[i].Id)) used.UnionWith(Names(r.Lines[i].Value)); else r.Lines.RemoveAt(i);
                return r;

                static GExpr Expand(GExpr e) => e switch
                {
                    GCall { Name: ClampAll } c when IsVec(c.Args[0]) => Three(c),
                    GCall c => new GCall(c.Name, c.Args.Select(Expand).ToArray()),
                    GUnary u => u with { A = Expand(u.A) },
                    GBinary b => b with { A = Expand(b.A), B = Expand(b.B) },
                    GCond c => new GCond(Expand(c.If), Expand(c.Then), Expand(c.Else)),
                    _ => e,
                };
                static GExpr Three(GCall c) { var p = Lowering.ClampParts(c, c.Args[0]); return new GCall("vec3", p[0], p[1], p[2]); }
            }

            // ── the check against the script ──────────────────────────────────

            private (int Points, int Same, int Close, double Reach) Check(Body step, Body dr, Body distance, bool atEnd)
            {
                var script = new GlslRunner(_program, _values);
                var fixedValues = Values(0);
                double Bulb(double x, double y, double z)
                {
                    var p = GVal.V3(x, y, z);
                    var c = _juliaOn ? GVal.V3(_juliaC[0], _juliaC[1], _juliaC[2]) : p;
                    var at = p;
                    double d = 1, best = Far;
                    Dictionary<string, GVal>? last = null;
                    for (int n = 0; n < _passes; n++)
                    {
                        var v = new Dictionary<string, GVal>(fixedValues, StringComparer.Ordinal) { [Z] = at, [C] = c, [N] = GVal.F(n), [Dr] = GVal.F(d) };
                        var next = step.Run(new(v));
                        double grown = dr.Run(new(v)).X;
                        if (!next.Finite || !double.IsFinite(grown)) break;
                        v[ZPre] = at;
                        v[Z] = at = next;
                        v[Dr] = GVal.F(d = grown);
                        if (atEnd) last = v;
                        else if (distance.Run(v).X is var q && q < best) best = q;
                        if (_maxZ > 0 && next.X * next.X + next.Y * next.Y + next.Z * next.Z > _maxZ * _maxZ) break;
                    }
                    return atEnd ? last == null ? Far : distance.Run(last).X : best;
                }

                // How far out the surface goes: from points all round and far away, walk to the nearest
                // part of it, which is about the farthest part on that side.
                double reach = 0;
                var rng = new Random(2231);
                double Script(double x, double y, double z) => script.Distance(x, y, z);
                for (int i = 0; i < 24 && script.Work < CheckWork; i++)
                {
                    double h = rng.NextDouble() * 2 - 1, a = rng.NextDouble() * 2 * Math.PI, s = Math.Sqrt(1 - h * h);
                    double x = Outside * s * Math.Cos(a), y = Outside * s * Math.Sin(a), z = Outside * h, r = Outside, q = 0;
                    for (int k = 0; k < 60; k++)
                    {
                        q = Script(x, y, z);
                        if (!double.IsFinite(q) || q < 0.005) break;
                        double e = Math.Max(1e-6, Math.Min(q, r) * 1e-4);
                        double gx = Script(x + e, y, z) - q, gy = Script(x, y + e, z) - q, gz = Script(x, y, z + e) - q;
                        double g = Math.Sqrt(gx * gx + gy * gy + gz * gz);
                        if (!(g > 0) || !double.IsFinite(g)) break;
                        double go = Math.Min(q * 0.7, 0.2 * r + 0.02) / g;   // far out some estimates are too long
                        (x, y, z) = (x - go * gx, y - go * gy, z - go * gz);
                        r = Math.Sqrt(x * x + y * y + z * z);
                    }
                    if (q < 0.05) reach = Math.Max(reach, r);   // not for a q that is no number
                }

                double size = reach > 0 && reach < Outside ? reach * 1.3 : 2;
                int points = 0, same = 0, close = 0;
                for (int i = 0; i < CheckPoints && (i < FewestPoints || script.Work < 2 * CheckWork); i++)
                {
                    double x = size * (rng.NextDouble() * 2 - 1), y = size * (rng.NextDouble() * 2 - 1), z = size * (rng.NextDouble() * 2 - 1);
                    double a = Script(x, y, z), b = Bulb(x, y, z);
                    if (!double.IsFinite(a)) continue;
                    points++;
                    double off = Math.Abs(a - b);
                    if (off <= 1e-9 * Math.Max(Math.Abs(a), 1e-6)) same++;
                    // On and in the surface both only have to say so.
                    if (off <= 0.05 * Math.Abs(a) || a < 1e-4 && b < 1e-4) close++;
                }
                if (points == 0) throw No("the script's distance is not a number at any point tried");
                if (close < LeastClose * points)
                    throw No($"the translated distance is within 5 % of the script's at only {close} of {points} points, so it is not used");
                return (points, same, close, reach < Outside ? reach : double.PositiveInfinity);
            }

            // ── writing it down ───────────────────────────────────────────────

            // Words with a meaning in the bulb language. A name of the script gets _ after it.
            private static readonly HashSet<string> Taken = new(StringComparer.Ordinal)
                { "t", "c", "n", "de", "offset", "zPre", "pi", "e", "PI", "Pi", "E", "let", "in", "if", "then", "else", "return", "var", "Vec3", "Quat", "double", "int", "float" };

            private string Print(Body b, bool step)
            {
                // Who holds a name, and up to which line. A new value may take the name of one that is
                // no longer read, as an assignment in the script does.
                var last = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = 0; i <= b.Lines.Count; i++)
                    foreach (string n in Names(i < b.Lines.Count ? b.Lines[i].Value : b.Result)) last[n] = i;
                var holds = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (n, s) in new[] { (Z, "z"), (Dr, "dr") }) if (last.ContainsKey(n)) holds[s] = n;
                foreach (var (u, ps) in _names) foreach (string p in ps) if (last.ContainsKey(u)) holds[p] = u;
                var shown = new Dictionary<string, string>(StringComparer.Ordinal)
                    { [Z] = "z", [ZPre] = "zPre", [C] = "c", [N] = "n", [Dr] = "dr", [Time] = "t", [Pi] = "pi" };

                var known = new HashSet<string>(StringComparer.Ordinal) { "z" };
                if (!step) known.Add("dr");
                var text = new StringBuilder();
                for (int i = 0; i < b.Lines.Count; i++)
                {
                    var (id, v) = b.Lines[i];
                    string name = _low.Defs[id].Base;
                    if (name == _z.Base) name = "z";
                    else if (_dr != null && name == _dr.Base) name = "dr";
                    if (Taken.Contains(name)) name += "_";
                    string free = name;
                    for (int k = 2; holds.TryGetValue(free, out string? who) && last.GetValueOrDefault(who, -1) > i; k++) free = name + k;
                    // if (x) z = ...;  when the other case is the value the name had.
                    if (v is GCond { Else: GName old } g && shown.TryGetValue(old.Name, out string? had) && had == free)
                        text.Append("if (").Append(Text(g.If, shown)).Append(") ").Append(free).Append(" = ").Append(Text(g.Then, shown));
                    else text.Append(known.Add(free) ? "var " : "").Append(free).Append(" = ").Append(Text(v, shown));
                    text.Append(";\n");
                    holds[free] = id;
                    shown[id] = free;
                }
                var r = b.Result;
                while (r is GCond c && b.Lines.Count + Count(r) > 12)
                {
                    text.Append("if (").Append(Text(c.If, shown)).Append(") return ").Append(Text(c.Then, shown)).Append(";\n");
                    r = c.Else;
                }
                if (text.Length > 0) text.Append("return ").Append(Text(r, shown)).Append(';');
                else text.Append(Text(r, shown));
                return text.ToString();
            }

            private string Text(GExpr e, Dictionary<string, string> shown) => Text(e, shown, 0);

            // How tightly it binds: ?: 0, || 1, && 2, ! 3, comparisons 4, + - 5, * / 6, - 7, the rest 8.
            private static int Level(GExpr e) => e switch
            {
                GCond => 0,
                GBinary { Op: "||" } => 1,
                GBinary { Op: "&&" } => 2,
                GUnary { Op: "!" } => 3,
                GBinary { Op: "+" or "-" } => 5,
                GBinary { Op: "*" or "/" } => 6,
                GBinary => 4,
                GUnary => 7,
                GNum { Value: < 0 } => 7,
                _ => 8,
            };

            private string Text(GExpr e, Dictionary<string, string> shown, int least)
            {
                string s = e switch
                {
                    GNum n => (n.Value == 0 ? 0 : n.Value).ToString("R", CultureInfo.InvariantCulture),
                    GName n => shown.TryGetValue(n.Name, out string? own) ? own
                        : _names.TryGetValue(n.Name, out var ps) ? ps.Length == 1 ? ps[0] : $"vec({string.Join(", ", ps)})"
                        : throw No($"'{n.Name}' has no name in the translation"),
                    GMember m when m.Target is GName u && !shown.ContainsKey(u.Name) && _names.TryGetValue(u.Name, out var ps) => ps["xyzw".IndexOf(m.Field[0])],
                    GMember m => Text(m.Target, shown, 8) + "." + m.Field,
                    GUnary { Op: "!" } u => "!" + Text(u.A, shown, 8),
                    GUnary u => "-" + Text(u.A, shown, 8),
                    GBinary { Op: "&&" or "||" } b => $"{Text(b.A, shown, Level(b))} {b.Op} {Text(b.B, shown, Level(b) + 1)}",
                    // A comparison takes no other beside it, and what is subtracted or divided by is bracketed.
                    GBinary b when Level(b) == 4 => $"{Text(b.A, shown, 5)} {b.Op} {Text(b.B, shown, 5)}",
                    GBinary { Op: "+" or "-" } b => $"{Text(b.A, shown, 5)} {b.Op} {Text(b.B, shown, b.B is GNum { Value: < 0 } or GUnary ? 8 : 6)}",
                    GBinary b => $"{Text(b.A, shown, 6)}{b.Op}{Text(b.B, shown, b.B is GNum { Value: < 0 } or GUnary ? 8 : 7)}",
                    GCond c => $"{Text(c.If, shown, 1)} ? {Text(c.Then, shown, 1)} : {Text(c.Else, shown, 1)}",
                    GCall c => $"{Word(c.Name)}({string.Join(", ", c.Args.Select(a => Text(a, shown, 0)))})",
                    _ => throw No(e.GetType().Name),
                };
                return Level(e) < least ? $"({s})" : s;
            }

            private static string Word(string f) => f switch { "vec3" => "vec", GlslRunner.Turn => "rot", GlslRunner.Fold => "boxfold", _ => f };
        }
    }
}
