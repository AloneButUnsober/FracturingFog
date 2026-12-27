// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2191: the pictures of the end-of-the-world-brane spike, and the text that draws the same reflections in the shipped app.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.EowBranes;
using FracturingFog.Models;
using FracturingFog.Security;

namespace FracturingFog;

internal static partial class EowBranesProbe
{
    // Okabe & Ito 2008: colours that stay apart without telling red from green.
    private static readonly (double R, double G, double B)[] Hues = [(0.90, 0.62, 0.00), (0.34, 0.71, 0.91), (0.94, 0.89, 0.26), (0.80, 0.47, 0.65), (0.00, 0.45, 0.70), (0.75, 0.75, 0.75)];
    private static readonly (double R, double G, double B)[] Scale =
        [(0.00, 0.06, 0.20), (0.10, 0.25, 0.50), (0.36, 0.38, 0.45), (0.58, 0.55, 0.44), (0.85, 0.74, 0.32), (1.00, 0.95, 0.60)];

    private static uint Pack(double r, double g, double b)
    {
        static uint U(double x) => (uint)Math.Clamp((int)(x * 255 + 0.5), 0, 255);
        return 0xFF000000u | U(r) << 16 | U(g) << 8 | U(b);
    }

    private static uint Shade(double v)
    {
        v = Math.Clamp(v, 0, 1) * (Scale.Length - 1);
        int i = Math.Min((int)v, Scale.Length - 2); double f = v - i;
        var (a, b) = (Scale[i], Scale[i + 1]);
        return Pack(a.R + f * (b.R - a.R), a.G + f * (b.G - a.G), a.B + f * (b.B - a.B));
    }

    private static uint Hue(int k, double light) { var (r, g, b) = Hues[k % Hues.Length]; return Pack(r * light, g * light, b * light); }

    /// <summary>A square picture; value(x, y) for the plane [-half, half]^2, averaged over 2 x 2 points per pixel.</summary>
    private static uint[] Panel(int w, double half, Func<double, double, uint> colour)
    {
        var px = new uint[w * w];
        Parallel.For(0, w, j =>
        {
            for (int i = 0; i < w; i++)
            {
                uint r = 0, g = 0, b = 0;
                for (int s = 0; s < 4; s++)
                {
                    uint c = colour(half * (2 * (i + 0.25 + 0.5 * (s & 1)) / w - 1), half * (1 - 2 * (j + 0.25 + 0.5 * (s >> 1)) / w));
                    r += c >> 16 & 255; g += c >> 8 & 255; b += c & 255;
                }
                px[j * w + i] = 0xFF000000u | (r + 2) / 4 << 16 | (g + 2) / 4 << 8 | (b + 2) / 4;
            }
        });
        return px;
    }

    private static string OutputFile(string name) => Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ff-eowbranes")).FullName, name);

    private static void SaveRow(string name, int w, params uint[][] panels)
    {
        const int gap = 8;
        int width = panels.Length * (w + gap) - gap;
        var px = Enumerable.Repeat(0xFFFFFFFFu, width * w).ToArray();
        for (int p = 0; p < panels.Length; p++) for (int j = 0; j < w; j++) Array.Copy(panels[p], j * w, px, j * width + p * (w + gap), w);
        string f = OutputFile(name + ".png");
        Imaging.ParallelPngWriter.Write(f, px, width, w);
        Console.WriteLine("  " + f);
    }

    /// <summary>Four caps of a tetrahedron with the fourth hole as the outside of a circle.</summary>
    private static ReflectionGroup TetraInside(double angle) => ReflectionGroup.Caps(angle, [.. Tetrahedron.Select(a => (a.Item1, a.Item2, -a.Item3))]);

    private static uint[] Nested(int w, double half, ReflectionGroup g, int max) => Panel(w, half, (x, y) =>
    {
        var (n, first, _, _, _) = g.Descend(new(x, y), max);
        return n == 0 ? Pack(0.04, 0.05, 0.10) : n >= max ? 0xFFFFFFFFu : Hue(first, (n & 1) == 1 ? 0.35 + 0.65 * (1 - Math.Pow(0.8, n)) : 0.75 * (0.35 + 0.65 * (1 - Math.Pow(0.8, n))));
    });

