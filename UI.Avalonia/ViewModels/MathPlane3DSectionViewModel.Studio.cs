// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/ViewModels/MathPlane3DSectionViewModel.Studio.cs
//
// #2088 (Math Studio 3D, board 33) — the parts of the tabbed 3D panel that are not
// the object editor, the 3D twin of MathPlaneSectionViewModel.Studio (#2087):
//
//   Start      Blank space / Open my scene / Import, the 13 demos grouped by topic
//              (MathPlane3DPresets.Topics) with a preview and the idea text. Opening
//              anything pushes the scene it replaces onto an undo stack (Ctrl+Z).
//   My scenes  save / rename / delete / export / import (MathPlane3DSceneStore,
//              as #1637 / #1694 for 2D).
//   Transform  presets that build M from one slider (MathPlane3DMapBuilder); typing
//              in a cell makes it Custom.
//   View cube  Front / Side / Top / Iso (MathPlane3DCamera.PresetAngles); Reset view stays.
//
// Nothing here adds rendered state: every edit is still one of the Math Plane 3D params.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;
using FracturingFog.Models;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>#2088 — a row of the 3D Start tab's demo list: a topic header or a demo.</summary>
public sealed class MathPlane3DDemoRow : ReactiveObject
{
    public MathPlane3DDemoRow(string header) { Text = header; IsHeader = true; }
    public MathPlane3DDemoRow(MathPlane3DPreset demo) { Text = demo.Name; Demo = demo; }
    public string Text { get; }
    public bool IsHeader { get; }
    public bool IsDemo => !IsHeader;
    public MathPlane3DPreset? Demo { get; }
}

/// <summary>#2088 — a chip of the 3D Transform tab.</summary>
public sealed class MathPlane3DMapPresetItem : ReactiveObject
{
    public MathPlane3DMapPresetItem(MathPlane3DMapPreset preset) { Preset = preset; Label = MathPlane3DMapBuilder.LabelOf(preset); }
    public MathPlane3DMapPreset Preset { get; }
    public string Label { get; }
    private bool _isOn;
    public bool IsOn { get => _isOn; set => this.RaiseAndSetIfChanged(ref _isOn, value); }
}

public sealed partial class MathPlane3DSectionViewModel
{
    private void InitStudio()
    {
        // #2217 — a scripted demo starts playing as it opens.
        OpenDemoCommand = ReactiveCommand.Create(() => { if (_selectedDemo is { } d) { Open(d, d.Name); if (HasScript) PlayScript(); } });
        BlankSpaceCommand = ReactiveCommand.Create(() => Open(BlankSpace, "Untitled"));
        OpenMySceneCommand = ReactiveCommand.Create<MathPlane3DPreset>(s => Open(s, s.Name));
        UndoOpenCommand = ReactiveCommand.Create(() => { UndoOpen(); });
        SaveSceneCommand = ReactiveCommand.Create(() => { SaveScene(); });
        SetMapPresetCommand = ReactiveCommand.Create<MathPlane3DMapPresetItem>(i => SetMapPreset(i.Preset));
        SetViewCommand = ReactiveCommand.Create<string>(v => { if (Enum.TryParse<MathPlane3DViewPreset>(v, out var p)) SetView(p); });
        FrameCommand = ReactiveCommand.Create(() => { FrameSelection(); });
        OpenStudioCommand = ReactiveCommand.Create(() => StudioRequested?.Invoke());
        SaveMySceneCommand = ReactiveCommand.Create(() => { SaveMyScene(); });
        RenameMySceneCommand = ReactiveCommand.Create(() => { RenameMyScene(); });
        DeleteMySceneCommand = ReactiveCommand.Create(() => { DeleteMyScene(); });
        ExportMySceneCommand = ReactiveCommand.CreateFromTask(() => ExportViaPickerAsync(all: false));
        ExportAllMyScenesCommand = ReactiveCommand.CreateFromTask(() => ExportViaPickerAsync(all: true));
        ImportMyScenesCommand = ReactiveCommand.CreateFromTask(ImportViaPickerAsync);
        InitTools();
        MapPresetItems = Enum.GetValues<MathPlane3DMapPreset>().Select(p => new MathPlane3DMapPresetItem(p)).ToList();
        RebuildDemoRows();
        ReloadMyScenes(null);
        InferMapPreset();
    }

