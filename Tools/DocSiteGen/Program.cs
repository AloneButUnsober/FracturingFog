// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Tools/DocSiteGen/Program.cs
//
// Static site generator for the Fracturing Fog documentation tree.
//
//   dotnet run --project Tools/DocSiteGen            build Docs/site/
//   dotnet run --project Tools/DocSiteGen -- --check build, then fail on any
//                                                   broken page link or #anchor
//
// #2095 (help uplift H6): the site is the in-app Help Centre's tree. It reads
// the same corpus the app embeds (HelpSiteMap.LoadFolder over Docs/**/*.md,
// front matter parsed, generated pages filled in), draws the same navigation
// (HelpNav), uses the same slug function for heading ids (HelpLinks) and
// writes each page where "Open in browser" looks for it (HelpSiteMap.PagePath),
// so `doc#anchor` in the app is `<doc>.html#anchor` here.
//
// Pages are converted by Markdig with the AdvancedExtensions pipeline and
// wrapped in a shared shell that loads KaTeX for inline + block LaTeX
// (`$...$`, `$$...$$`) and Prism for syntax-highlighted code blocks.
//
// Output is fully static — drop Docs/site/ on GitHub Pages, an S3 bucket,
// or open `index.html` directly in a browser with no server required.
//
// Image references (`![](../Images/foo.png)`) resolve naturally because
// the on-disk Docs/Images/ tree is mirrored under Docs/site/Images/ by a
// recursive copy pass before page emission.

using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using FracturingFog.Help;

namespace FracturingFog.Tools.DocSiteGen;

