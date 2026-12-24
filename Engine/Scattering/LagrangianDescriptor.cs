// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// LagrangianDescriptor.cs (#2263; slice C3 of the Physics DSL epic #2159)
//
// How much ground does a trajectory cover around its launch? A Lagrangian descriptor integrates a
// positive quantity along the orbit, forward and backward in time over a window tau, and reports one
// number per launch. Plotted over the launches, it changes abruptly across the stable (forward) and
// unstable (backward) manifolds of hyperbolic orbits, so those show as creases, without solving for them
// and without the variational equations. Two forms:
//
//   * arc length, M = integral of |x'(t)| dt, the length of the orbit in phase space. Introduced by
//     Jimenez Madrid & Mancho 2009 (Chaos 19, 013111; FF read only its published abstract and details)
//     and taken here from Mancho, Wiggins, Curbelo & Mendoza 2013 (arXiv:1106.1306, eqs. 2-4);
//   * p-norm, M_p = integral of the sum of |x_i'(t)|^p dt with 0 < p <= 1, from Lopesino,
//     Balibrea-Iniesta, Garcia-Garrido, Wiggins & Mancho 2017 (arXiv:1705.10213, eq. 2), who prove for
//     model saddles that the derivative of M_p across a manifold is singular there.
//   For a discrete map the sums of |x(i+1) - x(i)| and of |dx|^p over the iterations: Lopesino,
//   Balibrea, Wiggins & Mancho 2015 (arXiv:1705.11057, eqs. 2 and 4).
//
// What it does not prove: a crease of the picture is a hint, not a manifold. Ruiz-Herrera 2016 (Chaos 26,
// 103116; arXiv:1510.04838) argues that barriers to transport are not always marked by singular features of
// M; the authors dispute his examples in arXiv:1602.04243 (FF read the two abstracts). The value depends on the coordinates, their units and the window.
//
// How FF measures it (FF's own choices):
//   * The sum rides on the orbit's own accepted steps and takes no part in the error control, so the
//     orbit, its steps and its fate are the plain trace's bit for bit. Forward shares the fate's trace.
//     Backward is one more trace from the same launch, of the negated equations (ReversedSystem).
//   * Inside a step the velocity is the derivative of the cubic Hermite interpolant through both ends
//     (positions and derivatives, both at hand). Arc length takes three Gauss-Legendre nodes. The p-norm
//     has a cusp wherever a component of the velocity passes zero, which would leave noise from one pixel
//     to the next, so each step is cut into four and |u|^p is integrated exactly for u running straight
//     between the cuts.
//   * The window ends inside a step: that step counts up to the window only.
//   * An orbit that ends sooner (an exit, a crash, a settled attractor) stops adding there, at the point of its
//     last step where the rule was met: the rule itself is tested on the interpolant by bisection. The window is
//     never longer than the time limit. Attractor and classify rules are about the future, so the
//     backward trace has none of them, but exits hold in both directions.
//   * Every state variable counts, in its own unit; the time a non-autonomous system carries does not.
//   * A step that adds something not finite is left out, and the sum stops at MaxValue: a dissipative
//     system often runs away to infinity in the past.
//   * A map has only the forward sum: FF knows no inverse of the map's lines.

using System;

using FracturingFog.Models;

namespace FracturingFog.Scattering;

/// <summary>#2263 — what to measure.</summary>
/// <param name="Window">The time covered in each direction, tau (a map: iterations).</param>
/// <param name="Power">0 for the arc length, else the p of the p-norm (0 &lt; p ≤ 1).</param>
/// <param name="Backward">Trace the past too.</param>
public readonly record struct LagrangianSettings(double Window, double Power, bool Backward)
{
    public const double MinWindow = 0.01, MaxWindow = 100000.0, DefaultWindow = 10.0;
    public const double MinPower = 0.05, DefaultPower = 0.5;

    /// <summary>The region's settings, sanitised.</summary>
    public static LagrangianSettings From(FractalParameters p, bool backward) => new(
        double.IsFinite(p.PhysicsLagrangianWindow) ? Math.Clamp(p.PhysicsLagrangianWindow, MinWindow, MaxWindow) : DefaultWindow,
        p.PhysicsLagrangianNorm != LagrangianNorm.PNorm ? 0.0
            : double.IsFinite(p.PhysicsLagrangianPower) ? Math.Clamp(p.PhysicsLagrangianPower, MinPower, 1.0) : DefaultPower,
        backward);
}

