// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Controls/CameraPathEditor/CameraPathViews.cs
//
// #2079 — the camera path editor's drawn views (design board 23): the top view
// (plan), the side view (elevation / log distance / height along the path) and
// the timing strip (key diamonds, playhead, speed graph). Each is one drawn
// control over CameraPathEditorViewModel; editing goes through the VM.
//   • drag a key to move it; drag the path to bend it (a key is added there and
//     dragged); double-click the path to add a key; Delete removes the selected key;
//   • drag on empty space in the top or side view to draw a new path / profile.
// Segments inside the object are drawn in #FFCC00 (colour-blind-safe warning).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Controls.CameraPathEditor;

/// <summary>Shared drawing, hit-testing and key handling for the editor's views.</summary>
public abstract class CameraPathViewBase : Control
{
    protected const double Pad = 12;
    protected const double HitKey = 8;
    protected const double HitPath = 6;

    protected static readonly IBrush Back = new SolidColorBrush(Color.Parse("#0C0C10"));
    protected static readonly IBrush Grid = new SolidColorBrush(Color.Parse("#2A2A38"));
    protected static readonly IBrush GridLabel = new SolidColorBrush(Color.Parse("#6A6A80"));
    protected static readonly IBrush PathBrush = new SolidColorBrush(Color.Parse("#4FA3FF"));
    protected static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#FFCC00"));
    protected static readonly IBrush KeyFill = new SolidColorBrush(Color.Parse("#4FA3FF"));
    protected static readonly IBrush SelFill = Brushes.White;
    protected static readonly IBrush StrokeBrush = new SolidColorBrush(Color.Parse("#E0E0E0"));
    protected static readonly IBrush PlayBrush = new SolidColorBrush(Color.Parse("#E0E0E0"));
    protected static readonly IBrush ObjectFill = new SolidColorBrush(Color.Parse("#34344A"));
    protected static readonly IBrush ObjectEdge = new SolidColorBrush(Color.Parse("#8FA8C8"));

    protected static readonly IPen GridPen = new Pen(Grid, 1);
    protected static readonly IPen PathPen = new Pen(PathBrush, 2);
    protected static readonly IPen WarnPen = new Pen(Warn, 3);
    protected static readonly IPen StrokePen = new Pen(StrokeBrush, 1.5);
    protected static readonly IPen KeyEdge = new Pen(PathBrush, 1.5);
    protected static readonly IPen PlayPen = new Pen(PlayBrush, 1);
    protected static readonly IPen ObjectPen = new Pen(ObjectEdge, 1.2, new DashStyle(new double[] { 3, 3 }, 0));

    private CameraPathEditorViewModel? _vm;

    // Drag state.
    protected int DragKey = -1;
    protected bool Drawing;
    protected bool Bending;
    protected double BendTime;
    protected readonly List<Point> Stroke = new();
    private Point _pressAt;

    protected CameraPathViewBase()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    public CameraPathEditorViewModel? Vm
    {
        get => _vm;
        set
        {
            if (_vm != null) { _vm.PathChanged -= OnVmChanged; _vm.PlayheadChanged -= OnVmChanged; }
            _vm = value;
            if (_vm != null) { _vm.PathChanged += OnVmChanged; _vm.PlayheadChanged += OnVmChanged; }
            OnVmReplaced();
            InvalidateVisual();
        }
    }

    protected virtual void OnVmReplaced() { }

    private void OnVmChanged(object? sender, EventArgs e) => OnModelChanged();

    protected virtual void OnModelChanged() => InvalidateVisual();

