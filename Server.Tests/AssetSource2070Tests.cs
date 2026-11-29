// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2070: asset sources — duplicate / rename through the IAssetSource defaults,
// sidecar Created / Updated stamps, "used by" reference walking and the
// region thumbnail cache.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

using FracturingFog.Abstractions.Assets;
using FracturingFog.Assets;
using FracturingFog.Models;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class AssetSource2070Tests
{
    /// <summary>In-memory source: name → JSON with a Name field.</summary>
    private sealed class JsonSource : IAssetSource
    {
        public readonly Dictionary<string, string> Items = new(StringComparer.OrdinalIgnoreCase);
        public AssetKind Kind => AssetKind.Watermark;
        public string DisplayName => "Test";
        public IEnumerable<AssetDescriptor> Enumerate() => Items.Keys.Select(n => new AssetDescriptor(n, Kind, null, 0, null));
        public bool Delete(string name) => Items.Remove(name);
        public string? ExportJson(string name) => Items.TryGetValue(name, out var j) ? j : null;
        public AssetImportResult ImportJson(string json, bool overwrite)
        {
            var name = JsonNode.Parse(json)?["Name"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(name)) return AssetImportResult.Fail;
            bool exists = Items.ContainsKey(name);
            if (exists && !overwrite) return new AssetImportResult(AssetImportStatus.SkippedExists, name);
            if (exists) Items.Remove(name);   // keep the new spelling
            Items[name] = json;
            return new AssetImportResult(exists ? AssetImportStatus.Replaced : AssetImportStatus.Added, name);
        }
        public void Add(string name, int value) => Items[name] = JsonSerializer.Serialize(new { Name = name, Value = value });
    }

    [Fact]
    public void Copy_names_count_up_and_do_not_stack()
    {
        Assert.Equal("Sun (copy)", AssetNames.CopyName("Sun", new[] { "Sun" }));
        Assert.Equal("Sun (copy 2)", AssetNames.CopyName("Sun", new[] { "Sun", "sun (COPY)" }));
        Assert.Equal("Sun (copy 3)", AssetNames.CopyName("Sun (copy 2)", new[] { "Sun", "Sun (copy)", "Sun (copy 2)" }));
    }

    [Fact]
    public void With_name_sets_the_top_level_name_only()
    {
        var j = AssetNames.WithName("{\"name\":\"a\",\"Inner\":{\"Name\":\"keep\"}}", "b")!;
        var o = JsonNode.Parse(j)!;
        Assert.Equal("b", o["name"]!.GetValue<string>());
        Assert.Equal("keep", o["Inner"]!["Name"]!.GetValue<string>());
        Assert.Null(AssetNames.WithName("{\"Title\":\"x\"}", "b"));
        Assert.Null(AssetNames.WithName("not json", "b"));
    }

    [Fact]
    public void Duplicate_adds_a_copy_with_the_same_content()
    {
        IAssetSource src = new JsonSourceWith("Sun", 7);
        var copy = src.Duplicate("Sun");
        Assert.Equal("Sun (copy)", copy);
        var s = (JsonSourceWith)src;
        Assert.Equal(7, JsonNode.Parse(s.Items["Sun (copy)"])!["Value"]!.GetValue<int>());
        Assert.Equal("Sun (copy 2)", src.Duplicate("Sun"));
        Assert.Null(src.Duplicate("Missing"));
    }

    private sealed class JsonSourceWith : IAssetSource
    {
        private readonly JsonSource _inner = new();
        public JsonSourceWith(string name, int value) => _inner.Add(name, value);
        public Dictionary<string, string> Items => _inner.Items;
        public AssetKind Kind => _inner.Kind;
        public string DisplayName => _inner.DisplayName;
        public IEnumerable<AssetDescriptor> Enumerate() => _inner.Enumerate();
        public bool Delete(string name) => _inner.Delete(name);
        public string? ExportJson(string name) => _inner.ExportJson(name);
        public AssetImportResult ImportJson(string json, bool overwrite) => _inner.ImportJson(json, overwrite);
    }

    [Fact]
    public void Rename_moves_the_asset_and_refuses_taken_or_blank_names()
    {
        string a = "A-" + Guid.NewGuid().ToString("N")[..6], b = "B-" + Guid.NewGuid().ToString("N")[..6];
        var s = new JsonSource();
        s.Add(a, 1);
        s.Add(b, 2);
        IAssetSource src = s;
        Assert.False(src.Rename(a, b));          // taken
        Assert.False(src.Rename(a, "  "));       // blank
        Assert.False(src.Rename("missing", "x"));
        string c = "C-" + Guid.NewGuid().ToString("N")[..6];
        Assert.True(src.Rename(a, c));
        Assert.False(s.Items.ContainsKey(a));
        Assert.Equal(1, JsonNode.Parse(s.Items[c])!["Value"]!.GetValue<int>());
        Assert.Equal(c, JsonNode.Parse(s.Items[c])!["Name"]!.GetValue<string>());
    }

    [Fact]
    public void Rename_can_change_only_the_case()
    {
        string a = "lower-" + Guid.NewGuid().ToString("N")[..6];
        var s = new JsonSource();
        s.Add(a, 3);
        IAssetSource src = s;
        Assert.True(src.Rename(a, a.ToUpperInvariant()));
        Assert.Single(s.Items);
        Assert.Equal(a.ToUpperInvariant(), s.Items.Keys.Single());
    }

    // ── Stamps ───────────────────────────────────────────────────────────────

    private sealed record Item(string Name, int V);

    [Fact]
    public void Stamps_record_new_and_changed_entries_after_the_baseline()
    {
        string scope = "test-" + Guid.NewGuid().ToString("N");
        var old = AssetStamps.Now;
        try
        {
            AssetStamps.Observe(scope, new[] { new Item("a", 1) }, x => x.Name);       // baseline: no dates
            Assert.Equal(default, AssetStamps.Get(scope, "a"));

            var t1 = new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);
            AssetStamps.Now = () => t1;
            AssetStamps.Observe(scope, new[] { new Item("a", 1), new Item("b", 2) }, x => x.Name);
            Assert.Equal(new AssetStamp(t1, t1), AssetStamps.Get(scope, "b"));
            Assert.Equal(default, AssetStamps.Get(scope, "a"));                       // unchanged: still none

            var t2 = t1.AddHours(3);
            AssetStamps.Now = () => t2;
            AssetStamps.Observe(scope, new[] { new Item("a", 9), new Item("b", 2) }, x => x.Name);
            Assert.Equal(new AssetStamp(null, t2), AssetStamps.Get(scope, "a"));       // changed: Updated only
            Assert.Equal(new AssetStamp(t1, t1), AssetStamps.Get(scope, "b"));

            AssetStamps.Observe(scope, new[] { new Item("b", 2) }, x => x.Name);
            Assert.Equal(default, AssetStamps.Get(scope, "a"));                       // removed
        }
        finally { AssetStamps.Now = old; }
    }

    // ── Used by / retarget ───────────────────────────────────────────────────

    [Fact]
    public void Reference_walk_finds_names_under_kind_keys_only()
    {
        var node = JsonNode.Parse("""
            { "Name": "Sun", "Title": "Sun", "RegionName": "Sun",
              "Steps": [ { "Region": "sun" }, { "Region": "Moon" } ],
              "Regions": [ "Sun", "Moon" ], "Theme": "Sun" }
            """)!;
        var words = AssetLibraryOps.KeywordsFor(AssetKind.Region);
        Assert.Equal(3, AssetLibraryOps.Walk(node, null, words, "Sun", null));   // RegionName, Steps[0].Region, Regions[0]
        Assert.Equal(3, AssetLibraryOps.Walk(node, null, words, "Sun", "Star"));
        Assert.Equal("Star", node["RegionName"]!.GetValue<string>());
        Assert.Equal("Star", node["Steps"]![0]!["Region"]!.GetValue<string>());
        Assert.Equal("Star", node["Regions"]![0]!.GetValue<string>());
        Assert.Equal("Sun", node["Title"]!.GetValue<string>());    // not a region key
        Assert.Equal("Sun", node["Theme"]!.GetValue<string>());
        Assert.Equal("Moon", node["Regions"]![1]!.GetValue<string>());
    }

    [Fact]
    public void Only_places_and_looks_can_be_referenced()
    {
        Assert.True(AssetLibraryOps.CanBeReferenced(AssetKind.Region));
        Assert.True(AssetLibraryOps.CanBeReferenced(AssetKind.ColorTheme));
        Assert.True(AssetLibraryOps.CanBeReferenced(AssetKind.LightingFx));
        Assert.False(AssetLibraryOps.CanBeReferenced(AssetKind.Scene));
        Assert.Empty(AssetLibraryOps.UsedBy(AssetKind.Scene, "x"));
    }

    // ── Region thumbnails ────────────────────────────────────────────────────

    [Fact]
    public void Region_thumbnails_render_once_and_rerender_when_the_region_changes()
    {
        var r = new FractalRegion { Name = "thumb-" + Guid.NewGuid().ToString("N"), CenterX = -0.5, CenterY = 0.1, Zoom = 2 };
        int calls = 0;
        uint[]? Render(FractalRegion _, int w, int h) { calls++; return Enumerable.Repeat(0xFF336699u, w * h).ToArray(); }

        var png = RegionThumbnails.Get(r, Render);
        Assert.NotNull(png);
        Assert.Equal(0x89, png![0]);                 // PNG signature
        Assert.NotNull(RegionThumbnails.Get(r, Render));
        Assert.Equal(1, calls);                      // cached

        r.Zoom = 4;                                  // content changed → new key
        Assert.NotNull(RegionThumbnails.Get(r, Render));
        Assert.Equal(2, calls);

        Assert.Null(RegionThumbnails.Get(new FractalRegion { Name = "none-" + Guid.NewGuid() }, (_, _, _) => null));
    }
}
