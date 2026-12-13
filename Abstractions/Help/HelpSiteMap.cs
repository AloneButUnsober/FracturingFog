// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Help/HelpSiteMap.cs
//
// #2095 (help uplift H6, epic #2089) — the static HTML site and the in-app
// Help Centre are one help tree. Tools/DocSiteGen builds the site from the
// same corpus (HelpCorpus over Docs/**/*.md), the same navigation (HelpNav)
// and the same page paths as "Open in browser" (HelpSite.PageUrl), all from
// here, so `doc#anchor` in the app is `<doc>.html#anchor` on the site.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace FracturingFog.Help
{
    public static class HelpSiteMap
    {
        /// <summary>Folders under <c>Docs/</c> that are not documents: the built site itself.</summary>
        public const string SiteFolder = "site";

        /// <summary>The page's path under the site root: <c>Help/about.md</c> → <c>Help/about.html</c>.</summary>
        public static string PagePath(string docId)
        {
            string id = HelpCorpus.Normalise(docId);
            return id.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? id[..^3] + ".html" : id + ".html";
        }

        /// <summary>The page's path plus <c>#anchor</c> when there is one.</summary>
        public static string Href(string docId, string? anchor)
            => PagePath(docId) + (string.IsNullOrEmpty(anchor) ? "" : "#" + anchor);

        /// <summary>
        /// Every <c>.md</c> under <paramref name="docsDir"/> as (doc id, text), the
        /// set the app embeds (UI.Avalonia embeds <c>Docs/**/*.md</c>); the built
        /// site folder is skipped.
        /// </summary>
        public static List<KeyValuePair<string, string>> ReadFolder(string docsDir)
            => Directory.EnumerateFiles(docsDir, "*.md", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(docsDir, p).Replace('\\', '/'))
                .Where(id => !id.StartsWith(SiteFolder + "/", StringComparison.OrdinalIgnoreCase))
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .Select(id => new KeyValuePair<string, string>(id, File.ReadAllText(Path.Combine(docsDir, id))))
                .ToList();

        /// <summary>
        /// Generated text for the static site: the batch flag reference is fixed
        /// for a build, as in the app; the system report is live in the app only.
        /// </summary>
        public static string? StaticGenerated(HelpPage page) => page.Generated switch
        {
            HelpGenerated.BatchFlags => HelpGenerated.BatchFlagsMarkdown(),
            HelpGenerated.SystemInfo => "## This computer\n\n*The report is built live in the app (Help Centre → About & hardware). This web copy can't see your computer.*\n",
            _ => null,
        };

        /// <summary>The corpus the static site is built from, as the app builds it.</summary>
        public static HelpCorpus LoadFolder(string docsDir)
            => HelpCorpus.Build(ReadFolder(docsDir), StaticGenerated);

        /// <summary>
        /// The Help Centre tree as nested HTML lists. Links are relative to
        /// <paramref name="rootPrefix"/> (the way back to the site root, e.g.
        /// <c>../..</c>); the current page's entry is marked and its groups open.
        /// </summary>
        public static string NavHtml(IReadOnlyList<HelpNavNode> roots, string? currentDocId, string rootPrefix)
        {
            string cur = currentDocId == null ? "" : HelpCorpus.Normalise(currentDocId);
            var sb = new StringBuilder();
            sb.Append("<ul class='nav'>");
            foreach (var n in roots) Node(n, sb, cur, rootPrefix);
            sb.Append("</ul>");
            return sb.ToString();
        }

        private static bool Contains(HelpNavNode n, string docId)
            => n.SelfAndDescendants().Any(x => x.DocId != null && string.Equals(x.DocId, docId, StringComparison.OrdinalIgnoreCase));

        private static void Node(HelpNavNode n, StringBuilder sb, string cur, string root)
        {
            string label = WebUtility.HtmlEncode(n.Label);
            if (n.Children.Count == 0)
            {
                if (n.DocId == null) return;
                bool here = n.Anchor == null && string.Equals(n.DocId, cur, StringComparison.OrdinalIgnoreCase);
                string href = WebUtility.HtmlEncode(root + "/" + Href(n.DocId, n.Anchor));
                sb.Append("<li><a href='").Append(href).Append('\'')
                  .Append(" data-doc='").Append(WebUtility.HtmlEncode(n.DocId)).Append('\'');
                if (n.Anchor != null) sb.Append(" data-anchor='").Append(WebUtility.HtmlEncode(n.Anchor)).Append('\'');
                if (here) sb.Append(" class='current' aria-current='page'");
                sb.Append('>').Append(label).Append("</a></li>");
                return;
            }
            bool open = n.IsExpanded || (cur.Length > 0 && Contains(n, cur));
            sb.Append("<li><details").Append(open ? " open" : "").Append("><summary>").Append(label).Append("</summary><ul>");
            foreach (var c in n.Children) Node(c, sb, cur, root);
            sb.Append("</ul></details></li>");
        }
    }
}
