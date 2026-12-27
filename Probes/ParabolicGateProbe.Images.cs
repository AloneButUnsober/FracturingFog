// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using FracturingFog.Abstractions.Animation;
using FracturingFog.Parabolic;

namespace FracturingFog;

internal static partial class ParabolicGateProbe
{
    private const int MaxGates = 40;

    private static GateEscape[] Engine(MultibrotCusp cusp, ParabolicGate gate, Complex period, int side, double half, Complex centre = default, int gates = MaxGates)
    {
        var map = new GateEscape[side * side];
        Parallel.For(0, side, j =>
        {
            for (int i = 0; i < side; i++)
                map[j * side + i] = LavaursEscape.At(cusp, gate, centre + new Complex(half * (2 * (i + 0.5) / side - 1), half * (1 - 2 * (j + 0.5) / side)), period, gates);
        });
        return map;
    }

    private static GateEscape[] Plain(int degree, Complex c, int side, double half, long steps)
    {
        var map = new GateEscape[side * side];
        Parallel.For(0, side, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, j =>
        {
            for (int i = 0; i < side; i++)
                map[j * side + i] = LavaursEscape.Direct(degree, c, new Complex(half * (2 * (i + 0.5) / side - 1), half * (1 - 2 * (j + 0.5) / side)), steps);
        });
        return map;
    }

    /// <summary>Whole pictures: the number of steps to escape that the engine predicts, against plain iteration.</summary>
    private static void Counts()
    {
        const int side = 161, passes = 6;
        Console.WriteLine($"Escape counts, {side} x {side} pixels, {passes} passes through the gate: engine against plain z^d + c");
        foreach (int d in new[] { 2, 3, 4 })
        {
            var cusp = new MultibrotCusp(d);
            var gate = new ParabolicGate(cusp.Germ);
            foreach (bool outward in new[] { false, true })
            {
                double before = 0;
                foreach (double eps in new[] { 0.008, 0.004, 0.002 })
                {
                    Complex c = outward ? cusp.C * (1 + eps * eps) : cusp.Boundary(eps / Math.PI);
                    Complex period = cusp.GatePeriod(c);
                    long most = (long)(passes * period.Real);
                    GateEscape[] a = Engine(cusp, gate, period, side, 1.3), b = Plain(d, c, side, 1.3, most);
                    int inside = 0, same = 0, late = 0, lateSame = 0; var gap = new List<double>();
                    for (int i = 0; i < a.Length; i++)
                    {
                        bool ea = a[i].Escaped && a[i].Steps < most, eb = b[i].Escaped;
                        if (ea == eb) inside++;
                        if (ea == eb && (!ea || a[i].Steps == b[i].Steps)) same++;
                        if (!eb || b[i].Steps < period.Real / 2) continue;     // has been through the gate
                        late++;
                        if (ea && a[i].Steps == b[i].Steps) lateSame++;
                        gap.Add(ea ? Math.Abs(a[i].Smooth - b[i].Smooth) : 1e9);
                    }
                    gap.Sort();
                    double share = 100.0 * inside / a.Length;
                    Console.WriteLine($"  d = {d} {(outward ? "outward " : "boundary")} eps {eps}: P = {period.Real:F1} {period.Imaginary:+0.000;-0.000}i, in/out {share:F2} %, same count {100.0 * same / a.Length:F2} %; " +
                                      $"{late} pixels went through: same count {100.0 * lateSame / Math.Max(1, late):F1} %, median gap {(gap.Count > 0 ? gap[gap.Count / 2] : 0):E1} steps");
                    if (eps < 0.003) Expect(share > 97.5 && share > before - 0.3, $"in/out {share:F2} % at eps = {eps}");
                    before = share;
                }
            }
        }
    }

