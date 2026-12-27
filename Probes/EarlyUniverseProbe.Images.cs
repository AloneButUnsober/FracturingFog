// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2190: the pictures and the two plain fields of the early-universe spike.

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using FracturingFog.CosmicWeb;
using FracturingFog.EarlyUniverse;

namespace FracturingFog;

internal static partial class EarlyUniverseProbe
{
    // A dark-blue to yellow scale, readable without telling red from green.
    private static readonly (double R, double G, double B)[] Scale =
        [(0.00, 0.06, 0.20), (0.10, 0.25, 0.50), (0.36, 0.38, 0.45), (0.58, 0.55, 0.44), (0.85, 0.74, 0.32), (1.00, 0.95, 0.60)];

    private static uint Shade(double v)
    {
        v = Math.Clamp(v, 0, 1) * (Scale.Length - 1);
        int i = Math.Min((int)v, Scale.Length - 2); double f = v - i;
        var (a, b) = (Scale[i], Scale[i + 1]);
        static uint U(double x) => (uint)Math.Clamp((int)(x * 255 + 0.5), 0, 255);
        return 0xFF000000u | U(a.R + f * (b.R - a.R)) << 16 | U(a.G + f * (b.G - a.G)) << 8 | U(a.B + f * (b.B - a.B));
    }

    private static uint[] Panel(int w, int h, Func<double, double, double> value)
    {
        var px = new uint[w * h];
        Parallel.For(0, h, j => { for (int i = 0; i < w; i++) px[j * w + i] = Shade(value((i + 0.5) / w, 1 - (j + 0.5) / h)); });
        return px;
    }

    private static void SaveRow(string name, int w, int h, params uint[][] panels)
    {
        const int gap = 8;
        int width = panels.Length * (w + gap) - gap;
        var px = Enumerable.Repeat(0xFFFFFFFFu, width * h).ToArray();
        for (int p = 0; p < panels.Length; p++) for (int j = 0; j < h; j++) Array.Copy(panels[p], j * w, px, j * width + p * (w + gap), w);
        string f = Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ff-earlyuniverse")).FullName, name + ".png");
        Imaging.ParallelPngWriter.Write(f, px, width, h);
        Console.WriteLine("  " + f);
    }

    private static void View()
    {
        const int side = 480;
        var m = FloquetChart.Mathieu(64); var l = FloquetChart.Lame(64);
        var sw = Stopwatch.StartNew();
        uint[] a = Panel(side, side, (u, v) => Math.Sqrt(m.Rate(-2 + 18 * v, 10 * u) / 1.2));
        uint[] b = Panel(side, side, (u, v) => l.Rate(6 * v, 24 * u) / 0.2377);
        Console.WriteLine($"  two charts of {side} x {side}: {sw.ElapsedMilliseconds} ms");
        sw.Restart();
        // ln n against its smooth trend g: 0 ... 27 at g = 3e-4.
        uint[] c = Panel(side, side, (u, v) => ExpandingResonance.LogNumber(10 * v, 60 + 300 * u) / 34);
        Console.WriteLine($"  expanding universe, {side} x {side}: {sw.ElapsedMilliseconds} ms");
        SaveRow("charts", side, side, a, b, c);

        // Preheating on a grid: the second field in one plane, before, during and after the violent stage.
        const int n = 128;
        var run = Seeded(n, 2 * Math.PI / 0.09, 2, 1e-5, 2190);
        double dt = 0.4 * run.Dx / Math.Sqrt(3), t = 0;
        var frames = new uint[4][]; double[] stops = [45, 70, 90, 160];
        for (int f = 0; f < stops.Length; f++)
        {
            int count = (int)Math.Round((stops[f] - t) / dt); run.Step(dt, count); t += count * dt;
            double rms = Size(run), mean = run.Y.Average();
            frames[f] = Panel(360, 360, (u, v) => 0.5 + 0.2 * Sample(run.Y, n, u, v) / rms);
            Console.WriteLine($"  t = {t:f0}: y rms {rms:e2}, mean {mean:e2}, x mean {run.X.Average():f3}");
        }
        SaveRow("lattice", 360, 360, frames);
    }

    /// <summary>One plane of a periodic grid, bilinear.</summary>
    private static double Sample(double[] a, int n, double u, double v)
    {
        double x = u * n - 0.5, y = v * n - 0.5; int i = (int)Math.Floor(x), j = (int)Math.Floor(y); double f = x - i, g = y - j;
        double At(int p, int q) => a[((q + n) % n) * n + (p + n) % n];
        return (1 - g) * ((1 - f) * At(i, j) + f * At(i + 1, j)) + g * ((1 - f) * At(i, j + 1) + f * At(i + 1, j + 1));
    }

