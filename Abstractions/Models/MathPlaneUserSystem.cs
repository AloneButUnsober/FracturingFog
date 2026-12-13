// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/MathPlaneUserSystem.cs
//
// #2166 (Physics DSL P7, epic #2159) — a User System inside a Math Plane statement. Three
// statements carry one:
//
//   trajectory NAME user "SYSTEM" A B [KEY=VALUE ...] [options]   Math Plane 2D: one launch's path
//   orbit3     NAME user "SYSTEM" A B [KEY=VALUE ...] [options]   Math Plane 3D: the same, in 3D
//   flow       NAME "SYSTEM" [KEY=VALUE ...] [options]            Math Plane 2D: streamlines
//
// "SYSTEM" is the whole system text (the User System family's language, Equations/RealSystem.cs),
// so a scene stays self-contained and `--param MathPlaneScene=...` reproduces it. Inside the
// quotes \n is a line break, \\ a backslash and \q a double quote; real line breaks may also be
// typed between the quotes. The scene writes the escaped one-line form.
// A B is the launch point, read as the User System's own view reads it (its `launch` pair), so a
// path is the launch the basin render traced there and ends in that pixel's fate.
//
// Keys (values are numbers unless said otherwise; each key once):
//   PARAM=V      one of the system's first 8 params (the ones with slots); others keep their value
//   tmax= tol= maxstep= h0= budget=     the User System's time limit, tolerance, step cap, first
//                step and step budget (UserSysMaxTime ... UserSysStepBudget); a map takes only
//                tmax (its iteration count)
//   plot=U,V     (trajectory) the drawn plane: two state variables or t. Default: the launch pair
//   plot=U,V,W   (orbit3) the drawn axes. Default: the launch pair, then the next state variable,
//                or t for a system of two state variables
//   t=T          (flow) the time the field is drawn at, for an equation that reads t. Default 0
//   density=N    (flow) streamline spacing: about N lines across the view's short side (4-60, 20)
// A key named like a param (tmax ...) always means the setting. Unset params and settings take
// the declared value / the User System's defaults.
//
// Stored on the object's Sources: trajectory [user, TEXT, KEY=VALUE ...]; orbit3
// [UserSystemBasins, TEXT, KEY=VALUE ...]; flow [TEXT, KEY=VALUE ...]. TEXT is unescaped.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace FracturingFog.Models
{
    /// <summary>#2166 — which statement a system body belongs to (decides its keys).</summary>
    public enum MathPlaneUserUse { Path2D, Path3D, Flow }

    /// <summary>#2166 — a User System inside a Math Plane statement (see file header).</summary>
    public static class MathPlaneUserSystem
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>The trajectory / orbit3 family token.</summary>
        public const string Token = "user";
        public const int DefaultDensity = 20, MinDensity = 4, MaxDensity = 60;

        private static readonly string[] Settings = { "tmax", "tol", "maxstep", "h0", "budget" };

        // ── Quoting ──────────────────────────────────────────────────────────

        /// <summary>The system text as a quoted scene token: one line, \n \\ \q escapes.</summary>
        public static string Quote(string text)
        {
            var sb = new StringBuilder("\"");
            foreach (char ch in (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n'))
                sb.Append(ch switch { '\\' => "\\\\", '"' => "\\q", '\n' => "\\n", _ => ch.ToString() });
            return sb.Append('"').ToString();
        }

        /// <summary>The text of a quoted token (escapes undone), or false with the reason.</summary>
        public static bool TryUnquote(string token, out string text, out string msg)
        {
            text = ""; msg = "";
            if (token.Length < 2 || token[0] != '"' || token[^1] != '"') { msg = "unterminated quote"; return false; }
            var sb = new StringBuilder();
            for (int i = 1; i < token.Length - 1; i++)
            {
                char ch = token[i];
                if (ch != '\\') { sb.Append(ch); continue; }
                char nx = i + 1 < token.Length - 1 ? token[i + 1] : '\0';
                switch (nx)
                {
                    case 'n': sb.Append('\n'); break;
                    case '\\': sb.Append('\\'); break;
                    case 'q': sb.Append('"'); break;
                    default: msg = "in a system's quotes \\n is a line break, \\\\ a backslash and \\q a quote"; return false;
                }
                i++;
            }
            text = sb.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
            return true;
        }

        // ── Parsed systems (cached: a script re-reads the same text every frame) ──

        private static readonly Dictionary<string, (RealSystem? Sys, string? Err)> Cache = new(StringComparer.Ordinal);

        /// <summary>The parsed system, or null with the parser's message.</summary>
        public static RealSystem? Parse(string text, out string? error)
        {
            lock (Cache)
            {
                if (!Cache.TryGetValue(text, out var hit))
                {
                    hit = RealSystem.TryParse(text, out var sys, out var err) ? (sys, null) : (null, err ?? "the system does not parse");
                    if (Cache.Count >= 64) Cache.Clear();
                    Cache[text] = hit;
                }
                error = hit.Err;
                return hit.Sys;
            }
        }

        // ── Statement body ───────────────────────────────────────────────────

        /// <summary>Read <c>"SYSTEM"</c> at <paramref name="i"/>, then (paths) the launch point A B,
        /// then the KEY=VALUE pairs. <paramref name="sources"/> receives TEXT then the keys (the
        /// caller puts the family first); <paramref name="i"/> ends at the first unread token.</summary>
        internal static bool TryParseBody(List<(string Text, int Col)> toks, ref int i, MathPlaneUserUse use,
                                          out double[] coords, List<string> sources, out int badTok, out string msg)
        {
            coords = Array.Empty<double>(); badTok = i; msg = "";
            string what = use == MathPlaneUserUse.Flow ? "a flow" : "a user-system path";
            if (i >= toks.Count || !toks[i].Text.StartsWith('"'))
            {
                badTok = Math.Min(i, toks.Count - 1);
                msg = $"{what} needs the system text in quotes, e.g. \"state x y\\nx' = y\\ny' = -x\\nlaunch x y\"";
                return false;
            }
            if (!TryUnquote(toks[i].Text, out string text, out msg)) { badTok = i; return false; }
            var sys = Parse(text, out string? err);
            if (sys == null) { badTok = i; msg = "the system: " + err; return false; }
            if (use == MathPlaneUserUse.Flow)
            {
                if (sys.IsMap) { badTok = i; msg = "a map has no flow field: draw its iterations with 'trajectory NAME user'"; return false; }
                if (sys.State.Count != 2)
                { badTok = i; msg = $"a flow draws a system of two state variables (this one has {sys.State.Count})"; return false; }
            }
            sources.Add(text);
            i++;
            if (use != MathPlaneUserUse.Flow)
            {
                if (i + 1 >= toks.Count || !MathPlaneScene.TryNum(toks[i].Text, out double a) || !MathPlaneScene.TryNum(toks[i + 1].Text, out double b))
                {
                    badTok = Math.Min(i, toks.Count - 1);
                    msg = $"a user-system path needs its launch point: two numbers ({sys.State[sys.LaunchA]} {sys.State[sys.LaunchB]}) after the system";
                    return false;
                }
                coords = new[] { a, b };
                i += 2;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (i < toks.Count && toks[i].Text.Contains('=') && !toks[i].Text.StartsWith('"'))
            {
                string t = toks[i].Text;
                int eq = t.IndexOf('=');
                string key = t[..eq], val = t[(eq + 1)..];
                badTok = i;
                if (!seen.Add(key)) { msg = $"'{key}' is given twice"; return false; }
                if (!TryKey(sys, use, key, val, out string canon, out msg)) return false;
                sources.Add(key + "=" + canon);
                i++;
            }
            return true;
        }

        /// <summary>Check one KEY=VALUE; <paramref name="canon"/> is the value as the scene writes it.</summary>
        private static bool TryKey(RealSystem sys, MathPlaneUserUse use, string key, string val, out string canon, out string msg)
        {
            canon = val; msg = "";
            if (key == "plot" && use != MathPlaneUserUse.Flow)
            {
                int want = use == MathPlaneUserUse.Path3D ? 3 : 2;
                var names = val.Split(',');
                if (names.Length != want || names.Any(n => n.Length == 0))
                { msg = $"'plot' takes {want} names separated by commas (state variables or t), e.g. plot={string.Join(",", DefaultPlotNames(sys, want))}"; return false; }
                foreach (var n in names)
                    if (n != "t" && !sys.State.Contains(n))
                    { msg = $"'plot' names '{n}', which is not a state variable or t (the state is {string.Join(" ", sys.State)})"; return false; }
                if (names.Distinct(StringComparer.Ordinal).Count() != names.Length) { msg = "'plot' names a variable twice"; return false; }
                return true;
            }
            // #2167 — a system with three launch variables: its third one's value (default 0), as the 2D
            // view's "third launch value".
            if (use != MathPlaneUserUse.Flow && sys.LaunchC >= 0 && key == sys.State[sys.LaunchC])
            {
                if (!MathPlaneScene.TryNum(val, out double lc)) { msg = $"'{key}' (the third launch variable) needs a number"; return false; }
                canon = MathPlaneScene.Num(lc);
                return true;
            }
            bool isSetting = use != MathPlaneUserUse.Flow && Settings.Contains(key);
            bool isFlowKey = use == MathPlaneUserUse.Flow && key is "t" or "density";
            int param = -1;
            for (int k = 0; k < sys.Params.Count; k++) if (sys.Params[k].Name == key) { param = k; break; }
            if (!isSetting && !isFlowKey && param < 0)
            {
                string keys = use == MathPlaneUserUse.Flow ? "t, density" : "tmax, tol, maxstep, h0, budget, plot"
                              + (sys.LaunchC >= 0 ? ", " + sys.State[sys.LaunchC] + " (the third launch variable)" : "");
                string ps = sys.Params.Count > 0 ? "a param (" + string.Join(", ", sys.Params.Take(RealSystem.ParamSlots).Select(q => q.Name)) + ") or " : "";
                msg = $"unknown key '{key}' (expected {ps}{keys})";
                return false;
            }
            if (!MathPlaneScene.TryNum(val, out double v)) { msg = $"'{key}' needs a number"; return false; }
            canon = MathPlaneScene.Num(v);
            if (isSetting)
            {
                if (sys.IsMap && key != "tmax") { msg = $"a map is iterated, not integrated, so '{key}' does not apply (tmax is its iteration count)"; return false; }
                if (!(v > 0)) { msg = $"'{key}' must be above 0"; return false; }
                if (key == "budget" && (v != Math.Floor(v) || v > int.MaxValue)) { msg = "'budget' is a whole number of steps"; return false; }
                return true;
            }
            if (isFlowKey)
            {
                if (key == "density" && (v != Math.Floor(v) || v < MinDensity || v > MaxDensity))
                { msg = $"'density' is a whole number from {MinDensity} to {MaxDensity}"; return false; }
                return true;
            }
            if (param >= RealSystem.ParamSlots)
            { msg = $"'{key}' is param {param + 1}; only the first {RealSystem.ParamSlots} params can be set (the rest keep their declared values)"; return false; }
            return true;
        }

        // ── Reading an object ────────────────────────────────────────────────

        /// <summary>The system text of a user path / flow object (Sources[<paramref name="at"/>]).</summary>
        public static string TextOf(MathPlaneObject o, int at) => o.Expressions.Count > at ? o.Expressions[at] : "";

        /// <summary>The KEY=VALUE pairs after the text.</summary>
        public static IEnumerable<(string Key, string Value)> KeysOf(MathPlaneObject o, int textAt)
        {
            for (int k = textAt + 1; k < o.Expressions.Count; k++)
            {
                string s = o.Expressions[k];
                int eq = s.IndexOf('=');
                if (eq > 0) yield return (s[..eq], s[(eq + 1)..]);
            }
        }

        private static double Number(string v) => double.TryParse(v, NumberStyles.Float, Inv, out double d) ? d : double.NaN;

        /// <summary>Set up <paramref name="p"/> for the User System scene: the text, the param slots
        /// (unset ones NaN, which the scene reads as the declared value) and the settings.</summary>
        public static void Apply(MathPlaneObject o, int textAt, FractalParameters p)
        {
            string text = TextOf(o, textAt);
            p.UserSysText = text;
            for (int k = 0; k < RealSystem.ParamSlots; k++) p.SetUserSysSlot(k, double.NaN);
            p.UserSysLaunchC = 0.0;   // #2167 — unless the third launch variable's key sets it
            var sys = Parse(text, out _);
            foreach (var (key, val) in KeysOf(o, textAt))
            {
                double v = Number(val);
                switch (key)
                {
                    case "tmax": p.UserSysMaxTime = v; continue;
                    case "tol": p.UserSysTolerance = v; continue;
                    case "maxstep": p.UserSysMaxStep = v; continue;
                    case "h0": p.UserSysInitialStep = v; continue;
                    case "budget": p.UserSysStepBudget = (int)Math.Clamp(v, 1, int.MaxValue); continue;
                    case "plot": case "t": case "density": continue;
                }
                if (sys == null) continue;
                if (sys.LaunchC >= 0 && key == sys.State[sys.LaunchC]) { p.UserSysLaunchC = v; continue; }   // #2167
                for (int k = 0; k < sys.Params.Count && k < RealSystem.ParamSlots; k++)
                    if (sys.Params[k].Name == key) { p.SetUserSysSlot(k, v); break; }
            }
        }

        /// <summary>The drawn axes as variable indices (state index, or -1 for t).</summary>
        public static int[] PlotIndices(MathPlaneObject o, int textAt, int dims)
        {
            var sys = Parse(TextOf(o, textAt), out _);
            if (sys == null) return Enumerable.Range(0, dims).Select(k => k < 2 ? k : -1).ToArray();
            foreach (var (key, val) in KeysOf(o, textAt))
                if (key == "plot")
                {
                    var names = val.Split(',');
                    if (names.Length == dims)
                        return names.Select(n => n == "t" ? -1 : Math.Max(0, IndexOf(sys.State, n))).ToArray();
                }
            return DefaultPlot(sys, dims);
        }

        private static int IndexOf(IReadOnlyList<string> list, string s)
        {
            for (int k = 0; k < list.Count; k++) if (list[k] == s) return k;
            return -1;
        }

        /// <summary>The default axes: the launch pair, then (3D) the third launch variable (#2167), else the
        /// next state variable, else t.</summary>
        public static int[] DefaultPlot(RealSystem sys, int dims)
        {
            if (dims == 2) return new[] { sys.LaunchA, sys.LaunchB };
            if (sys.LaunchC >= 0) return new[] { sys.LaunchA, sys.LaunchB, sys.LaunchC };
            int third = -1;
            for (int k = 0; k < sys.State.Count; k++) if (k != sys.LaunchA && k != sys.LaunchB) { third = k; break; }
            return new[] { sys.LaunchA, sys.LaunchB, third };
        }

        private static IEnumerable<string> DefaultPlotNames(RealSystem sys, int dims)
            => DefaultPlot(sys, dims).Select(k => k < 0 ? "t" : sys.State[k]);

        /// <summary>The axis names of <paramref name="o"/> (state names, or t).</summary>
        public static string[] PlotNames(MathPlaneObject o, int textAt, int dims)
        {
            var sys = Parse(TextOf(o, textAt), out _);
            return PlotIndices(o, textAt, dims).Select(k => k < 0 || sys == null || k >= sys.State.Count ? "t" : sys.State[k]).ToArray();
        }

        /// <summary>The flow's field time (key t, default 0).</summary>
        public static double FlowTime(MathPlaneObject o)
        {
            foreach (var (k, v) in KeysOf(o, 0)) if (k == "t") return Number(v);
            return 0.0;
        }

        /// <summary>The flow's density (key density, default <see cref="DefaultDensity"/>).</summary>
        public static int FlowDensity(MathPlaneObject o)
        {
            foreach (var (k, v) in KeysOf(o, 0)) if (k == "density") return (int)Math.Clamp(Number(v), MinDensity, MaxDensity);
            return DefaultDensity;
        }

        /// <summary>Text after the family: the quoted system, the launch point (paths) and the keys.</summary>
        public static string BodyText(MathPlaneObject o, int textAt, bool withCoords)
        {
            var parts = new List<string> { Quote(TextOf(o, textAt)) };
            if (withCoords) foreach (var v in o.Coords.Take(2)) parts.Add(MathPlaneScene.Num(v));
            for (int k = textAt + 1; k < o.Expressions.Count; k++) parts.Add(o.Expressions[k]);
            return string.Join(" ", parts);
        }

        /// <summary>A short read-out of the system: its first comment line, else its state.</summary>
        public static string Summary(string text)
        {
            foreach (var raw in text.Split('\n'))
            {
                string l = raw.Trim();
                if (l.StartsWith("//", StringComparison.Ordinal)) { l = l[2..].Trim(); if (l.Length > 0) return l.Length > 48 ? l[..47] + "…" : l; }
                else if (l.Length > 0) break;
            }
            var sys = Parse(text, out _);
            return sys == null ? "user system" : "user system (" + string.Join(" ", sys.State) + ")";
        }

        // ── Send ─────────────────────────────────────────────────────────────

        /// <summary>#2166 — the keys that make a path trace exactly as the User System view of
        /// <paramref name="p"/> traces: every slotted param and every setting the system uses. Null
        /// when the system does not parse.</summary>
        public static List<string>? KeysFrom(FractalParameters p)
        {
            var sys = Parse(p.UserSysText ?? "", out _);
            if (sys == null) return null;
            string N(double v) => MathPlaneScene.Num(v);
            var keys = new List<string>();
            for (int k = 0; k < sys.Params.Count && k < RealSystem.ParamSlots; k++)
            {
                if (Settings.Contains(sys.Params[k].Name)) continue;   // the key would mean the setting
                double v = p.GetUserSysSlot(k);
                keys.Add(sys.Params[k].Name + "=" + N(double.IsFinite(v) ? v : sys.Params[k].Value));
            }
            // #2167 — the third launch variable's value (the 2D view's slice).
            if (sys.LaunchC >= 0) keys.Add(sys.State[sys.LaunchC] + "=" + N(double.IsFinite(p.UserSysLaunchC) ? p.UserSysLaunchC : 0.0));
            if (double.IsFinite(p.UserSysMaxTime)) keys.Add("tmax=" + N(p.UserSysMaxTime));
            if (!sys.IsMap)
            {
                if (double.IsFinite(p.UserSysTolerance)) keys.Add("tol=" + N(p.UserSysTolerance));
                if (double.IsFinite(p.UserSysMaxStep)) keys.Add("maxstep=" + N(p.UserSysMaxStep));
                if (double.IsFinite(p.UserSysInitialStep)) keys.Add("h0=" + N(p.UserSysInitialStep));
                keys.Add("budget=" + p.UserSysStepBudget.ToString(Inv));
            }
            return keys;
        }
    }
}
