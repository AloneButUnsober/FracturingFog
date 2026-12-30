// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/PickerViewModel.cs
//
// #2056 — state behind the shared picker flyout (Views/PickerFlyoutView):
// search, chip row, category rail with counts, grouped rows with ★, recents,
// keyboard highlight + detail pane, and ‹ › stepping over the filtered list.
// The filter / group / step logic itself is FracturingFog.Pickers.PickerQuery
// (UI-free, unit-tested); favourites + recents persist via PickerStateStore.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;
using System.Threading;

using Avalonia.Threading;

using FracturingFog.Pickers;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>One row of the picker list: a group header or an entry.</summary>
public sealed class PickerRowViewModel : ViewModelBase
{
    public PickerRowViewModel(string header, string? color = null, string? blurb = null, int count = 0)
    {
        Header = header;
        Color = color;
        Blurb = blurb;
        Count = count;
    }

    /// <summary>Entries under a header (board 4 "FRACTAL TYPES · 3").</summary>
    public int Count { get; }

    /// <summary>Header in capitals with its count, for the compact (Quick Switch) layout.</summary>
    public string HeaderCaps => (Header ?? "").ToUpperInvariant();

    public string CountText => Count > 0 ? "· " + Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";

    /// <summary>Header colour: the group colour, else the accent.</summary>
    public string HeaderColor => Color ?? "#C8C864";

    /// <summary>Row icon colour: the group colour, else the accent.</summary>
    public string IconColor { get; init; } = "#C8C864";

    public PickerRowViewModel(PickerEntry entry, bool favourite, bool current, string? badge = null)
    {
        Entry = entry;
        _isFavourite = favourite;
        IsCurrent = current;
        Badge = badge;
    }

    /// <summary>Header colour (#2112 board 2: coloured category headers), or null.</summary>
    public string? Color { get; }

    /// <summary>Header description shown after the name ("classic z → f(z) + c iteration").</summary>
    public string? Blurb { get; }

    /// <summary>Small tag at the right of an entry row ("2D", "3D"), or null.</summary>
    public string? Badge { get; }

    public bool HasBadge => !string.IsNullOrEmpty(Badge);
    public bool HasBlurb => !string.IsNullOrEmpty(Blurb);

    public PickerEntry? Entry { get; }
    public string? Header { get; }
    public bool IsHeader => Entry == null;
    public string Title => Entry?.Title ?? Header ?? "";
    public string? Subtitle => Entry?.Subtitle;

    private bool _isCurrent;
    public bool IsCurrent { get => _isCurrent; set => this.RaiseAndSetIfChanged(ref _isCurrent, value); }

    private bool _isFavourite;
    public bool IsFavourite { get => _isFavourite; set => this.RaiseAndSetIfChanged(ref _isFavourite, value); }

    private bool _isHighlighted;
    public bool IsHighlighted { get => _isHighlighted; set => this.RaiseAndSetIfChanged(ref _isHighlighted, value); }
}

/// <summary>One row of the category rail.</summary>
public sealed record PickerRailItem(string? Group, string Label, int Count, string? Color = null)
{
    public string Display => Count > 0 ? $"{Label}  ({Count})" : Label;

    /// <summary>Right-aligned count (board 2 rail).</summary>
    public string CountText => Count > 0 ? Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";

    /// <summary>Category dot colour; grey when the picker gives none.</summary>
    public string DotColor => Color ?? "#8A8A8A";
}

/// <summary>A button under the detail pane (#2112 board 2: "Regions for this type").</summary>
public sealed record PickerDetailAction(string Id, string Label);

/// <summary>A selectable chip.</summary>
public sealed class PickerChipViewModel : ViewModelBase
{
    public PickerChipViewModel(PickerChip chip) { Chip = chip; }
    public PickerChip Chip { get; }
    public string Label => Chip.Label;

    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => this.RaiseAndSetIfChanged(ref _isSelected, value); }
}

