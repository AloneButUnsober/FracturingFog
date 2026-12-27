// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1271: --odorbitprobe [orbits|tiers|render|moved|exact|break]... (default: all).
// How accurate the octuple-double (OD) reference orbit is at zoom 1e70 and deeper, over 100,000
// steps and more. The measure is explained in OdOrbit.cs: the orbit's rounding acts as one shift of
// the centre, given here in pixels of a 3840-pixel frame.
//   orbits  every site's OD orbit: the largest single rounding error, the shift at 1e100, the step
//           where the computed orbit leaves the true one, and the shift found from the true orbit;
//   tiers   the same for DD, QD, OD and BigFloat (AP) orbits, each at the deepest zoom it serves;
//   render  frames with FF's own OD reference against frames with an exact one, 1e74 to 1e109;
//   moved   a reference with too few bits on purpose: the frame must be the exact frame of the
//           centre moved by the predicted shift;
//   exact   sampled pixels of the deepest frames iterated exactly;
//   period  minibrots from 1e14 to 1e106: does the reference stop at its period (#2422)?
//   break   OD kept past its range (1e112 to 1e130): where the picture goes wrong.
// Report: Docs/Technical/OD-Orbit-Accuracy.md.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using FracturingFog.Abstractions.Explore;
using FracturingFog.FFMath;
using FracturingFog.Models;

namespace FracturingFog
{
    internal static class OdOrbitProbe
    {
        private const double Width = 3840;
        private static readonly FixedPoint F = new(1400);
        private static int _bad;

