// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2068: where the current view's pixels land along a theme's gradient, for
// the histogram behind the Color Theme Editor's gradient bar. The UI has the
// displayed frame (BGRA) and the gradient strip, not the renderer's smooth
// colour index, so each sampled pixel is matched to the nearest strip colour
// (squared RGB distance) and counted at that strip position. That matches the
// render for the 2D gradient kinds; for shaded 3D kinds and post-FX it is an
// estimate. Plain nearest-colour quantisation, no outside method.

using System;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Pixel histogram along a gradient strip (#2068).</summary>
public static class GradientHistogram
{
    /// <summary>
    /// Bins (0 → 1 along the strip) holding the share of sampled pixels whose
    /// colour is nearest that part of the strip, scaled so the largest bin is 1.
    /// Pixels far from every strip colour (in-set fill, background) are skipped.
    /// </summary>
    /// <param name="frame">BGRA / ARGB pixels (0xAARRGGBB).</param>
    /// <param name="strip">Gradient colours 0 → 1 (0xAARRGGBB).</param>
    /// <param name="bins">Number of bins.</param>
    /// <param name="maxSamples">Pixels sampled on a regular grid.</param>
    /// <param name="maxDistance">Largest RGB distance (0–441) still counted.</param>
    public static double[] Compute(uint[] frame, int width, int height, uint[] strip,
        int bins = 96, int maxSamples = 6000, double maxDistance = 48)
    {
        var hist = new double[Math.Max(1, bins)];
        if (frame == null || strip == null || strip.Length < 2 || width <= 0 || height <= 0
            || frame.Length < width * height) return hist;

        int n = width * height;
        int step = Math.Max(1, (int)Math.Sqrt(n / (double)Math.Max(1, maxSamples)));
        int limit = (int)(maxDistance * maxDistance);
        for (int y = step / 2; y < height; y += step)
        {
            int row = y * width;
            for (int x = step / 2; x < width; x += step)
            {
                uint p = frame[row + x];
                int pr = (int)(p >> 16) & 0xFF, pg = (int)(p >> 8) & 0xFF, pb = (int)p & 0xFF;
                int best = -1, bestD = int.MaxValue;
                for (int i = 0; i < strip.Length; i++)
                {
                    uint s = strip[i];
                    int dr = pr - (int)((s >> 16) & 0xFF), dg = pg - (int)((s >> 8) & 0xFF), db = pb - (int)(s & 0xFF);
                    int d = dr * dr + dg * dg + db * db;
                    if (d < bestD) { bestD = d; best = i; if (d == 0) break; }
                }
                if (best < 0 || bestD > limit) continue;
                int b = (int)((long)best * hist.Length / strip.Length);
                hist[Math.Min(hist.Length - 1, b)] += 1;
            }
        }
        double max = 0;
        foreach (var v in hist) max = Math.Max(max, v);
        if (max > 0) for (int i = 0; i < hist.Length; i++) hist[i] /= max;
        return hist;
    }
}
