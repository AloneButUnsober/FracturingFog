// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Reactive;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

using FracturingFog.UI.Avalonia.ViewModels;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.Views.ControlCenterSections;

/// <summary>Control Center section (#2062-#2065); state on ControlCenterViewModel.</summary>
public sealed partial class NavigateSectionView : UserControl
{
    public NavigateSectionView()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<ListBox>("RegionList")!.SizeChanged += (_, e) =>
        {
            if (Vm is { } vm) vm.RegionColumns = Math.Max(1, (int)((e.NewSize.Width - 6) / 210));
        };
    }

    private ControlCenterViewModel? Vm => DataContext as ControlCenterViewModel;

    // #2111 — a card's own data context is the region, in its flyout too.
    private static void Run(object? sender, ReactiveCommand<RegionCard, Unit>? command)
    {
        if ((sender as Control)?.DataContext is RegionCard card) command?.Execute(card).Subscribe();
    }

    private void OnOpenRegion(object? sender, RoutedEventArgs e) => Run(sender, Vm?.OpenRegionCommand);
    private void OnStarRegion(object? sender, RoutedEventArgs e) => Run(sender, Vm?.ToggleRegionFavouriteCommand);
    private void OnEditRegion(object? sender, RoutedEventArgs e) => Run(sender, Vm?.EditRegionCommand);
    private void OnExportRegion(object? sender, RoutedEventArgs e) => Run(sender, Vm?.ExportRegionCommand);
    private void OnDeleteRegion(object? sender, RoutedEventArgs e) => Run(sender, Vm?.DeleteRegionByNameCommand);
}
