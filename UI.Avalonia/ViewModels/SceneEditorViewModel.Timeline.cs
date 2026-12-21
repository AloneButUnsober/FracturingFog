// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/SceneEditorViewModel.Timeline.cs
//
// #2078 — the Scene Editor timeline (board 22): lanes, playhead + transport,
// keyframe global tracks (their first editor), the audio lanes, the "Add to
// timeline" library, and the inspector's selection (shot / key / scene).
//
// The timeline control (Controls/SceneTimeline) only draws and hit-tests; every
// edit goes through a method here, so the edits are unit-testable without a UI.
// Shot slots come from SceneTimeline.Build, the same schedule playback and the
// offline renderer use, so the clips sit exactly where the shots play.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Abstractions.Animation;
using FracturingFog.Abstractions.Assets;
using FracturingFog.Audio;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering.Lighting;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>One key of a scene global track (#2078).</summary>
public sealed class SceneGlobalKeyRowViewModel : ReactiveObject
{
    private readonly Action _onChanged;

    public SceneGlobalKeyRowViewModel(SceneGlobalKey key, Action onChanged)
    {
        _onChanged = onChanged;
        _time = key.Time;
        _value = key.Value;
        _ease = key.Ease;
    }

    private double _time;
    /// <summary>Seconds from the scene start.</summary>
    public double Time
    {
        get => _time;
        set { this.RaiseAndSetIfChanged(ref _time, Math.Max(0, value)); _onChanged(); }
    }

    private double _value;
    public double Value
    {
        get => _value;
        set { this.RaiseAndSetIfChanged(ref _value, value); _onChanged(); }
    }

    private CameraEase _ease;
    public CameraEase Ease
    {
        get => _ease;
        set { this.RaiseAndSetIfChanged(ref _ease, value); _onChanged(); }
    }

    public IReadOnlyList<CameraEase> EaseKinds { get; } = Enum.GetValues<CameraEase>();

    public SceneGlobalKey ToKey() => new(_time, _value, _ease);
}

/// <summary>One scene global track (exposure, bloom, vignette …) — #2078 gives
/// <see cref="SceneData.GlobalTracks"/> its first editor.</summary>
public sealed class SceneGlobalTrackRowViewModel : ReactiveObject
{
    private readonly Action _onChanged;

    public SceneGlobalTrackRowViewModel(SceneGlobalTrack track, Action onChanged, Action<SceneGlobalTrackRowViewModel> onRemove)
    {
        ArgumentNullException.ThrowIfNull(track);
        _onChanged = onChanged;
        Target = track.Target;
        _interpolation = track.Interpolation;
        Keys = new ObservableCollection<SceneGlobalKeyRowViewModel>(
            track.Keys.OrderBy(k => k.Time).Select(k => new SceneGlobalKeyRowViewModel(k, onChanged)));
        RemoveCommand = ReactiveCommand.Create(() => onRemove(this));
    }

    public SceneGlobalTarget Target { get; }

    /// <summary>Lane label ("Exposure", "Bloom strength" …).</summary>
    public string Label => SceneEditorViewModel.GlobalTargetLabel(Target);

    private CameraInterpolation _interpolation;
    public CameraInterpolation Interpolation
    {
        get => _interpolation;
        set { this.RaiseAndSetIfChanged(ref _interpolation, value); _onChanged(); }
    }

    public IReadOnlyList<CameraInterpolation> InterpolationKinds { get; } = Enum.GetValues<CameraInterpolation>();

    public ObservableCollection<SceneGlobalKeyRowViewModel> Keys { get; }

    public ReactiveCommand<Unit, Unit> RemoveCommand { get; }

    /// <summary>The value range the lane draws: the target's usual range,
    /// widened to take in every key.</summary>
    public (double Min, double Max) Range
    {
        get
        {
            var (lo, hi) = SceneEditorViewModel.GlobalTargetRange(Target);
            foreach (var k in Keys)
            {
                if (k.Value < lo) lo = k.Value;
                if (k.Value > hi) hi = k.Value;
            }
            if (!(hi > lo)) hi = lo + 1;
            return (lo, hi);
        }
    }

    /// <summary>Keep the keys in time order (after a drag).</summary>
    public void SortKeys()
    {
        var sorted = Keys.OrderBy(k => k.Time).ToList();
        for (int i = 0; i < sorted.Count; i++)
        {
            int at = Keys.IndexOf(sorted[i]);
            if (at != i) Keys.Move(at, i);
        }
    }

    public SceneGlobalTrack ToTrack()
    {
        var t = new SceneGlobalTrack { Target = Target, Interpolation = _interpolation };
        foreach (var k in Keys) t.Add(k.ToKey());
        return t;
    }

    /// <summary>The track's value at <paramref name="time"/> (scene seconds), or
    /// null without keys.</summary>
    public double? ValueAt(double time) => Keys.Count == 0 ? null : ToTrack().Evaluate(time);
}

/// <summary>Which lane a timeline row is (#2078).</summary>
public enum SceneLaneKind
{
    Ruler,
    Shots,
    Camera,
    Global,
    AddGlobal,
    Audio,
    AudioBinding,
}

/// <summary>One timeline row: its label column entry and its height, shared by
/// the label list and the timeline canvas so the two stay aligned.</summary>
public sealed class SceneTimelineLane : ReactiveObject
{
    public SceneTimelineLane(SceneLaneKind kind, string title, string hint, object? item = null)
    {
        Kind = kind;
        _title = title;
        _hint = hint;
        Item = item;
    }

    public SceneLaneKind Kind { get; }

    /// <summary>The global track or audio track this lane shows (null otherwise).</summary>
    public object? Item { get; }

    private string _title;
    public string Title { get => _title; set => this.RaiseAndSetIfChanged(ref _title, value); }

    private string _hint;
    public string Hint { get => _hint; set => this.RaiseAndSetIfChanged(ref _hint, value); }

    /// <summary>Row height, pixels.</summary>
    public double Height => HeightOf(Kind);

    public bool IsGlobal => Kind == SceneLaneKind.Global;
    public bool IsAddGlobal => Kind == SceneLaneKind.AddGlobal;

    public static double HeightOf(SceneLaneKind kind) => kind switch
    {
        SceneLaneKind.Ruler => 22,
        SceneLaneKind.Shots => 62,
        SceneLaneKind.Camera => 30,
        SceneLaneKind.Global => 34,
        SceneLaneKind.AddGlobal => 28,
        SceneLaneKind.Audio => 40,
        _ => 30,
    };
}

/// <summary>A shot's place on the timeline (from <see cref="SceneTimeline"/>).</summary>
public readonly record struct SceneShotSlot(SceneShotRowViewModel Row, int Index, double Start, double Duration, double TransitionSeconds)
{
    public double End => Start + Duration;
}

/// <summary>"Add to timeline" library tabs.</summary>
public enum SceneLibraryTab
{
    Regions,
    Themes,
    Animations,
}

/// <summary>A card in the "Add to timeline" library.</summary>
public sealed class SceneLibraryItem : ReactiveObject
{
    private readonly AssetRowViewModel? _row;

    public SceneLibraryItem(SceneLibraryTab tab, string name, AssetRowViewModel? row = null)
    {
        Tab = tab;
        Name = name;
        _row = row;
        if (row != null)
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(AssetRowViewModel.Thumbnail) or nameof(AssetRowViewModel.HasThumbnail))
                {
                    this.RaisePropertyChanged(nameof(Thumbnail));
                    this.RaisePropertyChanged(nameof(HasThumbnail));
                }
            };
    }

    public SceneLibraryTab Tab { get; }
    public string Name { get; }
    public global::Avalonia.Media.Imaging.Bitmap? Thumbnail => _row?.Thumbnail;
    public bool HasThumbnail => _row?.HasThumbnail ?? false;
    public bool HasNoThumbnail => !HasThumbnail;
}