    // ── Studio window ──

    /// <summary>Raised by <see cref="OpenStudioCommand"/>; the shell opens the Math Studio 3D window.</summary>
    public event Action? StudioRequested;
    public ReactiveCommand<Unit, Unit> OpenStudioCommand { get; private set; } = null!;

    // ── Start tab ──

    public ReactiveCommand<Unit, Unit> OpenDemoCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> BlankSpaceCommand { get; private set; } = null!;
    public ReactiveCommand<MathPlane3DPreset, Unit> OpenMySceneCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> UndoOpenCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> SaveSceneCommand { get; private set; } = null!;

    /// <summary>Empty space with every Math Plane 3D param at its default.</summary>
    public static MathPlane3DPreset BlankSpace { get; } = new("Blank space", "", "");

    /// <summary>The demo list: topic headers, then their demos (filtered by <see cref="DemoFilter"/>).</summary>
    public ObservableCollection<MathPlane3DDemoRow> DemoRows { get; } = new();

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
        foreach (var topic in MathPlane3DPresets.Topics)
        {
            var demos = MathPlane3DPresets.All.Where(d => MathPlane3DPresets.TopicOf(d) == topic
                && (f.Length == 0 || d.Name.Contains(f, StringComparison.OrdinalIgnoreCase)
                    || d.Idea.Contains(f, StringComparison.OrdinalIgnoreCase))).ToList();
            if (demos.Count == 0) continue;
            DemoRows.Add(new MathPlane3DDemoRow(topic));
            foreach (var d in demos) DemoRows.Add(new MathPlane3DDemoRow(d));
        }
    }

    /// <summary>The list's selection; headers cannot be selected.</summary>
    public MathPlane3DDemoRow? SelectedDemoRow
    {
        get => _selectedDemo == null ? null : DemoRows.FirstOrDefault(r => r.Demo == _selectedDemo);
        set
        {
            if (value is { IsDemo: true }) SelectedDemo = value.Demo;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(HasSelectedDemo));
            this.RaisePropertyChanged(nameof(SelectedDemoName));
        }
    }

    public bool HasSelectedDemo => _selectedDemo != null;
    public string SelectedDemoName => _selectedDemo?.Name ?? "";

    private string _sceneTitle = "Untitled";
    /// <summary>The header's scene name: the demo or saved scene last opened.</summary>
    public string SceneTitle { get => _sceneTitle; private set => this.RaiseAndSetIfChanged(ref _sceneTitle, value); }

    private readonly Stack<(MathPlane3DPreset Scene, string Title)> _undo = new();
    public bool CanUndoOpen => _undo.Count > 0;
    /// <summary>"Opened …: Undo brings back …" for the chip after an open.</summary>
    public string UndoOpenText => _undo.Count > 0 ? $"Opened {SceneTitle}. Undo brings back {_undo.Peek().Title}." : "";

    /// <summary>Open <paramref name="scene"/> (a demo, a saved scene or blank space),
    /// keeping what was here on the undo stack.</summary>
    public void Open(MathPlane3DPreset scene, string title)
    {
        _undo.Push((MathPlane3DPreset.Capture(SceneTitle, P, _view.Zoom), SceneTitle));
        LoadDemo(scene);
        SceneTitle = title;
        RaiseUndo();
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

    /// <summary>Header Save: save to My scenes under the scene's title; a built-in demo's
    /// name gets " (mine)" so the built-in stays read-only.</summary>
    public MathPlane3DPreset? SaveScene()
    {
        string name = string.IsNullOrWhiteSpace(SceneTitle) ? "Untitled" : SceneTitle.Trim();
        if (MathPlane3DSceneStore.IsBuiltInName(name)) name += " (mine)";
        MySceneName = name;
        var stored = SaveMyScene();
        if (stored != null) { SceneTitle = stored.Name; MySceneStatus = $"Saved to My scenes as '{stored.Name}'."; }
        return stored;
    }

    // ── My scenes (#2088, as #1637 / #1694 for 2D) ──

    private MathPlane3DSceneStore? _sceneStore;
    /// <summary>The saved-scenes store (the app's by default; tests set their own).</summary>
    public MathPlane3DSceneStore SceneStore
    {
        get => _sceneStore ??= MathPlane3DSceneStore.Instance;
        set { _sceneStore = value; ReloadMyScenes(null); }
    }

    /// <summary>The user's saved 3D scenes, in save order.</summary>
    public ObservableCollection<MathPlane3DPreset> MyScenes { get; } = new();

    public ReactiveCommand<Unit, Unit> SaveMySceneCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> RenameMySceneCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> DeleteMySceneCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> ExportMySceneCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> ExportAllMyScenesCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> ImportMyScenesCommand { get; private set; } = null!;

    /// <summary>The host's save picker: (title, suggested file name) -> path or null.</summary>
    public Func<string, string, Task<string?>>? PickSaveFile { get; set; }

    /// <summary>The host's open picker: title -> path or null.</summary>
    public Func<string, Task<string?>>? PickOpenFile { get; set; }

    private MathPlane3DPreset? _selectedMyScene;
    public MathPlane3DPreset? SelectedMyScene
    {
        get => _selectedMyScene;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedMyScene, value);
            if (value != null) MySceneName = value.Name;
            this.RaisePropertyChanged(nameof(HasSelectedMyScene));
        }
    }

    public bool HasSelectedMyScene => _selectedMyScene != null;

    private string _mySceneName = "";
    public string MySceneName { get => _mySceneName; set => this.RaiseAndSetIfChanged(ref _mySceneName, value ?? ""); }

    private string? _mySceneError, _mySceneStatus;
    /// <summary>The last My scenes problem (yellow).</summary>
    public string? MySceneError { get => _mySceneError; private set => this.RaiseAndSetIfChanged(ref _mySceneError, value); }
    /// <summary>The last import / export / save result (neutral).</summary>
    public string? MySceneStatus { get => _mySceneStatus; private set => this.RaiseAndSetIfChanged(ref _mySceneStatus, value); }

    /// <summary>Save the current scene, map, camera and zoom under <see cref="MySceneName"/>.
    /// An existing name is overwritten; a built-in demo's name is refused.</summary>
    public MathPlane3DPreset? SaveMyScene()
    {
        if (MathPlane3DSceneStore.NameProblem(MySceneName) is { } why) { MySceneError = why; return null; }
        var stored = SceneStore.SaveScene(MathPlane3DPreset.Capture(MySceneName, P, _view.Zoom));
        MySceneError = null;
        ReloadMyScenes(stored?.Name);
        return stored;
    }

    /// <summary>Rename the selected scene to <see cref="MySceneName"/>.</summary>
    public bool RenameMyScene()
    {
        if (_selectedMyScene is not { } s) { MySceneError = "Pick a saved scene to rename."; return false; }
        if (SceneStore.Rename(s.Name, MySceneName) is { } why) { MySceneError = why; return false; }
        MySceneError = null;
        ReloadMyScenes(MySceneName.Trim());
        return true;
    }

    /// <summary>Delete the selected saved scene (built-ins are not in this list).</summary>
    public bool DeleteMyScene()
    {
        if (_selectedMyScene is not { } s) return false;
        bool removed = SceneStore.Remove(s.Name);
        MySceneError = null;
        ReloadMyScenes(null);
        return removed;
    }

    private async Task ExportViaPickerAsync(bool all)
    {
        if (PickSaveFile == null) return;
        if (!all && _selectedMyScene == null) { MySceneError = "Pick a saved scene to export."; return; }
        string suggested = all ? "mathplane3d-scenes.json" : SafeFileName(_selectedMyScene!.Name) + ".json";
        if (await PickSaveFile(all ? "Export all saved 3D scenes" : "Export saved 3D scene", suggested) is not { } path) return;
        ExportMyScenesTo(path, all);
    }

    private async Task ImportViaPickerAsync()
    {
        if (PickOpenFile == null) return;
        if (await PickOpenFile("Import Math Plane 3D scenes") is not { } path) return;
        ImportMyScenesFrom(path);
    }

    /// <summary>Write the selected scene (or all of them) to <paramref name="path"/>.</summary>
    public bool ExportMyScenesTo(string path, bool all)
    {
        var scenes = all ? SceneStore.Scenes.ToList()
                   : _selectedMyScene is { } s ? new List<MathPlane3DPreset> { s } : new List<MathPlane3DPreset>();
        if (scenes.Count == 0) { MySceneError = all ? "There are no saved scenes to export." : "Pick a saved scene to export."; return false; }
        try { MathPlane3DSceneStore.ExportFile(path, scenes); }
        catch (Exception ex) { MySceneError = "Could not write the file: " + ex.Message; return false; }
        MySceneError = null;
        MySceneStatus = $"Exported {scenes.Count} scene{(scenes.Count == 1 ? "" : "s")} to {System.IO.Path.GetFileName(path)}.";
        return true;
    }

    /// <summary>Add the scenes in <paramref name="path"/> to My scenes (clashing names get a
    /// numbered suffix; unreadable entries are skipped).</summary>
    public MathPlane3DSceneStore.ImportResult ImportMyScenesFrom(string path)
    {
        var r = SceneStore.ImportFile(path);
        if (r.Error != null) { MySceneError = r.Error; MySceneStatus = null; return r; }
        MySceneError = null;
        MySceneStatus = r.Describe();
        ReloadMyScenes(r.Names.Count > 0 ? r.Names[^1] : null);
        return r;
    }

    private static string SafeFileName(string name)
    {
        var bad = System.IO.Path.GetInvalidFileNameChars();
        var s = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim();
        return s.Length == 0 ? "scene" : s;
    }

    private void ReloadMyScenes(string? select)
    {
        MyScenes.Clear();
        foreach (var s in SceneStore.Scenes) MyScenes.Add(s);
        SelectedMyScene = select == null ? null
            : MyScenes.FirstOrDefault(s => s.Name.Equals(select, StringComparison.OrdinalIgnoreCase));
    }

    // ── Transform tab ──

    /// <summary>The preset chips, in <see cref="MathPlane3DMapPreset"/> order.</summary>
    public IReadOnlyList<MathPlane3DMapPresetItem> MapPresetItems { get; private set; } = Array.Empty<MathPlane3DMapPresetItem>();
    public ReactiveCommand<MathPlane3DMapPresetItem, Unit> SetMapPresetCommand { get; private set; } = null!;

    private MathPlane3DMapPreset _mapPreset = MathPlane3DMapPreset.Identity;
    private double _mapPresetValue;
    private Mat3 _presetMatrix = Mat3.Identity;   // the matrix the chip last stood for

    /// <summary>The chip that is on.</summary>
    public MathPlane3DMapPreset MapPreset => _mapPreset;

    /// <summary>Turn on <paramref name="preset"/> at its slider's default (Custom keeps the matrix).</summary>
    public void SetMapPreset(MathPlane3DMapPreset preset)
    {
        if (preset == MathPlane3DMapPreset.Custom) { SetChip(preset, 0); return; }
        double v = MathPlane3DMapBuilder.Slider(preset)?.Default ?? 0;
        SetChip(preset, v);
        WriteMatrix(MathPlane3DMapBuilder.Build(preset, v), mapOn: preset != MathPlane3DMapPreset.Identity || P.MathPlane3DMapOn);
    }

    /// <summary>The preset's one number (degrees for the angles); moving it rebuilds M.</summary>
    public double MapPresetValue
    {
        get => _mapPresetValue;
        set
        {
            if (!double.IsFinite(value) || MathPlane3DMapBuilder.Slider(_mapPreset) is not { } sl) return;
            double v = Math.Clamp(value, sl.Min, sl.Max);
            if (v == _mapPresetValue) return;
            _mapPresetValue = v;
            RaiseChip();
            WriteMatrix(MathPlane3DMapBuilder.Build(_mapPreset, v), mapOn: true);
        }
    }

    public bool HasMapSlider => MathPlane3DMapBuilder.Slider(_mapPreset) != null;
    public string MapSliderSymbol => MathPlane3DMapBuilder.Slider(_mapPreset)?.Symbol ?? "";
    public double MapSliderMin => MathPlane3DMapBuilder.Slider(_mapPreset)?.Min ?? 0;
    public double MapSliderMax => MathPlane3DMapBuilder.Slider(_mapPreset)?.Max ?? 1;
    public double MapSliderStep => MathPlane3DMapBuilder.Slider(_mapPreset)?.Step ?? 0.1;
    /// <summary>"θ = 90°", "s = 2".</summary>
    public string MapPresetValueText => MathPlane3DMapBuilder.Slider(_mapPreset) is { } sl
        ? $"{sl.Symbol} = {MathPlaneSectionViewModel.Num(_mapPresetValue)}{sl.Unit}" : "";
    /// <summary>The preset's formula, shown under the slider.</summary>
    public string MapFormula => MathPlane3DMapBuilder.Formula(_mapPreset);

    /// <summary>A matrix cell was typed in: the chip becomes Custom.</summary>
    private void MatrixCellEdited()
    {
        _presetMatrix = MathPlane3DMap.Matrix(P);
        SetChip(MathPlane3DMapPreset.Custom, 0);
    }

    /// <summary>Read the chip back from the matrix (a demo, a region, a keyframe).</summary>
    private void InferMapPreset()
    {
        var m = MathPlane3DMap.Matrix(P);
        _presetMatrix = m;
        var (p, v) = MathPlane3DMapBuilder.Infer(m);
        SetChip(p, v);
    }

    // Called from RaiseParams: a matrix changed elsewhere re-infers the chip.
    private void SyncMapPreset()
    {
        if (MapPresetItems.Count == 0) return;   // before InitStudio
        if (MathPlane3DMap.Matrix(P) != _presetMatrix) InferMapPreset();
    }

    private void SetChip(MathPlane3DMapPreset preset, double value)
    {
        _mapPreset = preset;
        _mapPresetValue = value;
        foreach (var i in MapPresetItems) i.IsOn = i.Preset == preset;
        RaiseChip();
    }

    private void RaiseChip()
    {
        foreach (var n in new[] { nameof(MapPreset), nameof(MapPresetValue), nameof(HasMapSlider), nameof(MapSliderSymbol),
                                  nameof(MapSliderMin), nameof(MapSliderMax), nameof(MapSliderStep), nameof(MapPresetValueText), nameof(MapFormula) })
            this.RaisePropertyChanged(n);
    }

    private void WriteMatrix(Mat3 m, bool mapOn)
    {
        _presetMatrix = m;
        SetParams(p =>
        {
            p.MathPlane3DMapOn = mapOn;
            (p.MathPlane3DM11, p.MathPlane3DM12, p.MathPlane3DM13) = (m.M11, m.M12, m.M13);
            (p.MathPlane3DM21, p.MathPlane3DM22, p.MathPlane3DM23) = (m.M21, m.M22, m.M23);
            (p.MathPlane3DM31, p.MathPlane3DM32, p.MathPlane3DM33) = (m.M31, m.M32, m.M33);
        });
    }

    // ── View cube ──

    /// <summary>"Front" / "Back" / "Side" / "OtherSide" / "Top" / "Bottom" / "Iso".</summary>
    public ReactiveCommand<string, Unit> SetViewCommand { get; private set; } = null!;

    /// <summary>Look from a view cube preset; the target, distance and zoom stay.</summary>
    public void SetView(MathPlane3DViewPreset preset)
    {
        var (theta, phi) = MathPlane3DCamera.PresetAngles(preset);
        SetParams(p => { p.MathPlane3DCameraTheta = theta; p.MathPlane3DCameraPhi = phi; });
    }

    /// <summary>The camera's orbit angles, for the view cube's drawing.</summary>
    public (double Theta, double Phi) CameraAngles => (P.MathPlane3DCameraTheta, P.MathPlane3DCameraPhi);

    // ── Frame (F) ──

    public ReactiveCommand<Unit, Unit> FrameCommand { get; private set; } = null!;

    /// <summary>Aim the camera at the selected object (every object when none is selected):
    /// target its box's centre and back off until the box fits the 45° view. With nothing
    /// that has a position (a fractal mesh, a space curve) it frames the origin. False
    /// only while the scene text has an error.</summary>
    public bool FrameSelection()
    {
        if (!_sceneValid) return false;
        var objs = HasSelection ? new[] { _scene.Objects[_selectedIndex] } : _scene.Objects.Where(o => o.Visible).ToArray();
        var (target, distance) = MathPlane3DFrame.Bounds(objs, CurrentMap) is { } b
            ? MathPlane3DFrame.Fit(b) : ((0.0, 0.0, 0.0), DefaultDistance);   // nothing placed: the origin
        _view.Zoom = 1;
        SetParams(p =>
        {
            (p.MathPlane3DTargetX, p.MathPlane3DTargetY, p.MathPlane3DTargetZ) = target;
            p.MathPlane3DCameraDistance = distance;
        });
        return true;
    }
}
