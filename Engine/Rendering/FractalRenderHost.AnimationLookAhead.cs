// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Rendering/FractalRenderHost.AnimationLookAhead.cs
//
// #2198 (U2 of #2195) — play a region's animation from a look-ahead frame cache. The
// frames are rendered offline at the window's size from the current view and
// parameters, posed as the batch video poses them (AnimationLookAheadFrames), and shown
// with PresentBuffer. Any render request (a setting or the view changed) makes the
// player check its fingerprint and, when it changed, start a fresh cache.

using System;
using System.Linq;
using System.Text.Json;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Render;

namespace FracturingFog.Rendering
{
    public sealed partial class FractalRenderHost : IAnimationLookAhead
    {
        private readonly object _lookAheadLock = new();
        private AnimationLookAheadPlayer? _lookAhead;

        /// <inheritdoc/>
        public bool IsAnimationLookAheadActive { get { lock (_lookAheadLock) return _lookAhead != null; } }

        /// <summary>The running player (diagnostics, tests, the probe), or null.</summary>
        public AnimationLookAheadPlayer? AnimationLookAheadPlayer { get { lock (_lookAheadLock) return _lookAhead; } }

        /// <inheritdoc/>
        public bool StartAnimationLookAhead(AnimationData data, AnimationSettings settings, out string? reason)
        {
            ArgumentNullException.ThrowIfNull(data);
            ArgumentNullException.ThrowIfNull(settings);
            StopAnimationLookAhead();
            // The player keeps its own copy: an edit to the library's asset mid-play must
            // not change frames already cached.
            var anim = JsonSerializer.Deserialize<AnimationData>(JsonSerializer.Serialize(data)) ?? data;
            reason = LookAheadRefusal(anim, settings);
            if (reason != null)
            {
                RaiseStatus($"Animation cache off for this view ({reason}): playing live");
                return false;
            }
            double fps = Math.Clamp(settings.LookAheadFps, AnimationSettings.MinLookAheadFps, AnimationSettings.MaxLookAheadFps);
            long budget = AnimationLookAheadPlayer.BudgetBytes(settings);
            try
            {
                var player = new AnimationLookAheadPlayer(
                    () => BuildLookAheadSource(anim, fps, settings.LookAheadQuality, budget),
                    (px, w, h) => { if (!_disposed) PresentBuffer(px, w, h); },
                    anim, settings, RaiseStatus);
                lock (_lookAheadLock) _lookAhead = player;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                reason = ex.Message;
                return false;
            }
            RaiseStatus($"Animation cache: playing \"{anim.Name}\" at {fps:0} frames/s from the look-ahead cache");
            return true;
        }

        /// <inheritdoc/>
        public void SetAnimationLookAheadPaused(bool paused)
        {
            lock (_lookAheadLock) if (_lookAhead != null) _lookAhead.Held = paused;
        }

        /// <inheritdoc/>
        public void StopAnimationLookAhead()
        {
            AnimationLookAheadPlayer? p;
            lock (_lookAheadLock)
            {
                p = _lookAhead;
                _lookAhead = null;
            }
            p?.Dispose();
        }

        // Trigger calls this: the view or a setting may have changed.
        private void NotifyLookAheadChanged()
        {
            AnimationLookAheadPlayer? p;
            lock (_lookAheadLock) p = _lookAhead;
            p?.NotifyChanged();
        }

        /// <summary>Why the current view cannot play <paramref name="data"/> from the cache
        /// (null: it can).</summary>
        internal string? LookAheadRefusal(AnimationData data, AnimationSettings settings)
        {
            if (_disposed) return "the render host is closed";
            int w = _displayWidth, h = _displayHeight;
            if (w <= 0 || h <= 0) return "the window has no size yet";
            var p = ViewState.FractalParameters;
            if (data.ToAnimators(p.Clone()).Count() == 0)
                return $"no track of \"{data.Name}\" applies to {ViewState.FractalType}";
            // The live relief raymarch samples the height field of the frame on screen.
            if (p.Relief2DEnabled) return "Relief 3D samples the live frame's height field";
            if (WarpOn) return "Warp moves the colours";   // #523
            long budget = AnimationLookAheadPlayer.BudgetBytes(settings);
            int minW = Math.Max(1, (int)(w * AnimationFrameCache.MinFitScale)), minH = Math.Max(1, (int)(h * AnimationFrameCache.MinFitScale));
            if (AnimationFrameCache.CapacityFor(minW, minH, budget) < 2)
                return $"the {budget / (1024 * 1024)} MB budget holds fewer than two {minW}x{minH} frames";
            return null;
        }

        private AnimationLookAheadPlayer.Source BuildLookAheadSource(AnimationData data, double fps,
            AnimationLookAheadQuality quality, long budgetBytes)
        {
            int w = _displayWidth, h = _displayHeight;
            if (w <= 0 || h <= 0) throw new InvalidOperationException("the window has no size");
            // Relief 3D turned on mid-play: the cache pauses (live frames show) until it is off.
            if (ViewState.FractalParameters.Relief2DEnabled)
                throw new InvalidOperationException("Relief 3D is on; playing live until it is off");
            if (WarpOn) throw new InvalidOperationException("Warp is on; playing live until it is off");   // #523
            // The whole loop must fit the budget, or the cache never stops rendering: cache
            // smaller frames when it does not fit at the window's size (scaled up on screen).
            var (cw, ch) = AnimationFrameCache.FitFrameSize(w, h, AnimationLoop.LoopFrames(data, fps), budgetBytes);
            var req = LookAheadRequest(cw, ch, quality);
            string? fingerprint = AnimationLookAheadFrames.Fingerprint(req);
            return new AnimationLookAheadPlayer.Source(cw, ch, fingerprint,
                (frame, ct) => AnimationLookAheadFrames.Render(req, data, frame, fps, ct), w, h);
        }

        /// <summary>The base request every look-ahead frame of the current view renders from
        /// (before the pose). Public for the tests and the probe.</summary>
        public PosterRequest LookAheadRequest(int w, int h, AnimationLookAheadQuality quality)
        {
            var req = CreatePosterRequest(w, h, rotate: false, path: string.Empty, ImageFileFormat.Png);
            // Snapshot the parameters: the frames must not see later edits (a change
            // notice rebuilds the source instead), and no watermark is drawn on screen.
            // No temporal AA: the live view gathers it only on a still view, and a batch
            // video frame never runs it (#1380 is for stills), so neither quality wants it.
            req = req with
            {
                FractalParameters = (req.FractalParameters ?? new FractalParameters()).Clone(),
                Watermark = string.Empty,
                SubText = string.Empty,
                CustomWatermark = null,
                TemporalAa = false,
            };
            // Live: render as the live view plays an animation (physics families in the live
            // precision, on the GPU when Ctrl+G allows). Final: the batch video's frame (the
            // region's own GPU render switch and the family's full precision).
            if (quality == AnimationLookAheadQuality.Live)
                req = req with
                {
                    LiveFrame = true,
                    LivePrecision = LivePhysicsPrecision,
                    GpuComputeAllowed = UseGpuCompute,
                };
            return req;
        }
    }
}
