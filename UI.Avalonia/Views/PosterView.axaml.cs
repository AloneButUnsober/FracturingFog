// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2085 — the Poster form. The code-behind only picks a mode card on
/// click and sizes the preview for the Fit / 100% toggle.</summary>
public partial class PosterView : UserControl
{
    private PosterViewModel? _vm;

    public PosterView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.PropertyChanged -= OnVmChanged;
            _vm = DataContext as PosterViewModel;
            if (_vm != null) _vm.PropertyChanged += OnVmChanged;
            ApplyZoom();
        };
    }

    private void OnModePressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: PosterModeItem item }) item.IsChecked = true;
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PosterViewModel.Zoom100) or nameof(PosterViewModel.PreviewPixelWidth)
            or nameof(PosterViewModel.HasPreview))
            ApplyZoom();
    }

    // 100% = the preview's pixels 1:1 (scrolls); Fit = the pane.
    private void ApplyZoom()
    {
        var view = this.FindControl<PosterFramingView>("Framing");
        var scroll = this.FindControl<ScrollViewer>("PreviewScroll");
        if (view == null || scroll == null || _vm == null) return;
        bool oneToOne = _vm.Zoom100 && _vm.PreviewPixelWidth > 0;
        view.PaperPixelWidth = oneToOne ? _vm.PreviewPixelWidth : 0;
        var bars = oneToOne ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        scroll.HorizontalScrollBarVisibility = bars;
        scroll.VerticalScrollBarVisibility = bars;
    }
}
