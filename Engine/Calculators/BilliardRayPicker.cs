// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// BilliardRayPicker.cs (#1523)
//
// Which rays of a Billiard Rays frame pass through one pixel. In Chaotic Billiard a
// pixel is a launch, so the ray-path inset traces it directly. A Billiard Rays pixel is
// a small square of real space, crossed by anything from no ray to thousands.
//
// Nothing is recorded while the frame renders: the sweep is emitted again
// (BilliardRaysCalculator.BuildSweep / Emitted), every ray is traced again and its legs
// are clipped against the pixel's square in the renderer's own pixel coordinates. A ray
// is therefore found exactly where the frame gave it length. That costs one trace of the
// sweep per look-up, in parallel, and no memory on renders that nobody inspects.
//
// Live only, like the rest of the inset.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.ViewState;

namespace FracturingFog;

public static class BilliardRayPicker
{
    /// <summary>Most paths a look-up returns to be drawn: an even sample over the sweep.</summary>
    public const int MaxDrawn = 24;

    /// <summary>The frame pixel under the centre of client pixel (<paramref name="x"/>, <paramref name="y"/>) of a
    /// <paramref name="clientW"/> x <paramref name="clientH"/> client that shows a
    /// <paramref name="w"/> x <paramref name="h"/> frame turned clockwise by <paramref name="turnDegrees"/>.</summary>
    public static (int X, int Y) FramePixel(double x, double y, double clientW, double clientH, int w, int h, double turnDegrees = 0)
    {
        double ox = (x + 0.5) * w / Math.Max(1.0, clientW) - 0.5 - w * 0.5, oy = (y + 0.5) * h / Math.Max(1.0, clientH) - 0.5 - h * 0.5;
        var (tx, ty) = ViewTurn.ToPlane(ox, oy, turnDegrees);
        return ((int)Math.Floor(tx + w * 0.5 + 0.5), (int)Math.Floor(ty + h * 0.5 + 0.5));
    }

    /// <summary>Positions in <paramref name="launches"/> of the rays the frame draws (at least
    /// <paramref name="minBounces"/> bounces) whose path passes through pixel (<paramref name="px"/>,
    /// <paramref name="py"/>), in order, with the gate each leaves through (-1 trapped).</summary>
    public static List<(int Index, int Gate)> Through(BilliardScene scene, IReadOnlyList<BilliardRayLaunch> launches, int minBounces,
        int px, int py, int w, int h, double centerX, double centerY, double zoom, CancellationToken ct = default)
    {
        double pitch = ViewCamera.PixelPitch(w, h, zoom);
        var all = new List<(int Index, int Gate)>();
        Parallel.For(0, launches.Count, new ParallelOptions { CancellationToken = ct },
            () => (Path: new List<BilliardPoint>(64), Hits: new List<(int, int)>()),
            (i, _, local) =>
            {
                local.Path.Clear();
                var o = BilliardRaysCalculator.Launch(scene, launches[i], local.Path);
                if (!o.Valid || o.Bounces < minBounces || local.Path.Count < 2) return local;
                double ax = BilliardRaysCalculator.ToPixelX(local.Path[0].X, centerX, pitch, w) - px;
                double ay = BilliardRaysCalculator.ToPixelY(local.Path[0].Y, centerY, pitch, h) - py;
                for (int k = 1; k < local.Path.Count; k++)
                {
                    double bx = BilliardRaysCalculator.ToPixelX(local.Path[k].X, centerX, pitch, w) - px;
                    double by = BilliardRaysCalculator.ToPixelY(local.Path[k].Y, centerY, pitch, h) - py;
                    if (MeetsUnitSquare(ax, ay, bx, by)) { local.Hits.Add((i, o.GateId)); break; }
                    ax = bx; ay = by;
                }
                return local;
            },
            local => { lock (all) all.AddRange(local.Hits); });
        all.Sort();
        return all;
    }

    /// <summary>The rays through frame pixel (<paramref name="px"/>, <paramref name="py"/>): how many,
    /// by gate, and up to <paramref name="maxDrawn"/> of their paths, spread evenly over the sweep.</summary>
    public static BilliardPixelRays Find(FractalParameters p, IColorMap? map, int px, int py, int w, int h,
        double centerX, double centerY, double zoom, int maxDrawn = MaxDrawn, CancellationToken ct = default)
    {
        var scene = BilliardScene.Build(p);
        var launches = BilliardRaysCalculator.Emitted(BilliardRaysCalculator.BuildSweep(p, scene), p.BilliardRaysProgress, 1);
        var hits = Through(scene, launches, Math.Max(0, p.BilliardRaysMinBounces), px, py, w, h, centerX, centerY, zoom, ct);
        var gates = new int[scene.GateCount + 1];   // [0] trapped
        foreach (var (_, g) in hits) gates[Math.Clamp(g + 1, 0, scene.GateCount)]++;
        int shown = Math.Min(hits.Count, Math.Max(0, maxDrawn));
        var paths = new BilliardRayPath[shown];
        for (int i = 0; i < shown; i++)
        {
            int at = shown == 1 ? 0 : (int)((long)i * (hits.Count - 1) / (shown - 1));
            paths[i] = Trace(scene, p, map, launches[hits[at].Index]);
        }
        var (x, y) = BilliardRaysCalculator.WorldAt(px, py, w, h, centerX, centerY, zoom);
        return new BilliardPixelRays(x, y, hits.Count, paths, GateText(scene, gates));
    }

