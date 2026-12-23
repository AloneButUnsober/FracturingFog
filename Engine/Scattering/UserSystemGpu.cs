// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserSystemGpu.cs (#2162, Physics DSL P3 — epic #2159)
//
// A compiled system text (UserSystem.cs, #2161) as an OdeFamily for the GPU ODE template
// (Rendering.D3D/OdeKernelSource, #2049): the rates, exit rules and step cap are emitted as HLSL
// by Equations/RealExpressionHlsl.cs, in single precision (fp32) or, since #2163, double (fp64,
// the functions from the software double library, Rendering.D3D/SoftDoubleSource.cs; one text,
// compiled as each). Everything else stays on the
// host, exactly as the CPU route computes it: the launch (inits, the bisected solve, forbid
// rules), the first check at the launch (OdeGpuFrame's trivial pixels), and the classify rule at
// the time limit (from the final state the kernel returns).
//
//   • FP layout: FP(0) the time limit, FP(1) the step cap, FP(2 + k) param k (declaration order),
//     so a slider, an animation or audio changes a param without a new shader.
//   • Variables: state k → y[k]; t → y[N] when the equations read t (carried, t' = 1), else the
//     kernel's time travelled (exit rules and the step cap), as UserSystemSystem.Load does.
//   • FamClassify mirrors UserSystemSystem.Classify: the exit rules in order (first true one with a
//     finite fate ≥ 0 ends the trace: fate 2 = escaped, body = the fate), then a state that is not
//     finite (undecided), then the time limit (undecided, body = TimeLimitBody so the host knows
//     the classify rule applies).
//   • FamMaxStepT (the template's FAM_MAXSTEP_T hook) mirrors UserSystemSystem.MaxStep: the step
//     cap, the maxstep rule when positive and smaller, and with classify the rest of the time
//     limit, so the last step lands on it.
//   • Family key "UserSystem.<hash of the HLSL>": each system is its own shader, compiled once and
//     kept by the backends' blob cache (#456); OdeGpuRoute's Auto measurement is per system too.
//   • The probe family (Probe) evaluates the emitted functions once per state into the channels
//     (FamInit) and stops after one step, for the pointwise check against the CPU delegate.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

using FracturingFog.Calculators.Gpu;
using FracturingFog.Models;

namespace FracturingFog.Scattering;

public static class UserSystemGpu
{
    /// <summary>The body the kernel reports when a trace reached the time limit (fates are 0..15).</summary>
    public const int TimeLimitBody = 16;
    /// <summary>FP index of param 0.</summary>
    public const int ParamBase = 2;

    /// <summary>The GPU form of one compiled system, or why there is none.</summary>
    public sealed record Info(OdeFamily? Family, OdeFamily? ProbeFamily, string? Refusal, int DistinctNodes);

    private static readonly ConditionalWeakTable<UserSystemModel, Info> s_info = new();
    private static readonly ConcurrentDictionary<string, string> s_failed = new(StringComparer.Ordinal);

    /// <summary>The GPU family of <paramref name="m"/> (built once per compiled system).</summary>
    public static Info For(UserSystemModel m) => s_info.GetValue(m, Build);

    private static Info Build(UserSystemModel m)
    {
        if (m.Error != null || m.System is not { } sys) return new Info(null, null, m.Error ?? "the system text does not parse", 0);
        // #2165 — maps, attractor rules and sections run on the CPU for now (GPU: #2249).
        if (sys.IsMap) return new Info(null, null, "a discrete map (x -> ...) is iterated on the CPU for now", 0);
        if (sys.Attractors.Count > 0) return new Info(null, null, "attractor rules (settle detection) run on the CPU for now", 0);
        if (sys.SectionEvery != null) return new Info(null, null, "'section every' (stroboscopic sampling) runs on the CPU for now", 0);
        try
        {
            string body = Emit(m, sys, out int distinct);
            string key = "UserSystem." + Hash(body);
            var fam = new OdeFamily(key, m.Dimension, 0, RealExpressionHlsl.Prelude + body + ProductionTail);
            var probe = new OdeFamily(key + ".probe", m.Dimension, m.Dimension + 3,
                RealExpressionHlsl.Prelude + body + ProbeTail(sys.Params.Count));
            return new Info(fam, probe, null, distinct);
        }
        catch (RealExpressionTooLargeException ex) { return new Info(null, null, "the system is " + ex.Message, ex.Nodes); }
        catch (InvalidOperationException ex) { return new Info(null, null, "the system has no GPU form: " + ex.Message, 0); }
    }

