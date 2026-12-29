// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2078 — the Scene Editor timeline (board 22). One drawn control for every lane
// so the playhead runs straight through them and zoom / scroll stay shared:
//
//   time        ruler + playhead (click / drag to scrub)
//   Shots       clips with the region's picture; drag to reorder, right edge =
//               duration, the stripes at a clip's start = its transition (drag)
//   Camera      the selected shot's keys (diamonds): click selects, drag
//               retimes, double-click adds a key on the path
//   <global>    one lane per scene global track: the curve and its keys (drag
//               time + value, double-click adds)
//   + Global    adds a track (menu of the looks that have none)
//   Audio       the audio file's level
//   Audio → X   each audio binding's output over the file
//
// Library cards drop here: a region on the Shots lane inserts a shot; a theme
// or animation on a clip assigns it. Every edit goes through the view model.
// Ctrl + wheel zooms about the pointer, Shift + wheel scrolls, Delete removes
// the selected key. Lane rows come from SceneEditorViewModel.Lanes, which the
// label column shares, so the two stay aligned.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.Abstractions.Animation;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Controls.SceneTimeline;

/// <summary>The drawn Scene Editor timeline (#2078).</summary>
public sealed class SceneTimelineCanvas : Control
{
    /// <summary>In-process drag format for library cards: "Regions|name".</summary>
    public static readonly DataFormat<string> AssetFormat = DataFormat.CreateInProcessFormat<string>("ff-scene-timeline-asset");

    private static readonly IBrush Back = new SolidColorBrush(Color.Parse("#1A1A1A"));
    private static readonly IBrush LaneAlt = new SolidColorBrush(Color.Parse("#1E1E1E"));
    private static readonly IPen LaneLine = new Pen(new SolidColorBrush(Color.Parse("#2A2A2A")), 1);
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#8C8C8C"));
    private static readonly IBrush Text = new SolidColorBrush(Color.Parse("#DCDCDC"));
    private static readonly IBrush ClipFill = new SolidColorBrush(Color.Parse("#2B2B2B"));
    private static readonly IPen ClipEdge = new Pen(new SolidColorBrush(Color.Parse("#3C3C3C")), 1);
    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IPen YellowPen = new Pen(Yellow, 2);
    private static readonly IPen SelectedClip = new Pen(new SolidColorBrush(Color.Parse("#C8C864")), 2);
    private static readonly IPen Stripe = new Pen(new SolidColorBrush(Color.Parse("#B49B32")), 2);
    private static readonly IBrush StripeBack = new SolidColorBrush(Color.Parse("#2A2716"));
    private static readonly IBrush KeyFill = new SolidColorBrush(Color.Parse("#A8A8A8"));
    private static readonly IPen KeyEdge = new Pen(new SolidColorBrush(Color.Parse("#141414")), 1);
    private static readonly IBrush Wave = new SolidColorBrush(Color.Parse("#4E8A64"));
    private static readonly IBrush BindingBar = new SolidColorBrush(Color.Parse("#3B4A6B"));
    private static readonly IBrush BindingCurve = new SolidColorBrush(Color.Parse("#8FA8E0"));
    private static readonly IBrush DropMarker = new SolidColorBrush(Color.Parse("#FFCC00"));

    // Global track colours: yellow / blue / lilac / white / amber — never a
    // red-against-green pair (the author is red / green colour-blind).
    private static readonly Color[] TrackColours =
    {
        Color.Parse("#FFCC00"), Color.Parse("#6FA8DC"), Color.Parse("#C8A2E8"), Color.Parse("#E6E6E6"), Color.Parse("#E0A040"),
    };

    private readonly TimelineScale _scale = new();
    private SceneEditorViewModel? _vm;
    private bool _fitted;

    // Drag state.
    private enum DragKind { None, Scrub, Resize, Transition, Reorder, CameraKey, GlobalKey }
    private DragKind _drag;
    private SceneShotRowViewModel? _dragShot;
    private CameraKeyRowViewModel? _dragCamKey;
    private View2DKeyRowViewModel? _dragCam2DKey;   // #2224
    private SceneGlobalTrackRowViewModel? _dragTrack;
    private SceneGlobalKeyRowViewModel? _dragGlobalKey;
    private (double Top, double Height) _dragLane;
    private Point _pressAt;
    private const double DeadZone = 4;   // a click with a shaking hand changes nothing (#2463)
    private bool _dragMoved;
    private Vector _grab;                // from the edge or key to the mouse at the press
    private double _scrubTo;
    private Action? _undo;
    private double _reorderX;
    private double _slotStart;

    // Library drop feedback.
    private double? _dropInsertX;
    private SceneShotRowViewModel? _dropShot;

