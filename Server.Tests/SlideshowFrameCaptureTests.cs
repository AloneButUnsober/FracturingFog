// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Image / Animation slideshow recording dropped every frame when the render
// area had an odd width or height (e.g. 1280x687 with the slideshow VCR bar
// up): the PNG writer crops to even, and the sink compared each frame with the
// cropped recorder size. Nothing was recorded and the Stop prompt never came.
// Found smoke-testing #2081.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using FracturingFog.Hosting;
using FracturingFog.UI.Avalonia.Slideshow;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class SlideshowFrameCaptureTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ff-slideshow-capture-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    /// <summary>Records what it is sent; reports an even-cropped size like PngSequenceWriter.</summary>
    private sealed class EvenCropRecorder : ISlideshowFrameRecorder
    {
        public EvenCropRecorder(string folder, int w, int h) { Sink = folder; Width = w & ~1; Height = h & ~1; }
        public string Sink { get; }
        public int Width { get; }
        public int Height { get; }
        public int FrameCount => Frames.Count;
        public List<uint[]> Frames { get; } = new();
        public void WriteFrame(uint[] bgra) => Frames.Add((uint[])bgra.Clone());
        public void Dispose() { }
    }

    [Theory]
    [InlineData(1280, 687)]
    [InlineData(1281, 720)]
    [InlineData(641, 361)]
    [InlineData(1280, 720)]
    public void Odd_and_even_render_sizes_both_record_every_frame(int w, int h)
    {
        var capture = new SlideshowFrameCapture((f, fw, fh) => new EvenCropRecorder(f, fw, fh), () => _root);
        var frame = new uint[w * h];

        for (int i = 0; i < 5; i++) capture.Accept(frame, w, h);

        var rec = Assert.IsType<EvenCropRecorder>(capture.Recorder);
        Assert.Equal(5, rec.FrameCount);
        Assert.Equal(0, capture.DroppedFrames);
    }

    [Fact]
    public void A_resize_mid_run_drops_only_the_mismatched_frames()
    {
        var capture = new SlideshowFrameCapture((f, fw, fh) => new EvenCropRecorder(f, fw, fh), () => _root);

        capture.Accept(new uint[100 * 51], 100, 51);
        capture.Accept(new uint[120 * 60], 120, 60);   // resized: dropped
        capture.Accept(new uint[100 * 51], 100, 51);

        Assert.Equal(2, capture.Recorder!.FrameCount);
        Assert.Equal(1, capture.DroppedFrames);
    }

    [Fact]
    public void Tiny_frames_build_no_recorder_and_detach_hands_it_over_once()
    {
        int built = 0;
        var capture = new SlideshowFrameCapture((f, fw, fh) => { built++; return new EvenCropRecorder(f, fw, fh); }, () => _root);

        capture.Accept(Array.Empty<uint>(), 1, 1);
        Assert.Null(capture.Recorder);
        Assert.Equal(0, built);

        capture.Accept(new uint[4 * 3], 4, 3);
        Assert.Equal(1, built);
        Assert.NotNull(capture.Detach());
        Assert.Null(capture.Recorder);
        Assert.Null(capture.Detach());
    }

    [Fact]
    public void The_real_png_recorder_writes_frames_for_an_odd_height()
    {
        // The host's actual recorder (PngSequenceWriter crops 9x7 → 8x6).
        var capture = new SlideshowFrameCapture((f, fw, fh) => new PngSlideshowFrameRecorder(f, fw, fh), () => _root);
        var frame = Enumerable.Repeat(0xFF336699u, 9 * 7).ToArray();

        for (int i = 0; i < 3; i++) capture.Accept(frame, 9, 7);
        var rec = capture.Detach()!;
        Assert.Equal(3, rec.FrameCount);
        rec.Dispose();   // waits for the PNG writes

        Assert.Equal(3, Directory.GetFiles(_root, "frame_*.png").Length);
    }
}
