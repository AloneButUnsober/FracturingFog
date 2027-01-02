// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// The Region Editor (#2496, board 66): what a saved region carries besides its view, and that view as it is stored and
// as it is now. The view itself is read-only; "Capture current view" replaces it with the live one on the next save.
// Saving goes through IColorThemeService.UpdateRegionMetadata (the region library lives in the Engine). A built-in
// region is never changed: saving makes a copy.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Media;
using Avalonia.Media.Imaging;

using FracturingFog.Models;
using FracturingFog.Abstractions.Math;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.ViewState;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>A row of the stored / current grid.</summary>
public sealed record RegionViewRow(string Label, string Stored, string Current, bool Differs);

/// <summary>A theme in the list: a header (Theme is null) or a theme of the group.</summary>
public sealed class RegionThemeRow(string group, ThemeInfo? theme) : ReactiveObject
{
    private bool _isChosen, _isOpen;
    public string Group { get; } = group;
    public ThemeInfo? Theme { get; } = theme;
    public bool IsHeader => Theme == null;
    public string Text => Theme?.Name ?? Group;
    public IBrush? Swatch => _swatch ??= ThemeGalleryViewModel.BuildSwatch(Theme?.Swatch);
    private IBrush? _swatch;

    /// <summary>#2514 — how the swatch moves while the region's Cycle is on; null while it stands still.</summary>
    public WarpFrames? WarpFrames => _warp == null || Theme == null ? null : _frames ??= _warp(Theme.Name);
    private Func<string, WarpFrames?>? _warp;
    private WarpFrames? _frames;

    internal void ShowWarp(Func<string, WarpFrames?>? frames)
    {
        _warp = frames;
        this.RaisePropertyChanged(nameof(WarpFrames));
    }

    public bool IsChosen { get => _isChosen; set => this.RaiseAndSetIfChanged(ref _isChosen, value); }

    /// <summary>Of a header.</summary>
    public bool IsOpen { get => _isOpen; set => this.RaiseAndSetIfChanged(ref _isOpen, value); }

    /// <summary>Of a header: how many themes, and how many are chosen.</summary>
    public string Count { get => _count; set => this.RaiseAndSetIfChanged(ref _count, value); }
    private string _count = "";
}

/// <summary>A chosen theme. The first one is the theme that opening the region sets.</summary>
public sealed record RegionThemeChip(string Name, bool IsFirst);

public sealed class RegionEditorViewModel : ViewModelBase
{
    private const string NoneSentinel = "None";
    public const string LeaveLighting = "Leave", SavedLighting = "Saved", StockLighting = "Stock";
    public const string AnyTheme = "Any", OnlyChosen = "Only chosen";
    public const int PictureWidth = 416, PictureHeight = 260;

    private readonly IColorThemeService _service;
    private readonly Func<FractalViewState?>? _liveViewProvider;
    private readonly List<RegionThemeRow> _headers = [];
    private readonly Dictionary<string, List<RegionThemeRow>> _groups = [];
    private readonly Dictionary<string, ThemeInfo> _infos = new(StringComparer.OrdinalIgnoreCase);

    private RegionEditModel _model;
    private Look _saved = null!;
    private FractalViewState? _captured;   // the view to store on the next save
    private CancellationTokenSource? _drawing;
    private bool _filling, _saving, _gone;

    // What the form edits, for the count of changes.
    private sealed record Look(string Name, string Description, string Animation, bool AutoStart, string ThemeUse, string Themes, bool Cycle, string Lighting, bool Watermark);

    public RegionEditorViewModel(IColorThemeService service, RegionEditModel model, Func<FractalViewState?>? liveViewProvider = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _liveViewProvider = liveViewProvider;

        SaveCommand = ReactiveCommand.Create(() => { Save(null); });
        RevertCommand = ReactiveCommand.Create(Revert);
        CloseCommand = ReactiveCommand.Create(() => CloseRequested?.Invoke(this, EventArgs.Empty));
        CaptureCurrentViewCommand = ReactiveCommand.Create(Capture);
        GoToCommand = ReactiveCommand.Create(() => GoToRequested?.Invoke(_model.OriginalName));
        EditWatermarkCommand = ReactiveCommand.Create(() => EditWatermarkRequested?.Invoke());
        CopyCommand = ReactiveCommand.Create(() => { CopyRequested?.Invoke(CommandText); Say("Copied."); });
        RemoveThemeCommand = ReactiveCommand.Create<string>(n => Choose(n, false));
        MakeFirstCommand = ReactiveCommand.Create<string>(MakeFirst);
        ToggleGroupCommand = ReactiveCommand.Create<RegionThemeRow>(ToggleGroup);

        LoadThemes();
        Load(model);
    }

