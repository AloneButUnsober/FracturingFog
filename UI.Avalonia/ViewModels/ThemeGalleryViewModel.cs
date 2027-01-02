// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/ThemeGalleryViewModel.cs
//
// #2058 — state behind the toolbar Color Theme gallery (Views/ThemePickerView):
// palette families as cards (ThemeFamilies.Fold) with a gradient swatch and a
// chip per kind variant; search, category rail (+ ★ Favourites), Kind chips and
// a visible "Compatible with <type>" toggle; hover previews live, click / Enter
// applies, Esc reverts; ‹ › / wheel / [ ] step through the filtered variants.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;

using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.Models;
using FracturingFog.Pickers;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>A kind-variant chip on a theme card.</summary>
public sealed class ThemeVariantChipViewModel : ViewModelBase
{
    public ThemeVariantChipViewModel(ThemeCardViewModel card, ThemeVariant variant, int index)
    {
        Card = card; Variant = variant; Index = index;
    }
    public ThemeCardViewModel Card { get; }
    public ThemeVariant Variant { get; }
    public int Index { get; }
    public string Label => Variant.Label;
    public string ThemeName => Variant.Theme.Name;
    public string Tip => $"{Variant.Theme.Name}  ({Index + 1})";

    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => this.RaiseAndSetIfChanged(ref _isSelected, value); }
}

/// <summary>One palette family card.</summary>
public sealed class ThemeCardViewModel : ViewModelBase
{
    public ThemeCardViewModel(ThemeFamily family, string? currentTheme, bool favourite)
    {
        Family = family;
        _isFavourite = favourite;
        Variants = family.Variants.Select((v, i) => new ThemeVariantChipViewModel(this, v, i)).ToList();
        var cur = Variants.FirstOrDefault(v => v.ThemeName == currentTheme);
        IsCurrent = cur != null;
        Select(cur ?? Variants[0]);
    }

    public ThemeFamily Family { get; }
    public string Name => Family.Name;
    public string Category => Family.Category;
    public IReadOnlyList<ThemeVariantChipViewModel> Variants { get; }
    public bool HasManyVariants => Variants.Count > 1;
    private bool _isCurrent;
    public bool IsCurrent { get => _isCurrent; set => this.RaiseAndSetIfChanged(ref _isCurrent, value); }

    private ThemeVariantChipViewModel _selected = null!;
    public ThemeVariantChipViewModel Selected => _selected;
    public string Description => string.IsNullOrWhiteSpace(_selected.Variant.Theme.Description)
        ? _selected.ThemeName : _selected.ThemeName + "\n" + _selected.Variant.Theme.Description;

    private IBrush? _swatch;
    public IBrush? Swatch => _swatch;

    private Func<string, WarpFrames?>? _warp;
    private WarpFrames? _frames;

    /// <summary>#2514 — how the swatch moves under Warp; null while it stands still. Made when a card is shown.</summary>
    public WarpFrames? WarpFrames => _warp == null ? null : _frames ??= _warp(_selected.ThemeName);

    internal void ShowWarp(Func<string, WarpFrames?>? frames)
    {
        _warp = frames;
        _frames = null;
        this.RaisePropertyChanged(nameof(WarpFrames));
    }

    public void Select(ThemeVariantChipViewModel v)
    {
        foreach (var x in Variants) x.IsSelected = ReferenceEquals(x, v);
        _selected = v;
        _swatch = ThemeGalleryViewModel.BuildSwatch(v.Variant.Theme.Swatch);
        this.RaisePropertyChanged(nameof(Selected));
        _frames = null;
        this.RaisePropertyChanged(nameof(Swatch));
        this.RaisePropertyChanged(nameof(WarpFrames));
        this.RaisePropertyChanged(nameof(Description));
    }

    private bool _isFavourite;
    public bool IsFavourite { get => _isFavourite; set => this.RaiseAndSetIfChanged(ref _isFavourite, value); }

    private bool _isHighlighted;
    public bool IsHighlighted { get => _isHighlighted; set => this.RaiseAndSetIfChanged(ref _isHighlighted, value); }
}

/// <summary>The cards side by side in the gallery.</summary>
public sealed record ThemeCardRow(IReadOnlyList<ThemeCardViewModel> Cards);

