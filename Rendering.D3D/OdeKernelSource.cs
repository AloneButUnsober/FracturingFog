// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Rendering.D3D/OdeKernelSource.cs (#2049, physics epic #2048)
//
// One HLSL template for the GPU twins of the shared scattering integrator
// (Engine/Scattering/ScatteringIntegrator.cs, #1923): the explicit Runge-Kutta 5(4) pair of
// Dormand & Prince (1980) with the error-per-step controller of Hairer, Nørsett & Wanner
// (step factor 0.9 err^(-1/5), clamped to [0.2, 5] after an accepted step and [0.2, 1] after a
// rejected one), term for term with the CPU core, including the attempt cap (8 x the step cap)
// and the collapsed-step test. A family (Calculators/Gpu/OdeFamily) supplies only its
// equations as HLSL functions:
//
//   void FamDeriv(REAL y[DIM], out REAL dy[DIM]);                   dy/dt
//   REAL FamMaxStep(REAL y[DIM]);                                    local step cap (> 0)
//   void FamInit(REAL y[DIM], inout REAL ch[NCH]);                   channels at launch
//   void FamObserve(REAL y[DIM], REAL h, inout REAL ch[NCH]);        after each accepted step
//   int  FamClassify(REAL y[DIM], REAL t, REAL ch[NCH], out int body);  0 running, 1 captured,
//                                                                    2 escaped, 3 undecided;
//                                                                    body = the captor, or any
//                                                                    family label (-1 = none)
// and reads its constants through FP(i). #2162: a family whose step cap reads the time travelled
// (User System's last step landing on the time limit) defines FAM_MAXSTEP_T and
// REAL FamMaxStepT(REAL y[DIM], REAL t) instead of FamMaxStep; the other families compile to
// the same kernel as before (the preprocessor picks FamMaxStep). The host computes the launch states (exactly as the
// CPU does) and the outcome from the final state, so the kernel holds no family-specific
// launch or exit-labelling code. One dependency-free source, two compilers: FXC (cs_5_0,
// D3D11, OdeD3D11Kernel) and DXC (cs_6_0 -> SPIR-V, Vulkan, OdeVulkanKernel; this file is
// linked into Rendering.Vulkan as the black hole source is).
//
// Resumable (#2049 part 2, TDR safety): a dispatch integrates each item for at most StepBudget
// attempts, then saves its trajectory (y, h, t, steps, attempts, channels) to the State buffer
// and counts itself in Running; the host dispatches again until Running stays zero. A banded
// dispatch alone bounds how many threads run, not how long one thread runs, and a single long
// trajectory in fp64 on a GPU with slow doubles outran the Windows GPU timeout (device lost,
// process crash). The FSAL derivative k1 is recomputed from y on resume — the same value the
// uninterrupted loop carries (k7 = f(yn) and y = yn) — so a resumed trajectory is bit-identical
// to one traced in a single dispatch.
//
// Shader-model limits (as BlackHoleKernelSource, #1972): cs_5_0 doubles have add / mul /
// compare but no divide, sqrt or pow, so RCP and SQRT refine a float seed by Newton's method
// in double, and the controller's err^(-1/5) starts from a float pow refined by two Newton
// steps in double (PowM02; an error below 1e-30 counts as 1e-30, #2349: below ~1e-38 the float seed
// was infinite and the next step not a number, while either value gives the largest growth, x5). They
// agree with IEEE division / square root / Math.Pow to the last unit or two, so trajectories match the
// CPU except where chaos amplifies an ulp (basin boundaries), which the tests and the probe bound.
//
// #2163 (Physics DSL P4): FAM_STAGE_LOOP, the same integrator with one call site per family
// function. FXC inlines every call, and a family built on the software double library (a sine is
// ~800 instructions, an exp ~430) inlined at the eight derivative sites of the unrolled step
// compiled for minutes. With FAM_STAGE_LOOP the seven derivatives of a step run in one [loop] over
// the stages (the Dormand-Prince rows read from an immediate table as exact bits; a zero
// coefficient is skipped, as the C# has no such term, and stage 0 is k1, evaluated only when the
// FSAL value is not at hand), the step cap is read once per attempt (the first step's min with the
// initial step is the same clamp) and the controller's power once per step. Each stage sums its
// terms in the C#'s order; the compilers fuse multiply-adds differently in the two shapes, so the
// result is not bit for bit the unrolled loop's, but it takes the same steps to the same states
// (S2163SoftDoubleFamiliesTests). Two options exist only in this form:
//   • FAM_FULL_RANGE (Mixmaster, whose velocities leave the float range): in double the error ratio
//     and the step factor use R_div and SD_Pow (Math's / and Math.Pow), not the float-seeded RCP
//     and PowM02;
//   • FAM_SEGMENT (Mixmaster: a constraint projection every 32 accepted steps, MixmasterScene.Trace)
//     with FAM_SEG_CH (the first of three channels holding the segment's accepted steps, attempts and
//     λ as REALs, so a resumed pass carries them) and void FamProject(inout REAL y[DIM]): each
//     segment runs as one CPU ScatteringIntegrator.Trace call does, with its own attempt cap
//     (8 x FAM_SEGMENT) and collapsed-step test (against the segment's λ); at its end the state is
//     projected, the next first step is the segment's mean step (at least 1e-12) and k1 is
//     re-evaluated; a segment with no accepted step ends the trajectory.
// Families without FAM_STAGE_LOOP compile to the same kernel as before.
//
// #2249 (Physics DSL P6 on the GPU): three more options, used by the user systems with attractor
// rules, 'section every' or a discrete map (Engine/Scattering/UserSystemGpu.cs):
//   • FAM_CHECK_STATE: the outcome test keeps state between steps. The family supplies
//     int FamCheck(REAL y[DIM], inout REAL t, inout REAL ch[NCH], out int body) instead of FamClassify;
//     its state lives in channels, which a resumed pass carries, and it may move t (a section sets t to
//     exactly k T, as the C# does);
//   • FAM_MAXSTEP_CH: the step cap reads the channels too (the time of the next section):
//     REAL FamMaxStepCh(REAL y[DIM], REAL t, REAL ch[NCH]) instead of FamMaxStep / FamMaxStepT;
//   • FAM_MAP: no integrator. void FamMap(REAL y[DIM], REAL t, out REAL yn[DIM]) gives the next state
//     from the old one (every line from the old state) with t the iteration number; one iteration is
//     one step of the budget, and the outcome test runs after each. MaxSteps is the iteration count.
// Families that define none of them compile to the same kernel as before.
//
// #2149 — FAM_TANGENT: the variational equations beside the orbit, for the chaos indicators (the twin of
// Engine/Scattering/ChaosIndicators.cs, whose header has the definitions and their sources). The family
// supplies
//   void FamTangent(REAL y[DIM], REAL v[DIM], out REAL dv[DIM]);     dv/dt = J(y) v (a map: void
//                                              FamTangentMap(y, t, v, out dv), the next tangent)
//   void FamTangentInit(REAL y[DIM], out REAL v[DIM]);               the first vector, of length 1
// and, with FAM_SEGMENT, void FamTangentProject(REAL y[DIM], inout REAL v[DIM]), called at the launch and at
// every FamProject. v goes through the
// same stages as y but not through the error test, is rescaled to length 1 after every accepted step
// (with its derivative), and TAN_N accumulators (ln|v|, its maximum, the integrals of ln|v| and of Y,
// the time covered) are carried between passes and written after the channels: Out gets ln|v|, the
// maximum, the integral of Y and the time. It needs FAM_STAGE_LOOP (or FAM_MAP), which keeps each family
// function at one call site. Families without it compile to the same kernel as before.
//
// #2263 — FAM_DESCRIPTOR: a Lagrangian descriptor beside the orbit, the twin of
// Engine/Scattering/LagrangianDescriptor.cs, whose header has the definitions, their sources and the limits of
// what it shows. 1 = arc length, 2 = p-norm. FAM_DESC_N = the state variables that count, FAM_DESC_FP = the
// family constant that holds the window, followed by the p and the direction (1, or -1 for a launch's past:
// the rates change sign, the family's rules read a time that runs backward, and the trace ends with the
// window). One REAL is carried between passes and written last. The velocities and their powers are worked
// out in single precision in both builds: what a step adds is good to seven digits, far below a colour.
// A last step counts up to where it met the exit rule, found by bisection on the interpolated orbit; that and the
// outcome test share one loop, so the family's rules keep their one call site.
// It needs FAM_STAGE_LOOP or FAM_MAP; a map has no past. Families without it compile to the same kernel as before.
//
// #2235 — FAM_FIXED: a fixed-step method instead of the adaptive pair (the twin of
// Engine/Scattering/FixedStepIntegrator.cs, whose header has the methods and their sources). The family supplies
//   bool FamStep(REAL y[DIM], REAL t, REAL h, out REAL yn[DIM]);     one whole step; false = no usable result
// and its step cap is the step itself (or the shorter rest to where it must land). There is no first stage to carry
// and no error test; FAM_TANGENT and FAM_DESCRIPTOR do not go with it.
//
// #2163: the double build also carries the software double library (SoftDoubleSource: FDLIBM
// ports of exp / log / pow / sin / cos / atan / atan2, plus tan, asin, acos, sqrt, a corrected
// divide, floor / ceil / trunc). A family calls them through R_sin, R_cos, R_tan, R_exp, R_log,
// R_atan, R_atan2, R_asin, R_acos, R_pow, R_sqrt, R_div, R_floor, R_ceil and R_trunc, which are
// the HLSL intrinsics in the float build, so one family text serves both precisions. Never write
// a bare `/`, an intrinsic transcendental or an int <-> double cast on a REAL: cs_5_0 has none of
// them for doubles (they are D3D11.1's optional extended-double instructions).
//
// Buffers: b0 = integers (item count, first pass, step budget, the step cap, strides),
// t0 = launch states (REAL, DIM per item, chunk-local), t1 = parameters (REAL: rtol, atol,
// initial step, then the family's FP(0..)), u0 = outcomes (uint words per item: fate |
// (body + 1) << 4, steps, then REALs t, y[DIM], ch[NCH]; two words per double; #2149: then TAN_OUT
// chaos values), u1 = the resumable state (uint words per item: status, steps, attempts, then REALs h,
// t, y[DIM], ch[NCH]; #2149: then v[DIM] and the TAN_N accumulators; #2350: then the first stage k1[DIM], with the
// tangent's), u2 = the Running counter (one uint).
//
// #2350 — a trajectory gives the same bits wherever the passes interrupt it. A resumed pass used to work
// k1 out again from the saved y, which is the same number as the last stage it stands for only on paper: the
// compilers and drivers may contract a*b + c inside f, and f(yn) next to the sums that make yn is not
// compiled like f(y) at the start of a pass. A last bit there moved launches near a basin boundary, and
// the step budget follows measured times, so two frames of one view differed (fp32 and fp64, on both
// routes). k1 is now saved with the rest; a stage-loop family also saves whether it has one (bit 31 of
// the attempts), since a segment restart asks for a new one. --odegpuprobe passes checks it.

