// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Controls/CameraPathEditor/ZoomPathViews.cs
//
// #2193 — the camera path editor's Zoom path views, over ZoomPathEditorViewModel:
//   • ZoomPathPlaneView (top) — the complex plane over a low-res render of the overview
//     (x right = Re, y down = Im, as FF draws the plane); the played centre path, each
//     key's frame at its size and turn, the frame at the playhead. Drag a key to move
//     its centre; double-click empty space for a new last key there; the wheel zooms
//     the overview about the pointer; Delete removes the selected key.
//   • ZoomPathDepthView (side) — log zoom down the view against the shot's time across:
//     drag a key up / down for its zoom or left / right to retime it (per key); click or
//     drag elsewhere to move the playhead.

using System;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Controls.CameraPathEditor;

/// <summary>Shared look and VM plumbing for the Zoom path views (#2193).</summary>
public abstract class ZoomPathViewBase : Control
{
    protected const double Pad = 12;
    protected const double HitKey = 8;

    protected static readonly IBrush Back = new SolidColorBrush(Color.Parse("#0C0C10"));
    protected static readonly IBrush GridBrush = new SolidColorBrush(Color.Parse("#2A2A38"));
    protected static readonly IBrush GridLabel = new SolidColorBrush(Color.Parse("#6A6A80"));
    protected static readonly IBrush PathBrush = new SolidColorBrush(Color.Parse("#4FA3FF"));
    protected static readonly IBrush KeyFill = new SolidColorBrush(Color.Parse("#4FA3FF"));
    protected static readonly IBrush SelFill = Brushes.White;
    protected static readonly IBrush PlayBrush = new SolidColorBrush(Color.Parse("#E0E0E0"));

    protected static readonly IPen GridPen = new Pen(GridBrush, 1);
    protected static readonly IPen PathPen = new Pen(PathBrush, 2);
    protected static readonly IPen FramePen = new Pen(new SolidColorBrush(Color.Parse("#4FA3FF"), 0.7), 1);
    protected static readonly IPen SelFramePen = new Pen(Brushes.White, 1.5);
    protected static readonly IPen KeyEdge = new Pen(PathBrush, 1.5);
    protected static readonly IPen PlayPen = new Pen(PlayBrush, 1, new DashStyle(new double[] { 4, 3 }, 0));

    private ZoomPathEditorViewModel? _vm;

    protected ZoomPathViewBase()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    public ZoomPathEditorViewModel? Vm
    {
        get => _vm;
        set
        {
            if (_vm != null) { _vm.PathChanged -= OnVmChanged; _vm.PlayheadChanged -= OnVmChanged; }
            _vm = value;
            if (_vm != null) { _vm.PathChanged += OnVmChanged; _vm.PlayheadChanged += OnVmChanged; }
            InvalidateVisual();
        }
    }

    private void OnVmChanged(object? sender, EventArgs e) => InvalidateVisual();

    protected static FormattedText Text(string s, double size, IBrush brush)
        => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);

    protected static void DrawKey(DrawingContext ctx, Point at, bool selected, bool closing, bool first)
    {
        double r = selected ? 6.5 : first ? 5.5 : 4.5;
        if (closing) ctx.DrawEllipse(null, KeyEdge, at, r, r);
        else ctx.DrawEllipse(selected ? SelFill : KeyFill, selected ? KeyEdge : null, at, r, r);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.Delete or Key.Back && Vm is { HasSelectedKey: true } vm)
        {
            vm.DeleteKeyCommand.Execute().Subscribe(_ => { });
            e.Handled = true;
        }
    }

    protected static bool Finite(double v) => double.IsFinite(v) && Math.Abs(v) < 1e6;
}

/// <summary>#2193 — the complex plane: overview render, centre path, key frames.</summary>
public sealed class ZoomPathPlaneView : ZoomPathViewBase
{
    private Bitmap? _overview;
    private int _dragKey = -1;
    private Point _last;

    /// <summary>The overview render (set by the window when it finishes).</summary>
    public Bitmap? Overview
    {
        get => _overview;
        set { _overview = value; InvalidateVisual(); }
    }

    // The overview picture's rectangle: 16:9, fitted.
    private Rect Frame()
    {
        double aw = Math.Max(1, Bounds.Width - 2 * Pad), ah = Math.Max(1, Bounds.Height - 2 * Pad);
        double a = ZoomPathEditorViewModel.ViewAspect;
        double w = Math.Min(aw, ah * a), h = w / a;
        return new Rect(Pad + (aw - w) / 2, Pad + (ah - h) / 2, w, h);
    }

    private static Point ToScreen(Rect f, double x, double y) => new(f.Center.X + x * f.Width, f.Center.Y + y * f.Width);

