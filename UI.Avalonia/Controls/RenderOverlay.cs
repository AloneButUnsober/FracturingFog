// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2472: what lies on the picture of the render window. The host itself is transparent for the pointer, so
// everything beside a control still reaches the picture. It works only while Avalonia draws the picture
// (#2439): the native window covers whatever is put here.

using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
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
    private readonly Grid _grid = new() { RowDefinitions = new RowDefinitions("*,Auto") };
    private readonly ContentControl _bottom = new() { IsVisible = false };
    private bool _usable, _pressed;

    public RenderOverlay()
    {
        RedesignTheme.Apply(this);
        UnitDragBehavior.SetKeepsRightDrag(this, true);   // #2468
        Grid.SetRow(_bottom, 1);
        _grid.Children.Add(_bottom);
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
        set { if (_usable == value) return; _usable = value; IsVisible = value; Follow(); }
    }

    /// <summary>The strip along the bottom; the layers' controls end above it.</summary>
    public Control? Bottom
    {
        get => _bottom.Content as Control;
        set { _bottom.Content = value; Follow(); }
    }

    /// <summary>Something translucent lies on the picture.</summary>
    public bool HasSomething => _usable && (_bottom.IsVisible || _layers.Exists(l => l.IsShown));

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

    private void Follow()
    {
        _bottom.IsVisible = Bottom != null && Bounds.Width >= BottomNeeds.Width && Bounds.Height >= BottomNeeds.Height;
        foreach (var l in _layers.ToArray())
            Set(l, _usable && Bounds.Width >= l.Needs.Width && Bounds.Height >= l.Needs.Height);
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
