// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// FractalRenderHost.Warp.cs (#249, #523)
//
// Warp in the live view. A step of the phase does not recalculate the picture when the finished
// frame already holds what the new colours need, so it costs the same at any zoom:
//   a theme whose hue turns   the upload turns the hue of the calculator's finished colours;
//   a gradient, or ColorGen   the colours are mapped again from the iteration, distance and
//   reading `warp`            normal buffers, with adaptive contrast and 2D SSAO as the slider does.
// What those buffers cannot redraw (orbit-trap, interior and post-process gradients, the 3D and
// generated types under a gradient) is calculated again, as before #523.
//
// A step is skipped while a frame is being calculated or uploaded, never cancels it, and the frame
// in flight keeps the phase it started with. So a slow frame finishes, in one phase.

using System;
using System.Diagnostics;
using System.Threading;

using FracturingFog.Calculators;
using FracturingFog.Interefaces;
using FracturingFog.Models;

namespace FracturingFog.Rendering
{
    public sealed partial class FractalRenderHost
    {
        private volatile float _warpPhase;      // what the view should show; a frame takes it when it starts
        private int _warpSettle;                // 1: Warp stopped while a frame was busy, show the rest colours next
        private long _warpFrameGen = -1;        // the Trigger whose finished frame the calculator's buffers hold
        private volatile bool _warpFrameAtRest; // that frame's ColorBuffer holds the colours of phase 0
        private uint[]? _warpRest;              // those colours, kept when a step maps new ones over them
        private long _warpRestGen = -1;
        private uint[]? _warpScratch;
        private bool _warpTaaHeld;
        private FrameJob _warpTaaJob;

        /// <summary>Steps of Warp drawn from the finished frame, without calculating it again (diagnostics).</summary>
        public long WarpRecolors => Interlocked.Read(ref _warpRecolors);
        private long _warpRecolors;

        private bool WarpOn => _warpPhase != 0f;

        /// <summary>#249 / #523 — show the current view with its colours moved by <paramref name="turns"/>
        /// (a gradient turns, other themes turn their hue); 0 puts them back.</summary>
        public void SetLivePaletteRotation(float turns)
        {
            if (_disposed) return;
            bool was = WarpOn;
            _warpPhase = turns - MathF.Floor(turns);
            if (was != WarpOn) NotifyLookAheadChanged();   // cached animation frames hold one phase
            if (!WarpOn) { Volatile.Write(ref _warpSettle, 1); SettleWarp(); }
            else if (WarpIdle) StepWarp();
        }

        private bool WarpIdle => !IsRunning && _calcIdle.IsSet && _uploadIdle.IsSet && _calcQueue.Count == 0;

        // Called when a frame's calculation or upload ends: Warp was stopped while it ran.
        private void SettleWarp()
        {
            if (Volatile.Read(ref _warpSettle) == 0 || _disposed || !WarpIdle) return;
            if (Interlocked.Exchange(ref _warpSettle, 0) == 1 && !WarpOn) StepWarp();
        }

        private void StepWarp()
        {
            if (PaletteWarp.IgnoresTheme(ViewState.FractalType, ViewState.FractalParameters)) return;
            long gen = Interlocked.Read(ref _triggerGen);
            var alt = SelectAltCalculator(ViewState.FractalType);
            if (Interlocked.Read(ref _warpFrameGen) != gen || !CanRecolour(alt)) { TriggerFast(); return; }
            CancellationToken token;
            lock (_calcLock)
            {
                if (_calcCts == null) return;
                token = _calcCts.Token;
            }
            TryEnqueueFollowOn(new FrameJob(token, _calculator, alt, Stopwatch.StartNew(), null, 0, 0,
                _calculator.Width, _calculator.Height, Interlocked.Increment(ref _uploadSeq), gen, warpStep: true));
        }

        // Do the finished frame's buffers hold what the active theme reads?
        private bool CanRecolour(IFractalCalculator? alt)
        {
            var map = _calculator.ColorMap;
            if (PaletteWarp.TurnsHue(map, ViewState.FractalType, ViewState.FractalParameters)) return true;
            if (NeedsFullRender(map)) return false;
            return alt is null or ISupportsHistogramEq or ISupportsCheapRecolor;
        }

        // Every frame job starts here: the phase it is coloured with.
        private void TakeWarpPhase() => PaletteWarp.Set(_warpPhase, live: true);

