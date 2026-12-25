// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2072: Params — one form per fractal type. The registry maps every type to a
// template form; every row a type shows lives in that type's form (or the
// shared Rendering panel); the footer's --param line reproduces the changed
// family settings; copy / paste / reset round-trip through the region snapshot.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

using FracturingFog;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection("FractalParamsStatics")]
public sealed class ParamsForms2072Tests
{
    private static readonly object s_rxLock = new();
    private static bool s_rxReady;

    private static void InitRx()
    {
        lock (s_rxLock)
        {
            if (s_rxReady) return;
            try { ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp(); }
            catch (InvalidOperationException) { }
            s_rxReady = true;
        }
    }

    private static void UseEngineHooks()
    {
        FractalParamsViewModel.FamilyParamsSerializer = (type, fp) =>
            RegionFractalParams.Snapshot(type, fp)?.ToKeyValues()
            ?? (IReadOnlyList<KeyValuePair<string, string>>)Array.Empty<KeyValuePair<string, string>>();
        FractalParamsViewModel.FamilyParamsApplier = (type, fp, pairs) =>
        {
            var rp = RegionFractalParams.FromKeyValues(pairs, type, out var err);
            if (rp == null) return err ?? "none";
            rp.ApplyTo(fp);
            return null;
        };
        FractalParamsViewModel.FamilyParamsResetter = RegionFractalParams.ResetFamilyToDefaults;
    }

