// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// GpuNanStepCheck.cs (#2280 ODE template, #2279 black-hole shadow kernel)
//
// The independent check that a GPU Dormand–Prince step whose stages hold NaN is rejected, as the
// C# integrator (ScatteringIntegrator.Trace) rejects it: an error ratio that is not finite shrinks
// the step by the factor 0.2 and the step is tried again. Compilers and drivers may treat float
// arithmetic as never producing NaN or infinity and fold a finiteness test to true; a NaN step
// then counts as accepted and the trace runs on to its step budget (#2163 found this in the ODE
// template's fp64 build, #2280 in its fp32 build on an RTX 5080).
//
// ODE template: a one-variable family whose rate is NaN past y = 1.5 (the NaN made from bits, so the
// family itself has no arithmetic to fold) and 1 below. Launched at y = 1 with h = 1 and one step
// allowed, the fourth stage passes 1.5, so the first try must be rejected and the second (h = 0.2)
// accepted: t = 0.2, y = 1.2. Only one component is NaN, so an error estimate that skips it reads 0
// and accepts the step: the failure the template showed.
//
// Black-hole kernel: one hole at the origin and a row of orthographic rays in its plane (z = 0), with
// zero absolute tolerance. Z and Pz stay exactly 0, so their error ratios are 0 x infinity = NaN from
// the first try, while the in-plane ratios are finite. The C# trace rejects each try until the step
// falls under its floor and stops after 0 steps, undecided. A kernel whose finiteness test is gone
// takes the error as max() of the six ratios, and HLSL max drops the NaN, so it accepts the step and
// traces on. (All ratios NaN would not tell: max(NaN, NaN) fails err <= 1 and shrinks the step by
// the same 0.2.) FXC and DXC both removed the kernel's old v - v == 0 test at compile time (#2279).
//
// S2280NanStepTests (Vulkan) and the probes (--odegpuprobe nanstep, --bhgpuprobe nanstep: D3D11
// hardware, WARP, Vulkan) run the same checks.

using System;
using System.Collections.Generic;

namespace FracturingFog.Calculators.Gpu;

public static class GpuNanStepCheck
{
    /// <summary>The family text: rate NaN past y = 1.5, 1 below; the trace ends after its first accepted step.</summary>
    public const string OdeFamilyHlsl = """
#if DBL
#define NAN_RATE asdouble(0x00000000u, 0x7ff80000u)
#else
#define NAN_RATE asfloat(0x7fc00000u)
#endif
void FamDeriv(REAL y[DIM], out REAL dy[DIM]) { dy[0] = y[0] > RL(1.5) ? NAN_RATE : RL(1.0); }
REAL FamMaxStep(REAL y[DIM]) { return RL(10.0); }
void FamInit(REAL y[DIM], inout REAL ch[NCH]) { }
void FamObserve(REAL y[DIM], REAL h, inout REAL ch[NCH]) { }
int FamClassify(REAL y[DIM], REAL t, REAL ch[NCH], out int body) { body = -1; if (t >= FP(0)) return 3; return 0; }
""";

    /// <summary>The family in the unrolled form or in the stage-loop form (FAM_STAGE_LOOP).</summary>
    public static OdeFamily OdeFamily(bool stageLoop) =>
        new(stageLoop ? "NanStepCheckLoop" : "NanStepCheckUnrolled", 1, 0, (stageLoop ? "#define FAM_STAGE_LOOP 1\n" : "") + OdeFamilyHlsl);

    /// <summary>One item launched at y = 1, h = 1, one step allowed.</summary>
    public static OdeJob OdeJob(bool stageLoop, bool single) => new()
    {
        Family = OdeFamily(stageLoop), FamilyParams = new[] { 100.0 }, RelTol = 1e-3, AbsTol = 1e-6,
        InitialStep = 1.0, MaxSteps = 1, Count = 1, Single = single,
        Launches = (first, n, dst) => dst[0] = 1.0,
    };

