// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2183 (spike): --parabolicgateprobe [checks|roots|counts|plane|cost|view]... Parabolic implosion for z^d + c (ParabolicGate.cs).
// Default: checks (a few seconds). Pictures go to %TEMP%/ff-parabolicgate.
// Report: Docs/Technical/Parabolic-Beyond-Quadratic-Spike.md.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;

using FracturingFog.Abstractions.Animation;
using FracturingFog.Parabolic;

namespace FracturingFog;

internal static partial class ParabolicGateProbe
{
    private static bool s_failed;

    public static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var words = args.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (words.Count == 0) words = ["checks"];
        if (words.Contains("checks")) { Germs(); Series(); Slip(); Coordinates(); Shipped(); BruteForce(); Degenerate(); }
        if (words.Contains("roots") || words.Contains("checks")) Roots();
        if (words.Contains("counts")) Counts();
        if (words.Contains("plane")) Plane();
        if (words.Contains("cost")) Cost();
        if (words.Contains("view")) View();
        return s_failed ? 1 : 0;
    }

    private static void Expect(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        s_failed |= !ok;
    }

    // ---- S-a: the germ ----

    /// <summary>Taylor coefficients of f at a point, from its values on a circle (Cauchy's integral, trapezium rule).</summary>
    private static Complex[] Contour(Func<Complex, Complex> f, Complex centre, double radius, int count, int nodes = 256)
    {
        var values = new Complex[nodes];
        for (int i = 0; i < nodes; i++) values[i] = f(centre + Complex.FromPolarCoordinates(radius, 2 * Math.PI * i / nodes));
        var result = new Complex[count + 1];
        for (int k = 0; k <= count; k++)
        {
            Complex sum = 0;
            for (int i = 0; i < nodes; i++) sum += values[i] * Complex.FromPolarCoordinates(1, -2 * Math.PI * (i * (long)k % nodes) / nodes);
            result[k] = sum / nodes / Math.Pow(radius, k);
        }
        return result;
    }

    private static Complex Power(Complex z, int d) { Complex r = z; for (int j = 1; j < d; j++) r *= z; return r; }

    /// <summary>Roots of a polynomial, all at once (Durand-Kerner).</summary>
    private static Complex[] PolynomialRoots(Complex[] c)
    {
        int n = c.Length - 1;
        var r = new Complex[n];
        for (int i = 0; i < n; i++) r[i] = Complex.Pow(new Complex(0.4, 0.9), i);
        for (int pass = 0; pass < 500; pass++)
            for (int i = 0; i < n; i++)
            {
                Complex value = 0, others = c[n];
                for (int k = n; k >= 0; k--) value = value * r[i] + c[k];
                for (int j = 0; j < n; j++) if (j != i) others *= r[i] - r[j];
                r[i] -= value / others;
            }
        return r;
    }

    private static void Germs()
    {
        Console.WriteLine("Germ at the cusps of z^d + c");
        double contour = 0, index = 0, same = 0, fix = 0;
        for (int d = 2; d <= 12; d++)
            for (int branch = 0; branch < d - 1; branch++)
            {
                var cusp = new MultibrotCusp(d, branch);
                double beta = MultibrotCusp.Residue(d);
                Complex[] t = Contour(z => Power(z, d) + cusp.C, cusp.Z, 0.5 * cusp.Z.Magnitude, 3);
                fix = Math.Max(fix, Math.Max((t[0] - cusp.Z).Magnitude, (t[1] - 1).Magnitude));
                contour = Math.Max(contour, new[] { (t[2] - cusp.Germ.A).Magnitude / cusp.Germ.A.Magnitude, (1 - t[3] / (t[2] * t[2]) - beta).Magnitude,
                                                    (cusp.Germ.Beta - beta).Magnitude }.Max());
                var first = new MultibrotCusp(d);
                for (int j = 0; j < cusp.Germ.Scaled.Length; j++) same = Math.Max(same, (cusp.Germ.Scaled[j] - first.Germ.Scaled[j]).Magnitude);
                // Milnor, Theorem 9.2: the indices of all fixed points add up to 1 and infinity has index 1, so the double
                // fixed point has index −Σ 1/(1 − λ) over the other d − 2. The index is b/a² = 1 − β.
                Complex sum = 0;
                if (d > 2)
                {
                    var p = new Complex[d + 1]; p[d] = 1; p[1] = -1; p[0] = cusp.C;
                    for (int twice = 0; twice < 2; twice++)       // divide out (z − z*)²
                    {
                        var q = new Complex[p.Length - 1]; Complex carry = 0;
                        for (int k = q.Length - 1; k >= 0; k--) q[k] = carry = p[k + 1] + carry * cusp.Z;
                        p = q;
                    }
                    foreach (Complex z in PolynomialRoots(p)) sum += 1 / (1 - d * Power(z, d) / z);
                }
                index = Math.Max(index, (1 + sum - beta).Magnitude);
            }
        Expect(fix < 1e-14 && contour < 1e-10, $"d = 2..12, every branch: a, b and beta against Taylor coefficients from a circle: {contour:E1} (wanted 1e-10)");
        Expect(index < 1e-10, $"beta = (d + 1)/(3(d - 1)) against the multipliers of the other fixed points: {index:E1}");
        Expect(same < 1e-12, $"the scaled germ is the same at every cusp of one d: {same:E1}");
    }

    /// <summary>d = 2: numerators and denominators from OEIS A340844 and A340845 (J. E. Schoenfield, 2021), where the
    /// series is written for the repelling side, so every second sign differs. d = 3: exact fractions from a separate
    /// Python script.</summary>
    private static readonly (double N, double D)[] Published =
    [
        (1, 2), (-1, 3), (13, 36), (-113, 240), (1187, 1800), (-877, 945), (14569, 11760), (-176017, 120960), (1745717, 1360800),
        (-88217, 259875), (-147635381, 109771200), (3238110769, 1556755200), (63045343657, 23610787200), (-24855467017, 1489863375),
        (20362710600601, 817296480000), (13053665468881, 380007936000),
    ];
    private static readonly double[] Cubic = [2.0 / 9, 5.0 / 54, 14.0 / 243, 89.0 / 2430];

    private static void Series()
    {
        Console.WriteLine("Formal Fatou coordinate Z - beta log Z + sum c_k / Z^k");
        Complex[] c2 = new MultibrotCusp(2).Germ.FatouSeries(16), c3 = new MultibrotCusp(3).Germ.FatouSeries(4);
        double worst = 0, cubic = 0;
        for (int k = 0; k < 16; k++) worst = Math.Max(worst, (((k & 1) == 0 ? c2[k] : -c2[k]) * Published[k].D / Published[k].N - 1).Magnitude);
        for (int k = 0; k < 4; k++) cubic = Math.Max(cubic, (c3[k] / Cubic[k] - 1).Magnitude);
        Expect(worst < 1e-10, $"d = 2: 16 coefficients against OEIS A340844: relative {worst:E1}");
        Expect(cubic < 1e-12, $"d = 3: 4 coefficients against exact fractions: relative {cubic:E1}");
        {
            // A340875: the repelling coordinate of w = 1 is −1.32912232216454200…, so going back 14 steps and on again gives 1
            var gate = new ParabolicGate(new MultibrotCusp(2).Germ);
            Complex w = gate.FromRepelling(-1.32912232216454200 - 14);
            for (int k = 0; k < 14; k++) w = gate.F(w);
            Expect((w - 1).Magnitude < 1e-12, $"d = 2: the repelling coordinate of w = 1 against the constant of OEIS A340875: {(w - 1).Magnitude:E1}");
        }
        // the order: one more term, one more power of the radius
        var germ = new MultibrotCusp(3).Germ;
        var text = new List<string>(); bool ok = true;
        foreach (int terms in new[] { 1, 2, 4, 6 })
        {
            double r = Math.Log2(new ParabolicGate(germ, terms, 20).Residual / new ParabolicGate(germ, terms, 40).Residual);
            ok &= Math.Abs(r - terms - 2) < 0.25; text.Add($"{terms}: {r:F2}");
        }
        Expect(ok, $"d = 3: residual falls as Z^-(K + 2) with K terms: {string.Join(", ", text)}");
        foreach (int d in new[] { 2, 3, 4, 5, 6, 40 })
        {
            var gate = new ParabolicGate(new MultibrotCusp(d).Germ);
            Expect(gate.Usable && gate.Residual < 1e-12, $"d = {d,2}: 16 terms are enough from |Z| = {gate.Radius:F1} on, residual {gate.Residual:E1}");
        }
    }

    /// <summary>A wrong β is a drift of δβ log Z in Φ. One step of it is δβ / Z, which the check on the circle sees.</summary>
    private static void Slip()
    {
        ParabolicGerm germ = new MultibrotCusp(3).Germ;
        var text = new List<string>(); bool ok = true;
        foreach (double slip in new[] { 1e-3, 1e-6, 1e-9 })
        {
            var gate = new ParabolicGate(germ, 16, 8, slip);
            ok &= !gate.Usable && Math.Abs(gate.Residual * gate.Radius / slip - 1) < 0.2;
            text.Add($"{slip:E0}: {gate.Residual:E1}");
        }
        Expect(ok && double.IsPositiveInfinity(new ParabolicGate(germ, 16, 0, 1e-9).Radius), $"a slip in beta is refused by the check at |Z| = 8 (slip / 8): {string.Join(", ", text)}");
    }

    // ---- S-b: the Fatou coordinates and the Lavaurs map ----

    /// <summary>Points of the basin of z*, on a grid in the plane.</summary>
    private static List<Complex> Basin(MultibrotCusp cusp, ParabolicGate gate, int side, double half = 1.2, int limit = 2000)
    {
        var points = new List<Complex>();
        for (int j = 0; j < side; j++)
            for (int i = 0; i < side; i++)
            {
                var z = new Complex(half * (2 * (i + 0.5) / side - 1), half * (2 * (j + 0.5) / side - 1));
                if (double.IsFinite(gate.PhiAtt(cusp.ToGerm(z), limit).Real)) points.Add(z);
            }
        return points;
    }

    private static void Coordinates()
    {
        Console.WriteLine("Fatou coordinates and the Lavaurs map");
        foreach (int d in new[] { 3, 4, 5 })
        {
            var cusp = new MultibrotCusp(d);
            var gate = new ParabolicGate(cusp.Germ);
            var far = new ParabolicGate(cusp.Germ, 6, 400);       // other terms, other radius, other number of steps
            List<Complex> points = Basin(cusp, gate, 41);
            double abel = 0, period = 0, other = 0, commute = 0, round = 0;
            var alpha = new Complex(0.3, Math.PI * MultibrotCusp.Residue(d));
            foreach (Complex z in points)
            {
                Complex w = cusp.ToGerm(z), phi = gate.PhiAtt(w);
                abel = Math.Max(abel, (gate.PhiAtt(gate.F(w)) - phi - 1).Magnitude);
                other = Math.Max(other, (far.PhiAtt(w) - phi).Magnitude);
                Complex g = gate.Lavaurs(w, alpha);
                if (!(g.Magnitude < 3)) continue;
                period = Math.Max(period, (gate.Lavaurs(w, alpha + 1) - gate.F(g)).Magnitude);
                commute = Math.Max(commute, (gate.Lavaurs(gate.F(w), alpha) - gate.F(g)).Magnitude);
                other = Math.Max(other, (far.Lavaurs(w, alpha) - g).Magnitude);
            }
            for (double re = -14; re >= -40; re -= 3.7)
                for (double im = -20; im <= 20; im += 4.1)
                {
                    var s = new Complex(re - 4, im);
                    Complex w = gate.FromRepelling(s);
                    round = Math.Max(round, (gate.Psi(-1 / gate.F(w), true) - s - 1).Magnitude);
                }
            Expect(points.Count > 200 && abel < 1e-10 && round < 1e-10, $"d = {d}: Abel equation at {points.Count} points {abel:E1}, repelling petal {round:E1} (wanted 1e-10)");
            Expect(period < 1e-8 && commute < 1e-8, $"d = {d}: g(alpha + 1) = f g(alpha) {period:E1}, g f = f g {commute:E1} (wanted 1e-8)");
            Expect(other < 1e-9, $"d = {d}: series from |Z| = {gate.Radius:F0} with 16 terms or from 400 with 6: {other:E1}");
        }
    }

    private static void Shipped()
    {
        Console.WriteLine("d = 2 against LavaursEngine");
        var cusp = new MultibrotCusp(2);
        var gate = new ParabolicGate(cusp.Germ);
        List<Complex> points = Basin(cusp, gate, 13, 0.7);
        double last = 0; var phi = new List<string>(); bool ok = true;
        foreach (int n in new[] { 1500, 3000, 6000 })
        {
            var engine = new LavaursEngine(n);
            double worst = points.Max(z => (engine.PhiAtt(z - 0.5) - gate.PhiAtt(z - 0.5)).Magnitude);
            if (last > 0) ok &= Math.Abs(last / worst - 4) < 0.3;
            last = worst; phi.Add($"{n}: {worst:E2} (1/(3n^2) = {1 / (3.0 * n * n):E2})");
        }
        Expect(ok, $"the attracting coordinate differs by the shipped engine's own cut-off, {string.Join(", ", phi)}");
        double map = 0; int used = 0;
        var shipped = new LavaursEngine();
        foreach (Complex z in points)
            foreach (Complex alpha in new[] { new Complex(0.3, 0), new Complex(0.7, Math.PI) })
                if (shipped.TryGAlpha(z, alpha, out Complex g) && g.Magnitude < 3)
                { map = Math.Max(map, (g - cusp.FromGerm(gate.Lavaurs(cusp.ToGerm(z), alpha))).Magnitude); used++; }
        Expect(used > 50 && map < 1e-8, $"the Lavaurs map at {used} points: {map:E1}");
    }

    // ---- Lavaurs' theorem: f_c^k -> g_alpha, with nothing shared but the phase ----

    private static (double Worst, double Median, int Count) Compare(MultibrotCusp cusp, ParabolicGate gate, Complex c, Complex period, List<Complex> points)
    {
        int k = (int)Math.Round(period.Real);
        var errors = new List<double>();
        foreach (Complex z in points)
        {
            Complex x = z;
            for (int i = 0; i < k && x.Magnitude < 1e3; i++) x = Power(x, cusp.Degree) + c;
            if (!(x.Magnitude < 2)) continue;
            Complex g = cusp.FromGerm(gate.Lavaurs(cusp.ToGerm(z), k - period - 1));
            errors.Add(double.IsFinite(g.Real) ? (g - x).Magnitude : 10);
        }
        errors.Sort();
        return errors.Count == 0 ? (double.NaN, double.NaN, 0) : (errors[^1], errors[errors.Count / 2], errors.Count);
    }

    private static void BruteForce()
    {
        Console.WriteLine("f_c^k by plain iteration against the Lavaurs map (median and worst distance)");
        foreach (int d in new[] { 2, 3, 4, 5 })
        {
            var cusp = new MultibrotCusp(d, d > 3 ? 1 : 0);
            var gate = new ParabolicGate(cusp.Germ);
            List<Complex> points = Basin(cusp, gate, 25);
            foreach (bool outward in new[] { false, true })
            {
                var text = new List<string>(); double before = 0; bool ok = true; double im = 0;
                foreach (double eps in new[] { 0.004, 0.002, 0.001 })
                {
                    Complex c = outward ? cusp.C * (1 + eps * eps) : cusp.Boundary(eps / Math.PI);
                    Complex period = cusp.GatePeriod(c);
                    var r = Compare(cusp, gate, c, period, points);
                    ok &= r.Count > 30 && r.Median < eps && (before == 0 || r.Median < 0.7 * before);
                    before = r.Median; im = -period.Imaginary; text.Add($"{r.Median:E1} / {r.Worst:E1}");
                }
                double want = outward ? 0 : Math.PI * MultibrotCusp.Residue(d);
                ok &= Math.Abs(im - want) < 0.01;
                Expect(ok, $"d = {d} {(outward ? "outward ray" : "boundary   ")}: eps 0.004, 0.002, 0.001: {string.Join(", ", text)}; Im alpha {im:F4} (pi beta = {want:F4})");
            }
        }
        // the shipped phase k - pi / sqrt(c - 1/4) - 1 against the one from both multipliers
        {
            var cusp = new MultibrotCusp(2);
            var gate = new ParabolicGate(cusp.Germ);
            List<Complex> points = Basin(cusp, gate, 25);
            var text = new List<string>(); double last = 0;
            foreach (double eps in new[] { 0.004, 0.002, 0.001 })
            {
                Complex c = cusp.Boundary(eps / Math.PI);
                double root = Compare(cusp, gate, c, Math.PI / Complex.Sqrt(c - 0.25), points).Median;
                last = root / Compare(cusp, gate, c, cusp.GatePeriod(c), points).Median; text.Add($"{root:E1} ({last:F0} times worse)");
            }
            Expect(last > 10, $"d = 2, phase from sqrt(c - 1/4): {string.Join(", ", text)}");
        }
        // negative control: the quadratic phase put into the cubic
        {
            var cusp = new MultibrotCusp(3);
            var gate = new ParabolicGate(cusp.Germ);
            Complex c = cusp.Boundary(0.001 / Math.PI), period = cusp.GatePeriod(c);
            var wrong = Compare(cusp, gate, c, new Complex(period.Real, -Math.PI), Basin(cusp, gate, 25));
            Expect(wrong.Median > 0.05, $"d = 3 with Im alpha = pi instead of 2 pi / 3 is wrong everywhere: median {wrong.Median:E1}");
        }
    }

    // ---- when the germ is nearly degenerate ----

    private static void Degenerate()
    {
        Console.WriteLine("w + a w^2 + w^3 as a goes to 0 (two petals merge into four)");
        var text = new List<string>(); bool ok = true; double last = 0;
        foreach (double a in new[] { 1, 0.5, 0.2, 0.1, 0.05, 0.01 })
        {
            var gate = new ParabolicGate(new ParabolicGerm([1, a, 1]));
            text.Add($"a = {a}: beta {gate.Germ.Beta.Real:F0}, " + (double.IsFinite(gate.Radius) ? $"from |Z| = {gate.Radius:F0}" : "refused"));
            ok &= gate.Radius >= last; last = gate.Radius;
        }
        Expect(ok && double.IsPositiveInfinity(last), string.Join("; ", text));
    }

    // ---- stretch: the germ of f^q where a bulb of period q is attached ----

    private static void Roots()
    {
        Console.WriteLine("Report only: f^q at the p/q root of the main component, residu iteratif (q + 1)/2 - b/a^2");
        foreach (int d in new[] { 2, 3 })
            foreach ((int p, int q) in new[] { (1, 2), (1, 3), (2, 5) })
            {
                Complex lambda = Complex.FromPolarCoordinates(1, 2 * Math.PI * p / q), z = Complex.Pow(lambda / d, 1.0 / (d - 1)), c = z - Power(z, d);
                Complex Iterate(Complex x) { for (int i = 0; i < q; i++) x = Power(x, d) + c; return x; }
                Complex[] t = Contour(Iterate, z, 0.12 / q, 2 * q + 1, 512);
                // the residue of dz / (z - f^q) comes straight from Milnor's definition, on the same circle
                Complex index = 0; double low = 0;
                for (int k = 2; k <= q; k++) low = Math.Max(low, t[k].Magnitude);
                const int nodes = 512;
                for (int i = 0; i < nodes; i++)
                {
                    Complex h = Complex.FromPolarCoordinates(0.12 / q, 2 * Math.PI * i / nodes);
                    index += h / (z + h - Iterate(z + h)) / nodes;
                }
                Complex residue = 0.5 * (q + 1) - index;
                // independent: all other fixed points of f^q, each with its multiplier (degree d^q, so only small q)
                string check = "";
                int degree = (int)Math.Pow(d, q);
                if (degree <= 9)
                {
                    Complex[] poly = Contour(Iterate, 0, 1, degree, 256);
                    poly[1] -= 1;
                    Complex sum = 0; int others = 0;
                    foreach (Complex r in PolynomialRoots(Deflate(poly, z, q + 1)))
                    {
                        Complex m = 1, x = r;
                        for (int i = 0; i < q; i++) { m *= d * Power(x, d) / x; x = Power(x, d) + c; }
                        sum += 1 / (1 - m); others++;
                    }
                    double off = (sum + index).Magnitude;
                    check = $"; {others} other fixed points agree to {off:E1}";
                    if (off > 1e-6) s_failed = true;
                }
                Console.WriteLine($"       d = {d}, {p}/{q}: residue {residue.Real:F6} {(residue.Imaginary < 0 ? "-" : "+")} {Math.Abs(residue.Imaginary):F6}i, " +
                                  $"terms 2..{q} vanish to {low:E1}{check}");
            }
    }

    private static Complex[] Deflate(Complex[] p, Complex root, int times)
    {
        for (; times > 0; times--)
        {
            var q = new Complex[p.Length - 1]; Complex carry = 0;
            for (int k = q.Length - 1; k >= 0; k--) q[k] = carry = p[k + 1] + carry * root;
            p = q;
        }
        return p;
    }
}
