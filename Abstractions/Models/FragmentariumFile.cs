// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/FragmentariumFile.cs
//
// #2230 — read a Fragmentarium script (.frag) as data: its controls ("uniform float Scale;
// slider[-5,2,4]"), their groups, the #info lines and the saved presets. Nothing in the file is
// run, and nothing it names is opened: #include, #define and the GLSL code are only listed.
// FragmentariumImport puts the result onto a User Bulb; FragmentariumTranslator (#2231) turns the
// script's distance function into a User Bulb's.
//
// Fragmentarium is by Mikael Hvidtfeldt Christensen (Syntopia), LGPL 2.1 / GPL 3; the maintained
// fork FragM is by Richard Paquette (3Dickulus), GPL 3. Credited in
// Docs/Resources-Bibliography.md (#fragmentarium-frag-format). Only the format is used, no
// Fragmentarium code. What was checked in its source (Preprocessor.cpp, VariableEditor.cpp,
// VariableWidget.cpp, MiniParser.cpp):
//   - a control is one line: the uniform declaration, then slider[min,default,max],
//     checkbox[true|false], color[r,g,b] or, for a vec4, color[wmin,wdefault,wmax,r,g,b];
//     vector ranges are written slider[(..),(..),(..)]; Locked / NotLocked / NotLockable may follow;
//   - #group NAME puts the uniforms after it in a tab of that name;
//   - #preset NAME ... #endpreset holds "Key = value" lines, vectors comma-separated, a vec4
//     colour as r,g,b,w (the other way round from its declaration), a trailing lock word allowed.
// This reader is more forgiving than the original about spaces and trailing // comments.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using FracturingFog.Abstractions;

namespace FracturingFog.Models
{
    public enum FragUniformKind { Float, Int, Bool, Vec2, Vec3, Vec4, Color3, Color4 }

    /// <summary>One control of a script. The arrays have one entry per component; a colour's
    /// range is 0..1, and a Color4 holds r, g, b, w.</summary>
    public sealed record FragUniform(string Name, FragUniformKind Kind, string Group,
                                     double[] Min, double[] Default, double[] Max);

    /// <summary>One #preset block: the values as written, by control name.</summary>
    public sealed record FragPreset(string Name, IReadOnlyDictionary<string, string> Values);

    public sealed class FragmentariumFile
    {
        /// <summary>A script is text of some tens of kilobytes; more than this is not one.</summary>
        public const int MaxBytes = 4 * 1024 * 1024;
        public const int MaxUniforms = 1000;
        public const int MaxPresets = 1000;

        /// <summary>The whole text. FragmentariumTranslator (#2231) reads the distance function in it.</summary>
        public string Code { get; private set; } = "";
        /// <summary>The file it was read from, without its folder; empty for text.</summary>
        public string FileName { get; private set; } = "";
        public List<FragUniform> Uniforms { get; } = new();
        public List<FragPreset> Presets { get; } = new();
        public List<string> Includes { get; } = new();
        public List<string> Defines { get; } = new();
        public List<string> Info { get; } = new();
        /// <summary>Lines that look like a control or a preset value and could not be read.</summary>
        public List<string> Warnings { get; } = new();

        public FragUniform? Uniform(string name) => Uniforms.Find(u => u.Name == name);

        /// <summary>True when the script includes a file of this name (any folder).</summary>
        public bool HasInclude(string fileName)
            => Includes.Exists(i => string.Equals(i[(i.LastIndexOfAny(new[] { '/', '\\' }) + 1)..], fileName, StringComparison.OrdinalIgnoreCase));

        /// <summary>The preset Fragmentarium shows first (its name starts with "Default"), else the
        /// first one, else null.</summary>
        public FragPreset? DefaultPreset
            => Presets.Find(p => p.Name.StartsWith("Default", StringComparison.OrdinalIgnoreCase)) ?? (Presets.Count > 0 ? Presets[0] : null);

