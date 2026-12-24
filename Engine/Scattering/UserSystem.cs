// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserSystem.cs (#2161, Physics DSL P1 — epic #2159)
//
// A whole dynamical system written as SYSTEM TEXT (Equations/RealSystem.cs: state, params, lets,
// equations or a potential / Hamiltonian shorthand, launch, init, forbid, exit rules, classify,
// maxstep), traced per pixel on the shared Dormand–Prince core (#1923) as the built-in basin families
// are. This file compiles a parsed system (one fused delegate for the equations, one for the exit
// rules; #2160) and supplies the IScatteringSystem and the per-pixel launch.
//
//   • Expression variables are [state..., t, params...]. Params are VARIABLES, not constants, so a
//     slider or an animation changes them without recompiling (the model is cached by text alone).
//   • When an equation reads t the integrator carries t as one more state variable (t' = 1), so
//     every Runge–Kutta stage sees its own time; otherwise t is the time travelled (Observe).
//   • Launch: the pixel sets the two launch variables, every other state variable starts at 0, the
//     inits run in order (non-finite = no launch; the solve form bisects as User Hamiltonian's
//     energy solve does), then any forbid rule that is true (or not a number) refuses the launch.
//   • Fates: after every accepted step the exit rules run in order; the first true one ends the
//     trace (fate = its number, or floor of its fate expression; a negative or non-finite fate keeps
//     going). At the time limit a classify rule gives the fate (round; negative = none), else the
//     launch is undecided. With classify the last step is shortened to land on the time limit.
//
// #2165 (P6) adds three things on the same family:
//   • attractor rules: a fate when the state stays within R of a point for a settle time. Exit rules
//     run first (every step); attractors after them, at every accepted step, or with `section every T`
//     only at t = 0, T, 2T, ... — MaxStep shortens the step that would pass a section time so the
//     integrator lands on it, which makes the periodic orbits of a driven flow fixed points of the
//     sampled (stroboscopic, Poincaré) map. The settle clock runs between checks and restarts when the
//     state leaves the ball or enters another one first in statement order.
//   • section samples can be collected (SectionTrace) for tests and the explainers to come (#2166).
//   • discrete maps (`x -> ...`): no integrator; every iteration evaluates the map lines together
//     from the old state, then the same fate checks run with t = the iteration number. The time limit
//     is the number of iterations.
// Settling onto attractors and stroboscopic sections are textbook (Guckenheimer & Holmes); FF claims
// nothing new. The checks are FF's own.
//
// #2235: a `method NAME step EXPR` line runs the system on a symplectic method with equal steps
// (FixedStepIntegrator.cs, which names the sources) instead of the adaptive pair, behind the same trace.
//
// "Open as user system" (Abstractions/Models/UserSystemConvert.cs) writes the sources of User
// Potential (#1994) and User Hamiltonian (#1997) as system text; golden tests hold the converted
// forms to the old renders.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

using FracturingFog.Interefaces;
using FracturingFog.Models;

namespace FracturingFog.Scattering;

/// <summary>#2161 — a compiled system text (cached by text).</summary>
public sealed class UserSystemModel
{
    public string? Error { get; }
    public RealSystem? System { get; }
    /// <summary>Declared state variables.</summary>
    public int N { get; }
    /// <summary>The integrator's dimension (N, plus t when an equation reads it).</summary>
    public int Dimension { get; }
    public bool CarriesTime { get; }
    /// <summary>Length of the expression variable vector: N + 1 (t) + params.</summary>
    public int VarCount { get; }
    /// <summary>#2165 — a discrete map (x -> ...), traced by iteration, not integration.</summary>
    public bool IsMap { get; }
    /// <summary>Distinct fates the exit and attractor rules can give (for colour spacing).</summary>
    public int FateCount { get; }
    public IReadOnlyList<string> Warnings { get; } = Array.Empty<string>();

    internal readonly RealSystemFunction Rates = null!;
    /// <summary>#2235 — the rates of one half alone, and the state variables they belong to (methods that split the state).</summary>
    internal readonly RealSystemFunction? Drifts, Kicks;
    internal readonly int[] DriftIndex = Array.Empty<int>(), KickIndex = Array.Empty<int>();
    /// <summary>#2235 — the text's method, its halves over the integrated state, and its step.</summary>
    internal readonly ScatterMethod Method;
    internal readonly byte[]? Halves;
    internal readonly Func<double[], double>? MethodStep;
    internal readonly RealSystemFunction? Exits;
    /// <summary>Per exit rule: output index of its condition, of its fate (-1 = the rule's number), and the number.</summary>
    internal readonly (int Cond, int Fate, int Ordinal)[] ExitLayout = Array.Empty<(int, int, int)>();
    internal readonly int ExitOutputs;
    /// <summary>#2165 — per attractor, outputs [3k] = squared distance, [3k+1] = radius, [3k+2] = settle time.</summary>
    internal readonly RealSystemFunction? Attractors;
    internal readonly int[] AttractorFates = Array.Empty<int>();
    internal readonly Func<double[], double>? SectionEvery;
    internal readonly Func<double[], double>? Classify, Energy, MaxStep;
    /// <summary>#2261 — the monitors as one function (ColorGen's m0..m7), or null.</summary>
    internal readonly RealSystemFunction? Monitors;
    /// <summary>#2261 — monitors the system declares.</summary>
    public int MonitorCount { get; }
    /// <summary>#2234 — the invariants as one function, outputs [2k] = value, [2k + 1] = the size of its terms; or null.</summary>
    internal readonly RealSystemFunction? Invariants;
    /// <summary>#2234 — invariants the system declares.</summary>
    public int InvariantCount { get; }
    internal readonly (int Index, Func<double[], double> Value, Func<double[], double>? Target, int Sign)[] Inits =
        Array.Empty<(int, Func<double[], double>, Func<double[], double>?, int)>();
    internal readonly Func<double[], double>[] Forbids = Array.Empty<Func<double[], double>>();
    internal readonly int LaunchA, LaunchB;
    /// <summary>#2167 — the third launch variable, or -1.</summary>
    internal readonly int LaunchC = -1;