/// <summary>What the editor asks the shell to play (#2078).</summary>
public sealed record ScenePlaybackRequest(SceneData Scene, double StartAt, double LoopStart, double LoopEnd, bool Draft);

public sealed partial class SceneEditorViewModel
{
    // ── Init / hooks called from the main file ──────────────────────────────

    private void InitTimeline()
    {
        GlobalTracks = new ObservableCollection<SceneGlobalTrackRowViewModel>();
        Lanes = new ObservableCollection<SceneTimelineLane>();
        LibraryItems = new ObservableCollection<SceneLibraryItem>();
        GlobalTracks.CollectionChanged += (_, _) => RebuildLanes();
        AudioTracks.CollectionChanged += (_, _) => RebuildLanes();

        PlayPauseCommand = ReactiveCommand.Create(PlayPause);
        StopPlaybackCommand = ReactiveCommand.Create(StopPlayback);
        RenderVideoCommand = ReactiveCommand.Create(() => RenderVideoRequested?.Invoke(this, EventArgs.Empty));
        EditCameraPathCommand = ReactiveCommand.Create(() =>
        {
            if (SelectedShot is { Supports3DCamera: true } row) DrawCameraPathRequested?.Invoke(this, row);
            else if (SelectedShot is { Supports2DCamera: true } row2) EditZoomPathRequested?.Invoke(this, row2);   // #2193
        });
        CaptureViewAsKeyCommand = ReactiveCommand.Create(() => { if (SelectedShot is { } row) CaptureCameraKey(row); });
        RemoveSelectedKeyCommand = ReactiveCommand.Create(RemoveSelectedKey);
        DuplicateShotCommand = ReactiveCommand.Create(DuplicateSelectedShot);
        RemoveSelectedShotCommand = ReactiveCommand.Create(() => { if (SelectedShot is { } row) RemoveShot(row); });
        ZoomToFitCommand = ReactiveCommand.Create(() => FitRequested?.Invoke(this, EventArgs.Empty));
        RebuildLanes();
        RefreshLibrary();
    }

    // Called from FieldChanged / load paths.
    private void TimelineEdited(bool dirty)
    {
        if (dirty) IsDirty = true;
        this.RaisePropertyChanged(nameof(TotalSeconds));
        this.RaisePropertyChanged(nameof(TimeText));
        this.RaisePropertyChanged(nameof(CameraSummary));
        this.RaisePropertyChanged(nameof(PreviewLabel));
        TimelineChanged?.Invoke(this, EventArgs.Empty);
    }

    private void LoadGlobalTracks(IEnumerable<SceneGlobalTrack>? tracks)
    {
        GlobalTracks.Clear();
        if (tracks == null) return;
        foreach (var t in tracks)
            if (t != null) GlobalTracks.Add(new SceneGlobalTrackRowViewModel(t, FieldChanged, RemoveGlobalTrack));
    }

    // ── Events ──────────────────────────────────────────────────────────────

    /// <summary>Lanes, clips or keys changed: the timeline redraws.</summary>
    public event EventHandler? TimelineChanged;

    /// <summary>"Zoom to fit" was pressed (the timeline control fits the scene).</summary>
    public event EventHandler? FitRequested;

    /// <summary>"Render video…": the view opens the render window.</summary>
    public event EventHandler? RenderVideoRequested;

    /// <summary>Play the scene from the playhead (optionally looping a range).</summary>
    public event EventHandler<ScenePlaybackRequest>? PlayFromRequested;

    /// <summary>The playhead was moved while stopped: show that moment of the scene.</summary>
    public event EventHandler<(SceneData Scene, double Time)>? SeekRequested;

    /// <summary>Draft / Full preview changed while playing.</summary>
    public event EventHandler<bool>? PreviewDraftChanged;

    // ── Lanes ────────────────────────────────────────────────────────────────

