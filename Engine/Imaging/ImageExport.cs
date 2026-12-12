// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Imaging/ImageExport.cs
//
// Shell-neutral image-IO + contrast helpers extracted verbatim from the
// MainForm WinForms partials (ImageCapture.cs / MainForm.cs). Both shells
// (the legacy WinForms WinExe and the Avalonia App) call these.
//
// Phase X.A / Slice A.7 — fully cross-platform. All System.Drawing.Common
// dependencies (Bitmap, Graphics, Font, Pen, Brush, ImageFormat) have moved
// to FracturingFog.Imaging.ImageExportGdi in the Windows-only
// FracturingFog.Win assembly. This file uses only:
//   * SkiaSharp for pixel save + watermark composition (cross-platform)
//   * System.Drawing.Primitives (Color struct) which ships with the BCL
//     and has no GDI+ dependency.

using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using SkiaSharp;
using FracturingFog.Models;

namespace FracturingFog.Imaging
{
    /// <summary>Cross-platform BGRA-buffer → file save pipeline + watermark +
    /// contrast colour helpers. Uses SkiaSharp end-to-end. Windows-only legacy
    /// callers that need the System.Drawing.Imaging.ImageFormat overloads
    /// should use <see cref="ImageExportGdi"/> in FracturingFog.Win.</summary>
    public static class ImageExport
    {
        // ── Public Save overloads (portable ImageFileFormat path) ─────────

        /// <summary>Write a BGRA <paramref name="pixels"/> buffer to
        /// <paramref name="path"/> using the portable <see cref="ImageFileFormat"/>
        /// token. When a string watermark is supplied it is composited via
        /// SkiaSharp on every platform (consistent rendering).</summary>
        public static void SavePixelsToFile(
            uint[] pixels, int w, int h, string path, ImageFileFormat format,
            string watermarkText, Color fontColor, string subText = "", bool poster = false,
            float dpi = 0f, ExrCompression exrCompression = ExrCompression.None)
        {
            // S7 — EXR routes to the float writer, not Skia. Watermark text is a
            // display-space overlay; a scene-linear HDR export has no watermark.
            if (IsExr(format, path)) { OpenExrWriter.WriteBgra8(path, pixels, w, h, compression: exrCompression); return; }

            // #68 — ICO is a multi-res icon container, not a Skia format, and an
            // icon-sized watermark is meaningless — write it and return.
            if (IsIco(format, path)) { WriteIco(pixels, w, h, path); return; }

            // #2211 — TIFF is written by TiffWriter (SkiaSharp has no TIFF encoder).
            if (IsTiff(format, path))
            {
                SaveTiff(pixels, w, h, path, dpi, string.IsNullOrEmpty(watermarkText)
                    ? null : DefaultWatermark(watermarkText, subText, fontColor));
                return;
            }

            if (string.IsNullOrEmpty(watermarkText)) { SaveBgraSkia(pixels, w, h, path, format, dpi); return; }
            SaveWithWatermark(pixels, w, h, path, format, dpi,
                DefaultWatermark(watermarkText, subText, fontColor), poster);
        }

        /// <summary>Save BGRA pixels then composite a resolved watermark on
        /// top via SkiaSharp. <paramref name="poster"/> no longer selects a
        /// layout — WatermarkPainterSkia scales the watermark from the image
        /// dimensions, so posters, wallpapers and screenshots all agree with
        /// the on-screen overlay. The parameter is retained for callers.</summary>
        public static void SavePixelsToFile(
            uint[] pixels, int w, int h, string path, ImageFileFormat format,
            WatermarkRender? wm, bool poster = false, float dpi = 0f,
            ExrCompression exrCompression = ExrCompression.None)
        {
            // S7 — EXR routes to the float writer, no watermark (see above).
            if (IsExr(format, path)) { OpenExrWriter.WriteBgra8(path, pixels, w, h, compression: exrCompression); return; }

            // #68 — ICO container, no watermark (see above).
            if (IsIco(format, path)) { WriteIco(pixels, w, h, path); return; }

            bool hasWm = wm != null && (!string.IsNullOrEmpty(wm.TopText) || !string.IsNullOrEmpty(wm.SubText));

            // #2211 — TIFF is written by TiffWriter (SkiaSharp has no TIFF encoder).
            if (IsTiff(format, path)) { SaveTiff(pixels, w, h, path, dpi, hasWm ? wm : null); return; }

            if (!hasWm) { SaveBgraSkia(pixels, w, h, path, format, dpi); return; }

            SaveWithWatermark(pixels, w, h, path, format, dpi, wm!, poster);
        }

