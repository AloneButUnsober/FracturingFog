// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2076: the Special template's tabs and the Julibrot Pair field gallery — the
// groups cover every field once, a tile picks the field, the settings shown follow
// the chosen field, the thumbnail budget, and the seeds page controls. (Page / tab
// invariants run in ParamsTemplates2073Tests.)

using System;
using System.Collections.Generic;
using System.Linq;

using FracturingFog;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection("FractalParamsStatics")]
public sealed class ParamsJulibrotPair2076Tests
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
        // No off-screen renderer in the tests: the tiles show names without pictures.
        FractalParamsViewModel.PresetThumbnailProvider = null;
        return new FractalParamsViewModel(t, p ?? new FractalParameters());
    }

    [Fact]
    public void Groups_hold_every_field_exactly_once()
    {
        var all = FractalParamsViewModel.DualOrbitFieldGroups.SelectMany(g => g.Fields).ToList();
        Assert.Equal(41, Enum.GetValues<DualOrbitField>().Length);   // the form's "41 fields in 6 groups"
        Assert.Equal(6, FractalParamsViewModel.DualOrbitFieldGroups.Count);
        Assert.Equal(Enum.GetValues<DualOrbitField>().OrderBy(f => f), all.OrderBy(f => f));
        Assert.Equal("Escape & timing · 9", FractalParamsViewModel.DualOrbitFieldGroups[0].ToString());
    }

    [Fact]
    public void A_tile_picks_the_field_and_the_group_follows_the_field()
    {
        var p = new FractalParameters();
        var vm = Vm(FractalType.JulibrotPair, p);
        Assert.Equal("Escape & timing", vm.SelectedFieldGroup.Name);   // the default EscapeSeparation's group
        Assert.Equal(DualOrbitField.EscapeSeparation, vm.SelectedFieldTile!.Field);

        vm.SelectedFieldGroup = vm.FieldGroups.Single(g => g.Name == "Traps & stripes");
        Assert.Null(vm.SelectedFieldTile);   // the current field is in another group
        vm.SelectedFieldTile = vm.FieldTiles.Single(t => t.Field == DualOrbitField.TrapC);
        Assert.Equal(DualOrbitField.TrapC, p.DualOrbitField);
        Assert.True(vm.IsDualOrbitTrapField);

        // Picked elsewhere (the height combo's twin, a preset, a paste): its group comes on screen.
        vm.DualOrbitField = DualOrbitField.Ftle;
        Assert.Equal("Stability", vm.SelectedFieldGroup.Name);
        Assert.Equal(DualOrbitField.Ftle, vm.SelectedFieldTile!.Field);
    }

    [Fact]
    public void Only_the_chosen_fields_settings_show()
    {
        var vm = Vm(FractalType.JulibrotPair);
        Assert.False(vm.HasDualOrbitFieldSettings);   // EscapeSeparation reads none of its own
        Assert.Contains("no settings of its own", vm.DualOrbitFieldNote);

        vm.DualOrbitField = DualOrbitField.GreenRatio;
        Assert.True(vm.IsDualOrbitGreenRatioField && vm.HasDualOrbitFieldSettings);   // ratio span
        Assert.False(vm.HasDualOrbitFieldNote);

        vm.DualOrbitField = DualOrbitField.SecantLyapunov;
        Assert.False(vm.IsDualOrbitGreenRatioField);
        Assert.True(vm.IsDualOrbitLyapunovField && vm.HasDualOrbitFieldSettings);

        vm.DualOrbitField = DualOrbitField.DualOutline;
        Assert.True(vm.IsDualOrbitOverlayField);
        Assert.Contains("Overlays tab", vm.DualOrbitFieldNote);

        // A colour mode that does not read the field hides the field rows and says so.
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.DualOrbitColorMode = DualOrbitColorMode.Bivariate2D;
        Assert.True(vm.IsDualOrbitNotFieldMode && vm.HasDualOrbitColourModeSettings);
        Assert.False(vm.HasDualOrbitFieldSettings || vm.IsDualOrbitOverlayField);
        Assert.Contains("Bivariate2D does not read the field", vm.DualOrbitFieldNote);
        Assert.Contains(nameof(FractalParamsViewModel.HasDualOrbitColourModeSettings), raised);
        Assert.Contains(nameof(FractalParamsViewModel.DualOrbitFieldNote), raised);
    }

    [Fact]
    public void Thumbnail_parameters_measure_the_field_with_a_smaller_budget()
    {
        var p = new FractalParameters
        {
            DualOrbitColorMode = DualOrbitColorMode.PerOrbitLayers,
            DualOrbitEnsembleN = 512, DualOrbitUncertaintyLevels = 10, DualOrbitInterferencePaths = 12,
            DetectionCount = 1_000_000, DualOrbitLicSource = DualOrbitLicSource.FieldGradient,
            DualOrbitSplitHeight = true, DualOrbitCSeedX = 0.3,
        };
        var vm = Vm(FractalType.JulibrotPair, p);
        var q = vm.FieldThumbnailParameters(DualOrbitField.BasinEntropy);
        Assert.Equal(DualOrbitField.BasinEntropy, q.DualOrbitField);
        Assert.Equal(DualOrbitColorMode.Field, q.DualOrbitColorMode);
        Assert.True(q.DualOrbitEnsembleN <= 16 && q.DualOrbitUncertaintyLevels <= 3
            && q.DualOrbitInterferencePaths <= 4 && q.DetectionCount <= 4000);
        Assert.Equal(DualOrbitLicSource.Off, q.DualOrbitLicSource);
        Assert.False(q.DualOrbitSplitHeight);
        Assert.Equal(0.3, q.DualOrbitCSeedX);   // the seeds stay: tiles show this view
        Assert.Equal(512, p.DualOrbitEnsembleN);   // the live set is untouched
    }

    [Fact]
    public void Seed_picker_is_off_while_a_seed_axis_is_on_screen()
    {
        var vm = Vm(FractalType.JulibrotPair);
        Assert.True(vm.DualOrbitCSeedPickable);
        vm.DualOrbitSliceAxes = DualOrbitSliceAxes.CxSx;
        Assert.False(vm.DualOrbitCSeedPickable);
        vm.DualOrbitSliceAxes = DualOrbitSliceAxes.SxSy;
        vm.DualOrbitCEqualsS = true;
        Assert.False(vm.DualOrbitCSeedPickable);
    }

    [Fact]
    public void Special_tabs_follow_the_type()
    {
        var pair = Vm(FractalType.JulibrotPair);
        Assert.True(pair.SpFieldTab && pair.SpSeedsTab && pair.SpOverlaysTab && pair.SpQualityTab);
        Assert.False(pair.SpSettingsTab);
        var plane = Vm(FractalType.MathPlane);
        Assert.True(plane.SpSettingsTab);
        Assert.False(plane.SpFieldTab || plane.SpSettingsEmpty);
        Assert.True(Vm(FractalType.MathPlane3D).SpSettingsEmpty);   // says it has nothing here
        Assert.False(Vm(FractalType.Julia).SpSettingsTab);
    }

    [Fact]
    public void Form_uses_the_gallery_picker_and_dials()
    {
        string sp = ParamFormXaml.Text("SpecialForm");
        Assert.Contains("ItemsSource=\"{Binding FieldTiles}\"", sp);
        Assert.Contains("ItemsSource=\"{Binding FieldGroups}\"", sp);
        Assert.Contains("ItemsSource=\"{Binding DualOrbitColorModes}\"", sp);
        Assert.DoesNotContain("SelectedItem=\"{Binding DualOrbitField, Mode=TwoWay}\"", sp);   // the gallery replaces the combo
        Assert.Contains("SelectedItem=\"{Binding DualOrbitHeightField, Mode=TwoWay}\"", sp);    // the height field keeps its own
        Assert.Contains("Re=\"{Binding DualOrbitCSeedX, Mode=TwoWay}\" Im=\"{Binding DualOrbitCSeedY, Mode=TwoWay}\"", sp);
        Assert.Equal(2, sp.Split("<c:SliceDial").Length - 1);
        Assert.Contains("<pf:InteriorAlphaPanel IsVisible=\"{Binding IsInteriorAlphaApplicable}\"", sp);
    }
}
