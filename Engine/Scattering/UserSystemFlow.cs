// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserSystemFlow.cs (#2166, Physics DSL P7 — the Math Plane `flow` statement)
//
// Streamlines of a User System of two state variables: curves everywhere tangent to its vector
// field (x', y'), drawn in the system's launch plane over the view — the phase portrait of a planar
// system, as drawn in textbooks such as Guckenheimer & Holmes (see Docs/Resources-Bibliography.md).
// The field is the system's own equations (UserSystemScene.Rates, the same compiled right-hand
// sides the basin render integrates), at the time given by the statement's t key.
//
// Placement follows the idea of Jobard & Lefer's evenly spaced streamlines (1997): seeds on a grid
// of spacing dsep = (view's short side) / density, and a line stops where it comes closer than
// about dsep / 2 to a line already drawn. FF's version is simpler than theirs: an occupancy grid of
// dsep / 2 cells stands in for their distance test, and seeds come from the fixed grid rather than
// from points beside the lines already drawn.
//
// Each line is traced backward and forward from its seed with classical RK4 on the normalised field
// (unit speed, so the step is a fixed arc length, dsep / 6). A line ends where it leaves the view
// (plus a margin), where the field is zero or not a number, where it enters a cell of another line,
// where it closes on itself (a cycle: its own cell again after a long way round) or at a length cap.
// The points are ordered along the flow (backward part reversed, then forward), so the drawer puts
// the arrow head pointing the way the system moves.

using System;
using System.Collections.Generic;
using System.Threading;

using FracturingFog.Models;

namespace FracturingFog.Scattering;

/// <summary>#2166 — the streamlines of one <c>flow</c> object over one view.</summary>
public sealed class UserSystemFlowLines
{
    /// <summary>Each line's points in the drawn plane, in the direction of the flow.</summary>
    public List<List<(double X, double Y)>> Lines { get; } = new();
    /// <summary>The system's error when it does not build (no lines then).</summary>
    public string? Error { get; init; }
    /// <summary>The seed spacing the lines were placed with (plane units).</summary>
    public double Spacing { get; init; }
}

