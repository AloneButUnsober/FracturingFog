// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2378 (spike): --pottsprobe [lattice|crossings|deep|plane|energy|channel|quench|images]... The Magnet types read as a Potts magnet (PottsMagnet.cs):
// spin sums, the published crossings of the q plane in FF's own calculators, the temperature plane as a User Equation, free energy against smooth
// colouring, and the quantum time path. Default: every check, well under a minute. Pictures go to %TEMP%/ff-potts.
// Report: Docs/Technical/Potts-Magnet-Spike.md.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;

using FracturingFog.Interefaces;
using FracturingFog.FFMath;
using FracturingFog.Models;
using FracturingFog.Potts;
using FracturingFog.Security;
using FracturingFog.ViewState;

namespace FracturingFog;

internal static partial class PottsMagnetProbe
{
    private static readonly string[] AllChecks = ["lattice", "crossings", "deep", "plane", "energy", "channel", "quench"];
    private static bool s_failed;

    public static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var words = args.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (words.Count == 0) words = [.. AllChecks];
        foreach (var (word, run) in new (string, Action)[] { ("lattice", Lattice), ("crossings", Crossings), ("deep", Deep), ("plane", Plane), ("energy", Energy), ("channel", Channel), ("quench", Quench), ("images", Images) })
            if (words.Contains(word)) { var sw = Stopwatch.StartNew(); run(); Console.WriteLine($"  ({sw.ElapsedMilliseconds} ms)"); }
        return s_failed ? 1 : 0;
    }

    private static void Expect(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        s_failed |= !ok;
    }

    // ── The lattice ──

    private static void Lattice()
    {
        Console.WriteLine("Every spin summed, against the maps and the weighted orbit sum");
        double worst = 0;
        foreach (var l in new[] { PottsLattice.Magnet1, PottsLattice.Magnet2 })
            foreach (int q in new[] { 2, 3 })
                foreach (double y in new[] { 0.3, 1.7, 5.0 })
                    for (int g = 1; g <= (l.Series == 2 ? 2 : 1); g++) worst = Math.Max(worst, Math.Abs(l.LnZBySpins(y, q, g) - l.LnZByMap(y, q, g)));
        Expect(worst < 1e-11, $"ln Z by spins and by map, both Magnets, q = 2 and 3: difference {worst:e1}");
        foreach (var l in new[] { PottsLattice.Magnet1, PottsLattice.Magnet2 })
        {
            double far = 0, slope = 0, slopeQ = 0;
            foreach (double q in new[] { 1.5, 3, 5.2 })
                foreach (double y in new[] { 0.4, 1, 2.2, 30.0 })
                {
                    const double h = 1e-5; var b = l.Evaluate(y, q); int g = 14; while (!double.IsFinite(l.LnZByMap(y, q, g))) g--;   // y itself overflows in the ordered phase
                    far = Math.Max(far, Math.Abs(b.LnZ * Math.Pow(l.Bonds, g) - l.LnZByMap(y, q, g)));
                    slope = Math.Max(slope, Math.Abs(b.Energy.Real - (l.Evaluate(y * Math.Exp(h), q).LnZ - l.Evaluate(y * Math.Exp(-h), q).LnZ) / (2 * h)));
                    slopeQ = Math.Max(slopeQ, Math.Abs(b.DLnZdQ.Real - (l.Evaluate(y, q + h).LnZ - l.Evaluate(y, q - h).LnZ) / (2 * h)));
                }
            Expect(far < 2 * Math.Log(5.2) + 0.1 && slope < 1e-8 && slopeQ < 1e-8, $"Magnet {l.Series - 1}: the finite lattice (up to generation 14) differs from bonds x the infinite one by {far:f2} at most, a boundary term of the size of ln q per end; energy {slope:e1} and d/dq {slopeQ:e1} against differences");
        }
        // Chang, Roeder & Shrock 2020, eq. (46): ground-state entropy of the q = 3 antiferromagnet, ln(3)/2 per site; 3/2 bonds per site.
        double s0 = PottsLattice.Magnet1.Evaluate(0, 3).LnZ * 1.5;
        Expect(Math.Abs(s0 - Math.Log(3) / 2) < 1e-14, $"q = 3 at zero temperature: entropy {s0:f12} per site, ln(3)/2 = {Math.Log(3) / 2:f12}");
        var (yc, k) = PottsLattice.Magnet1.Critical(3);
        Expect(Math.Abs(yc - 4) < 1e-12 && Math.Abs(k - 16 / 9.0) < 1e-7, $"q = 3 ordering point y = {yc:f12}, slope {k:f8} (4 and 16/9)");
        foreach (double q in new[] { 2.0, 3, 4 })
        {
            var (a, sa) = PottsLattice.Magnet1.Critical(q); var (b, sb) = PottsLattice.Magnet2.Critical(q);
            Console.WriteLine($"  q = {q}: Magnet 1 orders at y = {a:f6} (T = {1 / Math.Log(a):f4}, slope {sa:f6}, alpha {2 - Math.Log(4) / Math.Log(sa):f4}); Magnet 2 at y = {b:f6} (T = {1 / Math.Log(b):f4}, slope {sb:f6}, alpha {2 - Math.Log(6) / Math.Log(sb):f4})");
        }
    }

    // ── The q plane, in the shipped Magnet 1 ──

    // Chang, Roeder & Shrock 2020, Table 2: the ten largest crossings of the real q axis at zero temperature.
    private static readonly double[] Table2 =
        [3, 1.6388969195, 1.4097005138, 1.3232009243, 1.2798668287, 1.2546493642, 1.2385319865, 1.2275429153, 1.2196860382, 1.2138598416];

    private static Phase PhaseOf(EscapeTimeCalculator c, int idx, int max) =>
        c.IterationBuffer[idx] >= max ? Phase.None : Math.Abs(c.FinalZrBuffer[idx] - 1) + Math.Abs(c.FinalZiBuffer[idx]) < 0.01 ? Phase.Disordered : Phase.Ordered;

    // Every row view is two pixels high: row h/2 then lies exactly on the real axis. A single row lies half a pixel off it, where the cusp at 32/27 is already wide.
    private static EscapeTimeCalculator Magnet(FractalType type, int w, int h, double cx, double cy, double zoom, int max)
    {
        var c = new EscapeTimeCalculator(w, h) { FractalType = type, CenterX = cx, CenterY = cy, Zoom = zoom, MaxIterations = max, FractalParameters = new FractalParameters(), ColorMap = new PhaseMap() };
        c.Calculate(default);
        return c;
    }

    /// <summary>Pixels from the middle of the row to the nearest change of phase, with the phases on both sides.</summary>
    private static (int Off, Phase Left, Phase Right) Nearest(EscapeTimeCalculator c, int w, int row, int max)
    {
        (int, Phase, Phase) best = (int.MaxValue, default, default);
        for (int i = 1; i < w; i++)
        {
            Phase a = PhaseOf(c, row * w + i - 1, max), b = PhaseOf(c, row * w + i, max);
            int off = i - w / 2;   // the change lies between pixels off - 1 and off, so 0 and 1 both touch the middle
            if (a != b && Math.Abs(2 * off - 1) < Math.Abs(2L * best.Item1 - 1)) best = (off, a, b);
        }
        return best;
    }

    private static void Crossings()
    {
        Console.WriteLine("Real crossings of the q plane in the shipped Magnet 1 (Chang, Roeder & Shrock 2020, Table 2)");
        const int w = 401, max = 4000; int good = 0, tried = 0; double finest = 0;
        for (int n = 0; n < Table2.Length; n++)
            for (double zoom = 10; zoom <= 1e8; zoom *= 10)   // ten printed decimals: a pixel at 1e8 is 9e-11
            {
                var (off, l, r) = Nearest(Magnet(FractalType.Magnet1, w, 2, Table2[n], 0, zoom, max), w, 1, max); tried++;
                // Wide views can hold several of the crowded small crossings; the nearest change must touch the middle pixel either way.
                bool ok = off is 0 or 1 && l != r && l != Phase.None && r != Phase.None;
                if (ok) { good++; finest = Math.Max(finest, zoom); } else Console.WriteLine($"  q{n} at zoom {zoom:e0}: {off} pixels off, {l} to {r}");
            }
        Expect(good == tried, $"{good} of {tried} views (ten crossings, zoom 10 to 1e8) change phase at the middle pixel");
        // 32/27: below it the orbit is caught by an attracting point between 0 and 1, above it the crossings crowd in.
        for (double zoom = 1e2; zoom <= 1e8; zoom *= 100)
        {
            const int more = 400_000; var c = Magnet(FractalType.Magnet1, w, 2, 32 / 27.0, 0, zoom, more);
            var row = Enumerable.Range(w, w).Select(i => PhaseOf(c, i, more)).ToArray(); int first = Array.FindIndex(row, p => p != Phase.None), changes = 0;
            for (int i = 1; i < w; i++) if (row[i] != row[i - 1]) changes++;
            Expect(first - w / 2 is 0 or 1, $"32/27 at zoom {zoom:e0}: first pixel with a phase {first - w / 2:+0;-0;0} from the middle; {changes} changes across the row");
        }
        for (double zoom = 1e2; zoom <= 1e6; zoom *= 100)
        {
            const int more = 4_000_000; var c = Magnet(FractalType.Magnet1, 41, 2, 0, 0, zoom, more); var row = Enumerable.Range(41, 41).Select(i => PhaseOf(c, i, more)).ToArray();
            int last = Array.FindLastIndex(row, 20, p => p == Phase.Disordered);
            Expect(last is 19 or 20 && row.Skip(21).All(p => p == Phase.None), $"q = 0 at zoom {zoom:e0}: disordered up to pixel {last - 20:+0;-0;0}, caught to the right of it; most steps {row.Zip(c.IterationBuffer.Skip(41)).Where(t => t.First != Phase.None).Select(t => t.Second).DefaultIfEmpty().Max()}");
        }
        double two = Magnet2Edge();
        foreach (double zoom in new[] { 1e1, 1e3, 1e5, 1e7 })
        {
            const int more = 400_000; var c = Magnet(FractalType.Magnet2, w, 2, two, 0, zoom, more); int first = Array.FindIndex(Enumerable.Range(w, w).Select(i => PhaseOf(c, i, more)).ToArray(), p => p != Phase.None);
            Expect(first - w / 2 is 0 or 1, $"Magnet 2, q = {two:f10} at zoom {zoom:e0}: first pixel with a phase {first - w / 2:+0;-0;0} from the middle");
        }
    }

    /// <summary>Where Magnet 2 loses its attracting point between 0 and 1: the q at which map(y) = y has a double root there.</summary>
    private static double Magnet2Edge()
    {
        var l = PottsLattice.Magnet2; double lo = 1.5, hi = 2.5;
        for (int k = 0; k < 60; k++)
        {
            double q = (lo + hi) / 2, least = double.MaxValue;
            double at = 0; for (int i = 1; i < 900; i++) { double g = l.Step(i / 1000.0, q).Real - i / 1000.0; if (g < least) (least, at) = (g, i / 1000.0); }
            double a = at - 1e-3, b = at + 1e-3; for (int i = 0; i < 60; i++) { double m = a + (b - a) / 3, n = b - (b - a) / 3; if (l.Step(m, q).Real - m < l.Step(n, q).Real - n) b = n; else a = m; }
            least = Math.Min(least, l.Step((a + b) / 2, q).Real - (a + b) / 2);
            if (least < 0) lo = q; else hi = q;
        }
        return (lo + hi) / 2;
    }

    private static void Deep()
    {
        Console.WriteLine("The crossing q1 by perturbation, past double precision");
        // Eq. (41): q^3 - 5 q^2 + 11 q - 9 = 0.
        OD x = new(1.6388969195); for (int i = 0; i < 8; i++) x = x - (((x - 5.0) * x + 11.0) * x - 9.0) / ((x * 3.0 - 10.0) * x + 11.0);
        const int w = 201, h = 2, max = 4000;
        foreach (double zoom in new[] { 1e16, 1e30, 1e60, 1e90 })
        {
            var c = new EscapeTimeCalculator(w, h) { FractalType = FractalType.Magnet1, Zoom = zoom, MaxIterations = max, FractalParameters = new FractalParameters(), ColorMap = new PhaseMap() };
            c.SetDeepCentre(new DeepComplex(x, new OD(0)), null); c.Calculate(default);
            var (off, l, r) = Nearest(c, w, h / 2, max);
            Expect(off is 0 or 1 && l == Phase.Disordered && r == Phase.Ordered, $"zoom {zoom:e0}: change {off} from the middle pixel, {l} to {r}");
        }
    }

    // ── The temperature plane, as a User Equation ──

    internal static string Equation(int series, double q)
    {
        string n(double v) => v.ToString("0.###############", CultureInfo.InvariantCulture);
        return series == 2 ? $"((z*z + {n(q - 1)}) / (2*z + {n(q - 2)}))^2"
            : $"((z*z*z + {n(3 * (q - 1))}*z + {n((q - 1) * (q - 2))}) / (3*z*z + {n(3 * (q - 2))}*z + {n(q * q - 3 * q + 3)}))^2";
    }

    private static UserEquationCalculator Temperature(int w, int h, double cx, double cy, double zoom, double q, int series = 2, IColorMap? map = null, int max = 400, bool stop = true)
    {
        var c = new UserEquationCalculator(w, h)
        {
            CenterX = cx, CenterY = cy, Zoom = zoom, MaxIterations = max,
            FractalParameters = new FractalParameters { UserEquationSource = Equation(series, q), UserEquationSeed = "c", UserEquationBailoutCondition = stop ? "abs(z - 1) < 0.0001" : null, UserEquationColorInterior = !stop, EscapeRadius = 100, UserCodeOrigin = UserCodeOrigin.Interactive },
        };
        if (map != null) c.ColorMap = map;
        c.Calculate(default);
        return c;
    }

    private static void Plane()
    {
        Console.WriteLine("The temperature plane at fixed q as a User Equation in FF's own calculator");
        const int w = 401;
        foreach (var (series, q) in new[] { (2, 3.0), (2, 2.0), (2, 4.0), (3, 3.0) })
        {
            var l = new PottsLattice(series); var (yc, slope) = l.Critical(q); int touch = 0, views = 0;
            for (double zoom = 1; zoom <= 1e12; zoom *= 10)
            {
                var c = Temperature(w, 2, yc, 0, zoom, q, series); views++;
                // Converged pixels are stored with the full count, so the first escaped pixel is where the ordered phase begins.
                int first = Array.FindIndex(c.IterationBuffer, w, w, n => n < 400) - w;
                if (first - w / 2 is 0 or 1 && c.IterationBuffer.AsSpan(w + first, w - first).IndexOf(400) < 0) touch++; else Console.WriteLine($"  zoom {zoom:e0}: ordered from pixel {first - w / 2}");
            }
            // Steps to leave the ordering point grow by 1 per factor `slope` of distance.
            var near = Temperature(2, 2, yc + 1e-10, 0, 1e13, q, series); var far = Temperature(2, 2, yc + 1e-3, 0, 1e13, q, series);
            double measured = Math.Pow(1e7, 1.0 / (near.SmoothBuffer[3] - far.SmoothBuffer[3]));
            Expect(touch == views && Math.Abs(measured - slope) < 0.02, $"Magnet {series - 1}, q = {q}: ordering point {yc:f6} at the middle pixel in {touch} of {views} views (zoom 1 to 1e12); slope from the steps {measured:f4}, exact {slope:f4}");
        }
        const int s = 300; int equal = 0; var app = Temperature(s, s, 0.4, 0.013, 0.35, 3); double pitch = ViewCamera.PixelPitch(s, s, 0.35);
        for (int j = 0; j < s; j++)
            for (int i = 0; i < s; i++)
            {
                var (p, n) = PottsLattice.Magnet1.Fate(new(0.4 + (i - s / 2) * pitch, 0.013 + (j - s / 2) * pitch), 3, 400, 1e-4, 100);
                if ((p == Phase.Ordered ? n : 400) == app.IterationBuffer[j * s + i]) equal++;
            }
        Expect(equal > 0.999 * s * s, $"whole plane at q = 3: same phase and same steps to leave as the lattice maths at {equal} of {s * s} pixels");
    }

    /// <summary>Phase only, for the checks.</summary>
    private sealed class PhaseMap : IColorMap
    {
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; }
        public int Map(float smooth, float distance, int iterations) => unchecked((int)0xFF808080);
    }
}
