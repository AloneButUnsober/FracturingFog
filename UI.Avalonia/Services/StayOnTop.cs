// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Services/StayOnTop.cs
//
// #2471 — which tool windows stay above other programs: those that are pinned, and all of them while the
// render window has On Top. One place decides for all windows, because Windows does not keep them apart:
// a window that stops being topmost takes its owner and the owner's other windows with it (measured on
// Windows 11: unpinning one tool window also unpinned the next, and switched the render window's On Top
// off). Avalonia does not hear of that, so its Topmost property then says what is no longer so.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

using Avalonia.Controls;

namespace FracturingFog.UI.Avalonia.Services;

internal static class StayOnTop
{
    private static readonly HashSet<Window> s_open = new();

    /// <summary>The render window; set by tests, which have no desktop lifetime.</summary>
    internal static Func<Window?> Main { get; set; } = () => WindowService.ActiveMainWindow;

    public static void Attach(Window win)
    {
        // Also after Hide: showing the window again gives it a new owner, and that sets its place anew.
        win.Opened += (_, _) => { s_open.Add(win); Refresh(); };
        win.Closed += (_, _) => s_open.Remove(win);
    }

    /// <summary>Puts every window where it belongs. After a change of Pin or On Top.</summary>
    public static void Refresh()
    {
        var main = Main();
        bool all = main?.Topmost == true;
        foreach (var w in s_open)
            if (w.Topmost != (all || w is PanelHostWindow { Pinned: true })) w.Topmost = !w.Topmost;
        if (!OperatingSystem.IsWindows()) return;
        if (all) Restore(main!);
        foreach (var w in s_open.Where(w => w.Topmost)) Restore(w);
    }

    private const int ExStyle = -20;
    private const long ExTopmost = 0x8;
    private const uint NoSizeMoveActivate = 0x1 | 0x2 | 0x10;

    /// <summary>What Windows itself says.</summary>
    internal static bool IsReallyTopmost(Window w)
        => Handle(w) is var h && h != IntPtr.Zero && (GetWindowLongPtr(h, ExStyle).ToInt64() & ExTopmost) != 0;

    // Only where it was lost: the call also puts the window in front of the other topmost ones.
    private static void Restore(Window w)
    {
        var h = Handle(w);
        if (!w.IsVisible || h == IntPtr.Zero || IsReallyTopmost(w)) return;
        SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, NoSizeMoveActivate);
    }

    private static IntPtr Handle(Window w)
        => w.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } h ? h.Handle : IntPtr.Zero;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int w, int h, uint flags);
}
