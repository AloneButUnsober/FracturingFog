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

using FracturingFog.Pickers;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>One row of the picker list: a group header or an entry.</summary>
public sealed class PickerRowViewModel : ViewModelBase
{
    public PickerRowViewModel(string header) { Header = header; }

    public PickerRowViewModel(PickerEntry entry, bool favourite, bool current)
    {
        Entry = entry;
        _isFavourite = favourite;
        IsCurrent = current;
    }

    public PickerEntry? Entry { get; }
    public string? Header { get; }
    public bool IsHeader => Entry == null;
    public string Title => Entry?.Title ?? Header ?? "";
    public string? Subtitle => Entry?.Subtitle;
    public bool IsCurrent { get; }

    private bool _isFavourite;
    public bool IsFavourite { get => _isFavourite; set => this.RaiseAndSetIfChanged(ref _isFavourite, value); }

    private bool _isHighlighted;
    public bool IsHighlighted { get => _isHighlighted; set => this.RaiseAndSetIfChanged(ref _isHighlighted, value); }
}

/// <summary>One row of the category rail.</summary>
public sealed record PickerRailItem(string? Group, string Label, int Count)
{
    public string Display => Count > 0 ? $"{Label}  ({Count})" : Label;
}

/// <summary>A selectable chip.</summary>
public sealed class PickerChipViewModel : ViewModelBase
{
    public PickerChipViewModel(PickerChip chip) { Chip = chip; }
    public PickerChip Chip { get; }
    public string Label => Chip.Label;

    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => this.RaiseAndSetIfChanged(ref _isSelected, value); }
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
public sealed class PickerViewModel : ViewModelBase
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

    /// <summary>Raised after a pick so the host can close the flyout.</summary>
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
                Refresh();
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
    }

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

    /// <summary>Category label of <see cref="Current"/> (top line of the picker button).</summary>
    public string CurrentGroupLabel => Current == null ? "" : _groupLabel(Current.Group);

    /// <summary>Title of <see cref="Current"/> (second line of the picker button).</summary>
    public string CurrentTitle => Current?.Title ?? "";

    /// <summary>Text of the detail pane's action button ("Render" for types).</summary>
    public string ChooseVerb { get; init; } = "Select";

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
            var all = new PickerRailItem(null, "All", total);
            Rail.Add(all);
            PickerRailItem? keep = null;
            foreach (var g in _groupOrder.Concat(counts.Keys.Where(k => !_groupOrder.Contains(k))))
            {
                if (!counts.TryGetValue(g, out int n)) continue;
                var item = new PickerRailItem(g, _groupLabel(g), n);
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
            Rows.Add(new PickerRowViewModel(_groupLabel(g.Group)));
            foreach (var e in g.Entries)
            {
                var row = new PickerRowViewModel(e, fav.Contains(e.Key), e.Key == _currentKey);
                Rows.Add(row);
                count++;
                firstRow ??= row;
                if (e.Key == prevHighlight) toHighlight = row;
                if (row.IsCurrent) currentRow = row;
            }
        }
        ResultCount = count;
        this.RaisePropertyChanged(nameof(ResultCount));
        // Typing a search highlights the first hit so Enter picks it; otherwise
        // keep the previous highlight, falling back to the current value.
        Highlighted = !string.IsNullOrWhiteSpace(_search) ? (toHighlight ?? firstRow) : (toHighlight ?? currentRow ?? firstRow);
        RaiseDetail();

        RecentEntries.Clear();
        var recentKeys = _store?.Recents(_pickerId) ?? (IReadOnlyList<string>)_localRecents;
        foreach (var k in recentKeys)
        {
            var e = _entries.FirstOrDefault(x => x.Key == k);
            if (e != null) RecentEntries.Add(e);
        }
        this.RaisePropertyChanged(nameof(HasRecents));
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
    }

    /// <summary>Picks the highlighted row (Enter).</summary>
    public void ChooseHighlighted()
    {
        if (_highlighted?.Entry != null) Choose(_highlighted.Entry);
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
        if (_store != null) _store.AddRecent(_pickerId, e.Key);
        else { _localRecents.Remove(e.Key); _localRecents.Insert(0, e.Key); }
        CurrentKey = e.Key;
        Chosen?.Invoke(e);
        CloseRequested?.Invoke();
    }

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
