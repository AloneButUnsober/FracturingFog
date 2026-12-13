// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Views/HelpDockTether.cs
//
// #2092: "Dock" for the Help Centre. The render surface is a native GPU
// child, so the Help Centre stays its own window; docked, it becomes a
// narrow full-height panel on the main window's right-hand side and follows
// the main window as it moves or changes size. Disposing it (Undock) puts
// the window back where and how big it was. MiniWindowTether does the same
// for the corner mini windows.

using System;
using Avalonia;
using Avalonia.Controls;

namespace FracturingFog.UI.Avalonia.Views;

internal sealed class HelpDockTether : IDisposable
{
    /// <summary>Width of the docked panel, in DIPs.</summary>
    public const double DockedWidth = 480;

    private readonly Window _main;
    private readonly Window _help;
    private readonly PixelPoint _floatPos;
    private readonly double _floatW;
    private readonly double _floatH;
    private readonly IDisposable _boundsSub;
    private readonly IDisposable _stateSub;

    public HelpDockTether(Window main, Window help)
    {
        _main = main;
        _help = help;
        _floatPos = help.Position;
        _floatW = help.Width;
        _floatH = help.Height;
        _main.PositionChanged += OnMainMoved;
        _boundsSub = _main.GetObservable(Visual.BoundsProperty).Subscribe(_ => Apply());
        _stateSub = _main.GetObservable(Window.WindowStateProperty).Subscribe(_ => Apply());
        Apply();
    }

    private void OnMainMoved(object? sender, PixelPointEventArgs e) => Apply();

    /// <summary>Places the panel against the main window's right edge.</summary>
    public void Apply()
    {
        if (!_help.IsVisible || _main.WindowState == WindowState.Minimized) return;
        double scale = _main.DesktopScaling;
        double w = Math.Min(DockedWidth, Math.Max(_help.MinWidth, _main.Bounds.Width * 0.6));
        _help.Width = w;
        _help.Height = Math.Max(_help.MinHeight, _main.Bounds.Height);
        _help.Position = new PixelPoint(
            _main.Position.X + (int)Math.Round((_main.Bounds.Width - w) * scale),
            _main.Position.Y);
    }

    public void Dispose()
    {
        _main.PositionChanged -= OnMainMoved;
        _boundsSub.Dispose();
        _stateSub.Dispose();
        _help.Width = _floatW;
        _help.Height = _floatH;
        _help.Position = _floatPos;
    }
}
