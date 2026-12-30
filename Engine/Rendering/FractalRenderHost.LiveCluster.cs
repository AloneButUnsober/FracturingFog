// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Rendering/FractalRenderHost.LiveCluster.cs
//
// #2200 (U4 of #2195) — live cluster mode. Before the full-size stage of a frame the
// host offers it to LiveCluster (when one is attached). The renderer takes it only
// when live cluster mode is on, workers are connected, the family tiles and this
// machine's last full frame of the same settings took longer than the threshold; a
// cheap frame never reaches the network. The previews (the quarter and half size
// stages) still render here first; cluster tiles are then drawn over the preview as
// they land, at most about 30 times a second, and the finished frame is uploaded like
// any other final frame. A tile of a superseded frame is never drawn: the sink checks
// the frame's token and the present gate (TryClaimPresent / the trigger generation)
// before every upload, and the renderer stops calling it once the token is cancelled.
// A declined or failed cluster frame renders here as usual.

using System;
using System.Diagnostics;
using System.Threading;
using FracturingFog.Abstractions.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Render;

namespace FracturingFog.Rendering
{
    public sealed partial class FractalRenderHost
    {
        private ILiveClusterRenderer? _liveCluster;
        private bool _liveClusterCostHooked;
        private readonly object _liveCostGate = new();
        private string? _liveCostKey;
        private double _liveCostMs;
        private bool _liveCostGpu;

        /// <summary>The status text a cluster frame's FrameCompleted carries (its precision label).</summary>
        public const string LiveClusterLabel = "Cluster";

        /// <summary>Shortest gap between two partial presents of a cluster frame.</summary>
        internal const int LiveClusterPresentGapMs = 33;

        /// <summary>#2200 — the render cluster the live view may hand heavy frames to (null:
        /// every frame renders here). Set by the shell bootstrap.</summary>
        public ILiveClusterRenderer? LiveCluster
        {
            get => _liveCluster;
            set
            {
                if (ReferenceEquals(_liveCluster, value)) return;
                if (_liveCluster != null) _liveCluster.StatusChanged -= OnLiveClusterStatus;
                _liveCluster = value;
                if (value == null) return;
                value.StatusChanged += OnLiveClusterStatus;
                if (!_liveClusterCostHooked)
                {
                    _liveClusterCostHooked = true;
                    FrameCompleted += RecordLocalFrameCost;
                }
            }
        }

        private void OnLiveClusterStatus(object? sender, string text) => RaiseStatus(text);

        /// <summary>The key a frame's measured cost is kept under: the family, size and cap.</summary>
        private static string LiveCostKey(FractalType type, int w, int h, int iterations)
            => $"{type}|{w}x{h}|{iterations}";

        // The last full frame rendered here, for the cluster's threshold and its
        // "never slower than this machine" check. A cluster frame is not counted.
        private void RecordLocalFrameCost(object? sender, RenderFrameInfo info)
        {
            if (info.PrecisionLabel == LiveClusterLabel || info.Width <= 0 || info.Height <= 0) return;
            lock (_liveCostGate)
            {
                _liveCostKey = LiveCostKey(info.FractalType, info.Width, info.Height, info.Iterations);
                _liveCostMs = info.ElapsedMs;
                _liveCostGpu = info.GpuRoute.State == GpuRouteState.Gpu;
            }
        }

        /// <summary>What this machine last took for a full frame of the given settings (0: not measured).</summary>
        internal (double Ms, bool Gpu) LocalFrameCost(FractalType type, int w, int h, int iterations)
        {
            lock (_liveCostGate)
                return _liveCostKey == LiveCostKey(type, w, h, iterations) ? (_liveCostMs, _liveCostGpu) : (0, false);
        }