    // ── the region ────────────────────────────────────────────────────────

    /// <summary>All regions, for the choice in the header.</summary>
    public ObservableCollection<string> Names { get; } = [];

    /// <summary>The region being edited. Choosing another one asks first when there are changes.</summary>
    public string? SelectedRegion
    {
        get => _listed;
        set { if (!_filling && value != null && value != _model.OriginalName) _ = OpenAsync(value); }
    }

    private string? _listed;

    /// <summary>Edit another region. False when the user keeps the changes made here, or the region is gone.</summary>
    public async Task<bool> OpenAsync(string name)
    {
        bool same = string.Equals(name, _model.OriginalName, StringComparison.OrdinalIgnoreCase);
        if (same && ChangeCount > 0 && !_gone) return true;   // still open with changes
        if (!same && ChangeCount > 0 && !_gone)
        {
            var ask = new ThemeMessageEventArgs("Region Editor", $"Drop {ChangeText} to \"{_model.OriginalName}\"?", MessageSeverity.Question) { ExpectsConfirmation = true };
            await RaiseMessageAsync(ask);
            if (!ask.Confirmed) { ShowSelected(); return false; }
        }
        if (_service.GetRegionForEdit(name) is not { } model)
        {
            ShowSelected();
            Say($"Region \"{name}\" could not be loaded.", warning: true);
            return false;
        }
        Load(model);
        return true;
    }

    // The list has the other name by now, and does not listen while it is setting it.
    private void ShowSelected() => global::Avalonia.Threading.Dispatcher.UIThread.Post(ListName);

    // Through null: a binding does not pass on a value it has passed on before.
    private void ListName()
    {
        bool filling = _filling;
        _filling = true;
        _listed = null;
        this.RaisePropertyChanged(nameof(SelectedRegion));
        _listed = _model.OriginalName;
        this.RaisePropertyChanged(nameof(SelectedRegion));
        _filling = filling;
    }

    private void Load(RegionEditModel model)
    {
        _filling = true;
        try
        {
            _model = model;
            _captured = null;
            _gone = false;
            var names = _service.EnumerateRegionNames().ToList();
            if (!names.Contains(model.OriginalName)) names.Insert(0, model.OriginalName);
            if (!names.SequenceEqual(Names)) { Names.Clear(); foreach (var n in names) Names.Add(n); }

            var animations = new List<string> { NoneSentinel };
            animations.AddRange(_service.EnumerateAnimationNames());
            if (!string.IsNullOrWhiteSpace(model.AnimationName) && !animations.Contains(model.AnimationName)) animations.Add(model.AnimationName);
            AnimationNames.Clear();
            foreach (var n in animations) AnimationNames.Add(n);

            _name = model.IsBuiltIn ? FreeName(model.Name) : model.Name;
            _description = model.Description ?? "";
            _animation = string.IsNullOrWhiteSpace(model.AnimationName) ? NoneSentinel : model.AnimationName;
            _autoStart = model.AutoStartAnimation;
            _themeUse = model.UseCuratedThemesOnly ? OnlyChosen : AnyTheme;
            _cycle = model.CycleEnabled;
            LightingChoices = model.HasLightingOverride ? [LeaveLighting, SavedLighting, StockLighting] : [LeaveLighting, StockLighting];
            _lighting = model.HasLightingOverride ? SavedLighting : model.LightingIsAuthoritative ? StockLighting : LeaveLighting;
            _watermark = model.KeepEmbeddedWatermark;
            _chosen.Clear();
            foreach (var t in model.CuratedThemes ?? []) if (!_chosen.Contains(t, StringComparer.OrdinalIgnoreCase)) _chosen.Add(t);
            _status = "";
            _saved = Now();
            this.RaisePropertyChanged(string.Empty);
            ListName();
        }
        finally { _filling = false; }
        ThemesChanged();
        RefreshCurrent(force: true);
        Touch();
        Draw();
    }

    private string FreeName(string name)
    {
        var taken = Names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        string n = name + " (copy)";
        for (int i = 2; taken.Contains(n); i++) n = $"{name} (copy {i})";
        return n;
    }