    private UserSystemModel(string error) { Error = error; }

    /// <summary>#2258 — the system parses but is past the node budget of #2160 (Error then ends with
    /// the per-part breakdown, <see cref="RealSystemBudget"/>).</summary>
    public bool OverBudget { get; private init; }

    private UserSystemModel(RealSystem sys)
    {
        System = sys;
        N = sys.State.Count;
        IsMap = sys.IsMap;
        CarriesTime = sys.UsesTime;
        Dimension = sys.IntegratedDimension;
        VarCount = sys.Variables.Count;
        Warnings = sys.Warnings;
        Rates = RealSystemFunction.Compile(sys.Rates);
        if (sys.Exits.Count > 0)
        {
            var outs = new List<RealExpression>();
            var layout = new (int, int, int)[sys.Exits.Count];
            for (int k = 0; k < sys.Exits.Count; k++)
            {
                var e = sys.Exits[k];
                int cond = outs.Count; outs.Add(e.Condition);
                int fate = -1;
                if (e.Fate != null) { fate = outs.Count; outs.Add(e.Fate); }
                layout[k] = (cond, fate, e.Ordinal);
            }
            Exits = RealSystemFunction.Compile(outs);
            ExitLayout = layout;
            ExitOutputs = outs.Count;
        }
        if (sys.Attractors.Count > 0)
        {
            var outs = new List<RealExpression>();
            foreach (var a in sys.Attractors) { outs.Add(a.DistanceSquared); outs.Add(a.Radius); outs.Add(a.SettleTime); }
            Attractors = RealSystemFunction.Compile(outs);
            AttractorFates = sys.Attractors.Select(a => a.Ordinal).ToArray();
        }
        SectionEvery = sys.SectionEvery?.Compile();
        Method = sys.Method switch   // #2235
        {
            RealSystemMethod.Verlet => ScatterMethod.Verlet,
            RealSystemMethod.Symplectic4 => ScatterMethod.Symplectic4,
            RealSystemMethod.Midpoint => ScatterMethod.Midpoint,
            _ => ScatterMethod.DormandPrince,
        };
        MethodStep = sys.MethodStep?.Compile();
        if (sys.Halves is { } halves)
        {
            Halves = new byte[Dimension];
            for (int k = 0; k < Dimension; k++) Halves[k] = k < N ? halves[k] : PartitionHalf.Clock;
            DriftIndex = Enumerable.Range(0, N).Where(k => halves[k] == PartitionHalf.Drift).ToArray();
            KickIndex = Enumerable.Range(0, N).Where(k => halves[k] == PartitionHalf.Kick).ToArray();
            if (DriftIndex.Length > 0) Drifts = RealSystemFunction.Compile(DriftIndex.Select(k => sys.Rates[k]).ToArray());
            if (KickIndex.Length > 0) Kicks = RealSystemFunction.Compile(KickIndex.Select(k => sys.Rates[k]).ToArray());
        }
        bool anyExpression = sys.Exits.Any(e => e.Fate != null) || sys.Classify != null;
        FateCount = Math.Clamp(Math.Max(sys.Exits.Count + sys.Attractors.Count, anyExpression ? 4 : 1), 1, RealSystem.MaxFate + 1);
        Classify = sys.Classify?.Compile();
        Energy = sys.Energy?.Compile();
        MonitorCount = sys.Monitors.Count;
        if (MonitorCount > 0) Monitors = RealSystemFunction.Compile(sys.Monitors.Select(m => m.Value).ToList());
        InvariantCount = sys.Invariants.Count;
        if (InvariantCount > 0) Invariants = RealSystemFunction.Compile(sys.Invariants.SelectMany(m => new[] { m.Value, m.Size }).ToList());
        MaxStep = sys.MaxStep?.Compile();
        Inits = sys.Inits.Select(i => (i.Index, i.Value.Compile(), i.Target?.Compile(), i.Sign)).ToArray();
        Forbids = sys.Forbids.Select(f => f.Compile()).ToArray();
        LaunchA = sys.LaunchA; LaunchB = sys.LaunchB; LaunchC = sys.LaunchC;
    }

    private Tuple<double[], bool>? _keepsEnergy;
    /// <summary>#2265 — the system has an energy and the equations keep it with these params: its drift checks the
    /// integration. An energy too large to differentiate, or not finite at the sample states, is taken as kept.</summary>
    public bool KeepsEnergy(double[] paramValues)
    {
        if (System?.Energy == null) return false;
        if (_keepsEnergy is { } last && last.Item1.AsSpan().SequenceEqual(paramValues)) return last.Item2;
        bool keeps;
        try { keeps = RealSystemModelClass.KeepsEnergy(System, paramValues) ?? true; }
        catch (RealExpressionTooLargeException) { keeps = true; }
        _keepsEnergy = Tuple.Create((double[])paramValues.Clone(), keeps);
        return keeps;
    }

    private TangentModel? _tangent;
    private string? _tangentError;
    /// <summary>#2149 — the variational equations (a map: its tangent map), or null with
    /// <paramref name="error"/> when they are too large to compile.</summary>
    public TangentModel? TangentOrNull(out string? error)
    {
        error = Error ?? _tangentError;
        if (_tangent != null || error != null) return _tangent;
        try
        {
            var t = TangentModel.Of(System!);
            _ = t.Function;   // compile now, so a system past the budget is found here
            _tangent = t;
        }
        catch (RealExpressionTooLargeException ex) { error = _tangentError = "The variational equations are " + ex.Message; }
        return _tangent;
    }

