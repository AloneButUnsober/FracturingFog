// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Render/IFractalRenderHost.cs
//
// Shell-neutral surface for the renderer + calculator orchestration that
// MainForm currently holds inline (TriggerCalculation, ApplyViewState,
// UploadProcessedBuffer, BlendOverlays, pan-stop debounce). The Avalonia
// shell talks to this interface, not to IFractalRenderer directly, so the
// 11-calculator factory + dispatcher stays in one place.
//
// Concrete impl lives in the main project (it depends on every
// FracturingFog.Calculators type and on the Vortice D3D11/D3D12 renderer
// implementations). The WinExe constructs the concrete and passes the
// IFractalRenderHost reference to UI.Avalonia VMs.

using System;
using FracturingFog.ViewState;

namespace FracturingFog.Render
{
    /// <summary>Per-frame info pushed up to the shell after every successful
    /// calculation.</summary>
    public readonly record struct RenderFrameInfo(
        double CenterX,
        double CenterY,
        double Zoom,
        int Iterations,
        long ElapsedMs,
        int Width,
        int Height,
        bool HighPrecisionActive,
        bool IterLocked,
        FractalType FractalType,
        string? PrecisionLabel = null,
        // Estimated deepest zoom (log₁₀) at which THIS centre still resolves
        // detail — set from the Mandelbrot reference orbit's δ-amplification.
        // +∞ = centre stays bounded (unbounded depth). The shell warns when the
        // live zoom exceeds it so a collapsed (flat) deep frame reads as a
        // location depth limit, not broken navigation. Other fractal paths
        // leave it +∞ (no notice).
        double MaxUsefulZoomLog10 = double.PositiveInfinity,
        // #1173-M — which way the frame went: on the GPU, or back to the CPU and
        // why. default = the GPU was not requested.
        GpuRoute GpuRoute = default,
        // #1836 — log10 of Zoom at any depth (Zoom saturates past double's range).
        // NaN = not given: read Zoom.
        double ZoomLog10 = double.NaN,
        // #1426 — the cap the iteration rescue raised this frame to (SM-1 #1267 for a
        // wholly in-set frame, #1426 for a partly short one at a formula cap); 0 = the
        // frame used the view's own cap. The Command builder's live seed emits it, so
        // batch renders the frame on screen.
        int IterationsRaised = 0,
        // #2272 — the calculator's own line (counts, a measured dimension, an error);
        // PrecisionLabel is the arithmetic only.
        string? Readout = null,
        bool ReadoutIsProblem = false,
        // #2272 — how far to trust the frame, or null for a type that cannot say.
        FrameTrust? Trust = null,
        // #2272 — a live frame in cheaper arithmetic: a final one follows when the view rests.
        bool Approximate = false,
        // #2272 — drawn by the render cluster (#2200).
        bool FromCluster = false);

    /// <summary>SM-3 (#1268) — progress of the anti-aliasing (TAA) refinement that
    /// keeps running after <see cref="IFractalRenderHost.FrameCompleted"/>.
    /// <paramref name="Sample"/> of <paramref name="Total"/> samples are in the
    /// image; <paramref name="Done"/> = refinement has settled (cap reached, or no
    /// further sample would change the image).</summary>
    public readonly record struct RefineProgressInfo(int Sample, int Total, bool Done);

    /// <summary>#2497: what a watermark is shown on in its editor.</summary>
    public enum WatermarkPreview
    {
        /// <summary>The live frame, as on the screen.</summary>
        Screen,
        /// <summary>A plain picture from dark to light.</summary>
        Sample,
        /// <summary>The live frame saved at 3840 x 2160.</summary>
        Saved,
    }

    /// <summary>
    /// Orchestrates the renderer + per-fractal-type calculators. The input
    /// controller calls <see cref="Trigger"/> / <see cref="TriggerFast"/>
    /// after every successful pan/zoom; the shell calls <see cref="Resize"/>
    /// when the render panel changes size; the host raises
    /// <see cref="FrameCompleted"/> after each calculation lands so the
    /// shell can update status / mini-map / mini-depth panels.
    /// </summary>
    public interface IFractalRenderHost : IDisposable
    {
        /// <summary>The shared view state this host reads. Same instance the
        /// input controller mutates.</summary>
        FractalViewState ViewState { get; }

