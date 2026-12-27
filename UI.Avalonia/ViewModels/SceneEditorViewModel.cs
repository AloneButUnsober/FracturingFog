// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/SceneEditorViewModel.cs
//
// Scene Engine Roadmap Phase S5. Editor VM for SceneData assets. Mirrors the
// AnimationEditorViewModel shape: load-existing / new-blank / revert / save /
// delete, plus a per-shot Preview that asks the shell to apply a shot to the
// live view. Persistence + the per-shot asset pickers route through
// IColorThemeService so the VM never references the Engine project (where
// SceneLibrary lives).
//
// A Scene is an ordered list of shots; each shot is one SceneShotRowViewModel
// (region / theme / animation / fractal-type / duration / transition, plus an
// optional keyframed orbit camera for the 3D types). Camera keys are edited
// numerically here (add / edit / delete). Pixel-drag of keyframe handles and
// the horizontal filmstrip's scrub bar are S8 polish — S5 ships the data-
// complete editor. Multi-shot sequenced playback with transitions is S6.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;

using FracturingFog;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Abstractions.Assets;
using FracturingFog.Audio;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering.Lighting;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>One keyframe row in a shot's camera track. Bound to the per-key row
/// in the .axaml. Removing routes back to the owning shot via the supplied
/// action.</summary>
public sealed class CameraKeyRowViewModel : ReactiveObject
{
    private readonly Action _onChanged;

    public CameraKeyRowViewModel(CameraKey key, Action onChanged, Action<CameraKeyRowViewModel> onRemove)
    {
        _onChanged = onChanged;
        _time = key.Time;
        _distance = key.State.Distance;
        _theta = key.State.Theta;
        _phi = key.State.Phi;
        _targetX = key.State.TargetX;   // #2077 — the rest of the pose survives an edit
        _targetY = key.State.TargetY;
        _targetZ = key.State.TargetZ;
        _roll = key.State.Roll;
        _fov = key.State.Fov;
        _ease = key.Ease;
        RemoveCommand = ReactiveCommand.Create(() => onRemove(this));
    }

    private static readonly IReadOnlyList<CameraEase> _easeKinds = Enum.GetValues<CameraEase>();
    /// <summary>The per-key ease options (D.1), for the key row's combo.</summary>
    public IReadOnlyList<CameraEase> EaseKinds => _easeKinds;

    private double _time;
    public double Time
    {
        get => _time;
        set { this.RaiseAndSetIfChanged(ref _time, value); _onChanged(); }
    }

    private double _distance;
    public double Distance
    {
        get => _distance;
        set { this.RaiseAndSetIfChanged(ref _distance, value); _onChanged(); }
    }

    private double _theta;
    public double Theta
    {
        get => _theta;
        set { this.RaiseAndSetIfChanged(ref _theta, value); _onChanged(); }
    }

    private double _phi;
    public double Phi
    {
        get => _phi;
        set { this.RaiseAndSetIfChanged(ref _phi, value); _onChanged(); }
    }

    // #2077 — look-at target (world units), roll (radians) and field of view
    // (degrees, 0 = the type's own). Defaults = the pre-#2077 origin orbit.
    private double _targetX, _targetY, _targetZ, _roll, _fov;
    public double TargetX
    {
        get => _targetX;
        set { this.RaiseAndSetIfChanged(ref _targetX, value); _onChanged(); }
    }
    public double TargetY
    {
        get => _targetY;
        set { this.RaiseAndSetIfChanged(ref _targetY, value); _onChanged(); }
    }
    public double TargetZ
    {
        get => _targetZ;
        set { this.RaiseAndSetIfChanged(ref _targetZ, value); _onChanged(); }
    }
    public double Roll
    {
        get => _roll;
        set { this.RaiseAndSetIfChanged(ref _roll, value); _onChanged(); }
    }
    public double Fov
    {
        get => _fov;
        set { this.RaiseAndSetIfChanged(ref _fov, Math.Clamp(value, 0.0, 170.0)); _onChanged(); }
    }

    /// <summary>#2077 — this key's pose (orbit, target, roll, field of view).</summary>
    public CameraState State => new(_distance, _theta, _phi)
    {
        TargetX = _targetX, TargetY = _targetY, TargetZ = _targetZ, Roll = _roll, Fov = _fov,
    };

    private CameraEase _ease;
    /// <summary>Time easing for the segment starting at this key (D.1).</summary>
    public CameraEase Ease
    {
        get => _ease;
        set { this.RaiseAndSetIfChanged(ref _ease, value); _onChanged(); }
    }

    public ReactiveCommand<Unit, Unit> RemoveCommand { get; }

    public CameraKey ToKey() => new(_time, State) { Ease = _ease };
}

/// <summary>#2188 — one key of a shot's 2D camera track: exact centre text, zoom
/// (any depth, as text), rotation and ease.</summary>
public sealed class View2DKeyRowViewModel : ReactiveObject
{
    private readonly Action _onChanged;

    public View2DKeyRowViewModel(View2DKey key, Action onChanged, Action<View2DKeyRowViewModel> onRemove)
    {
        _onChanged = onChanged;
        _time = key.Time;
        _centerX = key.CenterX;
        _centerY = key.CenterY;
        _zoomLog10 = key.ZoomLog10;
        _zoomText = FracturingFog.ViewState.ZoomLog.FormatLog10(key.ZoomLog10, 10);
        _rotationDeg = key.RotationDeg;
        _ease = key.Ease;
        RemoveCommand = ReactiveCommand.Create(() => onRemove(this));
    }

    private double _time;
    /// <summary>Seconds into the shot.</summary>
    public double Time
    {
        get => _time;
        set { this.RaiseAndSetIfChanged(ref _time, Math.Max(0, value)); _onChanged(); }
    }

    private string _centerX;
    /// <summary>Centre, real part (decimal text, any number of digits).</summary>
    public string CenterX
    {
        get => _centerX;
        set { this.RaiseAndSetIfChanged(ref _centerX, value?.Trim() ?? ""); this.RaisePropertyChanged(nameof(IsValid)); _onChanged(); }
    }

    private string _centerY;
    /// <summary>Centre, imaginary part.</summary>
    public string CenterY
    {
        get => _centerY;
        set { this.RaiseAndSetIfChanged(ref _centerY, value?.Trim() ?? ""); this.RaisePropertyChanged(nameof(IsValid)); _onChanged(); }
    }

    private double _zoomLog10;
    private string _zoomText;
    /// <summary>Zoom as text ("2.5E+40", "1e500"): read at any depth.</summary>
    public string ZoomText
    {
        get => _zoomText;
        set
        {
            this.RaiseAndSetIfChanged(ref _zoomText, value ?? "");
            if (FracturingFog.ViewState.ZoomLog.TryParse(value, out _, out double l)) _zoomLog10 = l;
            this.RaisePropertyChanged(nameof(IsValid));
            _onChanged();
        }
    }

    private double _rotationDeg;
    /// <summary>The picture's turn in degrees (positive = clockwise).</summary>
    public double RotationDeg
    {
        get => _rotationDeg;
        set { this.RaiseAndSetIfChanged(ref _rotationDeg, value); _onChanged(); }
    }

    private CameraEase _ease;
    public CameraEase Ease
    {
        get => _ease;
        set { this.RaiseAndSetIfChanged(ref _ease, value); _onChanged(); }
    }

    public IReadOnlyList<CameraEase> EaseKinds { get; } = Enum.GetValues<CameraEase>();

    /// <summary>False when the centre or zoom text can't be read (shown in yellow).</summary>
    public bool IsValid => FracturingFog.ViewState.ZoomLog.TryParse(_zoomText, out _, out _)
                           && View2DTrack.TryCentre(ToKey(), out _);

    public ReactiveCommand<Unit, Unit> RemoveCommand { get; }

    public View2DKey ToKey() => new()
    {
        Time = _time, CenterX = _centerX, CenterY = _centerY, ZoomLog10 = _zoomLog10,
        RotationDeg = _rotationDeg, Ease = _ease,
    };
}

/// <summary>One shot row in the editor's shots list. Carries the shot's
/// authored fields plus its optional camera track. Each row owns its picker
/// lists + sort state (#1054); the names come from a <see cref="ScenePickerSource"/>
/// shared by every row, which caches the default-sorted lists.</summary>
public sealed class SceneShotRowViewModel : ReactiveObject
{
    // Combo sentinels — empty region = render default params for the type;
    // empty theme / animation = the region's own. Combos can't bind a blank
    // string cleanly, so a display sentinel stands in for "none".
    public const string RegionNone = "(default params)";
    public const string ThemeNone = "(region default)";
    public const string AnimationNone = "(none)";
    /// <summary>Lighting combo sentinel — no per-shot lighting override, so the
    /// shot lights from its own region. Maps to no preset and no legacy region.</summary>
    public const string LightingNone = "(use shot's region)";

    // #1059 — Lighting combo items. Built-in and user presets can share a name,
    // so the kind is part of the display string (ASCII prefixes).
    public const string LightingBuiltInPrefix = "Built-in: ";
    public const string LightingUserPrefix = "Mine: ";
    /// <summary>Old scenes borrow another region's lighting (LightingRegionName);
    /// such a pick stays visible + selectable under this prefix until changed.</summary>
    public const string LightingLegacyRegionPrefix = "Region (legacy): ";
    /// <summary>Tone-map combo sentinel — inherit the region lighting's operator
    /// rather than pin one on the shot.</summary>
    public const string ToneMapInherit = "(region default)";

    private readonly Action _onChanged;
    private readonly ScenePickerSource _source;
    private readonly IReadOnlyList<FractalType> _allFractalTypes;
    private readonly Action<SceneEditAssetEventArgs> _onEditAsset;

    // #1054 — per-row sort / filter state behind each combo's right-click menu.
    private readonly RegionComboSort _regionSort = new();
    private readonly ThemeComboSort _themeSort = new();
    private MainViewModel.FractalTypeFilter _fractalFilter = MainViewModel.FractalTypeFilter.Default;

