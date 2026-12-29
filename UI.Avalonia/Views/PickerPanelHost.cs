// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2479: where the Type picker, Quick Switch and the Theme gallery are shown (board 54). On the picture of the
// main window (RenderOverlay.Floats) while Avalonia draws it and there is room; else, or when the user drags
// one out of the main window, in a window of its own without a frame.
//
// Dragging is done here, not by the system: a panel changes its host in the middle of a drag, and the pointer
// stays with the control that caught it (the layer on the picture, or the header of the window).

using System;
using System.Collections.Generic;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Input;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>The page of a picker panel.</summary>
internal interface IPickerView
{
    void FocusSearch();

    /// <summary>Esc empties the search first. False when it is empty.</summary>
    bool ClearSearch();
}

/// <summary>What a panel shows, and its first sizes at 100 % UI scale.</summary>
/// <param name="Beside">Beside the toolbox (#2480) instead of below a button; narrow and pinned at first.</param>
/// <param name="Away">Belongs to another window than the main one: always in a window of its own (#2494).</param>
internal sealed record PickerKind(string Key, string Title, Size Full, double Narrow, bool Centred, Func<Control> Page, bool Beside = false, bool Away = false)
{
    public static readonly PickerKind Type = new("type", "Fractal type", new(980, 646), 400, false, () => new PickerFlyoutView());
    public static readonly PickerKind Quick = new("quick", "Quick Switch", new(720, 546), 400, true, () => new PickerFlyoutView());
    public static readonly PickerKind Theme = new("theme", "Color theme", new(1040, 686), 400, false, () => new ThemePickerView());

    /// <summary>#2494: the examples of the Equation Studio.</summary>
    public static readonly PickerKind Examples = new("examples", "Examples", new(960, 690), 400, false, () =>
    {
        var page = new PickerFlyoutView();
        FracturingFog.UI.Avalonia.Controls.Help.SetTopic(page, "form.cookbook");
        return page;
    }, Away: true);

    /// <summary>#2496: the themes to add to a region, from the Region Editor.</summary>
    public static readonly PickerKind RegionThemes = new("region-themes", "Add a theme", new(900, 640), 400, false, () => new ThemePickerView(), Away: true);

    /// <summary>A section of the Control Center.</summary>
    public static PickerKind Section(ControlCenterSection s) => new("section-" + s, ControlCenterViewModel.LabelFor(s), new(760, 640), 400, false, () => new SectionPage(s), Beside: true);
}

internal sealed class PickerPanelHost
{
    public static readonly Size Smallest = new(320, 300);

    /// <summary>The pages show the one narrow list below this (their ContainerQuery).</summary>
    public const double NarrowBelow = 640;

    /// <summary>Of a pinned panel while the pointer is on the picture.</summary>
    public const double Faded = 0.35;

    private const double Edge = 8, LetsGo = 40;

    private readonly Window _main;
    private readonly RenderOverlay _overlay;
    private readonly PickerKind _kind;
    private readonly Func<IPickerModel?> _model;

    private IPickerModel? _vm;        // while open
    private PickerFrame? _frame;
    private OwnWindow? _window;       // null while it is on the picture
    private Control? _anchor;
    private PickerPlace _place = new();
    private Size _size;               // wanted; the picture may have less
    private Point _at;                // the same, on the picture
    private bool _waits;              // in its own window until the picture has room again
    private Drag? _drag;

    private sealed class Drag { public required Control Holder; public Point Grab; public Vector Left; public bool Sizing, Moved; }

    public PickerPanelHost(PickerKind kind, Func<IPickerModel?> model, Window main, RenderOverlay overlay)
    {
        _kind = kind;
        _model = model;
        _main = main;
        _overlay = overlay;
    }

    /// <summary>It has opened or closed.</summary>
    public event Action? OpenChanged;

    public bool IsOpen => _vm != null;
    public bool IsPinned => IsOpen && _place.Pinned;
    public bool HasKeyboard => _frame?.IsKeyboardFocusWithin == true;
    internal bool OnPicture => IsOpen && _window == null;
    internal PickerFrame? Frame => IsOpen ? _frame : null;
    internal Window? Window => _window;
    private IPickerView Page => (IPickerView)_frame!.Page;

    // ── open and close ────────────────────────────────────────────────────

    /// <summary>A click on the picker's button, or its key: opens it, and closes it again. A pinned panel
    /// without the keyboard gets the keyboard.</summary>
    public void Toggle(Control? anchor = null)
    {
        if (!IsOpen) Open(anchor);
        else if (IsPinned && !HasKeyboard) TakeKeyboard();
        else Close();
    }

