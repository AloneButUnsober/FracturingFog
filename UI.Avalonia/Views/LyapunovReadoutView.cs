// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// LyapunovReadoutView.cs (#2234): "Chaos at the view centre" under a Params form: a button, and the Lyapunov exponents,
// their sum and the drifts of the launch there.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2234 — DataContext: a <see cref="LyapunovReadoutViewModel"/>.</summary>
public sealed class LyapunovReadoutView : UserControl
{
    public LyapunovReadoutView()
    {
        var measure = new Button { Content = "Measure", HorizontalAlignment = HorizontalAlignment.Left };
        measure.Bind(Button.CommandProperty, new AvBinding(nameof(LyapunovReadoutViewModel.MeasureCommand)));
        ToolTip.SetTip(measure, "Trace the launch under the centre of the view and show every Lyapunov exponent, their sum, and how far the declared energy and invariants drift. In a batch: --basin-stats");
        var figures = new SelectableTextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap };
        figures.Bind(TextBlock.TextProperty, new AvBinding(nameof(LyapunovReadoutViewModel.Text)));
        var open = new Expander
        {
            Header = "Chaos at the view centre", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 0),
            Content = new StackPanel { Spacing = 6, Children = { measure, figures } },
        };
        open.Bind(IsVisibleProperty, new AvBinding(nameof(LyapunovReadoutViewModel.Applies)));
        Content = open;
        FracturingFog.UI.Avalonia.Controls.Help.SetTopic(this, "params.chaos"); FracturingFog.UI.Avalonia.Controls.Help.SetLabel(this, "Chaos measures");
    }
}
