// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Float2KernelSource.cs — #2030 (foundation F-N): two-float ("double-single") arithmetic
// in HLSL, and the deep perturbation kernels on it. Like MandelbrotKernelSource it is
// dependency-free and linked into the Vulkan projects: one source, FXC (cs_5_0) on
// Windows, DXC (-spirv) for Vulkan.
//
// A value is the unevaluated sum h + l of two floats, |l| <= ulp(h)/2: about 48 bits of
// mantissa in float's exponent range, with no fp64. #1331's fp32 kernels carry 24 bits in
// δ and in the reference Z, which is short for a pixel that follows a long orbit near a
// minibrot or down a spiral: up to ~13 % of the pixels there took another iteration count
// than on the CPU (#2017, #2030). Both δ and Z are two-float here.
//
// The arithmetic is from the literature (Docs/Resources-Bibliography.md):
//   • TwoSum: D. E. Knuth, The Art of Computer Programming, vol. 2 (#knuth-taocp-2);
//     QuickTwoSum: T. J. Dekker 1971 (#dekker-1971).
//   • TwoProduct: G. W. Veltkamp's product in Dekker 1971, with the operands split by
//     masking the low 12 mantissa bits instead of Dekker's multiplication: both halves have
//     at most 12 significant bits, so every partial product is exact in 24, and the split
//     can't overflow. (S2030Float2KernelTests holds it against the exact double product.)
//   • CMulAdd2 is the dot product in twice the working precision, Dot2, of T. Ogita,
//     S. M. Rump and S. Oishi, "Accurate Sum and Dot Product", SIAM J. Sci. Comput. 26(6),
//     2005, Algorithm 5.3 (#ogita-rump-oishi-2005), on the real and imaginary parts, with
//     the operands' own low words added to the error sum.
// The error terms need every operation rounded on its own and in the order written: HLSL's
// `precise` (no reordering, no fused multiply-add on the operations that feed the variable;
// #hlsl-precise). D3D11 rounds a 32-bit add and multiply to nearest (functional spec
// 3.1.3.1, #d3d11-functional-spec), which these algorithms assume.

namespace FracturingFog.Rendering;

/// <summary>#2030 — HLSL of the two-float helpers and deep kernels (see the file header).</summary>
public static class Float2KernelSource
{
    /// <summary>The check entry (GpuFloat2Check): the helpers on given operands.</summary>
    public const string CheckEntryPoint = "CSFloat2Check";

