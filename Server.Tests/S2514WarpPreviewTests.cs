// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2514 — the moving previews. Invariants:
//  - a strip at phase p has the colours the render gives the same samples when Warp stands at p, for every theme;
//  - a preview's phase is seen by its own thread only, and a still swatch does not move with a running Warp;
//  - the small ASCII picture is the live ASCII view's grid, and leaves the state of that view alone.

using System;
using System.Linq;
using System.Threading;
using FracturingFog.Assets;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(LiveRenderHostCollection.Name)]   // the phase is one static
public sealed class S2514WarpPreviewTests : IDisposable
{
    public S2514WarpPreviewTests() => PaletteWarp.Set(0);
    public void Dispose() => PaletteWarp.Set(0);

    private const int Samples = 32, Phases = 8;

    // As the strip samples a theme, but through the live phase and the render's own hue turn.
    private static uint[] Rendered(IColorMap map, double turns)
    {
        int keep = map.MaxIterations;
        PaletteWarp.Set(turns);
        try
        {
            map.MaxIterations = 500;
            var px = new uint[Samples];
            for (int x = 0; x < Samples; x++)
            {
                float smooth = (float)x / (Samples - 1) * 499;
                px[x] = 0xFF000000u | (uint)map.Map(smooth, 0.05f, map is IColorMapHandlesInSet ? (int)smooth : 500, 0.30f, 0.20f) & 0xFFFFFFu;
            }
            PaletteWarp.Turn(px, Samples, map, FractalType.Mandelbrot, null);
            return px;
        }
        finally { map.MaxIterations = keep; PaletteWarp.Set(0); }
    }

    [Fact]
    public void A_Strip_Moves_As_The_Render_Moves_For_Every_Theme()
    {
        int moved = 0, looked = 0;
        foreach (var map in ColorPalette.BuiltIns)
        {
            if (PaletteWarp.Strips(map, Samples, Phases) is not { } all) continue;
            looked++;
            Assert.Equal(Samples * Phases, all.Length);
            for (int k = 0; k < Phases; k++)
                Assert.Equal(Rendered(map, k / (double)Phases), all[(k * Samples)..((k + 1) * Samples)]);
            if (!all[..Samples].SequenceEqual(all[(3 * Samples)..(4 * Samples)])) moved++;
        }
        Assert.True(looked > 100 && moved > looked / 2, $"{moved} of {looked} themes move");
    }

    [Fact]
    public void A_Running_Warp_Does_Not_Move_A_Still_Swatch_And_A_Preview_Does_Not_Move_The_Render()
    {
        var map = ColorPalette.BuiltIns.First(m => PaletteWarp.KindOf(m) == PaletteWarpKind.Palette);
        var still = ColorMapStrip.SampleArgb(map, Samples)!;
        Assert.NotEqual(still, ColorMapStrip.SampleArgb(map, Samples, 0.3f));
        PaletteWarp.Set(0.3);
        Assert.Equal(still, ColorMapStrip.SampleArgb(map, Samples));
        using (GradientColorMap.PreviewTurn(0.5f))
        {
            Assert.Equal(0.5f, PaletteWarp.Phase);
            using (GradientColorMap.PreviewTurn(0f)) Assert.Equal(0f, PaletteWarp.Phase);
            Assert.Equal(0.5f, PaletteWarp.Phase);
            float other = -1;
            var t = new Thread(() => other = PaletteWarp.Phase);
            t.Start(); t.Join();
            Assert.Equal(0.3f, other);
        }
        Assert.Equal(0.3f, PaletteWarp.Phase);
    }
}
