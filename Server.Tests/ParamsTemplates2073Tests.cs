// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2073: Params templates — Escape-time 2D and Chaos maps tabs, the complex-c
// picker and the Lyapunov A/B chips.

using System;
using System.Collections.Generic;
using System.Linq;

using Avalonia.Input;

using FracturingFog;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class ParamsTemplates2073Tests
{
    private static readonly object s_rxLock = new();
    private static bool s_rxReady;

    private static FractalParamsViewModel Vm(FractalType t, FractalParameters? p = null)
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
        return new FractalParamsViewModel(t, p ?? new FractalParameters());
    }

    private static readonly Dictionary<ParamsTemplate, string> s_forms = new()
    {
        [ParamsTemplate.EscapeTime2D] = "EscapeTime2DForm",
        [ParamsTemplate.ChaosMaps] = "ChaosMapsForm",
        // #2074: the same page / tab invariants for the physics templates.
        [ParamsTemplate.PhysicsBasins] = "PhysicsBasinsForm",
        [ParamsTemplate.GravityOptics] = "GravityOpticsForm",
        [ParamsTemplate.PhysicsWaves] = "PhysicsWavesForm",
        // #2075: and for the 3D raymarched, orbit density, generative and billiard templates.
        [ParamsTemplate.Raymarch3D] = "Raymarch3DForm",
        [ParamsTemplate.OrbitDensity] = "OrbitDensityForm",
        [ParamsTemplate.Generative] = "GenerativeForm",
        [ParamsTemplate.Billiards] = "BilliardsForm",
        // #2076: and for the Special template (Julibrot Pair's four tabs + Settings).
        [ParamsTemplate.Special] = "SpecialForm",
    };

    private static IEnumerable<FractalType> TypesOf(ParamsTemplate t)
        => Enum.GetValues<FractalType>().Where(x => ParamsFormRegistry.TemplateFor(x) == t
            && x is not (FractalType.UserEquation or FractalType.Sandbox or FractalType.UserBulb));

    private static bool Flag(FractalParamsViewModel vm, string name)
        => typeof(FractalParamsViewModel).GetProperty(name)!.GetValue(vm) is true;

    [Fact]
    public void Tabbed_forms_have_one_page_per_tab_spec()
    {
        foreach (var (template, form) in s_forms)
        {
            var specs = ParamsFormRegistry.TabsOf(template);
            Assert.NotNull(specs);
            var pages = ParamFormXaml.Rows(form).Select(r => r.Page).Distinct().ToList();
            Assert.Equal(specs!.Select(s => s.PageName).OrderBy(x => x), pages.OrderBy(x => x));
            foreach (var spec in specs!)
                Assert.NotNull(typeof(FractalParamsViewModel).GetProperty(spec.VisibleWhen));
        }
        // #2076: every template is tabbed now.
        foreach (ParamsTemplate t in Enum.GetValues<ParamsTemplate>())
            Assert.NotNull(ParamsFormRegistry.TabsOf(t));
    }

    [Fact]
    public void A_row_a_type_shows_sits_on_a_tab_shown_for_that_type()
    {
        var bad = new List<string>();
        foreach (var (template, form) in s_forms)
        {
            var specs = ParamsFormRegistry.TabsOf(template)!;
            var rows = ParamFormXaml.Rows(form);
            foreach (var type in TypesOf(template))
            {
                var vm = Vm(type);
                foreach (var row in rows.Where(r => Flag(vm, r.Gate)))
                {
                    var spec = specs.Single(s => s.PageName == row.Page);
                    if (!Flag(vm, spec.VisibleWhen))
                        bad.Add($"{type}: {row.Gate} is on the hidden {spec.Title} tab");
                }
            }
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void Every_type_has_a_tab_and_no_empty_tab_is_shown()
    {
        foreach (var (template, form) in s_forms)
        {
            var specs = ParamsFormRegistry.TabsOf(template)!;
            var rows = ParamFormXaml.Rows(form);
            foreach (var type in TypesOf(template))
            {
                var vm = Vm(type);
                Assert.True(specs.Any(s => Flag(vm, s.VisibleWhen)), $"{type} shows no tab");
                foreach (var spec in specs.Where(s => Flag(vm, s.VisibleWhen)))
                    Assert.True(rows.Any(r => r.Page == spec.PageName && Flag(vm, r.Gate)),
                        $"{type}: the {spec.Title} tab is shown but empty");
            }
        }
    }

    [Fact]
    public void Tabbed_templates_keep_shared_rows_off_the_Rendering_tab()
    {
        var julia = Vm(FractalType.Julia);
        Assert.True(julia.IsAdaptiveAa2D);
        Assert.False(julia.RenderingAdaptiveAa2D);
        Assert.False(julia.RenderingInteriorAlpha);
        Assert.False(julia.ShowRenderingTab);

        // #2076: Julibrot Pair places interior alpha on its Quality tab.
        var pair = Vm(FractalType.JulibrotPair);
        Assert.True(pair.IsInteriorAlphaApplicable);
        Assert.False(pair.RenderingInteriorAlpha);
        Assert.False(pair.ShowRenderingTab);

        // #2075: the 3D form places march relaxation, AA and mesh export on its own tabs.
        var bulb = Vm(FractalType.Mandelbulb);
        Assert.True(bulb.UsesMarchRelaxation && bulb.CanExportMesh);
        Assert.False(bulb.RenderingMarchRelaxation || bulb.RenderingRaymarch3DAa || bulb.RenderingMeshExport);
        Assert.False(bulb.ShowRenderingTab);
    }

    [Theory]
    [InlineData(FractalType.Mandelbrot, false, true, true)]
    [InlineData(FractalType.Julia, true, true, true)]
    [InlineData(FractalType.BurningShip, false, true, true)]
    [InlineData(FractalType.Nova, true, true, true)]
    public void Escape_time_tabs_follow_the_type(FractalType t, bool shape, bool interior, bool speed)
    {
        var vm = Vm(t);
        Assert.Equal(shape, vm.EscShapeTab);
        Assert.Equal(interior, vm.EscInteriorTab);
        Assert.Equal(speed, vm.EscSpeedTab);
    }

    [Fact]
    public void Chaos_tabs_follow_the_type()
    {
        var log = Vm(FractalType.Logistic);
        Assert.True(log.ChaosMapTab);
        Assert.False(log.ChaosSequenceTab);
        var lyap = Vm(FractalType.Lyapunov);
        Assert.False(lyap.ChaosMapTab);
        Assert.True(lyap.ChaosSequenceTab);
        Assert.True(lyap.ChaosSpeedTab);
    }

    // ── Complex-c picker ───────────────────────────────────────────────────

    [Fact]
    public void Picker_maps_pixels_to_the_plane_and_back()
    {
        var (re, im) = ComplexPlanePicker.PlaneAt(0, 0, 200, 200);
        Assert.Equal(ComplexPlanePicker.MinRe, re, 12);
        Assert.Equal(ComplexPlanePicker.MinIm, im, 12);   // +Im down, as FF's 2D render
        (re, im) = ComplexPlanePicker.PlaneAt(200, 200, 200, 200);
        Assert.Equal(ComplexPlanePicker.MaxRe, re, 12);
        Assert.Equal(ComplexPlanePicker.MaxIm, im, 12);

        var p = ComplexPlanePicker.PointOf(-0.7454, 0.113, 200, 200);
        (re, im) = ComplexPlanePicker.PlaneAt(p.X, p.Y, 200, 200);
        Assert.Equal(-0.7454, re, 12);
        Assert.Equal(0.113, im, 12);

        // The origin sits where the axes are drawn; +Im is below it, as in the render.
        var o = ComplexPlanePicker.PointOf(0, 0, 300, 300);
        Assert.Equal(150, o.Y, 9);
        Assert.True(ComplexPlanePicker.PointOf(0, 1, 300, 300).Y > o.Y);
    }

    [Fact]
    public void Picker_arrow_keys_nudge_and_shift_is_finer()
    {
        Assert.Equal((0.01, 0.0), ComplexPlanePicker.Nudge(0, 0, Key.Right, false)!.Value);
        Assert.Equal((0.0, 0.001), ComplexPlanePicker.Nudge(0, 0, Key.Down, true)!.Value);   // marker moves down
        Assert.Equal((-0.01, 0.0), ComplexPlanePicker.Nudge(0, 0, Key.Left, false)!.Value);
        Assert.Equal((0.0, -0.01), ComplexPlanePicker.Nudge(0, 0, Key.Up, false)!.Value);
        Assert.Null(ComplexPlanePicker.Nudge(0, 0, Key.A, false));
    }

    [Fact]
    public void Picker_map_marks_the_set_by_escape_counts()
    {
        Assert.Equal(0, ComplexPlanePicker.EscapeCount(0, 0, 0, 0, 100));        // c = 0: in the set
        Assert.Equal(0, ComplexPlanePicker.EscapeCount(0, 0, -1, 0, 100));       // period-2 bulb
        Assert.True(ComplexPlanePicker.EscapeCount(0, 0, 1, 1, 100) > 0);       // escapes
        Assert.Equal(1, ComplexPlanePicker.EscapeCount(3, 0, 0, 0, 100));        // |z0| > 2
    }

    [Fact]
    public void Escape_form_binds_pickers_to_julia_glynn_and_phoenix()
    {
        string x = ParamFormXaml.Text("EscapeTime2DForm");
        foreach (var (re, im) in new[] { ("JuliaR", "JuliaI"), ("GlynnR", "GlynnI"), ("PhoenixR", "PhoenixI") })
            Assert.Contains($"Re=\"{{Binding {re}, Mode=TwoWay}}\" Im=\"{{Binding {im}, Mode=TwoWay}}\"", x);
    }

    [Fact]
    public void Decimal_round_trip_of_the_AA_distance_default_is_not_a_change()
    {
        var p = new FractalParameters();
        double def = p.AdaptiveAaDistanceMinPx;
        var vm = Vm(FractalType.Mandelbrot, p);
        int fired = 0;
        vm.ParamChanged += () => fired++;
        vm.AdaptiveAaDistanceMinPx = (double)(decimal)def;   // what NumericUpDown writes back
        Assert.Equal(def, p.AdaptiveAaDistanceMinPx);
        Assert.Equal(0, fired);
        vm.AdaptiveAaDistanceMinPx = 1.5;
        Assert.Equal(1.5, p.AdaptiveAaDistanceMinPx);
    }

    // ── Lyapunov chips ─────────────────────────────────────────────────────

    [Fact]
    public void Lyapunov_chips_read_and_edit_the_sequence()
    {
        var p = new FractalParameters { LyapunovSequence = "AaBx" };
        var vm = Vm(FractalType.Lyapunov, p);
        Assert.Equal(new[] { "A", "A", "B", "B" }, vm.LyapunovChips.Select(c => c.Letter));

        vm.ToggleLyapunovLetter(1);
        Assert.Equal("ABBB", p.LyapunovSequence);
        Assert.Equal("B", vm.LyapunovChips[1].Letter);

        vm.LyapunovChips[0].Toggle.Execute().Subscribe();
        Assert.Equal("BBBB", p.LyapunovSequence);

        vm.AppendLyapunovLetter('A');
        Assert.Equal("BBBBA", p.LyapunovSequence);
        vm.RemoveLyapunovLetter();
        vm.RemoveLyapunovLetter();
        vm.RemoveLyapunovLetter();
        vm.RemoveLyapunovLetter();
        vm.RemoveLyapunovLetter();   // keeps one letter
        Assert.Equal("B", p.LyapunovSequence);

        int fired = 0;
        vm.ParamChanged += () => fired++;
        vm.LyapunovSequence = "AB";   // typed in the text box
        Assert.Equal(new[] { "A", "B" }, vm.LyapunovChips.Select(c => c.Letter));
        Assert.Equal(1, fired);
    }
}