internal static class Program
{
    private static int Main(string[] args)
    {
        bool check = args.Any(a => string.Equals(a, "--check", StringComparison.OrdinalIgnoreCase));
        string root = LocateRepoRoot();
        string docsDir = Path.Combine(root, "Docs");
        string outDir  = Path.Combine(docsDir, HelpSiteMap.SiteFolder);

        if (!Directory.Exists(docsDir))
        {
            Console.Error.WriteLine($"Docs/ not found at {docsDir}");
            return 1;
        }

        Directory.CreateDirectory(outDir);

        var pipeline = new MarkdownPipelineBuilder()
            .UseYamlFrontMatter()           // #2091: Docs/Help pages carry front matter; parse it, don't print it
            .UseAdvancedExtensions()       // tables, footnotes, task lists, emphasis extras, autolinks, etc.
            .UseEmojiAndSmiley()
            .UseGenericAttributes()
            .UseAutoIdentifiers()           // turn headings into id anchors
            .UseSoftlineBreakAsHardlineBreak()
            .Build();

        // #2095: the Help Centre's corpus and tree.
        var corpus = HelpSiteMap.LoadFolder(docsDir);
        var nav = HelpNav.Build(corpus);
        var paths = HelpNav.Paths(nav);
        var pageIds = corpus.Docs.Select(d => d.DocId).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();

        // Mirror Docs/Images/ into Docs/site/Images/ so relative `![](../Images/foo.png)`
        // refs Just Work in the rendered HTML.
        string imagesSrc = Path.Combine(docsDir, "Images");
        string imagesDst = Path.Combine(outDir, "Images");
        if (Directory.Exists(imagesSrc))
            MirrorDirectory(imagesSrc, imagesDst,
                            skipPredicate: p => p.Contains("/_placeholders/", StringComparison.OrdinalIgnoreCase));

        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var doc in corpus.Docs)
        {
            string body = RenderWithSharedSlugs(doc.Markdown, pipeline);
            body = RewriteMdLinksToHtml(body, doc.DocId, pageIds);
            body = RewriteTocAnchors(body);
            string crumbs = paths.TryGetValue(doc.DocId, out var trail) ? HelpNav.Breadcrumb(trail.Take(trail.Count - 1)) : "";
            string html = WrapShell(doc.Title, body, nav, doc.DocId, crumbs);

            string outPath = Path.Combine(outDir, HelpSiteMap.PagePath(doc.DocId).Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            File.WriteAllText(outPath, html, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            written.Add(Path.GetFullPath(outPath));
        }
        written.Add(Path.GetFullPath(Path.Combine(outDir, "index.html")));

        // A doc that was moved or deleted must not leave its old page behind
        // (the site is build output, ignored by git): drop .html pages this
        // build did not write.
        int stale = 0;
        foreach (var old in Directory.EnumerateFiles(outDir, "*.html", SearchOption.AllDirectories))
            if (!written.Contains(Path.GetFullPath(old))) { File.Delete(old); stale++; }
        if (stale > 0) Console.WriteLine($"Removed {stale} stale page(s).");

        File.WriteAllText(Path.Combine(outDir, "index.html"),
            BuildLandingPage(nav, corpus),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        File.WriteAllText(Path.Combine(outDir, "site.css"), SiteCss);

        Console.WriteLine($"Wrote {corpus.Docs.Count} page(s) → {outDir}");
        if (!check) return 0;

        var broken = SiteCheck.BrokenLinks(outDir);
        foreach (var b in broken) Console.Error.WriteLine("  broken: " + b);
        Console.WriteLine(broken.Count == 0
            ? "Check: every page link and #anchor resolves."
            : $"Check: {broken.Count} broken link(s).");
        return broken.Count == 0 ? 0 : 1;
    }

    private static string LocateRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        // Fall back to the current working directory when the binary is
        // invoked from an unexpected location (CI artifact directory, etc.)
        return Directory.GetCurrentDirectory();
    }

    private static void MirrorDirectory(string src, string dst, Func<string, bool>? skipPredicate = null)
    {
        Directory.CreateDirectory(dst);
        foreach (var srcFile in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
        {
            string normalised = srcFile.Replace('\\', '/');
            if (skipPredicate != null && skipPredicate(normalised)) continue;
            string rel = Path.GetRelativePath(src, srcFile);
            string outPath = Path.Combine(dst, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            File.Copy(srcFile, outPath, overwrite: true);
        }
    }

    private static string RootPrefix(string pagePath)
    {
        int depth = pagePath.Count(c => c == '/');
        return depth == 0 ? "." : string.Join('/', Enumerable.Repeat("..", depth));
    }

    private static string Sidebar(IReadOnlyList<HelpNavNode> nav, string? currentDocId, string rootPrefix)
        => $"<nav class='sidebar'><h2><a href='{rootPrefix}/index.html'>Fracturing Fog Help</a></h2>"
         + HelpSiteMap.NavHtml(nav, currentDocId, rootPrefix) + "</nav>";

    private static string WrapShell(string title, string body, IReadOnlyList<HelpNavNode> nav, string docId, string crumbs)
    {
        string pagePath = HelpSiteMap.PagePath(docId);
        string rootPrefix = RootPrefix(pagePath);
        string sidebar = Sidebar(nav, docId, rootPrefix);
        string crumbHtml = crumbs.Length == 0 ? "" : $"<div class='crumbs'>{HtmlEscape(crumbs)}</div>\n";
        return $@"<!DOCTYPE html>
<html lang='en'>
<head>
<meta charset='utf-8'>
<meta name='viewport' content='width=device-width, initial-scale=1'>
<title>{HtmlEscape(title)} — Fracturing Fog</title>
<link rel='stylesheet' href='{rootPrefix}/site.css'>
<link rel='stylesheet' href='https://cdn.jsdelivr.net/npm/katex@0.16.10/dist/katex.min.css'>
<link rel='stylesheet' href='https://cdn.jsdelivr.net/npm/prismjs@1.29.0/themes/prism-tomorrow.min.css'>
</head>
<body>
{sidebar}
<main>
{crumbHtml}<article>
{body}
</article>
<footer>Source: <code>Docs/{HtmlEscape(docId)}</code></footer>
</main>
<script src='https://cdn.jsdelivr.net/npm/prismjs@1.29.0/components/prism-core.min.js'></script>
<script src='https://cdn.jsdelivr.net/npm/prismjs@1.29.0/plugins/autoloader/prism-autoloader.min.js'></script>
<script defer src='https://cdn.jsdelivr.net/npm/katex@0.16.10/dist/katex.min.js'></script>
<script defer src='https://cdn.jsdelivr.net/npm/katex@0.16.10/dist/contrib/auto-render.min.js'
        onload='renderMathInElement(document.body, {{
            delimiters: [
              {{left: ""$$"", right: ""$$"", display: true}},
              {{left: ""\\["", right: ""\\]"", display: true}},
              {{left: ""$"",  right: ""$"",  display: false}},
              {{left: ""\\("", right: ""\\)"", display: false}}
            ],
            throwOnError: false
        }});'></script>
</body>
</html>";
    }

