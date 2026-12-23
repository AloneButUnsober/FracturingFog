// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// SubRectTiling.cs
//
// #2199 (U3 of #2195) — whether a render can be split into exact cluster sub-rect tiles
// (FracturingFog.Rendering.ISubRectRender), and why not. The master asks before it plans
// (ServerHost wires it into the coordinator; the Server library is Engine-free) and every
// worker asks again before it renders a tile, so a tile never differs from the same pixels
// of the whole frame.
//
// A tile renders its own buffer through the whole poster pipeline, so every pass after the
// calculator must be per-pixel or must know the frame. Refused, besides what the family
// itself refuses (ISubRectRender.SubRectRefusal):
//   - Relief 3D (reads the height field around each pixel);
//   - adaptive AA with more than one sample (the mask compares neighbours);
//   - adaptive histogram equalisation (a whole-frame histogram);
//   - the coprime moire layer (its lattice is laid out from the buffer's own pixels);
//   - a checkerboard / gradient / image interior backdrop (placed by pixel position);
//   - stereo and depth outputs (warp neighbours or double the frame);
//   - a turned view and letterboxing (they render a different canvas).
// Brightness / contrast / gamma, the view transform and a solid backdrop are per-pixel.

using FracturingFog.Interefaces;
using FracturingFog.Rendering;

namespace FracturingFog.Imaging
{
    public static class SubRectTiling
    {
        /// <summary>#2266 — why an equalising two-channel theme is never tiled.</summary>
        public const string WholeFrameTheme = "the two-channel theme equalises its channels over the whole frame";

        /// <summary>#2285 — why a frame drawn as a basin field is never tiled.</summary>
        public const string BasinFieldWindow = "the basin field reads the outcomes round each pixel";

        /// <summary>Null when <paramref name="req"/> can be rendered as exact sub-rect tiles
        /// by <paramref name="calc"/> (its calculator, with <see cref="ISubRectRender.Frame"/>
        /// already set when it is a tile); else why not.</summary>
        public static string? Refusal(PosterRequest req, IFractalCalculator? calc)
        {
            if (FracturingFog.Models.TwoChannelFrame.NeedsWholeFrame(req.ColorMap)) return WholeFrameTheme;   // #2266
            if (FracturingFog.Models.BasinFieldPass.Active(req.FractalParameters)) return BasinFieldWindow;   // #2285
            if (calc is not ISubRectRender sr)
                return $"{req.FractalType} has no sub-rect render";
            if (sr.SubRectRefusal is { } own) return own;
            var fp = req.FractalParameters;
            if (fp.Relief2DEnabled) return "Relief 3D reads the height field around each pixel";
            if (req.Quality is { AaSamples: > 1 } && calc is IAdaptiveAaCalculator { AdaptiveAa.Enabled: true, MaskExact: true })
                return "adaptive anti-aliasing compares neighbouring pixels";
            if (req.HistogramEq > 0) return "adaptive histogram equalisation uses the whole frame";
            var fx = fp.Lighting;
            if (CoprimeMoire.Active(fx)) return "the moire layer is laid out from the tile's own pixels";
            if (!Interior2DBackgroundCompositor.PositionIndependent(fp, req.ColorMap?.InSetColor ?? 0xFF000000u))
                return "the interior backdrop (checkerboard, gradient or image) is placed by pixel position";
            if (fx.StereoMode != FracturingFog.Rendering.Lighting.StereoMode.Off
                || FracturingFog.Rendering.Lighting.ScreenSpacePost.WantsDepthOutput(fx))
                return "stereo and depth outputs work on the whole frame";
            if (req.ViewTurnApplies) return "a turned view renders a larger canvas";
            if (req.LetterboxInnerW > 0 && req.LetterboxInnerH > 0) return "letterboxing renders an inner frame";
            return null;
        }

        /// <summary>The master's check for a whole render of <paramref name="req"/>: builds the
        /// family's calculator (1 x 1, framed as the whole image) and asks <see cref="Refusal"/>.</summary>
        public static string? RefusalForFrame(PosterRequest req)
        {
            var calc = PosterRenderer.BuildCaptureCalculator(req, 1, 1);
            if (calc is ISubRectRender sr) sr.Frame = new SubRectFrame(req.Width, req.Height, 0, 0);
            return Refusal(req, calc);
        }
    }
}