    protected static FormattedText Text(string s, double size, IBrush brush)
        => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);

    protected static void DrawKey(DrawingContext ctx, Point at, bool selected, bool closing, bool first)
    {
        double r = selected ? 6.5 : first ? 5.5 : 4.5;
        if (closing) ctx.DrawEllipse(null, KeyEdge, at, r, r);
        else ctx.DrawEllipse(selected ? SelFill : KeyFill, selected ? KeyEdge : null, at, r, r);
    }

    // ── Hooks the views fill ───────────────────────────────────────────────

    /// <summary>Where key <paramref name="k"/> is drawn.</summary>
    protected abstract Point KeyPoint(CameraPathViewKey k);

    /// <summary>Where sample <paramref name="s"/> is drawn.</summary>
    protected abstract Point SamplePoint(CameraPathViewSample s);

    /// <summary>Move key <paramref name="index"/> to the pointer.</summary>
    protected abstract void DragKeyTo(int index, Point p);

    /// <summary>A stroke drawn on empty space ended.</summary>
    protected virtual void FinishStroke(IReadOnlyList<Point> stroke) { }

    /// <summary>A press on empty space that isn't a stroke (a click).</summary>
    protected virtual void Click(Point p) { }

    /// <summary>The view draws strokes on empty space.</summary>
    protected virtual bool CanDraw => true;

    // ── Hit tests ──────────────────────────────────────────────────────────

    protected int HitKeyAt(Point p)
    {
        if (Vm is not { } vm) return -1;
        int best = -1;
        double bestD = HitKey;
        foreach (var k in vm.ViewKeys())
        {
            if (k.Index < 0) continue;
            var q = KeyPoint(k);
            double d = Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y));
            if (d <= bestD) { bestD = d; best = k.Index; }
        }
        return best;
    }

    /// <summary>The played time of the path point nearest <paramref name="p"/>, or null.</summary>
    protected double? HitPathAt(Point p)
    {
        if (Vm is not { } vm) return null;
        var s = vm.Samples;
        double best = HitPath;
        double? time = null;
        for (int i = 1; i < s.Count; i++)
        {
            var a = SamplePoint(s[i - 1]);
            var b = SamplePoint(s[i]);
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double len2 = dx * dx + dy * dy;
            double u = len2 > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1) : 0;
            double cx = a.X + dx * u - p.X, cy = a.Y + dy * u - p.Y;
            double d = Math.Sqrt(cx * cx + cy * cy);
            if (d <= best) { best = d; time = s[i - 1].Time + (s[i].Time - s[i - 1].Time) * u; }
        }
        return time;
    }

    // ── Input ──────────────────────────────────────────────────────────────

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Vm is not { } vm || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        var p = e.GetPosition(this);
        _pressAt = p;
        if (e.ClickCount >= 2)
        {
            if (HitPathAt(p) is { } t) vm.AddKeyAt(t);
            e.Handled = true;
            return;
        }
        int k = HitKeyAt(p);
        if (k >= 0)
        {
            vm.SelectedIndex = k;
            DragKey = k;
            BeginDrag();
        }
        else if (HitPathAt(p) is { } t && CanBend)
        {
            Bending = true;
            BendTime = t;
            BeginDrag();
        }
        else
        {
            Drawing = true;
            Stroke.Clear();
            Stroke.Add(p);
        }
        e.Pointer.Capture(this);
        e.Handled = true;
        InvalidateVisual();
    }

    /// <summary>Dragging the path adds a key there.</summary>
    protected virtual bool CanBend => true;

    /// <summary>A key or bend drag starts (freeze scales here).</summary>
    protected virtual void BeginDrag() { }

    /// <summary>A key or bend drag ended.</summary>
    protected virtual void EndDrag() { }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Vm is not { } vm) return;
        var p = e.GetPosition(this);
        if (Bending)
        {
            if (Math.Abs(p.X - _pressAt.X) + Math.Abs(p.Y - _pressAt.Y) < 3) return;
            Bending = false;
            DragKey = vm.AddKeyAt(BendTime);
        }
        if (DragKey >= 0)
        {
            DragKeyTo(DragKey, p);
            return;
        }
        if (Drawing && CanDraw)
        {
            Stroke.Add(p);
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        var p = e.GetPosition(this);
        bool wasDrag = DragKey >= 0 || Bending;
        if (Drawing)
        {
            Drawing = false;
            double len = 0;
            for (int i = 1; i < Stroke.Count; i++)
                len += Math.Abs(Stroke[i].X - Stroke[i - 1].X) + Math.Abs(Stroke[i].Y - Stroke[i - 1].Y);
            if (CanDraw && Stroke.Count >= 2 && len > 12) FinishStroke(Stroke.ToArray());
            else
            {
                if (Vm != null) Vm.SelectedIndex = -1;
                Click(p);
            }
            Stroke.Clear();
        }
        DragKey = -1;
        Bending = false;
        if (wasDrag) EndDrag();
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Vm is { } vm && (e.Key == Key.Delete || e.Key == Key.Back) && vm.HasSelectedKey)
        {
            vm.DeleteSelectedKey();
            e.Handled = true;
        }
    }

    // ── Drawing helpers ────────────────────────────────────────────────────

    protected void DrawPath(DrawingContext ctx)
    {
        if (Vm is not { } vm) return;
        var s = vm.Samples;
        for (int i = 1; i < s.Count; i++)
        {
            bool inside = s[i - 1].Inside && s[i].Inside;
            ctx.DrawLine(inside ? WarnPen : PathPen, SamplePoint(s[i - 1]), SamplePoint(s[i]));
        }
        var keys = vm.ViewKeys();
        for (int i = 0; i < keys.Count; i++)
        {
            var k = keys[i];
            if (k.Index < 0 && i == keys.Count - 1 && keys.Count > 1)
            {
                DrawKey(ctx, KeyPoint(k), false, closing: true, first: false);
                continue;
            }
            DrawKey(ctx, KeyPoint(k), k.Index == vm.SelectedIndex, false, i == 0);
        }
        // The camera at the playhead.
        if (s.Count > 0)
        {
            var at = SampleAt(vm.Playhead);
            var c = SamplePoint(at);
            var g = new StreamGeometry();
            using (var gc = g.Open())
            {
                gc.BeginFigure(new Point(c.X, c.Y - 6), true);
                gc.LineTo(new Point(c.X + 6, c.Y));
                gc.LineTo(new Point(c.X, c.Y + 6));
                gc.LineTo(new Point(c.X - 6, c.Y));
                gc.EndFigure(true);
            }
            ctx.DrawGeometry(null, PlayPen, g);
        }
        if (Stroke.Count > 1)
            for (int i = 1; i < Stroke.Count; i++) ctx.DrawLine(StrokePen, Stroke[i - 1], Stroke[i]);
    }

    protected CameraPathViewSample SampleAt(double time)
    {
        var s = Vm!.Samples;
        if (time <= s[0].Time) return s[0];
        for (int i = 1; i < s.Count; i++)
            if (s[i].Time >= time)
            {
                var a = s[i - 1];
                var b = s[i];
                double u = b.Time > a.Time ? (time - a.Time) / (b.Time - a.Time) : 0;
                return new CameraPathViewSample(time, a.PlanA + (b.PlanA - a.PlanA) * u, a.PlanB + (b.PlanB - a.PlanB) * u,
                    a.PathFraction + (b.PathFraction - a.PathFraction) * u, a.Side + (b.Side - a.Side) * u, a.Inside);
            }
        return s[^1];
    }

    protected void Caption(DrawingContext ctx, string text)
        => ctx.DrawText(Text(text, 10, GridLabel), new Point(6, Bounds.Height - 16));
}