    private static string Hash(string s)
    {
        var h = SHA256.HashData(Encoding.UTF8.GetBytes(s));
        return Convert.ToHexString(h, 0, 8);
    }

    private static string Emit(UserSystemModel m, RealSystem sys, out int distinct)
    {
        int n = m.N;
        string? Var(int k, bool timeOk)
        {
            if (k < n) return $"y[{k}]";
            if (k == n) return m.CarriesTime ? $"y[{n}]" : timeOk ? "t" : null;
            return $"FP({ParamBase + (k - n - 1)})";
        }
        var sb = new StringBuilder();
        sb.Append("\n// #2162 User System (generated from the system text)\n");

        // Rates.
        sb.Append("void UsDeriv(REAL y[DIM], out REAL dy[DIM])\n{\n");
        var targets = new string[n];
        for (int k = 0; k < n; k++) targets[k] = $"dy[{k}]";
        sb.Append(RealExpressionHlsl.Emit(sys.Rates, targets, k => Var(k, false), "ur", "    ", out distinct));
        if (m.CarriesTime) sb.Append($"    dy[{n}] = (REAL)1;\n");
        sb.Append("}\n\n");

        // Exit rules, then the non-finite state, then the time limit (UserSystemSystem.Classify).
        sb.Append("int UsClassify(REAL y[DIM], REAL t, out int body)\n{\n    body = -1;\n");
        if (sys.Exits.Count > 0)
        {
            var outs = new List<RealExpression>();
            var layout = new List<(int Cond, int Fate, int Ordinal)>();
            foreach (var e in sys.Exits)
            {
                int cond = outs.Count; outs.Add(e.Condition);
                int fate = -1;
                if (e.Fate != null) { fate = outs.Count; outs.Add(e.Fate); }
                layout.Add((cond, fate, e.Ordinal));
            }
            var names = new string[outs.Count];
            for (int i = 0; i < names.Length; i++) { names[i] = $"ue{i}"; sb.Append($"    REAL ue{i};\n"); }
            sb.Append(RealExpressionHlsl.Emit(outs, names, k => Var(k, true), "ux", "    ", out int dx));
            distinct = Math.Max(distinct, dx);
            foreach (var (cond, fate, ordinal) in layout)
            {
                string g = fate < 0 ? $"(REAL){ordinal}" : $"R_floor(ue{fate})";
                sb.Append($"    if (US_true(ue{cond})) {{ REAL g = {g}; if (g >= (REAL)0 && Finite(g)) {{ body = (int)(float)min(g, (REAL){RealSystem.MaxFate}); return 2; }} }}\n");
            }
        }
        sb.Append($"    [unroll] for (int i = 0; i < {n}; i++) if (!Finite(y[i])) return 3;\n");
        sb.Append($"    if (t >= FP(0)) {{ body = {TimeLimitBody}; return 3; }}\n");
        sb.Append("    return 0;\n}\n\n");

        // Step cap (UserSystemSystem.MaxStep), read through the template's FAM_MAXSTEP_T hook.
        sb.Append("#define FAM_MAXSTEP_T 1\n");
        sb.Append("REAL FamMaxStepT(REAL y[DIM], REAL t)\n{\n    REAL h = FP(1);\n");
        if (sys.MaxStep != null)
        {
            sb.Append("    REAL um;\n");
            sb.Append(RealExpressionHlsl.Emit(new[] { sys.MaxStep }, new[] { "um" }, k => Var(k, true), "um", "    ", out _));
            sb.Append("    if (um > (REAL)0 && um < h) h = um;\n");
        }
        if (sys.Classify != null)
            sb.Append("    REAL rest = FP(0) - t;\n    if (rest > (REAL)0 && rest < h) h = rest;\n");
        sb.Append("    return h;\n}\n");
        return sb.ToString();
    }