    private static void Cost()
    {
        Console.WriteLine("Cost of one Lavaurs map, one thread");
        foreach (int d in new[] { 2, 3, 5 })
        {
            var cusp = new MultibrotCusp(d);
            var gate = new ParabolicGate(cusp.Germ);
            Complex[] w = Basin(cusp, gate, 61).Select(cusp.ToGerm).ToArray();
            var alpha = new Complex(0.3, Math.PI * MultibrotCusp.Residue(d));
            Complex sink = 0; double best = 1e9;
            for (int run = 0; run < 30; run++)
            {
                long t = Stopwatch.GetTimestamp();
                for (int k = 0; k < 10; k++) foreach (Complex x in w) sink += gate.Lavaurs(x, alpha);
                best = Math.Min(best, Stopwatch.GetElapsedTime(t).TotalMicroseconds / (10 * w.Length));
            }
            Console.WriteLine($"  d = {d}: {best:F2} us ({w.Length} points{(sink.Real == 1 ? "!" : "")})");
        }
        {
            var cusp = new MultibrotCusp(2);
            var gate = new ParabolicGate(cusp.Germ);
            Complex[] z = Basin(cusp, gate, 7, 0.6).ToArray();
            var shipped = new LavaursEngine();
            long t = Stopwatch.GetTimestamp();
            foreach (Complex x in z) shipped.TryGAlpha(x, 0.3, out _);
            Console.WriteLine($"  shipped LavaursEngine, d = 2: {Stopwatch.GetElapsedTime(t).TotalMilliseconds / z.Length:F2} ms");
        }
        foreach (int d in new[] { 2, 3 })
        {
            // how much of a picture depends on the two limits: gates per orbit and steps per orbit
            var cusp = new MultibrotCusp(d);
            var gate = new ParabolicGate(cusp.Germ);
            foreach (double part in new[] { 1.0, 0.8 })
            {
                var period = new Complex(0.35, -part * Math.PI * MultibrotCusp.Residue(d));
                GateEscape[] a = Engine(cusp, gate, period, 256, 1.2, gates: 20), b = Engine(cusp, gate, period, 256, 1.2), e = Engine(cusp, gate, period, 256, 1.2, gates: 400);
                double Share(Func<int, bool> f) => 100.0 * Enumerable.Range(0, a.Length).Count(f) / a.Length;
                Console.WriteLine($"  d = {d}, Im alpha = {part} pi beta: in/out changes for {Share(i => a[i].Escaped != b[i].Escaped):F2} % of the pixels from 20 to 40 gates, " +
                                  $"{Share(i => b[i].Escaped != e[i].Escaped):F2} % from 40 to 400; no answer after 20000 steps: {Share(i => b[i].Work >= 20000):F3} %");
            }
        }
        foreach (int d in new[] { 2, 3 })
        {
            var cusp = new MultibrotCusp(d);
            var gate = new ParabolicGate(cusp.Germ);
            Complex c = cusp.Boundary(0.001), period = cusp.GatePeriod(c);
            Engine(cusp, gate, period, 200, 1.3); Plain(d, c, 60, 1.3, 1000);
            long t = Stopwatch.GetTimestamp();
            GateEscape[] a = Engine(cusp, gate, period, 512, 1.3);
            double engine = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            t = Stopwatch.GetTimestamp();
            Plain(d, c, 256, 1.3, (long)(MaxGates * period.Real));
            double plain = Stopwatch.GetElapsedTime(t).TotalMilliseconds * 4;
            Console.WriteLine($"  512 x 512, d = {d}, up to {MaxGates} gates, all threads: engine {engine:F0} ms ({a.Average(p => p.Work):F0} steps a pixel), " +
                              $"plain iteration at P = {period.Real:F0}: {plain:F0} ms (from 256 x 256)");
        }
    }

    // ---- the plane of alpha: does the critical orbit get away? ----

    /// <summary>The parameter whose gate takes P steps: P(c) turned round by Newton's method from c ≈ c* + (π/P)²/a.</summary>
    private static Complex FromPeriod(MultibrotCusp cusp, Complex period)
    {
        Complex x = Math.PI / period;                             // c = c* + x² / a, and P·x → π
        for (int i = 0; i < 6; i++)
            x *= cusp.GatePeriod(cusp.C + x * x / cusp.Germ.A) / period;
        return cusp.C + x * x / cusp.Germ.A;
    }

