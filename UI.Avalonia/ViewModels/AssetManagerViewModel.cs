// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/AssetManagerViewModel.cs
//
// Asset Manager (Animation Roadmap Sub-goal A) — phase A1: read-only three-pane
// browser over every saved asset type. Left pane = type tree, middle = filtered
// list of the selected type's assets, right = detail. No editing here; routing a
// row to its type's own editor lands in A2. See
// Docs/Technical/AssetManager-DevPlan.md.
//
// The VM is fed IAssetSource adapters (Abstractions) by the host — UI.Avalonia
// does not reference Engine where the adapters live, mirroring how the Region
// Editor reaches the Engine only through IColorThemeService.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reactive;
using System.Text;

using FracturingFog.Abstractions.Assets;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed class AssetManagerViewModel : ViewModelBase
{
    private readonly IReadOnlyList<IAssetSource> _sources;

    // Last-picked sort mode, static so it survives closing and reopening the
    // Asset Manager within one app run (issue #51 — no cross-run persistence
    // wanted). Applies to every asset list, not per-type.
    private static AssetSortMode _lastSortMode = AssetSortMode.NameAsc;

    /// <summary>Left-pane type tree, one node per asset source.</summary>
    public ObservableCollection<AssetTypeNode> Types { get; } = new();

    /// <summary>Middle-pane list for the selected type, after the name filter.</summary>
    public ObservableCollection<AssetRowViewModel> Assets { get; } = new();

    /// <summary>Sort options offered for every asset list (issue #51).</summary>
    public IReadOnlyList<AssetSortOption> SortOptions { get; } = AssetSortOption.All;

    public AssetManagerViewModel(IReadOnlyList<IAssetSource>? sources)
    {
        _sources = sources ?? Array.Empty<IAssetSource>();
        foreach (var s in _sources)
            Types.Add(new AssetTypeNode(s));

        CloseCommand   = ReactiveCommand.Create(() => CloseRequested?.Invoke(this, EventArgs.Empty));
        RefreshCommand = ReactiveCommand.Create(RefreshAssets);
        EditCommand    = ReactiveCommand.Create(RaiseOpen);

        // Restore the app-session sort choice before the first RefreshAssets.
        _selectedSort = AssetSortOption.For(_lastSortMode);

        // Default to the first type so the view opens on content, not blank.
        if (Types.Count > 0) SelectedType = Types[0];
    }

    private AssetSortOption _selectedSort = AssetSortOption.For(AssetSortMode.NameAsc);
    /// <summary>Active sort applied to the middle list. Persists in-session.</summary>
    public AssetSortOption SelectedSort
    {
        get => _selectedSort;
        set
        {
            var v = value ?? AssetSortOption.For(AssetSortMode.NameAsc);
            this.RaiseAndSetIfChanged(ref _selectedSort, v);
            _lastSortMode = v.Mode;
            RefreshAssets();
        }
    }

    private AssetTypeNode? _selectedType;
    public AssetTypeNode? SelectedType
    {
        get => _selectedType;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedType, value);
            RefreshAssets();
        }
    }

    private string _filterText = string.Empty;
    public string FilterText
    {
        get => _filterText;
        set
        {
            this.RaiseAndSetIfChanged(ref _filterText, value);
            RefreshAssets();
        }
    }

    private AssetRowViewModel? _selectedAsset;
    public AssetRowViewModel? SelectedAsset
    {
        get => _selectedAsset;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedAsset, value);
            this.RaisePropertyChanged(nameof(HasSelection));
        }
    }

    public bool HasSelection => _selectedAsset != null;

    public string HeaderText =>
        SelectedType == null
            ? "Asset Manager"
            : $"Asset Manager — {SelectedType.DisplayName} ({Assets.Count})";

    public bool IsEmpty => Assets.Count == 0;

    /// <summary>Re-enumerate the selected source, apply the name filter, and
    /// reset the selection. Cheap — adapters snapshot in-memory library lists.</summary>
    public void RefreshAssets()
    {
        Assets.Clear();
        var src = SelectedType?.Source;
        if (src != null)
        {
            string filter = _filterText.Trim();
            var rows = new List<AssetRowViewModel>();
            foreach (var d in src.Enumerate())
            {
                if (filter.Length > 0 &&
                    d.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                rows.Add(new AssetRowViewModel(d));
            }
            foreach (var row in SortRows(rows, _selectedSort.Mode))
                Assets.Add(row);
        }
        SelectedAsset = null;
        this.RaisePropertyChanged(nameof(HeaderText));
        this.RaisePropertyChanged(nameof(IsEmpty));
    }

    // Stable sort of the filtered rows by the active mode. Name compares are
    // ordinal-ignore-case; ties break on name so equal sizes/dates stay tidy.
    private static IEnumerable<AssetRowViewModel> SortRows(
        List<AssetRowViewModel> rows, AssetSortMode mode)
    {
        Comparison<AssetRowViewModel> byName =
            (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);

        switch (mode)
        {
            case AssetSortMode.NameDesc:
                rows.Sort((a, b) => byName(b, a));
                break;
            case AssetSortMode.SizeDesc:
                rows.Sort((a, b) =>
                {
                    int c = b.Descriptor.SizeOnDisk.CompareTo(a.Descriptor.SizeOnDisk);
                    return c != 0 ? c : byName(a, b);
                });
                break;
            case AssetSortMode.SizeAsc:
                rows.Sort((a, b) =>
                {
                    int c = a.Descriptor.SizeOnDisk.CompareTo(b.Descriptor.SizeOnDisk);
                    return c != 0 ? c : byName(a, b);
                });
                break;
            case AssetSortMode.NewestFirst:
                rows.Sort((a, b) =>
                {
                    int c = Nullable.Compare(b.Descriptor.CreatedAt, a.Descriptor.CreatedAt);
                    return c != 0 ? c : byName(a, b);
                });
                break;
            case AssetSortMode.OldestFirst:
                rows.Sort((a, b) =>
                {
                    int c = Nullable.Compare(a.Descriptor.CreatedAt, b.Descriptor.CreatedAt);
                    return c != 0 ? c : byName(a, b);
                });
                break;
            case AssetSortMode.NameAsc:
            default:
                rows.Sort(byName);
                break;
        }
        return rows;
    }

    public ReactiveCommand<Unit, Unit> CloseCommand   { get; }
    public ReactiveCommand<Unit, Unit> RefreshCommand { get; }
    public ReactiveCommand<Unit, Unit> EditCommand    { get; }

    /// <summary>Ask the shell to open the selected asset in its own editor
    /// (A2 routing). No-op when nothing is selected.</summary>
    public void RaiseOpen()
    {
        var row = SelectedAsset;
        if (row == null) return;
        OpenRequested?.Invoke(this, new AssetOpenEventArgs(row.Descriptor.Kind, row.Descriptor.Name));
    }

    /// <summary>Bulk export (A3) — bundle the given rows' JSON into a zip and
    /// raise <see cref="ExportRequested"/> for the host to write. Rows are the
    /// middle-list's current multi-selection, passed from the view. No-op when
    /// empty or when nothing serializes.</summary>
    public void ExportBundle(IReadOnlyList<AssetRowViewModel> rows)
        => ExportDescriptors(
            rows == null
                ? System.Array.Empty<AssetDescriptor>()
                : rows.Select(r => r.Descriptor).ToList());

    /// <summary>#79A — export every asset of the currently-selected type as a
    /// bundle (no manual select-all needed).</summary>
    public void ExportAllOfCurrentType()
        => ExportDescriptors(SelectedType?.Source?.Enumerate().ToList()
            ?? (IReadOnlyList<AssetDescriptor>)System.Array.Empty<AssetDescriptor>());

    /// <summary>#79A — export every saved asset across every type as one bundle.</summary>
    public void ExportEverything()
    {
        var all = new List<AssetDescriptor>();
        foreach (var s in _sources)
            all.AddRange(s.Enumerate());
        ExportDescriptors(all);
    }

    // Shared export core: zip the given descriptors' JSON (each resolved to its
    // own source, so a mixed-kind set bundles correctly) and raise the export
    // event. No-op when empty or when nothing serializes (e.g. read-only
    // built-ins whose ExportJson returns null).
    private void ExportDescriptors(IReadOnlyList<AssetDescriptor> descriptors)
    {
        if (descriptors == null || descriptors.Count == 0) return;

        byte[] bytes;
        int written = 0;
        using (var ms = new MemoryStream())
        {
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var d in descriptors)
                {
                    var src = SourceFor(d.Kind);
                    string? json = src?.ExportJson(d.Name);
                    if (json == null) continue;

                    var entry = zip.CreateEntry(EntryPath(d, used), CompressionLevel.Optimal);
                    using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                    w.Write(json);
                    written++;
                }
            }
            bytes = ms.ToArray();
        }

        if (written == 0) return;
        ExportRequested?.Invoke(this,
            new AssetExportEventArgs(bytes, $"fracturingfog-assets-{DateTime.Now:yyyyMMdd-HHmmss}.zip", written));
    }

    /// <summary>Ask the host to pick a bundle file to import (A3 import). The
    /// host reads the bytes and calls back into <see cref="ImportBundle"/> — this
    /// VM never touches file dialogs (same split as export).</summary>
    public void RequestImport() => ImportRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>#780 — ask the host to pick a .json file and import it into one kind.</summary>
    public void RequestJsonImport(AssetKind kind, string title)
        => JsonImportRequested?.Invoke(this, new AssetJsonImportEventArgs(kind, title));

    /// <summary>#780 — raised by <see cref="RequestJsonImport"/>; the shell passes it on to the
    /// importer the editors use.</summary>
    public event EventHandler<AssetJsonImportEventArgs>? JsonImportRequested;

    /// <summary>Bulk import (A3 import) — read a zip bundle produced by
    /// <see cref="ExportBundle"/> and route each <c>&lt;Kind&gt;/&lt;name&gt;.json</c>
    /// entry back to its source. The folder segment picks the source; the entry's
    /// own Name keys the store. Same-name collisions replace when
    /// <paramref name="overwrite"/> is set, otherwise skip. Re-enumerates the
    /// current list afterwards so imports show immediately.</summary>
    public AssetImportSummary ImportBundle(byte[] zipBytes, bool overwrite)
    {
        var summary = new AssetImportSummary();
        if (zipBytes == null || zipBytes.Length == 0) return summary;

        try
        {
            using var ms = new MemoryStream(zipBytes, writable: false);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
            foreach (var entry in zip.Entries)
            {
                // Directories / non-JSON payloads (entry.Name is blank for dir
                // markers) aren't assets.
                if (string.IsNullOrEmpty(entry.Name)) continue;
                if (!entry.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;

                if (!TryKindFromPath(entry.FullName, out var kind))
                {
                    summary.Failed++;
                    continue;
                }
                var src = SourceFor(kind);
                if (src == null) { summary.Failed++; continue; }

                string json;
                using (var s = entry.Open())
                    json = FracturingFog.Abstractions.ImportedJson.ReadStream(s, summary.Repairs);

                var result = src.ImportJson(json, overwrite);
                summary.Tally(result.Status);
            }
        }
        catch (Exception)
        {
            // A malformed archive throws on open/read — report it as a bad bundle
            // rather than crashing the manager.
            summary.Unreadable = true;
        }

        RefreshAssets();
        return summary;
    }

    // First path segment ("Region/Foo.json" → "Region") is the AssetKind name the
    // export wrote. Case-insensitive so a hand-edited bundle still resolves.
    private static bool TryKindFromPath(string fullName, out AssetKind kind)
    {
        kind = default;
        int slash = fullName.IndexOf('/');
        if (slash <= 0) slash = fullName.IndexOf('\\'); // tolerate back-slash separators
        if (slash <= 0) return false;
        string folder = fullName.Substring(0, slash);
        return Enum.TryParse(folder, ignoreCase: true, out kind);
    }

    private IAssetSource? SourceFor(AssetKind kind)
    {
        foreach (var s in _sources)
            if (s.Kind == kind) return s;
        return null;
    }

    // "<Type>/<sanitized name>.json", de-duplicated so two assets that sanitize
    // to the same filename don't collide inside the archive.
    private static string EntryPath(AssetDescriptor d, HashSet<string> used)
    {
        string safe = Sanitize(d.Name);
        string baseP = $"{d.Kind}/{safe}";
        string path = baseP + ".json";
        int n = 1;
        while (!used.Add(path))
            path = $"{baseP} ({n++}).json";
        return path;
    }

    private static string Sanitize(string name)
    {
        var sb = new StringBuilder(name.Length);
        var invalid = Path.GetInvalidFileNameChars();
        foreach (char c in name)
            sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        string result = sb.ToString().Trim();
        return result.Length == 0 ? "asset" : result;
    }

    /// <summary>Raised by the Close button; the shell hides the window.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Raised when the user edits a row (Edit button / double-click).
    /// The shell routes the kind+name to the type's own editor.</summary>
    public event EventHandler<AssetOpenEventArgs>? OpenRequested;

    /// <summary>Raised with the assembled zip bytes for the host to save (A3).</summary>
    public event EventHandler<AssetExportEventArgs>? ExportRequested;

    /// <summary>Raised when the user clicks Import bundle — the host picks a zip,
    /// reads the bytes, and calls <see cref="ImportBundle"/> (A3 import).</summary>
    public event EventHandler? ImportRequested;
}

