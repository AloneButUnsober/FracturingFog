// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// FixedStepIntegrator.cs (#2235, Dynamical Systems Platform O2)
//
// The fixed-step methods a system text can ask for (`method NAME step EXPR`, Equations/RealSystem.cs), beside the
// adaptive Dormand-Prince pair of ScatteringIntegrator:
//
//   verlet       Störmer-Verlet: half a drift of the positions, a whole kick of the velocities at the middle of
//                the step, the other half drift. Second order, one force per step. (Hairer, Lubich & Wanner 2003,
//                Acta Numerica 12, 399-450: scheme (B), eq. 1.25, for a system whose two halves each depend on the
//                other only, where it is explicit.)
//   symplectic4  Five Verlet steps of sizes g, g, 1 - 4g, g, g with g = 1 / (4 - 4^(1/3)): fourth order (Suzuki
//                1990, Phys. Lett. A 146, 319; read as eqs. 43-45 of Hatano & Suzuki, arXiv:math-ph/0506007, who
//                recommend it over the three-step product because no part of it is longer than the step).
//                Composing symmetric steps this way was also found by Yoshida (1990, Phys. Lett. A 150, 262).
//   midpoint     The implicit midpoint rule y1 = y0 + h f((y0 + y1) / 2), solved by fixed-point iteration down to
//                rounding. Second order; it takes any equations, so also a Hamiltonian that mixes q and p.
//
// Why: each is a symplectic map for a Hamiltonian system (theorem 2.2 there; the implicit midpoint rule in the
// monograph, Hairer, Lubich & Wanner 2006), and then the energy error stays of the order h^2 (h^4) over very long
// times (theorem 5.1), while a general method drifts away from it in proportion to the time (section 5.2). That
// rests on the step staying the same along the orbit, so there is no error control here: the step is the text's, and
// only the last step to a section or to the time limit may differ.
//
// With tangent vectors along (ChaosIntegrator), the same steps applied to the state and its tangent together are
// the method's own tangent map (Skokos & Gerlach 2010, Phys. Rev. E 82, 036704).

using System;
using System.Runtime.CompilerServices;

namespace FracturingFog.Scattering;

/// <summary>#2235 — see the file header.</summary>
internal static class FixedStepIntegrator
{
    /// <summary>g = 1 / (4 - 4^(1/3)).</summary>
    internal static readonly double SuzukiG = 1.0 / (4.0 - Math.Cbrt(4.0));

    private static readonly double[] s_verlet = { 1.0 };
    private static readonly double[] s_suzuki = { SuzukiG, SuzukiG, 1.0 - 4.0 * SuzukiG, SuzukiG, SuzukiG };

    /// <summary>The sizes of the Verlet steps one step is made of.</summary>
    internal static ReadOnlySpan<double> Weights(ScatterMethod m) => m == ScatterMethod.Symplectic4 ? s_suzuki : s_verlet;

    /// <summary>Iterations of the midpoint rule before a step counts as failed.</summary>
    internal const int MaxIterations = 100;

    [SkipLocalsInit]
    internal static ScatterOutcome Trace<TSystem, THook>(ref TSystem sys, ref THook hook, Span<double> state, in ScatterSettings s, int width)
        where TSystem : struct, IScatteringSystem
        where THook : struct, IStepHook
    {
        int n = state.Length;
        bool hooked = typeof(THook) != typeof(NoStepHook), midpoint = s.Method == ScatterMethod.Midpoint;
        Span<double> buf = stackalloc double[width * 6];
        Span<double> yNew = buf[..n], g = buf.Slice(width, n), f = buf.Slice(2 * width, n), k0 = buf.Slice(3 * width, n),
                     k1 = buf.Slice(4 * width, n), mid = buf.Slice(5 * width, n);
        Span<byte> half = stackalloc byte[n];
        if (!midpoint)
        {
            var halves = s.Halves ?? throw new ArgumentException($"{s.Method} needs the two halves of the state", nameof(s));
            for (int i = 0; i < n; i++) half[i] = halves[i % halves.Length];   // tangent vectors split as the state does
        }

        double fixedStep = s.FixedStep, lambda = 0.0;
        int steps = 0, maxSteps = Math.Max(1, s.MaxSteps);
        if (fixedStep > 0 && double.IsFinite(fixedStep))
        {
            if (hooked) { sys.Derivative(state, k0); k0.CopyTo(g); }
            else if (!midpoint) sys.Part(state, g, kick: false);
            while (steps < maxSteps)
            {
                double hMax = sys.MaxStep(state);
                double h = hMax <= fixedStep * (1.0 + 1e-9) ? hMax : fixedStep;   // land, without a sliver of a step after it
                if (!(h > 0) || !double.IsFinite(h)) break;
                state.CopyTo(yNew);
                if (midpoint) { if (!Midpoint(ref sys, state, yNew, h, g, f, mid)) break; }
                else Split(ref sys, yNew, h, Weights(s.Method), half, g, f);
                bool finite = true;
                for (int i = 0; i < n; i++) finite &= double.IsFinite(yNew[i]);
                if (!finite) break;

                lambda += h;
                steps++;
                if (hooked)
                {
                    sys.Derivative(yNew, k1);
                    hook.Accepted(state, k0, yNew, k1, h);
                    k1.CopyTo(k0);
                    if (!midpoint) k1.CopyTo(g);   // the hook may have rescaled the tangent part
                }
                yNew.CopyTo(state);
                sys.Observe(state, h);
                var fate = sys.Classify(state, out int body);
                if (fate != ScatterFate.Running)
                    return new ScatterOutcome { Fate = fate, Body = fate == ScatterFate.Captured ? body : -1, Steps = steps, Lambda = lambda };
            }
        }
        return new ScatterOutcome { Fate = ScatterFate.Undecided, Body = -1, Steps = steps, Lambda = lambda };
    }

