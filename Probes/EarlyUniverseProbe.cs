// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2190 (spike): --earlyuniverseprobe [chart|expanding|starts|depth|billiard|slowroll|matter|lattice|field|plane|view]... Early universe: preheating
// charts, fractal starting fields, inflation models and the primordial field (EarlyUniverse.cs and the system texts in
// Docs/Technical/EarlyUniverse). Default: every check (all but the last three), about a minute.
// Pictures go to %TEMP%/ff-earlyuniverse. Report: Docs/Technical/Early-Universe-Spike.md.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.EarlyUniverse;
using FracturingFog.Models;
using FracturingFog.Scattering;

namespace FracturingFog;

internal static partial class EarlyUniverseProbe
{
    private static readonly string[] AllChecks = ["chart", "expanding", "starts", "depth", "billiard", "slowroll", "matter", "lattice"];
    private static bool s_failed;

    public static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var words = args.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (words.Count == 0) words = [.. AllChecks];
        if (words.Contains("chart")) { Mathieu(); Lame(); }
        if (words.Contains("expanding")) Expanding();
        if (words.Contains("starts")) { ClosedUniverse(); Hybrid(); }
        if (words.Contains("depth")) Depth();
        if (words.Contains("billiard")) Billiard();
        if (words.Contains("slowroll")) Models();
        if (words.Contains("matter")) Matter();
        if (words.Contains("lattice")) Lattice();
        if (words.Contains("field")) Field();
        if (words.Contains("plane")) Plane();
        if (words.Contains("view")) View();
        return s_failed ? 1 : 0;
    }

    private static void Expect(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        s_failed |= !ok;
    }

    // ---- the system texts ----

    private static string Folder()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            for (string? dir = start; dir != null; dir = Path.GetDirectoryName(dir))
                if (Directory.Exists(Path.Combine(dir, "Docs", "Technical", "EarlyUniverse"))) return Path.Combine(dir, "Docs", "Technical", "EarlyUniverse");
        throw new DirectoryNotFoundException("Docs/Technical/EarlyUniverse (run the probe inside the repository)");
    }

    private static UserSystemScene Scene(string file, double maxTime, double tolerance, params (int Slot, double Value)[] slots)
    {
        var p = new FractalParameters
        {
            UserSysText = File.ReadAllText(Path.Combine(Folder(), file)), UserSysMaxTime = maxTime, UserSysTolerance = tolerance,
            UserSysMaxStep = 0.25, UserSysInitialStep = 1e-3, UserSysStepBudget = 5_000_000,
        };
        for (int k = 0; k < 8; k++) p.SetUserSysSlot(k, double.NaN);
        foreach (var (slot, value) in slots) p.SetUserSysSlot(slot, value);
        var s = UserSystemScene.Build(p);
        if (s.Model.Error != null) throw new InvalidOperationException($"{file}: {s.Model.Error}");
        return s;
    }

    private static int FateOf(UserSystemScene s, double a, double b)
    {
        Span<double> state = stackalloc double[s.Model.Dimension];
        return s.Trace(a, b, state).Gate;
    }

    // ---- resonance charts ----

    private static void Mathieu()
    {
        Console.WriteLine("Mathieu's chart, x'' + (A - 2q cos 2t) x = 0");
        var chart = FloquetChart.Mathieu(400);
        // Edges two ways: where the growth rate of the differential equation starts, against eigenvalues of the recurrences.
        double worst = 0, worstQ = 0;
        foreach (double q in new[] { 0.5, 1, 2, 5, 10, 20 })
            for (int n = 0; n <= 5; n++)
            {
                double a = MathieuEdges.A(n, q);
                worst = Track(worst, Math.Abs(EdgeNear(chart, a, q, n, false) - a), q, ref worstQ);
                if (n > 0) { double b = MathieuEdges.B(n, q); worst = Track(worst, Math.Abs(EdgeNear(chart, b, q, n, true) - b), q, ref worstQ); }
            }
        Expect(worst < 1e-8, $"tongue edges a0..a5, b1..b5 for q = 0.5 ... 20 equal the DLMF recurrences' eigenvalues to {worst:e1} (worst at q = {worstQ})");
        double q1 = 0.1, series = -q1 * q1 / 2 + 7 * Math.Pow(q1, 4) / 128 - 29 * Math.Pow(q1, 6) / 2304;
        Expect(Math.Abs(MathieuEdges.A(0, q1) - series) < 1e-9, $"a0(0.1) = {MathieuEdges.A(0, q1):f12}; series DLMF 28.6.1 gives {series:f12}");
        // Width of the m-th tongue, DLMF 28.6.15.
        for (int m = 2; m <= 5; m++)
        {
            double q = 0.05, w = MathieuEdges.A(m, q) - MathieuEdges.B(m, q), f = 1;
            for (int j = 2; j < m; j++) f *= j;
            double want = 2 * Math.Pow(q, m) / Math.Pow(Math.Pow(2, m - 1) * f, 2);
            if (m <= 3) Expect(Math.Abs(w / want - 1) < 0.01, $"tongue {m} at q = 0.05: width {w:e3}, leading term 28.6.15 {want:e3}");
        }
        // Narrow tongues: the product keeps them, the trace loses them.
        int lost = 0, total = 0, kept = 0;
        foreach (double q in new[] { 0.3, 0.1, 0.05, 0.03 })
            foreach (int m in new[] { 2, 3, 4 })
            {
                double b = MathieuEdges.B(m, q), a = MathieuEdges.A(m, q);
                if (a - b < 1e-13) continue;
                double mid = (a + b) / 2, r = chart.Rate(mid, q), t = chart.RateFromTrace(mid, q);
                total++;
                if (r > 0) kept++;
                if (!(Math.Abs(t / r - 1) < 0.1)) lost++;
                Console.WriteLine($"       tongue {m}, q = {q}: width {a - b:e2}, rate in the middle {r:e3} (from the trace {t:e3})");
            }
        Console.WriteLine($"       narrow tongues seen by the product: {kept} of {total}; wrong by over 10 % from the trace: {lost}");
        // Growth rate against the shipped integrator on the system text.
        var text = Scene("resonance.txt", Math.PI / 2, 1e-12);
        var rng = new Random(2190);
        double worstRate = 0; int fates = 0;
        var s = new double[text.Model.Dimension];
        for (int i = 0; i < 400; i++)
        {
            double A = rng.NextDouble() * 14 - 2, q = rng.NextDouble() * 6;
            var o = text.Trace(A, q, s);
            double S = 4 * s[2] * s[3] * s[4] * s[5], rate = S > 0 ? Math.Asinh(Math.Sqrt(S)) / Math.PI : 0;
            worstRate = Math.Max(worstRate, Math.Abs(rate - chart.Rate(A, q)));
            if ((o.Gate == 0) != (chart.Rate(A, q) == 0)) fates++;
        }
        Expect(worstRate < 1e-5 && fates <= 1, $"resonance.txt in the User System: rate within {worstRate:e1} of the chart at 400 random points, {fates} of them on the other side");
        Cost("one pixel, 400 steps", 200_000, i => chart.Rate(i % 1000 * 0.02 - 4, i / 1000 * 0.05));
        var fast = FloquetChart.Mathieu(32);
        double err = 0;
        for (int i = 0; i < 4000; i++) { double A = i % 80 * 0.25 - 5, q = i / 80 * 0.2; err = Math.Max(err, Math.Abs(fast.Rate(A, q) - chart.Rate(A, q))); }
        Console.WriteLine($"       32 steps instead of 400: largest change of the rate {err:e1} for A in [-5, 15], q in [0, 10]");
        Cost("one pixel, 32 steps", 1_000_000, i => fast.Rate(i % 1000 * 0.02 - 4, i / 1000 * 0.01));
    }

    private static double Track(double worst, double v, double q, ref double at) { if (v > worst) { at = q; return v; } return worst; }

    /// <summary>Zero of the solution that vanishes on this edge (DLMF 28.2.21-22), by the secant method from near the edge.</summary>
    private static double EdgeNear(FloquetChart chart, double guess, double q, int n, bool odd)
    {
        double F(double a)
        {
            var (u, du, v, dv) = chart.HalfPeriod(a, q);
            return odd ? (n % 2 == 0 ? v : dv) : (n % 2 == 0 ? du : u);
        }
        double a0 = guess + 1e-3, a1 = guess - 2e-3, f0 = F(a0), f1 = F(a1);
        for (int i = 0; i < 30 && f1 != f0 && Math.Abs(a1 - a0) > 1e-15; i++) { double a2 = a1 - f1 * (a1 - a0) / (f1 - f0); a0 = a1; f0 = f1; a1 = a2; f1 = F(a1); }
        return a1;
    }

    private static void Lame()
    {
        Console.WriteLine("Lame's chart (quartic model), x'' + (k^2 + (g^2/l) cn^2) x = 0");
        var chart = FloquetChart.Lame(400);
        Expect(Math.Abs(FloquetChart.LamePeriod - 7.416) < 5e-4, $"period T = {FloquetChart.LamePeriod:f6} (paper: 7.416)");
        // Greene et al. 1997, table in Sec. VII.
        (double G, double K2, double Mu)[] table =
        [
            (1, 0.1, .1238), (1, 0.2, .1460), (1, 0.21, .1466), (1, 0.22, .1469), (1, 0.228, .1470), (1, 0.23, .1470), (1, 0.24, .1468),
            (1, 0.25, .1465), (1, 0.3, .1411), (1, 0.4, .1117), (3, 1.55, .02981), (3, 1.60, .03570), (3, 1.61, .03595), (3, 1.615, .03598),
            (3, 1.62, .03594), (3, 1.625, .03583), (3, 1.65, .03427), (3, 1.70, .02460),
        ];
        int off = 0;
        foreach (var (g, k2, mu) in table)
        {
            double r = chart.Rate(k2, g), tol = g == 1 ? 6e-5 : 6e-6;
            if (Math.Abs(r - mu) > tol) { off++; Console.WriteLine($"       g^2/l = {g}, k^2 = {k2}: {r:f6}, printed {mu}"); }
        }
        Expect(off == 0, $"{table.Length} printed growth rates of Greene et al. reproduced to their last digit ({off} differ)");
        // Their closed form (34) for g^2/l = 1.
        double worst = 0;
        for (double k2 = 0.02; k2 < 0.5; k2 += 0.02)
        {
            const int m = 4000; double sum = 0;
            for (int i = 0; i < m; i++) { double x = (i + 0.5) / m, th = Math.PI / 2 * x * x * (3 - 2 * x), w = Math.PI / 2 * 6 * x * (1 - x) / m, sn = Math.Sin(th); sum += Math.Sqrt(sn) / (1 + 2 * k2 * sn) * w; }
            double mu = 2 / FloquetChart.LamePeriod * Math.Sqrt(2 * k2 * (1 - 4 * k2 * k2)) * sum;
            worst = Math.Max(worst, Math.Abs(chart.Rate(k2, 1) - mu));
        }
        Expect(worst < 1e-6, $"closed form (34) for g^2/l = 1: equal to {worst:e1} over the band");
        double top = 0; for (double g = 0.05; g <= 40; g += 0.05) for (double k2 = 0; k2 < 6; k2 += 0.05) top = Math.Max(top, chart.Rate(k2, g));
        double limit = 2 / FloquetChart.LamePeriod * Math.Log(1 + Math.Sqrt(2));
        Expect(top <= limit + 1e-9, $"largest rate for g^2/l up to 40: {top:f4}, bound (2/T) ln(1 + sqrt 2) = {limit:f4}");
        Expect(chart.Rate(0.501, 1) == 0 && chart.Rate(0.499, 1) > 0 && chart.Rate(1.499, 3) == 0 && chart.Rate(1.501, 3) > 0 && chart.Rate(1.7320, 3) > 0 && chart.Rate(1.7322, 3) == 0,
            "bands end at k^2 = 1/2 (g^2/l = 1) and at 3/2 and sqrt 3 (g^2/l = 3)");
    }

    private static void Expanding()
    {
        Console.WriteLine("Preheating in an expanding universe (Kofman, Linde & Starobinsky 1997, table of Sec. VI; m = 1e-6 M_p)");
        (double G, double K, double Tf, double Ln)[] table =
        [
            (90, 1.5, 5, 6), (100, 2, 5, 9), (110, 0.5, 5.5, 12), (120, 1.5, 6, 9), (130, 1, 6.5, 11), (140, 2, 7, 11),
            (150, 0.5, 7, 17), (200, 3.5, 11, 16), (300, 0.5, 14, 27), (500, 4, 24, 40), (1000, 6, 48, 75),
        ];
        int waves = 0, sizes = 0;
        foreach (var (G, k, tf, ln) in table)
        {
            var best = Enumerable.Range(0, 25).Select(i => (K: i * 0.5, Ln: ExpandingResonance.LogNumber(i * 0.5, G, tf))).MaxBy(v => v.Ln);
            double at = ExpandingResonance.LogNumber(k, G, tf);
            if (best.K == k) waves++;
            if (Math.Abs(best.Ln - ln) <= 1.5) sizes++;
            Console.WriteLine($"       g = {G * 1e-6:e1}: fastest wave k = {best.K} with ln n = {best.Ln:f1}; printed k = {k}, ln n = {ln} (ours at that k: {at:f1})");
        }
        Expect(sizes >= 10, $"ln n of the fastest wave within 1.5 of the printed value in {sizes} of {table.Length} rows (the same half-integer k in {waves}; neighbouring waves are nearly as fast)");
        Cost("one pixel at g = 1e-3", 400, i => ExpandingResonance.LogNumber(i * 0.02, 1000));
    }

    private static void Cost(string what, int count, Func<int, double> f)
    {
        double sink = 0;
        for (int i = 0; i < count / 10; i++) sink += f(i);
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < count; i++) sink += f(i);
        Console.WriteLine($"       {what}: {sw.Elapsed.TotalMicroseconds / count:f3} us on one thread{(double.IsNaN(sink) ? " " : "")}");
    }

    // ---- fractal starts ----

    private static void ClosedUniverse()
    {
        Console.WriteLine("Closed universe with two fields (Cornish & Levin 1996)");
        var s = Scene("closed-universe.txt", 60, 1e-12);
        int[] f = [FateOf(s, 0.4, -23.31), FateOf(s, 0.4, -23.32), FateOf(s, 0.4, -23.33)];
        string[] names = ["inflates", "collapses after a burst", "collapses"];
        Expect(f.Distinct().Count() == 3 && f.All(x => x >= 0), $"their three neighbouring starts have three fates: -23.31 {names[f[0]]}, -23.32 {names[f[1]]}, -23.33 {names[f[2]]}");
        // Einstein's constraint is not enforced by the integration: it must stay near 0 on its own.
        var state = new double[s.Model.Dimension];
        var o = s.Trace(1.0, -10, state);
        double E = s.EnergyAt(state, o.Time), scale = state[5] * state[5] + state[4] * state[4];
        Expect(Math.Abs(E) / scale < 1e-6, $"constraint at the end of one collapse: {E / scale:e1} of its largest term");
    }

    /// <summary>The hybrid model written independently of the text: e-folds as the clock, classical RK4 with a fixed share of the
    /// fastest swing. Returns 0 inflates, 1 / 2 the vacuum with s above / below 0.</summary>
    private static int HybridCheck(double p, double s, double M, double mu, double n2, double ne)
    {
        // Per e-fold: x' = u / H, u' = -3 u - V_x / H, H^2 = 8 pi / 3 (u^2/2 + w^2/2 + V), in Planck masses.
        double a = p, b = s, u = 0, w = 0, n = 0;
        double Rho(double x, double y, double p1, double p2) => (p1 * p1 + p2 * p2) / 2 + Math.Pow(1 - y * y / (M * M), 2) + x * x / (mu * mu) + x * x * y * y / (n2 * n2);
        (double, double, double, double) F(double x, double y, double p1, double p2)
        {
            double h = Math.Sqrt(8 * Math.PI / 3 * Rho(x, y, p1, p2));
            double vx = 2 * x / (mu * mu) + 2 * x * y * y / (n2 * n2), vy = -4 * y / (M * M) * (1 - y * y / (M * M)) + 2 * x * x * y / (n2 * n2);
            return (p1 / h, p2 / h, -3 * p1 - vx / h, -3 * p2 - vy / h);
        }
        for (int it = 0; it < 20_000_000; it++)
        {
            double rho = Rho(a, b, u, w);
            if (n > ne) return 0;
            if (rho < 1) return b > 0 ? 1 : 2;
            double fast = 2 * (a * a + b * b) / (n2 * n2) + 12 * b * b / Math.Pow(M, 4) + 4 / (M * M);
            double h = Math.Min(0.02, 0.02 * Math.Sqrt(8 * Math.PI / 3 * rho / fast));
            var (a1, b1, u1, w1) = F(a, b, u, w);
            var (a2, b2, u2, w2) = F(a + h / 2 * a1, b + h / 2 * b1, u + h / 2 * u1, w + h / 2 * w1);
            var (a3, b3, u3, w3) = F(a + h / 2 * a2, b + h / 2 * b2, u + h / 2 * u2, w + h / 2 * w2);
            var (a4, b4, u4, w4) = F(a + h * a3, b + h * b3, u + h * u3, w + h * w3);
            a += h / 6 * (a1 + 2 * a2 + 2 * a3 + a4); b += h / 6 * (b1 + 2 * b2 + 2 * b3 + b4);
            u += h / 6 * (u1 + 2 * u2 + 2 * u3 + u4); w += h / 6 * (w1 + 2 * w2 + 2 * w3 + w4);
            n += h;
        }
        return -1;
    }

    private static void Hybrid()
    {
        Console.WriteLine("Hybrid inflation starts (Clesse, Ringeval & Rocher 2009), M = 0.03, mu = 636, nu^2 = 6.36e-4");
        const double edge = 0.2;
        var s = Scene("hybrid.txt", 400, 1e-11);
        var rng = new Random(2190);
        const int probes = 300;
        var pts = Enumerable.Range(0, probes).Select(_ => (P: (rng.NextDouble() * 2 - 1) * edge, S: (rng.NextDouble() * 2 - 1) * edge)).ToArray();
        int same = 0, near = 0;
        Parallel.For(0, probes, i =>
        {
            var (p, q) = pts[i];
            int f = FateOf(s, p, q);
            if (f == HybridCheck(p, q, 0.03, 636, 6.36e-4, 60)) Interlocked.Increment(ref same);
            else if (FateOf(s, p + 1e-6, q) != f || FateOf(s, p - 1e-6, q) != f || FateOf(s, p, q + 1e-6) != f || FateOf(s, p, q - 1e-6) != f) Interlocked.Increment(ref near);
        });
        Expect(same + near == probes && same > 0.95 * probes, $"{same} of {probes} random fates equal a separate integration with e-folds as the clock; {near} more lie within 1e-6 of a boundary");

        // Their measure: the share of starts whose neighbours at +-d along phi do not all agree on "inflates".
        double[] ds = [1e-6, 1e-5, 1e-4, 1e-3, 1e-2];
        int[] counts = [60_000, 40_000, 20_000, 10_000, 10_000];
        var share = new double[ds.Length];
        long inside = 0, all = 0;
        var fast = Scene("hybrid.txt", 400, 1e-9);
        for (int k = 0; k < ds.Length; k++)
        {
            int split = 0; int n = counts[k]; double d = ds[k]; int seed = 100 * k;
            Parallel.For(0, 64, part =>
            {
                var r = new Random(seed + part);
                int mine = 0, hit = 0, m = n / 64;
                for (int i = 0; i < m; i++)
                {
                    double p = (r.NextDouble() * 2 - 1) * edge, q = (r.NextDouble() * 2 - 1) * edge;
                    bool a = FateOf(fast, p, q) == 0, b = FateOf(fast, p + d, q) == 0, c = FateOf(fast, p - d, q) == 0;
                    if (a) hit++;
                    if (a != b || a != c) mine++;
                }
                Interlocked.Add(ref split, mine); Interlocked.Add(ref inside, hit); Interlocked.Add(ref all, m);
            });
            share[k] = split / (double)(n / 64 * 64);
        }
        for (int k = 0; k < ds.Length; k++) Console.WriteLine($"       d = {ds[k]:e0}: f = {share[k]:f5} +- {Math.Sqrt(share[k] / counts[k]):f5}" + (k > 0 ? $"   slope {Math.Log10(share[k] / share[k - 1]):f3}" : ""));
        double alpha = Slope(ds.Take(4).ToArray(), share.Take(4).ToArray());
        Expect(Math.Abs(2 - alpha - 1.20) < 0.05, $"border of the inflating starts: D = 2 - {alpha:f3} = {2 - alpha:f3} (paper: 1.20)");
        Console.WriteLine($"       share of starts that inflate: {100.0 * inside / all:f1} % (paper: up to 15 % outside the valley)");
    }

    /// <summary>Is the border fractal all the way down? Finds points of the border along a line and counts, in ever smaller
    /// windows round each, how often the fate changes: once means a smooth border.</summary>
    private static double[] Zoom(string file, double maxTime, (double X, double Y) from, (double X, double Y) to, bool onlyInflates, double[] windows)
    {
        var s = Scene(file, maxTime, 1e-12);
        int At(double u) { int f = FateOf(s, from.X + (to.X - from.X) * u, from.Y + (to.Y - from.Y) * u); return onlyInflates ? (f == 0 ? 1 : 0) : f; }
        const int n = 4096, points = 96, w = 48;
        var fate = new int[n];
        Parallel.For(0, n, i => fate[i] = At((i + 0.5) / n));
        var pick = new Random(5);
        int[] edges = [.. Enumerable.Range(0, n - 1).Where(i => fate[i] != fate[i + 1]).OrderBy(_ => pick.Next()).Take(points)];
        var place = new double[edges.Length];
        Parallel.For(0, edges.Length, k =>
        {
            var r = new Random(k);
            double a = (edges[k] + 0.5) / n, b = (edges[k] + 1.5) / n;
            while (b - a > 1e-14) { double m = a + (b - a) * (0.25 + 0.5 * r.NextDouble()); if (At(m) == fate[edges[k]]) a = m; else b = m; }
            place[k] = (a + b) / 2;
        });
        var mean = new double[windows.Length];
        for (int j = 0; j < windows.Length; j++)
        {
            int changes = 0, once = 0;
            Parallel.For(0, edges.Length, k =>
            {
                int c = 0, last = -9;
                for (int i = 0; i < w; i++) { int f = At(place[k] + windows[j] * ((i + 0.5) / w - 0.5)); if (last != -9 && f != last) c++; last = f; }
                Interlocked.Add(ref changes, c); if (c == 1) Interlocked.Increment(ref once);
            });
            mean[j] = changes / (double)edges.Length;
            Console.WriteLine($"       window {windows[j]:e0} of the line: {mean[j]:f2} changes on average, one single change in {100 * once / edges.Length} % of {edges.Length}");
        }
        return mean;
    }

    private static void Depth()
    {
        double[] windows = [1e-3, 1e-5, 1e-7, 1e-9, 1e-11];
        Console.WriteLine("How deep the borders stay fractal: hybrid inflation, inflates or not");
        double[] a = Zoom("hybrid.txt", 400, (0, 0.2), (0.2, 0.05), true, windows);
        Console.WriteLine("  hybrid inflation, all three fates");
        double[] b = Zoom("hybrid.txt", 400, (0, 0.2), (0.2, 0.05), false, windows);
        Expect(a[^2] < 1.1 && b[^1] < 1.2 && b[0] > 2, "hybrid: folded at large scale, smooth at small scale (friction only takes energy away: doubly transient chaos)");
        Console.WriteLine("  closed universe, inflates or not");
        double[] c = Zoom("closed-universe.txt", 60, (0, -23), (1.5, -20), true, windows);
        Expect(c.Min() > 2.5, "closed universe: as folded at 1e-11 of the line as at 1e-3 (a shrinking universe gives energy back)");
    }

    private static double Slope(double[] x, double[] y)
    {
        int n = x.Length; double sx = 0, sy = 0, sxx = 0, sxy = 0;
        for (int i = 0; i < n; i++) { double a = Math.Log(x[i]), b = Math.Log(y[i]); sx += a; sy += b; sxx += a * a; sxy += a * b; }
        return (n * sxy - sx * sy) / (n * sxx - sx * sx);
    }

    // ---- the billiard ----

    private static void Billiard()
    {
        Console.WriteLine("Preheating billiard (Bond, Frolov, Huang & Kofman 2009), g^2/l = 2");
        var chart = FloquetChart.Lame(400);
        double mu = chart.Rate(0, 2), shift = mu * FloquetChart.LamePeriod;
        Expect(Math.Abs(mu - 0.235) < 1e-3, $"growth rate of the uniform field: {mu:f5} (paper: 0.235, three digits)");
        // While y is small it is exp(mu t) times a periodic function: one period of x later, the same start scaled by exp(mu T).
        // Chaos after that forgets it again, so only starts that find an arm (length 2) within 40 of the growth stage are asked.
        const double from = -14;
        var s = Scene("billiard.txt", -from / mu + 40, 1e-13, (2, 2.0));
        var longer = Scene("billiard.txt", -from / mu + 60, 1e-13, (2, 2.0));
        const int n = 400;
        int asked = 0, same = 0; double worst = 0; var gate = new object();
        Parallel.For(0, n, i =>
        {
            var end = new double[s.Model.Dimension];
            double L = from + shift * i / n;
            var a = s.Trace(L, 0, end);
            if (a.Gate < 0) return;
            var b = longer.Trace(L - shift, 0, end);
            double off = Math.Abs(b.Time - a.Time - FloquetChart.LamePeriod);
            lock (gate) { asked++; if (a.Gate == b.Gate && off < 0.01) { same++; worst = Math.Max(worst, off); } }
        });
        Expect(asked > n / 4 && same > 0.98 * asked, $"starts L and L - mu T = L - {shift:f4}: {same} of {asked} enter the same arm, one period T = 7.416 later (to {worst:e1})");
    }

    // ---- single-field models and the data ----

    /// <summary>Measurements used as the band. Each one names its paper; none is a likelihood.</summary>
    internal static readonly (string Name, double Ns, double Sigma, double RMax)[] Bands =
    [
        ("CMB: Planck + SPT + ACT + BICEP/Keck (Balkenhol et al., arXiv:2512.10613)", 0.9682, 0.0032, 0.034),
        ("the same + DESI BAO", 0.9728, 0.0029, 0.035),
        ("Planck 2018 alone (X, Eq. 13), r from BK18", 0.9649, 0.0042, 0.036),
    ];

    private static void Models()
    {
        Console.WriteLine("Single-field models: n_s and r at N e-folds before the end");
        double c = Math.Sqrt(2.0 / 3);
        (string Name, Func<double, double> V, Func<double, double> D, double Start)[] models =
        [
            ("R^2 (Starobinsky)", x => Math.Pow(1 - Math.Exp(-c * x), 2), x => 2 * c * Math.Exp(-c * x) * (1 - Math.Exp(-c * x)), 5.7),
            ("phi^2", x => x * x, x => 2 * x, 17.5),
            ("phi^(2/3)", x => Math.Pow(x, 2.0 / 3), x => 2.0 / 3 * Math.Pow(x, -1.0 / 3), 10.3),
        ];
        foreach (var (name, v, d, start) in models)
        {
            var run = new Inflation(v, d, start);
            foreach (double N in new[] { 50.0, 60.0 })
            {
                var (ns, r) = run.SlowRoll(N);
                var (ens, er) = run.Spectra(N);
                string large = name.StartsWith('R') ? $"1 - 2/N = {1 - 2 / N:f4}, 12/N^2 = {12 / (N * N):f5}" : "";
                Console.WriteLine($"       {name,-18} N = {N}: slow roll n_s {ns:f4} r {r:f5}; spectra solved n_s {ens:f4} r {er:f5}   {large}");
                if (name.StartsWith('R')) Expect(Math.Abs(ens - (1 - 2 / N)) < 3 * Math.Log(N) / (N * N) && er < 12 / (N * N) && er > 0.7 * 12 / (N * N), "near the large-N limit of Planck 2018 X, Eq. 48, r a little below it");
            }
        }
        // Exactly solvable (Lucchin & Matarrese 1985; Stewart & Lyth 1993): V = exp(-l x) expands as t^p, p = 2/l^2, and has n_s = 1 - 2/(p - 1), r = 16/p to all orders.
        foreach (double p in new[] { 50.0, 20.0 })
        {
            double l = Math.Sqrt(2 / p);
            var run = new Inflation(x => Math.Exp(-l * x), x => -l * Math.Exp(-l * x), 0, 40);
            var (ns, r) = run.Spectra(20);
            Expect(Math.Abs(ns - (1 - 2 / (p - 1))) < 2e-5 && Math.Abs(r - 16 / p) < 2e-5, $"exponential potential, p = {p}: n_s {ns:f6} (exact {1 - 2 / (p - 1):f6}), r {r:f6} (exact {16 / p:f6})");
        }
        // Energy scale: V = (3 pi^2 / 2) A_s r M_Pl^4 (Planck 2018 X, Eq. 32).
        double mpl = 2.435e18, v4 = Math.Pow(1.5 * Math.PI * Math.PI * Math.Exp(3.044) * 1e-10 * 0.036, 0.25) * mpl;
        Expect(Math.Abs(v4 / 1.4e16 - 1) < 0.03, $"energy scale at r = 0.036: V^(1/4) = {v4:e3} GeV");
        foreach (var b in Bands) Console.WriteLine($"       R^2 at N = 51 against {b.Name}: {(1 - 2.0 / 51 - b.Ns) / b.Sigma:f1} sigma in n_s");
    }

    // ---- primordial -> today ----

    /// <summary>Planck 2018 VI, Table 2, TT,TE,EE+lowE+lensing.</summary>
    private static MatterSpectrum Planck2018() => new(0.02237, 0.1200, 67.36, 3.044, 0.9649);

    private static void Matter()
    {
        Console.WriteLine("From inflation's spectrum to matter today (Eisenstein & Hu 1998)");
        var m = Planck2018();
        double s8 = m.Sigma(8), sm = m.Sigma(8, smooth: true);
        Expect(Math.Abs(s8 / 0.8111 - 1) < 0.04, $"sigma_8 = {s8:f4} (without baryon waves {sm:f4}); Planck 2018 VI gives 0.8111 with neutrinos of 0.06 eV and a Boltzmann code");
        Console.WriteLine($"       Omega_m {m.OmegaM:f4}, growth {m.Growth():f4}, sound horizon {m.SoundHorizon:f1} Mpc");
        double worst = 0;
        for (double k = 1e-4; k < 20; k *= 1.05) worst = Math.Max(worst, Math.Abs(m.Smooth(k) / m.Transfer(k) - 1));
        Console.WriteLine($"       the short form differs from the full one by at most {100 * worst:f1} % for k = 1e-4 ... 20 per Mpc");
        foreach (double r in new[] { 1.0, 8, 30, 100 }) Console.WriteLine($"       rms density in spheres of {r} Mpc/h: {m.Sigma(r):f4}");
    }

    // ---- lattice ----

    private static void Lattice()
    {
        Console.WriteLine("Preheating on a grid, V = x^4/4 + g x^2 y^2/2");
        var chart = FloquetChart.Lame(400);
        // One standing wave at a time, so small that it does not act back: growth over whole periods against the chart.
        foreach (var (g, waves) in new[] { (1.0, 1), (3.0, 2), (2.0, 1) })
        {
            const int n = 32; const int steps = 400;
            double target = g == 3 ? 1.615 : 0.228, box = 2 * Math.PI * waves / Math.Sqrt(target), dt = FloquetChart.LamePeriod / steps;
            var l = new PreheatLattice(n, box, g);
            for (int z = 0; z < n; z++) for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) l.Y[(z * n + y) * n + x] = 1e-10 * Math.Cos(2 * Math.PI * waves * x / n);
            double k2 = Math.Pow(2 / l.Dx * Math.Sin(Math.PI * waves / n), 2);   // the grid's own wave number
            // The start also excites the wave that dies away; wait until it is gone (a slow resonance needs longer).
            double want = chart.Rate(k2, g);
            int wait = (int)Math.Ceiling(4 / (want * FloquetChart.LamePeriod));
            l.Step(dt, wait * steps); double b0 = Size(l);
            l.Step(dt, 3 * steps); double rate = Math.Log(Size(l) / b0) / (3 * FloquetChart.LamePeriod);
            Expect(Math.Abs(rate / want - 1) < 0.005, $"g^2/l = {g}, k^2 = {k2:f4}: wave grows at {rate:f5}, chart {want:f5}");
        }
        const int side = 64;
        var run = Seeded(side, 2 * Math.PI / 0.35, 2, 1e-6, 2190);
        double e0 = run.Energy(), step = 0.4 * run.Dx / Math.Sqrt(3);
        var sw = Stopwatch.StartNew();
        int count = (int)(120 / step);
        run.Step(step, count);
        double cell = sw.Elapsed.TotalNanoseconds / count / run.X.Length;
        Expect(Math.Abs(run.Energy() / e0 - 1) < 0.01, $"64^3 to t = 120 (through the violent stage): energy kept to {run.Energy() / e0 - 1:e1}; y rms {Size(run):f3}");
        Console.WriteLine($"       {count} steps, {sw.Elapsed.TotalSeconds:f1} s, {cell:f1} ns a cell and step on {Environment.ProcessorCount} threads");
    }

    private static double Size(PreheatLattice l) { double s = 0; foreach (double v in l.Y) s += v * v; return Math.Sqrt(s / l.Y.Length); }

    /// <summary>Weak white noise in both fields: only waves inside a resonance band grow, so the grid does not choose the pattern.</summary>
    private static PreheatLattice Seeded(int side, double box, double g, double noise, int seed)
    {
        var l = new PreheatLattice(side, box, g);
        double[] a = CosmicWeb.Zeldovich.WhiteNoise(seed, side), b = CosmicWeb.Zeldovich.WhiteNoise(seed + 1, side);
        for (int i = 0; i < a.Length; i++) { l.X[i] += noise * a[i]; l.Y[i] += noise * b[i]; }
        return l;
    }
}
