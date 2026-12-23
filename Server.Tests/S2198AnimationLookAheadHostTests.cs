// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2198 — the look-ahead cache through the live render host: the window shows the
// animation's frames (equal to the batch video's frames at the same times), and after a
// theme change no frame of the old theme reaches the window.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(LiveRenderHostCollection.Name)]   // a live render host (#2174)
public sealed class S2198AnimationLookAheadHostTests
{
    private const int W = 48, H = 32;
    private const double Fps = 10;

    private sealed class CapturingRenderer : IFractalRenderer
    {
        private long _stamp;
        public ConcurrentQueue<(long Stamp, uint[] Px)> Frames { get; } = new();
        public void Mark(long stamp) => Interlocked.Exchange(ref _stamp, stamp);
        public void UpdateTexture(uint[] colorBuffer, int width, int height)
        {
            if (width == W && height == H)
                Frames.Enqueue((Interlocked.Read(ref _stamp), colorBuffer.Take(width * height).ToArray()));
        }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "capture";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private static bool WaitUntil(Func<bool> cond, double seconds = 90)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < end) { if (cond()) return true; Thread.Sleep(10); }
        return cond();
    }

    // The batch video's frame k: a fresh parameter object posed with ApplyAt(fp, k / fps).
    private static List<uint[]> BatchFrames(FractalRenderHost host, AnimationData a, Func<FractalParameters> baseParams, int count)
    {
        // A video frame runs no temporal AA (#1380 is for stills).
        var req = host.CreatePosterRequest(W, H, false, string.Empty, ImageFileFormat.Png) with { TemporalAa = false };
        var frames = new List<uint[]>();
        for (int k = 0; k < count; k++)
        {
            var fp = baseParams();
            a.ApplyAt(fp, k / Fps);
            frames.Add(PosterRenderer.RenderToPixels(req with { FractalParameters = fp }, CancellationToken.None, out _, out _));
        }
        return frames;
    }

    [Fact]
    public void The_Window_Shows_Batch_Frames_And_Never_A_Stale_One_After_A_Theme_Change()
    {
        static FractalParameters P() => new() { JuliaC = new Complex(-0.8, 0.156) };
        var renderer = new CapturingRenderer();
        var state = new FractalViewState { FractalType = FractalType.Julia, FractalParameters = P(), CenterX = 0, CenterY = 0, Zoom = 1.0 };
        using var host = new FractalRenderHost(renderer, state, W, H, ColorPalette.BuiltIns[0]);
        using var done = new ManualResetEventSlim();
        host.FrameCompleted += (_, _) => done.Set();
        host.Trigger(progressive: false);
        Assert.True(done.Wait(TimeSpan.FromSeconds(60)), "no live frame");

        // 1 Hz orbit: a 10-frame loop at 10 frames/s.
        var a = new AnimationData
        {
            Name = "orbit",
            Tracks = { new AnimationTrack { ParamName = "JuliaC", Mode = AnimationMode.Lissajous, FrequencyHz = 1, Min = 0.7885, Max = 0.7885 } },
        };
        var settings = new AnimationSettings { LookAheadEnabled = true, LookAheadFps = (int)Fps, LookAheadBudgetMb = 64 };
        Assert.True(host.StartAnimationLookAhead(a, settings, out string? why), why);
        var player = host.AnimationLookAheadPlayer!;
        Assert.Equal(10, player.LoopFrames);
        Assert.True(WaitUntil(() => player.Stats.LoopComplete && player.Presented >= 12), "the loop never played");

        var oldFrames = BatchFrames(host, a, P, 10);
        var shown = renderer.Frames.Where(f => f.Stamp == 0).Select(f => f.Px).Skip(1).ToList();   // the first may be the live frame
        Assert.NotEmpty(shown);
        Assert.All(shown, px => Assert.Contains(oldFrames, f => f.SequenceEqual(px)));
        Assert.True(shown.Select(px => oldFrames.FindIndex(f => f.SequenceEqual(px))).Distinct().Count() >= 5, "the animation does not move");

        // A theme change: from the moment it is applied, the old theme's frames are gone.
        host.ApplyColorMap(ColorPalette.BuiltIns[1]);
        renderer.Mark(1);
        Assert.True(WaitUntil(() => renderer.Frames.Count(f => f.Stamp == 1) >= 12), "playback did not resume");
        var after = renderer.Frames.Where(f => f.Stamp == 1).Select(f => f.Px).ToList();
        Assert.All(after, px => Assert.DoesNotContain(oldFrames, f => f.SequenceEqual(px)));
        var newFrames = BatchFrames(host, a, P, 10);
        Assert.Contains(after, px => newFrames.Any(f => f.SequenceEqual(px)));

        // Relief 3D turned on mid-play: the cache pauses (nothing cached is presented) and
        // resumes when it is off again.
        state.FractalParameters.Relief2DEnabled = true;
        host.Trigger(progressive: false);
        Assert.True(WaitUntil(() => player.PausedReason != null, 10), "the cache did not pause for Relief 3D");
        int during = player.Presented;
        Thread.Sleep(600);
        Assert.Equal(during, player.Presented);
        state.FractalParameters.Relief2DEnabled = false;
        host.Trigger(progressive: false);
        Assert.True(WaitUntil(() => player.PausedReason == null && player.Presented > during + 5), "the cache did not resume");

        host.StopAnimationLookAhead();
        Assert.False(host.IsAnimationLookAheadActive);
    }

    // A loop too long for the budget at the window's size is cached smaller (here 60,000
    // frames against 64 MB) and scaled back up: the window still gets window-sized frames.
    [Fact]
    public void A_Loop_Too_Big_For_The_Budget_Is_Cached_Smaller_And_Shown_At_The_Window_Size()
    {
        static FractalParameters P() => new() { JuliaC = new Complex(-0.8, 0.156) };
        var renderer = new CapturingRenderer();
        var state = new FractalViewState { FractalType = FractalType.Julia, FractalParameters = P(), CenterX = 0, CenterY = 0, Zoom = 1.0 };
        using var host = new FractalRenderHost(renderer, state, W, H, ColorPalette.BuiltIns[0]);
        using var done = new ManualResetEventSlim();
        host.FrameCompleted += (_, _) => done.Set();
        host.Trigger(progressive: false);
        Assert.True(done.Wait(TimeSpan.FromSeconds(60)), "no live frame");
        renderer.Mark(1);

        var a = new AnimationData
        {
            Name = "slow orbit",
            Tracks = { new AnimationTrack { ParamName = "JuliaC", Mode = AnimationMode.Lissajous, FrequencyHz = 0.002, Min = 0.7885, Max = 0.7885 } },
        };
        var settings = new AnimationSettings { LookAheadEnabled = true, LookAheadFps = 120, LookAheadBudgetMb = 64 };
        Assert.True(host.StartAnimationLookAhead(a, settings, out string? why), why);
        var player = host.AnimationLookAheadPlayer!;
        Assert.Equal(60000, player.LoopFrames);
        Assert.True(AnimationFrameCache.CapacityFor(W, H, 64L << 20) < 60000, "the test's loop fits at full size");
        Assert.True(player.Stats.LoopFits, $"capacity {player.Stats.Capacity}");
        Assert.True(WaitUntil(() => renderer.Frames.Count(f => f.Stamp == 1) >= 3), "no window-sized frame presented");
        host.StopAnimationLookAhead();
    }

    // The live smoke on an RTX 5080: cached frames went through the export defaults (the
    // region's GPU render switch, so a physics family traced on the CPU in fp64, and temporal
    // AA), far slower than the live view's fp32 GPU frames. Live = as the live view plays the
    // animation; Final = the batch video's frame. Neither runs temporal AA.
    [Fact]
    public void Live_Frames_Render_As_The_Live_View_And_Final_Frames_As_The_Batch_Video()
    {
        var state = new FractalViewState
        {
            FractalType = FractalType.SpinningBinaryBasins, FractalParameters = new FractalParameters(),
            CenterX = -1.18, CenterY = -1.11, Zoom = 4.0, Quality = QualityPreset.High,
        };
        using var host = new FractalRenderHost(new CapturingRenderer(), state, W, H, ColorPalette.BuiltIns[0]);
        host.LivePhysicsPrecision = LivePrecision.Single;
        foreach (bool gpu in new[] { true, false })
        {
            host.UseGpuCompute = gpu;   // without a GPU (the test host) it stays off
            bool on = host.UseGpuCompute;
            var live = host.LookAheadRequest(W, H, AnimationLookAheadQuality.Live);
            Assert.Equal((false, true, LivePrecision.Single, (bool?)on),
                (live.TemporalAa, live.LiveFrame, live.LivePrecision, live.GpuComputeAllowed));
            var calc = Assert.IsAssignableFrom<ILiveFrameCalculator>(PosterRenderer.BuildCaptureCalculator(live));
            Assert.Equal((true, LivePrecision.Single, (bool?)on), (calc.LiveFrame, calc.LivePrecision, calc.GpuComputeAllowed));
        }
        var final = host.LookAheadRequest(W, H, AnimationLookAheadQuality.Final);
        Assert.Equal((false, false, (bool?)null), (final.TemporalAa, final.LiveFrame, final.GpuComputeAllowed));
        var fcalc = Assert.IsAssignableFrom<ILiveFrameCalculator>(PosterRenderer.BuildCaptureCalculator(final));
        Assert.Equal((false, (bool?)null), (fcalc.LiveFrame, fcalc.GpuComputeAllowed));
        // The precondition the fix rests on: an export still does ask for temporal AA.
        Assert.True(host.CreatePosterRequest(W, H, false, string.Empty, ImageFileFormat.Png).TemporalAa);
    }

    // Final frames equal the batch video's frames also under a preset with temporal AA
    // (High: 16 temporal samples; the Mandelbrot path runs it), which the export request
    // would have added. A batch video
    // frame is the export request without temporal AA (BatchRenderer.RenderOneFrame runs
    // none; --animcacheprobe checks the cache against it directly).
    [Fact]
    public void Final_Frames_Equal_The_Batch_Video_Under_A_Temporal_AA_Preset()
    {
        static FractalParameters P() => new() { EscapeIterationScale = 1.0 };
        var state = new FractalViewState
        {
            FractalType = FractalType.Mandelbrot, FractalParameters = P(), CenterX = -0.5, CenterY = 0, Zoom = 1.0,
            Quality = QualityPreset.High,
        };
        using var host = new FractalRenderHost(new CapturingRenderer(), state, W, H, ColorPalette.BuiltIns[0]);
        Assert.True(QualityPreset.High.TaaMaxSamples > 1);
        var a = new AnimationData
        {
            Name = "scale",
            Tracks = { new AnimationTrack { ParamName = "EscapeIterationScale", Mode = AnimationMode.Sine, FrequencyHz = 1, Min = 0.5, Max = 1.5 } },
        };
        var req = host.LookAheadRequest(W, H, AnimationLookAheadQuality.Final);
        var still = host.CreatePosterRequest(W, H, false, string.Empty, ImageFileFormat.Png);
        var video = BatchFrames(host, a, P, 8);
        bool stillDiffers = false;
        foreach (int k in new[] { 0, 3, 7 })
        {
            var cached = AnimationLookAheadFrames.Render(req, a, k, Fps, CancellationToken.None);
            Assert.True(cached.SequenceEqual(video[k]), $"frame {k} differs from the batch video frame");
            stillDiffers |= !AnimationLookAheadFrames.Render(still, a, k, Fps, CancellationToken.None).SequenceEqual(video[k]);
        }
        Assert.True(stillDiffers, "temporal AA left the frames unchanged: the test does not tell the requests apart");
    }

    // Mandelbrot recolours a theme change from its cached buffers without a Trigger: the
    // cache must hear of it there too.
    [Fact]
    public void A_Cheap_Recolour_Also_Retires_The_Old_Frames()
    {
        static FractalParameters P() => new() { EscapeIterationScale = 1.0 };
        var renderer = new CapturingRenderer();
        var state = new FractalViewState { FractalType = FractalType.Mandelbrot, FractalParameters = P(), CenterX = -0.5, CenterY = 0, Zoom = 1.0 };
        using var host = new FractalRenderHost(renderer, state, W, H, ColorPalette.BuiltIns[0]);
        using var done = new ManualResetEventSlim();
        host.FrameCompleted += (_, _) => done.Set();
        host.Trigger(progressive: false);
        Assert.True(done.Wait(TimeSpan.FromSeconds(60)), "no live frame");

        var a = new AnimationData
        {
            Name = "scale",
            Tracks = { new AnimationTrack { ParamName = "EscapeIterationScale", Mode = AnimationMode.Sine, FrequencyHz = 1, Min = 0.5, Max = 1.5 } },
        };
        var settings = new AnimationSettings { LookAheadEnabled = true, LookAheadFps = (int)Fps, LookAheadBudgetMb = 64 };
        Assert.True(host.StartAnimationLookAhead(a, settings, out string? why), why);
        var player = host.AnimationLookAheadPlayer!;
        Assert.True(WaitUntil(() => player.Stats.LoopComplete && player.Presented >= 12), "the loop never played");
        var oldFrames = BatchFrames(host, a, P, 10);

        host.ApplyColorMap(ColorPalette.BuiltIns[1]);
        renderer.Mark(1);
        Assert.True(WaitUntil(() => renderer.Frames.Count(f => f.Stamp == 1) >= 12), "playback did not resume");
        Assert.All(renderer.Frames.Where(f => f.Stamp == 1), f => Assert.DoesNotContain(oldFrames, o => o.SequenceEqual(f.Px)));
    }

    [Fact]
    public void A_Relief_View_Is_Refused_With_A_Reason()
    {
        var renderer = new CapturingRenderer();
        var fp = new FractalParameters { Relief2DEnabled = true };
        var state = new FractalViewState { FractalType = FractalType.Julia, FractalParameters = fp, Zoom = 1.0 };
        using var host = new FractalRenderHost(renderer, state, W, H, ColorPalette.BuiltIns[0]);
        var a = new AnimationData { Name = "x", Tracks = { new AnimationTrack { ParamName = "JuliaC", Mode = AnimationMode.Lissajous, FrequencyHz = 1, Min = 0.7, Max = 0.7 } } };
        Assert.False(host.StartAnimationLookAhead(a, new AnimationSettings { LookAheadEnabled = true }, out string? why));
        Assert.Contains("Relief", why);

        var none = new AnimationData { Name = "y", Tracks = { new AnimationTrack { ParamName = "NoSuchParam", FrequencyHz = 1 } } };
        fp.Relief2DEnabled = false;
        Assert.False(host.StartAnimationLookAhead(none, new AnimationSettings { LookAheadEnabled = true }, out why));
        Assert.Contains("no track", why);
    }
}