    /// <summary>A name to offer in "Save as…".</summary>
    public string SuggestedCopyName => _name.Trim() is { Length: > 0 } n && !Names.Contains(n, StringComparer.OrdinalIgnoreCase) ? n : FreeName(_model.OriginalName);

    public bool IsBuiltIn => _model.IsBuiltIn;
    public bool IsMine => !_model.IsBuiltIn;

    public bool IsFavourite
    {
        get => RegionFavourites.Snapshot()(_model.OriginalName);
        set { RegionFavourites.Set(_model.OriginalName, value); this.RaisePropertyChanged(); }
    }

    // ── the view: stored and current ──────────────────────────────────────

    /// <summary>False when the editor has no live view.</summary>
    public bool CanCaptureView => _liveViewProvider != null;

    public ObservableCollection<RegionViewRow> View { get; } = [];

    private bool _viewDiffers;
    public bool ViewDiffers { get => _viewDiffers; private set => this.RaiseAndSetIfChanged(ref _viewDiffers, value); }

    /// <summary>The next save stores the captured view.</summary>
    public bool GeometryWillRecapture => _captured != null;

    public string StoredTitle => _captured != null ? "Captured view, stored when you save" : "Stored view";

    private RegionViewRow[] _rows = [];

    /// <summary>Compares with the live view again (the view calls it while it is open).</summary>
    public void RefreshCurrent(bool force = false)
    {
        var live = _liveViewProvider?.Invoke();
        var stored = _captured is { } c ? Of(c) : new Place(_model.FractalTypeName, _model.CenterXParts is { Length: > 0 } x ? x : [_model.CenterX],
            _model.CenterYParts is { Length: > 0 } y ? y : [_model.CenterY], _model.CenterXParts is { Length: > 0 } ? _model.ZoomLog10 : Math.Log10(Math.Max(_model.Zoom, 1e-300)), _model.Iterations, 0);
        Place? now = live == null ? null : Of(live);
        string Now(Func<Place, string> f) => now is { } n ? f(n) : "";
        bool Differs(Func<Place, object> f) => now is { } n && !Equals(f(n), f(stored));
        RegionViewRow[] rows =
        [
            new("Type", stored.Type, Now(p => p.Type), Differs(p => p.Type)),
            new("Centre x", Centre(stored.X, stored.ZoomLog10), Now(p => Centre(p.X, p.ZoomLog10)), now is { } a && !Same(a.X, stored.X)),
            new("Centre y", Centre(stored.Y, stored.ZoomLog10), Now(p => Centre(p.Y, p.ZoomLog10)), now is { } b && !Same(b.Y, stored.Y)),
            new("Zoom", Zoom(stored.ZoomLog10), Now(p => Zoom(p.ZoomLog10)), now is { } z && Math.Abs(z.ZoomLog10 - stored.ZoomLog10) > 1e-9),
            // A region stores no turn: nothing to compare, and nothing a capture would keep.
            new("Rotation", "not stored", Now(p => p.Turn.ToString("0.##", CultureInfo.InvariantCulture) + "°"), false),
            new("Iterations", stored.Iterations > 0 ? stored.Iterations.ToString(CultureInfo.InvariantCulture) : "from the quality",
                Now(p => p.Iterations > 0 ? p.Iterations.ToString(CultureInfo.InvariantCulture) : "from the quality"), Differs(p => p.Iterations)),
        ];
        if (!force && rows.SequenceEqual(_rows)) return;
        _rows = rows;
        View.Clear();
        foreach (var r in rows) View.Add(r);
        ViewDiffers = rows.Any(r => r.Differs);
    }

    private readonly record struct Place(string Type, double[] X, double[] Y, double ZoomLog10, int Iterations, double Turn);

    private static Place Of(FractalViewState s) => new(s.FractalType.ToString(),
        [s.CenterX, s.CenterXLo, s.CenterX2, s.CenterX3, s.CenterX4, s.CenterX5, s.CenterX6, s.CenterX7],
        [s.CenterY, s.CenterYLo, s.CenterY2, s.CenterY3, s.CenterY4, s.CenterY5, s.CenterY6, s.CenterY7],
        s.ZoomLog10,
        s.IterLocked ? s.LockedIterations : s.PreferredIterations > 0 ? s.PreferredIterations : (s.Quality ?? QualityPreset.Standard).ComputeIterationsLog10(s.ZoomLog10),
        s.ViewRotationDeg);