/// <summary>#2166 — builds the streamlines of a <c>flow</c> object (see file header).</summary>
public static class UserSystemFlow
{
    /// <summary>Streamlines of <paramref name="o"/> over the view [minX, maxX] × [minY, maxY].</summary>
    public static UserSystemFlowLines Build(MathPlaneObject o, double minX, double minY, double maxX, double maxY,
                                            CancellationToken ct = default)
    {
        var p = new FractalParameters();
        MathPlaneUserSystem.Apply(o, 0, p);
        var scene = UserSystemScene.Build(p);
        if (scene.Model.Error is { } err) return new UserSystemFlowLines { Error = err };
        if (scene.Model.System is not { } sys || sys.State.Count != 2 || sys.IsMap)
            return new UserSystemFlowLines { Error = "a flow draws a system of two state variables (differential equations)" };
        double w = maxX - minX, h = maxY - minY;
        if (!(w > 0 && h > 0) || !double.IsFinite(w) || !double.IsFinite(h)) return new UserSystemFlowLines();

        int ia = sys.LaunchA, ib = sys.LaunchB;
        double t = MathPlaneUserSystem.FlowTime(o);
        if (!double.IsFinite(t)) t = 0;
        int density = MathPlaneUserSystem.FlowDensity(o);
        double dsep = Math.Min(w, h) / density;
        double step = dsep / 6.0;
        double cell = dsep * 0.5;
        int gw = (int)Math.Ceiling(w / cell) + 1, gh = (int)Math.Ceiling(h / cell) + 1;
        var owner = new int[gw * gh];
        var markedAt = new int[gw * gh];
        Array.Fill(owner, -1);
        int maxSteps = (int)Math.Min(20000, 4.0 * (w + h) / step);
        int loopGap = (int)Math.Ceiling(4.0 * cell / step);
        double x0 = minX - dsep, x1 = maxX + dsep, y0 = minY - dsep, y1 = maxY + dsep;

        var result = new UserSystemFlowLines { Spacing = dsep };
        var s = new double[2];
        var ds = new double[2];

        bool Dir(double x, double y, out double dx, out double dy)
        {
            s[ia] = x; s[ib] = y;
            dx = dy = 0;
            if (!scene.Rates(s, t, ds)) return false;
            double fx = ds[ia], fy = ds[ib];
            double n = Math.Sqrt(fx * fx + fy * fy);
            if (!(n > 0) || !double.IsFinite(n)) return false;
            dx = fx / n; dy = fy / n;
            return true;
        }

        int CellOf(double x, double y)
        {
            int cx = (int)Math.Floor((x - minX) / cell), cy = (int)Math.Floor((y - minY) / cell);
            return cx < 0 || cy < 0 || cx >= gw || cy >= gh ? -1 : cy * gw + cx;
        }

        // One direction from the seed; returns the points after the seed, in tracing order.
        List<(double, double)> Trace(double x, double y, double sign, int id, ref int count)
        {
            var pts = new List<(double, double)>();
            for (int k = 0; k < maxSteps; k++)
            {
                if (!Dir(x, y, out double ax, out double ay)) break;
                double hs = sign * step;
                if (!Dir(x + 0.5 * hs * ax, y + 0.5 * hs * ay, out double bx, out double by)) break;
                if (!Dir(x + 0.5 * hs * bx, y + 0.5 * hs * by, out double cx, out double cy)) break;
                if (!Dir(x + hs * cx, y + hs * cy, out double ex, out double ey)) break;
                x += hs * (ax + 2 * bx + 2 * cx + ex) / 6.0;
                y += hs * (ay + 2 * by + 2 * cy + ey) / 6.0;
                if (!double.IsFinite(x) || !double.IsFinite(y)) break;
                if (x < x0 || x > x1 || y < y0 || y > y1) { pts.Add((x, y)); break; }
                int c = CellOf(x, y);
                count++;
                if (c >= 0)
                {
                    if (owner[c] >= 0 && owner[c] != id) break;                 // too close to another line
                    if (owner[c] == id && count - markedAt[c] > loopGap) { pts.Add((x, y)); break; }   // closed on itself
                    if (owner[c] < 0) { owner[c] = id; markedAt[c] = count; }
                }
                pts.Add((x, y));
            }
            return pts;
        }

        int nx = Math.Max(1, (int)Math.Round(w / dsep)), ny = Math.Max(1, (int)Math.Round(h / dsep));
        int id = 0;
        for (int gy = 0; gy < ny; gy++)
            for (int gx = 0; gx < nx; gx++)
            {
                ct.ThrowIfCancellationRequested();
                double sx = minX + (gx + 0.5) * w / nx, sy = minY + (gy + 0.5) * h / ny;
                int c0 = CellOf(sx, sy);
                if (c0 < 0 || owner[c0] >= 0) continue;
                if (!Dir(sx, sy, out _, out _)) continue;
                owner[c0] = id; markedAt[c0] = 0;
                // One step counter across both directions, so the backward part stops where it meets
                // the forward part (a cycle is drawn once); the seed cell is re-stamped first so the
                // backward part can leave it.
                int count = 0;
                var fwd = Trace(sx, sy, +1, id, ref count);
                markedAt[c0] = count;
                var back = Trace(sx, sy, -1, id, ref count);
                if (fwd.Count + back.Count >= 2)
                {
                    var line = new List<(double X, double Y)>(fwd.Count + back.Count + 1);
                    for (int i = back.Count - 1; i >= 0; i--) line.Add(back[i]);
                    line.Add((sx, sy));
                    line.AddRange(fwd);
                    result.Lines.Add(line);
                }
                id++;
            }
        return result;
    }
}
