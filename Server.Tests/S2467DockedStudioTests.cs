// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2467: one mailbox for several views (the render window and an editor with the render docked), and the
// renderer in between when the two have different sizes. The windows are tested in UI.Tests
// (DockedStudioTests), the real app by --rendersurfaceprobe.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FracturingFog.Models;
using FracturingFog.Render;
using Xunit;
using static FracturingFog.Server.Tests.S2439RenderSurfaceTests;

namespace FracturingFog.Server.Tests;

public sealed class S2467DockedStudioTests
{
    private const PictureMailbox.Rank Window = PictureMailbox.Rank.Window, Docked = PictureMailbox.Rank.Docked, Extra = PictureMailbox.Rank.Extra;
    private static uint[] Fill(int n, uint v) { var b = new uint[n]; Array.Fill(b, v); return b; }
    private static uint Number(PictureMailbox.Reader r) => r.Held!.Pixels[0] & 0xFFFFFF;

    [Fact]
    public void A_picture_is_copied_once_for_all_views()
    {
        var box = new PictureMailbox();
        var views = new[] { box.Open(Window), box.Open(Docked), box.Open(Extra) };
        foreach (var v in views) v.Start();
        box.Write(Fill(64, 1), 8, 8); box.Hand(false);
        Assert.All(views, v => Assert.True(v.Take()));
        Assert.All(views, v => Assert.Same(views[0].Held, v.Held));
        Assert.All(views, v => Assert.False(v.Take()));
    }

    [Fact]
    public void A_view_that_opens_later_gets_the_newest_picture_at_once()
    {
        var box = new PictureMailbox();
        Assert.False(box.HasPicture);
        var main = box.Open(Window); main.Start();
        box.Write(Fill(64, 7), 8, 8); box.Hand(false);
        Assert.True(main.Take());
        Assert.True(box.HasPicture);
        var late = box.Open(Docked); late.Start();
        Assert.Equal(PictureMailbox.Turn.Draw, late.Next(box.Time.GetTimestamp()));
        Assert.True(late.Take());
        Assert.Equal(7u, Number(late));

        box.Missed();                                                    // one went by that nobody here showed
        Assert.False(box.HasPicture);
        var later = box.Open(Docked); later.Start();
        Assert.False(later.Take());                                      // so the old one is not passed off as new
        Assert.Equal(7u, Number(late));                                  // but stays where it is on show
    }

    [Fact]
    public async Task The_writer_waits_for_the_docked_view_alone()
    {
        var box = new PictureMailbox { Time = new HandClock() };         // stands still: nobody is given up
        var main = Awake(box, 100); var small = Awake(box, 100, Extra); var docked = Awake(box, 100, Docked);
        await Done(Hand(box, 1, pace: false));
        Assert.True(docked.Take());
        for (uint i = 2; i < 6; i++)
        {
            var t = Hand(box, i);
            await Waits(box, t, i);
            Assert.True(docked.Take());
            await Done(t);                                               // the others have taken none since the first
        }
        Assert.True(main.Take());
        Assert.Equal(5u, Number(main));                                  // and show the newest when their turn comes
        docked.Stop();                                                   // undocked: the render window again
        var last = Hand(box, 6);
        await Waits(box, last, 6);
        Assert.True(small.Take());                                       // a small preview does not count
        await Waits(box, last, 6);
        Assert.True(main.Take());
        await Done(last);
        main.Stop();
        for (uint i = 7; i < 10; i++) await Done(Hand(box, i));          // nobody but the preview: no waiting
    }

