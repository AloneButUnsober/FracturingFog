// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2278 — speed checks judged on a workload sized for the device running them.
//
// The fixed test frames took 0.7-30 ms on an RTX 5080 box, where fixed costs decide the ratio
// rather than the optimisation under test: a pan's colouring and buffer shift, a dispatch's
// overhead, and a frame small enough to fit in one wave of GPU threads, whose time is then the
// slowest pixel's rather than the total work. Three checks that pass with room on a GT 710
// failed there on every run. Before a check measures, the frame grows (the same view at a finer
// pixel pitch, the aspect kept) until the baseline takes FloorMs. If the device is still under
// the floor at the largest size, the check is inconclusive: it says so with the numbers and is
// neither passed nor failed. A real regression (the optimised path no faster, or slower) still
// fails at any size.

using System;

namespace FracturingFog.Server.Tests;

internal static class DeviceSizedWorkload
{
    public const double FloorMs = 30;

    private static readonly double[] Factors = { 1, 1.5, 2, 3, 4, 6, 8, 12, 16 };

    public readonly record struct Fit(int W, int H, double BaselineMs, bool Reached, double FloorMs)
    {
        public string Inconclusive(string what) =>
            $"inconclusive: {what} took only {BaselineMs:F1} ms at the largest size tried ({W}x{H}), "
            + $"under the {FloorMs:0} ms floor; this device is too fast for the check to measure (#2278)";
    }

    /// <summary>The smallest of (w0, h0) scaled by 1, 1.5, 2, 3, ... at which
    /// <paramref name="baselineMs"/> takes at least <paramref name="floorMs"/>, up to
    /// <paramref name="maxPixels"/>.</summary>
    public static Fit Size(int w0, int h0, long maxPixels, Func<int, int, double> baselineMs,
                           Action<string> log, double floorMs = FloorMs)
    {
        Fit last = default;
        foreach (double f in Factors)
        {
            int w = Math.Max(2, (int)Math.Round(w0 * f / 2) * 2), h = Math.Max(2, (int)Math.Round(h0 * f / 2) * 2);
            if ((long)w * h > maxPixels) break;
            double ms = baselineMs(w, h);
            last = new Fit(w, h, ms, ms >= floorMs, floorMs);
            if (last.Reached) break;
            log($"  sizing: {w}x{h} baseline {ms:F1} ms, under the {floorMs:0} ms floor");
        }
        return last;
    }
}
