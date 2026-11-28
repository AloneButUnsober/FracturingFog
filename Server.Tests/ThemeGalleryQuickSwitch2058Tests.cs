// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2058 theme family folding and #2059 Quick Switch prefix / per-group limit.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using FracturingFog.Models;
using FracturingFog.Pickers;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class ThemeGalleryQuickSwitch2058Tests
{
    [Theory]
    [InlineData("MS Standard Blue (Pbr3D)", "MS Standard Blue", "PBR")]
    [InlineData("MS Standard Blue (GradientLinear)", "MS Standard Blue", "Gradient")]
    [InlineData("Bird of Paradise Phong 3D", "Bird of Paradise", "Phong 3D")]
    [InlineData("Bird of Paradise Cycling", "Bird of Paradise", "Cycling")]
    [InlineData("Bird of Paradise PBR", "Bird of Paradise", "PBR")]
    [InlineData("New 3D GRAD", "New 3D", "Gradient")]
    [InlineData("New 3D CYC MOD", "New 3D", "Cycling MOD")]
    [InlineData("Emerald Ghost GRAD", "Emerald Ghost", "Gradient")]
    public void Split_strips_kind_markers(string name, string family, string marker)
    {
        var (f, m) = ThemeFamilies.Split(name);
        Assert.Equal(family, f);
        Assert.Equal(marker, m);
    }

    [Theory]
    [InlineData("Plasma 9 TST (2)")]
    [InlineData("Bird of Paradise")]
    [InlineData("Acid Carnival Neon")]
    [InlineData("Cycling")]          // a bare kind word is a name, not a marker
    [InlineData("Emerald Ghost GRAD2")]
    public void Split_leaves_unmarked_names_alone(string name)
    {
        var (f, m) = ThemeFamilies.Split(name);
        Assert.Equal(name, f);
        Assert.Null(m);
    }

    private static ThemeInfo T(string name, string kind, string cat = "Cat")
        => new(name, kind, cat, "", true, new uint[] { 0xFF000000, 0xFFFFFFFF });

    [Fact]
    public void Fold_groups_variants_with_labels_from_the_real_kind()
    {
        var fams = ThemeFamilies.Fold(new[]
        {
            // The MS Standard "(Gradient)" theme is really a cycling palette.
            T("MS Standard Blue (Gradient)", "GradientCyclic", "Mandelbrot Standard"),
            T("MS Standard Blue (GradientLinear)", "GradientLinear", "Mandelbrot Standard"),
            T("MS Standard Blue (Pbr3D)", "Relief3D", "Mandelbrot Standard"),
            T("MS Standard Blue (Phong3D)", "Relief3D", "Mandelbrot Standard"),
            T("Bird of Paradise", "GradientLinear", "Nature"),
            T("Bird of Paradise Cycling", "GradientCyclic", "Nature"),
            T("Acid Carnival Neon", "GradientCyclic", "Eye Trick"),
        });
        Assert.Equal(new[] { "Acid Carnival Neon", "Bird of Paradise", "MS Standard Blue" }, fams.Select(f => f.Name));

        var ms = fams.Single(f => f.Name == "MS Standard Blue");
        Assert.Equal("Mandelbrot Standard", ms.Category);
        Assert.Equal(new[] { "Cycling", "Gradient", "PBR", "Phong 3D" }, ms.Variants.Select(v => v.Label));

        var bird = fams.Single(f => f.Name == "Bird of Paradise");
        Assert.Equal("Bird of Paradise", bird.Variants[0].Theme.Name);   // unmarked base first
        Assert.Equal(new[] { "Gradient", "Cycling" }, bird.Variants.Select(v => v.Label));
        Assert.Equal("Bird of Paradise Cycling", bird.Find("Bird of Paradise Cycling")!.Theme.Name);
        Assert.Single(fams.Single(f => f.Name == "Acid Carnival Neon").Variants);
    }

    [Fact]
    public void Fold_disambiguates_duplicate_variant_labels()
    {
        var fam = ThemeFamilies.Fold(new[] { T("New 3D", "Relief3D"), T("New 3D Phong", "Relief3D"), T("New 3D Phong 3D", "Relief3D") }).Single();
        var labels = fam.Variants.Select(v => v.Label).ToList();
        Assert.Equal(labels.Count, labels.Distinct().Count());
        Assert.Equal("3D", labels[0]);
        Assert.Contains("Phong 3D", labels);
        Assert.Contains("Phong 3D 2", labels);
    }

    [Fact]
    public void Shipped_theme_library_folds_to_fewer_families()
    {
        // The issue's observation: the shipped colorthemes.json (38 themes)
        // folds to far fewer cards. Guard the fold on the real names.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "Resources", "ColorThemes", "colorthemes.json")));
        var root = doc.RootElement;
        var arr = root.ValueKind == JsonValueKind.Array ? root : root.EnumerateObject().First(p => p.Value.ValueKind == JsonValueKind.Array).Value;
        var themes = new List<ThemeInfo>();
        foreach (var t in arr.EnumerateArray())
        {
            string Get(string a, string b) => t.TryGetProperty(a, out var v) || t.TryGetProperty(b, out v) ? v.ToString() : "";
            themes.Add(T(Get("Name", "name"), Get("Kind", "kind"), Get("Category", "category")));
        }
        var fams = ThemeFamilies.Fold(themes);
        Assert.True(themes.Count >= 30);
        Assert.True(fams.Count < themes.Count * 2 / 3, $"{themes.Count} themes → {fams.Count} families");
        Assert.Equal(4, fams.Single(f => f.Name == "MS Standard Blue").Variants.Count);
        Assert.Equal(4, fams.Single(f => f.Name == "Bird of Paradise").Variants.Count);
    }

    // ── #2059 Quick Switch helpers ─────────────────────────────────────────

    private static readonly Dictionary<string, string> Prefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["t:"] = "type", ["th:"] = "theme", ["r:"] = "region", [">"] = "command",
    };

    [Theory]
    [InlineData("t: mandel", "mandel", "type")]
    [InlineData("th:blue", "blue", "theme")]        // longest prefix wins over "t:"
    [InlineData("TH: Blue", "Blue", "theme")]
    [InlineData("r:seahorse", "seahorse", "region")]
    [InlineData("> record", "record", "command")]
    [InlineData("mandel", "mandel", null)]
    [InlineData("", "", null)]
    public void ParsePrefix_picks_the_scope(string input, string search, string? tag)
    {
        var (s, t) = PickerQuery.ParsePrefix(input, Prefixes);
        Assert.Equal(search, s);
        Assert.Equal(tag, t);
    }

    [Fact]
    public void Limit_keeps_the_top_rows_per_group()
    {
        var entries = Enumerable.Range(0, 20).Select(i =>
            new PickerEntry("k" + i, "n" + i, null, i < 12 ? "A" : "B", "x", new[] { "t" })).ToList();
        var groups = PickerQuery.Limit(PickerQuery.Apply(entries, null, null, null, null), 8);
        Assert.Equal(8, groups.Single(g => g.Group == "A").Entries.Count);
        Assert.Equal(8, groups.Single(g => g.Group == "B").Entries.Count);
        Assert.Equal("k0", groups[0].Entries[0].Key);
    }
}