    public ObservableCollection<SceneTimelineLane> Lanes { get; private set; } = null!;

    public ObservableCollection<SceneGlobalTrackRowViewModel> GlobalTracks { get; private set; } = null!;

    private void RebuildLanes()
    {
        if (Lanes == null) return;
        Lanes.Clear();
        Lanes.Add(new SceneTimelineLane(SceneLaneKind.Ruler, "time", ""));
        Lanes.Add(new SceneTimelineLane(SceneLaneKind.Shots, "Shots", "drag to reorder · edges set duration · stripes = transition"));
        Lanes.Add(new SceneTimelineLane(SceneLaneKind.Camera, "Camera", "keys of the selected shot"));
        foreach (var g in GlobalTracks)
            Lanes.Add(new SceneTimelineLane(SceneLaneKind.Global, g.Label, "global track", g));
        Lanes.Add(new SceneTimelineLane(SceneLaneKind.AddGlobal, "+ Global track", ""));
        Lanes.Add(new SceneTimelineLane(SceneLaneKind.Audio, "Audio", AudioLaneHint));
        foreach (var a in AudioTracks)
            Lanes.Add(new SceneTimelineLane(SceneLaneKind.AudioBinding, $"Audio → {GlobalTargetLabel(a.Target)}", BindingHint(a), a));
        this.RaisePropertyChanged(nameof(AvailableGlobalTargets));
        this.RaisePropertyChanged(nameof(CanAddGlobalTrack));
        TimelineChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string BindingHint(SceneAudioTrackRowViewModel a)
        => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{a.Source.ToString().ToLowerInvariant()} · gain {a.Gain:0.##}");

    /// <summary>Refresh the audio-binding lane labels (after a binding edit).</summary>
    private void RefreshBindingLanes()
    {
        if (Lanes == null) return;
        foreach (var lane in Lanes)
            if (lane.Item is SceneAudioTrackRowViewModel a)
            {
                lane.Title = $"Audio → {GlobalTargetLabel(a.Target)}";
                lane.Hint = BindingHint(a);
            }
    }

    // ── Shot slots ───────────────────────────────────────────────────────────

    /// <summary>Where each playable shot sits (SceneTimeline rules: a shot with no
    /// length takes no time; a shot's transition is its opening window).</summary>
    public IReadOnlyList<SceneShotSlot> ShotSlots()
    {
        var scene = new SceneData();
        foreach (var r in Shots)
            scene.Shots.Add(new SceneShot { DurationSeconds = r.DurationSeconds, Transition = r.Transition, TransitionSeconds = r.TransitionSeconds });
        var tl = SceneTimeline.Build(scene);
        var list = new List<SceneShotSlot>(tl.Entries.Count);
        foreach (var e in tl.Entries)
            list.Add(new SceneShotSlot(Shots[e.OriginalIndex], e.OriginalIndex, e.StartTime, e.Duration, e.TransitionSeconds));
        return list;
    }

    /// <summary>The scene's length, seconds.</summary>
    public double TotalSeconds
    {
        get
        {
            double t = 0;
            foreach (var s in Shots) if (s.DurationSeconds > 0) t += s.DurationSeconds;
            return t;
        }
    }

    /// <summary>The slot of <paramref name="row"/>, or null when it takes no time.</summary>
    public SceneShotSlot? SlotOf(SceneShotRowViewModel? row)
    {
        if (row == null) return null;
        foreach (var s in ShotSlots()) if (ReferenceEquals(s.Row, row)) return s;
        return null;
    }

    /// <summary>The shot playing at <paramref name="time"/> (scene seconds).</summary>
    public SceneShotSlot? SlotAt(double time)
    {
        var slots = ShotSlots();
        if (slots.Count == 0) return null;
        foreach (var s in slots) if (time < s.End) return s;
        return slots[^1];
    }

    // ── Timeline edits (the timeline control calls these) ───────────────────

    /// <summary>Snap step for drags, seconds.</summary>
    public const double SnapSeconds = 0.1;

    /// <summary>Shortest shot a drag can make, seconds.</summary>
    public const double MinShotSeconds = 0.1;

    public static double Snap(double seconds) => Math.Round(seconds / SnapSeconds) * SnapSeconds;

    /// <summary>Move <paramref name="row"/> to position <paramref name="index"/>
    /// in the shot list (drag to reorder).</summary>
    public void MoveShot(SceneShotRowViewModel row, int index)
    {
        int from = Shots.IndexOf(row);
        if (from < 0) return;
        index = Math.Clamp(index, 0, Shots.Count - 1);
        if (index == from) return;
        Shots.Move(from, index);
        FieldChanged();
    }

    /// <summary>Drag a clip's right edge: the shot's length.</summary>
    public void SetShotDuration(SceneShotRowViewModel row, double seconds)
    {
        double d = Math.Max(MinShotSeconds, Snap(seconds));
        if (Math.Abs(row.DurationSeconds - d) < 1e-9) return;
        row.DurationSeconds = d;
        if (row.TransitionSeconds > d) row.TransitionSeconds = d;
    }

    /// <summary>Drag a clip's transition stripes: how long it blends in from the
    /// shot before. A cut becomes a crossfade when given a length.</summary>
    public void SetShotTransition(SceneShotRowViewModel row, double seconds)
    {
        double t = Math.Clamp(Snap(seconds), 0, Math.Max(0, row.DurationSeconds));
        if (t > 0 && row.Transition == SceneTransitionKind.Cut) row.Transition = SceneTransitionKind.Crossfade;
        if (Math.Abs(row.TransitionSeconds - t) < 1e-9) return;
        row.TransitionSeconds = t;
    }

    /// <summary>Drag a camera key along the Camera lane (shot seconds).</summary>
    public void RetimeCameraKey(SceneShotRowViewModel row, CameraKeyRowViewModel key, double localSeconds)
    {
        double t = Math.Clamp(Snap(localSeconds), 0, Math.Max(0, row.DurationSeconds));
        if (Math.Abs(key.Time - t) > 1e-9) key.Time = t;
        SortCameraKeys(row);
    }

    private static void SortCameraKeys(SceneShotRowViewModel row)
    {
        var sorted = row.CameraKeys.OrderBy(k => k.Time).ToList();
        for (int i = 0; i < sorted.Count; i++)
        {
            int at = row.CameraKeys.IndexOf(sorted[i]);
            if (at != i) row.CameraKeys.Move(at, i);
        }
    }

    /// <summary>Add a camera key at <paramref name="localSeconds"/> into the shot,
    /// on the path the keys already make there (a fresh key does not move it).</summary>
    public CameraKeyRowViewModel? AddCameraKeyAt(SceneShotRowViewModel row, double localSeconds)
    {
        if (!row.Supports3DCamera) return null;
        double t = Math.Clamp(Snap(localSeconds), 0, Math.Max(0, row.DurationSeconds));
        var key = row.AddCameraKeyAtTime(t);
        SortCameraKeys(row);
        SelectCameraKey(row, key);
        return key;
    }

    /// <summary>#2224 — add a 2D key on a 2-D shot's Camera lane at
    /// <paramref name="localSeconds"/>, on the zoom the keys already play there.
    /// Null for a shot without 2D camera or with no 2D keys yet.</summary>
    public View2DKeyRowViewModel? AddCamera2DKeyAt(SceneShotRowViewModel row, double localSeconds)
    {
        if (!row.Supports2DCamera) return null;
        double t = Math.Clamp(Snap(localSeconds), 0, Math.Max(0, row.DurationSeconds));
        if (row.AddView2DKeyAtTime(t) is not { } key) return null;
        SelectCamera2DKey(row, key);
        return key;
    }

    /// <summary>#2224 — drag a 2D key along the Camera lane (shot seconds).</summary>
    public void RetimeCamera2DKey(SceneShotRowViewModel row, View2DKeyRowViewModel key, double localSeconds)
    {
        double t = Math.Clamp(Snap(localSeconds), 0, Math.Max(0, row.DurationSeconds));
        if (Math.Abs(key.Time - t) > 1e-9) key.Time = t;
        row.SortView2DKeys();
    }

    /// <summary>Add a key to <paramref name="track"/> at <paramref name="time"/>
    /// (scene seconds) holding the track's current value there (or
    /// <paramref name="value"/> when given).</summary>
    public SceneGlobalKeyRowViewModel AddGlobalKeyAt(SceneGlobalTrackRowViewModel track, double time, double? value = null)
    {
        double t = Math.Max(0, Snap(time));
        double v = value ?? track.ValueAt(t) ?? GlobalTargetDefault(track.Target);
        var key = new SceneGlobalKeyRowViewModel(new SceneGlobalKey(t, v), FieldChanged);
        track.Keys.Add(key);
        track.SortKeys();
        SelectGlobalKey(track, key);
        FieldChanged();
        return key;
    }

    /// <summary>Drag a global-track key (time and value).</summary>
    public void MoveGlobalKey(SceneGlobalTrackRowViewModel track, SceneGlobalKeyRowViewModel key, double time, double value)
    {
        double t = Math.Max(0, Snap(time));
        if (Math.Abs(key.Time - t) > 1e-9) key.Time = t;
        if (Math.Abs(key.Value - value) > 1e-12) key.Value = Math.Round(value, 4);
        track.SortKeys();
    }

    /// <summary>Remove the selected camera key or global-track key.</summary>
    public void RemoveSelectedKey()
    {
        if (SelectedCamera2DKey is { } k2 && SelectedShot is { } row2 && row2.Camera2DKeys.Contains(k2))
        {
            k2.RemoveCommand.Execute().Subscribe();
            SelectedCamera2DKey = null;
            return;
        }
        if (SelectedCameraKey is { } ck && SelectedShot is { } row && row.CameraKeys.Contains(ck))
        {
            ck.RemoveCommand.Execute().Subscribe();
            SelectedCameraKey = null;
            return;
        }
        if (SelectedGlobalKey is { } gk && SelectedGlobalTrack is { } tr && tr.Keys.Remove(gk))
        {
            SelectedGlobalKey = null;
            FieldChanged();
        }
    }

    // ── Global tracks ────────────────────────────────────────────────────────

    /// <summary>Targets that have no track yet ("+ Global track" menu).</summary>
    public IReadOnlyList<SceneGlobalTarget> AvailableGlobalTargets
        => Enum.GetValues<SceneGlobalTarget>().Where(t => GlobalTracks.All(g => g.Target != t)).ToList();

    public bool CanAddGlobalTrack => AvailableGlobalTargets.Count > 0;

    /// <summary>Add a track for <paramref name="target"/>: two keys holding the
    /// look's default value at the scene's start and end, ready to shape.</summary>
    public SceneGlobalTrackRowViewModel AddGlobalTrack(SceneGlobalTarget target)
    {
        var existing = GlobalTracks.FirstOrDefault(g => g.Target == target);
        if (existing != null) return existing;
        double v = GlobalTargetDefault(target);
        var track = new SceneGlobalTrack { Target = target };
        track.Add(new SceneGlobalKey(0, v));
        double end = TotalSeconds;
        if (end > 0) track.Add(new SceneGlobalKey(Snap(end), v));
        var row = new SceneGlobalTrackRowViewModel(track, FieldChanged, RemoveGlobalTrack);
        GlobalTracks.Add(row);
        SelectedGlobalTrack = row;
        FieldChanged();
        return row;
    }

    public void RemoveGlobalTrack(SceneGlobalTrackRowViewModel row)
    {
        if (!GlobalTracks.Remove(row)) return;
        if (ReferenceEquals(SelectedGlobalTrack, row)) { SelectedGlobalTrack = null; SelectedGlobalKey = null; }
        FieldChanged();
    }

    /// <summary>The look's default value (Lighting &amp; FX defaults).</summary>
    public static double GlobalTargetDefault(SceneGlobalTarget target)
        => SceneGlobalBinding.Read(new FractalParameters { Lighting = LightingFxData.CreateDefault() }, target);

    public static string GlobalTargetLabel(SceneGlobalTarget target) => target switch
    {
        SceneGlobalTarget.Exposure => "Exposure",
        SceneGlobalTarget.BloomStrength => "Bloom strength",
        SceneGlobalTarget.BloomThreshold => "Bloom threshold",
        SceneGlobalTarget.Vignette => "Vignette",
        SceneGlobalTarget.ChromaticAberration => "Chromatic aberration",
        _ => target.ToString(),
    };

    /// <summary>The range a global lane draws before keys widen it.</summary>
    public static (double Min, double Max) GlobalTargetRange(SceneGlobalTarget target) => target switch
    {
        SceneGlobalTarget.Exposure => (0, 2),
        SceneGlobalTarget.BloomThreshold => (0, 2),
        SceneGlobalTarget.ChromaticAberration => (0, 4),
        _ => (0, 1),
    };

    // ── Selection + inspector ────────────────────────────────────────────────

    private int _inspectorTab;
    /// <summary>0 = Shot, 1 = Key, 2 = Scene.</summary>
    public int InspectorTab
    {
        get => _inspectorTab;
        set => this.RaiseAndSetIfChanged(ref _inspectorTab, Math.Clamp(value, 0, 2));
    }

    private CameraKeyRowViewModel? _selectedCameraKey;
    public CameraKeyRowViewModel? SelectedCameraKey
    {
        get => _selectedCameraKey;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedCameraKey, value);
            RaiseKeySelection();
        }
    }