    /// <summary>One step of Verlet steps of the sizes <paramref name="w"/>. Neighbouring half drifts are one drift: between
    /// them neither the velocities nor the time change. <paramref name="g"/> holds the drift rates at <paramref name="y"/> on
    /// entry and on return. A carried t moves with the drifts, so each kick sees the time of its middle.</summary>
    private static void Split<TSystem>(ref TSystem sys, Span<double> y, double h, ReadOnlySpan<double> w, ReadOnlySpan<byte> half, Span<double> g, Span<double> f)
        where TSystem : struct, IScatteringSystem
    {
        double before = 0.0;
        for (int i = 0; i < w.Length; i++)
        {
            double drift = 0.5 * (before + w[i]) * h, kick = w[i] * h, clock = 0.5 * kick;
            for (int j = 0; j < y.Length; j++)
                if (half[j] == PartitionHalf.Drift) y[j] += drift * g[j];
                else if (half[j] == PartitionHalf.Clock) y[j] += clock * g[j];
            sys.Part(y, f, kick: true);
            for (int j = 0; j < y.Length; j++)
                if (half[j] == PartitionHalf.Kick) y[j] += kick * f[j];
                else if (half[j] == PartitionHalf.Clock) y[j] += clock * g[j];
            sys.Part(y, g, kick: false);
            before = w[i];
        }
        double last = 0.5 * before * h;
        for (int j = 0; j < y.Length; j++)
            if (half[j] == PartitionHalf.Drift) y[j] += last * g[j];
    }

    /// <summary>y1 = y0 + h k with k = f(y0 + h k / 2), by iteration from k = 0 (whose first pass is f(y0)). It ends when k
    /// changes by no more than rounding, or when it stopped getting closer and what is left is small; false when it
    /// does not settle (the step is too long for these equations).</summary>
    private static bool Midpoint<TSystem>(ref TSystem sys, ReadOnlySpan<double> y0, Span<double> y1, double h, Span<double> k, Span<double> next, Span<double> mid)
        where TSystem : struct, IScatteringSystem
    {
        const double Rounding = 4.0e-16, Small = 1e-10;
        k.Clear();
        double last = double.PositiveInfinity, change = double.PositiveInfinity;
        for (int it = 0; it < MaxIterations; it++)
        {
            for (int i = 0; i < k.Length; i++) mid[i] = y0[i] + 0.5 * h * k[i];
            sys.Derivative(mid, next);
            double size = 0, worst = 0, ratio = 0;
            for (int i = 0; i < k.Length; i++)
            {
                double d = Math.Abs(next[i] - k[i]) * h, own = Math.Abs(y0[i]) + Math.Abs(next[i]) * h;
                if (!double.IsFinite(d)) return false;
                size = Math.Max(size, own);
                worst = Math.Max(worst, d);
                if (d > 0) ratio = Math.Max(ratio, d / own);
                k[i] = next[i];
            }
            change = size > 0 ? worst / size : 0.0;
            if (ratio <= Rounding || (change <= Small && ratio >= last)) break;
            last = ratio;
        }
        if (!(change <= Small)) return false;
        for (int i = 0; i < k.Length; i++) y1[i] = y0[i] + h * k[i];
        return true;
    }
}

/// <summary>#2235 — which part of a step moves a state variable (<see cref="ScatterSettings.Halves"/>).</summary>
public static class PartitionHalf
{
    /// <summary>Positions, whose rates depend on the kicked half only.</summary>
    public const byte Drift = 0;
    /// <summary>Momenta or velocities, whose rates depend on the drifting half only.</summary>
    public const byte Kick = 1;
    /// <summary>A time carried as a state variable.</summary>
    public const byte Clock = 2;
}
