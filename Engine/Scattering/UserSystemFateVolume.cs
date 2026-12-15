// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserSystemFateVolume.cs (#2167, Physics DSL P8 — epic #2159)
//
// 3D launch volumes for user systems. A system that names three launch variables (`launch x y z`)
// is traced once per cell of a G x G x G grid over a launch box (centre and width per launch
// variable), with the same scene, launch, integrator and fate rules as a pixel of the 2D User System
// render (UserSystemScene.Trace3). The cell centre is computed with the 2D view's own arithmetic
// (centre + (i + 0.5 - G/2) * pitch, pitch = width / G), so a z-slice of the grid is the 2D render of
// the same system at that third launch value, pixel for pixel; the grid's x, y and z are the first,
// second and third launch variables (cell index (k G + j) G + i, the layout of the Cosmic Web density
// grid).
//
// A system with only two launch variables stacks its 2D picture over its first param instead: the
// third axis sets param slot 0 (UserSysP0), one scene per z-slice, so a slice is the 2D render with that
// param value. Only a system with neither a third launch variable nor a param has no volume.
//
// Each cell gets the 2D render's colour for its outcome (UserSystemCalculator.ColourOf: one colour per
// fate, darker for later exits) and a coverage of 1 or 0 by the Show setting: Fates (every decided
// cell), OneFate (one fate's basin) or Boundaries (a decided cell with a face neighbour of another
// outcome: the basin boundary surfaces).
//
// The raymarch is the Cosmic Web volume renderer's (CosmicWeb/VolumeRaymarch, #2024): the unit cube
// seen through the orbit camera, a slab-clipped ray sampled at a fixed step, emission-absorption
// compositing front to back (Drebin, Carpenter & Hanrahan 1988) and the same early stop. FF's changes
// for categorical fates: the box is not periodic (samples clamp at the faces); the colour is
// interpolated premultiplied by coverage (colour x coverage and coverage trilinear, colour = their
// ratio), so a fate's colour never bleeds into empty cells; and each sample is shaded by the
// coverage gradient as a surface normal with a light at the eye, the gradient shading of Levoy
// ("Display of surfaces from volume data", 1988), so boundary sheets read as surfaces. The gradient is
// taken on a copy of the coverage blurred once by a 1-2-1 kernel along each axis (FF's choice): the
// sheets are stair-stepped cells, and the raw gradient turns every step into a shading band.

using System;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.CosmicWeb;
using FracturingFog.Models;

namespace FracturingFog.Scattering;

/// <summary>#2167 — the launch box of a volume: centre and width per launch variable.</summary>
public readonly record struct UserSystemLaunchBox(double CenterA, double CenterB, double CenterC,
                                                  double SpanA, double SpanB, double SpanC)
{
    public static UserSystemLaunchBox Of(FractalParameters p) => new(
        Finite(p.UserSysVolumeCenterA, 0), Finite(p.UserSysVolumeCenterB, 0), Finite(p.UserSysVolumeCenterC, 0),
        Span(p.UserSysVolumeSpanA), Span(p.UserSysVolumeSpanB), Span(p.UserSysVolumeSpanC));

    private static double Finite(double v, double d) => double.IsFinite(v) ? v : d;
    private static double Span(double v) => double.IsFinite(v) && v > 0 ? Math.Min(v, 1e12) : 4.0;

    /// <summary>The launch value at cell <paramref name="i"/> of <paramref name="g"/> along an axis: the
    /// 2D view's pixel-centre arithmetic (<c>centre + (x - width / 2) * pitch</c>, x = i + 0.5).</summary>
    public static double At(double centre, double span, int i, int g) => centre + ((i + 0.5) - g * 0.5) * (span / g);
}