    private static void View()
    {
        var sw = Stopwatch.StartNew(); const int side = 560;
        SaveRow("nested", side, Nested(side, 2.6, ReflectionGroup.Ring(3, 110 * Math.PI / 180), 60),
            Nested(side, 2.25, TetraInside(50 * Math.PI / 180), 60), Nested(side, 2.0, TetraInside(54.6 * Math.PI / 180), 200));
        Console.WriteLine($"  nested reflections: {sw.ElapsedMilliseconds} ms"); sw.Restart();
        SaveRow("two-point", side, TwoPoint(side, 0.8), TwoPoint(side, 1), TwoPoint(side, 2));
        Console.WriteLine($"  sums over images: {sw.ElapsedMilliseconds} ms"); sw.Restart();
        var g = Tetra(50 * Math.PI / 180);
        SaveRow("domes", side, Domes(side, g, 0, 7), Domes(side, Tetra(54.6 * Math.PI / 180), 0, 12), Domes(side, g, -0.3, 1));
        Console.WriteLine($"  hemispheres: {sw.ElapsedMilliseconds} ms");
    }

    /// <summary>delta with a fourth hole centred at the pixel, as large as fits while its brane stays a fixed distance from the nearest other one.</summary>
    private static void Map()
    {
        const int w = 200; const double half = 6, near = 0.3; var sw = Stopwatch.StartNew();
        var three = new ReflectionGroup(Tetra(50 * Math.PI / 180).Holes[..3]); double alone = new DimensionOperator(three, 12, 2).Dimension(0.7);
        var v = new double[w * w]; long solved = 0;
        Parallel.For(0, w, j =>
        {
            double guess = 0.9;
            for (int i = 0; i < w; i++)
            {
                double x = half * (2 * (i + 0.5) / w - 1), y = half * (1 - 2 * (j + 0.5) / w), room = double.PositiveInfinity;
                foreach (var h in three.Holes)
                {
                    double d2 = (x - h.X) * (x - h.X) + (y - h.Y) * (y - h.Y) - h.R * h.R, c = h.R * Math.Cosh(near);
                    room = Math.Min(room, d2 <= 0 ? double.NaN : Math.Sqrt(c * c + d2) - c);
                }
                if (!(room > 1e-3)) { v[j * w + i] = double.NaN; continue; }
                guess = v[j * w + i] = new DimensionOperator(new ReflectionGroup([.. three.Holes, new Hole(x, y, room)]), 6, 2).Dimension(guess, 1e-5);
                Interlocked.Increment(ref solved);
            }
        });
        long ms = sw.ElapsedMilliseconds;
        double most = v.Where(double.IsFinite).Max(), least = v.Where(double.IsFinite).Min();
        Console.WriteLine($"  delta of {solved} arrangements: {ms} ms; three holes alone {alone:f4}, with the fourth {least:f4} to {most:f4}");
        // Three times the size, bilinear, with lines every 0.05 and a white one at delta = 1.
        const int big = 3 * w; var fine = new double[big * big];
        for (int j = 0; j < big; j++)
            for (int i = 0; i < big; i++)
            {
                double x = (i + 0.5) / 3 - 0.5, y = (j + 0.5) / 3 - 0.5; int a = Math.Clamp((int)Math.Floor(x), 0, w - 2), b = Math.Clamp((int)Math.Floor(y), 0, w - 2); double f = x - a, h = y - b;
                fine[j * big + i] = (1 - h) * ((1 - f) * v[b * w + a] + f * v[b * w + a + 1]) + h * ((1 - f) * v[(b + 1) * w + a] + f * v[(b + 1) * w + a + 1]);
            }
        var px = new uint[big * big];
        for (int j = 0; j < big; j++)
            for (int i = 0; i < big; i++)
            {
                double d = fine[j * big + i];
                if (!double.IsFinite(d)) { px[j * big + i] = Pack(0.25, 0.25, 0.27); continue; }
                bool Cross(double level) => (i + 1 < big && (d - level) * (fine[j * big + i + 1] - level) < 0) || (j + 1 < big && (d - level) * (fine[(j + 1) * big + i] - level) < 0);
                uint c = Shade((d - least) / (most - least));
                for (int k = 14; k < 28; k++) if (Cross(k * 0.05)) c = k == 20 ? 0xFFFFFFFFu : Pack(0, 0, 0);
                px[j * big + i] = c;
            }
        SaveRow("delta-map", big, px);
    }

    /// <summary>The correlator of a light field with one point fixed: every image of the point, weighted (Dong et al. 2018, eq. (4.8), with reflections).</summary>
    private sealed class Correlator
    {
        public readonly ReflectionGroup Group = TetraInside(40 * Math.PI / 180);
        public readonly List<(double X, double Y, double S)> Images = [];
        private readonly double _weight;