    /// <summary>The two-float helpers: complex values (Cx2: h + l) and their error-free
    /// steps, one component per lane of a float2.</summary>
    public const string Helpers = @"
// A complex number in two-float arithmetic: h + l, |l| <= ulp(h) / 2 per component.
struct Cx2 { float2 h; float2 l; };

// s + e = a + b exactly (Knuth's TwoSum).
void TwoSum2(float2 a, float2 b, out float2 s, out float2 e)
{
    precise float2 x = a + b;
    precise float2 z = x - a;
    precise float2 y = (a - (x - z)) + (b - z);
    s = x; e = y;
}

// h + l renormalised, for |h| >= |l| (Dekker).
Cx2 Quick2(float2 h, float2 l)
{
    precise float2 x = h + l;
    precise float2 y = l - (x - h);
    Cx2 r; r.h = x; r.l = y;
    return r;
}

// The top 12 of a float's 24 mantissa bits; a - Top12(a) holds the other 12.
float2 Top12(float2 a) { return asfloat(asuint(a) & 0xFFFFF000u); }

// p + e = a . b exactly, per component (Veltkamp's product; masked split).
void TwoProd2(float2 a, float2 b, out float2 p, out float2 e)
{
    precise float2 q = a * b;
    float2 ah = Top12(a), bh = Top12(b);
    precise float2 al = a - ah;
    precise float2 bl = b - bh;
    precise float2 y = ((ah * bh - q) + ah * bl + al * bh) + al * bl;
    p = q; e = y;
}

Cx2 CAdd2(Cx2 a, Cx2 b)
{
    float2 s, e;
    TwoSum2(a.h, b.h, s, e);
    return Quick2(s, e + (a.l + b.l));
}

// a + b with the low word not renormalised: enough for a factor of CMulAdd2, which uses the
// low word only in float cross products.
Cx2 CAdd2Loose(Cx2 a, Cx2 b)
{
    Cx2 r; float2 e;
    TwoSum2(a.h, b.h, r.h, e);
    r.l = e + (a.l + b.l);
    return r;
}

// a . b: CMulAdd2 without the third term.
Cx2 CMul2(Cx2 a, Cx2 b)
{
    float2 ayh = float2(-a.h.y, a.h.y), ayl = float2(-a.l.y, a.l.y);
    float2 p1, e1, p2, e2, s, f;
    TwoProd2(a.h.xx, b.h.xy, p1, e1);
    TwoProd2(ayh, b.h.yx, p2, e2);
    TwoSum2(p1, p2, s, f);
    float2 lo = f + (e1 + e2)
              + (a.h.xx * b.l.xy + a.l.xx * b.h.xy)
              + (ayh * b.l.yx + ayl * b.h.yx);
    return Quick2(s, lo);
}

// a . b + c: each component is a dot product of three terms, summed as Dot2 does (the
// highs with their errors, the low words' cross products with the errors).
Cx2 CMulAdd2(Cx2 a, Cx2 b, Cx2 c)
{
    float2 ayh = float2(-a.h.y, a.h.y), ayl = float2(-a.l.y, a.l.y);
    float2 p1, e1, p2, e2, s, f, t, g;
    TwoProd2(a.h.xx, b.h.xy, p1, e1);
    TwoProd2(ayh, b.h.yx, p2, e2);
    TwoSum2(p1, p2, s, f);
    TwoSum2(s, c.h, t, g);
    float2 lo = (f + g) + (e1 + e2) + c.l
              + (a.h.xx * b.l.xy + a.l.xx * b.h.xy)
              + (ayh * b.l.yx + ayl * b.h.yx);
    return Quick2(t, lo);
}

// a . k for a power of two k (exact while it stays normal).
Cx2 CScale2(Cx2 a, float k) { a.h *= k; a.l *= k; return a; }

Cx2 CZero2() { Cx2 r; r.h = float2(0.0, 0.0); r.l = float2(0.0, 0.0); return r; }
";

    /// <summary>Two-float mantissas with an int exponent: a . 2^e, max(|a.h|) in [1, 2).
    /// Needs <see cref="MandelbrotKernelSource.FxHelpers"/> and <see cref="Helpers"/>, and
    /// a cbuffer with gScaleM / gScaleML, gOffX0 / gOffX0L, gOffY0 / gOffY0L.</summary>
    public const string FxHelpers2 = @"
void F2Norm(inout Cx2 a, inout int e)
{
    float t = max(abs(a.h.x), abs(a.h.y));
    if (t == 0.0) { a = CZero2(); e = FxZeroExp; return; }
    int k = clamp((int)((asuint(t) >> 23) & 0xFF) - 127, -126, 126);
    a = CScale2(a, Pow2(-k));
    e += k;
}

// a . 2^k for k <= 0: a term brought to a larger exponent. 0 once it is past the reach of a
// two-float mantissa (with room for a cancelling partner).
Cx2 F2Down(Cx2 a, int k)
{
    if (k < -100) return CZero2();
    return CScale2(a, Pow2(k));
}

// The pixel's dc over 2^gScaleE.
Cx2 PixelDc(int px, int py)
{
    float2 s, e, p, q;
    TwoSum2(float2(gOffX0, gOffY0), float2((float)px, (float)py), s, e);
    Cx2 o = Quick2(s, e + float2(gOffX0L, gOffY0L));
    TwoProd2(o.h, gScaleM.xx, p, q);
    return Quick2(p, q + (o.h * gScaleML + o.l * gScaleM));
}
";

