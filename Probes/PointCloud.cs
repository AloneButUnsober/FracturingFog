// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #66 - prototype: point clouds of FF's distance-estimated 3D fractals.
//
// Random lines through a ball around the object, every crossing of the surface {DE = eps} kept: the points
// are uniform by area whatever the shape (Cauchy-Crofton), and the mean number of crossings gives the
// area itself, S = mean * (area of the ball's surface) / 2. The method is Palais, Palais and Karcher's, for
// implicit surfaces with sphere tracing Ling, Madan, Sharp and Jacobson's; FF claims nothing new here.
// Follow-up: #2425 (export).
// Report: Docs/Technical/Point-Cloud-Spike.md. Sources: Docs/Resources-Bibliography.md, "Point clouds".

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace FracturingFog
{
    internal readonly record struct CloudPoint(float X, float Y, float Z, float NX, float NY, float NZ);

    /// <param name="Radius">The ball around the origin that holds the object.</param>
    /// <param name="Eps">The surface is DE = Eps.</param>
    /// <param name="Outside">Fraction of the estimate to advance by outside.</param>
    /// <param name="Inside">Step inside, in Eps: the estimate says nothing there.</param>
    internal sealed record CloudSettings(double Radius, double Eps, double Outside = 0.8, double Inside = 1.0);

    internal sealed class CloudResult
    {
        public CloudPoint[] Points = [];
        public long Lines, Evaluations, InsideEvaluations;
        public double Area, Seconds;
    }

    internal static class PointCloud
    {
        private const int Chunk = 1024;

        /// <summary>The crossings of <paramref name="lines"/> random lines. The same seed gives the same points on any number of threads.</summary>
        public static CloudResult Sample(Func<double, double, double, double> de, CloudSettings s, long lines, int seed)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int chunks = (int)((lines + Chunk - 1) / Chunk);
            var parts = new List<CloudPoint>[chunks];
            var evals = new long[chunks]; var inside = new long[chunks];
            Parallel.For(0, chunks, c =>
            {
                var rng = new Random(HashCode(seed, c));
                var part = new List<CloudPoint>(Chunk);
                for (int i = 0; i < Chunk; i++) Line(de, s, rng, part, ref evals[c], ref inside[c]);
                parts[c] = part;
            });
            var r = new CloudResult { Points = [.. parts.SelectMany(p => p)], Lines = (long)chunks * Chunk, Evaluations = evals.Sum(), InsideEvaluations = inside.Sum() };
            r.Area = (double)r.Points.Length / r.Lines * 4 * Math.PI * s.Radius * s.Radius / 2;
            r.Seconds = sw.Elapsed.TotalSeconds;
            return r;
        }

        private static int HashCode(int a, int b) => unchecked((int)(((uint)a * 0x9E3779B1u) ^ ((uint)b * 0x85EBCA77u + 0x165667B1u)));

        // A line with a uniform direction and a uniform foot in the disc across it: uniform among the lines that meet the ball.
        private static void Line(Func<double, double, double, double> de, CloudSettings s, Random rng, List<CloudPoint> into, ref long evals, ref long insideEvals)
        {
            double z = 2 * rng.NextDouble() - 1, a = 2 * Math.PI * rng.NextDouble(), q = Math.Sqrt(1 - z * z);
            double dx = q * Math.Cos(a), dy = q * Math.Sin(a), dz = z;
            var (ux, uy, uz, vx, vy, vz) = Frame(dx, dy, dz);
            double rho = s.Radius * Math.Sqrt(rng.NextDouble()), b = 2 * Math.PI * rng.NextDouble();
            double p = rho * Math.Cos(b), w = rho * Math.Sin(b);
            double ox = p * ux + w * vx, oy = p * uy + w * vy, oz = p * uz + w * vz;
            double end = Math.Sqrt(s.Radius * s.Radius - rho * rho), t = -end;

            double F(double at) => de(ox + at * dx, oy + at * dy, oz + at * dz) - s.Eps;
            double f = F(t); evals++;
            while (t < end)
            {
                bool outer = f > 0;
                double next = Math.Min(end, t + (outer ? Math.Max(s.Outside * f, 0.1 * s.Eps) : s.Inside * s.Eps));
                double g = F(next); evals++; if (!outer) insideEvals++;
                if (g > 0 != outer)
                {
                    double lo = t, hi = next;
                    for (int i = 0; i < 18; i++) { double mid = 0.5 * (lo + hi); evals++; if (F(mid) > 0 == outer) lo = mid; else hi = mid; }
                    double at = 0.5 * (lo + hi), x = ox + at * dx, y = oy + at * dy, zz = oz + at * dz, h = 0.5 * s.Eps;
                    double nx = de(x + h, y, zz) - de(x - h, y, zz), ny = de(x, y + h, zz) - de(x, y - h, zz), nz = de(x, y, zz + h) - de(x, y, zz - h);
                    evals += 6;
                    double l = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    if (!(l > 0)) { double side = outer ? -1 : 1; nx = side * dx; ny = side * dy; nz = side * dz; l = 1; }
                    into.Add(new CloudPoint((float)x, (float)y, (float)zz, (float)(nx / l), (float)(ny / l), (float)(nz / l)));
                }
                t = next; f = g;
            }
        }

        /// <summary>Two unit vectors across a unit direction.</summary>
        public static (double, double, double, double, double, double) Frame(double x, double y, double z)
        {
            double ax = Math.Abs(x) < 0.6 ? 1 : 0, ay = ax == 0 ? 1 : 0;
            double ux = y * 0 - z * ay, uy = z * ax - x * 0, uz = x * ay - y * ax;
            double l = Math.Sqrt(ux * ux + uy * uy + uz * uz); ux /= l; uy /= l; uz /= l;
            return (ux, uy, uz, y * uz - z * uy, z * ux - x * uz, x * uy - y * ux);
        }

        /// <summary>Poisson-disk thinning by dart throwing in the given order: a point stays when no kept point facing
        /// the same way is nearer than <paramref name="r"/>. (The two sides of a thin wall do not thin each other.)</summary>
        public static CloudPoint[] Thin(CloudPoint[] pts, double r)
        {
            var cells = new Dictionary<long, List<int>>(); var keep = new List<CloudPoint>();
            double inv = 1 / r; float r2 = (float)(r * r);
            foreach (var p in pts)
            {
                int i = (int)Math.Floor(p.X * inv), j = (int)Math.Floor(p.Y * inv), k = (int)Math.Floor(p.Z * inv);
                bool free = true;
                for (int c = 0; c < 27 && free; c++)
                    if (cells.TryGetValue(PointGrid.Key(i + c % 3 - 1, j + c / 3 % 3 - 1, k + c / 9 - 1), out var near))
                        foreach (int n in near)
                        {
                            var o = keep[n]; float x = o.X - p.X, y = o.Y - p.Y, z = o.Z - p.Z;
                            if (x * x + y * y + z * z < r2 && o.NX * p.NX + o.NY * p.NY + o.NZ * p.NZ > 0) { free = false; break; }
                        }
                if (!free) continue;
                long key = PointGrid.Key(i, j, k);
                if (!cells.TryGetValue(key, out var own)) cells[key] = own = [];
                own.Add(keep.Count); keep.Add(p);
            }
            return [.. keep];
        }

        /// <summary>Binary PLY with position, normal and colour, 27 bytes a point.</summary>
        public static void WritePly(string path, CloudPoint[] pts, Func<CloudPoint, uint> rgb)
        {
            using var fs = new BufferedStream(new FileStream(path, FileMode.Create, FileAccess.Write), 1 << 20);
            fs.Write(Encoding.ASCII.GetBytes("ply\nformat binary_little_endian 1.0\ncomment Fracturing Fog point cloud\n" +
                $"element vertex {pts.Length}\nproperty float x\nproperty float y\nproperty float z\nproperty float nx\nproperty float ny\nproperty float nz\n" +
                "property uchar red\nproperty uchar green\nproperty uchar blue\nend_header\n"));
            Span<byte> b = stackalloc byte[27];
            foreach (var p in pts)
            {
                Put(b, p.X, p.Y, p.Z, p.NX, p.NY, p.NZ);
                uint c = rgb(p); b[24] = (byte)(c >> 16); b[25] = (byte)(c >> 8); b[26] = (byte)c;
                fs.Write(b);
            }
        }

        private static void Put(Span<byte> b, params ReadOnlySpan<float> v) { for (int i = 0; i < v.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(b[(4 * i)..], v[i]); }

        /// <summary>The PLY layout of 3D Gaussian splatting (Kerbl et al. 2023), colour without view dependence, 68 bytes a splat: flat
        /// discs of standard deviation <paramref name="sigma"/> in the surface. Nothing is trained.</summary>
        public static void WriteSplats(string path, CloudPoint[] pts, double sigma, double opacity, Func<CloudPoint, uint> rgb)
        {
            using var fs = new BufferedStream(new FileStream(path, FileMode.Create, FileAccess.Write), 1 << 20);
            fs.Write(Encoding.ASCII.GetBytes($"ply\nformat binary_little_endian 1.0\nelement vertex {pts.Length}\n" +
                string.Concat("x y z nx ny nz f_dc_0 f_dc_1 f_dc_2 opacity scale_0 scale_1 scale_2 rot_0 rot_1 rot_2 rot_3".Split(' ').Select(n => $"property float {n}\n")) + "end_header\n"));
            Span<byte> b = stackalloc byte[68];
            float flat = (float)Math.Log(sigma * 0.05), wide = (float)Math.Log(sigma), logit = (float)Math.Log(opacity / (1 - opacity));
            const double sh0 = 0.28209479177387814;   // the constant spherical harmonic, 1 / (2 sqrt(pi))
            foreach (var p in pts)
            {
                uint c = rgb(p);
                float Dc(uint v) => (float)(((v & 255) / 255.0 - 0.5) / sh0);
                // The rotation (w, x, y, z) that turns the z axis into the normal.
                double w = 1 + p.NZ, x = -p.NY, y = p.NX; if (w < 1e-6) { w = 0; x = 1; y = 0; }
                double l = Math.Sqrt(w * w + x * x + y * y);
                Put(b, p.X, p.Y, p.Z, 0, 0, 0, Dc(c >> 16), Dc(c >> 8), Dc(c), logit, wide, wide, flat, (float)(w / l), (float)(x / l), (float)(y / l), 0);
                fs.Write(b);
            }
        }
    }

    /// <summary>Points in cells, for "what is near here".</summary>
    internal sealed class PointGrid
    {
        private readonly CloudPoint[] _p; private readonly Dictionary<long, (int From, int Count)> _cells; private readonly double _size;

        public static long Key(int i, int j, int k) => ((long)(i & 0x1FFFFF) << 42) | ((long)(j & 0x1FFFFF) << 21) | (long)(k & 0x1FFFFF);

        public PointGrid(CloudPoint[] pts, double size)
        {
            _size = size; _p = (CloudPoint[])pts.Clone();
            var keys = new long[pts.Length];
            Parallel.For(0, pts.Length, n => keys[n] = Key(I(pts[n].X), I(pts[n].Y), I(pts[n].Z)));
            Array.Sort(keys, _p);
            _cells = [];
            for (int a = 0; a < keys.Length;) { int b = a; while (b < keys.Length && keys[b] == keys[a]) b++; _cells[keys[a]] = (a, b - a); a = b; }
        }

        private int I(double v) => (int)Math.Floor(v / _size);

        /// <summary>Distance to the nearest point, or to the nearest disc of radius <paramref name="disc"/> across a point's normal.</summary>
        public double Nearest(double x, double y, double z, double disc, int maxRing = 12)
        {
            double best = double.PositiveInfinity; int ci = I(x), cj = I(y), ck = I(z);
            for (int ring = 0; ring <= maxRing; ring++)
            {
                if ((ring - 1) * _size - disc > best) break;
                for (int i = -ring; i <= ring; i++) for (int j = -ring; j <= ring; j++) for (int k = -ring; k <= ring; k++)
                {
                    if (Math.Max(Math.Abs(i), Math.Max(Math.Abs(j), Math.Abs(k))) != ring) continue;
                    if (!_cells.TryGetValue(Key(ci + i, cj + j, ck + k), out var c)) continue;
                    for (int n = c.From; n < c.From + c.Count; n++)
                    {
                        ref var p = ref _p[n];
                        double dx = x - p.X, dy = y - p.Y, dz = z - p.Z, d2 = dx * dx + dy * dy + dz * dz, d;
                        if (disc <= 0) d = Math.Sqrt(d2);
                        else { double h = dx * p.NX + dy * p.NY + dz * p.NZ, side = Math.Max(0, Math.Sqrt(Math.Max(0, d2 - h * h)) - disc); d = Math.Sqrt(h * h + side * side); }
                        if (d < best) best = d;
                    }
                }
            }
            return best;
        }
    }
}
