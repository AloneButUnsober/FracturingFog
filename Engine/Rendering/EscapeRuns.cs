// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// EscapeRuns.cs
//
// #2129 — a pixel of a random equation (hash, rand: #2128) run many times, each run with its own numbers, and
// coloured by what the runs did: how many of them escaped, how fast on average, or how much that varied. One run
// of a rule that draws per orbit is grain; the average over runs is smooth.
//
// Averaging many random orbits into one picture is old: Scott Draves' flames and Melinda Green's Buddhabrot
// average them over the plane (Docs/Resources-Bibliography.md, "draves-flame", "green-buddhabrot"). Here the
// average is over the runs of one pixel. The running mean and variance are Welford's ("welford-1962").
//
// The live view (UserEquationCalculator) and compiled equations (the CalcGen template) render whole frames, one
// per run, hand each to Add or AddFrame, and call Paint once.

using System;
using System.Threading;
using System.Threading.Tasks;
using FracturingFog.Interefaces;

namespace FracturingFog.Rendering;

public sealed class EscapeRuns
{
    /// <summary>The most runs a frame takes.</summary>
    public const int Max = FracturingFog.Models.FractalParameters.MaxUserEquationSamples;

    /// <summary>The runs of a frame drawn while the view moves; the full count follows when it rests.</summary>
    public const int Live = 8;

    /// <summary>The value a theme gets where every run escaped. The fraction goes in as a percentage, as if it
    /// were an iteration count out of 100, whatever the iteration cap: a theme that repeats every so many
    /// iterations then shows a few bands, not dozens of them, which would show the sampling noise.</summary>
    public const int FractionScale = 100;

    private readonly int _width, _height;
    private readonly int[] _n;
    private readonly double[] _mean, _m2;
    private byte[]? _surround;

    public EscapeRuns(int width, int height)
    {
        _width = width; _height = height;
        _n = new int[width * height];
        _mean = new double[width * height];
        _m2 = new double[width * height];
    }

    /// <summary><paramref name="kept"/> emptied, or a new one where the frame has another size: 40 MB at
    /// 1920 x 1080, too much to ask for on every frame of a drag.</summary>
    public static EscapeRuns Start(ref EscapeRuns? kept, int width, int height)
    {
        if (kept == null || kept._width != width || kept._height != height) return kept = new EscapeRuns(width, height);
        Array.Clear(kept._n); Array.Clear(kept._mean); Array.Clear(kept._m2);
        kept._surround = null;
        kept.Runs = 0;
        return kept;
    }

    /// <summary>Runs handed in so far.</summary>
    public int Runs { get; private set; }

    /// <summary>The runs a frame takes: <paramref name="samples"/> within its limits, 1 for an equation without
    /// random numbers (every run would be the same), and few while the view moves.</summary>
    public static int Count(int samples, bool drawsNumbers, bool live)
    {
        int k = drawsNumbers ? Math.Clamp(samples, 1, Max) : 1;
        return live ? Math.Min(k, Live) : k;
    }

    /// <summary>One run of pixel <paramref name="idx"/> ended before the cap, at smooth count
    /// <paramref name="count"/>. A run that did not is not reported: it counts as bounded. Different pixels may
    /// report from different threads.</summary>
    public void Add(int idx, double count)
    {
        if (!double.IsFinite(count)) count = 0;
        int n = ++_n[idx];
        double d = count - _mean[idx];
        _mean[idx] += d / n;
        _m2[idx] += d * (count - _mean[idx]);
    }

    /// <summary>Pixel <paramref name="idx"/> lies outside the escape radius: it takes the theme's surround colour.</summary>
    public void Surround(int idx)
    {
        if (_surround == null) lock (_n) _surround ??= new byte[_n.Length];
        _surround[idx] = 1;
    }

    /// <summary>A run is complete.</summary>
    public void EndRun() => Runs++;

