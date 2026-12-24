// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown
// SPDX-FileCopyrightText: Yu, Zhuoran (GitHub 5E-324), Imagina <https://github.com/5E-324/Imagina>, AGPL-3.0

// LaKernelSource.cs — #1630 (epic #1623, S7): the HLSL source of the LA stage
// evaluator for the deep perturbation kernels. Like MandelbrotKernelSource it is
// dependency-free and linked into the Vulkan projects: one source, FXC (cs_5_0) on
// Windows, DXC (-spirv) for Vulkan.
//
// DERIVED CODE: the kernel is the HLSL form of the engine's scalar evaluator
// (Engine/Calculators/MandelbrotCalculator.La.cs: RunLaAt, LaRunStages and the plain
// tail of EvaluateLa), whose AT and stage loop are C# translations of Imagina's
// EvaluateAT / EvaluateLA and LAInfo::EvaluateDzdc (Imagina by GitHub user 5E-324,
// profile name "Yu, Zhuoran", https://github.com/5E-324/Imagina, HInfLAEvaluator.{h,cpp}
// at commit cd046377, AGPL-3.0; THIRD-PARTY-NOTICES.md §3,
// Docs/Resources-Bibliography.md#imagina). The plain tail is FF's rebased loop
// (Zhuoran's rebasing), as the CPU evaluator's. Design:
// Docs/Technical/Period-Synchronised-LA-DesignPlan.md §2.4–2.5, §3, §4.6.
//
// The pixel runs the scalar evaluator's steps in the same order (AT, then the stages
// from the top, then the plain tail, climbing back to the stages on a rebase), as a
// state machine so the #1340 wavefront schedule can run it PERTURB_CHUNK trips at a
// time. A trip is one AT step, one stage decision (a step taken, or a stage dropped),
// or one plain step.
//
// #1664 — BuildFloatExp: the same evaluator with no double (float-exp, as #1331's
// CSPerturbFX), for GPUs with slow or no fp64.
//
// #1809 — the periodicity early-out (GpuPeriodicity, gPeriodicity), the CPU evaluator's
// (#1804): where the stages restart at the top with a fresh δ (j = 0), what
// follows depends on δ alone, except for the cap test on a step's length. A bit-exact
// repeat of δ at a restart, while that test can't bind across the next cycle, puts the
// pixel in set. Snapshots at doubling restart counts (Brent). In the AT, z' alone decides
// what follows: compared between blocks of PERTURB_CHUNK steps. The mode is a parameter,
// not a compiled variant as in the other deep kernels: the test runs at restarts only, so
// a flag costs what a constant does, and one compiled kernel keeps the frames with and
// without the check bit-identical. (As two variants, the D3D11 driver of a GT 710 fused other
// multiply-adds of the fp64 kernel in each, and 20 to 76 of 153,600 counts moved.)
// Values kept across the loop are kept few: three more registers cost the float-exp
// kernel 40 % on that GPU.

namespace FracturingFog.Rendering;

/// <summary>#1630 — HLSL of the LA stage perturbation kernel (see the file header).</summary>
public static class LaKernelSource
{
    public const string EntryPoint = "CSPerturbLA";

    /// <summary>Doubles per step in the step buffer (t2): Ref re/im, A re/im, B re/im, Thr, ThrC.</summary>
    public const int StepDoubles = 8;

    /// <summary>Test hook (#1661): compile the kernel with the plain tail's |δ|² nudged
    /// up at reference index 0, the rounding difference NVIDIA's D3D11 compiler produced
    /// between |z|² and |δ|² there. The kernel's output must not change (and it must
    /// finish). Read by <see cref="Build"/>; set it before the kernel first compiles.</summary>
    public static bool SkewPlainMagnitudesForTests { get; set; }