    private static readonly ConcurrentDictionary<string, UserSystemModel> s_cache = new(StringComparer.Ordinal);

    /// <summary>The compiled model of <paramref name="text"/> (cached; an error model when it does not parse).</summary>
    public static UserSystemModel For(string? text)
    {
        text ??= "";
        if (s_cache.TryGetValue(text, out var m)) return m;
        if (s_cache.Count > 64) s_cache.Clear();
        return s_cache[text] = Build(text);
    }

    private static UserSystemModel Build(string text)
    {
        if (!RealSystem.TryParse(text, out var sys, out var err)) return new(err ?? "The system text does not parse.");
        try { return new(sys!); }
        catch (RealExpressionTooLargeException ex)
        {
            return new("The system is " + ex.Message + Environment.NewLine + RealSystemBudget.Of(sys!).Describe()) { OverBudget = true };   // #2258
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { return new("Could not compile: " + ex.Message); }
    }
}

/// <summary>#2161 — the equations and exit rules of a <see cref="UserSystemModel"/>, for <see cref="ScatteringIntegrator"/>.</summary>
public struct UserSystemSystem : IScatteringSystem
{
    public UserSystemModel Model;
    /// <summary>Expression variables [state, t, params] (params filled by the scene); per thread.</summary>
    public double[] Vars;
    /// <summary>Outputs scratch (≥ max(N, exit outputs)); per thread.</summary>
    public double[] Out;
    public double TimeCap, StepCap;
    /// <summary>Shorten the last step to land on the time limit (with classify).</summary>
    public bool ClipToCap;
    public double Time;
    public int Gate;
    /// <summary>#2165 — the section period (0: no sections; attractors are checked at every step).</summary>
    public double SectionPeriod;
    /// <summary>#2165 — sections taken so far, and the time of the next one (k·period, not accumulated).</summary>
    public long Sections;
    public double NextSection;
    /// <summary>#2165 — the attractor the state is in at the last check (-1: none), and since when.</summary>
    public int SettleIn;
    public double SettleSince;
    /// <summary>#2165 — when set, every section sample is added as [t, state...]; the trace ends (undecided)
    /// once <see cref="SectionLimit"/> samples are in (0: no limit).</summary>
    public List<double[]>? SectionSink;
    public int SectionLimit;
    /// <summary>#2166 — when set, the launch and every accepted state are recorded as [state..., t]
    /// (t the integrated time, or the iteration number for a map): the Math Plane path.</summary>
    public ScatterPathRecorder? Path;
    public double[]? PathBuf;
    /// <summary>#2263 — no attractor rules (the launch's past).</summary>
    public bool ExitsOnly;

    public readonly int Dimension => Model.Dimension;

    /// <summary>#2166 — record <paramref name="s"/> and the current time on <see cref="Path"/>.</summary>
    public readonly void RecordPath(ReadOnlySpan<double> s)
    {
        if (Path == null || PathBuf == null) return;
        int n = Model.N;
        for (int k = 0; k < n; k++) PathBuf[k] = s[k];
        PathBuf[n] = Model.CarriesTime ? s[n] : Time;
        Path.Record(PathBuf);
    }

    private readonly void Load(ReadOnlySpan<double> s)
    {
        int n = Model.N;
        var v = Vars;
        for (int k = 0; k < n; k++) v[k] = s[k];
        v[n] = Model.CarriesTime ? s[n] : Time;
    }

    public readonly void Derivative(ReadOnlySpan<double> s, Span<double> ds)
    {
        Load(s);
        Model.Rates.Evaluate(Vars, Out);
        int n = Model.N;
        for (int i = 0; i < n; i++) ds[i] = Out[i];
        if (Model.CarriesTime) ds[n] = 1.0;
    }

    /// <summary>#2235 — one half's rates.</summary>
    public readonly void Part(ReadOnlySpan<double> s, Span<double> ds, bool kick)
    {
        var f = kick ? Model.Kicks : Model.Drifts;
        if (f != null)
        {
            Load(s);
            f.Evaluate(Vars, Out);
            var index = kick ? Model.KickIndex : Model.DriftIndex;
            for (int i = 0; i < index.Length; i++) ds[index[i]] = Out[i];
        }
        if (!kick && Model.CarriesTime) ds[Model.N] = 1.0;
    }

    /// <summary>True for a condition value: non-zero and a number.</summary>
    internal static bool Truth(double v) => v != 0 && !double.IsNaN(v);

    public ScatterFate Classify(ReadOnlySpan<double> s, out int body)
    {
        body = -1;
        Load(s);
        if (Model.Exits is { } exits)
        {
            exits.Evaluate(Vars, Out);
            foreach (var (cond, fate, ordinal) in Model.ExitLayout)
            {
                if (!Truth(Out[cond])) continue;
                double g = fate < 0 ? ordinal : Math.Floor(Out[fate]);
                if (g >= 0 && double.IsFinite(g)) { Gate = (int)Math.Min(g, RealSystem.MaxFate); return ScatterFate.Escaped; }
            }
        }
        for (int k = 0; k < Model.N; k++) if (!double.IsFinite(s[k])) { Gate = -1; return ScatterFate.Undecided; }

        // #2165 — sections and attractors (see the file header).
        bool check = true;
        if (SectionPeriod > 0)
        {
            check = Time >= NextSection - 1e-9 * Math.Max(1.0, Math.Abs(NextSection));
            if (check)
            {
                Time = NextSection;   // land exactly (MaxStep aimed here)
                if (!Model.CarriesTime) Vars[Model.N] = Time;
                Sections++;
                NextSection = Sections * SectionPeriod;
            }
        }
        if (check && !ExitsOnly && Model.Attractors is { } att)
        {
            att.Evaluate(Vars, Out);
            int inside = -1;
            for (int k = 0; k < Model.AttractorFates.Length; k++)
            {
                double r = Out[3 * k + 1];
                if (r > 0 && Out[3 * k] <= r * r) { inside = k; break; }   // NaN distance or radius: outside
            }
            if (inside != SettleIn) { SettleIn = inside; SettleSince = Time; }
            if (inside >= 0)
            {
                double need = Out[3 * inside + 2];
                if (!(need > 0) || Time - SettleSince >= need * (1 - 1e-12))
                {
                    Gate = Math.Min(Model.AttractorFates[inside], RealSystem.MaxFate);
                    return ScatterFate.Escaped;
                }
            }
        }
        if (check && SectionPeriod > 0 && SectionSink is { } sink)
        {
            var row = new double[Model.N + 1];
            row[0] = Model.CarriesTime ? s[Model.N] : Time;
            for (int k = 0; k < Model.N; k++) row[k + 1] = s[k];
            sink.Add(row);
            if (SectionLimit > 0 && sink.Count >= SectionLimit) { Gate = -1; return ScatterFate.Undecided; }
        }
        return Time >= TimeCap ? ScatterFate.Undecided : ScatterFate.Running;
    }

