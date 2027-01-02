// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2071 — the Library (board 17), replacing the Asset Manager's single name
// list. Kinds are grouped with plain names (Places · Looks · Motion · Code);
// each kind has a browser shaped for it (picture grid, list, or code cards with
// a source preview); a detail pane shows the picture, kind, where it is stored,
// Created / Updated, Used by (#2070) and a primary action for the kind; multi-
// select exports, favourites or deletes several at once; deletes can be undone.
//
// Export / import bundles and "open in editor" reuse AssetManagerViewModel
// (Core) and the shell's existing routes; this class adds the browsing state
// and the new actions (rename, duplicate, favourite, undo) over IAssetSource.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

using FracturingFog.Abstractions;
using FracturingFog.Abstractions.Assets;
using FracturingFog.UI.Avalonia.Controls;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>How a kind is browsed.</summary>
public enum LibraryLayout { Grid, List, Code }

/// <summary>A kind in the Library's rail.</summary>
public sealed class LibraryKindItem : ViewModelBase
{
    public LibraryKindItem(IAssetSource source, string title, string group, string glyph, string subtitle)
    {
        Source = source; Title = title; Group = group; Glyph = glyph; Subtitle = subtitle;
    }

    public IAssetSource Source { get; }
    public AssetKind Kind => Source.Kind;
    public string Title { get; }
    public string Group { get; }
    public string Glyph { get; }
    public string Subtitle { get; }

    private int _count;
    public int Count { get => _count; set { this.RaiseAndSetIfChanged(ref _count, value); this.RaisePropertyChanged(nameof(CountText)); } }
    public string CountText => _count > 0 ? _count.ToString() : "";

    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => this.RaiseAndSetIfChanged(ref _isSelected, value); }
}

/// <summary>One saved asset in a browser.</summary>
public sealed class LibraryItem : ViewModelBase, IListRow, ISelectRow
{
    public LibraryItem(AssetRowViewModel row, LibraryKindItem kind, bool favourite)
    {
        Row = row; KindItem = kind; _isFavourite = favourite;
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AssetRowViewModel.Thumbnail) or nameof(AssetRowViewModel.HasThumbnail))
            {
                this.RaisePropertyChanged(nameof(Thumbnail));
                this.RaisePropertyChanged(nameof(HasThumbnail));
            }
        };
    }

    public AssetRowViewModel Row { get; }
    public LibraryKindItem KindItem { get; }
    public AssetDescriptor Descriptor => Row.Descriptor;
    public string Name => Row.Name;
    public bool IsBuiltIn => Descriptor.ReadOnly;
    public string Subtitle => (Descriptor.Group is { } g ? g + " · " : "") + (IsBuiltIn ? "built-in" : "mine") + (Descriptor.UpdatedAt is { } u ? " · " + u.ToLocalTime().ToString("yyyy-MM-dd") : "");
    public global::Avalonia.Media.Imaging.Bitmap? Thumbnail => Row.Thumbnail;
    public bool HasThumbnail => Row.HasThumbnail;

    // The columns of the list (#2513).
    public string Group => Descriptor.Group ?? "";
    public string Origin => IsBuiltIn ? "built-in" : "mine";
    public string Updated => Descriptor.UpdatedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "—";
    public string Size => Row.SizeText;
    /// <summary>Position of the group in the order its source lists them.</summary>
    internal int GroupRank { get; set; }

    public IComparable? SortValue(string column) => column switch
    {
        LibraryViewModel.ByGroup => Descriptor.Group == null ? null : GroupRank,
        LibraryViewModel.ByKind => KindItem.Title,
        LibraryViewModel.ByOrigin => IsBuiltIn ? 1 : 0,
        LibraryViewModel.ByUpdated => Descriptor.UpdatedAt,
        LibraryViewModel.BySize => Descriptor.SizeOnDisk > 0 ? Descriptor.SizeOnDisk : null,
        _ => Name,
    };

    private bool _isFavourite;
    public bool IsFavourite { get => _isFavourite; set { this.RaiseAndSetIfChanged(ref _isFavourite, value); this.RaisePropertyChanged(nameof(StarText)); this.RaisePropertyChanged(nameof(StarBrush)); } }
    public string StarText => _isFavourite ? "★" : "☆";
    /// <summary>Yellow when a favourite, dim otherwise (the two glyphs look alike when small).</summary>
    public global::Avalonia.Media.IBrush StarBrush => _isFavourite ? FavBrush : PlainBrush;
    private static readonly global::Avalonia.Media.IBrush FavBrush = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.Parse("#FFCC00"));
    private static readonly global::Avalonia.Media.IBrush PlainBrush = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.Parse("#5A5A5A"));

    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => this.RaiseAndSetIfChanged(ref _isSelected, value); }

    private string? _codePreview;
    /// <summary>First lines of the source (code kinds).</summary>
    public string CodePreview => _codePreview ??= LibraryViewModel.SourcePreview(KindItem.Source.ExportJson(Name));
}

