// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace FracturingFog.UI.Avalonia.Views.ControlCenterSections;

/// <summary>Control Center "Environment" section — FF_* switches (#1669, epic #1667).
/// See ControlCenterDetachService for the detach rationale.</summary>
public sealed partial class EnvironmentSectionView : UserControl
{
    private ScrollViewer? _scroller;

    public EnvironmentSectionView() => AvaloniaXamlLoader.Load(this);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scroller = this.FindAncestorOfType<ScrollViewer>();
        if (_scroller != null) _scroller.ScrollChanged += OnScrolled;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_scroller != null) _scroller.ScrollChanged -= OnScrolled;
        _scroller = null;
        base.OnDetachedFromVisualTree(e);
    }

    // #2504: the list is long, so the bar with Save follows it: it moves down inside its card by as much as
    // its place has scrolled out at the top.
    private void OnScrolled(object? sender, ScrollChangedEventArgs e)
    {
        var place = this.FindControl<Panel>("BarPlace")!;
        if (_scroller == null || place.TranslatePoint(default, _scroller) is not { } at) return;
        this.FindControl<Border>("PendingBar")!.RenderTransform = at.Y < 0 ? new TranslateTransform(0, -at.Y) : null;
    }
}
