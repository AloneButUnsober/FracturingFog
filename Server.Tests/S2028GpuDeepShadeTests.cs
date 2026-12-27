// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2028 — a GPU deep frame is coloured on the GPU (GpuDeepShade, DeepShadeKernelSource) and
// only the colours come back; the iterations, smooth count, distance, normals and final
// z / dz follow when something reads them. The reference is the same kernel's frame coloured
// by the CPU pass (UseGpuDeepShade off), which existing tests hold against the CPU routes.
//   • colours (Vulkan): every built-in theme with an HLSL palette, 1e15 to 1e47, within
//     GpuDeepShade's bar; ColorGen themes reading every input; every deep kernel route;
//   • everything else bit for bit: the eight buffers whatever is read first, the warp
//     waste and the in-set / late counts the shader takes, a recolour and an equalisation;
//   • who stays on the CPU: the switch, the batch's eager readback, themes without HLSL or
//     whose HLSL isn't the CPU map's, distances past a float, solid-region passes;
//   • lifetime: another calculator's dispatch lands a pending frame, its own next frame
//     drops it, a CPU frame after it isn't overwritten;
//   • the live host reads nothing back for a plain deep frame.
// The D3D11 backend runs the same comparison in --deephostprobe.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using FracturingFog.FFMath;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Vulkan;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(MandelbrotGpuStaticsCollection.Name)]   // writes the UseGpu* statics
public sealed class S2028GpuDeepShadeTests : IDisposable
{
    private const int W = 64, H = 48;
    // MandelbrotCalculator.GpuAuxPending: iterations | smooth | final z | distance (8) | normals (16).
    private const int Pending = (int)GpuAuxOutputs.All | 8 | 16;

    private readonly ITestOutputHelper _out;
    private readonly double _budget = MandelbrotKernelSource.PerturbBudgetMs;
    private readonly bool _gp = MandelbrotCalculator.UseGpuPerturbation, _sa = MandelbrotCalculator.UseGpuSeriesApproximation,
        _bla = MandelbrotCalculator.UseGpuBla, _la = MandelbrotCalculator.UseGpuLa, _laFx = MandelbrotCalculator.UseGpuLaFloatExp;
    private readonly GpuDeepPrecision _prec = MandelbrotCalculator.GpuDeepPrecisionMode;

    public S2028GpuDeepShadeTests(ITestOutputHelper output)
    {
        _out = output;
        MandelbrotKernelSource.PerturbBudgetMs = 0;   // no too-slow abort under load
        MandelbrotCalculator.UseGpuPerturbation = true;
        Select(Route.Double);
        GpuDeferredReadback.Enabled = true;
    }

    public void Dispose()
    {
        MandelbrotKernelSource.PerturbBudgetMs = _budget;
        MandelbrotCalculator.UseGpuPerturbation = _gp;
        MandelbrotCalculator.UseGpuSeriesApproximation = _sa;
        MandelbrotCalculator.UseGpuBla = _bla;
        MandelbrotCalculator.UseGpuLa = _la;
        MandelbrotCalculator.UseGpuLaFloatExp = _laFx;
        MandelbrotCalculator.GpuDeepPrecisionMode = _prec;
        GpuDeferredReadback.Reset();
        GpuWavefront.Reset();
    }

    private static VulkanComputeKernel Device()
    {
        var k = VulkanComputeKernel.TryCreateWithOwnContext();
        if (k is null) Assert.Skip("no Vulkan device on this host");
        if (!k.SupportsPerturbation) Assert.Skip("the Vulkan device has no fp64");
        return k;
    }

    // ── views and routes ───────────────────────────────────────────────────

    public enum Route { Double, Sa, Bla, La, FloatExp, Float2, LaFloatExp }