        private static void Line(string s) => Console.WriteLine(s);
        private static string N(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
        private static void Expect(bool ok, string what) { Line($"  {(ok ? "ok  " : "FAIL")} {what}"); if (!ok) _bad++; }

        private static double PixelLog10(double zoomLog10, double width = Width) => Math.Log10(3.5 / width) - zoomLog10;
        private static double Log10(FloatExp v) => v.Log2Abs() * 0.30102999566398120;
        // A size from its log10, also past double's range.
        private static string Pow(double log10) => double.IsNegativeInfinity(log10) ? "0"
            : log10 > -4 && log10 < 5 ? N(Math.Pow(10, log10), "G3") : $"{N(Math.Pow(10, log10 - Math.Floor(log10)), "F1")}e{(int)Math.Floor(log10)}";

        // ── Sites ─────────────────────────────────────────────────────────────

        private static OD Od(string s) => OdOrbit.ToOD(F, F.Of(BigFloat.Parse(s, 620)));

        // The three nested minibrots were found for this probe by DeepNucleusFinder inside the period-1808 one of
        // S1319OdExactAddTests, near its copy of the Misiurewicz point below.
        private static readonly OrbitSite P34352 = new("minibrot, period 34,352 (1e74)", Od("-1.991815129690194330851677565740887329936938975357616303675792575643264257727629673443543184805639185827420001372490571470462316806853519207757883058894939181699023677"), Od("-0.000005524041575397243190912502372593918662063949345197253029157296929296715249929740864203774921234285733687292045312913722450812384810366382538520729266446686901867"));
        private static readonly OrbitSite P180800 = new("minibrot, period 180,800 (1e94)", Od("-1.991815129690194330851677565740887329936938975357616303675792575643264255031493990063679980921903618828395150983900821254722249034176029006122501519539768156260658143"), Od("-0.000005524041575397243190912502372593918662063949345197253029157296929296170439677193791659779040760034932964614616286410533918197983054008766896796868807667529697422"));
        private static readonly OrbitSite P213344 = new("minibrot, period 213,344 (1e99)", Od("-1.991815129690194330851677565740887329936938975357616303675792575643264255031493989880482953534637140889044709775579041697137827267841187609751364825591921024137970037"), Od("-0.000005524041575397243190912502372593918662063949345197253029157296929296170439676972487879139738312013369001326378484661312216171360918516987377976870043863060636659"));
        // fractadyne bench-kit (rith), also in BigFloatProbe; see the bibliography.
        private static readonly OrbitSite P951094 = new("minibrot, period 951,094 (1e68)",
            new OD(-0.028041054305504548, 1.3292199503012176e-18, -5.275751227722853e-35, -4.2033498374722585e-51, 2.1867860643118847e-67, -1.2673249633835861e-83, -2.7319253065659894e-100, -1.9376664330122738e-116),
            new OD(-0.6948927538996524, 5.189489838305484e-17, 5.567887477024055e-34, 1.3765984796783024e-50, 7.914053078872335e-67, -5.2156113374567495e-83, -1.2800174978852658e-99, -7.991933193373865e-116));
        // The Misiurewicz point of --qdfloorsweep and S1884SharedOrbitApTests.
        private static readonly OrbitSite Spiral = new("spiral centre (Misiurewicz point)", Od("-0.10109636384562216102578544573862256546380544282625348387693117766078084074047058427482121981051677903340453190855674119397154614426091188235570390768030161575841814343"), Od("0.956286510809141500771096057729977435809833336510529170034314321500524659065716732526978410787339807204344472492646928436675240656746572265620081571974155131383122805488"));
        // Bounded for ever, since every real point of [-2, 1/4] is; its digits do not end.
        private static readonly OrbitSite Real = new("real chaotic, c = -sqrt(3.7)", OdOrbit.ToOD(F, -Sqrt(new BigInteger(37) * BigInteger.Pow(2, 2 * F.Bits) / 10)), OD.Zero);
        // About pi/sqrt(1e-9) and pi/3e-5 steps in the gap of the cusp and between the two large disks: slow passages.
        private static readonly OrbitSite Cusp = new("cusp gap, 1/4 + 1e-9", new OD(0.25) + 1.0000000012345e-9, OD.Zero);
        private static readonly OrbitSite Seahorse = new("gap at -3/4, 3e-5 up", new OD(-0.75), new OD(3.0000000012345e-5));

        private static readonly OrbitSite[] All = [P34352, P180800, P213344, P951094, Spiral, Real, Cusp, Seahorse];

        private static BigInteger Sqrt(BigInteger v)
        {
            var x = BigInteger.One << (int)(v.GetBitLength() / 2 + 1);
            while (true) { var y = (x + v / x) >> 1; if (y >= x) return x; x = y; }
        }

        // ── Orbits in each of FF's arithmetics ────────────────────────────────

        private const int DD = 2, QD = 4, OD8 = 8;

        /// <summary>FF's reference orbit in DD, QD or OD at the site rounded to that many limbs, measured.</summary>
        private static ShiftResult Shift(OrbitSite c, int limbs, int maxIter, double zoomLog10, bool follow)
        {
            double[] x = Limbs(c.X), y = Limbs(c.Y);
            double[][] re, im; int length; bool escaped;
            if (limbs == DD)
            {
                var o = MandelbrotCalculator.ComputeReferenceOrbitDDPublic(x[0], x[1], y[0], y[1], maxIter);
                (re, im, length, escaped) = ([o.Zr, o.ZrLo], [o.Zi, o.ZiLo], o.RefLen, o.Escaped);
            }
            else if (limbs == QD)
            {
                var o = MandelbrotCalculator.ComputeReferenceOrbitQDPublic(x[0], x[1], x[2], x[3], y[0], y[1], y[2], y[3], maxIter);
                (re, im, length, escaped) = ([o.Zr, o.ZrLo, o.ZrX2, o.ZrX3], [o.Zi, o.ZiLo, o.ZiX2, o.ZiX3], o.RefLen, o.Escaped);
            }
            else
            {
                var o = OdRef(c, maxIter);
                (re, im, length, escaped) = ([o.Zr, o.ZrLo, o.ZrX2, o.ZrX3, o.ZrX4, o.ZrX5, o.ZrX6, o.ZrX7],
                    [o.Zi, o.ZiLo, o.ZiX2, o.ZiX3, o.ZiX4, o.ZiX5, o.ZiX6, o.ZiX7], o.RefLen, o.Escaped);
            }
            int stop = Back(n => (re[0][n], im[0][n]), length, zoomLog10);
            BigInteger Sum(double[][] a, int n) { var s = BigInteger.Zero; foreach (var l in a) s += F.Of(l[n]); return s; }
            BigInteger cx = 0, cy = 0;
            for (int i = 0; i < limbs; i++) { cx += F.Of(x[i]); cy += F.Of(y[i]); }
            var r = OdOrbit.Measure(F, cx, cy, stop, n => (Sum(re, n), Sum(im, n)), PixelLog10(zoomLog10), follow);
            r.End = stop < length ? "returns" : escaped ? "escapes" : "bounded";
            return r;
        }

        // The step at which |Z_n| is below the pixel size: FF stops there (#1614).
        private static int Back(Func<int, (double Re, double Im)> z, int length, double zoomLog10)
        {
            double tol2 = Math.Pow(10, 2 * PixelLog10(Math.Min(zoomLog10, 140)));
            for (int n = 1; n < length; n++) { var (a, b) = z(n); if (a * a + b * b < tol2) return n; }
            return length;
        }

        private static double[] Limbs(OD a) => [a.X0, a.X1, a.X2, a.X3, a.X4, a.X5, a.X6, a.X7];

        private static MandelbrotCalculator.OrbitOD OdRef(OrbitSite c, int maxIter) => MandelbrotCalculator.ComputeReferenceOrbitODPublic(
            c.X.X0, c.X.X1, c.X.X2, c.X.X3, c.X.X4, c.X.X5, c.X.X6, c.X.X7,
            c.Y.X0, c.Y.X1, c.Y.X2, c.Y.X3, c.Y.X4, c.Y.X5, c.Y.X6, c.Y.X7, maxIter);

        /// <summary>The BigFloat orbit, the steps of ComputeReferenceOrbitAP at PrecisionForZoom's bits.</summary>
        private static ShiftResult ShiftAp(OrbitSite c, int maxIter, double zoomLog10)
        {
            int prec = BigFloat.PrecisionForZoom(zoomLog10);
            var fp = new FixedPoint(2 * prec + 200);
            BigFloat cx = BigFloat.FromOD(c.X, prec), cy = BigFloat.FromOD(c.Y, prec);
            BigFloat zr = BigFloat.Zero(prec), zi = BigFloat.Zero(prec);
            var orbit = new List<(BigFloat, BigFloat)>(maxIter + 1) { (zr, zi) };
            bool escaped = false;
            while (orbit.Count <= maxIter && !escaped)
            {
                BigFloat a = BigFloat.Mul(zr, zr, prec), b = BigFloat.Mul(zi, zi, prec), m = BigFloat.Mul(zr, zi, prec);
                zi = BigFloat.Add(m.ScaleB(1), cy, prec);
                zr = BigFloat.Add(BigFloat.Sub(a, b, prec), cx, prec);
                orbit.Add((zr, zi));
                double x = zr.ToDouble(), y = zi.ToDouble();
                escaped = x * x + y * y >= 512.0 * 512.0;
            }
            int length = orbit.Count - 1, stop = Back(n => (orbit[n].Item1.ToDouble(), orbit[n].Item2.ToDouble()), length, zoomLog10);
            var r = OdOrbit.Measure(fp, fp.Of(cx), fp.Of(cy), stop, n => (fp.Of(orbit[n].Item1), fp.Of(orbit[n].Item2)), PixelLog10(zoomLog10), false);
            r.End = stop < length ? "returns" : escaped ? "escapes" : "bounded";
            return r;
        }

        // Rows in parallel, printed in order.
        private static T[] Rows<T>(int count, Func<int, T> row)
        {
            var r = new T[count];
            Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, i => r[i] = row(i));
            return r;
        }

