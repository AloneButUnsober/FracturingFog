// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Interefaces/IOutcomeColorMap.cs (#2261)
//
// The general per-pixel OUTCOME record for families whose pixel ends in one of a few categories
// (a fate, an exit, a gate) with values attached: how long it took, the final state, the energy
// kept. Billiard (#633) and wave (#1593) themes each brought their own contract; this one is meant
// for every family from here on, physics first.
//
// A ColorGen program that reads any outcome input (CgInputs.OutcomeScalars) becomes an
// InterpretedOutcomeColorMap, CPU-only (no HLSL): the physics families' colour pass runs on the CPU
// also when the GPU traced the outcomes. C# export refuses it, as it does billiard and wave themes.
//
// What each input means per family is documented in Docs/User/ColorGen-UserGuide.md section 2.3.
// A quantity a family does not have reads 0. On a type with no outcomes every input reads 0.

using System;
using System.Runtime.CompilerServices;

namespace FracturingFog.Interefaces
{
    /// <summary>#2261 — which groups of outcome inputs a theme reads, so a calculator computes only
    /// those that cost something.</summary>
    [Flags]
    public enum OutcomeInputs
    {
        None = 0,
        /// <summary>fate / fateCount / time / timeNorm / steps / classified.</summary>
        Fate = 1,
        /// <summary>stateCount / s0 .. s7.</summary>
        State = 2,
        /// <summary>m0 .. m7.</summary>
        Monitors = 4,
        /// <summary>energyDrift.</summary>
        Drift = 8,
        /// <summary>#2149 — ftle / fli / megno. They need the tangent vector traced along (about twice the
        /// time), so a family computes them only for a theme that reads them or a colouring that shows one.</summary>
        Chaos = 16,
        /// <summary>#1525 — rayDensity. A theme that reads it (or a crossing or divergence input) paints a
        /// Billiard Rays pixel itself; any other colour is faded by the density, as the built-in ones are.</summary>
        RayDensity = 32,
        /// <summary>#1525 — rayBounces / rayPath / rayEntry / rayExit.</summary>
        RayMeans = 64,
        /// <summary>#1525 — rayGateShare.</summary>
        RayGates = 128,
        /// <summary>#1525 — rayCrossings / rayCrossValue.</summary>
        RayCrossings = 256,
        /// <summary>#1525 — rayDivergences / rayDivergeValue.</summary>
        RayDivergences = 512,
        /// <summary>#2234 — ftleMax: two more tangent vectors, on the CPU.</summary>
        FtleMax = 1024,
        /// <summary>#2234 — lyap1 .. lyap8 / lyapSum: one more tangent vector per exponent after the first, on the
        /// CPU (<see cref="IOutcomeColorMap.ExponentsRead"/>).</summary>
        Lyapunov = 2048,
        /// <summary>#2234 — invariantDrift.</summary>
        Invariants = 4096,
        /// <summary>#2263 — lagForward.</summary>
        LagrangianForward = 8192,
        /// <summary>#2263 — lagBackward / lagSum: the launch's past is traced too.</summary>
        LagrangianBackward = 16384,
        AnyLagrangian = LagrangianForward | LagrangianBackward,
        /// <summary>#2234 — every group that needs the tangent vector traced along.</summary>
        AnyChaos = Chaos | FtleMax | Lyapunov,
    }

    /// <summary>#2261 — eight values in place (the first eight state variables, or the monitors), so
    /// an outcome carries them without an allocation.</summary>
    [InlineArray(Length)]
    public struct OutcomeVector
    {
        public const int Length = 8;
        private double _e0;

        /// <summary>The first <see cref="Length"/> values of <paramref name="v"/>; the rest 0.</summary>
        public static OutcomeVector From(ReadOnlySpan<double> v)
        {
            OutcomeVector r = default;
            int n = Math.Min(v.Length, Length);
            for (int k = 0; k < n; k++) r[k] = v[k];
            return r;
        }
    }

