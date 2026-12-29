// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2087 — Math Studio (boards 32 / 34): Math Plane 2D in its own window, laid out
// by width (DockedRenderFrame decides the mode, #2067):
//
//   Docked    the live render (tool strip down its left edge, Axes / Grid / Labels /
//             Fit scene pills top right, the drag read-out by the pointer), the
//             tool hint and the script strip under it | the tabbed panel (480 px)
//   Floating  Snap / Dock strip, then the panel with the tools and the script
//             strip above its tabs (the render is in its own window)
//   Compact   the panel only, with the ‹ section › switcher
//
// DataContext: the shell's MathPlaneSectionViewModel, which is also the render
// surface's edit handler, so the render, this window and the Control Center agree.
// Keys (when no text box has the keyboard): Esc = Select tool, Delete removes the
// selection, Ctrl+Z undoes the last open.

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

public sealed class MathStudioView : UserControl, IDockedRenderClient
{
    /// <summary>The panel's width beside the docked render.</summary>
    public const double PanelWidth = 480;

    private static readonly IBrush Rule = new SolidColorBrush(Color.Parse("#2E2E2E"));

    private readonly ContentControl _host = new();
    private readonly MathPlanePanel _panel = new();
    private readonly MathPlaneScriptStrip _script = new();
    private readonly MathPlaneToolStrip _tools = new() { Orientation = Orientation.Vertical };
    private readonly MathPlaneDragReadout _readout = new();
    private readonly TextBlock _hint = new() { FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#9A9A9A")), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ScrollViewer _panelScroll;
    private DockedRenderFrame? _frame;
    private DockedRenderMode _mode = (DockedRenderMode)(-1);
    private MathPlaneSectionViewModel? _vm;

    public MathStudioView()
    {
        RedesignTheme.Apply(this);
        _panel.InStudio = true;
        _panelScroll = new ScrollViewer
        {
            Content = new Border { Child = _panel, Padding = new Thickness(12, 10) },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        Content = _host;
        _hint.Bind(TextBlock.TextProperty, new global::Avalonia.Data.Binding(nameof(MathPlaneSectionViewModel.ToolHint)));
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.PropertyChanged -= OnVm;
            _vm = DataContext as MathPlaneSectionViewModel;
            if (_vm != null) _vm.PropertyChanged += OnVm;
            _readout.Attach(_vm);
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

    // #2472 — with the render in its own window the same tools lie there, and the panel goes without its row.
    // The hint and the drag read-out are at the place they have in the docked studio.
    private void LayOnRender()
    {
        if (_frame == null || _mode == DockedRenderMode.Docked) return;
        var controls = new Panel { DataContext = _vm };
        controls.Bind(DataContextProperty, new global::Avalonia.Data.Binding(nameof(DataContext)) { Source = this });
        controls.Children.Add(ToolGlass());
        controls.Children.Add(DisplayPills());
        controls.Children.Add(new Glass
        {
            Child = _hint, Padding = new Thickness(8, 3), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 10, 10),
        });
        var layer = new RenderLayer { Controls = controls, Over = _readout, Needs = new Size(460, 370) };
        layer.ShownChanged += (_, _) => Follow();
        _onRender = layer;
        Follow();
    }

    private RenderLayer? _onRender;

    private void OnVm(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MathPlaneSectionViewModel.IsActive)) Follow();
    }

    // The tools are for the Math Plane only; the studio stays open when another type is chosen.
    private void Follow()
    {
        if (_frame == null || _mode == DockedRenderMode.Docked) return;
        _frame.OnRenderWindow = _vm?.IsActive == true ? _onRender : null;
        _panel.ShowToolRow = _onRender is not { IsShown: true };
    }

