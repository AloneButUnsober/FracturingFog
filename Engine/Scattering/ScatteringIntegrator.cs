// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ScatteringIntegrator.cs (#1923, shared core of the gravitational-scattering set #1922 / §2.6)
//
// One trajectory per pixel: integrate an ODE from a launch state until the system
// classifies it (captured by body i, escaped) or a step cap is reached (undecided).
// This is the shared engine the gravitational / relativistic scattering families
// plug into (Theoretical-Fractal-RnD.md §2.6): each family supplies only its equations
// of motion and exit tests through IScatteringSystem. Black hole shadows (#1922) is
// the first user, Hénon-Heiles (#1942) the second, the restricted three-body problem (#1943)
// the third, the magnetised black hole (#1944) the fourth, spinning binaries (#1945) the fifth, Mixmaster (#1946) the sixth and
// black hole + ring (#1947) the seventh.
//
// Integrator: the explicit Runge-Kutta 5(4) pair of Dormand & Prince (1980, J. Comput.
// Appl. Math. 6, 19-26) with the standard error-per-step controller described in
// Hairer, Nørsett & Wanner, Solving Ordinary Differential Equations I (2nd ed. 1993,
// ch. II): step factor 0.9·err^(-1/5), clamped. The tableau below is the published
// Dormand-Prince one. Generic over a struct system so
// the JIT inlines the derivative; all scratch lives on the stack (no per-pixel
// allocation on the render path).

using System;
using System.Runtime.CompilerServices;

using FracturingFog.Models;

namespace FracturingFog.Scattering;

/// <summary>How a traced trajectory ended.</summary>
public enum ScatterFate : byte
{
    /// <summary>Still running (internal; never returned).</summary>
    Running,
    /// <summary>Captured by body <see cref="ScatterOutcome.Body"/>.</summary>
    Captured,
    /// <summary>Left the system (escaped to infinity / through an exit channel).</summary>
    Escaped,
    /// <summary>Hit the step cap (or the step size collapsed) before a decision.</summary>
    Undecided,
}

/// <summary>A system of first-order ODEs with exit rules, traced by
/// <see cref="ScatteringIntegrator"/>. Implemented as a struct so calls inline.</summary>
public interface IScatteringSystem
{
    /// <summary>State dimension (at most <see cref="ScatteringIntegrator.MaxDimension"/>).</summary>
    int Dimension { get; }

    /// <summary>dy/dλ at state <paramref name="y"/>.</summary>
    void Derivative(ReadOnlySpan<double> y, Span<double> dy);

    /// <summary>Exit test after an accepted step: <see cref="ScatterFate.Running"/> to continue,
    /// otherwise the fate and (for <see cref="ScatterFate.Captured"/>) the body index.</summary>
    ScatterFate Classify(ReadOnlySpan<double> y, out int body);

    /// <summary>Largest step allowed from <paramref name="y"/> (the local length scale), so the
    /// controller cannot step over a close approach. Must be &gt; 0.</summary>
    double MaxStep(ReadOnlySpan<double> y);

    /// <summary>Called after every accepted step with the new state, for per-ray channels
    /// (closest approach, winding, …). Cheap; may do nothing.</summary>
    void Observe(ReadOnlySpan<double> y, double h);

    /// <summary>#2235 — the rates of one half of the state (<see cref="ScatterSettings.Halves"/>): the kicked half, or the
    /// drifting one with a carried t. The other entries of <paramref name="dy"/> mean nothing. A system that can evaluate
    /// a half alone overrides it; this one works them all out.</summary>
    void Part(ReadOnlySpan<double> y, Span<double> dy, bool kick) => Derivative(y, dy);
}

/// <summary>Result of one traced trajectory.</summary>
public readonly struct ScatterOutcome
{
    public ScatterFate Fate { get; init; }
    /// <summary>Capturing body for <see cref="ScatterFate.Captured"/>, else -1.</summary>
    public int Body { get; init; }
    /// <summary>Accepted steps taken.</summary>
    public int Steps { get; init; }
    /// <summary>Total integration parameter (λ) travelled.</summary>
    public double Lambda { get; init; }
}

