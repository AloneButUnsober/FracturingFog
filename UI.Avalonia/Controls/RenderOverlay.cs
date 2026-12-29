// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2472: what lies on the picture of the render window. The host itself is transparent for the pointer, so
// everything beside a control still reaches the picture. It works only while Avalonia draws the picture
// (#2439): the native window covers whatever is put here.

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FracturingFog.UI.Avalonia.Input;
using FracturingFog.UI.Avalonia.Themes;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Controls an editor or the shell wants on the picture. <see cref="Over"/> is laid exactly over
/// the whole picture and takes no input.</summary>
public sealed class RenderLayer
{
    public required Control Controls { get; init; }
    public Control? Over { get; init; }

    /// <summary>A smaller picture goes without the layer.</summary>
    public Size Needs { get; init; }

    /// <summary>It is on the picture now.</summary>
    public bool IsShown { get; internal set; }

    /// <summary>Raised on the UI thread after <see cref="IsShown"/> changed.</summary>
    public event EventHandler? ShownChanged;
    internal void Raise() => ShownChanged?.Invoke(this, EventArgs.Empty);
}

public sealed class RenderOverlay : Panel
{
    private readonly List<RenderLayer> _layers = [];
    private readonly Grid _grid = new() { RowDefinitions = new RowDefinitions("*,Auto"), ColumnDefinitions = new ColumnDefinitions("*,Auto") };
    private readonly ContentControl _bottom = new() { IsVisible = false };
    private readonly Canvas _floats = new() { ClipToBounds = true, ZIndex = 10 };
    private Control? _side;
    private bool _usable, _pressed;

    public RenderOverlay()
    {
        RedesignTheme.Apply(this);
        UnitDragBehavior.SetKeepsRightDrag(this, true);   // #2468
        Grid.SetRow(_bottom, 1);
        _grid.Children.Add(_bottom);
        Grid.SetRowSpan(_floats, 2);
        _grid.Children.Add(_floats);
        _floats.SizeChanged += (_, _) => FloatRoomChanged?.Invoke(this, EventArgs.Empty);
        Children.Add(_grid);
        SizeChanged += (_, _) => Follow();
        AddHandler(PointerPressedEvent, (_, _) => _pressed = true, RoutingStrategies.Tunnel);
        AddHandler(Button.ClickEvent, OnClick, RoutingStrategies.Bubble, handledEventsToo: true);
        IsVisible = false;
    }

    /// <summary>Avalonia draws the picture, and the window is not in a mode that shows the picture alone.</summary>
    public bool Usable
    {
        get => _usable;
        set
        {
            if (_usable == value) return;
            _usable = value;
            if (value) IsVisible = true;
            Follow();
            FloatRoomChanged?.Invoke(this, EventArgs.Empty);
            IsVisible = value;
        }
    }

    /// <summary>The strip along the bottom; the layers' controls end above it.</summary>
    public Control? Bottom
    {
        get => _bottom.Content as Control;
        set { _bottom.Content = value; Follow(); }
    }

    /// <summary>Narrowest panel on the right, and the least of the picture that stays free beside it.</summary>
    public const double SideMinWidth = 320, SideLeaves = 240, SideMinHeight = 240;

    public double SideMaxWidth => Math.Max(SideMinWidth, Bounds.Width - SideLeaves);

    public bool HasRoomForSide => _usable && Bounds.Width >= SideMinWidth + SideLeaves && Bounds.Height >= SideMinHeight;

    public bool IsSideShown => _side is { IsVisible: true };

