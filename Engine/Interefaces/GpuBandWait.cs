// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Engine/Interefaces/GpuBandWait.cs
//
// #2206 — how the D3D11 deep kernels wait for a row band. The frame is cut into bands
// for the OS watchdog (MandelbrotKernelSource.PerturbBands), a few are queued at once,
// and the next one is submitted when the oldest has finished (#1318: the shared device
// is free for a present meanwhile). That wait must end before the queued bands run out,
// or the GPU idles. It slept with Thread.Sleep(1), which can take a whole ~15.6 ms
// Windows clock tick. On an RTX 5080 a 1080p frame at 2,048 iterations is 135 bands of
// about 0.17 ms; with eight queued the GPU ran dry in every wait and the frame took
// 218 ms for 22.7 ms of work.

namespace FracturingFog.Rendering
{
    public enum GpuBandWait
    {
        /// <summary>Poll, yielding the time slice in between.</summary>
        Spin,
        /// <summary>Sleep about <see cref="GpuBandWaits.ShortSleepMs"/> on a high-resolution timer between polls.</summary>
        Short,
        /// <summary>Thread.Sleep(1) between polls: up to a clock tick.</summary>
        Tick,
    }

    public static class GpuBandWaits
    {
        /// <summary>One sleep of <see cref="GpuBandWait.Short"/>, ms.</summary>
        public const double ShortSleepMs = 0.5;

        /// <summary>The queued work <see cref="GpuBandWait.Short"/> needs behind the band
        /// waited for, ms: a few sleeps, for a late wake-up.</summary>
        public const double ShortSleepQueueMs = 3;

        /// <summary>The queued work <see cref="GpuBandWait.Tick"/> needs, ms: more than a
        /// 15.6 ms clock tick.</summary>
        public const double TickSleepQueueMs = 20;

        /// <summary>The wait for a band with <paramref name="queuedMs"/> of GPU work queued
        /// behind it: a sleep only where that work outlasts it.</summary>
        public static GpuBandWait For(bool highResolutionTimer, double queuedMs)
            => highResolutionTimer
                ? queuedMs >= ShortSleepQueueMs ? GpuBandWait.Short : GpuBandWait.Spin
                : queuedMs >= TickSleepQueueMs ? GpuBandWait.Tick : GpuBandWait.Spin;
    }
}