    private static GateEscape[] Phases(MultibrotCusp cusp, ParabolicGate gate, Complex corner, double pixel, int w, int h, double passes)
    {
        var map = new GateEscape[w * h];
        Parallel.For(0, h, j =>
        {
            for (int i = 0; i < w; i++)
            {
                Complex period = corner + new Complex(-(i + 0.5) * pixel, (j + 0.5) * pixel);      // alpha = -P grows to the right and up
                map[j * w + i] = LavaursEscape.At(cusp, gate, 0, period, (int)passes);
            }
        });
        return map;
    }

    private static void Plane()
    {
        const int w = 240, h = 200; const double pixel = 0.01, passes = 8;
        Console.WriteLine($"The plane of alpha against the Multibrot set itself next to its cusp, {w} x {h}, {passes} passes");
        foreach (int d in new[] { 2, 3 })
        {
            var cusp = new MultibrotCusp(d);
            var gate = new ParabolicGate(cusp.Germ);
            foreach (double re in new[] { 400.0, 1600.0 })
            {
                var corner = new Complex(re, -Math.PI * MultibrotCusp.Residue(d) - 0.4);   // the boundary of the main component runs through it
                GateEscape[] a = Phases(cusp, gate, corner, pixel, w, h, 1000);
                int same = 0, inside = 0, set = 0; double round = 0;
                long most = (long)(passes * re);
                object gate2 = new();
                Parallel.For(0, h, j =>
                {
                    int s = 0, n = 0, t = 0; double worst = 0;
                    for (int i = 0; i < w; i++)
                    {
                        Complex period = corner + new Complex(-(i + 0.5) * pixel, (j + 0.5) * pixel), c = FromPeriod(cusp, period);
                        worst = Math.Max(worst, (cusp.GatePeriod(c) - period).Magnitude);
                        GateEscape b = LavaursEscape.Direct(d, c, 0, most), e = a[j * w + i];
                        bool ea = e.Escaped && e.Steps < most, eb = b.Escaped;
                        if (ea == eb) n++;
                        if (ea == eb && (!ea || Math.Abs(e.Smooth - b.Smooth) < 0.5)) s++;
                        if (!eb) t++;
                    }
                    lock (gate2) { same += s; inside += n; set += t; round = Math.Max(round, worst); }
                });
                double total = w * h / 100.0;
                Console.WriteLine($"  d = {d}, P = {re:F0} (|c - c*| = {(FromPeriod(cusp, corner) - cusp.C).Magnitude:E1}): in/out {inside / total:F2} %, count within half a step {same / total:F2} %, {set / total:F1} % in the set; P(c) round trip {round:E1}");
                if (re > 1000) Expect(inside / total > 98 && set / total is > 10 and < 90 && round < 1e-6, $"d = {d}: the plane of alpha is the limit of the Multibrot set at the cusp");
            }
        }
    }

    // ---- pictures ----

    private static string s_folder = "";

    /// <summary>Blue, white, yellow, brown: no red against green.</summary>
    private static readonly (double R, double G, double B)[] Wheel = [(0.03, 0.06, 0.25), (0.10, 0.35, 0.80), (0.85, 0.93, 1.0), (1.0, 0.80, 0.10), (0.45, 0.22, 0.02)];

    private static (double R, double G, double B) Colour(in GateEscape e, double period)
    {
        if (!e.Escaped) return (0, 0, 0);
        double x = 1.5 * Math.Asinh(0.5 * (e.Smooth - e.Gates * period)) + 0.8 * e.Gates + 2;
        x -= 5 * Math.Floor(x / 5);
        int k = (int)x % 5; double t = x - Math.Floor(x); t = t * t * (3 - 2 * t);
        var (a, b) = (Wheel[k], Wheel[(k + 1) % 5]);
        double dim = e.Gates == 0 ? 0.45 : 1;
        return (dim * (a.R + t * (b.R - a.R)), dim * (a.G + t * (b.G - a.G)), dim * (a.B + t * (b.B - a.B)));
    }

