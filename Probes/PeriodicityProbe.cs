// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1979: --periodicityprobe [W H]. The periodicity check (OrbitRepeat) in the escape-time loops, User
// Equation, Sandbox, a generated calculator and the perturbation engine: frame times with the check off
// and on, the pixels in set and the pixels it stopped, and the pixels whose colour or iteration count
// differ (must be 0). Per family an interior view (what it is for) and an exterior view (its overhead).
// Then the planes the engine cannot rebase on (Julia, Phoenix, Spider), which have no check there: the
// frame time at two caps shows whether an in-set pixel runs to the cap (it skips instead).
// Runs alternate off / on after a warm-up; the median of FF_PERIOD_REPS (default 9). FF_PERIOD_CAP
// (default 2000). FF_PERIOD_ONLY=<text> runs the rows whose name contains it. Exit 1 when a pixel differs.
// Last, #1980: the opt-in chaos early-out on User Equations (off / on at two caps), with the pixels whose
// colour it changed (allowed: a pixel that would have settled or escaped after a chaotic stretch).
// The idea is pauldelbrot's (fractalforums.org topic 5693; Docs/Resources-Bibliography.md).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using FracturingFog.Abstractions.Explore;
using FracturingFog.FFMath;
using FracturingFog.Interefaces;
using FracturingFog.Models;

namespace FracturingFog
{
    internal static class PeriodicityProbe
    {
        private static double Median(List<double> v) { v.Sort(); return v[v.Count / 2]; }

        private static double Time(IFractalCalculator c)
        {
            var sw = Stopwatch.StartNew();
            c.Calculate(CancellationToken.None);
            return sw.Elapsed.TotalMilliseconds;
        }

