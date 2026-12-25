// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1344: --adaptiveaaprobe [threshold tolerance]. Adaptive anti-aliasing against
// full supersampling, on the CPU (no GPU kernel), for a set of Mandelbrot views at
// 2×2 and 4×4: the fraction of pixel-samples adaptive computes, both wall times,
// and the colour error of the adaptive image against the full one (mean and 99th
// percentile of the per-pixel largest channel difference, and the share of pixels
// off by more than 4 levels). Also checks, on every view, that unmarked pixels are
// exactly the one-sample render and that threshold −1 / tolerance 0 (every pixel,
// every sample) is the full image byte for byte.
// #1382: then the same for the ten 3D raymarchers (CPU march, default lighting) at
// their home views, and (#1382, the 2D part) for the 2D alt calculators: the
// EscapeTimeCalculator families, the root finders, the transcendental Julia sets,
// Lyapunov and a user equation. FF_AA_CASES=2d runs that last section alone, FF_AA_CASES=rest
// the families #1814 added (generated, Teardrop, Sandbox, the billiard, the waves, the Julibrot pair).
// Exit 0 = the checks pass; 1 = one failed.

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Lighting;

namespace FracturingFog
{
    internal static class AdaptiveAaProbe
    {
        private sealed record View(string Name, double Cx, double Cy, double Zoom, int MaxIter, Func<IColorMap> Theme);

        private static readonly View[] Views =
        [
            new("whole set", -0.5, 0.0, 1.0, 500, () => new HsvPalette()),
            new("seahorse 1e3", -0.7436, 0.1318, 1e3, 1000, () => new HsvPalette()),
            new("elephant 1e2", 0.2850, 0.0110, 1e2, 800, () => new HsvPalette()),
            new("minibrot 1e4", -1.7497, 0.0, 1e4, 1500, () => new HsvPalette()),
            new("spiral DD 1e14", -0.743643887037151, 0.13182590420533, 1e14, 3000, () => new HsvPalette()),
        ];

        public static int Run(string[] args)
        {
            double thr = args.Length > 1 ? double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : AdaptiveAa.DefaultThreshold;
            double tol = args.Length > 2 ? double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : AdaptiveAa.DefaultTolerance;
            const int W = 640, H = 360;
            int failures = 0;
            Console.WriteLine($"adaptiveaaprobe {W}x{H}, CPU, threshold {thr}, tolerance {tol}");
            bool only2D = Environment.GetEnvironmentVariable("FF_AA_CASES") is "2d" or "rest";
            foreach (int n in only2D ? Array.Empty<int>() : new[] { 4, 16 })
            {
                var quality = n == 4 ? QualityPreset.High : QualityPreset.Ultra;
                foreach (var v in Views)
                {
                    MandelbrotCalculator Calc() => new(W, H)
                    {
                        CenterX = v.Cx, CenterY = v.Cy, Zoom = v.Zoom, MaxIterations = v.MaxIter,
                        Quality = quality, ColorMap = v.Theme(),
                    };
                    var one = Calc(); one.Calculate();
                    var single = (uint[])one.ColorBuffer.Clone();

                    var full = Calc(); full.Calculate();
                    long t0 = Stopwatch.GetTimestamp();
                    Supersampling.AccumulateMandelbrot(full, n, AdaptiveAa.Off, CancellationToken.None);
                    double fullMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;

                    var ad = Calc(); ad.Calculate();
                    var mask = new byte[W * H];
                    Supersampling.BuildMask(ad.ColorBuffer, ad.IterationBuffer, ad.MaxIterations, W, H, thr, mask);
                    t0 = Stopwatch.GetTimestamp();
                    var st = Supersampling.AccumulateMandelbrot(ad, n, new AdaptiveAa(true, thr, tol), CancellationToken.None);
                    double adMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;

                    var every = Calc(); every.Calculate();
                    Supersampling.AccumulateMandelbrot(every, n, new AdaptiveAa(true, -1, 0), CancellationToken.None);

                    var err = new int[W * H];
                    for (int i = 0; i < err.Length; i++) err[i] = MaxDiff(ad.ColorBuffer[i], full.ColorBuffer[i]);
                    var sorted = err.OrderBy(e => e).ToArray();
                    double mean = err.Average();
                    int p99 = sorted[(int)(sorted.Length * 0.99)];
                    double over4 = err.Count(e => e > 4) * 100.0 / err.Length;

                    bool unmarkedOk = Enumerable.Range(0, W * H).All(i => mask[i] != 0 || ad.ColorBuffer[i] == single[i]);
                    bool everyOk = every.ColorBuffer.SequenceEqual(full.ColorBuffer);
                    if (!unmarkedOk) { failures++; Console.Error.WriteLine($"  FAIL {v.Name}: an unmarked pixel is not the one-sample colour"); }
                    if (!everyOk) { failures++; Console.Error.WriteLine($"  FAIL {v.Name}: every pixel / every sample differs from full"); }

                    Console.WriteLine($"  {n,2}x {v.Name,-15}: marked {st.Marked * 100.0 / st.Pixels,5:F1}%, samples {st.PixelSamples * 100.0 / st.FullPixelSamples,5:F1}% of full; " +
                        $"{fullMs,7:F0} -> {adMs,6:F0} ms ({fullMs / adMs:F1}x); error mean {mean:F2}, p99 {p99}, >4 levels {over4:F2}%");
                }
            }
            if (!only2D) failures += Run3D(W, H, thr, tol);
            failures += Run2D(W, H, thr, tol);
            Console.WriteLine(failures == 0 ? "adaptiveaaprobe OK" : $"adaptiveaaprobe FAIL: {failures}");
            return failures == 0 ? 0 : 1;
        }

