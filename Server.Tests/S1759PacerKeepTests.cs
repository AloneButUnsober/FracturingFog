// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1759 (interactivity epic #1756, S3) — let 2D frames finish in flight. The issue planned view
// snapshots in every 2D calculator so Trigger could keep a 2D frame running, as #1754 does for 3D.
// Measured after #1757 / #1769, paced wheel bursts and pans cancelled 0-6 2D frames in 1.5 s, most
// of them progressive stages already out of date; the rest were the pacer's own forced starts,
// which cancel the frame in flight (also a calculated one on its way to the screen: the upload
// drops a cancelled frame before its Present). So the pacer now asks the host before forcing:
// while the frame in flight is worth keeping (a preview stage, a frame whose last full render
// took at most 50 ms, or a calculated frame being uploaded), the force waits, up to HardStaleMs.
// No view changes under a 2D frame, so no calculator needs a snapshot.
//
// Unit: the keep rule on a fake clock. Host: KeepInFlightFrame while a frame is being presented,
// and not on an idle host.

using System;
using System.Collections.Generic;
using System.Threading;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1759PacerKeepTests
{
    private sealed class Rig
    {
        public long Now;
        public volatile bool Keep = true;
        public readonly List<bool> Fired = new();
        public readonly InteractiveTriggerPacer P;
        public Rig(int maxWait = 30, int hardStale = 5000, Func<bool>? keep = null)
            => P = new InteractiveTriggerPacer(p => { lock (Fired) Fired.Add(p); }, maxWait, hardStale,
                   () => Interlocked.Read(ref Now), keep ?? (() => Keep));
        public int Count { get { lock (Fired) return Fired.Count; } }
        public bool Last { get { lock (Fired) return Fired[^1]; } }
    }

    [Fact]
    public void A_force_waits_while_the_frame_in_flight_is_worth_keeping()
    {
        var r = new Rig();
        r.P.Request(false);
        r.P.Request(true);                                  // pending behind the frame in flight
        Interlocked.Add(ref r.Now, 31);                     // past MaxWait: a force is due
        Thread.Sleep(150);                                  // the watchdog has had several chances
        r.P.Request(false);                                 // a move past MaxWait would force too
        Assert.Equal(1, r.Count);                           // held back: the frame is worth keeping

        r.Keep = false;                                     // e.g. the frame turned out slow
        Assert.True(SpinWait.SpinUntil(() => r.Count == 2, 2000), "the held force never came");
        Assert.False(r.Last);                               // the latest move
    }

    [Fact]
    public void A_kept_frame_landing_fires_the_pending_move_at_once()
    {
        var r = new Rig();
        r.P.Request(false);
        r.P.Request(true);
        Interlocked.Add(ref r.Now, 31);
        r.P.FrameDone();                                    // the kept frame lands
        Assert.Equal(2, r.Count);
        Assert.True(r.Last);
    }

    [Fact]
    public void Hard_stale_overrides_the_keep_test()
    {
        var r = new Rig(maxWait: 30, hardStale: 100);      // a frame whose landing is never reported
        r.P.Request(false);
        r.P.Request(true);
        Interlocked.Add(ref r.Now, 101);
        Assert.True(SpinWait.SpinUntil(() => r.Count == 2, 2000), "kept past HardStaleMs");
    }

    [Fact]
    public void A_failing_keep_test_does_not_hold_renders_back()
    {
        var r = new Rig(keep: () => throw new InvalidOperationException("host gone"));
        r.P.Request(false);
        r.P.Request(true);
        Interlocked.Add(ref r.Now, 31);
        Assert.True(SpinWait.SpinUntil(() => r.Count == 2, 2000), "a throwing keep test blocked the force");
    }

    [Fact]
    public void Without_a_keep_test_the_force_comes_after_max_wait_as_before()
    {
        var fired = new List<bool>();
        long now = 0;
        using var p = new InteractiveTriggerPacer(b => { lock (fired) fired.Add(b); }, 30, 5000, () => Interlocked.Read(ref now));
        p.Request(false);
        p.Request(true);
        Interlocked.Add(ref now, 31);
        Assert.True(SpinWait.SpinUntil(() => { lock (fired) return fired.Count == 2; }, 2000));
    }

    // ── The host's side ──

    private sealed class GatedRenderer : IFractalRenderer
    {
        public readonly ManualResetEventSlim InPresent = new(false), Release = new(false);
        public volatile bool Gate;
        public void UpdateTexture(uint[] c, int w, int h) { }
        public void Render()
        {
            if (!Gate) return;
            InPresent.Set();
            Release.Wait(10000);
        }
        public void Resize(int w, int h) { }
        public string RendererDescription => "gated";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    [Collection(LiveRenderHostCollection.Name)]   // #2174: a live render host, run after the parallel phase
    public sealed class Host
    {
        [Fact]
        public void A_frame_being_presented_is_worth_keeping_and_an_idle_host_has_none()
        {
            var vs = new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.5, Zoom = 1, Quality = QualityPreset.Draft };
            var r = new GatedRenderer();
            using var host = new FractalRenderHost(r, vs, 64, 40, ColorPalette.BuiltIns[0]);
            host.Trigger();
            Assert.True(SpinWait.SpinUntil(() => host.IsQuiescent, 20000));
            Assert.False(host.KeepInFlightFrame);           // nothing in the pipeline

            r.Gate = true;
            vs.CenterX = -0.6;
            host.Trigger();
            Assert.True(r.InPresent.Wait(20000), "the frame never reached Present");
            Assert.True(host.KeepInFlightFrame);            // calculated, on its way to the screen
            long cancels = host.InFlightCancels;
            r.Gate = false;
            r.Release.Set();
            Assert.True(SpinWait.SpinUntil(() => host.IsQuiescent, 20000));
            Assert.False(host.KeepInFlightFrame);
            Assert.Equal(cancels, host.InFlightCancels);    // nothing was cancelled mid-calculation
        }
    }
}
