// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown
// SPDX-FileCopyrightText: 1993, 2004 Sun Microsystems, Inc. (FDLIBM 5.3 <https://www.netlib.org/fdlibm/>)

// SoftDoubleSource.cs (#2163, Physics DSL P4 — epic #2159; shared with #2049)
//
// Software double-precision elementary functions in HLSL, for the GPU ODE template
// (OdeKernelSource) in double. Shader model 5.0 (FXC, D3D11) has double add, multiply, compare,
// min / max and bit casts, but no double divide, square root, transcendentals or int <-> double
// conversions (those are the optional D3D11.1 "extended doubles" instructions, which FF does not
// require). This file builds the rest from those: one source, compiled by FXC for D3D11 and by
// DXC for Vulkan (linked into Rendering.Vulkan), as the template is.
//
//   • exp, log, pow, sin, cos, atan and atan2 are ports of FDLIBM 5.3 (Sun Microsystems,
//     netlib.org/fdlibm, read 2026-12-15): e_exp.c, e_log.c, e_pow.c, k_sin.c, k_cos.c, s_sin.c,
//     s_cos.c, e_rem_pio2.c, k_rem_pio2.c, s_atan.c and e_atan2.c. Same constants (written from their hex forms,
//     so no decimal parsing is involved), same branches, same order of operations, each marked
//     `precise` so neither compiler reassociates nor fuses what FDLIBM's error analysis relies on.
//     Changes from FDLIBM, and why:
//       - __HI / __LO word access → asuint / asdouble; (int) / (double) casts → SD_ToInt /
//         SD_FromInt (bit tricks; the casts are the D3D11.1 instructions above).
//       - Division → SD_Div (a refined reciprocal plus one remainder correction, below).
//       - Argument reduction for sin / cos / tan: e_rem_pio2.c, with k_rem_pio2.c (the
//         multi-word reduction by 2/π for |x| > 2^19·π/2, at the precision e_rem_pio2.c asks for)
//         ported too, so every finite argument reduces as FDLIBM's does. e_rem_pio2.c's quick
//         table check (npio2_hw) is dropped: the exponent check it skips gives the same result.
//         The `goto recompute` of k_rem_pio2.c is a loop with `continue`.
//       - Unsuffixed hex integer constants are written (int)0x...: FXC types a bare hex literal as
//         uint, which turned FDLIBM's signed word compares (j >= 0x40900000 with j < 0) unsigned.
//       - Special results (±∞, ±0, NaN; FDLIBM's huge*huge, s*tiny*tiny, x+x) are built from bits
//         (SD_Signed, SD_NAN): see SD_Signed for why arithmetic on them is not portable here.
//       - The "raise inexact" tricks (huge + x > one, (int)x == 0) just return their value: a
//         shader has no floating-point flags.
//       - pow(+1, y) = 1 for every y, NaN included, and pow(−1, ±∞) = 1, as .NET's Math.Pow
//         documents (its Remarks table, learn.microsoft.com/dotnet/api/system.math.pow, read
//         2026-12-15; the table notes that the NaN row is .NET's, not part of IEEE 754's pow rules).
//         FDLIBM 5.3 returns NaN for both.
//   • tan = sin / cos and asin / acos = atan2 compositions (FF's, from the same kernels); sqrt
//     scales to [1, 4) and refines the template's SQRT; floor / ceil / trunc clear the fraction
//     bits; SD_Div scales both mantissas to [1, 2) and corrects the quotient once with T. J.
//     Dekker's splitting and exact product (Numerische Mathematik 18, 1971;
//     Docs/Resources-Bibliography.md); the remainder's subtraction is exact by Sterbenz's lemma.
//   • Accuracy against .NET Math, measured on random inputs by S2163SoftDoubleTests (Vulkan) and
//     --odegpuprobe functions (D3D11 hardware, WARP, Vulkan); the stated bounds are in the plan
//     §8.12 and the tests.
//
// FDLIBM's notice, which its licence asks to be preserved:
//
//   e_exp.c, e_pow.c:
//   ====================================================
//   Copyright (C) 2004 by Sun Microsystems, Inc. All rights reserved.
//
//   Permission to use, copy, modify, and distribute this
//   software is freely granted, provided that this notice
//   is preserved.
//   ====================================================
//
//   e_log.c, k_sin.c, k_cos.c, s_sin.c, s_cos.c, e_rem_pio2.c, k_rem_pio2.c, s_atan.c, e_atan2.c:
//   ====================================================
//   Copyright (C) 1993 by Sun Microsystems, Inc. All rights reserved.
//
//   Developed at SunSoft, a Sun Microsystems, Inc. business.
//   Permission to use, copy, modify, and distribute this
//   software is freely granted, provided that this notice
//   is preserved.
//   ====================================================

namespace FracturingFog.Rendering;

