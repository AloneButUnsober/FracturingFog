// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2328 — the interactive pacer (#1757) counted any frame landing as the landing of the render it
// started. On a 3D drag that broke its one-in-flight rule: a preview lands with no move pending,
// so its chain's next stage starts; a move arrives, the idle pacer starts a Trigger, and as the
// view is 3D that Trigger keeps the stage running and queues behind it; the stage lands, the pacer
// takes it for its own frame and fires the next move while its real frame is still calculating.
// From then on every landing fired one more Trigger with a job already in flight (two paced jobs
// deep: ~3 % more frames for about twice the latency, 74 of 83 Triggers in the #2328 probe).
// FrameLanded now says whether the frame answers the latest Trigger, and MainViewModel counts only
// those landings.
//
// End to end, through MainViewModel and the input controller: a left-drag orbit of a Mandelbulb
// with a flip-queue vsync display (60 Hz), moves in bursts with pauses so a chain's next stage is
// often running when a move arrives. Independent check, from the interaction trace: how many
// Triggers the pacer fired on a landing found a job in flight and kept it (TriggerFlags.KeptInFlight).
// The precondition is checked too: some idle-start Triggers must have queued behind a running
// stage, else the drag never set the trap and the test says so. Mutation checked: counting every
// landing again (the MainViewModel filter removed) fails it.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using FracturingFog;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(LiveRenderHostCollection.Name)]   // #2174: a live render host, run after the parallel phase
public sealed class S2328PacerLatestTriggerTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ff_s2328_" + Guid.NewGuid().ToString("N"));
    public S2328PacerLatestTriggerTests(ITestOutputHelper output) { _out = output; Directory.CreateDirectory(_dir); }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { /* best effort */ } }

    [Fact]
    public void Landed_args_say_whether_the_frame_answers_the_latest_trigger()
    {
        Assert.True(FrameLandedEventArgs.CountsForPacer(FrameLandedEventArgs.Latest));
        Assert.False(FrameLandedEventArgs.CountsForPacer(FrameLandedEventArgs.Older));
        // A host that passes plain EventArgs (the IFractalRenderHost default) counts every landing.
        Assert.True(FrameLandedEventArgs.CountsForPacer(EventArgs.Empty));
        Assert.True(FrameLandedEventArgs.CountsForPacer(null));
    }

    private static void WaitSettled(FractalRenderHost host, FlipQueueDisplay d)
    {
        var sw = Stopwatch.StartNew();
        int quiet = 0, last = -1;
        while (sw.ElapsedMilliseconds < 30000)
        {
            Thread.Sleep(30);
            int n = d.Shown.Count;
            if (host.IsQuiescent && n == last) { if (++quiet >= 6) return; } else quiet = 0;
            last = n;
        }
        Assert.Fail("the render host did not settle in 30 s");
    }

    [Fact]
    public void A_3D_drag_keeps_one_paced_job_in_flight()
    {
        const int W = 1280, H = 744;   // the #1754 live trace's window
        var vs = new FractalViewState
        {
            FractalType = FractalType.Mandelbulb, Zoom = 1,
            Quality = QualityPreset.All.First(q => q.Name == "Draft"),
        };
        var d = new FlipQueueDisplay();
        string trace = Path.Combine(_dir, "drag.csv");
        using (var host = new FractalRenderHost(d, vs, W, H, ColorPalette.BuiltIns[0]))
        {
            var input = new FractalInputController(vs);
            using var vm = new MainViewModel(host, input);
            WaitSettled(host, d);
            d.PeriodMs = 1000.0 / 60;
            PointerInput P(int x) => new(x, H / 2, W, H, PointerButton.Left, InputModifiers.None);
            using (InteractionTrace.Start(trace))
            {
                int x = W / 2;
                input.OnPointerDown(P(x));
                // Bursts of four moves 16 ms apart, then a pause: the pauses vary so that, at most
                // frame costs, a chain's next stage is running when the next burst starts.
                int[] pauses = { 25, 40, 60, 85 };
                var sw = Stopwatch.StartNew();
                long due = 0;
                for (int burst = 0; burst < 28; burst++)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        x += 3;
                        input.OnPointerMove(P(x));
                        due += 16;
                        while (sw.ElapsedMilliseconds < due) Thread.SpinWait(50);
                    }
                    due += pauses[burst % pauses.Length];
                    while (sw.ElapsedMilliseconds < due) Thread.SpinWait(50);
                }
                input.OnPointerUp(new PointerInput(x, H / 2, W, H, PointerButton.None, InputModifiers.None));
                WaitSettled(host, d);
                InteractionTrace.Flush();
            }
        }

        // Pair each Trigger with what started it: a PacerFire (on a landing or by the watchdog) or
        // a PacerRequest that found the pacer idle (a = 0), on the same thread just before it.
        int firedOnLanding = 0, firedKept = 0, idleStarts = 0, idleKept = 0;
        var startedBy = new Dictionary<int, string>();
        foreach (string line in File.ReadLines(trace))
        {
            if (line.StartsWith("#") || line.StartsWith("t_us")) continue;
            var f = line.Split(',');
            if (f.Length < 6) continue;
            int thread = int.Parse(f[1]);
            string kind = f[2];
            long a = long.Parse(f[4]), b = long.Parse(f[5]);
            if (kind == "PacerFire") startedBy[thread] = "fire";
            else if (kind == "PacerRequest" && a == 0) startedBy[thread] = "idle";
            else if (kind == "TriggerExit" && startedBy.Remove(thread, out var by))
            {
                bool kept = (b & (long)TriggerFlags.KeptInFlight) != 0;
                if (by == "fire") { firedOnLanding++; if (kept) firedKept++; }
                else { idleStarts++; if (kept) idleKept++; }
            }
        }
        _out.WriteLine($"Triggers fired by the pacer: {firedOnLanding} ({firedKept} kept a job in flight); "
                     + $"idle starts: {idleStarts} ({idleKept} queued behind a running job)");
        Assert.True(firedOnLanding >= 20, $"only {firedOnLanding} paced Triggers: the drag did not exercise the pacer");
        if (idleKept == 0)
        {
            _out.WriteLine("no idle start queued behind a running stage on this machine: the trap was not set; nothing to check");
            return;
        }
        // One paced job in flight: a Trigger the pacer fires on a landing finds nothing running.
        Assert.True(firedKept <= Math.Max(2, firedOnLanding / 20),
            $"{firedKept} of {firedOnLanding} paced Triggers found a job in flight (two paced jobs deep)");
    }
}
