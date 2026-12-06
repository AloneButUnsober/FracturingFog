// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Globalization;
using FracturingFog.Audio;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>
/// #2084 — the one editor for an <see cref="AudioModulationBinding"/>, shared by
/// the Fractured Waves form (Audio Settings), Params ▸ Audio and the Scene
/// editor's audio tracks (resolves #862: the three hand-built copies differed and
/// were too small). Edits the binding in place, so a live animator picks changes
/// up on its next tick. <see cref="Push"/> feeds it live frames for the card's
/// signal sparkline and current-value readout; that preview never writes to the
/// binding.
/// </summary>
public sealed class AudioBindingEditorViewModel : ViewModelBase
{
    /// <summary>Samples kept for the sparkline (~3 s at the 20 Hz live feed).</summary>
    public const int HistoryLength = 64;

    private readonly AudioModulationBinding _binding;
    private readonly Action? _onChanged;
    private readonly Func<AudioBindingMode, (double Min, double Max)>? _defaultRange;
    private readonly Func<bool>? _getEnabled;
    private readonly Action<bool>? _setEnabled;
    private readonly double[] _history = new double[HistoryLength];
    private int _historyCount;
    private double _drive;
    private bool _primed;
    private DateTime _lastPush;

    public static IReadOnlyList<AudioSignalKind> Signals { get; } = Enum.GetValues<AudioSignalKind>();
    public static IReadOnlyList<AudioResponseCurve> Curves { get; } = Enum.GetValues<AudioResponseCurve>();
    public static IReadOnlyList<AudioBindingMode> Modes { get; } = Enum.GetValues<AudioBindingMode>();
    public static IReadOnlyList<AudioRateEdge> Edges { get; } = Enum.GetValues<AudioRateEdge>();

    /// <param name="binding">The binding edited in place.</param>
    /// <param name="title">Card title (the parameter or target name).</param>
    /// <param name="onChanged">Called after every edit (e.g. mark a scene dirty).</param>
    /// <param name="defaultRange">Per-mode default range; switching mode re-seeds an
    /// untouched range from it. Null = the range is left alone.</param>
    /// <param name="supportsRate">False where the consumer evaluates the binding
    /// statelessly (scene tracks): Mode / Edge / Attack / Release are hidden.</param>
    /// <param name="getEnabled">With <paramref name="setEnabled"/>: the card shows an
    /// on/off box (the Params matrix). Null = no box (scene tracks are always on).</param>
    public AudioBindingEditorViewModel(
        AudioModulationBinding binding,
        string title,
        Action? onChanged = null,
        Func<AudioBindingMode, (double Min, double Max)>? defaultRange = null,
        bool supportsRate = true,
        Func<bool>? getEnabled = null,
        Action<bool>? setEnabled = null,
        string? notes = null)
    {
        _binding = binding ?? throw new ArgumentNullException(nameof(binding));
        _title = title ?? string.Empty;
        _onChanged = onChanged;
        _defaultRange = defaultRange;
        _getEnabled = getEnabled;
        _setEnabled = setEnabled;
        SupportsRate = supportsRate;
        Notes = notes;
    }

    /// <summary>The binding being edited (shared instance).</summary>
    public AudioModulationBinding Binding => _binding;

    private string _title;
    public string Title { get => _title; set => this.RaiseAndSetIfChanged(ref _title, value ?? string.Empty); }