/// <summary>#2263 — the sums of a Lagrangian descriptor (see the file header).</summary>
public static class LagrangianDescriptor
{
    /// <summary>Halvings that find where a last step met the exit.</summary>
    public const int Bisections = 16;
    /// <summary>Where a sum stops.</summary>
    public const double MaxValue = 1e12;
    /// <summary>Pieces of a step in the p-norm.</summary>
    public const int Pieces = 4;
    /// <summary>A piece whose velocity changes by less than this share of its size takes the value in its middle.</summary>
    internal const double Flat = 1e-2;

    // Gauss-Legendre on [0, 1], three nodes.
    internal const double Node = 0.1127016653792583;   // (1 - sqrt(3/5)) / 2
    private const double Outer = 5.0 / 18.0, Middle = 8.0 / 18.0;

    /// <summary>Velocity at <paramref name="q"/> (0..1) of a step: mean velocity <paramref name="m"/>,
    /// velocities <paramref name="a"/> and <paramref name="b"/> at its ends.</summary>
    private static double Velocity(double m, double a, double b, double q)
        => 6.0 * m * q * (1.0 - q) + a * (1.0 - q) * (1.0 - 3.0 * q) + b * q * (3.0 * q - 2.0);

    /// <summary>What a step of <paramref name="h"/> from <paramref name="y0"/> (derivative
    /// <paramref name="k0"/>) to <paramref name="y1"/> (<paramref name="k1"/>) adds in its first
    /// <paramref name="part"/> (0..1); 0 when that is not finite.</summary>
    public static double Step(ReadOnlySpan<double> y0, ReadOnlySpan<double> k0, ReadOnlySpan<double> y1, ReadOnlySpan<double> k1,
                              double h, double part, double power)
    {
        double inv = 1.0 / h;
        double sum = power > 0
            ? Pieced(y0, k0, y1, k1, inv, part, power)
            : Outer * Speed(y0, k0, y1, k1, inv, part * Node) + Middle * Speed(y0, k0, y1, k1, inv, part * 0.5)
              + Outer * Speed(y0, k0, y1, k1, inv, part * (1.0 - Node));
        double add = sum * part * h;
        return double.IsFinite(add) ? add : 0.0;
    }

    private static double Speed(ReadOnlySpan<double> y0, ReadOnlySpan<double> k0, ReadOnlySpan<double> y1, ReadOnlySpan<double> k1, double inv, double q)
    {
        double s = 0;
        for (int i = 0; i < y0.Length; i++)
        {
            double u = Velocity((y1[i] - y0[i]) * inv, k0[i], k1[i], q);
            s += u * u;
        }
        return Math.Sqrt(s);
    }

    private static double Pieced(ReadOnlySpan<double> y0, ReadOnlySpan<double> k0, ReadOnlySpan<double> y1, ReadOnlySpan<double> k1,
                                 double inv, double part, double p)
    {
        double sum = 0;
        for (int i = 0; i < y0.Length; i++)
        {
            double m = (y1[i] - y0[i]) * inv, u0 = k0[i], f0 = Antiderivative(u0, p);
            for (int j = 1; j <= Pieces; j++)
            {
                double u1 = Velocity(m, k0[i], k1[i], part * j / Pieces), f1 = Antiderivative(u1, p), du = u1 - u0;
                sum += Math.Abs(du) > Flat * Math.Max(Math.Abs(u0), Math.Abs(u1)) ? (f1 - f0) / du : Raise(Math.Abs(0.5 * (u0 + u1)), p);
                (u0, f0) = (u1, f1);
            }
        }
        return sum / Pieces;
    }

    /// <summary>sign(u) |u|^(p+1) / (p+1).</summary>
    private static double Antiderivative(double u, double p) => u * Raise(Math.Abs(u), p) / (p + 1.0);

    private static double Raise(double a, double p) => p == 0.5 ? Math.Sqrt(a) : p == 1.0 ? a : Math.Pow(a, p);

    /// <summary>Trace <paramref name="sys"/> as <see cref="ScatteringIntegrator"/> does, with the descriptor of
    /// <paramref name="chaos"/> alone beside it.</summary>
    internal static ScatterOutcome Trace<TSystem>(ref TSystem sys, Span<double> y, in ScatterSettings s, ChaosTrace chaos) where TSystem : struct, IScatteringSystem
    {
        var hook = new LagrangianHook { Chaos = chaos };
        var o = ScatteringIntegrator.Trace(ref sys, ref hook, y, in s);
        if (o.Fate is ScatterFate.Captured or ScatterFate.Escaped) chaos.CutAtExit(sys, sys.Dimension);
        return o;
    }

