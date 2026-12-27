// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Rendering/FractalRenderHost.Video.cs
//
// Video Zoom engine — partial of FractalRenderHost implementing
// IVideoZoomController. Ported faithfully from the legacy MainForm partial
// (VideoZoom.cs) but driving the host's calculator + renderer internals on a
// dedicated background thread instead of marshalling each frame onto the UI
// thread.
//
// Why a partial (not a standalone UI.Avalonia class): the engine is intimately
// coupled to FractalRenderHost privates — _calculator + the alt-calculator
// fleet, SelectAltCalculator, UploadProcessedBuffer, _lastUploadedBuffer,
// _calcCts/_calcLock/_d3dGate — and to MandelbrotCalculator's recolor / CDF /
// dither internals. Living inside the class gives direct access without
// widening the public surface. The legacy VideoZoom.cs stays untouched.
//
// Threading: the whole loop runs on a Task.Run thread. The only thread-affine
// resource is the D3D11 immediate context, already serialised behind _d3dGate
// inside UploadProcessedBuffer / PresentBuffer. Calculator buffers are not
// thread-affine, so per-frame ApplyVideoFrameState → Calculate → recolor →
// upload all run sequentially on that one thread — no UI marshalling. The
// StatusChanged / Stopped events therefore fire on the
// background thread; the Avalonia subscriber marshals to the UI thread itself
// (this assembly has no Avalonia / Dispatcher reference).
//
// Recording (#946): the zoom no longer owns per-run MP4 / PNG / GIF writers.
// The shell starts the instant-record capture (FractalRenderHost.LiveRecord)
// alongside the run and stops it on Stopped, so zooms, the video slideshow
// and travel all share one recorder and one Save Recording prompt.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Abstractions.Animation;
using FracturingFog.Calculators;
using FracturingFog.Calculators.Generated;
using FracturingFog.Interefaces;
using FracturingFog.FFMath;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.ViewState;

namespace FracturingFog.Rendering
{
    public sealed partial class FractalRenderHost : IVideoZoomController
    {
        // ── Single-shot video state ───────────────────────────────────────
        private bool _videoRunning;
        private CancellationTokenSource? _videoCts;
        private readonly object _videoLock = new();

        // ── Video slideshow state (independent so each is stoppable alone) ─
        private bool _videoSlideshowRunning;
        private CancellationTokenSource? _videoSlideshowCts;
        private CancellationTokenSource? _videoSlideshowLegCts;
        private readonly object _videoSlideshowLock = new();
        private readonly Random _videoRng = new();

        private const double VideoSlideshowSeconds = 30.0;
        private const int VideoSlideshowPauseMs = 7_000;

        // ── Per-leg animation (Animation Roadmap Phase 5) ─────────────────
        // Opt-in via VideoZoomRequest.EnableAnimations. Each slideshow leg
        // resolves an animation (region-attached or a random type-compatible
        // library animation), materialises it against ViewState.FractalParameters,
        // and ticks it once per frame before Calculate. Empty list ⇒ no
        // animation on the leg and the video path runs exactly as before.
        // TAA reprojection + the leg-locked histogram CDF are disabled while
        // an animation is active because both assume only pan/zoom moves
        // between frames — animating a per-type param invalidates that.
        private bool _videoAnimEnabled;
        private IReadOnlyList<string>? _videoAnimIncluded;
        private IReadOnlyList<string>? _videoAnimFilter;
        private bool _videoAnimRandomize;
        private bool _videoAutoConstantDrift = true;
        private bool _videoVaryConstantStart;
        private bool _videoVaryConstantSpeed;
        private bool _videoKenBurnsOnHold;
        private bool _videoSweepParamsOnHold;

        // ── Region / theme restrictions (video slideshow) ─────────────────
        // Set per-run from VideoZoomRequest so a saved Video preset that pins
        // regions / themes / quality is honoured (#45). Null/empty = full pool.
        private IReadOnlyList<string>? _videoIncludedRegions;
        private IReadOnlyList<string>? _videoIncludedThemes;
        private IReadOnlyList<string>? _videoFilterFractalTypes;
        private IReadOnlyList<string>? _videoFilterQualityPresets;
        // #2082 — how IncludedRegions is read (an empty hand-pick plays nothing),
        // "Region's own" themes, and the region-order seed (the form's Up next).
        private FracturingFog.Models.SlideshowRegionPick _videoRegionPick;
        private bool _videoRegionThemes;
        private Random _videoRegionRng = new();
        private readonly List<IParameterAnimator> _videoLegAnimators = new();

        // #954 — video slideshow per-leg motion override + 3D camera orbit.
        private VideoMotionMode _videoMotion = VideoMotionMode.Auto;
        private double _videoOrbitDegrees;
        private long _videoAnimLastTicks;

        // Fraction of total duration spent panning (rest is the zoom phase).
        private const double VideoPanFraction = 0.05;

        // Active quality preset for the running zoom — auto-promoted upward by
        // ApplyVideoFrameState as the zoom crosses each tier's ZoomMax. Capped
        // at Ultra (Extreme is excluded for video).
        private QualityPreset _videoQuality = QualityPreset.Standard;

        // Per-region iter floor carried across the current zoom / leg. Zero ⇒
        // use the preset's computed count only.
        private int _videoTargetIterations;

        // ── Finding C: adaptive maxIter cap for video record ───────────────
        // Dense-feature regions (Feigenbaum point, deep minibrot fields) blow
        // through the frame budget because inside-set minibrot interiors run
        // the full maxIter loop. This cap is a smoothed multiplier on the
        // nominal iter count, ratcheted down when the prior frame ran over
        // budget and back up when the budget is met. Keeps the video frame
        // rate roughly steady at the cost of mild iter banding in the choppy
        // regions. Disabled when iter is user-locked.
        private double _videoIterCap = 1.0;
        private double _videoLastFrameMs;
        // Target ~30 fps for video record. Below this is "in budget"; above
        // 1.5× this ratchets the cap down.
        private const double VideoFrameBudgetMs = 33.3;
        private const double VideoIterCapMin = 0.40;
        private const double VideoIterCapMax = 1.00;
        private const double VideoIterCapDown = 0.92;
        private const double VideoIterCapUp   = 1.05;
        // Master toggle. Default on; user can clear via ViewState surface
        // (wire later if visible iter-banding becomes a complaint).
        public bool VideoAdaptiveIterEnabled { get; set; } = true;

        /// <summary>Adaptive iter-cap policy applied during video record /
        /// slideshow playback. Off = no cap (full quality, drops frames on
        /// heavy regions / modest HW). Global = per-frame adaptive multiplier
        /// (default, existing behaviour). PerTile = per-tile cap; Phase 1
        /// routes to Global at runtime with a one-time console warning
        /// since the real per-tile pass requires a calculator refactor
        /// (Phase 2). Set per-run from <see cref="VideoZoomRequest.IterCapMode"/>.</summary>
        public FracturingFog.Models.VideoIterCapMode IterCapMode { get; set; }
            = FracturingFog.Models.VideoIterCapMode.Global;

        // ── Phase 2 per-tile cap state ───────────────────────────────────
        // Frame is divided into TileBands vertical row bands. After each
        // successful Calculate, the band's average IterationBuffer value is
        // sampled (one stride per band, not every row, to keep the sample
        // cost ~O(TileBands * Width)). On the next frame, ApplyVideoFrameState
        // builds a per-row maxIter array from those band averages: bands
        // dominated by interior pixels (high avg dwell) get a tighter cap,
        // bands with boundary detail (low avg dwell) keep the full count.
        // First frame of a video run has no prior stats → cap disabled, all
        // rows run at full MaxIterations.
        private const int TileBands = 8;
        // Smoothstep edges over interior-fraction. Bands with normalised
        // avg dwell below 0.5 keep full quality; above 0.9 hit the floor.
        private const double TileInteriorLo = 0.50;
        private const double TileInteriorHi = 0.90;
        // Floor cap multiplier. Interior-heavy bands clamp to this fraction
        // of MaxIterations (matches Global mode's VideoIterCapMin so the
        // image-quality envelope is similar between modes).
        private const double TileMinCapMult = 0.40;
        private int[]? _perRowMaxIterPool;
        private double[]? _bandAvgDwell;
        private bool _bandStatsValid;

        // ── Per-leg histogram-equalization CDF lock ────────────────────────
        private double[]? _videoLegCdf;
        private int _videoLegCdfBins;
        private int _videoLegCdfMaxIter;
        private bool _videoLegCdfStale;
        private const double VideoCdfSaturationRebuildFraction = 0.02;

        // ── Per-leg temporal reprojection (TAA-lite) state ─────────────────
        private uint[]? _videoPrevColorBuffer;
        private uint[]? _videoBlendScratch;
        private int _videoPrevWidth;
        private int _videoPrevHeight;
        private bool _videoPrevHasFrame;
        private double _videoPrevCenterX, _videoPrevCenterXLo, _videoPrevCenterX2, _videoPrevCenterX3;
        private double _videoPrevCenterY, _videoPrevCenterYLo, _videoPrevCenterY2, _videoPrevCenterY3;
        private double _videoPrevZoom;

        private const double VideoTaaAlphaCeiling = 0.85;
        private double _videoTaaAlpha = 0.55 * VideoTaaAlphaCeiling;
        private double _videoTaaDeepZoomFadeStart = 1e15;
        private double _videoTaaDeepZoomFadeEnd = 1e18;

        // ── Band-edge dither ───────────────────────────────────────────────
        private bool _videoBandDitherEnabled;
        private double _videoBandDitherStrength;

        // Theme registry — attached by the bootstrap after the theme service is
        // constructed (the slideshow needs it to enumerate + apply palettes).
        private IColorThemeService? _videoThemeService;

        // ── Per-leg colour-theme schedule ─────────────────────────────────
        // Populated by VideoSlideshowLoop before each VideoLoop call. Entries
        // are (legFractionAtFireTime, themeName); VideoLoop calls
        // TryRunScheduledThemeFade before each frame, walks past every entry
        // whose t-fraction has elapsed, and cross-fades the on-screen palette
        // from the outgoing buffer to the freshly-recoloured incoming buffer.
        // Same-leg zoom advancement freezes for the fade window (matches the
        // image slideshow's mid-region theme-fade UX).
        private List<(double T, string Theme)>? _videoLegThemeSchedule;
        private int _videoLegThemeIdx;
        private Stopwatch? _videoLegSw;
        // Cross-fade tuning for in-leg theme transitions. Time-based now —
        // the fade runs concurrently with zoom advancement by swapping in a
        // BlendedColorMap whose T ticks each frame. ~1 s by default.
        private const double VideoThemeFadeSeconds = 1.0;
        // Active fade state. Non-null between schedule fire and T>=1; the
        // _calculator.ColorMap is the BlendedColorMap during that window.
        private BlendedColorMap? _videoActiveFade;
        private IColorMap? _videoActiveFadeTo;
        private double _videoActiveFadeStartSecs;

        /// <summary>Adaptive-sweep schedule for the running video slideshow.
        /// Null = no sweep (slider stays at user value). Shell sets before
        /// StartVideoSlideshow; engine drives <see cref="VideoAdaptiveValueSink"/>.</summary>
        public AdaptiveSweepConfig? VideoSweepConfig { get; set; }

        /// <summary>Callback invoked with the current Adaptive slider value as
        /// the per-leg ramp advances. Shell wires this to
        /// <c>FloatingMenu.Adaptive</c>.</summary>
        public Action<int>? VideoAdaptiveValueSink { get; set; }

        // #1323 — one axis of the camera centre, all eight OD limbs. The interpolation
        // was QD (four limbs), so each frame left CenterX4..7 / CenterY4..7 at whatever
        // the view state held: an earlier region's OD tail on an interpolated centre.
        private readonly record struct OdCoord(double Hi, double Lo, double X2, double X3,
            double X4 = 0, double X5 = 0, double X6 = 0, double X7 = 0)
        {
            public static OdCoord RegionX(FractalRegion r) => new(r.CenterX, r.CenterXLo, r.CenterX2, r.CenterX3, r.CenterX4, r.CenterX5, r.CenterX6, r.CenterX7);
            public static OdCoord RegionY(FractalRegion r) => new(r.CenterY, r.CenterYLo, r.CenterY2, r.CenterY3, r.CenterY4, r.CenterY5, r.CenterY6, r.CenterY7);
            public static OdCoord ViewX(FractalViewState v) => new(v.CenterX, v.CenterXLo, v.CenterX2, v.CenterX3, v.CenterX4, v.CenterX5, v.CenterX6, v.CenterX7);
            public static OdCoord ViewY(FractalViewState v) => new(v.CenterY, v.CenterYLo, v.CenterY2, v.CenterY3, v.CenterY4, v.CenterY5, v.CenterY6, v.CenterY7);
            public OD ToOD() => new(Hi, Lo, X2, X3, X4, X5, X6, X7);
            public static OdCoord From(OD v) => new(v.X0, v.X1, v.X2, v.X3, v.X4, v.X5, v.X6, v.X7);
        }

        // ──────────────────────────────────────────────────────────────────
        // IVideoZoomController surface
        // ──────────────────────────────────────────────────────────────────

        public bool IsRunning => _videoRunning || _videoSlideshowRunning;
        public bool IsSlideshowRunning => _videoSlideshowRunning;

        public event EventHandler<string>? StatusChanged;
        public event EventHandler? Stopped;

        /// <summary>Bootstrap hook: hand the engine the host theme service so
        /// the video slideshow can enumerate + silently apply palettes. Safe to
        /// call once after construction (HostColorThemeService is built with the
        /// render host, so it can't be passed via the ctor).</summary>
        public void AttachThemeService(IColorThemeService service) => _videoThemeService = service;

