// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// TangentHlsl.cs (#2149, orbital chaos epic #2148; Physics DSL P2, epic #2159)
//
// The GPU form of the variational equations: a family's TangentModel (TangentFields.cs), the same
// expressions the CPU compiles, written as HLSL by RealExpressionHlsl for the ODE template's FAM_TANGENT
// hooks (Rendering.D3D/OdeKernelSource). The orbit's own HLSL is untouched; the two texts are one kernel.
//
//   • FamTangent (a map: FamTangentMap, which also gets the iteration number) is the model's J(y) v. A
//     component without a tangent of its own, and a constant the GPU carries in the state (the magnetised
//     black hole's energy and angular momentum), have dv = 0.
//     Reciprocals and sin / cos pairs are shared (Emit's reciprocal form): without that FXC needed minutes for
//     the spinning binary's fp64 kernel.
//   • FamTangentInit writes the model's first vector, scaled to length 1 here so CPU and GPU start from the
//     same doubles. Mixmaster's is shifted to δH = 0 by the template (FamTangentProject, the twin of
//     FamilyTangents.ConstrainMixmaster) before the first step, as at every correction of the state.
//   • Black hole + ring: the auxiliary variables of the model (the ring's potential, its gradient and their
//     tangents) are locals computed by BhrRing2, the twin of WeylBhRing.AddRing and
//     FamilyTangents.RingField.
//
// Each family with chaos values is a family of its own to the backends (key suffix ".chaos"): its own
// shader, blob and Auto measurement, compiled only when a colouring asks for the indicators.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using FracturingFog.Calculators.Gpu;
using FracturingFog.Models;

namespace FracturingFog.Scattering;

public static class TangentHlsl
{
    /// <summary>Key suffix of a family with the chaos indicators.</summary>
    public const string KeySuffix = ".chaos";

    /// <summary><paramref name="family"/> with the chaos indicators. <paramref name="variable"/> gives the
    /// HLSL text of a model variable that is neither a state component nor its tangent (null: unknown);
    /// <paramref name="locals"/> are statements put before the expressions; <paramref name="functions"/> goes
    /// before the hooks; <paramref name="safeRange"/>: every denominator stays inside the float range;
    /// <paramref name="replace"/>: calls in the emitted text that <paramref name="locals"/> already computed.</summary>
    public static OdeFamily With(OdeFamily family, TangentModel model, Func<int, string?> variable, out int distinctNodes,
        string locals = "", string functions = "", bool safeRange = false,
        (string From, string To)[]? replace = null)
    {
        var sb = new StringBuilder();
        if (!family.Hlsl.Contains("US_true(")) sb.Append(RealExpressionHlsl.Prelude).Append('\n');
        sb.Append(family.Hlsl).Append("\n\n// #2149 — the variational equations\n#define FAM_TANGENT 1\n");
        if (!family.Hlsl.Contains("FAM_MAP")) sb.Append("#ifndef FAM_STAGE_LOOP\n#define FAM_STAGE_LOOP 1\n#endif\n");   // some families loop in double only
        sb.Append(functions);

        int n = model.Dimension;
        string? Var(int k)
        {
            int s = Array.IndexOf(model.StateVariable, k);
            if (s >= 0) return $"y[{s}]";
            int d = Array.IndexOf(model.TangentVariable, k);
            return d >= 0 ? $"v[{d}]" : k == model.IterationVariable ? "t" : variable(k);
        }
        bool map = model.IterationVariable >= 0;
        // RCP goes through a float seed: fine for the built-in families' distances, not for any text a user writes.
        if (!safeRange) sb.Append("#if DBL\n#define TAN_Rcp(a) SD_Rcp(a)\n#else\n#define TAN_Rcp(a) RCP(a)\n#endif\n");
        sb.Append(map ? "void FamTangentMap(REAL y[DIM], REAL t, REAL v[DIM], out REAL dv[DIM])\n{\n"
                      : "void FamTangent(REAL y[DIM], REAL v[DIM], out REAL dv[DIM])\n{\n");
        sb.Append(locals);
        string body = RealExpressionHlsl.Emit(model.Tangent, Enumerable.Range(0, n).Select(k => $"dv[{k}]").ToArray(), Var, "vt", "    ",
                                              out distinctNodes, reciprocal: safeRange ? "RCP" : "TAN_Rcp");
        foreach (var (from, to) in replace ?? Array.Empty<(string, string)>())
        {
            if (!body.Contains(from)) throw new InvalidOperationException("Not in the tangent of " + family.Key + ": " + from);
            body = body.Replace(from, to);
        }
        sb.Append(body);
        for (int k = n; k < family.Dimension; k++) sb.Append($"    dv[{k}] = (REAL)0;\n");
        sb.Append("}\n\nvoid FamTangentInit(REAL y[DIM], out REAL v[DIM])\n{\n");
        double len = 1.0 / Math.Sqrt(model.Seed.Sum(s => s * s));
        for (int k = 0; k < family.Dimension; k++)
            sb.Append($"    v[{k}] = {RealExpressionHlsl.Literal(k < n ? model.Seed[k] * len : 0.0)};\n");
        sb.Append("}\n");
        return new OdeFamily(family.Key + KeySuffix, family.Dimension, family.Channels, sb.ToString(), Tangent: true);
    }

