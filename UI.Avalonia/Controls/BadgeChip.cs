// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Controls/BadgeChip.cs
//
// #2258, #2272 — one badge: a small button with a title and a label, whose flyout gives the reason and a Help
// link. Used by the status bar's strip and the Physics Lab's header. Yellow (#FFCC00) is the warning colour
// (colour-blind-safe convention), with a warning sign so the colour is not the only sign; never red.

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Controls;

public sealed class BadgeChip : Button
{
    public static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9B9B9B"));
    public static readonly IBrush Text = new SolidColorBrush(Color.Parse("#D8D8D8"));
    public static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#FFCC00"));
    public static readonly IBrush WarnBack = new SolidColorBrush(Color.Parse("#2A2610"));
    public static readonly IBrush Chip = new SolidColorBrush(Color.Parse("#242424"));
    public static readonly IBrush ChipLine = new SolidColorBrush(Color.Parse("#3A3A3A"));

    protected override Type StyleKeyOverride => typeof(Button);

    private readonly TextBlock _title = new() { Foreground = Dim, FontSize = 10, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _label = new() { Foreground = Text, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _head = new() { FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _reason = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _extra = new() { TextWrapping = TextWrapping.Wrap, Foreground = Dim };
    private readonly TextBlock _about = new() { TextWrapping = TextWrapping.Wrap, Foreground = Dim, FontSize = 11 };
    private readonly Button _help = new() { Content = "Help: badges", Padding = new Thickness(8, 1), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Left };

    public BadgeChip()
    {
        Style(this);
        Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { _title, _label } };
        _help.Click += (_, _) => ContextHelpService.OpenFor(_help);
        Flyout = new Flyout { Content = new StackPanel { Spacing = 6, MaxWidth = 380, Children = { _head, _reason, _extra, _about, _help } } };
    }

    /// <summary>The chip's own look, for the other buttons of a strip.</summary>
    public static void Style(Button b)
    {
        b.Padding = new Thickness(6, 1);
        b.Background = Chip;
        b.BorderBrush = ChipLine;
        b.BorderThickness = new Thickness(1);
        b.CornerRadius = new CornerRadius(3);
        b.VerticalAlignment = VerticalAlignment.Center;
    }

    /// <summary>The badge on show.</summary>
    public FrameBadge? Badge { get; private set; }

    /// <summary>Show <paramref name="b"/>; an open flyout follows.</summary>
    public void Show(FrameBadge b)
    {
        if (b == Badge) return;
        Badge = b;
        _title.Text = b.Title;
        _label.Text = LabelOf(b);
        _label.Foreground = b.IsWarning ? Warn : b.Level == FrameBadgeLevel.Dim ? Dim : Text;
        BorderBrush = b.IsWarning ? Warn : ChipLine;
        _head.Text = b.Title;
        _reason.Text = b.Reason;
        _extra.Text = b.Extra;
        _extra.IsVisible = b.Extra.Length > 0;
        _about.Text = b.Kind.About;
        string topic = b.HelpTopic ?? FrameBadges.HelpTopic;
        Help.SetTopic(this, topic);
        Help.SetTopic(_help, topic);
        ToolTip.SetTip(this, b.Reason);
    }

    public static string LabelOf(FrameBadge b) => b.IsWarning ? "⚠ " + b.Label : b.Label;
}
