// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2067: docked render host — width breakpoints, letterbox fit and the
// "Snap render window beside me" placement.

using System;
using System.Linq;

using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(LiveRenderHostCollection.Name)]   // #2174: a live render host, run after the parallel phase
public sealed class DockedRender2067Tests
{
    private sealed class NullRenderer : FracturingFog.IFractalRenderer
    {
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private static FractalRenderHost Host(int w, int h)
    {
        var state = new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.5, CenterY = 0, Zoom = 1.0 };
        return new FractalRenderHost(new NullRenderer(), state, w, h, ColorPalette.BuiltIns[0]);
    }

    // The mirror's feed: what is on screen, as a copy.
    [Fact]
    public void Presented_snapshot_is_empty_before_the_first_frame()
    {
        using var host = Host(32, 16);
        var snap = host.SnapshotPresentedFrame(out _, out _);
        Assert.Empty(snap);
    }

    [Fact]
    public void Presented_snapshot_copies_what_is_on_screen()
    {
        using var host = Host(32, 16);
        var frame = Enumerable.Range(0, 8 * 4).Select(i => 0xFF000000u | (uint)i).ToArray();
        host.PresentBuffer(frame, 8, 4);
        var snap = host.SnapshotPresentedFrame(out int w, out int h);
        Assert.Equal((8, 4), (w, h));
        Assert.Equal(frame, snap);
        Assert.NotSame(frame, snap);
        frame[0] = 0;   // a copy: later writes to the source do not reach it
        Assert.Equal(0xFF000000u, snap[0]);
    }

    [Theory]
    [InlineData(400, DockPreference.Auto, DockedRenderMode.Compact)]
    [InlineData(559, DockPreference.Auto, DockedRenderMode.Compact)]
    [InlineData(560, DockPreference.Auto, DockedRenderMode.Floating)]
    [InlineData(1140, DockPreference.Auto, DockedRenderMode.Floating)]
    [InlineData(1499, DockPreference.Auto, DockedRenderMode.Floating)]
    [InlineData(1500, DockPreference.Auto, DockedRenderMode.Docked)]
    [InlineData(1920, DockPreference.Auto, DockedRenderMode.Docked)]
    [InlineData(1920, DockPreference.Floating, DockedRenderMode.Floating)]
    [InlineData(400, DockPreference.Floating, DockedRenderMode.Compact)]
    [InlineData(919, DockPreference.Docked, DockedRenderMode.Floating)]
    [InlineData(920, DockPreference.Docked, DockedRenderMode.Docked)]
    [InlineData(1300, DockPreference.Docked, DockedRenderMode.Docked)]
    [InlineData(400, DockPreference.Docked, DockedRenderMode.Compact)]
    public void Mode_follows_the_board_breakpoints(double width, DockPreference preference, DockedRenderMode expected)
        => Assert.Equal(expected, DockedRenderLayout.ModeFor(width, preference));

    [Fact]
    public void Unmeasured_width_is_not_compact()
        => Assert.Equal(DockedRenderMode.Floating, DockedRenderLayout.ModeFor(0, DockPreference.Auto));

    [Fact]
    public void Dock_width_reaches_the_docked_layout()
        => Assert.Equal(DockedRenderMode.Docked, DockedRenderLayout.ModeFor(DockedRenderLayout.DockWidth, DockPreference.Auto));

    [Fact]
    public void Forced_dock_leaves_room_for_the_editor_and_render()
        => Assert.Equal(DockedRenderLayout.EditorMinWidth + DockedRenderLayout.RenderMinWidth, DockedRenderLayout.ForcedDockFrom);

    [Fact]
    public void Fit_keeps_the_render_aspect()
    {
        var (w, h) = DockedRenderLayout.Fit(900, 900, 1280, 720);
        Assert.Equal(900, w, 6);
        Assert.Equal(506.25, h, 6);
        (w, h) = DockedRenderLayout.Fit(400, 900, 1000, 1000);
        Assert.Equal(400, w, 6);
        Assert.Equal(400, h, 6);
    }

    private static readonly ScreenRect Screen = new(0, 0, 2560, 1400);

    [Fact]
    public void Snap_goes_right_when_it_fits_without_overlap()
    {
        var editor = new ScreenRect(100, 100, 1140, 900);
        var r = DockedRenderLayout.SnapBeside(editor, Screen, 1280, 720);
        Assert.Equal(editor.Right, r.X, 6);
        // 900 tall at 16:9 is 1600 wide, more than the 1320 free → shrinks to the room.
        Assert.Equal(1320, r.Width, 6);
        Assert.Equal(742.5, r.Height, 6);
        Assert.True(r.Right <= Screen.Right + 1e-9);
    }

    [Fact]
    public void Snap_shrinks_into_the_free_side_and_keeps_aspect()
    {
        var editor = new ScreenRect(100, 100, 1140, 900);
        var r = DockedRenderLayout.SnapBeside(editor, Screen, 1280, 720);
        // Free room on the right is 2560 - 1240 = 1320; aspect 16:9.
        Assert.True(r.Width <= 1320 + 1e-9);
        Assert.Equal(16.0 / 9.0, r.Width / r.Height, 6);
        Assert.True(r.X >= editor.Right - 1e-9);
    }

    [Fact]
    public void Snap_goes_left_when_the_right_side_is_short()
    {
        var editor = new ScreenRect(1500, 200, 1000, 800);
        var r = DockedRenderLayout.SnapBeside(editor, Screen, 1000, 800);
        Assert.True(r.Right <= editor.X + 1e-9);
        Assert.True(r.X >= Screen.X - 1e-9);
    }

    [Fact]
    public void Snap_stays_on_screen_vertically()
    {
        var editor = new ScreenRect(0, 900, 800, 800);   // runs off the bottom
        var r = DockedRenderLayout.SnapBeside(editor, Screen, 800, 600);
        Assert.True(r.Bottom <= Screen.Bottom + 1e-9);
        Assert.True(r.Y >= Screen.Y - 1e-9);
    }

    [Fact]
    public void Snap_with_no_free_side_stays_on_screen()
    {
        var editor = new ScreenRect(0, 0, 2560, 1400);
        var r = DockedRenderLayout.SnapBeside(editor, Screen, 1280, 720);
        Assert.True(r.X >= 0 && r.Right <= Screen.Right + 1e-9);
        Assert.True(r.Y >= 0 && r.Bottom <= Screen.Bottom + 1e-9);
    }
}
