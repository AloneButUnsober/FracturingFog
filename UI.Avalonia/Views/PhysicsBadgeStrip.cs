// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// PhysicsBadgeStrip.cs (#2258, Physics Lab P5d)
//
// The Route, Model and Drift badges of a User System view (UserSystemBadgesViewModel), each a small
// button whose flyout says why, with a Help link (Help.Topic physics.badges). Hosted in the status
// bar under the render (compact) and in the Physics Lab's header, where ShowStates adds the
// slow-render state (progress, Cancel, Quick look ¼) and the node-budget refusal with its breakdown.
// Yellow (#FFCC00) is the warning colour (colour-blind-safe convention); never red.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;

namespace FracturingFog.UI.Avalonia.Views;

public sealed class PhysicsBadgeStrip : UserControl
{
    public const string HelpTopic = "physics.badges";

    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9B9B9B"));
    private static readonly IBrush Text = new SolidColorBrush(Color.Parse("#D8D8D8"));
    private static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IBrush WarnBack = new SolidColorBrush(Color.Parse("#2A2610"));
    private static readonly IBrush Chip = new SolidColorBrush(Color.Parse("#242424"));
    private static readonly IBrush ChipLine = new SolidColorBrush(Color.Parse("#3A3A3A"));

    public static readonly StyledProperty<bool> ShowStatesProperty =
        AvaloniaProperty.Register<PhysicsBadgeStrip, bool>(nameof(ShowStates));

    /// <summary>Also show the slow-render and node-budget states (the Lab's header).</summary>
    public bool ShowStates { get => GetValue(ShowStatesProperty); set => SetValue(ShowStatesProperty, value); }

    private readonly StackPanel _states = new() { Spacing = 4, Margin = new Thickness(0, 4, 0, 0) };

    public PhysicsBadgeStrip()
    {
        Controls.Help.SetTopic(this, HelpTopic);
        var badges = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        badges.Children.Add(Badge("Route", nameof(UserSystemBadgesViewModel.RouteLabel), nameof(UserSystemBadgesViewModel.RouteReasonText),
            nameof(UserSystemBadgesViewModel.RouteDetail), warnPath: null, dimPath: null,
            "The route of the last frame: GPU fp32, GPU fp64 or CPU, and why."));
        badges.Children.Add(Badge("Model", nameof(UserSystemBadgesViewModel.ModelLabel), nameof(UserSystemBadgesViewModel.ModelReason),
            nameof(UserSystemBadgesViewModel.ProvenanceLabel), warnPath: null, dimPath: null,
            "What kind of model the text is, worked out from the equations (a badge, not a proof)."));
        var drift = Badge("Drift", nameof(UserSystemBadgesViewModel.DriftLabel), nameof(UserSystemBadgesViewModel.DriftDetail),
            null, warnPath: nameof(UserSystemBadgesViewModel.DriftIsWarning), dimPath: nameof(UserSystemBadgesViewModel.DriftIsNotACheck),
            "How far the declared energy moved in the last frame: an integrator trust readout for a conservative system.");
        drift.Bind(IsVisibleProperty, new AvBinding(nameof(UserSystemBadgesViewModel.HasDrift)));
        badges.Children.Add(drift);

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

    private static Button Badge(string title, string labelPath, string reasonPath, string? extraPath,
        string? warnPath, string? dimPath, string about)
    {
        var label = new TextBlock { Foreground = Text, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        label.Bind(TextBlock.TextProperty, new AvBinding(labelPath));
        if (dimPath != null) label.Bind(TextBlock.OpacityProperty, new AvBinding(dimPath) { Converter = new FuncOpacity() });
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        head.Children.Add(new TextBlock { Text = title, Foreground = Dim, FontSize = 10, VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(label);

        var body = new StackPanel { Spacing = 6, MaxWidth = 380 };
        body.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold });
        var reason = new TextBlock { TextWrapping = TextWrapping.Wrap };
        reason.Bind(TextBlock.TextProperty, new AvBinding(reasonPath));
        body.Children.Add(reason);
        if (extraPath != null)
        {
            var extra = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Dim };
            extra.Bind(TextBlock.TextProperty, new AvBinding(extraPath));
            body.Children.Add(extra);
        }
        body.Children.Add(new TextBlock { Text = about, TextWrapping = TextWrapping.Wrap, Foreground = Dim, FontSize = 11 });
        var help = new Button { Content = "Help: badges", Padding = new Thickness(8, 1), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Left };
        Controls.Help.SetTopic(help, HelpTopic);
        help.Click += (_, _) => ContextHelpService.OpenFor(help);
        body.Children.Add(help);

        var b = new Button
        {
            Content = head, Padding = new Thickness(6, 1), Background = Chip, BorderBrush = ChipLine, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3), Flyout = new Flyout { Content = body },
        };
        if (warnPath != null)
        {
            b.Bind(Button.BorderBrushProperty, new AvBinding(warnPath) { Converter = new FuncBrush(Warn, ChipLine) });
            label.Bind(TextBlock.ForegroundProperty, new AvBinding(warnPath) { Converter = new FuncBrush(Warn, Text) });
        }
        ToolTip.SetTip(b, about);
        return b;
    }

    private sealed class FuncBrush(IBrush on, IBrush off) : global::Avalonia.Data.Converters.IValueConverter
    {
        public object Convert(object? value, System.Type targetType, object? parameter, System.Globalization.CultureInfo culture)
            => value is true ? on : off;
        public object ConvertBack(object? value, System.Type targetType, object? parameter, System.Globalization.CultureInfo culture)
            => throw new System.NotSupportedException();
    }

    private sealed class FuncOpacity : global::Avalonia.Data.Converters.IValueConverter
    {
        public object Convert(object? value, System.Type targetType, object? parameter, System.Globalization.CultureInfo culture)
            => value is true ? 0.6 : 1.0;
        public object ConvertBack(object? value, System.Type targetType, object? parameter, System.Globalization.CultureInfo culture)
            => throw new System.NotSupportedException();
    }
}