/// <summary>Toolbar Color Theme gallery (#2058).</summary>
public sealed class ThemeGalleryViewModel : ViewModelBase, IPickerModel
{
    public const string PickerId = "theme";
    private const string FavRail = "*fav";

    private readonly Func<FractalType?, IReadOnlyList<ThemeInfo>> _source;
    private readonly Func<FractalType> _currentType;
    private readonly Func<string?> _currentTheme;
    private readonly Action<string> _preview;
    private readonly Action<string> _apply;
    private readonly PickerStateStore? _store;

    private List<ThemeFamily> _families = new();
    private string? _originalTheme;    // the one that is set, whatever is previewed
    private string? _previewed;
    private bool _open;
    private readonly DispatcherTimer _hoverTimer;
    private string? _pendingPreview;
    private bool _pendingShow;         // _pendingPreview comes from the arrow keys while browsing

    /// <param name="source">Theme list for a compat type (null = all compatible).</param>
    /// <param name="currentType">Active fractal type (compat toggle).</param>
    /// <param name="currentTheme">Active theme name.</param>
    /// <param name="preview">Recolour the render with a theme, without committing.</param>
    /// <param name="apply">Commit a theme (the normal toolbar path).</param>
    /// <param name="store">Favourites / recents store.</param>
    public ThemeGalleryViewModel(Func<FractalType?, IReadOnlyList<ThemeInfo>> source, Func<FractalType> currentType,
        Func<string?> currentTheme, Action<string> preview, Action<string> apply, PickerStateStore? store)
    {
        _source = source; _currentType = currentType; _currentTheme = currentTheme;
        _preview = preview; _apply = apply; _store = store;
        _hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            if (_pendingPreview == null) return;
            if (_pendingShow && _browsing) Show(_pendingPreview);
            else Preview(_pendingPreview);
        };
        ApplyCardCommand = ReactiveCommand.Create<ThemeCardViewModel>(c => Apply(c.Selected.ThemeName));
        ApplyVariantCommand = ReactiveCommand.Create<ThemeVariantChipViewModel>(v => Apply(v.ThemeName));
        ToggleFavouriteCommand = ReactiveCommand.Create<ThemeCardViewModel>(ToggleFavourite);
        SelectKindCommand = ReactiveCommand.Create<PickerChipViewModel>(c =>
        {
            foreach (var k in KindChips) k.IsSelected = ReferenceEquals(k, c);
            Refresh();
        });
    }

    /// <summary>Raised when a pick should close the panel; not while <see cref="Browsing"/>.</summary>
    public event Action? CloseRequested;

    public ObservableCollection<ThemeCardViewModel> Cards { get; } = new();
    public ObservableCollection<PickerRailItem> Rail { get; } = new();
    public ObservableCollection<PickerChipViewModel> KindChips { get; } = new();

    public ReactiveCommand<ThemeCardViewModel, Unit> ApplyCardCommand { get; }
    public ReactiveCommand<ThemeVariantChipViewModel, Unit> ApplyVariantCommand { get; }
    public ReactiveCommand<ThemeCardViewModel, Unit> ToggleFavouriteCommand { get; }
    public ReactiveCommand<PickerChipViewModel, Unit> SelectKindCommand { get; }

    private string _search = "";
    public string Search
    {
        get => _search;
        set { if (this.RaiseAndSetIfChangedReturnsChanged(ref _search, value ?? "")) Refresh(); }
    }

    private bool _compatibleOnly;
    /// <summary>"Compatible with &lt;current type&gt;" — the old right-click
    /// ByFractalCompat sort, now a visible toggle.</summary>
    public bool CompatibleOnly
    {
        get => _compatibleOnly;
        set { if (this.RaiseAndSetIfChangedReturnsChanged(ref _compatibleOnly, value)) Reload(); }
    }

    public string CompatibleLabel => $"Compatible with {FractalTypeCatalog.LabelOf(_currentType())}";

    private PickerRailItem? _selectedRail;
    public PickerRailItem? SelectedRail
    {
        get => _selectedRail;
        set
        {
            if (Equals(_selectedRail, value)) return;
            _selectedRail = value;
            this.RaisePropertyChanged();
            if (!_rebuildingRail) Refresh();
        }
    }

    // ── Swatches under Warp (#2514) ───────────────────────────────────────

    /// <summary><c>IColorThemeService.SampleWarp</c>. Null: the gallery has no such button.</summary>
    public Func<string, int, int, uint[]?>? WarpSource { get; init; }

    private readonly Dictionary<string, WarpFrames?> _warpFrames = new();
    private bool _showWarp;

    /// <summary>The swatches of the gallery move as Warp moves the themes; the picture is left alone.</summary>
    public bool ShowWarp
    {
        get => _showWarp;
        set
        {
            if (_showWarp == value) return;
            this.RaiseAndSetIfChanged(ref _showWarp, value);
            foreach (var c in Cards) c.ShowWarp(WarpOf);
        }
    }

    public bool HasShowWarp => WarpSource != null;
    public bool CanShowWarp => !MotionPreference.Reduced;
    public string ShowWarpTip => CanShowWarp
        ? "The swatches move as Warp moves each theme. The picture stays as it is."
        : "The system is set to show less motion, so the swatches stand still.";

    private Func<string, WarpFrames?>? WarpOf => !_showWarp ? null : name =>
    {
        if (!_warpFrames.TryGetValue(name, out var f)) _warpFrames[name] = f = WarpFrames.Of(WarpSource, name);
        return f;
    };

    private ThemeCardViewModel? _highlighted;
    public ThemeCardViewModel? Highlighted
    {
        get => _highlighted;
        set
        {
            if (ReferenceEquals(_highlighted, value)) return;
            if (_highlighted != null) _highlighted.IsHighlighted = false;
            _highlighted = value;
            if (_highlighted != null) _highlighted.IsHighlighted = true;
            this.RaisePropertyChanged();
        }
    }

    public int ResultCount => Cards.Count;

    /// <summary>Board 3 search-box count: "16 families · 38 themes" shown.</summary>
    public string CountLabel
    {
        get
        {
            int themes = Cards.Sum(c => c.Variants.Count == 0 ? 1 : c.Variants.Count);
            return $"{Cards.Count} {(Cards.Count == 1 ? "family" : "families")} · {themes} {(themes == 1 ? "theme" : "themes")}";
        }
    }

    /// <summary>Top line of the toolbar button: family + variant.</summary>
    public string CurrentFamilyLabel
    {
        get
        {
            var name = _currentTheme();
            if (string.IsNullOrEmpty(name)) return "Theme";
            var (family, _) = ThemeFamilies.Split(name);
            var info = _families.SelectMany(f => f.Variants).FirstOrDefault(v => v.Theme.Name == name);
            return info != null ? $"{info.Theme.Category} · {info.Label}" : family;
        }
    }

    /// <summary>Gradient of the current theme (Control Center Home / Look, #2063).</summary>
    /// <summary>Board 1 theme button caption: the current theme's category ("Theme · Mandelbrot Standard").</summary>
    public string CurrentCategory
    {
        get
        {
            var name = _currentTheme();
            var info = string.IsNullOrEmpty(name) ? null : _families.SelectMany(f => f.Variants).FirstOrDefault(v => v.Theme.Name == name);
            return info?.Theme.Category ?? "";
        }
    }

    /// <summary>Board 1 theme button kind badge ("Gradient", "Smooth", ...); empty when unknown.</summary>
    public string CurrentKind
    {
        get
        {
            var name = _currentTheme();
            var info = string.IsNullOrEmpty(name) ? null : _families.SelectMany(f => f.Variants).FirstOrDefault(v => v.Theme.Name == name);
            return info?.Label ?? "";
        }
    }

    public IBrush CurrentSwatch
    {
        get
        {
            EnsureLoaded();
            var name = _currentTheme();
            var v = _families.SelectMany(f => f.Variants).FirstOrDefault(x => x.Theme.Name == name);
            return BuildSwatch(v?.Theme.Swatch);
        }
    }

    /// <summary>Second line of the toolbar button: the theme name.</summary>
    public string CurrentName => _currentTheme() is { Length: > 0 } n ? n : "(none)";

    /// <summary>Call when the active theme changes elsewhere so the button updates.</summary>
    public void NotifyCurrentChanged()
    {
        if (_families.Count == 0) EnsureLoaded();
        if (_open)
        {
            _originalTheme = _currentTheme();
            _previewed = null;
            foreach (var c in Cards) c.IsCurrent = c.Variants.Any(v => v.ThemeName == _originalTheme);
        }
        this.RaisePropertyChanged(nameof(CurrentFamilyLabel));
        this.RaisePropertyChanged(nameof(CurrentName));
        this.RaisePropertyChanged(nameof(CurrentSwatch));
        this.RaisePropertyChanged(nameof(CurrentCategory));
        this.RaisePropertyChanged(nameof(CurrentKind));
    }

    /// <summary>Gradient brush for a sampled swatch.</summary>
    public static IBrush BuildSwatch(uint[]? swatch)
    {
        if (swatch == null || swatch.Length == 0) return new SolidColorBrush(Color.Parse("#333"));
        var b = new LinearGradientBrush
        {
            StartPoint = new global::Avalonia.RelativePoint(0, 0.5, global::Avalonia.RelativeUnit.Relative),
            EndPoint = new global::Avalonia.RelativePoint(1, 0.5, global::Avalonia.RelativeUnit.Relative),
        };
        for (int i = 0; i < swatch.Length; i++)
            b.GradientStops.Add(new GradientStop(Color.FromUInt32(swatch[i] | 0xFF000000u),
                swatch.Length == 1 ? 0 : (double)i / (swatch.Length - 1)));
        return b;
    }

    private void EnsureLoaded()
    {
        if (_families.Count == 0) Reload(refresh: false);
    }

    private void Reload(bool refresh = true)
    {
        IReadOnlyList<ThemeInfo> infos;
        try { infos = _source(_compatibleOnly ? _currentType() : null); }
        catch { infos = Array.Empty<ThemeInfo>(); }
        if (_compatibleOnly) infos = infos.Where(i => i.Compatible).ToList();
        _families = ThemeFamilies.Fold(infos);

        // Kind chips: All + every kind present (keep the current pick).
        string? keepKind = KindChips.FirstOrDefault(k => k.IsSelected)?.Chip.Tag;
        KindChips.Clear();
        KindChips.Add(new PickerChipViewModel(new PickerChip("", "All kinds")));
        foreach (var kind in infos.Select(i => i.Kind).Distinct().OrderBy(k => k, StringComparer.Ordinal))
            KindChips.Add(new PickerChipViewModel(new PickerChip(kind, ThemeFamilies.KindLabel(kind))));
        var sel = KindChips.FirstOrDefault(k => k.Chip.Tag == keepKind) ?? KindChips[0];
        sel.IsSelected = true;
        this.RaisePropertyChanged(nameof(CompatibleLabel));
        if (refresh) Refresh();
    }

    /// <summary>Opening: reload the library, clear filters, remember the theme to revert to.</summary>
    public void Open()
    {
        _originalTheme = _currentTheme();
        _previewed = null;
        _open = true;
        _search = "";
        this.RaisePropertyChanged(nameof(Search));
        _selectedRail = null;
        _warpFrames.Clear();   // a theme may have been edited
        this.RaisePropertyChanged(nameof(CanShowWarp));
        this.RaisePropertyChanged(nameof(ShowWarpTip));
        Reload(refresh: false);
        foreach (var k in KindChips) k.IsSelected = k.Chip.Tag == "";
        Refresh();
        Highlighted = Cards.FirstOrDefault(c => c.IsCurrent) ?? Cards.FirstOrDefault();
    }

    /// <summary>Closing: undo a live preview.</summary>
    public void Closed()
    {
        _open = false;
        EndHover();
    }

    private void EndHover()
    {
        _hoverTimer.Stop();
        _pendingPreview = null;
        if (_previewed != null && !string.IsNullOrEmpty(_originalTheme) && _previewed != _originalTheme)
            _preview(_originalTheme!);
        _previewed = null;
    }

    // ── Browsing (#2479, a pinned panel) ──────────────────────────────────

    private bool _browsing;
    private string? _shown;   // by browsing, and not kept yet

    /// <inheritdoc/>
    public bool Browsing
    {
        get => _browsing;
        set
        {
            if (_browsing == value) return;
            if (!value) Keep();
            _browsing = value;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(FooterText));
            this.RaisePropertyChanged(nameof(HoverHint));
        }
    }

    /// <inheritdoc/>
    public IBrowseUndo? Undo { get; set; }

    /// <summary>The footer's keys as they work now.</summary>
    public string FooterText => _browsing
        ? "← → ↑ ↓ show at once    Enter keep    Esc back to before    1–4 after an arrow: switch kind    Ctrl+F favourite"
        : "← → ↑ ↓ move    Enter apply    1–4 after an arrow: switch kind    Ctrl+F favourite    [ ] step themes from the toolbar";

    public string HoverHint => _browsing
        ? "Hover a card to preview · click or arrow keys set it"
        : "Hover a card to preview live · click to apply · Esc reverts";

    private void Show(string themeName)
    {
        _hoverTimer.Stop();
        _pendingPreview = null;
        _pendingShow = false;
        if (themeName == _originalTheme && _previewed == null) return;
        Undo?.Before(null, _originalTheme);
        _shown = themeName;
        _originalTheme = themeName;
        _previewed = null;
        _apply(themeName);
        NotifyCurrentChanged();
    }

    private void ShowSoon()
    {
        if (!_browsing || _highlighted == null) return;
        _pendingPreview = _highlighted.Selected.ThemeName;
        _pendingShow = true;
        _hoverTimer.Stop();
        _hoverTimer.Start();
    }

    /// <inheritdoc/>
    public void Opening() => Open();

    /// <inheritdoc/>
    public void Keep()
    {
        if (_pendingShow) _hoverTimer.Stop();
        if (_shown is not { } name) return;
        _shown = null;
        Undo?.Forget();
        _store?.AddRecent(PickerId, name);
    }

    /// <inheritdoc/>
    public void Revert()
    {
        _hoverTimer.Stop();
        _pendingPreview = null;
        if (_shown == null) return;
        _shown = null;
        _previewed = null;
        Undo?.Restore();
        NotifyCurrentChanged();
    }

    /// <inheritdoc/>
    public void PointerLeft()
    {
        if (_browsing && !_pendingShow) EndHover();
    }

    /// <summary>The fractal type has changed: "Compatible with" means another one now.</summary>
    public void NotifyTypeChanged()
    {
        if (!_open) return;
        this.RaisePropertyChanged(nameof(CompatibleLabel));
        if (_compatibleOnly) Reload();
    }

    private bool _rebuildingRail;

    private void Refresh()
    {
        string? kind = KindChips.FirstOrDefault(k => k.IsSelected)?.Chip.Tag;
        if (kind == "") kind = null;
        var fav = _store?.Favourites(PickerId) ?? new HashSet<string>();
        string current = _currentTheme() ?? "";

        bool Matches(ThemeFamily f, string? railGroup)
        {
            if (railGroup == FavRail && !fav.Contains(f.Name)) return false;
            if (railGroup != null && railGroup != FavRail && f.Category != railGroup) return false;
            if (kind != null && !f.Variants.Any(v => v.Theme.Kind == kind)) return false;
            if (!string.IsNullOrWhiteSpace(_search))
            {
                string hay = (f.Name + " " + f.Category + " " + string.Join(" ", f.Variants.Select(v => v.Theme.Name + " " + v.Label + " " + v.Theme.Kind))).ToLowerInvariant();
                foreach (var term in _search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                    if (!hay.Contains(term, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        // Rail: All, ★ Favourites, then categories with counts for search + kind.
        string? group = _selectedRail?.Group;
        _rebuildingRail = true;
        try
        {
            Rail.Clear();
            var all = new PickerRailItem(null, "All", _families.Count(f => Matches(f, null)));
            Rail.Add(all);
            // #2112 board 3: ★ Favourites sits at the bottom of the rail.
            var favItem = new PickerRailItem(FavRail, "★ Favourites", _families.Count(f => Matches(f, FavRail)));
            PickerRailItem? keep = group == FavRail ? favItem : null;
            foreach (var cat in _families.Select(f => f.Category).Distinct().OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
            {
                int n = _families.Count(f => Matches(f, cat));
                if (n == 0) continue;
                var item = new PickerRailItem(cat, cat, n);
                Rail.Add(item);
                if (cat == group) keep = item;
            }
            Rail.Add(favItem);
            _selectedRail = keep ?? all;
            this.RaisePropertyChanged(nameof(SelectedRail));
        }
        finally { _rebuildingRail = false; }

        string? prevHighlight = _highlighted?.Name;
        _highlighted = null;
        Cards.Clear();
        foreach (var f in _families)
            if (Matches(f, _selectedRail?.Group))
            {
                var card = new ThemeCardViewModel(f, current, fav.Contains(f.Name));
                if (_showWarp) card.ShowWarp(WarpOf);
                Cards.Add(card);
            }
        this.RaisePropertyChanged(nameof(ResultCount));
        this.RaisePropertyChanged(nameof(CountLabel));
        Highlighted = Cards.FirstOrDefault(c => c.Name == prevHighlight)
                      ?? (string.IsNullOrWhiteSpace(_search) ? Cards.FirstOrDefault(c => c.IsCurrent) : null)
                      ?? Cards.FirstOrDefault();
    }

    /// <summary>Pointer over a card / chip: preview it after a short settle.</summary>
    public void Hover(string themeName)
    {
        _pendingPreview = themeName;
        _pendingShow = false;
        _hoverTimer.Stop();
        _hoverTimer.Start();
    }

    private void Preview(string themeName)
    {
        if (themeName == (_previewed ?? _originalTheme)) return;
        _previewed = themeName;
        _preview(themeName);
    }

    /// <summary>Commit a theme and close; while browsing, set it and stay.</summary>
    public void Apply(string themeName)
    {
        if (_browsing) { Show(themeName); return; }
        _hoverTimer.Stop();
        _pendingPreview = null;
        _originalTheme = themeName;
        _previewed = null;
        _store?.AddRecent(PickerId, themeName);
        _apply(themeName);
        NotifyCurrentChanged();
        CloseRequested?.Invoke();
    }

    /// <summary>Enter: apply the highlighted card's selected variant.</summary>
    public void ApplyHighlighted()
    {
        if (_highlighted == null) return;
        Apply(_highlighted.Selected.ThemeName);
        if (_browsing) Keep();
    }

    /// <summary>1–4: switch the highlighted card's variant and preview it.</summary>
    public void SelectVariant(int index)
    {
        if (_highlighted == null || index < 0 || index >= _highlighted.Variants.Count) return;
        var v = _highlighted.Variants[index];
        _highlighted.Select(v);
        if (_browsing) Show(v.ThemeName);
        else Preview(v.ThemeName);
    }

    /// <summary>Arrow keys across the grid (<paramref name="columns"/> cards per row).</summary>
    public void MoveHighlight(int dx, int dy, int columns)
    {
        if (Cards.Count == 0) return;
        int idx = _highlighted == null ? -1 : Cards.IndexOf(_highlighted);
        int next = idx < 0 ? 0 : idx + dx + dy * Math.Max(1, columns);
        Highlighted = Cards[Math.Clamp(next, 0, Cards.Count - 1)];
        ShowSoon();
    }

    public void ToggleFavouriteHighlighted()
    {
        if (_highlighted != null) ToggleFavourite(_highlighted);
    }

    private void ToggleFavourite(ThemeCardViewModel? card)
    {
        if (card == null || _store == null) return;
        card.IsFavourite = _store.ToggleFavourite(PickerId, card.Name);
        if (_selectedRail?.Group == FavRail) Refresh();
    }

    /// <summary>
    /// ‹ › / wheel / [ ] from the toolbar: the next / previous theme across the
    /// gallery's current filter, in card order then variant order (wrapping).
    /// Applies directly — the gallery may be closed.
    /// </summary>
    public void Step(int delta)
    {
        EnsureLoaded();
        if (Cards.Count == 0) Refresh();
        var order = Cards.SelectMany(c => c.Family.Variants.Select(v => v.Theme.Name)).ToList();
        if (order.Count == 0) return;
        int idx = order.IndexOf(_currentTheme() ?? "");
        int next = idx < 0 ? (delta >= 0 ? 0 : order.Count - 1) : ((idx + delta) % order.Count + order.Count) % order.Count;
        _apply(order[next]);
        NotifyCurrentChanged();
    }
}
