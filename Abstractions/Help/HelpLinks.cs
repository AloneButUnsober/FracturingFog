// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Help/HelpLinks.cs
//
// #2090 (Help H1) — the one place that decides what a help-doc link means.
// Shared by the in-app viewer (UI.Avalonia HelpViewerViewModel /
// HelpMarkdownRenderer), the static-site generator (Tools/DocSiteGen links
// this file in as source) and the docs link-check test. Keep it free of any
// dependency beyond the BCL so DocSiteGen can compile it standalone.

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace FracturingFog.Help
{
    /// <summary>What a markdown link in a help doc points at.</summary>
    public enum HelpLinkKind
    {
        /// <summary>Empty / unusable href.</summary>
        None,
        /// <summary><c>#slug</c> — a heading or <c>&lt;a id&gt;</c> in the same doc.</summary>
        Anchor,
        /// <summary>http / https / mailto — open in the browser.</summary>
        External,
        /// <summary>A Markdown page inside <c>Docs/</c> (embedded in the app).</summary>
        Doc,
        /// <summary>A file in the repository that is not an embedded doc (source
        /// code, a root-level .md, a json preset…) — open its GitHub page.</summary>
        RepoFile,
    }

    /// <summary>A classified, resolved help link.</summary>
    /// <param name="Kind">What the link is.</param>
    /// <param name="Target">Doc id (path inside <c>Docs/</c>) for
    /// <see cref="HelpLinkKind.Doc"/>; repo-relative path for
    /// <see cref="HelpLinkKind.RepoFile"/>; the URL for
    /// <see cref="HelpLinkKind.External"/>; empty for an anchor.</param>
    /// <param name="Fragment">Text after <c>#</c>, or null.</param>
    /// <param name="Line">Source line for <c>File.cs:253</c>-style links, or null.</param>
    /// <param name="ViaFallback">True when a Doc link only resolved through the
    /// bare-filename fallback (e.g. a User/ page linking <c>Architecture-Overview.md</c>
    /// that lives in Technical/).</param>
    public sealed record ResolvedHelpLink(HelpLinkKind Kind, string Target, string? Fragment, int? Line, bool ViaFallback);

    /// <summary>
    /// Link resolution, heading slugs and anchor lookup for the help docs.
    /// </summary>
    public static class HelpLinks
    {
        /// <summary>GitHub repository that hosts the docs and source.</summary>
        public const string RepoBlobBase = "https://github.com/AloneButUnsober/FracturingFog/blob/main/";

        /// <summary>
        /// Heading slug used for <c>#anchor</c> links, in the viewer and in the
        /// static HTML site alike. Lower-case; letters and decimal digits kept;
        /// each space or hyphen becomes a hyphen; everything else (punctuation,
        /// symbols, subscripts such as <c>₀</c>, dashes such as <c>—</c>) is
        /// dropped. Runs of hyphens are NOT collapsed, so
        /// <c>10. Slideshow + Video</c> → <c>10-slideshow--video</c> — the form
        /// the docs' hand-written tables of contents use.
        /// </summary>
        public static string Slugify(string headingText)
        {
            var sb = new StringBuilder(headingText.Length);
            foreach (char c in headingText.Trim().ToLowerInvariant())
            {
                if (char.IsLetter(c) || char.IsDigit(c)) sb.Append(c);
                else if (c == ' ' || c == '-') sb.Append('-');
            }
            return sb.ToString();
        }

        /// <summary>
        /// The doc without a leading front-matter block (a first line
        /// <c>---</c>, <c>key: value</c> lines, a closing <c>---</c>), as the
        /// Docs/Help pages carry (#2091). Docs without one come back unchanged
        /// (line endings normalised to LF when a block is removed).
        /// </summary>
        public static string StripFrontMatter(string markdown)
        {
            string text = markdown.Replace("\r\n", "\n");
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            if (!text.StartsWith("---\n", StringComparison.Ordinal)) return markdown;
            int end = text.IndexOf("\n---\n", 3, StringComparison.Ordinal);
            return end < 0 ? markdown : text.Substring(end + 5).TrimStart('\n');
        }

        /// <summary>One heading or explicit anchor found in a doc.</summary>
        /// <param name="Slug">Anchor id (unique within the doc).</param>
        /// <param name="Title">Heading text, or the id for an <c>&lt;a id&gt;</c>.</param>
        /// <param name="Level">1–6 for headings, 0 for an explicit <c>&lt;a id&gt;</c>.</param>
        /// <param name="LineIndex">0-based line of the heading / anchor.</param>
        public sealed record Anchor(string Slug, string Title, int Level, int LineIndex);

        private static readonly Regex HtmlAnchorRegex = new(
            @"<a\s+(?:id|name)\s*=\s*""(?<id>[^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// Every anchor in a doc, in order: ATX headings (<c>#</c>–<c>######</c>)
        /// outside fenced code, plus explicit <c>&lt;a id="…"&gt;</c> /
        /// <c>&lt;a name="…"&gt;</c> tags (the Bibliography's stable ids).
        /// Duplicate heading slugs get <c>-1</c>, <c>-2</c>… suffixes, the GitHub
        /// convention, so a second "Notes" heading is still addressable.
        /// </summary>
        public static List<Anchor> ExtractAnchors(string markdown)
        {
            var list = new List<Anchor>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var lines = markdown.Replace("\r\n", "\n").Split('\n');
            bool inFence = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string l = lines[i];
                if (l.TrimStart().StartsWith("```", StringComparison.Ordinal)) { inFence = !inFence; continue; }
                if (inFence) continue;
                int level = HeadingLevel(l);
                if (level > 0)
                {
                    string title = StripHtmlAnchors(l.Substring(level)).Trim();
                    string slug = Slugify(title);
                    string unique = slug;
                    for (int n = 1; seen.Contains(unique); n++) unique = slug + "-" + n;
                    seen.Add(unique);
                    list.Add(new Anchor(unique, title, level, i));
                }
                foreach (Match m in HtmlAnchorRegex.Matches(l))
                {
                    string id = m.Groups["id"].Value;
                    if (seen.Add(id)) list.Add(new Anchor(id, id, 0, i));
                }
            }
            return list;
        }

        private static readonly Regex HtmlAnchorTagRegex = new(
            @"<a\s+(?:id|name)\s*=\s*""[^""]*""\s*>\s*(?:</a>)?", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>Explicit anchor ids (<c>&lt;a id="…"&gt;</c>) on one line, in order.</summary>
        public static List<string> HtmlAnchorIds(string line)
        {
            var ids = new List<string>();
            if (line.IndexOf("<a", StringComparison.OrdinalIgnoreCase) < 0) return ids;
            foreach (Match m in HtmlAnchorRegex.Matches(line)) ids.Add(m.Groups["id"].Value);
            return ids;
        }

        /// <summary>Removes <c>&lt;a id="…"&gt;&lt;/a&gt;</c> tags so they neither
        /// show as text in the viewer nor leak into a heading's slug.</summary>
        public static string StripHtmlAnchors(string text)
            => text.IndexOf("<a", StringComparison.OrdinalIgnoreCase) < 0 ? text : HtmlAnchorTagRegex.Replace(text, "");

        /// <summary>ATX heading level (1–6) of a line, or 0 if it is not a
        /// heading. A heading needs a space after the hashes.</summary>
        public static int HeadingLevel(string line)
        {
            int level = 0;
            while (level < line.Length && line[level] == '#') level++;
            if (level == 0 || level > 6 || level >= line.Length || line[level] != ' ') return 0;
            return level;
        }

        /// <summary>
        /// Finds the anchor a help request points at. Callers pass either a slug
        /// (<c>"4-quaternions-quat-mode"</c>), an explicit id, or — the long-standing
        /// "?" button convention — a fragment of the heading text
        /// (<c>"Lighting"</c>). Order: exact slug / id, slug of the request,
        /// then the first heading whose text contains the request
        /// (case-insensitive). Null when nothing matches.
        /// </summary>
        public static Anchor? FindAnchor(IReadOnlyList<Anchor> anchors, string? request)
        {
            if (string.IsNullOrWhiteSpace(request)) return null;
            string req = request.Trim().TrimStart('#');
            foreach (var a in anchors)
                if (string.Equals(a.Slug, req, StringComparison.OrdinalIgnoreCase)) return a;
            string reqSlug = Slugify(req);
            if (reqSlug.Length > 0)
                foreach (var a in anchors)
                    if (a.Level > 0 && string.Equals(a.Slug, reqSlug, StringComparison.OrdinalIgnoreCase)) return a;
            foreach (var a in anchors)
                if (a.Level > 0 && a.Title.Contains(req, StringComparison.OrdinalIgnoreCase)) return a;
            return null;
        }

        /// <summary>
        /// Joins a relative path onto the folder of <paramref name="currentDocId"/>
        /// (a path inside <c>Docs/</c>). Returns the normalised path, and whether
        /// it climbed out of <c>Docs/</c> (then the result is repo-relative,
        /// e.g. <c>Server/Tls/TlsOptions.cs</c>). Null when it climbs out of the
        /// repository itself.
        /// </summary>
        public static string? JoinRelative(string currentDocId, string relPath, out bool outsideDocs)
        {
            outsideDocs = false;
            // Work in repo-relative space: the doc lives at Docs/<docId>.
            var parts = new List<string> { "Docs" };
            var dir = currentDocId.Replace('\\', '/');
            int slash = dir.LastIndexOf('/');
            if (slash >= 0) parts.AddRange(dir.Substring(0, slash).Split('/', StringSplitOptions.RemoveEmptyEntries));
            foreach (var seg in relPath.Replace('\\', '/').Split('/'))
            {
                if (seg.Length == 0 || seg == ".") continue;
                if (seg == "..")
                {
                    if (parts.Count == 0) return null;
                    parts.RemoveAt(parts.Count - 1);
                    continue;
                }
                parts.Add(seg);
            }
            if (parts.Count > 0 && parts[0] == "Docs")
                return string.Join('/', parts.GetRange(1, parts.Count - 1));
            outsideDocs = true;
            return string.Join('/', parts);
        }

        private static readonly Regex LineSuffixRegex = new(@"^(?<path>.+?\.[A-Za-z0-9]+):(?<line>\d+)$", RegexOptions.Compiled);

        /// <summary>
        /// Classifies and resolves a link written in <paramref name="currentDocId"/>.
        /// <paramref name="docExists"/> says whether a doc id is embedded;
        /// <paramref name="allDocIds"/> feeds the bare-filename fallback: a
        /// <c>.md</c> link that resolves inside <c>Docs/</c> but names no doc is
        /// looked up by file name anywhere in the tree (User/ and Technical/
        /// first), the same safety net DocSiteGen applies. Links that climb out
        /// of <c>Docs/</c>, and non-Markdown links, become
        /// <see cref="HelpLinkKind.RepoFile"/> (open on GitHub).
        /// </summary>
        public static ResolvedHelpLink Resolve(string currentDocId, string href,
            Func<string, bool> docExists, IEnumerable<string> allDocIds)
        {
            if (string.IsNullOrWhiteSpace(href)) return new ResolvedHelpLink(HelpLinkKind.None, "", null, null, false);
            href = href.Trim();
            if (href.StartsWith("<", StringComparison.Ordinal) && href.EndsWith(">", StringComparison.Ordinal))
                href = href.Substring(1, href.Length - 2);

            if (href.StartsWith("#", StringComparison.Ordinal))
                return new ResolvedHelpLink(HelpLinkKind.Anchor, "", href.Substring(1).Trim(), null, false);

            if (href.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                href.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                return new ResolvedHelpLink(HelpLinkKind.External, href, null, null, false);

            string path = href;
            string? frag = null;
            int hash = href.IndexOf('#');
            if (hash >= 0) { frag = href.Substring(hash + 1).Trim(); path = href.Substring(0, hash); }
            int? line = null;
            var lm = LineSuffixRegex.Match(path);
            if (lm.Success) { path = lm.Groups["path"].Value; line = int.Parse(lm.Groups["line"].Value); }
            path = Uri.UnescapeDataString(path);
            // A leading "/" means repo root in GitHub-rendered Markdown.
            bool rooted = path.StartsWith("/", StringComparison.Ordinal);

            string? joined;
            bool outside;
            if (rooted) { joined = path.TrimStart('/'); outside = true; }
            else joined = JoinRelative(currentDocId, path, out outside);
            if (joined == null) return new ResolvedHelpLink(HelpLinkKind.None, href, frag, line, false);

            bool isMd = path.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
            if (rooted && joined.StartsWith("Docs/", StringComparison.OrdinalIgnoreCase) && isMd)
            {
                joined = joined.Substring(5);
                outside = false;
            }
            if (outside || !isMd)
            {
                string repoPath = outside ? joined : "Docs/" + joined;
                return new ResolvedHelpLink(HelpLinkKind.RepoFile, repoPath, frag, line, false);
            }

            if (docExists(joined)) return new ResolvedHelpLink(HelpLinkKind.Doc, joined, frag, null, false);

            string? fb = FindByFileName(joined, allDocIds);
            if (fb != null) return new ResolvedHelpLink(HelpLinkKind.Doc, fb, frag, null, true);
            // Unresolved: report the literal path so the viewer can show
            // "Could not load …" and the link-check test can name it.
            return new ResolvedHelpLink(HelpLinkKind.Doc, joined, frag, null, false);
        }

        /// <summary>Bare-filename lookup across the doc tree, preferring
        /// User/ then Technical/ then anything else.</summary>
        public static string? FindByFileName(string docPath, IEnumerable<string> allDocIds)
        {
            string name = docPath.Replace('\\', '/');
            int slash = name.LastIndexOf('/');
            if (slash >= 0) name = name.Substring(slash + 1);
            string? user = null, tech = null, other = null;
            foreach (var id in allDocIds)
            {
                var n = id.Replace('\\', '/');
                int s = n.LastIndexOf('/');
                var file = s >= 0 ? n.Substring(s + 1) : n;
                if (!string.Equals(file, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (n.StartsWith("User/", StringComparison.OrdinalIgnoreCase)) user ??= n;
                else if (n.StartsWith("Technical/", StringComparison.OrdinalIgnoreCase)) tech ??= n;
                else other ??= n;
            }
            return user ?? tech ?? other;
        }

        /// <summary>GitHub page for a repo-relative path, with an optional
        /// <c>#L&lt;line&gt;</c> (source files) or <c>#fragment</c> (Markdown).</summary>
        public static string RepoUrl(string repoPath, int? line = null, string? fragment = null)
        {
            var sb = new StringBuilder(RepoBlobBase);
            foreach (var seg in repoPath.Replace('\\', '/').Split('/'))
            {
                if (seg.Length == 0) continue;
                if (sb[sb.Length - 1] != '/') sb.Append('/');
                sb.Append(Uri.EscapeDataString(seg));
            }
            if (line is int l) sb.Append("#L").Append(l);
            else if (!string.IsNullOrEmpty(fragment)) sb.Append('#').Append(fragment);
            return sb.ToString();
        }
    }
}
