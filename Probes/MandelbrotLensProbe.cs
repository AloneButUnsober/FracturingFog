// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2131 (spike): --mandellensprobe [checks|precision|critical|view|map|stars|zoom|grid|families|deep|buffers]... The potential of the
// Mandelbrot set as a gravitational lens (MandelbrotLens.cs). Default: checks (a few seconds); every other word takes seconds to
// half a minute on 12 threads. Pictures go to %TEMP%/ff-mandellens. Report: Docs/Technical/Mandelbrot-Lens-Spike.md.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using FracturingFog.Abstractions.Explore;
using FracturingFog.FFMath;
using FracturingFog.Lensing;

namespace FracturingFog;

internal static class MandelbrotLensProbe
{
    private static bool s_failed;

    public static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var words = args.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (words.Count == 0) words = ["checks"];
        if (words.Contains("checks")) Checks();
        if (words.Contains("precision")) Precision();
        if (words.Contains("critical")) Critical();
        if (words.Contains("view")) View();
        if (words.Contains("map")) Map();
        if (words.Contains("deep")) Deep();
        if (words.Contains("buffers")) Buffers();
        if (words.Contains("grid")) Grid();
        if (words.Contains("zoom")) Zoom();
        if (words.Contains("stars")) Stars();
        if (words.Contains("families")) Families();
        return s_failed ? 1 : 0;
    }

    private static void Expect(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        s_failed |= !ok;
    }

    private static double Rel(Complex a, Complex b) => Complex.Abs(a - b) / Complex.Abs(b);

    /// <summary>The largest Phi'' can be here, up to a small factor: |Phi'| over the distance to the set. Phi'' has zeros, so
    /// errors are measured against this.</summary>
    private static double Scale(in LensJet j) => 4 * Complex.Abs(j.D1) * Complex.Abs(j.D1) / j.G;

    private static void Checks()
    {
        var rng = new Random(1);
        var m = new PotentialLens(1);

        Console.WriteLine("Closed forms");
        double worst = 0, worst2 = 0;
        var disc = new PotentialLens(1, true, 0);
        var line = new PotentialLens(1, true, -2);
        for (int i = 0; i < 20000; i++)
        {
            var z = Complex.FromPolarCoordinates(1 + 3 * rng.NextDouble() + 1e-3, 2 * Math.PI * rng.NextDouble());
            var j = disc.Eval(z.Real, z.Imaginary);
            worst = Math.Max(worst, Math.Max(Rel(j.D1, 1 / z), Rel(j.D2, -1 / (z * z))));
            var u = new Complex(6 * rng.NextDouble() - 3, 4 * rng.NextDouble() - 2);
            if (Math.Abs(u.Imaginary) < 1e-3) continue;
            j = line.Eval(u.Real, u.Imaginary);
            Complex r = Complex.Sqrt(u - 2) * Complex.Sqrt(u + 2);
            worst2 = Math.Max(worst2, Math.Max(Rel(j.D1, 1 / r), Complex.Abs(j.D2 + u / (r * r * r)) / Scale(j)));
        }
        Expect(worst < 1e-11, $"Julia set c = 0 (unit disc) is a point lens: worst relative error {worst:0.0e+0}");
        Expect(worst2 < 1e-10, $"Julia set c = -2 (segment): Phi' = 1/sqrt(z^2 - 4), Phi'' = -z (z^2 - 4)^(-3/2): {worst2:0.0e+0}");

        var b = LensTruth.Laurent(1000);
        double[] known = [-0.5, 0.125, -0.25, 15.0 / 128, 0, -47.0 / 1024];
        Expect(Enumerable.Range(0, 6).All(i => Math.Abs(b[i] - known[i]) < 1e-15), $"first Laurent coefficients {string.Join(", ", b.Take(6))}");
        foreach (double size in new[] { 3.0, 1.5, 1.1, 1.05 })
        {
            double e1 = 0, e2 = 0;
            for (int i = 0; i < 400; i++)
            {
                var (c, d1, d2) = LensTruth.FromSeries(b, Complex.FromPolarCoordinates(size, 2 * Math.PI * rng.NextDouble()));
                var j = m.Eval(c.Real, c.Imaginary);
                e1 = Math.Max(e1, Rel(j.D1, d1)); e2 = Math.Max(e2, Complex.Abs(j.D2 - d2) / (Complex.Abs(d1) * Complex.Abs(d1) + Complex.Abs(d2)));
            }
            Expect(e1 < 1e-11 && e2 < 1e-10, $"M against its Laurent series, |w| = {size}: Phi' {e1:0.0e+0}, Phi'' {e2:0.0e+0}");
        }

        Console.WriteLine("Harmonic outside M, and where the mass is");
        double lap = 0, fd = 0; int points = 0;
        while (points < 5000)
        {
            double x = 3.2 * rng.NextDouble() - 2.4, y = 2.6 * rng.NextDouble() - 1.3;
            var j = m.Eval(x, y);
            if (!j.Outside) continue;
            double dist = 0.25 * j.G / Complex.Abs(j.D1), h = 0.02 * dist;      // a disc of this size about the point holds no part of M (Koebe)
            if (dist < 1e-4) continue;
            double g(double a, double d) => m.Eval(x + a * h, y + d * h).G;
            double l = (g(1, 0) + g(-1, 0) + g(0, 1) + g(0, -1) - 4 * j.G) / (h * h);
            lap = Math.Max(lap, Math.Abs(l) / Complex.Abs(j.D2));
            Complex e = (m.Eval(x + h, y).D1 - m.Eval(x - h, y).D1) / (2 * h);
            fd = Math.Max(fd, Complex.Abs(e - j.D2) / (Complex.Abs(j.D2) + Complex.Abs(j.D1) / dist));
            points++;
        }
        Expect(lap < 1e-2, $"Laplacian of G by differences, over |Phi''|: at most {lap:0.0e+0} at 5000 points");
        Expect(fd < 1e-3, $"Phi'' against differences of Phi': at most {fd:0.0e+0}");
        Complex sum = 0; const int N = 4096;
        for (int i = 0; i < N; i++) { var c = Complex.FromPolarCoordinates(2.5, 2 * Math.PI * i / N); sum += m.Eval(c.Real, c.Imaginary).D1 * c / N; }
        Expect(Complex.Abs(sum - 1) < 1e-12, $"mass inside |c| = 2.5: {sum.Real:0.0000000000}");
        foreach (var (x, want, name) in new[] { (-0.75, 1.0 / 3, "left of -3/4 (the 1/2 limb, rays 1/3 and 2/3)"), (-1.5436890126920764, 1.0 / 6, "left of -1.54369 (the band merging point, rays 5/12 and 7/12)") })
        {
            double mass = LeftOf(m, x);
            Expect(Math.Abs(mass - want) < 1e-6, $"mass {name}: {mass:0.00000000}, external angles say {want:0.00000000}");
        }
        double tip = 0;
        foreach (double e in new[] { 1e-6, 1e-8, 1e-10 }) { var j = m.Eval(-2 - e, 0); tip = Math.Abs(j.D1.Real) / (0.5 * Math.Sqrt(2.0 / 3 / e)); Console.WriteLine($"       at -2 - {e:0e+0}: |Phi'| = {Complex.Abs(j.D1):0.0000e+0}, over sqrt(1/(6 e)): {tip:0.000000}"); }
        Expect(Math.Abs(tip - 1) < 1e-4, "the deflection grows as 1/sqrt(distance) at the tip -2");

        Console.WriteLine("Stars");
        for (int n = 4; n <= 10; n += 3)
        {
            var stars = LensTruth.Centres(n); int count = stars.Length; const double K = 1.5;
            var field = new MicrolensField(stars.Select(s => s.Real).ToArray(), stars.Select(s => s.Imaginary).ToArray(), stars.Select(_ => K / count).ToArray(), 0, 0, 0, 0);
            double e = 0;
            for (int i = 0; i < 2000; i++)
            {
                double x = 4 * rng.NextDouble() - 2.5, y = 3 * rng.NextDouble() - 1.5;
                Complex c = new(x, y), z = c, d = 1;
                for (int k = 1; k < n; k++) { d = 2 * z * d + 1; z = z * z + c; }
                Complex want = c - K / count * Complex.Conjugate(d / z);
                var (y1, y2) = field.Map(x, y);
                e = Math.Max(e, Complex.Abs(new Complex(y1, y2) - want) / (1 + Complex.Abs(want)));
            }
            Expect(e < 1e-8, $"iteration stopped after step {n} = microlensing by {count} equal stars at the component centres: {e:0.0e+0}");
        }

        Console.WriteLine("A point lens from afar");
        foreach (double k in new[] { 25.0, 1e4, 1e6 })
        {
            // Critical curve |Phi''| = 1/k on each ray from the centre of mass -1/2, then its caustic.
            var caustic = new Complex[360];
            for (int i = 0; i < 360; i++)
            {
                var dir = Complex.FromPolarCoordinates(1, 2 * Math.PI * i / 360); double lo = 0.5 * Math.Sqrt(k), hi = 2 * Math.Sqrt(k);
                for (int it = 0; it < 80; it++) { double r = 0.5 * (lo + hi); var c = r * dir - 0.5; if (Complex.Abs(m.Eval(c.Real, c.Imaginary).D2) * k > 1) lo = r; else hi = r; }
                var t = lo * dir - 0.5; caustic[i] = t - k * Complex.Conjugate(m.Eval(t.Real, t.Imaginary).D1);
            }
            double right = caustic.Max(c => c.Real) + 0.5, left = -0.5 - caustic.Min(c => c.Real), up = caustic.Max(c => c.Imaginary), want = 0.5 / Math.Sqrt(k);
            Console.WriteLine($"       k = {k}: central caustic from -1/2 reaches {left / want:0.000} left, {right / want:0.000} right, {up / want:0.000} up, in units of the astroid 1/(2 sqrt k)");
            if (k == 1e6) Expect(Math.Abs(up / want - 1) < 0.01 && Math.Abs(left / want - 1) < 0.01 && Math.Abs(right / want - 1) < 0.01, "central caustic is the astroid of the 1/8 term of the Laurent series");
        }
        foreach (var (name, lens, k, cx) in new[] { ("unit disc", new PotentialLens(25, true, 0), 25.0, 0.0), ("M", new PotentialLens(25), 25.0, -0.5) })
        {
            const int W = 240; double e = Math.Sqrt(k), pitch = 4 * e / W;
            var shot = LensShooter.Shoot(lens, W, W, cx, 0, pitch, cx, 0, 1.02 * LensShooter.Reach(2 * e * Math.Sqrt(2), k), 60);
            var got = new double[20]; var want = new double[20];
            for (int i = 0; i < W * W; i++)
            {
                double u = Math.Sqrt(Math.Pow(i % W + 0.5 - W / 2, 2) + Math.Pow(i / W + 0.5 - W / 2, 2)) * pitch / e; int bin = (int)(u * 10);
                if (bin is < 1 or >= 20) continue;
                got[bin] += shot.Magnification(i); want[bin] += (u * u + 2) / (u * Math.Sqrt(u * u + 4));
                // A source behind the set also shows through it, undeflected: one more image of magnification 1.
                for (int s = 0; s < 16; s++) if (!lens.Eval(cx + (i % W + (s % 4 + 0.5) / 4 - W / 2) * pitch, (i / W + (s / 4 + 0.5) / 4 - W / 2) * pitch).Outside) want[bin] += 1.0 / 16;
            }
            var ratio = Enumerable.Range(1, 19).Select(i => got[i] / want[i]).ToArray();
            Expect(ratio.All(r => Math.Abs(r - 1) < 0.02), $"{name}, k = 25, {shot.Rays / 1e6:0} million rays: magnification over Paczynski's A(u), plus 1 behind the set, u = 0.1 .. 2: {ratio.Min():0.000} to {ratio.Max():0.000}");
        }
    }

    /// <summary>The mass to the left of a vertical line that meets M in one point only: the change of arg Phi along the line, over 2 pi.</summary>
    private static double LeftOf(PotentialLens m, double x)
    {
        // y = +-exp(s): the integrand is flat to all orders where the line meets M.
        const int N = 400000; double s0 = Math.Log(1e-9), s1 = Math.Log(1e7), h = (s1 - s0) / N, sum = 0; object gate = new();
        Parallel.For(0, N + 1, () => 0.0, (i, _, t) =>
        {
            double y = Math.Exp(s0 + i * h), w = i is 0 or N ? 0.5 : 1;
            return t + w * y * (m.Eval(x, y).D1.Real + m.Eval(x, -y).D1.Real);
        }, t => { lock (gate) sum += t; });
        // The upward line turns arg by the integral of Re Phi' dy; the arc on the left closes the loop with the half turn that is left.
        return 0.5 + sum * h / (2 * Math.PI);
    }

    /// <summary>Double against quad-double, by distance to the boundary and by bailout.</summary>
    private static void Precision()
    {
        Console.WriteLine("Median (worst of 95 %) relative error of Phi' and Phi'' in double, against quad-double with bailout 1e60");
        Console.WriteLine("  distance     |z| > 1e2              1e4                    1e8                    1e16                 steps");
        var bail = new[] { 1e4, 1e8, 1e16, 1e32 };
        for (int e = 2; e <= 12; e += 2)
        {
            var rng = new Random(e); var line = $"  1e-{e,-3}"; var pts = new List<(double X, double Y)>(); double target = Math.Pow(10, -e);
            var probe = new PotentialLens(1, maxIter: 20000);
            while (pts.Count < 400)
            {
                // Walk in from outside in steps of the safe distance until this close.
                double a = 2 * Math.PI * rng.NextDouble(), x = -0.5 + 2.5 * Math.Cos(a), y = 2.5 * Math.Sin(a), tx = -2 + 2.4 * rng.NextDouble(), ty = 2 * rng.NextDouble() - 1;
                double len = Math.Sqrt((tx - x) * (tx - x) + (ty - y) * (ty - y)), ux = (tx - x) / len, uy = (ty - y) / len;
                for (int it = 0; it < 3000; it++)
                {
                    var j = probe.Eval(x, y); if (!j.Outside) break;
                    double d = 0.5 * Math.Sinh(Math.Min(j.G, 20)) / Complex.Abs(j.D1) / Math.Exp(Math.Min(j.G, 20));
                    if (d < target) { if (d > 0.3 * target) pts.Add((x, y)); break; }
                    x += ux * Math.Max(0.5 * d, 0.3 * target); y += uy * Math.Max(0.5 * d, 0.3 * target);
                }
            }
            double steps = 0;
            var truth = new (Complex D1, Complex D2)[pts.Count];
            Parallel.For(0, pts.Count, i => truth[i] = new PotentialLens(1, maxIter: 20000).Truth(pts[i].X, pts[i].Y));
            foreach (double b in bail)
            {
                var lens = new PotentialLens(1, maxIter: 20000, bail2: b); var e1 = new List<double>(); var e2 = new List<double>(); steps = 0;
                for (int i = 0; i < pts.Count; i++)
                {
                    var j = lens.Eval(pts[i].X, pts[i].Y); steps += j.Steps;
                    e1.Add(Rel(j.D1, truth[i].D1)); e2.Add(Complex.Abs(j.D2 - truth[i].D2) / Scale(j));
                }
                e1.Sort(); e2.Sort(); int m = e1.Count / 2, w = e1.Count * 95 / 100;
                line += $"  {e1[m]:0e+0} ({e1[w]:0e+0}) {e2[m]:0e+0} ({e2[w]:0e+0})";
            }
            Console.WriteLine(line + $"  {steps / pts.Count:0}");
        }
    }

    /// <summary>Where |Phi''| = 1/k lies: the outer curve, and the pockets inside it where |Phi''| is small again.</summary>
    private static void Critical()
    {
        Critical(3000, [0.01, 0.05, 0.1, 0.2, 0.3, 0.5, 1, 2, 4, 16]);
        Console.WriteLine("  The same at half and twice the resolution, k = 1:");
        Critical(1500, [1]);
        Critical(6000, [1]);
    }

    private static void Critical(int N, double[] strengths)
    {
        const double X0 = -2.6, Y0 = -1.6, Size = 3.2;
        var v = new float[N * N]; var lens = new PotentialLens(1, maxIter: 2000);
        Parallel.For(0, N, j => { for (int i = 0; i < N; i++) { var q = lens.Eval(X0 + (i + 0.5) * Size / N, Y0 + (j + 0.5) * Size / N); v[j * N + i] = q.Outside ? (float)Complex.Abs(q.D2) : -1; } });
        Console.WriteLine("    k   outer critical curve: left, right, top   negative parity   pockets of positive parity (pixels > 1, > 20, > 400)   pocket at the cusp 1/4 reaches");
        foreach (double k in strengths)
        {
            var id = new int[N * N]; var size = new List<int> { 0 }; var stack = new Stack<int>(); int outer = 0; long neg = 0, all = 0;
            for (int s = 0; s < N * N; s++)
            {
                if (v[s] >= 0) { all++; if (v[s] * k > 1) neg++; }
                if (v[s] < 0 || v[s] * k > 1 || id[s] != 0) continue;
                int n = size.Count; size.Add(0); stack.Push(s); id[s] = n; bool edge = false;
                while (stack.Count > 0)
                {
                    int p = stack.Pop(), x = p % N, y = p / N; size[n]++;
                    if (x == 0 || y == 0 || x == N - 1 || y == N - 1) { edge = true; }
                    void Go(int q) { if (id[q] == 0 && v[q] >= 0 && v[q] * k <= 1) { id[q] = n; stack.Push(q); } }
                    if (x > 0) Go(p - 1); if (x < N - 1) Go(p + 1); if (y > 0) Go(p - N); if (y < N - 1) Go(p + N);
                }
                if (edge) { outer = n; size[n] = 0; }
            }
            double Cross(Complex dir) { double lo = 0, hi = 40; for (double t = 40; t > 1e-4; t *= 0.999) { var c = t * dir - 0.5; var q = lens.Eval(c.Real, c.Imaginary); if (!q.Outside || k * Complex.Abs(q.D2) > 1) { lo = t; break; } hi = t; } return 0.5 * (lo + hi); }
            // Along the real axis right of 1/4: the horn where |Phi''| falls below 1/k again.
            double inner = double.NaN; for (double e = 1e-4; e < 3; e *= 1.002) { var q = lens.Eval(0.25 + e, 0); if (q.Outside && k * Complex.Abs(q.D2) > 1) { inner = e; break; } }
            Console.WriteLine($"  {k,5}   {-0.5 - Cross(-1),7:0.000} {Cross(1) - 0.5,7:0.000} {Cross(Complex.ImaginaryOne),7:0.000}                     {100.0 * neg / all,5:0.0} %            {size.Count(s => s > 1),6} {size.Count(s => s > 20),6} {size.Count(s => s > 400),6}                       {(double.IsNaN(inner) ? "joins the outside" : $"1/4 + {inner:0.0000}")}");
        }
    }

    private static string Folder()
    {
        string f = Path.Combine(Path.GetTempPath(), "ff-mandellens"); Directory.CreateDirectory(f); return f;
    }

    private static uint Rgb(double r, double g, double b)
    {
        static uint B(double v) => (uint)Math.Clamp(255 * Math.Pow(Math.Clamp(v, 0, 1), 1 / 2.2) + 0.5, 0, 255);
        return 0xFF000000 | B(r) << 16 | B(g) << 8 | B(b);
    }

    /// <summary>Test background: a faint grid, stars, and a few spiral galaxies.</summary>
    private static (double R, double G, double B) Background(double x, double y)
    {
        double r = 0.004, g = 0.006, b = 0.015;
        double gx = Math.Abs(x * 4 - Math.Round(x * 4)), gy = Math.Abs(y * 4 - Math.Round(y * 4));
        if (gx < 0.02 || gy < 0.02) { r += 0.03; g += 0.05; b += 0.09; }
        foreach (var (px, py, s, tilt, turn, warm) in new[] { (-0.75, 0.55, 0.22, 0.5, 0.6, 0.0), (0.45, 0.05, 0.16, 0.35, 2.2, 1.0), (-1.7, -0.6, 0.28, 0.8, 1.2, 1.0), (0.9, -0.9, 0.2, 0.4, 0.2, 0.0), (0.2, 1.1, 0.13, 0.6, 2.7, 0.5), (-1.2, 1.3, 0.12, 0.4, 1.7, 0.3) })
        {
            double dx = x - px, dy = y - py, u = (dx * Math.Cos(turn) + dy * Math.Sin(turn)) / s, v = (dy * Math.Cos(turn) - dx * Math.Sin(turn)) / (s * tilt), q = Math.Sqrt(u * u + v * v);
            if (q > 4) continue;
            double arm = 0.5 + 0.5 * Math.Cos(2 * Math.Atan2(v, u) - 5 * Math.Log(q + 0.05)), disc = Math.Exp(-2.2 * q) * (0.25 + 1.2 * arm), core = 2.5 * Math.Exp(-30 * q * q);
            r += (0.35 + 0.65 * warm) * disc + core; g += 0.6 * disc + 0.85 * core; b += (1 - 0.65 * warm) * disc + 0.6 * core;
        }
        const double cell = 0.08; int ci = (int)Math.Floor(x / cell), cj = (int)Math.Floor(y / cell);
        var (h1, h2) = MicrolensShooter.Jitter(ci, cj, 7); var (h3, _) = MicrolensShooter.Jitter(ci, cj, 8);
        double sx = x - (ci + 0.15 + 0.7 * h1) * cell, sy = y - (cj + 0.15 + 0.7 * h2) * cell, sr = 0.004 + 0.006 * h3 * h3;
        double star = 1.6 * Math.Exp(-(sx * sx + sy * sy) / (sr * sr)) * (0.3 + h3);
        return (r + star, g + star, b + star);
    }

    /// <summary>The sky as seen through the lens, one look-up per sample.</summary>
    private static void View()
    {
        const int W = 960, H = 720, S = 4;
        foreach (double k in new[] { 0.0, 0.1, 0.3, 1, 3 })
        {
            var lens = new PotentialLens(k); var px = new uint[W * H]; double pitch = 4.4 / W; var sw = Stopwatch.StartNew();
            Parallel.For(0, H, j =>
            {
                for (int i = 0; i < W; i++)
                {
                    double r = 0, g = 0, b = 0; int inside = 0;
                    for (int s = 0; s < S * S; s++)
                    {
                        double x = -0.5 + (i + (s % S + 0.5) / S - W / 2) * pitch, y = (H / 2 - j - (s / S + 0.5) / S) * pitch;
                        lens.Map(x, y, out double bx, out double by); if (bx == x && by == y && k > 0) inside++;
                        var c = Background(bx, by); r += c.R; g += c.G; b += c.B;
                    }
                    double q = 1.0 / (S * S); px[j * W + i] = Rgb(r * q, g * q, b * q + 0.02 * inside * q);
                }
            });
            string f = Path.Combine(Folder(), $"view-k{k}.png"); FracturingFog.Imaging.ParallelPngWriter.Write(f, px, W, H); Console.WriteLine($"  {f}  {sw.ElapsedMilliseconds} ms");
        }
    }

    private static uint Heat(double t)
    {
        t = Math.Clamp(t, 0, 1);
        (double, double, double)[] s = [(0.0, 0.0, 0.01), (0.01, 0.02, 0.12), (0.02, 0.14, 0.45), (0.25, 0.45, 0.75), (0.95, 0.75, 0.35), (1, 1, 1)];
        double u = t * (s.Length - 1); int i = Math.Min((int)u, s.Length - 2); u -= i;
        return Rgb(s[i].Item1 + u * (s[i + 1].Item1 - s[i].Item1), s[i].Item2 + u * (s[i + 1].Item2 - s[i].Item2), s[i].Item3 + u * (s[i + 1].Item3 - s[i].Item3));
    }

    private static void Save(LensShot shot, string name, double lo, double hi)
    {
        var px = new uint[shot.Counts.Length];
        for (int i = 0; i < px.Length; i++) { double m = shot.Magnification(i); px[i] = m <= 0 ? 0xFF000000 : Heat((Math.Log10(m) - lo) / (hi - lo)); }
        string f = Path.Combine(Folder(), name + ".png"); FracturingFog.Imaging.ParallelPngWriter.Write(f, px, shot.Width, shot.Height); Console.WriteLine($"  {f}");
    }

    /// <summary>Magnification maps: how bright a source would be at each place behind the lens.</summary>
    private static void Map()
    {
        const int W = 800;
        foreach (double k in new[] { 0.1, 0.3, 1, 3 })
        {
            double half = 1.9, pitch = 2 * half / W; var sw = Stopwatch.StartNew();
            var shot = LensShooter.Shoot(new PotentialLens(k), W, W, -0.5, 0, pitch, -0.5, 0, 1.05 * LensShooter.Reach(half * 1.42, k), 36);
            Console.WriteLine($"  k = {k}: {shot.Rays / 1e6:0} million rays in {sw.Elapsed.TotalSeconds:0.0} s, {shot.Rays / 1e6 / sw.Elapsed.TotalSeconds:0} million a second");
            Save(shot, $"map-k{k}", -0.6, 1.4);
        }
    }

    private static QD ToQuad(BigFloat v)
    {
        double a = v.ToDouble(); v = BigFloat.Sub(v, BigFloat.FromDouble(a, v.Precision), v.Precision);
        double b = v.ToDouble(); v = BigFloat.Sub(v, BigFloat.FromDouble(b, v.Precision), v.Precision);
        double c = v.ToDouble(); v = BigFloat.Sub(v, BigFloat.FromDouble(c, v.Precision), v.Precision);
        return new QD(a, b, c, v.ToDouble());
    }

    /// <summary>Views centred on Misiurewicz points, where the set looks the same at every depth.</summary>
    private static void Deep()
    {
        const int P = 480;
        var spiral = DeepMisiurewiczFinder.FindNear(new ExactCentre(BigFloat.FromDouble(-0.77568377, P), BigFloat.FromDouble(0.13646737, P)), -7, 200, 20);
        for (int digits = 30; digits <= 120 && spiral.Found; digits += 30) spiral = DeepMisiurewiczFinder.Refine(spiral.Point, spiral.Preperiod, spiral.Period, spiral.Point, -digits);
        Console.WriteLine($"  spiral: M({spiral.Preperiod},{spiral.Period}) {spiral.Status}, multiplier {Complex.Abs(spiral.Multiplier):0.000}, so G goes as distance^{spiral.Period * Math.Log(2) / Math.Log(Complex.Abs(spiral.Multiplier)):0.00}");
        var places = new List<(string, BigFloat, BigFloat)>
        {
            ("i", BigFloat.FromDouble(0, P), BigFloat.FromDouble(1, P)), ("tip -2", BigFloat.FromDouble(-2, P), BigFloat.FromDouble(0, P)),
        };
        if (spiral.Found) places.Add(("spiral", spiral.Point.Re.WithPrecision(P), spiral.Point.Im.WithPrecision(P)));
        foreach (var (name, re, im) in places)
            foreach (double s in new[] { 1e-10, 1e-30, 1e-100 })
            {
                const int Cap = 40000, N = 600; var rng = new Random(3); var pts = Enumerable.Range(0, N).Select(_ => (U: 2 * rng.NextDouble() - 1, V: 2 * rng.NextDouble() - 1)).ToArray();
                var full = new DeepLens(re, im, s, Cap, 0); var plain = pts.Select(p => full.Eval(p.U, p.V, Cap)).ToArray();
                double steps = plain.Where(p => p.Steps > 0).Average(p => p.Steps), mid = plain.Where(p => p.Steps > 0).Select(p => Math.Log10(Complex.Abs(p.D1)) - p.Steps * Math.Log10(2)).Order().ElementAt(plain.Count(p => p.Steps > 0) / 2) - Math.Log10(s);
                Console.WriteLine($"  {name} at {s:0e+0}: {steps:0} steps, |Phi'| = 1e{mid:0.0}, G about size^{(steps * Math.Log10(2)) / -Math.Log10(s):0.00}");
                if (s > 1e-50)
                {
                    QD qr = ToQuad(re), qi = ToQuad(im); var lens = new PotentialLens(1, maxIter: Cap); var e1 = new double[N]; var e2 = new double[N];
                    Parallel.For(0, N, i =>
                    {
                        if (plain[i].Steps == 0) return;
                        var (t1, t2, n) = lens.Truth(qr + s * pts[i].U, qi + s * pts[i].V); double w = Math.ScaleB(1, n - plain[i].Steps);
                        e1[i] = Rel(w * plain[i].D1 / s, t1); e2[i] = Complex.Abs(w * plain[i].D2 - s * s * t2) / (Complex.Abs(s * s * t2) + Complex.Abs(s * t1));
                    });
                    Array.Sort(e1); Array.Sort(e2); Console.WriteLine($"      against quad-double: Phi' {e1[N / 2]:0e+0} (95 %: {e1[N * 95 / 100]:0e+0}), Phi'' {e2[N / 2]:0e+0} ({e2[N * 95 / 100]:0e+0})");
                }
                foreach (double eps in new[] { 1e-6, Math.Pow(2, -24), 1e-10 })
                {
                    var bla = new DeepLens(re, im, s, Cap, eps); var fast = pts.Select(p => bla.Eval(p.U, p.V, Cap)).ToArray();
                    var e1 = Enumerable.Range(0, N).Where(i => plain[i].Steps > 0 && fast[i].Steps > 0).Select(i => Rel(fast[i].D1 * Math.Pow(2, plain[i].Steps - fast[i].Steps), plain[i].D1)).Order().ToArray();
                    var e2 = Enumerable.Range(0, N).Where(i => plain[i].Steps > 0 && fast[i].Steps > 0).Select(i => Complex.Abs(fast[i].D2 * Math.Pow(2, plain[i].Steps - fast[i].Steps) - plain[i].D2) / (Complex.Abs(plain[i].D2) + Complex.Abs(plain[i].D1))).Order().ToArray();
                    Console.WriteLine($"      bilinear steps, tolerance {eps:0e+0}: {fast.Average(p => p.Work):0} instead of {plain.Average(p => p.Work):0} steps; Phi' {e1[e1.Length / 2]:0e+0} ({e1[e1.Length * 95 / 100]:0e+0}), Phi'' {e2[e2.Length / 2]:0e+0} ({e2[e2.Length * 95 / 100]:0e+0})");
                }
                Picture(name.Replace("tip -2", "tip"), re, im, s, full, Cap);
            }
    }

    /// <summary>FF's own Mandelbrot renderer already keeps all a lens view needs: the deflection is G over the distance estimate, along the
    /// surface normal, and G is 2^-smooth up to a constant. Checked against the lens recurrence on frames from its deep routes.</summary>
    private static void Buffers()
    {
        const int W = 192, H = 144;
        foreach (var (name, re, im, log) in new[] { ("i", 0.0, 1.0, 10.0), ("i", 0.0, 1.0, 30.0), ("i", 0.0, 1.0, 100.0), ("tip", -2.0, 0.0, 30.0), ("tip", -2.0, 0.0, 200.0) })
        {
            var exact = new ExactCentre(BigFloat.FromDouble(re, 800), BigFloat.FromDouble(im, 800));
            var c = new MandelbrotCalculator(W, H) { Quality = FracturingFog.Models.QualityPreset.Unbounded, CenterX = re, CenterY = im, Zoom = Math.Pow(10, log), MaxIterations = 5000 };
            c.SetDepth(exact, log); c.Calculate();
            double pitch = FracturingFog.ViewState.ViewCamera.PixelPitch(W, H, Math.Pow(10, log)), s = 0.5 * W * pitch;
            var lens = new DeepLens(exact.Re, exact.Im, s, 5000, 0); double best = double.MaxValue, best95 = 0; string how = "";
            foreach (int up in new[] { 1, -1 })
                foreach (int flip in new[] { 1, -1 })
                    foreach (double at in new[] { 0.0, 0.5 })
                    {
                        var got = new List<Complex>(); var want = new List<Complex>(); double first = double.NaN;
                        for (int i = 0; i < W * H; i++)
                        {
                            var q = lens.Eval((i % W + at - 0.5 * W) / (0.5 * W), up * (i / W + at - 0.5 * H) / (0.5 * W), 5000);
                            if (q.Steps == 0 || c.DistanceBuffer[i] <= 0) continue;
                            if (double.IsNaN(first)) first = c.SmoothBuffer[i];
                            want.Add(Math.ScaleB(1, (int)first - q.Steps) * Complex.Conjugate(q.D1));
                            got.Add(Math.Pow(2, first - c.SmoothBuffer[i]) / c.DistanceBuffer[i] * new Complex(c.NormalXBuffer[i], flip * c.NormalYBuffer[i]));
                        }
                        double unit = Enumerable.Range(0, got.Count).Select(i => Complex.Abs(got[i]) / Complex.Abs(want[i])).Order().ElementAt(got.Count / 2);
                        var e = Enumerable.Range(0, got.Count).Select(i => Rel(got[i] / unit, want[i])).Order().ToArray();
                        if (e[e.Length / 2] < best) { best = e[e.Length / 2]; best95 = e[e.Length * 95 / 100]; how = $"{got.Count} pixels, y {(up > 0 ? "down the image" : "up")}, normal y {(flip > 0 ? "as stored" : "negated")}, sample at {at}"; }
                    }
            Expect(best95 < 1e-2, $"{name} at 1e{log}, {c.LastPrecisionLabel}: deflection from the frame's buffers against the lens recurrence {best:0e+0} (95 %: {best95:0e+0}); {how}");
        }
    }

    /// <summary>A deep view with the strength set by the view: the typical deflection is one half-width, over a sky of the same size.</summary>
    private static void Picture(string name, BigFloat re, BigFloat im, double s, DeepLens lens, int cap)
    {
        const int W = 640, H = 480; var d = new (Complex D1, Complex D2, int Steps, long Work)[W * H]; var sw = Stopwatch.StartNew();
        Parallel.For(0, W * H, i => d[i] = lens.Eval((2.0 * (i % W) + 1 - W) / W, (H - 1 - 2.0 * (i / W)) / W, cap));
        double ms = sw.ElapsedMilliseconds, typical = d.Where(q => q.Steps > 0).Select(q => Math.Log2(Complex.Abs(q.D1)) - q.Steps).Order().ElementAt(d.Count(q => q.Steps > 0) / 2);
        var px = new uint[W * H];
        for (int i = 0; i < W * H; i++)
        {
            Complex t = new((2.0 * (i % W) + 1 - W) / W, (H - 1 - 2.0 * (i / W)) / W);
            if (d[i].Steps > 0) t -= 0.4 * Math.Pow(2, -typical - d[i].Steps) * Complex.Conjugate(d[i].D1);
            var c = Background(2 * t.Real - 0.5, 2 * t.Imaginary); px[i] = Rgb(c.R, c.G, c.B);
        }
        string f = Path.Combine(Folder(), $"deep-{name}-{s:0e+0}.png"); FracturingFog.Imaging.ParallelPngWriter.Write(f, px, W, H); Console.WriteLine($"      {f}  {ms:0} ms for {W}x{H}");
    }

    /// <summary>A grid of psi against the analytic deflection: what a lens given only as a density map would lose.</summary>
    private static void Grid()
    {
        var lens = new PotentialLens(1); const double X0 = -2.6, Y0 = -1.6, Size = 3.2;
        foreach (int n in new[] { 512, 1024, 2048, 4096 })
        {
            var g = new GridLens((x, y) => lens.Eval(x, y).G, n, X0, Y0, Size); var rng = new Random(5); var err = new List<double>(); double sum = 0;
            for (int i = 0; i < 200000; i++)
            {
                double x = X0 + Size * (0.01 + 0.98 * rng.NextDouble()), y = Y0 + Size * (0.01 + 0.98 * rng.NextDouble());
                lens.Map(x, y, out double ax, out double ay); g.Map(x, y, out double bx, out double by);
                double e = Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by)); err.Add(e); sum += e * e;
            }
            err.Sort(); Console.WriteLine($"  {n}^2 grid: deflection error median {err[100000]:0.0e+0}, 90 % {err[180000]:0.0e+0}, 99 % {err[198000]:0.0e+0}; root mean square {Math.Sqrt(sum / err.Count):0.0e+0}; more than 0.01 off in {100.0 * err.Count(e => e > 0.01) / err.Count:0.0} % of places");
            if (n == 1024)
            {
                const int W = 800; double pitch = 3.8 / W; var a = LensShooter.Shoot(lens, W, W, -0.5, 0, pitch, -1, 0, 1.59, 36); var b = LensShooter.Shoot(g, W, W, -0.5, 0, pitch, -1, 0, 1.59, 36);
                Save(a, "grid-analytic", -0.6, 1.4); Save(b, "grid-1024", -0.6, 1.4);
            }
        }
    }

    /// <summary>Zooming into the magnification map: rays that cannot reach the view are skipped in blocks.</summary>
    private static void Zoom()
    {
        var lens = new PotentialLens(1);
        {
            const int W = 400; double pitch = 0.4 / W; var sw = Stopwatch.StartNew(); var all = LensShooter.Shoot(lens, W, W, -0.96, 0, pitch, -0.5, 0, 1.7, 16); double t1 = sw.Elapsed.TotalSeconds; sw.Restart();
            var some = LensShooter.ShootBlocks(lens, W, W, -0.96, 0, pitch, -0.5, 0, 1.7, 16, out _); double t2 = sw.Elapsed.TotalSeconds; int differ = Enumerable.Range(0, W * W).Count(i => all.Counts[i] != some.Counts[i]);
            Expect(differ == 0, $"0.4 wide: all {all.Rays / 1e6:0} million rays {t1:0.0} s, blocks {some.Rays / 1e6:0.0} million rays {t2:0.0} s, landed {all.Landed} and {some.Landed}, pixels that differ: {differ}");
        }
        foreach (var (wide, floor) in new[] { (0.4, 0.0), (0.4, 0.01), (0.4, 0.003), (0.4, 0.001), (0.04, 0.003), (0.04, 0.001), (0.004, 0.003), (0.004, 0.001), (0.0004, 0.001) })
        {
            const int W = 600; double pitch = wide / W; var sw = Stopwatch.StartNew();
            var shot = LensShooter.ShootBlocks(lens, W, W, -0.96, 0, pitch, -0.5, 0, 1.7, 16, out double left, floor);
            Console.WriteLine($"  {wide} wide, blocks near the set down to {floor}: {shot.Rays / 1e6:0.0} million rays instead of {Math.Pow(3.4 / shot.Spacing, 2) / 1e6:0}, {sw.Elapsed.TotalSeconds:0.0} s, mean magnification {Enumerable.Range(0, W * W).Average(shot.Magnification):0.000}, area left out {left:0.000}");
            Save(shot, $"zoom-{wide}-{floor}", -0.6, 1.4);
        }
    }

    /// <summary>The lens of 2^(n-1) equal stars at the component centres: what stopping after step n gives.</summary>
    private readonly struct StarLens(double strength, int n) : IRayMap
    {
        public void Map(double x, double y, out double bx, out double by)
        {
            double zr = x, zi = y, dr = 1, di = 0, w = strength;
            for (int k = 1; k < n; k++)
            {
                double t = 2 * (zr * dr - zi * di) + 1; di = 2 * (zr * di + zi * dr); dr = t;
                t = zr * zr - zi * zi + x; zi = 2 * zr * zi + y; zr = t; w *= 0.5;
                if (zr * zr + zi * zi > 1e32) break;
            }
            double q = w / (zr * zr + zi * zi); bx = x - q * (dr * zr + di * zi); by = y + q * (di * zr - dr * zi);
        }
    }

    private static void Stars()
    {
        const int W = 640; double half = 1.9, pitch = 2 * half / W;
        for (int n = 1; n <= 9; n++) { var sw = Stopwatch.StartNew(); Save(LensShooter.Shoot(new StarLens(1, n), W, W, -0.5, 0, pitch, -0.5, 0, 1.05 * LensShooter.Reach(half * 1.42, 1), 36), $"stars-{n}", -0.6, 1.4); Console.WriteLine($"    {1 << (n - 1)} stars, {sw.ElapsedMilliseconds} ms"); }
    }

    private static void Families()
    {
        Console.WriteLine("Mass inside a circle round the set, and largest Laplacian over |Phi''|");
        foreach (var (name, l) in new (string, PotentialLens)[]
                 {
                     ("M", new(1)), ("Multibrot 3", new(1, degree: 3)), ("Multibrot 5", new(1, degree: 5)), ("Julia -0.123+0.745i (rabbit)", new(1, true, new(-0.123, 0.745))),
                     ("Julia i (dendrite)", new(1, true, new(0, 1))), ("Julia 0.4+0.4i (dust)", new(1, true, new(0.4, 0.4))), ("Julia of z^4+0.6+0.5i", new(1, true, new(0.6, 0.5), 4)),
                 })
        {
            Complex sum = 0; const int N = 4096; for (int i = 0; i < N; i++) { var c = Complex.FromPolarCoordinates(3, 2 * Math.PI * i / N); sum += l.Eval(c.Real, c.Imaginary).D1 * c / N; }
            var rng = new Random(2); double lap = 0, fd = 0;
            for (int i = 0; i < 4000; i++)
            {
                double x = 4 * rng.NextDouble() - 2, y = 4 * rng.NextDouble() - 2; var j = l.Eval(x, y); if (!j.Outside) continue;
                double dist = 0.25 * j.G / Complex.Abs(j.D1), h = 0.02 * dist; if (dist < 1e-3) continue;
                double g(double a, double d) => l.Eval(x + a * h, y + d * h).G;
                lap = Math.Max(lap, Math.Abs(g(1, 0) + g(-1, 0) + g(0, 1) + g(0, -1) - 4 * j.G) / (h * h) / Scale(j));
                fd = Math.Max(fd, Complex.Abs((l.Eval(x + h, y).D1 - l.Eval(x - h, y).D1) / (2 * h) - j.D2) / Scale(j));
            }
            Expect(Complex.Abs(sum - 1) < 1e-9 && lap < 1e-2 && fd < 1e-2, $"{name}: mass {sum.Real:0.000000}, Laplacian {lap:0e+0}, Phi'' against differences {fd:0e+0}");
        }
        // Not analytic: G still exists, but it is no longer harmonic, so matter lies outside the set as well.
        foreach (var (name, ship) in new[] { ("Burning Ship", true), ("Tricorn", false) })
        {
            double G(double x, double y)
            {
                double zr = x, zi = y, w = 1;
                for (int n = 0; n < 500; n++) { double m = zr * zr + zi * zi; if (m > 1e24) return 0.5 * w * Math.Log(m); double t = zr * zr - zi * zi + x; zi = (ship ? 2 * Math.Abs(zr * zi) : -2 * zr * zi) + y; zr = t; w *= 0.5; }
                return 0;
            }
            foreach (int n in new[] { 1000, 2000 })
            {
                double h = 6.0 / n, plus = 0, minus = 0; object gate = new();
                Parallel.For(0, n, () => (0.0, 0.0), (j, _, t) =>
                {
                    for (int i = 0; i < n; i++)
                    {
                        double x = -3.25 + (i + 0.5) * h, y = -3 + (j + 0.5) * h, g = G(x, y), l = G(x + h, y) + G(x - h, y) + G(x, y + h) + G(x, y - h) - 4 * g;
                        bool near = g == 0 || G(x + 3 * h, y) == 0 || G(x - 3 * h, y) == 0 || G(x, y + 3 * h) == 0 || G(x, y - 3 * h) == 0;
                        if (near) continue;
                        if (l > 0) t.Item1 += l / (2 * Math.PI); else t.Item2 += l / (2 * Math.PI);
                    }
                    return t;
                }, t => { lock (gate) { plus += t.Item1; minus += t.Item2; } });
                Console.WriteLine($"  {name}, {n}^2 grid: mass well outside the set {plus:0.000} positive, {minus:0.000} negative (total mass 1)");
            }
        }
    }
}
