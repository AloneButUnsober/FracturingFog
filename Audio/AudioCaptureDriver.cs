// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

namespace FracturingFog.Audio
{
    /// <summary>
    /// Backend-neutral driver that owns the active <see cref="IAudioCaptureBackend"/>,
    /// pipes captured float samples into a <see cref="BeatAnalyzer"/>, and exposes
    /// the analyzer as an <see cref="IBeatSource"/> to slideshow / video consumers.
    ///
    /// Phase X.B / Slice B.1: scaffolded alongside the legacy <see cref="AudioEngine"/>;
    /// the bootstrap continues to construct AudioEngine until B.2 lands the
    /// Windows NAudio backend and B.4 flips selection.
    ///
    /// Threading: Start/Stop/Reconfigure called from the UI thread.
    /// DataAvailable / Failed / EndOfStream fire on backend threads; the driver
    /// forwards into the analyzer (which is internally lock-guarded) and raises
    /// <see cref="Stopped"/> on the same thread.
    /// </summary>
    public sealed class AudioCaptureDriver : IDisposable
    {
        private readonly object _lock = new();
        private readonly IAudioCaptureBackend? _backend;
        private readonly BeatAnalyzer _analyzer;
        private readonly AudioModulationSource _modulation;
        private AudioSettings _settings;
        private bool _disposed;
        // #773 — the running recording. The capture thread reads it without _lock:
        // Stop holds _lock while the backend waits for that thread to end.
        private volatile AudioRecorder? _recorder;

        public IBeatSource BeatSource => _analyzer;

        /// <summary>Derived modulation signals (bands / RMS / beat envelopes /
        /// tempo phase) over <see cref="BeatSource"/>, for the audio-reactive
        /// expansion consumers (#259). Shares the driver's analyzer lifetime.</summary>
        public IAudioModulationSource ModulationSource => _modulation;
        public AudioSettings Settings => _settings;
        public bool IsRunning { get; private set; }

        /// <summary>
        /// Backend capability set, or <see cref="AudioBackendCapabilities.None"/>
        /// when running headless (no backend). UI layers grey-out sources missing
        /// from this flag set.
        /// </summary>
        public AudioBackendCapabilities Capabilities
            => _backend?.Capabilities ?? AudioBackendCapabilities.None;

        /// <summary>#2402 — the synth behind <see cref="AudioSourceKind.FractalSynth"/>. The
        /// host sets it once; every start with that source attaches it to the backend.</summary>
        public FractalSynth? Synth { get; set; }

        private void StartBackend()
        {
            EnsureCapability(_settings.Source);
            if (_settings.Source == AudioSourceKind.FractalSynth && Synth is { } synth
                && _backend is IFractalSynthPlayer player)
            {
                synth.SetBpm(_settings.SynthBpm);
                player.AttachSynthSource(synth, _settings.PlaySynthOutput);
            }
            _backend!.Start(_settings.Source, AudioFormat.Default, _settings.FilePath);
        }

        /// <summary>Raised when the engine stops on its own (EndOfStream or Failed).</summary>
        public event EventHandler? Stopped;

        /// <summary>Raised when the backend reports a non-recoverable error.</summary>
        public event EventHandler<Exception>? Failed;

        // ── #773: record the live audio to a file ──

        public bool IsRecording => _recorder != null;

        /// <summary>Length of the running recording (zero when there is none).</summary>
        public TimeSpan RecordedTime => _recorder?.Elapsed ?? TimeSpan.Zero;

        /// <summary>The last recording that ended, or null.</summary>
        public AudioRecordingResult? LastRecording { get; private set; }

        /// <summary>A recording ended. Raised on whichever thread ended it.</summary>
        public event EventHandler<AudioRecordingResult>? RecordingFinished;

