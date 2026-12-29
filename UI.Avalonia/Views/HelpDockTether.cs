// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Views/HelpDockTether.cs
//
// #2092: "Dock" for the Help Centre. The Help Centre stays its own
// window, which workspaces save, and leaves the picture free; docked, it becomes a
// full-height panel BESIDE the main window — against its right edge, or its
// left edge when the screen has no room on the right — and follows the main
// window as it moves or changes size. Only when the main window fills the
// screen (no room either side) does the panel sit over the render's right
// edge. A drag of the docked panel is kept as an offset from that place
// (the next move of the main window doesn't snap it back). Disposing it
// (Undock) puts the window back where and how big it was. MiniWindowTether
// does the same for the corner mini windows. #2093: the help drawer uses
// it too (narrower, nothing to restore). The placement rule is
// HelpDockPlacement (Abstractions, tested).

using System;
using Avalonia;
using Avalonia.Controls;
using FracturingFog.Help;

namespace FracturingFog.UI.Avalonia.Views;

internal sealed class HelpDockTether : IDisposable
{
    /// <summary>Width the docked panel asks for, in DIPs (outer, frame included).</summary>
    public const double DockedWidth = 640;
    /// <summary>Narrowest the docked panel gets beside the main window, in DIPs.</summary>
    public const double MinDockedWidth = 360;

    private readonly Window _main;
    private readonly Window _help;
    private readonly PixelPoint _floatPos;
    private readonly double _floatW;
    private readonly double _floatH;
    private readonly IDisposable _boundsSub;
    private readonly IDisposable _stateSub;
    private PixelPoint _lastApplied;
    private bool _hasApplied;
    private PixelPoint _userOffset;
    private readonly double _width;
    private readonly double _minWidth;
    private readonly bool _restore;

    /// <param name="width">Width asked for (DIPs); <see cref="DockedWidth"/> by default.</param>
    /// <param name="restore">Put the window back where and how big it was on Dispose (Undock).</param>
    public HelpDockTether(Window main, Window help, double width = DockedWidth, double minWidth = MinDockedWidth, bool restore = true)
    {
        _main = main;
        _help = help;
        _width = width;
        _minWidth = minWidth;
        _restore = restore;
        _floatPos = help.Position;
        _floatW = help.Width;
        _floatH = help.Height;
        _main.PositionChanged += OnMainMoved;
        _help.PositionChanged += OnHelpMoved;
        _boundsSub = _main.GetObservable(Visual.BoundsProperty).Subscribe(_ => Apply());
        _stateSub = _main.GetObservable(Window.WindowStateProperty).Subscribe(_ => Apply());
        Apply();
    }

    /// <summary>Which side the panel is on after the last <see cref="Apply"/>.</summary>
    public HelpDockSide Side { get; private set; }

    private void OnMainMoved(object? sender, PixelPointEventArgs e) => Apply();

    // The user dragged the docked panel: keep it there relative to the main
    // window instead of snapping back on the next main-window move.
    private void OnHelpMoved(object? sender, PixelPointEventArgs e)
    {
        if (!_hasApplied || _help.Position == _lastApplied) return;
        _userOffset = new PixelPoint(
            _userOffset.X + _help.Position.X - _lastApplied.X,
            _userOffset.Y + _help.Position.Y - _lastApplied.Y);
        _lastApplied = _help.Position;
    }

    /// <summary>Places the panel beside the main window.</summary>
    public void Apply()
    {
        if (!_help.IsVisible || _main.WindowState == WindowState.Minimized) return;
        double scale = _main.DesktopScaling;
        // Outer sizes (frame included) where the platform reports them.
        Size mainFrame = _main.FrameSize ?? _main.ClientSize;
        double helpChromeW = Math.Max(0, (_help.FrameSize?.Width ?? _help.Width) - _help.ClientSize.Width);
        double helpChromeH = Math.Max(0, (_help.FrameSize?.Height ?? _help.Height) - _help.ClientSize.Height);
        var mainRect = new HelpRect(_main.Position.X, _main.Position.Y,
            (int)Math.Round(mainFrame.Width * scale), (int)Math.Round(mainFrame.Height * scale));
        int pad = (int)Math.Round(_width * scale);
        var wa = _main.Screens.ScreenFromWindow(_main)?.WorkingArea;
        var work = wa is { } r
            ? new HelpRect(r.X, r.Y, r.Width, r.Height)
            : new HelpRect(mainRect.X - pad, mainRect.Y, mainRect.Width + 2 * pad, mainRect.Height);

        var p = HelpDockPlacement.Place(mainRect, work, pad, (int)Math.Round(_minWidth * scale));
        Side = p.Side;
        _help.Width = Math.Max(_help.MinWidth, p.Rect.Width / scale - helpChromeW);
        _help.Height = Math.Max(_help.MinHeight, p.Rect.Height / scale - helpChromeH);
        var pos = new PixelPoint(p.Rect.X + _userOffset.X, p.Rect.Y + _userOffset.Y);
        _lastApplied = pos;
        _hasApplied = true;
        _help.Position = pos;
    }

    public void Dispose()
    {
        _main.PositionChanged -= OnMainMoved;
        _help.PositionChanged -= OnHelpMoved;
        _boundsSub.Dispose();
        _stateSub.Dispose();
        if (!_restore) return;
        _help.Width = _floatW;
        _help.Height = _floatH;
        _help.Position = _floatPos;
    }
}
