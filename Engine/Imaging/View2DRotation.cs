// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Engine/Imaging/View2DRotation.cs
//
// #2188 — the 2D camera track's rotation. FF's 2D calculators have no view rotation
// (KfrLocation refuses rotated views for the same reason), so a turned frame renders a
// square canvas that covers the turned w×h frame at the same pixel size, then samples it
// bilinearly into the frame. The canvas side is the frame's diagonal, so any angle fits.
// Render-then-rotate with bilinear resampling is common practice; its primary source is
// not identified (Docs/Resources-Bibliography.md, "Citations awaiting verification",
// #2188). Live view rotation is #2223.

using System;

namespace FracturingFog.Imaging
{
    /// <summary>#2188 — render-then-turn helpers for a rotated 2D frame.</summary>
    public static class View2DRotation
    {
        /// <summary>The square canvas side that covers a <paramref name="w"/>×<paramref name="h"/>
        /// frame turned by any angle: the diagonal, plus a pixel each side for the filter,
        /// with <paramref name="w"/>'s parity so the canvas pixels sit on the frame's pixel
        /// grid (a quarter or half turn then samples pixel centres exactly).</summary>
        public static int CanvasSize(int w, int h)
        {
            int d = (int)Math.Ceiling(Math.Sqrt((double)w * w + (double)h * h)) + 2;
            return ((d - w) & 1) == 0 ? d : d + 1;
        }

        /// <summary>The log10 zoom change that keeps the pixel size when the frame
        /// becomes a <paramref name="d"/>-pixel square: the 2D pixel pitch is
        /// PlaneExtent / (max(w, h) · zoom) (ViewCamera.PixelPitch).</summary>
        public static double CanvasZoomLog10(int w, int h, int d)
            => Math.Log10((double)Math.Max(w, h) / d);

        /// <summary>
        /// The <paramref name="w"/>×<paramref name="h"/> frame turned clockwise by
        /// <paramref name="rotationDeg"/> from a <paramref name="d"/>² canvas rendered at
        /// the same pixel size around the same centre (bilinear, BGRA per channel).
        /// </summary>
        public static uint[] Resample(uint[] canvas, int d, int w, int h, double rotationDeg)
        {
            ArgumentNullException.ThrowIfNull(canvas);
            if (canvas.Length < d * d) throw new ArgumentException("Canvas is smaller than d².", nameof(canvas));
            var dst = new uint[w * h];
            double th = rotationDeg * Math.PI / 180.0;
            double c = Math.Cos(th), s = Math.Sin(th);
            double half = d * 0.5 - 0.5;
            // Screen offset v (x right, y down) shows the canvas at e^(-iθ)·v: turning the
            // picture clockwise by θ.
            for (int y = 0; y < h; y++)
            {
                double vy = y + 0.5 - h * 0.5;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    double vx = x + 0.5 - w * 0.5;
                    double ux = c * vx + s * vy + half;
                    double uy = -s * vx + c * vy + half;
                    dst[row + x] = Bilinear(canvas, d, ux, uy);
                }
            }
            return dst;
        }

        private static uint Bilinear(uint[] img, int d, double x, double y)
        {
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            double fx = x - x0, fy = y - y0;
            x0 = Math.Clamp(x0, 0, d - 1); y0 = Math.Clamp(y0, 0, d - 1);
            int x1 = Math.Min(x0 + 1, d - 1), y1 = Math.Min(y0 + 1, d - 1);
            if (fx == 0 && fy == 0) return img[y0 * d + x0];
            uint p00 = img[y0 * d + x0], p10 = img[y0 * d + x1], p01 = img[y1 * d + x0], p11 = img[y1 * d + x1];
            double w00 = (1 - fx) * (1 - fy), w10 = fx * (1 - fy), w01 = (1 - fx) * fy, w11 = fx * fy;
            uint r = 0;
            for (int sh = 0; sh < 32; sh += 8)
            {
                double v = w00 * ((p00 >> sh) & 0xFF) + w10 * ((p10 >> sh) & 0xFF)
                         + w01 * ((p01 >> sh) & 0xFF) + w11 * ((p11 >> sh) & 0xFF);
                r |= (uint)Math.Clamp((int)Math.Round(v), 0, 255) << sh;
            }
            return r;
        }
    }
}