        /// <summary>Push the current view state into the active calculator
        /// chain. Cheap; safe to call from the UI thread. Doesn't kick a
        /// calculation by itself — use <see cref="Trigger"/> for that.</summary>
        /// <param name="maxIters">0 = auto-derive from QualityPreset + zoom;
        /// positive value overrides the cap (used for the fast-pan path).</param>
        void ApplyView(int maxIters = 0);

        /// <summary>Cancel any in-flight calculation and schedule a fresh
        /// full-quality render on a background thread. Posts the result
        /// back to the renderer via the host's bound IFractalRenderer.</summary>
        void Trigger(bool progressive = false);

        /// <summary>#249 / #523 — Warp: show the view with its colours moved by
        /// <paramref name="turns"/> (wraps mod 1); the camera stays. A gradient theme turns its
        /// palette, a ColorGen theme that reads <c>warp</c> does what it says, any other turns its
        /// hue. Drawn from the finished frame where its buffers allow, else calculated again; a
        /// call while a frame is being calculated is taken up by a later one. Pass 0 to put the
        /// colours back.</summary>
        void SetLivePaletteRotation(float turns);

        /// <summary>Fire a capped-iter render for live-drag responsiveness.
        /// The shell's pan-stop debounce timer typically fires a follow-up
        /// <see cref="Trigger"/> once motion stops.</summary>
        void TriggerFast();

        /// <summary>Notify the host that the render panel resized. Discards
        /// the cached prev-frame buffer, resizes every calculator, then
        /// re-applies view state + triggers a render.</summary>
        void Resize(int width, int height);

        /// <summary>Render the most-recent frame again with current post-FX
        /// (brightness / contrast / adaptive / in-set / grid). No
        /// calculation — used by the slider live-tune path.</summary>
        void RepaintWithPostFx();

        /// <summary>#520 (part 3) — settle full detail: re-render the current relief
        /// raymarch at a tighter far-detail (distant filaments stay tall) without
        /// recomputing the fractal, and present it. Called by the UI when the view
        /// settles. No-op unless relief raymarch is on. <paramref name="farDetailBoost"/>
        /// only ever lowers the effective far-detail factor.</summary>
        void RenderReliefSettleUpgrade(double farDetailBoost);

        /// <summary>S3 click-to-focus (#400) — read the camera-to-surface distance the
        /// relief oblique raymarch would see at client pixel
        /// (<paramref name="clientX"/>,<paramref name="clientY"/>) on a render surface
        /// of (<paramref name="clientWidth"/>×<paramref name="clientHeight"/>), ready
        /// to drop into <c>Relief2DDofFocusDistance</c>. Read-only: maps the client
        /// point to a render pixel and traces the live relief field's depth AOV.
        /// Returns false (and 0) when the relief raymarch isn't active, no relief
        /// field is ready, the point is off-surface (sky), or the click is outside the
        /// frame — the caller then leaves the focus unchanged.</summary>
        bool TryPickReliefDofFocus(int clientX, int clientY, int clientWidth, int clientHeight,
                                   out double focusDistance);

        /// <summary>Re-apply the Adaptive histogram-equalization pass at the
        /// current strength using cached escape buffers, then re-upload. No
        /// recompute — used by the live Adaptive slider so it updates with
        /// the same latency as Brightness/Contrast.</summary>
        void RepaintWithAdaptive();

        /// <summary>
        /// Copy the currently-displayed BGRA frame (the last buffer uploaded to
        /// the renderer). Returns an empty array with zeroed dimensions when no
        /// frame has been presented yet. Used by the slideshow cross-fade as the
        /// outgoing image to blend from.
        /// </summary>
        uint[] SnapshotFrame(out int width, out int height);

        /// <summary>#2497: a picture (opaque BGRA) with <paramref name="def"/> on it, drawn by the code that draws the
        /// real one, no larger than <paramref name="maxWidth"/> x <paramref name="maxHeight"/>. Null when there is no
        /// frame yet (a sample needs none). May be called on a background thread.</summary>
        uint[]? RenderWatermarkPreview(FracturingFog.Models.WatermarkDef def, WatermarkPreview on, int maxWidth, int maxHeight, out int width, out int height)
        {
            width = height = 0;
            return null;
        }