/// <summary>Upper-cases a string (board 2 caps captions; TextBlock has no text-transform).</summary>
public sealed class PickerUpperConverter : global::Avalonia.Data.Converters.IValueConverter
{
    public static readonly PickerUpperConverter Instance = new();
    public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => (value as string)?.ToUpperInvariant() ?? value;
    public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>Yellow for a favourite star, grey otherwise (#2112 board 3).</summary>
public sealed class ThemeStarBrushConverter : global::Avalonia.Data.Converters.IValueConverter
{
    public static readonly ThemeStarBrushConverter Instance = new();
    private static readonly global::Avalonia.Media.IBrush On = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.Parse("#FFCC00"));
    private static readonly global::Avalonia.Media.IBrush Off = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.Parse("#888888"));
    public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => value is true ? On : Off;
    public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>★ / ☆ for a favourite flag.</summary>
public sealed class PickerStarConverter : global::Avalonia.Data.Converters.IValueConverter
{
    public static readonly PickerStarConverter Instance = new();
    public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => value is true ? "★" : "☆";
    public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>Shared picker state (#2056).</summary>
public sealed class PickerViewModel : ViewModelBase, IPickerModel
{
    private readonly string _pickerId;
    private readonly IReadOnlyList<string> _groupOrder;
    private readonly Func<string, string> _groupLabel;
    private IReadOnlyList<PickerEntry> _entries = Array.Empty<PickerEntry>();
    private readonly PickerStateStore? _store;

    /// <param name="pickerId">Key for favourites / recents (e.g. "type").</param>
    /// <param name="chips">Chip row; the first chip is the default.</param>
    /// <param name="groupOrder">Rail / group order.</param>
    /// <param name="groupLabel">Group key → display label.</param>
    /// <param name="store">Favourites / recents store (null = not persisted).</param>
    public PickerViewModel(string pickerId, IReadOnlyList<PickerChip> chips, IReadOnlyList<string> groupOrder,
        Func<string, string>? groupLabel = null, PickerStateStore? store = null)
    {
        _pickerId = pickerId;
        _groupOrder = groupOrder;
        _groupLabel = groupLabel ?? (g => g);
        _store = store;
        Chips = new ObservableCollection<PickerChipViewModel>(chips.Select(c => new PickerChipViewModel(c)));
        if (Chips.Count > 0) Chips[0].IsSelected = true;

        SelectChipCommand = ReactiveCommand.Create<PickerChipViewModel>(c =>
        {
            foreach (var x in Chips) x.IsSelected = ReferenceEquals(x, c);
            Refresh();
        });
        ToggleFavouriteCommand = ReactiveCommand.Create<PickerRowViewModel>(ToggleFavourite);
        ChooseCommand = ReactiveCommand.Create<PickerRowViewModel>(r => { if (r?.Entry != null) Choose(r.Entry); });
        ChooseKeyCommand = ReactiveCommand.Create<string>(k =>
        {
            var e = _entries.FirstOrDefault(x => x.Key == k);
            if (e != null) Choose(e);
        });
        StepCommand = ReactiveCommand.Create<int>(d => Step(d));
    }

    /// <summary>Raised when the user picks an entry (click, Enter, stepper, recent chip).</summary>
    public event Action<PickerEntry>? Chosen;

    /// <summary>Raised after a pick so the host can close the panel; not while <see cref="Browsing"/>.</summary>
    public event Action? CloseRequested;

    public ObservableCollection<PickerChipViewModel> Chips { get; }
    public ObservableCollection<PickerRowViewModel> Rows { get; } = new();
    public ObservableCollection<PickerRailItem> Rail { get; } = new();
    public ObservableCollection<PickerEntry> RecentEntries { get; } = new();

    public ReactiveCommand<PickerChipViewModel, Unit> SelectChipCommand { get; }
    public ReactiveCommand<PickerRowViewModel, Unit> ToggleFavouriteCommand { get; }
    public ReactiveCommand<PickerRowViewModel, Unit> ChooseCommand { get; }
    public ReactiveCommand<string, Unit> ChooseKeyCommand { get; }
    public ReactiveCommand<int, Unit> StepCommand { get; }

    private string _search = "";
    public string Search
    {
        get => _search;
        set { if (this.RaiseAndSetIfChangedReturnsChanged(ref _search, value ?? "")) Refresh(); }
    }

    private PickerRailItem? _selectedRail;
    /// <summary>Category rail pick; its <see cref="PickerRailItem.Group"/> null = all.</summary>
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

    private string? _currentKey;
    /// <summary>Key of the active value (the one the button shows).</summary>
    public string? CurrentKey
    {
        get => _currentKey;
        set
        {
            if (this.RaiseAndSetIfChangedReturnsChanged(ref _currentKey, value))
            {
                RaiseCurrent();
                // Not a new list: that would lose the place it is scrolled to (#2479).
                foreach (var r in Rows) if (r.Entry != null) r.IsCurrent = r.Entry.Key == value;
                if (_highlighted == null) Highlighted = Rows.FirstOrDefault(r => r.IsCurrent);
                RaiseDetail();
            }
        }
    }

    /// <summary>The active entry, or null.</summary>
    public PickerEntry? Current => _entries.FirstOrDefault(e => e.Key == _currentKey);

    private PickerRowViewModel? _highlighted;
    /// <summary>Keyboard / hover highlight; drives the detail pane.</summary>
    public PickerRowViewModel? Highlighted
    {
        get => _highlighted;
        set
        {
            if (value != null && value.IsHeader) return;
            if (ReferenceEquals(_highlighted, value)) return;
            if (_highlighted != null) _highlighted.IsHighlighted = false;
            _highlighted = value;
            if (_highlighted != null) _highlighted.IsHighlighted = true;
            this.RaisePropertyChanged();
            RaiseDetail();
        }
    }

    private void RaiseDetail()
    {
        this.RaisePropertyChanged(nameof(Detail));
        this.RaisePropertyChanged(nameof(HasDetail));
        this.RaisePropertyChanged(nameof(DetailGroupLabel));
        this.RaisePropertyChanged(nameof(DetailMetaText));
        this.RaisePropertyChanged(nameof(DetailColor));
        this.RaisePropertyChanged(nameof(DetailNoteText));
        LoadPicture();
    }

    // ── A picture of the entry (#2494, the Examples picker) ───────────────

    /// <summary>Draws the entry for the detail pane; null: the picker has no pictures.</summary>
    public Func<PickerEntry, CancellationToken, Task<global::Avalonia.Media.IImage?>>? Picture { get; init; }

    private global::Avalonia.Media.IImage? _detailPicture;
    public global::Avalonia.Media.IImage? DetailPicture { get => _detailPicture; private set => this.RaiseAndSetIfChanged(ref _detailPicture, value); }

    public bool HasPictures => Picture != null;

    private PickerEntry? _pictured;
    private CancellationTokenSource? _drawing;

    /// <summary>How long the highlight has to rest before its picture is drawn.</summary>
    internal static TimeSpan PictureRest { get; set; } = TimeSpan.FromMilliseconds(120);

    private async void LoadPicture()
    {
        if (Picture is not { } draw || !_opened || Equals(_pictured, Detail)) return;
        _drawing?.Cancel();
        _pictured = Detail;
        if (Detail is not { } e) { DetailPicture = null; return; }
        var run = _drawing = new CancellationTokenSource();
        try
        {
            await Task.Delay(PictureRest, run.Token);
            DetailPicture = null;
            var made = await draw(e, run.Token);
            if (!run.IsCancellationRequested) DetailPicture = made;
        }
        catch (OperationCanceledException) { }
    }

    private bool _opened;

    private void RaiseCurrent()
    {
        this.RaisePropertyChanged(nameof(Current));
        this.RaisePropertyChanged(nameof(CurrentGroupLabel));
        this.RaisePropertyChanged(nameof(CurrentTitle));
    }

    /// <summary>Entry the detail pane shows (highlight, else the current value).</summary>
    public PickerEntry? Detail => _highlighted?.Entry ?? Current;

    /// <summary>True when the detail pane has something to show.</summary>
    public bool HasDetail => Detail != null;

    /// <summary>Category label of <see cref="Detail"/>.</summary>
    public string DetailGroupLabel => Detail == null ? "" : _groupLabel(Detail.Group);

    /// <summary>#2112 board 2 — optional group colour (rail dot, header, detail caption).</summary>
    public Func<string, string?>? GroupColor { get; init; }

    /// <summary>#2112 board 2 — optional one-line description after a group header.</summary>
    public Func<string, string?>? GroupBlurb { get; init; }

    /// <summary>#2112 board 2 — optional row tag ("2D" / "3D").</summary>
    public Func<PickerEntry, string?>? Badge { get; init; }

    /// <summary>#2112 board 2 — optional detail line under the title ("2D · enum Mandelbrot").</summary>
    public Func<PickerEntry, string?>? DetailMeta { get; init; }

    /// <summary>#2112 board 2 — extra buttons under the detail pane's main action.</summary>
    public IReadOnlyList<PickerDetailAction> DetailActions { get; init; } = Array.Empty<PickerDetailAction>();

    /// <summary>Raised when a <see cref="DetailActions"/> button is pressed, with the detail entry.</summary>
    public event Action<string, PickerEntry>? DetailActionRequested;

    /// <summary>Run a detail action on the shown entry, then close the panel.</summary>
    public void RunDetailAction(string id)
    {
        if (Detail is not { } e) return;
        DetailActionRequested?.Invoke(id, e);
        if (!_browsing) CloseRequested?.Invoke();
    }

    /// <summary>#2494 — a text below the others in the detail pane.</summary>
    public Func<PickerEntry, string>? DetailNote { get; init; }
    public string DetailNoteText => Detail == null ? "" : DetailNote?.Invoke(Detail) ?? "";

    /// <summary>Width of the detail pane.</summary>
    public double DetailWidth { get; init; } = 260;

    /// <summary>#2494 — the subtitle is a formula: the rows show it too, in a code font.</summary>
    public bool SubtitleIsCode { get; init; }

    /// <summary>#2494 — false: a click only selects an entry, and pinned nothing is shown before it is used. For entries
    /// that change more than the picture.</summary>
    public bool ShowsAtOnce { get; init; } = true;

    public string DetailMetaText => Detail == null ? "" : DetailMeta?.Invoke(Detail) ?? "";
    public string DetailColor => Detail == null ? "#C8C864" : GroupColor?.Invoke(Detail.Group) ?? "#C8C864";

    /// <summary>Every entry (for the "n of m" count in the search box).</summary>
    public int TotalCount => _entries.Count;

    /// <summary>"70 of 70" — rows shown out of all entries (board 2 search box).</summary>
    public string CountLabel => $"{ResultCount} of {TotalCount}";

    /// <summary>#2112 board 4 — single list, no rail or detail pane (Quick Switch).</summary>
    public bool Compact { get; init; }

    /// <summary>Not <see cref="Compact"/> (the full rail + list + detail layout).</summary>
    public bool IsFull => !Compact;

    /// <summary>Search placeholder.</summary>
    public string Placeholder { get; init; } = "Search name, family or keyword";

    /// <summary>Hint at the right of the chip row (board 4 "prefix t: th: r: &gt;").</summary>
    public string? ChipHint { get; init; }

    /// <summary>Footer key hints (left).</summary>
    public string FooterKeys { get; init; } = "↑ ↓ move    Enter pick    Ctrl+F favourite    Esc close";

    /// <summary>The footer's keys as they work now.</summary>
    public string FooterText => _browsing && ShowsAtOnce ? "↑ ↓ show at once    Enter keep    Esc back to before" : FooterKeys;

    /// <summary>Footer note (right).</summary>
    public string? FooterNote { get; init; }

    /// <summary>Move to the next / previous chip (Tab in the compact layout).</summary>
    public void CycleChip(int delta)
    {
        if (Chips.Count == 0) return;
        int i = Chips.IndexOf(Chips.FirstOrDefault(c => c.IsSelected) ?? Chips[0]);
        int n = ((i + delta) % Chips.Count + Chips.Count) % Chips.Count;
        SelectChipCommand.Execute(Chips[n]).Subscribe();
    }

    /// <summary>Category label of <see cref="Current"/> (top line of the picker button).</summary>
    public string CurrentGroupLabel => Current == null ? "" : _groupLabel(Current.Group);

    /// <summary>Title of <see cref="Current"/> (second line of the picker button).</summary>
    public string CurrentTitle => Current?.Title ?? "";

    /// <summary>Text of the detail pane's action button ("Render" for types).</summary>
    public string ChooseVerb { get; init; } = "Select";

    /// <summary>The three most recent, as board 2 shows them beside the chips.</summary>
    public IEnumerable<PickerEntry> RecentTop => RecentEntries.Take(3).ToList();

    /// <summary>Recents beside the chips — full layout only (Compact shows the prefix hint there).</summary>
    public bool ShowRecents => HasRecents && !Compact;

    /// <summary>True when the Recent row has entries.</summary>
    public bool HasRecents => RecentEntries.Count > 0;

    /// <summary>Count of rows after filtering (for "n results").</summary>
    public int ResultCount { get; private set; }

    private string? ActiveChip => Chips.FirstOrDefault(c => c.IsSelected)?.Chip.Tag;

    /// <summary>#2059 — search prefixes that pick a scope ("t:" → types…).</summary>
    public IReadOnlyDictionary<string, string>? Prefixes { get; init; }

    /// <summary>#2059 — rows kept per group while no scope / category narrows the list.</summary>
    public int? MaxPerGroupUnscoped { get; init; }

    /// <summary>Search + chip after prefix parsing (a prefix overrides the chip).</summary>
    private (string Search, string? Chip) Effective()
    {
        var (search, tag) = PickerQuery.ParsePrefix(_search, Prefixes);
        return (search, tag ?? ActiveChip);
    }

    private List<PickerGroup> Filtered(string? group)
    {
        var (search, chip) = Effective();
        var groups = PickerQuery.Apply(_entries, search, chip, group, Favourites, _groupOrder);
        if (MaxPerGroupUnscoped is int max && string.IsNullOrEmpty(chip) && group == null)
            groups = PickerQuery.Limit(groups, max);
        return groups;
    }

    private IReadOnlySet<string> Favourites => _store?.Favourites(_pickerId) ?? _localFavourites;
    private readonly HashSet<string> _localFavourites = new(StringComparer.Ordinal);

    /// <summary>Replaces the entries (e.g. after a promoted equation is added).</summary>
    public void SetEntries(IReadOnlyList<PickerEntry> entries)
    {
        _entries = entries;
        RaiseCurrent();
        Refresh();
    }

    /// <summary>Clears search / chip / rail so a fresh open shows everything.</summary>
    /// <summary>Search text to start with on the next <see cref="ResetFilters"/>
    /// (consumed once).</summary>
    public string? PendingSearch { get; set; }

    public void ResetFilters()
    {
        _search = PendingSearch ?? "";
        PendingSearch = null;
        this.RaisePropertyChanged(nameof(Search));
        for (int i = 0; i < Chips.Count; i++) Chips[i].IsSelected = i == 0;
        _selectedRail = null;
        this.RaisePropertyChanged(nameof(SelectedRail));
        _highlighted = null;   // starts on the current value, not where it was left
        Refresh();
    }

    private bool _rebuildingRail;

    private void Refresh()
    {
        var fav = Favourites;
        var (search, chip) = Effective();
        // The rail pick survives search / chip changes; it falls back to "All"
        // below when the new filter leaves that category empty.
        string? group = _selectedRail?.Group;

        // Rail: "All" + every group with its count for the current search + chip.
        var counts = PickerQuery.GroupCounts(_entries, search, chip, fav);
        _rebuildingRail = true;
        try
        {
            Rail.Clear();
            int total = counts.Values.Sum();
            var all = new PickerRailItem(null, "All", total, "#DCDCDC");
            Rail.Add(all);
            PickerRailItem? keep = null;
            foreach (var g in _groupOrder.Concat(counts.Keys.Where(k => !_groupOrder.Contains(k))))
            {
                if (!counts.TryGetValue(g, out int n)) continue;
                var item = new PickerRailItem(g, _groupLabel(g), n, GroupColor?.Invoke(g));
                Rail.Add(item);
                if (g == group) keep = item;
            }
            if (group != null && keep == null) group = null; // rail group emptied by the search
            _selectedRail = keep ?? all;
            this.RaisePropertyChanged(nameof(SelectedRail));
        }
        finally { _rebuildingRail = false; }

        var groups = Filtered(group);
        string? prevHighlight = _highlighted?.Entry?.Key;
        _highlighted = null;
        Rows.Clear();
        int count = 0;
        PickerRowViewModel? toHighlight = null, currentRow = null, firstRow = null;
        foreach (var g in groups)
        {
            Rows.Add(new PickerRowViewModel(_groupLabel(g.Group), GroupColor?.Invoke(g.Group), GroupBlurb?.Invoke(g.Group), g.Entries.Count));
            foreach (var e in g.Entries)
            {
                var row = new PickerRowViewModel(e, fav.Contains(e.Key), e.Key == _currentKey, Badge?.Invoke(e))
                {
                    IconColor = GroupColor?.Invoke(e.Group) ?? "#C8C864",
                };
                Rows.Add(row);
                count++;
                firstRow ??= row;
                if (e.Key == prevHighlight) toHighlight = row;
                if (row.IsCurrent) currentRow = row;
            }
        }
        ResultCount = count;
        this.RaisePropertyChanged(nameof(ResultCount));
        this.RaisePropertyChanged(nameof(CountLabel));
        // Typing a search highlights the first hit so Enter picks it; otherwise
        // keep the previous highlight, falling back to the current value.
        Highlighted = !string.IsNullOrWhiteSpace(_search) ? (toHighlight ?? firstRow) : (toHighlight ?? currentRow ?? firstRow);
        RaiseDetail();
        RefreshRecents();
    }

    private void RefreshRecents()
    {
        RecentEntries.Clear();
        var recentKeys = _store?.Recents(_pickerId) ?? (IReadOnlyList<string>)_localRecents;
        foreach (var k in recentKeys)
        {
            var e = _entries.FirstOrDefault(x => x.Key == k);
            if (e != null) RecentEntries.Add(e);
        }
        this.RaisePropertyChanged(nameof(HasRecents)); this.RaisePropertyChanged(nameof(RecentTop)); this.RaisePropertyChanged(nameof(ShowRecents));
    }

    private readonly List<string> _localRecents = new();

    /// <summary>Moves the highlight by <paramref name="delta"/> item rows (↑ / ↓).</summary>
    public void MoveHighlight(int delta)
    {
        var items = Rows.Where(r => !r.IsHeader).ToList();
        if (items.Count == 0) return;
        int idx = _highlighted == null ? -1 : items.IndexOf(_highlighted);
        int next = idx < 0 ? (delta >= 0 ? 0 : items.Count - 1) : Math.Clamp(idx + delta, 0, items.Count - 1);
        Highlighted = items[next];
        if (_browsing && ShowsAtOnce) ShowSoon();
    }

    /// <summary>Picks the highlighted row (Enter). While browsing it is kept, and the panel stays.</summary>
    public void ChooseHighlighted()
    {
        if (_highlighted?.Entry is not { } e) return;
        Choose(e);
        if (_browsing) Keep();
    }

    /// <summary>Toggles ★ on the highlighted row (Ctrl+F).</summary>
    public void ToggleFavouriteHighlighted()
    {
        if (_highlighted != null) ToggleFavourite(_highlighted);
    }

    private void ToggleFavourite(PickerRowViewModel? row)
    {
        if (row?.Entry == null) return;
        string key = row.Entry.Key;
        bool now;
        if (_store != null) now = _store.ToggleFavourite(_pickerId, key);
        else if (_localFavourites.Remove(key)) now = false;
        else { _localFavourites.Add(key); now = true; }
        row.IsFavourite = now;
        // Under the ★ chip an un-favourited row must drop out of the list.
        if (ActiveChip == PickerQuery.FavouritesChip) Refresh();
    }

    /// <summary>Picks <paramref name="e"/>: records it as recent, raises
    /// <see cref="Chosen"/>, and asks the host to close.</summary>
    public void Choose(PickerEntry e)
    {
        if (_browsing && ShowsAtOnce && CanBrowse(e)) { Show(e); return; }
        _settle?.Stop();
        AddRecent(e);
        CurrentKey = e.Key;
        Chosen?.Invoke(e);
        if (!_browsing) CloseRequested?.Invoke();
    }

    private void AddRecent(PickerEntry e)
    {
        if (_store != null) _store.AddRecent(_pickerId, e.Key);
        else { _localRecents.Remove(e.Key); _localRecents.Insert(0, e.Key); }
        RefreshRecents();
    }

    // ── Browsing (#2479, a pinned panel) ──────────────────────────────────

    private bool _browsing;
    private PickerEntry? _shown;      // by browsing, and not kept yet
    private string? _keyBefore;
    private DispatcherTimer? _settle;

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
        }
    }

