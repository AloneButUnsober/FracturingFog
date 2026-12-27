// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2071: Library view model — kind groups and layouts, search across kinds,
// multi-select, duplicate / rename / delete with undo, favourites, primary
// actions and source previews, over in-memory asset sources.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

using FracturingFog.Abstractions.Assets;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class Library2071Tests
{
    private sealed class MemSource : IAssetSource
    {
        public readonly Dictionary<string, string> Items = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> BuiltIn = new(StringComparer.OrdinalIgnoreCase);
        public MemSource(AssetKind kind) => Kind = kind;
        public AssetKind Kind { get; }
        public string DisplayName => Kind.ToString();
        public IEnumerable<AssetDescriptor> Enumerate()
            => Items.Keys.Select(n => new AssetDescriptor(n, Kind, null, Items[n].Length, null, ReadOnly: BuiltIn.Contains(n))).ToList();
        public bool Delete(string name) => !BuiltIn.Contains(name) && Items.Remove(name);
        public string? ExportJson(string name) => !BuiltIn.Contains(name) && Items.TryGetValue(name, out var j) ? j : null;
        public AssetImportResult ImportJson(string json, bool overwrite)
        {
            var name = JsonNode.Parse(json)?["Name"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(name)) return AssetImportResult.Fail;
            bool exists = Items.ContainsKey(name);
            if (exists && !overwrite) return new AssetImportResult(AssetImportStatus.SkippedExists, name);
            if (exists) Items.Remove(name);
            Items[name] = json;
            return new AssetImportResult(exists ? AssetImportStatus.Replaced : AssetImportStatus.Added, name);
        }
        public MemSource With(string name, string? source = null)
        {
            Items[name] = JsonSerializer.Serialize(new { Name = name, Source = source ?? "z*z + c" });
            return this;
        }
    }

    private static readonly object s_rxLock = new();
    private static bool s_rxReady;

    private static (LibraryViewModel Lib, MemSource Regions, MemSource Bulbs, MemSource Themes) Make()
    {
        lock (s_rxLock)
        {
            if (!s_rxReady)
            {
                try { ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp(); }
                catch (InvalidOperationException) { }
                s_rxReady = true;
            }
        }
        string tag = Guid.NewGuid().ToString("N")[..6];
        var regions = new MemSource(AssetKind.Region).With("Sun " + tag).With("Moon " + tag);
        var bulbs = new MemSource(AssetKind.UserBulb).With("Bulb " + tag, "line1\nline2\nline3");
        var themes = new MemSource(AssetKind.ColorTheme).With("Mine " + tag);
        themes.Items["Built " + tag] = JsonSerializer.Serialize(new { Name = "Built " + tag });
        themes.BuiltIn.Add("Built " + tag);
        var sources = new IAssetSource[] { themes, bulbs, regions };
        var core = new AssetManagerViewModel(sources);
        return (new LibraryViewModel(core, sources), regions, bulbs, themes);
    }

    [Fact]
    public void Kinds_are_grouped_with_plain_names_in_board_order()
    {
        var (lib, _, _, _) = Make();
        Assert.Equal(new[] { "Regions", "Colour themes", "User bulbs" }, lib.Kinds.Select(k => k.Title));
        Assert.Equal(new[] { "Places", "Looks", "Code" }, lib.Kinds.Select(k => k.Group));
        Assert.Equal("Regions", lib.SelectedKind!.Title);
        Assert.Equal(2, lib.Items.Count);
        Assert.Equal(2, lib.Kinds[0].Count);
    }

    [Fact]
    public void Each_kind_opens_in_its_layout()
    {
        Assert.Equal(LibraryLayout.Grid, LibraryViewModel.DefaultLayout(AssetKind.Region));
        Assert.Equal(LibraryLayout.Grid, LibraryViewModel.DefaultLayout(AssetKind.ColorTheme));
        Assert.Equal(LibraryLayout.List, LibraryViewModel.DefaultLayout(AssetKind.Scene));
        Assert.Equal(LibraryLayout.Code, LibraryViewModel.DefaultLayout(AssetKind.UserBulb));
        var (lib, _, _, _) = Make();
        lib.SelectedKind = lib.Kinds.Single(k => k.Kind == AssetKind.UserBulb);
        Assert.True(lib.IsCode);
        Assert.Equal("line1\nline2\nline3", lib.Items.Single().CodePreview);
    }

    [Fact]
    public void Json_import_goes_to_the_kind_shown_in_the_detail_pane()   // #780
    {
        var (lib, _, bulbs, _) = Make();
        AssetJsonImportEventArgs? asked = null;
        lib.Core.JsonImportRequested += (_, e) => asked = e;
        Assert.Equal("Import .json into Regions…", lib.ImportJsonText);
        lib.SelectedKind = lib.Kinds.Single(k => k.Kind == AssetKind.ColorTheme);
        lib.ImportJson();
        Assert.Equal((AssetKind.ColorTheme, "Import into Colour themes"), (asked!.Kind, asked.Title));
        // A search shows every kind: the selected item's kind counts, not the rail's.
        lib.Search = bulbs.Items.Keys.Single();
        lib.Click(lib.Items.Single(), false, false);
        Assert.Equal("Import .json into User bulbs…", lib.ImportJsonText);
        lib.ImportJson();
        Assert.Equal(AssetKind.UserBulb, asked.Kind);
    }

    [Fact]
    public void Grid_rows_follow_the_column_count()
    {
        var (lib, regions, _, _) = Make();
        for (int i = 0; i < 5; i++) regions.With($"r{i}-{Guid.NewGuid():N}");
        lib.Reload();
        lib.Columns = 3;
        Assert.Equal(7, lib.Items.Count);
        Assert.Equal(3, lib.Rows.Count);
        Assert.Equal(1, lib.Rows[^1].Items.Count);
    }

    [Fact]
    public void Search_covers_every_kind()
    {
        var (lib, _, _, _) = Make();
        string tag = lib.Items[0].Name.Split(' ')[1];
        lib.Search = tag;
        Assert.Equal(5, lib.Items.Count);   // 2 regions, 1 bulb, 2 themes
        Assert.StartsWith("Search", lib.KindTitle);
        lib.Search = "";
        Assert.Equal(2, lib.Items.Count);
    }

    [Fact]
    public void Mine_hides_built_ins()
    {
        var (lib, _, _, _) = Make();
        lib.SelectedKind = lib.Kinds.Single(k => k.Kind == AssetKind.ColorTheme);
        Assert.Equal(2, lib.Items.Count);
        lib.OnlyMine = true;
        Assert.Single(lib.Items);
        Assert.False(lib.Items[0].IsBuiltIn);
    }

    [Fact]
    public void Ctrl_and_shift_click_select_several()
    {
        var (lib, regions, _, _) = Make();
        regions.With("x-" + Guid.NewGuid().ToString("N"));
        lib.Reload();
        lib.Click(lib.Items[0], ctrl: false, shift: false);
        lib.Click(lib.Items[2], ctrl: false, shift: true);
        Assert.Equal(3, lib.SelectionCount);
        lib.Click(lib.Items[1], ctrl: true, shift: false);
        Assert.Equal(2, lib.SelectionCount);
        Assert.True(lib.HasMulti);
        lib.Click(lib.Items[1], ctrl: false, shift: false);
        Assert.Equal(1, lib.SelectionCount);
        Assert.Same(lib.Items[1], lib.Selected);
    }

    [Fact]
    public void Duplicate_selects_the_copy()
    {
        var (lib, regions, _, _) = Make();
        lib.Click(lib.Items.First(i => i.Name.StartsWith("Sun")), false, false);
        var copy = lib.Duplicate();
        Assert.EndsWith("(copy)", copy);
        Assert.True(regions.Items.ContainsKey(copy!));
        Assert.Equal(copy, lib.Selected!.Name);
        Assert.True(lib.Selected.IsSelected);
    }

    [Fact]
    public void Rename_uses_the_provider_and_refuses_built_ins()
    {
        var (lib, regions, _, themes) = Make();
        lib.Click(lib.Items[0], false, false);
        string old = lib.Items[0].Name, renamed = "Renamed " + Guid.NewGuid().ToString("N")[..6];
        var saved = LibraryViewModel.RenameProvider;
        try
        {
            LibraryViewModel.RenameProvider = null;   // falls back to IAssetSource.Rename
            Assert.True(lib.Rename(renamed));
            Assert.False(regions.Items.ContainsKey(old));
            Assert.Equal(renamed, lib.Selected!.Name);
        }
        finally { LibraryViewModel.RenameProvider = saved; }

        lib.SelectedKind = lib.Kinds.Single(k => k.Kind == AssetKind.ColorTheme);
        lib.Click(lib.Items.Single(i => i.IsBuiltIn), false, false);
        Assert.False(lib.CanEdit);
        Assert.False(lib.Rename("Nope"));
    }

    [Fact]
    public void Delete_offers_undo_and_skips_built_ins()
    {
        var (lib, regions, _, _) = Make();
        lib.Click(lib.Items[0], false, false);
        lib.Click(lib.Items[1], ctrl: true, shift: false);
        Assert.Equal(2, lib.DeleteChosen());
        Assert.Empty(regions.Items);
        Assert.True(lib.CanUndo);
        Assert.Equal("Deleted 2 items.", lib.UndoText);
        Assert.Equal(2, lib.Undo());
        Assert.Equal(2, regions.Items.Count);
        Assert.False(lib.CanUndo);

        lib.SelectedKind = lib.Kinds.Single(k => k.Kind == AssetKind.ColorTheme);
        lib.Click(lib.Items.Single(i => i.IsBuiltIn), false, false);
        Assert.Equal(0, lib.DeleteChosen());
    }

    [Fact]
    public void Primary_action_labels_name_what_happens()
    {
        Assert.Equal("Go to region", LibraryViewModel.PrimaryLabelFor(AssetKind.Region));
        Assert.Equal("Apply to view", LibraryViewModel.PrimaryLabelFor(AssetKind.ColorTheme));
        Assert.Equal("Recall workspace", LibraryViewModel.PrimaryLabelFor(AssetKind.Workspace));
        Assert.Equal("Open in User Bulb", LibraryViewModel.PrimaryLabelFor(AssetKind.UserBulb));
        Assert.Equal("Open in Animation Editor", LibraryViewModel.PrimaryLabelFor(AssetKind.Animation));
        var (lib, _, _, _) = Make();
        AssetOpenEventArgs? got = null;
        lib.PrimaryRequested += (_, e) => got = e;
        lib.Primary(lib.Items[0]);
        Assert.Equal(AssetKind.Region, got!.Kind);
        Assert.Equal(lib.Items[0].Name, got.Name);
    }

    [Fact]
    public void Source_preview_reads_source_or_chain_steps()
    {
        Assert.Equal("a\nb", LibraryViewModel.SourcePreview("{\"Name\":\"x\",\"Source\":\"a\\r\\nb\"}"));
        Assert.Equal("s1\ns2", LibraryViewModel.SourcePreview("{\"Name\":\"x\",\"Chain\":[{\"Source\":\"s1\"},{\"Source\":\"s2\"}]}"));
        Assert.Equal("", LibraryViewModel.SourcePreview(null));
        Assert.Equal("", LibraryViewModel.SourcePreview("not json"));
    }
}
