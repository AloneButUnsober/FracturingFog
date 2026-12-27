// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using NAudio.Wave;

namespace FracturingFog.Audio
{
    /// <summary>
    /// A capture backend that can run the fractal synth (#2402). The driver attaches the
    /// synth before every start with <see cref="AudioSourceKind.FractalSynth"/>. The samples
    /// always come back through <c>DataAvailable</c>, so a recording works whatever the
    /// routing; the driver decides whether the analyzer hears them.
    /// </summary>
    public interface IFractalSynthPlayer
    {
        /// <param name="source">The synth.</param>
        /// <param name="playOutput">Play it on the speakers, where the backend has any
        /// (<see cref="AudioBackendCapabilities.SynthSpeakers"/>).</param>
        void AttachSynthSource(ISampleProvider source, bool playOutput);
    }
}