        /// <inheritdoc/>
        public void StartVideo(VideoZoomRequest request)
        {
            if (_disposed || request == null || IsRunning) return;
            StopAnimationLookAhead();   // #2198 — the video owns the screen now

            ApplySmoothing(request);

            double ultraMax = QualityPreset.Ultra.ZoomMax;
            double draftMin = QualityPreset.Draft.ZoomMin;
            double tz = request.TargetZoom;
            if (tz > ultraMax) tz = ultraMax;
            if (tz < draftMin) tz = draftMin;

            var tCX = new OdCoord(request.TargetCXHi, request.TargetCXLo, request.TargetCX2, request.TargetCX3);
            var tCY = new OdCoord(request.TargetCYHi, request.TargetCYLo, request.TargetCY2, request.TargetCY3);

            OdCoord startCX, startCY, targetCX, targetCY;
            double startZoom, targetZoom;
            bool customStart = false;   // #788 start view chosen — the 3D dolly keeps it

            if (request.IsReverse)
            {
                // Begin AT the target/zoom, animate back to the classic view.
                startCX = tCX; startCY = tCY; startZoom = tz;
                targetCX = new OdCoord(FractalViewState.DefaultCenterX, 0.0, 0.0, 0.0);
                targetCY = new OdCoord(FractalViewState.DefaultCenterY, 0.0, 0.0, 0.0);
                targetZoom = FractalViewState.DefaultZoom;

                // Natural-for-zoom is a floor; authored region preset wins
                // when richer. Without this, a region authored at Ultra with
                // a zoom in the High range plays back at High and loses the
                // detail the standalone view shows.
                QualityPreset natural = QualityPreset.Standard;
                foreach (var p in QualityPreset.All)
                {
                    if (p.Tier >= QualityTier.Extreme) continue;   // #1861: and Unbounded
                    if (p.ZoomMax >= startZoom) { natural = p; break; }
                }
                QualityPreset authored = string.IsNullOrEmpty(request.TargetQualityPresetName)
                    ? natural
                    : QualityPreset.FromName(request.TargetQualityPresetName);
                if (authored.Tier >= QualityTier.Extreme) authored = natural;
                _videoQuality = authored.Tier > natural.Tier ? authored : natural;
            }
            else if (TryResolveForwardStart(request, out startCX, out startCY, out startZoom))
            {
                customStart = true;
                // #788 slices A/B — forward zoom that begins at the live view or a
                // chosen start region instead of the classic full view.
                targetCX = tCX; targetCY = tCY; targetZoom = tz;
                SeedForwardStartQuality(startZoom);
            }
            else
            {
                // Forward: classic → target. ApplyVideoFrameState promotes the
                // tier upward as the zoom phase crosses each ZoomMax.
                startCX = new OdCoord(FractalViewState.DefaultCenterX, 0.0, 0.0, 0.0);
                startCY = new OdCoord(FractalViewState.DefaultCenterY, 0.0, 0.0, 0.0);
                startZoom = FractalViewState.DefaultZoom;
                targetCX = tCX; targetCY = tCY; targetZoom = tz;
                _videoQuality = QualityPreset.Standard;
            }

            // Honour the authored region iter count as a floor. When the dialog
            // was driven from raw coords (no region pick), fall back to the
            // calculator's current MaxIterations so the zoom doesn't drop
            // iterations below what the user is already seeing on screen. This
            // applies to a forward zoom too (#827): a forward zoom seeded from
            // the current view — the common "zoom to where I'm looking" case —
            // carries no TargetIterations, so its destination frame otherwise
            // renders at the tier formula count, well under the authored/live
            // iterations, and the target collapses into blobby under-detail
            // that reads as "landed somewhere else". The live count is a floor
            // for every frame, matching the region-pick path.
            int reqIters = request.TargetIterations;
            if (reqIters <= 0 && _calculator != null)
                reqIters = _calculator.MaxIterations;
            _videoTargetIterations = reqIters;

            // Same fallback for the authored Quality preset. Reverse only: a
            // reverse zoom begins at the target, so its base tier must be rich
            // from frame 0. A forward zoom starts shallow and lets
            // ApplyVideoFrameState promote the tier upward by zoom, so the
            // destination frame already lands on the correct tier without
            // over-qualitying the early shallow frames.
            if (request.IsReverse
                && string.IsNullOrEmpty(request.TargetQualityPresetName)
                && _calculator?.Quality != null
                && _calculator.Quality.Tier > _videoQuality.Tier
                && _calculator.Quality.Tier < QualityTier.Extreme)
            {
                _videoQuality = _calculator.Quality;
            }

            // Update the watermark's TopText to the picked region so the
            // recorded / on-screen overlay reflects the zoom destination
            // rather than whatever name was on the host when the dialog
            // opened. Empty/null = leave the current label alone (manual-coord
            // zoom or reverse from a free-form view).
            if (!string.IsNullOrEmpty(request.TargetRegionName))
            {
                RegionName = request.TargetRegionName;
                // Load the target region's fractal type + per-engine params +
                // equation so a single-shot zoom renders that region's fractal,
                // not whatever happened to be live. Without this, picking (say)
                // a Sandbox region zoomed the current fractal into the region's
                // coordinates and the region's equation was never loaded.
                LoadTargetRegionForVideo(request.TargetRegionName);
            }

            // #954 — move the way the target's family moves (VideoMotionPlan, shared
            // with batch video and the slideshow). Zoom (2D): unchanged plane zoom.
            // Dolly (3D): camera fly-in from 6× wider to the authored framing, centre
            // pinned (a plane pan is meaningless for a raymarch). Hold / Ken-Burns /
            // Sweep: render the target once and hold / pan-zoom / sweep it — the
            // old plain zoom left non-spatial families (Flame, Plasma, DLA, …)
            // near-static. Optional orbit swings a 3D camera over the run. No
            // constant drift here: at a deep single-shot target even a tiny
            // Julia-constant drift changes the picture completely.
            var videoType = ViewState.FractalType;
            // #1438 — the target region's saved Julia morph path, as far as the video depth reaches.
            var morph = request.Motion == VideoMotionMode.JuliaMorph && !string.IsNullOrEmpty(request.TargetRegionName)
                ? FractalRegionLibrary.Instance.FindByName(request.TargetRegionName)?.BuildMorphFlight(ultraMax) : null;
            var motion = VideoMotionPlan.Resolve(videoType, request.Motion, out string? motionNote, hasMorphPath: morph != null);
            bool holdMotion = motion is VideoMotionKind.Hold or VideoMotionKind.KenBurns or VideoMotionKind.Sweep;
            if (motion == VideoMotionKind.Dolly && !customStart)
            {
                startCX = targetCX = tCX;
                startCY = targetCY = tCY;
                var (wideZ, authoredZ) = VideoMotionPlan.CameraDolly(tz);
                (startZoom, targetZoom) = request.IsReverse ? (authoredZ, wideZ) : (wideZ, authoredZ);
            }
            else if (holdMotion)
            {
                startCX = targetCX = tCX;
                startCY = targetCY = tCY;
                startZoom = targetZoom = tz;
            }
            _videoLegAnimators.Clear();
            var orbit = OrbitLegAnimator.TryBuild(videoType, ViewState.FractalParameters,
                                                  request.OrbitDegrees, request.Seconds);
            if (orbit != null) _videoLegAnimators.Add(orbit);

            if (morph != null) PrepareMorphLeg(morph, request.IsReverse);

            _videoRunning = true;
            // Uncap Present pacing for the duration of the video run — the
            // calc loop must not be paced by the monitor refresh. Restored
            // in FinishSingleShot. DX11/DX12 honor this immediately; GL and
            // Skia track the property without runtime effect (see backends).
            try { _renderer.VSync = false; } catch { }
            // Suppress the pre-overlay snapshot copy in UploadProcessedBuffer
            // while recording — SaveLastFrameToPng is user-action only.
            _recordingActive = IsLiveRecording;
            // Reset adaptive iter cap so each video run starts at full quality.
            _videoIterCap = 1.0;
            _videoLastFrameMs = 0.0;

            // Apply the per-run iter-cap mode from the request and clear
            // per-tile prior-frame stats so each run starts with all rows
            // at full MaxIterations.
            IterCapMode = request.IterCapMode;
            _bandStatsValid = false;
            // _calculator is set during render setup; the earlier ?. guards in
            // this method are defensive, so assert non-null here for the write.
            _calculator!.PerRowMaxIter = null;
            RaiseStatus(holdMotion
                ? $"Video {motion} of {videoType} over {request.Seconds:F1}s"
                : morph != null
                ? $"Video through {MorphLayersText(morph)} over {request.Seconds:F1}s"
                : request.IsReverse
                    ? $"Video reverse zoom → classic from zoom={startZoom:G4} over {request.Seconds:F1}s"
                    : $"Video zoom → zoom={targetZoom:G4} over {request.Seconds:F1}s");
            if (motionNote != null) RaiseStatus(motionNote);

            CancellationTokenSource cts;
            lock (_videoLock)
            {
                _videoCts?.Cancel();
                _videoCts = new CancellationTokenSource();
                cts = _videoCts;
            }

            double seconds = request.Seconds;
            bool reverse = request.IsReverse;

            // Build the in-zoom theme-fade schedule for single-shot when the
            // dialog asked for it. Slideshow has its own scheduler. ThemesPerLeg
            // ≤ 1 disables the schedule (no in-zoom rotation, leg's starting
            // theme renders for the full duration).
            _videoLegThemeSchedule = null;
            _videoLegThemeIdx = 0;
            int requestedThemesPerLeg = Math.Clamp(request.ThemesPerLeg, 1, 12);
            if (request.ThemeFadeEnabled && requestedThemesPerLeg >= 2 && _videoThemeService != null)
            {
                int n = requestedThemesPerLeg;
                var pool = _videoThemeService.EnumerateThemeNamesForZoom(reverse ? startZoom : targetZoom);
                if (pool != null && pool.Count >= 2)
                {
                    var sched = new List<(double T, string Theme)>(n - 1);
                    int last = -1;
                    for (int k = 1; k < n; k++)
                    {
                        int idx;
                        do { idx = _videoRng.Next(pool.Count); } while (pool.Count > 1 && idx == last);
                        sched.Add((k / (double)n, pool[idx]));
                        last = idx;
                    }
                    _videoLegThemeSchedule = sched;
                }
            }

            Task.Run(() =>
            {
                _videoAnimLastTicks = Stopwatch.GetTimestamp();
                // A hold with an orbit must re-render every frame, so it runs
                // through VideoLoop at a fixed zoom (start == target) instead.
                if (morph != null)
                    MorphLoop(morph, seconds, cts.Token, reverse);
                else if (holdMotion && orbit == null)
                    RunSingleShotHold(motion, videoType, tCX, tCY, tz, seconds, cts.Token);
                else
                    VideoLoop(startCX, startCY, startZoom, targetCX, targetCY, targetZoom, seconds, cts.Token, reverse);
            }, cts.Token)
                .ContinueWith(t => FinishSingleShot(t), TaskScheduler.Default);
        }

        // #954 — single-shot Hold / Ken-Burns / Sweep: render the target once
        // (presented like a zoom frame), then reuse the slideshow's hold / sweep
        // legs. The held buffer is the calculator's raw colour buffer (not the
        // overlaid present), so Ken-Burns pans the fractal, not the watermark.
        private void RunSingleShotHold(VideoMotionKind motion, FractalType type,
                                       OdCoord cx, OdCoord cy, double zoom,
                                       double seconds, CancellationToken ct)
        {
            lock (_calcLock) _calcCts?.Cancel();
            BeginVideoLeg();
            if (motion == VideoMotionKind.Sweep && FractalMotionCapabilities.SupportsVideoRayReveal(type))
            {
                WithoutRays(() => RenderVideoFrame(cx, cy, zoom, ct));   // #1524 — the empty table first
                if (!ct.IsCancellationRequested) RunVideoRayReveal(type, seconds, ct);
                return;
            }
            RenderVideoFrame(cx, cy, zoom, ct);
            if (ct.IsCancellationRequested) return;

            if (motion == VideoMotionKind.Sweep)
            {
                RunVideoSweepHold(type, seconds, ct);
                return;
            }
            var alt = SelectAltCalculator(type);
            var cb = alt != null ? alt.ColorBuffer : _calculator.ColorBuffer;
            int w = alt?.Width ?? _calculator.Width, h = alt?.Height ?? _calculator.Height;
            var held = new uint[cb.Length];
            Array.Copy(cb, held, cb.Length);
            RunVideoHold(held, w, h, seconds, ct, kenBurnsOverride: motion == VideoMotionKind.KenBurns);
        }

        /// <inheritdoc/>
        public void StartSlideshow(VideoZoomRequest request)
        {
            if (_disposed || request == null || IsRunning) return;
            StopAnimationLookAhead();   // #2198 — the video owns the screen now
            if (_videoThemeService == null)
            {
                RaiseStatus("Video slideshow unavailable — theme service not attached.");
                return;
            }

            ApplySmoothing(request);
            double seconds = request.SlideshowSecondsOverride ?? VideoSlideshowSeconds;
            bool constantRate = request.IsConstantRate;
            bool reverse = request.IsReverse;

            // Apply the per-run iter-cap mode from the request and clear
            // per-tile prior-frame stats so each leg starts with all rows
            // at full MaxIterations.
            IterCapMode = request.IterCapMode;
            _bandStatsValid = false;
            _calculator.PerRowMaxIter = null;

            // Phase 5 animation config — captured for the per-leg picker.
            _videoAnimEnabled = request.EnableAnimations;
            _videoAnimIncluded = request.IncludedAnimations;
            _videoAnimFilter = request.FilterAnimations;
            _videoAnimRandomize = request.RandomizeAnimationsByFractalType;
            _videoAutoConstantDrift = request.AutoConstantDrift;
            _videoVaryConstantStart = request.VaryConstantStart;
            _videoVaryConstantSpeed = request.VaryConstantSpeed;
            _videoKenBurnsOnHold = request.KenBurnsOnHold;
            _videoSweepParamsOnHold = request.SweepParamsOnHold;
            _videoMotion = request.Motion;
            _videoOrbitDegrees = request.OrbitDegrees;
            _videoLegAnimators.Clear();

            // Region / theme restrictions for this run (#45).
            _videoIncludedRegions = request.IncludedRegions;
            _videoIncludedThemes = request.IncludedColorThemes;
            _videoFilterFractalTypes = request.FilterFractalTypes;
            _videoFilterQualityPresets = request.FilterQualityPresets;
            _videoRegionPick = request.RegionPick;
            _videoRegionThemes = request.RegionThemes;
            _videoRegionRng = FracturingFog.Slideshow.SlideshowPlaylist.RegionRandom(request.RandomSeed);

            _videoSlideshowRunning = true;
            string mode = reverse ? "reverse " : "";
            RaiseStatus(constantRate
                ? $"Video {mode}slideshow running (constant rate, min {seconds:F1}s)…"
                : $"Video {mode}slideshow running ({seconds:F1}s per leg)…");

            CancellationTokenSource cts;
            lock (_videoSlideshowLock)
            {
                _videoSlideshowCts?.Cancel();
                _videoSlideshowCts = new CancellationTokenSource();
                cts = _videoSlideshowCts;
            }

            Task.Run(() => VideoSlideshowLoop(seconds, constantRate, reverse, request.UseRegionWatermark, request.ThemeFadeEnabled, request.ThemesPerLeg, cts.Token), cts.Token)
                .ContinueWith(t =>
                {
                    _videoSlideshowRunning = false;
                    _videoTargetIterations = 0;
                    // Clear per-tile state so subsequent interactive
                    // Trigger()s see the calculator at its normal
                    // global-MaxIterations path.
                    _calculator.PerRowMaxIter = null;
                    _bandStatsValid = false;
                    _videoLegAnimators.Clear();
                    if (t.IsFaulted)
                        RaiseStatus($"Video slideshow error: {t.Exception?.InnerException?.Message}");
                    else
                        RaiseStatus("Video slideshow stopped.");
                    Stopped?.Invoke(this, EventArgs.Empty);
                }, TaskScheduler.Default);
        }

        /// <inheritdoc/>
        public void StartVideoTravel(
            System.Collections.Generic.IReadOnlyList<string> regionNames, double secondsPerLeg)
        {
            if (_disposed || regionNames == null || IsRunning) return;
            StopAnimationLookAhead();   // #2198 — the video owns the screen now

            // Resolve the course to concrete regions (skip unknown names), then
            // keep only video-zoomable, non-extreme types (the planner already
            // groups by one type, so this is a guard, not a mixer).
            var course = new List<FractalRegion>();
            foreach (var n in regionNames)
            {
                var r = FractalRegionLibrary.Instance.FindByName(n);
                if (r == null) continue;
                if (!FractalMotionCapabilities.SupportsVideoZoomLeg(r.FractalType)) continue;
                if (r.QualityPreset?.Tier >= QualityTier.Extreme) continue;
                course.Add(r);
            }
            if (course.Count < 1)
            {
                RaiseStatus("Video travel: no video-zoomable regions in the course.");
                return;
            }

            double legSecs = secondsPerLeg > 0 ? secondsPerLeg : 8.0;

            IterCapMode = FracturingFog.Models.VideoIterCapMode.Global;
            _bandStatsValid = false;
            _calculator.PerRowMaxIter = null;

            _videoSlideshowRunning = true;
            RaiseStatus($"Video travel: {course.Count} stops…");

            CancellationTokenSource cts;
            lock (_videoSlideshowLock)
            {
                _videoSlideshowCts?.Cancel();
                _videoSlideshowCts = new CancellationTokenSource();
                cts = _videoSlideshowCts;
            }

            Task.Run(() => VideoTravelLoop(course, legSecs, cts.Token), cts.Token)
                .ContinueWith(t =>
                {
                    _videoSlideshowRunning = false;
                    _videoTargetIterations = 0;
                    _calculator.PerRowMaxIter = null;
                    _bandStatsValid = false;
                    if (t.IsFaulted)
                        RaiseStatus($"Video travel error: {t.Exception?.InnerException?.Message}");
                    else
                        RaiseStatus("Video travel complete.");
                    Stopped?.Invoke(this, EventArgs.Empty);
                }, TaskScheduler.Default);
        }

        /// <inheritdoc/>
        public void Stop()
        {
            lock (_videoLock) _videoCts?.Cancel();
            lock (_videoSlideshowLock)
            {
                _videoSlideshowCts?.Cancel();
                _videoSlideshowLegCts?.Cancel();
            }
        }

        /// <inheritdoc/>
        public void SkipLeg()
        {
            lock (_videoSlideshowLock) _videoSlideshowLegCts?.Cancel();
            RaiseStatus("Video slideshow: skipping to next leg…");
        }

        // ──────────────────────────────────────────────────────────────────
        // Single-shot completion
        // ──────────────────────────────────────────────────────────────────

        private void FinishSingleShot(Task t)
        {
            _videoRunning = false;
            _videoLegAnimators.Clear();   // #954 — drop the run's orbit
            _videoTargetIterations = 0;
            // Restore vsync for interactive preview.
            try { _renderer.VSync = true; } catch { }
            _recordingActive = false;
            // Clear per-tile state so subsequent interactive Trigger()s
            // see the calculator at its normal global-MaxIterations path.
            _calculator.PerRowMaxIter = null;
            _bandStatsValid = false;

            if (t.IsCanceled) RaiseStatus("Video zoom cancelled.");
            else if (t.IsFaulted) RaiseStatus($"Video zoom error: {t.Exception?.InnerException?.Message}");
            else RaiseStatus($"Video zoom complete. zoom={_calculator.Zoom:G6}");

            Stopped?.Invoke(this, EventArgs.Empty);
        }

        // ──────────────────────────────────────────────────────────────────
        // Smoothing config
        // ──────────────────────────────────────────────────────────────────

        private void ApplySmoothing(VideoZoomRequest r)
        {
            int taaPct = Math.Clamp(r.TaaSmoothing, 0, 100);
            _videoTaaAlpha = (taaPct / 100.0) * VideoTaaAlphaCeiling;

            _videoBandDitherEnabled = r.BandDither;
            int ditherPct = Math.Clamp(r.BandDitherStrength, 0, 100);
            // 0..100 % → 0..1 iteration units (100 % blurs ~one iteration band).
            _videoBandDitherStrength = ditherPct / 100.0;
        }

        // ──────────────────────────────────────────────────────────────────
        // Stereo
        // ──────────────────────────────────────────────────────────────────

        // #110 / #1008 — true stereo is active when the target fractal is a 3D
        // raymarcher (the only family that can render a stereo eye) and
        // StereoMode.True is set with a positive eye separation. Reports the
        // packing so callers can size buffers / the recorder. Shared with the
        // live frame (RunFrameJobCalc) through StereoRender.WantsTrueStereo.
        private bool VideoStereoActive(out FracturingFog.Rendering.Lighting.StereoLayout layout)
        {
            layout = FracturingFog.Rendering.Lighting.StereoLayout.FullSbs;
            var fp = ViewState?.FractalParameters;
            if (fp != null
                && FracturingFog.Rendering.Lighting.StereoRender.WantsTrueStereo(ViewState!.Is3D, fp.Lighting))
            {
                layout = fp.Lighting.StereoLayout;
                return true;
            }
            return false;
        }

        // ──────────────────────────────────────────────────────────────────
        // Animation loop (background thread, synchronous)
        // ──────────────────────────────────────────────────────────────────