        // #1640 — an opaque PNG gets its watermark painted in memory and is encoded
        // once. The old route (encode, decode, paint, encode again) doubled the
        // encode; for opaque pixels the decoded premultiplied bitmap equals the
        // buffer, so both routes paint the same pixels. Translucent frames and the
        // other formats keep the old route (a JPEG's watermark is painted over the
        // decoded JPEG, which this must not change).
        private static void SaveWithWatermark(uint[] pixels, int w, int h, string path,
            ImageFileFormat format, float dpi, WatermarkRender wm, bool poster)
        {
            if (MapToSkiaFormat(format, path, out _) == SKEncodedImageFormat.Png
                && pixels.Length >= w * h && ParallelPngWriter.IsOpaque(pixels, w * h))
            {
                ParallelPngWriter.Write(path, PaintWatermark(pixels, w, h, wm), w, h, dpi);   // #2085: pHYs
                return;
            }
            SaveBgraSkia(pixels, w, h, path, format, dpi);
            CompositeWatermarkRenderSkia(path, format, wm, poster);
        }

        // The decode route's surface (Bgra8888 premultiplied) with the buffer drawn on
        // it, the watermark painted, and the result read back as straight BGRA.
        private static uint[] PaintWatermark(uint[] pixels, int w, int h, WatermarkRender wm)
        {
            var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var bmp = new SKBitmap(info);
            unsafe
            {
                fixed (uint* src = pixels)
                    Buffer.MemoryCopy(src, (void*)bmp.GetPixels(), (long)w * h * 4, (long)w * h * 4);
            }
            using var surface = SKSurface.Create(info);
            surface.Canvas.DrawBitmap(bmp, 0, 0);
            WatermarkPainterSkia.Paint(surface.Canvas, wm, w, h);
            var outPx = new uint[w * h];
            unsafe
            {
                fixed (uint* dst = outPx)
                    surface.ReadPixels(info.WithAlphaType(SKAlphaType.Unpremul), (IntPtr)dst, w * 4, 0, 0);
            }
            return outPx;
        }

        /// <summary>#2211 — true when the save should produce a TIFF file: the explicit
        /// <see cref="ImageFileFormat.Tiff"/> token or a <c>.tif</c> / <c>.tiff</c>
        /// extension under <see cref="ImageFileFormat.Auto"/>.</summary>
        internal static bool IsTiff(ImageFileFormat format, string path) =>
            format == ImageFileFormat.Tiff
            || (format == ImageFileFormat.Auto
                && Path.GetExtension(path).ToLowerInvariant() is ".tif" or ".tiff");

        // #2211 — the watermark (if any) is painted into the pixels, then one TIFF
        // encode with the DPI (XResolution / YResolution in inches when dpi > 0).
        private static void SaveTiff(uint[] pixels, int w, int h, string path, float dpi, WatermarkRender? wm)
        {
            if (pixels.Length < w * h) throw new ArgumentException("Buffer too small.", nameof(pixels));
            TiffWriter.Write(path, wm == null ? pixels : PaintWatermark(pixels, w, h, wm), w, h, dpi);
        }