    /// <summary>The primordial field and what the hot early universe makes of it, from one set of random numbers.</summary>
    private static void Field()
    {
        const int n = 128;
        Console.WriteLine($"The same random numbers through different spectra, {n}^3 cells");
        var m = Planck2018();
        double[] Make(double box, Func<double, double> power)   // box in Mpc/h, power in Mpc^3
        {
            double L = box / m.H, cell = Math.Pow(L / n, 3);
            var re = Zeldovich.WhiteNoise(2190, n); var im = new double[re.Length];
            Fft3D.Forward(re, im, n);
            Parallel.For(0, n, z =>
            {
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                    {
                        double kx = Fft3D.Freq(x, n), ky = Fft3D.Freq(y, n), kz = Fft3D.Freq(z, n), k = 2 * Math.PI / L * Math.Sqrt(kx * kx + ky * ky + kz * kz);
                        double t = k > 0 ? Math.Sqrt(power(k) / cell) : 0;
                        int i = (z * n + y) * n + x; re[i] *= t; im[i] *= t;
                    }
            });
            Fft3D.Inverse(re, im, n);
            return re;
        }
        static double Rms(double[] a) => Math.Sqrt(a.Sum(v => v * v) / a.Length);
        double ToPower(double d2, double k) => 2 * Math.PI * Math.PI * d2 / (k * k * k);
        var sw = Stopwatch.StartNew();
        // Matter today averaged over spheres of 8 Mpc/h in a large box: must have the rms sigma_8.
        double[] ball = Make(400, k => { double x = k * 8 / m.H, w = 3 * (Math.Sin(x) - x * Math.Cos(x)) / (x * x * x); return ToPower(m.Delta2(k), k) * w * w; });
        // The Cosmic Web's own size: curvature ripple as inflation leaves it, matter today, and FF's default power law (index -2), both
        // smoothed over FF's default 2 cells.
        const double web = 100;
        double soft = 2 * web / m.H / n;
        double[] zeta = Make(web, k => ToPower(Math.Exp(3.044) * 1e-10 * Math.Pow(k / 0.05, 0.9649 - 1), k));
        double[] today = Make(web, k => ToPower(m.Delta2(k), k) * Math.Exp(-k * k * soft * soft));
        double[] now = Make(web, k => Math.Pow(k, -2) * Math.Exp(-k * k * soft * soft));
        double s8 = Rms(ball), want = m.Sigma(8);
        Console.WriteLine($"       four fields: {sw.ElapsedMilliseconds} ms");
        Expect(Math.Abs(s8 / want - 1) < 0.06, $"rms of the field averaged over spheres of 8 Mpc/h: {s8:f4}, from the integral {want:f4}");
        Expect(Math.Abs(Rms(zeta) / 1e-4 - 1) < 0.5, $"rms of the curvature ripple in the box: {Rms(zeta):e2}");
        double both = today.Zip(now, (a, b) => a * b).Sum() / today.Length / (Rms(today) * Rms(now));
        double Slope(double k) => (Math.Log(ToPower(m.Delta2(k * 1.1), k * 1.1)) - Math.Log(ToPower(m.Delta2(k / 1.1), k / 1.1))) / (2 * Math.Log(1.1));
        Console.WriteLine($"       matter today against FF's default power law in a box of {web} Mpc/h: correlation {both:f3}; rms today {Rms(today):f2}");
        Console.WriteLine($"       slope of the spectrum at k = 0.06, 0.2, 1, 4 h/Mpc: {Slope(0.06 * m.H):f2}, {Slope(0.2 * m.H):f2}, {Slope(m.H):f2}, {Slope(4 * m.H):f2}");
        uint[] P(double[] a) { double r = Rms(a); return Panel(360, 360, (u, v) => 0.5 + 0.17 * Sample(a, n, u, v) / r); }
        SaveRow("field", 360, 360, P(zeta), P(today), P(now));
    }

    /// <summary>The n_s-r plane as a Math Plane scene: models with their spectra solved, data as a dated box.</summary>
    private static void Plane()
    {
        var s = new StringBuilder("v1; axes on; grid on; ticks on; labels auto");
        static string F(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
        var (_, ns, sd, r) = Bands[0]; var (_, ns2, sd2, r2) = Bands[1];
        s.Append(CultureInfo.InvariantCulture, $"; region CMB_BK_2025 \"abs(x - {F(ns)}) < {F(sd)} && y > 0 && y < {F(r)}\" #56B4E9");
        s.Append(CultureInfo.InvariantCulture, $"; region with_DESI_2025 \"abs(x - {F(ns2)}) < {F(sd2)} && y > 0 && y < {F(r2)}\" #E69F00");
        void Model(string name, string colour, Func<double, double> v, Func<double, double> d, double start)
        {
            var run = new Inflation(v, d, start);
            var line = new StringBuilder();
            for (int N = 50; N <= 60; N += 2) { var (x, y) = run.Spectra(N); line.Append(' ').Append(F(x)).Append(' ').Append(F(y)); }
            s.Append("; polyline ").Append(name).Append(line).Append(' ').Append(colour);
            Console.WriteLine($"  {name}:{line}");
        }
        double c = Math.Sqrt(2.0 / 3);
        Model("R2_Starobinsky", "#FFFFFF", x => Math.Pow(1 - Math.Exp(-c * x), 2), x => 2 * c * Math.Exp(-c * x) * (1 - Math.Exp(-c * x)), 5.7);
        foreach (double al in new[] { 0.3, 3.0, 10.0 })
        {
            double q = Math.Sqrt(6 * al), start = q * Math.Asinh(Math.Sqrt(2 * 72 / (3 * al)));
            Model("alpha_" + F(al).Replace('.', '_'), "#F0E442", x => Math.Pow(Math.Tanh(x / q), 2), x => 2 / q * Math.Tanh(x / q) / Math.Pow(Math.Cosh(x / q), 2), start);
        }
        foreach (var (name, p) in new[] { ("phi_1_3", 1.0 / 3), ("phi_2_3", 2.0 / 3) })
            Model(name, "#CC79A7", x => Math.Pow(x, p), x => p * Math.Pow(x, p - 1), Math.Sqrt(2 * p * 72));
        string file = Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ff-earlyuniverse")).FullName, "ns-r-plane.txt");
        File.WriteAllText(file, s.ToString());
        Console.WriteLine("  " + file);
    }
}