    public string? Notes { get; }
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);

    public bool SupportsRate { get; }
    public bool HasToggle => _getEnabled != null && _setEnabled != null;

    /// <summary>On/off for this binding (only with a toggle). Turning it on opens the editor.</summary>
    public bool Enabled
    {
        get => _getEnabled?.Invoke() ?? true;
        set
        {
            if (_setEnabled == null || Enabled == value) return;
            _setEnabled(value);
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(IsEditable));
            if (value) IsExpanded = true;
        }
    }

    /// <summary>Whether the fields take input (an off binding is shown greyed).</summary>
    public bool IsEditable => !HasToggle || Enabled;

    private bool _isExpanded;
    /// <summary>The editor under the card is open.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set { if (this.RaiseAndSetIfChangedReturnsChanged(ref _isExpanded, value)) this.RaisePropertyChanged(nameof(ExpandGlyph)); }
    }
    public string ExpandGlyph => _isExpanded ? "▾" : "▸";

    public AudioSignalKind Source
    {
        get => _binding.Source;
        set { if (_binding.Source == value) return; _binding.Source = value; ClearHistory(); OnFieldEdited(); }
    }

    public AudioResponseCurve Curve
    {
        get => _binding.Curve;
        set { if (_binding.Curve == value) return; _binding.Curve = value; OnFieldEdited(); }
    }

    public bool Invert
    {
        get => _binding.Invert;
        set { if (_binding.Invert == value) return; _binding.Invert = value; OnFieldEdited(); }
    }

    public double Gain
    {
        get => _binding.Gain;
        set { if (_binding.Gain == value) return; _binding.Gain = value; OnFieldEdited(); }
    }

    /// <summary>Idle offset of the drive (not edited here; shown in the curve thumbnail).</summary>
    public double Bias => _binding.Bias;

    public double OutMin
    {
        get => _binding.OutMin;
        set { if (_binding.OutMin == value) return; _binding.OutMin = value; OnFieldEdited(); }
    }

    public double OutMax
    {
        get => _binding.OutMax;
        set { if (_binding.OutMax == value) return; _binding.OutMax = value; OnFieldEdited(); }
    }

    /// <summary>#1431 — Position (the music picks the value) or Rate (a speed
    /// integrated onto the value). Switching re-seeds an untouched range to the new
    /// mode's default (when a default-range rule was given).</summary>
    public AudioBindingMode Mode
    {
        get => _binding.Mode;
        set
        {
            if (_binding.Mode == value) return;
            if (_defaultRange != null)
            {
                var (oldMin, oldMax) = _defaultRange(_binding.Mode);
                if (_binding.OutMin == oldMin && _binding.OutMax == oldMax)
                {
                    var (min, max) = _defaultRange(value);
                    _binding.OutMin = min;
                    _binding.OutMax = max;
                }
            }
            _binding.Mode = value;
            OnFieldEdited();
        }
    }

    public bool IsRate => _binding.Mode == AudioBindingMode.Rate;
    public string MinLabel => IsRate ? "Min/s" : "Min";
    public string MaxLabel => IsRate ? "Max/s" : "Max";

    /// <summary>#1436 — Rate mode: Clamp / Wrap / PingPong at the ends of the range.</summary>
    public AudioRateEdge Edge
    {
        get => _binding.Edge;
        set { if (_binding.Edge == value) return; _binding.Edge = value; OnFieldEdited(); }
    }

    public double AttackSeconds
    {
        get => _binding.AttackSeconds;
        set { value = Math.Max(0.0, value); if (_binding.AttackSeconds == value) return; _binding.AttackSeconds = value; OnFieldEdited(); }
    }

    public double ReleaseSeconds
    {
        get => _binding.ReleaseSeconds;
        set { value = Math.Max(0.0, value); if (_binding.ReleaseSeconds == value) return; _binding.ReleaseSeconds = value; OnFieldEdited(); }
    }

    /// <summary>One-line summary for the collapsed card.</summary>
    public string Summary
    {
        get
        {
            var c = CultureInfo.InvariantCulture;
            string range = $"{Fmt(_binding.OutMin)} … {Fmt(_binding.OutMax)}{(IsRate ? " /s" : string.Empty)}";
            string s = $"{_binding.Source} · {_binding.Curve}{(_binding.Invert ? " · inverted" : string.Empty)} · {range}";
            if (Math.Abs(_binding.Gain - 1.0) > 1e-9) s += " · gain " + _binding.Gain.ToString("0.##", c);
            if (IsRate) s += " · " + _binding.Edge;
            return s;
        }
    }

    // ── Live preview ──────────────────────────────────────────────────────────

    private IReadOnlyList<double> _signalHistory = Array.Empty<double>();
    /// <summary>The raw source signal, oldest first (0..1), for the sparkline.</summary>
    public IReadOnlyList<double> SignalHistory { get => _signalHistory; private set => this.RaiseAndSetIfChanged(ref _signalHistory, value); }

    private double? _currentDrive;
    /// <summary>The smoothed drive 0..1 (null while no live audio).</summary>
    public double? CurrentDrive { get => _currentDrive; private set => this.RaiseAndSetIfChanged(ref _currentDrive, value); }

    private double? _currentSignal;
    /// <summary>The raw source signal 0..1 now (null while no live audio) — the curve thumbnail's marker.</summary>
    public double? CurrentSignal { get => _currentSignal; private set => this.RaiseAndSetIfChanged(ref _currentSignal, value); }

    private double? _currentOutput;
    /// <summary>The value (Position) or speed per second (Rate) the binding asks for now.</summary>
    public double? CurrentOutput { get => _currentOutput; private set => this.RaiseAndSetIfChanged(ref _currentOutput, value); }

    private string _valueText = "no live audio";
    public string ValueText { get => _valueText; private set => this.RaiseAndSetIfChanged(ref _valueText, value); }

    /// <summary>
    /// Feed one live frame: append the source signal to the sparkline and update
    /// the drive (smoothed with the binding's attack / release, like
    /// <c>AudioModulatorAnimator</c>) and the output it maps to. An inactive
    /// frame blanks the readout. <paramref name="dtSeconds"/> null = wall-clock
    /// time since the previous push.
    /// </summary>
    public void Push(in AudioModulationFrame frame, double? dtSeconds = null)
    {
        if (!frame.IsActive)
        {
            _primed = false;
            CurrentDrive = null;
            CurrentSignal = null;
            CurrentOutput = null;
            ValueText = "no live audio";
            return;
        }
        var now = DateTime.UtcNow;
        double dt = dtSeconds ?? (_lastPush == default ? 0.0 : (now - _lastPush).TotalSeconds);
        _lastPush = now;

        double signal = Math.Clamp(frame.Signal(_binding.Source), 0f, 1f);
        if (_historyCount < HistoryLength) _history[_historyCount++] = signal;
        else
        {
            Array.Copy(_history, 1, _history, 0, HistoryLength - 1);
            _history[HistoryLength - 1] = signal;
        }
        var copy = new double[_historyCount];
        Array.Copy(_history, copy, _historyCount);
        SignalHistory = copy;

        double target = _binding.DriveOf(signal);
        if (!_primed) { _primed = true; _drive = target; }
        else
        {
            double tau = target > _drive ? _binding.AttackSeconds : _binding.ReleaseSeconds;
            _drive = tau <= 0 || dt <= 0 ? target : _drive + (target - _drive) * (1.0 - Math.Exp(-dt / tau));
        }
        CurrentSignal = signal;
        CurrentDrive = _drive;
        double output = _binding.Map(_drive);
        CurrentOutput = output;
        ValueText = IsRate ? $"{Fmt(output)} /s" : Fmt(output);
    }

    private void ClearHistory()
    {
        _historyCount = 0;
        _primed = false;
        SignalHistory = Array.Empty<double>();
    }

    /// <summary>Re-read every field after the binding changed underneath (a recipe applied or undone).</summary>
    public void Refresh()
    {
        foreach (var n in new[]
                 {
                     nameof(Source), nameof(Curve), nameof(Invert), nameof(Gain), nameof(OutMin), nameof(OutMax),
                     nameof(Mode), nameof(IsRate), nameof(MinLabel), nameof(MaxLabel), nameof(Edge),
                     nameof(AttackSeconds), nameof(ReleaseSeconds), nameof(Bias), nameof(Summary), nameof(Enabled), nameof(IsEditable),
                 })
            this.RaisePropertyChanged(n);
    }

    private void OnFieldEdited()
    {
        Refresh();
        _onChanged?.Invoke();
    }

    internal static string Fmt(double v)
    {
        var c = CultureInfo.InvariantCulture;
        double a = Math.Abs(v);
        if (a != 0 && (a >= 1e5 || a < 1e-3)) return v.ToString("0.##E+0", c);
        return v.ToString(a >= 100 ? "0.#" : "0.###", c);
    }
}
