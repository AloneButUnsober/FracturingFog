// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2071 — Library view. Builds the grouped kind rail, routes card clicks
// (Ctrl / Shift multi-select, double-click = primary action), sets the grid's
// column count from its width, handles rename, two-click delete, and .zip
// bundles dropped on the window (through the shell's #531 import path).

using System;
using System.Collections.Generic;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

public sealed partial class LibraryView : UserControl
{
    private LibraryViewModel? _vm;
    private Button? _armedDelete;

    /// <summary>Set by the host: import .zip bundles dropped on the Library.</summary>
    public static Action<string[]>? BundlesDropped { get; set; }

    public LibraryView()
    {
        AvaloniaXamlLoader.Load(this);
        RedesignTheme.Apply(this);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.PropertyChanged -= OnVm;
            _vm = DataContext as LibraryViewModel;
            if (_vm != null) _vm.PropertyChanged += OnVm;
            BuildRail();
            ShowOrder();
        };
        var table = this.FindControl<ListTable>("ListList")!;
        table.Table.MaxHeight = double.PositiveInfinity;   // it fills the browser, where others stand in a page
        table.OrderAsked = (key, down) => _vm?.SortBy(key, down);
        table.Table.SelectionChanged += (_, _) => DisarmDelete();
        table.AddHandler(KeyDownEvent, OnRowKey, RoutingStrategies.Tunnel);   // the list takes Enter for itself
        var grid = this.FindControl<ListBox>("GridList")!;
        grid.SizeChanged += (_, e) => { if (_vm != null) _vm.Columns = Math.Max(1, (int)((e.NewSize.Width - 24) / 210)); };
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        var rename = this.FindControl<TextBox>("RenameBox")!;
        rename.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { FinishRename(commit: true); e.Handled = true; }
            else if (e.Key == Key.Escape) { FinishRename(commit: false); e.Handled = true; }
        };
        rename.LostFocus += (_, _) => FinishRename(commit: true);
    }

    // ── Rail ────────────────────────────────────────────────────────────────

    private void BuildRail()
    {
        var rail = this.FindControl<StackPanel>("Rail")!;
        rail.Children.Clear();
        if (_vm == null) return;
        string? group = null;
        foreach (var k in _vm.Kinds)
        {
            if (k.Group != group)
            {
                group = k.Group;
                rail.Children.Add(new TextBlock
                {
                    Text = group.ToUpperInvariant(), FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#8C8C8C")),
                    Margin = new Thickness(8, rail.Children.Count == 0 ? 0 : 12, 0, 4),
                });
            }
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("22,*,Auto") };
            line.Children.Add(new TextBlock { Text = k.Glyph, Foreground = new SolidColorBrush(Color.Parse("#C8C864")), VerticalAlignment = VerticalAlignment.Center });
            var title = new TextBlock { Text = k.Title, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(title, 1);
            line.Children.Add(title);
            var count = new TextBlock { FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#7A7A7A")), VerticalAlignment = VerticalAlignment.Center };
            count.Bind(TextBlock.TextProperty, new global::Avalonia.Data.Binding(nameof(LibraryKindItem.CountText)) { Source = k });
            Grid.SetColumn(count, 2);
            line.Children.Add(count);
            var item = new Border { Classes = { "railItem" }, Child = line, Cursor = new Cursor(StandardCursorType.Hand) };
            item.Classes.Set("sel", k.IsSelected);
            k.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LibraryKindItem.IsSelected)) item.Classes.Set("sel", k.IsSelected); };
            var captured = k;
            item.PointerPressed += (_, _) => { _vm.Search = ""; _vm.SelectedKind = captured; };
            rail.Children.Add(item);
        }
    }

    // ── Cards ───────────────────────────────────────────────────────────────

    private void OnCardPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_vm == null || (sender as Control)?.Tag is not LibraryItem item) return;
        if (e.Source is Button) return;   // the star
        var mods = e.KeyModifiers;
        _vm.Click(item, mods.HasFlag(KeyModifiers.Control), mods.HasFlag(KeyModifiers.Shift));
        DisarmDelete();
    }

    private void OnCardDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm != null && (sender as Control)?.Tag is LibraryItem item) _vm.Primary(item);
    }

    // ── List (#2513) ────────────────────────────────────────────────────────

    private void OnVm(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryViewModel.HasGroups)) ShowOrder();   // the last one of a new order
    }

    private void ShowOrder()
    {
        if (_vm == null) return;
        var table = this.FindControl<ListTable>("ListList")!;
        table.ShowOrder(_vm.SortKey, _vm.SortDescending);
        table.Use(LibraryViewModel.ByKind, _vm.ShowsEveryKind);
        table.Use(LibraryViewModel.ByGroup, _vm.HasGroups);
    }

    private void OnRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is not Visual v || v.FindAncestorOfType<Button>(includeSelf: true) != null) return;   // the star, a title
        if (v.FindAncestorOfType<TableViewRow>(includeSelf: true)?.DataContext is LibraryItem item) _vm?.Primary(item);
    }

    private void OnRowKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.Source is Button || _vm?.Selected == null) return;
        _vm.Primary();
        e.Handled = true;
    }

    private void OnStar(object? sender, RoutedEventArgs e)
    {
        if (_vm != null && (sender as Control)?.Tag is LibraryItem item) _vm.ToggleFavourite(item);
        e.Handled = true;
    }

    // ── Toolbar / detail actions ────────────────────────────────────────────

    private void OnGrid(object? s, RoutedEventArgs e) { if (_vm != null) _vm.Layout = LibraryLayout.Grid; }
    private void OnList(object? s, RoutedEventArgs e)
    {
        if (_vm == null) return;
        _vm.Layout = _vm.Layout == LibraryLayout.List && _vm.SelectedKind != null && LibraryViewModel.DefaultLayout(_vm.SelectedKind.Kind) == LibraryLayout.Code
            ? LibraryLayout.Code : LibraryLayout.List;
    }
    private void OnPopOut(object? s, RoutedEventArgs e) => _vm?.PopOut();
    private void OnImport(object? s, RoutedEventArgs e) => _vm?.Import();
    private void OnImportJson(object? s, RoutedEventArgs e) => _vm?.ImportJson();
    private void OnBackUp(object? s, RoutedEventArgs e) => _vm?.BackUp();
    private void OnExportKind(object? s, RoutedEventArgs e) => _vm?.ExportKind();
    private void OnExportAll(object? s, RoutedEventArgs e) => _vm?.ExportEverything();
    private void OnExportSelected(object? s, RoutedEventArgs e) => _vm?.ExportChosen();
    private void OnFavourite(object? s, RoutedEventArgs e) => _vm?.ToggleFavourite();
    private void OnPrimary(object? s, RoutedEventArgs e) => _vm?.Primary();
    private void OnOpen(object? s, RoutedEventArgs e) => _vm?.OpenInEditor();
    private void OnDuplicate(object? s, RoutedEventArgs e) => _vm?.Duplicate();
    private void OnUndo(object? s, RoutedEventArgs e) => _vm?.Undo();

    // Delete asks once: the first click arms the button, the second deletes (and Undo is offered).
    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (_vm == null || sender is not Button b) return;
        if (!ReferenceEquals(_armedDelete, b))
        {
            DisarmDelete();
            _armedDelete = b;
            b.Tag = b.Content;
            int n = Math.Max(1, _vm.SelectionCount);
            b.Content = n > 1 ? $"Delete {n}? Click again" : "Click again to delete";
            b.Foreground = new SolidColorBrush(Color.Parse("#FFCC00"));
            return;
        }
        DisarmDelete();
        _vm.DeleteChosen();
    }

    private void DisarmDelete()
    {
        if (_armedDelete == null) return;
        _armedDelete.Content = _armedDelete.Tag;
        _armedDelete.ClearValue(Button.ForegroundProperty);
        _armedDelete = null;
    }

    // ── Rename ──────────────────────────────────────────────────────────────

    private void OnRenameStart(object? s, RoutedEventArgs e)
    {
        if (_vm?.Selected == null) return;
        var box = this.FindControl<TextBox>("RenameBox")!;
        this.FindControl<TextBlock>("DetailName")!.IsVisible = false;
        box.Text = _vm.Selected.Name;
        box.IsVisible = true;
        box.Focus();
        box.SelectAll();
    }

    private void FinishRename(bool commit)
    {
        var box = this.FindControl<TextBox>("RenameBox")!;
        if (!box.IsVisible) return;
        box.IsVisible = false;
        this.FindControl<TextBlock>("DetailName")!.IsVisible = true;
        if (commit && _vm?.Selected != null && !string.Equals(box.Text?.Trim(), _vm.Selected.Name, StringComparison.Ordinal))
            _vm.Rename(box.Text ?? "");
    }

    // ── Drag and drop import ────────────────────────────────────────────────

    private static List<string> Zips(DragEventArgs e)
    {
        var list = new List<string>();
        var files = e.DataTransfer?.TryGetFiles();
        if (files == null) return list;
        foreach (var f in files)
        {
            string? p = f.TryGetLocalPath();
            if (!string.IsNullOrEmpty(p) && p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) list.Add(p);
        }
        return list;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = Zips(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        var zips = Zips(e);
        if (zips.Count > 0) BundlesDropped?.Invoke(zips.ToArray());
    }
}
