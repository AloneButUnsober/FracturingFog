// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2087 (Math Studio, boards 32 / 34) — small drawn controls of the studio:
//
//   MathPlaneBasisView     the Transform tab's mini plane: the unit square's image
//                          under M and the basis vectors î = (M11, M21), ĵ = (M12, M22);
//                          drag a tip to set that column (the matrix becomes Custom).
//                          The "columns are where î and ĵ land" picture follows
//                          Sanderson's Essence of Linear Algebra (bibliography
//                          #sanderson-linear-transformations).
//   MathPlaneScenePreview  the Start tab's thumbnail of a demo: axes plus its
//                          points, vectors, segments, polylines and curves.
//   MathPlaneDragReadout   the floating value next to the pointer while a handle is
//                          dragged (laid over the docked render, not hit-testable).

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>#2087 — the Transform tab's mini plane with draggable î and ĵ.</summary>
public sealed class MathPlaneBasisView : Control
{
    /// <summary>World units from the centre to the edge.</summary>
    public const double Range = 3.0;
    /// <summary>Drags land on this grid (Shift: free).</summary>
    public const double Snap = 0.05;

    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.Parse("#2E2E2E")), 1);
    private static readonly IPen AxisPen = new Pen(new SolidColorBrush(Color.Parse("#5A5A5A")), 1);
    private static readonly IBrush Fill = new SolidColorBrush(Color.FromArgb(0x40, 0xC8, 0xC8, 0x64));
    private static readonly IPen ParPen = new Pen(new SolidColorBrush(Color.Parse("#C8C864")), 1);
    // Okabe–Ito orange and sky blue: told apart without red / green.
    private static readonly Color IColor = Color.Parse("#E69F00"), JColor = Color.Parse("#56B4E9");

    private MathPlaneSectionViewModel? _vm;
    private int _drag = -1;

    public MathPlaneBasisView()
    {
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.PropertyChanged -= OnVm;
            _vm = DataContext as MathPlaneSectionViewModel;
            if (_vm != null) _vm.PropertyChanged += OnVm;
            InvalidateVisual();
        };
        ToolTip.SetTip(this, "Drag î (orange) or ĵ (blue): the matrix's columns are where they land. Shift = free (no 0.05 grid).");
    }

    private void OnVm(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MathPlaneSectionViewModel.M11) or nameof(MathPlaneSectionViewModel.M12)
            or nameof(MathPlaneSectionViewModel.M21) or nameof(MathPlaneSectionViewModel.M22) or null or "")
            InvalidateVisual();
    }

    private double Scale => Math.Min(Bounds.Width, Bounds.Height) / (2 * Range);
    private Point Centre => new(Bounds.Width / 2, Bounds.Height / 2);
    private Point ToScreen(double x, double y) => new(Centre.X + x * Scale, Centre.Y - y * Scale);

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(new SolidColorBrush(Color.Parse("#141414")), new Rect(Bounds.Size));
        if (_vm == null || Scale <= 0) return;
        for (int k = -(int)Range; k <= (int)Range; k++)
        {
            var pen = k == 0 ? AxisPen : GridPen;
            ctx.DrawLine(pen, ToScreen(k, -Range), ToScreen(k, Range));
            ctx.DrawLine(pen, ToScreen(-Range, k), ToScreen(Range, k));
        }
        double a = _vm.M11, b = _vm.M12, c = _vm.M21, d = _vm.M22;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(ToScreen(0, 0), true);
            g.LineTo(ToScreen(a, c));
            g.LineTo(ToScreen(a + b, c + d));
            g.LineTo(ToScreen(b, d));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(Fill, ParPen, geo);
        Arrow(ctx, a, c, IColor, "î");
        Arrow(ctx, b, d, JColor, "ĵ");
    }

    private void Arrow(DrawingContext ctx, double x, double y, Color color, string label)
    {
        var brush = new SolidColorBrush(color);
        var pen = new Pen(brush, 2);
        var o = ToScreen(0, 0);
        var tip = ToScreen(x, y);
        ctx.DrawLine(pen, o, tip);
        ctx.DrawEllipse(brush, null, tip, 5, 5);
        var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 12, brush);
        ctx.DrawText(ft, new Point(tip.X + 6, tip.Y - 16));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_vm == null) return;
        var p = e.GetPosition(this);
        double di = Distance(p, ToScreen(_vm.M11, _vm.M21)), dj = Distance(p, ToScreen(_vm.M12, _vm.M22));
        _drag = Math.Min(di, dj) > 14 ? -1 : di <= dj ? 0 : 1;
        if (_drag < 0) return;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag < 0 || _vm == null || Scale <= 0) return;
        var p = e.GetPosition(this);
        double x = Math.Clamp((p.X - Centre.X) / Scale, -Range, Range);
        double y = Math.Clamp((Centre.Y - p.Y) / Scale, -Range, Range);
        if ((e.KeyModifiers & KeyModifiers.Shift) == 0)
        {
            x = Math.Round(x / Snap) * Snap;
            y = Math.Round(y / Snap) * Snap;
        }
        _vm.SetBasis(_drag, Math.Round(x, 6), Math.Round(y, 6));
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _drag = -1;
        e.Pointer.Capture(null);
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}

/// <summary>#2087 — a demo's thumbnail: axes, then the scene's objects at the demo's view.</summary>
public sealed class MathPlaneScenePreview : Control
{
    public static readonly StyledProperty<MathPlanePreset?> PresetProperty =
        AvaloniaProperty.Register<MathPlaneScenePreview, MathPlanePreset?>(nameof(Preset));

    public MathPlanePreset? Preset { get => GetValue(PresetProperty); set => SetValue(PresetProperty, value); }