        // On the calc thread, under the buffer gate.
        private void RunWarpStep(in FrameJob job)
        {
            if (Interlocked.Read(ref _warpFrameGen) != job.TriggerGen || !IsLatestTrigger(in job)) return;
            var alt = job.AltCalc;
            uint[] colours = alt?.ColorBuffer ?? _calculator.ColorBuffer;
            int w = alt?.Width ?? _calculator.Width, h = alt?.Height ?? _calculator.Height, n = w * h;
            if (colours.Length < n) return;
            bool resumeTaa = true, settle = false;
            if (!PaletteWarp.TurnsHue(_calculator.ColorMap, ViewState.FractalType, ViewState.FractalParameters))
            {
                if (_warpFrameAtRest && PaletteWarp.Phase != 0f)
                {
                    if (_warpRest == null || _warpRest.Length != n) _warpRest = GC.AllocateUninitializedArray<uint>(n);
                    CopyPixels(colours, _warpRest, n);
                    _warpRestGen = job.TriggerGen;
                    _warpFrameAtRest = false;
                }
                if (PaletteWarp.Phase == 0f && _warpRestGen == job.TriggerGen && _warpRest?.Length == n)
                {
                    // Back to the frame as it was, with its anti-aliasing.
                    CopyPixels(_warpRest, colours, n);
                    _warpFrameAtRest = true;
                }
                else
                {
                    if (alt is ISupportsCheapRecolor cheap) cheap.Recolor();
                    else RecolourFromBuffers(alt);
                    if (PaletteWarp.Phase == 0f)
                    {
                        // The frame was calculated while Warp ran, so there is no resting copy: one
                        // sample's colours now, the anti-aliased frame after.
                        resumeTaa = false;
                        settle = ColourIsAveraged(alt);
                    }
                }
            }
            lock (_uploadGate)
                if (TryClaimPresent(job.Seq)) UploadProcessedBuffer(colours, w, h);
            Interlocked.Increment(ref _warpRecolors);
            if (PaletteWarp.Phase != 0f) return;
            _warpRest = null;
            if (settle) { InvalidateTaa(); ArmColorSettle(); }
            if (_warpTaaHeld)
            {
                _warpTaaHeld = false;
                var held = _warpTaaJob;
                _warpTaaJob = default;
                if (resumeTaa && held.TriggerGen == job.TriggerGen) TryScheduleNextTaaSample(in held, out _);
            }
        }

        // The frame's colour is a mean of jittered samples; a recolour from the buffers is one of them.
        private bool ColourIsAveraged(IFractalCalculator? alt)
        {
            var q = alt?.Quality ?? _calculator.Quality;
            return (q?.AaSamples ?? 1) > 1 || (alt == null && (q?.TaaMaxSamples ?? 1) > 1);
        }

        // A finished frame reached the upload tail: its buffers can be recoloured until the next Trigger.
        private void NoteWarpFrame(in FrameJob job)
        {
            if (job.TaaSampleIndex == 0) _warpFrameAtRest = PaletteWarp.Phase == 0f;
            Interlocked.Exchange(ref _warpFrameGen, job.TriggerGen);
        }

        // The buffers or the resting colours no longer belong to the frame on screen.
        private void DropWarpFrame() => Interlocked.Exchange(ref _warpFrameGen, -1);
        private void DropWarpRest() { _warpFrameAtRest = false; _warpRestGen = -1; }

        // The colours to show for a calculator's finished colours; the calculator keeps its own.
        private uint[] Warped(uint[] src, int n)
        {
            if (PaletteWarp.Phase == 0f || !PaletteWarp.TurnsHue(_calculator.ColorMap, ViewState.FractalType, ViewState.FractalParameters)) return src;
            if (_warpScratch == null || _warpScratch.Length < n) _warpScratch = GC.AllocateUninitializedArray<uint>(n);
            PaletteWarp.TurnHue(src, _warpScratch, n, PaletteWarp.Phase, _calculator.ColorMap);
            return _warpScratch;
        }

        private uint[] WarpedCopy(uint[] src)
        {
            var copy = (uint[])src.Clone();
            PaletteWarp.Turn(copy, copy.Length, _calculator.ColorMap, ViewState.FractalType, ViewState.FractalParameters);
            return copy;
        }
    }
}
