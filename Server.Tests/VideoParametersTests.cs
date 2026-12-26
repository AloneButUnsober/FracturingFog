// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

// #2392 — live video hands every family the view's parameters; #1524 — the live ray reveal, on a real host.
[Collection(LiveRenderHostCollection.Name)]
public sealed class VideoParametersTests
{
    private const int W = 96, H = 72;

    private sealed class FrameRenderer : IFractalRenderer
    {
        public readonly List<uint[]> Frames = new();
        public void UpdateTexture(uint[] colorBuffer, int width, int height)
        {
            if (width == W && height == H) lock (Frames) Frames.Add(colorBuffer.Take(W * H).ToArray());
        }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "frames";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private static MethodInfo Private(string name) => typeof(FractalRenderHost).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
        .Single(m => m.Name == name && m.GetParameters().Length == 1);

    [Fact]
    public void Every_Calculator_With_Parameters_Gets_The_Views()
    {
        var state = new FractalViewState { FractalType = FractalType.Mandelbrot };
        using var host = new FractalRenderHost(new FrameRenderer(), state, W, H, ColorPalette.BuiltIns[0]);
        MethodInfo select = Private("SelectAltCalculator"), sync = Private("SyncAltCalculatorForVideoFrame");
        int seen = 0;
        var missed = new List<FractalType>();
        foreach (var type in Enum.GetValues<FractalType>())
        {
            state.FractalType = type;
            if (select.Invoke(host, new object[] { type }) is not IFractalCalculator alt) continue;
            if (alt.GetType().GetProperty("FractalParameters") is not { CanRead: true } prop) continue;
            sync.Invoke(host, new object[] { alt });
            seen++;
            if (!ReferenceEquals(prop.GetValue(alt), state.FractalParameters)) missed.Add(type);
        }
        Assert.Empty(missed);
        Assert.True(seen > 40, $"only {seen} families checked");
    }

    [Fact]
    public void A_Live_Sweep_Of_Billiard_Rays_Draws_The_Rays_One_After_Another()
    {
        var state = new FractalViewState { FractalType = FractalType.BilliardRays, Zoom = 0.6, CenterX = 0, CenterY = 0, Quality = QualityPreset.Standard };
        var p = state.FractalParameters;
        p.BilliardRaysCount = 960; p.BilliardRaysAngleCount = 1; p.BilliardRaysAngle = 90; p.BilliardMaxBounces = 40;
        var renderer = new FrameRenderer();
        using var host = new FractalRenderHost(renderer, state, W, H, ColorPalette.BuiltIns[0]);
        var stopped = new ManualResetEventSlim(false);
        host.Stopped += (_, _) => stopped.Set();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        host.StartVideo(new VideoZoomRequest
        {
            StartFromCurrentView = true, TargetZoom = 0.6, Seconds = 1.0, TaaSmoothing = 0, Motion = VideoMotionMode.Sweep,
        });
        Assert.True(stopped.Wait(TimeSpan.FromSeconds(60)), "the video did not finish");
        Assert.True(clock.Elapsed.TotalSeconds > 0.9, "the reveal did not last as long as asked");
        Assert.Equal(1.0, p.BilliardRaysProgress);

        uint[] Render(double progress)
        {
            var q = p.Clone();
            q.BilliardRaysProgress = progress;
            var c = new BilliardRaysCalculator(W, H) { FractalParameters = q, Zoom = 0.6, ColorMap = host.Mandelbrot.ColorMap, MaxIterations = host.Mandelbrot.MaxIterations };
            c.Calculate(TestContext.Current.CancellationToken);
            return c.ColorBuffer;
        }
        List<uint[]> frames;
        lock (renderer.Frames) frames = renderer.Frames.ToList();
        // The mirrors alone, then batch k of 16 = progress k / 16, up to the normal picture.
        int at = -1;
        for (int k = 0; k <= 16; k++)
        {
            var want = Render(k / 16.0);
            int found = frames.FindIndex(Math.Max(0, at), f => f.SequenceEqual(want));
            Assert.True(found >= 0, $"no frame at progress {k}/16 after frame {at} of {frames.Count}");
            at = found;
        }
    }
}
