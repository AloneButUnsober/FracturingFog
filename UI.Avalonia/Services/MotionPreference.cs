// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2514 — does the system ask for less motion? Windows: "Animation effects" under Accessibility. macOS: "Reduce
// motion". Linux: GNOME's "enable-animations", which other desktops keep as well; without it motion is fine.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FracturingFog.UI.Avalonia.Services;

public static class MotionPreference
{
    /// <summary>Tests: not the system's answer but this one.</summary>
    internal static bool? Forced { get; set; }

    private static readonly Lazy<bool> s_gnome = new(AskGnome);

    /// <summary>Previews stand still. Cheap enough to ask each time a window gets the focus.</summary>
    public static bool Reduced
    {
        get
        {
            if (Forced is { } f) return f;
            try
            {
                if (OperatingSystem.IsWindows()) return SystemParametersInfoW(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, out int on, 0) && on == 0;
                if (OperatingSystem.IsMacOS()) return AskMac();
                return OperatingSystem.IsLinux() && s_gnome.Value;
            }
            catch { return false; }
        }
    }

    private static bool AskMac()
    {
        nint workspace = Send(objc_getClass("NSWorkspace"), sel_registerName("sharedWorkspace"));
        return workspace != 0 && SendBool(workspace, sel_registerName("accessibilityDisplayShouldReduceMotion")) != 0;
    }

    private static bool AskGnome()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("gsettings", "get org.gnome.desktop.interface enable-animations") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
            return p != null && p.WaitForExit(500) && p.StandardOutput.ReadToEnd().Trim() == "false";
        }
        catch { return false; }
    }

    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action, uint param, out int value, uint ini);
    [DllImport("/usr/lib/libobjc.A.dylib")] private static extern nint objc_getClass(string name);
    [DllImport("/usr/lib/libobjc.A.dylib")] private static extern nint sel_registerName(string name);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern nint Send(nint self, nint what);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern byte SendBool(nint self, nint what);
}
