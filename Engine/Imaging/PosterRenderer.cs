// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Imaging/PosterRenderer.cs
//
// Shell-neutral poster / high-resolution capture engine extracted from the
// MainForm WinForms partials (ImageCapture.cs: BuildAltCalculatorForCapture +
// TakePosterScreenshot). Renders a fresh offscreen calculator at an arbitrary
// resolution, optionally rotates 90° CW for portrait output, picks a
// contrast-aware watermark colour, and saves through ImageExport.
//
// Pure CPU + System.Drawing — no D3D, no WinForms, no MainForm fields. Both the
// legacy WinForms shell and the Avalonia shell construct a PosterRequest and
// call RenderToFile; the only UI-thread work the caller keeps is button-state
// and status text. The render itself is synchronous and cancellable, so callers
// wrap it in Task.Run with their own CancellationToken.

using FracturingFog.FFMath;
using System;
using System.Drawing;
using System.Threading;

using FracturingFog.Calculators.Generated;
using FracturingFog.Interefaces;
using FracturingFog.Models;

namespace FracturingFog.Imaging
{
    /// <summary>Immutable description of a poster/high-res capture job. Carries
    /// the full quad-precision centre (Hi + 3 low limbs) so a Mandelbrot deep
    /// zoom survives the offscreen re-render at poster resolution.</summary>
    public sealed record PosterRequest
    {
        // Quad-precision centre — only the Mandelbrot path consumes the low
        // limbs; alt calculators read the Hi halves (CenterX / CenterY) only.
        public double CenterX { get; init; }
        public double CenterXLo { get; init; }
        public double CenterX2 { get; init; }
        public double CenterX3 { get; init; }
        public double CenterY { get; init; }
        public double CenterYLo { get; init; }
        public double CenterY2 { get; init; }
        public double CenterY3 { get; init; }

        // D-6b2 — OD limbs of the centre. Engaged only when the
        // Mandelbrot calculator runs the OD reference-orbit path (zoom
        // > 1e50). DD / QD renders leave them 0.
        public double CenterX4 { get; init; }
        public double CenterX5 { get; init; }
        public double CenterX6 { get; init; }
        public double CenterX7 { get; init; }
        /// <summary>#1840 — the exact centre (null: none), for the AP reference orbit past OD.</summary>
        public FracturingFog.FFMath.ExactCentre? CenterExact { get; init; }
        public double CenterY4 { get; init; }
        public double CenterY5 { get; init; }
        public double CenterY6 { get; init; }
        public double CenterY7 { get; init; }

        public double Zoom { get; init; }

        /// <summary>#1860 (epic #1428, C10) — log10 of the zoom past double's range, where
        /// <see cref="Zoom"/> holds double.MaxValue (NaN: <see cref="Zoom"/> is the zoom).</summary>
        public double ZoomLog10 { get; init; } = double.NaN;

        /// <summary>#1860 — the log zoom the calculator takes: <see cref="ZoomLog10"/> while
        /// <see cref="Zoom"/> is still its saturated value (a <c>with</c> that sets a new
        /// zoom drops it, as the view state's stamp rule, #1836), else NaN.</summary>
        public double DepthZoomLog10
            => !double.IsNaN(ZoomLog10) && Zoom.Equals(FracturingFog.ViewState.ZoomLog.FromLog10(ZoomLog10)) ? ZoomLog10 : double.NaN;
        public int MaxIterations { get; init; }

        /// <summary>SM-1 (#1267) — when set and the Mandelbrot frame comes out
        /// entirely in-set, raise the cap until pixels escape and re-render
        /// (<see cref="IterationRescue"/>); the raised cap is written to the
        /// report. For callers whose cap is a default rather than an explicit
        /// choice (batch without --iterations). Ignored for cluster sub-rect
        /// tiles. A reference, so <c>with</c> copies share it.</summary>
        public IterationRescueReport? IterationRescue { get; init; }

        /// <summary>#1426 — with <see cref="IterationRescue"/>: the cap is the default
        /// (not a saved or given count), so a partly short frame is raised too
        /// (<see cref="FracturingFog.IterationRescue.LooksShort"/>), as the live view does
        /// for a formula cap.</summary>
        public bool IterationRescuePartial { get; init; }

        public FractalType FractalType { get; init; }
        public IColorMap ColorMap { get; init; } = null!;
        public QualityPreset Quality { get; init; } = null!;
        public FractalParameters FractalParameters { get; init; } = new();

        // S6 (#408) — optional persistent froxel temporal-reprojection history. A
        // sequence renderer (e.g. SceneVideoRenderer) hands the SAME instance to every
        // frame so animated fog blends across frames (needs Relief2DFroxelTemporal on).
        // Null (the default) = single-frame froxel, byte-identical to before.
        public FracturingFog.Rendering.Lighting.FroxelHistory? FroxelHistory { get; init; }

        // S1 (#398) — optional previous-frame relief camera for the motion-vector AOV.
        // A sequence renderer captures frame N's camera (the aovCapture's CurrentCamera,
        // set by the render) and hands it back here on frame N+1 so the render fills the
        // Motion channel of a supplied capture-motion aovCapture. Null (the default) =
        // no motion fill (byte-identical); only meaningful with a motion-capturing AOV.
        public FracturingFog.Rendering.Lighting.ReliefMotionVector.CameraView? PreviousCamera { get; init; }

        // S4 (#402) — optional persistent SVGF denoise history. A sequence renderer hands
        // the SAME instance to every frame so the relief denoise accumulates temporally
        // (reproject + variance-guided À-Trous) when Relief2DDenoiseTemporal is on. The
        // pass updates the history's PrevCamera each frame, which the caller threads back
        // as PreviousCamera. Null (the default) = the plain single-frame denoise.
        public SvgfHistory? SvgfHistory { get; init; }

        // #508 — the interactive view's dedicated HI-RES relief field (the host's
        // _reliefFieldCalc floor field, Relief2DHiResField). When supplied, the
        // offscreen relief RAYMARCH uses this field instead of re-deriving the
        // calculator's coarser SmoothBuffer, so a poster / wallpaper's Relief 3D
        // matches the on-screen frame (WYSIWYG). Null → fall back to SmoothBuffer
        // (batch / no host field), the pre-#508 behaviour. Dims are the FIELD grid,
        // decoupled from the output size (HeightDe samples by normalised coords).
        public float[]? ReliefField { get; init; }
        public int ReliefFieldW { get; init; }
        public int ReliefFieldH { get; init; }

        // Post-FX (parity with the interactive ViewState sliders). Defaults =
        // identity. Brightness/Contrast are a BGRA post-pass; HistogramEq is
        // adaptive equalization strength applied on the calculator before the
        // colour buffer is read (Mandelbrot only).
        public int Brightness { get; init; }   // -100..100, 0 = none
        public int Contrast { get; init; }     // -100..100, 0 = none
        // F6 part 2 — image gamma slider parity with the interactive present.
        // Same encoding as ViewState.Gamma (−100..100, 0 = none); gamma =
        // 2^(slider/100). Without this the offscreen poster silently dropped the
        // live gamma the on-screen frame applied (FractalRenderHost.UploadProcessedBuffer).
        public int Gamma { get; init; }        // -100..100, 0 = none
        public int HistogramEq { get; init; }  //    0..100, 0 = none
        /// <summary>#1380 — run the quality preset's temporal AA (TaaMaxSamples) the
        /// way the live view settles a still view. On for stills (--batch image,
        /// the export paths via FractalRenderHost.CreatePosterRequest); off for
        /// video / scene frames, probes and previews (the default).</summary>
        public bool TemporalAa { get; init; }

        /// <summary>#2198 — render the frame as a live playback frame: a physics family
        /// (<see cref="FracturingFog.Rendering.ILiveFrameCalculator"/>) may then trace in
        /// <see cref="LivePrecision"/> (fp32 on the GPU), as the live view plays an
        /// animation. Off for stills, videos and the batch (the default: unchanged).</summary>
        public bool LiveFrame { get; init; }

        /// <summary>#2198 — the live precision of a <see cref="LiveFrame"/> (the host's
        /// <c>LivePhysicsPrecision</c>).</summary>
        public FracturingFog.LivePrecision LivePrecision { get; init; }

        /// <summary>#2198 — the live host's GPU compute switch (Ctrl+G) for a physics family;
        /// null (the default) = the region's GPU render switch, as every export.</summary>
        public bool? GpuComputeAllowed { get; init; }

        /// <summary>S2 (#389) — output-stage view transform / tonemap, parity with
        /// <c>ViewState.ViewTransform</c>. Default None = identity (byte-identical).</summary>
        public ViewTransform ViewTransform { get; init; } = ViewTransform.None;
        /// <summary>S2 (#389) — exposure in stops before the view transform; 0 =
        /// neutral. Parity with <c>ViewState.ViewExposureEv</c>.</summary>
        public float ViewExposureEv { get; init; }

        /// <summary>F11 ordered-dither deband of the palette float→byte quantise
        /// (CPU F11a + GPU F11b). Off = plain truncate/round. The colour pipeline
        /// reads this through process-global <see cref="GradientColorMap"/> statics,
        /// which <see cref="PosterRenderer.RenderToFile"/> sets from this request
        /// (and restores afterwards) so a headless / batch render is deterministic
        /// regardless of whatever the last interactive frame left in those globals.</summary>
        public bool BandDither { get; init; }

        /// <summary>Ordered-dither amplitude in [0,100]; 100 = full ±0.5-LSB spread.
        /// Only consulted when <see cref="BandDither"/> is on.</summary>
        public int BandDitherStrength { get; init; } = 100;

        /// <summary>Landscape render dimensions. When <see cref="Rotate"/> is
        /// set the saved image is the 90°-rotated transpose of these.</summary>
        public int Width { get; init; }
        public int Height { get; init; }

        /// <summary>Rotate the landscape render 90° clockwise before saving
        /// (portrait output / explicit rotate request).</summary>
        public bool Rotate { get; init; }

        /// <summary>#2223 — the picture's turn in degrees (positive = clockwise), the live
        /// view's turn (<c>--view-turn</c>). A flat 2D view renders a square canvas at the
        /// same pixel size and turns it into the frame after the display pipeline
        /// (<see cref="View2DRotation"/>), as the live view and the scene export do.
        /// 0 = level. Ignored for 3D, Relief 3D and cluster tiles.</summary>
        public double ViewTurnDeg { get; init; }

        /// <summary>#2223 — true when <see cref="ViewTurnDeg"/> turns this render.</summary>
        public bool ViewTurnApplies
            => FracturingFog.ViewState.ViewTurn.IsTurned(ViewTurnDeg)
               && !FracturingFog.ViewState.FractalViewState.IsThreeD(FractalType)
               && !(FractalParameters?.Relief2DEnabled ?? false)
               && ImageWidth <= 0;

        // ── #610 letterbox padding ─────────────────────────────────────────
        /// <summary>#610 — when both are &gt; 0 and smaller than <see cref="Width"/>
        /// / <see cref="Height"/>, the scene is rendered into this INNER rect
        /// (matching the on-screen aspect) and centred on the full Width×Height
        /// canvas, the surround bars filled with <see cref="SurroundColor"/>. 0
        /// (the default) = no letterbox — the Aspect / View modes fill the whole
        /// output. Set only by <see cref="PosterAspectMode.Letterbox"/>.</summary>
        public int LetterboxInnerW { get; init; }
        public int LetterboxInnerH { get; init; }

        /// <summary>#610 — ARGB fill for the letterbox bars: the active theme's
        /// out-of-bounds surround colour (#615), else its in-set colour, else
        /// opaque black. Only consulted when the LetterboxInner* dims engage a
        /// letterbox render.</summary>
        public uint SurroundColor { get; init; } = 0xFF000000u;

        public string Path { get; init; } = "";
        public ImageFileFormat Format { get; init; } = ImageFileFormat.Png;
        public string Watermark { get; init; } = "";
        public string SubText { get; init; } = "";

        /// <summary>Optional custom watermark to composite onto the saved
        /// poster. When non-null, replaces the default Watermark / SubText
        /// composition; the SubText (program/version) still appears beneath the
        /// user's top-line, built by <see cref="WatermarkResolver.Resolve"/>.</summary>
        public WatermarkDef? CustomWatermark { get; init; }
        /// <summary>#1546 — for the custom watermark's {region} and {theme} fields.</summary>
        public string RegionName { get; init; } = "";
        public string ThemeName { get; init; } = "";

        /// <summary>Pixels-per-inch metadata stamped into the saved file. 0 =
        /// leave whatever the encoder defaults to (96 dpi). Set when the
        /// caller wants the print pipeline to honour a poster size — print
        /// drivers read this to scale the image to physical inches without
        /// the user having to type a size at print time.</summary>
        public float Dpi { get; init; }

        /// <summary>Compression for a <c>.exr</c> save (roadmap S7, #394).
        /// Default None = uncompressed / byte-stable; Zip = smaller, lossless,
        /// not byte-stable. Ignored for non-EXR formats.</summary>
        public ExrCompression ExrCompression { get; init; } = ExrCompression.None;

        /// <summary>#1305 — composite a scannable QR code into the final image
        /// (after rotation, before the watermark + write). Null = no QR.</summary>
        public QrCodeOptions? Qr { get; init; }

        /// <summary>#1554 — the math overlay (axes + the orbit of a pinned point),
        /// drawn on the composed frame before rotation, QR and watermark. Null = none.</summary>
        public FracturingFog.ViewState.MathOverlaySpec? MathOverlay { get; init; }

