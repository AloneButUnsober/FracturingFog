// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// SolidBlockFill.cs (#2049, physics epic #2048; the #1970 black hole solid blocks, moved here)
//
// Solid blocks for basin maps: the frame is cut into Block x Block tiles; each tile's outer
// ring is traced, and when every ring pixel has the same fillable outcome the inside is filled
// from the ring instead of traced. This is the rectangle idea of Mariani-Silver subdivision
// (FF's SolidRegionSubdivision, #1343 / #1394) at a single tile size, for scattering families
// whose pixel colour is a function of the outcome alone (a fill is then exact when it is right).
// The known risk is an island of another outcome wholly inside a tile, which the ring cannot
// see; the families keep it opt-in and their tests measure it.
//
// Moved from BlackHoleShadowCalculator (#1970) so Hénon-Heiles (#2049) and the other ODE families
// share it. The fill has two steps, on both routes: trace the rings of the whole frame (RingMask),
// fill the uniform tiles, trace what is left (FillUniform). On the GPU each is one batch
// (OdeGpuFrame); on the CPU each is one parallel loop over its pixels, so a few long trajectories do
// not leave the other threads idle, as they did when a thread owned a whole tile. SolidBlocks (below)
// is the opt-in of the physics families: when it applies and how their buffers are filled.

using System;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Interefaces;
using FracturingFog.Models;

namespace FracturingFog;

public static class SolidBlockFill
{
    /// <summary>Tile size in pixels (the ring is traced, the inside filled).</summary>
    public const int Block = 16;

    private readonly record struct Tile(int X0, int Y0, int X1, int Y1)
    {
        /// <summary>No inside to fill.</summary>
        public bool AllRing => X1 - X0 < 3 || Y1 - Y0 < 3;
        public long Inside => (long)(X1 - X0 - 2) * (Y1 - Y0 - 2);
        public bool OnRing(int x, int y) => x == X0 || x == X1 - 1 || y == Y0 || y == Y1 - 1;
    }

    /// <summary>Tiles in a frame.</summary>
    public static int TileCount(int width, int height) => ((width + Block - 1) / Block) * ((height + Block - 1) / Block);

    private static Tile TileAt(int b, int width, int height)
    {
        int bw = (width + Block - 1) / Block;
        int x0 = (b % bw) * Block, y0 = (b / bw) * Block;
        return new(x0, y0, Math.Min(width, x0 + Block), Math.Min(height, y0 + Block));
    }

    private static bool RingUniform(in Tile t, int width, Func<int, int> outcome, Func<int, bool> fillable)
    {
        int g0 = outcome(t.Y0 * width + t.X0);
        if (!fillable(g0)) return false;
        for (int x = t.X0; x < t.X1; x++)
            if (outcome(t.Y0 * width + x) != g0 || outcome((t.Y1 - 1) * width + x) != g0) return false;
        for (int y = t.Y0 + 1; y < t.Y1 - 1; y++)
            if (outcome(y * width + t.X0) != g0 || outcome(y * width + t.X1 - 1) != g0) return false;
        return true;
    }

    private static void FillInside(in Tile t, int width, Action<int, int> fill)
    {
        int from = t.Y0 * width + t.X0;
        for (int y = t.Y0 + 1; y < t.Y1 - 1; y++)
            for (int x = t.X0 + 1; x < t.X1 - 1; x++) fill(from, y * width + x);
    }

    /// <summary>Run the frame. <paramref name="trace"/> computes pixel (x, y) into the frame's buffers;
    /// <paramref name="outcome"/> reads a computed pixel's outcome; <paramref name="fillable"/> says
    /// whether a uniform ring of that outcome may be filled; <paramref name="fill"/> copies pixel
    /// <c>from</c> into pixel <c>to</c>. Returns the number of filled pixels. <paramref name="rowDone"/> runs
    /// once per <paramref name="width"/> pixels finished (progress: <paramref name="height"/> times in all).</summary>
    public static long Run(int width, int height, Action<int, int> trace, Func<int, int> outcome,
        Func<int, bool> fillable, Action<int, int> fill, CancellationToken ct, Action? rowDone = null)
    {
        long done = 0;
        void Finished(long n)
        {
            if (rowDone == null || n == 0) return;
            long now = Interlocked.Add(ref done, n);
            for (long k = (now - n) / width; k < now / width; k++) rowDone();
        }
        void Trace(byte[] mask)
        {
            var todo = new int[mask.Length];
            int n = 0;
            for (int i = 0; i < mask.Length; i++) if (mask[i] != 0) todo[n++] = i;
            Parallel.For(0, n, new ParallelOptions { CancellationToken = ct }, k =>
            {
                trace(todo[k] % width, todo[k] / width);
                Finished(1);
            });
        }
        Trace(RingMask(width, height));
        long filled = FillUniform(width, height, outcome, fillable, fill, out var rest);
        Finished(filled);
        Trace(rest);
        return filled;
    }

    /// <summary>#2049 — the pixels to trace first: 1 on every tile's ring (all of a tile with no inside).</summary>
    public static byte[] RingMask(int width, int height)
    {
        var mask = new byte[width * height];
        for (int b = 0, n = TileCount(width, height); b < n; b++)
        {
            var t = TileAt(b, width, height);
            for (int y = t.Y0; y < t.Y1; y++)
                for (int x = t.X0; x < t.X1; x++)
                    if (t.AllRing || t.OnRing(x, y)) mask[y * width + x] = 1;
        }
        return mask;
    }

