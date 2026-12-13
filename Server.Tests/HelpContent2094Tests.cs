// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2094 (help uplift H5, epic #2089) — help content gaps. Every built-in type
// has a library page, the About page's type count is the catalog's, every
// Control Center card and every form opens help of its own, and the library
// pages credit their sources.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FracturingFog.Help;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class HelpContent2094Tests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string DocsDir => Path.Combine(RepoRoot(), "Docs");
    private static string ViewsDir => Path.Combine(RepoRoot(), "UI.Avalonia", "Views");

    private static readonly Lazy<HelpContextMap> s_map = new(() => HelpContextMap.Build(HelpCorpus.Build(
        Directory.EnumerateFiles(DocsDir, "*.md", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(DocsDir, p).Replace('\\', '/'))
            .Where(p => !p.StartsWith("site/", StringComparison.OrdinalIgnoreCase))
            .Select(p => new KeyValuePair<string, string>(p, File.ReadAllText(Path.Combine(DocsDir, p))))
            .ToList())));

    [Fact]
    public void Every_built_in_type_has_a_library_page()
    {
        var missing = FractalTypeCatalog.All
            .Where(e => s_map.Value.TypePage(e.Type.ToString()) == null)
            .Select(e => $"{e.Type} ({e.Label})")
            .ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void About_states_the_catalog_type_count()
    {
        string about = File.ReadAllText(Path.Combine(DocsDir, "Help", "about.md"));
        Assert.Contains($"{FractalTypeCatalog.All.Count} built-in fractal types", about);
        Assert.DoesNotContain("20+ fractal families", about);
    }

    [Fact]
    public void Every_control_center_card_has_its_own_help()
    {
        var bad = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(ViewsDir, "ControlCenterSections"), "*.axaml"))
        {
            string s = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(s, @"<Border\b[^>]*Classes=""group""[^>]*>"))
            {
                // A card titled by a binding is the type-specific one: it
                // inherits This fractal's type.current.
                var title = Regex.Match(s.Substring(m.Index + m.Length, Math.Min(600, s.Length - m.Index - m.Length)),
                                        @"<TextBlock\b[^>]*Classes=""section""[^>]*Text=""([^""]+)""");
                if (!title.Success || title.Groups[1].Value.StartsWith('{')) continue;
                if (!m.Value.Contains("Help.Topic")) bad.Add($"{Path.GetFileName(file)}: {title.Groups[1].Value}");
            }
        }
        Assert.Empty(bad);
    }

    // Views hosted inside another form inherit its topic (the Params family
    // forms sit in FractalParamsView); the rest are not forms.
    private static readonly HashSet<string> NoOwnTopic = new(StringComparer.OrdinalIgnoreCase)
    {
        "FloatingMenuView.axaml",   // retired, never edited
        "HelpViewerView.axaml",     // the help itself
        "SplashWindow.axaml",
    };

    [Fact]
    public void Every_form_root_has_a_topic()
    {
        var bad = new List<string>();
        foreach (var file in Directory.EnumerateFiles(ViewsDir, "*.axaml", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(ViewsDir, file).Replace('\\', '/');
            if (NoOwnTopic.Contains(Path.GetFileName(file)) || rel.StartsWith("ParamForms/", StringComparison.Ordinal)) continue;
            var root = Regex.Match(File.ReadAllText(file), @"<(?![?!])[A-Za-z][^>]*>", RegexOptions.Singleline);
            if (!root.Value.Contains("Help.Topic")) bad.Add(rel);
        }
        Assert.Empty(bad);
    }

    // Smoke test (2026-12-13): with sideways scrolling on the page, the page was
    // measured at infinite width, so nothing wrapped and docked help was
    // unreadable. Prose wraps at the window width; only code blocks scroll.
    [Fact]
    public void Help_page_wraps_and_only_code_blocks_scroll_sideways()
    {
        string view = File.ReadAllText(Path.Combine(ViewsDir, "HelpViewerView.axaml"));
        var scroller = Regex.Match(view, @"<ScrollViewer\s+x:Name=""Scroller""[^>]*>", RegexOptions.Singleline);
        Assert.True(scroller.Success);
        Assert.Contains(@"HorizontalScrollBarVisibility=""Disabled""", scroller.Value);

        string renderer = File.ReadAllText(Path.Combine(RepoRoot(), "UI.Avalonia", "ViewModels", "HelpViewerViewModel.cs"));
        int start = renderer.IndexOf("private static Control BuildCodeBlock", StringComparison.Ordinal);
        int end = renderer.IndexOf("private static Control BuildBullet", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        string code = renderer[start..end];
        Assert.Contains("new ScrollViewer", code);
        Assert.Contains("HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto", code);
    }

    [Theory]
    [InlineData("2d-escape-time/tear-drop.md")]
    [InlineData("2d-escape-time/transcendental-julia.md")]
    [InlineData("2d-escape-time/precision-field.md")]
    [InlineData("2d-escape-time/julibrot-pair.md")]
    [InlineData("histogram/lyapunov.md")]
    [InlineData("histogram/dual-buddhabrot.md")]
    [InlineData("procedural/acid-fog.md")]
    [InlineData("procedural/random-tiling.md")]
    [InlineData("procedural/indras-pearls.md")]
    [InlineData("3d-4d/coquaternion.md")]
    [InlineData("3d-4d/julibrot.md")]
    [InlineData("billiards/chaotic-billiard.md")]
    [InlineData("billiards/billiard-rays.md")]
    public void New_library_pages_follow_the_template_and_credit_sources(string page)
    {
        string text = File.ReadAllText(Path.Combine(DocsDir, "Help", "library", page));
        Assert.Contains("## Overview", text);
        Assert.Contains("## Sources", text);
        string sources = text[text.IndexOf("## Sources", StringComparison.Ordinal)..];
        Assert.Contains("Resources-Bibliography.md#", sources);
    }
}