    public readonly double MaxStep(ReadOnlySpan<double> s)
    {
        double h = StepCap;
        if (Model.MaxStep is { } ms)
        {
            Load(s);
            double v = ms(Vars);
            if (v > 0 && v < h) h = v;   // not positive / not a number: ignored
        }
        if (ClipToCap)
        {
            double rest = TimeCap - Time;
            if (rest > 0 && rest < h) h = rest;
        }
        if (SectionPeriod > 0)
        {
            double rest = NextSection - Time;   // #2165: land on the next section time
            if (rest > 0 && rest < h) h = rest;
        }
        return h;
    }

    public void Observe(ReadOnlySpan<double> s, double h)
    {
        Time += h;
        if (Path != null) RecordPath(s);
    }
}

/// <summary>#2161 — one launch's outcome.</summary>
public readonly struct UserSystemOutcome
{
    /// <summary>False where the point is not a launch (an init not a number, a forbid rule, no root).</summary>
    public bool Valid { get; init; }
    /// <summary>The fate (0..15), or -1 undecided.</summary>
    public int Gate { get; init; }
    /// <summary>True when the fate came from the classify rule at the time limit.</summary>
    public bool Classified { get; init; }
    public double Time { get; init; }
    public int Steps { get; init; }
    /// <summary>#2257 — true when the system declares an energy, so <see cref="EnergyDrift"/> is measured.</summary>
    public bool HasDrift { get; init; }
    /// <summary>#2257 — the relative change of the declared energy from launch to outcome,
    /// |E_end − E_0| / max(|E_0|, 1e-12) (NaN when the end energy is not a number).</summary>
    public double EnergyDrift { get; init; }
    /// <summary>#2261 — the first eight state variables where the launch ended, and the declared
    /// monitors there (a monitor that is not a number is 0). Zero for a launch-volume cell, which
    /// keeps only its fate and time.</summary>
    public OutcomeVector State { get; init; }
    /// <summary>#2262 — <see cref="State"/> was filled (not a launch-volume cell).</summary>
    public bool HasState { get; init; }
    public OutcomeVector Monitors { get; init; }
    /// <summary>#2234 — true when the system declares invariants, so the drifts below are measured.</summary>
    public bool HasInvariants { get; init; }
    /// <summary>#2234 — per declared invariant I: |I_end − I_0| over the larger of the sizes of its terms at the two ends
    /// (<see cref="RealSystemInvariant.Size"/>); NaN when a value is not a number.</summary>
    public OutcomeVector InvariantDrifts { get; init; }
    /// <summary>#2234 — the largest of <see cref="InvariantDrifts"/> (NaN when one is not a number).</summary>
    public double InvariantDrift { get; init; }
    /// <summary>#2149 — the chaos indicators, when the trace carried the tangent vector (null: it did not).</summary>
    public ChaosValues? Chaos { get; init; }
}

/// <summary>#2234 — what a launch started with: its energy (NaN: none declared) and its invariants with the sizes
/// of their terms, to measure the drifts from.</summary>
public struct UserSystemStart
{
    public double Energy;
    public OutcomeVector Values, Sizes;
}

/// <summary>#2161 — one User System scene, built from <see cref="FractalParameters"/>.</summary>
public sealed class UserSystemScene : ILaunchMap
{
    public UserSystemModel Model { get; }
    /// <summary>Param values in declaration order: slot k (0-7) when finite, else the declared value.</summary>
    public double[] ParamValues { get; }
    /// <summary>#2265 — <see cref="UserSystemModel.KeepsEnergy"/> at this scene's params.</summary>
    public bool KeepsEnergy => Model.KeepsEnergy(ParamValues);
    public double TimeCap { get; }
    public double StepCap { get; }
    /// <summary>#2165 — a map's time limit: a whole number of iterations, at least one.</summary>
    public int MapIterations => (int)Math.Max(1.0, Math.Floor(TimeCap));
    public ScatterSettings Settings { get; }
    /// <summary>#2167 — the third launch variable's value in a 2D view (<see cref="FractalParameters.UserSysLaunchC"/>);
    /// unused by a 2D launch. A launch volume passes its own value per cell (<see cref="Trace3"/>).</summary>
    public double LaunchCValue { get; }
    /// <summary>#2257 — the colouring: per-fate overrides (<c>UserSysFateColors</c>), the no-fate colour,
    /// what the colour shows, the fate shading by time and the channel scale.</summary>
    public uint?[] FateColours { get; }
    public uint NoFateColour { get; }
    public UserSystemColourBy ColourBy { get; }
    public double ShadeByTime { get; }
    public double ChannelScale { get; }
    /// <summary>#2262 — hue = fate, brightness = channel; and the state variable of the Final angle colouring.</summary>
    public bool ShadeFates { get; }
    public int AngleState { get; }
    /// <summary>#2234 — the exponent the Lyapunov colouring shows (0 = the sum of the spectrum).</summary>
    public int Exponent { get; }