        /// <summary>#1735 — the math overlay on a 3D view (axes, bailout sphere and the orbit of
        /// this object-space point), drawn with the render's own camera and depth on the finished
        /// display buffer, as the live host does. Null = none.</summary>
        public FracturingFog.ViewState.MathOverlay3DSpec? MathOverlay3D { get; init; }

        /// <summary>#1735 — filled by the render: whether <see cref="MathOverlay3D"/> was drawn,
        /// and why not. A reference, so <c>with</c> copies share it.</summary>
        public MathOverlay3DReport? MathOverlay3DReport { get; init; }

        /// <summary>#2265 — mark the pixels the render cannot vouch for, on the finished display buffer. Null = no
        /// marks. The marks are those of the first, unjittered sample.</summary>
        public FracturingFog.Render.TrustOverlaySettings? TrustOverlay { get; init; }

        /// <summary>#2265 — filled by the render: the mask in the saved picture's pixels, before a 90 degree rotation.
        /// Set it without <see cref="TrustOverlay"/>'s style to get the mask and leave the picture alone.</summary>
        public TrustOverlayCapture? TrustCapture { get; init; }

        /// <summary>#2235 — filled by the render: its run report, from the same first sample. A reference, as above.</summary>
        public RunReportCapture? RunCapture { get; init; }

        /// <summary>#1410 — runtime state of a QR extruded into the relief (set by
        /// <see cref="PosterRenderer.RenderToFile"/> when <see cref="Qr"/> asks for it;
        /// filled by the relief stage, consumed when the QR is applied).</summary>
        public FracturingFog.Imaging.Qr.QrReliefState? QrReliefState { get; init; }

        /// <summary>#1411 — keep a copy of the saved image's display buffer from just
        /// before the QR is applied (<see cref="PosterResult.PreQrPixels"/>), so a QR
        /// tile mesh can be built from the same render.</summary>
        public bool KeepPreQrPixels { get; init; }

        // ── D-6b — sub-rect rendering for cluster tile workers ─────────────
        // When non-zero, the worker renders only a sub-rect of a larger
        // image and derives per-pixel dc from the FULL image's centre +
        // dims, so every tile of the same image shares the master-shipped
        // reference orbit. Zero = legacy single-render / per-tile-centre.

        public int ImageWidth     { get; init; }
        public int ImageHeight    { get; init; }
        public int SubRectOffsetX { get; init; }
        public int SubRectOffsetY { get; init; }

        /// <summary>#1815 — this cluster tile was grown by the 2D SSAO's reach (a halo the
        /// caller crops), so the pass runs on it in the whole frame's geometry. Set by
        /// <see cref="PosterRenderer"/> itself; a tile without it skips the pass.</summary>
        public bool SsaoTileHalo { get; init; }

        /// <summary>D-6b — master-computed DD reference orbit. When non-null
        /// (and the centre + maxIter match), the calculator's
        /// ComputeReferenceOrbit step short-circuits and the per-tile
        /// recompute is skipped. <c>null</c> = legacy compute-per-tile.</summary>
        public MandelbrotCalculator.OrbitDD? SeededOrbit { get; init; }

        /// <summary>D-6b2 — QD-precision shared reference orbit (zoom &gt;
        /// 1e25). Set by the host when the master ships a QD-limbs blob.
        /// At most one of SeededOrbit / SeededOrbitQD / SeededOrbitOD is
        /// non-null per render; the calculator's centerSame check
        /// enforces zero limbs for whichever isn't shipped.</summary>
        public MandelbrotCalculator.OrbitQD? SeededOrbitQD { get; init; }

        /// <summary>D-6b2 — OD-precision shared reference orbit (zoom &gt;
        /// 1e50). Same single-active-orbit constraint as
        /// <see cref="SeededOrbitQD"/>.</summary>
        public MandelbrotCalculator.OrbitOD? SeededOrbitOD { get; init; }

        /// <summary>#1884 (epic #1428, C6c) — the tier-3 (BigFloat) shared reference orbit,
        /// past 1e110. Same single-active-orbit constraint; the calculator's tier-3 cache
        /// check (exact centre, precision, cap) decides whether it is used.</summary>
        public MandelbrotCalculator.OrbitAP? SeededOrbitAP { get; init; }
    }

    /// <summary>Outcome of a poster render — the on-disk pixel dimensions
    /// (post-rotation) and how long the calculation took.</summary>
    public readonly struct PosterResult
    {
        public PosterResult(int savedWidth, int savedHeight, long elapsedMs)
        {
            SavedWidth = savedWidth;
            SavedHeight = savedHeight;
            ElapsedMs = elapsedMs;
        }
        public int SavedWidth { get; }
        public int SavedHeight { get; }
        public long ElapsedMs { get; }

        /// <summary>#1305 — the QR composited into the image (null = none), with
        /// the verification of the saved file when the request asked for it.</summary>
        public FracturingFog.Imaging.Qr.QrExportReport? Qr { get; init; }

        /// <summary>#1411 — the display buffer before the QR (saved orientation), when
        /// <see cref="PosterRequest.KeepPreQrPixels"/> asked for it.</summary>
        public uint[]? PreQrPixels { get; init; }

        /// <summary>#1640 — encoding and writing the file, after <see cref="ElapsedMs"/>
        /// stops (shown by <c>--batch --verbose</c>).</summary>
        public long EncodeMs { get; init; }
    }

    /// <summary>Offscreen high-resolution fractal renderer shared by both shells.</summary>
    /// <summary>#2265 — the trust mask of a render. A reference, so <c>with</c> copies of the request share it.</summary>
    public sealed class TrustOverlayCapture
    {
        /// <summary>What to look for. The style is not used here.</summary>
        public FracturingFog.Render.TrustOverlaySettings Settings { get; init; } = new();
        public TrustMask? Mask { get; set; }
    }

    /// <summary>#2235 — the run report of a render, and the outcomes it drew (null: the type has none), at the size of the
    /// calculated view.</summary>
    public sealed class RunReportCapture
    {
        public FracturingFog.Render.RunReport? Report { get; set; }
        public int[]? Outcomes { get; set; }
        /// <summary>The view that was calculated: the inner rectangle of a letterboxed picture, the canvas of a turned one.</summary>
        public PosterRequest? View { get; set; }
    }

    /// <summary>#1735 — what a render did with <see cref="PosterRequest.MathOverlay3D"/>.</summary>
    public sealed class MathOverlay3DReport
    {
        /// <summary>The overlay was drawn.</summary>
        public bool Drawn { get; set; }
        /// <summary>Drawn without depth (thin-lens DoF): nothing dimmed, a note on the image.</summary>
        public bool NoDepth { get; set; }
        /// <summary>Why it was not drawn (null when drawn).</summary>
        public string? Reason { get; set; }
    }

    public static class PosterRenderer
    {
        /// <summary>#189 (performance safety) — a conservative estimate of the peak
        /// managed memory (bytes) a poster render of <paramref name="width"/> ×
        /// <paramref name="height"/> holds live at once: the final ARGB image, the
        /// calculator's colour + iteration/smooth aux buffers, the relief field +
        /// colour scratch when relief is on, and the rotation copy when the output
        /// is rotated. Deliberately high so the shell warns before an out-of-memory
        /// render rather than after. Overflow-safe (uses long math).</summary>
        public static long EstimatePeakBytes(int width, int height, bool relief, bool rotate)
        {
            long px = Math.Max(0L, (long)width) * Math.Max(0, height);
            // ARGB colour buffer = 4 B/px. Mandelbrot keeps iteration (int) +
            // smooth (double) + escape aux alongside the colour buffer, so budget
            // ~5× the colour buffer for a flat render. Relief adds the (possibly
            // hi-res) height field + a colour scratch + per-hit work: ~8×.
            long perPixel = relief ? 8L * 4L : 5L * 4L;
            long bytes = px * perPixel;
            if (rotate) bytes += px * 4L;   // separate rotated destination buffer
            return bytes;
        }

        /// <summary>#189 — total physical memory the runtime currently believes is
        /// available to the process, for comparing against
        /// <see cref="EstimatePeakBytes"/>.</summary>
        public static long AvailableMemoryBytes()
        {
            var info = GC.GetGCMemoryInfo();
            long avail = info.TotalAvailableMemoryBytes;
            return avail > 0 ? avail : 0;
        }

        /// <summary>
        /// Render the request to an offscreen buffer and save it. Synchronous and
        /// cancellable — callers run this on a background thread. Throws on render
        /// or save failure (callers surface the message in their own UI).
        /// </summary>
        public static PosterResult RenderToFile(PosterRequest req, CancellationToken token)
        {
            if (req == null) throw new ArgumentNullException(nameof(req));
            if (req.Width <= 0 || req.Height <= 0)
                throw new ArgumentException("Poster dimensions must be positive.", nameof(req));

            // #610 letterbox — render the scene into the INNER rect (matching the
            // on-screen aspect) and centre it on the full canvas, padding the bars
            // with the surround colour. The inner render runs the full display
            // pipeline; the rotate (portrait) still happens in WritePoster over the
            // padded canvas, so a portrait letterbox composes correctly.
            if (req.LetterboxInnerW > 0 && req.LetterboxInnerH > 0
                && (req.LetterboxInnerW < req.Width || req.LetterboxInnerH < req.Height))
            {
                int iw = Math.Min(req.LetterboxInnerW, req.Width);
                int ih = Math.Min(req.LetterboxInnerH, req.Height);
                var innerReq = req with
                {
                    Width = iw, Height = ih, Rotate = false,
                    LetterboxInnerW = 0, LetterboxInnerH = 0,
                };
                uint[] innerBuf = RenderDisplayBuffer(innerReq, token, out int rw, out int rh, out long innerMs);
                uint[] padded = PadCentred(innerBuf, rw, rh, req.Width, req.Height, req.SurroundColor);
                if (req.TrustCapture is { Mask: { } inner } letterboxed) letterboxed.Mask = inner.Padded(req.Width, req.Height);   // #2265
                return WritePoster(req, padded, req.Width, req.Height, innerMs);
            }

            // #1410 — a QR extruded into the relief raymarch (square, unrotated output;
            // the letterbox path above keeps the flat QR).
            if (req.Qr is { Relief: true } && !req.Rotate
                && req.FractalParameters is { Relief2DEnabled: true, Relief2DRaymarch: true })
                req = req with { QrReliefState = new FracturingFog.Imaging.Qr.QrReliefState(req.Qr) };

            uint[] display = RenderDisplayBuffer(req, token, out int dw, out int dh, out long ms);
            return WritePoster(req, display, dw, dh, ms);
        }

