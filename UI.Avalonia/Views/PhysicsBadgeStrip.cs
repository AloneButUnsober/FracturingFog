// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// PhysicsBadgeStrip.cs (#2258, Physics Lab P5d)
//
// The Route, Model and Drift badges of a User System view (UserSystemBadgesViewModel), each a small
// button whose flyout says why, with a Help link (Help.Topic physics.badges). Hosted in the Physics
// Lab's header, where ShowStates adds the slow-render state (progress, Cancel, Quick look ¼) and the
// node-budget refusal with its breakdown. The status bar shows the same badges in its own strip, with
// those of every other fractal type (FrameBadgeStrip, #2272).
// Yellow (#FFCC00) is the warning colour (colour-blind-safe convention); never red.

using System.Collections.Generic;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;

namespace FracturingFog.UI.Avalonia.Views;

public sealed class PhysicsBadgeStrip : UserControl
{
    public const string HelpTopic = "physics.badges";

    private static readonly IBrush Dim = BadgeChip.Dim, Warn = BadgeChip.Warn, WarnBack = BadgeChip.WarnBack;

    public static readonly StyledProperty<bool> ShowStatesProperty =
        AvaloniaProperty.Register<PhysicsBadgeStrip, bool>(nameof(ShowStates));

    /// <summary>Also show the slow-render and node-budget states (the Lab's header).</summary>
    public bool ShowStates { get => GetValue(ShowStatesProperty); set => SetValue(ShowStatesProperty, value); }

    private readonly Dictionary<string, BadgeChip> _chips = new();
    private UserSystemBadgesViewModel? _vm;
    private readonly StackPanel _states = new() { Spacing = 4, Margin = new Thickness(0, 4, 0, 0) };

    public PhysicsBadgeStrip()
    {
        Controls.Help.SetTopic(this, HelpTopic);
        var badges = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (string id in new[] { FrameBadges.Route, FrameBadges.Model, FrameBadges.Drift })
        {
            var chip = new BadgeChip { IsVisible = false };
            _chips[id] = chip;
            badges.Children.Add(chip);
        }

        // Slow-render state.
        var slow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var slowText = new TextBlock { Foreground = Warn, VerticalAlignment = VerticalAlignment.Center };
        slowText.Bind(TextBlock.TextProperty, new AvBinding(nameof(UserSystemBadgesViewModel.SlowText)));
        slow.Children.Add(slowText);
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(8, 1), FontSize = 11 };
        cancel.Bind(Button.CommandProperty, new AvBinding(nameof(UserSystemBadgesViewModel.CancelCommand)));
        ToolTip.SetTip(cancel, "Stop this frame; the render keeps the last finished one.");
        slow.Children.Add(cancel);
        var quick = new Button { Content = "Quick look ¼", Padding = new Thickness(8, 1), FontSize = 11 };
        quick.Bind(Button.CommandProperty, new AvBinding(nameof(UserSystemBadgesViewModel.QuickLookCommand)));
        ToolTip.SetTip(quick, "Stop this frame and render one at a quarter of the size (a sixteenth of the launches) to look first.");
        slow.Children.Add(quick);
        var slowBox = new Border { Child = slow, Background = WarnBack, Padding = new Thickness(8, 3), CornerRadius = new CornerRadius(3) };
        slowBox.Bind(IsVisibleProperty, new AvBinding(nameof(UserSystemBadgesViewModel.IsSlow)));
        _states.Children.Add(slowBox);

        // The quick look on screen.
        var ql = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        ql.Children.Add(new TextBlock { Text = "Quick look: a quarter of the size.", Foreground = Dim, VerticalAlignment = VerticalAlignment.Center });
        var full = new Button { Content = "Render full", Padding = new Thickness(8, 1), FontSize = 11 };
        full.Bind(Button.CommandProperty, new AvBinding(nameof(UserSystemBadgesViewModel.RenderFullCommand)));
        ql.Children.Add(full);
        ql.Bind(IsVisibleProperty, new AvBinding(nameof(UserSystemBadgesViewModel.IsQuickLook)));
        _states.Children.Add(ql);

        // Node-budget refusal.
        var budget = new TextBlock { Foreground = Warn, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas,Menlo,monospace"), FontSize = 11 };
        budget.Bind(TextBlock.TextProperty, new AvBinding(nameof(UserSystemBadgesViewModel.BudgetText)));
        var budgetBox = new Border { Child = budget, Background = WarnBack, Padding = new Thickness(8, 4), CornerRadius = new CornerRadius(3) };
        budgetBox.Bind(IsVisibleProperty, new AvBinding(nameof(UserSystemBadgesViewModel.HasBudget)));
        _states.Children.Add(budgetBox);

        var root = new StackPanel();
        root.Children.Add(badges);
        root.Children.Add(_states);
        Content = root;
        _states.IsVisible = false;
        this.Bind(IsVisibleProperty, new AvBinding(nameof(UserSystemBadgesViewModel.IsVisible)));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowStatesProperty) _states.IsVisible = ShowStates;
    }

    protected override void OnDataContextChanged(System.EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm != null) _vm.PropertyChanged -= OnBadges;
        _vm = DataContext as UserSystemBadgesViewModel;
        if (_vm != null) _vm.PropertyChanged += OnBadges;
        ShowBadges();
    }

    // Its Raise() goes through every property; one is enough.
    private void OnBadges(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UserSystemBadgesViewModel.HasBudget)) ShowBadges();
    }

    private void ShowBadges()
    {
        if (_vm == null) return;
        var now = FrameBadges.OfUserSystem(_vm);
        foreach (var (id, chip) in _chips)
        {
            var b = now.FirstOrDefault(x => x.Id == id);
            if (b != null) chip.Show(b);
            chip.IsVisible = b != null;
        }
    }
}