    private static bool Same(double[] a, double[] b)
    {
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
            if ((i < a.Length ? a[i] : 0) != (i < b.Length ? b[i] : 0)) return false;
        return true;
    }

    // As many decimals as tell two pixels apart at this zoom.
    private static string Centre(double[] parts, double zoomLog10)
    {
        double P(int i) => i < parts.Length ? parts[i] : 0;
        // The shortest digits of a plain number: -0.7, not -0.69999….
        string s = P(1) == 0 && P(2) == 0 && Math.Abs(P(0)) is 0 or (> 1e-4 and < 1e6) ? P(0).ToString("R", CultureInfo.InvariantCulture)
            : QdCoordCodec.FormatCoordSingle(P(0), P(1), P(2), P(3));
        int decimals = Math.Clamp((int)Math.Ceiling(zoomLog10) + 4, 6, 40), dot = s.IndexOf('.');
        return dot >= 0 && s.Length > dot + 1 + decimals ? s[..(dot + 1 + decimals)] + "…" : s;
    }

    private static string Zoom(double log10) => log10 is > -4 and < 6
        ? Math.Pow(10, log10).ToString("0.####", CultureInfo.InvariantCulture)
        : string.Create(CultureInfo.InvariantCulture, $"{Math.Pow(10, log10 - Math.Floor(log10)):0.###}e{Math.Floor(log10):0}");

    /// <summary>The picture of the live render, for a captured view.</summary>
    public Func<IImage?>? LivePicture { get; set; }

    /// <summary>The theme of the live render: a region without a theme of its own is drawn in it.</summary>
    public Func<string?>? LiveTheme { get; set; }

    private IImage? _picture;
    public IImage? Picture { get => _picture; private set => this.RaiseAndSetIfChanged(ref _picture, value); }

    private string _pictureNote = "";
    public string PictureNote { get => _pictureNote; private set => this.RaiseAndSetIfChanged(ref _pictureNote, value); }

