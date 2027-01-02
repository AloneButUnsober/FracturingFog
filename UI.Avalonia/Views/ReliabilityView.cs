// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ReliabilityView.cs (#2235): "Reliability" under a Params form and in the Physics Lab's inspector: the run report of the
// frame on screen, the convergence check, and whether saved pictures get the report as a file.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;
using AvBindingMode = Avalonia.Data.BindingMode;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2235 — DataContext: a <see cref="ReliabilityViewModel"/>.</summary>
public sealed class ReliabilityView : UserControl
{
    private static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#FFCC00"));

    private readonly Expander _open;
    private ReliabilityViewModel? _vm;
    private bool _shown;

    public ReliabilityView()
    {
        var figures = Text(nameof(ReliabilityViewModel.Text), null);
        var warnings = Text(nameof(ReliabilityViewModel.Warnings), nameof(ReliabilityViewModel.HasWarnings));
        warnings.Foreground = Warn;
        var note = Text(nameof(ReliabilityViewModel.Note), nameof(ReliabilityViewModel.HasNote));
        var check = new Button { HorizontalAlignment = HorizontalAlignment.Left };
        check.Bind(ContentProperty, new AvBinding(nameof(ReliabilityViewModel.CheckText)));
        check.Bind(Button.CommandProperty, new AvBinding(nameof(ReliabilityViewModel.CheckCommand)));
        ToolTip.SetTip(check, "Trace about 2,000 launches of the view again at a tighter tolerance and with a second method, and count the ones that end differently. In a batch: --convergence-check 2000, or full for every launch");
        var save = new CheckBox { Content = new TextBlock { Text = "Save the report beside pictures", TextWrapping = TextWrapping.Wrap } };
        save.Bind(ToggleButton.IsCheckedProperty, new AvBinding(nameof(ReliabilityViewModel.SaveBeside)) { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(save, "Pictures of types that trace orbits get a file NAME.report.json beside them. In a batch: --run-report off");
        _open = new Expander
        {
            Header = "Reliability", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 0),
            Content = new StackPanel { Spacing = 6, Children = { figures, warnings, check, note, save } },
        };
        _open.Bind(IsVisibleProperty, new AvBinding(nameof(ReliabilityViewModel.Applies)));
        Content = _open;
        FracturingFog.UI.Avalonia.Controls.Help.SetTopic(this, "params.reliability"); FracturingFog.UI.Avalonia.Controls.Help.SetLabel(this, "Reliability");

        AttachedToVisualTree += (_, _) => { _shown = true; _vm?.Hook(); };
        DetachedFromVisualTree += (_, _) => { _shown = false; _vm?.Unhook(); };
    }

    /// <summary>Unfolded from the start, where it is not one of many (#2484).</summary>
    public bool StartsOpen { init => _open.IsExpanded = value; }

    protected override void OnDataContextChanged(System.EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_shown) _vm?.Unhook();
        _vm = DataContext as ReliabilityViewModel;
        if (_shown) _vm?.Hook();
    }

    private static SelectableTextBlock Text(string path, string? shownWhen)
    {
        var t = new SelectableTextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap };
        t.Bind(TextBlock.TextProperty, new AvBinding(path));
        if (shownWhen != null) t.Bind(IsVisibleProperty, new AvBinding(shownWhen));
        return t;
    }
}