        public FragPreset? Preset(string name)
            => Presets.Find(p => p.Name == name) ?? Presets.Find(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

        public static bool TryReadFile(string path, out FragmentariumFile? file, out string? error)
        {
            file = null;
            string text;
            try
            {
                long size = new FileInfo(path).Length;
                if (size > MaxBytes)
                    { error = $"the file is {size / 1024.0 / 1024.0:0.#} MB; a Fragmentarium script is text of at most {MaxBytes / 1024 / 1024} MB."; return false; }
                text = ImportedJson.ReadTextFile(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                { error = $"can't read it: {ex.Message}"; return false; }
            if (!TryParse(text, out file, out error)) return false;
            file!.FileName = Path.GetFileName(path);
            return true;
        }

        public static bool TryParse(string? text, out FragmentariumFile? file, out string? error)
        {
            file = null;
            text ??= "";
            if (text.Length > MaxBytes) { error = "the text is too long for a Fragmentarium script."; return false; }
            var f = new FragmentariumFile { Code = text };
            string group = "Default";
            string? presetName = null;
            Dictionary<string, string>? preset = null;
            bool inComment = false;

            foreach (string raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string trimmed = raw.Trim();
                if (preset != null)
                {
                    if (Directive(trimmed, "#endpreset", out _)) { f.AddPreset(presetName!, preset); preset = null; continue; }
                    if (trimmed.Length == 0 || trimmed[0] == '#' || trimmed.StartsWith("//", StringComparison.Ordinal)) continue;
                    string pair = StripLineComment(trimmed);
                    int eq = pair.IndexOf('=');
                    string key = eq > 0 ? pair[..eq].Trim() : "";
                    if (key.Length == 0) { f.Warn($"preset {presetName}: '{Short(trimmed)}' is not Key = value."); continue; }
                    preset[key] = StripLock(pair[(eq + 1)..].Trim());
                    continue;
                }

                string line = StripComments(raw, ref inComment).Trim();
                if (line.Length == 0) continue;
                if (line[0] == '#')
                {
                    if (Directive(line, "#preset", out string name)) { presetName = name.Length == 0 ? "(unnamed)" : name; preset = new(StringComparer.Ordinal); }
                    else if (Directive(line, "#group", out string g)) group = g.Length == 0 ? "Default" : g;
                    // The text after #info may hold // (an address), so it is taken from the raw line.
                    else if (Directive(line, "#info", out _)) { if (trimmed.Length > 5 && f.Info.Count < 200) f.Info.Add(trimmed[5..].Trim()); }
                    else if (Directive(line, "#define", out string def)) f.Defines.Add(def);
                    else if (line.StartsWith("#include", StringComparison.OrdinalIgnoreCase))
                    {
                        int a = line.IndexOf('"'), b = a < 0 ? -1 : line.IndexOf('"', a + 1);
                        if (b > a + 1) f.Includes.Add(line[(a + 1)..b]);
                    }
                    continue;
                }
                if (line.StartsWith("uniform", StringComparison.Ordinal) && line.Length > 7 && char.IsWhiteSpace(line[7]))
                    f.ParseUniform(line, group);
            }
            if (preset != null)
            {
                f.Warn($"preset {presetName} has no #endpreset; it was read to the end of the file.");
                f.AddPreset(presetName!, preset);
            }

            if (f.Uniforms.Count == 0 && f.Presets.Count == 0)
                { error = "no Fragmentarium controls (uniform ... slider[...]) or presets (#preset) in it."; return false; }
            error = null;
            file = f;
            return true;
        }

        private void AddPreset(string name, Dictionary<string, string> values)
        {
            if (Presets.Count >= MaxPresets) { Warn($"more than {MaxPresets} presets; the rest are left out."); return; }
            // Two presets of one name: number the later one, so both can be picked.
            string unique = name;
            for (int i = 2; Presets.Exists(p => p.Name == unique); i++) unique = $"{name} ({i})";
            Presets.Add(new FragPreset(unique, values));
        }

        private void Warn(string message)
        {
            if (Warnings.Count < 200 && !Warnings.Contains(message)) Warnings.Add(message);
        }

        private void ParseUniform(string line, string group)
        {
            int semi = line.IndexOf(';');
            if (semi < 0) { Warn($"'{Short(line)}' has no semicolon."); return; }
            string[] decl = line[7..semi].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            // An array or a comma list is plain GLSL, not a control.
            if (decl.Length != 2 || !IsIdentifier(decl[1])) { Warn($"'{Short(line)}' is not one uniform with one name."); return; }
            string type = decl[0], name = decl[1];
            string widget = StripLock(line[(semi + 1)..].Trim());
            if (widget.Length == 0) { Warn($"{name}: a uniform without a control (Fragmentarium or the script sets it)."); return; }
            int open = widget.IndexOf('['), close = widget.LastIndexOf(']');
            string kind = open > 0 ? widget[..open].Trim() : "";
            string body = open > 0 && close > open ? widget[(open + 1)..close] : "";

            FragUniform? u = (type, kind) switch
            {
                ("float" or "double", "slider") => Slider(FragUniformKind.Float, 1),
                ("int", "slider") => Slider(FragUniformKind.Int, 1),
                ("vec2" or "dvec2", "slider") => Slider(FragUniformKind.Vec2, 2),
                ("vec3" or "dvec3", "slider") => Slider(FragUniformKind.Vec3, 3),
                ("vec4" or "dvec4", "slider") => Slider(FragUniformKind.Vec4, 4),
                ("vec3", "color") when Numbers(body, 3) is { } c => new(name, FragUniformKind.Color3, group, new double[3], c, new[] { 1.0, 1, 1 }),
                ("vec4", "color") when Numbers(body, 6) is { } c => new(name, FragUniformKind.Color4, group,
                    new[] { 0, 0, 0, c[0] }, new[] { c[3], c[4], c[5], c[1] }, new[] { 1, 1, 1, c[2] }),
                ("bool", "checkbox") when TryBool(body, out double b) => new(name, FragUniformKind.Bool, group, new double[1], new[] { b }, new[] { 1.0 }),
                _ => null,
            };
            if (u == null) { Warn($"{name}: '{Short(widget)}' is not a control of a {type} that can be imported."); return; }
            if (Uniforms.Count >= MaxUniforms) { Warn($"more than {MaxUniforms} controls; the rest are left out."); return; }
            int at = Uniforms.FindIndex(o => o.Name == name);
            if (at >= 0) { Warn($"{name} is declared twice; the later one counts."); Uniforms[at] = u; }
            else Uniforms.Add(u);

            FragUniform? Slider(FragUniformKind k, int n)
                => Numbers(body.Replace('(', ' ').Replace(')', ' '), 3 * n) is { } v
                    ? new(name, k, group, v[..n], v[n..(2 * n)], v[(2 * n)..]) : null;
        }

        /// <summary>The value a preset (or the control's default) gives a control, one entry per
        /// component; null when the text does not fit the control.</summary>
        public static double[]? ParseValue(FragUniformKind kind, string text)
        {
            if (kind == FragUniformKind.Bool) return TryBool(text, out double b) ? new[] { b } : null;
            int n = kind switch
            {
                FragUniformKind.Vec2 => 2,
                FragUniformKind.Vec3 or FragUniformKind.Color3 => 3,
                FragUniformKind.Vec4 or FragUniformKind.Color4 => 4,
                _ => 1,
            };
            var v = Numbers(text, n);
            if (v != null && kind == FragUniformKind.Int) v[0] = Math.Truncate(v[0]);
            return v;
        }

        private static double[]? Numbers(string text, int count)
        {
            string[] parts = text.Split(',');
            if (parts.Length != count) return null;
            var v = new double[count];
            for (int i = 0; i < count; i++)
                if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || !double.IsFinite(v[i]))
                    return null;
            return v;
        }

        private static bool TryBool(string text, out double value)
        {
            bool ok = bool.TryParse(text.Trim(), out bool b);
            value = b ? 1 : 0;
            return ok;
        }

        private static readonly string[] LockWords = { "NotLockable", "NotLocked", "Locked", "Linear", "Logarithmic" };

        private static string StripLock(string s)
        {
            for (bool again = true; again;)
            {
                again = false;
                foreach (string w in LockWords)
                    if (s.EndsWith(w, StringComparison.Ordinal) && s.Length > w.Length && !char.IsLetterOrDigit(s[^(w.Length + 1)]))
                        { s = s[..^w.Length].TrimEnd(); again = true; }
            }
            return s;
        }

        /// <summary>"#word rest": the word ends at a space or the end of the line.</summary>
        private static bool Directive(string line, string word, out string rest)
        {
            rest = "";
            if (!line.StartsWith(word, StringComparison.OrdinalIgnoreCase)) return false;
            if (line.Length > word.Length && !char.IsWhiteSpace(line[word.Length])) return false;
            rest = line[word.Length..].Trim();
            return true;
        }

        private static string StripLineComment(string s)
        {
            int i = s.IndexOf("//", StringComparison.Ordinal);
            return i < 0 ? s : s[..i].TrimEnd();
        }

        private static string StripComments(string s, ref bool inComment)
        {
            if (!inComment && s.IndexOf('/') < 0) return s;
            var sb = new System.Text.StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                bool two = i + 1 < s.Length;
                if (inComment) { if (two && s[i] == '*' && s[i + 1] == '/') { inComment = false; i++; } continue; }
                if (two && s[i] == '/' && s[i + 1] == '/') break;
                if (two && s[i] == '/' && s[i + 1] == '*') { inComment = true; i++; continue; }
                sb.Append(s[i]);
            }
            return sb.ToString();
        }

        private static bool IsIdentifier(string s)
        {
            if (s.Length == 0 || s.Length > 128 || !(char.IsAsciiLetter(s[0]) || s[0] == '_')) return false;
            foreach (char ch in s) if (!char.IsAsciiLetterOrDigit(ch) && ch != '_') return false;
            return true;
        }

        private static string Short(string s) => s.Length <= 80 ? s : s[..77] + "...";
    }
}