    [ThreadStatic] private static double[]? t_vars, t_out;

    public UserSystemScene(FractalParameters p)
    {
        Model = UserSystemModel.For(p.UserSysText);
        var ps = Model.System?.Params ?? (IReadOnlyList<RealSystemParam>)Array.Empty<RealSystemParam>();
        ParamValues = new double[ps.Count];
        for (int k = 0; k < ps.Count; k++)
        {
            double v = k < RealSystem.ParamSlots ? p.GetUserSysSlot(k) : double.NaN;
            ParamValues[k] = double.IsFinite(v) ? v : ps[k].Value;
        }
        TimeCap = double.IsFinite(p.UserSysMaxTime) ? Math.Clamp(p.UserSysMaxTime, 1e-3, 100000.0) : 200.0;
        StepCap = double.IsFinite(p.UserSysMaxStep) ? Math.Clamp(p.UserSysMaxStep, 1e-6, 10.0) : 0.25;
        double tol = double.IsFinite(p.UserSysTolerance) ? Math.Clamp(p.UserSysTolerance, 1e-13, 1e-3) : 1e-8;
        double h0 = double.IsFinite(p.UserSysInitialStep) ? Math.Clamp(p.UserSysInitialStep, 1e-9, 10.0) : 0.05;
        int budget = Math.Clamp(p.UserSysStepBudget, 1000, 100_000_000);
        Settings = new ScatterSettings
        {
            RelTol = tol, AbsTol = tol * 1e-3, MaxSteps = budget, InitialStep = h0,
            Method = Model.Method, Halves = Model.Halves, FixedStep = Model.MethodStep == null ? 0.0 : MethodStepAt(Model),   // #2235
        }.Checked(p.IntegrationCheck);
        LaunchCValue = double.IsFinite(p.UserSysLaunchC) ? p.UserSysLaunchC : 0.0;
        FateColours = UserSystemFatePalette.ParseList(p.UserSysFateColors);
        NoFateColour = UserSystemFatePalette.NoFateFor(p.UserSysNoFateColor);
        ColourBy = Enum.IsDefined(p.UserSysColourBy) ? p.UserSysColourBy : UserSystemColourBy.Fate;
        ShadeByTime = double.IsFinite(p.UserSysShadeByTime) ? Math.Clamp(p.UserSysShadeByTime, 0.0, 1.0) : 0.75;
        ChannelScale = double.IsFinite(p.UserSysChannelScale) ? Math.Clamp(p.UserSysChannelScale, 0.01, 100.0) : 1.0;
        ShadeFates = p.PhysicsShadeFates;
        AngleState = p.PhysicsAngleState;
        Exponent = Math.Clamp(p.PhysicsLyapunovIndex, 0, OutcomeVector.Length);
    }

    public static UserSystemScene Build(FractalParameters p) => new(p);

    /// <summary>#2235 — the method's step is not a positive number with these params: no launch is integrated.</summary>
    public bool NoStep => Settings.IsFixedStep && !(Settings.FixedStep > 0);

    /// <summary>#2235 — the text's fixed step with this scene's params, at most <see cref="StepCap"/>; NaN when it is not a
    /// positive number (no launch is then integrated).</summary>
    private double MethodStepAt(UserSystemModel m)
    {
        var v = new double[m.VarCount];
        for (int k = 0; k < ParamValues.Length; k++) v[m.N + 1 + k] = ParamValues[k];
        double h = m.MethodStep!(v);
        return h > 0 && double.IsFinite(h) ? Math.Min(h, StepCap) : double.NaN;
    }

    /// <summary>#2235 — the fixed step for sections every <paramref name="period"/>: the largest one that divides the period
    /// and is no longer than the text's, so every step of the orbit is the same.</summary>
    private static double SectionStep(double step, double period)
        => period > 0 && step > 0 ? period / Math.Max(1.0, Math.Ceiling(period / step * (1.0 - 1e-9))) : step;

    private double[] Vars()
    {
        int need = Math.Max(Model.VarCount, 1);
        var v = t_vars;
        if (v == null || v.Length < need) t_vars = v = new double[Math.Max(need, 32)];
        return v;
    }

    private double[] Outs()
    {
        int need = Math.Max(Math.Max(Model.N, Model.ExitOutputs), Math.Max(3 * Model.AttractorFates.Length, Math.Max(Model.MonitorCount, 2 * Model.InvariantCount)));
        var o = t_out;
        if (o == null || o.Length < need) t_out = o = new double[Math.Max(need, 32)];
        return o;
    }

    /// <summary>Variables cleared, t = <paramref name="t"/>, params filled.</summary>
    private double[] Fresh(double t)
    {
        var v = Vars();
        Array.Clear(v, 0, v.Length);
        int n = Model.N;
        v[n] = t;
        for (int k = 0; k < ParamValues.Length; k++) v[n + 1 + k] = ParamValues[k];
        return v;
    }

    /// <summary>The launch state at view point (a, b) (length ≥ <see cref="UserSystemModel.Dimension"/>),
    /// or false where the point is not a launch.</summary>
    public bool LaunchState(double a, double b, Span<double> s) => LaunchState(a, b, LaunchCValue, s);
    bool ILaunchMap.Launch(double a, double b, Span<double> s) => LaunchState(a, b, LaunchCValue, s);   // #2234

