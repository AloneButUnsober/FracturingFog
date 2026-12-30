// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/MathPlaneSceneLanguage.cs
//
// #2220 — the Math Plane 2D and 3D scene text for a code editor: token colours,
// completion by context, hover help, the error span and the one-statement-per-line
// form. The scene grammars (MathPlaneScene, MathPlane3DScene and their scripts) stay
// the only parsers: this file cuts statements and tokens with their own SplitStatements /
// Tokenize, reads objects with their own TryParse, and takes type names, launch rules,
// planes and keys from their own lists. The statement and action words are listed here
// with their usage; S2220MathPlaneSceneLanguageTests compares them with the words the
// parsers accept.
//
// One function, Expected, says which words may come next in a statement. Completion
// offers them, and a written word is coloured by what it is there, so the two agree.
//
// A quoted part is the plot language (PlotExpression), a User System's text or a
// caption. The first two are handed to the equation tokenizer and completion.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FracturingFog.Models
{
    /// <summary>#2220 — a word of the scene text with its usage line.</summary>
    public sealed record MathPlaneSceneWord(string Text, string Usage);

    /// <summary>#2220 — completion at the caret: the list replaces the text from <see cref="Start"/>.
    /// <see cref="OpenEmpty"/>: worth showing before anything is typed (the value of a KEY=).</summary>
    public sealed record MathPlaneSceneCompletion(int Start, string Prefix, bool OpenEmpty, IReadOnlyList<DslCompletionItem> Items);

    public static class MathPlaneSceneLanguage
    {
        /// <summary>The --param pairs of a fractal type with its defaults (<see cref="FamilyParamKeys"/>).</summary>
        public delegate IReadOnlyList<KeyValuePair<string, string>> FamilyKeys(FractalType type);

        private static MathPlaneSceneWord W(string text, string usage) => new(text, usage);

        // ── Words ────────────────────────────────────────────────────────────

        private const string OnOffUse = " on|off";

        private static readonly MathPlaneSceneWord[] Statements2D =
        {
            W("point", "point NAME x y: a point"),
            W("vector", "vector NAME x y [from x0 y0]: an arrow"),
            W("segment", "segment NAME x1 y1 x2 y2: a line between two points"),
            W("polyline", "polyline NAME x1 y1 x2 y2 ...: two or more points joined"),
            W("curve", "curve NAME explicit|parametric|polar|implicit \"expression\" ... [min max]: a plotted curve"),
            W("region", "region NAME \"condition(x, y)\": shaded where the condition holds"),
            W("trajectory", "trajectory NAME FAMILY A B [LAUNCH] [KEY=VALUE ...]: the path of one launch"),
            W("flow", "flow NAME \"SYSTEM\" [KEY=VALUE ...]: streamlines of a User System of two variables"),
            W("cloud", "cloud NAME \"SYSTEM\" A B [A2 B2] [KEY=VALUE ...]: the points of many launches of a User System"),
            W("map", "map \"f(z)\": the complex map, in z and c"),
            W("phase", "phase off|on|contours: colour the background by arg f(z)"),
            W("probe", "probe x y: a pinned f'(z) read-out at x + iy"),
            W("orbit", "orbit N: the orbit of 0 under the map, N steps"),
            W("cobweb", "cobweb x0 [N] [\"f(x)\"]: the cobweb of a real map from x0"),
            W("step", "step SECONDS [ease E] ACTION ...: a timed script step"),
            W("with", "with [SECONDS] [ease E] ACTION ...: runs alongside the step before it"),
            W("axes", "axes" + OnOffUse), W("grid", "grid" + OnOffUse), W("ticks", "ticks" + OnOffUse),
            W("labels", "labels auto|offset|fixed:N|sci:N: how axis numbers are written"),
            W("det", "det" + OnOffUse + ": the unit square's image, with the determinant"),
            W("eigen", "eigen" + OnOffUse + ": the map's real eigenvectors"),
            W("lengths", "lengths" + OnOffUse + ": vector lengths after the map"),
        };

        private static readonly MathPlaneSceneWord[] Statements3D =
        {
            W("point", "point NAME x y z: a point"),
            W("vector", "vector NAME x y z [from x0 y0 z0]: an arrow"),
            W("segment", "segment NAME x1 y1 z1 x2 y2 z2: a line between two points"),
            W("polyline", "polyline NAME x1 y1 z1 x2 y2 z2 ...: two or more points joined"),
            W("curve", "curve NAME \"x(t)\" \"y(t)\" \"z(t)\" tmin tmax: a space curve"),
            W("surface", "surface NAME explicit|parametric|implicit \"expression\" ... [ranges] [mesh N]: a surface"),
            W("fractal", "fractal NAME TYPE [KEY=VALUE ...] [mesh N]: a 3D fractal as a surface"),
            W("orbit", "orbit NAME TYPE x y z [steps N] [KEY=VALUE ...]: a point's orbit under a 3D fractal"),
            W("geodesic", "geodesic NAME A B [KEY=VALUE ...]: a light path past the black holes"),
            W("orbit3", "orbit3 NAME spinbinary|mixmaster|user ... A B [KEY=VALUE ...]: a path in space"),
            W("step", "step SECONDS [ease E] ACTION ...: a timed script step"),
            W("with", "with [SECONDS] [ease E] ACTION ...: runs alongside the step before it"),
            W("axes", "axes" + OnOffUse), W("ticks", "ticks" + OnOffUse),
            W("grid", "grid xy|xz|yz ... | off: which grid planes are drawn"),
            W("fill", "fill xy|xz|yz ... | off: translucent grid planes"),
            W("shading", "shading smooth|flat"),
            W("labels", "labels auto|offset|fixed:N|sci:N: how axis numbers are written"),
            W("det", "det" + OnOffUse + ": the unit cube's image, with the determinant"),
            W("eigen", "eigen" + OnOffUse + ": the map's real eigenvectors"),
            W("lengths", "lengths" + OnOffUse + ": vector lengths after the map"),
        };

        private static readonly MathPlaneSceneWord[] Actions2D =
        {
            W("wait", "wait: nothing changes"),
            W("show", "show NAME ...: fade objects in"),
            W("hide", "hide NAME ...: fade objects out"),
            W("draw", "draw NAME: reveal an object along its length"),
            W("move", "move NAME x y: move an object to x y"),
            W("t", "t V: the map's time, 0 to 1"),
            W("matrix", "matrix a b c d: the map's matrix, row by row"),
            W("c", "c re im: the constant c"),
            W("orbit", "orbit N: orbit steps shown"),
            W("cobweb", "cobweb N: cobweb steps shown"),
            W("phase", "phase on|contours|off: the phase portrait"),
            W("caption", "caption \"TEXT\": a caption (\"\" fades it out)"),
            W("camera", "camera x y [zoom]: shift and zoom the view"),
        };

        private static readonly MathPlaneSceneWord[] Actions3D =
        {
            W("wait", "wait: nothing changes"),
            W("show", "show NAME ...: fade objects in"),
            W("hide", "hide NAME ...: fade objects out"),
            W("draw", "draw NAME: reveal an object along its length"),
            W("move", "move NAME x y z: move an object to x y z"),
            W("t", "t V: the map's time, 0 to 1"),
            W("matrix", "matrix M11 ... M33: the map's nine numbers, row by row"),
            W("caption", "caption \"TEXT\": a caption (\"\" fades it out)"),
            W("camera", "camera yaw pitch [distance]: degrees round z, degrees up, distance factor"),
        };

        private static readonly MathPlaneSceneWord[] EaseWords =
        {
            W("none", "constant speed"), W("in", "slow start"), W("out", "slow end"), W("inout", "slow start and end"),
        };

        // The Okabe-Ito names of MathPlaneScene.DefaultPalette (bibliography: Okabe-Ito entry).
        private static readonly string[] PaletteNames =
        { "orange", "sky blue", "bluish green", "yellow", "blue", "vermillion", "reddish purple" };

        /// <summary>The words a statement can start with.</summary>
        public static IReadOnlyList<MathPlaneSceneWord> Statements(bool is3D) => is3D ? Statements3D : Statements2D;

        /// <summary>The actions of <c>step</c> / <c>with</c>.</summary>
        public static IReadOnlyList<MathPlaneSceneWord> Actions(bool is3D) => is3D ? Actions3D : Actions2D;

        /// <summary>The words after <c>ease</c>.</summary>
        public static IReadOnlyList<MathPlaneSceneWord> Eases => EaseWords;

        private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
        private static bool IsScript(string head) => Same(head, "step") || Same(head, "with");
        private static bool IsQuoted(string t) => t.StartsWith('"');

        // ── What may come next ───────────────────────────────────────────────

        /// <summary>Words that may follow <paramref name="prev"/> (the statement's tokens so far).
        /// <paramref name="scene"/> is the whole text (object names for the script), or null to
        /// leave names and family keys out.</summary>
        private static List<DslCompletionItem> Expected(IReadOnlyList<string> prev, bool is3D, string? scene, FamilyKeys? families)
        {
            var list = new List<DslCompletionItem>();
            void Add(string text, string doc, DslCompletionKind kind = DslCompletionKind.Type) => list.Add(new(text, kind, doc));
            void AddAll(IEnumerable<string> words, string doc) { foreach (var w in words) Add(w, doc); }

            if (prev.Count == 0)
            {
                foreach (var s in Statements(is3D)) Add(s.Text, s.Usage, DslCompletionKind.Keyword);
                return list;
            }

            string head = prev[0].ToLowerInvariant();
            int k = prev.Count;

            if (IsScript(head)) { ExpectedInStep(prev, is3D, scene, list); return list; }

            int Numbers(int from)
            {
                int n = 0;
                while (from + n < k && MathPlaneScene.TryNum(prev[from + n], out _)) n++;
                return n;
            }
            int quotes = prev.Count(IsQuoted);

            void Options(bool mesh = false)
            {
                if (Same(prev[^1], "mesh") || Same(prev[^1], "steps")) return;   // a number comes next
                if (!prev.Any(p => Same(p, "hidden"))) Add("hidden", "Option: not drawn (a script step can show it)");
                if (!prev.Any(p => Same(p, "nolabel"))) Add("nolabel", "Option: no name beside the object");
                if (mesh && !prev.Any(p => Same(p, "mesh")))
                    Add("mesh", $"mesh N: cells a side, {MathPlane3DScene.MinMesh} to {MathPlane3DScene.MaxMesh}");
                if (!prev.Any(p => p.StartsWith('#')))
                    for (int i = 0; i < PaletteNames.Length; i++)
                        Add("#" + (MathPlaneScene.DefaultPalette[i] & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture),
                            "Colour: " + PaletteNames[i] + " (colour-blind safe). Any #RRGGBB works" + (is3D ? ", and #RRGGBBAA." : "."));
            }
            void Keys(IEnumerable<(string Key, string Doc)> keys)
            {
                foreach (var (key, doc) in keys)
                    if (!prev.Any(p => p.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)))
                        Add(key + "=", doc, DslCompletionKind.Member);
            }
            void Family(FractalType type)
            {
                if (Same(prev[^1], "steps") || Same(prev[^1], "mesh") || families == null) return;
                Keys(FamilyPairs(families, type).Select(kv => (kv.Key, "Setting of " + type + (kv.Value.Length > 0 ? ", default " + kv.Value : ""))));
            }
            void SystemKeys(int textAt, MathPlaneUserUse use)
            {
                if (textAt < k && MathPlaneUserSystem.TryUnquote(prev[textAt], out string text, out _)
                    && MathPlaneUserSystem.Parse(text, out _) is { } sys)
                    Keys(MathPlaneUserSystem.KeyNames(sys, use));
            }

            switch (head)
            {
                case "axes": case "ticks": case "det": case "eigen": case "lengths":
                    if (k == 1) AddAll(new[] { "on", "off" }, WordUsage(head, is3D));
                    break;
                case "grid": case "fill":
                    if (!is3D) { if (k == 1 && head == "grid") AddAll(new[] { "on", "off" }, WordUsage(head, is3D)); break; }
                    if (prev.Any(p => Same(p, "off"))) break;
                    AddAll(new[] { "xy", "xz", "yz" }.Where(p => !prev.Any(q => Same(p, q))), WordUsage(head, is3D));
                    if (k == 1) Add("off", WordUsage(head, is3D));
                    break;
                case "shading":
                    if (k == 1 && is3D) AddAll(new[] { "smooth", "flat" }, WordUsage(head, is3D));
                    break;
                case "labels":
                    if (k == 1)
                    {
                        Add("auto", "As many digits as the zoom needs");
                        Add("offset", "The common part once, then the differences");
                        Add("fixed:3", "A fixed number of decimals");
                        Add("sci:3", "Scientific notation with N digits");
                    }
                    break;
                case "phase":
                    if (k == 1 && !is3D) AddAll(new[] { "off", "on", "contours" }, WordUsage(head, is3D));
                    break;

                case "point": case "vector": case "segment": case "polyline":
                {
                    int dims = is3D ? 3 : 2, need = head is "segment" or "polyline" ? 2 * dims : dims;
                    int n = Numbers(2), after = 2 + n;
                    if (k < 2 || n < need) break;
                    if (head == "vector" && after < k && Same(prev[after], "from")) { if (Numbers(after + 1) >= dims) Options(); break; }
                    if (head == "vector" && after == k) Add("from", is3D ? "from x0 y0 z0: the arrow's tail" : "from x0 y0: the arrow's tail");
                    Options();
                    break;
                }

                case "curve" when is3D:
                    if (quotes >= 3 && Numbers(5) >= 2) Options();
                    break;
                case "curve":
                    if (k == 2)
                    {
                        Add("explicit", "explicit \"f(x)\" [xmin xmax]");
                        Add("parametric", "parametric \"x(t)\" \"y(t)\" tmin tmax");
                        Add("polar", "polar \"r(theta)\" [thetamin thetamax]");
                        Add("implicit", "implicit \"F(x, y)\": where F = 0");
                    }
                    else if (k > 2 && quotes >= (Same(prev[2], "parametric") ? 2 : 1)) Options();
                    break;
                case "region":
                    if (!is3D && quotes >= 1) Options();
                    break;
                case "surface":
                    if (!is3D) break;
                    if (k == 2)
                    {
                        Add("explicit", "explicit \"f(x, y)\" [xmin xmax ymin ymax]");
                        Add("parametric", "parametric \"x(u,v)\" \"y(u,v)\" \"z(u,v)\" umin umax vmin vmax");
                        Add("implicit", "implicit \"F(x, y, z)\" [xmin xmax ymin ymax zmin zmax]");
                    }
                    else if (k > 2 && quotes >= (Same(prev[2], "parametric") ? 3 : 1)) Options(mesh: true);
                    break;

                case "fractal":
                    if (!is3D) break;
                    if (k == 2) foreach (var t in MathPlane3DScene.FractalTypes) Add(t.ToString(), "3D fractal type");
                    if (k > 2) { if (TypeAt(prev, 2) is { } ft) Family(ft); Options(mesh: true); }
                    break;
                case "orbit":
                    if (!is3D) break;
                    if (k == 2) foreach (var t in MathPlane3DScene.OrbitTypes) Add(t.ToString(), "3D fractal type whose iteration the orbit follows");
                    if (k > 2 && Numbers(3) >= 3)
                    {
                        if (k == 6) Add("steps", $"steps N: at most N points, 1 to {MathPlane3DScene.MaxOrbitSteps}");
                        if (TypeAt(prev, 2) is { } ot) Family(ot);
                        Options();
                    }
                    break;
                case "geodesic":
                    if (is3D && k > 2 && Numbers(2) >= 2) { Family(FractalType.BlackHoleShadow); Options(); }
                    break;
                case "orbit3":
                    if (!is3D) break;
                    if (k == 2)
                    {
                        Add("spinbinary", "The relative orbit of a spinning binary for spin angles A B");
                        Add("mixmaster", "The universe point of the Mixmaster model for view point A B");
                        Add(MathPlaneUserSystem.Token, "user \"SYSTEM\" A B: one launch of a User System");
                    }
                    else if (k > 2 && Same(prev[2], MathPlaneUserSystem.Token))
                    {
                        if (Numbers(4) >= 2) { SystemKeys(3, MathPlaneUserUse.Path3D); Options(); }
                    }
                    else if (k > 2 && Numbers(3) >= 2)
                    {
                        Family(Same(prev[2], "spinbinary") ? FractalType.SpinningBinaryBasins : FractalType.MixmasterBasins);
                        Options();
                    }
                    break;

                case "trajectory":
                    if (is3D) break;
                    if (k == 2)
                        foreach (var f in Enum.GetValues<MathPlaneTrajectoryFamily>())
                            Add(MathPlaneTrajectory.Token(f), f == MathPlaneTrajectoryFamily.User
                                ? "user \"SYSTEM\" A B: one launch of a User System" : "Family: " + MathPlaneTrajectory.TypeOf(f));
                    if (k > 2 && MathPlaneTrajectory.TryFamily(prev[2], out var fam))
                    {
                        if (fam == MathPlaneTrajectoryFamily.User)
                        {
                            if (Numbers(4) >= 2) { SystemKeys(3, MathPlaneUserUse.Path2D); Options(); }
                            break;
                        }
                        if (Numbers(3) < 2) break;
                        if (k == 5) AddAll(MathPlaneTrajectory.Launches(fam), "Launch rule (a number is an angle in degrees)");
                        Keys(MathPlaneTrajectory.Keys(fam).Select(key => (key, "Setting of " + prev[2])));
                        Options();
                    }
                    break;
                case "flow":
                    if (!is3D && quotes >= 1) { SystemKeys(2, MathPlaneUserUse.Flow); Options(); }
                    break;
                case "cloud":
                    if (!is3D && quotes >= 1 && Numbers(3) >= 2) { SystemKeys(2, MathPlaneUserUse.Cloud); Options(); }
                    break;
            }
            return list;
        }

        private static void ExpectedInStep(IReadOnlyList<string> prev, bool is3D, string? scene, List<DslCompletionItem> list)
        {
            int k = prev.Count, i = 1;
            bool timed = i < k && MathPlaneScene.TryNum(prev[i], out _);
            if (timed) i++;
            if (i == k)
            {
                // A step needs its seconds first; a 'with' may take its step's.
                if (!timed && Same(prev[0], "step")) return;
                AddActions(ease: true);
                return;
            }
            if (Same(prev[i], "ease"))
            {
                if (++i == k)
                {
                    foreach (var e in EaseWords) list.Add(new(e.Text, DslCompletionKind.Type, e.Usage));
                    return;
                }
                if (++i == k) { AddActions(ease: false); return; }
            }
            string action = prev[i++].ToLowerInvariant();
            switch (action)
            {
                case "show" or "hide": Names(_ => true, i); break;
                case "move" when i == k: Names(o => is3D ? MathPlane3DScript.CanMove(o) : MathPlaneScript.CanMove(o), i); break;
                case "draw" when i == k: Names(o => is3D ? MathPlane3DScript.CanDraw(o) : MathPlaneScript.CanDraw(o), i); break;
                case "phase" when i == k && !is3D:
                    foreach (var w in new[] { "on", "contours", "off" }) list.Add(new(w, DslCompletionKind.Type, "The phase portrait"));
                    break;
            }

            void AddActions(bool ease)
            {
                foreach (var a in Actions(is3D)) list.Add(new(a.Text, DslCompletionKind.Keyword, a.Usage));
                if (ease) list.Add(new("ease", DslCompletionKind.Type, "ease none|in|out|inout, then the action"));
            }
            void Names(Func<MathPlaneObject, bool> fits, int from)
            {
                if (scene == null) return;
                foreach (var o in ObjectsIn(scene, is3D))
                    if (fits(o) && !prev.Skip(from).Contains(o.Name))
                        list.Add(new(o.Name, DslCompletionKind.Name, KindLabel(o)));
            }
        }

        private static string KindLabel(MathPlaneObject o)
            => MathPlane3DScene.IsOrbit(o) ? "orbit"
             : o.CurveKind == MathPlaneCurveKind.Fractal ? "fractal"
             : o.Kind.ToString().ToLowerInvariant();

        private static FractalType? TypeAt(IReadOnlyList<string> prev, int i)
            => i < prev.Count && FractalTypeNames.TryParse(prev[i], true, out var t) ? t : null;

        private static IEnumerable<KeyValuePair<string, string>> FamilyPairs(FamilyKeys families, FractalType type)
            => families(type).Where(kv => !kv.Key.StartsWith("Cam3D", StringComparison.OrdinalIgnoreCase)
                                       && !kv.Key.StartsWith("MathPlane", StringComparison.OrdinalIgnoreCase));

        /// <summary>The objects of a scene text, each statement read on its own, so one that does not
        /// parse yet (the one being typed) does not hide the others.</summary>
        public static IReadOnlyList<MathPlaneObject> ObjectsIn(string? text, bool is3D)
        {
            var list = new List<MathPlaneObject>();
            foreach (var (stmt, start) in MathPlaneScene.SplitStatements(text ?? ""))
            {
                var toks = MathPlaneScene.Tokenize(stmt, start);
                if (toks.Count < 2 || IsScript(toks[0].Text)) continue;
                if (is3D) { if (MathPlane3DScene.TryParse(stmt, out var s3, out _)) list.AddRange(s3.Objects); }
                else if (MathPlaneScene.TryParse(stmt, out var s2, out _)) list.AddRange(s2.Objects);
            }
            return list;
        }

        // ── Quoted parts ─────────────────────────────────────────────────────

        private enum QuoteKind { Text, Plot, System }

        /// <summary>What a quoted token after <paramref name="prev"/> holds, and the plot variables it may read.</summary>
        private static (QuoteKind Kind, string[] Vars) QuoteAfter(IReadOnlyList<string> prev, bool is3D)
        {
            string head = prev.Count > 0 ? prev[0].ToLowerInvariant() : "";
            string sub = prev.Count > 2 ? prev[2].ToLowerInvariant() : "";
            return head switch
            {
                "map" when !is3D => (QuoteKind.Plot, new[] { "z", "c" }),
                "cobweb" when !is3D => (QuoteKind.Plot, new[] { "x", "c" }),
                "region" when !is3D => (QuoteKind.Plot, new[] { "x", "y" }),
                "curve" when is3D => (QuoteKind.Plot, new[] { "t" }),
                "curve" => (QuoteKind.Plot, sub switch
                {
                    "parametric" => new[] { "t" }, "polar" => new[] { "theta" }, "implicit" => new[] { "x", "y" }, _ => new[] { "x" },
                }),
                "surface" when is3D => (QuoteKind.Plot, sub switch
                {
                    "parametric" => new[] { "u", "v" }, "implicit" => new[] { "x", "y", "z" }, _ => new[] { "x", "y" },
                }),
                "flow" or "cloud" when !is3D => (QuoteKind.System, Array.Empty<string>()),
                "trajectory" when !is3D => (QuoteKind.System, Array.Empty<string>()),
                "orbit3" when is3D => (QuoteKind.System, Array.Empty<string>()),
                _ => (QuoteKind.Text, Array.Empty<string>()),
            };
        }

        private static DslDialect DialectOf(QuoteKind kind) => kind == QuoteKind.System ? DslDialect.System : DslDialect.Complex2D;

        // A system's text with its escapes (\n \\ \q) blanked out at the same length, so
        // positions inside the quotes stay true.
        private static string Inner(string text, int start, int end, QuoteKind kind)
        {
            string s = text[start..end];
            return kind != QuoteKind.System ? s
                : s.Replace("\\\\", "  ").Replace("\\n", " \n").Replace("\\q", "  ");
        }

        // ── Tokens ───────────────────────────────────────────────────────────

        /// <summary>Classified tokens for the editor. Never throws; whitespace and the
        /// separators <c>;</c> between statements are not tokens.</summary>
        public static List<DslToken> Tokenize(string? text, bool is3D)
        {
            var tokens = new List<DslToken>();
            if (string.IsNullOrEmpty(text)) return tokens;
            bool first = true;
            foreach (var (stmt, start) in MathPlaneScene.SplitStatements(text))
            {
                var prev = new List<string>();
                foreach (var (word, col) in MathPlaneScene.Tokenize(stmt, start))
                {
                    if (IsQuoted(word)) AddQuoted(tokens, text, word, col, prev, is3D);
                    else if (word.IndexOf('=') is > 0 and var eq)
                    {
                        tokens.Add(new(DslTokenKind.Member, col, eq));
                        tokens.Add(new(DslTokenKind.Operator, col + eq, 1));
                        if (eq + 1 < word.Length)
                            tokens.Add(new(MathPlaneScene.TryNum(word[(eq + 1)..], out _) ? DslTokenKind.Number : DslTokenKind.Identifier,
                                           col + eq + 1, word.Length - eq - 1));
                    }
                    else tokens.Add(new(Classify(word, prev, first, is3D), col, word.Length));
                    prev.Add(word);
                }
                if (prev.Count > 0) first = false;
            }
            return tokens;
        }

        private static DslTokenKind Classify(string word, List<string> prev, bool first, bool is3D)
        {
            if (word[0] == '#') return TryColor(word, is3D, out _) ? DslTokenKind.Color : DslTokenKind.Error;
            if (prev.Count == 0 && first && word.Length > 1 && word[0] is 'v' or 'V' && word.Skip(1).All(char.IsAsciiDigit)) return DslTokenKind.Comment;
            // A name may read like a word (vector t 1 0): its place decides.
            bool names = prev.Count == 1 && !IsScript(prev[0]) && Statements(is3D).Any(s => Same(s.Text, prev[0]) && s.Usage.Contains(" NAME"));
            if (names) return DslTokenKind.Identifier;
            foreach (var e in Expected(prev, is3D, scene: null, families: null))
                if (Same(e.Text, word))
                    return e.Kind != DslCompletionKind.Keyword ? DslTokenKind.Type
                         : prev.Count == 0 ? DslTokenKind.Keyword : DslTokenKind.Function;
            if (prev.Count == 1 && Same(prev[0], "labels") && MathPlaneScene.TryLabels(word, out _)) return DslTokenKind.Type;
            return MathPlaneScene.TryNum(word, out _) ? DslTokenKind.Number : DslTokenKind.Identifier;
        }

        private static void AddQuoted(List<DslToken> tokens, string text, string word, int col, List<string> prev, bool is3D)
        {
            var (kind, vars) = QuoteAfter(prev, is3D);
            if (kind == QuoteKind.Text) { tokens.Add(new(DslTokenKind.String, col, word.Length)); return; }
            bool closed = word.Length > 1 && word[^1] == '"';
            int from = col + 1, to = col + word.Length - (closed ? 1 : 0);
            tokens.Add(new(DslTokenKind.String, col, 1));
            foreach (var t in DslTokenizer.Tokenize(Inner(text, from, to, kind), DialectOf(kind)))
            {
                var k = t.Kind;
                if (kind == QuoteKind.Plot && k is DslTokenKind.Variable or DslTokenKind.Identifier)
                {
                    string name = text.Substring(from + t.Start, t.Length);
                    k = vars.Contains(name) || PlotConstants.ContainsKey(name) ? DslTokenKind.Variable : DslTokenKind.Identifier;
                }
                tokens.Add(new(k, from + t.Start, t.Length));
            }
            if (closed) tokens.Add(new(DslTokenKind.String, to, 1));
        }

        private static readonly Dictionary<string, string> PlotConstants = new(StringComparer.Ordinal)
        { ["pi"] = "3.14159…", ["e"] = "2.71828…", ["i"] = "Imaginary unit." };

        /// <summary>Read <c>#RRGGBB</c> (3D also <c>#RRGGBBAA</c>) as opaque 0xFFRRGGBB.</summary>
        public static bool TryColor(string word, bool is3D, out uint rgb)
        {
            rgb = 0;
            if (word.Length != 7 && !(is3D && word.Length == 9) || word[0] != '#') return false;
            if (!uint.TryParse(word.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) return false;
            rgb = 0xFF000000u | (word.Length == 9 ? v >> 8 : v);
            return true;
        }

        // ── Completion ───────────────────────────────────────────────────────

        // The statement holding the caret: the tokens before the word there, the word (start,
        // text; empty when the caret stands free) and whether it is an open quote.
        private static (List<string> Prev, int Start, string Word) At(string text, int caret)
        {
            foreach (var (stmt, start) in MathPlaneScene.SplitStatements(text))
            {
                if (caret > start + stmt.Length) continue;
                var prev = new List<string>();
                foreach (var (word, col) in MathPlaneScene.Tokenize(stmt, start))
                {
                    if (col >= caret) break;
                    if (caret <= col + word.Length) return (prev, col, word);
                    prev.Add(word);
                }
                return (prev, caret, "");
            }
            return (new List<string>(), caret, "");
        }

        /// <summary>What can be typed at <paramref name="caret"/>, or null where nothing is known (a
        /// number, a new name, a caption).</summary>
        public static MathPlaneSceneCompletion? Complete(string? text, int caret, bool is3D, FamilyKeys? families = null)
        {
            text ??= "";
            if (caret < 0 || caret > text.Length) return null;
            var (prev, start, word) = At(text, caret);
            if (IsQuoted(word))
            {
                bool closed = word.Length > 1 && word[^1] == '"';
                if (caret == start || (closed && caret == start + word.Length)) return null;
                return CompleteQuoted(text, caret, start, start + word.Length - (closed ? 1 : 0), prev, is3D);
            }
            string prefix = text[start..caret];

            if (prefix.IndexOf('=') is > 0 and var eq)
            {
                string value = prefix[(eq + 1)..];
                var values = ValuesOf(prev, prefix[..eq], is3D, families).Where(v => v.Text.StartsWith(value, StringComparison.OrdinalIgnoreCase)).ToList();
                return values.Count == 0 ? null : new(start + eq + 1, value, true, values);
            }

            var items = Expected(prev, is3D, text, families)
                .Where(i => i.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            return items.Count == 0 ? null : new(start, prefix, false, items);
        }

        private static MathPlaneSceneCompletion? CompleteQuoted(string text, int caret, int start, int end, List<string> prev, bool is3D)
        {
            var (kind, vars) = QuoteAfter(prev, is3D);
            if (kind == QuoteKind.Text) return null;
            int from = start + 1;
            string inner = Inner(text, from, end, kind);
            var dialect = DialectOf(kind);
            if (DslCompletion.ContextAt(inner, caret - from, dialect) is not { } ctx) return null;
            var items = DslCompletion.Items(inner, caret - from, dialect).ToList();
            if (kind == QuoteKind.Plot)
            {
                // The plot language has the equation language's functions but its own inputs.
                items.RemoveAll(i => i.Kind is DslCompletionKind.Variable || (i.Kind == DslCompletionKind.Name && vars.Contains(i.Text)));
                items.AddRange(vars.Select(v => new DslCompletionItem(v, DslCompletionKind.Variable, "Input of this expression."))
                    .Concat(PlotConstants.Select(c => new DslCompletionItem(c.Key, DslCompletionKind.Variable, c.Value)))
                    .Where(i => i.Text.StartsWith(ctx.Prefix, StringComparison.OrdinalIgnoreCase)));
            }
            return items.Count == 0 ? null : new(from + ctx.Start, ctx.Prefix, ctx.IsMember, items);
        }

        private static IEnumerable<DslCompletionItem> ValuesOf(List<string> prev, string key, bool is3D, FamilyKeys? families)
        {
            string head = prev.Count > 0 ? prev[0].ToLowerInvariant() : "";
            IEnumerable<string> words = Array.Empty<string>();
            string doc = "";
            if (is3D && head is "fractal" or "orbit" && TypeAt(prev, 2) is { } type)
            {
                if (MathPlane3DScene.VariantOf(type) is { } v && Same(v.Key, key)) { words = v.Names; doc = "Default " + v.Default; }
                else if (families != null && FamilyPairs(families, type).FirstOrDefault(kv => Same(kv.Key, key)).Value is { } d && bool.TryParse(d, out _))
                { words = new[] { "True", "False" }; doc = "Default " + d; }
            }
            else if (!is3D && head == "cloud" && key == "density") { words = Enum.GetNames<DensityScale>().Select(w => w.ToLowerInvariant()); doc = "Brightness by hits"; }
            else if (!is3D && head == "cloud" && key == "tint") { words = Enum.GetNames<MathPlaneCloudTint>().Select(w => w.ToLowerInvariant()); doc = "What colours the points"; }
            return words.Select(w => new DslCompletionItem(w, DslCompletionKind.Type, doc));
        }

        // ── Help at a place ──────────────────────────────────────────────────

        private static string WordUsage(string word, bool is3D) => Statements(is3D).FirstOrDefault(s => Same(s.Text, word))?.Usage ?? word;

        /// <summary>The built-in call around the caret inside a quoted expression, as
        /// <see cref="DslCompletion.SignatureAt"/>.</summary>
        public static (DslSignature Signature, int ArgIndex)? SignatureAt(string? text, int caret, bool is3D)
        {
            text ??= "";
            caret = Math.Clamp(caret, 0, text.Length);
            var (prev, start, word) = At(text, caret);
            if (!IsQuoted(word)) return null;
            bool closed = word.Length > 1 && word[^1] == '"';
            int end = start + word.Length - (closed ? 1 : 0);
            if (caret > end) return null;
            var (kind, _) = QuoteAfter(prev, is3D);
            return kind == QuoteKind.Text ? null : DslCompletion.SignatureAt(Inner(text, start + 1, end, kind), caret - start - 1, DialectOf(kind));
        }

        /// <summary>One line about the word at <paramref name="offset"/> (hover), or null.</summary>
        public static string? DocAt(string? text, int offset, bool is3D, FamilyKeys? families = null)
        {
            text ??= "";
            if (offset < 0 || offset >= text.Length) return null;
            var (prev, start, word) = At(text, offset + 1);
            if (word.Length == 0) return null;
            if (IsQuoted(word))
            {
                var (kind, vars) = QuoteAfter(prev, is3D);
                if (kind == QuoteKind.Text) return null;
                foreach (var t in Tokenize(text, is3D))
                {
                    if (t.Start > offset) break;
                    if (offset >= t.End) continue;
                    if (t.Kind is not (DslTokenKind.Function or DslTokenKind.Variable)) return null;
                    string name = text.Substring(t.Start, t.Length);
                    return vars.Contains(name) ? name + " — input of this expression" : DslCompletion.DocFor(name, DialectOf(kind));
                }
                return null;
            }
            string find = word.IndexOf('=') is > 0 and var eq ? word[..(eq + 1)] : word;
            if (Expected(prev, is3D, text, families).FirstOrDefault(i => Same(i.Text, find)) is not { } hit) return null;
            return hit.Description.StartsWith(hit.Text.TrimEnd('='), StringComparison.OrdinalIgnoreCase) ? hit.Description : hit.Text.TrimEnd('=') + " — " + hit.Description;
        }

        // ── Errors and layout ────────────────────────────────────────────────

        /// <summary>The first error of <paramref name="text"/>, or null.</summary>
        public static MathPlaneSceneError? Check(string? text, bool is3D)
        {
            MathPlaneSceneError? err;
            if (is3D) MathPlane3DScene.TryParse(text, out _, out err); else MathPlaneScene.TryParse(text, out _, out err);
            return err;
        }

        /// <summary>The text an error is about: the token at its column; the whole statement when
        /// it is about a script step (its column is the word step / with). Null when it names no place.</summary>
        public static (int Start, int Length)? ErrorSpan(string? text, MathPlaneSceneError error)
        {
            text ??= "";
            if (error.Statement < 1 || text.Length == 0) return null;
            int at = Math.Clamp(error.Column - 1, 0, text.Length - 1);
            foreach (var (stmt, start) in MathPlaneScene.SplitStatements(text))
            {
                if (at > start + stmt.Length) continue;
                var toks = MathPlaneScene.Tokenize(stmt, start);
                for (int i = 0; i < toks.Count; i++)
                {
                    var (word, col) = toks[i];
                    if (at >= col + word.Length) continue;
                    if (i == 0 && IsScript(word)) return (col, toks[^1].Col + toks[^1].Text.Length - col);
                    return (col, word.Length);
                }
                break;
            }
            return (at, 1);
        }

        /// <summary>An error as the editor says it: line and column instead of the statement number.</summary>
        public static string Describe(string? text, MathPlaneSceneError error)
        {
            if (ErrorSpan(text, error) is not { } span) return error.Message;
            string before = text![..span.Start];
            int line = before.Count(c => c == '\n') + 1, col = span.Start - (before.LastIndexOf('\n') + 1) + 1;
            return $"Line {line}, column {col}: {error.Message}";
        }

        /// <summary>One statement per line (line breaks inside quotes stay). Reads as the same scene.</summary>
        public static string ToLines(string? text) => string.Join("\n", Parts(text));

        /// <summary>The stored form: statements separated by "; ", as the scene writes itself and
        /// as a command line takes it.</summary>
        public static string ToStored(string? text) => string.Join("; ", Parts(text));

        private static IEnumerable<string> Parts(string? text)
            => MathPlaneScene.SplitStatements((text ?? "").Replace("\r\n", "\n")).Select(s => s.Text.Trim()).Where(s => s.Length > 0);

        /// <summary>The script's statements in order (<c>With</c>: runs alongside), with their places.</summary>
        public static IReadOnlyList<(int Start, int Length, bool With)> StepsIn(string? text)
        {
            var list = new List<(int, int, bool)>();
            foreach (var (stmt, start) in MathPlaneScene.SplitStatements(text ?? ""))
            {
                var toks = MathPlaneScene.Tokenize(stmt, start);
                if (toks.Count > 0 && IsScript(toks[0].Text))
                    list.Add((toks[0].Col, toks[^1].Col + toks[^1].Text.Length - toks[0].Col, Same(toks[0].Text, "with")));
            }
            return list;
        }
    }
}
