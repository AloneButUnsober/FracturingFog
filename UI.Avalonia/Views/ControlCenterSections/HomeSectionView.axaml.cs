// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
        // #2112 — board 9 is drawn wide (six tiles in a row, Workspace beside
        // Now showing); narrower windows reflow to three / two columns and stack.
        SizeChanged += (_, e) => Reflow(e.NewSize.Width);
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

    private void Reflow(double width)
    {
        // The picture goes above the rows when they would get too narrow beside it.
        double now = width < 820 ? width : width - 354;
        bool above = now < 560;
        var grid = this.FindControl<Grid>("NowGrid")!;
        grid.ColumnDefinitions = new ColumnDefinitions(above ? "*" : "Auto,*");
        grid.RowDefinitions = new RowDefinitions(above ? "Auto,Auto" : "Auto");
        grid.RowSpacing = above ? 10 : 0;
        var rows = this.FindControl<Grid>("NowRows")!;
        Grid.SetColumn(rows, above ? 0 : 1);
        Grid.SetRow(rows, above ? 1 : 0);

        int cols = width >= 980 ? 6 : width >= 600 ? 3 : 2;
        this.FindControl<UniformGrid>("Tiles")!.Columns = cols;
        if (this.FindControl<ItemsControl>("Places")!.ItemsPanelRoot is UniformGrid places) places.Columns = cols;

        bool stack = width < 820;
        var top = this.FindControl<Grid>("TopRow")!;
        var ws = this.FindControl<Border>("WorkspaceCard")!;
        top.ColumnDefinitions = new ColumnDefinitions(stack ? "*" : "*,Auto");
        top.RowDefinitions = new RowDefinitions(stack ? "Auto,Auto" : "Auto");
        Grid.SetColumn(ws, stack ? 0 : 1);
        Grid.SetRow(ws, stack ? 1 : 0);
        ws.Width = stack ? double.NaN : 340;
    }
}