        /// <summary>True when the save should produce an OpenEXR file — either the
        /// explicit <see cref="ImageFileFormat.Exr"/> token or an <c>.exr</c>
        /// extension under <see cref="ImageFileFormat.Auto"/>.</summary>
        private static bool IsExr(ImageFileFormat format, string path) =>
            format == ImageFileFormat.Exr
            || (format == ImageFileFormat.Auto
                && Path.GetExtension(path).Equals(".exr", StringComparison.OrdinalIgnoreCase));

        /// <summary>True when the save should produce a Windows ICO file — either
        /// the explicit <see cref="ImageFileFormat.Ico"/> token or an <c>.ico</c>
        /// extension under <see cref="ImageFileFormat.Auto"/>.</summary>
        private static bool IsIco(ImageFileFormat format, string path) =>
            format == ImageFileFormat.Ico
            || (format == ImageFileFormat.Auto
                && Path.GetExtension(path).Equals(".ico", StringComparison.OrdinalIgnoreCase));

        // ── SkiaSharp save path ───────────────────────────────────────────
        //
        // BGRA uint[] -> SKBitmap.InstallPixels -> SKImage.Encode. Matches
        // GDI+ output bit-identically for PNG/BMP. JPEG/WebP fall through to
        // SkiaSharp quality 95 (visually lossless). TIFF never reaches here: it is
        // written by TiffWriter (#2211; SkiaSharp does not encode TIFF).

        private static void SaveBgraSkia(uint[] pixels, int w, int h, string path,
            ImageFileFormat format, float dpi)
        {
            // F10.3 — the render buffer carries STRAIGHT (non-premultiplied)
            // alpha (GradientColorMap.MapNormalized packs the interpolated
            // coverage byte directly), so the bitmap must be declared Unpremul.
            // For opaque pixels (A=255, every built-in theme + all output before
            // F10) premul == unpremul byte-for-byte, so existing PNGs are
            // unchanged; only an authored translucent theme now encodes correctly
            // instead of having its RGB divided by alpha at encode time.
            // #1073 — GIF is hand-encoded from BGRA bytes anyway, and the buffer
            // already IS straight-alpha BGRA: encode it directly instead of copying
            // it into a Skia image and reading it back (one fewer native copy whose
            // failure would otherwise encode uninitialised memory).
            if (MapToSkiaFormat(format, path, out _) == SKEncodedImageFormat.Gif)
            {
                if (pixels.Length < w * h) throw new ArgumentException("Buffer too small.", nameof(pixels));
                GifEncoder.Write(path,
                    System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan(0, w * h)), w, h);
                return;
            }

            // #1640 — PNG through the parallel writer: same pixels, ~14× faster at
            // 4K than Skia's encoder.
            if (MapToSkiaFormat(format, path, out _) == SKEncodedImageFormat.Png)
            {
                if (pixels.Length < w * h) throw new ArgumentException("Buffer too small.", nameof(pixels));
                ParallelPngWriter.Write(path, pixels, w, h, dpi);   // #2085: pHYs when dpi > 0
                return;
            }

            var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            using var bmp = new SKBitmap(info);
            unsafe
            {
                fixed (uint* src = pixels)
                {
                    Buffer.MemoryCopy(src, (void*)bmp.GetPixels(),
                        (long)w * h * 4, (long)w * h * 4);
                }
            }

            SKEncodedImageFormat skFmt = MapToSkiaFormat(format, path, out bool unsupportedTiff);
            int quality = skFmt == SKEncodedImageFormat.Jpeg ? 95 : 100;

            using var image = SKImage.FromBitmap(bmp);
            EncodeImageToFile(image, skFmt, quality, path);

            if (unsupportedTiff)
                Debug.WriteLine($"SaveBgraSkia: TIFF reached the Skia path; saved {path} as PNG.");
            // DPI metadata: PNG carries it through ParallelPngWriter's pHYs chunk
            // above (#2085), TIFF through TiffWriter (#2211). JPEG JFIF / WebP / BMP
            // would need manual injection; SkiaSharp does not expose it, so those
            // declare the encoder default. Documented gap.
            _ = dpi;
        }

