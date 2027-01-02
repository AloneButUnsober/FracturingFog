// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Engine/Export/SceneVideoRenderer.cs
//
// Scene Engine Roadmap — Phase S7: the offline, frame-locked scene renderer.
//
// Realtime playback (S6) walks a wall clock and cuts between shots to stay
// inside the ~90% CPU/mem cap. Offline has no such clock: it renders each
// output frame deterministically, one at a time, so it can afford the two
// things S6 deferred here:
//
//   * Accumulation motion blur — render N sub-frames per output frame at
//     sub-tick times and average them (SceneRenderPlan schedules the sub-frame
//     times + weights).
//   * Frame-composited cross-fades — blend the frozen last frame of the
//     outgoing shot into the accumulated incoming frame by the timeline's blend
//     factor (SceneRenderPlan flags which frames composite).
//
// Only one calculator is live at a time (each already parallelises its own
// scanlines), so peak memory is one frame's worth of accumulators plus the
// pending PNG-encode queue — well inside the cap. Frames go to a PNG sequence
// (PngSequenceWriter, cross-platform SkiaSharp) and are post-encoded by ffmpeg,
// exactly the pipeline BatchRenderer's video/slideshow paths use.
//
// Self-contained: shots resolve against the region / theme / animation
// libraries directly, no live render host. That keeps this callable from a
// headless batch entry (BatchRenderer.RenderScene) and from a future Avalonia
// "Export Scene…" command alike.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

using FracturingFog.Abstractions.Animation;
using FracturingFog.Audio;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;

namespace FracturingFog.Export
{
    /// <summary>Options for an offline scene render.</summary>
    public sealed class SceneVideoOptions
    {
        /// <summary>Output pixel width (snapped to even for the encoder).</summary>
        public int Width { get; set; } = 1920;

        /// <summary>Output pixel height (snapped to even for the encoder).</summary>
        public int Height { get; set; } = 1080;

        /// <summary>Frame rate + motion-blur controls.</summary>
        public SceneRenderSettings Settings { get; set; } = new();

        /// <summary>ffmpeg encode preset. Default is visually-lossless H.264 MP4.</summary>
        public FfmpegEncoder.Preset Encode { get; set; } = FfmpegEncoder.Preset.HighQualityH264Mp4;

        /// <summary>#1053 — encode a looping animated GIF (built-in encoder, no
        /// ffmpeg) instead of <see cref="Encode"/>. Audio is not carried (GIF has
        /// no audio track).</summary>
        public bool EncodeGif { get; set; }

        /// <summary>Final container path. When it has no extension it is treated
        /// as a folder and a name is synthesised.</summary>
        public string OutputPath { get; set; } = "";

        /// <summary>Keep the intermediate PNG sequence after a successful encode.</summary>
        public bool KeepFrames { get; set; }

        /// <summary>#1065 — burn the scene debug overlay (scene clock, shot, camera
        /// key segment and pose; the live HUD's text) into every output frame.
        /// Off by default → frames byte-identical.</summary>
        public bool DebugOverlay { get; set; }

        /// <summary>#523 — Warp: where it starts, in turns, and the turns per second it moves the
        /// colours. A rate of 0 leaves the phase as the caller set it.</summary>
        public double Warp { get; set; }
        public double WarpRate { get; set; }

        /// <summary>S1 (#398) — capture per-frame screen-space motion vectors during a
        /// relief animation. When set, the render carries one persistent previous-frame
        /// camera and fills the motion-vector AOV on each clean continuous relief frame
        /// (the guide a temporal denoiser / vector motion blur consumes). Default false:
        /// no motion capture, byte-identical and no forced-CPU cost. Only meaningful for
        /// a Relief 3D scene.</summary>
        public bool CaptureMotionVectors { get; set; }

        /// <summary>Deterministic, seekable audio source for the scene's
        /// <see cref="SceneData.AudioTracks"/> (Audio-Reactive Phase 7 / #266). When
        /// set and <see cref="IAudioModulationSource.IsActive"/>, each sub-frame
        /// samples it at its scene-global time (<c>SampleAt</c>) and applies the
        /// scene's audio tracks on top of the shot params — so the render is
        /// reproducible from the audio timeline, never the wall clock. Null = the
        /// scene renders audio-silent (shots + keyframe globals only). The caller
        /// bakes this via <c>OfflineAudioAnalysis.AnalyzeFile</c>.</summary>
        public IAudioModulationSource? AudioSource { get; set; }

        /// <summary>Optional audio file to mux into the encoded container after a
        /// successful video encode (Phase 7). Normally the same file
        /// <see cref="AudioSource"/> was baked from, so the exported MP4 carries its
        /// music. Null / missing = a silent video.</summary>
        public string? AudioMuxPath { get; set; }

        /// <summary>#1256 — asked (on the render thread) when the first frame of a
        /// Relief 3D shot looks collapsed: its trace hits the terrain box walls far
        /// more than the same frame traced at a small size (what a live window shows).
        /// Gets the warning text; return true to keep rendering, false to stop before
        /// the rest of a possibly hours-long render. Null = write the warning to
        /// stderr and keep rendering.</summary>
        public Func<string, bool>? ReliefCollapseConfirm { get; set; }

        /// <summary>#1257 — render only the first output frame, through the exact
        /// export frame path (sub-frames, transitions, overlay, collapse check), and
        /// return it in <see cref="SceneVideoResult.PreviewPixels"/>: no output file,
        /// no PNG sequence, no encode. A relief collapse warning is returned in
        /// <see cref="SceneVideoResult.Message"/> instead of asking.</summary>
        public bool PreviewFirstFrame { get; set; }
    }

    /// <summary>Outcome of a scene render.</summary>
    public readonly struct SceneVideoResult
    {
        public SceneVideoResult(bool ok, int framesWritten, string? videoPath,
                                string? frameFolder, string? message,
                                uint[]? previewPixels = null, int previewWidth = 0, int previewHeight = 0)
        {
            Ok = ok;
            FramesWritten = framesWritten;
            VideoPath = videoPath;
            FrameFolder = frameFolder;
            Message = message;
            PreviewPixels = previewPixels;
            PreviewWidth = previewWidth;
            PreviewHeight = previewHeight;
        }

        /// <summary>True when the frames rendered and (if ffmpeg was available)
        /// the encode succeeded.</summary>
        public bool Ok { get; }

        public int FramesWritten { get; }

        /// <summary>Encoded container path, or null when only a PNG sequence was
        /// produced (ffmpeg missing).</summary>
        public string? VideoPath { get; }

        /// <summary>PNG sequence folder — non-null when kept (ffmpeg missing or
        /// <see cref="SceneVideoOptions.KeepFrames"/>).</summary>
        public string? FrameFolder { get; }

        public string? Message { get; }

        /// <summary>#1257 — the first frame (packed 0xAARRGGBB, row-major) when
        /// <see cref="SceneVideoOptions.PreviewFirstFrame"/> was set; else null.</summary>
        public uint[]? PreviewPixels { get; }

        public int PreviewWidth { get; }

        public int PreviewHeight { get; }
    }

