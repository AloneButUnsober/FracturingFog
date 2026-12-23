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

        var figures = new SelectableTextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap };
        figures.Bind(TextBlock.TextProperty, new AvBinding(nameof(BasinMeasuresViewModel.Text)));

        _open = new Expander
        {
            Header = "Basin boundaries", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 0),
            Content = new StackPanel { Spacing = 6, Children = { Row("Draw", pick), Row("Window (px)", window), hint, figures } },
        };
        _open.Bind(IsVisibleProperty, new AvBinding(nameof(BasinMeasuresViewModel.Applies)));
        Content = _open;
        FracturingFog.UI.Avalonia.Controls.Help.SetTopic(this, "params.basins");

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

    private static Control Row(string label, Control field)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("90,*") };
        g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(field, 1);
        g.Children.Add(field);
        return g;
    }
}