    public SceneShotRowViewModel(
        ScenePickerSource source,
        IReadOnlyList<FractalType> fractalTypes,
        IReadOnlyList<SceneTransitionKind> transitionKinds,
        Action onChanged,
        Action<SceneShotRowViewModel> onRemove,
        Action<SceneShotRowViewModel> onMoveUp,
        Action<SceneShotRowViewModel> onMoveDown,
        Action<SceneShotRowViewModel> onPreview,
        Action<SceneEditAssetEventArgs>? onEditAsset = null,
        Action<SceneShotRowViewModel>? onCaptureCameraKey = null,
        Action<SceneShotRowViewModel>? onDrawCameraPath = null,
        Action<SceneShotRowViewModel>? onCheckCameraPath = null,
        Action<SceneShotRowViewModel>? onCaptureView2DKey = null,
        Action<SceneShotRowViewModel>? onEditZoomPath = null)
    {
        _onChanged = onChanged;
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _allFractalTypes = fractalTypes;
        _onEditAsset = onEditAsset ?? (_ => { });
        TransitionKinds = transitionKinds;

        RemoveCommand    = ReactiveCommand.Create(() => onRemove(this));
        MoveUpCommand    = ReactiveCommand.Create(() => onMoveUp(this));
        MoveDownCommand  = ReactiveCommand.Create(() => onMoveDown(this));
        PreviewCommand   = ReactiveCommand.Create(() => onPreview(this));
        EditAnimationCommand = ReactiveCommand.Create(() => _onEditAsset(new SceneEditAssetEventArgs(AssetKind.Animation, SelectedAnimationName)));
        EditLightingCommand = ReactiveCommand.Create(EditLighting);
        AddCameraKeyCommand = ReactiveCommand.Create(AddCameraKey);
        CaptureCameraKeyCommand = ReactiveCommand.Create(() => onCaptureCameraKey?.Invoke(this));
        DrawCameraPathCommand = ReactiveCommand.Create(() => onDrawCameraPath?.Invoke(this));
        CheckCameraPathCommand = ReactiveCommand.Create(() => onCheckCameraPath?.Invoke(this));

        CameraKeys = new ObservableCollection<CameraKeyRowViewModel>();
        Camera2DKeys = new ObservableCollection<View2DKeyRowViewModel>();   // #2188
        CaptureView2DKeyCommand = ReactiveCommand.Create(() => onCaptureView2DKey?.Invoke(this));
        AddView2DKeyCommand = ReactiveCommand.Create(AddView2DKey);
        EditZoomPathCommand = ReactiveCommand.Create(() => onEditZoomPath?.Invoke(this));   // #2193

        RegionMenu = BuildRegionMenu;
        LightingMenu = BuildLightingMenu;
        ThemeMenu = BuildThemeMenu;
        AnimationMenu = BuildAnimationMenu;
        FractalTypeMenu = BuildFractalTypeMenu;

        RebuildPickers();
    }

    // ── Picker sources (#1054 per-row, #1057 refreshable) ────────────────────
    private IReadOnlyList<string> _regionNames = Array.Empty<string>();
    private IReadOnlyList<string> _themeNames = Array.Empty<string>();
    private IReadOnlyList<string> _animationNames = Array.Empty<string>();
    private IReadOnlyList<string> _lightingOptions = Array.Empty<string>();
    private IReadOnlyList<FractalType> _fractalTypes = Array.Empty<FractalType>();

    public IReadOnlyList<string> RegionNames => _regionNames;
    public IReadOnlyList<string> ThemeNames => _themeNames;
    public IReadOnlyList<string> AnimationNames => _animationNames;
    /// <summary>#1059 — Lighting combo items: <see cref="LightingNone"/>, then the
    /// built-in presets (catalogue order), then the user's presets (A–Z), plus a
    /// legacy region borrow when the shot still carries one.</summary>
    public IReadOnlyList<string> LightingOptions => _lightingOptions;
    /// <summary>Fractal types under this row's filter (right-click menu).</summary>
    public IReadOnlyList<FractalType> FractalTypes => _fractalTypes;

    // Right-click menu builders, bound through ComboSortMenu.MenuSource.
    public Func<IReadOnlyList<ComboMenuItem>> RegionMenu { get; }
    public Func<IReadOnlyList<ComboMenuItem>> LightingMenu { get; }
    public Func<IReadOnlyList<ComboMenuItem>> ThemeMenu { get; }
    public Func<IReadOnlyList<ComboMenuItem>> AnimationMenu { get; }
    public Func<IReadOnlyList<ComboMenuItem>> FractalTypeMenu { get; }

    /// <summary>#1057 — re-pull every picker list after a library change (the
    /// shared source was invalidated by the editor), keeping each selection that
    /// still exists and falling back to the "none" sentinel for a deleted one.</summary>
    public void RefreshPickers()
    {
        if (!IsSentinel(_selectedRegion, RegionNone) && !_source.RegionExists(_selectedRegion))
            _selectedRegion = RegionNone;
        if (!LightingPickExists(_selectedLighting)) _selectedLighting = LightingNone;
        if (!IsSentinel(_selectedTheme, ThemeNone) && !_source.ThemeExists(_selectedTheme))
            _selectedTheme = ThemeNone;
        if (!IsSentinel(_selectedAnimation, AnimationNone) && !_source.Animations.Contains(_selectedAnimation))
            _selectedAnimation = AnimationNone;
        RebuildPickers();
        SyncFromRegion();
    }

    // Rebuild each list from its sort state. ItemsSource is raised before the
    // selection so the combo re-selects against the new list (the selection
    // setters ignore the transient null a combo pushes during the swap). A
    // selection the current sort/filter hides — not deleted, just filtered — is
    // appended so the combo never goes blank and the pick is never lost.
    private void RebuildPickers()
    {
        RebuildRegions(); RebuildLighting(); RebuildThemes(); RebuildAnimations(); RebuildFractalTypes();
    }

    private void RebuildRegions()
    {
        _regionNames = WithSentinel(RegionNone, _source.Regions(_regionSort), _selectedRegion);
        RaiseList(nameof(RegionNames), nameof(SelectedRegion));
    }

    private void RebuildLighting()
    {
        var items = new List<string> { LightingNone };
        foreach (var p in FracturingFog.Rendering.Lighting.VolumetricFxPresets.All)
            items.Add(LightingBuiltInPrefix + p.Name);
        foreach (var n in _source.UserLightingPresets) items.Add(LightingUserPrefix + n);
        if (!IsSentinel(_selectedLighting, LightingNone) && !items.Contains(_selectedLighting))
            items.Add(_selectedLighting); // legacy region borrow (or a pick refreshed away)
        _lightingOptions = items;
        RaiseList(nameof(LightingOptions), nameof(SelectedLighting));
    }

    // Does the item still name something that exists?
    private bool LightingPickExists(string item)
    {
        if (IsSentinel(item, LightingNone)) return true;
        if (item.StartsWith(LightingBuiltInPrefix, StringComparison.Ordinal))
            return SceneShotLighting.IsBuiltIn(item[LightingBuiltInPrefix.Length..]);
        if (item.StartsWith(LightingUserPrefix, StringComparison.Ordinal))
            return _source.UserLightingPresets.Contains(item[LightingUserPrefix.Length..]);
        if (item.StartsWith(LightingLegacyRegionPrefix, StringComparison.Ordinal))
            return _source.RegionExists(item[LightingLegacyRegionPrefix.Length..]);
        return false;
    }

    /// <summary>#1059 / #1060 — what the Lighting combo currently picks.</summary>
    public (string? PresetName, bool BuiltIn, string? LegacyRegion) LightingPick
    {
        get
        {
            var item = _selectedLighting;
            if (item.StartsWith(LightingBuiltInPrefix, StringComparison.Ordinal))
                return (item[LightingBuiltInPrefix.Length..], true, null);
            if (item.StartsWith(LightingUserPrefix, StringComparison.Ordinal))
                return (item[LightingUserPrefix.Length..], false, null);
            if (item.StartsWith(LightingLegacyRegionPrefix, StringComparison.Ordinal))
                return (null, false, item[LightingLegacyRegionPrefix.Length..]);
            return (null, false, null);
        }
    }

    private void RebuildThemes()
    {
        _themeNames = WithSentinel(ThemeNone, _source.Themes(_themeSort), _selectedTheme);
        RaiseList(nameof(ThemeNames), nameof(SelectedTheme));
    }

    private void RebuildAnimations()
    {
        _animationNames = WithSentinel(AnimationNone, _source.Animations, _selectedAnimation);
        RaiseList(nameof(AnimationNames), nameof(SelectedAnimation));
    }

    private void RebuildFractalTypes()
    {
        var list = _allFractalTypes
            .Where(t => MainViewModel.MatchesFractalFilter(t, _fractalFilter))
            .ToList();
        if (!list.Contains(_fractalType)) list.Add(_fractalType);
        _fractalTypes = list;
        RaiseList(nameof(FractalTypes), nameof(FractalType));
    }

    private void RaiseList(string listName, string selectionName)
    {
        this.RaisePropertyChanged(listName);
        this.RaisePropertyChanged(selectionName);
    }

    private static List<string> WithSentinel(string sentinel, IReadOnlyList<string> names, string current)
    {
        var list = new List<string>(names.Count + 2) { sentinel };
        list.AddRange(names);
        if (!IsSentinel(current, sentinel) && !list.Contains(current)) list.Add(current);
        return list;
    }

    private static bool IsSentinel(string value, string sentinel)
        => string.Equals(value, sentinel, StringComparison.Ordinal);

    // ── Right-click menus (#1054) ────────────────────────────────────────────
    // Same entries as the toolbar / Control Center combos: an "Edit …" row for
    // the picked asset, then that combo's sort / filter modes.

    private IReadOnlyList<ComboMenuItem> BuildRegionMenu()
        => WithEdit("Edit region…", AssetKind.Region, SelectedRegionName,
            _regionSort.BuildMenu(RebuildRegions));

    private IReadOnlyList<ComboMenuItem> BuildLightingMenu()
    {
        var (preset, _, legacy) = LightingPick;
        if (legacy != null)
            return WithEdit("Edit region…", AssetKind.Region, legacy, Array.Empty<ComboMenuItem>());
        return preset == null
            ? Array.Empty<ComboMenuItem>()
            : new[] { ComboMenuItem.Item("Edit preset…", false, EditLighting) };
    }

    // #1060 — open the Lighting & FX dialog on this shot's preset (or a legacy
    // region in the Region Editor). No pick → just open the dialog.
    private void EditLighting()
    {
        var (preset, builtIn, legacy) = LightingPick;
        if (legacy != null) { _onEditAsset(new SceneEditAssetEventArgs(AssetKind.Region, legacy)); return; }
        _onEditAsset(new SceneEditAssetEventArgs(AssetKind.LightingFx, preset, builtIn));
    }

    private IReadOnlyList<ComboMenuItem> BuildThemeMenu()
        => WithEdit("Edit theme…", AssetKind.ColorTheme, SelectedThemeName,
            _themeSort.BuildMenu(_source.Service, RebuildThemes));

    private IReadOnlyList<ComboMenuItem> BuildAnimationMenu()
        => WithEdit("Edit animation…", AssetKind.Animation, SelectedAnimationName,
            Array.Empty<ComboMenuItem>());

    private IReadOnlyList<ComboMenuItem> BuildFractalTypeMenu()
    {
        ComboMenuItem Filter(string header, MainViewModel.FractalTypeFilter f) =>
            ComboMenuItem.Item(header, _fractalFilter == f,
                () => { _fractalFilter = f; RebuildFractalTypes(); });
        return new List<ComboMenuItem>
        {
            Filter("Default", MainViewModel.FractalTypeFilter.Default),
            ComboMenuItem.Separator,
            Filter("2D",      MainViewModel.FractalTypeFilter.TwoD),
            Filter("3D",      MainViewModel.FractalTypeFilter.ThreeD),
            Filter("User",    MainViewModel.FractalTypeFilter.User),
            Filter("CalcGen", MainViewModel.FractalTypeFilter.CalcGen),
        };
    }

