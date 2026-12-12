// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/ViewModels/MathPlaneSectionViewModel.Studio.cs
//
// #2087 (Math Studio, boards 32 / 34) — the parts of the tabbed panel that are not
// the object editor:
//
//   Start      Blank plane / Open my scene / Import, a grouped and searchable demo
//              list (topic headers from MathPlanePresets), the demo's idea text and
//              Open / Open + play script. Opening anything pushes the scene it
//              replaces onto an undo stack (Undo, Ctrl+Z in the Studio).
//   Transform  presets that build M from one slider (MathPlaneMapBuilder); typing in
//              a cell or dragging i-hat / j-hat on the mini plane makes it Custom.
//   Header     the scene's title, Save (to My scenes) and Fit scene.
//
// Nothing here adds rendered state: every edit is still one of the Math Plane params.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reactive;
using FracturingFog.Models;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>#2087 — a row of the Start tab's demo list: a topic header or a demo.</summary>
public sealed class MathPlaneDemoRow : ReactiveObject
{
    public MathPlaneDemoRow(string header) { Text = header; IsHeader = true; }
    public MathPlaneDemoRow(MathPlanePreset demo) { Text = demo.Name; Demo = demo; }
    public string Text { get; }
    public bool IsHeader { get; }
    public bool IsDemo => !IsHeader;
    public MathPlanePreset? Demo { get; }
}

/// <summary>#2087 — a chip of the Transform tab.</summary>
public sealed class MathPlaneMapPresetItem : ReactiveObject
{
    public MathPlaneMapPresetItem(MathPlaneMapPreset preset, string label) { Preset = preset; Label = label; }
    public MathPlaneMapPreset Preset { get; }
    public string Label { get; }
    private bool _isOn;
    public bool IsOn { get => _isOn; set => this.RaiseAndSetIfChanged(ref _isOn, value); }
}

public sealed partial class MathPlaneSectionViewModel
{
    private void InitStudio()
    {
        InitObjects();
        OpenDemoCommand = ReactiveCommand.Create(() => { if (_selectedDemo is { } d) Open(d, d.Name, play: false); });
        OpenDemoAndPlayCommand = ReactiveCommand.Create(() => { if (_selectedDemo is { } d) Open(d, d.Name, play: true); });
        BlankPlaneCommand = ReactiveCommand.Create(() => Open(BlankPlane, "Untitled", play: false));
        OpenMySceneCommand = ReactiveCommand.Create<MathPlanePreset>(s => Open(s, s.Name, play: false));
        UndoOpenCommand = ReactiveCommand.Create(() => { UndoOpen(); });
        SaveSceneCommand = ReactiveCommand.Create(SaveScene);
        FitSceneCommand = ReactiveCommand.Create(FitScene);
        SetMapPresetCommand = ReactiveCommand.Create<MathPlaneMapPresetItem>(i => SetMapPreset(i.Preset));
        OpenStudioCommand = ReactiveCommand.Create(() => StudioRequested?.Invoke());
        RebuildDemoRows();
        InferMapPreset();
    }

    // ── Studio window ──

    /// <summary>Raised by <see cref="OpenStudioCommand"/>; the shell opens the Math Studio window.</summary>
    public event Action? StudioRequested;
    public ReactiveCommand<Unit, Unit> OpenStudioCommand { get; private set; } = null!;

    // ── Start tab ──

    public ReactiveCommand<Unit, Unit> OpenDemoCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> OpenDemoAndPlayCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> BlankPlaneCommand { get; private set; } = null!;
    public ReactiveCommand<MathPlanePreset, Unit> OpenMySceneCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> UndoOpenCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> SaveSceneCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> FitSceneCommand { get; private set; } = null!;

    /// <summary>An empty plane with every Math Plane param at its default.</summary>
    public static MathPlanePreset BlankPlane { get; } = new("Blank plane", "", "");

