// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2068: the Color Theme Editor's gradient bar (board 12 / 13). Draws the
// theme's colour strip (ColorThemeEditorViewModel.GradientStrip) with a stop
// handle under each colour stop and, behind it, a histogram of where the
// current view's pixels land along the gradient (GradientHistogram).
//
//   click a handle      select the stop
//   drag a handle       move it (Position)
//   double-click bar    add a stop there, in the colour the gradient has there
//   Delete / Backspace  remove the selected stop (two always stay)
//   ← / →               nudge the selected stop by 0.01 (Shift: 0.001)

using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Gradient bar with draggable stops and a pixel histogram (#2068).</summary>
public sealed class GradientBar : Control
{
    public static readonly StyledProperty<ColorThemeEditorViewModel?> SourceProperty =
        AvaloniaProperty.Register<GradientBar, ColorThemeEditorViewModel?>(nameof(Source));

    public static readonly StyledProperty<double[]?> HistogramProperty =
        AvaloniaProperty.Register<GradientBar, double[]?>(nameof(Histogram));

    public static readonly StyledProperty<bool> ShowHistogramProperty =
        AvaloniaProperty.Register<GradientBar, bool>(nameof(ShowHistogram), true);

    public static readonly StyledProperty<double> HistogramHeightProperty =
        AvaloniaProperty.Register<GradientBar, double>(nameof(HistogramHeight), 34);

    /// <summary>The editor whose stops are shown.</summary>
    public ColorThemeEditorViewModel? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    /// <summary>Bins 0 → 1 (largest = 1); null hides the histogram.</summary>
    public double[]? Histogram { get => GetValue(HistogramProperty); set => SetValue(HistogramProperty, value); }

    public bool ShowHistogram { get => GetValue(ShowHistogramProperty); set => SetValue(ShowHistogramProperty, value); }

    public double HistogramHeight { get => GetValue(HistogramHeightProperty); set => SetValue(HistogramHeightProperty, value); }

    private const double Inset = 8;        // room for the end handles
    private const double BarHeight = 40;
    private const double HandleH = 16;
    private const double HandleW = 12;

    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IBrush HistBrush = new SolidColorBrush(Color.Parse("#6A6A3A"));
    private static readonly IPen Outline = new Pen(new SolidColorBrush(Color.Parse("#3A3A3A")), 1);
    private static readonly IPen HandlePen = new Pen(new SolidColorBrush(Color.Parse("#C8C8C8")), 1.2);
    private static readonly IPen SelPen = new Pen(Yellow, 2.2);

    private ColorThemeEditorViewModel? _hooked;
    private WriteableBitmap? _stripBmp;
    private ColorStopRowVm? _drag;
    private bool _dragMoved;

    public GradientBar()
    {
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        ClipToBounds = false;
    }

    private double HistH => ShowHistogram && Histogram != null ? HistogramHeight : 0;
    private Rect BarRect => new(Inset, HistH + 2, Math.Max(1, Bounds.Width - 2 * Inset), BarHeight);

    protected override Size MeasureOverride(Size availableSize)
        => new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, HistH + 2 + BarHeight + HandleH + 4);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty) Hook(Source);
        if (change.Property == HistogramProperty || change.Property == ShowHistogramProperty || change.Property == HistogramHeightProperty)
        {
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    private void Hook(ColorThemeEditorViewModel? vm)
    {
        if (_hooked != null)
        {
            _hooked.PropertyChanged -= OnVmChanged;
            _hooked.Stops.CollectionChanged -= OnStopsChanged;
            foreach (var s in _hooked.Stops) s.PropertyChanged -= OnStopChanged;
        }
        _hooked = vm;
        if (vm != null)
        {
            vm.PropertyChanged += OnVmChanged;
            vm.Stops.CollectionChanged += OnStopsChanged;
            foreach (var s in vm.Stops) s.PropertyChanged += OnStopChanged;
        }
        RebuildStrip();
    }

    private void OnStopsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null) foreach (ColorStopRowVm s in e.OldItems) s.PropertyChanged -= OnStopChanged;
        if (e.NewItems != null) foreach (ColorStopRowVm s in e.NewItems) s.PropertyChanged += OnStopChanged;
        if (e.Action == NotifyCollectionChangedAction.Reset && _hooked != null)
            foreach (var s in _hooked.Stops) { s.PropertyChanged -= OnStopChanged; s.PropertyChanged += OnStopChanged; }
        InvalidateVisual();
    }

    private void OnStopChanged(object? sender, PropertyChangedEventArgs e) => InvalidateVisual();

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ColorThemeEditorViewModel.GradientStrip)) RebuildStrip();
        else if (e.PropertyName == nameof(ColorThemeEditorViewModel.SelectedStop)) InvalidateVisual();
    }

    private void RebuildStrip()
    {
        var strip = _hooked?.GradientStrip;
        if (strip == null || strip.Length < 2) { _stripBmp = null; InvalidateVisual(); return; }
        if (_stripBmp == null || _stripBmp.PixelSize.Width != strip.Length)
            _stripBmp = new WriteableBitmap(new PixelSize(strip.Length, 1), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var fb = _stripBmp.Lock())
        {
            var bytes = new byte[strip.Length * 4];
            Buffer.BlockCopy(strip, 0, bytes, 0, bytes.Length);
            System.Runtime.InteropServices.Marshal.Copy(bytes, 0, fb.Address, bytes.Length);
        }
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var bar = BarRect;

        // Histogram behind / above the bar.
        var hist = ShowHistogram ? Histogram : null;
        if (hist is { Length: > 0 } && HistH > 0)
        {
            double bw = bar.Width / hist.Length;
            for (int i = 0; i < hist.Length; i++)
            {
                double h = Math.Max(0, hist[i]) * (HistH - 2);
                if (h < 0.5) continue;
                ctx.FillRectangle(HistBrush, new Rect(bar.X + i * bw + 0.5, HistH - h, Math.Max(1, bw - 1), h));
            }
        }

        // Strip.
        if (_stripBmp != null)
        {
            using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.LowQuality }))
                ctx.DrawImage(_stripBmp, new Rect(0, 0, _stripBmp.PixelSize.Width, 1), bar);
        }
        else ctx.FillRectangle(new SolidColorBrush(Color.Parse("#202020")), bar);
        ctx.DrawRectangle(null, Outline, bar);

        // Handles.
        var vm = _hooked;
        if (vm == null) return;
        foreach (var s in vm.Stops.OrderBy(s => s.Position))
        {
            double x = bar.X + Math.Clamp(s.Position, 0, 1) * bar.Width;
            bool sel = ReferenceEquals(s, vm.SelectedStop);
            var top = bar.Bottom + 2;
            var geo = HandleGeometry(x, top);
            ctx.DrawGeometry(new SolidColorBrush(Color.FromRgb(s.R, s.G, s.B)), sel ? SelPen : HandlePen, geo);
            if (sel) ctx.DrawLine(new Pen(Yellow, 1), new Point(x, bar.Y), new Point(x, bar.Bottom));
        }
    }

    private static Geometry HandleGeometry(double x, double top)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(x, top), true);
            c.LineTo(new Point(x + HandleW / 2, top + 4));
            c.LineTo(new Point(x + HandleW / 2, top + HandleH));
            c.LineTo(new Point(x - HandleW / 2, top + HandleH));
            c.LineTo(new Point(x - HandleW / 2, top + 4));
            c.EndFigure(true);
        }
        return g;
    }

    /// <summary>Gradient position (0–1) under a control-space x.</summary>
    public double PositionAt(double x)
    {
        var bar = BarRect;
        return Math.Clamp((x - bar.X) / bar.Width, 0, 1);
    }

    private ColorStopRowVm? HitHandle(Point p)
    {
        var vm = _hooked;
        if (vm == null) return null;
        var bar = BarRect;
        // Handles first (below the bar), then the bar itself near a stop.
        ColorStopRowVm? best = null;
        double bestDx = double.MaxValue;
        foreach (var s in vm.Stops)
        {
            double x = bar.X + Math.Clamp(s.Position, 0, 1) * bar.Width;
            double dx = Math.Abs(p.X - x);
            bool inHandle = p.Y >= bar.Bottom && p.Y <= bar.Bottom + HandleH + 4 && dx <= HandleW / 2 + 2;
            if (inHandle && dx < bestDx) { best = s; bestDx = dx; }
        }
        return best;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var vm = _hooked;
        if (vm == null) return;
        var p = e.GetPosition(this);
        if (e.ClickCount >= 2)
        {
            if (BarRect.Inflate(new Thickness(0, 2)).Contains(p)) { vm.AddStopAt(PositionAt(p.X)); e.Handled = true; }
            return;
        }
        var hit = HitHandle(p);
        if (hit == null) return;
        vm.SelectRow(hit);
        _drag = hit;
        _dragMoved = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag == null) return;
        var pos = PositionAt(e.GetPosition(this).X);
        if (Math.Abs(pos - _drag.Position) < 1e-4) return;
        _drag.Position = (float)Math.Round(pos, 3);
        _dragMoved = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag != null) e.Pointer.Capture(null);
        _drag = null;
        if (_dragMoved) _hooked?.RefreshStopLabel();
        _dragMoved = false;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var vm = _hooked;
        if (vm == null) return;
        switch (e.Key)
        {
            case Key.Delete:
            case Key.Back:
                if (vm.RemoveSelectedStop()) e.Handled = true;
                break;
            case Key.Left:
            case Key.Right:
                if (vm.SelectedStop is { } s)
                {
                    double d = (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0.001 : 0.01) * (e.Key == Key.Left ? -1 : 1);
                    s.Position = (float)Math.Clamp(Math.Round(s.Position + d, 3), 0, 1);
                    vm.RefreshStopLabel();
                    e.Handled = true;
                }
                break;
        }
    }
}