/// <summary>#2235 — how a trace is integrated.</summary>
public enum ScatterMethod : byte
{
    /// <summary>The adaptive Dormand-Prince 5(4) pair.</summary>
    DormandPrince,
    /// <summary>Adaptive extrapolation (<see cref="ExtrapolationIntegrator"/>): the second method of the convergence check.</summary>
    Extrapolation,
    /// <summary>Fixed step (<see cref="FixedStepIntegrator"/>): Störmer-Verlet, order 2.</summary>
    Verlet,
    /// <summary>Fixed step: Suzuki's five-fold composition of Verlet steps, order 4.</summary>
    Symplectic4,
    /// <summary>Fixed step: the implicit midpoint rule, order 2.</summary>
    Midpoint,
}

/// <summary>Integrator settings shared by every family.</summary>
public readonly struct ScatterSettings
{
    /// <summary>Relative tolerance per step (default 1e-9).</summary>
    public double RelTol { get; init; }
    /// <summary>Absolute tolerance per step (default 1e-12).</summary>
    public double AbsTol { get; init; }
    /// <summary>Accepted-step cap; past it the trajectory is <see cref="ScatterFate.Undecided"/>.</summary>
    public int MaxSteps { get; init; }
    /// <summary>First trial step.</summary>
    public double InitialStep { get; init; }
    /// <summary>#2235 — how the trace is integrated.</summary>
    public ScatterMethod Method { get; init; }
    /// <summary>#2235 — the step of a fixed-step method (not a positive number: the trace takes none and is undecided).</summary>
    public double FixedStep { get; init; }
    /// <summary>#2235 — for Verlet and Symplectic4, the <see cref="PartitionHalf"/> of each state variable.</summary>
    public byte[]? Halves { get; init; }
    /// <summary>#2235 — the step does not follow a tolerance.</summary>
    public bool IsFixedStep => Method >= ScatterMethod.Verlet;

    /// <summary>#2235 — the tolerance to state for a run: NaN for a fixed-step method, which does not use one.</summary>
    public double StatedTolerance => IsFixedStep ? double.NaN : RelTol;

    /// <summary>#2235 — the tolerance of the convergence check's traces: a thousand times tighter and no looser than 1e-11 (two
    /// loose traces that disagree would prove nothing), down to where the error estimate of a double is still above its
    /// rounding.</summary>
    public double CheckTolerance => Math.Min(RelTol, Math.Clamp(RelTol * 1e-3, 2e-14, 1e-11));

    /// <summary>#2235 — these settings as the convergence check traces a launch again, at <see cref="CheckTolerance"/>. Tighter:
    /// the adaptive pair (for a fixed-step method too: half its step would still have half its error). SecondMethod:
    /// extrapolation. The step budget grows with the steps the tolerance costs (the 5(4) pair: its fifth root), so a launch
    /// that ran out of steps gets about as far.</summary>
    public ScatterSettings Checked(IntegrationCheck check)
    {
        if (check == IntegrationCheck.None) return this;
        double tight = CheckTolerance, times = 1.0 + Math.Ceiling(Math.Pow(RelTol / tight, 0.2));
        return this with
        {
            RelTol = tight, AbsTol = AbsTol * (tight / RelTol), MaxSteps = (int)Math.Min(int.MaxValue / 16, times * MaxSteps), FixedStep = 0.0,
            Method = check == IntegrationCheck.SecondMethod ? ScatterMethod.Extrapolation : ScatterMethod.DormandPrince,
        };
    }

    /// <summary>#2235 — the method in words.</summary>
    public string MethodName => Method switch
    {
        ScatterMethod.DormandPrince => "Dormand-Prince 5(4)",
        ScatterMethod.Extrapolation => "Gragg-Bulirsch-Stoer extrapolation",
        ScatterMethod.Verlet => "Stormer-Verlet",
        ScatterMethod.Symplectic4 => "Suzuki's fourth-order composition of Stormer-Verlet",
        ScatterMethod.Midpoint => "implicit midpoint rule",
        _ => Method.ToString(),
    };

    public static ScatterSettings Default => new() { RelTol = 1e-9, AbsTol = 1e-12, MaxSteps = 20000, InitialStep = 0.1 };
}