    /// <summary>The demo list: topic headers, then their demos (filtered by <see cref="DemoFilter"/>).</summary>
    public ObservableCollection<MathPlaneDemoRow> DemoRows { get; } = new();

    private string _demoFilter = "";
    /// <summary>"Find a demo": keeps demos whose name or idea contains the text.</summary>
    public string DemoFilter
    {
        get => _demoFilter;
        set { this.RaiseAndSetIfChanged(ref _demoFilter, value ?? ""); RebuildDemoRows(); }
    }

    private void RebuildDemoRows()
    {
        DemoRows.Clear();
        string f = _demoFilter.Trim();
        foreach (var topic in MathPlanePresets.Topics)
        {
            var demos = MathPlanePresets.All.Where(d => MathPlanePresets.TopicOf(d) == topic
                && (f.Length == 0 || d.Name.Contains(f, StringComparison.OrdinalIgnoreCase)
                    || d.Idea.Contains(f, StringComparison.OrdinalIgnoreCase))).ToList();
            if (demos.Count == 0) continue;
            DemoRows.Add(new MathPlaneDemoRow(topic));
            foreach (var d in demos) DemoRows.Add(new MathPlaneDemoRow(d));
        }
    }

    /// <summary>The list's selection; headers cannot be selected.</summary>
    public MathPlaneDemoRow? SelectedDemoRow
    {
        get => _selectedDemo == null ? null : DemoRows.FirstOrDefault(r => r.Demo == _selectedDemo);
        set
        {
            if (value is { IsDemo: true }) SelectedDemo = value.Demo;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(HasSelectedDemo));
            this.RaisePropertyChanged(nameof(SelectedDemoHasScript));
            this.RaisePropertyChanged(nameof(SelectedDemoName));
        }
    }

    public bool HasSelectedDemo => _selectedDemo != null;
    public string SelectedDemoName => _selectedDemo?.Name ?? "";
    /// <summary>The selected demo has a script: Open + play script is offered.</summary>
    public bool SelectedDemoHasScript =>
        _selectedDemo != null && MathPlaneScene.TryParse(_selectedDemo.Scene, out var s, out _) && s.Steps.Count > 0;

    private string _sceneTitle = "Untitled";
    /// <summary>The header's scene name: the demo or saved scene last opened.</summary>
    public string SceneTitle { get => _sceneTitle; private set => this.RaiseAndSetIfChanged(ref _sceneTitle, value); }

    private readonly Stack<(MathPlanePreset Scene, string Title)> _undo = new();
    public bool CanUndoOpen => _undo.Count > 0;
    /// <summary>"Undo: back to …" for the chip after an open.</summary>
    public string UndoOpenText => _undo.Count > 0 ? "Undo: back to " + _undo.Peek().Title : "";

    /// <summary>Open <paramref name="scene"/> (a demo, a saved scene or the blank plane),
    /// keeping the scene it replaces for <see cref="UndoOpen"/>.</summary>
    public void Open(MathPlanePreset scene, string title, bool play)
    {
        _undo.Push((Capture(SceneTitle), SceneTitle));
        LoadDemo(scene);
        SceneTitle = title;
        RaiseUndo();
        if (play && HasScript) { ScriptTime = 0; PlayScript(); }
    }

    /// <summary>Bring back the scene the last open replaced. False when there is none.</summary>
    public bool UndoOpen()
    {
        if (_undo.Count == 0) return false;
        var (scene, title) = _undo.Pop();
        LoadDemo(scene);
        SceneTitle = title;
        RaiseUndo();
        return true;
    }

    private void RaiseUndo()
    {
        this.RaisePropertyChanged(nameof(CanUndoOpen));
        this.RaisePropertyChanged(nameof(UndoOpenText));
    }

    private MathPlanePreset Capture(string name)
        => MathPlanePreset.Capture(name, P, _view.CenterX, -_view.CenterY, _view.Zoom);

    /// <summary>Header Save: to My scenes under the name box, else the scene's title (a
    /// demo's title gets " (mine)", since built-in names are reserved).</summary>
    private void SaveScene()
    {
        if (string.IsNullOrWhiteSpace(MySceneName))
        {
            string name = SceneTitle;
            if (MathPlaneSceneStore.IsBuiltInName(name)) name += " (mine)";
            MySceneName = name;
        }
        if (SaveMyScene() is { } saved) SceneTitle = saved.Name;
    }

    /// <summary>Fit scene: centre and zoom the view on every visible object.</summary>
    public void FitScene()
    {
        if (!_sceneValid || MathPlaneStudioEdit.Bounds(_scene) is not { } box) return;
        var (x, y, zoom) = MathPlaneStudioEdit.Fit(box, _lastClient.H > 0 ? (double)_lastClient.W / _lastClient.H : 16.0 / 9.0);
        _view.CenterX = x; _view.CenterXLo = 0; _view.CenterX2 = 0; _view.CenterX3 = 0;
        _view.CenterX4 = 0; _view.CenterX5 = 0; _view.CenterX6 = 0; _view.CenterX7 = 0;
        _view.CenterY = -y; _view.CenterYLo = 0; _view.CenterY2 = 0; _view.CenterY3 = 0;
        _view.CenterY4 = 0; _view.CenterY5 = 0; _view.CenterY6 = 0; _view.CenterY7 = 0;
        _view.Zoom = zoom;
        _trigger();
    }

    // ── Transform tab ──

    public IReadOnlyList<MathPlaneMapPresetItem> MapPresetItems { get; } = new[]
    {
        new MathPlaneMapPresetItem(MathPlaneMapPreset.Identity, "Identity"),
        new MathPlaneMapPresetItem(MathPlaneMapPreset.Rotate, "Rotate"),
        new MathPlaneMapPresetItem(MathPlaneMapPreset.Scale, "Scale"),
        new MathPlaneMapPresetItem(MathPlaneMapPreset.Shear, "Shear"),
        new MathPlaneMapPresetItem(MathPlaneMapPreset.Reflect, "Reflect"),
        new MathPlaneMapPresetItem(MathPlaneMapPreset.Projection, "Projection"),
        new MathPlaneMapPresetItem(MathPlaneMapPreset.Custom, "Custom"),
    };

    public ReactiveCommand<MathPlaneMapPresetItem, Unit> SetMapPresetCommand { get; private set; } = null!;

    private MathPlaneMapPreset _mapPreset = MathPlaneMapPreset.Identity;
    private double _mapValue;
    private bool _settingMap;

    /// <summary>The chip that built M (Custom once a cell is typed in or î / ĵ dragged).</summary>
    public MathPlaneMapPreset ActiveMapPreset
    {
        get => _mapPreset;
        private set
        {
            this.RaiseAndSetIfChanged(ref _mapPreset, value);
            foreach (var i in MapPresetItems) i.IsOn = i.Preset == value;
            RaiseMapSlider();
        }
    }

    private MathPlaneMapSlider? Slider => MathPlaneMapBuilder.Slider(_mapPreset);
    public bool HasMapSlider => Slider != null;
    public string MapSliderSymbol => Slider?.Symbol ?? "";
    public double MapSliderMin => Slider?.Min ?? 0;
    public double MapSliderMax => Slider?.Max ?? 1;
    public double MapSliderStep => Slider?.Step ?? 0.1;

    /// <summary>The preset's one number (degrees for the angles).</summary>
    public double MapPresetValue
    {
        get => _mapValue;
        set
        {
            if (!double.IsFinite(value) || Slider is not { } s) return;
            value = Math.Clamp(value, s.Min, s.Max);
            if (value == _mapValue) return;
            _mapValue = value;
            ApplyMatrix(MathPlaneMapBuilder.Build(_mapPreset, value), _mapPreset);
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(MapPresetValueText));
        }
    }

    public string MapPresetValueText => Slider is { } s ? Num(_mapValue) + s.Unit : "";

    /// <summary>"det 1.00 · shaded = unit square's image".</summary>
    public string MapDetText => string.Create(CultureInfo.InvariantCulture,
        $"det {MathPlaneMap.Matrix(P).Det:0.00} · shaded = unit square's image (det on)");

    private void RaiseMapSlider()
    {
        this.RaisePropertyChanged(nameof(HasMapSlider));
        this.RaisePropertyChanged(nameof(MapSliderSymbol));
        this.RaisePropertyChanged(nameof(MapSliderMin));
        this.RaisePropertyChanged(nameof(MapSliderMax));
        this.RaisePropertyChanged(nameof(MapSliderStep));
        this.RaisePropertyChanged(nameof(MapPresetValue));
        this.RaisePropertyChanged(nameof(MapPresetValueText));
    }

    /// <summary>Pick a chip: build M from the preset's slider (its last value, or the
    /// preset's starting value) and turn the map on. Custom keeps M.</summary>
    public void SetMapPreset(MathPlaneMapPreset preset)
    {
        if (preset == MathPlaneMapPreset.Custom) { ActiveMapPreset = preset; return; }
        double v = MathPlaneMapBuilder.Slider(preset)?.Default ?? 0;
        var (cur, curV) = MathPlaneMapBuilder.Infer(MathPlaneMap.Matrix(P));
        if (cur == preset) v = curV;
        _mapValue = v;
        ApplyMatrix(MathPlaneMapBuilder.Build(preset, v), preset);
    }

    private void ApplyMatrix(Mat2 m, MathPlaneMapPreset preset)
    {
        _settingMap = true;
        try
        {
            SetMap(p =>
            {
                p.MathPlaneMapMode = MathPlaneMapMode.Matrix;
                p.MathPlaneM11 = m.A; p.MathPlaneM12 = m.B; p.MathPlaneM21 = m.C; p.MathPlaneM22 = m.D;
            });
        }
        finally { _settingMap = false; }
        ActiveMapPreset = preset;
    }

    /// <summary>Read the chip back from the matrix (after a demo, a region recall ...).</summary>
    private void InferMapPreset()
    {
        var (preset, v) = MathPlaneMapBuilder.Infer(MathPlaneMap.Matrix(P));
        _mapValue = v;
        ActiveMapPreset = preset;
    }

    /// <summary>The matrix changed outside the Transform tab (region recall, a keyframe, the
    /// params window): read the chip back unless the chip still builds this matrix.</summary>
    private void SyncMapPreset()
    {
        if (_settingMap || MapPresetItems == null) return;
        var m = MathPlaneMap.Matrix(P);
        if (_mapPreset == MathPlaneMapPreset.Custom) return;
        var built = _mapPreset == MathPlaneMapPreset.Identity ? Mat2.Identity : MathPlaneMapBuilder.Build(_mapPreset, _mapValue);
        if (Math.Abs(built.A - m.A) + Math.Abs(built.B - m.B) + Math.Abs(built.C - m.C) + Math.Abs(built.D - m.D) > 1e-9)
            InferMapPreset();
    }

    /// <summary>A cell was typed in: the matrix is now Custom.</summary>
    private void MatrixCellEdited()
    {
        if (_settingMap) return;
        ActiveMapPreset = MathPlaneMapPreset.Custom;
    }

    /// <summary>The mini plane: î lands at (x, y) (<paramref name="column"/> 0) or ĵ does (1).
    /// Sets that column of M; the matrix becomes Custom.</summary>
    public void SetBasis(int column, double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) return;
        _settingMap = true;
        try
        {
            SetMap(p =>
            {
                p.MathPlaneMapMode = MathPlaneMapMode.Matrix;
                if (column == 0) { p.MathPlaneM11 = x; p.MathPlaneM21 = y; }
                else { p.MathPlaneM12 = x; p.MathPlaneM22 = y; }
            });
        }
        finally { _settingMap = false; }
        ActiveMapPreset = MathPlaneMapPreset.Custom;
    }
}
