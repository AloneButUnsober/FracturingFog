// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Rendering.D3D/VolumeBandOrder.cs (#2276; from #2253)
//
// The band order and steering shared by the volume raymarch kernels (Cosmic Web volume #2024, User
// System Volume #2253; D3D11 and Vulkan; this file is linked into Rendering.Vulkan). A frame is marched
// in bands, one dispatch each, steered toward ~100 ms so that no pass nears the GPU timeout (TDR, 2 s on
// Windows; the #1318 / #1481 / #1972 pattern).
//
//  - Order: a thread group is a tile of GroupSize consecutive pixels, and tile t of the dispatch order is
//    tile (t * TileStride) mod Tiles of the frame, TileStride a prime that does not divide Tiles (a
//    bijection). Every band is then spread over the whole frame, so it costs the frame's average per
//    pixel. Bands that were runs of rows let cheap empty rows grow the band 4x a step before it met the
//    volume: a simulated 4K frame at GT 710 cost put 1.9 s in one band.
//  - Steering: the next band scales the band that ran (NextBand), not a nominal size, so a short last
//    band of a frame does not inflate the next frame's band (the GT 710 run of --usvolprobe showed one
//    band per frame).
// The shaders include Hlsl (BandPixel), so the C# PixelOf and the GPU agree by construction; the tests
// check PixelOf is a bijection and simulate the steering.

using System;

namespace FracturingFog.Rendering;

public static class VolumeBandOrder
{
    public const int GroupSize = 64;
    /// <summary>#2045 — the largest band one dispatch may march: 65,535 groups (D3D11's per-dimension limit and
    /// Vulkan's guaranteed minimum maxComputeWorkGroupCount[0]) of GroupSize threads.</summary>
    public const int MaxBandPixels = 65535 * GroupSize;
    public const double BandTargetMs = 100;

    /// <summary>Tiles (thread groups of <see cref="GroupSize"/> consecutive pixels) of a frame.</summary>
    public static int Tiles(int pixels) => (pixels + GroupSize - 1) / GroupSize;

    /// <summary>Threads a frame dispatches in all (whole tiles).</summary>
    public static int Threads(int pixels) => Tiles(pixels) * GroupSize;

    private static readonly uint[] s_strides = { 1021, 1019, 1013, 1009, 997, 991, 983, 977 };

    /// <summary>The tile stride of a frame: a prime below <paramref name="tiles"/> that does not divide it (so
    /// t -> t * stride mod tiles is a bijection), or 1 (in order) for a tiny frame or one too large for the
    /// shader's 32-bit product (tiles * stride must stay below 2^32).</summary>
    public static uint TileStride(int tiles)
    {
        if (tiles <= 2 || (ulong)tiles * 1021UL >= uint.MaxValue) return 1;
        foreach (uint p in s_strides)
            if (p < tiles && tiles % p != 0) return p;
        return 1;
    }

    /// <summary>The pixel thread <paramref name="t"/> of the dispatch order marches (the shader's BandPixel; -1 = none).</summary>
    public static long PixelOf(long t, int pixels, uint stride)
    {
        long tiles = Tiles(pixels);
        long tile = t / GroupSize, lane = t % GroupSize;
        long idx = tile * stride % tiles * GroupSize + lane;
        return idx < pixels ? idx : -1;
    }

    /// <summary>The next band, in threads (a whole number of tiles): the band just run (<paramref name="ran"/>
    /// threads in <paramref name="ms"/>) scaled toward <paramref name="targetMs"/>, at most 4x up or down.</summary>
    public static int NextBand(int ran, double ms, double targetMs = BandTargetMs)
    {
        double scale = ms > 0.01 ? Math.Clamp(targetMs / ms, 0.25, 4.0) : 4.0;
        long next = (long)(ran * scale) / GroupSize * GroupSize;
        return (int)Math.Clamp(next, 4 * GroupSize, MaxBandPixels);
    }

    /// <summary>HLSL of <see cref="PixelOf"/>, included by each volume shader: the pixel of dispatch thread
    /// <c>th</c> (0xFFFFFFFF = none). GroupSize is 64 in both.</summary>
    public const string Hlsl = """
uint BandPixel(uint th, uint width, uint height, uint tileStride)
{
    uint pixels = width * height;
    uint tiles = (pixels + 63) / 64;
    uint idx = ((th / 64) * tileStride % tiles) * 64 + (th % 64);
    return idx < pixels ? idx : 0xFFFFFFFF;
}

""";
}