/// <summary>The top view: the plan of the path around the target, with the
/// object's silhouette from the live distance estimate.</summary>
public sealed class CameraPathTopView : CameraPathViewBase
{
    private Bitmap? _silhouette;
    private (double A, double B, double Half) _silFor;
    private (double A, double B, double Half)? _frozen;   // the scale during a drag
    private CancellationTokenSource? _silCts;

    private (double A, double B, double Half) Frame()
    {
        if (_frozen is { } f) return f;
        var vm = Vm!;
        var (a, b) = vm.IsRelief ? (0.0, 0.0) : FracturingFog.Render.CameraPathEditing.Plan(vm.Target, vm.UpAxis);
        return (a, b, vm.ViewRadius);
    }

    private double Scale(double half) => (Math.Min(Bounds.Width, Bounds.Height) / 2 - Pad) / half;

    private Point ToView(double a, double b)
    {
        var (ca, cb, half) = Frame();
        double s = Scale(half);
        return new Point(Bounds.Width / 2 + (a - ca) * s, Bounds.Height / 2 - (b - cb) * s);
    }

    private (double A, double B) ToPlan(Point p)
    {
        var (ca, cb, half) = Frame();
        double s = Scale(half);
        return (ca + (p.X - Bounds.Width / 2) / s, cb - (p.Y - Bounds.Height / 2) / s);
    }

