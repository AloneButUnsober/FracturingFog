// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2132 (spike): a Buddhabrot whose visits carry a phase. Visit number n of an orbit adds exp(i w n) instead of 1:
//
//     H_w(pixel) = sum over orbits, sum over n with z_n in the pixel, of exp(i w n)
//
// which is the Fourier transform of the Buddhabrot (Melinda Green) along the iteration number. The averages it is made of are the
// harmonic time averages of Levnajic and Mezic (harmonic mesochronic plots, 2008), there drawn over the starting point, here
// collected where the orbit goes.
//
// SpectralSampler repeats BuddhaUniformSampler draw for draw (same stream, same cycle detection, same splat), so at w = 0 it has to
// give the plain Buddhabrot bit for bit. What a visit adds is left to a sink. FixedSink is the one meant for the product: whole
// numbers only, so threads and the GPU give the same sum in any order.
//
// Report: Docs/Technical/Spectral-Buddhabrot-Spike.md. Probe: --spectralbuddhaprobe.

using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Rendering;

namespace FracturingFog.Spectral;

/// <summary>What one recorded visit does. The visit numbers are first, first + step, ... (repeats of them): more than one only for the
/// cycle at the end of a bounded orbit, which the sampler visits once for all its turns.</summary>
internal interface IVisitSink
{
    void Visit(int pixel, int first, int step, uint repeats);
}

/// <summary>w as a whole-number phase: a turn is 2^32, so n * w wraps by itself and does not drift. Weights are cos and sin times
/// <see cref="Unit"/>, rounded, from a table of <see cref="Size"/> entries.</summary>
internal readonly struct PhaseWheel(double turns)
{
    public const int Bits = 12, Size = 1 << Bits, Unit = 256;
    public static readonly int[] Cos = Table();
    public readonly uint Step = (uint)(long)Math.Round((turns - Math.Floor(turns)) * 4294967296.0);

    private static int[] Table()
    {
        var t = new int[Size];
        for (int i = 0; i < Size; i++) t[i] = (int)Math.Round(Unit * Math.Cos(2 * Math.PI * i / Size));
        return t;
    }

    public (int Re, int Im) Weight(int n)
    {
        uint i = (unchecked((uint)n * Step) + (1u << (31 - Bits))) >> (32 - Bits);
        return (Cos[i], Cos[(i - Size / 4) & (Size - 1)]);
    }

    /// <summary>The sum over n = first, first + step, ... (repeats terms), as a closed form for long runs.</summary>
    public (int Re, int Im) Weight(int first, int step, uint repeats)
    {
        var (a, b) = Weight(first);
        if (repeats == 1) return (a, b);
        uint d = unchecked((uint)step * Step);
        if (d == 0) return ((int)(a * repeats), (int)(b * repeats));
        double half = Math.PI * unchecked((int)d) / 4294967296.0, r = Unit * Math.Sin(half * repeats) / Math.Sin(half);
        double mid = 2 * Math.PI * (unchecked((uint)first * Step) / 4294967296.0) + half * (repeats - 1.0);
        return ((int)Math.Round(r * Math.Cos(mid)), (int)Math.Round(r * Math.Sin(mid)));
    }
}

/// <summary>Counts and one or more frequencies, in whole numbers; safe from several threads.</summary>
internal sealed class FixedSink(int pixels, params double[] turns) : IVisitSink
{
    public readonly PhaseWheel[] Wheels = Array.ConvertAll(turns, t => new PhaseWheel(t));
    public readonly uint[] Hits = new uint[pixels];
    public readonly int[][] Re = Make(turns.Length, pixels), Im = Make(turns.Length, pixels);

    private static int[][] Make(int k, int n) { var a = new int[k][]; for (int i = 0; i < k; i++) a[i] = new int[n]; return a; }

