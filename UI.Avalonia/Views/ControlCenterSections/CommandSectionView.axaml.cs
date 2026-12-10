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

namespace FracturingFog.UI.Avalonia.Views.ControlCenterSections;

/// <summary>
/// #2086 — the Command panel (board 31). At <see cref="WideFrom"/> px and wider the
/// parts sit in three columns (Groups | Flags | Command) filling the host's
/// viewport, each scrolling on its own; narrower (the docked Control Center) they
/// stack in one column and the groups fold. Ctrl+F focuses the flag search; a
/// jump from a command token or a group scrolls its row into view.
/// </summary>
public partial class CommandSectionView : UserControl
{
    /// <summary>Width from which the three-column layout is used.</summary>
    public const double WideFrom = 980;

    private bool? _wide;
    private ScrollViewer? _hostScroll;
    private IDisposable? _viewportSub;
    private CommandBuilderViewModel? _vm;

    public CommandSectionView()
    {
        AvaloniaXamlLoader.Load(this);
        SizeChanged += (_, e) => Arrange(e.NewSize.Width);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => Rewire();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _hostScroll = this.FindAncestorOfType<ScrollViewer>();
        _viewportSub?.Dispose();
        _viewportSub = _hostScroll?.GetObservable(ScrollViewer.ViewportProperty).Subscribe(_ => FitHeight());
        Arrange(Bounds.Width);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _viewportSub?.Dispose();
        _viewportSub = null;
        _hostScroll = null;
    }

    private void Rewire()
    {
        if (_vm != null) _vm.JumpRequested -= OnJump;
        _vm = (DataContext as ControlCenterViewModel)?.CommandBuilder;
        if (_vm != null) _vm.JumpRequested += OnJump;
        _wide = null;
        Arrange(Bounds.Width);
    }

    private void Arrange(double width)
    {
        if (width <= 0 || _vm == null) return;
        bool wide = width >= WideFrom;
        if (_wide == wide) { FitHeight(); return; }
        _wide = wide;

        var root = this.FindControl<Grid>("Root")!;
        var groups = this.FindControl<Control>("GroupsPart")!;
        var flags = this.FindControl<Control>("FlagsPart")!;
        var command = this.FindControl<Control>("CommandPart")!;
        var footer = this.FindControl<Control>("FooterPart")!;
        var wideList = this.FindControl<ItemsControl>("WideList")!;
        var compactList = this.FindControl<ItemsControl>("CompactList")!;

        root.ColumnDefinitions = wide ? new ColumnDefinitions("220,*,420") : new ColumnDefinitions("*");
        root.RowDefinitions = wide ? new RowDefinitions("Auto,*,Auto") : new RowDefinitions("Auto,Auto,Auto,Auto");
        groups.IsVisible = wide;
        Place(flags, wide ? 1 : 2, wide ? 1 : 0);
        Place(command, 1, wide ? 2 : 0);
        Place(footer, wide ? 2 : 3, 0);
        Grid.SetColumnSpan(footer, wide ? 3 : 1);
        command.Margin = wide ? default : new Thickness(0, 0, 0, 12);
        ((Border)command).BorderThickness = wide ? new Thickness(1, 0, 0, 0) : new Thickness(0);
        ((Border)command).Padding = wide ? new Thickness(12, 0, 0, 0) : new Thickness(0);
        flags.Margin = wide ? new Thickness(12, 0, 12, 0) : default;
        this.FindControl<Control>("CompactFilter")!.IsVisible = !wide;
        this.FindControl<Control>("FullSizeButton")!.IsVisible = !wide;

        // Only the active list builds its rows.
        wideList.ItemsSource = wide ? _vm.FlagItems : null;
        compactList.ItemsSource = wide ? null : _vm.FlagItems;
        FitHeight();
    }

    private static void Place(Control c, int row, int col)
    {
        Grid.SetRow(c, row);
        Grid.SetColumn(c, col);
        Grid.SetColumnSpan(c, 1);
    }

    // Wide: fill the host's visible height so each column scrolls by itself.
    private void FitHeight()
    {
        if (_wide != true || _hostScroll == null) { Height = double.NaN; return; }
        double h = _hostScroll.Viewport.Height - Margin.Top - Margin.Bottom;
        Height = Math.Max(480, h);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            var box = this.FindControl<TextBox>("SearchBox");
            box?.Focus();
            box?.SelectAll();
            e.Handled = true;
        }
    }

    private void OnJump(object? sender, object item)
    {
        var list = this.FindControl<ItemsControl>(_wide == true ? "WideList" : "CompactList");
        if (list == null) return;
        // After the filter / fold change has laid out.
        Dispatcher.UIThread.Post(() =>
        {
            if (list.ContainerFromItem(item) is Control c) c.BringIntoView();
            if (item is CommandFlagRowViewModel && list.ContainerFromItem(item) is Control rc)
                rc.FindDescendantOfType<TextBox>()?.Focus();
        }, DispatcherPriority.Background);
    }
}
