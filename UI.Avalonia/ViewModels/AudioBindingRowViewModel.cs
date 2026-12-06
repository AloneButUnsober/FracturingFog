// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Audio;
using FracturingFog.UI.Avalonia.ViewModels.Animation;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>
/// #263 / Audio-Reactive Phase 4 — one row of the audio→param modulation matrix
/// (Fractured Waves form, Params ▸ Audio). Edits the shared
/// <see cref="AudioModulationBinding"/> the manager holds, so gain / curve / range /
/// signal changes take effect live without a rebuild (the animator re-reads the
/// binding each tick); only <see cref="Enabled"/> toggles the bus registration.
/// #2084 — the fields live on <see cref="Editor"/>, the one binding editor shared
/// with the Scene audio tracks; the properties here forward to it.
/// </summary>
public sealed class AudioBindingRowViewModel : ViewModelBase
{
    private readonly AudioModulationManager _mgr;
    private readonly AudioModulationBinding _binding;
    private readonly AnimatableParamDescriptor _descriptor;

    public static IReadOnlyList<AudioSignalKind> Signals => AudioBindingEditorViewModel.Signals;
    public static IReadOnlyList<AudioResponseCurve> Curves => AudioBindingEditorViewModel.Curves;
    public static IReadOnlyList<AudioRateEdge> Edges => AudioBindingEditorViewModel.Edges;
    public static IReadOnlyList<AudioBindingMode> Modes => AudioBindingEditorViewModel.Modes;

    private static readonly HashSet<string> ForwardedFields = new(StringComparer.Ordinal)
    {
        nameof(Source), nameof(Curve), nameof(Invert), nameof(Gain), nameof(OutMin), nameof(OutMax),
        nameof(Mode), nameof(IsRate), nameof(Edge), nameof(AttackSeconds), nameof(ReleaseSeconds),
    };

    public AudioBindingRowViewModel(AnimatableParamDescriptor descriptor, AudioModulationManager mgr)
    {
        _mgr = mgr ?? throw new ArgumentNullException(nameof(mgr));
        ArgumentNullException.ThrowIfNull(descriptor);
        _descriptor = descriptor;
        ParamName = descriptor.ParamName;
        Notes = descriptor.Notes;
        _binding = mgr.GetOrCreateBinding(descriptor);
        _enabled = mgr.IsEnabled(descriptor.ParamName);
        Editor = new AudioBindingEditorViewModel(_binding, ParamName,
            onChanged: null,
            defaultRange: DefaultRange,
            supportsRate: true,
            getEnabled: () => _enabled,
            setEnabled: v => Enabled = v,
            notes: Notes);
        // Forward the binding fields (not the live preview, which ticks at 20 Hz).
        Editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not { } n || !ForwardedFields.Contains(n)) return;
            this.RaisePropertyChanged(n);
            if (n == nameof(IsRate))
            {
                this.RaisePropertyChanged(nameof(MinLabel));
                this.RaisePropertyChanged(nameof(MaxLabel));
            }
        };
    }

    /// <summary>#2084 — the shared binding editor (card + fields + live preview).</summary>
    public AudioBindingEditorViewModel Editor { get; }

    public string ParamName { get; }
    public string? Notes { get; }
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);

    /// <summary>The descriptor's range (the Position default).</summary>
    public double RangeMin => _descriptor.Min;
    public double RangeMax => _descriptor.Max;

    private bool _enabled;
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (this.RaiseAndSetIfChangedReturnsChanged(ref _enabled, value))
            {
                _mgr.SetEnabled(ParamName, value);
                Editor.Refresh();
                if (value) Editor.IsExpanded = true;
            }
        }
    }

    public AudioSignalKind Source { get => Editor.Source; set => Editor.Source = value; }
    public AudioResponseCurve Curve { get => Editor.Curve; set => Editor.Curve = value; }
    public bool Invert { get => Editor.Invert; set => Editor.Invert = value; }
    public double Gain { get => Editor.Gain; set => Editor.Gain = value; }
    public double OutMin { get => Editor.OutMin; set => Editor.OutMin = value; }
    public double OutMax { get => Editor.OutMax; set => Editor.OutMax = value; }

    /// <summary>#1431 — Position (the music picks the value) or Rate (the music
    /// picks a speed that is integrated onto the value). Switching re-seeds an
    /// untouched range to the new mode's default: the param's range for
    /// Position, 0 .. a tenth of the range per second for Rate.</summary>
    public AudioBindingMode Mode { get => Editor.Mode; set => Editor.Mode = value; }

    private (double Min, double Max) DefaultRange(AudioBindingMode mode)
        => mode == AudioBindingMode.Rate
            ? (0.0, (_descriptor.Max - _descriptor.Min) / 10.0)
            : (_descriptor.Min, _descriptor.Max);

    public bool IsRate => Editor.IsRate;
    public string MinLabel => Editor.MinLabel + ":";
    public string MaxLabel => Editor.MaxLabel + ":";

    /// <summary>#1436 — Rate mode: stop (Clamp), jump round (Wrap) or turn
    /// back (PingPong) at the ends of the param's range.</summary>
    public AudioRateEdge Edge { get => Editor.Edge; set => Editor.Edge = value; }

    /// <summary>#1431 — seconds for the drive to rise (0 = instant).</summary>
    public double AttackSeconds { get => Editor.AttackSeconds; set => Editor.AttackSeconds = value; }

    /// <summary>#1431 — seconds for the drive to fall (0 = instant).</summary>
    public double ReleaseSeconds { get => Editor.ReleaseSeconds; set => Editor.ReleaseSeconds = value; }

    /// <summary>#1431 / #1691 — <c>AcidWarpFlow</c> only shows with Acid Warp Morph
    /// on, so turning on its audio drive calls <paramref name="turnMorphOn"/>. No-op
    /// for any other row. Shared by the Fractured Waves expander and Audio Settings
    /// so both binding matrices behave the same.</summary>
    public static void TurnMorphOnWithFlow(AudioBindingRowViewModel row, Action turnMorphOn)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(turnMorphOn);
        if (row.ParamName != "AcidWarpFlow") return;
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Enabled) && row.Enabled) turnMorphOn();
        };
    }

    /// <summary>#1434 — re-read the binding and the enabled flag after the manager
    /// changed them underneath this row (a recipe applied, or undone).</summary>
    public void Refresh()
    {
        bool en = _mgr.IsEnabled(ParamName);
        if (_enabled != en) { _enabled = en; this.RaisePropertyChanged(nameof(Enabled)); }
        Editor.Refresh();
        this.RaisePropertyChanged(nameof(MinLabel));
        this.RaisePropertyChanged(nameof(MaxLabel));
    }
}
