// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1814 — adaptive anti-aliasing for the generated (CalculatorGen) calculators, built in and hot-loaded, and
// for the rest of the 2D families whose pixels depend on their own coordinate alone: Teardrop, Sandbox, the
// precision field, the chaotic billiard, the slit cascade, the Talbot carpet, the Julibrot pair and the black
// hole + ring fates. The invariants of S1382AdaptiveAa2DTests, on every path a mask can reach:
//   • a masked frame computes every marked pixel exactly as a full frame does and leaves every other pixel
//     untouched (a SIMD batch may write its unmarked lanes, with a full frame's values);
//   • adaptive with every pixel marked and no early stop is full supersampling, byte for byte;
//   • with the defaults, unmarked pixels are the one-sample render and fewer samples are taken;
//   • the modes that read the whole frame say so (MaskExact false) and take full samples;
//   • the region snapshot / --param / Command builder carry the settings, the view model shows them, the
//     poster and the live host honour them, a hot-loaded equation included.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FracturingFog.CalculatorGen;
using FracturingFog.Calculators.Generated;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1814AdaptiveAaRestTests(ITestOutputHelper output)
{
    private const int W = 101, H = 64, MaxIter = 150;   // 101: the SIMD cores' tail lanes

    // A fresh instance of a Compile & Load equation (the loader compiles each once per run).
    private static IGeneratedCalculator Hot(string dsl, int w, int h, StopCondition stop = default)
    {
        var r = CalculatorGenHotLoad.TryCompileAndLoad(dsl, "S1814Hot", stop);
        Assert.True(r.Ok, dsl + ": " + r.Error);
        return (IGeneratedCalculator)Activator.CreateInstance(r.CalculatorType!, w, h)!;
    }

    // (calculator, SIMD batches) of a named case.
    private static (IFractalCalculator C, bool Batches) Make(string name, FractalParameters p, int w = W, int h = H)
    {
        IFractalCalculator c;
        bool batches = false;
        string[] part = name.Split('|');
        switch (part[0])
        {
            case "Z2": c = new MandelbrotZ2Calculator(w, h) { CenterX = -0.5 }; batches = true; break;
            case "Z5": c = new MandelbrotZ5Calculator(w, h) { CenterX = 0 }; batches = true; break;
            case "gTricorn": c = new FracturingFog.Calculators.Generated.TricornCalculator(w, h) { CenterX = 0 }; batches = true; break;
            case "gShip": c = new FracturingFog.Calculators.Generated.BurningShipCalculator(w, h) { CenterX = -0.5, CenterY = -0.5 }; batches = true; break;
            case "Hot": c = Hot(part[1], w, h); c.CenterX = 0; batches = true; break;
            case "Stop": c = Hot(part[1], w, h, new StopCondition(part[2], part[3] == "only")); c.CenterX = 0; batches = true; break;   // #860
            case "HotEngine": c = Hot(part[1], w, h); c.CenterX = 0; ((dynamic)c).EngineZoomThreshold = 0.0; break;
            case "Z2dd": c = Deep(new MandelbrotZ2Calculator(w, h) { UseEngine = false }, 1e14); batches = true; break;
            case "Z2qd": c = Deep(new MandelbrotZ2Calculator(w, h) { UseEngine = false }, 1e27); break;
            case "Z2engine": c = Deep(new MandelbrotZ2Calculator(w, h) { UsePerturbation = true, UseBla = true }, 1e14); break;
            case "gTricornEngine": c = Deep(new FracturingFog.Calculators.Generated.TricornCalculator(w, h), 1e14); break;
            case "TearDrop": c = new TearDropCalculator(w, h) { CenterX = 0 }; break;
            case "TearDropDeep":
                // z -> -i z³/c³ + c from 0: c, c - i, then c - i again when ((c - i)/c)³ = 1, that is at
                // c = i/(1 - ω), ω = e^(2πi/3): -√3/6 + i/2. The fixed point's multiplier is 3/|c| = 5.2, so c
                // is a boundary point (Misiurewicz) and every pixel near it escapes at its own count.
                var td = new TearDropCalculator(w, h)
                {
                    CenterX = -0.28867513459481287, CenterXLo = -1.6725140369678172e-17, CenterX2 = 1.276488344935424e-33, CenterX3 = 7.668489145078998e-50,
                    CenterY = 0.5, Zoom = part[1] == "qd" ? 1e27 : 1e14, Quality = QualityPreset.Extreme,
                };
                td.DisableAcceleration = part[1] != "engine";
                c = td; break;
            case "Sandbox": p.SandboxSource = "z*z + c"; c = new SandboxCalculator(w, h) { CenterX = -0.5 }; break;
            case "Precision":
                p.PrecisionLowTier = PrecisionTier.Float; p.PrecisionHighTier = PrecisionTier.Double;
                c = new PrecisionFieldCalculator(w, h) { CenterX = -0.7436, CenterY = 0.1318, Zoom = 300 }; break;
            case "Billiard": c = new ChaoticBilliardCalculator(w, h); break;
            case "Slit":
                p.SlitCascadeView = Enum.Parse<SlitCascadeView>(part[1]);
                if (part.Length > 2) p.SlitCascadeWhiteLight = Enum.Parse<WhiteLightMode>(part[2]);
                c = new SlitCascadeCalculator(w, h) { Zoom = 1.6 }; break;
            case "Talbot":
                p.TalbotView = Enum.Parse<TalbotView>(part[1]);
                if (part.Length > 2) p.TalbotWhiteLight = Enum.Parse<WhiteLightMode>(part[2]);
                c = new TalbotCarpetCalculator(w, h); break;
            case "Pair":
                p.DualOrbitColorMode = Enum.Parse<DualOrbitColorMode>(part[1]);
                if (part.Length > 2) p.DualOrbitField = Enum.Parse<DualOrbitField>(part[2]);
                if (part.Length > 3) p.DualOrbitInterferencePaths = int.Parse(part[3]);
                if (part.Length > 4) p.DualOrbitPathLayout = Enum.Parse<DualOrbitPathLayout>(part[4]);
                c = new DualOrbitEscapeCalculator(w, h); break;
            case "Ring":
                p.BhRingView = BlackHoleRingView.Fates; p.BhRingFateTime = 300;
                c = new BlackHoleRingCalculator(w, h); break;
            default: throw new ArgumentOutOfRangeException(name);
        }
        c.ColorMap = ColorPalette.BuiltIns[0];
        c.MaxIterations = MaxIter;
        if (c is IGeneratedCalculator g) g.Take(p);
        else ((dynamic)c).FractalParameters = p;
        return (c, batches);
    }

    private static IFractalCalculator Deep(IFractalCalculator c, double zoom)
    {
        // Boundary points whose critical orbit is preperiodic, so every pixel near one escapes at its own
        // count: c = i of z² + c (0, i, i - 1, -i, i - 1, ...) and c = -2 of the Tricorn (0, -2, 2, 2, ...).
        if (c is MandelbrotZ2Calculator) { c.CenterX = 0; c.CenterY = 1; } else { c.CenterX = -2; c.CenterY = 0; }
        c.Zoom = zoom;
        return c;
    }

    public static readonly string[] Exact =
    {
        "Z2", "Z5", "gTricorn", "gShip", "Hot|z^3 + c*z + c", "Hot|sin(z) + c", "Hot|z^2 + c + 0.3*prev", "Hot|z^2 + c/(z + 1) + c",
        "Stop|z^2 + c|n > 0 && abs(z - prev) < 0.01|beside", "Stop|sin(z) + c|abs(im(z)) > 50|only",
        "Z2dd", "Z2qd", "Z2engine", "gTricornEngine", "HotEngine|z^2 + c + 0.3*prev",
        "TearDrop", "TearDropDeep|dd", "TearDropDeep|qd", "TearDropDeep|engine",
        "Sandbox", "Precision", "Billiard",
        "Slit|Intensity", "Slit|Intensity|TrueSpectrum", "Slit|Aperture", "Slit|HolderAlpha", "Slit|Domain",
        "Talbot|Intensity", "Talbot|Intensity|TrueSpectrum", "Talbot|Phase", "Talbot|Domain",
        "Pair|Field", "Pair|Field|ExternalAngleDelta", "Pair|Field|DualOutline", "Pair|Field|PathInterference",
        "Pair|Field|PathInterference|4|Ray", "Pair|Field|PathInterferenceDomain", "Pair|PerOrbitLayers", "Pair|Bivariate2D", "Pair|BoettcherDomain",
        "Ring",
    };

    public static TheoryData<string> ExactCases() { var d = new TheoryData<string>(); foreach (var s in Exact) d.Add(s); return d; }

    // One case per family: the ones the supersampling runs go over.
    public static TheoryData<string> FamilyCases()
    {
        var d = new TheoryData<string>();
        foreach (var s in new[] { "Z2", "gShip", "Hot|z^3 + c*z + c", "Z2dd", "Z2engine", "TearDrop", "Sandbox", "Precision", "Billiard",
                                  "Slit|Intensity", "Talbot|Intensity", "Pair|Field", "Pair|Field|PathInterference", "Ring" }) d.Add(s);
        return d;
    }

    private static FractalParameters Params(bool adaptive, double threshold = AdaptiveAa.DefaultThreshold, double tolerance = AdaptiveAa.DefaultTolerance)
        => new() { AdaptiveAa = adaptive, AdaptiveAaThreshold = threshold, AdaptiveAaTolerance = tolerance };

    // Every per-pixel buffer the calculator publishes (public arrays of the frame's size).
    private static Dictionary<string, Array> Buffers(IFractalCalculator c)
        => c.GetType().GetProperties()
            .Where(p => p.PropertyType.IsArray && p.GetIndexParameters().Length == 0 && p.Name != "PixelMask")
            .Select(p => (p.Name, A: p.GetValue(c) as Array))
            .Where(b => b.A != null && b.A.Length == c.Width * c.Height)
            .ToDictionary(b => b.Name, b => b.A!);

    private static uint[] Pixels(IFractalCalculator c) => c.ColorBuffer.Take(c.Width * c.Height).ToArray();

    private static void Run(IFractalCalculator c) => c.Calculate(CancellationToken.None);

    [Theory]
    [MemberData(nameof(ExactCases))]
    public void A_Masked_Frame_Computes_Marked_Pixels_As_A_Full_Frame_Does_And_No_Other(string name)
    {
        static void Sentinel(IFractalCalculator calc)
        {
            foreach (var a in Buffers(calc).Values)
            {
                if (a is uint[] u) Array.Fill(u, 0xDEADBEEFu);
                else if (a is int[] n) Array.Fill(n, -77);
                else if (a is float[] fl) Array.Fill(fl, -1234.5f);
            }
        }
        var (full, batches) = Make(name, Params(false));
        Sentinel(full);
        Run(full);
        Assert.DoesNotContain(0xDEADBEEFu, Pixels(full));   // precondition: a full frame writes every pixel
        Assert.True(Pixels(full).Distinct().Count() > (name is "Slit|Aperture" ? 1 : 3), "precondition: the view has something in it");
        var (c, _) = Make(name, Params(true));
        var ad = Assert.IsAssignableFrom<IAdaptiveAaCalculator>(c);
        Assert.True(ad.MaskExact);
        Assert.True(ad.AdaptiveAa.Enabled);
        Sentinel(c);
        var before = Buffers(c).ToDictionary(b => b.Key, b => (Array)b.Value.Clone());
        var mask = new byte[W * H];
        var rng = new Random(1814);
        for (int i = 0; i < mask.Length; i++) mask[i] = (byte)(rng.Next(5) == 0 ? 1 : 0);
        for (int i = 0; i < W; i++) mask[5 * W + i] = 0;   // a row with no marked pixel
        ad.PixelMask = mask;
        Run(c);
        ad.PixelMask = null;
        var fullBufs = Buffers(full);
        Assert.Contains("ColorBuffer", fullBufs.Keys);
        int untouched = 0;
        foreach (var (buf, a) in Buffers(c))
        {
            var fa = fullBufs[buf];
            // A buffer a frame allocates for itself starts at zero, not at the sentinel.
            before.TryGetValue(buf, out var ba);
            object zero = Activator.CreateInstance(a.GetType().GetElementType()!)!;
            for (int i = 0; i < mask.Length; i++)
            {
                object v = a.GetValue(i)!, fv = fa.GetValue(i)!;
                if (mask[i] != 0) Assert.True(v.Equals(fv), $"{name}: {buf}[{i}] marked {v} vs full {fv}");
                else if (v.Equals(ba != null ? ba.GetValue(i) : zero)) { if (buf == "ColorBuffer") untouched++; }
                else Assert.True(batches && v.Equals(fv), $"{name}: {buf}[{i}] unmarked, written {v} (full {fv})");
            }
        }
        Assert.True(untouched > W, $"{name}: precondition, the mask skipped pixels ({untouched})");
        if (!batches) Assert.Equal(mask.Count(b => b == 0), untouched);
        else
        {
            // Four pixels at a time: a group with no marked pixel is left alone.
            var now = c.ColorBuffer; var was = (uint[])before["ColorBuffer"];
            for (int y = 0; y < H; y++)
                for (int x = 0; x + 4 <= W; x += 4)
                    if (mask.AsSpan(y * W + x, 4).IndexOfAnyExcept((byte)0) < 0)
                        for (int i = y * W + x; i < y * W + x + 4; i++)
                            Assert.True(now[i] == was[i], $"{name}: pixel {i} is in a group with no marked pixel, and was computed");
        }

        // With the mask removed the next frame is a whole one again (nothing cached from the masked one).
        Run(c);
        foreach (var (buf, a) in Buffers(c))
            for (int i = 0; i < mask.Length; i++)
                Assert.True(a.GetValue(i)!.Equals(fullBufs[buf].GetValue(i)), $"{name}: {buf}[{i}] after the mask was removed");
    }

    private static (uint[] Px, SupersampleStats St) Super(string name, FractalParameters p, int samples, int alpha = 255)
    {
        p.InteriorAlpha = alpha;
        var (c, _) = Make(name, p);
        if (c is TearDropCalculator td) td.InteriorAlpha = alpha;
        if (c is SandboxCalculator sb) sb.InteriorAlpha = alpha;
        Run(c);
        var st = Supersampling.AccumulateAlt(c, samples, CancellationToken.None, histogramEq: 0);
        return (Pixels(c), st);
    }

    [Theory]
    [MemberData(nameof(FamilyCases))]
    public void Adaptive_With_Every_Pixel_And_Every_Sample_Is_Full_Supersampling(string name)
    {
        var (full, fst) = Super(name, Params(false), 4, alpha: 100);
        var (single, _) = Super(name, Params(false), 1, alpha: 100);
        Assert.NotEqual(single, full);   // precondition: the jitter changes the image
        Assert.Equal(W * H, fst.Marked);
        var (every, est) = Super(name, Params(true, threshold: -1, tolerance: 0), 4, alpha: 100);
        Assert.Equal(full, every);
        Assert.Equal(W * H, est.Marked);
        Assert.Equal(fst.PixelSamples, est.PixelSamples);
    }

    [Theory]
    [MemberData(nameof(FamilyCases))]
    public void Adaptive_Keeps_Unmarked_Pixels_At_One_Sample_And_Takes_Fewer_Samples(string name)
    {
        // The threshold per family: a smooth picture marks everything at the default 12.
        // The deep view is a slow gradient: a threshold of 2 marks its steps.
        foreach (double threshold in name == "Z2dd" ? new[] { 2.0 } : new[] { AdaptiveAa.DefaultThreshold, 40, 100 })
        {
            var (one, _) = Make(name, Params(true, threshold));
            Run(one);
            var single = Pixels(one);
            var ad1 = (IAdaptiveAaCalculator)one;
            var mask = new byte[W * H];
            int marked = Supersampling.BuildMask(single, ad1.AdaptiveAaIterations, MaxIter, W, H, threshold, mask);
            if (marked == W * H) continue;
            var (ad, st) = Super(name, Params(true, threshold), 16);
            var (full, _) = Super(name, Params(false), 16);
            Assert.Equal(marked, st.Marked);
            Assert.True(marked > 0, "precondition: some pixels are marked");
            for (int i = 0; i < mask.Length; i++)
                if (mask[i] == 0) Assert.Equal(single[i], ad[i]);
            Assert.True(st.PixelSamples < st.FullPixelSamples);
            double near = Enumerable.Range(0, W * H).Average(i => Dist(ad[i], full[i])), far = Enumerable.Range(0, W * H).Average(i => Dist(single[i], full[i]));
            output.WriteLine($"{name} at {threshold}: marked {marked * 100.0 / (W * H):F1}%, samples {st.PixelSamples * 100.0 / st.FullPixelSamples:F1}% of full, mean error {near:F2} (one sample {far:F2})");
            Assert.True(near < far, $"adaptive ({near:F4}) is closer to full supersampling than one sample ({far:F4})");
            return;
        }
        Assert.Fail($"{name}: every threshold marks every pixel");
    }

    private static int Dist(uint a, uint b)
    {
        int m = 0;
        for (int s = 0; s < 32; s += 8) m = Math.Max(m, Math.Abs((int)((a >> s) & 0xFF) - (int)((b >> s) & 0xFF)));
        return m;
    }

    [Fact]
    public void Modes_That_Read_The_Whole_Frame_Take_No_Mask()
    {
        static bool Exact(IFractalCalculator c, Action<FractalParameters>? set = null)
        {
            var p = Params(true);
            set?.Invoke(p);
            c.ColorMap = ColorPalette.BuiltIns[0];
            if (c is not IGeneratedCalculator) ((dynamic)c).FractalParameters = p;
            return ((IAdaptiveAaCalculator)c).MaskExact;
        }
        static DualOrbitEscapeCalculator Pair() => new(8, 8);
        Assert.True(Exact(Pair()));
        Assert.False(Exact(Pair(), p => p.DualOrbitLicSource = DualOrbitLicSource.SeparationDirection));
        Assert.False(Exact(Pair(), p => p.DualOrbitSplitHeight = true));
        Assert.False(Exact(Pair(), p => p.DualOrbitColorMode = DualOrbitColorMode.JointEqualised));
        Assert.False(Exact(Pair(), p => p.DualOrbitField = DualOrbitField.PathInterferenceDetections));
        Assert.False(Exact(Pair(), p => { p.DualOrbitField = DualOrbitField.PathInterferenceDomain; p.DualOrbitInterferenceContours = DomainContourMode.Phase; }));
        Assert.True(Exact(Pair(), p => { p.DualOrbitField = DualOrbitField.EscapeSeparation; p.DualOrbitInterferenceContours = DomainContourMode.Phase; }));
        Assert.True(Exact(new SlitCascadeCalculator(8, 8)));
        Assert.False(Exact(new SlitCascadeCalculator(8, 8), p => p.SlitCascadeView = SlitCascadeView.Detections));
        Assert.False(Exact(new SlitCascadeCalculator(8, 8), p => { p.SlitCascadeView = SlitCascadeView.Domain; p.SlitCascadeDomainContours = DomainContourMode.Phase; }));
        Assert.True(Exact(new TalbotCarpetCalculator(8, 8)));
        Assert.False(Exact(new TalbotCarpetCalculator(8, 8), p => p.TalbotView = TalbotView.Detections));
        Assert.False(Exact(new TalbotCarpetCalculator(8, 8), p => p.TalbotSliceOverlay = true));
        Assert.False(Exact(new TalbotCarpetCalculator(8, 8), p => { p.TalbotView = TalbotView.Domain; p.TalbotDomainContours = DomainContourMode.Phase; }));
        Assert.True(Exact(new ChaoticBilliardCalculator(8, 8)));
        Assert.False(Exact(new ChaoticBilliardCalculator(8, 8), p => p.BasinField = BasinField.Entropy));
        Assert.True(Exact(new BlackHoleRingCalculator(8, 8), p => p.BhRingView = BlackHoleRingView.Fates));
        Assert.False(Exact(new BlackHoleRingCalculator(8, 8), p => p.BhRingView = BlackHoleRingView.Section));
        Assert.False(Exact(new BlackHoleRingCalculator(8, 8), p =>
        {
            p.BhRingView = BlackHoleRingView.Fates; p.PhysicsSolidBlocks = true;
            PhysicsColouringCapabilities.MakeOutcomesFlat(FractalType.BlackHoleRingOrbits, p);
        }));
        // The template's own perturbation path picks references by which pixels glitch.
        Assert.True(Exact(new MandelbrotZ2Calculator(8, 8) { Zoom = 1e14, UsePerturbation = true }));
        Assert.False(Exact(new MandelbrotZ2Calculator(8, 8) { Zoom = 1e14, UsePerturbation = true, UseEngine = false }));
        Assert.True(Exact(new MandelbrotZ2Calculator(8, 8) { Zoom = 1e14, UseEngine = false }));
        Assert.False(Exact(new TearDropCalculator(8, 8) { Zoom = 1e14, UseEngine = false, Quality = QualityPreset.Extreme }));
        Assert.True(Exact(new TearDropCalculator(8, 8) { Zoom = 1e14, Quality = QualityPreset.Extreme }));
    }

    [Theory]
    [InlineData("Pair|Field|PathInterferenceDetections")]
    [InlineData("Slit|Detections")]
    public void A_Mode_Without_A_Mask_Falls_Back_To_Full_Supersampling(string name)
    {
        var (full, _) = Super(name, Params(false), 4);
        var (ad, st) = Super(name, Params(true), 4);
        Assert.Equal(full, ad);
        Assert.Equal(W * H, st.Marked);
    }

    [Fact]
    public void A_Masked_Pair_Frame_Leaves_No_Cached_Orbits_Behind()
    {
        var (c, _) = Make("Pair|Field", Params(true));
        var d = (DualOrbitEscapeCalculator)c;
        d.PixelMask = new byte[W * H];
        Run(d);
        d.PixelMask = null;
        Run(d);
        Assert.False(d.LastCalculateReusedOrbits);   // the masked frame computed nothing
        Run(d);
        Assert.True(d.LastCalculateReusedOrbits);    // precondition: a whole frame's orbits are reused
    }

    [Fact]
    public void A_Masked_Pair_Frame_Keeps_The_Readouts_Of_The_Whole_Frame()
    {
        var p = Params(true);
        p.DualOrbitField = DualOrbitField.BasinEntropy;
        var (c, _) = Make("Pair|Field", p);
        var d = (DualOrbitEscapeCalculator)c;
        d.FractalParameters.DualOrbitField = DualOrbitField.BasinEntropy;
        Run(d);
        var whole = (d.BasinEntropyMean, d.BasinEntropyBoundaryMean, d.BasinBoundaryFraction);
        Assert.True(whole.BasinEntropyMean > 0, "precondition: the frame has a mean");
        d.PixelMask = new byte[W * H];
        for (int i = 0; i < W * H; i++) d.PixelMask[i] = (byte)(i % W < W / 2 ? 1 : 0);
        d.CenterX += 0.4;   // far enough that the marked half has other values than before
        Run(d);
        Assert.Equal(whole, (d.BasinEntropyMean, d.BasinEntropyBoundaryMean, d.BasinBoundaryFraction));
        d.PixelMask = null;
        Run(d);
        Assert.NotEqual(whole, (d.BasinEntropyMean, d.BasinEntropyBoundaryMean, d.BasinBoundaryFraction));   // precondition
    }

    // ── Settings: snapshot, --param, view model, poster, live host ─────────────

    private static readonly FractalType[] NewTypes =
    {
        FractalType.GeneratedMandelbrotZ2, FractalType.GeneratedMandelbrotZ3, FractalType.GeneratedMandelbrotZ4, FractalType.GeneratedMandelbrotZ5,
        FractalType.GeneratedTricorn, FractalType.GeneratedBurningShip, FractalType.TearDrop, FractalType.Sandbox, FractalType.PrecisionField,
        FractalType.ChaoticBilliard, FractalType.SlitCascade, FractalType.TalbotCarpet, FractalType.JulibrotPair, FractalType.BlackHoleRingOrbits,
    };

    [Fact]
    public void The_Capability_List_Matches_The_Calculators_The_Poster_Builds()
    {
        // Every zoomable type: listed exactly when its calculator takes a mask.
        int seen = 0;
        foreach (var t in Enum.GetValues<FractalType>())
        {
            var c = FracturingFog.Imaging.PosterRenderer.BuildCaptureCalculator(new FracturingFog.Imaging.PosterRequest
            {
                FractalType = t, Width = 8, Height = 8, Zoom = 1, MaxIterations = 10, Quality = QualityPreset.Standard,
                ColorMap = ColorPalette.BuiltIns[0], FractalParameters = new FractalParameters(), Path = string.Empty,
            });
            if (c is not { SupportsZoomPan: true }) continue;
            seen++;
            bool lists = AdaptiveAaCapabilities.Supports(t);
            // Mandelbrot (#1344) has its own pass; Cosmic Web and Mirror Spheres are 3D with their own routes.
            if (t == FractalType.Mandelbrot) continue;
            Assert.True(lists == c is IAdaptiveAaCalculator, $"{t}: listed {lists}, {c.GetType().Name}");
        }
        Assert.True(seen > 40, $"precondition: the poster built {seen} zoomable calculators");
        foreach (var t in NewTypes) Assert.True(AdaptiveAaCapabilities.Supports(t), t.ToString());
    }

    [Fact]
    public void The_Snapshot_Param_And_Command_Builder_Carry_It()
    {
        foreach (var t in NewTypes)
        {
            Assert.Null(RegionFractalParams.Snapshot(t, new FractalParameters())?.AdaptiveAa);
            var p = new FractalParameters { AdaptiveAa = true, AdaptiveAaThreshold = 8, AdaptiveAaTolerance = 0.5 };
            var snap = RegionFractalParams.Snapshot(t, p)!;
            var args = new List<string> { "--fractal", t.ToString(), "--x", "0", "--y", "0", "--zoom", "1", "--out", "o.png" };
            foreach (var kv in snap.ToKeyValues()) { args.Add(FracturingFog.Batch.BatchFlags.Param); args.Add(kv.Key + "=" + kv.Value); }
            var cmd = FracturingFog.Cli.BatchCommandBuilder.Build(new FracturingFog.Cli.BatchCommandSnapshot { Fractal = t, Parameters = p, FamilyParams = snap.ToKeyValues() });
            Assert.Contains("AdaptiveAa=", cmd);
            Assert.True(FracturingFog.Batch.BatchOptions.TryParse(args.ToArray(), 0, out var opts, out var err), err);
            var overlay = RegionFractalParams.FromKeyValues(opts.Params, t, out var error);
            Assert.True(overlay != null, error);
            var q = new FractalParameters();
            overlay!.ApplyTo(q);
            Assert.True(q.AdaptiveAa && q.AdaptiveAaThreshold == 8 && q.AdaptiveAaTolerance == 0.5, t.ToString());
            RegionFractalParams.ResetFamilyToDefaults(t, q);
            Assert.False(q.AdaptiveAa, t.ToString());
        }
    }

    [Fact]
    public void The_View_Model_Shows_The_Controls()
    {
        foreach (var t in NewTypes)
        {
            var vm = new FracturingFog.UI.Avalonia.ViewModels.FractalParamsViewModel(t, new FractalParameters());
            Assert.True(t == FractalType.BlackHoleRingOrbits || vm.IsAdaptiveAa2D, t.ToString());   // the ring's row is on its Integration tab
            Assert.False(vm.HasNoParams, t.ToString());
        }
        foreach (var t in new[] { FractalType.Logistic, FractalType.StrangeAttractor, FractalType.MathPlane })
            Assert.False(new FracturingFog.UI.Avalonia.ViewModels.FractalParamsViewModel(t, new FractalParameters()).IsAdaptiveAa2D, t.ToString());
    }

    [Theory]
    [InlineData(FractalType.GeneratedMandelbrotZ3)]
    [InlineData(FractalType.GeneratedBurningShip)]
    [InlineData(FractalType.TearDrop)]
    [InlineData(FractalType.JulibrotPair)]
    public void The_Poster_Honours_It(FractalType t)
    {
        uint[] Poster(bool adaptive, double thr = AdaptiveAa.DefaultThreshold, double tol = AdaptiveAa.DefaultTolerance)
            => FracturingFog.Imaging.PosterRenderer.RenderToPixels(new FracturingFog.Imaging.PosterRequest
            {
                FractalType = t, Width = W, Height = H, Zoom = 1.0, MaxIterations = MaxIter, Quality = QualityPreset.Ultra,
                ColorMap = ColorPalette.BuiltIns[0], FractalParameters = Params(adaptive, thr, tol), Path = string.Empty,
            }, CancellationToken.None, out _, out _);
        var full = Poster(false);
        Assert.NotEqual(full, Poster(true));                       // the default mask leaves pixels at one sample
        Assert.Equal(full, Poster(true, thr: -1, tol: 0));         // every pixel, every sample
    }
}