        public Correlator(double weight, int depth)
        {
            _weight = weight; Complex at = new(-1, 0.1);
            if (Group.Holes.Any(h => h.Contains(at))) throw new InvalidOperationException("the fixed point must lie outside every hole");
            void Go(Complex z, double s, int last, int k)
            {
                Images.Add((z.Real, z.Imaginary, Math.Pow(s, weight)));
                if (k == depth) return;
                for (int i = 0; i < Group.N; i++) if (i != last) Go(Group.Holes[i].Reflect(z), s * Group.Holes[i].Stretch(z), i, k + 1);
            }
            Go(at, 1, -1, 0);
        }

        public double At(double x, double y)
        {
            double t = 0;
            foreach (var (a, b, s) in Images) { double d = (x - a) * (x - a) + (y - b) * (y - b); t += s / (_weight == 1 ? d : _weight == 2 ? d * d : Math.Pow(d, _weight)); }
            return t;
        }

        /// <summary>Neumann: G(rho z) |rho'(z)|^weight = G(z), so across every circle r G' / G = -weight. The largest deviation.</summary>
        public double Leak()
        {
            double worst = 0; const double e = 1e-5;
            foreach (var h in Group.Holes)
                for (int k = 0; k < 40; k++)
                {
                    double c = Math.Cos(k * Math.PI / 20), s = Math.Sin(k * Math.PI / 20), r = Math.Abs(h.R);
                    double across = At(h.X + (r + e) * c, h.Y + (r + e) * s) - At(h.X + (r - e) * c, h.Y + (r - e) * s);
                    worst = Math.Max(worst, Math.Abs(across / (2 * e) * r / At(h.X + r * c, h.Y + r * s) + _weight));
                }
            return worst;
        }
    }

    private static uint[] TwoPoint(int w, double weight)
    {
        var f = new Correlator(weight, 5);
        return Panel(w, 2.8, (x, y) =>
        {
            foreach (var h in f.Group.Holes) if (h.Contains(new(x, y))) return Pack(0.25, 0.25, 0.27);
            double v = Math.Log(f.At(x, y)) / (weight * 2);
            return Shade(0.55 + 0.35 * v - 0.12 * ((v * 4 - Math.Floor(v * 4)) < 0.12 ? 1 : 0));
        });
    }