    protected override Point KeyPoint(CameraPathViewKey k) => ToView(k.PlanA, k.PlanB);
    protected override Point SamplePoint(CameraPathViewSample s) => ToView(s.PlanA, s.PlanB);

    protected override void BeginDrag() => _frozen = Frame();
    protected override void EndDrag() { _frozen = null; InvalidateVisual(); }

    protected override void DragKeyTo(int index, Point p)
    {
        var (a, b) = ToPlan(p);
        Vm!.MoveKeyInPlan(index, a, b);
    }

    protected override void FinishStroke(IReadOnlyList<Point> stroke)
    {
        var plan = new List<(double, double)>(stroke.Count);
        foreach (var p in stroke) plan.Add(ToPlan(p));
        Vm!.ApplyTopStroke(plan);
    }

    protected override void OnVmReplaced() => _silhouette = null;

    protected override void OnModelChanged()
    {
        base.OnModelChanged();
        RequestSilhouette();
    }

    private void RequestSilhouette()
    {
        if (Vm is not { HasEstimator: true } vm || _frozen != null) return;
        var f = Frame();
        if (_silhouette != null && Math.Abs(f.A - _silFor.A) < 1e-9 && Math.Abs(f.B - _silFor.B) < 1e-9
            && Math.Abs(f.Half - _silFor.Half) <= 0.02 * _silFor.Half) return;
        _silCts?.Cancel();
        var cts = _silCts = new CancellationTokenSource();
        const int size = 160;
        Task.Run(() =>
        {
            var sil = vm.Silhouette(size, cts.Token);
            if (sil is not { } r || cts.IsCancellationRequested) return;
            var px = new uint[size * size];
            for (int i = 0; i < px.Length; i++) px[i] = r.Mask[i] ? 0xFF34344Au : 0xFF0C0C10u;
            Dispatcher.UIThread.Post(() =>
            {
                if (cts.IsCancellationRequested) return;
                _silhouette = FractalParamsViewModel.ToBitmap(px, size, size);
                _silFor = (r.CentreA, r.CentreB, r.HalfWidth);
                InvalidateVisual();
            });
        });
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _silCts?.Cancel();
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Back, new Rect(Bounds.Size));
        if (Vm is not { } vm) return;
        var (ca, cb, half) = Frame();
        var c = ToView(ca, cb);

        if (_silhouette != null && vm.HasEstimator)
        {
            var tl = ToView(_silFor.A - _silFor.Half, _silFor.B + _silFor.Half);
            var br = ToView(_silFor.A + _silFor.Half, _silFor.B - _silFor.Half);
            ctx.DrawImage(_silhouette, new Rect(tl, br));
        }
        else
        {
            double r = vm.ObjectRadius * Scale(half);
            ctx.DrawEllipse(vm.IsRelief ? ObjectFill : null, ObjectPen, ToView(0, 0), r, r);
        }

        // Distance rings around the target (nice steps) and the 0° / 90° spokes.
        double step = NiceStep(half / 4);
        for (double r = step; r <= half * 1.42; r += step)
        {
            double px = r * Scale(half);
            ctx.DrawEllipse(null, GridPen, c, px, px);
            string label = vm.IsRelief ? $"zoom {1.0 / r:0.##}" : r.ToString("0.###", CultureInfo.InvariantCulture);
            ctx.DrawText(Text(label, 9, GridLabel), new Point(c.X + px + 2, c.Y - 12));
        }
        ctx.DrawLine(GridPen, c, ToView(ca + half * 1.5, cb));
        ctx.DrawLine(GridPen, c, ToView(ca, cb + half * 1.5));
        ctx.DrawLine(PlayPen, new Point(c.X - 4, c.Y), new Point(c.X + 4, c.Y));
        ctx.DrawLine(PlayPen, new Point(c.X, c.Y - 4), new Point(c.X, c.Y + 4));

