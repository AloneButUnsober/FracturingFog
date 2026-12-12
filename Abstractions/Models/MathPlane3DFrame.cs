// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/MathPlane3DFrame.cs
//
// #2088 (Math Studio 3D, "F = frame selection") — the box an object (or a set of
// objects) fills after the map, and the orbit camera's target and distance that fit
// that box in the 45° view. Objects with no fixed position of their own (a space
// curve or parametric surface, whose extent needs its formula, a fractal mesh, a
// geodesic) add nothing; when nothing has a position the caller frames the origin.

using System;
using System.Collections.Generic;

namespace FracturingFog.Models
{
    public static class MathPlane3DFrame
    {
        /// <summary>The smallest radius framed (a single point still gets some room).</summary>
        public const double MinRadius = 0.75;

        /// <summary>The axis-aligned box of <paramref name="objects"/>' positions under
        /// <paramref name="map"/>, or null when none has a position.</summary>
        public static (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ)? Bounds(
            IEnumerable<MathPlaneObject> objects, Mat3 map)
        {
            double x0 = double.PositiveInfinity, y0 = x0, z0 = x0, x1 = double.NegativeInfinity, y1 = x1, z1 = x1;
            bool any = false;
            void Add(double x, double y, double z)
            {
                var (a, b, c) = map.Apply(x, y, z);
                if (!double.IsFinite(a) || !double.IsFinite(b) || !double.IsFinite(c)) return;
                x0 = Math.Min(x0, a); y0 = Math.Min(y0, b); z0 = Math.Min(z0, c);
                x1 = Math.Max(x1, a); y1 = Math.Max(y1, b); z1 = Math.Max(z1, c);
                any = true;
            }
            foreach (var o in objects)
            {
                var k = o.Coords;
                switch (o.Kind)
                {
                    case MathPlaneObjectKind.Point:
                    case MathPlaneObjectKind.Segment:
                    case MathPlaneObjectKind.Polyline:
                        for (int i = 0; i + 2 < k.Count; i += 3) Add(k[i], k[i + 1], k[i + 2]);
                        break;
                    case MathPlaneObjectKind.Vector when k.Count >= 3:
                    {
                        double fx = 0, fy = 0, fz = 0;
                        if (o.HasFrom && k.Count >= 6) (fx, fy, fz) = (k[3], k[4], k[5]);
                        Add(fx, fy, fz);
                        Add(fx + k[0], fy + k[1], fz + k[2]);
                        break;
                    }
                    case MathPlaneObjectKind.Curve when MathPlane3DScene.IsOrbit(o) && k.Count >= 3:
                        Add(k[0], k[1], k[2]);   // the orbit's start point
                        break;
                    case MathPlaneObjectKind.Surface when o.CurveKind == MathPlaneCurveKind.Explicit:
                    {
                        // z = f(x, y) over its domain: frame the domain at z = 0.
                        double ax = -3, bx = 3, ay = -3, by = 3;
                        if (k.Count >= 4) (ax, bx, ay, by) = (k[0], k[1], k[2], k[3]);
                        Add(ax, ay, 0); Add(bx, by, 0);
                        break;
                    }
                    case MathPlaneObjectKind.Surface when o.CurveKind == MathPlaneCurveKind.Implicit:
                    {
                        double ax = -3, bx = 3, ay = -3, by = 3, az = -3, bz = 3;
                        if (k.Count >= 6) (ax, bx, ay, by, az, bz) = (k[0], k[1], k[2], k[3], k[4], k[5]);
                        foreach (double x in new[] { ax, bx })
                            foreach (double y in new[] { ay, by })
                                foreach (double z in new[] { az, bz })
                                    Add(x, y, z);
                        break;
                    }
                }
            }
            return any ? (x0, y0, z0, x1, y1, z1) : null;
        }

        /// <summary>The target (the box's centre) and camera distance that fit the box's
        /// bounding sphere in the vertical field of view, with a 10% margin.</summary>
        public static ((double X, double Y, double Z) Target, double Distance) Fit(
            (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) b)
        {
            var c = ((b.MinX + b.MaxX) / 2, (b.MinY + b.MaxY) / 2, (b.MinZ + b.MaxZ) / 2);
            double dx = b.MaxX - b.MinX, dy = b.MaxY - b.MinY, dz = b.MaxZ - b.MinZ;
            double r = Math.Max(MinRadius, 0.5 * Math.Sqrt(dx * dx + dy * dy + dz * dz));
            double half = MathPlane3DCamera.VerticalFovDegrees * Math.PI / 360.0;
            return (c, 1.1 * r / Math.Sin(half));
        }
    }
}
