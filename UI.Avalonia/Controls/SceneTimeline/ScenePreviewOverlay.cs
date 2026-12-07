// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2078 — drawn over the Scene Editor's live preview (RenderMirrorView.FrameOverlay,
// so it covers exactly the frame):
//
//   * Camera path overlay — the selected shot's camera path and keys as the live
//     camera sees them (CameraPathOverlay), dashed yellow; the selected key larger.
//   * Safe frame — the Render video frame (its aspect) fitted in the preview, and
//     the conventional action-safe (90 %) and title-safe (80 %) areas inside it
//     (see "Safe area (television)" in Docs/Resources-Bibliography.md).
//
// Redrawn when a frame lands (throttled) and when the timeline changes.

using System;
using System.Diagnostics;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.Render;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Controls.SceneTimeline;

/// <summary>Camera path + safe frame over the Scene Editor preview (#2078).</summary>
public sealed class ScenePreviewOverlay : Control
{
    /// <summary>Action-safe area: this fraction of the frame's width and height.</summary>
    public const double ActionSafe = 0.9;

    /// <summary>Title-safe area: this fraction of the frame's width and height.</summary>
    public const double TitleSafe = 0.8;

    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IPen PathPen = new Pen(Yellow, 2, new DashStyle(new double[] { 3, 3 }, 0));
    private static readonly IPen PathShadow = new Pen(new SolidColorBrush(Color.Parse("#99000000")), 4);
    private static readonly IBrush KeyFill = new SolidColorBrush(Color.Parse("#B4B4B4"));
    private static readonly IPen KeyEdge = new Pen(new SolidColorBrush(Color.Parse("#141414")), 1);
    private static readonly IPen FramePen = new Pen(new SolidColorBrush(Color.Parse("#E6E6E6")), 1.2);
    private static readonly IPen SafePen = new Pen(new SolidColorBrush(Color.Parse("#9B9B9B")), 1, new DashStyle(new double[] { 4, 4 }, 0));
    private static readonly IBrush Matte = new SolidColorBrush(Color.Parse("#80000000"));

    private SceneEditorViewModel? _vm;
    private readonly Stopwatch _since = Stopwatch.StartNew();
    private bool _queued;

    public ScenePreviewOverlay()
    {
        IsHitTestVisible = false;
    }

    /// <summary>Bind to the editor and to the mirror whose frames it follows.</summary>
    public void Attach(SceneEditorViewModel? vm, RenderMirrorView? mirror)
    {
        if (_vm != null) _vm.TimelineChanged -= OnChanged;
        _vm = vm;
        if (_vm != null) _vm.TimelineChanged += OnChanged;
        if (mirror != null) mirror.FrameShown += (_, _) => OnFrame();
        InvalidateVisual();
    }

    private void OnChanged(object? sender, EventArgs e) => Queue();

    // A playing scene lands a frame every few tens of ms; ten redraws a second
    // keep the path on the moving camera without costing the render anything.
    private void OnFrame()
    {
        if (_since.ElapsedMilliseconds < 100) { Queue(); return; }
        _since.Restart();
        InvalidateVisual();
    }

    private void Queue()
    {
        if (_queued) return;
        _queued = true;
        DispatcherTimer.RunOnce(() => { _queued = false; _since.Restart(); InvalidateVisual(); }, TimeSpan.FromMilliseconds(100));
    }

    public override void Render(DrawingContext ctx)
    {
        if (_vm == null || Bounds.Width < 4 || Bounds.Height < 4) return;
        var size = Bounds.Size;

        if (_vm.ShowSafeFrame) DrawSafeFrame(ctx, size, _vm.ExportAspect);

        var overlay = _vm.BuildPathOverlay(size.Width / size.Height);
        if (overlay.IsEmpty) return;
        foreach (var seg in overlay.Segments)
        {
            var g = new StreamGeometry();
            using (var o = g.Open())
            {
                o.BeginFigure(P(seg[0], size), false);
                for (int i = 1; i < seg.Count; i++) o.LineTo(P(seg[i], size));
                o.EndFigure(false);
            }
            ctx.DrawGeometry(null, PathShadow, g);
            ctx.DrawGeometry(null, PathPen, g);
        }
        double? selected = _vm.SelectedCameraKey?.Time;
        foreach (var k in overlay.Keys)
        {
            bool sel = selected is { } t && Math.Abs(t - k.Time) < 1e-9;
            double r = sel ? 7 : 5;
            ctx.DrawEllipse(sel ? Yellow : KeyFill, KeyEdge, P(k.Point, size), r, r);
        }
    }

    private static Point P(OverlayPoint p, Size s) => new(p.X * s.Width, p.Y * s.Height);

    /// <summary>The export frame of <paramref name="aspect"/> fitted inside
    /// <paramref name="view"/> (centred).</summary>
    public static Rect FitFrame(Size view, double aspect)
    {
        if (!(aspect > 0) || view.Width <= 0 || view.Height <= 0) return new Rect(view);
        double w = view.Width, h = w / aspect;
        if (h > view.Height) { h = view.Height; w = h * aspect; }
        return new Rect((view.Width - w) / 2, (view.Height - h) / 2, w, h);
    }

    private static void DrawSafeFrame(DrawingContext ctx, Size view, double aspect)
    {
        var f = FitFrame(view, aspect);
        // Dim what the export crops away.
        if (f.X > 0.5) { ctx.FillRectangle(Matte, new Rect(0, 0, f.X, view.Height)); ctx.FillRectangle(Matte, new Rect(f.Right, 0, view.Width - f.Right, view.Height)); }
        if (f.Y > 0.5) { ctx.FillRectangle(Matte, new Rect(0, 0, view.Width, f.Y)); ctx.FillRectangle(Matte, new Rect(0, f.Bottom, view.Width, view.Height - f.Bottom)); }
        ctx.DrawRectangle(null, FramePen, f);
        foreach (double k in new[] { ActionSafe, TitleSafe })
        {
            double w = f.Width * k, h = f.Height * k;
            ctx.DrawRectangle(null, SafePen, new Rect(f.X + (f.Width - w) / 2, f.Y + (f.Height - h) / 2, w, h));
        }
    }
}