        // ── The parts ─────────────────────────────────────────────────────────

        private static void Orbits()
        {
            Line("The OD reference orbit at 1e100, 3840 pixels wide (pixel 9.1e-104)");
            Line($"  {"site",-36}{"steps",9} {"end",-8}{"worst step",11}{"shift, px",11}{"any step",11}{"leaves at",10}{"two ways",10}{"1/100 px at",12}");
            var rows = Rows(All.Length, i => Shift(All[i], OD8, 1_000_000 < Cap(All[i]) ? 1_000_000 : Cap(All[i]), 100, true));
            double px = PixelLog10(100), worst = double.NegativeInfinity, worstStep = double.NegativeInfinity, disagree = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                var r = rows[i];
                double s = Log10(r.Shift) - px, any = Log10(r.ShiftAny) - px;
                worst = Math.Max(worst, any); worstStep = Math.Max(worstStep, r.WorstStepLog2);
                if (r.Compared > 0) disagree = Math.Max(disagree, r.WorstDisagreement);
                Line($"  {All[i].Name,-36}{r.Steps,9:N0} {r.End,-8}{"2^" + N(r.WorstStepLog2, "F1"),11}{Pow(s),11}{Pow(any),11}"
                   + $"{(r.LostAt == 0 ? "never" : r.LostAt.ToString("N0", CultureInfo.InvariantCulture)),10}{(r.Compared > 0 ? N(r.WorstDisagreement, "0.0e0") : "-"),10}{"1e" + N(100 - 2 - any, "F0"),12}");
            }
            Expect(worstStep < -415, $"no step's rounding error is above 2^-415 of its operands (worst 2^{N(worstStep, "F1")})");
            Expect(disagree < 1e-6, $"the shift from single steps equals the shift from the true orbit (within {N(disagree, "0.0e0")})");
            Expect(worst < -10, $"the reference is off by less than 1e-10 pixels at 1e100 everywhere (worst {Pow(worst)})");
            Expect(rows[5].LostAt is > 0 and < 5000 && rows[5].Steps >= 100_000, "and yet the chaotic orbit leaves the true one within 5,000 steps of 200,000");
        }