    public void Open(Control? anchor = null)
    {
        if (IsOpen) { TakeKeyboard(); return; }
        if (_model() is not { } vm) return;
        _vm = vm;
        _anchor = anchor;
        _waits = false;
        _place = PickerPlaces.Get(_kind.Key, pinned: _kind.Beside);
        _frame ??= Build();
        _frame.Page.DataContext = vm;
        _frame.ShowPinned(_place.Pinned);
        _frame.Opacity = 1;
        vm.CloseRequested += Close;
        vm.Browsing = _place.Pinned;
        vm.Opening();

        var picture = PictureSize();
        bool half = _kind.Away || !_kind.Beside && (picture.Width <= 0 || 2 * _kind.Full.Width * _kind.Full.Height <= picture.Width * picture.Height);
        _size = _place.Width > 0 ? new Size(_place.Width, _place.Height) : half ? _kind.Full : new Size(_kind.Narrow, _kind.Full.Height);
        if (HasRoom && !_place.Own && !_kind.Away)
        {
            _at = _place is { X: { } x, Y: { } y } ? new Point(x, y) : FirstPlace();
            PutOnPicture();
        }
        else
        {
            _waits = !_place.Own && !_kind.Away;
            PutInWindow(_place.Own ? new PixelPoint(_place.ScreenX, _place.ScreenY) : null);
        }
        Page.FocusSearch();
        OpenChanged?.Invoke();
    }

    /// <summary>Closes it. What a pinned panel has shown stays.</summary>
    public void Close() => End(keep: true);

    /// <summary>Esc: closes it, and the picture is as it was before.</summary>
    public void Cancel() => End(keep: false);

    private void End(bool keep)
    {
        if (_vm is not { } vm) return;
        bool hadKeyboard = HasKeyboard, onPicture = _window == null;
        EndDrag(drop: false);
        RememberWindow();
        _vm = null;
        vm.CloseRequested -= Close;
        if (keep) vm.Keep(); else vm.Revert();
        vm.Browsing = false;
        vm.Closed();
        Leave();
        if (hadKeyboard && onPicture) _overlay.FreeKeyboard();
        OpenChanged?.Invoke();
    }

    private void TakeKeyboard()
    {
        _window?.Activate();
        Fade(false);
        Page.FocusSearch();
    }

    // ── its two places ────────────────────────────────────────────────────

    private bool HasRoom => _overlay.FloatRoom is { } r && r.Width >= Smallest.Width && r.Height >= Smallest.Height
        && (WindowService.OwnerWindow is not { } owner || owner == _main) && _main.WindowState != WindowState.Minimized;

    // Also while the overlay is off (the native window): the control around it still has the picture's size.
    private Size PictureSize()
        => _overlay.FloatRoom is { Width: > 0 } r ? r : (_overlay.GetVisualParent() is { } p ? p.Bounds.Size : default) / UiScaleService.Scale;

    // Below its button, to the side that has more room; or in the middle.
    private Point FirstPlace()
    {
        var room = _overlay.FloatRoom;
        if (AnchorOnScreen() is not { } button) return new Point((room.Width - _size.Width) / 2, (room.Height - _size.Height) / 2);
        var from = _overlay.Floats.PointToClient(button.BottomLeft);
        double right = _overlay.Floats.PointToClient(button.BottomRight).X;
        if (_kind.Beside)
            return new Point(room.Width - right >= from.X ? right + Edge : from.X - Edge - _size.Width, _overlay.Floats.PointToClient(button.TopLeft).Y);
        return new Point(room.Width - from.X >= right ? from.X : right - _size.Width, Math.Max(Edge, from.Y + 2));
    }

    // By its place in the toolbar: a pressed button is drawn a little smaller.
    private PixelRect? AnchorOnScreen()
        => !_kind.Centred && _anchor?.GetVisualParent() is { } bar && TopLevel.GetTopLevel(_anchor) != null
            ? new PixelRect(bar.PointToScreen(_anchor.Bounds.TopLeft), bar.PointToScreen(_anchor.Bounds.BottomRight)) : null;

    private void Leave()
    {
        var win = _window;
        _window = null;
        switch (_frame?.Parent)
        {
            case Panel p: p.Children.Remove(_frame); break;
            case Decorator d: d.Child = null; break;
            case ContentControl c: c.Content = null; break;
        }
        win?.Close();
    }

