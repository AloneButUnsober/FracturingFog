// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1758 (interactivity epic #1756, S2) — overlap the next calculation with the Present. The upload
// barrier was held through the vsync'd Present, and the #1757 pacer released the next render only
// after it (FrameLanded), so a paced drag ran calculation, post pipeline and Present in series.
// Now the upload releases the calculators' buffers once the image is in the renderer's texture,
// and the host raises FramePresenting there, which releases the pacer: the next frame calculates
// during the vsync wait.
//
// End to end, through MainViewModel and the input controller: a left-drag pan on a small 2D
// Mandelbrot (cheap frames, pan pixel reuse) with a renderer whose Present blocks 14 ms, as a
// vsync'd one does. Independent checks: new images a second (about 31 before: two ~15.6 ms timer
// ticks a frame; about 60 after), and the drag settles on the final view's full frame, byte-equal
// to a direct render. Mutation checked: releasing the pacer on FrameLanded again fails the rate.

using System;
using System.Collections.Concurrent;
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
public sealed class S1758PacedPresentOverlapTests
{
    private readonly ITestOutputHelper _out;
    public S1758PacedPresentOverlapTests(ITestOutputHelper output) => _out = output;

    private const int W = 320, H = 200;

    private sealed class VsyncRenderer : IFractalRenderer
    {
        public readonly ConcurrentQueue<(long Ticks, bool Full, ulong Hash)> Shown = new();
        private ulong _hash;
        private bool _full, _has;
        public void UpdateTexture(uint[] c, int w, int h)
        {
            ulong x = 1469598103934665603UL;   // FNV-1a 64
            for (int i = 0; i < w * h; i++) { x ^= c[i]; x *= 1099511628211UL; }
            _hash = x ^ (ulong)(w * h); _full = w == W && h == H; _has = true;
        }
        public void Render()
        {
            Thread.Sleep(14);   // a vsync'd Present on a ~70 Hz display
            if (_has) Shown.Enqueue((Stopwatch.GetTimestamp(), _full, _hash));
        }
        public void Resize(int w, int h) { }
        public string RendererDescription => "vsync stub";
        public bool VSync { get; set; } = true;
        public void Dispose() { }
    }

    private static void WaitSettled(FractalRenderHost host, VsyncRenderer r)
    {
        var sw = Stopwatch.StartNew();
        int quiet = 0, last = -1;
        while (sw.ElapsedMilliseconds < 20000)
        {
            Thread.Sleep(40);
            int n = r.Shown.Count;
            if (host.IsQuiescent && n == last) { if (++quiet >= 6) return; } else quiet = 0;
            last = n;
        }
        Assert.Fail("the render host did not settle in 20 s");
    }

    [Trait(TestSpeed.Name, TestSpeed.Slow)]
    [Fact]
    public void A_paced_drag_calculates_the_next_frame_during_the_present()
    {
        // Wall-clock checks: the best of up to three drags (#1770). The settle check asserts in each.
        string? timing = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            timing = Drag(attempt);
            if (timing == null) return;
            _out.WriteLine($"#{attempt}: {timing}, dragging again");
        }
        Assert.Fail($"in all three drags: {timing}");
    }

    private string? Drag(int attempt)
    {
        var vs = new FractalViewState
        {
            FractalType = FractalType.Mandelbrot, CenterX = -0.75, CenterY = 0.1, Zoom = 4,
            Quality = QualityPreset.Draft,
        };
        var r = new VsyncRenderer();
        using var host = new FractalRenderHost(r, vs, W, H, ColorPalette.BuiltIns[0]);
        var input = new FractalInputController(vs);
        using var vm = new MainViewModel(host, input);
        WaitSettled(host, r);
        while (r.Shown.TryDequeue(out _)) { }

        const int Moves = 250, MoveMs = 4;   // a 1 s drag, one move every 4 ms
        long start = Stopwatch.GetTimestamp(), tick = Stopwatch.Frequency * MoveMs / 1000;
        input.OnPointerDown(new PointerInput(W / 2, H / 2, W, H, PointerButton.Left, InputModifiers.None));
        for (int i = 1; i <= Moves; i++)
        {
            input.OnPointerMove(new PointerInput(W / 2 + i % 60, H / 2 + (i / 60) * 4, W, H, PointerButton.Left, InputModifiers.None));
            long next = start + i * tick;
            while (Stopwatch.GetTimestamp() < next) Thread.SpinWait(50);
        }
        long end = Stopwatch.GetTimestamp();
        input.OnPointerUp(new PointerInput(W / 2 + Moves % 60, H / 2 + (Moves / 60) * 4, W, H, PointerButton.Left, InputModifiers.None));
        WaitSettled(host, r);
        var shown = r.Shown.ToArray();

        int fresh = 0;
        ulong? prev = null;
        foreach (var s in shown.Where(s => s.Ticks <= end))
        {
            if (s.Hash != prev) fresh++;
            prev = s.Hash;
        }
        double dragMs = (end - start) * 1000.0 / Stopwatch.Frequency;
        double fps = fresh * 1000.0 / dragMs;
        _out.WriteLine($"PACED DRAG #{attempt}: {dragMs:0} ms, {Moves} moves: {fresh} new images ({fps:0}/s)");

        // The drag settles on the final view's full frame.
        Assert.Contains(shown, s => s.Full);
        var settled = shown.Last(s => s.Full);
        while (r.Shown.TryDequeue(out _)) { }
        host.Trigger();
        WaitSettled(host, r);
        Assert.True(r.Shown.ToArray().Last(s => s.Full).Hash == settled.Hash,
            "the drag did not settle on the final view's full frame");

        return fps >= 45 ? null : $"{fresh} new images in {dragMs:0} ms ({fps:0}/s, need 45)";
    }
}
