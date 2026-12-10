// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Controls/AnimationEditor/AnimationEditorControls.cs
//
// #2080 — the Animation Editor's drawn controls (UI redesign board 24):
//   • AnimationCurvesView — every track's motion over the animation length, the
//     selected one highlighted, a yellow playhead to scrub (click a curve to
//     select its track);
//   • RangeBar — Min / Max thumbs over the parameter's allowed range;
//   • MotionShapeGlyph — the little picture on each shape button.
// Curves and glyphs come from AnimationMotion, the sampler the animators play.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

using FracturingFog.Abstractions.Animation;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Controls.AnimationEditor;

/// <summary>Motion over time: all tracks between their Min and Max.</summary>
public sealed class AnimationCurvesView : Control
{
    private const double PadX = 8, PadTop = 8, PadBottom = 18;

    private static readonly IBrush Back = new SolidColorBrush(Color.Parse("#111114"));
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.Parse("#26262E")), 1);
    private static readonly IBrush Label = new SolidColorBrush(Color.Parse("#6A6A80"));
    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IPen PlayPen = new Pen(Yellow, 2);

    private AnimationEditorViewModel? _vm;
    private bool _scrub;

    public AnimationCurvesView()
    {
        ClipToBounds = true;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public AnimationEditorViewModel? Vm
    {
        get => _vm;
        set
        {
            if (_vm != null) _vm.CurvesChanged -= OnChanged;
            _vm = value;
            if (_vm != null) _vm.CurvesChanged += OnChanged;
            InvalidateVisual();
        }
    }

    private void OnChanged(object? sender, EventArgs e) => InvalidateVisual();

    private double PlotW => Math.Max(1, Bounds.Width - 2 * PadX);
    private double PlotH => Math.Max(1, Bounds.Height - PadTop - PadBottom);
    private double X(double t) => PadX + t / Math.Max(1e-9, _vm!.ChartLength) * PlotW;
    private double Y(double y) => PadTop + (1 - y) * PlotH;
    private double TimeAt(double x) => Math.Clamp((x - PadX) / PlotW, 0, 1) * _vm!.ChartLength;

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Back, new Rect(Bounds.Size));
        if (_vm is not { } vm) return;
        double len = vm.ChartLength;

        // Time grid (1-2-5 steps) and the Min / middle / Max lines.
        double step = NiceStep(len / 6);
        for (double t = 0; t <= len + 1e-9; t += step)
        {
            double x = X(t);
            ctx.DrawLine(GridPen, new Point(x, PadTop), new Point(x, PadTop + PlotH));
            ctx.DrawText(Text($"{t:0.##} s", Label), new Point(x + 3, Bounds.Height - PadBottom + 2));
        }
        foreach (double y in new[] { 0.0, 0.5, 1.0 })
            ctx.DrawLine(GridPen, new Point(PadX, Y(y)), new Point(PadX + PlotW, Y(y)));

        // Unselected first, the selected track on top.
        foreach (var row in vm.Tracks)
            if (!ReferenceEquals(row, vm.SelectedTrack)) DrawTrack(ctx, vm, row, selected: false);
        if (vm.SelectedTrack is { } sel) DrawTrack(ctx, vm, sel, selected: true);

        double px = X(vm.Playhead);
        ctx.DrawLine(PlayPen, new Point(px, 0), new Point(px, PadTop + PlotH));
    }

    private void DrawTrack(DrawingContext ctx, AnimationEditorViewModel vm, AnimationTrackRowViewModel row, bool selected)
    {
        var colour = Color.Parse(row.Color);
        byte alpha = !row.Enabled ? (byte)0x50 : selected ? (byte)0xFF : (byte)0xA0;
        var brush = new SolidColorBrush(Color.FromArgb(alpha, colour.R, colour.G, colour.B));
        var pen = new Pen(brush, selected ? 2.5 : 1.4);
        DrawCurve(ctx, vm.SampleCurve(row), pen);
        if (row.IsComplex)
            DrawCurve(ctx, vm.SampleCurve(row, imaginary: true),
                new Pen(brush, selected ? 1.6 : 1.0, new DashStyle(new double[] { 4, 3 }, 0)));
    }

    private void DrawCurve(DrawingContext ctx, IReadOnlyList<AnimationCurvePoint> pts, IPen pen)
    {
        if (pts.Count < 2) return;
        var g = new StreamGeometry();
        using (var gc = g.Open())
        {
            gc.BeginFigure(new Point(X(pts[0].Time), Y(pts[0].Y)), false);
            for (int i = 1; i < pts.Count; i++)
            {
                // A sawtooth's wrap is a jump, not a line across the plot.
                if (Math.Abs(pts[i].Y - pts[i - 1].Y) > 0.5 && pts.Count > 60)
                {
                    gc.EndFigure(false);
                    gc.BeginFigure(new Point(X(pts[i].Time), Y(pts[i].Y)), false);
                    continue;
                }
                gc.LineTo(new Point(X(pts[i].Time), Y(pts[i].Y)));
            }
            gc.EndFigure(false);
        }
        ctx.DrawGeometry(null, pen, g);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_vm is not { } vm || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        var p = e.GetPosition(this);
        // Near a curve (not the playhead): select that track.
        if (Math.Abs(p.X - X(vm.Playhead)) > 6 && NearestTrack(vm, p) is { } row)
        {
            vm.SelectedTrack = row;
            e.Handled = true;
            return;
        }
        _scrub = true;
        e.Pointer.Capture(this);
        vm.ScrubTo(TimeAt(p.X));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_scrub && _vm != null) _vm.ScrubTo(TimeAt(e.GetPosition(this).X));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_scrub) return;
        _scrub = false;
        e.Pointer.Capture(null);
        _vm?.EndScrub();
    }

    private AnimationTrackRowViewModel? NearestTrack(AnimationEditorViewModel vm, Point p)
    {
        double t = TimeAt(p.X);
        AnimationTrackRowViewModel? best = null;
        double bestD = 7;
        foreach (var row in vm.Tracks)
        {
            foreach (bool im in row.IsComplex ? new[] { false, true } : new[] { false })
            {
                var pts = vm.SampleCurve(row, 120, im);
                int i = (int)Math.Round(t / Math.Max(1e-9, vm.ChartLength) * (pts.Count - 1));
                i = Math.Clamp(i, 0, pts.Count - 1);
                double d = Math.Abs(Y(pts[i].Y) - p.Y);
                if (d < bestD) { bestD = d; best = row; }
            }
        }
        return best;
    }

    private static FormattedText Text(string s, IBrush brush)
        => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 9, brush);

    /// <summary>1, 2 or 5 × 10^n at or above <paramref name="raw"/> (Heckbert's
    /// nice numbers; see Docs/Resources-Bibliography.md#nice-numbers).</summary>
    internal static double NiceStep(double raw)
    {
        if (!(raw > 0) || !double.IsFinite(raw)) return 1;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double f = raw / mag;
        return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 5 ? 5 : 10) * mag;
    }
}

