// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2199 (U3 of #2195) — cluster tiling for the physics / basin families. The classic planner
// tiles only the 3.5 / max(W, H) / Zoom types; these families map pixels through their own
// axes (ViewCamera.PixelPitch, y up, a camera for the Wada spheres), so they were refused.
// Now their calculators render an exact sub-rectangle of the frame (ISubRectRender) and the
// master plans them with TilePlanner.PlanImageSubRect when the host policy allows it.
//
// Checked through the server engine (HostFractalRenderEngine, what a worker runs), on an
// inline-JSON region of each family at 150 x 100 with 64-px tiles (a 3 x 2 grid with ragged
// right and bottom tiles):
//   - the merged tiles equal the single-server frame, pixel for pixel;
//   - precondition: the policy accepts the request, and a tile rendered without its frame
//     (a plain render of the tile's size) differs from the frame's pixels, so the frame is
//     what makes the tile exact;
//   - High quality (2 x 2 AA) on Henon-Heiles: the AA jitter is the frame's pixel, not the tile's;
//   - refusals: solid blocks (Henon-Heiles), Relief 3D, the section view (black hole ring),
//     GPU render (black hole shadow), adaptive AA; Microlensing (a ray-shooting map) has no
//     sub-rect render; and a worker handed a refused tile throws instead of rendering it.
// Mutants (by hand): the frame not applied in PosterRenderer; the offset dropped in one
// family's PlaneAt; AltJitter on the tile's pixel. Each fails a case below.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Server.Cluster;
using FracturingFog.Server.Protocol;
using FracturingFog.ServerHost;
using SkiaSharp;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2199SubRectTileParityTests
{
    private const int W = 150, H = 100, TilePx = 64;

    private sealed class Log : ISessionLog
    {
        public void Info(string line) { }
        public void Warn(string line) { }
        public void Err(string line) { }
    }

    private static RenderRequestDto Request(FractalType type, Action<FractalParameters>? tweak = null,
        string quality = "Standard", double? zoom = null)
    {
        var p = new FractalParameters();
        tweak?.Invoke(p);
        var region = new FractalRegion
        {
            Name = "S2199 " + type, FractalType = type, CenterX = 0, CenterY = 0,
            Zoom = zoom ?? DefaultZoom(type), Iterations = 256,
            Params = RegionFractalParams.Snapshot(type, p),
        };
        if (tweak != null)
        {
            // Lighting & FX / relief travel on the region's own fields.
            region.LightingOverride = FracturingFog.Models.LightingFxPresetData.FromFx(p.Lighting);
            region.LightingIsAuthoritative = true;
            region.Relief3D = Relief3DSettings.Snapshot(p);
        }
        return new RenderRequestDto
        {
            FractalType = type.ToString(), Width = W, Height = H, SuppressDecorations = true,
            ThemeName = "HSV", QualityName = quality, Mode = "image",
            RegionJson = JsonSerializer.Serialize(region),
        };
    }

    // The family's own default framing, where it has one (the stock centre is 0, 0 for all).
    private static double DefaultZoom(FractalType type) => type switch
    {
        FractalType.HenonHeilesBasins => HenonHeilesCalculator.DefaultZoom,
        FractalType.ThreeBodyBasins => ThreeBodyCalculator.DefaultZoom,
        _ => 1.0,
    };

    private static uint[] Render(RenderRequestDto req, string dir, out int w, out int h)
    {
        string sub = Directory.CreateDirectory(Path.Combine(dir, Guid.NewGuid().ToString("N"))).FullName;
        var art = new HostFractalRenderEngine().RenderAsync(req, sub, new Log(), CancellationToken.None)
            .GetAwaiter().GetResult();
        using var bmp = SKBitmap.Decode(art.FilePath);
        Assert.NotNull(bmp);
        w = bmp.Width; h = bmp.Height;
        return bmp.Pixels.Select(c => (uint)c).ToArray();
    }

    private static string TempRoot() => Directory.CreateTempSubdirectory("ff2199-").FullName;

    private static void AssertTilesEqualFrame(RenderRequestDto req, string label)
    {
        Assert.Null(HostFractalRenderEngine.SubRectRefusal(req));   // precondition: the policy accepts it
        string root = TempRoot();
        try
        {
            var full = Render(req, root, out int fw, out int fh);
            Assert.Equal((W, H), (fw, fh));
            var plan = TilePlanner.PlanImageSubRect(req, TilePx);
            Assert.True(plan.TileCount > 1, "precondition: more than one tile");
            var merged = new uint[W * H];
            bool frameMatters = false;
            foreach (var t in plan.Tiles)
            {
                var tile = Render(t.Render, root, out int tw, out int th);
                Assert.Equal((t.Render.Width, t.Render.Height), (tw, th));
                for (int y = 0; y < th; y++)
                    Array.Copy(tile, y * tw, merged, (t.OffsetY + y) * W + t.OffsetX, tw);
                // A plain render of the tile's size (no frame) is a different picture.
                if (!frameMatters && t.OffsetX > 0)
                {
                    var plainReq = JsonSerializer.Deserialize<RenderRequestDto>(JsonSerializer.Serialize(t.Render))!;
                    plainReq.ImageWidth = plainReq.ImageHeight = plainReq.SubRectOffsetX = plainReq.SubRectOffsetY = 0;
                    var plain = Render(plainReq, root, out _, out _);
                    frameMatters = !plain.SequenceEqual(tile);
                }
            }
            Assert.True(frameMatters, $"{label}: precondition: a tile without its frame renders differently");
            int bad = 0, first = -1;
            for (int i = 0; i < merged.Length; i++)
                if (merged[i] != full[i]) { bad++; if (first < 0) first = i; }
            Assert.True(bad == 0, $"{label}: {bad} merged pixels differ from the frame (first at {first % W}, {first / W})");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Theory]
    [InlineData(FractalType.HenonHeilesBasins)]
    [InlineData(FractalType.ThreeBodyBasins)]
    [InlineData(FractalType.MagnetisedBlackHole)]
    [InlineData(FractalType.SpinningBinaryBasins)]
    [InlineData(FractalType.MixmasterBasins)]
    [InlineData(FractalType.BlackHoleRingOrbits)]
    [InlineData(FractalType.UserPotentialBasins)]
    [InlineData(FractalType.UserHamiltonianBasins)]
    [InlineData(FractalType.UserSystemBasins)]
    [InlineData(FractalType.BlackHoleShadow)]
    [InlineData(FractalType.MirrorSpheres)]
    public void Merged_Sub_Rect_Tiles_Equal_The_Single_Server_Frame(FractalType type)
        => AssertTilesEqualFrame(type == FractalType.BlackHoleRingOrbits
            ? Request(type, p => p.BhRingView = BlackHoleRingView.Fates)   // the section view is refused
            : Request(type), type.ToString());

    [Fact]
    public void Anti_Aliased_Tiles_Jitter_By_The_Frames_Pixel()
        => AssertTilesEqualFrame(Request(FractalType.HenonHeilesBasins, quality: "High"), "Henon-Heiles High");

    [Fact]
    public void Settings_That_Read_Neighbours_Are_Refused()
    {
        Assert.Contains("solid blocks", HostFractalRenderEngine.SubRectRefusal(Request(FractalType.HenonHeilesBasins,
            p => { p.HenonHeilesSolidBlocks = true; p.HenonHeilesChannel = HenonHeilesChannel.Exit; p.HenonHeilesShadeExits = false; })));
        Assert.Contains("Relief", HostFractalRenderEngine.SubRectRefusal(Request(FractalType.ThreeBodyBasins,
            p => p.Relief2DEnabled = true)));
        Assert.Contains("section view", HostFractalRenderEngine.SubRectRefusal(Request(FractalType.BlackHoleRingOrbits,
            p => p.BhRingView = BlackHoleRingView.Section)));
        Assert.Contains("GPU", HostFractalRenderEngine.SubRectRefusal(Request(FractalType.BlackHoleShadow,
            p => { var fx = p.Lighting; fx.UseGpuRender = true; p.Lighting = fx; })));
        Assert.Contains("adaptive anti-aliasing", HostFractalRenderEngine.SubRectRefusal(Request(FractalType.MixmasterBasins,
            p => p.AdaptiveAa = true, quality: "High")));
        Assert.Contains("no sub-rect render", HostFractalRenderEngine.SubRectRefusal(Request(FractalType.MicrolensingMap)));
    }

    [Fact]
    public void A_Worker_Refuses_A_Tile_It_Cannot_Render_Exactly()
    {
        var req = Request(FractalType.ThreeBodyBasins, p => p.Relief2DEnabled = true);
        var tile = TilePlanner.PlanImageSubRect(req, TilePx).Tiles[1].Render;
        string root = TempRoot();
        try
        {
            var ex = Assert.ThrowsAny<Exception>(() => Render(tile, root, out _, out _));
            Assert.Contains("sub-rect tile refused", ex.ToString());
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void The_Sub_Rect_Plan_Keeps_The_Image_Geometry_And_Covers_It_Once()
    {
        var req = Request(FractalType.HenonHeilesBasins);
        req.CenterX = 0.125; req.CenterY = -0.5; req.Zoom = 3.0;
        var plan = TilePlanner.PlanImageSubRect(req, TilePx);
        Assert.Equal((3, 2), (plan.Columns, plan.Rows));
        var cover = new int[W * H];
        foreach (var t in plan.Tiles)
        {
            var r = t.Render;
            Assert.Equal((0.125, -0.5, 3.0), (r.CenterX, r.CenterY, r.Zoom));
            Assert.Equal((W, H, t.OffsetX, t.OffsetY), (r.ImageWidth, r.ImageHeight, r.SubRectOffsetX, r.SubRectOffsetY));
            Assert.True(r.SuppressDecorations);
            Assert.Equal(req.RegionJson, r.RegionJson);
            for (int y = 0; y < r.Height; y++)
                for (int x = 0; x < r.Width; x++) cover[(t.OffsetY + y) * W + t.OffsetX + x]++;
        }
        Assert.All(cover, c => Assert.Equal(1, c));
    }
}
