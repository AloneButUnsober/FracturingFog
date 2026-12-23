// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2198 (U2 of #2195) — the animation look-ahead frame cache: loop length, cache fill,
// budget, never-stale resets, the player's Wait mode and change gate, frame parity with
// the batch video's pose rule, and the FractalParameters.Clone the cached frames rely on.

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
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2198AnimationLookAheadTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private static AnimationTrack Track(string param, double hz, AnimationMode mode = AnimationMode.Sine,
        double min = 0, double max = 1) => new()
    {
        ParamName = param, FrequencyHz = hz, Mode = mode, Min = min, Max = max, Enabled = true,
    };

    private static AnimationData Anim(params AnimationTrack[] tracks) => new() { Name = "s2198", Tracks = tracks.ToList() };

    private static bool WaitUntil(Func<bool> cond, TimeSpan? limit = null)
    {
        var end = DateTime.UtcNow + (limit ?? Patience);
        while (DateTime.UtcNow < end)
        {
            if (cond()) return true;
            Thread.Sleep(5);
        }
        return cond();
    }

    // ── Loop length ──────────────────────────────────────────────────────────

    [Fact]
    public void Loop_Is_The_Least_Common_Multiple_Of_The_Tracks_Repeats()
    {
        // 0.1 Hz repeats every 10 s, 0.25 Hz every 4 s: together every 20 s.
        var a = Anim(Track("HenonHeilesEnergy", 0.1), Track("BulbPower", 0.25));
        Assert.Equal(20, AnimationLoop.LoopSeconds(a), 9);
        Assert.Equal(600, AnimationLoop.LoopFrames(a, 30));
        // A Lissajous orbit whose radius moves repeats after four turns.
        var l = Anim(Track("JuliaC", 0.5, AnimationMode.Lissajous, 0.3, 0.5));
        Assert.Equal(8, AnimationLoop.LoopSeconds(l), 9);
        // Hold, muted and zero-frequency tracks do not move.
        var still = Anim(Track("BulbPower", 0.3, AnimationMode.Hold), Track("JuliaC", 0), new AnimationTrack { ParamName = "X", FrequencyHz = 1, Enabled = false });
        Assert.Equal(0, AnimationLoop.LoopSeconds(still));
        Assert.Equal(1, AnimationLoop.LoopFrames(still, 30));
        // A negative frequency runs backwards with the same repeat.
        Assert.Equal(5, AnimationLoop.LoopSeconds(Anim(Track("BulbPower", -0.2))), 9);
    }

    [Fact]
    public void No_Loop_When_There_Is_No_Common_Repeat_Or_It_Is_Not_Whole_Frames()
    {
        var incommensurate = Anim(Track("BulbPower", 0.1), Track("JuliaC", 0.1 * Math.PI));
        Assert.True(double.IsPositiveInfinity(AnimationLoop.LoopSeconds(incommensurate)));
        Assert.Equal(0, AnimationLoop.LoopFrames(incommensurate, 30));
        // 0.3 Hz repeats every 3.33 s: 100 frames at 30 frames/s, 83.3 at 25 (no exact loop).
        var a = Anim(Track("BulbPower", 0.3));
        Assert.Equal(100, AnimationLoop.LoopFrames(a, 30));
        Assert.Equal(0, AnimationLoop.LoopFrames(a, 25));
    }

    // Independent check of the loop claim: the pose at k + L equals the pose at k.
    [Fact]
    public void Frame_K_Plus_Loop_Has_The_Pose_Of_Frame_K()
    {
        var a = Anim(Track("HenonHeilesEnergy", 0.1, AnimationMode.Sine, 0.1, 0.2),
                     Track("JuliaC", 0.25, AnimationMode.Lissajous, 0.3, 0.3),
                     Track("BulbPower", 0.5, AnimationMode.Triangle, 2, 9));
        const double fps = 30;
        int loop = AnimationLoop.LoopFrames(a, fps);
        Assert.Equal(600, loop);   // 10 s, 4 s, 2 s → 20 s
        foreach (int k in new[] { 1, 7, 150, 299, 599 })
        {
            var p = new FractalParameters();
            var q = new FractalParameters();
            a.ApplyAt(p, AnimationLoop.FrameTime(k, fps));
            a.ApplyAt(q, AnimationLoop.FrameTime(k + loop, fps));
            Assert.Equal(p.HenonHeilesEnergy, q.HenonHeilesEnergy, 9);
            Assert.Equal(p.JuliaC.Real, q.JuliaC.Real, 9);
            Assert.Equal(p.JuliaC.Imaginary, q.JuliaC.Imaginary, 9);
            Assert.Equal(p.BulbPower, q.BulbPower, 9);
        }
    }

    // ── Frame cache ──────────────────────────────────────────────────────────

    private static uint[] Marked(int w, int h, long gen, int frame)
        => Enumerable.Repeat((uint)(gen << 20 | (uint)frame), w * h).ToArray();

    [Fact]
    public void A_Loop_That_Fits_Is_Cached_Once_And_Never_Rendered_Again()
    {
        const int w = 8, h = 4, loop = 12;
        int renders = 0;
        using var cache = new AnimationFrameCache((k, _) => { Interlocked.Increment(ref renders); return Marked(w, h, 0, k); },
            w, h, loop, AnimationFrameCache.FrameBytes(w, h) * 64);
        Assert.True(WaitUntil(() => cache.Stats.LoopComplete), "the loop never filled");
        for (int k = 0; k < 3 * loop; k++)
        {
            cache.SetPlayhead(k);
            Assert.True(cache.TryGet(k, out var px));
            Assert.Equal((uint)(k % loop), px[0]);
        }
        Thread.Sleep(100);
        Assert.Equal(loop, Volatile.Read(ref renders));
        Assert.Equal(0, cache.Stats.Evicted);
    }

    [Fact]
    public void The_Cache_Never_Holds_More_Than_Its_Budget()
    {
        const int w = 8, h = 4, loop = 20, cap = 5;
        long frame = AnimationFrameCache.FrameBytes(w, h);
        using var cache = new AnimationFrameCache((k, _) => Marked(w, h, 0, k), w, h, loop, frame * cap + frame / 2);
        Assert.Equal(cap, cache.Capacity);
        long maxBytes = 0;
        for (int k = 0; k < 2 * loop; k++)
        {
            cache.SetPlayhead(k);
            Assert.True(WaitUntil(() => cache.TryGet(k, out _)), $"frame {k} never cached");
            var s = cache.Stats;
            maxBytes = Math.Max(maxBytes, s.Bytes);
            Assert.True(s.Cached <= cap, $"{s.Cached} frames held, capacity {cap}");
        }
        Assert.True(maxBytes <= frame * cap + frame / 2, $"held {maxBytes} bytes");
        Assert.True(cache.Stats.Evicted > 0, "playing past the capacity must evict");
        Assert.False(cache.Stats.LoopComplete);
    }

    [Fact]
    public void Straight_Playback_Evicts_The_Frames_Behind_The_Playhead()
    {
        const int w = 4, h = 4, cap = 4;
        long frame = AnimationFrameCache.FrameBytes(w, h);
        using var cache = new AnimationFrameCache((k, _) => Marked(w, h, 0, k), w, h, 0, frame * cap);
        Assert.True(WaitUntil(() => cache.Stats.Ahead == cap));
        cache.SetPlayhead(10);
        Assert.True(WaitUntil(() => Enumerable.Range(10, cap).All(k => cache.TryGet(k, out _))));
        Assert.False(cache.TryGet(0, out _));
        Assert.True(cache.Stats.Cached <= cap);
    }

    [Fact]
    public void A_Reset_Drops_The_Frame_In_Flight_And_Serves_Only_New_Frames()
    {
        const int w = 4, h = 4;
        using var gate = new ManualResetEventSlim(false);
        using var started = new ManualResetEventSlim(false);
        long currentGen = 0;
        var seen = new ConcurrentBag<uint>();
        AnimationFrameCache.FrameRenderer Renderer(long gen) => (k, ct) =>
        {
            if (gen == 0) { started.Set(); gate.Wait(); }   // the old frame is still rendering at the reset
            return Marked(w, h, gen, k);
        };
        using var cache = new AnimationFrameCache(Renderer(0), w, h, 4, AnimationFrameCache.FrameBytes(w, h) * 16);
        Assert.True(started.Wait(Patience));
        long oldGen = cache.Generation;
        currentGen = cache.Reset(Renderer(1), w, h, 4);
        Assert.NotEqual(oldGen, currentGen);
        gate.Set();   // the old render finishes after the reset

        Assert.True(WaitUntil(() => cache.Stats.LoopComplete));
        for (int k = 0; k < 4; k++)
        {
            Assert.True(cache.TryGet(k, out var px));
            Assert.Equal(1u, px[0] >> 20);                         // never the old settings' frame
            Assert.False(cache.TryGet(k, oldGen, out _));         // nor through the old generation
        }
    }

    [Fact]
    public void A_Failing_Render_Stops_The_Worker_Until_A_Reset()
    {
        int calls = 0;
        using var cache = new AnimationFrameCache((_, _) => { Interlocked.Increment(ref calls); throw new InvalidOperationException("boom"); },
            4, 4, 0, 4096);
        Assert.True(WaitUntil(() => cache.LastError != null));
        Thread.Sleep(300);
        Assert.Equal(1, Volatile.Read(ref calls));
        cache.Reset((k, _) => Marked(4, 4, 1, k), 4, 4, 0);
        Assert.True(WaitUntil(() => cache.TryGet(0, out _)));
        Assert.Null(cache.LastError);
    }

    // ── Frames: parity with the batch video's pose rule ──────────────────────

    private static PosterRequest JuliaRequest(FractalParameters p) => new()
    {
        FractalType = FractalType.Julia,
        CenterX = 0, CenterY = 0, Zoom = 1.0, MaxIterations = 96,
        Width = 48, Height = 32,
        ColorMap = ColorPalette.BuiltIns[0],
        Quality = QualityPreset.Standard,
        FractalParameters = p,
        Path = string.Empty, Format = ImageFileFormat.Png,
    };

    private static FractalParameters JuliaParams() => new() { JuliaC = new Complex(-0.8, 0.156), EscapeIterationScale = 1.0 };

    // Batch (BatchRenderer --animation): one parameter object per run, the frame's pose
    // applied onto it with ApplyAt(fp, frame / fps), then rendered. The cache renders from a
    // Clone of the base parameters; both must give the same bytes.
    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(17)]
    public void A_Cached_Frame_Equals_The_Batch_Video_Frame_At_The_Same_Time(int frame)
    {
        const double fps = 24;
        var a = Anim(Track("JuliaC", 0.5, AnimationMode.Lissajous, 0.7885, 0.7885));
        var cached = AnimationLookAheadFrames.Render(JuliaRequest(JuliaParams()), a, frame, fps, CancellationToken.None);

        var batchFp = JuliaParams();
        a.ApplyAt(batchFp, frame / fps);
        var batch = PosterRenderer.RenderToPixels(JuliaRequest(batchFp), CancellationToken.None, out _, out _);
        Assert.Equal(batch, cached);

        // The animation moves the frame (else the parity above proves nothing), and
        // frame 0 is the base parameters untouched, as the batch's first frame.
        var still = PosterRenderer.RenderToPixels(JuliaRequest(JuliaParams()), CancellationToken.None, out _, out _);
        Assert.Equal(frame == 0, still.SequenceEqual(cached));
    }

    [Fact]
    public void A_Physics_Frame_Equals_The_Batch_Video_Frame()
    {
        static FractalParameters P() => new() { HenonHeilesEnergy = 0.14, HenonHeilesMaxTime = 40 };
        PosterRequest Req(FractalParameters p) => new()
        {
            FractalType = FractalType.HenonHeilesBasins,
            CenterX = 0, CenterY = -0.1, Zoom = 0.9, MaxIterations = 64,
            Width = 40, Height = 28, ColorMap = ColorPalette.BuiltIns[0], Quality = QualityPreset.Standard,
            FractalParameters = p, Path = string.Empty, Format = ImageFileFormat.Png,
        };
        var a = Anim(Track("HenonHeilesEnergy", 0.25, AnimationMode.Sine, 0.12, 0.16));
        var cached = AnimationLookAheadFrames.Render(Req(P()), a, 3, 10, CancellationToken.None);
        var batchFp = P();
        a.ApplyAt(batchFp, 3 / 10.0);
        Assert.Equal(PosterRenderer.RenderToPixels(Req(batchFp), CancellationToken.None, out _, out _), cached);
        Assert.False(PosterRenderer.RenderToPixels(Req(P()), CancellationToken.None, out _, out _).SequenceEqual(cached));
    }

    // ── Fingerprint ──────────────────────────────────────────────────────────

    [Fact]
    public void The_Fingerprint_Changes_With_The_Settings_And_Only_Then()
    {
        var p = JuliaParams();
        var req = JuliaRequest(p);
        string? f0 = AnimationLookAheadFrames.Fingerprint(req);
        Assert.NotNull(f0);
        Assert.Equal(f0, AnimationLookAheadFrames.Fingerprint(JuliaRequest(JuliaParams())));   // same settings, new objects
        Assert.NotEqual(f0, AnimationLookAheadFrames.Fingerprint(req with { Width = 64 }));
        Assert.NotEqual(f0, AnimationLookAheadFrames.Fingerprint(req with { Brightness = 10 }));
        Assert.NotEqual(f0, AnimationLookAheadFrames.Fingerprint(req with { ColorMap = ColorPalette.BuiltIns[1] }));
        var p2 = JuliaParams();
        p2.EscapeIterationScale = 1.5;
        Assert.NotEqual(f0, AnimationLookAheadFrames.Fingerprint(JuliaRequest(p2)));
        var p3 = JuliaParams();
        var fx = p3.Lighting;
        fx.UseGpuRender = !fx.UseGpuRender;   // a field of a struct parameter
        p3.Lighting = fx;
        Assert.NotEqual(f0, AnimationLookAheadFrames.Fingerprint(JuliaRequest(p3)));
    }

    // ── Settings ─────────────────────────────────────────────────────────────

    [Fact]
    public void The_Settings_Round_Trip_And_An_Old_File_Leaves_Look_Ahead_Off()
    {
        var opts = new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase };
        var s = new AnimationSettings
        {
            AnimatedParamCeilingOverride = 7, LookAheadEnabled = true, LookAheadMode = AnimationLookAheadMode.Drop,
            LookAheadBudgetMb = 4096, LookAheadFps = 24,
        };
        var back = System.Text.Json.JsonSerializer.Deserialize<AnimationSettings>(System.Text.Json.JsonSerializer.Serialize(s, opts), opts)!;
        Assert.Equal((7, true, AnimationLookAheadMode.Drop, 4096, 24),
            (back.AnimatedParamCeilingOverride, back.LookAheadEnabled, back.LookAheadMode, back.LookAheadBudgetMb, back.LookAheadFps));
        var old = System.Text.Json.JsonSerializer.Deserialize<AnimationSettings>("{ \"animatedParamCeilingOverride\": 5 }", opts)!;
        Assert.False(old.LookAheadEnabled);
        Assert.Equal((AnimationLookAheadMode.Wait, 0, AnimationSettings.DefaultLookAheadFps, AnimationLookAheadQuality.Live),
            (old.LookAheadMode, old.LookAheadBudgetMb, old.LookAheadFps, old.LookAheadQuality));
    }

    // ── Fitting the loop in the budget (RTX 5080 smoke: 750-frame loops never fit 1 GB) ──

    [Fact]
    public void The_Automatic_Budget_Is_A_Quarter_Of_Memory_Within_Bounds()
    {
        const long GB = 1L << 30;
        Assert.Equal(16384, AnimationSettings.ResolveLookAheadBudgetMb(0, 128 * GB));
        Assert.Equal(16384, AnimationSettings.ResolveLookAheadBudgetMb(0, 64 * GB));
        Assert.Equal(8192, AnimationSettings.ResolveLookAheadBudgetMb(0, 32 * GB));
        Assert.Equal(512, AnimationSettings.ResolveLookAheadBudgetMb(0, 1 * GB));
        Assert.Equal(AnimationSettings.DefaultLookAheadBudgetMb, AnimationSettings.ResolveLookAheadBudgetMb(0, 0));
        Assert.Equal(2048, AnimationSettings.ResolveLookAheadBudgetMb(2048, 64 * GB));   // a set value wins
        Assert.Equal(AnimationSettings.MinLookAheadBudgetMb, AnimationSettings.ResolveLookAheadBudgetMb(10, 64 * GB));
        Assert.Equal(0, new AnimationSettings().LookAheadBudgetMb);
    }

    [Theory]
    [InlineData(1920, 1080, 750, 1024)]
    [InlineData(2560, 1440, 750, 1024)]
    [InlineData(3840, 2160, 750, 8192)]
    [InlineData(1920, 1080, 750, 16384)]
    public void The_Frame_Size_Fits_The_Whole_Loop_In_The_Budget(int w, int h, int loop, int mb)
    {
        long budget = (long)mb << 20;
        var (cw, ch) = AnimationFrameCache.FitFrameSize(w, h, loop, budget);
        bool fitsFull = AnimationFrameCache.CapacityFor(w, h, budget) >= loop;
        if (fitsFull)
            Assert.Equal((w, h), (cw, ch));
        else
        {
            Assert.True(AnimationFrameCache.CapacityFor(cw, ch, budget) >= loop, $"{cw}x{ch} holds too few frames");
            Assert.True(cw < w && ch < h);
            Assert.InRange(cw / (double)ch, w / (double)h * 0.98, w / (double)h * 1.02);
            // As large as fits: 2% bigger would not.
            Assert.True(AnimationFrameCache.CapacityFor((int)(cw * 1.02) + 1, (int)(ch * 1.02) + 1, budget) < loop);
        }
    }

    [Fact]
    public void A_Loop_That_Cannot_Fit_Stops_At_The_Smallest_Scale_And_No_Loop_Keeps_The_Size()
    {
        var (cw, ch) = AnimationFrameCache.FitFrameSize(1920, 1080, 100000, 64L << 20);
        Assert.Equal(((int)(1920 * AnimationFrameCache.MinFitScale), (int)(1080 * AnimationFrameCache.MinFitScale)), (cw, ch));
        Assert.Equal((1920, 1080), AnimationFrameCache.FitFrameSize(1920, 1080, 0, 64L << 20));
    }

    [Theory]
    [InlineData(750, 32)]
    [InlineData(64, 16)]
    [InlineData(40, 8)]
    [InlineData(20, 4)]
    [InlineData(7, 1)]
    [InlineData(1, 1)]
    public void The_First_Pass_Caches_Every_Nth_Frame(int loop, int stride)
        => Assert.Equal(stride, AnimationFrameCache.CoarseStride(loop));

    [Fact]
    public void A_Loop_That_Fits_Fills_Coarse_To_Fine()
    {
        const int w = 4, h = 4, loop = 64;
        var order = new ConcurrentQueue<int>();
        using var cache = new AnimationFrameCache((k, _) => { order.Enqueue(k); return Marked(w, h, 0, k); }, w, h, loop, 1L << 20);
        Assert.True(WaitUntil(() => cache.Stats.LoopComplete));
        var o = order.ToArray();
        Assert.Equal(loop, o.Length);
        Assert.Equal(new[] { 0, 16, 32, 48 }, o.Take(4).ToArray());
        Assert.Equal(new[] { 8, 24, 40, 56 }, o.Skip(4).Take(4).ToArray());
        Assert.All(o.Skip(8).Take(8), k => Assert.Equal(4, k % 8));
        Assert.Equal(1, cache.Stats.Stride);
    }

    [Fact]
    public void Resize_Bilinear_Keeps_Flat_Colour_And_Interpolates_Between_Pixels()
    {
        var flat = Enumerable.Repeat(0xFF336699u, 6).ToArray();
        var big = new uint[24 * 12];
        FracturingFog.Abstractions.Imaging.ImageResampler.ResizeBilinear(flat, 3, 2, big, 24, 12);
        Assert.All(big, px => Assert.Equal(0xFF336699u, px));
        // Black and white side by side: the middle of the upscaled row is mid grey, the
        // ends keep their colours.
        var bw = new[] { 0xFF000000u, 0xFFFFFFFFu };
        var row = new uint[8];
        FracturingFog.Abstractions.Imaging.ImageResampler.ResizeBilinear(bw, 2, 1, row, 8, 1);
        Assert.Equal(0xFF000000u, row[0]);
        Assert.Equal(0xFFFFFFFFu, row[7]);
        Assert.InRange((int)(row[3] & 0xFF), 90, 165);
        for (int i = 1; i < 8; i++) Assert.True((row[i] & 0xFF) >= (row[i - 1] & 0xFF));
        Assert.Equal("40 s", AnimationLookAheadPlayer.Duration(40));
        Assert.Equal("3 min", AnimationLookAheadPlayer.Duration(185));
        Assert.Equal("1 h 5 min", AnimationLookAheadPlayer.Duration(3900));
    }

    // ── FractalParameters.Clone: every frame renders from a clone ───────────

    [Fact]
    public void Clone_Copies_Every_Settable_Parameter()
    {
        var src = new FractalParameters();
        var props = typeof(FractalParameters).GetProperties()
            .Where(pi => pi.CanRead && pi.CanWrite && pi.GetIndexParameters().Length == 0
                && pi.GetSetMethod() != null && pi.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), true).Length == 0)
            .ToList();
        var touched = new List<System.Reflection.PropertyInfo>();
        foreach (var pi in props)
        {
            object? cur = pi.GetValue(src);
            object? next = NonDefault(pi.PropertyType, cur);
            if (next == null) continue;
            try { pi.SetValue(src, next); } catch { continue; }
            if (!Equals(pi.GetValue(src), cur)) touched.Add(pi);   // the setter took it
        }
        Assert.True(touched.Count > 200, $"only {touched.Count} parameters could be varied");
        var clone = src.Clone();
        var missed = touched.Where(pi => !Equals(pi.GetValue(src), pi.GetValue(clone))).Select(pi => pi.Name).ToList();
        Assert.True(missed.Count == 0, "Clone drops: " + string.Join(", ", missed));
    }

    private static object? NonDefault(Type t, object? cur)
    {
        if (t == typeof(bool)) return !(bool)cur!;
        if (t == typeof(int)) return (int)cur! + 3;
        if (t == typeof(long)) return (long)cur! + 3;
        if (t == typeof(float)) return (float)cur! + 0.125f;
        if (t == typeof(double)) return (double.IsFinite((double)cur!) ? (double)cur! : 0) + 0.0625;
        if (t == typeof(uint)) return (uint)cur! ^ 0x00123456u;
        if (t == typeof(string)) return (string?)cur + "x";
        if (t == typeof(Complex)) return (Complex)cur! + new Complex(0.0625, -0.03125);
        if (t.IsEnum)
        {
            var vals = Enum.GetValues(t);
            if (vals.Length < 2) return null;
            int i = Array.IndexOf(vals, cur);
            return vals.GetValue((i + 1) % vals.Length);
        }
        return null;
    }
}