/// <summary>A row of grid cards (the grid is a virtualised list of rows).</summary>
public sealed class LibraryRow
{
    public LibraryRow(IReadOnlyList<LibraryItem> items) => Items = items;
    public IReadOnlyList<LibraryItem> Items { get; }
}

/// <summary>A deleted asset kept for Undo.</summary>
public sealed record LibraryDeleted(IAssetSource Source, string Name, string Json);

/// <summary>Library (#2071).</summary>
public sealed class LibraryViewModel : ViewModelBase
{
    private readonly AssetManagerViewModel _core;
    private readonly IReadOnlyList<IAssetSource> _sources;
    private readonly List<LibraryItem> _all = new();
    private int _columns = 4;

    public LibraryViewModel(AssetManagerViewModel core, IReadOnlyList<IAssetSource> sources, AssetKind? onlyKind = null)
    {
        _core = core;
        _sources = sources;
        OnlyKind = onlyKind;
        foreach (var (kind, title, group, glyph, sub) in KindTable)
        {
            if (onlyKind != null && onlyKind != kind) continue;
            var src = sources.FirstOrDefault(s => s.Kind == kind);
            if (src != null) Kinds.Add(new LibraryKindItem(src, title, group, glyph, sub));
        }
        core.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AssetManagerViewModel.HeaderText)) Reload(); };
        SelectedKind = Kinds.FirstOrDefault();
    }

    /// <summary>Kind table: plain names and groups (board 17).</summary>
    public static readonly (AssetKind Kind, string Title, string Group, string Glyph, string Subtitle)[] KindTable =
    {
        (AssetKind.Region, "Regions", "Places", "✦", "saved views, any fractal type"),
        (AssetKind.Workspace, "Workspaces", "Places", "▦", "window arrangements"),
        (AssetKind.ColorTheme, "Colour themes", "Looks", "◐", "palettes, built-in and yours"),
        (AssetKind.LightingFx, "Lighting & FX presets", "Looks", "☀", "saved lighting looks"),
        (AssetKind.Watermark, "Watermarks", "Looks", "✎", "text and image marks"),
        (AssetKind.Animation, "Animations", "Motion", "↻", "parameter animations"),
        (AssetKind.Scene, "Scenes", "Motion", "▶", "shots, camera paths, transitions"),
        (AssetKind.SlideshowConfig, "Slideshows", "Motion", "⧉", "slideshow presets"),
        (AssetKind.UserEquation, "User equations", "Code", "ƒ", "2D equations"),
        (AssetKind.SandboxEquation, "Sandbox equations", "Code", "{}", "sandbox sources"),
        (AssetKind.UserBulb, "User bulbs", "Code", "◆", "3D bulb sources"),
        (AssetKind.UserSystem, "Systems", "Code", "∿", "physics systems: built-in examples and yours"),   // #2255
    };

    public AssetKind? OnlyKind { get; }
    public AssetManagerViewModel Core => _core;
    public ObservableCollection<LibraryKindItem> Kinds { get; } = new();
    public ObservableCollection<LibraryItem> Items { get; } = new();
    public ObservableCollection<LibraryRow> Rows { get; } = new();

    // ── State ───────────────────────────────────────────────────────────────

    private LibraryKindItem? _selectedKind;
    public LibraryKindItem? SelectedKind
    {
        get => _selectedKind;
        set
        {
            if (value == null) return;
            foreach (var k in Kinds) k.IsSelected = ReferenceEquals(k, value);
            this.RaiseAndSetIfChanged(ref _selectedKind, value);
            _layout = DefaultLayout(value.Kind);
            this.RaisePropertyChanged(nameof(Layout));
            this.RaisePropertyChanged(nameof(IsGrid));
            this.RaisePropertyChanged(nameof(IsList));
            this.RaisePropertyChanged(nameof(IsCode));
            this.RaisePropertyChanged(nameof(KindTitle));
            this.RaisePropertyChanged(nameof(KindSubtitle));
            this.RaisePropertyChanged(nameof(ImportJsonText));
            Reload();
        }
    }

    public string KindTitle => _search.Trim().Length > 0 && OnlyKind == null ? $"Search: “{_search.Trim()}”" : _selectedKind?.Title ?? "Library";
    public string KindSubtitle => _search.Trim().Length > 0 && OnlyKind == null ? "every kind" : _selectedKind?.Subtitle ?? "";

    public static LibraryLayout DefaultLayout(AssetKind k) => k switch
    {
        AssetKind.Region or AssetKind.ColorTheme or AssetKind.Watermark => LibraryLayout.Grid,
        AssetKind.UserEquation or AssetKind.SandboxEquation or AssetKind.UserBulb or AssetKind.UserSystem => LibraryLayout.Code,
        _ => LibraryLayout.List,
    };

    private LibraryLayout _layout = LibraryLayout.Grid;
    public LibraryLayout Layout
    {
        get => _layout;
        set
        {
            this.RaiseAndSetIfChanged(ref _layout, value);
            this.RaisePropertyChanged(nameof(IsGrid));
            this.RaisePropertyChanged(nameof(IsList));
            this.RaisePropertyChanged(nameof(IsCode));
            BuildRows();
        }
    }
    public bool IsGrid => _layout == LibraryLayout.Grid;
    public bool IsList => _layout == LibraryLayout.List;
    public bool IsCode => _layout == LibraryLayout.Code;

    private string _search = "";
    /// <summary>Typing searches every kind (the rail selection is kept for when you clear it).</summary>
    public string Search
    {
        get => _search;
        set
        {
            this.RaiseAndSetIfChanged(ref _search, value ?? "");
            this.RaisePropertyChanged(nameof(KindTitle));
            this.RaisePropertyChanged(nameof(KindSubtitle));
            Reload();
        }
    }

    private bool _onlyMine, _onlyFavourites;
    public bool OnlyMine { get => _onlyMine; set { this.RaiseAndSetIfChanged(ref _onlyMine, value); Reload(); } }
    public bool OnlyFavourites { get => _onlyFavourites; set { this.RaiseAndSetIfChanged(ref _onlyFavourites, value); Reload(); } }

    // ── Order (#2513): one for every layout. The box names it, the list's titles show it and turn it round. ──

    public const string ByName = "name", ByGroup = "group", ByKind = "kind", ByOrigin = "origin", ByUpdated = "updated", BySize = "size";

    private static readonly (string Key, string Title, bool HighFirst)[] Orders =
    {
        (ByName, "Name", false), (ByGroup, "Group", false), (ByKind, "Kind", false), (ByOrigin, "Mine first", false),
        (ByUpdated, "Updated", true), (BySize, "Size (approx.)", true),
    };

    public static IReadOnlyList<string> SortNames { get; } = Orders.Select(o => o.Title).ToArray();

    private string? _sortKey;   // null: nobody has chosen one
    private bool _sortDown;

    /// <summary>What the items are sorted by. Until the user chooses: by group where every item has one
    /// (Systems, #2255), otherwise by name.</summary>
    public string SortKey => _sortKey ?? (_all.Count > 0 && _all.All(i => i.Descriptor.Group != null) ? ByGroup : ByName);

    /// <summary>From high to low, newest first.</summary>
    public bool SortDescending => _sortKey != null && _sortDown;

    public string Sort
    {
        get => Orders.First(o => o.Key == SortKey).Title;
        set
        {
            if (value == null || value == Sort) return;   // the box also answers when the order was set by a title
            var o = Orders.FirstOrDefault(x => x.Title == value);
            if (o.Key != null) SortBy(o.Key, o.HighFirst);
        }
    }

    public void SortBy(string key, bool descending)
    {
        (_sortKey, _sortDown) = (key, descending);
        Arrange();
    }

    /// <summary>The list shows every kind, not one.</summary>
    public bool ShowsEveryKind => _search.Trim().Length > 0 && OnlyKind == null;
    /// <summary>At least one item is in a group.</summary>
    public bool HasGroups => _all.Any(i => i.Descriptor.Group != null);

    /// <summary>Cards per grid row (the view sets it from its width).</summary>
    public int Columns
    {
        get => _columns;
        set { int v = Math.Max(1, value); if (v == _columns) return; _columns = v; BuildRows(); }
    }

    // ── Loading ─────────────────────────────────────────────────────────────

    /// <summary>Re-read the sources (after saves, imports, deletes).</summary>
    public void Reload()
    {
        string? keep = Selected?.Name;
        var favs = LibraryFavourites.Load();
        _all.Clear();
        string q = _search.Trim();
        var kinds = q.Length > 0 && OnlyKind == null ? Kinds.ToList() : (_selectedKind == null ? new List<LibraryKindItem>() : new List<LibraryKindItem> { _selectedKind });
        foreach (var k in Kinds)
        {
            try { k.Count = k.Source.Enumerate().Count(); } catch { k.Count = 0; }
        }
        foreach (var k in kinds)
        {
            IEnumerable<AssetDescriptor> ds;
            try { ds = k.Source.Enumerate().ToList(); } catch { continue; }
            foreach (var d in ds)
            {
                if (q.Length > 0 && d.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                    && (d.Group == null || d.Group.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                bool fav = favs.Contains(LibraryFavourites.Key(d.Kind, d.Name));
                if (_onlyMine && d.ReadOnly) continue;
                if (_onlyFavourites && !fav) continue;
                _all.Add(new LibraryItem(new AssetRowViewModel(d), k, fav));
            }
        }
        foreach (var k in _all.Where(i => i.Descriptor.Group != null).GroupBy(i => i.KindItem))
        {
            var groups = k.Select(i => i.Descriptor.Group!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var i in k) i.GroupRank = groups.FindIndex(g => g.Equals(i.Descriptor.Group, StringComparison.OrdinalIgnoreCase));
        }
        Arrange();
        Selected = keep == null ? null : Items.FirstOrDefault(i => i.Name.Equals(keep, StringComparison.OrdinalIgnoreCase));
        if (Selected != null) Selected.IsSelected = true;
        this.RaisePropertyChanged(nameof(IsEmpty));
        this.RaisePropertyChanged(nameof(CountText));
    }

    // The same items in the chosen order, so that what is selected stays. Items with nothing to sort by go last.
    private void Arrange()
    {
        string by = SortKey;
        var known = _all.Where(i => i.SortValue(by) != null);
        var sorted = by == ByName
            ? (SortDescending ? _all.OrderByDescending(i => i.Name, StringComparer.OrdinalIgnoreCase) : _all.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase))
            : (SortDescending ? known.OrderByDescending(i => i.SortValue(by)) : known.OrderBy(i => i.SortValue(by)))
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .Concat(_all.Where(i => i.SortValue(by) == null).OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase));
        var list = sorted.ToList();
        Items.Clear();
        foreach (var i in list) Items.Add(i);
        BuildRows();
        foreach (var n in new[] { nameof(SortKey), nameof(SortDescending), nameof(Sort), nameof(ShowsEveryKind), nameof(HasGroups) }) this.RaisePropertyChanged(n);
    }

    private void BuildRows()
    {
        Rows.Clear();
        int n = IsGrid ? _columns : 1;
        for (int i = 0; i < Items.Count; i += n) Rows.Add(new LibraryRow(Items.Skip(i).Take(n).ToList()));
    }

    public bool IsEmpty => Items.Count == 0;
    public string CountText => Items.Count == 1 ? "1 item" : $"{Items.Count} items";

    // ── Selection ───────────────────────────────────────────────────────────

    private LibraryItem? _selected;
    /// <summary>The item the detail pane shows (the last one clicked).</summary>
    public LibraryItem? Selected
    {
        get => _selected;
        set
        {
            this.RaiseAndSetIfChanged(ref _selected, value);
            _usedBy = null;
            foreach (var n in new[] { nameof(HasSelected), nameof(DetailKind), nameof(DetailSize), nameof(DetailStoredIn), nameof(DetailCreated), nameof(DetailUpdated),
                                      nameof(DetailUsedBy), nameof(PrimaryLabel), nameof(CanEdit), nameof(SelectionCount), nameof(HasMulti),
                                      nameof(ImportJsonText) })
                this.RaisePropertyChanged(n);
        }
    }

    public bool HasSelected => _selected != null;
    public int SelectionCount => Items.Count(i => i.IsSelected);
    public bool HasMulti => SelectionCount > 1;

    /// <summary>Click: select; Ctrl adds / removes; Shift selects the range from the last click.</summary>
    public void Click(LibraryItem item, bool ctrl, bool shift)
    {
        if (shift && _selected != null)
        {
            int a = Items.IndexOf(_selected), b = Items.IndexOf(item);
            if (a >= 0 && b >= 0)
            {
                if (!ctrl) foreach (var i in Items) i.IsSelected = false;
                for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) Items[i].IsSelected = true;
            }
        }
        else if (ctrl) item.IsSelected = !item.IsSelected;
        else
        {
            foreach (var i in Items) i.IsSelected = false;
            item.IsSelected = true;
        }
        Selected = item.IsSelected ? item : Items.FirstOrDefault(i => i.IsSelected);
    }

    private void SelectByName(string name)
    {
        var item = Items.FirstOrDefault(i => i.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (item != null) Click(item, ctrl: false, shift: false);
    }

    private List<LibraryItem> Chosen() => Items.Where(i => i.IsSelected).DefaultIfEmpty(_selected).Where(i => i != null).ToList()!;

    // ── Detail ──────────────────────────────────────────────────────────────

    public string DetailKind => _selected == null ? "" : _selected.KindItem.Title + (_selected.Descriptor.Group is { } g ? " · " + g : "");
    public string DetailSize => _selected == null ? "" : _selected.Size + " (approximate)";
    public string DetailStoredIn => _selected == null ? "" : _selected.IsBuiltIn ? "Built into Fracturing Fog (read-only)" : StoreName(_selected.Descriptor.Kind);
    public string DetailCreated => _selected?.Descriptor.CreatedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "— (saved before dates were kept)";
    public string DetailUpdated => _selected?.Descriptor.UpdatedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "—";

    private string? _usedBy;
    public string DetailUsedBy
    {
        get
        {
            if (_selected == null) return "";
            if (_usedBy != null) return _usedBy;
            var refs = UsedByProvider?.Invoke(_selected.Descriptor.Kind, _selected.Name);
            _usedBy = refs == null ? "—" : refs.Count == 0 ? "nothing" : string.Join(", ", refs);
            return _usedBy;
        }
    }

    /// <summary>Scenes / slideshows / workspaces naming an asset (set by the host; Engine owns the walk).</summary>
    public static Func<AssetKind, string, IReadOnlyList<string>?>? UsedByProvider { get; set; }

    /// <summary>Rename with references updated (set by the host; Engine owns the retarget). Falls back to IAssetSource.Rename.</summary>
    public static Func<IAssetSource, string, string, bool>? RenameProvider { get; set; }

    public static string StoreName(AssetKind k) => k switch
    {
        AssetKind.Region => "Region library",
        AssetKind.ColorTheme => "Colour theme library",
        AssetKind.Animation => "Animation library",
        AssetKind.UserEquation => "User equations",
        AssetKind.SandboxEquation => "Sandbox equations",
        AssetKind.UserBulb => "User bulbs",
        AssetKind.UserSystem => "Systems",
        AssetKind.SlideshowConfig => "Slideshow presets",
        AssetKind.Watermark => "Watermarks",
        AssetKind.Scene => "Scene library",
        AssetKind.Workspace => "Workspaces",
        AssetKind.LightingFx => "Lighting & FX presets",
        _ => k.ToString(),
    };

    public string PrimaryLabel => _selected == null ? "" : PrimaryLabelFor(_selected.Descriptor.Kind);

    public static string PrimaryLabelFor(AssetKind k) => k switch
    {
        AssetKind.Region => "Go to region",
        AssetKind.ColorTheme => "Apply to view",
        AssetKind.Workspace => "Recall workspace",
        AssetKind.LightingFx => "Open in Lighting & FX",
        AssetKind.Watermark => "Open in Watermark editor",
        AssetKind.Animation => "Open in Animation Editor",
        AssetKind.Scene => "Open in Scene Editor",
        AssetKind.SlideshowConfig => "Open slideshow settings",
        AssetKind.UserEquation => "Open in User Equation",
        AssetKind.SandboxEquation => "Open in Sandbox",
        AssetKind.UserBulb => "Open in User Bulb",
        AssetKind.UserSystem => "Open in Physics Lab",
        _ => "Open",
    };

    public bool CanEdit => _selected != null && !_selected.IsBuiltIn;

    // ── Actions ─────────────────────────────────────────────────────────────

    /// <summary>Primary action for the kind (the shell routes it).</summary>
    public event EventHandler<AssetOpenEventArgs>? PrimaryRequested;

    /// <summary>Open in the kind's editor (the shell routes it).</summary>
    public event EventHandler<AssetOpenEventArgs>? OpenRequested;

    /// <summary>Open one kind's browser as its own panel.</summary>
    public event EventHandler<AssetKind>? PopOutRequested;

    /// <summary>A message for the user (errors, results).</summary>
    public event EventHandler<string>? Notice;

    public void Primary(LibraryItem? item = null)
    {
        item ??= _selected;
        if (item != null) PrimaryRequested?.Invoke(this, new AssetOpenEventArgs(item.Descriptor.Kind, item.Name));
    }

    public void OpenInEditor()
    {
        if (_selected != null) OpenRequested?.Invoke(this, new AssetOpenEventArgs(_selected.Descriptor.Kind, _selected.Name));
    }

    public void PopOut()
    {
        if (_selectedKind != null) PopOutRequested?.Invoke(this, _selectedKind.Kind);
    }

    public string? Duplicate()
    {
        if (_selected == null) return null;
        var copy = _selected.KindItem.Source.Duplicate(_selected.Name);
        if (copy == null) { Notice?.Invoke(this, $"“{_selected.Name}” can't be copied (built-in items have no saved entry)."); return null; }
        Reload();
        SelectByName(copy);
        return copy;
    }

    public bool Rename(string newName)
    {
        if (_selected == null || _selected.IsBuiltIn) return false;
        var src = _selected.KindItem.Source;
        string old = _selected.Name;
        bool ok = RenameProvider?.Invoke(src, old, newName) ?? src.Rename(old, newName);
        if (!ok) { Notice?.Invoke(this, $"Couldn't rename “{old}” to “{newName}” (empty, or the name is taken)."); return false; }
        LibraryFavourites.Renamed(src.Kind, old, newName.Trim());
        Reload();
        SelectByName(newName.Trim());
        return true;
    }

    public void ToggleFavourite(LibraryItem? item = null)
    {
        var targets = item != null ? new List<LibraryItem> { item } : Chosen();
        if (targets.Count == 0) return;
        bool on = !targets.All(t => t.IsFavourite);
        foreach (var t in targets)
        {
            t.IsFavourite = on;
            LibraryFavourites.Set(t.Descriptor.Kind, t.Name, on);
        }
        if (_onlyFavourites) Reload();
    }

    /// <summary>Recently deleted (newest last), for Undo.</summary>
    public ObservableCollection<LibraryDeleted> Deleted { get; } = new();
    public bool CanUndo => Deleted.Count > 0;
    public string UndoText => Deleted.Count == 0 ? "" : Deleted.Count == 1 ? $"Deleted “{Deleted[0].Name}”." : $"Deleted {Deleted.Count} items.";

    /// <summary>Delete the selected (or chosen) items; keeps their JSON for Undo. Built-ins are skipped.</summary>
    public int DeleteChosen()
    {
        var targets = Chosen().Where(t => !t.IsBuiltIn).ToList();
        if (targets.Count == 0) return 0;
        Deleted.Clear();
        int n = 0;
        foreach (var t in targets)
        {
            var src = t.KindItem.Source;
            string? json = src.ExportJson(t.Name);
            if (src.Delete(t.Name))
            {
                n++;
                if (json != null) Deleted.Add(new LibraryDeleted(src, t.Name, json));
            }
        }
        this.RaisePropertyChanged(nameof(CanUndo));
        this.RaisePropertyChanged(nameof(UndoText));
        Selected = null;
        Reload();
        return n;
    }

    /// <summary>Put back what the last delete removed.</summary>
    public int Undo()
    {
        int n = 0;
        foreach (var d in Deleted)
            if (d.Source.ImportJson(d.Json, overwrite: false).Status == AssetImportStatus.Added) n++;
        Deleted.Clear();
        this.RaisePropertyChanged(nameof(CanUndo));
        this.RaisePropertyChanged(nameof(UndoText));
        Reload();
        return n;
    }

    public void ExportChosen() => _core.ExportBundle(Chosen().Select(i => i.Row).ToList());

    public void ExportKind()
    {
        if (_selectedKind == null) return;
        _core.ExportBundle(_selectedKind.Source.Enumerate().Where(d => !d.ReadOnly).Select(d => new AssetRowViewModel(d)).ToList());
    }

    public void ExportEverything() => _core.ExportEverything();
    public void Import() => _core.RequestImport();

    // #780 — one kind's .json file goes into the selected item's kind, or the one on the rail.
    private LibraryKindItem? JsonKind => _selected?.KindItem ?? _selectedKind;
    public string ImportJsonText => $"Import .json into {JsonKind?.Title ?? "Library"}…";
    public void ImportJson()
    {
        if (JsonKind is { } k) _core.RequestJsonImport(k.Kind, "Import into " + k.Title);
    }

    /// <summary>"Back up library": every saved asset in one bundle (the export path).</summary>
    public void BackUp() => _core.ExportEverything();

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>First lines of an asset's source text (code cards).</summary>
    public static string SourcePreview(string? json, int lines = 6)
    {
        if (string.IsNullOrWhiteSpace(json)) return "";
        try
        {
            if (JsonNode.Parse(json) is JsonObject o)
            {
                foreach (var key in new[] { "Source", "Code", "Formula", "Body", "Expression" })
                {
                    var k = o.Select(kv => kv.Key).FirstOrDefault(x => x.Equals(key, StringComparison.OrdinalIgnoreCase));
                    if (k != null && o[k] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
                        return string.Join("\n", s.Replace("\r", "").Split('\n').Take(lines));
                }
                // Chains: show the step sources.
                var chainKey = o.Select(kv => kv.Key).FirstOrDefault(x => x.Equals("Chain", StringComparison.OrdinalIgnoreCase));
                if (chainKey != null && o[chainKey] is JsonArray arr && arr.Count > 0)
                    return string.Join("\n", arr.Take(lines).Select(st => st?["Source"]?.GetValue<string>() ?? ""));
            }
        }
        catch { }
        return "";
    }
}

/// <summary>#2071: Library favourites (kind/name), kept in the data root.</summary>
public static class LibraryFavourites
{
    private static string FilePath => Path.Combine(AppDataPaths.Root, "library-favourites.json");

    public static string Key(AssetKind kind, string name) => $"{kind}/{name}";

    public static HashSet<string> Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return new HashSet<string>(JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath)) ?? new(), StringComparer.OrdinalIgnoreCase);
        }
        catch { }
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    private static void Save(HashSet<string> set)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(set.OrderBy(x => x).ToList()));
        }
        catch { }
    }

    public static void Set(AssetKind kind, string name, bool on)
    {
        var s = Load();
        if (on) s.Add(Key(kind, name)); else s.Remove(Key(kind, name));
        Save(s);
    }

    public static void Renamed(AssetKind kind, string oldName, string newName)
    {
        var s = Load();
        if (s.Remove(Key(kind, oldName))) { s.Add(Key(kind, newName)); Save(s); }
    }
}