    private static void Select(Route r)
    {
        MandelbrotCalculator.UseGpuSeriesApproximation = r == Route.Sa;
        MandelbrotCalculator.UseGpuBla = r == Route.Bla;
        MandelbrotCalculator.UseGpuLa = r == Route.La;
        MandelbrotCalculator.UseGpuLaFloatExp = r == Route.LaFloatExp;
        MandelbrotCalculator.GpuDeepPrecisionMode = r switch
        {
            Route.FloatExp => GpuDeepPrecision.Fp32,
            Route.Float2 or Route.LaFloatExp => GpuDeepPrecision.Fp32x2,
            _ => GpuDeepPrecision.Double,
        };
    }

    // Around the Misiurewicz point c = i every pixel escapes; the minibrot view (S1660's p448,
    // at its zoom ~3e33) has in-set pixels too.
    private static MandelbrotCalculator Make(double zoom, IColorMap map, IGpuKernel? k, bool shade, int maxIter = 0, int w = W, int h = H)
    {
        if (zoom == Mini)
            return new MandelbrotCalculator(w, h)
            {
                Quality = QualityPreset.Extreme, ColorMap = map, GpuKernel = k, UseGpuDeepShade = shade, UseGpuCompute = false,
                CenterX = -0.7145519151951202, CenterXLo = -2.0790192891565988e-17, CenterX2 = 1.1753166641509792e-33, CenterX3 = -8.102457136962753e-50,
                CenterY = -0.35402073332318235, CenterYLo = 2.5477179573089096e-17, CenterY2 = -6.072997541261718e-34, CenterY3 = -1.8911088656798612e-50,
                Zoom = 5.176068e33 * 3.5 * H / (4.0 * W), MaxIterations = 13440,
            };
        return new MandelbrotCalculator(w, h)
        {
            Quality = QualityPreset.Extreme, ColorMap = map, GpuKernel = k, UseGpuDeepShade = shade, UseGpuCompute = false,
            CenterX = 0, CenterY = 1, Zoom = zoom, MaxIterations = maxIter > 0 ? maxIter : 600 + (int)(80 * Math.Log10(zoom)),
        };
    }

    private const double Mini = -1;

    private static MandelbrotCalculator Frame(double zoom, IColorMap map, IGpuKernel k, bool shade, int maxIter = 0, int w = W, int h = H)
    {
        var c = Make(zoom, map, k, shade, maxIter, w, h);
        c.Calculate(CancellationToken.None);
        Assert.True(c.LastFrameUsedGpuPerturbation, $"the GPU did not run: {c.LastGpuRoute.Detail}");
        return c;
    }

    private static IColorMap Theme(string src)
        => InterpretedColorMap.TryCreate(src, null, out string? err) ?? throw new InvalidOperationException(err);

    private static IEnumerable<IColorMap> HlslThemes() => ColorPalette.BuiltIns.Where(m => m is IGpuHlslPalette);

