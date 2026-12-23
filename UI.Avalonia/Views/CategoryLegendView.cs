// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// CategoryLegendView.cs (#2267): the legend under a Params form, for every type or theme with categories.
// One row per category: swatch (click to recolour), name, share. The rows and colours come from the frame
// on screen; the view follows the frames only while it is shown. A changed colour has a yellow edge.

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;
using AvBindingMode = Avalonia.Data.BindingMode;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2267 — the category legend (DataContext: a <see cref="FractalParamsViewModel"/>).</summary>
public sealed class CategoryLegendView : UserControl
{
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9B9B9B"));
    private static readonly IBrush Rule = new SolidColorBrush(Color.Parse("#2E2E2E"));
    private static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#FFCC00"));

    private FractalParamsViewModel? _vm;
    private bool _shown;

    public CategoryLegendView()
    {
        var rows = new ItemsControl { ItemTemplate = new FuncDataTemplate<CategoryLegendRow>((r, _) => Row(r), true) };
        rows.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(nameof(FractalParamsViewModel.Categories)));

        var shade = new Slider { Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Center };
        shade.Bind(RangeBase.ValueProperty, new AvBinding(nameof(FractalParamsViewModel.CategoryShade)) { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(shade, "How much darker later outcomes are on these colours: 1 as always, 0 flat. --param CategoryShade=0");
        var shadeRow = new Grid { ColumnDefinitions = new ColumnDefinitions("80,*") };
        shadeRow.Children.Add(new TextBlock { Text = "Shading", VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(shade, 1);
        shadeRow.Children.Add(shade);
        shadeRow.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.CategoryHasShade)));

        var shared = new Button { Content = "Shared palette", FontSize = 11, Padding = new Thickness(8, 2) };
        shared.Bind(Button.CommandProperty, new AvBinding(nameof(FractalParamsViewModel.CategorySharedPaletteCommand)));
        ToolTip.SetTip(shared, "Give every listed category a colour from the colour-blind-safe palette the user systems use.");
        var reset = new Button { Content = "Reset colours", FontSize = 11, Padding = new Thickness(8, 2) };
        reset.Bind(Button.CommandProperty, new AvBinding(nameof(FractalParamsViewModel.CategoryResetCommand)));
        ToolTip.SetTip(reset, "Every category back to its default colour, with full shading.");

        var caption = new TextBlock { Foreground = Dim, FontSize = 11, TextWrapping = TextWrapping.Wrap };
        caption.Bind(TextBlock.TextProperty, new AvBinding(nameof(FractalParamsViewModel.CategoryCaption)));

        var body = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                rows, shadeRow,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { shared, reset } },
                caption,
            },
        };
        var frame = new Border
        {
            BorderBrush = new SolidColorBrush(Color.Parse("#404040")), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 8, 0, 0), Margin = new Thickness(0, 8, 0, 0),
            Child = new StackPanel { Spacing = 6, Children = { new TextBlock { Text = "Categories", FontWeight = FontWeight.Bold, Foreground = Warn }, body } },
        };
        frame.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.HasCategories)));
        Content = frame;
        FracturingFog.UI.Avalonia.Controls.Help.SetTopic(this, "params.categories");

        AttachedToVisualTree += (_, _) => { _shown = true; _vm?.HookCategories(); };
        DetachedFromVisualTree += (_, _) => { _shown = false; _vm?.UnhookCategories(); };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (ReferenceEquals(_vm, DataContext)) return;
        _vm?.UnhookCategories();
        _vm = DataContext as FractalParamsViewModel;
        if (_shown) _vm?.HookCategories();
    }

    private static Control Row(CategoryLegendRow? r)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 1) };
        if (r == null) return g;
        var swatch = new Button
        {
            Width = 22, Height = 22, Padding = new Thickness(0), Margin = new Thickness(0, 0, 8, 0),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), IsHitTestVisible = r.CanRecolour, Focusable = r.CanRecolour,
        };
        void Paint()
        {
            swatch.Background = new SolidColorBrush(Color.FromUInt32(r.Colour));
            swatch.BorderBrush = r.IsCustom ? Warn : Rule;
        }
        Paint();
        r.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(CategoryLegendRow.Colour) or nameof(CategoryLegendRow.IsCustom)) Paint(); };
        if (r.CanRecolour)
        {
            ToolTip.SetTip(swatch, "Colour of " + r.Name + ": pick from the safe palette or type #RRGGBB.");
            swatch.Click += (_, _) => CategoryColourFlyout.Create(r.Name, r.Hex, r.SetColour).ShowAt(swatch);
        }
        g.Children.Add(swatch);
        var name = new TextBlock { Text = r.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(name, 1);
        g.Children.Add(name);
        var share = new TextBlock { Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        share.Bind(TextBlock.TextProperty, new AvBinding(nameof(CategoryLegendRow.ShareText)));
        Grid.SetColumn(share, 2);
        g.Children.Add(share);
        return g;
    }
}