    /// <summary>As the general form, with the model's variables named.</summary>
    private static OdeFamily With(OdeFamily family, TangentModel model, Dictionary<string, string> names,
        string locals = "", string functions = "", (string From, string To)[]? replace = null)
        => With(family, model, k => names.TryGetValue(model.Variables[k], out var s) ? s : null, out _, locals, functions,
                safeRange: !family.Hlsl.Contains("FAM_FULL_RANGE"), replace);

    public static OdeFamily HenonHeiles => s_hh.Value;
    public static OdeFamily ThreeBody => s_tb.Value;
    public static OdeFamily SpinningBinary => s_sb.Value;
    public static OdeFamily MagnetisedBh => s_mb.Value;
    public static OdeFamily Mixmaster => s_mm.Value;
    public static OdeFamily BlackHoleRing => s_br.Value;

    private static readonly Lazy<OdeFamily> s_hh = new(() => With(HenonHeilesGpu.Family, FamilyTangents.HenonHeiles, new()));
    private static readonly Lazy<OdeFamily> s_tb = new(() => With(ThreeBodyGpu.Family, FamilyTangents.ThreeBody, new() { ["mu"] = "FP(0)" }));
    private static readonly Lazy<OdeFamily> s_sb = new(() => With(SpinningBinaryGpu.Family, FamilyTangents.SpinningBinary, new()
    {
        ["m1"] = "FP(0)", ["m2"] = "FP(1)", ["p1"] = "FP(2)", ["so"] = "FP(3)", ["p2"] = "FP(4)", ["ss"] = "FP(5)", ["rr"] = "FP(6)",
    }));
    private static readonly Lazy<OdeFamily> s_mb = new(() => With(MagnetisedBhGpu.Family, FamilyTangents.MagnetisedBh,
        new() { ["b"] = "FP(0)", ["en"] = "y[4]", ["l"] = "y[5]" }));

    private static readonly Lazy<OdeFamily> s_mm = new(() => With(MixmasterGpu.Family, FamilyTangents.Mixmaster, new(),
        // The three exponentials in one loop, as the orbit's (FXC inlines every call).
        locals: "    REAL a2, b2, c2;\n    MixSquares(y, a2, b2, c2);\n",
        replace: new[] { ("US_exp(((REAL)2 * y[0]))", "a2"), ("US_exp(((REAL)2 * y[1]))", "b2"), ("US_exp(((REAL)2 * y[2]))", "c2") },
        functions: """
// FamilyTangents.ConstrainMixmaster: back to dH = 0 by an equal shift of the three rates of change.
void FamTangentProject(REAL y[DIM], inout REAL v[DIM])
{
    REAL sum = y[3] + y[4] + y[5];
    if (abs(sum) < FP(3)) return;
    REAL a2, b2, c2;
    MixSquares(y, a2, b2, c2);
    REAL dh = a2 * (b2 + c2 - a2) * v[0] + b2 * (c2 + a2 - b2) * v[1] + c2 * (a2 + b2 - c2) * v[2]
            + (y[4] + y[5]) * v[3] + (y[5] + y[3]) * v[4] + (y[3] + y[4]) * v[5];
    REAL eps = R_div(-dh, RL(2.0) * sum);
    if (!Finite(eps)) return;
    v[3] += eps; v[4] += eps; v[5] += eps;
}

"""));

