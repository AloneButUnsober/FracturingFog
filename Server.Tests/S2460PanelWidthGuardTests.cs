// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#2460: a panel's layout for a width is a style under a ContainerQuery, not code that watches the
/// width. The places that need the real size in code are listed here with the reason.</summary>
public class S2460PanelWidthGuardTests
{
    private static readonly Dictionary<string, string> Allowed = new()
    {
        ["Controls/AsciiView.cs"] = "drawing: characters per row and the font size follow from the size",
        ["Controls/DockedRenderFrame.cs"] = "docked render: follows the window's width, the user's Float / Dock choice, and moves the mirror",
        ["Controls/InspectorView.cs"] = "below 720 other controls are built (section list instead of the rail, small dial); two columns need the rows' widths",
        ["Controls/ListTable.cs"] = "columns that do not fit a table are left out; a column is no control that a query could style",
        ["Controls/MathPlaneStudioVisuals.cs"] = "drawing: handles placed on the plane",
        ["Controls/PictureView.cs"] = "drawing: the picture is calculated for the screen pixels it covers",
        ["Controls/WarpStrip.cs"] = "drawing: the strip on the render thread is as large as the control",
        ["Controls/RenderMirrorView.cs"] = "docked render: picture fitted by its aspect",
        ["Controls/RenderOverlay.cs"] = "controls on the picture: an editor in another window takes its tools back when the picture has no room",
        ["Controls/SceneTimeline/SceneTimelineCanvas.cs"] = "drawing: time axis",
        ["Services/PanelHostWindow.cs"] = "the title bar's Compact button shows whether the window is that narrow",
        ["Views/ColorThemeEditorView.axaml.cs"] = "below 900 the floating parts are put together in two columns instead of three (#2515)",
        ["Views/ControlCenterSections/NavigateSectionView.axaml.cs"] = "number of cards in a row of a virtualised list, for the view model",
        ["Views/HelpDockTether.cs"] = "follows the main window",
        ["Views/LibraryView.axaml.cs"] = "number of cards in a row of a virtualised list, for the view model",
        ["Views/MiniWindowTether.cs"] = "follows the main window",
        ["Views/SceneEditorView.axaml.cs"] = "scroll bar of the drawn time axis; below 1000 the parts are put together in another way (#2462)",
        ["Views/StudioColumns.cs"] = "a panel width the user has dragged leaves the render its smallest width in a smaller window (#2220)",
        ["Views/ToolboxHost.cs"] = "place of the toolbox: at an edge of the picture, and with the main window",
    };

    private static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "FracturingFogCLD.sln"))) return Path.Combine(d.FullName, "UI.Avalonia");
        throw new DirectoryNotFoundException("repo root");
    }

    private static IEnumerable<(string Name, string Text)> Files(params string[] kinds)
    {
        string root = Root();
        return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => kinds.Any(k => f.EndsWith(k, StringComparison.Ordinal)))
            .Select(f => (Path.GetRelativePath(root, f).Replace('\\', '/'), f))
            .Where(f => !f.Item1.StartsWith("obj/", StringComparison.Ordinal) && !f.Item1.StartsWith("bin/", StringComparison.Ordinal))
            .Select(f => (f.Item1, File.ReadAllText(f.f)));
    }

    // Subscribing to a size, or overriding what happens when it changes.
    private static readonly Regex Watches = new(@"\bSizeChanged\s*\+=|\bOnSizeChanged\s*\(|(?<!\w)(?:Visual\.)?BoundsProperty\b|\bClientSizeProperty\b|\bSizeChanged=""", RegexOptions.CultureInvariant);

    [Fact]
    public void Only_the_listed_places_watch_their_size()
    {
        var found = Files(".cs", ".axaml").Where(f => Watches.IsMatch(f.Text)).Select(f => f.Name).Order().ToList();
        var added = found.Except(Allowed.Keys).ToList();
        Assert.True(added.Count == 0, "Watches its size in code: " + string.Join(", ", added)
            + ". Put the layout in a ContainerQuery (see UI.Avalonia/Controls/Adaptive.cs), or list the file here with the reason it needs the real size.");
        var stale = Allowed.Keys.Except(found).ToList();
        Assert.True(stale.Count == 0, "No longer watches its size, remove from the list: " + string.Join(", ", stale));
    }

    [Fact]
    public void Every_query_names_a_container_of_its_file_and_styles_only_parts_of_that_file()
    {
        int queries = 0;
        foreach (var (name, text) in Files(".axaml"))
        {
            var used = Regex.Matches(text, @"<ContainerQuery\s+Name=""([^""]+)""\s+Query=""([^""]+)""");
            Assert.Equal(Regex.Count(text, "<ContainerQuery\\b"), used.Count);
            if (used.Count == 0) continue;
            queries += used.Count;
            foreach (Match m in used)
            {
                // RedesignStyles holds the look of controls that are built in code.
                if (name != "Themes/RedesignStyles.axaml") Assert.Contains($"Container.Name=\"{m.Groups[1].Value}\" Container.Sizing=\"Width\"", text);
                // A max-width takes whole numbers only and leaves a gap before the next min-width.
                Assert.Matches(@"^min-width:\d+$", m.Groups[2].Value);
            }
            // Inside a query a selector with an ancestor (".ffr Grid.x") matches nothing.
            foreach (Match q in Regex.Matches(text, @"<ContainerQuery.*?</ContainerQuery>", RegexOptions.Singleline))
                foreach (Match m in Regex.Matches(q.Value, @"Selector=""([^""]*)"""))
                    foreach (string one in m.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries)) Assert.DoesNotContain(' ', one);
            // A selector also matches the parts of control templates: "Grid#Root" is in every scroll bar.
            foreach (Match m in Regex.Matches(text, @"Selector=""([^""]*#[^""]*)"""))
                foreach (Match id in Regex.Matches(m.Groups[1].Value, @"(?<!/template/ \w+)#(\w+)"))
                {
                    Assert.NotEqual("Root", id.Groups[1].Value);
                    Assert.Contains($"x:Name=\"{id.Groups[1].Value}\"", text);
                }
        }
        Assert.True(queries >= 8, $"only {queries} container queries found");
    }
}
