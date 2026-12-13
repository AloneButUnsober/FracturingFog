// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2095 (help uplift H6, epic #2089) — the HTML site is the Help Centre's
// tree, and the help checks run in CI. The site's paths, navigation and
// corpus come from HelpSiteMap (shared with "Open in browser"); the topic
// keys in the docs and the keys the UI uses must agree both ways. Tools/
// DocSiteGen --check (help-checks.yml) then proves every link and anchor
// in the built HTML resolves.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FracturingFog.Help;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class HelpChecks2095Tests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string DocsDir => Path.Combine(RepoRoot(), "Docs");

    private static readonly Lazy<HelpCorpus> s_corpus = new(() => HelpSiteMap.LoadFolder(DocsDir));
    private static readonly Lazy<IReadOnlyList<HelpNavNode>> s_nav = new(() => HelpNav.Build(s_corpus.Value));

    // ── Contexts: docs ↔ UI ───────────────────────────────────────────────

    private static string UiSource()
    {
        var files = Directory.EnumerateFiles(Path.Combine(RepoRoot(), "UI.Avalonia"), "*.*", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(RepoRoot(), "Hosting"), "*.cs", SearchOption.AllDirectories))
            .Where(p => p.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));
        return string.Join("\n", files.Select(File.ReadAllText));
    }

    [Fact]
    public void Every_context_key_in_the_docs_is_used_by_the_ui()
    {
        // type.<FractalType> keys are reached through type.current (the
        // current fractal); every other key must be named by a control
        // (Help.Topic) or by code that opens help.
        string ui = UiSource();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(ui, @"""(?<k>[a-z][a-z0-9-]*(?:\.[a-z0-9-]+)+)(?:#[^""]*)?"""))
            used.Add(m.Groups["k"].Value);
        foreach (Match m in Regex.Matches(ui, @"Help\.Topic=""(?<k>[^""#]+)"))
            used.Add(m.Groups["k"].Value);

        var map = HelpContextMap.Build(s_corpus.Value);
        var unused = map.Keys
            .Where(k => !k.StartsWith("type.", StringComparison.Ordinal))
            .Where(k => !used.Contains(k))
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();
        Assert.Empty(unused);
    }

    [Fact]
    public void Type_keys_name_real_fractal_types()
    {
        var names = new HashSet<string>(Enum.GetNames<FracturingFog.FractalType>(), StringComparer.Ordinal);
        var map = HelpContextMap.Build(s_corpus.Value);
        var bad = map.Keys.Where(k => k.StartsWith("type.", StringComparison.Ordinal))
                          .Select(k => k["type.".Length..])
                          .Where(t => t != "current" && !names.Contains(t))
                          .ToList();
        Assert.Empty(bad);
    }

    // ── HTML parity ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("Help/about.md", null, "Help/about.html")]
    [InlineData("Help/library/2d-escape-time/mandelbrot.md", "historical-timeline", "Help/library/2d-escape-time/mandelbrot.html#historical-timeline")]
    [InlineData("User/Capture-Guide.md", "2a-qr-code-a-fractal-that-scans", "User/Capture-Guide.html#2a-qr-code-a-fractal-that-scans")]
    [InlineData("Release-Notes/v0.7.2.md", null, "Release-Notes/v0.7.2.html")]
    public void Site_paths_are_the_open_in_browser_paths(string docId, string? anchor, string expected)
    {
        Assert.Equal(expected, HelpSiteMap.Href(docId, anchor));
        Assert.EndsWith(expected, HelpSite.PageUrl(docId, anchor, "https://example.com/help"));
        string file = HelpSite.PageUrl(docId, anchor, Path.Combine(Path.GetTempPath(), "ff-site"));
        Assert.StartsWith("file:", file);
        Assert.EndsWith(expected, file);
    }

    [Fact]
    public void Site_corpus_is_every_doc_the_app_embeds()
    {
        var files = Directory.EnumerateFiles(DocsDir, "*.md", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(DocsDir, p).Replace('\\', '/'))
            .Where(p => !p.StartsWith("site/", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Equal(files.Count, s_corpus.Value.Docs.Count);
        Assert.All(files, f => Assert.True(s_corpus.Value.Contains(f), f));
    }

    [Fact]
    public void Site_navigation_is_the_help_centre_tree()
    {
        string html = HelpSiteMap.NavHtml(s_nav.Value, "Help/library/2d-escape-time/mandelbrot.md", "../../..");
        foreach (var n in s_nav.Value.SelectMany(r => r.SelfAndDescendants()).Where(n => n.DocId != null && n.Children.Count == 0))
            Assert.Contains($"href='../../../{System.Net.WebUtility.HtmlEncode(HelpSiteMap.Href(n.DocId!, n.Anchor))}'", html);
        // Every group title, with the same counts as the Help Centre.
        foreach (var g in s_nav.Value.SelectMany(r => r.SelfAndDescendants()).Where(n => n.Children.Count > 0))
            Assert.Contains($"<summary>{System.Net.WebUtility.HtmlEncode(g.Label)}</summary>", html);
        // The current page is marked once, and its groups are open.
        Assert.Single(Regex.Matches(html, "class='current'"));
        Assert.Contains("<details open><summary>2D escape-time (18)</summary>", html);
    }

    [Fact]
    public void Every_doc_is_in_the_site_navigation()
    {
        var inNav = new HashSet<string>(s_nav.Value.SelectMany(r => r.SelfAndDescendants())
                                                   .Where(n => n.DocId != null).Select(n => n.DocId!), StringComparer.OrdinalIgnoreCase);
        var missing = s_corpus.Value.Docs.Select(d => d.DocId).Where(id => !inNav.Contains(id)).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_navigation_anchor_is_a_heading_on_its_page()
    {
        var bad = new List<string>();
        foreach (var n in s_nav.Value.SelectMany(r => r.SelfAndDescendants()).Where(n => n.DocId != null && n.Anchor != null))
        {
            var doc = s_corpus.Value.Find(n.DocId!);
            if (doc == null || !HelpLinks.ExtractAnchors(doc.Markdown).Any(a => a.Slug == n.Anchor))
                bad.Add($"{n.DocId}#{n.Anchor}");
        }
        Assert.Empty(bad);
    }

    [Fact]
    public void Generated_pages_have_static_text_on_the_site()
    {
        var flags = s_corpus.Value.Docs.Single(d => d.Page?.Generated == HelpGenerated.BatchFlags);
        Assert.Contains("--batch", flags.Markdown);
        var sys = s_corpus.Value.Docs.Single(d => d.Page?.Generated == HelpGenerated.SystemInfo);
        Assert.Contains("built live in the app", sys.Markdown);
    }

    // ── Callouts: one box per quote, as the HTML shows it ──────────────────

    [Fact]
    public void A_multi_line_note_is_one_quote_with_one_paragraph()
    {
        // Smoke test (2026-12-13): the viewer drew each `>` line of this note
        // (Keyboard Shortcuts, UI scale) as its own "Note" box.
        var lines = new[]
        {
            "Intro.",
            "> [!NOTE]",
            "> These work from **any** window, including the main render window, so you can",
            "> resize the dialogs without first clicking into one.",
            "",
            "After.",
        };
        var q = HelpQuote.Read(lines, 1, out int end);
        Assert.Equal(4, end);
        Assert.Equal("NOTE", q.Kind);
        Assert.Equal(new[] { "These work from **any** window, including the main render window, so you can resize the dialogs without first clicking into one." }, q.Paragraphs);
    }

    [Fact]
    public void Bare_quote_lines_split_paragraphs_and_list_items_keep_their_lines()
    {
        var lines = new[] { "> [!TIP] First line", "> continues.", ">", "> - one", "> - two", "> Last." };
        var q = HelpQuote.Read(lines, 0, out int end);
        Assert.Equal(lines.Length, end);
        Assert.Equal("TIP", q.Kind);
        Assert.Equal(new[] { "First line continues.", "\u2022 one", "\u2022 two", "Last." }, q.Paragraphs);

        var plain = HelpQuote.Read(new[] { "> Just a quote", "> on two lines" }, 0, out _);
        Assert.Null(plain.Kind);
        Assert.Single(plain.Paragraphs);
        Assert.False(HelpQuote.IsQuoteLine(">= 3 is prose"));
    }

    [Fact]
    public void Every_callout_in_the_docs_reads_as_one_quote_with_text()
    {
        var bad = new List<string>();
        foreach (var doc in s_corpus.Value.Docs)
        {
            var lines = doc.Markdown.Replace("\r\n", "\n").Split('\n');
            bool fence = false;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal)) { fence = !fence; continue; }
                if (fence || !HelpQuote.IsQuoteLine(lines[i])) continue;
                var q = HelpQuote.Read(lines, i, out int end);
                if (q.Kind != null && q.Paragraphs.Count == 0) bad.Add($"{doc.DocId}:{i + 1} empty [!{q.Kind}]");
                i = end - 1;
            }
        }
        Assert.Empty(bad);
    }

    // ── CI ────────────────────────────────────────────────────────────────

    [Fact]
    public void Help_checks_run_in_ci()
    {
        string wf = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "workflows", "help-checks.yml"));
        Assert.Contains("Tools/DocSiteGen", wf);
        Assert.Contains("--check", wf);
        foreach (var suite in new[] { "HelpLinks2090Tests", "HelpPreservation2091Tests", "HelpCentre2092Tests",
                                      "ContextHelp2093Tests", "HelpContent2094Tests", "HelpChecks2095Tests" })
            Assert.Contains(suite, wf);

        // The citation guard covers the help pages (Bibliography links).
        string guard = File.ReadAllText(Path.Combine(RepoRoot(), "Tools", "CitationGuard", "citation_guard.py"));
        Assert.Matches(@"EXTS = \([^)]*""\.md""", guard);
        Assert.DoesNotMatch(@"SKIP_PREFIXES = \([^)]*""Docs", guard);
    }
}
