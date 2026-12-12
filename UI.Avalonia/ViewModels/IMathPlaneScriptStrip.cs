// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/ViewModels/IMathPlaneScriptStrip.cs
//
// #2217 — what the script strip (MathPlaneScriptStrip, #2087) binds to, so the Math Plane
// section (2D, #1698) and the Math Plane 3D section share one strip: Play / Pause, Restart,
// Loop, the time slider with step markers, the read-out, the steps list and Video command.

using System.Collections.ObjectModel;
using System.Reactive;
using Avalonia.Collections;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public interface IMathPlaneScriptStrip
{
    /// <summary>The scene has a script (valid steps): the strip shows.</summary>
    bool HasScript { get; }
    /// <summary>"Play" or "Pause".</summary>
    string ScriptPlayLabel { get; }
    ReactiveCommand<Unit, Unit> PlayScriptCommand { get; }
    ReactiveCommand<Unit, Unit> RestartScriptCommand { get; }
    /// <summary>Load the Command panel with a headless video of the script.</summary>
    ReactiveCommand<Unit, Unit> ScriptVideoCommand { get; }
    /// <summary>Play starts over at the end instead of stopping.</summary>
    bool ScriptLoop { get; set; }
    /// <summary>The script's length in seconds.</summary>
    double ScriptDuration { get; }
    /// <summary>The moment drawn, clamped to 0..duration.</summary>
    double ScriptTime { get; set; }
    /// <summary>Step boundaries, drawn as ticks on the time slider.</summary>
    AvaloniaList<double> ScriptMarkers { get; }
    /// <summary>"1.25 / 6.50 s".</summary>
    string ScriptReadout { get; }
    /// <summary>The script's members, in order.</summary>
    ObservableCollection<MathPlaneScriptRow> ScriptRows { get; }
    /// <summary>Clicking a row jumps to its start.</summary>
    MathPlaneScriptRow? SelectedScriptRow { get; set; }
}
