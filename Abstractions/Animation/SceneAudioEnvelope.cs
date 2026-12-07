// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Animation/SceneAudioEnvelope.cs
//
// #2078 — what the Scene Editor timeline draws for the scene's audio file: the
// file's analysis frames (the same OfflineAudioAnalysis timeline the offline
// export samples, #266) taken at a fixed step. The Audio lane draws the RMS level
// as a waveform; each "Audio → target" lane draws the signal its binding reads.
// The host bakes it (the Audio project decodes the file); this type is plain data.

using System;

using FracturingFog.Audio;

namespace FracturingFog.Abstractions.Animation;

/// <summary>Analysis frames of an audio file at a fixed time step (#2078).</summary>
public sealed class SceneAudioEnvelope
{
    /// <summary>Default step between frames, seconds.</summary>
    public const double DefaultStepSeconds = 0.05;

    /// <summary>Most frames kept (about 1 hour at the default step).</summary>
    public const int MaxFrames = 72_000;

    public SceneAudioEnvelope(AudioModulationFrame[] frames, double stepSeconds)
    {
        Frames = frames ?? throw new ArgumentNullException(nameof(frames));
        StepSeconds = stepSeconds > 0 && double.IsFinite(stepSeconds) ? stepSeconds : DefaultStepSeconds;
    }

    /// <summary>One frame per <see cref="StepSeconds"/>, from 0 s.</summary>
    public AudioModulationFrame[] Frames { get; }

    public double StepSeconds { get; }

    /// <summary>Length covered, seconds.</summary>
    public double DurationSeconds => Frames.Length * StepSeconds;

    /// <summary>Sample a seekable source (e.g. an offline analysis) every
    /// <paramref name="stepSeconds"/> over <paramref name="durationSeconds"/>.</summary>
    public static SceneAudioEnvelope Sample(Func<double, AudioModulationFrame> sampleAt, double durationSeconds, double stepSeconds = DefaultStepSeconds)
    {
        ArgumentNullException.ThrowIfNull(sampleAt);
        double step = stepSeconds > 0 && double.IsFinite(stepSeconds) ? stepSeconds : DefaultStepSeconds;
        int n = durationSeconds > 0 && double.IsFinite(durationSeconds)
            ? (int)global::System.Math.Min(MaxFrames, global::System.Math.Ceiling(durationSeconds / step))
            : 0;
        var frames = new AudioModulationFrame[n];
        for (int i = 0; i < n; i++) frames[i] = sampleAt(i * step);
        return new SceneAudioEnvelope(frames, step);
    }

    /// <summary>The frame at <paramref name="seconds"/> (inactive outside the file).</summary>
    public AudioModulationFrame At(double seconds)
    {
        if (Frames.Length == 0 || !(seconds >= 0)) return AudioModulationFrame.Inactive;
        long i = (long)(seconds / StepSeconds);
        return i < Frames.Length ? Frames[i] : AudioModulationFrame.Inactive;
    }

    /// <summary>The largest RMS level between <paramref name="from"/> and
    /// <paramref name="to"/> seconds (a waveform column), 0 outside the file.</summary>
    public float PeakRms(double from, double to) => Peak(from, to, f => f.Rms);

    /// <summary>The largest value of <paramref name="kind"/> between
    /// <paramref name="from"/> and <paramref name="to"/> seconds.</summary>
    public float PeakSignal(AudioSignalKind kind, double from, double to) => Peak(from, to, f => f.Signal(kind));

    private float Peak(double from, double to, Func<AudioModulationFrame, float> pick)
    {
        if (Frames.Length == 0) return 0f;
        long a = (long)global::System.Math.Floor(global::System.Math.Max(0, from) / StepSeconds);
        long b = (long)global::System.Math.Floor(global::System.Math.Max(0, to) / StepSeconds);
        if (b < a) (a, b) = (b, a);
        if (a >= Frames.Length) return 0f;
        b = global::System.Math.Min(b, Frames.Length - 1);
        float m = 0f;
        for (long i = a; i <= b; i++)
        {
            float v = pick(Frames[i]);
            if (v > m) m = v;
        }
        return m;
    }
}
