// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/OutputProfile.cs
//
// #2081 — one saved Output profile for every video path: Slideshow, Video
// Zoom, Scene export and Quick Record (F9). Before this, record / format /
// encode / TAA / dither / iteration-cap settings lived in five places (Video
// Zoom's session-only fields, the Video Settings dialog, the slideshow preset's
// Record block, the Scene editor's Encode combo and the Quick Record prefs).
// The profile absorbs the #946 Quick Record prefs (live-recording.json is read
// once to seed the first profile) plus the live video-engine quality knobs.
// Lives in Abstractions so UI.Avalonia (no Engine reference), the host's
// export flows and the Command builder seed all read the same object.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Serialization;

using FracturingFog.Batch;
using FracturingFog.Render;

namespace FracturingFog.Models
{
    /// <summary>One named Output profile (#2081).</summary>
    public sealed class OutputProfile
    {
        /// <summary>User-visible name; the store's key (case-insensitive).</summary>
        public string Name { get; set; } = OutputProfileStore.DefaultName;

        // ── Recording ─────────────────────────────────────────────────────

        /// <summary>"Record this run": a Video Zoom or a slideshow (any type)
        /// is captured while it plays. Quick Record (F9) and Scene export
        /// always write a file, so they ignore this switch.</summary>
        public bool Record { get; set; }

        /// <summary>Output format (MP4 / WebM / lossless MKV / GIF / PNG sequence).</summary>
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public LiveRecordingFormat Format { get; set; } = LiveRecordingFormat.Mp4H264;

        /// <summary>Encode preset (ignored by the lossless MKV and PNG-sequence formats).</summary>
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public LiveRecordingQuality Quality { get; set; } = LiveRecordingQuality.High;

        /// <summary>Rate the render window is sampled at while recording live (1..60).</summary>
        public int CaptureFps { get; set; } = 30;

        /// <summary>Frame rate of a saved live recording (resampled from the capture timeline).</summary>
        public int OutputFps { get; set; } = 30;

        /// <summary>Saved live-recording size as a percentage of the render window (10..100).</summary>
        public int ScalePercent { get; set; } = 100;

        /// <summary>True → ask how / where to save when a recording or export
        /// ends. False → save straight to <see cref="OutputFolder"/>.</summary>
        public bool AskOnStop { get; set; } = true;

        /// <summary>Destination for no-prompt saves. Empty → Videos\FracturingFog
        /// (see <see cref="ResolveOutputFolder"/>).</summary>
        public string OutputFolder { get; set; } = "";

        // ── Live video quality (Video Zoom + video slideshows) ────────────

        /// <summary>Temporal smoothing strength 0..100 (TAA blend weight).</summary>
        public int TaaSmoothing { get; set; } = 55;

        /// <summary>Band-edge dither on / off.</summary>
        public bool BandDither { get; set; }

        /// <summary>Band-edge dither strength 0..100.</summary>
        public int BandDitherStrength { get; set; } = 25;

        /// <summary>Adaptive iteration cap during playback / recording.</summary>
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public VideoIterCapMode IterCapMode { get; set; } = VideoIterCapMode.Global;

        // ── Helpers ───────────────────────────────────────────────────────

        /// <summary>Quality applies to every format except the lossless MKV and PNG sequence.</summary>
        [JsonIgnore]
        public bool IsQualityApplicable =>
            Format is not (LiveRecordingFormat.MkvFfv1 or LiveRecordingFormat.PngSequence);

        public LiveRecordingExportOptions ToExportOptions() => new()
        {
            Format = Format,
            Quality = Quality,
            Fps = OutputFps,
            ScalePercent = ScalePercent,
        };

        public void SetExportOptions(LiveRecordingExportOptions o)
        {
            Format = o.Format;
            Quality = o.Quality;
            OutputFps = o.Fps;
            ScalePercent = o.ScalePercent;
        }

        /// <summary><see cref="OutputFolder"/>, or the user's Videos folder
        /// (falling back to Documents / temp).</summary>
        public string ResolveOutputFolder()
        {
            if (!string.IsNullOrWhiteSpace(OutputFolder)) return OutputFolder;
            foreach (var f in new[] { Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyDocuments })
            {
                string p = Environment.GetFolderPath(f);
                if (!string.IsNullOrEmpty(p)) return Path.Combine(p, "FracturingFog");
            }
            return Path.Combine(Path.GetTempPath(), "FracturingFog");
        }

        /// <summary>The offline encoders (image slideshow recording, Scene export,
        /// <c>--batch</c> slideshow / scene) take one of four presets. H.265,
        /// WebM and PNG sequence have no offline preset and fall back to
        /// high-quality H.264; <see cref="IsOfflineEncodeExact"/> says so.</summary>
        public BatchLossless ToOfflineEncode() => Format switch
        {
            LiveRecordingFormat.MkvFfv1 => BatchLossless.Ffv1Mkv,
            LiveRecordingFormat.Gif => BatchLossless.Gif,
            LiveRecordingFormat.Mp4H264 when Quality == LiveRecordingQuality.Lossless => BatchLossless.LosslessH264Mp4,
            _ => BatchLossless.HighQualityH264Mp4,
        };