    /// <summary>#2049 — once the rings are traced: fill the inside of every tile whose ring is uniform, and
    /// mark the inside of the others in <paramref name="rest"/> (1 = still to trace). Returns the number of
    /// filled pixels.</summary>
    public static long FillUniform(int width, int height, Func<int, int> outcome, Func<int, bool> fillable,
        Action<int, int> fill, out byte[] rest)
    {
        var left = new byte[width * height];
        long filled = 0;
        Parallel.For(0, TileCount(width, height), b =>
        {
            var t = TileAt(b, width, height);
            if (t.AllRing) return;
            if (RingUniform(in t, width, outcome, fillable))
            {
                FillInside(in t, width, fill);
                Interlocked.Add(ref filled, t.Inside);
                return;
            }
            for (int y = t.Y0 + 1; y < t.Y1 - 1; y++)
                for (int x = t.X0 + 1; x < t.X1 - 1; x++) left[y * width + x] = 1;
        });
        rest = left;
        return filled;
    }
}

/// <summary>#2049 — a calculator that can skip the inside of solid basins.</summary>
public interface ISolidBlockSource
{
    /// <summary>Pixels the last frame filled from a traced ring instead of tracing (0 = none).</summary>
    long LastSolidFilled { get; }
}

/// <summary>#2049 — solid blocks of the physics basin families (<see cref="FractalParameters.PhysicsSolidBlocks"/>;
/// Hénon-Heiles keeps its own <see cref="FractalParameters.HenonHeilesSolidBlocks"/>): one frame's fill. It
/// runs only when a pixel's colour is a function of its outcome alone, so a filled pixel equals the traced
/// one: flat fate colours (<see cref="PhysicsColouringCapabilities.FlatOutcomes"/>), no theme that colours by
/// anything else, and no Relief 3D, which reads each pixel's height. A ring counts as uniform when both the
/// outcome and the colour agree on it.</summary>
public sealed class SolidBlocks
{
    /// <summary>#2199 — why a cluster sub-rect tile cannot equal the frame: its blocks start elsewhere.</summary>
    public const string SubRectRefusal = "solid blocks fill each block from its traced ring";

    private readonly sbyte[] _gates;
    private readonly float[] _smooth;
    private readonly uint[] _color;
    private readonly Action<int>? _onFill;
    private readonly TrustField? _trust;   // #2272

    private SolidBlocks(sbyte[] gates, float[] smooth, uint[] color, Action<int>? onFill, TrustField? trust)
        => (_gates, _smooth, _color, _onFill, _trust) = (gates, smooth, color, onFill, trust);

    /// <summary>Pixels filled so far.</summary>
    public long Filled { get; private set; }

    /// <summary>Whether a frame of <paramref name="type"/> with these settings and theme runs solid blocks.</summary>
    public static bool Active(FractalType type, FractalParameters p, IColorMap? map)
        => (type == FractalType.HenonHeilesBasins ? p.HenonHeilesSolidBlocks : p.PhysicsSolidBlocks && PhysicsColouringCapabilities.UsesSolidBlocks(type))
           && PhysicsColouringCapabilities.FlatOutcomes(type, p)
           && !p.Relief2DEnabled
           && map is not (IBilliardColorMap or IOutcomeColorMap)
           && !(map is INewtonColorMap && type == FractalType.ThreeBodyBasins && p.ThreeBodyView == ThreeBodyView.LagrangeBasins);

    /// <summary>The fill of one frame into these buffers, or null when solid blocks do not run (off, colours
    /// that are not flat, or a masked anti-aliasing pass). <paramref name="onFill"/> runs for each filled pixel.</summary>
    public static SolidBlocks? For(FractalType type, FractalParameters p, IColorMap map, byte[]? mask,
        sbyte[] gates, float[] smooth, uint[] color, Action<int>? onFill = null, TrustField? trust = null)
        => mask == null && Active(type, p, map) ? new(gates, smooth, color, onFill, trust) : null;

    // The outcome and its colour (every colour here is opaque, so the 24 bits are all of it).
    private int Outcome(int idx) => (_gates[idx] << 24) | (int)(_color[idx] & 0xFFFFFFu);

    private void Fill(int from, int to)
    {
        _gates[to] = _gates[from];
        _smooth[to] = _smooth[from];
        _color[to] = _color[from];
        _onFill?.Invoke(to);
        _trust?.Fill(from, to);
    }

    /// <summary>The whole frame on the CPU; <paramref name="pixel"/> traces and stores one pixel.</summary>
    public void Run(int width, int height, Action<int> pixel, CancellationToken ct, Action? rowDone = null)
        => Filled = SolidBlockFill.Run(width, height,
            (x, y) => { if (!ct.IsCancellationRequested) pixel(y * width + x); }, Outcome, static _ => true, Fill, ct, rowDone);

    /// <summary>The GPU's first batch: the ring pixels.</summary>
    internal byte[] Rings(int width, int height) => SolidBlockFill.RingMask(width, height);

    /// <summary>Between the batches: fill the uniform tiles; the pixels still to trace.</summary>
    internal byte[] FillUniform(int width, int height)
    {
        Filled = SolidBlockFill.FillUniform(width, height, Outcome, static _ => true, Fill, out var rest);
        return rest;
    }
}