/// <summary>#2167 — the traced grid: per-cell fates (the 2D render's GateBuffer values) and colours.</summary>
public sealed class UserSystemFateGrid
{
    public int Grid { get; init; }
    public UserSystemLaunchBox Box { get; init; }
    /// <summary>Per cell, (k G + j) G + i: 0..15 a fate, -1 undecided, <see cref="UserSystemCalculator.ForbiddenGate"/> not a launch.</summary>
    public sbyte[] Fates { get; init; } = Array.Empty<sbyte>();
    /// <summary>Per cell: the outcome's time (for the colour's shade).</summary>
    public float[] Times { get; init; } = Array.Empty<float>();
    /// <summary>Per cell: the fate came from the classify rule.</summary>
    public bool[] Classified { get; init; } = Array.Empty<bool>();
    /// <summary>The system's parse error, or why it has no volume (two launch variables); null when traced.</summary>
    public string? Error { get; init; }
    public int FateCount { get; init; }
    /// <summary>Count per fate 0..15 (the status bar).</summary>
    public int[] FateCells { get; init; } = new int[RealSystem.MaxFate + 1];
    public double Seconds { get; init; }
    /// <summary>What the third axis set.</summary>
    public UserSystemFateVolume.DepthAxis Depth { get; init; }
    /// <summary>#2253 — the trace's route: on the GPU (fp32), or the CPU and why.</summary>
    public FracturingFog.Render.GpuRoute Route { get; init; }
    /// <summary>#2253 — "D3D11 (device), fp32" when the GPU traced it; null on the CPU.</summary>
    public string? Backend { get; init; }
    /// <summary>#2253 — traced in fp32 for a live frame where the system's GPU precision is Double: a
    /// final frame traces it again (in double, on the CPU).</summary>
    public bool Approximate { get; init; }

    public int Index(int i, int j, int k) => (k * Grid + j) * Grid + i;

    /// <summary>The outcome of cell <paramref name="idx"/> (as the 2D render stores it).</summary>
    public UserSystemOutcome Outcome(int idx) => new()
    {
        Valid = Fates[idx] != UserSystemCalculator.ForbiddenGate, Gate = Fates[idx],
        Classified = Classified[idx], Time = Times[idx],
    };

    /// <summary>Per cell: the 2D render's colour for the outcome (0xAARRGGBB).</summary>
    public uint[] Colours(Func<UserSystemOutcome, uint> colourOf)
    {
        var c = new uint[Fates.Length];
        System.Threading.Tasks.Parallel.For(0, c.Length, i => c[i] = colourOf(Outcome(i)));
        return c;
    }
}

public static class UserSystemFateVolume
{
    public const int MinGrid = 16, MaxGrid = 256;

    public const string TwoLaunchError =
        "A launch volume needs a third axis: add 'launch x y z' to the system text (a third launch variable), or a param (the first param is then the third axis).";

    /// <summary>What the third axis sets: the third launch variable, the first param, or nothing (an error).</summary>
    public enum DepthAxis { LaunchVariable, FirstParam, None }

    public static DepthAxis DepthOf(UserSystemModel m)
        => m.Error != null ? DepthAxis.None
         : m.LaunchC >= 0 ? DepthAxis.LaunchVariable
         : m.System is { Params.Count: > 0 } ? DepthAxis.FirstParam : DepthAxis.None;

    public static int SanitiseGrid(int g) => Math.Clamp(g, MinGrid, MaxGrid);

    /// <summary>Trace every cell of the volume of <paramref name="p"/>'s system (on the CPU).</summary>
    public static UserSystemFateGrid Build(FractalParameters p, UserSystemLaunchBox box, int grid, CancellationToken ct = default)
        => Build(p, box, grid, null, ct);

