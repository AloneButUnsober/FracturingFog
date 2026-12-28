// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2438: how many presented frames may wait for the screen. Windows' default is three, so when
// frames came faster than the screen shows them (a light drag) each picture arrived up to two
// refreshes later than it had to. With one, Present waits instead, at the same frame rate.
// IDXGIDevice1::SetMaximumFrameLatency and the swap chain's waitable object are described in
// Microsoft's DXGI documentation (Docs/Resources-Bibliography.md#ms-dxgi-frame-latency).

using System;

namespace FracturingFog.Rendering;

/// <summary>#2438: the limit on frames that wait for the screen, for both Direct3D presenters.</summary>
public static class FrameQueue
{
    /// <summary>Developer switch: 1 (default) to 3 (Windows' own, the behaviour before #2438).</summary>
    public const string EnvName = "FF_FRAME_QUEUE";

    /// <summary>The limit for a renderer made now.</summary>
    public static uint Limit => Parse(Environment.GetEnvironmentVariable("FF_FRAME_QUEUE"));

    public static uint Parse(string? value) => uint.TryParse(value, out uint n) && n is >= 1 and <= 3 ? n : 1;
}