    private static FractalParamsViewModel Vm(FractalType t, FractalParameters? p = null)
    {
        InitRx();
        return new FractalParamsViewModel(t, p ?? new FractalParameters(),
            ifsPresets: new[] { "Fern", "Tree" }, lsystemPresets: new[] { "Koch" },
            attractorPresets: new[] { "Clifford" }, flamePresets: new[] { "Swirl" });
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    // The form file's template (CommonParamsPanel = the shared Rendering tab).
    private static readonly Dictionary<string, ParamsTemplate?> s_files = new()
    {
        ["EscapeTime2DForm"] = ParamsTemplate.EscapeTime2D,
        ["ChaosMapsForm"] = ParamsTemplate.ChaosMaps,
        ["OrbitDensityForm"] = ParamsTemplate.OrbitDensity,
        ["Raymarch3DForm"] = ParamsTemplate.Raymarch3D,
        ["GenerativeForm"] = ParamsTemplate.Generative,
        ["BilliardsForm"] = ParamsTemplate.Billiards,
        ["PhysicsBasinsForm"] = ParamsTemplate.PhysicsBasins,
        ["GravityOpticsForm"] = ParamsTemplate.GravityOptics,
        ["PhysicsWavesForm"] = ParamsTemplate.PhysicsWaves,
        ["SpecialForm"] = ParamsTemplate.Special,
        ["CommonParamsPanel"] = null,
    };

    // The flag gating each top-level row group of a form: 8-space indent under the
    // root StackPanel, or (#2073 tabbed forms) 12-space indent inside a page.
    private static IEnumerable<string> TopLevelGates(string file)
        => ParamFormXaml.Rows(file).Where(r => !r.Shared).Select(r => r.Gate);

    [Fact]
    public void Every_template_has_a_form_file_and_every_form_is_gated()
    {
        foreach (ParamsTemplate t in Enum.GetValues<ParamsTemplate>())
            Assert.Contains(t, s_files.Values);
        foreach (var file in s_files.Keys)
            // #2075: the Rendering tab is now only shared panels (pf:…Panel), each gated.
            Assert.NotEmpty(file == "CommonParamsPanel" ? ParamFormXaml.Rows(file).Select(r => r.Gate) : TopLevelGates(file));
    }

    [Fact]
    public void Every_row_a_type_shows_lives_in_that_types_form()
    {
        var gates = s_files.Keys.SelectMany(f => TopLevelGates(f).Select(g => (File: f, Gate: g))).ToList();
        Assert.True(gates.Count > 60, $"only {gates.Count} gated row groups found");
        var props = typeof(FractalParamsViewModel);
        var bad = new List<string>();
        foreach (FractalType type in Enum.GetValues<FractalType>())
        {
            // These open their own source editors, never the Params form.
            if (type is FractalType.UserEquation or FractalType.Sandbox or FractalType.UserBulb) continue;
            var vm = Vm(type);
            var template = ParamsFormRegistry.TemplateFor(type);
            foreach (var (file, gate) in gates)
            {
                var pi = props.GetProperty(gate);
                Assert.True(pi != null, $"{file}: no VM property {gate}");
                if (pi!.GetValue(vm) is true && s_files[file] is { } ft && ft != template)
                    bad.Add($"{type} ({template}) shows {gate} from {file}");
            }
            // Rows several templates share: on the Rendering tab, or (#2073) in a
            // tabbed template's own pages.
            if (vm.ShowRenderingTab)
                Assert.Contains(ParamFormXaml.Rows("CommonParamsPanel"), r => props.GetProperty(r.Gate)!.GetValue(vm) is true);
            if (ParamsFormRegistry.TabsOf(template) != null)
            {
                string form = s_files.First(kv => kv.Value == template).Key;
                foreach (var shared in new[] { "IsAdaptiveAa2D", "IsInteriorAlphaApplicable",
                                                "UsesMarchRelaxation", "IsRaymarch3DAdaptiveAa", "CanExportMesh" })   // #2075
                    if (props.GetProperty(shared)!.GetValue(vm) is true)
                        // #1814: the Special form gates the AA panel per tab (its types differ in the tab they show).
                        Assert.True(ParamFormXaml.Rows(form).Any(r => r.Shared && (r.Gate == shared
                                || (shared == "IsAdaptiveAa2D" && r.Panel == "AdaptiveAa2DPanel" && props.GetProperty(r.Gate)!.GetValue(vm) is true))),
                            $"{type}: {form} lacks the shared {shared} panel");
            }
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Theory]
    [InlineData(FractalType.Julia, ParamsTemplate.EscapeTime2D)]
    [InlineData(FractalType.GeneratedTricorn, ParamsTemplate.EscapeTime2D)]
    [InlineData(FractalType.Lyapunov, ParamsTemplate.ChaosMaps)]
    [InlineData(FractalType.Nebulabrot, ParamsTemplate.OrbitDensity)]
    [InlineData(FractalType.Julibrot, ParamsTemplate.Raymarch3D)]
    [InlineData(FractalType.IndrasPearls, ParamsTemplate.Generative)]
    [InlineData(FractalType.BilliardRays, ParamsTemplate.Billiards)]
    [InlineData(FractalType.ThreeBodyBasins, ParamsTemplate.PhysicsBasins)]
    [InlineData(FractalType.BlackHoleShadow, ParamsTemplate.GravityOptics)]
    [InlineData(FractalType.TalbotCarpet, ParamsTemplate.PhysicsWaves)]
    [InlineData(FractalType.JulibrotPair, ParamsTemplate.Special)]
    public void Registry_follows_board_18(FractalType type, ParamsTemplate expected)
    {
        Assert.Equal(expected, ParamsFormRegistry.TemplateFor(type));
        Assert.False(string.IsNullOrEmpty(ParamsFormRegistry.LabelOf(expected)));
        Assert.StartsWith("#", ParamsFormRegistry.ColourOf(expected));
        Assert.InRange(ParamsFormRegistry.WidthOf(expected), 400, 800);
    }

    [Fact]
    public void Header_names_the_type_and_family()
    {
        var vm = Vm(FractalType.ThreeBodyBasins);
        Assert.Equal("Physics · Basins", vm.FamilyLabel);
        Assert.Contains("Three-Body", vm.TypeLabel);
        Assert.StartsWith("Params — ", vm.FormTitle);
    }

    [Fact]
    public void Footer_lists_only_changed_family_keys_and_round_trips()
    {
        UseEngineHooks();
        var p = new FractalParameters { JuliaC = new Complex(-0.7454, 0.113) };
        var vm = Vm(FractalType.Julia, p);
        vm.RefreshFooter();
        var keys = vm.ChangedParams.Select(kv => kv.Key).ToList();
        Assert.Contains("JuliaCRe", keys);
        Assert.Contains("JuliaCIm", keys);
        Assert.Equal($"{vm.ChangedCount} changed", vm.ChangedText);
        Assert.StartsWith("--param JuliaC", vm.ParamLine);

        // The line, parsed back and applied to defaults, rebuilds the same snapshot.
        var q = new FractalParameters();
        var pairs = FractalParamsViewModel.ParseSettings(vm.ParamLine);
        Assert.Equal(vm.ChangedParams.Count, pairs.Count);
        Assert.Null(FractalParamsViewModel.FamilyParamsApplier!(FractalType.Julia, q, pairs));
        Assert.Equal(p.JuliaC, q.JuliaC);

        var d = Vm(FractalType.Julia);
        d.RefreshFooter();
        Assert.Equal(0, d.ChangedCount);
        Assert.Equal("No changes", d.ChangedText);
        Assert.False(d.HasParamLine);
    }

    [Fact]
    public void Copy_then_paste_carries_settings_to_another_view()
    {
        UseEngineHooks();
        var src = Vm(FractalType.Julia, new FractalParameters { JuliaC = new Complex(0.285, 0.01) });
        string text = src.CopySettingsText();
        Assert.Contains("JuliaCRe=0.285", text);

        var dstParams = new FractalParameters();
        var dst = Vm(FractalType.Julia, dstParams);
        int fired = 0;
        dst.ParamChanged += () => fired++;
        Assert.Null(dst.PasteSettings(text));
        Assert.Equal(new Complex(0.285, 0.01), dstParams.JuliaC);
        Assert.Equal(1, fired);

        Assert.NotNull(dst.PasteSettings("no pairs here"));
        Assert.NotNull(dst.PasteSettings("NotAKey=1"));
    }

    [Fact]
    public void Parse_settings_reads_lines_and_quoted_param_tokens()
    {
        var a = FractalParamsViewModel.ParseSettings("A=1\r\nB = x\n\njunk");
        Assert.Equal(new[] { "A", "B" }, a.Select(kv => kv.Key));
        var b = FractalParamsViewModel.ParseSettings("FracturingFog --batch --param 'K=it''s' --size 1x1 --param \"L=a b\"");
        Assert.Equal(new[] { "K", "L" }, b.Select(kv => kv.Key));
        Assert.Equal("it's", b[0].Value);
        Assert.Equal("a b", b[1].Value);
    }

    [Fact]
    public void Reset_asks_once_then_restores_family_defaults()
    {
        UseEngineHooks();
        var p = new FractalParameters { JuliaC = new Complex(0.3, 0.5) };
        var vm = Vm(FractalType.Julia, p);
        Assert.False(vm.ResetForm());
        Assert.True(vm.FormResetArmed);
        Assert.Equal(new Complex(0.3, 0.5), p.JuliaC);
        Assert.True(vm.ResetForm());
        Assert.False(vm.FormResetArmed);
        Assert.Equal(new FractalParameters().JuliaC, p.JuliaC);
    }

    [Fact]
    public void Header_presets_route_to_the_types_own_preset()
    {
        var ifs = Vm(FractalType.IFS);
        Assert.True(ifs.HasHeaderPresets);
        ifs.ApplyHeaderPreset("Tree");
        Assert.Equal("Tree", ifs.IfsPresetName);

        var k = Vm(FractalType.Kleinian);
        string last = k.HeaderPresets[^1];
        k.ApplyHeaderPreset(last);
        Assert.Equal(last, k.KleinianPreset.ToString());

        Assert.False(Vm(FractalType.Julia).HasHeaderPresets);
    }

    [Fact]
    public void Diff_keeps_new_and_changed_keys()
    {
        var live = new[] { KV("A", "1"), KV("B", "2"), KV("C", "3") };
        var defs = new[] { KV("A", "1"), KV("B", "9") };
        Assert.Equal(new[] { "B", "C" }, FractalParamsViewModel.Diff(live, defs).Select(kv => kv.Key));
    }

    private static KeyValuePair<string, string> KV(string k, string v) => new(k, v);
}

