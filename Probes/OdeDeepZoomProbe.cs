// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2133 (spike): --odedeepzoomprobe [published|match|shift|picture|axis|text|cost|dimension|escape]... Deep zoom into the fate
// boundaries of a flow with one high-precision reference and a single hand-over to ordinary double traces
// (OdeDeepZoom.cs). Default: match shift. Each word takes half a minute to four minutes on 12 threads; "dimension" is per system:
// add 0.25, 0.2, 0.18, roulette or tetrahedral to pick one. Report: Docs/Technical/ODE-Deep-Zoom-Spike.md.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using FracturingFog.FFMath;
using FracturingFog.Models;
using FracturingFog.Scattering;

namespace FracturingFog;

internal static class OdeDeepZoomProbe
{
    private static bool s_failed;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = Inv;
        var words = args.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (words.Count == 0) words = ["match", "shift"];
        if (words.Contains("published")) Published();
        if (words.Contains("match")) Match();
        if (words.Contains("shift")) Shift();
        if (words.Contains("picture")) Picture(words.Contains("tetrahedral") ? "tetrahedral" : words.Contains("0.25") ? "henon-heiles" : null);
        if (words.Contains("axis")) Axis();
        if (words.Contains("text")) Text();
        if (words.Contains("cost")) Cost();
        if (words.Contains("dimension"))
            foreach (var (q, b, from, half, key) in new (DeepCase, string, double, double, string)[]
                     {
                         (new HenonHeilesCase(0.25, 2000), "0.1", -0.1, 0.3, "0.25"), (new HenonHeilesCase(0.2, 5000), "0.1", -0.1, 0.3, "0.2"), (new HenonHeilesCase(0.18, 5000), "0.1", -0.1, 0.3, "0.18"),
                         (new RouletteCase(1), "1.8", 2.45, 0.05, "roulette"), (new TetraCase(0.9, 1000), "0.2", -0.1, 0.3, "tetrahedral"),
                     })
                if (words.Contains(key) || !words.Overlaps(["0.25", "0.2", "0.18", "roulette", "tetrahedral"])) Dimension(q, b, from, half, key == "roulette" ? 19 : 30);
        if (words.Contains("escape")) Escape();
        return s_failed ? 1 : 0;
    }

    private static void Expect(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        s_failed |= !ok;
    }

    /// <summary>Chen, Nishikawa and Motter 2017, appendix D: bisect 2.4 .. 2.5 at angle 1.8 in quadruple precision; the last
    /// interval whose midpoint has a third fate is 0.1 * 2^-46 = 1.42e-15 long, the boundary is near 2.418. They do not say
    /// which half they keep when the midpoint has a third fate (both halves then hold a boundary), so both are followed.</summary>
    private static void Published()
    {
        Console.WriteLine("Published bisection (Chen, Nishikawa & Motter 2017, appendix D)");
        var q = new RouletteCase(1);
        var sw = Stopwatch.StartNew();
        const int P = 200, Levels = 60;
        BigFloat angle = BigFloat.Parse("1.8", P);
        int Fate(BigFloat a) => DeepTruth.Pixel(q, a, angle, 0, 0, 30).Fate;
        BigFloat lo = BigFloat.Parse("2.4", P), hi = BigFloat.Parse("2.5", P);
        var open = new List<(BigFloat Lo, BigFloat Hi, int FLo, int FHi, string Thirds)> { (lo, hi, Fate(lo), Fate(hi), "") };
        for (int k = 0; k < Levels; k++)
        {
            var mid = new int[open.Count];
            Parallel.For(0, open.Count, i => mid[i] = Fate((open[i].Lo + open[i].Hi) * 0.5));
            var next = new List<(BigFloat, BigFloat, int, int, string)>();
            for (int i = 0; i < open.Count; i++)
            {
                var (l, h, fl, fh, thirds) = open[i];
                BigFloat m = (l + h) * 0.5;
                if (mid[i] != fl && mid[i] != fh) thirds += " " + k;
                if (mid[i] != fl) next.Add((l, m, fl, mid[i], thirds));
                if (mid[i] != fh) next.Add((m, h, mid[i], fh, thirds));
            }
            open = next.Where(o => o.Item2.ToDouble() > 2.4175 && o.Item1.ToDouble() < 2.4185).ToList();
            if (k % 4 == 3) Console.WriteLine($"  level {k}: {open.Count} intervals, {sw.ElapsedMilliseconds} ms");
            if (sw.ElapsedMilliseconds > 60000) break;
        }
        foreach (var o in open) Console.WriteLine($"  {o.Lo.ToString(24)}  third fates at 2^-{o.Thirds}");
        Console.WriteLine("  paths by their last third fate: " + string.Join("  ", open.GroupBy(o => int.Parse(o.Thirds.Split(' ')[^1], Inv)).OrderBy(g => g.Key).Select(g => $"2^-{g.Key}: {g.Count()}")));
        Console.WriteLine($"  {sw.ElapsedMilliseconds} ms");
    }

    /// <summary>The boundary's dimension along a line of launches at every depth, by counting boxes in a population.
    /// A level holds M boxes, a uniform sample of all boxes of that size that hold a boundary. Each is cut into 16 and the
    /// parts that hold one are counted; the mean count is the factor by which the number of boxes grows, whose logarithm to
    /// base 16 is the dimension between the two sizes. M of all the parts, picked at random, make the next level. The
    /// product of the means estimates the number of boxes without a bias (Knuth 1975 for one path, "go with the winners"
    /// for a population: Grassberger 2002).</summary>
    private static void Dimension(DeepCase q, string line, double centre, double half, int digits)
    {
        const int Cut = 16, Sub = 32, N = Cut * Sub + 1, M = 40, Runs = 4, First = 64;
        Console.WriteLine($"Dimension along a line: {q.Name}, half-width {half} round {centre}, second launch value {line}");
        var sw = Stopwatch.StartNew();
        int bits = (int)(digits * 3.33) + 80, levels = (int)Math.Ceiling((digits + Math.Log10(half)) / Math.Log10(Cut)) - 1;
        var b = BigFloat.Parse(line, bits);
        // The first level is counted whole.
        double s0 = half / First;
        var first = new List<BigFloat>();
        for (int i = 0; i < First; i++) first.Add(BigFloat.FromDouble(centre + half * (2.0 * i + 1 - First) / First, bits));
        var hold = new bool[First];
        Parallel.For(0, First, i => hold[i] = Parts(DeepLine.Scan(q, first[i], b, s0, N, false, out _)).Any(v => v));
        var seeds = first.Where((_, i) => hold[i]).ToList();
        Console.WriteLine($"  {seeds.Count} of {First} first boxes hold a boundary");
        if (seeds.Count == 0) return;
        var rng = new Random(100);
        var runs = new BigFloat[Runs][];
        for (int run = 0; run < Runs; run++) runs[run] = Enumerable.Range(0, M).Select(_ => seeds[rng.Next(seeds.Count)]).ToArray();
        double s = s0, sum = 0, squares = 0; int count = 0;
        for (int level = 0; level < levels; level++, s /= Cut)
        {
            var parts = new bool[Runs * M][]; var time = new double[Runs * M]; var undecided = new int[Runs * M];
            Parallel.For(0, Runs * M, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
            {
                var fates = DeepLine.Scan(q, runs[i / M][i % M], b, s, N, false, out time[i]);
                parts[i] = Parts(fates); undecided[i] = fates.Count(v => v == -1);
            });
            var d = new double[Runs]; bool gone = false;
            for (int run = 0; run < Runs; run++)
            {
                var next = new List<BigFloat>();
                for (int i = 0; i < M; i++)
                    for (int c = 0; c < Cut; c++)
                        if (parts[run * M + i][c]) next.Add(runs[run][i] + BigFloat.FromDouble(s * (2.0 * c + 1 - Cut) / Cut, bits));
                if (next.Count == 0) { gone = true; break; }
                d[run] = Math.Log((double)next.Count / M) / Math.Log(Cut);
                runs[run] = Enumerable.Range(0, M).Select(_ => next[rng.Next(next.Count)]).ToArray();
            }
            if (gone) { Console.WriteLine("  a run has no boundary left"); break; }
            double mean = d.Average(), err = Math.Sqrt(d.Sum(x => (x - mean) * (x - mean)) / (Runs - 1) / Runs);
            if (level > 0) { sum += mean; squares += mean * mean; count++; }
            Console.WriteLine($"  {2 * s:0.0e+00} .. {2 * s / Cut:0.0e+00}  D = {mean:0.000} +- {err:0.000}   grown at t = {time.Average():0}   undecided {100.0 * undecided.Average() / N:0.0} %   {sw.ElapsedMilliseconds / 1000.0:0.0} s");
        }
        sum /= count; squares = Math.Sqrt(Math.Max(0, squares / count - sum * sum));
        Console.WriteLine($"  mean of the {count} levels after the first {sum:0.000}, scatter {squares:0.000}");

        // An undecided launch takes the fate before it, so that a change across a gap is counted once.
        static bool[] Parts(int[] f)
        {
            var r = new bool[Cut];
            int seen = f.FirstOrDefault(v => v >= 0, -1);
            for (int i = 0; i < f.Length; i++)
                if (f[i] >= 0 && f[i] != seen) { r[Math.Max(0, i - 1) / Sub] = true; seen = f[i]; }
            return r;
        }
    }

    /// <summary>The same dimension from the dynamics: 1 - (escape rate) / (Lyapunov exponent of the orbits that stay).</summary>
    private static void Escape()
    {
        var q = new HenonHeilesCase(0.25, 60);
        const int N = 400_000, W = Taylor.DoubleOrder + 1;
        var sw = Stopwatch.StartNew();
        var alive = new long[61]; var growth = new double[61]; var gate = new object();
        Parallel.For(0, N, () => (new long[61], new double[61]), (i, _, acc) =>
        {
            var f = q.Flow;
            double a = -0.1 + 0.3 * (2.0 * (i + 0.5) / N - 1);
            var x = new double[4]; var t1 = new double[4]; var t2 = new double[4];
            if (!q.Launch(a, 0.1, x)) return acc;
            q.LaunchTangents(x, a, 0.1, t1, t2);
            var c = new double[f.Series * W]; var d = new double[f.Series * W];
            double t = 0, log = 0; int mark = 0;
            while (t < 60 && q.Fate(x) < 0)
            {
                for (int k = 0; k < 4; k++) { c[k * W] = x[k]; d[k * W] = t1[k]; }
                Taylor.Coefficients<double, DoubleArith>(f, c, W - 1);
                double h = Math.Min(Taylor.StepOf<double, DoubleArith>(f, c, W - 1), mark + 1e-12 - t > 0 ? mark + 1e-12 - t : 1);
                Taylor.Offsets<double, DoubleArith>(f, c, W, d, W - 1, false);
                Taylor.Advance<double, DoubleArith>(f, c, W - 1, h, x); Taylor.Advance<double, DoubleArith>(f, d, W - 1, h, t1);
                double n = DeepReference.Norm(t1); log += Math.Log(n); for (int k = 0; k < 4; k++) t1[k] /= n;
                t += h;
                if (t >= mark && q.Fate(x) < 0) { acc.Item1[mark]++; acc.Item2[mark] += log; mark++; if (mark > 60) break; }
            }
            return acc;
        }, acc => { lock (gate) for (int k = 0; k < 61; k++) { alive[k] += acc.Item1[k]; growth[k] += acc.Item2[k]; } });
        for (int k = 10; k <= 50; k += 5) Console.WriteLine($"  t {k}: {alive[k]} alive, mean log growth {growth[k] / Math.Max(1, alive[k]):0.000}");
        foreach (var (from, to) in new[] { (20, 35), (20, 50), (30, 50) })
        {
            double kappa = Math.Log((double)alive[from] / alive[to]) / (to - from), lambda = (growth[to] / alive[to] - growth[from] / alive[from]) / (to - from);
            Console.WriteLine($"  t {from} to {to}: escape rate {kappa:0.0000}, exponent {lambda:0.0000}, 1 - ratio = {1 - kappa / lambda:0.000}");
        }
        Console.WriteLine($"  {sw.ElapsedMilliseconds} ms");
    }

    // The views: Henon-Heiles at E = 0.25, launched at x = 0 with (y, py), on the line py = 0.1.
    private static readonly HenonHeilesCase Hh = new(0.25, 2000);
    private const int Bits = 420;
    private const int W = 480, H = 270;
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "ff-odedeepzoom");
    private static readonly BigFloat Line = BigFloat.Parse("0.1", Bits);

    private static BigFloat Centre(DeepCase q, BigFloat a, BigFloat b, double half, int depth, int seed)
        => DeepLine.Descend(q, a, b, ref half, Math.Pow(10, -depth), new Random(seed), Bits);

    private static int[] Map(int n, Func<int, int> f) { var r = new int[n]; Parallel.For(0, n, i => r[i] = f(i)); return r; }
    private static double Differ(int[] a, int[] b) => 100.0 * a.Where((v, i) => v != b[i]).Count() / a.Length;

    /// <summary>A line of pixels at 1e-10, 1e-20 and 1e-30 against the quad-double truth, by the way the double (or single)
    /// trace is reached. A fractal boundary turns any error into wrong pixels: an error of e pixels changes a share of about
    /// e^(1 - D) of them, so the yardstick is the truth itself moved by a known part of a pixel, and an ordinary view.</summary>
    private static void Match()
    {
        const int N = 1025;
        double U(int i) => DeepLine.U(i, N);
        Console.WriteLine($"Pixel match, {Hh.Name}, {N} pixels on a line, share of pixels with another fate than the truth");
        foreach (double half in new[] { 0.3, 1e-4 })
        {
            double a0 = half == 0.3 ? -0.1 : -0.09599;
            var truth = Map(N, i => DeepTruth.Pixel(Hh, BigFloat.FromDouble(a0, Bits), Line, half * U(i), 0, 30).Fate);
            var plain = Map(N, i => { var s = new double[4]; Hh.Launch(a0 + half * U(i), 0.1, s); return Taylor.Trace<double, DoubleArith>(Hh, s, 0, Taylor.DoubleOrder).Fate; });
            var single = Map(N, i => { var s = new double[4]; Hh.Launch(a0 + half * U(i), 0.1, s); return Taylor.Trace<float, SingleArith>(Hh, [(float)s[0], (float)s[1], (float)s[2], (float)s[3]], 0, Taylor.SingleOrder).Fate; });
            Console.WriteLine($"  ordinary view, half-width {half:0e+0}: double {Differ(plain, truth):0.0} %, single {Differ(single, truth):0.0} %");
        }
        foreach (int depth in new[] { 10, 20, 30 })
        {
            double scale = Math.Pow(10, -depth);
            var a = Centre(Hh, BigFloat.FromDouble(-0.1, Bits), Line, 0.3, depth, 7);
            var r = DeepReference.Build(Hh, a, Line, scale)!;
            var sw = Stopwatch.StartNew();
            var truth = Map(N, i => DeepTruth.Pixel(Hh, a, Line, scale * U(i), 0, depth + 14).Fate);
            double truthMs = sw.Elapsed.TotalMilliseconds;
            Console.WriteLine($"  half-width 1e-{depth}, centre {a.ToString(depth + 4)}: {Enumerable.Range(0, N - 1).Count(i => truth[i] != truth[i + 1])} changes of fate; truth {truthMs:0} ms, reference {r.Milliseconds:0} ms");
            if (depth == 20) Console.WriteLine($"    truth with a tolerance 1e6 times smaller: {Differ(Map(N, i => DeepTruth.Pixel(Hh, a, Line, scale * U(i), 0, depth + 20).Fate), truth):0.0} %");
            int first = r.StepAt(0);
            int[] Offset(double shift) => Map(N, i => r.PixelOffset<double, DoubleArith>(first, U(i) + shift * 2 / (N - 1), 0, 1e-2, Taylor.DoubleOrder, v => v).Fate);
            var own = Offset(0);
            Console.WriteLine("    moved by e pixels:   " + string.Join("  ", new[] { 1e-8, 1e-6, 1e-4, 1e-2, 1.0 }.Select(e => $"{e:0e+0}: {Differ(Offset(e), own):0.0} %")));
            Console.WriteLine($"    offset followed to 1e-2, double:  {Differ(own, truth):0.0} %");
            Console.WriteLine("    linear to s, then double:   " + string.Join("  ", new[] { 1e-14, 1e-12, 1e-10, 1e-8, 1e-6, 1e-4, 1e-2 }.Select(s => { int k = r.StepAt(s); return $"{s:0e+0}: {Differ(Map(N, i => r.Pixel(k, U(i), 0).Fate), truth):0.0} %"; })));
            Console.WriteLine("    bend of the grown view at s:   " + string.Join("  ", new[] { 1e-8, 1e-6, 1e-4, 1e-2 }.Select(s => $"{s:0e+0}: {Math.Max(r.Bend(r.StepAt(s), 1, 0), r.Bend(r.StepAt(s), -1, 0)):0e+0}")));
            int k8 = r.StepAt(1e-8), k4 = r.StepAt(2e-4);
            float F(double v) => (float)v;
            Console.WriteLine($"    single: offset followed from 1e-8 to 2e-2 {Differ(Map(N, i => r.PixelOffset<float, SingleArith>(k8, U(i), 0, 0.02, Taylor.SingleOrder, F).Fate), truth):0.0} %, linear to 2e-4 {Differ(Map(N, i => r.PixelOffset<float, SingleArith>(k4, U(i), 0, 0, Taylor.SingleOrder, F).Fate), truth):0.0} %");
            Expect(Differ(Map(N, i => r.Pixel(k8, U(i), 0).Fate), truth) < 2.5, $"handed over at 1e-8, at most 2.5 % of the pixels at 1e-{depth} differ from the truth");
        }
    }

    /// <summary>What a reference that is not precise enough does: the picture is a true one of another place.</summary>
    private static void Shift()
    {
        const int N = 513;
        const double Scale = 1e-20;
        var a = Centre(Hh, BigFloat.FromDouble(-0.1, Bits), Line, 0.3, 20, 7);
        var truth = Map(N, i => DeepTruth.Pixel(Hh, a, Line, Scale * DeepLine.U(i, N), 0, 34).Fate);
        Console.WriteLine($"Precision of the reference, half-width {Scale:0e+0}");
        foreach (double digits in new[] { 14.0, 20, 24, 28, 34 })
        {
            var r = DeepReference.Build(Hh, a, Line, Scale, 0.05, digits)!;
            int k = r.StepAt(1e-8);
            Console.WriteLine($"  local error 1e-{digits}: {Differ(Map(N, i => r.Pixel(k, DeepLine.U(i, N), 0).Fate), truth):0.0} % of the pixels differ");
        }
        // The classical fixed step: its error early on, measured as a move of the launch point.
        var good = DeepReference.Build(Hh, a, Line, Scale)!;
        int g = good.Times.FindIndex(t => t >= 15);
        foreach (int n in new[] { 64, 256, 1024 })
        {
            double t = good.Times[g]; int steps = (int)(t * n);
            var s = new BigFloat[4]; Hh.Launch(a, Line, 240, s);
            var x = Array.ConvertAll(s, DeepTruth.ToQuad);
            for (int i = 0; i < steps; i++) Rk4(x, new QD(1.0) / n);
            Rk4(x, new QD(t) - new QD(steps) / n);
            double off = 0; for (int i = 0; i < 4; i++) off = Math.Max(off, Math.Abs((double)x[i] - good.States[g][i]));
            double move = off / DeepReference.Norm(good.TangentA[g]);
            Console.WriteLine($"  classical Runge-Kutta, step 1/{n}, in 62 digits: at t = {t:0.0} the centre is where a launch {move * Scale:0.0e+0} away would be, {move:0.0e+0} half-widths");
        }

        static void Rk4(QD[] x, QD h)
        {
            var k1 = Rates(x); var k2 = Rates(At(k1, h * 0.5)); var k3 = Rates(At(k2, h * 0.5)); var k4 = Rates(At(k3, h));
            for (int i = 0; i < 4; i++) x[i] += h * (k1[i] + (k2[i] + k3[i]) * 2.0 + k4[i]) / 6.0;
            QD[] At(QD[] k, QD w) { var y = new QD[4]; for (int i = 0; i < 4; i++) y[i] = x[i] + k[i] * w; return y; }
            static QD[] Rates(QD[] s) => [s[2], s[3], -s[0] - s[0] * s[1] * 2.0, -s[1] - s[0] * s[0] + s[1] * s[1]];
        }
    }

    /// <summary>Whole pictures at 1e-30: the match, the shape of the grown view (its two stretches) and image files.</summary>
    private static void Picture(string? only)
    {
        const int C = 48;
        var tetra = new TetraCase(0.9, 1000);
        foreach (var (q, b, seed, name) in new (DeepCase, string, int, string)[] { (Hh, "0.1", 7, "henon-heiles"), (tetra, "0.2", 7, "tetrahedral") })
        {
            if (only != null && only != name) continue;
            var y = BigFloat.Parse(b, Bits);
            var a = Centre(q, BigFloat.FromDouble(-0.1, Bits), y, 0.3, 30, seed);
            var r = DeepReference.Build(q, a, y, 1e-30)!;
            int k = r.StepAt(1e-8);
            var (s1, s2) = Stretch(r.TangentA[k], r.TangentB[k]);
            Console.WriteLine($"{q.Name}, half-width 1e-30 round ({a.ToString(34)}, {b}): stretches {s1:0.0e+0} and {s2:0.0e+0} at t = {r.Times[k]:0.0}, ratio {s2 / s1:0.0e+0}");
            const int TH = C * 9 / 16;
            double Tx(int i) => (2.0 * i + 1 - C) / C; double Ty(int j) => (TH - 1 - 2.0 * j) / C;
            var truth = Map(C * TH, i => DeepTruth.Pixel(q, a, y, 1e-30 * Tx(i % C), 1e-30 * Ty(i / C), 44).Fate);
            var mine = Map(C * TH, i => r.Pixel(k, Tx(i % C), Ty(i / C)).Fate);
            Console.WriteLine($"  {C} x {TH} pixels: {Differ(mine, truth):0.0} % differ from the truth; fates {string.Join(", ", truth.GroupBy(v => v).OrderBy(v => v.Key).Select(v => $"{v.Key}: {v.Count()}"))}");
            int first = r.StepAt(0);
            int[] Offset(double shift) => Map(C * TH, i => r.PixelOffset<double, DoubleArith>(first, Tx(i % C) + shift * 2 / C, Ty(i / C), 1e-2, Taylor.DoubleOrder, v => v).Fate);
            var own = Offset(0);
            Console.WriteLine($"  offset followed to 1e-2: {Differ(own, truth):0.0} %; moved by e pixels: " + string.Join("  ", new[] { 1e-8, 1e-6, 1e-4, 1e-2 }.Select(e => $"{e:0e+0}: {Differ(Offset(e), own):0.0} %")));
            var sw = Stopwatch.StartNew();
            Save(name + "-1e-30.png", (u, v) => r.Pixel(k, u, v));
            Console.WriteLine($"  {W} x {H} in {sw.ElapsedMilliseconds} ms");
        }
    }

    /// <summary>A deep picture that is not made of stripes needs two stretches of the same size.</summary>
    private static void Axis()
    {
        var tetra = new TetraCase(0.9, 1000);
        // The one launch of the tetrahedral potential whose two stretches are equal by symmetry: straight along the axis.
        foreach (double half in new[] { 0.3, 1e-30 })
        {
            var zero = BigFloat.Zero(Bits);
            var r = DeepReference.Build(tetra, zero, zero, half)!;
            int k = half > 1e-7 ? 0 : r.StepAt(1e-8);
            var (s1, s2) = Stretch(r.TangentA[k], r.TangentB[k]);
            Console.WriteLine($"{tetra.Name}, half-width {half:0e+0} round (0, 0): stretches ratio {s2 / s1:0.000} at t = {r.Times[k]:0.0}");
            Save($"tetrahedral-axis-{(k == 0 ? "whole" : "1e-30")}.png", (u, v) =>
            {
                if (k > 0) return r.Pixel(k, u, v);
                var s = new double[6];
                return tetra.Launch(half * u, half * v, s) ? Taylor.Trace<double, DoubleArith>(tetra, s, 0, Taylor.DoubleOrder) : (-1, 0, 0);
            });
        }
    }

    private static void Save(string file, Func<double, double, (int Fate, double Time, int Steps)> trace)
    {
        var o = new (int Fate, double Time, int Steps)[W * H];
        Parallel.For(0, W * H, i => o[i] = trace((2.0 * (i % W) + 1 - W) / W, (H - 1 - 2.0 * (i / W)) / W));
        double t0 = o.Where(v => v.Fate >= 0).Min(v => v.Time);
        Directory.CreateDirectory(Folder);
        Imaging.ParallelPngWriter.Write(Path.Combine(Folder, file), Array.ConvertAll(o, v => Ink(v.Fate, v.Time - t0)), W, H);
        Console.WriteLine($"  -> {Path.Combine(Folder, file)}");
    }

    /// <summary>The two singular values of the matrix with columns a and b.</summary>
    private static (double, double) Stretch(double[] a, double[] b)
    {
        double m = Math.Max(DeepReference.Norm(a), DeepReference.Norm(b)), aa = 0, bb = 0, ab = 0;
        for (int i = 0; i < a.Length; i++) { aa += a[i] / m * (a[i] / m); bb += b[i] / m * (b[i] / m); ab += a[i] / m * (b[i] / m); }
        double one = Math.Sqrt(((aa + bb) + Math.Sqrt((aa - bb) * (aa - bb) + 4 * ab * ab)) / 2), area = 0;
        // |a x b| from its components keeps the small value exact where aa * bb - ab^2 cancels.
        for (int i = 0; i < a.Length; i++)
            for (int j = i + 1; j < a.Length; j++) { double w = a[i] / m * (b[j] / m) - a[j] / m * (b[i] / m); area += w * w; }
        return (one * m, Math.Sqrt(area) / one * m);
    }

    // Blue, yellow, white and grey, darker for later fates.
    private static uint Ink(int fate, double time)
    {
        if (fate < 0) return 0xFF000000;
        double f = 0.35 + 0.65 * Math.Exp(-time / 25);
        var (r, g, b) = fate switch { 0 => (0, 114, 220), 1 => (255, 204, 0), 2 => (240, 240, 240), _ => (125, 125, 135) };
        return 0xFF000000 | (uint)(r * f) << 16 | (uint)(g * f) << 8 | (uint)(b * f);
    }

    /// <summary>The same view as text for the User System family: the grown view is an ordinary launch plane, so FF renders
    /// it as it is. Checked against the truth on FF's own tracer, and printed for --batch.</summary>
    private static void Text()
    {
        const int N = 1025;
        var a = Centre(Hh, BigFloat.FromDouble(-0.1, Bits), Line, 0.3, 30, 7);
        var r = DeepReference.Build(Hh, a, Line, 1e-30)!;
        double U(int i) => DeepLine.U(i, N);
        var truth = Map(N, i => DeepTruth.Pixel(Hh, a, Line, 1e-30 * U(i), 0, 44).Fate);
        // The best size to hand over at is the square root of the error the tracer makes: 1e-8 for double rounding,
        // 1e-6 for the adaptive integrator at tolerance 1e-12.
        foreach (double size in new[] { 1e-8, 1e-6, 1e-4 })
        {
            string text = Write(r, r.StepAt(size), a);
            var scene = UserSystemScene.Build(new FractalParameters { UserSysText = text, UserSysMaxTime = 500, UserSysTolerance = 1e-12, UserSysMaxStep = 0.1, UserSysInitialStep = 1e-3, UserSysStepBudget = 1_000_000 });
            if (scene.Model.Error != null) { Expect(false, scene.Model.Error); return; }
            double off = Differ(Map(N, i => { Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension]; return scene.Trace(U(i), 0, s).Gate; }), truth);
            Console.WriteLine($"User System's own tracer, tolerance 1e-12, handed over at {size:0e+0}: {off:0.0} % of {N} pixels at 1e-30 differ from the truth");
            if (size != 1e-6) continue;
            Expect(off < 4, "at most 4 % at 1e-6");
            Directory.CreateDirectory(Folder);
            string file = Path.Combine(Folder, "henon-heiles-1e-30.txt");
            File.WriteAllText(file, text);
            Console.WriteLine($"{text}-> {file}");
        }

        static string Write(DeepReference r, int k, BigFloat a)
        {
            string G(double v) => v.ToString("R", Inv);
            string Init(int i) => $"{G(r.States[k][i])} + ({G(r.TangentA[k][i])})*a + ({G(r.TangentB[k][i])})*b";
            return $"""
                // Henon-Heiles at E = 0.25: a view 2e-30 wide round (y, py) = ({a.ToString(34)}, 0.1), x = 0 (#2133).
                // The centre was traced with 44 digits to t = {r.Times[k]:0.000}. This is the view as it is then, {2 * DeepReference.Norm(r.TangentB[k]):0.0e+0} high.
                state x y px py a b
                x'  = px
                y'  = py
                px' = -x - 2*x*y
                py' = -y - x^2 + y^2
                a'  = 0
                b'  = 0
                launch a b
                init x  = {Init(0)}
                init y  = {Init(1)}
                init px = {Init(2)}
                init py = {Init(3)}
                exit if x^2 + y^2 > 4 && y > 0.5*sqrt(x^2 + y^2)
                exit if x^2 + y^2 > 4 && x < 0
                exit if x^2 + y^2 > 4

                """;
        }
    }

    private static void Cost()
    {
        Console.WriteLine("Cost of the reference");
        foreach (int depth in new[] { 10, 20, 30, 50, 80 })
        {
            var sw = Stopwatch.StartNew();
            var a = Centre(Hh, BigFloat.FromDouble(-0.1, Bits), Line, 0.3, depth, 7);
            var r = DeepReference.Build(Hh, a, Line, Math.Pow(10, -depth), 1e-8)!;
            const int N = 20_000;
            int k = r.Times.Count - 1;
            sw.Restart();
            long steps = 0;
            Parallel.For(0, N, () => 0L, (i, _, n) => n + r.Pixel(k, DeepLine.U(i, N), 0).Steps, n => System.Threading.Interlocked.Add(ref steps, n));
            Console.WriteLine($"  1e-{depth}: reference {r.Milliseconds:0} ms, {r.Steps.Count} steps to t = {r.Times[k]:0.0}; then {N / sw.Elapsed.TotalSeconds:0} pixels a second, {(double)steps / N:0} steps each");
        }
        double near = Centre(Hh, BigFloat.FromDouble(-0.1, Bits), Line, 0.3, 10, 7).ToDouble();
        foreach (var (centre, half) in new[] { (-0.1, 0.3), (near, 1e-3), (near, 1e-6) })
        {
            const int N = 20_000;
            var sw = Stopwatch.StartNew(); long steps = 0;
            Parallel.For(0, N, () => 0L, (i, _, n) => { var s = new double[4]; Hh.Launch(centre + half * DeepLine.U(i, N), 0.1, s); return n + Taylor.Trace<double, DoubleArith>(Hh, s, 0, Taylor.DoubleOrder).Steps; }, n => System.Threading.Interlocked.Add(ref steps, n));
            Console.WriteLine($"  ordinary view, half-width {half:0e+0}: {N / sw.Elapsed.TotalSeconds:0} pixels a second, {(double)steps / N:0} steps each");
        }
    }
}
