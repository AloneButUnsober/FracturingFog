// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/ViewModels/MathPlane3DSectionViewModel.Script.cs
//
// #2217 — the Math Plane 3D script player, the 3D twin of the 2D section's (#1698): play /
// pause, loop, a time slider with step markers, the read-out and the steps list (click one
// to jump to its start), shown by the shared MathPlaneScriptStrip. All of it drives one
// param, MathPlane3DScriptTime; the scene is drawn by the calculator as a pure function of
// that time (MathPlane3DScript.Evaluate), so a scrubbed frame is the frame a batch still or
// video renders. Editing on the render works at 0 s only, as in 2D: mid-script the drawn
// scene differs from the written one.

using System;
using FracturingFog.UI.Avalonia.ViewModels.Animation;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reactive;
using Avalonia.Collections;
using Avalonia.Threading;
using FracturingFog.Models;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class MathPlane3DSectionViewModel : IMathPlaneScriptStrip
{
    private DispatcherTimer? _scriptTimer;
    private readonly AnimationStopwatch _scriptClock = new();
    private double _scriptPlayFrom;
    private bool _scriptPlaying;

    /// <summary>The script's members, in order.</summary>
    public ObservableCollection<MathPlaneScriptRow> ScriptRows { get; } = new();

    /// <summary>Step boundaries, drawn as ticks on the time slider.</summary>
    public AvaloniaList<double> ScriptMarkers { get; } = new();

    public ReactiveCommand<Unit, Unit> PlayScriptCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> RestartScriptCommand { get; private set; } = null!;
    /// <summary>Load the Command panel with a headless video of this script.</summary>
    public ReactiveCommand<Unit, Unit> ScriptVideoCommand { get; private set; } = null!;

    /// <summary>Raised by <see cref="ScriptVideoCommand"/>; the Control Center seeds its Command
    /// builder with the live command plus <c>--mode video --video-motion script</c>.</summary>
    public event Action? ScriptVideoRequested;

    private void InitScript()
    {
        PlayScriptCommand = ReactiveCommand.Create(() => { if (_scriptPlaying) PauseScript(); else PlayScript(); });
        RestartScriptCommand = ReactiveCommand.Create(() => { ScriptTime = 0; });
        ScriptVideoCommand = ReactiveCommand.Create(() => { PauseScript(); ScriptVideoRequested?.Invoke(); });
    }

    private double _scriptDuration;
    /// <summary>The script's length in seconds (0 without steps).</summary>
    public double ScriptDuration
    {
        get => _scriptDuration;
        private set => this.RaiseAndSetIfChanged(ref _scriptDuration, value);
    }

    /// <summary>The scene has a script (valid steps): the strip shows.</summary>
    public bool HasScript => ScriptRows.Count > 0;

    /// <summary>The moment drawn (MathPlane3DScriptTime), clamped to 0..duration.</summary>
    public double ScriptTime
    {
        get => P.MathPlane3DScriptTime;
        set
        {
            double s = double.IsFinite(value) ? Math.Clamp(value, 0, ScriptDuration) : 0;
            if (s == P.MathPlane3DScriptTime) return;
            P.MathPlane3DScriptTime = s;
            RaiseScriptTime();
            _trigger();
        }
    }

    /// <summary>"1.25 / 6.50 s".</summary>
    public string ScriptReadout => string.Create(CultureInfo.InvariantCulture, $"{ScriptTime:0.00} / {ScriptDuration:0.00} s");

    private bool _scriptLoop;
    /// <summary>Play starts over at the end instead of stopping.</summary>
    public bool ScriptLoop { get => _scriptLoop; set => this.RaiseAndSetIfChanged(ref _scriptLoop, value); }

    public bool IsScriptPlaying => _scriptPlaying;
    public string ScriptPlayLabel => _scriptPlaying ? "Pause" : "Play";

    /// <summary>Clicking a row jumps to its start.</summary>
    public MathPlaneScriptRow? SelectedScriptRow
    {
        get => null;
        set
        {
            if (value != null) { PauseScript(); ScriptTime = value.Start; ScriptRowPicked?.Invoke(ScriptRows.IndexOf(value)); }
            this.RaisePropertyChanged();
        }
    }

    /// <summary>#2220 — a row of the steps list was clicked (its index, the step's place in the text).</summary>
    public event Action<int>? ScriptRowPicked;

    /// <summary>Mid-script the drawn scene differs from the written one, so edits on the render
    /// wait for 0 s.</summary>
    public bool MidScript => HasScript && ScriptTime != 0;

    /// <summary>Start playing from the current time (from 0 when at the end).</summary>
    /// <param name="startTimer">False in tests: drive it with <see cref="AdvanceScript"/>.</param>
    public void PlayScript(bool startTimer = true)
    {
        if (!HasScript || ScriptDuration <= 0) return;
        if (ScriptTime >= ScriptDuration) ScriptTime = 0;
        _scriptPlayFrom = ScriptTime;
        _scriptPlaying = true;
        _scriptClock.Restart();
        if (startTimer)
        {
            _scriptTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Background,
                                                 (_, _) => AdvanceScript(_scriptClock.Elapsed.TotalSeconds));
            _scriptTimer.Start();
            AnimationClock.Started(this, "script", PauseScript);   // #1245
        }
        RaisePlaying();
    }

    public void PauseScript()
    {
        AnimationClock.Ended(this, "script");
        _scriptTimer?.Stop();
        _scriptClock.Stop();
        if (!_scriptPlaying) return;
        _scriptPlaying = false;
        RaisePlaying();
    }

    /// <summary>One playback tick, <paramref name="elapsedSeconds"/> after Play was pressed.
    /// Stops at the end, or starts over when <see cref="ScriptLoop"/> is on.</summary>
    public void AdvanceScript(double elapsedSeconds)
    {
        if (!_scriptPlaying) return;
        double d = ScriptDuration;
        if (d <= 0) { PauseScript(); return; }
        double s = _scriptPlayFrom + Math.Max(0, elapsedSeconds);
        if (s < d) { ScriptTime = s; return; }
        if (!ScriptLoop) { ScriptTime = d; PauseScript(); return; }
        ScriptTime = s % d;
    }

    private void RaisePlaying()
    {
        this.RaisePropertyChanged(nameof(IsScriptPlaying));
        this.RaisePropertyChanged(nameof(ScriptPlayLabel));
    }

    private void RaiseScriptTime()
    {
        _scriptTimeSig = ScriptTime;   // #1761
        this.RaisePropertyChanged(nameof(ScriptTime));
        this.RaisePropertyChanged(nameof(ScriptReadout));
        this.RaisePropertyChanged(nameof(MidScript));
        this.RaisePropertyChanged(nameof(ToolHint));
        double s = ScriptTime, d = ScriptDuration;
        foreach (var r in ScriptRows)
            r.IsCurrent = s >= r.Start && (s < r.End || (r.End >= d && s >= d) || (r.End == r.Start && s == r.Start));
    }

    /// <summary>Rebuild the rows and markers from the parsed scene (called whenever it reloads).</summary>
    private void RebuildScript(MathPlane3DScene scene)
    {
        var timed = MathPlaneScript.Layout(scene.Steps, out double d);
        ScriptRows.Clear();
        foreach (var m in timed)
            ScriptRows.Add(new MathPlaneScriptRow(MathPlane3DScript.StepText(m.Step), m.Start, m.End, m.Step.With));
        ScriptMarkers.Clear();
        ScriptMarkers.AddRange(timed.SelectMany(m => new[] { m.Start, m.End }).Distinct().OrderBy(x => x));
        ScriptDuration = d;
        if (ScriptRows.Count == 0) PauseScript();
        if (P.MathPlane3DScriptTime > d) P.MathPlane3DScriptTime = d;   // a shorter script: hold its end
        this.RaisePropertyChanged(nameof(HasScript));
        RaiseScriptTime();
    }
}
