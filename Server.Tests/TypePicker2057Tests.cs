// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2056 / #2057: FractalTypeCatalog, the shared picker filter / step logic and
// the favourites / recents store behind the toolbar Type picker.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using FracturingFog;
using FracturingFog.Models;
using FracturingFog.Pickers;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class TypePicker2057Tests
{
    // ── FractalTypeCatalog ──────────────────────────────────────────────────

    [Fact]
    public void Catalog_lists_each_type_once_with_label_and_description()
    {
        var all = FractalTypeCatalog.All;
        Assert.Equal(all.Count, all.Select(e => e.Type).Distinct().Count());
        Assert.Equal(all.Count, all.Select(e => e.Label).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var e in all)
        {
            Assert.False(string.IsNullOrWhiteSpace(e.Label), e.Type.ToString());
            Assert.False(string.IsNullOrWhiteSpace(e.Description), e.Type.ToString());
            Assert.Same(e, FractalTypeCatalog.Find(e.Type));
        }
    }

    [Fact]
    public void Every_FractalType_is_in_the_catalog()
    {
        // A new enum value must get a catalog entry, or it never shows in the
        // Type picker (the old label table silently omitted such values).
        var missing = Enum.GetValues<FractalType>().Where(t => FractalTypeCatalog.Find(t) == null).ToList();
        Assert.True(missing.Count == 0, "Not in FractalTypeCatalog: " + string.Join(", ", missing));
    }

    [Fact]
    public void Catalog_dimension_follows_FractalViewState_and_every_category_is_used()
    {
        foreach (var e in FractalTypeCatalog.All)
            Assert.Equal(FractalViewState.IsThreeD(e.Type), e.IsThreeD);
        var used = FractalTypeCatalog.All.Select(e => e.Category).ToHashSet();
        foreach (var c in Enum.GetValues<FractalTypeCategory>())
        {
            Assert.Contains(c, used);
            Assert.False(string.IsNullOrWhiteSpace(FractalTypeCatalog.CategoryLabel(c)));
        }
        Assert.Equal(FractalTypeCategory.PhysicsBasins, FractalTypeCatalog.Find(FractalType.ThreeBodyBasins)!.Category);
        Assert.True(FractalTypeCatalog.Find(FractalType.SlitCascade)!.IsPhysics);
        Assert.False(FractalTypeCatalog.Find(FractalType.Mandelbrot)!.IsPhysics);
        Assert.Equal(FractalTypeCategory.CalcGen, FractalTypeCatalog.Find(FractalType.GeneratedMandelbrotZ3)!.Category);
    }

    [Fact]
    public void SearchText_covers_label_category_enum_name_and_dimension()
    {
        var bulb = FractalTypeCatalog.Find(FractalType.Mandelbulb)!;
        string s = FractalTypeCatalog.SearchText(bulb);
        Assert.Contains("mandelbulb", s);
        Assert.Contains("3d raymarched", s);
        Assert.Contains(" 3d", s);
        Assert.Contains("physics", FractalTypeCatalog.SearchText(FractalTypeCatalog.Find(FractalType.CosmicWeb)!));
    }

    // ── PickerQuery ─────────────────────────────────────────────────────────

    private static PickerEntry P(string key, string group, string search, params string[] tags)
        => new(key, key, null, group, search, tags);

    private static readonly PickerEntry[] Sample =
    {
        P("mandel", "esc", "mandelbrot z^2 2d", "2d"),
        P("julia", "esc", "julia set 2d", "2d"),
        P("bulb", "ray", "mandelbulb 3d", "3d"),
        P("box", "ray", "mandelbox fold 3d", "3d"),
        P("web", "grav", "cosmic web galaxies 3d physics", "3d", "physics"),
    };

    [Fact]
    public void Search_terms_all_have_to_match()
    {
        var hits = PickerQuery.Flatten(PickerQuery.Apply(Sample, "mandel 3d", null, null, null));
        Assert.Equal(new[] { "bulb", "box" }, hits.Select(h => h.Key));
        Assert.Empty(PickerQuery.Flatten(PickerQuery.Apply(Sample, "mandel nope", null, null, null)));
        Assert.Equal(5, PickerQuery.Flatten(PickerQuery.Apply(Sample, "   ", null, null, null)).Count);
    }

    [Fact]
    public void Chips_groups_and_favourites_filter()
    {
        var fav = new HashSet<string> { "julia", "web" };
        Assert.Equal(new[] { "bulb", "box", "web" },
            PickerQuery.Flatten(PickerQuery.Apply(Sample, null, "3d", null, fav)).Select(h => h.Key));
        Assert.Equal(new[] { "julia", "web" },
            PickerQuery.Flatten(PickerQuery.Apply(Sample, null, PickerQuery.FavouritesChip, null, fav)).Select(h => h.Key));
        Assert.Equal(new[] { "bulb", "box" },
            PickerQuery.Flatten(PickerQuery.Apply(Sample, null, PickerQuery.AllChip, "ray", fav)).Select(h => h.Key));

        var counts = PickerQuery.GroupCounts(Sample, null, "3d", fav);
        Assert.False(counts.ContainsKey("esc"));
        Assert.Equal(2, counts["ray"]);
        Assert.Equal(1, counts["grav"]);
    }

    [Fact]
    public void Groups_follow_the_given_order()
    {
        var groups = PickerQuery.Apply(Sample, null, null, null, null, new[] { "grav", "esc" });
        Assert.Equal(new[] { "grav", "esc", "ray" }, groups.Select(g => g.Group));
    }

    [Fact]
    public void Step_wraps_and_starts_from_the_ends_when_current_is_filtered_out()
    {
        var list = PickerQuery.Flatten(PickerQuery.Apply(Sample, null, "3d", null, null));
        Assert.Equal("box", PickerQuery.Step(list, "bulb", +1)!.Key);
        Assert.Equal("bulb", PickerQuery.Step(list, "web", +1)!.Key);   // wrap forward
        Assert.Equal("web", PickerQuery.Step(list, "bulb", -1)!.Key);   // wrap back
        Assert.Equal("bulb", PickerQuery.Step(list, "mandel", +1)!.Key); // not in list → first
        Assert.Equal("web", PickerQuery.Step(list, "mandel", -1)!.Key);  // not in list → last
        Assert.Null(PickerQuery.Step(Array.Empty<PickerEntry>(), "x", 1));
    }

    // ── PickerStateStore ────────────────────────────────────────────────────

    [Fact]
    public void Store_persists_favourites_and_capped_recents()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ff-picker-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, PickerStateStore.FileName);
        try
        {
            var s = new PickerStateStore(path);
            Assert.True(s.ToggleFavourite("type", "type:Mandelbrot"));
            Assert.True(s.ToggleFavourite("type", "type:Julia"));
            Assert.False(s.ToggleFavourite("type", "type:Julia"));
            for (int i = 0; i < PickerStateStore.MaxRecents + 3; i++) s.AddRecent("type", "k" + i);
            s.AddRecent("type", "k5"); // re-use moves to front

            var reloaded = new PickerStateStore(path);
            Assert.True(reloaded.IsFavourite("type", "type:Mandelbrot"));
            Assert.False(reloaded.IsFavourite("type", "type:Julia"));
            var rec = reloaded.Recents("type");
            Assert.Equal(PickerStateStore.MaxRecents, rec.Count);
            Assert.Equal("k5", rec[0]);
            Assert.Equal("k10", rec[1]);
            Assert.Empty(reloaded.Recents("theme"));   // pickers are independent
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Store_loads_a_corrupt_file_as_empty()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ff-picker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, PickerStateStore.FileName);
        try
        {
            File.WriteAllText(path, "{ not json");
            var s = new PickerStateStore(path);
            Assert.Empty(s.Favourites("type"));
            s.AddRecent("type", "a");   // and it can save over it
            Assert.Equal(new[] { "a" }, new PickerStateStore(path).Recents("type"));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
