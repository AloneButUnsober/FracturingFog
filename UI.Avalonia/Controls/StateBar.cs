// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>#2508 — how much of the whole (0..100), as a thin bar in the colour of a <see cref="StateDot"/>
/// with the words behind it.</summary>
public sealed class StateBar : Control
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<StateBar, double>(nameof(Value));
    public static readonly StyledProperty<DotKind> KindProperty = AvaloniaProperty.Register<StateBar, DotKind>(nameof(Kind), DotKind.Good);
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<StateBar, string?>(nameof(Text));

    static StateBar() => AffectsRender<StateBar>(ValueProperty, KindProperty, TextProperty);

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public DotKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    private static readonly IBrush Track = Brush.Parse("#3A3A3A"), Words = Brush.Parse("#C8C8C8");
    private const double Room = 44, Thick = 5;   // room for "100 %"

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty) AutomationProperties.SetName(this, Text);
    }

    protected override Size MeasureOverride(Size available) => new(Math.Min(double.IsInfinity(available.Width) ? 140 : available.Width, 140), 16);

    public override void Render(DrawingContext g)
    {
        double w = Math.Max(0, Bounds.Width - Room), y = (Bounds.Height - Thick) / 2;
        g.DrawRectangle(Track, null, new Rect(0, y, w, Thick), 2.5, 2.5);
        double full = w * Math.Clamp(Value, 0, 100) / 100;
        if (full > 0) g.DrawRectangle(StateDot.BrushOf(Kind), null, new Rect(0, y, Math.Max(full, 3), Thick), 2.5, 2.5);
        var text = new FormattedText(Text ?? "", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(TextElementFamily), 12, Words);
        g.DrawText(text, new Point(Bounds.Width - text.Width, (Bounds.Height - text.Height) / 2));
    }

    private FontFamily TextElementFamily => GetValue(global::Avalonia.Controls.Documents.TextElement.FontFamilyProperty);
}