        // Portable ImageFileFormat → SKEncodedImageFormat mapping.
        private static SKEncodedImageFormat MapToSkiaFormat(
            ImageFileFormat format, string path, out bool unsupportedTiff)
        {
            unsupportedTiff = false;
            switch (format)
            {
                case ImageFileFormat.Png:  return SKEncodedImageFormat.Png;
                case ImageFileFormat.Jpeg: return SKEncodedImageFormat.Jpeg;
                case ImageFileFormat.Bmp:  return SKEncodedImageFormat.Bmp;
                case ImageFileFormat.Gif:  return SKEncodedImageFormat.Gif;
                case ImageFileFormat.Webp: return SKEncodedImageFormat.Webp;
                case ImageFileFormat.Tiff:
                    unsupportedTiff = true;
                    return SKEncodedImageFormat.Png;
                case ImageFileFormat.Auto:
                default:
                    return MapExtToSkiaFormat(path);
            }
        }

        private static SKEncodedImageFormat MapExtToSkiaFormat(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext switch
            {
                ".jpg" or ".jpeg" => SKEncodedImageFormat.Jpeg,
                ".bmp" => SKEncodedImageFormat.Bmp,
                ".webp" => SKEncodedImageFormat.Webp,
                ".gif" => SKEncodedImageFormat.Gif,
                _ => SKEncodedImageFormat.Png,
            };
        }

        // ── SkiaSharp watermark composition ───────────────────────────────

        private static WatermarkRender DefaultWatermark(string topText, string subText, Color fontColor)
        {
            // The string overload has no placement/justify of its own — it is
            // the default bottom-right region/theme watermark by definition.
            return new WatermarkRender
            {
                TopText = topText ?? string.Empty,
                SubText = subText ?? string.Empty,
                TextColor = new RgbDef(fontColor.R, fontColor.G, fontColor.B),
                Placement = WatermarkPlacement.Bottom,
                Justify = WatermarkJustify.Right,
                IsCustom = false,
            };
        }

        private static void CompositeWatermarkRenderSkia(
            string path, ImageFileFormat format, WatermarkRender wm, bool poster)
        {
            using var existing = SKBitmap.Decode(path);
            if (existing == null) return;
            int width = existing.Width;
            int height = existing.Height;

            using var surface = SKSurface.Create(existing.Info);
            var canvas = surface.Canvas;
            canvas.DrawBitmap(existing, 0, 0);

            // Shared painter: same geometry, fonts, stacking and placement the
            // live overlay uses, scaled up so a high-res export's watermark
            // covers the same fraction of the frame as it does on screen.
            // `poster` no longer selects a layout — size follows the image.
            WatermarkPainterSkia.Paint(canvas, wm, width, height);

            using var snap = surface.Snapshot();
            SKEncodedImageFormat skFmt = MapToSkiaFormat(format, path, out _);
            EncodeImageToFile(snap, skFmt, 100, path);
        }

        // ── Encode dispatch ───────────────────────────────────────────────
        //
        // Skia's built-in encoders cover PNG / JPEG / WEBP only. BMP and GIF
        // are DECODE-ONLY: SKImage.Encode returns a null SKData for them, which
        // NRE'd at data.SaveTo (the "object reference not set" crash on Save-as-
        // BMP). BMP has a trivial uncompressed layout so we write it by hand;
        // GIF routes through the hand-rolled GifEncoder (median-cut quantize +
        // GIF-LZW, #68 slice 2). Any other decode-only format falls back to a
        // PNG encode so the save still succeeds instead of throwing.
        public static void EncodeImageToFile(
            SKImage image, SKEncodedImageFormat skFmt, int quality, string path)
        {
            if (skFmt == SKEncodedImageFormat.Bmp)
            {
                WriteBmp32(image, path);
                return;
            }

            if (skFmt == SKEncodedImageFormat.Gif)
            {
                WriteGif(image, path);
                return;
            }

            using (var data = image.Encode(skFmt, quality))
            {
                if (data != null)
                {
                    using var fs = File.Create(path);
                    data.SaveTo(fs);
                    return;
                }
            }

            // Decode-only format — Skia handed back null. Save PNG.
            using (var png = image.Encode(SKEncodedImageFormat.Png, 100))
            using (var fs = File.Create(path))
                png.SaveTo(fs);
            Debug.WriteLine($"EncodeImageToFile: {skFmt} unsupported by SkiaSharp encode; saved {path} as PNG.");
        }