    // First the small picture of the library (kept on disk), then a larger one in the theme the region opens with.
    private async void Draw()
    {
        _drawing?.Cancel();
        var mine = _drawing = new CancellationTokenSource();
        var ct = mine.Token;
        if (_captured != null) { Picture = LivePicture?.Invoke(); PictureNote = ""; return; }
        Picture = null;
        PictureNote = "Drawing…";
        string name = _model.OriginalName;
        try
        {
            var small = await Task.Run(() => _service.GetRegionThumbnailPng(name), ct);
            if (ct.IsCancellationRequested) return;
            if (small is { Length: > 0 }) { Picture = new Bitmap(new MemoryStream(small)); PictureNote = ""; }
            string? theme = _model.UseCuratedThemesOnly && _model.CuratedThemes?.FirstOrDefault(_infos.ContainsKey) is { } own ? own : LiveTheme?.Invoke();
            if (!string.IsNullOrEmpty(theme))
            {
                mine.CancelAfter(TimeSpan.FromSeconds(10));   // a deep region: the small one will do
                var px = await Task.Run(() => _service.RenderRegionPicture(name, theme, PictureWidth, PictureHeight, ct), CancellationToken.None);
                if (!ReferenceEquals(_drawing, mine)) return;
                if (px != null) { Picture = FractalParamsViewModel.ToBitmap(px, PictureWidth, PictureHeight); PictureNote = ""; }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) when (Picture == null) { }
        if (ReferenceEquals(_drawing, mine) && Picture == null) PictureNote = "No picture: open the region to see it.";
    }

    private void Capture()
    {
        if (_liveViewProvider?.Invoke() is not { } live) { Say("There is no live view to capture.", warning: true); return; }
        _captured = live.Copy(ShellViewModel.Copy(live.FractalParameters));   // what is on the screen now, wherever the view goes before the save
        CaptureChanged();
        Say("");
    }

    private void CaptureChanged()
    {
        this.RaisePropertyChanged(nameof(GeometryWillRecapture));
        this.RaisePropertyChanged(nameof(StoredTitle));
        RefreshCurrent(force: true);
        Touch();
        Draw();
    }

    // ── what is edited ────────────────────────────────────────────────────

    private string _name = "";
    public string Name { get => _name; set { this.RaiseAndSetIfChanged(ref _name, value ?? ""); Touch(); } }

    private string _description = "";
    public string Description { get => _description; set { this.RaiseAndSetIfChanged(ref _description, value ?? ""); Touch(); } }

    public ObservableCollection<string> AnimationNames { get; } = [];

    private string _animation = NoneSentinel;
    /// <summary>The attached animation, or "None".</summary>
    public string? SelectedAnimation
    {
        get => _animation;
        set
        {
            if (_filling || value == null) return;   // the list is being filled
            this.RaiseAndSetIfChanged(ref _animation, value);
            this.RaisePropertyChanged(nameof(Moves));
            Touch();
        }
    }

    private bool _autoStart = true;
    /// <summary>#256 — off: opening the region holds its animation until F8.</summary>
    public bool AutoStart { get => _autoStart; set { this.RaiseAndSetIfChanged(ref _autoStart, value); Touch(); } }

    /// <summary>The region has something to start.</summary>
    public bool Moves => _animation != NoneSentinel || (ShowCycleToggle && _cycle);

    /// <summary>Palette rotation belongs to Acid Fog.</summary>
    public bool ShowCycleToggle => (_captured?.FractalType.ToString() ?? _model.FractalTypeName) == nameof(FractalType.AcidWarp);

    private bool _cycle;
    public bool CycleEnabled { get => _cycle; set { this.RaiseAndSetIfChanged(ref _cycle, value); this.RaisePropertyChanged(nameof(Moves)); ShowWarp(); Touch(); } }

    public bool HasLightingOverride => _model.HasLightingOverride;
    public IReadOnlyList<string> LightingChoices { get; private set; } = [LeaveLighting, StockLighting];

    private string _lighting = LeaveLighting;
    /// <summary>What opening the region does with the lighting. A saved override always wins, so "authoritative" (#295)
    /// only says something when there is none: back to stock.</summary>
    public string? Lighting
    {
        get => _lighting;
        set
        {
            if (_filling || value == null) return;
            this.RaiseAndSetIfChanged(ref _lighting, value);
            this.RaisePropertyChanged(nameof(LightingNote));
            Touch();
        }
    }

    public string LightingNote => (_lighting switch
    {
        SavedLighting => "Opening the region sets the lighting saved in it.",
        StockLighting => "Opening the region sets the stock lighting, so it looks the same everywhere.",
        _ => "Opening the region keeps the lighting that is set at the moment.",
    }) + (_model.HasLightingOverride && _lighting != SavedLighting ? " Saving removes the lighting saved in the region." : "");

    public bool HasEmbeddedWatermark => _model.HasEmbeddedWatermark;

    private bool _watermark = true;
    public bool KeepEmbeddedWatermark { get => _watermark; set { this.RaiseAndSetIfChanged(ref _watermark, value); Touch(); } }

    // ── themes ────────────────────────────────────────────────────────────

    private readonly List<string> _chosen = [];
    private string _themeUse = AnyTheme;

    /// <summary>"Only chosen": opening the region sets the first chosen theme.</summary>
    public string? ThemeUse
    {
        get => _themeUse;
        set
        {
            if (_filling || value == null) return;
            this.RaiseAndSetIfChanged(ref _themeUse, value);
            this.RaisePropertyChanged(nameof(ThemeNote));
            Touch();
        }
    }

    public string ThemeNote => _themeUse == AnyTheme ? "Opening the region keeps the theme that is set."
        : _chosen.Count == 0 ? "Choose at least one theme, or this has no effect."
        : $"Opening the region sets \"{_chosen[0]}\".";

    public ObservableCollection<RegionThemeChip> Chosen { get; } = [];
    public string ChosenText => _chosen.Count == 0 ? "none chosen" : $"{_chosen.Count} chosen";

    /// <summary>The list: headers, and the themes of the open groups.</summary>
    public ObservableCollection<RegionThemeRow> Themes { get; } = [];

    private string _filter = "";
    public string ThemeFilter { get => _filter; set { this.RaiseAndSetIfChanged(ref _filter, value ?? ""); FillThemes(); } }

    private void LoadThemes()
    {
        var infos = _service.EnumerateThemeInfos(null);
        // A service without details names them only.
        if (infos.Count == 0) infos = _service.EnumerateThemeNames().Select(n => new ThemeInfo(n, "", "Themes", "", true, null)).ToList();
        foreach (var g in infos.GroupBy(i => string.IsNullOrEmpty(i.Category) ? "Other" : i.Category).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            _headers.Add(new RegionThemeRow(g.Key, null));
            _groups[g.Key] = g.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).Select(i => new RegionThemeRow(g.Key, i)).ToList();
            foreach (var i in g) _infos.TryAdd(i.Name, i);
        }
    }

