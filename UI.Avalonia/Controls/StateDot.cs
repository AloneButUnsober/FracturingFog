// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Controls/StateDot.cs
// #2505 (board 49) — a state as a dot and words. Blue = good, orange = busy, grey = idle or not known,
// yellow = needs attention. Never red against green (the user is red/green colour-blind), and the words
// always say it too.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Controls;

public enum DotKind { Idle, Good, Busy, Attention }

public sealed class StateDot : Grid
{
    public static readonly StyledProperty<DotKind> KindProperty = AvaloniaProperty.Register<StateDot, DotKind>(nameof(Kind));
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<StateDot, string?>(nameof(Text));

    public DotKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    private static readonly IBrush Idle = Brush.Parse("#8A8A8A"), Good = Brush.Parse("#5B93FF"), Busy = Brush.Parse("#F0932B"), Attention = Brush.Parse("#FFCC00");

    private readonly Ellipse _dot = new() { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock _words = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };

    public StateDot()
    {
        ColumnDefinitions = new ColumnDefinitions("Auto,*");
        ColumnSpacing = 6;
        SetColumn(_words, 1);
        Children.Add(_dot);
        Children.Add(_words);
        Paint();
    }

    internal IBrush? DotBrush => _dot.Fill;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty) _words.Text = Text;
        else if (change.Property == KindProperty) Paint();
    }

    internal static IBrush BrushOf(DotKind kind) => kind switch { DotKind.Good => Good, DotKind.Busy => Busy, DotKind.Attention => Attention, _ => Idle };

    private void Paint()
    {
        _dot.Fill = BrushOf(Kind);
        _words.Foreground = Kind == DotKind.Attention ? Attention : Brush.Parse("#C8C8C8");
    }
}