        private void VideoLoop(
            OdCoord cx0, OdCoord cy0, double z0,
            OdCoord cx1, OdCoord cy1, double z1,
            double seconds, CancellationToken ct, bool reverse)
        {
            // Cancel any in-flight ordinary calculation so it can't race our
            // per-frame Calculate calls.
            lock (_calcLock) _calcCts?.Cancel();

            BeginVideoLeg();

            // Reset the per-leg theme-fade tracker (caller seeds
            // _videoLegThemeSchedule before invoking VideoLoop).
            _videoLegThemeIdx = 0;
            _videoLegSw = Stopwatch.StartNew();

            // If a fade survived the previous leg (shouldn't, but guard) commit
            // it to its target so the new leg starts on a plain palette.
            if (_videoActiveFade != null && _videoActiveFadeTo != null)
                ColorMap = _videoActiveFadeTo;
            _videoActiveFade = null;
            _videoActiveFadeTo = null;

            double logZ0 = Math.Log(Math.Max(z0, 1e-12));
            double logZ1 = Math.Log(Math.Max(z1, 1e-12));

            bool centerMoves = !OdEqual(cx0, cx1) || !OdEqual(cy0, cy1);
            bool zoomChanges = z0 != z1;

            double panSecs = centerMoves && zoomChanges ? seconds * VideoPanFraction
                            : centerMoves ? seconds
                            : 0.0;
            double zoomSecs = seconds - panSecs;

            if (reverse)
            {
                // Zoom out first (at cx0/cy0), then pan at the shallow end.
                if (zoomSecs > 0.0 && !ct.IsCancellationRequested)
                {
                    var swZoom = Stopwatch.StartNew();
                    while (!ct.IsCancellationRequested)
                    {
                        double t = swZoom.Elapsed.TotalSeconds / zoomSecs;
                        bool last = t >= 1.0;
                        if (last) t = 1.0;
                        double te = t * t * (3.0 - 2.0 * t);
                        double zoom = Math.Exp(logZ0 + (logZ1 - logZ0) * te);
                        TryRunScheduledThemeFade(seconds, ct);
                        if (ct.IsCancellationRequested) break;
                        RenderVideoFrame(cx0, cy0, zoom, ct);
                        if (last) break;
                    }
                }
                if (panSecs > 0.0 && !ct.IsCancellationRequested)
                {
                    var swPan = Stopwatch.StartNew();
                    while (!ct.IsCancellationRequested)
                    {
                        double t = swPan.Elapsed.TotalSeconds / panSecs;
                        bool last = t >= 1.0;
                        if (last) t = 1.0;
                        double te = t * t * (3.0 - 2.0 * t);
                        OdCoord cx = OdLerp(cx0, cx1, te);
                        OdCoord cy = OdLerp(cy0, cy1, te);
                        TryRunScheduledThemeFade(seconds, ct);
                        if (ct.IsCancellationRequested) break;
                        RenderVideoFrame(cx, cy, z1, ct);
                        if (last) break;
                    }
                }
            }
            else
            {
                // #788 slice C — 3-phase dolly for far-apart, deep endpoints.
                // A straight pan at deep zoom flies sideways; instead zoom out to
                // a bridge level, pan across, then zoom back in. Auto-detected —
                // a classic (shallow) start never separates far enough to trigger
                // it, so ordinary forward zooms are unchanged.
                if (centerMoves && TryPlanDolly(cx0, cy0, z0, cx1, cy1, z1, out double zBridge))
                {
                    double outSecs = seconds * 0.30;
                    double panBridgeSecs = seconds * 0.40;
                    double inSecs = seconds - outSecs - panBridgeSecs;
                    RunZoomPhaseFrames(cx0, cy0, z0, zBridge, outSecs, seconds, ct);
                    if (!ct.IsCancellationRequested)
                        RunPanPhaseFrames(cx0, cy0, cx1, cy1, zBridge, panBridgeSecs, seconds, ct);
                    if (!ct.IsCancellationRequested)
                        RunZoomPhaseFrames(cx1, cy1, zBridge, z1, inSecs, seconds, ct);
                    return;
                }

                var sw = Stopwatch.StartNew();
                // Phase 1: pan to target CX/CY at the current zoom.
                if (panSecs > 0.0)
                {
                    while (!ct.IsCancellationRequested)
                    {
                        double t = sw.Elapsed.TotalSeconds / panSecs;
                        bool last = t >= 1.0;
                        if (last) t = 1.0;
                        double te = t * t * (3.0 - 2.0 * t);
                        OdCoord cx = OdLerp(cx0, cx1, te);
                        OdCoord cy = OdLerp(cy0, cy1, te);
                        TryRunScheduledThemeFade(seconds, ct);
                        if (ct.IsCancellationRequested) break;
                        RenderVideoFrame(cx, cy, z0, ct);
                        if (last) break;
                    }
                }
                // Phase 2: zoom in at target CX/CY (full QD precision).
                if (zoomSecs > 0.0 && !ct.IsCancellationRequested)
                {
                    var swZoom = Stopwatch.StartNew();
                    while (!ct.IsCancellationRequested)
                    {
                        double t = swZoom.Elapsed.TotalSeconds / zoomSecs;
                        bool last = t >= 1.0;
                        if (last) t = 1.0;
                        double te = t * t * (3.0 - 2.0 * t);
                        double zoom = Math.Exp(logZ0 + (logZ1 - logZ0) * te);
                        TryRunScheduledThemeFade(seconds, ct);
                        if (ct.IsCancellationRequested) break;
                        RenderVideoFrame(cx1, cy1, zoom, ct);
                        if (last) break;
                    }
                }
            }
        }

        // ── #1438: Julia morph legs ───────────────────────────────────────

        // "4 morph layers" / "4 morph layers (2 deeper ones are past 5E+27)".
        private static string MorphLayersText(FracturingFog.Abstractions.Explore.MorphFlight flight)
            => $"{flight.Layers} morph layer{(flight.Layers == 1 ? "" : "s")}"
             + (flight.SkippedLayers == 0 ? ""
                : $" ({flight.SkippedLayers} deeper one{(flight.SkippedLayers == 1 ? " is" : "s are")} past the video depth {QualityPreset.Ultra.ZoomMax:G2})");

        // The leg's iteration floor (the layers were first rendered with their own counts) and its
        // starting tier; ApplyVideoFrameState promotes the tier as a forward flight deepens.
        private void PrepareMorphLeg(FracturingFog.Abstractions.Explore.MorphFlight flight, bool reverse)
        {
            if (flight.Iterations > _videoTargetIterations) _videoTargetIterations = flight.Iterations;
            double startZoom = Math.Pow(10, reverse ? flight.EndZoomLog10 : flight.StartZoomLog10);
            QualityPreset natural = QualityPreset.Standard;
            foreach (var p in QualityPreset.All)
            {
                if (p.Tier >= QualityTier.Extreme) continue;   // #1861: and Unbounded
                if (p.ZoomMax >= startZoom) { natural = p; break; }
            }
            if (natural.Tier < QualityTier.Standard) natural = QualityPreset.Standard;
            // Reverse starts deep, so a richer authored tier (already seeded) wins, as a reverse zoom's.
            if (!reverse || natural.Tier > _videoQuality.Tier) _videoQuality = natural;
        }

        /// <summary>#1438 — fly through a Julia morph path's layers over <paramref name="seconds"/>
        /// (backwards when <paramref name="reverse"/>), resting at each. The flight is a pure function
        /// of the progress (MorphFlight), so --batch draws the same views.</summary>
        private void MorphLoop(FracturingFog.Abstractions.Explore.MorphFlight flight, double seconds, CancellationToken ct, bool reverse)
        {
            lock (_calcLock) _calcCts?.Cancel();
            BeginVideoLeg();
            _videoLegThemeIdx = 0;
            _videoLegSw = Stopwatch.StartNew();
            if (_videoActiveFade != null && _videoActiveFadeTo != null) ColorMap = _videoActiveFadeTo;
            _videoActiveFade = null;
            _videoActiveFadeTo = null;

            var sw = Stopwatch.StartNew();
            while (!ct.IsCancellationRequested)
            {
                double t = seconds > 0 ? sw.Elapsed.TotalSeconds / seconds : 1.0;
                bool last = t >= 1.0;
                double e = VideoMotionPlan.SmoothStep(t);
                var pose = flight.PoseAt(reverse ? 1.0 - e : e);
                TryRunScheduledThemeFade(seconds, ct);
                if (ct.IsCancellationRequested) break;
                var c = pose.Centre.ToDeep();
                RenderVideoFrame(OdCoord.From(c.Re), OdCoord.From(c.Im), pose.Zoom, ct);
                if (last) break;
            }
        }

        // #788 slice C — decide whether a forward zoom needs a 3-phase dolly and,
        // if so, at what bridge zoom to pan. Returns false (straight pan-then-zoom)
        // when the endpoints already fit within ~one view width at the shallower
        // end — which is always true for a classic (shallow) start.
        private static bool TryPlanDolly(
            OdCoord cx0, OdCoord cy0, double z0,
            OdCoord cx1, OdCoord cy1, double z1, out double zBridge)
        {
            zBridge = 0.0;
            // Planar separation; the Hi limb suffices for a coarse bridge level.
            double dx = cx1.Hi - cx0.Hi, dy = cy1.Hi - cy0.Hi;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist <= 0.0) return false;

            double shallow = Math.Min(z0, z1);
            if (shallow <= 0.0) return false;

            // World width visible at zoom z ≈ 3.5 / z (matches CurrentScale). If the
            // centres already fit within ~FitWidths view widths at the shallower
            // endpoint, a straight pan is fine.
            const double FitWidths = 1.2;
            if (dist <= FitWidths * (3.5 / shallow)) return false;

            // Bridge zoom where the separation spans ~FitWidths view widths.
            zBridge = Math.Clamp(3.5 * FitWidths / dist,
                QualityPreset.Draft.ZoomMin, shallow);
            return zBridge < shallow * 0.95;
        }

        // Eased zoom phase (zFrom → zTo) at a fixed centre, mirroring VideoLoop's
        // inline zoom loop. Used by the slice-C dolly.
        private void RunZoomPhaseFrames(
            OdCoord cx, OdCoord cy, double zFrom, double zTo,
            double phaseSecs, double legSeconds, CancellationToken ct)
        {
            if (phaseSecs <= 0.0 || ct.IsCancellationRequested) return;
            double logFrom = Math.Log(Math.Max(zFrom, 1e-12));
            double logTo = Math.Log(Math.Max(zTo, 1e-12));
            var sw = Stopwatch.StartNew();
            while (!ct.IsCancellationRequested)
            {
                double t = sw.Elapsed.TotalSeconds / phaseSecs;
                bool last = t >= 1.0;
                if (last) t = 1.0;
                double te = t * t * (3.0 - 2.0 * t);
                double zoom = Math.Exp(logFrom + (logTo - logFrom) * te);
                TryRunScheduledThemeFade(legSeconds, ct);
                if (ct.IsCancellationRequested) break;
                RenderVideoFrame(cx, cy, zoom, ct);
                if (last) break;
            }
        }

        // Eased pan phase at a fixed zoom, mirroring VideoLoop's inline pan loop.
        private void RunPanPhaseFrames(
            OdCoord cxFrom, OdCoord cyFrom, OdCoord cxTo, OdCoord cyTo,
            double zoom, double phaseSecs, double legSeconds, CancellationToken ct)
        {
            if (phaseSecs <= 0.0 || ct.IsCancellationRequested) return;
            var sw = Stopwatch.StartNew();
            while (!ct.IsCancellationRequested)
            {
                double t = sw.Elapsed.TotalSeconds / phaseSecs;
                bool last = t >= 1.0;
                if (last) t = 1.0;
                double te = t * t * (3.0 - 2.0 * t);
                OdCoord cx = OdLerp(cxFrom, cxTo, te);
                OdCoord cy = OdLerp(cyFrom, cyTo, te);
                TryRunScheduledThemeFade(legSeconds, ct);
                if (ct.IsCancellationRequested) break;
                RenderVideoFrame(cx, cy, zoom, ct);
                if (last) break;
            }
        }

        // Per-frame hook called before each RenderVideoFrame inside VideoLoop.
        // Walks past every elapsed schedule entry and starts a new fade for
        // the latest, then advances any in-flight fade's blend factor. Zoom
        // continues to advance normally — the fade rides along on the per-
        // pixel palette lookup instead of pausing the view.
        private void TryRunScheduledThemeFade(double legSeconds, CancellationToken ct)
        {
            AdvanceActiveFade();

            if (_videoLegThemeSchedule == null || _videoThemeService == null) return;
            if (_videoLegSw == null || legSeconds <= 0.0) return;

            double t = _videoLegSw.Elapsed.TotalSeconds / legSeconds;
            while (_videoLegThemeIdx < _videoLegThemeSchedule.Count
                && _videoLegThemeSchedule[_videoLegThemeIdx].T <= t)
            {
                var entry = _videoLegThemeSchedule[_videoLegThemeIdx++];
                if (ct.IsCancellationRequested) return;
                BeginVideoThemeFade(entry.Theme);
            }
        }

        // Capture the current host.ColorMap as "from", swap to the new theme's
        // map (which the host setter assigns), capture as "to", then install
        // a BlendedColorMap so subsequent Calculate() calls produce a per-pixel
        // lerp. T starts at 0; AdvanceActiveFade ticks it toward 1.
        private void BeginVideoThemeFade(string newTheme)
        {
            if (_videoThemeService == null) return;

            // Mid-fade arrival: commit prior fade to its target so we never
            // stack three palettes (the BlendedColorMap holds two).
            if (_videoActiveFade != null && _videoActiveFadeTo != null)
            {
                ColorMap = _videoActiveFadeTo;
                _videoActiveFade = null;
                _videoActiveFadeTo = null;
            }

            var fromMap = ColorMap;
            if (!_videoThemeService.ApplyThemeSilent(newTheme)) return;
            var toMap = ColorMap;
            if (fromMap == null || toMap == null || ReferenceEquals(fromMap, toMap)) return;

            // Push the new theme onto the host so the overlay watermark's
            // TopText follows the in-leg fade. ApplyThemeSilent only rebinds
            // the calculator's colour map; ThemeName is a separate label.
            ThemeName = newTheme;

            var blended = new BlendedColorMap(fromMap, toMap, 0f);
            ColorMap = blended;
            _videoActiveFade = blended;
            _videoActiveFadeTo = toMap;
            _videoActiveFadeStartSecs = _videoLegSw?.Elapsed.TotalSeconds ?? 0.0;

            // The leg-locked CDF was built against the from-palette's recolour
            // output. Invalidate so the next eq pass rebuilds against the
            // blended palette — keeps histogram mapping stable through the
            // transition.
            _videoLegCdfStale = true;
        }

        private void AdvanceActiveFade()
        {
            if (_videoActiveFade == null || _videoLegSw == null) return;
            double elapsed = _videoLegSw.Elapsed.TotalSeconds - _videoActiveFadeStartSecs;
            float t = (float)(elapsed / VideoThemeFadeSeconds);
            if (t >= 1f)
            {
                if (_videoActiveFadeTo != null) ColorMap = _videoActiveFadeTo;
                _videoActiveFade = null;
                _videoActiveFadeTo = null;
                return;
            }
            _videoActiveFade.T = t;
        }

