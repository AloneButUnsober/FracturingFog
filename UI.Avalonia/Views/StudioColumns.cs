// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Services;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2220: the docked Math Studios: render | splitter | panel. Both share the width the user has dragged.</summary>
internal static class StudioColumns
{
    public const string WidthKey = "MathStudio.PanelWidth";
    public const double PanelMin = 380, RenderMin = 420;

    /// <summary>The render goes in column 0, the panel in column 2.</summary>
    public static Grid Build(double panelWidth)
    {
        var panel = new ColumnDefinition(DslEditorPrefsService.GetSize(WidthKey) ?? panelWidth, GridUnitType.Pixel) { MinWidth = PanelMin };
        var grid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(1, GridUnitType.Star) { MinWidth = RenderMin }, new ColumnDefinition(5, GridUnitType.Pixel), panel },
        };
        // A width from a larger window: the render keeps its smallest.
        grid.SizeChanged += (_, e) => panel.MaxWidth = Math.Max(PanelMin, e.NewSize.Width - 5 - RenderMin);
        var split = new GridSplitter
        {
            Width = 5, Background = new SolidColorBrush(Color.Parse("#2A2A2A")), ResizeDirection = GridResizeDirection.Columns,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        ToolTip.SetTip(split, "Drag to make the panel wider or narrower. Double-click: the usual width.");
        split.DragCompleted += (_, _) => DslEditorPrefsService.SetSize(WidthKey, panel.ActualWidth);
        split.DoubleTapped += (_, _) => { panel.Width = new GridLength(panelWidth); DslEditorPrefsService.SetSize(WidthKey, null); };
        Grid.SetColumn(split, 1);
        grid.Children.Add(split);
        return grid;
    }
}
