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
/// #2056 shared picker flyout content (search, chips, recents, category rail,
/// grouped rows, detail pane). Hosted in a <see cref="Flyout"/> by
/// <see cref="PickerFlyoutHost"/>; state lives in <see cref="PickerViewModel"/>.
/// </summary>
public sealed partial class PickerFlyoutView : UserControl
{
    public PickerFlyoutView()
    {
        AvaloniaXamlLoader.Load(this);
        // Tunnel so ↑ / ↓ / Enter / Ctrl+F reach us before the search TextBox.
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        // Escape's KeyDown is swallowed by Avalonia 12 — close on KeyUp.
        AddHandler(KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
        // #2112: board 2 (full) is wide with a rail and detail pane; board 4
        // (Compact, Quick Switch) is one narrower list.
        DataContextChanged += (_, _) =>
        {
            bool compact = Vm?.Compact == true;
            Width = compact ? 720 : 980;
            Height = compact ? 520 : 620;
        };
    }

    // Detail-pane buttons ("Regions for this type", "Compatible themes").
    private void OnDetailActionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id }) Vm?.RunDetailAction(id);
        e.Handled = true;
    }

    private PickerViewModel? Vm => DataContext as PickerViewModel;

    /// <summary>Focus the search box (called when the flyout opens).</summary>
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

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        // First Esc clears a search; the next one closes.
        if (Vm is { } vm && !string.IsNullOrEmpty(vm.Search)) vm.Search = "";
        else CloseRequested?.Invoke();
        e.Handled = true;
    }

    /// <summary>Raised when Esc asks the host to close.</summary>
    public event Action? CloseRequested;

    private void ScrollHighlightIntoView()
    {
        var list = this.FindControl<ListBox>(Vm?.Compact == true ? "CompactList" : "RowsList");
        if (list != null && Vm?.Highlighted is { } row) list.ScrollIntoView(row);
    }

    // Row click picks it — unless the click was on the row's ★ button.
    private void OnRowTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual v && v.FindAncestorOfType<Button>(includeSelf: true) != null) return;
        if (sender is Control { DataContext: PickerRowViewModel row } && Vm is { } vm)
        {
            vm.ChooseCommand.Execute(row).Subscribe();
            e.Handled = true;
        }
    }
}