/// <summary>Min / Max thumbs over a parameter's allowed range.</summary>
public sealed class RangeBar : Control
{
    public static readonly StyledProperty<double> RangeMinProperty =
        AvaloniaProperty.Register<RangeBar, double>(nameof(RangeMin));
    public static readonly StyledProperty<double> RangeMaxProperty =
        AvaloniaProperty.Register<RangeBar, double>(nameof(RangeMax), 1.0);
    public static readonly StyledProperty<double> LowProperty =
        AvaloniaProperty.Register<RangeBar, double>(nameof(Low), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<double> HighProperty =
        AvaloniaProperty.Register<RangeBar, double>(nameof(High), 1.0, defaultBindingMode: BindingMode.TwoWay);

    public double RangeMin { get => GetValue(RangeMinProperty); set => SetValue(RangeMinProperty, value); }
    public double RangeMax { get => GetValue(RangeMaxProperty); set => SetValue(RangeMaxProperty, value); }
    public double Low { get => GetValue(LowProperty); set => SetValue(LowProperty, value); }
    public double High { get => GetValue(HighProperty); set => SetValue(HighProperty, value); }

    private const double Pad = 9;
    private static readonly IBrush Track = new SolidColorBrush(Color.Parse("#34343E"));
    private static readonly IBrush Fill = new SolidColorBrush(Color.Parse("#4FA3FF"));
    private static readonly IBrush Thumb = Brushes.White;
    private static readonly IPen ThumbEdge = new Pen(new SolidColorBrush(Color.Parse("#4FA3FF")), 1.5);

    private int _drag;   // 0 none, 1 low, 2 high

    static RangeBar()
    {
        AffectsRender<RangeBar>(RangeMinProperty, RangeMaxProperty, LowProperty, HighProperty);
    }

    public RangeBar()
    {
        Height = 22;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    private double Span => RangeMax > RangeMin ? RangeMax - RangeMin : 1;
    private double XOf(double v) => Pad + Math.Clamp((v - RangeMin) / Span, 0, 1) * Math.Max(1, Bounds.Width - 2 * Pad);
    private double ValueAt(double x) => RangeMin + Math.Clamp((x - Pad) / Math.Max(1, Bounds.Width - 2 * Pad), 0, 1) * Span;

    /// <summary>A value snapped to about 1/1000 of the range (tested).</summary>
    public static double Snap(double v, double rangeMin, double rangeMax)
    {
        double span = rangeMax - rangeMin;
        if (!(span > 0)) return v;
        double step = Math.Pow(10, Math.Floor(Math.Log10(span)) - 3);
        return Math.Round(v / step) * step;
    }

    public override void Render(DrawingContext ctx)
    {
        double cy = Bounds.Height / 2;
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        ctx.FillRectangle(Track, new Rect(Pad, cy - 2, Math.Max(1, Bounds.Width - 2 * Pad), 4));
        double a = XOf(Math.Min(Low, High)), b = XOf(Math.Max(Low, High));
        ctx.FillRectangle(Fill, new Rect(a, cy - 2, Math.Max(2, b - a), 4));
        ctx.DrawEllipse(Thumb, ThumbEdge, new Point(XOf(Low), cy), 7, 7);
        if (Math.Abs(High - Low) > 1e-12) ctx.DrawEllipse(Thumb, ThumbEdge, new Point(XOf(High), cy), 7, 7);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var x = e.GetPosition(this).X;
        double dl = Math.Abs(x - XOf(Low)), dh = Math.Abs(x - XOf(High));
        // Equal thumbs: drag the one in the direction the pointer goes (High to the right).
        _drag = dl < dh ? 1 : dh < dl ? 2 : (x >= XOf(High) ? 2 : 1);
        e.Pointer.Capture(this);
        MoveTo(x);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag != 0) MoveTo(e.GetPosition(this).X);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _drag = 0;
        e.Pointer.Capture(null);
    }

    private void MoveTo(double x)
    {
        double v = Snap(ValueAt(x), RangeMin, RangeMax);
        if (_drag == 1) Low = v;
        else if (_drag == 2) High = v;
    }
}

/// <summary>The picture on a shape button, drawn from the shared sampler.</summary>
public sealed class MotionShapeGlyph : Control
{
    public static readonly StyledProperty<AnimationMode> ModeProperty =
        AvaloniaProperty.Register<MotionShapeGlyph, AnimationMode>(nameof(Mode));
    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<MotionShapeGlyph, IBrush?>(nameof(Stroke), new SolidColorBrush(Color.Parse("#E8E070")));

