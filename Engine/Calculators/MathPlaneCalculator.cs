// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// MathPlaneCalculator.cs (#1548, slice S1 of the Math Plane epic #1547)
//
// An interactive Cartesian plane as a render mode: axes, grid, tick labels and
// the scene's objects (points, vectors, segments, polylines), drawn with
// SkiaSharp straight into ColorBuffer. Being an ordinary IFractalCalculator
// raster means --batch, poster export and video render it unchanged, and it
// shows under the native GPU surface (an Avalonia overlay would not).
// Design: Docs/Technical/MathPlane-DesignPlan.md §3.1.
//
// The scene is FractalParameters.MathPlaneScene (text, MathPlaneScene). A scene
// that does not parse renders the empty plane plus the error in yellow; batch
// refuses it up front (BatchRenderer), so a bad --param never writes a file.
//
// View: the standard 2D plane mapping (ChaoticBilliardCalculator.PlaneAt: the
// camera's pitch, ViewCamera.PixelPitch, #1974), with world y = -plane y so the picture is y-up while pans
// still follow the pointer (the Billiard Rays convention). One world unit is one
// coordinate unit, so (1, 0) is i-hat.
//
// Ticks and labels come from GridAxis / GridLabelFormatter (#1559), the same
// formatter as the grid overlay, with the scene's label mode.
//
// Determinism: one Skia CPU raster pass in a fixed draw order (grid, axes,
// labels, then objects in scene order), so live, batch and export match.
//
// #1550 — curves (explicit / parametric / polar) are sampled per view by
// MathPlaneCurveSampler (adaptive, breaks at gaps and poles) and stroked.
//
// #1551 — implicit curves F(x, y) = 0 come from marching squares and regions from
// a per-pixel condition (MathPlaneImplicitSampler). A region is blended straight
// into ColorBuffer at its place in the draw order (the canvas is flushed first),
// translucent so the grid and earlier objects show through.
//
// #1552 — the map: MathPlaneMap.Current(FractalParameters) (identity when the map
// is off). Under a map the original grid stays, dimmed, as the reference, and the
// image of the major grid and axes is drawn over it. Every object is drawn as its
// image: points, vectors (tail and tip), segments and polylines are mapped point by
// point; curves are sampled over the preimage of the view and mapped; a region
// tests each pixel's preimage. Read-outs (scene flags): det shades the image of
// the unit square and prints det; eigen draws the real eigenvector lines of the
// current map with their eigenvalues; lengths prints each vector's mapped length.
//
// #1553 — complex maps (MathPlaneComplexMap, MathPlaneMapMode.Complex): the frame
// g_t(z) = (1 - t) z + t f(z). The grid's image is drawn from lines over a square
// domain round the view (half the view diagonal each way, so a rotation still
// fills the frame), each sampled adaptively in the image. Points and vector ends
// are mapped; segments and polyline edges are sampled as curves; curves are
// sampled over that domain and refined in the image; implicit curves are traced
// in the domain and their segments mapped. A region stays where it is (a
// non-linear map has no inverse to test pixels against), and det / eigen are
// matrix read-outs, so a note says they are off. The phase portrait (scene
// "phase") colours each pixel z by arg f(z) of the scene's map, under everything
// else. The probe draws a small square at z and its image, with f'(z) as a
// rotate-and-scale.
//
// #1554 — the fractal bridge, all in the plain plane (no map applied):
//   Backdrop: MathPlaneBackdrop renders an escape-time family (EscapeTimeCalculator,
//     CPU) at the scene's view first; the scene draws on top. That calculator is
//     y-down with pitch 3.5 / max(w, h) / zoom and samples at pixel corners, so it
//     gets the matching zoom, the world centre moved half a pixel, and its rows
//     are flipped. Dimmed to BackdropBrightness so the grid reads over it. Julia
//     draws the Julia set of the plane's c. The phase portrait, when on, covers it.
//   Orbit: z0 = 0, z1, z2 ... under the scene's map (z^2 + c without one), joined
//     and coloured by step, with the escape circle |z| = 2, c as a handle, and a
//     read-out (escape step, or the period it settles to).
//   Cobweb: y = f(x), y = x and the staircase (MathPlaneDynamics.Cobweb).
//   #2000 — scattering backdrops (Hénon–Heiles, three-body, magnetised black hole) are
//     drawn by the family's own calculator. Those calculators already use this plane's
//     mapping (ViewCamera.PixelPitch, y-up, pixel centres), so they take the same centre
//     and zoom and their rows are not flipped. They are forced to the physical plane
//     (Hénon–Heiles Plane view, magnetised hole Meridional view) so a trajectory (#1993)
//     lies on its own basin. Their render is slow, so the dimmed frame is cached on
//     (family, params, view, size, theme) for every redraw, not only scripts.
//
// #1993 — trajectories: the path of one launch of a scattering family (Hénon–Heiles,
// restricted three-body, magnetised black hole), traced by the family's own scene code
// (ScatterPathTracer: the fractal's LaunchState + ScatteringIntegrator.Trace, with a
// recorder) and stroked as a polyline with a ring at the launch, a dot at the end and
// the fate as its label. A path does not depend on the view, so each one is traced once
// and cached by its object (a pan or zoom redraws without tracing again).

using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;

using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.ViewState;

using SkiaSharp;

namespace FracturingFog;

