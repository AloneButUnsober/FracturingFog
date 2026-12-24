// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// BlackHoleRingGpu.cs (#2163, Physics DSL P4; the family is #1947)
//
// Free test-particle motion round a Schwarzschild black hole with a thin Bach-Weyl ring (BhRingSystem,
// after Semerák & Suková, MNRAS 404, 545, 2010, eqs. 2, 3, 6, 16 and 17; the complete elliptic
// integrals by Gauss's arithmetic-geometric mean, NIST DLMF §19.8, and dK/dk from DLMF eq. 19.4.1) as
// an OdeFamily for the GPU ODE template (Rendering.D3D/OdeKernelSource): the Weyl potential and its
// gradient, the carried λ, the geodesic equations, the step cap and the end tests term for term and in
// the same order of operations as the C# system (WeylBhRing.Nu / AddRing, EllipticAgm.KE / DKdm,
// BhRingSystem). Its logarithm, exponentials, square roots and divisions kept it on the CPU under
// #2049; the double build takes them from the software double library (#2163,
// Rendering.D3D/SoftDoubleSource.cs, after Sun's FDLIBM 5.3) through R_log, R_exp, R_sqrt and R_div,
// and the float build from the intrinsics. FAM_STAGE_LOOP (#2163): one derivative call site, which
// keeps the double kernel's compile short (OdeKernelSource's header).
//
// Only the Fates view traces here: the Section view records every equatorial crossing of a few long
// orbits, which the template's fixed outputs do not hold.
//
// State (ρ, z, u^ρ, u^z, λ). Constants: FP(0) E, FP(1) ℓ, FP(2) the ring mass ℳ (0: no ring), FP(3)
// the ring's Weyl radius b, FP(4) the proper-time cap, FP(5) the capture radius, FP(6) the squared
// ring-hit distance, FP(7) the escape radius (the system's constants, passed so the tests use the
// CPU's doubles).
//
// Double only (OdeJobTemplate.DoubleOnly, as Mixmaster): near the ring 1 − m is (d / 2b)², a few float
// ulps from 1 within ~0.02 of the ring, so single precision gets the ring's pull wrong by up to 3x there
// (or rounds m to 1, a NaN rate); and a float proper time near the default cap of 5000 rounds each
// step's h by up to 12%. Measured in #2163; the float defines below only keep the text compiling in
// both builds, as every family's does. The AGM stops when c_n falls below 1e-17 a, as the C# does.

using System;

using FracturingFog.Calculators.Gpu;

namespace FracturingFog.Scattering;

public static class BlackHoleRingGpu
{
    public const int StateSize = 5;

