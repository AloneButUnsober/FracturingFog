// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2439: pictures on their way to the user interface's render thread, who shows them, and the renderer
// in between. What Avalonia then draws is tested in UI.Tests (RenderSurfaceTests), what arrives on the
// screen by Probes/RenderSurface.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FracturingFog.Abstractions;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2439RenderSurfaceTests
{
    private static uint[] Fill(int n, uint v) { var b = new uint[n]; Array.Fill(b, v); return b; }
    private static long At(double ms) => (long)(1e9 + ms * Stopwatch.Frequency / 1000);

    // ── the mailbox ─────────────────────────────────────────────────────

    [Theory]
    [InlineData(1)] [InlineData(7)] [InlineData(8)] [InlineData(31)] [InlineData(1000)]
    public void The_copy_keeps_the_colour_and_sets_alpha_to_255(int n)
    {
        var r = new Random(n);
        var from = new uint[n];
        for (int i = 0; i < n; i++) from[i] = (uint)r.NextInt64(1L << 32);
        var to = Fill(n + 3, 0x12345678);
        PictureMailbox.CopyOpaque(from, to);
        for (int i = 0; i < n; i++) Assert.Equal(from[i] | 0xFF000000u, to[i]);
        Assert.All(to.Skip(n), v => Assert.Equal(0x12345678u, v));
    }

    [Theory]
    [InlineData(0, true)]     // pictures as fast as they come
    [InlineData(3, true)]
    [InlineData(0, false)]    // recording: nobody waits
    public async Task A_picture_is_never_changed_while_it_is_shown_and_never_shown_late(int workMs, bool pace)
    {
        const int w = 160, h = 90, frames = 300;
        var box = new PictureMailbox { Time = new HandClock() };             // stands still: the writer never gives up
        var view = box.Open(PictureMailbox.Rank.Window);
        view.Start();
        using var stop = new CancellationTokenSource();
        var seen = new List<int>();
        string? wrong = null;
        var reader = Task.Run(() =>
        {
            for (bool last = false; !last;)
            {
                last = stop.IsCancellationRequested;                     // and one more look after that
                if (view.Next(box.Time.GetTimestamp()) == PictureMailbox.Turn.Draw && view.Take())
                    seen.Add((int)(view.Held!.Pixels[0] & 0xFFFFFF));
                Thread.Sleep(1);
                if (view.Held is { Width: > 0 } p && p.Pixels.AsSpan(0, w * h).ContainsAnyExcept(p.Pixels[0])) wrong = "two pictures mixed after number " + seen[^1];
            }
        });
        var a = new uint[w * h];
        for (int i = 1; i <= frames; i++)
        {
            if (workMs > 0) Thread.Sleep(workMs);
            Array.Fill(a, (uint)i);
            box.Write(a, w, h);
            box.Hand(pace);
        }
        await stop.CancelAsync();
        await reader.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Null(wrong);
        Assert.Equal(frames, seen[^1]);                                  // the last one is always shown
        Assert.True(seen.SequenceEqual(seen.Distinct().Order()), "in order, each once");
        if (pace) Assert.Equal(frames, seen.Count);                      // and none is left out
        else Assert.True(seen.Count < frames, "nobody waited, so some were replaced");
    }

    // On a clock that stands still, whoever waits with a time limit waits until somebody lets go of
    // them, however busy the machine is.
    private static (PictureMailbox Box, PictureMailbox.Reader View, HandClock Time) Awake(double periodMs)
    {
        var clock = new HandClock();
        var box = new PictureMailbox { Time = clock };
        return (box, Awake(box, periodMs), clock);
    }

    internal static PictureMailbox.Reader Awake(PictureMailbox box, double periodMs, PictureMailbox.Rank rank = PictureMailbox.Rank.Window)
    {
        var view = box.Open(rank);
        for (int i = 0; i < 6; i++) view.Meter.Add(periodMs, false);
        view.Start();
        return view;
    }

    internal static Task Hand(PictureMailbox box, uint number, bool pace = true) => Task.Run(() =>
    {
        box.Write(Fill(64, number), 8, 8);
        box.Hand(pace);
    });

    internal static Task Done(Task t) => t.WaitAsync(TimeSpan.FromSeconds(30));

    // Handed over (or not yet, when the one before is still there), and the writer has not come back.
    internal static async Task Waits(PictureMailbox box, Task t, uint newest)
    {
        for (var w = Stopwatch.StartNew(); !(box.TryPixel(0, 0, 8, 8, out uint c) && (c & 0xFFFFFF) == newest); await Task.Delay(1))
            Assert.True(w.ElapsedMilliseconds < 30000, $"picture {newest} did not come");
        await Task.Delay(40);
        Assert.False(t.IsCompleted, "came back without waiting");
    }

    [Fact]
    public async Task A_quick_picture_waits_until_it_is_taken_and_a_slow_one_does_not()
    {
        var (box, view, time) = Awake(periodMs: 100);
        await Done(Hand(box, 1, pace: false));
        Assert.True(view.Take());                                        // from here on the work is counted
        var quick = Hand(box, 2);                                       // finished at once
        await Waits(box, quick, 2);
        Assert.True(view.Take());
        await Done(quick);

        time.Pass(TimeSpan.FromMilliseconds(90));                                                  // more than 3/4 of a turn of work
        await Done(Hand(box, 3));                                       // the next one may start at once
        time.Pass(TimeSpan.FromMilliseconds(90));
        var second = Hand(box, 4);
        await Waits(box, second, 3);                                    // but never two waiting
        Assert.True(view.Take());
        await Done(second);
        Assert.True(view.Take());
        Assert.Equal(0xFF000004u, view.Held!.Pixels[0]);
    }

    [Fact]
    public async Task Nobody_waits_for_a_reader_that_sleeps_and_it_is_woken_once()
    {
        int woken = 0;
        var box = new PictureMailbox { Time = new HandClock() };
        var view = box.Open(PictureMailbox.Rank.Window);
        view.WakeRequested = () => woken++;
        for (uint i = 1; i <= 5; i++) await Done(Hand(box, i));
        Assert.Equal(1, woken);
        view.Start();
        Assert.Equal(PictureMailbox.Turn.Draw, view.Next(box.Time.GetTimestamp()));
        Assert.True(view.Take());
        Assert.Equal(0xFF000005u, view.Held!.Pixels[0]);
    }

    [Fact]
    public async Task A_window_that_is_not_drawn_holds_nobody_up_twice()
    {
        var (box, view, time) = Awake(periodMs: 16);
        await Done(Hand(box, 1, pace: false));
        var first = Hand(box, 2);
        await Waits(box, first, 1);                                     // minimised: found out by waiting once
        for (var w = Stopwatch.StartNew(); !first.IsCompleted && w.ElapsedMilliseconds < 30000; await Task.Delay(10)) time.Pass(TimeSpan.FromMilliseconds(PictureMailbox.GiveUpMs + 1));
        await Done(first);
        for (uint i = 3; i < 8; i++) await Done(Hand(box, i));          // the clock stands: these did not wait
        Assert.True(view.Take());                                        // on the screen again
        var next = Hand(box, 8);
        await Waits(box, next, 8);
        Assert.True(view.Take());
        await Done(next);
    }

    [Fact]
    public async Task Changing_over_lets_go_of_who_waits()
    {
        var (box, view, _) = Awake(periodMs: 100);
        await Done(Hand(box, 1, pace: false));
        var t = Hand(box, 2);
        await Waits(box, t, 1);
        view.Stop();
        await Done(t);
    }

    [Fact]
    public void Turns_go_on_for_a_second_after_the_last_picture_and_then_stop()
    {
        int woken = 0;
        var box = new PictureMailbox { Time = new HandClock() };
        var view = box.Open(PictureMailbox.Rank.Window);
        view.WakeRequested = () => woken++;
        box.Write(Fill(64, 1), 8, 8); box.Hand(true);
        view.Start();
        long now = box.Time.GetTimestamp();
        Assert.Equal(PictureMailbox.Turn.Draw, view.Next(now));
        view.Take();
        long Later(double ms) => now + (long)(ms * Stopwatch.Frequency / 1000);
        Assert.Equal(PictureMailbox.Turn.Idle, view.Next(Later(PictureMailbox.KeepTurningMs * 0.9)));
        Assert.Equal(PictureMailbox.Turn.Stop, view.Next(Later(PictureMailbox.KeepTurningMs + 100)));
        box.Write(Fill(64, 2), 8, 8); box.Hand(true);
        Assert.Equal(2, woken);                                          // asked for again
    }

    [Fact]
    public void The_colour_at_a_point_is_the_newest_pictures()
    {
        var box = new PictureMailbox();
        Assert.False(box.TryPixel(0, 0, 8, 8, out _));
        box.Write([1, 2, 3, 4], 2, 2);
        box.Hand(false);
        Assert.True(box.TryPixel(7, 3, 8, 8, out uint c));               // a preview, scaled up four times
        Assert.Equal(0xFF000002u, c);
        Assert.True(box.TryPixel(0, 4, 8, 8, out c));
        Assert.Equal(0xFF000003u, c);
        Assert.False(box.TryPixel(8, 0, 8, 8, out _));
        Assert.False(box.TryPixel(0, -1, 8, 8, out _));
    }

    // ── can the card keep up? ───────────────────────────────────────────

    // Turn lengths as measured by the spike (Render-Surface-Spike.md §3, §5, §8).
    [Theory]
    [InlineData(31, new[] { 62.0 }, true)]                 // GT 710, 3360x1320: every second refresh
    [InlineData(31, new[] { 31.0 }, false)]                // the same card at 1920x1080
    [InlineData(5, new[] { 5.0, 5, 5, 5, 10 }, false)]     // RTX 5080, 3440x1428: 173 of 200
    [InlineData(5, new[] { 10.0 }, false)]                 // half of 200 is still 100
    [InlineData(16.7, new[] { 33.3 }, true)]               // 60 Hz screen at 30
    [InlineData(16.7, new[] { 16.7, 16.7, 33.3 }, false)]  // now and then one missed
    public void Only_about_half_the_rate_counts_as_too_slow(double idle, double[] drawn, bool slow)
    {
        var m = new RedrawMeter();
        for (int i = 0; i < 40; i++) m.Add(drawn[i % drawn.Length], true);
        Assert.False(m.TooSlow);                                         // nothing to compare with yet
        for (int i = 0; i < 40; i++) m.Add(idle, false);
        Assert.Equal(slow, m.TooSlow);
        Assert.Equal(idle, m.PeriodMs);
        m.Reset();
        Assert.False(m.TooSlow);
    }

    [Theory]
    [InlineData(true, 12)]
    [InlineData(false, 0)]
    public void Without_a_pause_a_few_pictures_wait_a_turn_so_that_the_screen_can_be_measured(bool judging, int gaps)
    {
        var box = new PictureMailbox();
        var view = box.Open(PictureMailbox.Rank.Window);
        view.Meter.Judging = judging;
        view.Start();
        var px = Fill(64, 1);
        int left = 0;
        double t = 0;
        bool drew = false;
        for (int i = 0; i < 400; i++)
        {
            box.Write(px, 8, 8); box.Hand(false);
            t += drew ? 62 : 31;
            drew = view.Next(At(t)) == PictureMailbox.Turn.Draw;
            if (drew) view.Take(); else left++;
        }
        Assert.Equal(gaps, left);
        Assert.Equal(judging, view.Meter.TooSlow);
    }

    // ── who shows it ────────────────────────────────────────────────────

    [Theory]
    [InlineData(null, true, true)] [InlineData("auto", true, true)] [InlineData("AUTO ", false, false)]
    [InlineData("native", true, false)] [InlineData("composition", false, true)] [InlineData("nonsense", true, true)]
    public void The_switch_and_the_platform_decide_who_starts(string? text, bool offered, bool draws)
        => Assert.Equal(draws, new RenderSurfacePolicy(RenderSurfacePolicy.Parse(text), offered).Draws);

    [Fact]
    public void Auto_changes_over_when_too_slow_and_back_in_a_clearly_smaller_window()
    {
        var p = new RenderSurfacePolicy(RenderSurfaceChoice.Auto, true);
        Assert.False(p.Resized(9_000_000));                              // large alone is no reason
        Assert.True(p.TooSlow(4_000_000));
        Assert.False(p.Draws);
        Assert.NotNull(p.Reason);
        Assert.False(p.TooSlow(4_000_000));                              // told twice
        Assert.False(p.Resized(3_300_000));                              // not clearly smaller
        Assert.True(p.Resized(2_900_000));
        Assert.True(p.Draws);
        Assert.False(p.Resized(3_300_000));                              // no flicker between the two
        Assert.True(p.Resized(3_900_000));                               // known to be too large
        Assert.False(p.Draws);
    }

    [Fact]
    public void A_choice_is_kept_and_missing_graphics_end_the_attempt()
    {
        var c = new RenderSurfacePolicy(RenderSurfaceChoice.Composition, true);
        Assert.False(c.TooSlow(4_000_000));
        Assert.True(c.Draws);
        var a = new RenderSurfacePolicy(RenderSurfaceChoice.Auto, true);
        Assert.True(a.Unavailable());
        Assert.False(a.Unavailable());
        Assert.False(a.Resized(100));
        Assert.False(a.Draws);
    }

    [Fact]
    public void The_switch_is_in_the_catalogue_with_the_words_that_are_understood()
    {
        var e = FracturingFog.Cli.EnvVarCatalog.All.Single(v => v.Name == "FF_RENDER_SURFACE");
        Assert.Equal("auto", e.Default);
        Assert.Equal(Enum.GetNames<RenderSurfaceChoice>().Select(n => n.ToLowerInvariant()), e.Choices);
        Assert.Equal(Enum.GetValues<RenderSurfaceChoice>(), e.Choices!.Select(RenderSurfacePolicy.Parse));
    }

    // ── the renderer in between ─────────────────────────────────────────

    internal sealed class Native : IFractalRenderer
    {
        public readonly List<string> Calls = [];
        public int Generation;
        public void UpdateTexture(uint[] b, int w, int h) => Calls.Add($"picture {b[0]} {w}x{h}");
        public void Render() => Calls.Add("present");
        public void Resize(int w, int h) => Calls.Add($"resize {w}x{h}");
        public void CheckDevice() => Calls.Add("check");
        public string RendererDescription => "D3D";
        public bool VSync { get; set; } = true;
        public int DeviceGeneration => Generation;
        public string? DeviceStatus => null;
        public void Dispose() => Calls.Add("dispose");
        public string[] Take() { var c = Calls.ToArray(); Calls.Clear(); return c; }
    }

    internal sealed class Surface : IPictureSurface
    {
        public Surface() => View = Pictures.Open(PictureMailbox.Rank.Window);
        public readonly PictureMailbox.Reader View;
        public PictureMailbox Pictures { get; } = new();
        public bool DrawsPictures { get; set { field = value; if (value) View.Expect(); else View.Stop(); } } = true;
        public (int W, int H) OwnPixels { get; set; } = (32, 24);
        public bool OnScreen { get; set; } = true;
        public event EventHandler? DrawsPicturesChanged { add { } remove { } }
        public event EventHandler? PictureWanted { add { } remove { } }
        public void Use(RenderSurfacePolicy policy) { }
        public bool TryPixel(int x, int y, out byte r, out byte g, out byte b) { r = g = b = 0; return false; }
        public GpuSurfaceKind Kind => GpuSurfaceKind.Win32Hwnd;
        public IntPtr Handle => 1;
        public int PixelWidth => 0;
        public int PixelHeight => 0;
        public double DpiScale => 1;
        public event EventHandler? Resized { add { } remove { } }
        public event EventHandler? HandleLost;
        public void Lose() => HandleLost?.Invoke(this, EventArgs.Empty);
    }

    [Fact]
    public void Pictures_go_to_the_one_that_shows_them()
    {
        var n = new Native(); var s = new Surface();
        var r = new SurfaceRenderer(n, s);
        s.OwnPixels = (8, 4);
        r.Resize(8, 4);
        r.UpdateTexture(Fill(32, 5), 8, 4);
        r.Render();
        Assert.Equal(["check"], n.Take());                               // its device is looked after, nothing else
        Assert.True(s.View.Take());
        Assert.Equal((8, 4, 0xFF000005u), (s.View.Held!.Width, s.View.Held.Height, s.View.Held.Pixels[0]));

        s.DrawsPictures = false;
        r.UpdateTexture(Fill(32, 6), 8, 4);
        r.Render();
        Assert.Equal(["resize 8x4", "picture 6 8x4", "present"], n.Take());   // its size is made good first
        s.OwnPixels = (9, 9);
        r.Resize(9, 9); r.Resize(9, 9);
        Assert.Equal(["resize 9x9"], n.Take());
        Assert.False(s.View.Take());

        Assert.Contains("native window", r.RendererDescription);
        Assert.Same(n, ((IFractalRenderer)r).DeviceOwner);
        r.Dispose();
        Assert.Equal(["dispose"], n.Take());
    }

    [Fact]
    public void The_factory_puts_it_in_front_only_of_a_surface_that_can_draw()
    {
        var before = (RendererFactory.Win32HwndBackend, RendererFactory.PreferredBackend);
        try
        {
            var n = new Native();
            RendererFactory.PreferredBackend = RendererBackend.Auto;
            RendererFactory.Win32HwndBackend = (_, _, _, _) => n;
            var s = new Surface();
            var r = Assert.IsType<SurfaceRenderer>(RendererFactory.Create(s));
            Assert.Same(n, r.DeviceOwner);
            s.Lose();
            Assert.Equal(["dispose"], n.Take());
        }
        finally { (RendererFactory.Win32HwndBackend, RendererFactory.PreferredBackend) = before; }
    }

    [Collection(LiveRenderHostCollection.Name)]   // #2174: a live render host
    public sealed class Host
    {
        [Fact]
        public void Kernels_get_the_native_device_also_after_it_was_lost_while_avalonia_draws()
        {
            var n = new Native(); var s = new Surface();
            using var host = new FractalRenderHost(new SurfaceRenderer(n, s), new FractalViewState(), 32, 24, ColorPalette.BuiltIns[0]);
            var asked = new List<IFractalRenderer>();
            host.GpuKernelFactory = (r, _) => { asked.Add(r); return null; };
            host.UseGpuCompute = true;
            Assert.Same(n, Assert.Single(asked));
            n.Generation++;
            Assert.Equal(1, host.Renderer.DeviceGeneration);
        }

        [Fact]
        public void The_last_picture_is_shown_again_by_whoever_shows_it_now()
        {
            var n = new Native(); var s = new Surface();
            using var host = new FractalRenderHost(new SurfaceRenderer(n, s), new FractalViewState(), 32, 24, ColorPalette.BuiltIns[0]);
            host.PresentBuffer(Fill(32 * 24, 9), 32, 24);
            s.DrawsPictures = false;
            n.Take();
            host.ShowLastPictureAgain();
            Assert.Contains("picture 9 32x24", n.Calls);
            Assert.Equal("present", n.Calls[^1]);
            s.View.Take();
            s.DrawsPictures = true;
            host.ShowLastPictureAgain();
            Assert.True(s.View.Take());
            Assert.Equal(0xFF000009u, s.View.Held!.Pixels[0]);
        }
    }
}