        /// <summary>
        /// #2067 — copy what is on screen right now, including a progressive
        /// drag preview (which <see cref="SnapshotFrame"/> skips: previews do
        /// not replace the last full upload). Pair with <see cref="FrameLanded"/>
        /// and <see cref="FrameBufferChanged"/> to mirror the render live (the
        /// docked render in editor windows). Empty with zero size before the
        /// first present. A preview copy may be a lower-resolution frame.
        /// </summary>
        uint[] SnapshotPresentedFrame(out int width, out int height);

        /// <summary>#2467 — every picture that reaches the screen, for views the user interface draws
        /// itself (the docked render in editor windows). Null when the host has no such surface: then
        /// use <see cref="SnapshotPresentedFrame"/>.</summary>
        PictureMailbox? Pictures => null;

        /// <summary>#2439 / #2467 — hand the last picture to whoever shows pictures now: a view that has
        /// just appeared has none.</summary>
        void ShowLastPictureAgain() { }

        /// <summary>
        /// Upload an externally-prepared BGRA buffer straight to the renderer and
        /// present it — no calculation, no post-FX, no overlay. Used by the
        /// slideshow cross-fade to push each blended transition frame. The buffer
        /// becomes the new "last uploaded" frame.
        /// </summary>
        void PresentBuffer(uint[] bgra, int width, int height);

        /// <summary>
        /// #987 — begin a LIVE palette cross-fade: capture the active colour
        /// map as "from", invoke <paramref name="applyTarget"/> (which must set
        /// the incoming theme silently, e.g. <c>ApplyThemeSilent</c>), capture
        /// the result as "to", and install a per-pixel blend of the two at
        /// T = 0. Every subsequent render (e.g. animation-bus frames) colours
        /// through the blend, so the view keeps moving while the palette fades.
        /// Returns false — with the "from" map restored, so the caller can fall
        /// back to a static snapshot fade — when the view or either theme can't
        /// be blended live (3D, orbit / interior / post-process maps, apply
        /// failed). Default: unsupported.
        /// </summary>
        bool BeginLiveColorFade(Func<bool> applyTarget) => false;

        /// <summary>#987 — set the live cross-fade blend factor (0 = outgoing,
        /// 1 = incoming). No-op when no live fade is active.</summary>
        void SetLiveColorFade(double t) { }

        /// <summary>#987 — finish the live cross-fade: install the incoming
        /// colour map directly (dropping the per-pixel double lookup). No-op
        /// when no live fade is active.</summary>
        void EndLiveColorFade() { }

        /// <summary>
        /// #988 — install a frozen outgoing frame that every subsequent upload
        /// is blended with (weight 1 = only outgoing visible). Lets the
        /// slideshow commit the incoming region live — its animation already
        /// running — while the old frame dissolves over it. Low-res preview and
        /// stale-hold presents are suppressed while installed. Returns false
        /// when unsupported or the buffer doesn't fit the given dims. Default:
        /// unsupported.
        /// </summary>
        bool BeginTransitionOverlay(uint[] outgoing, int width, int height) => false;

        /// <summary>#988 — weight of the outgoing overlay (1 → 0 over the fade).
        /// Takes effect on the next upload. No-op when not installed.</summary>
        void SetTransitionOverlay(double outgoingWeight) { }

        /// <summary>#988 — remove the transition overlay. No-op when not installed.</summary>
        void EndTransitionOverlay() { }

