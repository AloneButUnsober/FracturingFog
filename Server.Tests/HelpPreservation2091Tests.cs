// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2091 (help uplift H2, epic #2089) — the help text moved from 68 C# string
// constants (HelpTextBundle.cs) to Markdown pages under Docs/Help/. Hard rule
// of the epic: nothing historical or informational is removed. These tests
// hold that line: every section the old constants held is listed in
// Docs/Help/_ledger.json with its new page#anchor, and every paragraph of it
// must still be found in that section (HelpPreservation hashes normalised
// words, so reformatting passes and deletion fails).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using FracturingFog.Help;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class HelpPreservation2091Tests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string DocsDir => Path.Combine(RepoRoot(), "Docs");
    private static string HelpDir => Path.Combine(DocsDir, "Help");

    private sealed record Block(int N, string H);
    private sealed record Row(string Constant, string Section, int Level, string Target, List<Block> Blocks, string Note);

    private static List<Row> Ledger()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(HelpDir, "_ledger.json")));
        return doc.RootElement.GetProperty("rows").EnumerateArray().Select(r => new Row(
            r.GetProperty("constant").GetString()!,
            r.GetProperty("section").GetString()!,
            r.GetProperty("level").GetInt32(),
            r.GetProperty("target").GetString()!,
            r.GetProperty("blocks").EnumerateArray().Select(b => new Block(b.GetProperty("n").GetInt32(), b.GetProperty("h").GetString()!)).ToList(),
            r.GetProperty("note").GetString() ?? "")).ToList();
    }

    private static string PageBody(string docId)
        => HelpLinks.StripFrontMatter(File.ReadAllText(Path.Combine(DocsDir, docId.Replace('/', Path.DirectorySeparatorChar))));

    private static List<string> PageFiles()
        => Directory.EnumerateFiles(HelpDir, "*.md", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(HelpDir, p).Replace('\\', '/'))
            .Where(p => !Path.GetFileName(p).StartsWith('_'))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

    // ── The ledger ──────────────────────────────────────────────────────────

    [Fact]
    public void Every_ledger_section_is_still_in_its_target()
    {
        var failures = new List<string>();
        var bodies = new Dictionary<string, string>(StringComparer.Ordinal);
        var rows = Ledger();
        Assert.True(rows.Count >= 400, $"ledger has only {rows.Count} rows");
        foreach (var row in rows)
        {
            int hash = row.Target.IndexOf('#');
            string docId = row.Target[..hash], anchor = row.Target[(hash + 1)..];
            string file = Path.Combine(DocsDir, docId.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(file)) { failures.Add($"{row.Constant} '{row.Section}': no page {docId}"); continue; }
            if (!bodies.TryGetValue(docId, out var body)) bodies[docId] = body = PageBody(docId);
            string? section = HelpPreservation.SectionText(body, anchor);
            if (section == null) { failures.Add($"{row.Constant} '{row.Section}': {docId} has no heading #{anchor}"); continue; }
            var index = new HelpPreservation.SectionIndex(section);
            for (int i = 0; i < row.Blocks.Count; i++)
                if (!index.Contains(row.Blocks[i].N, row.Blocks[i].H))
                    failures.Add($"{row.Constant} '{row.Section}': paragraph {i + 1} ({row.Blocks[i].N} words) is no longer in {row.Target}");
        }
        Assert.True(failures.Count == 0,
            "Help text listed in Docs/Help/_ledger.json went missing (historical / informational help is never removed; " +
            "a deliberate rewording updates the ledger row and says why in its note):\n" + string.Join("\n", failures));
    }

    [Fact]
    public void Ledger_covers_every_legacy_constant_and_the_named_history()
    {
        var rows = Ledger();
        var constants = typeof(HelpTextBundle).GetProperties(BindingFlags.Public | BindingFlags.Static).Select(p => p.Name).ToList();
        Assert.Equal(69, constants.Count);   // 68 tab texts + EquationGrammarText
        foreach (var c in constants)
            Assert.Contains(rows, r => r.Constant == c);
        Assert.Contains(rows, r => r.Constant == "MathMandelbrotText" && r.Section == "Historical Timeline" && r.Blocks.Count > 0);
        Assert.Contains(rows, r => r.Constant == "MathNewtonText" && r.Section == "Historical Notes" && r.Blocks.Count > 0);
        Assert.Contains(rows, r => r.Constant == "MathLogisticText" && r.Section == "References" && r.Blocks.Count > 0);
        Assert.True(rows.Count(r => r.Constant == "BioText" && r.Blocks.Count > 0) >= 1);
        Assert.True(rows.Count(r => r.Level == 2) >= 297, "every === section === of the old constants has a row");
    }

    /// <summary>The check must catch a deletion — not just pass. Drop one line
    /// of the Mandelbrot timeline in memory and its paragraph must go missing.</summary>
    [Fact]
    public void Deleting_a_history_line_is_caught()
    {
        var row = Ledger().Single(r => r.Constant == "MathMandelbrotText" && r.Section == "Historical Timeline");
        string docId = row.Target[..row.Target.IndexOf('#')], anchor = row.Target[(row.Target.IndexOf('#') + 1)..];
        string body = PageBody(docId);
        var intact = new HelpPreservation.SectionIndex(HelpPreservation.SectionText(body, anchor)!);
        Assert.All(row.Blocks, b => Assert.True(intact.Contains(b.N, b.H)));

        string line = body.Replace("\r\n", "\n").Split('\n').First(l => l.Contains("Shishikura"));
        string cut = body.Replace(line + "\n", "").Replace(line + "\r\n", "");
        Assert.NotEqual(body, cut);
        var damaged = new HelpPreservation.SectionIndex(HelpPreservation.SectionText(cut, anchor)!);
        Assert.Contains(row.Blocks, b => !damaged.Contains(b.N, b.H));

        // Reformatting alone (re-wrapping a paragraph, a fence moved) still passes.
        string rewrapped = body.Replace("\n         ", " ");
        var reflowed = new HelpPreservation.SectionIndex(HelpPreservation.SectionText(rewrapped, anchor)!);
        Assert.All(row.Blocks, b => Assert.True(reflowed.Contains(b.N, b.H)));
    }

    // ── The pages ───────────────────────────────────────────────────────────

    [Fact]
    public void Every_page_has_valid_front_matter_and_is_embedded()
    {
        var types = new HashSet<string>(Enum.GetNames<FractalType>(), StringComparer.Ordinal);
        var files = PageFiles();
        Assert.True(files.Count >= 69, $"only {files.Count} help pages");
        var failures = new List<string>();
        foreach (var rel in files)
        {
            string raw = File.ReadAllText(Path.Combine(HelpDir, rel.Replace('/', Path.DirectorySeparatorChar)));
            var fields = HelpPages.ReadFrontMatter(raw, out string body);
            var page = HelpPages.Parse(rel[..^3], raw);
            string id = rel[..^3];
            foreach (var key in new[] { "id", "title", "aliases", "category", "contexts", "related", "types" })
                if (!fields.ContainsKey(key)) failures.Add($"{rel}: front matter has no '{key}'");
            if (page.Id != id) failures.Add($"{rel}: id '{page.Id}' is not its path '{id}'");
            if (string.IsNullOrWhiteSpace(page.Title)) failures.Add($"{rel}: empty title");
            if (!body.StartsWith("# " + page.Title + "\n", StringComparison.Ordinal)) failures.Add($"{rel}: body does not open with '# {page.Title}'");
            foreach (var t in page.Types)
                if (!types.Contains(t)) failures.Add($"{rel}: '{t}' is not a FractalType");
            foreach (var r in page.Related)
                if (!File.Exists(Path.Combine(DocsDir, r.Replace('/', Path.DirectorySeparatorChar)))) failures.Add($"{rel}: related '{r}' is not a doc under Docs/");
            var embedded = HelpPages.Find(id);
            if (embedded == null) failures.Add($"{rel}: not embedded in FracturingFog.Abstractions");
            else if (embedded.Markdown.Replace("\r\n", "\n") != body) failures.Add($"{rel}: embedded copy differs from the file (stale build?)");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
        Assert.Equal(files.Count, HelpPages.All.Count);
    }

    [Fact]
    public void Aliases_find_the_old_constants_pages()
    {
        Assert.Equal("library/2d-escape-time/mandelbrot", HelpPages.Find("MathMandelbrotText")!.Id);
        Assert.Equal("history/benoit-mandelbrot", HelpPages.Find("BioText")!.Id);
        Assert.Equal("reference/equation-grammar", HelpPages.Find("EquationGrammarText")!.Id);
        Assert.Equal("library/2d-escape-time/mandelbrot", HelpPages.Find("mandelbrot")!.Id);   // title alias, any case
        Assert.Null(HelpPages.Find("NoSuchPage"));
        Assert.Throws<InvalidOperationException>(() => HelpPages.Get("NoSuchPage"));
    }

    [Fact]
    public void Equation_language_lives_once_and_the_editors_link_it()
    {
        const string marker = "One language for the User Equation editor";
        var holders = PageFiles().Where(rel => File.ReadAllText(Path.Combine(HelpDir, rel.Replace('/', Path.DirectorySeparatorChar))).Contains(marker)).ToList();
        Assert.Equal(new[] { "reference/equation-grammar.md" }, holders);
        foreach (var id in new[] { "library/authoring/user-equation", "library/authoring/user-bulb-3d", "library/authoring/sandbox" })
        {
            var p = HelpPages.Get(id);
            Assert.Contains("](../../reference/equation-grammar.md)", p.Markdown);
            Assert.Contains("Help/reference/equation-grammar.md", p.Related);
        }
        Assert.Contains(marker, HelpTextBundle.EquationGrammarText);
    }

    [Fact]
    public void About_links_come_from_the_about_page()
    {
        var links = HelpPages.Links("about", "Links");
        Assert.Equal(9, links.Count);
        Assert.Equal(new[]
        {
            "https://en.wikipedia.org/wiki/Mandelbrot_set",
            "https://en.wikipedia.org/wiki/Benoit_Mandelbrot",
            "https://www.skytopia.com/project/fractal/2mandelbulb.html",
            "https://www.fractalforums.com/announcements-and-news/superfractalthing-arbitrary-precision-mandelbrot-set-rendering-in-java/",
            "https://avaloniaui.net",
            "https://github.com/amerkoleci/Vortice.Windows",
            "https://ffmpeg.org",
            "https://www.ilgpu.net",
            "https://en.wikipedia.org/wiki/FFV1",
        }, links.Select(l => l.Url));
        Assert.Equal("Mandelbrot set (Wikipedia)", links[0].Label);
    }

    // ── Rendering for the legacy window ────────────────────────────────────

    [Fact]
    public void Plain_text_keeps_the_windows_form()
    {
        string md = "# Title\n\nIntro line.\n\n## Section\n\n- a bullet that is long enough to wrap past the seventy column limit of the window text\n* dash item\n\n### Sub\n\n```text\n  aligned   column\n```\n\nSee [Equation language](../reference/equation-grammar.md) and [FF](https://example.org).\n";
        string plain = HelpPages.ToPlainText(md);
        Assert.Equal(
            "Intro line.\n\n=== Section ===\n\n" +
            "• a bullet that is long enough to wrap past the seventy column limit\n  of the window text\n" +
            "- dash item\n\n--- Sub ---\n\n  aligned   column\n\n" +
            "See Equation language and FF (https://example.org).\n", plain);
        Assert.All(plain.Split('\n'), l => Assert.True(l.Length <= HelpPages.PlainWrap, l));
    }

    [Fact]
    public void Plain_text_of_every_page_keeps_its_ledger_words()
    {
        // The window form must not lose words either: every ledger paragraph
        // of a constant is found somewhere in that constant's plain text.
        var rows = Ledger();
        var failures = new List<string>();
        foreach (var prop in typeof(HelpTextBundle).GetProperties(BindingFlags.Public | BindingFlags.Static))
        {
            var index = new HelpPreservation.SectionIndex((string)prop.GetValue(null)!);
            // #2226: a section merged into the user guide that covers the same
            // topic is preserved there (its row targets the guide, and
            // Every_ledger_section_is_still_in_its_target checks it); only rows
            // still on a Help page belong to the constant's own text.
            foreach (var row in rows.Where(r => r.Constant == prop.Name && r.Target.StartsWith("Help/", StringComparison.Ordinal)))
                for (int i = 0; i < row.Blocks.Count; i++)
                    if (!index.Contains(row.Blocks[i].N, row.Blocks[i].H))
                        failures.Add($"{prop.Name} '{row.Section}' paragraph {i + 1}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void Front_matter_is_stripped_and_plain_docs_pass_through()
    {
        const string page = "---\nid: x\ntitle: X\n---\n\n# X\n\nBody\n";
        Assert.Equal("# X\n\nBody\n", HelpLinks.StripFrontMatter(page));
        Assert.Equal("# X\r\n\r\nBody\r\n".Replace("\r\n", "\n"), HelpLinks.StripFrontMatter(page.Replace("\n", "\r\n")));
        const string plainDoc = "# Guide\n\n---\n\ntext\n";
        Assert.Same(plainDoc, HelpLinks.StripFrontMatter(plainDoc));
        var fields = HelpPages.ReadFrontMatter(page, out _);
        Assert.Equal("X", fields["title"]);
        Assert.Equal(new[] { "a", "b c" }, HelpPages.ParseList("[a, b c]"));
    }
}
