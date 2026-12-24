// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// DeepShadeKernelSource.cs — #2028: the colour pass of a GPU deep frame (GpuDeepShade).
//
// Runs after the last perturbation band, over its iteration and final z / dz buffers.
// Per escaped pixel it computes what the CPU pass (MandelbrotCalculator
// .FillAuxAndColorHPUnit) hands the colour map: the smooth count n + 1 - log2 log2 |z|,
// the exterior distance estimate |z| ln|z| / |dz/dc|, the normal (the direction of
// z · conj(dz/dc)) and the final z and dz, and calls the theme's EvalPalette. In-set
// pixels get the CPU map's one in-set colour. dz/dc arrives scaled by a power of two
// (#1660) and the map may want another unit (#1783), so both go through gDzMul / gDistMul.
//
// An 8x8 group is also one tile of GpuWavefront.WarpWaste: the group counts its largest
// iteration count and their sum in groupshared memory, and the in-set and late pixels,
// and adds them to gStats once.
//
// No dithering (gDitherStrength 0): the CPU pass this replaces doesn't dither these themes.

namespace FracturingFog.Rendering;

public static class DeepShadeKernelSource
{
    public const string EntryPoint = "CSDeepShade";

    // The registers: b0, t0 / t1 in, u0 out; u3 is gColor (MandelbrotKernelSource.ColorPreludeHead).
    private const string Head = @"
cbuffer DeepShadeParams : register(b0)
{
    uint  gWidth;
    uint  gHeight;
    uint  gMaxIter;
    uint  gInSetColor;
    float gDzMul0;           // kernel dz * gDzMul0 * gDzMul1 = the map's dz/dc
    float gDzMul1;
    float gDistMul0;         // the inverse, for the distance
    float gDistMul1;
    float gDzMin;
    float gPxScale;
    float gDitherStrength;
    uint  gIterShift;
    uint  gLate;
    uint  gPad0;
    uint  gPad1;
    uint  gPad2;
}

StructuredBuffer<uint>   gIter    : register(t0);
StructuredBuffer<float4> gFinalZD : register(t1);
RWStructuredBuffer<uint> gStats   : register(u0);   // busy lo / hi, need lo / hi, in-set, late

groupshared uint sMax;
groupshared uint sSum;
groupshared uint sIn;
groupshared uint sLate;

float SafeMag(float x, float y)
{
    float m2 = x * x + y * y;
    if (m2 <= 3.0e38 && m2 >= 1.0e-30) return sqrt(m2);
    float a = max(abs(x), abs(y));
    if (a == 0.0) return 0.0;
    float b = min(abs(x), abs(y)) / a;
    return a * sqrt(1.0 + b * b);
}

void Add64(uint slot, uint v)
{
    uint was;
    InterlockedAdd(gStats[slot], v, was);
    if (was + v < was) InterlockedAdd(gStats[slot + 1], 1u);
}
";

    private const string Entry = @"
[numthreads(8, 8, 1)]
void CSDeepShade(uint3 tid : SV_DispatchThreadID, uint3 gid : SV_GroupID, uint gi : SV_GroupIndex)
{
    if (gi == 0) { sMax = 0; sSum = 0; sIn = 0; sLate = 0; }
    GroupMemoryBarrierWithGroupSync();
    uint x = tid.x, y = tid.y;
    if (x < gWidth && y < gHeight)
    {
        uint idx = y * gWidth + x;
        uint it = gIter[idx];
        uint s = it >> gIterShift;
        InterlockedMax(sMax, s);
        InterlockedAdd(sSum, s);
        if (it >= gMaxIter)
        {
            InterlockedAdd(sIn, 1u);
            gColor[idx] = gInSetColor;
        }
        else
        {
            if (it >= gLate) InterlockedAdd(sLate, 1u);
            float4 zd = gFinalZD[idx];
            float in_mag = SafeMag(zd.x, zd.y);
            float ln_mag = log(in_mag);
            float sm = (float)it + (1.0 - log2(log2(in_mag)));
            float dm = SafeMag(zd.z, zd.w);
            float in_dist = 0.0, nx = 0.0, ny = 0.0;
            if (dm > gDzMin)
            {
                in_dist = in_mag * ln_mag / dm * gDistMul0 * gDistMul1;
                float2 u = zd.xy / in_mag, v = zd.zw / dm;
                nx = u.x * v.x + u.y * v.y;
                ny = u.y * v.x - u.x * v.y;
            }
            float t_iter = gMaxIter > 0 ? sm / (float)gMaxIter : 0.0;
            gColor[idx] = cg_pack_bgra(EvalPalette(
                sm, in_dist, (float)it, (float)gMaxIter,
                t_iter, nx, ny, zd.x, zd.y, zd.z * gDzMul0 * gDzMul1, zd.w * gDzMul0 * gDzMul1,
                atan2(zd.y, zd.x), in_mag, 0.0, gPxScale), x, y);
        }
    }
    GroupMemoryBarrierWithGroupSync();
    if (gi == 0)
    {
        uint w = min(8u, gWidth - gid.x * 8), h = min(8u, gHeight - gid.y * 8);
        Add64(0, sMax * w * h);
        Add64(2, sSum);
        if (sIn != 0) InterlockedAdd(gStats[4], sIn);
        if (sLate != 0) InterlockedAdd(gStats[5], sLate);
    }
}
";

    /// <summary>The shader for a palette (<paramref name="paletteBody"/> and
    /// <paramref name="paletteHelpers"/> as in MandelbrotKernelSource.BuildColor), or null
    /// without a body.</summary>
    public static string? Build(string? paletteHelpers, string? paletteBody)
        => string.IsNullOrWhiteSpace(paletteBody) ? null
            : Head + (string.IsNullOrEmpty(paletteHelpers) ? "" : paletteHelpers + "\n")
              + MandelbrotKernelSource.ColorPreludeHead + paletteBody + "\n" + MandelbrotKernelSource.ColorPreludeTail + "\n" + Entry;
}