    public static class SceneVideoRenderer
    {
        /// <summary>Render <paramref name="scene"/> to a video file per
        /// <paramref name="options"/>. Progress is reported as (fraction 0..1,
        /// status line). Throws only on argument / setup errors; a failed encode
        /// is surfaced through <see cref="SceneVideoResult.Ok"/>.</summary>
        public static SceneVideoResult Render(
            SceneData scene, SceneVideoOptions options,
            Action<double, string>? progress = null,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(scene);
            ArgumentNullException.ThrowIfNull(options);

            var plan = SceneRenderPlan.Build(scene, options.Settings);
            if (plan.IsEmpty)
                return new SceneVideoResult(false, 0, null, null,
                    "Scene has no shots with a positive duration to render.");

            int w = options.Width & ~1;
            int h = options.Height & ~1;
            if (w < 16) w = 16;
            if (h < 16) h = 16;

            // Resolve every referenced shot once — geometry, params, theme,
            // animation, camera. Keyed by source-shot index.
            var resolved = new Dictionary<int, ResolvedShot>();
            foreach (var frame in plan.Frames)
            {
                Resolve(scene, frame.PrimaryOriginalIndex, resolved);
                if (frame.CompositeTransition)
                    Resolve(scene, frame.OutgoingOriginalIndex, resolved);
                foreach (var s in frame.SubFrames)
                    Resolve(scene, s.OriginalIndex, resolved);
            }

            // #2388 — a shot whose equation does not compile would be blank: say so and write nothing.
            // The first-frame preview still draws, so the scene can be edited.
            if (!options.PreviewFirstFrame)
                foreach (var (index, shot) in resolved)
                    if (UserCodeCheck.Error(shot.RenderType, shot.BaseParams) is { } why)
                        return new SceneVideoResult(false, 0, null, null,
                            $"Shot {index + 1} ({(string.IsNullOrEmpty(scene.Shots[index].RegionName) ? shot.RenderType.ToString() : scene.Shots[index].RegionName)}): "
                            + $"its {shot.RenderType} does not compile: {why}");

            // Output target (#1257 — a first-frame preview writes no file).
            bool preview = options.PreviewFirstFrame;
            string? previewWarning = null;
            string outPath = options.OutputPath;
            string ext = options.EncodeGif ? ".gif" : "." + FfmpegEncoder.DefaultExtensionFor(options.Encode);
            if (preview) { }
            else if (string.IsNullOrWhiteSpace(Path.GetExtension(outPath)))
            {
                Directory.CreateDirectory(string.IsNullOrWhiteSpace(outPath) ? "." : outPath);
                string baseName = "FF_Scene_" + Sanitize(scene.Name) + "_" +
                                  DateTime.Now.ToString("yyyyMMdd_HHmmss") + ext;
                outPath = Path.Combine(string.IsNullOrWhiteSpace(outPath) ? "." : outPath, baseName);
            }
            else
            {
                string? dir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            }

            string pngFolder = global::FracturingFog.Abstractions.FileLocations.Work(
                "FracturingFog", "scene-render",
                DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(pngFolder);

            // Scene-wide post/look tracks (S8) — sampled at each sub-frame's
            // GLOBAL time and applied on top of the shot's own params.
            var globalTracks = scene.GlobalTracks;

            // Scene-wide audio-reactive tracks (Phase 7) — deterministic: sampled
            // from the seekable source at each sub-frame's GLOBAL scene time. Only
            // live when a source is supplied and active; otherwise the scene renders
            // audio-silent exactly as before.
            IAudioModulationSource? audioSource =
                (options.AudioSource is { IsActive: true } && scene.AudioTracks is { Count: > 0 })
                    ? options.AudioSource : null;
            var audioTracks = audioSource != null ? scene.AudioTracks : null;

            int n = w * h;
            var accum = new float[n * 3];     // weighted RGB accumulator
            var outBuf = new uint[n];
            var frozenCache = new Dictionary<int, uint[]>();
            int framesWritten = 0;

            // Cross-frame froxel temporal (#468 / roadmap S6). One history shared
            // across the whole render; the grid-key check inside re-seeds it at each
            // shot cut (camera grid change). Threaded only into clean continuous
            // frames — see the guard in the sub-frame loop below.
            var froxelHistory = new FracturingFog.Rendering.Lighting.FroxelHistory();

            // S1 (#398) — motion-vector capture. Opt-in: one persistent capture-motion
            // AOV + previous-frame camera advanced across CLEAN continuous relief frames
            // (same gate as the froxel history). Off by default → no AOV, no forced CPU
            // trace, byte-identical. The render fills the AOV's CurrentCamera on a relief
            // frame; a flat frame leaves it null, so prevReliefCam resets and the next
            // relief frame starts from zero motion (a clean disocclusion fallback).
            bool captureMotion = options.CaptureMotionVectors;
            var motionAov = captureMotion
                ? new FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.ReliefAovBuffers(w, h, false, true)
                : null;
            FracturingFog.Rendering.Lighting.ReliefMotionVector.CameraView? prevReliefCam = null;

            // S4 (#402) — one persistent SVGF denoise history for the whole render,
            // threaded into clean continuous relief frames (same gate as the froxel /
            // motion histories). The relief denoise pass accumulates temporally + updates
            // the history's PrevCamera when a shot has Relief2DDenoiseTemporal on; when it
            // does not, the history stays empty and the plain single-frame denoise runs —
            // so threading it is byte-identical when SVGF is off. A shot cut changes the
            // camera; the pass's own reprojection re-seeds on the resulting disocclusion.
            var svgfHistory = new FracturingFog.Imaging.SvgfHistory();

            // #1065 — debug overlay timeline (null = overlay off).
            var overlayTimeline = options.DebugOverlay ? SceneTimeline.Build(scene) : null;

            // #1256 — shots whose first frame has had the relief collapse check.
            var collapseChecked = new HashSet<int>();

            using (var png = new PngSequenceWriter(pngFolder, w, h))
            {
                foreach (var frame in plan.Frames)
                {
                    ct.ThrowIfCancellationRequested();
                    Array.Clear(accum, 0, accum.Length);
                    if (options.WarpRate != 0)
                        PaletteWarp.Set(PaletteWarp.At(options.Warp, options.WarpRate, framesWritten / (double)Math.Max(1, plan.Fps)));

                    // ── Resolve the transition rendering mode for this frame ──
                    // Crossfade / LightSweep composite a frozen outgoing frame;
                    // ParamMorph instead renders the incoming shot with its
                    // params interpolated from the outgoing shot's (same type
                    // only — else it degrades to a crossfade).
                    var visual = frame.ResolvedTransition;
                    FractalParameters? morphBase = null;
                    if (frame.CompositeTransition && visual == SceneTransitionKind.ParamMorph)
                    {
                        var inc = Get(resolved, frame.PrimaryOriginalIndex);
                        var outg = Get(resolved, frame.OutgoingOriginalIndex);
                        if (inc != null && outg != null && inc.RenderType == outg.RenderType)
                            morphBase = SceneParamMorph.Lerp(outg.BaseParams, inc.BaseParams, frame.Blend);
                        else
                            visual = SceneTransitionKind.Crossfade; // nothing to morph
                    }
                    bool frozenComposite = frame.CompositeTransition
                        && (visual == SceneTransitionKind.Crossfade || visual == SceneTransitionKind.LightSweep);

                    // Cross-frame froxel temporal only advances on a clean continuous
                    // frame: exactly one motion-blur sub-frame and no frozen composite,
                    // so there is one froxel store per output frame and "previous frame"
                    // is unambiguous. Motion-blur (>1 sub-frame) and frozen crossfade /
                    // light-sweep frames render froxel spatial-only (null history).
                    bool cleanFroxelFrame = frame.SubFrames.Length == 1 && !frozenComposite;

                    // S1 (#398) — motion capture runs on the same clean-continuous-frame
                    // gate as the froxel history. Clear CurrentCamera first so a flat
                    // frame (which never touches the AOV) leaves it null → prevReliefCam
                    // resets below.
                    bool motionFrame = captureMotion && cleanFroxelFrame;
                    if (motionFrame) motionAov!.CurrentCamera = null;

                    // ── Accumulation motion blur: weighted average of sub-frames ──
                    foreach (var s in frame.SubFrames)
                    {
                        // Under a ParamMorph, the incoming shot's sub-frames render
                        // with the morphed base params for this frame's blend.
                        FractalParameters? overrideBase =
                            (morphBase != null && s.OriginalIndex == frame.PrimaryOriginalIndex)
                                ? morphBase : null;
                        uint[] buf = RenderShotFrame(resolved, s.OriginalIndex, s.LocalTime, w, h, ct,
                            overrideBase, s.GlobalTime, globalTracks, audioSource, audioTracks,
                            cleanFroxelFrame ? froxelHistory : null,
                            motionFrame ? prevReliefCam : null,
                            motionFrame ? motionAov : null,
                            cleanFroxelFrame ? svgfHistory : null);

                        // #1256 — on a shot's first frame, compare the relief trace with
                        // the same frame traced at a small size; stop early if asked.
                        if (collapseChecked.Add(s.OriginalIndex))
                        {
                            var exportStats = FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.LastTraceStats;
                            string? warn = CheckReliefCollapse(resolved, s.OriginalIndex, s.LocalTime, w, h, ct,
                                overrideBase, s.GlobalTime, globalTracks, audioSource, audioTracks, exportStats, scene);
                            if (warn != null && preview) previewWarning = warn;   // #1257 — report, don't ask
                            else if (warn != null)
                            {
                                bool go;
                                if (options.ReliefCollapseConfirm != null) go = options.ReliefCollapseConfirm(warn);
                                else { Console.Error.WriteLine("[scene] warning: " + warn); go = true; }
                                if (!go)
                                {
                                    png.Dispose();
                                    try { Directory.Delete(pngFolder, recursive: true); } catch { /* best effort */ }
                                    return new SceneVideoResult(false, framesWritten, null, null,
                                        "Scene export stopped: " + warn);
                                }
                            }
                        }
                        float wt = (float)s.Weight;
                        for (int i = 0; i < n; i++)
                        {
                            uint p = buf[i];
                            int b = (int)(p & 0xFF);
                            int g = (int)((p >> 8) & 0xFF);
                            int r = (int)((p >> 16) & 0xFF);
                            int j = i * 3;
                            accum[j]     += r * wt;
                            accum[j + 1] += g * wt;
                            accum[j + 2] += b * wt;
                        }
                    }

                    // S1 (#398) — advance the previous-frame camera to this frame's
                    // relief camera (set by the render on a relief frame; null after a
                    // flat frame, which resets the motion baseline).
                    if (motionFrame) prevReliefCam = motionAov!.CurrentCamera;

                    // ── Frame-composited transition (Crossfade uniform / LightSweep wipe) ──
                    if (frozenComposite)
                    {
                        uint[] frozen = GetFrozen(resolved, frame.OutgoingOriginalIndex,
                                                  frame.OutgoingLocalTime, w, h, frozenCache, ct);
                        bool sweep = visual == SceneTransitionKind.LightSweep;
                        double blendC = frame.Blend;   // 1 = incoming, 0 = outgoing
                        for (int i = 0; i < n; i++)
                        {
                            // Per-pixel incoming weight: uniform for a crossfade,
                            // a swept soft edge for a light-sweep.
                            float bl;
                            if (sweep)
                            {
                                int x = i % w;
                                double u = w > 1 ? (double)x / (w - 1) : 0.0;
                                bl = (float)SceneTransitions.LightSweepWeight(u, blendC);
                            }
                            else bl = (float)blendC;
                            float ibl = 1f - bl;

                            uint fp = frozen[i];
                            int fb = (int)(fp & 0xFF);
                            int fg = (int)((fp >> 8) & 0xFF);
                            int fr = (int)((fp >> 16) & 0xFF);
                            int j = i * 3;
                            float r = accum[j]     * bl + fr * ibl;
                            float g = accum[j + 1] * bl + fg * ibl;
                            float b = accum[j + 2] * bl + fb * ibl;
                            outBuf[i] = Pack(r, g, b);
                        }
                    }
                    else
                    {
                        for (int i = 0; i < n; i++)
                        {
                            int j = i * 3;
                            outBuf[i] = Pack(accum[j], accum[j + 1], accum[j + 2]);
                        }
                    }

                    // #1065 — opt-in: burn the scene debug text (clock, shot, camera
                    // segment + pose) into the frame for debugging exported timing /
                    // camera paths. Off → untouched (byte-identical).
                    if (overlayTimeline != null)
                    {
                        var sample = overlayTimeline.Sample(frame.FrameCenterTime);
                        FractalParameters? posed = null;
                        FractalType posedType = default;
                        if (Get(resolved, sample.OriginalIndex) is { } os)
                        {
                            posed = ShotParamsAt(os, sample.LocalTime,
                                sample.OriginalIndex == frame.PrimaryOriginalIndex ? morphBase : null,
                                frame.FrameCenterTime, globalTracks, audioSource, audioTracks);
                            posedType = os.RenderType;
                        }
                        BurnDebugOverlay(outBuf, w, h, DebugOverlayText(scene, sample, frame.FrameCenterTime,
                            overlayTimeline.TotalDuration, posed, posedType));
                    }

                    // #1257 — preview: hand back the first frame, write nothing.
                    if (preview)
                    {
                        png.Dispose();
                        try { Directory.Delete(pngFolder, recursive: true); } catch { /* best effort */ }
                        return new SceneVideoResult(true, 1, null, null, previewWarning,
                            (uint[])outBuf.Clone(), w, h);
                    }

                    png.WriteFrame(outBuf);
                    framesWritten++;
                    progress?.Invoke((double)framesWritten / plan.TotalFrames,
                        $"frame {framesWritten}/{plan.TotalFrames}");
                }
            } // Dispose drains the PNG queue.

            // ── Encode ──
            if (options.EncodeGif)
            {
                // #1053 — GIF leg: built-in encoder over the same PNG sequence.
                progress?.Invoke(1.0, "encoding " + Path.GetFileName(outPath));
                var (gok, glog) = GifFolderEncoder.Encode(pngFolder, outPath, plan.Fps, ct);
                if (!gok)
                    return new SceneVideoResult(false, framesWritten, null, pngFolder,
                        glog + " (PNG sequence kept at " + pngFolder + ")");
                if (options.KeepFrames)
                    return new SceneVideoResult(true, framesWritten, outPath, pngFolder, null);
                try { Directory.Delete(pngFolder, recursive: true); } catch { /* best effort */ }
                return new SceneVideoResult(true, framesWritten, outPath, null, null);
            }

            if (!FfmpegEncoder.IsAvailable())
            {
                return new SceneVideoResult(false, framesWritten, null, pngFolder,
                    "ffmpeg not found — kept PNG sequence at " + pngFolder + ".");
            }

            progress?.Invoke(1.0, "encoding " + Path.GetFileName(outPath));
            var (ok, log) = FfmpegEncoder
                .EncodeAsync(pngFolder, outPath, options.Encode, plan.Fps, ct)
                .GetAwaiter().GetResult();

            if (!ok)
            {
                return new SceneVideoResult(false, framesWritten, null, pngFolder,
                    "ffmpeg encode failed (PNG sequence kept at " + pngFolder + "):\n" + Tail(log));
            }

            // ── Mux audio (Phase 7 / #266) ──
            // Attach the analysed audio file to the encoded video so the exported
            // MP4 actually carries its music. A mux failure is non-fatal: keep the
            // (silent) video rather than losing the whole render.
            if (!string.IsNullOrWhiteSpace(options.AudioMuxPath) && File.Exists(options.AudioMuxPath))
            {
                progress?.Invoke(1.0, "muxing audio");
                string muxed = outPath + ".audio" + ext;
                var (mok, _) = FfmpegEncoder
                    .MuxAudioAsync(outPath, options.AudioMuxPath!, muxed, ct)
                    .GetAwaiter().GetResult();
                if (mok)
                {
                    try
                    {
                        File.Delete(outPath);
                        File.Move(muxed, outPath);
                    }
                    catch { try { File.Delete(muxed); } catch { /* best effort */ } }
                }
                else
                {
                    try { File.Delete(muxed); } catch { /* best effort */ }
                }
            }

            if (options.KeepFrames)
                return new SceneVideoResult(true, framesWritten, outPath, pngFolder, null);

            try { Directory.Delete(pngFolder, recursive: true); } catch { /* best effort */ }
            return new SceneVideoResult(true, framesWritten, outPath, null, null);
        }

        // ── #1256 relief collapse check ─────────────────────────────────────

        /// <summary>Short axis (px) of the small reference trace.</summary>
        public const int CollapseReferenceShortAxis = 360;

        /// <summary>Box-wall fraction by which the export may exceed the small
        /// reference before it counts as collapsed. Measured (#1256): the #1255 block
        /// 23–27% vs 3.8% small; fixed 5.5% vs 3.8%; Mandelbrot's established plate
        /// 21.4% at every size.</summary>
        public const double CollapseWallMargin = 0.10;

        /// <summary>The warning text when <paramref name="export"/>'s trace hits the
        /// terrain box walls more than <see cref="CollapseWallMargin"/> above the small
        /// reference trace <paramref name="small"/>; null when consistent (or when
        /// either side ran no CPU trace).</summary>
        public static string? ReliefCollapseWarning(
            FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.ReliefTraceStats export,
            FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.ReliefTraceStats small,
            int w, int h, string shotLabel)
        {
            if (export.Samples == 0 || small.Samples == 0) return null;
            if (export.WallFraction - small.WallFraction <= CollapseWallMargin) return null;
            return $"the Relief 3D trace of {shotLabel} at {w}x{h} looks collapsed: " +
                   $"{export.WallFraction:P0} of the frame is the terrain box wall vs " +
                   $"{small.WallFraction:P0} when the same frame is traced at a small size, " +
                   "so the export may show a solid block instead of the relief you see live. " +
                   "Try a smaller export size or turn on Real height.";
        }

        // Re-trace a shot frame at the small reference size and compare its box-wall
        // fraction with the export trace's. Null = nothing to report.
        private static string? CheckReliefCollapse(
            IReadOnlyDictionary<int, ResolvedShot> cache, int originalIndex,
            double localTime, int w, int h, CancellationToken ct,
            FractalParameters? overrideBase, double globalTime,
            IReadOnlyList<SceneGlobalTrack>? globalTracks,
            IAudioModulationSource? audioSource,
            IReadOnlyList<SceneAudioTrack>? audioTracks,
            FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.ReliefTraceStats exportStats,
            SceneData scene)
        {
            if (exportStats.Samples == 0) return null;   // no CPU relief trace ran
            int shortAxis = Math.Min(w, h);
            if (shortAxis <= CollapseReferenceShortAxis * 3 / 2) return null;   // already small
            double k = CollapseReferenceShortAxis / (double)shortAxis;
            int rw = Math.Max(16, (int)Math.Round(w * k)) & ~1, rh = Math.Max(16, (int)Math.Round(h * k)) & ~1;
            RenderShotFrame(cache, originalIndex, localTime, rw, rh, ct,
                overrideBase, globalTime, globalTracks, audioSource, audioTracks);
            var small = FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.LastTraceStats;
            string label = originalIndex >= 0 && originalIndex < scene.Shots.Count
                ? $"shot {originalIndex + 1} ('{scene.Shots[originalIndex].Name}')"
                : $"shot {originalIndex + 1}";
            return ReliefCollapseWarning(exportStats, small, w, h, label);
        }

        // ── #1065 debug overlay ─────────────────────────────────────────────

        /// <summary>The overlay text for one output frame: the live HUD's
        /// <see cref="SceneDebugInfo.Format"/> at the frame's scene time, with the
        /// camera pose read back from the frame's own params (null = no pose).</summary>
        public static string DebugOverlayText(SceneData scene, SceneSample sample, double clock,
            double totalSeconds, FractalParameters? frameParams, FractalType type)
        {
            CameraState? pose = null;
            bool relief = false;
            if (frameParams != null && CameraParamBinding.Supports(type, frameParams))
            {
                pose = CameraParamBinding.ReadFor(frameParams, type);
                relief = CameraParamBinding.IsReliefCamera(frameParams);
            }
            return SceneDebugInfo.Format(scene, sample, clock, totalSeconds, pose, relief);
        }

        /// <summary>Burn <paramref name="text"/> into the bottom-left of a frame:
        /// light grey 5×7 glyphs on a 50% black panel, 2× from 540p up so it stays
        /// legible in a video. Returns the panel rectangle.</summary>
        public static (int X0, int Y0, int X1, int Y1) BurnDebugOverlay(uint[] frame, int w, int h, string text)
            => FracturingFog.Rendering.Lighting.ScreenSpacePost.DrawTextBlockBottomLeft(
                frame, w, h, text, 0xFFDDDDDDu, h >= 540 ? 2 : 1);

        // ── Rendering ────────────────────────────────────────────────────────

        // The frame's FractalParameters for one shot at one instant: fresh params
        // per sub-frame so the animation + camera pose at this local time don't leak
        // into the next sub-frame. overrideBase carries a ParamMorph-interpolated
        // baseline for this frame when present. Shared by the render and the #1065
        // debug overlay (which reads the camera pose back from these params).
        private static FractalParameters ShotParamsAt(ResolvedShot shot, double localTime,
            FractalParameters? overrideBase, double globalTime,
            IReadOnlyList<SceneGlobalTrack>? globalTracks,
            IAudioModulationSource? audioSource,
            IReadOnlyList<SceneAudioTrack>? audioTracks)
        {
            var p = (overrideBase ?? shot.BaseParams).Clone();

            // Param animation at this local time. Procedural animators integrate
            // phase linearly in dt, so a single Tick(localTime) lands at the same
            // pose the bus's many small ticks would, deterministically.
            if (shot.Animation != null)
            {
                foreach (var animator in shot.Animation.ToAnimators(p))
                {
                    if (localTime > 0) animator.Tick(localTime);
                }
            }

            // #1700 — a Math Plane region's script plays on shot-local time (#2217: and a
            // Math Plane 3D region's; each clock only drives its own family).
            if (shot.PlayScript)
            {
                p.MathPlaneScriptTime = global::System.Math.Max(0, localTime);
                p.MathPlane3DScriptTime = global::System.Math.Max(0, localTime);
            }

            // Keyframed orbit camera at this local time (looped over its own
            // duration, mirroring the S6 CameraTrackAnimator Loop=true).
            if (shot.Camera != null && shot.Camera.Keys.Count > 0
                && CameraParamBinding.Supports(shot.RenderType, p))
            {
                double camDur = shot.Camera.Duration;
                double t = localTime;
                if (camDur > 0) t -= global::System.Math.Floor(t / camDur) * camDur;
                // #1049 — relief-aware: a Relief 3D shot drives its oblique camera.
                // #2077 — the full pose and the move modes (dive / fly-through), at the
                // shot's zoom — the same entry point live playback uses.
                CameraParamBinding.ApplyTrack(p, shot.RenderType, shot.Camera, t, shot.Zoom);
            }

            // Scene-wide post/look tracks (S8) at this sub-frame's global time —
            // applied last so a scene exposure/bloom ramp overrides the shot's own
            // lighting uniformly across the whole timeline. No-op when the scene
            // has no global tracks (frozen-outgoing renders pass none).
            SceneGlobalTracks.Apply(globalTracks, p, globalTime);

            // Scene-wide audio-reactive tracks (Phase 7 / #266) at this sub-frame's
            // GLOBAL scene time, seeked deterministically from the offline source.
            // Applied after the keyframe globals — the live modulation layer riding
            // the static look. No-op when no source (frozen-outgoing renders, or a
            // scene without audio).
            if (audioSource != null && audioTracks is { Count: > 0 })
                SceneAudioTracks.Apply(audioTracks, p, audioSource.SampleAt(globalTime));

            // Per-shot tone-map override (S8). Applied last so it pins this shot's
            // HDR tone-map regardless of the region lighting; null = inherit.
            if (shot.ToneMap is { } tm)
            {
                var fx = p.Lighting;
                fx.ToneMap = tm;
                p.Lighting = fx;
            }
            return p;
        }

        private static uint[] RenderShotFrame(
            IReadOnlyDictionary<int, ResolvedShot> cache, int originalIndex,
            double localTime, int w, int h, CancellationToken ct,
            FractalParameters? overrideBase = null,
            double globalTime = 0.0,
            IReadOnlyList<SceneGlobalTrack>? globalTracks = null,
            IAudioModulationSource? audioSource = null,
            IReadOnlyList<SceneAudioTrack>? audioTracks = null,
            FracturingFog.Rendering.Lighting.FroxelHistory? froxelHistory = null,
            FracturingFog.Rendering.Lighting.ReliefMotionVector.CameraView? previousCamera = null,
            FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.ReliefAovBuffers? motionAov = null,
            FracturingFog.Imaging.SvgfHistory? svgfHistory = null)
        {
            if (!cache.TryGetValue(originalIndex, out var shot))
                return BlackFrame(w, h);

            // #2188 — a 2D camera track moves the shot's view (exact centre, log zoom) at
            // this local time, looped over its own duration like the 3D camera. A turned
            // picture renders a square canvas that covers the turned frame at the same
            // pixel size, then resamples it (the calculators have no view rotation).
            if (shot.Camera2D is { Keys.Count: > 0 } track2D && TryPose2D(track2D, localTime, out var pose2D))
            {
                if (!pose2D.IsRotated)
                    return RenderResolved(shot.WithView(pose2D), localTime, w, h, ct, overrideBase, globalTime, globalTracks,
                        audioSource, audioTracks, froxelHistory, previousCamera, motionAov, svgfHistory);
                int d = View2DRotation.CanvasSize(w, h);
                var canvasPose = pose2D with { ZoomLog10 = pose2D.ZoomLog10 + View2DRotation.CanvasZoomLog10(w, h, d) };
                var canvas = RenderResolved(shot.WithView(canvasPose), localTime, d, d, ct, overrideBase, globalTime,
                    globalTracks, audioSource, audioTracks);
                return View2DRotation.Resample(canvas, d, w, h, pose2D.RotationDeg);
            }
            return RenderResolved(shot, localTime, w, h, ct, overrideBase, globalTime, globalTracks,
                audioSource, audioTracks, froxelHistory, previousCamera, motionAov, svgfHistory);
        }

        /// <summary>#2188 — the 2D camera track's pose at <paramref name="localTime"/>
        /// (looped over the track's duration); false when a key is unreadable.</summary>
        internal static bool TryPose2D(View2DTrack track, double localTime, out View2DPose pose)
        {
            double t = localTime;
            double dur = track.Duration;
            if (dur > 0) t -= global::System.Math.Floor(t / dur) * dur;
            try { pose = track.Evaluate(t); return true; }
            catch (FormatException) { pose = default; return false; }
        }

        private static uint[] RenderResolved(
            ResolvedShot shot, double localTime, int w, int h, CancellationToken ct,
            FractalParameters? overrideBase = null,
            double globalTime = 0.0,
            IReadOnlyList<SceneGlobalTrack>? globalTracks = null,
            IAudioModulationSource? audioSource = null,
            IReadOnlyList<SceneAudioTrack>? audioTracks = null,
            FracturingFog.Rendering.Lighting.FroxelHistory? froxelHistory = null,
            FracturingFog.Rendering.Lighting.ReliefMotionVector.CameraView? previousCamera = null,
            FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.ReliefAovBuffers? motionAov = null,
            FracturingFog.Imaging.SvgfHistory? svgfHistory = null)
        {
            var p = ShotParamsAt(shot, localTime, overrideBase, globalTime, globalTracks, audioSource, audioTracks);

            var req = new PosterRequest
            {
                FractalType = shot.RenderType,
                Width = w, Height = h,
                CenterX = shot.CenterX, CenterXLo = shot.CenterXLo,
                CenterX2 = shot.CenterX2, CenterX3 = shot.CenterX3,
                CenterY = shot.CenterY, CenterYLo = shot.CenterYLo,
                CenterY2 = shot.CenterY2, CenterY3 = shot.CenterY3,
                CenterX4 = shot.CenterX4, CenterX5 = shot.CenterX5, CenterX6 = shot.CenterX6, CenterX7 = shot.CenterX7,
                CenterY4 = shot.CenterY4, CenterY5 = shot.CenterY5, CenterY6 = shot.CenterY6, CenterY7 = shot.CenterY7,
                Zoom = shot.Zoom,
                CenterExact = shot.CenterExact,   // #2188 — a 2D track past OD's precision
                ZoomLog10 = shot.ZoomLog10,       // #2188 — and past double's zoom range
                MaxIterations = shot.MaxIterations,
                Quality = shot.Quality,
                ColorMap = shot.ThemeAt(localTime),
                FractalParameters = p,
                FroxelHistory = froxelHistory,   // #468 cross-frame froxel temporal (null = spatial-only)
                // S4 (#402) — SVGF temporal denoise history; the pass carries the previous
                // frame's camera on it, so it takes precedence over the motion-blur camera.
                PreviousCamera = svgfHistory?.PrevCamera ?? previousCamera,
                SvgfHistory = svgfHistory,
            };

            // Relief 3D (#408, scene). When the shot's params enable the oblique
            // raymarch (region.ApplyRelief3DTo populated them, or a global/audio
            // track flipped it on), render the COMPOSED relief+froxel buffer via
            // PosterRenderer.RenderToPixels instead of the flat capture calculator
            // — the scene renderer previously dropped relief entirely here. Like
            // the flat path (and the batch loops), RenderToPixels returns the raw
            // composed colour buffer BEFORE b/c / view-transform / interior
            // composite, so it slots straight into the accumulator.
            //
            // Cross-frame froxel temporal (#468, roadmap S6). A shared FroxelHistory
            // is threaded here (froxelHistory) so animated fog blends toward the
            // previous OUTPUT frame's pre-integration grid, exactly like the batch
            // video/slideshow legs. The caller only supplies it on clean continuous
            // frames — a single motion-blur sub-frame, no frozen composite — so the
            // "one previous frame per store" model stays well-defined; motion-blur
            // sub-frame averaging and frozen crossfade/light-sweep frames pass null
            // (spatial-only) instead. Shot cuts change the camera grid, so the
            // grid-key check in FroxelHistory re-seeds automatically at each cut with
            // no manual reset. Feedback still rides the shot params
            // (Relief2DFroxelTemporal); a null history or feedback 0 is byte-identical
            // to the single-frame path.
            if (p.Relief2DEnabled && p.Relief2DRaymarch)
                return PosterRenderer.RenderToPixels(req, ct, out _, out _, motionAov);

            IFractalCalculator? alt = PosterRenderer.BuildCaptureCalculator(req);
            if (alt != null)
            {
                alt.Calculate(ct);
                if (alt.SupportsZoomPan && shot.Quality != null)   // #1344 — the preset's sub-pixel AA
                    FracturingFog.Rendering.Supersampling.AccumulateAlt(alt, shot.Quality.AaSamples, ct);
                PaletteWarp.Turn(alt.ColorBuffer, w * h, req.ColorMap, shot.RenderType, p);   // #523
                return CopyBuffer(alt.ColorBuffer, w, h);
            }

            var calc = new MandelbrotCalculator(w, h)
            {
                CenterX = shot.CenterX, CenterXLo = shot.CenterXLo,
                CenterX2 = shot.CenterX2, CenterX3 = shot.CenterX3,
                CenterY = shot.CenterY, CenterYLo = shot.CenterYLo,
                CenterY2 = shot.CenterY2, CenterY3 = shot.CenterY3,
                CenterX4 = shot.CenterX4, CenterX5 = shot.CenterX5, CenterX6 = shot.CenterX6, CenterX7 = shot.CenterX7,
                CenterY4 = shot.CenterY4, CenterY5 = shot.CenterY5, CenterY6 = shot.CenterY6, CenterY7 = shot.CenterY7,
                Zoom = shot.Zoom,
                MaxIterations = shot.MaxIterations,
                ColorMap = CategoryThemes.With(shot.ThemeAt(localTime), p),   // #2267
                Quality = shot.Quality,
                BlaTolerance = p.BlaTolerance,   // #1275
                SolidRegionSkip = p.SolidRegionSkip,   // #1343
                SolidRegionAuto = p.SolidRegionAuto,   // #1394
                LaMode = p.DeepLa,                     // #1629
            };
            if (shot.CenterExact != null || !double.IsNaN(shot.ZoomLog10))
                calc.SetDepth(shot.CenterExact, shot.ZoomLog10);   // #2188 — a deep 2D track frame
            calc.Calculate(ct);
            if (shot.Quality != null)   // #1344 — the preset's sub-pixel AA (adaptive with AdaptiveAa)
                FracturingFog.Rendering.Supersampling.AccumulateMandelbrot(calc, shot.Quality.AaSamples,
                    FracturingFog.Rendering.AdaptiveAa.From(p), ct);
            FracturingFog.Rendering.Lighting.ScreenSpacePost.ApplySsao2D(calc, p);   // #1448, after the AA as live
            PaletteWarp.Turn(calc.ColorBuffer, w * h, calc.ColorMap, shot.RenderType, p);   // #523
            return CopyBuffer(calc.ColorBuffer, w, h);
        }

        private static uint[] GetFrozen(
            IReadOnlyDictionary<int, ResolvedShot> cache, int originalIndex,
            double localTime, int w, int h, Dictionary<int, uint[]> frozenCache,
            CancellationToken ct)
        {
            if (frozenCache.TryGetValue(originalIndex, out var f)) return f;
            f = RenderShotFrame(cache, originalIndex, localTime, w, h, ct);
            frozenCache[originalIndex] = f;
            return f;
        }

        // ── Resolution ───────────────────────────────────────────────────────

        private static ResolvedShot? Get(IReadOnlyDictionary<int, ResolvedShot> cache, int index)
            => cache.TryGetValue(index, out var s) ? s : null;

        private static void Resolve(SceneData scene, int originalIndex,
                                    Dictionary<int, ResolvedShot> cache)
        {
            if (originalIndex < 0 || originalIndex >= scene.Shots.Count) return;
            if (cache.ContainsKey(originalIndex)) return;
            cache[originalIndex] = ResolveShot(scene.Shots[originalIndex]);
        }

        private static ResolvedShot ResolveShot(SceneShot shot)
        {
            FractalRegion? region = string.IsNullOrEmpty(shot.RegionName)
                ? null
                : FractalRegionLibrary.Instance.FindByName(shot.RegionName);

            FractalType type = region?.FractalType ?? shot.FractalType;
            var quality = region?.QualityPreset ?? QualityPreset.Standard;

            double zoom = region is { Zoom: > 0 } ? region.Zoom : 1.0;
            int iter = region != null && region.Iterations > 0
                ? region.Iterations
                : quality.ComputeIterations(zoom);

            var p = new FractalParameters();
            if (region != null)
            {
                region.ApplyHeadlessParams(p);
                // #960 — per-family snapshot (Julia c, 3D camera, …), as interactive recall does.
                region.ApplyFamilyParams(p);
            }

            // #295 follow-up — per-shot lighting override by name. Borrow another
            // region's captured Lighting & FX for this shot, overriding the shot
            // region's own lighting applied above. Precedence: scene global track
            // > this shot override > shot region > theme > default. Applied
            // wholesale (ApplyLighting* replaces p.Lighting), so the named source
            // wins. No-op when unset or the named region is missing.
            if (!string.IsNullOrEmpty(shot.LightingRegionName))
            {
                var lightRegion = FractalRegionLibrary.Instance.FindByName(shot.LightingRegionName);
                if (lightRegion != null)
                {
                    if (lightRegion.LightingIsAuthoritative)
                        lightRegion.ApplyLightingAuthoritative(p);
                    else
                        lightRegion.ApplyLightingTo(p);
                }
            }

            // #1059 — per-shot Lighting & FX preset, over the (legacy) borrow above.
            // Shared rule with live playback; a missing preset is a no-op.
            if (SceneShotLighting.HasPreset(shot)
                && SceneShotLighting.TryApplyPreset(shot, p.Lighting,
                    shot.LightingPresetIsBuiltIn ? null : LightingFxPresetLibrary.Load(), out var presetFx))
            {
                p.Lighting = presetFx;
            }

            var anim = ResolveAnimation(shot, region);

            return new ResolvedShot
            {
                RenderType = type,
                CenterX  = region?.CenterX  ?? 0, CenterXLo = region?.CenterXLo ?? 0,
                CenterX2 = region?.CenterX2 ?? 0, CenterX3  = region?.CenterX3  ?? 0,
                CenterY  = region?.CenterY  ?? 0, CenterYLo = region?.CenterYLo ?? 0,
                CenterY2 = region?.CenterY2 ?? 0, CenterY3  = region?.CenterY3  ?? 0,
                CenterX4 = region?.CenterX4 ?? 0, CenterX5 = region?.CenterX5 ?? 0, CenterX6 = region?.CenterX6 ?? 0, CenterX7 = region?.CenterX7 ?? 0,
                CenterY4 = region?.CenterY4 ?? 0, CenterY5 = region?.CenterY5 ?? 0, CenterY6 = region?.CenterY6 ?? 0, CenterY7 = region?.CenterY7 ?? 0,
                Zoom = zoom,
                MaxIterations = iter,
                Quality = quality,
                Themes = ResolveThemeSchedule(shot, region),
                ThemeRotateSeconds = shot.ThemeRotateSeconds,
                BaseParams = p,
                Animation = anim,
                Camera = shot.Camera,
                // #2188 — the 2D camera track drives 2D types only (3D shots have their own camera).
                Camera2D = shot.Camera2D is { Keys.Count: > 0 } && !FracturingFog.ViewState.FractalViewState.IsThreeD(type) ? shot.Camera2D : null,
                ToneMap = shot.ToneMap,
                PlayScript = FracturingFog.Abstractions.Animation.SceneShotScript.Plays(shot, type, p),
            };
        }

        private static AnimationData? ResolveAnimation(SceneShot shot, FractalRegion? region)
        {
            string? name = !string.IsNullOrEmpty(shot.AnimationName)
                ? shot.AnimationName
                : region?.AnimationName;
            return string.IsNullOrEmpty(name) ? null : AnimationLibrary.Instance.GetByName(name);
        }

        // #1052 — theme selection is the shared SceneThemeSchedule rule (shot theme
        // → region's first valid curated → HSV, with optional rotation by shot
        // time), so the export matches live scene playback.
        // #1052 — the shared SceneThemeResolver plan (also used by live scene
        // playback), resolved once per shot into one map or the rotation's maps.
        private static IColorMap[] ResolveThemeSchedule(SceneShot shot, FractalRegion? region)
        {
            var plan = SceneThemeResolver.Plan(shot, region);
            var maps = new IColorMap[plan.Names.Count];
            for (int i = 0; i < maps.Length; i++) maps[i] = ColorPalette.GetPaletteByName(plan.Names[i]);
            return maps;
        }

        // ── Pixel helpers ────────────────────────────────────────────────────

        private static uint Pack(float r, float g, float b)
        {
            int ri = (int)(r + 0.5f); if (ri < 0) ri = 0; else if (ri > 255) ri = 255;
            int gi = (int)(g + 0.5f); if (gi < 0) gi = 0; else if (gi > 255) gi = 255;
            int bi = (int)(b + 0.5f); if (bi < 0) bi = 0; else if (bi > 255) bi = 255;
            return 0xFF000000u | ((uint)ri << 16) | ((uint)gi << 8) | (uint)bi;
        }

        private static uint[] CopyBuffer(uint[] src, int w, int h)
        {
            int n = w * h;
            if (src.Length == n) return (uint[])src.Clone();
            var dst = new uint[n];
            Array.Copy(src, dst, global::System.Math.Min(src.Length, n));
            return dst;
        }

        private static uint[] BlackFrame(int w, int h)
        {
            var f = new uint[w * h];
            for (int i = 0; i < f.Length; i++) f[i] = 0xFF000000u;
            return f;
        }

        private static string Sanitize(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Replace(' ', '_');
        }

        private static string Tail(string log)
        {
            if (string.IsNullOrEmpty(log)) return "(no output)";
            return log.Length <= 2000 ? log : "…" + log[^2000..];
        }

        // Fully-resolved shot render state, cached per source-shot index.
        private sealed class ResolvedShot
        {
            public FractalType RenderType;
            public double CenterX, CenterXLo, CenterX2, CenterX3;
            public double CenterX4, CenterX5, CenterX6, CenterX7;   // #1320 — OD limbs
            public double CenterY, CenterYLo, CenterY2, CenterY3;
            public double CenterY4, CenterY5, CenterY6, CenterY7;
            public double Zoom;
            public int MaxIterations;
            public QualityPreset Quality = QualityPreset.Standard;
            public IColorMap[] Themes = null!;
            public double ThemeRotateSeconds;

            /// <summary>The colour map for this shot at <paramref name="localTime"/>
            /// (constant unless the shot rotates themes, #1052).</summary>
            public IColorMap ThemeAt(double localTime)
                => Themes[SceneThemeSchedule.StepIndex(localTime, ThemeRotateSeconds, Themes.Length)];
            public FractalParameters BaseParams = null!;
            public AnimationData? Animation;
            public CameraTrack? Camera;
            /// <summary>#2188 — the shot's 2D camera track (2D types only), else null.</summary>
            public View2DTrack? Camera2D;
            /// <summary>#2188 — the exact centre of a deep 2D track frame (null = the limbs).</summary>
            public FracturingFog.FFMath.ExactCentre? CenterExact;
            /// <summary>#2188 — the log zoom of a 2D track frame past double's range (NaN = <see cref="Zoom"/>).</summary>
            public double ZoomLog10 = double.NaN;

            /// <summary>#2188 — this shot at the 2D track's <paramref name="pose"/>: its
            /// centre (limbs, plus the exact centre past OD), zoom (its log past double)
            /// and iterations (at least what the quality preset gives at that zoom).</summary>
            public ResolvedShot WithView(View2DPose pose)
            {
                var r = (ResolvedShot)MemberwiseClone();
                var od = pose.Centre.ToDeep();
                r.CenterX = od.Re.X0; r.CenterXLo = od.Re.X1; r.CenterX2 = od.Re.X2; r.CenterX3 = od.Re.X3;
                r.CenterX4 = od.Re.X4; r.CenterX5 = od.Re.X5; r.CenterX6 = od.Re.X6; r.CenterX7 = od.Re.X7;
                r.CenterY = od.Im.X0; r.CenterYLo = od.Im.X1; r.CenterY2 = od.Im.X2; r.CenterY3 = od.Im.X3;
                r.CenterY4 = od.Im.X4; r.CenterY5 = od.Im.X5; r.CenterY6 = od.Im.X6; r.CenterY7 = od.Im.X7;
                r.CenterExact = pose.NeedsExactCentre ? pose.Centre : null;
                r.Zoom = pose.Zoom;
                r.ZoomLog10 = FracturingFog.ViewState.ZoomLog.BeyondDouble(pose.ZoomLog10) ? pose.ZoomLog10 : double.NaN;
                r.MaxIterations = global::System.Math.Max(MaxIterations, Quality.ComputeIterationsLog10(pose.ZoomLog10));
                return r;
            }
            public Rendering.Lighting.ToneMapOperator? ToneMap;
            /// <summary>#1700 — the shot plays its Math Plane region's script on local time.</summary>
            public bool PlayScript;
        }
    }
}
