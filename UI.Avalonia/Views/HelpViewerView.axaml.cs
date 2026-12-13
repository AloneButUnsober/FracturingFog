// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// The Help Centre's content pane (#2092): renders a page, scrolls to the
/// requested section and flashes it, scales the text (A− / A+), and reports
/// the section at the top of the view so "On this page" can follow along.
/// <see cref="HelpCentreView"/> hosts it; history keys live there.
/// </summary>
public sealed partial class HelpViewerView : UserControl
{
    // Requested-section flash: the user is red/green colour-blind, so the
    // highlight is the app's yellow family, never red or green.
    private static readonly IBrush FlashBrush = new SolidColorBrush(Color.Parse("#4A4410"));

    private HelpViewerViewModel? _hooked;
    private readonly ScrollViewer? _scroller;
    private readonly LayoutTransformControl? _zoom;
    private Control? _flashed;
    private IBrush? _flashedOriginal;
    private DispatcherTimer? _flashTimer;
    private string? _lastActive;
    // A requested scroll is in flight: don't let the scroll it causes
    // overwrite the section it was asked to show.
    private bool _scrollingTo;

    public HelpViewerView()
    {
        AvaloniaXamlLoader.Load(this);
        _scroller = this.FindControl<ScrollViewer>("Scroller");
        _zoom = this.FindControl<LayoutTransformControl>("Zoom");
        if (_scroller != null) _scroller.ScrollChanged += (_, _) => ReportActiveSection();
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += (_, _) => ConsumePending();
    }

    /// <summary>Section (anchor slug) at the top of the view; null at the very top.</summary>
    public event Action<string?>? ActiveSectionChanged;

    /// <summary>Scales the page text (1 = normal).</summary>
    public void SetTextScale(double scale)
    {
        if (_zoom != null) _zoom.LayoutTransform = new ScaleTransform(scale, scale);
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

    // A TOC / cross-doc link or a help request resolved to a heading: put it
    // at the top of the viewport and flash it briefly. Posted to the
    // dispatcher so a freshly-loaded doc has completed layout first.
    private void OnScrollToRequested(HelpViewerViewModel.ScrollRequest req)
    {
        if (VisualRoot == null) return; // ConsumePending runs once attached.
        if (_hooked != null && ReferenceEquals(_hooked.PendingScroll, req)) _hooked.PendingScroll = null;
        _scrollingTo = true;
        Dispatcher.UIThread.Post(() =>
        {
            var target = req.Target;
            if (_scroller?.Content is Visual content && target.TranslatePoint(new Point(0, 0), content) is Point p)
                _scroller.Offset = new Vector(_scroller.Offset.X, Math.Max(0, p.Y - 6));
            else
                target.BringIntoView();
            if (req.Highlight) Flash(target);
            Dispatcher.UIThread.Post(() =>
            {
                _scrollingTo = false;
                string? slug = req.Highlight && target.Tag is string s ? s : null;
                // The last sections of a page can't reach the top: name the one asked for.
                if (slug != null) Report(slug); else ReportActiveSection();
            }, DispatcherPriority.Background);
        }, DispatcherPriority.Background);
    }

    // The last heading at or above the top edge of the view is the section
    // being read.
    private void ReportActiveSection()
    {
        if (_scrollingTo || _hooked == null || _scroller?.Content is not Visual content) return;
        double top = _scroller.Offset.Y + 12;
        string? active = null;
        foreach (var (slug, ctl) in _hooked.AnchorControls)
        {
            if (ctl.TranslatePoint(new Point(0, 0), content) is not Point p) continue;
            if (p.Y > top) break;
            active = slug;
        }
        Report(active);
    }

    private void Report(string? slug)
    {
        if (slug == _lastActive) return;
        _lastActive = slug;
        ActiveSectionChanged?.Invoke(slug);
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