    [Fact]
    public async Task A_docked_view_that_is_covered_leaves_the_pace_to_the_render_window()
    {
        var clock = new HandClock();
        var box = new PictureMailbox { Time = clock };
        var main = Awake(box, 100); var docked = Awake(box, 100, Docked);
        await Done(Hand(box, 1, pace: false));
        Assert.True(main.Take());
        var t = Hand(box, 2);
        await Waits(box, t, 1);
        for (var w = Stopwatch.StartNew(); !t.IsCompleted && w.ElapsedMilliseconds < 30000; await Task.Delay(10)) clock.Pass(TimeSpan.FromMilliseconds(PictureMailbox.GiveUpMs + 1));
        await Done(t);
        Assert.True(main.Take());
        var next = Hand(box, 3);
        await Waits(box, next, 3);
        Assert.True(main.Take());                                        // the render window's turn is enough now
        await Done(next);
        Assert.True(docked.Take());                                      // uncovered
        var after = Hand(box, 4);
        await Waits(box, after, 4);
        Assert.True(main.Take());
        await Waits(box, after, 4);
        Assert.True(docked.Take());
        await Done(after);
    }

    // The slow view draws the same picture for several turns of the quick one, while the writer goes on.
    [Fact]
    public async Task No_view_sees_a_picture_change_under_it()
    {
        const int w = 160, h = 90, frames = 200;
        var box = new PictureMailbox { Time = new HandClock() };
        using var stop = new CancellationTokenSource();
        var wrong = new List<string>();
        Task<int> View(PictureMailbox.Rank rank, int holdMs)
        {
            var r = box.Open(rank);
            r.Start();
            return Task.Run(() =>
            {
                int shown = 0;
                for (bool last = false; !last;)
                {
                    last = stop.IsCancellationRequested;
                    if (r.Next(box.Time.GetTimestamp()) == PictureMailbox.Turn.Draw && r.Take()) shown++;
                    uint first = r.Held is { Width: > 0 } p0 ? p0.Pixels[0] : 0;
                    Thread.Sleep(holdMs);
                    if (r.Held is { Width: > 0 } p && p.Pixels.AsSpan(0, w * h).ContainsAnyExcept(first)) lock (wrong) wrong.Add($"{rank} after {shown}");
                }
                Assert.Equal((uint)frames, r.Held!.Pixels[0] & 0xFFFFFF);  // the last one is always shown
                int n = shown;
                r.Close();
                return n;
            });
        }
        var quick = View(Docked, 1); var slow = View(Window, 45); var small = View(Extra, 5);
        var a = new uint[w * h];
        for (int i = 1; i <= frames; i++) { Array.Fill(a, (uint)i); box.Write(a, w, h); box.Hand(pace: true); }
        await stop.CancelAsync();
        int[] n = await Task.WhenAll(quick, slow, small).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Empty(wrong);
        Assert.Equal(frames, n[0]);                                      // the one that is waited for misses none
        Assert.InRange(n[1], 1, frames - 1);                             // the slow one held nobody up
        Assert.False(box.Wanted);
    }

    [Fact]
    public void A_stopped_view_is_not_woken_and_nothing_is_kept_for_a_closed_one()
    {
        var box = new PictureMailbox();
        int woken = 0;
        var main = box.Open(Window); main.WakeRequested = () => woken++;
        main.Stop();
        Assert.False(box.Wanted);
        box.Write(Fill(64, 1), 8, 8); box.Hand(false);
        Assert.Equal(0, woken);
        main.Expect();
        Assert.True(box.Wanted);
        box.Write(Fill(64, 2), 8, 8); box.Hand(false);
        Assert.Equal(1, woken);
        main.Start();

        var held = new List<WeakReference>();
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void OpenAndClose()
        {
            var views = Enumerable.Range(0, 4).Select(_ => box.Open(Docked)).ToArray();
            for (uint i = 0; i < 4; i++)
            {
                box.Write(Fill(64, 10 + i), 8, 8); box.Hand(false);
                views[i].Start(); views[i].Take();
                held.Add(new WeakReference(views[i].Held));
            }
            Assert.Equal([10u, 11, 12, 13], views.Select(Number));
            foreach (var v in views) v.Close();
        }
        OpenAndClose();
        box.Write(Fill(64, 20), 8, 8); box.Hand(false);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        Assert.True(held.Count(r => r.IsAlive) <= 3, "one view: three pictures");
        Assert.True(main.Take());
        Assert.Equal(20u, Number(main));
    }

    // ── windows ─────────────────────────────────────────────────────────