    // "Edit …" is offered only when a real asset is picked (not the sentinel).
    private IReadOnlyList<ComboMenuItem> WithEdit(string header, AssetKind kind, string? name,
        IReadOnlyList<ComboMenuItem> sortItems)
    {
        var items = new List<ComboMenuItem>();
        if (!string.IsNullOrEmpty(name))
        {
            items.Add(ComboMenuItem.Item(header, false, () => _onEditAsset(new SceneEditAssetEventArgs(kind, name))));
            if (sortItems.Count > 0) items.Add(ComboMenuItem.Separator);
        }
        items.AddRange(sortItems);
        return items;
    }

    /// <summary>The selected region / lighting region / theme name, or null for
    /// the "none" sentinel.</summary>
    public string? SelectedRegionName => IsSentinel(_selectedRegion, RegionNone) ? null : _selectedRegion;
    public string? SelectedThemeName => IsSentinel(_selectedTheme, ThemeNone) ? null : _selectedTheme;

    /// <summary>True when a combo write should be ignored: the transient null a
    /// ComboBox pushes while its ItemsSource is swapped, or a non-selectable
    /// "— header —" row from a sort-aware list.</summary>
    private static bool IsUnselectable(string? value)
        => value is null || ComboSort.IsHeader(value);
    public IReadOnlyList<SceneTransitionKind> TransitionKinds { get; }

    // ── Fields ───────────────────────────────────────────────────────────────

    private string _name = string.Empty;
    public string Name
    {
        get => _name;
        set { this.RaiseAndSetIfChanged(ref _name, value); _onChanged(); }
    }

    private string _selectedRegion = RegionNone;
    public string SelectedRegion
    {
        get => _selectedRegion;
        set
        {
            if (IsUnselectable(value)) return;
            this.RaiseAndSetIfChanged(ref _selectedRegion, value);
            SyncFromRegion();
            _onChanged();
        }
    }

    // ── #1058 / #1049 — the shot's region decides its type + camera ─────────
    private bool _isRelief3D;

    /// <summary>The shot's region is a Relief 3D raymarch, so its camera track
    /// drives the oblique relief camera (#1049).</summary>
    public bool IsRelief3D => _isRelief3D;

    /// <summary>True when a real region is picked. The export renders the
    /// region's fractal type whatever the shot says, so the Fractal combo is
    /// only editable for a region-free ("default params") shot (#1058).</summary>
    public bool HasRegion => !IsSentinel(_selectedRegion, RegionNone);
    public bool IsFractalTypeEditable => !HasRegion;

    /// <summary>Camera section header.</summary>
    public string CameraHeader => _isRelief3D ? "Camera (Relief 3D)" : "Camera";

    // Pull the picked region's type + Relief 3D flag onto the row. Before #1058
    // picking a region left Fractal at whatever it was, so the camera row could
    // be hidden for a 3D region (or bind the wrong fractal's camera fields).
    private void SyncFromRegion()
    {
        var info = HasRegion ? _source.RegionInfo(_selectedRegion) : null;
        _isRelief3D = info?.Relief3D ?? false;
        // #1700 — a scripted Math Plane region: offer Play script, and length the shot to
        // the script while it still has the default length.
        _regionScriptSeconds = HasRegion ? _source.RegionScriptSeconds(_selectedRegion) : 0;
        if (!_populating && _regionScriptSeconds > 0 && _durationSeconds == DefaultShotSeconds)
        {
            _durationSeconds = _regionScriptSeconds;
            this.RaisePropertyChanged(nameof(DurationSeconds));
        }
        this.RaisePropertyChanged(nameof(HasRegionScript));
        this.RaisePropertyChanged(nameof(RegionScriptHint));
        if (info is { } i && i.Type != _fractalType) FractalType = i.Type; // raises Supports3DCamera
        if (!_fractalTypes.Contains(_fractalType)) RebuildFractalTypes();
        this.RaisePropertyChanged(nameof(IsRelief3D));
        this.RaisePropertyChanged(nameof(HasRegion));
        this.RaisePropertyChanged(nameof(IsFractalTypeEditable));
        this.RaisePropertyChanged(nameof(CameraHeader));
        this.RaisePropertyChanged(nameof(Supports3DCamera));
        this.RaisePropertyChanged(nameof(Supports2DCamera));   // #2188
        this.RaisePropertyChanged(nameof(ShowsPoseFields));   // #2077
        this.RaisePropertyChanged(nameof(ShowsPathCheck));
    }

    private string _selectedTheme = ThemeNone;
    public string SelectedTheme
    {
        get => _selectedTheme;
        set { if (IsUnselectable(value)) return; this.RaiseAndSetIfChanged(ref _selectedTheme, value); _onChanged(); }
    }

    private string _selectedLighting = LightingNone;
    /// <summary>Selected per-shot lighting-override region name, or the none
    /// sentinel. Maps to <see cref="SceneShot.LightingRegionName"/> (null when
    /// none) — the shot borrows that region's lighting without changing its own
    /// region/params.</summary>
    /// <summary>#1059 — the Lighting combo's selected item (see <see cref="LightingOptions"/>).</summary>
    public string SelectedLighting
    {
        get => _selectedLighting;
        set { if (IsUnselectable(value)) return; this.RaiseAndSetIfChanged(ref _selectedLighting, value); _onChanged(); }
    }

    private string _selectedAnimation = AnimationNone;
    public string SelectedAnimation
    {
        get => _selectedAnimation;
        set { if (IsUnselectable(value)) return; this.RaiseAndSetIfChanged(ref _selectedAnimation, value); _onChanged(); }
    }

    private FractalType _fractalType = FractalType.Mandelbrot;
    public FractalType FractalType
    {
        get => _fractalType;
        set
        {
            if (_fractalType == value) return;
            this.RaiseAndSetIfChanged(ref _fractalType, value);
            this.RaisePropertyChanged(nameof(Supports3DCamera));
        this.RaisePropertyChanged(nameof(Supports2DCamera));   // #2188
            // The theme combo's "Compatible with …" mode tracks the shot's type.
            _themeSort.CompatFractalType = value;
            if (_themeSort.Mode == ThemeSortMode.ByFractalCompat) RebuildThemes();
            _onChanged();
        }
    }

    private bool _rotateThemes;
    /// <summary>#1052 — cycle the region's curated themes during the shot.</summary>
    public bool RotateThemes
    {
        get => _rotateThemes;
        set { this.RaiseAndSetIfChanged(ref _rotateThemes, value); _onChanged(); }
    }

    private double _themeRotateSeconds = SceneThemeSchedule.DefaultRotateSeconds;
    /// <summary>#1052 — seconds per theme while rotating.</summary>
    public double ThemeRotateSeconds
    {
        get => _themeRotateSeconds;
        set { this.RaiseAndSetIfChanged(ref _themeRotateSeconds, value); _onChanged(); }
    }

    private bool _isPreviewing;
    /// <summary>#1052 — this shot's Preview is live on the main view; the
    /// Preview button reads "■ Stop" and stops it.</summary>
    public bool IsPreviewing
    {
        get => _isPreviewing;
        set
        {
            if (_isPreviewing == value) return;
            this.RaiseAndSetIfChanged(ref _isPreviewing, value);
            this.RaisePropertyChanged(nameof(PreviewButtonText));
        }
    }

    public string PreviewButtonText => _isPreviewing ? "■ Stop" : "Preview";

    /// <summary>A new shot's length (SceneShot.DurationSeconds default).</summary>
    public const double DefaultShotSeconds = 5.0;

    private double _durationSeconds = DefaultShotSeconds;
    public double DurationSeconds
    {
        get => _durationSeconds;
        set { this.RaiseAndSetIfChanged(ref _durationSeconds, value); _onChanged(); }
    }

    // #1700 — Play script (Math Plane regions with a script).
    private double _regionScriptSeconds;
    private bool _populating;   // loading a saved shot never re-lengths it
    private bool _playScript = true;
    /// <summary>Play the region's Math Plane script on this shot's local time.</summary>
    public bool PlayScript
    {
        get => _playScript;
        set { this.RaiseAndSetIfChanged(ref _playScript, value); _onChanged(); }
    }

    /// <summary>The shot's region is a Math Plane scene with a script.</summary>
    public bool HasRegionScript => _regionScriptSeconds > 0;