    private void PutOnPicture()
    {
        Leave();
        _waits = false;
        _overlay.Floats.Children.Add(_frame!);
        FitPicture();
    }

    private void FitPicture()
    {
        var room = _overlay.FloatRoom;
        double w = Math.Min(_size.Width, room.Width), h = Math.Min(_size.Height, room.Height);
        _frame!.Width = w;
        _frame.Height = h;
        Canvas.SetLeft(_frame, Math.Clamp(_at.X, 0, room.Width - w));
        Canvas.SetTop(_frame, Math.Clamp(_at.Y, 0, room.Height - h));
        _frame.Fit.IsVisible = room.Width >= NarrowBelow;
    }

    private void PutInWindow(PixelPoint? at, bool activate = true)
    {
        Leave();
        _frame!.Width = _frame.Height = double.NaN;
        _frame.Fit.IsVisible = true;
        var win = _window = new OwnWindow(_frame, _kind.Title, _size) { ShowActivated = activate };
        win.Closed += (_, _) => { if (ReferenceEquals(_window, win)) Close(); };   // with its owner, or by Alt+F4
        win.Deactivated += (_, _) =>
        {
            // The click that did it may be on the picker's button; that closes it and must not open it again.
            if (!IsPinned) DispatcherTimer.RunOnce(() => { if (ReferenceEquals(_window, win) && !IsPinned && !win.IsActive) Close(); }, TimeSpan.FromMilliseconds(100));
        };
        var home = _kind.Away && _anchor != null ? TopLevel.GetTopLevel(_anchor) as Window : null;
        var owner = home ?? WindowService.OwnerWindow ?? _main;
        if (at is { } p) win.Position = p;
        else if (AnchorOnScreen() is { } button)
        {
            var area = owner.Screens.ScreenFromPoint(button.BottomLeft)?.WorkingArea ?? default;
            bool toTheRight = area.Right - button.X >= button.Right - area.X;   // more room there
            if (_kind.Beside) win.Position = new PixelPoint(toTheRight ? button.Right + 8 : button.X - 8 - (int)(win.Width * owner.DesktopScaling), button.Y);
            else win.Position = new PixelPoint(toTheRight ? button.X : button.Right - (int)(win.Width * owner.DesktopScaling), button.Bottom + 2);
        }
        else win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if (home != null) win.Show(home); else WindowService.ShowTool(win);
        if (_drag == null) WindowService.EnsureOnScreen(win);
    }