    /// <summary>Null when the result is the C#'s (rejected at h = 1, accepted at 0.2: t = 0.2, y = 1.2,
    /// within the build's precision); otherwise what went wrong.</summary>
    public static string? OdeVerdict(OdeResult r, bool single)
    {
        double tol = single ? 1e-6 : 1e-12;
        if (r.Steps[0] != 1) return $"{r.Steps[0]} steps (expected 1)";
        if (!double.IsFinite(r.Final[0])) return $"the NaN step was accepted (y {r.Final[0]})";
        if (Math.Abs(r.T[0] - 0.2) > tol || Math.Abs(r.Final[0] - 1.2) > tol)
            return $"t {r.T[0]:R}, y {r.Final[0]:R} (expected 0.2, 1.2)";
        return null;
    }

    /// <summary>The ODE check on one kernel: one line per precision and form (fp32 first, the live
    /// order; fp64 when the device has it), and how many failed. Null result lines mean the kernel
    /// failed to run (its LastError is in the line).</summary>
    public static (List<string> Lines, int Failures) CheckOde(IOdeTraceKernel k, System.Threading.CancellationToken ct = default)
    {
        var lines = new List<string>();
        int failures = 0;
        foreach (bool single in new[] { true, false })
        {
            if (!single && !k.SupportsDouble) { lines.Add("fp64: no fp64 on this device (skipped)"); continue; }
            foreach (bool loop in new[] { false, true })
            {
                string form = $"{(single ? "fp32" : "fp64")} {(loop ? "stage loop" : "unrolled")}";
                var r = k.Trace(OdeJob(loop, single), ct);
                if (r == null) { lines.Add($"{form}: FAIL: did not run ({k.LastError})"); failures++; continue; }
                string? bad = OdeVerdict(r, single);
                if (bad != null) failures++;
                lines.Add($"{form}: steps {r.Steps[0]}, t {r.T[0]:R}, y {r.Final[0]:R}{(bad == null ? "" : "  FAIL: " + bad)}");
            }
        }
        return (lines, failures);
    }

    /// <summary>Frame of the black-hole check: one row of rays, all in the hole's plane.</summary>
    public const int BlackHoleWidth = 16, BlackHoleHeight = 1;

    /// <summary>One unit-mass hole at the origin, an orthographic camera at x = -20 looking along +x with
    /// up = +z, one pixel row (plane v = 0, so every ray starts at z = 0 with no z momentum), absolute
    /// tolerance 0.</summary>
    public static BlackHoleGpuParams BlackHoleParams() => new()
    {
        Width = BlackHoleWidth, Height = BlackHoleHeight, CenterX = 0, CenterY = 0, Pitch = 0.5,
        HoleCount = 1, X0 = 0, Y0 = 0, Z0 = 0, M0 = 1, C0 = 0.25,
        Escape2 = 900,
        CamX = -20, CamY = 0, CamZ = 0, Fx = 1, Fy = 0, Fz = 0, Rx = 0, Ry = 1, Rz = 0, Ux = 0, Uy = 0, Uz = 1, Distance = 1,
        Pinhole = 0, RelTol = 1e-6, AbsTol = 0, InitialStep = 0.1, MaxSteps = 1000,
    };

    /// <summary>Null when every ray stopped after 0 steps, undecided (the C#'s outcome); otherwise how
    /// many rays took steps and the most steps any took.</summary>
    public static string? BlackHoleVerdict(BlackHoleShadowGpuCalculator.Outcomes o)
    {
        int n = BlackHoleWidth * BlackHoleHeight, stepped = 0, most = 0, decided = 0;
        for (int i = 0; i < n; i++)
        {
            if (o.Steps(i) > 0) stepped++;
            most = Math.Max(most, o.Steps(i));
            if (o.Gate(i) != -1) decided++;
        }
        if (stepped == 0 && decided == 0) return null;
        return $"{stepped} of {n} rays accepted a NaN step (most steps {most:N0}), {decided} decided";
    }
}
