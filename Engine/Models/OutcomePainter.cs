// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// OutcomePainter.cs (#2261)
//
// The colour pass the physics families share: one per frame, one call per traced pixel. In order:
//   • a theme that reads the outcome record (IOutcomeColorMap, #2261) colours every outcome itself;
//   • a categorical (billiard) theme gets the fate, the family's drive as bounces and its 0..1 time;
//   • else no fate = the theme's interior colour, a fate = its Okabe-Ito colour (BilliardColorHelper)
//     times the family's shade (darker for later outcomes).
// Pixels that are not launches never get here: the calculator paints those itself.

using System;

using FracturingFog.Interefaces;

namespace FracturingFog.Models;

public sealed class OutcomePainter
{
    private readonly IOutcomeColorMap? _outcome;
    private readonly IBilliardColorMap? _billiard;
    private readonly uint _none;

    /// <summary>Set up a frame's colours (also sets the theme's MaxIterations).</summary>
    public OutcomePainter(IColorMap map, int maxIterations)
    {
        ArgumentNullException.ThrowIfNull(map);
        map.MaxIterations = maxIterations;
        _outcome = map as IOutcomeColorMap;
        _billiard = map as IBilliardColorMap;
        _none = map.InSetColor | 0xFF000000u;
    }

    /// <summary>One outcome's colour. <paramref name="bounces"/> of <paramref name="maxBounces"/> and
    /// <paramref name="path"/> are what a billiard theme sees; <paramref name="shade"/> is the brightness
    /// of the built-in fate colours.</summary>
    public uint Paint(in OutcomeSample s, int bounces, int maxBounces, float path, float shade)
    {
        if (_outcome != null) return Outcome(_outcome, in s);
        if (_billiard != null)
            return unchecked((uint)_billiard.MapBilliard(s.Fate, s.FateCount, bounces, maxBounces, path)) | 0xFF000000u;
        if (s.Fate < 0) return _none;
        return unchecked((uint)BilliardColorHelper.Shade(BilliardColorHelper.GateColor(s.Fate), shade)) | 0xFF000000u;
    }

    /// <summary>#2261 — an outcome theme's colour, opaque.</summary>
    public static uint Outcome(IOutcomeColorMap map, in OutcomeSample s)
        => unchecked((uint)map.MapOutcome(in s)) | 0xFF000000u;

    /// <summary>#2261 — the outcome record of a built-in family: no classify rule, monitors or declared
    /// energy (those inputs read 0). <paramref name="state"/> is the final state.</summary>
    public static OutcomeSample Sample(int fate, int fateCount, double time, double timeNorm, int steps, ReadOnlySpan<double> state)
        => new()
        {
            Fate = fate, FateCount = fateCount, Time = time, TimeNorm = timeNorm, Steps = steps,
            StateCount = state.Length, State = OutcomeVector.From(state),
        };
}
