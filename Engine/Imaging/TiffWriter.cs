// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Imaging/TiffWriter.cs
// #2211 — a real TIFF file from a straight-alpha BGRA buffer. SkiaSharp has no TIFF
// encoder, so .tif / .tiff saves used to write PNG bytes under the TIFF name.
//
// Format: TIFF Revision 6.0, Final, June 3, 1992 (Aldus Corporation; bibliography
// #tiff-6). A little-endian ("II") file with one image (IFD):
//   • 8-bit RGB (PhotometricInterpretation 2, the "Required Fields for RGB Images"
//     of Section 6), or RGB plus one extra sample when any pixel is not opaque, with
//     ExtraSamples (tag 338) = 2, unassociated alpha: the buffer's alpha is straight,
//     not premultiplied;
//   • LZW compression (Compression 5, Section 13): each strip compressed on its own,
//     starting with a ClearCode (256) and ending with EndOfInformation (257), codes
//     from 9 to 12 bits written high bit first, a ClearCode as soon as the table is
//     full; the strips are compressed in parallel;
//   • the horizontal differencing predictor (Predictor tag 317 = 2, Section 14),
//     taken per sample along each row before LZW;
//   • XResolution / YResolution / ResolutionUnit: the print DPI when one is given
//     (the Poster form, batch --dpi; ResolutionUnit 2 = inch), else ResolutionUnit
//     1 (no absolute unit) at 1:1, so a file without a DPI claims none.
// Classic TIFF offsets are 32-bit: a file over 4 GiB is refused (BigTIFF is not
// written). Pixels round-trip exactly.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace FracturingFog.Imaging
{
    public static class TiffWriter
    {
        // TIFF field types (Section 2).
        private const ushort Short = 3, Long = 4, Rational = 5;

        // Section 13 recommends about 8 K bytes of image data per strip.
        private const int StripTargetBytes = 8192;

        /// <summary>Writes <paramref name="bgra"/> (straight alpha, 0xAARRGGBB per
        /// pixel) as a TIFF file.</summary>
        public static void Write(string path, uint[] bgra, int w, int h, float dpi = 0f)
        {
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
            Write(fs, bgra, w, h, dpi);
        }

        /// <summary>Writes <paramref name="bgra"/> as a TIFF stream. A positive
        /// <paramref name="dpi"/> is written as the X and Y resolution in inches.</summary>
        public static void Write(Stream output, uint[] bgra, int w, int h, float dpi = 0f)
        {
            ArgumentNullException.ThrowIfNull(output);
            ArgumentNullException.ThrowIfNull(bgra);
            if (w <= 0 || h <= 0) throw new ArgumentException("Dimensions must be positive.");
            if (bgra.Length < (long)w * h) throw new ArgumentException("Buffer too small.", nameof(bgra));

            bool opaque = ParallelPngWriter.IsOpaque(bgra, w * h);
            int spp = opaque ? 3 : 4;
            long rowBytes = (long)w * spp;
            int rowsPer = (int)Math.Clamp(StripTargetBytes / rowBytes, 1, h);
            int strips = (h + rowsPer - 1) / rowsPer;

            var data = new byte[strips][];
            Parallel.For(0, strips, i =>
            {
                int y0 = i * rowsPer, y1 = Math.Min(h, y0 + rowsPer);
                data[i] = Lzw(Predicted(bgra, w, y0, y1, spp));
            });

            // Layout: header, IFD, the values that do not fit in an entry, the strips.
            var tags = new List<(ushort Tag, ushort Type, uint Count, uint Value, byte[]? Extra)>();
            byte[] bits = new byte[spp * 2];
            for (int s = 0; s < spp; s++) BinaryPrimitives.WriteUInt16LittleEndian(bits.AsSpan(s * 2), 8);
            (uint num, uint den, ushort unit) = Resolution(dpi);
            byte[] res = new byte[8];
            BinaryPrimitives.WriteUInt32LittleEndian(res, num);
            BinaryPrimitives.WriteUInt32LittleEndian(res.AsSpan(4), den);

            tags.Add((256, Long, 1, (uint)w, null));                 // ImageWidth
            tags.Add((257, Long, 1, (uint)h, null));                 // ImageLength
            tags.Add((258, Short, (uint)spp, 0, bits));              // BitsPerSample 8,8,8(,8)
            tags.Add((259, Short, 1, 5, null));                      // Compression = LZW
            tags.Add((262, Short, 1, 2, null));                      // PhotometricInterpretation = RGB
            tags.Add((273, Long, (uint)strips, 0, new byte[strips * 4]));   // StripOffsets (filled below)
            tags.Add((277, Short, 1, (uint)spp, null));              // SamplesPerPixel
            tags.Add((278, Long, 1, (uint)rowsPer, null));           // RowsPerStrip
            var counts = new byte[strips * 4];
            for (int i = 0; i < strips; i++) BinaryPrimitives.WriteUInt32LittleEndian(counts.AsSpan(i * 4), (uint)data[i].Length);
            tags.Add((279, Long, (uint)strips, 0, counts));          // StripByteCounts
            tags.Add((282, Rational, 1, 0, res));                    // XResolution
            tags.Add((283, Rational, 1, 0, res));                    // YResolution
            tags.Add((284, Short, 1, 1, null));                      // PlanarConfiguration = chunky
            tags.Add((296, Short, 1, unit, null));                   // ResolutionUnit
            tags.Add((317, Short, 1, 2, null));                      // Predictor = horizontal differencing
            if (!opaque) tags.Add((338, Short, 1, 2, null));         // ExtraSamples = unassociated alpha

            // A value fits in the entry when it is at most 4 bytes; a single strip's
            // offset and count are stored in the entry too.
            static bool Inline(byte[]? extra) => extra == null || extra.Length <= 4;
            long pos = 8 + 2 + tags.Count * 12 + 4;
            var extraAt = new long[tags.Count];
            for (int t = 0; t < tags.Count; t++)
            {
                if (Inline(tags[t].Extra)) continue;
                pos += pos & 1;                                      // values start on a word boundary
                extraAt[t] = pos;
                pos += tags[t].Extra!.Length;
            }
            pos += pos & 1;
            int offsetsTag = tags.FindIndex(x => x.Tag == 273);
            var offsets = tags[offsetsTag].Extra!;
            for (int i = 0; i < strips; i++)
            {
                if (pos + data[i].Length > uint.MaxValue)
                    throw new IOException($"A {w} x {h} TIFF needs more than 4 GiB, the limit of a classic TIFF file. Save as PNG or EXR instead.");
                BinaryPrimitives.WriteUInt32LittleEndian(offsets.AsSpan(i * 4), (uint)pos);
                pos += data[i].Length;
            }

            var head = new byte[8];
            head[0] = (byte)'I'; head[1] = (byte)'I';
            BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(2), 42);
            BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(4), 8);
            output.Write(head);

            var ifd = new byte[2 + tags.Count * 12 + 4];
            BinaryPrimitives.WriteUInt16LittleEndian(ifd, (ushort)tags.Count);
            for (int t = 0; t < tags.Count; t++)
            {
                var e = ifd.AsSpan(2 + t * 12, 12);
                var (tag, type, count, value, extra) = tags[t];
                BinaryPrimitives.WriteUInt16LittleEndian(e, tag);
                BinaryPrimitives.WriteUInt16LittleEndian(e[2..], type);
                BinaryPrimitives.WriteUInt32LittleEndian(e[4..], count);
                if (extra == null)
                {
                    if (type == Short) BinaryPrimitives.WriteUInt16LittleEndian(e[8..], (ushort)value);
                    else BinaryPrimitives.WriteUInt32LittleEndian(e[8..], value);
                }
                else if (extra.Length <= 4) extra.CopyTo(e[8..]);    // left-justified in the entry
                else BinaryPrimitives.WriteUInt32LittleEndian(e[8..], (uint)extraAt[t]);
            }
            output.Write(ifd);                                       // next IFD offset 0: one image

            long at = 8 + ifd.Length;
            for (int t = 0; t < tags.Count; t++)
            {
                if (Inline(tags[t].Extra)) continue;
                if (at < extraAt[t]) { output.WriteByte(0); at++; }
                output.Write(tags[t].Extra!);
                at += tags[t].Extra!.Length;
            }
            if ((at & 1) != 0) { output.WriteByte(0); at++; }
            foreach (var d in data) output.Write(d);
        }

        /// <summary>The resolution fields for a DPI: (numerator, denominator, unit).
        /// No DPI writes unit 1 (no absolute unit) at 1:1.</summary>
        public static (uint Num, uint Den, ushort Unit) Resolution(float dpi)
        {
            if (!(dpi > 0) || float.IsInfinity(dpi)) return (1, 1, 1);
            double d = Math.Round(dpi * 100.0);
            if (d > uint.MaxValue) d = uint.MaxValue;
            uint num = (uint)Math.Max(1, d), den = 100;
            uint g = Gcd(num, den);
            return (num / g, den / g, 2);

            static uint Gcd(uint a, uint b) { while (b != 0) (a, b) = (b, a % b); return a; }
        }

        // Rows y0..y1 as 8-bit R, G, B(, A) samples with the horizontal differencing
        // predictor applied: each sample minus the same sample of the pixel to its left.
        public static byte[] Predicted(uint[] bgra, int w, int y0, int y1, int spp)
        {
            var o = new byte[(long)w * (y1 - y0) * spp];
            int k = 0;
            for (int y = y0; y < y1; y++)
            {
                int row = y * w;
                byte pr = 0, pg = 0, pb = 0, pa = 0;
                for (int x = 0; x < w; x++)
                {
                    uint c = bgra[row + x];
                    byte r = (byte)(c >> 16), g = (byte)(c >> 8), b = (byte)c, a = (byte)(c >> 24);
                    o[k++] = (byte)(r - pr); o[k++] = (byte)(g - pg); o[k++] = (byte)(b - pb);
                    if (spp == 4) o[k++] = (byte)(a - pa);
                    pr = r; pg = g; pb = b; pa = a;
                }
            }
            return o;
        }

        // TIFF LZW (Section 13). The string table is a hash of (prefix code, next byte)
        // to code; codes are packed high bit first. After each code is written and an
        // entry added, the next free entry decides the width: one past the largest
        // code of the current width moves to the next width, and entry 4094 in use
        // writes a 12-bit ClearCode and starts over at 9 bits.
        public static byte[] Lzw(byte[] src)
        {
            const int Clear = 256, Eoi = 257, First = 258, MaxCode = 4094;
            const int HashSize = 8191;   // prime, about twice the 4096 entries
            var keys = new int[HashSize];
            var codes = new short[HashSize];
            var outp = new MemoryStream(src.Length / 2 + 16);
            ulong acc = 0;
            int accBits = 0, width = 9, next = First;

            void Put(int code)
            {
                acc = (acc << width) | (uint)code;
                accBits += width;
                while (accBits >= 8)
                {
                    accBits -= 8;
                    outp.WriteByte((byte)(acc >> accBits));
                }
            }
            void Reset()
            {
                Array.Fill(keys, -1);
                next = First;
                width = 9;
            }
            // After a code is written and the table grows by one entry.
            void Grew()
            {
                next++;
                if (next == MaxCode) { Put(Clear); Reset(); }
                else if (next > (1 << width) - 1) width++;
            }

            Reset();
            Put(Clear);
            if (src.Length == 0) { Put(Eoi); Flush(); return outp.ToArray(); }
            int prefix = src[0];
            for (int i = 1; i < src.Length; i++)
            {
                int k = src[i];
                int key = (prefix << 8) | k;
                int hix = (int)((uint)(key * 2654435761u) % HashSize);
                while (keys[hix] != -1 && keys[hix] != key) hix = hix == 0 ? HashSize - 1 : hix - 1;
                if (keys[hix] == key) { prefix = codes[hix]; continue; }
                Put(prefix);
                keys[hix] = key;
                codes[hix] = (short)next;
                Grew();
                prefix = k;
            }
            Put(prefix);
            // The last code counts toward the width too (Section 13), so the
            // EndOfInformation code is written at the width the reader expects.
            next++;
            if (next == MaxCode) { Put(Clear); Reset(); }
            else if (next > (1 << width) - 1) width++;
            Put(Eoi);
            Flush();
            return outp.ToArray();

            void Flush()
            {
                if (accBits > 0) outp.WriteByte((byte)(acc << (8 - accBits)));
                accBits = 0;
            }
        }
    }
}