/// <summary>Tally of one import pass, shown back to the user. Shared by the
/// Asset Manager's zip bundle (A3) and the per-editor JSON import.</summary>
public sealed class AssetImportSummary
{
    public int Added { get; set; }
    public int Replaced { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }

    /// <summary>The file itself couldn't be opened/parsed — not a valid zip
    /// bundle, or not valid JSON. Distinct from a readable file that simply
    /// held no assets.</summary>
    public bool Unreadable { get; set; }

    public int Total => Added + Replaced + Skipped + Failed;

    /// <summary>#1212 — encoding / character repairs applied to the imported
    /// text (e.g. "decoded as UTF-16 LE"), listed in <see cref="Describe"/>.</summary>
    public FracturingFog.Abstractions.ImportTextReport Repairs { get; } = new();

    public void Tally(AssetImportStatus status)
    {
        switch (status)
        {
            case AssetImportStatus.Added:         Added++;    break;
            case AssetImportStatus.Replaced:      Replaced++; break;
            case AssetImportStatus.SkippedExists: Skipped++;  break;
            default:                              Failed++;   break;
        }
    }

    /// <summary>One-line human summary for the host's confirmation dialog.</summary>
    public string Describe()
    {
        if (Unreadable) return "Import failed: the file could not be read as assets.";
        if (Total == 0) return "Nothing to import — the file held no assets.";

        var parts = new System.Collections.Generic.List<string>(4);
        if (Added > 0)    parts.Add($"{Added} added");
        if (Replaced > 0) parts.Add($"{Replaced} replaced");
        if (Skipped > 0)  parts.Add($"{Skipped} skipped (already exist)");
        if (Failed > 0)   parts.Add($"{Failed} failed");
        string text = "Import complete: " + string.Join(", ", parts) + ".";
        if (Repairs.HasFixes)
            text += "\n\nThe file needed repair: " + string.Join("; ", Repairs.Notes) + ".";
        return text;
    }
}