        private static int Cap(OrbitSite c) => c == Real ? 200_000 : 1_000_000;

        private static void Tiers()
        {
            Line("Every arithmetic at the deepest zoom it serves: shift in pixels, 3840 wide");
            Line($"  {"site",-36}{"DD 1e25",11}{"QD 1e50",11}{"OD 1e100",11}{"OD 1e110",11}{"AP 1e110",11}{"AP 1e300",11}{"AP 1e1000",11}");
            var jobs = new List<Func<double>>();
            const int iter = 120_000;
            foreach (var c in All)
            {
                double Px(ShiftResult r, double z) => Log10(r.ShiftAny) - PixelLog10(z);
                jobs.Add(() => Px(Shift(c, DD, iter, 25, false), 25));
                jobs.Add(() => Px(Shift(c, QD, iter, 50, false), 50));
                jobs.Add(() => Px(Shift(c, OD8, iter, 100, false), 100));
                jobs.Add(() => Px(Shift(c, OD8, iter, 110, false), 110));
                jobs.Add(() => Px(ShiftAp(c, iter, 110), 110));
                jobs.Add(() => Px(ShiftAp(c, iter, 300), 300));
                jobs.Add(() => Px(ShiftAp(c, iter / 6, 1000), 1000));
            }
            var v = Rows(jobs.Count, i => jobs[i]());
            for (int i = 0; i < All.Length; i++) Line($"  {All[i].Name,-36}" + string.Concat(Enumerable.Range(0, 7).Select(k => $"{Pow(v[i * 7 + k]),11}")));
            double[] w = Enumerable.Range(0, 7).Select(k => Enumerable.Range(0, All.Length).Max(i => v[i * 7 + k])).ToArray();
            Line($"  {"worst",-36}" + string.Concat(w.Select(q => $"{Pow(q),11}")));
            Expect(w.Max() < -1, $"no arithmetic is off by a tenth of a pixel at its deepest zoom (worst {Pow(w.Max())})");
        }

        // ── Frames ────────────────────────────────────────────────────────────

        private sealed record Frame(int[] Count, string Label, int W, int H, int Period, double Seconds);

        // An orbit for a frame to use: a plain OD one, or with its period in FF's shared BigFloat form.
        private sealed record Seed(MandelbrotCalculator.OrbitOD Od, MandelbrotCalculator.OrbitAP? Periodic);

        private static Frame Render(OrbitSite c, double zoomLog10, int w, int h, int maxIter, Seed? seed, double apFrom = 400)
        {
            var k = new MandelbrotCalculator(w, h)
            {
                Quality = QualityPreset.Extreme, MaxIterations = maxIter, Zoom = Math.Pow(10, zoomLog10), ColorMap = new HsvPalette(),
                CenterX = c.X.X0, CenterXLo = c.X.X1, CenterX2 = c.X.X2, CenterX3 = c.X.X3, CenterX4 = c.X.X4, CenterX5 = c.X.X5, CenterX6 = c.X.X6, CenterX7 = c.X.X7,
                CenterY = c.Y.X0, CenterYLo = c.Y.X1, CenterY2 = c.Y.X2, CenterY3 = c.Y.X3, CenterY4 = c.Y.X4, CenterY5 = c.Y.X5, CenterY6 = c.Y.X6, CenterY7 = c.Y.X7,
                ApReferenceZoomLog10 = seed?.Periodic != null ? 0 : apFrom,
            };
            if (seed?.Periodic is { } q) { k.SetDepth(q.Exact); k.SeedReferenceOrbitAP(q); }
            else if (seed != null) k.SeedReferenceOrbitOD(seed.Od);
            int built = k.ReferenceOrbitGeneration;
            var sw = Stopwatch.StartNew();
            k.Calculate(CancellationToken.None);
            if (seed != null && k.ReferenceOrbitGeneration != built) throw new InvalidOperationException($"{c.Name}: the frame did not take the orbit it was given");
            return new Frame((int[])k.IterationBuffer.Clone(), k.LastPrecisionLabel, w, h, k.ReferencePeriod, sw.Elapsed.TotalSeconds);
        }

