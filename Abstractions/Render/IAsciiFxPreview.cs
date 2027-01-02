// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2514 — the ASCII effects on a small copy of the picture, for the FX panel while the picture itself is not ASCII.

using FracturingFog.Imaging;

namespace FracturingFog.Render;

/// <summary>Has its own effect state, so it does not touch that of the live view. UI thread only.</summary>
public interface IAsciiFxPreview
{
    /// <summary>Take the last frame as the picture. False before there is one.</summary>
    bool Take(int columns, double cellAspect, bool rampFromColor);

    /// <summary>That picture with the effects at <see cref="AsciiFxSettings.TimeSeconds"/>. Null before <see cref="Take"/>.</summary>
    AsciiFrame? Play(AsciiFxSettings fx);
}