    /// <summary>#1525 — what the rays through one Billiard Rays pixel add up to. Means are weighted by
    /// each ray's length inside the pixel, on the scale the built-in colour source uses.</summary>
    public struct RayPixel
    {
        /// <summary>Log ray density over the frame's largest, [0, 1].</summary>
        public double Density;
        public double Bounces, Path;
        /// <summary>Directions as fractions of a turn, [0, 1).</summary>
        public double Entry, Exit;
        /// <summary>Share of the pixel's ray length held by its dominant gate, [0, 1].</summary>
        public double GateShare;
        /// <summary>Crossings in the pixel and the mean of their values.</summary>
        public double Crossings, CrossValue;
        /// <summary>Length of parting legs in the pixel, in pixel widths, and the mean of their values.</summary>
        public double Divergences, DivergeValue;
    }

    /// <summary>#2261 — one pixel's outcome (see the file header).</summary>
    public struct OutcomeSample
    {
        /// <summary>The category (0 .. FateCount-1), or -1 when none was reached.</summary>
        public int Fate;
        public int FateCount;
        /// <summary>Time to the outcome in the system's own unit.</summary>
        public double Time;
        /// <summary><see cref="Time"/> on the family's 0..1 scale (the one its own shading uses).</summary>
        public double TimeNorm;
        /// <summary>Accepted integrator steps (a map: iterations).</summary>
        public int Steps;
        /// <summary>The fate came from a rule applied at the time limit, not from an exit.</summary>
        public bool Classified;
        /// <summary>State variables the system has (may exceed the eight exposed).</summary>
        public int StateCount;
        public OutcomeVector State;
        public OutcomeVector Monitors;
        /// <summary>Relative change of the declared energy (0 without one).</summary>
        public double EnergyDrift;
        /// <summary>#2266 — <see cref="EnergyDrift"/> is a measured value (the system declares an energy).</summary>
        public bool HasEnergy;
        /// <summary>#2266 — the family's final angle in radians, when it has one (<see cref="HasAngle"/>).</summary>
        public double Angle;
        public bool HasAngle;
        /// <summary>#2149 — the chaos indicators, when the frame computed them (<see cref="HasChaos"/>).</summary>
        public double Ftle, Fli, Megno;
        public bool HasChaos;
        /// <summary>#2234 — the launch plane's largest FTLE (0: not measured there).</summary>
        public double FtleMax;
        /// <summary>#2234 — the Lyapunov exponents (0 past <see cref="LyapunovCount"/>), and the sum of all of them.</summary>
        public OutcomeVector Lyapunov;
        public int LyapunovCount;
        public double LyapunovSum;
        /// <summary>#2234 — the largest drift among the declared invariants (0 without one).</summary>
        public double InvariantDrift;
        /// <summary>#2263 — the Lagrangian descriptor of the launch's future and past, when the frame measured it
        /// (<see cref="HasLagrangian"/>); backward is NaN when only the future was (a map has no past here).</summary>
        public double LagrangianForward, LagrangianBackward;
        public bool HasLagrangian;
        /// <summary>#1525 — Billiard Rays only.</summary>
        public RayPixel Rays;
    }

    /// <summary>#2261 — a theme coloured from the pixel's outcome record.</summary>
    public interface IOutcomeColorMap : IColorMap
    {
        /// <summary>The input groups the theme reads.</summary>
        OutcomeInputs Needs { get; }

        /// <summary>#2234 — Lyapunov exponents the theme reads, counted from the first (0: none; the sum reads
        /// all of them). The more, the longer a launch takes.</summary>
        int ExponentsRead => (Needs & OutcomeInputs.Lyapunov) != 0 ? FracturingFog.Scattering.ScatteringIntegrator.MaxDimension : 0;

        /// <summary>Packed ARGB for one outcome.</summary>
        int MapOutcome(in OutcomeSample s);
    }
}