    private const string ProductionTail = """

void FamDeriv(REAL y[DIM], out REAL dy[DIM]) { UsDeriv(y, dy); }
void FamInit(REAL y[DIM], inout REAL ch[NCH]) { }
void FamObserve(REAL y[DIM], REAL h, inout REAL ch[NCH]) { }
int FamClassify(REAL y[DIM], REAL t, REAL ch[NCH], out int body) { return UsClassify(y, t, body); }
""";

    // The probe: channels = the rates, the classify result and body, and the step cap at the launch
    // state, at the time FP(ParamBase + params); then stop after one step.
    private static string ProbeTail(int paramCount) => $$"""

void FamDeriv(REAL y[DIM], out REAL dy[DIM]) { UsDeriv(y, dy); }
void FamInit(REAL y[DIM], inout REAL ch[NCH])
{
    REAL dy[DIM];
    UsDeriv(y, dy);
    [unroll] for (int i = 0; i < DIM; i++) ch[i] = dy[i];
    int b;
    int f = UsClassify(y, FP({{ParamBase + paramCount}}), b);
    ch[DIM] = (REAL)(float)f;
    ch[DIM + 1] = (REAL)(float)b;
    ch[DIM + 2] = FamMaxStepT(y, FP({{ParamBase + paramCount}}));
}
void FamObserve(REAL y[DIM], REAL h, inout REAL ch[NCH]) { }
int FamClassify(REAL y[DIM], REAL t, REAL ch[NCH], out int body) { body = -1; return 3; }
""";

    /// <summary>The family constants for <paramref name="scene"/>: time limit, step cap, params.</summary>
    public static double[] FamilyParams(UserSystemScene scene)
    {
        var p = new double[ParamBase + scene.ParamValues.Length];
        p[0] = scene.TimeCap;
        p[1] = scene.StepCap;
        Array.Copy(scene.ParamValues, 0, p, ParamBase, scene.ParamValues.Length);
        return p;
    }

    /// <summary>The frame job of <paramref name="scene"/> in fp32 (<paramref name="single"/>) or fp64,
    /// or null with the refusal.</summary>
    public static OdeJobTemplate? Job(UserSystemScene scene, bool single, out string? refusal)
    {
        var info = For(scene.Model);
        refusal = info.Refusal;
        if (info.Family == null) return null;
        var s = scene.Settings;
        return new OdeJobTemplate(info.Family, FamilyParams(scene), s.RelTol, s.AbsTol, s.InitialStep, s.MaxSteps, Single: single);
    }

    /// <summary>Item <paramref name="i"/> of a GPU result as the CPU's outcome: the exit rule's fate,
    /// or at the time limit the classify rule from the final state (UserSystemScene.TryClassify).</summary>
    public static UserSystemOutcome OutcomeOf(UserSystemScene scene, OdeResult r, int i)
    {
        int fate = r.Fate[i], body = r.Body[i];
        int gate = -1;
        bool classified = false;
        if (fate == (int)ScatterFate.Escaped && body >= 0) gate = Math.Min(body, RealSystem.MaxFate);
        else if (fate == (int)ScatterFate.Undecided && body == TimeLimitBody)
        {
            int dim = scene.Model.Dimension;
            Span<double> s = stackalloc double[dim];
            for (int k = 0; k < dim; k++) s[k] = r.Final[i * dim + k];
            if (scene.TryClassify(s, r.T[i], out int c)) { gate = c; classified = true; }
        }
        return new UserSystemOutcome { Valid = true, Gate = gate, Classified = classified, Time = r.T[i], Steps = r.Steps[i] };
    }

