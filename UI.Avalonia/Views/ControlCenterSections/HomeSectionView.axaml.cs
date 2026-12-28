// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views.ControlCenterSections;

/// <summary>Control Center section (#2062-#2065); state on ControlCenterViewModel.</summary>
public sealed partial class HomeSectionView : UserControl
{
    public HomeSectionView()
    {
        AvaloniaXamlLoader.Load(this);
    }

    // #2111 — the picture of the view is only kept current while this section is on screen.
    private IDisposable? _watch;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _watch ??= (DataContext as ControlCenterViewModel)?.WatchView();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _watch?.Dispose();
        _watch = null;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _watch?.Dispose();
        _watch = this.IsAttachedToVisualTree() ? (DataContext as ControlCenterViewModel)?.WatchView() : null;
    }
}
