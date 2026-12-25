// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2092 (help uplift H3, epic #2089) — the Help Centre's model: the tree must
// reach every document, the History & people entries must land on real
// sections, search must rank what the reader typed first, and "In the app" /
// "Open in browser" must produce working keys and addresses.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FracturingFog.Batch;
using FracturingFog.Help;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class HelpCentre2092Tests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string DocsDir => Path.Combine(RepoRoot(), "Docs");

    // The same documents the app embeds: Docs/**/*.md (UI.Avalonia's
    // AvaloniaResource glob), without the generated site.
    private static List<KeyValuePair<string, string>> RawDocs()
        => Directory.EnumerateFiles(DocsDir, "*.md", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(DocsDir, p).Replace('\\', '/'))
            .Where(p => !p.StartsWith("site/", StringComparison.OrdinalIgnoreCase))
            .Select(p => new KeyValuePair<string, string>(p, File.ReadAllText(Path.Combine(DocsDir, p))))
            .ToList();

    private static readonly Lazy<HelpCorpus> s_corpus = new(() => HelpCorpus.Build(RawDocs(), page => page.Generated switch
    {
        HelpGenerated.BatchFlags => HelpGenerated.BatchFlagsMarkdown(),
        HelpGenerated.SystemInfo => HelpGenerated.SystemInfoMarkdown("=== CPU / OS ===\nLogical CPUs: 8"),
        _ => null,
    }));
    private static HelpCorpus Corpus => s_corpus.Value;
    private static IReadOnlyList<HelpNavNode> Nav => HelpNav.Build(Corpus);

    private static IEnumerable<HelpNavNode> All(IEnumerable<HelpNavNode> roots) => roots.SelectMany(r => r.SelfAndDescendants());

    [Fact]
    public void Tree_has_the_designed_groups_in_order()
    {
        Assert.Equal(new[]
        {
            HelpNav.StartHere, HelpNav.GuidesByTask, HelpNav.FractalLibrary, HelpNav.HistoryAndPeople,
            HelpNav.Reference, HelpNav.Technical, HelpNav.ReleaseNotes, HelpNav.AboutAndHardware,
        }, Nav.Select(n => n.Title));

        var start = Nav[0].Children;
        Assert.Equal("Welcome & first five minutes", start[0].Title);
        Assert.Equal("What's new", start[1].Title);
        Assert.Equal(HelpNav.NewestReleaseNotes(Corpus)!.DocId, start[1].DocId);

        var library = Nav[2].Children.Select(n => n.Label).ToList();
        Assert.Equal("Overview", library[0]);
        // #2094 added Tear Drop, Transcendental Julia, Precision Field, Julibrot Pair
        // (2D) and Coquaternion, Julibrot (3D). #2229 added Amazing Octahedron (3D).
        Assert.Contains("2D escape-time (18)", library);
        Assert.Contains("3D + 4D (11)", library);
        Assert.Contains("Scattering (13)", library);   // #2167 User System Volume

        var reference = Nav[4].Children.Select(n => n.Title).ToList();
        Assert.Contains("Keyboard Shortcuts", reference);
        Assert.Contains("Equation language", reference);
        Assert.Contains("Batch flags", reference);
        Assert.Contains(Nav[4].Children, n => n.DocId == "Resources-Bibliography.md");
    }

    [Fact]
    public void Tree_reaches_every_document_and_places_each_on_purpose()
    {
        var inTree = All(Nav).Where(n => n.DocId != null).Select(n => n.DocId!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = Corpus.Docs.Select(d => d.DocId).Where(id => !inTree.Contains(id)).ToList();
        Assert.True(missing.Count == 0, "Not in the Help Centre tree: " + string.Join(", ", missing));

        // "More guides" catches a doc no table places, so nothing is ever
        // unreachable; today every doc has a deliberate place.
        var more = All(Nav).FirstOrDefault(n => n.Title == HelpNav.MoreGuides);
        Assert.True(more == null, "Give these docs a place in HelpNav: " + string.Join(", ", more?.Children.Select(c => c.DocId) ?? Array.Empty<string>()));
    }

    [Fact]
    public void Every_tree_entry_opens_a_real_doc_and_section()
    {
        foreach (var n in All(Nav).Where(n => n.DocId != null))
        {
            var doc = Corpus.Find(n.DocId!);
            Assert.True(doc != null, $"'{n.Title}' opens missing doc {n.DocId}");
            if (n.Anchor != null)
                Assert.True(HelpLinks.ExtractAnchors(doc!.Markdown).Any(a => a.Slug == n.Anchor),
                    $"'{n.Title}' opens missing section {n.DocId}#{n.Anchor}");
        }
    }

    [Fact]
    public void History_and_people_keeps_the_bio_timeline_and_links()
    {
        var history = Nav.Single(n => n.Title == HelpNav.HistoryAndPeople);
        Assert.True(history.IsExpanded);
        Assert.Contains(history.Children, n => n.DocId == "Help/history/benoit-mandelbrot.md" && n.Anchor == null);
        Assert.Contains(history.Children, n => n.Title == "Historical timeline" && n.Anchor == "historical-timeline");
        Assert.Contains(history.Children, n => n.Title == "Links & further reading" && n.DocId == HelpNav.HomeDocId && n.Anchor == "links");
    }

    [Fact]
    public void Library_groups_follow_the_old_help_order()
    {
        var lib = Nav.Single(n => n.Title == HelpNav.FractalLibrary);
        var escape = lib.Children.Single(n => n.Title == "2D escape-time").Children.Select(n => n.Title).ToList();
        Assert.Equal(new[] { "Mandelbrot", "Julia", "Burning Ship", "Tricorn", "Multibrot", "Phoenix", "Newton", "Nova",
                             "Magnet 1", "Magnet 2", "Glynn", "Halley", "Secant", "Spider",
                             // #2094: the types that had no page, after the old help's order.
                             "Tear Drop", "Transcendental Julia", "Precision Field", "Julibrot Pair" }, escape);
        var threeD = lib.Children.Single(n => n.Title == "3D + 4D").Children.Select(n => n.Title).ToList();
        Assert.Equal("Mandelbulb", threeD[0]);
        Assert.Equal("Mandelbox", threeD[1]);
        Assert.Equal(2, HelpPages.Get("library/3d-4d/mandelbox").Order);
        Assert.Equal(HelpPages.NoOrder, HelpPages.Get("about").Order);
    }

    [Fact]
    public void Breadcrumb_is_the_tree_path()
    {
        var paths = HelpNav.Paths(Nav);
        Assert.Equal("Fractal library › 3D + 4D › Mandelbox", HelpNav.Breadcrumb(paths["Help/library/3d-4d/mandelbox.md"]));
        // A section entry (Historical timeline) is not Mandelbrot's path.
        Assert.Equal("Fractal library › 2D escape-time › Mandelbrot", HelpNav.Breadcrumb(paths["Help/library/2d-escape-time/mandelbrot.md"]));
    }

    private static HelpSearchIndex Index => HelpSearchIndex.Build(Corpus, Nav);

    [Fact]
    public void Search_puts_the_page_title_first()
    {
        var hits = Index.Search("mandelbox");
        Assert.NotEmpty(hits);
        Assert.Equal("Mandelbox", hits[0].Title);
        Assert.Equal("Help/library/3d-4d/mandelbox.md", hits[0].DocId);
        Assert.Null(hits[0].Anchor);
        Assert.Equal("Fractal library › 3D + 4D", hits[0].Breadcrumb);
    }

    [Fact]
    public void Search_finds_old_names_headings_and_prefixes()
    {
        // Older constant name (front-matter alias).
        Assert.Equal("Help/library/3d-4d/mandelbox.md", Index.Search("MathMandelboxText")[0].DocId);

        // A heading, with the page it is on as its breadcrumb.
        var timeline = Index.Search("historical timeline");
        Assert.Contains(timeline, h => h.DocId == "Help/library/2d-escape-time/mandelbrot.md" && h.Anchor == "historical-timeline"
                                       && h.Kind == HelpSearchKind.Heading && h.Breadcrumb.EndsWith("Mandelbrot", StringComparison.Ordinal));

        // Every word must match; the last may be a prefix.
        var mandel = Index.Search("mandelb").Where(h => h.Kind == HelpSearchKind.Title).Select(h => h.Title).ToList();
        Assert.Contains("Mandelbrot", mandel);
        Assert.Contains("Mandelbulb", mandel);
        Assert.Contains("Mandelbox", mandel);
        Assert.Empty(Index.Search("mandelbox zzqqx"));
        Assert.Empty(Index.Search("   "));
        Assert.True(Index.Search("the", max: 5).Count <= 5);
    }

    [Fact]
    public void Batch_flags_page_lists_every_catalog_flag()
    {
        var page = Corpus.Find("Help/reference/batch-flags.md");
        Assert.NotNull(page);
        var headings = HelpLinks.ExtractAnchors(page!.Markdown).Where(a => a.Level == 3).Select(a => a.Title).ToHashSet();
        foreach (var spec in BatchFlagCatalog.All.Where(s => s.LightNumber <= 1))
        {
            string shown = spec.LightNumber > 0 ? spec.Name.Replace("--light1-", "--lightN-", StringComparison.Ordinal) : spec.Name;
            Assert.Contains(shown, headings);
        }
        var hit = Index.Search("--fractal").First(h => h.Kind == HelpSearchKind.Heading);
        Assert.Equal("Help/reference/batch-flags.md", hit.DocId);
        Assert.StartsWith("Reference › Batch flags", hit.Breadcrumb);
    }

    [Fact]
    public void Hardware_page_carries_the_live_report()
    {
        var page = Corpus.Find("Help/hardware.md")!;
        Assert.Equal(HelpGenerated.SystemInfo, page.Page!.Generated);
        Assert.Contains("## This computer", page.Markdown);
        Assert.Contains("Logical CPUs: 8", page.Markdown);
    }

    [Fact]
    public void In_the_app_actions_come_from_front_matter()
    {
        var actions = HelpAppActions.ForPage(HelpPages.Get("library/3d-4d/mandelbox"));
        Assert.Equal(new[] { "type/Mandelbox", "params" }, actions.Select(a => a.Key));
        Assert.Equal("Switch to Mandelbox", actions[0].Label);
        Assert.Equal("Open its Params", actions[1].Label);
        Assert.Empty(HelpAppActions.ForPage(HelpPages.Get("about")));
        Assert.Contains(HelpAppActions.ForPage(HelpPages.Get("guide/theme-editor")), a => a.Key == "theme-editor");

        foreach (var p in HelpPages.All)
        {
            foreach (var a in p.Actions) Assert.True(HelpAppActions.IsKnown(a), $"{p.Id}: unknown action '{a}'");
            foreach (var t in p.Types) Assert.True(Enum.TryParse<FractalType>(t, out _), $"{p.Id}: unknown type '{t}'");
        }

        Assert.Equal("relief-3d", HelpAppActions.FromHref("app:relief-3d"));
        Assert.Null(HelpAppActions.FromHref("User/Relief3D-Guide.md"));
        Assert.False(HelpAppActions.IsKnown("type/"));
        Assert.False(HelpAppActions.IsKnown("launch-missiles"));
    }

    [Fact]
    public void Open_in_browser_maps_page_and_section_to_the_site()
    {
        Assert.Equal("https://example.org/docs/Help/about.html#links",
            HelpSite.PageUrl("Help/about.md", "links", "https://example.org/docs/"));
        string local = HelpSite.PageUrl("User/Capture-Guide.md", null, Path.Combine(Path.GetTempPath(), "site"));
        Assert.StartsWith("file:///", local);
        Assert.EndsWith("/site/User/Capture-Guide.html", local);
        // No site: the Markdown on GitHub.
        Assert.Equal(HelpLinks.RepoUrl("Docs/Help/about.md", fragment: "links"), HelpSite.PageUrl("Help/about.md", "links", null));

        Assert.Equal("https://example.org/help/", HelpSite.FindSiteRoot(Path.GetTempPath(), _ => "https://example.org/help/"));
        string root = Path.Combine(Path.GetTempPath(), "ff2092-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Docs", "site"));
            File.WriteAllText(Path.Combine(root, "Docs", "site", "index.html"), "<html></html>");
            string deep = Directory.CreateDirectory(Path.Combine(root, "bin", "Debug")).FullName;
            Assert.Equal(Path.Combine(root, "Docs", "site"), HelpSite.FindSiteRoot(deep, _ => null));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Dock_goes_beside_the_main_window_not_over_it()
    {
        var work = new HelpRect(0, 0, 2560, 1400);
        // Room on the right: flush against the main window's right edge, full height.
        var right = HelpDockPlacement.Place(new HelpRect(100, 50, 1600, 900), work, 640, 360);
        Assert.Equal(HelpDockSide.Right, right.Side);
        Assert.Equal(new HelpRect(1700, 50, 640, 900), right.Rect);
        // Less room than wanted but enough: shrinks to fit the screen.
        var tight = HelpDockPlacement.Place(new HelpRect(100, 50, 2000, 900), work, 640, 360);
        Assert.Equal(new HelpRect(2100, 50, 460, 900), tight.Rect);
        // No room on the right: the left side instead.
        var left = HelpDockPlacement.Place(new HelpRect(900, 0, 1660, 1400), work, 640, 360);
        Assert.Equal(HelpDockSide.Left, left.Side);
        Assert.Equal(new HelpRect(260, 0, 640, 1400), left.Rect);
        // Main window fills the screen: only then over its right edge.
        var over = HelpDockPlacement.Place(work, work, 640, 360);
        Assert.Equal(HelpDockSide.Over, over.Side);
        Assert.Equal(new HelpRect(1920, 0, 640, 1400), over.Rect);
        // Height stays on the screen.
        var clipped = HelpDockPlacement.Place(new HelpRect(100, -20, 1000, 1500), work, 640, 360);
        Assert.Equal(0, clipped.Rect.Y);
        Assert.Equal(1400, clipped.Rect.Height);
    }
}
