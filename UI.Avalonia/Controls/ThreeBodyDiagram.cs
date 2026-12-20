// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2074: the restricted three-body system the Three-Body Basins numbers describe,
// in the rotating frame of FF's ThreeBodySystem (Engine/Scattering/ThreeBody.cs):
// primaries at (-mu, 0) and (1 - mu, 0) drawn sized by mass, the five Lagrange
// points, and (Fates view) the region a launch at Jacobi constant C cannot reach,
// 2 Omega(x, y) < C, shaded grey. Below it a Jacobi bar spans the interesting range
// with marks at C(L1), C(L2), C(L3) and C(L4) = C(L5), where the necks round each
// point open; click or drag the bar to set C.
//
// Not new: the zero-velocity curves and the Jacobi-constant thresholds at L1-L5 are
// textbook restricted three-body material (see the three-body entries under #1943 in
// Docs/Resources-Bibliography.md, e.g. the "Path: Copenhagen problem" demo's
// zero-velocity curve 2 Omega = C, primaries and L1-L5). The geometry comes from the
// engine through the view model, so the diagram and the render agree.

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Geometry of one mass ratio: the Lagrange points, the Jacobi constant at
/// each (C = 2 Omega there, at rest) and Omega itself for the forbidden-region shading.</summary>
public sealed record ThreeBodyGeometry(double Mu, (double X, double Y)[] Lagrange, double[] JacobiAt,
    Func<double, double, double> Omega)
{
    /// <summary>The bar's range: a margin either side of C(L4) and C(L1).</summary>
    public (double Lo, double Hi) JacobiRange
    {
        get
        {
            double lo = Math.Min(JacobiAt[3], JacobiAt[4]), hi = Math.Max(JacobiAt[0], Math.Max(JacobiAt[1], JacobiAt[2]));
            double pad = Math.Max(0.15, 0.25 * (hi - lo));
            return (lo - pad, hi + pad);
        }
    }
}

/// <summary>Primaries, Lagrange points, forbidden region and Jacobi bar (#2074).</summary>
public sealed class ThreeBodyDiagram : Control
{
    public static readonly StyledProperty<ThreeBodyGeometry?> GeometryProperty =
        AvaloniaProperty.Register<ThreeBodyDiagram, ThreeBodyGeometry?>(nameof(Geometry));
    public static readonly StyledProperty<double> JacobiProperty =
        AvaloniaProperty.Register<ThreeBodyDiagram, double>(nameof(Jacobi), 3.0,
            defaultBindingMode: global::Avalonia.Data.BindingMode.TwoWay);
    public static readonly StyledProperty<bool> ShowForbiddenProperty =
        AvaloniaProperty.Register<ThreeBodyDiagram, bool>(nameof(ShowForbidden), true);
    /// <summary>#2281 — false where the view does not use C (the Lagrange basins: the
    /// equilibria L1-L5 solve grad Omega = 0, which has no C in it). The bar then draws
    /// greyed with a caption and ignores clicks and drags, so it no longer looks live.</summary>
    public static readonly StyledProperty<bool> JacobiActiveProperty =
        AvaloniaProperty.Register<ThreeBodyDiagram, bool>(nameof(JacobiActive), true);

    public ThreeBodyGeometry? Geometry { get => GetValue(GeometryProperty); set => SetValue(GeometryProperty, value); }
    public double Jacobi { get => GetValue(JacobiProperty); set => SetValue(JacobiProperty, value); }
    public bool ShowForbidden { get => GetValue(ShowForbiddenProperty); set => SetValue(ShowForbiddenProperty, value); }
    public bool JacobiActive { get => GetValue(JacobiActiveProperty); set => SetValue(JacobiActiveProperty, value); }

    /// <summary>#2281 — the caption on the bar when C is not used by the view.</summary>
    public const string InactiveCaption = "C is not used in this view";

    /// <summary>#2281 — whether a click or drag on the bar sets C.</summary>
    public static bool BarAcceptsInput(ThreeBodyGeometry? g, bool jacobiActive) => g != null && jacobiActive;

