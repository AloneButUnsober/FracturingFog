// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2075: the 4D slice dial of the 3D raymarched form. Quaternion Julia /
// Mandelbrot, Coquaternion and Bicomplex sets live in four dimensions; the render
// is the 3D cut at one value of the fourth coordinate (w). The dial is a knob over
// a 270 degree arc from Minimum (lower left) to Maximum (lower right), 0 at the top,
// with a tick at every whole number: drag round it, wheel or arrow keys to nudge
// (0.01, Shift 0.1), double-click to go back to 0. The number box beside it stays
// typeable.

using System;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Knob for a 4D slice coordinate (#2075).</summary>
public sealed class SliceDial : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<SliceDial, double>(nameof(Value), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<double> MinimumProperty =
        AvaloniaProperty.Register<SliceDial, double>(nameof(Minimum), -2);
    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<SliceDial, double>(nameof(Maximum), 2);
    public static readonly StyledProperty<string?> CaptionProperty =
        AvaloniaProperty.Register<SliceDial, string?>(nameof(Caption), "w");

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Minimum { get => GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public string? Caption { get => GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }

    static SliceDial()
    {
        AffectsRender<SliceDial>(ValueProperty, MinimumProperty, MaximumProperty, CaptionProperty);
        FocusableProperty.OverrideDefaultValue<SliceDial>(true);
    }

    public SliceDial()
    {
        Width = 96;
        Height = 96;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    /// <summary>Screen angle (degrees, clockwise from +x, y down) where the arc starts.</summary>
    public const double StartDeg = 135, SweepDeg = 270;

    /// <summary>Arc fraction (0 = start, 1 = end) of a screen angle; angles in the gap
    /// below the knob go to the nearer end.</summary>
    public static double FractionOfAngle(double deg)
    {
        double rel = ((deg - StartDeg) % 360 + 360) % 360;
        if (rel <= SweepDeg) return rel / SweepDeg;
        return rel < SweepDeg + (360 - SweepDeg) / 2 ? 1 : 0;
    }

    /// <summary>Screen angle of arc fraction t.</summary>
    public static double AngleOfFraction(double t) => StartDeg + SweepDeg * Math.Clamp(t, 0, 1);

    /// <summary>The value at arc fraction t, rounded to 3 decimals as the number box shows it.</summary>
    public static double ValueAt(double t, double min, double max) => Math.Round(min + Math.Clamp(t, 0, 1) * (max - min), 3);

    private double Fraction => Maximum > Minimum ? Math.Clamp((Value - Minimum) / (Maximum - Minimum), 0, 1) : 0;

    // ── Drawing ─────────────────────────────────────────────────────────────

    private static readonly IBrush Face = new SolidColorBrush(Color.Parse("#151515"));
    private static readonly IPen Track = new Pen(new SolidColorBrush(Color.Parse("#3A3A3A")), 5, lineCap: PenLineCap.Round);
    private static readonly IPen Fill = new Pen(new SolidColorBrush(Color.Parse("#FFCC00")), 5, lineCap: PenLineCap.Round);
    private static readonly IPen TickPen = new Pen(new SolidColorBrush(Color.Parse("#8A8A8A")), 1);
    private static readonly IPen Needle = new Pen(new SolidColorBrush(Color.Parse("#FFCC00")), 2, lineCap: PenLineCap.Round);
    private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#DCDCDC"));
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9A9A9A"));

    private (Point C, double R) Geometry()
    {
        double r = Math.Max(8, Math.Min(Bounds.Width, Bounds.Height) / 2 - 8);
        return (new Point(Bounds.Width / 2, Bounds.Height / 2), r);
    }

    private static Point At(Point c, double r, double deg)
    {
        double a = deg * Math.PI / 180;
        return new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
    }

    private static StreamGeometry Arc(Point c, double r, double fromDeg, double toDeg)
    {
        var g = new StreamGeometry();
        using var gc = g.Open();
        int steps = Math.Max(2, (int)Math.Ceiling(Math.Abs(toDeg - fromDeg) / 6));
        gc.BeginFigure(At(c, r, fromDeg), false);
        for (int i = 1; i <= steps; i++) gc.LineTo(At(c, r, fromDeg + (toDeg - fromDeg) * i / steps));
        gc.EndFigure(false);
        return g;
    }

    public override void Render(DrawingContext ctx)
    {
        var (c, r) = Geometry();
        ctx.DrawEllipse(Face, null, c, r + 6, r + 6);
        ctx.DrawGeometry(null, Track, Arc(c, r, StartDeg, StartDeg + SweepDeg));
        // Filled from 0 (or the nearer end when 0 is out of range) to the value.
        double t0 = Maximum > Minimum ? Math.Clamp(-Minimum / (Maximum - Minimum), 0, 1) : 0, t = Fraction;
        if (Math.Abs(t - t0) > 1e-6)
            ctx.DrawGeometry(null, Fill, Arc(c, r, AngleOfFraction(Math.Min(t0, t)), AngleOfFraction(Math.Max(t0, t))));
        for (double v = Math.Ceiling(Minimum); v <= Maximum + 1e-9; v += 1)
        {
            double a = AngleOfFraction((v - Minimum) / (Maximum - Minimum));
            ctx.DrawLine(TickPen, At(c, r - 7, a), At(c, r - 3, a));
        }
        ctx.DrawLine(Needle, c, At(c, r - 9, AngleOfFraction(t)));
        ctx.DrawEllipse(Fill.Brush, null, c, 3, 3);
        var val = Text(Value.ToString("0.000", CultureInfo.InvariantCulture), 11, Ink);
        ctx.DrawText(val, new Point(c.X - val.Width / 2, c.Y + r * 0.35));
        if (Caption is { Length: > 0 } cap)
        {
            var ft = Text(cap, 10, Dim);
            ctx.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - r * 0.55));
        }
    }

    private static FormattedText Text(string s, double size, IBrush brush)
        => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);

    // ── Input ───────────────────────────────────────────────────────────────

    private bool _drag;

    private void SetFromPoint(Point p)
    {
        var (c, _) = Geometry();
        double deg = Math.Atan2(p.Y - c.Y, p.X - c.X) * 180 / Math.PI;
        Value = ValueAt(FractionOfAngle(deg), Minimum, Maximum);
    }

    private void Nudge(double step) => Value = Math.Round(Math.Clamp(Value + step, Minimum, Maximum), 3);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        if (e.ClickCount == 2)
        {
            Value = Math.Clamp(0, Minimum, Maximum);
            e.Handled = true;
            return;
        }
        _drag = true;
        e.Pointer.Capture(this);
        SetFromPoint(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_drag) return;
        SetFromPoint(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_drag) return;
        _drag = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = false;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0.1 : 0.01;
        Nudge(Math.Sign(e.Delta.Y) * step);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0.1 : 0.01;
        switch (e.Key)
        {
            case Key.Right or Key.Up: Nudge(step); e.Handled = true; break;
            case Key.Left or Key.Down: Nudge(-step); e.Handled = true; break;
        }
    }
}
