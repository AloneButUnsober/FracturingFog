// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2378: free energy against smooth colouring, the weighted orbit sum as a colour map in the shipped calculator, the quantum time path, and the pictures.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

using FracturingFog.Interefaces;
using FracturingFog.Potts;
using FracturingFog.ViewState;

namespace FracturingFog;

internal static partial class PottsMagnetProbe
{
    private readonly record struct Pixel(Phase Phase, double Steps, double LnZ, double Share);

    /// <summary>A square of the temperature plane (fixed q, y = pixel) or of the q plane (fixed y, q = pixel).</summary>
    private static Pixel[] Field(int w, PottsLattice l, Complex centre, double half, double? q, double y0 = 0)
    {
        var f = new Pixel[w * w];
        Parallel.For(0, w, j =>
        {
            for (int i = 0; i < w; i++)
            {
                var p = centre + new Complex(half * (2 * (i + 0.5) / w - 1), half * (1 - 2 * (j + 0.5) / w));
                Complex y = q.HasValue ? p : y0, states = q ?? p; var b = l.Evaluate(y, states);
                f[j * w + i] = new(l.Fate(y, states, 300).Phase, Smooth(l, y, states), b.LnZ, (q.HasValue ? b.Energy : b.DLnZdQ).Magnitude);
            }
        });
        return f;
    }

    /// <summary>The usual smooth count: steps to |y| = 1e8 or to 1e-4 from 1. Far out every step squares y; near 1 it raises the distance to the power
    /// Series. The fraction is log-log either way, and 1e-4 leaves the last distance well above rounding.</summary>
    private static double Smooth(PottsLattice l, Complex y, Complex q)
    {
        for (int n = 0; n < 300; n++)
        {
            double a = y.Magnitude, d = Math.Max((y - 1).Magnitude, 1e-300);
            if (a >= 1e8) return n - Math.Log(Math.Log(a) / Math.Log(1e8)) / Math.Log(2);
            if (d <= 1e-4) return n - Math.Log(Math.Log(d) / Math.Log(1e-4)) / Math.Log(l.Series);
            y = l.Step(y, q);
        }
        return 300;
    }

    private static double Spearman(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        static double[] Ranks(IReadOnlyList<double> v)
        {
            var o = Enumerable.Range(0, v.Count).OrderBy(i => v[i]).ToArray(); var r = new double[v.Count];
            for (int i = 0; i < o.Length;) { int k = i; while (k < o.Length && v[o[k]] == v[o[i]]) k++; for (int m = i; m < k; m++) r[o[m]] = (i + k - 1) / 2.0; i = k; }
            return r;
        }
        double[] x = Ranks(a), y = Ranks(b); double mean = (x.Length - 1) / 2.0, xy = 0, xx = 0, yy = 0;
        for (int i = 0; i < x.Length; i++) { xy += (x[i] - mean) * (y[i] - mean); xx += (x[i] - mean) * (x[i] - mean); yy += (y[i] - mean) * (y[i] - mean); }
        return xy / Math.Sqrt(xx * yy);
    }

    private static readonly (string Name, PottsLattice L, Complex Centre, double Half, double? Q)[] Views =
    [
        ("temperature plane, q = 3", PottsLattice.Magnet1, new(0, 0), 5, 3), ("temperature plane, q = 2", PottsLattice.Magnet1, new(0, 0), 5, 2),
        ("q plane, zero temperature", PottsLattice.Magnet1, new(1.25, 0), 2.25, null), ("Magnet 2 temperature plane, q = 3", PottsLattice.Magnet2, new(0, 0), 11, 3),
        ("Magnet 2 q plane, zero temperature", PottsLattice.Magnet2, new(1.5, 0), 2.6, null),
    ];