    // The plane window: x across, y up; the bar strip below it.
    public const double MinX = -1.6, MaxX = 1.6, MinY = -1.2, MaxY = 1.2;
    private const double BarHeight = 30;
    private const int ShadeW = 160, ShadeH = 120;

    private WriteableBitmap? _shade;
    private (double Mu, double C)? _shadeKey;

    static ThreeBodyDiagram()
    {
        AffectsRender<ThreeBodyDiagram>(GeometryProperty, JacobiProperty, ShowForbiddenProperty, JacobiActiveProperty);
    }

    public ThreeBodyDiagram()
    {
        Height = 150 + BarHeight;
        MinWidth = 200;
        Focusable = true;
    }

    private static readonly IBrush Face = new SolidColorBrush(Color.Parse("#151515"));
    private static readonly IPen Axis = new Pen(new SolidColorBrush(Color.Parse("#333")), 1);
    private static readonly IBrush Heavy = new SolidColorBrush(Color.Parse("#DDDDDD"));
    private static readonly IBrush Light = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IPen PointPen = new Pen(new SolidColorBrush(Color.Parse("#7FB0FF")), 1.5);
    private static readonly IBrush PointText = new SolidColorBrush(Color.Parse("#7FB0FF"));
    private static readonly IBrush BarFace = new SolidColorBrush(Color.Parse("#222"));
    private static readonly IPen Tick = new Pen(new SolidColorBrush(Color.Parse("#7FB0FF")), 1);
    private static readonly IBrush Marker = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9A9A9A"));
    private static readonly IPen TickOff = new Pen(new SolidColorBrush(Color.Parse("#444")), 1);
    private static readonly IBrush DimOff = new SolidColorBrush(Color.Parse("#5A5A5A"));

    /// <summary>Screen position of plane point (x, y) in a w × h plot (y up).</summary>
    public static Point ToScreen(double x, double y, double w, double h)
    {
        double s = Math.Min(w / (MaxX - MinX), h / (MaxY - MinY));
        double ox = w / 2 - s * (MinX + MaxX) / 2, oy = h / 2 + s * (MinY + MaxY) / 2;
        return new Point(ox + s * x, oy - s * y);
    }

    /// <summary>Bar position (0..1) of Jacobi value c in the geometry's range.</summary>
    public static double BarFraction(ThreeBodyGeometry g, double c)
    {
        var (lo, hi) = g.JacobiRange;
        return hi > lo ? Math.Clamp((c - lo) / (hi - lo), 0, 1) : 0.5;
    }

    /// <summary>Jacobi value at bar fraction t, rounded to 3 decimals.</summary>
    public static double JacobiAtFraction(ThreeBodyGeometry g, double t)
    {
        var (lo, hi) = g.JacobiRange;
        return Math.Round(lo + Math.Clamp(t, 0, 1) * (hi - lo), 3);
    }

