// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// FrameBadgeStrip.cs (#2272)
//
// The status bar's badges for every fractal type (FrameBadgesViewModel). It sits in the bar, and since #2472
// also on the picture when the user wants it there (StatusPill). In a narrow bar the badges
// fold away by priority, warnings last (ToolbarOverflowPanel, as the toolbar). The button at the end lists the
// ones folded or turned off and holds the switches that choose what the bar shows.

using System;
using System.Collections.Generic;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

public sealed class FrameBadgeStrip : UserControl, IFoldingStrip
{
    private const double Spacing = 6;
    // Fixed, so the count in it never changes how much room the badges get.
    private const double MoreWidth = 38;

    private readonly ToolbarOverflowPanel _row = new() { Spacing = Spacing, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Dictionary<string, BadgeChip> _chips = new();
    private readonly Button _more = new() { Content = "…", Width = MoreWidth, FontSize = 11, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(Spacing, 0, 0, 0) };
    private readonly StackPanel _menu = new() { Spacing = 4, MaxWidth = 420 };
    private FrameBadgesViewModel? _vm;

    public FrameBadgeStrip()
    {
        Controls.Help.SetTopic(this, FrameBadges.HelpTopic); Controls.Help.SetLabel(this, "About the picture");
        foreach (var k in FrameBadges.Kinds)
        {
            var chip = new BadgeChip { IsVisible = false };
            _chips[k.Id] = chip;
            _row.Children.Add(chip);
        }
        _row.OverflowChanged += (_, _) => ShowMore();
        BadgeChip.Style(_more);
        _more.Padding = new Thickness(2, 1);
        ToolTip.SetTip(_more, "Badges that are folded away, and which badges the status bar shows");
        var flyout = new Flyout { Content = new ScrollViewer { Content = _menu, MaxHeight = 520 } };
        flyout.Opening += (_, _) => BuildMenu();
        _more.Flyout = flyout;
        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_more, Dock.Right);
        root.Children.Add(_more);
        root.Children.Add(_row);
        Content = root;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm != null) _vm.PropertyChanged -= OnBadges;
        _vm = DataContext as FrameBadgesViewModel;
        if (_vm != null) _vm.PropertyChanged += OnBadges;
        ShowBadges();
    }

    private void OnBadges(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ShowBadges();

    private void ShowBadges()
    {
        var now = _vm?.Badges ?? Array.Empty<FrameBadge>();
        foreach (var (id, chip) in _chips)
        {
            var b = now.FirstOrDefault(x => x.Id == id);
            if (b != null)
            {
                chip.Show(b);
                ToolbarOverflowPanel.SetPriority(chip, FrameBadges.PriorityOf(b));
            }
            chip.IsVisible = b != null && _vm!.InBar(b);
        }
        _row.InvalidateMeasure();
        (Parent as Layoutable)?.InvalidateMeasure();   // the line shares its room out by our natural width
        ShowMore();
    }

    /// <summary>The badges there are, but not in the bar: folded for room, or turned off.</summary>
    private List<FrameBadge> Folded()
    {
        var out_ = _row.OverflowedChildren;
        return (_vm?.Badges ?? Array.Empty<FrameBadge>()).Where(b => !_vm!.InBar(b) || out_.Contains(_chips[b.Id])).ToList();
    }

    private void ShowMore()
    {
        var folded = Folded();
        bool warn = folded.Any(b => b.IsWarning);
        _more.Content = folded.Count == 0 ? "…" : "… " + folded.Count;
        _more.Foreground = warn ? BadgeChip.Warn : BadgeChip.Text;
        _more.BorderBrush = warn ? BadgeChip.Warn : BadgeChip.ChipLine;
    }

    public double NaturalWidth()
    {
        double w = MoreWidth + Spacing;
        int n = 0;
        foreach (var chip in _chips.Values)
        {
            if (!chip.IsVisible) continue;
            chip.Measure(Size.Infinity);
            w += chip.DesiredSize.Width + (n++ > 0 ? Spacing : 0);
        }
        return Math.Ceiling(w);
    }

    private void BuildMenu()
    {
        _menu.Children.Clear();
        if (_vm == null) return;
        foreach (var b in Folded())
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            head.Children.Add(new TextBlock { Text = b.Title, FontWeight = FontWeight.SemiBold });
            head.Children.Add(new TextBlock { Text = BadgeChip.LabelOf(b), Foreground = b.IsWarning ? BadgeChip.Warn : BadgeChip.Text });
            _menu.Children.Add(head);
            _menu.Children.Add(new TextBlock { Text = b.Extra.Length > 0 ? b.Reason + " " + b.Extra : b.Reason, TextWrapping = TextWrapping.Wrap, Foreground = BadgeChip.Dim, Margin = new Thickness(0, 0, 0, 6) });
        }
        _menu.Children.Add(new TextBlock { Text = "Show in the status bar", FontWeight = FontWeight.SemiBold });
        foreach (var k in FrameBadges.Kinds)
        {
            var box = new CheckBox { Content = k.Title, IsChecked = _vm.IsShown(k) };
            ToolTip.SetTip(box, k.About);
            box.IsCheckedChanged += (_, _) => _vm?.SetShown(k, box.IsChecked == true);
            _menu.Children.Add(box);
        }
        _menu.Children.Add(new TextBlock { Text = "A badge is there only when it has something to say. The ones turned off stay in this list.", TextWrapping = TextWrapping.Wrap, Foreground = BadgeChip.Dim, FontSize = 11 });
        var help = new Button { Content = "Help: badges", Padding = new Thickness(8, 1), FontSize = 11 };
        Controls.Help.SetTopic(help, FrameBadges.HelpTopic);
        help.Click += (_, _) => ContextHelpService.OpenFor(help);
        _menu.Children.Add(help);
    }
}
