// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1311 — what moves inside a slideshow leg, as pure functions of the frame index,
// so the headless --batch slideshow plays it the way the interactive engines do:
//   • the leg's animation (Animation type, or Image / Video with EnableAnimations):
//     picked once per region by AnimationLegPicker, the same rule as
//     SlideshowEngine.ResolveLegAnimation and the video engine's leg animators;
//   • the Adaptive sweep (SlideshowConfig.AdaptiveSweep): one cycle per leg on the
//     wall clock, AdaptiveSweepMath for the curve, looping or parked at the end, as
//     SlideshowEngine.StartAdaptiveSweep / FractalRenderHost.StartVideoLegSweep tick it.
// Audio-reactive sweep timing (cycle = BeatFraction x beat period) needs a live beat
// source; batch uses the leg cadence, the interactive fallback when no BPM is known.

using System;
using System.Collections.Generic;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Models;

namespace FracturingFog.Slideshow;

public static class SlideshowLegMotion
{
    /// <summary>Whether legs of this preset play an animation. Animation type always;
    /// Image and Video only with <see cref="SlideshowConfig.EnableAnimations"/>.</summary>
    public static bool AnimatesLegs(SlideshowConfig? cfg)
        => cfg != null && (cfg.Type == SlideshowType.Animation || cfg.EnableAnimations);

    /// <summary>The animation a region's leg plays, or null for a static leg: not
    /// animating, an empty library, or nothing compatible / allowed by the filters.</summary>
    public static AnimationData? PickLegAnimation(
        SlideshowConfig? cfg, IReadOnlyList<AnimationData> library,
        FractalType regionType, string? regionAnimationName, Func<int, int> nextRandom)
    {
        if (!AnimatesLegs(cfg) || library == null || library.Count == 0) return null;
        var candidates = new List<AnimationLegPicker.Candidate>(library.Count);
        foreach (var a in library)
            if (a != null) candidates.Add(new AnimationLegPicker.Candidate(a.Name, a.TargetFractalTypes, a.Tags));
        string? chosen = AnimationLegPicker.Pick(
            candidates, regionType.ToString(), regionAnimationName,
            cfg!.RandomizeAnimationsByFractalType, cfg.IncludedAnimations, cfg.FilterAnimations, nextRandom);
        if (string.IsNullOrEmpty(chosen)) return null;
        foreach (var a in library)
            if (a != null && string.Equals(a.Name, chosen, StringComparison.OrdinalIgnoreCase)) return a;
        return null;
    }

    /// <summary>Whether the preset sweeps the Adaptive value across each leg.</summary>
    public static bool SweepsAdaptive(SlideshowConfig? cfg) => cfg?.AdaptiveSweep?.Enabled == true;

    /// <summary>Adaptive value at frame <paramref name="frameInLeg"/> of a leg whose
    /// sweep cycle lasts <paramref name="cycleFrames"/> frames; <paramref name="fixedValue"/>
    /// when the sweep is off. Without Loop the value parks at the cycle's end. With
    /// Loop it follows the interactive tick: elapsed runs 0..cycle, resets to 0 and
    /// then advances one tick before the next value, so later cycles run 1..cycle.</summary>
    public static int AdaptiveAt(SlideshowConfig? cfg, int frameInLeg, int cycleFrames, int fixedValue)
    {
        if (!SweepsAdaptive(cfg)) return fixedValue;
        var s = cfg!.AdaptiveSweep;
        int start = Math.Clamp(s.Start, 0, 100), end = Math.Clamp(s.End, 0, 100);
        if (cycleFrames <= 0) return AdaptiveSweepMath.Terminal(start, end, s.Mode);
        int k = Math.Max(0, frameInLeg);
        int elapsed = k <= cycleFrames ? k : (s.Loop ? (k - 1) % cycleFrames + 1 : cycleFrames);
        double phase = elapsed / (double)cycleFrames;
        return AdaptiveSweepMath.Value(phase, start, end, s.Mode);
    }

    /// <summary>Animation clock of frame <paramref name="frameInRegion"/>: the
    /// interactive engine runs a region's animation from the region's start (#987),
    /// so the time counts frames since the region began, at <paramref name="fps"/>.</summary>
    public static double AnimationSeconds(int frameInRegion, int fps)
        => Math.Max(0, frameInRegion) / (double)Math.Max(1, fps);

    /// <summary>Whether <paramref name="animation"/> drives <paramref name="paramName"/>
    /// (the video legs skip the default constant drift for a constant the animation
    /// already moves, as the interactive video engine does).</summary>
    public static bool Drives(AnimationData? animation, string? paramName)
    {
        if (animation == null || string.IsNullOrEmpty(paramName)) return false;
        foreach (var t in animation.Tracks)
            if (string.Equals(t.ParamName, paramName, StringComparison.Ordinal)) return true;
        return false;
    }
}
