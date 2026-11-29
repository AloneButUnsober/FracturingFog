// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2112: the data behind the board-aligned forms — type-picker category
// colours / blurbs, the shared picker's count, tags, compact mode and detail
// actions, the theme gallery's rail order and count, and the Control Center
// page header.

using System;
using System.Collections.Generic;
using System.Linq;

using FracturingFog.Models;
using FracturingFog.Pickers;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class BoardAlignment2112Tests
{
    [Fact]
    public void Every_type_category_has_a_colour_and_a_blurb()
    {
        foreach (var c in Enum.GetValues<FractalTypeCategory>())
        {
            Assert.Matches("^#[0-9A-F]{6}$", FractalTypeCatalog.CategoryColor(c));
            Assert.False(string.IsNullOrWhiteSpace(FractalTypeCatalog.CategoryBlurb(c)), c.ToString());
        }
    }

    [Fact]
    public void Every_Control_Center_section_has_a_page_subtitle_and_caps_group()
    {
        foreach (var n in ControlCenterViewModel.AllSections)
        {
            Assert.False(string.IsNullOrWhiteSpace(n.Subtitle), n.Label);
            if (n.HasGroupHeader) Assert.Equal(n.GroupHeader!.ToUpperInvariant(), n.GroupCaps);
        }
        Assert.Single(ControlCenterViewModel.AllSections, n => n.ShowsTypeBadge);
        Assert.Equal(ControlCenterSection.ThisFractal, ControlCenterViewModel.AllSections.Single(n => n.ShowsTypeBadge).Section);
    }

    private static PickerEntry E(string key, string group, params string[] tags)
        => new(key, key, "desc " + key, group, key.ToLowerInvariant(), tags);

    private static PickerViewModel Picker(bool compact = false) => new(
        "test2112",
        new[] { new PickerChip(PickerQuery.AllChip, "All"), new PickerChip("a", "A"), new PickerChip("b", "B") },
        new[] { "G1", "G2" })
    {
        Compact = compact,
        GroupColor = g => g == "G1" ? "#111111" : "#222222",
        GroupBlurb = g => "about " + g,
        Badge = e => e.Tags.Contains("a") ? "A" : null,
        DetailActions = new[] { new PickerDetailAction("go", "Go there") },
    };

    [Fact]
    public void Picker_counts_tags_colours_and_blurbs()
    {
        var p = Picker();
        p.SetEntries(new[] { E("x", "G1", "a"), E("y", "G1", "b"), E("z", "G2", "a") });
        Assert.Equal("3 of 3", p.CountLabel);

        var headers = p.Rows.Where(r => r.IsHeader).ToList();
        Assert.Equal(new[] { "#111111", "#222222" }, headers.Select(h => h.HeaderColor));
        Assert.All(headers, h => Assert.StartsWith("about ", h.Blurb));
        Assert.Equal(2, headers[0].Count);
        Assert.Equal("A", p.Rows.Single(r => r.Entry?.Key == "x").Badge);
        Assert.False(p.Rows.Single(r => r.Entry?.Key == "y").HasBadge);
        Assert.Equal("#111111", p.Rail.Single(r => r.Group == "G1").DotColor);

        p.Search = "x";
        Assert.Equal("1 of 3", p.CountLabel);
    }

    [Fact]
    public void Compact_picker_cycles_chips_and_hides_recents()
    {
        var p = Picker(compact: true);
        p.SetEntries(new[] { E("x", "G1", "a"), E("y", "G2", "b") });
        Assert.False(p.IsFull);
        Assert.False(p.ShowRecents);
        p.CycleChip(+1);
        Assert.Equal("a", p.Chips.Single(c => c.IsSelected).Chip.Tag);
        p.CycleChip(-1);
        p.CycleChip(-1);
        Assert.Equal("b", p.Chips.Single(c => c.IsSelected).Chip.Tag);
    }

    [Fact]
    public void Detail_action_reports_the_shown_entry_and_closes()
    {
        var p = Picker();
        p.SetEntries(new[] { E("x", "G1", "a"), E("y", "G1", "b") });
        p.Highlighted = p.Rows.Single(r => r.Entry?.Key == "y");
        string? id = null; PickerEntry? got = null; bool closed = false;
        p.DetailActionRequested += (i, e) => { id = i; got = e; };
        p.CloseRequested += () => closed = true;
        p.RunDetailAction("go");
        Assert.Equal("go", id);
        Assert.Equal("y", got?.Key);
        Assert.True(closed);
    }

    private static ThemeInfo T(string name, string kind, string cat)
        => new(name, kind, cat, "", true, new uint[] { 0xFF000000, 0xFFFFFFFF });

    [Fact]
    public void Theme_gallery_lists_favourites_last_and_counts_families_and_themes()
    {
        var themes = new[]
        {
            T("Alpha (GradientLinear)", "GradientLinear", "Cat A"),
            T("Alpha (GradientCyclic)", "GradientCyclic", "Cat A"),
            T("Beta", "GradientLinear", "Cat B"),
        };
        var g = new ThemeGalleryViewModel(_ => themes, () => FractalType.Mandelbrot, () => "Beta", _ => { }, _ => { }, null);
        g.Open();
        Assert.Equal("All", g.Rail.First().Label);
        Assert.Equal("★ Favourites", g.Rail.Last().Label);
        Assert.Equal("2 families · 3 themes", g.CountLabel);
        Assert.Equal("Cat B", g.CurrentCategory);
    }
}
