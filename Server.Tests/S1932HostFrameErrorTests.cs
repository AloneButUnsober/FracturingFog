// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1932 — a live-host frame whose calculation throws ends with an event and its error.
//
// FractalRenderHost's calc thread swallowed every exception from a frame's calculation with no
// event: FrameCompleted's listeners waited forever (S1906 ran out its 180 s with "the frame never
// finished" and no cause), the status bar kept "Calculating…" and the animation gate stayed shut.
// Here the colour map throws inside the frame's colouring (on the calc thread); the frame must end
// with RenderCancelled and LastFrameError, never FrameCompleted, and the host must render the
// next frame normally.

using System;
using System.Threading;
using FracturingFog;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(LiveRenderHostCollection.Name)]   // #2174: a live render host, run after the parallel phase
public sealed class S1932HostFrameErrorTests
{
    private const int W = 64, H = 48;

    private sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] c, int w, int h) { }
        public void Render() { }
        public void Resize(int w, int h) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    // Throws from Map once armed (so the host's own setup never sees it).
    private sealed class ThrowingMap : IColorMap
    {
        public volatile bool Armed;
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; } = 1000;
        public int Map(float smooth, float distance, int iterations)
            => Armed ? throw new InvalidOperationException("S1932 test map") : unchecked((int)0xFF336699);
    }

    private static void Drain(FractalRenderHost host)
        => Assert.True(SpinWait.SpinUntil(() =>
        {
            for (int k = 0; k < 3; k++)
            {
                if (!host.IsQuiescent) return false;
                Thread.Sleep(50);
            }
            return host.IsQuiescent;
        }, TimeSpan.FromSeconds(60)), "the host never drained");

    [Fact]
    public void A_Frame_That_Throws_Ends_With_RenderCancelled_And_Its_Error()
    {
        var map = new ThrowingMap();
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.5, CenterY = 0, Zoom = 1 };
        using var host = new FractalRenderHost(new NullRenderer(), vs, W, H, map);
        Drain(host);

        var cancelled = new ManualResetEventSlim(false);   // not disposed: a late event may still Set it
        var completed = new ManualResetEventSlim(false);
        int uploadsReleased = 0;
        host.RenderCancelled += (_, _) => cancelled.Set();
        host.FrameCompleted += (_, _) => completed.Set();
        host.AnimationFrameUploaded += (_, _) => Interlocked.Increment(ref uploadsReleased);

        map.Armed = true;
        host.Trigger(progressive: false);
        Assert.True(cancelled.Wait(TimeSpan.FromSeconds(30)),
            $"a frame that threw raised no event (quiescent {host.IsQuiescent}, error {host.LastFrameError?.GetType().Name ?? "none"})");
        Assert.False(completed.IsSet, "a frame that threw reported FrameCompleted");
        Assert.NotNull(host.LastFrameError);
        Assert.Contains("S1932 test map", host.LastFrameError!.ToString());
        Assert.True(Volatile.Read(ref uploadsReleased) >= 1, "the animation gate was not released");

        // The host is not wedged: the next frame renders and completes.
        map.Armed = false;
        Drain(host);
        host.Trigger(progressive: false);
        Assert.True(completed.Wait(TimeSpan.FromSeconds(60)), "no frame completed after the failed one");
    }
}
