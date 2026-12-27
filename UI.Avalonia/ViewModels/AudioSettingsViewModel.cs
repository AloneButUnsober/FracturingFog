// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Reactive;
using Avalonia.Data.Converters;
using FracturingFog.Audio;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>
/// The Fractured Waves form (was the Audio Settings dialog). Edits a working copy
/// of the caller's <see cref="AudioSettings"/>; <see cref="Result"/> is the
/// committed copy populated on OK. The live analyzer (band levels, flux graph,
/// BPM, level) ticks from a host-driven callback (host owns the meter timer to
/// avoid sucking an Avalonia dispatcher into the slideshow loop on shutdown).
/// <para>#2084 — when the live source is an <see cref="IBeatDetectorTuning"/>,
/// sensitivity and band weights apply to it as they are dragged so they can be
/// tuned by ear and eye; <see cref="RevertLiveTuning"/> puts the opening values
/// back when the form is cancelled.</para>
/// </summary>
public sealed class AudioSettingsViewModel : ViewModelBase, IClosableDialog
{
    private readonly AudioSettings _working;
    private readonly IBeatSource? _fixedSource;
    private readonly Func<IBeatSource?>? _sourceProvider;
    private readonly Func<bool>? _isCapturing;
    private readonly Action? _slideshowToggle;
    private readonly Func<bool>? _slideshowIsRunning;
    private readonly AudioBackendCapabilities _capabilities;
    private readonly IAudioRecordingControl? _recording;
    private IBeatDetectorTuning? _tuning;
    private float _origSensitivity;
    private float[]? _origWeights;
    private bool _applyLive;

    public static readonly string[] EqBandNames = { "Bass", "LowMid", "Mid", "HighMid", "High" };
    public string Band0Name => EqBandNames[0];
    public string Band1Name => EqBandNames[1];
    public string Band2Name => EqBandNames[2];
    public string Band3Name => EqBandNames[3];
    public string Band4Name => EqBandNames[4];

