// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using FracturingFog.Imaging;
using SkiaSharp;
using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>
/// #784 — streaming animated-GIF writer (GifSequenceWriter). Round-trips
/// through SkiaSharp's animated-GIF decoder (SKCodec) to validate frame count,
/// per-frame colours, timestamp-derived delays, and the NETSCAPE2.0 loop block.
/// </summary>
public sealed class ImageExportAnimatedGifTests
{
    private const int W = 12, H = 10;
    private const long TicksPerCs = 100_000; // 1 centisecond = 100_000 ticks of 100 ns

    private static uint[] Solid(uint argb)
    {
        var px = new uint[W * H];
        for (int i = 0; i < px.Length; i++) px[i] = argb;
        return px;
    }

    private static string WriteThreeFrameGif()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ff-agif-{Guid.NewGuid():N}.gif");
        using (var gw = new GifSequenceWriter(path, W, H, defaultDelayCs: 5))
        {
            // 5 cs (50 ms) between frames via timestamps.
            gw.WriteFrame(Solid(0xFFFF0000u), 0);                 // red
            gw.WriteFrame(Solid(0xFF00FF00u), 5 * TicksPerCs);   // green
            gw.WriteFrame(Solid(0xFF0000FFu), 10 * TicksPerCs);  // blue
        } // Dispose drains the encoder + writes trailer
        return path;
    }

    private static SKBitmap DecodeFrame(SKCodec codec, int index)
    {
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height,
            SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var bmp = new SKBitmap(info);
        var opts = new SKCodecOptions(index);
        codec.GetPixels(info, bmp.GetPixels(), opts);
        return bmp;
    }

    [Fact]
    public void ThreeFrames_DecodeToCorrectCountAndColours()
    {
        string path = WriteThreeFrameGif();
        try
        {
            using var codec = SKCodec.Create(path);
            Assert.NotNull(codec);
            Assert.Equal(W, codec!.Info.Width);
            Assert.Equal(H, codec.Info.Height);
            Assert.Equal(3, codec.FrameCount);

            (byte r, byte g, byte b)[] expected =
            {
                (255, 0, 0), (0, 255, 0), (0, 0, 255),
            };
            for (int i = 0; i < 3; i++)
            {
                using var frame = DecodeFrame(codec, i);
                var c = frame.GetPixel(W / 2, H / 2);
                Assert.Equal(expected[i].r, c.Red);
                Assert.Equal(expected[i].g, c.Green);
                Assert.Equal(expected[i].b, c.Blue);
            }
        }
        finally { TryDelete(path); }
    }

    // #1353 — best-effort: a scanner or indexer briefly holding a fresh temp file must not fail
    // a test about GIF encoding.
    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // #1353 — the delay field of every Graphic Control Extension, read by walking the GIF89a block
    // structure (CompuServe GIF89a specification, Docs/Resources-Bibliography.md#gif89a-spec: header, logical screen descriptor + optional global table, then
    // extension / image blocks of length-prefixed sub-blocks up to the 0x3B trailer). Independent
    // of both the writer and Skia's decoder.
    private static List<int> ReadGceDelaysCs(byte[] gif)
    {
        var delays = new List<int>();
        int p = 6;                                    // "GIF89a"
        byte lsdFlags = gif[p + 4];
        p += 7;                                       // logical screen descriptor
        if ((lsdFlags & 0x80) != 0) p += 3 << ((lsdFlags & 7) + 1);
        void SkipSubBlocks() { while (gif[p] != 0) p += gif[p] + 1; p++; }
        while (p < gif.Length)
        {
            byte b = gif[p++];
            if (b == 0x3B) return delays;             // trailer
            if (b == 0x21)                            // extension
            {
                byte label = gif[p++];
                if (label == 0xF9 && gif[p] == 4) delays.Add(gif[p + 2] | (gif[p + 3] << 8));
                SkipSubBlocks();
            }
            else if (b == 0x2C)                       // image descriptor
            {
                byte flags = gif[p + 8];
                p += 9;
                if ((flags & 0x80) != 0) p += 3 << ((flags & 7) + 1);
                p++;                                  // LZW minimum code size
                SkipSubBlocks();
            }
            else throw new InvalidDataException($"unexpected GIF block 0x{b:X2} at {p - 1}");
        }
        throw new InvalidDataException("no GIF trailer");
    }

    [Fact]
    public void Frames_CarryTimestampDerivedDelays()
    {
        string path = WriteThreeFrameGif();
        try
        {
            // #1353 — failed once under full-suite load with no message. The file's own delay
            // fields are the invariant (5 cs measured for the first two, default 5 cs for the
            // last); Skia's decoded durations must agree. Both go into every failure message.
            byte[] bytes = File.ReadAllBytes(path);
            var delaysCs = ReadGceDelaysCs(bytes);
            using var codec = SKCodec.Create(path);
            Assert.True(codec is not null, $"Skia could not open the GIF ({bytes.Length} bytes)");
            var infos = codec!.FrameInfo;
            string what = $"file delays (cs) [{string.Join(", ", delaysCs)}], Skia durations (ms) "
                        + $"[{string.Join(", ", infos.Select(f => f.Duration))}], {bytes.Length} bytes";
            Assert.True(delaysCs.SequenceEqual(new[] { 5, 5, 5 }), "wrong delays written: " + what);
            Assert.True(infos.Length == 3 && infos.All(f => f.Duration is >= 40 and <= 60), "Skia decoded other delays: " + what);
        }
        finally { TryDelete(path); }
    }

    [Fact]
    public void File_ContainsNetscapeLoopExtension()
    {
        string path = WriteThreeFrameGif();
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            string ascii = Encoding.ASCII.GetString(bytes);
            Assert.StartsWith("GIF89a", ascii);
            Assert.Contains("NETSCAPE2.0", ascii);
        }
        finally { TryDelete(path); }
    }

    [Fact]
    public void ManyFrames_EncodeAndDecodeThroughBoundedQueue()
    {
        // More frames than the internal queue bound (8) to exercise the
        // producer-blocks path and ordered background flushing.
        string path = Path.Combine(Path.GetTempPath(), $"ff-agif-many-{Guid.NewGuid():N}.gif");
        const int frames = 24;
        try
        {
            using (var gw = new GifSequenceWriter(path, W, H, defaultDelayCs: 4, queueBound: 4))
            {
                for (int i = 0; i < frames; i++)
                {
                    byte shade = (byte)(i * 10);
                    uint c = 0xFF000000u | (uint)(shade << 16) | (uint)(shade << 8) | shade;
                    gw.WriteFrame(Solid(c), i * 4L * TicksPerCs);
                }
            }
            using var codec = SKCodec.Create(path);
            Assert.NotNull(codec);
            Assert.Equal(frames, codec!.FrameCount);
        }
        finally { TryDelete(path); }
    }
}