    private Glass ToolGlass() => new()
    {
        Child = _tools, Padding = new Thickness(3), Margin = new Thickness(10, 10, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
    };

    private void DetachAll()
    {
        _onRender = null;
        if (_frame != null) _frame.OnRenderWindow = null;
        foreach (var c in new Control[] { _panelScroll, _script, _tools, _hint, _readout })
            Detach(c);
        if (_frame != null)
        {
            Detach(_frame.Mirror);
            if (ReferenceEquals(_frame.Mirror.FrameOverlay, _readout)) _frame.Mirror.FrameOverlay = null;
        }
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

    private Control BuildDocked()
    {
        _panel.ShowToolRow = false;
        _panel.ShowScriptStrip = false;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions($"*,{PanelWidth}") };

        var left = new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto") };
        var stage = new Panel();
        UnitDragBehavior.SetKeepsRightDrag(stage, true);   // #2468: also over the tools that lie on the picture
        if (_frame != null)
        {
            var m = _frame.Mirror;
            m.IsVisible = true;
            m.FrameOverlay = _readout;
            stage.Children.Add(m);
        }
        stage.Children.Add(ToolGlass());
        var pills = DisplayPills();
        stage.Children.Add(pills);
        if (_frame != null) _frame.Mirror.TopRightTaken = pills;
        left.Children.Add(stage);
        var hint = new Border { Child = _hint, Padding = new Thickness(10, 4), Background = new SolidColorBrush(Color.Parse("#161616")) };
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

    /// <summary>Top-right pills on the render: Axes, Grid, Labels, Fit scene.</summary>
    private Control DisplayPills()
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 10, 10, 0),
        };
        foreach (var (label, prop) in new[] { ("Axes", nameof(MathPlaneSectionViewModel.ShowAxes)), ("Grid", nameof(MathPlaneSectionViewModel.ShowGrid)), ("Labels", nameof(MathPlaneSectionViewModel.ShowTicks)) })
        {
            var t = new ToggleButton { Classes = { "chip" }, Content = label };
            t.Bind(ToggleButton.IsCheckedProperty, new global::Avalonia.Data.Binding(prop) { Mode = global::Avalonia.Data.BindingMode.TwoWay });
            row.Children.Add(t);
        }
        row.Children.Insert(0, BackToLabChip());
        var fit = new Button { Classes = { "pill" }, Content = "Fit scene" };
        ToolTip.SetTip(fit, "Centre and zoom the view on every visible object");
        fit.Click += (_, _) => _vm?.FitScene();
        row.Children.Add(fit);
        return row;
    }

    private Control BuildFloating()
    {
        _panel.ShowToolRow = true;
        _panel.ShowScriptStrip = true;
        var root = new DockPanel { LastChildFill = true };
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(12, 8, 12, 0) };
        strip.Children.Add(new TextBlock { Text = "Render: own window", VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#9A9A9A")) });
        var snap = new Button { Classes = { "action", "neutral" }, Content = "Snap beside me" };
        ToolTip.SetTip(snap, "Move the render window next to Math Studio, the same height, without overlapping it");
        snap.Click += (_, _) => _frame?.SnapBeside();
        var dock = new Button { Classes = { "pill", "dock" }, Content = "Dock here" };
        ToolTip.SetTip(dock, "Show the render inside Math Studio, with the tool strip on it (widens the window when the screen allows)");
        dock.Click += (_, _) => _frame?.Dock();
        strip.Children.Add(snap);
        strip.Children.Add(dock);
        strip.Children.Add(BackToLabChip());
        DockPanel.SetDock(strip, Dock.Top);
        root.Children.Add(strip);
        root.Children.Add(_panelScroll);
        return root;
    }

    /// <summary>#2256 — "← Back to Physics Lab" while the scene holds a path J sent from a user
    /// system (Alt+← does the same): the system's type and view again, and the Lab.</summary>
    private Control BackToLabChip()
    {
        var b = new Button { Classes = { "pill" } };
        b.Bind(ContentProperty, new global::Avalonia.Data.Binding(nameof(MathPlaneSectionViewModel.ReturnLabel)));
        b.Bind(IsVisibleProperty, new global::Avalonia.Data.Binding(nameof(MathPlaneSectionViewModel.HasReturn)));
        ToolTip.SetTip(b, "Back to the system this path came from, and the Physics Lab (Alt+←)");
        b.Click += (_, _) => _vm?.RequestReturn();
        return b;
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
        if (e.Key == Key.Left && e.KeyModifiers == KeyModifiers.Alt)   // #2256 — back to the Physics Lab
        {
            if (_vm.RequestReturn()) e.Handled = true;
        }
        else if (e.Key == Key.Z && e.KeyModifiers == KeyModifiers.Control)
        {
            if (_vm.UndoOpen()) e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            if (_vm.OnKey(new KeyInput(InputKey.Delete, InputModifiers.None, 0, 0))) e.Handled = true;
        }
    }

    // Escape on KeyUp: Avalonia can swallow Escape's KeyDown (flyouts, focus scopes).
    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (_vm == null || e.Key != Key.Escape || TextHasKeyboard(e)) return;
        if (_vm.OnEscape()) e.Handled = true;
    }
}
