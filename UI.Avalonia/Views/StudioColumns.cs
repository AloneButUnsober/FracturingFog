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
    private const string SplitTip = "Drag to make the panel wider or narrower. Double-click: the usual width.";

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
        ToolTip.SetTip(split, SplitTip);
        split.DragCompleted += (_, _) => DslEditorPrefsService.SetSize(WidthKey, panel.ActualWidth);
        split.DoubleTapped += (_, _) => { panel.Width = new GridLength(panelWidth); DslEditorPrefsService.SetSize(WidthKey, null); };
        Grid.SetColumn(split, 1);
        grid.Children.Add(split);
        return grid;
    }

    /// <summary>A side column: where its width is kept, the usual one and the smallest.</summary>
    public readonly record struct Side(string Key, double Usual, double Min);

    /// <summary>#2515 — side | splitter | rest: the contents go in columns 0 and 2.</summary>
    public static Grid BuildTwo(Side left, double restMin)
    {
        var grid = BuildThree(left, new(left.Key + ".none", 0, 0), restMin);
        grid.ColumnDefinitions[3].Width = new GridLength(0);
        grid.Children.RemoveAt(1);   // the second splitter
        return grid;
    }

    /// <summary>#2515 — side | splitter | middle | splitter | side: the contents go in columns 0, 2 and 4. What the user
    /// has dragged is kept; in a window too narrow for it the sides give way first, down to their smallest.</summary>
    public static Grid BuildThree(Side left, Side right, double middleMin)
    {
        ColumnDefinition Column(Side s) => new(DslEditorPrefsService.GetSize(s.Key) ?? s.Usual, GridUnitType.Pixel) { MinWidth = s.Min };
        ColumnDefinition l = Column(left), r = Column(right);
        var grid = new Grid { ColumnDefinitions = { l, new(5, GridUnitType.Pixel), new(1, GridUnitType.Star) { MinWidth = middleMin }, new(5, GridUnitType.Pixel), r } };
        void Fit()
        {
            double room = grid.Bounds.Width - 10 - middleMin;
            if (room <= 0) return;
            r.MaxWidth = Math.Max(right.Min, room - Math.Min(l.Width.Value, Math.Max(left.Min, room - right.Min)));
            l.MaxWidth = Math.Max(left.Min, room - Math.Min(r.Width.Value, r.MaxWidth));
        }
        grid.SizeChanged += (_, _) => Fit();
        void Splitter(int column, ColumnDefinition side, Side s)
        {
            var split = new GridSplitter
            {
                Width = 5, Background = new SolidColorBrush(Color.Parse("#2A2A2A")), ResizeDirection = GridResizeDirection.Columns,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            ToolTip.SetTip(split, SplitTip);
            // While it is dragged the smallest widths are limit enough.
            split.DragStarted += (_, _) => l.MaxWidth = r.MaxWidth = double.PositiveInfinity;
            split.DragCompleted += (_, _) => { DslEditorPrefsService.SetSize(s.Key, side.ActualWidth); Fit(); };
            split.DoubleTapped += (_, _) => { side.Width = new GridLength(s.Usual); DslEditorPrefsService.SetSize(s.Key, null); Fit(); };
            Grid.SetColumn(split, column);
            grid.Children.Add(split);
        }
        Splitter(1, l, left);
        Splitter(3, r, right);
        return grid;
    }
}
