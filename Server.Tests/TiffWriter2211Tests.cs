// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2211 — .tif / .tiff saves write real TIFF (they used to be PNG bytes under a TIFF
// name). The check is an independent reader written from the TIFF 6.0 text: the IFD,
// the LZW decoding procedure of Section 13 (its pseudocode, a string table of byte
// arrays — not the writer's hash), and the Section 14 predictor undone. Pixels must
// come back exactly.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FracturingFog.Imaging;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class TiffWriter2211Tests
{
    private sealed record Tiff(int W, int H, int Spp, Dictionary<int, uint[]> Tags, uint[] Pixels, byte[] Bytes);

    private static uint[] Field(byte[] f, int type, int count, Span<byte> entry)
    {
        int size = type switch { 3 => 2, 4 => 4, 5 => 8, _ => 1 } * count;
        int at = size <= 4 ? -1 : (int)BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
        ReadOnlySpan<byte> src = at < 0 ? entry.Slice(8, 4) : f.AsSpan(at, size);
        var v = new uint[type == 5 ? count * 2 : count];
        for (int i = 0; i < v.Length; i++)
            v[i] = type == 3 ? BinaryPrimitives.ReadUInt16LittleEndian(src[(i * 2)..]) : BinaryPrimitives.ReadUInt32LittleEndian(src[(i * 4)..]);
        return v;
    }

    // Section 13, "LZW Decoding".
    private static byte[] LzwDecode(ReadOnlySpan<byte> span)
    {
        byte[] src = span.ToArray();
        var table = new List<byte[]>();
        void Init() { table.Clear(); for (int i = 0; i < 256; i++) table.Add(new[] { (byte)i }); table.Add(Array.Empty<byte>()); table.Add(Array.Empty<byte>()); }
        var output = new List<byte>();
        int bitPos = 0, width = 9;
        int Next()
        {
            int code = 0;
            for (int b = 0; b < width; b++, bitPos++)
            {
                int bit = (src[bitPos >> 3] >> (7 - (bitPos & 7))) & 1;   // high-to-low order
                code = (code << 1) | bit;
            }
            return code;
        }
        void Add(byte[] s)
        {
            table.Add(s);
            // The reader is one entry behind the writer, so it widens one entry early.
            if (table.Count == 511) width = 10; else if (table.Count == 1023) width = 11; else if (table.Count == 2047) width = 12;
        }
        Init();
        int old = -1, code;
        while ((code = Next()) != 257)
        {
            if (code == 256)
            {
                Init(); width = 9;
                code = Next();
                if (code == 257) break;
                output.AddRange(table[code]);
                old = code;
            }
            else if (code < table.Count)
            {
                output.AddRange(table[code]);
                Add(table[old].Append(table[code][0]).ToArray());
                old = code;
            }
            else
            {
                var s = table[old].Append(table[old][0]).ToArray();
                output.AddRange(s);
                Add(s);
                old = code;
            }
        }
        return output.ToArray();
    }

    private static Tiff Read(byte[] f)
    {
        Assert.Equal((byte)'I', f[0]); Assert.Equal((byte)'I', f[1]);
        Assert.Equal(42, BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(2)));
        int ifd = (int)BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(4));
        Assert.Equal(0, ifd & 1);
        int n = BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(ifd));
        var tags = new Dictionary<int, uint[]>();
        int last = -1;
        for (int i = 0; i < n; i++)
        {
            var e = f.AsSpan(ifd + 2 + i * 12, 12);
            int tag = BinaryPrimitives.ReadUInt16LittleEndian(e), type = BinaryPrimitives.ReadUInt16LittleEndian(e[2..]);
            int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[4..]);
            Assert.True(tag > last, "IFD entries are sorted by tag");
            last = tag;
            tags[tag] = Field(f, type, count, e);
        }
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(ifd + 2 + n * 12)));   // one image
        int w = (int)tags[256][0], h = (int)tags[257][0], spp = (int)tags[277][0];
        Assert.Equal(5u, tags[259][0]);                              // LZW
        Assert.Equal(2u, tags[262][0]);                              // RGB
        Assert.All(tags[258], b => Assert.Equal(8u, b));
        Assert.Equal(spp, tags[258].Length);
        int rows = (int)tags[278][0];
        var offs = tags[273]; var counts = tags[279];
        Assert.Equal((h + rows - 1) / rows, offs.Length);
        var raw = new List<byte>();
        for (int s = 0; s < offs.Length; s++)
        {
            byte[] strip = LzwDecode(f.AsSpan((int)offs[s], (int)counts[s]));
            int stripRows = Math.Min(rows, h - s * rows);
            Assert.Equal(w * spp * stripRows, strip.Length);
            raw.AddRange(strip);
        }
        var px = raw.ToArray();
        bool pred = tags.TryGetValue(317, out var p) && p[0] == 2;
        if (pred)
            for (int y = 0; y < h; y++)
                for (int x = 1; x < w; x++)
                    for (int c = 0; c < spp; c++)
                    {
                        int i = (y * w + x) * spp + c;
                        px[i] = (byte)(px[i] + px[i - spp]);
                    }
        var pixels = new uint[w * h];
        for (int i = 0; i < w * h; i++)
        {
            uint a = spp == 4 ? px[i * 4 + 3] : 255u;
            pixels[i] = (a << 24) | ((uint)px[i * spp] << 16) | ((uint)px[i * spp + 1] << 8) | px[i * spp + 2];
        }
        return new Tiff(w, h, spp, tags, pixels, f);
    }

    private static byte[] Bytes(uint[] px, int w, int h, float dpi = 0)
    {
        using var ms = new MemoryStream();
        TiffWriter.Write(ms, px, w, h, dpi);
        return ms.ToArray();
    }

    private static uint[] Noise(int n, int seed, bool opaque)
    {
        var r = new Random(seed);
        var px = new uint[n];
        for (int i = 0; i < n; i++) px[i] = (uint)r.Next() ^ ((uint)r.Next() << 16) | (opaque ? 0xFF000000u : 0u);
        return px;
    }

    private static uint[] Gradient(int w, int h)
    {
        var px = new uint[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                px[y * w + x] = 0xFF000000u | (uint)((x * 255 / Math.Max(1, w - 1)) << 16) | (uint)((y * 255 / Math.Max(1, h - 1)) << 8) | (uint)((x ^ y) & 0xFF);
        return px;
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(7, 3)]
    [InlineData(640, 360)]
    [InlineData(4000, 3)]      // a row wider than a strip target: one row per strip
    public void OpaquePixels_ComeBackExactly_AsRgb(int w, int h)
    {
        var px = Gradient(w, h);
        var t = Read(Bytes(px, w, h));
        Assert.Equal((w, h, 3), (t.W, t.H, t.Spp));
        Assert.False(t.Tags.ContainsKey(338));
        Assert.Equal(px, t.Pixels);
    }

    [Fact]
    public void Translucent_IsRgbaWithUnassociatedAlpha_AndExact()
    {
        var px = Noise(300 * 200, 1, opaque: false);
        var t = Read(Bytes(px, 300, 200));
        Assert.Equal(4, t.Spp);
        Assert.Equal(new[] { 2u }, t.Tags[338]);
        Assert.Equal(px, t.Pixels);
    }

    [Fact]
    public void Lzw_SurvivesTableResets_AndLongRuns()
    {
        // Random bytes fill the 4094-entry table many times over (12-bit ClearCodes);
        // a long run walks the widths 9..12 with long strings.
        var r = new Random(7);
        var noise = new byte[200_000]; r.NextBytes(noise);
        Assert.Equal(noise, LzwDecode(TiffWriter.Lzw(noise)));
        var run = Enumerable.Repeat((byte)42, 1_000_000).ToArray();
        Assert.Equal(run, LzwDecode(TiffWriter.Lzw(run)));
        Assert.True(TiffWriter.Lzw(run).Length < run.Length / 100);
        Assert.Equal(new byte[] { 9 }, LzwDecode(TiffWriter.Lzw(new byte[] { 9 })));
        Assert.Empty(LzwDecode(TiffWriter.Lzw(Array.Empty<byte>())));
        // Every length around the width changes.
        foreach (int n in new[] { 250, 252, 253, 254, 255, 256, 257, 258, 509, 510, 511, 512, 513, 1021, 1022, 1023, 1024, 2045, 2046, 2047, 2048, 4093, 4094, 4095, 4096 })
        {
            var seq = new byte[n * 2]; new Random(n).NextBytes(seq);
            Assert.Equal(seq, LzwDecode(TiffWriter.Lzw(seq)));
        }
    }

    [Fact]
    public void Lzw_MatchesTheSpecsWorkedExample()
    {
        // Section 13: <7><7><7><8><8><7><7><6><6> writes <7><258><8><8><258><6> while
        // reading; the end of the strip then writes the prefix left over (<6>) and
        // EndOfInformation, all inside a ClearCode ... EOI frame.
        var bytes = TiffWriter.Lzw(new byte[] { 7, 7, 7, 8, 8, 7, 7, 6, 6 });
        var codes = new List<int>();
        int bit = 0;
        for (int i = 0; i < 9; i++)
        {
            int c = 0;
            for (int b = 0; b < 9; b++, bit++) c = (c << 1) | ((bytes[bit >> 3] >> (7 - (bit & 7))) & 1);
            codes.Add(c);
        }
        Assert.Equal(new[] { 256, 7, 258, 8, 8, 258, 6, 6, 257 }, codes);
    }

    [Theory]
    [InlineData(300f, 300u, 1u, (ushort)2)]
    [InlineData(72f, 72u, 1u, (ushort)2)]
    [InlineData(150.5f, 301u, 2u, (ushort)2)]
    [InlineData(0f, 1u, 1u, (ushort)1)]
    [InlineData(-5f, 1u, 1u, (ushort)1)]
    public void Dpi_IsTheResolutionInInches_OrNoUnit(float dpi, uint num, uint den, ushort unit)
    {
        Assert.Equal((num, den, unit), TiffWriter.Resolution(dpi));
        var t = Read(Bytes(Gradient(8, 8), 8, 8, dpi));
        Assert.Equal(new[] { num, den }, t.Tags[282]);
        Assert.Equal(new[] { num, den }, t.Tags[283]);
        Assert.Equal(unit, t.Tags[296][0]);
    }

    [Fact]
    public void TheBaselineRgbFields_ArePresent()
    {
        var t = Read(Bytes(Gradient(64, 64), 64, 64));
        // TIFF 6.0 "Required Fields for RGB Images".
        foreach (int tag in new[] { 256, 257, 258, 259, 262, 273, 277, 278, 279, 282, 283, 296 })
            Assert.True(t.Tags.ContainsKey(tag), $"tag {tag}");
        Assert.Equal(1u, t.Tags[284][0]);   // chunky
        Assert.Equal(2u, t.Tags[317][0]);   // horizontal differencing
    }

    // ── The save route ──

    private static string Temp(string ext) => Path.Combine(Path.GetTempPath(), $"ff2211_{Guid.NewGuid():N}{ext}");

    [Theory]
    [InlineData(".tif", ImageFileFormat.Auto)]
    [InlineData(".TIFF", ImageFileFormat.Auto)]
    [InlineData(".png", ImageFileFormat.Tiff)]   // the token wins over the name
    public void ImageExport_WritesTiffBytes_NotPng(string ext, ImageFileFormat fmt)
    {
        string path = Temp(ext);
        try
        {
            var px = Gradient(97, 41);
            ImageExport.SavePixelsToFile(px, 97, 41, path, fmt, wm: null, dpi: 300);
            var f = File.ReadAllBytes(path);
            Assert.NotEqual(0x89, f[0]);              // not the PNG signature
            var t = Read(f);
            Assert.Equal(px, t.Pixels);
            Assert.Equal(new[] { 300u, 1u }, t.Tags[282]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ImageExport_PaintsTheWatermark_IntoTheTiff()
    {
        string plain = Temp(".tif"), marked = Temp(".tif");
        try
        {
            var px = Gradient(400, 240);
            ImageExport.SavePixelsToFile(px, 400, 240, plain, ImageFileFormat.Auto, wm: null);
            ImageExport.SavePixelsToFile(px, 400, 240, marked, ImageFileFormat.Auto,
                "Fracturing Fog", System.Drawing.Color.White, "test");
            var a = Read(File.ReadAllBytes(plain)).Pixels;
            var b = Read(File.ReadAllBytes(marked)).Pixels;
            Assert.Equal(px, a);
            Assert.True(a.Zip(b).Count(z => z.First != z.Second) > 100);
        }
        finally { File.Delete(plain); File.Delete(marked); }
    }

    [Fact]
    public void PngSaves_AreUnchanged()
    {
        string path = Temp(".png");
        try
        {
            ImageExport.SavePixelsToFile(Gradient(16, 16), 16, 16, path, ImageFileFormat.Auto, wm: null);
            Assert.Equal(0x89, File.ReadAllBytes(path)[0]);
        }
        finally { File.Delete(path); }
    }
}
