// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// BasinMeasures.cs (#2285, epic #2159; foundation F-B)
//
// Measures of a categorical basin image: one outcome per pixel (>= 0), -1 = undecided, lower = not a
// launch. The entropy sum and the log-log fit are the ones the Dual-Orbit ensemble fields (#1127)
// introduced; that calculator now calls them here.
//
// Basin entropy (Daza, Wagemakers, Georgeot, Guery-Odelin & Sanjuan, Sci. Rep. 6, 2016, arXiv
//   1605.02342): cut the picture into boxes of 5 x 5 trajectories, S_i = sum p ln(1/p) over the
//   outcomes of a box; S_b = mean over all boxes, S_bb = mean over the boxes with more than one outcome.
//   S_bb > ln 2 is sufficient, not necessary, for a fractal boundary: a smooth boundary puts two outcomes
//   in nearly every boundary box. Undecided pixels gather along smooth boundaries too (launches there take
//   long), where they would be a third colour, so the test runs on S_bb without them.
// Uncertainty exponent (Grebogi, McDonald, Ott & Yorke, Phys. Lett. A 99, 1983): the share f(e) of pairs
//   a distance e apart that differ goes as e^alpha, and the boundary dimension is D = 2 - alpha in the
//   plane. Here the pairs are all pixel pairs 1, 2, 4, ... apart along x and y: no extra trajectories.
// Box counting: the boundary pixels through InterestScorer.BoxDimension.
//
// Local fields: the entropy of the w x w window round each pixel, and the exponent fitted in that window
// with weights that fall linearly to 0 at its edge. A flat window would lose the wide pairs first as a
// boundary nears the edge and read a smooth line as fractal there; under the taper a straight boundary
// keeps f proportional to e. Sums are integers, so the result does not depend on the thread count.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Abstractions.Explore;

namespace FracturingFog.Models;

/// <summary>#2285 — a least-squares line through (ln x, ln y) points.</summary>
public struct LogLogFit
{
    private double _sx, _sy, _sxx, _sxy, _syy;

    /// <summary>Points added.</summary>
    public int Count { get; private set; }

    /// <summary>Add a point; both values must be positive.</summary>
    public void Add(double x, double y)
    {
        double lx = Math.Log(x), ly = Math.Log(y);
        _sx += lx; _sy += ly; _sxx += lx * lx; _sxy += lx * ly; _syy += ly * ly; Count++;
    }

    /// <summary>The slope, NaN with fewer than two points.</summary>
    public readonly double Slope => Count < 2 ? double.NaN : (Count * _sxy - _sx * _sy) / (Count * _sxx - _sx * _sx);

    /// <summary>The slope's standard error: 0 with two points, NaN with fewer.</summary>
    public readonly double SlopeError
    {
        get
        {
            if (Count < 2) return double.NaN;
            if (Count == 2) return 0.0;
            double n = Count, dx = _sxx - _sx * _sx / n, dy = _syy - _sy * _sy / n, dxy = _sxy - _sx * _sy / n;
            return Math.Sqrt(Math.Max(0.0, dy - dxy * dxy / dx) / (n - 2) / dx);
        }
    }
}

public static class BasinMeasures
{
    /// <summary>Side of the boxes behind S_b and S_bb: 25 trajectories, the paper's default.</summary>
    public const int EntropyBox = 5;

    /// <summary>Shannon entropy in nats of <paramref name="counts"/>, which add up to <paramref name="total"/>.</summary>
    public static double Entropy(ReadOnlySpan<int> counts, int total)
    {
        double s = 0.0;
        foreach (int c in counts)
            if (c > 0) { double p = (double)c / total; s -= p * Math.Log(p); }
        return s;
    }

