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
    private ScrollViewer? _hostScroll;
    private IDisposable? _viewportSub;
    private CommandBuilderViewModel? _vm;

    public CommandSectionView()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<Control>("GroupsPart")!.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) Dispatcher.UIThread.Post(FitHeight, DispatcherPriority.Loaded); };
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => Rewire();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _hostScroll = this.FindAncestorOfType<ScrollViewer>();
        _viewportSub?.Dispose();
        _viewportSub = _hostScroll?.GetObservable(ScrollViewer.ViewportProperty).Subscribe(_ => FitHeight());
        FitHeight();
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
    }

    // The styles decide (#2460); the groups have a column of their own only in the wide layout.
    private bool IsWide => this.FindControl<Control>("GroupsPart")!.IsVisible;

    // Wide: fill the host's visible height so each column scrolls by itself.
    private void FitHeight()
    {
        if (!IsWide || _hostScroll == null) { Height = double.NaN; return; }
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
        var list = this.FindControl<ItemsControl>(IsWide ? "WideList" : "CompactList");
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
