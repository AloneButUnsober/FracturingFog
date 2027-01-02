// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Globalization;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>#2497 — a colour as a swatch that opens a picker, beside its hex value to type (#RRGGBB, or #AARRGGBB with
/// opacity). A text that is no colour goes back to the last one.</summary>
public sealed class ColorField : UserControl
{
    public static readonly StyledProperty<Color> ColorProperty =
        AvaloniaProperty.Register<ColorField, Color>(nameof(Color), Colors.White, defaultBindingMode: BindingMode.TwoWay);

    public Color Color { get => GetValue(ColorProperty); set => SetValue(ColorProperty, value); }

    private readonly bool _alpha;
    private readonly Border _fill = new() { CornerRadius = new CornerRadius(3) };
    private readonly TextBox _hex = new() { FontFamily = new FontFamily("Consolas, monospace"), Width = 104 };

    public ColorField(string name, bool alpha)
    {
        _alpha = alpha;
        var swatch = new Button
        {
            Width = 34, Height = 26, Padding = new Thickness(2), Margin = new Thickness(0, 0, 8, 0),
            HorizontalContentAlignment = global::Avalonia.Layout.HorizontalAlignment.Stretch, VerticalContentAlignment = global::Avalonia.Layout.VerticalAlignment.Stretch,
            // Squares under a colour that lets the picture through.
            Content = new Border { CornerRadius = new CornerRadius(3), Background = Squares(), Child = _fill },
        };
        ToolTip.SetTip(swatch, "Pick a colour");
        AutomationProperties.SetName(swatch, "Pick " + name);
        AutomationProperties.SetName(_hex, name);
        ToolTip.SetTip(_hex, alpha ? "#RRGGBB, or #AARRGGBB with opacity first (00 to FF)" : "#RRGGBB");

        swatch.Click += (_, _) =>
        {
            var picker = new ColorView { IsAlphaEnabled = _alpha, IsAlphaVisible = _alpha, Width = 300, Color = Color };
            picker.ColorChanged += (_, e) => Color = e.NewColor;
            new Flyout { Content = picker }.ShowAt(swatch);
        };
        InvalidInput.Hold(_hex, () => TryParse(_hex.Text, _alpha, out _) ? null : InvalidInput.NotAColor, Show);
        _hex.LostFocus += (_, _) => Take();
        _hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Take(); _hex.SelectAll(); e.Handled = true; } };
        Content = new StackPanel { Orientation = global::Avalonia.Layout.Orientation.Horizontal, Children = { swatch, _hex } };
        Show();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ColorProperty) Show();
    }

    private void Take()
    {
        if (TryParse(_hex.Text, _alpha, out var c)) Color = c;
        Show();
    }

    private void Show()
    {
        _fill.Background = new SolidColorBrush(Color);
        _hex.Text = Hex(Color, _alpha);
    }

    public static string Hex(Color c, bool alpha) => alpha && c.A < 255 ? $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static bool TryParse(string? text, bool alpha, out Color color)
    {
        color = default;
        string h = (text ?? "").Trim().TrimStart('#');
        if (h.Length != 6 && !(alpha && h.Length == 8) || !uint.TryParse(h, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint v)) return false;
        color = Color.FromUInt32(h.Length == 6 ? 0xFF000000u | v : v);
        return true;
    }

    private static IBrush Squares() => new DrawingBrush
    {
        TileMode = TileMode.Tile, DestinationRect = new RelativeRect(0, 0, 10, 10, RelativeUnit.Absolute),
        Drawing = new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing { Brush = Brush.Parse("#505050"), Geometry = new RectangleGeometry(new Rect(0, 0, 10, 10)) },
                new GeometryDrawing { Brush = Brush.Parse("#8C8C8C"), Geometry = Geometry.Parse("M0,0 h5 v10 h5 v-5 h-10 z") },
            },
        },
    };
}
