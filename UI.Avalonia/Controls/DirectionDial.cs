// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Controls/DirectionDial.cs
//
// #2060 / #2061 — a small polar dial for a light / camera direction: the angle
// around the dial is the azimuth, the distance from the centre the elevation.
// Drag (or click) to aim. Bound two-way to the existing azimuth / elevation
// properties, whose number rows stay typeable beside it.
//
// Elevation mapping: for degree dials (Relief 3D: elevation above the
// horizon) the centre is straight overhead = maximum elevation; for radian
// dials (Lighting & FX φ: polar angle from the zenith) the centre is the
// minimum φ = overhead. Either way, centre = light from above.

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Azimuth / elevation dial (#2060).</summary>
public sealed class DirectionDial : Control
{
    public static readonly StyledProperty<double> AzimuthProperty =
        AvaloniaProperty.Register<DirectionDial, double>(nameof(Azimuth), defaultBindingMode: global::Avalonia.Data.BindingMode.TwoWay);
    public static readonly StyledProperty<double> ElevationProperty =
        AvaloniaProperty.Register<DirectionDial, double>(nameof(Elevation), defaultBindingMode: global::Avalonia.Data.BindingMode.TwoWay);
    public static readonly StyledProperty<double> AzimuthMinProperty =
        AvaloniaProperty.Register<DirectionDial, double>(nameof(AzimuthMin), -Math.PI);
    public static readonly StyledProperty<double> AzimuthMaxProperty =
        AvaloniaProperty.Register<DirectionDial, double>(nameof(AzimuthMax), Math.PI);
    public static readonly StyledProperty<double> ElevationMinProperty =
        AvaloniaProperty.Register<DirectionDial, double>(nameof(ElevationMin), 0);
    public static readonly StyledProperty<double> ElevationMaxProperty =
        AvaloniaProperty.Register<DirectionDial, double>(nameof(ElevationMax), Math.PI / 2);
    public static readonly StyledProperty<bool> DegreesProperty =
        AvaloniaProperty.Register<DirectionDial, bool>(nameof(Degrees));
    /// <summary>#2074: centre = <see cref="ElevationMin"/> even for a degree dial (a polar
    /// angle such as a camera inclination, where 0 is looking straight down the axis).</summary>
    public static readonly StyledProperty<bool> CentreIsMinimumProperty =
        AvaloniaProperty.Register<DirectionDial, bool>(nameof(CentreIsMinimum));

    public double Azimuth { get => GetValue(AzimuthProperty); set => SetValue(AzimuthProperty, value); }
    public double Elevation { get => GetValue(ElevationProperty); set => SetValue(ElevationProperty, value); }
    public double AzimuthMin { get => GetValue(AzimuthMinProperty); set => SetValue(AzimuthMinProperty, value); }
    public double AzimuthMax { get => GetValue(AzimuthMaxProperty); set => SetValue(AzimuthMaxProperty, value); }
    public double ElevationMin { get => GetValue(ElevationMinProperty); set => SetValue(ElevationMinProperty, value); }
    public double ElevationMax { get => GetValue(ElevationMaxProperty); set => SetValue(ElevationMaxProperty, value); }
    public bool Degrees { get => GetValue(DegreesProperty); set => SetValue(DegreesProperty, value); }
    public bool CentreIsMinimum { get => GetValue(CentreIsMinimumProperty); set => SetValue(CentreIsMinimumProperty, value); }

    /// <summary>True when the centre of the dial is the largest elevation.</summary>
    private bool CentreIsMax => Degrees && !CentreIsMinimum;

    static DirectionDial()
    {
        AffectsRender<DirectionDial>(AzimuthProperty, ElevationProperty, AzimuthMinProperty, AzimuthMaxProperty,
            ElevationMinProperty, ElevationMaxProperty, DegreesProperty, CentreIsMinimumProperty, IsEnabledProperty);
    }

    public DirectionDial()
    {
        Width = 116;
        Height = 116;
        Cursor = new Cursor(StandardCursorType.Hand);
        Focusable = true;
    }

    private static readonly IBrush Face = new SolidColorBrush(Color.Parse("#1C1C1C"));
    private static readonly IPen Rim = new Pen(new SolidColorBrush(Color.Parse("#555")), 1);
    private static readonly IPen Grid = new Pen(new SolidColorBrush(Color.Parse("#333")), 1);
    private static readonly IPen Arm = new Pen(new SolidColorBrush(Color.Parse("#C8C864")), 1.5);
    private static readonly IBrush Knob = new SolidColorBrush(Color.Parse("#FFCC00"));

    /// <summary>Unit angle of the azimuth (0 = up / north, clockwise).</summary>
    private double AngleOf(double az)
    {
        double turn = Degrees ? 360 : 2 * Math.PI;
        return (az / turn) * 2 * Math.PI;
    }

    /// <summary>0 = centre (overhead) … 1 = rim (horizon).</summary>
    private double RadiusOf(double el)
    {
        double span = ElevationMax - ElevationMin;
        if (span <= 0) return 0;
        double t = Math.Clamp((el - ElevationMin) / span, 0, 1);
        return CentreIsMax ? 1 - t : t;
    }

    public override void Render(DrawingContext ctx)
    {
        var b = Bounds;
        double r = Math.Min(b.Width, b.Height) / 2 - 3;
        var c = new Point(b.Width / 2, b.Height / 2);
        ctx.DrawEllipse(Face, Rim, c, r, r);
        ctx.DrawEllipse(null, Grid, c, r * 0.5, r * 0.5);
        ctx.DrawLine(Grid, new Point(c.X - r, c.Y), new Point(c.X + r, c.Y));
        ctx.DrawLine(Grid, new Point(c.X, c.Y - r), new Point(c.X, c.Y + r));

        double a = AngleOf(Azimuth);
        double rr = RadiusOf(Elevation) * r;
        var p = new Point(c.X + Math.Sin(a) * rr, c.Y - Math.Cos(a) * rr);
        double op = IsEnabled ? 1 : 0.4;
        using (ctx.PushOpacity(op))
        {
            ctx.DrawLine(Arm, c, p);
            ctx.DrawEllipse(Knob, null, p, 5, 5);
        }
    }

    private bool _dragging;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsEnabled) return;
        _dragging = true;
        e.Pointer.Capture(this);
        Aim(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging) Aim(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragging = false;
        e.Pointer.Capture(null);
    }

    private void Aim(Point pos)
    {
        var b = Bounds;
        double r = Math.Min(b.Width, b.Height) / 2 - 3;
        double dx = pos.X - b.Width / 2, dy = pos.Y - b.Height / 2;
        double radius = Math.Clamp(Math.Sqrt(dx * dx + dy * dy) / r, 0, 1);
        double angle = Math.Atan2(dx, -dy); // 0 = up, clockwise, −π…π
        double az = Degrees ? angle * 180 / Math.PI : angle;
        // Keep the azimuth inside the property's own range (e.g. 0…360).
        double turn = Degrees ? 360 : 2 * Math.PI;
        while (az < AzimuthMin) az += turn;
        while (az > AzimuthMax) az -= turn;
        double t = CentreIsMax ? 1 - radius : radius;
        double el = ElevationMin + t * (ElevationMax - ElevationMin);
        SetCurrentValue(AzimuthProperty, Math.Round(az, Degrees ? 0 : 3));
        SetCurrentValue(ElevationProperty, Math.Round(el, Degrees ? 0 : 3));
    }
}
