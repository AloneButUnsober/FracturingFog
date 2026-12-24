// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// LyapunovReadoutViewModel.cs (#2234): the Lyapunov spectrum, the launch plane's FTLE and the drifts of the launch
// at the centre of the view, measured when asked (it is one orbit, but a long one can take a second).

using System;
using System.Reactive;
using System.Threading.Tasks;

using FracturingFog.Models;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed class LyapunovReadoutViewModel : ViewModelBase
{
    private readonly Func<FractalType> _type;
    private readonly Func<FractalParameters> _params;
    private LyapunovReport? _report;
    private string _note = "";
    private bool _busy;
    private int _asked;

    public LyapunovReadoutViewModel(Func<FractalType> type, Func<FractalParameters> parameters)
    {
        _type = type; _params = parameters;
        MeasureCommand = ReactiveCommand.CreateFromTask(Measure);
    }

    /// <summary>The view traces one orbit per pixel.</summary>
    public bool Applies => LyapunovReport.Has(_type(), _params());

    public ReactiveCommand<Unit, Unit> MeasureCommand { get; }

    public bool Busy { get => _busy; private set => this.RaiseAndSetIfChanged(ref _busy, value); }

    /// <summary>The figures, or why there are none.</summary>
    public string Text => _busy ? "Measuring…" : _report != null ? string.Join(Environment.NewLine, _report.Lines()) : _note;

    /// <summary>Measure the launch at the centre of the view on screen.</summary>
    public async Task Measure()
    {
        int asked = ++_asked;
        if (LyapunovReport.AtViewCentre is not { } measure) { Show(null, "No render host to measure with."); return; }
        Busy = true;
        this.RaisePropertyChanged(nameof(Text));
        LyapunovReport? r = null;
        string note = "";
        try { r = await measure(); if (r == null) note = "This view has no launches to measure."; }
        catch (Exception ex) { note = "Could not measure: " + ex.Message; }
        if (asked != _asked) return;   // the view or the type changed under it
        Show(r, note);
    }

    private void Show(LyapunovReport? r, string note)
    {
        _report = r; _note = note;
        Busy = false;
        this.RaisePropertyChanged(nameof(Text));
    }

    /// <summary>The type or the parameters changed: the figures are of another launch.</summary>
    public void Reload()
    {
        this.RaisePropertyChanged(nameof(Applies));
        _asked++;
        if (_report != null || _note.Length > 0 || _busy) Show(null, "");
    }
}