    /// <summary>The picture has another size, or the overlay went on or off.</summary>
    public void OnRoomChanged()
    {
        if (!IsOpen) return;
        bool hadKeyboard = HasKeyboard;
        // Not in the middle of a layout pass.
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsOpen || _drag != null) return;
            if (_window == null)
            {
                if (HasRoom) { FitPicture(); return; }
                if (!IsPinned) { Close(); if (hadKeyboard) _overlay.FreeKeyboard(); return; }
                _waits = true;
                PutInWindow(null, activate: hadKeyboard);
            }
            else if (_waits && HasRoom)
            {
                _at = _place is { X: { } x, Y: { } y } ? new Point(x, y) : FirstPlace();
                PutOnPicture();
            }
            else return;
            if (hadKeyboard) Page.FocusSearch();
        }, DispatcherPriority.Loaded);
    }

    // ── pin, narrow or full, fading ───────────────────────────────────────

    private void TogglePin()
    {
        Remember(_place with { Pinned = !_place.Pinned });
        _frame!.ShowPinned(_place.Pinned);
        _vm!.Browsing = _place.Pinned;
        Fade(false);
        Page.FocusSearch();
    }

    private void ToggleNarrow()
    {
        bool narrow = _frame!.Bounds.Width < NarrowBelow;
        SizeTo(narrow ? _kind.Full : new Size(_kind.Narrow, _frame.Bounds.Height));
        Remember(_place with { Width = _size.Width, Height = _size.Height });
        if (_window is { } w) Dispatcher.UIThread.Post(() => WindowService.EnsureOnScreen(w), DispatcherPriority.Background);
        Page.FocusSearch();
    }

    private void SizeTo(Size size)
    {
        _size = size;
        if (_window == null) { FitPicture(); return; }
        _window.Width = size.Width * UiScaleService.Scale;
        _window.Height = size.Height * UiScaleService.Scale;
    }

    private void Remember(PickerPlace place) => PickerPlaces.Set(_kind.Key, _place = place);

    private void RememberWindow()
    {
        if (_window is { } w && _place.Own) Remember(_place with { ScreenX = w.Position.X, ScreenY = w.Position.Y });
    }

    private void Fade(bool on)
    {
        if (_frame == null) return;
        // Without see-through windows it would only turn dark.
        on &= IsPinned && _drag == null && (_window == null || (_window.SeesThrough && OverPicture()));
        _frame.Opacity = on ? Faded : 1;
    }

    /// <summary>The pointer moves on the picture.</summary>
    public void OnPictureHover() { if (IsPinned) Fade(true); }

    // ── the main window's input ───────────────────────────────────────────

    /// <summary>A press beside a panel that is not pinned closes it and does nothing else.</summary>
    public bool OnMainPressed(object? source)
    {
        if (!IsOpen || IsPinned || Holds(source)) return false;
        Close();
        return true;
    }

    public void OnMainMoved(PointerEventArgs e)
    {
        if (!IsPinned || _drag != null) return;
        if (Holds(e.Source)) Fade(false);
        else Fade(_overlay.GetVisualParent() is { } picture && new Rect(picture.Bounds.Size).Contains(e.GetPosition(picture)));
    }

    public void OnMainDeactivated()
    {
        if (OnPicture && !IsPinned && _drag == null) Close();
    }

    // Its own menus and tips count as well.
    private bool Holds(object? source) => _window == null && ContextHelpService.Up(source as Control).Contains(_frame);

    // ── the frame ─────────────────────────────────────────────────────────

    private PickerFrame Build()
    {
        var f = new PickerFrame(_kind.Title, _kind.Page(), browses: !_kind.Beside && !_kind.Away);
        f.Pin.Click += (_, _) => TogglePin();
        f.Fit.Click += (_, _) => ToggleNarrow();
        f.CloseButton.Click += (_, _) => Close();
        f.Header.PointerPressed += (_, e) => StartDrag(e, sizing: false);
        f.Corner.PointerPressed += (_, e) => StartDrag(e, sizing: true);
        f.PointerEntered += (_, _) => Fade(false);
        f.PointerExited += (_, _) => _vm?.PointerLeft();
        f.AddHandler(InputElement.KeyDownEvent, (_, _) => Fade(false), RoutingStrategies.Tunnel);
        // Escape's KeyDown is swallowed by Avalonia 12.
        f.KeyUp += (_, e) =>
        {
            if (e.Key != Key.Escape || !IsOpen) return;
            e.Handled = true;
            if (!Page.ClearSearch()) Cancel();
        };
        return f;
    }

    // ── moving and sizing ─────────────────────────────────────────────────

    private void StartDrag(PointerPressedEventArgs e, bool sizing)
    {
        if (_drag != null || !e.GetCurrentPoint(_frame).Properties.IsLeftButtonPressed) return;
        var grab = e.GetPosition(_frame);
        // A panel that leaves the picture leaves the main window with its header; the layer stays.
        Control holder = sizing ? _frame!.Corner : _window == null ? _overlay.Floats : _frame!.Header;
        _drag = new Drag { Holder = holder, Grab = grab, Left = new Vector(_frame!.Bounds.Width - grab.X, _frame.Bounds.Height - grab.Y), Sizing = sizing };
        e.Pointer.Capture(holder);
        holder.PointerMoved += OnDragged;
        holder.PointerReleased += OnDropped;
        holder.PointerCaptureLost += OnDragLost;
        e.Handled = true;
    }

    private void OnDragged(object? s, PointerEventArgs e)
    {
        if (_drag is not { } d || !IsOpen) return;
        if (!d.Moved)
        {
            var by = e.GetPosition(_frame) - d.Grab;
            if (Math.Abs(by.X) < 3 && Math.Abs(by.Y) < 3) return;
            d.Moved = true;
        }
        if (d.Sizing)
        {
            var to = e.GetPosition(_frame) + d.Left;
            double w = Math.Max(Smallest.Width, to.X), h = Math.Max(Smallest.Height, to.Y);
            if (_window == null)
            {
                _at = new Point(Canvas.GetLeft(_frame!), Canvas.GetTop(_frame!));
                w = Math.Min(w, _overlay.FloatRoom.Width - _at.X);
                h = Math.Min(h, _overlay.FloatRoom.Height - _at.Y);
            }
            SizeTo(new Size(w, h));
            return;
        }
        var p = e.GetPosition(d.Holder);
        if (_window == null)
        {
            var room = _overlay.FloatRoom;
            var want = p - d.Grab;
            var can = new Point(Math.Clamp(want.X, 0, room.Width - _frame!.Width), Math.Clamp(want.Y, 0, room.Height - _frame.Height));
            if (Math.Abs(want.X - can.X) <= LetsGo && Math.Abs(want.Y - can.Y) <= LetsGo)
            {
                _at = can;
                FitPicture();
                return;
            }
            PutInWindow(TopLeft(d, p), activate: false);   // the pointer stays with the main window until it is dropped
        }
        _window!.Position = TopLeft(d, p);
    }

    private PixelPoint TopLeft(Drag d, Point p)
    {
        double k = UiScaleService.Scale * (_window ?? _main).DesktopScaling;
        return d.Holder.PointToScreen(p) - new PixelPoint((int)(d.Grab.X * k), (int)(d.Grab.Y * k));
    }

    private void OnDropped(object? s, PointerReleasedEventArgs e) => EndDrag(drop: true);
    private void OnDragLost(object? s, PointerCaptureLostEventArgs e) => EndDrag(drop: true);

    private void EndDrag(bool drop)
    {
        if (_drag is not { } d) return;
        _drag = null;
        d.Holder.PointerMoved -= OnDragged;
        d.Holder.PointerReleased -= OnDropped;
        d.Holder.PointerCaptureLost -= OnDragLost;
        if (!drop || !d.Moved || !IsOpen) return;
        if (d.Sizing) Remember(_place with { Width = _size.Width, Height = _size.Height });
        else if (_window is { } w)
        {
            // As much of it may lie beyond the picture as when it is dragged out.
            int over = (int)(LetsGo * UiScaleService.Scale * _main.DesktopScaling);
            if (HasRoom && !_kind.Away && PictureOnScreen() is { } p && new PixelRect(p.X - over, p.Y - over, p.Width + 2 * over, p.Height + 2 * over) is var near
                && near.Contains(w.Position) && near.Contains(FarCorner(w)))
            {
                _at = _overlay.Floats.PointToClient(w.Position);
                PutOnPicture();
                _at = new Point(Canvas.GetLeft(_frame!), Canvas.GetTop(_frame!));
                Remember(_place with { Own = false, X = _at.X, Y = _at.Y });
            }
            else
            {
                _waits = false;
                Remember(_place with { Own = true });
                RememberWindow();
                w.Activate();
            }
        }
        else Remember(_place with { Own = false, X = _at.X, Y = _at.Y });
        Page.FocusSearch();
    }

    private PixelRect? PictureOnScreen()
    {
        if (_overlay.GetVisualParent() is not { } p || TopLevel.GetTopLevel(p) == null) return null;
        return new PixelRect(p.PointToScreen(default), p.PointToScreen(new Point(p.Bounds.Width, p.Bounds.Height)));
    }

    private static PixelPoint FarCorner(Window w)
        => w.Position + new PixelPoint((int)(w.Bounds.Width * w.DesktopScaling) - 1, (int)(w.Bounds.Height * w.DesktopScaling) - 1);

    private bool OverPicture()
        => _window is { } w && _main.WindowState != WindowState.Minimized && PictureOnScreen() is { } picture
            && picture.Intersects(new PixelRect(w.Position, FarCorner(w)));

    /// <summary>The window of a panel that is not on the picture.</summary>
    internal sealed class OwnWindow : Window
    {
        public OwnWindow(PickerFrame frame, string title, Size size)
        {
            Title = title;
            WindowDecorations = WindowDecorations.None;
            ShowInTaskbar = false;
            CanResize = false;   // by its corner
            WindowStartupLocation = WindowStartupLocation.Manual;
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
            Background = Brushes.Transparent;
            Width = size.Width;
            Height = size.Height;
            MinWidth = Smallest.Width;
            MinHeight = Smallest.Height;
            Content = frame;
            WindowService.AttachUiScale(this);
            EdgeSnapBehavior.Attach(this);
            StayOnTop.Attach(this);
        }

        public bool SeesThrough => ActualTransparencyLevel == WindowTransparencyLevel.Transparent;
    }
}

