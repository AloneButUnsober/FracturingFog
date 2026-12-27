// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2132 (spike): --spectralbuddhaprobe [checks|siegel|periods|noise|cost|range|gpu|view]... The Buddhabrot with a phase per visit
// (SpectralBuddhabrot.cs). Default: checks (a few seconds). Pictures go to %TEMP%/ff-spectralbuddha.
// Report: Docs/Technical/Spectral-Buddhabrot-Spike.md.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using FracturingFog.Rendering;
using FracturingFog.Spectral;

namespace FracturingFog;

internal static class SpectralBuddhabrotProbe
{
    private static bool s_failed;
    private static readonly double Golden = (Math.Sqrt(5) - 1) / 2;

    public static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var words = args.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (words.Count == 0) words = ["checks"];
        if (words.Contains("checks")) Checks();
        if (words.Contains("siegel") || words.Contains("checks")) Siegel();
        if (words.Contains("periods") || words.Contains("checks")) Periods();
        if (words.Contains("noise")) Noise();
        if (words.Contains("cost")) Cost();
        if (words.Contains("range")) Range();
        if (words.Contains("gpu") && !SpectralGpu.Run((w, h, n, m, hd) => Frame(w, h, n, m, hd: hd))) s_failed = true;
        if (words.Contains("view")) View();
        return s_failed ? 1 : 0;
    }

    private static void Expect(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        s_failed |= !ok;
    }

    /// <summary>A frame as BuddhaFamilyCalculator sets it up.</summary>
    private static GpuBuddhaBatch Frame(int w, int h, int samples, int maxOrbit, bool inSet = false, bool hd = false,
                                        double zoom = 1, double x = -0.5, double y = 0, uint seed = 12345, int minIter = 12, int batch = 0) =>
        new(w, h, 3.5 / Math.Max(w, h) / zoom, x, y, maxOrbit, inSet, hd, 20, 200, seed, batch, samples, minIter);

    private static int Pixel(in GpuBuddhaBatch b, Complex z)
    {
        double x = Math.Floor((z.Real - b.MidX) / b.Scale + b.Width * 0.5), y = Math.Floor((z.Imaginary - b.MidY) / b.Scale + b.Height * 0.5);
        return x >= 0 && y >= 0 && x < b.Width && y < b.Height ? (int)y * b.Width + (int)x : -1;
    }

    private static void Checks()
    {
        Console.WriteLine("w = 0 against BuddhaUniformSampler, bit for bit");
        foreach (bool inSet in new[] { false, true })
            foreach (bool hd in new[] { false, true })
            {
                var b = Frame(320, 240, 200_000, 2000, inSet, hd);
                int n = b.Width * b.Height;
                uint[] r = new uint[n], g = new uint[n], bl = new uint[n];
                BuddhaUniformSampler.Run(b, r, g, bl);
                var s = new FixedSink(n, 0.0);
                SpectralSampler.Parallel(b, s);
                int hits = 0, re = 0, im = 0; long total = 0;
                for (int i = 0; i < n; i++)
                {
                    uint plain = r[i] + g[i] + bl[i]; total += plain;
                    if (s.Hits[i] != plain) hits++;
                    if (s.Re[0][i] != plain * PhaseWheel.Unit) re++;
                    if (s.Im[0][i] != 0) im++;
                }
                Expect(total > 0 && hits + re + im == 0, $"{(inSet ? "bounded " : "escaping")} {(hd ? "HD      " : "standard")}: {total} visits, pixels that differ: count {hits}, real part {re}, imaginary part {im}");
            }

        Console.WriteLine("three ways to the same sum");
        foreach (bool inSet in new[] { false, true })
            foreach (var (k, p) in new[] { (1, 3), (2, 5), (1, 7) })
            {
                var b = Frame(160, 120, 40_000, 2000, inSet);
                int n = b.Width * b.Height;
                var whole = new FixedSink(n, (double)k / p); var exact = new DoubleSink(n, (double)k / p); var mod = new ResidueSink(n, p);
                SpectralSampler.Parallel(b, whole); SpectralSampler.Parallel(b, mod); SpectralSampler.Run(b, exact, 0, b.Samples);
                double e1 = 0, e2 = 0;
                for (int i = 0; i < n; i++)
                {
                    if (whole.Hits[i] == 0) continue;
                    e1 = Math.Max(e1, Complex.Abs(mod.H(i, k) - exact.Sum[i]) / whole.Hits[i]);
                    e2 = Math.Max(e2, Complex.Abs(whole.H(0, i) - exact.Sum[i]) / whole.Hits[i]);
                }
                Expect(e1 < 1e-9 && e2 < 6e-3, $"{(inSet ? "bounded " : "escaping")} {k}/{p}: visits counted by n mod {p} against doubles {e1:0.0e+0}, whole numbers against doubles {e2:0.0e+0} of the visits");
            }
    }

    /// <summary>At w = 2 pi t the critical orbit of the main cardioid's boundary point with rotation number t runs along its Siegel
    /// curve, and H there should have the phase n w. True for orbits that start near that point; over the whole plane too few do.</summary>
    private static void Siegel()
    {
        Console.WriteLine("phase along the Siegel curve (first 400 points; chance 25 %)");
        double[] turns = [Golden, 1 - Golden, Math.Sqrt(2) - 1, 0.3];
        foreach (double half in new[] { 0, 0.1, 0.01, 0.001 })
            for (int k = 0; k < 3; k++)
            {
                var e = Complex.FromPolarCoordinates(1, 2 * Math.PI * turns[k]);
                var c = e / 2 - e * e / 4;
                var b = Frame(1024, 768, half == 0 ? 6_000_000 : 400_000, 2000, seed: 7);
                var s = new FixedSink(b.Width * b.Height, turns);
                SpectralSampler.Parallel(b, s, from: 1, half == 0 ? null : new SpectralSampler.Window(c.Real, c.Imaginary, half));
                string line = $"rotation number {turns[k]:0.0000}, c {(half == 0 ? "anywhere" : $"within {half}")}:";
                bool ok = true;
                foreach (int other in new[] { k, 3 })
                {
                    Complex z = 0, mean = 0; int used = 0, good = 0; double coh = 0;
                    for (int i = 1; i <= 400; i++)
                    {
                        z = z * z + c;
                        int px = Pixel(b, z);
                        if (px < 0 || s.Hits[px] < 20) continue;
                        var h = s.H(other, px);
                        double off = (h * Complex.FromPolarCoordinates(1, -2 * Math.PI * turns[other] * i)).Phase;
                        mean += Complex.FromPolarCoordinates(1, off); used++; coh += Complex.Abs(h) / s.Hits[px];
                        if (Math.Abs(off) < Math.PI / 4) good++;
                    }
                    line += $"  w/2pi {turns[other]:0.0000}: phase is n w within 1/8 turn at {100.0 * good / Math.Max(1, used):0} % of {used}, coherence {coh / Math.Max(1, used):0.00}";
                    if (other == k) ok = good > 0.9 * used && used > 200;
                }
                if (half is > 0 and <= 0.01) Expect(ok, line); else Console.WriteLine("       " + line);
            }
    }

    /// <summary>The centres of the components of exact period p: roots of the p-th iterate of 0 by Newton from a grid.</summary>
    private static List<Complex> Centres(int p)
    {
        var found = new List<Complex>();
        for (double x = -2; x <= 0.5; x += 0.01)
            for (double y = 0; y <= 1.2; y += 0.01)
            {
                Complex c = new(x, y);
                bool ok = false;
                for (int it = 0; it < 60; it++)
                {
                    Complex z = 0, d = 0;
                    for (int i = 0; i < p; i++) { d = 2 * z * d + 1; z = z * z + c; }
                    var step = z / d; c -= step;
                    if (Complex.Abs(step) < 1e-14) { ok = true; break; }
                }
                if (!ok || Complex.Abs(c) > 2.1 || found.Any(f => Complex.Abs(f - c) < 1e-8)) continue;
                Complex w = 0; int first = 0;
                for (int i = 1; i <= p && first == 0; i++) { w = w * w + c; if (Complex.Abs(w) < 1e-9) first = i; }
                if (first == p) found.Add(c);
            }
        return found;
    }

    /// <summary>Visits near a return: how many of a pixel's visits come back within a small distance after q steps, by the smallest q.
    /// Uses the orbit only, no phase: the outside check of the period map.</summary>
    private static double[] ReturnShare(in GpuBuddhaBatch b, int p, double near)
    {
        var batch = b; int n = b.Width * b.Height;
        var hit = new int[n]; var all = new int[n];
        System.Threading.Tasks.Parallel.For(0, 64, t =>
        {
            var rng = new Random(1000 + t); var o = new Complex[batch.MaxOrbit];
            for (int s = 0; s < batch.Samples / 64; s++)
            {
                var c = new Complex(-2.5 + 4 * rng.NextDouble(), -1.5 + 3 * rng.NextDouble());
                Complex z = 0; int len = 0;
                while (len < o.Length && z.Real * z.Real + z.Imaginary * z.Imaginary <= 4) { o[len++] = z; z = z * z + c; }
                if (len == o.Length || len < batch.MinIter) continue;
                for (int i = 1; i < len; i++)
                {
                    int px = Pixel(batch, o[i]); if (px < 0) continue;
                    int q = 0;
                    for (int j = 1; j <= 24 && i + j < len; j++)
                    {
                        double dx = o[i + j].Real - o[i].Real, dy = o[i + j].Imaginary - o[i].Imaginary;
                        if (dx * dx + dy * dy < near * near) { q = j; break; }
                    }
                    System.Threading.Interlocked.Increment(ref all[px]);
                    if (q > 0 && q % p == 0) System.Threading.Interlocked.Increment(ref hit[px]);
                }
            }
        });
        return Enumerable.Range(0, n).Select(i => all[i] < 30 ? double.NaN : (double)hit[i] / all[i]).ToArray();
    }

    private static double Coherence2(Complex h, double n) => n < 2 ? 0 : (h.Real * h.Real + h.Imaginary * h.Imaginary - n) / (n * (n - 1));

    private static void Periods()
    {
        Console.WriteLine("cycle points of the component centres: phase at point j against j k / p turns");
        int[] ps = [2, 3, 4, 5, 6];
        foreach (bool inSet in new[] { false, true })
        {
            var b = Frame(640, 480, inSet ? 1_000_000 : 8_000_000, 2000, inSet, seed: 3);
            var s = new FixedSink(b.Width * b.Height, [.. ps.Select(p => 1.0 / p)]);
            SpectralSampler.Parallel(b, s, from: 30);
            for (int a = 0; a < ps.Length; a++)
            {
                int p = ps[a], used = 0, good = 0, goodWrong = 0; double c2 = 0, c2Wrong = 0;
                int wrong = p == 5 ? 3 : 3;   // the frequency 1/5 has no business at periods 2, 3, 4, 6; 1/6 none at 5
                if (p == 5) wrong = 4;
                foreach (var c in Centres(p))
                {
                    Complex z = 0;
                    for (int j = 1; j <= p; j++)
                    {
                        z = z * z + c;
                        int px = Pixel(b, z);
                        if (px < 0 || s.Hits[px] < 20) continue;
                        used++;
                        var h = s.H(a, px); var hw = s.H(wrong, px);
                        if (Math.Abs((h * Complex.FromPolarCoordinates(1, -2 * Math.PI * j / p)).Phase) < Math.PI / 4) good++;
                        if (Math.Abs((hw * Complex.FromPolarCoordinates(1, -2 * Math.PI * j / ps[wrong])).Phase) < Math.PI / 4) goodWrong++;
                        c2 += Coherence2(h, s.Hits[px]); c2Wrong += Coherence2(hw, s.Hits[px]);
                    }
                }
                Expect(good > 0.6 * used, $"{(inSet ? "bounded " : "escaping")} period {p}: {used} points; at 1/{p} the phase fits at {100.0 * good / used:0} %, coherence squared {c2 / used:0.000}; at 1/{ps[wrong]} {100.0 * goodWrong / used:0} %, {c2Wrong / used:0.000}");
            }
        }

        Console.WriteLine("coherence against the share of visits that come back after a multiple of p steps (no phase used)");
        var f = Frame(320, 240, 6_000_000, 2000, seed: 4);
        var m = new FixedSink(f.Width * f.Height, [.. ps.Select(p => 1.0 / p)]);
        SpectralSampler.Parallel(f, m, from: 1);
        for (int a = 0; a < 3; a++)
        {
            string line = $"1/{ps[a]}:";
            double own = 0, best = 0;
            foreach (int p in new[] { 2, 3, 4 })
            {
                var share = ReturnShare(f with { Samples = 2_000_000 }, p, 0.05);
                var idx = Enumerable.Range(0, share.Length).Where(i => !double.IsNaN(share[i]) && m.Hits[i] >= 30).ToArray();
                double r = RankCorrelation(idx.Select(i => share[i]).ToArray(), idx.Select(i => Coherence2(m.H(a, i), m.Hits[i])).ToArray());
                var top = idx.OrderByDescending(i => Coherence2(m.H(a, i), m.Hits[i])).Take(idx.Length / 50).ToArray();
                line += $"  multiples of {p}: rank correlation {r:0.00}, share {top.Average(i => share[i]):0.00} in the brightest 2 % against {idx.Average(i => share[i]):0.00};";
                if (p == ps[a]) own = r; best = Math.Max(best, r);
            }
            Expect(own == best, line);
        }
    }

    private static double RankCorrelation(double[] a, double[] b)
    {
        static double[] Ranks(double[] v)
        {
            var o = Enumerable.Range(0, v.Length).OrderBy(i => v[i]).ToArray(); var r = new double[v.Length];
            for (int i = 0; i < o.Length;) { int j = i; while (j < o.Length && v[o[j]] == v[o[i]]) j++; for (int k = i; k < j; k++) r[o[k]] = (i + j - 1) / 2.0; i = j; }
            return r;
        }
        double[] x = Ranks(a), y = Ranks(b); double mx = x.Average(), my = y.Average(), xy = 0, xx = 0, yy = 0;
        for (int i = 0; i < x.Length; i++) { xy += (x[i] - mx) * (y[i] - my); xx += (x[i] - mx) * (x[i] - mx); yy += (y[i] - my) * (y[i] - my); }
        return xy / Math.Sqrt(xx * yy);
    }

    private static void Noise()
    {
        Console.WriteLine("noise at 640x480 from visit 30: two runs with different seeds");
        double[] w = [0, 0.5, 1 / 3.0, 0.25, 0.2, Golden];
        foreach (bool inSet in new[] { false, true })
            foreach (int samples in inSet ? new[] { 125_000, 500_000, 2_000_000 } : new[] { 500_000, 2_000_000, 8_000_000, 32_000_000, 128_000_000 })
            {
                var b = Frame(640, 480, samples, 2000, inSet);
                int n = b.Width * b.Height;
                var s = new FixedSink(n, w); var t = new FixedSink(n, w);
                SpectralSampler.Parallel(b, s, 30); SpectralSampler.Parallel(b with { Seed = 999 }, t, 30);
                string line = $"  {(inSet ? "bounded " : "escaping")} {samples / 1e6,7:0.###} M samples, {s.Hits.Sum(v => (double)v) / n,8:0.0} visits/pixel:";
                for (int k = 0; k < w.Length; k++)
                {
                    double diff = 0, cross = 0, count = 0;
                    for (int i = 0; i < n; i++)
                    {
                        var d = s.H(k, i) - t.H(k, i); diff += d.Real * d.Real + d.Imaginary * d.Imaginary;
                        var x = s.H(k, i) * Complex.Conjugate(t.H(k, i)); cross += x.Real; count += s.Hits[i] + t.Hits[i];
                    }
                    line += $"  {w[k]:0.000}: noise/signal {(cross <= 0 ? double.PositiveInfinity : Math.Sqrt(diff / 2 / cross)):0.00} (x{diff / count:0.0})";
                }
                Console.WriteLine(line);
            }
    }

    private static void Range()
    {
        Console.WriteLine($"largest sums at the default iteration caps (int.MaxValue is {int.MaxValue / 1e9:0.00}e9)");
        foreach (var (name, b) in new[] {
            ("Buddhabrot 640x480", Frame(640, 480, 500_000, 50_000)), ("Buddhabrot 640x480, 32 M", Frame(640, 480, 32_000_000, 50_000)),
            ("AntiBuddhabrot 640x480", Frame(640, 480, 500_000, 50_000, true)), ("AntiBuddhabrot 640x480, 8 M", Frame(640, 480, 8_000_000, 50_000, true)),
            ("AntiBuddhabrot 640x480 zoom 20 at 0, 8 M", Frame(640, 480, 8_000_000, 50_000, true, zoom: 20, x: 0)) })
        {
            var s = new CountSink(b.Width * b.Height); SpectralSampler.Parallel(b, s);
            uint most = s.Hits.Max(); double turn = most * (double)PhaseWheel.Unit;
            Console.WriteLine($"  {name}: most visits {most}, times {PhaseWheel.Unit} = {turn:0.0e+0} ({turn / int.MaxValue:0.000} of the range)");
        }
    }

    private static void Cost()
    {
        foreach (var (name, b) in new[] { ("escaping, 1920x1080, 3.4 M samples", Frame(1920, 1080, 3_400_000, 50_000)), ("bounded, 1920x1080, 3.4 M samples", Frame(1920, 1080, 3_400_000, 50_000, true)) })
        {
            int n = b.Width * b.Height; double plain = 0;
            void Time<T>(string what, Func<T> make, int ints) where T : IVisitSink
            {
                double best = double.MaxValue;
                for (int i = 0; i < 4; i++) { var s = make(); var sw = Stopwatch.StartNew(); SpectralSampler.Parallel(b, s); best = Math.Min(best, sw.Elapsed.TotalMilliseconds); }
                if (plain == 0) plain = best;
                Console.WriteLine($"  {name}: {what,-22} {best,6:0} ms  x{best / plain:0.00}  {ints * 4.0 * n / 1e6:0} MB");
            }
            Time("counts", () => new CountSink(n), 1);
            Time("1 frequency", () => new FixedSink(n, 1 / 3.0), 3);
            Time("3 frequencies", () => new FixedSink(n, 0.5, 1 / 3.0, 0.25), 7);
            Time("8 frequencies", () => new FixedSink(n, [.. Enumerable.Range(1, 8).Select(k => k / 17.0)]), 17);
            Time("n mod 12", () => new ResidueSink(n, 12), 12);
        }
    }

    private static string Folder() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ff-spectralbuddha")).FullName;

    private static void Save(string name, uint[] px, int w, int h)
    {
        string f = Path.Combine(Folder(), name + ".png");
        FracturingFog.Imaging.ParallelPngWriter.Write(f, px, w, h);
        Console.WriteLine("  " + f);
    }

    private static uint Rgb(double r, double g, double b)
    {
        static uint U(double v) => (uint)Math.Clamp((int)(v * 255 + 0.5), 0, 255);
        return 0xFF000000u | U(r) << 16 | U(g) << 8 | U(b);
    }

    /// <summary>Hue by phase from a wheel of even lightness (blue, purple, orange, sand), brightness by v.</summary>
    private static uint Phase(double turn, double v)
    {
        double a = 2 * Math.PI * turn;
        double r = 0.60 + 0.38 * Math.Cos(a - 0.5), g = 0.55 + 0.22 * Math.Cos(a + 0.9), b = 0.62 + 0.38 * Math.Cos(a + 2.9);
        return Rgb(r * v, g * v, b * v);
    }

    private static uint Fire(double v) => Rgb(Math.Min(1, 1.9 * v), Math.Pow(v, 1.6), Math.Min(1, 0.35 * v + 0.75 * v * v * v));

    /// <summary>|H|^2 without what the same number of unrelated visits would give, never below 0.</summary>
    private static double Power(Complex h, double n) => Math.Max(0, h.Real * h.Real + h.Imaginary * h.Imaginary - 2 * n);

    /// <summary>Log brightness of a non-negative field against its 99.9 % point.</summary>
    private static double[] Tone(double[] v)
    {
        var s = v.Where(x => x > 0).OrderBy(x => x).ToArray();
        double top = s.Length == 0 ? 1 : s[(int)(s.Length * 0.999)];
        return [.. v.Select(x => Math.Pow(Math.Min(1, Math.Log(1 + x) / Math.Log(1 + top)), 2.2))];
    }

    private static void View()
    {
        const int W = 960, H = 720, P = 12;
        foreach (bool inSet in new[] { false, true })
        {
            var b = Frame(W, H, inSet ? 6_000_000 : 48_000_000, 2000, inSet);
            var s = new ResidueSink(W * H, P);
            var sw = Stopwatch.StartNew(); SpectralSampler.Parallel(b, s, inSet ? 1 : 30);
            Console.WriteLine($"  {(inSet ? "bounded" : "escaping")}, {b.Samples / 1e6:0} M samples: {sw.ElapsedMilliseconds} ms, every k/12 from this one run");
            string kind = inSet ? "bounded" : "escaping";
            var count = Enumerable.Range(0, W * H).Select(i => { double n = 0; for (int r = 0; r < P; r++) n += s.Hits[i * P + r]; return n; }).ToArray();
            Save($"{kind}-plain", [.. Tone(count).Select(v => Rgb(v, v, v))], W, H);
            var tones = new Dictionary<int, double[]>();
            foreach (int q in new[] { 2, 3, 4, 6, 12 })
            {
                var h = Enumerable.Range(0, W * H).Select(i => s.H(i, P / q)).ToArray();
                var tone = tones[q] = Tone([.. h.Select((v, i) => Math.Sqrt(Power(v, count[i])))]);
                Save($"{kind}-phase-1-{q}", [.. h.Select((v, i) => Phase(v.Phase / (2 * Math.PI), 1.15 * tone[i]))], W, H);
                Save($"{kind}-share-1-{q}", [.. h.Select((v, i) => Fire(Math.Sqrt(Power(v, count[i]) / (count[i] * count[i] + 400))))], W, H);
            }
            // Period 2 blue, period 3 amber, period 4 pale violet: no pair that needs red against green.
            Save($"{kind}-periods-2-3-4", [.. Enumerable.Range(0, W * H).Select(i => { double x = tones[2][i], y = tones[3][i], z = tones[4][i];
                return Rgb(0.10 * x + 1.00 * y + 0.75 * z, 0.45 * x + 0.62 * y + 0.60 * z, 1.00 * x + 0.05 * y + 0.85 * z); })], W, H);
        }
        LogStretch(W, H);

        var turn = Complex.FromPolarCoordinates(1, 2 * Math.PI * Golden); var at = turn / 2 - turn * turn / 4;
        foreach (double half in new[] { 0.01, 0.001 })
        {
            var g = Frame(W, H, 1_000_000, 2000, x: 0); var one = new FixedSink(W * H, Golden);
            SpectralSampler.Parallel(g, one, 30, new SpectralSampler.Window(at.Real, at.Imaginary, half));
            var h = Enumerable.Range(0, W * H).Select(i => one.H(0, i)).ToArray();
            var tone = Tone([.. h.Select((v, i) => Math.Sqrt(Power(v, one.Hits[i])))]);
            Save($"siegel-{half}", [.. h.Select((v, i) => Phase(v.Phase / (2 * Math.PI), 1.15 * tone[i]))], W, H);
        }
    }

    /// <summary>The other phase of the issue: w times the sum of log |2 z| along the orbit, the log of the stretching so far.</summary>
    private static void LogStretch(int W, int H)
    {
        var b = Frame(W, H, 24_000_000, 2000);
        foreach (double w in new[] { 1.0, 4.0 })
        {
            var re = new int[W * H]; var im = new int[W * H]; var hits = new int[W * H];
            Parallel.For(0, 96, t =>
            {
                var rng = new Random(50 + t);
                for (int s = 0; s < b.Samples / 96; s++)
                {
                    double cx = -2.5 + 4 * rng.NextDouble(), cy = -1.5 + 3 * rng.NextDouble(), dx = cx + 1, xq = cx - 0.25, q = xq * xq + cy * cy;
                    if (dx * dx + cy * cy < 0.0625 || q * (q + xq) < 0.25 * cy * cy) continue;
                    double x = 0, y = 0; int len = 0;
                    while (len < b.MaxOrbit && x * x + y * y <= 4) { (x, y) = (x * x - y * y + cx, 2 * x * y + cy); len++; }
                    if (len == b.MaxOrbit || len < 30) continue;
                    x = cx; y = cy; double log = 0;
                    for (int k = 1; k < len; k++)
                    {
                        int px = Pixel(b, new Complex(x, y));
                        if (px >= 0 && k >= 30)
                        {
                            System.Threading.Interlocked.Increment(ref hits[px]);
                            System.Threading.Interlocked.Add(ref re[px], (int)Math.Round(256 * Math.Cos(w * log)));
                            System.Threading.Interlocked.Add(ref im[px], (int)Math.Round(256 * Math.Sin(w * log)));
                        }
                        log += 0.5 * Math.Log(4 * (x * x + y * y) + 1e-300);
                        (x, y) = (x * x - y * y + cx, 2 * x * y + cy);
                    }
                }
            });
            var h = Enumerable.Range(0, W * H).Select(i => new Complex(re[i], im[i]) / 256).ToArray();
            var tone = Tone([.. h.Select((v, i) => Math.Sqrt(Power(v, hits[i])))]);
            double share = Enumerable.Range(0, W * H).Where(i => hits[i] >= 30).Average(i => Coherence2(h[i], hits[i]));
            Console.WriteLine($"  phase w log |dz_n/dz_1|, w = {w}: mean coherence squared {share:0.0000}");
            Save($"stretch-{w}", [.. h.Select((v, i) => Phase(v.Phase / (2 * Math.PI), 1.15 * tone[i]))], W, H);
        }
    }
}