        /// <summary>Render the most-recently-completed frame as a live ASCII /
        /// text-art cell grid (#227), consuming the real IColorMap-coloured
        /// buffer + smooth field. Returns null before the first frame. Thread-safe
        /// (reads the frame buffers under the host's upload gate); the returned
        /// grid is a fresh allocation the caller owns.</summary>
        /// <param name="columns">Target character columns; rows are derived from
        /// the frame aspect and <paramref name="cellAspect"/>.</param>
        /// <param name="cellAspect">Character cell height ÷ width of the display
        /// font, so the art keeps its shape.</param>
        /// <param name="color">True for per-cell truecolor; false for monochrome
        /// (glyph ramp only).</param>
        /// <param name="invert">Invert the glyph ramp.</param>
        /// <param name="fineRamp">Use the 70-step ramp instead of the 10-step.</param>
        /// <param name="rampFromColor">Drive the glyph ramp from the post-FX pixel
        /// luminance instead of the raw smooth field, so adaptive/brightness/
        /// contrast modulate glyph density and not only colour.</param>
        /// <param name="fx">ASCII-native effect settings to apply to the cell grid
        /// (#229) — the full FX chain. Null / all-off = none. The host owns the
        /// cross-frame FX state for the stateful effects (rain / particles /
        /// trails).</param>
        AsciiFrame? RenderLastFrameAscii(
            int columns, double cellAspect, bool color, bool invert, bool fineRamp,
            bool rampFromColor = false, FracturingFog.Imaging.AsciiFxSettings? fx = null);

        /// <summary>#2514 — the effects on a small copy of the last frame. Null when the host has none.</summary>
        IAsciiFxPreview? NewAsciiFxPreview() => null;

        /// <summary>Record the current frame's ASCII FX animation to a shareable
        /// text container (#230). Re-renders the same last frame <paramref name="frames"/>
        /// times, advancing the FX clock by 1/<paramref name="fps"/> each step so
        /// the animated effects (hue / plasma / rain / breathe / reveals …) play
        /// out, and serialises the sequence. Returns null before the first frame.</summary>
        /// <param name="format">"cast" (asciinema v2), "svg" (animated SVG), or
        /// "ans" (raw ANSI frame sequence).</param>
        /// <returns>The serialised animation text, or null if unavailable.</returns>
        string? RecordAsciiAnimation(
            int columns, double cellAspect, bool invert, bool fineRamp, bool rampFromColor,
            FracturingFog.Imaging.AsciiFxSettings fx, int frames, double fps, string format);

        /// <summary>Like <see cref="RecordAsciiAnimation"/> but returns the raw
        /// per-frame ASCII grids (glyph + colour) instead of a serialised text
        /// container — for the MP4 exporter, which rasterises each grid to pixels
        /// and feeds the ffmpeg pipeline. Null before the first frame.</summary>
        System.Collections.Generic.IReadOnlyList<AsciiFrame>? RecordAsciiFrames(
            int columns, double cellAspect, bool invert, bool fineRamp, bool rampFromColor,
            FracturingFog.Imaging.AsciiFxSettings fx, int frames, double fps);

        /// <summary>True while a live ASCII recording is actively capturing frames.</summary>
        bool IsLiveAsciiRecording { get; }

        /// <summary>Start capturing every live ASCII frame (#230) at wall-clock
        /// cadence — records whatever is animating (zoom video / Scene / slideshow
        /// / interactive) as it plays. Discards any prior capture.</summary>
        void BeginLiveAsciiRecording();

        /// <summary>Freeze the capture and hold it pending for a save. Returns the
        /// captured frame count.</summary>
        int StopLiveAsciiRecording();

        /// <summary>Serialise the pending recording to a text container
        /// ("cast" / "svg" / "ans"). Null if none pending / empty.</summary>
        string? SerializePendingRecording(string format);

        /// <summary>The pending recording's grids for the MP4 exporter. Null if
        /// none pending / empty.</summary>
        System.Collections.Generic.IReadOnlyList<AsciiFrame>? PendingRecordingFrames();

        /// <summary>Drop the pending recording (save cancelled).</summary>
        void ClearPendingRecording();

        /// <summary>Present the current GPU back buffer to the screen.
        /// Safe to call from any thread — the host serialises this with
        /// every other renderer access (UpdateTexture / Resize) so the
        /// underlying D3D11 immediate context is never touched concurrently.
        /// Callers normally do NOT need to invoke this — the host auto-presents
        /// after each successful frame upload and after each resize. It is
        /// exposed mainly so shells that want a periodic redraw (e.g. an
        /// animation slideshow) can drive it explicitly.</summary>
        void Present();