    public override void Render(DrawingContext ctx)
    {
        var b = Bounds;
        double w = b.Width, h = Math.Max(20, b.Height - BarHeight);
        ctx.FillRectangle(Face, new Rect(0, 0, w, h));
        var g = Geometry;
        if (g == null) return;

        if (ShowForbidden)
        {
            var bmp = Shade(g, Jacobi);
            var tl = ToScreen(MinX, MaxY, w, h);
            var br = ToScreen(MaxX, MinY, w, h);
            ctx.DrawImage(bmp, new Rect(0, 0, ShadeW, ShadeH), new Rect(tl, br));
        }
        var o = ToScreen(0, 0, w, h);
        ctx.DrawLine(Axis, new Point(0, o.Y), new Point(w, o.Y));

        // Primaries, radius ~ cube root of mass (as for bodies of equal density).
        double unit = ToScreen(1, 0, w, h).X - o.X;
        double r1 = Math.Max(2.5, unit * 0.12 * Math.Cbrt(1 - g.Mu)), r2 = Math.Max(2.5, unit * 0.12 * Math.Cbrt(g.Mu));
        ctx.DrawEllipse(Heavy, null, ToScreen(-g.Mu, 0, w, h), r1, r1);
        ctx.DrawEllipse(Light, null, ToScreen(1 - g.Mu, 0, w, h), r2, r2);

        for (int i = 0; i < g.Lagrange.Length; i++)
        {
            var p = ToScreen(g.Lagrange[i].X, g.Lagrange[i].Y, w, h);
            ctx.DrawLine(PointPen, new Point(p.X - 3, p.Y - 3), new Point(p.X + 3, p.Y + 3));
            ctx.DrawLine(PointPen, new Point(p.X - 3, p.Y + 3), new Point(p.X + 3, p.Y - 3));
            var t = Text("L" + (i + 1), PointText);
            ctx.DrawText(t, new Point(p.X + 4, p.Y - (i == 4 ? -2 : 14)));
        }

        // Jacobi bar. #2281 — greyed, with a caption and no marker, where the
        // view does not use C.
        bool live = JacobiActive;
        double top = h + 4, bh = BarHeight - 8;
        ctx.FillRectangle(BarFace, new Rect(0, top, w, bh));
        string[] names = { "L1", "L2", "L3", "L4,5" };
        for (int i = 0; i < 4; i++)
        {
            double x = BarFraction(g, g.JacobiAt[i]) * w;
            ctx.DrawLine(live ? Tick : TickOff, new Point(x, top), new Point(x, top + bh));
            ctx.DrawText(Text(names[i], live ? Dim : DimOff), new Point(Math.Min(x + 2, w - 24), top + 1));
        }
        if (!live)
        {
            var cap = Text(InactiveCaption, Dim);
            ctx.DrawText(cap, new Point(Math.Max(2, (w - cap.Width) / 2), top + bh - cap.Height));
            return;
        }
        double mx = BarFraction(g, Jacobi) * w;
        var tri = new StreamGeometry();
        using (var gc = tri.Open())
        {
            gc.BeginFigure(new Point(mx, top + bh - 9), true);
            gc.LineTo(new Point(mx - 5, top + bh));
            gc.LineTo(new Point(mx + 5, top + bh));
            gc.EndFigure(true);
        }
        ctx.DrawGeometry(Marker, null, tri);
    }

    private static FormattedText Text(string s, IBrush brush)
        => new(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 10, brush);

    /// <summary>Grey where 2 Omega &lt; C (no launch at this C reaches there), clear elsewhere.</summary>
    private WriteableBitmap Shade(ThreeBodyGeometry g, double c)
    {
        if (_shade != null && _shadeKey == (g.Mu, c)) return _shade;
        _shade ??= new WriteableBitmap(new PixelSize(ShadeW, ShadeH), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        var bytes = new byte[ShadeW * ShadeH * 4];
        for (int y = 0; y < ShadeH; y++)
            for (int x = 0; x < ShadeW; x++)
            {
                double px = MinX + (x + 0.5) * (MaxX - MinX) / ShadeW;
                double py = MaxY - (y + 0.5) * (MaxY - MinY) / ShadeH;
                if (2 * g.Omega(px, py) >= c) continue;
                int k = (y * ShadeW + x) * 4;
                bytes[k] = bytes[k + 1] = bytes[k + 2] = 0x3A; bytes[k + 3] = 0xFF;
            }
        using (var fb = _shade.Lock())
            System.Runtime.InteropServices.Marshal.Copy(bytes, 0, fb.Address, bytes.Length);
        _shadeKey = (g.Mu, c);
        return _shade;
    }

    private bool _dragging;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var pos = e.GetPosition(this);
        if (!BarAcceptsInput(Geometry, JacobiActive) || pos.Y < Bounds.Height - BarHeight) return;
        _dragging = true;
        e.Pointer.Capture(this);
        SetFromBar(pos.X);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging) SetFromBar(e.GetPosition(this).X);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        _dragging = false;
        e.Pointer.Capture(null);
    }

    private void SetFromBar(double x)
    {
        if (BarAcceptsInput(Geometry, JacobiActive) && Geometry is { } g && Bounds.Width > 0)
            SetCurrentValue(JacobiProperty, JacobiAtFraction(g, x / Bounds.Width));
    }
}