    /// <summary>What one iteration of a map from <paramref name="old"/> to <paramref name="next"/> adds.</summary>
    public static double MapStep(ReadOnlySpan<double> old, ReadOnlySpan<double> next, double power)
    {
        double s = 0;
        for (int i = 0; i < old.Length; i++)
        {
            double d = next[i] - old[i];
            s += power > 0 ? Raise(Math.Abs(d), power) : d * d;
        }
        if (!(power > 0)) s = Math.Sqrt(s);
        return double.IsFinite(s) ? s : 0.0;
    }
}

/// <summary>#2263 — the last step a descriptor saw, and its sum before it.</summary>
internal sealed class LagrangianStepData
{
    public readonly double[] Y0 = new double[ScatteringIntegrator.MaxDimension], K0 = new double[ScatteringIntegrator.MaxDimension],
                             Y1 = new double[ScatteringIntegrator.MaxDimension], K1 = new double[ScatteringIntegrator.MaxDimension];
    public double H, Before;
    /// <summary>The share of the step inside the window (0: none, or no step).</summary>
    public double Part;

    public void Keep(ReadOnlySpan<double> y0, ReadOnlySpan<double> k0, ReadOnlySpan<double> y1, ReadOnlySpan<double> k1, double h, double part, double before)
    {
        int n = Math.Min(y0.Length, Y0.Length);   // the state comes first; tangent vectors may follow
        y0[..n].CopyTo(Y0); k0[..n].CopyTo(K0); y1[..n].CopyTo(Y1); k1[..n].CopyTo(K1);
        (H, Part, Before) = (h, part, before);
    }

    /// <summary>The state at <paramref name="q"/> (0..1) of the step, on the cubic Hermite interpolant.</summary>
    public void At(double q, Span<double> y)
    {
        double r = 1.0 - q;
        for (int i = 0; i < y.Length; i++)
            y[i] = r * r * (1.0 + 2.0 * q) * Y0[i] + q * q * (3.0 - 2.0 * q) * Y1[i] + H * q * r * (r * K0[i] - q * K1[i]);
    }
}

/// <summary>#2263 — <typeparamref name="TSys"/> run backward in time until <see cref="Window"/> has passed or the
/// descriptor is full. The inner system's time runs backward from 0, so its exits read the true time and
/// its time limit never strikes.</summary>
internal struct ReversedSystem<TSys> : IScatteringSystem where TSys : struct, IScatteringSystem
{
    public TSys Inner;
    public ChaosTrace Trace;
    public double Window;
    /// <summary>Time gone back.</summary>
    public double Elapsed;

    public readonly int Dimension => Inner.Dimension;

    public void Derivative(ReadOnlySpan<double> y, Span<double> dy)
    {
        Inner.Derivative(y, dy);
        for (int k = 0; k < dy.Length; k++) dy[k] = -dy[k];
    }

    public void Part(ReadOnlySpan<double> y, Span<double> dy, bool kick)   // #2235
    {
        Inner.Part(y, dy, kick);
        for (int k = 0; k < dy.Length; k++) dy[k] = -dy[k];
    }

    public ScatterFate Classify(ReadOnlySpan<double> y, out int body)
    {
        var fate = Inner.Classify(y, out body);
        if (fate != ScatterFate.Running) return fate;
        return Elapsed >= Window || Trace.LagrangianFull ? ScatterFate.Captured : ScatterFate.Running;
    }

    public double MaxStep(ReadOnlySpan<double> y) => Inner.MaxStep(y);

    public void Observe(ReadOnlySpan<double> y, double h)
    {
        Elapsed += h;
        Inner.Observe(y, -h);
    }
}

/// <summary>#2263 — the descriptor alone beside an orbit (no tangent vector).</summary>
internal struct LagrangianHook : IStepHook
{
    public ChaosTrace Chaos;
    public readonly int Controlled(int dimension) => dimension;
    public readonly void Accepted(ReadOnlySpan<double> y0, ReadOnlySpan<double> k0, Span<double> y1, Span<double> k1, double h)
        => Chaos.LagrangianStep(y0, k0, y1, k1, h);
}