        // A reference of an exact orbit, or FF's OD one, for a frame of `iter` iterations. It ends one step after
        // the period of a nucleus, as FF's own does (#1614): the pixel loop starts over from there. `roundTo`
        // bits after the point (0: exact; -1: exact, at a centre moved a few pixels off the nucleus).
        private static Seed Exact(in View v, int roundTo = 0) => Ending(OdOrbit.Orbit(F, v.C, F.Of(v.C.X), F.Of(v.C.Y), v.Length, roundTo), v, mustReturn: roundTo == 0);
        private static Seed OdSeed(in View v) => Ending(OdRef(v.C, v.Length), v);

        private static Seed Ending(MandelbrotCalculator.OrbitOD o, in View v, bool mustReturn = true)
        {
            if (v.Period == 0) return new Seed(o, null);
            // Starting over is right when |Z_p| is far below |dZ_p/dc| times a pixel, the size of the pixels' own delta there.
            var d = CFx.Zero;
            for (int n = 0; n < v.Period; n++) d = (CFx.Of(o.Zr[n], o.Zi[n]) * d).Twice().PlusOne();
            double left = Math.Log10(Math.Sqrt(o.Zr[v.Period] * o.Zr[v.Period] + o.Zi[v.Period] * o.Zi[v.Period])) - Log10(d.Magnitude()) - PixelLog10(v.Zoom, 160);
            if (mustReturn && !(left < -6)) throw new InvalidOperationException($"{v.C.Name}: the orbit comes back to 1e{left:F1} pixels at {v.Period}");
            var od = new MandelbrotCalculator.OrbitOD
            {
                CentreX = o.CentreX, CentreXLo = o.CentreXLo, CentreX2 = o.CentreX2, CentreX3 = o.CentreX3, CentreX4 = o.CentreX4, CentreX5 = o.CentreX5, CentreX6 = o.CentreX6, CentreX7 = o.CentreX7,
                CentreY = o.CentreY, CentreYLo = o.CentreYLo, CentreY2 = o.CentreY2, CentreY3 = o.CentreY3, CentreY4 = o.CentreY4, CentreY5 = o.CentreY5, CentreY6 = o.CentreY6, CentreY7 = o.CentreY7,
                MaxIter = v.Iter, RefLen = v.Length, Escaped = false,
                Zr = o.Zr, ZrLo = o.ZrLo, ZrX2 = o.ZrX2, ZrX3 = o.ZrX3, ZrX4 = o.ZrX4, ZrX5 = o.ZrX5, ZrX6 = o.ZrX6, ZrX7 = o.ZrX7,
                Zi = o.Zi, ZiLo = o.ZiLo, ZiX2 = o.ZiX2, ZiX3 = o.ZiX3, ZiX4 = o.ZiX4, ZiX5 = o.ZiX5, ZiX6 = o.ZiX6, ZiX7 = o.ZiX7,
            };
            // The distance to the nucleus |Z_p / (dZ_p/dc)|, squared, as ComputeReferenceOrbitAP keeps it (#2032).
            const int bits = 700;
            double near2 = Math.Pow(10, 2 * Math.Min(left, -6) + 2 * PixelLog10(v.Zoom, 160));
            return new Seed(od, new MandelbrotCalculator.OrbitAP
            {
                Od = od, Exact = ExactCentre.FromDeep(new DeepComplex(v.C.X, v.C.Y), bits), Precision = bits,
                Period = v.Period, PeriodZ2 = near2, PeriodZ2Fx = FloatExp.FromLog10(2 * Math.Min(left, -6) + 2 * PixelLog10(v.Zoom, 160)),
            });
        }