/// <summary>#1814 — the live host takes the adaptive pass on a generated type and on a Compile &amp; Load equation.</summary>
[Collection(MandelbrotGpuStaticsCollection.Name)]
public sealed class S1814AdaptiveAaHostTests
{
    private sealed class Recorder : IFractalRenderer
    {
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "recorder";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    [Theory]
    [InlineData(FractalType.GeneratedMandelbrotZ2, true)]
    [InlineData(FractalType.GeneratedMandelbrotZ2, false)]
    [InlineData(FractalType.UserEquation, true)]
    public void The_Host_Hands_The_Views_Settings_To_A_Generated_Calculator(FractalType type, bool adaptive)
    {
        var s = new FractalViewState { FractalType = type, Zoom = 1.0, Quality = QualityPreset.High };
        s.FractalParameters.AdaptiveAa = adaptive;
        s.FractalParameters.InteriorAlpha = 90;
        s.FractalParameters.SolidRegionSkip = true;
        s.FractalParameters.SolidRegionAuto = false;
        using var host = new FractalRenderHost(new Recorder(), s, 256, 192, ColorPalette.BuiltIns[0]);
        if (type == FractalType.UserEquation)
        {
            var hot = CalculatorGenHotLoad.TryCompileAndLoad("z*z*z + c", "S1814host");
            Assert.True(hot.Ok, hot.Error);
            host.SetDynamicAltCalculator((IFractalCalculator)Activator.CreateInstance(hot.CalculatorType!, 256, 192)!);
        }
        int done = 0;
        host.FrameCompleted += (_, _) => Interlocked.Increment(ref done);
        host.Trigger(progressive: false);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (Volatile.Read(ref done) == 0 && sw.ElapsedMilliseconds < 60000) Thread.Sleep(10);
        var st = Assert.NotNull(host.LastSupersample);
        Assert.Equal(4, st.Samples);
        if (adaptive) Assert.True(st.Marked > 0 && st.Marked < st.Pixels, $"marked {st.Marked} of {st.Pixels}");
        else Assert.Equal(st.Pixels, st.Marked);
        var g = Assert.IsAssignableFrom<IGeneratedCalculator>(host.ActiveAltCalculator);
        Assert.Equal(90, g.InteriorAlpha);
        // The User Equation type has no solid-region control: its compiled calculator does not skip.
        Assert.Equal(type != FractalType.UserEquation, g.SolidRegionSkip);
    }
}
