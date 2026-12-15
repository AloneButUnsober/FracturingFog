// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2276 — the Cosmic Web volume raymarch takes the band order and steering of the User System Volume
// (#2253), now shared as VolumeBandOrder.
//
// Independent checks:
//  - both volume shaders include the shared mapping (BandPixel) and neither keeps the row order;
//  - the Cosmic Web Vulkan kernel, over a frame of many bands, writes every pixel as the CPU reference does
//    (a wrong mapping leaves pixels unwritten or writes one twice) and reports its longest pass;
//  - a simulated 4K Cosmic Web frame at GT 710 cost (thin dense filaments in cheap voids) keeps every band
//    near the 100 ms target.
// The mapping's bijection and the row-order hazard are S2253's tests (they now call VolumeBandOrder).

using System;
using System.Linq;

using FracturingFog.CosmicWeb;
using FracturingFog.Models;
using FracturingFog.Rendering;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2276VolumeBandOrderTests
{
    private readonly ITestOutputHelper _out;
    public S2276VolumeBandOrderTests(ITestOutputHelper o) => _out = o;

    [Fact]
    public void Both_Volume_Shaders_Use_The_Shared_Band_Order()
    {
        foreach (var (name, src) in new[] { ("Cosmic Web", CosmicWebVolumeKernelSource.Source), ("User System", UserSystemVolumeKernelSource.Source) })
        {
            Assert.StartsWith(VolumeBandOrder.Hlsl, src);
            Assert.Contains("uint idx = BandPixel(th, Width, Height, TileStride);", src);
            Assert.Contains("uint TileStride;", src);
            Assert.DoesNotContain("uint idx = BandStart + dt.x;", src);
            _out.WriteLine($"{name}: shared BandPixel order");
        }
        Assert.Equal(VolumeBandOrder.GroupSize, CosmicWebVolumeKernelSource.GroupSize);
        Assert.Equal(VolumeBandOrder.MaxBandPixels, CosmicWebVolumeKernelSource.MaxBandPixels);
        Assert.Contains("[numthreads(64, 1, 1)]", CosmicWebVolumeKernelSource.Source);
    }

    [Fact]
    public void Cosmic_Web_Vulkan_Marches_Every_Pixel_Over_Many_Bands_When_Present()
    {
        using var k = FracturingFog.Rendering.Vulkan.CosmicWebVolumeVulkanKernel.TryCreateWithOwnContext();
        if (k == null) return;   // no Vulkan device
        var p = new FractalParameters
        {
            CosmicWebGenerator = CosmicWebGenerator.Zeldovich, CosmicWebGrid = 32, CosmicWebGrowth = 1.2, CosmicWebSeed = 5,
            CosmicWebVolumeGrid = 64, CosmicWebVolumeSmoothing = 0.5, CosmicWebVolumeOpacity = 15, CosmicWebVolumeBrightness = 20, CosmicWebGamma = 0.5,
        };
        var ct = TestContext.Current.CancellationToken;
        var pts = CosmicWebCalculator.PointsFor(p, ct);
        var grid = CosmicWebCalculator.VolumeGridFor(pts, p, ct);
        var lut = VolumeRaymarch.BakeLut(new HsvPalette());
        const int w = 640, h = 400;   // 4,000 tiles: the first band (64 tiles) and its growth make several bands
        var cam = CosmicWebCalculator.CameraFor(p, 1.0, w, h);
        var vp = CosmicWebCalculator.VolumeParamsFor(p, cam, grid.Grid, 0xFF000000u);
        var cpu = VolumeRaymarch.Render(vp, grid.Value, lut);
        // Two frames: the second starts from the band size the first left (the steering's carry-over).
        for (int frame = 0; frame < 2; frame++)
        {
            var gpu = k.Render(vp, grid, lut, ct);
            Assert.NotNull(gpu);
            int off = 0, unwritten = 0;
            for (int i = 0; i < cpu.Colour.Length; i++)
            {
                if (gpu!.Colour[i] == 0) unwritten++;   // the kernel always writes an opaque colour
                int d = 0;
                for (int s = 0; s < 24; s += 8) d = Math.Max(d, Math.Abs((int)((cpu.Colour[i] >> s) & 0xFF) - (int)((gpu.Colour[i] >> s) & 0xFF)));
                if (d > 2) off++;
            }
            _out.WriteLine($"frame {frame}: {off} px >2 off, {unwritten} unwritten, longest pass {k.LongestPassMs:0.0} ms");
            Assert.Equal(0, unwritten);
            Assert.True(off <= cpu.Colour.Length / 200, $"{off} pixels more than 2 units off");
            Assert.True(k.LongestPassMs > 0, "the longest pass is reported");
        }
    }

    [Fact]
    public void Steering_Keeps_A_Cosmic_Web_4K_Frame_Near_The_Target_On_A_Slow_Card()
    {
        // Thin dense filaments (0.0008 ms a pixel) crossing cheap voids (0.00001 ms), plus a dense knot: a
        // sparser, more uneven cost than the fate volume's.
        const int w = 3840, h = 2160;
        int pixels = w * h, threads = VolumeBandOrder.Threads(pixels);
        double Rate(long idx)
        {
            long x = idx % w, y = idx / w;
            bool filament = Math.Abs((y - 0.4 * x - 300) % 700) < 25 || Math.Abs((y + 0.7 * x - 2600) % 900) < 18;
            bool knot = (x - 2400) * (x - 2400) + (y - 1300) * (y - 1300) < 300 * 300;
            return filament || knot ? 8e-4 : 1e-5;
        }
        double Longest(uint stride)
        {
            int band = 4096;
            double longest = 0;
            for (int frame = 0; frame < 3; frame++)
                for (int start = 0; start < threads;)
                {
                    int end = Math.Min(threads, start + band);
                    double ms = 0;
                    for (long t = start; t < end; t++)
                    {
                        long idx = VolumeBandOrder.PixelOf(t, pixels, stride);
                        if (idx >= 0) ms += Rate(idx);
                    }
                    longest = Math.Max(longest, ms);
                    band = VolumeBandOrder.NextBand(end - start, ms);
                    start = end;
                }
            return longest;
        }
        double tiles = Longest(VolumeBandOrder.TileStride(VolumeBandOrder.Tiles(pixels)));
        double rows = Longest(1);
        _out.WriteLine($"4K Cosmic Web-like frame, 3 frames: tile order longest band {tiles:0} ms; row order {rows:0} ms");
        Assert.True(tiles <= 150, $"longest band {tiles:0} ms (target 100)");
    }
}