    static MathPlaneScenePreview() => AffectsRender<MathPlaneScenePreview>(PresetProperty);

    public MathPlaneScenePreview() => ClipToBounds = true;

    public override void Render(DrawingContext ctx)
    {
        var size = Bounds.Size;
        ctx.FillRectangle(new SolidColorBrush(Color.Parse("#141414")), new Rect(size));
        if (Preset is not { } p || size.Width < 4 || size.Height < 4) return;
        if (!MathPlaneScene.TryParse(p.Scene, out var scene, out _)) return;

        double zoom = p.Zoom > 0 ? p.Zoom : 1;
        double pitch = FracturingFog.ViewState.ViewCamera.PlaneExtent / (Math.Max(size.Width, size.Height) * zoom);
        double cx = p.ViewWorldX, cy = p.ViewWorldY;
        double hw = size.Width / 2 * pitch, hh = size.Height / 2 * pitch;
        var view = new MathPlaneViewBox(cx - hw, cx + hw, cy - hh, cy + hh, pitch);
        Point S(double x, double y) => new((x - view.XMin) / pitch, (view.YMax - y) / pitch);

        var axis = new Pen(new SolidColorBrush(Color.Parse("#4A4A4A")), 1);
        ctx.DrawLine(axis, S(view.XMin, 0), S(view.XMax, 0));
        ctx.DrawLine(axis, S(0, view.YMin), S(0, view.YMax));

        foreach (var o in scene.Objects)
        {
            if (!o.Visible) continue;
            var brush = new SolidColorBrush(Color.FromUInt32(0xFF000000u | (uint)(o.Color & 0xFFFFFF)));
            var pen = new Pen(brush, 1.5);
            switch (o.Kind)
            {
                case MathPlaneObjectKind.Point:
                    ctx.DrawEllipse(brush, null, S(o.Coords[0], o.Coords[1]), 2.5, 2.5);
                    break;
                case MathPlaneObjectKind.Vector:
                {
                    var (tx, ty) = o.Tail;
                    ctx.DrawLine(pen, S(tx, ty), S(tx + o.Coords[0], ty + o.Coords[1]));
                    ctx.DrawEllipse(brush, null, S(tx + o.Coords[0], ty + o.Coords[1]), 2, 2);
                    break;
                }
                case MathPlaneObjectKind.Segment:
                case MathPlaneObjectKind.Polyline:
                    for (int i = 1; i < o.PointCount; i++)
                    {
                        var (ax, ay) = o.Point(i - 1);
                        var (bx, by) = o.Point(i);
                        ctx.DrawLine(pen, S(ax, ay), S(bx, by));
                    }
                    break;
                case MathPlaneObjectKind.Curve when o.CurveKind == MathPlaneCurveKind.Implicit:
                    foreach (var (a, b) in MathPlaneImplicitSampler.Segments(o, view, 3))
                        ctx.DrawLine(pen, S(a.X, a.Y), S(b.X, b.Y));
                    break;
                case MathPlaneObjectKind.Curve when o.CurveKind != MathPlaneCurveKind.Fractal:
                    foreach (var run in SafeSample(o, view))
                        for (int i = 1; i < run.Count; i++)
                            ctx.DrawLine(pen, S(run[i - 1].X, run[i - 1].Y), S(run[i].X, run[i].Y));
                    break;
            }
        }
    }

    private static List<List<(double X, double Y)>> SafeSample(MathPlaneObject o, MathPlaneViewBox view)
    {
        try { return MathPlaneCurveSampler.Sample(o, view); }
        catch (Exception) { return new(); }
    }
}

/// <summary>#2087 — the floating "u = (2, 1.5) · |u| 2.5" read-out by the pointer while
/// a handle is dragged. Set as the mirror's FrameOverlay (laid over the frame).</summary>
public sealed class MathPlaneDragReadout : Canvas
{
    private readonly Border _box;
    private readonly TextBlock _text;
    private MathPlaneSectionViewModel? _vm;

    public MathPlaneDragReadout()
    {
        IsHitTestVisible = false;
        _text = new TextBlock { FontFamily = new FontFamily("Consolas, Menlo, monospace"), FontSize = 12, Foreground = Brushes.White };
        _box = new Border
        {
            Child = _text, Padding = new Thickness(6, 3), CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x18, 0x18, 0x18)),
            BorderBrush = new SolidColorBrush(Color.Parse("#C8C864")), BorderThickness = new Thickness(1),
            IsVisible = false,
        };
        Children.Add(_box);
        SizeChanged += (_, _) => Place();
    }

    public void Attach(MathPlaneSectionViewModel? vm)
    {
        if (_vm != null) _vm.PropertyChanged -= OnVm;
        _vm = vm;
        if (_vm != null) _vm.PropertyChanged += OnVm;
        Place();
    }

    private void OnVm(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MathPlaneSectionViewModel.DragReadout)
            or nameof(MathPlaneSectionViewModel.DragReadoutX) or nameof(MathPlaneSectionViewModel.DragReadoutY))
            Place();
    }

    private void Place()
    {
        if (_vm?.DragReadout is not { } text) { _box.IsVisible = false; return; }
        _text.Text = text;
        _box.IsVisible = true;
        _box.Measure(Size.Infinity);
        double x = _vm.DragReadoutX * Bounds.Width + 14, y = _vm.DragReadoutY * Bounds.Height + 14;
        x = Math.Min(x, Math.Max(0, Bounds.Width - _box.DesiredSize.Width - 4));
        y = Math.Min(y, Math.Max(0, Bounds.Height - _box.DesiredSize.Height - 4));
        SetLeft(_box, x);
        SetTop(_box, y);
    }
}
