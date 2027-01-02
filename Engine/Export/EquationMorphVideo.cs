// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Render;

namespace FracturingFog.Export
{
    /// <summary>One export of <see cref="EquationMorphVideo"/>.</summary>
    /// <param name="Template">The view, with its size; every frame is this picture with another equation.</param>
    /// <param name="Path">The file, or the folder of a PNG sequence.</param>
    public sealed record EquationMorphJob(PosterRequest Template, string A, string B, int Frames, LiveRecordingExportOptions Output, string Path);

    /// <param name="Frames">Frames in the output; fewer than asked when it was stopped.</param>
    /// <param name="Kept">The folder of the drawn frames, when they could not be encoded.</param>
    public sealed record EquationMorphResult(bool Ok, int Frames, string Log, string? Kept = null);

    /// <summary>#2494 — draws the frames of an <see cref="EquationMorph"/> off screen, as a poster is drawn, and writes them
    /// in the format of the Output profile.</summary>
    public static class EquationMorphVideo
    {
        /// <summary><paramref name="template"/> with the equation <paramref name="source"/>.</summary>
        public static PosterRequest Frame(PosterRequest template, string source)
        {
            var p = (template.FractalParameters ?? new FractalParameters()).Clone();
            EquationMorph.Put(p, source);
            return template with
            {
                FractalType = FractalType.UserEquation,
                FractalParameters = p,
                // The height field on screen belongs to one equation; each frame works out its own.
                ReliefField = null, ReliefFieldW = 0, ReliefFieldH = 0,
                TemporalAa = false,   // for stills (#1380)
            };
        }

        /// <param name="frameDone">Number of frames drawn so far.</param>
        /// <param name="encoding">0 to 1.</param>
        /// <param name="stop">Ends after the frames drawn so far, which are still written.</param>
        /// <param name="abandon">Ends at once and writes nothing.</param>
        public static async Task<EquationMorphResult> RunAsync(EquationMorphJob job,
            Func<string, int, int, IVideoWriter?>? nativeMp4 = null, bool ffmpegAllowed = true,
            IProgress<int>? frameDone = null, IProgress<double>? encoding = null,
            CancellationToken stop = default, CancellationToken abandon = default)
        {
            if (EquationMorph.Validate(job.A, job.B) is { } wrong) return new(false, 0, wrong);
            if (LiveRecordingEncoder.RequiresFfmpeg(job.Output.Format) && !(ffmpegAllowed && FfmpegEncoder.IsAvailable()))
                return new(false, 0, $"{OutputProfile.FormatLabel(job.Output.Format)} needs ffmpeg. Pick MP4 (H.264), GIF or PNG sequence in the Output profile, or install ffmpeg (FFmpeg Setup).");

            string temp = global::FracturingFog.Abstractions.FileLocations.Work("FracturingFog", "Morph_" + Guid.NewGuid().ToString("N"));
            bool keep = false;
            try
            {
                var frames = new List<LiveRecordingFrame>();
                int w = 0, h = 0;
                double seconds = 1.0 / Math.Clamp(job.Output.Fps, 1, 120);
                using (var either = CancellationTokenSource.CreateLinkedTokenSource(stop, abandon))
                {
                    await Task.Run(() =>
                    {
                        Directory.CreateDirectory(temp);
                        for (int i = 0; i < job.Frames && !either.IsCancellationRequested; i++)
                        {
                            string file = $"f_{i + 1:D6}.png";
                            var req = Frame(job.Template, EquationMorph.Synthesize(job.A, job.B, EquationMorph.At(i, job.Frames)))
                                with { Path = Path.Combine(temp, file), Format = ImageFileFormat.Png };
                            try
                            {
                                var done = PosterRenderer.RenderToFile(req, either.Token);
                                either.Token.ThrowIfCancellationRequested();   // some renderers return a part of the picture
                                (w, h) = (done.SavedWidth, done.SavedHeight);
                            }
                            catch (OperationCanceledException) { break; }
                            frames.Add(new LiveRecordingFrame { FileName = file, Seconds = seconds });
                            frameDone?.Report(frames.Count);
                        }
                    }, CancellationToken.None).ConfigureAwait(false);
                }
                abandon.ThrowIfCancellationRequested();
                if (frames.Count == 0) return new(false, 0, "Stopped before the first frame.");

                string manifest = Path.Combine(temp, LiveFrameRecorder.ManifestFileName);
                await File.WriteAllTextAsync(manifest, LiveFrameRecorder.BuildConcatManifest(frames), new UTF8Encoding(false), abandon).ConfigureAwait(false);
                var rec = new LiveRecordingResult
                {
                    Folder = temp, ManifestPath = manifest, Frames = frames, Width = w, Height = h,
                    CaptureFps = job.Output.Fps, DurationSeconds = frames.Count * seconds,
                };
                if (Path.GetDirectoryName(Path.GetFullPath(job.Path)) is { } folder) Directory.CreateDirectory(folder);
                (bool Ok, string Log) wrote;
                try
                {
                    wrote = await LiveRecordingEncoder.EncodeAsync(rec, job.Output, job.Path, nativeMp4, ffmpegAllowed, encoding, abandon).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { wrote = (false, ex.Message); }
                abandon.ThrowIfCancellationRequested();
                keep = !wrote.Ok;   // drawing them may have taken long
                return new(wrote.Ok, frames.Count, wrote.Log, keep ? temp : null);
            }
            catch (OperationCanceledException) { return new(false, 0, "Cancelled."); }
            finally
            {
                if (!keep) try { if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}