    private static void Save(string name, GateEscape[] map, int w, int h, int over, double period)
    {
        var px = new uint[w * h / (over * over)];
        int width = w / over;
        for (int j = 0; j < h / over; j++)
            for (int i = 0; i < width; i++)
            {
                double r = 0, g = 0, b = 0;
                for (int v = 0; v < over; v++)
                    for (int u = 0; u < over; u++)
                    {
                        var c = Colour(map[(j * over + v) * w + i * over + u], period);
                        r += c.R * c.R; g += c.G * c.G; b += c.B * c.B;
                    }
                uint To(double x) => (uint)Math.Clamp(255 * Math.Sqrt(x / (over * over)) + 0.5, 0, 255);
                px[j * width + i] = 0xFF000000 | To(r) << 16 | To(g) << 8 | To(b);
            }
        Imaging.ParallelPngWriter.Write(Path.Combine(s_folder, name + ".png"), px, width, h / over);
    }

    private static void View()
    {
        s_folder = Path.Combine(Path.GetTempPath(), "ff-parabolicgate");
        Directory.CreateDirectory(s_folder);
        const int side = 480, over = 3;
        foreach (int d in new[] { 2, 3, 4, 5 })
        {
            var cusp = new MultibrotCusp(d);
            var gate = new ParabolicGate(cusp.Germ);
            double edge = Math.PI * MultibrotCusp.Residue(d), half = d == 2 ? 1.05 : 1.2;
            Save($"set-d{d}", Engine(cusp, gate, new Complex(0.35, -edge), side * over, half), side * over, side * over, over, 0.35);
        }
        {
            // the same view twice: the engine, and z^3 + c iterated with a c next to the cusp
            var cusp = new MultibrotCusp(3);
            var gate = new ParabolicGate(cusp.Germ);
            Complex c = cusp.Boundary(1 / 600.35), period = cusp.GatePeriod(c);
            // FF samples the corner of a pixel and draws Im downwards: half a pixel off, and the file has to be turned over
            Save("one-sample", Engine(cusp, gate, period, side, 1.2, new Complex(-1.2 / side, -1.2 / side), 12), side, side, 1, period.Real);
            Console.WriteLine($"The same view from FF itself: --batch --fractal UserEquation --equation-source \"z^3 + ({c.Real:R} + {c.Imaginary:R}*i)\" --param UserEquationSeed=c " +
                              $"--x 0 --y 0 --zoom {3.5 / 2.4:R} --width {side} --height {side} --iter {(long)(12 * period.Real)}");
            Save("pair-engine", Engine(cusp, gate, period, side * over, 1.2, gates: 12), side * over, side * over, over, period.Real);
            GateEscape[] plain = Plain(3, c, side * over, 1.2, (long)(12 * period.Real));
            for (int i = 0; i < plain.Length; i++)
                if (plain[i].Escaped) plain[i] = plain[i] with { Gates = (int)Math.Floor((plain[i].Smooth + 13) / period.Real) };
            Save("pair-plain", plain, side * over, side * over, over, period.Real);
            int k = 0;
            foreach (double re in new[] { 0.0, 0.2, 0.4, 0.6, 0.8 })
                Save($"phase-re{k++}", Engine(cusp, gate, new Complex(1 - re, -2 * Math.PI / 3), 300 * over, 1.2), 300 * over, 300 * over, over, 1 - re);
            k = 0;
            foreach (double im in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
                Save($"phase-im{k++}", Engine(cusp, gate, new Complex(0.35, -im * 2 * Math.PI / 3), 300 * over, 1.2), 300 * over, 300 * over, over, 0.35);
        }
        foreach (int d in new[] { 2, 3 })
        {
            var cusp = new MultibrotCusp(d);
            const int w = 960 * over, h = 480 * over;
            Save($"plane-d{d}", Phases(cusp, new ParabolicGate(cusp.Germ), new Complex(1.0, -Math.PI * MultibrotCusp.Residue(d) - 0.5), 4.0 / w, w, h, 60), w, h, over, 0);
        }
        Console.WriteLine($"Pictures: {s_folder}");
    }
}