public static class SoftDoubleSource
{
    /// <summary>The library (double only). Needs the template's SQRT (a Newton-refined square root,
    /// accurate on [1, 4)). Entry points: SD_Sin, SD_Cos, SD_Tan, SD_Exp, SD_Log, SD_Pow, SD_Atan,
    /// SD_Atan2, SD_Asin, SD_Acos, SD_Sqrt, SD_Div, SD_Rcp, SD_Floor, SD_Ceil, SD_Trunc, SD_ToInt,
    /// SD_FromInt, SD_Ldexp.</summary>
    public const string Hlsl = """
// ---- Software double library (#2163): FDLIBM 5.3 ports, see SoftDoubleSource.cs ----
#define SD_C(hi, lo) asdouble(lo, hi)
#define SD_INF asdouble(0u, 0x7ff00000u)
#define SD_NAN asdouble(0u, 0x7ff80000u)
#define SD_NEGZERO asdouble(0u, 0x80000000u)
// Special results (±∞, ±0, NaN) are built from bits, never by arithmetic on ∞ or 0: Vulkan does not
// preserve ∞, NaN or the sign of zero through arithmetic unless a shader declares
// SignedZeroInfNanPreserve (the NVIDIA driver dropped `s * ∞` as a return), and FXC folds s * 0.0
// and a literal −0 to +0.
// |mag| with the sign of s.
double SD_Signed(double mag, double s) { uint lo, hi, slo, shi; asuint(mag, lo, hi); asuint(s, slo, shi); return asdouble(lo, (hi & 0x7fffffffu) | (shi & 0x80000000u)); }

uint SD_Hi(double x) { uint lo, hi; asuint(x, lo, hi); return hi; }
uint SD_Lo(double x) { uint lo, hi; asuint(x, lo, hi); return lo; }
double SD_WithHi(double x, uint hi) { return asdouble(SD_Lo(x), hi); }
double SD_WithLo(double x, uint lo) { return asdouble(lo, SD_Hi(x)); }

// An int as a double: (2^52 + 2^31 + n) − (2^52 + 2^31), both exact.
double SD_FromInt(int n)
{
    precise double r = asdouble((uint)n ^ 0x80000000u, 0x43300000u) - asdouble(0x80000000u, 0x43300000u);
    return r;
}

// Clear the fraction bits: x rounded toward zero (±0, ±∞ and NaN kept).
double SD_Trunc(double x)
{
    uint lo, hi;
    asuint(x, lo, hi);
    int e = (int)((hi >> 20) & 0x7ffu) - 1023;
    if (e < 0) return asdouble(0u, hi & 0x80000000u);
    if (e >= 52) return x;
    if (e < 20) { hi &= ~(0x000fffffu >> (uint)e); lo = 0u; }
    else lo &= ~(0xffffffffu >> (uint)(e - 20));
    return asdouble(lo, hi);
}
double SD_Floor(double x) { double t = SD_Trunc(x); return (x < 0.0L && t != x) ? t - 1.0L : t; }
double SD_Ceil(double x) { double t = SD_Trunc(x); return (x > 0.0L && t != x) ? t + 1.0L : t; }

// (int) of a double toward zero, |x| < 2^31: the low word of trunc(x) + 1.5·2^52.
int SD_ToInt(double x)
{
    precise double t = SD_Trunc(x) + SD_C(0x43380000u, 0u);
    return (int)SD_Lo(t);
}

// 2^k for k in [-1022, 1023].
double SD_Pow2(int k) { return asdouble(0u, (uint)(k + 1023) << 20); }

// y·2^k for y near 1 (one rounding, also into the subnormal range).
double SD_Ldexp(double y, int k)
{
    precise double r = y;
    if (k > 1023) { r *= SD_Pow2(1023); k -= 1023; if (k > 1023) k = 1023; }
    else if (k < -1022) { if (k < -2000) k = -2000; r *= SD_Pow2(k + 1000); k = -1000; }
    r *= SD_Pow2(k);
    return r;
}

// 1/b: the mantissa's float reciprocal refined twice by Newton's method, then scaled back.
double SD_Rcp(double b)
{
    uint lo, hi;
    asuint(b, lo, hi);
    uint sgn = hi & 0x80000000u;
    uint e = (hi >> 20) & 0x7ffu;
    if (e == 0x7ffu) return ((hi & 0xfffffu) | lo) != 0u ? b : asdouble(0u, sgn);
    int k = 0;
    if (e == 0u)
    {
        if (((hi & 0xfffffu) | lo) == 0u) return asdouble(0u, sgn | 0x7ff00000u);
        b *= SD_C(0x43500000u, 0u);   // 2^54
        asuint(b, lo, hi);
        e = (hi >> 20) & 0x7ffu;
        k = 54;
    }
    double m = asdouble(lo, (hi & 0x800fffffu) | 0x3ff00000u);   // ±[1, 2)
    double x = (double)(1.0f / (float)m);
    x = x * (2.0L - m * x);
    x = x * (2.0L - m * x);
    return SD_Ldexp(x, 1023 - (int)e + k);
}

// Dekker (1971): a = hi + lo with 26-bit halves, so their products are exact.
void SD_Split(double a, out double hi, out double lo)
{
    precise double c = SD_C(0x41a00000u, 0x02000000u) * a;   // (2^27 + 1)·a
    precise double t = c - a;
    precise double h = c - t;
    precise double l = a - h;
    hi = h; lo = l;
}

// a / b: both mantissas scaled to ±[1, 2), q = ma·(1/mb), one correction by the exact remainder
// ma − q·mb (Dekker's product; ma − p is exact by Sterbenz's lemma, p being within a few ulps of
// ma), then the exponent difference put back. A subnormal quotient is rounded twice (q, then the
// scaling). NaN, ±∞ and ±0 operands give IEEE 754's results, built from bits.
double SD_Div(double a, double b)
{
    uint alo, ahi, blo, bhi;
    asuint(a, alo, ahi);
    asuint(b, blo, bhi);
    int ea = (int)((ahi >> 20) & 0x7ffu), eb = (int)((bhi >> 20) & 0x7ffu);
    bool az = ((ahi & 0x7fffffffu) | alo) == 0u, bz = ((bhi & 0x7fffffffu) | blo) == 0u;
    if (ea == (int)0x7ff || eb == (int)0x7ff || az || bz)
    {
        uint sgn = (ahi ^ bhi) & 0x80000000u;
        bool an = ea == (int)0x7ff && ((ahi & 0xfffffu) | alo) != 0u, bn = eb == (int)0x7ff && ((bhi & 0xfffffu) | blo) != 0u;
        bool ai = ea == (int)0x7ff && !an, bi = eb == (int)0x7ff && !bn;
        if (an || bn || (ai && bi) || (az && bz)) return SD_NAN;
        if (ai || bz) return asdouble(0u, sgn | 0x7ff00000u);   // ∞ / finite, finite / 0
        return asdouble(0u, sgn);                               // 0 / finite, finite / ∞
    }
    int ka = 0, kb = 0;
    if (ea == 0) { a *= SD_C(0x43500000u, 0u); asuint(a, alo, ahi); ea = (int)((ahi >> 20) & 0x7ffu); ka = -54; }
    if (eb == 0) { b *= SD_C(0x43500000u, 0u); asuint(b, blo, bhi); eb = (int)((bhi >> 20) & 0x7ffu); kb = -54; }
    double ma = asdouble(alo, (ahi & 0x800fffffu) | 0x3ff00000u);
    double mb = asdouble(blo, (bhi & 0x800fffffu) | 0x3ff00000u);
    double r = SD_Rcp(mb);
    precise double q = ma * r;
    double qh, ql, bh, bl;
    SD_Split(q, qh, ql);
    SD_Split(mb, bh, bl);
    precise double p = q * mb;
    precise double pe = ((qh * bh - p) + qh * bl + ql * bh) + ql * bl;
    precise double e = (ma - p) - pe;
    precise double res = q + e * r;
    return SD_Ldexp(res, (ea + ka) - (eb + kb));
}

// sqrt(a): scale to [1, 4) by an even power of two, the template's refined SQRT, scale back.
double SD_Sqrt(double a)
{
    if (!(a > 0.0L)) return a == 0.0L ? a : SD_NAN;
    uint lo, hi;
    asuint(a, lo, hi);
    uint e = hi >> 20;
    if (e == 0x7ffu) return a;
    int k = 0;
    if (e == 0u) { a *= SD_C(0x43500000u, 0u); asuint(a, lo, hi); e = hi >> 20; k = -27; }
    int ee = (int)e - 1023;
    int odd = ee & 1;
    double m = asdouble(lo, (hi & 0xfffffu) | ((uint)(1023 + odd) << 20));
    return SD_Ldexp(SQRT(m), ((ee - odd) >> 1) + k);
}

// ---- e_exp.c ----
#define SD_EXP_P1 SD_C(0x3FC55555u, 0x5555553Eu)
#define SD_EXP_P2 SD_C(0xBF66C16Cu, 0x16BEBD93u)
#define SD_EXP_P3 SD_C(0x3F11566Au, 0xAF25DE2Cu)
#define SD_EXP_P4 SD_C(0xBEBBBD41u, 0xC5D26BF1u)
#define SD_EXP_P5 SD_C(0x3E663769u, 0x72BEA4D0u)
#define SD_LN2HI SD_C(0x3fe62e42u, 0xfee00000u)
#define SD_LN2LO SD_C(0x3dea39efu, 0x35793c76u)

double SD_Exp(double x)
{
    precise double y, hi, lo, c, t, xr;
    int k = 0;
    uint hx = SD_Hi(x);
    int xsb = (int)((hx >> 31) & 1u);
    hx &= 0x7fffffffu;
    hi = 0.0L; lo = 0.0L;
    if (hx >= 0x40862E42u)
    {
        if (hx >= 0x7ff00000u)
        {
            if (((hx & 0xfffffu) | SD_Lo(x)) != 0u) return x;   // NaN
            return xsb == 0 ? x : 0.0L;
        }
        if (x > SD_C(0x40862E42u, 0xFEFA39EFu)) return SD_INF;
        if (x < SD_C(0xc0874910u, 0xD52D3051u)) return 0.0L;
    }
    xr = x;
    if (hx > 0x3fd62e42u)
    {
        if (hx < 0x3FF0A2B2u)
        {
            hi = xsb == 0 ? x - SD_LN2HI : x + SD_LN2HI;
            lo = xsb == 0 ? SD_LN2LO : -SD_LN2LO;
            k = 1 - xsb - xsb;
        }
        else
        {
            k = SD_ToInt(SD_C(0x3ff71547u, 0x652b82feu) * x + (xsb == 0 ? 0.5L : -0.5L));
            t = SD_FromInt(k);
            hi = x - t * SD_LN2HI;
            lo = t * SD_LN2LO;
        }
        xr = hi - lo;
    }
    else if (hx < 0x3e300000u) return 1.0L + x;
    t = xr * xr;
    c = xr - t * (SD_EXP_P1 + t * (SD_EXP_P2 + t * (SD_EXP_P3 + t * (SD_EXP_P4 + t * SD_EXP_P5))));
    if (k == 0) { y = 1.0L - (SD_Div(xr * c, c - 2.0L) - xr); return y; }
    y = 1.0L - ((lo - SD_Div(xr * c, 2.0L - c)) - hi);
    if (k >= -1021) return SD_WithHi(y, SD_Hi(y) + ((uint)k << 20));
    precise double z = SD_WithHi(y, SD_Hi(y) + ((uint)(k + 1000) << 20)) * SD_C(0x01700000u, 0u);
    return z;
}

// ---- e_log.c ----
double SD_Log(double x)
{
    precise double hfsq, f, s, z, R, w, t1, t2, dk, xx, res;
    uint lx, uhx;
    asuint(x, lx, uhx);
    int hx = (int)uhx;
    int k = 0, i, j;
    xx = x;
    if (hx < (int)0x00100000)
    {
        if (((uint)(hx & (int)0x7fffffff) | lx) == 0u) return -SD_INF;
        if (hx < 0) return SD_NAN;
        k -= 54;
        xx *= SD_C(0x43500000u, 0u);
        hx = (int)SD_Hi(xx);
    }
    if (hx >= (int)0x7ff00000) return xx;   // +∞ or NaN
    k += (hx >> 20) - 1023;
    hx &= (int)0x000fffff;
    i = (hx + (int)0x95f64) & (int)0x100000;
    xx = SD_WithHi(xx, (uint)(hx | (i ^ (int)0x3ff00000)));
    k += (i >> 20);
    f = xx - 1.0L;
    if (((int)0x000fffff & (2 + hx)) < 3)
    {
        if (f == 0.0L)
        {
            if (k == 0) return 0.0L;
            dk = SD_FromInt(k);
            res = dk * SD_LN2HI + dk * SD_LN2LO;
            return res;
        }
        R = f * f * (0.5L - SD_C(0x3FD55555u, 0x55555555u) * f);
        if (k == 0) { res = f - R; return res; }
        dk = SD_FromInt(k);
        res = dk * SD_LN2HI - ((R - dk * SD_LN2LO) - f);
        return res;
    }
    s = SD_Div(f, 2.0L + f);
    dk = SD_FromInt(k);
    z = s * s;
    i = hx - (int)0x6147a;
    w = z * z;
    j = (int)0x6b851 - hx;
    t1 = w * (SD_C(0x3FD99999u, 0x9997FA04u) + w * (SD_C(0x3FCC71C5u, 0x1D8E78AFu) + w * SD_C(0x3FC39A09u, 0xD078C69Fu)));
    t2 = z * (SD_C(0x3FE55555u, 0x55555593u) + w * (SD_C(0x3FD24924u, 0x94229359u) + w * (SD_C(0x3FC74664u, 0x96CB03DEu) + w * SD_C(0x3FC2F112u, 0xDF3E5244u))));
    i |= j;
    R = t2 + t1;
    if (i > 0)
    {
        hfsq = 0.5L * f * f;
        if (k == 0) { res = f - (hfsq - s * (hfsq + R)); return res; }
        res = dk * SD_LN2HI - ((hfsq - (s * (hfsq + R) + dk * SD_LN2LO)) - f);
        return res;
    }
    if (k == 0) { res = f - s * (f - R); return res; }
    res = dk * SD_LN2HI - ((s * (f - R) - dk * SD_LN2LO) - f);
    return res;
}

// ---- k_sin.c, k_cos.c ----
double SD_KSin(double x, double y, int iy)
{
    precise double z, r, v, res;
    uint ix = SD_Hi(x) & 0x7fffffffu;
    if (ix < 0x3e400000u) return x;
    z = x * x;
    v = z * x;
    r = SD_C(0x3F811111u, 0x1110F8A6u) + z * (SD_C(0xBF2A01A0u, 0x19C161D5u) + z * (SD_C(0x3EC71DE3u, 0x57B1FE7Du)
        + z * (SD_C(0xBE5AE5E6u, 0x8A2B9CEBu) + z * SD_C(0x3DE5D93Au, 0x5ACFD57Cu))));
    if (iy == 0) { res = x + v * (SD_C(0xBFC55555u, 0x55555549u) + z * r); return res; }
    res = x - ((z * (0.5L * y - v * r) - y) - v * SD_C(0xBFC55555u, 0x55555549u));
    return res;
}

double SD_KCos(double x, double y)
{
    precise double a, hz, z, r, qx, res;
    uint ix = SD_Hi(x) & 0x7fffffffu;
    if (ix < 0x3e400000u) return 1.0L;
    z = x * x;
    r = z * (SD_C(0x3FA55555u, 0x5555554Cu) + z * (SD_C(0xBF56C16Cu, 0x16C15177u) + z * (SD_C(0x3EFA01A0u, 0x19CB1590u)
        + z * (SD_C(0xBE927E4Fu, 0x809C52ADu) + z * (SD_C(0x3E21EE9Eu, 0xBDB4B1C4u) + z * SD_C(0xBDA8FAE9u, 0xBE8838D4u))))));
    if (ix < 0x3FD33333u) { res = 1.0L - (0.5L * z - (z * r - x * y)); return res; }
    if (ix > 0x3fe90000u) qx = 0.28125L;
    else qx = asdouble(0u, ix - 0x00200000u);
    hz = 0.5L * z - qx;
    a = 1.0L - qx;
    res = a - (hz - (z * r - x * y));
    return res;
}

// ---- k_rem_pio2.c (prec 2, as e_rem_pio2.c calls it): |x| > 2^19·π/2 ----
static const uint SD_TWO_OVER_PI[66] = {
    0xA2F983u, 0x6E4E44u, 0x1529FCu, 0x2757D1u, 0xF534DDu, 0xC0DB62u,
    0x95993Cu, 0x439041u, 0xFE5163u, 0xABDEBBu, 0xC561B7u, 0x246E3Au,
    0x424DD2u, 0xE00649u, 0x2EEA09u, 0xD1921Cu, 0xFE1DEBu, 0x1CB129u,
    0xA73EE8u, 0x8235F5u, 0x2EBB44u, 0x84E99Cu, 0x7026B4u, 0x5F7E41u,
    0x3991D6u, 0x398353u, 0x39F49Cu, 0x845F8Bu, 0xBDF928u, 0x3B1FF8u,
    0x97FFDEu, 0x05980Fu, 0xEF2F11u, 0x8B5A0Au, 0x6D1F6Du, 0x367ECFu,
    0x27CB09u, 0xB74F46u, 0x3F669Eu, 0x5FEA2Du, 0x7527BAu, 0xC7EBE5u,
    0xF17B3Du, 0x0739F7u, 0x8A5292u, 0xEA6BFBu, 0x5FB11Fu, 0x8D5D08u,
    0x560330u, 0x46FC7Bu, 0x6BABF0u, 0xCFBC20u, 0x9AF436u, 0x1DA9E3u,
    0x91615Eu, 0xE61B08u, 0x659985u, 0x5F14A0u, 0x68408Du, 0xFFD880u,
    0x4D7327u, 0x310606u, 0x1556CAu, 0x73A8C9u, 0x60E27Bu, 0xC08C6Bu,
};
static const uint SD_PIO2_HI[8] = { 0x3FF921FBu, 0x3E74442Du, 0x3CF84698u, 0x3B78CC51u, 0x39F01B83u, 0x387A2520u, 0x36E38222u, 0x3569F31Du };
static const uint SD_PIO2_LO[8] = { 0x40000000u, 0x00000000u, 0x80000000u, 0x60000000u, 0x80000000u, 0x40000000u, 0x80000000u, 0x00000000u };
#define SD_TWO24  SD_C(0x41700000u, 0u)
#define SD_TWON24 SD_C(0x3E700000u, 0u)

int SD_KRemPio2(double x[3], out double y0, out double y1, int e0, int nx)
{
    const int jk = 4, jp = 4;
    int jz, jx, jv, carry, n, i, j, k, m, q0, ih;
    int iq[20];
    double f[20], fq[20], q[20];
    precise double z, fw;
    jx = nx - 1;
    jv = (e0 - 3) / 24;
    if (jv < 0) jv = 0;
    q0 = e0 - 24 * (jv + 1);
    j = jv - jx;
    m = jx + jk;
    [loop] for (i = 0; i <= m; i++, j++) f[i] = j < 0 ? 0.0L : SD_FromInt((int)SD_TWO_OVER_PI[j]);
    [loop] for (i = 0; i <= jk; i++)
    {
        fw = 0.0L;
        [loop] for (j = 0; j <= jx; j++) fw += x[j] * f[jx + i - j];
        q[i] = fw;
    }
    jz = jk;
    [loop] while (true)   // FDLIBM's "recompute" label
    {
        z = q[jz];
        i = 0;
        [loop] for (j = jz; j > 0; i++, j--)
        {
            fw = SD_FromInt(SD_ToInt(SD_TWON24 * z));
            iq[i] = SD_ToInt(z - SD_TWO24 * fw);
            z = q[j - 1] + fw;
        }
        z = SD_Ldexp(z, q0);
        z -= 8.0L * SD_Floor(z * 0.125L);
        n = SD_ToInt(z);
        z -= SD_FromInt(n);
        ih = 0;
        if (q0 > 0)
        {
            i = iq[jz - 1] >> (24 - q0);
            n += i;
            iq[jz - 1] -= i << (24 - q0);
            ih = iq[jz - 1] >> (23 - q0);
        }
        else if (q0 == 0) ih = iq[jz - 1] >> 23;
        else if (z >= 0.5L) ih = 2;
        if (ih > 0)
        {
            n += 1;
            carry = 0;
            [loop] for (i = 0; i < jz; i++)
            {
                j = iq[i];
                if (carry == 0) { if (j != 0) { carry = 1; iq[i] = (int)0x1000000 - j; } }
                else iq[i] = (int)0xffffff - j;
            }
            if (q0 == 1) iq[jz - 1] &= (int)0x7fffff;
            else if (q0 == 2) iq[jz - 1] &= (int)0x3fffff;
            if (ih == 2)
            {
                z = 1.0L - z;
                if (carry != 0) z -= SD_Ldexp(1.0L, q0);
            }
        }
        if (z == 0.0L)
        {
            j = 0;
            [loop] for (i = jz - 1; i >= jk; i--) j |= iq[i];
            if (j == 0)
            {
                k = 1;
                [loop] while (iq[jk - k] == 0) k++;
                [loop] for (i = jz + 1; i <= jz + k; i++)
                {
                    f[jx + i] = SD_FromInt((int)SD_TWO_OVER_PI[jv + i]);
                    fw = 0.0L;
                    [loop] for (j = 0; j <= jx; j++) fw += x[j] * f[jx + i - j];
                    q[i] = fw;
                }
                jz += k;
                continue;
            }
        }
        break;
    }
    if (z == 0.0L)
    {
        jz -= 1;
        q0 -= 24;
        [loop] while (iq[jz] == 0) { jz--; q0 -= 24; }
    }
    else
    {
        z = SD_Ldexp(z, -q0);
        if (z >= SD_TWO24)
        {
            fw = SD_FromInt(SD_ToInt(SD_TWON24 * z));
            iq[jz] = SD_ToInt(z - SD_TWO24 * fw);
            jz += 1;
            q0 += 24;
            iq[jz] = SD_ToInt(fw);
        }
        else iq[jz] = SD_ToInt(z);
    }
    fw = SD_Ldexp(1.0L, q0);
    [loop] for (i = jz; i >= 0; i--) { q[i] = fw * SD_FromInt(iq[i]); fw *= SD_TWON24; }
    [loop] for (i = jz; i >= 0; i--)
    {
        fw = 0.0L;
        [loop] for (k = 0; k <= jp && k <= jz - i; k++) fw += asdouble(SD_PIO2_LO[k], SD_PIO2_HI[k]) * q[i + k];
        fq[jz - i] = fw;
    }
    fw = 0.0L;
    [loop] for (i = jz; i >= 0; i--) fw += fq[i];
    y0 = ih == 0 ? fw : -fw;
    fw = fq[0] - fw;
    [loop] for (i = 1; i <= jz; i++) fw += fq[i];
    y1 = ih == 0 ? fw : -fw;
    return n & 7;
}

// ---- e_rem_pio2.c ----
#define SD_PIO2_1  SD_C(0x3FF921FBu, 0x54400000u)
#define SD_PIO2_1T SD_C(0x3DD0B461u, 0x1A626331u)
#define SD_PIO2_2  SD_C(0x3DD0B461u, 0x1A600000u)
#define SD_PIO2_2T SD_C(0x3BA3198Au, 0x2E037073u)
#define SD_PIO2_3  SD_C(0x3BA3198Au, 0x2E000000u)
#define SD_PIO2_3T SD_C(0x397B839Au, 0x252049C1u)

int SD_RemPio2(double x, out double y0, out double y1)
{
    precise double z, w, t, r, fn, a0, a1;
    uint hxu = SD_Hi(x);
    int hx = (int)hxu;
    uint ix = hxu & 0x7fffffffu;
    if (ix <= 0x3fe921fbu) { y0 = x; y1 = 0.0L; return 0; }
    if (ix < 0x4002d97cu)
    {
        if (hx > 0)
        {
            z = x - SD_PIO2_1;
            if (ix != 0x3ff921fbu) { a0 = z - SD_PIO2_1T; a1 = (z - a0) - SD_PIO2_1T; }
            else { z -= SD_PIO2_2; a0 = z - SD_PIO2_2T; a1 = (z - a0) - SD_PIO2_2T; }
            y0 = a0; y1 = a1;
            return 1;
        }
        z = x + SD_PIO2_1;
        if (ix != 0x3ff921fbu) { a0 = z + SD_PIO2_1T; a1 = (z - a0) + SD_PIO2_1T; }
        else { z += SD_PIO2_2; a0 = z + SD_PIO2_2T; a1 = (z - a0) + SD_PIO2_2T; }
        y0 = a0; y1 = a1;
        return -1;
    }
    if (ix > 0x413921fbu)
    {
        // Large: x split into three 24-bit pieces for the multi-word reduction (e0 = ilogb(z) − 23).
        int e0 = (int)(ix >> 20) - 1046;
        double tx[3];
        precise double zz = asdouble(SD_Lo(x), ix - ((uint)e0 << 20));
        tx[0] = SD_FromInt(SD_ToInt(zz)); zz = (zz - tx[0]) * SD_TWO24;
        tx[1] = SD_FromInt(SD_ToInt(zz)); zz = (zz - tx[1]) * SD_TWO24;
        tx[2] = zz;
        int nx = 3;
        if (tx[2] == 0.0L) { nx = 2; if (tx[1] == 0.0L) nx = 1; }
        double b0, b1;
        int nl = SD_KRemPio2(tx, b0, b1, e0, nx);
        if (hx < 0) { y0 = -b0; y1 = -b1; return -nl; }
        y0 = b0; y1 = b1;
        return nl;
    }
    t = abs(x);
    fn = SD_Floor(t * SD_C(0x3FE45F30u, 0x6DC9C883u) + 0.5L);
    int n = SD_ToInt(fn);
    r = t - fn * SD_PIO2_1;
    w = fn * SD_PIO2_1T;
    int j = (int)(ix >> 20);
    a0 = r - w;
    int i = j - (int)((SD_Hi(a0) >> 20) & 0x7ffu);
    if (i > 16)
    {
        t = r;
        w = fn * SD_PIO2_2;
        r = t - w;
        w = fn * SD_PIO2_2T - ((t - r) - w);
        a0 = r - w;
        i = j - (int)((SD_Hi(a0) >> 20) & 0x7ffu);
        if (i > 49)
        {
            t = r;
            w = fn * SD_PIO2_3;
            r = t - w;
            w = fn * SD_PIO2_3T - ((t - r) - w);
            a0 = r - w;
        }
    }
    a1 = (r - a0) - w;
    if (hx < 0) { y0 = -a0; y1 = -a1; return -n; }
    y0 = a0; y1 = a1;
    return n;
}

// ---- s_sin.c, s_cos.c; tan = sin / cos from one reduction ----
// s_sin.c and s_cos.c call the kernels in each quadrant's branch. FXC inlines every call, so here the
// reduction and both kernels run once and the quadrant selects among the results (the same values:
// |x| <= pi/4 takes the kernels unreduced, __kernel_sin with iy = 0 as s_sin.c does). SD_SinCos gives
// both from one reduction.
void SD_SinCos(double x, out double s, out double c)
{
    uint ix = SD_Hi(x) & 0x7fffffffu;
    double y0 = x, y1 = 0.0L;
    int n = 0, iy = 0;
    if (ix > 0x3fe921fbu && ix < 0x7ff00000u) { n = SD_RemPio2(x, y0, y1) & 3; iy = 1; }
    double ks = SD_KSin(y0, y1, iy), kc = SD_KCos(y0, y1);
    s = n == 0 ? ks : n == 1 ? kc : n == 2 ? -ks : -kc;
    c = n == 0 ? kc : n == 1 ? -ks : n == 2 ? -kc : ks;
    if (ix >= 0x7ff00000u) { s = SD_NAN; c = SD_NAN; }
}

double SD_Sin(double x) { double s, c; SD_SinCos(x, s, c); return s; }
double SD_Cos(double x) { double s, c; SD_SinCos(x, s, c); return c; }

double SD_Tan(double x)
{
    uint ix = SD_Hi(x) & 0x7fffffffu;
    if (ix >= 0x7ff00000u) return SD_NAN;
    if (ix < 0x3e400000u) return x;
    double y0, y1;
    int n = SD_RemPio2(x, y0, y1) & 1;
    double s = SD_KSin(y0, y1, 1), c = SD_KCos(y0, y1);
    return n == 0 ? SD_Div(s, c) : -SD_Div(c, s);
}

// ---- s_atan.c ----
double SD_AtanHi(int id)
{
    return id == 0 ? SD_C(0x3FDDAC67u, 0x0561BB4Fu) : id == 1 ? SD_C(0x3FE921FBu, 0x54442D18u)
         : id == 2 ? SD_C(0x3FEF730Bu, 0xD281F69Bu) : SD_C(0x3FF921FBu, 0x54442D18u);
}
double SD_AtanLo(int id)
{
    return id == 0 ? SD_C(0x3C7A2B7Fu, 0x222F65E2u) : id == 1 ? SD_C(0x3C81A626u, 0x33145C07u)
         : id == 2 ? SD_C(0x3C700788u, 0x7AF0CBBDu) : SD_C(0x3C91A626u, 0x33145C07u);
}

double SD_Atan(double x)
{
    precise double w, s1, s2, z, xx, res;
    uint hxu = SD_Hi(x);
    int hx = (int)hxu;
    uint ix = hxu & 0x7fffffffu;
    int id;
    if (ix >= 0x44100000u)
    {
        if (ix > 0x7ff00000u || (ix == 0x7ff00000u && SD_Lo(x) != 0u)) return x;   // NaN
        res = SD_AtanHi(3) + SD_AtanLo(3);
        return hx > 0 ? res : -res;
    }
    xx = x;
    if (ix < 0x3fdc0000u)
    {
        if (ix < 0x3e200000u) return x;
        id = -1;
    }
    else
    {
        xx = abs(x);
        if (ix < 0x3ff30000u)
        {
            if (ix < 0x3fe60000u) { id = 0; xx = SD_Div(2.0L * xx - 1.0L, 2.0L + xx); }
            else { id = 1; xx = SD_Div(xx - 1.0L, xx + 1.0L); }
        }
        else
        {
            if (ix < 0x40038000u) { id = 2; xx = SD_Div(xx - 1.5L, 1.0L + 1.5L * xx); }
            else { id = 3; xx = SD_Div(-1.0L, xx); }
        }
    }
    z = xx * xx;
    w = z * z;
    s1 = z * (SD_C(0x3FD55555u, 0x5555550Du) + w * (SD_C(0x3FC24924u, 0x920083FFu) + w * (SD_C(0x3FB745CDu, 0xC54C206Eu)
         + w * (SD_C(0x3FB10D66u, 0xA0D03D51u) + w * (SD_C(0x3FA97B4Bu, 0x24760DEBu) + w * SD_C(0x3F90AD3Au, 0xE322DA11u))))));
    s2 = w * (SD_C(0xBFC99999u, 0x9998EBC4u) + w * (SD_C(0xBFBC71C6u, 0xFE231671u) + w * (SD_C(0xBFB3B0F2u, 0xAF749A6Du)
         + w * (SD_C(0xBFADDE2Du, 0x52DEFD9Au) + w * SD_C(0xBFA2B444u, 0x2C6A6C2Fu)))));
    if (id < 0) { res = xx - xx * (s1 + s2); return res; }
    res = SD_AtanHi(id) - ((xx * (s1 + s2) - SD_AtanLo(id)) - xx);
    return hx < 0 ? -res : res;
}

// ---- e_atan2.c ----
#define SD_PI_O_4 SD_C(0x3FE921FBu, 0x54442D18u)
#define SD_PI_O_2 SD_C(0x3FF921FBu, 0x54442D18u)
#define SD_PI     SD_C(0x400921FBu, 0x54442D18u)
#define SD_PI_LO  SD_C(0x3CA1A626u, 0x33145C07u)

double SD_Atan2(double y, double x)
{
    uint lx, hxu, ly, hyu;
    asuint(x, lx, hxu);
    asuint(y, ly, hyu);
    int hx = (int)hxu, hy = (int)hyu;
    uint ix = hxu & 0x7fffffffu, iy = hyu & 0x7fffffffu;
    if ((ix | ((lx | (0u - lx)) >> 31)) > 0x7ff00000u || (iy | ((ly | (0u - ly)) >> 31)) > 0x7ff00000u) return SD_NAN;
    if (((hxu - 0x3ff00000u) | lx) == 0u) return SD_Atan(y);
    uint m = ((hyu >> 31) & 1u) | ((hxu >> 30) & 2u);
    if ((iy | ly) == 0u)
    {
        if (m <= 1u) return y;
        return m == 2u ? SD_PI : -SD_PI;
    }
    if ((ix | lx) == 0u) return hy < 0 ? -SD_PI_O_2 : SD_PI_O_2;
    if (ix == 0x7ff00000u)
    {
        if (iy == 0x7ff00000u)
        {
            if (m == 0u) return SD_PI_O_4;
            if (m == 1u) return -SD_PI_O_4;
            if (m == 2u) return 3.0L * SD_PI_O_4;
            return -3.0L * SD_PI_O_4;
        }
        if (m == 0u) return 0.0L;
        if (m == 1u) return asdouble(0u, hyu & 0x80000000u);   // −0 from y's sign bit
        if (m == 2u) return SD_PI;
        return -SD_PI;
    }
    if (iy == 0x7ff00000u) return hy < 0 ? -SD_PI_O_2 : SD_PI_O_2;
    int k = ((int)iy - (int)ix) >> 20;
    precise double z, res;
    if (k > 60) z = SD_PI_O_2 + 0.5L * SD_PI_LO;
    else if (hx < 0 && k < -60) z = 0.0L;
    else z = SD_Atan(abs(SD_Div(y, x)));
    if (m == 0u) return z;
    if (m == 1u) return -z;
    if (m == 2u) { res = SD_PI - (z - SD_PI_LO); return res; }
    res = (z - SD_PI_LO) - SD_PI;
    return res;
}

// asin / acos from atan2 (FF's composition): (1 − x)(1 + x) keeps x near ±1 exact.
double SD_Asin(double x) { precise double s = (1.0L - x) * (1.0L + x); return SD_Atan2(x, SD_Sqrt(s)); }
double SD_Acos(double x) { precise double s = (1.0L - x) * (1.0L + x); return SD_Atan2(SD_Sqrt(s), x); }

// ---- e_pow.c ----
#define SD_POW_L1 SD_C(0x3FE33333u, 0x33333303u)
#define SD_POW_L2 SD_C(0x3FDB6DB6u, 0xDB6FABFFu)
#define SD_POW_L3 SD_C(0x3FD55555u, 0x518F264Du)
#define SD_POW_L4 SD_C(0x3FD17460u, 0xA91D4101u)
#define SD_POW_L5 SD_C(0x3FCD864Au, 0x93C9DB65u)
#define SD_POW_L6 SD_C(0x3FCA7E28u, 0x4A454EEFu)
#define SD_LG2    SD_C(0x3FE62E42u, 0xFEFA39EFu)
#define SD_LG2_H  SD_C(0x3FE62E43u, 0x00000000u)
#define SD_LG2_L  SD_C(0xBE205C61u, 0x0CA86C39u)
#define SD_OVT    SD_C(0x3C971547u, 0x652B82FEu)
#define SD_CP     SD_C(0x3FEEC709u, 0xDC3A03FDu)
#define SD_CP_H   SD_C(0x3FEEC709u, 0xE0000000u)
#define SD_CP_L   SD_C(0xBE3E2FE0u, 0x145B01F5u)
#define SD_IVLN2   SD_C(0x3FF71547u, 0x652B82FEu)
#define SD_IVLN2_H SD_C(0x3FF71547u, 0x60000000u)
#define SD_IVLN2_L SD_C(0x3E54AE0Bu, 0xF85DDF44u)

double SD_Pow(double x, double y)
{
    precise double z, ax, z_h, z_l, p_h, p_l, y1, t1, t2, r, s, t, u, v, w;
    int i, j, k, yisint, n;
    uint lx, hxu, ly, hyu;
    asuint(x, lx, hxu);
    asuint(y, ly, hyu);
    int hx = (int)hxu, hy = (int)hyu;
    int ix = hx & (int)0x7fffffff, iy = hy & (int)0x7fffffff;

    if (((uint)iy | ly) == 0u) return 1.0L;
    if (hxu == 0x3ff00000u && lx == 0u) return 1.0L;   // IEEE 754-2008 / .NET: pow(+1, y) = 1
    if (ix > (int)0x7ff00000 || (ix == (int)0x7ff00000 && lx != 0u) || iy > (int)0x7ff00000 || (iy == (int)0x7ff00000 && ly != 0u))
        return SD_NAN;

    yisint = 0;
    if (hx < 0)
    {
        if (iy >= (int)0x43400000) yisint = 2;
        else if (iy >= (int)0x3ff00000)
        {
            k = (iy >> 20) - (int)0x3ff;
            if (k > 20)
            {
                uint jj = ly >> (uint)(52 - k);
                if ((jj << (uint)(52 - k)) == ly) yisint = 2 - (int)(jj & 1u);
            }
            else if (ly == 0u)
            {
                j = iy >> (20 - k);
                if ((j << (20 - k)) == iy) yisint = 2 - (j & 1);
            }
        }
    }

    if (ly == 0u)
    {
        if (iy == (int)0x7ff00000)
        {
            if (((uint)(ix - (int)0x3ff00000) | lx) == 0u) return 1.0L;   // (−1)^±∞ = 1 (IEEE 754-2008 / .NET)
            if (ix >= (int)0x3ff00000) return hy >= 0 ? y : 0.0L;
            return hy < 0 ? -y : 0.0L;
        }
        if (iy == (int)0x3ff00000) return hy < 0 ? SD_Div(1.0L, x) : x;
        if (hy == (int)0x40000000) { z = x * x; return z; }
        if (hy == (int)0x3fe00000 && hx >= 0) return SD_Sqrt(x);
    }

    ax = abs(x);
    if (lx == 0u)
    {
        if (ix == (int)0x7ff00000 || ix == 0 || ix == (int)0x3ff00000)
        {
            z = ax;
            if (hy < 0) z = SD_Div(1.0L, z);
            if (hx < 0)
            {
                if (((ix - (int)0x3ff00000) | yisint) == 0) z = SD_NAN;
                else if (yisint == 1) z = SD_Signed(z, -1.0L);   // −z, by bits (z may be ∞ or 0)
            }
            return z;
        }
    }

    n = (hx >> 31) + 1;
    if ((n | yisint) == 0) return SD_NAN;
    s = 1.0L;
    if ((n | (yisint - 1)) == 0) s = -1.0L;

    if (iy > (int)0x41e00000)
    {
        if (iy > (int)0x43f00000)
        {
            if (ix <= (int)0x3fefffff) return hy < 0 ? SD_INF : 0.0L;
            if (ix >= (int)0x3ff00000) return hy > 0 ? SD_INF : 0.0L;
        }
        if (ix < (int)0x3fefffff) return SD_Signed(hy < 0 ? SD_INF : 0.0L, s);
        if (ix > (int)0x3ff00000) return SD_Signed(hy > 0 ? SD_INF : 0.0L, s);
        t = ax - 1.0L;
        w = (t * t) * (0.5L - t * (SD_C(0x3FD55555u, 0x55555555u) - t * 0.25L));
        u = SD_IVLN2_H * t;
        v = t * SD_IVLN2_L - w * SD_IVLN2;
        t1 = u + v;
        t1 = SD_WithLo(t1, 0u);
        t2 = v - (t1 - u);
    }
    else
    {
        precise double ss, s2, s_h, s_l, t_h, t_l, bpk, dph, dpl;
        n = 0;
        if (ix < (int)0x00100000) { ax *= SD_C(0x43400000u, 0u); n -= 53; ix = (int)SD_Hi(ax); }
        n += (ix >> 20) - (int)0x3ff;
        j = ix & (int)0x000fffff;
        ix = j | (int)0x3ff00000;
        if (j <= (int)0x3988E) k = 0;
        else if (j < (int)0xBB67A) k = 1;
        else { k = 0; n += 1; ix -= (int)0x00100000; }
        ax = SD_WithHi(ax, (uint)ix);
        bpk = k == 0 ? 1.0L : 1.5L;
        dph = k == 0 ? 0.0L : SD_C(0x3FE2B803u, 0x40000000u);
        dpl = k == 0 ? 0.0L : SD_C(0x3E4CFDEBu, 0x43CFD006u);
        u = ax - bpk;
        v = SD_Div(1.0L, ax + bpk);
        ss = u * v;
        s_h = SD_WithLo(ss, 0u);
        t_h = asdouble(0u, (uint)((((ix >> 1) | (int)0x20000000) + (int)0x00080000) + (k << 18)));
        t_l = ax - (t_h - bpk);
        s_l = v * ((u - s_h * t_h) - s_h * t_l);
        s2 = ss * ss;
        r = s2 * s2 * (SD_POW_L1 + s2 * (SD_POW_L2 + s2 * (SD_POW_L3 + s2 * (SD_POW_L4 + s2 * (SD_POW_L5 + s2 * SD_POW_L6)))));
        r += s_l * (s_h + ss);
        s2 = s_h * s_h;
        t_h = 3.0L + s2 + r;
        t_h = SD_WithLo(t_h, 0u);
        t_l = r - ((t_h - 3.0L) - s2);
        u = s_h * t_h;
        v = s_l * t_h + t_l * ss;
        p_h = u + v;
        p_h = SD_WithLo(p_h, 0u);
        p_l = v - (p_h - u);
        z_h = SD_CP_H * p_h;
        z_l = SD_CP_L * p_h + p_l * SD_CP + dpl;
        t = SD_FromInt(n);
        t1 = ((z_h + z_l) + dph) + t;
        t1 = SD_WithLo(t1, 0u);
        t2 = z_l - (((t1 - t) - dph) - z_h);
    }

    y1 = SD_WithLo(y, 0u);
    p_l = (y - y1) * t1 + y * t2;
    p_h = y1 * t1;
    z = p_l + p_h;
    uint zlo, zhi;
    asuint(z, zlo, zhi);
    j = (int)zhi;
    if (j >= (int)0x40900000)
    {
        if (((zhi - 0x40900000u) | zlo) != 0u) return SD_Signed(SD_INF, s);
        if (p_l + SD_OVT > z - p_h) return SD_Signed(SD_INF, s);
    }
    else if ((j & (int)0x7fffffff) >= (int)0x4090cc00)
    {
        if (((zhi - 0xc090cc00u) | zlo) != 0u) return SD_Signed(0.0L, s);
        if (p_l <= z - p_h) return SD_Signed(0.0L, s);
    }

    i = j & (int)0x7fffffff;
    k = (i >> 20) - (int)0x3ff;
    n = 0;
    if (i > (int)0x3fe00000)
    {
        n = j + ((int)0x00100000 >> (k + 1));
        k = ((n & (int)0x7fffffff) >> 20) - (int)0x3ff;
        t = asdouble(0u, (uint)(n & ~((int)0x000fffff >> k)));
        n = ((n & (int)0x000fffff) | (int)0x00100000) >> (20 - k);
        if (j < 0) n = -n;
        p_h -= t;
    }
    t = p_l + p_h;
    t = SD_WithLo(t, 0u);
    u = t * SD_LG2_H;
    v = (p_l - (t - p_h)) * SD_LG2 + t * SD_LG2_L;
    z = u + v;
    w = v - (z - u);
    t = z * z;
    t1 = z - t * (SD_EXP_P1 + t * (SD_EXP_P2 + t * (SD_EXP_P3 + t * (SD_EXP_P4 + t * SD_EXP_P5))));
    r = SD_Div(z * t1, t1 - 2.0L) - (w + z * w);
    z = 1.0L - (r - z);
    j = (int)SD_Hi(z) + (n << 20);
    if ((j >> 20) <= 0) z = SD_Ldexp(z, n);
    else z = SD_WithHi(z, (uint)j);
    z = s * z;
    return z;
}
// ---- end of the software double library ----
""";
}
