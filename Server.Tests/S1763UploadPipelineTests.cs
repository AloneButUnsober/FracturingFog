// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1763 (interactivity epic #1756, S7) — the upload post pipeline, measured per stage (the trace's
// PostStage records) and trimmed. With every overlay and post option off it was three full-frame
// copies: the neutral-grade copy, the pre-overlay snapshot and the full-res snapshot (each 0.6 ms
// at 1080p, 2.5 ms at 4K: 7.5 ms a 4K frame doing nothing). The full-res snapshot now swaps buffers
// with the snapshot pool instead of copying, and the two copies left run in parallel chunks.
// Measured (Release, 12 cores, stages summed, median of 30 repaints), before -> after:
// 1080p plain 1.86 -> 1.06 ms, grid+watermark 2.45 -> 1.59, all on 4.84 -> 3.22;
// 4K plain 7.47 -> 4.10, grid+watermark 8.16 -> 5.17, all on 9.91 -> 6.63.
//
// Checked here, byte for byte, for a matrix of grade, view-transform and overlay settings: a fresh
// frame, a post-FX repaint and a selection-box repaint (which re-uploads the full-res snapshot) show
// the same image, also after the view moved (the snapshot is the latest frame's); and with nothing
// on, the shown frame is the calculator's buffer exactly (an independent reference for the copies).
// Every stage is traced. Mutations checked: a parallel copy chunk one pixel short (the plain frame
// differs), the full-res snapshot taken only once (the repaint after a move shows the old view).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using FracturingFog;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(LiveRenderHostCollection.Name)]   // #2174: a live render host, run after the parallel phase
public sealed class S1763UploadPipelineTests
{
    // 1024 x 600 = 614 K px: above the parallel-copy threshold (256 K).
    private const int W = 1024, H = 600;

    private static ulong Fnv(uint[] c, int n)
    {
        ulong x = 1469598103934665603UL;
        for (int i = 0; i < n; i++) { x ^= c[i]; x *= 1099511628211UL; }
        return x ^ (ulong)n;
    }

    private static void WaitIdle(FractalRenderHost host, FlipQueueDisplay d)
    {
        var sw = Stopwatch.StartNew();
        int quiet = 0, last = -1;
        while (sw.ElapsedMilliseconds < 30000)
        {
            Thread.Sleep(20);
            int n = d.Shown.Count;
            if (host.IsQuiescent && n == last) { if (++quiet >= 4) return; } else quiet = 0;
            last = n;
        }
        Assert.Fail("the render host did not settle in 30 s");
    }

    private static ulong Last(FlipQueueDisplay d) => d.Shown.ToArray().Last().Hash;

    private static ulong SelectionRepaint(FractalRenderHost host, FlipQueueDisplay d)
    {
        // A box drawn, then cleared: the second repaint re-uploads the full-res snapshot with no box.
        host.SetSelectionBox(100, 80, 200, 120);
        WaitIdle(host, d);
        int before = d.Shown.Count;
        host.SetSelectionBox(null, null, null, null);
        WaitIdle(host, d);
        Assert.True(d.Shown.Count > before, "clearing the box presented nothing");
        return Last(d);
    }

    public static IEnumerable<object[]> Settings() => new[]
    {
        new object[] { "plain" },
        new object[] { "grade" },
        new object[] { "gamma" },
        new object[] { "view transform" },
        new object[] { "grid + watermark" },
        new object[] { "grade + grid + watermark" },
    };

    [Theory]
    [MemberData(nameof(Settings))]
    public void A_frame_its_repaint_and_the_snapshot_repaint_match(string setting)
    {
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot, Quality = QualityPreset.Draft, CenterX = -0.6 };
        if (setting.Contains("grade")) { vs.Brightness = 12; vs.Contrast = -8; }
        if (setting == "gamma") vs.Gamma = 20;
        if (setting == "view transform") vs.ViewTransform = ViewTransform.Reinhard;
        var d = new FlipQueueDisplay();
        using var host = new FractalRenderHost(d, vs, W, H, ColorPalette.BuiltIns[0]);
        if (setting.Contains("grid")) { host.ShowGrid = true; host.ShowWatermark = true; }
        WaitIdle(host, d);

        for (int move = 0; move < 2; move++)
        {
            if (move == 1) vs.CenterX += 0.05;   // the snapshot must follow the latest frame
            host.Trigger(false);
            WaitIdle(host, d);
            ulong fresh = Last(d);
            if (setting == "plain")
            {
                // Nothing on: the shown frame is the calculator's colour buffer, unchanged.
                var calc = host.Mandelbrot;
                Assert.Equal(Fnv(calc.ColorBuffer, W * H), fresh);
            }
            host.RepaintWithPostFx();
            Assert.Equal(fresh, Last(d));
            Assert.Equal(fresh, SelectionRepaint(host, d));
        }
    }

    [Fact]
    public void Every_post_stage_is_traced()
    {
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot, Quality = QualityPreset.Draft };
        var d = new FlipQueueDisplay();
        using var host = new FractalRenderHost(d, vs, W, H, ColorPalette.BuiltIns[0]);
        WaitIdle(host, d);
        string path = Path.Combine(Path.GetTempPath(), $"s1763_{Guid.NewGuid():N}.csv");
        try
        {
            using (InteractionTrace.Start(path)) host.RepaintWithPostFx();
            var stages = File.ReadAllLines(path).Select(l => l.Split(','))
                .Where(c => c.Length >= 6 && c[2] == nameof(TraceKind.PostStage))
                .Select(c => (PostStage)int.Parse(c[4])).ToHashSet();
            foreach (PostStage s in Enum.GetValues<PostStage>())
                Assert.Contains(s, stages);
        }
        finally { try { File.Delete(path); } catch { } }
    }
}