    // #2514 — the themes of a region that cycles its palette are shown doing so.
    private void ShowWarp()
    {
        Func<string, WarpFrames?>? frames = ShowCycleToggle && _cycle ? name => WarpFrames.Of(_service.SampleWarp, name) : null;
        foreach (var r in _groups.Values.SelectMany(g => g)) r.ShowWarp(frames);
    }

    public bool IsChosen(string name) => _chosen.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Put a theme into the chosen ones (last), or take it out.</summary>
    public void Choose(string name, bool on)
    {
        int i = _chosen.FindIndex(t => string.Equals(t, name, StringComparison.OrdinalIgnoreCase));
        if (i >= 0 == on) return;
        if (on) _chosen.Add(name); else _chosen.RemoveAt(i);
        ThemesChanged(fill: false);
        Touch();
    }

    private void MakeFirst(string name)
    {
        if (_chosen.Remove(name)) _chosen.Insert(0, name);
        ThemesChanged(fill: false);
        Touch();
    }

    private void ThemesChanged(bool fill = true)
    {
        Chosen.Clear();
        for (int i = 0; i < _chosen.Count; i++) Chosen.Add(new RegionThemeChip(_chosen[i], i == 0));
        foreach (var h in _headers)
        {
            int on = 0;
            foreach (var r in _groups[h.Group]) if (r.IsChosen = IsChosen(r.Text)) on++;
            h.Count = on > 0 ? $"{on} of {_groups[h.Group].Count}" : _groups[h.Group].Count.ToString(CultureInfo.InvariantCulture);
            if (fill) h.IsOpen = on > 0;
        }
        this.RaisePropertyChanged(nameof(ChosenText));
        this.RaisePropertyChanged(nameof(ThemeNote));
        if (fill) { ShowWarp(); FillThemes(); }
    }

    private void ToggleGroup(RegionThemeRow header)
    {
        header.IsOpen = !header.IsOpen;
        FillThemes();
    }