        // #1382 — the 3D raymarchers.
        private static int Run3D(int w, int h, double thr, double tol)
        {
            int failures = 0;
            Console.WriteLine($"  3D raymarchers {w}x{h}, CPU march, default lighting:");
            var families = new (string Name, Func<IFractalCalculator> Make)[]
            {
                ("Mandelbulb", () => new MandelbulbCalculator(w, h)), ("Mandelbox", () => new MandelboxCalculator(w, h)),
                ("KIFS", () => new KifsCalculator(w, h)), ("Quat Julia", () => new QuatJuliaCalculator(w, h)),
                ("Quat Mandelbrot", () => new QuatMandelbrotCalculator(w, h)), ("Kleinian", () => new KleinianCalculator(w, h)),
                ("Bicomplex", () => new BicomplexMandelbrotCalculator(w, h)), ("Coquaternion", () => new CoquaternionMandelbrotCalculator(w, h)),
                ("Julibrot volume", () => new DualOrbitVolumeCalculator(w, h)), ("User Bulb", () => new UserBulbCalculator(w, h)),
            };
            foreach (int n in new[] { 4, 16 })
                foreach (var (name, make) in families)
                {
                    IFractalCalculator Calc(bool adaptive, double t, double tl)
                    {
                        var fx = LightingFxData.CreateDefault();
                        fx.UseGpuRender = false;
                        var c = make();
                        c.ColorMap = ColorPalette.BuiltIns[0];
                        ((dynamic)c).FractalParameters = new FractalParameters
                        {
                            Lighting = fx, UserBulbSource = "z^8 + c",
                            AdaptiveAa = adaptive, AdaptiveAaThreshold = t, AdaptiveAaTolerance = tl,
                        };
                        c.Calculate(CancellationToken.None);
                        return c;
                    }
                    var one = Calc(true, thr, tol);
                    var single = one.ColorBuffer.Take(w * h).ToArray();
                    var full = Calc(false, thr, tol);
                    long t0 = Stopwatch.GetTimestamp();
                    Supersampling.AccumulateAlt(full, n, CancellationToken.None, histogramEq: 0);
                    double fullMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                    var ad = Calc(true, thr, tol);
                    var mask = new byte[w * h];
                    Supersampling.BuildMask(single, null, 0, w, h, thr, mask);
                    t0 = Stopwatch.GetTimestamp();
                    var st = Supersampling.AccumulateAlt(ad, n, CancellationToken.None, histogramEq: 0);
                    double adMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                    var err = new int[w * h];
                    for (int i = 0; i < err.Length; i++) err[i] = MaxDiff(ad.ColorBuffer[i], full.ColorBuffer[i]);
                    var sorted = err.OrderBy(e => e).ToArray();
                    bool unmarkedOk = Enumerable.Range(0, w * h).All(i => mask[i] != 0 || ad.ColorBuffer[i] == single[i]);
                    if (!unmarkedOk) { failures++; Console.Error.WriteLine($"  FAIL {name}: an unmarked pixel is not the one-sample colour"); }
                    Console.WriteLine($"  {n,2}x {name,-15}: marked {st.Marked * 100.0 / st.Pixels,5:F1}%, samples {st.PixelSamples * 100.0 / st.FullPixelSamples,5:F1}% of full; " +
                        $"{fullMs,7:F0} -> {adMs,6:F0} ms ({fullMs / adMs:F1}x); error mean {err.Average():F2}, p99 {sorted[(int)(sorted.Length * 0.99)]}");
                }
            return failures;
        }

