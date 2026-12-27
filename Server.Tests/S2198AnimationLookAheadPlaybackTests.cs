// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2198 — the look-ahead player's timing: Wait shows every frame and holds at the first
// uncached one, Drop keeps real time and aims its renders ahead, a change notice retires
// the old frames, and a cached loop plays at the frame rate. Timing-sensitive: these run
// after the parallel phase (a loaded test host starves the player's threads).

using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Models;
using FracturingFog.Rendering;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(LiveRenderHostCollection.Name)]
public sealed class S2198AnimationLookAheadPlaybackTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private static AnimationTrack Track(string param, double hz) => new()
    {
        ParamName = param, FrequencyHz = hz, Mode = AnimationMode.Sine, Min = 0, Max = 1, Enabled = true,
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

    private static uint[] Marked(int w, int h, long gen, int frame)
        => Enumerable.Repeat((uint)(gen << 20 | (uint)frame), w * h).ToArray();

    // ── Player ───────────────────────────────────────────────────────────────

    private static AnimationSettings Settings(int fps, AnimationLookAheadMode mode = AnimationLookAheadMode.Wait, int mb = 64)
        => new() { LookAheadEnabled = true, LookAheadFps = fps, LookAheadMode = mode, LookAheadBudgetMb = mb };

    // Two tracks with no common repeat: no loop, so the animation plays straight and the
    // Wait / Drop choice applies (a loop that fits fills coarse to fine in real time instead).
    private static AnimationData Straight() => Anim(Track("BulbPower", 1), Track("EscapeIterationScale", Math.Sqrt(2)));

    // Renders slower than the frame period (80 ms against 50 ms): the warm-up is where
    // Wait and Drop differ.
    private static int[] FirstShown(AnimationLookAheadMode mode, int count) => FirstShown(mode, count, out _);

    private static int[] FirstShown(AnimationLookAheadMode mode, int count, out long firstMs)
    {
        const int w = 4, h = 4;
        var shown = new ConcurrentQueue<uint>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long first = -1;
        var a = Straight();
        using var player = new AnimationLookAheadPlayer(
            () => new AnimationLookAheadPlayer.Source(w, h, "x", (k, _) => { Thread.Sleep(80); return Marked(w, h, 0, k); }),
            (px, _, _) => { Interlocked.CompareExchange(ref first, sw.ElapsedMilliseconds, -1); shown.Enqueue(px[0]); },
            a, Settings(20, mode));
        Assert.Equal(0, player.LoopFrames);
        Assert.True(WaitUntil(() => shown.Count >= count));
        firstMs = Interlocked.Read(ref first);
        return shown.ToArray().Take(count).Select(v => (int)(v & 0xFFFFF)).ToArray();
    }

    [Fact]
    public void Wait_Mode_Shows_Every_Frame_In_Order()
    {
        var seq = FirstShown(AnimationLookAheadMode.Wait, 15, out long firstMs);
        Assert.Equal(0, seq[0]);
        // Frame 0 as soon as it is rendered (~0.1 s), not after a clock that ran on.
        Assert.True(firstMs < 900, $"first frame after {firstMs} ms");
        for (int i = 1; i < seq.Length; i++)
            Assert.Equal(seq[i - 1] + 1, seq[i]);
    }

    // The player is late (here its present stalls for 250 ms, five frame periods, while a
    // render takes 300 ms): Wait must hold at the next frame not yet cached, not jump past it.
    [Fact]
    public void Wait_Mode_Holds_At_The_Next_Uncached_Frame_After_A_Stall()
    {
        const int w = 4, h = 4;
        var shown = new ConcurrentQueue<int>();
        var a = Straight();
        using var player = new AnimationLookAheadPlayer(
            () => new AnimationLookAheadPlayer.Source(w, h, "x", (k, _) => { Thread.Sleep(300); return Marked(w, h, 0, k); }),
            (px, _, _) =>
            {
                int k = (int)(px[0] & 0xFFFFF);
                shown.Enqueue(k);
                if (k == 1) Thread.Sleep(250);
            },
            a, Settings(20));
        Assert.True(WaitUntil(() => shown.Count >= 5));
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, shown.Take(5).ToArray());
    }

    // #1245 — the user's pause: the frame on screen stays, and playback goes on with the next one.
    [Fact]
    public void Held_Playback_Shows_Nothing_New_And_Goes_On_From_There()
    {
        const int w = 4, h = 4;
        var shown = new ConcurrentQueue<int>();
        using var player = new AnimationLookAheadPlayer(
            () => new AnimationLookAheadPlayer.Source(w, h, "x", (k, _) => Marked(w, h, 0, k)),
            (px, _, _) => shown.Enqueue((int)(px[0] & 0xFFFFF)), Straight(), Settings(20));
        Assert.True(WaitUntil(() => shown.Count >= 3));
        player.Held = true;
        Thread.Sleep(200);                     // a frame due when it was set may still land
        int held = shown.Count;
        Thread.Sleep(500);                     // ten frame periods
        Assert.Equal(held, shown.Count);
        player.Held = false;
        Assert.True(WaitUntil(() => shown.Count >= held + 3));
        // From the held frame, not from where the clock would have been (14 frames on). A late
        // tick may pass a frame, as in normal playback.
        var seq = shown.ToArray();
        Assert.InRange(seq[held] - seq[held - 1], 1, 4);
    }

    [Fact]
    public void Drop_Mode_Keeps_Real_Time_And_Skips_Frames_Not_Ready()
    {
        var seq = FirstShown(AnimationLookAheadMode.Drop, 6, out long firstMs);
        // Frames land during the warm-up: the worker aims where the playhead will be when
        // a render is done (a render takes ~2 frame periods here), not where it is.
        Assert.True(firstMs < 900, $"first frame after {firstMs} ms");
        Assert.True(Enumerable.Range(1, seq.Length - 1).Any(i => seq[i] - seq[i - 1] > 1),
            "no frame skipped: " + string.Join(",", seq));
    }

    // RTX 5080 smoke: with Wait, a heavy loop crawled at one frame per render (1/30 s of
    // animation each) while the loop filled. A loop that fits fills coarse to fine and plays
    // in real time: the whole animation shows (in steps) after one pass. Renders take 200 ms
    // against a 50 ms frame period; frame-by-frame Wait would reach about frame 10 in 2 s.
    [Fact]
    public void A_Loop_That_Fits_Plays_In_Real_Time_While_It_Fills_Coarse_To_Fine()
    {
        const int w = 4, h = 4;
        var shown = new ConcurrentQueue<int>();
        var rendered = new ConcurrentQueue<int>();
        var a = Anim(Track("BulbPower", 0.5));   // 2 s loop: 40 frames at 20 frames/s
        using var player = new AnimationLookAheadPlayer(
            () => new AnimationLookAheadPlayer.Source(w, h, "x", (k, _) => { rendered.Enqueue(k); Thread.Sleep(200); return Marked(w, h, 0, k); }),
            (px, _, _) => shown.Enqueue((int)(px[0] & 0xFFFFF)), a, Settings(20));
        Assert.Equal(40, player.LoopFrames);
        Assert.True(player.Stats.LoopFits);
        int stride = AnimationFrameCache.CoarseStride(40);
        Assert.Equal(8, stride);
        Thread.Sleep(2500);
        var r = rendered.ToArray();
        Assert.True(r.Length >= 5, $"only {r.Length} renders");
        Assert.True(r.Take(5).All(k => k % stride == 0), "first pass not every 8th frame: " + string.Join(",", r));
        var s = shown.ToArray();
        Assert.True(s.Any(k => k >= 24), "playback did not run in real time: " + string.Join(",", s));
        // The first frames shown are the first pass's (later the finer passes fill in).
        Assert.True(s.Take(4).All(k => k % stride == 0), "shown: " + string.Join(",", s));
        Assert.True(player.Stats.Stride >= 1 && player.Stats.Stride <= stride, $"stride {player.Stats.Stride}");
    }

    [Fact]
    public void After_A_Change_Notice_No_Old_Frame_Is_Presented()
    {
        const int w = 4, h = 4;
        long setting = 1;
        var shown = new ConcurrentQueue<(long Stamp, uint Px)>();
        long stamp = 0;
        var a = Anim(Track("BulbPower", 2));
        using var player = new AnimationLookAheadPlayer(
            () =>
            {
                long s = Interlocked.Read(ref setting);
                return new AnimationLookAheadPlayer.Source(w, h, "setting=" + s, (k, _) => Marked(w, h, s, k));
            },
            (px, _, _) => shown.Enqueue((Interlocked.Read(ref stamp), px[0])), a, Settings(30));
        Assert.True(WaitUntil(() => shown.Count >= 10));

        Interlocked.Exchange(ref setting, 2);
        player.NotifyChanged();
        Interlocked.Exchange(ref stamp, 1);   // everything presented from here on is after the notice
        Assert.True(WaitUntil(() => shown.Count(e => e.Stamp == 1) >= 10), "playback did not resume");
        Assert.All(shown.Where(e => e.Stamp == 1), e => Assert.Equal(2u, e.Px >> 20));
    }

    [Fact]
    public void A_Change_Notice_With_The_Same_Settings_Keeps_The_Cache()
    {
        const int w = 4, h = 4;
        int renders = 0;
        var a = Anim(Track("BulbPower", 2));   // 15 frames at 30 frames/s
        using var player = new AnimationLookAheadPlayer(
            () => new AnimationLookAheadPlayer.Source(w, h, "same", (k, _) => { Interlocked.Increment(ref renders); return Marked(w, h, 0, k); }),
            (_, _, _) => { }, a, Settings(30));
        Assert.True(WaitUntil(() => player.Stats.LoopComplete));
        long gen = player.Generation;
        player.NotifyChanged();
        int before = player.Presented;
        Assert.True(WaitUntil(() => player.Presented > before + 5), "playback did not resume");
        Assert.Equal(gen, player.Generation);
        Assert.Equal(15, Volatile.Read(ref renders));
    }

    [Fact]
    public void A_Cached_Loop_Plays_At_The_Frame_Rate()
    {
        const int w = 4, h = 4;
        var a = Anim(Track("BulbPower", 1));   // 30 frames at 30 frames/s
        using var player = new AnimationLookAheadPlayer(
            () => new AnimationLookAheadPlayer.Source(w, h, "x", (k, _) => Marked(w, h, 0, k)),
            (_, _, _) => { }, a, Settings(30));
        Assert.True(WaitUntil(() => player.Stats.LoopComplete));
        int p0 = player.Presented;
        Thread.Sleep(1000);
        int perSecond = player.Presented - p0;
        // 30 a second when the machine keeps up; a loaded test host still shows most.
        Assert.InRange(perSecond, 15, 31);
    }
}