    /// <summary>"script 12.5 s".</summary>
    public string RegionScriptHint => HasRegionScript
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"script {_regionScriptSeconds:0.##} s")
        : "";

    private SceneTransitionKind _transition = SceneTransitionKind.Crossfade;
    public SceneTransitionKind Transition
    {
        get => _transition;
        set { this.RaiseAndSetIfChanged(ref _transition, value); _onChanged(); }
    }

    private double _transitionSeconds = 1.0;
    public double TransitionSeconds
    {
        get => _transitionSeconds;
        set { this.RaiseAndSetIfChanged(ref _transitionSeconds, value); _onChanged(); }
    }

    private CameraInterpolation _interpolation = CameraInterpolation.CatmullRom;
    public CameraInterpolation Interpolation
    {
        get => _interpolation;
        set { this.RaiseAndSetIfChanged(ref _interpolation, value); _onChanged(); }
    }

    public IReadOnlyList<CameraInterpolation> InterpolationKinds { get; } =
        Enum.GetValues<CameraInterpolation>();

    private CameraMoveMode _moveMode = CameraMoveMode.Orbit;
    /// <summary>#2077 — how the camera moves between keys: Orbit (blend the orbit),
    /// Dive (log-space distance, a constant zoom rate) or Fly-through (blend world
    /// positions). Dive and Fly-through turn on distance-aware detail.</summary>
    public CameraMoveMode MoveMode
    {
        get => _moveMode;
        set
        {
            this.RaiseAndSetIfChanged(ref _moveMode, value);
            this.RaisePropertyChanged(nameof(IsFlyThrough));
            _onChanged();
        }
    }

    public IReadOnlyList<CameraMoveMode> MoveModeKinds { get; } = Enum.GetValues<CameraMoveMode>();

    private CameraLookMode _lookMode = CameraLookMode.AtTarget;
    /// <summary>#2077 — where a fly-through looks: at each key's target, along the
    /// path, or in each key's own direction (blended).</summary>
    public CameraLookMode LookMode
    {
        get => _lookMode;
        set { this.RaiseAndSetIfChanged(ref _lookMode, value); _onChanged(); }
    }

    public IReadOnlyList<CameraLookMode> LookModeKinds { get; } = Enum.GetValues<CameraLookMode>();

    /// <summary>#2077 — the Look combo applies to fly-through only.</summary>
    public bool IsFlyThrough => _moveMode == CameraMoveMode.FlyThrough;

    /// <summary>#2077 — the Move combo (Orbit / Dive / Fly-through) shows for the 3D
    /// orbit types and, since #2187, for the Relief 3D camera.</summary>
    public bool ShowsPoseFields => true;

    /// <summary>#2077 — the path check runs a distance estimate, which the Relief 3D
    /// height field does not have.</summary>
    public bool ShowsPathCheck => !_isRelief3D;

    private string _pathCheckText = "";
    /// <summary>#2077 — the last path check's result ("" = not run).</summary>
    public string PathCheckText
    {
        get => _pathCheckText;
        private set => this.RaiseAndSetIfChanged(ref _pathCheckText, value);
    }

    private bool _pathCheckWarn;
    /// <summary>#2077 — true when the last check found the camera inside the object
    /// (shown in yellow).</summary>
    public bool PathCheckWarn
    {
        get => _pathCheckWarn;
        private set => this.RaiseAndSetIfChanged(ref _pathCheckWarn, value);
    }

    /// <summary>#2077 — show a path check result.</summary>
    public void SetPathCheck(string text, bool warn)
    {
        PathCheckWarn = warn;
        PathCheckText = text;
    }

    /// <summary>#2077 — this shot's camera keys as a track (null with no keys).</summary>
    public CameraTrack? BuildCameraTrack()
    {
        if (CameraKeys.Count == 0) return null;
        var track = new CameraTrack { Interpolation = _interpolation, Mode = _moveMode, Look = _lookMode };
        foreach (var k in CameraKeys) track.Add(k.ToKey());
        return track;
    }

    private static readonly IReadOnlyList<string> _toneMapOptions = BuildToneMapOptions();
    /// <summary>Tone-map combo source — the inherit sentinel then every operator.
    /// A shot pins its own HDR tone-map or inherits the region's (S8).</summary>
    public IReadOnlyList<string> ToneMapOptions => _toneMapOptions;

    private static IReadOnlyList<string> BuildToneMapOptions()
    {
        var list = new List<string>(5) { ToneMapInherit };
        foreach (var op in Enum.GetValues<ToneMapOperator>()) list.Add(op.ToString());
        return list;
    }

    private string _selectedToneMap = ToneMapInherit;
    /// <summary>Selected tone-map operator name, or the inherit sentinel. Maps to
    /// <see cref="SceneShot.ToneMap"/> (null when inheriting).</summary>
    public string SelectedToneMap
    {
        get => _selectedToneMap;
        set { this.RaiseAndSetIfChanged(ref _selectedToneMap, value); _onChanged(); }
    }

    /// <summary>True when this shot's fractal type has an orbit camera to drive
    /// (the raymarch 3D types). Hides the camera row for 2D shots.</summary>
    public bool Supports3DCamera => _isRelief3D || CameraParamBinding.Supports(_fractalType);

    public ObservableCollection<CameraKeyRowViewModel> CameraKeys { get; }

    // ── #2188 — 2D camera track ──────────────────────────────────────────────

    /// <summary>#2188 — a 2D fractal shot (not Relief 3D, not a 3D type) takes a 2D
    /// camera track: exact centre, log zoom, rotation.</summary>
    public bool Supports2DCamera => !Supports3DCamera && !FracturingFog.ViewState.FractalViewState.IsThreeD(_fractalType);

    public ObservableCollection<View2DKeyRowViewModel> Camera2DKeys { get; }

    private CameraInterpolation _camera2DInterpolation = CameraInterpolation.Linear;
    /// <summary>#2188 — Linear = a constant zoom rate per segment; CatmullRom = smooth
    /// rate changes through the keys.</summary>
    public CameraInterpolation Camera2DInterpolation
    {
        get => _camera2DInterpolation;
        set { this.RaiseAndSetIfChanged(ref _camera2DInterpolation, value); _onChanged(); }
    }

    public IReadOnlyList<CameraInterpolation> Camera2DInterpolationKinds { get; } =
        new[] { CameraInterpolation.Linear, CameraInterpolation.CatmullRom };

    public ReactiveCommand<Unit, Unit> CaptureView2DKeyCommand { get; }
    public ReactiveCommand<Unit, Unit> AddView2DKeyCommand { get; }

    /// <summary>#2193 — open the camera path editor in Zoom path mode for this shot.</summary>
    public ReactiveCommand<Unit, Unit> EditZoomPathCommand { get; }

    /// <summary>#2193 — replace the 2D keys with the Zoom path editor's track.</summary>
    public void ReplaceView2DTrack(View2DTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        Camera2DKeys.Clear();
        _camera2DInterpolation = track.Interpolation;
        this.RaisePropertyChanged(nameof(Camera2DInterpolation));
        foreach (var k in track.Keys) AddView2DKeyRow(k.Clone());
        _onChanged();
    }

    /// <summary>#2188 — append a captured key one second after the last (or at 0).</summary>
    public void AddCapturedView2DKey(View2DKey key)
    {
        key.Time = Camera2DKeys.Count > 0 ? Camera2DKeys[^1].Time + 1.0 : 0.0;
        AddView2DKeyRow(key);
        _onChanged();
    }

    // "+ Key": the last key again, one second on, ten times closer (a zoom to edit).
    private void AddView2DKey()
    {
        View2DKey key;
        if (Camera2DKeys.Count > 0)
        {
            key = Camera2DKeys[^1].ToKey();
            key.Time += 1.0;
            key.ZoomLog10 += 1.0;
        }
        else key = new View2DKey { CenterX = "-0.5", CenterY = "0", ZoomLog10 = 0 };
        AddView2DKeyRow(key);
        _onChanged();
    }

    private View2DKeyRowViewModel AddView2DKeyRow(View2DKey key)
    {
        var row = new View2DKeyRowViewModel(key, _onChanged, RemoveView2DKey);
        Camera2DKeys.Add(row);
        return row;
    }

    /// <summary>#2224 — add a 2D key at <paramref name="time"/> (shot seconds) holding
    /// the pose the keys already play there (<see cref="ZoomPathEditing.InsertAt"/>), so
    /// adding it leaves the zoom as it was. Null with no keys yet: there is no played
    /// pose to hold (the shot shows its region's framing; Capture view as key starts
    /// the path).</summary>
    public View2DKeyRowViewModel? AddView2DKeyAtTime(double time)
    {
        if (BuildView2DTrack() is not { } track) return null;
        var key = ZoomPathEditing.InsertAt(track, time);
        var row = AddView2DKeyRow(key.Clone());
        SortView2DKeys();
        _onChanged();
        return row;
    }

    /// <summary>#2224 — keep <see cref="Camera2DKeys"/> in time order (lane drags).</summary>
    public void SortView2DKeys()
    {
        var sorted = Camera2DKeys.OrderBy(k => k.Time).ToList();
        for (int i = 0; i < sorted.Count; i++)
        {
            int at = Camera2DKeys.IndexOf(sorted[i]);
            if (at != i) Camera2DKeys.Move(at, i);
        }
    }

    private void RemoveView2DKey(View2DKeyRowViewModel row)
    {
        if (Camera2DKeys.Remove(row)) _onChanged();
    }

    /// <summary>#2188 — this shot's 2D keys as a track (null with no keys).</summary>
    public View2DTrack? BuildView2DTrack()
    {
        if (Camera2DKeys.Count == 0) return null;
        var t = new View2DTrack { Interpolation = _camera2DInterpolation };
        foreach (var k in Camera2DKeys) t.Keys.Add(k.ToKey());
        t.Sort();
        return t;
    }

    // ── Commands ─────────────────────────────────────────────────────────────
    public ReactiveCommand<Unit, Unit> RemoveCommand { get; }
    public ReactiveCommand<Unit, Unit> MoveUpCommand { get; }
    public ReactiveCommand<Unit, Unit> MoveDownCommand { get; }
    public ReactiveCommand<Unit, Unit> PreviewCommand { get; }
    /// <summary>#1055 — open the Animation Editor on this shot's animation.</summary>
    public ReactiveCommand<Unit, Unit> EditAnimationCommand { get; }
    /// <summary>#1060 — open the Lighting &amp; FX dialog on this shot's preset.</summary>
    public ReactiveCommand<Unit, Unit> EditLightingCommand { get; }
    public ReactiveCommand<Unit, Unit> AddCameraKeyCommand { get; }
    /// <summary>#1049 — add a key from the live view's current camera.</summary>
    public ReactiveCommand<Unit, Unit> CaptureCameraKeyCommand { get; }
    /// <summary>#1056 — draw the camera path with the mouse (replaces the keys).</summary>
    public ReactiveCommand<Unit, Unit> DrawCameraPathCommand { get; }
    /// <summary>#2077 — check the played path against the object (distance estimate).</summary>
    public ReactiveCommand<Unit, Unit> CheckCameraPathCommand { get; }

    /// <summary>#1056 — replace this shot's camera keys with a drawn path.</summary>
    public void ReplaceCameraTrack(CameraTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        CameraKeys.Clear();
        _interpolation = track.Interpolation;
        _moveMode = track.Mode;   // #2077
        _lookMode = track.Look;
        this.RaisePropertyChanged(nameof(Interpolation));
        this.RaisePropertyChanged(nameof(MoveMode));
        this.RaisePropertyChanged(nameof(LookMode));
        this.RaisePropertyChanged(nameof(IsFlyThrough));
        SetPathCheck("", false);
        foreach (var k in track.Keys) AddKeyRow(k);
        _onChanged();
    }

    /// <summary>The selected animation name, or null for the "(none)" sentinel.</summary>
    public string? SelectedAnimationName => IsSentinel(_selectedAnimation, AnimationNone) ? null : _selectedAnimation;

    private void AddCameraKey()
    {
        // Seed the new key one second past the current last, mirroring its pose
        // so the user tweaks from a sane starting point rather than zeros.
        double time = CameraKeys.Count > 0 ? CameraKeys[^1].Time + 1.0 : 0.0;
        var seed = CameraKeys.Count > 0
            ? CameraKeys[^1].State   // #2077 — the whole pose, target and lens included
            : DefaultCameraSeed;
        AddKeyRow(new CameraKey(time, seed));
        _onChanged();
    }

    // First-key pose: the relief camera's defaults (zoom 1, azimuth 0, 45°
    // elevation) or a typical 3D orbit.
    private CameraState DefaultCameraSeed => _isRelief3D
        ? new CameraState(1.0, 0.0, 45.0 * Math.PI / 180.0)
        : new CameraState(2.6, 0.0, 0.3);

    /// <summary>#1049 — append a key at <paramref name="state"/>, one second after
    /// the last key (or at 0).</summary>
    public void AddCapturedCameraKey(CameraState state)
    {
        double time = CameraKeys.Count > 0 ? CameraKeys[^1].Time + 1.0 : 0.0;
        AddKeyRow(new CameraKey(time, state));
        _onChanged();
    }

    private void AddKeyRow(CameraKey key)
        => CameraKeys.Add(new CameraKeyRowViewModel(key, _onChanged, RemoveCameraKey));

    /// <summary>#2078 — add a key at <paramref name="time"/> (shot seconds) on the
    /// path the keys already make there, so adding it leaves the motion as it was;
    /// the first key takes the default pose. Returns the new key.</summary>
    public CameraKeyRowViewModel AddCameraKeyAtTime(double time)
    {
        var state = BuildCameraTrack() is { } track
            ? (_isRelief3D ? CameraParamBinding.EvaluateRelief(track, time)   // #2187
                           : track.Evaluate(time, CameraParamBinding.UpAxisOf(_fractalType), CameraParamBinding.NativeFovDegrees(_fractalType, null)))
            : DefaultCameraSeed;
        var row = new CameraKeyRowViewModel(new CameraKey(time, state), _onChanged, RemoveCameraKey);
        CameraKeys.Add(row);
        _onChanged();
        return row;
    }

    private void RemoveCameraKey(CameraKeyRowViewModel row)
    {
        CameraKeys.Remove(row);
        _onChanged();
    }

    /// <summary>Build the persistable <see cref="SceneShot"/>. The camera is
    /// emitted only for a 3D-camera type that actually has keys — a 2D shot or an
    /// empty track stays null (which is how S6 tells "no camera" apart).</summary>
    public SceneShot ToShot()
    {
        var shot = new SceneShot
        {
            Name = _name ?? string.Empty,
            RegionName = string.Equals(_selectedRegion, RegionNone, StringComparison.Ordinal)
                ? string.Empty : _selectedRegion,
            ThemeName = string.Equals(_selectedTheme, ThemeNone, StringComparison.Ordinal)
                ? null : _selectedTheme,
            LightingRegionName = LightingPick.LegacyRegion,
            LightingPresetName = LightingPick.PresetName,
            LightingPresetIsBuiltIn = LightingPick.BuiltIn,
            AnimationName = string.Equals(_selectedAnimation, AnimationNone, StringComparison.Ordinal)
                ? null : _selectedAnimation,
            FractalType = _fractalType,
            ToneMap = string.Equals(_selectedToneMap, ToneMapInherit, StringComparison.Ordinal)
                ? null
                : Enum.Parse<ToneMapOperator>(_selectedToneMap),
            RotateThemes = _rotateThemes,
            ThemeRotateSeconds = _themeRotateSeconds,
            DurationSeconds = _durationSeconds,
            Transition = _transition,
            TransitionSeconds = _transitionSeconds,
            PlayScript = _playScript,
        };

        if (Supports3DCamera && CameraKeys.Count > 0)
            shot.Camera = BuildCameraTrack();   // #2077 — with its move / look modes
        if (Supports2DCamera && Camera2DKeys.Count > 0)
            shot.Camera2D = BuildView2DTrack();   // #2188
        return shot;
    }

    // The combo item for a saved shot: its preset, else its legacy region borrow;
    // a name that no longer exists falls back to "none".
    private string LightingItemFor(SceneShot shot)
    {
        string item = LightingNone;
        if (!string.IsNullOrWhiteSpace(shot.LightingPresetName))
            item = (shot.LightingPresetIsBuiltIn ? LightingBuiltInPrefix : LightingUserPrefix) + shot.LightingPresetName;
        else if (!string.IsNullOrWhiteSpace(shot.LightingRegionName))
            item = LightingLegacyRegionPrefix + shot.LightingRegionName;
        return LightingPickExists(item) ? item : LightingNone;
    }

    /// <summary>Populate this row from a saved shot.</summary>
    public void Populate(SceneShot shot)
    {
        _name = shot.Name ?? string.Empty;
        _selectedRegion = string.IsNullOrEmpty(shot.RegionName) ? RegionNone
            : (_source.RegionExists(shot.RegionName) ? shot.RegionName : RegionNone);
        _selectedTheme = string.IsNullOrEmpty(shot.ThemeName) ? ThemeNone
            : (_source.ThemeExists(shot.ThemeName!) ? shot.ThemeName! : ThemeNone);
        _selectedLighting = LightingItemFor(shot);
        _selectedAnimation = string.IsNullOrEmpty(shot.AnimationName) ? AnimationNone
            : (_source.Animations.Contains(shot.AnimationName!) ? shot.AnimationName! : AnimationNone);
        _fractalType = shot.FractalType;
        _themeSort.CompatFractalType = shot.FractalType;
        _isRelief3D = false;
        _selectedToneMap = shot.ToneMap.HasValue ? shot.ToneMap.Value.ToString() : ToneMapInherit;
        _rotateThemes = shot.RotateThemes;
        _themeRotateSeconds = shot.ThemeRotateSeconds > 0 ? shot.ThemeRotateSeconds : SceneThemeSchedule.DefaultRotateSeconds;
        _durationSeconds = shot.DurationSeconds;
        _transition = shot.Transition;
        _transitionSeconds = shot.TransitionSeconds;
        _playScript = shot.PlayScript;

        CameraKeys.Clear();
        _moveMode = CameraMoveMode.Orbit;
        _lookMode = CameraLookMode.AtTarget;
        if (shot.Camera != null)
        {
            _interpolation = shot.Camera.Interpolation;
            _moveMode = shot.Camera.Mode;   // #2077
            _lookMode = shot.Camera.Look;
            foreach (var k in shot.Camera.Keys) AddKeyRow(k);
        }
        Camera2DKeys.Clear();   // #2188
        _camera2DInterpolation = shot.Camera2D?.Interpolation ?? CameraInterpolation.Linear;
        if (shot.Camera2D != null)
            foreach (var k in shot.Camera2D.Keys) AddView2DKeyRow(k.Clone());

        RebuildPickers();
        _populating = true;
        try { SyncFromRegion(); } finally { _populating = false; }
        this.RaisePropertyChanged(nameof(Name));
        this.RaisePropertyChanged(nameof(SelectedRegion));
        this.RaisePropertyChanged(nameof(SelectedTheme));
        this.RaisePropertyChanged(nameof(SelectedLighting));
        this.RaisePropertyChanged(nameof(SelectedAnimation));
        this.RaisePropertyChanged(nameof(FractalType));
        this.RaisePropertyChanged(nameof(Supports3DCamera));
        this.RaisePropertyChanged(nameof(Supports2DCamera));   // #2188
        this.RaisePropertyChanged(nameof(MoveMode));   // #2077
        this.RaisePropertyChanged(nameof(LookMode));
        this.RaisePropertyChanged(nameof(IsFlyThrough));
        this.RaisePropertyChanged(nameof(SelectedToneMap));
        this.RaisePropertyChanged(nameof(RotateThemes));
        this.RaisePropertyChanged(nameof(ThemeRotateSeconds));
        this.RaisePropertyChanged(nameof(DurationSeconds));
        this.RaisePropertyChanged(nameof(Transition));
        this.RaisePropertyChanged(nameof(TransitionSeconds));
        this.RaisePropertyChanged(nameof(Interpolation));
        this.RaisePropertyChanged(nameof(PlayScript));
    }
}

