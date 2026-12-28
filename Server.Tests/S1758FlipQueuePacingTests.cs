// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1758 — "overlap the next calculation with Present" measured as a no-go. With a vsync'd flip
// swap chain (one queued frame, true since #2438; FlipQueueDisplay), a Present blocks only while the queue slot is
// taken, and then only until the next vblank. So the pacer released when a frame lands (#1757)
// already keeps the display fed once per refresh while frames are cheap: the next calculation
// runs while the frame just queued waits for its vblank. Releasing the pacer before the Present
// instead (the first #1758 build, tried on the GT 710 over RDP on 2026-12-22) gave the same rate
// with one more frame queued: about one refresh period more latency (probe: 60 Hz pan 36 -> 52 ms,
// 31 ms period 65 -> 94 ms). When frames cost more than a period the slot is always free, a
// Present does not block, and there is nothing to overlap.
//
// This guards the half that matters: a cheap pan, through MainViewModel and the input controller,
// shows a new frame on (nearly) every refresh at 60 Hz and at the ~32 Hz an RDP session presents
// at. Precondition checked: a frame must cost well under the period here, else the case says so
// and checks nothing. Independent check: distinct images the display shows per second, from the
// stub's own record (not the host's counters). Mutation checked: releasing the pacer only on every
// second landing (what a too-strict #2328 filter would do) drops the 60 Hz case to about half the
// rate. At the 31 ms period the pacer's 50 ms MaxWait force still lands before the next vblank, so
// that case alone would not see it.

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using FracturingFog;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(LiveRenderHostCollection.Name)]   // #2174: a live render host, run after the parallel phase
public sealed class S1758FlipQueuePacingTests
{
    private readonly ITestOutputHelper _out;
    public S1758FlipQueuePacingTests(ITestOutputHelper output) => _out = output;

    private const int W = 320, H = 200;   // under 256x256: no progressive stages, one frame per Trigger

    private static void WaitSettled(FractalRenderHost host, FlipQueueDisplay d)
    {
        var sw = Stopwatch.StartNew();
        int quiet = 0, last = -1;
        while (sw.ElapsedMilliseconds < 30000)
        {
            Thread.Sleep(25);
            int n = d.Shown.Count;
            if (host.IsQuiescent && n == last) { if (++quiet >= 5) return; } else quiet = 0;
            last = n;
        }
        Assert.Fail("the render host did not settle in 30 s");
    }

    [Theory]
    [InlineData(16.67)]   // a 60 Hz display (the RTX 5080 box, locally)
    [InlineData(31.0)]    // what an RDP session presents at (the GT 710 box's live trace)
    public void A_cheap_pan_shows_a_new_frame_every_refresh(double periodMs)
    {
        var vs = new FractalViewState
        {
            FractalType = FractalType.Mandelbrot, CenterX = -0.75, CenterY = 0.1, Zoom = 4,
            Quality = QualityPreset.All.First(q => q.Name == "Draft"),
        };
        var d = new FlipQueueDisplay();
        using var host = new FractalRenderHost(d, vs, W, H, ColorPalette.BuiltIns[0]);
        var input = new FractalInputController(vs);
        using var vm = new MainViewModel(host, input);
        WaitSettled(host, d);

        // Precondition: a frame costs well under the period (Trigger to landed, no vsync; the lower
        // quartile of nine, as a busy runner stretches some).
        var landed = new AutoResetEvent(false);
        EventHandler onLanded = (_, _) => landed.Set();
        host.FrameLanded += onLanded;
        var costs = new double[9];
        for (int i = 0; i < costs.Length; i++)
        {
            vs.CenterX = -0.75 + 0.001 * (i + 1);
            landed.Reset();
            long t0 = Stopwatch.GetTimestamp();
            host.Trigger(false);
            Assert.True(landed.WaitOne(20000), "a frame did not land");
            costs[i] = FlipQueueDisplay.Ms(Stopwatch.GetTimestamp() - t0);
            WaitSettled(host, d);
        }
        host.FrameLanded -= onLanded;
        Array.Sort(costs);
        double cost = costs[costs.Length / 4];
        if (cost > periodMs * 0.6)
        {
            _out.WriteLine($"a frame costs {cost:0.0} ms here, not well under the {periodMs:0.0} ms period: nothing to check");
            return;
        }

        d.PeriodMs = periodMs;
        double refresh = 1000.0 / periodMs, best = 0;
        PointerInput P(int x, PointerButton b) => new(x, H / 2, W, H, b, InputModifiers.None);
        for (int attempt = 0; attempt < 3 && best < refresh * 0.8; attempt++)
        {
            while (d.Shown.TryDequeue(out _)) { }
            int x = 20;
            input.OnPointerDown(P(x, PointerButton.Left));
            const int Moves = 300, MoveMs = 4;   // 250 moves/s, one pixel each: every view differs
            long start = Stopwatch.GetTimestamp(), tick = Stopwatch.Frequency * MoveMs / 1000;
            for (int i = 1; i <= Moves; i++)
            {
                x = 20 + (i / 150 % 2 == 0 ? i % 150 : 150 - i % 150);   // there and back, 1 px a move
                input.OnPointerMove(P(x, PointerButton.Left));
                long next = start + i * tick;
                while (Stopwatch.GetTimestamp() < next) Thread.SpinWait(50);
            }
            long end = Stopwatch.GetTimestamp();
            input.OnPointerUp(P(x, PointerButton.None));
            WaitSettled(host, d);

            // Distinct images shown during the drag (a repeat of the image before is no new frame).
            int distinct = 0;
            ulong prev = 0;
            foreach (var s in d.Shown.ToArray().OrderBy(s => s.ShowAt))
            {
                if (s.ShowAt < start || s.ShowAt > end) { prev = s.Hash; continue; }
                if (s.Hash != prev) distinct++;
                prev = s.Hash;
            }
            double fps = distinct * 1000.0 / FlipQueueDisplay.Ms(end - start);
            _out.WriteLine($"period {periodMs:0.0} ms (refresh {refresh:0.0}/s), frame {cost:0.0} ms: {fps:0.0} new frames/s shown");
            best = Math.Max(best, fps);
        }
        Assert.True(best >= refresh * 0.8,
            $"best {best:0.0} new frames/s on a {refresh:0.0}/s display with {cost:0.0} ms frames: the pacer is not keeping the display fed");
    }
}