        // Pixels whose counts differ. The middle pixel lies on the centre itself: its count hangs on the
        // last digits of the centre, not on the zoom, and says nothing about the frame.
        private static int Compare(Frame a, Frame b)
            => Enumerable.Range(0, a.Count.Length).Count(i => a.Count[i] != b.Count[i] && i != a.H / 2 * a.W + a.W / 2);

        /// <summary>Site, log10 zoom, iteration cap, and the period when the centre is a nucleus (else 0).</summary>
        private readonly record struct View(OrbitSite C, double Zoom, int Iter, int Period = 0)
        {
            public int Length => Period > 0 ? Period + 1 : Iter;
            public string Name => C.Name.Split(" (")[0] + " at 1e" + N(Zoom, "0");
        }

        private static readonly View[] Views =
        [
            new(P34352, 74, 34352 * 20, 34352), new(P213344, 99, 213344 * 20, 213344),
            new(Spiral, 70, 20_000), new(Spiral, 100, 20_000), new(Spiral, 109, 20_000), new(Real, 100, 20_000),
        ];

        private static void Renders()
        {
            Line("Frames of 160 x 120 with FF's OD reference orbit against frames with an exact one");
            Line($"  {"view",-46}{"counts",9}{"set, %",8}{"OD own",9}{"OD seeded",11}{"BigFloat",10}{"period",9}{"seconds",9}{"  BigFloat: period, seconds"}");
            int bad = 0, kinds = int.MaxValue;
            foreach (var v in Views)
            {
                var (c, zoom, iter) = (v.C, v.Zoom, v.Iter);
                var truth = Render(c, zoom, 160, 120, iter, Exact(v));
                var own = Render(c, zoom, 160, 120, iter, null);
                var seeded = Render(c, zoom, 160, 120, iter, OdSeed(v));
                var ap = Render(c, zoom, 160, 120, iter, null, 0);
                int a = Compare(own, truth), b = Compare(seeded, truth), d = Compare(ap, truth);
                bad = Math.Max(bad, Math.Max(a, b)); kinds = Math.Min(kinds, truth.Count.Distinct().Count());
                Line($"  {v.Name,-46}{truth.Count.Distinct().Count(),9}{N(100.0 * truth.Count.Count(n => n >= iter) / truth.Count.Length, "F1"),8}{a,9}{b,11}{d,10}{own.Period,9}{N(own.Seconds, "F2"),9}  {ap.Period}, {N(ap.Seconds, "F2")}");
            }
            Expect(kinds >= 10, $"every view shows structure (at least {kinds} different counts)");
            Expect(bad == 0, $"the OD orbit and the exact orbit give the same count at every pixel but the middle one (worst {bad} of 19,199)");
        }