        private void RenderVideoFrame(OdCoord cx, OdCoord cy, double zoom, CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return;

            // Finding C: ratchet iter cap based on prior-frame elapsed time
            // before applying view state. Caps engage on dense regions
            // (Feigenbaum point, minibrot fields) where the inner loop blows
            // through the frame budget; relax back to 1.0 when the budget
            // recovers. Skipped when iter is user-locked.
            // Phase 1: PerTile falls through to Global at runtime, so the
            // "iter cap active" predicate is mode != Off (and still gated by
            // the legacy master toggle + iter-not-locked + we have a prior
            // frame to measure against).
            bool capActive = VideoAdaptiveIterEnabled
                && IterCapMode != FracturingFog.Models.VideoIterCapMode.Off
                && !ViewState.IterLocked
                && _videoLastFrameMs > 0.0;
            if (capActive)
            {
                if (_videoLastFrameMs > VideoFrameBudgetMs * 1.5)
                    _videoIterCap *= VideoIterCapDown;
                else if (_videoLastFrameMs < VideoFrameBudgetMs * 0.9)
                    _videoIterCap *= VideoIterCapUp;
                if (_videoIterCap < VideoIterCapMin) _videoIterCap = VideoIterCapMin;
                else if (_videoIterCap > VideoIterCapMax) _videoIterCap = VideoIterCapMax;
            }
            else
            {
                _videoIterCap = 1.0;
            }

            var frameSw = Stopwatch.StartNew();

            ApplyVideoFrameState(cx, cy, zoom);
            if (ct.IsCancellationRequested) { _videoLastFrameMs = frameSw.Elapsed.TotalMilliseconds; return; }

            // Phase 5: advance the leg's animation AFTER the zoom-leg view
            // state so animation param mutations win on any (rare) conflict,
            // and BEFORE Calculate so the fresh params are what gets rendered.
            TickVideoLegAnimators();

            // Non-Mandelbrot fractals: dispatch to the alt calculator and upload
            // its buffer directly. Histogram-eq / TAA / dither read from the
            // Mandelbrot ColorBuffer and have no equivalent here, so they skip.
            IFractalCalculator? alt = SelectAltCalculator(ViewState.FractalType);
            if (alt != null)
            {
                SyncAltCalculatorForVideoFrame(alt);
                long calcStartA = ShowPerfHud ? Stopwatch.GetTimestamp() : 0;

                // #110 — stereo video. 3D raymarchers render via this alt path;
                // when stereo is on, render both eyes and present the composited
                // side-by-side buffer (so the instant recorder captures SBS).
                if (alt is FracturingFog.Interefaces.IStereoEyeCamera && VideoStereoActive(out var stLayout))
                {
                    uint[]? sbs = null;
                    var stFx = ViewState.FractalParameters.Lighting;
                    try
                    {
                        sbs = FracturingFog.Rendering.Lighting.StereoRender.RenderTrueStereo(alt, in stFx, ct);
                    }
                    catch (OperationCanceledException) { }
                    if (ShowPerfHud)
                        _perfStats.RecordCalc((Stopwatch.GetTimestamp() - calcStartA) * 1000.0 / Stopwatch.Frequency);
                    if (ct.IsCancellationRequested) return;

                    if (sbs != null)
                    {
                        // Same upload processing as the mono alt frame below
                        // (brightness / contrast / gamma / view transform are
                        // per-pixel) — previously skipped for SBS (#1008).
                        var (ow, oh) = FracturingFog.Rendering.Lighting.StereoRender
                            .OutputDims(alt.Width, alt.Height, stLayout);
                        UploadProcessedBuffer(sbs, ow, oh);
                    }
                    else
                    {
                        UploadProcessedBuffer(alt.ColorBuffer, alt.Width, alt.Height);
                    }
                    if (ShowPerfHud) _perfStats.RecordFrame(frameSw.Elapsed.TotalMilliseconds);
                    return;
                }

                // A per-frame skip (SkipLeg) or Stop cancels ct mid-Calculate;
                // the alt calculators run Parallel.For with the token, which
                // throws OCE. Swallow it and abandon the frame — VideoLoop's
                // next ct check exits the leg and the slideshow loop continues
                // to the next leg. Without this, the OCE propagates out and
                // faults the whole slideshow task (abrupt stop) — the bug was
                // reachable whenever a Julia/Phoenix/Glynn (alt-path) leg was
                // skipped, e.g. with constant-drift on (#801 smoke test).
                try { alt.Calculate(ct); }
                catch (OperationCanceledException) { return; }
                if (ShowPerfHud)
                    _perfStats.RecordCalc((Stopwatch.GetTimestamp() - calcStartA) * 1000.0 / Stopwatch.Frequency);
                if (ct.IsCancellationRequested) return;

                // #145 — Adaptive HE on escape-time alt zoom legs (Julia,
                // BurningShip, Tricorn, Multibrot, Phoenix, Magnet1/2, Glynn,
                // Spider), through the same leg-locked CDF machinery so the
                // mapping stays flicker-free across the leg. 3D raymarch alts
                // (the stereo path above) don't implement the capability.
                int eqA = ViewState.HistogramEq;
                if (eqA > 0 && alt is FracturingFog.Interefaces.ISupportsHistogramEq heAlt)
                {
                    double strengthA = eqA / 100.0;
                    double ditherA = _videoBandDitherEnabled ? _videoBandDitherStrength : 0.0;
                    if (_videoLegAnimators.Count > 0) _videoLegCdfStale = true;
                    EnsureVideoLegCdf(heAlt, alt.MaxIterations);
                    if (_videoLegCdf != null)
                    {
                        heAlt.ApplyHistogramEqualizationWithCdf(
                            _videoLegCdf, _videoLegCdfBins, _videoLegCdfMaxIter,
                            strengthA, ditherA,
                            out long escA, out long satA);
                        if (escA > 0
                            && satA > escA * VideoCdfSaturationRebuildFraction)
                        {
                            _videoLegCdfStale = true;
                        }
                    }
                    else
                    {
                        heAlt.ApplyHistogramEqualization(strengthA);
                    }
                }
                UploadProcessedBuffer(alt.ColorBuffer, alt.Width, alt.Height);
                if (ShowPerfHud) _perfStats.RecordFrame(frameSw.Elapsed.TotalMilliseconds);
                return;
            }

            long calcStart = ShowPerfHud ? Stopwatch.GetTimestamp() : 0;
            // As above: swallow a mid-Calculate cancel (skip / stop) so it
            // abandons the frame instead of faulting the slideshow task.
            try { _calculator.Calculate(ct); }
            catch (OperationCanceledException) { return; }
            if (ShowPerfHud)
            {
                _perfStats.RecordCalc((Stopwatch.GetTimestamp() - calcStart) * 1000.0 / Stopwatch.Frequency);
                // Phase 1.b GPU split sample.
                if (_gpuKernel != null
                    && _calculator.UseGpuCompute
                    && !_calculator.IsHighPrecisionActive)
                {
                    _perfStats.RecordGpuDispatch(_gpuKernel.LastDispatchMs);
                    _perfStats.RecordGpuReadback(_gpuKernel.LastReadbackMs);
                }
                if (_gpuKernel?.LastGpuStageTimes is { } gst   // #1329
                    && ((_calculator.UseGpuCompute && !_calculator.IsHighPrecisionActive) || _calculator.LastFrameUsedGpuPerturbation))
                    _perfStats.RecordGpuStages(gst);
            }
            if (ct.IsCancellationRequested) return;

            // Phase 2: sample band-dwell stats from the freshly-filled
            // IterationBuffer so the next frame's ApplyVideoFrameState can
            // build a per-row cap. Early-outs internally when IterCapMode !=
            // PerTile.
            SampleBandDwellStats();

            // Adaptive contrast via the leg-locked CDF so the histogram mapping
            // is identical across all frames of the leg (else the palette
            // assignment for the same complex point flickers as the view zooms).
            // Band-edge dither folds into the same recolor sweep.
            double ditherIter = _videoBandDitherEnabled ? _videoBandDitherStrength : 0.0;
            int eq = ViewState.HistogramEq;
            if (eq > 0)
            {
                double strength = eq / 100.0;
                // Animated legs mutate params every frame → the histogram
                // shifts, so the leg-locked CDF must rebuild each frame.
                if (_videoLegAnimators.Count > 0) _videoLegCdfStale = true;
                EnsureVideoLegCdf(_calculator, _calculator.MaxIterations);
                if (_videoLegCdf != null)
                {
                    _calculator.ApplyHistogramEqualizationWithCdf(
                        _videoLegCdf, _videoLegCdfBins, _videoLegCdfMaxIter,
                        strength, ditherIter,
                        out long escapedCount, out long saturatedCount);
                    if (escapedCount > 0
                        && saturatedCount > escapedCount * VideoCdfSaturationRebuildFraction)
                    {
                        _videoLegCdfStale = true;
                    }
                }
                else
                {
                    _calculator.ApplyHistogramEqualization(strength);
                    if (ditherIter > 0.0) _calculator.ApplyBandDitherRecolor(ditherIter);
                }
            }
            else if (ditherIter > 0.0)
            {
                _calculator.ApplyBandDitherRecolor(ditherIter);
            }

            // #1902 — the flat view's 2D SSAO, after the adaptive contrast / band dither as
            // in batch and scene video (#1448). Before the temporal blend, so each frame
            // blends with the previous frame as it was shown (with its SSAO).
            FracturingFog.Rendering.Lighting.ScreenSpacePost.ApplySsao2D(_calculator, ViewState?.FractalParameters);

            // Temporal reprojection blend (skipped on frame 0 of a leg).
            // Also skipped for animated legs: reprojection maps by complex
            // coordinate and assumes only pan/zoom moved, so animating a
            // per-type param would ghost the previous frame's geometry.
            if (_videoLegAnimators.Count == 0)
                BlendWithPrevFrameInPlace();

            UploadProcessedBuffer(_calculator.ColorBuffer, _calculator.Width, _calculator.Height);

            // Capture this frame for the next iteration's reprojection.
            StashCurrentFrameAsPrev();

            _videoLastFrameMs = frameSw.Elapsed.TotalMilliseconds;
            if (ShowPerfHud) _perfStats.RecordFrame(_videoLastFrameMs);
        }

        // Builds the per-leg CDF on the first frame; refreshes after a >5%
        // MaxIterations shift (tier auto-promote) or a saturation stale flag.
        // #145 — parameterized on the HE source so escape-time alt calculators
        // share the same leg-locked CDF machinery (flicker-free across a zoom
        // leg) as the Mandelbrot path. The Mandelbrot caller passes _calculator.
        private void EnsureVideoLegCdf(
            FracturingFog.Interefaces.ISupportsHistogramEq source, int curMax)
        {
            bool needRebuild = _videoLegCdf == null
                || _videoLegCdfMaxIter <= 0
                || _videoLegCdfStale
                || Math.Abs(curMax - _videoLegCdfMaxIter) > _videoLegCdfMaxIter * 0.05;
            if (!needRebuild) return;

            if (source.BuildHistogramCdf(out double[]? cdf, out int bins, out int srcMax))
            {
                _videoLegCdf = cdf;
                _videoLegCdfBins = bins;
                _videoLegCdfMaxIter = srcMax;
                _videoLegCdfStale = false;
            }
            else
            {
                _videoLegCdf = null;
                _videoLegCdfBins = 0;
                _videoLegCdfMaxIter = 0;
                _videoLegCdfStale = false;
            }
        }

        // Smoothstep falloff from 1.0 at zoom ≤ fadeStart to 0.0 at zoom ≥
        // fadeEnd, interpolated in log10(zoom). Attenuates the TAA alpha so
        // deep-zoom frames don't accumulate bilinear low-pass blur.
        private double ComputeTaaZoomFalloff(double zoom)
        {
            double fadeStart = _videoTaaDeepZoomFadeStart;
            double fadeEnd = _videoTaaDeepZoomFadeEnd;
            if (fadeEnd <= fadeStart) return zoom < fadeStart ? 1.0 : 0.0;
            if (zoom <= fadeStart) return 1.0;
            if (zoom >= fadeEnd) return 0.0;
            double logStart = Math.Log10(fadeStart);
            double logEnd = Math.Log10(fadeEnd);
            double t = (Math.Log10(zoom) - logStart) / (logEnd - logStart);
            if (t < 0.0) t = 0.0; else if (t > 1.0) t = 1.0;
            double s = 1.0 - t;
            return s * s * (3.0 - 2.0 * s);
        }

        private void BeginVideoLeg()
        {
            // #1013 — a new leg (often a new fractal) gets a fresh autostereogram
            // pattern + depth history; applied on the upload side (its gate owns
            // the sequence).
            _autostereoSeqResetPending = true;
            _videoLegCdf = null;
            _videoLegCdfBins = 0;
            _videoLegCdfMaxIter = 0;
            _videoLegCdfStale = false;
            _videoPrevColorBuffer = null;
            _videoPrevHasFrame = false;
            _videoPrevWidth = 0;
            _videoPrevHeight = 0;
        }

        // For each pixel of the current ColorBuffer, derive its complex-plane
        // coordinate from the current view, transform it into the previous
        // frame's pixel space, bilinearly sample the prev frame, clamp to the
        // local 3×3 neighborhood of the fresh frame, and alpha-blend back in.
        private void BlendWithPrevFrameInPlace()
        {
            if (!_videoPrevHasFrame) return;
            uint[]? prev = _videoPrevColorBuffer;
            if (prev == null) return;

            int w = _calculator.Width;
            int h = _calculator.Height;
            if (w <= 0 || h <= 0) return;
            if (w != _videoPrevWidth || h != _videoPrevHeight) return;
            var cur = _calculator.ColorBuffer;
            int total = w * h;
            if (cur.Length != total || prev.Length != total) return;

            if (_videoBlendScratch == null || _videoBlendScratch.Length != total)
                _videoBlendScratch = new uint[total];
            Array.Copy(cur, _videoBlendScratch, total);
            var src = _videoBlendScratch;

            double curScale = (3.5 / Math.Max(w, h)) / _calculator.Zoom;
            double curCx = _calculator.CenterX + _calculator.CenterXLo
                         + _calculator.CenterX2 + _calculator.CenterX3;
            double curCy = _calculator.CenterY + _calculator.CenterYLo
                         + _calculator.CenterY2 + _calculator.CenterY3;
            double halfW = (w - 1) * 0.5;
            double halfH = (h - 1) * 0.5;

            double prevScale = (3.5 / Math.Max(_videoPrevWidth, _videoPrevHeight)) / _videoPrevZoom;
            if (prevScale <= 0.0) return;
            double invPrevScale = 1.0 / prevScale;
            double prevCx = _videoPrevCenterX + _videoPrevCenterXLo
                          + _videoPrevCenterX2 + _videoPrevCenterX3;
            double prevCy = _videoPrevCenterY + _videoPrevCenterYLo
                          + _videoPrevCenterY2 + _videoPrevCenterY3;
            double prevHalfW = (_videoPrevWidth - 1) * 0.5;
            double prevHalfH = (_videoPrevHeight - 1) * 0.5;

            double alpha = _videoTaaAlpha * ComputeTaaZoomFalloff(_calculator.Zoom);
            if (alpha <= 0.0) return;
            double oneMinus = 1.0 - alpha;
            int prevW = _videoPrevWidth;
            int prevLastX = prevW - 1;
            int prevLastY = _videoPrevHeight - 1;

            Parallel.For(0, h, y =>
            {
                double cIm = curCy + (y - halfH) * curScale;
                int rowBase = y * w;
                for (int x = 0; x < w; x++)
                {
                    double cRe = curCx + (x - halfW) * curScale;
                    double px = (cRe - prevCx) * invPrevScale + prevHalfW;
                    double py = (cIm - prevCy) * invPrevScale + prevHalfH;
                    if (px < 0.0 || py < 0.0 || px > prevLastX || py > prevLastY) continue;

                    int x0 = (int)px;
                    int y0 = (int)py;
                    int x1 = x0 + 1; if (x1 > prevLastX) x1 = prevLastX;
                    int y1 = y0 + 1; if (y1 > prevLastY) y1 = prevLastY;
                    double fx = px - x0;
                    double fy = py - y0;

                    uint c00 = prev[y0 * prevW + x0];
                    uint c10 = prev[y0 * prevW + x1];
                    uint c01 = prev[y1 * prevW + x0];
                    uint c11 = prev[y1 * prevW + x1];

                    double w00 = (1.0 - fx) * (1.0 - fy);
                    double w10 = fx * (1.0 - fy);
                    double w01 = (1.0 - fx) * fy;
                    double w11 = fx * fy;

                    double pb = (c00 & 0xFFu) * w00 + (c10 & 0xFFu) * w10
                              + (c01 & 0xFFu) * w01 + (c11 & 0xFFu) * w11;
                    double pg = ((c00 >> 8) & 0xFFu) * w00 + ((c10 >> 8) & 0xFFu) * w10
                              + ((c01 >> 8) & 0xFFu) * w01 + ((c11 >> 8) & 0xFFu) * w11;
                    double pr = ((c00 >> 16) & 0xFFu) * w00 + ((c10 >> 16) & 0xFFu) * w10
                              + ((c01 >> 16) & 0xFFu) * w01 + ((c11 >> 16) & 0xFFu) * w11;
                    double pa = ((c00 >> 24) & 0xFFu) * w00 + ((c10 >> 24) & 0xFFu) * w10
                              + ((c01 >> 24) & 0xFFu) * w01 + ((c11 >> 24) & 0xFFu) * w11;

                    int idx = rowBase + x;
                    uint c = src[idx];
                    double cb = c & 0xFFu;
                    double cg = (c >> 8) & 0xFFu;
                    double cr = (c >> 16) & 0xFFu;
                    double ca = (c >> 24) & 0xFFu;

                    // 3×3 neighborhood clamp of the fresh frame.
                    int xm = x > 0 ? x - 1 : 0;
                    int xp = x < w - 1 ? x + 1 : w - 1;
                    int ym = y > 0 ? y - 1 : 0;
                    int yp = y < h - 1 ? y + 1 : h - 1;
                    int rowM = ym * w;
                    int rowP = yp * w;
                    uint s00 = src[rowM + xm], s10 = src[rowM + x], s20 = src[rowM + xp];
                    uint s01 = src[rowBase + xm], s21 = src[rowBase + xp];
                    uint s02 = src[rowP + xm], s12 = src[rowP + x], s22 = src[rowP + xp];

                    uint nbMinB = c & 0xFFu, nbMaxB = nbMinB;
                    uint nbMinG = (c >> 8) & 0xFFu, nbMaxG = nbMinG;
                    uint nbMinR = (c >> 16) & 0xFFu, nbMaxR = nbMinR;
                    uint nbMinA = (c >> 24) & 0xFFu, nbMaxA = nbMinA;

                    uint nbV, nbB, nbG, nbR, nbA;
                    nbV = s00;
                    nbB = nbV & 0xFFu; nbG = (nbV >> 8) & 0xFFu; nbR = (nbV >> 16) & 0xFFu; nbA = (nbV >> 24) & 0xFFu;
                    if (nbB < nbMinB) nbMinB = nbB; else if (nbB > nbMaxB) nbMaxB = nbB;
                    if (nbG < nbMinG) nbMinG = nbG; else if (nbG > nbMaxG) nbMaxG = nbG;
                    if (nbR < nbMinR) nbMinR = nbR; else if (nbR > nbMaxR) nbMaxR = nbR;
                    if (nbA < nbMinA) nbMinA = nbA; else if (nbA > nbMaxA) nbMaxA = nbA;
                    nbV = s10;
                    nbB = nbV & 0xFFu; nbG = (nbV >> 8) & 0xFFu; nbR = (nbV >> 16) & 0xFFu; nbA = (nbV >> 24) & 0xFFu;
                    if (nbB < nbMinB) nbMinB = nbB; else if (nbB > nbMaxB) nbMaxB = nbB;
                    if (nbG < nbMinG) nbMinG = nbG; else if (nbG > nbMaxG) nbMaxG = nbG;
                    if (nbR < nbMinR) nbMinR = nbR; else if (nbR > nbMaxR) nbMaxR = nbR;
                    if (nbA < nbMinA) nbMinA = nbA; else if (nbA > nbMaxA) nbMaxA = nbA;
                    nbV = s20;
                    nbB = nbV & 0xFFu; nbG = (nbV >> 8) & 0xFFu; nbR = (nbV >> 16) & 0xFFu; nbA = (nbV >> 24) & 0xFFu;
                    if (nbB < nbMinB) nbMinB = nbB; else if (nbB > nbMaxB) nbMaxB = nbB;
                    if (nbG < nbMinG) nbMinG = nbG; else if (nbG > nbMaxG) nbMaxG = nbG;
                    if (nbR < nbMinR) nbMinR = nbR; else if (nbR > nbMaxR) nbMaxR = nbR;
                    if (nbA < nbMinA) nbMinA = nbA; else if (nbA > nbMaxA) nbMaxA = nbA;
                    nbV = s01;
                    nbB = nbV & 0xFFu; nbG = (nbV >> 8) & 0xFFu; nbR = (nbV >> 16) & 0xFFu; nbA = (nbV >> 24) & 0xFFu;
                    if (nbB < nbMinB) nbMinB = nbB; else if (nbB > nbMaxB) nbMaxB = nbB;
                    if (nbG < nbMinG) nbMinG = nbG; else if (nbG > nbMaxG) nbMaxG = nbG;
                    if (nbR < nbMinR) nbMinR = nbR; else if (nbR > nbMaxR) nbMaxR = nbR;
                    if (nbA < nbMinA) nbMinA = nbA; else if (nbA > nbMaxA) nbMaxA = nbA;
                    nbV = s21;
                    nbB = nbV & 0xFFu; nbG = (nbV >> 8) & 0xFFu; nbR = (nbV >> 16) & 0xFFu; nbA = (nbV >> 24) & 0xFFu;
                    if (nbB < nbMinB) nbMinB = nbB; else if (nbB > nbMaxB) nbMaxB = nbB;
                    if (nbG < nbMinG) nbMinG = nbG; else if (nbG > nbMaxG) nbMaxG = nbG;
                    if (nbR < nbMinR) nbMinR = nbR; else if (nbR > nbMaxR) nbMaxR = nbR;
                    if (nbA < nbMinA) nbMinA = nbA; else if (nbA > nbMaxA) nbMaxA = nbA;
                    nbV = s02;
                    nbB = nbV & 0xFFu; nbG = (nbV >> 8) & 0xFFu; nbR = (nbV >> 16) & 0xFFu; nbA = (nbV >> 24) & 0xFFu;
                    if (nbB < nbMinB) nbMinB = nbB; else if (nbB > nbMaxB) nbMaxB = nbB;
                    if (nbG < nbMinG) nbMinG = nbG; else if (nbG > nbMaxG) nbMaxG = nbG;
                    if (nbR < nbMinR) nbMinR = nbR; else if (nbR > nbMaxR) nbMaxR = nbR;
                    if (nbA < nbMinA) nbMinA = nbA; else if (nbA > nbMaxA) nbMaxA = nbA;
                    nbV = s12;
                    nbB = nbV & 0xFFu; nbG = (nbV >> 8) & 0xFFu; nbR = (nbV >> 16) & 0xFFu; nbA = (nbV >> 24) & 0xFFu;
                    if (nbB < nbMinB) nbMinB = nbB; else if (nbB > nbMaxB) nbMaxB = nbB;
                    if (nbG < nbMinG) nbMinG = nbG; else if (nbG > nbMaxG) nbMaxG = nbG;
                    if (nbR < nbMinR) nbMinR = nbR; else if (nbR > nbMaxR) nbMaxR = nbR;
                    if (nbA < nbMinA) nbMinA = nbA; else if (nbA > nbMaxA) nbMaxA = nbA;
                    nbV = s22;
                    nbB = nbV & 0xFFu; nbG = (nbV >> 8) & 0xFFu; nbR = (nbV >> 16) & 0xFFu; nbA = (nbV >> 24) & 0xFFu;
                    if (nbB < nbMinB) nbMinB = nbB; else if (nbB > nbMaxB) nbMaxB = nbB;
                    if (nbG < nbMinG) nbMinG = nbG; else if (nbG > nbMaxG) nbMaxG = nbG;
                    if (nbR < nbMinR) nbMinR = nbR; else if (nbR > nbMaxR) nbMaxR = nbR;
                    if (nbA < nbMinA) nbMinA = nbA; else if (nbA > nbMaxA) nbMaxA = nbA;

                    if (pb < nbMinB) pb = nbMinB; else if (pb > nbMaxB) pb = nbMaxB;
                    if (pg < nbMinG) pg = nbMinG; else if (pg > nbMaxG) pg = nbMaxG;
                    if (pr < nbMinR) pr = nbMinR; else if (pr > nbMaxR) pr = nbMaxR;
                    if (pa < nbMinA) pa = nbMinA; else if (pa > nbMaxA) pa = nbMaxA;

                    uint ob = (uint)(cb * oneMinus + pb * alpha + 0.5);
                    uint og = (uint)(cg * oneMinus + pg * alpha + 0.5);
                    uint or = (uint)(cr * oneMinus + pr * alpha + 0.5);
                    uint oa = (uint)(ca * oneMinus + pa * alpha + 0.5);
                    if (ob > 255) ob = 255;
                    if (og > 255) og = 255;
                    if (or > 255) or = 255;
                    if (oa > 255) oa = 255;
                    cur[idx] = (oa << 24) | (or << 16) | (og << 8) | ob;
                }
            });
        }

