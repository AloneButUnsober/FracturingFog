// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// MagnetisedBhGpu.cs (#2163, Physics DSL P4; the family is #1944)
//
// The charged particle in Wald's field round a Schwarzschild hole (MagnetisedBhSystem: Wald, Phys.
// Rev. D 10, 1680, 1974, in the units and notation of Bautista & Vega, Class. Quantum Grav. 38,
// 155016, 2021) as an OdeFamily for the GPU ODE template (Rendering.D3D/OdeKernelSource): the
// Hamiltonian's derivative, the step cap and the end tests term for term and in the same order of
// operations as the C# system. Its sines, cosines and divisions kept it on the CPU under #2049
// (cs_5_0 has no double sin, cos or divide); the double build takes them from the software double
// library (#2163, Rendering.D3D/SoftDoubleSource.cs, after Sun's FDLIBM 5.3) through R_sincos,
// R_cos and R_div, and the float build from the intrinsics. FAM_STAGE_LOOP (#2163): one derivative
// call site, which keeps the double kernel's compile short (OdeKernelSource's header).
//
// State (ρ, θ, p_ρ, p_θ, ℰ, ℓ): the Kick view's energy and angular momentum differ per launch, so
// they ride as two state variables with zero rates. The template's error norm is a maximum over the
// components, and a zero rate gives a zero error, so they never change the step control.
// Constants: FP(0) the field b, FP(1) the escape height, FP(2) the proper-time cap, FP(3) the
// capture radius (MagnetisedBhSystem.CaptureRadius, passed so the test uses the CPU's double).

using System;

using FracturingFog.Calculators.Gpu;

namespace FracturingFog.Scattering;

public static class MagnetisedBhGpu
{
    /// <summary>(ρ, θ, p_ρ, p_θ) and the per-launch (ℰ, ℓ).</summary>
    public const int StateSize = 6;

    public static readonly OdeFamily Family = new("MagnetisedBh", StateSize, 0, """
#define FAM_STAGE_LOOP 1

void FamDeriv(REAL y[DIM], out REAL dy[DIM])
{
    REAL rho = y[0], th = y[1], pr = y[2], pt = y[3];
    REAL en = y[4], l = y[5], b = FP(0);
    REAL s, c;
    R_sincos(th, s, c);
    REAL inv = R_div(RL(1.0), rho), f = RL(1.0) - inv;
    REAL w = R_div(l, rho * s) - b * rho * s;
    dy[0] = f * pr;
    dy[1] = pt * inv * inv;
    // -dH/drho: f' = 1/rho^2; d(w^2/2)/drho = w (-l/(rho^2 s) - b s).
    REAL dHdr = RL(0.5) * pr * pr * inv * inv - pt * pt * inv * inv * inv
              + R_div(RL(0.5) * en * en * inv * inv, f * f)
              + w * (R_div(-l, rho * rho * s) - b * s);
    // -dH/dtheta: d(w^2/2)/dtheta = w (-l c/(rho s^2) - b rho c).
    REAL dHdt = w * (R_div(-l * c, rho * s * s) - b * rho * c);
    dy[2] = -dHdr;
    dy[3] = -dHdt;
    dy[4] = RL(0.0);
    dy[5] = RL(0.0);
}

REAL FamMaxStep(REAL y[DIM])
{
    return min(RL(5.0), max(RL(1e-6), RL(0.25) * (y[0] - RL(1.0))));
}

void FamInit(REAL y[DIM], inout REAL ch[NCH]) { }
void FamObserve(REAL y[DIM], REAL h, inout REAL ch[NCH]) { }

int FamClassify(REAL y[DIM], REAL t, REAL ch[NCH], out int body)
{
    body = -1;
    REAL rho = y[0];
    if (rho < FP(3)) { body = 0; return 1; }
    REAL z = rho * R_cos(y[1]);
    if (z > FP(1)) { body = 1; return 2; }
    if (z < -FP(1)) { body = 2; return 2; }
    if (t >= FP(2)) return 3;
    return 0;
}
""");

    /// <summary>The job settings of a frame (<paramref name="chaos"/>: with the chaos values, #2149).</summary>
    public static OdeJobTemplate Job(MagnetisedBhScene scene, bool single, bool chaos = false)
        => new(chaos ? TangentHlsl.MagnetisedBh : Family, new[] { scene.Field, scene.EscapeHeight, scene.TimeCap, MagnetisedBhSystem.CaptureRadius },
               scene.Settings.RelTol, scene.Settings.AbsTol, scene.Settings.InitialStep, scene.Settings.MaxSteps, single);

    /// <summary>The GPU launch of view point (a, c): the CPU's launch plus (ℰ, ℓ). False where the
    /// CPU has no launch (the calculator colours those pixels itself).</summary>
    public static bool Launch(MagnetisedBhScene scene, double a, double c, Span<double> s)
    {
        if (!scene.LaunchState(a, c, s, out double e, out double l)) return false;
        s[4] = e; s[5] = l;
        return true;
    }

    /// <summary>Item <paramref name="i"/> of a GPU result as the CPU's outcome (MagnetisedBhScene.Trace's
    /// gate rule: the exit's gate when captured or escaped, else −1).</summary>
    public static MagnetisedBhOutcome OutcomeOf(OdeResult r, int i)
    {
        int gate = r.Fate[i] is (int)ScatterFate.Captured or (int)ScatterFate.Escaped ? r.Body[i] : -1;
        return new MagnetisedBhOutcome { Valid = true, Gate = gate, Time = r.T[i], Steps = r.Steps[i] };
    }
}
