// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2088 — Math Studio 3D (board 33): Math Plane 3D in its own window, laid out by
// width like Math Studio 2D (#2087; DockedRenderFrame decides the mode, #2067):
//
//   Docked    the live render (tool strip down its left edge, Move in at the top,
//             the view cube top right), the tool hint and pointer read-out under it
//             | the tabbed panel (480 px)
//   Floating  Snap / Dock strip, then the panel with the tools above its tabs (the
//             render is in its own window)
//   Compact   the panel only, with the ‹ section › switcher
//
// DataContext: the shell's MathPlane3DSectionViewModel, which is also the render
// surface's edit handler, so the render, this window and the Control Center agree.
// Keys (when no text box has the keyboard): Esc = finish a polyline / Select tool,
// Delete removes the selection, F frames it, Ctrl+Z undoes the last open.

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

using FracturingFog.Input;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Input;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

public sealed class MathStudio3DView : UserControl, IDockedRenderClient
{
    /// <summary>The panel's width beside the docked render.</summary>
    public const double PanelWidth = 480;

    private static readonly IBrush Rule = new SolidColorBrush(Color.Parse("#2E2E2E"));

    private readonly ContentControl _host = new();
    private readonly MathPlane3DPanel _panel = new();
    private readonly MathPlane3DToolStrip _tools = new() { Orientation = Orientation.Vertical };
    private readonly MathPlane3DMoveInBar _moveIn = new();
    private readonly MathPlane3DViewCube _cube = new();
    private readonly MathPlaneScriptStrip _script = new();   // #2217
    private readonly TextBlock _hint = new() { FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#9A9A9A")), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _readout = new() { FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#B4B4B4")), FontFamily = new FontFamily("Consolas, Menlo, monospace") };
    private readonly ScrollViewer _panelScroll;
    private Glass? _toolsGlass, _moveInGlass, _cubeGlass;
    private DockedRenderFrame? _frame;
    private DockedRenderMode _mode = (DockedRenderMode)(-1);
    private MathPlane3DSectionViewModel? _vm;

    public MathStudio3DView()
    {
        RedesignTheme.Apply(this);
        _panel.InStudio = true;
        _panelScroll = new ScrollViewer
        {
            Content = new Border { Child = _panel, Padding = new Thickness(12, 10) },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        Content = _host;
        _hint.Bind(TextBlock.TextProperty, new global::Avalonia.Data.Binding(nameof(MathPlane3DSectionViewModel.ToolHint)));
        _readout.Bind(TextBlock.TextProperty, new global::Avalonia.Data.Binding(nameof(MathPlane3DSectionViewModel.PointerReadout)));
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.PropertyChanged -= OnVm;
            _vm = DataContext as MathPlane3DSectionViewModel;
            if (_vm != null) _vm.PropertyChanged += OnVm;
            Follow();
        };
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
        Loaded += (_, _) =>
        {
            if (_mode == (DockedRenderMode)(-1)) ApplyRenderMode(DockedRenderLayout.ModeFor(Bounds.Width, DockPreference.Auto));
        };
    }

    // ── IDockedRenderClient ──

    public void AttachFrame(DockedRenderFrame frame) => _frame = frame;

    public void ApplyRenderMode(DockedRenderMode mode)
    {
        if (mode == _mode) return;
        _mode = mode;
        DetachAll();
        _host.Content = mode switch
        {
            DockedRenderMode.Docked => BuildDocked(),
            DockedRenderMode.Compact => BuildCompact(),
            _ => BuildFloating(),
        };
        LayOnRender();
    }

    private void DetachAll()
    {
        _onRender = null;
        if (_frame != null) _frame.OnRenderWindow = null;
        foreach (var c in new Control?[] { _panelScroll, _script, _hint, _readout, _toolsGlass, _moveInGlass, _cubeGlass })
            if (c != null) Detach(c);
        foreach (var c in new Control[] { _tools, _moveIn, _cube }) Detach(c);
        if (_frame != null) Detach(_frame.Mirror);
    }

    private static void Detach(Control c)
    {
        switch (c.Parent)
        {
            case Panel p: p.Children.Remove(c); break;
            case ContentControl cc when ReferenceEquals(cc.Content, c): cc.Content = null; break;
            case Decorator d when ReferenceEquals(d.Child, c): d.Child = null; break;
            case global::Avalonia.Controls.Presenters.ContentPresenter cp when ReferenceEquals(cp.Content, c): cp.Content = null; break;
        }
    }

    private static Glass GlassBox(Control child, HorizontalAlignment h, VerticalAlignment v, Thickness margin) => new()
    {
        Child = child, HorizontalAlignment = h, VerticalAlignment = v, Margin = margin,
    };

    private void MakeGlass()
    {
        _toolsGlass = GlassBox(_tools, HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(10, 10, 0, 0));
        _moveInGlass = GlassBox(_moveIn, HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 10, 0, 0));
        _cubeGlass = GlassBox(_cube, HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 10, 10, 0));
    }

    // #2472 — with the render in its own window the same tools lie there, and the panel goes without its row.
    private void LayOnRender()
    {
        if (_frame == null || _mode == DockedRenderMode.Docked) return;
        MakeGlass();
        var words = new StackPanel { Spacing = 2, Children = { _hint, _readout } };
        var controls = new Panel { Children = { _toolsGlass!, _moveInGlass!, _cubeGlass! } };
        controls.Bind(DataContextProperty, new global::Avalonia.Data.Binding(nameof(DataContext)) { Source = this });
        controls.Children.Add(new Glass
        {
            Child = words, Padding = new Thickness(8, 3), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 10, 10),
        });
        _onRender = new RenderLayer { Controls = controls, Needs = new Size(740, 400) };
        _onRender.ShownChanged += (_, _) => Follow();
        Follow();
    }

    private RenderLayer? _onRender;

    private void OnVm(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MathPlane3DSectionViewModel.IsActive)) Follow();
    }

    // The tools are for the Math Plane 3D only; the studio stays open when another type is chosen.
    private void Follow()
    {
        if (_frame == null || _mode == DockedRenderMode.Docked) return;
        _frame.OnRenderWindow = _vm?.IsActive == true ? _onRender : null;
        _panel.ShowToolRow = _onRender is not { IsShown: true };
    }

    private Control BuildDocked()
    {
        _panel.ShowToolRow = false;
        _panel.ShowScriptStrip = false;   // #2217 — under the render instead
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions($"*,{PanelWidth}") };

        var left = new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto") };
        var stage = new Panel();
        UnitDragBehavior.SetKeepsRightDrag(stage, true);   // #2468: also over the tools that lie on the picture
        if (_frame != null)
        {
            var m = _frame.Mirror;
            m.IsVisible = true;
            stage.Children.Add(m);
        }
        MakeGlass();
        stage.Children.Add(_toolsGlass!);
        stage.Children.Add(_moveInGlass!);
        stage.Children.Add(_cubeGlass!);
        if (_frame != null) _frame.Mirror.TopRightTaken = _cubeGlass;
        left.Children.Add(stage);
        var under = new StackPanel { Spacing = 2 };
        under.Children.Add(_hint);
        under.Children.Add(_readout);
        var hint = new Border { Child = under, Padding = new Thickness(10, 4), Background = new SolidColorBrush(Color.Parse("#161616")) };
        Grid.SetRow(hint, 1);
        left.Children.Add(hint);
        Grid.SetRow(_script, 2);
        left.Children.Add(_script);
        grid.Children.Add(left);

        var right = new Border { Child = _panelScroll, BorderBrush = Rule, BorderThickness = new Thickness(1, 0, 0, 0) };
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }

    private Control BuildFloating()
    {
        _panel.ShowToolRow = true;
        _panel.ShowScriptStrip = true;
        var root = new DockPanel { LastChildFill = true };
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(12, 8, 12, 0) };
        strip.Children.Add(new TextBlock { Text = "Render: own window", VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#9A9A9A")) });
        var snap = new Button { Classes = { "action", "neutral" }, Content = "Snap beside me" };
        ToolTip.SetTip(snap, "Move the render window next to Math Studio 3D, the same height, without overlapping it");
        snap.Click += (_, _) => _frame?.SnapBeside();
        var dock = new Button { Classes = { "pill", "dock" }, Content = "Dock here" };
        ToolTip.SetTip(dock, "Show the render inside Math Studio 3D, with the tool strip and view cube on it (widens the window when the screen allows)");
        dock.Click += (_, _) => _frame?.Dock();
        strip.Children.Add(snap);
        strip.Children.Add(dock);
        DockPanel.SetDock(strip, Dock.Top);
        root.Children.Add(strip);
        root.Children.Add(_panelScroll);
        return root;
    }

    private Control BuildCompact()
    {
        _panel.ShowToolRow = true;
        _panel.ShowScriptStrip = true;
        return _panelScroll;
    }

    // ── Keys ──

    private static bool TextHasKeyboard(KeyEventArgs e)
        => e.Source is TextBox || (e.Source as Visual)?.FindAncestorOfType<NumericUpDown>() != null || e.Source is NumericUpDown;

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm == null || TextHasKeyboard(e)) return;
        if (e.Key == Key.Z && e.KeyModifiers == KeyModifiers.Control)
        {
            if (_vm.UndoOpen()) e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            if (_vm.OnKey(new KeyInput(InputKey.Delete, InputModifiers.None, 0, 0))) e.Handled = true;
        }
        else if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.None)
        {
            if (_vm.FrameSelection()) e.Handled = true;
        }
    }

    // Escape on KeyUp: Avalonia can swallow Escape's KeyDown (flyouts, focus scopes).
    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (_vm == null || e.Key != Key.Escape || TextHasKeyboard(e)) return;
        if (_vm.OnEscape()) e.Handled = true;
    }
}
