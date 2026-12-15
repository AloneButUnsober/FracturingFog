// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// OdeFamilyProbe.cs (#2163, Physics DSL P4)
//
// The pointwise check of a ported family, before any integration: the family's own functions evaluated
// on the GPU at given states, to compare term by term with the C# system. A trajectory comparison
// cannot do this finely: the step controller reads an error estimate made of large cancelling terms,
// so a one-ulp difference in a derivative moves each step size by ~1e-7 relative and the traces end
// at slightly different times (both correct to the tolerance). UserSystemGpu.Probe (#2162) does the
// same for user systems from their expression tree; this wraps any OdeFamily's HLSL.
//
// The probe family renames the family's FamInit / FamClassify (the preprocessor), then defines its own:
// FamInit stores, in channels, the rates at the launch state, the end test's result and body at time
// FP(n) (n = the family's constants; the probe passes t there), the step cap and, for a family with
// FAM_SEGMENT, the projected state (FamProject); FamClassify ends the trace after its first attempt.
// FAM_SEGMENT is undefined after the family text, so the template's segment counters leave the
// channels alone.

using System;
using System.Threading;

namespace FracturingFog.Calculators.Gpu;

public static class OdeFamilyProbe
{
    /// <summary>One state's values: the rates, the end test (0 running, 1 captured, 2 escaped,
    /// 3 undecided) and its body, the step cap, and the projected state (a FAM_SEGMENT family) or null.</summary>
    public sealed record Value(double[] Rates, int Fate, int Body, double MaxStep, double[]? Projected);

    /// <summary>The probe form of <paramref name="family"/> for <paramref name="paramCount"/> family constants.</summary>
    public static OdeFamily For(OdeFamily family, int paramCount)
    {
        int dim = family.Dimension;
        string hlsl = $$"""
#define FamInit FamInitOfFamily
#define FamClassify FamClassifyOfFamily
{{family.Hlsl}}
#undef FamInit
#undef FamClassify

void FamInit(REAL y[DIM], inout REAL ch[NCH])
{
    REAL dy[DIM];
    FamDeriv(y, dy);
    [unroll] for (int i = 0; i < DIM; i++) ch[i] = dy[i];
    REAL chf[NCH];
    [unroll] for (int j = 0; j < NCH; j++) chf[j] = RL(0.0);
    int b;
    int f = FamClassifyOfFamily(y, FP({{paramCount}}), chf, b);
    ch[DIM] = (REAL)(float)f;
    ch[DIM + 1] = (REAL)(float)b;
#ifdef FAM_MAXSTEP_T
    ch[DIM + 2] = FamMaxStepT(y, FP({{paramCount}}));
#else
    ch[DIM + 2] = FamMaxStep(y);
#endif
#ifdef FAM_SEGMENT
    REAL yp[DIM];
    [unroll] for (int i = 0; i < DIM; i++) yp[i] = y[i];
    FamProject(yp);
    [unroll] for (int i = 0; i < DIM; i++) ch[DIM + 3 + i] = yp[i];
#endif
}
int FamClassify(REAL y[DIM], REAL t, REAL ch[NCH], out int body) { body = -1; return 3; }
#ifdef FAM_SEGMENT
#define PROBE_PROJECTS 1
#undef FAM_SEGMENT
#endif
""";
        return new OdeFamily($"{family.Key}.probe{paramCount}", dim, 2 * dim + 3, hlsl);
    }

    /// <summary>Evaluate <paramref name="family"/>'s functions at <paramref name="count"/> states
    /// (<paramref name="states"/>, Dimension each) with <paramref name="familyParams"/>, the end test at
    /// time <paramref name="t"/>, on <paramref name="kernel"/> in fp64 (or fp32 when
    /// <paramref name="single"/>). <paramref name="projects"/>: the family defines FAM_SEGMENT /
    /// FamProject. Null on failure (kernel.LastError says why).</summary>
    public static Value[]? Run(IOdeTraceKernel kernel, OdeFamily family, double[] familyParams, double[] states, int count,
        double t, bool projects = false, bool single = false, CancellationToken ct = default)
    {
        var fam = For(family, familyParams.Length);
        int dim = family.Dimension;
        var fp = new double[familyParams.Length + 1];
        Array.Copy(familyParams, fp, familyParams.Length);
        fp[^1] = t;
        var r = kernel.Trace(new OdeJob
        {
            Family = fam, FamilyParams = fp, Count = count, Single = single, MaxSteps = 1, InitialStep = 1e-6,
            Launches = (first, n, dst) => Array.Copy(states, first * dim, dst, 0, n * dim),
        }, ct);
        if (r == null) return null;
        int nch = fam.Channels;
        var outv = new Value[count];
        for (int i = 0; i < count; i++)
        {
            var rates = new double[dim];
            for (int k = 0; k < dim; k++) rates[k] = r.Channels[i * nch + k];
            double[]? proj = null;
            if (projects)
            {
                proj = new double[dim];
                for (int k = 0; k < dim; k++) proj[k] = r.Channels[i * nch + dim + 3 + k];
            }
            outv[i] = new Value(rates, (int)r.Channels[i * nch + dim], (int)r.Channels[i * nch + dim + 1],
                r.Channels[i * nch + dim + 2], proj);
        }
        return outv;
    }
}