    public AudioSettingsViewModel(
        AudioSettings current,
        IBeatSource? liveSource,
        Action? slideshowToggle = null,
        Func<bool>? slideshowIsRunning = null,
        AudioBackendCapabilities capabilities =
            AudioBackendCapabilities.SystemLoopback |
            AudioBackendCapabilities.Microphone |
            AudioBackendCapabilities.FilePlayback |
            AudioBackendCapabilities.SynthPlayback |
            AudioBackendCapabilities.SynthSpeakers,
        IReadOnlyList<AudioBindingRowViewModel>? bindingRows = null,
        AudioRecipePickerViewModel? audioRecipes = null,
        Func<IBeatSource?>? liveSourceProvider = null,
        Func<bool>? isCapturing = null,
        IAudioRecordingControl? recording = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        BindingRows = bindingRows ?? Array.Empty<AudioBindingRowViewModel>();
        AudioRecipes = audioRecipes;
        _working = Clone(current);
        _fixedSource = liveSource;
        _sourceProvider = liveSourceProvider;
        _isCapturing = isCapturing;
        _slideshowToggle = slideshowToggle;
        _slideshowIsRunning = slideshowIsRunning;
        _capabilities = capabilities;
        _recording = recording;
        _addToExports = _working.Enabled;

        _source = _working.Source;
        _filePath = _working.FilePath ?? string.Empty;
        _sensitivityPercent = (int)Math.Round(Math.Clamp(_working.Sensitivity, 0f, 1f) * 100);
        _beatsPerTheme = _working.BeatsPerTheme;
        _beatsPerRegion = _working.BeatsPerRegion;
        _synthBpm = (int)Math.Round(_working.SynthBpm);
        _routeSynth = _working.RouteSynthThroughAnalyzer;
        _playSynth = _working.PlaySynthOutput;
        _fadeFracPercent = (int)Math.Clamp(Math.Round(_working.FadeBeatFraction * 100.0), 10, 200);

        int[] bw = new int[5] { 100, 100, 100, 100, 100 };
        if (_working.BandWeights != null)
            for (int i = 0; i < 5 && i < _working.BandWeights.Length; i++)
                bw[i] = Math.Clamp((int)Math.Round(_working.BandWeights[i] * 100f), 0, 200);
        _band0Percent = bw[0]; _band1Percent = bw[1]; _band2Percent = bw[2];
        _band3Percent = bw[3]; _band4Percent = bw[4];

        // #2084 — live tuning: remember the analyzer's own values for Cancel.
        ResolveTuning(LiveSource);

        Sources = new ObservableCollection<AudioSourceOption>
        {
            new(AudioSourceKind.SystemLoopback, "System Loopback (what's currently playing)",
                (_capabilities & AudioBackendCapabilities.SystemLoopback) != 0),
            new(AudioSourceKind.File, "Audio File (MP3/WAV/FLAC/OGG)",
                (_capabilities & AudioBackendCapabilities.FilePlayback) != 0),
            new(AudioSourceKind.Microphone, "Microphone",
                (_capabilities & AudioBackendCapabilities.Microphone) != 0),
            new(AudioSourceKind.FractalSynth, "Fractal Synth (closed-loop)",
                (_capabilities & AudioBackendCapabilities.SynthPlayback) != 0),
        };
        CapabilityBannerText = BuildCapabilityBanner(_capabilities);
        SourceCards = new[]
        {
            new AudioSourceCard(this, AudioSourceKind.SystemLoopback, "System audio", "What is playing now",
                (_capabilities & AudioBackendCapabilities.SystemLoopback) != 0),
            new AudioSourceCard(this, AudioSourceKind.File, "File", "MP3 / WAV / FLAC / OGG",
                (_capabilities & AudioBackendCapabilities.FilePlayback) != 0),
            new AudioSourceCard(this, AudioSourceKind.Microphone, "Microphone", "Default input",
                (_capabilities & AudioBackendCapabilities.Microphone) != 0),
            new AudioSourceCard(this, AudioSourceKind.FractalSynth, "Fractal synth", "Closed loop",
                (_capabilities & AudioBackendCapabilities.SynthPlayback) != 0),
        };

        OkCommand = ReactiveCommand.Create(() => { Commit(); CloseRequested?.Invoke(this, true); });
        CancelCommand = ReactiveCommand.Create(() => CloseRequested?.Invoke(this, false));
        BrowseFileCommand = ReactiveCommand.Create(() => BrowseFileRequested?.Invoke(this, EventArgs.Empty));
        ResetEqCommand = ReactiveCommand.Create(() =>
        {
            Band0Percent = 100; Band1Percent = 100; Band2Percent = 100;
            Band3Percent = 100; Band4Percent = 100;
        });
        ToggleSlideshowCommand = ReactiveCommand.Create(() =>
        {
            try { _slideshowToggle?.Invoke(); } catch { }
            RefreshSlideshowState();
        });

        RecordCommand = ReactiveCommand.Create(() =>
        {
            if (_recording == null) return;
            _recordError = null;
            if (_recording.IsRecording) _recording.Stop();
            else _recordError = _recording.Start();
            UpdateRecorder();
        });
        UseRecordingCommand = ReactiveCommand.Create(() =>
        {
            if (_recording?.Last?.Path is not { } path) return;
            FilePath = path;                     // before the source, so it is opened once
            AddToExports = true;
            Source = AudioSourceKind.File;
        });

        UpdateSourceFlags();
        RefreshSlideshowState();
        UpdateMeters();
        UpdateRecorder();
        _applyLive = true;
    }

    public AudioSettings Result { get; private set; } = new();

    /// <summary>#263 — audio→param modulation matrix rows for the current fractal
    /// type. Empty (matrix hidden) when the dialog is opened without a manager
    /// (e.g. nested from Slideshow Settings).</summary>
    public IReadOnlyList<AudioBindingRowViewModel> BindingRows { get; }

    /// <summary>True when the modulation matrix has any rows to show.</summary>
    public bool HasBindings => BindingRows.Count > 0;

    /// <summary>#1434 — audio recipe presets above the matrix (null when nested
    /// from Slideshow Settings).</summary>
    public AudioRecipePickerViewModel? AudioRecipes { get; }
    public bool HasAudioRecipes => HasBindings && AudioRecipes != null;   // even with no recipe yet: Save makes the first
    public bool ShowSlideshowToggle => _slideshowToggle != null && _slideshowIsRunning != null;