        DrawPath(ctx);
        Caption(ctx, vm.IsRelief ? "Top view — azimuth and zoom" : "Top view — plan, target at the cross");
    }

    /// <summary>1, 2 or 5 × 10^n at or above <paramref name="raw"/> (Heckbert's nice numbers).</summary>
    internal static double NiceStep(double raw)
    {
        if (!(raw > 0) || !double.IsFinite(raw)) return 1;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double f = raw / mag;
        return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 5 ? 5 : 10) * mag;
    }
}

/// <summary>The side view: the mode's side value along the path (x = path
/// position): elevation for an orbit, log distance for a dive, height for a fly-through.</summary>
public sealed class CameraPathSideView : CameraPathViewBase
{
    private (double Min, double Max)? _frozen;

    private (double Min, double Max) Range => _frozen ?? Vm!.SideRange;

    private double X(double fraction) => Pad + fraction * (Bounds.Width - 2 * Pad);
    private double Fraction(double x) => Math.Clamp((x - Pad) / Math.Max(1, Bounds.Width - 2 * Pad), 0, 1);

    private double Y(double value)
    {
        var (lo, hi) = Range;
        double u = hi > lo ? (value - lo) / (hi - lo) : 0.5;
        return Bounds.Height - Pad - 14 - u * (Bounds.Height - 2 * Pad - 14);
    }

    private double Value(double y)
    {
        var (lo, hi) = Range;
        double u = (Bounds.Height - Pad - 14 - y) / Math.Max(1, Bounds.Height - 2 * Pad - 14);
        return lo + u * (hi - lo);
    }

    protected override Point KeyPoint(CameraPathViewKey k) => new(X(k.PathFraction), Y(k.Side));
    protected override Point SamplePoint(CameraPathViewSample s) => new(X(s.PathFraction), Y(s.Side));

    protected override void BeginDrag() => _frozen = Vm!.SideRange;
    protected override void EndDrag() { _frozen = null; InvalidateVisual(); }

    protected override void DragKeyTo(int index, Point p) => Vm!.MoveKeyInSide(index, Value(p.Y));

    protected override void FinishStroke(IReadOnlyList<Point> stroke)
    {
        var pts = new List<(double, double)>(stroke.Count);
        foreach (var p in stroke) pts.Add((Fraction(p.X), Value(p.Y)));
        Vm!.ApplySideStroke(pts);
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Back, new Rect(Bounds.Size));
        if (Vm is not { } vm) return;
        var (lo, hi) = Range;
        bool dive = vm.ModeDive && !vm.IsRelief;
        double step = CameraPathTopView.NiceStep((hi - lo) / 5);
        for (double v = Math.Ceiling(lo / step) * step; v <= hi + 1e-9; v += step)
        {
            double y = Y(v);
            ctx.DrawLine(GridPen, new Point(Pad, y), new Point(Bounds.Width - Pad, y));
            string label = dive
                ? Math.Pow(10, v).ToString("0.###E+0", CultureInfo.InvariantCulture)
                : vm.ModeOrbit || vm.IsRelief ? $"{v:0}°" : v.ToString("0.###", CultureInfo.InvariantCulture);
            ctx.DrawText(Text(label, 9, GridLabel), new Point(Pad + 2, y - 12));
        }
        if (vm.ModeOrbit && !vm.IsRelief)
            ctx.DrawLine(PlayPen, new Point(Pad, Y(0)), new Point(Bounds.Width - Pad, Y(0)));
        DrawPath(ctx);
        Caption(ctx, vm.SideTitle);
    }
}

/// <summary>The timing strip: key diamonds on a time ruler, the playhead and the
/// speed along the path; inside-the-object spans marked in #FFCC00.</summary>
public sealed class CameraPathTimingView : CameraPathViewBase
{
    private bool _scrubbing;

    private double Span => Math.Max(1e-6, Math.Max(Vm!.DurationSeconds, Vm.Effective.Duration));
    private double X(double t) => Pad + t / Span * (Bounds.Width - 2 * Pad);
    private double Time(double x) => Math.Clamp((x - Pad) / Math.Max(1, Bounds.Width - 2 * Pad), 0, 1) * Span;
    private double KeyRow => 22;

