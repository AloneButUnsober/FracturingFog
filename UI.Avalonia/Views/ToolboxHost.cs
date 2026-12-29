// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2480: where the toolbox lies: on the picture of the main window, or, while the native window
/// shows the picture, in a small window that goes along with the main one.</summary>
internal sealed class ToolboxHost : IDisposable
{
    /// <summary>From the edge where it rests, and how near it is drawn there.</summary>
    public const double Rest = 12, Snap = 14;

    private readonly Window _main;
    private readonly RenderOverlay _overlay;
    private readonly ToolboxViewModel _box;
    private readonly ToolboxView _view;
    private Window? _window;
    private bool _allowed;
    private (Control Holder, Point Grab, Point At)? _drag;   // At: in the picture

    public ToolboxHost(ShellViewModel shell, PickerPanels panels, Window main, RenderOverlay overlay)
    {
        _main = main;
        _overlay = overlay;
        _box = shell.Toolbox;
        _view = new ToolboxView(shell, panels);
        _view.Grip.PointerPressed += OnGrip;
        _view.SizeChanged += (_, _) => Put();
        _view.Done += GiveBackKeyboard;
        _box.PropertyChanged += OnBox;
        overlay.FloatRoomChanged += OnRoom;
        main.PositionChanged += OnMoved;
        main.SizeChanged += OnRoom;
        main.PropertyChanged += OnMain;
    }

    public ToolboxView View => _view;
    internal Window? Window => _window;
    public bool IsShown => _view.Parent != null;

    public void Dispose()
    {
        _box.PropertyChanged -= OnBox;
        _overlay.FloatRoomChanged -= OnRoom;
        _main.PositionChanged -= OnMoved;
        _main.SizeChanged -= OnRoom;
        _main.PropertyChanged -= OnMain;
        Leave();
    }

    /// <summary>The window is not in a mode that shows the picture alone.</summary>
    public bool Allowed
    {
        get => _allowed;
        set { _allowed = value; Follow(); }
    }

    private void OnBox(object? s, PropertyChangedEventArgs e) { if (e.PropertyName is nameof(ToolboxViewModel.IsVisible) or nameof(ToolboxViewModel.Place)) Follow(); }
    private void OnRoom(object? s, EventArgs e) => Dispatcher.UIThread.Post(Follow, DispatcherPriority.Loaded);   // not in the middle of a layout pass
    private void OnMoved(object? s, PixelPointEventArgs e) => Put();
    private void OnMain(object? s, AvaloniaPropertyChangedEventArgs e) { if (e.Property == global::Avalonia.Controls.Window.WindowStateProperty) OnRoom(s, e); }

    private Visual? Picture => _overlay.GetVisualParent();
    private Size Room => _window == null && _overlay.Usable ? _overlay.FloatRoom : Picture is { } p ? p.Bounds.Size / UiScaleService.Scale : default;

    private void Follow()
    {
        bool on = _allowed && _box.IsVisible;
        bool inWindow = on && !_overlay.Usable && _main.IsVisible && _main.WindowState != WindowState.Minimized;
        bool onPicture = on && _overlay.Usable;
        if (!inWindow && !onPicture) { Leave(); return; }
        if (onPicture && _view.Parent != _overlay.Floats)
        {
            Leave();
            _view.LieOnPicture(true);
            _overlay.Floats.Children.Insert(0, _view);   // the panels lie over it
        }
        else if (inWindow && _window == null)
        {
            Leave();
            _view.LieOnPicture(false);
            var win = _window = new Window
            {
                Title = "Toolbox", WindowDecorations = WindowDecorations.None, ShowInTaskbar = false, ShowActivated = false, CanResize = false,
                SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.Manual, Background = Brush.Parse("#1C1C1C"), Content = _view,
            };
            WindowService.AttachUiScale(win);
            StayOnTop.Attach(win);
            win.Closed += (_, _) => { if (ReferenceEquals(_window, win)) Leave(); };
            Put();
            win.Show(_main);
        }
        Put();
    }