        /// <summary>Raised after each completed calculation. Carries the
        /// info MainForm currently pushes into the status bar.</summary>
        event EventHandler<RenderFrameInfo>? FrameCompleted;

        /// <summary>Raised after EVERY buffer upload to the renderer — not only
        /// full calculations (<see cref="FrameCompleted"/>) but also the post-FX
        /// and adaptive repaints (<see cref="RepaintWithPostFx"/> /
        /// <see cref="RepaintWithAdaptive"/>) that re-upload without recomputing.
        /// A superset of FrameCompleted; consumers that mirror the on-screen
        /// buffer (the live ASCII view) subscribe to this so brightness /
        /// contrast / adaptive-sweep changes update them, not just re-renders.
        /// May fire on a background thread; marshal before touching UI.</summary>
        event EventHandler? FrameBufferChanged;

        /// <summary>Raised when an in-flight calculate gets cancelled (rapid
        /// pan/zoom or animation tick before the prior frame's TAA / final
        /// stage reaches FrameCompleted). Lets the status-bar consumer clear
        /// the lingering "Calculating…" string the matching Trigger posted.
        /// No payload — caller decides whether to restore prior frame info
        /// or fall back to a generic idle string. #1424: raised only for the latest
        /// Trigger's frame. A frame superseded by a newer Trigger raises neither this nor
        /// <see cref="FrameCompleted"/>: the newer Trigger owns the status bar.</summary>
        event EventHandler? RenderCancelled;

        /// <summary>SM-3 (#1268) — raised after each TAA refinement upload of the
        /// current view: not done while another sample is queued, done once the
        /// refinement settles. Not raised when the view has no refinement, or when
        /// it was superseded (that path raises <see cref="RenderCancelled"/>).
        /// <see cref="FrameCompleted"/> stays once per view, on the first sample.
        /// May fire on a background thread.</summary>
        event EventHandler<RefineProgressInfo>? RefineProgress;

        /// <summary>Raised after the GPU texture upload for the most recent
        /// frame finishes — including the cancelled case so the UserBulb
        /// animation timer doesn't get stuck waiting on a render that never
        /// completes.</summary>
        event EventHandler? AnimationFrameUploaded;

        /// <summary>#1757 — raised when a frame job's image reaches the screen (a progressive
        /// preview, a final, a stereo pair): not for a cancelled or superseded frame, unlike
        /// <see cref="AnimationFrameUploaded"/>. Paces interactive renders. May fire on a
        /// background thread. #2328: the event data is a <see cref="FrameLandedEventArgs"/>,
        /// saying whether the frame answers the latest Trigger (the pacer counts only those).</summary>
        event EventHandler? FrameLanded;

        /// <summary>#1759 — the frame in the pipeline is cheap enough, or far enough along (calculated,
        /// on its way to the screen), to let land rather than cancel with a newer render. The
        /// interactive pacer asks before forcing a render over the frame in flight.</summary>
        bool KeepInFlightFrame => false;

        /// <summary>Raised when the host wants the status bar updated with
        /// a string ("Calculating…", "Quality → Ultra (zoom 1.2e22)", etc.).</summary>
        event EventHandler<string>? StatusRequested;

        /// <summary>Perceived luminance of the active colour map's middle band,
        /// in [0, 255]. Sampled by the host across a handful of iteration
        /// depths and Rec.709-weighted. Exposed so overlay controls (grid +
        /// watermark) can pick a contrast-aware ink colour without reaching
        /// into the main-project <c>IColorMap</c> type from here (that would
        /// reverse the existing Abstractions → main dependency direction).
        /// Implementations return 255 (white) when no map is bound yet so
        /// the overlay falls back to black ink.</summary>
        byte OverlayContrastLuma { get; }

        /// <summary>Raised whenever the active colour map is replaced — typically
        /// from a theme pick or a color-theme-editor live preview. Shell-side
        /// overlays subscribe so they can re-read
        /// <see cref="OverlayContrastLuma"/> and invalidate.</summary>
        event EventHandler? ColorMapChanged;

        // ── Overlay state ────────────────────────────────────────────────
        //
        // Grid + watermark are CPU-composited into the BGRA buffer the host
        // hands the renderer (on Windows the swap-chain HWND occludes every
        // Avalonia.Media overlay regardless of XAML Z-order, so an in-tree
        // Avalonia overlay can't render on top of it). The shell sets these
        // flags + label strings; the host blends them into every uploaded
        // frame from now on.

