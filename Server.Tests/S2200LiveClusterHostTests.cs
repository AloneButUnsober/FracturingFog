// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2200 (U4 of #2195) — cluster frames through the live render host: a frame the cluster
// takes lands as the frame on screen, the host measures its own frames for the cluster's
// threshold, a declined frame renders here, and no tile of a superseded frame is ever
// drawn, even one that arrives after the newer frame has landed.

using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(LiveRenderHostCollection.Name)]   // a live render host (#2174)
public sealed class S2200LiveClusterHostTests
{
    private const int W = 48, H = 32;
    private const uint ClusterColour = 0xFF203040u, StaleColour = 0xFFC0FFEEu;

    private sealed class CapturingRenderer : IFractalRenderer
    {
        public ConcurrentQueue<uint[]> Frames { get; } = new();
        public void UpdateTexture(uint[] colorBuffer, int width, int height)
        {
            if (width == W && height == H) Frames.Enqueue(colorBuffer.Take(width * height).ToArray());
        }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "capture";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private sealed class FakeCluster : ILiveClusterRenderer
    {
        public Func<LiveClusterQuery, bool> WantsFn = _ => true;
        public Func<LiveClusterQuery, LiveClusterTileSink, CancellationToken, LiveClusterOutcome> RenderFn =
            (_, _, _) => LiveClusterOutcome.Declined;
        public readonly ConcurrentQueue<LiveClusterQuery> Offered = new();
        public bool Wants(in LiveClusterQuery query) { Offered.Enqueue(query); return WantsFn(query); }
        public LiveClusterOutcome Render(in LiveClusterQuery query, LiveClusterTileSink sink, CancellationToken ct)
            => RenderFn(query, sink, ct);
        public event EventHandler<string>? StatusChanged { add { } remove { } }
    }

    private static byte[] Solid(int w, int h, uint colour)
    {
        var b = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++) BitConverter.TryWriteBytes(b.AsSpan(i * 4, 4), colour);
        return b;
    }

    // The frame in four tiles, as the cluster hands them over.
    private static void Quadrants(LiveClusterQuery q, LiveClusterTileSink sink, uint colour)
    {
        int hw = q.Width / 2, hh = q.Height / 2;
        foreach (var (x, y) in new[] { (0, 0), (hw, 0), (0, hh), (hw, hh) })
        {
            int tw = x == 0 ? hw : q.Width - hw, th = y == 0 ? hh : q.Height - hh;
            sink(x, y, tw, th, Solid(tw, th, colour), "test");
        }
    }

    private static FractalRenderHost Host(CapturingRenderer renderer, out FractalViewState state)
    {
        state = new FractalViewState
        {
            FractalType = FractalType.HenonHeilesBasins, FractalParameters = new FractalParameters(),
            CenterX = 0, CenterY = 0, Zoom = HenonHeilesCalculator.DefaultZoom,
        };
        return new FractalRenderHost(renderer, state, W, H, ColorPalette.BuiltIns[0]);
    }