    private static (double X, double Y) ToPlane(Rect f, Point p) => ((p.X - f.Center.X) / f.Width, (p.Y - f.Center.Y) / f.Width);

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Back, new Rect(Bounds.Size));
        var f = Frame();
        if (_overview != null) ctx.DrawImage(_overview, new Rect(_overview.Size), f);
        ctx.DrawRectangle(null, GridPen, f);
        ctx.DrawLine(GridPen, new Point(f.Center.X - 6, f.Center.Y), new Point(f.Center.X + 6, f.Center.Y));
        ctx.DrawLine(GridPen, new Point(f.Center.X, f.Center.Y - 6), new Point(f.Center.X, f.Center.Y + 6));
        if (Vm is not { } vm) return;

        using (ctx.PushClip(f))
        {
            // The played centre path.
            Point? prev = null;
            foreach (var s in vm.Samples)
            {
                if (!Finite(s.X) || !Finite(s.Y)) { prev = null; continue; }
                var p = ToScreen(f, s.X, s.Y);
                if (prev is { } q) ctx.DrawLine(PathPen, q, p);
                prev = p;
            }

            // Each key's frame (when it is a readable size here) and its dot.
            foreach (var k in vm.ViewKeys)
            {
                if (!Finite(k.X) || !Finite(k.Y)) continue;
                var at = ToScreen(f, k.X, k.Y);
                bool sel = k.Index == vm.SelectedKey;
                DrawTurnedFrame(ctx, at, k.FrameScale * f.Width, k.RotationDeg, sel ? SelFramePen : FramePen);
            }
            foreach (var k in vm.ViewKeys)
            {
                if (!Finite(k.X) || !Finite(k.Y)) continue;
                DrawKey(ctx, ToScreen(f, k.X, k.Y), k.Index == vm.SelectedKey, vm.IsClosingKey(k.Index), k.Index == 0);
            }

            // The frame at the playhead.
            if (vm.Samples.Count > 1)
            {
                double dur = vm.Samples[^1].Time;
                int i = dur > 0 ? (int)Math.Round(vm.Playhead / dur * (vm.Samples.Count - 1)) : 0;
                var s = vm.Samples[Math.Clamp(i, 0, vm.Samples.Count - 1)];
                if (Finite(s.X) && Finite(s.Y))
                    DrawTurnedFrame(ctx, ToScreen(f, s.X, s.Y), Math.Pow(10, OverviewL(vm) - s.ZoomLog10) * f.Width, s.RotationDeg, PlayPen);
            }
        }

        var label = Text(vm.OverviewText + " · wheel to zoom", 10, GridLabel);
        ctx.DrawText(label, new Point(f.X + 4, f.Bottom - label.Height - 2));
    }

    private static double OverviewL(ZoomPathEditorViewModel vm) => vm.OverviewPose.ZoomLog10;

    // A frame of width w (16:9) centred at c; the picture turns clockwise by rot, so the
    // world area it shows is the frame turned counter-clockwise on the plane (y down).
    private static void DrawTurnedFrame(DrawingContext ctx, Point c, double w, double rotDeg, IPen pen)
    {
        if (!(w > 3) || w > 4000) return;
        double h = w / ZoomPathEditorViewModel.ViewAspect;
        double th = -rotDeg * Math.PI / 180.0, cs = Math.Cos(th), sn = Math.Sin(th);
        Point P(double x, double y) => new(c.X + cs * x - sn * y, c.Y + sn * x + cs * y);
        var a = P(-w / 2, -h / 2); var b = P(w / 2, -h / 2); var d = P(w / 2, h / 2); var e = P(-w / 2, h / 2);
        ctx.DrawLine(pen, a, b); ctx.DrawLine(pen, b, d); ctx.DrawLine(pen, d, e); ctx.DrawLine(pen, e, a);
        ctx.DrawLine(pen, a, P(0, -h / 2 - Math.Min(8, h / 4)));   // a tick on the frame's top edge shows its turn
    }

    private int HitKeyAt(Point p)
    {
        if (Vm is not { } vm) return -1;
        var f = Frame();
        int best = -1;
        double bestD = HitKey;
        foreach (var k in vm.ViewKeys)
        {
            if (!Finite(k.X) || !Finite(k.Y)) continue;
            var q = ToScreen(f, k.X, k.Y);
            double d = Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y));
            if (d <= bestD) { bestD = d; best = k.Index; }
        }
        return best;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (Vm is not { } vm) return;
        var p = e.GetPosition(this);
        int hit = HitKeyAt(p);
        if (e.ClickCount >= 2 && hit < 0)
        {
            var (x, y) = ToPlane(Frame(), p);
            vm.AddKeyAt(x, y);
            e.Handled = true;
            return;
        }
        vm.SelectedKey = hit;
        _dragKey = hit;
        _last = p;
        if (hit >= 0) e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragKey < 0 || Vm is not { } vm) return;
        var p = e.GetPosition(this);
        var f = Frame();
        double dx = (p.X - _last.X) / f.Width, dy = (p.Y - _last.Y) / f.Width;
        if (dx == 0 && dy == 0) return;
        _last = p;
        vm.NudgeKey(_dragKey, dx, dy);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragKey = -1;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Vm is not { } vm) return;
        var (x, y) = ToPlane(Frame(), e.GetPosition(this));
        vm.ZoomOverview(e.Delta.Y > 0 ? 0.25 : -0.25, x, y);
        e.Handled = true;
    }
}

