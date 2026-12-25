// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Calculators/FrameMask.cs
//
// #1811 / #1814 — computing only some of a frame's pixels, for the CalcGen calculators:
//   • the mask of an adaptive anti-aliasing sample (#1344 / #1382), and
//   • the masked passes of a solid-region frame (#1343, SolidRegionSubdivision.cs).
//
// The generated code asks Row / Batch / Pixel in its loops and hands the frame to Render, so the
// template stays small and the subdivision's types stay internal (a hot-loaded calculator is its own
// assembly and sees public types only). It is EscapeTimeCalculator.SolidRegions.cs' mask state behind a
// class: a SIMD batch is computed when any of its lanes is marked, and then written whole; each lane is
// what a full frame gives it, since a lane depends on its own pixel alone and a batch covers the same
// lanes as in a full frame.

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using FracturingFog.Perturbation;

namespace FracturingFog;

/// <summary>#1811 / #1814 — which pixels of a frame a calculator computes, and the passes that compute them.</summary>
public sealed class FrameMask
{
    private byte[]? _mask;       // this pass's marked pixels (null = every pixel)
    private bool[]? _rows;       // rows with at least one marked pixel
    private byte[]? _done;       // pixels a batch wrote this frame
    private byte[]? _count;      // diagnostics: times each pixel was computed
    private readonly Func<int, bool> _pixel;

    public FrameMask() => _pixel = Pixel;

    // ── What the calculator's loops ask ─────────────────────────────────────

    /// <summary>Row <paramref name="y"/> has a pixel to compute.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Row(int y) => _rows == null || _rows[y];

    /// <summary>Pixel <paramref name="idx"/> is to be computed (asked once, by the loop that computes it).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Pixel(int idx) => _mask == null || Take(idx, 1);

    /// <summary>One of the <paramref name="lanes"/> pixels from <paramref name="idx"/> on (all in one row)
    /// is to be computed; the caller then writes them all.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Batch(int idx, int lanes) => _mask == null || Take(idx, lanes);

    private bool Take(int idx, int lanes)
    {
        if (_mask.AsSpan(idx, lanes).IndexOfAnyExcept((byte)0) < 0) return false;
        _done?.AsSpan(idx, lanes).Fill(1);
        if (_count is { } n)
            for (int i = idx; i < idx + lanes; i++) n[i]++;
        return true;
    }

    /// <summary><see cref="Pixel"/> for <see cref="PerturbationEngine"/>; null when every pixel is computed.</summary>
    public Func<int, bool>? Marked => _mask == null ? null : _pixel;

    /// <summary>The engine's reference orbit, kept over the passes of one solid-region frame (they share its
    /// centre, zoom and cap); null for any other frame.</summary>
    public PerturbationEngine.FrameReference? Reference { get; private set; }

    // ── What the last frame did ─────────────────────────────────────────────

    /// <summary>Pixels the last frame filled without iterating.</summary>
    public long FilledPixels { get; private set; }
    /// <summary>Masked passes of the last solid-region frame (0: an ordinary frame).</summary>
    public int Passes { get; private set; }
    /// <summary>Auto: the share of the grid rows' pixels in long runs of in-set pixels (NaN: not measured).</summary>
    public double CostlyShare { get; private set; } = double.NaN;
    /// <summary>Auto computed the rest of the last frame whole.</summary>
    public bool Declined { get; private set; }

    /// <summary>Diagnostics: keep <see cref="FilledMask"/> and <see cref="ComputeCount"/>.</summary>
    public bool Capture { get; set; }
    public byte[]? FilledMask { get; private set; }
    public byte[]? ComputeCount { get; private set; }

    // ── The frame ───────────────────────────────────────────────────────────

    /// <summary>Run a frame: <paramref name="pass"/> renders it, asking this mask which pixels to compute.
    /// With <paramref name="pixelMask"/> (one byte per pixel) it runs once, over the marked pixels; else,
    /// with <paramref name="solid"/> and a frame large enough, as the passes of a solid-region subdivision;
    /// else once, over every pixel. <paramref name="aux"/> are the frame's other per-pixel buffers.</summary>
    public void Render(byte[]? pixelMask, bool solid, bool auto, int width, int height, int maxIterations,
        int[] iterations, uint[] colors, float[][] aux, Action<CancellationToken> pass, CancellationToken ct)
    {
        FilledPixels = 0; Passes = 0; CostlyShare = double.NaN; Declined = false;
        FilledMask = null; ComputeCount = null;
        try
        {
            if (pixelMask != null && pixelMask.Length == width * height)
            {
                _rows = RowsOf(pixelMask, width, height);
                _mask = pixelMask;
                pass(ct);
            }
            else if (solid && SolidRegionSubdivision.FrameFits(width, height))
            {
                var stats = new SolidRegionStats(Capture, width * height);
                FilledMask = stats.FilledMask;
                ComputeCount = stats.BatchCount;
                Reference = new PerturbationEngine.FrameReference();
                try { SolidRegionSubdivision.Run(new Target(this, width, height, maxIterations, iterations, colors, aux, pass), auto, stats, ct); }
                finally
                {
                    FilledPixels = stats.Filled; Passes = stats.Passes;
                    CostlyShare = stats.CostlyShare; Declined = stats.Declined;
                }
            }
            else pass(ct);
        }
        finally { Clear(); }
    }

    private void Clear() { _mask = null; _rows = null; _done = null; _count = null; Reference = null; }

    private static bool[] RowsOf(byte[] mask, int width, int height)
    {
        var rows = new bool[height];
        for (int y = 0; y < height; y++) rows[y] = mask.AsSpan(y * width, width).IndexOfAnyExcept((byte)0) >= 0;
        return rows;
    }

    private sealed class Target(FrameMask owner, int width, int height, int maxIterations, int[] iterations, uint[] colors,
        float[][] aux, Action<CancellationToken> pass) : ISolidRegionTarget
    {
        public int Width => width;
        public int Height => height;
        public int MaxIterations => maxIterations;
        public int[] SolidIterations => iterations;
        public uint[] SolidColors => colors;
        public float[][] SolidAux => aux;

        public void SolidBegin(byte[] done, byte[]? batchCount) { owner._done = done; owner._count = batchCount; }

        public void SolidPass(byte[]? mark, bool[]? rows, CancellationToken ct)
        {
            owner._mask = mark;
            owner._rows = rows;
            pass(ct);
        }

        public bool SolidFrameOnGpu => false;   // a GPU frame does not come here
        public bool SolidFewPasses => false;
        public double SolidAutoMinCostlyShare => SolidRegionSubdivision.AutoMinCostlyShare;
        public bool SolidFreeInSet(int x, int y) => false;   // no closed-form in-set test
        public System.Collections.Generic.IReadOnlyList<SolidRect>? SolidRegions => null;
        public void SolidEnd(CancellationToken ct) => owner.Clear();
    }
}