    /// <summary>A complete run as a frame's buffers: <paramref name="iterations"/> at or above
    /// <paramref name="maxIterations"/> = bounded.</summary>
    public void AddFrame(int[] iterations, float[] smooth, int maxIterations, CancellationToken ct)
    {
        Parallel.For(0, _height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            for (int i = y * _width, end = i + _width; i < end; i++)
                if (iterations[i] < maxIterations) Add(i, smooth[i]);
        });
        EndRun();
    }

    /// <summary>The share of pixel <paramref name="idx"/>'s runs that escaped, 0 to 1.</summary>
    public double Fraction(int idx) => Runs > 0 ? (double)_n[idx] / Runs : 0;

    /// <summary>The mean smooth count of the runs that escaped; 0 when none did.</summary>
    public double Mean(int idx) => _mean[idx];

    /// <summary>The standard deviation of their smooth counts; 0 below two of them.</summary>
    public double Spread(int idx) => _n[idx] > 1 ? Math.Sqrt(_m2[idx] / (_n[idx] - 1)) : 0;

    /// <summary>The frame's buffers, for <see cref="Paint"/>.</summary>
    public readonly record struct Frame(uint[] Color, int[] Iterations, float[] Smooth, float[] NormalX, float[] NormalY);

    /// <summary>Fill the frame from the runs. The height field (<see cref="Frame.Smooth"/>) is the mean smooth
    /// count whatever the colour shows, and the normals are its gradient, turned by the view's rotation back into
    /// the plane, as the ordinary normals are. A pixel none of whose runs escaped is in the set.</summary>
    public void Paint(in Frame frame, EscapeStatistic show, IColorMap map, int maxIterations, uint inSet,
        double cosA, double sinA, CancellationToken ct)
    {
        var f = frame;
        var opts = new ParallelOptions { CancellationToken = ct };
        Parallel.For(0, _height, opts, y =>
        {
            for (int i = y * _width, end = i + _width; i < end; i++)
            {
                bool inside = _n[i] == 0 || _surround?[i] == 1;
                f.Smooth[i] = inside ? 0f : (float)_mean[i];
                f.Iterations[i] = inside ? maxIterations : (int)Math.Clamp(Math.Floor(_mean[i]), 0, maxIterations - 1);
            }
        });

        // Themes read the range from the map or from the call.
        int range = show == EscapeStatistic.Fraction ? FractionScale : maxIterations;
        float top = MathF.BitDecrement(range);   // the range itself would be the in-set colour
        uint surround = map.OutOfBoundsColor ?? inSet;
        map.MaxIterations = range;
        try
        {
            Parallel.For(0, _height, opts, y =>
            {
                for (int x = 0; x < _width; x++)
                {
                    int i = y * _width + x;
                    float nx = 0f, ny = 0f;
                    if (_surround?[i] == 1) f.Color[i] = surround;
                    else if (_n[i] == 0) f.Color[i] = inSet;
                    else
                    {
                        Normal(x, y, i, cosA, sinA, out nx, out ny);
                        double v = show switch
                        {
                            EscapeStatistic.Fraction => FractionScale * Fraction(i),
                            EscapeStatistic.Spread => Spread(i),
                            _ => _mean[i],
                        };
                        f.Color[i] = (uint)map.Map(Math.Clamp((float)v, float.MinValue, top), 0f, range, nx, ny, 0f, 0f, 0f, 0f);
                    }
                    f.NormalX[i] = nx;
                    f.NormalY[i] = ny;
                }
            });
        }
        finally { map.MaxIterations = maxIterations; }
    }

    // The direction in which an orbit escapes sooner, as a unit vector (the ordinary normals' convention), made
    // shorter where the runs do not settle it: by g²/(g² + the variance the sampling gives g).
    private void Normal(int x, int y, int i, double cosA, double sinA, out float nx, out float ny)
    {
        var (gx, vx) = Slope(i, x > 0 ? i - 1 : i, x + 1 < _width ? i + 1 : i);
        var (gy, vy) = Slope(i, y > 0 ? i - _width : i, y + 1 < _height ? i + _width : i);
        double g2 = gx * gx + gy * gy;
        if (!(g2 > 1e-24)) { nx = ny = 0f; return; }
        double k = -Math.Sqrt(g2) / (g2 + vx + vy);
        nx = (float)(k * (gx * cosA - gy * sinA));
        ny = (float)(k * (gx * sinA + gy * cosA));
    }

    // The mean count's slope from pixel a to pixel b around i, per pixel, and the variance of that figure. A
    // neighbour no run escaped from has no count: the slope is then taken from i itself.
    private (double G, double Var) Slope(int i, int a, int b)
    {
        double d = 0;
        if (Counted(a) && a != i) d++; else a = i;
        if (Counted(b) && b != i) d++; else b = i;
        if (d == 0) return (0, 0);
        return ((_mean[b] - _mean[a]) / d, (MeanVar(a) + MeanVar(b)) / (d * d));
    }

    private bool Counted(int i) => _n[i] > 0 && _surround?[i] != 1;

    private double MeanVar(int i) => _n[i] > 1 ? _m2[i] / (_n[i] - 1) / _n[i] : 0;
}
