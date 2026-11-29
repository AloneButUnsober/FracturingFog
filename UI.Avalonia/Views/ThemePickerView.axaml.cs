// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2058 Color Theme gallery content; state in <see cref="ThemeGalleryViewModel"/>.</summary>
public sealed partial class ThemePickerView : UserControl
{
    private const double CardStride = 262; // card width 252 + 10 margin (#2112 board 3: three columns)

    public ThemePickerView()
    {
        AvaloniaXamlLoader.Load(this);
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        // Escape's KeyDown is swallowed by Avalonia 12 — handle it on KeyUp.
        AddHandler(KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
    }

    private ThemeGalleryViewModel? Vm => DataContext as ThemeGalleryViewModel;

    /// <summary>Attach to a button: opening reloads + resets, closing reverts a
    /// preview unless a theme was applied.</summary>
    public static void Attach(Button button, Func<ThemeGalleryViewModel?> vm)
    {
        var view = new ThemePickerView();
        var flyout = PickerFlyoutHost.CreateScaled(view, button, PlacementMode.BottomEdgeAlignedLeft);
        ThemeGalleryViewModel? hooked = null;
        void Close() => flyout.Hide();
        flyout.Opening += (_, _) =>
        {
            var model = vm();
            if (!ReferenceEquals(hooked, model))
            {
                if (hooked != null) hooked.CloseRequested -= Close;
                hooked = model;
                if (hooked != null) hooked.CloseRequested += Close;
            }
            view.DataContext = model;
            model?.Open();
        };
        flyout.Opened += (_, _) => view.FocusSearch();
        flyout.Closed += (_, _) => hooked?.Closed();
        button.Flyout = flyout;
    }

    public void FocusSearch()
    {
        var box = this.FindControl<TextBox>("SearchBox");
        Dispatcher.UIThread.Post(() =>
        {
            box?.Focus();
            box?.SelectAll();
            ScrollHighlightIntoView();
        }, DispatcherPriority.Background);
    }

    private int Columns
    {
        get
        {
            var sc = this.FindControl<ScrollViewer>("CardScroller");
            double w = sc?.Viewport.Width ?? 0;
            return Math.Max(1, (int)(w / CardStride));
        }
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        var vm = Vm;
        if (vm == null) return;
        if (e.Source is Visual v && v.FindAncestorOfType<ListBox>(includeSelf: true)?.Name == "RailList") return;
        bool inSearch = e.Source is TextBox;
        switch (e.Key)
        {
            case Key.Right when !inSearch: vm.MoveHighlight(+1, 0, Columns); break;
            case Key.Left when !inSearch: vm.MoveHighlight(-1, 0, Columns); break;
            case Key.Down: vm.MoveHighlight(0, +1, Columns); break;
            case Key.Up: vm.MoveHighlight(0, -1, Columns); break;
            case Key.Enter: vm.ApplyHighlighted(); break;
            case Key.F when (e.KeyModifiers & KeyModifiers.Control) != 0: vm.ToggleFavouriteHighlighted(); break;
            case Key.D1 or Key.NumPad1 when !inSearch: vm.SelectVariant(0); break;
            case Key.D2 or Key.NumPad2 when !inSearch: vm.SelectVariant(1); break;
            case Key.D3 or Key.NumPad3 when !inSearch: vm.SelectVariant(2); break;
            case Key.D4 or Key.NumPad4 when !inSearch: vm.SelectVariant(3); break;
            default: return;
        }
        e.Handled = true;
        ScrollHighlightIntoView();
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || Vm == null) return;
        Vm.Escape();
        e.Handled = true;
    }

    private void ScrollHighlightIntoView()
    {
        var host = this.FindControl<ItemsControl>("CardsHost");
        if (host == null || Vm?.Highlighted is not { } card) return;
        int idx = Vm.Cards.IndexOf(card);
        if (idx >= 0 && host.ContainerFromIndex(idx) is Control c) c.BringIntoView();
    }

    private void OnCardPointerEntered(object? sender, PointerEventArgs e)
    {
        if (sender is Control { DataContext: ThemeCardViewModel card } && Vm is { } vm)
        {
            vm.Highlighted = card;
            vm.Hover(card.Selected.ThemeName);
        }
    }

    private void OnVariantPointerEntered(object? sender, PointerEventArgs e)
    {
        if (sender is Control { DataContext: ThemeVariantChipViewModel chip } && Vm is { } vm)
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