    /// <summary>The kernel. Bindings: b0 params (144 bytes, <c>LaParams</c> on the host),
    /// t0 / t1 the reference orbit (refLen entries), t2 the steps (8 doubles each), t3 the
    /// integers (<see cref="GpuLaInts"/>), t15 the #1394 mask; u0..u2 iter / smooth / finalZD, u3 gWork.</summary>
    public static string Build() => $"#define PERTURB_CHUNK {MandelbrotKernelSource.PerturbChunk}\n#define LA_INTS {GpuLaInts.StepWords}\n" + (SkewPlainMagnitudesForTests ? "#define LA_SKEW_J0 1\n" : "") + @"
// 12 doubles (96 bytes) then 12 ints (48 bytes). Matches the C# LaParams byte-for-byte.
cbuffer PerturbParams : register(b0)
{
    double gScale;
    double gEscapeR2;
    double gOffX0;
    double gOffY0;
    double gAtThrC;     // the AT's δc bound (Chebyshev)
    double gAtEsc2;     // the AT's escape radius squared
    double gAtRefCR;    // c' = RefC + C·δc
    double gAtRefCI;
    double gAtCR;
    double gAtCI;
    double gAtInvZR;    // z = InvZ·z'
    double gAtInvZI;
    int    gWidth;
    int    gHeight;
    int    gMaxIter;
    int    gRefLen;     // reference entries (the plain tail rebases at refLen - 1)
    int    gRowBase;
    int    gStages;
    int    gAtLen;      // the AT's step length (0 = no AT)
    int    gMaxLen;     // the longest step (#1809)
    int    gWave;       // #1340: 1 = wavefront schedule
    int    gBandRows;
    int    gBand;
    int    gPeriodicity; // #1809: a GpuPeriodicity mode (0 off, 1 on, 2 diagnostic)
}

StructuredBuffer<double> gRefZr : register(t0);
StructuredBuffer<double> gRefZi : register(t1);
StructuredBuffer<double> gLa    : register(t2);
StructuredBuffer<uint>   gLaInt : register(t3);

RWStructuredBuffer<uint>   gIter    : register(u0);
RWStructuredBuffer<float>  gSmooth  : register(u1);
RWStructuredBuffer<float4> gFinalZD : register(u2);
RWStructuredBuffer<uint>   gWork    : register(u3);
" + MandelbrotKernelSource.WaveFetch + MandelbrotKernelSource.DzOut + @"
double ChebD(double x, double y) { return max(abs(x), abs(y)); }

[numthreads(8, 8, 1)]
void CSPerturbLA(uint3 tid : SV_DispatchThreadID)
{
    uint rows = (uint)min(gBandRows, gHeight - gRowBase);
    bool taken = false;
    int idx = -1;
    double dcR = 0.0, dcI = 0.0, mdc = 0.0;
    double dr = 0.0, di = 0.0, zr = 0.0, zi = 0.0, drv = 0.0, div = 0.0;
    double xr = 0.0, xi = 0.0, er = 0.0, ei = 0.0, cr = 0.0, ci = 0.0;   // the AT's z', dz'/dc', c'
    int n = 0, phase = 0, stage = 0, j = 0, k = 0, atMax = 0;
    int top = gStages - 1;
    uint stepsBase = 2 * (uint)gStages;   // the first step's index in gLaInt
    // #1809 — the last snapshot: δ at a restart and its n, or the AT's z' and its k.
    double snapR = 0.0, snapI = 0.0;
    int snapN = -1, restarts = 0, nextSnap = 1, periodicAt = 0;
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

            dcR = (gOffX0 + (double)px) * gScale;
            dcI = (gOffY0 + (double)py) * gScale;
            mdc = ChebD(dcR, dcI);
            dr = 0.0; di = 0.0; zr = 0.0; zi = 0.0; drv = 1.0; div = 0.0;
            n = 0; stage = top; j = 0;
            phase = 1;
            snapN = -1; restarts = 0; nextSnap = 1; periodicAt = 0;
            if (gAtLen > 0 && mdc <= gAtThrC)
            {
                phase = 0;
                atMax = (gMaxIter - 1) / gAtLen + 1;
                cr = dcR * gAtCR - dcI * gAtCI + gAtRefCR;
                ci = dcR * gAtCI + dcI * gAtCR + gAtRefCI;
                xr = 0.0; xi = 0.0; er = 0.0; ei = 0.0; k = 0;
            }
        }

