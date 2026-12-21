// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2075: the Nebulabrot iteration bands drawn as three coloured ranges on one bar.
// An orbit that escapes after n steps lands in band 1 when n < Low, band 2 when
// n < Mid, band 3 otherwise up to High (BuddhaFamilyCalculator: R / G / B; Dual
// Buddhabrot's outcome Nebulabrot: its three channel colours). The bar is on a log
// scale spanning the three decades below High, so the default 500 / 5,000 / 50,000
// limits give three equal bands (counts below High / 1000 sit at the left end). The two
// dividers can be dragged to set Low and Mid; each band also carries its letter, so
// the colours are never the only cue.

using System;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Three iteration bands with draggable Low / Mid dividers (#2075).</summary>
public sealed class IterationBands : Control
{
    public static readonly StyledProperty<int> LowProperty =
        AvaloniaProperty.Register<IterationBands, int>(nameof(Low), 500, defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<int> MidProperty =
        AvaloniaProperty.Register<IterationBands, int>(nameof(Mid), 5000, defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<int> HighProperty =
        AvaloniaProperty.Register<IterationBands, int>(nameof(High), 50000);
    public static readonly StyledProperty<uint[]?> ColoursProperty =
        AvaloniaProperty.Register<IterationBands, uint[]?>(nameof(Colours));
    public static readonly StyledProperty<string[]?> LabelsProperty =
        AvaloniaProperty.Register<IterationBands, string[]?>(nameof(Labels));

    public int Low { get => GetValue(LowProperty); set => SetValue(LowProperty, value); }
    public int Mid { get => GetValue(MidProperty); set => SetValue(MidProperty, value); }
    public int High { get => GetValue(HighProperty); set => SetValue(HighProperty, value); }
    public uint[]? Colours { get => GetValue(ColoursProperty); set => SetValue(ColoursProperty, value); }
    public string[]? Labels { get => GetValue(LabelsProperty); set => SetValue(LabelsProperty, value); }

    static IterationBands() => AffectsRender<IterationBands>(LowProperty, MidProperty, HighProperty, ColoursProperty, LabelsProperty);

    public IterationBands()
    {
        Height = 46;
        MinWidth = 160;
        Cursor = new Cursor(StandardCursorType.SizeWestEast);
    }

    private const double BarTop = 2, BarHeight = 22, Pad = 6;

    // ── Mapping (log scale, High / 1000 .. High) ─────────────────────────────

    /// <summary>Decades the bar spans below High.</summary>
    public const double Decades = 3;

    /// <summary>Bar fraction (0 = High / 1000, 1 = <paramref name="high"/>) of iteration count n.</summary>
    public static double Fraction(int n, int high)
        => high <= 1 ? 0 : Math.Clamp(1 + Math.Log10(Math.Max(1, n) / (double)high) / Decades, 0, 1);

    /// <summary>Iteration count at bar fraction t, rounded to two significant figures
    /// (what a drag can sensibly pick on a log bar).</summary>
    public static int CountAt(double t, int high)
    {
        if (high <= 1) return 1;
        double n = high * Math.Pow(10, (Math.Clamp(t, 0, 1) - 1) * Decades);
        double mag = Math.Pow(10, Math.Floor(Math.Log10(n)) - 1);
        return (int)Math.Max(1, Math.Round(n / mag) * mag);
    }

    private double X(double t) => Pad + t * Math.Max(1, Bounds.Width - 2 * Pad);
    private double T(double x) => (x - Pad) / Math.Max(1, Bounds.Width - 2 * Pad);

    // ── Drawing ─────────────────────────────────────────────────────────────

    private static readonly IBrush Face = new SolidColorBrush(Color.Parse("#151515"));
    private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#111111"));
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9A9A9A"));
    private static readonly IPen Divider = new Pen(new SolidColorBrush(Color.Parse("#FFCC00")), 2);

    public override void Render(DrawingContext ctx)
    {
        var b = Bounds;
        ctx.FillRectangle(Face, new Rect(0, 0, b.Width, b.Height), 3);
        int high = Math.Max(2, High);
        double[] edges = { 0, Fraction(Low, high), Fraction(Math.Max(Low, Mid), high), 1 };
        var cols = Colours;
        var labels = Labels;
        for (int k = 0; k < 3; k++)
        {
            double x0 = X(edges[k]), x1 = X(edges[k + 1]);
            if (x1 <= x0) continue;
            uint c = cols is { Length: 3 } ? cols[k] : 0xFF808080u;
            var brush = new SolidColorBrush(Color.FromArgb(230, (byte)(c >> 16), (byte)(c >> 8), (byte)c));
            ctx.FillRectangle(brush, new Rect(x0, BarTop, x1 - x0, BarHeight));
            string? label = labels is { Length: 3 } ? labels[k] : null;
            if (label != null && x1 - x0 > 12)
            {
                var ft = Text(label, 11, Ink);
                ctx.DrawText(ft, new Point((x0 + x1 - ft.Width) / 2, BarTop + (BarHeight - ft.Height) / 2));
            }
        }
        foreach (double t in new[] { edges[1], edges[2] })
            ctx.DrawLine(Divider, new Point(X(t), BarTop - 1), new Point(X(t), BarTop + BarHeight + 1));
        Tick(ctx, edges[1], Low);
        Tick(ctx, edges[2], Mid);
        Tick(ctx, 1, high, rightAlign: true);
    }

    private void Tick(DrawingContext ctx, double t, int n, bool rightAlign = false)
    {
        var ft = Text(n.ToString("N0", CultureInfo.InvariantCulture), 10, Dim);
        ctx.DrawText(ft, new Point(TickLeft(X(t), ft.Width, Bounds.Width, rightAlign), BarTop + BarHeight + 3));
    }

    /// <summary>#2311 — left edge of a tick label at <paramref name="anchor"/>, kept inside the bar.
    /// Never throws: a label wider than the bar (the first render can be 0 wide) sits at the left edge.
    /// (Math.Clamp with the bar narrower than the label threw inside Render: an unhandled crash.)</summary>
    public static double TickLeft(double anchor, double labelWidth, double width, bool rightAlign)
    {
        double max = Math.Max(0, width - labelWidth);
        double x = rightAlign ? anchor - labelWidth : anchor - labelWidth / 2;
        return Math.Min(Math.Max(x, 0), max);
    }

    private static FormattedText Text(string s, double size, IBrush brush)
        => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);

    // ── Dragging the dividers ───────────────────────────────────────────────

    private int _drag;   // 0 none, 1 Low, 2 Mid

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        double x = e.GetPosition(this).X;
        int high = Math.Max(2, High);
        double dl = Math.Abs(x - X(Fraction(Low, high))), dm = Math.Abs(x - X(Fraction(Mid, high)));
        _drag = dl <= dm ? 1 : 2;
        e.Pointer.Capture(this);
        DragTo(x);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag == 0) return;
        DragTo(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag == 0) return;
        _drag = 0;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = 0;
    }

    private void DragTo(double x)
    {
        int high = Math.Max(2, High);
        int n = CountAt(T(x), high);
        if (_drag == 1) Low = DragLow(n, Mid);
        else Mid = DragMid(n, Low, high);
    }

    /// <summary>Low after a drag to <paramref name="n"/>: below Mid.</summary>
    public static int DragLow(int n, int mid) => Math.Min(n, mid - 1);

    /// <summary>#2311 — Mid after a drag to <paramref name="n"/>: above Low, at most High. Never throws:
    /// with Low ≥ High (the view model allows it) Mid is pinned at High. (Math.Clamp(n, Low + 1, High)
    /// threw there.)</summary>
    public static int DragMid(int n, int low, int high) => Math.Min(Math.Max(n, low + 1), high);
}