    private static bool WaitUntil(Func<bool> cond, double seconds = 60)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < end) { if (cond()) return true; Thread.Sleep(10); }
        return cond();
    }

    [Fact]
    public void A_Frame_The_Cluster_Takes_Lands_On_Screen_After_A_Measured_Local_Frame()
    {
        var renderer = new CapturingRenderer();
        using var host = Host(renderer, out var state);
        var cluster = new FakeCluster
        {
            WantsFn = q => q.EstimatedLocalMs > 0,   // only once this machine has measured a frame
            RenderFn = (q, sink, ct) => { Quadrants(q, sink, ClusterColour); return LiveClusterOutcome.Completed; },
        };
        host.LiveCluster = cluster;
        var completed = new ConcurrentQueue<RenderFrameInfo>();
        host.FrameCompleted += (_, i) => completed.Enqueue(i);

        host.Trigger(progressive: false);
        Assert.True(WaitUntil(() => !completed.IsEmpty), "no local frame");
        Assert.NotEqual(FractalRenderHost.LiveClusterLabel, completed.First().PrecisionLabel);
        Assert.Equal(0, cluster.Offered.First().EstimatedLocalMs);   // the first frame was not measured yet

        state.CenterX += 0.01;
        host.Trigger(progressive: false);
        Assert.True(WaitUntil(() => completed.Any(i => i.PrecisionLabel == FractalRenderHost.LiveClusterLabel)), "no cluster frame");
        var offered = cluster.Offered.Last();
        Assert.True(offered.EstimatedLocalMs > 0, "the host passed its measured cost");
        Assert.Equal((W, H), (offered.Width, offered.Height));
        Assert.True(WaitUntil(() => renderer.Frames.LastOrDefault()?.All(p => p == ClusterColour) == true, 10),
            "the cluster frame is not the frame on screen");
    }

    [Fact]
    public void A_Declined_Frame_Renders_Here()
    {
        var renderer = new CapturingRenderer();
        using var host = Host(renderer, out _);
        var cluster = new FakeCluster { RenderFn = (_, _, _) => LiveClusterOutcome.Declined };
        host.LiveCluster = cluster;
        var completed = new ConcurrentQueue<RenderFrameInfo>();
        host.FrameCompleted += (_, i) => completed.Enqueue(i);
        host.Trigger(progressive: false);
        Assert.True(WaitUntil(() => !completed.IsEmpty), "no frame");
        Assert.NotEqual(FractalRenderHost.LiveClusterLabel, completed.First().PrecisionLabel);
        Assert.NotEmpty(cluster.Offered);
        Assert.DoesNotContain(renderer.Frames, f => f.All(p => p == ClusterColour));
    }

    // Frame 1 goes to the cluster and is superseded; its tiles turn up only after frame 2
    // (rendered here) has landed. None of them may reach the screen.
    [Fact]
    public void A_Tile_Of_A_Superseded_Frame_Is_Never_Drawn()
    {
        var renderer = new CapturingRenderer();
        using var host = Host(renderer, out var state);
        using var started = new ManualResetEventSlim();
        using var secondLanded = new ManualResetEventSlim();
        using var staleSent = new ManualResetEventSlim();
        int offers = 0;
        var cluster = new FakeCluster
        {
            WantsFn = _ => Interlocked.Increment(ref offers) == 1,
            RenderFn = (q, sink, ct) =>
            {
                started.Set();
                WaitUntil(() => ct.IsCancellationRequested, 30);
                // A stray thread still holds the sink and delivers the frame's tiles after
                // the newer frame has landed.
                new Thread(() =>
                {
                    secondLanded.Wait(TimeSpan.FromSeconds(30));
                    Quadrants(q, sink, StaleColour);
                    staleSent.Set();
                }) { IsBackground = true }.Start();
                return LiveClusterOutcome.Cancelled;
            },
        };
        host.LiveCluster = cluster;
        var completed = new ConcurrentQueue<RenderFrameInfo>();
        host.FrameCompleted += (_, i) => completed.Enqueue(i);

        host.Trigger(progressive: false);
        Assert.True(started.Wait(TimeSpan.FromSeconds(60)), "frame 1 never reached the cluster");
        state.CenterX += 0.02;
        host.Trigger(progressive: false);
        Assert.True(WaitUntil(() => !completed.IsEmpty), "frame 2 never landed");
        int framesBefore = renderer.Frames.Count;
        secondLanded.Set();
        Assert.True(staleSent.Wait(TimeSpan.FromSeconds(30)), "the late tiles were never sent");
        Thread.Sleep(300);
        Assert.True(framesBefore > 0);
        Assert.DoesNotContain(renderer.Frames, f => f.Any(p => p == StaleColour));
        Assert.DoesNotContain(completed, i => i.PrecisionLabel == FractalRenderHost.LiveClusterLabel);
    }
}
