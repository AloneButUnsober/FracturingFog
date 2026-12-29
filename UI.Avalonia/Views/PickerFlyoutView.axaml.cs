// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// #2056 shared picker content (search, chips, recents, category rail,
/// grouped rows, detail pane). Shown by <see cref="PickerPanelHost"/>; state
/// lives in <see cref="PickerViewModel"/>.
/// </summary>
public sealed partial class PickerFlyoutView : UserControl, IPickerView
{
    public PickerFlyoutView()
    {
        AvaloniaXamlLoader.Load(this);
        // Tunnel so ↑ / ↓ / Enter / Ctrl+F reach us before the search TextBox.
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
    }

    // Detail-pane buttons ("Regions for this type", "Compatible themes").
    private void OnDetailActionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id }) Vm?.RunDetailAction(id);
        e.Handled = true;
    }

    private PickerViewModel? Vm => DataContext as PickerViewModel;

    /// <summary>Focus the search box (called when the panel opens).</summary>
    public void FocusSearch()
    {
        var box = this.FindControl<TextBox>("SearchBox");
        Dispatcher.UIThread.Post(() =>
        {
            box?.Focus();
            // A prefilled scope ("t: " from a Change… button) keeps the caret at
            // the end so typing continues it; otherwise nothing to select.
            if (box != null) box.CaretIndex = box.Text?.Length ?? 0;
            ScrollHighlightIntoView();
        }, DispatcherPriority.Background);
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        var vm = Vm;
        if (vm == null) return;
        // Let the category rail keep its own arrow-key navigation.
        if (e.Source is Visual v && v.FindAncestorOfType<ListBox>(includeSelf: true)?.Name == "RailList") return;
        switch (e.Key)
        {
            case Key.Down:
                vm.MoveHighlight(+1); ScrollHighlightIntoView(); e.Handled = true; break;
            case Key.Up:
                vm.MoveHighlight(-1); ScrollHighlightIntoView(); e.Handled = true; break;
            case Key.PageDown:
                vm.MoveHighlight(+10); ScrollHighlightIntoView(); e.Handled = true; break;
            case Key.PageUp:
                vm.MoveHighlight(-10); ScrollHighlightIntoView(); e.Handled = true; break;
            case Key.Enter:
                vm.ChooseHighlighted(); e.Handled = true; break;
            case Key.F when (e.KeyModifiers & KeyModifiers.Control) != 0:
                vm.ToggleFavouriteHighlighted(); e.Handled = true; break;
            case Key.Tab when vm.Compact:
                // Board 4: Tab switches scope (All → Types → Themes → …).
                vm.CycleChip((e.KeyModifiers & KeyModifiers.Shift) != 0 ? -1 : +1); e.Handled = true; break;
        }
    }

    /// <inheritdoc/>
    public bool ClearSearch()
    {
        if (Vm is not { } vm || string.IsNullOrEmpty(vm.Search)) return false;
        vm.Search = "";
        return true;
    }

    private void ScrollHighlightIntoView()
    {
        if (Vm?.Highlighted is not { } row) return;
        // Only one of the two is there, by the panel's width; the other one scrolls when it is shown.
        foreach (var name in new[] { "CompactList", "RowsList" })
            if (this.FindControl<ListBox>(name) is { IsEffectivelyVisible: true } list) list.ScrollIntoView(row);
    }

    // Row click picks it — unless the click was on the row's ★ button.
    private void OnRowTapped(object? sender, TappedEventArgs e)
    {
        if (Vm?.ShowsAtOnce == true) PickRow(sender, e);
    }

    // #2494: where a click only selects.
    private void OnRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (Vm?.ShowsAtOnce == false) PickRow(sender, e);
    }

    private void PickRow(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual v && v.FindAncestorOfType<Button>(includeSelf: true) != null) return;
        if (sender is Control { DataContext: PickerRowViewModel row } && Vm is { } vm)
        {
            vm.ChooseCommand.Execute(row).Subscribe();
            e.Handled = true;
        }
    }
}