    /// <summary>The two-float perturbation kernel: MandelbrotKernelSource.BuildPerturbFloatExp's
    /// two entries (same names, schedules, bands and outputs) with δ, dc and Z two-float.
    /// The derivative, the escape and rebase tests and the smooth value stay float: they
    /// use z rounded from its two-float sum. <paramref name="periodicity"/> as there.</summary>
    public static string BuildPerturb(int periodicity = 0) => (periodicity != 0 ? "#define FF_PERIODICITY " + periodicity + "\n" : "")
        + $"#define PERTURB_CHUNK {MandelbrotKernelSource.PerturbChunk}\n" + @"
// 64 bytes, no doubles: PerturbFxParams with its three pad words used.
cbuffer PerturbF2Params : register(b0)
{
    float gScaleM;      // pixel scale = (gScaleM + gScaleML) . 2^gScaleE, gScaleM in [1, 2]
    int   gScaleE;
    float gOffX0;       // column offset of pixel x=0 (+ gOffX0L, pixels; add x)
    float gOffY0;       // row offset of pixel y=0 (+ gOffY0L)
    int   gWidth;
    int   gHeight;
    int   gMaxIter;
    int   gRefLen;
    int   gRowBase;
    float gEscapeR2;
    int   gWave;        // 1 = wavefront schedule
    int   gBandRows;
    int   gBand;
    float gScaleML;
    float gOffX0L;
    float gOffY0L;
}

StructuredBuffer<float4> gRefZ : register(t0);   // reference orbit Z_n: .xy high, .zw low

RWStructuredBuffer<uint>   gIter    : register(u0);
RWStructuredBuffer<float>  gSmooth  : register(u1);
RWStructuredBuffer<float4> gFinalZD : register(u2);   // .xy = zr,zi  .zw = drv,div
RWStructuredBuffer<uint>   gWork    : register(u3);
" + MandelbrotKernelSource.WaveFetch + "\n" + MandelbrotKernelSource.FxHelpers + Helpers + FxHelpers2 + @"

Cx2 RefZ(int m) { float4 q = gRefZ[m]; Cx2 r; r.h = q.xy; r.l = q.zw; return r; }

void F2Write(int idx, int iter, float2 z, float2 dzf)
{
    gFinalZD[idx] = float4(z.x, z.y, dzf.x, dzf.y);
    if (iter >= gMaxIter)
    {
        gIter[idx]   = (uint)gMaxIter;
        gSmooth[idx] = 0.0;
    }
    else
    {
        gIter[idx] = (uint)iter;
        float magf = sqrt(dot(z, z));
        gSmooth[idx] = (float)iter + 1.0 - log2(log2(magf));
    }
}

// GpuFloat2Check: case x holds a, b, c in the reference buffer's entries 3x..3x + 2; row y
// picks the helper. The two words go out in place of z and dz/dc.
[numthreads(8, 8, 1)]
void CSFloat2Check(uint3 tid : SV_DispatchThreadID)
{
    int px = (int)tid.x, py = gRowBase + (int)tid.y;
    if (px >= gWidth || py >= gHeight || (int)tid.y >= gBandRows) return;
    Cx2 a = RefZ(3 * px), b = RefZ(3 * px + 1), c = RefZ(3 * px + 2), r;
    if (py == 0) TwoSum2(a.h, b.h, r.h, r.l);
    else if (py == 1) TwoProd2(a.h, b.h, r.h, r.l);
    else if (py == 2) r = CMulAdd2(a, b, c);
    else r = CAdd2(a, b);
    gFinalZD[py * gWidth + px] = float4(r.h, r.l);
}

// Float-exp: δ = d . 2^dE, d two-float with max(|d.h|) in [1, 2).
[numthreads(8, 8, 1)]
void CSPerturbFX(uint3 tid : SV_DispatchThreadID)
{
    uint rows = (uint)min(gBandRows, gHeight - gRowBase);
    bool taken = false;
    int idx = -1;
    Cx2 dc = CZero2(); int dcE = FxZeroExp;
    Cx2 d = CZero2(); int dE = FxZeroExp;
    float2 vM = float2(1.0, 0.0); int vE = 0;
    int m = 0, iter = 0;
#ifdef FF_PERIODICITY
    Cx2 snapD = CZero2(); int snapE = 0;   // #1805: the loop state (δ, m)
    int snapM = -1, nextSnap = 0, rebases = 0;
#endif
    float2 z = float2(0.0, 0.0);
    [loop] [allow_uav_condition]
    for (;;)
    {
        if (idx < 0)
        {
            uint lx, ly;
            int got = WaveFetch(gWave, taken, tid.xy, (uint)gWidth, rows, (uint)gBand, true, lx, ly);
            if (got == 0) break;
            if (got == 2) continue;
            int px = (int)lx;
            int py = gRowBase + (int)ly;
            idx = py * gWidth + px;
            if (MaskSkips(idx)) { idx = -1; continue; }   // #1394

            dc = PixelDc(px, py);
            dcE = gScaleE;
            F2Norm(dc, dcE);

            d = CZero2(); dE = FxZeroExp;            // δ_0 = 0
            vM = float2(1.0, 0.0); vE = 0;           // dz/dc = 1
            m = 0;
            z = float2(0.0, 0.0);
#ifdef FF_PERIODICITY
            snapM = -1; nextSnap = 0; rebases = 0;   // #1805
#endif
            iter = 0;
        }

    bool escaped = false;
#ifdef FF_PERIODICITY
    int periodicAt = 0;
#endif
    [loop]
    for (int trip = 0; trip < PERTURB_CHUNK && iter < gMaxIter; trip++, iter++)
    {
        Cx2 Z = RefZ(m);
        Cx2 df = CZero2();                       // δ as a two-float (0 once it underflows)
        if (dE >= -126) df = CScale2(d, Pow2(min(dE, 127)));
        Cx2 zf = CAdd2(Z, df);
        z = zf.h;

        float zmag2 = dot(z, z);
        if (zmag2 >= gEscapeR2) { escaped = true; break; }

        // dz' = 2·z·dz + 1 (the full orbit, before any rebase).
        float2 nvM = CMul(2.0 * z, vM); int nvE = vE;
        FxNorm(nvM, nvE);
        FxAdd(nvM, nvE, float2(1.0, 0.0), 0, vM, vE);

        Cx2 T;   // 2Z + δ
        // Rebase when the reference no longer anchors this pixel or is exhausted.
        if (zmag2 < dot(df.h, df.h) || m + 1 >= gRefLen)
        {
            d = zf; dE = 0; F2Norm(d, dE);
            T = zf;
            m = 0;
#ifdef FF_PERIODICITY
            if (snapM == 0 && all(d.h == snapD.h) && all(d.l == snapD.l) && dE == snapE) { periodicAt = iter; iter = gMaxIter; break; }
            if (++rebases >= nextSnap) { snapD = d; snapE = dE; snapM = 0; nextSnap = rebases * 2; }
#endif
        }
        else T = CAdd2Loose(CScale2(Z, 2.0), df);

        // δ' = (2Z + δ)·δ + dc, on the larger of the two terms' exponents (T is O(1));
        // the smaller one is dropped once it is past a two-float mantissa.
        int k = dE - dcE;
        Cx2 a = d, c = dc;
        if (k >= 0) { if (k > 100) c = CZero2(); else c = CScale2(dc, Pow2(-k)); }
        else        { if (k < -100) a = CZero2(); else a = CScale2(d, Pow2(k)); dE = dcE; }
        d = CMulAdd2(T, a, c);
        F2Norm(d, dE);
        m++;
    }
    if (!escaped && iter < gMaxIter) continue;

    F2Write(idx, iter, z, FxToFloat(vM, vE + gScaleE));   // #1660: dz/dc . 2^gScaleE (DzOut)
#if defined(FF_PERIODICITY) && FF_PERIODICITY == 2
    if (periodicAt > 0) gSmooth[idx] = -(float)periodicAt;   // #1805 diagnostic
#endif
    idx = -1;
    }
}

// Scaled: d = δ / S, S = 2^gScaleE, as MandelbrotKernelSource's CSPerturbF32 (its range notes
// apply: the host takes this entry while gScaleE >= -100).
[numthreads(8, 8, 1)]
void CSPerturbF32(uint3 tid : SV_DispatchThreadID)
{
    uint rows = (uint)min(gBandRows, gHeight - gRowBase);
    bool taken = false;
    int idx = -1;
    float S = Pow2(gScaleE), invS = Pow2(-gScaleE);
    Cx2 dc = CZero2();
    Cx2 d = CZero2();
    float2 v = float2(S, 0.0);
    int m = 0, iter = 0;
#ifdef FF_PERIODICITY
    Cx2 snapD = CZero2();   // #1805: the loop state (δ', m)
    int snapM = -1, nextSnap = 0;
#endif
    float2 z = float2(0.0, 0.0);
    [loop] [allow_uav_condition]
    for (;;)
    {
        if (idx < 0)
        {
            uint lx, ly;
            int got = WaveFetch(gWave, taken, tid.xy, (uint)gWidth, rows, (uint)gBand, true, lx, ly);
            if (got == 0) break;
            if (got == 2) continue;
            int px = (int)lx;
            int py = gRowBase + (int)ly;
            idx = py * gWidth + px;
            if (MaskSkips(idx)) { idx = -1; continue; }   // #1394

            dc = PixelDc(px, py);      // dc / S
            d = CZero2();              // δ' = δ / S
            v = float2(S, 0.0);        // v' = (dz/dc) · S, dz/dc = 1
            m = 0;
            z = float2(0.0, 0.0);
#ifdef FF_PERIODICITY
            snapM = -1; nextSnap = 0;   // #1805
#endif
            iter = 0;
        }

    bool escaped = false;
    [loop]
    for (int trip = 0; trip < PERTURB_CHUNK && iter < gMaxIter; trip++, iter++)
    {
        Cx2 Z = RefZ(m);
        Cx2 df = CScale2(d, S);       // δ
        Cx2 zf = CAdd2(Z, df);
        z = zf.h;
        float zmag2 = dot(z, z);
        if (zmag2 >= gEscapeR2) { escaped = true; break; }

        v = CMul(2.0 * z, v) + float2(S, 0.0);

        Cx2 T;   // 2Z + δ
        if (zmag2 < dot(df.h, df.h) || m + 1 >= gRefLen)
        {
            d = CScale2(zf, invS);
            T = zf;
            m = 0;
        }
        else T = CAdd2Loose(CScale2(Z, 2.0), df);

        d = CMulAdd2(T, d, dc);
        m++;
    }
#ifdef FF_PERIODICITY
    // #1805 — between blocks, as CSPerturbF32: a bit-exact repeat of the loop state.
    int periodicAt = 0;
    if (!escaped && iter < gMaxIter)
    {
        if (snapM == m && all(d.h == snapD.h) && all(d.l == snapD.l)) periodicAt = iter;
        else if (iter >= nextSnap) { snapD = d; snapM = m; nextSnap = iter + iter; }
    }
    if (periodicAt > 0) iter = gMaxIter;
#endif
    if (!escaped && iter < gMaxIter) continue;

    F2Write(idx, iter, z, v);   // #1660: v' = dz/dc . S = dz/dc . 2^gScaleE (DzOut)
#if defined(FF_PERIODICITY) && FF_PERIODICITY == 2
    if (periodicAt > 0) gSmooth[idx] = -(float)periodicAt;   // #1805 diagnostic
#endif
    idx = -1;
    }
}
";
}