    // The landing page: where the Help Centre opens (Home), then the whole tree.
    private static string BuildLandingPage(IReadOnlyList<HelpNavNode> nav, HelpCorpus corpus)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<h1>Fracturing Fog Help</h1>");
        sb.AppendLine("<p>The same help as the app's Help Centre (F1): guides by task, the fractal library, history, reference and technical notes.</p>");
        if (corpus.Find(HelpNav.HomeDocId) is { } home)
            sb.AppendLine($"<p>Start with <a href='{HelpSiteMap.PagePath(home.DocId)}'>{HtmlEscape(home.Title)}</a>.</p>");
        sb.AppendLine("<div class='landing-tree'>" + HelpSiteMap.NavHtml(nav, null, ".") + "</div>");
        return $@"<!DOCTYPE html>
<html lang='en'>
<head>
<meta charset='utf-8'>
<meta name='viewport' content='width=device-width, initial-scale=1'>
<title>Fracturing Fog Help</title>
<link rel='stylesheet' href='site.css'>
</head>
<body>
{Sidebar(nav, null, ".")}
<main><article>
{sb}
</article></main>
</body>
</html>";
    }

    // #2090: heading ids come from HelpLinks.ExtractAnchors — the same slug
    // function and de-duplication the in-app viewer uses — so a `#slug` that
    // scrolls in the app also resolves on the static site. Markdig's own auto
    // identifiers stay on as a fallback for headings ExtractAnchors doesn't
    // see (setext `===` underlines).
    private static string RenderWithSharedSlugs(string md, MarkdownPipeline pipeline)
    {
        var doc = Markdown.Parse(md, pipeline);
        var byLine = new Dictionary<int, string>();
        foreach (var a in HelpLinks.ExtractAnchors(md))
            if (a.Level > 0) byLine[a.LineIndex] = a.Slug;
        foreach (var h in doc.Descendants<HeadingBlock>())
            if (byLine.TryGetValue(h.Line, out var slug))
                h.GetAttributes().Id = slug;
        using var writer = new StringWriter();
        var renderer = new Markdig.Renderers.HtmlRenderer(writer);
        pipeline.Setup(renderer);
        renderer.Render(doc);
        writer.Flush();
        return writer.ToString();
    }

    private static string HtmlEscape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    // Markdig preserves `.md` in href targets verbatim. Browsers hitting the
    // static site under Docs/site/ see a 404 because we only emit `.html`.
    // Rewrite intra-doc relative links so `[label](Foo.md)` becomes
    // `<a href="Foo.html">label</a>`, leaving absolute URLs, mailto:, and
    // pure-anchor fragments alone. Preserves any trailing `#anchor` slice.
    //
    // Cross-folder safety net: when the literal href would 404 (e.g. a User/
    // page links to `Architecture-Overview.md` without `../Technical/`), look
    // the bare filename up across every page in the tree and emit a corrected
    // relative path. Mirrors the in-app HelpViewer's User/ ↔ Technical/
    // fallback so the static site renders the same links live.
    // Every relative <a href> is classified by HelpLinks.Resolve (#2090), the
    // same routine the in-app viewer uses:
    //   • a doc inside Docs/      → its .html page (bare-filename fallback when
    //                               the folder is wrong, e.g. a User/ page linking
    //                               `Architecture-Overview.md` without `../Technical/`);
    //   • Docs/Images/…           → left as is (mirrored under site/Images/);
    //   • anything else in the repo (source files, root README / FEATURES /
    //     CLAUDE.md, presets…)    → its GitHub page.
    private static readonly Regex RelHrefRegex = new(
        @"href=""(?!https?://|mailto:|#)(?<href>[^""]+)""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string RewriteMdLinksToHtml(string html, string currentRelative, List<string> pageIds)
    {
        string currentDir = currentRelative.Contains('/')
            ? currentRelative[..currentRelative.LastIndexOf('/')]
            : "";
        var pageSet = new HashSet<string>(pageIds, StringComparer.OrdinalIgnoreCase);

        return RelHrefRegex.Replace(html, m =>
        {
            string href = System.Net.WebUtility.HtmlDecode(m.Groups["href"].Value);
            var link = HelpLinks.Resolve(currentRelative, href, pageSet.Contains, pageIds);
            switch (link.Kind)
            {
                case HelpLinkKind.Doc:
                {
                    string anchor = string.IsNullOrEmpty(link.Fragment) ? "" : "#" + link.Fragment;
                    string target = MakeRelative(currentDir, HelpSiteMap.PagePath(link.Target));
                    return $"href=\"{target}{anchor}\"";
                }
                case HelpLinkKind.RepoFile:
                    if (link.Target.StartsWith("Docs/Images/", StringComparison.OrdinalIgnoreCase))
                        return m.Value;
                    return $"href=\"{HelpLinks.RepoUrl(link.Target, link.Line, link.Fragment)}\"";
                default:
                    return m.Value;
            }
        });
    }

    // Hand-authored TOCs use `[label](#N-some-thing)` where N is a step
    // number. Markdig's GFM auto-identifier strips leading non-letter
    // characters AND collapses punctuation runs, so `### 8. Camera + Lighting`
    // becomes `id="camera-lighting"`, not `#8-camera--lighting`. Result: every
    // numbered TOC link 404s.
    //
    // Fix: collect every heading id on the page, then for each `<a href="#X">`
    // that doesn't resolve, try (a) stripping leading-digit-dash prefix and
    // (b) collapsing `--` to `-`. If the transformed target exists, rewrite.
    // Falls back to the literal anchor when no candidate matches so authoring
    // errors stay visible.
    private static readonly Regex HeadingIdRegex = new(
        @"<h\d+\s+id=""(?<id>[^""]+)""",
        RegexOptions.Compiled);

    private static readonly Regex AnchorHrefRegex = new(
        @"href=""#(?<anchor>[^""]+)""",
        RegexOptions.Compiled);

    private static string RewriteTocAnchors(string html)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in HeadingIdRegex.Matches(html))
            ids.Add(m.Groups["id"].Value);

        return AnchorHrefRegex.Replace(html, m =>
        {
            string anchor = m.Groups["anchor"].Value;
            if (ids.Contains(anchor)) return m.Value;

            string candidate = anchor;
            // Markdig's GFM auto-id strips ALL leading non-letter characters
            // (digits, dashes, dots), then slugifies. `### 7. 3D Lighting` →
            // `d-lighting-...` because both `7` and `3` get peeled before the
            // first letter. Mirror by stripping every leading `[\d-]` run.
            int i = 0;
            while (i < candidate.Length && (char.IsDigit(candidate[i]) || candidate[i] == '-')) i++;
            candidate = candidate[i..];
            // Collapse consecutive dashes (TOC author writes `+ ` as `--`).
            while (candidate.Contains("--")) candidate = candidate.Replace("--", "-");
            candidate = candidate.Trim('-');

            if (candidate.Length > 0 && ids.Contains(candidate))
                return $"href=\"#{candidate}\"";

            return m.Value;
        });
    }

    private static string JoinRelative(string dir, string rel)
    {
        if (string.IsNullOrEmpty(dir)) return Normalise(rel);
        string combined = dir + "/" + rel;
        return Normalise(combined);
    }

    private static string MakeRelative(string fromDir, string toPath)
    {
        if (string.IsNullOrEmpty(fromDir)) return toPath;
        var fromParts = fromDir.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var toParts   = toPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        int common = 0;
        while (common < fromParts.Length && common < toParts.Length &&
               string.Equals(fromParts[common], toParts[common], StringComparison.OrdinalIgnoreCase))
            common++;
        var sb = new StringBuilder();
        for (int i = common; i < fromParts.Length; i++) sb.Append("../");
        for (int i = common; i < toParts.Length; i++)
        {
            sb.Append(toParts[i]);
            if (i < toParts.Length - 1) sb.Append('/');
        }
        return sb.ToString();
    }

    // Collapse `a/b/../c` → `a/c`. Markdig output should already be normalised
    // but contributor markdown is not — handle both shapes.
    private static string Normalise(string path)
    {
        var parts = new List<string>();
        foreach (var seg in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (seg == ".") continue;
            if (seg == ".." && parts.Count > 0 && parts[^1] != "..") { parts.RemoveAt(parts.Count - 1); continue; }
            if (seg == "..") { parts.Add(".."); continue; }
            parts.Add(seg);
        }
        return string.Join('/', parts);
    }


    // Single dark-themed stylesheet matching the in-app Help Centre.
    private const string SiteCss = @"
