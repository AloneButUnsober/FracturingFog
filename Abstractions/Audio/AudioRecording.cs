// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

namespace FracturingFog.Audio
{
    /// <summary>Why a recording of live audio ended (#773).</summary>
    public enum AudioRecordingEnd
    {
        /// <summary>The user stopped it, or capture stopped (app closing included).</summary>
        Stopped,
        /// <summary>Capture moved to another source, or the device changed its sample format.</summary>
        SourceChanged,
        /// <summary>The file reached the largest size FF's own WAVE reader takes.</summary>
        SizeLimit,
        /// <summary>The device or the disk failed; what was written until then is kept.</summary>
        Failed,
    }

    /// <summary>A finished recording. <paramref name="Path"/> is null when no audio
    /// arrived, in which case no file was made.</summary>
    public sealed record AudioRecordingResult(string? Path, TimeSpan Duration, AudioRecordingEnd End, string? Error = null);

    /// <summary>#773 — what a form needs to record the live audio to a file. All members
    /// are called from the UI thread.</summary>
    public interface IAudioRecordingControl
    {
        /// <summary>The live source can be recorded now: capture runs, and not from a file.</summary>
        bool CanRecord { get; }
        bool IsRecording { get; }
        /// <summary>Length of the audio written so far.</summary>
        TimeSpan Elapsed { get; }
        /// <summary>The last finished recording of this session, or null.</summary>
        AudioRecordingResult? Last { get; }
        /// <summary>Start recording. Returns null, or why it could not start.</summary>
        string? Start();
        void Stop();
    }
}
