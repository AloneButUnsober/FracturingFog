// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Rendering.D3D/UserSystemVolumeKernelSource.cs (#2253, Physics DSL P8 follow-up — epic #2159)
//
// HLSL twin of the User System Volume's CPU fate raymarch (Engine/Scattering/UserSystemFateVolume
// .Pixel), term for term in float: the Cosmic Web volume kernel's camera, slab test, fixed world
// steps and front-to-back emission-absorption compositing (CosmicWebVolumeKernelSource, #2024; the
// model of Drebin, Carpenter & Hanrahan 1988), with the fate volume's changes: trilinear samples
// clamped at the box faces (not periodic), colour interpolated premultiplied by coverage, and
// gradient shading by the smoothed coverage with a light at the eye (Levoy 1988). One dependency-free
// source, two compilers: FXC (cs_5_0, D3D11, UserSystemVolumeD3D11Kernel) and DXC (cs_6_0 -> SPIR-V,
// Vulkan, UserSystemVolumeVulkanKernel; this file is linked into Rendering.Vulkan). Differences from
// the CPU come only from the GPU's exp / sqrt / rcp and fused multiply-adds, a few units in the last
// place, which can move a colour by a unit or the depth by a step (bounded by the parity test and
// --usvolprobe).
//
// Bands (TDR safety): each dispatch runs the threads [BandStart, BandEnd). A thread group is a tile of 64
// consecutive pixels, and tile t of the dispatch order is tile (t * TileStride) mod Tiles of the frame,
// TileStride a prime that does not divide Tiles (a bijection): every band is then spread over the whole
// frame, so its cost per pixel is the frame's average and the host's steering toward ~100 ms per band
// holds. Row-ordered bands let cheap sky rows grow the band before it met the volume (the GT 710 run of
// --usvolprobe showed one band per frame).
//
// Buffers: b0 = integers (+ the band [BandStart, BandEnd) of this dispatch, in threads), t0 = float
// parameters (CosmicWebVolumeParams.PackFloats, the Cosmic Web layout), t1 = the cells (G^3 uint:
// 0 empty, else 0x01RRGGBB), t2 = the smoothed coverage (G^3 float), u0 = colour (0xAARRGGBB),
// u1 = depth (float bits; +inf = a miss). Cell index (k G + j) G + i, x fastest.

using System;

namespace FracturingFog.Rendering;

public static class UserSystemVolumeKernelSource
{
    public const string Entry = "UsVolume";
    public const int GroupSize = 64;
    /// <summary>The largest band one dispatch may march (65,535 groups, as the Cosmic Web kernel, #2045).</summary>
    public const int MaxBandPixels = 65535 * GroupSize;
    /// <summary>The shading's ambient share, as UserSystemFateVolume.Ambient (a test keeps them equal).</summary>
    public const float Ambient = 0.3f;

    /// <summary>Tiles (thread groups of <see cref="GroupSize"/> consecutive pixels) of a frame.</summary>
    public static int Tiles(int pixels) => (pixels + GroupSize - 1) / GroupSize;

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

    /// <summary>The pixel thread <paramref name="t"/> of the dispatch order marches (the shader's mapping; -1 = none).</summary>
    public static long PixelOf(long t, int pixels, uint stride)
    {
        long tiles = Tiles(pixels);
        long tile = t / GroupSize, lane = t % GroupSize;
        long idx = tile * stride % tiles * GroupSize + lane;
        return idx < pixels ? idx : -1;
    }

    /// <summary>The next band, in threads (a whole number of tiles): the band just run (<paramref name="ran"/>
    /// threads in <paramref name="ms"/>) scaled toward <paramref name="targetMs"/>, at most 4x up or down. Scaling
    /// the band that ran, not the nominal size, keeps a short last band of a frame from inflating the next.</summary>
    public static int NextBand(int ran, double ms, double targetMs)
    {
        double scale = ms > 0.01 ? Math.Clamp(targetMs / ms, 0.25, 4.0) : 4.0;
        long next = (long)(ran * scale) / GroupSize * GroupSize;
        return (int)Math.Clamp(next, 4 * GroupSize, MaxBandPixels);
    }

