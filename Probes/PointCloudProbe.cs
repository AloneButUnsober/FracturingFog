// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #66: --pointcloudprobe [area|dimension|menger|step|mesh|view|splat|picture]... [out=folder]

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FracturingFog.Export;
using FracturingFog.Models;

namespace FracturingFog
{
    internal static class PointCloudProbe
    {
        private static int _bad;
        private static void Line(string s) => Console.WriteLine(s);
        private static string N(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
        private static void Expect(bool ok, string what) { Line($"  {(ok ? "ok  " : "FAIL")} {what}"); if (!ok) _bad++; }

        private sealed record Scene(string Name, Func<double, double, double, double> De, double Radius, double Range, double Dimension);

        private static Scene Fractal(string name, FractalType type, double radius, double dimension = 0, Action<FractalParameters>? set = null)
        {
            var p = new FractalParameters(); set?.Invoke(p);
            var de = RaymarchMeshSampler.For(type, p)!;
            return new Scene(name, de.Evaluate, radius, RaymarchMeshSampler.SuggestedRange(type, p), dimension);
        }

        private static readonly Scene Sphere = new("sphere", (x, y, z) => Math.Sqrt(x * x + y * y + z * z) - 1, 1.3, 1.3, 2);
        private static readonly Scene Torus = new("torus", (x, y, z) => { double q = Math.Sqrt(x * x + y * y) - 1; return Math.Sqrt(q * q + z * z) - 0.4; }, 1.6, 1.6, 2);
        private static readonly Scene Sponge = new("Menger sponge", SpongeDe, 1.76, 1.76, Math.Log(20) / Math.Log(3));
        private static readonly Scene FfMenger = Fractal("FF's Menger fold", FractalType.Kifs, 1.76, Math.Log(12) / Math.Log(3), p => { p.KifsFold = KifsFoldKind.Menger; p.KifsIterations = 14; });
        private static readonly Scene Tetra = Fractal("Sierpinski tetrahedron", FractalType.Kifs, 1.76, 2, p => { p.KifsFold = KifsFoldKind.Sierpinski; p.KifsIterations = 20; });
        private static readonly Scene Octa = Fractal("octahedron flake", FractalType.Kifs, 1.05, Math.Log(6) / Math.Log(2), p => { p.KifsFold = KifsFoldKind.Octahedron; p.KifsIterations = 20; });
        private static readonly Scene Bulb = Fractal("Mandelbulb", FractalType.Mandelbulb, 1.3);
        private static readonly Scene Quat = Fractal("quaternion Julia", FractalType.QuaternionJulia, 1.7);
        private static readonly Scene Klein = Fractal("Kleinian", FractalType.Kleinian, 3.2);

        // The sponge with the last fold the right way round (Knighty): the smallest coordinate folds at its middle.
        private static double SpongeDe(double x, double y, double z)
        {
            double s = 1; const int iter = 14;
            for (int i = 0; i < iter; i++)
            {
                x = Math.Abs(x); y = Math.Abs(y); z = Math.Abs(z);
                if (x < y) (x, y) = (y, x);
                if (x < z) (x, z) = (z, x);
                if (y < z) (y, z) = (z, y);
                x = 3 * x - 2; y = 3 * y - 2; z = 3 * z; if (z > 1) z -= 2;
                s *= 3;
            }
            return (Math.Sqrt(x * x + y * y + z * z) - 2) / s;
        }

        private static void MengerFold()
        {
            Line("Does FF's Menger fold draw the Menger sponge? Points of the sponge from its digit rule (no digit triple with two 1s)");
            var rng = new Random(66); int n = 100_000, ff = 0, own = 0, cornerFf = 0, corner = 0;
            for (int i = 0; i < n; i++)
            {
                double x = 0, y = 0, z = 0, s = 1; bool isCorner = false;
                for (int k = 0; k < 12; k++)
                {
                    int a, b, c; do { a = rng.Next(3); b = rng.Next(3); c = rng.Next(3); } while ((a == 1 ? 1 : 0) + (b == 1 ? 1 : 0) + (c == 1 ? 1 : 0) > 1);
                    if (k == 0) isCorner = a != 1 && b != 1 && c != 1;
                    s /= 3; x += 2 * a * s; y += 2 * b * s; z += 2 * c * s;
                }
                x += s - 1; y += s - 1; z += s - 1;
                bool f = FfMenger.De(x, y, z) < 1e-3, o = SpongeDe(x, y, z) < 1e-3;
                if (f) ff++; if (o) own++; if (isCorner) { corner++; if (f) cornerFf++; }
            }
            Line($"  within 0.001 of the shape: FF's fold {N(100.0 * ff / n, "F1")} % of {n:N0} sponge points ({cornerFf} of {corner:N0} in the 8 corner cubes), the corrected fold {N(100.0 * own / n, "F1")} %");
            Line($"  estimate at (0.98, 0.98, 0.98), inside a corner cube: FF {N(FfMenger.De(0.98, 0.98, 0.98), "F3")}, corrected {N(SpongeDe(0.98, 0.98, 0.98), "F3")}");
            Expect(own == n, "the corrected fold holds every point of the sponge");
        }

        private static void Area()
        {
            Line("Known surfaces: area from the number of crossings, and whether the points are uniform by area");
            foreach (var (s, exact) in new[] { (Sphere, 4 * Math.PI * 1.001 * 1.001), (Torus, 4 * Math.PI * Math.PI * 0.401) })
            {
                var r = PointCloud.Sample(s.De, new(s.Radius, 1e-3, Inside: 20), 1_000_000, 66);
                // Equal-area bands: z on the sphere; on the torus the angle around the tube, whose area goes as 1 + 0.4 cos.
                const int bins = 20; var n = new double[bins];
                foreach (var p in r.Points)
                {
                    double u = s == Sphere ? (p.Z / 1.001 + 1) / 2 : Tube(p);
                    n[Math.Clamp((int)(u * bins), 0, bins - 1)]++;
                }
                double e = (double)r.Points.Length / bins, chi = n.Sum(k => (k - e) * (k - e) / e);
                // The two crossings of a line are not independent, so chi-square may reach twice its usual spread.
                Line($"  {s.Name,-10} {r.Points.Length,9:N0} points of {r.Lines:N0} lines, area {N(r.Area, "F4")} (exact {N(exact, "F4")}, {N(100 * (r.Area / exact - 1), "F2")} %), chi-square {N(chi, "F1")} for {bins - 1}");
                Expect(Math.Abs(r.Area / exact - 1) < 0.003 && chi < 60, "area within 0.3 %, density even");
            }
        }

        private static double Tube(CloudPoint p)
        {
            double a = Math.Atan2(p.Z, Math.Sqrt(p.X * p.X + p.Y * p.Y) - 1); if (a < 0) a += 2 * Math.PI;
            return (a + 0.401 * Math.Sin(a)) / (2 * Math.PI);
        }

        private static void Dimension()
        {
            Line("Fractals of known dimension D: the area of the surface at distance eps goes as eps^(2-D)");
            foreach (var s in new[] { Sponge, FfMenger, Tetra, Octa })
            {
                double ratio = s == Sponge || s == FfMenger ? 3 : 2; int k = s == Sponge || s == FfMenger ? 4 : 6;
                double first = s == Sponge || s == FfMenger ? 0.03 : 0.04; var a = new List<double>(); long pts = 0;
                for (int i = 0; i < k; i++) { var r = PointCloud.Sample(s.De, new(s.Radius, first * Math.Pow(ratio, -i), Inside: 0.25), 60_000, 66 + i); a.Add(r.Area); pts += r.Points.Length; }
                double d = 2 + Math.Log(a[^1] / a[^2]) / Math.Log(ratio);
                Line($"  {s.Name,-24} areas {string.Join(", ", a.Select(v => N(v, "F2")))}: D = {N(d, "F3")} (exact {N(s.Dimension, "F3")})");
                Expect(Math.Abs(d - s.Dimension) < 0.03, "dimension within 0.03");
            }
        }

        private static void Step()
        {
            Line("Step inside the object, in eps: the area found, and the time (eps 0.002, 100,000 lines)");
            foreach (var s in new[] { Bulb, Quat, Sponge, Klein })
            {
                var row = new List<string>(); double best = 0;
                foreach (double h in new[] { 0.25, 0.5, 1.0, 2.0, 5.0 })
                {
                    var r = PointCloud.Sample(s.De, new(s.Radius, 2e-3, Inside: h), 100_000, 66);
                    if (h == 0.25) best = r.Area;
                    row.Add($"{h}: {N(100 * r.Area / best, "F2")} % {N(r.Seconds, "F1")} s");
                }
                Line($"  {s.Name,-20} {N(best, "F2")} = 100 %; {string.Join(", ", row)}");
                var careful = PointCloud.Sample(s.De, new(s.Radius, 2e-3, Outside: 0.3, Inside: 0.5), 100_000, 66).Area;
                var usual = PointCloud.Sample(s.De, new(s.Radius, 2e-3, Inside: 0.5), 100_000, 66).Area;
                Line($"  {"",-20} outside, 0.8 of the estimate against 0.3: {N(100 * usual / careful, "F2")} % of the area");
            }
        }

        // The surface in question for the comparisons, known from other random lines.
        private static CloudPoint[] Truth(Scene s, double eps, int count)
        {
            var r = PointCloud.Sample(s.De, new(s.Radius, eps), 30_000, 9001);
            return [.. r.Points.OrderBy(p => HashCode.Combine(p.X, p.Y)).Take(count)];
        }

        private static (double Median, double P95) Quantiles(IEnumerable<double> d) { var a = d.OrderBy(x => x).ToArray(); return (a[a.Length / 2], a[(int)(a.Length * 0.95)]); }

        private static void Mesh()
        {
            const double eps = 1e-3;
            Line("Distance from points of the true surface (DE = 0.001) to the mesh FF exports and to a cloud of the same file size");
            Line("  (FF's mesh lies half a cell outside, to keep thin parts; 'same': meshed at DE = 0.001 like the cloud)");
            Line($"  {"",-18}{"mesh",-10}{"MB",7}{"s",7}{"median",10}{"95 %",10}   {"cloud",12}{"s",7}{"median",10}{"95 %",10}");
            string dir = Directory.CreateTempSubdirectory("ffcloud").FullName;
            try
            {
                foreach (var s in new[] { Sphere, Quat, Bulb, Sponge })
                {
                    var truth = Truth(s, eps, 4000);
                    foreach (var (n, level) in new[] { (96, false), (256, false), (256, true) })
                    {
                        string file = Path.Combine(dir, "m.ply");
                        var sw = Stopwatch.StartNew();
                        UserBulbMeshExporter.ExportMarchingCubes(file, (x, y, z) => s.De(x, y, z), 0, 0, 0, s.Radius, n, level ? eps : 0.5, level);
                        double tm = sw.Elapsed.TotalSeconds; long bytes = new FileInfo(file).Length;
                        var mesh = new TriangleGrid(file, 2 * s.Radius / n);
                        var dm = new double[truth.Length]; Parallel.For(0, truth.Length, i => dm[i] = mesh.Distance(truth[i]));
                        var a = Quantiles(dm);
                        int want = (int)(bytes / 27);
                        var trial = PointCloud.Sample(s.De, new(s.Radius, eps), 20_000, 5);
                        var c = PointCloud.Sample(s.De, new(s.Radius, eps), (long)((double)want / trial.Points.Length * trial.Lines), 6);
                        double spacing = Math.Sqrt(c.Area / c.Points.Length);
                        var grid = new PointGrid(c.Points, spacing * 2);
                        var dc = new double[truth.Length]; Parallel.For(0, truth.Length, i => dc[i] = grid.Nearest(truth[i].X, truth[i].Y, truth[i].Z, spacing));
                        var b = Quantiles(dc);
                        Line($"  {s.Name,-18}{n + "^3" + (level ? " same" : ""),-10}{N(bytes / 1e6, "F1"),7}{N(tm, "F1"),7}{N(a.Median, "0.0e0"),10}{N(a.P95, "0.0e0"),10}   {c.Points.Length,12:N0}{N(c.Seconds, "F1"),7}{N(b.Median, "0.0e0"),10}{N(b.P95, "0.0e0"),10}");
                    }
                }
            }
            finally { Directory.Delete(dir, true); }
        }

        /// <summary>The triangles of a PLY file in cells.</summary>
        private sealed class TriangleGrid
        {
            private readonly Dictionary<long, List<int>> _cells = []; private readonly double _size;
            private readonly List<(double X, double Y, double Z)> _v; private readonly List<(int A, int B, int C)> _t;
            public TriangleGrid(string file, double size)
            {
                _size = size; var m = PlyMeshReader.ReadBinary(file); _v = m.positions; _t = m.triangles;
                for (int i = 0; i < _t.Count; i++)
                {
                    var (a, b, c) = (_v[_t[i].A], _v[_t[i].B], _v[_t[i].C]);
                    int I(double q) => (int)Math.Floor(q / size);
                    for (int x = I(Math.Min(a.X, Math.Min(b.X, c.X))); x <= I(Math.Max(a.X, Math.Max(b.X, c.X))); x++)
                        for (int y = I(Math.Min(a.Y, Math.Min(b.Y, c.Y))); y <= I(Math.Max(a.Y, Math.Max(b.Y, c.Y))); y++)
                            for (int z = I(Math.Min(a.Z, Math.Min(b.Z, c.Z))); z <= I(Math.Max(a.Z, Math.Max(b.Z, c.Z))); z++)
                            { long k = PointGrid.Key(x, y, z); if (!_cells.TryGetValue(k, out var l)) _cells[k] = l = []; l.Add(i); }
                }
            }
            public double Distance(CloudPoint p)
            {
                double best = double.PositiveInfinity; int i0 = (int)Math.Floor(p.X / _size), j0 = (int)Math.Floor(p.Y / _size), k0 = (int)Math.Floor(p.Z / _size);
                for (int ring = 0; ring < 12 && (ring - 1) * _size <= best; ring++)
                    for (int i = -ring; i <= ring; i++) for (int j = -ring; j <= ring; j++) for (int k = -ring; k <= ring; k++)
                        if (Math.Max(Math.Abs(i), Math.Max(Math.Abs(j), Math.Abs(k))) == ring && _cells.TryGetValue(PointGrid.Key(i0 + i, j0 + j, k0 + k), out var l))
                            foreach (int t in l) best = Math.Min(best, ToTriangle((p.X, p.Y, p.Z), _v[_t[t].A], _v[_t[t].B], _v[_t[t].C]));
                return best;
            }
            // Distance to the plane when the foot is inside, else to the nearest edge.
            private static double ToTriangle((double X, double Y, double Z) p, (double X, double Y, double Z) a, (double X, double Y, double Z) b, (double X, double Y, double Z) c)
            {
                static (double X, double Y, double Z) Sub((double X, double Y, double Z) u, (double X, double Y, double Z) v) => (u.X - v.X, u.Y - v.Y, u.Z - v.Z);
                static double Dot((double X, double Y, double Z) u, (double X, double Y, double Z) v) => u.X * v.X + u.Y * v.Y + u.Z * v.Z;
                static (double X, double Y, double Z) Cross((double X, double Y, double Z) u, (double X, double Y, double Z) v) => (u.Y * v.Z - u.Z * v.Y, u.Z * v.X - u.X * v.Z, u.X * v.Y - u.Y * v.X);
                static double Edge((double X, double Y, double Z) p, (double X, double Y, double Z) a, (double X, double Y, double Z) b)
                {
                    var e = Sub(b, a); var w = Sub(p, a); double l = Dot(e, e), t = l > 0 ? Math.Clamp(Dot(w, e) / l, 0, 1) : 0;
                    var q = (w.X - t * e.X, w.Y - t * e.Y, w.Z - t * e.Z); return Math.Sqrt(Dot(q, q));
                }
                var n = Cross(Sub(b, a), Sub(c, a)); double nn = Dot(n, n);
                if (nn > 0 && Dot(Cross(Sub(b, a), Sub(p, a)), n) >= 0 && Dot(Cross(Sub(c, b), Sub(p, b)), n) >= 0 && Dot(Cross(Sub(a, c), Sub(p, c)), n) >= 0)
                    return Math.Abs(Dot(Sub(p, a), n)) / Math.Sqrt(nn);
                return Math.Min(Edge(p, a, b), Math.Min(Edge(p, b, c), Edge(p, c, a)));
            }
        }

        // ── Pictures from a side the cloud knows nothing about ────────────────

        private sealed class View(int n) { public int N = n; public double[] Depth = Filled(n * n); public float[] Shade = new float[n * n]; }
        private static double[] Filled(int n) { var a = new double[n]; Array.Fill(a, double.PositiveInfinity); return a; }

        // A parallel camera looking along (dx, dy, dz); a pixel is 2 R / n.
        private static readonly (double X, double Y, double Z) Look = Unit(0.48, -0.62, -0.62), Light = Unit(-0.2, 0.75, 0.63);
        private static (double, double, double) Unit(double x, double y, double z) { double l = Math.Sqrt(x * x + y * y + z * z); return (x / l, y / l, z / l); }
        private static double Lambert(double nx, double ny, double nz) => 0.15 + 0.85 * Math.Max(0, nx * Light.X + ny * Light.Y + nz * Light.Z);

        private static View March(Scene s, double eps, int n)
        {
            var v = new View(n); var (ux, uy, uz, vx, vy, vz) = PointCloud.Frame(Look.X, Look.Y, Look.Z); double px = 2 * s.Radius / n;
            Parallel.For(0, n, j =>
            {
                for (int i = 0; i < n; i++)
                {
                    double a = (i + 0.5 - n * 0.5) * px, b = (j + 0.5 - n * 0.5) * px, w = s.Radius * s.Radius - a * a - b * b; if (w <= 0) continue;
                    double ox = a * ux + b * vx, oy = a * uy + b * vy, oz = a * uz + b * vz, end = Math.Sqrt(w), t = -end;
                    while (t < end) { double d = s.De(ox + t * Look.X, oy + t * Look.Y, oz + t * Look.Z) - eps; if (d < eps * 0.01) break; t += Math.Max(0.8 * d, 0.02 * eps); }
                    if (t >= end) continue;
                    double x = ox + t * Look.X, y = oy + t * Look.Y, z = oz + t * Look.Z, h = eps * 0.5;
                    var (nx, ny, nz) = Unit(s.De(x + h, y, z) - s.De(x - h, y, z), s.De(x, y + h, z) - s.De(x, y - h, z), s.De(x, y, z + h) - s.De(x, y, z - h));
                    v.Depth[j * n + i] = t; v.Shade[j * n + i] = (float)Lambert(nx, ny, nz);
                }
            });
            return v;
        }

        // Every point as an opaque disc across its normal, nearest wins; points facing away are left out.
        private static View Discs(CloudPoint[] pts, double radius, double disc, int n)
        {
            var v = new View(n); double px = 2 * radius / n, r2 = disc * disc;
            foreach (var p in pts) Cover(p, px, n, disc, (at, depth, d2) => { if (d2 <= r2 && depth < v.Depth[at]) { v.Depth[at] = depth; v.Shade[at] = (float)Lambert(p.NX, p.NY, p.NZ); } });
            return v;
        }

        // The pixels whose rays pass within `reach` of a point in the plane of its disc, with the depth there; at least the pixel it falls in.
        private static void Cover(CloudPoint p, double px, int n, double reach, Action<int, double, double> hit)
        {
            double facing = p.NX * Look.X + p.NY * Look.Y + p.NZ * Look.Z; if (facing > -0.02) return;
            var (ux, uy, uz, vx, vy, vz) = PointCloud.Frame(Look.X, Look.Y, Look.Z);
            double a = p.X * ux + p.Y * uy + p.Z * uz, b = p.X * vx + p.Y * vy + p.Z * vz, t = p.X * Look.X + p.Y * Look.Y + p.Z * Look.Z;
            double nu = p.NX * ux + p.NY * uy + p.NZ * uz, nv = p.NX * vx + p.NY * vy + p.NZ * vz;
            int ci = (int)Math.Floor(a / px + n * 0.5), cj = (int)Math.Floor(b / px + n * 0.5), k = (int)Math.Ceiling(reach / px);
            for (int j = Math.Max(0, cj - k); j <= Math.Min(n - 1, cj + k); j++) for (int i = Math.Max(0, ci - k); i <= Math.Min(n - 1, ci + k); i++)
            {
                double da = (i + 0.5 - n * 0.5) * px - a, db = (j + 0.5 - n * 0.5) * px - b, dt = -(da * nu + db * nv) / facing;
                if (i == ci && j == cj) hit(j * n + i, t + Math.Clamp(dt, -px, px), 0);
                else hit(j * n + i, t + dt, da * da + db * db + dt * dt);
            }
        }

        private static (double Holes, double Spill, double Psnr) Against(View truth, View v, double px)
        {
            int hit = 0, holes = 0, spill = 0; double se = 0; double tol = 4 * px;
            for (int i = 0; i < truth.Depth.Length; i++)
            {
                bool a = truth.Depth[i] < 1e9, b = v.Depth[i] < 1e9; if (a) hit++;
                if (a && (!b || v.Depth[i] > truth.Depth[i] + tol)) holes++;
                else if (b && (!a || v.Depth[i] < truth.Depth[i] - tol)) spill++;
                double d = v.Shade[i] - truth.Shade[i]; se += d * d;
            }
            return (100.0 * holes / hit, 100.0 * spill / hit, -10 * Math.Log10(se / truth.Depth.Length));
        }

        // Radius of the discs, in spacings.
        private static readonly double[] DiscSizes = [0.6, 0.8, 1.0, 1.3];

        private static void Views()
        {
            const int n = 800;
            Line($"A picture {n} pixels wide from the points, against the ray-marched one: pixels showing something behind the surface (holes) and in front of it (spill)");
            foreach (var s in new[] { Bulb, Sponge })
            {
                double px = 2 * s.Radius / n, eps = px / 2; var truth = March(s, eps, n);
                var all = PointCloud.Sample(s.De, new(s.Radius, eps), s == Bulb ? 780_000 : 200_000, 66);
                Line($"  {s.Name}: {all.Points.Length:N0} points in {N(all.Seconds, "F1")} s ({N(all.Points.Length / all.Seconds / 1e6, "F2")} million a second, {all.Evaluations / all.Points.Length} evaluations each, {100 * all.InsideEvaluations / all.Evaluations} % of them inside), area {N(all.Area, "F1")}");
                foreach (int count in new[] { 100_000, 300_000, 1_000_000 })
                {
                    if (count * 3 > all.Points.Length) break;
                    double spacing = Math.Sqrt(all.Area / count);
                    var random = all.Points.AsSpan(0, count).ToArray();
                    var sw = Stopwatch.StartNew(); var thin = PointCloud.Thin(all.Points, 0.76 * spacing); double tt = sw.Elapsed.TotalSeconds;
                    foreach (var (name, pts) in new[] { ("random", random), ("thinned", thin) })
                    {
                        double sp = Math.Sqrt(all.Area / pts.Length);
                        var cells = DiscSizes.Select(k => { var q = Against(truth, Discs(pts, s.Radius, k * sp, n), px); return $"{k:F1}: {N(q.Holes, "F1")} / {N(q.Spill, "F1")} %, {N(q.Psnr, "F1")} dB"; });
                        Line($"    {name,-8}{pts.Length,10:N0} points, spacing {N(sp / px, "F1")} px; disc {string.Join("; ", cells)}" + (name == "thinned" ? $" ({N(tt, "F1")} s)" : ""));
                    }
                }
            }
        }

        // Reads a splat file back and blends it back to front, as a splat viewer does (no culling of splats that face away).
        private static float[] Blend(string file, double radius, int n)
        {
            byte[] raw = File.ReadAllBytes(file); int head = raw.AsSpan().IndexOf("end_header\n"u8) + 11, m = (raw.Length - head) / 68;
            var (ux, uy, uz, vx, vy, vz) = PointCloud.Frame(Look.X, Look.Y, Look.Z); double px = 2 * radius / n;
            float F(int i, int k) => BitConverter.ToSingle(raw, head + 68 * i + 4 * k);
            var order = Enumerable.Range(0, m).ToArray(); var depth = new double[m];
            for (int i = 0; i < m; i++) depth[i] = -(F(i, 0) * Look.X + F(i, 1) * Look.Y + F(i, 2) * Look.Z);
            Array.Sort(depth, order);
            var img = new float[n * n];
            foreach (int i in order)
            {
                double w = F(i, 13), x = F(i, 14), y = F(i, 15), z = F(i, 16), alpha = 1 / (1 + Math.Exp(-F(i, 9)));
                double[] sd = [Math.Exp(F(i, 10)), Math.Exp(F(i, 11)), Math.Exp(F(i, 12))];
                double[,] rot = { { 1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y) }, { 2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x) }, { 2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y) } };
                double aa = 0, ab = 0, bb = 0;   // the covariance seen along the camera's axis
                for (int k = 0; k < 3; k++)
                {
                    double a = sd[k] * (rot[0, k] * ux + rot[1, k] * uy + rot[2, k] * uz), b = sd[k] * (rot[0, k] * vx + rot[1, k] * vy + rot[2, k] * vz);
                    aa += a * a; ab += a * b; bb += b * b;
                }
                aa += 0.09 * px * px; bb += 0.09 * px * px;   // a pixel's own width
                double det = aa * bb - ab * ab, ca = F(i, 0) * ux + F(i, 1) * uy + F(i, 2) * uz, cb = F(i, 0) * vx + F(i, 1) * vy + F(i, 2) * vz;
                double grey = 0.5 + 0.28209479177387814 * F(i, 6);
                int ra = (int)Math.Ceiling(3 * Math.Sqrt(aa) / px), rb = (int)Math.Ceiling(3 * Math.Sqrt(bb) / px), ci = (int)Math.Floor(ca / px + n * 0.5), cj = (int)Math.Floor(cb / px + n * 0.5);
                for (int j = Math.Max(0, cj - rb); j <= Math.Min(n - 1, cj + rb); j++) for (int q = Math.Max(0, ci - ra); q <= Math.Min(n - 1, ci + ra); q++)
                {
                    double da = (q + 0.5 - n * 0.5) * px - ca, db = (j + 0.5 - n * 0.5) * px - cb, e = (bb * da * da - 2 * ab * da * db + aa * db * db) / det;
                    if (e < 9) { double k = alpha * Math.Exp(-0.5 * e); ref float o = ref img[j * n + q]; o = (float)(o * (1 - k) + grey * k); }
                }
            }
            return img;
        }

        private static double Psnr(float[] a, float[] b) { double se = 0; for (int i = 0; i < a.Length; i++) se += (a[i] - b[i]) * (double)(a[i] - b[i]); return -10 * Math.Log10(se / a.Length); }

        // Four rays a pixel, for a reference without jagged edges.
        private static float[] Smooth(Scene s, double eps, int n)
        {
            var big = March(s, eps, 2 * n).Shade; var a = new float[n * n];
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) a[j * n + i] = (big[2 * j * 2 * n + 2 * i] + big[2 * j * 2 * n + 2 * i + 1] + big[(2 * j + 1) * 2 * n + 2 * i] + big[(2 * j + 1) * 2 * n + 2 * i + 1]) / 4;
            return a;
        }

        private static uint Grey(double v) { uint g = (uint)Math.Clamp(v * 255 + 0.5, 0, 255); return 0xFF000000u | (g << 16) | (g << 8) | g; }

        private static void Splats()
        {
            const int n = 600; string dir = Directory.CreateTempSubdirectory("ffsplat").FullName;
            Line($"Gaussian splats straight from the surface, nothing trained: pictures {n} pixels wide against the ray-marched one (PSNR; opaque discs of 0.8 spacings in brackets)");
            try
            {
                foreach (var s in new[] { Sphere, Bulb, Sponge })
                {
                    double eps = s.Radius / n; var truth = Smooth(s, eps, n);
                    var all = PointCloud.Sample(s.De, new(s.Radius, eps), s == Bulb ? 250_000 : s == Sphere ? 800_000 : 100_000, 66);
                    var pts = PointCloud.Thin(all.Points, 0.76 * Math.Sqrt(all.Area / 200_000)); double sp = Math.Sqrt(all.Area / pts.Length);
                    var row = new List<string>(); string file = Path.Combine(dir, "s.ply");
                    foreach (double k in new[] { 0.35, 0.45, 0.6, 0.8 })
                    {
                        PointCloud.WriteSplats(file, pts, k * sp, 0.98, p => Grey(Lambert(p.NX, p.NY, p.NZ)));
                        row.Add($"sigma {k}: {N(Psnr(truth, Blend(file, s.Radius, n)), "F1")}");
                    }
                    Line($"  {s.Name,-16}{pts.Length,9:N0} splats of {all.Points.Length:N0} points, {N(new FileInfo(file).Length / 1e6, "F1")} MB; {string.Join(", ", row)} dB (discs {N(Psnr(truth, Discs(pts, s.Radius, 0.8 * sp, n).Shade), "F1")})");
                }
            }
            finally { Directory.Delete(dir, true); }
        }

        private static string _out = "";

        // PNGs: ray-marched, discs, splats, for the eye.
        private static void Pictures()
        {
            const int n = 700; Directory.CreateDirectory(_out);
            foreach (var s in new[] { Bulb, Sponge, FfMenger })
            {
                double eps = s.Radius / n; string name = s.Name.Replace(' ', '-').Replace("'", "").ToLowerInvariant();
                var all = PointCloud.Sample(s.De, new(s.Radius, eps), s == Bulb ? 300_000 : 150_000, 66);
                var pts = PointCloud.Thin(all.Points, 0.76 * Math.Sqrt(all.Area / 400_000)); double sp = Math.Sqrt(all.Area / pts.Length);
                string ply = Path.Combine(_out, name + "-splats.ply"); PointCloud.WriteSplats(ply, pts, 0.6 * sp, 0.98, p => Grey(Lambert(p.NX, p.NY, p.NZ)));
                PointCloud.WritePly(Path.Combine(_out, name + ".ply"), pts, p => Grey(Lambert(p.NX, p.NY, p.NZ)));
                float[][] shown = [Smooth(s, eps, n), Discs(pts, s.Radius, 0.8 * sp, n).Shade, Blend(ply, s.Radius, n)];
                var px = new uint[3 * n * n]; for (int k = 0; k < 3; k++) for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) px[j * 3 * n + k * n + i] = Grey(shown[k][(n - 1 - j) * n + i]);
                Imaging.ParallelPngWriter.Write(Path.Combine(_out, name + ".png"), px, 3 * n, n);
                Line($"  {name}.png: ray-marched | {pts.Length:N0} points as discs | as splats");
            }
        }

        public static int Run(string[] args)
        {
            var parts = new (string Name, Action Go)[] { ("area", Area), ("dimension", Dimension), ("menger", MengerFold), ("step", Step), ("mesh", Mesh), ("view", Views), ("splat", Splats), ("picture", Pictures) };
            var words = args.Skip(1).Where(a => !a.StartsWith("out=")).ToArray(); _out = args.FirstOrDefault(a => a.StartsWith("out="))?[4..] ?? Path.Combine(Path.GetTempPath(), "ff-point-clouds");
            if (words.Any(w => parts.All(p => p.Name != w))) { Line("words: " + string.Join(" ", parts.Select(p => p.Name))); return 2; }
            foreach (var (name, go) in parts)
            {
                if (words.Length > 0 ? !words.Contains(name) : name is "step" or "view" or "picture") continue;
                var sw = Stopwatch.StartNew(); go(); Line($"  ({name}: {N(sw.Elapsed.TotalSeconds, "F1")} s)\n");
            }
            Line(_bad == 0 ? "all checks passed" : $"{_bad} check(s) FAILED");
            return _bad == 0 ? 0 : 1;
        }
    }
}
