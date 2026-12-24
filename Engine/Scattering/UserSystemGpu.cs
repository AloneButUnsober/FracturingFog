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
//   • #2249 — attractor rules, 'section every' and maps (#2165) run on the template's FAM_CHECK_STATE,
//     FAM_MAXSTEP_CH and FAM_MAP hooks. The trajectory's settle state (which ball it is in, since
//     when) and its sections (the period, taken from the launch state as the CPU takes it, and the
//     count) are channels, so a resumed pass carries them. FamInit makes the check the CPU makes at
//     the launch: section 0 is taken at t = 0 and the settle clock starts there when the launch is
//     inside a ball. FamCheck then mirrors UserSystemSystem.Classify line for line: exits, a state
//     that is not finite, the section test (t moves onto exactly k·period), the attractors in order
//     (first ball the state is in; another ball restarts the clock), the time limit. A map has no
//     integrator, rates of time or step cap: FamMap is the map lines with t = the iteration number,
//     and FP(0) and the job's step limit are the whole number of iterations.
//     In fp32 the two "has the time come" tests (a section, a settle time) use a tolerance of a few
//     float ulps instead of the CPU's 1e-9 / 1e-12: a landing step reaches k·period only to an ulp.
//     A system with none of these is written exactly as before, so its shader and its cached blob stay.
//   • #2235 — a fixed-step method (`method verlet|symplectic4|midpoint step ...`) runs on the template's FAM_FIXED hook:
//     FamStep mirrors FixedStepIntegrator (the drift and the kick are each written once, in a loop over the parts of a
//     step; the midpoint rule iterates as there, down to the rounding of the precision). FP(1) is then the step, and with
//     sections a channel holds the launch's own step, which divides its period. The chaos indicators and the Lagrangian
//     descriptor of such a system stay on the CPU.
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

    /// <summary>The GPU family of <paramref name="m"/> (built once per compiled system). #2149: with
    /// <paramref name="chaos"/>, the one that carries the variational equations and returns the chaos values.</summary>
    public static Info For(UserSystemModel m, bool chaos = false) => chaos ? s_chaos.GetValue(m, BuildChaos) : s_info.GetValue(m, Build);

    /// <summary>#2263 — the family for a launch's past: without the rules about the future (attractors, sections). The
    /// same one for a system that has none.</summary>
    private static OdeFamily PastFamily(UserSystemModel m, OdeFamily forward)
        => !HasState(m.System!) ? forward : s_past.GetValue(m, static m =>
        {
            string body = Emit(m, m.System!, out _, past: true);
            return new OdeFamily("UserSystem." + Hash(body), m.Dimension, 0, RealExpressionHlsl.Prelude + body + ProductionTail);
        });
    private static readonly ConditionalWeakTable<UserSystemModel, OdeFamily> s_past = new();

    private static readonly ConditionalWeakTable<UserSystemModel, Info> s_chaos = new();

    private static Info BuildChaos(UserSystemModel m)
    {
        var plain = For(m);
        if (plain.Family == null) return plain;
        if (IsFixed(m)) return new Info(null, null, FixedRefusal, 0);   // #2235
        if (m.TangentOrNull(out string? error) is not { } tangent) return new Info(null, null, error, 0);
        try
        {
            int n = m.N;
            string? Var(int k) => k == n ? null : $"FP({ParamBase + (k - n - 1)})";   // t is a state component or the iteration number
            var fam = TangentHlsl.With(plain.Family, tangent, Var, out int distinct);
            return new Info(fam, null, null, distinct);
        }
        catch (RealExpressionTooLargeException ex) { return new Info(null, null, "the variational equations are " + ex.Message, ex.Nodes); }
        catch (InvalidOperationException ex) { return new Info(null, null, "the variational equations have no GPU form: " + ex.Message, 0); }
    }

    private static Info Build(UserSystemModel m)
    {
        if (m.Error != null || m.System is not { } sys) return new Info(null, null, m.Error ?? "the system text does not parse", 0);
        try
        {
            string body = Emit(m, sys, out int distinct);
            string key = "UserSystem." + Hash(body);
            var fam = new OdeFamily(key, m.Dimension, StateChannels(sys), RealExpressionHlsl.Prelude + body + ProductionTailOf(m, sys));
            var probe = new OdeFamily(key + ".probe", m.Dimension, m.Dimension + ProbeExtra,
                RealExpressionHlsl.Prelude + body + ProbeTail(m, sys));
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

    /// <summary>#2249 — the outcome test keeps state between steps (settle clock, section count).</summary>
    private static bool HasState(RealSystem sys) => sys.Attractors.Count > 0 || sys.SectionEvery != null;

    /// <summary>#2249 — channels of a system: [ball, since] with attractors, then [period, count] with
    /// sections; none for a system with neither.</summary>
    private static int StateChannels(RealSystem sys) => (sys.Attractors.Count > 0 ? 2 : 0) + (sys.SectionEvery == null ? 0 : sys.Method == RealSystemMethod.Adaptive ? 2 : 3);

    /// <summary>#2235 — the system steps with a fixed-step method.</summary>
    private static bool IsFixed(UserSystemModel m) => m.Method >= ScatterMethod.Verlet;
    private const string FixedRefusal = "chaos indicators and Lagrangian descriptors of a fixed-step method run on the CPU";

    /// <summary>#2249 — the first section channel (the period; the count follows).</summary>
    private static int SectionChannel(RealSystem sys) => sys.Attractors.Count > 0 ? 2 : 0;

    private static string Emit(UserSystemModel m, RealSystem sys, out int distinct, bool past = false)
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

        // Rates (a map's lines, #2249: the next state, and they may read t, the iteration number).
        sb.Append(m.IsMap ? "void UsMap(REAL y[DIM], REAL t, out REAL dy[DIM])\n{\n" : "void UsDeriv(REAL y[DIM], out REAL dy[DIM])\n{\n");
        var targets = new string[n];
        for (int k = 0; k < n; k++) targets[k] = $"dy[{k}]";
        string rates = RealExpressionHlsl.Emit(sys.Rates, targets, k => Var(k, m.IsMap), "ur", "    ", out distinct);
        sb.Append(rates);
        if (m.CarriesTime) sb.Append($"    dy[{n}] = (REAL)1;\n");
        sb.Append("}\n\n");

        // Exit rules, then the non-finite state, then the time limit (UserSystemSystem.Classify).
        bool state = HasState(sys) && !past;   // #2263
        sb.Append(state ? "int UsExits(REAL y[DIM], REAL t, out int body)\n{\n    body = -1;\n"
                        : "int UsClassify(REAL y[DIM], REAL t, out int body)\n{\n    body = -1;\n");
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
        if (!state) sb.Append($"    if (t >= FP(0)) {{ body = {TimeLimitBody}; return 3; }}\n");
        sb.Append("    return 0;\n}\n\n");
        if (state) EmitState(sb, m, sys, Var, ref distinct);
        if (m.IsMap) return sb.ToString();   // no integrator, no step cap

        // #2353 — double functions are software (SoftDoubleSource) and FXC inlines every call: with a sine and a cosine in
        // each of the seven stages it took two minutes (Driven Pendulum). A system whose rates call one therefore takes
        // the template's loop over the stages, with the rates written once (5 s). Others keep the unrolled step, which
        // runs 10 to 40 % faster in fp64 (GT 710).
        if (!IsFixed(m) && s_software.IsMatch(rates)) sb.Append("#if DBL\n#define FAM_STAGE_LOOP 1\n#endif\n");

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
            sb.Append($"    REAL rest = FP(0) - t;\n    if (rest > (REAL)0 && {Lands(m)}) h = rest;\n");
        sb.Append("    return h;\n}\n");
        if (IsFixed(m)) EmitFixed(sb, m, sys, k => Var(k, false));
        return sb.ToString();
    }

    /// <summary>The test that the rest to a landing time is the step to take. #2235: a fixed step may be stretched by
    /// rounding, so that no sliver of a step is left after it.</summary>
    private static string Lands(UserSystemModel m) => IsFixed(m) ? "rest <= h * ((REAL)1 + RLX(1e-9L, 1e-6f))" : "rest < h";

    /// <summary>#2235 — FamStep of a fixed-step method (FixedStepIntegrator's Split and Midpoint).</summary>
    private static void EmitFixed(StringBuilder sb, UserSystemModel m, RealSystem sys, Func<int, string?> var)
    {
        int n = m.N;
        sb.Append("#define FAM_FIXED 1\n");
        if (m.Method == ScatterMethod.Midpoint)
        {
            sb.Append(MidpointStep.Replace("$CLOCK", m.CarriesTime ? $"y[{n}] = t;" : ""));
            return;
        }
        void Half(string name, int[] index, string prefix)
        {
            sb.Append($"void {name}(REAL y[DIM], out REAL dy[DIM])\n{{\n    [unroll] for (int i = 0; i < DIM; i++) dy[i] = (REAL)0;\n");
            if (index.Length > 0)
                sb.Append(RealExpressionHlsl.Emit(Array.ConvertAll(index, k => sys.Rates[k]), Array.ConvertAll(index, k => $"dy[{k}]"), var, prefix, "    ", out _));
            sb.Append("}\n");
        }
        Half("UsDrift", m.DriftIndex, "uv");
        Half("UsKick", m.KickIndex, "uf");
        var w = FixedStepIntegrator.Weights(m.Method);
        string L(double v) => $"RL({v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)})";
        sb.Append(w.Length == 1 ? "REAL UsWeight(int i) { return i == 0 ? (REAL)1 : (REAL)0; }\n"
            : $"REAL UsWeight(int i) {{ return i < 0 || i >= {w.Length} ? (REAL)0 : i == {w.Length / 2} ? {L(w[w.Length / 2])} : {L(w[0])}; }}\n");
        sb.Append($"bool FamStep(REAL y[DIM], REAL t, REAL h, out REAL yn[DIM])\n{{\n    REAL d[DIM];\n    [unroll] for (int j = 0; j < DIM; j++) yn[j] = y[j];\n" +
                  (m.CarriesTime ? $"    yn[{n}] = t;   // the compensated sum, not the state's own\n" : "") +
                  $"    [loop] for (int i = 0; i <= {w.Length}; i++)\n    {{\n        UsDrift(yn, d);\n" +
                  "        REAL c = RL(0.5) * (UsWeight(i - 1) + UsWeight(i)) * h, k = UsWeight(i) * h;\n");
        foreach (int j in m.DriftIndex) sb.Append($"        yn[{j}] += c * d[{j}];\n");
        sb.Append($"        if (i < {w.Length})\n        {{\n");
        if (m.CarriesTime) sb.Append($"            yn[{n}] += RL(0.5) * k;\n");
        sb.Append("            UsKick(yn, d);\n");
        foreach (int j in m.KickIndex) sb.Append($"            yn[{j}] += k * d[{j}];\n");
        if (m.CarriesTime) sb.Append($"            yn[{n}] += RL(0.5) * k;\n");
        sb.Append("        }\n    }\n    bool ok = true;\n    [unroll] for (int e = 0; e < DIM; e++) if (!Finite(yn[e])) ok = false;\n    return ok;\n}\n");
    }

    private const string MidpointStep = """
bool FamStep(REAL y[DIM], REAL t, REAL h, out REAL yn[DIM])
{
    REAL k[DIM], d[DIM];
    $CLOCK
    [unroll] for (int j = 0; j < DIM; j++) { k[j] = (REAL)0; yn[j] = y[j]; }
    REAL last = RL(1e30), change = RL(1e30);
    bool ok = true;
    [loop] for (int it = 0; it < 100; it++)
    {
        [unroll] for (int a = 0; a < DIM; a++) yn[a] = y[a] + RL(0.5) * h * k[a];
        UsDeriv(yn, d);
        REAL size = (REAL)0, worst = (REAL)0, ratio = (REAL)0;
        [unroll] for (int i = 0; i < DIM; i++)
        {
            REAL e = abs(d[i] - k[i]) * h, own = abs(y[i]) + abs(d[i]) * h;
            if (!Finite(e)) ok = false;
            size = max(size, own);
            worst = max(worst, e);
            if (own > RL(1e-30)) ratio = max(ratio, e * RCP(own));
            k[i] = d[i];
        }
        if (!ok) break;
        change = size > RL(1e-30) ? worst * RCP(size) : (REAL)0;
        if (ratio <= RLX(4e-16L, 2.4e-7f) || (change <= RLX(1e-10L, 1e-5f) && ratio >= last)) break;
        last = ratio;
    }
    if (!(change <= RLX(1e-10L, 1e-5f))) ok = false;
    [unroll] for (int m = 0; m < DIM; m++) yn[m] = y[m] + h * k[m];
    return ok;
}

""";

    /// <summary>#2249 — the settle clock and the sections: UsInside (the first ball the state is in),
    /// UsStart (the check at the launch) and UsCheck (the whole outcome test).</summary>
    private static void EmitState(StringBuilder sb, UserSystemModel m, RealSystem sys, Func<int, bool, string?> var, ref int distinct)
    {
        int n = m.N, sc = SectionChannel(sys);
        bool sections = sys.SectionEvery != null, attractors = sys.Attractors.Count > 0;
        if (attractors)
        {
            var outs = new List<RealExpression>();
            foreach (var a in sys.Attractors) { outs.Add(a.DistanceSquared); outs.Add(a.Radius); outs.Add(a.SettleTime); }
            sb.Append("// #2249 — the first attractor whose ball holds the state (-1: none), its settle time and its fate.\n");
            sb.Append("int UsInside(REAL y[DIM], REAL t, out REAL need, out int fate)\n{\n    need = (REAL)0; fate = -1;\n");
            var names = new string[outs.Count];
            for (int i = 0; i < names.Length; i++) { names[i] = $"ua{i}"; sb.Append($"    REAL ua{i};\n"); }
            sb.Append(RealExpressionHlsl.Emit(outs, names, k => var(k, true), "ub", "    ", out int da));
            distinct = Math.Max(distinct, da);
            for (int k = 0; k < sys.Attractors.Count; k++)
                sb.Append($"    if (ua{3 * k + 1} > (REAL)0 && Finite(ua{3 * k}) && ua{3 * k} <= ua{3 * k + 1} * ua{3 * k + 1}) " +
                          $"{{ need = ua{3 * k + 2}; fate = {Math.Min(sys.Attractors[k].Ordinal, RealSystem.MaxFate)}; return {k}; }}\n");
            sb.Append("    return -1;\n}\n\n");
        }

        // The check at the launch (the host has already seen that nothing ends the trace there).
        sb.Append("void UsStart(REAL y[DIM], inout REAL ch[NCH])\n{\n");
        if (attractors)
            sb.Append("    REAL need; int fate;\n    ch[0] = (REAL)(float)UsInside(y, (REAL)0, need, fate);\n    ch[1] = (REAL)0;\n");
        if (sections)
        {
            sb.Append("    REAL us;\n");
            sb.Append(RealExpressionHlsl.Emit(new[] { sys.SectionEvery! }, new[] { "us" }, k => k == n ? "(REAL)0" : var(k, true), "uq", "    ", out int ds));
            distinct = Math.Max(distinct, ds);
            sb.Append($"    ch[{sc}] = us;\n    ch[{sc + 1}] = (REAL)1;   // section 0, at the launch\n");
            if (IsFixed(m))   // #2235: UserSystemScene.SectionStep
                sb.Append($"    ch[{sc + 2}] = R_div(us, max((REAL)1, R_ceil(R_div(us, FP(1)) * ((REAL)1 - RLX(1e-9L, 1e-6f)))));\n");
        }
        sb.Append("}\n\n");

        sb.Append("int UsCheck(REAL y[DIM], inout REAL t, inout REAL ch[NCH], out int body)\n{\n    int f = UsExits(y, t, body);\n    if (f != 0) return f;\n");
        string pad = "    ";
        if (sections)
        {
            sb.Append($"    REAL next = ch[{sc + 1}] * ch[{sc}];\n");
            sb.Append("    if (t >= next - RLX(1e-9L, 5e-7f) * max((REAL)1, abs(next)))\n    {\n");
            sb.Append($"        t = next;   // land exactly\n        ch[{sc + 1}] += (REAL)1;\n");
            pad = "        ";
        }
        if (attractors)
        {
            sb.Append(pad).Append("REAL need; int fate;\n");
            sb.Append(pad).Append("int k = UsInside(y, t, need, fate);\n");
            sb.Append(pad).Append("REAL kr = (REAL)(float)k;\n");
            sb.Append(pad).Append("if (kr != ch[0]) { ch[0] = kr; ch[1] = t; }\n");
            sb.Append(pad).Append("if (k >= 0 && (!(need > (REAL)0) || t - ch[1] >= need * ((REAL)1 - RLX(1e-12L, 1e-6f)) - RLX(0.0L, 2.5e-7f) * t)) { body = fate; return 2; }\n");
        }
        if (sections) sb.Append("    }\n");
        sb.Append($"    if (t >= FP(0)) {{ body = {TimeLimitBody}; return 3; }}\n    return 0;\n}}\n\n");
    }

    /// <summary>The functions that cost FXC most in double.</summary>
    private static readonly System.Text.RegularExpressions.Regex s_software =
        new(@"US_(a?(sin|cos|tan)h?|atan2|exp|log|pow)\(", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private const string ProductionTail = """

void FamDeriv(REAL y[DIM], out REAL dy[DIM]) { UsDeriv(y, dy); }
void FamInit(REAL y[DIM], inout REAL ch[NCH]) { }
void FamObserve(REAL y[DIM], REAL h, inout REAL ch[NCH]) { }
int FamClassify(REAL y[DIM], REAL t, REAL ch[NCH], out int body) { return UsClassify(y, t, body); }
""";

    /// <summary>#2249 — the template hooks of a system: as before without attractors, sections or a map.</summary>
    private static string ProductionTailOf(UserSystemModel m, RealSystem sys)
    {
        bool state = HasState(sys);
        if (!state && !m.IsMap) return ProductionTail;
        var sb = new StringBuilder("\n");
        if (m.IsMap) sb.Append("#define FAM_MAP 1\nvoid FamMap(REAL y[DIM], REAL t, out REAL yn[DIM]) { UsMap(y, t, yn); }\n");
        else sb.Append("void FamDeriv(REAL y[DIM], out REAL dy[DIM]) { UsDeriv(y, dy); }\n");
        sb.Append(state ? "void FamInit(REAL y[DIM], inout REAL ch[NCH]) { UsStart(y, ch); }\n" : "void FamInit(REAL y[DIM], inout REAL ch[NCH]) { }\n");
        sb.Append("void FamObserve(REAL y[DIM], REAL h, inout REAL ch[NCH]) { }\n");
        if (state) sb.Append("#define FAM_CHECK_STATE 1\nint FamCheck(REAL y[DIM], inout REAL t, inout REAL ch[NCH], out int body) { return UsCheck(y, t, ch, body); }\n");
        else sb.Append("int FamClassify(REAL y[DIM], REAL t, REAL ch[NCH], out int body) { return UsClassify(y, t, body); }\n");
        if (sys.SectionEvery != null)
        {
            int sc = SectionChannel(sys);
            // #2235: a fixed step is the launch's own, and the time limit still cuts it.
            string own = IsFixed(m) ? $"    REAL h = min(ch[{sc + 2}], FamMaxStepT(y, t));\n" : "    REAL h = FamMaxStepT(y, t);\n";
            sb.Append("#define FAM_MAXSTEP_CH 1\nREAL FamMaxStepCh(REAL y[DIM], REAL t, REAL ch[NCH])\n{\n" + own +
                      $"    REAL rest = ch[{sc + 1}] * ch[{sc}] - t;   // land on the next section time\n" +
                      $"    if (rest > (REAL)0 && {Lands(m)}) h = rest;\n    return h;\n}}\n");
        }
        return sb.ToString();
    }

    /// <summary>Probe channels after the rates: exit result, body, step cap, ball, settle time, period.</summary>
    private const int ProbeExtra = 6;

    // The probe: channels = the rates (a map: the next state), the outcome test's result and body, the
    // step cap, and with #2249 the ball the state is in, its settle time and the section period, at the
    // launch state and the time FP(ParamBase + params); then stop after one step. The outcome test is
    // a first check (no settle clock running), so a ball counts only when its settle time is zero.
    private static string ProbeTail(UserSystemModel m, RealSystem sys)
    {
        string t = $"FP({ParamBase + sys.Params.Count})";
        bool state = HasState(sys);
        int sc = SectionChannel(sys);
        string rates = m.IsMap ? $"UsMap(y, {t}, dy);" : "UsDeriv(y, dy);";
        bool attractors = sys.Attractors.Count > 0;
        string classify = !state ? $"UsClassify(y, {t}, b);"
            : $"UsExits(y, {t}, b);\n" +
              (attractors ? "    if (f == 0 && ball >= 0 && !(need > (REAL)0)) { b = ballFate; f = 2; }\n" : "") +
              $"    if (f == 0 && {t} >= FP(0)) {{ b = {TimeLimitBody}; f = 3; }}";
        string cap = m.IsMap ? "(REAL)0" : $"FamMaxStepT(y, {t})";
        string inside = attractors
            ? $"REAL need; int ballFate;\n    int ball = UsInside(y, {t}, need, ballFate);\n    ch[DIM + 3] = (REAL)(float)ball;\n    ch[DIM + 4] = need;"
            : "ch[DIM + 3] = (REAL)(-1);\n    ch[DIM + 4] = (REAL)0;";
        string period = sys.SectionEvery != null
            ? $"REAL st[NCH];\n    [unroll] for (int j = 0; j < NCH; j++) st[j] = (REAL)0;\n    UsStart(y, st);\n    ch[DIM + 5] = st[{sc}];"
            : "ch[DIM + 5] = (REAL)0;";
        string step = m.IsMap
            ? "#define FAM_MAP 1\nvoid FamMap(REAL y[DIM], REAL t, out REAL yn[DIM]) { UsMap(y, t, yn); }"
            : "void FamDeriv(REAL y[DIM], out REAL dy[DIM]) { UsDeriv(y, dy); }";
        return $$"""

{{step}}
void FamInit(REAL y[DIM], inout REAL ch[NCH])
{
    REAL dy[DIM];
    {{rates}}
    [unroll] for (int i = 0; i < DIM; i++) ch[i] = dy[i];
    {{inside}}
    int b;
    int f = {{classify}}
    ch[DIM] = (REAL)(float)f;
    ch[DIM + 1] = (REAL)(float)b;
    ch[DIM + 2] = {{cap}};
    {{period}}
}
void FamObserve(REAL y[DIM], REAL h, inout REAL ch[NCH]) { }
int FamClassify(REAL y[DIM], REAL t, REAL ch[NCH], out int body) { body = -1; return 3; }
""";
    }

    /// <summary>The family constants for <paramref name="scene"/>: time limit (a map: its whole number of
    /// iterations, #2249), step cap, params.</summary>
    public static double[] FamilyParams(UserSystemScene scene)
    {
        var p = new double[ParamBase + scene.ParamValues.Length];
        p[0] = scene.Model.IsMap ? scene.MapIterations : scene.TimeCap;
        p[1] = scene.Settings.IsFixedStep ? scene.Settings.FixedStep : scene.StepCap;   // #2235
        Array.Copy(scene.ParamValues, 0, p, ParamBase, scene.ParamValues.Length);
        return p;
    }

    /// <summary>The frame job of <paramref name="scene"/> in fp32 (<paramref name="single"/>) or fp64,
    /// or null with the refusal. #2149: <paramref name="chaos"/> as in <see cref="For"/>. #2263: or with
    /// the Lagrangian descriptor (not both).</summary>
    public static OdeJobTemplate? Job(UserSystemScene scene, bool single, out string? refusal, bool chaos = false, LagrangianSettings? lagrangian = null)
    {
        var info = For(scene.Model, chaos);
        refusal = info.Refusal ?? (lagrangian != null && IsFixed(scene.Model) ? FixedRefusal : null);
        if (refusal != null) return null;
        if (info.Family == null) return null;
        var s = scene.Settings;
        // #2249 — a map runs its whole number of iterations, whatever the integrator's step budget is.
        int maxSteps = scene.Model.IsMap ? scene.MapIterations : s.MaxSteps;
        var job = new OdeJobTemplate(info.Family, FamilyParams(scene), s.RelTol, s.AbsTol, s.InitialStep, maxSteps, Single: single);
        var m = scene.Model;
        return lagrangian == null ? job
            : LagrangianHlsl.With(job, lagrangian, m.N, m.IsMap ? scene.MapIterations : scene.TimeCap, m.IsMap ? null : PastFamily(m, info.Family));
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
        return new UserSystemOutcome { Valid = true, Gate = gate, Classified = classified, Time = r.T[i], Steps = r.Steps[i], Chaos = r.ChaosOf(i) };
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
        var e0 = new UserSystemStart { Energy = double.NaN };
        if ((scene.Model.Energy != null || scene.Model.InvariantCount > 0) && scene.LaunchState(a, b, s)) e0 = scene.StartOf(s);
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

    /// <summary>One state's values as the emitted HLSL computes them (Probe). #2249: and the first
    /// attractor whose ball holds the state (-1: none) with its settle time, and the section period
    /// (0 without sections). A map's rates are the next state; its step cap is 0.</summary>
    public readonly record struct ProbeValue(double[] Rates, int Fate, int Body, double MaxStep, int Inside, double Settle, double Period);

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
            outv[i] = new ProbeValue(rates, (int)r.Channels[i * nch + dim], (int)r.Channels[i * nch + dim + 1], r.Channels[i * nch + dim + 2],
                (int)r.Channels[i * nch + dim + 3], r.Channels[i * nch + dim + 4], r.Channels[i * nch + dim + 5]);
        }
        return outv;
    }
}