        private void StashCurrentFrameAsPrev()
        {
            int w = _calculator.Width;
            int h = _calculator.Height;
            int n = w * h;
            if (n <= 0) return;

            if (_videoPrevColorBuffer == null || _videoPrevColorBuffer.Length != n)
                _videoPrevColorBuffer = new uint[n];
            Array.Copy(_calculator.ColorBuffer, _videoPrevColorBuffer, n);

            _videoPrevWidth = w;
            _videoPrevHeight = h;
            _videoPrevCenterX = _calculator.CenterX;
            _videoPrevCenterXLo = _calculator.CenterXLo;
            _videoPrevCenterX2 = _calculator.CenterX2;
            _videoPrevCenterX3 = _calculator.CenterX3;
            _videoPrevCenterY = _calculator.CenterY;
            _videoPrevCenterYLo = _calculator.CenterYLo;
            _videoPrevCenterY2 = _calculator.CenterY2;
            _videoPrevCenterY3 = _calculator.CenterY3;
            _videoPrevZoom = _calculator.Zoom;
            _videoPrevHasFrame = true;
        }

        // Per-limb lerp — sum(lerp(a_i,b_i,t)) == lerp(sum a, sum b, t). #1323: all
        // eight limbs, and the ends exact: a_i + (b_i − a_i)·1 rounds when the limbs'
        // magnitudes differ, so the last frame missed the target's low limbs.
        private static OdCoord OdLerp(OdCoord a, OdCoord b, double t) => t <= 0 ? a : t >= 1 ? b : new(
            a.Hi + (b.Hi - a.Hi) * t,
            a.Lo + (b.Lo - a.Lo) * t,
            a.X2 + (b.X2 - a.X2) * t,
            a.X3 + (b.X3 - a.X3) * t,
            a.X4 + (b.X4 - a.X4) * t,
            a.X5 + (b.X5 - a.X5) * t,
            a.X6 + (b.X6 - a.X6) * t,
            a.X7 + (b.X7 - a.X7) * t);

        private static bool OdEqual(OdCoord a, OdCoord b) => a == b;

        // #1323 — all sixteen centre limbs into the calculator.
        private static void WriteCentre(MandelbrotCalculator c, OdCoord cx, OdCoord cy)
        {
            c.CenterX = cx.Hi; c.CenterXLo = cx.Lo; c.CenterX2 = cx.X2; c.CenterX3 = cx.X3;
            c.CenterX4 = cx.X4; c.CenterX5 = cx.X5; c.CenterX6 = cx.X6; c.CenterX7 = cx.X7;
            c.CenterY = cy.Hi; c.CenterYLo = cy.Lo; c.CenterY2 = cy.X2; c.CenterY3 = cy.X3;
            c.CenterY4 = cy.X4; c.CenterY5 = cy.X5; c.CenterY6 = cy.X6; c.CenterY7 = cy.X7;
        }

        // Pushes view state for one video frame into ViewState + the calculator
        // and auto-promotes the quality preset (upward only) as the zoom crosses
        // a tier boundary. All four limbs flow through so deep targets land on
        // the correct pixel.
        /// <summary>Sample average IterationBuffer dwell across each tile
        /// band (vertical row range). Called after each successful Calculate
        /// in the SP path so the next frame's ApplyVideoFrameState can build
        /// a per-row maxIter cap from the stats. Cheap — one stride read per
        /// band, not every row.</summary>
        private void SampleBandDwellStats()
        {
            if (IterCapMode != FracturingFog.Models.VideoIterCapMode.PerTile)
                return;
            int h = _calculator.Height;
            int w = _calculator.Width;
            if (h <= 0 || w <= 0) return;
            int[] iters = _calculator.IterationBuffer;
            if (iters.Length < h * w) return;

            if (_bandAvgDwell == null || _bandAvgDwell.Length != TileBands)
                _bandAvgDwell = new double[TileBands];

            // Multi-row band averaging. Sample BandRowsPerBand evenly-spaced
            // rows per band at samplesPerBand strides per row. Reduces band-
            // stat noise when a single mid-band row happens to lie on a
            // narrow filament — the cap on the whole band would otherwise
            // chase that one row's escape count. Cost stays predictable:
            // O(TileBands * BandRowsPerBand * samplesPerBand) per frame.
            // For 8 bands × 4 rows/band × 32 samples = 1024 IterationBuffer
            // reads per frame — well under 0.1 ms at any sane Height/Width.
            const int samplesPerBand = 32;
            const int BandRowsPerBand = 4;
            int sampleStride = Math.Max(1, w / samplesPerBand);
            // Optional exponential moving average over time for additional
            // smoothing: new = (1 - emaAlpha) * prior + emaAlpha * frameAvg.
            // Picked so a stat fully refreshes over ~5 frames — fast enough
            // to track region changes during a zoom but slow enough that a
            // single noisy frame doesn't whip the cap.
            const double emaAlpha = 0.40;
            bool emaApplies = _bandStatsValid;
            for (int b = 0; b < TileBands; b++)
            {
                int yStart = (int)((long)b * h / TileBands);
                int yEnd = (int)((long)(b + 1) * h / TileBands);
                if (yEnd <= yStart) yEnd = yStart + 1;
                if (yEnd > h) yEnd = h;
                long sum = 0;
                int n = 0;
                // Evenly distribute BandRowsPerBand probes across this band's
                // y-range. Off-by-one safe: rowK = yStart + (k+0.5)*span/rows.
                int span = yEnd - yStart;
                int rowsThisBand = Math.Min(BandRowsPerBand, span);
                for (int k = 0; k < rowsThisBand; k++)
                {
                    int yProbe = yStart + (int)(((long)(2 * k + 1) * span) / (2 * rowsThisBand));
                    if (yProbe >= h) yProbe = h - 1;
                    int rowBase = yProbe * w;
                    for (int x = 0; x < w; x += sampleStride)
                    {
                        sum += iters[rowBase + x];
                        n++;
                    }
                }
                double frameAvg = n > 0 ? (double)sum / n : 0.0;
                _bandAvgDwell[b] = emaApplies
                    ? (1.0 - emaAlpha) * _bandAvgDwell[b] + emaAlpha * frameAvg
                    : frameAvg;
            }
            _bandStatsValid = true;
        }

        /// <summary>Build the per-row maxIter cap array from the prior-frame
        /// band stats. Caller must have set _bandStatsValid and supplied
        /// _bandAvgDwell. Returns null when stats are unavailable so the
        /// calculator falls back to its global MaxIterations.</summary>
        private int[]? BuildPerRowMaxIterCap(int height, int maxIter)
        {
            if (!_bandStatsValid || _bandAvgDwell == null) return null;
            if (height <= 0 || maxIter <= 0) return null;

            if (_perRowMaxIterPool == null || _perRowMaxIterPool.Length < height)
                _perRowMaxIterPool = new int[height];

            // Per-band cap from interior-fraction smoothstep. Bands with avg
            // dwell well below 0.5*maxIter keep full quality; bands above
            // 0.9*maxIter floor at TileMinCapMult. Caps are computed once per
            // band then broadcast to every row in the band.
            Span<int> bandCap = stackalloc int[TileBands];
            for (int b = 0; b < TileBands; b++)
            {
                double frac = _bandAvgDwell[b] / maxIter;
                double t = (frac - TileInteriorLo) / (TileInteriorHi - TileInteriorLo);
                if (t < 0.0) t = 0.0; else if (t > 1.0) t = 1.0;
                t = t * t * (3.0 - 2.0 * t);  // smoothstep
                double mult = 1.0 + (TileMinCapMult - 1.0) * t;
                int cap = (int)(maxIter * mult);
                if (cap < 64) cap = 64;
                bandCap[b] = cap;
            }
            for (int y = 0; y < height; y++)
            {
                int b = (int)((long)y * TileBands / height);
                if (b >= TileBands) b = TileBands - 1;
                _perRowMaxIterPool[y] = bandCap[b];
            }
            return _perRowMaxIterPool;
        }

        // Resolve a single-shot video target region by name and load its
        // fractal type, source-compiled equation (Sandbox / UserEquation /
        // UserBulb), per-family 2D params, and 3D camera baseline onto the
        // shared ViewState so the zoom renders the region's fractal. Mirrors
        // the equation half of HostColorThemeService.LoadRegionFractalParams
        // and SceneVideoRenderer.LoadRegionParams; compiles into the same alt
        // calculators the video loop dispatches to (SelectAltCalculator). No-op
        // when the name doesn't resolve. Runs on the UI thread before the loop.
        private void LoadTargetRegionForVideo(string regionName)
        {
            var region = FractalRegionLibrary.Instance.FindByName(regionName);
            if (region == null) return;

            ViewState.FractalType = region.FractalType;
            var p = ViewState.FractalParameters;
            if (p == null) return;

            // #27 Phase 0 — stamp user-code provenance; a cross-user imported
            // region's inline raw-C# source is refused by the gate. Local-store
            // sources below re-mark Interactive.
            p.UserCodeOrigin = region.ExternalOrigin
                ? FracturingFog.Security.UserCodeOrigin.ExternalFile
                : FracturingFog.Security.UserCodeOrigin.Interactive;

            if (region.FractalType == FractalType.UserEquation
                && !string.IsNullOrWhiteSpace(region.UserEquationName))
            {
                var entry = UserEquationStore.Instance.GetByName(region.UserEquationName);
                if (entry != null)
                {
                    entry.ApplyTo(p);   // #1088 — source, name, CalcGen flag
                    p.UserCodeOrigin = FracturingFog.Security.UserCodeOrigin.Interactive;
                    CompileUserEquation(entry.Source);
                }
            }
            else if (region.FractalType == FractalType.Sandbox
                && !string.IsNullOrWhiteSpace(region.SandboxName))
            {
                var entry = SandboxEquationStore.Instance.GetByName(region.SandboxName);
                if (entry != null)
                {
                    p.SandboxSource = entry.Source;
                    p.SandboxName = entry.Name;
                    CompileSandbox(entry.Source);
                }
            }
            else if (region.FractalType == FractalType.UserBulb)
            {
                string? source = null;
                var entry = !string.IsNullOrWhiteSpace(region.UserBulbName)
                    ? UserBulbStore.Instance.GetByName(region.UserBulbName)
                    : null;
                if (entry != null)
                {
                    source = entry.Source;
                    p.UserBulbSource = entry.Source;
                    p.UserBulbName = entry.Name;
                    p.UserCodeOrigin = FracturingFog.Security.UserCodeOrigin.Interactive;
                }
                else if (!string.IsNullOrWhiteSpace(region.UserBulbSource))
                {
                    source = region.EffectiveUserBulbSource();   // #1100
                    p.UserBulbSource = source;
                    p.UserBulbName = region.UserBulbName;
                }
                if (region.UserBulbCameraDistance > 0)
                {
                    p.UserBulbCameraDistance = region.UserBulbCameraDistance;
                    p.UserBulbCameraTheta = region.UserBulbCameraTheta;
                    p.UserBulbCameraPhi = region.UserBulbCameraPhi;
                    // #2307 — the region's old light direction is not applied: it never rendered (the
                    // light is Light 1 of Lighting, restored by the region's Lighting snapshot).
                }
                if (!string.IsNullOrWhiteSpace(source))
                    CompileUserBulb(source);
            }

            // P1 (#91) — overlay the snapshotted 2D per-family params (Julia
            // constant, Newton exponent, Apollonian knobs, …). #960: the family's
            // params are reset to defaults first, so legacy regions (null Params)
            // and fields omitted at their default don't inherit live values.
            region.ApplyFamilyParams(p);
            // Relief 3D snapshot (null = leave current relief alone).
            region.Relief3D?.ApplyTo(p);
        }

        // #788 slices A/B — resolve the start point of a forward zoom. A chosen
        // start region (slice B) wins over "current view" (slice A); either falls
        // back to the classic full view (returns false) on a miss / type mismatch.
        // Runs on the UI thread inside StartVideo, before LoadTargetRegionForVideo
        // mutates ViewState, so the current-view capture is the live framing.
        private bool TryResolveForwardStart(
            VideoZoomRequest request, out OdCoord startCX, out OdCoord startCY, out double startZoom)
        {
            startCX = default; startCY = default; startZoom = 0.0;

            if (!string.IsNullOrEmpty(request.StartRegionName))
            {
                var region = FractalRegionLibrary.Instance.FindByName(request.StartRegionName);
                if (region == null)
                {
                    RaiseStatus($"Start region '{request.StartRegionName}' not found — starting from the classic view.");
                    return false;
                }
                // The zoom renders one fractal (the target's); a start region of a
                // different type has meaningless coordinates here.
                FractalType targetType = ResolveTargetFractalType(request);
                if (region.FractalType != targetType)
                {
                    RaiseStatus($"Start region '{region.Name}' is {region.FractalType}, target is {targetType} — starting from the classic view.");
                    return false;
                }
                startCX = OdCoord.RegionX(region);
                startCY = OdCoord.RegionY(region);
                startZoom = region.Zoom > 0 ? region.Zoom : FractalViewState.DefaultZoom;
                return true;
            }

            if (request.StartFromCurrentView)
            {
                startCX = OdCoord.ViewX(ViewState);
                startCY = OdCoord.ViewY(ViewState);
                startZoom = ViewState.Zoom;
                return true;
            }

            return false;
        }

        // Target type = the picked target region's type, or the live fractal when
        // the zoom was driven from raw coords. Used by the start-region guard.
        private FractalType ResolveTargetFractalType(VideoZoomRequest request)
        {
            if (!string.IsNullOrEmpty(request.TargetRegionName))
            {
                var tr = FractalRegionLibrary.Instance.FindByName(request.TargetRegionName);
                if (tr != null) return tr.FractalType;
            }
            return ViewState.FractalType;
        }

        // Seed the tier from the start depth (as reverse does) so a deep starting
        // view/region doesn't begin at Standard and pop upward; honour the live
        // calculator's tier when it is already richer.
        private void SeedForwardStartQuality(double startZoom)
        {
            QualityPreset natural = QualityPreset.Standard;
            foreach (var p in QualityPreset.All)
            {
                if (p.Tier >= QualityTier.Extreme) continue;   // #1861: and Unbounded
                if (p.ZoomMax >= startZoom) { natural = p; break; }
            }
            _videoQuality = natural;
            if (_calculator?.Quality != null
                && _calculator.Quality.Tier > _videoQuality.Tier
                && _calculator.Quality.Tier < QualityTier.Extreme)
                _videoQuality = _calculator.Quality;
        }

        private void ApplyVideoFrameState(OdCoord cx, OdCoord cy, double zoom)
        {
            QualityPreset target = _videoQuality;
            double cap = QualityPreset.Ultra.ZoomMax;
            if (zoom > cap) zoom = cap;

            if (zoom > _videoQuality.ZoomMax)
            {
                foreach (var p in QualityPreset.All)
                {
                    if (p.Tier >= QualityTier.Extreme) continue;   // #1861: and Unbounded
                    if (p.ZoomMax >= zoom) { target = p; break; }
                }
                if (target.Tier != _videoQuality.Tier) _videoQuality = target;
            }

            double clampedZoom = Math.Clamp(zoom, _videoQuality.ZoomMin, _videoQuality.ZoomMax);

            var s = ViewState;
            s.SetCenter(new DeepComplex(cx.ToOD(), cy.ToOD()));   // #1323: all sixteen limbs
            s.Zoom = clampedZoom;
            s.Quality = _videoQuality;

            WriteCentre(_calculator, cx, cy);
            _calculator.Zoom = clampedZoom;
            _calculator.Quality = _videoQuality;

            if (s.IterLocked)
            {
                _calculator.MaxIterations = s.LockedIterations;
                // Per-tile not used in iter-locked mode — user picked an
                // exact iteration count and we honour that for every row.
                _calculator.PerRowMaxIter = null;
            }
            else
            {
                int formula = _videoQuality.ComputeIterations(clampedZoom);
                // Finding C: apply adaptive cap (set by RenderVideoFrame from
                // prior-frame elapsed) ONLY to the formula-derived count.
                // The authored region iter floor (_videoTargetIterations) is
                // then taken as a hard lower bound — otherwise a 0.40 cap
                // shrinks the floor too, so deep frames render with 40% of
                // the iter budget the region was authored for and the start
                // of a reverse zoom (or the end of a forward zoom) collapses
                // into in-set black.
                if (VideoAdaptiveIterEnabled
                    && IterCapMode != FracturingFog.Models.VideoIterCapMode.Off
                    && _videoIterCap < VideoIterCapMax)
                {
                    int capped = (int)(formula * _videoIterCap);
                    if (capped < 64) capped = 64;
                    formula = capped;
                }
                int it = formula;
                if (_videoTargetIterations > it) it = _videoTargetIterations;
                _calculator.MaxIterations = it;
                // Phase 2: PerTile mode builds a per-row cap array from
                // prior-frame band stats. SP path honours it directly; HP
                // perturbation paths (DD/QD) still use MaxIterations.
                _calculator.PerRowMaxIter =
                    IterCapMode == FracturingFog.Models.VideoIterCapMode.PerTile
                        ? BuildPerRowMaxIterCap(_calculator.Height, it)
                        : null;
            }
        }

