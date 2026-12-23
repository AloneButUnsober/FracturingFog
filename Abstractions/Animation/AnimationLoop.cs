// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;

namespace FracturingFog.Abstractions.Animation;

/// <summary>
/// #2198 (U2 of #2195) — the frame clock of a procedural animation, shared by the live
/// look-ahead cache and the batch video. Frame <c>k</c> at <c>fps</c> frames a second is
/// the animation's pose at <see cref="FrameTime"/> = <c>k / fps</c>
/// (<see cref="AnimationDataExtensions.ApplyAt"/>), which is how
/// <c>BatchRenderer</c>'s <c>--animation</c> video poses each frame. Every
/// <see cref="AnimationMode"/> is periodic in its phase, so a whole animation repeats
/// after the least common multiple of its tracks' repeats (<see cref="LoopSeconds"/>);
/// when that is a whole number of frames the frames repeat exactly and a cache of
/// <see cref="LoopFrames"/> frames plays the animation for ever.
/// </summary>
public static class AnimationLoop
{
    /// <summary>Longest loop looked for, in seconds; past it the animation is played
    /// straight (look-ahead only, no loop).</summary>
    public const double MaxLoopSeconds = 600;

    /// <summary>Most frames a loop may have.</summary>
    public const int MaxLoopFrames = 100_000;

    /// <summary>Seconds into playback of frame <paramref name="frame"/>.</summary>
    public static double FrameTime(int frame, double fps) => frame / fps;

    /// <summary>Seconds a track takes to come back to its start: its
    /// <see cref="AnimationMotion.RepeatSeconds"/> at the frequency's size (a negative
    /// frequency runs the same motion backwards). +∞ for a track that does not move
    /// (Hold, off, zero frequency).</summary>
    public static double TrackRepeatSeconds(AnimationTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (!track.Enabled || track.Mode == AnimationMode.Hold || track.FrequencyHz == 0
            || !double.IsFinite(track.FrequencyHz))
            return double.PositiveInfinity;
        double p = AnimationMotion.PeriodSeconds(System.Math.Abs(track.FrequencyHz));
        return track.Mode == AnimationMode.Lissajous && track.Min != track.Max ? 4 * p : p;
    }

    /// <summary>Seconds after which every moving track of <paramref name="data"/> is back
    /// at its start together: the least common multiple of their repeats. 0 when no
    /// track moves; +∞ when there is no common repeat within
    /// <paramref name="maxSeconds"/>.</summary>
    public static double LoopSeconds(AnimationData data, double maxSeconds = MaxLoopSeconds)
    {
        ArgumentNullException.ThrowIfNull(data);
        var reps = new List<double>();
        double longest = 0;
        foreach (var t in data.Tracks)
        {
            if (t == null || string.IsNullOrWhiteSpace(t.ParamName)) continue;
            double r = TrackRepeatSeconds(t);
            if (!double.IsFinite(r) || r <= 0) continue;
            reps.Add(r);
            longest = System.Math.Max(longest, r);
        }
        if (reps.Count == 0) return 0;
        for (int n = 1; longest * n <= maxSeconds * (1 + 1e-12); n++)
        {
            double p = longest * n;
            bool all = true;
            foreach (double r in reps)
                if (!IsWholeMultiple(p, r)) { all = false; break; }
            if (all) return p;
        }
        return double.PositiveInfinity;
    }

    /// <summary>Frames in one loop at <paramref name="fps"/>: <see cref="LoopSeconds"/> ×
    /// fps when that is a whole number of frames (so frame <c>k + LoopFrames</c> is frame
    /// <c>k</c> exactly), else 0 (play straight, no loop). 1 when nothing moves.</summary>
    public static int LoopFrames(AnimationData data, double fps)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!(fps > 0) || !double.IsFinite(fps)) return 0;
        double secs = LoopSeconds(data);
        if (secs == 0) return 1;
        if (!double.IsFinite(secs)) return 0;
        double frames = secs * fps;
        double whole = System.Math.Round(frames);
        if (whole < 1 || whole > MaxLoopFrames || System.Math.Abs(frames - whole) > 1e-6 * System.Math.Max(1, whole)) return 0;
        return (int)whole;
    }

    private static bool IsWholeMultiple(double p, double r)
    {
        double q = p / r;
        return System.Math.Abs(q - System.Math.Round(q)) <= 1e-9 * System.Math.Max(1, q);
    }
}
