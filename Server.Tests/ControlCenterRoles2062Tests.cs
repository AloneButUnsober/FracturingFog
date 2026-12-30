// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2062: saved workspaces store detached Control Center panels by WindowRole
// number. The task-based sections added new roles; the old ones must keep their
// numbers so older workspaces still restore (into the sections that replaced them).

using System;
using System.Linq;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class ControlCenterRoles2062Tests
{
    [Theory]
    [InlineData(WindowRole.DetachedViewPanel, 11)]
    [InlineData(WindowRole.DetachedExplorePanel, 12)]
    [InlineData(WindowRole.DetachedColorLightPanel, 13)]
    [InlineData(WindowRole.DetachedCapturePanel, 14)]
    [InlineData(WindowRole.DetachedAssetsPanel, 15)]
    [InlineData(WindowRole.DetachedAdvancedPanel, 16)]
    [InlineData(WindowRole.DetachedCommandPanel, 23)]
    [InlineData(WindowRole.DetachedMathPlanePanel, 25)]
    [InlineData(WindowRole.DetachedEnvironmentPanel, 26)]
    [InlineData(WindowRole.DetachedMathPlane3DPanel, 27)]
    [InlineData(WindowRole.DetachedRemotePanel, 41)]
    [InlineData(WindowRole.DetachedPerformancePanel, 42)]
    [InlineData(WindowRole.DetachedSystemPanel, 43)]
    public void Section_roles_keep_their_numbers(WindowRole role, int value)
        => Assert.Equal(value, (int)role);

    [Fact]
    public void New_section_roles_exist_and_are_unique()
    {
        var names = new[]
        {
            "DetachedHomePanel", "DetachedNavigatePanel", "DetachedDiscoverPanel", "DetachedThisFractalPanel",
            "DetachedLookPanel", "DetachedWindowsPanel", "DetachedMakePanel", "DetachedLibraryPanel",
        };
        foreach (var n in names) Assert.True(Enum.TryParse<WindowRole>(n, out _), n);
        var values = Enum.GetValues<WindowRole>().Select(v => (int)v).ToList();
        Assert.Equal(values.Count, values.Distinct().Count());
    }

    [Fact]
    public void Rail_lists_every_section_grouped_with_one_header_per_group()
    {
        var nav = ControlCenterViewModel.FilterNav(null);
        Assert.Equal(ControlCenterViewModel.AllSections.Count, nav.Count);
        // No Beginner / Power mode; #2504: what was Advanced is three sections, around Environment.
        Assert.Equal(new[] { ControlCenterSection.Remote, ControlCenterSection.Performance, ControlCenterSection.Environment, ControlCenterSection.System },
            nav.Where(n => n.Group == "System").Select(n => n.Section));
        Assert.Equal(new[] { ControlCenterSection.Performance }, nav.Where(n => n.ShowsDiagnosticsDot).Select(n => n.Section));
        var headers = nav.Where(n => n.HasGroupHeader).Select(n => n.GroupHeader).ToList();
        Assert.Equal(new[] { "Start", "Explore", "Make it look", "Output", "Organise", "System" }, headers);
        // Replaced sections are not listed.
        foreach (var old in new[] { ControlCenterSection.View, ControlCenterSection.Explore, ControlCenterSection.ColorLight,
                                    ControlCenterSection.Assets, ControlCenterSection.MathPlane, ControlCenterSection.MathPlane3D, ControlCenterSection.Advanced })
            Assert.DoesNotContain(nav, n => n.Section == old);
    }

    [Theory]
    [InlineData("qr", ControlCenterSection.Make)]
    [InlineData("minibrot", ControlCenterSection.Discover)]
    [InlineData("mini map", ControlCenterSection.Windows)]
    [InlineData("watermark", ControlCenterSection.Capture)]
    [InlineData("gamma", ControlCenterSection.Look)]
    [InlineData("server", ControlCenterSection.Remote)]
    [InlineData("bypass", ControlCenterSection.Performance)]
    [InlineData("ffmpeg", ControlCenterSection.System)]
    [InlineData("advanced", ControlCenterSection.Performance)]
    public void Search_finds_sections_by_their_contents(string query, ControlCenterSection expected)
    {
        var hits = ControlCenterViewModel.FilterNav(query);
        Assert.Contains(hits, n => n.Section == expected);
        Assert.True(hits[0].HasGroupHeader);   // the first hit always shows its group
    }

    [Theory]
    [InlineData(ControlCenterSection.View, ControlCenterSection.Windows)]
    [InlineData(ControlCenterSection.Explore, ControlCenterSection.Navigate)]
    [InlineData(ControlCenterSection.ColorLight, ControlCenterSection.Look)]
    [InlineData(ControlCenterSection.Assets, ControlCenterSection.Library)]
    [InlineData(ControlCenterSection.MathPlane, ControlCenterSection.ThisFractal)]
    [InlineData(ControlCenterSection.Advanced, ControlCenterSection.Performance)]
    [InlineData(ControlCenterSection.Capture, ControlCenterSection.Capture)]
    public void Replaced_sections_map_to_their_replacement(ControlCenterSection old, ControlCenterSection now)
        => Assert.Equal(now, ControlCenterViewModel.Canonical(old));
}
