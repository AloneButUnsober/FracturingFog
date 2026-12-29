// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using FracturingFog.Input;

namespace FracturingFog.UI.Avalonia.Input;

/// <summary>
/// #2439: the clicks over the render window that do not belong to the fractal's controller. While a
/// native window shows the picture, <c>NativeMouseForwarder</c> tells them apart; when Avalonia draws it,
/// the events arrive here.
/// </summary>
public sealed class SurfaceInput
{
    private bool _right;
    private long _rightAt;
    private int _rightX, _rightY;

    /// <summary>Toy Mode: the left button moves the window. True when it took the press.</summary>
    public Func<PointerPressedEventArgs, bool>? DragWindow { get; init; }

    /// <summary>The theme editor's Inspect: takes a left click at a screen pixel of the picture.</summary>
    public Func<int, int, bool>? Inspect { get; init; }

    /// <summary>The right button was released; true when it had been dragged.</summary>
    public Action<bool>? RightReleased { get; init; }

    internal bool Takes(PointerPressedEventArgs e, in PointerInput p)
    {
        _right = false;
        if (p.Buttons == PointerButton.Left)
            return DragWindow?.Invoke(e) == true || Inspect?.Invoke(p.X, p.Y) == true;
        if (p.Buttons == PointerButton.Right)
            (_right, _rightAt, _rightX, _rightY) = (true, Stopwatch.GetTimestamp(), p.X, p.Y);
        return false;
    }

    internal void Released(in PointerInput p)
    {
        if (!_right || p.Buttons != PointerButton.Right) return;
        _right = false;
        RightReleased?.Invoke(RightClickRule.WasDrag(Stopwatch.GetElapsedTime(_rightAt).TotalMilliseconds, p.X - _rightX, p.Y - _rightY));
    }

    // Avalonia would open the menu after every right button release, a drag included. The menu key and a
    // long touch have no button and open it as usual.
    internal void MenuAsked(ContextRequestedEventArgs e) { if (_right) e.Handled = true; }
}