        /// <summary>False when the offline encoders cannot write <see cref="Format"/>
        /// and fall back to high-quality H.264 MP4.</summary>
        [JsonIgnore]
        public bool IsOfflineEncodeExact =>
            Format is LiveRecordingFormat.Mp4H264 or LiveRecordingFormat.MkvFfv1 or LiveRecordingFormat.Gif;

        /// <summary><c>--encode</c> value (slideshow / scene) for this profile, or
        /// null for the default (<c>h264hq</c>). Parsed back by BatchOptions.</summary>
        [JsonIgnore]
        public string? EncodeToken => ToOfflineEncode() switch
        {
            BatchLossless.LosslessH264Mp4 => "h264",
            BatchLossless.Ffv1Mkv => "ffv1",
            BatchLossless.Gif => "gif",
            _ => null,
        };

        /// <summary><c>--lossless</c> value (<c>--mode video</c>) for this profile,
        /// or null for the default (<c>none</c> = built-in H.264 MP4). Video mode
        /// has no GIF, so GIF / H.265 / WebM / PNG sequence keep the default.</summary>
        [JsonIgnore]
        public string? VideoLosslessToken => Format switch
        {
            LiveRecordingFormat.MkvFfv1 => "ffv1",
            LiveRecordingFormat.Mp4H264 when Quality == LiveRecordingQuality.Lossless => "h264",
            _ => null,
        };

        /// <summary>Short label of a format, for the profile line and pickers.</summary>
        public static string FormatLabel(LiveRecordingFormat f) => f switch
        {
            LiveRecordingFormat.Mp4H264 => "MP4 — H.264",
            LiveRecordingFormat.Mp4H265 => "MP4 — H.265 (ffmpeg)",
            LiveRecordingFormat.WebmVp9 => "WebM — VP9 (ffmpeg)",
            LiveRecordingFormat.MkvFfv1 => "MKV — FFV1 lossless (ffmpeg)",
            LiveRecordingFormat.Gif => "Animated GIF",
            LiveRecordingFormat.PngSequence => "PNG sequence",
            _ => f.ToString(),
        };

        private static string ShortFormat(LiveRecordingFormat f) => f switch
        {
            LiveRecordingFormat.Mp4H264 => "MP4",
            LiveRecordingFormat.Mp4H265 => "MP4 H.265",
            LiveRecordingFormat.WebmVp9 => "WebM",
            LiveRecordingFormat.MkvFfv1 => "MKV lossless",
            LiveRecordingFormat.Gif => "GIF",
            LiveRecordingFormat.PngSequence => "PNG sequence",
            _ => f.ToString(),
        };

        /// <summary>The compact line shown next to the profile name, e.g.
        /// "MP4 · High · TAA 55% · iter cap Global".</summary>
        [JsonIgnore]
        public string Summary
        {
            get
            {
                var parts = new List<string> { ShortFormat(Format) };
                if (IsQualityApplicable) parts.Add(Quality.ToString());
                parts.Add($"TAA {TaaSmoothing}%");
                if (BandDither) parts.Add($"dither {BandDitherStrength}%");
                parts.Add($"iter cap {IterCapMode}");
                if (!AskOnStop) parts.Add("auto-save");
                return string.Join(" · ", parts);
            }
        }

        /// <summary>Clamp every field into its valid range (hand-edited or older files).</summary>
        public OutputProfile Normalized()
        {
            Name = string.IsNullOrWhiteSpace(Name) ? OutputProfileStore.DefaultName : Name.Trim();
            CaptureFps = Math.Clamp(CaptureFps, 1, 60);
            OutputFps = Math.Clamp(OutputFps, 1, 120);
            ScalePercent = Math.Clamp(ScalePercent, 10, 100);
            TaaSmoothing = Math.Clamp(TaaSmoothing, 0, 100);
            BandDitherStrength = Math.Clamp(BandDitherStrength, 0, 100);
            if (!Enum.IsDefined(Format)) Format = LiveRecordingFormat.Mp4H264;
            if (!Enum.IsDefined(Quality)) Quality = LiveRecordingQuality.High;
            if (!Enum.IsDefined(IterCapMode)) IterCapMode = VideoIterCapMode.Global;
            OutputFolder ??= "";
            return this;
        }

        public OutputProfile Clone() => (OutputProfile)MemberwiseClone();

        /// <summary>Seed a profile from the #946 Quick Record prefs (migration).</summary>
        public static OutputProfile FromLiveRecordingPrefs(LiveRecordingPrefs p, string name) => new OutputProfile
        {
            Name = name,
            Format = p.Format,
            Quality = p.Quality,
            CaptureFps = p.CaptureFps,
            OutputFps = p.OutputFps,
            ScalePercent = p.ScalePercent,
            AskOnStop = p.AskOnStop,
            OutputFolder = p.OutputFolder ?? "",
        }.Normalized();
    }
}
