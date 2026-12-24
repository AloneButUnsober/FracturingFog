// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// LagrangianHlsl.cs (#2263)
//
// The GPU form of the Lagrangian descriptor (LagrangianDescriptor.cs): a family's own HLSL with the template's
// FAM_DESCRIPTOR option (Rendering.D3D/OdeKernelSource) and three more constants after the family's, the window,
// the p and the direction. The past of a launch is a second job over the same launches with the direction -1.

using System;

using FracturingFog.Calculators.Gpu;

namespace FracturingFog.Scattering;

public static class LagrangianHlsl
{
    /// <summary><paramref name="job"/> with the descriptor <paramref name="settings"/> (null, or a job that carries
    /// the tangent vector: as it is). <paramref name="variables"/> = the state variables that count.
    /// Its past is traced with the same family.</summary>
    public static OdeJobTemplate With(OdeJobTemplate job, LagrangianSettings? settings, int variables, double timeLimit)
        => With(job, settings, variables, timeLimit, job.Family);

    /// <summary>With the family for the launches' past (null: it has none, a map).</summary>
    public static OdeJobTemplate With(OdeJobTemplate job, LagrangianSettings? settings, int variables, double timeLimit, OdeFamily? past)
    {
        if (settings is not { } s || job.Family.Tangent) return job;
        int at = job.FamilyParams.Length;
        double window = Math.Min(s.Window, timeLimit);
        double[] Params(double direction)
        {
            var p = new double[at + 3];
            job.FamilyParams.CopyTo(p, 0);
            (p[at], p[at + 1], p[at + 2]) = (window, s.Power, direction);
            return p;
        }
        OdeFamily Family(OdeFamily f)
        {
            int form = s.Power > 0 ? 2 : 1;
            return f with
            {
                Key = $"{f.Key}.lag{form}", Descriptor = true,
                Hlsl = f.Hlsl + $"\n\n// #2263 — the Lagrangian descriptor\n#define FAM_DESCRIPTOR {form}\n#define FAM_DESC_N {variables}\n#define FAM_DESC_FP {at}\n" +
                       "#if !defined(FAM_MAP) && !defined(FAM_STAGE_LOOP)\n#define FAM_STAGE_LOOP 1\n#endif\n",
            };
        }
        return job with
        {
            Family = Family(job.Family), FamilyParams = Params(1),
            Past = s.Backward && past != null ? job with { Family = Family(past), FamilyParams = Params(-1) } : null,
        };
    }
}