    // The model depends on the ring only through its auxiliary variables, which are locals here, so one
    // kernel serves every ring.
    private static readonly Lazy<OdeFamily> s_br = new(() => With(BlackHoleRingGpu.Family, FamilyTangents.BlackHoleRing(new WeylBhRing(0, 10)), new()
    {
        ["en"] = "FP(0)", ["l"] = "FP(1)", ["nuR"] = "nuR", ["nrR"] = "nrR", ["nzR"] = "nzR", ["lm"] = "y[4]",
        ["d_nuR"] = "dNu", ["d_nrR"] = "dNr", ["d_nzR"] = "dNz", ["d_lm"] = "dLm",
    }, locals: """
    REAL rho = y[0], z = y[1], vr = v[0], vz = v[1];
    REAL nuR = RL(0.0), nrR = RL(0.0), nzR = RL(0.0), dNu = RL(0.0), dNr = RL(0.0), dNz = RL(0.0);
    if (FP(2) > RL(0.0))
    {
        REAL rr, rz, zz;
        BhrRing2(rho, z, FP(2), FP(3), nuR, nrR, nzR, rr, rz, zz);
        dNu = nrR * vr + nzR * vz;
        dNr = rr * vr + rz * vz;
        dNz = rz * vr + zz * vz;
    }
    // The whole gradient, for the tangent of lambda (WeylBhRing.Nu's black hole part plus the ring's).
    REAL e1 = R_sqrt(rho * rho + (z - RL(1.0)) * (z - RL(1.0))), e2 = R_sqrt(rho * rho + (z + RL(1.0)) * (z + RL(1.0)));
    REAL i1 = RCP(e1), i2 = RCP(e2), ff = RL(2.0) * RCP((e1 + e2) * (e1 + e2) - RL(4.0));
    REAL tr = rho * (i1 + i2) * ff + nrR, tz = ((z - RL(1.0)) * i1 + (z + RL(1.0)) * i2) * ff + nzR;
    REAL dLm = rho * ((tr * tr - tz * tz) * vr + RL(2.0) * tr * tz * vz);

""", functions: $$"""
// FamilyTangents.RingField: the ring's potential, its gradient and its second derivatives, K and E once.
void BhrRing2(REAL rho, REAL z, REAL mass, REAL b, out REAL nu, out REAL nr, out REAL nz, out REAL rr, out REAL rz, out REAL zz)
{
    REAL p = rho + b, a = RCP(R_sqrt(p * p + z * z)), a2 = a * a, a3 = a2 * a, a5 = a3 * a2;
    REAL m = RL(4.0) * rho * b * a2;
    REAL k, e;
    BhrKE(m, k, e);
    REAL k1 = BhrDKdm(m, k, e), k2;
    if (m < RL({{FamilyTangents.KSeriesBelow.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}}))
    {
        // FamilyTangents.EllipticK: K's power series, term by term (DLMF 19.5.1).
        REAL cc = RL(0.25), pw = RL(1.0), nn = RL(2.0);
        REAL s1 = RL(0.25), s2 = RL(0.0);
        [loop] for (int i = 2; i <= {{FamilyTangents.KSeriesTerms}}; i++)
        {
            REAL w = RL(1.0) - RL(0.5) * RCP(nn);
            cc *= w * w;
            s2 += nn * (nn - RL(1.0)) * cc * pw;
            s1 += nn * cc * pw * m;
            pw *= m;
            nn += RL(1.0);
        }
        k1 = RL(0.5) * BHR_PI * s1; k2 = RL(0.5) * BHR_PI * s2;
    }
    else k2 = (RL(0.25) * k - (RL(1.0) - RL(2.0) * m) * k1) * RCP(m * (RL(1.0) - m));   // DLMF 19.4.8 at pi/2
    REAL c = -RL(2.0) * mass * RCP(BHR_PI), f = RL(8.0) * b;
    REAL ar = -p * a3, az = -z * a3;
    REAL arr = -a3 + RL(3.0) * p * p * a5, arz = RL(3.0) * p * z * a5, azz = -a3 + RL(3.0) * z * z * a5;
    REAL mr = RL(0.5) * f * a2 + f * rho * a * ar, mz = f * rho * a * az;
    REAL mrr = RL(2.0) * f * a * ar + f * rho * (ar * ar + a * arr);
    REAL mrz = f * a * az + f * rho * (ar * az + a * arz);
    REAL mzz = f * rho * (az * az + a * azz);
    nu = c * k * a;
    nr = c * (k1 * mr * a + k * ar);
    nz = c * (k1 * mz * a + k * az);
    rr = c * (k2 * mr * mr * a + k1 * (mrr * a + RL(2.0) * mr * ar) + k * arr);
    rz = c * (k2 * mr * mz * a + k1 * (mrz * a + mr * az + mz * ar) + k * arz);
    zz = c * (k2 * mz * mz * a + k1 * (mzz * a + RL(2.0) * mz * az) + k * azz);
}

"""));
}
