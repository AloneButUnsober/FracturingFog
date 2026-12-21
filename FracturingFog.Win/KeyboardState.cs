// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1671 — is Shift held while FF starts (before any window exists)? Holding it skips the saved
// FF_* switches for that launch.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace FracturingFog.Win;

[SupportedOSPlatform("windows")]
public static class KeyboardState
{
    private const int VK_SHIFT = 0x10;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    /// <summary>True when either Shift key is down now.</summary>
    public static bool IsShiftDown()
    {
        try { return (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0; }
        catch { return false; }
    }
}
