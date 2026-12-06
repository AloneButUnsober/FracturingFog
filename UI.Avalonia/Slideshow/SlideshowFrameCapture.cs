// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/Slideshow/SlideshowFrameCapture.cs
//
// The recording sink an Image / Animation slideshow hands its frames to
// (SlideshowEngine.FrameSink). Builds the host recorder lazily on the first
// frame and drops frames whose size differs from that first frame (a resize
// mid-run; the recorder is fixed-size).
//
// The size check compares against the SOURCE size the recorder was built
// with, never the recorder's Width / Height: the PNG writer crops odd sizes to
// even (H.264 needs even dimensions), so a 1280x687 render area gave a
// 1280x686 recorder and every frame was dropped — the run recorded nothing and
// the Stop prompt never came.

using System;
using System.Globalization;
using System.IO;

namespace FracturingFog.UI.Avalonia.Slideshow;

public sealed class SlideshowFrameCapture
{
    private readonly Func<string, int, int, ISlideshowFrameRecorder> _factory;
    private readonly Func<string> _newFolder;
    private int _srcW, _srcH;

    /// <param name="factory">Host recorder factory (folder, source width, source height).</param>
    /// <param name="newFolder">Returns the temp folder for a new capture; null = the default
    /// %TEMP%\FracturingFog\slideshow-rec\{timestamp}.</param>
    public SlideshowFrameCapture(Func<string, int, int, ISlideshowFrameRecorder> factory, Func<string>? newFolder = null)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _newFolder = newFolder ?? DefaultFolder;
    }

    /// <summary>The recorder, once the first frame has arrived.</summary>
    public ISlideshowFrameRecorder? Recorder { get; private set; }

    /// <summary>Frames dropped because their size differed from the first frame.</summary>
    public int DroppedFrames { get; private set; }

    /// <summary>Engine frame sink: (BGRA buffer, width, height).</summary>
    public void Accept(uint[] buf, int fw, int fh)
    {
        var rec = Recorder;
        if (rec == null)
        {
            if (fw < 2 || fh < 2) return;
            string root = _newFolder();
            try { Directory.CreateDirectory(root); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[SlideshowFrameCapture] record dir create failed: {ex.Message}");
                return;
            }
            try { rec = _factory(root, fw, fh); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[SlideshowFrameCapture] recorder init failed: {ex.Message}");
                return;
            }
            _srcW = fw;
            _srcH = fh;
            Recorder = rec;
        }

        if (fw != _srcW || fh != _srcH) { DroppedFrames++; return; }
        try { rec.WriteFrame(buf); }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SlideshowFrameCapture] frame write failed: {ex.Message}");
        }
    }

    /// <summary>Hand the recorder over (to finalize or dispose) and forget it.</summary>
    public ISlideshowFrameRecorder? Detach()
    {
        var rec = Recorder;
        Recorder = null;
        return rec;
    }

    private static string DefaultFolder() => Path.Combine(
        Path.GetTempPath(),
        "FracturingFog",
        "slideshow-rec",
        DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
}
