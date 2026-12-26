// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using FracturingFog.Export;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

// #2390 — the relief mesh is built from the height chosen in Height from. The physical case is held
// against the Hénon-Heiles potential written out here (Hénon & Heiles 1964), not against FF's own field.
[Collection(LiveRenderHostCollection.Name)]   // #2174
public class S2390MeshHeightSourceTests
{
    private const int W = 96, H = 64;

    private sealed class NullRenderer : FracturingFog.IFractalRenderer
    {
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private static FractalParameters Params() => new()
    {
        Relief2DEnabled = true, Relief2DRaymarch = true, Relief2DEdgeFade = 0, Relief2DIsolate = false,
        Relief2DMeshSmoothing = 0, Relief2DMeshGrid = 256, Relief2DMeshMaxMB = 0, Relief2DMeshHeight = 0.5, Relief2DMeshUnderside = 0,
    };

    // The terrain the export would write for this view: top height per grid point, 0 to 1.
    private static double[] Mesh(FractalType type, FractalParameters p, double zoom, out float[] height)
    {
        using var host = new FractalRenderHost(new NullRenderer(), new FractalViewState { FractalType = type, FractalParameters = p }, W, H, ColorPalette.BuiltIns[0]);
        var select = typeof(FractalRenderHost).GetMethod("SelectAltCalculator", BindingFlags.NonPublic | BindingFlags.Instance)!;
        if (select.Invoke(host, new object[] { type }) is IFractalCalculator c)
        {
            c.Resize(W, H);
            c.CenterX = 0; c.CenterY = 0; c.Zoom = zoom; c.MaxIterations = 128;
            c.ColorMap = ColorPalette.BuiltIns[0];
            c.GetType().GetProperty("FractalParameters")!.SetValue(c, p);
            c.Calculate(default);
        }
        else
        {
            var m = host.Mandelbrot;
            m.Resize(W, H);
            m.CenterX = 0; m.CenterY = 0; m.Zoom = zoom; m.MaxIterations = 128;
            m.Calculate(default);
        }
        Assert.True(host.TryGetHeightFieldExport(out var albedo, out height, out int w, out int h));
        Assert.Equal((W, H), (w, h));

        string path = Path.Combine(Path.GetTempPath(), $"ff-2390-{Guid.NewGuid():N}.obj");
        try
        {
            Assert.True(HeightfieldMeshExporter.Export(albedo, height, w, h, p, path) > 0);
            var top = new double[W * H];
            Array.Fill(top, double.NegativeInfinity);
            foreach (var line in File.ReadLines(path))
            {
                if (!line.StartsWith("v ", StringComparison.Ordinal)) continue;
                var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                double X = double.Parse(f[1], CultureInfo.InvariantCulture), Y = double.Parse(f[2], CultureInfo.InvariantCulture), Z = double.Parse(f[3], CultureInfo.InvariantCulture);
                int gx = (int)Math.Round((X / ((double)W / H) + 0.5) * W - 0.5), gy = (int)Math.Round((Z + 0.5) * H - 0.5);
                top[gy * W + gx] = Math.Max(top[gy * W + gx], Y / 0.5);
            }
            Assert.DoesNotContain(double.NegativeInfinity, top);
            return top;
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(HeightCurve2D.Linear, false)]
    [InlineData(HeightCurve2D.Linear, true)]
    [InlineData(HeightCurve2D.Log, false)]
    public void Physical_mesh_is_the_potential(HeightCurve2D curve, bool upsideDown)
    {
        const double max = 0.25;
        var p = Params();
        p.Relief2DHeightSource = ReliefHeightSource.Physical;
        p.Relief2DPhysicalField = PhysicalHeightField.Potential;
        p.Relief2DHeightCurve = curve;
        p.Relief2DPhysicalAutoLimits = false; p.Relief2DPhysicalMin = 0; p.Relief2DPhysicalMax = max;
        p.Relief2DPhysicalInvert = upsideDown;
        var mesh = Mesh(FractalType.HenonHeilesBasins, p, 1.0, out var height);

        var want = new double[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                var (qx, qy) = HenonHeilesCalculator.PlaneAt(x + 0.5, y + 0.5, W, H, 0, 0, 1.0);
                double v = Math.Clamp((qx * qx + qy * qy) / 2 + qx * qx * qy - qy * qy * qy / 3, 0, max) / max;
                want[y * W + x] = upsideDown ? 1 - v : v;
            }
        Assert.True(want.Count(v => v < 0.5) > 200 && want.Count(v => v > 0.9) > 200);   // a bowl with a rim
        if (curve == HeightCurve2D.Linear)
        {
            // The exporter lays everything under 3 % flat, and that is all it may change.
            for (int i = 0; i < want.Length; i++) Assert.True(Math.Abs(mesh[i] - want[i]) <= (want[i] < 0.031 ? 0.031 : 1e-4), $"{i}: {mesh[i]} for {want[i]}");
            return;
        }
        // Log: the curve is in the height already (-1 = ground, -11 = the top). A second one would lift the middle.
        for (int i = 0; i < want.Length; i++)
        {
            double v = (-1 - height[i]) / 10;
            Assert.True(Math.Abs(mesh[i] - v) <= (v < 0.031 ? 0.031 : 1e-4), $"{i}: {mesh[i]} for {v}");
        }
        Assert.Contains(Enumerable.Range(0, want.Length), i => Math.Abs(mesh[i] - want[i]) > 0.02);   // and it is not the linear terrain
    }

    [Fact]
    public void Distance_and_terrace_meshes_differ_from_the_smooth_one()
    {
        var smooth = Mesh(FractalType.Mandelbrot, Params(), 0.6, out _);
        var p = Params();
        p.Relief2DHeightSource = ReliefHeightSource.Distance;
        var distance = Mesh(FractalType.Mandelbrot, p, 0.6, out _);
        // The set is the ground of the smooth mesh and the plateau of the distance one: the grid point at the centre c = 0.
        int centre = H / 2 * W + W / 2;
        Assert.True(smooth[centre] < 0.05, $"{smooth[centre]}");
        Assert.True(distance[centre] > 0.95, $"{distance[centre]}");
        p.Relief2DHeightSource = ReliefHeightSource.PrimeTerrace;
        Assert.True(Mesh(FractalType.Mandelbrot, p, 0.6, out _)[centre] > 0.95);
    }

    [Fact]
    public void The_smooth_source_still_hands_out_the_calculators_own_buffer()
    {
        var p = Params();
        using var host = new FractalRenderHost(new NullRenderer(), new FractalViewState { FractalType = FractalType.Mandelbrot, FractalParameters = p }, W, H, ColorPalette.BuiltIns[0]);
        host.Mandelbrot.Resize(W, H);
        host.Mandelbrot.Calculate(default);
        Assert.True(host.TryGetHeightFieldExport(out _, out var height, out _, out _));
        Assert.Same(host.Mandelbrot.SmoothBuffer, height);
    }
}
