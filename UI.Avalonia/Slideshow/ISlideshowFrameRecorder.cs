// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

namespace FracturingFog.UI.Avalonia.Slideshow;

/// <summary>Sink for slideshow frames captured during a recorded run.
/// Concrete implementation lives in the host (WinExe) so the UI.Avalonia
/// project does not depend on System.Drawing-backed encoders.</summary>
public interface ISlideshowFrameRecorder : IDisposable
{
    /// <summary>Absolute path of the directory frames are being written to
    /// (or any sink-specific identifier the host shows in dialogs).</summary>
    string Sink { get; }

    /// <summary>Encoded frame width. May be cropped to even (the PNG writer
    /// does, for H.264), so it can be one less than the source buffers pushed
    /// via <see cref="WriteFrame"/>: never compare frame sizes against it
    /// (<see cref="SlideshowFrameCapture"/> keeps the source size).</summary>
    int Width { get; }
    int Height { get; }

    /// <summary>Number of frames the sink has successfully accepted.</summary>
    int FrameCount { get; }

    /// <summary>Append one BGRA32 frame. Sink copies the buffer before
    /// returning (engine reuses its blend array).</summary>
    void WriteFrame(uint[] bgra);
}
