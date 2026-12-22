// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1758 — a renderer stub that presents like a vsync'd flip swap chain with one queued frame.
// A Present returns at once when the queue slot is free: the frame is shown at the next vblank.
// When a frame is still queued, the Present blocks until that frame is shown (the next vblank),
// then queues its own for the vblank after. This matches the live traces: a frame that arrives
// late presents in under a millisecond, while frames that arrive back to back block for a whole
// period (GT 710 over RDP: ~31 ms; a 60 Hz display: up to 16.7 ms). The older stub in
// DragFrameStarvationTests sleeps a fixed 14 ms per Present, which a real Present never does.
// That made overlapping the next calculation with the Present look like a 2x gain, and the live
// trace showed it only added latency.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using FracturingFog.Rendering;

namespace FracturingFog.Server.Tests;

internal sealed class FlipQueueDisplay : IFractalRenderer
{
    /// <summary>The display period in ms; 0 = no vsync (a Present returns at once and shows at once).</summary>
    public double PeriodMs;

    private readonly long _epoch = Stopwatch.GetTimestamp();
    private long _queuedShowAt;   // when the frame in the queue slot is shown (Stopwatch ticks)
    private ulong _hash;
    private int _w, _h;

    /// <summary>Every presented frame: when it is shown, when Present was called, its FNV-1a hash and size.</summary>
    public readonly ConcurrentQueue<(long ShowAt, long CallAt, ulong Hash, int W, int H)> Shown = new();

    public void UpdateTexture(uint[] c, int w, int h)
    {
        ulong x = 1469598103934665603UL;   // FNV-1a 64
        for (int i = 0; i < w * h; i++) { x ^= c[i]; x *= 1099511628211UL; }
        _hash = x ^ (ulong)(w * h); _w = w; _h = h;
    }

    public void Render()
    {
        long now = Stopwatch.GetTimestamp();
        if (PeriodMs <= 0) { Shown.Enqueue((now, now, _hash, _w, _h)); return; }
        long p = (long)(PeriodMs * Stopwatch.Frequency / 1000.0);
        long showAt;
        if (_queuedShowAt > now)
        {
            // The slot is taken: wait for its frame's vblank. Spin, as Sleep's ~15.6 ms timer tick
            // is coarser than the period being modelled.
            while (Stopwatch.GetTimestamp() < _queuedShowAt) Thread.Yield();
            showAt = _queuedShowAt + p;
        }
        else showAt = _epoch + ((now - _epoch) / p + 1) * p;
        _queuedShowAt = showAt;
        Shown.Enqueue((showAt, now, _hash, _w, _h));
    }

    public void Resize(int w, int h) { }
    public string RendererDescription => "flip-queue vsync stub";
    public bool VSync { get; set; } = true;
    public void Dispose() { }

    public static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
}
