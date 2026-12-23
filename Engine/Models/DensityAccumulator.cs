// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Engine/Models/DensityAccumulator.cs (#2268, epic #2159 C8)
//
// Hits per pixel, and hits as brightness. The Math Plane `cloud` statement fills one; parameter sweeps
// (#2239) are meant to use the same class. The log scale is the one the Buddhabrot family draws with
// (log(1 + hits) / log(1 + most hits), BuddhaFamilyCalculator), kept here so both use one formula; the
// equal scale is histogram equalisation by mid-rank, as in the Two Channels themes (JointEqualiser).
//
// All sums are integers, so the result does not depend on the order the points arrive in.

using System;
using System.Threading.Tasks;

namespace FracturingFog.Models;

/// <summary>#2268 — a hit count per pixel, optionally with the sum of the hits' colours.</summary>
public sealed class DensityAccumulator
{
    public int Width { get; }
    public int Height { get; }
    public uint[] Hits { get; }
    /// <summary>Points that landed on a pixel, and points that fell outside the frame.</summary>
    public long Inside { get; private set; }
    public long Outside { get; private set; }

    private readonly long[]? _r, _g, _b;

    public DensityAccumulator(int width, int height, bool colours = false)
    {
        Width = width; Height = height;
        Hits = new uint[width * height];
        if (colours) { _r = new long[Hits.Length]; _g = new long[Hits.Length]; _b = new long[Hits.Length]; }
    }

    /// <summary>One point at pixel coordinates (x, y): pixel i spans [i, i + 1).</summary>
    public void Add(double x, double y, uint argb = 0)
    {
        if (!(x >= 0 && x < Width && y >= 0 && y < Height)) { Outside++; return; }
        int i = (int)y * Width + (int)x;
        Hits[i]++;
        Inside++;
        if (_r == null) return;
        _r[i] += (argb >> 16) & 0xFF; _g![i] += (argb >> 8) & 0xFF; _b![i] += argb & 0xFF;
    }

    /// <summary>The mean colour of pixel <paramref name="i"/>'s hits (opaque; black without colours or hits).</summary>
    public uint MeanColour(int i)
    {
        long n = Hits[i];
        if (_r == null || n == 0) return 0xFF000000u;
        uint M(long s) => (uint)((s + n / 2) / n);
        return 0xFF000000u | (M(_r[i]) << 16) | (M(_g![i]) << 8) | M(_b![i]);
    }

    /// <summary>1 / log(1 + <paramref name="most"/>), the factor of <see cref="Log"/>.</summary>
    public static double LogScale(uint most) => 1.0 / Math.Log(most + 1.0);

    /// <summary>log(1 + hits) as a share of log(1 + most hits).</summary>
    public static double Log(uint hits, double logScale) => Math.Log(hits + 1.0) * logScale;

    /// <summary>Each pixel's density in (0, 1]; 0 where nothing landed.</summary>
    public float[] Tone(DensityScale scale)
    {
        var t = new float[Hits.Length];
        uint most = 0;
        int used = 0;
        foreach (uint h in Hits) if (h > 0) { used++; if (h > most) most = h; }
        if (used == 0) return t;
        float[] sorted = Array.Empty<float>();
        if (scale == DensityScale.Equal)
        {
            sorted = new float[used];
            int k = 0;
            foreach (uint h in Hits) if (h > 0) sorted[k++] = h;
            Array.Sort(sorted);
        }
        double inv = LogScale(most);
        Parallel.For(0, Height, y =>
        {
            for (int i = y * Width, end = i + Width; i < end; i++)
            {
                uint h = Hits[i];
                if (h == 0) continue;
                t[i] = (float)(scale switch
                {
                    DensityScale.Off => 1.0,
                    DensityScale.Linear => h / (double)most,
                    DensityScale.Equal => JointEqualiser.Rank(sorted, h),
                    _ => Log(h, inv),
                });
            }
        });
        return t;
    }

    /// <summary><paramref name="argb"/> at density <paramref name="t"/>: a quarter of its brightness for the
    /// rarest pixel, all of it for the densest.</summary>
    public static uint Shade(uint argb, double t)
    {
        double k = 0.25 + 0.75 * Math.Clamp(t, 0, 1);
        uint Ch(int sh) => (uint)(((argb >> sh) & 0xFF) * k + 0.5);
        return (argb & 0xFF000000u) | (Ch(16) << 16) | (Ch(8) << 8) | Ch(0);
    }
}