    public const string Source = """
cbuffer UsInts : register(b0)
{
    uint Width; uint Height; uint Grid; uint Steps;
    uint Background; uint BandStart; uint BandEnd; uint TileStride;
};

StructuredBuffer<float> P : register(t0);
StructuredBuffer<uint> Cell : register(t1);
StructuredBuffer<float> Smooth : register(t2);
RWStructuredBuffer<uint> Colour : register(u0);
RWStructuredBuffer<uint> Depth : register(u1);

// The eight cells around p and the weights: trilinear between cell centres, clamped at the faces
// (UserSystemFateVolume.Sample).
void Locate(float3 p, out uint i[8], out float3 f)
{
    float g = (float)Grid;
    float gm = (float)(Grid - 1);
    float3 u = clamp((p + 0.5f) * g - 0.5f, 0.0f, gm);
    uint x0 = min((uint)u.x, Grid - 1), y0 = min((uint)u.y, Grid - 1), z0 = min((uint)u.z, Grid - 1);
    f = u - float3((float)x0, (float)y0, (float)z0);
    uint x1 = min(x0 + 1, Grid - 1), y1 = min(y0 + 1, Grid - 1), z1 = min(z0 + 1, Grid - 1);
    i[0] = (z0 * Grid + y0) * Grid + x0; i[1] = (z0 * Grid + y0) * Grid + x1;
    i[2] = (z0 * Grid + y1) * Grid + x0; i[3] = (z0 * Grid + y1) * Grid + x1;
    i[4] = (z1 * Grid + y0) * Grid + x0; i[5] = (z1 * Grid + y0) * Grid + x1;
    i[6] = (z1 * Grid + y1) * Grid + x0; i[7] = (z1 * Grid + y1) * Grid + x1;
}

// The CPU's interpolation order: x, then y, then z.
float Tri(float c000, float c100, float c010, float c110, float c001, float c101, float c011, float c111, float3 f)
{
    float c00 = c000 + (c100 - c000) * f.x, c10 = c010 + (c110 - c010) * f.x;
    float c01 = c001 + (c101 - c001) * f.x, c11 = c011 + (c111 - c011) * f.x;
    float c0 = c00 + (c10 - c00) * f.y, c1 = c01 + (c11 - c01) * f.y;
    return c0 + (c1 - c0) * f.z;
}

float SampleSmooth(float3 p)
{
    uint i[8]; float3 f;
    Locate(p, i, f);
    return Tri(Smooth[i[0]], Smooth[i[1]], Smooth[i[2]], Smooth[i[3]], Smooth[i[4]], Smooth[i[5]], Smooth[i[6]], Smooth[i[7]], f);
}

// Coverage and colour x coverage at p: the CPU's four grids (cover, r, g, b), rebuilt from the cells.
float4 SampleCells(float3 p)
{
    uint i[8]; float3 f;
    Locate(p, i, f);
    float w[8], r[8], gg[8], b[8];
    [unroll] for (int n = 0; n < 8; n++)
    {
        uint c = Cell[i[n]];
        bool on = (c & 0x01000000) != 0;
        w[n] = on ? 1.0f : 0.0f;
        r[n] = on ? (float)((c >> 16) & 0xFF) : 0.0f;
        gg[n] = on ? (float)((c >> 8) & 0xFF) : 0.0f;
        b[n] = on ? (float)(c & 0xFF) : 0.0f;
    }
    return float4(Tri(w[0], w[1], w[2], w[3], w[4], w[5], w[6], w[7], f),
                  Tri(r[0], r[1], r[2], r[3], r[4], r[5], r[6], r[7], f),
                  Tri(gg[0], gg[1], gg[2], gg[3], gg[4], gg[5], gg[6], gg[7], f),
                  Tri(b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7], f));
}

bool Slab(float o, float d, inout float t0, inout float t1)
{
    if (abs(d) < 1e-12f) return o >= -0.5f && o <= 0.5f;
    float a = (-0.5f - o) / d, b = (0.5f - o) / d;
    if (a > b) { float s = a; a = b; b = s; }
    t0 = max(t0, a); t1 = min(t1, b);
    return t1 > t0;
}

[numthreads(64, 1, 1)]
void UsVolume(uint3 dt : SV_DispatchThreadID)
{
    uint th = BandStart + dt.x;
    if (th >= BandEnd) return;
    uint pixels = Width * Height;
    uint tiles = (pixels + 63) / 64;
    uint idx = ((th / 64) * TileStride % tiles) * 64 + (th % 64);
    if (idx >= pixels) return;
    uint px = idx % Width, py = idx / Width;
    float3 eye = float3(P[0], P[1], P[2]);
    float3 right = float3(P[3], P[4], P[5]);
    float3 up = float3(P[6], P[7], P[8]);
    float3 fwd = float3(P[9], P[10], P[11]);
    float focal = P[12], ds = P[13], opacity = P[14], brightness = P[18];
    float vx = ((float)px + 0.5f - (float)Width * 0.5f) / focal;
    float vy = -((float)py + 0.5f - (float)Height * 0.5f) / focal;
    float3 d = right * vx + up * vy + fwd;
    d *= 1.0f / sqrt(dot(d, d));
    float bgR = (float)((Background >> 16) & 0xFF), bgG = (float)((Background >> 8) & 0xFF), bgB = (float)(Background & 0xFF);
    float t0 = 0.0f, t1 = 1e30f;
    if (!Slab(eye.x, d.x, t0, t1) || !Slab(eye.y, d.y, t0, t1) || !Slab(eye.z, d.z, t0, t1))
    {
        Colour[idx] = Background;
        Depth[idx] = 0x7F800000;
        return;
    }
    float h = 1.0f / (float)Grid;
    float cr = 0, cg = 0, cb = 0, T = 1.0f;
    uint depthBits = 0x7F800000;
    bool hasDepth = false;
    for (uint k = 0; k < Steps; k++)
    {
        float t = t0 + ((float)k + 0.5f) * ds;
        if (t >= t1) break;
        float3 s = eye + t * d;
        float4 c = SampleCells(s);
        float v = c.x;
        if (v <= 1e-4f) continue;
        float a = 1.0f - exp(-opacity * v * ds);
        // Gradient shading (Levoy 1988): the smoothed coverage's gradient as the normal, light at the eye.
        float nx = SampleSmooth(float3(s.x + h, s.y, s.z)) - SampleSmooth(float3(s.x - h, s.y, s.z));
        float ny = SampleSmooth(float3(s.x, s.y + h, s.z)) - SampleSmooth(float3(s.x, s.y - h, s.z));
        float nz = SampleSmooth(float3(s.x, s.y, s.z + h)) - SampleSmooth(float3(s.x, s.y, s.z - h));
        float nn = sqrt(nx * nx + ny * ny + nz * nz);
        float shade = nn > 1e-4f ? 0.3f + (1.0f - 0.3f) * abs(nx * d.x + ny * d.y + nz * d.z) / nn : 1.0f;
        float e = T * a * shade * brightness / v;
        cr += e * c.y; cg += e * c.z; cb += e * c.w;
        T *= 1.0f - a;
        if (!hasDepth && T < 0.5f) { depthBits = asuint(t); hasDepth = true; }
        if (T < 1.0f / 512.0f) break;
    }
    cr += T * bgR; cg += T * bgG; cb += T * bgB;
    uint pr = (uint)clamp((int)(cr + 0.5f), 0, 255), pg = (uint)clamp((int)(cg + 0.5f), 0, 255), pb = (uint)clamp((int)(cb + 0.5f), 0, 255);
    Colour[idx] = 0xFF000000 | (pr << 16) | (pg << 8) | pb;
    Depth[idx] = depthBits;
}
""";
}
