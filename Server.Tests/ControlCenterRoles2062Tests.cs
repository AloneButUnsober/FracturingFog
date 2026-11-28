// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2062: saved workspaces store detached Control Center panels by WindowRole
// number. The task-based sections added new roles; the old ones must keep their
// numbers so older workspaces still restore (into the sections that replaced them).

using System;
using System.Linq;

using FracturingFog.Models;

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
    public void Pre_2062_section_roles_keep_their_numbers(WindowRole role, int value)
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
}
