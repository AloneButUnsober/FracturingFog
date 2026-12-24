// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// The trust overlay on the live view (#2265): marks the shown frame's doubtful pixels (TrustMask) after the
// snapshot that Save Image, the ASCII view and exports read, so it is on none of them unless asked. Off, none of
// this runs.

using System;
using System.Threading;

using FracturingFog.Calculators;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;

namespace FracturingFog.Rendering
{
    public sealed partial class FractalRenderHost
    {
        private volatile TrustOverlaySettings _trustOverlay = new();

        // The shown frame's calculator, and its mask once one was asked for. Uploads run one at a time (_uploadGate).
        private sealed class TrustFrame
        {
            public object? Calc;
            public int W, H;
            public bool Approximate;
            public string? Nothing;   // why this frame has no mask
            public TrustOverlaySettings? For;
            public TrustMask? Mask;
        }

        private TrustFrame _trustFrame = new() { Nothing = "there is no frame yet" };

        /// <inheritdoc/>
        public TrustOverlayReport? LastTrustOverlay { get; private set; }

        /// <inheritdoc/>
        public TrustOverlaySettings TrustOverlay
        {
            get => _trustOverlay;
            set
            {
                if (value == null || value == _trustOverlay) return;
                bool shown = value.On || _trustOverlay.On;
                _trustOverlay = value;
                if (!value.On) LastTrustOverlay = null;
                if (shown) RequestOverlayRepaint();
            }
        }

        /// <summary>Remember which calculator drew the frame being uploaded; the mask is made only when it is drawn.</summary>
        private void NoteTrustFrame(uint[] src, int w, int h)
        {
            var alt = ViewState == null ? null : SelectAltCalculator(ViewState.FractalType);
            bool own = alt != null ? ReferenceEquals(alt.ColorBuffer, src) && alt.Width == w && alt.Height == h
                : ReferenceEquals(_calculator.ColorBuffer, src) && _calculator.Width == w && _calculator.Height == h;
            _trustFrame = !own
                ? new TrustFrame { Nothing = "this frame is not one view's pixels (stereo, or a composed picture)" }
                : new TrustFrame { Calc = alt != null ? alt : _calculator, W = w, H = h, Approximate = Interlocked.Read(ref _temporalSettleSeq) == _lastPresentedUploadSeq };
        }

        private void ForgetTrustFrame(string why) => _trustFrame = new TrustFrame { Nothing = why };

        private void PaintTrustOverlay(uint[] dst, int w, int h)
        {
            var s = _trustOverlay;
            // A recording of the window is an export too.
            if (!s.InExports && IsLiveRecording) return;
            try
            {
                var f = _trustFrame;
                var p = ViewState.FractalParameters ?? new FractalParameters();
                if (f.Mask == null || f.For != s)
                {
                    f.For = s;
                    f.Mask = f.Calc == null ? TrustMask.Nothing(w, h, f.Nothing!)
                        : p.Relief2DEnabled && p.Relief2DRaymarch
                            ? TrustMask.Nothing(w, h, "Relief 3D draws the view in perspective, so its pixels are not the calculated ones")
                        : TrustMask.Of(f.Calc, f.W, f.H, ViewState.FractalType, p, s, f.Approximate);
                    // #2223 — a turned view is calculated on a square canvas and shown turned.
                    if (_turnDeg != 0 && (f.Mask.Width != w || f.Mask.Height != h)) f.Mask = f.Mask.Turned(w, h, _turnDeg);
                }
                if (f.Mask.Width == w && f.Mask.Height == h) f.Mask.Paint(dst, s);
                LastTrustOverlay = f.Mask.Report;
            }
            catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or InvalidOperationException or AggregateException)
            {
                LastTrustOverlay = TrustOverlayReport.None("the frame was resized");   // under the mask: the next frame has its own
            }
        }
    }
}