        // Pushes alt-calculator view state from _calculator + applies the
        // type-specific parameters. Mirrors the alt block in Trigger().
        private void SyncAltCalculatorForVideoFrame(IFractalCalculator alt)
        {
            alt.CenterX = _calculator.CenterX;
            alt.CenterY = _calculator.CenterY;
            if (alt is IDeepCentre deep) deep.SetDeepCentre(DeepCentreOf(_calculator), _calculator.CenterExact);   // #1906
            alt.Zoom = _calculator.Zoom;
            if (alt is IDeepZoom dz && FracturingFog.ViewState.ZoomLog.BeyondDouble(_calculator.ZoomLog10)) dz.SetZoomLog10(_calculator.ZoomLog10);   // #1921
            alt.MaxIterations = _calculator.MaxIterations;
            alt.Quality = _calculator.Quality;
            alt.ColorMap = _calculator.ColorMap;
            // Phase 2.1: alt-calcs that expose PerRowMaxIter (today:
            // EscapeTimeCalculator) get the same per-row cap array the main
            // Mandelbrot path uses. Generated calcs in Calculators/Generated/
            // are template-driven and don't honour per-row caps yet — extend
            // CalculatorGen + regenerate to enable.
            if (alt is EscapeTimeCalculator etPerRow)
                etPerRow.PerRowMaxIter = _calculator.PerRowMaxIter;
            HandParametersTo(alt);   // #2392 — the live view's list
            switch (alt)
            {
                case FracturingFog.Calculators.Generated.MandelbrotZ2Calculator gz2:
                    gz2.UsePerturbation = true;
                    gz2.UseBla          = true;
                    break;
                case FracturingFog.Calculators.Generated.MandelbrotZ3Calculator gz3:
                    gz3.UsePerturbation = true;
                    gz3.UseBla          = true;
                    break;
                case FracturingFog.Calculators.Generated.MandelbrotZ4Calculator gz4:
                    gz4.UsePerturbation = true;
                    gz4.UseBla          = true;
                    break;
                case FracturingFog.Calculators.Generated.MandelbrotZ5Calculator gz5:
                    gz5.UsePerturbation = true;
                    gz5.UseBla          = true;
                    break;
            }
        }

        // ──────────────────────────────────────────────────────────────────
        // Video slideshow (Mandelbrot-only legs, cross-faded)
        // ──────────────────────────────────────────────────────────────────

        // Intersect a theme list with the preset's IncludedColorThemes set.
        // Null set = no restriction (return input unchanged). An active set
        // that matches nothing returns an empty list (caller falls back to the
        // run pool); the run pool itself going empty stops the slideshow.
        private static IReadOnlyList<string>? ApplyVideoThemeFilter(
            IReadOnlyList<string>? input, HashSet<string>? included)
        {
            if (input == null || included == null) return input;
            var filtered = new List<string>(input.Count);
            foreach (var n in input)
                if (included.Contains(n)) filtered.Add(n);
            return filtered;
        }

        // 2D legs need real plane depth to be worth a zoom.
        private const double SlideshowMinRegionZoom = 5.0;

        /// <summary>
        /// Can the video slideshow play this region? Multi-type pool (#91, #93,
        /// #94): every zoomable-2D (P1), raymarched-3D (P3) and non-spatial hold
        /// (P4) family — the region snapshots its per-family params + 3D camera
        /// baseline (RegionFractalParams), so Julia/Newton/Glynn/… and
        /// Mandelbulb/Mandelbox/KIFS/… legs reconstruct the authored look.
        /// Extreme-tier regions are left out; 2D legs need a zoom above
        /// <see cref="SlideshowMinRegionZoom"/> (3D camera-fly and static-hold legs
        /// don't zoom the plane). #2082: public so the Slideshow form's Up next
        /// strip previews exactly this pool.
        /// </summary>
        public static bool IsVideoSlideshowEligible(FractalRegion r) => IsVideoSlideshowEligible(r, VideoMotionMode.Auto);

        /// <summary>#1438 — the pool for a given motion: Julia morph plays only regions with a saved
        /// morph path that has a layer within the video depth (deeper layers are left out, so an
        /// Extreme region with one still plays).</summary>
        public static bool IsVideoSlideshowEligible(FractalRegion r, VideoMotionMode motion)
        {
            ArgumentNullException.ThrowIfNull(r);
            if (motion == VideoMotionMode.JuliaMorph)
                return FractalMotionCapabilities.SupportsVideoZoomLeg(r.FractalType)
                    && r.BuildMorphFlight(QualityPreset.Ultra.ZoomMax) != null;
            bool zoom2D = FractalMotionCapabilities.SupportsVideoZoomLeg(r.FractalType);
            bool camera3D = FractalMotionCapabilities.SupportsVideoCameraLeg(r.FractalType);
            bool hold = FractalMotionCapabilities.SupportsVideoHoldLeg(r.FractalType);
            if (!zoom2D && !camera3D && !hold) return false;
            if (r.QualityPreset?.Tier >= QualityTier.Extreme) return false;
            if (zoom2D && r.Zoom <= SlideshowMinRegionZoom) return false;
            return true;
        }

        /// <summary>#2082 — playlist rows (name, fractal type, quality) for regions.</summary>
        public static List<FracturingFog.Slideshow.SlideshowRegionInfo> VideoSlideshowRows(IEnumerable<FractalRegion> regions)
        {
            var rows = new List<FracturingFog.Slideshow.SlideshowRegionInfo>();
            foreach (var r in regions)
                rows.Add(new FracturingFog.Slideshow.SlideshowRegionInfo(r.Name, r.FractalType.ToString(), r.QualityPreset?.Name ?? string.Empty));
            return rows;
        }