    public ObservableCollection<AudioSourceOption> Sources { get; }

    /// <summary>
    /// Banner shown above the source picker when the active backend lacks one
    /// or more capabilities. Empty when every source is supported. Settings
    /// still persist when the user picks an unavailable source — the running
    /// sweep just receives no beats.
    /// </summary>
    public string CapabilityBannerText { get; }
    public bool ShowCapabilityBanner => !string.IsNullOrEmpty(CapabilityBannerText);

    private static string BuildCapabilityBanner(AudioBackendCapabilities caps)
    {
        bool noLoopback = (caps & AudioBackendCapabilities.SystemLoopback) == 0;
        bool noMic = (caps & AudioBackendCapabilities.Microphone) == 0;
        if (noLoopback && noMic)
            return "System audio capture is not supported on this OS. File and Fractal Synth still work.";
        if (noLoopback)
            return "System loopback is not supported on this OS.";
        if (noMic)
            return "Microphone capture is not supported on this OS.";
        return string.Empty;
    }

    private int _band0Percent;
    public int Band0Percent { get => _band0Percent; set { this.RaiseAndSetIfChanged(ref _band0Percent, Math.Clamp(value, 0, 200)); this.RaisePropertyChanged(nameof(Band0Label)); BandsChanged(); } }
    public string Band0Label => $"{_band0Percent}%";

    private int _band1Percent;
    public int Band1Percent { get => _band1Percent; set { this.RaiseAndSetIfChanged(ref _band1Percent, Math.Clamp(value, 0, 200)); this.RaisePropertyChanged(nameof(Band1Label)); BandsChanged(); } }
    public string Band1Label => $"{_band1Percent}%";

    private int _band2Percent;
    public int Band2Percent { get => _band2Percent; set { this.RaiseAndSetIfChanged(ref _band2Percent, Math.Clamp(value, 0, 200)); this.RaisePropertyChanged(nameof(Band2Label)); BandsChanged(); } }
    public string Band2Label => $"{_band2Percent}%";

    private int _band3Percent;
    public int Band3Percent { get => _band3Percent; set { this.RaiseAndSetIfChanged(ref _band3Percent, Math.Clamp(value, 0, 200)); this.RaisePropertyChanged(nameof(Band3Label)); BandsChanged(); } }
    public string Band3Label => $"{_band3Percent}%";

    private int _band4Percent;
    public int Band4Percent { get => _band4Percent; set { this.RaiseAndSetIfChanged(ref _band4Percent, Math.Clamp(value, 0, 200)); this.RaisePropertyChanged(nameof(Band4Label)); BandsChanged(); } }
    public string Band4Label => $"{_band4Percent}%";

    /// <summary>#2084 — the band weights as 0..2 factors for the analyzer's drag
    /// handles (Bass, LowMid, Mid, HighMid, High). Setting it sets the percents.</summary>
    public IReadOnlyList<double> BandWeights
    {
        get => new[] { _band0Percent / 100.0, _band1Percent / 100.0, _band2Percent / 100.0, _band3Percent / 100.0, _band4Percent / 100.0 };
        set
        {
            if (value == null) return;
            int P(int i, int cur) => i < value.Count ? (int)Math.Round(value[i] * 100) : cur;
            _applyLive = false;
            try
            {
                Band0Percent = P(0, _band0Percent); Band1Percent = P(1, _band1Percent); Band2Percent = P(2, _band2Percent);
                Band3Percent = P(3, _band3Percent); Band4Percent = P(4, _band4Percent);
            }
            finally { _applyLive = true; }
            BandsChanged();
        }
    }

    private void BandsChanged()
    {
        this.RaisePropertyChanged(nameof(BandWeights));
        if (!_applyLive || _tuning == null) return;
        try
        {
            _tuning.SetBandWeights(new[]
            {
                _band0Percent / 100f, _band1Percent / 100f, _band2Percent / 100f, _band3Percent / 100f, _band4Percent / 100f,
            });
        }
        catch { }
    }

    /// <summary>#2084 — the source cards (System audio / File / Microphone / Fractal synth).</summary>
    public IReadOnlyList<AudioSourceCard> SourceCards { get; }