        // #1809 — z' repeats: the AT cycles for ever. Its last step (the cap) closes the pixel.
        if (gPeriodicity != 0 && phase == 0 && k > 0)
        {
            if (snapN >= 0 && xr == snapR && xi == snapI) { periodicAt = k * gAtLen; k = atMax - 1; }
            else if (k >= nextSnap) { snapR = xr; snapI = xi; snapN = k; nextSnap = 2 * k; }
        }
        bool done = false;
        [loop]
        for (int trip = 0; trip < PERTURB_CHUNK && !done; trip++)
        {
            if (phase == 0)
            {
                // ── The AT (RunLaAt) ──
                double nEr = 2.0 * (xr * er - xi * ei) + 1.0, nEi = 2.0 * (xr * ei + xi * er);
                er = nEr; ei = nEi;
                double nXr = xr * xr - xi * xi + cr, nXi = 2.0 * xr * xi + ci;
                xr = nXr; xi = nXi;
                k++;
                bool inSet = k >= atMax;
                if (inSet || xr * xr + xi * xi > gAtEsc2)
                {
                    zr = xr * gAtInvZR - xi * gAtInvZI; zi = xr * gAtInvZI + xi * gAtInvZR;
                    double gr = er * gAtCR - ei * gAtCI, gi = er * gAtCI + ei * gAtCR;
                    drv = gr * gAtInvZR - gi * gAtInvZI; div = gr * gAtInvZI + gi * gAtInvZR;
                    dr = zr; di = zi;
                    if (inSet) { n = gMaxIter; done = true; }
                    else { n = k * gAtLen; phase = 1; stage = top; j = 0; }
                    snapN = -1; nextSnap = 1;   // the stages take their own snapshots
                }
            }
            else if (phase == 1)
            {
                // ── The stages (LaRunStages) ──
                if (gPeriodicity != 0 && j == 0 && stage == top)
                {
                    // #1809 — a (re)start at the top with a fresh δ (LaCycleRepeats).
                    if (snapN >= 0 && dr == snapR && di == snapI && gMaxIter - n >= (n - snapN) + gMaxLen)
                    {
                        periodicAt = n; n = gMaxIter; done = true;
                    }
                    else if (++restarts >= nextSnap) { snapR = dr; snapI = di; snapN = n; nextSnap = 2 * restarts; }
                }
                if (done) { }
                else
                // (Structured if / else, no continue: written so while chasing #1661. The
                // hang was the tail's rebase test at j = 0, below, not the control flow.)
                if (stage < 0)
                {
                    phase = 2;   // j is the reference index
                }
                else
                {
                    uint s0 = gLaInt[2 * stage], last = gLaInt[2 * stage + 1];
                    uint ei2 = stepsBase + LA_INTS * (s0 + (uint)j);
                    if (mdc >= gLa[s0 * 8 + 7])
                    {
                        j = (int)gLaInt[ei2 + 1]; stage--;
                    }
                    else
                    {
                        uint e = (s0 + (uint)j) * 8;
                        double sRr = gLa[e], sRi = gLa[e + 1], sAr = gLa[e + 2], sAi = gLa[e + 3];
                        double sBr = gLa[e + 4], sBi = gLa[e + 5], sThr = gLa[e + 6], sThrC = gLa[e + 7];
                        int sLen = (int)gLaInt[ei2], sNext = (int)gLaInt[ei2 + 1];
                        double ar = 2.0 * sRr + dr, ai = 2.0 * sRi + di;
                        double wr = dr * ar - di * ai, wi = dr * ai + di * ar;
                        if (ChebD(wr, wi) >= sThr || mdc >= sThrC || sLen > gMaxIter - n)
                        {
                            j = sNext; stage--;
                        }
                        else
                        {
                            double zsr = sRr + dr, zsi = sRi + di;
                            double tr = 2.0 * (zsr * drv - zsi * div), ti = 2.0 * (zsr * div + zsi * drv);
                            double nDrv = sAr * tr - sAi * ti + sBr;
                            double nDiv = sAr * ti + sAi * tr + sBi;
                            drv = nDrv; div = nDiv;
                            double nDr = sAr * wr - sAi * wi + (sBr * dcR - sBi * dcI);
                            double nDi = sAr * wi + sAi * wr + (sBr * dcI + sBi * dcR);
                            dr = nDr; di = nDi;
                            n += sLen;
                            j++;
                            uint nx = (s0 + (uint)j) * 8;
                            zr = gLa[nx] + dr; zi = gLa[nx + 1] + di;
                            if ((uint)j == last || ChebD(dr, di) > ChebD(zr, zi))
                            {
                                j = 0; dr = zr; di = zi;   // rebase: Z_0 = 0, exact; climb back to the top
                                stage = top;
                            }
                            else
                            {
                                // #1822 — a stage-(k + 1) step begins here: climb to it (LaRunStages, #1614).
                                int up = (int)gLaInt[ei2 + LA_INTS + 2];
                                if (up >= 0) { j = up; stage++; }
                            }
                        }
                    }
                }
            }
            else
            {
                // ── The plain tail (FF's rebased loop; a rebase climbs back) ──
                if (n >= gMaxIter)
                {
                    done = true;
                }
                else
                {
                    double Zr = gRefZr[j], Zi = gRefZi[j];
                    zr = Zr + dr; zi = Zi + di;
                    double zmag2 = zr * zr + zi * zi;
                    double dmag2 = dr * dr + di * di;
#ifdef LA_SKEW_J0
                    if (j == 0) dmag2 += dmag2 * 1e-15;   // SkewPlainMagnitudesForTests
#endif
                    // #1661 — no magnitude rebase at j = 0. There Z_0 = 0, so z = δ and a
                    // rebase changes nothing; but it climbs back to the stages without a
                    // step, and they hand the pixel straight back here. |z|² < |δ|² must
                    // be false, and is in exact arithmetic. A compiler that contracts the
                    // two sums differently (NVIDIA's D3D11 one on a GT 710) makes it true
                    // by an ulp, and the pixel then cycles forever: a device hang (TDR).
                    // The CPU evaluator has the same test and no contraction.
                    if (zmag2 >= gEscapeR2)
                    {
                        done = true;
                    }
                    else if ((j > 0 && zmag2 < dmag2) || j + 1 >= gRefLen)
                    {
                        dr = zr; di = zi;
                        phase = 1; stage = top; j = 0;
                    }
                    else
                    {
                        double nDrv2 = 2.0 * (zr * drv - zi * div) + 1.0;
                        double nDiv2 = 2.0 * (zr * div + zi * drv);
                        drv = nDrv2; div = nDiv2;
                        double a = 2.0 * Zr + dr, b = 2.0 * Zi + di;
                        double nDr2 = a * dr - b * di + dcR;
                        double nDi2 = a * di + b * dr + dcI;
                        dr = nDr2; di = nDi2;
                        j++; n++;
                    }
                }
            }
        }
        if (!done) continue;

