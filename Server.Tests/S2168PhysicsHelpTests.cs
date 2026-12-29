// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2168 — Physics DSL P10: help for the Physics Lab.
//
//  - Every Help.Topic set in C# (Help.SetTopic(control, "key") or a HelpTopic constant) anywhere in
//    the Avalonia UI resolves to a real page: the #2093 view check reads .axaml only, and the Physics
//    Lab builds its controls in code.
//  - The Lab's panes and each Inspector section carry a topic, and each section opens its own page.
//  - The badge help keeps its honesty notes.
// The tagged system samples are checked by DocsSystemSamplesTests.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FracturingFog.Help;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2168PhysicsHelpTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static readonly Lazy<HelpContextMap> s_map = new(() =>
        HelpContextMap.Build(HelpSiteMap.LoadFolder(Path.Combine(RepoRoot(), "Docs"))));

    private static readonly Regex SetTopicLiteral = new(@"Help\.SetTopic\(\s*[^,()]+,\s*""(?<t>[^""]+)""\s*\)", RegexOptions.Compiled);
    private static readonly Regex TopicConst = new(@"\bconst\s+string\s+\w*HelpTopic\s*=\s*""(?<t>[^""]+)""", RegexOptions.Compiled);
    // A key handed to a helper that sets it (UserSystemSectionsView.Section(..., "physics.section.params")).
    private static readonly Regex PhysicsTopicArg = new(@",\s*""(?<t>(?:physics|equation)\.[a-z0-9.-]+)""\s*\)", RegexOptions.Compiled);

    private static IEnumerable<string> UiCsFiles()
        => Directory.EnumerateFiles(Path.Combine(RepoRoot(), "UI.Avalonia"), "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    [Fact]
    public void Every_Help_Topic_Set_In_Code_Opens_A_Real_Page()
    {
        var bad = new List<string>();
        int n = 0;
        foreach (var file in UiCsFiles())
        {
            string src = File.ReadAllText(file);
            foreach (Match m in SetTopicLiteral.Matches(src).Concat(TopicConst.Matches(src)).Concat(PhysicsTopicArg.Matches(src)))
            {
                n++;
                string t = m.Groups["t"].Value;
                if (t.StartsWith("type.current", StringComparison.Ordinal)) t = "type.Mandelbrot" + t["type.current".Length..];
                if (s_map.Value.Resolve(t) == null) bad.Add($"{Path.GetFileName(file)}: {m.Groups["t"].Value}");
            }
        }
        Assert.True(n >= 11, $"only {n} topics set in code found");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Theory]
    [InlineData("physics.section.params", "Help/authoring/physics-lab/params.md")]
    [InlineData("physics.section.launch", "Help/authoring/physics-lab/launch.md")]
    [InlineData("physics.section.outcomes", "Help/authoring/physics-lab/outcomes.md")]
    [InlineData("physics.section.colouring", "Help/authoring/physics-lab/colouring.md")]
    [InlineData("physics.section.integrator", "Help/authoring/physics-lab/integrator.md")]
    [InlineData("physics.language", "Help/reference/system-language.md")]
    [InlineData("physics.symbols", "Help/authoring/physics-lab.md")]
    [InlineData("physics.problems", "Help/authoring/physics-lab.md")]
    [InlineData("physics.inspector", "Help/authoring/physics-lab.md")]
    [InlineData("physics.badges", "Help/authoring/physics-lab.md")]
    [InlineData("form.physics-lab", "Help/authoring/physics-lab.md")]
    public void Each_Physics_Lab_Topic_Opens_Its_Page(string topic, string doc)
    {
        var target = s_map.Value.Resolve(topic);
        Assert.True(target != null, $"{topic} opens nothing");
        Assert.Equal(doc, target!.DocId);
    }

    [Fact]
    public void The_Lab_Panes_And_Every_Inspector_Section_Carry_A_Topic()
    {
        string R(params string[] p) => File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(p).ToArray()));
        string sections = R("UI.Avalonia", "Views", "UserSystemSectionsView.cs");
        foreach (var s in new[] { "Params", "Launch", "Outcomes", "Colouring", "Integrator" })
            Assert.Matches($@"Section\(""{s}"",[^\n]*""physics\.section\.{s.ToLowerInvariant()}""\)", sections);
        Assert.Contains("SetTopic(card, helpTopic)", R("UI.Avalonia", "Controls", "SectionsPanel.cs"));   // shared since #2492
        string lab = R("UI.Avalonia", "Views", "PhysicsLabView.cs");
        foreach (var (control, topic) in new[] { ("_shell.Editor", "physics.language"), ("symbols", "physics.symbols"),
                                                 ("_shell.ProblemsPane", "physics.problems"), ("_inspector", "physics.inspector"),
                                                 ("this", "form.physics-lab") })
            Assert.Contains($"SetTopic({control}, \"{topic}\")", lab);
    }

    [Fact]
    public void The_Badge_Help_Says_What_The_Badges_Do_Not_Tell_You()
    {
        string page = File.ReadAllText(Path.Combine(RepoRoot(), "Docs", "Help", "authoring", "physics-lab.md"));
        Assert.Contains("What the badges do not tell you", page);
        foreach (var s in new[] { "A numeric test, not a proof", "64 sample states", "Driven only means an equation reads",
                                  "not mean FF's numbers were checked against experiment", "start and its\n          end",
                                  "does not say the basins are right", "Parity probe" })
            Assert.Contains(s, page.Replace("\r\n", "\n"));
    }
}