    /// <summary>#2257 — as <see cref="OutcomeOf(UserSystemScene, OdeResult, int)"/>, plus the energy drift
    /// for a system that declares an energy: the launch at view point (<paramref name="a"/>, <paramref name="b"/>)
    /// gives the start energy, the GPU's final state the end energy. #2261: and the final state and the
    /// monitors, computed from it here (monitors are not part of the kernel).</summary>
    public static UserSystemOutcome OutcomeOf(UserSystemScene scene, OdeResult r, int i, double a, double b)
    {
        var o = OutcomeOf(scene, r, i);
        int dim = scene.Model.Dimension;
        Span<double> s = stackalloc double[Math.Max(dim, ScatteringIntegrator.MaxDimension)];
        double e0 = scene.Model.Energy != null && scene.LaunchState(a, b, s) ? scene.EnergyAt(s, 0.0) : double.NaN;
        for (int k = 0; k < dim; k++) s[k] = r.Final[i * dim + k];
        return scene.WithDrift(o, e0, s);
    }

    /// <summary>A failed compile of this family on a backend, remembered so the frame does not
    /// recompile it every time (null: none).</summary>
    public static string? KnownFailure(string familyKey, string backend)
        => s_failed.TryGetValue(familyKey + "|" + backend, out var why) ? why : null;

    public static void RememberFailure(string familyKey, string backend, string why)
    {
        if (s_failed.Count > 256) s_failed.Clear();
        s_failed[familyKey + "|" + backend] = why;
    }

    public static void ForgetFailuresForTests() => s_failed.Clear();

    /// <summary>One state's values as the emitted HLSL computes them (Probe).</summary>
    public readonly record struct ProbeValue(double[] Rates, int Fate, int Body, double MaxStep);

    /// <summary>#2162 — evaluate the emitted functions on <paramref name="states"/> (Dimension each)
    /// with <paramref name="paramValues"/>, at time <paramref name="t"/>, on <paramref name="kernel"/>
    /// in fp32, or fp64 when <paramref name="single"/> is false (#2163): the pointwise check against
    /// the CPU delegate, before any integration. Null on failure (kernel.LastError says why) or when
    /// the system has no GPU form.</summary>
    public static ProbeValue[]? Probe(IOdeTraceKernel kernel, UserSystemModel m, double[] states, int count,
        double[] paramValues, double t, double timeCap, double stepCap, CancellationToken ct = default, bool single = true)
    {
        var info = For(m);
        if (info.ProbeFamily is not { } fam) return null;
        int dim = m.Dimension;
        var fp = new double[ParamBase + paramValues.Length + 1];
        fp[0] = timeCap; fp[1] = stepCap;
        Array.Copy(paramValues, 0, fp, ParamBase, paramValues.Length);
        fp[^1] = t;
        var r = kernel.Trace(new OdeJob
        {
            Family = fam, FamilyParams = fp, Count = count, Single = single, MaxSteps = 1, InitialStep = 1e-6,
            Launches = (first, n, dst) => Array.Copy(states, first * dim, dst, 0, n * dim),
        }, ct);
        if (r == null) return null;
        int nch = fam.Channels;
        var outv = new ProbeValue[count];
        for (int i = 0; i < count; i++)
        {
            var rates = new double[dim];
            for (int k = 0; k < dim; k++) rates[k] = r.Channels[i * nch + k];
            outv[i] = new ProbeValue(rates, (int)r.Channels[i * nch + dim], (int)r.Channels[i * nch + dim + 1], r.Channels[i * nch + dim + 2]);
        }
        return outv;
    }
}
