// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ReliabilityViewModel.cs (#2235): the run report of the frame on screen (how it was integrated, which launches stopped
// early, how far the conserved quantities moved) and the convergence check, on request, for the Params form and the
// Physics Lab. The render host makes the report and does the check (RunDiagnostics).

using System;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Models;
using FracturingFog.Render;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed class ReliabilityViewModel : ViewModelBase
{
    private readonly Func<FractalType> _type;
    private readonly Func<FractalParameters> _params;
    private IDisposable? _frames;
    private int _hooks;
    private RunReport? _report;
    private string _note = "", _progress = "";
    private CancellationTokenSource? _check;
    private bool? _save;

    public ReliabilityViewModel(Func<FractalType> type, Func<FractalParameters> parameters)
    {
        _type = type; _params = parameters;
        CheckCommand = ReactiveCommand.CreateFromTask(CheckOrCancel);
    }

    /// <summary>The view integrates one trajectory per pixel.</summary>
    public bool Applies => ConvergenceReport.Has(_type(), _params());

    /// <summary>Check the view, or stop the check that runs.</summary>
    public ReactiveCommand<Unit, Unit> CheckCommand { get; }

    public bool Busy => _check != null;
    public string CheckText => Busy ? "Cancel" : "Check convergence";

    /// <summary>The report of the frame on screen.</summary>
    public string Text => _report == null ? "The figures come with the next frame." : string.Join(Environment.NewLine, _report.Lines());

    /// <summary>What to act on, or empty.</summary>
    public string Warnings => _report == null ? "" : string.Join(Environment.NewLine, _report.Warnings().Where(w => w != _report.Convergence?.Headline));
    public bool HasWarnings => Warnings.Length > 0;

    /// <summary>What the check is doing, or why it ended without figures.</summary>
    public string Note => Busy ? _progress : _note;
    public bool HasNote => Note.Length > 0;

    /// <summary>Saved pictures of these types get NAME.report.json beside them.</summary>
    public bool SaveBeside
    {
        get => _save ??= RunReportPrefsStore.Load().SaveBesidePictures;
        set
        {
            if (SaveBeside == value) return;
            _save = value;
            RunReportPrefsStore.Save(new RunReportPrefs { SaveBesidePictures = value });
            this.RaisePropertyChanged();
        }
    }

    /// <summary>Follow the frames on screen while a panel shows them.</summary>
    public void Hook()
    {
        if (_hooks++ > 0) return;
        _save = null;   // the other window may have changed it
        this.RaisePropertyChanged(nameof(SaveBeside));
        _frames = Observable.FromEvent<RunReport?>(h => RunDiagnostics.Published += h, h => RunDiagnostics.Published -= h)
            .Sample(TimeSpan.FromMilliseconds(250))
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(Show);
        Show(RunDiagnostics.Current?.Invoke());
    }

    public void Unhook()
    {
        if (_hooks == 0 || --_hooks > 0) return;
        _frames?.Dispose();
        _frames = null;
        _check?.Cancel();
    }

    /// <summary>Show <paramref name="report"/>; a frame of another type is not this form's.</summary>
    public void Show(RunReport? report)
    {
        _report = report != null && report.Fractal == _type().ToString() ? report : null;
        Raise();
    }

    public async Task CheckOrCancel()
    {
        if (_check != null) { _check.Cancel(); return; }
        if (RunDiagnostics.Check is not { } check) { _note = "No render host to check with."; Raise(); return; }
        using var cts = new CancellationTokenSource();
        _check = cts;
        _note = ""; _progress = "Checking…";
        Raise();
        try
        {
            var c = await check(new Progress<string>(s => { if (_check == cts) { _progress = s; Raise(); } }), cts.Token);
            // The figures arrive with the report; a view that moved meanwhile no longer has them.
            _note = c.Verdict == ConvergenceVerdict.None ? c.Headline : RunDiagnostics.Current?.Invoke()?.Convergence == c ? ""
                  : "The view changed during the check. For the view it started on:" + Environment.NewLine + string.Join(Environment.NewLine, c.Lines());
        }
        catch (OperationCanceledException) { _note = "Check cancelled."; }
        catch (Exception ex) { _note = "Could not check: " + ex.Message; }
        finally { _check = null; }
        if (_frames != null) Show(RunDiagnostics.Current?.Invoke()); else Raise();
    }

    /// <summary>The type or the parameters changed: the figures are of another picture until its frame is there.</summary>
    public void Reload()
    {
        _note = "";
        Show(null);
    }

    private void Raise()
    {
        foreach (string n in new[] { nameof(Applies), nameof(Text), nameof(Warnings), nameof(HasWarnings), nameof(Note), nameof(HasNote), nameof(Busy), nameof(CheckText) })
            this.RaisePropertyChanged(n);
    }
}
