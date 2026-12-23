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
        /// <summary>ftle / fli / megno: reserved, 0 until #2149.</summary>
        Chaos = 16,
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
        /// <summary>Reserved for the chaos indicators (#2149): 0 until then.</summary>
        public double Ftle, Fli, Megno;
    }

    /// <summary>#2261 — a theme coloured from the pixel's outcome record.</summary>
    public interface IOutcomeColorMap : IColorMap
    {
        /// <summary>The input groups the theme reads.</summary>
        OutcomeInputs Needs { get; }

        /// <summary>Packed ARGB for one outcome.</summary>
        int MapOutcome(in OutcomeSample s);
    }
}
