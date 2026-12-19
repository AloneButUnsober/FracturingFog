// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1827 (#1427 part 4) — Julia-morph clicks wait for the frame of the current view, so a
// click is never read in a layer's coordinates while the screen still shows the previous one.

using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1827MorphClickGateTests
{
    private static RenderFrameInfo Frame(double cx, double zoom, double zoomLog10 = double.NaN)
        => new(cx, 0, zoom, 1000, 10, 64, 48, true, false, FractalType.Mandelbrot, ZoomLog10: zoomLog10);

    [Fact]
    public void A_Step_Shuts_The_Gate_Until_Its_Frame_Completes()
    {
        var g = new MorphClickGate();
        Assert.False(g.AwaitingFrame);
        g.StepApplied();
        Assert.True(g.AwaitingFrame);
        // The previous layer's frame finishing late: another view, the gate stays shut.
        Assert.False(g.FrameCompleted(Frame(-0.75, 1e30, 30), viewCentreX: -0.75, viewZoomLog10: 60));
        Assert.True(g.AwaitingFrame);
        // The step's own frame (past double: the log zoom carries it).
        Assert.True(g.FrameCompleted(Frame(-0.75, double.MaxValue, 400), viewCentreX: -0.75, viewZoomLog10: 400));
        Assert.False(g.AwaitingFrame);
        // Once open, later frames change nothing.
        Assert.False(g.FrameCompleted(Frame(-0.75, 1e60, 60), -0.75, 60));
    }

    [Fact]
    public void A_Frame_Of_Wherever_The_User_Moved_Since_Opens_It()
    {
        var g = new MorphClickGate();
        g.StepApplied();
        // The user panned during the step's render: the frame of the panned view is current.
        Assert.True(g.FrameCompleted(Frame(-0.74, 1e60), viewCentreX: -0.74, viewZoomLog10: 60));
    }

    [Fact]
    public void A_Frame_At_Another_Centre_Keeps_It_Shut()
    {
        var g = new MorphClickGate();
        g.StepApplied();
        Assert.False(g.FrameCompleted(Frame(-0.74, 1e60), viewCentreX: -0.75, viewZoomLog10: 60));
        Assert.True(g.AwaitingFrame);
        g.Clear();
        Assert.False(g.AwaitingFrame);
    }
}
