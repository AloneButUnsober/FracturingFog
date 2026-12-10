// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Animation/AnimationMotion.cs
//
// #2080 — the one sampler behind every procedural animation track: the
// animators (ProceduralAnimator and subclasses) call it each tick with their
// integrated phase, and the Animation Editor's motion curves and complex-c path
// call it at the phase a given second reaches. One set of formulas, so the
// editor's picture cannot drift from playback.

using System;
using System.Numerics;

namespace FracturingFog.Abstractions.Animation;

/// <summary>The procedural motion shapes of <see cref="AnimationMode"/> as pure
/// functions of the track's phase (radians).</summary>
public static class AnimationMotion
{
    private const double TwoPi = 2.0 * global::System.Math.PI;

    /// <summary>The phase a track reaches <paramref name="seconds"/> after it
    /// starts: its offset plus <c>2π · FrequencyHz · seconds</c> (the animators
    /// integrate the same rate tick by tick).</summary>
    public static double PhaseAt(AnimationTrack track, double seconds)
    {
        ArgumentNullException.ThrowIfNull(track);
        return track.PhaseOffsetRadians + TwoPi * track.FrequencyHz * seconds;
    }

    /// <summary>Triangle wave in <c>[0,1]</c> with period 2π: 0 at phase 0,
    /// 1 at π, back to 0 at 2π.</summary>
    public static double TriangleUnit(double phase)
    {
        double normalized = (phase / TwoPi);
        double frac = normalized - global::System.Math.Floor(normalized);
        return 1.0 - global::System.Math.Abs(2.0 * frac - 1.0);
    }

    /// <summary>Sawtooth in <c>[0,1)</c> with period 2π: 0 at phase 0, rising
    /// towards 1, wrapping back to 0.</summary>
    public static double SawtoothUnit(double phase)
    {
        double normalized = (phase / TwoPi);
        return normalized - global::System.Math.Floor(normalized);
    }

    /// <summary>The scalar shape of <paramref name="mode"/> in <c>[0,1]</c>
    /// (Hold and the complex-only CardioidApproach sit at 0; Lissajous on a
    /// scalar is a sine).</summary>
    public static double Unit(AnimationMode mode, double phase) => mode switch
    {
        AnimationMode.Hold => 0.0,
        AnimationMode.Sine => 0.5 + 0.5 * global::System.Math.Sin(phase),
        AnimationMode.Triangle => TriangleUnit(phase),
        AnimationMode.Linear => SawtoothUnit(phase),
        AnimationMode.Lissajous => 0.5 + 0.5 * global::System.Math.Sin(phase),
        _ => 0.0,
    };

    /// <summary>The scalar value at <paramref name="phase"/>, mapped into
    /// <c>[Min, Max]</c> (before any integer / enum rounding).</summary>
    public static double Scalar(AnimationTrack track, double phase)
    {
        ArgumentNullException.ThrowIfNull(track);
        double t = Unit(track.Mode, phase);
        return track.Min + (track.Max - track.Min) * t;
    }

    /// <summary>The complex value at <paramref name="phase"/>.
    /// <list type="bullet">
    /// <item><b>Lissajous</b>: a polar sweep about (CenterX, CenterY); the angle is
    /// the phase plus the offset (the offset counts twice, as the animator always
    /// has: the phase starts at it); the radius is Min, or swings between Min and
    /// Max at a quarter of the angular rate.</item>
    /// <item><b>CardioidApproach</b>: the internal angle θ sweeps <c>[Min, Max]</c>
    /// as a triangle wave and c is the main-cardioid point of multiplier
    /// <c>e^{2πiθ}</c> (<see cref="ParabolicImplosionMath.CardioidPoint"/>).</item>
    /// <item>Any other mode: the scalar shape on the real axis.</item>
    /// </list></summary>
    public static Complex ComplexAt(AnimationTrack track, double phase)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (track.Mode == AnimationMode.Lissajous)
        {
            double r = (track.Min == track.Max)
                ? track.Min
                : track.Min + (track.Max - track.Min) * (0.5 + 0.5 * global::System.Math.Sin(phase * 0.25));
            double ang = phase + track.PhaseOffsetRadians;
            return new Complex(
                track.CenterX + r * global::System.Math.Cos(ang),
                track.CenterY + r * global::System.Math.Sin(ang));
        }
        if (track.Mode == AnimationMode.CardioidApproach)
        {
            double theta = track.Min + (track.Max - track.Min) * TriangleUnit(phase);
            return ParabolicImplosionMath.CardioidPoint(theta);
        }
        return new Complex(Scalar(track, phase), 0.0);
    }

    /// <summary>The value a <paramref name="kind"/> parameter receives from
    /// <paramref name="scalar"/>: integers and enum ladder indices are rounded to
    /// the nearest whole number, as the animators apply them.</summary>
    public static double Quantize(AnimatableParamKind kind, double scalar)
        => kind is AnimatableParamKind.ScalarInt or AnimatableParamKind.Enum
            ? global::System.Math.Round(scalar)
            : scalar;

    /// <summary>The shapes that only make sense on a complex parameter.</summary>
    public static bool IsComplexOnly(AnimationMode mode)
        => mode is AnimationMode.Lissajous or AnimationMode.CardioidApproach;

    /// <summary>Seconds per cycle at <paramref name="frequencyHz"/> (infinity at 0).</summary>
    public static double PeriodSeconds(double frequencyHz)
        => frequencyHz > 0 ? 1.0 / frequencyHz : double.PositiveInfinity;

    /// <summary>Seconds a <paramref name="mode"/> track takes to come back to its
    /// start. A Lissajous whose radius swings (Min ≠ Max) repeats only after four
    /// turns, since the radius moves at a quarter of the angular rate.</summary>
    public static double RepeatSeconds(AnimationTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        double p = PeriodSeconds(track.FrequencyHz);
        return track.Mode == AnimationMode.Lissajous && track.Min != track.Max ? 4 * p : p;
    }
}