        /// <summary>Render + grade + tonemap + composite the poster into its final
        /// display buffer — everything <see cref="RenderToFile"/> does except the
        /// watermark + file write. Split out for the #610 letterbox path, which
        /// renders this at the inner rect then pads the result onto the full
        /// canvas. The non-letterbox path is byte-identical to the pre-#610 body.</summary>
        private static uint[] RenderDisplayBuffer(PosterRequest req, CancellationToken token,
            out int w, out int h, out long elapsedMs)
        {
            // #2265 — the marks go on the finished buffer, after a turn, as the live view draws them: the inner
            // render only finds them.
            if (req.TrustOverlay is { On: true } marks)
            {
                var capture = req.TrustCapture ?? new TrustOverlayCapture { Settings = marks };
                uint[] shown = RenderDisplayBuffer(req with { TrustOverlay = null, TrustCapture = capture }, token, out w, out h, out elapsedMs);
                if (capture.Mask is { } mask && mask.Width == w && mask.Height == h) mask.Paint(shown, marks);
                return shown;
            }

            // #2223 — a turned view: render the square canvas that covers the turned frame at
            // the same pixel size (zoom x max(w, h) / side), run the display pipeline on it,
            // then turn it into the frame. The watermark, QR and file write that follow stay
            // level, as the live view's screen-space layers.
            if (req.ViewTurnApplies)
            {
                int side = View2DRotation.CanvasSize(req.Width, req.Height);
                double t = View2DRotation.CanvasZoomLog10(req.Width, req.Height, side);
                double czl = double.IsNaN(req.ZoomLog10) ? double.NaN : req.ZoomLog10 + t;
                double cz = double.IsNaN(czl) ? req.Zoom * Math.Pow(10, t) : FracturingFog.ViewState.ZoomLog.FromLog10(czl);
                var canvasReq = req with { Width = side, Height = side, Zoom = cz, ZoomLog10 = czl, ViewTurnDeg = 0 };
                uint[] canvas = RenderDisplayBuffer(canvasReq, token, out int cw, out int ch, out elapsedMs);
                if (cw != side || ch != side) { w = cw; h = ch; return canvas; }
                var turned = new uint[req.Width * req.Height];
                View2DRotation.ResampleInto(canvas, side, turned, req.Width, req.Height, req.ViewTurnDeg, parallel: true);
                if (req.TrustCapture is { Mask: { } level } onCanvas) onCanvas.Mask = level.Turned(req.Width, req.Height, req.ViewTurnDeg);   // #2265
                w = req.Width; h = req.Height;
                return turned;
            }

            // #1815 — a Mandelbrot cluster tile with the flat 2D SSAO on: render the tile grown
            // by the pass's reach (clamped to the frame), run everything on that, and crop. The
            // pass reads neighbours, so this is what makes the tile's pixels the whole frame's.
            if (TileSsaoHalo(req, out int ex0, out int ey0, out int ew, out int eh))
            {
                var grown = req with
                {
                    Width = ew, Height = eh, SubRectOffsetX = ex0, SubRectOffsetY = ey0, SsaoTileHalo = true,
                };
                uint[] big = RenderDisplayBuffer(grown, token, out int bw, out _, out elapsedMs);
                int dx = req.SubRectOffsetX - ex0, dy = req.SubRectOffsetY - ey0;
                var crop = new uint[req.Width * req.Height];
                for (int y = 0; y < req.Height; y++)
                    Array.Copy(big, (y + dy) * bw + dx, crop, y * req.Width, req.Width);
                w = req.Width; h = req.Height;
                return crop;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();

            // S2 (#396) — CORE true-linear intermediate producer wiring. When a view
            // transform is active on a relief-RAYMARCH poster with a NEUTRAL grade,
            // capture the render's pre-clamp HDR beauty so the transform tonemaps real
            // highlight headroom instead of the clamped 8-bit buffer. Gated on a
            // neutral brightness/contrast/gamma because that grade is applied to the
            // 8-bit buffer BEFORE the transform — with it neutral the fallback buffer
            // equals the raw beauty, so terrain-HDR and sky-fallback pixels stay
            // consistent. Any other case falls through to the unchanged 8-bit path.
            bool neutralGrade = req.Brightness == 0 && req.Contrast == 0 && req.Gamma == 0;
            // S12.1 (#652) — relief stage-2 Tone Map / Bloom consume the same HDR beauty,
            // so capture it when an FX tonemap/bloom is active too, not just a view
            // transform (exposure alone is a pre-tonemap multiply, inert on its own).
            bool fxTonemap = req.FractalParameters is not null
                && (req.FractalParameters.Lighting.ToneMap != FracturingFog.Rendering.Lighting.ToneMapOperator.None
                    || req.FractalParameters.Lighting.BloomStrength > 0.0);
            bool wantHdr = (req.ViewTransform != ViewTransform.None || fxTonemap) && neutralGrade
                && req.FractalParameters is { Relief2DEnabled: true, Relief2DRaymarch: true }
                // The HDR plane is the PRE-denoise beauty; tonemapping it would drop a
                // guided denoise, so the HDR headroom path is used only when denoise is
                // off. Denoise + transform keeps the (denoised) 8-bit tonemap.
                && !ReliefDenoisePass.Enabled(req.FractalParameters);
                // S12 (#655/#652) — froxel-in-HDR: the froxel post-pass now composites its
                // volume into the captured HDR beauty too (HeightfieldRaymarch2D →
                // FroxelCameraVolume.Apply(..., aov.HdrBeauty)), so froxel fog survives the
                // tonemap and HDR capture is no longer gated off under froxel.
            // S12.3/S12.4 (#652) — SSAO + edge ink key on the relief normal + depth
            // G-buffer (always allocated on any capture; the GPU kernel emits it, so it
            // doesn't force the CPU trace). Capture whenever either is active, even if
            // the HDR gate is off (geometry needs no headroom / froxel-free beauty).
            bool wantGeom = false;
            if (req.FractalParameters is { Relief2DEnabled: true, Relief2DRaymarch: true })
            {
                var geomFx = req.FractalParameters.Lighting;
                // S12.5 (#652) — relief stereo (depth-parallax SBS) reads the same depth
                // G-buffer, so arm the geom capture when stereo is wanted too.
                wantGeom = ReliefScreenSpacePost.WantsGeom(in geomFx)
                    || ReliefScreenSpacePost.WantsStereo(in geomFx);
            }
            var hdrAov = (wantHdr || wantGeom)
                ? new FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.ReliefAovBuffers(
                    req.Width, req.Height, false, false, captureHdr: wantHdr)
                : null;

            // #1009 / #1011 — a 3D raymarcher publishes its depth for the Fake
            // stereo warp / the autostereogram.
            var depth3D = req.FractalParameters is { } dfp
                && FracturingFog.ViewState.FractalViewState.IsThreeD(req.FractalType)
                && FracturingFog.Rendering.Lighting.ScreenSpacePost.WantsDepthOutput(dfp.Lighting)
                ? new System.Runtime.CompilerServices.StrongBox<float[]?>()
                : null;
            // #1735 — the 3D math overlay needs the render's camera and depth (sample 0).
            var overlay3D = req.MathOverlay3D != null
                && FracturingFog.ViewState.FractalViewState.IsThreeD(req.FractalType)
                ? new Overlay3DCapture()
                : null;

            uint[] buffer = RenderComposedBuffer(req, token, out w, out h, hdrAov, depth3D, overlay3D);

            sw.Stop();

            // Brightness/Contrast/Gamma BGRA post-pass (both calculator paths).
            // Alpha is PRESERVED here (F10.3) so the interior-alpha composite below
            // still sees the authored coverage byte.
            ApplyBrightnessContrastGamma(buffer, w * h, req.Brightness, req.Contrast, req.Gamma);

            // S12 (#652) — relief STAGE-2 post chain, matching the live path
            // (FractalRenderHost): Tone Map + Exposure + Bloom (S12.1, over the captured
            // HDR beauty) + Lens (S12.2) + SSAO (S12.4) + Edge ink (S12.3, over the
            // normal+depth G-buffer). When any pass runs the HDR view-transform path is
            // dropped (it would overwrite these display-space passes) — the view
            // transform below then stacks on the 8-bit buffer.
            bool reliefStage2Applied = false;
            if (req.FractalParameters is { Relief2DEnabled: true, Relief2DRaymarch: true })
            {
                var reliefFx = req.FractalParameters.Lighting;
                reliefStage2Applied = ReliefScreenSpacePost.ApplyStage2(buffer, hdrAov, w, h, in reliefFx);
            }

            // S2 (#389/#396) — output-stage view transform (tonemap), layered on the
            // b/c/gamma post-pass exactly as the live path does, so a poster matches
            // the on-screen frame. None = no-op (byte-identical). When the relief HDR
            // beauty was captured (wantHdr above), tonemap the true-linear intermediate
            // (headroom recovered); else the plain 8-bit path. A buffer with no HDR
            // sample decodes identically to the 8-bit path (FromHdrByteScale contract),
            // so the HDR branch never regresses a non-relief pixel.
            // When a linear composite runs below the interior backdrop is folded in
            // there (in linear light) and the trailing 8-bit composite is skipped.
            bool linearComposited = false;
            if (req.ViewTransform != ViewTransform.None)
            {
                if (!reliefStage2Applied && hdrAov?.HdrBeauty != null && hdrAov.HdrBeauty.Length == (long)w * h * 3)
                    buffer = LinearFloatImage
                        .FromHdrByteScale(hdrAov.HdrBeauty, buffer, w, h)
                        .ApplyViewTransform(req.ViewTransform, req.ViewExposureEv)
                        .ToBgra();
                else
                {
                    // S2 (#396) — FULL-FLOAT 2D composite. Decode the graded buffer to
                    // a linear-light image, composite the interior backdrop IN LINEAR
                    // (so the backdrop is tonemapped with the fractal, not injected
                    // untonemapped after), then apply the view transform on the whole
                    // composited image. Opaque / no-backdrop frames leave the image
                    // untouched, so this reduces to FromBgra → transform → ToBgra,
                    // byte-identical to the old 8-bit ViewTransformOps.Apply (parity
                    // anchor), and the 8-bit composite below still runs as a no-op.
                    var img = LinearFloatImage.FromBgra(buffer, w, h);
                    linearComposited = FracturingFog.Rendering.Interior2DBackgroundCompositor.CompositeLinear(
                        img, buffer, req.FractalParameters,
                        req.ColorMap?.InSetColor ?? 0xFF000000u, alphaPreview: false);
                    buffer = img
                        .ApplyViewTransform(req.ViewTransform, req.ViewExposureEv)
                        .ToBgra();
                }
            }

            // Interior-alpha composite — the SAME shared helper the live path
            // (FractalRenderHost.UploadProcessedBuffer) calls, so a poster/wallpaper
            // matches the on-screen window pixel-for-pixel. The D3D present ignores
            // the alpha channel, so authored translucency (interior alpha + per-stop
            // exterior alpha) only shows once composited over the chosen
            // Interior2DBackground; without it the offscreen render wrote a straight-
            // alpha PNG that washed out over a viewer's white background. In-place:
            // the b/c/gamma pass above preserved the coverage byte, so the same buffer
            // supplies both RGB and coverage. Transparent mode keeps straight alpha.
            // Skipped when the full-float path above already composited in linear.
            if (!linearComposited)
                FracturingFog.Rendering.Interior2DBackgroundCompositor.Composite(
                    buffer, buffer, w, h, req.FractalParameters,
                    req.ColorMap?.InSetColor ?? 0xFF000000u,
                    alphaPreview: false, srcAlreadyProcessed: false);

            // #1488 — coprime moiré, the same layer and choke point as the live path.
            if (req.FractalParameters != null)
            {
                var moireFx = req.FractalParameters.Lighting;
                FracturingFog.Rendering.CoprimeMoire.Apply(buffer, w, h, in moireFx,
                    req.CenterX, req.CenterY, req.Zoom);   // #1633 view for the anchor
            }

            // S12.5 (#652) — relief STEREO (depth-parallax side-by-side), matching the
            // live path (FractalRenderHost). Runs LAST, on the fully composited display
            // buffer, and doubles the poster dims (Full-SBS) or keeps them (Half-SBS).
            if (req.FractalParameters is { Relief2DEnabled: true, Relief2DRaymarch: true })
            {
                var stereoFx = req.FractalParameters.Lighting;
                var sbs = ReliefScreenSpacePost.ApplyStereo(buffer, hdrAov, w, h, in stereoFx,
                    out int stereoW, out int stereoH);
                if (sbs != null) { buffer = sbs; w = stereoW; h = stereoH; }
            }
            // #1009 / #1011 — depth-driven stereo on a 3D raymarcher (Fake
            // side-by-side warp or autostereogram), matching the live path
            // (FractalRenderHost.UploadProcessedBuffer): last, on the finished
            // display buffer, over the depth the calculator published.
            if (depth3D?.Value is { } d3 && d3.Length == w * h && req.FractalParameters is { } sfp)
            {
                var stereoFx = sfp.Lighting;
                var stereo = FracturingFog.Rendering.Lighting.ScreenSpacePost.ApplyDepthStereo(
                    buffer, d3, w, h, in stereoFx, out int stereoW, out int stereoH);
                if (stereo != null) { buffer = stereo; w = stereoW; h = stereoH; }
            }

            // #1735 — the 3D math overlay, last, on the finished display buffer, as the live host
            // draws it (FractalRenderHost, after the post chain). A stereo side-by-side frame is
            // wider than the camera's and is not drawn on, as live.
            ApplyMathOverlay3D(req, overlay3D, buffer, w, h);

            elapsedMs = sw.ElapsedMilliseconds;
            return buffer;
        }

        // #2265 / #2235 — the trust mask and the run report of the sample just calculated, for the request that asked for one.
        private static void CaptureTrust(PosterRequest req, object calc, int w, int h)
        {
            if (req.RunCapture is { } run)
            {
                run.Report = RunReportBuilder.Of(calc, req, w, h);
                run.Outcomes = (int[]?)BasinFieldPass.OutcomesOf(calc, req.FractalType, req.FractalParameters ?? new FractalParameters())?.Outcomes.Clone();
                run.View = req with { Width = w, Height = h };
            }
            if (req.TrustCapture is not { } c) return;
            var p = req.FractalParameters ?? new FractalParameters();
            c.Mask = p.Relief2DEnabled && p.Relief2DRaymarch
                ? TrustMask.Nothing(w, h, "Relief 3D draws the view in perspective, so its pixels are not the calculated ones")
                : TrustMask.Of(calc, w, h, req.FractalType, p, c.Settings);
        }

        /// <summary>#1735 — the camera and depth of a 3D render's first (unjittered) sample.</summary>
        public sealed class Overlay3DCapture
        {
            public FracturingFog.Rendering.Raymarch3DCamera? Camera;
            public float[]? Depth;
        }

        /// <summary>#1735 / #1746 — ask a 3D raymarcher for its depth (the image is unchanged).</summary>
        public static void RequestOverlayDepth(IFractalCalculator? alt)
        {
            if (alt is IDepthAovSource d) d.DepthRequested = true;
        }

        /// <summary>#1735 / #1746 — keep <paramref name="alt"/>'s camera and a copy of its depth.
        /// Call after its first, unjittered Calculate. A calculator without a camera clears it.</summary>
        public static void CaptureOverlay3D(IFractalCalculator? alt, Overlay3DCapture cap)
        {
            if (alt is FracturingFog.Rendering.IRaymarch3DCameraSource { LastCamera: { } cam })
            {
                cap.Camera = cam;
                cap.Depth = alt is IDepthAovSource { DepthBuffer: { } d } && d.Length >= cam.Width * cam.Height
                    ? (float[])d.Clone() : null;
            }
            else { cap.Camera = null; cap.Depth = null; }
        }

        /// <summary>#1735 — draw <see cref="PosterRequest.MathOverlay3D"/> on <paramref name="buffer"/>
        /// with the captured camera and depth (pinned), and record the outcome.</summary>
        public static void ApplyMathOverlay3D(PosterRequest req, Overlay3DCapture? cap, uint[] buffer, int w, int h)
        {
            if (req.MathOverlay3D is not { } spec) return;
            var report = req.MathOverlay3DReport;
            string? why = null;
            if (!FracturingFog.ViewState.FractalViewState.IsThreeD(req.FractalType) || req.FractalParameters == null)
                why = $"{req.FractalType} is not a 3D fractal type";
            else if (cap?.Camera is not { } cam)
                why = $"{req.FractalType} published no camera (true stereo, or no raymarch camera)";
            else if (cam.Width != w || cam.Height != h)
                why = "the frame is a stereo side-by-side pair";
            else
            {
                FracturingFog.Rendering.MathOverlay3DRenderer.Draw(buffer, cam, cap.Depth, req.FractalType,
                    req.FractalParameters, spec, pinned: true);
                if (report != null) { report.Drawn = true; report.NoDepth = cap.Depth == null; }
                return;
            }
            if (report != null) report.Reason = why;
        }

        /// <summary>#1283: <paramref name="req"/> with its image flattened over
        /// <paramref name="rgb"/> (null = unchanged): the see-through pixels and, with Fit with
        /// bars, the bars. The request's own parameters are not touched.</summary>
        public static PosterRequest Flattened(PosterRequest req, uint? rgb)
        {
            if (rgb is not { } c) return req;
            var fp = (req.FractalParameters ?? new FractalParameters()).Clone();
            FracturingFog.Rendering.Interior2DBackgroundCompositor.FlattenOver(fp, c);
            return req with
            {
                FractalParameters = fp,
                SurroundColor = FracturingFog.Rendering.Interior2DBackgroundCompositor.Over(req.SurroundColor, c),
            };
        }

        /// <summary>#610 — centre a <paramref name="sw"/>×<paramref name="sh"/> source
        /// buffer in a fresh <paramref name="dw"/>×<paramref name="dh"/> canvas, filling
        /// the surround with <paramref name="fill"/> (ARGB). Used to letterbox a
        /// cross-aspect poster/wallpaper: the fractal keeps the on-screen framing and
        /// the extra output area becomes solid bars instead of revealing more fractal.</summary>
        public static uint[] PadCentred(uint[] src, int sw, int sh, int dw, int dh, uint fill)
        {
            var dst = new uint[dw * dh];
            if (fill != 0) { for (int i = 0; i < dst.Length; i++) dst[i] = fill; }
            int cw = Math.Min(sw, dw);
            int ch = Math.Min(sh, dh);
            int ox = Math.Max(0, (dw - sw) / 2);
            int oy = Math.Max(0, (dh - sh) / 2);
            for (int y = 0; y < ch; y++)
                Array.Copy(src, y * sw, dst, (oy + y) * dw + ox, cw);
            return dst;
        }

        /// <summary>#610 — the Zoom multiplier that makes a poster/wallpaper of
        /// <paramref name="ow"/>×<paramref name="oh"/> CONTAIN the whole on-screen
        /// (<paramref name="sw"/>×<paramref name="sh"/>) complex view. Because the
        /// calculator maps by the longest axis (<c>3.5/max(W,H)/Zoom</c>), the factor
        /// preserves the on-screen span on the limiting axis and reveals more fractal
        /// on the other. Returns 1.0 (byte-identical) when the aspects match or any
        /// dimension is non-positive.</summary>
        public static double ViewZoomFactor(int sw, int sh, int ow, int oh)
            => PosterFraming.ViewZoomFactor(sw, sh, ow, oh);   // #2085 — shared with the UI + batch

        /// <summary>#610 — the largest rect inside <paramref name="ow"/>×<paramref name="oh"/>
        /// whose aspect matches the on-screen <paramref name="sw"/>×<paramref name="sh"/>
        /// window (the letterbox inner rect). One axis equals the output; the other is
        /// reduced, and the difference becomes the surround bars.</summary>
        public static (int W, int H) LetterboxInner(int sw, int sh, int ow, int oh)
            => PosterFraming.LetterboxInner(sw, sh, ow, oh);

        /// <summary>#610 / #2085 — reconcile a request with a screen of
        /// <paramref name="sw"/>×<paramref name="sh"/> it was framed on. View rescales
        /// Zoom so the whole screen view stays inside the output; Letterbox renders that
        /// view into an inner rect and pads the bars with the theme's out-of-bounds
        /// colour (#615); Aspect returns the request unchanged (byte-identical). The
        /// interactive export (FractalRenderHost.CreatePosterRequest) and the batch
        /// (--fit / --fit-frame) both come through here. Past double (#1860) the log
        /// zoom carries the factor as a shift.</summary>
        public static PosterRequest WithFraming(PosterRequest req, int sw, int sh, PosterAspectMode mode)
        {
            if (mode == PosterAspectMode.Aspect || sw <= 0 || sh <= 0) return req;
            int lbW = 0, lbH = 0;
            double f;
            if (mode == PosterAspectMode.View)
                f = PosterFraming.ViewZoomFactor(sw, sh, req.Width, req.Height);
            else
            {
                (lbW, lbH) = PosterFraming.LetterboxInner(sw, sh, req.Width, req.Height);
                f = PosterFraming.ViewZoomFactor(sw, sh, lbW, lbH);
            }
            double zl = double.IsNaN(req.ZoomLog10) ? double.NaN : req.ZoomLog10 + Math.Log10(f);
            double z = double.IsNaN(zl) ? req.Zoom * f : FracturingFog.ViewState.ZoomLog.FromLog10(zl);
            uint surround = req.ColorMap?.OutOfBoundsColor ?? req.ColorMap?.InSetColor ?? 0xFF000000u;
            return req with
            {
                Zoom = z,
                ZoomLog10 = zl,
                LetterboxInnerW = lbW,
                LetterboxInnerH = lbH,
                SurroundColor = mode == PosterAspectMode.Letterbox ? surround : req.SurroundColor,
            };
        }

        /// <summary>Render the composed scene buffer — calculator colour + #102
        /// heightfield relief — but WITHOUT the output post-pipeline (brightness /
        /// contrast / gamma, S2 view transform, interior-alpha composite). This is
        /// the raw pass the AOV export orchestrator captures per <c>DebugAov</c>
        /// (roadmap S1, #389): grading + tonemap would corrupt data AOVs (normals /
        /// depth), so they are applied only on the file path above.</summary>
        internal static uint[] RenderComposedBuffer(PosterRequest req, CancellationToken token, out int w, out int h,
            FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.ReliefAovBuffers? aovCapture = null,
            System.Runtime.CompilerServices.StrongBox<float[]?>? depthCapture = null,
            Overlay3DCapture? overlay3D = null)
        {
            uint[] buffer;

            // F11 deband — the colour pipeline reads dither state from process-global
            // GradientColorMap statics, so set them from this request for the render
            // and restore afterwards. Explicit here (not inherited from ambient global)
            // so a headless / batch / server render debands deterministically instead
            // of depending on whatever the last interactive frame happened to leave set.
            bool prevDither = GradientColorMap.DitherEnabled;
            float prevDitherStrength = GradientColorMap.DitherStrength;
            GradientColorMap.DitherEnabled = req.BandDither;
            GradientColorMap.DitherStrength = Math.Clamp(req.BandDitherStrength, 0, 100) / 100f;
            using var warpHeld = PaletteWarp.Hold();   // #523 — one phase for the whole picture
            try
            {

            // #656 — resolve an aspect-correct relief field ONCE (the caller snapshot
            // when its aspect matches the output, else a field recomputed at the output
            // aspect); shared by the alt and Mandelbrot relief calls below. null → the
            // relief path uses the height source's own (output-dims) SmoothBuffer.
            float[]? reliefField = ResolveReliefField(req, req.Width, req.Height, token, out int reliefFw, out int reliefFh);

            IFractalCalculator? alt = BuildCaptureCalculator(req);
            // #2199 — a cluster sub-rect tile of a family with its own geometry: render the tile's
            // pixels of the whole frame, or refuse (never a tile that differs from the frame).
            if (alt != null && req.ImageWidth > 0 && req.ImageHeight > 0)
            {
                if (alt is FracturingFog.Rendering.ISubRectRender sr)
                    sr.Frame = new FracturingFog.Rendering.SubRectFrame(req.ImageWidth, req.ImageHeight, req.SubRectOffsetX, req.SubRectOffsetY);
                if (SubRectTiling.Refusal(req, alt) is { } why)
                    throw new InvalidOperationException($"cluster sub-rect tile refused: {why}");
            }
            // #1735 — the 3D math overlay asks the raymarcher for its depth (image unchanged).
            if (overlay3D != null) RequestOverlayDepth(alt);
            // #1012 — True stereo on a 3D raymarcher: both eye renders; the composed
            // buffer is the side-by-side pair and the post-pipeline (grade / view
            // transform / interior composite, all per-pixel) runs on it at its size.
            if (alt is IStereoEyeCamera
                && FracturingFog.ViewState.FractalViewState.IsThreeD(req.FractalType)
                && req.FractalParameters is { } tsp
                && FracturingFog.Rendering.Lighting.StereoRender.WantsTrueStereo(true, tsp.Lighting))
            {
                var tfx = tsp.Lighting;
                var pair = FracturingFog.Rendering.Lighting.StereoRender.RenderTrueStereo(alt, in tfx, token);
                token.ThrowIfCancellationRequested();
                if (pair != null)
                {
                    (w, h) = FracturingFog.Rendering.Lighting.StereoRender.OutputDims(alt.Width, alt.Height, tfx.StereoLayout);
                    PaletteWarp.Turn(pair, w * h, req.ColorMap, req.FractalType, req.FractalParameters);   // #523
                    return pair;
                }
            }
            if (alt != null)
            {
                alt.Calculate(token);
                token.ThrowIfCancellationRequested();
                // #1735 — the overlay's camera and depth: this first, unjittered sample is the
                // view's own camera (the AA samples below pan it by sub-pixel offsets).
                if (overlay3D != null) CaptureOverlay3D(alt, overlay3D);
                CaptureTrust(req, alt, alt.Width, alt.Height);   // #2265
                // #1344 — the quality preset's sub-pixel AA, as the live view runs it
                // (export and --batch used to skip it).
                // #1381 — adaptive contrast per sample, before the average.
                FracturingFog.Rendering.SupersampleStats altSs = default;
                if (alt.SupportsZoomPan && req.Quality != null)
                {
                    altSs = FracturingFog.Rendering.Supersampling.AccumulateAlt(alt, req.Quality.AaSamples, token, req.HistogramEq);
                    token.ThrowIfCancellationRequested();
                }
                // #1009 — hand the 3D raymarcher's published depth to the caller
                // (Fake stereo). Null for every other family.
                if (depthCapture != null)
                    depthCapture.Value = (alt as IDepthAovSource)?.DepthBuffer;
                // Adaptive HE — #145: escape-time alt calculators (Julia,
                // BurningShip, Tricorn, Multibrot, Phoenix, Magnet1/2, Glynn,
                // Spider) equalize through the shared core just like Mandelbrot.
                // Non-escape-time families don't implement the capability and
                // fall through unchanged.
                FracturingFog.Rendering.Supersampling.FinishHistogramEq(alt, in altSs, req.HistogramEq);
                buffer = alt.ColorBuffer;
                w = alt.Width;
                h = alt.Height;
                PaletteWarp.Turn(buffer, w * h, req.ColorMap, req.FractalType, req.FractalParameters);   // #523 — before relief lights the colours
                // #102 heightfield relief for non-Mandelbrot families. The
                // escape-time alt calculators (Julia, BurningShip, Tricorn,
                // Multibrot, Phoenix, Magnet, Glynn, Spider, Newton, …) expose
                // the same SmoothBuffer height field as Mandelbrot, so a poster
                // of a Relief 3D scene must apply relief here too — otherwise it
                // silently falls back to the flat 2D themed colour. No-op when
                // relief is off or the calc exposes no field.
                buffer = ApplyReliefIfEnabled(buffer, alt as IHeightFieldSource, w, h, req.FractalParameters, alt?.ColorMap, aovCapture, req.FroxelHistory, reliefField, reliefFw, reliefFh, req.PreviousCamera, req.SvgfHistory,
                    req.FractalParameters is { } rfp && FracturingFog.Rendering.FractalRenderHost.ReliefFieldTracksWindow(req.FractalType, rfp),
                    req.QrReliefState);
            }
            else
            {
                // Mandelbrot path — preserve the full octuple-precision centre
                // (DD/QD/OD limbs as supplied; unused limbs stay 0).
                var calc = new MandelbrotCalculator(req.Width, req.Height)
                {
                    CenterX = req.CenterX,
                    CenterXLo = req.CenterXLo,
                    CenterX2 = req.CenterX2,
                    CenterX3 = req.CenterX3,
                    CenterX4 = req.CenterX4,
                    CenterX5 = req.CenterX5,
                    CenterX6 = req.CenterX6,
                    CenterX7 = req.CenterX7,
                    CenterY = req.CenterY,
                    CenterYLo = req.CenterYLo,
                    CenterY2 = req.CenterY2,
                    CenterY3 = req.CenterY3,
                    CenterY4 = req.CenterY4,
                    CenterY5 = req.CenterY5,
                    CenterY6 = req.CenterY6,
                    CenterY7 = req.CenterY7,
                    Zoom = req.Zoom,
                    CenterExact = req.CenterExact,   // #1840
                    MaxIterations = req.MaxIterations,
                    ColorMap = CategoryThemes.With(req.ColorMap, req.FractalParameters),   // #2267
                    Quality = req.Quality,
                    // #384: honor the global interior-alpha knob on export. The
                    // live path sets _calculator.InteriorAlpha; PosterRenderer
                    // dropped it, so image/poster export ignored the slider for
                    // every type (interiors rendered opaque even when the window
                    // showed them translucent). Theme InSetColor.A already worked
                    // — it is baked into the buffer at the in-set write.
                    // NB: no ?. — PosterRequest.FractalParameters is non-nullable
                    // (= new()); a null-conditional here poisons the flow state
                    // and trips CS8604 at the ApplyReliefIfEnabled call below.
                    InteriorAlpha = req.FractalParameters.InteriorAlpha,
                    BlaTolerance = req.FractalParameters.BlaTolerance,   // #1275
                    SolidRegionSkip = req.FractalParameters.SolidRegionSkip,   // #1343
                    SolidRegionAuto = req.FractalParameters.SolidRegionAuto,   // #1394
                    LaMode = req.FractalParameters.DeepLa,                     // #1629
                    // D-6b — sub-rect + seeded orbit for cluster tile workers.
                    // All four properties default to 0 (= legacy full-image render);
                    // any non-zero value engages the sub-rect dc geometry.
                    ImageWidth     = req.ImageWidth,
                    ImageHeight    = req.ImageHeight,
                    SubRectOffsetX = req.SubRectOffsetX,
                    SubRectOffsetY = req.SubRectOffsetY,
                };
                calc.SetDepth(req.CenterExact, req.DepthZoomLog10);   // #1860: and the log zoom
                FracturingFog.Rendering.HeadlessGpu.Attach(calc);   // #1611 — batch on the GPU
                if (req.SeededOrbit != null)
                {
                    // Pre-fill the calculator's ref-orbit cache so its
                    // internal ComputeReferenceOrbit hits the centre-cache
                    // short-circuit. Mismatched centre / insufficient cap
                    // is detected by the calculator and falls back to
                    // per-tile compute — no silent stale-orbit reuse.
                    calc.SeedReferenceOrbitDD(req.SeededOrbit);
                }
                else if (req.SeededOrbitQD != null)
                {
                    // D-6b2 — QD orbit path (zoom > 1e25).
                    calc.SeedReferenceOrbitQD(req.SeededOrbitQD);
                }
                else if (req.SeededOrbitOD != null)
                {
                    // D-6b2 — OD orbit path (zoom > 1e50).
                    calc.SeedReferenceOrbitOD(req.SeededOrbitOD);
                }
                else if (req.SeededOrbitAP != null)
                {
                    // #1884 — the BigFloat orbit past 1e110.
                    calc.SeedReferenceOrbitAP(req.SeededOrbitAP);
                }
                calc.Calculate(token);
                token.ThrowIfCancellationRequested();
                // SM-1 (#1267) — a default cap below the escape band renders solid.
                if (req.IterationRescue is { } rescueReport && req.ImageWidth == 0)
                {
                    int raised = FracturingFog.IterationRescue.TryRescue(calc, token, req.IterationRescuePartial);   // #1426
                    if (raised > 0) rescueReport.RaisedTo = raised;
                }
                token.ThrowIfCancellationRequested();
                CaptureTrust(req, calc, calc.Width, calc.Height);   // #2265 — after the rescue, before the AA
                // #1344 — the quality preset's sub-pixel AA (adaptive with
                // FractalParameters.AdaptiveAa), after the rescue as in the live view.
                // A cluster tile (sub-rect) masks from its own pixels only.
                // #1381 — adaptive contrast per sample, before the average.
                // #1380 — then the preset's temporal AA on a still (TemporalAa), the
                // samples the live view settles with.
                FracturingFog.Rendering.SupersampleStats ss = default;
                if (req.Quality != null)
                {
                    ss = FracturingFog.Rendering.Supersampling.AccumulateQuality(calc, req.Quality,
                        FracturingFog.Rendering.AdaptiveAa.From(req.FractalParameters), req.HistogramEq,
                        req.TemporalAa, token);
                    token.ThrowIfCancellationRequested();
                }
                // Adaptive HE — applied on the calculator so it recolours from the
                // iteration histogram before read (unless the AA pass already did).
                FracturingFog.Rendering.Supersampling.FinishHistogramEq(calc, in ss, req.HistogramEq);
                // #1448 — the flat view's 2D SSAO, after the AA and adaptive contrast as
                // live. The pass reads neighbours and sizes its radius from the frame, so
                // a cluster tile runs it only grown by its reach (#1815, TileSsaoHalo), in
                // the whole frame's geometry, which makes its pixels the whole frame's.
                if (req.ImageWidth == 0 || req.SsaoTileHalo)
                    FracturingFog.Rendering.Lighting.ScreenSpacePost.ApplySsao2D(calc, req.FractalParameters);
                buffer = calc.ColorBuffer;
                w = calc.Width;
                h = calc.Height;
                PaletteWarp.Turn(buffer, w * h, req.ColorMap, req.FractalType, req.FractalParameters);   // #523

                // #102 heightfield relief — modulate the flat themed colour with
                // real raised 3D relief so a poster / wallpaper matches the
                // on-screen Relief 3D frame (UploadProcessedBuffer does the same
                // for the interactive path). The non-Mandelbrot alt families are
                // handled by the same call in the alt branch above. Field ==
                // output dims here: a poster is already high-res, so the
                // display-size undersampling the hi-res field works around does
                // not apply — BUT the dedicated hi-res relief field is a separate,
                // higher-quality field, not just a resolution bump, so a supplied
                // req.ReliefField (the interactive one) is preferred (#508).
                buffer = ApplyReliefIfEnabled(buffer, calc, w, h, req.FractalParameters, calc.ColorMap, aovCapture, req.FroxelHistory, reliefField, reliefFw, reliefFh, req.PreviousCamera, req.SvgfHistory,
                    req.FractalParameters is { } rfp && FracturingFog.Rendering.FractalRenderHost.ReliefFieldTracksWindow(req.FractalType, rfp),
                    req.QrReliefState);
            }

            }
            finally
            {
                GradientColorMap.DitherEnabled = prevDither;
                GradientColorMap.DitherStrength = prevDitherStrength;
            }

            return buffer;
        }

        // #1815 — the grown rect of a Mandelbrot tile whose flat 2D SSAO is on: the tile plus
        // ScreenSpacePost.SsaoReach on every side, clamped to the frame.
        private static bool TileSsaoHalo(PosterRequest req, out int x0, out int y0, out int w, out int h)
        {
            x0 = y0 = w = h = 0;
            if (req.SsaoTileHalo || req.ImageWidth <= 0 || req.ImageHeight <= 0
                || req.FractalType != FractalType.Mandelbrot || req.FractalParameters is not { } fp)
                return false;
            var fx = fp.Lighting;
            int m = FracturingFog.Rendering.Lighting.ScreenSpacePost.SsaoReach(in fx, Math.Min(req.ImageWidth, req.ImageHeight));
            if (m <= 0) return false;
            x0 = Math.Max(0, req.SubRectOffsetX - m);
            y0 = Math.Max(0, req.SubRectOffsetY - m);
            int x1 = Math.Min(req.ImageWidth, req.SubRectOffsetX + req.Width + m);
            int y1 = Math.Min(req.ImageHeight, req.SubRectOffsetY + req.Height + m);
            w = x1 - x0; h = y1 - y0;
            return true;
        }

        /// <summary>#1401 — the final display buffer (render + grade + tonemap +
        /// composite: everything the saved file gets except the watermark, QR and
        /// rotation), owned by the caller. The QR view search probes with it so a
        /// candidate is scored on what the export will actually look like.</summary>
        public static uint[] RenderDisplayPixels(PosterRequest req, CancellationToken token, out int w, out int h)
        {
            if (req == null) throw new ArgumentNullException(nameof(req));
            if (req.Width <= 0 || req.Height <= 0)
                throw new ArgumentException("Poster dimensions must be positive.", nameof(req));
            return (uint[])RenderDisplayBuffer(req, token, out w, out h, out _).Clone();
        }

        /// <summary>#2085 / #2223 — the Poster form's preview: the saved file's pixels
        /// without the watermark, QR and math overlay. It is the display buffer Save
        /// writes (so the grade, post-FX and a turned view's turn, #2223, are in it),
        /// turned 90° clockwise when <see cref="PosterRequest.Rotate"/> is set, as
        /// <see cref="WritePoster"/> turns the file; <paramref name="w"/> ×
        /// <paramref name="h"/> are the turned size.</summary>
        public static uint[] RenderPreviewPixels(PosterRequest req, CancellationToken token, out int w, out int h)
        {
            uint[] display = RenderDisplayPixels(req, token, out int dw, out int dh);
            if (!req.Rotate) { w = dw; h = dh; return display; }
            w = dh; h = dw;
            return RotatedClockwise(display, dw, dh);
        }

        /// <summary>A <paramref name="w"/>×<paramref name="h"/> picture turned 90 degrees clockwise (now
        /// <paramref name="h"/>×<paramref name="w"/>).</summary>
        public static uint[] RotatedClockwise(uint[] pixels, int w, int h)
        {
            var turned = new uint[pixels.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    turned[x * h + (h - 1 - y)] = pixels[y * w + x];
            return turned;
        }

        /// <summary>Render the composed scene buffer as a straight pixel array —
        /// calculator colour + relief, no output post-pipeline — cloned so the
        /// caller owns it (roadmap S1, #389; the AOV export orchestrator captures
        /// one of these per <c>DebugAov</c>).</summary>
        public static uint[] RenderToPixels(PosterRequest req, CancellationToken token, out int w, out int h)
        {
            if (req == null) throw new ArgumentNullException(nameof(req));
            if (req.Width <= 0 || req.Height <= 0)
                throw new ArgumentException("Poster dimensions must be positive.", nameof(req));
            return (uint[])RenderComposedBuffer(req, token, out w, out h).Clone();
        }

        /// <summary>Render the composed scene buffer AND fill <paramref name="aovCapture"/>
        /// (world-space float normal + world-units depth) from the SAME pass (roadmap
        /// S1/S7, #389). Supplying a non-null capture forces the relief CPU trace (the
        /// GPU kernel emits no AOVs), so the geometry planes are the render's own float
        /// data. Only meaningful on the oblique relief-raymarch path; a flat / non-
        /// raymarch render leaves the capture zero-filled.</summary>
        public static uint[] RenderToPixels(PosterRequest req, CancellationToken token,
            out int w, out int h,
            FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.ReliefAovBuffers? aovCapture)
        {
            if (req == null) throw new ArgumentNullException(nameof(req));
            if (req.Width <= 0 || req.Height <= 0)
                throw new ArgumentException("Poster dimensions must be positive.", nameof(req));
            return (uint[])RenderComposedBuffer(req, token, out w, out h, aovCapture).Clone();
        }

        /// <summary>Watermark + write the composed poster buffer to the request path.</summary>
        private static PosterResult WritePoster(PosterRequest req, uint[] buffer, int w, int h, long elapsedMs)
        {
            ApplyMathOverlay(req, buffer, w, h);
            if (req.Rotate)
            {
                // 90° clockwise: landscape (w×h) becomes portrait (h×w).
                var rotated = RotatedClockwise(buffer, w, h);
                int savedW = h, savedH = w;
                var preQr = req.KeepPreQrPixels ? (uint[])rotated.Clone() : null;
                var qr = ApplyQr(req, rotated, savedW, savedH);
                var fontColor = ImageExport.ComputeContrastColor(
                    Color.White, watermark: true, pixels: rotated, imgW: savedW, imgH: savedH);
                var wm = BuildPosterWatermark(req, fontColor, savedW, savedH);
                long encodeStart = System.Diagnostics.Stopwatch.GetTimestamp();
                ImageExport.SavePixelsToFile(
                    rotated, savedW, savedH, req.Path, req.Format,
                    wm, poster: true, dpi: req.Dpi, exrCompression: req.ExrCompression);
                long encodeMs = (long)System.Diagnostics.Stopwatch.GetElapsedTime(encodeStart).TotalMilliseconds;
                return new PosterResult(savedW, savedH, elapsedMs) { Qr = VerifyQr(req, qr, rotated, savedW, savedH), PreQrPixels = preQr, EncodeMs = encodeMs };
            }
            else
            {
                var preQr = req.KeepPreQrPixels ? (uint[])buffer.Clone() : null;
                var qr = ApplyQr(req, buffer, w, h);
                var fontColor = ImageExport.ComputeContrastColor(
                    Color.White, watermark: true, pixels: buffer, imgW: w, imgH: h);
                var wm = BuildPosterWatermark(req, fontColor, w, h);
                long encodeStart = System.Diagnostics.Stopwatch.GetTimestamp();
                ImageExport.SavePixelsToFile(
                    buffer, w, h, req.Path, req.Format,
                    wm, poster: true, dpi: req.Dpi, exrCompression: req.ExrCompression);
                long encodeMs = (long)System.Diagnostics.Stopwatch.GetElapsedTime(encodeStart).TotalMilliseconds;
                return new PosterResult(w, h, elapsedMs) { Qr = VerifyQr(req, qr, buffer, w, h), PreQrPixels = preQr, EncodeMs = encodeMs };
            }
        }

        /// <summary>#1554 — the pinned math overlay, on the frame as rendered (unrotated).</summary>
        public static void ApplyMathOverlay(PosterRequest req, uint[] buffer, int w, int h)
        {
            if (req.MathOverlay is not { } mo) return;
            if (req.ViewTurnApplies) return;   // #2223 — it maps the plane onto a level frame
            var juliaC = req.FractalParameters?.EffectiveJuliaC ?? System.Numerics.Complex.Zero;
            FracturingFog.Rendering.MathOverlayRenderer.Draw(buffer, w, h, req.CenterX, req.CenterY, req.Zoom,
                req.FractalType, juliaC, mo, pinned: true);
        }

        // #1305 — the QR goes onto the final (rotated) display buffer so the
        // module grid is square in the saved file; the watermark is painted
        // after it, and the verify reads the saved file so both are accounted for.
        // #1409 — the Bevel style lights the blocks with the theme's 3D lights,
        // turned with the image when it is saved rotated.
        // #1410 — an extruded QR was built into the relief; only the screen-space
        // re-steer of the final buffer remains.
        private static FracturingFog.Imaging.Qr.QrApplyResult? ApplyQr(
            PosterRequest req, uint[] buffer, int w, int h)
        {
            if (req.Qr == null) return null;
            if (req.QrReliefState?.Plan is { Traced: true } plan && plan.W == w && plan.H == h)
                return plan.Resteer(buffer, w, h);
            return FracturingFog.Imaging.Qr.QrExport.Apply(buffer, w, h, req.Qr,
                req.Qr.Style == QrStyle.Bevel
                    ? FracturingFog.Imaging.Qr.QrBevelLighting.Resolve(req.Qr, req.ColorMap, req.Rotate)
                    : null);
        }

        private static FracturingFog.Imaging.Qr.QrExportReport? VerifyQr(PosterRequest req,
            FracturingFog.Imaging.Qr.QrApplyResult? q, uint[] buffer, int w, int h)
        {
            if (q == null || req.Qr == null) return null;
            var verify = req.Qr.Verify
                ? FracturingFog.Imaging.Qr.QrExport.VerifySaved(req.Path, req.Qr, q.Layout, buffer, w, h)
                : null;
            return new FracturingFog.Imaging.Qr.QrExportReport(q.Code, q.Layout, verify) { Shape = q.Shape };
        }

        // #102 — apply heightfield relief to a freshly rendered colour buffer
        // (Mandelbrot or any escape-time alt family that exposes a height
        // field), matching FractalRenderHost.UploadProcessedBuffer so a poster /
        // wallpaper carries the same raised 3D relief as the screen. Returns the
        // input buffer unchanged when relief is off or the calc exposes no
        // height field. Field dims == output dims (poster is hi-res).
        private static uint[] ApplyReliefIfEnabled(
            uint[] buffer, IHeightFieldSource? heightSource, int w, int h, FractalParameters p,
            IColorMap? colorMap = null,
            FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.ReliefAovBuffers? aovCapture = null,
            FracturingFog.Rendering.Lighting.FroxelHistory? froxelHistory = null,
            float[]? hiResField = null, int hiResW = 0, int hiResH = 0,
            FracturingFog.Rendering.Lighting.ReliefMotionVector.CameraView? previousCamera = null,
            SvgfHistory? svgfHistory = null,
            bool displayResField = false,
            FracturingFog.Imaging.Qr.QrReliefState? qrState = null)
        {
            if (p == null || !p.Relief2DEnabled) return buffer;
            int n = w * h;
            if (n <= 0 || buffer.Length < n) return buffer;

            var dst = new uint[n];
            if (p.Relief2DRaymarch)
            {
                // #508 — prefer the interactive HI-RES relief field the on-screen
                // raymarch uses; the calculator's own SmoothBuffer (output-res) is a
                // COARSER field → a "flattened" poster. Fall back to SmoothBuffer when
                // no hi-res field was supplied (batch / no host). The field grid dims
                // (fw,fh) are decoupled from the output size — HeightDe samples by
                // normalised coords.
                float[]? field; int fw, fh;
                // S11 (#592) — the orbit-trap height source reads the calc's display-res
                // TrapBuffer, which the hi-res field does not carry, so a trap / blend
                // source uses the display-res smooth+trap field (hi-res trap is a
                // follow-up). Smooth still prefers the hi-res field for WYSIWYG.
                bool trapSource = p.Relief2DHeightSource is ReliefHeightSource.Trap or ReliefHeightSource.Blend;
                if (!trapSource && hiResField != null && hiResW > 2 && hiResH > 2
                    && hiResField.Length >= hiResW * hiResH)
                {
                    field = hiResField; fw = hiResW; fh = hiResH;
                }
                else
                {
                    var smooth = heightSource?.SmoothBuffer; fw = w; fh = h;
                    if (smooth == null || smooth.Length < fw * fh) return buffer;
                    // Trap = any ITrapFieldSource's TrapBuffer (Mandelbrot or User
                    // Equation / DSL; null for a non-trap source or a non-orbit theme →
                    // Build returns smooth unchanged). #592 / #726.
                    float[]? trap = trapSource ? (heightSource as ITrapFieldSource)?.TrapBuffer : null;
                    // #1029 / #1489 / #2282 — the other sources read the calculator's own fields.
                    field = FracturingFog.Rendering.Lighting.ReliefHeightField.For(
                        heightSource, smooth, trap, fw * fh, fw, fh, p);
                }

                // #185 (slice D) — bake the active theme ramp so the export's
                // volumetric in-scatter is palette-mapped identically to the screen.
                // No-op unless VolumePaletteStrength > 0. Runtime-only LUT.
                // #508 — bake onto a LOCAL copy and pass it to Render as an explicit
                // lighting override; never write it back onto the shared (live)
                // FractalParameters — a background-thread mutation of the live params
                // raced the render loop (the on-screen "flip" during a poster save).
                // #1410 — QR extruded into the relief: the steered composite becomes the
                // albedo, and the camera is kept high enough that blocks cannot hide
                // the modules behind them (on a copy; the request's params are shared).
                FracturingFog.Imaging.Qr.QrReliefPlan? qrPlan = null;
                if (qrState != null)
                {
                    qrPlan = FracturingFog.Imaging.Qr.QrReliefPlan.Prepare(buffer, w, h, qrState.Options);
                    var cp = p.Clone();
                    cp.Relief2DCameraElevationDeg = FracturingFog.Imaging.Qr.QrReliefPlan.CappedElevation(
                        cp.Relief2DCameraElevationDeg, qrState.Options);
                    p = cp;
                }

                var fx = p.Lighting;
                FracturingFog.Rendering.Lighting.VolumePaletteBaker.Bake(ref fx, colorMap);
                // S4 (#389) — capture the float normal/depth AOVs and denoise iff
                // the guided À-Trous pass is on. MakeCapture is null when off, so
                // this is byte-identical by default (Render keeps its GPU path).
                // S1/S7 (#389) — an EXTERNAL capture target (the AOV-EXR orchestrator
                // wanting the float normal/depth planes even with denoise off) wins;
                // it likewise forces the CPU trace so the planes are the render's own
                // float data. When neither denoise nor export asks, aov stays null and
                // the GPU fast path + byte-identical beauty are preserved.
                var aov = aovCapture ?? ReliefDenoisePass.MakeCapture(p, w, h);
                // #1620 — a headless render (--batch) raymarches on its own GPU device,
                // as the live host does (FractalRenderHost.EnsureReliefKernel); null in
                // the live shell, whose exports keep the CPU trace. The froxel kernel
                // attaches only alongside the GPU relief, as live.
                var reliefKernel = p.Relief2DGpuRaymarch ? FracturingFog.Rendering.HeadlessGpu.ReliefKernel : null;
                var froxelKernel = reliefKernel != null && p.Relief2DFroxelVolumetrics
                    ? FracturingFog.Rendering.HeadlessGpu.FroxelKernel : null;
                // S1 (#398) — vector motion blur needs the motion-vector AOV, which only
                // fills when a previous-frame camera is supplied. Ensure a Motion-capable
                // capture (only when no external capture target already owns the aov, so
                // an AOV-EXR export's clean geometry planes are never disturbed).
                bool wantMotionBlur = p.Relief2DMotionBlurStrength > 0.0 && previousCamera.HasValue;
                if (wantMotionBlur && aovCapture == null && (aov == null || aov.Motion == null))
                    aov = new FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.ReliefAovBuffers(
                        w, h, aov?.Components != null, true);
                // #1410 — the QR re-steer maps pixels back to modules through the depth AOV.
                if (qrPlan != null && aov == null)
                    aov = new FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.ReliefAovBuffers(w, h);
                FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.Render(
                    buffer, field, w, h, fw, fh, p, dst, out _, reliefKernel, aov, froxelKernel, froxelHistory, fx, previousCamera,
                    // #1255 — a family without a hi-res twin traces a display-res field.
                    displayResField: displayResField,
                    heightInjection: qrPlan == null ? null : qrPlan.Inject);
                if (qrPlan != null && aov != null)
                {
                    qrPlan.CaptureTrace(aov);
                    // #1410 — a tilted perspective camera can push the near edge of the
                    // quiet zone out of the frame, and a reader needs it. Zoom out by
                    // the measured overflow and trace again (twice at most).
                    for (int retry = 0; retry < 2 && qrPlan.Traced; retry++)
                    {
                        double fit = qrPlan.FrameFit(w, h);
                        if (fit >= 1.0) break;
                        var zp = p.Clone();
                        zp.Relief2DCameraZoom = Math.Clamp(p.Relief2DCameraZoom * fit, 0.2, 5.0);
                        if (zp.Relief2DCameraZoom >= p.Relief2DCameraZoom) break;
                        p = zp;
                        if (aov.HdrBeauty is { } hdr) Array.Fill(hdr, float.NaN);
                        FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.Render(
                            buffer, field, w, h, fw, fh, p, dst, out _, reliefKernel, aov, froxelKernel, froxelHistory, fx, previousCamera,
                            displayResField: displayResField, heightInjection: qrPlan.Inject);
                        qrPlan.CaptureTrace(aov);
                    }
                    if (qrPlan.Traced) qrState!.Plan = qrPlan;
                }
                // S4 (#402) — SVGF temporal denoise when a persistent history is supplied
                // and the temporal toggle is on; else the plain single-frame denoise. Both
                // are no-ops when the denoise is off, so this stays byte-identical by default.
                if (svgfHistory != null && ReliefDenoisePass.EnabledTemporal(p))
                    ReliefDenoisePass.ApplySvgf(dst, aov, w, h, p, svgfHistory);
                else
                    ReliefDenoisePass.Apply(dst, aov, w, h, p);
                if (wantMotionBlur && aov?.Motion != null)
                    dst = MotionBlurFromVectors.Apply(dst, aov.Motion, w, h,
                        p.Relief2DMotionBlurStrength, Math.Clamp(p.Relief2DMotionBlurSamples, 2, 64));
            }
            else
            {
                // Phase-1 hillshade (emboss) is screen-space: the field must match the
                // output grid, so it always starts from the calc's own buffers (the hi-res
                // field is a raymarch-only concern). #2282 — through the chosen height
                // source, as the live emboss does; the export used the smooth count for all.
                var field = heightSource?.SmoothBuffer;
                if (field == null || field.Length < n) return buffer;
                field = FracturingFog.Rendering.Lighting.ReliefHeightField.For(
                    heightSource, field, (heightSource as ITrapFieldSource)?.TrapBuffer, n, w, h, p);
                FracturingFog.Rendering.Lighting.HeightfieldRelief2D.Apply(
                    buffer, dst, field, w, h, p);
            }
            return dst;
        }

        /// <summary>#656 — resolve the relief height FIELD to raymarch for this output,
        /// guaranteeing the field and the (recomputed) albedo cover the SAME complex
        /// view at ANY aspect. The calculator maps the complex plane by pixel aspect
        /// (scale = 3.5/max(W,H)/Zoom), so a poster/wallpaper at a different aspect than
        /// the on-screen window covers a different complex rectangle. The caller's
        /// snapshot field (<see cref="PosterRequest.ReliefField"/>) is at the ON-SCREEN
        /// aspect; reusing it here stretches the field vs the albedo and desyncs colour
        /// from relief (the reported bug). Resolution:
        /// <list type="bullet">
        /// <item>Snapshot aspect ≈ output aspect → honour the snapshot (WYSIWYG poster at
        /// the on-screen aspect, e.g. the same-dims preview) — byte-identical to #508.</item>
        /// <item>Otherwise recompute an aspect-correct field at the OUTPUT aspect. At/above
        /// the field floor the albedo calc's own <c>SmoothBuffer</c> (output dims) already
        /// IS a hi-res, aspect-correct field, so return null to let
        /// <see cref="ApplyReliefIfEnabled"/> use the height source.</item>
        /// <item>Below the floor (small output), upsample a DEDICATED field calc at the
        /// output aspect so a small cross-aspect poster keeps the on-screen hi-res look.</item>
        /// </list>
        /// Returns the field to use (snapshot or freshly computed), or null to fall back
        /// to the height source's SmoothBuffer.</summary>
        public static float[]? ResolveReliefField(
            PosterRequest req, int w, int h, CancellationToken token, out int fw, out int fh)
        {
            fw = 0; fh = 0;
            var p = req.FractalParameters;
            if (p == null || !p.Relief2DEnabled || !p.Relief2DRaymarch) return null;
            if (w <= 2 || h <= 2) return null;

            double outAspect = (double)w / h;

            // Honour the caller snapshot only when its aspect matches the output.
            if (req.ReliefField is { } snap && req.ReliefFieldW > 2 && req.ReliefFieldH > 2
                && snap.Length >= (long)req.ReliefFieldW * req.ReliefFieldH)
            {
                double snapAspect = (double)req.ReliefFieldW / req.ReliefFieldH;
                if (Math.Abs(snapAspect - outAspect) <= 0.01 * outAspect)
                {
                    fw = req.ReliefFieldW; fh = req.ReliefFieldH;
                    return snap;
                }
            }

            // Aspect mismatch (or no snapshot). At/above the floor the output-dims
            // SmoothBuffer is already an aspect-correct hi-res field — except under
            // Real height with the canonical field (#1028), where a large output is
            // brought down to the floor too, so it shapes the terrain like any window.
            // Mirrors FractalRenderHost.TryCaptureHiResReliefField (short axis → floor,
            // long axis capped so a wide span doesn't blow the field render up).
            if (!FracturingFog.Rendering.FractalRenderHost.HiResReliefFieldDims(w, h, p, out int nfw, out int nfh))
                return null;
            if (!FracturingFog.Rendering.FractalRenderHost.SupportsHiResReliefField(req.FractalType))
                return null;
            // The trap / blend sources trace the display-res trap field (see
            // ApplyReliefIfEnabled), so a dedicated smooth field would go unused.
            if (p.Relief2DHeightSource is ReliefHeightSource.Trap or ReliefHeightSource.Blend) return null;

            var fieldSrc = BuildFieldCalculator(req, nfw, nfh, token);
            token.ThrowIfCancellationRequested();
            var sb = fieldSrc?.SmoothBuffer;
            if (sb == null || sb.Length < (long)nfw * nfh) return null;

            // #1029 — the Distance source is built from the field calc's own distance
            // estimate at this grid (the hi-res field is used as-is downstream). Smooth
            // returns the smooth buffer itself; trap / blend never take this field.
            // #1489 / #2282 — PrimeTerrace and Physical likewise, from the field calc's own fields.
            sb = FracturingFog.Rendering.Lighting.ReliefHeightField.For(fieldSrc, sb, null, nfw * nfh, nfw, nfh, p);

            // Copy — own the field independent of the transient field calc.
            var outF = new float[nfw * nfh];
            Array.Copy(sb, outF, outF.Length);
            fw = nfw; fh = nfh;
            return outF;
        }

        /// <summary>#656 — build a dedicated relief-FIELD calculator at an explicit grid
        /// (decoupled from the output size) matching the request's view + params. Its
        /// <c>SmoothBuffer</c> is the aspect-correct height field. Mandelbrot uses its own
        /// calculator twin (it is not an <see cref="IFractalCalculator"/>, only an
        /// <see cref="IHeightFieldSource"/>); every other supported family routes through
        /// <see cref="BuildCaptureCalculator(PosterRequest,int,int)"/>. The calculator is
        /// run here and returned as its height-field source, or null when the type has no
        /// supersamplable field.</summary>
        private static IHeightFieldSource? BuildFieldCalculator(PosterRequest req, int fw, int fh, CancellationToken token)
        {
            if (req.FractalType == FractalType.Mandelbrot)
            {
                var m = new MandelbrotCalculator(fw, fh)
                {
                    CenterX = req.CenterX, CenterXLo = req.CenterXLo, CenterX2 = req.CenterX2, CenterX3 = req.CenterX3,
                    CenterX4 = req.CenterX4, CenterX5 = req.CenterX5, CenterX6 = req.CenterX6, CenterX7 = req.CenterX7,
                    CenterY = req.CenterY, CenterYLo = req.CenterYLo, CenterY2 = req.CenterY2, CenterY3 = req.CenterY3,
                    CenterY4 = req.CenterY4, CenterY5 = req.CenterY5, CenterY6 = req.CenterY6, CenterY7 = req.CenterY7,
                    Zoom = req.Zoom,
                    CenterExact = req.CenterExact,   // #1840
                    MaxIterations = req.MaxIterations,
                    ColorMap = CategoryThemes.With(req.ColorMap, req.FractalParameters),   // #2267
                    Quality = req.Quality,
                    InteriorAlpha = req.FractalParameters.InteriorAlpha,
                    BlaTolerance = req.FractalParameters.BlaTolerance,   // #1275
                    SolidRegionSkip = req.FractalParameters.SolidRegionSkip,   // #1343
                    SolidRegionAuto = req.FractalParameters.SolidRegionAuto,   // #1394
                    LaMode = req.FractalParameters.DeepLa,                     // #1629
                };
                m.SetDepth(req.CenterExact, req.DepthZoomLog10);   // #1860
                FracturingFog.Rendering.HeadlessGpu.Attach(m);   // #1611
                m.Calculate(token);
                return m;
            }

            var alt = BuildCaptureCalculator(req, fw, fh);
            if (alt == null) return null;
            alt.Calculate(token);
            return alt as IHeightFieldSource;
        }

        // In-place brightness/contrast/gamma BGRA post-pass. Same math as
        // FractalRenderHost.UploadProcessedBuffer so poster output matches the
        // interactive image: contrast pivots around mid-grey (127.5), then
        // brightness offsets in 0..255 space, then the gamma LUT is applied last.
        private static void ApplyBrightnessContrastGamma(
            uint[] buf, int n, int brightness, int contrast, int gamma)
        {
            if (brightness == 0 && contrast == 0 && gamma == 0) return;
            float contrastFactor = 1f + contrast / 100f;
            float brightnessOffset255 = brightness / 100f * 255f;
            byte[]? gammaLut = gamma != 0 ? BuildGammaLut(gamma) : null;
            int len = Math.Min(n, buf.Length);
            for (int i = 0; i < len; i++)
            {
                uint p = buf[i];
                float r = (p >> 16) & 0xFF;
                float g = (p >> 8) & 0xFF;
                float b = p & 0xFF;
                r = (r - 127.5f) * contrastFactor + 127.5f + brightnessOffset255;
                g = (g - 127.5f) * contrastFactor + 127.5f + brightnessOffset255;
                b = (b - 127.5f) * contrastFactor + 127.5f + brightnessOffset255;
                byte R = (byte)Math.Clamp(r, 0f, 255f);
                byte G = (byte)Math.Clamp(g, 0f, 255f);
                byte B = (byte)Math.Clamp(b, 0f, 255f);
                if (gammaLut != null)
                {
                    R = gammaLut[R];
                    G = gammaLut[G];
                    B = gammaLut[B];
                }
                // F10.3 — preserve the source alpha byte (was forced 0xFF, which
                // clobbered per-stop coverage on any brightness/contrast export).
                // Opaque pixels keep 0xFF, so pre-F10 output is byte-identical.
                buf[i] = (p & 0xFF000000u) | ((uint)R << 16) | ((uint)G << 8) | B;
            }
        }

        // Builds the 256-entry byte gamma LUT for the live image gamma slider
        // (F6 part 2), matching FractalRenderHost.BuildGammaLut exactly: slider
        // maps to gamma = 2^(slider/100) and the LUT stores round(pow(v/255, 1/gamma) * 255).
        private static byte[] BuildGammaLut(int gammaSlider)
            => GammaLut(gammaSlider);

        /// <summary>#2290 — the live Gamma slider's byte LUT, shared with the batch's
        /// video and slideshow grade so every path grades alike.</summary>
        public static byte[] GammaLut(int gammaSlider)
        {
            double gammaValue = Math.Pow(2.0, gammaSlider / 100.0);
            double exp = 1.0 / gammaValue;
            var lut = new byte[256];
            for (int v = 0; v < 256; v++)
            {
                double outN = Math.Pow(v / 255.0, exp);
                int o = (int)(outN * 255.0 + 0.5);
                lut[v] = (byte)Math.Clamp(o, 0, 255);
            }
            return lut;
        }

        /// <summary>#1546 — the watermark field values of a request's picture, saved at w x h.</summary>
        public static WatermarkFields WatermarkFieldsOf(PosterRequest req, int w, int h)
            => WatermarkFields.Of(req.FractalType, req.RegionName, req.ThemeName,
                FracturingFog.ViewState.CoordNotation.FormatSingle(req.CenterX, req.CenterXLo, req.CenterX2, req.CenterX3,
                    req.CenterX4, req.CenterX5, req.CenterX6, req.CenterX7),
                FracturingFog.ViewState.CoordNotation.FormatSingle(req.CenterY, req.CenterYLo, req.CenterY2, req.CenterY3,
                    req.CenterY4, req.CenterY5, req.CenterY6, req.CenterY7),
                FracturingFog.ViewState.ZoomLog.Format(req.Zoom, req.ZoomLog10),
                req.IterationRescue is { RaisedTo: > 0 } r ? r.RaisedTo : req.MaxIterations, req.Quality?.Name, w, h);

        private static WatermarkRender? BuildPosterWatermark(PosterRequest req, Color fontColor, int w, int h)
        {
            // No top-line + no sub-line + no custom override = nothing to draw.
            if (req.CustomWatermark == null
                && string.IsNullOrEmpty(req.Watermark)
                && string.IsNullOrEmpty(req.SubText))
            {
                return null;
            }

            // The caller (FractalRenderHost.CreatePosterRequest) pre-composes
            // req.Watermark (= "Region - Theme") and req.SubText
            // (= "Program vX YYYY"), so those go in as the already-formatted
            // default rather than being re-derived from region/theme here.
            // Precedence itself belongs to WatermarkResolver — the shell has
            // already collapsed the chain into req.CustomWatermark, so a
            // non-null value is by construction the active choice.
            var wm = WatermarkResolver.Resolve(
                activeCustom: req.CustomWatermark,
                regionEmbedded: null,
                overrideRegionWatermark: req.CustomWatermark != null,
                useCustomWatermark: req.CustomWatermark != null,
                regionName: req.Watermark ?? string.Empty,
                themeName: string.Empty,
                programName: string.Empty,
                programVersion: string.Empty,
                defaultTextColor: new RgbDef(fontColor.R, fontColor.G, fontColor.B),
                fields: () => WatermarkFieldsOf(req, w, h));

            // Resolve composes its own program/version sub-line from the
            // program name/version it is handed; the poster path already has
            // the formatted string, so keep that one.
            return new WatermarkRender
            {
                TopText = wm.TopText,
                SubText = req.SubText ?? string.Empty,
                TextColor = wm.TextColor,
                HighlightColor = wm.HighlightColor,
                BackgroundColor = wm.BackgroundColor,
                Placement = wm.Placement,
                Justify = wm.Justify,
                IsCustom = wm.IsCustom,
            };
        }

        /// <summary>
        /// Build a fresh calculator at the request's resolution matching its
        /// fractal type + parameters. Returns null for Mandelbrot (the caller
        /// uses the MandelbrotCalculator branch to preserve QD-limb state).
        /// Mirrors the legacy MainForm.BuildAltCalculatorForCapture switch.
        /// </summary>
        public static IFractalCalculator? BuildCaptureCalculator(PosterRequest req)
            => BuildCaptureCalculator(req, req.Width, req.Height);

        /// <summary>As <see cref="BuildCaptureCalculator(PosterRequest)"/> but at an
        /// explicit grid size — used by the #656 aspect-correct relief-field recompute
        /// to build a dedicated FIELD calculator (its <c>SmoothBuffer</c>) at the
        /// output aspect, decoupled from the albedo/output resolution.</summary>
        public static IFractalCalculator? BuildCaptureCalculator(PosterRequest req, int w, int h)
        {
            FractalType type = req.FractalType;

            IFractalCalculator? c = type switch
            {
                FractalType.Mandelbrot       => null,
                FractalType.Julia            => new EscapeTimeCalculator(w, h),
                FractalType.BurningShip      => new EscapeTimeCalculator(w, h),
                FractalType.Tricorn          => new EscapeTimeCalculator(w, h),
                FractalType.Multibrot        => new EscapeTimeCalculator(w, h),
                FractalType.Phoenix          => new EscapeTimeCalculator(w, h),
                FractalType.Magnet1          => new EscapeTimeCalculator(w, h),
                FractalType.Magnet2          => new EscapeTimeCalculator(w, h),
                FractalType.Glynn            => new EscapeTimeCalculator(w, h),
                FractalType.Spider           => new EscapeTimeCalculator(w, h),
                FractalType.Logistic         => new LogisticCalculator(w, h),
                FractalType.Lyapunov         => new LyapunovCalculator(w, h),
                FractalType.SlitCascade      => new SlitCascadeCalculator(w, h),   // #1569
                FractalType.TalbotCarpet     => new TalbotCarpetCalculator(w, h),  // #1570
                FractalType.TranscendentalJulia => new TranscendentalJuliaCalculator(w, h),
                FractalType.Halley           => new HalleyCalculator(w, h),
                FractalType.Secant           => new SecantCalculator(w, h),
                FractalType.IFS              => new IFSCalculator(w, h),
                FractalType.LSystem          => new LSystemCalculator(w, h),
                FractalType.StrangeAttractor => new AttractorCalculator(w, h),
                FractalType.BuddhaBrot       => new BuddhabrotCalculator(w, h),
                FractalType.Nebulabrot       => new NebulabrotCalculator(w, h),
                FractalType.AntiBuddhabrot   => new AntiBuddhabrotCalculator(w, h),
                FractalType.AntiNebulabrot   => new AntiNebulabrotCalculator(w, h),
                FractalType.DualBuddhabrot   => new DualBuddhabrotCalculator(w, h),
                FractalType.Newton           => new NewtonCalculator(w, h),
                FractalType.Nova             => new NewtonCalculator(w, h),
                FractalType.UserEquation     => new UserEquationCalculator(w, h),
                FractalType.Mandelbulb       => new MandelbulbCalculator(w, h),
                FractalType.Mandelbox        => new MandelboxCalculator(w, h),
                FractalType.AmazingOctahedron => new AmazingOctahedronCalculator(w, h),   // #2229
                FractalType.Kifs             => new KifsCalculator(w, h),
                FractalType.QuaternionJulia  => new QuatJuliaCalculator(w, h),
                FractalType.QuaternionMandelbrot => new QuatMandelbrotCalculator(w, h),
                FractalType.Plasma           => new PlasmaCalculator(w, h),
                FractalType.AcidWarp         => new AcidWarpCalculator(w, h),
                FractalType.Apollonian       => new ApollonianCalculator(w, h),
                FractalType.IndrasPearls     => new IndrasPearlsCalculator(w, h),
                FractalType.ChaoticBilliard  => new ChaoticBilliardCalculator(w, h),
                FractalType.BilliardRays     => new BilliardRaysCalculator(w, h),
                FractalType.BlackHoleShadow  => new BlackHoleShadowCalculator(w, h),   // #1923
                FractalType.HenonHeilesBasins => new HenonHeilesCalculator(w, h),   // #1942
                FractalType.ThreeBodyBasins  => new ThreeBodyCalculator(w, h),   // #1943
                FractalType.MagnetisedBlackHole => new MagnetisedBlackHoleCalculator(w, h),   // #1944
                FractalType.SpinningBinaryBasins => new SpinningBinaryCalculator(w, h),   // #1945
                FractalType.MixmasterBasins => new MixmasterCalculator(w, h),   // #1946
                FractalType.BlackHoleRingOrbits => new BlackHoleRingCalculator(w, h),   // #1947
                FractalType.UserPotentialBasins => new UserPotentialCalculator(w, h),   // #1994
                FractalType.UserHamiltonianBasins => new UserHamiltonianCalculator(w, h),   // #1997
                FractalType.UserSystemBasins => new UserSystemCalculator(w, h),   // #2161
                FractalType.MicrolensingMap => new MicrolensingCalculator(w, h),   // #1948
                FractalType.CosmicWeb => new CosmicWebCalculator(w, h),   // #2021
                FractalType.UserSystemVolume => new UserSystemVolumeCalculator(w, h),   // #2167
                FractalType.MathPlane        => new MathPlaneCalculator(w, h),
                FractalType.MathPlane3D      => new MathPlane3DCalculator(w, h),   // #1713
                FractalType.PrecisionField   => new PrecisionFieldCalculator(w, h),
                FractalType.JulibrotPair  => new DualOrbitEscapeCalculator(w, h),
                FractalType.Kleinian         => new KleinianCalculator(w, h),
                FractalType.MirrorSpheres    => new MirrorSpheresCalculator(w, h),
                FractalType.BicomplexMandelbrot => new BicomplexMandelbrotCalculator(w, h),
                FractalType.Coquaternion => new CoquaternionMandelbrotCalculator(w, h),
                FractalType.Julibrot => new DualOrbitVolumeCalculator(w, h),
                FractalType.Dla              => new DlaCalculator(w, h),
                FractalType.Flame            => new FlameRenderer(w, h),
                FractalType.Sandbox          => new SandboxCalculator(w, h),
                FractalType.UserBulb         => new UserBulbCalculator(w, h),
                // #947 — previously missing: batch image / video silently fell
                // back to Mandelbrot for these. TearDrop is hand-rolled; the
                // Generated* family is CalcGen-emitted (CalculatorGen template).
                FractalType.RandomTile       => new RandomTileCalculator(w, h),
                FractalType.TearDrop         => new TearDropCalculator(w, h),
                FractalType.GeneratedMandelbrotZ2 => new FracturingFog.Calculators.Generated.MandelbrotZ2Calculator(w, h),
                FractalType.GeneratedMandelbrotZ3 => new FracturingFog.Calculators.Generated.MandelbrotZ3Calculator(w, h),
                FractalType.GeneratedMandelbrotZ4 => new FracturingFog.Calculators.Generated.MandelbrotZ4Calculator(w, h),
                FractalType.GeneratedMandelbrotZ5 => new FracturingFog.Calculators.Generated.MandelbrotZ5Calculator(w, h),
                FractalType.GeneratedTricorn      => new FracturingFog.Calculators.Generated.TricornCalculator(w, h),
                FractalType.GeneratedBurningShip  => new FracturingFog.Calculators.Generated.BurningShipCalculator(w, h),
                _                            => null
            };
            if (c == null) return null;

            c.CenterX = req.CenterX;
            c.CenterY = req.CenterY;
            // #1906 — the full centre (16 limbs, the exact centre) to every calculator that
            // takes it, instead of per-type limb copies (User Equation got none here).
            if (c is IDeepCentre deep)
                deep.SetDeepCentre(new DeepComplex(
                    new OD(req.CenterX, req.CenterXLo, req.CenterX2, req.CenterX3, req.CenterX4, req.CenterX5, req.CenterX6, req.CenterX7),
                    new OD(req.CenterY, req.CenterYLo, req.CenterY2, req.CenterY3, req.CenterY4, req.CenterY5, req.CenterY6, req.CenterY7)),
                    req.CenterExact);
            c.Zoom = req.Zoom;
            // #1921 — past double, the log zoom (Zoom saturates there).
            if (c is IDeepZoom dz && FracturingFog.ViewState.ZoomLog.BeyondDouble(req.DepthZoomLog10)) dz.SetZoomLog10(req.DepthZoomLog10);
            c.MaxIterations = req.MaxIterations;
            c.Quality = req.Quality;
            c.ColorMap = CategoryThemes.With(req.ColorMap, req.FractalParameters);   // #2267

            switch (c)
            {
                case EscapeTimeCalculator e:
                    e.FractalType = type;
                    e.FractalParameters = req.FractalParameters;
                    e.InteriorAlpha = req.FractalParameters?.InteriorAlpha ?? 255;  // #97
                    break;
                case IFSCalculator ifs:        ifs.FractalParameters = req.FractalParameters; break;
                case LSystemCalculator ls:     ls.FractalParameters = req.FractalParameters; break;
                case AttractorCalculator a:    a.FractalParameters = req.FractalParameters; break;
                case BuddhaFamilyCalculator b: b.FractalParameters = req.FractalParameters; break;
                case NewtonCalculator n:
                    n.FractalType = type;   // #1294 — Nova vs Newton
                    n.FractalParameters = req.FractalParameters;
                    n.InteriorAlpha = req.FractalParameters?.InteriorAlpha ?? 255;  // #830
                    break;
                case HalleyCalculator hc:
                    hc.FractalParameters = req.FractalParameters;
                    hc.InteriorAlpha = req.FractalParameters?.InteriorAlpha ?? 255;  // #830
                    break;
                case SecantCalculator sc:
                    sc.FractalParameters = req.FractalParameters;
                    sc.InteriorAlpha = req.FractalParameters?.InteriorAlpha ?? 255;  // #830
                    break;
                case UserEquationCalculator u:
                    u.FractalParameters = req.FractalParameters;
                    u.InteriorAlpha = req.FractalParameters?.InteriorAlpha ?? 255;  // #382
                    break;
                case MandelbulbCalculator m:   m.FractalParameters = req.FractalParameters; break;
                case MandelboxCalculator mb:   mb.FractalParameters = req.FractalParameters; break;
                case AmazingOctahedronCalculator ao: ao.FractalParameters = req.FractalParameters; break;   // #2229
                case KifsCalculator kf:        kf.FractalParameters = req.FractalParameters; break;
                case QuatJuliaCalculator qj:   qj.FractalParameters = req.FractalParameters; break;
                case QuatMandelbrotCalculator qm: qm.FractalParameters = req.FractalParameters; break;
                case PlasmaCalculator pl:      pl.FractalParameters = req.FractalParameters; break;
                case AcidWarpCalculator aw:    aw.FractalParameters = req.FractalParameters; break;
                case ApollonianCalculator ap:  ap.FractalParameters = req.FractalParameters; break;
                case IndrasPearlsCalculator ip: ip.FractalParameters = req.FractalParameters; break;
                case KleinianCalculator kl:    kl.FractalParameters = req.FractalParameters; break;
                case MirrorSpheresCalculator ms: ms.FractalParameters = req.FractalParameters; break;
                case BicomplexMandelbrotCalculator bc: bc.FractalParameters = req.FractalParameters; break;
                case CoquaternionMandelbrotCalculator cq: cq.FractalParameters = req.FractalParameters; break;
                case DualOrbitVolumeCalculator dv: dv.FractalParameters = req.FractalParameters; break;
                case DlaCalculator dl:         dl.FractalParameters = req.FractalParameters; break;
                case ChaoticBilliardCalculator cb: cb.FractalParameters = req.FractalParameters; break;
                case BilliardRaysCalculator br: br.FractalParameters = req.FractalParameters; break;
                case BlackHoleShadowCalculator bh: bh.FractalParameters = req.FractalParameters; break;   // #1923
                case HenonHeilesCalculator hh: hh.FractalParameters = req.FractalParameters; break;   // #1942
                case ThreeBodyCalculator tb: tb.FractalParameters = req.FractalParameters; break;   // #1943
                case MagnetisedBlackHoleCalculator mb: mb.FractalParameters = req.FractalParameters; break;   // #1944
                case SpinningBinaryCalculator sb: sb.FractalParameters = req.FractalParameters; break;   // #1945
                case MixmasterCalculator mx: mx.FractalParameters = req.FractalParameters; break;   // #1946
                case BlackHoleRingCalculator br: br.FractalParameters = req.FractalParameters; break;   // #1947
                case UserPotentialCalculator up: up.FractalParameters = req.FractalParameters; break;   // #1994
                case UserHamiltonianCalculator uh: uh.FractalParameters = req.FractalParameters; break;   // #1997
                case UserSystemCalculator us: us.FractalParameters = req.FractalParameters; break;   // #2161
                case UserSystemVolumeCalculator usv: usv.FractalParameters = req.FractalParameters; break;   // #2167
                case MicrolensingCalculator ml: ml.FractalParameters = req.FractalParameters; break;   // #1948
                case CosmicWebCalculator cw: cw.FractalParameters = req.FractalParameters; break;   // #2021
                case MathPlaneCalculator mp: mp.FractalParameters = req.FractalParameters; break;
                case MathPlane3DCalculator mp3: mp3.FractalParameters = req.FractalParameters; break;   // #1713
                case PrecisionFieldCalculator pf: pf.FractalParameters = req.FractalParameters; break;
                case DualOrbitEscapeCalculator du: du.FractalParameters = req.FractalParameters; break;
                case FlameRenderer fr:         fr.FractalParameters = req.FractalParameters; break;
                case SandboxCalculator sb:
                    sb.FractalParameters = req.FractalParameters;
                    sb.InteriorAlpha = req.FractalParameters?.InteriorAlpha ?? 255;  // #382
                    break;
                case UserBulbCalculator ub:    ub.FractalParameters = req.FractalParameters; break;
                case LyapunovCalculator lyp:   lyp.FractalParameters = req.FractalParameters; break;
                case SlitCascadeCalculator slc: slc.FractalParameters = req.FractalParameters; break;
                case TalbotCarpetCalculator tlc: tlc.FractalParameters = req.FractalParameters; break;
                case TranscendentalJuliaCalculator tj:
                    tj.FractalParameters = req.FractalParameters;
                    tj.InteriorAlpha = req.FractalParameters?.InteriorAlpha ?? 255;
                    break;
                case RandomTileCalculator rt:  rt.FractalParameters = req.FractalParameters; break;
                case TearDropCalculator td:
                    td.FractalParameters = req.FractalParameters;
                    td.InteriorAlpha = req.FractalParameters?.InteriorAlpha ?? 255;
                    break;
                // CalcGen family (CalculatorGen template — reads no FractalParameters): the
                // settings that apply to it (interior alpha, adaptive AA, solid regions,
                // #1811 / #1814; the centre comes through IDeepCentre above, #1906), and
                // the deep-zoom flags the interactive host sets (Z2–Z5 run
                // perturbation + BLA; the non-analytic Tricorn / BurningShip
                // do not).
                case FracturingFog.Calculators.Generated.MandelbrotZ2Calculator g:
                    g.Take(req.FractalParameters);
                    g.UsePerturbation = true; g.UseBla = true;
                    break;
                case FracturingFog.Calculators.Generated.MandelbrotZ3Calculator g:
                    g.Take(req.FractalParameters);
                    g.UsePerturbation = true; g.UseBla = true;
                    break;
                case FracturingFog.Calculators.Generated.MandelbrotZ4Calculator g:
                    g.Take(req.FractalParameters);
                    g.UsePerturbation = true; g.UseBla = true;
                    break;
                case FracturingFog.Calculators.Generated.MandelbrotZ5Calculator g:
                    g.Take(req.FractalParameters);
                    g.UsePerturbation = true; g.UseBla = true;
                    break;
                case FracturingFog.Calculators.Generated.IGeneratedCalculator g:
                    g.Take(req.FractalParameters);
                    break;
            }
            FracturingFog.Rendering.HeadlessGpu.Attach(c);   // #1611 — batch on the GPU
            // #2198 — a look-ahead frame renders as the live view plays it (live precision,
            // the host's GPU compute switch). The defaults leave every other caller as before.
            if (c is FracturingFog.Rendering.ILiveFrameCalculator lf && (req.LiveFrame || req.GpuComputeAllowed != null))
            {
                lf.LiveFrame = req.LiveFrame;
                lf.LivePrecision = req.LivePrecision;
                lf.GpuComputeAllowed = req.GpuComputeAllowed;
            }
            return c;
        }
    }
}