using System.Globalization;

namespace FracturingFog.Rendering;

public static class OdeKernelSource
{
    public const string Entry = "OdeTrace";
    public const int GroupSize = 64;
    /// <summary>#2045 — the largest band one dispatch may trace (65,535 groups).</summary>
    public const int MaxBandPixels = 65535 * GroupSize;
    /// <summary>Parameters before the family's: rtol, atol, initial step.</summary>
    public const int HeadParams = 3;

    /// <summary>#2149 — chaos values per item (after the channels), and the accumulators a pass carries.</summary>
    public const int ChaosOutputs = 4, ChaosAccumulators = 5;

    /// <summary>Output words per item (<paramref name="tangent"/>: with the chaos values, #2149;
    /// <paramref name="descriptor"/>: with a Lagrangian descriptor, #2263).</summary>
    public static int Stride(int dim, int channels, bool dbl, bool tangent = false, bool descriptor = false)
        => 2 + (1 + dim + System.Math.Max(1, channels) + (tangent ? ChaosOutputs : 0) + (descriptor ? 1 : 0)) * (dbl ? 2 : 1);

    /// <summary>Resumable-state words per item.</summary>
    public static int StateStride(int dim, int channels, bool dbl, bool tangent = false, bool descriptor = false)
        => 3 + (2 + dim + System.Math.Max(1, channels) + (tangent ? dim + ChaosAccumulators : 0) + (tangent ? 2 : 1) * dim + (descriptor ? 1 : 0)) * (dbl ? 2 : 1);

    /// <summary>A REAL literal (double with the L suffix, or float).</summary>
    public static string Lit(double v, bool dbl)
    {
        if (dbl)
        {
            string s = v.ToString("R", CultureInfo.InvariantCulture).Replace("E", "e");
            return s + (s.Contains('.') || s.Contains('e') ? "L" : ".0L");
        }
        string f = ((float)v).ToString("R", CultureInfo.InvariantCulture).Replace("E", "e");
        return f + (f.Contains('.') || f.Contains('e') ? "f" : ".0f");
    }