    /// <summary>The same launches traced again with the current mirrors and theme (a pinned set after a
    /// change). <see cref="BilliardPixelRays.Count"/> stays what it was when the set was found.</summary>
    public static BilliardPixelRays Retrace(FractalParameters p, IColorMap? map, BilliardPixelRays set)
    {
        var scene = BilliardScene.Build(p);
        var gates = new int[scene.GateCount + 1];
        var paths = new BilliardRayPath[set.Paths.Count];
        for (int i = 0; i < paths.Length; i++)
        {
            var l = set.Paths[i].Launch!.Value;
            paths[i] = Trace(scene, p, map, new BilliardRayLaunch((BilliardRayLaunch.LaunchKind)l.Kind, l.A, l.B, l.C, l.D));
            if (paths[i].Valid) gates[Math.Clamp(paths[i].GateId + 1, 0, scene.GateCount)]++;
        }
        // A sample's gates say nothing exact about the whole set, so they are labelled as the sample's.
        string text = GateText(scene, gates);
        return set with { Paths = paths, Gates = paths.Length < set.Count ? text + " of the drawn" : text };
    }

    private static BilliardRayPath Trace(BilliardScene scene, FractalParameters p, IColorMap? map, BilliardRayLaunch l)
    {
        var points = new List<BilliardPoint>(16);
        var o = BilliardRaysCalculator.Launch(scene, l, points);
        return new BilliardRayPath(l.A, l.B, o.Valid && points.Count > 0, o.GateId, o.Bounces, points,
            BilliardRayInspector.PathColor(scene, map, o.GateId), Summary(scene, l, o),
            new BilliardLaunchKey((int)l.Kind, l.A, l.B, l.C, l.D));
    }

    private static string Summary(BilliardScene scene, BilliardRayLaunch l, in BilliardOutcome o)
    {
        var ci = CultureInfo.InvariantCulture;
        string launch = l.Kind switch
        {
            BilliardRayLaunch.LaunchKind.FarField => string.Format(ci, "b {0:0.0000}, {1:0.00} deg", l.A, l.B * (180.0 / Math.PI)),
            BilliardRayLaunch.LaunchKind.PhaseSpace => string.Format(ci, "s {0:0.0000}, sin a {1:0.0000}", l.A, l.B),
            _ => string.Format(ci, "({0:0.00}, {1:0.00}) {2:0.00} deg", l.A, l.B, Math.Atan2(l.D, l.C) * (180.0 / Math.PI)),
        };
        if (!o.Valid) return launch + " - no launch (inside a disk)";
        return string.Format(ci, "{0} - {1}, {2} bounce{3}", launch, BilliardRayInspector.GateName(scene, o.GateId), o.Bounces, o.Bounces == 1 ? "" : "s");
    }

    // "gap 0-1: 20, gap 1-2: 17, trapped: 3", most rays first, the rest as "other: n".
    private static string GateText(BilliardScene scene, int[] gates)
    {
        var order = new List<int>();
        for (int g = 0; g < gates.Length; g++) if (gates[g] > 0) order.Add(g);
        order.Sort((a, b) => gates[a] != gates[b] ? gates[b].CompareTo(gates[a]) : a.CompareTo(b));
        var parts = new List<string>();
        for (int i = 0; i < order.Count && i < 3; i++)
            parts.Add(BilliardRayInspector.GateName(scene, order[i] - 1) + ": " + gates[order[i]].ToString(CultureInfo.InvariantCulture));
        int other = 0;
        for (int i = 3; i < order.Count; i++) other += gates[order[i]];
        if (other > 0) parts.Add("other: " + other.ToString(CultureInfo.InvariantCulture));
        return string.Join(", ", parts);
    }

    /// <summary>True when segment a-b has some length inside the square [0, 1] x [0, 1].</summary>
    public static bool MeetsUnitSquare(double ax, double ay, double bx, double by)
    {
        double t0 = 0, t1 = 1, dx = bx - ax, dy = by - ay;
        return Clip(-dx, ax, ref t0, ref t1) && Clip(dx, 1 - ax, ref t0, ref t1)
            && Clip(-dy, ay, ref t0, ref t1) && Clip(dy, 1 - ay, ref t0, ref t1) && t1 > t0;

        static bool Clip(double p, double q, ref double t0, ref double t1)
        {
            if (p == 0) return q >= 0;
            double r = q / p;
            if (p < 0) { if (r > t1) return false; if (r > t0) t0 = r; }
            else { if (r < t0) return false; if (r < t1) t1 = r; }
            return true;
        }
    }
}