    public static readonly OdeFamily Family = new("BlackHoleRing", StateSize, 0, """
#define FAM_STAGE_LOOP 1

#if DBL
#define BHR_PI SD_C(0x400921FBu, 0x54442D18u)
#define BHR_INF SD_INF
#define BHR_AGM_EPS RL(1e-17)
#else
#define BHR_PI RL(3.14159265358979)
#define BHR_INF asfloat(0x7f800000u)
#define BHR_AGM_EPS RL(1e-7)
#endif

// EllipticAgm.KE: K(m) and E(m), m = k^2 in [0, 1) (DLMF 19.8.1-19.8.6).
void BhrKE(REAL m, out REAL kk, out REAL ee)
{
    if (!(m < RL(1.0))) { kk = BHR_INF; ee = RL(1.0); return; }
    REAL a = RL(1.0), g = R_sqrt(RL(1.0) - m);
    REAL c2Sum = RL(0.5) * m;
    REAL pw = RL(0.5);
    [loop] for (int n = 0; n < 40; n++)
    {
        REAL an = RL(0.5) * (a + g), gn = R_sqrt(a * g);
        REAL cn = RL(0.5) * (a - g);
        pw *= RL(2.0);
        c2Sum += pw * cn * cn;
        a = an; g = gn;
        if (abs(cn) < BHR_AGM_EPS * a) break;
    }
    kk = R_div(BHR_PI, RL(2.0) * a);
    ee = kk * (RL(1.0) - c2Sum);
}

// EllipticAgm.DKdm: dK/dm from DLMF 19.4.1.
REAL BhrDKdm(REAL m, REAL kk, REAL ee)
{
    if (m < RL(1e-12)) return R_div(BHR_PI, RL(8.0));
    return R_div(ee - (RL(1.0) - m) * kk, RL(2.0) * m * (RL(1.0) - m));
}

// WeylBhRing.AddRing: the Bach-Weyl ring (6) and its gradient.
void BhrAddRing(REAL rho, REAL z, inout REAL nu, inout REAL nr, inout REAL nz, REAL mass, REAL b)
{
    REAL l22 = (rho + b) * (rho + b) + z * z, l2 = R_sqrt(l22);
    REAL mm = R_div(RL(4.0) * rho * b, l22);
    REAL kk, ee;
    BhrKE(mm, kk, ee);
    REAL km = BhrDKdm(mm, kk, ee);
    REAL c = R_div(-RL(2.0) * mass, BHR_PI);
    REAL mr = R_div(RL(4.0) * b, l22) * (RL(1.0) - R_div(RL(2.0) * rho * (rho + b), l22));
    REAL mz = R_div(-RL(8.0) * rho * b * z, l22 * l22);
    nu += R_div(c * kk, l2);
    nr += c * (R_div(km * mr, l2) - R_div(kk * (rho + b), l2 * l22));
    nz += c * (R_div(km * mz, l2) - R_div(kk * z, l2 * l22));
}

// WeylBhRing.Nu: Schwarzschild (3) plus the ring when there is one.
void BhrNu(REAL rho, REAL z, out REAL nu, out REAL nr, out REAL nz)
{
    REAL d1 = R_sqrt(rho * rho + (z - RL(1.0)) * (z - RL(1.0))), d2 = R_sqrt(rho * rho + (z + RL(1.0)) * (z + RL(1.0)));
    REAL s = d1 + d2;
    nu = RL(0.5) * R_log(R_div(s - RL(2.0), s + RL(2.0)));
    REAL f = R_div(RL(2.0), s * s - RL(4.0));
    REAL sr = R_div(rho, d1) + R_div(rho, d2), sz = R_div(z - RL(1.0), d1) + R_div(z + RL(1.0), d2);
    nr = sr * f; nz = sz * f;
    if (FP(2) > RL(0.0)) BhrAddRing(rho, z, nu, nr, nz, FP(2), FP(3));
}

// BhRingSystem.Radial: the Schwarzschild-like r = (d1 + d2)/2 + M.
REAL BhrR(REAL rho, REAL z)
{
    REAL d1 = R_sqrt(rho * rho + (z - RL(1.0)) * (z - RL(1.0))), d2 = R_sqrt(rho * rho + (z + RL(1.0)) * (z + RL(1.0)));
    return RL(0.5) * (d1 + d2) + RL(1.0);
}

void FamDeriv(REAL y[DIM], out REAL dy[DIM])
{
    REAL rho = y[0], z = y[1], ur = y[2], uz = y[3], lam = y[4];
    REAL E = FP(0), L = FP(1);
    REAL nu, nr, nz;
    BhrNu(rho, z, nu, nr, nz);
    REAL lr = rho * (nr * nr - nz * nz), lz = RL(2.0) * rho * nr * nz;   // (2)
    REAL e2l = R_exp(-RL(2.0) * lam), e4n = R_exp(RL(4.0) * nu);
    REAL q = ur * ur - uz * uz;
    dy[0] = ur;
    dy[1] = uz;
    // (16)
    dy[2] = -E * E * nr * e2l + R_div(L * L * e4n, rho * rho * rho) * e2l * (RL(1.0) - rho * nr)
          + (nr - lr) * q + RL(2.0) * (nz - lz) * ur * uz;
    // (17)
    dy[3] = -E * E * nz * e2l - R_div(L * L * e4n * nz, rho * rho) * e2l
          - (nz - lz) * q + RL(2.0) * (nr - lr) * ur * uz;
    dy[4] = lr * ur + lz * uz;
}

REAL FamMaxStep(REAL y[DIM])
{
    REAL r = BhrR(y[0], y[1]);
    REAL d = max(RL(1e-6), r - RL(2.0));
    if (FP(2) > RL(0.0)) d = min(d, R_sqrt((y[0] - FP(3)) * (y[0] - FP(3)) + y[1] * y[1]));
    return min(RL(0.5) * r, max(RL(1e-6), RL(0.1) * d));
}

void FamInit(REAL y[DIM], inout REAL ch[NCH]) { }
void FamObserve(REAL y[DIM], REAL h, inout REAL ch[NCH]) { }

int FamClassify(REAL y[DIM], REAL t, REAL ch[NCH], out int body)
{
    body = -1;
    REAL rho = y[0], z = y[1];
    REAL r = BhrR(rho, z);
    if (r < FP(5)) { body = 0; return 1; }
    REAL b = FP(3);
    if (FP(2) > RL(0.0) && (rho - b) * (rho - b) + z * z < FP(6)) { body = 1; return 1; }
    if (r > FP(7)) { body = 2; return 2; }
    if (t >= FP(4)) return 3;
    return 0;
}
""");

    /// <summary>The job settings of a Fates frame: double only (see the header); <paramref name="chaos"/>:
    /// with the chaos values (#2149).</summary>
    public static OdeJobTemplate Job(BhRingScene scene, bool chaos = false)
        => new(chaos ? TangentHlsl.BlackHoleRing : Family,
               new[] { scene.E, scene.L, scene.Field.Mring, scene.Field.B, scene.FateTime, BhRingSystem.CaptureR,
                       BhRingSystem.RingHitDistance * BhRingSystem.RingHitDistance, BhRingSystem.EscapeR },
               scene.Settings.RelTol, scene.Settings.AbsTol, scene.Settings.InitialStep, scene.Settings.MaxSteps,
               Single: false, DoubleOnly: true);

    /// <summary>Item <paramref name="i"/> of a GPU result as the CPU's (gate, proper time): the exit's gate
    /// when captured, hit the ring or escaped, else −1 (BhRingSystem.Gate).</summary>
    public static (int Gate, double Time) OutcomeOf(OdeResult r, int i)
        => (r.Fate[i] is (int)ScatterFate.Captured or (int)ScatterFate.Escaped ? r.Body[i] : -1, r.T[i]);
}