/// <summary>Carries an Asset Manager row's kind + name to the shell's editor
/// router (A2).</summary>
public sealed class AssetOpenEventArgs : EventArgs
{
    public AssetOpenEventArgs(AssetKind kind, string name)
    {
        Kind = kind;
        Name = name;
    }

    public AssetKind Kind { get; }
    public string Name { get; }
}

/// <summary>Carries an assembled export bundle (zip bytes + suggested filename +
/// asset count) from the Asset Manager to the host, which shows the save picker
/// and writes the file (A3).</summary>
public sealed class AssetExportEventArgs : EventArgs
{
    public AssetExportEventArgs(byte[] zipBytes, string suggestedName, int count)
    {
        ZipBytes = zipBytes;
        SuggestedName = suggestedName;
        Count = count;
    }

    public byte[] ZipBytes { get; }
    public string SuggestedName { get; }
    public int Count { get; }
}

/// <summary>Carries a host-owned editor request (source editors + slideshow
/// configs) from the shell to AvaloniaShellBootstrap, which owns those open
/// paths (A2).</summary>
public sealed class AssetHostEditorEventArgs : EventArgs
{
    public AssetHostEditorEventArgs(AssetKind kind, string name)
    {
        Kind = kind;
        Name = name;
    }

    public AssetKind Kind { get; }
    public string Name { get; }
}

