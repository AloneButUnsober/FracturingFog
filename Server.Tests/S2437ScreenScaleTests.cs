// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2437: on a screen not set to 100 % the picture has the window's real pixels, and what is drawn
// over it keeps its size on the screen.

using System;
using Avalonia;
using FracturingFog.Abstractions.Explore;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2437ScreenScaleTests
{
    [Theory]
    [InlineData(1.0)] [InlineData(1.25)] [InlineData(1.5)] [InlineData(1.75)] [InlineData(2.0)] [InlineData(2.25)]
    public void The_Surface_Counts_Screen_Pixels(double scale)
    {
        for (int px = 640; px <= 3840; px++)   // the layout gives whole screen pixels, stored as units
            Assert.Equal((px, px - 100), GpuSurfaceControl.ScreenPixels(new Size(px / scale, (px - 100) / scale), scale, macOS: false));
    }

    [Fact]
    public void On_MacOS_And_Without_A_Scale_The_Units_Stay()
    {
        Assert.Equal((800, 600), GpuSurfaceControl.ScreenPixels(new Size(800, 600), 2.0, macOS: true));
        Assert.Equal((800, 600), GpuSurfaceControl.ScreenPixels(new Size(800, 600), 0, macOS: false));
        Assert.Equal(1.0, GpuSurfaceControl.PixelsPerUnit(2.0, macOS: true));
    }

    /// <summary>Right and lower edge of a heat map's label, drawn on black with an empty cell.</summary>
    private static (int Right, int Bottom) LabelEdge(int w, int h, double scale)
    {
        var px = new uint[w * h]; Array.Fill(px, 0xFF000000u);
        var type = typeof(MathOverlayRenderer).Assembly.GetType("FracturingFog.Rendering.FractalOverlayCompositor", throwOnError: true)!;
        object c = Activator.CreateInstance(type)!;
        type.GetProperty("DisplayScale")!.SetValue(c, scale);
        type.GetMethod("CompositeHeatmap")!.Invoke(c, [px, w, h, new ExploreHeatmap(1, 1, [float.NaN], 0, 0, 1, "A label of some length")]);
        int r = 0, b = 0;
        for (int i = 0; i < px.Length; i++) if ((px[i] & 0xFFFFFF) != 0) { r = Math.Max(r, i % w); b = Math.Max(b, i / w); }
        return (r, b);
    }

    [Theory]
    [InlineData(1.5)] [InlineData(2.0)]
    public void Text_Over_The_Picture_Keeps_Its_Size_On_The_Screen(double scale)
    {
        var one = LabelEdge(400, 300, 1);
        var big = LabelEdge((int)(400 * scale), (int)(300 * scale), scale);
        Assert.True(one.Right > 60 && one.Bottom > 8);
        Assert.InRange(big.Right / (one.Right * scale), 0.95, 1.05);
        Assert.InRange(big.Bottom - one.Bottom * scale, -3.0, 3.0);
    }

    [Theory]
    [InlineData(1280, 720, 1.0, 1.0)]
    [InlineData(1920, 1080, 1.0, 1.5)]
    [InlineData(1920, 1080, 1.5, 1.5)]
    [InlineData(1200, 900, 1.5, 1.5)]
    [InlineData(1200, 900, 1.0, 1.25)]
    public void Overlay_Text_Is_Never_Smaller_Than_The_Screen_Scale(int w, int h, double scale, double expected)
        => Assert.Equal(expected, MathOverlayRenderer.UiScale(w, h, scale), 3);
}