        // Read the image's BGRA pixels and hand them to the portable GIF encoder
        // (#68 slice 2). SkiaSharp cannot encode GIF; GifEncoder quantizes to a
        // 256-colour palette (median cut), preserves 1-bit transparency, and
        // LZW-compresses the index stream.
        private static void WriteGif(SKImage image, string path)
        {
            int w = image.Width, h = image.Height;
            var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            using var bmp = new SKBitmap(info);
            ReadPixelsOrThrow(image, info, bmp);
            GifEncoder.Write(path, bmp.GetPixelSpan(), w, h);
        }

        // #1073 — a new SKBitmap's pixel memory is uninitialised; if ReadPixels
        // fails (it reports it only through its bool) the writers would encode
        // whatever was in that memory. Fail loudly instead.
        private static void ReadPixelsOrThrow(SKImage image, SKImageInfo info, SKBitmap bmp)
        {
            if (!image.ReadPixels(info, bmp.GetPixels(), info.RowBytes, 0, 0))
                throw new InvalidOperationException(
                    $"SKImage.ReadPixels failed ({image.Width}x{image.Height} -> {info.ColorType}/{info.AlphaType}); refusing to encode uninitialised pixels.");
        }

        // Hand-rolled 32-bpp bottom-up BI_RGB BMP writer. SkiaSharp cannot
        // encode BMP; the pixel layout is Bgra8888 (matches BMP's native BGRA
        // byte order) so the rows copy straight through, emitted bottom-up.
        private static void WriteBmp32(SKImage image, string path)
        {
            int w = image.Width, h = image.Height;
            var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            using var bmp = new SKBitmap(info);
            ReadPixelsOrThrow(image, info, bmp);
            ReadOnlySpan<byte> px = bmp.GetPixelSpan();

            int rowBytes = w * 4;           // 32-bpp rows are already 4-byte aligned
            long pixelBytes = (long)rowBytes * h;
            const int headerBytes = 14 + 40;

            using var fs = File.Create(path);
            using var bw = new BinaryWriter(fs);
            // BITMAPFILEHEADER
            bw.Write((ushort)0x4D42);                       // 'BM'
            bw.Write((uint)(headerBytes + pixelBytes));     // bfSize
            bw.Write((ushort)0);                            // bfReserved1
            bw.Write((ushort)0);                            // bfReserved2
            bw.Write((uint)headerBytes);                    // bfOffBits
            // BITMAPINFOHEADER
            bw.Write((uint)40);                             // biSize
            bw.Write(w);                                    // biWidth
            bw.Write(h);                                    // biHeight (+ = bottom-up)
            bw.Write((ushort)1);                            // biPlanes
            bw.Write((ushort)32);                           // biBitCount
            bw.Write((uint)0);                              // biCompression = BI_RGB
            bw.Write((uint)pixelBytes);                     // biSizeImage
            bw.Write(2835);                                 // biXPelsPerMeter (~72 dpi)
            bw.Write(2835);                                 // biYPelsPerMeter
            bw.Write((uint)0);                              // biClrUsed
            bw.Write((uint)0);                              // biClrImportant
            // Pixel data — source is top-down, BMP bottom-up: emit last row first.
            for (int y = h - 1; y >= 0; y--)
                bw.Write(px.Slice(y * rowBytes, rowBytes));
        }

