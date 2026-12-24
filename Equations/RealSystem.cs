// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Equations/RealSystem.cs
//
// #2161 (Physics DSL P1, epic #2159) — the SYSTEM TEXT: a whole dynamical system written as a
// short list of statements, one per line (or separated by ';' when a statement follows), keyword
// first, Math Plane style.
// Every right-hand side is a RealExpression (#1994), so the syntax, the functions, `let ... in`,
// conditionals and the "line L, col C" errors are exactly the equation language's. Design:
// Docs/Technical/Physics-DSL-DesignPlan.md §3.
//
//   state x y vx vy                 state variables (several statements allowed), at most 16
//   param mu = 0.5 [0, 1]           named constant with a slider range (first eight get slots)
//   let r = sqrt(x^2 + y^2)         shared definition, visible below; inlined (no runtime cost)
//   x' = vx                         an equation (one per state variable)
//   vx' += -0.1*vx                  add a term to an earlier or generated equation
//   potential V = ...               x' = vx, vx' = -dV/dx for positions = first half of the state
//   hamiltonian H = ...             q' = dH/dp, p' = -dH/dq for q = first half, p = second half
//   energy = ...                    monitored quantity (default: H, or kinetic + V)
//   monitor NAME = EXPR             #2261: a named value of the final state (at most 8), read by
//                                   ColorGen themes as m0, m1, ... in statement order; it changes
//                                   nothing in the trace
//   invariant NAME = EXPR           #2234: a quantity the motion should keep (at most 8), such as an
//                                   angular momentum; FF measures how far it drifts between the launch
//                                   and the outcome. It changes nothing in the trace either
//   launch x y                      the two pixel axes (default: the first two state variables)
//   launch x y z                    #2167: a third launch variable, the depth of a launch volume
//                                   (User System Volume); 2D views set it to the third launch value
//   init vx = ...                   launch value of another state variable (in order; NaN = no launch)
//   init px where H = E             solve form: the root of H - E in px nearest 0 with px >= 0
//                                   (`init px <= 0 where ...` for the other side; no root = no launch)
//   forbid if ...                   no launch where true
//   exit if COND                    fate = this exit's number (0, 1, ... in order) when COND is true
//   exit FATE if COND               fate = floor(FATE) when COND is true (negative: keep going)
//   classify EXPR                   at the time limit: fate = round(EXPR) (negative: no fate)
//   maxstep = EXPR                  step-size cap at the current state
//   method NAME step EXPR           #2235: how the motion is integrated instead of the adaptive
//                                   Dormand-Prince pair: a fixed step with verlet, symplectic4 or
//                                   midpoint, whose energy error stays bounded on long runs of a
//                                   conservative system (Engine/Scattering/FixedStepIntegrator.cs)
//   section every EXPR              stroboscopic sampling (#2165): attractors are checked only at
//                                   t = 0, T, 2T, ... (the integrator lands on each), so periodic
//                                   orbits of a driven flow settle as fixed points of the sampled map
//   attractor NAME at X Y ... radius R [for T]
//                                   a fate (#2165): numbered with the exit rules, in statement order,
//                                   when the state stays within R of the point (one coordinate per
//                                   state variable; commas when a coordinate has spaces) for time T
//                                   (default 0: on entry)
//   x -> EXPR                       a DISCRETE MAP (#2165) instead of x' = ...: every state variable
//                                   gets one line, all updated together; t is the iteration number
//                                   and the time limit is the number of iterations
//
// Variables in every expression: the state, t, the params, and the lets above. `d(f, v)` and
// `grad(f, v)` are the symbolic partial derivative of f with respect to a variable, taken at parse
// time by RealExpression's rules (so `vx' = -d(V, x)` is a force from a potential).
//
// Expressions are parsed by the shared front end over a MASKED copy of the whole text (everything
// outside the statement's right-hand side blanked, newlines kept), so every error position is the
// line and column in the system text itself.
//
// Declaring a system of ODEs with derived Jacobians is standard practice in scientific software
// (see the plan's §9, Basins.jl among others); nothing here is new. The parsing is FF's own.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FracturingFog.Models
{
    /// <summary>#2161 — a declared <c>param</c>: its value and slider range.</summary>
    public sealed record RealSystemParam(string Name, double Value, double Min, double Max);

    /// <summary>#2161 — one <c>exit</c> rule: the condition, and the fate expression (null = the
    /// rule's own number). #2165: <see cref="Ordinal"/> counts the exit and attractor rules together,
    /// in statement order.</summary>
    public sealed record RealSystemExit(RealExpression Condition, RealExpression? Fate, int Ordinal);

    /// <summary>#2165 — one <c>attractor NAME at X Y ... radius R [for T]</c>: the point (one
    /// coordinate per state variable), the squared distance of the state from it, the radius and the
    /// settle time (0 when no <c>for</c> is given). Its fate is <see cref="Ordinal"/>, counted with the
    /// exit rules in statement order.</summary>
    public sealed record RealSystemAttractor(string Name, IReadOnlyList<RealExpression> At, RealExpression DistanceSquared,
                                             RealExpression Radius, RealExpression SettleTime, int Ordinal);

    /// <summary>#2161 — one <c>init</c>: a launch value (<see cref="Value"/>), or, for the solve form
    /// <c>init v where L = R</c>, the root of L − R in v nearest 0 on the side of <see cref="Sign"/>
    /// (<see cref="Value"/> = L, <see cref="Target"/> = R).</summary>
    public sealed record RealSystemInit(int Index, RealExpression Value, RealExpression? Target, int Sign)
    {
        public bool IsSolve => Target != null;
    }

    /// <summary>#2261 — one <c>monitor NAME = EXPR</c>: a value of the final state, for colouring.</summary>
    public sealed record RealSystemMonitor(string Name, RealExpression Value);

    /// <summary>#2234 — one <c>invariant NAME = EXPR</c>: a quantity the motion should keep. <see cref="Size"/> is
    /// the sum of the absolute values of its terms (x*vy - y*vx: |x*vy| + |y*vx|), the scale a drift is
    /// relative to, so that an invariant that happens to be 0 at the launch still has one.</summary>
    public sealed record RealSystemInvariant(string Name, RealExpression Value, RealExpression Size);

    /// <summary>#2235 — the <c>method</c> statement: the adaptive Dormand-Prince pair (no statement), or one of the
    /// fixed-step methods.</summary>
    public enum RealSystemMethod { Adaptive, Verlet, Symplectic4, Midpoint }

    /// <summary>#2161 — which shorthand generated the equations, if any.</summary>
    public enum RealSystemShorthand { None, Potential, Hamiltonian }

    /// <summary>#2161 — a parsed system text (see file header).</summary>
    public sealed class RealSystem
    {
        /// <summary>Integrated state dimension cap (the scattering integrator's stack scratch);
        /// a system whose equations read t carries t as one more state variable.</summary>
        public const int MaxDimension = 16;
        /// <summary>Params with a numeric slot (<c>UserSysP0..P7</c>); later params keep their value.</summary>
        public const int ParamSlots = 8;
        /// <summary>Fates are 0..<c>MaxFate</c> (the gate colours).</summary>
        public const int MaxFate = 15;
        /// <summary>#2261 — monitors a system may declare (ColorGen's m0..m7).</summary>
        public const int MaxMonitors = 8;
        /// <summary>#2234 — invariants a system may declare.</summary>
        public const int MaxInvariants = 8;
        public const int MaxSourceLength = 100_000;

        public string Source { get; }
        public IReadOnlyList<string> State { get; }
        public IReadOnlyList<RealSystemParam> Params { get; }
        /// <summary>Expression variables, in order: the state, <c>t</c>, the params.</summary>
        public IReadOnlyList<string> Variables { get; }
        public IReadOnlyList<string> LetNames { get; }
        /// <summary>The right-hand side of each state variable's equation.</summary>
        public IReadOnlyList<RealExpression> Rates { get; }
        /// <summary>True when an equation reads <c>t</c> (the integrator then carries t as a state).
        /// Always false for a map: its t is the iteration number, not integrated.</summary>
        public bool UsesTime { get; }
        public RealExpression? Energy { get; }
        /// <summary>#2261 — the monitors, in statement order.</summary>
        public IReadOnlyList<RealSystemMonitor> Monitors { get; }
        /// <summary>#2234 — the declared invariants, in statement order.</summary>
        public IReadOnlyList<RealSystemInvariant> Invariants { get; }
        public IReadOnlyList<RealSystemExit> Exits { get; }
        /// <summary>#2165 — the attractor rules, in statement order.</summary>
        public IReadOnlyList<RealSystemAttractor> Attractors { get; }
        /// <summary>#2165 — true for a discrete map (<c>x -> ...</c>), false for differential equations.</summary>
        public bool IsMap { get; }
        public RealExpression? Classify { get; }
        public int LaunchA { get; }
        public int LaunchB { get; }
        /// <summary>#2167 — the third launch variable (<c>launch x y z</c>), or -1 for a 2D launch.</summary>
        public int LaunchC { get; }
        /// <summary>#2167 — 2 or 3.</summary>
        public int LaunchCount => LaunchC >= 0 ? 3 : 2;
        public IReadOnlyList<RealSystemInit> Inits { get; }
        public IReadOnlyList<RealExpression> Forbids { get; }
        public RealExpression? MaxStep { get; }
        public RealExpression? SectionEvery { get; }
        /// <summary>#2235 — how the motion is integrated.</summary>
        public RealSystemMethod Method { get; }
        /// <summary>#2235 — the fixed step of <see cref="Method"/> (of the params only), or null for the adaptive one.</summary>
        public RealExpression? MethodStep { get; }
        /// <summary>#2235 — for verlet and symplectic4, per state variable: 0 = positions (moved by the drift), 1 =
        /// momenta or velocities (moved by the kick); each half's rates depend on the other half only. Else null.</summary>
        public IReadOnlyList<byte>? Halves { get; }
        public RealSystemShorthand Shorthand { get; }
        public IReadOnlyList<string> Warnings { get; }

        /// <summary>Index of <c>t</c> in <see cref="Variables"/>.</summary>
        public int TimeIndex => State.Count;
        /// <summary>Index of param <paramref name="k"/> in <see cref="Variables"/>.</summary>
        public int ParamIndex(int k) => State.Count + 1 + k;
        /// <summary>The integrator's state dimension: the state, plus t when an equation reads it.</summary>
        public int IntegratedDimension => State.Count + (UsesTime ? 1 : 0);

        private RealSystem(Parser p)
        {
            Source = p.Text;
            State = p.State.ToArray();
            Params = p.Params.ToArray();
            Variables = p.Vars;
            LetNames = p.LetOrder.ToArray();
            var rates = new RealExpression[p.State.Count];
            for (int i = 0; i < rates.Length; i++) rates[i] = p.Wrap(p.State[i] + "'", p.Rates[i]!);
            Rates = rates;
            IsMap = p.IsMap;
            UsesTime = !IsMap && rates.Any(r => r.Uses(TimeIndex));
            Energy = p.EnergyRoot != null ? p.Wrap("energy", p.EnergyRoot) : null;
            Monitors = p.MonitorRoots.Select(m => new RealSystemMonitor(m.Name, p.Wrap("monitor " + m.Name, m.Root))).ToArray();
            Invariants = p.InvariantRoots.Select(m => new RealSystemInvariant(m.Name, p.Wrap("invariant " + m.Name, m.Root),
                                                                              p.Wrap("invariant " + m.Name + " size",
                                                                                     TermSize(m.Root, new Dictionary<RNode, RNode>(ReferenceEqualityComparer.Instance))))).ToArray();
            Exits = p.ExitRoots.Select(e => new RealSystemExit(p.Wrap("exit", e.Cond), e.Fate != null ? p.Wrap("exit fate", e.Fate) : null, e.Ordinal)).ToArray();
            Attractors = p.AttractorRoots.Select(a =>
            {
                // |state - point|^2, built here so the engine compiles one expression per attractor.
                RNode d2 = R.Zero;
                for (int i = 0; i < a.At.Length; i++)
                {
                    var diff = R.Sub(new RVar(i), a.At[i]);
                    d2 = R.Add(d2, R.Mul(diff, diff));
                }
                return new RealSystemAttractor(a.Name,
                    a.At.Select((c, i) => p.Wrap($"attractor {a.Name} {p.State[i]}", c)).ToArray(),
                    p.Wrap($"attractor {a.Name}", d2), p.Wrap($"attractor {a.Name} radius", a.Radius),
                    p.Wrap($"attractor {a.Name} for", a.For ?? R.Zero), a.Ordinal);
            }).ToArray();
            Classify = p.ClassifyRoot != null ? p.Wrap("classify", p.ClassifyRoot) : null;
            LaunchA = p.LaunchA; LaunchB = p.LaunchB; LaunchC = p.LaunchC;
            Inits = p.InitRoots.Select(i => new RealSystemInit(i.Index, p.Wrap("init " + p.State[i.Index], i.Root),
                                                               i.Rhs != null ? p.Wrap("init " + p.State[i.Index] + " where", i.Rhs) : null,
                                                               i.Sign)).ToArray();
            Forbids = p.ForbidRoots.Select(f => p.Wrap("forbid", f)).ToArray();
            MaxStep = p.MaxStepRoot != null ? p.Wrap("maxstep", p.MaxStepRoot) : null;
            SectionEvery = p.SectionRoot != null ? p.Wrap("section every", p.SectionRoot) : null;
            Method = p.Method;
            MethodStep = p.MethodStepRoot != null ? p.Wrap("method step", p.MethodStepRoot) : null;
            Halves = p.Halves;
            Shorthand = p.Shorthand;
            Warnings = p.Warnings.ToArray();
        }

        /// <summary>#2234 — |term| summed over the terms of a sum or difference.</summary>
        private static RNode TermSize(RNode n, Dictionary<RNode, RNode> memo)
        {
            if (memo.TryGetValue(n, out var done)) return done;   // lets share their trees (#2160)
            return memo[n] = n switch
            {
                RBinary { Op: "+" or "-" } b => R.Add(TermSize(b.A, memo), TermSize(b.B, memo)),
                RUnary { Op: '-' } u => TermSize(u.A, memo),
                _ => R.Call("abs", n),
            };
        }

        /// <summary>Parse a system text. The error names the line and column.</summary>
        public static bool TryParse(string? text, out RealSystem? system, out string? error)
        {
            system = null; error = null;
            try
            {
                var p = new Parser(text ?? "");
                p.Run(paramsOnly: false);
                system = new RealSystem(p);
                if (system.IntegratedDimension > MaxDimension)
                {
                    system = null;
                    error = $"The system has {p.State.Count} state variables" + (!p.IsMap && p.UsesTimeCheck() ? " and its equations read t (carried as one more)" : "") +
                            $"; the integrator takes at most {MaxDimension}.";
                    return false;
                }
                return true;
            }
            catch (SystemTextException ex) { error = ex.Message; return false; }
        }

        /// <summary>The declared params only (statement order), for sliders: reads the <c>state</c>
        /// and <c>param</c> statements and ignores the rest, so a mistake further down does not
        /// take the sliders away. False (with the error) when those statements themselves fail.</summary>
        public static bool TryReadParams(string? text, out IReadOnlyList<RealSystemParam> parameters, out string? error)
        {
            parameters = Array.Empty<RealSystemParam>(); error = null;
            try
            {
                var p = new Parser(text ?? "");
                p.Run(paramsOnly: true);
                parameters = p.Params.ToArray();
                return true;
            }
            catch (SystemTextException ex) { error = ex.Message; return false; }
        }

        /// <summary>Names a system may not declare: statement keywords, built-in names and functions.</summary>
        public static bool IsReserved(string name)
            => Keywords.Contains(name) || RealExpression.IsFunctionName(name);

        private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
        {
            "state", "param", "let", "energy", "exit", "classify", "launch", "init", "forbid", "maxstep",
            "section", "every", "potential", "hamiltonian", "attractor", "map", "if", "then", "else", "in",
            "return", "var", "double", "t", "pi", "e", "i", "d", "grad", "radius", "for",
        };

        private static readonly string[] StatementWords =
        {
            "state", "param", "let", "energy", "exit", "classify", "launch", "init", "forbid", "maxstep",
            "section", "potential", "hamiltonian", "attractor", "monitor", "invariant", "method",
        };

        /// <summary>#2235 — the names after <c>method</c>, in <see cref="RealSystemMethod"/> order from 1.</summary>
        public static readonly IReadOnlyList<string> MethodNames = new[] { "verlet", "symplectic4", "midpoint" };

        private sealed class SystemTextException : Exception
        {
            public SystemTextException(string message) : base(message) { }
        }

        // ── Parser ──────────────────────────────────────────────────────────────────────────────

        private sealed class Parser
        {
            public readonly string Text;
            public readonly List<string> State = new();
            private readonly List<int> _statePos = new();
            public readonly List<RealSystemParam> Params = new();
            public IReadOnlyList<string> Vars = Array.Empty<string>();
            public readonly List<string> LetOrder = new();
            public RNode?[] Rates = Array.Empty<RNode?>();
            private int[] _rateLine = Array.Empty<int>();
            private bool[] _rateGenerated = Array.Empty<bool>();
            public RNode? EnergyRoot, ClassifyRoot, MaxStepRoot, SectionRoot, MethodStepRoot;
            public RealSystemMethod Method;
            public byte[]? Halves;
            public readonly List<(RNode Cond, RNode? Fate, int Ordinal)> ExitRoots = new();
            public readonly List<(string Name, RNode[] At, RNode Radius, RNode? For, int Ordinal)> AttractorRoots = new();
            /// <summary>#2165 — exit and attractor rules so far (their fate numbers, in statement order).</summary>
            private int _rules;
            /// <summary>#2165 — set by the first equation: a map (->) or differential equations (').</summary>
            public bool IsMap;
            private int _kindPos = -1;
            public readonly List<(int Index, RNode Root, RNode? Rhs, int Sign, int Pos)> InitRoots = new();
            public readonly List<RNode> ForbidRoots = new();
            /// <summary>#2261 — monitors, in statement order.</summary>
            public readonly List<(string Name, RNode Root)> MonitorRoots = new();
            /// <summary>#2234 — invariants, in statement order.</summary>
            public readonly List<(string Name, RNode Root)> InvariantRoots = new();
            public int LaunchA = -1, LaunchB = -1, LaunchC = -1;
            public RealSystemShorthand Shorthand;
            private RNode? _shorthandRoot;
            public readonly List<string> Warnings = new();

            private readonly Dictionary<string, RNode> _lets = new(StringComparer.Ordinal);
            private readonly Dictionary<string, int> _later = new(StringComparer.Ordinal);
            private readonly Dictionary<string, (string Kind, int Pos)> _names = new(StringComparer.Ordinal);
            private int _energyPos = -1, _classifyPos = -1, _maxStepPos = -1, _launchPos = -1, _sectionPos = -1, _shorthandPos = -1, _methodPos = -1;
            private int _launchAPos, _launchBPos, _launchCPos;

            private readonly List<int> _lineStarts = new() { 0 };

            public Parser(string text)
            {
                if (text.Length > MaxSourceLength)
                    throw new SystemTextException($"The system text is {text.Length} characters long; the limit is {MaxSourceLength}.");
                Text = text;
                for (int k = 0; k < text.Length; k++) if (text[k] == '\n') _lineStarts.Add(k + 1);
            }

            private string At(int pos) => EquationSyntax.At(Text, pos);
            /// <summary>1-based line of <paramref name="pos"/>.</summary>
            private int LineOf(int pos)
            {
                int i = _lineStarts.BinarySearch(pos);
                return i >= 0 ? i + 1 : ~i;
            }
            private SystemTextException Err(string message) => new(message);

            public RealExpression Wrap(string label, RNode root) => RealExpression.FromRoot(label, Vars, root);

            public bool UsesTimeCheck() => Rates.Any(r => r != null && new DCtx(State.Count).Uses(r));

            public void Run(bool paramsOnly)
            {
                var stmts = Split();
                if (stmts.Count == 0) throw Err("The system text is empty. Start with: state x y");

                // Pass 1: state and param declarations, and where every let lives (for ordering errors).
                foreach (var (start, end) in stmts)
                {
                    var c = new Cursor(Text, start, end);
                    string head = c.Ident();
                    if (head == "state") DeclareState(c);
                    else if (head == "param") DeclareParam(c);
                    else if (!paramsOnly && head is "let" or "potential" or "hamiltonian")
                    {
                        c.Ws();
                        int namePos = c.Pos;
                        string name = c.Ident();
                        if (name.Length == 0)
                        {
                            if (head == "let") throw Err($"Expected a name after 'let' at {At(namePos)}.");
                        }
                        else
                        {
                            CheckNewName(name, namePos, head);
                            _later[name] = LineOf(namePos);
                        }
                    }
                }
                if (paramsOnly) return;
                if (State.Count == 0) throw Err("No state variables. Declare them first, for example: state x y vx vy");
                if (State.Count < 2)
                    throw Err($"A system needs at least two state variables for the two pixel axes (only '{State[0]}' at {At(_statePos[0])}).");

                var vars = new List<string>(State) { "t" };
                foreach (var prm in Params) vars.Add(prm.Name);
                Vars = vars;
                Rates = new RNode?[State.Count];
                _rateLine = new int[State.Count];
                _rateGenerated = new bool[State.Count];

                // Pass 2: everything else, in order.
                foreach (var (start, end) in stmts) Statement(start, end);

                // Final checks.
                for (int i = 0; i < State.Count; i++)
                    if (Rates[i] == null)
                        throw Err($"No equation for '{State[i]}' (declared at {At(_statePos[i])}). Add: " +
                                  (IsMap ? $"{State[i]} -> ..." : $"{State[i]}' = ..."));
                if (IsMap)
                {
                    if (_maxStepPos >= 0)
                        throw Err($"'maxstep' at {At(_maxStepPos)} caps the integrator's step; a map has no step size (it takes one iteration at a time).");
                    if (_sectionPos >= 0)
                        throw Err($"'section every' at {At(_sectionPos)} samples a flow at fixed times; a map is already sampled once per iteration.");
                    if (_methodPos >= 0)
                        throw Err($"'method' at {At(_methodPos)} chooses how differential equations are integrated; a map is iterated as written.");
                }
                if (Method != RealSystemMethod.Adaptive)
                {
                    if (_maxStepPos >= 0)
                        throw Err($"'maxstep' at {At(_maxStepPos)} changes the step along the orbit, but method {MethodNames[(int)Method - 1]} " +
                                  $"(line {LineOf(_methodPos)}) takes a fixed one, which its bounded energy error rests on. Remove one of the two.");
                    if (Method != RealSystemMethod.Midpoint) Halves = Split_();
                }
                if (_launchPos < 0) { LaunchA = 0; LaunchB = 1; }
                foreach (var (index, _, _, _, pos) in InitRoots)
                    if (index == LaunchA || index == LaunchB || index == LaunchC)
                        throw Err($"'init {State[index]}' at {At(pos)}: '{State[index]}' is a pixel axis (launch), so the pixel sets it.");
                if (EnergyRoot == null && _shorthandRoot != null)
                {
                    if (Shorthand == RealSystemShorthand.Hamiltonian) EnergyRoot = _shorthandRoot;
                    else
                    {
                        // kinetic + potential: the second half of the state is the velocities.
                        int h = State.Count / 2;
                        RNode ke = R.Zero;
                        for (int i = 0; i < h; i++) ke = R.Add(ke, R.Mul(R.Const(0.5), R.Mul(new RVar(h + i), new RVar(h + i))));
                        EnergyRoot = R.Add(ke, _shorthandRoot);
                    }
                }
                if (Params.Count > ParamSlots)
                    Warnings.Add($"Only the first {ParamSlots} params have sliders and slots; " +
                                 string.Join(", ", Params.Skip(ParamSlots).Select(q => q.Name)) + " keep their declared values.");
            }

            // ── Statement splitting: outside brackets and comments a newline ends a statement, and so
            // does ';' when a statement follows it (a keyword, NAME', or the end of the line), so a
            // right-hand side may still be a block (`var a = x*x; return a + 1`).

            private bool StatementFollows(int i)
            {
                var s = Text;
                while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r')) i++;
                if (i >= s.Length || s[i] == '\n' || s[i] == ';') return true;
                if (s[i] == '/' && i + 1 < s.Length && (s[i + 1] == '/' || s[i + 1] == '*')) return true;
                if (!(char.IsLetter(s[i]) || s[i] == '_')) return false;
                int st = i;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                string word = s[st..i];
                if (Array.IndexOf(StatementWords, word) >= 0 || word is "map") return true;
                while (i < s.Length && (s[i] == ' ' || s[i] == '\t')) i++;
                return i < s.Length && (s[i] == '\'' || (s[i] == '-' && i + 1 < s.Length && s[i + 1] == '>'));
            }

            private List<(int Start, int End)> Split()
            {
                var list = new List<(int, int)>();
                int depth = 0, start = 0;
                var s = Text;
                for (int i = 0; i < s.Length; i++)
                {
                    char ch = s[i];
                    if (ch == '/' && i + 1 < s.Length && s[i + 1] == '/')
                    {
                        while (i + 1 < s.Length && s[i + 1] != '\n') i++;
                        continue;
                    }
                    if (ch == '/' && i + 1 < s.Length && s[i + 1] == '*')
                    {
                        int close = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                        i = close < 0 ? s.Length - 1 : close + 1;
                        continue;
                    }
                    if (ch is '(' or '[') depth++;
                    else if (ch is ')' or ']') { if (depth > 0) depth--; }
                    else if (depth == 0 && (ch == '\n' || (ch == ';' && StatementFollows(i + 1)))) { Add(list, start, i); start = i + 1; }
                }
                Add(list, start, s.Length);
                return list;
            }

            private void Add(List<(int, int)> list, int start, int end)
            {
                var c = new Cursor(Text, start, end);
                c.Ws();
                if (c.Pos < end) list.Add((c.Pos, end));
            }

            // ── #2235: the two halves verlet and symplectic4 step in turn

            /// <summary>Two groups of state variables, each with rates that depend on the other group only (and on t, the
            /// params and variables that never change): a two-colouring of the graph of "a' depends on b". The first
            /// variable of each connected part goes with the positions.</summary>
            private byte[] Split_()
            {
                int n = State.Count;
                var reads = new bool[n, n];
                for (int b = 0; b < n; b++)
                {
                    if (Rates[b] is RConst { Value: 0 }) continue;   // never changes: a constant of the launch
                    var c = new DCtx(b);
                    for (int a = 0; a < n; a++) reads[a, b] = c.Uses(Rates[a]!);
                }
                SystemTextException No(string why) => Err(
                    $"'method {MethodNames[(int)Method - 1]}' at {At(_methodPos)} steps positions and velocities in turn, so the rates of each may " +
                    $"depend only on the other (x' = v, v' = -sin(x)). Here {why}. Use method midpoint, which takes any equations.");
                var half = new int[n];
                Array.Fill(half, -1);
                var queue = new Queue<int>();
                for (int start = 0; start < n; start++)
                {
                    if (half[start] >= 0) continue;
                    half[start] = 0;
                    queue.Enqueue(start);
                    while (queue.Count > 0)
                    {
                        int a = queue.Dequeue();
                        if (reads[a, a]) throw No($"{State[a]}' depends on {State[a]} itself");
                        for (int b = 0; b < n; b++)
                        {
                            if (!reads[a, b] && !reads[b, a]) continue;
                            if (half[b] < 0) { half[b] = 1 - half[a]; queue.Enqueue(b); }
                            else if (half[b] == half[a])
                            {
                                var (to, from) = reads[a, b] ? (a, b) : (b, a);
                                throw No($"{State[to]}' depends on {State[from]}, and the other equations put {State[to]} and {State[from]} in the same half");
                            }
                        }
                    }
                }
                return half.Select(v => (byte)v).ToArray();
            }

            // ── Names

            private void CheckNewName(string name, int pos, string kind)
            {
                if (IsReserved(name))
                    throw Err($"'{name}' at {At(pos)} is a reserved word or function name; choose another name for this {kind}.");
                if (_names.TryGetValue(name, out var prior))
                    throw Err($"'{name}' at {At(pos)} is already declared ({prior.Kind} at {At(prior.Pos)}).");
                _names[name] = (kind, pos);
            }

            private void DeclareState(Cursor c)
            {
                bool any = false;
                while (true)
                {
                    c.Ws();
                    if (c.AtEnd) break;
                    if (c.Peek == ',') { c.Pos++; continue; }
                    int pos = c.Pos;
                    string name = c.Ident();
                    if (name.Length == 0) throw Err($"Expected a state variable name at {At(pos)}.");
                    CheckNewName(name, pos, "state variable");
                    State.Add(name); _statePos.Add(pos);
                    any = true;
                }
                if (!any) throw Err($"'state' at {At(c.Start)} needs at least one name, for example: state x y");
            }

            private void DeclareParam(Cursor c)
            {
                c.Ws();
                int namePos = c.Pos;
                string name = c.Ident();
                if (name.Length == 0) throw Err($"Expected a param name at {At(namePos)}, for example: param k = 0.5 [0, 1]");
                CheckNewName(name, namePos, "param");
                c.Ws();
                if (!c.Eat('=')) throw Err($"Expected '=' after param '{name}' at {At(c.Pos)}.");
                int valueStart = c.Pos;
                int bracket = c.FindTopLevel('[');
                int valueEnd = bracket >= 0 ? bracket : c.End;
                double value = Constant(valueStart, valueEnd, $"the value of param '{name}'");
                double lo, hi;
                if (bracket >= 0)
                {
                    var r = new Cursor(Text, bracket + 1, c.End);
                    int close = r.FindTopLevel(']');
                    if (close < 0) throw Err($"Expected ']' to close the range of param '{name}' (opened at {At(bracket)}).");
                    var inner = new Cursor(Text, bracket + 1, close);
                    int comma = inner.FindTopLevel(',');
                    if (comma < 0) throw Err($"The range of param '{name}' at {At(bracket)} needs two values: [low, high].");
                    lo = Constant(bracket + 1, comma, $"the low end of param '{name}'");
                    hi = Constant(comma + 1, close, $"the high end of param '{name}'");
                    var tail = new Cursor(Text, close + 1, c.End);
                    tail.Ws();
                    if (!tail.AtEnd) throw Err($"Unexpected '{Text[tail.Pos]}' at {At(tail.Pos)} after the range of param '{name}'.");
                    if (!(lo < hi)) throw Err($"The range of param '{name}' at {At(bracket)} must have low < high.");
                    if (value < lo || value > hi)
                        throw Err($"Param '{name}' at {At(namePos)} is {Fmt(value)}, outside its range [{Fmt(lo)}, {Fmt(hi)}].");
                }
                else
                {
                    double span = Math.Max(1.0, Math.Abs(value));
                    lo = value - span; hi = value + span;
                }
                Params.Add(new RealSystemParam(name, value, lo, hi));
            }

            private static string Fmt(double v) => v.ToString("G6", CultureInfo.InvariantCulture);

            private double Constant(int from, int to, string what)
            {
                var root = Expr(from, to, what, Array.Empty<string>(), lets: false);
                double v = root.Eval(ReadOnlySpan<double>.Empty);
                if (!double.IsFinite(v)) throw Err($"{Cap(what)} at {At(from)} is not a finite number.");
                return v;
            }

            private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

            // ── Expressions over a masked copy of the text (positions stay the system text's own).

            private RNode Expr(int from, int to, string what, IReadOnlyList<string>? vars = null, bool lets = true)
            {
                var span = new Cursor(Text, from, to);
                span.Ws();
                if (span.AtEnd) throw Err($"Expected {what} at {At(Math.Min(from, Text.Length))}.");
                // Blank prefix with the same line and column as `from`, then the span itself: the front
                // end's "line L, col C" then names the place in the system text.
                int line = LineOf(from);
                int col = from - _lineStarts[line - 1];
                string masked = new string('\n', line - 1) + new string(' ', col) + Text[from..to];
                if (!RealExpression.TryParseRoot(masked, vars ?? Vars, lets ? _lets : null, lets ? _later : null,
                                                 allowDerivative: lets, out var root, out var err))
                    throw Err(err ?? "Could not parse " + what + ".");
                return root!;
            }

            private RNode Rest(Cursor c, string what) => Expr(c.Pos, c.End, what);

            // ── Pass 2

            private void Statement(int start, int end)
            {
                var c = new Cursor(Text, start, end);
                int headPos = c.Pos;
                string head = c.Ident();
                if (head.Length == 0)
                    throw Err($"Expected a statement at {At(headPos)} (state, param, let, NAME' = ..., energy, launch, init, exit, ...).");
                c.Ws();
                if (c.Peek == '\'') { Equation(c, head, headPos); return; }
                if (c.Peek == '-' && c.PeekAt(1) == '>') { MapLine(c, head, headPos); return; }
                switch (head)
                {
                    case "state":
                    case "param":
                        return;   // pass 1
                    case "let": Let(c); return;
                    case "potential": Shorthand_(c, headPos, RealSystemShorthand.Potential); return;
                    case "hamiltonian": Shorthand_(c, headPos, RealSystemShorthand.Hamiltonian); return;
                    case "energy":
                        Once(ref _energyPos, headPos, "energy");
                        ExpectEq(c, "energy");
                        EnergyRoot = Rest(c, "an expression for the energy");
                        return;
                    case "monitor": Monitor(c, headPos); return;
                    case "invariant": Invariant(c, headPos); return;
                    case "maxstep":
                        Once(ref _maxStepPos, headPos, "maxstep");
                        ExpectEq(c, "maxstep");
                        MaxStepRoot = Rest(c, "an expression for the step cap");
                        return;
                    case "classify":
                        Once(ref _classifyPos, headPos, "classify");
                        ClassifyRoot = Rest(c, "an expression after 'classify'");
                        return;
                    case "launch": Launch(c, headPos); return;
                    case "init": Init(c, headPos); return;
                    case "forbid":
                        c.Ws();
                        if (c.Ident() != "if") throw Err($"Expected 'if' after 'forbid' at {At(c.Pos)}: forbid if CONDITION");
                        ForbidRoots.Add(Rest(c, "a condition after 'forbid if'"));
                        return;
                    case "exit": Exit(c); return;
                    case "section":
                        Once(ref _sectionPos, headPos, "section every");
                        c.Ws();
                        if (c.Ident() != "every") throw Err($"Expected 'every' after 'section' at {At(c.Pos)}: section every PERIOD");
                        SectionRoot = Rest(c, "a period after 'section every'");
                        return;
                    case "attractor": Attractor(c, headPos); return;
                    case "method": MethodLine(c, headPos); return;
                    case "map":
                        throw Err($"'map' at {At(headPos)}: a discrete map is written one line per state variable, NAME -> NEW VALUE " +
                                  "(for example x -> 1 - a*x^2 + y).");
                }
                if (State.Contains(head) || _names.ContainsKey(head))
                {
                    if (_names.TryGetValue(head, out var k) && k.Kind != "state variable")
                        throw Err($"'{head}' at {At(headPos)} is a {k.Kind}, not a state variable; only state variables get equations ({head}' = ...).");
                    throw Err($"Expected ' after '{head}' at {At(c.Pos)}: an equation is written {head}' = ...");
                }
                throw Err($"Unknown statement '{head}' at {At(headPos)}.{EquationSyntax.DidYouMean(head, StatementWords)} " +
                          "Statements: state, param, let, NAME' = ..., NAME -> ..., potential, hamiltonian, energy, launch, init, forbid if, " +
                          "exit if, attractor, classify, maxstep, section every, method, monitor, invariant.");
            }

            // #2235 — method NAME step EXPR: a fixed-step integrator instead of the adaptive one.
            private void MethodLine(Cursor c, int headPos)
            {
                Once(ref _methodPos, headPos, "method");
                c.Ws();
                int namePos = c.Pos;
                string name = c.Ident();
                int k = -1;
                for (int i = 0; i < MethodNames.Count; i++) if (MethodNames[i] == name) k = i;
                string example = "for example: method verlet step 0.02";
                if (name.Length == 0) throw Err($"Expected a method at {At(namePos)}: {string.Join(", ", MethodNames)} ({example}).");
                if (k < 0)
                    throw Err($"Unknown method '{name}' at {At(namePos)}.{EquationSyntax.DidYouMean(name, MethodNames)} Methods: {string.Join(", ", MethodNames)}; " +
                              "without a method line the step adapts to the tolerance (Dormand-Prince).");
                c.Ws();
                int stepPos = c.Pos;
                if (c.Ident() != "step") throw Err($"Expected 'step' and its size after 'method {name}' at {At(stepPos)}, {example}");
                MethodStepRoot = Rest(c, $"the step size after 'method {name} step'");
                for (int i = 0; i <= State.Count; i++)
                    if (new DCtx(i).Uses(MethodStepRoot))
                        throw Err($"The step of 'method {name}' at {At(stepPos)} reads {Vars[i]}: a fixed step may use params and numbers, not the state or t " +
                                  "(its bounded energy error rests on the step not changing).");
                Method = (RealSystemMethod)(k + 1);
            }

            // #2261 — monitor NAME = EXPR: a value of the final state for ColorGen themes (m0..m7).
            private void Monitor(Cursor c, int headPos)
            {
                c.Ws();
                int namePos = c.Pos;
                string name = c.Ident();
                if (name.Length == 0) throw Err($"Expected a name after 'monitor' at {At(namePos)}, for example: monitor spin = x*vy - y*vx");
                CheckNewName(name, namePos, "monitor");
                if (MonitorRoots.Count >= MaxMonitors)
                    throw Err($"'monitor {name}' at {At(headPos)}: a system takes at most {MaxMonitors} monitors.");
                ExpectEq(c, "monitor " + name);
                MonitorRoots.Add((name, Rest(c, $"an expression for monitor '{name}'")));
            }

            // #2234 — invariant NAME = EXPR: a quantity the motion should keep; its drift is measured.
            private void Invariant(Cursor c, int headPos)
            {
                c.Ws();
                int namePos = c.Pos;
                string name = c.Ident();
                if (name.Length == 0) throw Err($"Expected a name after 'invariant' at {At(namePos)}, for example: invariant spin = x*vy - y*vx");
                CheckNewName(name, namePos, "invariant");
                if (InvariantRoots.Count >= MaxInvariants)
                    throw Err($"'invariant {name}' at {At(headPos)}: a system takes at most {MaxInvariants} invariants.");
                ExpectEq(c, "invariant " + name);
                InvariantRoots.Add((name, Rest(c, $"an expression for invariant '{name}'")));
            }

            private void Once(ref int seen, int pos, string what)
            {
                if (seen >= 0) throw Err($"'{what}' at {At(pos)} is given twice (first at {At(seen)}).");
                seen = pos;
            }

            private void ExpectEq(Cursor c, string what)
            {
                c.Ws();
                if (!c.Eat('=')) throw Err($"Expected '=' after '{what}' at {At(c.Pos)}.");
            }

            private int StateIndex(string name, int pos, string context)
            {
                int k = State.IndexOf(name);
                if (k >= 0) return k;
                if (name.Length == 0) throw Err($"Expected a state variable name at {At(pos)} ({context}).");
                throw Err($"'{name}' at {At(pos)} is not a state variable ({context}).{EquationSyntax.DidYouMean(name, State)}");
            }

            /// <summary>#2165 — the first equation decides: differential equations (') or a map (->).</summary>
            private void Kind(bool map, string label, int pos)
            {
                if (_kindPos < 0) { IsMap = map; _kindPos = pos; return; }
                if (IsMap == map) return;
                throw Err($"'{label}' at {At(pos)} mixes a discrete map with differential equations " +
                          $"(line {LineOf(_kindPos)} uses {(IsMap ? "->" : "'")}); a system is one or the other.");
            }

            /// <summary>#2165 — <c>x -> EXPR</c>: the map's new value of x (all lines update together).</summary>
            private void MapLine(Cursor c, string name, int namePos)
            {
                int k = StateIndex(name, namePos, "declare it with 'state'");
                Kind(true, name + " ->", namePos);
                c.Pos += 2;   // ->
                var rhs = Rest(c, $"the new value of {name} after '->'");
                if (Rates[k] != null)
                    throw Err($"{name} -> at {At(namePos)}: '{name}' already has a map line (line {_rateLine[k]}).");
                Rates[k] = rhs; _rateLine[k] = LineOf(namePos);
            }

            private void Equation(Cursor c, string name, int namePos)
            {
                int k = StateIndex(name, namePos, "declare it with 'state'");
                Kind(false, name + "'", namePos);
                c.Pos++;   // '
                c.Ws();
                bool add = false;
                if (c.Peek == '+' && c.PeekAt(1) == '=') { add = true; c.Pos += 2; }
                else if (!c.Eat('=')) throw Err($"Expected '=' or '+=' after {name}' at {At(c.Pos)}.");
                var rhs = Rest(c, $"the right-hand side of {name}'");
                if (add)
                {
                    if (Rates[k] == null)
                        throw Err($"{name}' += ... at {At(namePos)} needs an earlier equation for '{name}' (write {name}' = ... first).");
                    Rates[k] = R.Add(Rates[k]!, rhs);
                    return;
                }
                if (Rates[k] != null)
                {
                    if (_rateGenerated[k])
                        throw Err($"{name}' at {At(namePos)}: the {Shorthand.ToString().ToLowerInvariant()} (line {_rateLine[k]}) already gives this equation; " +
                                  $"use {name}' += ... to add a term.");
                    throw Err($"{name}' at {At(namePos)} already has an equation (line {_rateLine[k]}). Use {name}' += ... to add a term.");
                }
                Rates[k] = rhs; _rateLine[k] = LineOf(namePos);
            }

            private void Let(Cursor c)
            {
                string name = c.Ident();
                ExpectEq(c, "let " + name);
                var root = Rest(c, $"a value for '{name}'");
                _later.Remove(name);
                _lets[name] = root;
                LetOrder.Add(name);
            }

            private void Shorthand_(Cursor c, int headPos, RealSystemShorthand kind)
            {
                string word = kind == RealSystemShorthand.Potential ? "potential" : "hamiltonian";
                if (_shorthandPos >= 0) throw Err($"'{word}' at {At(headPos)}: a system takes one potential or hamiltonian (first at {At(_shorthandPos)}).");
                _shorthandPos = headPos;
                Kind(false, word, headPos);
                int n = State.Count;
                if (n % 2 != 0)
                    throw Err($"'{word}' at {At(headPos)} needs an even number of state variables: " +
                              (kind == RealSystemShorthand.Potential ? "positions first, then their velocities" : "coordinates first, then their momenta") +
                              $" (the state has {n}).");
                c.Ws();
                string name = c.Ident();
                ExpectEq(c, word + (name.Length > 0 ? " " + name : ""));
                var root = Rest(c, $"an expression for the {word}");
                int h = n / 2;
                for (int i = 0; i < n; i++)
                    if (Rates[i] != null)
                        throw Err($"'{word}' at {At(headPos)} generates {State[i]}' but line {_rateLine[i]} already gives it. " +
                                  $"Put the {word} first and add terms with {State[i]}' += ...");
                int line = LineOf(headPos);
                for (int i = 0; i < h; i++)
                {
                    if (kind == RealSystemShorthand.Potential)
                    {
                        Rates[i] = new RVar(h + i);                                 // x' = vx
                        Rates[h + i] = R.Neg(new DCtx(i).D(root));                  // vx' = -dV/dx
                    }
                    else
                    {
                        Rates[i] = new DCtx(h + i).D(root);                         // q' =  dH/dp
                        Rates[h + i] = R.Neg(new DCtx(i).D(root));                  // p' = -dH/dq
                    }
                    _rateLine[i] = _rateLine[h + i] = line;
                    _rateGenerated[i] = _rateGenerated[h + i] = true;
                }
                Shorthand = kind;
                _shorthandRoot = root;
                if (name.Length > 0)
                {
                    _later.Remove(name);
                    _lets[name] = root;
                    LetOrder.Add(name);
                }
            }

            private void Launch(Cursor c, int headPos)
            {
                Once(ref _launchPos, headPos, "launch");
                c.Ws(); _launchAPos = c.Pos;
                string a = c.Ident();
                c.Ws();
                if (c.Peek == ',') { c.Pos++; c.Ws(); }
                _launchBPos = c.Pos;
                string b = c.Ident();
                LaunchA = StateIndex(a, _launchAPos, "launch takes two state variables: launch x y");
                LaunchB = StateIndex(b, _launchBPos, "launch takes two state variables: launch x y");
                if (LaunchA == LaunchB) throw Err($"'launch' at {At(headPos)} needs two different state variables.");
                c.Ws();
                if (c.Peek == ',') { c.Pos++; c.Ws(); }
                if (c.AtEnd) return;
                // #2167 — a third launch variable: the depth of a launch volume.
                _launchCPos = c.Pos;
                string z = c.Ident();
                LaunchC = StateIndex(z, _launchCPos, "launch takes two or three state variables: launch x y z");
                if (LaunchC == LaunchA || LaunchC == LaunchB) throw Err($"'launch' at {At(headPos)} needs three different state variables.");
                c.Ws();
                if (!c.AtEnd) throw Err($"Unexpected '{Text[c.Pos]}' at {At(c.Pos)}: launch takes two or three state variables.");
            }

            private void Init(Cursor c, int headPos)
            {
                c.Ws();
                int namePos = c.Pos;
                string name = c.Ident();
                int k = StateIndex(name, namePos, "init sets a state variable: init NAME = value");
                foreach (var prior in InitRoots)
                    if (prior.Index == k) throw Err($"'init {name}' at {At(headPos)} is given twice (first at {At(prior.Pos)}).");
                c.Ws();
                int sign = 0;
                if ((c.Peek == '>' || c.Peek == '<') && c.PeekAt(1) == '=')
                {
                    // init v >= 0 where L = R  /  init v <= 0 where L = R
                    sign = c.Peek == '>' ? 1 : -1;
                    c.Pos += 2;
                    c.Ws();
                    if (!c.Eat('0')) throw Err($"Expected 0 at {At(c.Pos)}: init {name} >= 0 where L = R (or <= 0).");
                    int wordPos = c.Pos;
                    if (c.Ident() != "where") throw Err($"Expected 'where' at {At(wordPos)}: init {name} {(sign > 0 ? ">=" : "<=")} 0 where L = R.");
                }
                else
                {
                    int save = c.Pos;
                    if (c.Ident() == "where") sign = 1; else c.Pos = save;
                }
                if (sign != 0)
                {
                    int eq = c.FindTopLevelAssign();
                    if (eq < 0) throw Err($"'init {name} where' at {At(headPos)} needs an equation: init {name} where H = E.");
                    var lhs = Expr(c.Pos, eq, $"the left side of the equation for '{name}'");
                    var rhs = Expr(eq + 1, c.End, $"the right side of the equation for '{name}'");
                    InitRoots.Add((k, lhs, rhs, sign, namePos));
                    return;
                }
                ExpectEq(c, "init " + name);
                InitRoots.Add((k, Rest(c, $"a launch value for '{name}'"), null, 0, namePos));
            }

            private void Exit(Cursor c)
            {
                c.Ws();
                int save = c.Pos;
                if (c.Ident() == "if")
                {
                    ExitRoots.Add((Rest(c, "a condition after 'exit if'"), null, _rules++));
                    return;
                }
                c.Pos = save;
                int ifPos = c.FindTopLevelWord("if");
                if (ifPos < 0) throw Err($"Expected 'if' in the exit rule at {At(save)}: exit if CONDITION, or exit FATE if CONDITION.");
                var fate = Expr(save, ifPos, "a fate before 'if'");
                var cond = Expr(ifPos + 2, c.End, "a condition after 'if'");
                ExitRoots.Add((cond, fate, _rules++));
            }

            /// <summary>#2165 — <c>attractor NAME at X Y ... radius R [for T]</c>.</summary>
            private void Attractor(Cursor c, int headPos)
            {
                c.Ws();
                int namePos = c.Pos;
                string name = c.Ident();
                if (name.Length == 0)
                    throw Err($"Expected a name after 'attractor' at {At(namePos)}: attractor NAME at X Y ... radius R");
                CheckNewName(name, namePos, "attractor");
                c.Ws();
                int atPos = c.Pos;
                if (c.Ident() != "at")
                    throw Err($"Expected 'at' after attractor '{name}' at {At(atPos)}: attractor {name} at X Y ... radius R");
                int radiusPos = c.FindTopLevelWord("radius");
                if (radiusPos < 0)
                    throw Err($"Attractor '{name}' at {At(headPos)} needs a radius: attractor {name} at X Y ... radius R");
                var at = Coordinates(c.Pos, radiusPos, name);
                if (at.Length != State.Count)
                    throw Err($"Attractor '{name}' at {At(headPos)} gives {at.Length} coordinate{(at.Length == 1 ? "" : "s")}; the state has {State.Count} " +
                              $"({string.Join(", ", State)}). Give one per state variable, separated by spaces or commas " +
                              "(commas when a coordinate has spaces in it).");
                var rc = new Cursor(Text, radiusPos + "radius".Length, c.End);
                int forPos = rc.FindTopLevelWord("for");
                var radius = Expr(radiusPos + "radius".Length, forPos >= 0 ? forPos : c.End, $"a radius for attractor '{name}'");
                RNode? dwell = forPos >= 0 ? Expr(forPos + "for".Length, c.End, $"a settle time after 'for' (attractor '{name}')") : null;
                AttractorRoots.Add((name, at, radius, dwell, _rules++));
            }

            /// <summary>#2165 — the attractor's coordinates between <paramref name="from"/> and
            /// <paramref name="to"/>: split at top-level commas when there are any, else at spaces.</summary>
            private RNode[] Coordinates(int from, int to, string name)
            {
                var parts = new List<(int, int)>();
                bool commas = new Cursor(Text, from, to).FindTopLevel(',') >= 0;
                int depth = 0, start = -1;
                for (int i = from; i <= to; i++)
                {
                    char ch = i < to ? Text[i] : ',';
                    if (ch is '(' or '[') depth++;
                    else if (ch is ')' or ']') { if (depth > 0) depth--; }
                    bool sep = i == to || (depth == 0 && (commas ? ch == ',' : char.IsWhiteSpace(ch)));
                    if (sep)
                    {
                        if (start >= 0) { parts.Add((start, i)); start = -1; }
                        else if (commas && i < to) throw Err($"Attractor '{name}': an empty coordinate at {At(i)}.");
                    }
                    else if (start < 0 && !char.IsWhiteSpace(ch)) start = i;
                }
                if (parts.Count == 0) throw Err($"Attractor '{name}' needs a point after 'at' at {At(from)}: attractor {name} at X Y ... radius R");
                return parts.Select((p, k) => Expr(p.Item1, p.Item2, $"coordinate {k + 1} of attractor '{name}'")).ToArray();
            }
        }

        // ── A small cursor over one statement (whitespace and comments skipped).

        private sealed class Cursor
        {
            private readonly string _s;
            public readonly int Start, End;
            public int Pos;

            public Cursor(string s, int start, int end) { _s = s; Start = start; End = Math.Min(end, s.Length); Pos = start; }

            public bool AtEnd { get { Ws(); return Pos >= End; } }
            public char Peek => Pos < End ? _s[Pos] : '\0';
            public char PeekAt(int k) => Pos + k < End ? _s[Pos + k] : '\0';

            public void Ws()
            {
                while (Pos < End)
                {
                    char c = _s[Pos];
                    if (char.IsWhiteSpace(c)) { Pos++; continue; }
                    if (c == '/' && Pos + 1 < End && _s[Pos + 1] == '/')
                    {
                        while (Pos < End && _s[Pos] != '\n') Pos++;
                        continue;
                    }
                    if (c == '/' && Pos + 1 < End && _s[Pos + 1] == '*')
                    {
                        int close = _s.IndexOf("*/", Pos + 2, StringComparison.Ordinal);
                        Pos = close < 0 || close + 2 > End ? End : close + 2;
                        continue;
                    }
                    break;
                }
            }

            public string Ident()
            {
                Ws();
                int st = Pos;
                if (Pos < End && (char.IsLetter(_s[Pos]) || _s[Pos] == '_'))
                {
                    Pos++;
                    while (Pos < End && (char.IsLetterOrDigit(_s[Pos]) || _s[Pos] == '_')) Pos++;
                }
                return _s[st..Pos];
            }

            public bool Eat(char c)
            {
                Ws();
                if (Pos < End && _s[Pos] == c) { Pos++; return true; }
                return false;
            }

            /// <summary>First <paramref name="target"/> at bracket depth 0, outside comments, from Pos.</summary>
            public int FindTopLevel(char target)
            {
                int depth = 0;
                for (int i = Pos; i < End; i++)
                {
                    char c = _s[i];
                    if (c == '/' && i + 1 < End && _s[i + 1] == '/') { while (i + 1 < End && _s[i + 1] != '\n') i++; continue; }
                    if (c == '/' && i + 1 < End && _s[i + 1] == '*')
                    {
                        int close = _s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                        i = close < 0 ? End : close + 1;
                        continue;
                    }
                    if (c == target && depth == 0) return i;
                    if (c is '(' or '[') depth++;
                    else if (c is ')' or ']') depth--;
                }
                return -1;
            }

            /// <summary>First '=' at bracket depth 0 that is not part of ==, &lt;=, &gt;= or !=.</summary>
            public int FindTopLevelAssign()
            {
                int depth = 0;
                for (int i = Pos; i < End; i++)
                {
                    char c = _s[i];
                    if (c == '/' && i + 1 < End && _s[i + 1] == '/') { while (i + 1 < End && _s[i + 1] != '\n') i++; continue; }
                    if (c is '(' or '[') { depth++; continue; }
                    if (c is ')' or ']') { depth--; continue; }
                    if (c == '=' && depth == 0)
                    {
                        char prev = i > Pos ? _s[i - 1] : ' ', next = i + 1 < End ? _s[i + 1] : ' ';
                        if (next == '=') { i++; continue; }
                        if (prev is '<' or '>' or '!' or '=') continue;
                        return i;
                    }
                }
                return -1;
            }

            /// <summary>First whole word <paramref name="word"/> at bracket depth 0, outside comments, from Pos.</summary>
            public int FindTopLevelWord(string word)
            {
                int depth = 0;
                for (int i = Pos; i < End; i++)
                {
                    char c = _s[i];
                    if (c == '/' && i + 1 < End && _s[i + 1] == '/') { while (i + 1 < End && _s[i + 1] != '\n') i++; continue; }
                    if (c == '/' && i + 1 < End && _s[i + 1] == '*')
                    {
                        int close = _s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                        i = close < 0 ? End : close + 1;
                        continue;
                    }
                    if (c is '(' or '[') { depth++; continue; }
                    if (c is ')' or ']') { depth--; continue; }
                    if (char.IsLetterOrDigit(c) || c == '_')
                    {
                        int st = i;
                        while (i < End && (char.IsLetterOrDigit(_s[i]) || _s[i] == '_' || _s[i] == '.')) i++;
                        if (depth == 0 && i - st == word.Length && string.CompareOrdinal(_s, st, word, 0, word.Length) == 0) return st;
                        i--;
                    }
                }
                return -1;
            }
        }
    }
}