    /// <summary>#2253 — as <see cref="Build(FractalParameters, UserSystemLaunchBox, int, CancellationToken)"/>, on the
    /// GPU ODE route when <paramref name="frame"/> (the calculator: its GPU compute switch, live flag and
    /// live precision) and the route allow (UserSystemFateVolumeGpu); null = the CPU.</summary>
    public static UserSystemFateGrid Build(FractalParameters p, UserSystemLaunchBox box, int grid,
        FracturingFog.Rendering.ILiveFrameCalculator? frame, CancellationToken ct = default)
    {
        int g = SanitiseGrid(grid);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var scene = UserSystemScene.Build(p);
        if (scene.Model.Error != null) return new UserSystemFateGrid { Grid = g, Box = box, Error = scene.Model.Error };
        var depth = DepthOf(scene.Model);
        if (depth == DepthAxis.None) return new UserSystemFateGrid { Grid = g, Box = box, Error = TwoLaunchError };
        // A two-variable launch: one scene per slice, param slot 0 at the slice's value.
        UserSystemScene[]? slices = null;
        if (depth == DepthAxis.FirstParam)
        {
            slices = new UserSystemScene[g];
            for (int k = 0; k < g; k++)
            {
                var q = p.Clone();
                q.SetUserSysSlot(0, UserSystemLaunchBox.At(box.CenterC, box.SpanC, k, g));
                slices[k] = UserSystemScene.Build(q);
            }
        }
        var fates = new sbyte[g * g * g];
        var times = new float[g * g * g];
        var classified = new bool[g * g * g];
        UserSystemFateVolumeGpu.Result? gpu = frame == null ? null
            : UserSystemFateVolumeGpu.TryTrace(frame, p, scene, slices, box, g, fates, times, classified, ct);
        if (gpu is { Cancelled: true }) throw new OperationCanceledException(ct);
        // One (j, k) row per work item: g^2 items keep every core busy at any grid size.
        if (gpu is not { OnGpu: true })
        Parallel.For(0, g * g, new ParallelOptions { CancellationToken = ct }, row =>
        {
            Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
            int j = row % g, k = row / g;
            double b = UserSystemLaunchBox.At(box.CenterB, box.SpanB, j, g);
            double c = UserSystemLaunchBox.At(box.CenterC, box.SpanC, k, g);
            int baseIdx = row * g;
            for (int i = 0; i < g; i++)
            {
                if (ct.IsCancellationRequested) return;
                double a = UserSystemLaunchBox.At(box.CenterA, box.SpanA, i, g);
                var o = slices != null ? slices[k].Trace(a, b, s) : scene.Trace3(a, b, c, s);
                fates[baseIdx + i] = o.Valid ? (sbyte)o.Gate : UserSystemCalculator.ForbiddenGate;
                times[baseIdx + i] = (float)o.Time;
                classified[baseIdx + i] = o.Classified;
            }
        });
        var counts = new int[RealSystem.MaxFate + 1];
        foreach (var f in fates) if (f >= 0) counts[f]++;
        return new UserSystemFateGrid
        {
            Grid = g, Box = box, Fates = fates, Times = times, Classified = classified, FateCount = scene.Model.FateCount, Depth = depth,
            FateCells = counts, Seconds = sw.Elapsed.TotalSeconds,
            Route = gpu?.Route ?? default, Backend = gpu is { OnGpu: true } ? gpu.Backend : null, Approximate = gpu?.Approximate == true,
        };
    }

    /// <summary>Coverage per cell (1 drawn, 0 empty) for a Show setting.</summary>
    public static float[] Coverage(UserSystemFateGrid fg, UserSystemVolumeShow show, int fate)
    {
        int g = fg.Grid;
        var f = fg.Fates;
        var v = new float[f.Length];
        if (f.Length == 0) return v;
        Parallel.For(0, g, k =>
        {
            for (int j = 0; j < g; j++)
                for (int i = 0; i < g; i++)
                {
                    int idx = (k * g + j) * g + i;
                    sbyte me = f[idx];
                    bool on = show switch
                    {
                        UserSystemVolumeShow.Fates => me >= 0,
                        UserSystemVolumeShow.OneFate => me == fate,
                        _ => me >= 0 && (
                               (i > 0 && f[idx - 1] != me) || (i < g - 1 && f[idx + 1] != me) ||
                               (j > 0 && f[idx - g] != me) || (j < g - 1 && f[idx + g] != me) ||
                               (k > 0 && f[idx - g * g] != me) || (k < g - 1 && f[idx + g * g] != me)),
                    };
                    v[idx] = on ? 1f : 0f;
                }
        });
        return v;
    }