    private AudioSourceKind _source;
    public AudioSourceKind Source
    {
        get => _source;
        set
        {
            this.RaiseAndSetIfChanged(ref _source, value);
            UpdateSourceFlags();
            this.RaisePropertyChanged(nameof(SourceIndex));
            if (SourceCards != null) foreach (var c in SourceCards) c.RaiseSelected();
            RequestPreview();
        }
    }
    public int SourceIndex
    {
        get => (int)_source;
        set { Source = (AudioSourceKind)value; this.RaisePropertyChanged(); }
    }

    private string _filePath;
    public string FilePath
    {
        get => _filePath;
        set
        {
            if (!this.RaiseAndSetIfChangedReturnsChanged(ref _filePath, value)) return;
            // Listen to a new file only once the path names a real file (not per keystroke).
            if (_source == AudioSourceKind.File && !string.IsNullOrWhiteSpace(value) && System.IO.File.Exists(value))
                RequestPreview();
        }
    }

    /// <summary>#2084 — the form listens while it is open: raised when the picked
    /// source (or file) changes, with the capture settings to listen to now. The
    /// host restarts capture on them; on close it goes back to the saved settings.</summary>
    public event EventHandler<AudioSettings>? CapturePreviewRequested;

    private void RequestPreview()
    {
        if (!_applyLive) return;    // not while the constructor seeds the fields
        var preview = Clone(_working);
        preview.Source = _source;
        preview.FilePath = string.IsNullOrWhiteSpace(_filePath) ? null : _filePath;
        preview.Sensitivity = _sensitivityPercent / 100f;
        preview.BandWeights = new[]
        {
            _band0Percent / 100f, _band1Percent / 100f, _band2Percent / 100f, _band3Percent / 100f, _band4Percent / 100f,
        };
        preview.SynthBpm = _synthBpm;
        preview.RouteSynthThroughAnalyzer = _routeSynth;
        preview.PlaySynthOutput = _playSynth;
        try { CapturePreviewRequested?.Invoke(this, preview); } catch { }
    }

    private bool _addToExports;
    /// <summary>Put the File source's audio into videos exported from the app (#435).
    /// Stored as <see cref="AudioSettings.Enabled"/>, which nothing else reads.</summary>
    public bool AddToExports { get => _addToExports; set => this.RaiseAndSetIfChanged(ref _addToExports, value); }

    // ── #773 record the live audio ──
    private string? _recordError;

    /// <summary>The form can record (not when nested without a host recorder), and the
    /// source is one worth recording: a file already is one.</summary>
    public bool ShowRecorder => _recording != null && (_source != AudioSourceKind.File || _isRecording);

    private bool _isRecording;
    public bool IsRecording
    {
        get => _isRecording;
        private set
        {
            if (!this.RaiseAndSetIfChangedReturnsChanged(ref _isRecording, value)) return;
            this.RaisePropertyChanged(nameof(RecordButtonText));
            this.RaisePropertyChanged(nameof(ShowRecorder));
        }
    }
    public string RecordButtonText => _isRecording ? "■ Stop recording" : "● Record";

    private bool _canRecord;
    public bool CanRecord { get => _canRecord; private set => this.RaiseAndSetIfChanged(ref _canRecord, value); }

    private string _recordText = string.Empty;
    public string RecordText { get => _recordText; private set => this.RaiseAndSetIfChanged(ref _recordText, value); }

    private bool _hasRecording;
    /// <summary>A finished recording waits to be used as the File source.</summary>
    public bool HasRecording { get => _hasRecording; private set => this.RaiseAndSetIfChanged(ref _hasRecording, value); }

    public ReactiveCommand<Unit, Unit> RecordCommand { get; }
    public ReactiveCommand<Unit, Unit> UseRecordingCommand { get; }

    private void UpdateRecorder()
    {
        if (_recording == null) return;
        bool on = _recording.IsRecording;
        IsRecording = on;
        CanRecord = on || _recording.CanRecord;
        var last = _recording.Last;
        HasRecording = !on && last?.Path != null;
        RecordText = _recordError != null ? "Could not start recording: " + _recordError
            : on ? (_recording.Elapsed > TimeSpan.Zero
                ? $"Recording, {Clock(_recording.Elapsed)}. It goes on when this form closes."
                : "Waiting for the first sound…")
            : last != null ? DescribeRecording(last)
            : "Save the live audio to a WAV file, to drive and sound an export later.";
    }