        // #1382 — the 2D alt calculators (escape-time families, root finders, …).
        private static int Run2D(int w, int h, double thr, double tol)
        {
            int failures = 0;
            Console.WriteLine($"  2D alt calculators {w}x{h}, CPU:");
            var c0 = new System.Numerics.Complex(-0.123, 0.745);   // the Douady rabbit
            var families = new (string Name, FractalType Type, double Cx, double Cy, double Zoom, int MaxIter, Action<FractalParameters>? Edit)[]
            {
                ("Julia", FractalType.Julia, 0, 0, 1, 1000, null),
                ("Julia rabbit", FractalType.Julia, 0, 0, 1, 1000, p => p.JuliaC = c0),
                ("Julia warp", FractalType.Julia, 0, 0, 1, 1000, p => { p.DomainWarpEnabled = true; p.DomainWarpStrength = 0.3; }),
                ("Burning Ship", FractalType.BurningShip, -1.76, -0.03, 20, 1000, null),
                ("Tricorn", FractalType.Tricorn, 0, 0, 1, 1000, null),
                ("Multibrot 3", FractalType.Multibrot, 0, 0, 1, 1000, null),
                ("Multibrot 7", FractalType.Multibrot, 0, 0, 1, 1000, p => p.MultibrotExponent = 7),
                ("Phoenix", FractalType.Phoenix, 0, 0, 1, 1000, null),
                ("Magnet 1", FractalType.Magnet1, 1, 0, 1, 500, null),
                ("Magnet 2", FractalType.Magnet2, 1, 0, 1, 500, null),
                ("Glynn", FractalType.Glynn, 0, 0, 1, 500, null),
                ("Spider", FractalType.Spider, 0, 0, 1, 1000, null),
                ("Newton", FractalType.Newton, 0, 0, 1, 64, null),
                ("Nova", FractalType.Nova, 0, 0, 1, 200, null),
                ("Halley", FractalType.Halley, 0, 0, 1, 64, null),
                ("Secant", FractalType.Secant, 0, 0, 1, 64, null),
                ("Transcendental", FractalType.TranscendentalJulia, 0, 0, 0.5, 200, null),
                ("Lyapunov", FractalType.Lyapunov, 2.9, 3.0, 1.7, 400, null),
                ("User equation", FractalType.UserEquation, 0, 0, 1, 500, p => p.UserEquationSource = "z*z*z + c"),
            };
            // #1814 — built as the poster builds them.
            var rest = new (string Name, FractalType Type, double Cx, double Cy, double Zoom, int MaxIter, Action<FractalParameters>? Edit)[]
            {
                ("Generated Z2", FractalType.GeneratedMandelbrotZ2, -0.5, 0, 1, 1000, null),
                ("Generated Z2 deep", FractalType.GeneratedMandelbrotZ2, -0.743643887037151, 0.13182590420533, 1e14, 800, null),
                ("Generated ship", FractalType.GeneratedBurningShip, -1.76, -0.03, 20, 1000, null),
                ("Teardrop", FractalType.TearDrop, 0, 0, 1, 1000, null),
                ("Sandbox", FractalType.Sandbox, 0, 0, 1, 300, p => p.SandboxSource = "z*z + c"),
                ("Precision field", FractalType.PrecisionField, -0.7436, 0.1318, 300, 500, null),
                ("Billiard", FractalType.ChaoticBilliard, 0, 0, 1, 500, null),
                ("Slit cascade", FractalType.SlitCascade, 0, 0, 1, 500, null),
                ("Talbot carpet", FractalType.TalbotCarpet, 0, 0, 1, 500, null),
                ("Julibrot pair", FractalType.JulibrotPair, 0, 0, 1, 500, null),
            };
            if (Environment.GetEnvironmentVariable("FF_AA_CASES") == "rest") families = rest;
            else if (Environment.GetEnvironmentVariable("FF_AA_CASES") != "2d") families = families.Concat(rest).ToArray();
            foreach (int n in new[] { 4, 16 })
                foreach (var fam in families)
                {
                    IFractalCalculator Calc(bool adaptive, double t, double tl)
                    {
                        IFractalCalculator c = fam.Type switch
                        {
                            FractalType.Newton or FractalType.Nova => new NewtonCalculator(w, h) { FractalType = fam.Type },
                            FractalType.Halley => new HalleyCalculator(w, h),
                            FractalType.Secant => new SecantCalculator(w, h),
                            FractalType.TranscendentalJulia => new TranscendentalJuliaCalculator(w, h),
                            FractalType.Lyapunov => new LyapunovCalculator(w, h),
                            FractalType.UserEquation => new UserEquationCalculator(w, h),
                            _ when rest.Any(r => r.Type == fam.Type) => Imaging.PosterRenderer.BuildCaptureCalculator(new Imaging.PosterRequest
                            {
                                FractalType = fam.Type, Width = w, Height = h, Zoom = fam.Zoom, MaxIterations = fam.MaxIter, Quality = QualityPreset.Extreme,
                                ColorMap = new HsvPalette(), FractalParameters = new FractalParameters(), Path = string.Empty,
                            })!,
                            _ => new EscapeTimeCalculator(w, h) { FractalType = fam.Type },
                        };
                        c.ColorMap = new HsvPalette();
                        c.CenterX = fam.Cx; c.CenterY = fam.Cy; c.Zoom = fam.Zoom; c.MaxIterations = fam.MaxIter;
                        var p = new FractalParameters { AdaptiveAa = adaptive, AdaptiveAaThreshold = t, AdaptiveAaTolerance = tl };
                        fam.Edit?.Invoke(p);
                        if (c is Calculators.Generated.IGeneratedCalculator g) Calculators.Generated.GeneratedCalculatorSettings.Take(g, p);
                        else ((dynamic)c).FractalParameters = p;
                        c.Calculate(CancellationToken.None);
                        return c;
                    }
                    var one = Calc(true, thr, tol);
                    var single = one.ColorBuffer.Take(w * h).ToArray();
                    var mask = new byte[w * h];
                    Supersampling.BuildMask(single, ((IAdaptiveAaCalculator)one).AdaptiveAaIterations, fam.MaxIter, w, h, thr, mask);
                    double fullMs = double.MaxValue, adMs = double.MaxValue;
                    IFractalCalculator full = one, ad = one;
                    SupersampleStats st = default;
                    for (int rep = 0; rep < 3; rep++)   // best of 3
                    {
                        full = Calc(false, thr, tol);
                        long t0 = Stopwatch.GetTimestamp();
                        Supersampling.AccumulateAlt(full, n, CancellationToken.None, histogramEq: 0);
                        fullMs = Math.Min(fullMs, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                        ad = Calc(true, thr, tol);
                        t0 = Stopwatch.GetTimestamp();
                        st = Supersampling.AccumulateAlt(ad, n, CancellationToken.None, histogramEq: 0);
                        adMs = Math.Min(adMs, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                    }
                    var every = Calc(true, -1, 0);
                    Supersampling.AccumulateAlt(every, n, CancellationToken.None, histogramEq: 0);
                    var err = new int[w * h];
                    for (int i = 0; i < err.Length; i++) err[i] = MaxDiff(ad.ColorBuffer[i], full.ColorBuffer[i]);
                    var sorted = err.OrderBy(e => e).ToArray();
                    bool unmarkedOk = Enumerable.Range(0, w * h).All(i => mask[i] != 0 || ad.ColorBuffer[i] == single[i]);
                    bool everyOk = every.ColorBuffer.AsSpan(0, w * h).SequenceEqual(full.ColorBuffer.AsSpan(0, w * h));
                    if (!unmarkedOk) { failures++; Console.Error.WriteLine($"  FAIL {fam.Name}: an unmarked pixel is not the one-sample colour"); }
                    if (!everyOk) { failures++; Console.Error.WriteLine($"  FAIL {fam.Name}: every pixel / every sample differs from full"); }
                    Console.WriteLine($"  {n,2}x {fam.Name,-15}: marked {st.Marked * 100.0 / st.Pixels,5:F1}%, samples {st.PixelSamples * 100.0 / st.FullPixelSamples,5:F1}% of full; " +
                        $"{fullMs,7:F0} -> {adMs,6:F0} ms ({fullMs / adMs:F1}x); error mean {err.Average():F2}, p99 {sorted[(int)(sorted.Length * 0.99)]}");
                }
            return failures;
        }

        private static int MaxDiff(uint a, uint b)
        {
            int m = 0;
            for (int s = 0; s < 32; s += 8) m = Math.Max(m, Math.Abs((int)((a >> s) & 0xFF) - (int)((b >> s) & 0xFF)));
            return m;
        }
    }
}
