// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

namespace FracturingFog.Audio
{
    /// <summary>
    /// #2084 — live tuning hooks of a spectral-flux beat detector, for the
    /// Fractured Waves analyzer view: read the recent flux history (with the
    /// frames that fired a beat) and change the sensitivity and per-band flux
    /// weights while the music plays, so they are tuned by eye instead of blind.
    /// Optional: a plain <see cref="IBeatSource"/> without it still drives the
    /// meters, just without the flux graph.
    /// </summary>
    public interface IBeatDetectorTuning
    {
        /// <summary>Onset sensitivity 0..1 (higher = lower threshold = more beats).</summary>
        float Sensitivity { get; set; }

        /// <summary>Set the 5 per-band flux weights (Bass, LowMid, Mid, HighMid, High).</summary>
        void SetBandWeights(ReadOnlySpan<float> weights);

        /// <summary>A copy of the current 5 per-band flux weights.</summary>
        float[] GetBandWeights();

        /// <summary>
        /// Copy the recent weighted-flux frames, oldest first, into
        /// <paramref name="flux"/> and whether each frame fired a beat into
        /// <paramref name="beats"/>. Returns the number of frames written (at most
        /// the shorter span). <paramref name="mean"/> / <paramref name="std"/> are
        /// the statistics of the detector's whole adaptive window, so
        /// <c>mean + BeatThreshold.Multiplier(s) * std</c> is the threshold the
        /// next frame is tested against at sensitivity <c>s</c>.
        /// </summary>
        int CopyFluxHistory(Span<float> flux, Span<bool> beats, out float mean, out float std);
    }

    /// <summary>#2084 — the detector's sensitivity → threshold rule, shared by
    /// <c>BeatAnalyzer</c> and the analyzer view's threshold line. A simple
    /// adaptive onset threshold (mean + k·std of the recent spectral flux); for the
    /// general technique see Bello et al., "A Tutorial on Onset Detection in Music
    /// Signals", IEEE TSAP 13(5), 2005 (Docs/Resources-Bibliography.md, Audio analysis).</summary>
    public static class BeatThreshold
    {
        /// <summary>Standard deviations above the mean a frame's flux must reach
        /// to count as an onset: 2.5 at sensitivity 0 down to 1.0 at 1.</summary>
        public static float Multiplier(float sensitivity)
            => 2.5f - 1.5f * Math.Clamp(sensitivity, 0f, 1f);

        /// <summary>Inverse of <see cref="Multiplier"/>: the sensitivity whose
        /// threshold sits <paramref name="k"/> standard deviations above the mean.</summary>
        public static float SensitivityFor(float k)
            => Math.Clamp((2.5f - k) / 1.5f, 0f, 1f);
    }
}
