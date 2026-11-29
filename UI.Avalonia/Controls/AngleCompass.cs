// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2069: a draggable compass for one direction given as two angles in
// degrees (User Bulb's light θ / φ, board 14 / 15). Top-down view: the handle
// sits at azimuth θ (0° = right, counter-clockwise) and at sin(φ) of the
// radius (φ = angle from straight up; 90° = on the rim). Dragging keeps the
// handle's hemisphere (φ above or below 90°). Plain spherical coordinates.

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Draggable θ / φ compass (#2069).</summary>
public sealed class AngleCompass : Control
{
    public static readonly StyledProperty<double> ThetaProperty =
        AvaloniaProperty.Register<AngleCompass, double>(nameof(Theta), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> PhiProperty =
        AvaloniaProperty.Register<AngleCompass, double>(nameof(Phi), 45, defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> TagTextProperty =
        AvaloniaProperty.Register<AngleCompass, string>(nameof(TagText), "L");

    /// <summary>Azimuth in degrees.</summary>
    public double Theta { get => GetValue(ThetaProperty); set => SetValue(ThetaProperty, value); }

    /// <summary>Angle from straight up, degrees (1 … 179).</summary>
    public double Phi { get => GetValue(PhiProperty); set => SetValue(PhiProperty, value); }

    /// <summary>Handle label.</summary>
    public string TagText { get => GetValue(TagTextProperty); set => SetValue(TagTextProperty, value); }

    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#FFCC00"));
    private bool _drag;

    static AngleCompass()
    {
        AffectsRender<AngleCompass>(ThetaProperty, PhiProperty, TagTextProperty);
    }

    public AngleCompass() => Cursor = new Cursor(StandardCursorType.Hand);

    /// <summary>Handle position for (θ, φ) in a compass of radius r centred at (cx, cy).</summary>
    public static Point HandleAt(double thetaDeg, double phiDeg, double cx, double cy, double r)
    {
        double t = thetaDeg * Math.PI / 180, p = phiDeg * Math.PI / 180;
        double h = Math.Abs(Math.Sin(p)) * r;
        return new Point(cx + Math.Cos(t) * h, cy - Math.Sin(t) * h);
    }

    /// <summary>(θ, φ) for a drag to (u, v) in radius units (u right, v up), keeping the hemisphere of <paramref name="phiDeg"/>.</summary>
    public static (double Theta, double Phi) AnglesAt(double u, double v, double phiDeg)
    {
        double h = Math.Min(1, Math.Sqrt(u * u + v * v));
        double theta = Math.Atan2(v, u) * 180 / Math.PI;
        double up = Math.Asin(h) * 180 / Math.PI;           // 0 … 90
        double phi = phiDeg > 90 ? 180 - up : up;
        return (Math.Round(theta, 1), Math.Round(Math.Clamp(phi, 1, 179), 1));
    }

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        double w = Bounds.Width, h = Bounds.Height;
        double cx = w / 2, cy = h / 2, r = Math.Min(w, h) / 2 - 10;
        if (r < 6) return;
        ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)), new Pen(new SolidColorBrush(Color.Parse("#A0A0A0")), 1), new Point(cx, cy), r, r);
        var tick = new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0xC8, 0xC8, 0xC8)), 1);
        ctx.DrawLine(tick, new Point(cx - r, cy), new Point(cx + r, cy));
        ctx.DrawLine(tick, new Point(cx, cy - r), new Point(cx, cy + r));
        var hp = HandleAt(Theta, Phi, cx, cy, r);
        ctx.DrawLine(new Pen(Yellow, 1.6), new Point(cx, cy), hp);
        ctx.DrawEllipse(new SolidColorBrush(Color.Parse("#2A2A1A")), new Pen(Yellow, 1.6), hp, 8, 8);
        var ft = new FormattedText(TagText, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), 9, Yellow);
        ctx.DrawText(ft, new Point(hp.X - ft.Width / 2, hp.Y - ft.Height / 2));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _drag = true;
        e.Pointer.Capture(this);
        Aim(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag) Aim(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _drag = false;
        e.Pointer.Capture(null);
    }

    private void Aim(Point p)
    {
        double w = Bounds.Width, h = Bounds.Height;
        double r = Math.Min(w, h) / 2 - 10;
        if (r < 6) return;
        var (t, ph) = AnglesAt((p.X - w / 2) / r, -(p.Y - h / 2) / r, Phi);
        Theta = t;
        Phi = ph;
    }
}
