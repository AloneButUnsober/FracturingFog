// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2478 (spike): does tension change the dimension and the Wada property of the exit basins? Seen from the middle, a direction is coloured by the
// opening through which its path leaves; the boundary between the colours is measured against the tension T (EowBranes.Tension.cs).
//   bentfour     four touching holes: dimension by counting along random arcs and by pairs of neighbours (Grebogi, McDonald, Ott & Yorke 1983)
//   bentcontact  four touching holes: what is seen round the direction of a contact point
//   bentopenings four touching holes: how many openings meet at a boundary point
//   bentthree    three holes apart, in the plane of their centres: direct count against closed paths (McCluskey & Manning 1983,
//                Jenkinson & Pollicott 2002)
//   bentview     the picture of the report
// Prior art: Lai, de Moura & Grebogi 2000 and Fernandez, Seoane & Sanjuan 2022, four repelling hills at the corners of a tetrahedron: the exits
// lose their common boundary when the hills stop touching. Tension does the same to the branes.
// Report: Docs/Technical/EOW-Branes-Spike.md, section 8.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.EowBranes;
using FracturingFog.FFMath;

namespace FracturingFog;

internal static partial class EowBranesProbe
{
    private const double GasketDimension = 1.305688;   // Apollonian gasket, McMullen 1998
    private const int MostBounces = 100_000, FirstLevel = 6;
    private static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 4) };

    private static Vec AnyDirection(Random r) { double z = 2 * r.NextDouble() - 1, a = 2 * Math.PI * r.NextDouble(), q = Math.Sqrt(1 - z * z); return new(q * Math.Cos(a), q * Math.Sin(a), z); }
    private static Vec InPlane(Random r) { double a = 2 * Math.PI * r.NextDouble(); return new(Math.Cos(a), Math.Sin(a), 0); }
    /// <summary>A random direction at right angles to v; in the plane of three holes one of the two there.</summary>
    private static Vec Across(Vec v, Random r, bool plane) { if (plane) return new(-v.Y, v.X, 0); Vec g = AnyDirection(r); return (g - g.Dot(v) * v).Unit(); }
    /// <summary>The path in the direction a + t b, with the sum in double-doubles.</summary>
    private static Landing Go(BentBranes m, Vec a, DD t, Vec b) => m.Follow(t * b.X + a.X, t * b.Y + a.Y, t * b.Z + a.Z, MostBounces);

    // ---- the tracer -------------------------------------------------------------------------------------------------------------------------

    private static void BentTracer()
    {
        const int rays = 200_000;
        foreach (var (name, m, angle, plane) in new[] { ("four touching", BentBranes.FourTouching(0), FourTouch, false), ("three at 110 degrees", BentBranes.ThreeInPlane(110, 0), 55 * Math.PI / 180, true) })
        {
            var mirrors = new MirrorPair(angle, [.. Enumerable.Range(0, m.N).Select(k => { var (x, y, z) = m.Axis(k); return new Vec(x, y, z).Unit(); })]);
            int differ = 0;
            Parallel.For(0, rays, Threads, i =>
            {
                var r = new Random(i); Vec v = plane ? InPlane(r) : AnyDirection(r);
                var a = Go(m, v, DD.Zero, v); Fate b = mirrors.Brane(v, 300);
                if (b.Exit >= 0 && b.Steps <= 15 && (a.Exit != b.Exit || a.Steps != b.Steps || a.First != b.First)) Interlocked.Increment(ref differ);
            });
            Expect(differ == 0, $"{name}, T = 0: {differ} of {rays} paths, up to 15 bounces, differ from the reflections in circles used for section 7");
        }
        foreach (double t in new[] { 0.1, 0.9 })
        {
            var m = BentBranes.FourTouching(t); int differ = 0;
            Parallel.For(0, rays / 2, Threads, i =>
            {
                Vec v = AnyDirection(new Random(i));
                var a = Go(m, v, DD.Zero, v); var b = m.Trace<Finest>(new(v.X), new(v.Y), new(v.Z), MostBounces, 1e100);
                if (a.Exit != b.Exit || a.Steps != b.Steps) Interlocked.Increment(ref differ);
            });
            Expect(differ == 0 && m.Returns == 0, $"four touching, T = {t}: {differ} of {rays / 2} paths differ from quad-doubles; paths that meet the same brane twice running: {m.Returns}");
        }
    }

    // ---- dimension --------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Random arcs, cut in halves again and again where neighbours leave through different openings or land far apart. counts[line, j] = pieces of
    /// length 2^-j left. A set of dimension D on the sphere gives 2^((D - 1) j) of them on an arc, one of dimension D on the circle 2^(D j).
    /// </summary>
    private static long[,] CountPieces(BentBranes m, int lines, int levels)
    {
        const int gaps = 4; const double cut = 0.05;                                    // 8 gaps or 0.2 give the same slopes
        bool plane = m.N == 3; var counts = new long[lines, levels + 1];
        static bool Open(Landing[] p) { for (int j = 0; j < gaps; j++) if (p[j].Exit != p[j + 1].Exit || p[j].Distance(p[j + 1]) > cut) return true; return false; }
        Parallel.For(0, lines, Threads, line =>
        {
            var r = new Random(77 + line); Vec a = plane ? InPlane(r) : AnyDirection(r), b = Across(a, r, plane);
            double w = 2.0 / (1 << FirstLevel); var now = new List<(double At, Landing[] P)>();
            for (int i = 0; i < 1 << FirstLevel; i++)
            {
                double x = -1 + w * i; var p = new Landing[gaps + 1];
                for (int j = 0; j <= gaps; j++) p[j] = Go(m, a, new(x + w * j / gaps), b);
                if (Open(p)) now.Add((x, p));
            }
            counts[line, FirstLevel] = now.Count;
            for (int level = FirstLevel + 1; level <= levels; level++)
            {
                var next = new List<(double, Landing[])>(); w /= 2;
                foreach (var (x0, p) in now)
                    for (int h = 0; h < 2; h++)
                    {
                        double x = x0 + h * w; var q = new Landing[gaps + 1];
                        for (int j = 0; j <= gaps; j++) q[j] = (j & 1) == 0 ? p[h * gaps / 2 + j / 2] : Go(m, a, new(x + w * j / gaps), b);
                        if (Open(q)) next.Add((x, q));
                    }
                now = next; counts[line, level] = now.Count;
            }
        });
        return counts;
    }

    /// <summary>Slope of log2 of the count per level, and the exponent p of a fit A + B 2^(p j): single crossings of smooth curves and a fractal part (de Moura &amp; Grebogi 2002, type II).</summary>
    private static (double Power, double Split) Slopes(double[] n, int from)
    {
        double power = Slope([.. Enumerable.Range(from, n.Length - from).Select(j => ((double)j, Math.Log2(n[j])))]), best = double.PositiveInfinity, split = 0;
        for (double p = -0.601; p < 0.6; p += 0.002)
        {
            double w0 = 0, w1 = 0, w2 = 0, v0 = 0, v1 = 0, e = 0;
            for (int j = from; j < n.Length; j++) { double x = Math.Pow(2, p * (j - from)), w = 1 / n[j]; w0 += w; w1 += w * x; w2 += w * x * x; v0++; v1 += x; }
            double det = w0 * w2 - w1 * w1, a = (v0 * w2 - v1 * w1) / det, b = (w0 * v1 - w1 * v0) / det;
            for (int j = from; j < n.Length; j++) { double d = n[j] - a - b * Math.Pow(2, p * (j - from)); e += d * d / n[j]; }
            if (e < best) { best = e; split = p; }
        }
        return (power, split);
    }

    private static double[] Total(long[,] counts, Func<int, int> line)
    {
        var n = new double[counts.GetLength(1)];
        for (int i = 0; i < counts.GetLength(0); i++) { int l = line(i); for (int j = 0; j < n.Length; j++) n[j] += counts[l, j]; }
        return n;
    }

    /// <summary>1 + both slopes from level 8, each with its spread when the arcs are drawn again at random.</summary>
    private static (double Power, double PowerError, double Split, double SplitError) ByArcs(long[,] counts)
    {
        var (p, s) = Slopes(Total(counts, i => i), 8); var r = new Random(1); int lines = counts.GetLength(0);
        var again = Enumerable.Range(0, 50).Select(_ => Slopes(Total(counts, _ => r.Next(lines)), 8)).ToArray();
        double Spread(Func<(double, double), double> f) { double mean = again.Average(f); return Math.Sqrt(again.Average(q => (f(q) - mean) * (f(q) - mean))); }
        return (1 + p, Spread(q => q.Item1), 1 + s, Spread(q => q.Item2));
    }

    /// <summary>The share of pairs a distance 2^-k apart that leave through different openings falls as 2^-(2 - D) k; k from 8 to 20.</summary>
    private static double ByPairs(BentBranes m, long pairs)
    {
        const int first = 8, last = 20, parts = 400; var differ = new long[last + 1];
        Parallel.For(0, parts, Threads, part =>
        {
            var r = new Random(5000 + part); var mine = new long[last + 1];
            for (long i = 0; i < pairs / parts; i++)
            {
                Vec v = AnyDirection(r), g = Across(v, r, false); int e = Go(m, v, DD.Zero, g).Exit;
                for (int k = first; k <= last; k++) if (Go(m, v, new(Math.ScaleB(1, -k)), g).Exit != e) mine[k]++;
            }
            lock (differ) for (int k = first; k <= last; k++) differ[k] += mine[k];
        });
        double n = 0, sx = 0, sy = 0, sxx = 0, sxy = 0;                                  // weighted by the number of pairs found
        for (int k = first; k <= last; k++) { double w = differ[k], y = Math.Log2(w / pairs); n += w; sx += w * k; sy += w * y; sxx += w * k * k; sxy += w * k * y; }
        return 2 + (n * sxy - sx * sy) / (n * sxx - sx * sx);
    }

    private static void BentFour()
    {
        Console.WriteLine("Four touching holes: dimension of the boundary between the openings against the tension");
        BentTracer();
        Console.WriteLine("     T    arcs, power law    arcs, smooth part apart    pairs      pieces per arc at 2^-8, 2^-16, 2^-24");
        var table = new List<(double T, double Arcs, double Pairs)>();
        foreach (var (t, lines) in new[] { (0.0, 400), (0.01, 400), (0.03, 500), (0.1, 700), (0.2, 1600), (0.3, 2500), (0.5, 5000), (0.7, 7000), (0.9, 8000) })
        {
            var m = BentBranes.FourTouching(t); var sw = Stopwatch.StartNew();
            var counts = CountPieces(m, lines, 28); var a = ByArcs(counts); double p = ByPairs(m, 60_000_000); var n = Total(counts, i => i);
            Console.WriteLine($"  {t,4:g}    {a.Power:f4} +- {a.PowerError:f4}    {a.Split:f3} +- {a.SplitError:f3}            {p:f4}     {n[8] / lines:f1}, {n[16] / lines:f1}, {n[24] / lines:f1}   ({sw.Elapsed.TotalSeconds:f0} s)");
            table.Add((t, a.Power, p));
        }
        Expect(Math.Abs(table[0].Arcs - GasketDimension) < 0.02 && Math.Abs(table[0].Pairs - GasketDimension) < 0.02, $"control, T = 0: {table[0].Arcs:f4} and {table[0].Pairs:f4}, gasket {GasketDimension}");
        double apart = table.Max(q => Math.Abs(q.Arcs - q.Pairs));
        Expect(apart < 0.05, $"the two methods differ by at most {apart:f3}");
        Expect(table.Zip(table.Skip(1)).All(q => q.Second.Arcs < q.First.Arcs && q.Second.Pairs < q.First.Pairs), "the dimension falls from each tension to the next");
        Expect(table[0].Arcs - table[1].Arcs < 0.03 && table[0].Pairs - table[1].Pairs < 0.03, $"no jump: T = 0.01 lies {table[0].Arcs - table[1].Arcs:f3} and {table[0].Pairs - table[1].Pairs:f3} below T = 0");
    }

    // ---- openings at a boundary point -------------------------------------------------------------------------------------------------------

    private static readonly double[] Radii = [1e-2, 1e-4, 1e-6, 1e-8];

    /// <summary>
    /// Halves the way between two directions with different openings down to 1e-15, then looks for openings at distances between r / 30 and r.
    /// Returns, for every radius, how many boundary points have k openings. first: colours by the first hole instead, which has no such boundary.
    /// </summary>
    private static int[,] OpeningsMet(BentBranes m, int points, bool first = false)
    {
        int Colour(Landing l) => first ? l.First : l.Exit;
        const int looks = 1500; bool plane = m.N == 3; var seen = new int[Radii.Length, 5];
        Parallel.For(0, points, Threads, p =>
        {
            var r = new Random(400 + p); Vec a, b; int ea, eb;
            do { a = plane ? InPlane(r) : AnyDirection(r); b = 0.03 * Across(a, r, plane); ea = Colour(Go(m, a, DD.Zero, b)); eb = Colour(Go(m, a, DD.One, b)); } while (ea == eb || ea < 0 || eb < 0);
            DD lo = DD.Zero, hi = DD.One;
            for (int k = 0; k < 45; k++) { DD mid = (lo + hi) * 0.5; if (Colour(Go(m, a, mid, b)) == ea) lo = mid; else hi = mid; }
            DD x = lo * b.X + a.X, y = lo * b.Y + a.Y, z = lo * b.Z + a.Z;
            for (int i = 0; i < Radii.Length; i++)
            {
                int met = 0;
                for (int j = 0; j < looks && met != (1 << m.N) - 1; j++)
                {
                    Vec g = Radii[i] * Math.Pow(30, -r.NextDouble()) * (plane ? InPlane(r) : AnyDirection(r));
                    int e = Colour(m.Follow(x + g.X, y + g.Y, z + g.Z, 20_000)); if (e >= 0) met |= 1 << e;
                }
                Interlocked.Increment(ref seen[i, BitOperations.PopCount((uint)met)]);
            }
        });
        return seen;
    }

    private static string Shares(int[,] seen, int points, int all) =>
        string.Join("   ", Enumerable.Range(0, Radii.Length).Select(i => string.Join(" / ", Enumerable.Range(2, all - 1).Select(k => $"{100.0 * seen[i, k] / points:f0}"))));

    private static void BentContact()
    {
        Console.WriteLine("Four touching holes: round the direction of a contact point");
        foreach (double t in new[] { 0, 0.003, 0.01, 0.03, 0.1, 0.3, 0.5, 0.9 })
        {
            // Holes 0 and 1 touch in the direction (1, 0, 0); openings 2 and 3 lie beside that point. The mirror plane through both holes holds the
            // boundary between those two openings: directions in it, up to an angle "edge" from the contact point, run off into the point itself.
            var m = BentBranes.FourTouching(t); object gate = new(); const double diagonal = Math.PI / 4;
            int cap = t == 0 ? 3000 : MostBounces;                                      // without tension the number of bounces grows as 1 / distance
            Landing Look(double e, double f) => m.Follow(DD.One, new(e * Math.Cos(f)), new(e * Math.Sin(f)), cap);
            if (t == 0)
            {
                double nearest = 1;
                Parallel.For(0, 400, Threads, i => { var r = new Random(i); for (int j = 0; j < 1000; j++) { double e = Math.Pow(10, -3 * r.NextDouble()); if (Look(e, 2 * Math.PI * r.NextDouble()).Exit is 0 or 1) lock (gate) nearest = Math.Min(nearest, e); } });
                Expect(nearest < 1.2e-3, $"T = 0: a third opening is seen as near as we look ({nearest:e2})"); continue;
            }
            var sw = Stopwatch.StartNew(); double lo = 0, hi = 1;
            for (int k = 0; k < 50; k++) { double e = 0.5 * (lo + hi); var z = Look(e, diagonal); if (z.Exit < 0 || z.Q2 + z.Q3 > 1 - 1e-6) lo = e; else hi = e; }
            double edge = lo, first = 10; int two = 0, third = 0, undecided = 0;
            Parallel.For(0, 400, Threads, i =>
            {
                var r = new Random(9000 + i); int own = 0, other = 0, open = 0; double near = 10;
                for (int j = 0; j < 500; j++)
                {
                    // half of the looks anywhere in the disc, half close to the mirror plane, where third openings come nearest
                    bool any = (j & 1) == 0; double e = (any ? 1 : 1.5) * Math.Sqrt(r.NextDouble());
                    double f = any ? 2 * Math.PI * r.NextDouble() : diagonal + (r.Next(2) == 0 ? 0 : Math.PI) + (r.Next(2) * 2 - 1) * Math.Pow(10, -6 * r.NextDouble());
                    int x = Look(e * edge, f).Exit;
                    if (x is 0 or 1) near = Math.Min(near, e);
                    if (e < 0.999) { if (x < 0) open++; else if (x < 2) other++; else own++; }
                }
                lock (gate) { two += own; third += other; undecided += open; first = Math.Min(first, near); }
            });
            Expect(third == 0 && first < 1.1, $"T = {t}: run-off into the point up to {edge:e2} = {edge / t:f2} T; {two} looks inside see the two openings beside it, {third} another, {undecided} undecided; first third opening at {first:f3} of that angle ({sw.Elapsed.TotalSeconds:f0} s)");
        }
    }

    private static void BentOpenings()
    {
        Console.WriteLine("Four touching holes: openings met within " + string.Join(", ", Radii.Select(r => r.ToString("g"))) + " of a boundary point: % of the points with 2 / 3 / 4");
        var wrong = OpeningsMet(BentBranes.FourTouching(0), 100, true);
        Expect(Enumerable.Range(1, Radii.Length - 1).All(i => wrong[i, 4] == 0), $"control, must fail: coloured by the first hole, {wrong[Radii.Length - 1, 4]} of 100 points have all four");
        foreach (double t in new[] { 0, 0.01, 0.1, 0.3, 0.5, 0.9 })
        {
            const int points = 100; var sw = Stopwatch.StartNew(); var seen = OpeningsMet(BentBranes.FourTouching(t), points); int last = Radii.Length - 1;
            string row = $"T = {t,-4:g}  {Shares(seen, points, 4)}   ({sw.Elapsed.TotalSeconds:f0} s)";
            if (t == 0) Expect(Enumerable.Range(0, Radii.Length).All(i => seen[i, 4] >= 0.98 * points), row + "   (control: 4 everywhere)");
            else Expect(seen[last, 2] > 0 && seen[last, 2] >= seen[0, 2], row);
        }
    }

    // ---- three holes ------------------------------------------------------------------------------------------------------------------------

    private static void BentThree()
    {
        Console.WriteLine("Three holes of 110 degrees, in the plane of their centres: dimension on the circle against the tension");
        double touch = Math.Tanh(BentBranes.ThreeInPlane(110, 0).Distance / 2);
        Console.WriteLine($"  the branes touch each other at T = {-touch:f4}\n     T     arcs    closed paths (words up to 15, 17)   openings met, % of the points with 2 / 3 within {string.Join(", ", Radii.Select(r => r.ToString("g")))}");
        double[] tensions = [-0.3, -0.25, -0.2, -0.18, -0.15, -0.1, -0.05, 0, 0.05, 0.1, 0.3, 0.6, 0.9];
        int[] levels = [14, 15, 16, 16, 17, 18, 18, 19, 19, 20, 22, 24, 26];             // so that every row has about the same number of pieces
        var closed = new ClosedPaths[tensions.Length]; Parallel.For(0, tensions.Length, Threads, i => closed[i] = new(110, tensions[i], 17));
        var arcs = new double[tensions.Length]; var limit = new double[tensions.Length]; double apart = 0; int bad = 0;
        for (int i = 0; i < tensions.Length; i++)
        {
            var m = BentBranes.ThreeInPlane(110, tensions[i]);
            var n = Total(CountPieces(m, 60, levels[i]), k => k);
            arcs[i] = Slope([.. Enumerable.Range(8, n.Length - 8).Select(j => ((double)j, Math.Log2(n[j])))]);
            double shorter = closed[i].Dimension(15); limit[i] = closed[i].Dimension(17); bool settled = Math.Abs(shorter - limit[i]) < 0.002;
            if (settled) apart = Math.Max(apart, Math.Abs(arcs[i] - limit[i]));
            const int points = 100; var seen = OpeningsMet(m, points); for (int k = 0; k < Radii.Length; k++) bad += points - seen[k, 3];
            Console.WriteLine($"  {tensions[i],5:g}   {arcs[i]:f4}   {(settled ? $"{shorter:f5} {limit[i]:f5}" : "not settled    ")}     {Shares(seen, points, 3)}");
        }
        double d = BentBranes.ThreeInPlane(110, 0).Distance, worst = 0;
        for (int i = 0; i < tensions.Length; i++) worst = Math.Max(worst, Math.Abs(0.5 * Math.Log(closed[i].Shortest) - Math.Acosh(Math.Cosh(d) + tensions[i] * Math.Sinh(d))));
        Expect(worst < 1e-9, $"stretching between two branes is arcosh(cosh d + T sinh d) per bounce, off by {worst:e1}");
        Expect(closed.Sum(c => c.Lost + c.Blocked) == 0, $"{closed.Sum(c => c.Words):n0} closed paths found, none lost and none cut by the third brane");
        int zero = Array.IndexOf(tensions, 0);
        Expect(Math.Abs(limit[zero] - Table12[109]) < 1e-5 && Math.Abs(arcs[zero] - Table12[109]) < 0.02, $"control, T = 0: {limit[zero]:f6} and {arcs[zero]:f4}, McMullen 1998 {Table12[109]}");
        Expect(apart < 0.02, $"the two methods differ by at most {apart:f4} where the closed paths settle");
        Expect(arcs.Zip(arcs.Skip(1)).All(q => q.Second < q.First), "the dimension falls from each tension to the next");
        Expect(bad == 0, $"all three openings at every boundary point, tension and radius ({bad} exceptions)");
        // A kink would show as a step in the slope. Slopes between neighbouring tensions, closed paths where settled:
        Console.WriteLine("  slope dD/dT between neighbours: " + string.Join(", ", Enumerable.Range(0, tensions.Length - 1).Select(i => $"{(arcs[i + 1] - arcs[i]) / (tensions[i + 1] - tensions[i]):f2}")));
    }

    // ---- picture ----------------------------------------------------------------------------------------------------------------------------

    /// <summary>bent-openings: the view from the middle towards a contact point, coloured by opening, at T = 0, 0.1 and 0.5.</summary>
    private static void BentView()
    {
        const int side = 620;
        uint[] View(double t)
        {
            var m = BentBranes.FourTouching(t);
            return Panel(side, 1.15, (x, y) =>
            {
                Vec v = Vec.FromPlane(new(x, y)); var e = m.Follow(new(-v.Z), new(v.X), new(v.Y), 2000);
                return e.Exit < 0 ? 0xFFFFFFFFu : Hue(e.Exit, Math.Max(0.4, 1.05 - 0.07 * e.Steps));
            });
        }
        SaveRow("bent-openings", side, View(0), View(0.1), View(0.5));
    }
}
