// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Imaging/PosterFraming.cs
//
// #2085 — the poster framing maths, in one place for every caller:
//   * the export (FractalRenderHost.CreatePosterRequest → PosterRenderer.WithFraming),
//   * the batch (--fit / --fit-frame / --rotate, BatchRenderer),
//   * the Poster form's live overlay (paper outline, screen frame, cut bands).
// The two geometry helpers moved here from PosterRenderer (#610), which still
// exposes them, so the UI — which does not reference Engine — draws the frame
// from the same numbers the render uses.
//
// The calculator maps the complex plane by the longest pixel axis
// (scale = 3.5 / max(W, H) / Zoom), so an output whose aspect differs from the
// on-screen window covers a different complex rectangle unless Zoom is reconciled.

using System;

namespace FracturingFog.Imaging
{
    public static class PosterFraming
    {
        /// <summary>The batch tokens for <see cref="PosterAspectMode"/> (--fit).</summary>
        public static readonly string[] FitTokens = { "crop", "more", "bars" };

        /// <summary>#610 — the Zoom multiplier that makes an output of
        /// <paramref name="ow"/>×<paramref name="oh"/> CONTAIN the whole on-screen
        /// (<paramref name="sw"/>×<paramref name="sh"/>) complex view: the on-screen
        /// span is kept on the limiting axis and the other axis reveals more fractal.
        /// 1.0 (byte-identical) when the aspects match or any dimension is non-positive.</summary>
        public static double ViewZoomFactor(int sw, int sh, int ow, int oh)
        {
            if (sw <= 0 || sh <= 0 || ow <= 0 || oh <= 0) return 1.0;
            double maxS = Math.Max(sw, sh);
            double maxO = Math.Max(ow, oh);
            double axis = Math.Max((double)sw / ow, (double)sh / oh);
            if (maxO <= 0 || axis <= 0) return 1.0;
            return (maxS / maxO) / axis;
        }

        /// <summary>#610 — the largest rect inside <paramref name="ow"/>×<paramref name="oh"/>
        /// whose aspect matches the on-screen <paramref name="sw"/>×<paramref name="sh"/>
        /// window (the letterbox inner rect). One axis equals the output; the other is
        /// reduced, and the difference becomes the surround bars.</summary>
        public static (int W, int H) LetterboxInner(int sw, int sh, int ow, int oh)
        {
            if (sw <= 0 || sh <= 0 || ow <= 0 || oh <= 0) return (ow, oh);
            double onAspect = (double)sw / sh;
            double outAspect = (double)ow / oh;
            if (onAspect > outAspect)
                return (ow, Math.Max(1, (int)Math.Round(ow / onAspect)));
            return (Math.Max(1, (int)Math.Round(oh * onAspect)), oh);
        }

        /// <summary>The pixel size the fractal is rendered at for a saved
        /// <paramref name="savedW"/>×<paramref name="savedH"/> file. A rotated poster
        /// renders the transposed (landscape) size and turns it 90° clockwise, so the
        /// file keeps the labelled size (#190).</summary>
        public static (int W, int H) RenderSize(int savedW, int savedH, bool rotate)
            => rotate ? (savedH, savedW) : (savedW, savedH);

        /// <summary>Where the on-screen view lands in a render of
        /// <paramref name="ow"/>×<paramref name="oh"/>, in that render's pixels
        /// (centred). Larger than the render on an axis = that part of the view is
        /// cut; smaller = the render shows more (or, for
        /// <see cref="PosterAspectMode.Letterbox"/>, bars) beyond it.</summary>
        public static (double W, double H) ScreenFrame(int sw, int sh, int ow, int oh, PosterAspectMode mode)
        {
            if (sw <= 0 || sh <= 0 || ow <= 0 || oh <= 0) return (ow, oh);
            int rw = ow, rh = oh;   // the buffer the fractal maps onto
            double f = 1.0;
            if (mode == PosterAspectMode.View)
                f = ViewZoomFactor(sw, sh, ow, oh);
            else if (mode == PosterAspectMode.Letterbox)
            {
                (rw, rh) = LetterboxInner(sw, sh, ow, oh);
                f = ViewZoomFactor(sw, sh, rw, rh);
            }
            // Output pixels per screen pixel: screen units/px = 3.5/max(sw,sh)/Z,
            // render units/px = 3.5/max(rw,rh)/(Z·f).
            double k = Math.Max(rw, rh) * f / Math.Max(sw, sh);
            return (sw * k, sh * k);
        }

        /// <summary>The batch token for a mode: crop / more / bars.</summary>
        public static string Token(PosterAspectMode mode) => mode switch
        {
            PosterAspectMode.View => "more",
            PosterAspectMode.Letterbox => "bars",
            _ => "crop",
        };

        /// <summary>Parse a --fit token (case-insensitive). The enum names
        /// (aspect / view / letterbox) are accepted too.</summary>
        public static bool TryParseToken(string? s, out PosterAspectMode mode)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "crop": case "fill": case "aspect": mode = PosterAspectMode.Aspect; return true;
                case "more": case "view": case "show-more": mode = PosterAspectMode.View; return true;
                case "bars": case "letterbox": mode = PosterAspectMode.Letterbox; return true;
                default: mode = PosterAspectMode.Aspect; return false;
            }
        }

        /// <summary>The form's name for a mode (#2085; the enum values stay).</summary>
        public static string Label(PosterAspectMode mode) => mode switch
        {
            PosterAspectMode.View => "Show more",
            PosterAspectMode.Letterbox => "Fit with bars",
            _ => "Fill (crop)",
        };

        /// <summary>One line on what a mode does.</summary>
        public static string Describe(PosterAspectMode mode) => mode switch
        {
            PosterAspectMode.View => "keeps your whole view; extra fractal fills the rest",
            PosterAspectMode.Letterbox => "exactly your view; bars in the out-of-bounds colour",
            _ => "fills the paper at your zoom; parts of your view may be cut",
        };
    }
}
