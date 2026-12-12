// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2087 (Math Studio, board 32) — the tool strip: Select, Pan, Point, Vector,
// Segment, Polyline, then Curve ▸ (a menu of the four curve kinds) and Region,
// which add an object at once. Vertical on the docked render, horizontal above the
// panel when the render is in its own window. DataContext: MathPlaneSectionViewModel.

using System;
using System.Reactive.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Controls;

public sealed class MathPlaneToolStrip : UserControl
{
    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<MathPlaneToolStrip, Orientation>(nameof(Orientation), Orientation.Vertical);

    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    private static readonly IBrush On = new SolidColorBrush(Color.Parse("#C8C864"));
    private static readonly IBrush OnText = new SolidColorBrush(Color.Parse("#161616"));
    private static readonly IBrush Off = Brushes.Transparent;
    private static readonly IBrush OffText = new SolidColorBrush(Color.Parse("#DCDCDC"));

    private MathPlaneSectionViewModel? _vm;
    private readonly StackPanel _panel = new() { Spacing = 2 };

    public MathPlaneToolStrip()
    {
        Content = _panel;
        DataContextChanged += (_, _) => Build();
        PropertyChanged += (_, e) => { if (e.Property == OrientationProperty) Build(); };
    }

    private void Build()
    {
        if (_vm != null) _vm.PropertyChanged -= OnVm;
        _vm = DataContext as MathPlaneSectionViewModel;
        _panel.Children.Clear();
        _panel.Orientation = Orientation;
        if (_vm == null) return;
        _vm.PropertyChanged += OnVm;
        foreach (var t in _vm.ToolItems)
        {
            var item = t;
            var b = Tool(item.Glyph, item.Tip);
            b.Tag = item;
            b.Click += (_, _) => _vm.ActiveTool = item.Tool;
            _panel.Children.Add(b);
        }
        _panel.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.Parse("#3A3A3A")),
            Width = Orientation == Orientation.Vertical ? 22 : 1,
            Height = Orientation == Orientation.Vertical ? 1 : 22,
            Margin = new Thickness(4),
        });
        var curve = Tool("∿", "Curve ▸: add y = f(x), a parametric or polar curve, or F(x, y) = 0");
        var menu = new MenuFlyout { Placement = Orientation == Orientation.Vertical ? PlacementMode.Right : PlacementMode.Bottom };
        menu.Items.Add(new MenuItem { Header = "y = f(x)", Command = _vm.AddFunctionCommand });
        menu.Items.Add(new MenuItem { Header = "Parametric (x(t), y(t))", Command = _vm.AddParametricCommand });
        menu.Items.Add(new MenuItem { Header = "Polar r = f(θ)", Command = _vm.AddPolarCommand });
        menu.Items.Add(new MenuItem { Header = "Implicit F(x, y) = 0", Command = _vm.AddImplicitCommand });
        curve.Flyout = menu;
        _panel.Children.Add(curve);
        var region = Tool("▨", "Region: add a shaded region where a condition in x, y holds");
        region.Command = _vm.AddRegionCommand;
        _panel.Children.Add(region);
        Sync();
    }

    private static Button Tool(string glyph, string tip)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = glyph, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            Width = 34, Height = 32, Padding = new Thickness(0), CornerRadius = new CornerRadius(6),
            Background = Off, BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(b, tip);
        return b;
    }

    private void OnVm(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MathPlaneSectionViewModel.ActiveTool)) Sync();
    }

    private void Sync()
    {
        foreach (var c in _panel.Children)
        {
            if (c is not Button { Tag: MathPlaneToolItem t } b) continue;
            bool on = t.IsActive;
            b.Background = on ? On : Off;
            if (b.Content is TextBlock tb) tb.Foreground = on ? OnText : OffText;
        }
    }
}