public sealed class MathPlaneCalculator : IFractalCalculator, FracturingFog.Render.IFrameReadoutSource
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();

    public double CenterX { get; set; } = 0.0;
    public double CenterY { get; set; } = 0.0;
    public double Zoom { get; set; } = 0.5;
    public int MaxIterations { get; set; } = 256;
    public QualityPreset Quality { get; set; } = QualityPreset.Standard;
    /// <summary>Unused: the plane has its own colours (objects carry theirs).</summary>
    public IColorMap ColorMap { get; set; } = new HsvPalette();
    public bool SupportsZoomPan => true;

    public FractalParameters FractalParameters { get; set; } = new();

    /// <summary>The scene parse error of the last render, or null.</summary>
    public MathPlaneSceneError? LastSceneError { get; private set; }

    /// <summary>Status-bar text: the scene error, if any.</summary>
    public string? LastPrecisionLabel => LastSceneError is { } e ? "Scene error: " + e : null;
    string? FracturingFog.Render.IFrameReadoutSource.LastReadout => LastPrecisionLabel;   // #2272
    bool FracturingFog.Render.IFrameReadoutSource.LastReadoutIsProblem => LastSceneError != null;

    public const uint BackgroundColor = 0xFF14161B;
    public const uint MinorGridColor  = 0x22FFFFFF;
    public const uint MajorGridColor  = 0x4DFFFFFF;
    public const uint AxisColor       = 0xD9FFFFFF;
    /// <summary>#1552 — the original axes while a map is applied (the reference).</summary>
    public const uint DimAxisColor    = 0x66FFFFFF;
    /// <summary>#1552 — the image of the grid (Okabe-Ito sky blue).</summary>
    public const uint MapGridColor    = 0x9956B4E9;
    public const uint DetFillColor    = 0x40F0E442;
    public const uint DetEdgeColor    = 0xFFF0E442;
    public const uint EigenColor      = 0xFFCC79A7;
    public const uint TickLabelColor  = 0xCCDCDCDC;
    /// <summary>Errors are yellow, not red (colour-blind-safe convention).</summary>
    public const uint ErrorColor      = 0xFFFFCC00;

    private string? _parsedText;
    private MathPlaneScene _scene = new();
    /// <summary>#1695 — the params drawn this frame: <see cref="FractalParameters"/>, or a
    /// script-evaluated copy (t, matrix, c at the script time).</summary>
    private FractalParameters _p = new();
    /// <summary>#1697 — the script camera applied this frame (identity without one).</summary>
    public MathPlaneCamera LastScriptCamera { get; private set; } = MathPlaneCamera.Identity;

    /// <summary>#1696 — what the script's reveal actions leave drawn this frame.</summary>
    private MathPlaneReveal _reveal = MathPlaneReveal.None;

    /// <summary>#1695 — the script's duration in seconds (0 without steps) at the last render.</summary>
    public double LastScriptDuration { get; private set; }

    /// <summary>#1993 — traced trajectories by object (the trace is view-independent).</summary>
    private readonly System.Collections.Generic.Dictionary<MathPlaneObject, FracturingFog.Scattering.ScatterPath> _paths = new();

    /// <summary>#1993 — the traced path of trajectory object <paramref name="o"/> (cached).</summary>
    public FracturingFog.Scattering.ScatterPath PathOf(MathPlaneObject o)
    {
        lock (_paths)
        {
            if (_paths.TryGetValue(o, out var p)) return p;
            p = FracturingFog.Scattering.ScatterPathTracer.Trace(o);
            if (_paths.Count >= 64) _paths.Clear();
            _paths[o] = p;
            return p;
        }
    }

    /// <summary>#2166 — the streamlines of flow objects, by object, for the view they were built for.</summary>
    private readonly System.Collections.Generic.Dictionary<MathPlaneObject, (MathPlaneViewBox View, FracturingFog.Scattering.UserSystemFlowLines Lines)> _flows = new();

    /// <summary>#2166 — the streamlines of flow object <paramref name="o"/> over <paramref name="view"/> (cached per view).</summary>
    public FracturingFog.Scattering.UserSystemFlowLines FlowOf(MathPlaneObject o, MathPlaneViewBox view)
    {
        lock (_flows)
        {
            if (_flows.TryGetValue(o, out var hit) && hit.View == view) return hit.Lines;
            var lines = FracturingFog.Scattering.UserSystemFlow.Build(o, view.XMin, view.YMin, view.XMax, view.YMax);
            if (_flows.Count >= 32) _flows.Clear();
            _flows[o] = (view, lines);
            return lines;
        }
    }

    /// <summary>#2268 — the points of cloud objects (view-independent), for the last few clouds.</summary>
    private readonly System.Collections.Generic.Dictionary<MathPlaneObject, FracturingFog.Scattering.UserSystemCloudPoints> _clouds = new();
    private CancellationToken _ct;

    /// <summary>#2268 — the traced points of cloud object <paramref name="o"/> (cached).</summary>
    public FracturingFog.Scattering.UserSystemCloudPoints CloudOf(MathPlaneObject o)
    {
        // The colour and visibility are not part of the trace (a script fade changes them every frame).
        var key = o with { Color = 0, Visible = true, ShowLabel = true };
        lock (_clouds)
        {
            if (_clouds.TryGetValue(key, out var hit)) return hit;
            var c = FracturingFog.Scattering.UserSystemCloud.Build(key, _ct);
            long held = c.Points;
            foreach (var v in _clouds.Values) held += v.Points;
            if (held > MathPlaneUserSystem.MaxCloudPoints || _clouds.Count >= 16) _clouds.Clear();
            _clouds[key] = c;
            return c;
        }
    }

    /// <summary>#2268 — cloud <paramref name="o"/> as hits per pixel of a w x h view: the first
    /// <paramref name="drawn"/> of each launch's points through <paramref name="toPixel"/>.</summary>
    public DensityAccumulator CloudDensity(MathPlaneObject o, int w, int h, double drawn, Func<double, double, (double X, double Y)> toPixel)
    {
        var points = CloudOf(o);
        var tint = MathPlaneUserSystem.CloudOf(o).Tint;
        var acc = new DensityAccumulator(w, h, colours: tint != MathPlaneCloudTint.None);
        for (int k = 0; k < points.Launches.Length; k++)
        {
            _ct.ThrowIfCancellationRequested();
            uint c = tint switch
            {
                MathPlaneCloudTint.Fate when points.Fates[k] >= 0 => UserSystemFatePalette.DefaultFor(points.Fates[k]),
                MathPlaneCloudTint.Launch => MathPlaneScene.DefaultPalette[k % MathPlaneScene.DefaultPalette.Length],
                _ => o.Color,
            };
            var xy = points.Launches[k];
            int n = drawn >= 1 ? xy.Length / 2 : (int)Math.Ceiling(xy.Length / 2 * drawn);
            for (int i = 0; i < n; i++)
            {
                var (x, y) = toPixel(xy[2 * i], xy[2 * i + 1]);
                acc.Add(x, y, c);
            }
        }
        return acc;
    }

    public MathPlaneCalculator(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        Width = width;
        Height = height;
        ColorBuffer = new uint[Math.Max(0, width * height)];
    }

    /// <summary>Plane units per pixel for a view (ChaoticBilliardCalculator.PlaneAt's pitch).</summary>
    public static double Pitch(int width, int height, double zoom)
        => FracturingFog.ViewState.ViewCamera.PixelPitch(width, height, zoom);

    /// <summary>World point → pixel (y-up world, pixel centres at +0.5 not applied:
    /// pixel x spans [x, x + 1)).</summary>
    public static (double X, double Y) ToPixel(double wx, double wy, int width, int height,
                                               double centerX, double centerY, double zoom)
    {
        double pitch = Pitch(width, height, zoom);
        return ((wx - centerX) / pitch + width * 0.5, height * 0.5 - (wy + centerY) / pitch);
    }

    public void Calculate(CancellationToken ct = default)
    {
        int w = Width, h = Height;
        if (w <= 0 || h <= 0) return;
        _ct = ct;
        Array.Fill(ColorBuffer, BackgroundColor);

        string text = FractalParameters.MathPlaneScene ?? "";
        if (text != _parsedText)
        {
            LastSceneError = MathPlaneScene.TryParse(text, out _scene, out var err) ? null : err;
            _parsedText = text;
        }
        ct.ThrowIfCancellationRequested();

        // #1695 — a scripted scene is drawn as it stands at the script time: objects
        // moved / faded, t, matrix and c moved. Pure in (scene, params, time).
        var scene = _scene;
        _p = FractalParameters;
        _reveal = MathPlaneReveal.None;
        LastScriptCamera = MathPlaneCamera.Identity;
        LastScriptDuration = 0;
        if (LastSceneError == null && _scene.Steps.Count > 0)
        {
            var state = MathPlaneScript.Evaluate(_scene, FractalParameters, FractalParameters.MathPlaneScriptTime);
            scene = state.Scene;
            _p = state.Params;
            _reveal = state.Reveal ?? MathPlaneReveal.None;
            LastScriptCamera = state.Camera ?? MathPlaneCamera.Identity;
            LastScriptDuration = state.Duration;
        }

        // #1697 — the script camera shifts and zooms the view for this frame only; every
        // draw below (grid, labels, backdrop, phase, objects) reads the effective view.
        double viewX = CenterX, viewY = CenterY, viewZoom = Zoom;
        if (LastScriptCamera is { IsIdentity: false } cam)
        {
            CenterX = viewX + cam.Dx;
            CenterY = viewY - cam.Dy;   // CenterY is the y-down centre; the camera is y-up
            Zoom = viewZoom * cam.Zoom;
        }
        try
        {
            // #1553 — the complex map (null unless the mode is Complex), and the phase
            // portrait of the scene's f under everything else.
            var cmap = MathPlaneComplexMap.Current(_p, scene);
            if (_p.MathPlaneBackdrop != MathPlaneBackdrop.None)
            {
                DrawBackdrop(w, h, ct);
                ct.ThrowIfCancellationRequested();
            }
            if (LastSceneError == null && scene.Phase != MathPlanePhase.Off
                && MathPlaneComplexMap.Create(scene.MapSource, CParam(_p), 1.0) is { } pf)
            {
                // #1696 — a script fade blends the portrait over what is under it.
                uint[]? under = _reveal.PhaseAlpha < 1 ? (uint[])ColorBuffer.Clone() : null;
                pf.FillPhase(ColorBuffer, ViewBox(w, h), w, h, scene.Phase == MathPlanePhase.Contours, BackgroundColor);
                if (under != null) BlendOver(ColorBuffer, under, _reveal.PhaseAlpha);
                ct.ThrowIfCancellationRequested();
            }

            var handle = GCHandle.Alloc(ColorBuffer, GCHandleType.Pinned);
            try
            {
                var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
                using var bmp = new SKBitmap();
                bmp.InstallPixels(info, handle.AddrOfPinnedObject(), info.RowBytes);
                using var canvas = new SKCanvas(bmp);
                Draw(canvas, w, h, scene, LastSceneError, cmap);
                canvas.Flush();
            }
            finally { handle.Free(); }
        }
        finally
        {
            CenterX = viewX; CenterY = viewY; Zoom = viewZoom;
        }
    }

    // ── Drawing ──────────────────────────────────────────────────────────────

    private static Complex CParam(FractalParameters p) => new(p.MathPlaneCRe, p.MathPlaneCIm);

    private void Draw(SKCanvas canvas, int w, int h, MathPlaneScene scene, MathPlaneSceneError? error, MathPlaneComplexMap? cmap)
    {
        // Sizes follow the output so a 4K batch still reads like the live view.
        float ui = (float)Math.Clamp(Math.Min(w, h) / 720.0, 1.0, 4.0);
        double pitch = Pitch(w, h, Zoom);
        double wcx = CenterX, wcy = -CenterY;          // world centre (y-up)
        double halfW = w * 0.5 * pitch, halfH = h * 0.5 * pitch;

        var (stepS, stepE) = GridAxis.NiceStep(2 * halfW / 8.0);
        var xAxis = GridAxis.Build(stackalloc double[] { wcx }, halfW, stepS, stepE);
        var yAxis = GridAxis.Build(stackalloc double[] { wcy }, halfH, stepS, stepE);

        double Px(double off) => off / pitch + w * 0.5;
        double Py(double off) => h * 0.5 - off / pitch;

        var map = MathPlaneMap.Current(_p);
        bool mapped = !map.IsIdentity || cmap != null;

        using var line = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true };

        if (scene.ShowGrid)
        {
            // Minor lines: the next 1-2-5 step below a fifth of the major step.
            var (mS, mE) = GridAxis.NiceStep(xAxis.Step / 5 * 0.99);
            var xMinor = GridAxis.Build(stackalloc double[] { wcx }, halfW, mS, mE);
            var yMinor = GridAxis.Build(stackalloc double[] { wcy }, halfH, mS, mE);
            line.StrokeWidth = 1f * ui;
            line.Color = new SKColor(MinorGridColor);
            foreach (var t in xMinor.Ticks) { float x = (float)Px(t.OffsetFromCentre); canvas.DrawLine(x, 0, x, h, line); }
            foreach (var t in yMinor.Ticks) { float y = (float)Py(t.OffsetFromCentre); canvas.DrawLine(0, y, w, y, line); }

            line.Color = new SKColor(mapped ? MinorGridColor : MajorGridColor);
            foreach (var t in xAxis.Ticks) if (!t.IsZero || !scene.ShowAxes) { float x = (float)Px(t.OffsetFromCentre); canvas.DrawLine(x, 0, x, h, line); }
            foreach (var t in yAxis.Ticks) if (!t.IsZero || !scene.ShowAxes) { float y = (float)Py(t.OffsetFromCentre); canvas.DrawLine(0, y, w, y, line); }
        }

        // The axes' pixel positions (off-screen when the origin is out of view).
        float axisX = (float)Px(-wcx), axisY = (float)Py(-wcy);
        if (scene.ShowAxes)
        {
            line.StrokeWidth = 1.6f * ui;
            line.Color = new SKColor(mapped ? DimAxisColor : AxisColor);
            if (axisY >= 0 && axisY <= h) canvas.DrawLine(0, axisY, w, axisY, line);
            if (axisX >= 0 && axisX <= w) canvas.DrawLine(axisX, 0, axisX, h, line);
        }

        if (cmap != null) DrawComplexGrid(canvas, w, h, scene, cmap, xAxis.Step / 2, ui);
        else if (mapped) DrawMappedGrid(canvas, w, h, scene, map, xAxis.Step, ui);
        if (cmap == null && scene.ShowDet) DrawDet(canvas, w, h, map, ui);
        if (cmap == null && scene.ShowEigen) DrawEigen(canvas, w, h, map, ui);

        using var font = new SKFont(SKTypeface.Default, 12f * ui);
        using var halo = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(0xB0000000) };
        using var ink = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(TickLabelColor) };
        float asc = -font.Metrics.Ascent, lineH = font.Metrics.Descent - font.Metrics.Ascent;

        void Text(string s, float x, float top, SKPaint paint)
        {
            canvas.DrawText(s, x + ui, top + asc + ui, font, halo);
            canvas.DrawText(s, x, top + asc, font, paint);
        }

        if (scene.ShowTicks)
        {
            var xl = GridLabelFormatter.Format(xAxis, scene.Labels);
            var yl = GridLabelFormatter.Format(yAxis, scene.Labels);
            float pad = 4f * ui;
            // x labels under the x-axis, kept inside the frame when it is off-screen.
            float xTop = Math.Clamp(axisY + pad, pad, h - lineH - pad);
            for (int i = 0; i < xAxis.Ticks.Count; i++)
            {
                var t = xAxis.Ticks[i];
                if (t.IsZero && scene.ShowAxes) continue;     // the origin gets one "0"
                string s = xl.Anchor != null && xl.Labels[i] == "0" ? "x0" : xl.Labels[i];
                float tw = font.MeasureText(s);
                float x = Math.Clamp((float)Px(t.OffsetFromCentre) - tw * 0.5f, pad, Math.Max(pad, w - tw - pad));
                Text(s, x, xTop, ink);
            }
            // y labels left of the y-axis, kept inside the frame.
            for (int i = 0; i < yAxis.Ticks.Count; i++)
            {
                var t = yAxis.Ticks[i];
                if (t.IsZero && scene.ShowAxes) continue;
                string s = yl.Anchor != null && yl.Labels[i] == "0" ? "y0" : yl.Labels[i];
                float tw = font.MeasureText(s);
                float x = Math.Clamp(axisX - tw - pad, pad, Math.Max(pad, w - tw - pad));
                Text(s, x, (float)Py(t.OffsetFromCentre) - lineH * 0.5f, ink);
            }
            if (scene.ShowAxes && axisX >= 0 && axisX <= w && axisY >= 0 && axisY <= h)
                Text("0", axisX - font.MeasureText("0") - pad, axisY + pad, ink);

            // Offset form: the anchors, bottom right.
            float aTop = h - lineH - pad;
            if (yl.Anchor != null) { string a = "y0 = " + yl.Anchor; Text(a, w - font.MeasureText(a) - pad, aTop, ink); aTop -= lineH; }
            if (xl.Anchor != null) { string a = "x0 = " + xl.Anchor; Text(a, w - font.MeasureText(a) - pad, aTop, ink); }
        }

        DrawObjects(canvas, w, h, scene, map, cmap, ui);
        if (scene.Cobweb is { } cobweb) DrawCobweb(canvas, w, h, cobweb, ui);
        if (scene.OrbitSteps > 0) DrawOrbit(canvas, w, h, scene, ui);
        if (scene.Probe is { } probe) DrawProbe(canvas, w, h, probe, map, cmap, ui);

        if (cmap != null && (scene.ShowDet || scene.ShowEigen))
            Text("det and eigen read-outs are for matrix maps", 6f * ui, h - lineH - 6f * ui, ink);
        if (_p.MathPlaneMapMode == MathPlaneMapMode.Complex && cmap == null && error == null)
            Text("Complex map: the scene has no map \"f(z)\" statement", 6f * ui, 6f * ui, ink);

        // #1696 — the script's caption (cross-fading with the one it replaces).
        if (_reveal.PreviousCaption is { } prevCap && _reveal.PreviousCaptionAlpha > 0)
            DrawCaption(canvas, w, h, prevCap, _reveal.PreviousCaptionAlpha, ui);
        if (_reveal.Caption is { } cap && _reveal.CaptionAlpha > 0)
            DrawCaption(canvas, w, h, cap, _reveal.CaptionAlpha, ui);

        if (error != null)
        {
            using var errInk = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(ErrorColor) };
            Text("Scene error: " + error, 6f * ui, 6f * ui, errInk);
        }
    }

    private void DrawObjects(SKCanvas canvas, int w, int h, MathPlaneScene scene, Mat2 map, MathPlaneComplexMap? cmap, float ui)
    {
        bool mapped = !map.IsIdentity;
        var view = ViewBox(w, h);
        var pre = PreimageBox(view, map);
        var domain = ComplexDomain(view);
        Func<double, double, (double X, double Y)> apply = cmap != null ? cmap.Apply : map.Apply;
        using var stroke = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        using var fill = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true };
        using var outline = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 1.5f * ui, Color = new SKColor(0xFF000000) };
        using var font = new SKFont(SKTypeface.Default, 15f * ui);
        using var halo = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(0xC0000000) };

        SKPoint P(double x, double y)
        {
            (x, y) = apply(x, y);
            return Pix(x, y);
        }

        // An already-mapped world point.
        SKPoint Pix(double x, double y)
        {
            var (px, py) = ToPixel(x, y, w, h, CenterX, CenterY, Zoom);
            // Far off-screen points are clamped so Skia's float maths stays sane;
            // anything past this is invisible anyway.
            const double lim = 1e7;
            return new SKPoint((float)Math.Clamp(px, -lim, lim), (float)Math.Clamp(py, -lim, lim));
        }

        void Label(MathPlaneObject o, SKPoint at)
        {
            if (!o.ShowLabel) return;
            float x = at.X + 7f * ui, baseline = at.Y - 7f * ui;
            canvas.DrawText(o.Name, x + ui, baseline + ui, font, halo);
            fill.Color = new SKColor(o.Color);
            canvas.DrawText(o.Name, x, baseline, font, fill);
        }

        foreach (var o in scene.Objects)
        {
            if (!o.Visible) continue;
            // #1696 — a script 'draw' reveals the object along its length.
            double drawn = _reveal.DrawnFraction(o.Name);
            if (drawn <= 0) continue;
            var c = new SKColor(o.Color);
            stroke.Color = c;
            fill.Color = c;
            // #1695 — a script fade lowers the colour's alpha; the halo and outline fade with it.
            byte fade = c.Alpha;
            halo.Color = new SKColor(0, 0, 0, (byte)(0xC0 * fade / 255));
            outline.Color = new SKColor(0, 0, 0, fade);
            switch (o.Kind)
            {
                case MathPlaneObjectKind.Point:
                {
                    var p = P(o.Coords[0], o.Coords[1]);
                    canvas.DrawCircle(p, 5f * ui, fill);
                    canvas.DrawCircle(p, 5f * ui, outline);
                    Label(o, p);
                    break;
                }
                case MathPlaneObjectKind.Vector:
                {
                    var (tx, ty) = o.Tail;
                    var tail = P(tx, ty);
                    var tip = drawn < 1 ? P(tx + o.Coords[0] * drawn, ty + o.Coords[1] * drawn)
                                        : P(tx + o.Coords[0], ty + o.Coords[1]);
                    DrawArrow(canvas, tail, tip, stroke, fill, ui);
                    Label(o, tip);
                    if (scene.ShowLengths)
                    {
                        var (vx, vy) = map.Apply(o.Coords[0], o.Coords[1]);   // linear: image of the components
                        if (cmap != null)
                        {
                            // #1553 — non-linear: the distance between the mapped ends.
                            var (ax, ay) = cmap.Apply(tx, ty);
                            var (bx, by) = cmap.Apply(tx + o.Coords[0], ty + o.Coords[1]);
                            (vx, vy) = (bx - ax, by - ay);
                        }
                        string s = "|" + o.Name + "| = " + Fmt(Math.Sqrt(vx * vx + vy * vy));
                        canvas.DrawText(s, tip.X + 7f * ui + ui, tip.Y + 13f * ui + ui, font, halo);
                        canvas.DrawText(s, tip.X + 7f * ui, tip.Y + 13f * ui, font, fill);
                    }
                    break;
                }
                case MathPlaneObjectKind.Segment when drawn < 1:
                {
                    // #1696 — part-drawn: the first part of the segment, as a shorter segment.
                    stroke.StrokeWidth = 2.5f * ui;
                    var (ax, ay) = o.Point(0);
                    var (bx, by) = o.Point(1);
                    var end = (ax + (bx - ax) * drawn, ay + (by - ay) * drawn);
                    if (cmap != null) DrawLines(canvas, cmap.MapSegment((ax, ay), end, view), Pix, stroke);
                    else canvas.DrawLine(P(ax, ay), P(end.Item1, end.Item2), stroke);
                    break;
                }
                case MathPlaneObjectKind.Segment:
                {
                    stroke.StrokeWidth = 2.5f * ui;
                    if (cmap != null)
                    {
                        // #1553 — a straight segment's image is a curve.
                        DrawLines(canvas, cmap.MapSegment(o.Point(0), o.Point(1), view), Pix, stroke);
                        Label(o, P(0.5 * (o.Coords[0] + o.Coords[2]), 0.5 * (o.Coords[1] + o.Coords[3])));
                        break;
                    }
                    var a = P(o.Coords[0], o.Coords[1]);
                    var b = P(o.Coords[2], o.Coords[3]);
                    canvas.DrawLine(a, b, stroke);
                    Label(o, new SKPoint((a.X + b.X) * 0.5f, (a.Y + b.Y) * 0.5f));
                    break;
                }
                case MathPlaneObjectKind.Curve when o.CurveKind == MathPlaneCurveKind.Implicit:
                {
                    stroke.StrokeWidth = 2.5f * ui;
                    // #1553 — under a complex map, traced in the domain and mapped.
                    var segs = MathPlaneImplicitSampler.Segments(o, cmap != null ? domain : pre);
                    using var path = new SKPath();
                    SKPoint? labelAt = null;
                    foreach (var (a, b) in segs)
                    {
                        var pa = P(a.X, a.Y); var pb = P(b.X, b.Y);
                        path.MoveTo(pa);
                        path.LineTo(pb);
                        // Label at the right-most on-screen point.
                        foreach (var q in new[] { pa, pb })
                            if (q.X >= 0 && q.X < w && q.Y >= 0 && q.Y < h && (labelAt is not { } l || q.X > l.X)) labelAt = q;
                    }
                    canvas.DrawPath(path, stroke);
                    if (labelAt is { } la)
                        Label(o, new SKPoint(Math.Min(la.X, w - 30f * ui), Math.Max(la.Y, 24f * ui)));
                    break;
                }
                case MathPlaneObjectKind.Region:
                {
                    bool[]? mask;
                    // #1553 — a complex map leaves regions in place (no inverse to test against).
                    if (!mapped || cmap != null) mask = MathPlaneImplicitSampler.RegionMask(o, view, w, h);
                    else if (map.Inverse() is { } inv) mask = MathPlaneImplicitSampler.RegionMask(o, view, w, h, inv);
                    else mask = null;   // a singular map squashes the region to a line: nothing to shade
                    if (mask == null) break;
                    canvas.Flush();
                    BlendRegion(ColorBuffer, mask, o.Color, RegionAlpha * (o.Color >> 24) / 255.0);
                    // Label at the centre of the shaded pixels.
                    long sx = 0, sy = 0, n = 0;
                    for (int i = 0; i < mask.Length; i++)
                        if (mask[i]) { sx += i % w; sy += i / w; n++; }
                    if (n > 0) Label(o, new SKPoint(sx / (float)n, sy / (float)n));
                    break;
                }
                case MathPlaneObjectKind.Curve:
                {
                    stroke.StrokeWidth = 2.5f * ui;
                    // #1553 — under a complex map the sampler maps each point itself
                    // (refining the image), so its polylines are already mapped.
                    var lines = cmap != null ? MathPlaneCurveSampler.Sample(o, view, cmap.Apply, domain)
                                             : MathPlaneCurveSampler.Sample(o, pre);
                    if (drawn < 1) lines = TruncateLines(lines, drawn);   // #1696
                    Func<double, double, SKPoint> draw = cmap != null ? Pix : P;
                    SKPoint? labelAt = null;
                    foreach (var poly in lines)
                    {
                        using var path = new SKPath();
                        path.MoveTo(draw(poly[0].X, poly[0].Y));
                        for (int i = 1; i < poly.Count; i++) path.LineTo(draw(poly[i].X, poly[i].Y));
                        canvas.DrawPath(path, stroke);
                        // Label at the last on-screen vertex (the right / far end).
                        for (int i = poly.Count - 1; i >= 0; i--)
                        {
                            var q = draw(poly[i].X, poly[i].Y);
                            if (q.X >= 0 && q.X < w && q.Y >= 0 && q.Y < h) { labelAt ??= q; break; }
                        }
                    }
                    if (labelAt is { } la)
                    {
                        float lx = Math.Min(la.X, w - 30f * ui), ly = Math.Max(la.Y, 24f * ui);
                        Label(o, new SKPoint(lx, ly));
                    }
                    break;
                }
                case MathPlaneObjectKind.Trajectory:
                {
                    // #1993 — the traced path, mapped point by point under a map.
                    var path = PathOf(o);
                    stroke.StrokeWidth = 2f * ui;
                    var pts = new System.Collections.Generic.List<(double X, double Y)>(path.Points);
                    var lines = new System.Collections.Generic.List<System.Collections.Generic.List<(double X, double Y)>> { pts };
                    if (drawn < 1)
                        lines = path.Discrete
                            ? new() { pts.GetRange(0, Math.Clamp((int)Math.Ceiling(pts.Count * drawn), 0, pts.Count)) }
                            : TruncateLines(lines, drawn);
                    SKPoint? end = null, lastOnScreen = null;
                    foreach (var poly in lines)
                    {
                        if (poly.Count == 0) continue;
                        if (path.Discrete)
                        {
                            // #2166 — a map's iterations are separate points: dots, not a line.
                            foreach (var q in poly) canvas.DrawCircle(P(q.X, q.Y), 1.8f * ui, fill);
                            end = P(poly[^1].X, poly[^1].Y);
                            for (int i = poly.Count - 1; i >= 0; i--)
                            {
                                var q = P(poly[i].X, poly[i].Y);
                                if (q.X >= 0 && q.X < w && q.Y >= 0 && q.Y < h) { lastOnScreen = q; break; }
                            }
                            continue;
                        }
                        using var sk = new SKPath();
                        sk.MoveTo(P(poly[0].X, poly[0].Y));
                        for (int i = 1; i < poly.Count; i++) sk.LineTo(P(poly[i].X, poly[i].Y));
                        canvas.DrawPath(sk, stroke);
                        end = P(poly[^1].X, poly[^1].Y);
                        // The label goes at the last vertex in view (the end, unless the path leaves).
                        for (int i = poly.Count - 1; i >= 0; i--)
                        {
                            var q = P(poly[i].X, poly[i].Y);
                            if (q.X >= 0 && q.X < w && q.Y >= 0 && q.Y < h) { lastOnScreen = q; break; }
                        }
                    }
                    // Launch ring (at the launch point itself when the path never started).
                    SKPoint? start = pts.Count > 0 ? P(pts[0].X, pts[0].Y)
                        : MathPlaneTrajectory.LaunchIsPosition(o) ? P(o.Coords[0], o.Coords[1]) : null;
                    if (start is { } st)
                    {
                        var ring = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 2f * ui, Color = c };
                        canvas.DrawCircle(st, 5f * ui, outline);
                        canvas.DrawCircle(st, 5f * ui, ring);
                        ring.Dispose();
                    }
                    if (drawn >= 1 && end is { } en && pts.Count > 1)
                    {
                        canvas.DrawCircle(en, 4f * ui, fill);
                        canvas.DrawCircle(en, 4f * ui, outline);
                    }
                    if (o.ShowLabel && (lastOnScreen ?? start) is { } at)
                    {
                        string text = o.Name + ": " + path.Fate;
                        float width = font.MeasureText(text) + 14f * ui;
                        float lx = Math.Clamp(at.X, 0f, Math.Max(0f, w - width)), ly = Math.Clamp(at.Y, 24f * ui, Math.Max(24f * ui, h - 4f * ui));
                        float x = lx + 7f * ui, baseline = ly - 7f * ui;
                        canvas.DrawText(text, x + ui, baseline + ui, font, halo);
                        canvas.DrawText(text, x, baseline, font, fill);
                    }
                    break;
                }
                case MathPlaneObjectKind.Flow:
                {
                    // #2166 — streamlines of a User System's field, each with an arrow head at its
                    // middle pointing the way the system moves.
                    var flow = FlowOf(o, view);
                    stroke.StrokeWidth = 1.3f * ui;
                    SKPoint? labelAt = null;
                    int longest = 0;
                    using var head = new SKPath();
                    foreach (var line in flow.Lines)
                    {
                        if (line.Count < 2) continue;
                        using var sk = new SKPath();
                        sk.MoveTo(P(line[0].X, line[0].Y));
                        for (int i = 1; i < line.Count; i++) sk.LineTo(P(line[i].X, line[i].Y));
                        canvas.DrawPath(sk, stroke);
                        int m = Math.Max(1, line.Count / 2);
                        SKPoint a = P(line[m - 1].X, line[m - 1].Y), b = P(line[m].X, line[m].Y);
                        float dx = b.X - a.X, dy = b.Y - a.Y, len = MathF.Sqrt(dx * dx + dy * dy);
                        if (len > 1e-3f)
                        {
                            dx /= len; dy /= len;
                            float s = 5.5f * ui;
                            head.MoveTo(b.X + dx * s, b.Y + dy * s);
                            head.LineTo(b.X - dx * s - dy * s * 0.6f, b.Y - dy * s + dx * s * 0.6f);
                            head.LineTo(b.X - dx * s + dy * s * 0.6f, b.Y - dy * s - dx * s * 0.6f);
                            head.Close();
                        }
                        if (line.Count > longest) { longest = line.Count; labelAt = b; }
                    }
                    canvas.DrawPath(head, fill);
                    if (labelAt is { } la) Label(o, la);
                    break;
                }
                case MathPlaneObjectKind.Cloud:
                {
                    // #2268 — hits per pixel, brightness by density.
                    var keys = MathPlaneUserSystem.CloudOf(o);
                    var acc = CloudDensity(o, w, h, drawn, (x, y) =>
                    {
                        (x, y) = apply(x, y);
                        return ToPixel(x, y, w, h, CenterX, CenterY, Zoom);
                    });
                    var tone = acc.Tone(keys.Density);
                    canvas.Flush();
                    double alpha = (o.Color >> 24) / 255.0;
                    int first = -1;
                    for (int i = 0; i < tone.Length; i++)
                    {
                        if (acc.Hits[i] == 0) continue;
                        if (first < 0) first = i;
                        uint hit = DensityAccumulator.Shade(keys.Tint == MathPlaneCloudTint.None ? o.Color | 0xFF000000u : acc.MeanColour(i), tone[i]);
                        ColorBuffer[i] = alpha >= 1 ? hit : Mix(ColorBuffer[i], hit, alpha);
                    }
                    if (o.ShowLabel)
                    {
                        // The label counts the points, so a cut or empty cloud shows.
                        var cloud = CloudOf(o);
                        string text = cloud.Error is { } err ? $"{o.Name}: {err}"
                            : FormattableString.Invariant($"{o.Name}: {cloud.Points:N0} points") + (cloud.Cut ? " (cut at the limit)" : "");
                        float width = font.MeasureText(text) + 14f * ui;
                        float x = Math.Clamp(first < 0 ? 0f : first % w, 0f, Math.Max(0f, w - width)) + 7f * ui;
                        float baseline = Math.Clamp(first < 0 ? 0f : first / w, 24f * ui, Math.Max(24f * ui, h - 4f * ui)) - 7f * ui;
                        canvas.DrawText(text, x + ui, baseline + ui, font, halo);
                        canvas.DrawText(text, x, baseline, font, fill);
                    }
                    break;
                }
                case MathPlaneObjectKind.Polyline when drawn < 1:
                {
                    // #1696 — part-drawn: the first part of the polyline by length.
                    stroke.StrokeWidth = 2.5f * ui;
                    var verts = new System.Collections.Generic.List<(double X, double Y)>();
                    for (int i = 0; i < o.PointCount; i++) verts.Add(o.Point(i));
                    foreach (var part in TruncateLines(new() { verts }, drawn))
                        for (int i = 1; i < part.Count; i++)
                        {
                            if (cmap != null) DrawLines(canvas, cmap.MapSegment(part[i - 1], part[i], view), Pix, stroke);
                            else canvas.DrawLine(P(part[i - 1].X, part[i - 1].Y), P(part[i].X, part[i].Y), stroke);
                        }
                    break;
                }
                case MathPlaneObjectKind.Polyline:
                {
                    stroke.StrokeWidth = 2.5f * ui;
                    if (cmap != null)
                    {
                        for (int i = 1; i < o.PointCount; i++)
                            DrawLines(canvas, cmap.MapSegment(o.Point(i - 1), o.Point(i), view), Pix, stroke);
                        Label(o, P(o.Coords[^2], o.Coords[^1]));
                        break;
                    }
                    using var path = new SKPath();
                    path.MoveTo(P(o.Coords[0], o.Coords[1]));
                    for (int i = 1; i < o.PointCount; i++) path.LineTo(P(o.Coords[2 * i], o.Coords[2 * i + 1]));
                    canvas.DrawPath(path, stroke);
                    Label(o, P(o.Coords[^2], o.Coords[^1]));
                    break;
                }
            }
        }
    }

    private static uint Mix(uint under, uint top, double alpha)
    {
        uint Ch(int sh) => (uint)(((under >> sh) & 0xFF) * (1 - alpha) + ((top >> sh) & 0xFF) * alpha + 0.5);
        return 0xFF000000u | (Ch(16) << 16) | (Ch(8) << 8) | Ch(0);
    }

    /// <summary>#1552 — the world box (and pitch) to sample curves in so their image
    /// covers <paramref name="view"/>: the preimage of the view's corners, with the
    /// pitch shrunk by the map's largest stretch so the image keeps sub-pixel detail.
    /// A singular map has no preimage box; a box four times the view stands in.</summary>
    public static MathPlaneViewBox PreimageBox(MathPlaneViewBox view, Mat2 map)
    {
        if (map.IsIdentity) return view;
        double stretch = Math.Max(1e-9, map.MaxStretch);
        if (map.Inverse() is not { } inv)
        {
            double cx = 0.5 * (view.XMin + view.XMax), cy = 0.5 * (view.YMin + view.YMax);
            return new MathPlaneViewBox(cx - 2 * view.Width, cx + 2 * view.Width,
                                        cy - 2 * view.Height, cy + 2 * view.Height, view.Pitch / stretch);
        }
        double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
        foreach (var (x, y) in new[] { (view.XMin, view.YMin), (view.XMax, view.YMin), (view.XMin, view.YMax), (view.XMax, view.YMax) })
        {
            var (px, py) = inv.Apply(x, y);
            x0 = Math.Min(x0, px); x1 = Math.Max(x1, px); y0 = Math.Min(y0, py); y1 = Math.Max(y1, py);
        }
        return new MathPlaneViewBox(x0, x1, y0, y1, view.Pitch / stretch);
    }

    private static void DrawLines(SKCanvas canvas, System.Collections.Generic.List<System.Collections.Generic.List<(double X, double Y)>> lines,
                                  Func<double, double, SKPoint> pix, SKPaint paint)
    {
        foreach (var poly in lines)
        {
            using var path = new SKPath();
            path.MoveTo(pix(poly[0].X, poly[0].Y));
            for (int i = 1; i < poly.Count; i++) path.LineTo(pix(poly[i].X, poly[i].Y));
            canvas.DrawPath(path, paint);
        }
    }

    /// <summary>#1553 — the domain a complex map's grid and curves are drawn from: a
    /// square round the view centre, half the view diagonal each way (so a rotation
    /// of the view's own rectangle is covered), at the view's pitch.</summary>
    public static MathPlaneViewBox ComplexDomain(MathPlaneViewBox view)
    {
        double cx = 0.5 * (view.XMin + view.XMax), cy = 0.5 * (view.YMin + view.YMax);
        double r = 0.5 * Math.Sqrt(view.Width * view.Width + view.Height * view.Height);
        return new MathPlaneViewBox(cx - r, cx + r, cy - r, cy + r, view.Pitch);
    }

    /// <summary>#1553 — the image of the grid and axes under a complex map. Each line
    /// is sampled in the image (bends refined, poles break the line).</summary>
    private void DrawComplexGrid(SKCanvas canvas, int w, int h, MathPlaneScene scene, MathPlaneComplexMap cmap, double step, float ui)
    {
        var view = ViewBox(w, h);
        var dom = ComplexDomain(view);
        while ((dom.Width / step) + (dom.Height / step) > 160) step *= 2;
        using var line = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 1.2f * ui, Color = new SKColor(MapGridColor) };
        using var axis = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 2f * ui, Color = new SKColor(AxisColor) };
        SKPoint Pix(double x, double y)
        {
            var (px, py) = ToPixel(x, y, w, h, CenterX, CenterY, Zoom);
            const double lim = 1e7;
            return new SKPoint((float)Math.Clamp(px, -lim, lim), (float)Math.Clamp(py, -lim, lim));
        }
        if (scene.ShowGrid)
        {
            for (double x = Math.Ceiling(dom.XMin / step) * step; x <= dom.XMax; x += step)
                if (Math.Abs(x) > step * 1e-9) DrawLines(canvas, cmap.MapSegment((x, dom.YMin), (x, dom.YMax), view), Pix, line);
            for (double y = Math.Ceiling(dom.YMin / step) * step; y <= dom.YMax; y += step)
                if (Math.Abs(y) > step * 1e-9) DrawLines(canvas, cmap.MapSegment((dom.XMin, y), (dom.XMax, y), view), Pix, line);
        }
        if (scene.ShowAxes)
        {
            if (dom.YMin <= 0 && dom.YMax >= 0) DrawLines(canvas, cmap.MapSegment((dom.XMin, 0), (dom.XMax, 0), view), Pix, axis);
            if (dom.XMin <= 0 && dom.XMax >= 0) DrawLines(canvas, cmap.MapSegment((0, dom.YMin), (0, dom.YMax), view), Pix, axis);
        }
    }

    /// <summary>#1553 — the probe: a small square at z (dim) and its image under the
    /// current frame (bright), with the local map as a read-out. For a complex map
    /// that is f'(z) as a rotate-and-scale; for a matrix it is the matrix itself.</summary>
    private void DrawProbe(SKCanvas canvas, int w, int h, (double X, double Y) z, Mat2 map, MathPlaneComplexMap? cmap, float ui)
    {
        double pitch = Pitch(w, h, Zoom), half = ProbeSquarePixels * 0.5 * pitch;
        Func<double, double, (double X, double Y)> apply = cmap != null ? cmap.Apply : map.Apply;
        SKPoint Pix(double x, double y)
        {
            var (px, py) = ToPixel(x, y, w, h, CenterX, CenterY, Zoom);
            return new SKPoint((float)Math.Clamp(px, -1e7, 1e7), (float)Math.Clamp(py, -1e7, 1e7));
        }
        var corners = new[] { (-half, -half), (half, -half), (half, half), (-half, half) };
        using var dim = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 1.2f * ui, Color = new SKColor(ProbeDimColor) };
        using var bright = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 2f * ui, Color = new SKColor(ProbeColor) };
        using (var sq = new SKPath())
        {
            sq.MoveTo(Pix(z.X + corners[0].Item1, z.Y + corners[0].Item2));
            for (int k = 1; k < 4; k++) sq.LineTo(Pix(z.X + corners[k].Item1, z.Y + corners[k].Item2));
            sq.Close();
            canvas.DrawPath(sq, dim);
        }
        // The image: each edge mapped at a few points, so it is the true image, not
        // the linearised one (at this size they agree closely for a smooth map).
        using (var img = new SKPath())
        {
            const int n = 8;
            for (int k = 0; k < 4; k++)
            {
                var (ax, ay) = corners[k];
                var (bx, by) = corners[(k + 1) % 4];
                for (int s = 0; s < n; s++)
                {
                    double u = s / (double)n;
                    var q = apply(z.X + ax + u * (bx - ax), z.Y + ay + u * (by - ay));
                    if (k == 0 && s == 0) img.MoveTo(Pix(q.X, q.Y)); else img.LineTo(Pix(q.X, q.Y));
                }
            }
            img.Close();
            canvas.DrawPath(img, bright);
        }
        var (wx, wy) = apply(z.X, z.Y);
        var at = Pix(wx, wy);
        using var dot = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(ProbeColor) };
        canvas.DrawCircle(at, 3f * ui, dot);

        var (l1, l2) = ProbeText(z, map, cmap);
        using var font = new SKFont(SKTypeface.Default, 13f * ui);
        using var ink = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(ProbeColor) };
        using var halo = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(0xC0000000) };
        float lh = font.Spacing;
        float widest = Math.Max(font.MeasureText(l1), font.MeasureText(l2));
        float tx = Math.Clamp(at.X + 14f * ui, 4f * ui, Math.Max(4f * ui, w - widest - 4f * ui));
        float ty = Math.Clamp(at.Y - 14f * ui - lh, lh, Math.Max(lh, h - 4f * ui - lh));
        foreach (var s in new[] { l1, l2 })
        {
            if (s.Length == 0) continue;
            canvas.DrawText(s, tx + ui, ty + ui, font, halo);
            canvas.DrawText(s, tx, ty, font, ink);
            ty += lh;
        }
    }

    // ── #1554 — the fractal bridge ──────────────────────────────────────────

    /// <summary>Brightness of the fractal backdrop under the scene.</summary>
    public const double BackdropBrightness = 0.75;
    public const uint EscapeCircleColor = 0x99FFFFFF;
    public const uint CHandleColor = 0xFFFFFFFF;
    public const uint CobwebCurveColor = 0xFFE69F00;
    public const uint CobwebDiagonalColor = 0x99FFFFFF;
    public const uint CobwebStairColor = 0xFF56B4E9;

    private EscapeTimeCalculator? _backdrop;
    // #1695 — the last backdrop (already dimmed) and what it was drawn for.
    private uint[]? _backdropCache;
    private string? _backdropKey;
    private static readonly System.Text.Json.JsonSerializerOptions BackdropKeyJson = new()
    {
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>The plane's c (MathPlaneCRe + i MathPlaneCIm).</summary>
    public Complex PlaneC => CParam(_p);

    /// <summary>The backdrop calculator's view for this one: the same world rectangle
    /// on its y-down, corner-sampled grid (see file header). Rows come out flipped.</summary>
    public static (double CenterX, double CenterY, double Zoom) BackdropView(int w, int h, double centerX, double centerY, double zoom)
    {
        double pitch = Pitch(w, h, zoom);
        return (centerX + 0.5 * pitch, -centerY + 0.5 * pitch, zoom);   // #1974: one scale, same zoom
    }

    private void DrawBackdrop(int w, int h, CancellationToken ct)
    {
        var p = _p;
        if (FractalRegionBackdrop(p.MathPlaneBackdrop) is not { } type) return;
        // Only a playing script redraws the same backdrop frame after frame; anything else
        // recomputes as before.
        string? key = null;
        if (_scene.Steps.Count > 0)
            try { key = BackdropKey(type, p, w, h); }
            catch (Exception) { key = null; }   // a param that won't serialise: no cache, still correct
        if (key != null && _backdropCache != null && _backdropCache.Length == ColorBuffer.Length && key == _backdropKey)
        {
            Array.Copy(_backdropCache, ColorBuffer, ColorBuffer.Length);
            return;
        }
        if (ScatterBackdrop(type, w, h) is { } scatter)
        {
            DrawScatterBackdrop(scatter, type, p, w, h, ct);
            return;
        }
        if (_backdrop == null || _backdrop.Width != w || _backdrop.Height != h) _backdrop = new EscapeTimeCalculator(w, h);
        var bp = p;
        if (type == FractalType.Julia)
        {
            bp = p.Clone();
            bp.JuliaC = PlaneC;
            bp.FaithfulImplosion = false;   // the plane's c, as given
        }
        var (cx, cy, z) = BackdropView(w, h, CenterX, CenterY, Zoom);
        _backdrop.FractalType = type;
        _backdrop.FractalParameters = bp;
        _backdrop.ColorMap = ColorMap;
        _backdrop.MaxIterations = MaxIterations;
        _backdrop.Quality = Quality;
        _backdrop.CenterX = cx;
        _backdrop.CenterY = cy;
        _backdrop.Zoom = z;
        _backdrop.Calculate(ct);
        var src = _backdrop.ColorBuffer;
        int k = (int)Math.Round(BackdropBrightness * 256);
        for (int y = 0; y < h; y++)
        {
            int from = (h - 1 - y) * w, to = y * w;
            for (int x = 0; x < w; x++)
            {
                uint c = src[from + x];
                uint r = ((c >> 16) & 0xFF) * (uint)k >> 8, g = ((c >> 8) & 0xFF) * (uint)k >> 8, b = (c & 0xFF) * (uint)k >> 8;
                ColorBuffer[to + x] = 0xFF000000u | (r << 16) | (g << 8) | b;
            }
        }
        if (key == null) { _backdropKey = null; return; }
        if (_backdropCache == null || _backdropCache.Length != ColorBuffer.Length) _backdropCache = new uint[ColorBuffer.Length];
        Array.Copy(ColorBuffer, _backdropCache, ColorBuffer.Length);
        _backdropKey = key;
    }

    /// <summary>#1695 — everything the backdrop depends on: its family, every param except
    /// the Math Plane's own animated ones (t, matrix, script time, scene text), c, the view,
    /// the size, iterations, quality and the colour map instance.</summary>
    private string BackdropKey(FractalType type, FractalParameters p, int w, int h)
    {
        var norm = p.Clone();
        norm.MathPlaneScene = "";
        norm.MathPlaneScriptTime = 0;
        norm.MathPlaneT = 0;
        norm.MathPlaneM11 = norm.MathPlaneM12 = norm.MathPlaneM21 = norm.MathPlaneM22 = 0;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var sb = new System.Text.StringBuilder();
        sb.Append(type).Append('|').Append(w).Append('x').Append(h)
          .Append('|').Append(CenterX.ToString("R", inv)).Append(',').Append(CenterY.ToString("R", inv))
          .Append(',').Append(Zoom.ToString("R", inv))
          .Append('|').Append(MaxIterations).Append('|').Append(Quality)
          .Append('|').Append(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(ColorMap))
          .Append('|').Append(p.MathPlaneCRe.ToString("R", inv)).Append(',').Append(p.MathPlaneCIm.ToString("R", inv));
        sb.Append('|').Append(System.Text.Json.JsonSerializer.Serialize(norm, BackdropKeyJson));
        return sb.ToString();
    }

    private IFractalCalculator? _scatterBackdrop;
    private uint[]? _scatterCache;
    private string? _scatterKey;

    /// <summary>#2000 — the scattering family's own calculator for <paramref name="type"/>, or null.</summary>
    private IFractalCalculator? ScatterBackdrop(FractalType type, int w, int h)
    {
        if (type is not (FractalType.HenonHeilesBasins or FractalType.ThreeBodyBasins or FractalType.MagnetisedBlackHole
                         or FractalType.UserSystemBasins)) return null;
        if (_scatterBackdrop is { } c && c.Width == w && c.Height == h && BackdropTypeOf(c) == type) return c;
        _scatterBackdrop = type switch
        {
            FractalType.HenonHeilesBasins => new HenonHeilesCalculator(w, h),
            FractalType.ThreeBodyBasins => new ThreeBodyCalculator(w, h),
            FractalType.UserSystemBasins => new UserSystemCalculator(w, h),   // #2166
            _ => new MagnetisedBlackHoleCalculator(w, h),
        };
        return _scatterBackdrop;
    }

    private static FractalType? BackdropTypeOf(IFractalCalculator c) => c switch
    {
        HenonHeilesCalculator => FractalType.HenonHeilesBasins,
        ThreeBodyCalculator => FractalType.ThreeBodyBasins,
        MagnetisedBlackHoleCalculator => FractalType.MagnetisedBlackHole,
        UserSystemCalculator => FractalType.UserSystemBasins,
        _ => null,
    };

    /// <summary>#2000 — <paramref name="p"/> as the scattering backdrop draws it: the family's own
    /// params in its physical plane (Hénon–Heiles Plane view, magnetised hole Meridional view).</summary>
    public static FractalParameters ScatterBackdropParams(FractalType type, FractalParameters p)
    {
        var bp = p.Clone();
        if (type == FractalType.HenonHeilesBasins) bp.HenonHeilesView = HenonHeilesView.Plane;
        else if (type == FractalType.MagnetisedBlackHole) bp.MagBhView = MagnetisedBhView.Meridional;
        return bp;
    }

    private void DrawScatterBackdrop(IFractalCalculator calc, FractalType type, FractalParameters p, int w, int h, CancellationToken ct)
    {
        var bp = ScatterBackdropParams(type, p);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string? key;
        try
        {
            key = BackdropKey(type, bp, w, h) + "|" + CenterX.ToString("R", inv) + "|" + CenterY.ToString("R", inv)
                + "|" + Zoom.ToString("R", inv) + "|" + MaxIterations.ToString(inv) + "|" + Quality
                + "|" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(ColorMap).ToString(inv);
            // A theme edited in place keeps its instance: sample its gate colours too.
            if (ColorMap is IBilliardColorMap bm)
                for (int g = -1; g < 4; g++)
                    for (int n = 0; n < 64; n += 21)
                        key += "|" + bm.MapBilliard(g, 3, n, 64, n).ToString(inv);
        }
        catch (Exception) { key = null; }   // a param that won't serialise: no cache, still correct
        if (key != null && key == _scatterKey && _scatterCache != null && _scatterCache.Length == ColorBuffer.Length)
        {
            Array.Copy(_scatterCache, ColorBuffer, ColorBuffer.Length);
            return;
        }
        switch (calc)
        {
            case HenonHeilesCalculator hh: hh.FractalParameters = bp; break;
            case ThreeBodyCalculator tb: tb.FractalParameters = bp; break;
            case MagnetisedBlackHoleCalculator mb: mb.FractalParameters = bp; break;
            case UserSystemCalculator us: us.FractalParameters = bp; break;
        }
        calc.ColorMap = ColorMap;
        calc.MaxIterations = MaxIterations;
        calc.Quality = Quality;
        calc.CenterX = CenterX;
        calc.CenterY = CenterY;
        calc.Zoom = Zoom;
        calc.Calculate(ct);
        DimInto(calc.ColorBuffer, ColorBuffer, w, h, flipRows: false);
        if (key == null) { _scatterKey = null; return; }
        if (_scatterCache == null || _scatterCache.Length != ColorBuffer.Length) _scatterCache = new uint[ColorBuffer.Length];
        Array.Copy(ColorBuffer, _scatterCache, ColorBuffer.Length);
        _scatterKey = key;
    }

    /// <summary>#2000 — copy <paramref name="src"/> into <paramref name="dst"/> dimmed to
    /// <see cref="BackdropBrightness"/>, optionally flipping rows (the escape-time grid is y-down).</summary>
    public static void DimInto(uint[] src, uint[] dst, int w, int h, bool flipRows)
    {
        int k = (int)Math.Round(BackdropBrightness * 256);
        for (int y = 0; y < h; y++)
        {
            int from = (flipRows ? h - 1 - y : y) * w, to = y * w;
            for (int x = 0; x < w; x++)
            {
                uint c = src[from + x];
                uint r = ((c >> 16) & 0xFF) * (uint)k >> 8, g = ((c >> 8) & 0xFF) * (uint)k >> 8, b = (c & 0xFF) * (uint)k >> 8;
                dst[to + x] = 0xFF000000u | (r << 16) | (g << 8) | b;
            }
        }
    }

    private static FractalType? FractalRegionBackdrop(MathPlaneBackdrop b) => FracturingFog.Models.RegionFractalParams.MathPlaneBackdropFamily(b);

    /// <summary>The orbit's colour at step <paramref name="n"/> of <paramref name="count"/>:
    /// Okabe-Ito blue to sky blue to yellow to orange (shared with the math overlay).</summary>
    public static uint OrbitColor(int n, int count) => MathOverlay.StepColor(n, count);

    private SKPoint WorldPix(int w, int h, double x, double y)
    {
        var (px, py) = ToPixel(x, y, w, h, CenterX, CenterY, Zoom);
        return new SKPoint((float)Math.Clamp(px, -1e7, 1e7), (float)Math.Clamp(py, -1e7, 1e7));
    }

    private void DrawOrbit(SKCanvas canvas, int w, int h, MathPlaneScene scene, float ui)
    {
        var c = PlaneC;
        var f = MathPlaneDynamics.OrbitMap(scene.MapSource, c);
        var orbit = MathPlaneDynamics.Orbit(f, scene.OrbitSteps);
        double pitch = Pitch(w, h, Zoom);

        using var dash = SKPathEffect.CreateDash(new[] { 6f * ui, 5f * ui }, 0);
        using var circle = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 1.2f * ui, Color = new SKColor(EscapeCircleColor), PathEffect = dash };
        var o = WorldPix(w, h, 0, 0);
        canvas.DrawCircle(o, (float)(2.0 / pitch), circle);

        using var seg = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 1.6f * ui };
        using var dot = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true };
        // #1696 — a script reveal shows whole steps up to floor(k); step floor(k) + 1 fades in.
        double shown = _reveal.Orbit ?? double.PositiveInfinity;
        SKColor Faded(uint col, int n) => n <= shown ? new SKColor(col)
            : new SKColor(col).WithAlpha((byte)Math.Round(255 * Math.Clamp(shown - (n - 1), 0, 1)));
        for (int n = 1; n < orbit.Count; n++)
        {
            if (n - 1 >= shown) break;
            seg.Color = Faded(OrbitColor(n, orbit.Count), n);
            canvas.DrawLine(WorldPix(w, h, orbit[n - 1].Real, orbit[n - 1].Imaginary), WorldPix(w, h, orbit[n].Real, orbit[n].Imaginary), seg);
        }
        float r = (orbit.Count > 200 ? 1.8f : 3f) * ui;
        for (int n = 0; n < orbit.Count; n++)
        {
            if (n > 0 && n - 1 >= shown) break;
            dot.Color = Faded(OrbitColor(n, orbit.Count), n);
            canvas.DrawCircle(WorldPix(w, h, orbit[n].Real, orbit[n].Imaginary), r, dot);
        }

        // c, the handle.
        var cp = WorldPix(w, h, c.Real, c.Imaginary);
        using var outline = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 1.5f * ui, Color = new SKColor(0xFF000000) };
        dot.Color = new SKColor(CHandleColor);
        canvas.DrawCircle(cp, 5.5f * ui, dot);
        canvas.DrawCircle(cp, 5.5f * ui, outline);
        using var font = new SKFont(SKTypeface.Default, 15f * ui);
        using var halo = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(0xC0000000) };
        canvas.DrawText("c", cp.X + 8f * ui + ui, cp.Y - 8f * ui + ui, font, halo);
        canvas.DrawText("c", cp.X + 8f * ui, cp.Y - 8f * ui, font, dot);

        string s = OrbitReadout(scene, c, orbit);
        using var small = new SKFont(SKTypeface.Default, 13f * ui);
        float y = h - 8f * ui;
        canvas.DrawText(s, 8f * ui + ui, y + ui, small, halo);
        canvas.DrawText(s, 8f * ui, y, small, dot);
    }

    /// <summary>#1554 — the orbit's read-out line.</summary>
    public static string OrbitReadout(MathPlaneScene scene, Complex c, System.Collections.Generic.IReadOnlyList<Complex> orbit)
    {
        string map = scene.MapSource ?? "z^2 + c";
        string head = $"orbit of 0 under {map}, c = {Cx(c.Real, c.Imaginary)}: ";
        if (MathPlaneDynamics.EscapeStep(orbit) is int e) return head + $"leaves |z| <= 2 at step {e}";
        int steps = orbit.Count - 1;
        return MathPlaneDynamics.Period(orbit) is int p
            ? head + $"bounded for {steps} steps, settles to period {p}"
            : head + $"bounded for {steps} steps";
    }

    private void DrawCobweb(SKCanvas canvas, int w, int h, MathPlaneCobweb cw, float ui)
    {
        var f = MathPlaneDynamics.CobwebMap(cw.Source, PlaneC.Real);
        if (f == null) return;
        var view = ViewBox(w, h);
        using var diag = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 1.4f * ui, Color = new SKColor(CobwebDiagonalColor) };
        double lo = Math.Min(view.XMin, view.YMin) - view.Pitch, hi = Math.Max(view.XMax, view.YMax) + view.Pitch;
        canvas.DrawLine(WorldPix(w, h, lo, lo), WorldPix(w, h, hi, hi), diag);

        using var curve = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 2.2f * ui, Color = new SKColor(CobwebCurveColor) };
        var lines = MathPlaneCurveSampler.SampleFunction(x => (x, f(x)), view.XMin - view.Pitch, view.XMax + view.Pitch, view);
        DrawLines(canvas, lines, (x, y) => WorldPix(w, h, x, y), curve);

        var v = MathPlaneDynamics.Cobweb(f, cw.X0, cw.Steps);
        using var stair = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 1.6f * ui, Color = new SKColor(CobwebStairColor), StrokeJoin = SKStrokeJoin.Round };
        // #1696 — a script reveal: whole steps (up and across: two segments each) up to
        // floor(k), then the next step fading in.
        int last = v.Count - 1;
        double fade = 0;
        if (_reveal.Cobweb is double k)
        {
            int whole = (int)Math.Floor(Math.Max(0, k));
            last = Math.Min(v.Count - 1, 2 * whole);
            fade = Math.Min(v.Count - 1, 2 * whole + 2) > last ? k - whole : 0;
        }
        if (last > 0)
            using (var path = new SKPath())
            {
                path.MoveTo(WorldPix(w, h, v[0].X, v[0].Y));
                for (int i = 1; i <= last; i++) path.LineTo(WorldPix(w, h, v[i].X, v[i].Y));
                canvas.DrawPath(path, stair);
            }
        if (fade > 0)
            using (var path = new SKPath())
            {
                path.MoveTo(WorldPix(w, h, v[last].X, v[last].Y));
                for (int i = last + 1; i <= Math.Min(v.Count - 1, last + 2); i++) path.LineTo(WorldPix(w, h, v[i].X, v[i].Y));
                stair.Color = new SKColor(CobwebStairColor).WithAlpha((byte)Math.Round(255 * fade));
                canvas.DrawPath(path, stair);
            }
        using var dot = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(CobwebStairColor) };
        canvas.DrawCircle(WorldPix(w, h, cw.X0, cw.X0), 4f * ui, dot);
    }

    /// <summary>#1553 — the probe's two read-out lines.</summary>
    public static (string Line1, string Line2) ProbeText((double X, double Y) z, Mat2 map, MathPlaneComplexMap? cmap)
    {
        if (cmap != null)
        {
            var d = cmap.Derivative(new Complex(z.X, z.Y));
            string l1 = $"f'({Cx(z.X, z.Y)}) = {Cx(d.Real, d.Imaginary)}";
            string l2 = double.IsFinite(d.Magnitude)
                ? $"|f'| = {Fmt(d.Magnitude)} (scale), arg f' = {Fmt(Math.Atan2(d.Imaginary, d.Real) * 180 / Math.PI)} deg (turn)"
                : "f' is not finite here";
            return (l1, l2);
        }
        if (map.IsIdentity) return ("no map: the square is unchanged", "");
        return ($"local map = [[{Fmt(map.A)}, {Fmt(map.B)}], [{Fmt(map.C)}, {Fmt(map.D)}]]",
                "a linear map is the same everywhere");
    }

    private static string Cx(double re, double im) => $"{Fmt(re)} {(im < 0 ? "-" : "+")} {Fmt(Math.Abs(im))}i";

    /// <summary>#1553 — the probe square's side in pixels.</summary>
    public const double ProbeSquarePixels = 28;
    public const uint ProbeColor = 0xFFFFFFFF;
    public const uint ProbeDimColor = 0x99FFFFFF;

    /// <summary>#1552 — the image of the major grid and axes under the map.</summary>
    private void DrawMappedGrid(SKCanvas canvas, int w, int h, MathPlaneScene scene, Mat2 map, double step, float ui)
    {
        var view = ViewBox(w, h);
        var pre = PreimageBox(view, map);
        // Keep the line count sane under strong shrinking maps: coarsen the step.
        while ((pre.Width / step) + (pre.Height / step) > 400) step *= 2;
        using var line = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 1.2f * ui, Color = new SKColor(MapGridColor) };
        using var axis = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 2f * ui, Color = new SKColor(AxisColor) };
        SKPoint S(double x, double y)
        {
            var (mx, my) = map.Apply(x, y);
            var (px, py) = ToPixel(mx, my, w, h, CenterX, CenterY, Zoom);
            const double lim = 1e7;
            return new SKPoint((float)Math.Clamp(px, -lim, lim), (float)Math.Clamp(py, -lim, lim));
        }
        if (scene.ShowGrid)
        {
            for (double x = Math.Ceiling(pre.XMin / step) * step; x <= pre.XMax; x += step)
                if (Math.Abs(x) > step * 1e-9) canvas.DrawLine(S(x, pre.YMin), S(x, pre.YMax), line);
            for (double y = Math.Ceiling(pre.YMin / step) * step; y <= pre.YMax; y += step)
                if (Math.Abs(y) > step * 1e-9) canvas.DrawLine(S(pre.XMin, y), S(pre.XMax, y), line);
        }
        if (scene.ShowAxes)
        {
            double r = 2 * Math.Max(Math.Max(Math.Abs(pre.XMin), Math.Abs(pre.XMax)), Math.Max(Math.Abs(pre.YMin), Math.Abs(pre.YMax)));
            canvas.DrawLine(S(-r, 0), S(r, 0), axis);
            canvas.DrawLine(S(0, -r), S(0, r), axis);
        }
    }

    /// <summary>#1552 — the unit square's image (a parallelogram on the images of
    /// i-hat and j-hat), shaded, with det printed inside.</summary>
    private void DrawDet(SKCanvas canvas, int w, int h, Mat2 map, float ui)
    {
        SKPoint S(double x, double y)
        {
            var (mx, my) = map.Apply(x, y);
            var (px, py) = ToPixel(mx, my, w, h, CenterX, CenterY, Zoom);
            return new SKPoint((float)Math.Clamp(px, -1e7, 1e7), (float)Math.Clamp(py, -1e7, 1e7));
        }
        using var path = new SKPath();
        path.MoveTo(S(0, 0)); path.LineTo(S(1, 0)); path.LineTo(S(1, 1)); path.LineTo(S(0, 1)); path.Close();
        using var fill = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(DetFillColor) };
        using var edge = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 1.5f * ui, Color = new SKColor(DetEdgeColor) };
        canvas.DrawPath(path, fill);
        canvas.DrawPath(path, edge);
        using var font = new SKFont(SKTypeface.Default, 14f * ui);
        using var ink = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(DetEdgeColor) };
        using var halo = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(0xC0000000) };
        string s = "det = " + Fmt(map.Det);
        var c = S(0.5, 0.5);
        float x = c.X - font.MeasureText(s) / 2;
        canvas.DrawText(s, x + ui, c.Y + ui, font, halo);
        canvas.DrawText(s, x, c.Y, font, ink);
    }

    /// <summary>#1552 — the map's real eigenvector lines (through the origin) and eigenvalues.</summary>
    private void DrawEigen(SKCanvas canvas, int w, int h, Mat2 map, float ui)
    {
        var eig = MathPlaneMap.Eigen(map, out bool all);
        using var font = new SKFont(SKTypeface.Default, 14f * ui);
        using var ink = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(EigenColor) };
        using var halo = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(0xC0000000) };
        void Text(string s, float x, float y) { canvas.DrawText(s, x + ui, y + ui, font, halo); canvas.DrawText(s, x, y, font, ink); }
        if (all)
        {
            Text("every vector is an eigenvector, \u03BB = " + Fmt(map.A), 8f * ui, h - 30f * ui);
            return;
        }
        if (eig.Count == 0)
        {
            Text("no real eigenvectors (the map turns every direction)", 8f * ui, h - 30f * ui);
            return;
        }
        var view = ViewBox(w, h);
        double r = 4 * Math.Max(view.Width, view.Height) + Math.Abs(view.XMin) + Math.Abs(view.YMin);
        double labelR = 0.3 * Math.Min(view.Width, view.Height);
        using var dash = SKPathEffect.CreateDash(new[] { 8f * ui, 6f * ui }, 0);
        using var line = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 2f * ui, Color = new SKColor(EigenColor), PathEffect = dash };
        SKPoint S(double x, double y)
        {
            var (px, py) = ToPixel(x, y, w, h, CenterX, CenterY, Zoom);
            return new SKPoint((float)Math.Clamp(px, -1e7, 1e7), (float)Math.Clamp(py, -1e7, 1e7));
        }
        foreach (var e in eig)
        {
            canvas.DrawLine(S(-r * e.X, -r * e.Y), S(r * e.X, r * e.Y), line);
            var at = S(labelR * e.X, labelR * e.Y);
            Text("\u03BB = " + Fmt(e.Lambda), at.X + 6f * ui, at.Y - 6f * ui);
        }
    }

    /// <summary>Read-out number: up to 4 decimals, no trailing zeros.</summary>
    private static string Fmt(double v)
        => Math.Abs(v) < 5e-5 ? "0" : v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

    public const uint CaptionColor = 0xFFF0F0F0;
    public const uint CaptionBoxColor = 0xB0000000;

    /// <summary>#1696 — a caption at the bottom centre, word-wrapped to 80% of the width,
    /// on a dark box, at <paramref name="alpha"/>. Sits above the orbit read-out line.</summary>
    internal static void DrawCaption(SKCanvas canvas, int w, int h, string text, double alpha, float ui)
    {
        byte A(uint c) => (byte)Math.Round((c >> 24) * Math.Clamp(alpha, 0, 1));
        using var font = new SKFont(SKTypeface.Default, 20f * ui);
        float maxW = w * 0.8f, lineH = font.Spacing;
        var lines = new System.Collections.Generic.List<string>();
        foreach (var para in text.Split("\\n"))
        {
            string cur = "";
            foreach (var word in para.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string next = cur.Length == 0 ? word : cur + " " + word;
                if (cur.Length > 0 && font.MeasureText(next) > maxW) { lines.Add(cur); cur = word; }
                else cur = next;
            }
            lines.Add(cur);
        }
        float widest = 0;
        foreach (var l in lines) widest = Math.Max(widest, font.MeasureText(l));
        float pad = 8f * ui, boxH = lines.Count * lineH + 2 * pad, boxW = widest + 2 * pad;
        float bottom = h - 34f * ui, top = bottom - boxH, left = (w - boxW) * 0.5f;
        using var box = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(CaptionBoxColor).WithAlpha(A(CaptionBoxColor)) };
        canvas.DrawRoundRect(new SKRect(left, top, left + boxW, bottom), 6f * ui, 6f * ui, box);
        using var ink = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = new SKColor(CaptionColor).WithAlpha(A(CaptionColor)) };
        float y = top + pad - font.Metrics.Ascent;
        foreach (var l in lines)
        {
            canvas.DrawText(l, (w - font.MeasureText(l)) * 0.5f, y, font, ink);
            y += lineH;
        }
    }

    /// <summary>#1696 — <paramref name="top"/> := under + (top − under) · alpha, per channel (opaque).</summary>
    public static void BlendOver(uint[] top, uint[] under, double alpha)
    {
        int a = (int)Math.Round(Math.Clamp(alpha, 0, 1) * 256), ia = 256 - a;
        for (int i = 0; i < top.Length && i < under.Length; i++)
        {
            uint t = top[i], u = under[i];
            uint r = (uint)((((u >> 16) & 0xFF) * ia + ((t >> 16) & 0xFF) * a) >> 8);
            uint g = (uint)((((u >> 8) & 0xFF) * ia + ((t >> 8) & 0xFF) * a) >> 8);
            uint b = (uint)(((u & 0xFF) * ia + (t & 0xFF) * a) >> 8);
            top[i] = 0xFF000000u | (r << 16) | (g << 8) | b;
        }
    }

    /// <summary>#1696 — the first <paramref name="fraction"/> of <paramref name="lines"/> by
    /// length (in their own coordinates), cutting the last kept segment part-way. Pieces
    /// keep their order; a fraction of 1 or more returns the input.</summary>
    public static System.Collections.Generic.List<System.Collections.Generic.List<(double X, double Y)>> TruncateLines(
        System.Collections.Generic.List<System.Collections.Generic.List<(double X, double Y)>> lines, double fraction)
    {
        if (fraction >= 1) return lines;
        var result = new System.Collections.Generic.List<System.Collections.Generic.List<(double X, double Y)>>();
        if (fraction <= 0) return result;
        static double Len((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        double total = 0;
        foreach (var l in lines) for (int i = 1; i < l.Count; i++) total += Len(l[i - 1], l[i]);
        double left = total * fraction;
        foreach (var l in lines)
        {
            if (l.Count == 0) continue;
            var kept = new System.Collections.Generic.List<(double X, double Y)> { l[0] };
            for (int i = 1; i < l.Count; i++)
            {
                double d = Len(l[i - 1], l[i]);
                if (d <= left) { kept.Add(l[i]); left -= d; continue; }
                double u = d > 0 ? left / d : 0;
                kept.Add((l[i - 1].X + (l[i].X - l[i - 1].X) * u, l[i - 1].Y + (l[i].Y - l[i - 1].Y) * u));
                left = 0;
                break;
            }
            if (kept.Count > 1) result.Add(kept);
            if (left <= 0) break;
        }
        return result;
    }

    /// <summary>#1551 — opacity of a region's shading.</summary>
    public const double RegionAlpha = 0.30;

    /// <summary>#1551 — blend <paramref name="color"/> at <paramref name="alpha"/> over
    /// the masked pixels (opaque result).</summary>
    public static void BlendRegion(uint[] buffer, bool[] mask, uint color, double alpha)
    {
        int a = (int)Math.Round(alpha * 256), ia = 256 - a;
        uint cr = (color >> 16) & 0xFF, cg = (color >> 8) & 0xFF, cb = color & 0xFF;
        for (int i = 0; i < mask.Length && i < buffer.Length; i++)
        {
            if (!mask[i]) continue;
            uint p = buffer[i];
            uint r = (uint)((((p >> 16) & 0xFF) * ia + cr * a) >> 8);
            uint g = (uint)((((p >> 8) & 0xFF) * ia + cg * a) >> 8);
            uint b = (uint)(((p & 0xFF) * ia + cb * a) >> 8);
            buffer[i] = 0xFF000000u | (r << 16) | (g << 8) | b;
        }
    }

    /// <summary>#1550 — the visible world rectangle of the current view (y-up).</summary>
    public MathPlaneViewBox ViewBox(int w, int h)
    {
        double pitch = Pitch(w, h, Zoom);
        double wcy = -CenterY;
        return new MathPlaneViewBox(CenterX - w * 0.5 * pitch, CenterX + w * 0.5 * pitch,
                                    wcy - h * 0.5 * pitch, wcy + h * 0.5 * pitch, pitch);
    }

    /// <summary>Shaft plus a filled head whose point is exactly at <paramref name="tip"/>.
    /// A vector shorter on screen than its head draws the head alone, scaled down.</summary>
    private static void DrawArrow(SKCanvas canvas, SKPoint tail, SKPoint tip, SKPaint stroke, SKPaint fill, float ui)
    {
        float dx = tip.X - tail.X, dy = tip.Y - tail.Y;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 1e-3f) return;
        float ux = dx / len, uy = dy / len;
        float headLen = Math.Min(14f * ui, len), headHalf = headLen * 0.45f;
        var baseCentre = new SKPoint(tip.X - ux * headLen, tip.Y - uy * headLen);

        stroke.StrokeWidth = 3f * ui;
        stroke.StrokeCap = SKStrokeCap.Butt;
        if (len > headLen) canvas.DrawLine(tail, baseCentre, stroke);
        stroke.StrokeCap = SKStrokeCap.Round;

        using var head = new SKPath();
        head.MoveTo(tip);
        head.LineTo(baseCentre.X - uy * headHalf, baseCentre.Y + ux * headHalf);
        head.LineTo(baseCentre.X + uy * headHalf, baseCentre.Y - ux * headHalf);
        head.Close();
        canvas.DrawPath(head, fill);
    }
}