        private static void Moved()
        {
            Line("A reference with too few bits, on purpose: is the frame the exact frame of the moved centre?");
            Line($"  {"view",-46}{"bits",6}{"predicted shift, px",22}{"differs from true",19}{"from moved",12}{"moved 0.001 px more",21}");
            bool ok = true; int tested = 0;
            foreach (var v in new[] { Views[0], Views[3], Views[1] })
            {
                var (c, zoom, iter) = (v.C, v.Zoom, v.Iter);
                const int w = 160, h = 120;
                BigInteger cx = F.Of(c.X), cy = F.Of(c.Y);
                double px = PixelLog10(zoom, w);
                var truth = Render(c, zoom, w, h, iter, Exact(v));
                int found = 0;
                for (int bits = (int)(zoom * 3.3219) + 7; bits > 40 && found < 2; bits--)
                {
                    var poorOrbit = Exact(v, bits);
                    var o = poorOrbit.Od;
                    int stop = v.Period > 0 ? v.Period : o.RefLen;
                    BigInteger Z(double[][] a, int n) { var s = BigInteger.Zero; foreach (var l in a) s += F.Of(l[n]); return s; }
                    double[][] re = [o.Zr, o.ZrLo, o.ZrX2, o.ZrX3, o.ZrX4, o.ZrX5, o.ZrX6, o.ZrX7], im = [o.Zi, o.ZiLo, o.ZiX2, o.ZiX3, o.ZiX4, o.ZiX5, o.ZiX6, o.ZiX7];
                    var m = OdOrbit.Measure(F, cx, cy, stop, n => (Z(re, n), Z(im, n)), px, false);
                    var s = m.At;
                    double size = Math.Pow(10, Log10(s.Magnitude()) - px);
                    if (size < 0.5) continue;
                    if (size > 60) break;
                    found++; tested++;
                    BigInteger mx = cx + F.Of(BigFloat.FromFloatExp(s.Re, 600)), my = cy + F.Of(BigFloat.FromFloatExp(s.Im, 600));
                    var there = new OrbitSite(c.Name, OdOrbit.ToOD(F, mx), OdOrbit.ToOD(F, my));
                    var poor = Render(c, zoom, w, h, iter, poorOrbit);
                    var moved = Render(there, zoom, w, h, iter, Exact(v with { C = there }, -1));
                    var further = new OrbitSite(c.Name, OdOrbit.ToOD(F, mx + F.Of(0.001 * 3.5 / w / Math.Pow(10, zoom))), there.Y);
                    int a = Compare(poor, truth), b = Compare(poor, moved), e = Compare(moved, Render(further, zoom, w, h, iter, Exact(v with { C = further }, -1)));
                    var pixel = FloatExp.FromLog10(px);
                    Line($"  {v.Name,-46}{bits,6}{$"({N((s.Re / pixel).ToDouble(), "F2")}, {N((s.Im / pixel).ToDouble(), "F2")})",22}{N(100.0 * a / (w * h), "F1") + " %",19}{N(100.0 * b / (w * h), "F2") + " %",12}{N(100.0 * e / (w * h), "F2") + " %",21}");
                    ok &= b <= e && b * 1.5 < a;
                }
            }
            Expect(ok && tested >= 4, $"in all {tested} cases the frame is that of the moved centre, to 0.001 pixels or better");
        }

        private static void ExactPixels()
        {
            Line("Sampled pixels iterated exactly (FF's own frame, own OD orbit)");
            foreach (var v in new[] { Views[1], Views[3] })
            {
                var (c, zoom, iter) = (v.C, v.Zoom, v.Iter);
                const int w = 160, h = 120, samples = 48;
                var f = Render(c, zoom, w, h, iter, null);
                var truth = Render(c, zoom, w, h, iter, Exact(v));
                var rng = new Random(1271);
                var idx = Enumerable.Range(0, w * h).OrderBy(_ => rng.Next()).Take(samples).ToArray();
                var small = new FixedPoint(480);
                BigInteger cx = small.Of(c.X), cy = small.Of(c.Y);
                double px = 3.5 / Math.Max(w, h) / Math.Pow(10, zoom);
                var want = new int[samples];
                Parallel.For(0, samples, q => want[q] = OdOrbit.Count(small, cx + small.Of((idx[q] % w - w * 0.5) * px), cy + small.Of((idx[q] / w - h * 0.5) * px), iter));
                int same = Enumerable.Range(0, samples).Count(q => f.Count[idx[q]] == want[q]), sameTruth = Enumerable.Range(0, samples).Count(q => truth.Count[idx[q]] == want[q]);
                int off = Enumerable.Range(0, samples).Max(q => Math.Abs(f.Count[idx[q]] - want[q]));
                Line($"  {v.Name,-46}{same,4} of {samples} exact (with an exact reference {sameTruth}); largest difference {off}; {want.Distinct().Count()} different counts, {want.Min():N0} to {want.Max():N0}");
                Expect(same >= samples * 9 / 10 && idx.All(i => f.Count[i] == truth.Count[i]) && want.Distinct().Count() > samples / 6,
                    "nine in ten or more are exact, and an exact reference would not change one of them (a miss comes from the pixel's own double arithmetic)");
            }
        }