    protected override bool CanDraw => false;
    protected override bool CanBend => false;

    protected override Point KeyPoint(CameraPathViewKey k) => new(X(k.Time), KeyRow);
    protected override Point SamplePoint(CameraPathViewSample s) => new(X(s.Time), KeyRow);

    protected override void DragKeyTo(int index, Point p) => Vm!.SetKeyTime(index, Time(p.X));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Vm is { } vm && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.ClickCount < 2
            && HitKeyAt(e.GetPosition(this)) < 0)
        {
            _scrubbing = true;
            vm.SelectedIndex = -1;
            vm.Playhead = Time(e.GetPosition(this).X);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (Vm is { } v2 && e.ClickCount >= 2)
        {
            v2.AddKeyAt(Time(e.GetPosition(this).X));
            e.Handled = true;
            return;
        }
        base.OnPointerPressed(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_scrubbing && Vm is { } vm) { vm.Playhead = Time(e.GetPosition(this).X); return; }
        base.OnPointerMoved(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_scrubbing) { _scrubbing = false; e.Pointer.Capture(null); return; }
        base.OnPointerReleased(e);
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Back, new Rect(Bounds.Size));
        if (Vm is not { } vm) return;
        double top = KeyRow + 12, bottom = Bounds.Height - 18;

        // Ruler.
        double step = CameraPathTopView.NiceStep(Span / 8);
        for (double t = 0; t <= Span + 1e-9; t += step)
        {
            double x = X(t);
            ctx.DrawLine(GridPen, new Point(x, top), new Point(x, bottom));
            ctx.DrawText(Text($"{t:0.##}s", 9, GridLabel), new Point(x + 2, bottom + 2));
        }

        // Inside-the-object spans.
        if (vm.Probe is { Checked: true } probe)
            foreach (var (s, en) in probe.Inside)
                ctx.FillRectangle(Warn, new Rect(new Point(X(s), top), new Point(Math.Max(X(en), X(s) + 2), top + 4)));

        // Speed graph, scaled to its peak.
        var sp = vm.SpeedProfile;
        double peak = 0;
        foreach (var (_, v) in sp) peak = Math.Max(peak, v);
        if (sp.Count > 1 && peak > 0)
        {
            double h = bottom - top - 8;
            for (int i = 1; i < sp.Count; i++)
                ctx.DrawLine(PathPen,
                    new Point(X(sp[i - 1].Time), bottom - sp[i - 1].Speed / peak * h),
                    new Point(X(sp[i].Time), bottom - sp[i].Speed / peak * h));
            ctx.DrawText(Text("speed", 9, GridLabel), new Point(Bounds.Width - Pad - 30, top + 6));
        }

        // Keys as diamonds.
        var keys = vm.ViewKeys();
        ctx.DrawLine(GridPen, new Point(Pad, KeyRow), new Point(Bounds.Width - Pad, KeyRow));
        for (int i = 0; i < keys.Count; i++)
        {
            var k = keys[i];
            var c = KeyPoint(k);
            bool sel = k.Index >= 0 && k.Index == vm.SelectedIndex;
            double r = sel ? 7 : 5.5;
            var g = new StreamGeometry();
            using (var gc = g.Open())
            {
                gc.BeginFigure(new Point(c.X, c.Y - r), true);
                gc.LineTo(new Point(c.X + r, c.Y));
                gc.LineTo(new Point(c.X, c.Y + r));
                gc.LineTo(new Point(c.X - r, c.Y));
                gc.EndFigure(true);
            }
            if (k.Index < 0) ctx.DrawGeometry(null, KeyEdge, g);
            else ctx.DrawGeometry(sel ? SelFill : KeyFill, sel ? KeyEdge : null, g);
        }

        // Playhead.
        double px = X(vm.Playhead);
        ctx.DrawLine(PlayPen, new Point(px, 4), new Point(px, bottom));
        ctx.DrawText(Text($"{vm.Playhead:0.00}s", 9, PlayBrush), new Point(px + 3, 2));
    }
}
