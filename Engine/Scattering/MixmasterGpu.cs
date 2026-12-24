// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// MixmasterGpu.cs (#2163, Physics DSL P4; the family is #1946)
//
// The vacuum Bianchi IX ("Mixmaster") cosmology in Cornish & Levin's variables (MixmasterSystem: Phys.
// Rev. Lett. 78, 998, 1997; Phys. Rev. D 55, 7489, 1997) as an OdeFamily for the GPU ODE template
// (Rendering.D3D/OdeKernelSource): the equations in arc length, the step cap, the Kasner-epoch exit
// test and FF's constraint projection, term for term and in the same order of operations as the C#
// (MixmasterSystem, MixmasterScene.Project). Its exponentials, square roots and divisions kept it on
// the CPU under #2049; the double build takes them from the software double library (#2163,
// Rendering.D3D/SoftDoubleSource.cs, after Sun's FDLIBM 5.3) through R_exp, R_sqrt and R_div.
//
// The template's FAM_STAGE_LOOP form (#2163: one call site per family function, so the double
// kernel compiles quickly) with its two options, which carry what one plain trace did not have:
//  • FAM_SEGMENT: MixmasterScene.Trace runs the integrator in segments of 32 accepted steps and
//    restores H = 0 between them; the template does the same (its segment end, first step and
//    restarted k1 as one ScatteringIntegrator.Trace call does), with the segment's counters in
//    channels 0-2.
//  • FAM_FULL_RANGE: the velocities shrink by many orders of magnitude towards the singularity (the
//    CPU's absolute tolerance is 1e-300), past the float range the template's float-seeded reciprocal
//    and power need, so the error ratio and the step factor use R_div and SD_Pow (Math's / and
//    Math.Pow in the C#).
// Double only (OdeJobTemplate.DoubleOnly): the same range rules fp32 out, so a live frame keeps fp64
// and a device without fp64 traces on the CPU.
//
// State (ln a, ln b, ln c, (ln a)′, (ln b)′, (ln c)′). Constants: FP(0) u_exit, FP(1) the Kasner
// fraction, FP(2) the step ceiling, FP(3) the 1e-300 floor of the step cap and the exponent sum,
// FP(4) the arc-length cap (the system's constants, passed so the kernel uses the CPU's doubles).

using System;

using FracturingFog.Calculators.Gpu;

namespace FracturingFog.Scattering;

public static class MixmasterGpu
{
    public const int StateSize = 6;
    /// <summary>The template's segment counters (accepted steps, attempts, arc length).</summary>
    public const int Channels = 3;

