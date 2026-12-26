// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Globalization;
using System.IO;

namespace FracturingFog.Audio
{
    /// <summary>#773 — records the shared capture driver's live audio into a new,
    /// time-stamped file per recording.</summary>
    public sealed class AudioRecordingControl : IAudioRecordingControl
    {
        private readonly Func<AudioCaptureDriver?> _driver;
        private readonly Func<string> _folder;
        private readonly Func<DateTime> _now;

        public AudioRecordingControl(Func<AudioCaptureDriver?> driver, Func<string>? folder = null, Func<DateTime>? now = null)
        {
            _driver = driver ?? throw new ArgumentNullException(nameof(driver));
            _folder = folder ?? DefaultFolder;
            _now = now ?? (() => DateTime.Now);
        }

        public bool CanRecord => _driver() is { IsRunning: true } d && d.Settings.Source != AudioSourceKind.File;
        public bool IsRecording => _driver()?.IsRecording ?? false;
        public TimeSpan Elapsed => _driver()?.RecordedTime ?? TimeSpan.Zero;
        public AudioRecordingResult? Last => _driver()?.LastRecording;

        public string? Start()
        {
            var d = _driver();
            if (d == null) return "Audio capture is off.";
            try { d.StartRecording(NewPath(_folder(), _now())); return null; }
            catch (Exception ex) { return ex.Message; }
        }

        public void Stop() => _driver()?.StopRecording();

        /// <summary>The user's Music folder (falling back to Documents, then temp) \ FracturingFog.</summary>
        public static string DefaultFolder()
        {
            foreach (var f in new[] { Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyDocuments })
            {
                string p = Environment.GetFolderPath(f);
                if (!string.IsNullOrEmpty(p)) return Path.Combine(p, "FracturingFog");
            }
            return Path.Combine(Path.GetTempPath(), "FracturingFog");
        }

        /// <summary>A file name nothing has yet: <c>Audio-20261226-153012.wav</c>, then <c>…-2.wav</c>.</summary>
        internal static string NewPath(string folder, DateTime at)
        {
            string stem = "Audio-" + at.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string path = Path.Combine(folder, stem + ".wav");
            for (int i = 2; File.Exists(path); i++)
                path = Path.Combine(folder, $"{stem}-{i.ToString(CultureInfo.InvariantCulture)}.wav");
            return path;
        }
    }
}