    private void Leave()
    {
        EndDrag();
        var win = _window;
        _window = null;
        switch (_view.Parent)
        {
            case Panel p: p.Children.Remove(_view); break;
            case Decorator d: d.Child = null; break;
            case ContentControl c: c.Content = null; break;
        }
        win?.Close();
    }

    private void Put()
    {
        if (_view.Parent == null) return;
        var room = Room;
        if (room.Width <= 0) return;
        // A second column when the picture is lower than the icons.
        _view.MaxHeight = Math.Max(120, room.Height - 2 * Rest);
        var size = _view.Bounds.Size;
        var p = _box.Place;
        var at = _drag?.At ?? new Point(p.Right ? room.Width - size.Width - p.X : p.X, p.Bottom ? room.Height - size.Height - p.Y : p.Y);
        at = Clamp(at, room, size);
        if (_window == null)
        {
            Canvas.SetLeft(_view, at.X);
            Canvas.SetTop(_view, at.Y);
        }
        else if (Picture is { } picture && TopLevel.GetTopLevel(picture) != null) _window.Position = picture.PointToScreen(at * UiScaleService.Scale);
    }

    private static Point Clamp(Point at, Size room, Size size)
        => new(Math.Clamp(at.X, 0, Math.Max(0, room.Width - size.Width)), Math.Clamp(at.Y, 0, Math.Max(0, room.Height - size.Height)));

    // The keyboard goes back to the picture, unless what was picked has taken it.
    private void GiveBackKeyboard() => Dispatcher.UIThread.Post(() =>
    {
        if (_window is { IsActive: true }) _main.Activate();
        var has = _main.FocusManager?.GetFocusedElement() as Visual;
        if (_main.IsActive && (has == null || has == _view || _view.IsVisualAncestorOf(has))) _overlay.FreeKeyboard();
    }, DispatcherPriority.Background);

    // ── moving ────────────────────────────────────────────────────────────

    private void OnGrip(object? s, PointerPressedEventArgs e)
    {
        if (_drag != null || !e.GetCurrentPoint(_view).Properties.IsLeftButtonPressed) return;
        _drag = (_view.Grip, e.GetPosition(_view), Here(e) - (Vector)e.GetPosition(_view));
        e.Pointer.Capture(_view.Grip);
        _view.Grip.PointerMoved += OnDragged;
        _view.Grip.PointerReleased += OnDropped;
        _view.Grip.PointerCaptureLost += OnLost;
        e.Handled = true;
    }

    // Of the pointer in the picture, at 100 %.
    private Point Here(PointerEventArgs e)
        => _window == null ? e.GetPosition(_overlay.Floats) : Picture!.PointToClient(_view.PointToScreen(e.GetPosition(_view))) / UiScaleService.Scale;

    private void OnDragged(object? s, PointerEventArgs e)
    {
        if (_drag is not { } d) return;
        var (room, size) = (Room, _view.Bounds.Size);
        var at = Clamp(Here(e) - (Vector)d.Grab, room, size);
        double Near(double v, double far) => Math.Abs(v - Rest) <= Snap ? Rest : Math.Abs(far - Rest - v) <= Snap ? far - Rest : v;
        _drag = d with { At = new Point(Near(at.X, room.Width - size.Width), Near(at.Y, room.Height - size.Height)) };
        Put();
    }

    private void OnDropped(object? s, PointerReleasedEventArgs e) => Drop();
    private void OnLost(object? s, PointerCaptureLostEventArgs e) => Drop();

    private void Drop()
    {
        if (_drag is not { } d) return;
        EndDrag();
        var (room, size) = (Room, _view.Bounds.Size);
        bool right = d.At.X + size.Width / 2 > room.Width / 2, bottom = d.At.Y + size.Height / 2 > room.Height / 2;
        _box.MoveTo(right, bottom, right ? room.Width - size.Width - d.At.X : d.At.X, bottom ? room.Height - size.Height - d.At.Y : d.At.Y);
        GiveBackKeyboard();
    }

    private void EndDrag()
    {
        if (_drag is not { } d) return;
        _drag = null;
        d.Holder.PointerMoved -= OnDragged;
        d.Holder.PointerReleased -= OnDropped;
        d.Holder.PointerCaptureLost -= OnLost;
    }
}