    private static void Energy()
    {
        Console.WriteLine("Free energy and its slope against the smooth count (rank correlation: 1 or -1 = the same picture with another scale)");
        const int w = 360; double strongest = 0;
        foreach (var v in Views)
        {
            var f = Field(w, v.L, v.Centre, v.Half, v.Q); var line = new StringBuilder($"  {v.Name}:");
            foreach (var phase in new[] { Phase.Disordered, Phase.Ordered })
            {
                var p = f.Where(x => x.Phase == phase && double.IsFinite(x.LnZ) && double.IsFinite(x.Share)).ToArray(); if (p.Length < 500) continue;
                double a = Spearman([.. p.Select(x => x.Steps)], [.. p.Select(x => x.LnZ)]), b = Spearman([.. p.Select(x => x.Steps)], [.. p.Select(x => x.Share)]);
                if (v.L.Series == 2) strongest = Math.Max(strongest, Math.Abs(b));
                line.Append($" {phase} ({100.0 * p.Length / f.Length:f0}%) ln Z {a:f2}, slope {b:f2};");
            }
            Console.WriteLine(line);
        }
        Console.WriteLine($"  strongest correlation of the slope on Magnet 1: {strongest:f2}");
    }

    // ── The weighted orbit sum as an ordinary orbit-aware colour map ──

    /// <summary>Free energy per bond, by the hook FF already has. The pixel "colour" is the float itself, so the check compares numbers.</summary>
    private sealed class FreeEnergyMap(PottsLattice lattice, double q) : IOrbitAwareColorMap
    {
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; }
        public int Map(float smooth, float distance, int iterations) => BitConverter.SingleToInt32Bits(float.NaN);
        public void InitOrbit(out OrbitAccumulator acc) => acc = default;

        private double Term(Complex z) => 2 * Math.Log((lattice.Series == 2 ? 2 * z + q - 2 : 3 * z * z + 3 * (q - 2) * z + q * q - 3 * q + 3).Magnitude);

        // The User Equation calls from iterate 1 on; iterate 0 is the seed, here the pixel itself.
        public void Sample(ref OrbitAccumulator acc, double zr, double zi, double cr, double ci, int iter)
        {
            if (iter == 1) acc.ExpSum = Term(new(cr, ci)) / lattice.Bonds;
            acc.ExpSum += Term(new(zr, zi)) * Math.Pow(lattice.Bonds, -(iter + 1)); acc.ExpCount = iter; acc.PrevZr = zr; acc.PrevZi = zi;
        }

