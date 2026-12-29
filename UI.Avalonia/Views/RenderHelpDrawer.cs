// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2475: the help drawer of the main window, on the right of its picture (RenderOverlay.Side). HelpDrawer
// decides which drawer is open; there is one at a time. Without room on the picture, or with the native
// window showing it, F1 in the main window opens the Help Centre instead.

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

internal sealed class RenderHelpDrawer(Window window, RenderOverlay overlay)
{
    private Pane? _pane;

    public Window Window { get; } = window;

    /// <summary>The Help Centre is open; help goes there then.</summary>
    public Func<bool> HelpCentreOpen { get; init; } = () => false;

    public bool CanShow => overlay.HasRoomForSide && !HelpCentreOpen();

    /// <summary>It is on the picture now (it is away while the picture has no room for it).</summary>
    public bool IsShown => _pane != null && overlay.IsSideShown;

    /// <summary>Keys go to the page, not to the picture.</summary>
    public bool HasKeyboard => IsShown && _pane!.IsKeyboardFocusWithin;

    public bool Holds(Visual? v) => _pane != null && v != null && (ReferenceEquals(v, _pane) || _pane.IsVisualAncestorOf(v));

    internal void Put(HelpDrawerViewModel vm)
    {
        _pane = new Pane(overlay, new HelpDrawerView { DataContext = vm });
        overlay.Side = _pane;
    }

    public void Close()
    {
        if (_pane == null) return;
        overlay.Side = null;
        _pane = null;
    }

    /// <summary>Esc closes the drawer before it does anything else. False when none is shown.</summary>
    public bool OnEscape()
    {
        if (!IsShown) return false;
        Close();
        return true;
    }

    // The page with a grip along its left edge.
    private sealed class Pane : DockPanel
    {
        private readonly RenderOverlay _overlay;
        private double _from;
        private bool _dragging;

        public Pane(RenderOverlay overlay, Control page)
        {
            _overlay = overlay;
            Width = Kept();
            Background = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x16));   // no picture shines through text to read
            var grip = new Border
            {
                Name = "HelpDrawerGrip",
                Width = 6,
                Background = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)),
                Cursor = new Cursor(StandardCursorType.SizeWestEast),
                VerticalAlignment = VerticalAlignment.Stretch,
            };
            ToolTip.SetTip(grip, "Drag to change the width");
            grip.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;
                _from = e.GetPosition(_overlay).X + Bounds.Width;
                _dragging = true;
                e.Pointer.Capture(grip);
                e.Handled = true;
            };
            grip.PointerMoved += (_, e) =>
            {
                if (!_dragging) return;
                Width = Math.Clamp(_from - e.GetPosition(_overlay).X, RenderOverlay.SideMinWidth, _overlay.SideMaxWidth);
                _overlay.Follow();
            };
            grip.PointerReleased += (_, _) => Done();
            grip.PointerCaptureLost += (_, _) => Done();
            SetDock(grip, Dock.Left);
            Children.Add(grip);
            Children.Add(page);
        }

        private void Done()
        {
            if (!_dragging) return;
            _dragging = false;
            var prefs = UiScaleStore.LoadPrefs();
            prefs.HelpDrawerWidth = Width;
            UiScaleStore.SavePrefs(prefs);
        }

        private static double Kept()
        {
            double w = UiScaleStore.LoadPrefs().HelpDrawerWidth;
            return w >= RenderOverlay.SideMinWidth && w <= 4000 ? w : HelpDrawer.Width;
        }
    }
}