/// <summary>#2149 — sees each accepted step before it is stored, and may rescale part of the new state
/// (the tangent vector of <see cref="ChaosIntegrator"/>). A struct, so the plain trace, which passes
/// <see cref="NoStepHook"/>, compiles to the same loop as without it.</summary>
internal interface IStepHook
{
    /// <summary>How many leading components the error control reads.</summary>
    int Controlled(int dimension);
    /// <summary>An accepted step of <paramref name="h"/> from <paramref name="y0"/> (derivative
    /// <paramref name="k0"/>) to <paramref name="y1"/> (derivative <paramref name="k1"/>).</summary>
    void Accepted(ReadOnlySpan<double> y0, ReadOnlySpan<double> k0, Span<double> y1, Span<double> k1, double h);
}

internal struct NoStepHook : IStepHook
{
    public readonly int Controlled(int dimension) => dimension;
    public readonly void Accepted(ReadOnlySpan<double> y0, ReadOnlySpan<double> k0, Span<double> y1, Span<double> k1, double h) { }
}

public static class ScatteringIntegrator
{
    /// <summary>Largest state dimension the stack scratch holds.</summary>
    public const int MaxDimension = 16;

    // Dormand-Prince 5(4) tableau (Dormand & Prince 1980), FSAL.
    private const double A21 = 1.0 / 5.0;
    private const double A31 = 3.0 / 40.0, A32 = 9.0 / 40.0;
    private const double A41 = 44.0 / 45.0, A42 = -56.0 / 15.0, A43 = 32.0 / 9.0;
    private const double A51 = 19372.0 / 6561.0, A52 = -25360.0 / 2187.0, A53 = 64448.0 / 6561.0, A54 = -212.0 / 729.0;
    private const double A61 = 9017.0 / 3168.0, A62 = -355.0 / 33.0, A63 = 46732.0 / 5247.0, A64 = 49.0 / 176.0, A65 = -5103.0 / 18656.0;
    private const double B1 = 35.0 / 384.0, B3 = 500.0 / 1113.0, B4 = 125.0 / 192.0, B5 = -2187.0 / 6784.0, B6 = 11.0 / 84.0;
    // Error coefficients: 5th-order weights minus the embedded 4th-order ones.
    // internal: the GPU twin (BlackHoleShadowGpuCalculator, #1926) reuses the exact constants.
    internal const double E1 = 71.0 / 57600.0, E3 = -71.0 / 16695.0, E4 = 71.0 / 1920.0,
                         E5 = -17253.0 / 339200.0, E6 = 22.0 / 525.0, E7 = -1.0 / 40.0;

    private const double Safety = 0.9, MinFactor = 0.2, MaxFactor = 5.0;

    /// <summary>Trace <paramref name="y"/> (updated in place to the final state) under
    /// <paramref name="sys"/> until it is classified or the step cap is hit.</summary>
    public static ScatterOutcome Trace<TSystem>(ref TSystem sys, Span<double> y, in ScatterSettings s)
        where TSystem : struct, IScatteringSystem
    {
        var none = default(NoStepHook);
        return Trace(ref sys, ref none, y, in s);
    }