        gFinalZD[idx] = float4((float)zr, (float)zi, (float)(drv * DzOutScale()), (float)(div * DzOutScale()));   // #1660
        if (n >= gMaxIter)
        {
            gIter[idx]   = (uint)gMaxIter;
            gSmooth[idx] = gPeriodicity == 2 && periodicAt > 0 ? -(float)periodicAt : 0.0;   // #1809 diagnostic
        }
        else
        {
            gIter[idx] = (uint)n;
            float magf = sqrt((float)(zr * zr + zi * zi));
            gSmooth[idx] = (float)n + 1.0 - log2(log2(magf));
        }
        idx = -1;
    }
}
";

    // ── #1664 / #1819 — the same evaluator on the float-exp kernels (#1331) ─────
    //
    // CSPerturbLA with no double: for GPUs whose fp64 runs at 1/32..1/64 of fp32 (or not
    // at all), where the fast deep path is the float-exp one. A value that leaves float
    // range at depth has an int exponent of its own: δ, w, dc, dz/dc, the steps' Ref, A and
    // B, the reference orbit, both thresholds, and the AT's δc bound, C and 1/Z.
    // #1819: every mantissa δ depends on is two floats (~48 bits, Float2KernelSource, #2030:
    // the sources of the arithmetic are named there): δ, w, dc, Ref, A, B, Z, and the AT's
    // z', c', C and 1/Z. With one float (#1664) δ and Z were short for a pixel that runs
    // through hundreds of thousands of iterations: half the pixels of the period-15,248
    // minibrot view (1e57) took another count than on the CPU. The derivative, the
    // thresholds and the escape and rebase tests stay one float (the tests read the high
    // words), so a pixel takes the steps the double kernel takes except where a test falls
    // within a float rounding of its bound.
    // Steps, schedules and outputs are CSPerturbLA's; the derivative goes out as
    // CSPerturbFX's (dz/dc · 2^gScaleE, #1660).

    /// <summary>#1664 — the float-exp LA entry point (<see cref="BuildFloatExp"/>).</summary>
    public const string FloatExpEntryPoint = "CSPerturbLAFX";

    /// <summary>#1664 — 32-bit words per step of the float-exp step buffer (t2), read as
    /// five uint4 (#1819; <c>GpuFloatExp.PackStep</c>): Ref high re, im, low re, im; A the
    /// same; B the same; the exponents of Ref, A, B and Thr; Thr's mantissa, ThrC's mantissa
    /// and exponent, 0.</summary>
    public const int StepWordsFloatExp = GpuFloatExp.StepWords;

    /// <summary>#1887 / #1819 — the reference orbit for the float-exp LA kernel: each Z_n as
    /// a two-float mantissa (t0, four words: high re, im, low re, im) and an exponent (t1).
    /// A plain float flushed |Z_n| below FLT_MIN (1.2e-38) — near a nucleus the reference
    /// passes that close to 0 at every period on a minibrot view past ~1e77 — and lost the
    /// 2·Z·δ term: every pixel ran to the cap.</summary>
    public static (uint[] Mantissa, uint[] Exp) PackRefFloatExp(double[] refZr, double[] refZi, int refLen)
    {
        var m = new uint[refLen * 4];
        var x = new uint[refLen];
        for (int i = 0; i < refLen; i++)
        {
            GpuFloatExp.Encode2(refZr[i], refZi[i], System.MemoryExtensions.AsSpan(m, 4 * i, 4), out int e);
            x[i] = (uint)e;
        }
        return (m, x);
    }

    /// <summary>#1664 — the float-exp LA kernel. Bindings: b0 params (160 bytes, all
    /// 32-bit: <c>GpuLaFxParams</c> on the host), t0 / t1 the reference orbit
    /// (<see cref="PackRefFloatExp"/>), t2 the steps (five uint4 each), t3 the integers (as
    /// <see cref="Build"/>), t15 the #1394 mask; u0..u2 iter / smooth / finalZD, u3
    /// gWork.</summary>
    public static string BuildFloatExp() => $"#define PERTURB_CHUNK {MandelbrotKernelSource.PerturbChunk}\n#define LA_INTS {GpuLaInts.StepWords}\n" + @"