    /// <summary>False for an entry that does something (a command); browsing passes over it, and Enter or
    /// a click runs it.</summary>
    public Func<PickerEntry, bool> CanBrowse { get; init; } = _ => true;

    /// <inheritdoc/>
    public IBrowseUndo? Undo { get; set; }

    /// <summary>How long the highlight has to rest before its entry is shown.</summary>
    internal static TimeSpan SettleTime { get; set; } = TimeSpan.FromMilliseconds(180);

    private void ShowSoon()
    {
        if (_settle == null)
        {
            _settle = new DispatcherTimer();
            _settle.Tick += (_, _) => { _settle.Stop(); if (_browsing && _highlighted?.Entry is { } e && CanBrowse(e)) Show(e); };
        }
        _settle.Stop();
        _settle.Interval = SettleTime;
        _settle.Start();
    }

    private void Show(PickerEntry e)
    {
        _settle?.Stop();
        if (_shown?.Key == e.Key && _currentKey == e.Key) return;
        if (_shown == null) _keyBefore = _currentKey;
        Undo?.Before(e);
        _shown = e;
        CurrentKey = e.Key;
        Chosen?.Invoke(e);
    }

    /// <inheritdoc/>
    public void Opening()
    {
        _opened = true;
        _pictured = null;   // the colours may be others now
        ResetFilters();
    }

    /// <inheritdoc/>
    public void Keep()
    {
        _settle?.Stop();
        if (_shown is not { } e) return;
        _shown = null;
        Undo?.Forget();
        AddRecent(e);
    }

    /// <inheritdoc/>
    public void Revert()
    {
        _settle?.Stop();
        if (_shown == null) return;
        _shown = null;
        Undo?.Restore();
        CurrentKey = _keyBefore;
    }

    /// <inheritdoc/>
    public void Closed()
    {
        _settle?.Stop();
        _opened = false;
        _drawing?.Cancel();
    }

    /// <inheritdoc/>
    public void PointerLeft() { }

    /// <summary>‹ › / wheel / [ ] stepping: picks the entry
    /// <paramref name="delta"/> rows away in the *filtered* list (wrapping).
    /// Does not close anything — the picker may not be open.</summary>
    public PickerEntry? Step(int delta)
    {
        var groups = Filtered(_selectedRail?.Group);
        var next = PickerQuery.Step(PickerQuery.Flatten(groups), _currentKey, delta);
        if (next == null) return null;
        CurrentKey = next.Key;
        Chosen?.Invoke(next);
        return next;
    }
}