        /// <summary>True to blend the Cartesian grid + axis labels into the
        /// next uploaded frame. Take effect on the next render — the caller
        /// typically follows a toggle with <see cref="RepaintWithPostFx"/>
        /// so the change shows up immediately.</summary>
        bool ShowGrid { get; set; }

        /// <summary>#1559 — how the grid's axis labels are written (Auto / Fixed /
        /// Scientific / Offset). Follow a change with <see cref="RepaintWithPostFx"/>.</summary>
        FracturingFog.ViewState.GridLabelSettings GridLabels { get; set; }

        /// <summary>#1554 — the math overlay on 2D views: on / off, the pinned point,
        /// the orbit length, and the live hover point (repaints without a recompute).</summary>
        bool MathOverlayEnabled { get; set; }
        FracturingFog.ViewState.MathOverlaySpec? MathOverlayPin { get; set; }
        int MathOverlaySteps { get; set; }
        void SetMathOverlayHover(double? re, double? im);
        void RequestOverlayRepaint();
        /// <summary>#1554 — the pinned overlay an export or command reproduces (null: none).</summary>
        FracturingFog.ViewState.MathOverlaySpec? CurrentMathOverlayPin();

        /// <summary>#1734 — the math overlay on 3D views: the pinned point (object space), the
        /// surface point under a client pixel of the last frame, the live hover point, and the pin
        /// an export or command would reproduce.</summary>
        FracturingFog.ViewState.MathOverlay3DSpec? MathOverlay3DPin { get; set; }
        (double X, double Y, double Z)? PickSurface3D(double clientX, double clientY, int clientWidth, int clientHeight);
        void SetMathOverlayHover3D((double X, double Y, double Z)? p);
        FracturingFog.ViewState.MathOverlay3DSpec? CurrentMathOverlay3DPin();

        /// <summary>#2265 — the trust overlay on the shown frame. Setting it repaints without a recompute.</summary>
        TrustOverlaySettings TrustOverlay { get => new(); set { } }
        /// <summary>#2265 — what the overlay marked on the last frame it was drawn on, or null.</summary>
        TrustOverlayReport? LastTrustOverlay => null;

        /// <summary>#2515 — how hard the last frame's rays had to work, for a type that counts it (User Bulb on the CPU), or null.</summary>
        MarchStats? LastMarch => null;

        /// <summary>#2077 — the distance estimator of <paramref name="type"/>'s 3D
        /// raymarcher as of its last frame, for <see cref="FracturingFog.Render.CameraPathProbe"/>;
        /// null when the type has none or has not rendered yet.</summary>
        System.Func<double, double, double, double>? CurrentDistanceEstimator(FractalType type) => null;

        /// <summary>#2078 — Scene Editor "Draft" preview: while on, every render shows only
        /// its fast first (reduced-resolution) pass and is not refined to full resolution,
        /// so scene playback keeps up. Off (default) = every frame refines as usual. The
        /// Scene Editor turns it on only while it plays a scene and off again on stop.</summary>
        bool DraftPlayback { get => false; set { } }

        /// <summary>#1240 — interest-score heatmap to blend into the live frame
        /// (diagnostic; never exported). Drawn only while the view matches the
        /// one it was scored for. Null = off. Follow with
        /// <see cref="RepaintWithPostFx"/>.</summary>
        FracturingFog.Abstractions.Explore.ExploreHeatmap? ExploreHeatmap { get; set; }

        /// <summary>True to blend the region/theme + program-name watermark
        /// into the next uploaded frame.</summary>
        bool ShowWatermark { get; set; }

        /// <summary>#511 (C) — composite the export-aspect frame guide (letterbox
        /// of <see cref="ExportAspectRatio"/>) into the next frame. Toggle then
        /// <see cref="RepaintWithPostFx"/> to show it.</summary>
        bool ShowExportAspectGuide { get; set; }

        /// <summary>#511 (C) — export frame aspect (width / height) for the guide.
        /// 0 = nothing drawn.</summary>
        double ExportAspectRatio { get; set; }