    public AnimationMode Mode { get => GetValue(ModeProperty); set => SetValue(ModeProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    static MotionShapeGlyph()
    {
        AffectsRender<MotionShapeGlyph>(ModeProperty, StrokeProperty);
    }

    public MotionShapeGlyph()
    {
        Width = 60;
        Height = 26;
    }

    /// <summary>The glyph's points in a unit box (x, y in 0..1, y up).</summary>
    public static IReadOnlyList<(double X, double Y)> GlyphPoints(AnimationMode mode, int samples = 64)
    {
        var pts = new List<(double, double)>(samples + 1);
        switch (mode)
        {
            case AnimationMode.Lissajous:
                for (int i = 0; i <= samples; i++)
                {
                    double a = 2 * Math.PI * i / samples;
                    pts.Add((0.5 + 0.32 * Math.Cos(a), 0.5 + 0.42 * Math.Sin(a)));
                }
                break;
            case AnimationMode.CardioidApproach:
                // The main cardioid c(θ) = e^{2πiθ}/2 − e^{4πiθ}/4 (x ∈ [−0.75, 0.25], |y| ≤ 0.65).
                for (int i = 0; i <= samples; i++)
                {
                    Complex c = ParabolicImplosionMath.CardioidPoint((double)i / samples);
                    pts.Add(((c.Real + 0.75) / 1.0 * 0.7 + 0.15, 0.5 + c.Imaginary / 0.65 * 0.42));
                }
                break;
            default:
                var track = new AnimationTrack { Mode = mode, Min = 0, Max = 1, FrequencyHz = 1 };
                for (int i = 0; i <= samples; i++)
                {
                    double t = 2.0 * i / samples;   // two cycles
                    double y = mode == AnimationMode.Hold ? 0.5 : AnimationMotion.Scalar(track, AnimationMotion.PhaseAt(track, t));
                    pts.Add(((double)i / samples, 0.1 + 0.8 * y));
                }
                break;
        }
        return pts;
    }

    public override void Render(DrawingContext ctx)
    {
        var pts = GlyphPoints(Mode);
        var pen = new Pen(Stroke ?? Brushes.White, 1.6);
        double w = Bounds.Width, h = Bounds.Height;
        for (int i = 1; i < pts.Count; i++)
        {
            if (Mode == AnimationMode.Linear && pts[i].Y < pts[i - 1].Y - 0.3)
            {
                // The sawtooth's drop is drawn straight down.
                ctx.DrawLine(pen, new Point(pts[i - 1].X * w, (1 - pts[i - 1].Y) * h), new Point(pts[i - 1].X * w, (1 - pts[i].Y) * h));
                continue;
            }
            ctx.DrawLine(pen, new Point(pts[i - 1].X * w, (1 - pts[i - 1].Y) * h), new Point(pts[i].X * w, (1 - pts[i].Y) * h));
        }
    }
}
