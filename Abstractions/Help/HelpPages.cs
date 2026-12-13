// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Help/HelpPages.cs
//
// #2091 (help uplift H2, epic #2089) — the help pages under Docs/Help/ are the
// one source of the in-app help text. They are embedded in this assembly
// (FracturingFog.Abstractions.csproj, resource names "HelpPages/<path>.md")
// so every host, the tests and HelpTextBundle read the same
// words; the Avalonia help viewer reads the same files from its own
// Docs/**/*.md resources.
//
// Each page starts with a small front-matter block:
//
//   ---
//   id: library/2d-escape-time/mandelbrot      (path under Docs/Help, no .md)
//   title: Mandelbrot
//   aliases: [MathMandelbrotText, Mandelbrot]  (legacy constant, tab title)
//   category: library/2d-escape-time
//   contexts: [type.Mandelbrot]                (Help.Topic keys, wired by H4 #2093)
//   related: [User/MathPlane-Guide.md]         (paths under Docs/)
//   types: [Mandelbrot]                        (FractalType values)
//   order: 1                                   (#2092: place in its Help Centre group)
//   actions: [relief-3d]                       (#2092: extra "In the app" actions)
//   generated: system-info                     (#2092: live content appended on open)
//   ---
//
// HelpTextBundle keeps its old property names (the FloatingHelp window's) for
// existing callers; each one is PlainText(page) — the page rendered back into
// the window's monospace text form (ToPlainText).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace FracturingFog.Help
{
    /// <summary>One help page from <c>Docs/Help/</c>.</summary>
    /// <param name="Id">Path under <c>Docs/Help/</c> without <c>.md</c>.</param>
    /// <param name="Markdown">The page without its front matter.</param>
    public sealed record HelpPage(
        string Id,
        string Title,
        IReadOnlyList<string> Aliases,
        string Category,
        IReadOnlyList<string> Contexts,
        IReadOnlyList<string> Related,
        IReadOnlyList<string> Types,
        string Markdown)
    {
        /// <summary>Doc id for the help viewer / HelpLinks (path under <c>Docs/</c>).</summary>
        public string DocId => "Help/" + Id + ".md";

        /// <summary>#2092: place inside its Help Centre group (front matter
        /// <c>order:</c>; pages without one sort after, by title).</summary>
        public int Order { get; init; } = HelpPages.NoOrder;

        /// <summary>#2092: extra "In the app" actions (front matter
        /// <c>actions:</c>, keys from <see cref="HelpAppActions"/>).</summary>
        public IReadOnlyList<string> Actions { get; init; } = Array.Empty<string>();

        /// <summary>#2092: live content the Help Centre appends when the page
        /// opens (front matter <c>generated:</c> — <c>system-info</c>,
        /// <c>batch-flags</c>); null for an ordinary page.</summary>
        public string? Generated { get; init; }
    }

    /// <summary>Loads and renders the embedded <c>Docs/Help/</c> pages (#2091).</summary>
    public static class HelpPages
    {
        private const string ResourcePrefix = "HelpPages/";

        private static readonly Lazy<IReadOnlyList<HelpPage>> s_all = new(LoadAll);

        /// <summary>Every embedded page (files whose name starts with <c>_</c> are skipped), ordered by id.</summary>
        public static IReadOnlyList<HelpPage> All => s_all.Value;

        /// <summary>The page with this id, or whose alias matches (case-insensitive); null if none.</summary>
        public static HelpPage? Find(string idOrAlias)
        {
            foreach (var p in All)
                if (string.Equals(p.Id, idOrAlias, StringComparison.OrdinalIgnoreCase)) return p;
            foreach (var p in All)
                if (p.Aliases.Any(a => string.Equals(a, idOrAlias, StringComparison.OrdinalIgnoreCase))) return p;
            return null;
        }

        /// <summary>The page with this id; throws when it is missing (a build / packaging fault).</summary>
        public static HelpPage Get(string id)
            => Find(id) ?? throw new InvalidOperationException($"Help page '{id}' is not embedded (Docs/Help/{id}.md).");

        /// <summary>The page as the old FloatingHelp window's monospace text.</summary>
        public static string PlainText(string id) => ToPlainText(Get(id).Markdown);

        /// <summary>
        /// The <c>- [Label](url)</c> lines of one <c>## section</c> of a page, as
        /// links (the About page's <c>## Links</c> feed the About tab's buttons).
        /// </summary>
        public static IReadOnlyList<HelpLink> Links(string id, string section)
        {
            var links = new List<HelpLink>();
            bool inSection = false;
            foreach (var line in Lines(Get(id).Markdown))
            {
                int level = HelpLinks.HeadingLevel(line);
                if (level > 0)
                {
                    inSection = level == 2 && string.Equals(line[3..].Trim(), section, StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inSection) continue;
                var m = ListLinkRegex.Match(line);
                if (m.Success) links.Add(new HelpLink(m.Groups["label"].Value, m.Groups["url"].Value));
            }
            return links;
        }

        private static readonly Regex ListLinkRegex = new(@"^[-*] \[(?<label>[^\]]+)\]\((?<url>[^)\s]+)\)\s*$", RegexOptions.Compiled);
        private static readonly Regex InlineLinkRegex = new(@"(?<!!)\[(?<label>[^\]]+)\]\((?<url>[^)\s]+)\)", RegexOptions.Compiled);

        // ── Parsing ─────────────────────────────────────────────────────────

        /// <summary>Splits a page into its front-matter fields and body.</summary>
        public static HelpPage Parse(string fallbackId, string raw)
        {
            var fields = ReadFrontMatter(raw, out string body);
            IReadOnlyList<string> List(string key) => fields.TryGetValue(key, out var v) ? ParseList(v) : Array.Empty<string>();
            string Field(string key, string dflt) => fields.TryGetValue(key, out var v) && v.Length > 0 ? v : dflt;
            return new HelpPage(
                Field("id", fallbackId),
                Field("title", fallbackId),
                List("aliases"),
                Field("category", ""),
                List("contexts"),
                List("related"),
                List("types"),
                body)
            {
                Order = fields.TryGetValue("order", out var o) && int.TryParse(o, out int n) ? n : NoOrder,
                Actions = List("actions"),
                Generated = fields.TryGetValue("generated", out var g) && g.Length > 0 ? g : null,
            };
        }

        /// <summary>Order of a page with no <c>order:</c> field.</summary>
        public const int NoOrder = int.MaxValue;

        /// <summary>
        /// Front-matter fields (<c>key: value</c> lines between a first-line
        /// <c>---</c> and the next <c>---</c>) and the text after them. A page
        /// without front matter returns no fields and the whole text.
        /// </summary>
        public static Dictionary<string, string> ReadFrontMatter(string raw, out string body)
        {
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string text = raw.Replace("\r\n", "\n");
            if (text.StartsWith('﻿')) text = text[1..];
            body = HelpLinks.StripFrontMatter(text);
            if (ReferenceEquals(body, text)) return fields;   // no front-matter block
            int end = text.IndexOf("\n---\n", 3, StringComparison.Ordinal);
            foreach (var line in text[4..end].Split('\n'))
            {
                if (line.TrimStart().StartsWith('#')) continue;   // YAML comment (#2093)
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                fields[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
            return fields;
        }

        /// <summary><c>[a, b]</c> → <c>a</c>, <c>b</c>; a bare value is a one-item list.</summary>
        public static IReadOnlyList<string> ParseList(string value)
        {
            string v = value.Trim();
            if (v.StartsWith('[') && v.EndsWith(']')) v = v[1..^1];
            return v.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
        }

        private static IReadOnlyList<HelpPage> LoadAll()
        {
            var asm = typeof(HelpPages).Assembly;
            var pages = new List<HelpPage>();
            foreach (var name in asm.GetManifestResourceNames())
            {
                string norm = name.Replace('\\', '/');
                if (!norm.StartsWith(ResourcePrefix, StringComparison.Ordinal) || !norm.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                    continue;
                string rel = norm[ResourcePrefix.Length..^3];
                if (Path.GetFileName(rel).StartsWith('_')) continue;
                using var s = asm.GetManifestResourceStream(name)!;
                using var r = new StreamReader(s, Encoding.UTF8);
                pages.Add(Parse(rel, r.ReadToEnd()));
            }
            pages.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            return pages;
        }

        // ── Plain-text rendering (the old FloatingHelp window's form) ───────

        /// <summary>Width the plain-text form wraps list items at.</summary>
        public const int PlainWrap = 70;

        /// <summary>
        /// Renders a page body in the text form the FloatingHelp window has
        /// always shown: <c>## X</c> → <c>=== X ===</c>, <c>### X</c> →
        /// <c>--- X ---</c>, fenced blocks verbatim without their fences,
        /// <c>- item</c> → <c>• item</c> and <c>* item</c> → <c>- item</c>
        /// (wrapped, continuation indented two spaces), links → their label
        /// (an external URL is kept in brackets). The page's <c># Title</c> is
        /// dropped: the window's tab already names it.
        /// </summary>
        public static string ToPlainText(string markdown)
        {
            var lines = Lines(markdown).ToList();
            int start = 0;
            if (lines.Count > 0 && HelpLinks.HeadingLevel(lines[0]) == 1)
            {
                start = 1;
                if (lines.Count > 1 && lines[1].Length == 0) start = 2;
            }
            var sb = new StringBuilder(markdown.Length);
            bool fence = false;
            for (int i = start; i < lines.Count; i++)
            {
                string l = lines[i];
                if (l.TrimStart().StartsWith("```", StringComparison.Ordinal)) { fence = !fence; continue; }
                if (fence) { sb.Append(l).Append('\n'); continue; }
                int level = HelpLinks.HeadingLevel(l);
                if (level == 2) { sb.Append("=== ").Append(l[3..].Trim()).Append(" ===\n"); continue; }
                if (level == 3) { sb.Append("--- ").Append(l[4..].Trim()).Append(" ---\n"); continue; }
                if (level > 0) { sb.Append(l[(level + 1)..].Trim()).Append('\n'); continue; }
                if (l.StartsWith("- ", StringComparison.Ordinal)) { Wrap(sb, "• ", PlainLinks(l[2..])); continue; }
                if (l.StartsWith("* ", StringComparison.Ordinal)) { Wrap(sb, "- ", PlainLinks(l[2..])); continue; }
                sb.Append(PlainLinks(l)).Append('\n');
            }
            return sb.ToString();
        }

        private static string PlainLinks(string text)
            => text.IndexOf("](", StringComparison.Ordinal) < 0
                ? text
                : InlineLinkRegex.Replace(text, m =>
                {
                    string url = m.Groups["url"].Value;
                    bool external = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                                 || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
                    return external ? $"{m.Groups["label"].Value} ({url})" : m.Groups["label"].Value;
                });

        private static void Wrap(StringBuilder sb, string marker, string text)
        {
            int col = 0;
            sb.Append(marker);
            col = marker.Length;
            bool first = true;
            foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!first && col + 1 + word.Length > PlainWrap)
                {
                    sb.Append("\n  ");
                    col = 2;
                }
                else if (!first)
                {
                    sb.Append(' ');
                    col++;
                }
                sb.Append(word);
                col += word.Length;
                first = false;
            }
            sb.Append('\n');
        }

        private static IEnumerable<string> Lines(string markdown) => markdown.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
    }
}