        /// <summary>#511 (A) — the size of the last presented frame (what Save Image
        /// writes). Its aspect is what the on-screen view is composed in; the poster
        /// preview renders at this aspect. (0, 0) before the first frame.</summary>
        (int Width, int Height) LastPresentedSize { get; }

        /// <summary>Glyph style for the ASCII watermark (Terminal Mode + ASCII
        /// export). The resolved watermark payload (text / colour / placement) is
        /// unchanged — this only picks how the top-line is drawn into the grid.
        /// Live Terminal honours <see cref="ShowWatermark"/>; ASCII exports always
        /// stamp, matching image / video save.</summary>
        FracturingFog.Imaging.AsciiWatermarkStyle AsciiWatermarkStyle { get; set; }

        /// <summary>True to blend the perf HUD (phase timings + HW summary)
        /// into the top-left of the next uploaded frame. Cheap (~0.1 ms /
        /// frame) — safe during video record. Toggled by the shell.</summary>
        bool ShowPerfHud { get; set; }

        /// <summary>Clear the perf HUD's rolling buffers + reset the
        /// GC-rate baseline so the next capture window starts clean.</summary>
        void ResetPerfStats();

        /// <summary>T3.1: toggle GPU compute on the SP Mandelbrot path.
        /// Setter has no effect when the active renderer is not D3D11 —
        /// caller should re-read after setting to verify.</summary>
        bool UseGpuCompute { get; set; }

        /// <summary>#1493 / #1787 — GPU deep zoom (perturbation past 1e4): get = whether
        /// deep frames go to the GPU now (the toggle, env, backend default, calibration and
        /// session latch resolved); set = the Control Center toggle (on re-arms the
        /// session latch). Per session.</summary>
        bool GpuDeepZoom { get => false; set { } }

        /// <summary>#1787 — why the attached device can't run deep zoom on the GPU at all,
        /// or null when it can.</summary>
        string? GpuDeepZoomUnavailableReason => "not supported by this host";

        /// <summary>#1787 — the toggle's value when the user set it this session, else null
        /// (the Command builder reports it as a batch fidelity gap).</summary>
        bool? GpuDeepZoomUserSetting => null;

        /// <summary>#2027 — anti-aliasing samples per pixel in place of the quality tier's
        /// (1 / 4 / 9 / 16; 1 also skips temporal anti-aliasing), or null for the tier's own.
        /// The live view and what is saved from it use it.</summary>
        int? AaSamplesOverride { get => null; set { } }

        /// <summary>#1787 — the stored deep-route calibration for this CPU and GPU, as text.</summary>
        string DeepRouteSummary => "";

        /// <summary>#1787 — start a background deep-route calibration now; false when one
        /// is running or calibration is off.</summary>
        bool RerunDeepRouteCalibration() => false;

        /// <summary>#1787 — forget every stored deep-route measurement.</summary>
        void ResetDeepRouteCalibration() { }

        /// <summary>#1787 — a background calibration finished (raised off the UI thread).</summary>
        event EventHandler? DeepRouteCalibrationCompleted { add { } remove { } }

        /// <summary>#1333 — choose the first interactive preview stage's resolution
        /// from the measured frame cost (on, default) or keep the fixed
        /// quarter → half → full ladder (off). The final frame is unaffected.</summary>
        bool DynamicPreviewResolution { get; set; }

        /// <summary>#1333 — the interactive frame-time target, ms (4 … 500).</summary>
        double InteractiveTargetMs { get; set; }

        /// <summary>#1337 — temporal reuse of the 3D views' AO and soft shadows while
        /// the view moves (CPU raymarch path): a pixel recomputes them every 4th frame
        /// and otherwise takes them from where its surface point was in the previous
        /// frame. Interactive frames are approximate; when the view settles one more
        /// frame is rendered in full, exactly as with this off. Default off.</summary>
        bool TemporalLighting3D { get; set; }

        /// <summary>#2197 — the arithmetic of live frames of the physics families on the GPU (see
        /// <see cref="FracturingFog.LivePrecision"/>). Auto (default): fp32 live frames when the GPU
        /// measures faster, then one settle frame at the family's own precision when the view is
        /// still. Posters, exports and batch are unaffected.</summary>
        LivePrecision LivePhysicsPrecision { get; set; }