    /// <summary>Measure a picture. <paramref name="cats"/> has one outcome per pixel, row by row.</summary>
    public static BasinStats Measure(ReadOnlySpan<int> cats, int width, int height)
    {
        if (width < 1 || height < 1 || cats.Length < width * height) throw new ArgumentException("the picture is smaller than its size says");
        int[] c = cats[..(width * height)].ToArray();
        int top = -1;
        long launches = 0, undecided = 0;
        foreach (int k in c) { if (k > top) top = k; if (k >= -1) launches++; if (k == -1) undecided++; }
        var seen = new bool[top + 1];
        foreach (int k in c) if (k >= 0) seen[k] = true;
        int present = 0;
        foreach (bool b in seen) if (b) present++;

        // Entropy boxes. Slot 0 = undecided.
        int bw = width / EntropyBox, bh = height / EntropyBox;
        var rows = new (double S, double SDecided, long Boxes, long Mixed, long MixedDecided)[bh];
        Parallel.For(0, bh, by =>
        {
            var counts = new int[top + 2];
            var r = default((double S, double SDecided, long Boxes, long Mixed, long MixedDecided));
            for (int bx = 0; bx < bw; bx++)
            {
                Array.Clear(counts);
                bool whole = true;
                for (int y = by * EntropyBox; y < (by + 1) * EntropyBox && whole; y++)
                    for (int x = bx * EntropyBox; x < (bx + 1) * EntropyBox; x++)
                    {
                        int k = c[y * width + x];
                        if (k < -1) { whole = false; break; }
                        counts[k + 1]++;
                    }
                if (!whole) continue;
                r.Boxes++;
                const int Total = EntropyBox * EntropyBox;
                int kinds = 0;
                foreach (int n in counts) if (n > 0) kinds++;
                if (kinds > 1) { r.Mixed++; r.S += Entropy(counts, Total); }
                if (kinds - (counts[0] > 0 ? 1 : 0) > 1) { r.MixedDecided++; r.SDecided += Entropy(counts.AsSpan(1), Total - counts[0]); }
            }
            rows[by] = r;
        });
        double s = 0, sd = 0;
        long boxes = 0, mixed = 0, mixedDecided = 0;
        foreach (var r in rows) { s += r.S; sd += r.SDecided; boxes += r.Boxes; mixed += r.Mixed; mixedDecided += r.MixedDecided; }

        // Uncertain pairs at 1, 2, 4, ... pixels.
        var levels = new List<UncertaintyLevel>();
        var fit = new LogLogFit();
        for (int e = 1; e <= Math.Max(1, Math.Min(width, height) / 16); e *= 2)
        {
            long pairs = 0, differ = 0;
            Parallel.For(0, height, () => (P: 0L, D: 0L), (y, _, t) =>
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    int a = c[row + x];
                    if (a < -1) continue;
                    if (x + e < width && c[row + x + e] is >= -1 and var b) { t.P++; if (a != b) t.D++; }
                    if (y + e < height && c[row + x + e * width] is >= -1 and var d) { t.P++; if (a != d) t.D++; }
                }
                return t;
            }, t => { Interlocked.Add(ref pairs, t.P); Interlocked.Add(ref differ, t.D); });
            if (pairs == 0) break;
            double f = (double)differ / pairs;
            levels.Add(new UncertaintyLevel(e, f));
            if (differ > 0) fit.Add(e, f);
        }

        // Boundary pixels: another outcome to the right or below.
        var edge = new bool[width * height];
        long edges = 0;
        for (int y = 0, i = 0; y < height; y++)
            for (int x = 0; x < width; x++, i++)
                if (c[i] >= -1 && ((x + 1 < width && c[i + 1] >= -1 && c[i + 1] != c[i]) || (y + 1 < height && c[i + width] >= -1 && c[i + width] != c[i])))
                { edge[i] = true; edges++; }

        return new BasinStats(width, height, present, launches > 0 ? (double)undecided / launches : double.NaN,
            EntropyBox, boxes, mixed, boxes > 0 ? s / boxes : double.NaN, mixed > 0 ? s / mixed : boxes > 0 ? 0.0 : double.NaN,
            mixedDecided > 0 ? sd / mixedDecided : boxes > 0 ? 0.0 : double.NaN,
            launches > 0 ? (double)edges / launches : double.NaN, levels, fit.Slope, fit.SlopeError,
            edges > 0 ? InterestScorer.BoxDimension(edge, width, height) : double.NaN);
    }

    /// <summary>The entropy in nats of the outcomes in the <paramref name="window"/> x <paramref name="window"/>
    /// pixels round each pixel (clipped at the picture's edge; undecided is an outcome); NaN where the pixel is
    /// not a launch.</summary>
    public static double[] LocalEntropy(int[] cats, int width, int height, int window, CancellationToken ct = default, byte[]? kindsOut = null)
    {
        int r = BasinFieldFamilies.Window(window) / 2, top = -1;
        foreach (int k in cats) if (k > top) top = k;
        var result = new double[width * height];
        var xlnx = new double[(2 * r + 1) * (2 * r + 1) + 1];
        for (int n = 2; n < xlnx.Length; n++) xlnx[n] = n * Math.Log(n);
        Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, () => new int[top + 2], (y, _, counts) =>
        {
            Array.Clear(counts);
            int y0 = Math.Max(0, y - r), y1 = Math.Min(height - 1, y + r), total = 0;
            void Column(int x, int sign)
            {
                for (int v = y0; v <= y1; v++)
                    if (cats[v * width + x] is >= -1 and var k) { counts[k + 1] += sign; total += sign; }
            }
            for (int x = 0; x < Math.Min(r, width); x++) Column(x, 1);
            for (int x = 0; x < width; x++)
            {
                if (x + r < width) Column(x + r, 1);
                if (x - r - 1 >= 0) Column(x - r - 1, -1);
                int i = y * width + x;
                if (cats[i] < -1) { result[i] = double.NaN; continue; }
                double sum = 0;
                int kinds = 0;
                foreach (int n in counts) if (n > 0) { kinds++; sum += xlnx[n]; }
                if (kindsOut != null) kindsOut[i] = (byte)Math.Min(255, kinds - (counts[0] > 0 ? 1 : 0));
                result[i] = kinds < 2 ? 0.0 : Math.Log(total) - sum / total;   // = sum p ln(1/p)
            }
            return counts;
        }, _ => { });
        return result;
    }

    /// <summary>#2264 — the pixels within <paramref name="line"/> pixels of a change of outcome: at 1 those with a
    /// different outcome directly beside, above or below them (undecided counts as one).</summary>
    public static bool[] Edges(int[] cats, int width, int height, int line)
    {
        int reach = Math.Clamp(line, 1, BasinFieldFamilies.MaxEdgeWidth) - 1;
        var edge = new bool[width * height];
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x, c = cats[i];
                if (c < -1) continue;
                bool Other(int j) => cats[j] >= -1 && cats[j] != c;
                edge[i] = (x > 0 && Other(i - 1)) || (x + 1 < width && Other(i + 1)) || (y > 0 && Other(i - width)) || (y + 1 < height && Other(i + width));
            }
        });
        if (reach == 0) return edge;
        // Distance along each row to its nearest edge pixel, then the disc of radius `reach` over the rows.
        var along = new int[width * height];
        const int Far = 1 << 14;
        Parallel.For(0, height, y =>
        {
            int d = Far;
            for (int x = 0, i = y * width; x < width; x++, i++) along[i] = d = edge[i] ? 0 : Math.Min(Far, d + 1);
            d = Far;
            for (int x = width - 1, i = y * width + x; x >= 0; x--, i--) along[i] = Math.Min(along[i], d = edge[i] ? 0 : Math.Min(Far, d + 1));
        });
        var wide = new bool[width * height];
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                if (cats[i] < -1) continue;
                for (int v = Math.Max(0, y - reach); v <= Math.Min(height - 1, y + reach) && !wide[i]; v++)
                    wide[i] = along[v * width + x] * along[v * width + x] + (v - y) * (v - y) <= reach * reach;
            }
        });
        return wide;
    }

    /// <summary>The uncertainty exponent fitted round each pixel, from pairs 1, 2, 4, ... pixels apart (at most
    /// half the window), centred on it with weights falling to 0 at the window's edge. NaN where fewer than two
    /// separations find a difference, or the pixel is not a launch.</summary>
    public static double[] LocalExponent(int[] cats, int width, int height, int window, CancellationToken ct = default)
    {
        int r = Math.Max(2, BasinFieldFamilies.Window(window) / 2);
        var eps = new List<int>();
        for (int e = 1; e <= r; e *= 2) eps.Add(e);
        var result = new double[width * height];
        const int Band = 32;
        Parallel.For(0, (height + Band - 1) / Band, new ParallelOptions { CancellationToken = ct }, b =>
        {
            int from = b * Band, to = Math.Min(height, from + Band), n = (to - from) * width;
            int lo = Math.Max(0, from - r), hi = Math.Min(height, to + r);
            var fits = new LogLogFit[n];
            var raw = new (int D, int P)[(hi - lo) * width];
            var mid = new (int D, int P)[n];
            foreach (int e in eps)
            {
                ct.ThrowIfCancellationRequested();
                int left = e / 2, right = e - left;
                for (int y = lo; y < hi; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int d = 0, p = 0;
                        if (x - left >= 0 && x + right < width) Pair(cats[y * width + x - left], cats[y * width + x + right]);
                        if (y - left >= 0 && y + right < height) Pair(cats[(y - left) * width + x], cats[(y + right) * width + x]);
                        raw[(y - lo) * width + x] = (d, p);
                        void Pair(int one, int two) { if (one >= -1 && two >= -1) { p++; if (one != two) d++; } }
                    }
                for (int y = from; y < to; y++)
                    for (int v = Math.Max(lo, y - r); v <= Math.Min(hi - 1, y + r); v++)
                    {
                        int w = r + 1 - Math.Abs(v - y), src = (v - lo) * width, dst = (y - from) * width;
                        if (v == Math.Max(lo, y - r)) Array.Clear(mid, dst, width);
                        for (int x = 0; x < width; x++) { mid[dst + x].D += w * raw[src + x].D; mid[dst + x].P += w * raw[src + x].P; }
                    }
                for (int i = 0; i < n; i++)
                {
                    int x = i % width, row = i - x;
                    long d = 0, p = 0;
                    for (int u = Math.Max(0, x - r); u <= Math.Min(width - 1, x + r); u++)
                    {
                        int w = r + 1 - Math.Abs(u - x);
                        d += w * mid[row + u].D; p += w * mid[row + u].P;
                    }
                    if (d > 0) fits[i].Add(e, (double)d / p);
                }
            }
            for (int i = 0; i < n; i++) result[from * width + i] = cats[from * width + i] < -1 ? double.NaN : fits[i].Slope;
        });
        return result;
    }
}