        private static void Periods()
        {
            Line("Minibrots every four decades: is the reference orbit stopped at the period? (cap 100,000)");
            Line($"  {"zoom",7}  {"arithmetic",-12}{"period",8}{"found",8}{"steps",9}{"frame, ms",11}{"BigFloat: found",17}{"frame, ms",11}{"counts differ",15}");
            var centre = new ExactCentre(BigFloat.FromOD(Spiral.X, 480), BigFloat.FromOD(Spiral.Y, 480));
            var ladder = Rows(25, i =>
            {
                double radius = -(8 + 2 * i);
                var d = DeepNucleusFinder.Detect(centre, radius, 5000);
                return d.Found ? DeepNucleusFinder.Find(centre, d.Period, radius + 3) : default;
            });
            int missed = 0, wrong = 0, rows = 0;
            (Frame Own, Frame Big)? large = null;
            foreach (var f in ladder)
            {
                if (!f.Found) continue;
                double zoom = DeepNucleusFinder.Frame(f).ZoomLog10;
                if (zoom > 109.5) continue;
                var c = new OrbitSite("minibrot", OdOrbit.ToOD(F, F.Of(f.Nucleus.Re)), OdOrbit.ToOD(F, F.Of(f.Nucleus.Im)));
                Frame Best(double ap, int w = 160, int h = 120) { Frame? b = null; for (int k = 0; k < 3; k++) { var q = Render(c, zoom, w, h, 100_000, null, ap); if (b == null || q.Seconds < b.Seconds) b = q; } return b!; }
                Frame own = Best(400), big = Best(0);
                if (f.Period == 396) large = (Best(400, 1920, 1080), Best(0, 1920, 1080));
                int d = Compare(own, big);
                rows++; if (!own.Label.StartsWith("DD")) wrong = Math.Max(wrong, d);
                if (own.Period == 0) missed++;
                Line($"  {"1e" + N(zoom, "F1"),7}  {own.Label,-12}{f.Period,8}{own.Period,8}{(own.Period > 0 ? own.Period + 1 : 100_000),9:N0}{N(own.Seconds * 1000, "F0"),11}{big.Period,17}{N(big.Seconds * 1000, "F0"),11}{d,15}");
            }
            Line($"  found in {rows - missed} of {rows} frames");
            if (large is { } l) Line($"  1920 x 1080, the period-396 one: {N(l.Own.Seconds * 1000, "F0")} ms, BigFloat {N(l.Big.Seconds * 1000, "F0")} ms, {Compare(l.Own, l.Big)} counts differ");
            Expect(rows >= 20 && wrong <= 2, $"a missed period costs time, not accuracy: at most {wrong} of 19,199 counts differ in the QD and OD frames");
        }

        private static void Break()
        {
            Line("OD kept past its range (FF changes to BigFloat at 1e110): pixels that differ from an exact reference, 160 x 120");
            foreach (var c in new[] { Spiral, Real })
            {
                var row = new List<string>();
                int before = 0, first = 0;
                foreach (int zoom in new[] { 104, 108, 110, 112, 114, 116, 118, 120, 122, 124, 126, 128, 130 })
                {
                    var v = new View(c, zoom, 20_000);
                    int d = Compare(Render(c, zoom, 160, 120, v.Iter, OdSeed(v)), Render(c, zoom, 160, 120, v.Iter, Exact(v)));
                    row.Add($"1e{zoom}: {d}");
                    if (zoom <= 110) before = Math.Max(before, d);
                    if (d > 0 && first == 0) first = zoom;
                }
                Line($"  {c.Name,-36}{string.Join(", ", row)}");
                Expect(before == 0 && (first == 0 || first > 110), $"no pixel differs up to 1e110 (first at {(first == 0 ? "none" : "1e" + first)})");
            }
        }

        public static int Run(string[] args)
        {
            var parts = new (string Name, Action Go)[] { ("orbits", Orbits), ("tiers", Tiers), ("render", Renders), ("moved", Moved), ("exact", ExactPixels), ("period", Periods), ("break", Break) };
            var words = args.Skip(1).ToArray();
            if (words.Any(w => parts.All(p => p.Name != w))) { Line("words: " + string.Join(" ", parts.Select(p => p.Name))); return 2; }
            MandelbrotCalculator.UseGpuPerturbation = false;
            MandelbrotCalculator.UseGpuReferenceOrbit = false;
            foreach (var (name, go) in parts)
            {
                if (words.Length > 0 && !words.Contains(name)) continue;
                var sw = Stopwatch.StartNew();
                go();
                Line($"  ({name}: {N(sw.Elapsed.TotalSeconds, "F1")} s)\n");
            }
            Line(_bad == 0 ? "all checks passed" : $"{_bad} check(s) FAILED");
            return _bad == 0 ? 0 : 1;
        }
    }
}
