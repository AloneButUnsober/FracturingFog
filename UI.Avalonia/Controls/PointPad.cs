// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2515 (board 14) — a square to drag a point in, for two numbers at once: c.x and c.y of the User Bulb's
// Julia mode. Right = +x, up = +y. A value outside the square sits on its edge until it is dragged.

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Draggable x / y square (#2515).</summary>
public sealed class PointPad : Control
{
    public static readonly StyledProperty<double> XProperty =
        AvaloniaProperty.Register<PointPad, double>(nameof(X), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> YProperty =
        AvaloniaProperty.Register<PointPad, double>(nameof(Y), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> RangeProperty =
        AvaloniaProperty.Register<PointPad, double>(nameof(Range), 2);

    public double X { get => GetValue(XProperty); set => SetValue(XProperty, value); }
    public double Y { get => GetValue(YProperty); set => SetValue(YProperty, value); }

    /// <summary>The square goes from -Range to +Range in both directions.</summary>
    public double Range { get => GetValue(RangeProperty); set => SetValue(RangeProperty, value); }

    /// <summary>Arrow-key step; Shift divides it by ten.</summary>
    public const double NudgeStep = 0.01;

    private const double Edge = 8;
    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IBrush Off = new SolidColorBrush(Color.Parse("#707070"));
    private static readonly IBrush Fill = new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0));
    private static readonly IBrush Handle = new SolidColorBrush(Color.Parse("#2A2A1A"));
    private static readonly IPen Frame = new Pen(new SolidColorBrush(Color.Parse("#A0A0A0")), 1);
    private static readonly IPen Axis = new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0xC8, 0xC8, 0xC8)), 1);
    private bool _drag;

    static PointPad() => AffectsRender<PointPad>(XProperty, YProperty, RangeProperty, IsEnabledProperty, IsFocusedProperty);

    public PointPad()
    {
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    private Rect Square()
    {
        double side = Math.Max(0, Math.Min(Bounds.Width, Bounds.Height) - 2 * Edge);
        return new Rect((Bounds.Width - side) / 2, (Bounds.Height - side) / 2, side, side);
    }

    /// <summary>Where (x, y) is drawn.</summary>
    public Point HandleAt(double x, double y)
    {
        var s = Square();
        double Part(double v) => Math.Clamp(v / Range, -1, 1) * 0.5 + 0.5;
        return new Point(s.X + Part(x) * s.Width, s.Bottom - Part(y) * s.Height);
    }

    public override void Render(DrawingContext ctx)
    {
        var s = Square();
        if (s.Width < 4) return;
        ctx.DrawRectangle(Fill, IsFocused ? new Pen(Yellow, 1) : Frame, s, 3, 3);
        ctx.DrawLine(Axis, new Point(s.X, s.Center.Y), new Point(s.Right, s.Center.Y));
        ctx.DrawLine(Axis, new Point(s.Center.X, s.Y), new Point(s.Center.X, s.Bottom));
        ctx.DrawEllipse(Handle, new Pen(IsEffectivelyEnabled ? Yellow : Off, 1.6), HandleAt(X, Y), 6, 6);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _drag = true;
        Focus();
        e.Pointer.Capture(this);
        Take(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag) Take(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_drag) return;
        _drag = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = false;
    }

    private void Take(Point p)
    {
        var s = Square();
        if (s.Width < 4) return;
        double Value(double part) => Math.Round((Math.Clamp(part, 0, 1) * 2 - 1) * Range, 3);
        SetCurrentValue(XProperty, Value((p.X - s.X) / s.Width));
        SetCurrentValue(YProperty, Value((s.Bottom - p.Y) / s.Height));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? NudgeStep / 10 : NudgeStep;
        var (dx, dy) = e.Key switch { Key.Left => (-step, 0.0), Key.Right => (step, 0.0), Key.Up => (0.0, step), Key.Down => (0.0, -step), _ => (0.0, 0.0) };
        if (dx == 0 && dy == 0) return;
        if (dx != 0) SetCurrentValue(XProperty, Math.Round(X + dx, 6));
        if (dy != 0) SetCurrentValue(YProperty, Math.Round(Y + dy, 6));
        e.Handled = true;
    }
}
