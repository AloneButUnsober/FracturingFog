// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>A section of a long panel: its card, and the header in it that stays in view.</summary>
/// <param name="Dot">Marks the header while the section has a changed setting.</param>
public sealed record PanelSection(string Title, Control Card, Control Header, Control Dot);

/// <summary>What <see cref="SectionScroll"/> shows.</summary>
public interface IPanelSections
{
    IReadOnlyList<PanelSection> Sections { get; }
    /// <summary>Only the settings that differ from their defaults.</summary>
    bool ChangedOnly { get; set; }
    bool IsChanged(PanelSection section);
    /// <summary>A setting is changed or is not any more.</summary>
    event Action? ChangedSettings;
    /// <summary>Opens a section that is closed.</summary>
    void Open(PanelSection section);
    /// <summary>A section was opened or closed.</summary>
    event Action<PanelSection>? Toggled;
}

/// <summary>#2484 (design board 73): a long panel in one scroll. A row of section names follows the scroll and jumps to a
/// section, the header of the section on top stays there, and "Changed only" leaves out what is at its default.</summary>
public sealed class SectionScroll : UserControl
{
    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IBrush OnAccent = new SolidColorBrush(Color.Parse("#161616"));
    private static readonly IBrush Rule = new SolidColorBrush(Color.Parse("#2E2E2E"));

    private readonly IPanelSections _panel;
    private readonly ScrollViewer _scroll;
    private readonly Border _rail;
    private readonly List<(PanelSection Section, ToggleButton Chip, Border Dot)> _chips = new();
    private PanelSection? _current;
    private double? _jumpedTo;

    /// <param name="content">Holds the cards of <paramref name="panel"/>, and what else scrolls with them.</param>
    public SectionScroll(Control content, IPanelSections panel)
    {
        _panel = panel;
        _scroll = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var names = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        foreach (var s in panel.Sections)
        {
            var dot = Dot();
            var chip = new ToggleButton
            {
                Classes = { "chip" }, Padding = new Thickness(9, 2),
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { new TextBlock { Text = s.Title }, dot } },
            };
            AutomationProperties.SetName(chip, s.Title);
            ToolTip.SetTip(chip, "Go to " + s.Title);
            chip.Click += (_, _) => GoTo(s);
            _chips.Add((s, chip, dot));
            names.Children.Add(chip);
            s.Header.ZIndex = 1;   // over the rows that scroll under it
            // Tab to a row above must not end under the header.
            s.Card.AddHandler(RequestBringIntoViewEvent, (_, e) =>
            {
                if (e.TargetObject is Visual v && (v == s.Header || ((Visual)s.Header).IsVisualAncestorOf(v))) return;
                double h = s.Header.Bounds.Height;
                e.TargetRect = new Rect(e.TargetRect.X, e.TargetRect.Y - h, e.TargetRect.Width, e.TargetRect.Height + h);
            });
        }
        var only = new CheckBox { Content = "Changed only", MinHeight = 0, Margin = new Thickness(6, 0), Padding = new Thickness(6, 0, 0, 0), FontSize = 12 };
        ToolTip.SetTip(only, "Show only the settings that are not at their default or as the text has them");
        only.IsCheckedChanged += (_, _) =>
        {
            panel.ChangedOnly = only.IsChecked == true;
            _jumpedTo = null;
            _scroll.Offset = default;
            Sync();
        };
        names.Children.Add(only);
        _rail = new Border { Child = names, Padding = new Thickness(10, 7), BorderBrush = Rule, BorderThickness = new Thickness(0, 0, 0, 1) };
        DockPanel.SetDock(_rail, Dock.Top);
        Content = new DockPanel { LastChildFill = true, Children = { _rail, _scroll } };

        _scroll.ScrollChanged += (_, _) => Follow();
        panel.ChangedSettings += Sync;
        panel.Toggled += s =>
        {
            // Closed while its header stood at the top: the header is where it was, not above the view.
            _jumpedTo = null;
            _scroll.UpdateLayout();
            if (Top(s) < _scroll.Offset.Y) _scroll.Offset = new Vector(0, Top(s));
            Follow();
        };
        Sync();
    }

    public static Border Dot() => new()
    {
        Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = Yellow, VerticalAlignment = VerticalAlignment.Center, IsVisible = false,
    };

    /// <summary>False while there are no sections to go to.</summary>
    public bool HasSections { get => _rail.IsVisible; set => _rail.IsVisible = value; }

    /// <summary>The section on top, or the one jumped to.</summary>
    public string? Current => _current?.Title;

    private void Sync()
    {
        foreach (var (s, chip, dot) in _chips)
        {
            dot.IsVisible = s.Dot.IsVisible = _panel.IsChanged(s);
            chip.IsVisible = s.Card.IsVisible;
        }
        Follow();
    }

    private double Top(PanelSection s) => s.Card.TranslatePoint(default, (Visual)_scroll.Content!)?.Y ?? 0;

    private void GoTo(PanelSection s)
    {
        _panel.Open(s);
        _scroll.UpdateLayout();
        double end = Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height);
        double y = Math.Min(Top(s), end);
        _jumpedTo = y;   // near the end the section cannot reach the top; it is the current one all the same
        _current = s;
        _scroll.Offset = new Vector(0, y);
        Follow();
    }

    private void Follow()
    {
        double y = _scroll.Offset.Y;
        var shown = _chips.Select(c => c.Section).Where(s => s.Card.IsVisible).ToList();
        if (_jumpedTo is not { } j || Math.Abs(j - y) > 0.5 || _current is not { Card.IsVisible: true })
        {
            _jumpedTo = null;
            bool atEnd = y > 0 && y >= _scroll.Extent.Height - _scroll.Viewport.Height - 0.5;
            _current = atEnd ? shown.LastOrDefault() : shown.LastOrDefault(s => Top(s) <= y + 1) ?? shown.FirstOrDefault();
        }
        foreach (var (s, chip, dot) in _chips)
        {
            chip.IsChecked = s == _current;
            dot.Background = s == _current ? OnAccent : Yellow;   // yellow does not show on the chosen chip
            // The header moves down inside its card, and leaves with the card's end.
            double inCard = s.Header.TranslatePoint(default, s.Card)?.Y ?? 0;
            if (s.Header.RenderTransform is TranslateTransform old) inCard -= old.Y;
            double by = Math.Clamp(y - Top(s) - inCard, 0, Math.Max(0, s.Card.Bounds.Height - s.Header.Bounds.Height - 2 * inCard));
            if (by > 0) s.Header.RenderTransform = new TranslateTransform(0, by);
            else s.Header.RenderTransform = null;
        }
    }
}
