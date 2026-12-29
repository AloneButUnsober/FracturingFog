// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia.Controls;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2484 — the figures of the basin boundaries alone, without the settings of <see cref="BasinMeasuresView"/>.
/// DataContext: a <see cref="BasinMeasuresViewModel"/>. A frame is measured only while this is in a window.</summary>
public sealed class BasinFiguresView : UserControl
{
    private BasinMeasuresViewModel? _vm;
    private bool _shown;

    public BasinFiguresView()
    {
        var figures = new SelectableTextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap };
        figures.Bind(TextBlock.TextProperty, new AvBinding(nameof(BasinMeasuresViewModel.Text)));
        var all = new StackPanel
        {
            Spacing = 4, Children = { new TextBlock { Text = "Basin boundaries", FontWeight = FontWeight.SemiBold, Foreground = Brushes.White }, figures },
        };
        all.Bind(IsVisibleProperty, new AvBinding(nameof(BasinMeasuresViewModel.Applies)));
        Content = all;
        AttachedToVisualTree += (_, _) => { _shown = true; _vm?.Hook(); };
        DetachedFromVisualTree += (_, _) => { _shown = false; _vm?.Unhook(); };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (ReferenceEquals(_vm, DataContext)) return;
        _vm?.Unhook();
        _vm = DataContext as BasinMeasuresViewModel;
        if (_shown) _vm?.Hook();
    }
}