    /// <summary>A panel along the right edge (#2475: help), as wide as its <c>Width</c> and the picture
    /// allow. The other controls go beside it. It keeps the keyboard after a click.</summary>
    public Control? Side
    {
        get => _side;
        set
        {
            if (ReferenceEquals(_side, value)) return;
            bool hadKeyboard = _side?.IsKeyboardFocusWithin == true;
            if (_side != null) _grid.Children.Remove(_side);
            _side = value;
            if (value != null)
            {
                Grid.SetColumn(value, 1);
                Grid.SetRowSpan(value, 2);
                _grid.Children.Add(value);
            }
            Follow();
            if (hadKeyboard) KeyboardFree?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>#2479: panels that float on the picture, placed with Canvas.Left and Canvas.Top; never under
    /// the panel on the right. They keep the keyboard after a click.</summary>
    public Canvas Floats => _floats;

    /// <summary>Room for them; none while the overlay is off.</summary>
    public Size FloatRoom => _usable ? _floats.Bounds.Size : default;

    /// <summary>Raised on the UI thread, also when the overlay goes off, while the panels are still there.</summary>
    public event EventHandler? FloatRoomChanged;

    public bool FloatHasKeyboard => _floats.IsKeyboardFocusWithin;

    /// <summary>A floating panel is done with the keyboard.</summary>
    public void FreeKeyboard() => KeyboardFree?.Invoke(this, EventArgs.Empty);

    /// <summary>Something translucent lies on the picture.</summary>
    public bool HasSomething => _usable && (_bottom.IsVisible || _layers.Exists(l => l.IsShown) || _floats.GetVisualDescendants().Any(v => v is Glass));

    /// <summary>A control was clicked with the pointer and is done with the keyboard: it is the picture's again.</summary>
    public event EventHandler? KeyboardFree;

    public void Add(RenderLayer layer)
    {
        if (_layers.Contains(layer)) return;
        _layers.Add(layer);
        if (layer.Over is { } over)
        {
            over.IsHitTestVisible = false;
            Grid.SetRowSpan(over, 2);
            Grid.SetColumnSpan(over, 2);
            _grid.Children.Insert(0, over);
        }
        _grid.Children.Add(layer.Controls);
        Follow();
    }

    public void Remove(RenderLayer layer)
    {
        if (!_layers.Remove(layer)) return;
        if (layer.Over != null) _grid.Children.Remove(layer.Over);
        _grid.Children.Remove(layer.Controls);
        Set(layer, false);
        layer.Controls.IsVisible = true;   // the editor may put the same controls elsewhere
        if (layer.Over != null) layer.Over.IsVisible = true;
    }

    private static readonly Size BottomNeeds = new(360, 200);

    /// <summary>Shows what the picture has room for.</summary>
    internal void Follow()
    {
        double width = Bounds.Width;
        if (_side != null)
        {
            bool hadKeyboard = _side.IsKeyboardFocusWithin;
            _side.MaxWidth = SideMaxWidth;
            _side.IsVisible = HasRoomForSide;
            if (_side.IsVisible) width -= Math.Min(_side.Width, _side.MaxWidth);
            else if (hadKeyboard) KeyboardFree?.Invoke(this, EventArgs.Empty);
        }
        _bottom.IsVisible = Bottom != null && width >= BottomNeeds.Width && Bounds.Height >= BottomNeeds.Height;
        foreach (var l in _layers.ToArray())
            Set(l, _usable && width >= l.Needs.Width && Bounds.Height >= l.Needs.Height);
    }

    private static void Set(RenderLayer l, bool on)
    {
        l.Controls.IsVisible = on;
        if (l.Over != null) l.Over.IsVisible = on;
        if (l.IsShown == on) return;
        l.IsShown = on;
        l.Raise();
    }

    // Clicks inside a menu or flyout of a control bubble up here as well; those are not on the picture. A
    // click by the space bar leaves the keyboard where it is.
    private void OnClick(object? s, RoutedEventArgs e)
    {
        if (e.Source is Button own && (_side?.IsVisualAncestorOf(own) == true || _floats.IsVisualAncestorOf(own)))
        {
            _pressed = false;
            // A command that runs turns its button off for a moment, and the keyboard is nobody's then.
            var top = TopLevel.GetTopLevel(this);
            Dispatcher.UIThread.Post(() =>
            {
                if (top?.FocusManager?.GetFocusedElement() != null) return;
                if (!this.IsVisualAncestorOf(own) || !own.Focus()) KeyboardFree?.Invoke(this, EventArgs.Empty);
            }, DispatcherPriority.Background);
            return;
        }
        if (!_pressed || e.Source is not Button b || TopLevel.GetTopLevel(b) != TopLevel.GetTopLevel(this)) return;
        _pressed = false;
        Dispatcher.UIThread.Post(() =>
        {
            if (b.Flyout is { IsOpen: true } f)
            {
                void Closed(object? _, EventArgs __) { f.Closed -= Closed; KeyboardFree?.Invoke(this, EventArgs.Empty); }
                f.Closed += Closed;
            }
            else KeyboardFree?.Invoke(this, EventArgs.Empty);
        }, DispatcherPriority.Input);
    }
}
