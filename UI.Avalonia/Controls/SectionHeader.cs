// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>#2486 (design board 52): the header of a card that opens and closes, by a click, Enter or Space. Closed, it shows
/// the card's values on one line.</summary>
public sealed class SectionHeader : ToggleButton
{
    private static readonly IBrush Back = new SolidColorBrush(Color.Parse("#1F1F1F"));
    private static readonly IBrush Over = new SolidColorBrush(Color.Parse("#282828"));
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9B9B9B"));
    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#FFCC00"));

    private readonly TextBlock _mark = new() { Width = 15, FontSize = 16, LineHeight = 16, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _summary = new()
    {
        FontFamily = new FontFamily("Consolas,Menlo,monospace"), FontSize = 11, Foreground = Dim, Margin = new Thickness(9, 1, 0, 0),
        TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };
    private bool _locked;

    public SectionHeader(string title, Control dot)
    {
        // Its own look in every theme: opaque, because rows go under it while it stays in view.
        Template = new FuncControlTemplate<SectionHeader>((h, _) => new Border
        {
            [!Border.BackgroundProperty] = h[!BackgroundProperty], [!Border.BorderBrushProperty] = h[!BorderBrushProperty],
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 7, 9, 7),
            Child = new ContentPresenter { [!ContentPresenter.ContentProperty] = h[!ContentProperty] },
        });
        Background = Back;
        BorderBrush = Brushes.Transparent;
        Cursor = new Cursor(StandardCursorType.Hand);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        dot.Margin = new Thickness(7, 0, 0, 0);
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*") };
        Control[] parts = [_mark, new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 14, Foreground = Brushes.White }, dot, _summary];
        for (int i = 0; i < parts.Length; i++) { Grid.SetColumn(parts[i], i); line.Children.Add(parts[i]); }
        Content = line;
        AutomationProperties.SetName(this, title);
        Sync();
    }

    protected override Type StyleKeyOverride => typeof(SectionHeader);

    /// <summary>The values on one line, each with the colour of a square before it or null.</summary>
    public void SetSummary(string separator, params (string Text, uint? Colour)[] parts)
    {
        string text = string.Join(separator, Array.ConvertAll(parts, p => p.Text));
        var inlines = new InlineCollection();
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0) inlines.Add(new Run(separator));
            if (parts[i].Colour is { } c) inlines.Add(new Run("■ ") { Foreground = new SolidColorBrush(Color.FromUInt32(c)) });
            inlines.Add(new Run(parts[i].Text));
        }
        _summary.Inlines = inlines;
        Summary = text;
        AutomationProperties.SetHelpText(this, text);
        Sync();
    }

    public string Summary { get; private set; } = "";

    /// <summary>Always open, for as long as only some of the rows show.</summary>
    public bool Locked
    {
        get => _locked;
        set { if (_locked == value) return; _locked = value; Focusable = !value; Sync(); }
    }

    protected override void Toggle() { if (!_locked) base.Toggle(); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsCheckedProperty) Sync();
        else if (change.Property == IsPointerOverProperty) Background = IsPointerOver && !_locked ? Over : Back;
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (e.NavigationMethod != NavigationMethod.Pointer) BorderBrush = Yellow;
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        BorderBrush = Brushes.Transparent;
    }

    private void Sync()
    {
        bool open = _locked || IsChecked == true;
        _mark.Text = open ? "▾" : "▸";
        _mark.Opacity = _locked ? 0 : 1;
        _summary.IsVisible = !open;
        ToolTip.SetTip(this, _locked ? null : open ? "Close this section" : Summary.Length > 0 ? Summary + "\nClick to open" : "Click to open");
    }
}