    /// <summary>#2163 — the Dormand-Prince rows of stages 0-6 (stage 0 = k1, all zero; stage 6 = the
    /// 5th-order weights), six coefficients each, as the bits of the same doubles the CPU core uses
    /// (two uints per double, low word first; the float's bits in float).</summary>
    public static string Tableau(bool dbl)
    {
        double[] a =
        {
            0, 0, 0, 0, 0, 0,
            1.0 / 5.0, 0, 0, 0, 0, 0,
            3.0 / 40.0, 9.0 / 40.0, 0, 0, 0, 0,
            44.0 / 45.0, -56.0 / 15.0, 32.0 / 9.0, 0, 0, 0,
            19372.0 / 6561.0, -25360.0 / 2187.0, 64448.0 / 6561.0, -212.0 / 729.0, 0, 0,
            9017.0 / 3168.0, -355.0 / 33.0, 46732.0 / 5247.0, 49.0 / 176.0, -5103.0 / 18656.0, 0,
            35.0 / 384.0, 0, 500.0 / 1113.0, 125.0 / 192.0, -2187.0 / 6784.0, 11.0 / 84.0,
        };
        var words = new System.Collections.Generic.List<string>();
        foreach (double v in a)
        {
            if (dbl)
            {
                ulong b = (ulong)System.BitConverter.DoubleToInt64Bits(v);
                words.Add($"0x{(uint)b:X8}u");
                words.Add($"0x{(uint)(b >> 32):X8}u");
            }
            else words.Add($"0x{System.BitConverter.SingleToUInt32Bits((float)v):X8}u");
        }
        return string.Join(", ", words);
    }

