// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/UserBulbText.cs
//
// #2318 — a User Bulb's named parameters and chain as one line of text, for a region and for
// --param. JSON would need double quotes, which cmd and Windows PowerShell 5.1 do not pass
// through (#1576), and nobody would type it.
//   parameters   Scale=1; Fold=0.56[0..2]; -Old      value, optional slider range, removal
//   chain        s0: boxfold(z, 1) |> s1: s0*2 + c   output name (optional), then the step

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FracturingFog.Models
{
    public static class UserBulbText
    {
        private const string StepSeparator = "|>";   // not an operator of the bulb language

        /// <summary>The parameters as text, with <c>-Name</c> for one that only <paramref name="from"/>
        /// (the saved bulb applied first) has. Null when both are empty.</summary>
        public static string? FormatParams(IReadOnlyList<UserBulbParam>? live, IReadOnlyList<UserBulbParam>? from)
        {
            var parts = new List<string>();
            static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);
            foreach (var p in live ?? Array.Empty<UserBulbParam>())
                if (!string.IsNullOrWhiteSpace(p.Name))
                    parts.Add($"{p.Name.Trim()}={N(p.Value)}[{N(p.Min)}..{N(p.Max)}]");
            foreach (var p in from ?? Array.Empty<UserBulbParam>())
                if (!string.IsNullOrWhiteSpace(p.Name) && IndexOf(live, p.Name) < 0)
                    parts.Add("-" + p.Name.Trim());
            return parts.Count == 0 ? null : string.Join("; ", parts);
        }

        /// <summary>A new list: <paramref name="current"/> with the parameters of <paramref name="text"/>
        /// set by name (added when missing; a value without a range keeps the range it had).</summary>
        public static bool TryApplyParams(string text, IReadOnlyList<UserBulbParam>? current, out List<UserBulbParam> result, out string? error)
        {
            error = null;
            result = new List<UserBulbParam>();
            foreach (var p in current ?? Array.Empty<UserBulbParam>()) result.Add(p.Clone());
            foreach (string raw in text.Split(new[] { ';', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string part = raw.Trim();
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                if (eq < 0 && part[0] == '-' && part.Length > 1)
                {
                    int drop = IndexOf(result, part[1..]);
                    if (drop >= 0) result.RemoveAt(drop);
                    continue;
                }
                string name = eq > 0 ? part[..eq].Trim() : "";
                string value = eq > 0 ? part[(eq + 1)..].Trim() : "";
                double min = 0, max = 0;
                bool range = false;
                int open = value.IndexOf('[');
                if (open >= 0 && value.EndsWith(']'))
                {
                    string[] ends = value[(open + 1)..^1].Split("..");
                    range = ends.Length == 2 && Number(ends[0], out min) && Number(ends[1], out max);
                    if (!range) name = "";
                    value = value[..open];
                }
                if (name.Length == 0 || !Number(value, out double v))
                {
                    error = $"'{part}' is not Name=Value, Name=Value[min..max] or -Name.";
                    return false;
                }
                int at = IndexOf(result, name);
                if (at < 0) { at = result.Count; result.Add(new UserBulbParam { Name = name }); }
                result[at].Value = v;
                if (range) { result[at].Min = min; result[at].Max = max; }
            }
            return true;
        }

        /// <summary>The chain as text. Empty (no chain) only when <paramref name="from"/>, the saved bulb
        /// applied first, has one; null when neither has.</summary>
        public static string? FormatChain(IReadOnlyList<UserBulbChainStep>? live, IReadOnlyList<UserBulbChainStep>? from)
        {
            if (live is not { Count: > 0 }) return from is { Count: > 0 } ? "" : null;
            var sb = new StringBuilder();
            foreach (var s in live)
            {
                if (sb.Length > 0) sb.Append(' ').Append(StepSeparator).Append(' ');
                sb.Append(s.OutputName?.Trim()).Append(": ").Append(UserCodeSource.Encode((s.Source ?? "").Trim()));
            }
            return sb.ToString();
        }

        public static bool TryParseChain(string text, out List<UserBulbChainStep> chain, out string? error)
        {
            error = null;
            chain = new List<UserBulbChainStep>();
            if (string.IsNullOrWhiteSpace(text)) return true;
            foreach (string part in text.Split(StepSeparator))
            {
                string source = part.Trim(), name = "out";
                int colon = source.IndexOf(':');
                if (colon >= 0 && IsName(source.AsSpan(0, colon).Trim()))
                {
                    name = source[..colon].Trim();
                    source = source[(colon + 1)..].Trim();
                }
                if (source.Length == 0) { error = "a step is empty."; return false; }
                chain.Add(new UserBulbChainStep { OutputName = name, Source = UserCodeSource.Decode(source) });
            }
            return true;
        }

        private static bool IsName(ReadOnlySpan<char> s)
        {
            if (s.Length == 0 || !(char.IsLetter(s[0]) || s[0] == '_')) return false;
            foreach (char ch in s) if (!char.IsLetterOrDigit(ch) && ch != '_') return false;
            return true;
        }

        private static bool Number(string s, out double v)
            => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

        private static int IndexOf(IReadOnlyList<UserBulbParam>? list, string name)
        {
            for (int i = 0; list != null && i < list.Count; i++)
                if (string.Equals(list[i].Name?.Trim(), name.Trim(), StringComparison.Ordinal)) return i;
            return -1;
        }
    }
}