/// <summary>One scene-wide audio-reactive track row (#265 / Audio-Reactive
/// Phase 6). Edits a <see cref="SceneAudioTrack"/> — a <see cref="SceneGlobalTarget"/>
/// scalar (exposure / bloom / vignette / chromatic aberration) driven live from
/// an audio signal + shaping, applied on top of every shot. Removing routes back
/// to the owning editor via the supplied action.</summary>
public sealed class SceneAudioTrackRowViewModel : ReactiveObject
{
    private readonly Action _onChanged;
    private readonly AudioModulationBinding _binding;

    public static IReadOnlyList<SceneGlobalTarget> Targets { get; } =
        Enum.GetValues<SceneGlobalTarget>();
    public static IReadOnlyList<AudioSignalKind> Signals => AudioBindingEditorViewModel.Signals;
    public static IReadOnlyList<AudioResponseCurve> Curves => AudioBindingEditorViewModel.Curves;

    public SceneAudioTrackRowViewModel(SceneAudioTrack track, Action onChanged,
        Action<SceneAudioTrackRowViewModel> onRemove)
    {
        ArgumentNullException.ThrowIfNull(track);
        _onChanged = onChanged;
        _target = track.Target;
        _binding = track.Binding ?? new AudioModulationBinding();
        RemoveCommand = ReactiveCommand.Create(() => onRemove(this));
        // #2084 — the shared binding editor. Scene tracks are applied statelessly
        // (SceneAudioTracks.Apply → Evaluate), so Rate / Edge / Attack / Release
        // are not offered here.
        Editor = new AudioBindingEditorViewModel(_binding, _target.ToString(), onChanged, supportsRate: false);
        Editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Source) or nameof(Curve) or nameof(Invert) or nameof(Gain)
                or nameof(OutMin) or nameof(OutMax))
                this.RaisePropertyChanged(e.PropertyName);
        };
    }

    /// <summary>#2084 — the shared binding editor (card + fields + live preview).</summary>
    public AudioBindingEditorViewModel Editor { get; }

    private SceneGlobalTarget _target;
    public SceneGlobalTarget Target
    {
        get => _target;
        set
        {
            this.RaiseAndSetIfChanged(ref _target, value);
            Editor.Title = value.ToString();
            _onChanged();
        }
    }

    public AudioSignalKind Source { get => Editor.Source; set => Editor.Source = value; }
    public AudioResponseCurve Curve { get => Editor.Curve; set => Editor.Curve = value; }
    public bool Invert { get => Editor.Invert; set => Editor.Invert = value; }
    public double Gain { get => Editor.Gain; set => Editor.Gain = value; }
    public double OutMin { get => Editor.OutMin; set => Editor.OutMin = value; }
    public double OutMax { get => Editor.OutMax; set => Editor.OutMax = value; }

    public ReactiveCommand<Unit, Unit> RemoveCommand { get; }

    /// <summary>#2078 — the binding this row edits (the timeline draws its output).</summary>
    public AudioModulationBinding Binding => _binding;

    /// <summary>Build the persistable track. The binding is the shared instance
    /// this row has been editing in place.</summary>
    public SceneAudioTrack ToTrack() => new() { Target = _target, Binding = _binding };
}

public sealed partial class SceneEditorViewModel : ViewModelBase
{
    private readonly IColorThemeService _service;
    private bool _suppressChange;
    private string? _loadedSourceName;

