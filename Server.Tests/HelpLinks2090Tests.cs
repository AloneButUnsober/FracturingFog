// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2090 (Help H1): the shared slug / link routine behind the in-app help
// viewer and DocSiteGen, plus a link check over the whole Docs/ tree.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using FracturingFog.Help;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class HelpLinks2090Tests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    // ── Slugs ───────────────────────────────────────────────────────────────

    [Theory]
    // CalcGen-UserGuide headings with subscripts (₀) and em dashes (—): the
    // dash and subscript drop, the spaces either side stay as "--".
    [InlineData("11. Orbit controls — escape radius, z₀ seeding (Julia), convergence",
                "11-orbit-controls--escape-radius-z-seeding-julia-convergence")]
    [InlineData("11.2 z₀ seed — Julia sets and critical-point seeding (`z₀ seed`)",
                "112-z-seed--julia-sets-and-critical-point-seeding-z-seed")]
    [InlineData("11.3 Convergence bailout — Newton / Magnet / Nova (`Converge-if`)",
                "113-convergence-bailout--newton--magnet--nova-converge-if")]
    [InlineData("4. Mathematical grammar — how an equation is built",
                "4-mathematical-grammar--how-an-equation-is-built")]
    [InlineData("9. Holomorphic vs non-holomorphic — why it matters",
                "9-holomorphic-vs-non-holomorphic--why-it-matters")]
    [InlineData("12. Migrating C# equations to the DSL", "12-migrating-c-equations-to-the-dsl")]
    [InlineData("8. Structure: `let`, statement blocks, and conditionals",
                "8-structure-let-statement-blocks-and-conditionals")]
    [InlineData("10. Slideshow + Video", "10-slideshow--video")]
    public void Slugify_matches_the_docs_hand_written_anchors(string heading, string slug)
        => Assert.Equal(slug, HelpLinks.Slugify(heading));

    [Fact]
    public void ExtractAnchors_dedupes_and_reads_html_ids_but_skips_code()
    {
        const string md = "# Notes\n<a id=\"stable-id\"></a>\n## Notes\n```\n# not a heading\n```\n### Notes <a id=\"x\"></a>\n#nospace\n";
        var a = HelpLinks.ExtractAnchors(md);
        Assert.Equal(new[] { "notes", "stable-id", "notes-1", "notes-2", "x" }, a.Select(x => x.Slug).ToArray());
        Assert.Equal(0, a.Single(x => x.Slug == "stable-id").Level);
        Assert.Equal("Notes", a.Single(x => x.Slug == "notes-2").Title);
    }

    [Fact]
    public void FindAnchor_accepts_slug_id_or_heading_fragment()
    {
        var a = HelpLinks.ExtractAnchors("# Guide\n## 3. Lighting & shadows\n<a id=\"bib-x\"></a>\n## 4. Export\n");
        Assert.Equal("3-lighting--shadows", HelpLinks.FindAnchor(a, "3-lighting--shadows")!.Slug);
        Assert.Equal("3-lighting--shadows", HelpLinks.FindAnchor(a, "#3-lighting--shadows")!.Slug);
        Assert.Equal("bib-x", HelpLinks.FindAnchor(a, "bib-x")!.Slug);
        Assert.Equal("4-export", HelpLinks.FindAnchor(a, "export")!.Slug);   // "?" button convention
        Assert.Equal("3-lighting--shadows", HelpLinks.FindAnchor(a, "Lighting")!.Slug);
        Assert.Null(HelpLinks.FindAnchor(a, "nothing here"));
        Assert.Null(HelpLinks.FindAnchor(a, null));
    }

    // ── Link resolution ─────────────────────────────────────────────────────

    private static readonly string[] Docs =
    {
        "User/Avalonia-UserGuide.md", "User/CalcGen-UserGuide.md",
        "Technical/Architecture-Overview.md", "Resources-Bibliography.md",
    };

    private static ResolvedHelpLink R(string from, string href)
        => HelpLinks.Resolve(from, href, d => Docs.Contains(d, StringComparer.OrdinalIgnoreCase), Docs);

    [Fact]
    public void Doc_link_in_the_wrong_folder_falls_back_by_file_name()
    {
        var l = R("User/Avalonia-UserGuide.md", "Architecture-Overview.md#layers");
        Assert.Equal(HelpLinkKind.Doc, l.Kind);
        Assert.Equal("Technical/Architecture-Overview.md", l.Target);
        Assert.Equal("layers", l.Fragment);
        Assert.True(l.ViaFallback);

        var direct = R("Technical/Architecture-Overview.md", "../User/CalcGen-UserGuide.md");
        Assert.Equal("User/CalcGen-UserGuide.md", direct.Target);
        Assert.False(direct.ViaFallback);
    }

    [Fact]
    public void Source_and_out_of_tree_links_go_to_github()
    {
        var cs = R("User/Avalonia-UserGuide.md", "../../Server/Tls/CertRole.cs");
        Assert.Equal(HelpLinkKind.RepoFile, cs.Kind);
        Assert.Equal("Server/Tls/CertRole.cs", cs.Target);
        Assert.Equal(HelpLinks.RepoBlobBase + "Server/Tls/CertRole.cs", HelpLinks.RepoUrl(cs.Target, cs.Line, cs.Fragment));

        var line = R("Technical/Architecture-Overview.md", "../../Engine/Foo.cs:253");
        Assert.Equal("Engine/Foo.cs", line.Target);
        Assert.Equal(253, line.Line);
        Assert.EndsWith("Engine/Foo.cs#L253", HelpLinks.RepoUrl(line.Target, line.Line, line.Fragment));

        var features = R("User/Avalonia-UserGuide.md", "../../FEATURES.md");
        Assert.Equal(HelpLinkKind.RepoFile, features.Kind);
        Assert.Equal("FEATURES.md", features.Target);

        var contrib = R("Resources-Bibliography.md", "../CONTRIBUTING.md#source-citation-contract");
        Assert.Equal(HelpLinkKind.RepoFile, contrib.Kind);
        Assert.EndsWith("CONTRIBUTING.md#source-citation-contract",
            HelpLinks.RepoUrl(contrib.Target, contrib.Line, contrib.Fragment));

        Assert.Equal(HelpLinkKind.External, R("User/Avalonia-UserGuide.md", "https://example.org/x").Kind);
        Assert.Equal(HelpLinkKind.Anchor, R("User/Avalonia-UserGuide.md", "#top").Kind);
        Assert.Equal(HelpLinkKind.None, R("User/Avalonia-UserGuide.md", "../../../outside.md").Kind);
    }

    // ── Link check over Docs/ ───────────────────────────────────────────────

    private static readonly Regex LinkRegex = new(@"(?<!!)\[[^\]]*\]\((?<href>[^)\s]+)(?:\s+""[^""]*"")?\)", RegexOptions.Compiled);
    private static readonly Regex CodeSpanRegex = new(@"`[^`]*`", RegexOptions.Compiled);

    [Fact]
    public void Every_doc_link_and_anchor_resolves()
    {
        string root = RepoRoot();
        string docsDir = Path.Combine(root, "Docs");
        var docs = Directory.EnumerateFiles(docsDir, "*.md", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(docsDir, p).Replace('\\', '/'))
            .Where(p => !p.StartsWith("site/", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var docSet = new HashSet<string>(docs, StringComparer.OrdinalIgnoreCase);
        var text = docs.ToDictionary(d => d, d => File.ReadAllText(Path.Combine(docsDir, d)), StringComparer.OrdinalIgnoreCase);
        var anchors = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> AnchorsOf(string d)
        {
            if (!anchors.TryGetValue(d, out var set))
                anchors[d] = set = new HashSet<string>(HelpLinks.ExtractAnchors(text[d]).Select(a => a.Slug), StringComparer.Ordinal);
            return set;
        }

        var failures = new List<string>();
        foreach (var doc in docs)
        {
            var lines = text[doc].Replace("\r\n", "\n").Split('\n');
            bool fence = false;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal)) { fence = !fence; continue; }
                if (fence) continue;
                string line = CodeSpanRegex.Replace(lines[i], "");
                foreach (Match m in LinkRegex.Matches(line))
                {
                    string href = m.Groups["href"].Value;
                    var l = HelpLinks.Resolve(doc, href, docSet.Contains, docs);
                    string where = $"{doc}:{i + 1} ({href})";
                    switch (l.Kind)
                    {
                        case HelpLinkKind.None:
                            failures.Add($"{where}: unusable link");
                            break;
                        case HelpLinkKind.Anchor:
                            if (!AnchorsOf(doc).Contains(l.Fragment ?? ""))
                                failures.Add($"{where}: no heading or <a id> with that slug");
                            break;
                        case HelpLinkKind.Doc:
                            if (!docSet.Contains(l.Target)) failures.Add($"{where}: no such doc");
                            else if (!string.IsNullOrEmpty(l.Fragment) && !AnchorsOf(l.Target).Contains(l.Fragment))
                                failures.Add($"{where}: {l.Target} has no anchor '{l.Fragment}'");
                            break;
                        case HelpLinkKind.RepoFile:
                            string full = Path.Combine(root, l.Target.Replace('/', Path.DirectorySeparatorChar));
                            if (!File.Exists(full) && !Directory.Exists(full))
                                failures.Add($"{where}: repo path '{l.Target}' does not exist");
                            break;
                    }
                }
            }
        }
        Assert.True(failures.Count == 0, "Broken help links:\n" + string.Join("\n", failures));
    }
}