// 40 32-bit scalars (160 bytes). Matches the C# GpuLaFxParams byte-for-byte.
cbuffer PerturbLaFxParams : register(b0)
{
    float gScaleM;      // pixel scale = (gScaleM + gScaleML) · 2^gScaleE, gScaleM in [1, 2]
    int   gScaleE;
    float gOffX0;       // (+ gOffX0L)
    float gOffY0;
    int   gWidth;
    int   gHeight;
    int   gMaxIter;
    int   gRefLen;
    int   gRowBase;
    int   gStages;
    int   gAtLen;       // the AT's step length (0 = no AT)
    int   gMaxLen;      // the longest step (#1809)
    int   gWave;
    int   gBandRows;
    int   gBand;
    float gEscapeR2;
    float gAtThrCM;     // the AT's δc bound (Chebyshev), float-exp
    int   gAtThrCE;
    float gAtEsc2;      // the AT's escape radius squared
    float gAtRefCR;     // c' = RefC + C·δc (RefC O(1), no exponent)
    float gAtRefCI;
    float gAtCR;        // C, float-exp
    float gAtCI;
    int   gAtCE;
    float gAtInvZR;     // z = InvZ·z', float-exp
    float gAtInvZI;
    int   gAtInvZE;
    float gScaleML;     // #1819: the low words
    float gOffX0L;
    float gOffY0L;
    float gAtRefCRL;
    float gAtRefCIL;
    float gAtCRL;
    float gAtCIL;
    float gAtInvZRL;
    float gAtInvZIL;
    int   gPeriodicity; // #1809: a GpuPeriodicity mode (0 off, 1 on, 2 diagnostic)
    int   gPad0;
    int   gPad1;
    int   gPad2;
}