    public SceneEditorViewModel(IColorThemeService service, string? initialSceneName = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));

        SceneNames = new ObservableCollection<string>(SortedSceneNames());

        // Region / theme / animation names for the shot rows' combos (#1054).
        _pickers = new ScenePickerSource(_service);

        AvailableFractalTypes = Enum.GetValues<FractalType>()
            .OrderBy(ft => ft.ToString(), StringComparer.OrdinalIgnoreCase)
            .ToList();
        TransitionKinds = Enum.GetValues<SceneTransitionKind>();

        Shots = new ObservableCollection<SceneShotRowViewModel>();
        AudioTracks = new ObservableCollection<SceneAudioTrackRowViewModel>();

        NewBlankCommand    = ReactiveCommand.Create(NewBlank);
        RevertCommand      = ReactiveCommand.Create(Revert);
        SaveCommand        = ReactiveCommand.CreateFromTask(SaveAsync);
        DeleteCommand      = ReactiveCommand.CreateFromTask(DeleteAsync);
        AddShotCommand     = ReactiveCommand.Create(AddShot);
        AddAudioTrackCommand = ReactiveCommand.Create(AddAudioTrack);
        BrowseAudioFileCommand = ReactiveCommand.CreateFromTask(BrowseAudioFileAsync);
        ClearAudioFileCommand = ReactiveCommand.Create(() => { AudioFilePath = string.Empty; });
        PlayCommand        = ReactiveCommand.Create(Play);
        ExportCommand      = ReactiveCommand.CreateFromTask(ExportAsync);
        PreviewExportFrameCommand = ReactiveCommand.CreateFromTask(PreviewExportFrameAsync);
        ImportCommand      = ReactiveCommand.Create(() =>
            ImportRequested?.Invoke(this, EventArgs.Empty));
        StopPreviewCommand = ReactiveCommand.Create(StopPreview);
        ResetPreviewLightingCommand = ReactiveCommand.Create(
            () => ResetPreviewLightingRequested?.Invoke(this, EventArgs.Empty));
        CloseCommand       = ReactiveCommand.Create(() =>
        {
            StopPreview();
            CloseRequested?.Invoke(this, EventArgs.Empty);
        });
        Shots.CollectionChanged += (_, _) => TimelineEdited(dirty: false);
        InitTimeline();   // #2078

        if (!string.IsNullOrEmpty(initialSceneName) && SceneNames.Contains(initialSceneName))
        {
            _suppressChange = true;
            SelectedScene = initialSceneName;
            _suppressChange = false;
            LoadFromLibrary(initialSceneName);
        }
        else
        {
            NewBlank();
        }
    }

    /// <summary>#1057 — re-pull the shot rows' picker lists after a library
    /// change (a save, delete or import elsewhere), preserving each row's
    /// selection where the name still exists. The lists were built once at
    /// construction before, so an asset created while the editor was open never
    /// appeared.</summary>
    public void RefreshNameLists()
    {
        _pickers.Invalidate();
        bool prev = _suppressChange;
        _suppressChange = true;
        try
        {
            foreach (var row in Shots) row.RefreshPickers();
        }
        finally { _suppressChange = prev; }
        InvalidateLibraryCaches();   // #2078 — the Add to timeline cards + clip pictures
    }

    /// <summary>Scene names, A–Z (#1054 — the library order made a long list
    /// hard to search).</summary>
    private IEnumerable<string> SortedSceneNames()
        => _service.EnumerateSceneNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase);

    // ── Collections ───────────────────────────────────────────────────────────
    public ObservableCollection<string> SceneNames { get; }
    public ObservableCollection<SceneShotRowViewModel> Shots { get; }

    /// <summary>Scene-wide audio-reactive tracks (#265). Edited as a flat list —
    /// each drives one post/look scalar from an audio signal.</summary>
    public ObservableCollection<SceneAudioTrackRowViewModel> AudioTracks { get; }

    private readonly ScenePickerSource _pickers;
    public IReadOnlyList<FractalType> AvailableFractalTypes { get; }
    public IReadOnlyList<SceneTransitionKind> TransitionKinds { get; }

    // ── Export (offline render, S8 polish) ─────────────────────────────────────
    // Tunable export knobs surfaced as fields (matches the "expose tunables"
    // preference); the host maps them onto the Engine's SceneVideoRenderer.
    // #2081 — the encoder comes from the shared Output profile (the profile
    // line in the Export block), not a per-editor Encode combo.

    private int _exportWidth = 1920;
    public int ExportWidth { get => _exportWidth; set => this.RaiseAndSetIfChanged(ref _exportWidth, value); }

    private int _exportHeight = 1080;
    public int ExportHeight { get => _exportHeight; set => this.RaiseAndSetIfChanged(ref _exportHeight, value); }

    private int _exportFps = 30;
    public int ExportFps { get => _exportFps; set => this.RaiseAndSetIfChanged(ref _exportFps, value); }

    private int _exportMotionBlur = 1;
    public int ExportMotionBlur { get => _exportMotionBlur; set => this.RaiseAndSetIfChanged(ref _exportMotionBlur, value); }

    // #1065 — burn the scene debug overlay (clock, shot, camera) into the export.
    private bool _exportDebugOverlay;
    public bool ExportDebugOverlay { get => _exportDebugOverlay; set => this.RaiseAndSetIfChanged(ref _exportDebugOverlay, value); }


    // ── Load selection ─────────────────────────────────────────────────────────

    private string? _selectedScene;
    public string? SelectedScene
    {
        get => _selectedScene;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedScene, value);
            if (_suppressChange || string.IsNullOrEmpty(value)) return;
            LoadFromLibrary(value);
        }
    }

    private SceneShotRowViewModel? _selectedShot;
    public SceneShotRowViewModel? SelectedShot
    {
        get => _selectedShot;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedShot, value);
            this.RaisePropertyChanged(nameof(HasSelectedShot));
            this.RaisePropertyChanged(nameof(CameraSummary));   // #2078
            TimelineChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>#2078 — a shot is selected (the inspector's Shot tab has content).</summary>
    public bool HasSelectedShot => _selectedShot != null;

    // ── Top-line fields ─────────────────────────────────────────────────────────

    private string _name = "My Scene";
    public string Name
    {
        get => _name;
        set { this.RaiseAndSetIfChanged(ref _name, value); FieldChanged(); }
    }

    private string _description = string.Empty;
    public string Description
    {
        get => _description;
        set { this.RaiseAndSetIfChanged(ref _description, value); FieldChanged(); }
    }

    private string _category = "User";
    public string Category
    {
        get => _category;
        set { this.RaiseAndSetIfChanged(ref _category, value); FieldChanged(); }
    }

    private string _tags = string.Empty;
    /// <summary>Comma-separated tags. Empty = no tags.</summary>
    public string Tags
    {
        get => _tags;
        set { this.RaiseAndSetIfChanged(ref _tags, value); FieldChanged(); }
    }

    private string _audioFilePath = string.Empty;
    /// <summary>Audio file that drives the scene's audio tracks during offline
    /// export (Phase 7 / #266). Empty = audio-silent export. Live playback is
    /// unaffected (it uses the running capture source).</summary>
    public string AudioFilePath
    {
        get => _audioFilePath;
        set { this.RaiseAndSetIfChanged(ref _audioFilePath, value); this.RaisePropertyChanged(nameof(HasAudioFile)); FieldChanged(); ReloadAudioEnvelope(); }
    }

    /// <summary>True when an export audio file is set — drives the Clear button.</summary>
    public bool HasAudioFile => !string.IsNullOrWhiteSpace(_audioFilePath);

    private string _titleText = "Scene Editor — new";
    public string TitleText
    {
        get => _titleText;
        set => this.RaiseAndSetIfChanged(ref _titleText, value);
    }

    private string _totalDurationText = "0 s";
    /// <summary>Running total of the shots' durations, refreshed on any change.</summary>
    public string TotalDurationText
    {
        get => _totalDurationText;
        private set => this.RaiseAndSetIfChanged(ref _totalDurationText, value);
    }

    // ── Commands ─────────────────────────────────────────────────────────────────
    public ReactiveCommand<Unit, Unit> NewBlankCommand { get; }
    public ReactiveCommand<Unit, Unit> RevertCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteCommand { get; }
    public ReactiveCommand<Unit, Unit> AddShotCommand { get; }
    public ReactiveCommand<Unit, Unit> AddAudioTrackCommand { get; }
    public ReactiveCommand<Unit, Unit> BrowseAudioFileCommand { get; }
    public ReactiveCommand<Unit, Unit> ClearAudioFileCommand { get; }
    public ReactiveCommand<Unit, Unit> PlayCommand { get; }
    public ReactiveCommand<Unit, Unit> ExportCommand { get; }
    public ReactiveCommand<Unit, Unit> PreviewExportFrameCommand { get; }
    public ReactiveCommand<Unit, Unit> ImportCommand { get; }
    public ReactiveCommand<Unit, Unit> StopPreviewCommand { get; }
    public ReactiveCommand<Unit, Unit> ResetPreviewLightingCommand { get; }
    public ReactiveCommand<Unit, Unit> CloseCommand { get; }

    // ── Events for the shell ───────────────────────────────────────────────────

    /// <summary>Fires after a successful Save so the shell can refresh the Asset
    /// Manager / scene lists.</summary>
    public event EventHandler<string>? SceneSavedToLibrary;
    public event EventHandler<string>? SceneDeletedFromLibrary;

    /// <summary>Preview a single shot: the shell applies the shot's region /
    /// theme / animation to the live view (static framing).</summary>
    public event EventHandler<SceneShot>? PreviewShotRequested;

    /// <summary>#1055 / #1054 — a shot asked to edit one of its assets: the
    /// Animation "Edit…" button (name may be null for "(none)" → just open the
    /// editor) or a combo's right-click "Edit region… / theme… / animation…".
    /// The shell opens the matching editor with the asset preloaded.</summary>
    public event EventHandler<SceneEditAssetEventArgs>? EditAssetRequested;

    /// <summary>Play the whole scene in realtime (S6): the shell walks the
    /// timeline, sequencing shots on the live view with per-shot camera + param
    /// motion on the animation bus.</summary>
    public event EventHandler<SceneData>? PlaySceneRequested;

    /// <summary>Export the whole scene to a video file offline (S8 polish): the
    /// host picks an output path and runs the Engine's frame-locked
    /// SceneVideoRenderer (motion blur + composited transitions).</summary>
    public event EventHandler<SceneExportEventArgs>? ExportSceneRequested;

    /// <summary>#1257 — render the export's first frame at the export size and show
    /// it, before committing to a (possibly hours-long) full render. The host runs
    /// the Engine's SceneVideoRenderer in first-frame preview mode.</summary>
    public event EventHandler<SceneExportEventArgs>? ExportPreviewRequested;

    /// <summary>Import scenes from a JSON file (one scene object, or an array
    /// of them). The shell owns the import — SceneLibrary lives in Engine — and
    /// calls <see cref="RefreshSceneNames"/> back when it lands.</summary>
    public event EventHandler? ImportRequested;

    /// <summary>Raised by the "Browse…" button to pick the export audio file. The
    /// host fills <see cref="OpenFileEventArgs.Path"/> with the chosen path (async
    /// file picker), mirroring the equation editors' import prompt.</summary>
    public event Func<OpenFileEventArgs, Task>? BrowseAudioFileRequested;

    public event EventHandler? StopPreviewRequested;

    /// <summary>#1051 — the "Debug overlay" toggle changed.</summary>
    public event EventHandler<bool>? DebugOverlayChanged;

    private bool _showDebugOverlay;
    /// <summary>#1051 — show the scene debug overlay (scene clock, shot, camera
    /// key + pose, frame time) beside the render window during Play / Preview.</summary>
    public bool ShowDebugOverlay
    {
        get => _showDebugOverlay;
        set
        {
            if (_showDebugOverlay == value) return;
            this.RaiseAndSetIfChanged(ref _showDebugOverlay, value);
            DebugOverlayChanged?.Invoke(this, value);
        }
    }

    /// <summary>#307 — snap the live view's lighting back to stock defaults. A
    /// per-shot "lighting from region" borrow mutates the shared live params, so
    /// after previewing a lit scene the live lighting stays dialled to that
    /// scene; this lets the user clear it on demand before playing a scene whose
    /// shots name no lighting source (which would otherwise inherit the stale
    /// lighting). The shell owns LightingFxData, so it does the reset.</summary>
    public event EventHandler? ResetPreviewLightingRequested;

    public event EventHandler? CloseRequested;
    public event EventHandler<ThemeMessageEventArgs>? MessageRequested;

    // ── Build / load ───────────────────────────────────────────────────────────

    /// <summary>Build a persistable <see cref="SceneData"/> from the editor.</summary>
    public SceneData BuildData()
    {
        var data = new SceneData
        {
            Name = string.IsNullOrWhiteSpace(_name) ? "Unnamed Scene" : _name.Trim(),
            Description = _description ?? string.Empty,
            Category = string.IsNullOrWhiteSpace(_category) ? "User" : _category.Trim(),
            AudioFilePath = _audioFilePath ?? string.Empty,
        };
        foreach (var row in Shots) data.Shots.Add(row.ToShot());
        foreach (var row in AudioTracks) data.AudioTracks.Add(row.ToTrack());
        // #2078 — keyframe global tracks are edited on the timeline.
        foreach (var g in GlobalTracks) data.GlobalTracks.Add(g.ToTrack());
        if (!string.IsNullOrWhiteSpace(_tags))
        {
            foreach (var t in _tags.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var tag = t.Trim();
                if (tag.Length > 0) data.Tags.Add(tag);
            }
        }
        return data;
    }

    private void LoadFromLibrary(string name)
    {
        var data = _service.GetScene(name);
        if (data == null) return;
        _loadedSourceName = name;
        LoadData(data);
    }

    private void LoadData(SceneData data)
    {
        _suppressChange = true;
        try
        {
            Name = data.Name ?? string.Empty;
            Description = data.Description ?? string.Empty;
            Category = string.IsNullOrWhiteSpace(data.Category) ? "User" : data.Category!;
            Tags = string.Join(", ", data.Tags ?? new List<string>());
            AudioFilePath = data.AudioFilePath ?? string.Empty;

            Shots.Clear();
            if (data.Shots != null)
            {
                foreach (var s in data.Shots)
                {
                    var row = NewShotRow();
                    row.Populate(s);
                    Shots.Add(row);
                }
            }
            SelectedShot = Shots.FirstOrDefault();

            AudioTracks.Clear();
            if (data.AudioTracks != null)
                foreach (var t in data.AudioTracks) AddAudioTrackRow(t);

            LoadGlobalTracks(data.GlobalTracks);   // #2078 — edited on the timeline
            SelectedCameraKey = null;
            SelectedGlobalKey = null;
            SelectedGlobalTrack = null;

            TitleText = $"Scene Editor — {Name}";
        }
        finally { _suppressChange = false; }
        RecomputeTotal();
        IsDirty = false;
        PlayheadSeconds = 0;
        TimelineEdited(dirty: false);
    }

    private SceneShotRowViewModel NewShotRow()
        => new(_pickers, AvailableFractalTypes, TransitionKinds,
               FieldChanged, RemoveShot, MoveShotUp, MoveShotDown, PreviewShot,
               e => EditAssetRequested?.Invoke(this, e), CaptureCameraKey,
               row => DrawCameraPathRequested?.Invoke(this, row), CheckCameraPath, CaptureView2DKey,
               row => EditZoomPathRequested?.Invoke(this, row));

    /// <summary>#1056 / #2079 — a shot's "Edit camera path…" button; the view opens
    /// the camera path editor and applies the result via
    /// <see cref="SceneShotRowViewModel.ReplaceCameraTrack"/>.</summary>
    public event EventHandler<SceneShotRowViewModel>? DrawCameraPathRequested;

    /// <summary>#2193 — a 2D shot asks for the camera path editor's Zoom path mode.</summary>
    public event EventHandler<SceneShotRowViewModel>? EditZoomPathRequested;

    /// <summary>#2193 — the Zoom path editor's renderer: (type, pose, width, height) →
    /// ARGB pixels of the turned frame. Set by the host bootstrap.</summary>
    public static Func<FractalType, View2DPose, int, int, uint[]?>? View2DPreviewProvider { get; set; }

    /// <summary>#2193 — the session's Julia morph path as keys (the shell reads the
    /// Control Center's Finder).</summary>
    public Func<IReadOnlyList<View2DKey>?>? MorphPathKeys { get; set; }

    /// <summary>#1438 — the Julia morph path saved with a region, as keys (null without one).
    /// A shot of such a region imports that path rather than the session's.</summary>
    public Func<string, IReadOnlyList<View2DKey>?>? RegionMorphPathKeys { get; set; }

    /// <summary>#2193 — what the Zoom path editor needs for <paramref name="row"/>: its
    /// keys, the live view as a key (the destination), the morph path and the renderer.</summary>
    public ZoomPathEditorContext ZoomPathEditorContextFor(SceneShotRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var type = row.FractalType;
        var render = View2DPreviewProvider;
        return new ZoomPathEditorContext
        {
            Type = type,
            DurationSeconds = row.DurationSeconds,
            Track = row.BuildView2DTrack(),
            LiveKey = CaptureLiveView2D?.Invoke(type),
            MorphPath = (row.SelectedRegion == SceneShotRowViewModel.RegionNone ? null : RegionMorphPathKeys?.Invoke(row.SelectedRegion)) ?? MorphPathKeys?.Invoke(),
            Render = render == null ? null : (pose, w, h) => render(type, pose, w, h),
        };
    }

    /// <summary>#1049 — reads the live view's camera for a shot's "Capture" key:
    /// (shot fractal type, shot is Relief 3D) → the live pose, or null when the
    /// live view isn't showing that kind of camera. Set by the shell.</summary>
    public Func<FractalType, bool, CameraState?>? CaptureLiveCamera { get; set; }

    /// <summary>#2188 — reads the live 2D view for a shot's "Capture view as key":
    /// (shot fractal type) → a key at the live centre and zoom, or null when the live
    /// view isn't showing that 2D type. Set by the shell.</summary>
    public Func<FractalType, View2DKey?>? CaptureLiveView2D { get; set; }

    private void CaptureView2DKey(SceneShotRowViewModel row)
    {
        if (CaptureLiveView2D?.Invoke(row.FractalType) is { } key)
        {
            row.AddCapturedView2DKey(key);
            return;
        }
        MessageRequested?.Invoke(this, new ThemeMessageEventArgs("Capture 2D Camera Key",
            $"The live view isn't showing {row.FractalType}. Preview this shot first, frame it, then capture.",
            MessageSeverity.Info));
    }

    /// <summary>#2077 — reads the live view for a shot's "Check path": (shot fractal
    /// type) → the distance estimator of that type's last live frame (null when it has
    /// none or has not rendered) and the live view zoom. Set by the shell.</summary>
    public Func<FractalType, (Func<double, double, double, double>? Estimator, double Zoom)>? ProbeLiveView { get; set; }

    /// <summary>#2079 — what the camera path editor needs for <paramref name="row"/>:
    /// the shot's keys, and (when the live view shows the shot's type) the live
    /// parameters and zoom for the camera view, its distance estimate for the
    /// silhouette / path check / pick, and the off-screen renderer.</summary>
    public CameraPathEditorContext CameraPathEditorContextFor(SceneShotRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var type = row.FractalType;
        FractalParameters? liveParams = null;
        double zoom = 1.0;
        if (LiveViewInfo?.Invoke() is { } live && live.Type == type)
        {
            liveParams = live.Params;
            zoom = live.Zoom;
        }
        Func<double, double, double, double>? estimator = null;
        if (!row.IsRelief3D && ProbeLiveView?.Invoke(type) is { } probe)
        {
            estimator = probe.Estimator;
            if (liveParams == null) zoom = probe.Zoom;
        }
        var render = CameraPathPreviewRenderer;
        return new CameraPathEditorContext
        {
            Type = type,
            Relief = row.IsRelief3D,
            DurationSeconds = row.DurationSeconds,
            Track = row.BuildCameraTrack(),
            LiveParameters = liveParams,
            LiveZoom = zoom,
            Estimator = estimator,
            RenderPreview = render == null ? null : (p, w, h) => render(type, p, w, h),
        };
    }

    /// <summary>#2079 — renders parameters off-screen for the camera path editor's
    /// camera view: (type, parameters, width, height) → ARGB pixels. Set by the view
    /// (the preset thumbnail renderer).</summary>
    public Func<FractalType, FractalParameters, int, int, uint[]?>? CameraPathPreviewRenderer { get; set; }

    /// <summary>#2077 — run <see cref="CameraPathProbe"/> on a shot's keys against the
    /// live view's distance estimate and show the result on the shot.</summary>
    public void CheckCameraPath(SceneShotRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var track = row.BuildCameraTrack();
        if (track is null) { row.SetPathCheck("Add camera keys first.", false); return; }
        if (row.IsRelief3D) { row.SetPathCheck("The path check covers the 3D orbit types, not Relief 3D.", false); return; }
        var live = ProbeLiveView?.Invoke(row.FractalType) ?? (null, 1.0);
        var result = CameraPathProbe.Check(track, row.FractalType, live.Estimator, viewZoom: live.Zoom);
        if (!result.Checked)
            row.SetPathCheck($"Not checked: preview this shot first. The check uses the live view's {row.FractalType} distance estimate (Mirror Spheres, Math Plane 3D and Cosmic Web have none).", false);
        else if (result.Clear)
            row.SetPathCheck($"Path clear. Closest approach {result.MinClearance:0.####}.", false);
        else
            row.SetPathCheck(result.Describe(), true);
    }

    private void CaptureCameraKey(SceneShotRowViewModel row)
    {
        if (row.Supports2DCamera) { CaptureView2DKey(row); return; }   // #2193 — the timeline's Capture on a 2D shot
        var state = CaptureLiveCamera?.Invoke(row.FractalType, row.IsRelief3D);
        if (state is { } st)
        {
            row.AddCapturedCameraKey(st);
            return;
        }
        MessageRequested?.Invoke(this, new ThemeMessageEventArgs("Capture Camera Key",
            row.IsRelief3D
                ? "The live view isn't showing a Relief 3D raymarch. Preview this shot first, frame it, then capture."
                : $"The live view isn't showing a {row.FractalType} camera. Preview this shot first, frame it, then capture.",
            MessageSeverity.Info));
    }

    private void AddShot()
    {
        var row = NewShotRow();
        row.Name = $"Shot {Shots.Count + 1}";
        Shots.Add(row);
        SelectShot(row);
        FieldChanged();
    }

    private void AddAudioTrack()
    {
        // Seed a sensible exposure pump on the kick so a fresh row does something
        // audible without configuration (exposure neutral 1.0 → +40% on bass).
        var track = new SceneAudioTrack
        {
            Target = SceneGlobalTarget.Exposure,
            Binding = new AudioModulationBinding
            {
                Source = AudioSignalKind.Bass,
                Curve = AudioResponseCurve.Smoothstep,
                OutMin = 1.0,
                OutMax = 1.4,
            },
        };
        AddAudioTrackRow(track);
        AudioTracks[^1].Editor.IsExpanded = true;   // #2084 — a new track opens its editor
        FieldChanged();
    }

    private void AddAudioTrackRow(SceneAudioTrack track)
        => AudioTracks.Add(new SceneAudioTrackRowViewModel(track, FieldChanged, RemoveAudioTrack));

    private void RemoveAudioTrack(SceneAudioTrackRowViewModel row)
    {
        AudioTracks.Remove(row);
        FieldChanged();
    }

    private async Task BrowseAudioFileAsync()
    {
        if (BrowseAudioFileRequested is not { } pick) return;
        var args = new OpenFileEventArgs(
            "Select export audio file",
            "Audio (*.mp3;*.wav;*.flac;*.m4a;*.ogg;*.aac)|*.mp3;*.wav;*.flac;*.m4a;*.ogg;*.aac|All files (*.*)|*.*");
        await pick(args);
        if (!string.IsNullOrWhiteSpace(args.Path)) AudioFilePath = args.Path!;
    }

    private void RemoveShot(SceneShotRowViewModel row)
    {
        int idx = Shots.IndexOf(row);
        if (idx < 0) return;
        Shots.RemoveAt(idx);
        SelectedShot = Shots.Count > 0 ? Shots[Math.Min(idx, Shots.Count - 1)] : null;
        FieldChanged();
    }

    private void MoveShotUp(SceneShotRowViewModel row)
    {
        int idx = Shots.IndexOf(row);
        if (idx <= 0) return;
        Shots.Move(idx, idx - 1);
        FieldChanged();
    }

    private void MoveShotDown(SceneShotRowViewModel row)
    {
        int idx = Shots.IndexOf(row);
        if (idx < 0 || idx >= Shots.Count - 1) return;
        Shots.Move(idx, idx + 1);
        FieldChanged();
    }

    // #1052 — the row's Preview button doubles as its Stop: a second click on
    // the previewing shot stops it (same as the toolbar Stop). Only one shot
    // previews at a time; Play / Stop / Close clear the flag.
    private void PreviewShot(SceneShotRowViewModel row)
    {
        if (row.IsPreviewing)
        {
            StopPreview();
            return;
        }
        ClearPreviewing();
        SelectedShot = row;
        row.IsPreviewing = true;
        PreviewShotRequested?.Invoke(this, row.ToShot());
    }

    private void ClearPreviewing()
    {
        foreach (var r in Shots) r.IsPreviewing = false;
    }

    private void Play()
    {
        ClearPreviewing();
        PlaySceneRequested?.Invoke(this, BuildData());
    }

    /// <summary>#2078 — the playback/preview events subscribed by the shell.</summary>
    internal bool HasPlayFromHandler => PlayFromRequested != null;

    /// <summary>Build the scene + export settings and hand off to the host, then
    /// await its Completion so the command stays "running" (button disabled)
    /// while the offline render + encode proceed.</summary>
    private async Task ExportAsync()
    {
        var scene = BuildData();
        if (!CanExport(scene, "Export Scene")) return;
        if (ExportSceneRequested == null) return;

        var args = new SceneExportEventArgs(scene, BuildExportSettings());
        ExportSceneRequested.Invoke(this, args);
        await args.Completion.Task;
    }

    /// <summary>#1257 — ask the host to render and show the export's first frame.</summary>
    private async Task PreviewExportFrameAsync()
    {
        var scene = BuildData();
        if (!CanExport(scene, "Preview First Frame")) return;
        if (ExportPreviewRequested == null) return;

        var args = new SceneExportEventArgs(scene, BuildExportSettings());
        ExportPreviewRequested.Invoke(this, args);
        await args.Completion.Task;
    }

    private bool CanExport(SceneData scene, string title)
    {
        if (scene.Shots.Count > 0 && scene.TotalDurationSeconds > 0) return true;
        MessageRequested?.Invoke(this, new ThemeMessageEventArgs(
            title,
            "This scene has no shots with a positive duration to render.",
            MessageSeverity.Warning));
        return false;
    }

    private SceneExportSettings BuildExportSettings()
    {
        // Clamp the tunables to the Engine's accepted ranges.
        int w = Math.Clamp(ExportWidth, 16, 16384) & ~1;
        int h = Math.Clamp(ExportHeight, 16, 16384) & ~1;
        int fps = Math.Clamp(ExportFps, 1, 240);
        int mb = Math.Clamp(ExportMotionBlur, 1, 64);

        var settings = new SceneExportSettings
        {
            Width = w,
            Height = h,
            Fps = fps,
            MotionBlurSubframes = mb,
            ShutterFraction = 0.5,
            Encode = MapEncode(OutputProfileStore.Current),   // #2081
            BurnDebugOverlay = ExportDebugOverlay,
        };
        return settings;
    }

    /// <summary>#2081 — the Output profile's offline encoder. H.265 / WebM / PNG
    /// sequence have no offline preset and write high-quality H.264 (the profile
    /// line shows a yellow note).</summary>
    public static SceneExportEncode MapEncode(OutputProfile profile) => profile.ToOfflineEncode() switch
    {
        FracturingFog.Batch.BatchLossless.LosslessH264Mp4 => SceneExportEncode.LosslessH264,
        FracturingFog.Batch.BatchLossless.Ffv1Mkv => SceneExportEncode.Ffv1,
        FracturingFog.Batch.BatchLossless.Gif => SceneExportEncode.Gif,
        _ => SceneExportEncode.HighQualityH264,
    };

    private void StopPreview()
    {
        ClearPreviewing();
        IsPlaying = false;   // #2078
        StopPreviewRequested?.Invoke(this, EventArgs.Empty);
    }

    private void FieldChanged()
    {
        if (_suppressChange) return;
        RecomputeTotal();
        RefreshBindingLanes();
        TimelineEdited(dirty: true);   // #2078
    }

    private void RecomputeTotal()
    {
        double total = 0.0;
        foreach (var s in Shots) if (s.DurationSeconds > 0) total += s.DurationSeconds;
        TotalDurationText = $"{total:0.###} s · {Shots.Count} shot" + (Shots.Count == 1 ? "" : "s");
    }

    private void NewBlank()
    {
        _loadedSourceName = null;
        _suppressChange = true;
        try
        {
            Name = "My Scene";
            Description = string.Empty;
            Category = "User";
            Tags = string.Empty;
            AudioFilePath = string.Empty;
            Shots.Clear();
            AudioTracks.Clear();
            GlobalTracks.Clear();
            SelectedCameraKey = null;
            SelectedGlobalKey = null;
            SelectedGlobalTrack = null;
            // Seed one shot so a brand-new scene isn't empty.
            var row = NewShotRow();
            row.Name = "Shot 1";
            Shots.Add(row);
            SelectedShot = row;
            TitleText = "Scene Editor — new";
        }
        finally { _suppressChange = false; }
        RecomputeTotal();
        IsDirty = false;
        PlayheadSeconds = 0;
        TimelineEdited(dirty: false);
    }

    private void Revert()
    {
        if (string.IsNullOrEmpty(_loadedSourceName)) { NewBlank(); return; }
        LoadFromLibrary(_loadedSourceName);
    }

    private async Task SaveAsync()
    {
        var data = BuildData();
        if (string.IsNullOrWhiteSpace(data.Name))
        {
            await RaiseMessageAsync(new ThemeMessageEventArgs(
                "Save Scene", "Name cannot be empty.", MessageSeverity.Warning));
            return;
        }
        if (data.Shots.Count == 0)
        {
            await RaiseMessageAsync(new ThemeMessageEventArgs(
                "Save Scene", "A scene needs at least one shot.", MessageSeverity.Warning));
            return;
        }
        if (_service.SceneExistsInLibrary(data.Name)
            && !string.Equals(_loadedSourceName, data.Name, StringComparison.OrdinalIgnoreCase))
        {
            var confirm = new ThemeMessageEventArgs("Replace Scene",
                $"A scene named \"{data.Name}\" already exists.\n\nReplace it?",
                MessageSeverity.Question) { ExpectsConfirmation = true };
            await RaiseMessageAsync(confirm);
            if (!confirm.Confirmed) return;
        }

        if (!_service.SaveScene(data))
        {
            await RaiseMessageAsync(new ThemeMessageEventArgs(
                "Save Scene", "Save failed (see log).", MessageSeverity.Warning));
            return;
        }
        SceneSavedToLibrary?.Invoke(this, data.Name);

        _suppressChange = true;
        SceneNames.Clear();
        foreach (var n in SortedSceneNames()) SceneNames.Add(n);
        SelectedScene = data.Name;
        _suppressChange = false;
        _loadedSourceName = data.Name;
        TitleText = $"Scene Editor — {data.Name}";
        IsDirty = false;   // #2078

        await RaiseMessageAsync(new ThemeMessageEventArgs(
            "Save Scene", $"\"{data.Name}\" saved.", MessageSeverity.Info));
    }

    private async Task DeleteAsync()
    {
        if (string.IsNullOrEmpty(_loadedSourceName))
        {
            await RaiseMessageAsync(new ThemeMessageEventArgs(
                "Delete Scene", "No saved scene loaded.", MessageSeverity.Warning));
            return;
        }
        var confirm = new ThemeMessageEventArgs("Delete Scene",
            $"Delete \"{_loadedSourceName}\" from the library?",
            MessageSeverity.Question) { ExpectsConfirmation = true };
        await RaiseMessageAsync(confirm);
        if (!confirm.Confirmed) return;

        string deleted = _loadedSourceName;
        bool removed = _service.DeleteScene(deleted);
        if (!removed)
        {
            await RaiseMessageAsync(new ThemeMessageEventArgs(
                "Delete Scene", $"\"{deleted}\" could not be deleted.", MessageSeverity.Warning));
            return;
        }

        _suppressChange = true;
        SceneNames.Clear();
        foreach (var n in SortedSceneNames()) SceneNames.Add(n);
        _suppressChange = false;

        SceneDeletedFromLibrary?.Invoke(this, deleted);
        NewBlank();
        await RaiseMessageAsync(new ThemeMessageEventArgs(
            "Delete Scene", $"\"{deleted}\" deleted.", MessageSeverity.Info));
    }

    /// <summary>Re-pull the saved-scene list from the library. Called by the
    /// shell after an import adds entries behind the editor's back; the current
    /// edit buffer and selection are left alone.</summary>
    public void RefreshSceneNames()
    {
        string? selected = SelectedScene;
        _suppressChange = true;
        SceneNames.Clear();
        foreach (var n in SortedSceneNames()) SceneNames.Add(n);
        if (!string.IsNullOrEmpty(selected) && SceneNames.Contains(selected))
            SelectedScene = selected;
        _suppressChange = false;
    }

    private Task RaiseMessageAsync(ThemeMessageEventArgs args)
    {
        var handler = MessageRequested;
        handler?.Invoke(this, args);
        if (handler == null) args.Completion.TrySetResult(true);
        return args.Completion.Task;
    }
}

/// <summary>#1054 / #1055 — payload of <see cref="SceneEditorViewModel.EditAssetRequested"/>.</summary>
/// <remarks><see cref="BuiltIn"/> (#1060) — for <see cref="AssetKind.LightingFx"/>,
/// the name is a built-in curated preset rather than a user preset.</remarks>
public sealed record SceneEditAssetEventArgs(AssetKind Kind, string? Name, bool BuiltIn = false);
