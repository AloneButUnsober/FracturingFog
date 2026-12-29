// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2191 (spike): --eowbranesprobe [table|transition|four|measure|images|tension|slits|app|mirrors|bentfour|bentcontact|bentopenings|bentthree|bentview|map|view|texts]...
// End-of-the-world branes over several boundaries as reflection groups (EowBranes.cs): the dimension of the limit set by independent methods,
// sums over images, tension. Default: every check up to mirrors, under a minute. The bent ones (#2478, tension and basins) take a minute each. Pictures go to %TEMP%/ff-eowbranes.
// Report: Docs/Technical/EOW-Branes-Spike.md.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using FracturingFog.EowBranes;

namespace FracturingFog;

internal static partial class EowBranesProbe
{
    private static readonly string[] AllChecks = ["table", "transition", "four", "measure", "images", "tension", "slits", "app", "mirrors"];
    private static bool s_failed;

    public static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var words = args.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (words.Count == 0) words = [.. AllChecks];
        if (words.Contains("table")) Table();
        if (words.Contains("transition")) Transition();
        if (words.Contains("four")) Four();
        if (words.Contains("measure")) Measure();
        if (words.Contains("images")) ImageSums();
        if (words.Contains("tension")) Tension();
        if (words.Contains("slits")) Slits();
        if (words.Contains("app")) Shipped();
        if (words.Contains("mirrors")) Mirrors();
        if (words.Contains("bentfour")) BentFour();
        if (words.Contains("bentcontact")) BentContact();
        if (words.Contains("bentopenings")) BentOpenings();
        if (words.Contains("bentthree")) BentThree();
        if (words.Contains("bentview")) BentView();
        if (words.Contains("view")) { View(); MirrorViews(); }
        if (words.Contains("map")) Map();
        if (words.Contains("texts")) Texts();
        return s_failed ? 1 : 0;
    }

    private static void Expect(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        s_failed |= !ok;
    }

    // McMullen 1998, Table 12: dimension against the angle of the arc in degrees, 1 to 119.
    private static readonly double[] Table12 =
    [
        0.06550651, 0.07538293, 0.08267478, 0.08876751, 0.09414988, 0.09905804, 0.10362620, 0.10793886, 0.11205308, 0.11600945,
        0.11983805, 0.12356187, 0.12719898, 0.13076388, 0.13426843, 0.13772248, 0.14113438, 0.14451124, 0.14785921, 0.15118368,
        0.15448941, 0.15778064, 0.16106117, 0.16433446, 0.16760366, 0.17087168, 0.17414119, 0.17741472, 0.18069460, 0.18398306,
        0.18728221, 0.19059405, 0.19392052, 0.19726349, 0.20062475, 0.20400606, 0.20740915, 0.21083570, 0.21428737, 0.21776581,
        0.22127266, 0.22480954, 0.22837808, 0.23197992, 0.23561668, 0.23929002, 0.24300162, 0.24675315, 0.25054633, 0.25438290,
        0.25826464, 0.26219335, 0.26617088, 0.27019914, 0.27428006, 0.27841564, 0.28260792, 0.28685903, 0.29117113, 0.29554648,
        0.29998740, 0.30449628, 0.30907563, 0.31372802, 0.31845614, 0.32326275, 0.32815077, 0.33312320, 0.33818318, 0.34333400,
        0.34857906, 0.35392195, 0.35936641, 0.36491635, 0.37057588, 0.37634931, 0.38224116, 0.38825619, 0.39439942, 0.40067613,
        0.40709188, 0.41365257, 0.42036442, 0.42723402, 0.43426838, 0.44147493, 0.44886156, 0.45643671, 0.46420936, 0.47218913,
        0.48038631, 0.48881197, 0.49747800, 0.50639724, 0.51558356, 0.52505200, 0.53481894, 0.54490222, 0.55532142, 0.56609805,
        0.57725587, 0.58882126, 0.60082369, 0.61329624, 0.62627635, 0.63980676, 0.65393666, 0.66872334, 0.68423436, 0.70055063,
        0.71777084, 0.73601807, 0.75545018, 0.77627694, 0.79879030, 0.82342329, 0.85087982, 0.88248407, 0.92152480,
    ];

    private static void Table()
    {
        Console.WriteLine("Three equal boundaries: dimension against the angle of the arc (McMullen 1998, Table 12)");
        var sw = Stopwatch.StartNew();
        double worst = 0; int at = 0, exact = 0;
        for (int deg = 1; deg <= 119; deg++)
        {
            double d = new DimensionOperator(ReflectionGroup.Ring(3, deg * Math.PI / 180), deg < 100 ? 12 : 24, deg < 100 ? 2 : 3).Dimension(Table12[deg - 1] * 1.03, 1e-11), e = Math.Abs(d - Table12[deg - 1]);
            if (e < 6e-9) exact++;
            if (e > worst) { worst = e; at = deg; }
        }
        Expect(worst < 8e-9, $"operator: {exact} of 119 values equal to all 8 digits, the largest difference {worst:e1} at {at} degrees; {sw.ElapsedMilliseconds} ms");
        foreach (int deg in new[] { 30, 60, 90, 110 })
        {
            sw.Restart();
            var a = new EigenvalueAlgorithm(ReflectionGroup.Ring(3, deg * Math.PI / 180), 1e-6); double d = a.Dimension(Table12[deg - 1] * 1.02);
            Console.WriteLine($"       McMullen's algorithm, {deg} degrees, discs below 1e-6: {a.Blocks} blocks, {d:f8} (table {Table12[deg - 1]:f8}); {sw.ElapsedMilliseconds} ms");
        }
    }

    private static void Transition()
    {
        Console.WriteLine("Where the branes join: the double y^n = z (z - 1) / (z - x) at x = 1/2 (Dong et al. 2018)");
        foreach (double x in new[] { 0.1, 0.5, 0.9 })
        {
            var (arc, q, _, left) = ReplicaSurface.Uniformise(2, x);
            double want = Math.Exp(-Math.PI * EllipticK(1 - x) / EllipticK(x));
            Console.WriteLine($"       n = 2, x = {x}: q {q:e10}, nome of the torus {want:e10}, tan^2(theta/2) {Math.Pow(Math.Tan(arc / 4), 2):e10}; left over {left:e1}");
        }
        foreach (int n in new[] { 2, 3, 4, 5, 6, 8, 12, 16 })
        {
            var (arc, q, _, left) = ReplicaSurface.Uniformise(n, 0.5);
            var g = ReflectionGroup.Ring(n, arc);
            double gap = Hole.Gap(g.Holes[0], g.Holes[1]);
            double d = n == 2 ? 0 : new DimensionOperator(g, 10, n < 7 ? 2 : 1).Dimension(0.3);
            Console.WriteLine($"       n = {n}: arc {arc * 180 / Math.PI:f6} degrees, distance of neighbouring branes {gap:f6}, delta {d:f9}; left over {left:e1}");
            if (n == 2) Expect(Math.Abs(gap - Math.PI) < 1e-6, "two boundaries: the branes join at distance pi");
            if (n == 3) Expect(Math.Abs(d - 0.189124003) < 1e-9, "three boundaries: delta of genus 2 at x = 1/2, 0.189124003 in Dong et al. 2018");
        }
    }

    // ---- more boundaries ----

    private static readonly (double, double, double)[] Tetrahedron =
        [(Math.Sqrt(8) / 3, 0, 1.0 / 3), (-Math.Sqrt(2) / 3, Math.Sqrt(2.0 / 3), 1.0 / 3), (-Math.Sqrt(2) / 3, -Math.Sqrt(2.0 / 3), 1.0 / 3), (0, 0, -1)];

    /// <summary>Four equal caps at the corners of a tetrahedron; touching at arccos(1 / sqrt 3) = 54.7356 degrees.</summary>
    private static ReflectionGroup Tetra(double angle) => ReflectionGroup.Caps(angle, Tetrahedron);

    private static void Four()
    {
        Console.WriteLine("Four and more boundaries");
        // Three circles have a common perpendicular circle, and every reflection keeps it: dust on a circle.
        var rng = new Random(2191); double off = 0; int tried = 0;
        while (tried < 200)
        {
            Hole H() => new(rng.NextDouble() * 10, rng.NextDouble() * 10, 0.2 + rng.NextDouble());
            var three = new ReflectionGroup(H(), H(), H());
            if (!(three.SmallestGap() > 0.05)) continue;
            var (c, r2) = ReflectionGroup.Perpendicular(three.Holes[0], three.Holes[1], three.Holes[2]);
            if (Math.Abs(r2) > 1e6) continue;
            tried++;
            if (r2 <= 0) { off = double.NaN; break; }
            // A point of the dust: the limit of a random word.
            Complex z = three.Holes[0].Centre; int last = 0;
            for (int k = 0; k < 60; k++) { int i = rng.Next(3); if (i == last) i = (i + 1) % 3; z = three.Holes[i].Reflect(z); last = i; }
            off = Math.Max(off, Math.Abs((z - c).Magnitude / Math.Sqrt(r2) - 1));
        }
        Expect(off < 1e-9, $"200 random triples of disjoint circles: dust on the common perpendicular circle to {off:e1}");
        double worst = 0;
        foreach (var (a, terms, len) in new[] { (10.0, 6, 1), (30, 8, 2), (45, 10, 2), (50, 12, 3) })
        {
            var g = Tetra(a * Math.PI / 180); double d = new DimensionOperator(g, terms, len).Dimension(0.5, 1e-12);
            double e = new DimensionOperator(g, terms + 3, len).Dimension(0.5, 1e-12), m = new EigenvalueAlgorithm(g, a > 45 ? 3e-3 : 1e-4).Dimension(d);
            worst = Math.Max(worst, Math.Abs(d - e)); worst = Math.Max(worst, Math.Abs(d - m) / 30);
            Console.WriteLine($"       four caps of {a} degrees: delta {d:f9} ({d - e:e1} with more terms), McMullen's algorithm {m:f6}, distance of branes {g.SmallestGap():f4}");
        }
        Expect(worst < 1e-4, $"operator and McMullen's algorithm agree with four boundaries");
        var sw = Stopwatch.StartNew();
        var near = new List<(double A, double D)>();
        foreach (double a in new[] { 52.0, 53, 54, 54.5, 54.7 })
        {
            double d = new DimensionOperator(Tetra(a * Math.PI / 180), 14, 3).Dimension(1.1, 1e-9); near.Add((a, d));
            Console.WriteLine($"       {a} degrees: delta {d:f6}, distance {Tetra(a * Math.PI / 180).SmallestGap():f4}");
        }
        Console.WriteLine($"       touching at {Math.Acos(1 / Math.Sqrt(3)) * 180 / Math.PI:f4} degrees: Apollonian gasket, 1.305687 (McMullen 1998; Vytnova & Wormell 2025); {sw.ElapsedMilliseconds} ms");
        double lo = 45, hi = 54;
        for (int k = 0; k < 30; k++) { double mid = (lo + hi) / 2; if (new DimensionOperator(Tetra(mid * Math.PI / 180), 10, 2).Eigenvalue(1, 1e-11) < 1) lo = mid; else hi = mid; }
        Console.WriteLine($"       delta = 1 at {lo:f4} degrees, distance of neighbouring branes {Tetra(lo * Math.PI / 180).SmallestGap():f4}");
        Console.WriteLine($"       distance pi (two-boundary value of the joining): delta {new DimensionOperator(Tetra(CapFor(Math.PI)), 10, 2).Dimension(0.5):f6}");
    }

    /// <summary>Cap angle at which neighbouring hemispheres of the tetrahedron are d apart: sin^2(half the angle between the axes) = cosh^2(d / 2) sin^2(cap).</summary>
    private static double CapFor(double d) => Math.Asin(Math.Sqrt(2.0 / 3) / Math.Cosh(d / 2));

    // ---- delta measured on the dust ----

    /// <summary>Points of the dust, drawn from the even coating times the eigenfunction (Bowen's equilibrium measure).</summary>
    private static Complex[] Dust(ReflectionGroup g, int count, out double delta, int seed = 2191)
    {
        var op = new DimensionOperator(g, 8, 2); double s = delta = op.Dimension(0.5, 1e-11); op.Eigenvalue(s, 1e-12);
        var all = new Complex[count]; const int parts = 64;
        Parallel.For(0, parts, part =>
        {
            var rng = new Random(seed + part); int last = part % g.N; Complex z = g.Holes[last].Centre;
            Span<double> p = stackalloc double[g.N];
            for (int k = -40; k < (count - part + parts - 1) / parts; k++)
            {
                double sum = 0;
                for (int i = 0; i < g.N; i++) { p[i] = i == last ? 0 : Math.Pow(g.Holes[i].Stretch(z), s) * op.Density(g.Holes[i].Reflect(z)); sum += p[i]; }
                double u = rng.NextDouble() * sum; int c = 0;
                while (c < g.N - 1 && (u -= p[c]) > 0) c++;
                if (c == last) c = (c + 1) % g.N;
                z = g.Holes[c].Reflect(z); last = c;
                if (k >= 0) all[k * parts + part] = z;
            }
        });
        return all;
    }

    private static double Slope(IReadOnlyList<(double X, double Y)> p)
    {
        double mx = p.Average(q => q.X), my = p.Average(q => q.Y);
        return p.Sum(q => (q.X - mx) * (q.Y - my)) / p.Sum(q => (q.X - mx) * (q.X - mx));
    }

    private static double BoxCount(Complex[] pts, double size, int finest)
    {
        var line = new List<(double, double)>();
        for (int k = 4; k <= finest; k++)
        {
            double cells = 1L << k; var seen = new HashSet<long>();
            foreach (var z in pts) seen.Add((long)((z.Real / size + 0.5) * cells) * (1L << 32) + (long)((z.Imaginary / size + 0.5) * cells));
            if (seen.Count > pts.Length / 20) break;
            line.Add((k * Math.Log(2), Math.Log(seen.Count)));
        }
        return Slope(line);
    }

    private static double PairCount(Complex[] pts, double size, double finest)
    {
        // FF's Cosmic Web estimator works in a periodic cube: put the plane at mid height, with room to spare.
        var xyz = new float[pts.Length * 3]; double box = size * 3;
        for (int k = 0; k < pts.Length; k++) { xyz[3 * k] = (float)(pts[k].Real + box / 2); xyz[3 * k + 1] = (float)(pts[k].Imaginary + box / 2); xyz[3 * k + 2] = (float)(box / 2); }
        var d = CosmicWeb.FractalDimension.Measure(new CosmicWeb.CosmicWebPoints { Xyz = xyz, Count = pts.Length, BoxSize = box }, CosmicWeb.CosmicWebDimensionSettings.Default(40000) with { RMinFraction = finest });
        // D(r) = 3 + slope of g over the small separations.
        var line = new List<(double, double)>();
        for (int k = 0; k < d.R.Length; k++) if (d.R[k] < 0.06 * box && d.Pairs[k] > 100) line.Add((Math.Log(d.R[k]), Math.Log(d.G[k])));
        return 3 + Slope(line);
    }

    /// <summary>Growth rate of the number of images of one point of hyperbolic space within distance r (Patterson, Sullivan: delta).</summary>
    private static (double Rate, long Count) OrbitGrowth(ReflectionGroup g, double most)
    {
        double ox = 0, oy = 0, ot = 1;
        const int bins = 400; var hist = new long[bins + 1];
        void Go(double x, double y, double t, int last)
        {
            double d = Math.Acosh(1 + ((x - ox) * (x - ox) + (y - oy) * (y - oy) + (t - ot) * (t - ot)) / (2 * t * ot));
            if (d > most) return;
            hist[(int)(d / most * bins)]++;
            for (int i = 0; i < g.N; i++)
            {
                if (i == last) continue;
                var h = g.Holes[i]; double dx = x - h.X, dy = y - h.Y, k = h.R * h.R / (dx * dx + dy * dy + t * t);
                Go(h.X + k * dx, h.Y + k * dy, k * t, i);
            }
        }
        Go(ox, oy, ot, -1);
        long sum = 0; var line = new List<(double, double)>();
        for (int k = 0; k <= bins; k++) { sum += hist[k]; if (k >= bins / 2 && k < bins) line.Add(((k + 1.0) / bins * most, Math.Log(sum))); }
        return (Slope(line), sum);
    }

    private static void Measure()
    {
        Console.WriteLine("delta from the operator against counting: boxes and pairs on the dust, images in hyperbolic space");
        double box = 0, pair = 0, orbit = 0;
        var cases = new (string Name, ReflectionGroup G, double Far, double Size)[]
        {
            ("three, 60 degrees", ReflectionGroup.Ring(3, Math.PI / 3), 40, 4), ("three, 110 degrees", ReflectionGroup.Ring(3, 110 * Math.PI / 180), 18, 6),
            ("four caps, 40 degrees", Tetra(40 * Math.PI / 180), 20, 8), ("four caps, 50 degrees", Tetra(50 * Math.PI / 180), 14.5, 8),
        };
        foreach (var (name, g, far, size) in cases)
        {
            var sw = Stopwatch.StartNew();
            var pts = Dust(g, 1_000_000, out double d); double b = BoxCount(pts, size, 22), p = PairCount(pts, size, 1e-3), q = PairCount(pts, size, 1e-6); long t1 = sw.ElapsedMilliseconds;
            var (o, count) = OrbitGrowth(g, far);
            Console.WriteLine($"       {name}: operator {d:f6}, boxes {b:f3}, pairs with FF's FractalDimension {p:f3} (its default range) {q:f3} (range x 1000), {count} images {o:f3}; {t1} + {sw.ElapsedMilliseconds - t1} ms");
            box = Math.Max(box, Math.Abs(b - d)); pair = Math.Max(pair, Math.Abs(q - d)); orbit = Math.Max(orbit, Math.Abs(o - d));
        }
        Expect(box < 0.03, $"box counting within {box:f3}");
        Expect(pair < 0.05, $"pair counting within {pair:f3}");
        Expect(orbit < 0.03, $"image counting within {orbit:f3}");
    }

    // ---- sums over images ----

    private static void ImageSums()
    {
        Console.WriteLine("Sums over images: every shell of reflections is the last one times the operator's eigenvalue");
        foreach (var (angle, depth) in new[] { (30.0, 12), (50.0, 13) })
        {
            var g = Tetra(angle * Math.PI / 180); var op = new DimensionOperator(g, 12, 2); double d = op.Dimension(1, 1e-12), worst = 0, gap = g.SmallestGap();
            Complex z0 = new(-1, 0);
            if (g.Holes.Any(h => h.Contains(z0))) throw new InvalidOperationException("the start must lie outside every hole");
            foreach (double weight in new[] { 0.7, d, 1.0, 1.5, 2.0 })
            {
                var shell = new double[depth + 1];
                void Go(Complex z, double s, int last, int k)
                {
                    shell[k] += s;
                    if (k == depth) return;
                    for (int i = 0; i < g.N; i++) if (i != last) Go(g.Holes[i].Reflect(z), s * Math.Pow(g.Holes[i].Stretch(z), weight), i, k + 1);
                }
                Go(z0, 1, -1, 0);
                double ratio = shell[depth] / shell[depth - 1], want = op.Eigenvalue(weight, 1e-13);
                // Two neighbours reflecting back and forth lose exp(-distance) per step; the other shells catch up at that rate.
                double slow = Math.Pow(Math.Max(1.0 / 3, Math.Exp(-gap * weight) / want), depth - 1);
                worst = Math.Max(worst, Math.Abs(ratio / want - 1) / slow);
                Console.WriteLine($"       weight {weight:f4} (delta {d:f4}): shell {depth} / shell {depth - 1} = {ratio:f8}, eigenvalue {want:f8}; the sum {(Math.Abs(want - 1) < 1e-9 ? "is critical" : want < 1 ? "converges" : "diverges")}");
            }
            Expect(worst < 1, $"four caps of {angle} degrees: growth of the shells equals the eigenvalue, as closely as the slowest pair allows ({worst:f2} of that)");
        }
        // The sum over reflected images is the correlator with a free (Neumann) wall on every circle, as long as it converges.
        double critical = new DimensionOperator(Tetra(40 * Math.PI / 180), 10, 2).Dimension(0.7);
        foreach (double weight in new[] { 0.4, 1.0, 2.0 })
        {
            double a = new Correlator(weight, 7).Leak(), b = new Correlator(weight, 8).Leak(), want = new DimensionOperator(Tetra(40 * Math.PI / 180), 10, 2).Eigenvalue(weight);
            Console.WriteLine($"       weight {weight} (delta {critical:f4}): flow across the circles {a:e2} with 7 shells, {b:e2} with 8; ratio {b / a:f3}, eigenvalue {want:f3}");
            if (weight == 2) Expect(b < 1e-5, "no flow across the circles: a correlator of the theory with boundaries");
        }
    }

    // ---- tension ----

    private static void Tension()
    {
        Console.WriteLine("Branes with tension T");
        // The brane over a hole is a cap through its circle at distance artanh T from the hemisphere; negative T bends it towards the kept side.
        var rng = new Random(7); double off = 0;
        for (int t = 0; t < 1000; t++)
        {
            var a = new Hole(0, 0, 0.2 + rng.NextDouble()); var b = new Hole(1.5 + 3 * rng.NextDouble(), rng.NextDouble(), 0.2 + 0.5 * rng.NextDouble());
            double d = Hole.Gap(a, b); if (!(d > 0.01)) continue;
            double rho = -d / 2;   // T = -tanh(d / 2)
            double za = -a.R * Math.Sinh(rho), zb = -b.R * Math.Sinh(rho), ra = a.R * Math.Cosh(rho), rb = b.R * Math.Cosh(rho);
            off = Math.Max(off, Math.Abs(Math.Sqrt(b.X * b.X + b.Y * b.Y + (za - zb) * (za - zb)) / (ra + rb) - 1));
        }
        Expect(off < 1e-12, $"two branes touch exactly at T = -tanh(d / 2), d = distance of the hemispheres ({off:e1})");

        // The difference of the two actions follows from the number in T(z): d ln Z / dx = (n c / 3) accessory for the double, half of it for
        // the plane with holes; the tension adds (c / 6) artanh T for every unit of Euler number of the branes.
        var sw = Stopwatch.StartNew();
        double Slope2(int n, double x) => n / 6.0 * (ReplicaSurface.Uniformise(n, x, 400).Accessory + ReplicaSurface.Uniformise(n, 1 - x, 400).Accessory);
        double Integral(int n, double from, double to)
        {
            // Gauss-Legendre with 5 points on 2 pieces.
            double[] u = [-0.906179845938664, -0.538469310105683, 0, 0.538469310105683, 0.906179845938664], w = [0.236926885056189, 0.478628670499366, 0.568888888888889, 0.478628670499366, 0.236926885056189];
            double s = 0, h = (to - from) / 2;
            for (int k = 0; k < 2; k++) for (int j = 0; j < 5; j++) s += w[j] * h / 2 * Slope2(n, from + h * (k + 0.5 + u[j] / 2));
            return s;
        }
        double err = 0;
        foreach (double x in new[] { 0.3, 0.7, 0.85 })
        {
            double k = EllipticK(1 - x) / EllipticK(x), want = Math.PI / 12 * (k - 1 / k), got = Integral(2, 0.5, x);
            err = Math.Max(err, Math.Abs(got - want));
            Console.WriteLine($"       n = 2, x = {x}: difference of the actions / c {got:f8}, from the torus {want:f8}");
        }
        Expect(err < 1e-6, $"two boundaries: action difference to {err:e1}");
        var cases = (from n in new[] { 2, 3, 4 } from T in new[] { -0.6, -0.3, 0, 0.3, 0.6 } select (n, T)).ToArray(); var lines = new string[cases.Length]; double far = 0;
        Parallel.For(0, cases.Length, c =>
        {
            var (n, T) = cases[c]; double x = 0.5, sum = 0, rho = Math.Atanh(T);
            for (int k = 0; k < 12; k++)
            {
                double next = Math.Clamp(x - (sum + (2 * n - 2) / 6.0 * rho) / Slope2(n, x), x / 4, 1 - (1 - x) / 4);
                if (Math.Abs(next - x) < 1e-9) break;
                sum += Integral(n, x, next); x = next;
            }
            ReflectionGroup Ring(double at) => ReflectionGroup.Ring(n, ReplicaSurface.Uniformise(n, at).Arc);
            var g = Ring(x); double gap = Hole.Gap(g.Holes[0], g.Holes[1]), wide = EllipticK(1 - x) / EllipticK(x) / 2, formula = -rho / Math.PI + Math.Sqrt(0.25 + rho * rho / (Math.PI * Math.PI));
            if (n == 2) lock (lines) far = Math.Max(far, Math.Abs(wide - formula));
            string more = n == 2 ? $"width x temperature {wide:f6} (formula of 2011: {formula:f6})"
                : $"delta {new DimensionOperator(g, 10, 2).Dimension(0.3):f5} (separate) and {new DimensionOperator(Ring(1 - x), 12, 2).Dimension(0.3):f5} (joined)";
            lines[c] = $"       n = {n}, T = {T}: joins at x = {x:f5}, distance {gap:f4} (branes would touch at {(T < 0 ? -2 * rho : 0):f4}), {more}";
        });
        foreach (string s in lines) Console.WriteLine(s);
        Expect(far < 1e-6, $"two boundaries: where the branes join, against Fujita, Takayanagi & Tonni 2011, eq. (4.20): {far:e1}");
        Console.WriteLine($"       {sw.ElapsedMilliseconds} ms");
    }

    // ---- the generators and the map of Lap, Muller, Schafer & Seidl 2024 ----

    private static void Slits()
    {
        Console.WriteLine("Generators and slit map of Lap et al. 2024");
        var disc = new ReflectionGroup(new Hole(0, 0, -1), new Hole(0.5, 0.1, 0.15), new Hole(-0.4, 0.35, 0.12), new Hole(-0.1, -0.5, 0.2));
        double off = 0; var rng = new Random(3);
        for (int k = 0; k < 200; k++)
        {
            Complex z = Complex.FromPolarCoordinates(Math.Sqrt(rng.NextDouble()) * 2, rng.NextDouble() * 6.3);
            foreach (var h in disc.Holes.Skip(1))
            {
                Complex theirs = h.Centre + h.R * h.R * z / (1 - z * Complex.Conjugate(h.Centre)), ours = h.Reflect(disc.Holes[0].Reflect(z));
                off = Math.Max(off, (theirs - ours).Magnitude / (1 + theirs.Magnitude));
            }
        }
        Expect(off < 1e-10, $"their generator (A.1) is the reflection in the unit circle followed by the one in circle i ({off:e1})");

        // Prime function (2.1) as a product over words of an even number of reflections, one of each inverse pair; the map (2.2).
        double lam = new DimensionOperator(disc.SeenFrom(new Complex(0.05, 0.1)), 12, 2).Eigenvalue(1, 1e-12), delta = new DimensionOperator(disc.SeenFrom(new Complex(0.05, 0.1)), 12, 2).Dimension(0.5);
        const double alpha = 0.05; double before = double.NaN, rate = 0;
        for (int half = 0; half <= 5; half++)
        {
            var words = new List<int[]>();
            void Grow(int[] w)
            {
                if (w.Length > 0 && w.Length % 2 == 0 && string.CompareOrdinal(string.Concat(w), string.Concat(w.Reverse())) < 0) words.Add(w);
                if (w.Length < 2 * half) for (int i = 0; i < disc.N; i++) if (w.Length == 0 || i != w[^1]) Grow([.. w, i]);
            }
            Grow([]);
            Complex Apply(int[] w, Complex z) { for (int k = w.Length - 1; k >= 0; k--) z = disc.Holes[w[k]].Reflect(z); return z; }
            Complex LogPrime(Complex z, Complex a)
            {
                Complex s = Complex.Log(z - a);
                foreach (var w in words) { Complex ta = Apply(w, a), tz = Apply(w, z); s += Complex.Log((z - ta) * (a - tz) / ((a - ta) * (z - tz))); }
                return s;
            }
            // d/da by central differences along the real axis (alpha is real).
            Complex Map(Complex z)
            {
                const double h = 1e-4; double b = 1 / alpha;
                Complex D(double a) { Complex Wrap(Complex v) => new(v.Real, Math.IEEERemainder(v.Imaginary, 2 * Math.PI)); return Wrap(LogPrime(z, a + h) - LogPrime(z, a - h)) / (2 * h); }
                Complex E(double a) { Complex Wrap(Complex v) => new(v.Real, Math.IEEERemainder(v.Imaginary, 2 * Math.PI)); return Wrap(LogPrime(z, a + h * b * b) - LogPrime(z, a - h * b * b)) / (2 * h * b * b); }
                return 1 / alpha - D(alpha) - b * b * E(b);
            }
            double spread = 0; var slits = "";
            foreach (var c in disc.Holes)
            {
                var v = Enumerable.Range(0, 24).Select(k => Map(c.Centre + Complex.FromPolarCoordinates(Math.Abs(c.R), 0.1 + k * Math.PI / 12))).ToArray();
                spread = Math.Max(spread, v.Max(q => q.Real) - v.Min(q => q.Real));
                slits += $" {v.Average(q => q.Real):f3} [{v.Min(q => q.Imaginary):f2}, {v.Max(q => q.Imaginary):f2}]";
            }
            rate = spread / before; before = spread;
            Console.WriteLine($"       words up to {2 * half} reflections ({words.Count} factors): each circle becomes a vertical slit to {spread:e1};{slits}");
        }
        Console.WriteLine($"       delta = {delta:f4}, eigenvalue at weight 1 squared {lam * lam:f4}: the product converges only for delta < 1");
        Expect(before < 1e-4, $"circles map to parallel slits (left over {before:e1}, last factor {rate:f3})");
    }

    private static double EllipticK(double m)
    {
        double a = 1, b = Math.Sqrt(1 - m);
        while (Math.Abs(a - b) > 1e-15) (a, b) = ((a + b) / 2, Math.Sqrt(a * b));
        return Math.PI / (2 * a);
    }
}
