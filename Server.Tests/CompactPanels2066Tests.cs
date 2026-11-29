// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2066: workspaces save each panel's section and scroll position, and the
// inspector switches to its compact layout below a workspace-panel width.

using System.Text.Json;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class CompactPanels2066Tests
{
    [Fact]
    public void Satellite_panel_state_survives_clone_and_json()
    {
        var s = new SatelliteWindowState { Role = WindowRole.LightingFx, Visible = true, PanelSection = "fog", PanelScroll = 312.5 };
        var c = s.Clone();
        Assert.Equal("fog", c.PanelSection);
        Assert.Equal(312.5, c.PanelScroll);

        var layout = new WorkspaceLayout { Name = "Relief studio" };
        layout.Satellites.Add(s);
        var back = JsonSerializer.Deserialize<WorkspaceLayout>(JsonSerializer.Serialize(layout))!;
        Assert.Equal("fog", back.Satellites[0].PanelSection);
        Assert.Equal(312.5, back.Satellites[0].PanelScroll);
    }

    [Fact]
    public void Older_workspaces_without_panel_state_still_load()
    {
        const string json = """{"Name":"Old","Satellites":[{"Role":9,"Visible":true,"X":10,"Y":20,"Width":400,"Height":600}]}""";
        var back = JsonSerializer.Deserialize<WorkspaceLayout>(json)!;
        Assert.Null(back.Satellites[0].PanelSection);
        Assert.Null(back.Satellites[0].PanelScroll);
    }

    [Fact]
    public void Compact_threshold_fits_a_workspace_panel()
    {
        // Workspace panels tile at about 440 px (board 10); full forms are wider.
        Assert.InRange(InspectorView.CompactBelow, 441, 640);
    }
}