    /// <summary>#2167 — the launch state at (a, b, c): c sets the third launch variable (ignored by a
    /// 2D launch).</summary>
    public bool LaunchState(double a, double b, double launchC, Span<double> s)
    {
        var m = Model;
        if (m.Error != null) return false;
        var v = Fresh(0.0);
        v[m.LaunchA] = a; v[m.LaunchB] = b;
        if (m.LaunchC >= 0) v[m.LaunchC] = launchC;
        foreach (var (k, value, target, sign) in m.Inits)
        {
            if (target == null)
            {
                double x = value(v);
                if (!double.IsFinite(x)) return false;
                v[k] = x;
            }
            else if (!Solve(v, k, value, target, sign)) return false;
        }
        foreach (var f in m.Forbids)
        {
            double c = f(v);
            if (!(c == 0)) return false;   // true, or not a number
        }
        int n = m.N;
        for (int k = 0; k < n; k++) { if (!double.IsFinite(v[k])) return false; s[k] = v[k]; }
        if (m.CarriesTime) s[n] = 0.0;
        return true;
    }

    /// <summary>A root of L − R in variable <paramref name="k"/>: bracketed outward from 0 on the side of
    /// <paramref name="sign"/>, then bisected (the User Hamiltonian energy solve, #1997).</summary>
    private static bool Solve(double[] v, int k, Func<double[], double> lhs, Func<double[], double> rhs, int sign)
    {
        double G(double x) { v[k] = x; return lhs(v) - rhs(v); }
        double lo = 0, glo = G(0);
        if (!double.IsFinite(glo)) return false;
        if (glo == 0) { v[k] = 0; return true; }
        double hi = double.NaN, ghi = double.NaN;
        for (int i = 0; i < 80; i++)
        {
            double x = sign * 1e-4 * Math.Pow(2, i);
            double g = G(x);
            if (!double.IsFinite(g)) break;
            if (Math.Sign(g) != Math.Sign(glo)) { hi = x; ghi = g; break; }
            lo = x; glo = g;
        }
        if (double.IsNaN(hi)) return false;
        for (int i = 0; i < 200 && lo != hi; i++)
        {
            double mid = 0.5 * (lo + hi);
            if (mid == lo || mid == hi) break;
            double g = G(mid);
            if (g == 0) { lo = hi = mid; break; }
            if (Math.Sign(g) == Math.Sign(glo)) { lo = mid; glo = g; } else { hi = mid; ghi = g; }
        }
        v[k] = Math.Abs(glo) <= Math.Abs(ghi) ? lo : hi;
        return true;
    }

    /// <summary>The declared energy at state <paramref name="s"/> and time <paramref name="t"/> (NaN without one).</summary>
    public double EnergyAt(ReadOnlySpan<double> s, double t)
    {
        if (Model.Energy is not { } e) return double.NaN;
        var v = Fresh(t);
        for (int k = 0; k < Model.N; k++) v[k] = s[k];
        return e(v);
    }

    /// <summary>#2149 — the variational equations with this scene's params, or null when they do not
    /// compile (<see cref="UserSystemModel.TangentOrNull"/> says why).</summary>
    public TangentField? Tangent
        => _tangent ??= Model.TangentOrNull(out _) is { } m ? new TangentField(m, Model.System!, ParamValues) : null;
    private TangentField? _tangent;

    /// <summary>Trace view point (a, b). #2149: with <paramref name="chaos"/>, its tangent vector is carried
    /// along (the outcome is the same); it needs <see cref="Tangent"/>.</summary>
    public UserSystemOutcome Trace(double a, double b, Span<double> s, ChaosTrace? chaos = null)
    {
        var none = default(NoPathRecorder);
        var o = Trace(a, b, LaunchCValue, s, ref none, null, 0, chaos: chaos);
        return chaos == null ? o : o with { Chaos = chaos.Values };
    }

    public UserSystemOutcome Trace<TRec>(double a, double b, Span<double> s, ref TRec rec) where TRec : IPathRecorder
        => Trace(a, b, LaunchCValue, s, ref rec, null, 0);

    /// <summary>#2167 — one cell of a launch volume: the launch at (a, b, c), traced as a pixel is.</summary>
    public UserSystemOutcome Trace3(double a, double b, double c, Span<double> s)
    {
        var none = default(NoPathRecorder);
        return Trace(a, b, c, s, ref none, null, 0);
    }

    /// <summary>#2166 — the path of the launch at (a, b) for Math Plane: the launch and every accepted
    /// state as [state..., t] on <paramref name="path"/> (width <see cref="UserSystemModel.N"/> + 1). The
    /// same trace as the render's (the same launch, steps, checks and fate).</summary>
    public UserSystemOutcome TracePath(double a, double b, ScatterPathRecorder path)
    {
        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
        var none = default(NoPathRecorder);
        return Trace(a, b, LaunchCValue, s, ref none, null, 0, path);
    }

    /// <summary>#2166 — the right-hand sides of the equations at state <paramref name="s"/> and time
    /// <paramref name="t"/> (a map: the next state), for the flow statement. False when the system
    /// has an error or a value is not a number.</summary>
    public bool Rates(ReadOnlySpan<double> s, double t, Span<double> ds)
    {
        if (Model.Error != null || Model.Rates == null) return false;
        var v = Fresh(t);
        int n = Model.N;
        for (int k = 0; k < n; k++) v[k] = s[k];
        var o = Outs();
        Model.Rates.Evaluate(v, o);
        bool ok = true;
        for (int k = 0; k < n; k++) { ds[k] = o[k]; ok &= double.IsFinite(o[k]); }
        return ok;
    }

    /// <summary>#2165 — the section samples ([t, state...] at t = 0, T, 2T, ...) of the launch at (a, b),
    /// up to <paramref name="max"/> of them, the time limit or a fate (empty without <c>section every</c>,
    /// for a map, or where (a, b) is not a launch).</summary>
    public List<double[]> SectionTrace(double a, double b, int max, out UserSystemOutcome outcome)
    {
        var sink = new List<double[]>();
        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
        var none = default(NoPathRecorder);
        outcome = Trace(a, b, LaunchCValue, s, ref none, sink, Math.Max(1, max));
        return sink;
    }