    public void Visit(int pixel, int first, int step, uint repeats)
    {
        Interlocked.Add(ref Hits[pixel], repeats);
        for (int k = 0; k < Wheels.Length; k++)
        {
            var (a, b) = Wheels[k].Weight(first, step, repeats);
            Interlocked.Add(ref Re[k][pixel], a);
            Interlocked.Add(ref Im[k][pixel], b);
        }
    }

    public Complex H(int k, int pixel) => new Complex(Re[k][pixel], Im[k][pixel]) / PhaseWheel.Unit;
}

/// <summary>The plain Buddhabrot, for timing.</summary>
internal sealed class CountSink(int pixels) : IVisitSink
{
    public readonly uint[] Hits = new uint[pixels];
    public void Visit(int pixel, int first, int step, uint repeats) => Interlocked.Add(ref Hits[pixel], repeats);
}

/// <summary>One frequency summed in double; one thread only.</summary>
internal sealed class DoubleSink(int pixels, double turns) : IVisitSink
{
    public readonly Complex[] Sum = new Complex[pixels];
    public void Visit(int pixel, int first, int step, uint repeats)
    {
        for (uint m = 0; m < repeats; m++) Sum[pixel] += Complex.FromPolarCoordinates(1, 2 * Math.PI * (turns * (first + (double)m * step) % 1.0));
    }
}

/// <summary>Visits counted by n mod p: p plain histograms that hold every frequency k / p exactly.</summary>
internal sealed class ResidueSink(int pixels, int p) : IVisitSink
{
    public readonly int P = p;
    public readonly uint[] Hits = new uint[pixels * p];
    public void Visit(int pixel, int first, int step, uint repeats)
    {
        if (repeats == 1 || step % P == 0) { Interlocked.Add(ref Hits[pixel * P + first % P], repeats); return; }
        // The residues of first + m step run round a cycle of at most P values.
        uint each = repeats / (uint)P, rest = repeats % (uint)P;
        for (int m = 0; m < P; m++)
            Interlocked.Add(ref Hits[pixel * P + (int)((first + (long)m * step) % P)], each + (m < rest ? 1u : 0u));
    }

    public Complex H(int pixel, int k)
    {
        Complex s = 0;
        for (int r = 0; r < P; r++) s += Hits[pixel * P + r] * Complex.FromPolarCoordinates(1, 2 * Math.PI * ((long)k * r % P) / P);
        return s;
    }
}

internal static class SpectralSampler
{
    private static uint Wang(uint x) { x = (x ^ 61u) ^ (x >> 16); x *= 9u; x ^= x >> 4; x *= 0x27d4eb2du; x ^= x >> 15; return x; }

    private static uint Pcg(ref uint s)
    {
        s = s * 747796405u + 2891336453u;
        uint w = ((s >> (int)((s >> 28) + 4u)) ^ s) * 277803737u;
        return (w >> 22) ^ w;
    }

    private static float Rnd(ref uint s) => (float)(Pcg(ref s) >> 8) * (1.0f / 16777216.0f);

    private static void Step(ref float zr, ref float zi, float cx, float cy)
    {
        float nzr = zr * zr - zi * zi + cx, nzi = 2.0f * zr * zi + cy;
        zr = nzr; zi = nzi;
    }

    /// <summary>Draw c only from a small square (centre, half-width) instead of the whole plane; for tests.</summary>
    internal readonly record struct Window(double X, double Y, double Half);

    /// <summary>The whole batch over all cores. <paramref name="from"/>: visits before this number are not drawn.</summary>
    public static void Parallel<TSink>(in GpuBuddhaBatch b, TSink sink, int from = 1, Window? only = null) where TSink : IVisitSink
    {
        const int chunk = 8192;
        var batch = b;
        System.Threading.Tasks.Parallel.For(0, (b.Samples + chunk - 1) / chunk,
            i => Run(batch, sink, i * chunk, Math.Min(chunk, batch.Samples - i * chunk), from, only));
    }