    private static bool Same<T>(T[] a, T[] b) where T : unmanaged
        => MemoryMarshal.AsBytes(a.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan()));

    private static (int Max, double Share) ColourDiff(uint[] a, uint[] b)
    {
        int max = 0, far = 0;
        for (int i = 0; i < a.Length; i++)
        {
            int d = 0;
            for (int s = 0; s < 32; s += 8) d = Math.Max(d, Math.Abs((int)(a[i] >> s & 255) - (int)(b[i] >> s & 255)));
            max = Math.Max(max, d);
            if (d > GpuDeepShade.ColourTolerance) far++;
        }
        return (max, (double)far / a.Length);
    }

    // The buffers that differ, "" when none (reading them lands a pending frame).
    private static string AuxDiff(MandelbrotCalculator a, MandelbrotCalculator b)
    {
        var bad = new List<string>();
        if (!Same(a.IterationBuffer, b.IterationBuffer)) bad.Add("iterations");
        if (!Same(a.SmoothBuffer, b.SmoothBuffer)) bad.Add("smooth");
        if (!Same(a.DistanceBuffer, b.DistanceBuffer)) bad.Add("distance");
        if (!Same(a.NormalXBuffer, b.NormalXBuffer)) bad.Add("normal x");
        if (!Same(a.NormalYBuffer, b.NormalYBuffer)) bad.Add("normal y");
        if (!Same(a.FinalZrBuffer, b.FinalZrBuffer) || !Same(a.FinalZiBuffer, b.FinalZiBuffer)) bad.Add("final z");
        if (!Same(a.FinalDrBuffer, b.FinalDrBuffer) || !Same(a.FinalDiBuffer, b.FinalDiBuffer)) bad.Add("final dz");
        return string.Join(", ", bad);
    }

    private static void AssertFrame(MandelbrotCalculator gpu, MandelbrotCalculator cpu, string what, int minColours = 20)
    {
        Assert.True(gpu.LastFrameUsedGpuDeepShade, $"{what}: not coloured on the GPU");
        Assert.False(cpu.LastFrameUsedGpuDeepShade);
        Assert.Equal(Pending, gpu.GpuAuxPending);   // nothing but the colours came back
        Assert.Equal(0, cpu.GpuAuxPending);
        var (max, share) = ColourDiff(gpu.ColorBuffer, cpu.ColorBuffer);
        Assert.True(share <= GpuDeepShade.MaxFarShare, $"{what}: {share:P2} of the colours past {GpuDeepShade.ColourTolerance}, at most {max}");
        Assert.True(cpu.ColorBuffer.Distinct().Count() > minColours, $"{what}: precondition: a picture ({cpu.ColorBuffer.Distinct().Count()} colours)");
        Assert.Equal(cpu.LastGpuWarpWaste, gpu.LastGpuWarpWaste);
        int cap = gpu.MaxIterations, inSet = cpu.IterationBuffer.Count(i => i >= cap), late = cpu.IterationBuffer.Count(i => i < cap && i >= cap / 2);
        Assert.Equal((inSet, late), gpu.GpuFrameCounts);
        Assert.Equal(inSet < W * H, gpu.GpuFrameAnyEscaped);
        Assert.Equal(Pending, gpu.GpuAuxPending);   // (the counts didn't read them)
        Assert.Equal("", AuxDiff(gpu, cpu));
        Assert.Equal(0, gpu.GpuAuxPending);
    }

    // ── colours ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData(Mini)]
    [InlineData(1e15)]
    [InlineData(1e30)]   // the distance is a float, in complex-plane units
    [InlineData(1e47)]   // far below one
    public void Every_Built_In_Hlsl_Theme_Colours_As_The_Cpu_Pass(double zoom)
    {
        using var k = Device();
        int shaded = 0;
        foreach (var map in HlslThemes())
        {
            string id = ((IGpuHlslPalette)map).PaletteId;
            var gpu = Frame(zoom, map, k, true);
            if (map is IGpuHlslPalette { MatchesCpuMap: false }) { Assert.False(gpu.LastFrameUsedGpuDeepShade, id); continue; }
            var cpu = Frame(zoom, map, k, false);
            shaded++;
            // Solar Wind MOD's corona is full at a deep frame's tiny distances and whitens most colours.
            AssertFrame(gpu, cpu, id, map is SolarWindMapMOD ? 8 : 20);
        }
        Assert.True(shaded >= 18, $"{shaded} themes");
        _out.WriteLine($"{shaded} themes");
    }

    // MatchesCpuMap is false for exactly the themes whose shallow GPU frame, the same HLSL,
    // has other colours than their CPU map gives for that frame's values (#2361).
    [Fact]
    public void The_Themes_Left_To_The_Cpu_Are_The_Ones_Whose_Hlsl_Differs()
    {
        using var k = Device();
        foreach (var map in HlslThemes())
        {
            var p = (IGpuHlslPalette)map;
            var c = new MandelbrotCalculator(160, 120) { ColorMap = map, GpuKernel = k, UseGpuCompute = true, CenterX = -0.7453, CenterY = 0.1127, Zoom = 300, MaxIterations = 600 };
            c.Calculate(CancellationToken.None);
            Assert.True(c.LastFrameUsedGpuCompute && k.HasGpuPalette);
            int far = 0, escaped = 0;
            for (int i = 0; i < c.ColorBuffer.Length; i++)
            {
                int it = c.IterationBuffer[i];
                if (it >= 600) continue;
                escaped++;
                uint cpu = (uint)map.Map(c.SmoothBuffer[i], c.DistanceBuffer[i], map is IColorMapHandlesInSet ? it : 600,
                    0f, 0f, c.FinalZrBuffer[i], c.FinalZiBuffer[i], c.FinalDrBuffer[i], c.FinalDiBuffer[i]);
                if (ColourDiff([cpu], [c.ColorBuffer[i]]).Max > GpuDeepShade.ColourTolerance) far++;
            }
            _out.WriteLine($"{p.PaletteId}: {(double)far / escaped:P2} of {escaped} escaped pixels differ");
            Assert.True(p.MatchesCpuMap == (far <= escaped * 0.005), $"{p.PaletteId}: {far} of {escaped} differ, MatchesCpuMap {p.MatchesCpuMap}");
        }
    }

    // One term per input of the HLSL palette signature.
    private const string AllInputs =
        "let a = fract(smooth * 0.031 + arg * 0.159); let b = 0.5 + 0.5 * (nx * 0.6 + ny * 0.8); " +
        "let c = clamp(dist / pxScale * 0.2, 0.0, 1.0); return rgb(a, b * (0.5 + 0.5 * c), fract(log(mag) * 0.5 + t));";

    [Theory]
    [InlineData(1e15)]
    [InlineData(1e30)]
    [InlineData(1e47)]
    public void A_ColorGen_Theme_Gets_Every_Input(double zoom)
    {
        using var k = Device();
        var map = Theme(AllInputs);
        var u = Assert.IsAssignableFrom<IColorMapDistanceUnit>(map);
        Assert.True(u.TakesDistanceUnit);   // dist only as dist / pxScale: exact at any depth
        AssertFrame(Frame(zoom, map, k, true), Frame(zoom, map, k, false), $"all inputs at {zoom:0e0}");
    }

    // The raw distance (complex-plane units) is a float the GPU holds to ~1e32, then not.
    [Theory]
    [InlineData(1e15, true)]
    [InlineData(1e30, true)]
    [InlineData(1e36, false)]
    [InlineData(1e47, false)]
    public void A_Theme_Reading_The_Raw_Distance_Leaves_The_Gpu_Where_A_Float_Ends(double zoom, bool onGpu)
    {
        using var k = Device();
        // log(dist) is where a flushed-to-zero distance would show.
        var map = Theme("return hsv(fract(log(dist + 0.0) * 0.21), 0.8, 1.0);");
        Assert.False(((IColorMapDistanceUnit)map).TakesDistanceUnit);
        var gpu = Frame(zoom, map, k, true);
        Assert.Equal(onGpu, gpu.LastFrameUsedGpuDeepShade);
        if (onGpu) AssertFrame(gpu, Frame(zoom, map, k, false), $"raw distance at {zoom:0e0}");
    }

    [Theory]
    [InlineData(Route.Double, 1e20)]
    [InlineData(Route.Sa, 1e20)]
    [InlineData(Route.Bla, 1e20)]
    [InlineData(Route.La, Mini)]
    [InlineData(Route.FloatExp, 1e15)]
    [InlineData(Route.FloatExp, 1e47)]
    [InlineData(Route.Float2, 1e47)]
    [InlineData(Route.LaFloatExp, 1e80)]
    public void Every_Deep_Kernel_Hands_Its_Frame_Over(Route route, double zoom)
    {
        if (MandelbrotCalculator.LaModeOverride != null) Assert.Skip("FF_LA set");
        using var k = Device();
        Select(route);
        var map = Theme(AllInputs);
        foreach (int wave in new[] { GpuWavefront.Off, GpuWavefront.On })
        {
            GpuWavefront.PerturbMode = wave;
            var gpu = Frame(zoom, map, k, true);
            bool ran = route switch
            {
                Route.Sa => gpu.LastFrameUsedGpuSeriesApproximation,
                Route.Bla => gpu.LastFrameUsedGpuBla,
                Route.La => gpu.LastFrameUsedGpuLa && !gpu.LastFrameUsedGpuLaFloatExp,
                Route.FloatExp => gpu.LastFrameUsedGpuFloatExp && !gpu.LastFrameUsedGpuFloat2,
                Route.Float2 => gpu.LastFrameUsedGpuFloat2 && !gpu.LastFrameUsedGpuLa,
                Route.LaFloatExp => gpu.LastFrameUsedGpuLaFloatExp,
                _ => !gpu.LastFrameUsedGpuFloatExp && !gpu.LastFrameUsedGpuLa,
            };
            Assert.True(ran, $"{route}: another kernel ran ({gpu.LastGpuRoute.Mode})");
            AssertFrame(gpu, Frame(zoom, map, k, false), $"{route} at {zoom:0e0}, wavefront {wave}");
        }
    }

    // #1882 — past 1e290, where the pixel scale isn't a double.
    [Fact]
    public void Float_Exp_Pixels_Too()
    {
        using var k = Device();
        Select(Route.LaFloatExp);
        MandelbrotCalculator One(bool shade)
        {
            const int zl = 400;
            int prec = BigFloat.PrecisionForZoom(zl);
            var centre = new ExactCentre(BigFloat.Zero(prec), BigFloat.FromDouble(1, prec));
            var c = new MandelbrotCalculator(W, H)
            {
                Quality = QualityPreset.Extreme, MaxIterations = 600 + 4 * zl, ColorMap = Theme(AllInputs), GpuKernel = k,
                CenterX = 0, CenterY = 1, UseGpuDeepShade = shade,
            };
            c.SetZoomLog10(zl);
            c.SetDepth(centre);
            c.Calculate(CancellationToken.None);
            Assert.True(c.LastFrameUsedGpuFloatExpPixels, c.LastGpuRoute.Detail);
            return c;
        }
        AssertFrame(One(true), One(false), "1e400");
    }

    // ── on demand ─────────────────────────────────────────────────────────

    // Whichever buffer is asked for first, everything it needs lands, once and right.
    [Theory]
    [InlineData(0, Pending & ~(int)GpuAuxOutputs.Iterations)]   // the iterations alone
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 0)]
    [InlineData(4, 0)]
    [InlineData(5, 0)]
    public void Any_Buffer_Can_Be_First(int first, int stillPending)
    {
        using var k = Device();
        var gpu = Frame(1e30, new HsvPalette(), k, true);
        var cpu = Frame(1e30, new HsvPalette(), k, false);
        Func<MandelbrotCalculator, Array> read = first switch
        {
            0 => c => c.IterationBuffer, 1 => c => c.SmoothBuffer, 2 => c => c.DistanceBuffer,
            3 => c => c.NormalYBuffer, 4 => c => c.FinalZrBuffer, _ => c => c.FinalDiBuffer,
        };
        Assert.Equal(read(cpu).Cast<object>(), read(gpu).Cast<object>());
        Assert.Equal(stillPending, gpu.GpuAuxPending);
        Assert.Equal("", AuxDiff(gpu, cpu));
    }

    // Readers on several threads at once: each waits for the one fill.
    [Fact]
    public void Concurrent_Readers_Get_One_Fill()
    {
        using var k = Device();
        var cpu = Frame(1e15, new HsvPalette(), k, false);
        for (int round = 0; round < 6; round++)
        {
            var gpu = Frame(1e15, new HsvPalette(), k, true);
            Func<bool>[] reads =
            [
                () => Same(gpu.FinalDrBuffer, cpu.FinalDrBuffer), () => Same(gpu.SmoothBuffer, cpu.SmoothBuffer),
                () => Same(gpu.NormalXBuffer, cpu.NormalXBuffer), () => Same(gpu.IterationBuffer, cpu.IterationBuffer),
                () => Same(gpu.DistanceBuffer, cpu.DistanceBuffer), () => Same(gpu.FinalZrBuffer, cpu.FinalZrBuffer),
            ];
            using var go = new ManualResetEventSlim();
            var ok = new bool[reads.Length];
            var threads = reads.Select((r, i) => new Thread(() => { go.Wait(); ok[i] = r(); })).ToArray();
            foreach (var t in threads) t.Start();
            go.Set();
            foreach (var t in threads) Assert.True(t.Join(TimeSpan.FromSeconds(60)), "a reader hangs");
            Assert.All(ok, Assert.True);
        }
    }

    [Fact]
    public void An_Equalisation_Of_A_Pending_Frame_Is_The_Eager_Ones()
    {
        using var k = Device();
        var gpu = Frame(1e15, new HsvPalette(), k, true);
        var cpu = Frame(1e15, new HsvPalette(), k, false);
        var before = (uint[])cpu.ColorBuffer.Clone();
        foreach (var c in new[] { gpu, cpu })
        {
            Assert.True(c.BuildHistogramCdf(out var cdf, out int bins, out int src));
            c.ApplyHistogramEqualizationWithCdf(cdf!, bins, src, 1.0);
        }
        Assert.False(Same(before, cpu.ColorBuffer));
        Assert.True(Same(gpu.ColorBuffer, cpu.ColorBuffer));   // from the same buffers: exactly
    }

    // ── lifetime ──────────────────────────────────────────────────────────

    [Fact]
    public void Another_Frame_On_The_Kernel_Lands_A_Pending_One()
    {
        using var k = Device();
        var first = Frame(1e15, new HsvPalette(), k, true);
        var reference = Frame(1e15, new HsvPalette(), k, false);   // the kernel's buffers now hold another frame ...
        var deeper = Frame(1e30, new HsvPalette(), k, true);       // ... and another one again
        Assert.Equal(Pending, first.GpuAuxPending);                // its own arrays have the raw values
        Assert.Equal("", AuxDiff(first, reference));
        Assert.Equal("", AuxDiff(deeper, Frame(1e30, new HsvPalette(), k, false)));
    }

    [Fact]
    public void The_Next_Frame_Drops_It_And_A_Cpu_Frame_Keeps_Its_Values()
    {
        using var k = Device();
        var c = Frame(1e15, new HsvPalette(), k, true);
        (c.Zoom, c.MaxIterations) = (1e30, 3000);
        c.Calculate(CancellationToken.None);                       // GPU again
        Assert.True(c.LastFrameUsedGpuDeepShade);
        Assert.Equal("", AuxDiff(c, Frame(1e30, new HsvPalette(), k, false, 3000)));

        c.Calculate(CancellationToken.None);                       // pending again, then a CPU frame
        Assert.Equal(Pending, c.GpuAuxPending);
        MandelbrotCalculator.UseGpuPerturbation = false;
        (c.Zoom, c.MaxIterations) = (1e15, 1500);
        c.Calculate(CancellationToken.None);
        Assert.False(c.LastFrameUsedGpuPerturbation || c.LastFrameUsedGpuDeepShade);
        Assert.Equal(0, c.GpuAuxPending);
        var cpu = Make(1e15, new HsvPalette(), null, true, 1500);
        cpu.Calculate(CancellationToken.None);
        Assert.True(Same(c.ColorBuffer, cpu.ColorBuffer));
        MandelbrotCalculator.UseGpuPerturbation = true;
        _ = Frame(1e30, new HsvPalette(), k, true);                // the kernel holds nothing of c's any more
        Assert.Equal("", AuxDiff(c, cpu));
    }

    // A shallow CPU frame after a pending deep one: its writers go through the getters.
    [Fact]
    public void A_Shallow_Cpu_Frame_After_It_Keeps_Its_Values()
    {
        using var k = Device();
        var c = Frame(1e15, new HsvPalette(), k, true);
        Assert.Equal(Pending, c.GpuAuxPending);
        var cpu = Make(300, new HsvPalette(), null, true, 600);
        foreach (var x in new[] { c, cpu })
        {
            (x.CenterX, x.CenterY, x.Zoom, x.MaxIterations) = (-0.7453, 0.1127, 300, 600);
            x.Calculate(CancellationToken.None);
        }
        Assert.Equal("", AuxDiff(c, cpu));
        Assert.True(Same(c.ColorBuffer, cpu.ColorBuffer));
    }

    // The wavefront seed (#1386) dispatches a quarter-size frame first, into its own arrays.
    [Fact]
    public void The_Wavefront_Seed_Is_Not_Coloured()
    {
        using var k = Device();
        GpuWavefront.Seed = true;
        var gpu = Make(1e15, new HsvPalette(), k, true, 0, 256, 192);
        gpu.Calculate(CancellationToken.None);
        Assert.True(gpu.LastFrameUsedGpuDeepShade);
        Assert.Null(k.DeepShade);   // the request went with the frame
        var cpu = Frame(1e15, new HsvPalette(), k, false, 0, 256, 192);
        Assert.True(ColourDiff(gpu.ColorBuffer, cpu.ColorBuffer).Share <= GpuDeepShade.MaxFarShare);
        Assert.Equal("", AuxDiff(gpu, cpu));
    }

    // ── who keeps the CPU pass ────────────────────────────────────────────

    [Fact]
    public void The_Cpu_Colours_Where_The_Gpu_Can_Not()
    {
        using var k = Device();
        Assert.False(Frame(1e15, new HsvPalette(), k, false).LastFrameUsedGpuDeepShade);

        GpuDeferredReadback.Enabled = false;   // what --batch sets
        var eager = Frame(1e15, new HsvPalette(), k, true);
        Assert.False(eager.LastFrameUsedGpuDeepShade);
        Assert.Equal(0, eager.GpuAuxPending);
        GpuDeferredReadback.Enabled = true;

        var gradient = ColorPalette.BuiltIns.First(m => m is not IGpuHlslPalette and not IOrbitAwareColorMap and not IInteriorAwareColorMap);
        Assert.False(Frame(1e15, gradient, k, true).LastFrameUsedGpuDeepShade);

        // A palette whose HLSL doesn't compile: refused once, coloured on the CPU.
        var broken = new BrokenPalette();
        Assert.False(k.PrepareDeepShade(broken));
        Assert.False(Frame(1e15, broken, k, true).LastFrameUsedGpuDeepShade);
    }

    private sealed class BrokenPalette : IColorMap, IGpuHlslPalette
    {
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; }
        public int Map(float smooth, float distance, int iterations) => unchecked((int)0xFF204060);
        public string HlslPrelude => "";
        public string HlslPaletteBody => "return no_such_function(in_smooth);";
        public string PaletteId => "S2028.Broken";
    }

    // ── the request ───────────────────────────────────────────────────────

    [Fact]
    public void Its_Constants_Hold_At_The_Ends_Of_The_Range()
    {
        GpuDeepShade.Constants C(int dzExp2, int maxIter = 1000, double dzMin = 0) => new GpuDeepShade
        {
            Width = 8, Height = 8, MaxIter = maxIter, Palette = new HsvPalette(), ColorDst = new uint[64], InSetColor = 0xFF000000,
            DzExp2 = dzExp2, DzMin = dzMin,
        }.ToConstants();
        Assert.Equal(GpuDeepShade.ConstantBytes, Marshal.SizeOf<GpuDeepShade.Constants>());
        foreach (int e in new[] { 0, 1, -1, 49, 101, 252, -252 })
        {
            var c = C(e);
            Assert.Equal(Math.ScaleB(1.0, e), (double)c.DzMul0 * c.DzMul1);
            Assert.Equal(Math.ScaleB(1.0, -e), (double)c.DistMul0 * c.DistMul1);
        }
        foreach (int e in new[] { 253, 1000, 5000, -253, -5000 })   // saturates, never 0 · ∞
        {
            var c = C(e);
            Assert.All(new[] { c.DzMul0, c.DzMul1, c.DistMul0, c.DistMul1 }, f => Assert.True(float.IsNormal(f)));
        }
        // A tile's 64 iteration counts are summed in 32 bits.
        foreach (int cap in new[] { 1, 1000, 1 << 25, 1 << 26, 100_000_000, int.MaxValue })
        {
            var c = C(0, cap);
            Assert.True((ulong)(c.MaxIter >> (int)c.IterShift) * 64 <= uint.MaxValue);
            Assert.True(c.IterShift == 0 || (ulong)(c.MaxIter >> (int)c.IterShift - 1) * 64 > uint.MaxValue);
            Assert.Equal((uint)IterationRescue.LateFrom(cap), c.Late);
        }
    }

    [Fact]
    public void Its_Counters_Carry_Past_32_Bits()
    {
        var s = new GpuDeepShade { Width = 100, Height = 100, MaxIter = 1000, Palette = new HsvPalette(), ColorDst = [], InSetColor = 0, DzExp2 = 0 };
        s.Complete([5, 3, 7, 2, 10000, 0]);
        Assert.Equal((5 + 3 * 4294967296.0) / (7 + 2 * 4294967296.0), s.WarpWaste);
        Assert.False(s.AnyEscaped);
        Assert.True(s.Done);
        s.Complete([0, 0, 0, 0, 9999, 1]);
        Assert.Equal(1.0, s.WarpWaste);   // an all-zero frame, as GpuWavefront.WarpWaste
        Assert.True(s.AnyEscaped);
        Assert.Equal((9999, 1), s.Counts);
    }

    // Tiles at the right and bottom edge are partial: the shader's sums must weigh them so.
    [Theory]
    [InlineData(64, 48)]
    [InlineData(61, 43)]
    [InlineData(9, 7)]
    [InlineData(3, 2)]
    public void The_Warp_Waste_Is_The_Cpus_At_Any_Size(int w, int h)
    {
        using var k = Device();
        var c = Frame(Mini, new HsvPalette(), k, true, 0, w, h);
        Assert.True(c.LastFrameUsedGpuDeepShade);
        double onGpu = c.LastGpuWarpWaste;
        Assert.Equal(GpuWavefront.WarpWaste(c.IterationBuffer, w, h), onGpu);
        Assert.Equal((c.IterationBuffer.Count(i => i >= c.MaxIterations), c.IterationBuffer.Count(i => i < c.MaxIterations && i >= c.MaxIterations / 2)), c.GpuFrameCounts);
    }

    // ── live host ─────────────────────────────────────────────────────────

    [Fact]
    public void The_Live_Host_Reads_Nothing_Back_For_A_Plain_Deep_Frame()
    {
        using var k = Device();
        var state = new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = 0, CenterY = 1, Zoom = 1e15 };
        using var host = new FractalRenderHost(new NullRenderer(), state, 96, 64, new HsvPalette());
        host.GpuKernelFactory = (_, _) => k;
        host.UseGpuCompute = true;
        using var done = new ManualResetEventSlim();
        host.FrameCompleted += (_, _) => done.Set();
        host.Trigger(progressive: false);
        Assert.True(done.Wait(TimeSpan.FromSeconds(60)), "no frame completed");
        var calc = host.Mandelbrot;
        Assert.True(calc.LastFrameUsedGpuDeepShade, calc.LastGpuRoute.Detail);
        Assert.Equal(Pending, calc.GpuAuxPending);
    }

    private sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }
}
