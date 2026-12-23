// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Concurrent;
using System.Linq;

using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.Server.Tests;

// #2267 — the live host publishes the legend of the frame it finished while someone listens, and a theme's
// categories take the live parameters' colours.
[Collection(LiveRenderHostCollection.Name)]
public sealed class S2267CategoryLegendLiveTests
{
    private sealed class NullRenderer : FracturingFog.IFractalRenderer
    {
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    [Theory]
    [InlineData(FractalType.Newton, "CategoryColors")]
    [InlineData(FractalType.Mandelbrot, "PrimeBandColors")]
    public void A_Finished_Frame_Publishes_Its_Legend(FractalType type, string key)
    {
        var p = new FractalParameters { CategoryColors = "#102030", CategoryColorsFamily = "roots" };
        var state = new FractalViewState { FractalType = type, FractalParameters = p, CenterX = 0, CenterY = 0, Zoom = 1.0 };
        using var host = new FractalRenderHost(new NullRenderer(), state, 64, 48, new PrimeEscapeGoldCyanMap());
        p.PrimeBandColors = "#102030";   // set after the theme reached the host
        using var frames = new BlockingCollection<CategoryFrame?>();
        void Seen(CategoryFrame? f) => frames.Add(f);
        Assert.False(CategoryFrame.Wanted);
        CategoryFrame.Published += Seen;
        try
        {
            host.Trigger();
            Assert.True(frames.TryTake(out var frame, TimeSpan.FromSeconds(60)), "no legend");
            Assert.Equal((type, key), (frame!.Type, frame.Key));
            Assert.Equal((0xFF102030u, true), (frame.Rows[0].Colour, frame.Rows[0].Custom));
            Assert.Equal(1.0, frame.Rows.Sum(frame.ShareOf), 12);
            Assert.True(frame.Total > 0);
            host.RefreshCategoryLegend();   // a legend that opens later gets the same frame
            Assert.True(frames.TryTake(out var again, TimeSpan.FromSeconds(60)), "no legend on refresh");
            Assert.Equal(frame.Rows, again!.Rows);
        }
        finally { CategoryFrame.Published -= Seen; }
    }
}