    /// <summary>What became of a recording, in one line (also the host's status line).</summary>
    public static string DescribeRecording(AudioRecordingResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        string saved = r.Path != null ? $"Saved {Clock(r.Duration)} to {r.Path}" : "Nothing was heard, so no file was made.";
        return r.End switch
        {
            AudioRecordingEnd.SourceChanged => "The audio source changed, so the recording ended. " + saved,
            AudioRecordingEnd.SizeLimit => "The recording reached the largest file size and ended. " + saved,
            AudioRecordingEnd.Failed => $"The recording failed ({r.Error}). " + (r.Path != null ? saved : "No file was made."),
            _ => saved,
        };
    }

    private static string Clock(TimeSpan t)
        => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);

    private string _listenText = "Audio capture is off";
    /// <summary>Whether the analyzer is hearing anything, in words.</summary>
    public string ListenText { get => _listenText; private set => this.RaiseAndSetIfChanged(ref _listenText, value); }

    private bool _fileModeEnabled;
    public bool FileModeEnabled { get => _fileModeEnabled; private set => this.RaiseAndSetIfChanged(ref _fileModeEnabled, value); }

    private bool _synthControlsEnabled;
    public bool SynthControlsEnabled { get => _synthControlsEnabled; private set => this.RaiseAndSetIfChanged(ref _synthControlsEnabled, value); }

    private int _sensitivityPercent;
    public int SensitivityPercent
    {
        get => _sensitivityPercent;
        set
        {
            if (!this.RaiseAndSetIfChangedReturnsChanged(ref _sensitivityPercent, Math.Clamp(value, 0, 100))) return;
            this.RaisePropertyChanged(nameof(SensitivityLabel));
            this.RaisePropertyChanged(nameof(Sensitivity));
            if (_applyLive && _tuning != null)
                try { _tuning.Sensitivity = _sensitivityPercent / 100f; } catch { }
        }
    }
    public string SensitivityLabel => $"{_sensitivityPercent}%";

    /// <summary>#2084 — sensitivity 0..1 for the flux graph's draggable threshold.</summary>
    public double Sensitivity
    {
        get => _sensitivityPercent / 100.0;
        set => SensitivityPercent = (int)Math.Round(value * 100);
    }

    private int _beatsPerTheme;
    public int BeatsPerTheme { get => _beatsPerTheme; set => this.RaiseAndSetIfChanged(ref _beatsPerTheme, Math.Clamp(value, 1, 128)); }

    private int _beatsPerRegion;
    public int BeatsPerRegion { get => _beatsPerRegion; set => this.RaiseAndSetIfChanged(ref _beatsPerRegion, Math.Clamp(value, 1, 512)); }

    private int _synthBpm;
    public int SynthBpm { get => _synthBpm; set { if (this.RaiseAndSetIfChangedReturnsChanged(ref _synthBpm, Math.Clamp(value, 30, 240))) SynthChanged(); } }

    private bool _routeSynth;
    public bool RouteSynth { get => _routeSynth; set { if (this.RaiseAndSetIfChangedReturnsChanged(ref _routeSynth, value)) SynthChanged(); } }

    private bool _playSynth;
    public bool PlaySynth { get => _playSynth; set { if (this.RaiseAndSetIfChangedReturnsChanged(ref _playSynth, value)) SynthChanged(); } }

    /// <summary>#2402 — the synth can be heard here (Windows); elsewhere it only gives beats.</summary>
    public bool CanPlaySynth => (_capabilities & AudioBackendCapabilities.SynthSpeakers) != 0;

    /// <summary>#2402 — says so when the synth boxes leave the slideshow without beats.</summary>
    public string SynthHint
        => !_routeSynth ? "The analyzer does not hear the synth: it gives no beats. Tick the first box to follow it."
            : CanPlaySynth && !_playSynth ? "Silent, but it still gives beats."
            : !CanPlaySynth ? "Gives beats only: the synth cannot be heard on this system." : string.Empty;
    public bool HasSynthHint => SynthHint.Length > 0;

    // #2402 — the form listens while it is open, so the synth follows its own settings too.
    private void SynthChanged()
    {
        this.RaisePropertyChanged(nameof(SynthHint));
        this.RaisePropertyChanged(nameof(HasSynthHint));
        if (_source == AudioSourceKind.FractalSynth) RequestPreview();
    }

    private int _fadeFracPercent;
    public int FadeFracPercent
    {
        get => _fadeFracPercent;
        set
        {
            this.RaiseAndSetIfChanged(ref _fadeFracPercent, Math.Clamp(value, 10, 200));
            this.RaisePropertyChanged(nameof(FadeFracLabel));
        }
    }
    public string FadeFracLabel => $"{_fadeFracPercent / 100.0:F2}× beat";

    // ── Meter readouts (host calls Tick() periodically) ──
    private string _bpmText = "BPM: —";
    public string BpmText { get => _bpmText; private set => this.RaiseAndSetIfChanged(ref _bpmText, value); }
    private string _levelText = "Level: —";
    public string LevelText { get => _levelText; private set => this.RaiseAndSetIfChanged(ref _levelText, value); }

    // ── #2084 live analyzer ──
    private const int FluxFrames = 256;

    private string _bpmValue = "—";
    /// <summary>The large BPM readout ("—" with no live audio, "…" while detecting).</summary>
    public string BpmValue { get => _bpmValue; private set => this.RaiseAndSetIfChanged(ref _bpmValue, value); }

    private double? _level;
    /// <summary>Overall level (RMS) 0..1, null with no live audio.</summary>
    public double? Level { get => _level; private set => this.RaiseAndSetIfChanged(ref _level, value); }

    private IReadOnlyList<double> _bandLevels = new double[5];
    /// <summary>Live band levels 0..1 (Bass, LowMid, Mid, HighMid, High).</summary>
    public IReadOnlyList<double> BandLevels { get => _bandLevels; private set => this.RaiseAndSetIfChanged(ref _bandLevels, value); }

    private IReadOnlyList<double>? _flux;
    /// <summary>Recent weighted spectral flux, oldest first (null = no flux probe / no audio).</summary>
    public IReadOnlyList<double>? Flux { get => _flux; private set => this.RaiseAndSetIfChanged(ref _flux, value); }

    private IReadOnlyList<bool>? _fluxBeats;
    public IReadOnlyList<bool>? FluxBeats { get => _fluxBeats; private set => this.RaiseAndSetIfChanged(ref _fluxBeats, value); }

    private double _fluxMean;
    public double FluxMean { get => _fluxMean; private set => this.RaiseAndSetIfChanged(ref _fluxMean, value); }

    private double _fluxStd;
    public double FluxStd { get => _fluxStd; private set => this.RaiseAndSetIfChanged(ref _fluxStd, value); }

    /// <summary>The live source can show its flux (and take live tuning).</summary>
    public bool HasFluxProbe => _tuning != null;

    /// <summary>The live source now: the provider's (resolved every tick, so capture
    /// that starts while the form is open — e.g. a recipe turning a binding on —
    /// reaches the analyzer), else the one passed in.</summary>
    private IBeatSource? LiveSource
    {
        get
        {
            try { return _sourceProvider?.Invoke() ?? _fixedSource; }
            catch { return _fixedSource; }
        }
    }

    /// <summary>Adopt the first tunable source seen: remember its own sensitivity
    /// and weights for <see cref="RevertLiveTuning"/>. Edits made before it existed
    /// are not pushed (capture starts from the saved settings).</summary>
    private void ResolveTuning(IBeatSource? src)
    {
        if (_tuning != null || src is not IBeatDetectorTuning t) return;
        try
        {
            _origSensitivity = t.Sensitivity;
            _origWeights = t.GetBandWeights();
        }
        catch { return; }
        _tuning = t;
        this.RaisePropertyChanged(nameof(HasFluxProbe));
        this.RaisePropertyChanged(nameof(ShowFluxGraph));
    }

    private bool _isLive;
    /// <summary>Audio is coming in now.</summary>
    public bool IsLive
    {
        get => _isLive;
        private set { if (this.RaiseAndSetIfChangedReturnsChanged(ref _isLive, value)) this.RaisePropertyChanged(nameof(ShowFluxGraph)); }
    }

    /// <summary>The flux graph (with its draggable threshold) needs live flux
    /// statistics; otherwise the form shows a plain sensitivity slider.</summary>
    public bool ShowFluxGraph => HasFluxProbe && _isLive;

    /// <summary>#2084 — put the analyzer's opening sensitivity and band weights back
    /// (the host calls this when the form closes without OK).</summary>
    public void RevertLiveTuning()
    {
        if (_tuning == null) return;
        try
        {
            _tuning.Sensitivity = _origSensitivity;
            if (_origWeights != null) _tuning.SetBandWeights(_origWeights);
        }
        catch { }
    }

    // ── Slideshow toggle button state ──
    private string _slideshowButtonText = "▶ Start Slideshow";
    public string SlideshowButtonText { get => _slideshowButtonText; private set => this.RaiseAndSetIfChanged(ref _slideshowButtonText, value); }
    private bool _slideshowRunning;
    public bool SlideshowRunning { get => _slideshowRunning; private set => this.RaiseAndSetIfChanged(ref _slideshowRunning, value); }

    public ReactiveCommand<Unit, Unit> OkCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }
    public ReactiveCommand<Unit, Unit> BrowseFileCommand { get; }
    public ReactiveCommand<Unit, Unit> ResetEqCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleSlideshowCommand { get; }

    /// <summary>Host opens an OpenFile dialog and sets <see cref="FilePath"/> on success.</summary>
    public event EventHandler? BrowseFileRequested;

    /// <summary>Raised when Ok/Cancel commits the dialog. Bool = true on OK.</summary>
    public event EventHandler<bool>? CloseRequested;

    /// <summary>Host should call this every ~100ms to refresh the meters/slideshow state.</summary>
    public void Tick()
    {
        UpdateMeters();
        UpdateRecorder();
        RefreshSlideshowState();
    }

    private void UpdateSourceFlags()
    {
        FileModeEnabled = _source == AudioSourceKind.File;
        SynthControlsEnabled = _source == AudioSourceKind.FractalSynth;
        this.RaisePropertyChanged(nameof(ShowRecorder));
    }

    private void UpdateMeters()
    {
        var live = LiveSource;
        ResolveTuning(live);
        bool capturing;
        try { capturing = _isCapturing?.Invoke() ?? live is { IsActive: true }; }
        catch { capturing = false; }
        ListenText = capturing
            ? "Listening to " + SourceTitle(_source) + ". Play some music to see the analyzer move."
            : live == null ? "Audio capture is off." : "Audio capture is stopped.";
        if (live is null || !live.IsActive || !capturing)
        {
            BpmText = "BPM: —";
            LevelText = "Level: —";
            BpmValue = "—";
            Level = null;
            BandLevels = new double[5];
            Flux = null;
            FluxBeats = null;
            IsLive = false;
            return;
        }
        IsLive = true;
        double bpm = live.EstimatedBpm;
        BpmText = bpm > 0 ? $"BPM: {bpm:F1}" : "BPM: (detecting…)";
        BpmValue = bpm > 0 ? bpm.ToString("F1", CultureInfo.InvariantCulture) : "…";
        var e = live.CurrentEnergy;
        LevelText = $"Bass {Bar(e.Bass)}  Mid {Bar(e.Mid)}  High {Bar(e.High)}";
        Level = e.Rms;
        BandLevels = new double[] { e.Bass, e.LowMid, e.Mid, e.HighMid, e.High };

        if (_tuning != null)
        {
            var flux = new float[FluxFrames];
            var beats = new bool[FluxFrames];
            int n;
            float mean, std;
            try { n = _tuning.CopyFluxHistory(flux, beats, out mean, out std); }
            catch { n = 0; mean = std = 0f; }
            if (n > 1)
            {
                var f = new double[n];
                var b = new bool[n];
                for (int i = 0; i < n; i++) { f[i] = flux[i]; b[i] = beats[i]; }
                Flux = f;
                FluxBeats = b;
                FluxMean = mean;
                FluxStd = std;
            }
        }
    }

    public static string SourceTitle(AudioSourceKind k) => k switch
    {
        AudioSourceKind.SystemLoopback => "system audio",
        AudioSourceKind.File => "the file",
        AudioSourceKind.Microphone => "the microphone",
        AudioSourceKind.FractalSynth => "the fractal synth",
        _ => k.ToString(),
    };

    private void RefreshSlideshowState()
    {
        if (_slideshowIsRunning is null) return;
        bool running = _slideshowIsRunning();
        SlideshowRunning = running;
        SlideshowButtonText = running ? "■ Stop Slideshow" : "▶ Start Slideshow";
    }

    private static string Bar(float v)
    {
        int n = Math.Clamp((int)Math.Round(v * 8), 0, 8);
        return new string('█', n) + new string('░', 8 - n);
    }

    private void Commit()
    {
        _working.Enabled = _addToExports;
        _working.Source = _source;
        _working.FilePath = string.IsNullOrWhiteSpace(_filePath) ? null : _filePath;
        _working.Sensitivity = _sensitivityPercent / 100f;
        _working.BeatsPerTheme = _beatsPerTheme;
        _working.BeatsPerRegion = _beatsPerRegion;
        _working.RouteSynthThroughAnalyzer = _routeSynth;
        _working.PlaySynthOutput = _playSynth;
        _working.SynthBpm = _synthBpm;
        _working.BandWeights = new float[]
        {
            _band0Percent / 100f, _band1Percent / 100f, _band2Percent / 100f,
            _band3Percent / 100f, _band4Percent / 100f
        };
        _working.FadeBeatFraction = Math.Clamp(_fadeFracPercent / 100.0, 0.1, 2.0);
        Result = _working;
    }

    /// <summary>#2084 — one source card. Clicking selects the source; an
    /// unavailable one is dimmed but still selectable (settings persist).</summary>
    public sealed class AudioSourceCard : ReactiveObject
    {
        private readonly AudioSettingsViewModel _owner;

        public AudioSourceCard(AudioSettingsViewModel owner, AudioSourceKind kind, string title, string subtitle, bool isAvailable)
        {
            _owner = owner;
            Kind = kind;
            Title = title;
            Subtitle = isAvailable ? subtitle : "Not available here";
            IsAvailable = isAvailable;
            SelectCommand = ReactiveCommand.Create(() => { _owner.Source = Kind; });
        }

        public AudioSourceKind Kind { get; }
        public string Title { get; }
        public string Subtitle { get; }
        public bool IsAvailable { get; }
        public double Opacity => IsAvailable ? 1.0 : 0.45;
        public bool IsSelected => _owner.Source == Kind;
        public ReactiveCommand<Unit, Unit> SelectCommand { get; }

        internal void RaiseSelected() => this.RaisePropertyChanged(nameof(IsSelected));
    }

    /// <summary>
    /// Source option row for the picker ComboBox. <see cref="IsAvailable"/>
    /// drives a dim opacity (via <see cref="AvailabilityOpacity"/>) on the
    /// item so unsupported sources render greyed but stay selectable —
    /// settings still persist.
    /// </summary>
    public sealed record AudioSourceOption(AudioSourceKind Kind, string Label, bool IsAvailable)
    {
        public string DisplayLabel => IsAvailable ? Label : Label + "  (unavailable)";
    }

    /// <summary>Bool → opacity converter used by AudioSettingsView's source ItemTemplate.</summary>
    public static readonly IValueConverter AvailabilityOpacity =
        new FuncValueConverter<bool, double>(b => b ? 1.0 : 0.45);

    private static AudioSettings Clone(AudioSettings s) => new()
    {
        Enabled = s.Enabled,
        Source = s.Source,
        FilePath = s.FilePath,
        Sensitivity = s.Sensitivity,
        BeatsPerTheme = s.BeatsPerTheme,
        BeatsPerRegion = s.BeatsPerRegion,
        RouteSynthThroughAnalyzer = s.RouteSynthThroughAnalyzer,
        PlaySynthOutput = s.PlaySynthOutput,
        SynthBpm = s.SynthBpm,
        BandWeights = s.BandWeights != null
            ? (float[])s.BandWeights.Clone()
            : new[] { 1f, 1f, 1f, 1f, 1f },
        FadeBeatFraction = s.FadeBeatFraction
    };
}