:root {
  --bg: #161616;
  --bg-elev: #1c1c1c;
  --fg: #DCDCDC;
  --fg-dim: #9C9C9C;
  --accent: #9CBDFF;
  --accent2: #FFCC00;
  --code: #9CDCFE;
  --border: #2A2A2A;
  --max-width: 880px;
}
* { box-sizing: border-box; }
body {
  margin: 0;
  background: var(--bg);
  color: var(--fg);
  font-family: 'Segoe UI', system-ui, -apple-system, sans-serif;
  font-size: 15px;
  line-height: 1.55;
  display: grid;
  grid-template-columns: minmax(220px, 280px) 1fr;
}
.sidebar {
  background: var(--bg-elev);
  border-right: 1px solid var(--border);
  padding: 18px 16px;
  position: sticky; top: 0;
  height: 100vh;
  overflow-y: auto;
}
.sidebar h2 { font-size: 16px; margin: 0 0 8px 0; }
.sidebar h2 a { color: var(--accent2); text-decoration: none; }
.sidebar h3 { font-size: 12px; color: var(--fg-dim); text-transform: uppercase; letter-spacing: 0.08em; margin: 14px 0 4px; }
.sidebar ul { list-style: none; padding-left: 0; margin: 0; }
.sidebar li { margin: 2px 0; }
.sidebar a { color: var(--accent); text-decoration: none; font-size: 13px; display: block; padding: 3px 6px; border-radius: 4px; }
.sidebar a:hover { background: rgba(156,189,255,0.08); }
.sidebar summary, .landing-tree summary { cursor: pointer; font-size: 13px; color: var(--fg-dim); padding: 3px 0; }
.nav ul { padding-left: 12px; }
.sidebar a.current { background: rgba(255,204,0,0.12); color: var(--accent2); }
.crumbs { color: var(--fg-dim); font-size: 12px; margin-bottom: 4px; }
main {
  padding: 24px 36px;
  max-width: var(--max-width);
  margin: 0;
}
article h1 { font-size: 28px; border-bottom: 1px solid var(--border); padding-bottom: 8px; color: #FFFFFF; }
article h2 { font-size: 22px; margin-top: 1.6em; color: #FFFFFF; }
article h3 { font-size: 18px; margin-top: 1.4em; color: #D4D4D4; }
article h4 { font-size: 15px; margin-top: 1.2em; color: #B4B4B4; }
article p, article li { color: var(--fg); }
article a { color: var(--accent); }
article code {
  font-family: Consolas, 'Cascadia Code', monospace;
  background: rgba(156,220,254,0.08);
  color: var(--code);
  padding: 1px 4px;
  border-radius: 3px;
  font-size: 0.92em;
}
article pre {
  background: #101010;
  border: 1px solid var(--border);
  padding: 12px 14px;
  border-radius: 4px;
  overflow-x: auto;
}
article pre code { background: none; padding: 0; }
article blockquote {
  border-left: 3px solid var(--accent);
  background: rgba(156,189,255,0.04);
  padding: 10px 14px;
  margin: 12px 0;
  color: var(--fg);
}
article img { max-width: 100%; height: auto; display: block; margin: 12px 0; }
article table {
  border-collapse: collapse;
  margin: 14px 0;
  overflow-x: auto;
  display: block;
  max-width: 100%;
}
article th, article td {
  border: 1px solid var(--border);
  padding: 6px 10px;
  text-align: left;
  vertical-align: top;
}
article th { background: #222; color: #fff; }
article tr:nth-child(even) td { background: rgba(255,255,255,0.02); }
.landing-list { columns: 2; gap: 30px; }
footer {
  margin-top: 40px;
  padding-top: 14px;
  border-top: 1px solid var(--border);
  color: var(--fg-dim);
  font-size: 12px;
}
.katex-display { overflow-x: auto; overflow-y: hidden; }
@media (max-width: 720px) {
  body { grid-template-columns: 1fr; }
  .sidebar { position: relative; height: auto; }
}
";
}