    public static readonly OdeFamily Family = new("Mixmaster", StateSize, Channels, $$"""
#define FAM_STAGE_LOOP 1
#define FAM_SEGMENT {{MixmasterScene.SegmentSteps}}
#define FAM_SEG_CH 0
#define FAM_FULL_RANGE 1

// a^2, b^2, c^2 from the logs: one R_exp call site in a loop (FXC inlines each call; four functions
// need these, so twelve sites became four).
void MixSquares(REAL y[DIM], out REAL a2, out REAL b2, out REAL c2)
{
    REAL v[3] = { y[0], y[1], y[2] };
    REAL e[3];
    [loop] for (int i = 0; i < 3; i++) e[i] = R_exp(RL(2.0) * v[i]);
    a2 = e[0]; b2 = e[1]; c2 = e[2];
}

// (ln x)'' = 0.5 [(b^2 - c^2)^2 - a^4] cyclically (PRD eq. 2).
void MixForces(REAL y[DIM], out REAL fa, out REAL fb, out REAL fc)
{
    REAL a2, b2, c2;
    MixSquares(y, a2, b2, c2);
    fa = RL(0.5) * ((b2 - c2) * (b2 - c2) - a2 * a2);
    fb = RL(0.5) * ((c2 - a2) * (c2 - a2) - b2 * b2);
    fc = RL(0.5) * ((a2 - b2) * (a2 - b2) - c2 * c2);
}

// MixmasterSystem.Derivative: the equations in arc length.
void FamDeriv(REAL y[DIM], out REAL dy[DIM])
{
    REAL fa, fb, fc;
    MixForces(y, fa, fb, fc);
    REAL k = R_sqrt(y[3] * y[3] + y[4] * y[4] + y[5] * y[5]);
    REAL inv = k > RL(0.0) ? R_div(RL(1.0), k) : RL(0.0);
    dy[0] = y[3] * inv; dy[1] = y[4] * inv; dy[2] = y[5] * inv;
    dy[3] = fa * inv; dy[4] = fb * inv; dy[5] = fc * inv;
}

// MixmasterSystem.MaxStep: a tenth of |x'|^2 / |x''|, clamped.
REAL FamMaxStep(REAL y[DIM])
{
    REAL fa, fb, fc;
    MixForces(y, fa, fb, fc);
    REAL f = R_sqrt(fa * fa + fb * fb + fc * fc);
    REAL k = R_sqrt(y[3] * y[3] + y[4] * y[4] + y[5] * y[5]);
    if (!Finite(f)) return RL(1e-9);
    return min(FP(2), max(RL(1e-9), R_div(RL(0.1) * k * k, max(FP(3), f))));
}

// MixmasterScene.Project: restore H = 0 by the smallest equal shift of the three (ln x)'.
void FamProject(inout REAL y[DIM])
{
    REAL a2, b2, c2;
    MixSquares(y, a2, b2, c2);
    REAL pot = a2 * a2 + b2 * b2 + c2 * c2 - RL(2.0) * (a2 * b2 + b2 * c2 + c2 * a2);
    REAL h = y[3] * y[4] + y[3] * y[5] + y[4] * y[5] + -RL(0.25) * pot;
    REAL sum = y[3] + y[4] + y[5];
    REAL disc = sum * sum - RL(3.0) * h;
    if (!(disc >= RL(0.0))) return;
    REAL r = R_sqrt(disc);
    REAL d1 = R_div(-sum + r, RL(3.0)), d2 = R_div(-sum - r, RL(3.0));
    REAL d = abs(d1) < abs(d2) ? d1 : d2;
    y[3] += d; y[4] += d; y[5] += d;
}

void FamInit(REAL y[DIM], inout REAL ch[NCH]) { }
void FamObserve(REAL y[DIM], REAL h, inout REAL ch[NCH]) { }

// MixmasterSystem.Classify: out in a Kasner epoch with u > u_exit (body = the collapsing axis).
int FamClassify(REAL y[DIM], REAL t, REAL ch[NCH], out int body)
{
    body = -1;
    REAL fa, fb, fc;
    MixForces(y, fa, fb, fc);
    REAL k = y[3] * y[3] + y[4] * y[4] + y[5] * y[5];
    if (k > RL(0.0) && Finite(fa + fb + fc))
    {
        REAL lim = FP(1) * k;
        if (!(abs(fa) > lim || abs(fb) > lim || abs(fc) > lim))
        {
            REAL sum = y[3] + y[4] + y[5];
            if (!(abs(sum) < FP(3)))
            {
                REAL pa = R_div(y[3], sum), pb = R_div(y[4], sum), pc = R_div(y[5], sum);
                int imax = pa >= pb && pa >= pc ? 0 : pb >= pc ? 1 : 2;
                REAL pmax = max(pa, max(pb, pc));
                REAL pmid = pa + pb + pc - pmax - min(pa, min(pb, pc));
                bool leaves = pmid > RL(0.0) ? R_div(pmax, pmid) > FP(0) : true;   // u = +inf when pmid <= 0
                if (leaves) { body = imax; return 2; }
            }
        }
    }
    if (t >= FP(4)) return 3;
    return 0;
}
""");

    /// <summary>The job settings of a frame (double only; <paramref name="chaos"/>: with the chaos values, #2149).</summary>
    public static OdeJobTemplate Job(MixmasterScene scene, bool chaos = false)
        => new(chaos ? TangentHlsl.Mixmaster : Family,
               new[] { scene.UExit, MixmasterSystem.KasnerFraction, MixmasterSystem.MaxStepCeiling, 1e-300, scene.TimeCap },
               scene.Settings.RelTol, scene.Settings.AbsTol, scene.Settings.InitialStep, scene.Settings.MaxSteps,
               Single: false, DoubleOnly: true);

    /// <summary>Item <paramref name="i"/> of a GPU result as the CPU's outcome (MixmasterScene.Trace's gate
    /// rule: the collapsing axis on exit, else −1).</summary>
    public static MixmasterOutcome OutcomeOf(OdeResult r, int i)
        => new() { Valid = true, Gate = r.Fate[i] == (int)ScatterFate.Escaped ? r.Body[i] : -1, Time = r.T[i], Steps = r.Steps[i] };
}