    public static void Run<TSink>(in GpuBuddhaBatch b, TSink sink, int firstSample, int count, int from = 1, Window? only = null) where TSink : IVisitSink
    {
        int w = b.Width, h = b.Height, maxOrbit = b.MaxOrbit;
        float scale = (float)b.Scale, midX = (float)b.MidX, midY = (float)b.MidY;
        bool inSet = b.InSet, hd = b.HighDefinition;

        void Bilinear(float fx, float fy, int n, int step, uint repeats, ref uint rng)
        {
            float x0 = MathF.Floor(fx), y0 = MathF.Floor(fy);
            int xi = Rnd(ref rng) < fx - x0 ? (int)x0 + 1 : (int)x0;
            int yi = Rnd(ref rng) < fy - y0 ? (int)y0 + 1 : (int)y0;
            if ((uint)xi < (uint)w && (uint)yi < (uint)h) sink.Visit(yi * w + xi, n, step, repeats);
        }
        void Point(float zr, float zi, int n, int step, uint repeats, ref uint rng)
        {
            if (!hd)
            {
                int ix = (int)((zr - midX) / scale + w * 0.5f), iy = (int)((zi - midY) / scale + h * 0.5f);
                if ((uint)ix < (uint)w && (uint)iy < (uint)h) sink.Visit(iy * w + ix, n, step, repeats);
            }
            else
            {
                float inv = 1.0f / scale, fx = (zr - midX) * inv + w * 0.5f;
                Bilinear(fx, (zi - midY) * inv + h * 0.5f, n, step, repeats, ref rng);
                Bilinear(fx, (-zi - midY) * inv + h * 0.5f, n, step, repeats, ref rng);
            }
        }

        for (uint g = (uint)firstSample, end = (uint)(firstSample + count); g < end; g++)
        {
            uint rng = Wang(b.Seed ^ Wang(g * 0x9E3779B9u + Wang((uint)b.Batch + 0x632BE5ABu)));
            float cx = -2.5f + Rnd(ref rng) * 4.0f, cy = -1.5f + Rnd(ref rng) * 3.0f;
            if (only is { } win) { cx = (float)(win.X + ((cx + 2.5f) / 2 - 1) * win.Half); cy = (float)(win.Y + ((cy + 1.5f) / 1.5 - 1) * win.Half); }
            if (!inSet)
            {
                float dx = cx + 1f;
                if (dx * dx + cy * cy < 0.0625f) continue;
                float xq = cx - 0.25f, q = xq * xq + cy * cy;
                if (q * (q + xq) < 0.25f * cy * cy) continue;
            }

            float zr = 0, zi = 0, sr = 0, si = 0;
            int next = 1, lam = 0, iter;
            for (iter = 0; iter < maxOrbit; iter++)
            {
                if (zr * zr + zi * zi > 4f) break;
                if (iter > 0)
                {
                    if (zr == sr && zi == si) { lam = 1; break; }
                    if (iter == next) { sr = zr; si = zi; next <<= 1; }
                }
                Step(ref zr, ref zi, cx, cy);
            }
            bool escaped = lam == 0 && iter < maxOrbit;
            if (inSet == escaped || (escaped && iter < b.MinIter)) continue;
            int recLen = escaped ? iter : maxOrbit;

            zr = 0; zi = 0; sr = 0; si = 0; next = 1; lam = 0;
            int k, sk = 0;
            for (k = 0; k < recLen; k++)
            {
                if (k >= from) Point(zr, zi, k, 1, 1, ref rng);
                if (inSet && k > 0)
                {
                    if (zr == sr && zi == si) { lam = k - sk; break; }
                    if (k == next) { sr = zr; si = zi; sk = k; next <<= 1; }
                }
                Step(ref zr, ref zi, cx, cy);
            }
            for (int i = 1; lam > 0 && i <= lam; i++)
            {
                Step(ref zr, ref zi, cx, cy);
                int first = k + i;
                if (first >= recLen) break;
                Point(zr, zi, first, lam, (uint)((recLen - 1 - first) / lam + 1), ref rng);
            }
        }
    }
}
