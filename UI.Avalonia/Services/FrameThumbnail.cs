// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Threading.Tasks;

namespace FracturingFog.UI.Avalonia.Services;

/// <summary>#2111 — shrinks a rendered frame to a small picture (Home ▸ Now showing).</summary>
public static class FrameThumbnail
{
    /// <summary>
    /// <paramref name="src"/> (0xAARRGGBB, row by row) averaged down to <paramref name="tw"/> x <paramref name="th"/>.
    /// The picture is filled: a frame of another shape loses its sides or its top and bottom evenly. Null when the
    /// source does not hold <paramref name="w"/> x <paramref name="h"/> pixels.
    /// </summary>
    public static uint[]? Shrink(uint[]? src, int w, int h, int tw, int th)
    {
        if (src == null || w <= 0 || h <= 0 || tw <= 0 || th <= 0 || src.Length < (long)w * h) return null;
        double scale = Math.Min((double)w / tw, (double)h / th);   // source pixels per picture pixel
        double x0 = (w - tw * scale) / 2, y0 = (h - th * scale) / 2;
        var dst = new uint[tw * th];
        Parallel.For(0, th, y =>
        {
            int ya = Math.Clamp((int)(y0 + y * scale), 0, h - 1), yb = Math.Clamp((int)(y0 + (y + 1) * scale), ya + 1, h);
            for (int x = 0; x < tw; x++)
            {
                int xa = Math.Clamp((int)(x0 + x * scale), 0, w - 1), xb = Math.Clamp((int)(x0 + (x + 1) * scale), xa + 1, w);
                long r = 0, g = 0, b = 0;
                for (int sy = ya; sy < yb; sy++)
                    for (int sx = xa; sx < xb; sx++)
                    {
                        uint p = src[sy * w + sx];
                        r += (p >> 16) & 255; g += (p >> 8) & 255; b += p & 255;
                    }
                long n = (long)(yb - ya) * (xb - xa);
                dst[y * tw + x] = 0xFF000000u | (uint)((r + n / 2) / n) << 16 | (uint)((g + n / 2) / n) << 8 | (uint)((b + n / 2) / n);
            }
        });
        return dst;
    }
}