/// <summary>#2479: the picker panels of the main window, and what they need of its input.</summary>
internal sealed class PickerPanels : IDisposable
{
    /// <summary>Those of the running app; null without a main window.</summary>
    public static PickerPanels? Current { get; set; }

    private readonly Window _main;
    private readonly RenderOverlay _overlay;
    private volatile bool _anyOpen;
    private bool _pressed;   // a press closed a panel; its release is not for what lies there either

    public PickerPanelHost Type { get; }
    public PickerPanelHost Quick { get; }
    public PickerPanelHost Theme { get; }
    private readonly Dictionary<ControlCenterSection, PickerPanelHost> _sections = [];
    private readonly Func<IPickerModel?> _section;
    private readonly Dictionary<PickerKind, (PickerPanelHost Host, Func<IPickerModel?>[] Model)> _away = [];
    private IEnumerable<PickerPanelHost> All => [Type, Quick, Theme, .. _sections.Values, .. _away.Values.Select(a => a.Host)];

    /// <summary>#2494: a picker of another window, with the model it shows when it opens next.</summary>
    public PickerPanelHost Away(PickerKind kind, Func<IPickerModel?> model)
    {
        if (!_away.TryGetValue(kind, out var a))
        {
            var box = new[] { model };
            a = _away[kind] = (new PickerPanelHost(kind, () => box[0](), _main, _overlay), box);
            a.Host.OpenChanged += OnOpen;
        }
        a.Model[0] = model;
        return a.Host;
    }