        public static int Run(string[] args)
        {
            int w = args.Length > 2 ? int.Parse(args[1]) : 640, h = args.Length > 2 ? int.Parse(args[2]) : 360;
            int reps = int.TryParse(Environment.GetEnvironmentVariable("FF_PERIOD_REPS"), out var r) ? r : 9;
            int cap = int.TryParse(Environment.GetEnvironmentVariable("FF_PERIOD_CAP"), out var cp) ? cp : 2000;
            string? only = Environment.GetEnvironmentVariable("FF_PERIOD_ONLY");
            var map = ColorPalette.BuiltIns[0];
            int bad = 0;

            EscapeTimeCalculator Esc(FractalType t, double x, double y, double zoom, Action<FractalParameters>? set = null)
            {
                var p = new FractalParameters();
                set?.Invoke(p);
                return new EscapeTimeCalculator(w, h)
                { FractalType = t, CenterX = x, CenterY = y, Zoom = zoom, ColorMap = map, Quality = QualityPreset.Ultra, FractalParameters = p };
            }
            UserEquationCalculator User(string eq, double x, double y, double zoom) => new(w, h)
            { CenterX = x, CenterY = y, Zoom = zoom, ColorMap = map, Quality = QualityPreset.Ultra, FractalParameters = new FractalParameters { UserEquationSource = eq } };

            void Row(string name, int n, Func<dynamic> make)
            {
                if (only != null && !name.Contains(only, StringComparison.OrdinalIgnoreCase)) return;
                dynamic off = make(), on = make();
                off.MaxIterations = n; on.MaxIterations = n;
                off.Periodicity = false; on.Periodicity = true;
                for (int i = 0; i < 2; i++) { Time(off); Time(on); }
                var a = new List<double>(); var b = new List<double>();
                for (int i = 0; i < reps; i++) { a.Add(Time(off)); b.Add(Time(on)); }
                double ms0 = Median(a), ms1 = Median(b);
                int inSet = 0, diff = 0;
                int[] i0 = off.IterationBuffer, i1 = on.IterationBuffer; uint[] c0 = off.ColorBuffer, c1 = on.ColorBuffer;
                for (int i = 0; i < w * h; i++) { if (i0[i] >= n) inSet++; if (i0[i] != i1[i] || c0[i] != c1[i]) diff++; }
                bad += diff;
                long stopped = on.LastPeriodicPixels;
                Console.WriteLine($"{name} | {n} | {ms0:F1} | {ms1:F1} | {ms0 / ms1:F2}x | {100.0 * inSet / (w * h):F1}% | {(inSet == 0 ? 0 : 100.0 * stopped / inSet):F0}% | {diff}");
            }

            Console.WriteLine($"periodicityprobe {w}x{h}, median of {reps}, {Environment.ProcessorCount} threads");
            Console.WriteLine("view | cap | off ms | on ms | speed-up | in set | of those stopped early | pixels that differ");
            var rabbit = (Action<FractalParameters>)(p => p.JuliaC = new(-0.123, 0.745));
            var basilica = (Action<FractalParameters>)(p => p.JuliaC = new(-0.9, 0));
            Row("Julia rabbit", cap, () => Esc(FractalType.Julia, 0, 0, 1, rabbit));
            Row("Julia c = -0.9", cap, () => Esc(FractalType.Julia, 0, 0, 1, basilica));
            Row("Julia exterior", cap, () => Esc(FractalType.Julia, 0, 0, 1, p => p.JuliaC = new(-0.7, 0.4)));
            Row("Multibrot 3", cap, () => Esc(FractalType.Multibrot, 0, 0, 1, p => p.MultibrotExponent = 3));
            Row("Multibrot 3 exterior", cap, () => Esc(FractalType.Multibrot, 0.52, 0.72, 40, p => p.MultibrotExponent = 3));
            Row("Tricorn", cap, () => Esc(FractalType.Tricorn, 0, 0, 1));
            Row("Burning Ship", cap, () => Esc(FractalType.BurningShip, -0.4, -0.4, 1));
            Row("Burning Ship armada", cap, () => Esc(FractalType.BurningShip, -1.75, -0.03, 30));
            Row("Phoenix", cap, () => Esc(FractalType.Phoenix, 0, 0, 1));
            Row("Spider", cap, () => Esc(FractalType.Spider, 0, 0, 1));
            Row("Glynn c = 0.1", cap, () => Esc(FractalType.Glynn, 0, 0, 1, p => p.GlynnC = new(0.1, 0)));
            Row("Glynn default", cap, () => Esc(FractalType.Glynn, 0, 0, 1));
            Row("Magnet 1", cap, () => Esc(FractalType.Magnet1, 1.5, 0, 0.5));
            Row("Magnet 1, no convergence test", cap, () => Esc(FractalType.Magnet1, 1.5, 0, 0.5, p => p.MagnetConvergence = false));
            Row("User Equation z*z + c", cap, () => User("z*z + c", -0.5, 0, 1));
            Row("User Equation z*z + c exterior", cap, () => User("z*z + c", -0.75, 0.2, 40));
            Row("User Equation sin(z) + c", cap, () => User("sin(z) + c", 0, 0, 0.7));
            Row("Sandbox z*z + c", cap, () => new SandboxCalculator(w, h)
            { CenterX = -0.5, Zoom = 1, ColorMap = map, FractalParameters = new FractalParameters { SandboxSource = "z*z + c" } });
            Row("Generated Z2", cap, () => new Calculators.Generated.MandelbrotZ2Calculator(w, h) { CenterX = -0.5, Zoom = 1, ColorMap = map });
            Row("Generated Z2 exterior", cap, () => new Calculators.Generated.MandelbrotZ2Calculator(w, h) { CenterX = -0.75, CenterY = 0.2, Zoom = 40, ColorMap = map });

            // The engine: a minibrot in part of the frame, the reference outside it.
            foreach (var (t, m, x, y) in new (FractalType, IDeepOrbitMap, double, double)[]
            {
                (FractalType.Multibrot, new MultibrotMap(3), -0.2302654090683, 1.3276480964335),
                (FractalType.Tricorn, new TricornMap(), 0.7718445063460, 1.3368739005342),
                (FractalType.BurningShip, new BurningShipMap(), -1.9, 0),
            })
            {
                if (only != null && !$"{t} deep".Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
                var at = ExactCentre.FromDeep(new DeepComplex(new OD(x), new OD(y)), 256);
                var mb = DeepGeneralFinder.FindMinibrot(m, at, -8);
                if (!mb.Found) { Console.WriteLine($"{t} deep: no minibrot found"); continue; }
                double zoom = Math.Pow(10, mb.ZoomLog10);
                int prec = mb.Point.Precision;
                var c = new ExactCentre(BigFloat.Add(mb.Point.Re, BigFloat.FromDouble(0.9 / zoom, prec), prec),
                                        BigFloat.Add(mb.Point.Im, BigFloat.FromDouble(0.7 / zoom, prec), prec));
                Row($"{t} deep 1e{mb.ZoomLog10:F1}, period {mb.Period}", Math.Max(2 * cap, 60 * mb.Period), () =>
                {
                    var e = Esc(t, 0, 0, zoom, p => p.MultibrotExponent = 3);
                    e.SetDeepCentre(c.ToDeep(), c);
                    return e;
                });
            }

            // No rebase, no check: does the time follow the cap?
            Console.WriteLine();
            Console.WriteLine("engine, planes without a rebase | in set | ms at cap 2000 | ms at cap 16000 | glitched | references | direct");
            foreach (var (name, make) in new (string, Func<EscapeTimeCalculator>)[]
            {
                ("Julia rabbit 1e13, interior", () => Esc(FractalType.Julia, 0.01, 0.02, 1e13, rabbit)),
                ("Julia rabbit 1e13, edge", () => Edge(Esc(FractalType.Julia, 0, 0, 1e13, rabbit), 0, 0, 1.4, 0.3)),
                ("Phoenix 1e13, interior", () => Esc(FractalType.Phoenix, 0.1, 0.05, 1e13)),
                ("Phoenix 1e13, edge", () => Edge(Esc(FractalType.Phoenix, 0, 0, 1e13), 0.1, 0, 0.5, 0.9)),
                ("Spider 1e13, interior", () => Esc(FractalType.Spider, -0.5, 0.1, 1e13)),
                ("Spider 1e13, edge", () => Edge(Esc(FractalType.Spider, 0, 0, 1e13), -0.5, 0.1, 0.6, 1.0)),
            })
            {
                if (only != null && !name.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
                var c = make();
                double Ms(int n) { c.MaxIterations = n; Time(c); var v = new List<double>(); for (int i = 0; i < 3; i++) v.Add(Time(c)); return Median(v); }
                double lo = Ms(2000), hi = Ms(16000);
                var st = c.LastPerturbationStats;
                Console.WriteLine($"{name} ({c.LastPrecisionLabel}) | {100.0 * c.IterationBuffer.Count(n => n >= 16000) / (w * h):F1}% | {lo:F1} | {hi:F1} | {st.GlitchedPixels} | {st.References} | {st.DirectPixels}");
            }
            Console.WriteLine();
            Console.WriteLine("User Equation, chaos early-out | cap | off ms | on ms | speed-up | stopped | iterations saved, of cap x pixels | pixels that differ");
            const string settle = "abs(z - prev) < 0.000001";
            foreach (var (name, eq, seed, x, y, zoom) in new[]
            {
                ("chaos, doubling map", "c * (z*z + 1)^2 / (4*z*(z*z - 1))", "0.3 + 0.4*i", 0.9, 0.2, 2.2),   // Milnor, arXiv:math/0402147
                ("chaos, Nova", "z - (z^3 - 1)/(3*z^2) + c", "1", -0.45, 0.0, 12.0),
                ("chaos, Newton", "z - (z^3 - 1)/(3*z^2)", "c", 0.0, 0.0, 1.0),
            })
                foreach (int n in new[] { cap, 4 * cap })
                {
                    if (only != null && !name.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
                    UserEquationCalculator Make(bool on)
                    {
                        var c = User(eq, x, y, zoom);
                        var p = c.FractalParameters;
                        p.UserEquationSeed = seed; p.UserEquationBailoutCondition = settle; p.UserEquationBailoutReplacesModulus = true;
                        p.ChaosEarlyOut = on; c.MaxIterations = n;
                        return c;
                    }
                    var off = Make(false); var with = Make(true);
                    Time(off); Time(with);
                    var a = new List<double>(); var b = new List<double>();
                    for (int i = 0; i < Math.Min(reps, 3); i++) { a.Add(Time(off)); b.Add(Time(with)); }
                    int diff = 0;
                    for (int i = 0; i < w * h; i++) if (off.ColorBuffer[i] != with.ColorBuffer[i]) diff++;
                    double ms0 = Median(a), ms1 = Median(b);
                    var (px, saved) = with.LastChaosStops;
                    Console.WriteLine($"{name} | {n} | {ms0:F0} | {ms1:F0} | {ms0 / ms1:F2}x | {100.0 * px / (w * h):F1}% | {100.0 * saved / ((double)n * w * h):F1}% | {diff}{(with.LastChaosSkip is { } why ? $" | not used: {why}" : "")}");
                }
            Console.WriteLine(bad == 0 ? "OK" : $"FAILED: {bad} pixels differ");
            return bad == 0 ? 0 : 1;
        }

        // Moves the centre onto the set's edge on the segment from (x0, y0) in set to (x1, y1) outside.
        private static EscapeTimeCalculator Edge(EscapeTimeCalculator c, double x0, double y0, double x1, double y1)
        {
            var one = new EscapeTimeCalculator(1, 1)
            { FractalType = c.FractalType, FractalParameters = c.FractalParameters, ColorMap = c.ColorMap, Quality = c.Quality, MaxIterations = 4000, Zoom = 1e9 };
            double lo = 0, hi = 1;
            for (int i = 0; i < 60; i++)
            {
                double t = 0.5 * (lo + hi);
                one.CenterX = x0 + t * (x1 - x0); one.CenterY = y0 + t * (y1 - y0);
                one.Calculate(CancellationToken.None);
                if (one.IterationBuffer[0] >= 4000) lo = t; else hi = t;
            }
            c.CenterX = x0 + lo * (x1 - x0); c.CenterY = y0 + lo * (y1 - y0);
            return c;
        }
    }
}