    /// <summary>The coverage blurred by a 1-2-1 kernel along x, y and z (clamped at the faces): the field
    /// the shading gradient is taken on.</summary>
    public static float[] Smoothed(float[] v, int g)
    {
        var a = (float[])v.Clone();
        var b = new float[v.Length];
        for (int axis = 0; axis < 3; axis++)
        {
            int stride = axis == 0 ? 1 : axis == 1 ? g : g * g;
            var src = a; var dst = b;
            Parallel.For(0, g, k =>
            {
                for (int j = 0; j < g; j++)
                    for (int i = 0; i < g; i++)
                    {
                        int idx = (k * g + j) * g + i;
                        int c = axis == 0 ? i : axis == 1 ? j : k;
                        float lo = c > 0 ? src[idx - stride] : src[idx], hi = c < g - 1 ? src[idx + stride] : src[idx];
                        dst[idx] = 0.25f * lo + 0.5f * src[idx] + 0.25f * hi;
                    }
            });
            (a, b) = (b, a);
        }
        return a;
    }

    /// <summary>The colour grids premultiplied by coverage (R, G, B in 0..255).</summary>
    public static (float[] R, float[] G, float[] B) Premultiplied(uint[] colours, float[] cover)
    {
        int n = cover.Length;
        var r = new float[n]; var gr = new float[n]; var b = new float[n];
        for (int i = 0; i < n; i++)
        {
            float w = cover[i];
            if (w == 0f) continue;
            uint c = colours[i];
            r[i] = w * ((c >> 16) & 0xFF); gr[i] = w * ((c >> 8) & 0xFF); b[i] = w * (c & 0xFF);
        }
        return (r, gr, b);
    }

    /// <summary>Trilinear between cell centres, clamped at the faces (the box is not periodic).</summary>
    public static float Sample(float[] v, int g, float px, float py, float pz)
    {
        float ux = Math.Clamp((px + 0.5f) * g - 0.5f, 0f, g - 1), uy = Math.Clamp((py + 0.5f) * g - 0.5f, 0f, g - 1),
              uz = Math.Clamp((pz + 0.5f) * g - 0.5f, 0f, g - 1);
        int x0 = Math.Min((int)ux, g - 1), y0 = Math.Min((int)uy, g - 1), z0 = Math.Min((int)uz, g - 1);
        float fx = ux - x0, fy = uy - y0, fz = uz - z0;
        int x1 = Math.Min(x0 + 1, g - 1), y1 = Math.Min(y0 + 1, g - 1), z1 = Math.Min(z0 + 1, g - 1);
        float c000 = v[(z0 * g + y0) * g + x0], c100 = v[(z0 * g + y0) * g + x1];
        float c010 = v[(z0 * g + y1) * g + x0], c110 = v[(z0 * g + y1) * g + x1];
        float c001 = v[(z1 * g + y0) * g + x0], c101 = v[(z1 * g + y0) * g + x1];
        float c011 = v[(z1 * g + y1) * g + x0], c111 = v[(z1 * g + y1) * g + x1];
        float c00 = c000 + (c100 - c000) * fx, c10 = c010 + (c110 - c010) * fx;
        float c01 = c001 + (c101 - c001) * fx, c11 = c011 + (c111 - c011) * fx;
        float c0 = c00 + (c10 - c00) * fy, c1 = c01 + (c11 - c01) * fy;
        return c0 + (c1 - c0) * fz;
    }

    /// <summary>Ambient share of the gradient shading (the rest is |n . d|, light at the eye).</summary>
    public const float Ambient = 0.3f;

