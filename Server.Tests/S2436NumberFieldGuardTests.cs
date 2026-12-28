// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#2436: number fields get their width, spinner and display from Num.Kind, not from each view.
/// The forms that do not follow the rule yet are listed here with their count. A count may only go down:
/// lower it (or remove the line) when you convert fields, and give every new field a kind.</summary>
public class S2436NumberFieldGuardTests
{
    // Fields without a kind, by file under UI.Avalonia. They follow in batch 4U-D (U9).
    private static readonly Dictionary<string, int> Allowed = new()
    {
        ["Controls/AudioBindingEditor.axaml"] = 5,
        ["Controls/LabeledNumericField.axaml"] = 1,
        ["Views/AnimationEditorView.axaml"] = 6,
        ["Views/AudioSettingsView.axaml"] = 3,
        ["Views/BasinMeasuresView.cs"] = 3,
        ["Views/CameraPathEditorWindow.axaml"] = 6,
        ["Views/ClusterDashboardView.axaml"] = 2,
        ["Views/ColorThemeEditorView.axaml"] = 37,
        ["Views/ControlCenterSections/AdvancedSectionView.axaml"] = 1,
        ["Views/ControlCenterSections/DiscoverSectionView.axaml"] = 6,
        ["Views/ControlCenterSections/LookSectionView.axaml"] = 3,
        ["Views/ControlCenterSections/MakeSectionView.axaml"] = 17,
        ["Views/ControlCenterSections/WindowsSectionView.axaml"] = 2,
        ["Views/EquationMorphView.axaml"] = 1,
        ["Views/FFClientView.axaml"] = 13,
        ["Views/FloatingMenuView.axaml"] = 1,
        ["Views/JobListView.axaml"] = 1,
        ["Views/MasterConfigView.axaml"] = 8,
        ["Views/MathPlane3DPanel.axaml"] = 11,
        ["Views/MathPlanePanel.axaml"] = 10,
        ["Views/ParamForms/AdaptiveAa2DPanel.axaml"] = 3,
        ["Views/ParamForms/BilliardsForm.axaml"] = 21,
        ["Views/ParamForms/ChaosMapsForm.axaml"] = 3,
        ["Views/ParamForms/EscapeTime2DForm.axaml"] = 30,
        ["Views/ParamForms/GenerativeForm.axaml"] = 42,
        ["Views/ParamForms/GravityOpticsForm.axaml"] = 56,
        ["Views/ParamForms/MarchRelaxationPanel.axaml"] = 1,
        ["Views/ParamForms/OrbitDensityForm.axaml"] = 12,
        ["Views/ParamForms/PhysicsBasinsForm.axaml"] = 82,
        ["Views/ParamForms/PhysicsWavesForm.axaml"] = 28,
        ["Views/ParamForms/Raymarch3DAaPanel.axaml"] = 2,
        ["Views/ParamForms/Raymarch3DForm.axaml"] = 92,
        ["Views/ParamForms/SpecialForm.axaml"] = 38,
        ["Views/PosterView.axaml"] = 3,
        ["Views/SceneEditorView.axaml"] = 16,
        ["Views/SceneRenderVideoView.axaml"] = 4,
        ["Views/ServerAdminView.axaml"] = 2,
        ["Views/SlideshowSettingsView.axaml"] = 17,
        ["Views/UserBulbView.axaml"] = 41,
        ["Views/UserEquationView.axaml"] = 5,
        ["Views/VideoZoomView.axaml"] = 2,
        ["Views/ZoomPathEditorWindow.axaml"] = 3,
    };

    private static readonly Regex Element = new(@"<NumericUpDown\b[^>]*>", RegexOptions.Singleline);

    private static IEnumerable<(string File, string Text)> Sources()
    {
        string root = Path.Combine(RepoRoot(), "UI.Avalonia");
        foreach (string f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(root, f).Replace('\\', '/');
            if (rel.StartsWith("obj/") || rel.StartsWith("bin/")) continue;
            if (f.EndsWith(".axaml")) yield return (rel, Regex.Replace(File.ReadAllText(f), "<!--.*?-->", "", RegexOptions.Singleline));
            else if (f.EndsWith(".cs")) yield return (rel, Regex.Replace(File.ReadAllText(f), @"//[^\n]*", ""));
        }
    }

    private static int WithoutKind(string file, string text)
        => file.EndsWith(".axaml")
            ? Element.Matches(text).Count(m => !m.Value.Contains("Num.Kind="))
            : Math.Max(0, Regex.Count(text, @"\bnew NumericUpDown\b") - Regex.Count(text, @"\bNum\.SetKind\("));

    [Fact]
    public void Number_fields_without_a_kind_only_get_fewer()
    {
        var now = Sources().Select(s => (s.File, N: WithoutKind(s.File, s.Text))).Where(x => x.N > 0).ToDictionary(x => x.File, x => x.N);
        Assert.True(now.Count > 0 || Allowed.Count == 0, "Nothing found: is the scan looking in the right place?");
        var more = now.Where(x => x.Value > Allowed.GetValueOrDefault(x.Key)).Select(x => $"{x.Key}: {x.Value}, allowed {Allowed.GetValueOrDefault(x.Key)}").ToList();
        Assert.True(more.Count == 0, "New number fields without ff:Num.Kind (see Controls/Num.cs):\n" + string.Join("\n", more));
        var fewer = Allowed.Where(x => now.GetValueOrDefault(x.Key) < x.Value).Select(x => $"{x.Key}: {now.GetValueOrDefault(x.Key)}, listed {x.Value}").ToList();
        Assert.True(fewer.Count == 0, "Good: fewer fields without a kind. Lower the list in this test:\n" + string.Join("\n", fewer));
    }

    [Fact]
    public void A_field_with_a_kind_sets_no_width_or_spinner_of_its_own()
    {
        var bad = new List<string>();
        foreach (var (file, text) in Sources().Where(s => s.File.EndsWith(".axaml")))
            foreach (Match m in Element.Matches(text))
                if (m.Value.Contains("Num.Kind=") && Own.IsMatch(m.Value))
                    bad.Add($"{file}: {Own.Match(m.Value).Value.Trim()} in {Regex.Replace(m.Value, @"\s+", " ")}");
        Assert.True(bad.Count == 0, "Num.Kind sets these:\n" + string.Join("\n", bad));
    }

    private static readonly Regex Own = new(@"\s(?:Width|MinWidth|MaxWidth)=|\sHorizontalAlignment=""Stretch""|\sShowButtonSpinner=""True""");

    [Theory]
    [InlineData("<NumericUpDown ff:Num.Kind=\"Unit\" Value=\"{Binding X}\" />", 0, false)]
    [InlineData("<NumericUpDown Value=\"{Binding X}\"\n Width=\"72\" />", 1, false)]
    [InlineData("<NumericUpDown ff:Num.Kind=\"Unit\"\n Width=\"72\" />", 0, true)]
    [InlineData("<NumericUpDown ff:Num.Kind=\"Count\" HorizontalAlignment=\"Stretch\" />", 0, true)]
    [InlineData("<NumericUpDown ff:Num.Kind=\"Count\" ShowButtonSpinner=\"False\" HorizontalAlignment=\"Right\" />", 0, false)]
    public void The_scan_sees_what_it_should(string xaml, int without, bool own)
    {
        Assert.Equal(without, WithoutKind("x.axaml", xaml));
        Assert.Equal(own, xaml.Contains("Num.Kind=") && Own.IsMatch(xaml));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