        /// <summary>Offer the full-size stage of <paramref name="job"/> to the cluster. True:
        /// the cluster handled it (the frame landed, or it was superseded); false: render it
        /// here.</summary>
        private bool TryLiveClusterFrame(in FrameJob job, IFractalCalculator frameCalc)
        {
            var cluster = _liveCluster;
            if (cluster == null || job.ProgressiveStage != 0 || job.TaaSampleIndex != 0) return false;
            var state = ViewState;
            int w = frameCalc.Width, h = frameCalc.Height;
            if (state == null || w <= 0 || h <= 0 || WarpOn) return false;   // #523: a worker colours at rest
            // #2027 — the request names the tier only, so chosen samples render here.
            if (state.Quality is { } tier && frameCalc.Quality is { } inUse && inUse.AaSamples != tier.AaSamples) return false;
            var (estMs, onGpu) = LocalFrameCost(state.FractalType, w, h, frameCalc.MaxIterations);
            var query = new LiveClusterQuery(job.Seq, state, w, h, estMs, onGpu);
            if (!cluster.Wants(in query)) return false;

            // Tiles are drawn over the frame on screen (the preview), scaled to the frame's size.
            var frame = new uint[w * h];
            SeedClusterFrame(frame, w, h);
            var token = job.Token;
            long seq = job.Seq, gen = job.TriggerGen;
            var frameGate = new object();
            long lastPresent = 0;
            bool dirty = false;

            void Present(bool final)
            {
                uint[] copy;
                lock (frameGate)
                {
                    if (!final && !dirty) return;
                    dirty = false;
                    copy = (uint[])frame.Clone();
                }
                lock (_uploadGate)
                {
                    if (token.IsCancellationRequested || gen != Interlocked.Read(ref _triggerGen) || !TryClaimPresent(seq)) return;
                    ForgetTrustFrame("the frame was drawn by the cluster");   // #2265
                    UploadProcessedBuffer(copy, w, h, srcAlreadyProcessed: true);
                }
            }

            LiveClusterTileSink sink = (x, y, tw, th, bgra, source) =>
            {
                if (token.IsCancellationRequested || x < 0 || y < 0 || x + tw > w || y + th > h
                    || bgra.Length < (long)tw * th * 4) return;
                lock (frameGate)
                {
                    for (int row = 0; row < th; row++)
                        Buffer.BlockCopy(bgra, row * tw * 4, frame, ((y + row) * w + x) * 4, tw * 4);
                    dirty = true;
                }
                long now = Stopwatch.GetTimestamp();
                long last = Interlocked.Read(ref lastPresent);
                if ((now - last) * 1000 / Stopwatch.Frequency >= LiveClusterPresentGapMs
                    && Interlocked.CompareExchange(ref lastPresent, now, last) == last)
                    Present(final: false);
            };

            LiveClusterOutcome outcome;
            try { outcome = cluster.Render(in query, sink, token); }
            catch (OperationCanceledException) { outcome = LiveClusterOutcome.Cancelled; }
            catch (Exception ex)
            {
                RaiseStatus($"Cluster frame failed ({ex.GetType().Name}: {ex.Message}): rendering here");
                outcome = LiveClusterOutcome.Failed;
            }

            switch (outcome)
            {
                case LiveClusterOutcome.Declined:
                case LiveClusterOutcome.Failed:
                    return token.IsCancellationRequested ? CancelClusterFrame(in job) : false;
                case LiveClusterOutcome.Cancelled:
                    return CancelClusterFrame(in job);
            }
            if (token.IsCancellationRequested) return CancelClusterFrame(in job);

            bool landed = false;
            lock (_uploadGate)
            {
                if (gen == Interlocked.Read(ref _triggerGen) && TryClaimPresent(seq))
                {
                    ForgetTrustFrame("the frame was drawn by the cluster");   // #2265
                    lock (frameGate) UploadProcessedBuffer(frame, w, h, srcAlreadyProcessed: true);
                    landed = true;
                }
            }
            if (landed)
            {
                InteractionTrace.Mark(TraceKind.Landed, seq, 0);
                FrameLanded?.Invoke(this, LandedArgs(in job));
            }
            else InteractionTrace.Mark(TraceKind.Dropped, seq, (long)DropReason.FinalSuperseded);
            KeepRun(null, null);   // #2235: its launches were traced elsewhere
            if (IsLatestTrigger(in job))
                FrameCompleted?.Invoke(this, new RenderFrameInfo(
                    state.CenterX, state.CenterY, state.Zoom, frameCalc.MaxIterations,
                    job.Sw.ElapsedMilliseconds, w, h, false, state.IterLocked, state.FractalType,
                    LiveClusterLabel, double.PositiveInfinity, GpuRoute.NotRequested,
                    FrameZoomLog10(state.Zoom), FromCluster: true));
            AnimationFrameUploaded?.Invoke(this, EventArgs.Empty);
            return true;
        }

        private bool CancelClusterFrame(in FrameJob job)
        {
            RaiseRenderCancelled(in job);
            AnimationFrameUploaded?.Invoke(this, EventArgs.Empty);
            return true;
        }

        // The frame on screen, scaled to w x h, as the canvas cluster tiles land on.
        private void SeedClusterFrame(uint[] frame, int w, int h)
        {
            var shown = _lastPresentedBuffer;
            int sw = _lastPresentedWidth, sh = _lastPresentedHeight;
            if (shown == null || sw <= 0 || sh <= 0 || shown.Length < (long)sw * sh) return;
            if (sw == w && sh == h) { Array.Copy(shown, frame, w * h); return; }
            try { ImageResampler.ResizeBilinear(shown, sw, sh, frame, w, h); }
            catch (ArgumentException) { }
        }
    }
}