        // ── ICO writer (#68 slice 1) ──────────────────────────────────────
        //
        // Windows .ico is a small container: an ICONDIR header + one
        // ICONDIRENTRY per image + the image blobs. Modern icons embed a full
        // PNG per entry (Vista+), which keeps 32-bit alpha and avoids the
        // legacy AND-mask. We center-crop the frame to a square (icons are
        // square) and emit a multi-resolution set (16 / 32 / 48 / 256, capped
        // to the cropped side) so the OS can pick the size it needs.
        private static readonly int[] IcoSizes = { 16, 32, 48, 256 };

        private static void WriteIco(uint[] pixels, int w, int h, string path)
        {
            // Source bitmap over the BGRA buffer (straight alpha, matches
            // SaveBgraSkia's Unpremul declaration).
            var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            using var full = new SKBitmap(info);
            unsafe
            {
                fixed (uint* src = pixels)
                {
                    Buffer.MemoryCopy(src, (void*)full.GetPixels(),
                        (long)w * h * 4, (long)w * h * 4);
                }
            }
            using var srcImage = SKImage.FromBitmap(full);

            // Center-crop to the shorter side so the icon is square with no
            // stretch. The largest entry is the cropped side, capped at 256
            // (the ICO format's maximum single-frame dimension).
            int side = Math.Min(w, h);
            int ox = (w - side) / 2;
            int oy = (h - side) / 2;
            var srcRect = SKRect.Create(ox, oy, side, side);

            // Distinct target sizes ≤ side, plus min(side, 256) as the top
            // resolution so a large frame still yields a crisp 256 icon.
            var sizeSet = new System.Collections.Generic.SortedSet<int>();
            foreach (int s in IcoSizes) if (s <= side) sizeSet.Add(s);
            sizeSet.Add(Math.Min(side, 256));

            var sampling = new SKSamplingOptions(SKCubicResampler.Mitchell);
            var blobs = new System.Collections.Generic.List<(int size, byte[] png)>();
            foreach (int size in sizeSet)
            {
                var di = new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Unpremul);
                using var surface = SKSurface.Create(di);
                surface.Canvas.Clear(SKColors.Transparent);
                surface.Canvas.DrawImage(srcImage, srcRect,
                    SKRect.Create(0, 0, size, size), sampling, paint: null);
                using var snap = surface.Snapshot();
                using var data = snap.Encode(SKEncodedImageFormat.Png, 100);
                if (data != null) blobs.Add((size, data.ToArray()));
            }

            // Assemble the container: ICONDIR (6) + ICONDIRENTRY×N (16 each) +
            // the PNG blobs back to back.
            int n = blobs.Count;
            int offset = 6 + 16 * n;