    /// <summary>#2165 — the section period at launch state <paramref name="s"/>: 0 without
    /// <c>section every</c>, NaN when it is not a positive number (the launch is then undecided).</summary>
    private double SectionPeriodAt(ReadOnlySpan<double> s)
    {
        if (Model.SectionEvery is not { } f) return 0.0;
        var v = Fresh(0.0);
        for (int k = 0; k < Model.N; k++) v[k] = s[k];
        double T = f(v);
        return T > 0 && double.IsFinite(T) ? T : double.NaN;
    }

    private UserSystemSystem NewSystem(ReadOnlySpan<double> s, List<double[]>? sink, int limit, ScatterPathRecorder? path = null) => new()
    {
        Model = Model, Vars = Vars(), Out = Outs(), TimeCap = TimeCap, StepCap = OwnStepCap,
        ClipToCap = Model.Classify != null, Gate = -1, SettleIn = -1,
        SectionPeriod = SectionPeriodAt(s), SectionSink = sink, SectionLimit = limit,
        Path = path, PathBuf = path == null ? null : new double[Model.N + 1],
    };

    /// <summary>#2263 — the system at a launch, to be run backward: the equations, the exits and the step cap, without
    /// the rules about the future (sections, attractors, classify).</summary>
    private UserSystemSystem PastSystem() => new()
    {
        Model = Model, Vars = Fresh(0.0), Out = Outs(), TimeCap = TimeCap, StepCap = OwnStepCap, Gate = -1, SettleIn = -1, ExitsOnly = true,
    };

    /// <summary>#2235 — a fixed step is already within <see cref="StepCap"/>; the system then only shortens a step to land.</summary>
    private double OwnStepCap => Settings.IsFixedStep ? double.PositiveInfinity : StepCap;

    private UserSystemOutcome Trace<TRec>(double a, double b, double launchC, Span<double> s, ref TRec rec, List<double[]>? sink, int limit,
                                          ScatterPathRecorder? path = null, ChaosTrace? chaos = null)
        where TRec : IPathRecorder
    {
        if (!LaunchState(a, b, launchC, s)) return new UserSystemOutcome { Valid = false, Gate = -1 };
        var e0 = StartOf(s);   // #2257, #2234: for the drifts
        rec.Record(s);
        if (chaos is { CarriesTangent: true })
        {
            chaos.Begin(Tangent!, s);
            chaos.BeginPlane(this, a, b);   // #2234: with the third launch variable as it is
        }
        chaos?.BeginLagrangian(s[..Model.Dimension], Model.N, Model.IsMap ? MapIterations : TimeCap, hasPast: !Model.IsMap);   // #2263: a carried t does not count
        if (Model.IsMap) return WithDrift(Iterate(s, ref rec, path, chaos), e0, s);
        var sys = NewSystem(s, sink, limit, path);
        sys.RecordPath(s);
        if (double.IsNaN(sys.SectionPeriod)) return WithDrift(new UserSystemOutcome { Valid = true, Gate = -1 }, e0, s);
        var first = sys.Classify(s, out _);
        if (first != ScatterFate.Running)
            return WithDrift(new UserSystemOutcome { Valid = true, Gate = first == ScatterFate.Escaped ? sys.Gate : -1 }, e0, s);
        var wrapped = new RecordingSystem<UserSystemSystem, TRec>(sys, rec);
        var settings = Settings;
        if (settings.IsFixedStep && sys.SectionPeriod > 0) settings = settings with { FixedStep = SectionStep(settings.FixedStep, sys.SectionPeriod) };   // #2235
        var o = ChaosIntegrator.Trace(ref wrapped, s, in settings, chaos);
        rec = wrapped.Recorder;
        var end = wrapped.Inner;
        int gate = o.Fate == ScatterFate.Escaped ? end.Gate : -1;
        bool classified = false;
        if (o.Fate == ScatterFate.Undecided && end.Time >= TimeCap && TryClassify(s, end.Time, out int c))
        {
            gate = c;
            classified = true;
        }
        ChaosIntegrator.TracePast(PastSystem(), in settings, chaos);   // #2263
        return WithDrift(new UserSystemOutcome { Valid = true, Gate = gate, Classified = classified, Time = end.Time, Steps = o.Steps }, e0, s);
    }

    /// <summary>#2261 — <paramref name="o"/> with its final state <paramref name="s"/> and the monitors there.</summary>
    private UserSystemOutcome WithState(UserSystemOutcome o, ReadOnlySpan<double> s)
    {
        var state = OutcomeVector.From(s[..Model.N]);
        if (Model.Monitors is not { } f) return o with { State = state, HasState = true };
        var v = Fresh(o.Time);
        for (int k = 0; k < Model.N; k++) v[k] = s[k];
        var outs = Outs();
        f.Evaluate(v, outs);
        OutcomeVector m = default;
        for (int k = 0; k < Model.MonitorCount; k++) m[k] = double.IsFinite(outs[k]) ? outs[k] : 0.0;
        return o with { State = state, HasState = true, Monitors = m };
    }

    /// <summary>#2257, #2234 — the declared energy and invariants of launch state <paramref name="s"/>.</summary>
    public UserSystemStart StartOf(ReadOnlySpan<double> s)
    {
        var start = new UserSystemStart { Energy = Model.Energy != null ? EnergyAt(s, 0.0) : double.NaN };
        if (Model.Invariants != null) InvariantsAt(s, 0.0, ref start.Values, ref start.Sizes);
        return start;
    }