    /// <summary>The kernel source for a family (<paramref name="familyHlsl"/>, written with REAL,
    /// DIM, NCH, FP(i), RL(literal) and the helpers RCP / SQRT) at <paramref name="dim"/> state variables and
    /// <paramref name="channels"/> channels, in double (<paramref name="dbl"/>) or float.</summary>
    public static string Build(string familyHlsl, int dim, int channels, bool dbl)
    {
        string c(double v) => Lit(v, dbl);
        int nch = System.Math.Max(1, channels);
        return $$"""
#define REAL {{(dbl ? "double" : "float")}}
#define DBL {{(dbl ? 1 : 0)}}
#define DIM {{dim}}
#define NCH {{nch}}
#define RW {{(dbl ? 2 : 1)}}

cbuffer OdeInts : register(b0)
{
    uint Count; uint FirstPass; uint StepBudget; uint MaxSteps;
    uint Stride; uint StateStride; uint FiniteZero; uint Pad1;   // FiniteZero: always 0 (GpuFiniteSource)
};

StructuredBuffer<REAL> Launch : register(t0);
StructuredBuffer<REAL> P : register(t1);
RWStructuredBuffer<uint> Out : register(u0);
RWStructuredBuffer<uint> State : register(u1);
RWStructuredBuffer<uint> Running : register(u2);

#define FP(i) P[{{HeadParams}} + (i)]
// A REAL literal at full precision: RL(0.1) is 0.1L in double (a bare 0.1 is a float literal).
#if DBL
#define RL(x) x##L
#else
#define RL(x) x##f
#endif

#if DBL
REAL RCP(REAL a) { REAL x = (REAL)(1.0f / (float)a); x = x * (2.0L - a * x); x = x * (2.0L - a * x); return x; }
REAL PowM02(REAL e)
{
    e = max(e, 1e-30L);   // #2349
    REAL y = (REAL)pow((float)e, -0.2f);
    [unroll] for (int i = 0; i < 2; i++) { REAL y2 = y * y; y = 0.8L * y + 0.2L * RCP(y2 * y2 * e); }
    return y;
}
REAL SQRT(REAL a)
{
    if (!(a > 0.0L)) return 0.0L;
    REAL y = (REAL)rsqrt((float)a);
    y = y * (1.5L - 0.5L * a * y * y);
    y = y * (1.5L - 0.5L * a * y * y);
    y = y * (1.5L - 0.5L * a * y * y);
    REAL s = a * y;
    return s + 0.5L * (a - s * s) * y;
}
{{SoftDoubleSource.Hlsl}}
#define R_sin(a) SD_Sin(a)
#define R_cos(a) SD_Cos(a)
#define R_sincos(a, s, c) SD_SinCos(a, s, c)
#define R_tan(a) SD_Tan(a)
#define R_exp(a) SD_Exp(a)
#define R_log(a) SD_Log(a)
#define R_atan(a) SD_Atan(a)
#define R_atan2(a, b) SD_Atan2(a, b)
#define R_asin(a) SD_Asin(a)
#define R_acos(a) SD_Acos(a)
#define R_pow(a, b) SD_Pow(a, b)
#define R_sqrt(a) SD_Sqrt(a)
#define R_div(a, b) SD_Div(a, b)
#define R_floor(a) SD_Floor(a)
#define R_ceil(a) SD_Ceil(a)
#define R_trunc(a) SD_Trunc(a)
#else
REAL RCP(REAL a) { return 1.0f / a; }
REAL PowM02(REAL e) { return pow(max(e, 1e-30f), -0.2f); }
REAL SQRT(REAL a) { return sqrt(a); }
#define R_sin(a) sin(a)
#define R_cos(a) cos(a)
#define R_sincos(a, s, c) sincos(a, s, c)
#define R_tan(a) tan(a)
#define R_exp(a) exp(a)
#define R_log(a) log(a)
#define R_atan(a) atan(a)
#define R_atan2(a, b) atan2(a, b)
#define R_asin(a) asin(a)
#define R_acos(a) acos(a)
#define R_pow(a, b) pow(a, b)
#define R_sqrt(a) sqrt(a)
#define R_div(a, b) ((a) / (b))
#define R_floor(a) floor(a)
#define R_ceil(a) ceil(a)
#define R_trunc(a) trunc(a)
#endif

// Finite (GpuFiniteSource). v - v == 0 is the IEEE test, but the compilers and drivers need not keep NaN
// and infinity through arithmetic (see SD_Signed) and folded it to true (#2163: Mixmaster stages whose
// scale factor overflowed turned the state to NaN, and the trace ran on to its step budget, where the C#
// rejects the step and shrinks it). The plain exponent-bit test that replaced it still folded in fp32
// (#2280), so the bits now pass through the always-zero cbuffer word FiniteZero.
{{GpuFiniteSource.Hlsl}}

{{familyHlsl}}

#ifdef FAM_TANGENT
#if !defined(FAM_STAGE_LOOP) && !defined(FAM_MAP)
#error FAM_TANGENT needs FAM_STAGE_LOOP or FAM_MAP
#endif
#define TAN_N {{ChaosAccumulators}}
// The accumulators: 0 = L = ln(|v| / |v0|), 1 = its maximum, 2 = the integral of L, 3 = the integral of
// Y (a map: the sum of Y), 4 = the time covered; a map keeps Y itself in 2.
// 1 / a over the whole range of a double (|v|^2 after a step may leave the float range, which RCP needs).
#if DBL
#define TAN_RCP(a) SD_Rcp(a)
#else
#define TAN_RCP(a) RCP(a)
#endif
REAL TanDot(REAL a[DIM], REAL b[DIM])
{
    REAL s = {{c(0)}};
    [unroll] for (int i = 0; i < DIM; i++) s += a[i] * b[i];
    return s;
}
// ChaosTrace.Step: v0 (derivative d0) to v1 (derivative d1) over h; returns the factor that brings v1 to
// length 1, or 0 when the vector vanished or is not finite (the values then stay as they are).
REAL TanStep(REAL v0[DIM], REAL d0[DIM], REAL v1[DIM], REAL d1[DIM], REAL h, inout REAL q[TAN_N])
{
    REAL n0 = TanDot(v0, v0), n1 = TanDot(v1, v1), p1 = TanDot(v1, d1);
    if (!(n0 > {{c(0)}}) || !(n1 > {{c(0)}}) || !Finite(n1) || !Finite(p1)) return {{c(0)}};
    REAL i0 = TAN_RCP(n0), i1 = TAN_RCP(n1);
    REAL s0 = TanDot(v0, d0) * i0, s1 = p1 * i1;
    REAL l0 = q[0], l1 = l0 + RL(0.5) * R_log(n1 * i0);
    REAL t0 = q[4], t1 = t0 + h, u1 = TAN_RCP(t1);
    REAL y0 = {{c(0)}}, r0 = s0;
    if (t0 > {{c(0)}})
    {
        REAL u0 = TAN_RCP(t0);
        y0 = RL(2.0) * (l0 - q[2] * u0);
        r0 = RL(2.0) * s0 - y0 * u0;
    }
    q[2] += h * (RL(0.5) * (l0 + l1) + h * (s0 - s1) * {{c(1.0 / 12.0)}});
    REAL y1 = RL(2.0) * (l1 - q[2] * u1), r1 = RL(2.0) * s1 - y1 * u1;
    q[3] += h * (RL(0.5) * (y0 + y1) + h * (r0 - r1) * {{c(1.0 / 12.0)}});
    q[0] = l1;
    q[1] = max(q[1], l1);
    q[4] = t1;
    return R_sqrt(i1);
}
// ChaosTrace.MapStep: v0 to v1 in one iteration.
REAL TanMapStep(REAL v0[DIM], REAL v1[DIM], inout REAL q[TAN_N])
{
    REAL n0 = TanDot(v0, v0), n1 = TanDot(v1, v1);
    if (!(n0 > {{c(0)}}) || !(n1 > {{c(0)}}) || !Finite(n1)) return {{c(0)}};
    REAL g = RL(0.5) * R_log(n1 * TAN_RCP(n0)), j = q[4] + {{c(1)}};
    q[0] += g;
    q[1] = max(q[1], q[0]);
    q[2] = (j - {{c(1)}}) * TAN_RCP(j) * q[2] + RL(2.0) * g;
    q[3] += q[2];
    q[4] = j;
    return TAN_RCP(R_sqrt(n1));
}
#endif

#ifdef FAM_DESCRIPTOR
#if !defined(FAM_STAGE_LOOP) && !defined(FAM_MAP)
#error FAM_DESCRIPTOR needs FAM_STAGE_LOOP or FAM_MAP
#endif
#define DESC_WINDOW FP(FAM_DESC_FP)
#define DESC_POWER FP(FAM_DESC_FP + 1)
#define DESC_DIR FP(FAM_DESC_FP + 2)
#define DESC_MAX {{c(1e12)}}
REAL DescAdd(REAL sum, float mean, REAL h)
{
    REAL add = (REAL)mean * h;
    return Finite(add) ? min(sum + add, DESC_MAX) : sum;
}
// LagrangianDescriptor.Step: from y0 (rates d0) to y1 (rates d1) over h, begun at t0, up to the share met; the new sum.
REAL DescStep(REAL y0[DIM], REAL d0[DIM], REAL y1[DIM], REAL d1[DIM], REAL h, REAL t0, REAL met, REAL sum)
{
    REAL rest = DESC_WINDOW - t0;
    if (!(rest > {{c(0)}})) return sum;
    REAL inv = RCP(h);
    float part = min((float)met, rest < h ? (float)(rest * inv) : 1.0f);
    float m[FAM_DESC_N], a[FAM_DESC_N], b[FAM_DESC_N];
    [unroll] for (int i = 0; i < FAM_DESC_N; i++) { m[i] = 6.0f * (float)((y1[i] - y0[i]) * inv); a[i] = (float)d0[i]; b[i] = (float)d1[i]; }
    float s = 0.0f;
#if FAM_DESCRIPTOR == 1
    [loop] for (int g = 0; g < 3; g++)   // Gauss-Legendre
    {
        float q = part * (g == 0 ? 0.11270167f : g == 1 ? 0.5f : 0.88729833f), r = 1.0f - q;
        float u[FAM_DESC_N], big = 0.0f, d = 0.0f;
        [unroll] for (int i = 0; i < FAM_DESC_N; i++) { u[i] = m[i] * q * r + a[i] * r * (1.0f - 3.0f * q) + b[i] * q * (3.0f * q - 2.0f); big = max(big, abs(u[i])); }
        float scale = big > 0.0f ? 1.0f / big : 0.0f;   // squares stay inside the float range
        [unroll] for (int j = 0; j < FAM_DESC_N; j++) d += (u[j] * scale) * (u[j] * scale);
        s += (g == 1 ? 0.44444444f : 0.27777778f) * big * sqrt(d);
    }
#else
    float p = (float)DESC_POWER;
    float u0[FAM_DESC_N], f0[FAM_DESC_N];
    [loop] for (int g = 0; g < 5; g++)   // the cuts of a step in four
    {
        float q = part * 0.25f * (float)g, r = 1.0f - q;
        [unroll] for (int i = 0; i < FAM_DESC_N; i++)
        {
            float u = m[i] * q * r + a[i] * r * (1.0f - 3.0f * q) + b[i] * q * (3.0f * q - 2.0f);
            float f = u * pow(abs(u), p), du = g == 0 ? 0.0f : u - u0[i], big = g == 0 ? 0.0f : max(abs(u), abs(u0[i]));
            if (g > 0) s += 0.25f * (abs(du) > 1e-2f * big ? (f - f0[i]) / ((p + 1.0f) * du) : pow(abs(0.5f * (u + u0[i])), p));
            u0[i] = u; f0[i] = f;
        }
    }
#endif
    return DescAdd(sum, s * part, h);
}
// LagrangianDescriptor.MapStep: one iteration.
REAL DescMapStep(REAL y0[DIM], REAL y1[DIM], REAL t0, REAL sum)
{
    if (!(t0 + {{c(1)}} <= DESC_WINDOW)) return sum;
    float s = 0.0f;
#if FAM_DESCRIPTOR == 1
    float u[FAM_DESC_N], big = 0.0f, d = 0.0f;
    [unroll] for (int i = 0; i < FAM_DESC_N; i++) { u[i] = (float)(y1[i] - y0[i]); big = max(big, abs(u[i])); }
    float scale = big > 0.0f ? 1.0f / big : 0.0f;
    [unroll] for (int j = 0; j < FAM_DESC_N; j++) d += (u[j] * scale) * (u[j] * scale);
    s = big * sqrt(d);
#else
    [unroll] for (int i = 0; i < FAM_DESC_N; i++) s += pow(abs((float)(y1[i] - y0[i])), (float)DESC_POWER);
#endif
    return DescAdd(sum, s, {{c(1)}});
}
#define FAM_TIME(tt) (DESC_DIR * (tt))
#else
#define FAM_TIME(tt) tt
#endif

#ifdef FAM_MAXSTEP_CH
#define FAM_HMAX(yy, tt) FamMaxStepCh(yy, tt, ch)
#elif defined(FAM_MAXSTEP_T)
#define FAM_HMAX(yy, tt) FamMaxStepT(yy, tt)
#else
#define FAM_HMAX(yy, tt) FamMaxStep(yy)
#endif
#ifdef FAM_CHECK_STATE
#define FAM_CHECK(yy, tt, cc, bb) FamCheck(yy, tt, cc, bb)
#else
#define FAM_CHECK(yy, tt, cc, bb) FamClassify(yy, FAM_TIME(tt), cc, bb)
#endif

#if defined(FAM_FIXED) && (defined(FAM_TANGENT) || defined(FAM_DESCRIPTOR) || defined(FAM_STAGE_LOOP) || defined(FAM_MAP))
#error FAM_FIXED stands alone
#endif
#ifdef FAM_STAGE_LOOP
// #2163 — the Dormand-Prince rows of stages 0-6 (row 6 = the 5th-order weights, so stage 6 is f(yn)),
// six coefficients each, as exact bits.
static const uint DP_A_BITS[{{(dbl ? 84 : 42)}}] = { {{Tableau(dbl)}} };
REAL DpA(int st, int j)
{
#if DBL
    int o = 2 * (st * 6 + j);
    return asdouble(DP_A_BITS[o], DP_A_BITS[o + 1]);
#else
    return asfloat(DP_A_BITS[st * 6 + j]);
#endif
}
#if DBL && defined(FAM_FULL_RANGE)
#define ERR_RATIO(e, sc) R_div(abs(e), sc)
#define STEP_POW(err) SD_Pow(err, -RL(0.2))
#else
#define ERR_RATIO(e, sc) (abs(e) * RCP(sc))
#define STEP_POW(err) PowM02(err)
#endif
#else
#ifdef FAM_SEGMENT
#error FAM_SEGMENT needs FAM_STAGE_LOOP
#endif
#endif

void Put(RWStructuredBuffer<uint> buf, uint o, REAL v)
{
#if DBL
    uint lo, hi;
    asuint(v, lo, hi);
    buf[o] = lo;
    buf[o + 1] = hi;
#else
    buf[o] = asuint(v);
#endif
}

REAL Get(RWStructuredBuffer<uint> buf, uint o)
{
#if DBL
    return asdouble(buf[o], buf[o + 1]);
#else
    return asfloat(buf[o]);
#endif
}

[numthreads({{GroupSize}}, 1, 1)]
void {{Entry}}(uint3 dt : SV_DispatchThreadID)
{
    uint item = dt.x;
    if (item >= Count) return;

    const REAL A21 = {{c(1.0 / 5.0)}};
    const REAL A31 = {{c(3.0 / 40.0)}}, A32 = {{c(9.0 / 40.0)}};
    const REAL A41 = {{c(44.0 / 45.0)}}, A42 = {{c(-56.0 / 15.0)}}, A43 = {{c(32.0 / 9.0)}};
    const REAL A51 = {{c(19372.0 / 6561.0)}}, A52 = {{c(-25360.0 / 2187.0)}}, A53 = {{c(64448.0 / 6561.0)}}, A54 = {{c(-212.0 / 729.0)}};
    const REAL A61 = {{c(9017.0 / 3168.0)}}, A62 = {{c(-355.0 / 33.0)}}, A63 = {{c(46732.0 / 5247.0)}}, A64 = {{c(49.0 / 176.0)}}, A65 = {{c(-5103.0 / 18656.0)}};
    const REAL B1 = {{c(35.0 / 384.0)}}, B3 = {{c(500.0 / 1113.0)}}, B4 = {{c(125.0 / 192.0)}}, B5 = {{c(-2187.0 / 6784.0)}}, B6 = {{c(11.0 / 84.0)}};
    const REAL E1 = {{c(71.0 / 57600.0)}}, E3 = {{c(-71.0 / 16695.0)}}, E4 = {{c(71.0 / 1920.0)}};
    const REAL E5 = {{c(-17253.0 / 339200.0)}}, E6 = {{c(22.0 / 525.0)}}, E7 = {{c(-1.0 / 40.0)}};

    REAL y[DIM], k1[DIM], k2[DIM], k3[DIM], k4[DIM], k5[DIM], k6[DIM], k7[DIM], tmp[DIM], yn[DIM];
    REAL ch[NCH];
#ifdef FAM_TANGENT
    REAL v[DIM], q[TAN_N];
#endif
#ifdef FAM_DESCRIPTOR
    REAL desc = {{c(0)}};
#endif
    REAL rtol = P[0] > {{c(0)}} ? P[0] : {{c(1e-9)}};
    REAL atol = P[1] > {{c(0)}} ? P[1] : {{c(1e-12)}};
    int maxSteps = max(1, (int)MaxSteps);
    int attemptCap = maxSteps * 8;
    uint so = item * StateStride;
    REAL h, t;
    int steps, attempts;
    // #2350: where k1 (and the tangent's) sits in the state.
#ifdef FAM_TANGENT
    uint sk = so + 3 + RW * (2 + DIM + NCH + DIM + TAN_N);
#else
    uint sk = so + 3 + RW * (2 + DIM + NCH);
#endif
#ifdef FAM_DESCRIPTOR
    uint sd = so + StateStride - RW;   // the last REAL
#endif
#if defined(FAM_STAGE_LOOP) && !defined(FAM_MAP)
    REAL ks[7][DIM];        // ks[0] = k1 ... ks[6] = k7 = f(yn)
    bool haveK1 = false;    // the FSAL k1 is at hand (false at the launch and after a segment restart)
#ifdef FAM_TANGENT
    REAL kv[7][DIM], tv[DIM];   // the tangent's stages, and its stage state (after stage 6: the new v)
#endif
#endif
    if (FirstPass != 0)
    {
        [unroll] for (int i = 0; i < DIM; i++) y[i] = Launch[item * DIM + i];
        [unroll] for (int j = 0; j < NCH; j++) ch[j] = {{c(0)}};
        FamInit(y, ch);
        t = {{c(0)}};
#ifdef FAM_TANGENT
        FamTangentInit(y, v);
        [unroll] for (int m = 0; m < TAN_N; m++) q[m] = {{c(0)}};
#endif
#if defined(FAM_MAP) || defined(FAM_FIXED)
        h = {{c(0)}};   // no step size to carry
#elif defined(FAM_STAGE_LOOP)
        h = P[2] > {{c(0)}} ? P[2] : {{c(0.1)}};   // the loop clamps it to the step cap: min(initial, cap)
#else
        h = min(P[2] > {{c(0)}} ? P[2] : {{c(0.1)}}, FAM_HMAX(y, t));
        FamDeriv(y, k1);
#endif
        steps = 0; attempts = 0;
    }
    else
    {
        if (State[so] != 0) return;   // finished in an earlier pass
        steps = (int)State[so + 1]; attempts = (int)(State[so + 2] & 0x7FFFFFFFu);
#ifdef FAM_DESCRIPTOR
        desc = Get(State, sd);
#endif
        h = Get(State, so + 3);
        t = Get(State, so + 3 + RW);
        [unroll] for (int i = 0; i < DIM; i++) y[i] = Get(State, so + 3 + RW * (2 + i));
        [unroll] for (int j = 0; j < NCH; j++) ch[j] = Get(State, so + 3 + RW * (2 + DIM + j));
#ifdef FAM_TANGENT
        [unroll] for (int m = 0; m < DIM; m++) v[m] = Get(State, so + 3 + RW * (2 + DIM + NCH + m));
        [unroll] for (int r = 0; r < TAN_N; r++) q[r] = Get(State, so + 3 + RW * (2 + DIM + NCH + DIM + r));
#endif
#if defined(FAM_MAP) || defined(FAM_FIXED)
#elif defined(FAM_STAGE_LOOP)
        haveK1 = (State[so + 2] >> 31) != 0;
        [unroll] for (int e = 0; e < DIM; e++) ks[0][e] = Get(State, sk + RW * e);
#ifdef FAM_TANGENT
        [unroll] for (int g = 0; g < DIM; g++) kv[0][g] = Get(State, sk + RW * (DIM + g));
#endif
#else
        [unroll] for (int e = 0; e < DIM; e++) k1[e] = Get(State, sk + RW * e);
#endif
    }
    int fate = 3, body = -1;
    bool done = true;
    uint budget = max(1u, StepBudget);

#if defined(FAM_MAP)
    [loop] while (steps < maxSteps)
    {
        if (budget == 0) { done = false; break; }   // resume in the next pass
        budget--;
        FamMap(y, t, yn);
#ifdef FAM_TANGENT
        {
            REAL w[DIM];
            FamTangentMap(y, t, v, w);
            REAL g = TanMapStep(v, w, q);
            [unroll] for (int m = 0; m < DIM; m++) v[m] = g > {{c(0)}} ? w[m] * g : {{c(0)}};
        }
#endif
#ifdef FAM_DESCRIPTOR
        desc = DescMapStep(y, yn, t, desc);
#endif
        [unroll] for (int i = 0; i < DIM; i++) y[i] = yn[i];
        steps++;
        t += {{c(1)}};   // the iteration number: exact below 2^24 in float
        int b;
        int cl = FAM_CHECK(y, t, ch, b);
        if (cl != 0) { fate = cl; body = b; break; }
    }
#elif defined(FAM_FIXED)
    // Thousands of equal steps round t the same way each time, so the time is a compensated sum (Kahan 1965, Commun. ACM 8, 40): what a
    // sum lost goes into the next step. h carries it between passes.
    REAL lost = h;
    [loop] while (steps < maxSteps)
    {
        if (budget == 0) { done = false; break; }   // resume in the next pass
        budget--;
        h = FAM_HMAX(y, t);
        if (!(h > {{c(0)}}) || !Finite(h)) break;
        if (!FamStep(y, t, h, yn)) break;
        [unroll] for (int i = 0; i < DIM; i++) y[i] = yn[i];
        precise REAL dt = h + lost;
        precise REAL sum = t + dt;
        precise REAL kept = sum - t;
        precise REAL rest = dt - kept;   // #2398: precise too, or a driver may simplify it to 0 and leave a plain sum
        lost = rest;
        t = sum;
        steps++;
        FamObserve(y, h, ch);
        int b;
        int cl = FAM_CHECK(y, t, ch, b);
        if (cl != 0) { fate = cl; body = b; break; }
    }
    h = lost;
#elif defined(FAM_STAGE_LOOP)
#ifdef FAM_SEGMENT
    bool segEnd = false;
#ifdef FAM_TANGENT
    bool fixTangent = FirstPass != 0;
#endif
#endif
    [loop] while (steps < maxSteps && attempts < attemptCap)
    {
#ifdef FAM_SEGMENT
        if (ch[FAM_SEG_CH + 1] >= (REAL)(8 * FAM_SEGMENT)) segEnd = true;   // the segment's attempt cap
        if (segEnd)
        {
            if (!(ch[FAM_SEG_CH] > {{c(0)}})) break;   // a segment with no accepted step ends the trace
            FamProject(y);
#ifdef FAM_TANGENT
            fixTangent = true;
#endif
            h = max({{c(1e-12)}}, R_div(ch[FAM_SEG_CH + 2], ch[FAM_SEG_CH]));
            ch[FAM_SEG_CH] = {{c(0)}}; ch[FAM_SEG_CH + 1] = {{c(0)}}; ch[FAM_SEG_CH + 2] = {{c(0)}};
            haveK1 = false;
            segEnd = false;
        }
#ifdef FAM_TANGENT
        if (fixTangent) { FamTangentProject(y, v); fixTangent = false; }   // one call site: launch and segments
#endif
#endif
        if (budget == 0) { done = false; break; }   // resume in the next pass
        budget--;
#ifdef FAM_SEGMENT
        ch[FAM_SEG_CH + 1] += {{c(1)}};
#endif
        attempts++;
        REAL hMax = FAM_HMAX(y, FAM_TIME(t));
        if (h > hMax) h = hMax;
        if (!(h > {{c(0)}}) || !Finite(h))
        {
#ifdef FAM_SEGMENT
            segEnd = true;
            continue;
#else
            break;
#endif
        }

        [loop] for (int st = haveK1 ? 1 : 0; st < 7; st++)
        {
#ifdef FAM_TANGENT
            // Both sums in one loop, over one copy of the row: with a loop each FXC took three times as long.
            REAL aj[6];
            [unroll] for (int c = 0; c < 6; c++) aj[c] = DpA(st, c);
            [unroll] for (int i = 0; i < DIM; i++)
            {
                REAL acc = {{c(0)}}, acv = {{c(0)}};
                [unroll] for (int j = 0; j < 6; j++)
                    if (aj[j] != {{c(0)}}) { acc += aj[j] * ks[j][i]; acv += aj[j] * kv[j][i]; }
                tmp[i] = st == 0 ? y[i] : y[i] + h * acc;
                tv[i] = st == 0 ? v[i] : v[i] + h * acv;
            }
#else
            [unroll] for (int i = 0; i < DIM; i++)
            {
                REAL acc = {{c(0)}};
                [unroll] for (int j = 0; j < 6; j++)
                {
                    REAL a = DpA(st, j);
                    if (a != {{c(0)}}) acc += a * ks[j][i];
                }
                tmp[i] = st == 0 ? y[i] : y[i] + h * acc;
            }
#endif
            REAL kn[DIM];
            FamDeriv(tmp, kn);
#ifdef FAM_DESCRIPTOR
            [unroll] for (int i = 0; i < DIM; i++) ks[st][i] = DESC_DIR * kn[i];
#else
            [unroll] for (int i = 0; i < DIM; i++) ks[st][i] = kn[i];
#endif
#ifdef FAM_TANGENT
            FamTangent(tmp, tv, kn);
            [unroll] for (int m = 0; m < DIM; m++) kv[st][m] = kn[m];
#endif
        }
        haveK1 = true;

        REAL err = {{c(0)}};
        bool finite = true;
        [unroll] for (int i = 0; i < DIM; i++)
        {
            REAL e = h * (E1 * ks[0][i] + E3 * ks[2][i] + E4 * ks[3][i] + E5 * ks[4][i] + E6 * ks[5][i] + E7 * ks[6][i]);
            REAL sc = atol + rtol * max(abs(y[i]), abs(tmp[i]));
            REAL r = ERR_RATIO(e, sc);
            if (!Finite(r)) finite = false;
            else if (r > err) err = r;
        }
        REAL pw = STEP_POW(err);   // err^(-1/5), used only where the C# calls Math.Pow

        if (finite && err <= {{c(1)}})
        {
#ifdef FAM_DESCRIPTOR
            REAL y0[DIM], e0[DIM], e1[DIM], begun = t;
            [unroll] for (int e = 0; e < DIM; e++) { y0[e] = y[e]; e0[e] = ks[0][e]; e1[e] = ks[6][e]; }
#endif
            t += h;
            steps++;
#ifdef FAM_SEGMENT
            ch[FAM_SEG_CH] += {{c(1)}};
            ch[FAM_SEG_CH + 2] += h;
#endif
#ifdef FAM_TANGENT
            {
                REAL d0[DIM], d1[DIM];
                [unroll] for (int e = 0; e < DIM; e++) { d0[e] = kv[0][e]; d1[e] = kv[6][e]; }
                REAL g = TanStep(v, d0, tv, d1, h, q);
                [unroll] for (int m = 0; m < DIM; m++) { v[m] = g > {{c(0)}} ? tv[m] * g : {{c(0)}}; kv[0][m] = g > {{c(0)}} ? d1[m] * g : {{c(0)}}; }
            }
#endif
            [unroll] for (int i = 0; i < DIM; i++) { y[i] = tmp[i]; ks[0][i] = ks[6][i]; }
            FamObserve(y, h, ch);
#ifdef FAM_DESCRIPTOR
            int b = -1, cl = 0;
            REAL lo = {{c(0)}}, met = {{c(1)}}, at = {{c(1)}};
            [loop] for (int e = 0; e <= 16; e++)   // 0: the outcome test; then where the step met it
            {
                REAL ye[DIM], ce[NCH], te = t, r = {{c(1)}} - at;
                if (e > 0) te = t - r * h;
                [unroll] for (int i = 0; i < DIM; i++)
                    ye[i] = e == 0 ? y[i] : r * r * ({{c(1)}} + {{c(2)}} * at) * y0[i] + at * at * ({{c(3)}} - {{c(2)}} * at) * y[i] + h * at * r * (r * e0[i] - at * e1[i]);
                [unroll] for (int j = 0; j < NCH; j++) ce[j] = ch[j];
                int be;
                int f = FAM_CHECK(ye, te, ce, be);
                if (e == 0)
                {
                    cl = f; b = be; t = te;
                    [unroll] for (int m = 0; m < NCH; m++) ch[m] = ce[m];
                    if (cl == 0 || cl == 3) break;
                }
                else if (f != 0) met = at;
                else lo = at;
                at = RL(0.5) * (lo + met);
            }
            desc = DescStep(y0, e0, y, e1, h, begun, met, desc);
#else
            int b;
            int cl = FAM_CHECK(y, t, ch, b);
#endif
            if (cl != 0) { fate = cl; body = b; break; }
#ifdef FAM_DESCRIPTOR
            if (DESC_DIR < {{c(0)}} && (t >= DESC_WINDOW || desc >= DESC_MAX)) break;   // the past ends with the window
#endif
            REAL f = err == {{c(0)}} ? {{c(5)}} : min({{c(5)}}, max({{c(0.2)}}, {{c(0.9)}} * pw));
            h *= f;
#ifdef FAM_SEGMENT
            if (ch[FAM_SEG_CH] >= (REAL)FAM_SEGMENT) segEnd = true;   // a full segment
#endif
        }
        else
        {
            REAL f = finite ? min({{c(1)}}, max({{c(0.2)}}, {{c(0.9)}} * pw)) : {{c(0.2)}};
            h *= f;
#ifdef FAM_SEGMENT
            if (h < {{c(1e-14)}} * max({{c(1)}}, ch[FAM_SEG_CH + 2])) segEnd = true;   // collapsed: the segment ends
#else
            if (h < {{c(1e-14)}} * max({{c(1)}}, t)) break;
#endif
        }
    }
#else
    [loop] while (steps < maxSteps && attempts < attemptCap)
    {
        if (budget == 0) { done = false; break; }   // resume in the next pass
        budget--;
        attempts++;
        REAL hMax = FAM_HMAX(y, t);
        if (h > hMax) h = hMax;
        if (!(h > {{c(0)}}) || !Finite(h)) break;

        [unroll] for (int i = 0; i < DIM; i++) tmp[i] = y[i] + h * (A21 * k1[i]);
        FamDeriv(tmp, k2);
        [unroll] for (int i = 0; i < DIM; i++) tmp[i] = y[i] + h * (A31 * k1[i] + A32 * k2[i]);
        FamDeriv(tmp, k3);
        [unroll] for (int i = 0; i < DIM; i++) tmp[i] = y[i] + h * (A41 * k1[i] + A42 * k2[i] + A43 * k3[i]);
        FamDeriv(tmp, k4);
        [unroll] for (int i = 0; i < DIM; i++) tmp[i] = y[i] + h * (A51 * k1[i] + A52 * k2[i] + A53 * k3[i] + A54 * k4[i]);
        FamDeriv(tmp, k5);
        [unroll] for (int i = 0; i < DIM; i++) tmp[i] = y[i] + h * (A61 * k1[i] + A62 * k2[i] + A63 * k3[i] + A64 * k4[i] + A65 * k5[i]);
        FamDeriv(tmp, k6);
        [unroll] for (int i = 0; i < DIM; i++) yn[i] = y[i] + h * (B1 * k1[i] + B3 * k3[i] + B4 * k4[i] + B5 * k5[i] + B6 * k6[i]);
        FamDeriv(yn, k7);

        REAL err = {{c(0)}};
        bool finite = true;
        [unroll] for (int i = 0; i < DIM; i++)
        {
            REAL e = h * (E1 * k1[i] + E3 * k3[i] + E4 * k4[i] + E5 * k5[i] + E6 * k6[i] + E7 * k7[i]);
            REAL sc = atol + rtol * max(abs(y[i]), abs(yn[i]));
            REAL r = abs(e) * RCP(sc);
            if (!Finite(r)) finite = false;
            else if (r > err) err = r;
        }

        if (finite && err <= {{c(1)}})
        {
            t += h;
            steps++;
            [unroll] for (int i = 0; i < DIM; i++) { y[i] = yn[i]; k1[i] = k7[i]; }
            FamObserve(y, h, ch);
            int b;
            int cl = FAM_CHECK(y, t, ch, b);
            if (cl != 0) { fate = cl; body = b; break; }   // body: the captor, or a family's own label
            REAL f = err == {{c(0)}} ? {{c(5)}} : min({{c(5)}}, max({{c(0.2)}}, {{c(0.9)}} * PowM02(err)));
            h *= f;
        }
        else
        {
            REAL f = finite ? min({{c(1)}}, max({{c(0.2)}}, {{c(0.9)}} * PowM02(err))) : {{c(0.2)}};
            h *= f;
            if (h < {{c(1e-14)}} * max({{c(1)}}, t)) break;
        }
    }
#endif

    if (!done)
    {
        State[so] = 0;
        State[so + 1] = (uint)steps; State[so + 2] = (uint)attempts;
#ifdef FAM_DESCRIPTOR
        Put(State, sd, desc);
#endif
        Put(State, so + 3, h);
        Put(State, so + 3 + RW, t);
        [unroll] for (int i = 0; i < DIM; i++) Put(State, so + 3 + RW * (2 + i), y[i]);
        [unroll] for (int j = 0; j < NCH; j++) Put(State, so + 3 + RW * (2 + DIM + j), ch[j]);
#ifdef FAM_TANGENT
        [unroll] for (int m = 0; m < DIM; m++) Put(State, so + 3 + RW * (2 + DIM + NCH + m), v[m]);
        [unroll] for (int r = 0; r < TAN_N; r++) Put(State, so + 3 + RW * (2 + DIM + NCH + DIM + r), q[r]);
#endif
#if defined(FAM_MAP) || defined(FAM_FIXED)
#elif defined(FAM_STAGE_LOOP)
        if (haveK1) State[so + 2] = (uint)attempts | 0x80000000u;
        [unroll] for (int e = 0; e < DIM; e++) Put(State, sk + RW * e, ks[0][e]);
#ifdef FAM_TANGENT
        [unroll] for (int g = 0; g < DIM; g++) Put(State, sk + RW * (DIM + g), kv[0][g]);
#endif
#else
        [unroll] for (int e = 0; e < DIM; e++) Put(State, sk + RW * e, k1[e]);
#endif
        InterlockedAdd(Running[0], 1u);
        return;
    }
    State[so] = 1;
    uint o = item * Stride;
    Out[o] = (uint)fate | ((uint)(body + 1) << 4);
    Out[o + 1] = (uint)steps;
    Put(Out, o + 2, t);
    [unroll] for (int i = 0; i < DIM; i++) Put(Out, o + 2 + RW * (1 + i), y[i]);
    [unroll] for (int j = 0; j < NCH; j++) Put(Out, o + 2 + RW * (1 + DIM + j), ch[j]);
#ifdef FAM_TANGENT
    Put(Out, o + 2 + RW * (1 + DIM + NCH), q[0]);
    Put(Out, o + 2 + RW * (2 + DIM + NCH), q[1]);
    Put(Out, o + 2 + RW * (3 + DIM + NCH), q[3]);
    Put(Out, o + 2 + RW * (4 + DIM + NCH), q[4]);
#endif
#ifdef FAM_DESCRIPTOR
    Put(Out, o + Stride - RW, desc);
#endif
}
""";
    }
}