    /// <summary>The branes over the plane, cut open by a vertical plane; with tension 0 also their mirror images down to the given depth.</summary>
    private static uint[] Domes(int w, ReflectionGroup g, double tension, int depth)
    {
        double rho = Math.Atanh(tension), up = -Math.Sinh(rho), grow = Math.Cosh(rho);
        var domes = g.Discs(depth, 0.02).Select(d => (d.Disc.X, d.Disc.Y, Z: up * d.Disc.R, R: grow * d.Disc.R, d.First, d.Depth)).ToArray();
        double Dot((double X, double Y, double Z) a, (double X, double Y, double Z) b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        (double X, double Y, double Z) Unit((double X, double Y, double Z) a) { double k = 1 / Math.Sqrt(Dot(a, a)); return (k * a.X, k * a.Y, k * a.Z); }
        (double X, double Y, double Z) eye = (0.6, -11, 8.5), look = Unit((0.4 - eye.X, 0.4 - eye.Y, 0.5 - eye.Z)), right = Unit((look.Y, -look.X, 0)), top = (right.Y * look.Z - right.Z * look.Y, right.Z * look.X - right.X * look.Z, right.X * look.Y - right.Y * look.X);
        var light = Unit((-0.5, -0.8, 1.2));
        return Panel(w, 0.42, (sx, sy) =>
        {
            var d = Unit((look.X + sx * right.X + sy * top.X, look.Y + sx * right.Y + sy * top.Y, look.Z + sx * right.Z + sy * top.Z));
            double best = -eye.Z / d.Z; uint colour;   // the boundary plane
            double gx = eye.X + best * d.X, gy = eye.Y + best * d.Y;
            var (n, first, _, _, _) = g.Descend(new(gx, gy), 40);
            colour = n == 0 ? Pack(0.10, 0.12, 0.18) : tension != 0 ? Hue(first, 0.35) : n >= 40 ? 0xFFFFFFFFu : Hue(first, 0.25 + 0.35 * (1 - Math.Pow(0.8, n)));
            foreach (var s in domes)
            {
                double ox = eye.X - s.X, oy = eye.Y - s.Y, oz = eye.Z - s.Z, b = ox * d.X + oy * d.Y + oz * d.Z, q = b * b - (ox * ox + oy * oy + oz * oz - s.R * s.R);
                if (q < 0) continue;
                q = Math.Sqrt(q);
                for (int side = -1; side <= 1; side += 2)
                {
                    double t = -b + side * q; if (t <= 0 || t >= best) continue;
                    double x = eye.X + t * d.X, y = eye.Y + t * d.Y, z = eye.Z + t * d.Z;
                    if (z < 0 || y < 0) continue;   // below the boundary, or in front of the cut
                    best = t;
                    double nl = Math.Abs(((x - s.X) * light.X + (y - s.Y) * light.Y + (z - s.Z) * light.Z) / s.R), edge = y < 0.02 && Math.Abs(y - s.Y) < 0.9 * s.R ? 1 : 0;
                    double v = edge > 0 ? 1.1 : (side < 0 ? 0.45 : 0.3) + 0.5 * nl;
                    colour = Hue(s.First, v);
                }
            }
            return colour;
        });
    }

    /// <summary>The reflections as a User Equation, and the hemispheres as a custom sphere list of the Kleinian type.</summary>
    private static void Texts()
    {
        foreach (var (name, g, free) in new[]   // free: a point outside every hole
        {
            ("four-holes.txt", TetraInside(50 * Math.PI / 180), Complex.Zero), ("four-holes-close.txt", TetraInside(54.6 * Math.PI / 180), Complex.Zero),
            ("six-holes-close.txt", ReflectionGroup.Caps(44.9 * Math.PI / 180, (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)), new Complex(0.366, 0.366)),
        })
        {
            double delta = new DimensionOperator(g.SeenFrom(free), 10, 3).Dimension(1, 1e-8);
            File.WriteAllText(OutputFile(name), EquationText(g));
            Console.WriteLine($"  {OutputFile(name)}: {g.N} holes, distance of neighbouring branes {g.SmallestGap():f4}, delta {delta:f4}");
        }
        static string F(double v) => v.ToString("0.############", CultureInfo.InvariantCulture);
        File.WriteAllText(OutputFile("spheres.json"), "[" + string.Join(",", Tetra(50 * Math.PI / 180).Holes.Select(h => $"{{\"Cx\":{F(h.X)},\"Cy\":0,\"Cz\":{F(h.Y)},\"R\":{F(h.R)}}}")) + "]\n");
    }

    /// <summary>One reflection per iteration in FF's equation language; the seed is z0 = c, and leaving every hole jumps to 1e9, so the colour is flat.</summary>
    private static string EquationText(ReflectionGroup g)
    {
        static string F(double v) => v.ToString("0.############", CultureInfo.InvariantCulture);
        var s = new StringBuilder();
        foreach (var h in g.Holes)
        {
            string c = Math.Abs(h.X) + Math.Abs(h.Y) < 1e-12 ? "" : Math.Abs(h.Y) < 1e-12 ? F(h.X) : $"{F(h.X)} {(h.Y < 0 ? '-' : '+')} {F(Math.Abs(h.Y))}*i", d = c == "" ? "z" : $"z - ({c})";
            s.Append($"if abs({d}) {(h.R > 0 ? '<' : '>')} {F(Math.Abs(h.R))} then {(c == "" ? "" : c + " + ")}{F(h.R * h.R)}/conj({d}) else\n");
        }
        s.Append("1e9\n");
        return s.ToString();
    }

    /// <summary>The text run by the shipped calculator against the prototype, pixel by pixel. A point near a hole's centre lands far away, so the
    /// escape radius must be large (the default 32 ends such an orbit too early).</summary>
    private static void Shipped()
    {
        Console.WriteLine("The reflections as a User Equation in FF's own calculator");
        foreach (double angle in new[] { 40.0, 50, 54.6 })
        {
            const int w = 400, iter = 200; const double zoom = 0.8;
            var g = TetraInside(angle * Math.PI / 180);
            var calc = new UserEquationCalculator(w, w)
            {
                CenterX = 0.013, CenterY = 0, Zoom = zoom, MaxIterations = iter,
                FractalParameters = new FractalParameters { UserEquationSource = EquationText(g), UserEquationSeed = "c", EscapeRadius = 1e6, UserCodeOrigin = UserCodeOrigin.Interactive },
            };
            var sw = Stopwatch.StartNew(); calc.Calculate(default); long ms = sw.ElapsedMilliseconds;
            double pitch = ViewState.ViewCamera.PixelPitch(w, w, zoom); int same = 0, most = 0;
            for (int j = 0; j < w; j++)
                for (int i = 0; i < w; i++)
                {
                    int steps = g.Descend(new(0.013 + (i - w / 2.0) * pitch, (w / 2.0 - j) * pitch), iter).Steps, app = calc.IterationBuffer[j * w + i];
                    if (app - 1 == steps || steps >= iter && app >= iter) same++;
                    most = Math.Max(most, steps);
                }
            Expect(same == w * w, $"four caps of {angle} degrees: {same} of {w * w} pixels with the same number of reflections (up to {most}); {ms} ms");
        }
    }
}
