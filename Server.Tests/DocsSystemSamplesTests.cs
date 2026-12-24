// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2168 — every system sample in the docs parses and compiles with the system language
// (RealSystem), so a reader who pastes one into the Physics Lab gets a system, not an error.
// The DocsEquationSamplesTests precedent (#1090), for User System text:
//
//   Docs (*.md):  ```system   — the block is ONE whole system
//
// A minimum count keeps the test from passing vacuously if the tag is renamed.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FracturingFog.Models;
using FracturingFog.Scattering;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class DocsSystemSamplesTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    /// <summary>(where, text) for every ```system block in the repo's Markdown.</summary>
    public static IEnumerable<(string Where, string Text)> DocSamples()
    {
        string root = RepoRoot();
        foreach (string file in Directory.GetFiles(Path.Combine(root, "Docs"), "*.md", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}site{Path.DirectorySeparatorChar}")))
        {
            string rel = Path.GetRelativePath(root, file);
            var lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!Regex.IsMatch(lines[i], @"^\s*```system\s*$")) continue;
                int start = i + 1, j = start;
                while (j < lines.Length && !Regex.IsMatch(lines[j], @"^\s*```\s*$")) j++;
                yield return ($"{rel}:{start}", string.Join("\n", lines[start..j]));
                i = j;
            }
        }
    }

    [Fact]
    public void Every_Tagged_System_Sample_In_The_Docs_Parses_And_Compiles()
    {
        var samples = DocSamples().ToList();
        Assert.True(samples.Count >= 10, $"only {samples.Count} ```system samples found");
        var bad = new List<string>();
        foreach (var (where, text) in samples)
        {
            if (!RealSystem.TryParse(text, out _, out var error)) { bad.Add($"{where}: {error}"); continue; }
            // Then the engine's compile, as a render does: the equations, rules, inits and energy line.
            if (UserSystemModel.For(text).Error is { } compile) bad.Add($"{where}: {compile}");
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void The_Language_Reference_Covers_Every_Statement_Keyword()
    {
        // Every statement keyword of the parser is shown in a sample on the reference page
        // (the list is typed here, from the language's statements, not read from the parser).
        string page = File.ReadAllText(Path.Combine(RepoRoot(), "Docs", "Help", "reference", "system-language.md"));
        string samples = string.Join("\n", DocSamples().Where(s => s.Where.Contains("system-language.md")).Select(s => s.Text));
        foreach (string kw in new[] { "state", "param", "let", "energy", "invariant", "monitor", "exit", "classify", "launch", "init", "forbid",
                                      "maxstep", "section every", "method verlet step", "method symplectic4 step", "potential", "hamiltonian", "attractor", "->", "+=", "d(" })
            Assert.True(samples.Contains(kw), $"no sample on the reference page uses '{kw}'");
        Assert.Contains("contexts: [physics.language]", page);
    }
}