    private View2DKeyRowViewModel? _selectedCamera2DKey;
    /// <summary>#2224 — the 2D key picked on a 2-D shot's Camera lane (edited in the
    /// shot's Camera (2D) section, so the Shot tab stays in front).</summary>
    public View2DKeyRowViewModel? SelectedCamera2DKey
    {
        get => _selectedCamera2DKey;
        set { this.RaiseAndSetIfChanged(ref _selectedCamera2DKey, value); RaiseKeySelection(); }
    }

    private SceneGlobalTrackRowViewModel? _selectedGlobalTrack;
    public SceneGlobalTrackRowViewModel? SelectedGlobalTrack
    {
        get => _selectedGlobalTrack;
        set { this.RaiseAndSetIfChanged(ref _selectedGlobalTrack, value); RaiseKeySelection(); }
    }

    private SceneGlobalKeyRowViewModel? _selectedGlobalKey;
    public SceneGlobalKeyRowViewModel? SelectedGlobalKey
    {
        get => _selectedGlobalKey;
        set { this.RaiseAndSetIfChanged(ref _selectedGlobalKey, value); RaiseKeySelection(); }
    }

    public bool HasSelectedCameraKey => _selectedCameraKey != null;
    public bool HasSelectedGlobalKey => _selectedGlobalKey != null && _selectedGlobalTrack != null;
    public bool HasNoSelectedKey => !HasSelectedCameraKey && !HasSelectedGlobalKey;
    public bool HasSelectedGlobalTrack => _selectedGlobalTrack != null;