    /// <summary>One pixel: colour and depth (ray distance where the transmittance first falls below 1/2;
    /// +inf = a miss).</summary>
    public static (uint Colour, float Depth) Pixel(in CosmicWebVolumeParams p, float[] cover, float[] smooth, float[] r, float[] gr, float[] b,
                                                   int px, int py)
    {
        float vx = (px + 0.5f - p.Width * 0.5f) / p.Focal, vy = -(py + 0.5f - p.Height * 0.5f) / p.Focal;
        float dx = p.RightX * vx + p.UpX * vy + p.FwdX;
        float dy = p.RightY * vx + p.UpY * vy + p.FwdY;
        float dz = p.RightZ * vx + p.UpZ * vy + p.FwdZ;
        float inv = 1f / MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        dx *= inv; dy *= inv; dz *= inv;
        float bgR = (p.Background >> 16) & 0xFF, bgG = (p.Background >> 8) & 0xFF, bgB = p.Background & 0xFF;
        float t0 = 0f, t1 = 1e30f;
        if (!VolumeRaymarch.Slab(p.EyeX, dx, ref t0, ref t1) || !VolumeRaymarch.Slab(p.EyeY, dy, ref t0, ref t1)
            || !VolumeRaymarch.Slab(p.EyeZ, dz, ref t0, ref t1))
            return (p.Background, float.PositiveInfinity);
        int g = p.Grid;
        float h = 1f / g;
        float cr = 0, cg = 0, cb = 0, T = 1f, depth = float.PositiveInfinity;
        for (int k = 0; k < p.Steps; k++)
        {
            float t = t0 + (k + 0.5f) * p.Ds;
            if (t >= t1) break;
            float sx = p.EyeX + t * dx, sy = p.EyeY + t * dy, sz = p.EyeZ + t * dz;
            float v = Sample(cover, g, sx, sy, sz);
            if (v <= 1e-4f) continue;
            float a = 1f - MathF.Exp(-p.Opacity * v * p.Ds);
            // Gradient shading (Levoy 1988): the coverage gradient as the normal, light at the eye.
            float nx = Sample(smooth, g, sx + h, sy, sz) - Sample(smooth, g, sx - h, sy, sz);
            float ny = Sample(smooth, g, sx, sy + h, sz) - Sample(smooth, g, sx, sy - h, sz);
            float nz = Sample(smooth, g, sx, sy, sz + h) - Sample(smooth, g, sx, sy, sz - h);
            float nn = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            float shade = nn > 1e-4f ? Ambient + (1f - Ambient) * MathF.Abs(nx * dx + ny * dy + nz * dz) / nn : 1f;
            float e = T * a * shade * p.Brightness / v;
            cr += e * Sample(r, g, sx, sy, sz);
            cg += e * Sample(gr, g, sx, sy, sz);
            cb += e * Sample(b, g, sx, sy, sz);
            T *= 1f - a;
            if (depth == float.PositiveInfinity && T < VolumeRaymarch.DepthTransmittance) depth = t;
            if (T < VolumeRaymarch.StopTransmittance) break;
        }
        cr += T * bgR; cg += T * bgG; cb += T * bgB;
        uint pr = (uint)Math.Clamp((int)(cr + 0.5f), 0, 255), pg = (uint)Math.Clamp((int)(cg + 0.5f), 0, 255), pb = (uint)Math.Clamp((int)(cb + 0.5f), 0, 255);
        return (0xFF000000u | pr << 16 | pg << 8 | pb, depth);
    }

    /// <summary>The frame (CPU).</summary>
    public static CosmicWebVolumeFrame Render(in CosmicWebVolumeParams p, float[] cover, float[] r, float[] gr, float[] b,
                                              CancellationToken ct = default)
    {
        var pp = p;
        var smooth = Smoothed(cover, p.Grid);
        var colour = new uint[p.Width * p.Height];
        var depth = new float[p.Width * p.Height];
        Parallel.For(0, p.Height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            for (int x = 0; x < pp.Width; x++)
            {
                var (c, d) = Pixel(pp, cover, smooth, r, gr, b, x, y);
                colour[y * pp.Width + x] = c;
                depth[y * pp.Width + x] = d;
            }
        });
        return new CosmicWebVolumeFrame(colour, depth);
    }
}
