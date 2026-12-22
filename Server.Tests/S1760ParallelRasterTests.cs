// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1760 (S4) — the Math Plane 3D raster passes run in row bands in parallel. Each band scans every
// triangle in list order and writes only its rows, so the image must be byte-identical to the
// serial reference: the single-triangle passes (Rasterize / RasterizeBlend / RasterizeNearest)
// applied to each triangle in turn. Checked at 1920x1080 and at heights that do not split evenly,
// with overlapping triangles, equal depths (order decides), shared edges (top-left rule),
// gradients, off-screen and straddling triangles. Measured (Release, steady state after JIT
// warm-up, 16 threads), whole frame before -> after: 1080p torus 13.6 -> 8.3 ms, Mandelbulb mesh
// 54.2 -> 20.8, saddle 11.7 -> 7.5, Mandelbox 16.5 -> 11.9; 4K torus 46.9 -> 21.4, Mandelbulb
// 181 -> 54, Mandelbox 47.8 -> 29.3. Lists under 128 triangles stay serial (the hand-off costs
// more: default scene 3.4 ms either way).
// Mutations checked: a band that clips one row short, the blend pass scanning the list in reverse,
// the last band ending a row early: all fail.

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1760ParallelRasterTests
{
    private static List<ScreenTriangle> Triangles(int w, int h, int n, int seed, bool translucent)
    {
        var rng = new Random(seed);
        var list = new List<ScreenTriangle>(n);
        Projected3D P(double x, double y, double z) => new(x, y, 1 / z);
        uint Col() => (translucent ? (uint)rng.Next(40, 220) << 24 : 0xFF000000u) | (uint)rng.Next(0, 0xFFFFFF);
        for (int i = 0; i < n; i++)
        {
            double cx = rng.NextDouble() * w * 1.2 - w * 0.1, cy = rng.NextDouble() * h * 1.2 - h * 0.1;
            double s = i % 50 == 0 ? Math.Max(w, h) : rng.NextDouble() * 120 + 2;   // a few huge, many small
            // Quantised depths, so many fragments tie and the triangle order decides.
            double z = 2 + rng.Next(0, 6);
            var a = P(cx, cy, z);
            var b = P(cx + s, cy + rng.NextDouble() * s, z + rng.Next(0, 2));
            var c = P(cx + rng.NextDouble() * s, cy + s, z);
            list.Add(i % 3 == 0 ? new ScreenTriangle(a, b, c, Col(), Col(), Col()) : new ScreenTriangle(a, b, c, Col()));
            // A neighbour sharing edge b-c (the top-left rule must give each pixel to one of them).
            if (i % 4 == 0) list.Add(new ScreenTriangle(b, P(cx + s * 1.3, cy + s * 1.1, z), c, Col()));
        }
        return list;
    }

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1280, 719)]
    [InlineData(333, 97)]
    [InlineData(64, 20)]   // too few rows to band: the serial path
    public void The_banded_passes_match_the_serial_reference(int w, int h)
    {
        var opaque = Triangles(w, h, 3000, w ^ h, translucent: false);
        var glass = Triangles(w, h, 1500, (w ^ h) + 1, translucent: true);

        uint[] colA = Enumerable.Repeat(0xFF102030u, w * h).ToArray(), colB = (uint[])colA.Clone();
        float[] zA = new float[w * h], zB = new float[w * h];
        float[] nA = new float[w * h], nB = new float[w * h];

        foreach (var t in opaque) MathPlane3DCalculator.Rasterize(t, colA, zA, w, h);
        foreach (var t in glass) MathPlane3DCalculator.RasterizeNearest(t, zA, nA, w, h);
        foreach (var t in glass) MathPlane3DCalculator.RasterizeBlend(t, colA, zA, w, h);

        MathPlane3DCalculator.RasterizeAll(opaque, colB, zB, w, h);
        MathPlane3DCalculator.RasterizeNearestAll(glass, zB, nB, w, h);
        MathPlane3DCalculator.RasterizeBlendAll(glass, colB, zB, w, h);

        Assert.True(colA.Distinct().Count() > 100, "precondition: the scene covers the image with many colours");
        Assert.Equal(colA, colB);
        Assert.Equal(zA, zB);
        Assert.Equal(nA, nB);
    }

    [Fact]
    public void A_demo_scene_renders_the_same_every_time()
    {
        // Races between bands would show as frame-to-frame differences.
        var c = new MathPlane3DCalculator(1280, 720);
        var p = new FractalParameters();
        MathPlane3DPresets.Find("Mandelbulb: an escaping orbit")!.Apply(p);
        c.FractalParameters = p;
        c.Calculate();
        var first = (uint[])c.ColorBuffer.Clone();
        for (int i = 0; i < 3; i++)
        {
            c.Calculate();
            Assert.Equal(first, c.ColorBuffer);
        }
    }
}