StructuredBuffer<float4> gRefM  : register(t0);   // Z_n: .xy high, .zw low mantissa
StructuredBuffer<int>    gRefE  : register(t1);   // its exponent (#1887)
StructuredBuffer<uint4>  gLaFx  : register(t2);
StructuredBuffer<uint>   gLaInt : register(t3);

RWStructuredBuffer<uint>   gIter    : register(u0);
RWStructuredBuffer<float>  gSmooth  : register(u1);
RWStructuredBuffer<float4> gFinalZD : register(u2);
RWStructuredBuffer<uint>   gWork    : register(u3);
" + MandelbrotKernelSource.WaveFetch + MandelbrotKernelSource.FxHelpers + Float2KernelSource.Helpers + Float2KernelSource.FxHelpers2 + @"
// a · b, float-exp.
void FxMul(float2 am, int ae, float2 bm, int be, out float2 rm, out int re)
{
    rm = CMul(am, bm); re = ae + be;
    FxNorm(rm, re);
}

// a >= b for non-negative float-exp reals (normalised: mantissa in [1, 2), or 0 with
// FxZeroExp, the smallest exponent).
bool FxGE(float am, int ae, float bm, int be) { return ae > be || (ae == be && am >= bm); }

float ChebM(float2 m) { return max(abs(m.x), abs(m.y)); }

Cx2 C2(float hx, float hy, float lx, float ly) { Cx2 r; r.h = float2(hx, hy); r.l = float2(lx, ly); return r; }
Cx2 C2Bits(uint4 q) { Cx2 r; r.h = asfloat(q.xy); r.l = asfloat(q.zw); return r; }

bool Same2(Cx2 a, Cx2 b) { return all(a.h == b.h) && all(a.l == b.l); }

void FxWriteLa(int idx, int n, float2 z, float2 dzf, int periodicAt)
{
    gFinalZD[idx] = float4(z.x, z.y, dzf.x, dzf.y);
    if (n >= gMaxIter)
    {
        gIter[idx]   = (uint)gMaxIter;
        gSmooth[idx] = gPeriodicity == 2 && periodicAt > 0 ? -(float)periodicAt : 0.0;   // #1809 diagnostic
    }
    else
    {
        gIter[idx] = (uint)n;
        float magf = sqrt(dot(z, z));
        gSmooth[idx] = (float)n + 1.0 - log2(log2(magf));
    }
}

