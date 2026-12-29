// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia;
using Avalonia.Controls;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>#2479: cards of equal width that fill the row, as many in a row as fit at
/// <see cref="CardMinWidth"/>. A row is as high as its highest card.</summary>
public sealed class CardPanel : Panel
{
    public static readonly StyledProperty<double> CardMinWidthProperty =
        AvaloniaProperty.Register<CardPanel, double>(nameof(CardMinWidth), 160);

    static CardPanel() => AffectsMeasure<CardPanel>(CardMinWidthProperty);

    public double CardMinWidth { get => GetValue(CardMinWidthProperty); set => SetValue(CardMinWidthProperty, value); }

    public const double Gap = 10;

    /// <summary>Cards in a row now.</summary>
    public int Columns { get; private set; } = 1;

    /// <summary>Raised while it is measured: do not change controls in it.</summary>
    public event Action? ColumnsChanged;

    protected override Size MeasureOverride(Size available)
    {
        double room = double.IsInfinity(available.Width) ? CardMinWidth * 3 + Gap * 2 : available.Width;
        int columns = Math.Max(1, (int)((room + Gap) / (CardMinWidth + Gap)));
        if (columns != Columns)
        {
            Columns = columns;
            ColumnsChanged?.Invoke();
        }
        var one = new Size(Width(room), double.PositiveInfinity);
        foreach (var c in Children) c.Measure(one);
        double y = 0;
        for (int i = 0; i < Children.Count; i += Columns) y += RowHeight(i) + Gap;
        return new Size(room, y);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double w = Width(final.Width), y = 0;
        for (int i = 0; i < Children.Count; i += Columns)
        {
            double h = RowHeight(i);
            for (int k = i; k < Math.Min(i + Columns, Children.Count); k++)
                Children[k].Arrange(new Rect((k - i) * (w + Gap), y, w, h));
            y += h + Gap;
        }
        return final;
    }

    private new double Width(double room) => Math.Max(0, (room - Gap * (Columns - 1)) / Columns);

    private double RowHeight(int first)
    {
        double h = 0;
        for (int k = first; k < Math.Min(first + Columns, Children.Count); k++) h = Math.Max(h, Children[k].DesiredSize.Height);
        return h;
    }
}
