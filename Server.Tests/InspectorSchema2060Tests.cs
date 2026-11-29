// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2060 / #2061: the Lighting & FX and Relief 3D inspector schemas. The UI
// binds rows by property name, so a typo would silently show a dead control:
// check every name against FractalParamsViewModel's source. And guard the
// Lighting & FX table against the batch preset block, so a new LightingFxData
// field can't be added without a row (or an explicit "not in the UI" entry).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using FracturingFog.Inspector;
using FracturingFog.Models;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class InspectorSchema2060Tests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static HashSet<string> VmProperties()
    {
        var vmDir = Path.Combine(RepoRoot(), "UI.Avalonia", "ViewModels");
        var names = new HashSet<string>(StringComparer.Ordinal);
        var rx = new Regex(@"public\s+(?:override\s+|virtual\s+)?[\w<>\[\],\.? ]+?\s+(?<n>[A-Z]\w*)\s*(?://[^\n]*)?\s*(?:\{|=>)", RegexOptions.Compiled);
        foreach (var f in Directory.EnumerateFiles(vmDir, "FractalParamsViewModel*.cs"))
            foreach (Match m in rx.Matches(File.ReadAllText(f)))
                names.Add(m.Groups["n"].Value);
        return names;
    }

    public static IEnumerable<object[]> Schemas()
    {
        yield return new object[] { "LightingFx" };
        yield return new object[] { "Relief3D" };
    }

    private static InspectorSection[] Get(string name) => name == "LightingFx" ? InspectorSchemas.LightingFx : InspectorSchemas.Relief3D;

    // Action rows name a view handler, not a view-model property.
    private static readonly HashSet<string> ActionKeys = new(StringComparer.Ordinal) { "OnBrowseHdriClick", "OnOpenLightingFxClick" };

    [Theory]
    [MemberData(nameof(Schemas))]
    public void Every_bound_name_is_a_FractalParamsViewModel_property(string schema)
    {
        var props = VmProperties();
        var missing = new List<string>();
        void Check(string? cond, string where)
        {
            if (cond == null) return;
            var (p, _) = InspectorCondition.Parse(cond);
            if (!props.Contains(p)) missing.Add($"{where}: {p}");
        }
        foreach (var s in Get(schema))
        {
            Check(s.SwitchProp, s.Key + " switch");
            Check(s.SwitchEnabledWhen, s.Key + " switch-enabled");
            Check(s.VisibleWhen, s.Key + " visible");
            if (s.CardSubtitles != null) foreach (var sub in s.CardSubtitles.Values) Check(sub, s.Key + " card subtitle");
            foreach (var r in s.Rows)
            {
                string where = $"{s.Key}/{r.Label}";
                if (r.Prop != null && !(r.Kind == RowKind.Action && ActionKeys.Contains(r.Prop))) Check(r.Prop, where);
                Check(r.Prop2, where);
                Check(r.Items, where);
                Check(r.VisibleWhen, where);
                Check(r.EnabledWhen, where);
                Check(r.LabelProp, where + " label");
            }
        }
        Assert.True(missing.Count == 0, "Not on FractalParamsViewModel:\n" + string.Join("\n", missing));
    }

    [Theory]
    [MemberData(nameof(Schemas))]
    public void Sections_are_unique_and_each_setting_appears_once(string schema)
    {
        var sections = Get(schema);
        Assert.Equal(sections.Length, sections.Select(s => s.Key).Distinct().Count());
        Assert.All(sections, s => Assert.NotEmpty(s.Rows));
        var valueRows = sections.SelectMany(s => s.Rows.Where(r => r.HasValue).Select(r => r.Prop!)).ToList();
        var dup = valueRows.GroupBy(p => p).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(dup.Count == 0, "Shown twice: " + string.Join(", ", dup));
        foreach (var r in sections.SelectMany(s => s.Rows))
        {
            if (r.Kind is RowKind.Slider) { Assert.NotNull(r.Min); Assert.NotNull(r.Max); Assert.True(r.Max > r.Min, r.Label); }
            if (r.Kind is RowKind.Choice) Assert.NotNull(r.Items);
            if (r.Kind is RowKind.Dial) Assert.NotNull(r.Prop2);
        }
    }

    [Fact]
    public void Every_light_has_a_card_with_a_direction_dial()
    {
        var lights = InspectorSchemas.LightingFx.Single(s => s.Key == "lights");
        Assert.Equal(new[] { "Light 1", "Light 2", "Light 3" }, lights.Cards);
        foreach (var card in lights.Cards)
        {
            var dial = lights.Rows.Single(r => r.Card == card && r.Kind == RowKind.Dial);
            Assert.EndsWith("Theta", dial.Prop);
            Assert.EndsWith("Phi", dial.Prop2);
        }
    }

    // LightingFxData fields with no Lighting & FX control today (they were not
    // in the old dialog either): caustics shape, the animation clock, render
    // backend switches and two expert sampling knobs. A new field must get a
    // row or be added here on purpose.
    private static readonly HashSet<string> NotInDialog = new(StringComparer.Ordinal)
    {
        "CausticsStrength", "CausticsFloorY", "CausticsScale", "SceneTime",
        "VolumeStepsFalloff", "UseGgxSampling", "UseGpuPost", "UseGpuRender",
        "ShadowLightMask", "CausticsColor",
        "BgTopColor", "BgBottomColor",   // edited in the Fractal Parameters dialog (background)
        "DebugHudFlags",                 // one bit per Debug HUD toggle row (DebugHud*)
    };

    private static readonly Dictionary<string, string> Alias = new(StringComparer.Ordinal)
    {
        ["VolumeLightMask"] = "Light1FogsVolume",
        ["FogColor"] = "FogColorHex",
        ["EdgeColor"] = "EdgeColorHex",
        ["TriplanarTint"] = "TriplanarTintHex",
        ["AbsorptionColor"] = "AbsorptionColorHex",
    };

    [Fact]
    public void Every_preset_field_has_a_Lighting_Fx_row()
    {
        var rows = new HashSet<string>(InspectorSchemas.LightingFx.SelectMany(s => s.Rows)
            .SelectMany(r => new[] { r.Prop, r.Prop2 }).Where(p => p != null)!, StringComparer.Ordinal);
        foreach (var s in InspectorSchemas.LightingFx) if (s.SwitchProp != null) rows.Add(s.SwitchProp);
        var unmatched = new List<string>();
        foreach (var p in typeof(LightingFxPresetData).GetProperties())
        {
            string n = p.Name;
            if (NotInDialog.Contains(n)) continue;
            if (rows.Contains(n)) continue;
            if (Alias.TryGetValue(n, out var a) && rows.Contains(a)) continue;
            if (rows.Contains(n + "Hex") || rows.Contains(n + "Deg")) continue;
            unmatched.Add(n);
        }
        Assert.True(unmatched.Count == 0, "LightingFxPresetData fields with no inspector row: " + string.Join(", ", unmatched));
    }

    // ── Relief quality ladder ───────────────────────────────────────────────

    [Fact]
    public void Ladder_only_sets_existing_relief_rows_and_rises_in_cost()
    {
        var reliefProps = InspectorSchemas.Relief3D.SelectMany(s => s.Rows).Select(r => r.Prop).ToHashSet();
        foreach (var rung in ReliefQualityLadder.Rungs)
            foreach (var key in rung.Values.Keys)
                Assert.Contains(key, reliefProps);
        var ss = ReliefQualityLadder.Rungs.Select(r => Convert.ToDouble(r.Values["Relief2DSupersample"]) * 10 + Convert.ToDouble(r.Values["Relief2DFarDetail"])).ToList();
        Assert.Equal(ss.OrderBy(x => x), ss);
    }

    [Fact]
    public void Ladder_classifies_exact_rungs_and_custom()
    {
        foreach (var rung in ReliefQualityLadder.Rungs)
            Assert.Equal(rung.Name, ReliefQualityLadder.Classify(k => rung.Values[k]));
        var final = ReliefQualityLadder.Rungs[^1].Values;
        Assert.Equal("Custom", ReliefQualityLadder.Classify(k => k == "Relief2DSupersample" ? 2 : final[k]));
        Assert.True(ReliefQualityLadder.SameValue(3, 3.0));
        Assert.False(ReliefQualityLadder.SameValue(true, false));
    }

    [Fact]
    public void Search_matches_label_tip_and_section()
    {
        var fog = InspectorSchemas.LightingFx.Single(s => s.Key == "fog");
        var density = fog.Rows.Single(r => r.Prop == "FogDensity");
        Assert.True(density.Matches("fog dens", fog));
        Assert.True(density.Matches("volumetrics", fog));   // section title
        Assert.False(density.Matches("bloom", fog));
    }
}