[numthreads(8, 8, 1)]
void CSPerturbLAFX(uint3 tid : SV_DispatchThreadID)
{
    uint rows = (uint)min(gBandRows, gHeight - gRowBase);
    bool taken = false;
    int idx = -1;
    Cx2 dc = CZero2(); int dcE = FxZeroExp;
    float mdcM = 0.0;                                   // max(|dc|), on dcE
    Cx2 d = CZero2(); int dE = FxZeroExp;               // δ
    float2 vM = float2(1.0, 0.0); int vE = 0;           // dz/dc
    float2 z = float2(0.0, 0.0);
    Cx2 x = CZero2(), c = CZero2();                     // the AT's z', c'
    float2 eM = float2(0.0, 0.0); int eE = FxZeroExp;   // the AT's dz'/dc'
    int n = 0, phase = 0, stage = 0, j = 0, k = 0, atMax = 0;
    // #1809 — the last snapshot: δ at a restart and its n, or the AT's z' and its k.
    Cx2 snap = CZero2(); int snapE = 0;
    int snapN = -1, restarts = 0, nextSnap = 1;   // (caught: nextSnap = -1, restarts = the iteration)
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
            mdcM = ChebM(dc.h);
            d = CZero2(); dE = FxZeroExp;
            vM = float2(1.0, 0.0); vE = 0;
            z = float2(0.0, 0.0);
            n = 0; stage = gStages - 1; j = 0;
            phase = 1;
            snapN = -1; restarts = 0; nextSnap = 1;
            if (gAtLen > 0 && FxGE(gAtThrCM, gAtThrCE, mdcM, dcE))
            {
                phase = 0;
                atMax = (gMaxIter - 1) / gAtLen + 1;
                // c' = C·δc + RefC. C·δc is O(1) under the AT's bound.
                c = C2(gAtRefCR, gAtRefCI, gAtRefCRL, gAtRefCIL);
                int ce = dcE + gAtCE;
                if (ce >= -100) c = CMulAdd2(C2(gAtCR, gAtCI, gAtCRL, gAtCIL), CScale2(dc, Pow2(min(ce, 127))), c);
                x = CZero2(); eM = float2(0.0, 0.0); eE = FxZeroExp; k = 0;
            }
        }

        // #1809 — z' repeats: the AT cycles for ever. Its last step (the cap) closes the pixel.
        if (gPeriodicity != 0 && phase == 0 && k > 0)
        {
            if (snapN >= 0 && Same2(x, snap)) { restarts = k * gAtLen; nextSnap = -1; k = atMax - 1; }
            else if (k >= nextSnap) { snap = x; snapN = k; nextSnap = 2 * k; }
        }
        bool done = false;
        [loop]
        for (int trip = 0; trip < PERTURB_CHUNK && !done; trip++)
        {
            if (phase == 0)
            {
                // ── The AT (RunLaAt) ──
                float2 neM = CMul(2.0 * x.h, eM); int neE = eE;
                FxNorm(neM, neE);
                FxAdd(neM, neE, float2(1.0, 0.0), 0, eM, eE);
                x = CMulAdd2(x, x, c);
                k++;
                bool inSet = k >= atMax;
                if (inSet || dot(x.h, x.h) > gAtEsc2)
                {
                    Cx2 iz = C2(gAtInvZR, gAtInvZI, gAtInvZRL, gAtInvZIL);
                    Cx2 xm = x; int xe = 0;
                    F2Norm(xm, xe);
                    d = CMul2(xm, iz); dE = xe + gAtInvZE;   // δ = z (reference index 0)
                    F2Norm(d, dE);
                    z = FxToFloat(d.h, dE);
                    float2 gM; int gE;
                    FxMul(eM, eE, float2(gAtCR, gAtCI), gAtCE, gM, gE);
                    FxMul(gM, gE, iz.h, gAtInvZE, vM, vE);
                    if (inSet) { n = gMaxIter; done = true; }
                    else { n = k * gAtLen; phase = 1; stage = gStages - 1; j = 0; }
                    if (!inSet) { snapN = -1; nextSnap = 1; }   // the stages take their own snapshots
                }
            }
            else if (phase == 1)
            {
                // ── The stages (LaRunStages) ──
                if (gPeriodicity != 0 && j == 0 && stage == gStages - 1)
                {
                    // #1809 — a (re)start at the top with a fresh δ (LaCycleRepeats).
                    if (snapN >= 0 && dE == snapE && Same2(d, snap) && gMaxIter - n >= (n - snapN) + gMaxLen)
                    {
                        restarts = n; nextSnap = -1; n = gMaxIter; done = true;
                    }
                    else if (++restarts >= nextSnap) { snap = d; snapE = dE; snapN = n; nextSnap = 2 * restarts; }
                }
                if (done) { }
                else if (stage < 0)
                {
                    phase = 2;   // j is the reference index
                }
                else
                {
                    uint s0 = gLaInt[2 * stage], last = gLaInt[2 * stage + 1];
                    uint ei2 = 2 * (uint)gStages + LA_INTS * (s0 + (uint)j);
                    uint4 q0 = gLaFx[s0 * 5 + 4];
                    if (FxGE(mdcM, dcE, asfloat(q0.y), (int)q0.z))
                    {
                        j = (int)gLaInt[ei2 + 1]; stage--;
                    }
                    else
                    {
                        uint e = (s0 + (uint)j) * 5;
                        Cx2 sR = C2Bits(gLaFx[e]), sA = C2Bits(gLaFx[e + 1]), sB = C2Bits(gLaFx[e + 2]);
                        int4 sE = (int4)gLaFx[e + 3];          // exponents of Ref, A, B, Thr
                        uint4 sT = gLaFx[e + 4];
                        int sLen = (int)gLaInt[ei2], sNext = (int)gLaInt[ei2 + 1];

                        // w = δ·(2·Ref + δ), the sum on the larger exponent of the two.
                        int tE = max(sE.x + 1, dE);
                        Cx2 da = F2Down(d, dE - tE);
                        Cx2 T = CAdd2Loose(F2Down(sR, sE.x + 1 - tE), da);
                        Cx2 w = CMul2(d, T); int wE = dE + tE;
                        F2Norm(w, wE);
                        if (FxGE(ChebM(w.h), wE, asfloat(sT.x), sE.w) || FxGE(mdcM, dcE, asfloat(sT.y), (int)sT.z) || sLen > gMaxIter - n)
                        {
                            j = sNext; stage--;
                        }
                        else
                        {
                            // dz/dc' = A·(2·(Ref + δ)·dz/dc) + B, 2·(Ref + δ) = T + δ
                            float2 aM = CMul(sA.h, CMul((T.h + da.h) + (T.l + da.l), vM)); int aE = sE.y + tE + vE;
                            FxNorm(aM, aE);
                            FxAdd(aM, aE, sB.h, sE.z, vM, vE);
                            // δ' = A·w + B·δc, on the larger exponent of the two.
                            int awE = sE.y + wE, bcE = sE.z + dcE;
                            dE = max(awE, bcE);
                            d = CMulAdd2(sA, F2Down(w, awE - dE), F2Down(CMul2(sB, dc), bcE - dE));
                            F2Norm(d, dE);
                            n += sLen;
                            j++;
                            uint nx = (s0 + (uint)j) * 5;
                            int nE = (int)gLaFx[nx + 3].x, zE = max(nE, dE);
                            Cx2 dn = F2Down(d, dE - zE);
                            Cx2 zn = CAdd2(F2Down(C2Bits(gLaFx[nx]), nE - zE), dn);
                            z = FxToFloat(zn.h, zE);
                            if ((uint)j == last || ChebM(dn.h) > ChebM(zn.h))
                            {
                                j = 0; d = zn; dE = zE;   // rebase: Z_0 = 0 (δ = z, exact); climb back to the top
                                F2Norm(d, dE);
                                stage = gStages - 1;
                            }
                            else
                            {
                                // #1822 — a stage-(k + 1) step begins here: climb to it (LaRunStages, #1614).
                                int up = (int)gLaInt[ei2 + LA_INTS + 2];
                                if (up >= 0) { j = up; stage++; }
                            }
                        }
                    }
                }
            }
            else
            {
                // ── The plain tail (CSPerturbFX's step; a rebase climbs back) ──
                if (n >= gMaxIter)
                {
                    done = true;
                }
                else
                {
                    // #1887 — Z_n and z = Z_n + δ keep their exponents (|Z_n| can be below FLT_MIN).
                    float4 rm = gRefM[j]; int ZE = gRefE[j];
                    int zE = max(ZE, dE);
                    Cx2 Z = F2Down(C2(rm.x, rm.y, rm.z, rm.w), ZE - zE), da = F2Down(d, dE - zE);
                    Cx2 zf = CAdd2(Z, da);
                    z = FxToFloat(zf.h, zE);
                    // #1661 — no magnitude rebase at j = 0 (see CSPerturbLA).
                    if (dot(z, z) >= gEscapeR2)
                    {
                        done = true;
                    }
                    else if ((j > 0 && dot(zf.h, zf.h) < dot(da.h, da.h)) || j + 1 >= gRefLen)
                    {
                        d = zf; dE = zE;
                        F2Norm(d, dE);
                        phase = 1; stage = gStages - 1; j = 0;
                    }
                    else
                    {
                        float2 nvM = CMul(zf.h, vM); int nvE = zE + 1 + vE;   // 2·z·dz/dc + 1
                        FxNorm(nvM, nvE);
                        FxAdd(nvM, nvE, float2(1.0, 0.0), 0, vM, vE);
                        // δ' = (2·Z + δ)·δ + δc, on the larger exponent of the two terms.
                        Cx2 T = CAdd2Loose(CScale2(Z, 2.0), da);
                        int pE = zE + dE, nE = max(pE, dcE);
                        d = CMulAdd2(T, F2Down(d, pE - nE), F2Down(dc, dcE - nE)); dE = nE;
                        F2Norm(d, dE);
                        j++; n++;
                    }
                }
            }
        }
        if (!done) continue;

        FxWriteLa(idx, n, z, FxToFloat(vM, vE + gScaleE), nextSnap < 0 ? restarts : 0);   // #1660: dz/dc · 2^gScaleE (DzOut)
        idx = -1;
    }
}
";
}