    private void FillThemes()
    {
        var words = _filter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var rows = new List<RegionThemeRow>();
        foreach (var h in _headers)
        {
            if (words.Length == 0)
            {
                rows.Add(h);
                if (h.IsOpen) rows.AddRange(_groups[h.Group]);
                continue;
            }
            var hits = _groups[h.Group].Where(r => words.All(w => (r.Text + " " + r.Group).Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
            if (hits.Count > 0) { rows.Add(h); rows.AddRange(hits); }
        }
        Themes.Clear();
        foreach (var r in rows) Themes.Add(r);
    }

    // ── changes, status ───────────────────────────────────────────────────

    private Look Now() => new(_name.Trim(), _description, _animation, _autoStart, _themeUse, string.Join('\n', _chosen), _cycle, _lighting, _watermark);

    public int ChangeCount { get; private set; }
    public string ChangeText => ChangeCount == 0 ? "" : ChangeCount == 1 ? "1 change" : ChangeCount + " changes";
    public bool HasChanges => ChangeCount > 0;

    private void Touch()
    {
        if (_filling) return;
        var (a, b) = (_saved, Now());
        ChangeCount = new[]
        {
            a.Name != b.Name, a.Description != b.Description, a.Animation != b.Animation, a.AutoStart != b.AutoStart, a.ThemeUse != b.ThemeUse,
            a.Themes != b.Themes, a.Cycle != b.Cycle, a.Lighting != b.Lighting, a.Watermark != b.Watermark, _captured != null,
        }.Count(x => x);
        this.RaisePropertyChanged(nameof(ChangeCount));
        this.RaisePropertyChanged(nameof(ChangeText));
        this.RaisePropertyChanged(nameof(HasChanges));
        this.RaisePropertyChanged(nameof(ShowCycleToggle));
        this.RaisePropertyChanged(nameof(Moves));
        if (ChangeCount > 0 && _status.Length > 0) Say("");
    }

    private string _status = "";
    public string Status => _status;
    public bool StatusIsWarning { get; private set; }

    private void Say(string text, bool warning = false)
    {
        (_status, StatusIsWarning) = (text, warning);
        this.RaisePropertyChanged(nameof(StatusIsWarning));
        this.RaisePropertyChanged(nameof(Status));
    }

    /// <summary>What a batch command takes to draw this region.</summary>
    public string CommandText => $"{BatchFlags.Region} {ShellQuoting.Quote(_model.OriginalName, ShellQuoting.Default)}";

    // ── commands ──────────────────────────────────────────────────────────

    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> RevertCommand { get; }
    public ReactiveCommand<Unit, Unit> CloseCommand { get; }
    public ReactiveCommand<Unit, Unit> CaptureCurrentViewCommand { get; }
    public ReactiveCommand<Unit, Unit> GoToCommand { get; }
    public ReactiveCommand<Unit, Unit> EditWatermarkCommand { get; }
    public ReactiveCommand<Unit, Unit> CopyCommand { get; }
    public ReactiveCommand<string, Unit> RemoveThemeCommand { get; }
    public ReactiveCommand<string, Unit> MakeFirstCommand { get; }
    public ReactiveCommand<RegionThemeRow, Unit> ToggleGroupCommand { get; }

    /// <summary>A region was written: the region it was edited from, its name now, and whether it is a copy.</summary>
    public event Action<string, string, bool>? RegionSaved;
    public event Action<string>? GoToRequested, CopyRequested, ExportRequested, DeleteRequested;
    public event Action? EditWatermarkRequested;
    public event EventHandler? CloseRequested;
    public event EventHandler<ThemeMessageEventArgs>? MessageRequested;

    public void Export() => ExportRequested?.Invoke(_model.OriginalName);
    public void Delete() => DeleteRequested?.Invoke(_model.OriginalName);

    /// <summary>Back to the region as it is saved, the captured view too.</summary>
    public void Revert()
    {
        if (_service.GetRegionForEdit(_model.OriginalName) is { } model) Load(model);
        else Load(_model);
    }

    /// <summary>The library has changed: a region deleted elsewhere closes the editor.</summary>
    public void LibraryChanged()
    {
        if (_saving) return;   // a rename: the name edited here is just going
        if (_gone = _service.GetRegionForEdit(_model.OriginalName) == null) { CloseRequested?.Invoke(this, EventArgs.Empty); return; }
        var names = _service.EnumerateRegionNames();
        if (names.SequenceEqual(Names)) return;
        _filling = true;
        try { Names.Clear(); foreach (var n in names) Names.Add(n); }
        finally { _filling = false; }
        ListName();
    }

    /// <summary>Save, or with a name: save a copy under it and go on with the copy.</summary>
    public bool Save(string? copyName)
    {
        string name = (copyName ?? _name).Trim();
        if (name.Length == 0) { Say("The region needs a name.", warning: true); return false; }

        var edits = new RegionEditModel
        {
            OriginalName = _model.OriginalName,
            IsBuiltIn = _model.IsBuiltIn,
            SaveAsCopy = copyName != null,
            Name = name,
            Description = _description,
            AnimationName = _animation == NoneSentinel ? null : _animation,
            AutoStartAnimation = _autoStart,
            CuratedThemes = _chosen.Count > 0 ? [.. _chosen] : null,
            UseCuratedThemesOnly = _themeUse == OnlyChosen,
            CycleEnabled = _cycle,
            KeepLightingOverride = _lighting == SavedLighting,
            LightingIsAuthoritative = _lighting == StockLighting || (_lighting == SavedLighting && _model.LightingIsAuthoritative),
            KeepEmbeddedWatermark = _watermark,
        };
        string from = _model.OriginalName;
        var result = _service.UpdateRegionMetadata(edits, _captured);
        if (!result.Success) { Say(result.ErrorMessage ?? "The region could not be saved.", warning: true); return false; }

        string saved = result.SavedName ?? name;
        _saving = true;
        try { RegionSaved?.Invoke(from, saved, result.Cloned); }
        finally { _saving = false; }
        if (_service.GetRegionForEdit(saved) is { } model) Load(model);
        Say(result.Cloned ? $"Saved as \"{saved}\". \"{from}\" is unchanged." : "Saved.");
        return true;
    }

    private Task RaiseMessageAsync(ThemeMessageEventArgs args)
    {
        var handler = MessageRequested;
        handler?.Invoke(this, args);
        if (handler == null) args.Completion.TrySetResult(true);
        return args.Completion.Task;
    }
}