/// <summary>Carries a per-editor JSON import request (one asset kind) from the
/// shell to AvaloniaShellBootstrap, which owns the file picker. The host reads
/// the chosen file and calls <c>ShellViewModel.ImportAssetsFromJson</c> back
/// with its text.</summary>
public sealed class AssetJsonImportEventArgs : EventArgs
{
    public AssetJsonImportEventArgs(AssetKind kind, string title)
    {
        Kind = kind;
        Title = title;
    }

    public AssetKind Kind { get; }

    /// <summary>Dialog caption, e.g. "Import Scenes".</summary>
    public string Title { get; }
}

/// <summary>Sort orders offered for every Asset Manager list (issue #51).</summary>
public enum AssetSortMode
{
    NameAsc,
    NameDesc,
    SizeDesc,
    SizeAsc,
    NewestFirst,
    OldestFirst,
}

/// <summary>Display wrapper binding a human label to an <see cref="AssetSortMode"/>
/// for the sort combo. Shares one static option list across every VM instance.</summary>
public sealed class AssetSortOption
{
    public AssetSortOption(AssetSortMode mode, string label)
    {
        Mode = mode;
        Label = label;
    }

    public AssetSortMode Mode { get; }
    public string Label { get; }

    public override string ToString() => Label;

    public static IReadOnlyList<AssetSortOption> All { get; } = new[]
    {
        new AssetSortOption(AssetSortMode.NameAsc,     "Name (A→Z)"),
        new AssetSortOption(AssetSortMode.NameDesc,    "Name (Z→A)"),
        new AssetSortOption(AssetSortMode.SizeDesc,    "Size, approx. (largest first)"),
        new AssetSortOption(AssetSortMode.SizeAsc,     "Size, approx. (smallest first)"),
        new AssetSortOption(AssetSortMode.NewestFirst, "Created (newest first)"),
        new AssetSortOption(AssetSortMode.OldestFirst, "Created (oldest first)"),
    };