    /// <summary>Key tab header: "Camera key" or "Track key".</summary>
    public string KeyTabHeader => HasSelectedGlobalKey && !HasSelectedCameraKey ? "Track key" : "Camera key";

    private void RaiseKeySelection()
    {
        this.RaisePropertyChanged(nameof(HasSelectedCameraKey));
        this.RaisePropertyChanged(nameof(HasSelectedGlobalKey));
        this.RaisePropertyChanged(nameof(HasNoSelectedKey));
        this.RaisePropertyChanged(nameof(HasSelectedGlobalTrack));
        this.RaisePropertyChanged(nameof(KeyTabHeader));
        TimelineChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Select a shot (clip click).</summary>
    public void SelectShot(SceneShotRowViewModel row)
    {
        if (!ReferenceEquals(SelectedShot, row)) { SelectedCameraKey = null; SelectedCamera2DKey = null; }
        SelectedShot = row;
        SelectedGlobalKey = null;
        InspectorTab = 0;
    }

    /// <summary>Select a camera key (diamond click).</summary>
    public void SelectCameraKey(SceneShotRowViewModel row, CameraKeyRowViewModel key)
    {
        SelectedShot = row;
        SelectedGlobalKey = null;
        SelectedCamera2DKey = null;
        SelectedCameraKey = key;
        InspectorTab = 1;
    }

    /// <summary>Select a global-track key (dot click).</summary>
    /// <summary>#2224 — select a 2D key (diamond click on a 2-D shot's lane).</summary>
    public void SelectCamera2DKey(SceneShotRowViewModel row, View2DKeyRowViewModel key)
    {
        SelectedShot = row;
        SelectedGlobalKey = null;
        SelectedCameraKey = null;
        SelectedCamera2DKey = key;
        InspectorTab = 0;
    }

    public void SelectGlobalKey(SceneGlobalTrackRowViewModel track, SceneGlobalKeyRowViewModel key)
    {
        SelectedCameraKey = null;
        SelectedCamera2DKey = null;
        SelectedGlobalTrack = track;
        SelectedGlobalKey = key;
        InspectorTab = 1;
    }

    /// <summary>"4 keys · Orbit · Catmull-Rom" under the shot's camera buttons.</summary>
    public string CameraSummary
    {
        get
        {
            if (SelectedShot is not { } row) return "";
            if (row.Supports2DCamera)   // #2188
            {
                int k = row.Camera2DKeys.Count;
                return k == 0
                    ? "No 2D keys: the shot holds its region's framing. Capture view as key or + Key to zoom."
                    : $"{k} 2D key{(k == 1 ? "" : "s")} · {InterpolationLabel(row.Camera2DInterpolation)}"
                      + " · on the Camera lane: double-click adds, drag retimes, Delete removes";
            }
            if (!row.Supports3DCamera) return "";
            int n = row.CameraKeys.Count;
            return n == 0
                ? "No keys yet: double-click the Camera lane, Capture view as key, or Edit camera path…"
                : $"{n} key{(n == 1 ? "" : "s")} · {row.MoveMode} · {InterpolationLabel(row.Interpolation)}";
        }
    }

    private static string InterpolationLabel(CameraInterpolation i) => i switch
    {
        CameraInterpolation.CatmullRom => "Catmull-Rom",
        _ => i.ToString(),
    };

    // ── Dirty ────────────────────────────────────────────────────────────────

    private bool _isDirty;
    /// <summary>Edited since the last load / save ("● edited").</summary>
    public bool IsDirty
    {
        get => _isDirty;
        private set => this.RaiseAndSetIfChanged(ref _isDirty, value);
    }

    // ── Playhead + transport ─────────────────────────────────────────────────

    private double _playhead;
    /// <summary>The playhead, scene seconds.</summary>
    public double PlayheadSeconds
    {
        get => _playhead;
        private set
        {
            double v = Math.Clamp(value, 0, Math.Max(0, TotalSeconds));
            if (Math.Abs(v - _playhead) < 1e-9) return;
            this.RaiseAndSetIfChanged(ref _playhead, v);
            this.RaisePropertyChanged(nameof(TimeText));
            this.RaisePropertyChanged(nameof(PreviewLabel));
            TimelineChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The user moved the playhead (ruler click / drag). While stopped
    /// the live view shows that moment once <paramref name="commit"/> is true
    /// (drag released); while playing, playback restarts from there.</summary>
    public void Scrub(double seconds, bool commit)
    {
        PlayheadSeconds = seconds;
        if (!commit) return;
        if (IsPlaying) PlayFrom(PlayheadSeconds);
        else if (TotalSeconds > 0) SeekRequested?.Invoke(this, (BuildData(), PlayheadSeconds));
    }

    private bool _isPlaying;
    public bool IsPlaying
    {
        get => _isPlaying;
        private set
        {
            this.RaiseAndSetIfChanged(ref _isPlaying, value);
            this.RaisePropertyChanged(nameof(PlayButtonText));
        }
    }

    public string PlayButtonText => _isPlaying ? "❚❚" : "▶";

    private bool _loopShot;
    /// <summary>Loop the selected shot instead of the whole scene.</summary>
    public bool LoopShot
    {
        get => _loopShot;
        set
        {
            if (_loopShot == value) return;
            this.RaiseAndSetIfChanged(ref _loopShot, value);
            if (IsPlaying) PlayFrom(PlayheadSeconds);
        }
    }

    private bool _previewDraft;
    /// <summary>Draft preview: show each frame's fast first pass only while
    /// playing (smoother, softer). Full (default): every frame refines.</summary>
    public bool PreviewDraft
    {
        get => _previewDraft;
        set
        {
            if (_previewDraft == value) return;
            this.RaiseAndSetIfChanged(ref _previewDraft, value);
            this.RaisePropertyChanged(nameof(PreviewFull));
            PreviewDraftChanged?.Invoke(this, value);
        }
    }

    public bool PreviewFull
    {
        get => !_previewDraft;
        set => PreviewDraft = !value;
    }

    /// <summary>"00:33.0 / 01:30.0".</summary>
    public string TimeText => $"{FormatClock(_playhead)} / {FormatClock(TotalSeconds)}";

    public static string FormatClock(double seconds)
    {
        if (!(seconds > 0)) seconds = 0;
        int m = (int)(seconds / 60);
        double s = seconds - m * 60;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{m:00}:{s:00.0}");
    }

    public ReactiveCommand<Unit, Unit> PlayPauseCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> StopPlaybackCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> RenderVideoCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> EditCameraPathCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> CaptureViewAsKeyCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> RemoveSelectedKeyCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> DuplicateShotCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> RemoveSelectedShotCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> ZoomToFitCommand { get; private set; } = null!;

    private void PlayPause()
    {
        if (IsPlaying)
        {
            // Pause: stop playback and hold the frame at the playhead.
            IsPlaying = false;
            StopPreviewRequested?.Invoke(this, EventArgs.Empty);
            if (TotalSeconds > 0) SeekRequested?.Invoke(this, (BuildData(), PlayheadSeconds));
            return;
        }
        double end = TotalSeconds;
        if (end <= 0) { Play(); return; }   // the shell explains an empty scene
        double start = PlayheadSeconds >= end - 1e-6 ? 0 : PlayheadSeconds;
        PlayFrom(start);
    }

    private void PlayFrom(double start)
    {
        ClearPreviewing();
        var (loopStart, loopEnd) = (0.0, TotalSeconds);
        if (LoopShot && SlotOf(SelectedShot) is { } slot)
        {
            (loopStart, loopEnd) = (slot.Start, slot.End);
            if (start < loopStart || start >= loopEnd) start = loopStart;
        }
        PlayheadSeconds = start;
        IsPlaying = true;
        PlayFromRequested?.Invoke(this, new ScenePlaybackRequest(BuildData(), start, loopStart, loopEnd, PreviewDraft));
    }

    private void StopPlayback()
    {
        IsPlaying = false;
        StopPreview();
        PlayheadSeconds = LoopShot && SlotOf(SelectedShot) is { } slot ? slot.Start : 0;
    }

    /// <summary>The shell's playback clock (scene seconds), each tick.</summary>
    public void OnPlaybackClock(double seconds)
    {
        if (!IsPlaying) return;
        PlayheadSeconds = seconds;
    }

    /// <summary>The shell stopped playback (another scene, the render window's
    /// Stop, a region jump).</summary>
    public void OnPlaybackStopped() => IsPlaying = false;

    /// <summary>"Preview: shot 2 · Mandelbulb" — the shot under the playhead.</summary>
    public string PreviewLabel
    {
        get
        {
            if (SlotAt(_playhead) is not { } slot) return "Preview: no shots";
            string name = string.IsNullOrWhiteSpace(slot.Row.Name) ? $"shot {slot.Index + 1}" : slot.Row.Name;
            return $"Preview: {name} · {slot.Row.FractalType}";
        }
    }

    // ── Preview overlays ─────────────────────────────────────────────────────

    private bool _showPathOverlay = true;
    /// <summary>Draw the shot's camera path over the preview.</summary>
    public bool ShowPathOverlay
    {
        get => _showPathOverlay;
        set { this.RaiseAndSetIfChanged(ref _showPathOverlay, value); TimelineChanged?.Invoke(this, EventArgs.Empty); }
    }

    private bool _showSafeFrame;
    /// <summary>Outline the export frame (its aspect) and the title-safe area.</summary>
    public bool ShowSafeFrame
    {
        get => _showSafeFrame;
        set { this.RaiseAndSetIfChanged(ref _showSafeFrame, value); TimelineChanged?.Invoke(this, EventArgs.Empty); }
    }

    /// <summary>The live view as the overlay needs it: its params, type and zoom.
    /// Set by the shell; null in tests without a live view.</summary>
    public Func<(FractalParameters Params, FractalType Type, double Zoom)?>? LiveViewInfo { get; set; }

    /// <summary>The camera path of the shot under the playhead (or the selected
    /// shot when stopped on another), projected through the live camera — empty
    /// unless the live view shows that shot's 3D type.</summary>
    public CameraPathOverlayResult BuildPathOverlay(double aspect)
    {
        if (!ShowPathOverlay || LiveViewInfo?.Invoke() is not { } live) return CameraPathOverlayResult.Empty;
        var row = SelectedShot ?? SlotAt(_playhead)?.Row;
        if (row is null || row.IsRelief3D || live.Type != row.FractalType) return CameraPathOverlayResult.Empty;
        var track = row.BuildCameraTrack();
        return track is null ? CameraPathOverlayResult.Empty : CameraPathOverlay.Build(track, row.FractalType, live.Params, live.Zoom, aspect);
    }

    /// <summary>Export frame aspect (width / height) for the safe-frame outline.</summary>
    public double ExportAspect => ExportHeight > 0 ? (double)ExportWidth / ExportHeight : 16.0 / 9.0;

    // ── Audio lanes ──────────────────────────────────────────────────────────

    /// <summary>Bakes the scene's audio file for the timeline. Set by the shell.</summary>
    public Func<string, CancellationToken, Task<SceneAudioEnvelope?>>? LoadAudioEnvelope { get; set; }

    private SceneAudioEnvelope? _audioEnvelope;
    public SceneAudioEnvelope? AudioEnvelope
    {
        get => _audioEnvelope;
        private set { this.RaiseAndSetIfChanged(ref _audioEnvelope, value); TimelineChanged?.Invoke(this, EventArgs.Empty); }
    }

    private string _audioLaneHint = "no audio file";
    public string AudioLaneHint
    {
        get => _audioLaneHint;
        private set
        {
            this.RaiseAndSetIfChanged(ref _audioLaneHint, value);
            if (Lanes != null)
                foreach (var l in Lanes) if (l.Kind == SceneLaneKind.Audio) l.Hint = value;
        }
    }

    private CancellationTokenSource? _audioCts;
    private string? _audioLoadedPath;

    /// <summary>(Re)load the waveform when the audio file changes.</summary>
    private async void ReloadAudioEnvelope()
    {
        string path = AudioFilePath ?? "";
        if (string.Equals(path, _audioLoadedPath, StringComparison.OrdinalIgnoreCase)) return;
        _audioLoadedPath = path;
        _audioCts?.Cancel();
        AudioEnvelope = null;
        if (string.IsNullOrWhiteSpace(path)) { AudioLaneHint = "no audio file"; return; }
        string file = System.IO.Path.GetFileName(path);
        if (LoadAudioEnvelope is not { } load) { AudioLaneHint = file; return; }
        var cts = new CancellationTokenSource();
        _audioCts = cts;
        AudioLaneHint = $"{file} · analysing…";
        try
        {
            var env = await load(path, cts.Token);
            if (cts.IsCancellationRequested) return;
            AudioEnvelope = env;
            AudioLaneHint = env == null ? $"{file} · no waveform (needs ffmpeg, or a .wav)" : file;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested) AudioLaneHint = $"{file} · {ex.Message}";
        }
    }

    // ── "Add to timeline" library ────────────────────────────────────────────

    /// <summary>The library's assets of one kind (thumbnails come with them). Set
    /// by the shell; without it the cards are names only.</summary>
    public Func<AssetKind, IEnumerable<AssetDescriptor>>? LibraryAssets
    {
        get => _libraryAssets;
        set { _libraryAssets = value; InvalidateLibraryCaches(); }
    }
    private Func<AssetKind, IEnumerable<AssetDescriptor>>? _libraryAssets;

    public ObservableCollection<SceneLibraryItem> LibraryItems { get; private set; } = null!;

    private SceneLibraryTab _libraryTab;
    public SceneLibraryTab LibraryTab
    {
        get => _libraryTab;
        set
        {
            if (_libraryTab == value) return;
            this.RaiseAndSetIfChanged(ref _libraryTab, value);
            this.RaisePropertyChanged(nameof(LibraryTabIndex));
            this.RaisePropertyChanged(nameof(LibraryHint));
            this.RaisePropertyChanged(nameof(LibraryRegionsTab));
            this.RaisePropertyChanged(nameof(LibraryThemesTab));
            this.RaisePropertyChanged(nameof(LibraryAnimationsTab));
            RefreshLibrary();
        }
    }

    // Tab chips (radio buttons).
    public bool LibraryRegionsTab { get => _libraryTab == SceneLibraryTab.Regions; set { if (value) LibraryTab = SceneLibraryTab.Regions; } }
    public bool LibraryThemesTab { get => _libraryTab == SceneLibraryTab.Themes; set { if (value) LibraryTab = SceneLibraryTab.Themes; } }
    public bool LibraryAnimationsTab { get => _libraryTab == SceneLibraryTab.Animations; set { if (value) LibraryTab = SceneLibraryTab.Animations; } }

    /// <summary>Tab strip index (0 Regions, 1 Themes, 2 Anims).</summary>
    public int LibraryTabIndex
    {
        get => (int)_libraryTab;
        set => LibraryTab = (SceneLibraryTab)Math.Clamp(value, 0, 2);
    }

    private string _librarySearch = "";
    public string LibrarySearch
    {
        get => _librarySearch;
        set { this.RaiseAndSetIfChanged(ref _librarySearch, value ?? ""); RefreshLibrary(); }
    }

    public string LibraryHint => _libraryTab == SceneLibraryTab.Regions
        ? "Drag a region onto the Shots lane to add a shot there (or double-click to add it at the end)."
        : "Drop on a shot to use it there (or double-click: the selected shot).";

    /// <summary>Re-read the library cards for the current tab and search.</summary>
    public void RefreshLibrary()
    {
        if (LibraryItems == null) return;
        LibraryItems.Clear();
        var kind = _libraryTab switch
        {
            SceneLibraryTab.Themes => AssetKind.ColorTheme,
            SceneLibraryTab.Animations => AssetKind.Animation,
            _ => AssetKind.Region,
        };
        string q = _librarySearch.Trim();
        bool Match(string n) => q.Length == 0 || n.Contains(q, StringComparison.OrdinalIgnoreCase);

        if (LibraryAssets is { } assets)
        {
            foreach (var d in assets(kind).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
                if (Match(d.Name)) LibraryItems.Add(new SceneLibraryItem(_libraryTab, d.Name, new AssetRowViewModel(d)));
            return;
        }
        IEnumerable<string> names = _libraryTab switch
        {
            SceneLibraryTab.Themes => _pickers.Themes(new ThemeComboSort()),
            SceneLibraryTab.Animations => _pickers.Animations,
            _ => _pickers.Regions(new RegionComboSort()),
        };
        foreach (var n in names)
            if (!ComboSort.IsHeader(n) && Match(n)) LibraryItems.Add(new SceneLibraryItem(_libraryTab, n));
    }

    /// <summary>A region dropped on the Shots lane (or double-clicked): a new shot
    /// for it at <paramref name="index"/> (-1 = the end).</summary>
    public SceneShotRowViewModel AddShotFromRegion(string region, int index = -1)
    {
        var row = NewShotRow();
        row.Name = region;
        row.SelectedRegion = region;
        if (index < 0 || index > Shots.Count) Shots.Add(row);
        else Shots.Insert(index, row);
        SelectShot(row);
        FieldChanged();
        return row;
    }

    /// <summary>A theme or animation dropped on a shot (or double-clicked: the
    /// selected shot).</summary>
    public bool AssignToShot(SceneShotRowViewModel? row, SceneLibraryTab tab, string name)
    {
        row ??= SelectedShot;
        if (row == null) return false;
        switch (tab)
        {
            case SceneLibraryTab.Themes:
                if (!row.ThemeNames.Contains(name)) return false;
                row.SelectedTheme = name;
                break;
            case SceneLibraryTab.Animations:
                if (!row.AnimationNames.Contains(name)) return false;
                row.SelectedAnimation = name;
                break;
            default:
                return false;
        }
        SelectShot(row);
        return true;
    }

    /// <summary>Double-click on a library card.</summary>
    public void ActivateLibraryItem(SceneLibraryItem item)
    {
        if (item.Tab == SceneLibraryTab.Regions) AddShotFromRegion(item.Name);
        else AssignToShot(SelectedShot, item.Tab, item.Name);
    }

    // ── Clip thumbnails ──────────────────────────────────────────────────────

    private readonly Dictionary<string, AssetRowViewModel?> _clipThumbs = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, AssetDescriptor>? _regionDescriptors;

    /// <summary>The picture of <paramref name="row"/>'s region (loads lazily; the
    /// timeline redraws when it arrives). Null without a region or a library.</summary>
    public global::Avalonia.Media.Imaging.Bitmap? ShotThumbnail(SceneShotRowViewModel row)
    {
        if (!row.HasRegion || LibraryAssets is not { } assets) return null;
        string name = row.SelectedRegion;
        if (!_clipThumbs.TryGetValue(name, out var thumb))
        {
            _regionDescriptors ??= assets(AssetKind.Region)
                .GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            thumb = _regionDescriptors.TryGetValue(name, out var d) ? new AssetRowViewModel(d) : null;
            if (thumb != null)
                thumb.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(AssetRowViewModel.Thumbnail)) TimelineChanged?.Invoke(this, EventArgs.Empty);
                };
            _clipThumbs[name] = thumb;
        }
        return thumb?.Thumbnail;
    }

    private void InvalidateLibraryCaches()
    {
        _clipThumbs.Clear();
        _regionDescriptors = null;
        RefreshLibrary();
    }

    // ── Shot helpers ─────────────────────────────────────────────────────────

    private void DuplicateSelectedShot()
    {
        if (SelectedShot is not { } src) return;
        var row = NewShotRow();
        row.Populate(src.ToShot());
        row.Name = string.IsNullOrWhiteSpace(src.Name) ? "" : src.Name + " copy";
        Shots.Insert(Shots.IndexOf(src) + 1, row);
        SelectShot(row);
        FieldChanged();
    }
}