        /// <summary>#1336 — a baked distance-field cache for 3D camera moves (CPU
        /// raymarch of KIFS, User Bulb and, #1390, Mandelbulb and Mandelbox): the DE is baked once per fractal into a
        /// sparse brick volume in the background, and while only the camera moves the
        /// frames march that instead of the formula. Interactive frames are a preview
        /// (detail down to the voxel size); when the view settles one more frame is
        /// rendered with the true DE, exactly as with this off. Default off.</summary>
        bool DistanceFieldCache3D { get; set; }

        /// <summary>Diagnostic toggle — bypass BLA + SA on the legacy
        /// MandelbrotCalculator HP path. Used to isolate deep-zoom precision
        /// regressions: when on, perturbation runs raw (no BLA skip, no SA
        /// prelude) so a pixelation block can be attributed to the
        /// acceleration path vs the QD math.</summary>
        bool MandelbrotDisableAcceleration { get; set; }

        /// <summary>Diagnostic toggle — bypass SA prelude only (BLA still
        /// applies) on the legacy MandelbrotCalculator HP path.</summary>
        bool MandelbrotDisableSeriesApproximation { get; set; }

        /// <summary>Diagnostic toggle — force legacy single-precision BLA
        /// table (pre-Wave-2.10) instead of the DD-precision merge. Used to
        /// isolate suspected Wave 2.10 regressions at extreme zoom.</summary>
        bool MandelbrotDisableDdBla { get; set; }

        /// <summary>SM-2 A/B toggle — when on, glitched deep-zoom pixels resolve
        /// via the fast rebasing PT path instead of per-pixel QD/OD (≈100×
        /// faster at extreme zoom, matching the QD image). Off = legacy
        /// per-pixel QD/OD fallback.</summary>
        bool MandelbrotAllowPtRebasing { get; set; }

        /// <summary>Region label rendered in the watermark.</summary>
        string? RegionName { get; set; }

        /// <summary>Theme label rendered in the watermark.</summary>
        string? ThemeName { get; set; }

        /// <summary>Optional user-configured watermark that replaces the
        /// default Region/Theme + auto-contrast composition. Null = default
        /// behaviour (today). Set by the shell after applying the precedence
        /// chain (FloatingMenu override → region embedded → master toggle).
        /// Host re-uploads the next frame with the new watermark composited.</summary>
        FracturingFog.Models.WatermarkDef? ActiveWatermark { get; set; }

        /// <summary>Set (or clear with all-null) the rubber-band rectangle
        /// drawn on top of the current frame while the user is right-drag
        /// selecting a zoom region in 2D. The host re-uploads the most-recent
        /// frame with the rect composited on top — no recompute, so the
        /// preview stays smooth during the drag.</summary>
        /// <param name="clientWidth">#2468: the size of the view the rectangle was drawn in, when that
        /// may show the frame fitted (the render window while an editor has the render docked). 0: the
        /// rectangle is in pixels of the frame.</param>
        /// <param name="clientHeight">See <paramref name="clientWidth"/>.</param>
        void SetSelectionBox(int? x, int? y, int? w, int? h, int clientWidth = 0, int clientHeight = 0);

        /// <summary>#1438 — mark something found in the shown view with a rectangle in render
        /// pixels (Explore's Detect period), or clear it with null. Drawn like the drag rectangle;
        /// it goes away by itself when the view changes.</summary>
        void SetMarkerBox((int X, int Y, int W, int H)? box) { }

        /// <summary>Compile the Roslyn-backed UserEquation source. Returns
        /// (true, null) on success; (false, error) when the compiler rejects
        /// it. Used by promoted registered-equation pickers in the shell.</summary>
        (bool ok, string? error) CompileUserEquation(string source);

        /// <summary>Compile the restricted Sandbox-DSL source.</summary>
        (bool ok, string? error) CompileSandbox(string source);

        /// <summary>Compile the 3D UserBulb step source.</summary>
        (bool ok, string? error) CompileUserBulb(string source);
    }
}
