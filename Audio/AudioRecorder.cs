// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Diagnostics;
using System.IO;

namespace FracturingFog.Audio
{
    /// <summary>
    /// #773 — writes the blocks of one live capture to a WAVE file, so the music of a
    /// realtime session can drive a frame-accurate offline render afterwards (a live
    /// stream cannot: it has no "sample at time t" to ask for).
    /// <para>The file is created when the first block arrives, so it starts with the
    /// first sound and nothing is left behind when none came. Windows' loopback capture
    /// hands over no blocks at all while nothing plays; with <c>fillGaps</c> such a pause
    /// is written as silence of the same length, else everything after it would come too
    /// early.</para>
    /// <para><see cref="Write"/> runs on the capture thread, the rest on any thread.</para>
    /// </summary>
    internal sealed class AudioRecorder
    {
        /// <summary>A pause shorter than this is the normal jitter of block delivery.</summary>
        internal static readonly TimeSpan GapThreshold = TimeSpan.FromSeconds(0.25);

        private readonly object _lock = new();
        private readonly string _path;
        private readonly bool _fillGaps;
        private readonly long _maxBytes;
        private readonly Func<TimeSpan> _clock;
        private WavWriter? _wav;
        private TimeSpan _first, _last;
        private AudioRecordingResult? _result;

        /// <summary>Raised once, outside the lock, by whichever call ended the recording.</summary>
        public event Action<AudioRecordingResult>? Finished;

        public AudioRecorder(string path, bool fillGaps, long maxDataBytes = WavWriter.DefaultMaxDataBytes, Func<TimeSpan>? clock = null)
        {
            _path = path;
            _fillGaps = fillGaps;
            _maxBytes = maxDataBytes;
            if (clock == null) { var sw = Stopwatch.StartNew(); clock = () => sw.Elapsed; }
            _clock = clock;
        }

        public TimeSpan Elapsed { get { lock (_lock) return _result?.Duration ?? _wav?.Duration ?? TimeSpan.Zero; } }

        public bool IsActive { get { lock (_lock) return _result == null; } }

        public void Write(ReadOnlySpan<float> samples, AudioFormat format)
        {
            if (samples.Length == 0 || !format.IsValid) return;
            AudioRecordingResult? done = null;
            lock (_lock)
            {
                if (_result != null) return;
                try
                {
                    var now = _clock();
                    int frames = samples.Length / format.Channels;
                    if (_wav == null)
                    {
                        string? dir = Path.GetDirectoryName(_path);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        _wav = new WavWriter(_path, format.SampleRate, format.Channels, _maxBytes);
                        // The block was heard over the time before it arrived.
                        _first = now - TimeSpan.FromSeconds((double)frames / format.SampleRate);
                    }
                    else if (_wav.SampleRate != format.SampleRate || _wav.Channels != format.Channels)
                        done = FinishCore(AudioRecordingEnd.SourceChanged, null);
                    else if (_fillGaps && now - _last > GapThreshold)
                    {
                        // Up to where the clock says the file should be, not by the time since
                        // the last block: blocks are polled, so each such time is up to one
                        // poll too short, and that would add up over many pauses.
                        long fill = (long)((now - _first).TotalSeconds * format.SampleRate) - _wav.Frames - frames;
                        if (fill > 0 && !_wav.WriteSilence(fill)) done = FinishCore(AudioRecordingEnd.SizeLimit, null);
                    }
                    _last = now;
                    if (done == null && !_wav.Write(samples)) done = FinishCore(AudioRecordingEnd.SizeLimit, null);
                }
                catch (Exception ex) { done = FinishCore(AudioRecordingEnd.Failed, ex.Message); }
            }
            if (done != null) Finished?.Invoke(done);
        }

        /// <summary>End the recording (a second call does nothing).</summary>
        public void Finish(AudioRecordingEnd why, string? error = null)
        {
            AudioRecordingResult? done;
            lock (_lock)
            {
                if (_result != null) return;
                done = FinishCore(why, error);
            }
            Finished?.Invoke(done);
        }

        private AudioRecordingResult FinishCore(AudioRecordingEnd why, string? error)
        {
            var length = _wav?.Duration ?? TimeSpan.Zero;
            string? path = _wav != null ? _path : null;
            try { _wav?.Dispose(); }
            catch (Exception ex) { why = AudioRecordingEnd.Failed; error ??= ex.Message; }
            _wav = null;
            return _result = new AudioRecordingResult(path, length, why, error);
        }
    }
}
