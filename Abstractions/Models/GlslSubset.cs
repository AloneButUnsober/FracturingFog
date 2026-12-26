// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/GlslSubset.cs
//
// #2231 — the part of GLSL that distance estimators are written in: a small preprocessor (#define of
// a plain word, #ifdef / #ifndef / #else / #endif), a parser and the expression and statement types.
// FragmentariumTranslator turns the result into User Bulb text, GlslRunner evaluates it. Function
// bodies are parsed only when something calls them, so a script's own renderer or colouring may use
// whatever it likes. Everything outside the subset ends in a GlslUnsupportedException that names the
// construct and its line; nothing is guessed or left out silently.
//
// Written from the GLSL specification (Khronos, "The OpenGL Shading Language", version 4.60.8;
// Docs/Resources-Bibliography.md #glsl-spec-4-60); the Fragmentarium
// lines that are not GLSL (#include, #info, #group, #preset, uniform ... slider[...]) are described in
// Docs/Resources-Bibliography.md (#fragmentarium-frag-format).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace FracturingFog.Models
{
    /// <summary>A construct the subset does not have. The message names it and its line.</summary>
    public sealed class GlslUnsupportedException : Exception
    {
        public int Line { get; }
        public GlslUnsupportedException(string message, int line)
            : base(line > 0 ? $"line {line}: {message}" : message) => Line = line;
    }

    public enum GlslType { Void, Bool, Int, Float, Vec2, Vec3, Vec4, Mat2, Mat3, Mat4 }

    // ── expressions ───────────────────────────────────────────────────────────

    public abstract record GExpr
    {
        public int Line { get; init; }
    }

    public sealed record GNum(double Value, GlslType Type) : GExpr;
    public sealed record GName(string Name) : GExpr;
    /// <summary>- + or !.</summary>
    public sealed record GUnary(string Op, GExpr A) : GExpr;
    public sealed record GBinary(string Op, GExpr A, GExpr B) : GExpr;
    public sealed record GCond(GExpr If, GExpr Then, GExpr Else) : GExpr;
    /// <summary>A function or a constructor.</summary>
    public sealed record GCall(string Name, IReadOnlyList<GExpr> Args) : GExpr
    {
        public GCall(string name, params GExpr[] args) : this(name, (IReadOnlyList<GExpr>)args) { }
        public bool Equals(GCall? o) => o != null && Name == o.Name && Args.SequenceEqual(o.Args);
        public override int GetHashCode() => HashCode.Combine(Name, Args.Count);
    }
    public sealed record GMember(GExpr Target, string Field) : GExpr;
    public sealed record GIndex(GExpr Target, GExpr Index) : GExpr;
    /// <summary>=, += and so on; x++ is written as x += 1.</summary>
    public sealed record GAssign(GExpr Target, string Op, GExpr Value) : GExpr;

    // ── statements ────────────────────────────────────────────────────────────

    public abstract record GStmt(int Line);
    public sealed record GBlock(IReadOnlyList<GStmt> Body, int Line) : GStmt(Line);
    public sealed record GDecl(GlslType Type, string Name, GExpr? Init, int Line) : GStmt(Line);
    public sealed record GDo(GExpr Expr, int Line) : GStmt(Line);
    public sealed record GIf(GExpr If, GStmt Then, GStmt? Else, int Line) : GStmt(Line);
    /// <summary>for and while: <paramref name="First"/> runs once, <paramref name="Next"/> after each pass.</summary>
    public sealed record GLoop(GStmt? First, GExpr? While, GExpr? Next, GStmt Body, int Line) : GStmt(Line);
    public sealed record GBreak(int Line) : GStmt(Line);
    public sealed record GContinue(int Line) : GStmt(Line);
    public sealed record GReturn(GExpr? Value, int Line) : GStmt(Line);

    /// <summary>One parameter of a function; Out means the caller's variable is written back.</summary>
    public sealed record GParam(GlslType Type, string Name, bool In, bool Out);

    /// <summary>A function of the script; its body is parsed the first time it is asked for.</summary>
    public sealed class GFunction
    {
        private readonly Func<GBlock> _parse;
        private GBlock? _body;
        public GlslType Type { get; }
        public string Name { get; }
        public IReadOnlyList<GParam> Params { get; }
        public int Line { get; }
        public GBlock Body => _body ??= _parse();
        internal GFunction(GlslType type, string name, IReadOnlyList<GParam> ps, int line, Func<GBlock> parse)
            => (Type, Name, Params, Line, _parse) = (type, name, ps, line, parse);
    }

    /// <summary>A script's code: its uniforms, global variables and functions.</summary>
    public sealed class GlslProgram
    {
        public Dictionary<string, GlslType> Uniforms { get; } = new(StringComparer.Ordinal);
        /// <summary>Global variables in the order written, with their initial values.</summary>
        public List<GDecl> Globals { get; } = new();
        /// <summary>By name; more than one when the script overloads it.</summary>
        public Dictionary<string, List<GFunction>> Functions { get; } = new(StringComparer.Ordinal);
        /// <summary>Global declarations outside the subset, by variable name: an error only when used.</summary>
        public Dictionary<string, GlslUnsupportedException> Unread { get; } = new(StringComparer.Ordinal);

        public static bool TypeOf(string word, out GlslType type)
        {
            type = word switch
            {
                "void" => GlslType.Void, "bool" => GlslType.Bool, "int" => GlslType.Int,
                "float" or "double" => GlslType.Float,
                "vec2" or "dvec2" => GlslType.Vec2, "vec3" or "dvec3" => GlslType.Vec3, "vec4" or "dvec4" => GlslType.Vec4,
                "mat2" or "dmat2" => GlslType.Mat2, "mat3" or "dmat3" => GlslType.Mat3, "mat4" or "dmat4" => GlslType.Mat4,
                _ => (GlslType)(-1),
            };
            return (int)type >= 0;
        }

        public static int Size(GlslType t) => t switch
        {
            GlslType.Vec2 => 2, GlslType.Vec3 => 3, GlslType.Vec4 => 4,
            GlslType.Mat2 => 4, GlslType.Mat3 => 9, GlslType.Mat4 => 16, _ => 1,
        };

        public static bool IsVec(GlslType t) => t is GlslType.Vec2 or GlslType.Vec3 or GlslType.Vec4;
        public static bool IsMat(GlslType t) => t is GlslType.Mat2 or GlslType.Mat3 or GlslType.Mat4;

        /// <summary>Read a script's code. Only a broken top level throws (an unclosed brace).</summary>
        public static GlslProgram Parse(string text)
        {
            var program = new GlslProgram();
            new GlslParser(GlslLexer.Read(text), program).TopLevel();
            return program;
        }
    }

    // ── words ─────────────────────────────────────────────────────────────────

    internal enum GTok : byte { Word, Number, Sign, End }

    internal readonly record struct GToken(GTok Kind, string Text, int Line)
    {
        public bool Is(string s) => Kind is GTok.Sign or GTok.Word && Text == s;
    }

    internal static class GlslLexer
    {
        private const int MaxTokens = 400_000, MaxExpansion = 64;

        private static readonly string[] Signs =
        {
            "<<=", ">>=", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<=", ">=", "==", "!=", "&&", "||", "^^", "<<", ">>",
        };

        public static List<GToken> Read(string text)
        {
            var result = new List<GToken>();
            var macros = new Dictionary<string, List<GToken>?>(StringComparer.Ordinal);   // null: a macro with arguments
            // One entry per open #if: whether this branch is read, and whether one was.
            var open = new Stack<(bool Now, bool Taken)>();
            bool inComment = false, inPreset = false, inVertex = false;
            int line = 0;
            string? carry = null;

            foreach (string raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                line++;
                string s = carry + StripComments(raw, ref inComment);
                carry = null;
                if (s.EndsWith('\\')) { carry = s[..^1]; continue; }
                string t = s.TrimStart();
                if (t.Length > 0 && t[0] == '#')
                {
                    string body = t[1..].Trim();
                    int end = 0;
                    while (end < body.Length && (char.IsAsciiLetterOrDigit(body[end]) || body[end] == '_')) end++;
                    string word = body[..end], rest = body[end..].Trim();
                    // Fragmentarium's own blocks: saved settings, and the vertex program.
                    if (word.Equals("preset", StringComparison.OrdinalIgnoreCase)) { inPreset = true; continue; }
                    if (word.Equals("endpreset", StringComparison.OrdinalIgnoreCase)) { inPreset = false; continue; }
                    if (word.Equals("vertex", StringComparison.OrdinalIgnoreCase)) { inVertex = true; continue; }
                    if (word.Equals("endvertex", StringComparison.OrdinalIgnoreCase)) { inVertex = false; continue; }
                    if (inPreset || inVertex) continue;
                    bool reading = open.All(o => o.Now);
                    switch (word)
                    {
                        case "ifdef": case "ifndef":
                        {
                            bool yes = reading && macros.ContainsKey(rest.Split(' ', '\t')[0]) == (word == "ifdef");
                            open.Push((yes, yes));
                            break;
                        }
                        case "if":
                        {
                            bool yes = reading && Condition(rest, macros, line);
                            open.Push((yes, yes));
                            break;
                        }
                        case "elif":
                        {
                            if (open.Count == 0) throw new GlslUnsupportedException("#elif without #if", line);
                            var (_, taken) = open.Pop();
                            bool outer = open.All(o => o.Now);
                            bool yes = outer && !taken && Condition(rest, macros, line);
                            open.Push((yes, taken || yes));
                            break;
                        }
                        case "else":
                        {
                            if (open.Count == 0) throw new GlslUnsupportedException("#else without #if", line);
                            var (_, taken) = open.Pop();
                            open.Push((open.All(o => o.Now) && !taken, true));
                            break;
                        }
                        case "endif":
                            if (open.Count == 0) throw new GlslUnsupportedException("#endif without #if", line);
                            open.Pop();
                            break;
                        case "define" when reading:
                        {
                            int e = 0;
                            while (e < rest.Length && (char.IsAsciiLetterOrDigit(rest[e]) || rest[e] == '_')) e++;
                            if (e == 0) break;
                            string name = rest[..e];
                            if (e < rest.Length && rest[e] == '(') macros[name] = null;
                            else { var def = new List<GToken>(); Split(rest[e..], line, def); macros[name] = def; }
                            break;
                        }
                        case "undef" when reading: macros.Remove(rest); break;
                        // #include, #info, #group, #camera, #buffer, #version ...: nothing to run.
                    }
                    continue;
                }
                if (inPreset || inVertex || !open.All(o => o.Now)) continue;
                // A control: the declaration, then its widget, which is not GLSL.
                if (t.StartsWith("uniform", StringComparison.Ordinal) && t.Length > 7 && char.IsWhiteSpace(t[7]) && t.IndexOf(';') is > 0 and var semi)
                    s = t[..(semi + 1)];
                int before = result.Count;
                Split(s, line, result);
                Expand(result, before, macros);
                if (result.Count > MaxTokens) throw new GlslUnsupportedException("the script is too long", line);
            }
            if (carry != null) Split(carry, line, result);
            result.Add(new GToken(GTok.End, "the end of the script", line));
            return result;
        }

        // #if with a number or defined(NAME); anything more is refused.
        private static bool Condition(string s, Dictionary<string, List<GToken>?> macros, int line)
        {
            s = s.Trim();
            bool not = false;
            while (s.StartsWith('!')) { not = !not; s = s[1..].Trim(); }
            if (s.StartsWith("defined", StringComparison.Ordinal))
                return macros.ContainsKey(s[7..].Trim().TrimStart('(').TrimEnd(')').Trim()) != not;
            if (macros.TryGetValue(s, out var def) && def is { Count: 1 }) s = def[0].Text;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) return v != 0 != not;
            throw new GlslUnsupportedException($"'#if {s}' (only a number or defined(NAME) can be tested)", line);
        }

        private static void Expand(List<GToken> toks, int from, Dictionary<string, List<GToken>?> macros)
        {
            if (macros.Count == 0) return;
            int budget = MaxExpansion;
            for (int i = from; i < toks.Count; i++)
            {
                if (toks[i].Kind != GTok.Word || !macros.TryGetValue(toks[i].Text, out var def)) continue;
                int line = toks[i].Line;
                if (def == null) continue;   // refused where it is called, as an unknown function
                if (budget-- == 0) throw new GlslUnsupportedException($"'#define {toks[i].Text}' uses itself", line);
                toks.RemoveAt(i);
                toks.InsertRange(i, def.Select(d => d with { Line = line }));
                i--;
            }
        }

        private static string StripComments(string s, ref bool inComment)
        {
            if (!inComment && s.IndexOf('/') < 0) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                bool two = i + 1 < s.Length;
                if (inComment) { if (two && s[i] == '*' && s[i + 1] == '/') { inComment = false; i++; } continue; }
                if (two && s[i] == '/' && s[i + 1] == '/') break;
                if (two && s[i] == '/' && s[i + 1] == '*') { inComment = true; i++; sb.Append(' '); continue; }
                sb.Append(s[i]);
            }
            return sb.ToString();
        }

        private static void Split(string s, int line, List<GToken> to)
        {
            for (int i = 0; i < s.Length;)
            {
                char ch = s[i];
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                int start = i;
                if (char.IsAsciiLetter(ch) || ch == '_')
                {
                    while (i < s.Length && (char.IsAsciiLetterOrDigit(s[i]) || s[i] == '_')) i++;
                    to.Add(new GToken(GTok.Word, s[start..i], line));
                }
                else if (char.IsAsciiDigit(ch) || ch == '.' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1]))
                {
                    if (ch == '0' && i + 1 < s.Length && s[i + 1] is 'x' or 'X') throw new GlslUnsupportedException("a hexadecimal number", line);
                    while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
                    if (i < s.Length && s[i] == '.') { i++; while (i < s.Length && char.IsAsciiDigit(s[i])) i++; }
                    if (i < s.Length && s[i] is 'e' or 'E')
                    {
                        int e = i + 1;
                        if (e < s.Length && s[e] is '+' or '-') e++;
                        if (e < s.Length && char.IsAsciiDigit(s[e])) { i = e; while (i < s.Length && char.IsAsciiDigit(s[i])) i++; }
                    }
                    string number = s[start..i];
                    // The suffixes f, F and lf say float or double: the value is the same.
                    if (i < s.Length && s[i] is 'f' or 'F') { i++; number += "f"; }
                    else if (i + 1 < s.Length && s[i] is 'l' or 'L' && s[i + 1] is 'f' or 'F') { i += 2; number += "f"; }
                    to.Add(new GToken(GTok.Number, number, line));
                }
                else
                {
                    string sign = Array.Find(Signs, x => string.CompareOrdinal(s, i, x, 0, x.Length) == 0) ?? ch.ToString();
                    i += sign.Length;
                    to.Add(new GToken(GTok.Sign, sign, line));
                }
            }
        }
    }

    // ── parser ────────────────────────────────────────────────────────────────

    internal sealed class GlslParser
    {
        private const int MaxDepth = 200;

        private readonly List<GToken> _t;
        private readonly GlslProgram _program;
        private int _i;
        private int _depth;

        public GlslParser(List<GToken> tokens, GlslProgram program, int at = 0) => (_t, _program, _i) = (tokens, program, at);

        private GToken Now => _t[_i];
        private GToken Peek(int n = 1) => _t[Math.Min(_i + n, _t.Count - 1)];
        private bool At(string s) => Now.Is(s);
        private bool Take(string s) { if (!Now.Is(s)) return false; _i++; return true; }
        private void Need(string s)
        {
            if (!Take(s)) throw new GlslUnsupportedException($"expected '{s}' before '{Now.Text}'", Now.Line);
        }

        private static readonly HashSet<string> Qualifiers = new(StringComparer.Ordinal)
            { "const", "highp", "mediump", "lowp", "precise", "invariant", "flat", "smooth", "centroid", "static", "varying", "attribute", "uniform", "inout", "in", "out", "layout", "precision" };

        // ── the top level ─────────────────────────────────────────────────────

        public void TopLevel()
        {
            while (Now.Kind != GTok.End)
            {
                if (Take(";")) continue;
                int start = _i;
                try { Declaration(); }
                catch (GlslUnsupportedException ex)
                {
                    // Something else than this subset at the top level (a struct, an array): skip it, and
                    // remember the names it introduces, so a use of one says what the matter is.
                    _i = start;
                    while (Now.Kind != GTok.End && !At(";") && !At("{"))
                    {
                        if (Now.Kind == GTok.Word && !Qualifiers.Contains(Now.Text) && !GlslProgram.TypeOf(Now.Text, out _)) _program.Unread.TryAdd(Now.Text, ex);
                        if (At("=")) { SkipTo(";"); break; }
                        _i++;
                    }
                    if (At("{")) SkipBraces();
                }
            }
        }

        private void Declaration()
        {
            bool uniform = false;
            while (Now.Kind == GTok.Word && Qualifiers.Contains(Now.Text))
            {
                uniform |= Now.Text == "uniform";
                if (Now.Text is "layout" or "precision") throw new GlslUnsupportedException($"'{Now.Text}'", Now.Line);
                _i++;
            }
            int line = Now.Line;
            var type = Type();
            string name = Name();
            if (At("(")) { Function(type, name, line); return; }
            while (true)
            {
                if (At("[")) throw new GlslUnsupportedException($"the array '{name}'", Now.Line);
                if (uniform) _program.Uniforms[name] = type;
                else
                {
                    GExpr? init = Take("=") ? Assignment() : null;
                    _program.Globals.Add(new GDecl(type, name, init, line));
                }
                if (Take(",")) { name = Name(); continue; }
                Need(";");
                return;
            }
        }

        private void Function(GlslType type, string name, int line)
        {
            Need("(");
            var ps = new List<GParam>();
            if (At("void") && Peek().Is(")")) _i++;
            while (!Take(")"))
            {
                bool isIn = true, isOut = false;
                while (Now.Kind == GTok.Word && Qualifiers.Contains(Now.Text))
                {
                    if (Now.Text == "inout") isOut = true;
                    else if (Now.Text == "out") { isOut = true; isIn = false; }
                    _i++;
                }
                var t = Type();
                string n = Now.Kind == GTok.Word ? Name() : "";
                if (At("[")) throw new GlslUnsupportedException($"the array '{n}'", Now.Line);
                ps.Add(new GParam(t, n, isIn, isOut));
                if (!Take(",") && !At(")")) Need(")");
            }
            if (Take(";")) return;   // declared here, written later
            if (!At("{")) Need("{");
            int body = _i;
            SkipBraces();
            if (!_program.Functions.TryGetValue(name, out var list)) _program.Functions[name] = list = new();
            list.Add(new GFunction(type, name, ps, line, () => new GlslParser(_t, _program, body).Block()));
        }

        private void SkipTo(string s) { while (Now.Kind != GTok.End && !At(s)) _i++; }

        private void SkipBraces()
        {
            int depth = 0, line = Now.Line;
            for (; ; _i++)
            {
                if (Now.Kind == GTok.End) throw new GlslUnsupportedException("a '{' without its '}'", line);
                if (At("{")) depth++;
                else if (At("}") && --depth == 0) { _i++; return; }
            }
        }

        private GlslType Type()
        {
            if (Now.Kind == GTok.Word && GlslProgram.TypeOf(Now.Text, out var t)) { _i++; return t; }
            throw new GlslUnsupportedException(Now.Text == "struct" ? "a struct" : $"the type '{Now.Text}'", Now.Line);
        }

        private string Name()
        {
            if (Now.Kind != GTok.Word) throw new GlslUnsupportedException($"expected a name before '{Now.Text}'", Now.Line);
            return _t[_i++].Text;
        }

        // ── statements ────────────────────────────────────────────────────────

        public GBlock Block()
        {
            int line = Now.Line;
            Need("{");
            var body = new List<GStmt>();
            while (!Take("}"))
            {
                if (Now.Kind == GTok.End) throw new GlslUnsupportedException("a '{' without its '}'", line);
                Statement(body);
            }
            return new GBlock(body, line);
        }

        private GStmt One()
        {
            var list = new List<GStmt>();
            int line = Now.Line;
            Statement(list);
            return list.Count == 1 ? list[0] : new GBlock(list, line);
        }

        private void Statement(List<GStmt> to)
        {
            if (++_depth > MaxDepth) throw new GlslUnsupportedException("statements nested too deeply", Now.Line);
            int line = Now.Line;
            if (At("{")) to.Add(Block());
            else if (Take(";")) { }
            else if (Take("if"))
            {
                Need("(");
                var c = Expression();
                Need(")");
                var then = One();
                to.Add(new GIf(c, then, Take("else") ? One() : null, line));
            }
            else if (Take("for"))
            {
                Need("(");
                GStmt? first = null;
                if (!Take(";"))
                {
                    var list = new List<GStmt>();
                    Simple(list);
                    first = list.Count == 1 ? list[0] : new GBlock(list, line);
                }
                GExpr? test = At(";") ? null : Expression();
                Need(";");
                GExpr? next = At(")") ? null : Expression();
                Need(")");
                to.Add(new GLoop(first, test, next, One(), line));
            }
            else if (Take("while"))
            {
                Need("(");
                var c = Expression();
                Need(")");
                to.Add(new GLoop(null, c, null, One(), line));
            }
            else if (Take("break")) { Need(";"); to.Add(new GBreak(line)); }
            else if (Take("continue")) { Need(";"); to.Add(new GContinue(line)); }
            else if (Take("return"))
            {
                GExpr? v = At(";") ? null : Expression();
                Need(";");
                to.Add(new GReturn(v, line));
            }
            else if (Now.Text is "do" or "switch" or "discard" or "goto" && Now.Kind == GTok.Word)
                throw new GlslUnsupportedException($"the statement '{Now.Text}'", line);
            else Simple(to);
            _depth--;
        }

        // A declaration or an expression, up to its semicolon.
        private void Simple(List<GStmt> to)
        {
            int line = Now.Line;
            while (Now.Kind == GTok.Word && Now.Text is "const" or "highp" or "mediump" or "lowp" or "precise") _i++;
            if (Now.Kind == GTok.Word && Peek().Kind == GTok.Word)
            {
                var type = Type();
                do
                {
                    string name = Name();
                    if (At("[")) throw new GlslUnsupportedException($"the array '{name}'", Now.Line);
                    to.Add(new GDecl(type, name, Take("=") ? Assignment() : null, line));
                }
                while (Take(","));
            }
            else to.Add(new GDo(Expression(), line));
            Need(";");
        }

        // ── expressions, loosest first ────────────────────────────────────────

        private GExpr Expression()
        {
            var e = Assignment();
            // The comma operator: only useful in a for header, "i++, s *= 2".
            while (At(",")) { int line = Now.Line; _i++; e = new GBinary(",", e, Assignment()) { Line = line }; }
            return e;
        }

        private GExpr Assignment()
        {
            if (++_depth > MaxDepth) throw new GlslUnsupportedException("an expression nested too deeply", Now.Line);
            try
            {
                var a = Ternary();
                if (Now.Kind == GTok.Sign && Now.Text is "=" or "+=" or "-=" or "*=" or "/=")
                {
                    var t = _t[_i++];
                    return new GAssign(a, t.Text, Assignment()) { Line = t.Line };
                }
                if (Now.Kind == GTok.Sign && Now.Text is "%=" or "&=" or "|=" or "^=" or "<<=" or ">>=")
                    throw new GlslUnsupportedException($"'{Now.Text}'", Now.Line);
                return a;
            }
            finally { _depth--; }
        }

        private GExpr Ternary()
        {
            var c = Binary(0);
            if (!At("?")) return c;
            int line = Now.Line;
            _i++;
            var a = Assignment();
            Need(":");
            return new GCond(c, a, Assignment()) { Line = line };
        }

        private static readonly string[][] Levels =
        {
            new[] { "||" }, new[] { "^^" }, new[] { "&&" }, new[] { "==", "!=" }, new[] { "<", ">", "<=", ">=" },
            new[] { "+", "-" }, new[] { "*", "/", "%" },
        };

        private GExpr Binary(int level)
        {
            if (level == Levels.Length) return Unary();
            var a = Binary(level + 1);
            while (Now.Kind == GTok.Sign && Array.IndexOf(Levels[level], Now.Text) >= 0)
            {
                var t = _t[_i++];
                a = new GBinary(t.Text, a, Binary(level + 1)) { Line = t.Line };
            }
            if (Now.Kind == GTok.Sign && Now.Text is "&" or "|" or "^" or "<<" or ">>") throw new GlslUnsupportedException($"the bit operator '{Now.Text}'", Now.Line);
            return a;
        }

        private GExpr Unary()
        {
            var t = Now;
            if (t.Is("-") || t.Is("+") || t.Is("!"))
            {
                _i++;
                if (++_depth > MaxDepth) throw new GlslUnsupportedException("an expression nested too deeply", t.Line);
                var a = Unary();
                _depth--;
                return t.Text == "+" ? a : new GUnary(t.Text, a) { Line = t.Line };
            }
            if (t.Is("++") || t.Is("--")) { _i++; return Step(Unary(), t); }
            if (t.Is("~")) throw new GlslUnsupportedException("the bit operator '~'", t.Line);
            return Postfix();
        }

        private static GExpr Step(GExpr a, GToken t)
            => new GAssign(a, t.Text == "++" ? "+=" : "-=", new GNum(1, GlslType.Int) { Line = t.Line }) { Line = t.Line };

        private GExpr Postfix()
        {
            var a = Primary();
            while (true)
            {
                var t = Now;
                if (Take(".")) a = new GMember(a, Name()) { Line = t.Line };
                else if (Take("[")) { var i = Expression(); Need("]"); a = new GIndex(a, i) { Line = t.Line }; }
                else if (t.Is("++") || t.Is("--")) { _i++; a = Step(a, t); }
                else return a;
            }
        }

        private GExpr Primary()
        {
            var t = _t[_i];
            if (Take("(")) { var e = Expression(); Need(")"); return e; }
            if (t.Kind == GTok.Number)
            {
                _i++;
                string s = t.Text.TrimEnd('f');
                bool whole = s == t.Text && s.All(char.IsAsciiDigit);
                return new GNum(double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture), whole ? GlslType.Int : GlslType.Float) { Line = t.Line };
            }
            if (t.Kind != GTok.Word) throw new GlslUnsupportedException($"unexpected '{t.Text}'", t.Line);
            _i++;
            if (t.Text is "true" or "false") return new GNum(t.Text == "true" ? 1 : 0, GlslType.Bool) { Line = t.Line };
            if (At("[") && GlslProgram.TypeOf(t.Text, out _)) throw new GlslUnsupportedException("an array", t.Line);
            if (!Take("(")) return new GName(t.Text) { Line = t.Line };
            var args = new List<GExpr>();
            if (At("void") && Peek().Is(")")) _i++;
            while (!Take(")"))
            {
                args.Add(Assignment());
                if (!Take(",") && !At(")")) Need(")");
            }
            return new GCall(t.Text, args) { Line = t.Line };
        }
    }
}
