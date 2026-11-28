// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// Markdown-backed contextual Help viewer. Hybrid-shell: a UserControl hosted
/// modeless by <see cref="HelpViewerLauncher"/>, which owns the window chrome
/// and wires the VM's <c>CloseRequested</c> to the host window's close.
/// </summary>
public sealed partial class HelpViewerView : UserControl
{
    // Requested-section flash: the user is red/green colour-blind, so the
    // highlight is the app's yellow family, never red or green.
    private static readonly IBrush FlashBrush = new SolidColorBrush(Color.Parse("#4A4410"));

    private HelpViewerViewModel? _hooked;
    private ScrollViewer? _scroller;
    private Control? _flashed;
    private IBrush? _flashedOriginal;
    private DispatcherTimer? _flashTimer;

    public HelpViewerView()
    {
        AvaloniaXamlLoader.Load(this);
        _scroller = this.FindControl<ScrollViewer>("Scroller");
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += (_, _) => ConsumePending();
        AddHandler(KeyUpEvent, OnKeyUp, handledEventsToo: false);
        AddHandler(PointerReleasedEvent, OnPointerReleased, handledEventsToo: true);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_hooked != null) _hooked.ScrollToRequested -= OnScrollToRequested;
        _hooked = DataContext as HelpViewerViewModel;
        if (_hooked != null) _hooked.ScrollToRequested += OnScrollToRequested;
        ConsumePending();
    }

    private void ConsumePending()
    {
        if (_hooked?.PendingScroll is { } req && VisualRoot != null)
            OnScrollToRequested(req);
    }

    // Alt+Left / Alt+Right and the mouse's back / forward buttons walk history.
    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (_hooked == null || (e.KeyModifiers & KeyModifiers.Alt) == 0) return;
        if (e.Key == Key.Left) { _hooked.BackCommand.Execute().Subscribe(); e.Handled = true; }
        else if (e.Key == Key.Right) { _hooked.ForwardCommand.Execute().Subscribe(); e.Handled = true; }
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_hooked == null) return;
        if (e.InitialPressMouseButton == MouseButton.XButton1) _hooked.BackCommand.Execute().Subscribe();
        else if (e.InitialPressMouseButton == MouseButton.XButton2) _hooked.ForwardCommand.Execute().Subscribe();
    }

    // A TOC / cross-doc link or a help request resolved to a heading: put it
    // at the top of the viewport and flash it briefly. Posted to the
    // dispatcher so a freshly-loaded doc has completed layout first.
    private void OnScrollToRequested(HelpViewerViewModel.ScrollRequest req)
    {
        if (VisualRoot == null) return; // ConsumePending runs once attached.
        if (_hooked != null && ReferenceEquals(_hooked.PendingScroll, req)) _hooked.PendingScroll = null;
        Dispatcher.UIThread.Post(() =>
        {
            var target = req.Target;
            if (_scroller?.Content is Visual content && target.TranslatePoint(new Point(0, 0), content) is Point p)
                _scroller.Offset = new Vector(0, Math.Max(0, p.Y - 6));
            else
                target.BringIntoView();
            if (req.Highlight) Flash(target);
        }, DispatcherPriority.Background);
    }

    private void Flash(Control target)
    {
        ClearFlash();
        if (target is not TextBlock tb) return;
        _flashed = tb;
        _flashedOriginal = tb.Background;
        tb.Background = FlashBrush;
        _flashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
        _flashTimer.Tick += (_, _) => ClearFlash();
        _flashTimer.Start();
    }

    private void ClearFlash()
    {
        _flashTimer?.Stop();
        _flashTimer = null;
        if (_flashed is TextBlock tb) tb.Background = _flashedOriginal;
        _flashed = null;
        _flashedOriginal = null;
    }
}