        private void VideoSlideshowLoop(double seconds, bool constantRate, bool reverse, bool useRegionWatermark, bool themeFadeEnabled, int themesPerLegRequested, CancellationToken ct)
        {
            var svc = _videoThemeService;
            if (svc == null) return;

            // Preset restrictions (#45), read through the shared playlist filter
            // (#2082) so the Slideshow form's Up next strip shows this pool. A
            // restriction that is present but matches nothing is authoritative —
            // the leg pool goes empty and the loop stops rather than cycling
            // regions the user excluded (an empty hand-pick included).
            var incThemes = (_videoIncludedThemes is { Count: > 0 })
                ? new HashSet<string>(_videoIncludedThemes, StringComparer.OrdinalIgnoreCase) : null;
            var filterCfg = new FracturingFog.Models.SlideshowConfig
            {
                RegionPick = _videoRegionPick,
                IncludedRegions = _videoIncludedRegions != null ? new List<string>(_videoIncludedRegions) : new List<string>(),
                FilterFractalTypes = _videoFilterFractalTypes != null ? new List<string>(_videoFilterFractalTypes) : new List<string>(),
                FilterQualityPresets = _videoFilterQualityPresets != null ? new List<string>(_videoFilterQualityPresets) : new List<string>(),
            };
            var eligible = new List<FractalRegion>();
            foreach (var r in FractalRegionLibrary.Instance.SlideshowRegionsFor(_videoMotion))
                if (IsVideoSlideshowEligible(r, _videoMotion)) eligible.Add(r);
            var keep = new HashSet<string>(
                FracturingFog.Slideshow.SlideshowPlaylist.FilterRegions(VideoSlideshowRows(eligible), filterCfg),
                StringComparer.Ordinal);
            var regions = eligible.FindAll(r => keep.Contains(r.Name));
            var regionNames = regions.ConvertAll(r => r.Name);
            var regionBag = new ShuffleBag<string>(n => _videoRegionRng.Next(n), StringComparer.Ordinal);

            if (regions.Count == 0 && _videoMotion == VideoMotionMode.JuliaMorph)
            {
                RaiseStatus("Julia morph slideshow: no region in the pool has a saved morph path. Save one from Discover (Julia morph, Save).");
                return;
            }

            var themes = ApplyVideoThemeFilter(svc.EnumerateThemeNames(), incThemes);
            if (regions.Count == 0 || themes == null || themes.Count == 0)
            {
                RaiseStatus("Video slideshow: no regions/themes match the active filter.");
                return;
            }

            int lastTheme = -1;
            double ultraMax = QualityPreset.Ultra.ZoomMax;
            double draftMin = QualityPreset.Draft.ZoomMin;
            double defZoom = FractalViewState.DefaultZoom;
            double logStart = Math.Log(defZoom);

            double minLogRange = double.MaxValue;
            if (constantRate)
            {
                foreach (var r in regions)
                {
                    double rtz = Math.Clamp(r.Zoom, draftMin, ultraMax);
                    double range = Math.Log(rtz) - logStart;
                    if (range > 0 && range < minLogRange) minLogRange = range;
                }
                double minFloor = Math.Log(SlideshowMinRegionZoom / defZoom);
                if (minLogRange < minFloor) minLogRange = minFloor;
                if (minLogRange == double.MaxValue || minLogRange <= 0)
                    constantRate = false;
            }

            while (!ct.IsCancellationRequested)
            {
                CancellationTokenSource legCts;
                lock (_videoSlideshowLock)
                {
                    _videoSlideshowLegCts?.Dispose();
                    _videoSlideshowLegCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    legCts = _videoSlideshowLegCts;
                }
                var legCt = legCts.Token;

                // #2082 — the engines' shuffle bag (every region once per cycle, no
                // back-to-back) from the seeded region RNG, so a fixed seed plays the
                // order the Slideshow form's Up next strip shows.
                string regionName = regionBag.Draw(regionNames);
                var region = regions.Find(r => string.Equals(r.Name, regionName, StringComparison.Ordinal)) ?? regions[0];

                // When the user asked the video slideshow to honour each
                // region's embedded watermark, swap it in before the leg's
                // pre-render so the very first composited frame already
                // carries the right branding.
                if (useRegionWatermark)
                    ActiveWatermark = region.EmbeddedWatermark;

                double tz = Math.Clamp(region.Zoom, draftMin, ultraMax);

                // #93 (P3) — raymarched-3D camera-fly leg. Every 3D calculator
                // derives its camera distance as CameraDistance / Zoom, so a
                // log-lerp of Zoom flies the camera. The leg dollies from a wide
                // establishing shot (camera CameraLegEstablishingFactor× farther)
                // to the authored framing. The region's plane zoom is meaningless
                // for the dolly, so use a fixed authored floor (max with tz honours
                // any real push a region saved). No plane pan — center is pinned.
                bool isCameraLeg = FractalMotionCapabilities.SupportsVideoCameraLeg(region.FractalType);
                double camAuthoredZoom = 0.0, camWideZoom = 0.0;
                if (isCameraLeg)
                    (camWideZoom, camAuthoredZoom) = VideoMotionPlan.CameraDolly(tz);   // shared with batch (#947)

                // #94 (P4) — non-spatial static-hold leg. Plane zoom is a no-op
                // for these families, so render the authored frame once and hold
                // it (cross-fading in/out like a zoom leg) instead of a broken
                // zoom. No per-frame recompute — safe for the slow generators
                // (Flame, DLA, Buddhabrot).
                bool isHoldLeg = FractalMotionCapabilities.SupportsVideoHoldLeg(region.FractalType);

                // #1438 — Julia morph leg: the flight through the region's saved path.
                var morphLeg = _videoMotion == VideoMotionMode.JuliaMorph ? region.BuildMorphFlight(ultraMax) : null;
                if (morphLeg != null) tz = Math.Pow(10, morphLeg.EndZoomLog10);

                // #954 — explicit motion override (Auto keeps the routing above and
                // the Ken-Burns / animate-hold toggles). Resolved per family, so e.g.
                // Zoom on a non-spatial region becomes Ken-Burns; Zoom on 2D / 3D is
                // the family's own zoom / camera leg.
                bool legKenBurns = _videoKenBurnsOnHold;
                bool legSweep = _videoSweepParamsOnHold;
                if (_videoMotion != VideoMotionMode.Auto)
                {
                    switch (VideoMotionPlan.Resolve(region.FractalType, _videoMotion, out _, hasMorphPath: morphLeg != null))
                    {
                        case VideoMotionKind.Hold:
                            isHoldLeg = true; isCameraLeg = false; legKenBurns = false; legSweep = false; break;
                        case VideoMotionKind.KenBurns:
                            isHoldLeg = true; isCameraLeg = false; legKenBurns = true; legSweep = false; break;
                        case VideoMotionKind.Sweep:
                            isHoldLeg = true; isCameraLeg = false; legKenBurns = false; legSweep = true; break;
                    }
                }

                // #806 — Buddhabrot progressive-accumulation leg develops from
                // black instead of the usual full pre-render, so skip the (full,
                // expensive) pre-render Calculate below and fade into black; the
                // accumulation then builds the image up batch by batch.
                bool isBuddhaAccumLeg = isHoldLeg && legSweep
                    && FractalMotionCapabilities.SupportsVideoBuddhaAccumulation(region.FractalType);
                // #1524 — Billiard Rays' Sweep leg: fade to the table without rays, then draw them.
                bool isRayReveal = isHoldLeg && legSweep
                    && FractalMotionCapabilities.SupportsVideoRayReveal(region.FractalType);

                // Per-leg palette pool capped at the leg's deep endpoint, then
                // narrowed to the preset's included themes (#45). Empty after
                // filtering ⇒ fall back to the run's full (already-filtered) pool.
                var legThemes = ApplyVideoThemeFilter(svc.EnumerateThemeNamesForZoom(tz), incThemes);
                if (legThemes == null || legThemes.Count == 0) legThemes = themes;
                if (_videoRegionThemes)   // #2082 — "Region's own" themes
                    legThemes = FracturingFog.Slideshow.SlideshowPlaylist.ThemesForRegion(legThemes, region.CuratedThemes);
                if (legThemes.Count != themes.Count) lastTheme = -1;
                int ti;
                do { ti = _videoRng.Next(legThemes.Count); }
                while (legThemes.Count > 1 && ti == lastTheme);
                lastTheme = ti;
                string theme = legThemes[ti];

                double legSeconds = seconds;
                if (constantRate && !isCameraLeg)
                {
                    double logRange = Math.Log(tz) - logStart;
                    if (logRange > 0) legSeconds = seconds * (logRange / minLogRange);
                    if (legSeconds < seconds) legSeconds = seconds;
                }

                // Snapshot the on-screen frame to cross-fade into the new leg.
                var oldLegBuf = SnapshotFrame(out int snapW, out int snapH);

                // Set up the leg's starting view. Multi-type (#91): honour the
                // region's own fractal type and overlay its snapshotted
                // per-family params so zoomable-2D non-Mandelbrot legs
                // reconstruct the exact look (Julia constant, Newton exponent,
                // Apollonian knobs, …). The pool filter above guarantees the
                // type is zoomable-2D and not user-code. Params is null for
                // Mandelbrot + default-suffices families (no-op). Theme is
                // applied silently below (no present — we cross-fade explicitly).
                ViewState.FractalType = region.FractalType;
                region.ApplyFamilyParams(ViewState.FractalParameters);   // #960 authoritative
                region.Relief3D?.ApplyTo(ViewState.FractalParameters);
                _videoTargetIterations = region.Iterations;

                if (isHoldLeg)
                {
                    // #94 — static-hold leg: render at the region's authored view
                    // and hold; no zoom/pan. Quality = authored preset floored to
                    // the natural-for-authored-zoom tier (same rule as reverse).
                    region.CopyCentreTo(ViewState);   // #1833: limbs, and the exact centre where the region has one
                    ViewState.Zoom = tz;

                    QualityPreset natural = QualityPreset.Standard;
                    foreach (var p in QualityPreset.All)
                    {
                        if (p.Tier >= QualityTier.Extreme) continue;   // #1861: and Unbounded
                        if (p.ZoomMax >= tz) { natural = p; break; }
                    }
                    QualityPreset authored = region.QualityPreset ?? natural;
                    if (authored.Tier >= QualityTier.Extreme) authored = natural;
                    _videoQuality = authored.Tier > natural.Tier ? authored : natural;
                }
                else if (isCameraLeg)
                {
                    // #93 — camera-fly leg: plane center is pinned to the region's
                    // (raymarch ignores plane pan), and the start zoom is the wide
                    // establishing value (forward) or the authored framing (reverse
                    // ends wide). region.Params.ApplyTo above already restored the
                    // 3D camera baseline (distance/theta/phi + slice) that Zoom
                    // dollies against. Quality = authored preset, floored to the
                    // natural-for-authored-zoom tier.
                    region.CopyCentreTo(ViewState);   // #1833: limbs, and the exact centre where the region has one
                    ViewState.Zoom = reverse ? camAuthoredZoom : camWideZoom;

                    QualityPreset natural = QualityPreset.Standard;
                    foreach (var p in QualityPreset.All)
                    {
                        if (p.Tier >= QualityTier.Extreme) continue;   // #1861: and Unbounded
                        if (p.ZoomMax >= camAuthoredZoom) { natural = p; break; }
                    }
                    QualityPreset authored = region.QualityPreset ?? natural;
                    if (authored.Tier >= QualityTier.Extreme) authored = natural;
                    _videoQuality = authored.Tier > natural.Tier ? authored : natural;
                }
                else if (morphLeg != null)
                {
                    // #1438 — the leg's first view; a reverse leg starts at the deepest layer.
                    _videoQuality = QualityPreset.Standard;
                    if (reverse && region.QualityPreset is { Tier: < QualityTier.Extreme } rq) _videoQuality = rq;
                    PrepareMorphLeg(morphLeg, reverse);
                    morphLeg.PoseAt(reverse ? 1.0 : 0.0).ApplyTo(ViewState);
                }
                else if (reverse)
                {
                    region.CopyCentreTo(ViewState);   // #1833: limbs, and the exact centre where the region has one
                    ViewState.Zoom = tz;

                    // Natural-for-zoom acts as a floor; authored region preset
                    // wins when richer so the played-back leg matches the
                    // standalone region view (a region authored at Ultra with
                    // a zoom in the High range otherwise downgrades).
                    QualityPreset natural = QualityPreset.Standard;
                    foreach (var p in QualityPreset.All)
                    {
                        if (p.Tier >= QualityTier.Extreme) continue;   // #1861: and Unbounded
                        if (p.ZoomMax >= tz) { natural = p; break; }
                    }
                    QualityPreset authored = region.QualityPreset ?? natural;
                    if (authored.Tier >= QualityTier.Extreme) authored = natural;
                    _videoQuality = authored.Tier > natural.Tier ? authored : natural;
                }
                else
                {
                    ViewState.SetCenter(new DeepComplex(new OD(FractalViewState.DefaultCenterX), new OD(FractalViewState.DefaultCenterY)));   // #1323: all sixteen limbs
                    ViewState.Zoom = defZoom;
                    _videoQuality = QualityPreset.Standard;
                }
                ViewState.Quality = _videoQuality;

                // Push the start state into the calculator for the pre-render.
                _calculator.CenterX = ViewState.CenterX;
                _calculator.CenterXLo = ViewState.CenterXLo;
                _calculator.CenterX2 = ViewState.CenterX2;
                _calculator.CenterX3 = ViewState.CenterX3;
                _calculator.CenterY = ViewState.CenterY;
                _calculator.CenterYLo = ViewState.CenterYLo;
                _calculator.CenterY2 = ViewState.CenterY2;
                _calculator.CenterY3 = ViewState.CenterY3;
                _calculator.CenterX4 = ViewState.CenterX4; _calculator.CenterX5 = ViewState.CenterX5; _calculator.CenterX6 = ViewState.CenterX6; _calculator.CenterX7 = ViewState.CenterX7;
                _calculator.CenterY4 = ViewState.CenterY4; _calculator.CenterY5 = ViewState.CenterY5; _calculator.CenterY6 = ViewState.CenterY6; _calculator.CenterY7 = ViewState.CenterY7;
                _calculator.Zoom = ViewState.Zoom;
                _calculator.Quality = _videoQuality;
                if (ViewState.IterLocked)
                    _calculator.MaxIterations = ViewState.LockedIterations;
                else
                {
                    int it = _videoQuality.ComputeIterationsLog10(ViewState.ZoomLog10);   // #1836
                    if (reverse && region.Iterations > it) it = region.Iterations;
                    _calculator.MaxIterations = it;
                }

                svc.ApplyThemeSilent(theme);
                // Push region + theme labels onto the host so the overlay
                // compositor's watermark top line carries the current leg's
                // identity (default path renders "{RegionName} - {ThemeName}").
                // Without this the slideshow's first composited frame — and
                // every subsequent frame until a theme cross-fade fires —
                // has an empty TopText and the watermark renders only the
                // program/version sub-line.
                RegionName = region.Name;
                ThemeName = theme;

                // Phase 5 — resolve + materialise this leg's animation (no-op
                // when EnableAnimations is off or nothing is compatible).
                BuildVideoLegAnimators(svc, region);

                // P2 (#92) — for a zoomable-2D leg whose family carries a
                // natural complex constant (Julia c, Phoenix p, Glynn c) that
                // no authored animation is already driving, synthesise a gentle
                // default constant-path drift so the leg breathes instead of a
                // plain point-zoom. No-op for Mandelbrot / other families and
                // when the constant is already animated.
                MaybeAddDefaultConstantDrift(region, legSeconds);

                // #954 — optional 3D orbit on camera legs (independent of the
                // animations opt-in). A non-empty animator set also disables TAA
                // reprojection + the leg CDF, which assume pan/zoom-only motion.
                if (isCameraLeg && OrbitLegAnimator.TryBuild(
                        region.FractalType, ViewState.FractalParameters, _videoOrbitDegrees, legSeconds) is { } orbit)
                {
                    _videoLegAnimators.Add(orbit);
                    _videoAnimLastTicks = Stopwatch.GetTimestamp();
                }

                // Build the in-leg theme-fade schedule from the user's
                // ThemeFadeEnabled checkbox + ThemesPerLeg setting. Schedule
                // swaps fire at t = k / themesPerLeg for k = 1..N-1. Disabled
                // checkbox or themesPerLeg ≤ 1 = no in-leg theme rotation
                // (the leg's starting theme renders for the full duration).
                _videoLegThemeSchedule = null;
                _videoLegThemeIdx = 0;
                int themesPerLeg = Math.Clamp(themesPerLegRequested, 1, 12);
                if (themeFadeEnabled && themesPerLeg >= 2 && legThemes.Count >= 2)
                {
                    var schedule = new List<(double T, string Theme)>(themesPerLeg - 1);
                    int prev = ti;
                    for (int k = 1; k < themesPerLeg; k++)
                    {
                        int next;
                        do { next = _videoRng.Next(legThemes.Count); }
                        while (legThemes.Count > 1 && next == prev);
                        schedule.Add((k / (double)themesPerLeg, legThemes[next]));
                        prev = next;
                    }
                    _videoLegThemeSchedule = schedule;
                }

                RaiseStatus($"Video {(reverse ? "reverse " : "")}slideshow: {region.Name}  •  {theme}  ({legSeconds:F1}s"
                    + (morphLeg != null ? $", {MorphLayersText(morphLeg)})" : ")"));

                if (ct.IsCancellationRequested) break;
                if (legCt.IsCancellationRequested) continue;

                // Pre-render the leg's starting frame. Mandelbrot path applies
                // eq + dither so the fade target matches the live look. Multi-
                // type (#91): a non-Mandelbrot leg renders through its alt
                // calculator instead (eq / dither read the Mandelbrot buffer and
                // have no equivalent there, so they're skipped — matches the
                // per-frame alt path in RenderVideoFrame).
                int eqSnapshot = ViewState.HistogramEq;
                double ditherStr = _videoBandDitherEnabled ? _videoBandDitherStrength : 0.0;
                uint[] newLegBuf;
                try
                {
                    IFractalCalculator? altPre = isBuddhaAccumLeg ? null : SelectAltCalculator(ViewState.FractalType);
                    if (isBuddhaAccumLeg)
                    {
                        // Fade into black; RunVideoBuddhaHold develops the image up.
                        int nn = _calculator.Width * _calculator.Height;
                        newLegBuf = new uint[nn];
                        for (int i = 0; i < nn; i++) newLegBuf[i] = 0xFF000000u;
                    }
                    else if (altPre != null)
                    {
                        SyncAltCalculatorForVideoFrame(altPre);
                        if (isRayReveal) WithoutRays(() => altPre.Calculate(legCt));
                        else altPre.Calculate(legCt);
                        // #145 — escape-time alt leg-start fade target gets HE so
                        // it matches the live look (per-frame build; the leg-
                        // locked CDF establishes on the first RenderVideoFrame).
                        if (eqSnapshot > 0
                            && altPre is FracturingFog.Interefaces.ISupportsHistogramEq hePre)
                            hePre.ApplyHistogramEqualization(eqSnapshot / 100.0);
                        var cb = altPre.ColorBuffer;
                        newLegBuf = new uint[cb.Length];
                        Array.Copy(cb, newLegBuf, cb.Length);
                    }
                    else
                    {
                        _calculator.Calculate(legCt);
                        if (eqSnapshot > 0) _calculator.ApplyHistogramEqualization(eqSnapshot / 100.0);
                        if (ditherStr > 0.0) _calculator.ApplyBandDitherRecolor(ditherStr);
                        var cb = _calculator.ColorBuffer;
                        newLegBuf = new uint[cb.Length];
                        Array.Copy(cb, newLegBuf, cb.Length);
                    }
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested) break;
                    continue;
                }

                if (ct.IsCancellationRequested) break;
                if (legCt.IsCancellationRequested) continue;

                // Cross-fade prev-leg final frame → new-leg start frame.
                if (oldLegBuf.Length == newLegBuf.Length && oldLegBuf.Length > 0
                    && snapW == _calculator.Width && snapH == _calculator.Height)
                {
                    const int legFadeSteps = 24;
                    const int legFadeStepMs = 80; // ~1.9 s
                    VideoCrossFade(oldLegBuf, newLegBuf, legFadeSteps, legFadeStepMs, legCt);
                }
                else
                {
                    PresentBuffer(newLegBuf, _calculator.Width, _calculator.Height);
                }

                if (ct.IsCancellationRequested) break;
                if (legCt.IsCancellationRequested) continue;

                if (isHoldLeg)
                {
                    // #94 — non-spatial static-hold: the authored frame is already
                    // on screen (cross-faded in above). Hold it for the leg, no
                    // recompute; RunVideoHold keeps the recorders fed with the held
                    // frame so a recorded slideshow gets a proper held segment, and
                    // (Ken-Burns on, #806) pans/zooms that frame in image space.
                    // #806 param-sweep: a sweepable family (Logistic r-window,
                    // AcidWarp flow) re-renders a smooth mid-leg param sweep — this
                    // wins over Ken-Burns for those families.
                    if (legSweep
                        && FractalMotionCapabilities.SupportsVideoParamSweep(region.FractalType))
                        RunVideoSweepHold(region.FractalType, legSeconds, legCt);
                    else if (legSweep
                        && FractalMotionCapabilities.SupportsVideoBuddhaAccumulation(region.FractalType))
                        RunVideoBuddhaHold(region, legSeconds, legCt);
                    else if (isRayReveal)
                        RunVideoRayReveal(region.FractalType, legSeconds, legCt);
                    else
                        RunVideoHold(newLegBuf, _calculator.Width, _calculator.Height, legSeconds, legCt, legKenBurns);
                }
                else if (morphLeg != null)
                {
                    using var morphSweepCts = StartVideoLegSweep(legSeconds, legCt);
                    MorphLoop(morphLeg, legSeconds, legCt, reverse);
                    morphSweepCts.Cancel();
                }
                else
                {
                    OdCoord legStartCX, legStartCY, legTargetCX, legTargetCY;
                    double legStartZoom, legTargetZoom;
                    if (isCameraLeg)
                    {
                        // #93 — pure camera dolly: plane center pinned to the region's,
                        // Zoom lerps wide↔authored (VideoLoop log-lerps it, easing the
                        // dolly in log-distance). No pan.
                        var camCX = OdCoord.RegionX(region);
                        var camCY = OdCoord.RegionY(region);
                        legStartCX = legTargetCX = camCX;
                        legStartCY = legTargetCY = camCY;
                        legStartZoom = reverse ? camAuthoredZoom : camWideZoom;
                        legTargetZoom = reverse ? camWideZoom : camAuthoredZoom;
                    }
                    else if (reverse)
                    {
                        legStartCX = OdCoord.RegionX(region);
                        legStartCY = OdCoord.RegionY(region);
                        legStartZoom = tz;
                        legTargetCX = new OdCoord(FractalViewState.DefaultCenterX, 0.0, 0.0, 0.0);
                        legTargetCY = new OdCoord(FractalViewState.DefaultCenterY, 0.0, 0.0, 0.0);
                        legTargetZoom = defZoom;
                    }
                    else
                    {
                        legStartCX = new OdCoord(FractalViewState.DefaultCenterX, 0.0, 0.0, 0.0);
                        legStartCY = new OdCoord(FractalViewState.DefaultCenterY, 0.0, 0.0, 0.0);
                        legStartZoom = defZoom;
                        legTargetCX = OdCoord.RegionX(region);
                        legTargetCY = OdCoord.RegionY(region);
                        legTargetZoom = tz;
                    }

                    using var sweepCts = StartVideoLegSweep(legSeconds, legCt);
                    VideoLoop(legStartCX, legStartCY, legStartZoom,
                              legTargetCX, legTargetCY, legTargetZoom,
                              legSeconds, legCt, reverse);
                    sweepCts.Cancel();
                }

                if (ct.IsCancellationRequested) break;

                // Pause between legs — interruptible by leg skip or stop.
                if (legCt.WaitHandle.WaitOne(VideoSlideshowPauseMs))
                {
                    if (ct.IsCancellationRequested) break;
                    // leg cancel — fall through to next iteration
                }
            }
        }

        // ── Video travel (#789 slice C) ───────────────────────────────────
        //
        // Fly through a planned course one region→region leg at a time. The
        // first leg dives in from the classic view to course[0]; each later leg
        // runs from the previous stop to the next, and VideoLoop's dolly (#788)
        // zooms out / pans / zooms in when two deep stops sit far apart. Plays
        // once, then the ContinueWith in StartVideoTravel fires Stopped.
        //
        // Themes are left as-is (the current live palette) — travel is a camera
        // journey, not a theme show; there is no per-leg theme rotation here.
        private void VideoTravelLoop(List<FractalRegion> course, double legSeconds, CancellationToken ct)
        {
            lock (_calcLock) _calcCts?.Cancel();

            double ultraMax = QualityPreset.Ultra.ZoomMax;
            double draftMin = QualityPreset.Draft.ZoomMin;
            double defZoom = FractalViewState.DefaultZoom;

            // Previous leg's endpoint (classic view before the first leg).
            var prevCX = new OdCoord(FractalViewState.DefaultCenterX, 0.0, 0.0, 0.0);
            var prevCY = new OdCoord(FractalViewState.DefaultCenterY, 0.0, 0.0, 0.0);
            double prevZoom = defZoom;

            for (int i = 0; i < course.Count; i++)
            {
                if (ct.IsCancellationRequested) break;
                var region = course[i];
                double tz = Math.Clamp(region.Zoom, draftMin, ultraMax);

                // Leg target region supplies type + per-family params + quality.
                ViewState.FractalType = region.FractalType;
                region.ApplyFamilyParams(ViewState.FractalParameters);   // #960 authoritative
                region.Relief3D?.ApplyTo(ViewState.FractalParameters);
                _videoTargetIterations = region.Iterations;

                QualityPreset natural = QualityPreset.Standard;
                foreach (var p in QualityPreset.All)
                {
                    if (p.Tier >= QualityTier.Extreme) continue;   // #1861: and Unbounded
                    if (p.ZoomMax >= tz) { natural = p; break; }
                }
                QualityPreset authored = region.QualityPreset ?? natural;
                if (authored.Tier >= QualityTier.Extreme) authored = natural;
                _videoQuality = authored.Tier > natural.Tier ? authored : natural;
                ViewState.Quality = _videoQuality;

                // No per-leg theme schedule for travel.
                _videoLegThemeSchedule = null;
                _videoLegThemeIdx = 0;

                // Snapshot the on-screen frame to cross-fade into the leg start.
                var oldBuf = SnapshotFrame(out int snapW, out int snapH);

                var legStartCX = prevCX;
                var legStartCY = prevCY;
                double legStartZoom = prevZoom;
                var legTargetCX = OdCoord.RegionX(region);
                var legTargetCY = OdCoord.RegionY(region);
                double legTargetZoom = tz;

                // Push the leg's START view into ViewState + calculator, then
                // pre-render the start frame so we can cross-fade into it.
                ViewState.SetCenter(new DeepComplex(legStartCX.ToOD(), legStartCY.ToOD()));   // #1323: all sixteen limbs
                ViewState.Zoom = legStartZoom;

                WriteCentre(_calculator, legStartCX, legStartCY);
                _calculator.Zoom = legStartZoom;
                _calculator.Quality = _videoQuality;
                _calculator.MaxIterations = ViewState.IterLocked
                    ? ViewState.LockedIterations
                    : _videoQuality.ComputeIterations(legStartZoom);

                RegionName = region.Name;

                int eqSnapshot = ViewState.HistogramEq;
                double ditherStr = _videoBandDitherEnabled ? _videoBandDitherStrength : 0.0;
                uint[] newBuf;
                try
                {
                    IFractalCalculator? altPre = SelectAltCalculator(ViewState.FractalType);
                    if (altPre != null)
                    {
                        SyncAltCalculatorForVideoFrame(altPre);
                        altPre.Calculate(ct);
                        if (eqSnapshot > 0 && altPre is FracturingFog.Interefaces.ISupportsHistogramEq hePre)
                            hePre.ApplyHistogramEqualization(eqSnapshot / 100.0);
                        var cb = altPre.ColorBuffer;
                        newBuf = new uint[cb.Length];
                        Array.Copy(cb, newBuf, cb.Length);
                    }
                    else
                    {
                        _calculator.Calculate(ct);
                        if (eqSnapshot > 0) _calculator.ApplyHistogramEqualization(eqSnapshot / 100.0);
                        if (ditherStr > 0.0) _calculator.ApplyBandDitherRecolor(ditherStr);
                        var cb = _calculator.ColorBuffer;
                        newBuf = new uint[cb.Length];
                        Array.Copy(cb, newBuf, cb.Length);
                    }
                }
                catch (OperationCanceledException) { break; }
                if (ct.IsCancellationRequested) break;

                if (oldBuf.Length == newBuf.Length && oldBuf.Length > 0
                    && snapW == _calculator.Width && snapH == _calculator.Height)
                {
                    const int legFadeSteps = 24;
                    const int legFadeStepMs = 80;
                    VideoCrossFade(oldBuf, newBuf, legFadeSteps, legFadeStepMs, ct);
                }
                else
                {
                    PresentBuffer(newBuf, _calculator.Width, _calculator.Height);
                }
                if (ct.IsCancellationRequested) break;

                RaiseStatus($"Video travel: {region.Name}  ({i + 1}/{course.Count})");

                // The forward VideoLoop dollies between far/deep stops (#788).
                VideoLoop(legStartCX, legStartCY, legStartZoom,
                          legTargetCX, legTargetCY, legTargetZoom,
                          legSeconds, ct, reverse: false);

                // Next leg begins where this one ended.
                prevCX = legTargetCX;
                prevCY = legTargetCY;
                prevZoom = legTargetZoom;
            }
        }

        // ── Per-leg animation helpers (Animation Roadmap Phase 5) ─────────
        //
        // Resolve the leg's animation via the pure AnimationLegPicker (shared
        // with the image SlideshowEngine), materialise it against the live
        // FractalParameters, and tick it once per RenderVideoFrame. The video
        // slideshow pool is Mandelbrot-only, so in practice only animations
        // whose TargetFractalTypes include Mandelbrot resolve here; everything
        // else falls back to a static (un-animated) leg. No-op unless the run
        // opted in via VideoZoomRequest.EnableAnimations.
        private void BuildVideoLegAnimators(IColorThemeService svc, FractalRegion region)
        {
            _videoLegAnimators.Clear();
            if (!_videoAnimEnabled || svc == null || region == null) return;

            var names = svc.EnumerateAnimationNames();
            if (names == null || names.Count == 0) return;

            var candidates = new List<AnimationLegPicker.Candidate>(names.Count);
            foreach (var n in names)
            {
                var d = svc.GetAnimation(n);
                if (d == null) continue;
                candidates.Add(new AnimationLegPicker.Candidate(d.Name, d.TargetFractalTypes, d.Tags));
            }
            if (candidates.Count == 0) return;

            string? chosen = AnimationLegPicker.Pick(
                candidates,
                region.FractalType.ToString(),
                svc.GetRegionAnimationName(region.Name),
                _videoAnimRandomize,
                _videoAnimIncluded,
                _videoAnimFilter,
                _videoRng.Next);
            if (string.IsNullOrEmpty(chosen)) return;

            var data = svc.GetAnimation(chosen);
            if (data == null) return;

            foreach (var a in data.ToAnimators(ViewState.FractalParameters))
                _videoLegAnimators.Add(a);

            ApplyVideoLegCeiling();

            if (_videoLegAnimators.Count > 0)
            {
                _videoAnimLastTicks = Stopwatch.GetTimestamp();
                RaiseStatus($"Video slideshow: animating {region.Name} with \"{chosen}\"");
            }
        }

        // P2 (#92) — synthesise a default constant-path drift for a zoomable-2D
        // leg whose family carries a natural complex constant (Julia c, Phoenix
        // p, Glynn c), unless the feature is off or that constant is already
        // being animated by an authored track resolved in BuildVideoLegAnimators
        // (authored wins). Centres on the constant the leg already restored from
        // the region (ViewState.FractalParameters), so u=0 reproduces the
        // pre-rendered leg-start frame exactly. Adding an animator here also
        // makes _videoLegAnimators non-empty, which disables TAA reprojection +
        // the leg-locked histogram CDF for the leg — both assume only pan/zoom
        // moves, so animating c without this would ghost.
        private void MaybeAddDefaultConstantDrift(FractalRegion region, double legSeconds)
        {
            if (!_videoAnimEnabled || !_videoAutoConstantDrift || region == null) return;

            string? name = ConstantDriftResolver.ConstantParamName(region.FractalType);
            if (name == null) return;

            // Authored animation targeting this constant wins — don't double-drive.
            foreach (var a in _videoLegAnimators)
                if (string.Equals(a.Name, name, StringComparison.Ordinal))
                    return;

            var drift = ConstantDriftResolver.TryBuild(
                region.FractalType, ViewState.FractalParameters, legSeconds, _videoRng,
                varyStart: _videoVaryConstantStart, varySpeed: _videoVaryConstantSpeed);
            if (drift == null) return;

            // #801 — when the leg starts off the authored constant, write its
            // start value into the live params NOW so the leg pre-render (fade
            // target, taken before the first Tick) renders at that constant and
            // frame 0 doesn't jump.
            if (drift.HasStartOffset) drift.ApplyStartValue();

            _videoLegAnimators.Add(drift);
            _videoAnimLastTicks = Stopwatch.GetTimestamp();
            RaiseStatus($"Video slideshow: drifting {region.FractalType} constant on {region.Name}");
        }

        // Enforce the animated-param ceiling on the video leg. Unlike the
        // bus (which drops per-frame), the video leg set is fixed for the
        // leg's duration, so we prune the dropped animators once here rather
        // than skipping them each frame.
        private void ApplyVideoLegCeiling()
        {
            if (_videoLegAnimators.Count == 0) return;

            bool includesRaymarched3D = false;
            var costs = new List<AnimatableParamCost>(_videoLegAnimators.Count);
            foreach (var a in _videoLegAnimators)
            {
                costs.Add(a.Cost);
                if (a.Cost == AnimatableParamCost.Moderate) includesRaymarched3D = true;
            }

            int overrideCeiling = 0;
            try { overrideCeiling = AnimationSettingsStore.Load().AnimatedParamCeilingOverride; }
            catch { overrideCeiling = 0; }
            int ceiling = overrideCeiling > 0
                ? overrideCeiling
                : AnimatedParamCeilingPolicy.DefaultCeiling(
                    HardwareProfile.Detect(), includesRaymarched3D);

            if (ceiling <= 0 || _videoLegAnimators.Count <= ceiling) return;

            var keep = AnimatedParamCeilingPolicy.SelectActive(costs, ceiling);
            var survivors = new List<IParameterAnimator>(ceiling);
            for (int i = 0; i < _videoLegAnimators.Count; i++)
                if (keep[i]) survivors.Add(_videoLegAnimators[i]);
            _videoLegAnimators.Clear();
            _videoLegAnimators.AddRange(survivors);
        }

        // Advance every leg animator by the wall-clock delta since the prior
        // tick. Clamps a large dt (post-stall) so params can't jump. Runs on
        // the video loop thread — same thread that reads FractalParameters in
        // the following Calculate, so no cross-thread synchronisation needed.
        private void TickVideoLegAnimators()
        {
            if (_videoLegAnimators.Count == 0) return;
            long now = Stopwatch.GetTimestamp();
            double dt = (now - _videoAnimLastTicks) / (double)Stopwatch.Frequency;
            _videoAnimLastTicks = now;
            if (dt <= 0.0) return;
            if (dt > 0.25) dt = 0.25;
            for (int i = 0; i < _videoLegAnimators.Count; i++)
                _videoLegAnimators[i].Tick(dt);
        }

        // #94 (P4) / #806 — hold a non-spatial leg's frame.
        //
        // Static hold (Ken-Burns off): the already-presented buffer stays on
        // screen; we just tick at the video frame cadence so any active recorders
        // (MP4/GIF/PNG) capture a proper held segment with advancing timestamps.
        //
        // Ken-Burns hold (#806): pan + gently zoom the ALREADY-RENDERED frame as a
        // pure image-space transform — resample a slowly-moving sub-rect of
        // heldBuf each frame. No fractal recompute, so this is safe even for the
        // slow generators (Flame, DLA, Buddhabrot). Frame 0 is the full frame, so
        // it's continuous with the cross-fade that just presented it.
        //
        // Interruptible by leg skip / stop.
        private void RunVideoHold(uint[]? heldBuf, int w, int h, double seconds, CancellationToken ct,
                                  bool? kenBurnsOverride = null)
        {
            if (seconds <= 0.0) return;
            int n = w * h;
            bool kenBurns = (kenBurnsOverride ?? _videoKenBurnsOnHold)
                && heldBuf != null && heldBuf.Length >= n && n > 0;

            // Per-leg Ken-Burns path: zoom in to a random factor (1.08–1.14×),
            // drifting toward a random point — the shared KenBurnsPath batch video
            // uses too (#947). Eased so it starts/ends gently.
            KenBurnsPath path = default;
            uint[]? outBuf = null;
            if (kenBurns)
            {
                path = KenBurnsPath.Random(_videoRng);
                outBuf = new uint[n];
            }

            var sw = Stopwatch.StartNew();
            int frameMs = (int)Math.Max(1.0, VideoFrameBudgetMs);
            while (!ct.IsCancellationRequested && sw.Elapsed.TotalSeconds < seconds)
            {
                if (kenBurns)
                {
                    double e = VideoMotionPlan.SmootherStep(sw.Elapsed.TotalSeconds / seconds);
                    var (sx, sy, viewW, viewH) = path.Rect(e, w, h);
                    FracturingFog.Abstractions.Imaging.ImageResampler
                        .ResampleRectBilinear(heldBuf!, w, h, sx, sy, viewW, viewH, outBuf!);
                    PresentBuffer(outBuf!, w, h);
                }
                // Wait one frame; WaitOne returns true when the token is
                // cancelled (skip/stop) → end the hold immediately.
                if (ct.WaitHandle.WaitOne(frameMs)) break;
            }
        }

        // #806 (param-sweep) — a sweepable non-spatial hold family renders a
        // smooth mid-leg param sweep by re-computing each frame with the param
        // advanced (eased). Cheap families only (Logistic, AcidWarp), gated by
        // FractalMotionCapabilities.SupportsVideoParamSweep. Frame 0 uses the
        // authored value, so it's continuous with the leg pre-render / cross-fade.
        // Cancellation (skip/stop) ends the leg immediately — the per-frame
        // Calculate catches OCE (matches the RenderVideoFrame fix, #803).
        private void RunVideoSweepHold(FractalType type, double seconds, CancellationToken ct)
        {
            if (seconds <= 0.0) return;
            var alt = SelectAltCalculator(type);
            if (alt == null) { RunVideoHold(null, 0, 0, seconds, ct); return; }

            var p = ViewState.FractalParameters;

            // Sweep endpoints. Start = authored (so frame 0 matches the pre-render).
            double logStartX = _calculator.CenterX, logEndX = logStartX;
            double awStart = 0.0, awEnd = 0.0;
            bool awMorphOrig = false;
            if (type == FractalType.Logistic)
            {
                // Plane X = r axis; the visible r-window width is 3.5 / Zoom
                // (LogisticCalculator, W ≥ H). Scroll the window half its width.
                logEndX = VideoMotionPlan.LogisticSweepX(logStartX, _calculator.Zoom, 1.0);
            }
            else if (type == FractalType.AcidWarp)
            {
                awMorphOrig = p.AcidWarpMorph;
                p.AcidWarpMorph = true; // blend adjacent patterns → smooth morph
                awStart = p.AcidWarpFlow;
                awEnd = VideoMotionPlan.AcidWarpSweepFlow(awStart, 1.0);  // ~1.5 pattern lengths
            }

            try
            {
                var sw = Stopwatch.StartNew();
                int frameMs = (int)Math.Max(1.0, VideoFrameBudgetMs);
                while (!ct.IsCancellationRequested && sw.Elapsed.TotalSeconds < seconds)
                {
                    double e = VideoMotionPlan.SmootherStep(sw.Elapsed.TotalSeconds / seconds);

                    if (type == FractalType.Logistic)
                    {
                        double cx = logStartX + (logEndX - logStartX) * e;
                        _calculator.CenterX = cx; ViewState.CenterX = cx;
                    }
                    else if (type == FractalType.AcidWarp)
                    {
                        p.AcidWarpFlow = awStart + (awEnd - awStart) * e;
                    }

                    SyncAltCalculatorForVideoFrame(alt);
                    try { alt.Calculate(ct); }
                    catch (OperationCanceledException) { return; }
                    UploadProcessedBuffer(alt.ColorBuffer, alt.Width, alt.Height);
                    if (ct.WaitHandle.WaitOne(frameMs)) break;
                }
            }
            finally
            {
                if (type == FractalType.AcidWarp) p.AcidWarpMorph = awMorphOrig;
            }
        }

        // #806 (Buddhabrot accumulation) — a Buddhabrot-family hold leg renders as
        // a progressive accumulation: the calculator's per-batch composite hook
        // presents the growing hit histogram so the image visibly "develops" from
        // black over the leg, rather than a single render + static hold. Batch
        // count scales with the leg length; each batch is paced to spread the
        // accumulation across the leg. Cancellation ends the leg (Calculate's
        // batch loop checks the token). After the samples land, any remaining time
        // holds the settled image.
        private void RunVideoBuddhaHold(FractalRegion region, double seconds, CancellationToken ct)
        {
            if (seconds <= 0.0) return;
            var alt = SelectAltCalculator(region.FractalType) as BuddhaFamilyCalculator;
            if (alt == null) { RunVideoHold(null, 0, 0, seconds, ct); return; }

            var p = ViewState.FractalParameters;
            bool progOrig = p.BuddhaProgressive;
            p.BuddhaProgressive = true;

            int batches = Math.Clamp((int)(seconds * 6.0), 16, 60);
            double perBatch = seconds / batches;
            var sw = Stopwatch.StartNew();

            SyncAltCalculatorForVideoFrame(alt);
            alt.ProgressiveBatchesOverride = batches;
            alt.OnBatchComposited = (done, total) =>
            {
                PresentBuffer(alt.ColorBuffer, alt.Width, alt.Height);
                // Pace: spread the batches across the leg (interruptible).
                double target = done * perBatch;
                double now = sw.Elapsed.TotalSeconds;
                if (now < target)
                    ct.WaitHandle.WaitOne((int)((target - now) * 1000.0));
            };

            try { alt.Calculate(ct); }
            catch (OperationCanceledException) { }
            finally
            {
                alt.OnBatchComposited = null;
                alt.ProgressiveBatchesOverride = null;
                p.BuddhaProgressive = progOrig;
            }

            if (ct.IsCancellationRequested) return;

            // Hold the settled image for any remaining leg time.
            double remaining = seconds - sw.Elapsed.TotalSeconds;
            if (remaining > 0.2 && alt.ColorBuffer.Length > 0)
            {
                var finalBuf = new uint[alt.ColorBuffer.Length];
                Array.Copy(alt.ColorBuffer, finalBuf, finalBuf.Length);
                RunVideoHold(finalBuf, alt.Width, alt.Height, remaining, ct);
            }
        }

        // #1524 — run a render with none of the billiard rays emitted (the mirrors alone).
        private void WithoutRays(Action render)
        {
            var p = ViewState.FractalParameters;
            double authored = p.BilliardRaysProgress;
            p.BilliardRaysProgress = 0.0;
            try { render(); }
            finally { p.BilliardRaysProgress = authored; }
        }

        // #1524 — a Billiard Rays reveal: one render split into batches, each shown when its
        // time in the leg comes, so the rays arrive in the order they are emitted. The last
        // batch is the normal render. A render slower than the leg runs over it.
        private void RunVideoRayReveal(FractalType type, double seconds, CancellationToken ct)
        {
            if (seconds <= 0.0) return;
            if (SelectAltCalculator(type) is not BilliardRaysCalculator alt) { RunVideoHold(null, 0, 0, seconds, ct); return; }

            SyncAltCalculatorForVideoFrame(alt);
            alt.ProgressiveBatchesOverride = VideoMotionPlan.RayRevealBatches(seconds);
            var sw = Stopwatch.StartNew();
            alt.OnBatchComposited = (done, total) =>
            {
                double wait = seconds * done / total - sw.Elapsed.TotalSeconds;
                if (wait > 0) ct.WaitHandle.WaitOne((int)(wait * 1000.0));
                if (!ct.IsCancellationRequested) PresentBuffer(alt.ColorBuffer, alt.Width, alt.Height);
            };
            try { alt.Calculate(ct); }
            catch (OperationCanceledException) { }
            finally
            {
                alt.OnBatchComposited = null;
                alt.ProgressiveBatchesOverride = null;
            }
        }

        // Per-pixel CPU dissolve from from→to over steps, presenting each.
        private void VideoCrossFade(uint[] from, uint[] to, int steps, int stepMs, CancellationToken ct)
        {
            int w = _calculator.Width, h = _calculator.Height;
            int n = w * h;
            if (n <= 0 || from.Length < n || to.Length < n)
            {
                PresentBuffer(to, w, h);
                return;
            }

            var blend = new uint[n];
            for (int s = 1; s <= steps; s++)
            {
                if (ct.IsCancellationRequested) return;
                if (s == steps)
                {
                    PresentBuffer(to, w, h);
                    return;
                }

                float a = s / (float)steps;
                float ia = 1f - a;
                for (int i = 0; i < n; i++)
                {
                    uint o = from[i], nw = to[i];
                    byte r = (byte)(((o >> 16) & 0xFF) * ia + ((nw >> 16) & 0xFF) * a);
                    byte g = (byte)(((o >> 8) & 0xFF) * ia + ((nw >> 8) & 0xFF) * a);
                    byte b = (byte)((o & 0xFF) * ia + (nw & 0xFF) * a);
                    blend[i] = 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
                }

                PresentBuffer(blend, w, h);
                if (ct.WaitHandle.WaitOne(stepMs)) return;
            }
        }

        private void RaiseStatus(string message) => StatusChanged?.Invoke(this, message);

        // ── Adaptive sweep (video) ────────────────────────────────────────
        // Returns a CTS scoped to the current leg; caller cancels it when the
        // leg ends so the ramp task exits promptly even when the leg was cut
        // short by a skip. Sink is invoked from a background thread; consumers
        // marshal to the UI thread themselves.
        private CancellationTokenSource StartVideoLegSweep(double legSeconds, CancellationToken parentCt)
        {
            var legCts = CancellationTokenSource.CreateLinkedTokenSource(parentCt);
            var cfg = VideoSweepConfig;
            var sink = VideoAdaptiveValueSink;
            if (cfg == null || !cfg.Enabled || sink == null || legSeconds <= 0.0)
                return legCts;

            int start = Math.Clamp(cfg.Start, 0, 100);
            int end = Math.Clamp(cfg.End, 0, 100);
            var mode = cfg.Mode;
            bool loop = cfg.Loop;
            int legMs = (int)Math.Max(50.0, legSeconds * 1000.0);
            var ct = legCts.Token;

            Task.Run(async () =>
            {
                const int tickMs = 50;
                int elapsed = 0;
                while (!ct.IsCancellationRequested)
                {
                    double phase = legMs > 0 ? Math.Clamp(elapsed / (double)legMs, 0.0, 1.0) : 1.0;
                    int v = AdaptiveSweepMath.Value(phase, start, end, mode);
                    try { sink(v); } catch { }

                    if (elapsed >= legMs)
                    {
                        if (!loop) return;
                        elapsed = 0;
                    }
                    try { await Task.Delay(tickMs, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }
                    elapsed += tickMs;
                }
            }, ct);

            return legCts;
        }
    }
}