        public int MapWithOrbit(float smooth, float distance, int iterations, float nx, float ny, in OrbitAccumulator acc)
        {
            // The rest of the sum in closed form: ln|z| in the ordered phase, ln q per free spin in the other.
            var z = lattice.Step(new(acc.PrevZr, acc.PrevZi), q); double sum = acc.ExpSum, weight = Math.Pow(lattice.Bonds, -(acc.ExpCount + 1));
            sum += weight * (z.Magnitude > 10 ? Math.Log(z.Magnitude) : Math.Log(q) * 2 * (lattice.Series - 1) / (lattice.Bonds - 1) + (z - 1).Real / q);
            return BitConverter.SingleToInt32Bits((float)sum);
        }
    }

    private static void Channel()
    {
        Console.WriteLine("The same sum by an orbit-aware colour map inside the shipped User Equation calculator");
        const int w = 240; const double zoom = 0.35; double pitch = ViewCamera.PixelPitch(w, w, zoom);
        foreach (var (series, q) in new[] { (2, 3.0), (3, 3.0) })
            foreach (bool stop in new[] { true, false })
            {
                var l = new PottsLattice(series); var map = new FreeEnergyMap(l, q);
                var c = Temperature(w, w, 0.4, 0.013, zoom, q, series, map, 200, stop);
                int[] filled = new int[2], all = new int[2]; double worst = 0;
                for (int j = 0; j < w; j++)
                    for (int i = 0; i < w; i++)
                    {
                        Complex y = new(0.4 + (i - w / 2) * pitch, 0.013 + (j - w / 2) * pitch); var p = l.Fate(y, q, 300).Phase; if (p == Phase.None) continue;
                        int k = p == Phase.Ordered ? 1 : 0; all[k]++; float v = BitConverter.Int32BitsToSingle(unchecked((int)c.ColorBuffer[j * w + i]));
                        // One step can jump past the escape radius: then the hook saw nothing.
                        double want = l.Evaluate(y, q).LnZ, off = Math.Abs(v - want); if (off < 1e-3) { filled[k]++; worst = Math.Max(worst, off); }
                    }
                Console.WriteLine($"  Magnet {series - 1}, stop at 1 {(stop ? "on " : "off")}: right free energy at {100.0 * filled[0] / all[0]:f1}% of the disordered and {100.0 * filled[1] / all[1]:f1}% of the ordered pixels (worst of those {worst:e1})");
            }
    }

    // ── Quantum time: y = exp(i t) ──

    private static void Quench()
    {
        Console.WriteLine("Quantum time, y = exp(i t) with t = J time / hbar; rate = ln|Z(1)| - ln|Z(y)| per bond");
        const int n = 1 << 18;
        foreach (var (l, q) in new[] { (PottsLattice.Magnet1, 2.0), (PottsLattice.Magnet1, 3), (PottsLattice.Magnet1, 4), (PottsLattice.Magnet2, 2), (PottsLattice.Magnet2, 3) })
        {
            Complex At(double t) => Complex.FromPolarCoordinates(1, t);
            var phase = new Phase[n + 1]; Parallel.For(0, n + 1, i => phase[i] = l.Fate(At(Math.PI * (i + 0.5) / (n + 1)), q, 400).Phase);
            double ordered = phase.Count(p => p == Phase.Ordered) / (n + 1.0), rate0 = l.Evaluate(1, q).LnZ; var jumps = new List<(double T, double[] Kink)>();
            for (int i = 1; i <= n; i++)
                if (phase[i] != phase[i - 1])
                {
                    double a = Math.PI * (i - 0.5) / (n + 1), b = Math.PI * (i + 0.5) / (n + 1); var from = phase[i - 1];
                    for (int k = 0; k < 44; k++) { double m = (a + b) / 2; if (l.Fate(At(m), q, 600).Phase == from) a = m; else b = m; }
                    jumps.Add((a, [Kink(l, q, a, 1e-5), Kink(l, q, a, 1e-7), Kink(l, q, a, 1e-9)]));
                }
            double peak = 0, at = 0; for (int i = 0; i <= 20000; i++) { double t = Math.PI * i / 20000, r = rate0 - l.Evaluate(At(t), q).LnZ; if (r > peak) (peak, at) = (r, t); }
            Console.WriteLine($"  Magnet {l.Series - 1}, q = {q}: {jumps.Count} changes of phase up to t = pi on {n} points, {100 * ordered:f2}% ordered; highest rate {peak:f4} at t = {at:f4}");
            // The changes pile up at 2 pi/3 for q = 3, and the break of slope at that point reaches them: leave out 3e-3 around it.
            var apart = jumps.Where(x => Math.Abs(x.T - 2 * Math.PI / 3) > 3e-3).ToArray();
            if (jumps.Count > 0) Console.WriteLine($"    first change {jumps[0].T:f6}; {apart.Length} changes away from 2 pi/3, the largest break of slope there {string.Join(", ", new[] { 0, 1, 2 }.Select(k => $"{apart.Select(x => Math.Abs(x.Kink[k])).DefaultIfEmpty().Max():e1}"))} read 1e-5, 1e-7, 1e-9 away");
            if (l.Series == 2 && q == 3)
            {
                double t0 = 2 * Math.PI / 3, r0 = l.Evaluate(At(t0), q).LnZ; var left = new List<double>(); var right = new List<double>();
                for (int k = 0; k <= 72; k++) { double h = 1e-3 * Math.Pow(64, -k / 24.0); left.Add((l.Evaluate(At(t0 - h), q).LnZ - r0) / h); right.Add((r0 - l.Evaluate(At(t0 + h), q).LnZ) / h); }
                Console.WriteLine($"    at 2 pi/3 the rate rises with slope {left.Min():f4} to {left.Max():f4} and falls with {right.Min():f4} to {right.Max():f4}, over distances 1e-3 to 4e-9; the same again after a factor 64 to {Math.Max(Math.Abs(left[^1] - left[^25]), Math.Abs(right[^1] - right[^25])):e1}");
                Expect(left.Min() > 0.1 && right.Max() < -0.1 && Math.Abs(at - t0) < 2e-4, "q = 3: the rate peaks at t = 2 pi/3 with a break of slope, the first-order transition of Bhattacharjee 2024");
            }
            if (l.Series == 2 && q == 2) Expect(jumps.Count > 0 && Math.Abs(jumps[0].T - Math.Acos(1 / Math.Sqrt(l.Critical(2).Y))) < 1e-9, $"q = 2: first change where cos^2 t = 1 / (ordering point), t = {Math.Acos(1 / Math.Sqrt(l.Critical(2).Y)):f6}");
        }
    }

    /// <summary>Slope of the rate just after t minus the slope just before, each read between h and 2h away.</summary>
    private static double Kink(PottsLattice l, double q, double t, double h)
    {
        double F(double s) => -l.Evaluate(Complex.FromPolarCoordinates(1, t + s), q).LnZ;
        return (F(2 * h) - F(h)) / h - (F(-h) - F(-2 * h)) / h;
    }

    // ── Pictures ──

    private static string OutputFile(string name) => Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ff-potts")).FullName, name);

    private static uint Pack((double R, double G, double B) c, double light)
    {
        static uint U(double x) => (uint)Math.Clamp((int)(x * 255 + 0.5), 0, 255);
        return 0xFF000000u | U(c.R * light) << 16 | U(c.G * light) << 8 | U(c.B * light);
    }

    // Blue = disordered, amber = ordered, grey = neither. Lightness carries the number, so nothing depends on red against green.
    private static uint Tint(Phase p, double light) => Pack(p switch { Phase.Disordered => (0.40, 0.70, 1.00), Phase.Ordered => (1.00, 0.72, 0.20), _ => (0.55, 0.55, 0.55) }, 0.12 + 0.88 * Math.Clamp(light, 0, 1));

    private static uint[] Panel(Pixel[] f, int w, Func<Pixel, double> value)
    {
        // Two samples a side per picture pixel; each phase spread over its own 1st to 99th percentile.
        var range = new Dictionary<Phase, (double Lo, double Hi)>();
        foreach (var g in f.GroupBy(x => x.Phase)) { var v = g.Select(value).Where(double.IsFinite).Order().ToArray(); range[g.Key] = v.Length == 0 ? (0, 1) : (v[v.Length / 100], v[v.Length * 99 / 100]); }
        int half = w / 2; var px = new uint[half * half];
        for (int j = 0; j < half; j++)
            for (int i = 0; i < half; i++)
            {
                uint r = 0, gr = 0, b = 0;
                for (int s = 0; s < 4; s++)
                {
                    var p = f[(2 * j + (s >> 1)) * w + 2 * i + (s & 1)]; var (lo, hi) = range[p.Phase]; double t = p.Phase == Phase.None ? 0.3 : (value(p) - lo) / Math.Max(hi - lo, 1e-12);
                    uint c = Tint(p.Phase, double.IsFinite(t) ? t : 1); r += c >> 16 & 255; gr += c >> 8 & 255; b += c & 255;
                }
                px[j * half + i] = 0xFF000000u | (r + 2) / 4 << 16 | (gr + 2) / 4 << 8 | (b + 2) / 4;
            }
        return px;
    }

    private static void Images()
    {
        const int w = 1080, half = w / 2, gap = 8; int n = 0;
        foreach (var v in Views)
        {
            var f = Field(w, v.L, v.Centre, v.Half, v.Q);
            uint[][] panels = [Panel(f, w, p => -p.Steps), Panel(f, w, p => p.LnZ), Panel(f, w, p => Math.Log(p.Share))];
            int width = 3 * (half + gap) - gap; var px = Enumerable.Repeat(0xFFFFFFFFu, width * half).ToArray();
            for (int p = 0; p < 3; p++) for (int j = 0; j < half; j++) Array.Copy(panels[p], j * half, px, j * width + p * (half + gap), half);
            string file = OutputFile($"view{++n}.png"); Imaging.ParallelPngWriter.Write(file, px, width, half); Console.WriteLine($"  {file}: {v.Name} (steps, ln Z, slope)");
        }
        var csv = new StringBuilder("t,q2,q3,q4,phase2,phase3,phase4\n");
        for (int i = 0; i <= 6000; i++)
        {
            double t = Math.PI * i / 6000; var y = Complex.FromPolarCoordinates(1, t); var l = PottsLattice.Magnet1;
            csv.Append($"{t:f6}"); foreach (double q in new[] { 2.0, 3, 4 }) csv.Append($",{l.Evaluate(1, q).LnZ - l.Evaluate(y, q).LnZ:f8}");
            foreach (double q in new[] { 2.0, 3, 4 }) csv.Append($",{(int)l.Fate(y, q, 400).Phase}"); csv.Append('\n');
        }
        File.WriteAllText(OutputFile("quench.csv"), csv.ToString());
    }
}
