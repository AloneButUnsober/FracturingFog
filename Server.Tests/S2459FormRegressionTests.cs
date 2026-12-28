// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FracturingFog.Tools.FormRegression;
using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#2459: the layout baseline of the forms (Tools/FormRegression). The forms themselves are
/// drawn by the tool, not here.</summary>
public class S2459FormRegressionTests
{
    private static readonly ControlBox Save = new("Button#Save \"Save\"", 10, 20, 64, 32);
    private static readonly ControlBox Close = new("Button \"Close\" [2]", 80, 20.5, 70, 32);

    [Fact]
    public void A_written_layout_reads_back()
    {
        var odd = new ControlBox("TextBlock \"a | b, 3x4\"", -17, 0, 0.1, 1234.5);
        var forms = new Dictionary<string, List<ControlBox>> { ["one"] = [Save, odd], ["two"] = [Close], ["empty"] = [] };
        foreach (string eol in new[] { "\n", "\r\n" })
        {
            var back = FormLayout.Read(FormLayout.Write(forms).Replace("\n", eol));
            Assert.Equal(forms.Keys, back.Keys);
            foreach (string k in forms.Keys) Assert.Equal(forms[k], back[k]);
        }
    }

    [Fact]
    public void A_wider_control_is_named_before_the_one_it_moved()
    {
        var lines = FormLayout.Compare([Close, Save], [Close with { X = 96 }, Save with { W = 80 }]);
        Assert.Equal(["size: Button#Save \"Save\": 64x32 -> 80x32", "moved: Button \"Close\" [2]: 80,20.5 -> 96,20.5"], lines);
    }

    [Fact]
    public void Gone_and_new_controls_are_listed_and_long_lists_are_cut()
    {
        Assert.Equal(["gone: " + Save, "new: " + Close], FormLayout.Compare([Save], [Close]));
        var many = Enumerable.Range(0, 20).Select(i => Save with { Key = "Button " + i }).ToList();
        var lines = FormLayout.Compare(many, [], show: 3);
        Assert.Equal(4, lines.Count);
        Assert.Equal("gone: 17 more", lines[^1]);
    }

    [Fact]
    public void Only_rounding_is_not_a_change()
    {
        Assert.Empty(FormLayout.Compare([Save], [Save with { X = 10.04, W = 64.05 }]));
        Assert.Single(FormLayout.Compare([Save], [Save with { H = 33 }]));
    }

    [Fact]
    public void The_baseline_is_readable_and_holds_no_path_of_a_user()
    {
        string text = File.ReadAllText(Path.Combine(RepoRoot(), "Tools", "FormRegression", "layout.txt"));
        var forms = FormLayout.Read(text);
        Assert.True(forms.Count > 150, $"{forms.Count} forms");
        foreach (var (name, boxes) in forms)
        {
            Assert.True(boxes.Count > 0, name);
            Assert.Equal(boxes.Count, boxes.Select(b => b.Key).Distinct().Count());
        }
        Assert.DoesNotMatch(new Regex(@"[A-Za-z]:\\Users\\|/home/|/Users/"), text);
    }

    [Fact]
    public void The_tool_draws_with_the_Avalonia_version_of_the_app()
    {
        static string Version(string file, string package) =>
            Regex.Match(File.ReadAllText(Path.Combine(RepoRoot(), file)), $"Include=\"{Regex.Escape(package)}\" Version=\"([^\"]+)\"").Groups[1].Value;
        string app = Version("UI.Avalonia/FracturingFog.UI.Avalonia.csproj", "Avalonia");
        Assert.NotEqual("", app);
        Assert.Equal(app, Version("Tools/FormRegression/FormRegression.csproj", "Avalonia.Headless"));
        Assert.Equal(app, Version("Tools/FormRegression/FormRegression.csproj", "Avalonia.Skia"));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