/// <summary>#2193 — log zoom along the shot's time, with the playhead.</summary>
public sealed class ZoomPathDepthView : ZoomPathViewBase
{
    private int _dragKey = -1;
    private int _axis;          // 0 = undecided, 1 = time, 2 = zoom
    private Point _press;
    private bool _scrub;
    private (double Min, double Max)? _held;   // the range while a key is dragged

    private (double Min, double Max) Range(ZoomPathEditorViewModel vm) => _held ?? vm.DepthRange;

    private Rect Plot() => new(Pad + 30, Pad, Math.Max(1, Bounds.Width - 2 * Pad - 30), Math.Max(1, Bounds.Height - 2 * Pad - 14));

    private double X(Rect r, double t, double dur) => r.X + (dur > 0 ? t / dur : 0) * r.Width;

    private static double Y(Rect r, double l, (double Min, double Max) range)
        => r.Y + (l - range.Min) / Math.Max(1e-9, range.Max - range.Min) * r.Height;   // deeper = lower

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Back, new Rect(Bounds.Size));
        if (Vm is not { } vm) return;
        var r = Plot();
        var range = Range(vm);
        double dur = vm.Effective.Duration;

        // Decade grid (thinned to ~8 lines).
        double span = range.Max - range.Min;
        double step = Math.Max(1, Math.Ceiling(span / 8));
        for (double l = Math.Ceiling(range.Min / step) * step; l <= range.Max; l += step)
        {
            double y = Y(r, l, range);
            ctx.DrawLine(GridPen, new Point(r.X, y), new Point(r.Right, y));
            var t = Text("1e" + l.ToString("0", CultureInfo.InvariantCulture), 9, GridLabel);
            ctx.DrawText(t, new Point(r.X - t.Width - 4, y - t.Height / 2));
        }
        ctx.DrawRectangle(null, GridPen, r);
        var tl = Text($"0 s … {dur:0.##} s · drag a key up/down for zoom, sideways to retime", 9, GridLabel);
        ctx.DrawText(tl, new Point(r.X, r.Bottom + 2));

        Point? prev = null;
        foreach (var s in vm.Samples)
        {
            var p = new Point(X(r, s.Time, dur), Y(r, s.ZoomLog10, range));
            if (prev is { } q) ctx.DrawLine(PathPen, q, p);
            prev = p;
        }
        foreach (var k in vm.ViewKeys)
            DrawKey(ctx, new Point(X(r, k.Time, dur), Y(r, k.ZoomLog10, range)), k.Index == vm.SelectedKey, vm.IsClosingKey(k.Index), k.Index == 0);

        double px = X(r, vm.Playhead, dur);
        ctx.DrawLine(new Pen(PlayBrush, 1), new Point(px, r.Y), new Point(px, r.Bottom));
    }

    private int HitKeyAt(Point p)
    {
        if (Vm is not { } vm) return -1;
        var r = Plot();
        var range = Range(vm);
        double dur = vm.Effective.Duration;
        int best = -1;
        double bestD = HitKey;
        foreach (var k in vm.ViewKeys)
        {
            var q = new Point(X(r, k.Time, dur), Y(r, k.ZoomLog10, range));
            double d = Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y));
            if (d <= bestD) { bestD = d; best = k.Index; }
        }
        return best;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (Vm is not { } vm) return;
        var p = e.GetPosition(this);
        int hit = HitKeyAt(p);
        _press = p;
        _axis = 0;
        if (hit >= 0)
        {
            vm.SelectedKey = hit;
            _dragKey = hit;
            _held = vm.DepthRange;
        }
        else
        {
            _scrub = true;
            SetPlayhead(vm, p);
        }
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void SetPlayhead(ZoomPathEditorViewModel vm, Point p)
    {
        var r = Plot();
        vm.Playhead = Math.Clamp((p.X - r.X) / r.Width, 0, 1) * vm.Effective.Duration;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Vm is not { } vm) return;
        var p = e.GetPosition(this);
        if (_scrub) { SetPlayhead(vm, p); return; }
        if (_dragKey < 0) return;
        if (_axis == 0)
        {
            double ax = Math.Abs(p.X - _press.X), ay = Math.Abs(p.Y - _press.Y);
            if (Math.Max(ax, ay) < 4) return;
            _axis = ax > ay ? 1 : 2;
        }
        var r = Plot();
        if (_axis == 1)
            vm.MoveKeyTime(_dragKey, Math.Clamp((p.X - r.X) / r.Width, 0, 1) * vm.Effective.Duration);
        else
        {
            // The range is held while dragging so the key follows the pointer.
            var range = Range(vm);
            double l = range.Min + (p.Y - r.Y) / r.Height * (range.Max - range.Min);
            vm.SetKeyZoom(_dragKey, Math.Round(l * 100) / 100);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragKey = -1;
        _scrub = false;
        _held = null;
        e.Pointer.Capture(null);
        InvalidateVisual();
    }
}