    public PickerPanelHost Examples(Func<IPickerModel?> model) => Away(PickerKind.Examples, model);

    /// <summary>A section's panel has opened or closed.</summary>
    public event Action? SectionsChanged;

    /// <summary>#2480: the panel of a Control Center section.</summary>
    public PickerPanelHost Section(ControlCenterSection s)
    {
        s = ControlCenterViewModel.Canonical(s);
        if (_sections.TryGetValue(s, out var h)) return h;
        h = _sections[s] = new PickerPanelHost(PickerKind.Section(s), _section, _main, _overlay);
        h.OpenChanged += OnOpen;
        h.OpenChanged += () => SectionsChanged?.Invoke();
        return h;
    }

    public bool IsSectionOpen(ControlCenterSection s) => _sections.TryGetValue(s, out var h) && h.IsOpen;

    public PickerPanels(Window main, RenderOverlay overlay, Func<IPickerModel?> type, Func<IPickerModel?> quick, Func<IPickerModel?> theme, Func<IPickerModel?>? section = null)
    {
        _section = section ?? (() => null);
        _main = main;
        _overlay = overlay;
        Type = new PickerPanelHost(PickerKind.Type, type, main, overlay);
        Quick = new PickerPanelHost(PickerKind.Quick, quick, main, overlay);
        Theme = new PickerPanelHost(PickerKind.Theme, theme, main, overlay);
        foreach (var p in All) p.OpenChanged += OnOpen;
        overlay.FloatRoomChanged += OnRoom;
        main.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        main.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        main.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        main.Deactivated += OnDeactivated;
    }

    public void Dispose()
    {
        CloseAll();
        _overlay.FloatRoomChanged -= OnRoom;
        _main.RemoveHandler(InputElement.PointerPressedEvent, OnPressed);
        _main.RemoveHandler(InputElement.PointerReleasedEvent, OnReleased);
        _main.RemoveHandler(InputElement.PointerMovedEvent, OnMoved);
        _main.Deactivated -= OnDeactivated;
    }

    public void CloseAll() { foreach (var p in All) p.Close(); }

    /// <summary>Esc with the keyboard elsewhere closes a panel that is not pinned.</summary>
    public bool OnEscape()
    {
        if (All.FirstOrDefault(p => p.IsOpen && !p.IsPinned) is not { } open) return false;
        open.Cancel();
        return true;
    }

    /// <summary>The pointer moves on the picture, reported by the native window.</summary>
    public void OnPictureHover() { foreach (var p in All) p.OnPictureHover(); }

    /// <summary>Any thread.</summary>
    public bool WantsHover => !_overlay.Usable && _anyOpen;

    private void OnOpen() => _anyOpen = All.Any(p => p.IsOpen);
    private void OnRoom(object? s, EventArgs e) { foreach (var p in All) p.OnRoomChanged(); }
    private void OnDeactivated(object? s, EventArgs e) { foreach (var p in All) p.OnMainDeactivated(); }
    private void OnMoved(object? s, PointerEventArgs e) { foreach (var p in All) p.OnMainMoved(e); }

    private void OnPressed(object? s, PointerPressedEventArgs e)
    {
        _pressed = false;
        foreach (var p in All) _pressed |= p.OnMainPressed(e.Source);
        if (_pressed) e.Handled = true;
    }

    private void OnReleased(object? s, PointerReleasedEventArgs e)
    {
        if (_pressed) e.Handled = true;
        _pressed = false;
    }
}
