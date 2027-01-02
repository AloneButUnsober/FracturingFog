// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// BasinMeasuresView.cs (#2285): "Basin boundaries" under a Params form: which measure to draw, its window,
// and the figures of the frame on screen. Closed by default; the frames are measured only while it is open.

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;
using AvBindingMode = Avalonia.Data.BindingMode;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2285 — DataContext: a <see cref="BasinMeasuresViewModel"/>.</summary>
public sealed class BasinMeasuresView : UserControl
{
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9B9B9B"));

    private readonly Expander _open;
    private BasinMeasuresViewModel? _vm;
    private bool _shown;

    public BasinMeasuresView()
    {
        var pick = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        pick.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(nameof(BasinMeasuresViewModel.Fields)));
        pick.Bind(SelectingItemsControl.SelectedIndexProperty, new AvBinding(nameof(BasinMeasuresViewModel.FieldIndex)) { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(pick, "Draw how mixed (entropy) or how fractal (uncertainty) the outcomes round each pixel are. --param BasinField=Entropy");

        var window = new NumericUpDown { Minimum = BasinFieldFamilies.MinWindow, Maximum = BasinFieldFamilies.MaxWindow, Increment = 2, FormatString = "0" };
        window.Bind(NumericUpDown.ValueProperty, new AvBinding(nameof(BasinMeasuresViewModel.Window)) { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(window, "Side of the square round each pixel that is measured, in pixels (odd). --param BasinWindow=9");

        var hint = new TextBlock { Foreground = Dim, FontSize = 11, TextWrapping = TextWrapping.Wrap };
        hint.Bind(TextBlock.TextProperty, new AvBinding(nameof(BasinMeasuresViewModel.FieldHint)));
        hint.Bind(IsVisibleProperty, new AvBinding(nameof(BasinMeasuresViewModel.FieldOn)));

        // #2264 — over the outcome colours.
        var edge = Fraction(nameof(BasinMeasuresViewModel.Edge), "Darken the boundary between two outcomes; 0 is off. --param BasinEdge=0.8");
        var width = new NumericUpDown { Minimum = 1, Maximum = BasinFieldFamilies.MaxEdgeWidth, Increment = 1, FormatString = "0" };
        width.Bind(NumericUpDown.ValueProperty, new AvBinding(nameof(BasinMeasuresViewModel.EdgeWidth)) { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(width, "Thickness of the outline in pixels, on each side of the boundary. --param BasinEdgeWidth=2");
        var shade = Fraction(nameof(BasinMeasuresViewModel.Shade), "Darken a pixel the more its window mixes outcomes; 0 is off. --param BasinShade=0.7");
        var wada = new CheckBox { Content = "Mark where 3 or more meet" };
        wada.Bind(ToggleButton.IsCheckedProperty, new AvBinding(nameof(BasinMeasuresViewModel.Wada)) { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(wada, "White where the window holds three or more outcomes, as along a Wada boundary. --param BasinWada=true");
        var overlays = new StackPanel { Spacing = 6, Children = { Row("Outline", edge), Row("Line (px)", width), Row("Shade mixed", shade), wada } };
        overlays.Bind(IsVisibleProperty, new AvBinding(nameof(BasinMeasuresViewModel.OverlaysOn)));

        var figures = new SelectableTextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap };
        figures.Bind(TextBlock.TextProperty, new AvBinding(nameof(BasinMeasuresViewModel.Text)));

        _open = new Expander
        {
            Header = "Basin boundaries", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 0),
            Content = new StackPanel { Spacing = 6, Children = { Row("Draw", pick), Row("Window (px)", window), hint, overlays, figures } },
        };
        _open.Bind(IsVisibleProperty, new AvBinding(nameof(BasinMeasuresViewModel.Applies)));
        Content = _open;
        FracturingFog.UI.Avalonia.Controls.Help.SetTopic(this, "params.basins"); FracturingFog.UI.Avalonia.Controls.Help.SetLabel(this, "Basin boundaries");

        _open.PropertyChanged += (_, e) => { if (e.Property == Expander.IsExpandedProperty) Follow(); };
        AttachedToVisualTree += (_, _) => { _shown = true; Follow(); };
        DetachedFromVisualTree += (_, _) => { _shown = false; Follow(); };
    }

    private void Follow()
    {
        if (_shown && _open.IsExpanded) _vm?.Hook();
        else _vm?.Unhook();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (ReferenceEquals(_vm, DataContext)) return;
        _vm?.Unhook();
        _vm = DataContext as BasinMeasuresViewModel;
        Follow();
    }

    private static NumericUpDown Fraction(string path, string tip)
    {
        var n = new NumericUpDown { Minimum = 0, Maximum = 1, Increment = 0.1m, FormatString = "0.##" };
        n.Bind(NumericUpDown.ValueProperty, new AvBinding(path) { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(n, tip);
        return n;
    }

    private static Control Row(string label, Control field)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("90,*") };
        g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(field, 1);
        g.Children.Add(field);
        return g;
    }
}