            using var fs = File.Create(path);
            using var bw = new BinaryWriter(fs);
            // ICONDIR
            bw.Write((ushort)0);          // idReserved
            bw.Write((ushort)1);          // idType = 1 (icon)
            bw.Write((ushort)n);          // idCount
            // ICONDIRENTRY[]
            foreach (var (size, png) in blobs)
            {
                // Width/height of 0 encodes 256 (the byte field maxes at 255).
                bw.Write((byte)(size >= 256 ? 0 : size));
                bw.Write((byte)(size >= 256 ? 0 : size));
                bw.Write((byte)0);        // bColorCount (0 = truecolor)
                bw.Write((byte)0);        // bReserved
                bw.Write((ushort)1);      // wPlanes
                bw.Write((ushort)32);     // wBitCount
                bw.Write((uint)png.Length); // dwBytesInRes
                bw.Write((uint)offset);   // dwImageOffset
                offset += png.Length;
            }
            // Image blobs
            foreach (var (_, png) in blobs)
                bw.Write(png);
        }

        // ── Contrast picker ───────────────────────────────────────────────

        /// <summary>
        /// Returns a colour that contrasts well against <paramref name="swatch"/>.
        /// When <paramref name="watermark"/> is true and a pixel buffer is supplied,
        /// the method samples the lower-right region of the image (where the
        /// watermark will be placed) instead of using the swatch, yielding a colour
        /// that is always readable against the actual rendered content.
        /// </summary>
        public static Color ComputeContrastColor(
            Color swatch,
            bool watermark = false,
            uint[]? pixels = null,
            int imgW = 0,
            int imgH = 0)
        {
            Color baseColor = swatch;

            if (watermark && pixels != null && imgW > 0 && imgH > 0)
            {
                const int regionW = 320;
                const int regionH = 46;
                int x0 = Math.Max(0, imgW - regionW - 20);
                int y0 = Math.Max(0, imgH - regionH - 2);
                int x1 = Math.Min(imgW, imgW);
                int y1 = Math.Min(imgH, imgH);

                long sumR = 0, sumG = 0, sumB = 0, count = 0;
                for (int row = y0; row < y1; row++)
                {
                    int rb = row * imgW;
                    for (int col = x0; col < x1; col++)
                    {
                        uint p = pixels[rb + col];
                        sumR += (p >> 16) & 0xFF;
                        sumG += (p >> 8) & 0xFF;
                        sumB += p & 0xFF;
                        count++;
                    }
                }

                if (count > 0)
                    baseColor = Color.FromArgb(
                        (int)(sumR / count),
                        (int)(sumG / count),
                        (int)(sumB / count));
            }

            float r = baseColor.R / 255f, g = baseColor.G / 255f, b = baseColor.B / 255f;
            float cmax = System.Math.Max(r, System.Math.Max(g, b));
            float cmin = System.Math.Min(r, System.Math.Min(g, b));
            float delta = cmax - cmin;
            float l = (cmax + cmin) * 0.5f;
            float h2 = 0f;
            if (delta > 0.001f)
            {
                if (cmax == r) h2 = ((g - b) / delta) % 6f;
                else if (cmax == g) h2 = (b - r) / delta + 2f;
                else h2 = (r - g) / delta + 4f;
                h2 = (h2 / 6f + 1f) % 1f;
            }
            float s2 = delta < 0.001f ? 0f : delta / (1f - System.Math.Abs(2f * l - 1f));
            float hc = (h2 + 0.5f) % 1f;
            float lc = l < 0.5f
                ? System.Math.Clamp(1f - l * 0.6f, 0.65f, 1.0f)
                : System.Math.Clamp(1f - l * 1.4f, 0.0f, 0.35f);
            float sc = System.Math.Clamp(s2 * 0.5f + 0.5f, 0.5f, 1.0f);
            float cv = (1f - System.Math.Abs(2f * lc - 1f)) * sc;
            float xv = cv * (1f - System.Math.Abs((hc * 6f) % 2f - 1f));
            float m = lc - cv * 0.5f;
            float rr, gg, bb;
            switch ((int)(hc * 6f))
            {
                case 0: rr = cv; gg = xv; bb = 0; break;
                case 1: rr = xv; gg = cv; bb = 0; break;
                case 2: rr = 0; gg = cv; bb = xv; break;
                case 3: rr = 0; gg = xv; bb = cv; break;
                case 4: rr = xv; gg = 0; bb = cv; break;
                default: rr = cv; gg = 0; bb = xv; break;
            }
            int alpha = watermark ? 205 : 255;
            return Color.FromArgb(
                alpha,
                (int)System.Math.Clamp((rr + m) * 255f, 0, 255),
                (int)System.Math.Clamp((gg + m) * 255f, 0, 255),
                (int)System.Math.Clamp((bb + m) * 255f, 0, 255));
        }

        /// <summary>Backward-compatible overload used by the grid overlay
        /// (no pixel sampling).</summary>
        public static Color ComputeContrastColorSimple(Color swatch, bool fade = false)
        {
            var c = ComputeContrastColor(swatch);
            return fade ? Color.FromArgb(75, c.R, c.G, c.B) : c;
        }
    }
}