    public SceneTimelineCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => { _dropInsertX = null; _dropShot = null; InvalidateVisual(); });
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    /// <summary>The scale (for the horizontal scroll bar).</summary>
    public TimelineScale Scale => _scale;

    /// <summary>Raised after zoom / scroll changes (the scroll bar follows).</summary>
    public event EventHandler? ViewChanged;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm != null)
        {
            _vm.TimelineChanged -= OnModelChanged;
            _vm.FitRequested -= OnFit;
        }
        _vm = DataContext as SceneEditorViewModel;
        if (_vm != null)
        {
            _vm.TimelineChanged += OnModelChanged;
            _vm.FitRequested += OnFit;
        }
        _fitted = false;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void OnFit(object? sender, EventArgs e) => FitAll();

    /// <summary>Show the whole scene.</summary>
    public void FitAll()
    {
        if (_vm == null || Bounds.Width <= 0) return;
        _scale.Fit(_vm.TotalSeconds, Bounds.Width);
        ViewChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    private bool _redrawQueued;
    private void OnModelChanged(object? sender, EventArgs e)
    {
        if (_redrawQueued) return;
        _redrawQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _redrawQueued = false;
            InvalidateMeasure();
            InvalidateVisual();
        }, DispatcherPriority.Render);
    }

    /// <summary>Set the scroll (scroll bar).</summary>
    public void SetScroll(double seconds)
    {
        _scale.ScrollSeconds = seconds;
        if (_vm != null) _scale.ClampScroll(_vm.TotalSeconds, Bounds.Width);
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double h = 0;
        if (_vm != null) foreach (var l in _vm.Lanes) h += l.Height;
        double w = double.IsFinite(availableSize.Width) ? availableSize.Width : 600;
        return new Size(w, h);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (!_fitted && _vm != null && e.NewSize.Width > 0)
        {
            _fitted = true;
            _scale.Fit(_vm.TotalSeconds, e.NewSize.Width);
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // ── Layout helpers ──────────────────────────────────────────────────────

    private IEnumerable<(SceneTimelineLane Lane, double Top)> LaneRows()
    {
        if (_vm == null) yield break;
        double y = 0;
        foreach (var l in _vm.Lanes)
        {
            yield return (l, y);
            y += l.Height;
        }
    }

    private (SceneTimelineLane Lane, double Top)? LaneAt(double y)
    {
        foreach (var r in LaneRows())
            if (y >= r.Top && y < r.Top + r.Lane.Height) return r;
        return null;
    }

    private (double Top, double Height)? LaneOf(SceneLaneKind kind)
    {
        foreach (var r in LaneRows()) if (r.Lane.Kind == kind) return (r.Top, r.Lane.Height);
        return null;
    }

    private static FormattedText Label(string s, double size, IBrush brush, FontWeight weight = FontWeight.Normal)
        => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), size, brush);

    private double ValueY(SceneGlobalTrackRowViewModel track, double value, double top, double height)
    {
        var (lo, hi) = track.Range;
        double u = (value - lo) / (hi - lo);
        return top + height - 5 - u * (height - 10);
    }

    private double YValue(SceneGlobalTrackRowViewModel track, double y, double top, double height)
    {
        var (lo, hi) = track.Range;
        double u = (top + height - 5 - y) / Math.Max(1, height - 10);
        return lo + Math.Clamp(u, 0, 1) * (hi - lo);
    }

    // ── Drawing ─────────────────────────────────────────────────────────────

    public override void Render(DrawingContext ctx)
    {
        var b = new Rect(Bounds.Size);
        ctx.FillRectangle(Back, b);
        if (_vm == null) return;
        var slots = _vm.ShotSlots();
        int laneIndex = 0;
        foreach (var (lane, top) in LaneRows())
        {
            var r = new Rect(0, top, b.Width, lane.Height);
            if (laneIndex++ % 2 == 1) ctx.FillRectangle(LaneAlt, r);
            switch (lane.Kind)
            {
                case SceneLaneKind.Ruler: DrawRuler(ctx, r); break;
                case SceneLaneKind.Shots: DrawShots(ctx, r, slots); break;
                case SceneLaneKind.Camera: DrawCamera(ctx, r, slots); break;
                case SceneLaneKind.Global when lane.Item is SceneGlobalTrackRowViewModel g: DrawGlobal(ctx, r, g); break;
                case SceneLaneKind.AddGlobal:
                    ctx.DrawText(Label(_vm.CanAddGlobalTrack ? string.Join(" · ", _vm.AvailableGlobalTargets.Select(SceneEditorViewModel.GlobalTargetLabel)) : "every look has a track", 11, Dim),
                        new Point(10, r.Y + (r.Height - 14) / 2));
                    break;
                case SceneLaneKind.Audio: DrawAudio(ctx, r); break;
                case SceneLaneKind.AudioBinding when lane.Item is SceneAudioTrackRowViewModel a: DrawBinding(ctx, r, a); break;
            }
            ctx.DrawLine(LaneLine, new Point(0, r.Bottom - 0.5), new Point(b.Width, r.Bottom - 0.5));
        }

        // End of scene.
        double endX = _scale.X(_vm.TotalSeconds);
        if (endX > 0 && endX < b.Width)
            ctx.DrawLine(new Pen(new SolidColorBrush(Color.Parse("#4A4A4A")), 1, new DashStyle(new double[] { 3, 3 }, 0)), new Point(endX, 0), new Point(endX, b.Height));

        // Library drop marker.
        if (_dropInsertX is { } dx && LaneOf(SceneLaneKind.Shots) is { } sl)
            ctx.FillRectangle(DropMarker, new Rect(dx - 1.5, sl.Top + 3, 3, sl.Height - 6));

        // Playhead.
        double px = _scale.X(_vm.PlayheadSeconds);
        if (px >= -2 && px <= b.Width + 2)
        {
            ctx.DrawLine(YellowPen, new Point(px, 0), new Point(px, b.Height));
            var head = new StreamGeometry();
            using (var g = head.Open())
            {
                g.BeginFigure(new Point(px - 6, 0), true);
                g.LineTo(new Point(px + 6, 0));
                g.LineTo(new Point(px, 8));
                g.EndFigure(true);
            }
            ctx.DrawGeometry(Yellow, null, head);
        }
    }

    private void DrawRuler(DrawingContext ctx, Rect r)
    {
        double step = TimelineScale.TickStep(_scale.PixelsPerSecond);
        double first = Math.Max(0, Math.Floor(_scale.Seconds(0) / step) * step);
        var tick = new Pen(Dim, 1);
        for (double t = first; ; t += step)
        {
            double x = _scale.X(t);
            if (x > r.Width) break;
            if (x < -40) continue;
            ctx.DrawLine(tick, new Point(x, r.Bottom - 6), new Point(x, r.Bottom));
            ctx.DrawText(Label(TimelineScale.Label(t, step), 10, Dim), new Point(x + 3, r.Y + 3));
            if (step <= 0) break;
        }
    }

    private void DrawShots(DrawingContext ctx, Rect lane, IReadOnlyList<SceneShotSlot> slots)
    {
        if (_vm == null) return;
        if (slots.Count == 0)
        {
            ctx.DrawText(Label("No shots yet: drag a region here from Add to timeline.", 11, Dim), new Point(12, lane.Y + 22));
            return;
        }
        foreach (var s in slots)
        {
            double x0 = _scale.X(s.Start), x1 = _scale.X(s.End);
            if (_drag == DragKind.Reorder && _dragMoved && ReferenceEquals(s.Row, _dragShot))
            {
                double w = x1 - x0;
                x0 = _reorderX - w / 2;
                x1 = x0 + w;
            }
            if (x1 < 0 || x0 > lane.Width) continue;
            var rc = new Rect(x0 + 1, lane.Y + 4, Math.Max(2, x1 - x0 - 2), lane.Height - 8);
            bool selected = ReferenceEquals(s.Row, _vm.SelectedShot);
            bool dropTarget = ReferenceEquals(s.Row, _dropShot);
            ctx.DrawRectangle(ClipFill, selected || dropTarget ? SelectedClip : ClipEdge, rc, 4, 4);

            using (ctx.PushClip(rc.Deflate(1)))
            {
                double textX = rc.X + 6;
                double thumbW = Math.Min(rc.Height * 1.25, rc.Width * 0.4);
                if (thumbW > 18 && _vm.ShotThumbnail(s.Row) is { } bmp)
                {
                    var dest = new Rect(rc.X + 1, rc.Y + 1, thumbW, rc.Height - 2);
                    var src = CoverSource(bmp.Size, dest.Size);
                    ctx.DrawImage(bmp, src, dest);
                    textX = dest.Right + 6;
                }
                // Transition stripes over the clip's opening window.
                if (s.TransitionSeconds > 0)
                {
                    double tw = s.TransitionSeconds * _scale.PixelsPerSecond;
                    var tr = new Rect(rc.X, rc.Y, Math.Min(tw, rc.Width), rc.Height);
                    ctx.FillRectangle(StripeBack, tr, 0);
                    using (ctx.PushClip(tr))
                        for (double d = -tr.Height; d < tr.Width; d += 7)
                            ctx.DrawLine(Stripe, new Point(tr.X + d, tr.Bottom), new Point(tr.X + d + tr.Height, tr.Y));
                }
                string name = string.IsNullOrWhiteSpace(s.Row.Name) ? $"shot {s.Index + 1}" : s.Row.Name;
                ctx.DrawText(Label(name, 12, Text, FontWeight.SemiBold), new Point(textX, rc.Y + 6));
                string sub = string.Create(CultureInfo.InvariantCulture, $"{s.Row.FractalType} · {s.Duration:0.#}s");
                if (s.TransitionSeconds > 0) sub += string.Create(CultureInfo.InvariantCulture, $" · {s.Row.Transition} {s.TransitionSeconds:0.#}s");
                ctx.DrawText(Label(sub, 10.5, Dim), new Point(textX, rc.Y + 24));
            }
            // Right-edge grip.
            ctx.FillRectangle(selected ? Yellow : Dim, new Rect(rc.Right - 3, rc.Y + rc.Height / 2 - 8, 2, 16));
        }
    }

    // Crop the picture to fill the box (like UniformToFill).
    private static Rect CoverSource(Size img, Size box)
    {
        if (img.Width <= 0 || img.Height <= 0 || box.Width <= 0 || box.Height <= 0) return new Rect(img);
        double s = Math.Max(box.Width / img.Width, box.Height / img.Height);
        double w = box.Width / s, h = box.Height / s;
        return new Rect((img.Width - w) / 2, (img.Height - h) / 2, w, h);
    }

    private void DrawDiamond(DrawingContext ctx, Point c, double r, IBrush fill)
    {
        var g = new StreamGeometry();
        using (var o = g.Open())
        {
            o.BeginFigure(new Point(c.X, c.Y - r), true);
            o.LineTo(new Point(c.X + r, c.Y));
            o.LineTo(new Point(c.X, c.Y + r));
            o.LineTo(new Point(c.X - r, c.Y));
            o.EndFigure(true);
        }
        ctx.DrawGeometry(fill, KeyEdge, g);
    }

    private void DrawCamera(DrawingContext ctx, Rect lane, IReadOnlyList<SceneShotSlot> slots)
    {
        if (_vm?.SelectedShot is not { } row) return;
        var slot = slots.FirstOrDefault(s => ReferenceEquals(s.Row, row));
        if (slot.Row == null) return;
        // The selected shot's span, faintly.
        double x0 = _scale.X(slot.Start), x1 = _scale.X(slot.End);
        ctx.FillRectangle(new SolidColorBrush(Color.Parse("#232323")), new Rect(x0, lane.Y + 3, Math.Max(0, x1 - x0), lane.Height - 6));
        if (row.Supports2DCamera)   // #2224 — a 2-D shot's 2D keys
        {
            if (row.Camera2DKeys.Count == 0)
            {
                ctx.DrawText(Label("2D shot: Capture view as key to start a zoom", 10.5, Dim), new Point(Math.Max(6, x0 + 6), lane.Y + 8));
                return;
            }
            double cy2 = lane.Y + lane.Height / 2;
            foreach (var k in row.Camera2DKeys)
            {
                double x = _scale.X(slot.Start + Math.Min(k.Time, slot.Duration));
                bool sel = ReferenceEquals(k, _vm.SelectedCamera2DKey);
                DrawDiamond(ctx, new Point(x, cy2), sel ? 8 : 7, sel ? Yellow : KeyFill);
            }
            return;
        }
        if (!row.Supports3DCamera)
        {
            ctx.DrawText(Label("no camera keys for this shot", 10.5, Dim), new Point(Math.Max(6, x0 + 6), lane.Y + 8));
            return;
        }
        if (row.CameraKeys.Count == 0)
        {
            ctx.DrawText(Label("double-click to add a key", 10.5, Dim), new Point(Math.Max(6, x0 + 6), lane.Y + 8));
            return;
        }
        double cy = lane.Y + lane.Height / 2;
        foreach (var k in row.CameraKeys)
        {
            double x = _scale.X(slot.Start + Math.Min(k.Time, slot.Duration));
            bool sel = ReferenceEquals(k, _vm.SelectedCameraKey);
            DrawDiamond(ctx, new Point(x, cy), sel ? 8 : 7, sel ? Yellow : KeyFill);
        }
    }

    private void DrawGlobal(DrawingContext ctx, Rect lane, SceneGlobalTrackRowViewModel track)
    {
        if (_vm == null) return;
        int ci = Math.Max(0, _vm.GlobalTracks.IndexOf(track)) % TrackColours.Length;
        var brush = new SolidColorBrush(TrackColours[ci]);
        var pen = new Pen(brush, 1.6);
        if (track.Keys.Count > 0)
        {
            var t = track.ToTrack();
            var g = new StreamGeometry();
            using (var o = g.Open())
            {
                bool started = false;
                for (double x = 0; x <= lane.Width; x += 2)
                {
                    double v = t.Evaluate(_scale.Seconds(x));
                    var p = new Point(x, ValueY(track, v, lane.Y, lane.Height));
                    if (!started) { o.BeginFigure(p, false); started = true; }
                    else o.LineTo(p);
                }
                if (started) o.EndFigure(false);
            }
            ctx.DrawGeometry(null, pen, g);
        }
        foreach (var k in track.Keys)
        {
            double x = _scale.X(k.Time);
            if (x < -8 || x > lane.Width + 8) continue;
            bool sel = ReferenceEquals(k, _vm.SelectedGlobalKey);
            double y = ValueY(track, k.Value, lane.Y, lane.Height);
            ctx.DrawEllipse(sel ? Yellow : brush, KeyEdge, new Point(x, y), sel ? 5.5 : 4.5, sel ? 5.5 : 4.5);
        }
    }

    private void DrawAudio(DrawingContext ctx, Rect lane)
    {
        var env = _vm?.AudioEnvelope;
        if (env == null || env.Frames.Length == 0)
        {
            ctx.DrawText(Label(_vm?.AudioLaneHint ?? "", 10.5, Dim), new Point(10, lane.Y + 12));
            return;
        }
        float peak = 1e-6f;
        foreach (var f in env.Frames) if (f.Rms > peak) peak = f.Rms;
        double mid = lane.Y + lane.Height / 2, half = lane.Height / 2 - 4;
        for (double x = 0; x < lane.Width; x += 3)
        {
            double a = _scale.Seconds(x), b = _scale.Seconds(x + 3);
            if (b < 0 || a > env.DurationSeconds) continue;
            double h = Math.Max(1, env.PeakRms(a, b) / peak * half);
            ctx.FillRectangle(Wave, new Rect(x, mid - h, 2, 2 * h));
        }
    }

    private void DrawBinding(DrawingContext ctx, Rect lane, SceneAudioTrackRowViewModel track)
    {
        var env = _vm?.AudioEnvelope;
        double x0 = Math.Max(0, _scale.X(0)), x1 = Math.Min(lane.Width, _scale.X(_vm?.TotalSeconds ?? 0));
        if (env == null || env.Frames.Length == 0)
        {
            if (x1 > x0) ctx.FillRectangle(BindingBar, new Rect(x0, lane.Y + lane.Height / 2 - 3, x1 - x0, 6), 3);
            return;
        }
        double lo = Math.Min(track.OutMin, track.OutMax), hi = Math.Max(track.OutMin, track.OutMax);
        if (!(hi > lo)) hi = lo + 1;
        var g = new StreamGeometry();
        using (var o = g.Open())
        {
            bool started = false;
            for (double x = x0; x <= x1; x += 2)
            {
                double t = _scale.Seconds(x);
                double v = t <= env.DurationSeconds ? track.Binding.Evaluate(env.At(t)) : lo;
                double y = lane.Bottom - 4 - (v - lo) / (hi - lo) * (lane.Height - 8);
                var p = new Point(x, y);
                if (!started) { o.BeginFigure(p, false); started = true; }
                else o.LineTo(p);
            }
            if (started) o.EndFigure(false);
        }
        ctx.DrawGeometry(null, new Pen(BindingCurve, 1.2), g);
    }

    // ── Pointer ─────────────────────────────────────────────────────────────

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_vm == null) return;
        Focus();
        var pt = e.GetCurrentPoint(this);
        var p = pt.Position;
        if (LaneAt(p.Y) is not { } hit) return;
        bool left = pt.Properties.IsLeftButtonPressed;
        if (!left && !pt.Properties.IsRightButtonPressed) return;
        CancelDrag();
        _pressAt = p;
        _dragLane = (hit.Top, hit.Lane.Height);
        double t = _scale.Seconds(p.X);
        var slots = _vm.ShotSlots();

        switch (hit.Lane.Kind)
        {
            case SceneLaneKind.Ruler when left:
                _drag = DragKind.Scrub;
                _scrubTo = t;
                _vm.Scrub(t, commit: false);
                break;

            case SceneLaneKind.Shots:
                PressShots(e, p, slots, left);
                break;

            case SceneLaneKind.Camera when left:
                PressCamera(e, p, slots);
                break;

            case SceneLaneKind.Global when hit.Lane.Item is SceneGlobalTrackRowViewModel g:
                PressGlobal(e, p, g, hit.Top, hit.Lane.Height, left);
                break;

            case SceneLaneKind.AddGlobal:
                ShowAddGlobalMenu();
                break;

            case SceneLaneKind.Audio:
            case SceneLaneKind.AudioBinding:
                _vm.InspectorTab = 2;
                break;
        }
        if (_drag != DragKind.None) e.Pointer.Capture(this);
        e.Handled = true;
        InvalidateVisual();
    }

    private void PressShots(PointerPressedEventArgs e, Point p, IReadOnlyList<SceneShotSlot> slots, bool left)
    {
        if (_vm == null) return;
        foreach (var s in slots)
        {
            double x0 = _scale.X(s.Start), x1 = _scale.X(s.End);
            if (p.X < x0 - 1 || p.X > x1 + 5) continue;
            _vm.SelectShot(s.Row);
            if (!left) return;
            if (e.ClickCount >= 2) { _vm.Scrub(s.Start, commit: true); return; }
            if (Math.Abs(p.X - x1) <= 6) { GrabClip(DragKind.Resize, s, p.X - x1); return; }
            double tx = x0 + s.TransitionSeconds * _scale.PixelsPerSecond;
            bool canTransition = s.Start > 0;
            if (canTransition && Math.Abs(p.X - tx) <= 5 && p.X < x1 - 6) { GrabClip(DragKind.Transition, s, p.X - tx); return; }
            _drag = DragKind.Reorder;
            _dragShot = s.Row;
            _reorderX = p.X;
            return;
        }
    }

    private void GrabClip(DragKind kind, SceneShotSlot s, double grab)
    {
        (_drag, _dragShot, _slotStart, _grab) = (kind, s.Row, s.Start, new Vector(grab, 0));
        var (row, d, t, how) = (s.Row, s.Row.DurationSeconds, s.Row.TransitionSeconds, s.Row.Transition);
        _undo = () => (row.DurationSeconds, row.Transition, row.TransitionSeconds) = (d, how, t);
    }

    private void PressCamera(PointerPressedEventArgs e, Point p, IReadOnlyList<SceneShotSlot> slots)
    {
        if (_vm?.SelectedShot is not { } row) return;
        var slot = slots.FirstOrDefault(s => ReferenceEquals(s.Row, row));
        if (slot.Row == null) return;
        if (row.Supports2DCamera)   // #2224
        {
            foreach (var k in row.Camera2DKeys)
            {
                double x = _scale.X(slot.Start + Math.Min(k.Time, slot.Duration));
                if (Math.Abs(p.X - x) <= 8)
                {
                    _vm.SelectCamera2DKey(row, k);
                    _drag = DragKind.CameraKey;
                    _dragShot = row;
                    _dragCam2DKey = k;
                    _slotStart = slot.Start;
                    _grab = new Vector(p.X - x, 0);
                    var (vm, was) = (_vm, k.Time);
                    _undo = () => { vm.RetimeCamera2DKey(row, k, was); k.Time = was; };
                    return;
                }
            }
            double t2 = _scale.Seconds(p.X);
            if (e.ClickCount >= 2 && t2 >= slot.Start && t2 <= slot.End)
                _vm.AddCamera2DKeyAt(row, t2 - slot.Start);
            else
                _vm.SelectedCamera2DKey = null;
            return;
        }
        foreach (var k in row.CameraKeys)
        {
            double x = _scale.X(slot.Start + Math.Min(k.Time, slot.Duration));
            if (Math.Abs(p.X - x) <= 8)
            {
                _vm.SelectCameraKey(row, k);
                _drag = DragKind.CameraKey;
                _dragShot = row;
                _dragCamKey = k;
                _slotStart = slot.Start;
                _grab = new Vector(p.X - x, 0);
                var (vm, was) = (_vm, k.Time);
                _undo = () => { vm.RetimeCameraKey(row, k, was); k.Time = was; };
                return;
            }
        }
        double t = _scale.Seconds(p.X);
        if (e.ClickCount >= 2 && t >= slot.Start && t <= slot.End)
            _vm.AddCameraKeyAt(row, t - slot.Start);
        else
            _vm.SelectedCameraKey = null;
    }

    private void PressGlobal(PointerPressedEventArgs e, Point p, SceneGlobalTrackRowViewModel track, double top, double height, bool left)
    {
        if (_vm == null) return;
        foreach (var k in track.Keys)
        {
            double x = _scale.X(k.Time), y = ValueY(track, k.Value, top, height);
            if (Math.Abs(p.X - x) <= 7 && Math.Abs(p.Y - y) <= 8)
            {
                _vm.SelectGlobalKey(track, k);
                if (!left)
                {
                    _vm.RemoveSelectedKey();
                    return;
                }
                _drag = DragKind.GlobalKey;
                _dragTrack = track;
                _dragGlobalKey = k;
                _grab = new Vector(p.X - x, p.Y - y);
                var (vm, time, value) = (_vm, k.Time, k.Value);
                _undo = () => { vm.MoveGlobalKey(track, k, time, value); (k.Time, k.Value) = (time, value); };
                return;
            }
        }
        _vm.SelectedGlobalTrack = track;
        if (left && e.ClickCount >= 2)
            _vm.AddGlobalKeyAt(track, _scale.Seconds(p.X), YValue(track, p.Y, top, height));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_vm == null || _drag == DragKind.None)
        {
            UpdateCursor(p);
            return;
        }
        // The release went to somebody else.
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { CancelDrag(); UpdateCursor(p); return; }
        if (!_dragMoved && _drag != DragKind.Scrub)
        {
            var d = p - _pressAt;
            if (Math.Abs(d.X) < DeadZone && (_drag != DragKind.GlobalKey || Math.Abs(d.Y) < DeadZone)) return;
            _dragMoved = true;
        }
        double t = _scale.Seconds(p.X - (_drag is DragKind.Scrub or DragKind.Reorder ? 0 : _grab.X));
        switch (_drag)
        {
            case DragKind.Scrub:
                _scrubTo = t;
                _vm.Scrub(t, commit: false);
                break;
            case DragKind.Resize when _dragShot != null:
                _vm.SetShotDuration(_dragShot, t - _slotStart);
                break;
            case DragKind.Transition when _dragShot != null:
                _vm.SetShotTransition(_dragShot, t - _slotStart);
                break;
            case DragKind.Reorder:
                _reorderX = p.X;
                break;
            case DragKind.CameraKey when _dragShot != null && _dragCamKey != null:
                _vm.RetimeCameraKey(_dragShot, _dragCamKey, t - _slotStart);
                break;
            case DragKind.CameraKey when _dragShot != null && _dragCam2DKey != null:
                _vm.RetimeCamera2DKey(_dragShot, _dragCam2DKey, t - _slotStart);
                break;
            case DragKind.GlobalKey when _dragTrack != null && _dragGlobalKey != null:
                _vm.MoveGlobalKey(_dragTrack, _dragGlobalKey, t, YValue(_dragTrack, p.Y - _grab.Y, _dragLane.Top, _dragLane.Height));
                break;
        }
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_vm == null) { EndDrag(); return; }
        var p = e.GetPosition(this);
        if (_drag == DragKind.Scrub) _vm.Scrub(_scale.Seconds(p.X), commit: true);
        if (_drag == DragKind.Reorder && _dragMoved && _dragShot != null)
            _vm.MoveShot(_dragShot, ReorderIndex(_dragShot, p.X));
        EndDrag();
        e.Pointer.Capture(null);
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        CancelDrag();
    }

    private void EndDrag()
    {
        _drag = DragKind.None;
        _dragShot = null;
        _dragCamKey = null;
        _dragCam2DKey = null;
        _dragTrack = null;
        _dragGlobalKey = null;
        _dragMoved = false;
        _undo = null;
    }

    /// <summary>A drag that lost the mouse (#2463): what it moved goes back to where it was; the playhead stays.</summary>
    private void CancelDrag()
    {
        if (_drag == DragKind.None) return;
        var (kind, undo) = (_drag, _dragMoved ? _undo : null);
        EndDrag();
        if (kind == DragKind.Scrub) _vm?.Scrub(_scrubTo, commit: true);
        undo?.Invoke();
        InvalidateVisual();
    }

    /// <summary>Where a clip dropped at <paramref name="x"/> lands in the shot list.</summary>
    private int ReorderIndex(SceneShotRowViewModel moving, double x)
    {
        if (_vm == null) return 0;
        var slots = _vm.ShotSlots().Where(s => !ReferenceEquals(s.Row, moving)).ToList();
        int pos = 0;
        foreach (var s in slots)
        {
            if (x > _scale.X((s.Start + s.End) / 2)) pos++;
            else break;
        }
        // Map the position among the other playable shots back to the full list.
        if (pos >= slots.Count) return _vm.Shots.Count - 1;
        int target = _vm.Shots.IndexOf(slots[pos].Row);
        int from = _vm.Shots.IndexOf(moving);
        return from < target ? target - 1 : target;
    }

    /// <summary>Where a region dropped at <paramref name="x"/> is inserted.</summary>
    private int InsertIndex(double x, out double markerX)
    {
        markerX = _scale.X(0);
        if (_vm == null) return -1;
        var slots = _vm.ShotSlots();
        foreach (var s in slots)
        {
            if (x < _scale.X((s.Start + s.End) / 2))
            {
                markerX = _scale.X(s.Start);
                return _vm.Shots.IndexOf(s.Row);
            }
            markerX = _scale.X(s.End);
        }
        return -1;
    }

    private void UpdateCursor(Point p)
    {
        Cursor? c = null;
        if (_vm != null && LaneAt(p.Y) is { Lane.Kind: SceneLaneKind.Shots })
            foreach (var s in _vm.ShotSlots())
            {
                double x0 = _scale.X(s.Start), x1 = _scale.X(s.End);
                if (Math.Abs(p.X - x1) <= 6 || (s.Start > 0 && Math.Abs(p.X - (x0 + s.TransitionSeconds * _scale.PixelsPerSecond)) <= 5))
                {
                    c = new Cursor(StandardCursorType.SizeWestEast);
                    break;
                }
            }
        Cursor = c;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (_vm == null) { base.OnPointerWheelChanged(e); return; }
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            _scale.ZoomAt(e.GetPosition(this).X, e.Delta.Y > 0 ? 1.25 : 0.8);
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || Math.Abs(e.Delta.X) > 0)
        {
            double d = Math.Abs(e.Delta.X) > 0 ? -e.Delta.X : -e.Delta.Y;
            _scale.ScrollSeconds += d * 60 / _scale.PixelsPerSecond;
        }
        else
        {
            base.OnPointerWheelChanged(e);   // the lanes scroll up / down
            return;
        }
        _scale.ClampScroll(_vm.TotalSeconds, Bounds.Width);
        ViewChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_vm == null) return;
        if (e.Key is Key.Delete or Key.Back)
        {
            _vm.RemoveSelectedKey();
            e.Handled = true;
        }
    }

    /// <summary>The "+ Global track" menu (the lane label's button uses it too).</summary>
    public void ShowAddGlobalMenu(Control? anchor = null)
    {
        if (_vm == null) return;
        var menu = new MenuFlyout();
        foreach (var target in _vm.AvailableGlobalTargets)
        {
            var item = new MenuItem { Header = SceneEditorViewModel.GlobalTargetLabel(target) };
            var tgt = target;
            item.Click += (_, _) => _vm.AddGlobalTrack(tgt);
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "Every look already has a track", IsEnabled = false });
        if (anchor != null) menu.ShowAt(anchor);
        else menu.ShowAt(this, true);
    }

    // ── Library drops ───────────────────────────────────────────────────────

    private static (SceneLibraryTab Tab, string Name)? Payload(DragEventArgs e)
    {
        if (e.DataTransfer?.TryGetValue(AssetFormat) is not { } raw) return null;
        int bar = raw.IndexOf('|');
        if (bar <= 0 || !Enum.TryParse<SceneLibraryTab>(raw[..bar], out var tab)) return null;
        return (tab, raw[(bar + 1)..]);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        _dropInsertX = null;
        _dropShot = null;
        e.DragEffects = DragDropEffects.None;
        if (_vm != null && Payload(e) is { } pay && LaneAt(e.GetPosition(this).Y) is { Lane.Kind: SceneLaneKind.Shots })
        {
            var p = e.GetPosition(this);
            if (pay.Tab == SceneLibraryTab.Regions)
            {
                InsertIndex(p.X, out double mx);
                _dropInsertX = mx;
                e.DragEffects = DragDropEffects.Copy;
            }
            else if (ShotAtX(p.X) is { } row)
            {
                _dropShot = row;
                e.DragEffects = DragDropEffects.Copy;
            }
        }
        e.Handled = true;
        InvalidateVisual();
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        _dropInsertX = null;
        _dropShot = null;
        if (_vm != null && Payload(e) is { } pay && LaneAt(e.GetPosition(this).Y) is { Lane.Kind: SceneLaneKind.Shots })
        {
            var p = e.GetPosition(this);
            if (pay.Tab == SceneLibraryTab.Regions) _vm.AddShotFromRegion(pay.Name, InsertIndex(p.X, out _));
            else if (ShotAtX(p.X) is { } row) _vm.AssignToShot(row, pay.Tab, pay.Name);
        }
        InvalidateVisual();
    }

    private SceneShotRowViewModel? ShotAtX(double x)
    {
        if (_vm == null) return null;
        foreach (var s in _vm.ShotSlots())
            if (x >= _scale.X(s.Start) && x <= _scale.X(s.End)) return s.Row;
        return null;
    }
}