    // A window that belongs to the render window itself is gone while that is minimised.
    [Fact]
    public void Tool_windows_are_shown_through_the_stage()
    {
        var root = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (!System.IO.File.Exists(System.IO.Path.Combine(root!.FullName, "FracturingFogCLD.sln"))) root = root.Parent;
        string Read(string f) => System.IO.File.ReadAllText(System.IO.Path.Combine(root.FullName, f));
        IEnumerable<string> All(string f, string pattern) => System.Text.RegularExpressions.Regex.Matches(Read(f), pattern).Select(m => m.Groups[1].Value);
        // The little ones at the corners of the render window go and come with it.
        Assert.Equal(["_miniDepthWin", "_miniMapWin", "_postFxHudWin", "_rayInsetWin", "_sceneDebugWin"],
            All("UI.Avalonia/Views/MainWindow.axaml.cs", @"(\w+)\.Show\(this\)").Order());
        foreach (string f in new[] { "Hosting/AvaloniaDialogs.cs", "Hosting/AvaloniaShellBootstrap.cs" })
            Assert.Empty(All(f, @"(\w+\((?:\w+, )?(?:AvaloniaDialogs\.)?ActiveMainWindow\);|\w+\.Show(?:Dialog)?\(main\))").Where(m => m.Contains("Show")));
    }

    // ── the renderer in between ─────────────────────────────────────────

    [Fact]
    public void The_native_window_keeps_its_size_while_a_docked_view_decides_the_pictures()
    {
        var n = new Native(); var s = new Surface { DrawsPictures = false, OwnPixels = (8, 4) };
        var r = new SurfaceRenderer(n, s);
        r.UpdateTexture(Fill(32, 1), 8, 4); r.Render();
        Assert.Equal(["picture 1 8x4", "present"], n.Take());
        Assert.False(s.Pictures.HasPicture);                             // nobody docked: nothing is copied

        var docked = s.Pictures.Open(Docked); docked.Start();
        r.Resize(16, 6);                                                 // the docked view's size
        r.UpdateTexture(Fill(96, 2), 16, 6); r.Render();
        Assert.Equal(["picture 2 16x6", "present"], n.Take());           // scaled into the window as it is
        Assert.True(docked.Take());
        Assert.Equal((16, 6), (docked.Held!.Width, docked.Held.Height));

        s.OnScreen = false;                                              // put away: no work for it
        r.UpdateTexture(Fill(96, 3), 16, 6); r.Render();
        Assert.Equal(["check"], n.Take());
        Assert.True(docked.Take());
        s.OnScreen = true; s.OwnPixels = (10, 5);
        r.UpdateTexture(Fill(96, 4), 16, 6); r.Render();
        Assert.Equal(["resize 10x5", "picture 4 16x6", "present"], n.Take());
    }

    [Collection(LiveRenderHostCollection.Name)]
    public sealed class Host
    {
        // The view appeared, and before the copy of the last picture is handed over a newer one lands.
        [Fact]
        public void An_older_picture_never_replaces_a_newer_one()
        {
            var n = new Native(); var s = new Surface { DrawsPictures = false };
            using var host = new FracturingFog.Rendering.FractalRenderHost(new SurfaceRenderer(n, s), new FracturingFog.ViewState.FractalViewState(), 32, 24, ColorPalette.BuiltIns[0]);
            Assert.Same(s.Pictures, host.Pictures);
            var docked = s.Pictures.Open(Docked); docked.Start();
            using var stop = new CancellationTokenSource();
            var again = Task.Run(() => { while (!stop.IsCancellationRequested) host.ShowLastPictureAgain(); });
            var a = new uint[32 * 24];
            string? wrong = null;
            for (uint i = 1; i <= 300 && wrong == null; i++)
            {
                Array.Fill(a, 0xFF000000u | i);
                host.PresentBuffer(a, 32, 24);
                Thread.Yield();
                docked.Take();
                if (Number(docked) != i) wrong = $"picture {i}: {Number(docked)} is on show";
            }
            stop.Cancel();
            Assert.True(again.Wait(TimeSpan.FromSeconds(30)));
            Assert.Null(wrong);
        }
    }
}
