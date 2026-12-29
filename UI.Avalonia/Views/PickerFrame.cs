// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Themes;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2479: a picker with its header (board 54): a grip to move it by, pin, narrow or full, close, and
/// a corner to size it by. The same frame on the picture and in a window of its own.</summary>
internal sealed class PickerFrame : Border
{
    public const double HeaderHeight = 26;

    private static readonly IBrush Line = Brush.Parse("#3A3A3A"), Yellow = Brush.Parse("#C8C864"), Dim = Brush.Parse("#9B9B9B");

    private readonly bool _browses;
    private readonly TextBlock _pin = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center };

    public Control Page { get; }
    public Border Header { get; }
    public Border Corner { get; }
    public Button Pin { get; }
    public Button Fit { get; }
    public Button CloseButton { get; }

    /// <param name="browses">Pinned, it shows entries at once.</param>
    public PickerFrame(string title, Control page, bool browses = true)
    {
        _browses = browses;
        RedesignTheme.Apply(this);
        Page = page;
        Background = Brush.Parse("#1C1C1C");
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8, 8, 0, 0);
        BoxShadow = BoxShadows.Parse("0 6 24 0 #80000000");
        Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = System.TimeSpan.FromMilliseconds(150) }];

        Pin = Small("PickerPin", _pin, "Pin");
        Fit = Small("PickerFit", Icon("M1,9 L9,1 M5,1 H9 V5 M1,5 V9 H5"), "Narrow or full");
        CloseButton = Small("PickerClose", Icon("M1,1 L9,9 M9,1 L1,9"), "Close");
        ToolTip.SetTip(Fit, browses ? "The narrow list, or the full picker" : "Narrow or full");
        ToolTip.SetTip(CloseButton, browses ? "Close, and keep what is shown" : "Close");

        var dots = new Path { Data = Geometry.Parse("M0,0h2v2h-2z M4,0h2v2h-2z M0,4h2v2h-2z M4,4h2v2h-2z M0,8h2v2h-2z M4,8h2v2h-2z"), Fill = Dim, Margin = new Thickness(10, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Brush.Parse("#EEEEEE"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { Pin, Fit, CloseButton } };
        Grid.SetColumn(name, 1);
        Grid.SetColumn(buttons, 2);
        Header = new Border
        {
            Name = "PickerHeader",
            Height = HeaderHeight,
            Background = Brush.Parse("#262626"),
            BorderBrush = Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(7, 7, 0, 0),
            Cursor = new Cursor(StandardCursorType.SizeAll),
            Child = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { dots, name, buttons } },
        };
        ToolTip.SetTip(Header, "Drag to move it, also out of the window");
        Corner = new Border
        {
            Name = "PickerCorner",
            Width = 16,
            Height = 16,
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Cursor = new Cursor(StandardCursorType.BottomRightCorner),
            Child = new Path { Data = Geometry.Parse("M11,3 V11 H3"), Stroke = Dim, StrokeThickness = 1.5 },
        };
        ToolTip.SetTip(Corner, "Drag to change the size");
        Grid.SetRow(page, 1);
        Grid.SetRow(Corner, 1);
        // The page comes first, so that Tab reaches the header last.
        Child = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { page, Header, Corner } };
        ShowPinned(false);
    }

    public void ShowPinned(bool on)
    {
        _pin.Text = on ? "◆ pinned" : "◇ pin";
        _pin.Foreground = on ? Yellow : Dim;
        BorderBrush = on ? Yellow : Line;
        AutomationProperties.SetName(Pin, on ? "Pinned" : "Pin");
        ToolTip.SetTip(Pin, on
            ? _browses ? "Pinned: it stays open and shows entries at once. Click to let it close after a pick again." : "Pinned: it stays open. Click to let it close with a click beside it."
            : _browses ? "Pin: it stays open, and a click or the arrow keys show an entry at once" : "Pin: it stays open");
    }

    private static Path Icon(string shape) => new() { Data = Geometry.Parse(shape), Stroke = Dim, StrokeThickness = 1.2, Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center };

    private static Button Small(string name, Control face, string says)
    {
        var b = new Button
        {
            Name = name,
            Content = face,
            Padding = new Thickness(7, 0),
            MinHeight = 0,
            Height = HeaderHeight - 1,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(3),
            Cursor = new Cursor(StandardCursorType.Arrow),
        };
        AutomationProperties.SetName(b, says);
        return b;
    }
}