    private void InvariantsAt(ReadOnlySpan<double> s, double t, ref OutcomeVector values, ref OutcomeVector sizes)
    {
        var v = Fresh(t);
        for (int k = 0; k < Model.N; k++) v[k] = s[k];
        var o = Outs();
        Model.Invariants!.Evaluate(v, o);
        for (int k = 0; k < Model.InvariantCount; k++) { values[k] = o[2 * k]; sizes[k] = o[2 * k + 1]; }
    }

    /// <summary>#2257 — <paramref name="o"/> with the energy drift from <paramref name="start"/> (the launch's
    /// energy; NaN: no energy declared) to the energy of <paramref name="s"/> at the outcome's time.
    /// #2261: and with the final state and the monitors. #2234: and the drifts of the declared invariants.</summary>
    public UserSystemOutcome WithDrift(UserSystemOutcome o, in UserSystemStart start, ReadOnlySpan<double> s)
    {
        o = WithState(o, s);
        if (Model.Invariants != null)
        {
            OutcomeVector i1 = default, z1 = default, drifts = default;
            InvariantsAt(s, o.Time, ref i1, ref z1);
            double worst = 0;
            for (int k = 0; k < Model.InvariantCount; k++)
            {
                double change = Math.Abs(i1[k] - start.Values[k]), size = Math.Max(start.Sizes[k], z1[k]);
                double d = change == 0 ? 0.0 : change / size;   // both ends 0: no drift, whatever the size
                drifts[k] = double.IsFinite(d) ? d : double.NaN;
                if (!(drifts[k] <= worst)) worst = double.IsNaN(worst) ? worst : drifts[k];
            }
            o = o with { HasInvariants = true, InvariantDrifts = drifts, InvariantDrift = worst };
        }
        if (Model.Energy == null) return o;
        double e1 = EnergyAt(s, o.Time);
        return o with { HasDrift = true, EnergyDrift = RelativeDrift(start.Energy, e1) };
    }

    /// <summary>#2257 — |e1 − e0| / max(|e0|, 1e-12); NaN when either is not a number.</summary>
    public static double RelativeDrift(double e0, double e1)
        => double.IsFinite(e0) && double.IsFinite(e1) ? Math.Abs(e1 - e0) / Math.Max(Math.Abs(e0), 1e-12) : double.NaN;

    /// <summary>#2165 — a discrete map: iterate the map lines (all from the old state) up to the time
    /// limit (= the number of iterations), with the same fate checks after every iteration, t = its number.</summary>
    private UserSystemOutcome Iterate<TRec>(Span<double> s, ref TRec rec, ScatterPathRecorder? path = null, ChaosTrace? chaos = null) where TRec : IPathRecorder
    {
        int cap = MapIterations;
        var sys = NewSystem(s, null, 0, path);
        sys.TimeCap = cap;   // whole iterations
        sys.RecordPath(s);
        var first = sys.Classify(s, out _);
        if (first != ScatterFate.Running)
            return new UserSystemOutcome { Valid = true, Gate = first == ScatterFate.Escaped ? sys.Gate : -1 };
        int n = Model.N;
        var v = sys.Vars;
        var o = sys.Out;
        var fate = ScatterFate.Running;
        int steps = 0;
        while (steps < cap)
        {
            chaos?.MapStep(s, steps);
            for (int k = 0; k < n; k++) v[k] = s[k];
            v[n] = steps;
            Model.Rates.Evaluate(v, o);
            chaos?.LagrangianMapStep(s, o);   // #2263
            for (int k = 0; k < n; k++) s[k] = o[k];
            steps++;
            sys.Time = steps;
            rec.Record(s);
            sys.RecordPath(s);
            fate = sys.Classify(s, out _);
            if (fate != ScatterFate.Running) break;
        }
        int gate = fate == ScatterFate.Escaped ? sys.Gate : -1;
        bool classified = false;
        if (fate != ScatterFate.Escaped && steps >= cap && TryClassify(s, sys.Time, out int c))
        {
            gate = c;
            classified = true;
        }
        return new UserSystemOutcome { Valid = true, Gate = gate, Classified = classified, Time = sys.Time, Steps = steps };
    }

    /// <summary>The classify rule's fate for final state <paramref name="s"/> reached after
    /// <paramref name="time"/> (the time limit): false without a classify rule, for a state that is
    /// not finite, or for a negative / non-finite fate. Shared by the CPU and GPU (#2162) routes.</summary>
    public bool TryClassify(ReadOnlySpan<double> s, double time, out int gate)
    {
        gate = -1;
        if (Model.Classify is not { } classify) return false;
        for (int k = 0; k < Model.N; k++) if (!double.IsFinite(s[k])) return false;
        var v = Fresh(Model.CarriesTime ? s[Model.N] : time);
        for (int k = 0; k < Model.N; k++) v[k] = s[k];
        double c = Math.Round(classify(v));
        if (!(c >= 0 && double.IsFinite(c))) return false;
        gate = (int)Math.Min(c, RealSystem.MaxFate);
        return true;
    }

    /// <summary>#2162 — true when the launch at (a, b) needs integrating: a valid launch that no exit
    /// rule, non-finite state or time limit ends at the start (the trace's own first check). The
    /// GPU route integrates these; the rest cost nothing and are traced on the CPU.</summary>
    public bool NeedsIntegration(double a, double b, Span<double> s) => NeedsIntegration(a, b, LaunchCValue, s);

    /// <summary>#2253 — as <see cref="NeedsIntegration(double, double, Span{double})"/> for the launch at
    /// (a, b, c) of a launch volume (c sets the third launch variable).</summary>
    public bool NeedsIntegration(double a, double b, double launchC, Span<double> s)
    {
        if (!LaunchState(a, b, launchC, s)) return false;
        if (NoStep) return false;   // #2235
        var sys = NewSystem(s, null, 0);
        if (double.IsNaN(sys.SectionPeriod)) return false;
        return sys.Classify(s, out _) == ScatterFate.Running;
    }
}