    /// <summary>#2149 — as <see cref="Trace{TSystem}"/>, with <paramref name="hook"/> told of every accepted
    /// step. The scratch is twice as wide when there is one: a system with its tangent vector (#2234: as wide
    /// as the system, when more columns go along).</summary>
    [SkipLocalsInit]
    internal static ScatterOutcome Trace<TSystem, THook>(ref TSystem sys, ref THook hook, Span<double> y, in ScatterSettings s)
        where TSystem : struct, IScatteringSystem
        where THook : struct, IStepHook
    {
        int n = sys.Dimension;
        int w = typeof(THook) == typeof(NoStepHook) || typeof(THook) == typeof(LagrangianHook) ? MaxDimension : typeof(THook) == typeof(FrameHook) ? Math.Max(1, n) : 2 * MaxDimension;
        if (n <= 0 || n > w || y.Length < n)
            throw new ArgumentException($"state dimension {n} out of range", nameof(y));
        int controlled = hook.Controlled(n);
        if (s.Method != ScatterMethod.DormandPrince)   // #2235
            return s.IsFixedStep ? FixedStepIntegrator.Trace(ref sys, ref hook, y.Slice(0, n), in s, w)
                                 : ExtrapolationIntegrator.Trace(ref sys, ref hook, y.Slice(0, n), in s, w, controlled);

        Span<double> buf = stackalloc double[w * 9];
        Span<double> k1 = buf.Slice(0, n), k2 = buf.Slice(w, n), k3 = buf.Slice(2 * w, n),
                     k4 = buf.Slice(3 * w, n), k5 = buf.Slice(4 * w, n), k6 = buf.Slice(5 * w, n),
                     k7 = buf.Slice(6 * w, n), tmp = buf.Slice(7 * w, n), yNew = buf.Slice(8 * w, n);
        Span<double> state = y.Slice(0, n);

        double rtol = s.RelTol > 0 ? s.RelTol : 1e-9;
        double atol = s.AbsTol > 0 ? s.AbsTol : 1e-12;
        int maxSteps = Math.Max(1, s.MaxSteps);
        double h = Math.Min(s.InitialStep > 0 ? s.InitialStep : 0.1, sys.MaxStep(state));
        double lambda = 0.0;
        int steps = 0, attempts = 0;
        int attemptCap = maxSteps * 8;   // rejected steps count too, so a stuck ray ends

        sys.Derivative(state, k1);
        while (steps < maxSteps && attempts < attemptCap)
        {
            attempts++;
            double hMax = sys.MaxStep(state);
            if (h > hMax) h = hMax;
            if (!(h > 0) || !double.IsFinite(h)) break;

            for (int i = 0; i < n; i++) tmp[i] = state[i] + h * (A21 * k1[i]);
            sys.Derivative(tmp, k2);
            for (int i = 0; i < n; i++) tmp[i] = state[i] + h * (A31 * k1[i] + A32 * k2[i]);
            sys.Derivative(tmp, k3);
            for (int i = 0; i < n; i++) tmp[i] = state[i] + h * (A41 * k1[i] + A42 * k2[i] + A43 * k3[i]);
            sys.Derivative(tmp, k4);
            for (int i = 0; i < n; i++) tmp[i] = state[i] + h * (A51 * k1[i] + A52 * k2[i] + A53 * k3[i] + A54 * k4[i]);
            sys.Derivative(tmp, k5);
            for (int i = 0; i < n; i++) tmp[i] = state[i] + h * (A61 * k1[i] + A62 * k2[i] + A63 * k3[i] + A64 * k4[i] + A65 * k5[i]);
            sys.Derivative(tmp, k6);
            for (int i = 0; i < n; i++) yNew[i] = state[i] + h * (B1 * k1[i] + B3 * k3[i] + B4 * k4[i] + B5 * k5[i] + B6 * k6[i]);
            sys.Derivative(yNew, k7);

            double err = 0.0;
            bool finite = true;
            for (int i = 0; i < controlled; i++)
            {
                double e = h * (E1 * k1[i] + E3 * k3[i] + E4 * k4[i] + E5 * k5[i] + E6 * k6[i] + E7 * k7[i]);
                double sc = atol + rtol * Math.Max(Math.Abs(state[i]), Math.Abs(yNew[i]));
                double r = Math.Abs(e) / sc;
                if (!double.IsFinite(r)) { finite = false; break; }
                if (r > err) err = r;
            }

            if (finite && err <= 1.0)
            {
                lambda += h;
                steps++;
                hook.Accepted(state, k1, yNew, k7, h);
                yNew.CopyTo(state);
                k7.CopyTo(k1);   // FSAL
                sys.Observe(state, h);
                var fate = sys.Classify(state, out int body);
                if (fate != ScatterFate.Running)
                    return new ScatterOutcome { Fate = fate, Body = fate == ScatterFate.Captured ? body : -1, Steps = steps, Lambda = lambda };
                double f = err == 0.0 ? MaxFactor : Math.Clamp(Safety * Math.Pow(err, -0.2), MinFactor, MaxFactor);
                h *= f;
            }
            else
            {
                double f = finite ? Math.Clamp(Safety * Math.Pow(err, -0.2), MinFactor, 1.0) : MinFactor;
                h *= f;
                if (h < 1e-14 * Math.Max(1.0, lambda)) break;   // step collapsed
            }
        }
        return new ScatterOutcome { Fate = ScatterFate.Undecided, Body = -1, Steps = steps, Lambda = lambda };
    }
}
