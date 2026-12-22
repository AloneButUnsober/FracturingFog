// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1760 (interactivity epic #1756, S4) — Math Plane 3D drags at the Draft rate on High.
// On High, Ultra and Extreme the host supersampled every Math Plane 3D frame 4-16x, drags included
// (measured 1080p, one sample vs 4x: default scene 3.7 vs 64 ms, torus 13 vs 83 ms, Mandelbulb mesh
// 54 vs 239 ms). The calculator now opts in to IDeferAaWhileInteractive: an interactive frame (a paced
// or progressive Trigger) renders at one sample, and an AA settle of the same view follows it unless a
// newer Trigger supersedes it. A Trigger that finds the settle running cancels it.
//
// Checked, with independent references:
//   - the interactive frame is byte-equal to the host's frame at High with AA off, and the settle is
//     byte-equal to the host's ordinary High frame (AA on);
//   - an orbit drag through MainViewModel and the section on High lands frames at least 60 % as
//     often as the same drag on Draft;
//   - a Trigger while the settle runs cancels it (InFlightCancels), with the precondition that the
//     settle was running.
// Mutations checked: no deferral (the drag rate test fails), the editor's paced request not
// progressive (fails), an AA settle kept in flight like a cheap frame (the cancel test fails).

using System;
using System.Collections.Generic;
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
public sealed class S1760MathPlane3DDragAaTests
{
    private readonly ITestOutputHelper _out;
    public S1760MathPlane3DDragAaTests(ITestOutputHelper output) => _out = output;

    private static FractalViewState View(QualityPreset q, string? preset = "Parametric torus")
    {
        var vs = new FractalViewState { FractalType = FractalType.MathPlane3D, Zoom = 1, Quality = q };
        if (preset != null) MathPlane3DPresets.Find(preset)!.Apply(vs.FractalParameters);
        return vs;
    }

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

    private static ulong Settled(FractalRenderHost host, FlipQueueDisplay d, bool progressive)
    {
        while (d.Shown.TryDequeue(out _)) { }
        host.Trigger(progressive);
        WaitSettled(host, d);
        return d.Shown.ToArray().Last().Hash;
    }

    [Fact]
    public void An_interactive_frame_skips_the_AA_and_the_settle_adds_it()
    {
        const int W = 480, H = 300;
        var vs = View(QualityPreset.High);
        var d = new FlipQueueDisplay();
        using var host = new FractalRenderHost(d, vs, W, H, ColorPalette.BuiltIns[0]);
        WaitSettled(host, d);

        ulong withAa = Settled(host, d, progressive: false);   // the ordinary High frame
        vs.Quality = QualityPreset.High.WithAaSamples(1);
        ulong oneSample = Settled(host, d, progressive: false);
        Assert.NotEqual(withAa, oneSample);   // precondition: the AA changes the image here

        vs.Quality = QualityPreset.High;
        while (d.Shown.TryDequeue(out _)) { }
        host.Trigger(progressive: true);
        WaitSettled(host, d);
        var shown = d.Shown.ToArray().Select(s => s.Hash).ToList();
        _out.WriteLine($"interactive Trigger on High: {shown.Count} frames shown");
        Assert.True(shown.Count >= 2, $"{shown.Count} frame(s): no AA settle followed the interactive frame");
        Assert.Equal(oneSample, shown[0]);
        Assert.Equal(withAa, shown[^1]);
    }

    private double DragLandedPerSecond(QualityPreset q)
    {
        const int W = 1280, H = 720;
        var vs = View(q);
        var d = new FlipQueueDisplay();
        using var host = new FractalRenderHost(d, vs, W, H, ColorPalette.BuiltIns[0]);
        var input = new FractalInputController(vs);
        using var vm = new MainViewModel(host, input);
        var section = new MathPlane3DSectionViewModel(vs, vm.RequestInteractiveRender, () => { });
        input.EditHandler = new PointerEditHandlerChain(section);
        WaitSettled(host, d);
        int landed = 0;
        EventHandler onLanded = (_, _) => Interlocked.Increment(ref landed);
        PointerInput P(int x, PointerButton b) => new(x, H / 2, W, H, b, InputModifiers.None);
        double best = 0;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            input.OnPointerDown(P(200, PointerButton.Left));
            host.FrameLanded += onLanded;
            Volatile.Write(ref landed, 0);
            const int Moves = 300, MoveMs = 4;
            long start = Stopwatch.GetTimestamp(), tick = Stopwatch.Frequency * MoveMs / 1000;
            for (int i = 1; i <= Moves; i++)
            {
                input.OnPointerMove(P(200 + (i / 100 % 2 == 0 ? i % 100 : 100 - i % 100) * 3, PointerButton.Left));
                long next = start + i * tick;
                while (Stopwatch.GetTimestamp() < next) Thread.SpinWait(50);
            }
            double secs = FlipQueueDisplay.Ms(Stopwatch.GetTimestamp() - start) / 1000;
            host.FrameLanded -= onLanded;
            input.OnPointerUp(P(200, PointerButton.None));
            best = Math.Max(best, Volatile.Read(ref landed) / secs);
            WaitSettled(host, d);
        }
        return best;
    }

    [Fact]
    public void A_drag_on_High_lands_frames_at_the_Draft_rate()
    {
        double draft = DragLandedPerSecond(QualityPreset.Draft);
        double high = DragLandedPerSecond(QualityPreset.High);
        _out.WriteLine($"orbit drag, torus 1280x720: Draft {draft:0} frames/s, High {high:0} frames/s");
        Assert.True(draft >= 10, $"Draft drag landed only {draft:0} frames/s: nothing to compare");
        Assert.True(high >= 0.6 * draft, $"High drag {high:0} frames/s against Draft {draft:0}: the AA still runs while dragging");
    }

    [Fact]
    public void A_new_move_cancels_the_running_AA_settle()
    {
        // The default scene: ~1 ms a sample at 1280x720, so the interactive frame alone is one the
        // host would keep in flight (under 50 ms); its 16-sample settle (~60 ms, more in Debug) is not.
        const int W = 1280, H = 720;
        var vs = View(QualityPreset.Ultra, preset: null);
        var d = new FlipQueueDisplay();
        using var host = new FractalRenderHost(d, vs, W, H, ColorPalette.BuiltIns[0]);
        WaitSettled(host, d);
        var landedOnce = new ManualResetEventSlim(false);
        EventHandler onLanded = (_, _) => landedOnce.Set();
        for (int attempt = 0; attempt < 5; attempt++)
        {
            landedOnce.Reset();
            host.FrameLanded += onLanded;
            vs.FractalParameters.MathPlane3DCameraTheta += 0.05;
            host.Trigger(progressive: true);
            Assert.True(landedOnce.Wait(20000), "the interactive frame did not land");
            host.FrameLanded -= onLanded;
            Thread.Sleep(5);   // the settle is queued from the same upload, after the landing
            if (host.IsQuiescent) { WaitSettled(host, d); continue; }   // the settle was not running yet / already done
            long before = host.InFlightCancels;
            vs.FractalParameters.MathPlane3DCameraTheta += 0.05;
            host.Trigger(progressive: true);   // the next move
            long after = host.InFlightCancels;
            WaitSettled(host, d);
            _out.WriteLine($"attempt {attempt}: in-flight cancels {before} -> {after}");
            Assert.Equal(before + 1, after);
            return;
        }
        Assert.Fail("never caught the AA settle running (precondition)");
    }
}