    /// <summary>The shared option instance for a mode (so combo SelectedItem
    /// reference-matches the ItemsSource entry).</summary>
    public static AssetSortOption For(AssetSortMode mode)
    {
        foreach (var o in All)
            if (o.Mode == mode) return o;
        return All[0];
    }
}

/// <summary>Left-pane type-tree node — a thin display wrapper over one source.</summary>
public sealed class AssetTypeNode
{
    public AssetTypeNode(IAssetSource source) => Source = source;

    public IAssetSource Source { get; }
    public string DisplayName => Source.DisplayName;
    public AssetKind Kind => Source.Kind;
}

/// <summary>Middle-pane / detail row — display wrapper over an AssetDescriptor.</summary>
public sealed class AssetRowViewModel : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    public AssetRowViewModel(AssetDescriptor descriptor) => Descriptor = descriptor;

    public AssetDescriptor Descriptor { get; }

    public string Name => Descriptor.Name;
    public string KindLabel => Descriptor.Kind.ToString();
    public string SizeText => FormatSize(Descriptor.SizeOnDisk);
    public string CreatedText => Descriptor.CreatedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "—";

    /// <summary>#2070: last saved (local time); "—" until the asset is saved again after the stamps shipped.</summary>
    public string UpdatedText => Descriptor.UpdatedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "—";

    /// <summary>True for app-shipped assets (e.g. built-in colour themes) that
    /// aren't in the user's library — read-only, no size on disk.</summary>
    public bool IsReadOnly => Descriptor.ReadOnly;

    /// <summary>Detail-pane provenance line.</summary>
    public string SourceText => Descriptor.ReadOnly ? "Built-in (read-only)" : "User asset";

    // Decoded lazily. The source hands either eager bytes (Descriptor.ThumbnailBytes,
    // e.g. data-driven gradient swatches) or a lazy factory (Descriptor.ThumbnailFactory,
    // e.g. built-in colour maps sampled into a strip) — the factory only runs on
    // first display, keeping ~250 built-ins off the enumerate path. Null for
    // asset types with neither, which the view hides via HasThumbnail.
    private global::Avalonia.Media.Imaging.Bitmap? _thumbnail;
    private bool _thumbnailLoaded;
    public global::Avalonia.Media.Imaging.Bitmap? Thumbnail
    {
        get
        {
            if (!_thumbnailLoaded)
            {
                _thumbnailLoaded = true;
                var bytes = Descriptor.ThumbnailBytes;
                if ((bytes == null || bytes.Length == 0) && Descriptor.ThumbnailFactory != null && Descriptor.Kind == AssetKind.Region)
                {
                    // #2070: region pictures are real renders: draw them off the UI thread.
                    var factory = Descriptor.ThumbnailFactory;
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        byte[]? b = null;
                        try { b = factory(); } catch { }
                        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                        {
                            if (b == null || b.Length == 0) return;
                            try { using var ms = new MemoryStream(b); _thumbnail = new global::Avalonia.Media.Imaging.Bitmap(ms); }
                            catch { return; }
                            PropertyChanged?.Invoke(this, new(nameof(Thumbnail)));
                            PropertyChanged?.Invoke(this, new(nameof(HasThumbnail)));
                        });
                    });
                    return null;
                }
                if ((bytes == null || bytes.Length == 0) && Descriptor.ThumbnailFactory != null)
                {
                    try { bytes = Descriptor.ThumbnailFactory.Invoke(); }
                    catch { bytes = null; }
                }
                if (bytes != null && bytes.Length > 0)
                {
                    try { using var ms = new MemoryStream(bytes); _thumbnail = new global::Avalonia.Media.Imaging.Bitmap(ms); }
                    catch { _thumbnail = null; }
                }
            }
            return _thumbnail;
        }
    }

    public bool HasThumbnail => Thumbnail != null;

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "—";
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:0.#} KB";
        return $"{kb / 1024.0:0.#} MB";
    }
}