        /// <summary>
        /// Write what is captured from now on to a new WAVE file at <paramref name="path"/>,
        /// until <see cref="StopRecording"/>, the end of capture or a change of source.
        /// Throws <see cref="InvalidOperationException"/> when there is no live audio to record.
        /// </summary>
        public void StartRecording(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            lock (_lock)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(AudioCaptureDriver));
                if (_recorder != null) throw new InvalidOperationException("A recording is already running.");
                if (!IsRunning) throw new InvalidOperationException("Audio capture is not running.");
                if (_settings.Source == AudioSourceKind.File)
                    throw new InvalidOperationException("The source is already a file; there is nothing to record.");
                var rec = new AudioRecorder(path, fillGaps: _settings.Source == AudioSourceKind.SystemLoopback);
                rec.Finished += r =>
                {
                    LastRecording = r;
                    _recorder = null;
                    RecordingFinished?.Invoke(this, r);
                };
                _recorder = rec;
            }
        }

        public void StopRecording() => _recorder?.Finish(AudioRecordingEnd.Stopped);

        public AudioCaptureDriver(IAudioCaptureBackend? backend, AudioSettings? settings = null)
        {
            _backend = backend;
            _settings = settings ?? new AudioSettings();
            _analyzer = new BeatAnalyzer(sampleRate: 44100, channels: 2);
            _analyzer.Sensitivity = _settings.Sensitivity;
            if (_settings.BandWeights != null)
                _analyzer.SetBandWeights(_settings.BandWeights);
            _modulation = new AudioModulationSource(_analyzer);

            if (_backend != null)
            {
                _backend.DataAvailable += OnBackendData;
                _backend.EndOfStream += OnBackendEndOfStream;
                _backend.Failed += OnBackendFailed;
            }
        }

        public void Start()
        {
            lock (_lock)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(AudioCaptureDriver));
                if (IsRunning) return;
                if (_backend == null) return; // no platform support — pure analyzer-pull mode
                StartBackend();
                IsRunning = true;
            }
        }

        public void Stop()
        {
            bool fire = false;
            lock (_lock)
            {
                if (!IsRunning) return;
                try { _backend?.Stop(); } catch { }
                IsRunning = false;
                fire = true;
            }
            StopRecording();
            if (fire) Stopped?.Invoke(this, EventArgs.Empty);
        }

        public void Reconfigure(AudioSettings newSettings)
        {
            // #773 — one recording holds one source; a change of sensitivity or band
            // weights only restarts the capture, and the recording goes on.
            if (newSettings.Source != _settings.Source) _recorder?.Finish(AudioRecordingEnd.SourceChanged);
            lock (_lock)
            {
                bool wasRunning = IsRunning;
                if (wasRunning) try { _backend?.Stop(); } catch { }
                _settings = newSettings;
                _analyzer.Sensitivity = newSettings.Sensitivity;
                if (newSettings.BandWeights != null)
                    _analyzer.SetBandWeights(newSettings.BandWeights);
                if (wasRunning && _backend != null)
                {
                    StartBackend();
                }
                else if (!wasRunning)
                {
                    // remain stopped
                }
                else
                {
                    IsRunning = false;
                }
            }
        }

        /// <summary>
        /// Push externally generated PCM samples (e.g. from FractalSynth in closed-loop
        /// mode) directly into the analyzer. Interleaved float32 [-1, 1]. Safe to call
        /// whether or not <see cref="IsRunning"/> is true.
        /// </summary>
        public void PushExternalSamples(ReadOnlySpan<float> samples, int channels, int sampleRate)
        {
            _analyzer.EnsureFormat(sampleRate, channels);
            _analyzer.ProcessSamples(samples);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { Stop(); } catch { }
            if (_backend != null)
            {
                _backend.DataAvailable -= OnBackendData;
                _backend.EndOfStream -= OnBackendEndOfStream;
                _backend.Failed -= OnBackendFailed;
                try { _backend.Dispose(); } catch { }
            }
        }

        private void EnsureCapability(AudioSourceKind source)
        {
            var need = source switch
            {
                AudioSourceKind.SystemLoopback => AudioBackendCapabilities.SystemLoopback,
                AudioSourceKind.Microphone => AudioBackendCapabilities.Microphone,
                AudioSourceKind.File => AudioBackendCapabilities.FilePlayback,
                AudioSourceKind.FractalSynth => AudioBackendCapabilities.SynthPlayback,
                _ => AudioBackendCapabilities.None,
            };
            if ((Capabilities & need) == 0)
                throw new NotSupportedException(
                    $"Audio backend lacks capability '{need}' required for source '{source}'.");
        }

        private void OnBackendData(ReadOnlyMemory<float> samples, AudioFormat format)
        {
            if (!format.IsValid) return;
            _recorder?.Write(samples.Span, format);
            _analyzer.EnsureFormat(format.SampleRate, format.Channels);
            var settings = _settings;
            if (settings.Source == AudioSourceKind.FractalSynth && !settings.RouteSynthThroughAnalyzer)
            {
                // #2402 — heard and recorded, but not analysed: the analyzer gets silence, so
                // its levels fall to zero instead of freezing.
                _analyzer.ProcessSamples(new float[samples.Length]);
                return;
            }
            _analyzer.ProcessSamples(samples.Span);
        }

        private void OnBackendEndOfStream()
        {
            bool fire = false;
            lock (_lock)
            {
                if (!IsRunning) return;
                IsRunning = false;
                fire = true;
            }
            StopRecording();
            if (fire) Stopped?.Invoke(this, EventArgs.Empty);
        }

        private void OnBackendFailed(Exception ex)
        {
            bool fire = false;
            lock (_lock)
            {
                if (IsRunning)
                {
                    IsRunning = false;
                    fire = true;
                }
            }
            _recorder?.Finish(AudioRecordingEnd.Failed, ex.Message);
            Failed?.Invoke(this, ex);
            if (fire) Stopped?.Invoke(this, EventArgs.Empty);
        }
    }
}
