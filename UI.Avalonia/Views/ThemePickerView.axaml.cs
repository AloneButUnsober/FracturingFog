// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.ComponentModel;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2058 Color Theme gallery content; state in <see cref="ThemeGalleryViewModel"/>.</summary>
public sealed partial class ThemePickerView : UserControl, IPickerView
{
    private Point _pointer;
    private readonly ItemsControl _rows;
    private readonly CardPanel _ruler;
    private ThemeGalleryViewModel? _shown;
    private bool _byKey;   // the highlight was moved by a key, and the pointer has rested since

    public ThemePickerView()
    {
        AvaloniaXamlLoader.Load(this);
        _rows = this.FindControl<ItemsControl>("CardsHost")!;
        _ruler = this.FindControl<CardPanel>("Ruler")!;
        _ruler.ColumnsChanged += () => Dispatcher.UIThread.Post(FillRows, DispatcherPriority.Render);
        DataContextChanged += (_, _) =>
        {
            if (_shown != null) _shown.PropertyChanged -= OnModel;
            _shown = Vm;
            if (_shown != null) _shown.PropertyChanged += OnModel;
            FillRows();
        };
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, (_, e) => Rests(e), RoutingStrategies.Tunnel);
        // Typing, and a click into the search text, give the keys back to the search box.
        AddHandler(TextInputEvent, (_, _) => _onCards = false, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, e) => { if ((e.Source as Visual)?.FindAncestorOfType<TextBox>(includeSelf: true) != null) _onCards = false; }, RoutingStrategies.Tunnel);
    }

    private ThemeGalleryViewModel? Vm => DataContext as ThemeGalleryViewModel;

    private bool _onCards;   // the arrow keys and digits belong to the cards, also while the search box has the keyboard

    public void FocusSearch()
    {
        _onCards = false;
        var box = this.FindControl<TextBox>("SearchBox");
        Dispatcher.UIThread.Post(() =>
        {
            box?.Focus();
            box?.SelectAll();
            ScrollHighlightIntoView();
        }, DispatcherPriority.Background);
    }

    private int Columns => _ruler.Columns;

    // ResultCount: the cards are others.
    private void OnModel(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ThemeGalleryViewModel.ResultCount)) FillRows();
    }

    private void FillRows() => _rows.ItemsSource = Vm?.Cards.Chunk(Columns).Select(c => new ThemeCardRow(c)).ToList();

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        var vm = Vm;
        if (vm == null) return;
        if (e.Source is Visual v && v.FindAncestorOfType<ListBox>(includeSelf: true)?.Name == "RailList") return;
        // In the search box: Left / Right go to the cards while nothing is typed, after Up / Down, and from the end of
        // the text to the right; the digits after an arrow key only, so that "3D" can be typed (#2482).
        var box = e.Source as TextBox;
        if (box == null) _onCards = true;
        else if (e.Key is Key.Back or Key.Delete or Key.Home or Key.End) _onCards = false;
        bool toBox = e.KeyModifiers != KeyModifiers.None;
        bool empty = string.IsNullOrEmpty(box?.Text);
        bool atEnd = box != null && box.SelectionStart == box.SelectionEnd && box.CaretIndex >= (box.Text?.Length ?? 0);
        bool digits = box == null || _onCards && !toBox;
        switch (e.Key)
        {
            case Key.Right when box == null || !toBox && (_onCards || empty || atEnd): vm.MoveHighlight(+1, 0, Columns); break;
            case Key.Left when box == null || !toBox && (_onCards || empty): vm.MoveHighlight(-1, 0, Columns); break;
            case Key.Down: vm.MoveHighlight(0, +1, Columns); break;
            case Key.Up: vm.MoveHighlight(0, -1, Columns); break;
            case Key.Enter: vm.ApplyHighlighted(); break;
            case Key.F when (e.KeyModifiers & KeyModifiers.Control) != 0: vm.ToggleFavouriteHighlighted(); break;
            case Key.D1 or Key.NumPad1 when digits: vm.SelectVariant(0); break;
            case Key.D2 or Key.NumPad2 when digits: vm.SelectVariant(1); break;
            case Key.D3 or Key.NumPad3 when digits: vm.SelectVariant(2); break;
            case Key.D4 or Key.NumPad4 when digits: vm.SelectVariant(3); break;
            default: return;
        }
        e.Handled = true;
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down) _onCards = true;
        _byKey = true;
        ScrollHighlightIntoView();
    }

    /// <inheritdoc/>
    public bool ClearSearch()
    {
        if (Vm is not { } vm || string.IsNullOrEmpty(vm.Search)) return false;
        vm.Search = "";
        return true;
    }

    // A card that the arrow keys scroll under a resting pointer is entered as well; that is not hovering.
    private bool Rests(PointerEventArgs e)
    {
        var at = e.GetPosition(this);
        if (_byKey && at == _pointer) return true;
        _byKey = false;
        _pointer = at;
        return false;
    }

    private void ScrollHighlightIntoView()
    {
        if (Vm?.Highlighted is not { } card) return;
        int idx = Vm.Cards.IndexOf(card);
        if (idx >= 0) _rows.ScrollIntoView(idx / Columns);
    }

    private void OnCardPointerEntered(object? sender, PointerEventArgs e)
    {
        if (!Rests(e) && sender is Control { DataContext: ThemeCardViewModel card } && Vm is { } vm)
        {
            vm.Highlighted = card;
            vm.Hover(card.Selected.ThemeName);
        }
    }

    private void OnVariantPointerEntered(object? sender, PointerEventArgs e)
    {
        if (!Rests(e) && sender is Control { DataContext: ThemeVariantChipViewModel chip } && Vm is { } vm)
        {
            chip.Card.Select(chip);
            vm.Hover(chip.ThemeName);
        }
    }

    // Card click applies its selected variant — unless the click was on a
    // button inside the card (★ or a variant chip handles itself).
    private void OnCardTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual v && v.FindAncestorOfType<Button>(includeSelf: true) != null) return;
        if (e.Source is Visual v2 && v2.FindAncestorOfType<ToggleButton>(includeSelf: true) != null) return;
        if (sender is Control { DataContext: ThemeCardViewModel card } && Vm is { } vm)
        {
            vm.Apply(card.Selected.ThemeName);
            e.Handled = true;
        }
    }
}
